// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    [TestMethod]
    [DataRow("IsTrue", "<")]
    [DataRow("IsFalse", "<")]
    [DataRow("IsTrue", "<=")]
    [DataRow("IsFalse", "<=")]
    [DataRow("IsTrue", ">")]
    [DataRow("IsFalse", ">")]
    [DataRow("IsTrue", ">=")]
    [DataRow("IsFalse", ">=")]
    public async Task ExpressionSeventhReview_StringRelation_DoesNotMigrateOrdinalToCultureComparison(string assertion, string comparison)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Compare(left: string, right: string) =
        Assert.{{assertion}}((left {{comparison}} right))
    member this.Check() =
        this.Compare("a", "B")
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0037"));
    }

    [TestMethod]
    [DataRow("MSTEST0061", true)]
    [DataRow("MSTEST0061", false)]
    [DataRow("MSTEST0079", true)]
    [DataRow("MSTEST0079", false)]
    [DataRow("MSTEST0080", true)]
    [DataRow("MSTEST0080", false)]
    [DataRow("MSTEST0083", true)]
    [DataRow("MSTEST0083", false)]
    public async Task ExpressionSeventhReview_ConditionMigration_RequiresUnconditionalInconclusive(string rule, bool conditionalSkip)
    {
        string condition = rule switch
        {
            "MSTEST0061" => "not (OperatingSystem.IsWindows())",
            "MSTEST0079" => "RuntimeInformation.ProcessArchitecture <> Architecture.X64",
            "MSTEST0080" => """Environment.GetEnvironmentVariable("CI") = null""",
            _ => """not (File.Exists("tool.exe"))""",
        };
        string skip = conditionalSkip
            ? """if shouldSkip then Assert.Inconclusive("requires condition")"""
            : """Assert.Inconclusive("requires condition")""";
        string continuation = rule == "MSTEST0083" ? """Process.Start("tool.exe") |> ignore""" : "()";
        string source = $$"""
namespace Consumer
open System
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open Microsoft.VisualStudio.TestTools.UnitTesting
[<TestClass>]
type Tests() =
    [<TestMethod; DataRow(false)>]
    member _.Check(shouldSkip: bool) =
        if {{condition}} then
            {{skip}}
        {{continuation}}
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, conditionalSkip ? 0 : FindingsExitCode, rule);
        Assert.HasCount(conditionalSkip ? 0 : 1, diagnostics);
        if (!conditionalSkip)
        {
            JsonElement diagnostic = diagnostics[0];
            Assert.AreEqual(rule, diagnostic.GetProperty("ruleId").GetString());
            string message = rule switch
            {
                "MSTEST0061" => "Use '[OSCondition]' attribute instead of 'RuntimeInformation.IsOSPlatform' calls with early return or 'Assert.Inconclusive'",
                "MSTEST0079" => "Use '[ArchitectureCondition]' attribute instead of 'RuntimeInformation.ProcessArchitecture' checks with early return or 'Assert.Inconclusive'",
                "MSTEST0080" => "Use '[CICondition]' attribute instead of 'Environment.GetEnvironmentVariable' checks with early return or 'Assert.Inconclusive'",
                _ => "Use '[ExecutableCondition]' attribute instead of checking for executable 'tool.exe' before starting it",
            };
            Assert.AreEqual(message, diagnostic.GetProperty("message").GetProperty("text").GetString());
            Assert.AreEqual(11, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
        }
    }
}
