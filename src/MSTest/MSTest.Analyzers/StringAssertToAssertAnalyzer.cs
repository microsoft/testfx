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
/// MSTEST0046: Use 'Assert' instead of 'StringAssert'.
/// </summary>
/// <remarks>
/// The analyzer captures StringAssert method calls and suggests using equivalent Assert methods:
/// <list type="bullet">
/// <item>
/// <description>
/// <code>StringAssert.Contains(value, substring)</code> → <code>Assert.Contains(substring, value)</code>
/// </description>
/// </item>
/// <item>
/// <description>
/// <code>StringAssert.StartsWith(value, substring)</code> → <code>Assert.StartsWith(substring, value)</code>
/// </description>
/// </item>
/// <item>
/// <description>
/// <code>StringAssert.EndsWith(value, substring)</code> → <code>Assert.EndsWith(substring, value)</code>
/// </description>
/// </item>
/// <item>
/// <description>
/// <code>StringAssert.Matches(value, pattern)</code> → <code>Assert.Matches(pattern, value)</code>
/// </description>
/// </item>
/// <item>
/// <description>
/// <code>StringAssert.DoesNotMatch(value, pattern)</code> → <code>Assert.DoesNotMatch(pattern, value)</code>
/// </description>
/// </item>
/// </list>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class StringAssertToAssertAnalyzer : DiagnosticAnalyzer
{
    private static readonly LocalizableResourceString Title = new(nameof(Resources.StringAssertToAssertTitle), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString MessageFormat = new(nameof(Resources.StringAssertToAssertMessageFormat), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString Description = new(nameof(Resources.StringAssertToAssertDescription), Resources.ResourceManager, typeof(Resources));

    internal static readonly DiagnosticDescriptor Rule = DiagnosticDescriptorHelper.Create(
        DiagnosticIds.StringAssertToAssertRuleId,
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
            WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingStringAssert,
            AnalyzeInvocationOperation);
    }

    private static void AnalyzeInvocationOperation(OperationAnalysisContext context, INamedTypeSymbol sourceAssertTypeSymbol)
    {
        if (!AssertToAssertAnalyzerHelpers.TryGetTargetMethod(context, sourceAssertTypeSymbol, out IInvocationOperation operation, out IMethodSymbol targetMethod))
        {
            return;
        }

        // Map StringAssert methods to their equivalent Assert methods
        string? assertMethodName = targetMethod.Name switch
        {
            "Contains" => "Contains",
            "StartsWith" => "StartsWith",
            "EndsWith" => "EndsWith",
            "Matches" => "MatchesRegex",
            "DoesNotMatch" => "DoesNotMatchRegex",
            _ => null,
        };

        if (assertMethodName is null)
        {
            return;
        }

        // StringAssert methods all have at least 2 arguments that need to be swapped
        if (operation.Arguments.Length < 2)
        {
            return;
        }

        ImmutableDictionary<string, string?> properties = ImmutableDictionary<string, string?>.Empty.Add(AssertToAssertAnalyzerHelpers.ProperAssertMethodNameKey, assertMethodName);

        context.ReportDiagnostic(context.Operation.CreateDiagnostic(
            Rule,
            properties: properties,
            assertMethodName,
            targetMethod.Name));
    }
}
