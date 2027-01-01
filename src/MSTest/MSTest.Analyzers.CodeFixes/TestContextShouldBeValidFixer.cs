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

        MemberDeclarationSyntax declaration = syntaxToken.Parent.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().First();

        ExpressionSyntax? backingField = null;
        if (declaration is PropertyDeclarationSyntax { ExpressionBody: not null } property)
        {
            SemanticModel semanticModel = await context.Document.GetRequiredSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
            backingField = TryGetAssignableBackingField(property, semanticModel, context.CancellationToken);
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
            ? expression.WithoutTrivia()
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
            // 'TestContext => _field;' becomes 'TestContext { get => _field; set => _field = value; }'.
            ExpressionSyntax assignment = SyntaxFactory.AssignmentExpression(
                SyntaxKind.SimpleAssignmentExpression, backingField, SyntaxFactory.IdentifierName("value"));

            propertyDeclaration = propertyDeclaration
                .WithExpressionBody(null)
                .WithSemicolonToken(default)
                .WithAccessorList(SyntaxFactory.AccessorList(SyntaxFactory.List(
                [
                    CreateExpressionBodiedAccessor(SyntaxKind.GetAccessorDeclaration, expressionBody.Expression.WithoutTrivia()),
                    CreateExpressionBodiedAccessor(SyntaxKind.SetAccessorDeclaration, assignment),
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

    private static AccessorDeclarationSyntax CreateExpressionBodiedAccessor(SyntaxKind kind, ExpressionSyntax expression)
        => SyntaxFactory.AccessorDeclaration(kind)
            .WithExpressionBody(SyntaxFactory.ArrowExpressionClause(expression))
            .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));
}
