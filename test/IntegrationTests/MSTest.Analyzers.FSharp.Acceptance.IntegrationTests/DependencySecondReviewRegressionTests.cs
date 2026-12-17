// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    [TestMethod]
    [DataRow("'T", "int", false, DisplayName = "DependencyConstructedBase_ScalarHiding")]
    [DataRow("'T[]", "int[]", false, DisplayName = "DependencyConstructedBase_ArrayHiding")]
    [DataRow("System.Collections.Generic.List<'T>", "System.Collections.Generic.List<int>", false, DisplayName = "DependencyConstructedBase_NestedHiding")]
    [DataRow("'T", "string", true, DisplayName = "DependencyConstructedBase_DistinctOverloadCycle")]
    public async Task DependencyConstructedBase_HidingUsesSubstitutedSignature(string baseParameterType, string derivedParameterType, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type BaseTests<'T>() =
    [<TestMethod; DependsOn("Other")>]
    member _.Run(value: {{baseParameterType}}) = ()
[<TestClass>]
type Tests() =
    inherit BaseTests<int>()
    [<TestMethod>]
    member _.Run(value: {{derivedParameterType}}) = ()
    [<TestMethod; DependsOn("Run")>]
    member _.Other() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, shouldReport ? FindingsExitCode : 0, "MSTEST0078");
        if (!shouldReport)
        {
            Assert.IsEmpty(diagnostics);
            return;
        }

        AssertDependencySecondReviewCycle(diagnostics, 4, 11);
    }

    [TestMethod]
    [DataRow("int[]", false, DisplayName = "DependencyConstructedBase_MultipleLevelsHiding")]
    [DataRow("int", true, DisplayName = "DependencyConstructedBase_MultipleLevelsDistinctOverloadCycle")]
    public async Task DependencyConstructedBase_MultipleLevelsComposeSubstitutions(string derivedParameterType, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type BaseTests<'T>() =
    [<TestMethod; DependsOn("Other")>]
    member _.Run(value: 'T) = ()
type MiddleTests<'U>() =
    inherit BaseTests<'U[]>()
[<TestClass>]
type Tests() =
    inherit MiddleTests<int>()
    [<TestMethod>]
    member _.Run(value: {{derivedParameterType}}) = ()
    [<TestMethod; DependsOn("Run")>]
    member _.Other() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, shouldReport ? FindingsExitCode : 0, "MSTEST0078");
        if (!shouldReport)
        {
            Assert.IsEmpty(diagnostics);
            return;
        }

        AssertDependencySecondReviewCycle(diagnostics, 4, 13);
    }

    [TestMethod]
    [DataRow(true, DisplayName = "DependencyConstructedBase_OverrideDropsDependency")]
    [DataRow(false, DisplayName = "DependencyConstructedBase_OverrideDropsTestAttribute")]
    public async Task DependencyConstructedBase_OverrideReplacesConstructedSlot(bool isTest)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type BaseTests<'T>() =
    [<TestMethod; DependsOn("Other")>]
    abstract Run: value: 'T -> unit
    default _.Run(value: 'T) = ()
[<TestClass>]
type Tests() =
    inherit BaseTests<int>()
    {{(isTest ? "[<TestMethod>]" : string.Empty)}}
    override _.Run(value: int) = ()
    [<TestMethod; DependsOn("Run")>]
    member _.Other() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, isTest ? 0 : FindingsExitCode, "MSTEST0078");
        if (isTest)
        {
            Assert.IsEmpty(diagnostics);
            return;
        }

        JsonElement diagnostic = Assert.ContainsSingle(diagnostics);
        AssertDependencySecondReviewDiagnostic(
            diagnostic,
            "'[DependsOn]' references 'Tests.Run', which is not a test method, so the dependency is ignored at run time",
            12);
    }

    [TestMethod]
    [DataRow("int", false, DisplayName = "DependencyConstructedBase_DuplicateSignatureSuppressesCycle")]
    [DataRow("string", true, DisplayName = "DependencyConstructedBase_DistinctSignaturePreservesCycle")]
    public async Task DependencyConstructedBase_DuplicateDetectionUsesSubstitutedSignature(string derivedParameterType, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type BaseTests<'T>() =
    [<TestMethod>]
    member _.Hidden(value: 'T) = ()
[<TestClass>]
type Tests() =
    inherit BaseTests<int>()
    [<TestMethod>]
    member _.Hidden(value: {{derivedParameterType}}) = ()
    [<TestMethod; DependsOn("Other")>]
    member _.Run() = ()
    [<TestMethod; DependsOn("Run")>]
    member _.Other() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, shouldReport ? FindingsExitCode : 0, "MSTEST0078");
        if (!shouldReport)
        {
            Assert.IsEmpty(diagnostics);
            return;
        }

        AssertDependencySecondReviewCycle(diagnostics, 11, 13);
    }

    private static void AssertDependencySecondReviewCycle(JsonElement[] diagnostics, int runLine, int otherLine)
    {
        Assert.HasCount(2, diagnostics);
        JsonElement[] ordered = [.. diagnostics.OrderBy(diagnostic => diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32())];
        AssertDependencySecondReviewDiagnostic(
            ordered[0],
            "'[DependsOn]' declares the dependency cycle 'Consumer.Tests.Run > Consumer.Tests.Other > Consumer.Tests.Run', which fails every test in the cycle at run time",
            runLine);
        AssertDependencySecondReviewDiagnostic(
            ordered[1],
            "'[DependsOn]' declares the dependency cycle 'Consumer.Tests.Other > Consumer.Tests.Run > Consumer.Tests.Other', which fails every test in the cycle at run time",
            otherLine);
    }

    private static void AssertDependencySecondReviewDiagnostic(JsonElement diagnostic, string message, int line)
    {
        Assert.AreEqual("MSTEST0078", diagnostic.GetProperty("ruleId").GetString());
        Assert.AreEqual(message, diagnostic.GetProperty("message").GetProperty("text").GetString());
        JsonElement location = diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation");
        Assert.EndsWith("Tests.fs", location.GetProperty("artifactLocation").GetProperty("uri").GetString()!);
        Assert.AreEqual(line, location.GetProperty("region").GetProperty("startLine").GetInt32());
    }
}
