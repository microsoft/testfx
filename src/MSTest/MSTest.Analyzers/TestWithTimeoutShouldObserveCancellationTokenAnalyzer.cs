// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Analyzer.Utilities.Extensions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

using MSTest.Analyzers.Helpers;

namespace MSTest.Analyzers;

/// <summary>
/// MSTEST0094: <inheritdoc cref="Resources.TestWithTimeoutShouldObserveCancellationTokenTitle"/>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class TestWithTimeoutShouldObserveCancellationTokenAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// Analyzer config key mirroring the runsettings <c>TestTimeout</c> and testconfig.json <c>timeout:test</c>
    /// settings, which apply a timeout to test methods without a <c>[Timeout]</c> attribute and which analyzers cannot read.
    /// </summary>
    internal const string TestTimeoutConfigKey = "mstest_test_timeout";

    private static readonly LocalizableResourceString Title = new(nameof(Resources.TestWithTimeoutShouldObserveCancellationTokenTitle), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString Description = new(nameof(Resources.TestWithTimeoutShouldObserveCancellationTokenDescription), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString MessageFormat = new(nameof(Resources.TestWithTimeoutShouldObserveCancellationTokenMessageFormat), Resources.ResourceManager, typeof(Resources));

    internal static readonly DiagnosticDescriptor Rule = DiagnosticDescriptorHelper.Create(
        DiagnosticIds.TestWithTimeoutShouldObserveCancellationTokenRuleId,
        Title,
        MessageFormat,
        Description,
        Category.Usage,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Rule];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(context =>
        {
            if (!context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingTestMethodAttribute, out INamedTypeSymbol? testMethodAttributeSymbol)
                || !context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingTimeoutAttribute, out INamedTypeSymbol? timeoutAttributeSymbol)
                || !context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingTestContext, out INamedTypeSymbol? testContextSymbol)
                || !context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemThreadingCancellationToken, out INamedTypeSymbol? cancellationTokenSymbol))
            {
                return;
            }

            context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemThreadingCancellationTokenSource, out INamedTypeSymbol? cancellationTokenSourceSymbol);
            context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemLinqExpressionsExpression1, out INamedTypeSymbol? linqExpressionType);

            context.RegisterOperationBlockAction(context => AnalyzeOperationBlock(
                context, testMethodAttributeSymbol, timeoutAttributeSymbol, testContextSymbol, cancellationTokenSymbol, cancellationTokenSourceSymbol, linqExpressionType));
        });
    }

    private static void AnalyzeOperationBlock(
        OperationBlockAnalysisContext context,
        INamedTypeSymbol testMethodAttributeSymbol,
        INamedTypeSymbol timeoutAttributeSymbol,
        INamedTypeSymbol testContextSymbol,
        INamedTypeSymbol cancellationTokenSymbol,
        INamedTypeSymbol? cancellationTokenSourceSymbol,
        INamedTypeSymbol? linqExpressionType)
    {
        if (context.OwningSymbol is not IMethodSymbol { MethodKind: MethodKind.Ordinary } method
            || context.OperationBlocks.IsEmpty)
        {
            return;
        }

        ImmutableArray<AttributeData> attributes = method.GetAttributes();
        if (!attributes.Any(attribute => attribute.AttributeClass.Inherits(testMethodAttributeSymbol))
            || !HasTimeout(context, method, attributes, timeoutAttributeSymbol))
        {
            return;
        }

        // Attribute arguments and parameter default values are not part of the test body.
        var operations = context.OperationBlocks
            .Where(block => block.Kind is not (OperationKind.None or OperationKind.Attribute or OperationKind.ParameterInitializer))
            .SelectMany(block => block.DescendantsAndSelf())
            .ToImmutableArray();

        var analysis = new ObservationAnalysis(method, testContextSymbol, cancellationTokenSymbol, cancellationTokenSourceSymbol);
        analysis.ComputeKnownUnrelatedParameterReads(operations, context.CancellationToken);
        analysis.ComputePossibleRefOrOutTokenReads(operations, context.CancellationToken);
        analysis.ComputeLocalsCarryingTestToken(operations);

        foreach (IOperation operation in operations)
        {
            if (analysis.ObservesCancellation(operation))
            {
                return;
            }

            // Defer to MSTEST0049 only when its diagnostic is not suppressed at this call.
            if (operation is IInvocationOperation invocation
                && FlowTestContextCancellationTokenAnalyzer.GetUnflowedCancellationTokenParameter(invocation, cancellationTokenSymbol, linqExpressionType) is not null)
            {
                DiagnosticDescriptor flowRule = FlowTestContextCancellationTokenAnalyzer.FlowTestContextCancellationTokenRule;
                Diagnostic? effectiveDiagnostic = CompilationWithAnalyzers.GetEffectiveDiagnostics(
                    [invocation.Syntax.CreateDiagnostic(flowRule)],
                    context.Compilation).FirstOrDefault();
                AnalyzerConfigOptionsProvider analyzerConfigOptionsProvider = context.Options.AnalyzerConfigOptionsProvider;
                bool flowRuleEnabled = effectiveDiagnostic is not null
                    && !effectiveDiagnostic.IsSuppressed
                    && IsRuleEnabledByAnalyzerConfig(
                        flowRule,
                        analyzerConfigOptionsProvider,
                        invocation.Syntax.SyntaxTree,
                        context.Compilation.Options.SyntaxTreeOptionsProvider,
                        context.CancellationToken);
                if (flowRuleEnabled)
                {
                    return;
                }
            }
        }

        if (method.Locations.FirstOrDefault() is { IsInSource: true } location)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, location, method.Name));
        }
    }

    private static bool IsRuleEnabledByAnalyzerConfig(
        DiagnosticDescriptor rule,
        AnalyzerConfigOptionsProvider provider,
        SyntaxTree syntaxTree,
        SyntaxTreeOptionsProvider? syntaxTreeOptionsProvider,
        CancellationToken cancellationToken)
    {
        // Per-ID severity is exposed through SyntaxTreeOptionsProvider rather than AnalyzerConfigOptionsProvider.
        if (syntaxTreeOptionsProvider is not null
            && (syntaxTreeOptionsProvider.TryGetDiagnosticValue(syntaxTree, rule.Id, cancellationToken, out ReportDiagnostic ruleSeverity)
                || syntaxTreeOptionsProvider.TryGetGlobalDiagnosticValue(rule.Id, cancellationToken, out ruleSeverity)))
        {
            return ruleSeverity is not ReportDiagnostic.Suppress;
        }

        AnalyzerConfigOptions options = provider.GetOptions(syntaxTree);
        AnalyzerConfigOptions globalOptions = provider.GlobalOptions;
        string? severity = GetSeverity(options, $"dotnet_analyzer_diagnostic.category-{rule.Category}.severity")
            ?? GetSeverity(globalOptions, $"dotnet_analyzer_diagnostic.category-{rule.Category}.severity");
        severity ??= GetSeverity(options, "dotnet_analyzer_diagnostic.severity")
            ?? GetSeverity(globalOptions, "dotnet_analyzer_diagnostic.severity");
        return !string.Equals(severity, "none", StringComparison.OrdinalIgnoreCase);

        static string? GetSeverity(AnalyzerConfigOptions options, string key)
            => options.TryGetValue(key, out string? value) ? value : null;
    }

    private static bool HasTimeout(
        OperationBlockAnalysisContext context,
        IMethodSymbol method,
        ImmutableArray<AttributeData> attributes,
        INamedTypeSymbol timeoutAttributeSymbol)
    {
        AttributeData? timeoutAttribute = attributes.FirstOrDefault(attribute => SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, timeoutAttributeSymbol));
        if (timeoutAttribute is not null)
        {
            // Non-positive timeouts are invalid and reported by MSTEST0093.
            return timeoutAttribute.ConstructorArguments is [{ Value: int timeout }] && timeout > 0;
        }

        return TryGetConfigValue(context, method, TestTimeoutConfigKey, out string? globalTimeout)
            && int.TryParse(globalTimeout, out int globalTimeoutValue)
            && globalTimeoutValue > 0;
    }

    private static bool TryGetConfigValue(OperationBlockAnalysisContext context, IMethodSymbol method, string key, out string? value)
    {
        AnalyzerConfigOptionsProvider provider = context.Options.AnalyzerConfigOptionsProvider;
        foreach (SyntaxReference reference in method.DeclaringSyntaxReferences)
        {
            if (provider.GetOptions(reference.SyntaxTree).TryGetValue(key, out value))
            {
                return true;
            }
        }

        return provider.GlobalOptions.TryGetValue(key, out value)
            || provider.GlobalOptions.TryGetValue("build_property." + key, out value);
    }

    /// <summary>
    /// Decides whether operations observe the test cancellation token, tracking where token values come from so that
    /// unrelated tokens (for example <c>CancellationToken.None</c> or a new <c>CancellationTokenSource</c>) do not count.
    /// </summary>
    private sealed class ObservationAnalysis
    {
        private readonly IMethodSymbol _method;
        private readonly INamedTypeSymbol _testContextSymbol;
        private readonly INamedTypeSymbol _cancellationTokenSymbol;
        private readonly INamedTypeSymbol? _cancellationTokenSourceSymbol;
        private readonly HashSet<ILocalSymbol> _localsCarryingTestToken = [with(SymbolEqualityComparer.Default)];
        private readonly HashSet<TextSpan> _knownUnrelatedParameterReads = [];
        private readonly HashSet<TextSpan> _possibleRefOrOutTokenReads = [];

        public ObservationAnalysis(
            IMethodSymbol method,
            INamedTypeSymbol testContextSymbol,
            INamedTypeSymbol cancellationTokenSymbol,
            INamedTypeSymbol? cancellationTokenSourceSymbol)
        {
            _method = method;
            _testContextSymbol = testContextSymbol;
            _cancellationTokenSymbol = cancellationTokenSymbol;
            _cancellationTokenSourceSymbol = cancellationTokenSourceSymbol;
        }

        public void ComputeKnownUnrelatedParameterReads(ImmutableArray<IOperation> operations, CancellationToken cancellationToken)
        {
            if (_method.Parameters.IsEmpty
                || _method.Parameters[^1] is not { RefKind: RefKind.None } parameter
                || !SymbolEqualityComparer.Default.Equals(parameter.Type, _cancellationTokenSymbol)
                || !operations.OfType<ISimpleAssignmentOperation>().Any(assignment =>
                    assignment.Target is IParameterReferenceOperation target
                    && SymbolEqualityComparer.Default.Equals(target.Parameter, parameter)
                    && IsDefinitelyUnrelatedToken(assignment.Value))
                || operations.Any(operation => operation is ITryOperation)
                || operations.OfType<IParameterReferenceOperation>().Any(reference =>
                    SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter) && HasUncertainParameterFlow(reference)))
            {
                return;
            }

            IOperation root = operations[0];
            while (root.Parent is { } parent)
            {
                root = parent;
            }

            ControlFlowGraph? graph = root switch
            {
                IMethodBodyOperation body => ControlFlowGraph.Create(body, cancellationToken),
                IBlockOperation block => ControlFlowGraph.Create(block, cancellationToken),
                _ => null,
            };
            if (graph is null)
            {
                return;
            }

            bool?[] incoming = new bool?[graph.Blocks.Length];
            var pending = new Queue<BasicBlock>();
            var mayCarryByLocation = new Dictionary<TextSpan, bool>();
            incoming[0] = true;
            pending.Enqueue(graph.Blocks[0]);
            while (pending.Count > 0)
            {
                BasicBlock block = pending.Dequeue();
                bool mayCarry = incoming[block.Ordinal]!.Value;
                foreach (IOperation operation in block.Operations)
                {
                    TrackParameterReads(operation, parameter, ref mayCarry, mayCarryByLocation);
                }

                if (block.BranchValue is { } branchValue)
                {
                    TrackParameterReads(branchValue, parameter, ref mayCarry, mayCarryByLocation);
                }

                Propagate(block.FallThroughSuccessor?.Destination, mayCarry);
                Propagate(block.ConditionalSuccessor?.Destination, mayCarry);
            }

            foreach (KeyValuePair<TextSpan, bool> entry in mayCarryByLocation)
            {
                if (!entry.Value)
                {
                    _knownUnrelatedParameterReads.Add(entry.Key);
                }
            }

            void Propagate(BasicBlock? destination, bool mayCarry)
            {
                if (destination is null || !destination.IsReachable)
                {
                    return;
                }

                bool? previous = incoming[destination.Ordinal];
                bool combined = previous.GetValueOrDefault() || mayCarry;
                if (previous is null || previous.Value != combined)
                {
                    incoming[destination.Ordinal] = combined;
                    pending.Enqueue(destination);
                }
            }
        }

        public void ComputePossibleRefOrOutTokenReads(ImmutableArray<IOperation> operations, CancellationToken cancellationToken)
        {
            var writtenLocals = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
            var earliestWrites = new Dictionary<ILocalSymbol, int>(SymbolEqualityComparer.Default);
            foreach (IArgumentOperation argument in operations.OfType<IArgumentOperation>())
            {
                if (GetRefOrOutLocal(argument) is { } local && IsTokenType(local.Type))
                {
                    writtenLocals.Add(local);
                    int writeEnd = argument.Parent is IInvocationOperation or IObjectCreationOperation
                        ? argument.Parent.Syntax.Span.End
                        : 0;
                    if (!earliestWrites.TryGetValue(local, out int previous) || writeEnd < previous)
                    {
                        earliestWrites[local] = writeEnd;
                    }
                }
            }

            if (writtenLocals.Count == 0)
            {
                return;
            }

            if (operations.OfType<ILocalReferenceOperation>().Any(reference =>
                writtenLocals.Contains(reference.Local) && HasUncertainLocalFlow(reference)))
            {
                MarkPossibleReads();
                return;
            }

            if (operations.Any(operation => operation is ITryOperation))
            {
                // Loops, gotos and exception filters can execute a later write before an earlier read.
                bool preservesReadOrder = !operations.Any(operation =>
                    operation is ILoopOperation or IBranchOperation { BranchKind: BranchKind.GoTo }
                    || (operation is ITryOperation tryOperation && tryOperation.Catches.Any(catchOperation => catchOperation.Filter is not null)));
                MarkPossibleReads(requirePriorWrite: preservesReadOrder);
                return;
            }

            IOperation root = operations[0];
            while (root.Parent is { } parent)
            {
                root = parent;
            }

            ControlFlowGraph? graph = root switch
            {
                IMethodBodyOperation body => ControlFlowGraph.Create(body, cancellationToken),
                IBlockOperation block => ControlFlowGraph.Create(block, cancellationToken),
                _ => null,
            };
            if (graph is null)
            {
                MarkPossibleReads();
                return;
            }

            var incoming = new HashSet<ILocalSymbol>?[graph.Blocks.Length];
            var pending = new Queue<BasicBlock>();
            incoming[0] = [with(SymbolEqualityComparer.Default)];
            pending.Enqueue(graph.Blocks[0]);
            while (pending.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                BasicBlock block = pending.Dequeue();
                var possibleTokens = new HashSet<ILocalSymbol>(incoming[block.Ordinal]!, SymbolEqualityComparer.Default);
                foreach (IOperation operation in block.Operations)
                {
                    TrackRefOrOutLocalReads(operation, possibleTokens);
                }

                if (block.BranchValue is { } branchValue)
                {
                    TrackRefOrOutLocalReads(branchValue, possibleTokens);
                }

                Propagate(block.FallThroughSuccessor?.Destination, possibleTokens);
                Propagate(block.ConditionalSuccessor?.Destination, possibleTokens);
            }

            void MarkPossibleReads(bool requirePriorWrite = false)
            {
                foreach (ILocalReferenceOperation reference in operations.OfType<ILocalReferenceOperation>())
                {
                    if (writtenLocals.Contains(reference.Local)
                        && (!requirePriorWrite || earliestWrites[reference.Local] <= reference.Syntax.SpanStart)
                        && !IsInsideNameOf(reference)
                        && !IsWriteOnlyReference(reference))
                    {
                        _possibleRefOrOutTokenReads.Add(reference.Syntax.Span);
                    }
                }
            }

            void Propagate(BasicBlock? destination, HashSet<ILocalSymbol> possibleTokens)
            {
                if (destination is null || !destination.IsReachable)
                {
                    return;
                }

                if (incoming[destination.Ordinal] is not { } previous)
                {
                    incoming[destination.Ordinal] = new HashSet<ILocalSymbol>(possibleTokens, SymbolEqualityComparer.Default);
                    pending.Enqueue(destination);
                    return;
                }

                int previousCount = previous.Count;
                previous.UnionWith(possibleTokens);
                if (previous.Count != previousCount)
                {
                    pending.Enqueue(destination);
                }
            }
        }

        private bool TrackRefOrOutLocalReads(IOperation operation, HashSet<ILocalSymbol> possibleTokens)
        {
            if (operation is ISimpleAssignmentOperation { Target: ILocalReferenceOperation target } assignment
                && IsTokenType(target.Type))
            {
                bool mayCarry = TrackRefOrOutLocalReads(assignment.Value, possibleTokens);
                if (mayCarry)
                {
                    possibleTokens.Add(target.Local);
                }
                else
                {
                    possibleTokens.Remove(target.Local);
                }

                return mayCarry;
            }

            if (operation is ILocalReferenceOperation reference)
            {
                bool mayCarry = possibleTokens.Contains(reference.Local)
                    && !IsInsideNameOf(reference)
                    && !IsWriteOnlyReference(reference);
                if (mayCarry)
                {
                    _possibleRefOrOutTokenReads.Add(reference.Syntax.Span);
                }

                return mayCarry;
            }

            bool carriesToken = false;
            foreach (IOperation child in operation.ChildOperations)
            {
                carriesToken |= TrackRefOrOutLocalReads(child, possibleTokens);
            }

            ImmutableArray<IArgumentOperation> arguments = operation switch
            {
                IInvocationOperation invocation => invocation.Arguments,
                IObjectCreationOperation creation => creation.Arguments,
                _ => [],
            };
            foreach (IArgumentOperation argument in arguments)
            {
                if (GetRefOrOutLocal(argument) is { } local && IsTokenType(local.Type))
                {
                    possibleTokens.Add(local);
                }
            }

            return carriesToken;
        }

        private static ILocalSymbol? GetRefOrOutLocal(IArgumentOperation argument)
        {
            if (argument.Parameter?.RefKind is not (RefKind.Ref or RefKind.Out))
            {
                return null;
            }

            IOperation value = argument.Value;
            while (value is IConversionOperation or IParenthesizedOperation or IDeclarationExpressionOperation)
            {
                value = value switch
                {
                    IConversionOperation conversion => conversion.Operand,
                    IParenthesizedOperation parenthesized => parenthesized.Operand,
                    IDeclarationExpressionOperation declaration => declaration.Expression,
                    _ => value,
                };
            }

            return (value as ILocalReferenceOperation)?.Local;
        }

        private static bool HasUncertainLocalFlow(ILocalReferenceOperation reference)
        {
            IOperation child = reference;
            for (IOperation? parent = reference.Parent; parent is not null; child = parent, parent = parent.Parent)
            {
                if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation
                    or IVariableDeclaratorOperation { Symbol.RefKind: not RefKind.None }
                    || (parent is IDeconstructionAssignmentOperation deconstruction && ReferenceEquals(deconstruction.Target, child)))
                {
                    return true;
                }
            }

            return reference.Local.RefKind is not RefKind.None;
        }

        private static bool HasUncertainParameterFlow(IParameterReferenceOperation reference)
        {
            IOperation child = reference;
            for (IOperation? parent = reference.Parent; parent is not null; child = parent, parent = parent.Parent)
            {
                if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation
                    or IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out }
                    or IVariableDeclaratorOperation { Symbol.RefKind: not RefKind.None }
                    || (parent is IDeconstructionAssignmentOperation deconstruction && ReferenceEquals(deconstruction.Target, child)))
                {
                    return true;
                }
            }

            return false;
        }

        private void TrackParameterReads(
            IOperation operation,
            IParameterSymbol parameter,
            ref bool mayCarry,
            Dictionary<TextSpan, bool> mayCarryByLocation)
        {
            if (operation is ISimpleAssignmentOperation { Target: IParameterReferenceOperation target } assignment
                && SymbolEqualityComparer.Default.Equals(target.Parameter, parameter))
            {
                TrackParameterReads(assignment.Value, parameter, ref mayCarry, mayCarryByLocation);
                if (IsDefinitelyUnrelatedToken(assignment.Value))
                {
                    mayCarry = false;
                }
                else if (assignment.Value is not IParameterReferenceOperation value
                    || !SymbolEqualityComparer.Default.Equals(value.Parameter, parameter))
                {
                    mayCarry = true;
                }

                return;
            }

            if (operation is IParameterReferenceOperation reference
                && SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter))
            {
                TextSpan location = reference.Syntax.Span;
                mayCarryByLocation[location] = mayCarryByLocation.TryGetValue(location, out bool previous) ? previous || mayCarry : mayCarry;
                return;
            }

            foreach (IOperation child in operation.ChildOperations)
            {
                TrackParameterReads(child, parameter, ref mayCarry, mayCarryByLocation);
            }
        }

        private bool IsDefinitelyUnrelatedToken(IOperation value)
        {
            while (value is IConversionOperation or IParenthesizedOperation)
            {
                value = value is IConversionOperation conversion ? conversion.Operand : ((IParenthesizedOperation)value).Operand;
            }

            return value switch
            {
                IDefaultValueOperation => true,
                IPropertyReferenceOperation { Property: { IsStatic: true, Name: "None" } property }
                    => SymbolEqualityComparer.Default.Equals(property.ContainingType, _cancellationTokenSymbol),
                IObjectCreationOperation creation
                    => SymbolEqualityComparer.Default.Equals(creation.Type, _cancellationTokenSymbol),
                IPropertyReferenceOperation { Property.Name: "Token", Instance: IObjectCreationOperation source }
                    => _cancellationTokenSourceSymbol is not null && SymbolEqualityComparer.Default.Equals(source.Type, _cancellationTokenSourceSymbol),
                _ => false,
            };
        }

        public void ComputeLocalsCarryingTestToken(ImmutableArray<IOperation> operations)
        {
            var localAssignments = new List<(ILocalSymbol Local, IOperation Value)>();
            foreach (IOperation operation in operations)
            {
                switch (operation)
                {
                    case IVariableDeclaratorOperation { Initializer.Value: { } value } declarator:
                        localAssignments.Add((declarator.Symbol, value));
                        break;
                    case IAssignmentOperation { Target: ILocalReferenceOperation target, Value: { } value }:
                        localAssignments.Add((target.Local, value));
                        break;
                }
            }

            // Iterate to a fixed point so that chains such as 'var source = TestContext.CancellationTokenSource; var token = source.Token;' are tracked.
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach ((ILocalSymbol local, IOperation value) in localAssignments)
                {
                    if (!_localsCarryingTestToken.Contains(local)
                        && value.DescendantsAndSelf().Any(ObservesCancellation))
                    {
                        _localsCarryingTestToken.Add(local);
                        changed = true;
                    }
                }
            }
        }

        public bool ObservesCancellation(IOperation operation)
            => operation switch
            {
                // Handing the TestContext to a helper lets the helper observe its token.
                IArgumentOperation { Value: { Type: { } argumentType } argumentValue }
                    when argumentType.Inherits(_testContextSymbol)
                        && (!argumentValue.ConstantValue.HasValue || argumentValue.ConstantValue.Value is not null)
                        && !IsInsideNameOf(operation)
                        && !IsWriteOnlyReference(argumentValue) => true,
                ILocalReferenceOperation or IParameterReferenceOperation or IMemberReferenceOperation or IInvocationOperation or IAwaitOperation or IArrayElementReferenceOperation
                    when IsTokenType(operation.Type) && !IsInsideNameOf(operation) && !IsWriteOnlyReference(operation) => CarriesTestToken(operation),
                _ => false,
            };

        private static bool IsWriteOnlyReference(IOperation operation)
        {
            while (operation.Parent is IConversionOperation or IParenthesizedOperation or IDeclarationExpressionOperation)
            {
                operation = operation.Parent;
            }

            return operation.Parent switch
            {
                ISimpleAssignmentOperation assignment when ReferenceEquals(assignment.Target, operation) => true,
                IArgumentOperation { Parameter.RefKind: RefKind.Out } argument when ReferenceEquals(argument.Value, operation) => true,
                _ => false,
            };
        }

        private static bool IsInsideNameOf(IOperation operation)
        {
            for (IOperation? parent = operation.Parent; parent is not null; parent = parent.Parent)
            {
                if (parent is INameOfOperation)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsTokenType(ITypeSymbol? type)
            => type is not null
                && (SymbolEqualityComparer.Default.Equals(type, _cancellationTokenSymbol)
                    || (_cancellationTokenSourceSymbol is not null && type.Inherits(_cancellationTokenSourceSymbol)));

        private bool CarriesTestToken(IOperation? operation)
            => operation switch
            {
                null => false,
                IConversionOperation conversion => CarriesTestToken(conversion.Operand),

                // default(CancellationToken) is never canceled.
                IDefaultValueOperation => false,

                // Only token values are tracked precisely; other locals (for example helper objects) may expose the test token.
                ILocalReferenceOperation localReference
                    => !IsTokenType(localReference.Type)
                        || _localsCarryingTestToken.Contains(localReference.Local)
                        || _possibleRefOrOutTokenReads.Contains(localReference.Syntax.Span),

                // MSTest can inject the test token into an omitted trailing by-value CancellationToken parameter.
                IParameterReferenceOperation parameterReference
                    => !IsTokenType(parameterReference.Type)
                        || (SymbolEqualityComparer.Default.Equals(parameterReference.Type, _cancellationTokenSymbol)
                            && SymbolEqualityComparer.Default.Equals(parameterReference.Parameter.ContainingSymbol, _method)
                            && parameterReference.Parameter.Ordinal == _method.Parameters.Length - 1
                            && parameterReference.Parameter.RefKind == RefKind.None
                            && !_knownUnrelatedParameterReads.Contains(parameterReference.Syntax.Span)),

                // CancellationToken.None is never canceled.
                IPropertyReferenceOperation { Property: { IsStatic: true, Name: "None" } property }
                    when SymbolEqualityComparer.Default.Equals(property.ContainingType, _cancellationTokenSymbol) => false,

                IMemberReferenceOperation memberReference => memberReference.Instance switch
                {
                    // Static members and members of the test class (for example a token linked in TestInitialize) may carry the test token.
                    null or IInstanceReferenceOperation => true,
                    { Type: { } instanceType } when instanceType.Inherits(_testContextSymbol) => true,
                    { } memberInstance => CarriesTestToken(memberInstance),
                },

                // Callers visit argument descendants separately; only the receiver needs recursive provenance.
                IInvocationOperation invocation
                    => !IsTokenType(invocation.TargetMethod.ContainingType)
                        || CarriesTestToken(invocation.Instance),

                // A new CancellationTokenSource is unrelated unless its separately visited arguments carry the test token.
                IObjectCreationOperation objectCreation
                    => !IsTokenType(objectCreation.Type),

                // Unknown provenance (for example a conditional or awaited value): assume the token may be the test token.
                _ => true,
            };
    }
}
