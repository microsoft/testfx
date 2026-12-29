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
using Microsoft.CodeAnalysis.Text;

using MSTest.Analyzers.Helpers;

namespace MSTest.Analyzers;

/// <summary>
/// Code fixer for <see cref="PreferAssertFailOverAlwaysFalseConditionsAnalyzer"/>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(PreferAssertFailOverAlwaysFalseConditionsFixer))]
[Shared]
public sealed class PreferAssertFailOverAlwaysFalseConditionsFixer : CodeFixProvider
{
    /// <inheritdoc />
    public sealed override ImmutableArray<string> FixableDiagnosticIds { get; }
        = [DiagnosticIds.PreferAssertFailOverAlwaysFalseConditionsRuleId];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
        // See https://github.com/dotnet/roslyn/blob/main/docs/analyzers/FixAllProvider.md for more information on Fix All Providers
        => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        Diagnostic diagnostic = context.Diagnostics[0];
        TextSpan diagnosticSpan = diagnostic.Location.SourceSpan;

        // Stryker disable once Boolean : ConfigureAwait only changes which context resumes the continuation; the fix result is identical.
        SyntaxNode root = await context.Document.GetRequiredSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root.FindNode(diagnosticSpan) is not InvocationExpressionSyntax invocationExpr
            || invocationExpr.ArgumentList.Arguments.Any(argument => argument.RefKindKeyword.Kind() is SyntaxKind.RefKeyword or SyntaxKind.OutKeyword or SyntaxKind.InKeyword)
            || invocationExpr.ArgumentList.Arguments.Any(argument => argument.DescendantNodes().Any(node =>
                node is SingleVariableDesignationSyntax or AssignmentExpressionSyntax
                || (node is ArgumentSyntax nestedArgument && nestedArgument.RefKindKeyword.Kind() is SyntaxKind.RefKeyword or SyntaxKind.OutKeyword or SyntaxKind.InKeyword))))
        {
            return;
        }

        // Stryker disable once Linq : the analyzer reports one diagnostic per invocation, so Any and All agree on the single-element collection.
        if (context.Diagnostics.Any(d => !d.Properties.ContainsKey(DiagnosticDescriptorHelper.CannotFixPropertyKey)))
        {
            context.RegisterCodeFix(
                CodeAction.Create(
                    CodeFixResources.ReplaceWithFailAssertionFix,
                    ct => UseAssertFailAsync(context.Document, invocationExpr, diagnostic.AdditionalLocations, ct),
                    nameof(PreferAssertFailOverAlwaysFalseConditionsFixer)),
                context.Diagnostics);
        }
    }

    private static async Task<Document> UseAssertFailAsync(Document document, InvocationExpressionSyntax invocationExpr, IReadOnlyList<Location> additionalLocations, CancellationToken cancellationToken)
    {
        // Stryker disable once Statement : cancellation check only; removing it does not change the produced document.
        cancellationToken.ThrowIfCancellationRequested();

        // Stryker disable once Boolean : ConfigureAwait only changes which context resumes the continuation; the fix result is identical.
        DocumentEditor editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);
        SyntaxGenerator generator = editor.Generator;

        ExpressionSyntax failExpression = invocationExpr.Expression is MemberAccessExpressionSyntax memberAccess
            ? memberAccess.WithName(SyntaxFactory.IdentifierName("Fail").WithTriviaFrom(memberAccess.Name))
            : SyntaxFactory.ParseExpression($"global::{WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingAssert}.Fail")
                .WithTriviaFrom(invocationExpr.Expression);
        var newInvocationExpr = (InvocationExpressionSyntax)generator.InvocationExpression(failExpression);

        if (additionalLocations.Count >= 1)
        {
            IEnumerable<ArgumentSyntax> arguments = additionalLocations.Select(location => (ArgumentSyntax)invocationExpr.FindNode(location.SourceSpan));
            newInvocationExpr = newInvocationExpr.WithArgumentList(
                SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(arguments))
                    .WithOpenParenToken(invocationExpr.ArgumentList.OpenParenToken)
                    .WithCloseParenToken(invocationExpr.ArgumentList.CloseParenToken));
        }

        editor.ReplaceNode(invocationExpr, newInvocationExpr);

        return editor.GetChangedDocument();
    }
}
