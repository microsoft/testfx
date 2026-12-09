// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.RegularExpressions;
using System.Xml.Linq;

using Microsoft.Testing.Platform.Acceptance.IntegrationTests;
using Microsoft.Testing.Platform.Acceptance.IntegrationTests.Helpers;
using Microsoft.Testing.Platform.Helpers;

namespace MSTest.Acceptance.IntegrationTests;

[TestClass]
public sealed class ProgramStatusTests : AcceptanceTestBase<ProgramStatusTests.TestAssetFixture>
{
    [TestMethod]
    [DataRow("PassingTest", "", 0, "done", "Passed")]
    [DataRow("FailingTest", "", 2, "error", "Failed")]
    [DataRow("FailingTest", "--ignore-exit-code 2", 0, "done", "Failed")]
    public async Task ProgramStatus_ExplicitAnsiAndProgress_ReportEffectiveExit(string testName, string arguments, int exitCode, string finalState, string outcome)
    {
        TestHostResult result = await ExecuteTestAsync(testName, $"--ansi on --progress on {arguments}", exitCode, outcome);

        string[] records = Regex.Matches(result.StandardOutput, """\x1b\]7501;[^\x1b]*\x1b\\""")
            .Select(match => match.Value)
            .ToArray();
        Assert.AreEqual(
            $"\u001b]7501;state=working:app=mtp\u001b\\\u001b]7501;state={finalState}:app=mtp\u001b\\",
            string.Concat(records));
        Assert.AreEqual(2, (result.StandardOutput.Length - result.StandardOutput.Replace("\u001b]7501;", string.Empty).Length) / "\u001b]7501;".Length);
        int testIndex = result.StandardOutput.IndexOf(testName, StringComparison.Ordinal);
        Assert.IsLessThan(testIndex, result.StandardOutput.IndexOf(records[0], StringComparison.Ordinal));
        Assert.IsLessThan(result.StandardOutput.IndexOf(records[1], StringComparison.Ordinal), testIndex);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("--ansi off --progress on")]
    [DataRow("--ansi on --progress off")]
    public async Task ProgramStatus_DisabledOrRedirected_DoesNotEmitRecords(string arguments)
    {
        TestHostResult result = await ExecuteTestAsync("PassingTest", arguments, 0, "Passed");

        Assert.DoesNotContain("\u001b]7501;", result.StandardOutput);
    }

    private async Task<TestHostResult> ExecuteTestAsync(string testName, string arguments, int exitCode, string outcome)
    {
        string resultsDirectory = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"));
        var testHost = TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            $"{arguments} --filter FullyQualifiedName=ProgramStatusAsset.StatusTests.{testName} --show-test-results all --report-trx --report-trx-filename status.trx --results-directory \"{resultsDirectory}\"",
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false,
            useDefaultProgressOption: false);

        result.AssertExitCodeIs((ExitCode)exitCode);
        result.AssertOutputContains(testName);

        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var report = XDocument.Load(Path.Combine(resultsDirectory, "status.trx"));
        XElement counters = report.Descendants(ns + "Counters").Single();
        Assert.AreEqual("1", counters.Attribute("total")?.Value);
        Assert.AreEqual("1", counters.Attribute("executed")?.Value);
        Assert.AreEqual(outcome == "Passed" ? "1" : "0", counters.Attribute("passed")?.Value);
        Assert.AreEqual(outcome == "Failed" ? "1" : "0", counters.Attribute("failed")?.Value);
        XElement testResult = report.Descendants(ns + "UnitTestResult").Single();
        Assert.AreEqual(testName, testResult.Attribute("testName")?.Value, report.ToString());
        Assert.AreEqual(outcome, testResult.Attribute("outcome")?.Value, report.ToString());
        XElement definition = report.Descendants(ns + "UnitTest").Single();
        Assert.AreEqual(definition.Attribute("id")?.Value, testResult.Attribute("testId")?.Value);
        XElement method = definition.Descendants(ns + "TestMethod").Single();
        Assert.AreEqual("ProgramStatusAsset.StatusTests", method.Attribute("className")?.Value);
        Assert.AreEqual(testName, method.Attribute("name")?.Value);
        return result;
    }

    public sealed class TestAssetFixture : TestAssetFixtureBase
    {
        public const string AssetName = "ProgramStatusAsset";

        public string TargetAssetPath => GetAssetPath(AssetName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate()
            => (AssetName, AssetName, SourceCode
                .PatchTargetFrameworks(TargetFrameworks.NetCurrent)
                .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion)
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion));

        private const string SourceCode = """
#file ProgramStatusAsset.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="MSTest.TestAdapter" Version="$MSTestVersion$" />
    <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
    <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="$MicrosoftTestingPlatformVersion$" />
  </ItemGroup>
</Project>

#file StatusTests.cs
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ProgramStatusAsset;

[TestClass]
public class StatusTests
{
    [TestMethod]
    public void PassingTest() => Assert.AreEqual(4, 2 + 2);

    [TestMethod]
    public void FailingTest() => Assert.Fail("Deliberate MSTest failure for program status.");
}
""";
    }

    public TestContext TestContext { get; set; }
}
