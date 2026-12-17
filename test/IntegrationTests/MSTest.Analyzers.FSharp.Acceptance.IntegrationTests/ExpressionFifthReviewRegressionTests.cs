// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    [TestMethod]
    [DataRow("ResourceLock(WellKnownResources.EnvironmentVariables)", false)]
    [DataRow("ResourceLock(WellKnownResources.EnvironmentVariables, Mode = ResourceAccessMode.ReadWrite)", false)]
    [DataRow("ResourceLock(WellKnownResources.EnvironmentVariables, Mode = ResourceAccessMode.Read)", true)]
    [DataRow("DoNotParallelize", false)]
    [DataRow("", true)]
    [DataRow("ResourceLock(WellKnownResources.Console)", true)]
    public async Task ExpressionFifthReview_ClosedGenericBase_InheritsMatchingCoordination(string coordination, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open System
open Microsoft.VisualStudio.TestTools.UnitTesting
[<assembly: Parallelize(Scope = ExecutionScope.MethodLevel)>]
do ()
type BaseTests<'T>() =
    [<TestMethod{{(coordination.Length == 0 ? string.Empty : "; " + coordination)}}>]
    abstract Run: value: 'T -> unit
    default _.Run(value: 'T) = ()
[<TestClass>]
type Tests() =
    inherit BaseTests<int>()
    [<TestMethod; DataRow(1)>]
    override _.Run(value: int) = Environment.SetEnvironmentVariable("EXPRESSION_FIFTH_REVIEW", "value")
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, shouldReport ? FindingsExitCode : 0, "MSTEST0074");
        Assert.HasCount(shouldReport ? 1 : 0, diagnostics);
        if (shouldReport)
        {
            JsonElement diagnostic = diagnostics[0];
            Assert.AreEqual("MSTEST0074", diagnostic.GetProperty("ruleId").GetString());
            Assert.AreEqual(
                "'Environment.SetEnvironmentVariable' mutates process-global state and is unsafe when tests run in parallel; declare '[ResourceLock(WellKnownResources.EnvironmentVariables)]' on the test (or '[DoNotParallelize]')",
                diagnostic.GetProperty("message").GetProperty("text").GetString());
            Assert.AreEqual(14, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
        }
    }

    [TestMethod]
    [DataRow("ResourceLock(WellKnownResources.EnvironmentVariables)", false)]
    [DataRow("ResourceLock(WellKnownResources.EnvironmentVariables, Mode = ResourceAccessMode.ReadWrite)", false)]
    [DataRow("ResourceLock(WellKnownResources.EnvironmentVariables, Mode = ResourceAccessMode.Read)", true)]
    [DataRow("DoNotParallelize", false)]
    [DataRow("", true)]
    [DataRow("ResourceLock(WellKnownResources.Console)", true)]
    public async Task ExpressionFifthReview_GenericMethodOnClosedBase_InheritsMatchingCoordination(string coordination, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open System
open Microsoft.VisualStudio.TestTools.UnitTesting
[<assembly: Parallelize(Scope = ExecutionScope.MethodLevel)>]
do ()
type BaseTests<'T>() =
    [<TestMethod{{(coordination.Length == 0 ? string.Empty : "; " + coordination)}}>]
    abstract Run<'TExtra>: value: 'T * extra: 'TExtra array -> unit
    default _.Run<'TExtra>(value: 'T, extra: 'TExtra array) = ()
[<TestClass>]
type Tests() =
    inherit BaseTests<int>()
    [<TestMethod; DynamicData("Cases")>]
    override _.Run<'TArgument>(value: int, extra: 'TArgument array) =
        Environment.SetEnvironmentVariable("EXPRESSION_FIFTH_REVIEW", "value")
    static member Cases = [| [| box 1; box [| "item" |] |] |]
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, shouldReport ? FindingsExitCode : 0, "MSTEST0074");
        Assert.HasCount(shouldReport ? 1 : 0, diagnostics);
        if (shouldReport)
        {
            JsonElement diagnostic = diagnostics[0];
            Assert.AreEqual("MSTEST0074", diagnostic.GetProperty("ruleId").GetString());
            Assert.AreEqual(
                "'Environment.SetEnvironmentVariable' mutates process-global state and is unsafe when tests run in parallel; declare '[ResourceLock(WellKnownResources.EnvironmentVariables)]' on the test (or '[DoNotParallelize]')",
                diagnostic.GetProperty("message").GetProperty("text").GetString());
            Assert.AreEqual(15, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
        }
    }

    [TestMethod]
    [DataRow("ResourceLock(WellKnownResources.EnvironmentVariables)")]
    [DataRow("DoNotParallelize")]
    public async Task ExpressionFifthReview_ClosedGenericBase_DoesNotInheritOtherOverloadCoordination(string coordination)
    {
        string source = $$"""
namespace Consumer
open System
open Microsoft.VisualStudio.TestTools.UnitTesting
[<assembly: Parallelize(Scope = ExecutionScope.MethodLevel)>]
do ()
type BaseTests<'T>() =
    [<TestMethod; {{coordination}}>]
    abstract Run: value: string -> unit
    default _.Run(value: string) = ()
    [<TestMethod>]
    abstract Run: value: 'T -> unit
    default _.Run(value: 'T) = ()
[<TestClass>]
type Tests() =
    inherit BaseTests<int>()
    [<TestMethod; DataRow(1)>]
    override _.Run(value: int) = Environment.SetEnvironmentVariable("EXPRESSION_FIFTH_REVIEW", "value")
""";
        JsonElement diagnostic = Assert.ContainsSingle(await AnalyzeAsync(source, FindingsExitCode, "MSTEST0074"));
        Assert.AreEqual("MSTEST0074", diagnostic.GetProperty("ruleId").GetString());
        Assert.AreEqual(
            "'Environment.SetEnvironmentVariable' mutates process-global state and is unsafe when tests run in parallel; declare '[ResourceLock(WellKnownResources.EnvironmentVariables)]' on the test (or '[DoNotParallelize]')",
            diagnostic.GetProperty("message").GetProperty("text").GetString());
        Assert.AreEqual(17, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
    }
}
