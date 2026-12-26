// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Xml.Linq;

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

// Most runs write reports into the shared asset output, while clone tests copy that whole folder.
// Writers share the lock; cloners take it exclusively.
[TestClass]
[ResourceLock(AssetOutputLock, Mode = ResourceAccessMode.Read)]
public class TrxTests : AcceptanceTestBase<TrxTests.TestAssetFixture>
{
    private const string AssetOutputLock = "TrxTestsAssetOutput";

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenReportTrxIsNotSpecified_TrxReportIsNotGenerated(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);

        string outputPattern = """
  Out of process file artifacts produced: \d+
    - .+?\.trx
""";
        testHostResult.AssertOutputDoesNotMatchRegex(outputPattern);
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenReportTrxIsSpecified_TrxReportIsGeneratedInDefaultLocation(string tfm)
    {
        string testResultsPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, "TestResults");
        string trxPathPattern = Path.Combine(testResultsPath, ".*.trx").Replace(@"\", @"\\");

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--report-trx", cancellationToken: TestContext.CancellationToken);

        // number of test is the third param because we have two different test code with different number of tests.
        await AssertTrxReportWasGeneratedAsync(testHostResult, trxPathPattern, 1);
    }

    public static IEnumerable<(string TargetFramework, string ControllerOptions, int ProcessCount)> TrxModeDefaultsData =>
        TargetFrameworks.All.SelectMany(tfm => new[]
        {
            (tfm, string.Empty, 1),
            (tfm, "--hangdump", 2),
        });

    [DynamicData(nameof(TrxModeDefaultsData))]
    [TestMethod]
    [ResourceLock(AssetOutputLock)]
    public async Task Trx_CommandLineOptionDefault_IsPassiveAndExplicitValueWins(string tfm, string controllerOptions, int processCount)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        using TempDirectory clone = new();
        testHost = await CloneTestHostAsync(testHost, clone, TestAssetFixture.AssetName);
        string configFile = Path.Combine(testHost.DirectoryName, $"{TestAssetFixture.AssetName}.testconfig.json");
        await File.WriteAllTextAsync(
            configFile,
            """
            {
              "commandLineOptionDefaults": {
                "report-trx-filename": "configured-{asm}.trx",
                "trx-mode": "in-process"
              }
            }
            """,
            TestContext.CancellationToken);

        TestHostResult testHostResult = await testHost.ExecuteAsync(
            controllerOptions,
            new() { ["TRACE_TRX_STARTUP"] = "1" },
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);
        Assert.HasCount(processCount, Regex.Matches(testHostResult.StandardOutput, @"TRX startup pid: (\d+)"), testHostResult.StandardOutput);
        testHostResult.AssertOutputDoesNotContain("Out of process file artifacts produced:");
        Assert.IsEmpty(Directory.GetFiles(testHost.DirectoryName, "configured-*.trx", SearchOption.AllDirectories));

        string defaultResultsPath = Path.Combine(testHost.DirectoryName, "default-results");
        testHostResult = await testHost.ExecuteAsync(
            $"--report-trx --results-directory \"{defaultResultsPath}\" {controllerOptions}",
            new() { ["TRACE_TRX_STARTUP"] = "1" },
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);
        Assert.HasCount(processCount, Regex.Matches(testHostResult.StandardOutput, @"TRX startup pid: (\d+)"), testHostResult.StandardOutput);
        testHostResult.AssertOutputDoesNotContain("Out of process file artifacts produced:");
        Assert.IsTrue(File.Exists(Path.Combine(defaultResultsPath, $"configured-{TestAssetFixture.AssetName}.trx")));

        string explicitResultsPath = Path.Combine(testHost.DirectoryName, "explicit-results");
        testHostResult = await testHost.ExecuteAsync(
            $"--report-trx --report-trx-filename explicit.trx --trx-mode out-of-process --results-directory \"{explicitResultsPath}\" {controllerOptions}",
            new() { ["TRACE_TRX_STARTUP"] = "1" },
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);
        Assert.HasCount(2, Regex.Matches(testHostResult.StandardOutput, @"TRX startup pid: (\d+)"), testHostResult.StandardOutput);
        testHostResult.AssertOutputContains("Out of process file artifacts produced:");
        Assert.IsTrue(File.Exists(Path.Combine(explicitResultsPath, "explicit.trx")));
        Assert.IsFalse(File.Exists(Path.Combine(explicitResultsPath, $"configured-{TestAssetFixture.AssetName}.trx")));
    }

    public static IEnumerable<(string TargetFramework, string Options, int ProcessCount, bool ControllerReportsTrx)> TrxModeData =>
        TargetFrameworks.All.SelectMany(tfm => new[]
        {
            (tfm, string.Empty, 2, true),
            (tfm, "--trx-mode:in-process", 1, false),
            (tfm, "--trx-mode out-of-process", 2, true),
            (tfm, "--trx-mode=in-process --hangdump", 2, false),
        });

    public static IEnumerable<(string TargetFramework, string Tool)> TrxToolDefaultData =>
        TargetFrameworks.All.SelectMany(tfm => new[] { (tfm, "merge-trx"), (tfm, "ms-trxcompare") });

    [TestMethod]
    [DynamicData(nameof(TrxToolDefaultData))]
    [ResourceLock(AssetOutputLock)]
    public async Task Trx_ToolsAcceptPassiveModeDefault(string tfm, string tool)
    {
        var originalHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        using TempDirectory clone = new();
        TestInfrastructure.TestHost testHost = await CloneTestHostAsync(originalHost, clone, TestAssetFixture.AssetName);
        await File.WriteAllTextAsync(
            Path.Combine(testHost.DirectoryName, $"{TestAssetFixture.AssetName}.testconfig.json"),
            """
            {
              "commandLineOptionDefaults": {
                "trx-mode": "in-process"
              }
            }
            """,
            TestContext.CancellationToken);
        string first = Path.Combine(clone.Path, "first.trx");
        string second = Path.Combine(clone.Path, "second.trx");
        foreach (string reportPath in new[] { first, second })
        {
            TestHostResult run = await testHost.ExecuteAsync(
                $"--report-trx --report-trx-filename \"{reportPath}\"",
                cancellationToken: TestContext.CancellationToken);
            run.AssertExitCodeIs(ExitCode.Success);
        }

        string merged = Path.Combine(clone.Path, "merged.trx");
        string arguments = tool == "merge-trx"
            ? $"--input \"{first}\" \"{second}\" --output-trx \"{merged}\""
            : $"--baseline-trx \"{first}\" --trx-to-compare \"{first}\"";
        TestHostResult result = await testHost.ExecuteAsync(arguments, cancellationToken: TestContext.CancellationToken, toolName: tool);

        result.AssertExitCodeIs(ExitCode.Success);
        if (tool == "merge-trx")
        {
            var report = XDocument.Load(merged);
            XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
            Assert.AreEqual("2", report.Descendants(ns + "Counters").Single().Attribute("total")?.Value);
            Assert.HasCount(2, report.Descendants(ns + "UnitTestResult"));
        }
        else
        {
            Assert.Contains(
                """
                --- Comparing TRX files ---
                Comparison check succeeded!
                """.ReplaceLineEndings(),
                result.StandardOutput.ReplaceLineEndings());
        }
    }

    [DynamicData(nameof(TrxModeData))]
    [TestMethod]
    public async Task Trx_ModeControlsProcessIsolationAndReportGeneration(string tfm, string options, int processCount, bool controllerReportsTrx)
    {
        string fileName = Guid.NewGuid().ToString("N");
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--report-trx --report-trx-filename {fileName}.trx {options}",
            new() { ["TRACE_TRX_STARTUP"] = "1" },
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);
        MatchCollection startups = Regex.Matches(testHostResult.StandardOutput, @"TRX startup pid: (\d+)");
        Assert.HasCount(processCount, startups, testHostResult.StandardOutput);
        Assert.HasCount(processCount, startups.Select(match => match.Groups[1].Value).Distinct().ToArray(), testHostResult.StandardOutput);
        Assert.AreEqual(controllerReportsTrx, testHostResult.StandardOutput.Contains("Out of process file artifacts produced:", StringComparison.Ordinal), testHostResult.StandardOutput);

        string[] trxFiles = Directory.GetFiles(testHost.DirectoryName, $"{fileName}.trx", SearchOption.AllDirectories);
        Assert.HasCount(1, trxFiles, $"Expected exactly one trx file but found {trxFiles.Length}: {string.Join(", ", trxFiles)}");
        var trx = XDocument.Load(trxFiles[0]);
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        XElement result = trx.Descendants(ns + "UnitTestResult").Single();
        XElement definition = trx.Descendants(ns + "UnitTest").Single();
        Assert.AreEqual("Test", result.Attribute("testName")?.Value);
        Assert.AreEqual("Passed", result.Attribute("outcome")?.Value);
        Assert.AreEqual(definition.Attribute("id")?.Value, result.Attribute("testId")?.Value);
        XElement counters = trx.Descendants(ns + "Counters").Single();
        Assert.AreEqual("1", counters.Attribute("total")?.Value);
        Assert.AreEqual("1", counters.Attribute("passed")?.Value);
    }

    public static IEnumerable<(string TargetFramework, string ControllerOptions)> RelativeResultsDirectoryData =>
        TargetFrameworks.All.Select(tfm => (tfm, string.Empty))
            .Concat(TargetFrameworks.Net.Select(tfm => (tfm, "--crashdump --hangdump --hangdump-timeout 48m")));

    [TestMethod]
    [DynamicData(nameof(RelativeResultsDirectoryData))]
    [ResourceLock(AssetOutputLock)]
    public async Task Trx_WhenRelativeResultsDirectoryAndTestChangesCurrentDirectory_TemporaryDirectoryCanBeDeleted(string tfm, string controllerOptions)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        using TempDirectory clone = new();
        testHost = await CloneTestHostAsync(testHost, clone, TestAssetFixture.AssetName);
        string testRoot = Path.Combine(clone.Path, "test-owned");

        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--results-directory .{Path.DirectorySeparatorChar} --report-trx --report-trx-filename result.trx {controllerOptions}",
            new() { ["CHANGE_CURRENT_DIRECTORY"] = testRoot },
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);
        testHostResult.AssertOutputContains("Out of process file artifacts produced:");
        testHostResult.AssertOutputContains($"TRX sidecar directory: {clone.Path}");
        Assert.IsFalse(Directory.Exists(testRoot), testHostResult.ToString());
        Assert.IsEmpty(Directory.GetFiles(clone.Path, "trx-stream-*.bin", SearchOption.AllDirectories));

        var trxDocument = XDocument.Load(Path.Combine(clone.Path, "result.trx"));
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        XElement counters = trxDocument.Descendants(ns + "Counters").Single();
        Assert.AreEqual("2", counters.Attribute("total")?.Value, trxDocument.ToString());
        Assert.AreEqual("2", counters.Attribute("passed")?.Value, trxDocument.ToString());
        Assert.AreEqual("Completed", trxDocument.Descendants(ns + "ResultSummary").Single().Attribute("outcome")?.Value);
        Assert.AreEqual(
            "CleanupAfterChangedDirectory,ResultDuringChangedDirectory",
            string.Join(",", trxDocument.Descendants(ns + "UnitTestResult").Select(result => result.Attribute("testName")!.Value).OrderBy(name => name, StringComparer.Ordinal)));
    }

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.NetForDynamicData), typeof(TargetFrameworks))]
    [ResourceLock(AssetOutputLock)]
    public async Task Trx_WhenRelativeResultsDirectoryAndTestCrashesAfterChangingCurrentDirectory_RecoversCompletedResult(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        using TempDirectory clone = new();
        testHost = await CloneTestHostAsync(testHost, clone, TestAssetFixture.AssetName);
        string testRoot = Path.Combine(clone.Path, "test-owned");

        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--results-directory .{Path.DirectorySeparatorChar} --report-trx --report-trx-filename result.trx",
            new() { ["CHANGE_CURRENT_DIRECTORY"] = testRoot, ["CRASH_AFTER_CWD_CHANGE"] = "1" },
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.TestHostProcessExitedNonGracefully);
        testHostResult.AssertOutputContains($"TRX sidecar directory: {clone.Path}");
        Assert.IsFalse(Directory.Exists(testRoot), testHostResult.ToString());
        Assert.IsEmpty(Directory.GetFiles(clone.Path, "trx-stream-*.bin", SearchOption.AllDirectories));

        var trxDocument = XDocument.Load(Path.Combine(clone.Path, "result.trx"));
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        Assert.AreEqual("Failed", trxDocument.Descendants(ns + "ResultSummary").Single().Attribute("outcome")?.Value);
        XElement counters = trxDocument.Descendants(ns + "Counters").Single();
        Assert.AreEqual("1", counters.Attribute("total")?.Value, trxDocument.ToString());
        Assert.AreEqual("1", counters.Attribute("passed")?.Value, trxDocument.ToString());
        XElement result = Assert.ContainsSingle(trxDocument.Descendants(ns + "UnitTestResult"));
        Assert.AreEqual("ResultDuringChangedDirectory", result.Attribute("testName")?.Value);
        Assert.AreEqual("Passed", result.Attribute("outcome")?.Value);
    }

    [DynamicData(nameof(TargetFrameworks.NetForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenOutOfProcessReportHasNoSelectedTests_LifetimeHandshakeCompletes(string tfm)
    {
        string fileName = $"{Guid.NewGuid():N}.trx";
        string testResultsPath = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"));
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);

        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--filter-uid 2 --ignore-exit-code 8 --report-trx --report-trx-filename {fileName} --results-directory \"{testResultsPath}\"",
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);
        testHostResult.AssertOutputDoesNotContain("The operation has timed out.");
        testHostResult.AssertOutputContainsSummary(failed: 0, passed: 0, skipped: 0);

        string[] trxFiles = Directory.GetFiles(testResultsPath, fileName, SearchOption.AllDirectories);
        Assert.HasCount(1, trxFiles, $"Expected exactly one trx file but found {trxFiles.Length}: {string.Join(", ", trxFiles)}");

        var trxDocument = XDocument.Parse(File.ReadAllText(trxFiles[0]));
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        XElement counters = trxDocument.Descendants(ns + "Counters").Single();
        Assert.AreEqual("0", counters.Attribute("total")?.Value, trxDocument.ToString());
        Assert.AreEqual("0", counters.Attribute("executed")?.Value, trxDocument.ToString());
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenReportTrxAndResultsDirectoryAreSpecifiedWithArtifact_ArtifactIsCopiedUnderRelativeResultsDirectory(string tfm)
    {
        string fileName = Guid.NewGuid().ToString("N");
        string testResultsPath = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"));
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--report-trx --report-trx-filename {fileName}.trx --results-directory \"{testResultsPath}\"",
            new() { ["WITH_ARTIFACT"] = $"{Guid.NewGuid():N}.txt" },
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);

        string[] trxFiles = Directory.GetFiles(testResultsPath, $"{fileName}.trx", SearchOption.AllDirectories);
        Assert.HasCount(1, trxFiles, $"Expected exactly one trx file but found {trxFiles.Length}: {string.Join(", ", trxFiles)}");

        var trxDocument = XDocument.Parse(File.ReadAllText(trxFiles[0]));
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        XElement unitTestResult = trxDocument.Descendants(ns + "UnitTestResult").Single();
        string relativeResultsDirectory = unitTestResult.Attribute("relativeResultsDirectory")!.Value;
        string resultFilePath = unitTestResult.Descendants(ns + "ResultFile").Single().Attribute("path")!.Value;
        string runDeploymentRoot = trxDocument.Descendants(ns + "Deployment").Single().Attribute("runDeploymentRoot")!.Value;
        string normalizedResultFilePath = resultFilePath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

        string copiedArtifactPath = Path.Combine(testResultsPath, runDeploymentRoot, "In", relativeResultsDirectory, normalizedResultFilePath);
        Assert.IsTrue(File.Exists(copiedArtifactPath), $"Expected copied artifact at '{copiedArtifactPath}' but it was not found.");

        string legacyArtifactPath = Path.Combine(testResultsPath, runDeploymentRoot, "In", normalizedResultFilePath);
        Assert.IsFalse(File.Exists(legacyArtifactPath), $"Artifact was copied to legacy path '{legacyArtifactPath}'.");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenArtifactDestinationExceedsWindowsMaxPath_ArtifactIsStillCopied(string tfm)
    {
        // The per-test attachment layout appends '<runDeploymentRoot>/In/<executionId>/<machineName>/'
        // to the results directory, which adds roughly 100 characters. Pad the results directory so the
        // attachment lands beyond the Windows MAX_PATH limit while the TRX file itself (results
        // directory + a 36 character name) stays comfortably below it. On .NET Framework the copy used
        // to fail there with a DirectoryNotFoundException that was swallowed into a warning, so the
        // ResultFile silently disappeared from the report while the run still reported success.
        // See https://github.com/microsoft/testfx/issues/10312.
        const int PaddedResultsDirectoryLength = 180;
        string fileName = Guid.NewGuid().ToString("N");

        // The padded segment carries a unique prefix, and the artifact file name is unique per run:
        // acceptance tests use method-level parallelism, so a fixed results directory would race the
        // TFM cases against each other, and a fixed artifact name would race this test against the
        // other WITH_ARTIFACT test for the same TFM (they share the test host's output folder).
        string uniqueSegment = Guid.NewGuid().ToString("N");
        int paddingLength = Math.Max(1, PaddedResultsDirectoryLength - AssetFixture.TargetAssetPath.Length - 1 - uniqueSegment.Length);
        string testResultsPath = Path.Combine(AssetFixture.TargetAssetPath, uniqueSegment + new string('p', paddingLength));
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--report-trx --report-trx-filename {fileName}.trx --results-directory \"{testResultsPath}\"",
            new() { ["WITH_ARTIFACT"] = $"{Guid.NewGuid():N}.txt" },
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);
        testHostResult.AssertOutputDoesNotContain("The attachment will be skipped.");

        string[] trxFiles = Directory.GetFiles(testResultsPath, $"{fileName}.trx", SearchOption.AllDirectories);
        Assert.HasCount(1, trxFiles, $"Expected exactly one trx file but found {trxFiles.Length}: {string.Join(", ", trxFiles)}");

        var trxDocument = XDocument.Parse(File.ReadAllText(trxFiles[0]));
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        XElement unitTestResult = trxDocument.Descendants(ns + "UnitTestResult").Single();
        string relativeResultsDirectory = unitTestResult.Attribute("relativeResultsDirectory")!.Value;
        string resultFilePath = unitTestResult.Descendants(ns + "ResultFile").Single().Attribute("path")!.Value;
        string runDeploymentRoot = trxDocument.Descendants(ns + "Deployment").Single().Attribute("runDeploymentRoot")!.Value;
        string normalizedResultFilePath = resultFilePath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

        string copiedArtifactPath = Path.Combine(testResultsPath, runDeploymentRoot, "In", relativeResultsDirectory, normalizedResultFilePath);
        Assert.IsGreaterThan(260, copiedArtifactPath.Length, $"Expected the artifact destination to exceed MAX_PATH but it was {copiedArtifactPath.Length} characters: '{copiedArtifactPath}'.");
        Assert.IsTrue(File.Exists(copiedArtifactPath), $"Expected copied artifact at '{copiedArtifactPath}' but it was not found.");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenPerTestArtifactCannotBeCopied_WarningIsSurfacedAndResultFileIsSkipped(string tfm)
    {
        string fileName = Guid.NewGuid().ToString("N");
        string testResultsPath = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"));
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--report-trx --report-trx-filename {fileName}.trx --results-directory \"{testResultsPath}\"",
            new() { ["WITH_MISSING_ARTIFACT"] = "1" },
            cancellationToken: TestContext.CancellationToken);

        // Losing an attachment is not a run failure, but it must not be silent either: the warning has
        // to reach the console and not only the RunInfos section of the generated TRX.
        testHostResult.AssertExitCodeIs(ExitCode.Success);
        testHostResult.AssertOutputContains("missing-test-artifact.txt");
        testHostResult.AssertOutputContains("The attachment will be skipped.");

        string[] trxFiles = Directory.GetFiles(testResultsPath, $"{fileName}.trx", SearchOption.AllDirectories);
        Assert.HasCount(1, trxFiles, $"Expected exactly one trx file but found {trxFiles.Length}: {string.Join(", ", trxFiles)}");

        var trxDocument = XDocument.Parse(File.ReadAllText(trxFiles[0]));
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        Assert.IsEmpty(
            trxDocument.Descendants(ns + "ResultFile"),
            $"Expected no ResultFile element because the attachment could not be copied. TRX was:{Environment.NewLine}{trxDocument}");

        XElement warningRunInfo = trxDocument.Descendants(ns + "RunInfo").Single(runInfo => runInfo.Attribute("outcome")?.Value == "Warning");
        Assert.Contains("missing-test-artifact.txt", warningRunInfo.Value);
    }

    [DynamicData(nameof(TargetFrameworks.NetForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenTestHostCrash_ErrorIsDisplayedInsideTheTrx(string tfm)
    {
        // Plain --report-trx (no --crashdump, no other extension) is controller-backed by default on
        // this platform, so it alone is enough to recover a failed-run TRX when the test host crashes.
        string fileName = Guid.NewGuid().ToString("N");
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--report-trx --report-trx-filename {fileName}.trx",
            new() { ["CRASHPROCESS"] = "1" }, cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.TestHostProcessExitedNonGracefully);

        string[] trxFiles = Directory.GetFiles(testHost.DirectoryName, $"{fileName}.trx", SearchOption.AllDirectories);
        Assert.HasCount(1, trxFiles, $"Expected exactly one trx file but found {trxFiles.Length}: {string.Join(", ", trxFiles)}");
        string trxFile = trxFiles[0];
        string trxContent = File.ReadAllText(trxFile);
        Assert.IsTrue(Regex.IsMatch(trxContent, @"Test host process pid: .* crashed\."), trxContent);
        Assert.Contains("""<ResultSummary outcome="Failed">""", trxContent, trxContent);
    }

    [DynamicData(nameof(TargetFrameworks.NetForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenTestHostExitsWithAbortCodeWithoutCompletion_RecoversCompletedResults(string tfm)
    {
        string fileName = $"{Guid.NewGuid():N}.trx";
        string testResultsPath = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"));
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);

        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--report-trx --report-trx-filename {fileName} --results-directory \"{testResultsPath}\"",
            new() { ["EXIT_WITHOUT_COMPLETION_RESULTS_DIRECTORY"] = testResultsPath, ["TESTINGPLATFORM_UI_LANGUAGE"] = "en-US" },
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.TestHostProcessExitedNonGracefully);
        testHostResult.AssertOutputContains("Test application process didn't exit gracefully, exit code is '3'");
        testHostResult.AssertOutputContains("Test session was aborted; recovered 1 test result(s)");
        testHostResult.AssertOutputDoesNotContain("Test run summary: Passed!");

        string[] trxFiles = Directory.GetFiles(testResultsPath, fileName, SearchOption.AllDirectories);
        Assert.HasCount(1, trxFiles, $"Expected exactly one trx file but found {trxFiles.Length}: {string.Join(", ", trxFiles)}");
        string trxContent = File.ReadAllText(trxFiles[0]);
        Assert.Contains("was terminated because the test session was aborted", trxContent, trxContent);
        var trxDocument = XDocument.Parse(trxContent);
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        XElement summary = Assert.ContainsSingle(trxDocument.Descendants(ns + "ResultSummary"));
        Assert.AreEqual("Failed", (string?)summary.Attribute("outcome"), trxContent);
        XElement recoveredResult = Assert.ContainsSingle(trxDocument.Descendants(ns + "UnitTestResult"));
        Assert.AreEqual("Test", (string?)recoveredResult.Attribute("testName"), trxContent);
        Assert.AreEqual("Passed", (string?)recoveredResult.Attribute("outcome"), trxContent);
    }

    [DynamicData(nameof(TargetFrameworks.NetForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenTestHostCrash_RunningUnderDotnetTest_ErrorIsDisplayedInsideTheTrx(string tfm)
    {
        string fileName = Guid.NewGuid().ToString("N");
        string testResultsPath = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"));

        DotnetMuxerResult result = await DotnetCli.RunAsync(
            $"test --project \"{AssetFixture.TargetAssetPath}\" --no-build -c Release -f {tfm} --report-trx --report-trx-filename {fileName}.trx --results-directory \"{testResultsPath}\"",
            workingDirectory: AssetFixture.TargetAssetPath,
            environmentVariables: new() { ["CRASHPROCESS"] = "1" },
            failIfReturnValueIsNotZero: false,
            cancellationToken: TestContext.CancellationToken);

        result.AssertExitCodeIs(ExitCode.TestHostProcessExitedNonGracefully);

        string[] trxFiles = Directory.GetFiles(testResultsPath, $"{fileName}.trx", SearchOption.AllDirectories);
        Assert.HasCount(1, trxFiles, $"Expected exactly one trx file but found {trxFiles.Length}: {string.Join(", ", trxFiles)}");
        string trxFile = trxFiles[0];
        string trxContent = File.ReadAllText(trxFile);
        Assert.Contains("""<ResultSummary outcome="Failed">""", trxContent, trxContent);
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenReportTrxIsSpecifiedWithFullPath_TrxReportIsGeneratedAtThatPath(string tfm)
    {
        string testResultsPath = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"), "Release", tfm, "TestResults");
        string fileName = $"{Guid.NewGuid():N}.trx";
        string fullPath = Path.Combine(testResultsPath, fileName);

        Assert.IsFalse(Directory.Exists(testResultsPath));

        try
        {
            var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
            TestHostResult testHostResult = await testHost.ExecuteAsync($"--report-trx --report-trx-filename \"{fullPath}\"", cancellationToken: TestContext.CancellationToken);

            testHostResult.AssertExitCodeIs(ExitCode.Success);
            Assert.IsTrue(File.Exists(fullPath), $"Expected TRX report at '{fullPath}' but it was not found.");
        }
        finally
        {
            if (Directory.Exists(testResultsPath))
            {
                Directory.Delete(testResultsPath, recursive: true);
            }
        }
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenReportTrxIsSpecifiedWithRelativePath_TrxReportIsGeneratedUnderResultsDirectory(string tfm)
    {
        string fileName = $"{Guid.NewGuid():N}.trx";
        string relativePath = Path.Combine("nested", "sub", fileName);

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync($"--report-trx --report-trx-filename {relativePath}", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);

        string[] trxFiles = Directory.GetFiles(testHost.DirectoryName, fileName, SearchOption.AllDirectories);
        Assert.HasCount(1, trxFiles, $"Expected exactly one trx file but found {trxFiles.Length}: {string.Join(", ", trxFiles)}");
        Assert.Contains(Path.Combine("nested", "sub", fileName), trxFiles[0]);
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenReportTrxIsSpecifiedWithRelativeParentTraversal_ErrorIsDisplayed(string tfm)
    {
        string relativePath = Path.Combine("nested", "..", $"{Guid.NewGuid():N}.trx");

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync($"--report-trx --report-trx-filename {relativePath}", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        testHostResult.AssertOutputContains("'--report-trx-filename' relative paths must stay under the test results directory");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenReportTrxIsNotSpecifiedAndReportTrxPathIsSpecified_ErrorIsDisplayed(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--report-trx-filename report.trx", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        testHostResult.AssertOutputContains("Error: '--report-trx-filename' requires '--report-trx' to be enabled");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenReportTrxIsSpecifiedAndReportTrxPathIsSpecified_Overwritten(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        string reportFileName = $"report-{tfm}.trx";
        TestHostResult testHostResult = await testHost.ExecuteAsync($"--report-trx --report-trx-filename {reportFileName}", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);
        string warningMessage = $"Warning: Trx file '{Path.Combine(testHost.DirectoryName, "TestResults", reportFileName)}' already exists and will be overwritten.";
        testHostResult.AssertOutputDoesNotContain(warningMessage);

        testHostResult = await testHost.ExecuteAsync($"--report-trx --report-trx-filename {reportFileName}", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);
        testHostResult.AssertOutputContains(warningMessage);
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Trx_WhenReportTrxIsSpecifiedAndListTestsIsSpecified_ErrorIsDisplayed(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--report-trx --list-tests", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        testHostResult.AssertOutputContains("Error: '--report-trx' cannot be enabled when using '--list-tests'");
    }

    private async Task AssertTrxReportWasGeneratedAsync(TestHostResult testHostResult, string trxPathPattern, int numberOfTests)
    {
        testHostResult.AssertExitCodeIs(ExitCode.Success);

        // Plain --report-trx is controller-backed by default on this platform: the TRX artifact is
        // reported by the surviving controller process, not the test host, hence "Out of process".
        string outputPattern = $"""
  Out of process file artifacts produced: 1
    - {trxPathPattern}
""";
        testHostResult.AssertOutputMatchesRegex(outputPattern);

        Match match = Regex.Match(testHostResult.StandardOutput, trxPathPattern);
        Assert.IsTrue(match.Success);

        string trxContentsPattern = $"""
\s*<ResultSummary outcome="Completed">
\s*<Counters total="{numberOfTests}" executed="{numberOfTests}" passed="{numberOfTests}" failed="0" error="0" timeout="0" aborted="0" inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="0" disconnected="0" warning="0" completed="0" inProgress="0" pending="0" />
\s*</ResultSummary>
""";
        Assert.IsTrue(await CheckTrxContentsMatchAsync(match.Value, trxContentsPattern), $"Output of the test host is:\n{testHostResult}");
    }

    private static async Task<bool> CheckTrxContentsMatchAsync(string path, string pattern)
    {
        using StreamReader reader = new(path);
        return Regex.IsMatch(await reader.ReadToEndAsync(), pattern);
    }

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        public const string AssetName = "TrxTest";

        private const string TestCode = """
#file TrxTest.csproj
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
        <ImplicitUsings>enable</ImplicitUsings>
        <Nullable>enable</Nullable>
        <OutputType>Exe</OutputType>
        <IsTestingPlatformApplication>true</IsTestingPlatformApplication>
        <GenerateTestingPlatformEntryPoint>false</GenerateTestingPlatformEntryPoint>
        <LangVersion>preview</LangVersion>
    </PropertyGroup>
    <ItemGroup>
        <PackageReference Include="Microsoft.Testing.Extensions.CrashDump" Version="$MicrosoftTestingPlatformVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.HangDump" Version="$MicrosoftTestingPlatformVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="$MicrosoftTestingPlatformVersion$" />
    </ItemGroup>
</Project>

#file Program.cs
using Microsoft.Testing.Extensions;
using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.Services;

public class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("TRACE_TRX_STARTUP") == "1")
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            Console.WriteLine($"TRX startup pid: {process.Id}");
        }

        ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
        builder.RegisterTestFramework(
            sp => new TestFrameworkCapabilities(new TrxReportCapability()),
            (_,__) => new DummyTestFramework());
        builder.AddCrashDumpProvider();
        builder.AddHangDumpProvider();
        builder.AddTrxReportProvider();
        using ITestApplication app = await builder.BuildAsync();
        return await app.RunAsync();
    }
}

public class TrxReportCapability : ITrxReportCapability
{
    bool ITrxReportCapability.IsSupported { get; } = true;
    void ITrxReportCapability.Enable()
    {
    }
}

public class DummyTestFramework : ITestFramework, IDataProducer
{
    public string Uid => nameof(DummyTestFramework);

    public string Version => "2.0.0";

    public string DisplayName => nameof(DummyTestFramework);

    public string Description => nameof(DummyTestFramework);

    public Type[] DataTypesProduced => new[] { typeof(TestNodeUpdateMessage) };

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context)
        => Task.FromResult(new CreateTestSessionResult() { IsSuccess = true });

    public Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context)
        => Task.FromResult(new CloseTestSessionResult() { IsSuccess = true });

    public async Task ExecuteRequestAsync(ExecuteRequestContext context)
    {
        if (Environment.GetEnvironmentVariable("CRASHPROCESS") == "1")
        {
            Environment.FailFast("CRASHPROCESS");
        }

        TestExecutionRequest request = (TestExecutionRequest)context.Request;
        if (request.Filter is TestNodeUidListFilter uidFilter &&
            !uidFilter.TestNodeUids.Any(nodeUid => nodeUid.Value == "0"))
        {
            context.Complete();
            return;
        }

        if (Environment.GetEnvironmentVariable("CHANGE_CURRENT_DIRECTORY") is { } testRoot)
        {
            string startupDirectory = Directory.GetCurrentDirectory();
            string temporaryDirectory = Path.Combine(testRoot, "spawn");
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                Directory.SetCurrentDirectory(temporaryDirectory);
                await PublishPassedTestAsync(context, "ResultDuringChangedDirectory");

                // Wait for an actual flushed result, not a delay: cleanup must run while the
                // streaming writer still owns its handle, and crash recovery needs durable data.
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                while (true)
                {
                    string[] sidecars = Directory.GetFiles(startupDirectory, "trx-stream-*.bin")
                        .Concat(Directory.GetFiles(temporaryDirectory, "trx-stream-*.bin")).ToArray();
                    if (sidecars.Any(path => new FileInfo(path).Length > 0))
                    {
                        Console.WriteLine($"TRX sidecar directory: {Path.GetDirectoryName(sidecars.Single())}");
                        break;
                    }

                    await Task.Delay(10, timeout.Token);
                }
            }
            finally
            {
                Directory.SetCurrentDirectory(startupDirectory);
                Directory.Delete(testRoot, recursive: true);
            }

            if (Environment.GetEnvironmentVariable("CRASH_AFTER_CWD_CHANGE") == "1")
            {
                Environment.FailFast("CRASH_AFTER_CWD_CHANGE");
            }

            await PublishPassedTestAsync(context, "CleanupAfterChangedDirectory");
            context.Complete();
            return;
        }

        var testMethodIdentifier = new TestMethodIdentifierProperty(string.Empty, string.Empty, "DummyClassName", "Test", 0, Array.Empty<string>(), string.Empty);
        PropertyBag properties = new(PassedTestNodeStateProperty.CachedInstance, testMethodIdentifier);
        // WITH_ARTIFACT carries the file name rather than a flag: the working directory is the test
        // host's own output folder, which is shared by every test method using this asset for a given
        // target framework, so a fixed name would have concurrent hosts writing and copying the same
        // file under method-level parallelism.
        if (Environment.GetEnvironmentVariable("WITH_ARTIFACT") is { Length: > 0 } artifactFileName)
        {
            string artifactPath = Path.Combine(Directory.GetCurrentDirectory(), artifactFileName);
            File.WriteAllText(artifactPath, "artifact");
            properties.Add(new FileArtifactProperty(new FileInfo(artifactPath), "TestMethod", "description"));
        }

        if (Environment.GetEnvironmentVariable("WITH_MISSING_ARTIFACT") == "1")
        {
            // Deliberately never created so that the TRX attachment copy fails with an IOException.
            string missingArtifactPath = Path.Combine(Directory.GetCurrentDirectory(), "missing-test-artifact.txt");
            properties.Add(new FileArtifactProperty(new FileInfo(missingArtifactPath), "TestMethod", "description"));
        }

        await context.MessageBus.PublishAsync(this, new TestNodeUpdateMessage(context.Request.Session.SessionUid,
            new TestNode() { Uid = "0", DisplayName = "Test", Properties = properties }));
        if (Environment.GetEnvironmentVariable("EXIT_WITHOUT_COMPLETION_RESULTS_DIRECTORY") is { } resultsDirectory)
        {
            // Publishing enqueues the result. Wait until the TRX writer has flushed it before
            // exiting with the abort code, deliberately bypassing the completion handshake.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            while (!Directory.Exists(resultsDirectory)
                || !Directory.EnumerateFiles(resultsDirectory, "trx-stream-*.bin").Any(path => new FileInfo(path).Length > 0))
            {
                await Task.Delay(10, timeout.Token);
            }

            Environment.Exit(3);
        }

        context.Complete();
    }

    private async Task PublishPassedTestAsync(ExecuteRequestContext context, string name)
    {
        var identifier = new TestMethodIdentifierProperty(string.Empty, string.Empty, "DummyClassName", name, 0, Array.Empty<string>(), string.Empty);
        await context.MessageBus.PublishAsync(this, new TestNodeUpdateMessage(context.Request.Session.SessionUid,
            new TestNode() { Uid = name, DisplayName = name, Properties = new PropertyBag(PassedTestNodeStateProperty.CachedInstance, identifier) }));
    }
}
""";

        public string TargetAssetPath => GetAssetPath(AssetName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (AssetName, AssetName,
                TestCode
                .PatchTargetFrameworks(TargetFrameworks.All)
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion));
    }

    public TestContext TestContext { get; set; }
}
