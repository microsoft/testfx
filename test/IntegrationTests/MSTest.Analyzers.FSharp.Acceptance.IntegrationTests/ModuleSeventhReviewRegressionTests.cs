// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    [TestMethod]
    public async Task ModuleSeventh_IgnoreJustification_RecognizesImplicitTestModules()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
[<Ignore>]
module IgnoredModule =
    [<TestMethod>]
    let Run() = ()
[<Ignore("Tracked maintenance")>]
module JustifiedModule =
    [<TestMethod>]
    let JustifiedTest() = ()
[<Ignore>]
module HelperModule =
    let Helper() = ()
[<TestClass; Ignore>]
type IgnoredClass() =
    [<TestMethod>]
    member _.ClassTest() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, FindingsExitCode, "MSTEST0066");
        Assert.HasCount(2, diagnostics);
        foreach (string name in new[] { "IgnoredModule", "IgnoredClass" })
        {
            JsonElement diagnostic = Assert.ContainsSingle(diagnostics.Where(diagnostic =>
                diagnostic.GetProperty("message").GetProperty("text").GetString() == $"'[Ignore]' should specify a message explaining why '{name}' is ignored"));
            Assert.AreEqual("MSTEST0066", diagnostic.GetProperty("ruleId").GetString());
            AssertLocation(source, name, diagnostic);
        }
    }

    [TestMethod]
    public async Task ModuleSeventh_ModuleFixtures_DoNotRecommendInstanceLifecycleAlternatives()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
module ImplicitModule =
    [<TestInitialize>]
    let InitializeModule() = ()
    [<TestCleanup>]
    let CleanupModule() = ()
    [<TestMethod>]
    let Run() = ()
[<TestClass>]
module ExplicitModule =
    [<TestInitialize>]
    let InitializeExplicitModule() = ()
    [<TestCleanup>]
    let CleanupExplicitModule() = ()
    [<TestMethod>]
    let ExplicitTest() = ()
[<TestClass>]
type OrdinaryTests() =
    [<TestInitialize>]
    member _.InitializeClassInstance() = ()
    [<TestCleanup>]
    member _.CleanupClassInstance() = ()
    [<TestMethod>]
    member _.ClassTest() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, FindingsExitCode, "MSTEST0020", new Dictionary<string, string>
        {
            ["MSTEST0021"] = "warning",
        });
        Assert.HasCount(2, diagnostics);
        JsonElement initialize = Assert.ContainsSingle(diagnostics.Where(diagnostic => diagnostic.GetProperty("ruleId").GetString() == "MSTEST0020"));
        Assert.AreEqual("Prefer constructors over TestInitialize methods", initialize.GetProperty("message").GetProperty("text").GetString());
        AssertLocation(source, "InitializeClassInstance", initialize);
        JsonElement cleanup = Assert.ContainsSingle(diagnostics.Where(diagnostic => diagnostic.GetProperty("ruleId").GetString() == "MSTEST0021"));
        Assert.AreEqual("Prefer 'Dispose' over TestCleanup methods", cleanup.GetProperty("message").GetProperty("text").GetString());
        AssertLocation(source, "CleanupClassInstance", cleanup);
    }

    [TestMethod]
    public async Task ModuleSeventh_RetryAndConditions_UseDiscoverableContainerApplicability()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
[<Retry(2); OSCondition(OperatingSystems.Windows)>]
module ImplicitModule =
    [<TestMethod>]
    let Run() = ()
[<TestClass; Retry(2); OSCondition(OperatingSystems.Windows)>]
module ExplicitModule =
    [<TestMethod>]
    let ExplicitTest() = ()
[<TestClass; Retry(2); OSCondition(OperatingSystems.Windows)>]
type OrdinaryTests() =
    [<TestMethod>]
    member _.ClassTest() = ()
[<Retry(2); OSCondition(OperatingSystems.Windows)>]
module HelperModule =
    let ModuleHelper() = ()
[<Retry(2); OSCondition(OperatingSystems.Windows)>]
type HelperClass() = class end
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, FindingsExitCode, "MSTEST0041", new Dictionary<string, string>
        {
            ["MSTEST0043"] = "warning",
        });
        Assert.HasCount(4, diagnostics);
        foreach (string name in new[] { "HelperModule", "HelperClass" })
        {
            JsonElement condition = AssertModuleSeventhDiagnosticAt(source, diagnostics, "MSTEST0041", name);
            Assert.AreEqual(
                "The attribute 'OSConditionAttribute' which derives from 'ConditionBaseAttribute' should be used only on classes marked with `TestClassAttribute`",
                condition.GetProperty("message").GetProperty("text").GetString());
            JsonElement retry = AssertModuleSeventhDiagnosticAt(source, diagnostics, "MSTEST0043", name);
            Assert.AreEqual(
                "An attribute that derives from 'RetryBaseAttribute' can be specified only on a test method or a test class",
                retry.GetProperty("message").GetProperty("text").GetString());
        }
    }

    [TestMethod]
    [DataRow("'T", "int", false, false, DisplayName = "ModuleSeventh_LegacyConstructedBase_ScalarHiding")]
    [DataRow("'T[]", "int[]", false, false, DisplayName = "ModuleSeventh_LegacyConstructedBase_ArrayHiding")]
    [DataRow("System.Collections.Generic.List<'T>", "System.Collections.Generic.List<int>", false, false, DisplayName = "ModuleSeventh_LegacyConstructedBase_NestedHiding")]
    [DataRow("'T", "int", true, false, DisplayName = "ModuleSeventh_LegacyConstructedBase_GenericMethodHiding")]
    [DataRow("'T", "string", false, true, DisplayName = "ModuleSeventh_LegacyConstructedBase_DistinctOverloadStillReports")]
    public async Task ModuleSeventh_LegacyConstructedBase_UsesEffectiveRuntimeSignature(
        string baseParameterType, string currentParameterType, bool genericMethod, bool shouldReport)
    {
        string genericParameters = genericMethod ? "<'U>" : string.Empty;
        string otherParameter = genericMethod ? ", other: 'U" : string.Empty;
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
[<TestClass>]
type Tests() =
    inherit Legacy.Fixture<int>()
    [<TestMethod>]
    member _.Run{{genericParameters}}(value: {{currentParameterType}}{{otherParameter}}) = ()
#file Legacy/Legacy.fsproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
  <ItemGroup>
    <Compile Include="Fixture.fs" />
    <PackageReference Include="MSTest.TestFramework" Version="3.11.1" PrivateAssets="all" />
  </ItemGroup>
</Project>
#file Legacy/Fixture.fs
namespace Legacy
open Microsoft.VisualStudio.TestTools.UnitTesting
type Fixture<'T>() =
    [<TestMethod>]
    member _.Run{{genericParameters}}(value: {{baseParameterType}}{{otherParameter}}) = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, shouldReport ? FindingsExitCode : 0, "MSTEST0082");
        if (!shouldReport)
        {
            Assert.IsEmpty(diagnostics);
            return;
        }

        JsonElement diagnostic = Assert.ContainsSingle(diagnostics);
        Assert.AreEqual("MSTEST0082", diagnostic.GetProperty("ruleId").GetString());
        string message = diagnostic.GetProperty("message").GetProperty("text").GetString()!;
        Assert.Contains("inherited member", message);
        Assert.Contains(".Run'", message);
        Assert.Contains("'[TestMethod]'", message);
        Assert.Contains("'Microsoft.VisualStudio.TestPlatform.TestFramework'", message);
        AssertLocation(source, "Tests", diagnostic);
    }

    private static JsonElement AssertModuleSeventhDiagnosticAt(string source, JsonElement[] diagnostics, string rule, string name)
    {
        Match identifier = Regex.Match(source, $@"\b{Regex.Escape(name)}\b");
        Assert.IsTrue(identifier.Success);
        int line = source[..identifier.Index].Count(character => character == '\n') + 1;
        JsonElement diagnostic = Assert.ContainsSingle(diagnostics.Where(diagnostic =>
            diagnostic.GetProperty("ruleId").GetString() == rule
            && diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32() == line));
        AssertLocation(source, name, diagnostic);
        return diagnostic;
    }
}
