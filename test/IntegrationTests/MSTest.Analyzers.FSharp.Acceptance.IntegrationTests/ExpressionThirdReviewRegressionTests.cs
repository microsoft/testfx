// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    public static IEnumerable<TestDataRow<(string Rule, string Resource, string Mutation, string Api, string Mode, bool ShouldReport)>> ExpressionThirdReviewLockCases
    {
        get
        {
            (string Rule, string Resource, string Mutation, string Api)[] mutations =
            [
                ("MSTEST0074", "EnvironmentVariables", """Environment.SetEnvironmentVariable("EXPRESSION_THIRD_REVIEW", "value")""", "Environment.SetEnvironmentVariable"),
                ("MSTEST0074", "Console", "Console.SetOut(System.IO.TextWriter.Null)", "Console.SetOut"),
                ("MSTEST0075", "CurrentDirectory", """Environment.CurrentDirectory <- "other" """, "Environment.CurrentDirectory"),
                ("MSTEST0075", "CurrentDirectory", """System.IO.Directory.SetCurrentDirectory("other")""", "Directory.SetCurrentDirectory"),
            ];
            foreach ((string rule, string resource, string mutation, string api) in mutations)
            {
                foreach (string mode in new[] { string.Empty, ", Mode = ResourceAccessMode.Read", ", Mode = ResourceAccessMode.ReadWrite" })
                {
                    string modeName = mode.Length == 0 ? "Default" : mode.EndsWith(".Read", StringComparison.Ordinal) ? "Read" : "ReadWrite";
                    yield return new((rule, resource, mutation, api, mode, modeName == "Read")) { DisplayName = $"ExpressionThirdReview_{api}_{modeName}" };
                }
            }
        }
    }

    [TestMethod]
    [DynamicData(nameof(ExpressionThirdReviewLockCases))]
    public async Task ExpressionThirdReview_KeyedMutationLock_RequiresExclusiveMode(string rule, string resource, string mutation, string api, string mode, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open System
open Microsoft.VisualStudio.TestTools.UnitTesting
[<assembly: Parallelize(Scope = ExecutionScope.MethodLevel)>]
do ()
[<TestClass>]
type Tests() =
    [<TestMethod; ResourceLock(WellKnownResources.{{resource}}{{mode}})>]
    member _.Check() = {{mutation}}
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, shouldReport ? FindingsExitCode : 0, rule);
        Assert.HasCount(shouldReport ? 1 : 0, diagnostics);
        if (shouldReport)
        {
            JsonElement diagnostic = diagnostics[0];
            Assert.AreEqual(rule, diagnostic.GetProperty("ruleId").GetString());
            Assert.AreEqual(
                rule == "MSTEST0074"
                    ? $"'{api}' mutates process-global state and is unsafe when tests run in parallel; declare '[ResourceLock(WellKnownResources.{resource})]' on the test (or '[DoNotParallelize]')"
                    : $"'{api}' changes the process-global current directory, which has no per-thread equivalent and is observed by every concurrently running test; avoid mutating it in a parallelized test suite (declare '[ResourceLock(WellKnownResources.CurrentDirectory)]' to at least coordinate, or '[DoNotParallelize]')",
                diagnostic.GetProperty("message").GetProperty("text").GetString());
            Assert.AreEqual(9, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
        }
    }

    [TestMethod]
    [DataRow("Read", true)]
    [DataRow("ReadWrite", false)]
    public async Task ExpressionThirdReview_ClassMutationLock_RequiresExclusiveMode(string mode, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open System
open Microsoft.VisualStudio.TestTools.UnitTesting
[<assembly: Parallelize(Scope = ExecutionScope.MethodLevel)>]
do ()
[<TestClass; ResourceLock(WellKnownResources.EnvironmentVariables, Mode = ResourceAccessMode.{{mode}})>]
type Tests() =
    [<TestMethod>]
    member _.Check() = Environment.SetEnvironmentVariable("EXPRESSION_THIRD_REVIEW", "value")
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, shouldReport ? FindingsExitCode : 0, "MSTEST0074");
        Assert.HasCount(shouldReport ? 1 : 0, diagnostics);
        if (shouldReport)
        {
            Assert.AreEqual("MSTEST0074", diagnostics[0].GetProperty("ruleId").GetString());
            Assert.AreEqual(9, diagnostics[0].GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
        }
    }

    [TestMethod]
    [DataRow("ResourceLock(WellKnownResources.EnvironmentVariables, Mode = enum<ResourceAccessMode> 42)")]
    [DataRow("ResourceLock(WellKnownResources.EnvironmentVariables, Mode = ResourceAccessMode.Read); ResourceLock(WellKnownResources.EnvironmentVariables)")]
    public async Task ExpressionThirdReview_NormalizedOrUpgradedLock_RetainsSuppression(string resourceLock)
    {
        string source = $$"""
namespace Consumer
open System
open Microsoft.VisualStudio.TestTools.UnitTesting
[<assembly: Parallelize(Scope = ExecutionScope.MethodLevel)>]
do ()
[<TestClass>]
type Tests() =
    [<TestMethod; {{resourceLock}}>]
    member _.Check() = Environment.SetEnvironmentVariable("EXPRESSION_THIRD_REVIEW", "value")
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0074"));
    }

    [TestMethod]
    [DataRow("DefaultThreadCurrentCulture")]
    [DataRow("DefaultThreadCurrentUICulture")]
    public async Task ExpressionThirdReview_CultureReadLock_RetainsAnyLockSuppression(string property)
    {
        string source = $$"""
namespace Consumer
open System.Globalization
open Microsoft.VisualStudio.TestTools.UnitTesting
[<assembly: Parallelize(Scope = ExecutionScope.MethodLevel)>]
do ()
[<TestClass>]
type Tests() =
    [<TestMethod; ResourceLock("culture", Mode = ResourceAccessMode.Read)>]
    member _.Check() = CultureInfo.{{property}} <- CultureInfo.InvariantCulture
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0076"));
    }

    [TestMethod]
    [DataRow("IsTrue")]
    [DataRow("IsFalse")]
    public async Task ExpressionThirdReview_KeyedContains_DoesNotMigrateToItemContains(string assertion)
    {
        string source = $$"""
namespace Consumer
open System.Collections.ObjectModel
open Microsoft.VisualStudio.TestTools.UnitTesting
type MyKeyedCollection() =
    inherit KeyedCollection<int, int>()
    override _.GetKeyForItem(item: int) = 667
type Tests() =
    member _.Check() =
        let values = MyKeyedCollection()
        values.Add(5)
        Assert.{{assertion}}(values.Contains(5))
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0037"));
    }

    [TestMethod]
    [DataRow("IsTrue", "Contains")]
    [DataRow("IsFalse", "DoesNotContain")]
    public async Task ExpressionThirdReview_ItemContains_RetainsMigration(string assertion, string replacement)
    {
        string source = $$"""
namespace Consumer
open System.Collections.Generic
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Check(values: List<int>) =
        Assert.{{assertion}}(values.Contains(5))
""";
        JsonElement diagnostic = Assert.ContainsSingle(await AnalyzeAsync(source, FindingsExitCode, "MSTEST0037"));
        Assert.AreEqual("MSTEST0037", diagnostic.GetProperty("ruleId").GetString());
        Assert.AreEqual($"Use 'Assert.{replacement}' instead of 'Assert.{assertion}'", diagnostic.GetProperty("message").GetProperty("text").GetString());
        Assert.AreEqual(6, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
    }

    [TestMethod]
    [DataRow("Assert.AreEqual(true, flag, AlwaysEqual<bool>())")]
    [DataRow("Assert.AreEqual(false, flag, AlwaysEqual<bool>())")]
    [DataRow("Assert.AreEqual(0, values.Count, AlwaysEqual<int>())")]
    [DataRow("Assert.AreNotEqual(0, values.Count, AlwaysEqual<int>())")]
    [DataRow("Assert.AreEqual(2, values.Count, AlwaysEqual<int>())")]
    [DataRow("Assert.AreEqual(1, Enumerable.Count(values, fun value -> value > 0), AlwaysEqual<int>())")]
    [DataRow("Assert.AreEqual<obj>(null, value, AlwaysEqual<obj>())")]
    [DataRow("Assert.AreNotEqual<obj>(null, value, AlwaysEqual<obj>())")]
    public async Task ExpressionThirdReview_CustomComparer_DoesNotMigrateEquality(string assertion)
    {
        string source = $$"""
namespace Consumer
open System.Collections.Generic
open System.Linq
open Microsoft.VisualStudio.TestTools.UnitTesting
type AlwaysEqual<'T>() =
    interface IEqualityComparer<'T> with
        member _.Equals(left, right) = true
        member _.GetHashCode(value) = 0
type Tests() =
    member _.Check(flag: bool, values: List<int>, value: obj) =
        {{assertion}}
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0037"));
    }

    [TestMethod]
    [DataRow("Assert.AreEqual(true, flag, EqualityComparer<bool>.Default)", "IsTrue")]
    [DataRow("Assert.AreEqual(false, flag, (null: IEqualityComparer<bool>))", "IsFalse")]
    [DataRow("Assert.AreEqual(0, values.Count, EqualityComparer<int>.Default)", "IsEmpty")]
    [DataRow("Assert.AreEqual<obj>(null, value, (null: IEqualityComparer<obj>))", "IsNull")]
    public async Task ExpressionThirdReview_DefaultOrNullComparer_RetainsMigration(string assertion, string replacement)
    {
        string source = $$"""
namespace Consumer
open System.Collections.Generic
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Check(flag: bool, values: List<int>, value: obj) =
        {{assertion}}
""";
        JsonElement diagnostic = Assert.ContainsSingle(await AnalyzeAsync(source, FindingsExitCode, "MSTEST0037"));
        Assert.AreEqual("MSTEST0037", diagnostic.GetProperty("ruleId").GetString());
        Assert.AreEqual($"Use 'Assert.{replacement}' instead of 'Assert.AreEqual'", diagnostic.GetProperty("message").GetProperty("text").GetString());
        Assert.AreEqual(6, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
    }
}
