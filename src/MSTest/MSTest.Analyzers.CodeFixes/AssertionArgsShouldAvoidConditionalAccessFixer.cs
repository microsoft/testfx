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
using Microsoft.CodeAnalysis.Simplification;

using MSTest.Analyzers.Helpers;

namespace MSTest.Analyzers;

/// <summary>
/// Code fix for <see cref="AssertionArgsShouldAvoidConditionalAccessAnalyzer"/>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AssertionArgsShouldAvoidConditionalAccessFixer))]
[Shared]
public sealed class AssertionArgsShouldAvoidConditionalAccessFixer : CodeFixProvider
{
    /// <summary>
    /// The scenario that is complicating this code fix is if we have multiple diagnostics that are doing conditional access
    /// on the same expression. In that case, we need to ensure that we don't add multiple Assert.IsNotNull calls.
    /// The first idea was to iterate through the existing statements, and if we found Assert.IsNotNull with
    /// the relevant expression, we don't add it again. However, this approach works for iterative codefix application
    /// only, and doesn't work with the BatchFixAllProvider. The BatchFixAllProvider works by applying individual fixes
    /// completely in isolation, then merging the text changes.
    /// This means, every invocation of the code action will not see that Assert.IsNotNull was added by another.
    /// So, we provide our own FixAllProvider.
    /// This FixAllProvider will reuse the same DocumentEditor across all the code actions.
    /// </summary>
    private sealed class CustomFixAll : DocumentBasedFixAllProvider
    {
        protected override async Task<Document?> FixAllAsync(FixAllContext fixAllContext, Document document, ImmutableArray<Diagnostic> diagnostics)
        {
            SyntaxNode root = await document.GetRequiredSyntaxRootAsync(fixAllContext.CancellationToken).ConfigureAwait(false);
            DocumentEditor editor = await DocumentEditor.CreateAsync(document, fixAllContext.CancellationToken).ConfigureAwait(false);
            Document currentDocument = document;
            foreach (Diagnostic diagnostic in diagnostics)
            {
                SyntaxNode assertInvocation = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
                // We need to track the assert invocation so that the individual 'SingleFixCodeAction's can get the up-to-date node
                // from the most recent tree.
                // Having the most recent node is important for IsNullAssertAlreadyPresent to work properly.
                // We get the most recent node via editor.GetChangedRoot().GetCurrentNode(...)
                editor.TrackNode(assertInvocation);
            }

            foreach (Diagnostic diagnostic in diagnostics)
            {
                SyntaxNode conditionalAccess = root.FindNode(diagnostic.AdditionalLocations[0].SourceSpan, getInnermostNodeForTie: true);
                SyntaxNode assertInvocation = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
                if (conditionalAccess is not ConditionalAccessExpressionSyntax conditionalAccessExpressionSyntax ||
                    assertInvocation is not InvocationExpressionSyntax invocationExpressionSyntax ||
                    !IsFixSupported(editor.SemanticModel, invocationExpressionSyntax, conditionalAccessExpressionSyntax, fixAllContext.CancellationToken))
                {
                    continue;
                }

                var codeAction = new SingleFixCodeAction(currentDocument, conditionalAccessExpressionSyntax, invocationExpressionSyntax);
                currentDocument = codeAction.ApplyFix(editor);
            }

            return editor.GetChangedDocument();
        }
    }

    /// <inheritdoc />
    public sealed override ImmutableArray<string> FixableDiagnosticIds { get; }
        = [DiagnosticIds.AssertionArgsShouldAvoidConditionalAccessRuleId];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
        // See https://github.com/dotnet/roslyn/blob/main/docs/analyzers/FixAllProvider.md for more information on Fix All Providers
        => new CustomFixAll();

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        // Stryker disable once Boolean : ConfigureAwait only changes which context resumes the continuation; the fix result is identical.
        SyntaxNode root = await context.Document.GetRequiredSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        // Stryker disable once Boolean : ConfigureAwait only changes which context resumes the continuation; the fix result is identical.
        SemanticModel semanticModel = await context.Document.GetRequiredSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        Diagnostic diagnostic = context.Diagnostics[0];

        SyntaxNode conditionalAccess = root.FindNode(diagnostic.AdditionalLocations[0].SourceSpan, getInnermostNodeForTie: true);
        // Stryker disable once Boolean : the diagnostic span is an invocation statement expression, and no ancestor or descendant node shares that exact span.
        SyntaxNode assertInvocation = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
        if (conditionalAccess is not ConditionalAccessExpressionSyntax conditionalAccessExpressionSyntax ||
            assertInvocation is not InvocationExpressionSyntax invocationExpressionSyntax ||
            !IsFixSupported(semanticModel, invocationExpressionSyntax, conditionalAccessExpressionSyntax, context.CancellationToken))
        {
            return;
        }

        context.RegisterCodeFix(
            new SingleFixCodeAction(context.Document, conditionalAccessExpressionSyntax, invocationExpressionSyntax),
            diagnostic);
    }

    private sealed class SingleFixCodeAction : CodeAction
    {
        private readonly Document _document;
        private readonly ConditionalAccessExpressionSyntax _conditionalAccessExpressionSyntax;
        private readonly InvocationExpressionSyntax _invocationExpressionSyntax;

        public SingleFixCodeAction(Document document, ConditionalAccessExpressionSyntax conditionalAccessExpressionSyntax, InvocationExpressionSyntax invocationExpressionSyntax)
        {
            _document = document;
            _conditionalAccessExpressionSyntax = conditionalAccessExpressionSyntax;
            _invocationExpressionSyntax = invocationExpressionSyntax;
        }

        public override string Title { get; } = CodeFixResources.AssertionArgsShouldAvoidConditionalAccessFix;

        public override string? EquivalenceKey => nameof(AssertionArgsShouldAvoidConditionalAccessFixer);

        protected override async Task<Document> GetChangedDocumentAsync(CancellationToken cancellationToken)
        {
            // Stryker disable once Boolean : ConfigureAwait only changes which context resumes the continuation; the fix result is identical.
            DocumentEditor editor = await DocumentEditor.CreateAsync(_document, cancellationToken).ConfigureAwait(false);
            return ApplyFix(editor);
        }

        internal Document ApplyFix(DocumentEditor editor)
        {
            ExpressionSyntax expressionCheckedForNull = _conditionalAccessExpressionSyntax.Expression;
            bool isNullAssertAlreadyPresent = IsNullAssertAlreadyPresent(expressionCheckedForNull, editor.GetChangedRoot().GetCurrentNode(_invocationExpressionSyntax) ?? _invocationExpressionSyntax);

            // Easier than correctly reconstructing the syntax node manually, but not ideal.
            ExpressionSyntax parsedExpression = SyntaxFactory.ParseExpression($"{expressionCheckedForNull.ToFullString()}{_conditionalAccessExpressionSyntax.WhenNotNull}");
            parsedExpression = parsedExpression.WithTriviaFrom(_conditionalAccessExpressionSyntax);

            editor.ReplaceNode(_conditionalAccessExpressionSyntax, parsedExpression);

            if (!isNullAssertAlreadyPresent)
            {
                ExpressionStatementSyntax assertIsNotNull = SyntaxFactory.ExpressionStatement(
                    SyntaxFactory.InvocationExpression(
                        SyntaxFactory.MemberAccessExpression(
                            SyntaxKind.SimpleMemberAccessExpression,
                            SyntaxFactory.ParseExpression($"global::{WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingAssert}")
                                .WithAdditionalAnnotations(Simplifier.Annotation),
                            SyntaxFactory.IdentifierName("IsNotNull")))
                    .WithArgumentList(
                        SyntaxFactory.ArgumentList(
                            SyntaxFactory.SingletonSeparatedList(
                                SyntaxFactory.Argument(expressionCheckedForNull)))));
                if (_invocationExpressionSyntax.Parent is ExpressionStatementSyntax expressionStatement)
                {
                    editor.InsertBefore(expressionStatement, assertIsNotNull);
                }
                else if (_invocationExpressionSyntax.Parent is ArrowExpressionClauseSyntax arrowExpressionClauseSyntax)
                {
                    // The following types are where ArrowExpressionClause can appear.
                    // BaseMethodDeclarationSyntax: ConstructorDeclarationSyntax, ConversionOperatorDeclarationSyntax, DestructorDeclarationSyntax, MethodDeclarationSyntax, OperatorDeclarationSyntax
                    // AccessorDeclarationSyntax, IndexerDeclarationSyntax, PropertyDeclarationSyntax, LocalFunctionStatementSyntax
                    //
                    // PropertyDeclarationSyntax and IndexerDeclarationSyntax don't make sense so we won't handle it.
                    if (arrowExpressionClauseSyntax.Parent is BaseMethodDeclarationSyntax parentBaseMethod)
                    {
                        editor.ReplaceNode(
                            parentBaseMethod,
                            (node, _) =>
                            {
                                var parentBaseMethod = (BaseMethodDeclarationSyntax)node;
                                return parentBaseMethod
                                    .WithExpressionBody(null)
                                    .WithSemicolonToken(default)
                                    .WithBody(SyntaxFactory.Block(
                                        assertIsNotNull,
                                        SyntaxFactory.ExpressionStatement(parentBaseMethod.ExpressionBody!.Expression)));
                            });
                    }
                    else if (arrowExpressionClauseSyntax.Parent is AccessorDeclarationSyntax parentAccessor)
                    {
                        editor.ReplaceNode(
                            parentAccessor,
                            (node, _) =>
                            {
                                var parentAccessor = (AccessorDeclarationSyntax)node;
                                return parentAccessor
                                    .WithExpressionBody(null)
                                    .WithSemicolonToken(default)
                                    .WithBody(SyntaxFactory.Block(
                                        assertIsNotNull,
                                        SyntaxFactory.ExpressionStatement(parentAccessor.ExpressionBody!.Expression)));
                            });
                    }
                    else if (arrowExpressionClauseSyntax.Parent is LocalFunctionStatementSyntax parentLocalFunction)
                    {
                        editor.ReplaceNode(
                            parentLocalFunction,
                            (node, _) =>
                            {
                                var parentLocalFunction = (LocalFunctionStatementSyntax)node;
                                return parentLocalFunction
                                    .WithExpressionBody(null)
                                    .WithSemicolonToken(default)
                                    .WithBody(SyntaxFactory.Block(
                                        assertIsNotNull,
                                        SyntaxFactory.ExpressionStatement(parentLocalFunction.ExpressionBody!.Expression)));
                            });
                    }
                }
                else if (_invocationExpressionSyntax.Parent is LambdaExpressionSyntax parentLambda
                    && parentLambda.ExpressionBody == _invocationExpressionSyntax)
                {
                    // The supported assertions return void, so the lambda body becomes a block that
                    // checks for null before running the assertion. The explicit line breaks keep the
                    // formatter from preserving the new block on a single line.
                    editor.ReplaceNode(
                        parentLambda,
                        (node, _) =>
                        {
                            var parentLambda = (LambdaExpressionSyntax)node;
                            ExpressionSyntax assertion = parentLambda.ExpressionBody!;

                            // A leading directive is closed by the token after the lambda, so it has to stay before the
                            // whole block. Any other leading trivia stays with the assertion.
                            SyntaxToken openBrace = SyntaxFactory.Token(SyntaxKind.OpenBraceToken).WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed);
                            ExpressionSyntax assertionExpression = assertion.WithoutTrailingTrivia();
                            if (assertion.GetLeadingTrivia().Any(static trivia => trivia.IsDirective))
                            {
                                openBrace = openBrace.WithLeadingTrivia(assertion.GetLeadingTrivia());
                                assertionExpression = assertionExpression.WithoutLeadingTrivia();
                            }

                            BlockSyntax block = SyntaxFactory.Block(
                                openBrace,
                                SyntaxFactory.List<StatementSyntax>(
                                [
                                    assertIsNotNull.WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed),
                                    SyntaxFactory.ExpressionStatement(assertionExpression).WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed),
                                ]),
                                SyntaxFactory.Token(SyntaxKind.CloseBraceToken).WithTrailingTrivia(assertion.GetTrailingTrivia()));
                            return parentLambda
                                .WithExpressionBody(null)
                                .WithBlock(block)
                                .WithAdditionalAnnotations(Formatter.Annotation);
                        });
                }
            }

            return editor.GetChangedDocument();
        }
    }

    private static bool IsNullAssertAlreadyPresent(SyntaxNode expressionCheckedForNull, InvocationExpressionSyntax invocationExpressionSyntax)
    {
        if (invocationExpressionSyntax.Parent?.Parent is not BlockSyntax blockSyntax)
        {
            return false;
        }

        foreach (StatementSyntax statement in blockSyntax.Statements)
        {
            if (statement is not ExpressionStatementSyntax expressionStatement)
            {
                continue;
            }

            // We expect Assert.IsNull to be present before the invocation expression in question.
            if (expressionStatement.Expression == invocationExpressionSyntax)
            {
                return false;
            }

            if (expressionStatement.Expression is InvocationExpressionSyntax invocation)
            {
                SimpleNameSyntax? methodName =
                    invocation.Expression as IdentifierNameSyntax ?? (invocation.Expression as MemberAccessExpressionSyntax)?.Name;
                if ((methodName?.Identifier.Value as string) == "IsNotNull" &&
                    invocation.ArgumentList.Arguments.Count > 0 &&
                    invocation.ArgumentList.Arguments[0].Expression.IsEquivalentTo(expressionCheckedForNull))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The lambda rewrite evaluates the receiver in a null check placed before the assertion, and again in the assertion.
    // The fix is not offered when that would not behave like the original code:
    // - A variable declared by the assertion would be declared twice when the receiver declares it (CS0128), or be used
    //   by the check before its declaration when the receiver reads a variable declared by another argument (CS0841).
    // - An operation that can have side effects and is evaluated before the receiver (an earlier argument), or as part
    //   of it, would run after the null check, or twice.
    // - A directive inside the assertion: the rewrite puts braces around the assertion, so a conditional directive that
    //   opens or closes inside it would make one brace conditional and not the other, and a directive before the
    //   receiver would be copied into the null check. A directive before the assertion is closed by the token after
    //   the lambda, which the rewrite keeps outside the block.
    // - An expression tree: a lambda converted to one, or nested in one, cannot have a statement body (CS0834), so the
    //   rewrite would replace the unsupported null-propagating operator (CS8072) with another compiler error.
    private static bool IsFixSupported(SemanticModel semanticModel, InvocationExpressionSyntax assertInvocation, ConditionalAccessExpressionSyntax conditionalAccess, CancellationToken cancellationToken)
    {
        if (assertInvocation.Parent is not LambdaExpressionSyntax)
        {
            return true;
        }

        // The leading trivia of the first token is the trivia before the assertion.
        if (assertInvocation.DescendantTokens().Skip(1).Any(static token => token.LeadingTrivia.Any(static trivia => trivia.IsDirective)))
        {
            return false;
        }

        // The receiver can be the right operand of a comparison, even through parentheses.
        for (ExpressionSyntax current = conditionalAccess; current.Parent is ExpressionSyntax parent; current = parent)
        {
            if (parent is BinaryExpressionSyntax binary && binary.Right == current && !IsSimpleRead(binary.Left))
            {
                return false;
            }
        }

        return IsSimpleRead(conditionalAccess.Expression)
            && assertInvocation.ArgumentList.Arguments.TakeWhile(argument => argument.Span.End <= conditionalAccess.SpanStart)
                .All(argument => IsSimpleRead(argument.Expression))
            && !assertInvocation.ArgumentList.DescendantNodes().Any(node => node is SingleVariableDesignationSyntax)
            && !IsInsideExpressionTree(semanticModel, assertInvocation, cancellationToken);

        bool IsSimpleRead(ExpressionSyntax expression)
        {
            IOperation? operation = semanticModel.GetOperation(expression, cancellationToken);
            // String.Length itself runs no user code, but its receiver may still invoke a getter.
            if (operation is IPropertyReferenceOperation { Property.ContainingType.SpecialType: SpecialType.System_String, Property.Name: nameof(string.Length) } length)
            {
                operation = length.Instance;
            }

            return operation is { ConstantValue.HasValue: true }
                or ILocalReferenceOperation or IParameterReferenceOperation or IFieldReferenceOperation { Instance: null or IInstanceReferenceOperation };
        }
    }

    // A lambda is converted to an expression tree when its target type is Expression<TDelegate>, or its base type
    // LambdaExpression or Expression. The target type is semantic: it can come from the parameter of a called method.
    // A lambda nested in a lambda that is converted to an expression tree is converted to one too.
    private static bool IsInsideExpressionTree(SemanticModel semanticModel, SyntaxNode node, CancellationToken cancellationToken)
    {
        INamedTypeSymbol? expressionType = semanticModel.Compilation.GetTypeByMetadataName(WellKnownTypeNames.SystemLinqExpressionsExpression);
        foreach (LambdaExpressionSyntax lambda in node.Ancestors().OfType<LambdaExpressionSyntax>())
        {
            for (ITypeSymbol? type = semanticModel.GetTypeInfo(lambda, cancellationToken).ConvertedType; type is not null; type = type.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(type, expressionType))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
