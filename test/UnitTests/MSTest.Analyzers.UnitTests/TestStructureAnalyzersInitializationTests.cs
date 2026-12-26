// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class TestStructureAnalyzersInitializationTests
{
    public static IEnumerable<object[]> Analyzers =>
    [
        [new AssemblyCleanupShouldBeValidAnalyzer()],
        [new AssemblyFixtureProviderNotSupportedWithNativeAotAnalyzer()],
        [new AssemblyInitializeShouldBeValidAnalyzer()],
        [new ClassCleanupShouldBeValidAnalyzer()],
        [new ClassInitializeShouldBeValidAnalyzer()],
        [new DoNotStoreStaticTestContextAnalyzer()],
        [new DoNotUseShadowingAnalyzer()],
        [new DoNotUseSystemDescriptionAttributeAnalyzer()],
        [new GlobalTestFixtureShouldBeValidAnalyzer()],
        [new PreferConstructorOverTestInitializeAnalyzer()],
        [new PreferDisposeOverTestCleanupAnalyzer()],
        [new PreferTestCleanupOverDisposeAnalyzer()],
        [new PreferTestInitializeOverConstructorAnalyzer()],
        [new PublicMethodShouldBeTestMethodAnalyzer()],
        [new PublicTypeShouldBeTestClassAnalyzer()],
        [new TestClassAttributeShouldNotBeAppliedToAbstractClassAnalyzer()],
        [new TestClassShouldBeValidAnalyzer()],
        [new TestClassShouldHaveTestMethodAnalyzer()],
        [new TestCleanupShouldBeValidAnalyzer()],
        [new TestContextPropertyUsageAnalyzer()],
        [new TestContextShouldBeValidAnalyzer()],
        [new TestInitializeShouldBeValidAnalyzer()],
        [new TestMethodShouldBeValidAnalyzer()],
        [new TypeContainingTestMethodShouldBeATestClassAnalyzer()],
        [new UseConditionBaseWithTestClassAnalyzer()],
        [new UseDeploymentItemWithTestMethodOrTestClassAnalyzer()],
    ];

    [TestMethod]
    [DynamicData(nameof(Analyzers))]
    public void Initialize_EnablesConcurrentExecutionAndSkipsGeneratedCode(DiagnosticAnalyzer analyzer)
    {
        var context = new RecordingAnalysisContext();

        analyzer.Initialize(context);

        Assert.IsTrue(context.ConcurrentExecutionEnabled);
        Assert.AreEqual(GeneratedCodeAnalysisFlags.None, context.GeneratedCodeAnalysisFlags);
    }

    public static IEnumerable<object[]> ExpectedDescriptors =>
    [
        [new AssemblyCleanupShouldBeValidAnalyzer(), "MSTEST0013|Usage|Warning|True|"],
        [new AssemblyFixtureProviderNotSupportedWithNativeAotAnalyzer(), "MSTEST0072|Usage|Warning|True|"],
        [new AssemblyInitializeShouldBeValidAnalyzer(), "MSTEST0012|Usage|Warning|True|"],
        [new ClassCleanupShouldBeValidAnalyzer(), "MSTEST0011|Usage|Warning|True|"],
        [new ClassInitializeShouldBeValidAnalyzer(), "MSTEST0010|Usage|Warning|True|"],
        [new DoNotStoreStaticTestContextAnalyzer(), "MSTEST0024|Usage|Warning|True|"],
        [new DoNotUseShadowingAnalyzer(), "MSTEST0036|Design|Warning|True|"],
        [new DoNotUseSystemDescriptionAttributeAnalyzer(), "MSTEST0031|Usage|Warning|True|"],
        [new GlobalTestFixtureShouldBeValidAnalyzer(), "MSTEST0050|Usage|Warning|True|"],
        [new PreferConstructorOverTestInitializeAnalyzer(), "MSTEST0020|Design|Info|False|DisableInAllMode"],
        [new PreferDisposeOverTestCleanupAnalyzer(), "MSTEST0021|Design|Info|False|DisableInAllMode"],
        [new PreferTestCleanupOverDisposeAnalyzer(), "MSTEST0022|Design|Info|False|DisableInAllMode"],
        [new PreferTestInitializeOverConstructorAnalyzer(), "MSTEST0019|Design|Info|False|DisableInAllMode"],
        [new PublicMethodShouldBeTestMethodAnalyzer(), "MSTEST0029|Design|Info|False|"],
        [new PublicTypeShouldBeTestClassAnalyzer(), "MSTEST0004|Design|Info|False|"],
        [new TestClassAttributeShouldNotBeAppliedToAbstractClassAnalyzer(), "MSTEST0085|Usage|Info|True|"],
        [new TestClassShouldBeValidAnalyzer(), "MSTEST0002|Usage|Warning|True|;MSTEST0002|Usage|Warning|True|"],
        [new TestClassShouldHaveTestMethodAnalyzer(), "MSTEST0016|Design|Info|True|"],
        [new TestCleanupShouldBeValidAnalyzer(), "MSTEST0009|Usage|Warning|True|"],
        [new TestContextPropertyUsageAnalyzer(), "MSTEST0048|Usage|Warning|True|"],
        [new TestContextShouldBeValidAnalyzer(), "MSTEST0005|Usage|Warning|True|"],
        [new TestInitializeShouldBeValidAnalyzer(), "MSTEST0008|Usage|Warning|True|"],
        [new TestMethodShouldBeValidAnalyzer(), "MSTEST0003|Usage|Warning|True|EscalateToErrorInRecommended"],
        [new TypeContainingTestMethodShouldBeATestClassAnalyzer(), "MSTEST0030|Usage|Warning|True|"],
        [new UseConditionBaseWithTestClassAnalyzer(), "MSTEST0041|Usage|Warning|True|"],
        [new UseDeploymentItemWithTestMethodOrTestClassAnalyzer(), "MSTEST0035|Usage|Warning|True|"],
    ];

    [TestMethod]
    [DynamicData(nameof(ExpectedDescriptors))]
    public void SupportedDiagnostics_HaveExpectedDefaultConfiguration(DiagnosticAnalyzer analyzer, string expected)
    {
        string actual = string.Join(";", analyzer.SupportedDiagnostics.Select(descriptor =>
            $"{descriptor.Id}|{descriptor.Category}|{descriptor.DefaultSeverity}|{descriptor.IsEnabledByDefault}|{string.Join(",", descriptor.CustomTags)}"));

        Assert.AreEqual(expected, actual);
    }

    private sealed class RecordingAnalysisContext : AnalysisContext
    {
        public bool ConcurrentExecutionEnabled { get; private set; }

        public GeneratedCodeAnalysisFlags? GeneratedCodeAnalysisFlags { get; private set; }

        public override void EnableConcurrentExecution() => ConcurrentExecutionEnabled = true;

        public override void ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags analysisMode) => GeneratedCodeAnalysisFlags = analysisMode;

        public override void RegisterCodeBlockAction(Action<CodeBlockAnalysisContext> action)
        {
        }

        public override void RegisterCodeBlockStartAction<TLanguageKindEnum>(Action<CodeBlockStartAnalysisContext<TLanguageKindEnum>> action)
        {
        }

        public override void RegisterCompilationAction(Action<CompilationAnalysisContext> action)
        {
        }

        public override void RegisterCompilationStartAction(Action<CompilationStartAnalysisContext> action)
        {
        }

        public override void RegisterSemanticModelAction(Action<SemanticModelAnalysisContext> action)
        {
        }

        public override void RegisterSymbolAction(Action<SymbolAnalysisContext> action, ImmutableArray<SymbolKind> symbolKinds)
        {
        }

        public override void RegisterSyntaxNodeAction<TLanguageKindEnum>(Action<SyntaxNodeAnalysisContext> action, ImmutableArray<TLanguageKindEnum> syntaxKinds)
        {
        }

        public override void RegisterSyntaxTreeAction(Action<SyntaxTreeAnalysisContext> action)
        {
        }
    }
}
