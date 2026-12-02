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
/// MSTEST0094: <inheritdoc cref="Resources.CooperativeCancellationTestShouldObserveCancellationTokenTitle"/>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class CooperativeCancellationTestShouldObserveCancellationTokenAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// Analyzer config key mirroring the runsettings <c>CooperativeCancellationTimeout</c> and testconfig.json
    /// <c>timeout:useCooperativeCancellation</c> settings, which analyzers cannot read.
    /// </summary>
    internal const string CooperativeCancellationConfigKey = "mstest_cooperative_cancellation_timeout";

    /// <summary>
    /// Analyzer config key mirroring the runsettings <c>TestTimeout</c> and testconfig.json <c>timeout:test</c>
    /// settings, which apply a timeout to test methods without a <c>[Timeout]</c> attribute.
    /// </summary>
    internal const string TestTimeoutConfigKey = "mstest_test_timeout";

    private const string CooperativeCancellationPropertyName = "CooperativeCancellation";

    private static readonly LocalizableResourceString Title = new(nameof(Resources.CooperativeCancellationTestShouldObserveCancellationTokenTitle), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString Description = new(nameof(Resources.CooperativeCancellationTestShouldObserveCancellationTokenDescription), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString MessageFormat = new(nameof(Resources.CooperativeCancellationTestShouldObserveCancellationTokenMessageFormat), Resources.ResourceManager, typeof(Resources));

    internal static readonly DiagnosticDescriptor Rule = DiagnosticDescriptorHelper.Create(
        DiagnosticIds.CooperativeCancellationTestShouldObserveCancellationTokenRuleId,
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

            context.RegisterOperationBlockAction(context => AnalyzeOperationBlock(
                context, testMethodAttributeSymbol, timeoutAttributeSymbol, testContextSymbol, cancellationTokenSymbol, cancellationTokenSourceSymbol));
        });
    }

    private static void AnalyzeOperationBlock(
        OperationBlockAnalysisContext context,
        INamedTypeSymbol testMethodAttributeSymbol,
        INamedTypeSymbol timeoutAttributeSymbol,
        INamedTypeSymbol testContextSymbol,
        INamedTypeSymbol cancellationTokenSymbol,
        INamedTypeSymbol? cancellationTokenSourceSymbol)
    {
        if (context.OwningSymbol is not IMethodSymbol { MethodKind: MethodKind.Ordinary } method
            || context.OperationBlocks.IsEmpty)
        {
            return;
        }

        ImmutableArray<AttributeData> attributes = method.GetAttributes();
        if (!attributes.Any(attribute => attribute.AttributeClass.Inherits(testMethodAttributeSymbol))
            || !RunsWithCooperativeCancellation(context, method, attributes, timeoutAttributeSymbol))
        {
            return;
        }

        foreach (IOperation block in context.OperationBlocks)
        {
            if (block.Kind is OperationKind.None or OperationKind.Attribute or OperationKind.ParameterInitializer)
            {
                // Attribute arguments and parameter default values are not part of the test body.
                continue;
            }

            foreach (IOperation operation in block.DescendantsAndSelf())
            {
                if (ObservesCancellation(operation, testContextSymbol, cancellationTokenSymbol, cancellationTokenSourceSymbol))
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

    private static bool RunsWithCooperativeCancellation(
        OperationBlockAnalysisContext context,
        IMethodSymbol method,
        ImmutableArray<AttributeData> attributes,
        INamedTypeSymbol timeoutAttributeSymbol)
    {
        AttributeData? timeoutAttribute = attributes.FirstOrDefault(attribute => SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, timeoutAttributeSymbol));
        if (timeoutAttribute is not null)
        {
            // An explicit attribute value wins over the run configuration, as it does at run time.
            foreach (KeyValuePair<string, TypedConstant> namedArgument in timeoutAttribute.NamedArguments)
            {
                if (namedArgument.Key == CooperativeCancellationPropertyName && namedArgument.Value.Value is bool cooperativeCancellation)
                {
                    return cooperativeCancellation;
                }
            }

            return IsCooperativeCancellationConfigured(context, method);
        }

        // Without [Timeout], cooperative cancellation only applies when a global test timeout is configured.
        return IsCooperativeCancellationConfigured(context, method)
            && TryGetConfigValue(context, method, TestTimeoutConfigKey, out string? timeout)
            && int.TryParse(timeout, out int timeoutValue)
            && timeoutValue > 0;
    }

    private static bool IsCooperativeCancellationConfigured(OperationBlockAnalysisContext context, IMethodSymbol method)
        => TryGetConfigValue(context, method, CooperativeCancellationConfigKey, out string? value)
            && bool.TryParse(value, out bool enabled)
            && enabled;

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

    private static bool ObservesCancellation(
        IOperation operation,
        INamedTypeSymbol testContextSymbol,
        INamedTypeSymbol cancellationTokenSymbol,
        INamedTypeSymbol? cancellationTokenSourceSymbol)
    {
        switch (operation)
        {
            // Handing the TestContext to a helper lets the helper observe its token.
            case IArgumentOperation { Value.Type: { } argumentType } when argumentType.Inherits(testContextSymbol):
                return true;

            // CancellationToken.None and default(CancellationToken) are never canceled.
            case IPropertyReferenceOperation { Property: { IsStatic: true, Name: "None" } property }
                when SymbolEqualityComparer.Default.Equals(property.ContainingType, cancellationTokenSymbol):
                return false;

            case IPropertyReferenceOperation or IFieldReferenceOperation or IParameterReferenceOperation or ILocalReferenceOperation or IInvocationOperation:
                ITypeSymbol? type = operation.Type;
                return type is not null
                    && (SymbolEqualityComparer.Default.Equals(type, cancellationTokenSymbol)
                        || (cancellationTokenSourceSymbol is not null && type.Inherits(cancellationTokenSourceSymbol)));

            default:
                return false;
        }
    }
}
