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
/// Code fixer for <see cref="UseAttributeOnTestMethodAnalyzer"/>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(UseAttributeOnTestMethodFixer))]
[Shared]
public sealed class UseAttributeOnTestMethodFixer : CodeFixProvider
{
    /// <inheritdoc />
    public sealed override ImmutableArray<string> FixableDiagnosticIds { get; }
        = [DiagnosticIds.UseAttributeOnTestMethodRuleId];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
        // See https://github.com/dotnet/roslyn/blob/main/docs/analyzers/FixAllProvider.md for more information on Fix All Providers
        => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public sealed override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        // Stryker disable once Boolean : ConfigureAwait only selects the continuation context; the produced fix is identical.
        SyntaxNode root = await context.Document.GetRequiredSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        Diagnostic diagnostic = context.Diagnostics[0];
        if (diagnostic.Properties.ContainsKey(UseAttributeOnTestMethodAnalyzer.NoAddTestMethodFixKey))
        {
            return;
        }

        TextSpan diagnosticSpan = diagnostic.Location.SourceSpan;

        // Find the method declaration identified by the diagnostic. A token found in a syntax tree always has a parent.
        MethodDeclarationSyntax methodDeclaration = root.FindToken(diagnosticSpan.Start).Parent!.FirstAncestorOrSelf<MethodDeclarationSyntax>()!;

        // Register a code action that will invoke the fix.
        context.RegisterCodeFix(
            CodeAction.Create(
                title: CodeFixResources.UseAttributeOnTestMethodFix,
                createChangedDocument: c => AddTestMethodAttributeAsync(context.Document, methodDeclaration, c),
                equivalenceKey: nameof(UseAttributeOnTestMethodFixer)),
            diagnostic);
    }

    private static async Task<Document> AddTestMethodAttributeAsync(Document document, MethodDeclarationSyntax methodDeclaration, CancellationToken cancellationToken)
    {
        // Stryker disable once Boolean : ConfigureAwait only selects the continuation context; the produced fix is identical.
        DocumentEditor editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);

        // Create the [TestMethod] attribute
        AttributeSyntax testMethodAttribute = SyntaxFactory.Attribute(SyntaxFactory.ParseName("TestMethod"));

        // Add the [TestMethod] attribute to the method's attribute list
        MethodDeclarationSyntax newMethodDeclaration = methodDeclaration.AddAttributeLists(SyntaxFactory.AttributeList(SyntaxFactory.SingletonSeparatedList(testMethodAttribute)));

        // Replace the old method declaration with the new one
        editor.ReplaceNode(methodDeclaration, newMethodDeclaration);

        return editor.GetChangedDocument();
    }
}
