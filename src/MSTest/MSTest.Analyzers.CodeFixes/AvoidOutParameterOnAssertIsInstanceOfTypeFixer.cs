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

namespace MSTest.Analyzers;

/// <summary>
/// Code fixer for CS1615: Argument should not be passed with the 'out' keyword when using Assert.IsInstanceOfType.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AvoidOutParameterOnAssertIsInstanceOfTypeFixer))]
[Shared]
public sealed class AvoidOutParameterOnAssertIsInstanceOfTypeFixer : CodeFixProvider
{
    /// <inheritdoc />
    public sealed override ImmutableArray<string> FixableDiagnosticIds { get; }
        = ["CS1615"];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
        // See https://github.com/dotnet/roslyn/blob/main/docs/analyzers/FixAllProvider.md for more information on Fix All Providers
        => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        // Stryker disable once Boolean : ConfigureAwait only changes which context resumes the continuation; the fix result is identical.
        SyntaxNode root = await context.Document.GetRequiredSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        // Stryker disable once Boolean : CS1615 is reported on the argument expression, and no ancestor or descendant node shares that exact span.
        SyntaxNode diagnosticNode = root.FindNode(context.Span, getInnermostNodeForTie: false);

        // CS1615 is reported on the argument expression, never on the argument itself.
        var outArgument = diagnosticNode.Parent as ArgumentSyntax;
        if ((outArgument?.Parent as ArgumentListSyntax)?.Parent is not InvocationExpressionSyntax invocation)
        {
            return;
        }

        if (!IsAssertIsInstanceOfTypeCall(invocation))
        {
            return;
        }

        (SyntaxToken? variableIdentifier, TypeSyntax? type) = ExtractVariableIdentifierAndType(outArgument);
        if (variableIdentifier is not { } identifier)
        {
            return;
        }

        context.RegisterCodeFix(
            CodeAction.Create(
                title: CodeFixResources.AvoidOutParameterOnAssertIsInstanceOfTypeFix,
                createChangedDocument: ct => FixIsInstanceOfTypeCallAsync(context.Document, invocation, outArgument, identifier, type, ct),
                equivalenceKey: nameof(AvoidOutParameterOnAssertIsInstanceOfTypeFixer)),
            context.Diagnostics);
    }

    private static bool IsAssertIsInstanceOfTypeCall(InvocationExpressionSyntax invocation)
        => invocation.Expression is MemberAccessExpressionSyntax
        {
            Name: GenericNameSyntax { Identifier.ValueText: "IsInstanceOfType" },
            Expression: IdentifierNameSyntax { Identifier.ValueText: "Assert" } or
                        MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Assert" },
        };

    // The identifier token text is reused as-is so that verbatim identifiers such as '@class' keep their '@'.
    // Its trivia is replaced with elastic markers so that the formatter lays out the new statement as before.
    private static (SyntaxToken? VariableIdentifier, TypeSyntax? TypeSyntax) ExtractVariableIdentifierAndType(ArgumentSyntax outArgument)
        => outArgument.Expression switch
        {
            DeclarationExpressionSyntax { Type: { } type, Designation: SingleVariableDesignationSyntax singleVar } => (WithElasticTrivia(singleVar.Identifier), type),
            IdentifierNameSyntax identifierName => (WithElasticTrivia(identifierName.Identifier), null),
            _ => (null, null),
        };

    private static SyntaxToken WithElasticTrivia(SyntaxToken token)
        => token.WithLeadingTrivia(SyntaxFactory.ElasticMarker).WithTrailingTrivia(SyntaxFactory.ElasticMarker);

    private static async Task<Document> FixIsInstanceOfTypeCallAsync(
        Document document,
        InvocationExpressionSyntax invocation,
        ArgumentSyntax outArgument,
        SyntaxToken variableIdentifier,
        TypeSyntax? type,
        CancellationToken cancellationToken)
    {
        // Stryker disable once Boolean : ConfigureAwait only changes which context resumes the continuation; the fix result is identical.
        DocumentEditor editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);

        InvocationExpressionSyntax newInvocation = invocation
            .WithArgumentList(invocation.ArgumentList.WithArguments(invocation.ArgumentList.Arguments.Remove(outArgument)))
            .WithoutLeadingTrivia();

        if (type is not null)
        {
            if (invocation.Parent is not ExpressionStatementSyntax expressionStatement)
            {
                return document;
            }

            VariableDeclarationSyntax variableDeclaration = SyntaxFactory.VariableDeclaration(
                type)
                .WithVariables(SyntaxFactory.SingletonSeparatedList(
                    SyntaxFactory.VariableDeclarator(variableIdentifier)
                        .WithInitializer(SyntaxFactory.EqualsValueClause(newInvocation))));

            LocalDeclarationStatementSyntax declarationStatement = SyntaxFactory.LocalDeclarationStatement(variableDeclaration);

            editor.ReplaceNode(expressionStatement, declarationStatement.WithTriviaFrom(expressionStatement));

            return editor.GetChangedDocument();
        }

        editor.ReplaceNode(invocation, SyntaxFactory.AssignmentExpression(
            SyntaxKind.SimpleAssignmentExpression,
            SyntaxFactory.IdentifierName(variableIdentifier),
            newInvocation).WithLeadingTrivia(invocation.GetLeadingTrivia()));

        return editor.GetChangedDocument();
    }
}
