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

    private static async Task AddConstructorChainAsync(Document document, SyntaxNode declaration, HashSet<SyntaxNode> declarations, bool isSingleFix, CancellationToken cancellationToken)
    {
        while (declarations.Add(declaration))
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

            var diagnostic = Diagnostic.Create(TestMethodAttributeShouldPropagateSourceInformationAnalyzer.Rule, location, target.ContainingType.Name);
            if (!CompilationWithAnalyzers.GetEffectiveDiagnostics([diagnostic], model.Compilation).Any(d => !d.IsSuppressed))
            {
                break;
            }

            SyntaxNode root = await tree.GetRootAsync(cancellationToken).ConfigureAwait(false);
            SyntaxNode targetDeclaration = root.FindToken(location.SourceSpan.Start).Parent!;
            ConstructorUpdate update = GetConstructorUpdate(targetDeclaration, target);
            if (HasSignatureCollision(target, update, model.Compilation)
                || await CouldAffectOtherCallsAsync(target, update, declaration, document.Project.Solution, cancellationToken).ConfigureAwait(false))
            {
                break;
            }

            document = targetDocument;
            declaration = targetDeclaration;
        }
    }

    private static bool HasSignatureCollision(IMethodSymbol target, ConstructorUpdate update, Compilation compilation)
    {
        if (target.Parameters.Any(p => (update.AddedCallerFilePath && p.Name == CallerFilePathParameterName)
            || (update.AddedCallerLineNumber && p.Name == CallerLineNumberParameterName)))
        {
            return true;
        }

        if (target.ContainingType.InstanceConstructors.Length == 1)
        {
            return false;
        }

        // Unlike forwarding compatibility, overload identity ignores parameter names, defaults and accessibility.
        var signature = target.Parameters.Select(p => (p.Type, ByRef: p.RefKind != RefKind.None)).ToList();
        if (update.AddedCallerFilePath)
        {
            signature.Insert(update.FileIndex, (compilation.GetSpecialType(SpecialType.System_String), false));
        }

        if (update.AddedCallerLineNumber)
        {
            signature.Insert(update.LineIndex, (compilation.GetSpecialType(SpecialType.System_Int32), false));
        }

        return target.ContainingType.InstanceConstructors.Any(candidate => candidate.Parameters.Length == signature.Count
            && candidate.Parameters.All(p => signature[p.Ordinal].ByRef == (p.RefKind != RefKind.None)
                && SymbolEqualityComparer.Default.Equals(signature[p.Ordinal].Type, p.Type)));
    }

    private static async Task<bool> CouldAffectOtherCallsAsync(IMethodSymbol target, ConstructorUpdate update, SyntaxNode caller, Solution solution, CancellationToken cancellationToken)
    {
        // Inserting parameters can shift positional arguments. Even appending optional parameters
        // can make another call ambiguous if it previously preferred this exact overload.
        int insertionIndex = update.AddedCallerFilePath ? update.FileIndex : update.LineIndex;
        if (insertionIndex == target.Parameters.Length && target.ContainingType.InstanceConstructors.Length == 1)
        {
            return false;
        }

        SyntaxNode? initializer = GetInitializer(caller);
        IEnumerable<ReferencedSymbol> references = await SymbolFinder.FindReferencesAsync(target, solution, cancellationToken).ConfigureAwait(false);
        if (references.SelectMany(reference => reference.Locations).Any(reference =>
            initializer is null || reference.Location.SourceTree != initializer.SyntaxTree || !initializer.Span.Contains(reference.Location.SourceSpan)))
        {
            return true;
        }

        // FindReferencesAsync doesn't report implicit base() calls. They can lose the
        // preference for a parameterless constructor over an all-optional overload.
        if (!target.Parameters.IsEmpty || !target.ContainingType.InstanceConstructors.Any(c => !c.Parameters.IsEmpty && c.Parameters.All(p => p.IsOptional)))
        {
            return false;
        }

        IEnumerable<INamedTypeSymbol> derivedTypes = await SymbolFinder.FindDerivedClassesAsync(
            target.ContainingType, solution, transitive: false, cancellationToken: cancellationToken).ConfigureAwait(false);
        return derivedTypes.SelectMany(type => type.InstanceConstructors)
            .Select(constructor => GetConstructorDeclaration(constructor, cancellationToken))
            .Any(declaration => declaration != caller && (declaration is null || GetInitializer(declaration) is null));
    }

    private static async Task<Solution> AddCallerInfoParametersAsync(Solution originalSolution, IEnumerable<Diagnostic> diagnostics, bool isSingleFix, CancellationToken cancellationToken)
    {
        // Resolve every call against the same snapshot, including declarations selected in other documents.
        var declarations = new HashSet<SyntaxNode>();
        foreach (IGrouping<SyntaxTree?, Diagnostic> group in diagnostics.GroupBy(diagnostic => diagnostic.Location.SourceTree))
        {
            if (group.Key is not { } tree || originalSolution.GetDocument(tree) is not { } document)
            {
                continue;
            }

            SyntaxNode root = await tree.GetRootAsync(cancellationToken).ConfigureAwait(false);
            foreach (Diagnostic diagnostic in group)
            {
                SyntaxNode declaration = root.FindToken(diagnostic.Location.SourceSpan.Start).Parent!;
                await AddConstructorChainAsync(document, declaration, declarations, isSingleFix, cancellationToken).ConfigureAwait(false);
            }
        }

        Solution solution = originalSolution;
        foreach (IGrouping<SyntaxTree, SyntaxNode> group in declarations.GroupBy(node => node.SyntaxTree))
        {
            Document document = originalSolution.GetDocument(group.Key)!;
            SyntaxNode root = await document.GetRequiredSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            SemanticModel semanticModel = await document.GetRequiredSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            SyntaxNode updatedRoot = root.ReplaceNodes(group, (original, rewritten) => original switch
            {
                ConstructorDeclarationSyntax constructor => UpdateConstructor(constructor, semanticModel, declarations, cancellationToken),
                // Adding another constructor next to a primary constructor does not compile unless it chains to it (CS8862).
                TypeDeclarationSyntax { ParameterList: not null } type => UpdatePrimaryConstructor(type, (TypeDeclarationSyntax)rewritten, semanticModel, declarations, cancellationToken),
                BaseTypeDeclarationSyntax type => AddConstructor(document, type, (BaseTypeDeclarationSyntax)rewritten, semanticModel, declarations, cancellationToken),
                _ => rewritten,
            });
            solution = solution.WithDocumentSyntaxRoot(document.Id, updatedRoot);
        }

        return solution;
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
        CancellationToken cancellationToken)
    {
        ConstructorUpdate caller = GetConstructorUpdate(constructorDeclaration, semanticModel.GetDeclaredSymbol(constructorDeclaration, cancellationToken));

        ConstructorInitializerSyntax initializer = constructorDeclaration.Initializer
            ?? SyntaxFactory.ConstructorInitializer(SyntaxKind.BaseConstructorInitializer, SyntaxFactory.ArgumentList());
        IMethodSymbol? targetConstructor = GetTargetConstructor(constructorDeclaration, semanticModel, cancellationToken);

        ConstructorUpdate? updatedTarget = GetUpdatedTarget(targetConstructor, declarations, cancellationToken);
        initializer = initializer.WithArgumentList(PassCallerInfoArguments(initializer.ArgumentList, targetConstructor, caller, updatedTarget,
            initializer.IsKind(SyntaxKind.BaseConstructorInitializer) ? semanticModel : null, constructorDeclaration.ParameterList.SpanStart));

        return constructorDeclaration
            .WithParameterList(caller.ParameterList)
            .WithInitializer(initializer);
    }

    private static TypeDeclarationSyntax UpdatePrimaryConstructor(
        TypeDeclarationSyntax typeDeclaration,
        TypeDeclarationSyntax rewritten,
        SemanticModel semanticModel,
        HashSet<SyntaxNode> declarations,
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

        ArgumentListSyntax arguments = PassCallerInfoArguments(primaryBase?.ArgumentList ?? SyntaxFactory.ArgumentList(), baseConstructor, caller, updatedTarget, semanticModel, position);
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
        CancellationToken cancellationToken)
    {
        ConstructorUpdate caller = GetConstructorUpdate(type, null);
        IMethodSymbol? target = GetTargetConstructor(type, semanticModel, cancellationToken);
        ArgumentListSyntax arguments = PassCallerInfoArguments(SyntaxFactory.ArgumentList(), target, caller,
            GetUpdatedTarget(target, declarations, cancellationToken), semanticModel, type.Identifier.SpanStart);
        var generator = SyntaxGenerator.GetGenerator(document);
        SyntaxNode constructor = generator.ConstructorDeclaration(
            type.Identifier.ValueText,
            caller.ParameterList.Parameters,
            Accessibility.Public,
            DeclarationModifiers.None,
            arguments.Arguments);

        return generator.InsertMembers(rewritten, 0, constructor);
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

        static bool Matches(IParameterSymbol original, IParameterSymbol candidate)
            => original.Name == candidate.Name
                && original.RefKind == candidate.RefKind
                && original.IsParams == candidate.IsParams
                && original.IsOptional == candidate.IsOptional
                && (!original.IsOptional || (original.HasExplicitDefaultValue && candidate.HasExplicitDefaultValue && Equals(original.ExplicitDefaultValue, candidate.ExplicitDefaultValue)))
                && SymbolEqualityComparer.Default.Equals(original.Type, candidate.Type);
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
        int position)
    {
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

            return argumentList;

            ArgumentListSyntax ForwardArgument(ArgumentListSyntax arguments, int callerIndex, int targetIndex, bool inserted)
            {
                SyntaxToken identifier = caller.ParameterList.Parameters[callerIndex].Identifier;
                return SetArgument(arguments, identifier.WithoutTrivia(), target.ParameterList.Parameters[targetIndex].Identifier.ValueText, targetIndex, inserted);
            }
        }

        // Multiple candidates preclude editing the base signature, but only a unique one is safe to call.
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

        return argumentList;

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

    private readonly record struct ConstructorUpdate(ParameterListSyntax ParameterList, int FileIndex, int LineIndex, bool AddedCallerFilePath, bool AddedCallerLineNumber);
}
