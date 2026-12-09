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

        AssertProgressSequence(result, finalState, testName, outcome);
        string[] records = GetProgramStatusRecords(result);
        int testIndex = result.StandardOutput.IndexOf(testName, StringComparison.Ordinal);
        Assert.IsLessThan(testIndex, result.StandardOutput.IndexOf(records[0], StringComparison.Ordinal));
        Assert.IsLessThan(result.StandardOutput.IndexOf(records[^1], StringComparison.Ordinal), testIndex);
    }

    [TestMethod]
    public async Task ProgramStatus_Progress_IsCumulativeAndSealed_ForStandaloneAndControllerHostedInvocations()
    {
        TestHostResult standaloneResult = await ExecuteTestAsync("PassingTest", "--ansi on --progress on", 0, "Passed", reportTrx: false);
        AssertProgressSequence(standaloneResult, "done", "PassingTest", "Passed");

        TestHostResult controllerHostedResult = await ExecuteTestAsync("PassingTest", "--ansi on --progress on", 0, "Passed", reportTrx: true);
        AssertProgressSequence(controllerHostedResult, "done", "PassingTest", "Passed");
    }

    [TestMethod]
    public async Task ProgramStatus_Progress_ReportsCumulativeSelectedUnits()
    {
        string resultsDirectory = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"));
        var testHost = TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            $"--ansi on --progress on --show-test-results all --report-trx --report-trx-filename status.trx --results-directory \"{resultsDirectory}\"",
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false,
            useDefaultProgressOption: false);

        result.AssertExitCodeIs((ExitCode)2);
        Assert.AreSequenceEqual(
            [
                "\u001b]7501;state=working:app=mtp\u001b\\",
                "\u001b]7501;state=working:progress=0:app=mtp\u001b\\",
                "\u001b]7501;state=working:progress=50:app=mtp\u001b\\",
                "\u001b]7501;state=working:progress=99:app=mtp\u001b\\",
                "\u001b]7501;state=error:app=mtp\u001b\\",
            ],
            GetProgramStatusRecords(result));

        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var report = XDocument.Load(Path.Combine(resultsDirectory, "status.trx"));
        XElement counters = report.Descendants(ns + "Counters").Single();
        Assert.AreEqual("2", counters.Attribute("total")?.Value);
        Assert.AreEqual("2", counters.Attribute("executed")?.Value);
        Assert.AreEqual("1", counters.Attribute("passed")?.Value);
        Assert.AreEqual("1", counters.Attribute("failed")?.Value);

        var testNamesById = report.Descendants(ns + "UnitTest")
            .ToDictionary(
                test => test.Attribute("id")?.Value ?? throw new InvalidDataException("A TRX test definition has no id."),
                test => test.Descendants(ns + "TestMethod").Single().Attribute("name")?.Value
                    ?? throw new InvalidDataException("A TRX test definition has no method name."));
        (string TestName, string Outcome)[] results = report.Descendants(ns + "UnitTestResult")
            .Select(testResult => (
                TestName: testNamesById[testResult.Attribute("testId")?.Value
                    ?? throw new InvalidDataException("A TRX result has no test id.")],
                Outcome: testResult.Attribute("outcome")?.Value
                    ?? throw new InvalidDataException("A TRX result has no outcome.")))
            .ToArray();

        Assert.AreEqual(2, results.Length);
        Assert.IsTrue(results.Contains(("PassingTest", "Passed")));
        Assert.IsTrue(results.Contains(("FailingTest", "Failed")));
    }

    [TestMethod]
    public async Task ProgramStatus_Progress_LeavesEmptySelectionIndeterminate()
    {
        var testHost = TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            "--ansi on --progress on --filter FullyQualifiedName=ProgramStatusAsset.StatusTests.DoesNotExist --show-test-results all",
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false,
            useDefaultProgressOption: false);

        result.AssertExitCodeIs(ExitCode.ZeroTests);
        string[] records = GetProgramStatusRecords(result);
        Assert.AreSequenceEqual(
            [
                "\u001b]7501;state=working:app=mtp\u001b\\",
                "\u001b]7501;state=error:app=mtp\u001b\\",
            ],
            records);
        Assert.DoesNotContain("progress=", result.StandardOutput);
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

    private static void AssertProgressSequence(TestHostResult result, string finalState, string testName, string outcome)
    {
        string[] records = GetProgramStatusRecords(result);

        Assert.AreSequenceEqual(
            [
                "\u001b]7501;state=working:app=mtp\u001b\\",
                "\u001b]7501;state=working:progress=0:app=mtp\u001b\\",
                "\u001b]7501;state=working:progress=99:app=mtp\u001b\\",
                $"\u001b]7501;state={finalState}:app=mtp\u001b\\",
            ],
            records);
        Assert.DoesNotContain("progress=100", result.StandardOutput);
        Assert.Contains(testName, result.StandardOutput);
        Assert.Contains(outcome == "Passed" ? "succeeded: 1" : "failed: 1", result.StandardOutput);
    }

    private static string[] GetProgramStatusRecords(TestHostResult result)
        => Regex.Matches(result.StandardOutput, """\x1b\]7501;[^\x1b]*\x1b\\""")
            .Select(match => match.Value)
            .ToArray();

    private async Task<TestHostResult> ExecuteTestAsync(string testName, string arguments, int exitCode, string outcome, bool reportTrx = true)
    {
        string resultsDirectory = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"));
        var testHost = TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, TargetFrameworks.NetCurrent);
        string trxArguments = reportTrx ? "--report-trx --report-trx-filename status.trx" : string.Empty;
        TestHostResult result = await testHost.ExecuteAsync(
            $"{arguments} --filter FullyQualifiedName=ProgramStatusAsset.StatusTests.{testName} --show-test-results all {trxArguments} --results-directory \"{resultsDirectory}\"",
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false,
            useDefaultProgressOption: false);

        result.AssertExitCodeIs((ExitCode)exitCode);
        result.AssertOutputContains(testName);

        if (!reportTrx)
        {
            return result;
        }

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
