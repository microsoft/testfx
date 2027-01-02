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
        => FixAllProvider.Create(static async (context, document, diagnostics)
            => await AddCallerInfoParametersAsync(document, diagnostics, context.CancellationToken).ConfigureAwait(false));

    /// <inheritdoc />
    public override Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        Diagnostic diagnostic = context.Diagnostics[0];
        context.RegisterCodeFix(
            CodeAction.Create(
                title: CodeFixResources.AddCallerInfoParametersFix,
                createChangedDocument: c => AddCallerInfoParametersAsync(context.Document, [diagnostic], c),
                equivalenceKey: nameof(TestMethodAttributeShouldPropagateSourceInformationFixer)),
            diagnostic);

        return Task.CompletedTask;
    }

    private static async Task<Document> AddCallerInfoParametersAsync(Document document, ImmutableArray<Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        SyntaxNode root = await document.GetRequiredSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        SemanticModel semanticModel = await document.GetRequiredSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        var declarations = diagnostics.Select(diagnostic => root.FindToken(diagnostic.Location.SourceSpan.Start).Parent!).ToImmutableHashSet();

        return document.WithSyntaxRoot(root.ReplaceNodes(declarations, (original, rewritten) => original switch
        {
            ConstructorDeclarationSyntax constructor => UpdateConstructor(constructor, semanticModel, declarations, cancellationToken),
            // Adding another constructor next to a primary constructor does not compile unless it chains to it (CS8862).
            TypeDeclarationSyntax { ParameterList: not null } type => UpdatePrimaryConstructor(type, (TypeDeclarationSyntax)rewritten, semanticModel, cancellationToken),
            BaseTypeDeclarationSyntax => AddConstructor(document, (BaseTypeDeclarationSyntax)rewritten),
            _ => rewritten,
        }));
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

    private static ConstructorDeclarationSyntax UpdateConstructor(
        ConstructorDeclarationSyntax constructorDeclaration,
        SemanticModel semanticModel,
        ImmutableHashSet<SyntaxNode> declarations,
        CancellationToken cancellationToken)
    {
        (ParameterListSyntax updatedParameterList, bool addedCallerFilePath, bool addedCallerLineNumber) = AddMissingCallerInfoParameters(constructorDeclaration.ParameterList);

        ConstructorInitializerSyntax initializer = constructorDeclaration.Initializer
            ?? SyntaxFactory.ConstructorInitializer(SyntaxKind.BaseConstructorInitializer, SyntaxFactory.ArgumentList());
        IMethodSymbol? targetConstructor = constructorDeclaration.Initializer is not null
            ? semanticModel.GetSymbolInfo(initializer, cancellationToken).Symbol as IMethodSymbol
            : GetImplicitBaseConstructor(semanticModel.GetDeclaredSymbol(constructorDeclaration, cancellationToken)?.ContainingType);

        ParameterListSyntax? updatedTarget = null;
        if (initializer.IsKind(SyntaxKind.BaseConstructorInitializer))
        {
            targetConstructor = GetForwardingOverload(targetConstructor, semanticModel, constructorDeclaration.ParameterList.SpanStart);
        }
        else if (targetConstructor?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken) is { } target
            && declarations.Contains(target))
        {
            // The semantic model still describes the old this(...) target. Only use its new signature
            // when the target is getting fixed in the same batch.
            updatedTarget = target switch
            {
                ConstructorDeclarationSyntax constructor => AddMissingCallerInfoParameters(constructor.ParameterList).ParameterList,
                TypeDeclarationSyntax { ParameterList: { } parameters } => AddMissingCallerInfoParameters(parameters).ParameterList,
                _ => null,
            };
        }

        initializer = initializer.WithArgumentList(
            PassCallerInfoArguments(initializer.ArgumentList, targetConstructor, addedCallerFilePath, addedCallerLineNumber, updatedTarget));

        return constructorDeclaration
            .WithParameterList(updatedParameterList)
            .WithInitializer(initializer);
    }

    private static TypeDeclarationSyntax UpdatePrimaryConstructor(
        TypeDeclarationSyntax typeDeclaration,
        TypeDeclarationSyntax rewritten,
        SemanticModel semanticModel,
        CancellationToken cancellationToken)
    {
        (ParameterListSyntax updatedParameterList, bool addedCallerFilePath, bool addedCallerLineNumber) = AddMissingCallerInfoParameters(typeDeclaration.ParameterList!);
        TypeDeclarationSyntax newTypeDeclaration = rewritten.WithParameterList(updatedParameterList);

        // The base class is always the first entry of the base list.
        if (typeDeclaration.BaseList is { Types: [BaseTypeSyntax baseType, ..] } baseList)
        {
            var primaryBase = baseType as PrimaryConstructorBaseTypeSyntax;
            IMethodSymbol? baseConstructor = primaryBase is not null
                ? semanticModel.GetSymbolInfo(primaryBase, cancellationToken).Symbol as IMethodSymbol
                : GetImplicitBaseConstructor(semanticModel.GetDeclaredSymbol(typeDeclaration, cancellationToken));
            baseConstructor = GetForwardingOverload(baseConstructor, semanticModel, baseType.SpanStart);
            ArgumentListSyntax arguments = PassCallerInfoArguments(primaryBase?.ArgumentList ?? SyntaxFactory.ArgumentList(), baseConstructor, addedCallerFilePath, addedCallerLineNumber);
            PrimaryConstructorBaseTypeSyntax newBaseType = primaryBase?.WithArgumentList(arguments)
                ?? SyntaxFactory.PrimaryConstructorBaseType(baseType.Type.WithoutTrivia(), arguments).WithTriviaFrom(baseType);

            newTypeDeclaration = newTypeDeclaration.WithBaseList(baseList.WithTypes(baseList.Types.Replace(baseType, newBaseType)));
        }

        return newTypeDeclaration;
    }

    private static SyntaxNode AddConstructor(Document document, BaseTypeDeclarationSyntax typeDeclarationSyntax)
    {
        var generator = SyntaxGenerator.GetGenerator(document);
        SyntaxNode constructor = generator.ConstructorDeclaration(
            typeDeclarationSyntax.Identifier.ValueText,
            [GetNewParameter("CallerFilePath"), GetNewParameter("CallerLineNumber")],
            Accessibility.Public,
            DeclarationModifiers.None,
            [SyntaxFactory.IdentifierName(CallerFilePathParameterName), SyntaxFactory.IdentifierName(CallerLineNumberParameterName)]);

        return generator.InsertMembers(typeDeclarationSyntax, 0, constructor);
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

    private static IMethodSymbol? GetForwardingOverload(IMethodSymbol? constructor, SemanticModel semanticModel, int position)
    {
        // An empty base() prefers a parameterless constructor over an overload with optional caller info.
        if (constructor is not { Parameters.IsEmpty: true })
        {
            return constructor;
        }

        IMethodSymbol[] candidates =
        [
            .. constructor.ContainingType.InstanceConstructors.Where(candidate =>
                candidate.Parameters.All(parameter => parameter.IsOptional || parameter.IsParams)
                && GetCallerInfoParameter(candidate, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerFilePathAttribute) is not null
                && GetCallerInfoParameter(candidate, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerLineNumberAttribute) is not null
                && semanticModel.IsAccessible(position, candidate)),
        ];
        return candidates.Length == 1 ? candidates[0] : constructor;
    }

    private static IParameterSymbol? GetCallerInfoParameter(IMethodSymbol constructor, string attributeName)
        => constructor.Parameters.FirstOrDefault(parameter => parameter.GetAttributes()
            .Any(attribute => attribute.AttributeClass?.ToDisplayString() == attributeName));

    private static ArgumentListSyntax PassCallerInfoArguments(
        ArgumentListSyntax argumentList,
        IMethodSymbol? targetConstructor,
        bool passCallerFilePath,
        bool passCallerLineNumber,
        ParameterListSyntax? updatedTarget = null)
    {
        if (passCallerFilePath)
        {
            argumentList = PassCallerInfoArgument(argumentList, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerFilePathAttribute,
                CallerFilePathParameterName, updatedTarget is null ? 0 : GetCallerFilePathParameterIndex(updatedTarget));
        }

        if (passCallerLineNumber)
        {
            argumentList = PassCallerInfoArgument(argumentList, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerLineNumberAttribute,
                CallerLineNumberParameterName, updatedTarget is null ? 1 : GetCallerLineNumberParameterIndex(updatedTarget));
        }

        return argumentList;

        ArgumentListSyntax PassCallerInfoArgument(ArgumentListSyntax arguments, string attributeName, string newParameterName, int ordinal)
        {
            if (updatedTarget is not null)
            {
                return SetArgument(arguments, newParameterName, updatedTarget.Parameters[ordinal].Identifier.ValueText, ordinal);
            }

            // When the base constructor cannot be resolved, assume the shape of the TestMethodAttribute constructor.
            return targetConstructor is null
                ? SetArgument(arguments, newParameterName, newParameterName, ordinal)
                : GetCallerInfoParameter(targetConstructor, attributeName) is { } parameter
                    ? SetArgument(arguments, newParameterName, parameter.Name, parameter.Ordinal)
                    : arguments;
        }
    }

    private static ArgumentListSyntax SetArgument(ArgumentListSyntax argumentList, string newParameterName, string baseParameterName, int baseParameterOrdinal)
    {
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
                SyntaxFactory.Argument(CreateNameColon(baseParameterName), default, newParameterReference)));

        static NameColonSyntax CreateNameColon(string name)
            => SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None
                ? SyntaxFactory.NameColon(name)
                : SyntaxFactory.NameColon(SyntaxFactory.IdentifierName(SyntaxFactory.VerbatimIdentifier(default, name, name, default)));
    }
}
