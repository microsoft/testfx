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

                // MSTEST0049 already reports a call that can receive the token at a more precise location, with a code fix.
                if (operation is IInvocationOperation invocation
                    && FlowTestContextCancellationTokenAnalyzer.GetUnflowedCancellationTokenParameter(invocation, cancellationTokenSymbol, linqExpressionType) is not null)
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
