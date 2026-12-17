// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    [TestMethod]
    public async Task DependencyLookup_CompiledNamesCloseCycle()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
[<TestClass>]
type Tests() =
    [<TestMethod; CompiledName("FirstClr"); DependsOn("Second")>]
    member _.First() = ()
    [<TestMethod; DependsOn("FirstClr")>]
    member _.Second() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, FindingsExitCode, "MSTEST0078");
        Assert.HasCount(2, diagnostics);
        JsonElement[] ordered = [.. diagnostics.OrderBy(diagnostic => diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32())];
        AssertDeclarationReviewDiagnostic(
            ordered[0],
            "MSTEST0078",
            "'[DependsOn]' declares the dependency cycle 'Consumer.Tests.FirstClr > Consumer.Tests.Second > Consumer.Tests.FirstClr', which fails every test in the cycle at run time",
            5);
        AssertDeclarationReviewDiagnostic(
            ordered[1],
            "MSTEST0078",
            "'[DependsOn]' declares the dependency cycle 'Consumer.Tests.Second > Consumer.Tests.FirstClr > Consumer.Tests.Second', which fails every test in the cycle at run time",
            7);
    }

    [TestMethod]
    public async Task DependencyLookup_CompiledNameSelfReferenceReportsOnce()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
[<TestClass>]
type Tests() =
    [<TestMethod; CompiledName("FirstClr"); DependsOn("FirstClr")>]
    member _.First() = ()
""";
        JsonElement diagnostic = Assert.ContainsSingle(await AnalyzeAsync(source, FindingsExitCode, "MSTEST0078"));
        AssertDeclarationReviewDiagnostic(
            diagnostic,
            "MSTEST0078",
            "'[DependsOn]' makes 'FirstClr' depend on itself, which is a dependency cycle and fails the test at run time",
            5);
    }

    [TestMethod]
    public async Task DependencyLookup_DisplayNameDoesNotResolveCompiledMethod()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
[<TestClass>]
type Tests() =
    [<TestMethod; CompiledName("FirstClr")>]
    member _.First() = ()
    [<TestMethod; DependsOn("First")>]
    member _.Second() = ()
""";
        JsonElement diagnostic = Assert.ContainsSingle(await AnalyzeAsync(source, FindingsExitCode, "MSTEST0078"));
        AssertDeclarationReviewDiagnostic(
            diagnostic,
            "MSTEST0078",
            "'[DependsOn]' references method 'First', which does not exist on type 'Tests'",
            7);
    }

    [TestMethod]
    public async Task DependencyLookup_AcyclicCompiledNameIsValid()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
[<TestClass>]
type Tests() =
    [<TestMethod; CompiledName("FirstClr")>]
    member _.First() = ()
    [<TestMethod; DependsOn("FirstClr")>]
    member _.Second() = ()
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0078"));
    }

    [TestMethod]
    [DataRow("'U", false, DisplayName = "CompiledDependencySignatures_RenamedParameter")]
    [DataRow("'U[]", true, DisplayName = "CompiledDependencySignatures_DistinctOverloadCycle")]
    public async Task DependencyLookup_CompiledNamesPreserveOverloadSignatures(string parameterType, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type BaseTests() =
    [<TestMethod; CompiledName("FirstClr"); DependsOn("Second")>]
    member _.First<'T>(value: 'T) = ()
[<TestClass>]
type Tests() =
    inherit BaseTests()
    [<TestMethod; CompiledName("FirstClr")>]
    member _.First<'U>(value: {{parameterType}}) = ()
    [<TestMethod; DependsOn("FirstClr")>]
    member _.Second() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, shouldReport ? FindingsExitCode : 0, "MSTEST0078");
        if (!shouldReport)
        {
            Assert.IsEmpty(diagnostics);
            return;
        }

        Assert.HasCount(2, diagnostics);
        JsonElement[] ordered = [.. diagnostics.OrderBy(diagnostic => diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32())];
        AssertDeclarationReviewDiagnostic(
            ordered[0],
            "MSTEST0078",
            "'[DependsOn]' declares the dependency cycle 'Consumer.Tests.FirstClr > Consumer.Tests.Second > Consumer.Tests.FirstClr', which fails every test in the cycle at run time",
            4);
        AssertDeclarationReviewDiagnostic(
            ordered[1],
            "MSTEST0078",
            "'[DependsOn]' declares the dependency cycle 'Consumer.Tests.Second > Consumer.Tests.FirstClr > Consumer.Tests.Second', which fails every test in the cycle at run time",
            11);
    }

    [TestMethod]
    public async Task TestClass_OpenGenericReportsSpecificDiagnostic()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
[<TestClass>]
type Tests<'T>() =
    [<TestMethod>]
    member _.Run() = ()
""";
        JsonElement diagnostic = Assert.ContainsSingle(await AnalyzeAsync(source, FindingsExitCode, "MSTEST0002"));
        AssertDeclarationReviewDiagnostic(diagnostic, "MSTEST0002", "Test class 'Tests' cannot be an open generic type", 4);
    }

    [TestMethod]
    public async Task TestClass_AbstractGenericBaseAndClosedDerivedAreValid()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
[<TestClass; AbstractClass>]
type BaseTests<'T>() =
    [<TestMethod>]
    member _.Run() = ()
[<TestClass>]
type Tests() =
    inherit BaseTests<int>()
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0002"));
    }

    [TestMethod]
    public async Task TestClass_NonGenericPublicClassIsValid()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
[<TestClass>]
type Tests() =
    [<TestMethod>]
    member _.Run() = ()
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0002"));
    }

    private static void AssertDeclarationReviewDiagnostic(JsonElement diagnostic, string rule, string message, int line)
    {
        Assert.AreEqual(rule, diagnostic.GetProperty("ruleId").GetString());
        Assert.AreEqual(message, diagnostic.GetProperty("message").GetProperty("text").GetString());
        JsonElement location = diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation");
        Assert.EndsWith("Tests.fs", location.GetProperty("artifactLocation").GetProperty("uri").GetString()!);
        Assert.AreEqual(line, location.GetProperty("region").GetProperty("startLine").GetInt32());
    }
}
