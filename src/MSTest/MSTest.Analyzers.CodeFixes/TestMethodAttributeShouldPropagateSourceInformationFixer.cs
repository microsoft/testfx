// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Composition;

using Analyzer.Utilities;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.CodeAnalysis.Text;

using MSTest.Analyzers.Helpers;

namespace MSTest.Analyzers;

/// <summary>
/// Code fix provider for <see cref="TestMethodAttributeShouldPropagateSourceInformationAnalyzer"/>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(TestMethodAttributeShouldPropagateSourceInformationFixer))]
[Shared]
public sealed class TestMethodAttributeShouldPropagateSourceInformationFixer : CodeFixProvider
{
    private const string CallerFilePathParameterName = "callerFilePath";
    private const string CallerLineNumberParameterName = "callerLineNumber";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds
        => [DiagnosticIds.TestMethodAttributeShouldPropagateSourceInformationRuleId];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
        // See https://github.com/dotnet/roslyn/blob/main/docs/analyzers/FixAllProvider.md for more information on Fix All Providers
        => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        // Stryker disable once Boolean : ConfigureAwait only selects the continuation context; the produced fix is identical.
        SyntaxNode root = await context.Document.GetRequiredSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);

        Diagnostic diagnostic = context.Diagnostics[0];
        TextSpan diagnosticSpan = diagnostic.Location.SourceSpan;

        SyntaxToken identifierToken = root.FindToken(diagnosticSpan.Start);
        if (identifierToken.Parent is ConstructorDeclarationSyntax constructorDeclaration)
        {
            RegisterCodeFix(c => AddCallerInfoParametersAsync(context.Document, constructorDeclaration, c));
        }
        else if (identifierToken.Parent is TypeDeclarationSyntax { ParameterList: { } primaryConstructorParameterList } typeDeclarationWithPrimaryConstructor)
        {
            // The diagnostic is reported on the primary constructor. Adding another constructor next to it does not
            // compile unless it chains to the primary constructor (CS8862), so the primary constructor is updated instead.
            RegisterCodeFix(c => AddCallerInfoParametersToPrimaryConstructorAsync(context.Document, typeDeclarationWithPrimaryConstructor, primaryConstructorParameterList, root, c));
        }
        else if (identifierToken.Parent is BaseTypeDeclarationSyntax typeDeclarationSyntax)
        {
            // There is no explicit constructor. We only have the implicit parameterless constructor. We will add the constructor with the needed parameters.
            RegisterCodeFix(_ => AddCallerInfoParametersAsync(context.Document, typeDeclarationSyntax, root));
        }

        void RegisterCodeFix(Func<CancellationToken, Task<Solution>> createChangedSolution)
            => context.RegisterCodeFix(
                CodeAction.Create(
                    title: CodeFixResources.AddCallerInfoParametersFix,
                    createChangedSolution: createChangedSolution,
                    equivalenceKey: nameof(TestMethodAttributeShouldPropagateSourceInformationFixer)),
                diagnostic);
    }

    private static ParameterSyntax GetNewParameter(string attributeName)
    {
        (string parameterName, SyntaxKind typeKind, ExpressionSyntax defaultValueExpression) = attributeName switch
        {
            "CallerFilePath" => (CallerFilePathParameterName, SyntaxKind.StringKeyword, GetDefaultExpressionForCallerFilePath()),
            "CallerLineNumber" => (CallerLineNumberParameterName, SyntaxKind.IntKeyword, GetDefaultExpressionForCallerLineNumber()),
            _ => throw ApplicationStateGuard.Unreachable(),
        };

        IdentifierNameSyntax attributeIdentifier = SyntaxFactory.IdentifierName(attributeName)
            .WithAdditionalAnnotations(Simplifier.AddImportsAnnotation, new SyntaxAnnotation("SymbolId", $"System.Runtime.CompilerServices.{attributeName}Attribute"));
        SyntaxList<AttributeListSyntax> attributeLists = SyntaxFactory.SingletonList(
            SyntaxFactory.AttributeList(
                SyntaxFactory.SingletonSeparatedList(
                    SyntaxFactory.Attribute(attributeIdentifier))));

        PredefinedTypeSyntax type = SyntaxFactory.PredefinedType(SyntaxFactory.Token(typeKind));
        SyntaxToken identifier = SyntaxFactory.Identifier(parameterName);
        EqualsValueClauseSyntax equalsValueClause = SyntaxFactory.EqualsValueClause(defaultValueExpression);
        return SyntaxFactory.Parameter(attributeLists, default, type, identifier, equalsValueClause);

        ExpressionSyntax GetDefaultExpressionForCallerFilePath()
            => SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(string.Empty));

        ExpressionSyntax GetDefaultExpressionForCallerLineNumber()
            => SyntaxFactory.PrefixUnaryExpression(SyntaxKind.UnaryMinusExpression, SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(1)));
    }

    private static async Task<Solution> AddCallerInfoParametersAsync(Document document, ConstructorDeclarationSyntax constructorDeclaration, CancellationToken cancellationToken)
    {
        var solutionEditor = new SolutionEditor(document.Project.Solution);
        HashSet<ConstructorDeclarationSyntax> visited = [];
        (ParameterListSyntax ParameterList, bool AddedCallerFilePath, bool AddedCallerLineNumber) update = AddMissingCallerInfoParameters(constructorDeclaration.ParameterList);
        while (visited.Add(constructorDeclaration))
        {
            DocumentEditor editor = await solutionEditor.GetDocumentEditorAsync(document.Id, cancellationToken).ConfigureAwait(false);
            SemanticModel semanticModel = editor.SemanticModel;
            (ParameterListSyntax updatedParameterList, bool addedFile, bool addedLine) = update;
            ConstructorInitializerSyntax initializer = constructorDeclaration.Initializer
                ?? SyntaxFactory.ConstructorInitializer(SyntaxKind.BaseConstructorInitializer, SyntaxFactory.ArgumentList());
            IMethodSymbol? target = initializer.IsKind(SyntaxKind.ThisConstructorInitializer)
                ? semanticModel.GetSymbolInfo(initializer, cancellationToken).Symbol as IMethodSymbol
                : GetBaseConstructor(semanticModel.GetDeclaredSymbol(constructorDeclaration, cancellationToken)?.ContainingType, initializer.ArgumentList, semanticModel, cancellationToken);
            ArgumentListSyntax arguments = PassCallerInfoArguments(initializer.ArgumentList, target, addedFile, addedLine);

            // BatchFixer computes each action against the original solution. Update the chain in one action
            // so the new arguments bind even when only the calling constructor's fix is applied.
            ConstructorDeclarationSyntax? next = null;
            if (initializer.IsKind(SyntaxKind.ThisConstructorInitializer)
                && target?.DeclaringSyntaxReferences is [var reference]
                && !HasCallerInfoParameters(target)
                && await reference.GetSyntaxAsync(cancellationToken).ConfigureAwait(false) is ConstructorDeclarationSyntax chained)
            {
                if (solutionEditor.OriginalSolution.GetDocument(reference.SyntaxTree) is not { } targetDocument)
                {
                    // A generated constructor cannot be edited. Do not apply just part of the chain.
                    return solutionEditor.OriginalSolution;
                }

                document = targetDocument;
                next = chained;
                update = AddMissingCallerInfoParameters(chained.ParameterList);
                if (update.AddedCallerFilePath)
                {
                    SyntaxToken file = updatedParameterList.Parameters[GetCallerFilePathParameterIndex(updatedParameterList)].Identifier;
                    arguments = InsertCallerInfoArgument(arguments, CallerFilePathParameterName, GetCallerFilePathParameterIndex(update.ParameterList), SyntaxFactory.IdentifierName(file.WithoutTrivia()));
                }

                if (update.AddedCallerLineNumber)
                {
                    SyntaxToken line = updatedParameterList.Parameters[GetCallerLineNumberParameterIndex(updatedParameterList)].Identifier;
                    arguments = InsertCallerInfoArgument(arguments, CallerLineNumberParameterName, GetCallerLineNumberParameterIndex(update.ParameterList), SyntaxFactory.IdentifierName(line.WithoutTrivia()));
                }
            }

            editor.ReplaceNode(constructorDeclaration, constructorDeclaration
                .WithParameterList(updatedParameterList)
                .WithInitializer(initializer.WithArgumentList(arguments)));
            if (next is null)
            {
                break;
            }

            constructorDeclaration = next;
        }

        return solutionEditor.GetChangedSolution();
    }

    private static async Task<Solution> AddCallerInfoParametersToPrimaryConstructorAsync(
        Document document,
        TypeDeclarationSyntax typeDeclaration,
        ParameterListSyntax primaryConstructorParameterList,
        SyntaxNode root,
        CancellationToken cancellationToken)
    {
        (ParameterListSyntax updatedParameterList, bool addedCallerFilePath, bool addedCallerLineNumber) = AddMissingCallerInfoParameters(primaryConstructorParameterList);
        TypeDeclarationSyntax newTypeDeclaration = typeDeclaration.WithParameterList(updatedParameterList);

        // The base class is always the first entry of the base list.
        if (typeDeclaration.BaseList is { Types: [BaseTypeSyntax baseType, ..] } baseList)
        {
            // Stryker disable once Boolean : ConfigureAwait only selects the continuation context; the produced fix is identical.
            SemanticModel semanticModel = await document.GetRequiredSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            IMethodSymbol? baseConstructor = GetBaseConstructor(
                semanticModel.GetDeclaredSymbol(typeDeclaration, cancellationToken),
                (baseType as PrimaryConstructorBaseTypeSyntax)?.ArgumentList,
                semanticModel,
                cancellationToken);
            PrimaryConstructorBaseTypeSyntax newBaseType = baseType is PrimaryConstructorBaseTypeSyntax primaryConstructorBaseType
                ? primaryConstructorBaseType.WithArgumentList(PassCallerInfoArguments(
                    primaryConstructorBaseType.ArgumentList,
                    baseConstructor,
                    addedCallerFilePath,
                    addedCallerLineNumber))
                : SyntaxFactory.PrimaryConstructorBaseType(
                    baseType.Type.WithoutTrivia(),
                    PassCallerInfoArguments(
                        SyntaxFactory.ArgumentList(),
                        baseConstructor,
                        addedCallerFilePath,
                        addedCallerLineNumber))
                    .WithTriviaFrom(baseType);

            newTypeDeclaration = newTypeDeclaration.WithBaseList(baseList.WithTypes(baseList.Types.Replace(baseType, newBaseType)));
        }

        return document.WithSyntaxRoot(root.ReplaceNode(typeDeclaration, newTypeDeclaration)).Project.Solution;
    }

    private static Task<Solution> AddCallerInfoParametersAsync(Document document, BaseTypeDeclarationSyntax typeDeclarationSyntax, SyntaxNode root)
    {
        var generator = SyntaxGenerator.GetGenerator(document);
        SyntaxNode constructor = generator.ConstructorDeclaration(
            typeDeclarationSyntax.Identifier.ValueText,
            [GetNewParameter("CallerFilePath"), GetNewParameter("CallerLineNumber")],
            Accessibility.Public,
            DeclarationModifiers.None,
            [SyntaxFactory.IdentifierName(CallerFilePathParameterName), SyntaxFactory.IdentifierName(CallerLineNumberParameterName)]);

        return Task.FromResult(document.WithSyntaxRoot(root.ReplaceNode(typeDeclarationSyntax, generator.InsertMembers(typeDeclarationSyntax, 0, constructor))).Project.Solution);
    }

    private static (ParameterListSyntax ParameterList, bool AddedCallerFilePath, bool AddedCallerLineNumber) AddMissingCallerInfoParameters(ParameterListSyntax parameterList)
    {
        int callerFilePathIndex = GetCallerFilePathParameterIndex(parameterList);
        int callerLineNumberIndex = GetCallerLineNumberParameterIndex(parameterList);
        ParameterSyntax? newCallerFilePathParameter = callerFilePathIndex < 0 ? GetNewParameter("CallerFilePath") : null;
        ParameterSyntax? newCallerLineNumberParameter = callerLineNumberIndex < 0 ? GetNewParameter("CallerLineNumber") : null;

        ParameterListSyntax updatedParameterList = parameterList;
        if (newCallerFilePathParameter is not null && newCallerLineNumberParameter is not null)
        {
            // We want to add both parameters. We just add to the end.
            updatedParameterList = parameterList.AddParameters(newCallerFilePathParameter, newCallerLineNumberParameter);
        }
        else if (newCallerLineNumberParameter is not null)
        {
            // We want to add only CallerLineNumber parameter.
            // We find where the existing file path parameter is, and add the line number parameter after it.
            // This is not a common scenario. Usually, either both exist (in which case analyzer won't issue a diagnostic), or both don't exist.
            updatedParameterList = parameterList.WithParameters(
                parameterList.Parameters.Insert(callerFilePathIndex + 1, newCallerLineNumberParameter));
        }
        else if (newCallerFilePathParameter is not null)
        {
            // We want to add only CallerFilePath parameter.
            // We find where the existing line number parameter is, and add the line number parameter before it.
            // This is not a common scenario. Usually, either both exist (in which case analyzer won't issue a diagnostic), or both don't exist.
            updatedParameterList = parameterList.WithParameters(
                parameterList.Parameters.Insert(callerLineNumberIndex, newCallerFilePathParameter));
        }

        return (updatedParameterList, newCallerFilePathParameter is not null, newCallerLineNumberParameter is not null);
    }

    private static int GetCallerFilePathParameterIndex(ParameterListSyntax parameterList)
    {
        for (int i = 0; i < parameterList.Parameters.Count; i++)
        {
            // CallerFilePath has no effect on a parameter that also has CallerLineNumber (CS7082).
            IEnumerable<AttributeSyntax> attributes = parameterList.Parameters[i].AttributeLists.SelectMany(al => al.Attributes);
            if (attributes.Any(attr => attr.Name.ToString() is "CallerFilePath" or "CallerFilePathAttribute")
                && !attributes.Any(attr => attr.Name.ToString() is "CallerLineNumber" or "CallerLineNumberAttribute"))
            {
                return i;
            }
        }

        return -1;
    }

    private static int GetCallerLineNumberParameterIndex(ParameterListSyntax parameterList)
    {
        for (int i = 0; i < parameterList.Parameters.Count; i++)
        {
            if (parameterList.Parameters[i].AttributeLists.SelectMany(al => al.Attributes)
                .Any(attr => attr.Name.ToString() is "CallerLineNumber" or "CallerLineNumberAttribute"))
            {
                return i;
            }
        }

        return -1;
    }

    private static IMethodSymbol? GetBaseConstructor(INamedTypeSymbol? type, ArgumentListSyntax? arguments, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        if (type?.BaseType is not { } baseType)
        {
            return null;
        }

        Compilation compilation = semanticModel.Compilation;
        if (arguments is { Arguments.Count: > 0 })
        {
            var bound = semanticModel.GetSymbolInfo(arguments.Parent!, cancellationToken).Symbol as IMethodSymbol;
            if (bound is null || HasCallerInfoParameters(bound))
            {
                return bound;
            }

            // Only switch to an overload that extends the bound signature with caller information.
            // In particular, existing named arguments must still bind to the same positions.
            IMethodSymbol[] matches = [.. baseType.InstanceConstructors.Where(IsForwardingOverload)];
            return matches.Length == 1 ? matches[0] : bound;

            bool IsForwardingOverload(IMethodSymbol candidate)
                => candidate.Parameters.Length == bound.Parameters.Length + 2
                    && HasCallerInfoParameters(candidate, bound.Parameters.Length)
                    && bound.Parameters.All(parameter => MatchesParameter(parameter, candidate.Parameters[parameter.Ordinal]))
                    && compilation.IsSymbolAccessibleWithin(candidate, type);

            bool MatchesParameter(IParameterSymbol original, IParameterSymbol candidate)
                => SymbolEqualityComparer.Default.Equals(original.Type, candidate.Type)
                    && original.RefKind == candidate.RefKind
                    && !original.IsParams
                    && (!original.IsOptional || (candidate.IsOptional && original.HasExplicitDefaultValue && candidate.HasExplicitDefaultValue
                        && Equals(original.ExplicitDefaultValue, candidate.ExplicitDefaultValue)))
                    && (original.Name == candidate.Name || !arguments.Arguments.Any(argument => argument.NameColon?.Name.Identifier.ValueText == original.Name));
        }

        // An empty base call prefers the parameterless overload, but it cannot forward caller information.
        // Switch only when there is a unique accessible overload that can accept both values on its own.
        IMethodSymbol[] candidates = [.. baseType.InstanceConstructors.Where(IsAccessibleWithoutArguments)];
        if (candidates.FirstOrDefault(constructor => constructor.Parameters.IsEmpty) is { } parameterlessConstructor)
        {
            IMethodSymbol[] forwarding = [.. candidates.Where(candidate => HasCallerInfoParameters(candidate))];
            return forwarding.Length == 1 ? forwarding[0] : parameterlessConstructor;
        }

        return candidates.Length == 1 ? candidates[0] : null;

        bool IsAccessibleWithoutArguments(IMethodSymbol constructor)
            => constructor.Parameters.All(parameter => parameter.IsOptional || parameter.IsParams)
                && compilation.IsSymbolAccessibleWithin(constructor, type);
    }

    private static bool HasCallerInfoParameters(IMethodSymbol constructor, int firstOrdinal = 0)
        => GetCallerInfoParameter(constructor, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerFilePathAttribute) is { } file
            && GetCallerInfoParameter(constructor, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerLineNumberAttribute) is { } line
            && file.Ordinal >= firstOrdinal && line.Ordinal >= firstOrdinal
            && file.Ordinal != line.Ordinal;

    private static IParameterSymbol? GetCallerInfoParameter(IMethodSymbol constructor, string attributeName)
        => constructor.Parameters.FirstOrDefault(parameter => parameter.GetAttributes()
            .Any(attribute => attribute.AttributeClass?.ToDisplayString() == attributeName));

    private static ArgumentListSyntax PassCallerInfoArguments(
        ArgumentListSyntax argumentList,
        IMethodSymbol? baseConstructor,
        bool passCallerFilePath,
        bool passCallerLineNumber)
    {
        if (passCallerFilePath)
        {
            argumentList = PassCallerInfoArgument(argumentList, baseConstructor, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerFilePathAttribute, CallerFilePathParameterName, testMethodAttributeParameterOrdinal: 0);
        }

        if (passCallerLineNumber)
        {
            argumentList = PassCallerInfoArgument(argumentList, baseConstructor, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerLineNumberAttribute, CallerLineNumberParameterName, testMethodAttributeParameterOrdinal: 1);
        }

        return argumentList;
    }

    private static ArgumentListSyntax PassCallerInfoArgument(
        ArgumentListSyntax argumentList,
        IMethodSymbol? baseConstructor,
        string callerInfoAttributeName,
        string newParameterName,
        int testMethodAttributeParameterOrdinal)
    {
        // When the base constructor cannot be resolved, assume the shape of the TestMethodAttribute constructor.
        string baseParameterName = newParameterName;
        int baseParameterOrdinal = testMethodAttributeParameterOrdinal;
        if (baseConstructor is not null)
        {
            if (GetCallerInfoParameter(baseConstructor, callerInfoAttributeName) is not { } baseParameter)
            {
                // The base constructor has no caller info parameter to propagate the value to.
                return argumentList;
            }

            baseParameterName = baseParameter.Name;
            baseParameterOrdinal = baseParameter.Ordinal;
        }

        IdentifierNameSyntax newParameterReference = SyntaxFactory.IdentifierName(newParameterName);
        SeparatedSyntaxList<ArgumentSyntax> arguments = argumentList.Arguments;
        for (int i = 0; i < arguments.Count; i++)
        {
            ArgumentSyntax argument = arguments[i];
            bool bindsToBaseParameter = argument.NameColon is { } nameColon
                ? nameColon.Name.Identifier.ValueText == baseParameterName
                : i == baseParameterOrdinal;
            if (bindsToBaseParameter)
            {
                // The base parameter is already passed explicitly (for example, with a hard-coded value), so the
                // caller info must flow through that argument rather than through an additional one.
                return argumentList.WithArguments(arguments.Replace(argument, argument.WithExpression(newParameterReference.WithTriviaFrom(argument.Expression))));
            }
        }

        return InsertCallerInfoArgument(argumentList, baseParameterName, baseParameterOrdinal, newParameterReference);
    }

    private static ArgumentListSyntax InsertCallerInfoArgument(ArgumentListSyntax argumentList, string baseParameterName, int baseParameterOrdinal, IdentifierNameSyntax newParameterReference)
    {
        SeparatedSyntaxList<ArgumentSyntax> arguments = argumentList.Arguments;

        // Insert at the new parameter's ordinal, or use its name if an earlier argument is named or omitted.
        if (baseParameterOrdinal <= arguments.Count && arguments.Take(baseParameterOrdinal).All(argument => argument.NameColon is null))
        {
            return argumentList.WithArguments(arguments.Insert(baseParameterOrdinal, SyntaxFactory.Argument(newParameterReference)));
        }

        SyntaxToken name = SyntaxFacts.GetKeywordKind(baseParameterName) == SyntaxKind.None
            ? SyntaxFactory.Identifier(baseParameterName)
            : SyntaxFactory.ParseToken("@" + baseParameterName);
        return argumentList.WithArguments(arguments.Add(
            SyntaxFactory.Argument(SyntaxFactory.NameColon(SyntaxFactory.IdentifierName(name)), default, newParameterReference)));
    }
}
