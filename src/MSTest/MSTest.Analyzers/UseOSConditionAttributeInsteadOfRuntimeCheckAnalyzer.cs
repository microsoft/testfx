// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Analyzer.Utilities.Extensions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using MSTest.Analyzers.Helpers;
using MSTest.Analyzers.RoslynAnalyzerHelpers;

namespace MSTest.Analyzers;

/// <summary>
/// MSTEST0061: Use '[OSCondition]' attribute instead of 'RuntimeInformation.IsOSPlatform' calls with early return or 'Assert.Inconclusive'.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class UseOSConditionAttributeInsteadOfRuntimeCheckAnalyzer : DiagnosticAnalyzer
{
    internal const string IsNegatedKey = nameof(IsNegatedKey);
    internal const string OSPlatformKey = nameof(OSPlatformKey);

    private static readonly LocalizableResourceString Title = new(nameof(Resources.UseOSConditionAttributeInsteadOfRuntimeCheckTitle), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString MessageFormat = new(nameof(Resources.UseOSConditionAttributeInsteadOfRuntimeCheckMessageFormat), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString Description = new(nameof(Resources.UseOSConditionAttributeInsteadOfRuntimeCheckDescription), Resources.ResourceManager, typeof(Resources));

    internal static readonly DiagnosticDescriptor Rule = DiagnosticDescriptorHelper.Create(
        DiagnosticIds.UseOSConditionAttributeInsteadOfRuntimeCheckRuleId,
        Title,
        MessageFormat,
        Description,
        Category.Usage,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; }
        = [Rule];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        ConditionGuardHelper.RegisterSkipGuardAnalyzer(context, static compilation =>
        {
            // Try to get RuntimeInformation.IsOSPlatform method
            IMethodSymbol? isOSPlatformMethod = null;
            if (compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemRuntimeInteropServicesRuntimeInformation, out INamedTypeSymbol? runtimeInformationSymbol))
            {
                isOSPlatformMethod = runtimeInformationSymbol.GetMembers("IsOSPlatform")
                    .OfType<IMethodSymbol>()
                    .FirstOrDefault(m => m.Parameters.Length == 1);
            }

            // Try to get OperatingSystem type for IsWindows, IsLinux, etc.
            compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemOperatingSystem, out INamedTypeSymbol? operatingSystemSymbol);

            // We need at least one of the two types
            return isOSPlatformMethod is null && operatingSystemSymbol is null
                ? null
                : (operationContext, conditionalOperation) => AnalyzeIfStatement(operationContext, conditionalOperation, isOSPlatformMethod, operatingSystemSymbol);
        });
    }

    private static void AnalyzeIfStatement(
        OperationAnalysisContext context,
        IConditionalOperation conditionalOperation,
        IMethodSymbol? isOSPlatformMethod,
        INamedTypeSymbol? operatingSystemSymbol)
    {
        // Check if the condition is a RuntimeInformation.IsOSPlatform call or OperatingSystem.Is* call (or negation of it)
        if (!TryGetOSPlatformFromCondition(conditionalOperation.Condition, isOSPlatformMethod, operatingSystemSymbol, out bool isNegated, out string? osPlatform))
        {
            return;
        }

        // Report diagnostic
        ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
        properties.Add(IsNegatedKey, isNegated.ToString());
        properties.Add(OSPlatformKey, osPlatform);

        context.ReportDiagnostic(conditionalOperation.CreateDiagnostic(
            Rule,
            properties: properties.ToImmutable()));
    }

    private static bool TryGetOSPlatformFromCondition(IOperation condition, IMethodSymbol? isOSPlatformMethod, INamedTypeSymbol? operatingSystemSymbol, out bool isNegated, out string? osPlatform)
    {
        isNegated = false;
        osPlatform = null;

        IOperation actualCondition = condition;

        // Handle negation: !RuntimeInformation.IsOSPlatform(...) or !OperatingSystem.IsWindows()
        if (actualCondition is IUnaryOperation { OperatorKind: UnaryOperatorKind.Not } unaryOp)
        {
            isNegated = true;
            actualCondition = unaryOp.Operand;
        }

        // Walk down any conversions
        actualCondition = actualCondition.WalkDownConversion();

        if (actualCondition is not IInvocationOperation invocation)
        {
            return false;
        }

        // Check for RuntimeInformation.IsOSPlatform
        if (isOSPlatformMethod is not null &&
            SymbolEqualityComparer.Default.Equals(invocation.TargetMethod, isOSPlatformMethod))
        {
            return TryGetOSPlatformFromIsOSPlatformCall(invocation, out osPlatform);
        }

        // Check for OperatingSystem.Is* methods
        return operatingSystemSymbol is not null &&
            SymbolEqualityComparer.Default.Equals(invocation.TargetMethod.ContainingType, operatingSystemSymbol) &&
            TryGetOSPlatformFromOperatingSystemCall(invocation, out osPlatform);
    }

    private static bool TryGetOSPlatformFromIsOSPlatformCall(IInvocationOperation invocation, out string? osPlatform)
    {
        osPlatform = null;

        // Get the OS platform from the argument
        if (invocation.Arguments.Length != 1)
        {
            return false;
        }

        IOperation argumentValue = invocation.Arguments[0].Value.WalkDownConversion();

        // The argument is typically OSPlatform.Windows, OSPlatform.Linux, etc.
        if (argumentValue is IPropertyReferenceOperation propertyRef)
        {
            osPlatform = propertyRef.Property.Name;
            return true;
        }

        // Could also be OSPlatform.Create("...") call
        if (argumentValue is IInvocationOperation createInvocation &&
            createInvocation.TargetMethod.Name == "Create" &&
            createInvocation.Arguments.Length == 1 &&
            createInvocation.Arguments[0].Value.ConstantValue is { HasValue: true, Value: string platformName })
        {
            osPlatform = platformName;
            return true;
        }

        return false;
    }

    private static bool TryGetOSPlatformFromOperatingSystemCall(IInvocationOperation invocation, out string? osPlatform)
    {
        osPlatform = null;

        // Map OperatingSystem.Is* methods to platform names
        string methodName = invocation.TargetMethod.Name;
        osPlatform = methodName switch
        {
            "IsWindows" => "Windows",
            "IsLinux" => "Linux",
            "IsMacOS" => "OSX",
            "IsFreeBSD" => "FreeBSD",
            "IsAndroid" => "Android",
            "IsIOS" => "iOS",
            "IsTvOS" => "tvOS",
            "IsWatchOS" => "watchOS",
            "IsBrowser" => "Browser",
            "IsWasi" => "Wasi",
            "IsMacCatalyst" => "MacCatalyst",
            _ => null,
        };

        return osPlatform is not null;
    }
}
