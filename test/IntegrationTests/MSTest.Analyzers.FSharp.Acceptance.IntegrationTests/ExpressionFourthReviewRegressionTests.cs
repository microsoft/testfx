// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    [TestMethod]
    [DataRow("obj", "IsTrue", "=")]
    [DataRow("obj", "IsFalse", "=")]
    [DataRow("obj", "IsTrue", "<>")]
    [DataRow("obj", "IsFalse", "<>")]
    [DataRow("System.Collections.IEnumerable", "IsTrue", "=")]
    [DataRow("System.Collections.IEnumerable", "IsFalse", "=")]
    [DataRow("System.Collections.IEnumerable", "IsTrue", "<>")]
    [DataRow("System.Collections.IEnumerable", "IsFalse", "<>")]
    [DataRow("'T", "IsTrue", "=")]
    [DataRow("'T", "IsFalse", "=")]
    [DataRow("'T", "IsTrue", "<>")]
    [DataRow("'T", "IsFalse", "<>")]
    public async Task ExpressionFourthReview_ErasedArrayEquality_DoesNotMigrate(string operandType, string assertion, string comparison)
    {
        string array = operandType switch
        {
            "obj" => "box [| 1 |]",
            "'T" => "[| 1 |]",
            _ => "[| 1 |] :> System.Collections.IEnumerable",
        };
        string genericParameters = operandType == "'T" ? "<'T when 'T : equality>" : string.Empty;
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Compare{{genericParameters}}(left: {{operandType}}, right: {{operandType}}) =
        Assert.{{assertion}}((left {{comparison}} right))
    member this.Check() =
        this.Compare(({{array}}), ({{array}}))
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0037"));
    }

    [TestMethod]
    [DataRow("int", "IsTrue", "=", "AreEqual")]
    [DataRow("string", "IsFalse", "=", "AreNotEqual")]
    [DataRow("decimal", "IsTrue", "<>", "AreNotEqual")]
    [DataRow("System.DayOfWeek", "IsFalse", "<>", "AreEqual")]
    public async Task ExpressionFourthReview_ScalarEquality_RetainsEquivalentMigration(string operandType, string assertion, string comparison, string replacement)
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
