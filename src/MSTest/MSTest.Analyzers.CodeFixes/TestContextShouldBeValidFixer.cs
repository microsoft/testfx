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
/// Code fix for <see cref="TestContextShouldBeValidAnalyzer"/>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(TestContextShouldBeValidFixer))]
[Shared]
public sealed class TestContextShouldBeValidFixer : CodeFixProvider
{
    /// <inheritdoc />
    public sealed override ImmutableArray<string> FixableDiagnosticIds { get; }
        = [DiagnosticIds.TestContextShouldBeValidRuleId];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
        // See https://github.com/dotnet/roslyn/blob/main/docs/analyzers/FixAllProvider.md for more information on Fix All Providers
        => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        SyntaxNode root = await context.Document.GetRequiredSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        Diagnostic diagnostic = context.Diagnostics[0];
        TextSpan diagnosticSpan = diagnostic.Location.SourceSpan;

        SyntaxToken syntaxToken = root.FindToken(diagnosticSpan.Start);
        if (syntaxToken.Parent is null)
        {
            return;
        }

        // The analyzer reports on properties. A positional record property is reported on its parameter, which
        // cannot be rewritten as a property declaration, so no fix is offered for it.
        if (syntaxToken.Parent.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstOrDefault() is not PropertyDeclarationSyntax declaration)
        {
            return;
        }

        SemanticModel semanticModel = await context.Document.GetRequiredSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (semanticModel.GetDeclaredSymbol(declaration, context.CancellationToken) is { } property)
        {
            if (declaration.Identifier.ValueText != TestContextShouldBeValidAnalyzer.TestContextPropertyName
                && !property.ContainingType.GetMembers(TestContextShouldBeValidAnalyzer.TestContextPropertyName).IsEmpty)
            {
                return;
            }

            if (!CanHavePublicSetter(property))
            {
                return;
            }
        }

        ExpressionSyntax? backingField = null;
        if (declaration.ExpressionBody is not null)
        {
            if (declaration.ExpressionBody.ContainsDirectives || declaration.SemicolonToken.ContainsDirectives)
            {
                // Moving the expression could change what '#if' or '#pragma' directives apply to.
                return;
            }

            backingField = TryGetAssignableBackingField(declaration, semanticModel, context.CancellationToken);
            if (backingField is null)
            {
                // There is nothing a setter could assign, so we can't add one without discarding the user's expression.
                return;
            }
        }

        // Register a code action that will invoke the fix.
        context.RegisterCodeFix(
            CodeAction.Create(
                title: CodeFixResources.TestContextShouldBeValidFix,
                createChangedDocument: c => FixMemberDeclarationAsync(context.Document, declaration, backingField, c),
                equivalenceKey: nameof(TestContextShouldBeValidFixer)),
            diagnostic);
    }

    /// <summary>
    /// Determines whether <paramref name="property"/> has a setter, or can get a public one. An override can only declare
    /// an accessor that one of the properties it overrides declares, with the same accessibility.
    /// </summary>
    private static bool CanHavePublicSetter(IPropertySymbol property)
    {
        if (!property.IsOverride || property.SetMethod is not null)
        {
            return true;
        }

        for (IPropertySymbol? overridden = property.OverriddenProperty; overridden is not null; overridden = overridden.OverriddenProperty)
        {
            if (overridden.SetMethod is { } setMethod)
            {
                return setMethod is { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false };
            }
        }

        return false;
    }

    /// <summary>
    /// Gets the expression to assign in a setter when the body of <paramref name="property"/> only reads an instance field
    /// that can hold the test context (<c>_field</c> or <c>this._field</c>, optionally followed by <c>!</c>).
    /// </summary>
    private static ExpressionSyntax? TryGetAssignableBackingField(PropertyDeclarationSyntax property, SemanticModel semanticModel, CancellationToken cancellationToken)
    {
        ExpressionSyntax expression = property.ExpressionBody!.Expression;
        while (expression is ParenthesizedExpressionSyntax or PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression })
        {
            expression = expression is ParenthesizedExpressionSyntax parenthesized
                ? parenthesized.Expression
                : ((PostfixUnaryExpressionSyntax)expression).Operand;
        }

        return expression is IdentifierNameSyntax or MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax }
            && semanticModel.GetSymbolInfo(expression, cancellationToken).Symbol is IFieldSymbol { IsStatic: false, IsReadOnly: false } field
            // 'value' would bind to the setter parameter, and 'TestContext' would clash with the fixed property name.
            && field.Name is not ("value" or TestContextShouldBeValidAnalyzer.TestContextPropertyName)
            && SymbolEqualityComparer.Default.Equals(field.Type, semanticModel.GetDeclaredSymbol(property, cancellationToken)?.Type)
            // The getter keeps the comments, including those inside 'this._field'.
            ? expression.ReplaceTokens(expression.DescendantTokens(), static (_, token) => token.WithoutTrivia())
            : null;
    }

    private static async Task<Document> FixMemberDeclarationAsync(Document document, MemberDeclarationSyntax memberDeclaration, ExpressionSyntax? backingField, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        DocumentEditor editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);

        // Remove the static and readonly modifiers if it exists
        SyntaxTokenList modifiers = SyntaxFactory.TokenList(
            memberDeclaration.Modifiers.Where(modifier => !modifier.IsKind(SyntaxKind.StaticKeyword) && !modifier.IsKind(SyntaxKind.ReadOnlyKeyword)));

        if (!memberDeclaration.Modifiers.Any(SyntaxKind.PublicKeyword))
        {
            SyntaxToken visibilityModifier = SyntaxFactory.Token(SyntaxKind.PublicKeyword);

            modifiers = SyntaxFactory.TokenList(
                modifiers.Where(modifier => !modifier.IsKind(SyntaxKind.PrivateKeyword) && !modifier.IsKind(SyntaxKind.InternalKeyword) && !modifier.IsKind(SyntaxKind.ProtectedKeyword))).Add(visibilityModifier);
        }

        // The analyzer only reports on property declarations.
        var propertyDeclaration = (PropertyDeclarationSyntax)memberDeclaration.WithModifiers(modifiers);
        if (!propertyDeclaration.Identifier.ValueText.Equals(TestContextShouldBeValidAnalyzer.TestContextPropertyName, StringComparison.Ordinal))
        {
            propertyDeclaration = propertyDeclaration.WithIdentifier(
                SyntaxFactory.Identifier(propertyDeclaration.Identifier.LeadingTrivia, TestContextShouldBeValidAnalyzer.TestContextPropertyName, propertyDeclaration.Identifier.TrailingTrivia));
        }

        if (propertyDeclaration.ExpressionBody is { } expressionBody && backingField is not null)
        {
            // 'TestContext => _field;' becomes 'TestContext { get { return _field; } set { _field = value; } }'.
            // Expression-bodied accessors need C# 7, while expression-bodied properties only need C# 6.
            ReturnStatementSyntax returnStatement = CreateReturnStatement(expressionBody, propertyDeclaration.SemicolonToken);
            ExpressionSyntax assignment = SyntaxFactory.AssignmentExpression(
                SyntaxKind.SimpleAssignmentExpression, backingField, SyntaxFactory.IdentifierName("value"));

            propertyDeclaration = propertyDeclaration
                .WithExpressionBody(null)
                .WithSemicolonToken(default)
                .WithAccessorList(SyntaxFactory.AccessorList(SyntaxFactory.List(
                [
                    SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration, SyntaxFactory.Block(returnStatement)),
                    SyntaxFactory.AccessorDeclaration(SyntaxKind.SetAccessorDeclaration, SyntaxFactory.Block(SyntaxFactory.ExpressionStatement(assignment))),
                ])));
        }

        SyntaxList<AccessorDeclarationSyntax> accessors = propertyDeclaration.AccessorList?.Accessors ?? default;

        AccessorDeclarationSyntax getAccessor = accessors.FirstOrDefault(a => a.Kind() == SyntaxKind.GetAccessorDeclaration)
            ?? SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));

        AccessorDeclarationSyntax setAccessor = accessors.FirstOrDefault(a => a.Kind() == SyntaxKind.SetAccessorDeclaration)
            ?? SyntaxFactory.AccessorDeclaration(SyntaxKind.SetAccessorDeclaration).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));

        PropertyDeclarationSyntax newPropertyDeclaration = propertyDeclaration
            .WithAccessorList(SyntaxFactory.AccessorList(SyntaxFactory.List([getAccessor, setAccessor])))
            .WithTrailingTrivia(memberDeclaration.GetTrailingTrivia());

        // Create a new member declaration with the updated modifiers.
        editor.ReplaceNode(memberDeclaration, newPropertyDeclaration);
        SyntaxNode newRoot = editor.GetChangedRoot();

        return document.WithSyntaxRoot(newRoot);
    }

    /// <summary>
    /// Creates a statement returning the expression of <paramref name="expressionBody"/>. Comments before the expression
    /// are kept above the statement, and comments after it are kept behind the statement.
    /// </summary>
    private static ReturnStatementSyntax CreateReturnStatement(ArrowExpressionClauseSyntax expressionBody, SyntaxToken semicolonToken)
    {
        ExpressionSyntax expression = expressionBody.Expression;
        SyntaxTrivia[] before = GetComments(expressionBody.ArrowToken.LeadingTrivia
            .AddRange(expressionBody.ArrowToken.TrailingTrivia)
            .AddRange(expression.GetLeadingTrivia()));
        SyntaxTrivia[] after = GetComments(expression.GetTrailingTrivia().AddRange(semicolonToken.LeadingTrivia));

        ReturnStatementSyntax returnStatement = SyntaxFactory.ReturnStatement(expression.WithoutTrivia());
        if (before.Length > 0)
        {
            returnStatement = returnStatement.WithLeadingTrivia(before.SelectMany(OnOwnLine));
        }

        if (after.Length > 0)
        {
            returnStatement = returnStatement.WithTrailingTrivia(after.SelectMany(OnOwnLine).Prepend(SyntaxFactory.Space));
        }

        return returnStatement;

        static SyntaxTrivia[] GetComments(SyntaxTriviaList trivia)
            => [.. trivia.Where(t => !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia))];

        static SyntaxTrivia[] OnOwnLine(SyntaxTrivia comment)
            => [comment, SyntaxFactory.ElasticCarriageReturnLineFeed];
    }
}
