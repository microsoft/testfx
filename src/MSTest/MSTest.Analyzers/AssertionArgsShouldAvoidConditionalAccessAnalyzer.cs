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
/// MSTEST0026: <inheritdoc cref="Resources.AssertionArgsShouldAvoidConditionalAccessTitle"/>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class AssertionArgsShouldAvoidConditionalAccessAnalyzer : DiagnosticAnalyzer
{
    private static readonly LocalizableResourceString Title = new(nameof(Resources.AssertionArgsShouldAvoidConditionalAccessTitle), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString MessageFormat = new(nameof(Resources.AssertionArgsShouldAvoidConditionalAccessMessageFormat), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString Description = new(nameof(Resources.AssertionArgsShouldAvoidConditionalAccessDescription), Resources.ResourceManager, typeof(Resources));

    internal static readonly DiagnosticDescriptor Rule = DiagnosticDescriptorHelper.Create(
        DiagnosticIds.AssertionArgsShouldAvoidConditionalAccessRuleId,
        Title,
        MessageFormat,
        Description,
        Category.Usage,
        DiagnosticSeverity.Info,
        // Stryker disable once Boolean : static descriptor initializers run once per process, so per-test mutant activation cannot reach them; release tracking (AnalyzerReleases.*.md) validates the default enablement at build time.
        isEnabledByDefault: false);

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; }
        = [Rule];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        // Stryker disable once Statement : concurrent execution only lets Roslyn schedule callbacks in parallel; serial analysis reports the same diagnostics.
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(context =>
        {
            if (context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingAssert, out INamedTypeSymbol? assertSymbol))
            {
                context.RegisterOperationAction(context => AnalyzeOperation(context, assertSymbol, GetAssertArgumentCountToCheck), OperationKind.Invocation);
            }

            if (context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingCollectionAssert, out INamedTypeSymbol? collectionAssertSymbol))
            {
                context.RegisterOperationAction(context => AnalyzeOperation(context, collectionAssertSymbol, GetCollectionAssertArgumentCountToCheck), OperationKind.Invocation);
            }

            if (context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingStringAssert, out INamedTypeSymbol? stringAssertSymbol))
            {
                context.RegisterOperationAction(context => AnalyzeOperation(context, stringAssertSymbol, GetStringAssertArgumentCountToCheck), OperationKind.Invocation);
            }
        });
    }

    private static void AnalyzeOperation(OperationAnalysisContext context, INamedTypeSymbol assertSymbol, Func<string, int> getArgumentCountToCheck)
    {
        var invocationOperation = (IInvocationOperation)context.Operation;

        // This is not an invocation of the expected assertion methods.
        int argumentCountToCheck = getArgumentCountToCheck(invocationOperation.TargetMethod.Name);
        if (argumentCountToCheck == 0
            || !SymbolEqualityComparer.Default.Equals(assertSymbol, invocationOperation.TargetMethod.ContainingType)
            || !HasAnyConditionalAccessOperationChild(invocationOperation, argumentCountToCheck, out Location? additionalLocation))
        {
            return;
        }

        context.ReportDiagnostic(invocationOperation.CreateDiagnostic(Rule, additionalLocations: [additionalLocation], properties: null));
    }

    // Returns the number of leading arguments to check for conditional access, or 0 when the method is not supported.
    private static int GetAssertArgumentCountToCheck(string methodName)
        => methodName switch
        {
            "IsTrue" or "IsFalse" => 1,
            "AreEqual" or "AreNotEqual" or "AreSame" or "AreNotSame" => 2,
            _ => 0,
        };

    private static int GetCollectionAssertArgumentCountToCheck(string methodName)
        => methodName switch
        {
            // It is unclear whether CollectionAssert.Contains(myCollection, expression_with_conditional_access) is genuinely problematic; a codefix may not always yield the correct result for this case.
            // We might only need to check one argument (the collection itself).
            // Same applies to DoesNotContain
            "AreEqual" or "AreNotEqual" or "AreEquivalent" or "AreNotEquivalent" or "Contains" or "DoesNotContain" or "IsSubsetOf" or "IsNotSubsetOf" or "AllItemsAreInstancesOfType" => 2,
            "AllItemsAreNotNull" or "AllItemsAreUnique" => 1,
            _ => 0,
        };

    private static int GetStringAssertArgumentCountToCheck(string methodName)
        => methodName is "Contains" or "StartsWith" or "EndsWith" or "Matches" or "DoesNotMatch" ? 2 : 0;

    private static bool HasAnyConditionalAccessOperationChild(IInvocationOperation invocationOperation, int argumentCountToCheck, [NotNullWhen(true)] out Location? additionalLocation)
    {
        foreach (IArgumentOperation argument in invocationOperation.Arguments)
        {
            if (argument.Parameter is null || argument.Parameter.Ordinal >= argumentCountToCheck)
            {
                continue;
            }

            // Check for conversion operations with conditional access => (s?.Length).
            IOperation value = argument.Value.WalkDownConversion();

            // Check for conditional access
            //      a?.b
            //      a?.b?.c
            //      a.b?.c
            if (value.Kind == OperationKind.ConditionalAccess)
            {
                additionalLocation = value.Syntax.GetLocation();
                return true;
            }

            // Check for binary operations with conditional access => s?.Length > 1.
            if (value is IBinaryOperation binaryOperation)
            {
                if (binaryOperation.LeftOperand.Kind == OperationKind.ConditionalAccess)
                {
                    additionalLocation = binaryOperation.LeftOperand.Syntax.GetLocation();
                    return true;
                }
                else if (binaryOperation.RightOperand.Kind == OperationKind.ConditionalAccess)
                {
                    additionalLocation = binaryOperation.RightOperand.Syntax.GetLocation();
                    return true;
                }
            }
        }

        additionalLocation = null;
        return false;
    }
}
