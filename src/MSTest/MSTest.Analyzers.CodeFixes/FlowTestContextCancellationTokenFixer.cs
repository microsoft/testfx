// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Composition;

using Analyzer.Utilities;
using Analyzer.Utilities.Extensions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

using MSTest.Analyzers.Helpers;

namespace MSTest.Analyzers;

/// <summary>
/// Code fixer for <see cref="FlowTestContextCancellationTokenAnalyzer"/>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(FlowTestContextCancellationTokenFixer))]
[Shared]
public sealed class FlowTestContextCancellationTokenFixer : CodeFixProvider
{
    /// <inheritdoc />
    public sealed override ImmutableArray<string> FixableDiagnosticIds { get; }
        = [DiagnosticIds.FlowTestContextCancellationTokenRuleId];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
        // Use custom FixAllProvider to handle adding TestContext property when needed
        => FlowTestContextCancellationTokenFixAllProvider.Instance;

    /// <inheritdoc />
    public sealed override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        // Stryker disable once Boolean : ConfigureAwait only selects the continuation context; code fixes run without a synchronization context, so the result is identical.
        SyntaxNode root = await context.Document.GetRequiredSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        Diagnostic diagnostic = context.Diagnostics[0];
        TextSpan diagnosticSpan = diagnostic.Location.SourceSpan;

        // Find the invocation expression identified by the diagnostic
        SyntaxNode node = root.FindNode(diagnosticSpan, getInnermostNodeForTie: true);
        if (node is not InvocationExpressionSyntax invocationExpression)
        {
            return;
        }

        diagnostic.Properties.TryGetValue(FlowTestContextCancellationTokenAnalyzer.TestContextMemberNamePropertyKey, out string? testContextMemberName);
        diagnostic.Properties.TryGetValue(FlowTestContextCancellationTokenAnalyzer.CancellationTokenParameterNamePropertyKey, out string? cancellationTokenParameterName);
        diagnostic.Properties.TryGetValue(nameof(FlowTestContextCancellationTokenAnalyzer.TestContextState), out string? testContextState);

        // Register a code action that will invoke the fix
        context.RegisterCodeFix(
            CodeAction.Create(
                title: CodeFixResources.PassCancellationTokenFix,
                createChangedDocument: async c =>
                {
                    // Stryker disable once Boolean : ConfigureAwait only selects the continuation context; code fixes run without a synchronization context, so the result is identical.
                    DocumentEditor editor = await DocumentEditor.CreateAsync(context.Document, context.CancellationToken).ConfigureAwait(false);
                    return ApplyFix(editor, invocationExpression, testContextMemberName, testContextState, cancellationTokenParameterName, adjustedSymbols: null, c);
                },
                equivalenceKey: nameof(FlowTestContextCancellationTokenFixer)),
            diagnostic);
    }

    internal static Document ApplyFix(
        DocumentEditor editor,
        InvocationExpressionSyntax invocationExpression,
        string? testContextMemberName,
        string? testContextState,
        string? cancellationTokenParameterName,
        HashSet<ISymbol>? adjustedSymbols,
        CancellationToken cancellationToken)
    {
        if (testContextState == nameof(FlowTestContextCancellationTokenAnalyzer.TestContextState.CouldBeInScopeAsProperty))
        {
            // Stryker disable once Statement,String : the state and member name properties are mutually exclusive by construction in the analyzer, so this debug-only assertion never fails.
            Debug.Assert(testContextMemberName is null, "TestContext member name should be null when state is CouldBeInScopeAsProperty");
            TypeDeclarationSyntax? containingTypeDeclaration = invocationExpression.FirstAncestorOrSelf<TypeDeclarationSyntax>();
            INamedTypeSymbol? type = containingTypeDeclaration is null ? null : editor.SemanticModel.GetDeclaredSymbol(containingTypeDeclaration, cancellationToken);
            string? assignedMember = type?.BaseType is { SpecialType: not SpecialType.System_Object }
                ? GetConstructorAssignedContext(editor.SemanticModel, type, invocationExpression.SpanStart, cancellationToken)
                : null;
            AddCancellationTokenArgument(editor, invocationExpression, assignedMember ?? TestContextShouldBeValidAnalyzer.TestContextPropertyName, cancellationTokenParameterName);
            if (assignedMember is null && containingTypeDeclaration is not null)
            {
                // Fix All adds at most one property per test class, including partial classes.
                if (adjustedSymbols is null || type is null || adjustedSymbols.Add(type))
                {
                    bool hidesMember = editor.SemanticModel.LookupSymbols(invocationExpression.SpanStart, type, TestContextShouldBeValidAnalyzer.TestContextPropertyName)
                        .Any(m => m is IPropertySymbol or IFieldSymbol && !SymbolEqualityComparer.Default.Equals(m.ContainingType, type));
                    editor.ReplaceNode(containingTypeDeclaration, (node, _) => AddTestContextProperty((TypeDeclarationSyntax)node, hidesMember));
                }
            }
        }
        else if (testContextState == nameof(FlowTestContextCancellationTokenAnalyzer.TestContextState.CouldBeInScopeAsParameter))
        {
            // Stryker disable once Statement,String : the state and member name properties are mutually exclusive by construction in the analyzer, so this debug-only assertion never fails.
            Debug.Assert(testContextMemberName is null, "TestContext member name should be null when state is CouldBeInScopeAsParameter");
            AddCancellationTokenArgument(editor, invocationExpression, "testContext", cancellationTokenParameterName);
            MethodDeclarationSyntax? containingMethodDeclaration = invocationExpression.FirstAncestorOrSelf<MethodDeclarationSyntax>();

            if (containingMethodDeclaration is not null)
            {
                // adjustedSymbols is null meaning we are only applying a single fix (in that case we add the parameter).
                // If we are in fix all, we then verify if a previous fix has already added the parameter.
                // We only add the parameter if it wasn't added by a previous fix.
                // NOTE: We don't expect GetDeclaredSymbol to return null, but if it did (e.g, error scenario), we add the property.
                if (adjustedSymbols is null ||
                    editor.SemanticModel.GetDeclaredSymbol(containingMethodDeclaration, cancellationToken) is not { } symbol ||
                    adjustedSymbols.Add(symbol))
                {
                    editor.ReplaceNode(containingMethodDeclaration, (containingMethodDeclaration, _) => AddTestContextParameterToMethod((MethodDeclarationSyntax)containingMethodDeclaration));
                }
            }
        }
        else
        {
            if (testContextMemberName is null)
            {
                throw new ArgumentNullException(nameof(testContextMemberName));
            }

            AddCancellationTokenArgument(editor, invocationExpression, testContextMemberName, cancellationTokenParameterName);
        }

        return editor.GetChangedDocument();
    }

    private static string? GetConstructorAssignedContext(SemanticModel model, INamedTypeSymbol type, int position, CancellationToken cancellationToken)
    {
        // Check source constructors only when applying the fix, not for every invocation analyzed.
        if (!model.Compilation.TryGetOrCreateTypeByMetadataName(
            WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingTestContext, out INamedTypeSymbol? contextType))
        {
            return null;
        }

        IMethodSymbol? constructor = type.InstanceConstructors.FirstOrDefault(c => c.DeclaredAccessibility == Accessibility.Public
            && c.Parameters is [{ RefKind: RefKind.None } parameter] && SymbolEqualityComparer.Default.Equals(parameter.Type, contextType));
        while (constructor is { Parameters: [{ } parameter], DeclaringSyntaxReferences: [{ } declaration] }
            && SymbolEqualityComparer.Default.Equals(parameter.Type, contextType))
        {
            SemanticModel constructorModel = declaration.SyntaxTree == model.SyntaxTree ? model : model.Compilation.GetSemanticModel(declaration.SyntaxTree);
            if (constructorModel.GetOperation(declaration.GetSyntax(cancellationToken), cancellationToken) is not IConstructorBodyOperation body
                || (body.BlockBody ?? body.ExpressionBody) is not { Operations: var statements })
            {
                break;
            }

            // A more complex body could skip or overwrite the assignment. Prefer property injection in that case.
            if (!statements.IsEmpty)
            {
                return statements is [IExpressionStatementOperation { Operation: ISimpleAssignmentOperation assignment }]
                    && assignment.Target is IMemberReferenceOperation { Instance: IInstanceReferenceOperation, Member: { } member }
                    && assignment.Value is IParameterReferenceOperation value
                    && SymbolEqualityComparer.Default.Equals(value.Parameter, parameter)
                    && (member is IFieldSymbol || IsReadableAutoProperty(member))
                    && model.LookupSymbols(position, name: member.Name).Contains(member, SymbolEqualityComparer.Default)
                        ? member.Name
                        : null;
            }

            // Follow only a direct handoff of the injected parameter to the base constructor.
            constructor = body.Initializer is IExpressionStatementOperation { Operation: IInvocationOperation initializer }
                && initializer.Arguments is [{ Value: IParameterReferenceOperation argument }]
                && SymbolEqualityComparer.Default.Equals(argument.Parameter, parameter)
                && SymbolEqualityComparer.Default.Equals(initializer.TargetMethod.ContainingType, constructor.ContainingType.BaseType)
                    ? initializer.TargetMethod
                    : null;
        }

        return null;

        // A custom setter can discard the context, or the getter can return a different value.
        bool IsReadableAutoProperty(ISymbol member)
            => member is IPropertySymbol { IsAbstract: false, IsExtern: false, GetMethod: { } getter, DeclaringSyntaxReferences: [{ } syntax] }
                && model.IsAccessible(position, getter)
                && syntax.GetSyntax(cancellationToken) is PropertyDeclarationSyntax { AccessorList.Accessors: var accessors } property
                && !property.Modifiers.Any(SyntaxKind.PartialKeyword)
                && accessors.All(a => a.Body is null && a.ExpressionBody is null);
    }

    internal static void AddCancellationTokenArgument(
        DocumentEditor editor,
        InvocationExpressionSyntax invocationExpression,
        string testContextMemberName,
        string? cancellationTokenParameterName)
    {
        // Find the containing method to determine the context
        MethodDeclarationSyntax? containingMethod = invocationExpression.FirstAncestorOrSelf<MethodDeclarationSyntax>();

        // Create the TestContext.CancellationToken expression
        MemberAccessExpressionSyntax testContextExpression = SyntaxFactory.MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            (ExpressionSyntax)editor.Generator.IdentifierName(testContextMemberName),
            SyntaxFactory.IdentifierName("CancellationToken"));

        editor.ReplaceNode(invocationExpression, (node, _) =>
        {
            var invocationExpression = (InvocationExpressionSyntax)node;
            ArgumentListSyntax currentArguments = invocationExpression.ArgumentList;
            NameColonSyntax? nameColon = cancellationTokenParameterName is null ? null : SyntaxFactory.NameColon(cancellationTokenParameterName);
            SeparatedSyntaxList<ArgumentSyntax> newArguments = currentArguments.Arguments.Add(SyntaxFactory.Argument(nameColon, default, testContextExpression));
            return invocationExpression.WithArgumentList(currentArguments.WithArguments(newArguments));
        });
    }

    internal static MethodDeclarationSyntax AddTestContextParameterToMethod(MethodDeclarationSyntax method)
    {
        // Create TestContext parameter
        ParameterSyntax testContextParameter = SyntaxFactory.Parameter(SyntaxFactory.Identifier("testContext"))
            .WithType(SyntaxFactory.IdentifierName("TestContext"));

        // Add the parameter to the method
        SeparatedSyntaxList<ParameterSyntax> updatedParameterList = method.ParameterList.Parameters.Add(testContextParameter);

        return method.WithParameterList(method.ParameterList.WithParameters(updatedParameterList));
    }

    internal static TypeDeclarationSyntax AddTestContextProperty(TypeDeclarationSyntax typeDeclaration, bool hidesMember)
    {
        PropertyDeclarationSyntax testContextProperty = SyntaxFactory.PropertyDeclaration(
            SyntaxFactory.IdentifierName("TestContext"),
            "TestContext")
            .WithModifiers(hidesMember
                ? SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword), SyntaxFactory.Token(SyntaxKind.NewKeyword))
                : SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword)))
            .WithAccessorList(SyntaxFactory.AccessorList(
                SyntaxFactory.List(new[]
                {
                    SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration)
                        .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)),
                    SyntaxFactory.AccessorDeclaration(SyntaxKind.SetAccessorDeclaration)
                        .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)),
                })));

        return typeDeclaration.AddMembers(testContextProperty);
    }
}

/// <summary>
/// Custom FixAllProvider for <see cref="FlowTestContextCancellationTokenFixer"/> that can add TestContext property when needed.
/// This ensures that when multiple fixes are applied to the same class, the TestContext property is added only once.
/// </summary>
internal sealed class FlowTestContextCancellationTokenFixAllProvider : FixAllProvider
{
    public static readonly FlowTestContextCancellationTokenFixAllProvider Instance = new();

    private FlowTestContextCancellationTokenFixAllProvider()
    {
    }

    public override Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext)
        => Task.FromResult<CodeAction?>(new FixAllCodeAction(fixAllContext));

    private sealed class FixAllCodeAction : CodeAction
    {
        private readonly FixAllContext _fixAllContext;

        public FixAllCodeAction(FixAllContext fixAllContext)
            => _fixAllContext = fixAllContext;

        public override string Title => CodeFixResources.PassCancellationTokenFix;

        public override string? EquivalenceKey => nameof(FlowTestContextCancellationTokenFixer);

        protected override async Task<Solution?> GetChangedSolutionAsync(CancellationToken cancellationToken)
        {
            FixAllContext fixAllContext = _fixAllContext;
            var editor = new SolutionEditor(fixAllContext.Solution);
            var fixedSymbols = new HashSet<ISymbol>(SymbolEqualityComparer.Default);

            if (fixAllContext.Scope == FixAllScope.Document)
            {
                // Stryker disable once Boolean : ConfigureAwait only selects the continuation context; code fixes run without a synchronization context, so the result is identical.
                DocumentEditor documentEditor = await editor.GetDocumentEditorAsync(fixAllContext.Document!.Id, cancellationToken).ConfigureAwait(false);
                // Stryker disable once Boolean : ConfigureAwait only selects the continuation context; code fixes run without a synchronization context, so the result is identical.
                foreach (Diagnostic diagnostic in await fixAllContext.GetDocumentDiagnosticsAsync(fixAllContext.Document!).ConfigureAwait(false))
                {
                    FixOneDiagnostic(documentEditor, diagnostic, fixedSymbols, cancellationToken);
                }
            }
            else if (fixAllContext.Scope == FixAllScope.Project)
            {
                // Stryker disable once Boolean : ConfigureAwait only selects the continuation context; code fixes run without a synchronization context, so the result is identical.
                await FixAllInProjectAsync(fixAllContext, fixAllContext.Project, editor, fixedSymbols, cancellationToken).ConfigureAwait(false);
            }
            else if (fixAllContext.Scope == FixAllScope.Solution)
            {
                foreach (Project project in fixAllContext.Solution.Projects)
                {
                    // Stryker disable once Boolean : ConfigureAwait only selects the continuation context; code fixes run without a synchronization context, so the result is identical.
                    await FixAllInProjectAsync(fixAllContext, project, editor, fixedSymbols, cancellationToken).ConfigureAwait(false);
                }
            }

            return editor.GetChangedSolution();
        }

        private static async Task FixAllInProjectAsync(FixAllContext fixAllContext, Project project, SolutionEditor editor, HashSet<ISymbol> fixedSymbols, CancellationToken cancellationToken)
        {
            // Stryker disable once Boolean : ConfigureAwait only selects the continuation context; code fixes run without a synchronization context, so the result is identical.
            foreach (Diagnostic diagnostic in await fixAllContext.GetAllDiagnosticsAsync(project).ConfigureAwait(false))
            {
                DocumentId documentId = editor.OriginalSolution.GetDocumentId(diagnostic.Location.SourceTree)!;
                // Stryker disable once Boolean : ConfigureAwait only selects the continuation context; code fixes run without a synchronization context, so the result is identical.
                DocumentEditor documentEditor = await editor.GetDocumentEditorAsync(documentId, cancellationToken).ConfigureAwait(false);
                FixOneDiagnostic(documentEditor, diagnostic, fixedSymbols, cancellationToken);
            }
        }

        private static void FixOneDiagnostic(DocumentEditor documentEditor, Diagnostic diagnostic, HashSet<ISymbol> fixedSymbols, CancellationToken cancellationToken)
        {
            SyntaxNode node = documentEditor.OriginalRoot.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            if (node is not InvocationExpressionSyntax invocationExpression)
            {
                return;
            }

            diagnostic.Properties.TryGetValue(FlowTestContextCancellationTokenAnalyzer.TestContextMemberNamePropertyKey, out string? testContextMemberName);
            diagnostic.Properties.TryGetValue(FlowTestContextCancellationTokenAnalyzer.CancellationTokenParameterNamePropertyKey, out string? cancellationTokenParameterName);
            diagnostic.Properties.TryGetValue(nameof(FlowTestContextCancellationTokenAnalyzer.TestContextState), out string? testContextState);

            FlowTestContextCancellationTokenFixer.ApplyFix(documentEditor, invocationExpression, testContextMemberName, testContextState, cancellationTokenParameterName, fixedSymbols, cancellationToken);
        }
    }
}
