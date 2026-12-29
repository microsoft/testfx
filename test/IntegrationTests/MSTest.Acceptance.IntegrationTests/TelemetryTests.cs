// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Acceptance.IntegrationTests;
using Microsoft.Testing.Platform.Acceptance.IntegrationTests.Helpers;
using Microsoft.Testing.Platform.Helpers;

namespace MSTest.Acceptance.IntegrationTests;

[TestClass]
// The VSTest_* tests below invoke `dotnet build`/`dotnet test` against the same shared VSTest
// project path for every target framework. Running them concurrently races on MSBuild outputs
// such as `bin/Release/<tfm>/TelemetryVSTestProject.runtimeconfig.json` and shared `obj/` files,
// which causes intermittent `GenerateRuntimeConfigurationFiles` failures. They hold the
// VSTestProjectLock resource so they serialize with each other, while the MTP_* tests, which only
// run the prebuilt MTP host, stay parallel.
public sealed class TelemetryTests : AcceptanceTestBase<TelemetryTests.TestAssetFixture>
{
    private const string MTPAssetName = "TelemetryMTPProject";
    private const string TestResultsFolderName = "TestResults";
    private const string VSTestProjectLock = "TelemetryVSTestProject";

    #region MTP mode - Run

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task MTP_RunTests_SendsTelemetryWithSettingsAndAttributes(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.MTPProjectPath, "bin", "Release", tfm, TestResultsFolderName);
        string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(diagPath, MTPAssetName, tfm);

        var testHost = TestHost.LocateFrom(AssetFixture.MTPProjectPath, MTPAssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            "--diagnostic",
            disableTelemetry: false,
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);

        // In MTP run mode, MTP only invokes the executor (no separate discovery call), so the
        // single sessionexit event carries the full picture: settings, config_source, attribute
        // usage, and assertion usage.
        string diagContentsPattern =
"""
.+ Send telemetry event: dotnet/testingplatform/mstest/sessionexit
.+mstest\.setting\.parallelization_enabled
""";
        string diagFilePath = await AssertDiagnosticReportAsync(testHostResult, diagPathPattern, diagContentsPattern);

        string content = await File.ReadAllTextAsync(diagFilePath, TestContext.CancellationToken);
        Assert.IsTrue(Regex.IsMatch(content, "mstest\\.attribute_usage"), $"Expected attribute_usage in telemetry.\n{content}");
        Assert.IsTrue(Regex.IsMatch(content, "mstest\\.config_source"), $"Expected config_source in telemetry.\n{content}");
        Assert.IsTrue(Regex.IsMatch(content, "mstest\\.assertion_usage"), $"Expected assertion_usage in telemetry.\n{content}");
        Assert.IsTrue(Regex.IsMatch(content, "\"Assert\\.HasCount\":1(?:,|})"), $"Expected exactly one Assert.HasCount telemetry call.\n{content}");
        Assert.IsTrue(Regex.IsMatch(content, "\"Assert\\.IsEmpty\":1(?:,|})"), $"Expected exactly one Assert.IsEmpty telemetry call.\n{content}");

        // Regression guard: discovery + execution data must ship in a single sessionexit event,
        // not split across two (an earlier iteration of this code did the latter).
        MatchCollection sessionExitEvents = Regex.Matches(content, "Send telemetry event: dotnet/testingplatform/mstest/sessionexit");
        Assert.HasCount(1, sessionExitEvents, $"Expected exactly one MSTest sessionexit telemetry event, found {sessionExitEvents.Count}.\n{content}");
    }

    #endregion

    #region MTP mode - Discovery only

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task MTP_DiscoverTests_SendsTelemetryEvent(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.MTPProjectPath, "bin", "Release", tfm, TestResultsFolderName);
        string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(diagPath, MTPAssetName, tfm);

        var testHost = TestHost.LocateFrom(AssetFixture.MTPProjectPath, MTPAssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            "--list-tests --diagnostic",
            disableTelemetry: false,
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);

        string diagContentsPattern =
"""
.+ Send telemetry event: dotnet/testingplatform/mstest/discovery[\s\S]+?mstest\.attribute_usage
""";
        await AssertDiagnosticReportAsync(testHostResult, diagPathPattern, diagContentsPattern);
    }

    #endregion

    #region MTP mode - Telemetry disabled

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task MTP_WhenTelemetryDisabled_DoesNotSendMSTestEvent(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.MTPProjectPath, "bin", "Release", tfm, TestResultsFolderName);
        string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(diagPath, MTPAssetName, tfm);

        var testHost = TestHost.LocateFrom(AssetFixture.MTPProjectPath, MTPAssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            "--diagnostic",
            new Dictionary<string, string?>
            {
                { "TESTINGPLATFORM_TELEMETRY_OPTOUT", "1" },
            },
            disableTelemetry: false,
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);

        string diagContentsPattern =
"""
.+ Microsoft.Testing.Platform.Telemetry.TelemetryManager DEBUG Telemetry is 'DISABLED'
""";
        string diagFilePath = await AssertDiagnosticReportAsync(testHostResult, diagPathPattern, diagContentsPattern);

        string content = await File.ReadAllTextAsync(diagFilePath, TestContext.CancellationToken);
        Assert.IsFalse(
            Regex.IsMatch(content, "Send telemetry event: dotnet/testingplatform/mstest/sessionexit"),
            "MSTest sessionexit telemetry event should not be sent when telemetry is disabled.");
        Assert.IsFalse(
            Regex.IsMatch(content, "Send telemetry event: dotnet/testingplatform/mstest/discovery"),
            "MSTest discovery telemetry event should not be sent when telemetry is disabled.");
    }

    #endregion

    #region VSTest mode - Run

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [ResourceLock(VSTestProjectLock)]
    public async Task VSTest_RunTests_Succeeds(string tfm)
    {
        // Pre-build the VSTest project for this TFM exactly once, then run `dotnet test`
        // with `--no-build --no-restore` so the build/restore targets that write to
        // `bin/<tfm>/TelemetryVSTestProject.runtimeconfig.json` do not run per-test.
        // This removes the GenerateRuntimeConfigurationFiles race that was still flaking
        // intermittently even when the whole class was serialized.
        await AssetFixture.EnsureVSTestProjectBuiltAsync(tfm, TestContext.CancellationToken);

        DotnetMuxerResult testResult = await DotnetCli.RunAsync(
            $"test -c Release {AssetFixture.VSTestProjectPath} --framework {tfm} --no-build --no-restore",
            workingDirectory: AssetFixture.VSTestProjectPath,
            failIfReturnValueIsNotZero: false,
            cancellationToken: TestContext.CancellationToken);

        Assert.AreEqual(0, testResult.ExitCode, $"dotnet test failed:\n{testResult.StandardOutput}\n{testResult.StandardError}");
        testResult.AssertOutputContains("Passed!");
    }

    #endregion

    #region VSTest mode - Discovery only

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [ResourceLock(VSTestProjectLock)]
    public async Task VSTest_DiscoverTests_Succeeds(string tfm)
    {
        await AssetFixture.EnsureVSTestProjectBuiltAsync(tfm, TestContext.CancellationToken);

        DotnetMuxerResult testResult = await DotnetCli.RunAsync(
            $"test -c Release {AssetFixture.VSTestProjectPath} --framework {tfm} --list-tests --no-build --no-restore",
            workingDirectory: AssetFixture.VSTestProjectPath,
            failIfReturnValueIsNotZero: false,
            cancellationToken: TestContext.CancellationToken);

        Assert.AreEqual(0, testResult.ExitCode, $"dotnet test --list-tests failed:\n{testResult.StandardOutput}\n{testResult.StandardError}");
        testResult.AssertOutputContains("PassingTest");
        testResult.AssertOutputContains("DataDrivenTest");
        testResult.AssertOutputContains("TestWithTimeout");
    }

    #endregion

    #region Helpers

    private static async Task<string> AssertDiagnosticReportAsync(TestHostResult testHostResult, string diagPathPattern, string diagContentsPattern, string level = "Trace", string flushType = "async")
    {
        string outputPattern = $"""
Diagnostic file \(level '{level}' with {flushType} flush\): {diagPathPattern}
""";
        testHostResult.AssertOutputMatchesRegex(outputPattern);
        Match match = Regex.Match(testHostResult.StandardOutput, diagPathPattern);
        Assert.IsTrue(match.Success, $"{testHostResult}\n{diagPathPattern}");

        (bool success, string content) = await CheckDiagnosticContentsMatchAsync(match.Value, diagContentsPattern);
        Assert.IsTrue(success, $"{content}\n{diagContentsPattern}");

        return match.Value;
    }

    private static async Task<(bool IsMatch, string Content)> CheckDiagnosticContentsMatchAsync(string path, string pattern)
    {
        using var reader = new StreamReader(path);
        string content = await reader.ReadToEndAsync();

        return (Regex.IsMatch(content, pattern), content);
    }

    #endregion

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        private const string AssetId = nameof(TelemetryTests);

        private readonly SemaphoreSlim _vstestBuildLock = new(1, 1);
        private readonly HashSet<string> _builtVSTestFrameworks = [with(StringComparer.OrdinalIgnoreCase)];

        public string MTPProjectPath => GetAssetPath(AssetId);

        public string VSTestProjectPath => Path.Combine(GetAssetPath(AssetId), "vstest");

        public override (string ID, string Name, string Code) GetAssetsToGenerate()
            => (AssetId, MTPAssetName,
                SourceCode
                .PatchTargetFrameworks(TargetFrameworks.All)
                .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion)
                .PatchCodeWithReplace("$MicrosoftNETTestSdkVersion$", MicrosoftNETTestSdkVersion));

        // Pre-builds the VSTest project for the given TFM exactly once per TFM. Callers can
        // then invoke `dotnet test ... --no-build --no-restore` to avoid having every test
        // method redo the build, which is what produces the
        // `GenerateRuntimeConfigurationFiles` file-in-use races on shared build outputs.
        public async Task EnsureVSTestProjectBuiltAsync(string targetFramework, CancellationToken cancellationToken)
        {
            await _vstestBuildLock.WaitAsync(cancellationToken);
            try
            {
                if (_builtVSTestFrameworks.Contains(targetFramework))
                {
                    return;
                }

                await DotnetCli.RunAsync(
                    $"build -c Release {VSTestProjectPath} --framework {targetFramework}",
                    workingDirectory: VSTestProjectPath,
                    cancellationToken: cancellationToken);

                _builtVSTestFrameworks.Add(targetFramework);
            }
            finally
            {
                _vstestBuildLock.Release();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _vstestBuildLock.Dispose();
            }

            base.Dispose(disposing);
        }

        private const string SourceCode = """
#file TelemetryMTPProject.csproj
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
    <LangVersion>Preview</LangVersion>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="MSTest.TestAdapter" Version="$MSTestVersion$" />
    <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
  </ItemGroup>

  <ItemGroup>
    <Compile Remove="vstest/**" />
  </ItemGroup>

</Project>

#file UnitTest1.cs
using System;
using System.Collections;

using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public class UnitTest1
{
    [TestMethod]
    public void PassingTest()
    {
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void DataDrivenTest(int value)
    {
        Assert.IsTrue(value > 0);
    }

    [TestMethod]
    [Timeout(30000)]
    public void TestWithTimeout()
    {
    }

    [TestMethod]
    public void NonGenericCountAssertions()
    {
        IEnumerable populated = new ArrayList { 1 };
        IEnumerable empty = new ArrayList();

        Assert.HasCount(1, populated);
        Assert.IsEmpty(empty);

        try
        {
            Assert.HasCount(0, (IEnumerable)null!);
            throw new InvalidOperationException("Assert.HasCount should reject a null collection.");
        }
        catch (ArgumentNullException ex) when (ex.ParamName == "source")
        {
        }

        try
        {
            Assert.IsEmpty((IEnumerable)null!);
            throw new InvalidOperationException("Assert.IsEmpty should reject a null collection.");
        }
        catch (ArgumentNullException ex) when (ex.ParamName == "source")
        {
        }
    }
}

#file vstest/TelemetryVSTestProject.csproj
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
    <LangVersion>Preview</LangVersion>
    <IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="$MicrosoftNETTestSdkVersion$" />
    <PackageReference Include="MSTest.TestAdapter" Version="$MSTestVersion$" />
    <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
  </ItemGroup>

</Project>

#file vstest/global.json
{
  "test": {
    "runner": "VSTest"
  }
}

#file vstest/UnitTest1.cs
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public class UnitTest1
{
    [TestMethod]
    public void PassingTest()
    {
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void DataDrivenTest(int value)
    {
        Assert.IsTrue(value > 0);
    }

    [TestMethod]
    [Timeout(30000)]
    public void TestWithTimeout()
    {
    }
}
""";
    }

    public TestContext TestContext { get; set; }
}
