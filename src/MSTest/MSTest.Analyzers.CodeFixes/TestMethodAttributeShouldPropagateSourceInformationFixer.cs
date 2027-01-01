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
            RegisterCodeFix(c => AddCallerInfoParametersAsync(context.Document, constructorDeclaration, root, c));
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

        void RegisterCodeFix(Func<CancellationToken, Task<Document>> createChangedDocument)
            => context.RegisterCodeFix(
                CodeAction.Create(
                    title: CodeFixResources.AddCallerInfoParametersFix,
                    createChangedDocument: createChangedDocument,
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

    private static async Task<Document> AddCallerInfoParametersAsync(Document document, ConstructorDeclarationSyntax constructorDeclaration, SyntaxNode root, CancellationToken cancellationToken)
    {
        (ParameterListSyntax updatedParameterList, bool addedCallerFilePath, bool addedCallerLineNumber) = AddMissingCallerInfoParameters(constructorDeclaration.ParameterList);

        // Stryker disable once Boolean : ConfigureAwait only selects the continuation context; the produced fix is identical.
        SemanticModel? semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        IMethodSymbol? baseConstructor = constructorDeclaration.Initializer is { } existingInitializer
            ? semanticModel?.GetSymbolInfo(existingInitializer, cancellationToken).Symbol as IMethodSymbol
            : GetImplicitBaseConstructor(semanticModel?.GetDeclaredSymbol(constructorDeclaration, cancellationToken)?.ContainingType);

        ConstructorInitializerSyntax initializer = constructorDeclaration.Initializer
            ?? SyntaxFactory.ConstructorInitializer(SyntaxKind.BaseConstructorInitializer, SyntaxFactory.ArgumentList());
        initializer = initializer.WithArgumentList(
            PassCallerInfoArguments(initializer.ArgumentList, baseConstructor, addedCallerFilePath, addedCallerLineNumber));

        ConstructorDeclarationSyntax newConstructor = constructorDeclaration
            .WithParameterList(updatedParameterList)
            .WithInitializer(initializer);

        return document.WithSyntaxRoot(root.ReplaceNode(constructorDeclaration, newConstructor));
    }

    private static async Task<Document> AddCallerInfoParametersToPrimaryConstructorAsync(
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
            SemanticModel? semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            PrimaryConstructorBaseTypeSyntax newBaseType = baseType is PrimaryConstructorBaseTypeSyntax primaryConstructorBaseType
                ? primaryConstructorBaseType.WithArgumentList(PassCallerInfoArguments(
                    primaryConstructorBaseType.ArgumentList,
                    semanticModel?.GetSymbolInfo(primaryConstructorBaseType, cancellationToken).Symbol as IMethodSymbol,
                    addedCallerFilePath,
                    addedCallerLineNumber))
                : SyntaxFactory.PrimaryConstructorBaseType(
                    baseType.Type.WithoutTrivia(),
                    PassCallerInfoArguments(
                        SyntaxFactory.ArgumentList(),
                        GetImplicitBaseConstructor(semanticModel?.GetDeclaredSymbol(typeDeclaration, cancellationToken)),
                        addedCallerFilePath,
                        addedCallerLineNumber))
                    .WithTriviaFrom(baseType);

            newTypeDeclaration = newTypeDeclaration.WithBaseList(baseList.WithTypes(baseList.Types.Replace(baseType, newBaseType)));
        }

        return document.WithSyntaxRoot(root.ReplaceNode(typeDeclaration, newTypeDeclaration));
    }

    private static Task<Document> AddCallerInfoParametersAsync(Document document, BaseTypeDeclarationSyntax typeDeclarationSyntax, SyntaxNode root)
    {
        var generator = SyntaxGenerator.GetGenerator(document);
        SyntaxNode constructor = generator.ConstructorDeclaration(
            typeDeclarationSyntax.Identifier.ValueText,
            [GetNewParameter("CallerFilePath"), GetNewParameter("CallerLineNumber")],
            Accessibility.Public,
            DeclarationModifiers.None,
            [SyntaxFactory.IdentifierName(CallerFilePathParameterName), SyntaxFactory.IdentifierName(CallerLineNumberParameterName)]);

        return Task.FromResult(document.WithSyntaxRoot(root.ReplaceNode(typeDeclarationSyntax, generator.InsertMembers(typeDeclarationSyntax, 0, constructor))));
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

    // Returns the base constructor an implicit 'base()' call binds to, when it can be determined.
    private static IMethodSymbol? GetImplicitBaseConstructor(INamedTypeSymbol? type)
    {
        if (type?.BaseType is not { } baseType)
        {
            return null;
        }

        if (baseType.InstanceConstructors.FirstOrDefault(constructor => constructor.Parameters.IsEmpty) is { } parameterlessConstructor)
        {
            return parameterlessConstructor;
        }

        IMethodSymbol[] candidates = [.. baseType.InstanceConstructors.Where(constructor => constructor.Parameters.All(parameter => parameter.IsOptional || parameter.IsParams))];
        return candidates.Length == 1 ? candidates[0] : null;
    }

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
            if (baseConstructor.Parameters.FirstOrDefault(parameter => parameter.GetAttributes()
                .Any(attribute => attribute.AttributeClass?.ToDisplayString() == callerInfoAttributeName)) is not { } baseParameter)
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

        // A positional argument is only valid at the position of its parameter, after the other positional
        // arguments and before the named ones. Otherwise, the argument is passed by name at the end.
        return baseParameterOrdinal <= arguments.Count
            && arguments.Take(baseParameterOrdinal).All(argument => argument.NameColon is null)
            && arguments.Skip(baseParameterOrdinal).All(argument => argument.NameColon is not null)
            ? argumentList.WithArguments(arguments.Insert(baseParameterOrdinal, SyntaxFactory.Argument(newParameterReference)))
            : argumentList.WithArguments(arguments.Add(
                SyntaxFactory.Argument(SyntaxFactory.NameColon(baseParameterName), default, newParameterReference)));
    }
}
