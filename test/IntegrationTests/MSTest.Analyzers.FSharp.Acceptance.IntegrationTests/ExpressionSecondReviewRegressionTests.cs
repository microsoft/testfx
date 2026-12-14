// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    [TestMethod]
    [DataRow("IsTrue", "0 > values.Count", "IsGreaterThan")]
    [DataRow("IsFalse", "0 > values.Count", "IsLessThanOrEqualTo")]
    [DataRow("IsTrue", "0 < values.Count", "IsNotEmpty")]
    [DataRow("IsFalse", "0 < values.Count", "IsEmpty")]
    [DataRow("IsTrue", "values.Count < 0", "IsLessThan")]
    [DataRow("IsFalse", "values.Count < 0", "IsGreaterThanOrEqualTo")]
    [DataRow("IsTrue", "values.Count > 0", "IsNotEmpty")]
    [DataRow("IsFalse", "values.Count > 0", "IsEmpty")]
    public async Task ExpressionSecondReview_CountComparison_PreservesOperandDirection(string assertion, string condition, string replacement)
    {
        string source = $$"""
namespace Consumer
open System.Collections.Generic
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Check(values: List<int>) =
        Assert.{{assertion}}({{condition}})
""";
        JsonElement diagnostic = Assert.ContainsSingle(await AnalyzeAsync(source, FindingsExitCode, "MSTEST0037"));
        Assert.AreEqual("MSTEST0037", diagnostic.GetProperty("ruleId").GetString());
        Assert.AreEqual(
            $"Use 'Assert.{replacement}' instead of 'Assert.{assertion}'",
            diagnostic.GetProperty("message").GetProperty("text").GetString());
        Assert.AreEqual(6, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
    }

    [TestMethod]
    [DataRow("MSTEST0025", "Assert.AreNotEqual<obj>(ConsoleColor.Black, DayOfWeek.Sunday)")]
    [DataRow("MSTEST0025", "Assert.AreNotEqual<obj>(ConsoleColor.Black, 0)")]
    [DataRow("MSTEST0025", "Assert.AreNotEqual<obj>(0, ConsoleColor.Black)")]
    [DataRow("MSTEST0032", "Assert.AreEqual<obj>(ConsoleColor.Black, DayOfWeek.Sunday)")]
    [DataRow("MSTEST0032", "Assert.AreEqual<obj>(ConsoleColor.Black, 0)")]
    [DataRow("MSTEST0032", "Assert.AreEqual<obj>(0, ConsoleColor.Black)")]
    public async Task ExpressionSecondReview_EnumConstants_DoNotEraseRuntimeType(string rule, string assertion)
    {
        string source = $$"""
namespace Consumer
open System
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Check() =
        {{assertion}}
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, rule));
    }

    [TestMethod]
    [DataRow("MSTEST0025", "AreNotEqual", "ConsoleColor.Black")]
    [DataRow("MSTEST0025", "AreEqual", "ConsoleColor.Blue")]
    [DataRow("MSTEST0032", "AreEqual", "ConsoleColor.Black")]
    [DataRow("MSTEST0032", "AreNotEqual", "ConsoleColor.Blue")]
    public async Task ExpressionSecondReview_SameEnumConstants_RetainClassification(string rule, string assertion, string actual)
    {
        string source = $$"""
namespace Consumer
open System
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Check() =
        Assert.{{assertion}}<obj>(ConsoleColor.Black, {{actual}})
""";
        JsonElement diagnostic = Assert.ContainsSingle(await AnalyzeAsync(source, FindingsExitCode, rule));
        Assert.AreEqual(rule, diagnostic.GetProperty("ruleId").GetString());
        Assert.AreEqual(
            rule == "MSTEST0025"
                ? $"Use 'Assert.Fail' instead of an always-failing 'Assert.{assertion}' assert"
                : "Review or remove the assertion as its condition is known to be always true",
            diagnostic.GetProperty("message").GetProperty("text").GetString());
        Assert.AreEqual(6, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
    }

    [TestMethod]
    [DataRow("MSTEST0025", "AreSame", "int")]
    [DataRow("MSTEST0025", "AreNotSame", "int")]
    [DataRow("MSTEST0032", "AreSame", "int")]
    [DataRow("MSTEST0032", "AreNotSame", "int")]
    [DataRow("MSTEST0025", "AreSame", "'T")]
    [DataRow("MSTEST0025", "AreNotSame", "'T")]
    [DataRow("MSTEST0032", "AreSame", "'T")]
    [DataRow("MSTEST0032", "AreNotSame", "'T")]
    public async Task ExpressionSecondReview_BoxedIdentity_IsNotAssumed(string rule, string assertion, string type)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Check(value: {{type}}) =
        Assert.{{assertion}}(value, value)
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, rule));
    }

    [TestMethod]
    [DataRow("MSTEST0025", "AreNotSame")]
    [DataRow("MSTEST0032", "AreSame")]
    public async Task ExpressionSecondReview_ReferenceIdentity_RetainsClassification(string rule, string assertion)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Check(value: obj) =
        Assert.{{assertion}}(value, value)
""";
        JsonElement diagnostic = Assert.ContainsSingle(await AnalyzeAsync(source, FindingsExitCode, rule));
        Assert.AreEqual(rule, diagnostic.GetProperty("ruleId").GetString());
        Assert.AreEqual(
            rule == "MSTEST0025"
                ? $"Use 'Assert.Fail' instead of an always-failing 'Assert.{assertion}' assert"
                : "Review or remove the assertion as its condition is known to be always true",
            diagnostic.GetProperty("message").GetProperty("text").GetString());
        Assert.AreEqual(5, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
    }
}
