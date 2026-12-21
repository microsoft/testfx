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
/// MSTEST0068: Use 'Assert' instead of 'CollectionAssert'.
/// </summary>
/// <remarks>
/// The analyzer captures <c>CollectionAssert</c> method calls and suggests using equivalent
/// <c>Assert</c> methods. The mapping is:
/// <list type="bullet">
/// <item><description><c>CollectionAssert.AreEqual(a, b)</c> → <c>Assert.AreSequenceEqual(a, b)</c></description></item>
/// <item><description><c>CollectionAssert.AreNotEqual(a, b)</c> → <c>Assert.AreNotSequenceEqual(a, b)</c></description></item>
/// <item><description><c>CollectionAssert.AreEquivalent(a, b)</c> → <c>Assert.AreSequenceEqual(a, b, SequenceOrder.InAnyOrder)</c></description></item>
/// <item><description><c>CollectionAssert.AreNotEquivalent(a, b)</c> → <c>Assert.AreNotSequenceEqual(a, b, SequenceOrder.InAnyOrder)</c></description></item>
/// <item><description><c>CollectionAssert.IsSubsetOf(subset, superset)</c> → <c>Assert.ContainsAll(subset, superset)</c></description></item>
/// <item><description><c>CollectionAssert.IsNotSubsetOf(subset, superset)</c> → <c>Assert.DoesNotContainAll(subset, superset)</c></description></item>
/// <item><description><c>CollectionAssert.AllItemsAreNotNull(a)</c> → <c>Assert.AreAllNotNull(a)</c></description></item>
/// <item><description><c>CollectionAssert.AllItemsAreUnique(a)</c> → <c>Assert.AreAllDistinct(a)</c></description></item>
/// <item><description><c>CollectionAssert.Contains(coll, x)</c> → <c>Assert.Contains(x, coll)</c> (argument order swap)</description></item>
/// <item><description><c>CollectionAssert.DoesNotContain(coll, x)</c> → <c>Assert.DoesNotContain(x, coll)</c> (argument order swap)</description></item>
/// </list>
/// Overloads of <c>AreEqual</c>/<c>AreNotEqual</c> that take an <c>IComparer</c> are skipped because
/// <c>Assert.AreSequenceEqual</c> expects an <c>IEqualityComparer&lt;T&gt;</c> (different semantics).
/// Comparer-bearing equivalence overloads are not migrated because they reject null comparers,
/// while sequence assertions use the default comparer.
/// Recursive equality of nested collections requires manual review; shallow sequence equality is not equivalent.
/// <c>AllItemsAreInstancesOfType</c> is not migrated because it accepts null elements,
/// while <c>Assert.AreAllOfType</c> rejects them.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class CollectionAssertToAssertAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// Key used by the code-fix to recover the rewrite strategy from the diagnostic properties.
    /// Values are <see cref="FixKindSimple"/>, <see cref="FixKindSwapTwoArgs"/>, or <see cref="FixKindAddInAnyOrder"/>.
    /// </summary>
    internal const string FixKindKey = nameof(FixKindKey);

    internal const string FixKindSimple = "Simple";
    internal const string FixKindSwapTwoArgs = "SwapTwoArgs";
    internal const string FixKindAddInAnyOrder = "AddInAnyOrder";
    // Retain the old discriminator so the fixer can reject diagnostics from earlier analyzer versions.
    internal const string FixKindInstanceOfType = "InstanceOfType";

    private static readonly LocalizableResourceString Title = new(nameof(Resources.CollectionAssertToAssertTitle), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString MessageFormat = new(nameof(Resources.CollectionAssertToAssertMessageFormat), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString Description = new(nameof(Resources.CollectionAssertToAssertDescription), Resources.ResourceManager, typeof(Resources));

    internal static readonly DiagnosticDescriptor Rule = DiagnosticDescriptorHelper.Create(
        DiagnosticIds.CollectionAssertToAssertRuleId,
        Title,
        MessageFormat,
        Description,
        Category.Usage,
        DiagnosticSeverity.Info,
        // Stryker disable once Boolean : static descriptor initializers run once per process, so per-test mutant activation cannot reach them; release tracking (AnalyzerReleases.*.md) validates the default enablement at build time.
        isEnabledByDefault: true);

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Rule];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        // Stryker disable once Statement : concurrent execution only lets Roslyn schedule callbacks in parallel; serial analysis reports the same diagnostics.
        context.EnableConcurrentExecution();
        AssertToAssertAnalyzerHelpers.RegisterCompilationStart(
            context,
            WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingCollectionAssert,
            AnalyzeInvocationOperation);
    }

    private static void AnalyzeInvocationOperation(OperationAnalysisContext context, INamedTypeSymbol sourceAssertTypeSymbol)
    {
        if (!AssertToAssertAnalyzerHelpers.TryGetTargetMethod(context, sourceAssertTypeSymbol, out IInvocationOperation operation, out IMethodSymbol targetMethod))
        {
            return;
        }

        (string AssertMethodName, string FixKind)? mapping = targetMethod.Name switch
        {
            "AreEqual" when !HasIComparerParameter(targetMethod) => ("AreSequenceEqual", FixKindSimple),
            "AreNotEqual" when !HasIComparerParameter(targetMethod) => ("AreNotSequenceEqual", FixKindSimple),
            "AreEquivalent" when !targetMethod.IsGenericMethod && !HasIComparerParameter(targetMethod) => ("AreSequenceEqual", FixKindAddInAnyOrder),
            "AreNotEquivalent" when !targetMethod.IsGenericMethod && !HasIComparerParameter(targetMethod) => ("AreNotSequenceEqual", FixKindAddInAnyOrder),
            "IsSubsetOf" => ("ContainsAll", FixKindSimple),
            "IsNotSubsetOf" => ("DoesNotContainAll", FixKindSimple),
            "AllItemsAreNotNull" => ("AreAllNotNull", FixKindSimple),
            "AllItemsAreUnique" => ("AreAllDistinct", FixKindSimple),
            "Contains" => ("Contains", FixKindSwapTwoArgs),
            "DoesNotContain" => ("DoesNotContain", FixKindSwapTwoArgs),
            _ => null,
        };

        if (mapping is not { } map)
        {
            return;
        }

        if (map.AssertMethodName is "ContainsAll" or "DoesNotContainAll"
            && (!context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingAssert, out INamedTypeSymbol? assertType)
                || !assertType.GetMembers(map.AssertMethodName).OfType<IMethodSymbol>().Any(method =>
                    method.IsStatic
                    && !method.IsGenericMethod
                    && method.DeclaredAccessibility == Accessibility.Public
                    && method.Parameters.Length >= 3
                    && method.Parameters[0].Type.SpecialType == SpecialType.System_Collections_IEnumerable
                    && method.Parameters[1].Type.SpecialType == SpecialType.System_Collections_IEnumerable
                    && method.Parameters[2].Type.SpecialType == SpecialType.System_String)))
        {
            return;
        }

        // Sanity-check the operand count for the rewrite strategies that require it.
        if ((map.FixKind is FixKindSwapTwoArgs or FixKindAddInAnyOrder)
            && operation.Arguments.Length < 2)
        {
            return;
        }

        ImmutableDictionary<string, string?> properties = ImmutableDictionary<string, string?>.Empty
            .Add(AssertToAssertAnalyzerHelpers.ProperAssertMethodNameKey, map.AssertMethodName)
            .Add(FixKindKey, map.FixKind);

        context.ReportDiagnostic(context.Operation.CreateDiagnostic(
            Rule,
            properties: properties,
            map.AssertMethodName,
            targetMethod.Name));
    }

    private static bool HasIComparerParameter(IMethodSymbol method)
    {
        foreach (IParameterSymbol parameter in method.Parameters)
        {
            ITypeSymbol type = parameter.Type;
            if (type is INamedTypeSymbol named
                && (named.Name == "IComparer" || named.Name == "IEqualityComparer")
                && named.ContainingNamespace?.ToDisplayString() is "System.Collections" or "System.Collections.Generic")
            {
                return true;
            }
        }

        return false;
    }
}
