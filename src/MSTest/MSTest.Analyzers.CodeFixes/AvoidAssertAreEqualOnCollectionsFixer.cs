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
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Operations;

using MSTest.Analyzers.Helpers;

namespace MSTest.Analyzers;

/// <summary>
/// Code fixer for <see cref="AvoidAssertAreEqualOnCollectionsAnalyzer"/>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AvoidAssertAreEqualOnCollectionsFixer))]
[Shared]
public sealed class AvoidAssertAreEqualOnCollectionsFixer : CodeFixProvider
{
    /// <inheritdoc />
    public sealed override ImmutableArray<string> FixableDiagnosticIds { get; }
        = [DiagnosticIds.AvoidAssertAreEqualOnCollectionsRuleId];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
        => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        // Stryker disable once Boolean : ConfigureAwait only changes which context resumes the continuation; the fix result is identical.
        SyntaxNode root = await context.Document.GetRequiredSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        Diagnostic diagnostic = context.Diagnostics[0];
        // Stryker disable once Boolean : the diagnostic span is an invocation statement expression, and no ancestor or descendant node shares that exact span.
        SyntaxNode diagnosticNode = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
        if (diagnosticNode is not InvocationExpressionSyntax invocation)
        {
            // Stryker disable once Statement,String : debug-only diagnostic for an unreachable shape; it has no effect on the fix result.
            Debug.Fail($"Is this an interesting scenario where IInvocationOperation for Assert call isn't associated with InvocationExpressionSyntax? SyntaxNode type: '{diagnosticNode.GetType()}', Text: '{diagnosticNode.GetText()}'");
            return;
        }

        // Stryker disable once Boolean : ConfigureAwait only changes which context resumes the continuation; the fix result is identical.
        SemanticModel semanticModel = await context.Document.GetRequiredSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (semanticModel.GetOperation(invocation, context.CancellationToken) is not IInvocationOperation invocationOperation ||
            !TryCreateReplacementContext(invocationOperation, semanticModel, out ReplacementContext replacementContext))
        {
            return;
        }

        // Intentionally only two code actions are offered: ordered element-wise comparison
        // ('Assert.AreSequenceEqual') and deep structural comparison ('Assert.AreEquivalent').
        // An 'Assert.AreSequenceEqual(..., SequenceOrder.InAnyOrder)' action is NOT offered because
        // order-insensitive comparison is a behavior change rather than a fidelity-preserving fix;
        // users who want that semantic should opt in to it explicitly. See issue #8765.
        context.RegisterCodeFix(
            CodeAction.Create(
                title: string.Format(CultureInfo.InvariantCulture, CodeFixResources.AvoidAssertAreEqualOnCollectionsOrderedFix, replacementContext.SequenceMethodName),
                ct => ApplyFixAsync(context.Document, invocation, replacementContext, preserveGenericTypeArguments: false, useEquivalentMethod: false, ct),
                equivalenceKey: $"{nameof(AvoidAssertAreEqualOnCollectionsFixer)}.Ordered"),
            diagnostic);

        context.RegisterCodeFix(
            CodeAction.Create(
                title: string.Format(CultureInfo.InvariantCulture, CodeFixResources.AvoidAssertAreEqualOnCollectionsEquivalentFix, replacementContext.EquivalentMethodName),
                ct => ApplyFixAsync(context.Document, invocation, replacementContext, preserveGenericTypeArguments: true, useEquivalentMethod: true, ct),
                equivalenceKey: $"{nameof(AvoidAssertAreEqualOnCollectionsFixer)}.Equivalent"),
            diagnostic);
    }

    private static bool TryCreateReplacementContext(IInvocationOperation invocationOperation, SemanticModel semanticModel, out ReplacementContext replacementContext)
    {
        IArgumentOperation? expectedArgumentOperation = invocationOperation.Arguments.FirstOrDefault(argument => argument.Parameter?.Ordinal == 0);
        IArgumentOperation? actualArgumentOperation = invocationOperation.Arguments.FirstOrDefault(argument => argument.Parameter?.Ordinal == 1);
        IArgumentOperation? comparerArgumentOperation = invocationOperation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "comparer");

        // A user-supplied comparer defines the equality semantics, so neither replacement would preserve it.
        if (expectedArgumentOperation?.Syntax is not ArgumentSyntax expectedArgument ||
            actualArgumentOperation?.Syntax is not ArgumentSyntax actualArgument ||
            comparerArgumentOperation?.Syntax is ArgumentSyntax)
        {
            replacementContext = default;
            return false;
        }

        // Stryker disable once Linq : every Assert.AreEqual/AreNotEqual overload declares an optional 'message' parameter, so the operation always has a (possibly implicit) message argument and First cannot throw.
        IArgumentOperation? messageArgumentOperation = invocationOperation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "message");
        var messageArgument = messageArgumentOperation?.Syntax as ArgumentSyntax;

        bool isAreEqual = invocationOperation.TargetMethod.Name == "AreEqual";

        replacementContext = new ReplacementContext(
            expectedArgument,
            actualArgument,
            messageArgument,
            isAreEqual ? "AreSequenceEqual" : "AreNotSequenceEqual",
            isAreEqual ? "AreEquivalent" : "AreNotEquivalent");
        return true;
    }

    private static async Task<Document> ApplyFixAsync(
        Document document,
        InvocationExpressionSyntax invocation,
        ReplacementContext replacementContext,
        bool preserveGenericTypeArguments,
        bool useEquivalentMethod,
        CancellationToken cancellationToken)
    {
        // Stryker disable once Boolean : ConfigureAwait only changes which context resumes the continuation; the fix result is identical.
        DocumentEditor editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);

        string replacementMethodName = useEquivalentMethod ? replacementContext.EquivalentMethodName : replacementContext.SequenceMethodName;
        ExpressionSyntax newExpression = ReplaceMethodName(invocation.Expression, replacementMethodName, preserveGenericTypeArguments);

        var arguments = new List<ArgumentSyntax>
        {
            StripArgumentName(replacementContext.ExpectedArgument),
            StripArgumentName(replacementContext.ActualArgument),
        };

        if (replacementContext.MessageArgument is not null)
        {
            arguments.Add(StripArgumentName(replacementContext.MessageArgument));
        }

        InvocationExpressionSyntax newInvocation = invocation
            .WithExpression(newExpression)
            .WithArgumentList(invocation.ArgumentList.WithArguments(SyntaxFactory.SeparatedList(arguments)))
            .WithAdditionalAnnotations(Formatter.Annotation);

        editor.ReplaceNode(invocation, newInvocation);
        return editor.GetChangedDocument();
    }

    private static ExpressionSyntax ReplaceMethodName(ExpressionSyntax expression, string methodName, bool preserveGenericTypeArguments)
        => expression switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.WithName(ReplaceMethodName(memberAccess.Name, methodName, preserveGenericTypeArguments)),
            SimpleNameSyntax simpleName => ReplaceMethodName(simpleName, methodName, preserveGenericTypeArguments),
            _ => expression,
        };

    private static SimpleNameSyntax ReplaceMethodName(SimpleNameSyntax simpleName, string methodName, bool preserveGenericTypeArguments)
        => preserveGenericTypeArguments && simpleName is GenericNameSyntax genericName
            ? genericName.WithIdentifier(SyntaxFactory.Identifier(methodName))
            : SyntaxFactory.IdentifierName(methodName);

    private static ArgumentSyntax StripArgumentName(ArgumentSyntax argument)
        => argument.WithNameColon(null);

    private readonly record struct ReplacementContext(
        ArgumentSyntax ExpectedArgument,
        ArgumentSyntax ActualArgument,
        ArgumentSyntax? MessageArgument,
        string SequenceMethodName,
        string EquivalentMethodName);
}
