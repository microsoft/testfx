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

using MSTest.Analyzers.Helpers;

namespace MSTest.Analyzers;

/// <summary>
/// Code fix for MSTEST0023: Do not negate boolean assertions.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(DoNotNegateBooleanAssertionFixer))]
[Shared]
public sealed class DoNotNegateBooleanAssertionFixer : CodeFixProvider
{
    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds { get; }
        = [DiagnosticIds.DoNotNegateBooleanAssertionRuleId];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
        => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        Diagnostic diagnostic = context.Diagnostics[0];
        // Stryker disable once Boolean : ConfigureAwait only changes which context resumes the continuation; the fix result is identical.
        SyntaxNode root = await context.Document.GetRequiredSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        // Stryker disable once Boolean : the diagnostic span is an invocation statement expression, and no ancestor or descendant node shares that exact span.
        SyntaxNode node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);

        if (node is not InvocationExpressionSyntax invocation)
        {
            return;
        }

        // Get the proper assert method name from diagnostic properties
        if (!diagnostic.Properties.TryGetValue(DoNotNegateBooleanAssertionAnalyzer.ProperAssertMethodNameKey, out string? properAssertMethodName) ||
            properAssertMethodName is null)
        {
            return;
        }

        // Find the argument node that corresponds to the additional location
        SyntaxNode? argumentNode = root.FindNode(diagnostic.AdditionalLocations[0].SourceSpan);

        while (argumentNode is not null and not ArgumentSyntax)
        {
            argumentNode = argumentNode.Parent;
        }

        if (argumentNode is not ArgumentSyntax conditionArgument)
        {
            return;
        }

        string title = string.Format(CultureInfo.InvariantCulture, Resources.DoNotNegateBooleanAssertionFix, properAssertMethodName);
        context.RegisterCodeFix(
            CodeAction.Create(
                title,
                cancellationToken => FixNegatedAssertionAsync(context.Document, invocation, conditionArgument, cancellationToken),
                equivalenceKey: nameof(DoNotNegateBooleanAssertionFixer)),
            diagnostic);
    }

    private static async Task<Document> FixNegatedAssertionAsync(
        Document document,
        InvocationExpressionSyntax invocation,
        ArgumentSyntax conditionArgument,
        CancellationToken cancellationToken)
    {
        // Stryker disable once Boolean : ConfigureAwait only changes which context resumes the continuation; the fix result is identical.
        DocumentEditor editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);

        // Get the member access expression (Assert.IsTrue or Assert.IsFalse)
        if (invocation.Expression is not MemberAccessExpressionSyntax memberAccess)
        {
            return document;
        }

        ExpressionSyntax argumentExpression = conditionArgument.Expression;

        // Start with the CURRENT method name
        string currentMethodName = memberAccess.Name.Identifier.ValueText;
        ExpressionSyntax currentExpression = argumentExpression;

        // Iteratively remove negations one at a time
        while (true)
        {
            ExpressionSyntax unnegatedExpression = RemoveNegation(currentExpression);

            // If no negation was removed, we're done
            if (unnegatedExpression == currentExpression)
            {
                break;
            }

            // A negation was removed, so flip the method name
            currentMethodName = currentMethodName == "IsTrue" ? "IsFalse" : "IsTrue";
            currentExpression = unnegatedExpression;
        }

        // If no negation was removed, the method name was not flipped either, so there is nothing to change.
        if (currentExpression == argumentExpression)
        {
            return document;
        }

        // Create the new method name identifier
        IdentifierNameSyntax newMethodName = SyntaxFactory.IdentifierName(currentMethodName);

        // Create the new member access expression
        MemberAccessExpressionSyntax newMemberAccess = memberAccess.WithName(newMethodName);

        // Create the new argument with the unnegated expression, preserving trivia
        ArgumentSyntax newArgument = conditionArgument.WithExpression(
            currentExpression.WithLeadingTrivia(argumentExpression.GetLeadingTrivia()));

        // Find the index of the condition argument in the invocation's argument list
        int conditionArgumentIndex = invocation.ArgumentList.Arguments.IndexOf(conditionArgument);

        if (conditionArgumentIndex == -1)
        {
            return document;
        }

        // Replace the condition argument in the arguments list
        SeparatedSyntaxList<ArgumentSyntax> newArguments = invocation.ArgumentList.Arguments.Replace(
            invocation.ArgumentList.Arguments[conditionArgumentIndex],
            newArgument);
        ArgumentListSyntax newArgumentList = invocation.ArgumentList.WithArguments(newArguments);

        // Create the new invocation expression
        InvocationExpressionSyntax newInvocation = invocation
            .WithExpression(newMemberAccess)
            .WithArgumentList(newArgumentList);

        // Replace the old invocation with the new one
        editor.ReplaceNode(invocation, newInvocation);

        return editor.GetChangedDocument();
    }

    private static ExpressionSyntax RemoveNegation(ExpressionSyntax expression)
    {
        // Handle parenthesized expressions - unwrap to find the negation
        if (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            // Check if what's inside is a negation
            if (parenthesized.Expression is PrefixUnaryExpressionSyntax { OperatorToken.RawKind: (int)SyntaxKind.ExclamationToken } innerPrefixUnary)
            {
                // Remove the parentheses and the negation, return the operand (unwrapped)
                return UnwrapParentheses(innerPrefixUnary.Operand);
            }

            // Recursively check inside parentheses
            ExpressionSyntax inner = RemoveNegation(parenthesized.Expression);
            if (inner != parenthesized.Expression)
            {
                // We removed a negation from inside - return without the outer parentheses (unwrapped)
                return UnwrapParentheses(inner);
            }

            // No negation inside, return as-is
            return expression;
        }

        // Handle logical not operator (!) - remove ONLY this one negation
        if (expression is PrefixUnaryExpressionSyntax { OperatorToken.RawKind: (int)SyntaxKind.ExclamationToken } prefixUnary)
        {
            // Return the operand directly (unwrapped)
            return UnwrapParentheses(prefixUnary.Operand);
        }

        return expression;
    }

    private static ExpressionSyntax UnwrapParentheses(ExpressionSyntax expression)
    {
        // Recursively unwrap all unnecessary parentheses
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }
}
