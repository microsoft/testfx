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
using Microsoft.CodeAnalysis.Text;

using MSTest.Analyzers.Helpers;

namespace MSTest.Analyzers;

/// <summary>
/// Code fixer for <see cref="AssertionArgsShouldBePassedInCorrectOrderAnalyzer"/>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AssertionArgsShouldBePassedInCorrectOrderFixer))]
[Shared]
public sealed class AssertionArgsShouldBePassedInCorrectOrderFixer : CodeFixProvider
{
    /// <inheritdoc />
    public sealed override ImmutableArray<string> FixableDiagnosticIds { get; }
        = [DiagnosticIds.AssertionArgsShouldBePassedInCorrectOrderRuleId];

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
        if (root.FindNode(diagnosticSpan) is not InvocationExpressionSyntax invocationExpr)
        {
            return;
        }

        // Stryker disable once Linq : the analyzer reports one diagnostic per invocation, so Any and All agree on the single-element collection.
        if (context.Diagnostics.Any(d => !d.Properties.ContainsKey(DiagnosticDescriptorHelper.CannotFixPropertyKey)))
        {
            context.RegisterCodeFix(
                CodeAction.Create(
                    CodeFixResources.FixAssertionArgsOrder,
                    ct => SwapArgumentsAsync(context.Document, root, invocationExpr, ct),
                    nameof(AssertionArgsShouldBePassedInCorrectOrderFixer)),
                context.Diagnostics);
        }
    }

    private static Task<Document> SwapArgumentsAsync(Document document, SyntaxNode root, InvocationExpressionSyntax invocationExpr, CancellationToken cancellationToken)
    {
        // Stryker disable once Statement : cancellation check only; removing it does not change the produced document.
        cancellationToken.ThrowIfCancellationRequested();

        SeparatedSyntaxList<ArgumentSyntax> arguments = invocationExpr.ArgumentList.Arguments;

        ArgumentSyntax? expectedArg = arguments.FirstOrDefault(IsExpectedArgument);
        ArgumentSyntax? actualArg = arguments.FirstOrDefault(IsActualArgument);

        // Handle positional arguments if named arguments are not found
        if (expectedArg is null || actualArg is null)
        {
            expectedArg = arguments[0];
            actualArg = arguments[1];
        }

        var newArguments = arguments.ToList();
        int expectedIndex = arguments.IndexOf(expectedArg);
        int actualIndex = arguments.IndexOf(actualArg);

        newArguments[expectedIndex] = expectedArg.WithExpression(actualArg.Expression);
        newArguments[actualIndex] = actualArg.WithExpression(expectedArg.Expression);

        ArgumentListSyntax newArgumentList = invocationExpr.ArgumentList.WithArguments(SyntaxFactory.SeparatedList(newArguments));
        InvocationExpressionSyntax newInvocationExpr = invocationExpr.WithArgumentList(newArgumentList);
        SyntaxNode newRoot = root.ReplaceNode(invocationExpr, newInvocationExpr);

        return Task.FromResult(document.WithSyntaxRoot(newRoot));
    }

    private static bool IsActualArgument(ArgumentSyntax argument) =>
        string.Equals(argument.NameColon?.Name.Identifier.Text, "actual", StringComparison.Ordinal);

    private static bool IsExpectedArgument(ArgumentSyntax argument) =>
        string.Equals(argument.NameColon?.Name.Identifier.Text, "expected", StringComparison.Ordinal)
        || string.Equals(argument.NameColon?.Name.Identifier.Text, "notExpected", StringComparison.Ordinal);
}
