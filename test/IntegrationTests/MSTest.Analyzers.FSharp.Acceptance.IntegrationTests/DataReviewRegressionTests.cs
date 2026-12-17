// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    [TestMethod]
    [DataRow("SupportedOSPlatform", "OperatingSystems.Windows", DisplayName = "AssemblyGuard_DefaultIncludeMatches")]
    [DataRow("SupportedOSPlatform", "ConditionMode.Include, OperatingSystems.Windows", DisplayName = "AssemblyGuard_ExplicitIncludeMatches")]
    [DataRow("UnsupportedOSPlatform", "ConditionMode.Exclude, OperatingSystems.Windows", DisplayName = "AssemblyGuard_ExcludeMatches")]
    public async Task WhenAssemblyOSConditionMatchesPlatformMetadata_NoDiagnostic(string metadata, string guard)
    {
        string source = $$"""
namespace Consumer
open System.Runtime.Versioning
open Microsoft.VisualStudio.TestTools.UnitTesting

[<assembly: OSCondition({{guard}})>]
do ()

[<TestClass; {{metadata}}("windows")>]
type Tests() =
    [<TestMethod; {{metadata}}("windows")>]
    member _.Run() = ()
""";
        Assert.IsEmpty(await AnalyzeAsync(source, expectedExitCode: 0, rule: "MSTEST0084"));
    }

    [TestMethod]
    public async Task WhenAssemblyHasUnmodeledCondition_RequiresIndependentOSGuard()
    {
        const string source = """
namespace Consumer
open System
open System.Runtime.Versioning
open Microsoft.VisualStudio.TestTools.UnitTesting

[<Sealed; AttributeUsage(AttributeTargets.Assembly)>]
type AlternativeConditionAttribute() =
    inherit ConditionBaseAttribute(ConditionMode.Include)
    override _.IsConditionMet = true
    override _.GroupName = "OSCondition"

[<assembly: OSCondition(OperatingSystems.Windows)>]
[<assembly: AlternativeCondition>]
do ()

[<TestClass; SupportedOSPlatform("windows")>]
type Tests() =
    [<TestMethod; SupportedOSPlatform("windows")>]
    member _.Run() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, expectedExitCode: FindingsExitCode, rule: "MSTEST0084");
        Assert.HasCount(2, diagnostics);
        string[] names = ["Tests", "Run"];
        foreach (string name in names)
        {
            JsonElement diagnostic = Assert.ContainsSingle(diagnostics.Where(diagnostic =>
                diagnostic.GetProperty("message").GetProperty("text").GetString()
                    == $"Platform compatibility attributes on test '{name}' are not represented by a compatible '[OSCondition]' attribute"));
            Assert.AreEqual("MSTEST0084", diagnostic.GetProperty("ruleId").GetString());
            AssertLocation(source, name, diagnostic);
        }
    }

    [TestMethod]
    public async Task MutuallyExclusiveDataRowDisplayNameAssignments_NoDiagnostic()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting

module Rows =
    let create full =
        let row = DataRowAttribute(1)
        if full then
            row.DisplayName <- "full"
        else
            row.ArgumentsDisplayName <- "args"
        row
""";
        Assert.IsEmpty(await AnalyzeAsync(source, expectedExitCode: 0, rule: "MSTEST0089"));
    }

    [TestMethod]
    public async Task DataRowDisplayNameAssignmentsAfterCreation_NoDiagnostic()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting

module Rows =
    let create () =
        let row = DataRowAttribute(1, DisplayName = "full")
        row.ArgumentsDisplayName <- "args"
        row
""";
        Assert.IsEmpty(await AnalyzeAsync(source, expectedExitCode: 0, rule: "MSTEST0089"));
    }

    [TestMethod]
    public async Task ConflictingDataRowDisplayNamesInSameInitializer_ReportMSTEST0089()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting

module Rows =
    let create () =
        let row = DataRowAttribute(1, DisplayName = "full", ArgumentsDisplayName = "args")
        row
""";
        JsonElement diagnostic = Assert.ContainsSingle(await AnalyzeAsync(source, expectedExitCode: FindingsExitCode, rule: "MSTEST0089"));
        Assert.AreEqual("MSTEST0089", diagnostic.GetProperty("ruleId").GetString());
    }
}
