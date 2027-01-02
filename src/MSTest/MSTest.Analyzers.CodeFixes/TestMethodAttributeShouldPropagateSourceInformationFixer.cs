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
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Simplification;

using MSTest.Analyzers.Helpers;

namespace MSTest.Analyzers;

/// <summary>
/// Code fix provider for <see cref="TestMethodAttributeShouldPropagateSourceInformationAnalyzer"/>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(TestMethodAttributeShouldPropagateSourceInformationFixer))]
[Shared]
public sealed class TestMethodAttributeShouldPropagateSourceInformationFixer : CodeFixProvider
{
    private const string CallerFilePathParameterName = "callerFilePath";
    private const string CallerLineNumberParameterName = "callerLineNumber";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds
        => [DiagnosticIds.TestMethodAttributeShouldPropagateSourceInformationRuleId];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
        => new CallerInfoFixAllProvider();

    private sealed class CallerInfoFixAllProvider : FixAllProvider
    {
        public override Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext)
            => Task.FromResult<CodeAction?>(CodeAction.Create(
                CodeFixResources.AddCallerInfoParametersFix,
                c => FixAllAsync(fixAllContext.WithCancellationToken(c)),
                nameof(TestMethodAttributeShouldPropagateSourceInformationFixer)));

        private static async Task<Solution> FixAllAsync(FixAllContext context)
        {
            var diagnostics = new List<Diagnostic>();
            if (context.Scope == FixAllScope.Document)
            {
                diagnostics.AddRange(await context.GetDocumentDiagnosticsAsync(context.Document!).ConfigureAwait(false));
            }
            else
            {
                IEnumerable<Project> projects = context.Scope == FixAllScope.Solution ? context.Solution.Projects : [context.Project];
                foreach (Project project in projects.Where(project => project.Language == LanguageNames.CSharp))
                {
                    diagnostics.AddRange(await context.GetAllDiagnosticsAsync(project).ConfigureAwait(false));
                }
            }

            return await AddCallerInfoParametersAsync(context.Solution, diagnostics, isSingleFix: false, context.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        Diagnostic diagnostic = context.Diagnostics[0];
        SyntaxNode root = await context.Document.GetRequiredSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root.FindToken(diagnostic.Location.SourceSpan.Start).Parent is not (ConstructorDeclarationSyntax or BaseTypeDeclarationSyntax))
        {
            return;
        }

        context.RegisterCodeFix(
            CodeAction.Create(
                title: CodeFixResources.AddCallerInfoParametersFix,
                createChangedSolution: c => AddCallerInfoParametersAsync(context.Document.Project.Solution, [diagnostic], isSingleFix: true, c),
                equivalenceKey: nameof(TestMethodAttributeShouldPropagateSourceInformationFixer)),
            diagnostic);
    }

    private static async Task AddConstructorChainAsync(
        Document document, SyntaxNode declaration, HashSet<SyntaxNode> declarations, HashSet<SyntaxNode> excluded, bool isSingleFix, CancellationToken cancellationToken)
    {
        while (!excluded.Contains(declaration) && declarations.Add(declaration))
        {
            // A this(...) chain must be fixed together even across parts of the same class.
            // For Fix All, only change a separate base class when its diagnostic is in scope.
            bool delegatesToThis = declaration is ConstructorDeclarationSyntax { Initializer.RawKind: (int)SyntaxKind.ThisConstructorInitializer };
            if (!isSingleFix && !delegatesToThis)
            {
                break;
            }

            SemanticModel model = await document.GetRequiredSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            if (GetTargetConstructor(declaration, model, cancellationToken) is not { } target
                || target.Locations.FirstOrDefault() is not { SourceTree: { } tree } location
                || document.Project.GetDocument(tree) is not { } targetDocument
                || HasBothCallerParameters(target)
                || target.Parameters is [.., { IsParams: true }]
                || (!delegatesToThis && GetForwardingOverloads(target, model, declaration.SpanStart).Length > 0))
            {
                break;
            }

            // A synthetic diagnostic would respect suppressions but not the analyzer's generated-code exclusions.
            SemanticModel targetModel = await targetDocument.GetRequiredSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            ImmutableArray<Diagnostic> diagnostics = await targetModel.Compilation
                .WithAnalyzers([new TestMethodAttributeShouldPropagateSourceInformationAnalyzer()], targetDocument.Project.AnalyzerOptions)
                .GetAnalyzerSemanticDiagnosticsAsync(targetModel, location.SourceSpan, cancellationToken).ConfigureAwait(false);
            if (!diagnostics.Any(d => d.Id == DiagnosticIds.TestMethodAttributeShouldPropagateSourceInformationRuleId
                && d.Location == location && !d.IsSuppressed))
            {
                break;
            }

            SyntaxNode root = await tree.GetRootAsync(cancellationToken).ConfigureAwait(false);
            SyntaxNode targetDeclaration = root.FindToken(location.SourceSpan.Start).Parent!;
            ConstructorUpdate update = GetConstructorUpdate(targetDeclaration, target);
            if (excluded.Contains(targetDeclaration)
                || HasNameCollision(targetDeclaration, update, targetModel, cancellationToken)
                || HasSignatureCollision(target, update, model.Compilation, declarations, cancellationToken)
                || await CouldAffectOtherCallsAsync(target, update, targetDeclaration, declarations, document.Project, cancellationToken).ConfigureAwait(false))
            {
                break;
            }

            document = targetDocument;
            declaration = targetDeclaration;
        }
    }

    private static bool HasNameCollision(SyntaxNode declaration, ConstructorUpdate update, SemanticModel model, CancellationToken cancellationToken)
    {
        if (declaration.DescendantTokens(node => node == declaration || node is not MemberDeclarationSyntax).Any(token => IsAddedName(token)
            && (token.Parent is IdentifierNameSyntax name
                ? WouldShadowMember(name)
                : model.GetDeclaredSymbol(token.Parent!, cancellationToken) is IParameterSymbol or ILocalSymbol or IRangeVariableSymbol or IMethodSymbol { MethodKind: MethodKind.LocalFunction })))
        {
            return true;
        }

        // Primary parameters are in scope in instance members across all parts of the type.
        return declaration is TypeDeclarationSyntax { ParameterList: not null } primary
            && model.GetDeclaredSymbol(primary, cancellationToken) is { } type
            && type.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax(cancellationToken))
                .OfType<TypeDeclarationSyntax>()
                .SelectMany(part => part.Members)
                .Where(member => member is BaseFieldDeclarationSyntax or BasePropertyDeclarationSyntax or BaseMethodDeclarationSyntax
                    && !member.Modifiers.Any(SyntaxKind.StaticKeyword))
                .Any(member => member.DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Any(name => IsAddedName(name.Identifier) && WouldShadowMember(name, type)));

        bool IsAddedName(SyntaxToken token) => token.IsKind(SyntaxKind.IdentifierToken)
            && ((update.AddedCallerFilePath && token.ValueText == CallerFilePathParameterName)
                || (update.AddedCallerLineNumber && token.ValueText == CallerLineNumberParameterName));

        // A bare member or the qualifier in Type.Member can bind to the new parameter instead.
        bool WouldShadowMember(IdentifierNameSyntax name, INamedTypeSymbol? primaryType = null)
        {
            if (name.Parent is MemberBindingExpressionSyntax or NameColonSyntax or NameEqualsSyntax
                || (name.Parent is MemberAccessExpressionSyntax access && access.Name == name)
                || SyntaxFacts.IsInNamespaceOrTypeContext(name))
            {
                return false;
            }

            SemanticModel nameModel = name.SyntaxTree == model.SyntaxTree ? model : model.Compilation.GetSemanticModel(name.SyntaxTree);
            ISymbol? symbol = nameModel.GetSymbolInfo(name, cancellationToken).Symbol;
            if (symbol is not (IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol or INamespaceOrTypeSymbol))
            {
                return false;
            }

            // The type's own members win in bodies, but not in field or property initializers.
            return primaryType is null || !SymbolEqualityComparer.Default.Equals(symbol.ContainingType, primaryType)
                || name.Ancestors().OfType<EqualsValueClauseSyntax>().Any(clause =>
                    clause.Parent is PropertyDeclarationSyntax or VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax });
        }
    }

    private static bool HasSignatureCollision(IMethodSymbol target, ConstructorUpdate update, Compilation compilation, HashSet<SyntaxNode> declarations, CancellationToken cancellationToken)
    {
        if (target.ContainingType.InstanceConstructors.Length == 1)
        {
            return false;
        }

        // Unlike forwarding compatibility, overload identity ignores parameter names, defaults and accessibility.
        // C# identity conversions also ignore tuple element names and dynamic vs object, even in generic types.
        List<(ITypeSymbol Type, bool ByRef)> signature = GetSignature(target, update);
        foreach (IMethodSymbol candidate in target.ContainingType.InstanceConstructors)
        {
            if (SymbolEqualityComparer.Default.Equals(candidate, target))
            {
                continue;
            }

            List<(ITypeSymbol Type, bool ByRef)> other = GetSignature(candidate, GetUpdatedTarget(candidate, declarations, cancellationToken));
            if (signature.Count == other.Count && signature.Zip(other, (left, right) =>
                left.ByRef == right.ByRef && compilation.ClassifyCommonConversion(left.Type, right.Type).IsIdentity).All(equal => equal))
            {
                return true;
            }
        }

        return false;

        List<(ITypeSymbol Type, bool ByRef)> GetSignature(IMethodSymbol constructor, ConstructorUpdate? proposed)
        {
            var parameters = constructor.Parameters.Select(p => (p.Type, ByRef: p.RefKind != RefKind.None)).ToList();
            if (proposed is { AddedCallerFilePath: true } file)
            {
                parameters.Insert(file.FileIndex, (compilation.GetSpecialType(SpecialType.System_String), false));
            }

            if (proposed is { AddedCallerLineNumber: true } line)
            {
                parameters.Insert(line.LineIndex, (compilation.GetSpecialType(SpecialType.System_Int32), false));
            }

            return parameters;
        }
    }

    private static async Task<bool> CouldAffectOtherCallsAsync(
        IMethodSymbol target, ConstructorUpdate update, SyntaxNode targetDeclaration, HashSet<SyntaxNode> declarations, Project project, CancellationToken cancellationToken)
    {
        if (await HasIndirectConstructorDependencyAsync(target, project, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        // Inserting parameters can shift positional arguments. Even appending optional parameters
        // can make an existing call ambiguous or divert it from another overload.
        int insertionIndex = update.AddedCallerFilePath ? update.FileIndex : update.LineIndex;
        if (insertionIndex == target.Parameters.Length && target.ContainingType.InstanceConstructors.Length == 1)
        {
            return false;
        }

        foreach (IMethodSymbol overload in target.ContainingType.InstanceConstructors)
        {
            if (overload.Parameters.Count(p => !p.IsOptional && !p.IsParams) > update.ParameterList.Parameters.Count)
            {
                continue;
            }

            IEnumerable<ReferencedSymbol> references = await SymbolFinder.FindReferencesAsync(overload, project.Solution, cancellationToken).ConfigureAwait(false);
            if (references.SelectMany(reference => reference.Locations).Any(reference => !IsChainInitializer(reference.Location)))
            {
                return true;
            }
        }

        // FindReferencesAsync doesn't report implicit base() calls. They can lose the
        // preference for a parameterless constructor over an all-optional overload.
        if (!target.Parameters.IsEmpty || !target.ContainingType.InstanceConstructors.Any(c => !c.Parameters.IsEmpty && c.Parameters.All(p => p.IsOptional)))
        {
            return false;
        }

        IEnumerable<INamedTypeSymbol> derivedTypes = await SymbolFinder.FindDerivedClassesAsync(
            target.ContainingType, project.Solution, transitive: false, cancellationToken: cancellationToken).ConfigureAwait(false);
        return derivedTypes.SelectMany(type => type.InstanceConstructors)
            .Select(constructor => GetConstructorDeclaration(constructor, cancellationToken))
            .Any(declaration => declaration is null || (!declarations.Contains(declaration) && GetInitializer(declaration) is null));

        // The fix rewrites the chain's own base/this calls, not other calls nested in their arguments.
        bool IsChainInitializer(Location location) => declarations.Append(targetDeclaration).Any(declaration =>
            declaration.SyntaxTree == location.SourceTree && GetInitializer(declaration) switch
            {
                ConstructorInitializerSyntax initializer => initializer.ThisOrBaseKeyword.Span.Contains(location.SourceSpan),
                PrimaryConstructorBaseTypeSyntax primary => primary.Type.Span.Contains(location.SourceSpan),
                _ => false,
            });
    }

    private static async Task<bool> HasIndirectConstructorDependencyAsync(IMethodSymbol constructor, Project project, CancellationToken cancellationToken)
    {
        // Reflection and inferred new() constraints can depend on a signature without referencing the constructor.
        bool isPublic = constructor.DeclaredAccessibility == Accessibility.Public;
        bool checkConstraints = isPublic && constructor.Parameters.IsEmpty && !constructor.ContainingType.IsAbstract;
        INamedTypeSymbol type = constructor.ContainingType.OriginalDefinition;
        ProjectDependencyGraph graph = project.Solution.GetProjectDependencyGraph();
        foreach (ProjectId id in graph.GetProjectsThatTransitivelyDependOnThisProject(project.Id).Prepend(project.Id))
        {
            if (project.Solution.GetProject(id) is not { Language: LanguageNames.CSharp } consumer
                || await consumer.GetCompilationAsync(cancellationToken).ConfigureAwait(false) is not { } compilation)
            {
                // We cannot rule out a constructor dependency in a project this C# scan cannot inspect.
                return true;
            }

            foreach (INamedTypeSymbol candidate in SymbolFinder.FindSimilarSymbols(type, compilation, cancellationToken))
            {
                foreach (SyntaxTree tree in compilation.SyntaxTrees)
                {
                    SyntaxNode root = await tree.GetRootAsync(cancellationToken).ConfigureAwait(false);
                    SemanticModel model = compilation.GetSemanticModel(tree);
                    if (root.DescendantNodes().OfType<ExpressionSyntax>().Where(IsCandidate)
                        .Any(node => RequiresOriginalConstructor(node, model, candidate, constructor.Parameters.Length, cancellationToken)))
                    {
                        return true;
                    }
                }
            }
        }

        return false;

        bool IsCandidate(ExpressionSyntax expression) => expression switch
        {
            InvocationExpressionSyntax call => checkConstraints || IsReflectionName(call.Expression, call.ArgumentList.Arguments.Count),
            GenericNameSyntax => checkConstraints,
            // A delegate can capture a reflection method or infer a constrained type argument without invoking the method here.
            IdentifierNameSyntax or MemberAccessExpressionSyntax => expression.Parent is not (InvocationExpressionSyntax or MemberAccessExpressionSyntax)
                && (checkConstraints || IsReflectionName(expression)) && !SyntaxFacts.IsInNamespaceOrTypeContext(expression),
            _ => false,
        };

        bool IsReflectionName(ExpressionSyntax expression, int? argumentCount = null) => expression.GetLastToken().ValueText switch
        {
            nameof(Type.GetConstructors) => isPublic || argumentCount is null or >= 1,
            nameof(Activator.CreateInstance) or nameof(Type.GetConstructor) => isPublic || argumentCount is null or >= 2,
            _ => false,
        };
    }

    private static bool RequiresOriginalConstructor(SyntaxNode node, SemanticModel model, INamedTypeSymbol type, int parameterCount, CancellationToken cancellationToken)
    {
        return model.GetSymbolInfo(node, cancellationToken).Symbol switch
        {
            IMethodSymbol { Name: nameof(Type.GetConstructor) or nameof(Type.GetConstructors) } method when IsSystemType(method.ContainingType)
                => model.GetOperation(node, cancellationToken) switch
                {
                    IMethodReferenceOperation { Instance: { } receiver } => ActivatesTarget(receiver),
                    IInvocationOperation { Instance: { } receiver } when method.Name == nameof(Type.GetConstructors) => ActivatesTarget(receiver),
                    IInvocationOperation { Instance: { } receiver } lookup => ActivatesTarget(receiver)
                        && lookup.Arguments.Any(argument => argument.Parameter?.Type is IArrayTypeSymbol { ElementType.Name: nameof(Type) }
                            && CouldMatchParameterCount(argument.Value)),
                    _ => false,
                },
            IMethodSymbol { Name: nameof(Activator.CreateInstance) } method
                when SymbolEqualityComparer.Default.Equals(method.ContainingType, model.Compilation.GetTypeByMetadataName("System.Activator"))
                    || SymbolEqualityComparer.Default.Equals(method.ContainingType, model.Compilation.GetTypeByMetadataName("System.Reflection.Assembly"))
                => model.GetOperation(node, cancellationToken) switch
                {
                    _ when method.IsGenericMethod => parameterCount == 0 && method.TypeArguments.Any(IsTarget),
                    // The type and arguments are supplied later by the delegate's caller.
                    IMethodReferenceOperation => parameterCount == 0 || method.Parameters.Any(parameter => parameter.Name == "args"),
                    IInvocationOperation invocation => CouldMatchParameterCount(invocation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "args")?.Value)
                        && invocation.Arguments.Any(argument => argument.Parameter switch
                        {
                            { Ordinal: 0, Type.Name: nameof(Type) } => ActivatesTarget(argument.Value),
                            { Name: "typeName" } => ActivatesByName(argument.Value),
                            _ => false,
                        }),
                    _ => false,
                },
            IMethodSymbol { IsGenericMethod: true } method => RequiresConstructor(method.TypeParameters, method.TypeArguments),
            INamedTypeSymbol namedType => RequiresConstructor(namedType.TypeParameters, namedType.TypeArguments),
            _ => false,
        };

        bool IsTarget(ITypeSymbol argument) => SymbolEqualityComparer.Default.Equals(argument.OriginalDefinition, type);

        bool IsSystemType(INamedTypeSymbol symbol) => SymbolEqualityComparer.Default.Equals(symbol, model.Compilation.GetTypeByMetadataName("System.Type"));

        bool CouldMatchParameterCount(IOperation? arguments) => arguments switch
        {
            null => parameterCount == 0,
            IFieldReferenceOperation { Field.Name: nameof(Type.EmptyTypes) } field when IsSystemType(field.Field.ContainingType) => parameterCount == 0,
            IArrayCreationOperation { DimensionSizes: [{ ConstantValue.Value: int length }] } => parameterCount == length,
            _ => true,
        };

        bool ActivatesByName(IOperation name) => name switch
        {
            IPropertyReferenceOperation { Property.Name: nameof(Type.FullName), Instance: { } receiver } property
                when IsSystemType(property.Property.ContainingType) => ActivatesTarget(receiver),
            // A literal may include namespaces, nesting and generic arguments, and lookup can ignore case.
            { ConstantValue.Value: string text } => text.IndexOf(type.MetadataName, StringComparison.OrdinalIgnoreCase) >= 0,
            _ => true,
        };

        bool ActivatesTarget(IOperation value)
        {
            if (value is ILocalReferenceOperation { Local: { } local })
            {
                // An initializer only rules out the target when the local isn't subsequently reassigned.
                return local.DeclaringSyntaxReferences is not [var reference]
                    || reference.GetSyntax(cancellationToken) is not VariableDeclaratorSyntax { Initializer.Value: { } initializer, Parent.Parent: LocalDeclarationStatementSyntax statement }
                    || !IsKnownUnrelatedType(model.GetOperation(initializer, cancellationToken))
                    || model.AnalyzeDataFlow(statement) is not { Succeeded: true } flow
                    || flow.WrittenOutside.Contains(local, SymbolEqualityComparer.Default);
            }

            return !IsKnownUnrelatedType(value);
        }

        bool IsKnownUnrelatedType(IOperation? value)
            => value is ITypeOfOperation { TypeOperand: not ITypeParameterSymbol } typeOf && !IsTarget(typeOf.TypeOperand);

        bool RequiresConstructor(ImmutableArray<ITypeParameterSymbol> parameters, ImmutableArray<ITypeSymbol> arguments)
            => parameterCount == 0 && parameters.Any(parameter => parameter.HasConstructorConstraint && IsTarget(arguments[parameter.Ordinal]));
    }

    private static async Task<Solution> AddCallerInfoParametersAsync(Solution originalSolution, IEnumerable<Diagnostic> diagnostics, bool isSingleFix, CancellationToken cancellationToken)
    {
        // Resolve every call against the same snapshot, including declarations selected in other documents.
        var requested = new List<(Document Document, SyntaxNode Declaration)>();
        foreach (IGrouping<SyntaxTree?, Diagnostic> group in diagnostics.GroupBy(diagnostic => diagnostic.Location.SourceTree))
        {
            if (group.Key is not { } tree || originalSolution.GetDocument(tree) is not { } document)
            {
                continue;
            }

            SyntaxNode root = await tree.GetRootAsync(cancellationToken).ConfigureAwait(false);
            foreach (Diagnostic diagnostic in group)
            {
                requested.Add((document, root.FindToken(diagnostic.Location.SourceSpan.Start).Parent!));
            }
        }

        // If forwarding cannot preserve a binding, rebuild the chains without that target.
        // Restoring just the arguments could shift them onto newly inserted parameters.
        var excluded = new HashSet<SyntaxNode>();
        while (true)
        {
            var declarations = new HashSet<SyntaxNode>();
            foreach ((Document document, SyntaxNode declaration) in requested)
            {
                await AddConstructorChainAsync(document, declaration, declarations, excluded, isSingleFix, cancellationToken).ConfigureAwait(false);
            }

            if (!isSingleFix)
            {
                await RemoveConflictingUpdatesAsync(originalSolution, declarations, cancellationToken).ConfigureAwait(false);
            }

            int previousCount = excluded.Count;
            Solution solution = await ApplyUpdatesAsync(originalSolution, declarations, excluded, cancellationToken).ConfigureAwait(false);
            if (excluded.Count == previousCount)
            {
                return solution;
            }
        }
    }

    private static async Task<Solution> ApplyUpdatesAsync(Solution originalSolution, HashSet<SyntaxNode> declarations, HashSet<SyntaxNode> excluded, CancellationToken cancellationToken)
    {
        Solution solution = originalSolution;
        var declarationMarkers = declarations.ToDictionary(declaration => declaration, _ => new SyntaxAnnotation());
        var forwardingCalls = new List<(DocumentId Id, List<ForwardingCall> Calls)>();
        foreach (IGrouping<SyntaxTree, SyntaxNode> group in declarations.GroupBy(node => node.SyntaxTree))
        {
            Document document = originalSolution.GetDocument(group.Key)!;
            SyntaxNode root = await document.GetRequiredSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            SemanticModel semanticModel = await document.GetRequiredSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            var calls = new List<ForwardingCall>();
            SyntaxNode updatedRoot = root.ReplaceNodes(group, (original, rewritten) => (original switch
            {
                ConstructorDeclarationSyntax constructor => UpdateConstructor(constructor, semanticModel, declarations, calls, cancellationToken),
                // Adding another constructor next to a primary constructor does not compile unless it chains to it (CS8862).
                TypeDeclarationSyntax { ParameterList: not null } type => UpdatePrimaryConstructor(type, (TypeDeclarationSyntax)rewritten, semanticModel, declarations, calls, cancellationToken),
                BaseTypeDeclarationSyntax type => AddConstructor(document, type, (BaseTypeDeclarationSyntax)rewritten, semanticModel, declarations, calls, cancellationToken),
                _ => rewritten,
            }).WithAdditionalAnnotations(declarationMarkers[original]));
            solution = solution.WithDocumentSyntaxRoot(document.Id, updatedRoot);
            if (calls.Count > 0)
            {
                forwardingCalls.Add((document.Id, calls));
            }
        }

        // Bind with the new parameters in scope. Even a unique forwarding candidate can lose
        // overload resolution to a constructor with better conversions or fewer optional parameters.
        foreach ((DocumentId id, List<ForwardingCall> calls) in forwardingCalls)
        {
            Document document = solution.GetDocument(id)!;
            SyntaxNode root = await document.GetRequiredSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            SemanticModel model = await document.GetRequiredSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            var replacements = new Dictionary<ArgumentListSyntax, ArgumentListSyntax>();
            foreach (ForwardingCall call in calls)
            {
                var arguments = (ArgumentListSyntax)root.GetAnnotatedNodes(call.Marker).Single();
                var selected = model.GetSymbolInfo(arguments.Parent!, cancellationToken).Symbol as IMethodSymbol;
                // An updated constructor no longer has its original signature. Follow its declaration instead.
                if (call.UpdatedTarget is { } update)
                {
                    SyntaxNode target = GetConstructorDeclaration(call.Expected, cancellationToken)!;
                    SyntaxAnnotation marker = declarationMarkers[target];
                    if (GetConstructorDeclaration(selected, cancellationToken)?.HasAnnotation(marker) == true)
                    {
                        continue;
                    }

                    if (TryDisambiguate(arguments, update, marker, model, cancellationToken) is { } named)
                    {
                        replacements.Add(arguments, named);
                    }
                    else
                    {
                        excluded.Add(target);
                    }
                }
                else if (selected is null
                    || !SymbolFinder.FindSimilarSymbols(call.Expected.OriginalDefinition, model.Compilation, cancellationToken)
                        .Contains(selected.OriginalDefinition, SymbolEqualityComparer.Default))
                {
                    replacements.Add(arguments, call.OriginalArguments);
                }
            }

            if (replacements.Count > 0)
            {
                solution = solution.WithDocumentSyntaxRoot(document.Id, root.ReplaceNodes(replacements.Keys, (original, _) => replacements[original]));
            }
        }

        return solution;
    }

    private static ArgumentListSyntax? TryDisambiguate(
        ArgumentListSyntax arguments, ConstructorUpdate target, SyntaxAnnotation marker, SemanticModel model, CancellationToken cancellationToken)
    {
        // Only name the added suffix: don't introduce positional arguments after named ones.
        SeparatedSyntaxList<ArgumentSyntax> items = arguments.Arguments;
        for (int i = items.Count - 1; i >= 0; i--)
        {
            ArgumentSyntax argument = items[i];
            if (argument.NameColon is not null)
            {
                continue;
            }

            string? name = target.AddedCallerFilePath && i == target.FileIndex ? CallerFilePathParameterName
                : target.AddedCallerLineNumber && i == target.LineIndex ? CallerLineNumberParameterName
                : null;
            if (name is null)
            {
                break;
            }

            items = items.Replace(argument, argument.WithNameColon(SyntaxFactory.NameColon(name)));
        }

        if (items == arguments.Arguments)
        {
            return null;
        }

        ArgumentListSyntax named = arguments.WithArguments(items);
        SymbolInfo binding = arguments.Parent switch
        {
            ConstructorInitializerSyntax initializer => model.GetSpeculativeSymbolInfo(initializer.SpanStart, initializer.WithArgumentList(named)),
            PrimaryConstructorBaseTypeSyntax primary => model.GetSpeculativeSymbolInfo(primary.SpanStart, primary.WithArgumentList(named)),
            _ => throw ApplicationStateGuard.Unreachable(),
        };
        return GetConstructorDeclaration(binding.Symbol as IMethodSymbol, cancellationToken)?.HasAnnotation(marker) == true ? named : null;
    }

    private static async Task RemoveConflictingUpdatesAsync(Solution solution, HashSet<SyntaxNode> declarations, CancellationToken cancellationToken)
    {
        // Fix All can select both ends of a chain independently. Reject collisions together,
        // then recheck because a retained original signature may block another update.
        var conflicts = new List<SyntaxNode>();
        do
        {
            conflicts.Clear();
            foreach (SyntaxNode declaration in declarations)
            {
                SemanticModel model = await solution.GetDocument(declaration.SyntaxTree)!.GetRequiredSemanticModelAsync(cancellationToken).ConfigureAwait(false);
                IMethodSymbol? constructor = model.GetDeclaredSymbol(declaration, cancellationToken) switch
                {
                    IMethodSymbol method => method,
                    INamedTypeSymbol type => type.InstanceConstructors.FirstOrDefault(c => GetConstructorDeclaration(c, cancellationToken) == declaration),
                    _ => null,
                };
                if (constructor is not null && HasSignatureCollision(constructor, GetConstructorUpdate(declaration, constructor), model.Compilation, declarations, cancellationToken))
                {
                    conflicts.Add(declaration);
                }
            }

            declarations.ExceptWith(conflicts);
        }
        while (conflicts.Count > 0);
    }

    private static ParameterSyntax GetNewParameter(string attributeName)
    {
        (string parameterName, SyntaxKind typeKind, ExpressionSyntax defaultValueExpression) = attributeName switch
        {
            "CallerFilePath" => (CallerFilePathParameterName, SyntaxKind.StringKeyword, GetDefaultExpressionForCallerFilePath()),
            "CallerLineNumber" => (CallerLineNumberParameterName, SyntaxKind.IntKeyword, GetDefaultExpressionForCallerLineNumber()),
            _ => throw ApplicationStateGuard.Unreachable(),
        };

        IdentifierNameSyntax attributeIdentifier = SyntaxFactory.IdentifierName(attributeName)
            .WithAdditionalAnnotations(Simplifier.AddImportsAnnotation, new SyntaxAnnotation("SymbolId", $"System.Runtime.CompilerServices.{attributeName}Attribute"));
        SyntaxList<AttributeListSyntax> attributeLists = SyntaxFactory.SingletonList(
            SyntaxFactory.AttributeList(
                SyntaxFactory.SingletonSeparatedList(
                    SyntaxFactory.Attribute(attributeIdentifier))));

        PredefinedTypeSyntax type = SyntaxFactory.PredefinedType(SyntaxFactory.Token(typeKind));
        SyntaxToken identifier = SyntaxFactory.Identifier(parameterName);
        EqualsValueClauseSyntax equalsValueClause = SyntaxFactory.EqualsValueClause(defaultValueExpression);
        return SyntaxFactory.Parameter(attributeLists, default, type, identifier, equalsValueClause);

        ExpressionSyntax GetDefaultExpressionForCallerFilePath()
            => SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(string.Empty));

        ExpressionSyntax GetDefaultExpressionForCallerLineNumber()
            => SyntaxFactory.PrefixUnaryExpression(SyntaxKind.UnaryMinusExpression, SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, SyntaxFactory.Literal(1)));
    }

    private static ConstructorDeclarationSyntax UpdateConstructor(
        ConstructorDeclarationSyntax constructorDeclaration,
        SemanticModel semanticModel,
        HashSet<SyntaxNode> declarations,
        List<ForwardingCall> calls,
        CancellationToken cancellationToken)
    {
        ConstructorUpdate caller = GetConstructorUpdate(constructorDeclaration, semanticModel.GetDeclaredSymbol(constructorDeclaration, cancellationToken));

        ConstructorInitializerSyntax initializer = constructorDeclaration.Initializer
            ?? SyntaxFactory.ConstructorInitializer(SyntaxKind.BaseConstructorInitializer, SyntaxFactory.ArgumentList());
        IMethodSymbol? targetConstructor = GetTargetConstructor(constructorDeclaration, semanticModel, cancellationToken);

        ConstructorUpdate? updatedTarget = GetUpdatedTarget(targetConstructor, declarations, cancellationToken);
        initializer = initializer.WithArgumentList(PassCallerInfoArguments(initializer.ArgumentList, targetConstructor, caller, updatedTarget,
            initializer.IsKind(SyntaxKind.BaseConstructorInitializer) ? semanticModel : null, constructorDeclaration.ParameterList.SpanStart, calls));

        return constructorDeclaration
            .WithParameterList(caller.ParameterList)
            .WithInitializer(initializer);
    }

    private static TypeDeclarationSyntax UpdatePrimaryConstructor(
        TypeDeclarationSyntax typeDeclaration,
        TypeDeclarationSyntax rewritten,
        SemanticModel semanticModel,
        HashSet<SyntaxNode> declarations,
        List<ForwardingCall> calls,
        CancellationToken cancellationToken)
    {
        INamedTypeSymbol? type = semanticModel.GetDeclaredSymbol(typeDeclaration, cancellationToken);
        IMethodSymbol? primaryConstructor = type?.InstanceConstructors.FirstOrDefault(
            constructor => constructor.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken) == typeDeclaration);
        ConstructorUpdate caller = GetConstructorUpdate(typeDeclaration, primaryConstructor);
        TypeDeclarationSyntax newTypeDeclaration = rewritten.WithParameterList(caller.ParameterList);

        if (type?.BaseType is not { } baseClass)
        {
            return newTypeDeclaration;
        }

        BaseListSyntax baseList = typeDeclaration.BaseList ?? SyntaxFactory.BaseList();
        BaseTypeSyntax? baseType = baseList.Types.FirstOrDefault();
        var primaryBase = baseType as PrimaryConstructorBaseTypeSyntax;
        IMethodSymbol? baseConstructor = GetTargetConstructor(typeDeclaration, semanticModel, cancellationToken);
        ConstructorUpdate? updatedTarget = GetUpdatedTarget(baseConstructor, declarations, cancellationToken);
        int position = typeDeclaration.ParameterList!.Span.End;

        ArgumentListSyntax arguments = PassCallerInfoArguments(primaryBase?.ArgumentList ?? SyntaxFactory.ArgumentList(), baseConstructor, caller, updatedTarget, semanticModel, position, calls);
        if (baseType is not null && SymbolEqualityComparer.Default.Equals(semanticModel.GetTypeInfo(baseType.Type, cancellationToken).Type, baseClass))
        {
            PrimaryConstructorBaseTypeSyntax newBaseType = primaryBase?.WithArgumentList(arguments)
                ?? SyntaxFactory.PrimaryConstructorBaseType(baseType.Type.WithoutTrivia(), arguments).WithTriviaFrom(baseType);

            return newTypeDeclaration.WithBaseList(baseList.WithTypes(baseList.Types.Replace(baseType, newBaseType)));
        }

        // A different partial declaration may specify the base class, leaving only interfaces here.
        TypeSyntax name = SyntaxFactory.ParseTypeName(baseClass.ToMinimalDisplayString(semanticModel, position));
        PrimaryConstructorBaseTypeSyntax addedBase = SyntaxFactory.PrimaryConstructorBaseType(name, arguments);
        if (typeDeclaration.BaseList is null)
        {
            addedBase = addedBase.WithTrailingTrivia(caller.ParameterList.GetTrailingTrivia());
            newTypeDeclaration = newTypeDeclaration.WithParameterList(caller.ParameterList.WithoutTrailingTrivia());
        }

        return newTypeDeclaration.WithBaseList(baseList.WithTypes(baseList.Types.Insert(0, addedBase)));
    }

    private static SyntaxNode? GetConstructorDeclaration(IMethodSymbol? constructor, CancellationToken cancellationToken)
        => constructor is { IsImplicitlyDeclared: true }
            ? constructor.ContainingType.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken)
            : constructor?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken);

    private static ConstructorUpdate? GetUpdatedTarget(IMethodSymbol? constructor, HashSet<SyntaxNode> declarations, CancellationToken cancellationToken)
    {
        // The semantic model describes the original target. Only account for new parameters when
        // its declaration is also being fixed in this batch.
        SyntaxNode? target = GetConstructorDeclaration(constructor, cancellationToken);
        return target is not null && declarations.Contains(target) ? GetConstructorUpdate(target, constructor) : null;
    }

    private static SyntaxNode AddConstructor(
        Document document,
        BaseTypeDeclarationSyntax type,
        BaseTypeDeclarationSyntax rewritten,
        SemanticModel semanticModel,
        HashSet<SyntaxNode> declarations,
        List<ForwardingCall> calls,
        CancellationToken cancellationToken)
    {
        ConstructorUpdate caller = GetConstructorUpdate(type, null);
        IMethodSymbol? target = GetTargetConstructor(type, semanticModel, cancellationToken);
        ArgumentListSyntax arguments = PassCallerInfoArguments(SyntaxFactory.ArgumentList(), target, caller,
            GetUpdatedTarget(target, declarations, cancellationToken), semanticModel, type.Identifier.SpanStart, calls);
        var generator = SyntaxGenerator.GetGenerator(document);
        var constructor = (ConstructorDeclarationSyntax)generator.ConstructorDeclaration(
            type.Identifier.ValueText,
            caller.ParameterList.Parameters,
            Accessibility.Public,
            DeclarationModifiers.None);

        ConstructorInitializerSyntax initializer = SyntaxFactory.ConstructorInitializer(SyntaxKind.BaseConstructorInitializer, arguments);
        return generator.InsertMembers(rewritten, 0, constructor.WithInitializer(initializer));
    }

    private static ConstructorUpdate GetConstructorUpdate(SyntaxNode declaration, IMethodSymbol? constructor)
    {
        ParameterListSyntax parameterList = declaration switch
        {
            ConstructorDeclarationSyntax ordinary => ordinary.ParameterList,
            TypeDeclarationSyntax type => type.ParameterList ?? SyntaxFactory.ParameterList(),
            _ => throw ApplicationStateGuard.Unreachable(),
        };

        int fileIndex = GetCallerInfoParameter(constructor, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerFilePathAttribute)?.Ordinal ?? -1;
        int lineIndex = GetCallerInfoParameter(constructor, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerLineNumberAttribute)?.Ordinal ?? -1;

        // When both attributes are on the same parameter only CallerLineNumber applies (CS7082).
        bool addFile = fileIndex < 0 || fileIndex == lineIndex;
        bool addLine = lineIndex < 0;
        if (addFile)
        {
            fileIndex = addLine ? parameterList.Parameters.Count : lineIndex;
            parameterList = parameterList.WithParameters(parameterList.Parameters.Insert(fileIndex, GetNewParameter("CallerFilePath")));
            lineIndex = fileIndex + 1;
        }

        if (addLine)
        {
            lineIndex = fileIndex + 1;
            parameterList = parameterList.WithParameters(parameterList.Parameters.Insert(lineIndex, GetNewParameter("CallerLineNumber")));
        }

        return new(parameterList, fileIndex, lineIndex, addFile, addLine);
    }

    private static SyntaxNode? GetInitializer(SyntaxNode declaration)
        => declaration switch
        {
            ConstructorDeclarationSyntax constructor => constructor.Initializer,
            TypeDeclarationSyntax { BaseList.Types: [PrimaryConstructorBaseTypeSyntax primaryBase, ..] } => primaryBase,
            _ => null,
        };

    private static IMethodSymbol? GetTargetConstructor(SyntaxNode declaration, SemanticModel model, CancellationToken cancellationToken)
        => GetInitializer(declaration) is { } initializer
            ? model.GetSymbolInfo(initializer, cancellationToken).Symbol as IMethodSymbol
            : GetImplicitBaseConstructor(model.GetDeclaredSymbol(declaration.FirstAncestorOrSelf<TypeDeclarationSyntax>()!, cancellationToken));

    // Returns the base constructor an implicit 'base()' call binds to, when it can be determined.
    private static IMethodSymbol? GetImplicitBaseConstructor(INamedTypeSymbol? type)
    {
        if (type?.BaseType is not { } baseType)
        {
            return null;
        }

        if (baseType.InstanceConstructors.FirstOrDefault(constructor => constructor.Parameters.IsEmpty) is { } parameterlessConstructor)
        {
            return parameterlessConstructor;
        }

        IMethodSymbol[] candidates = [.. baseType.InstanceConstructors.Where(constructor => constructor.Parameters.All(parameter => parameter.IsOptional || parameter.IsParams))];
        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static bool HasBothCallerParameters(IMethodSymbol constructor)
        => GetCallerInfoParameter(constructor, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerFilePathAttribute) is { } file
            && GetCallerInfoParameter(constructor, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerLineNumberAttribute) is { } line
            && file.Ordinal != line.Ordinal;

    private static IMethodSymbol[] GetForwardingOverloads(IMethodSymbol constructor, SemanticModel semanticModel, int position)
    {
        // A shorter overload can win over one that adds optional caller information.
        IParameterSymbol? file = GetCallerInfoParameter(constructor, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerFilePathAttribute);
        IParameterSymbol? line = GetCallerInfoParameter(constructor, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerLineNumberAttribute);
        return file is not null && line is not null
            ? []
            : [.. constructor.ContainingType.InstanceConstructors.Where(IsForwardingOverload)];

        bool IsForwardingOverload(IMethodSymbol candidate)
        {
            if (GetCallerInfoParameter(candidate, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerFilePathAttribute) is not { } candidateFile
                || GetCallerInfoParameter(candidate, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerLineNumberAttribute) is not { } candidateLine
                || candidateFile.Ordinal == candidateLine.Ordinal
                || !semanticModel.IsAccessible(position, candidate))
            {
                return false;
            }

            if ((file ?? line) is not { } existing)
            {
                return candidateFile.Ordinal >= constructor.Parameters.Length && candidateLine.Ordinal >= constructor.Parameters.Length
                    && constructor.Parameters.All(parameter => Matches(parameter, candidate.Parameters[parameter.Ordinal]))
                    && candidate.Parameters.Skip(constructor.Parameters.Length).All(parameter => parameter.IsOptional || parameter.IsParams);
            }

            // Removing just the new caller parameter must recover the original bindings.
            IParameterSymbol inserted = file is null ? candidateFile : candidateLine;
            IParameterSymbol retained = file is null ? candidateLine : candidateFile;
            ImmutableArray<IParameterSymbol> remaining = candidate.Parameters.RemoveAt(inserted.Ordinal);
            return remaining.Length == constructor.Parameters.Length && remaining[existing.Ordinal].Ordinal == retained.Ordinal
                && constructor.Parameters.All(parameter => Matches(parameter, remaining[parameter.Ordinal]));
        }

        bool Matches(IParameterSymbol original, IParameterSymbol candidate)
            => original.Name == candidate.Name
                && original.RefKind == candidate.RefKind
                && original.IsParams == candidate.IsParams
                && original.IsOptional == candidate.IsOptional
                && (!original.IsOptional || (original.HasExplicitDefaultValue && candidate.HasExplicitDefaultValue && Equals(original.ExplicitDefaultValue, candidate.ExplicitDefaultValue)))
                && semanticModel.Compilation.ClassifyCommonConversion(original.Type, candidate.Type).IsIdentity;
    }

    private static IParameterSymbol? GetCallerInfoParameter(IMethodSymbol? constructor, string attributeName)
        => constructor?.Parameters.FirstOrDefault(parameter => parameter.GetAttributes()
            .Any(attribute => attribute.AttributeClass?.ToDisplayString() == attributeName));

    private static ArgumentListSyntax PassCallerInfoArguments(
        ArgumentListSyntax argumentList,
        IMethodSymbol? targetConstructor,
        ConstructorUpdate caller,
        ConstructorUpdate? updatedTarget,
        SemanticModel? baseCallModel,
        int position,
        List<ForwardingCall> calls)
    {
        ArgumentListSyntax originalArguments = argumentList;
        if (updatedTarget is { } target)
        {
            if (caller.AddedCallerFilePath || target.AddedCallerFilePath)
            {
                argumentList = ForwardArgument(argumentList, caller.FileIndex, target.FileIndex, target.AddedCallerFilePath);
            }

            if (caller.AddedCallerLineNumber || target.AddedCallerLineNumber)
            {
                argumentList = ForwardArgument(argumentList, caller.LineIndex, target.LineIndex, target.AddedCallerLineNumber);
            }

            return TrackForwarding(targetConstructor);

            ArgumentListSyntax ForwardArgument(ArgumentListSyntax arguments, int callerIndex, int targetIndex, bool inserted)
            {
                SyntaxToken identifier = caller.ParameterList.Parameters[callerIndex].Identifier;
                return SetArgument(arguments, identifier.WithoutTrivia(), target.ParameterList.Parameters[targetIndex].Identifier.ValueText, targetIndex, inserted);
            }
        }

        IMethodSymbol? overload = targetConstructor is not null && baseCallModel is not null
            && GetForwardingOverloads(targetConstructor, baseCallModel, position) is [var forwardingOverload]
            ? forwardingOverload
            : targetConstructor;
        if (caller.AddedCallerFilePath)
        {
            argumentList = PassCallerInfoArgument(argumentList, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerFilePathAttribute, CallerFilePathParameterName, 0);
        }

        if (caller.AddedCallerLineNumber)
        {
            argumentList = PassCallerInfoArgument(argumentList, WellKnownTypeNames.SystemRuntimeCompilerServicesCallerLineNumberAttribute, CallerLineNumberParameterName, 1);
        }

        return TrackForwarding(overload);

        ArgumentListSyntax TrackForwarding(IMethodSymbol? expected)
        {
            if (expected is null || expected.ContainingType.InstanceConstructors.Length == 1 || argumentList == originalArguments)
            {
                return argumentList;
            }

            SyntaxAnnotation marker = new();
            calls.Add(new(marker, expected, originalArguments, updatedTarget));
            return argumentList.WithAdditionalAnnotations(marker);
        }

        // When the base constructor cannot be resolved, assume the shape of the TestMethodAttribute constructor.
        ArgumentListSyntax PassCallerInfoArgument(ArgumentListSyntax arguments, string attributeName, string newParameterName, int ordinal)
            => overload is null
                ? SetArgument(arguments, SyntaxFactory.Identifier(newParameterName), newParameterName, ordinal)
                : GetCallerInfoParameter(overload, attributeName) is { } parameter
                    ? SetArgument(arguments, SyntaxFactory.Identifier(newParameterName), parameter.Name, parameter.Ordinal,
                        inserted: targetConstructor is not null && GetCallerInfoParameter(targetConstructor, attributeName) is null)
                    : arguments;
    }

    private static ArgumentListSyntax SetArgument(ArgumentListSyntax argumentList, SyntaxToken callerParameter, string baseParameterName, int baseParameterOrdinal, bool inserted = false)
    {
        IdentifierNameSyntax newParameterReference = SyntaxFactory.IdentifierName(callerParameter);
        SeparatedSyntaxList<ArgumentSyntax> arguments = argumentList.Arguments;

        // An inserted parameter has no existing argument. Shift any positional arguments bound
        // to the original parameters at and after this position instead of overwriting them.
        if (inserted && arguments.Skip(baseParameterOrdinal).Any(argument => argument.NameColon is null))
        {
            return argumentList.WithArguments(arguments.Insert(baseParameterOrdinal, SyntaxFactory.Argument(newParameterReference)));
        }

        for (int i = 0; i < arguments.Count; i++)
        {
            ArgumentSyntax argument = arguments[i];
            bool bindsToBaseParameter = argument.NameColon is { } nameColon
                ? nameColon.Name.Identifier.ValueText == baseParameterName
                : i == baseParameterOrdinal;
            if (bindsToBaseParameter)
            {
                // The base parameter is already passed explicitly (for example, with a hard-coded value), so the
                // caller info must flow through that argument rather than through an additional one.
                return argumentList.WithArguments(arguments.Replace(argument, argument.WithExpression(newParameterReference.WithTriviaFrom(argument.Expression))));
            }
        }

        // A positional argument is only valid at the position of its parameter, after the other positional
        // arguments and before the named ones. Otherwise, the argument is passed by name at the end.
        return baseParameterOrdinal <= arguments.Count
            && arguments.Take(baseParameterOrdinal).All(argument => argument.NameColon is null)
            && arguments.Skip(baseParameterOrdinal).All(argument => argument.NameColon is not null)
            ? argumentList.WithArguments(arguments.Insert(baseParameterOrdinal, SyntaxFactory.Argument(newParameterReference)))
            : argumentList.WithArguments(arguments.Add(
                SyntaxFactory.Argument(CreateNameColon(baseParameterName), default, newParameterReference)));

        static NameColonSyntax CreateNameColon(string name)
            => SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None
                ? SyntaxFactory.NameColon(name)
                : SyntaxFactory.NameColon(SyntaxFactory.IdentifierName(SyntaxFactory.VerbatimIdentifier(default, name, name, default)));
    }

    private readonly record struct ForwardingCall(SyntaxAnnotation Marker, IMethodSymbol Expected, ArgumentListSyntax OriginalArguments, ConstructorUpdate? UpdatedTarget);

    private readonly record struct ConstructorUpdate(ParameterListSyntax ParameterList, int FileIndex, int LineIndex, bool AddedCallerFilePath, bool AddedCallerLineNumber);
}
