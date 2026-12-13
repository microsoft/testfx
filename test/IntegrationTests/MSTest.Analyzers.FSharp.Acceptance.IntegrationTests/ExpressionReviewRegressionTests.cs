// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    public static IEnumerable<TestDataRow<(string Rule, string Assertion)>> ExpressionEqualityReviewCases
    {
        get
        {
            (string Name, string Assertion)[] scenarios =
            [
                ("DeltaDifferentConstants", "Assert.AreEqual(1.0, 1.1, 0.2)"),
                ("DeltaEqualConstants", "Assert.AreEqual(1.0, 1.0, 0.2)"),
                ("NotEqualDeltaDifferentConstants", "Assert.AreNotEqual(1.0, 1.1, 0.2)"),
                ("NotEqualDeltaEqualConstants", "Assert.AreNotEqual(1.0, 1.0, 0.2)"),
                ("IgnoreCaseDifferentConstants", """Assert.AreEqual("A", "a", true)"""),
                ("IgnoreCaseEqualConstants", """Assert.AreEqual("A", "A", true)"""),
                ("NotEqualIgnoreCaseConstants", """Assert.AreNotEqual("A", "a", true)"""),
                ("CultureConstants", """Assert.AreEqual("A", "a", true, CultureInfo.InvariantCulture)"""),
                ("NotEqualCultureConstants", """Assert.AreNotEqual("A", "a", true, CultureInfo.InvariantCulture)"""),
                ("DeltaIdenticalReference", "Assert.AreEqual(value, value, 0.2)"),
                ("IgnoreCaseIdenticalReference", "Assert.AreEqual(text, text, true)"),
                ("CultureIdenticalReference", "Assert.AreEqual(text, text, true, CultureInfo.InvariantCulture)"),
            ];

            foreach (string rule in new[] { "MSTEST0025", "MSTEST0032" })
            {
                foreach ((string name, string assertion) in scenarios)
                {
                    yield return new((rule, assertion)) { DisplayName = $"ExpressionReview_{rule}_{name}" };
                }
            }
        }
    }

    [TestMethod]
    [DynamicData(nameof(ExpressionEqualityReviewCases))]
    public async Task ExpressionReview_UnmodeledEqualityOverloads_DoNotReport(string rule, string assertion)
    {
        string source = $$"""
namespace Consumer
open System.Globalization
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Check(value: double, text: string) =
        {{assertion}}
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, rule));
    }

    [TestMethod]
    [DataRow("MSTEST0025", "Assert.AreEqual(1, 2)", "AreEqual")]
    [DataRow("MSTEST0025", """Assert.AreEqual(1, 2, "message")""", "AreEqual")]
    [DataRow("MSTEST0025", """Assert.AreNotEqual(value, value, "message")""", "AreNotEqual")]
    [DataRow("MSTEST0032", "Assert.AreEqual(1, 1)", "AreEqual")]
    [DataRow("MSTEST0032", """Assert.AreEqual(1, 1, "message")""", "AreEqual")]
    [DataRow("MSTEST0032", """Assert.AreEqual(value, value, "message")""", "AreEqual")]
    public async Task ExpressionReview_DefaultEqualityAndMessageOverloads_RemainModeled(string rule, string assertion, string methodName)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Check(value: int) =
        {{assertion}}
""";
        JsonElement diagnostic = Assert.ContainsSingle(await AnalyzeAsync(source, FindingsExitCode, rule));
        Assert.AreEqual(rule, diagnostic.GetProperty("ruleId").GetString());
        Assert.AreEqual(
            rule == "MSTEST0025"
                ? $"Use 'Assert.Fail' instead of an always-failing 'Assert.{methodName}' assert"
                : "Review or remove the assertion as its condition is known to be always true",
            diagnostic.GetProperty("message").GetProperty("text").GetString());
        Assert.AreEqual(5, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
    }

    [TestMethod]
    public async Task ExpressionReview_CollectionTypeAssertionWithNullElement_DoesNotRecommendMigration()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Check() =
        CollectionAssert.AllItemsAreInstancesOfType([| null; box "value" |] :> System.Collections.ICollection, typeof<string>)
#file Legacy/Legacy.fsproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
  <ItemGroup>
    <Compile Include="Marker.fs" />
    <PackageReference Include="MSTest.TestFramework" Version="3.11.1" PrivateAssets="all" />
  </ItemGroup>
</Project>
#file Legacy/Marker.fs
namespace Legacy
type Marker() = class end
""";
        Assert.IsEmpty(await AnalyzeAsync(source, 0, "MSTEST0068"));
    }

    [TestMethod]
    public async Task ExpressionReview_CollectionNullAssertion_RetainsMigration()
    {
        const string source = """
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting
type Tests() =
    member _.Check() =
        CollectionAssert.AllItemsAreNotNull([| null; box "value" |] :> System.Collections.ICollection)
#file Legacy/Legacy.fsproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
  <ItemGroup>
    <Compile Include="Marker.fs" />
    <PackageReference Include="MSTest.TestFramework" Version="3.11.1" PrivateAssets="all" />
  </ItemGroup>
</Project>
#file Legacy/Marker.fs
namespace Legacy
type Marker() = class end
""";
        JsonElement diagnostic = Assert.ContainsSingle(await AnalyzeAsync(source, FindingsExitCode, "MSTEST0068"));
        Assert.AreEqual("MSTEST0068", diagnostic.GetProperty("ruleId").GetString());
        Assert.AreEqual(
            "Use 'Assert.AreAllNotNull' instead of 'CollectionAssert.AllItemsAreNotNull'",
            diagnostic.GetProperty("message").GetProperty("text").GetString());
        Assert.AreEqual(5, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
    }

    [TestMethod]
    [DataRow("not (OperatingSystem.IsAndroid())", false)]
    [DataRow("not (OperatingSystem.IsBrowser())", false)]
    [DataRow("not (OperatingSystem.IsWasi())", false)]
    [DataRow("""not (RuntimeInformation.IsOSPlatform(OSPlatform.Create("ANDROID")))""", false)]
    [DataRow("""not (RuntimeInformation.IsOSPlatform(OSPlatform.Create("BROWSER")))""", false)]
    [DataRow("""not (RuntimeInformation.IsOSPlatform(OSPlatform.Create("WASI")))""", false)]
    [DataRow("""not (RuntimeInformation.IsOSPlatform(OSPlatform.Create("CUSTOM")))""", false)]
    [DataRow("not (OperatingSystem.IsWindows())", true)]
    [DataRow("not (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))", true)]
    public async Task ExpressionReview_OSGuards_ReportOnlyRepresentablePlatforms(string condition, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open System
open System.Runtime.InteropServices
open Microsoft.VisualStudio.TestTools.UnitTesting
[<TestClass>]
type Tests() =
    [<TestMethod>]
    member _.Check() =
        if {{condition}} then
            Assert.Inconclusive("platform requirement")
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, shouldReport ? FindingsExitCode : 0, "MSTEST0061");
        if (shouldReport)
        {
            JsonElement diagnostic = Assert.ContainsSingle(diagnostics);
            Assert.AreEqual("MSTEST0061", diagnostic.GetProperty("ruleId").GetString());
            Assert.AreEqual(
                "Use '[OSCondition]' attribute instead of 'RuntimeInformation.IsOSPlatform' calls with early return or 'Assert.Inconclusive'",
                diagnostic.GetProperty("message").GetProperty("text").GetString());
            Assert.AreEqual(9, diagnostic.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("region").GetProperty("startLine").GetInt32());
        }
        else
        {
            Assert.IsEmpty(diagnostics);
        }
    }
}
