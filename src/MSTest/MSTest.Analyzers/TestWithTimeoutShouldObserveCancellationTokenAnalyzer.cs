// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Analyzer.Utilities.Extensions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using MSTest.Analyzers.Helpers;

namespace MSTest.Analyzers;

/// <summary>
/// MSTEST0094: <inheritdoc cref="Resources.TestWithTimeoutShouldObserveCancellationTokenTitle"/>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed partial class TestWithTimeoutShouldObserveCancellationTokenAnalyzer : DiagnosticAnalyzer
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
        string categoryKey = $"dotnet_analyzer_diagnostic.category-{rule.Category}.severity";
        string? severity = GetSeverity(options, categoryKey);

        // The compiler merges the global config into every tree's options, so the global fallbacks only matter for hosts that expose them separately.
        // Stryker disable once all : not observable with the compiler's options provider (see above).
        severity ??= GetSeverity(globalOptions, categoryKey);
        severity ??= GetSeverity(options, "dotnet_analyzer_diagnostic.severity");

        // Stryker disable once all : not observable with the compiler's options provider (see above).
        severity ??= GetSeverity(globalOptions, "dotnet_analyzer_diagnostic.severity");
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
}
