// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    [TestMethod]
    [DataRow("bool", false)]
    [DataRow("int", true)]
    public async Task DataSeventhReview_MemberCondition_ConstructedGenericPropertyUsesSubstitutedType(string typeArgument, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting

type Conditions<'T>() =
    static member Ready : 'T = Unchecked.defaultof<'T>

[<TestClass; MemberCondition(typeof<Conditions<{{typeArgument}}>>, "Ready")>]
type Tests() =
    [<TestMethod>]
    member _.Run() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, expectedExitCode: shouldReport ? FindingsExitCode : 0, rule: "MSTEST0070");
        if (shouldReport)
        {
            JsonElement diagnostic = Assert.ContainsSingle(diagnostics);
            Assert.AreEqual("MSTEST0070", diagnostic.GetProperty("ruleId").GetString());
            Assert.AreEqual("'[MemberCondition]' referenced member 'Conditions.Ready' must return 'bool'", diagnostic.GetProperty("message").GetProperty("text").GetString());
        }
        else
        {
            Assert.IsEmpty(diagnostics);
        }
    }

    [TestMethod]
    [DataRow("bool", false)]
    [DataRow("int", true)]
    public async Task DataSeventhReview_MemberCondition_InheritedGenericPropertyComposesSubstitutions(string typeArgument, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting

type BaseConditions<'T>() =
    static member Ready : 'T = Unchecked.defaultof<'T>

type MiddleConditions<'TIgnored, 'T>() =
    inherit BaseConditions<'T>()

type Conditions<'T>() =
    inherit MiddleConditions<string, 'T>()

[<TestClass; MemberCondition(typeof<Conditions<{{typeArgument}}>>, "Ready")>]
type Tests() =
    [<TestMethod>]
    member _.Run() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, expectedExitCode: shouldReport ? FindingsExitCode : 0, rule: "MSTEST0070");
        if (shouldReport)
        {
            JsonElement diagnostic = Assert.ContainsSingle(diagnostics);
            Assert.AreEqual("MSTEST0070", diagnostic.GetProperty("ruleId").GetString());
            Assert.AreEqual("'[MemberCondition]' referenced member 'Conditions.Ready' must return 'bool'", diagnostic.GetProperty("message").GetProperty("text").GetString());
        }
        else
        {
            Assert.IsEmpty(diagnostics);
        }
    }

    [TestMethod]
    [DataRow("bool", "int", false)]
    [DataRow("int", "bool", true)]
    public async Task DataSeventhReview_MemberCondition_InheritedPropertyPrecedesDerivedMethod(string propertyType, string methodType, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting

type BaseConditions() =
    static member Ready : {{propertyType}} = Unchecked.defaultof<{{propertyType}}>

type Conditions() =
    inherit BaseConditions()
    static member Ready() : {{methodType}} = Unchecked.defaultof<{{methodType}}>

[<TestClass; MemberCondition(typeof<Conditions>, "Ready")>]
type Tests() =
    [<TestMethod>]
    member _.Run() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, expectedExitCode: shouldReport ? FindingsExitCode : 0, rule: "MSTEST0070");
        if (shouldReport)
        {
            JsonElement diagnostic = Assert.ContainsSingle(diagnostics);
            Assert.AreEqual("MSTEST0070", diagnostic.GetProperty("ruleId").GetString());
            Assert.AreEqual("'[MemberCondition]' referenced member 'Conditions.Ready' must return 'bool'", diagnostic.GetProperty("message").GetProperty("text").GetString());
        }
        else
        {
            Assert.IsEmpty(diagnostics);
        }
    }
}
