// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    [TestMethod]
    public async Task ModuleReview_FileLevelAndNestedModuleSignatures_AreValid()
    {
        const string source = """
module Consumer.FileLevelModule
open System.Threading.Tasks
open Microsoft.VisualStudio.TestTools.UnitTesting

[<TestMethod>]
let Run() = ()
[<TestMethod>]
let TaskTest() : Task = Task.CompletedTask
[<TestMethod>]
let ValueTaskTest() = ValueTask()
[<TestMethod; DataRow(42)>]
let GenericTest<'T>(value: 'T) = ()

module Nested =
    [<TestMethod>]
    let NestedTest() = ()

[<TestClass>]
module Explicit =
    [<TestMethod>]
    let ExplicitTest() = ()
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0003"));
    }

    [TestMethod]
    public async Task ModuleReview_InvalidModuleAndStaticClassMethods_RetainSignatureDiagnostics()
    {
        const string source = """
namespace Consumer
open System.Threading.Tasks
open Microsoft.VisualStudio.TestTools.UnitTesting
module ModuleTests =
    [<TestMethod>]
    let private PrivateModuleTest() = ()
    [<TestMethod>]
    let IntegerModuleTest() = 42
    [<TestMethod>]
    let GenericTaskModuleTest() = task { return () }
    [<TestMethod>]
    let UninferableModuleTest<'T>() = ()
[<TestClass>]
type ClassTests() =
    [<TestMethod>]
    static member StaticClassTest() = ()
    [<TestMethod>]
    member _.InstanceClassTest() = ()
""";
        string[] names = ["PrivateModuleTest", "IntegerModuleTest", "GenericTaskModuleTest", "UninferableModuleTest", "StaticClassTest"];
        JsonElement[] diagnostics = await AnalyzeAsync(source, FindingsExitCode, "MSTEST0003");
        Assert.HasCount(names.Length, diagnostics);
        foreach (string name in names)
        {
            JsonElement diagnostic = Assert.ContainsSingle(diagnostics.Where(diagnostic =>
                diagnostic.GetProperty("message").GetProperty("text").GetString() == $"Test method '{name}' signature is invalid"));
            Assert.AreEqual("MSTEST0003", diagnostic.GetProperty("ruleId").GetString());
            AssertLocation(source, name, diagnostic);
        }
    }

    [TestMethod]
    public async Task ModuleReview_ImplicitExplicitAndNestedContainers_AreValid()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
module ImplicitModule =
    [<TestMethod>]
    let ImplicitTest() = ()
    module Nested =
        [<TestMethod>]
        let NestedTest() = ()
[<TestClass>]
module ExplicitModule =
    [<TestMethod>]
    let ExplicitTest() = ()
[<TestClass>]
type OrdinaryTests() =
    [<TestMethod>]
    member _.InstanceTest() = ()
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0002", new Dictionary<string, string>
        {
            ["MSTEST0004"] = "warning",
            ["MSTEST0030"] = "warning",
            ["MSTEST0085"] = "warning",
        }));
    }

    [TestMethod]
    public async Task ModuleReview_OrdinaryClassContainers_RetainValidation()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
[<TestClass; AbstractClass; Sealed>]
type StaticTests =
    [<TestMethod>]
    static member StaticTest() = ()
type MissingAttributeTests() =
    [<TestMethod>]
    member _.Run() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, FindingsExitCode, "MSTEST0002", new Dictionary<string, string>
        {
            ["MSTEST0030"] = "warning",
        });
        Assert.HasCount(2, diagnostics);
        AssertLocation(source, "StaticTests", Assert.ContainsSingle(diagnostics.Where(diagnostic => diagnostic.GetProperty("ruleId").GetString() == "MSTEST0002")));
        AssertLocation(source, "MissingAttributeTests", Assert.ContainsSingle(diagnostics.Where(diagnostic => diagnostic.GetProperty("ruleId").GetString() == "MSTEST0030")));
    }

    [TestMethod]
    public async Task ModuleReview_LocalAndAssemblyModuleFixturesWithoutTestClass_AreValid()
    {
        const string source = """
namespace Consumer
open System.Threading.Tasks
open Microsoft.VisualStudio.TestTools.UnitTesting
module LocalFixtures =
    [<ClassInitialize>]
    let InitializeClass(context: TestContext) : Task = Task.CompletedTask
    [<TestInitialize>]
    let InitializeTest() = ()
    [<TestCleanup>]
    let CleanupTest() = ValueTask()
    [<ClassCleanup>]
    let CleanupClass(context: TestContext) = ()
    [<TestMethod>]
    let Run() = ()
    module Nested =
        [<ClassInitialize>]
        let InitializeNestedClass(context: TestContext) = ()
        [<TestInitialize>]
        let InitializeNestedTest() = ()
        [<TestCleanup>]
        let CleanupNestedTest() = ()
        [<ClassCleanup>]
        let CleanupNestedClass() = ()
        [<TestMethod>]
        let NestedTest() = ()

module AssemblyOnlyFixtures =
    [<AssemblyInitialize>]
    let InitializeAssembly(context: TestContext) = ()
    [<AssemblyCleanup>]
    let CleanupAssembly() = ()
    [<GlobalTestInitialize>]
    let InitializeEveryTest(context: TestContext) : Task = Task.CompletedTask
    [<GlobalTestCleanup>]
    let CleanupEveryTest(context: TestContext) = ValueTask()
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0008", ModuleReviewFixtureSettings()));
    }

    [TestMethod]
    public async Task ModuleReview_InvalidModuleFixtureSignatures_RetainDiagnostics()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
module InvalidFixtures =
    [<TestInitialize>]
    let InitializeWithParameter(context: TestContext) = ()
    [<TestCleanup>]
    let CleanupReturningInteger() = 42
    [<ClassInitialize>]
    let ClassInitializeWithoutContext() = ()
    [<ClassCleanup>]
    let ClassCleanupWithWrongContext(value: int) = ()
    [<TestMethod>]
    let Run() = ()
module InvalidAssemblyFixtures =
    [<AssemblyInitialize>]
    let AssemblyInitializeWithoutContext() = ()
    [<AssemblyCleanup>]
    let AssemblyCleanupWithWrongContext(value: int) = ()
    [<GlobalTestInitialize>]
    let GlobalInitializeWithoutContext() = ()
    [<GlobalTestCleanup>]
    let GlobalCleanupWithoutContext() = ()
""";
        (string Rule, string Name)[] expected =
        [
            ("MSTEST0008", "InitializeWithParameter"),
            ("MSTEST0009", "CleanupReturningInteger"),
            ("MSTEST0010", "ClassInitializeWithoutContext"),
            ("MSTEST0011", "ClassCleanupWithWrongContext"),
            ("MSTEST0012", "AssemblyInitializeWithoutContext"),
            ("MSTEST0013", "AssemblyCleanupWithWrongContext"),
            ("MSTEST0050", "GlobalInitializeWithoutContext"),
            ("MSTEST0050", "GlobalCleanupWithoutContext"),
        ];
        JsonElement[] diagnostics = await AnalyzeAsync(source, FindingsExitCode, "MSTEST0008", ModuleReviewFixtureSettings());
        Assert.HasCount(expected.Length, diagnostics);
        foreach ((string rule, string name) in expected)
        {
            JsonElement diagnostic = Assert.ContainsSingle(diagnostics.Where(diagnostic =>
                diagnostic.GetProperty("ruleId").GetString() == rule
                && diagnostic.GetProperty("message").GetProperty("text").GetString()!.Contains($"'{name}'", StringComparison.Ordinal)));
            AssertLocation(source, name, diagnostic);
        }
    }

    [TestMethod]
    public async Task ModuleReview_StaticClassInstanceFixtures_StillReportDiagnostics()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
[<TestClass>]
type ClassTests() =
    [<TestInitialize>]
    static member InvalidClassInitialize() = ()
    [<TestCleanup>]
    static member InvalidClassCleanup() = ()
    [<TestMethod>]
    member _.Run() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, FindingsExitCode, "MSTEST0008", new Dictionary<string, string>
        {
            ["MSTEST0009"] = "warning",
        });
        Assert.HasCount(2, diagnostics);
        AssertLocation(source, "InvalidClassInitialize", Assert.ContainsSingle(diagnostics.Where(diagnostic => diagnostic.GetProperty("ruleId").GetString() == "MSTEST0008")));
        AssertLocation(source, "InvalidClassCleanup", Assert.ContainsSingle(diagnostics.Where(diagnostic => diagnostic.GetProperty("ruleId").GetString() == "MSTEST0009")));
    }

    [TestMethod]
    public async Task ModuleReview_NestedGlobalFixtures_AreNotApplicable()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
module Outer =
    module Nested =
        [<GlobalTestInitialize>]
        let NestedGlobalInitialize(context: TestContext) = ()
        [<GlobalTestCleanup>]
        let NestedGlobalCleanup(context: TestContext) = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, FindingsExitCode, "MSTEST0050");
        Assert.HasCount(2, diagnostics);
        foreach (string name in new[] { "NestedGlobalInitialize", "NestedGlobalCleanup" })
        {
            JsonElement diagnostic = Assert.ContainsSingle(diagnostics.Where(diagnostic =>
                diagnostic.GetProperty("message").GetProperty("text").GetString()!.Contains($"'{name}'", StringComparison.Ordinal)));
            Assert.AreEqual("MSTEST0050", diagnostic.GetProperty("ruleId").GetString());
            AssertLocation(source, name, diagnostic);
        }
    }

    [TestMethod]
    public async Task ModuleReview_ModuleAndClassDependencies_AreValid()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
[<TestClass>]
type ClassPrerequisites() =
    [<TestMethod>]
    member _.Ready() = ()
[<DependsOn(typeof<ClassPrerequisites>, "Ready")>]
module ModuleTests =
    [<TestMethod; CompiledName("SetupClr")>]
    let Setup() = ()
    [<TestMethod; DependsOn("SetupClr")>]
    let Run() = ()
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0078"));
    }

    [TestMethod]
    public async Task ModuleReview_ModuleDependencies_ReportInvalidTargetsAndSelfReference()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type NotATestClass() = class end
module ModuleTests =
    let Helper() = ()
    [<TestMethod; DependsOn("Missing")>]
    let MissingTarget() = ()
    [<TestMethod; DependsOn("Helper")>]
    let NonTestTarget() = ()
    [<TestMethod; DependsOn("SelfReference")>]
    let SelfReference() = ()
    [<TestMethod; DependsOn(typeof<NotATestClass>, "Run")>]
    let OrdinaryClassTarget() = ()
[<DependsOn(typeof<NotATestClass>)>]
module NoTests =
    let HelperWithoutTest() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, FindingsExitCode, "MSTEST0078");
        Assert.HasCount(5, diagnostics);
        AssertModuleReviewDependencyDiagnostic(source, diagnostics, "DependsOn(\"Missing\")",
            "'[DependsOn]' references method 'Missing', which does not exist on type 'ModuleTests'");
        AssertModuleReviewDependencyDiagnostic(source, diagnostics, "DependsOn(\"Helper\")",
            "'[DependsOn]' references 'ModuleTests.Helper', which is not a test method, so the dependency is ignored at run time");
        AssertModuleReviewDependencyDiagnostic(source, diagnostics, "DependsOn(\"SelfReference\")",
            "'[DependsOn]' makes 'SelfReference' depend on itself, which is a dependency cycle and fails the test at run time");
        AssertModuleReviewDependencyDiagnostic(source, diagnostics, "DependsOn(typeof<NotATestClass>",
            "'[DependsOn]' references type 'NotATestClass', which is not a test class, so the dependency is ignored at run time");
        AssertModuleReviewDependencyDiagnostic(source, diagnostics, "DependsOn(typeof<NotATestClass>)",
            "'[DependsOn]' has no effect because discovery runs no test under 'NoTests'");
    }

    [TestMethod]
    public async Task ModuleReview_ModuleDependencyCycles_ExcludeOrdinaryClassStaticMethods()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
module ModuleTests =
    [<TestMethod; DependsOn("Second")>]
    let First() = ()
    [<TestMethod; DependsOn("First")>]
    let Second() = ()
[<TestClass>]
type ClassTests() =
    [<TestMethod; DependsOn("StaticSecond")>]
    static member StaticFirst() = ()
    [<TestMethod; DependsOn("StaticFirst")>]
    static member StaticSecond() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, FindingsExitCode, "MSTEST0078");
        Assert.HasCount(2, diagnostics);
        AssertModuleReviewDependencyDiagnostic(source, diagnostics, "DependsOn(\"Second\")",
            "'[DependsOn]' declares the dependency cycle 'Consumer.ModuleTests.First > Consumer.ModuleTests.Second > Consumer.ModuleTests.First', which fails every test in the cycle at run time");
        AssertModuleReviewDependencyDiagnostic(source, diagnostics, "DependsOn(\"First\")",
            "'[DependsOn]' declares the dependency cycle 'Consumer.ModuleTests.Second > Consumer.ModuleTests.First > Consumer.ModuleTests.Second', which fails every test in the cycle at run time");
    }

    private static Dictionary<string, string> ModuleReviewFixtureSettings() => new()
    {
        ["MSTEST0009"] = "warning",
        ["MSTEST0010"] = "warning",
        ["MSTEST0011"] = "warning",
        ["MSTEST0012"] = "warning",
        ["MSTEST0013"] = "warning",
        ["MSTEST0050"] = "warning",
    };

    private static void AssertModuleReviewDependencyDiagnostic(string source, JsonElement[] diagnostics, string attribute, string message)
    {
        JsonElement diagnostic = Assert.ContainsSingle(diagnostics.Where(diagnostic => diagnostic.GetProperty("message").GetProperty("text").GetString() == message));
        Assert.AreEqual("MSTEST0078", diagnostic.GetProperty("ruleId").GetString());
        JsonElement location = diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation");
        Assert.EndsWith("Tests.fs", location.GetProperty("artifactLocation").GetProperty("uri").GetString()!);
        int offset = source.IndexOf(attribute, StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, offset);
        Assert.AreEqual(source[..offset].Count(character => character == '\n') + 1, location.GetProperty("region").GetProperty("startLine").GetInt32());
    }
}
