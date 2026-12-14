// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    [TestMethod]
    [DataRow("float", "IsTrue", "<")]
    [DataRow("float", "IsFalse", "<")]
    [DataRow("float", "IsTrue", "<=")]
    [DataRow("float", "IsFalse", "<=")]
    [DataRow("float", "IsTrue", ">")]
    [DataRow("float", "IsFalse", ">")]
    [DataRow("float", "IsTrue", ">=")]
    [DataRow("float", "IsFalse", ">=")]
    [DataRow("float32", "IsTrue", "<")]
    [DataRow("float32", "IsFalse", "<")]
    [DataRow("float32", "IsTrue", "<=")]
    [DataRow("float32", "IsFalse", "<=")]
    [DataRow("float32", "IsTrue", ">")]
    [DataRow("float32", "IsFalse", ">")]
    [DataRow("float32", "IsTrue", ">=")]
    [DataRow("float32", "IsFalse", ">=")]
    public async Task ExpressionSixthReview_FloatingPointRelation_DoesNotMigrateNaNSemantics(string operandType, string assertion, string comparison)
    {
        string nan = operandType == "float32" ? "System.Single.NaN" : "System.Double.NaN";
        string zero = operandType == "float32" ? "0.0f" : "0.0";
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Compare(left: {{operandType}}, right: {{operandType}}) =
        Assert.{{assertion}}((left {{comparison}} right))
    member this.Check() =
        this.Compare({{nan}}, {{zero}})
        this.Compare({{zero}}, {{nan}})
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0037"));
    }

    [TestMethod]
    [DataRow("int", "IsTrue", "<", "IsLessThan")]
    [DataRow("decimal", "IsFalse", "<=", "IsGreaterThan")]
    [DataRow("decimal", "IsTrue", ">", "IsGreaterThan")]
    [DataRow("int", "IsFalse", ">=", "IsLessThan")]
    public async Task ExpressionSixthReview_IntegerAndDecimalRelation_RetainsEquivalentMigration(string operandType, string assertion, string comparison, string replacement)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Check(left: {{operandType}}, right: {{operandType}}) =
        Assert.{{assertion}}((left {{comparison}} right))
""";
        JsonElement diagnostic = Assert.ContainsSingle(await AnalyzeAsync(source, FindingsExitCode, "MSTEST0037"));
        Assert.AreEqual("MSTEST0037", diagnostic.GetProperty("ruleId").GetString());
        Assert.AreEqual($"Use 'Assert.{replacement}' instead of 'Assert.{assertion}'", diagnostic.GetProperty("message").GetProperty("text").GetString());
        Assert.AreEqual(5, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
    }
}
