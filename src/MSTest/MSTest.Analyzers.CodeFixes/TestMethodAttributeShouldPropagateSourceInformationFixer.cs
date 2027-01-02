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
using Microsoft.CodeAnalysis.Diagnostics;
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
        if (GetConstructorDeclaration(root, diagnostic.Location.SourceSpan) is { } declaration)
        {
            context.RegisterCodeFix(
                CodeAction.Create(
                    title: CodeFixResources.AddCallerInfoParametersFix,
                    createChangedSolution: c => AddCallerInfoParametersAsync(context.Document, declaration, c),
                    equivalenceKey: nameof(TestMethodAttributeShouldPropagateSourceInformationFixer)),
                diagnostic);
        }
    }

    // Primary and implicit constructors are both located on the type identifier.
    private static MemberDeclarationSyntax? GetConstructorDeclaration(SyntaxNode root, TextSpan span)
        => root.FindToken(span.Start).Parent switch
        {
            ConstructorDeclarationSyntax constructor => constructor,
            TypeDeclarationSyntax type => type,
            _ => null,
        };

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

    private static ParameterListSyntax GetConstructorParameters(MemberDeclarationSyntax declaration)
        => declaration switch
        {
            ConstructorDeclarationSyntax constructor => constructor.ParameterList,
            TypeDeclarationSyntax type => type.ParameterList ?? SyntaxFactory.ParameterList(),
            _ => throw ApplicationStateGuard.Unreachable(),
        };

    private static async Task<Solution> AddCallerInfoParametersAsync(Document document, MemberDeclarationSyntax declaration, CancellationToken cancellationToken)
    {
        var solutionEditor = new SolutionEditor(document.Project.Solution);
        HashSet<MemberDeclarationSyntax> visited = [];
        (ParameterListSyntax ParameterList, bool AddedCallerFilePath, bool AddedCallerLineNumber) update = AddMissingCallerInfoParameters(GetConstructorParameters(declaration));
        while (visited.Add(declaration))
        {
            DocumentEditor editor = await solutionEditor.GetDocumentEditorAsync(document.Id, cancellationToken).ConfigureAwait(false);
            SemanticModel semanticModel = editor.SemanticModel;
            (ParameterListSyntax updatedParameterList, bool addedFile, bool addedLine) = update;
            var constructor = declaration as ConstructorDeclarationSyntax;
            TypeDeclarationSyntax type = declaration.FirstAncestorOrSelf<TypeDeclarationSyntax>()!;
            BaseTypeSyntax? baseType = constructor is null ? type.BaseList?.Types.FirstOrDefault() : null;
            ArgumentListSyntax arguments;
            IMethodSymbol? target;
            if (constructor?.Initializer is { } initializer && initializer.IsKind(SyntaxKind.ThisConstructorInitializer))
            {
                target = semanticModel.GetSymbolInfo(initializer, cancellationToken).Symbol as IMethodSymbol;
                arguments = PassCallerInfoArguments(initializer.ArgumentList, target, addedFile, addedLine);
            }
            else
            {
                (arguments, target) = PassBaseCallerInfoArguments(
                    semanticModel.GetDeclaredSymbol(type, cancellationToken),
                    constructor?.Initializer?.ArgumentList ?? (baseType as PrimaryConstructorBaseTypeSyntax)?.ArgumentList ?? SyntaxFactory.ArgumentList(),
                    addedFile,
                    addedLine,
                    semanticModel,
                    cancellationToken);
            }

            // BatchFixer computes each action against the original solution. Update the chain in one action
            // so the new arguments bind even when only the calling constructor's fix is applied.
            MemberDeclarationSyntax? next = null;
            if (target?.Locations.FirstOrDefault() is { SourceTree: { } tree } location
                && semanticModel.Compilation.ContainsSyntaxTree(tree)
                && !HasCallerInfoParameters(target)
                && CanUpdateConstructor(target, location, semanticModel.Compilation))
            {
                if (document.Project.GetDocument(tree) is not { } targetDocument
                    || GetConstructorDeclaration(await tree.GetRootAsync(cancellationToken).ConfigureAwait(false), location.SourceSpan) is not { } chained)
                {
                    // A generated constructor cannot be edited. Do not apply just part of the chain.
                    return solutionEditor.OriginalSolution;
                }

                document = targetDocument;
                next = chained;
                update = AddMissingCallerInfoParameters(GetConstructorParameters(chained));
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

            if (constructor is not null)
            {
                ConstructorInitializerSyntax newInitializer = constructor.Initializer?.WithArgumentList(arguments)
                    ?? SyntaxFactory.ConstructorInitializer(SyntaxKind.BaseConstructorInitializer, arguments);
                editor.ReplaceNode(constructor, constructor.WithParameterList(updatedParameterList).WithInitializer(newInitializer));
            }
            else if (type.ParameterList is { } parameters)
            {
                // Replacing the entire primary type would discard changes to its secondary constructors.
                editor.ReplaceNode(parameters, updatedParameterList);
                if (baseType is not null)
                {
                    editor.ReplaceNode(baseType, baseType is PrimaryConstructorBaseTypeSyntax primaryBase
                        ? primaryBase.WithArgumentList(arguments)
                        : SyntaxFactory.PrimaryConstructorBaseType(baseType.Type.WithoutTrivia(), arguments).WithTriviaFrom(baseType));
                }
            }
            else
            {
                SyntaxNode newConstructor = editor.Generator.ConstructorDeclaration(
                    type.Identifier.ValueText,
                    updatedParameterList.Parameters,
                    Accessibility.Public,
                    DeclarationModifiers.None,
                    arguments.Arguments);
                editor.ReplaceNode(type, (node, generator) => generator.InsertMembers(node, 0, newConstructor));
            }

            if (next is null)
            {
                break;
            }

            declaration = next;
        }

        return solutionEditor.GetChangedSolution();
    }

    private static bool CanUpdateConstructor(IMethodSymbol constructor, Location location, Compilation compilation)
    {
        // Do not expand an edit to a constructor where the user suppressed MSTEST0057.
        var diagnostic = Diagnostic.Create(TestMethodAttributeShouldPropagateSourceInformationAnalyzer.Rule, location, constructor.ContainingType.Name);
        return CompilationWithAnalyzers.GetEffectiveDiagnostics([diagnostic], compilation).Any(d => !d.IsSuppressed);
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

    private static (ArgumentListSyntax Arguments, IMethodSymbol? Target) PassBaseCallerInfoArguments(
        INamedTypeSymbol? type,
        ArgumentListSyntax arguments,
        bool addedFile,
        bool addedLine,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        if (arguments.Arguments.Count == 0)
        {
            IMethodSymbol? target = GetBaseConstructorForEmptyInitializer(type, semanticModel.Compilation);
            return (PassCallerInfoArguments(arguments, target, addedFile, addedLine), target);
        }

        var bound = semanticModel.GetSymbolInfo(arguments.Parent!, cancellationToken).Symbol as IMethodSymbol;
        ArgumentListSyntax result = PassCallerInfoArguments(arguments, bound, addedFile, addedLine);
        if (bound is null || type?.BaseType is not { } baseType)
        {
            return (result, bound);
        }

        IParameterSymbol? file = GetCallerInfoParameter(bound, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerFilePathAttribute);
        IParameterSymbol? line = GetCallerInfoParameter(bound, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerLineNumberAttribute);
        if (file is not null && line is not null)
        {
            return (result, bound);
        }

        IParameterSymbol? existing = file ?? line;
        IMethodSymbol[] matches = [.. baseType.InstanceConstructors.Where(IsForwardingOverload)];
        if (matches is not [var overload])
        {
            return (result, bound);
        }

        if (existing is null)
        {
            return (PassCallerInfoArguments(arguments, overload, addedFile, addedLine), overload);
        }

        // The new slot may precede an already forwarded argument. Insert rather than replace it.
        (bool added, string attributeName, string parameterName) = file is null
            ? (addedFile, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerFilePathAttribute, CallerFilePathParameterName)
            : (addedLine, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerLineNumberAttribute, CallerLineNumberParameterName);
        ArgumentListSyntax updated = added && GetCallerInfoParameter(overload, attributeName) is { } parameter
            ? InsertCallerInfoArgument(result, parameter.Name, parameter.Ordinal, SyntaxFactory.IdentifierName(parameterName))
            : result;
        return (updated, overload);

        bool IsForwardingOverload(IMethodSymbol candidate)
        {
            if (candidate.Parameters.Length != bound.Parameters.Length + (existing is null ? 2 : 1)
                || GetCallerInfoParameter(candidate, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerFilePathAttribute) is not { } candidateFile
                || GetCallerInfoParameter(candidate, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerLineNumberAttribute) is not { } candidateLine
                || candidateFile.Ordinal == candidateLine.Ordinal
                || !semanticModel.Compilation.IsSymbolAccessibleWithin(candidate, type))
            {
                return false;
            }

            if (existing is null)
            {
                return candidateFile.Ordinal >= bound.Parameters.Length && candidateLine.Ordinal >= bound.Parameters.Length
                    && bound.Parameters.All(original => MatchesParameter(original, candidate.Parameters[original.Ordinal]));
            }

            // Removing just the new caller parameter must recover the original bindings.
            IParameterSymbol inserted = file is null ? candidateFile : candidateLine;
            IParameterSymbol retained = file is null ? candidateLine : candidateFile;
            ImmutableArray<IParameterSymbol> remaining = candidate.Parameters.RemoveAt(inserted.Ordinal);
            return remaining[existing.Ordinal].Ordinal == retained.Ordinal
                && bound.Parameters.All(original => MatchesParameter(original, remaining[original.Ordinal]));
        }

        bool MatchesParameter(IParameterSymbol original, IParameterSymbol candidate)
            => SymbolEqualityComparer.Default.Equals(original.Type, candidate.Type)
                && original.RefKind == candidate.RefKind
                && !original.IsParams
                && (!original.IsOptional || (candidate.IsOptional && original.HasExplicitDefaultValue && candidate.HasExplicitDefaultValue
                    && Equals(original.ExplicitDefaultValue, candidate.ExplicitDefaultValue)))
                && (original.Name == candidate.Name || !result.Arguments.Any(argument => argument.NameColon?.Name.Identifier.ValueText == original.Name));
    }

    private static IMethodSymbol? GetBaseConstructorForEmptyInitializer(INamedTypeSymbol? type, Compilation compilation)
    {
        if (type?.BaseType is not { } baseType)
        {
            return null;
        }

        // An empty base call prefers the parameterless overload, but it cannot forward caller information.
        // Switch only when there is a unique accessible overload that can accept both values on its own.
        IMethodSymbol[] candidates = [.. baseType.InstanceConstructors.Where(IsAccessibleWithoutArguments)];
        if (candidates.FirstOrDefault(constructor => constructor.Parameters.IsEmpty) is { } parameterlessConstructor)
        {
            IMethodSymbol[] forwarding = [.. candidates.Where(HasCallerInfoParameters)];
            return forwarding.Length == 1 ? forwarding[0] : parameterlessConstructor;
        }

        return candidates.Length == 1 ? candidates[0] : null;

        bool IsAccessibleWithoutArguments(IMethodSymbol constructor)
            => constructor.Parameters.All(parameter => parameter.IsOptional || parameter.IsParams)
                && compilation.IsSymbolAccessibleWithin(constructor, type);
    }

    private static bool HasCallerInfoParameters(IMethodSymbol constructor)
        => GetCallerInfoParameter(constructor, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerFilePathAttribute) is { } file
            && GetCallerInfoParameter(constructor, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerLineNumberAttribute) is { } line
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

        // A later positional argument means any earlier named arguments are in position.
        // Insert before it so it still binds to the same parameter after the signature change.
        if (baseParameterOrdinal <= arguments.Count
            && (arguments.Take(baseParameterOrdinal).All(argument => argument.NameColon is null)
                || arguments.Skip(baseParameterOrdinal).Any(argument => argument.NameColon is null)))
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
