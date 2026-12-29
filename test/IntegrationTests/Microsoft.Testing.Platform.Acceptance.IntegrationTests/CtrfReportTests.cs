// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

// Every run writes into the shared asset output (failure.log attachments, default TestResults), while
// clone tests copy that whole folder. Writers share the lock; cloners take it exclusively.
[TestClass]
[ResourceLock(AssetOutputLock, Mode = ResourceAccessMode.Read)]
public class CtrfReportTests : AcceptanceTestBase<CtrfReportTests.TestAssetFixture>
{
    private const string AssetOutputLock = "CtrfReportTestsAssetOutput";

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public async Task Ctrf_DotnetTestModuleReports_UseOnlyInvocationWideRunId(bool supplyLogicalRunId, bool hasFailures)
    {
        using TempDirectory directory = new();
        string code = TestAssetFixture.CreateSourceCode([TargetFrameworks.NetCurrent]);
        using TestAsset first = await TestAsset.GenerateAssetAsync(
            "CtrfModuleOne",
            code.Replace(TestAssetFixture.AssetName, "CtrfModuleOne", StringComparison.Ordinal),
            directory);
        using TestAsset second = await TestAsset.GenerateAssetAsync(
            "CtrfModuleTwo",
            code.Replace(TestAssetFixture.AssetName, "CtrfModuleTwo", StringComparison.Ordinal),
            directory);
        await Task.WhenAll(
            DotnetCli.RunAsync(
                $"build \"{first.TargetAssetPath}\" -c Release",
                cancellationToken: TestContext.CancellationToken),
            DotnetCli.RunAsync(
                $"build \"{second.TargetAssetPath}\" -c Release",
                cancellationToken: TestContext.CancellationToken));

        string resultDirectory = Path.Combine(directory.Path, "results");
        string? logicalRunId = supplyLogicalRunId ? Guid.NewGuid().ToString("D") : null;
        Dictionary<string, string?> environment = new()
        {
            ["TESTINGPLATFORM_LOGICAL_RUN_ID"] = logicalRunId,
            ["TESTINGPLATFORM_DOTNETTEST_EXECUTIONID"] = null,
            ["ONLYPASSINGTESTS"] = hasFailures ? null : "1",
        };
        string modulePattern = Path.Combine("**", "bin", "Release", TargetFrameworks.NetCurrent, "CtrfModule*.dll");
        DotnetMuxerResult result = await DotnetCli.RunAsync(
            $"test --test-modules \"{modulePattern}\""
            + $" --root-directory \"{directory.Path}\" --results-directory \"{resultDirectory}\" --report-ctrf",
            environmentVariables: environment,
            failIfReturnValueIsNotZero: false,
            cancellationToken: TestContext.CancellationToken);

        Assert.AreEqual((int)(hasFailures ? ExitCode.AtLeastOneTestFailed : ExitCode.Success), result.ExitCode);
        string[] reports = Directory.GetFiles(resultDirectory, "*.ctrf.json", SearchOption.AllDirectories);
        int physicalReportCount = 0;
        foreach (var reportData in reports.Select(path =>
        {
            using var report = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = report.RootElement;
            bool hasRunId = root.TryGetProperty("runId", out JsonElement runId);
            return new
            {
                HasRunId = hasRunId,
                RunId = hasRunId ? runId.GetString() : null,
                Role = root.GetProperty("extra").GetProperty("microsoft.testingplatform").GetProperty("documentRole").GetString(),
                TestsCount = root.GetProperty("results").GetProperty("summary").GetProperty("tests").GetInt32(),
            };
        }))
        {
            if (supplyLogicalRunId)
            {
                Assert.AreEqual(logicalRunId, reportData.RunId);
            }
            else
            {
                Assert.IsFalse(reportData.HasRunId);
            }

            if (reportData.Role == "execution")
            {
                physicalReportCount++;
                Assert.AreEqual(hasFailures ? 4 : 1, reportData.TestsCount);
            }
        }

        Assert.AreEqual(2, physicalReportCount);
        string[] reportIds = [.. reports.Select(ReadReportId)];
        Assert.HasCount(reports.Length, reportIds.Distinct(StringComparer.Ordinal));
    }

    private static string ReadReportId(string path)
    {
        using var report = JsonDocument.Parse(File.ReadAllText(path));
        return report.RootElement.GetProperty("reportId").GetString()!;
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Ctrf_WhenReportCtrfIsNotSpecified_CtrfReportIsNotGenerated(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(cancellationToken: TestContext.CancellationToken);

        // The dummy framework emits at least one failing test so the host exits with
        // AtLeastOneTestFailed regardless of whether the CTRF report is enabled.
        testHostResult.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);

        testHostResult.AssertOutputDoesNotMatchRegex(@"    - .+?\.ctrf\.json");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Ctrf_WhenReportCtrfIsSpecified_CtrfReportIsGeneratedInDefaultLocation(string tfm)
    {
        string testResultsPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, "TestResults");
        string ctrfPathPattern = Regex.Escape(testResultsPath + Path.DirectorySeparatorChar) + @".+?\.ctrf\.json";

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--report-ctrf", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);

        string outputPattern = $"""
  In process file artifacts produced: 2
    - For test 'FailingTest': .+?failure\.log
    - {ctrfPathPattern}
""";
        testHostResult.AssertOutputMatchesRegex(outputPattern);

        Match match = Regex.Match(testHostResult.StandardOutput, ctrfPathPattern);
        Assert.IsTrue(match.Success, $"CTRF report path not found in output:\n{testHostResult.StandardOutput}");

        AssertCtrfReportShape(match.Value);
    }

    [TestMethod]
    public async Task Ctrf_LongAttachmentPath_IsPreserved()
    {
        string resultDirectory = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"));
        string attachmentPath = Path.Combine(
            AssetFixture.TargetAssetPath,
            string.Join(Path.DirectorySeparatorChar.ToString(), Enumerable.Repeat(new string('p', 200), 22)),
            "failure & \U0001F642.log");
        Assert.IsGreaterThan(4096, attachmentPath.Length);
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, TargetFrameworks.NetCurrent);

        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--report-ctrf --report-ctrf-filename attachment.ctrf.json --results-directory \"{resultDirectory}\"",
            new() { ["TESTFX_CTRF_ATTACHMENT_PATH"] = attachmentPath },
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(resultDirectory, "attachment.ctrf.json")));
        JsonElement[] tests = [.. document.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray()];
        Assert.HasCount(4, tests);
        JsonElement failingTest = Assert.ContainsSingle(tests.Where(test => test.GetProperty("testId").GetString() == "test-2"));
        Assert.AreEqual("FailingTest", failingTest.GetProperty("name").GetString());
        Assert.AreEqual("failed", failingTest.GetProperty("status").GetString());
        JsonElement attachment = Assert.ContainsSingle(failingTest.GetProperty("attachments").EnumerateArray());
        Assert.AreEqual("failure.log", attachment.GetProperty("name").GetString());
        Assert.AreEqual("text/plain", attachment.GetProperty("contentType").GetString());
        Assert.AreEqual(attachmentPath, attachment.GetProperty("path").GetString());
    }

    [TestMethod]
    public async Task Ctrf_WhenTestHostCrashes_RecoversCompletedResultsAndMarksReportIncomplete()
    {
        string resultDirectory = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"));
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, TargetFrameworks.NetCurrent);

        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--report-ctrf --report-ctrf-filename crash-{{pid}}.ctrf.json --results-directory \"{resultDirectory}\"",
            new() { ["CRASHPROCESS"] = "1" },
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.TestHostProcessExitedNonGracefully);
        string[] files = Directory.GetFiles(resultDirectory, "crash-*.ctrf.json");
        Assert.HasCount(1, files);
        testHostResult.AssertOutputContains("Out of process file artifacts produced:");
        testHostResult.AssertOutputContains(files[0]);

        Match pidMatch = Regex.Match(testHostResult.StandardOutput, @"CRASHED_CHILD_PID=(\d+)");
        Assert.IsTrue(pidMatch.Success, testHostResult.StandardOutput);
        Assert.AreEqual($"crash-{pidMatch.Groups[1].Value}.ctrf.json", Path.GetFileName(files[0]));

        using var document = JsonDocument.Parse(File.ReadAllText(files[0]));
        JsonElement results = document.RootElement.GetProperty("results");
        JsonElement extra = results.GetProperty("environment").GetProperty("extra");
        Assert.IsTrue(extra.GetProperty("incomplete").GetBoolean());
        Assert.AreEqual("aborted", extra.GetProperty("runStatus").GetString());
        JsonElement[] tests = results.GetProperty("tests").EnumerateArray().ToArray();
        Assert.HasCount(2, tests);
        Assert.AreEqual("PassingTest", tests[0].GetProperty("name").GetString());
        Assert.AreEqual("passed", tests[0].GetProperty("status").GetString());
        Assert.IsFalse(tests[0].TryGetProperty("assertionFailures", out _));
        Assert.AreEqual("FailingTest", tests[1].GetProperty("name").GetString());
        Assert.AreEqual("failed", tests[1].GetProperty("status").GetString());
        Assert.AreEqual("Expected 1 but got 2", tests[1].GetProperty("message").GetString());
        Assert.IsTrue(tests[1].TryGetProperty("assertionFailures", out JsonElement failures), "Crash recovery must retain the failed comparison.");
        JsonElement comparison = Assert.ContainsSingle(failures.EnumerateArray());
        Assert.AreSequenceEqual(["expected", "actual"], comparison.EnumerateObject().Select(property => property.Name).ToArray());
        Assert.AreEqual("1", comparison.GetProperty("expected").GetString());
        Assert.AreEqual("2", comparison.GetProperty("actual").GetString());
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Ctrf_WhenReportCtrfFilenameIsSpecified_CtrfReportIsGeneratedWithThatName(string tfm)
    {
        const string customFileName = "my-custom-report.ctrf.json";
        string testResultsPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, "TestResults");
        string customFilePath = Path.Combine(testResultsPath, customFileName);
        string expectedFilePath = Regex.Escape(customFilePath);

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--report-ctrf --report-ctrf-filename {customFileName}",
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);

        string outputPattern = $"""
  In process file artifacts produced: 2
    - For test 'FailingTest': .+?failure\.log
    - {expectedFilePath}
""";
        testHostResult.AssertOutputMatchesRegex(outputPattern);

        Assert.IsTrue(
            File.Exists(customFilePath),
            $"Expected custom CTRF report file '{customFileName}' was not found in '{testResultsPath}'.");

        AssertCtrfReportShape(customFilePath);
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Ctrf_WhenReportCtrfFilenameContainsPath_CtrfReportIsGeneratedInThatPath(string tfm)
    {
        string customFileName = Path.Combine("subdir", "report.ctrf.json");
        string testResultsPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, "TestResults");
        string customFilePath = Path.Combine(testResultsPath, customFileName);
        string expectedFilePath = Regex.Escape(customFilePath);

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--report-ctrf --report-ctrf-filename {customFileName}",
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);

        string outputPattern = $"""
  In process file artifacts produced: 2
    - For test 'FailingTest': .+?failure\.log
    - {expectedFilePath}
""";
        testHostResult.AssertOutputMatchesRegex(outputPattern);

        Assert.IsTrue(
            File.Exists(customFilePath),
            $"Expected custom CTRF report file '{customFileName}' was not found in '{testResultsPath}'.");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    [ResourceLock(AssetOutputLock)]
    public async Task Ctrf_CommandLineOptionDefault_IsPassiveAndExplicitValueWins(string tfm)
    {
        // CtrfReportEngine resolves its output file name through the shared
        // ReportEngineBase.ResolveOutputPath, unlike TrxReportEngine which has its own
        // ResolveTrxOutputPath. This exercises that shared code path end to end: a
        // testconfig.json default is passive (it does not enable the report on its own,
        // and it is not treated as an explicit value), and an explicit
        // --report-ctrf-filename still wins over the configured default.
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        using TempDirectory clone = new();
        testHost = await CloneTestHostAsync(testHost, clone, TestAssetFixture.AssetName);
        string configFile = Path.Combine(testHost.DirectoryName, $"{TestAssetFixture.AssetName}.testconfig.json");
        await File.WriteAllTextAsync(
            configFile,
            """
            {
              "commandLineOptionDefaults": {
                "report-ctrf-filename": "configured-{asm}.ctrf.json"
              }
            }
            """,
            TestContext.CancellationToken);

        TestHostResult testHostResult = await testHost.ExecuteAsync(cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        Assert.IsEmpty(Directory.GetFiles(testHost.DirectoryName, "configured-*.ctrf.json", SearchOption.AllDirectories));

        string defaultResultsPath = Path.Combine(testHost.DirectoryName, "default-results");
        testHostResult = await testHost.ExecuteAsync(
            $"--report-ctrf --results-directory \"{defaultResultsPath}\"",
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        Assert.IsTrue(File.Exists(Path.Combine(defaultResultsPath, $"configured-{TestAssetFixture.AssetName}.ctrf.json")));

        string explicitResultsPath = Path.Combine(testHost.DirectoryName, "explicit-results");
        testHostResult = await testHost.ExecuteAsync(
            $"--report-ctrf --report-ctrf-filename explicit.ctrf.json --results-directory \"{explicitResultsPath}\"",
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        Assert.IsTrue(File.Exists(Path.Combine(explicitResultsPath, "explicit.ctrf.json")));
        Assert.IsFalse(File.Exists(Path.Combine(explicitResultsPath, $"configured-{TestAssetFixture.AssetName}.ctrf.json")));
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Ctrf_WhenReportCtrfFilenameIsSpecifiedWithoutReportCtrf_ErrorIsDisplayed(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            "--report-ctrf-filename report.ctrf.json",
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        testHostResult.AssertOutputContains("'--report-ctrf-filename' requires '--report-ctrf' to be enabled");
    }

    [DynamicData(nameof(TargetFrameworks.NetForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Ctrf_RetryConsolidation_PreservesDuplicateUidsAndIndependentExecutions(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, tfm);
        string resultDirectory = Path.Combine(testHost.DirectoryName, Guid.NewGuid().ToString("N"));
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            string fileName = $"attempt-{attempt}.ctrf.json";
            TestHostResult result = await testHost.ExecuteAsync(
                $"--report-ctrf --report-ctrf-filename {fileName} --results-directory \"{resultDirectory}\"",
                cancellationToken: TestContext.CancellationToken);
            result.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        }

        // Invoke the package consumer, not an assembly already loaded by the acceptance host.
        string mergedPath = Path.Combine(resultDirectory, "merged.ctrf.json");
        TestHostResult mergeResult = await testHost.ExecuteAsync(
            $"--merge-ctrf \"{resultDirectory}\" \"{mergedPath}\"",
            cancellationToken: TestContext.CancellationToken);
        mergeResult.AssertExitCodeIs(ExitCode.Success);
        mergeResult.AssertOutputContains($"MERGER_LOCATION={Path.Combine(testHost.DirectoryName, "Microsoft.Testing.Extensions.CtrfReport.dll")}");
        using var document = JsonDocument.Parse(File.ReadAllText(mergedPath));
        JsonElement results = document.RootElement.GetProperty("results");
        JsonElement[] tests = [.. results.GetProperty("tests").EnumerateArray()];

        Assert.HasCount(8, tests);
        Assert.AreEqual(8, results.GetProperty("summary").GetProperty("tests").GetInt32());
        Assert.AreSequenceEqual(
            ["PassingTest", "FailingTest", "DuplicateUidFailure", "DuplicateUidPass", "PassingTest", "FailingTest", "DuplicateUidFailure", "DuplicateUidPass"],
            tests.Select(test => test.GetProperty("name").GetString()!).ToArray());
        Assert.HasCount(8, tests.Select(test => test.GetProperty("executionId").GetString()).Distinct(StringComparer.Ordinal));
        Assert.ContainsOnly(test => !test.TryGetProperty("retryAttempts", out _), tests);
    }

    [TestMethod]
    [DataRow("0.1.0", false)]
    [DataRow("0.1.0", true)]
    [DataRow("0.2.0", false)]
    [DataRow("0.2.0", true)]
    public async Task Ctrf_MergingLegacyAndCurrentReports_PreservesVersionAndAttemptIdentities(string earlierVersion, bool currentFirst)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, TargetFrameworks.NetCurrent);
        string resultDirectory = Path.Combine(testHost.DirectoryName, Guid.NewGuid().ToString("N"));
        var expectedAttemptIds = new List<string>();
        for (int index = 1; index <= 2; index++)
        {
            string fileName = $"attempt-{index}.ctrf.json";
            TestHostResult result = await testHost.ExecuteAsync(
                $"--report-ctrf --report-ctrf-filename {fileName} --results-directory \"{resultDirectory}\"",
                new() { ["CRASHPROCESS"] = null, ["ONLYPASSINGTESTS"] = null },
                cancellationToken: TestContext.CancellationToken);
            result.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);

            string path = Path.Combine(resultDirectory, fileName);
            JsonObject report = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            Assert.AreEqual("0.3.0", (string?)report["specVersion"]);
            JsonArray tests = report["results"]!["tests"]!.AsArray();
            Assert.HasCount(4, tests);
            expectedAttemptIds.AddRange(tests.Select(test => (string)test!["attemptId"]!));
            if (index == (currentFirst ? 2 : 1))
            {
                report["specVersion"] = earlierVersion;
                foreach (JsonObject legacyTest in tests.Select(test => test!.AsObject()))
                {
                    legacyTest.Remove("assertionFailures");
                    if (earlierVersion == "0.1.0")
                    {
                        legacyTest["extra"]!["mtpAttemptId"] = (string)legacyTest["attemptId"]!;
                        legacyTest.Remove("attemptId");
                    }
                }

                File.WriteAllText(path, report.ToJsonString());
            }
        }

        string mergedPath = Path.Combine(resultDirectory, "merged.ctrf.json");
        TestHostResult mergeResult = await testHost.ExecuteAsync(
            $"--merge-ctrf \"{resultDirectory}\" \"{mergedPath}\"",
            cancellationToken: TestContext.CancellationToken);
        mergeResult.AssertExitCodeIs(ExitCode.Success);
        mergeResult.AssertOutputContains($"MERGER_LOCATION={Path.Combine(testHost.DirectoryName, "Microsoft.Testing.Extensions.CtrfReport.dll")}");

        using var merged = JsonDocument.Parse(File.ReadAllText(mergedPath));
        Assert.AreEqual("0.3.0", merged.RootElement.GetProperty("specVersion").GetString());
        JsonElement[] mergedTests = [.. merged.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray()];
        Assert.HasCount(8, mergedTests);
        Assert.HasCount(earlierVersion == "0.1.0" ? 4 : 8, mergedTests.Where(test => test.TryGetProperty("attemptId", out _)));
        Assert.HasCount(8, expectedAttemptIds.Distinct(StringComparer.Ordinal));
        Assert.AreSequenceEqual(
            expectedAttemptIds,
            mergedTests.Select(test => test.TryGetProperty("attemptId", out JsonElement attemptId)
                ? attemptId.GetString()!
                : test.GetProperty("extra").GetProperty("mtpAttemptId").GetString()!).ToArray());
        JsonElement[] currentTests = [.. mergedTests.Skip(currentFirst ? 0 : 4).Take(4)];
        JsonElement[] earlierTests = [.. mergedTests.Skip(currentFirst ? 4 : 0).Take(4)];
        Assert.ContainsOnly(test => !test.TryGetProperty("assertionFailures", out _), earlierTests);
        JsonElement failure = currentTests.Single(test => test.GetProperty("name").GetString() == "FailingTest");
        Assert.IsTrue(failure.TryGetProperty("assertionFailures", out JsonElement failures), "Merging must retain the current report's comparison.");
        JsonElement comparison = Assert.ContainsSingle(failures.EnumerateArray());
        Assert.AreEqual("1", comparison.GetProperty("expected").GetString());
        Assert.AreEqual("2", comparison.GetProperty("actual").GetString());
        JsonElement partialTest = currentTests.Single(test => test.GetProperty("name").GetString() == "DuplicateUidFailure");
        Assert.IsTrue(partialTest.TryGetProperty("assertionFailures", out JsonElement partialFailures), "Merging must retain the empty actual side.");
        JsonElement partial = Assert.ContainsSingle(partialFailures.EnumerateArray());
        Assert.IsFalse(partial.TryGetProperty("expected", out _));
        Assert.AreEqual(string.Empty, partial.GetProperty("actual").GetString());
    }

    [TestMethod]
    public async Task Ctrf_MergingReleasedVersion_PreservesRunErrorsAndAttemptThreads()
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.AssetName, TargetFrameworks.NetCurrent);
        string resultDirectory = Path.Join(testHost.DirectoryName, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(resultDirectory);
        File.WriteAllText(Path.Join(resultDirectory, "attempt-1.ctrf.json"), """
            {
              "reportFormat": "CTRF",
              "specVersion": "0.3.0",
              "reportId": "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa",
              "results": {
                "tool": { "name": "ForeignProducer" },
                "summary": { "tests": 1, "passed": 0, "failed": 1, "pending": 0, "skipped": 0, "other": 0, "start": 1, "stop": 2 },
                "tests": [{
                  "name": "Case", "testId": "case", "executionId": "execution",
                  "attemptId": "22222222-2222-4222-8222-222222222222",
                  "status": "failed", "duration": 1, "threadId": "first-worker", "retries": 1,
                  "retryAttempts": [{
                    "attempt": 1, "attemptId": "11111111-1111-4111-8111-111111111111",
                    "status": "failed", "threadId": "nested-worker"
                  }]
                }],
                "errors": [{ "message": "setup" }, { "message": "duplicate" }]
              }
            }
            """);
        File.WriteAllText(Path.Join(resultDirectory, "attempt-2.ctrf.json"), """
            {
              "reportFormat": "CTRF",
              "specVersion": "0.3.0",
              "reportId": "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb",
              "results": {
                "tool": { "name": "ForeignProducer" },
                "summary": { "tests": 1, "passed": 1, "failed": 0, "pending": 0, "skipped": 0, "other": 0, "start": 3, "stop": 4 },
                "tests": [{
                  "name": "Case", "testId": "case", "executionId": "execution",
                  "attemptId": "33333333-3333-4333-8333-333333333333",
                  "status": "passed", "duration": 1, "threadId": "final-worker"
                }],
                "errors": [{ "message": "duplicate" }, { "trace": "cleanup", "extra": { "stage": "teardown" } }]
              }
            }
            """);

        string mergedPath = Path.Join(resultDirectory, "merged.ctrf.json");
        TestHostResult mergeResult = await testHost.ExecuteAsync(
            $"--merge-ctrf \"{resultDirectory}\" \"{mergedPath}\"",
            cancellationToken: TestContext.CancellationToken);
        mergeResult.AssertExitCodeIs(ExitCode.Success);
        mergeResult.AssertOutputContains($"MERGER_LOCATION={Path.Join(testHost.DirectoryName, "Microsoft.Testing.Extensions.CtrfReport.dll")}");

        using var report = JsonDocument.Parse(File.ReadAllText(mergedPath));
        Assert.AreEqual("0.3.0", report.RootElement.GetProperty("specVersion").GetString());
        JsonElement results = report.RootElement.GetProperty("results");
        Assert.AreEqual(1, results.GetProperty("summary").GetProperty("tests").GetInt32());
        Assert.AreEqual(1, results.GetProperty("summary").GetProperty("passed").GetInt32());
        JsonElement test = Assert.ContainsSingle(results.GetProperty("tests").EnumerateArray());
        Assert.AreEqual("Case", test.GetProperty("name").GetString());
        Assert.AreEqual("passed", test.GetProperty("status").GetString());
        Assert.AreEqual("final-worker", test.GetProperty("threadId").GetString());
        Assert.AreEqual("33333333-3333-4333-8333-333333333333", test.GetProperty("attemptId").GetString());
        Assert.AreEqual(2, test.GetProperty("retries").GetInt32());
        JsonElement[] history = [.. test.GetProperty("retryAttempts").EnumerateArray()];
        Assert.HasCount(2, history);
        Assert.AreSequenceEqual(
            ["11111111-1111-4111-8111-111111111111", "22222222-2222-4222-8222-222222222222"],
            history.Select(attempt => attempt.GetProperty("attemptId").GetString()).ToArray());
        Assert.IsTrue(history[0].TryGetProperty("threadId", out JsonElement nestedThread), "The nested attempt must retain its thread.");
        Assert.AreEqual("nested-worker", nestedThread.GetString());
        Assert.IsTrue(history[1].TryGetProperty("threadId", out JsonElement firstThread), "The earlier result must retain its thread.");
        Assert.AreEqual("first-worker", firstThread.GetString());
        Assert.IsTrue(results.TryGetProperty("errors", out JsonElement errors), "Run-level errors must be retained.");
        const string expectedErrors = """[{"message":"setup"},{"message":"duplicate"},{"message":"duplicate"},{"trace":"cleanup","extra":{"stage":"teardown"}}]""";
        Assert.AreEqual(
            JsonNode.Parse(expectedErrors)!.ToJsonString(),
            JsonNode.Parse(errors.GetRawText())!.ToJsonString());
    }

    private static void AssertCtrfReportShape(string filePath)
    {
        // Snapshot the full CTRF JSON against an exact expected document. Runtime-variable
        // fields (GUID report id, ISO timestamp, epoch-ms times, machine name, user name,
        // OS info, the extension's own version, the absolute path of the test application,
        // and the test host exit code) are masked with deterministic tokens so the
        // comparison is hermetic across machines and runs. Anything else — including key
        // order, indentation, escaping, conditional-emission shape, and the actual values
        // baked from the dummy test framework — must match byte-for-byte.
        //
        // The dummy framework emits four tests that exercise status, attachments, and
        // duplicate UIDs end to end:
        //  - PassingTest             -> status: "passed"
        //  - FailingTest             -> status: "failed" + message + comparison + attachment
        //  - DuplicateUidFailure     -> status: "failed" + missing expected / empty actual
        //  - DuplicateUidPass        -> status: "passed" with the same UID as the prior row
        string actual = File.ReadAllText(filePath);
        using (var document = JsonDocument.Parse(actual))
        {
            JsonElement[] tests = [.. document.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray()];
            Assert.AreSequenceEqual(
                ["test-1", "test-2", "test-3", "test-3"],
                tests.Select(test => test.GetProperty("testId").GetString()!).ToArray());
            string[] executionIds = [.. tests.Select(test => test.GetProperty("executionId").GetString()!)];
            Assert.ContainsOnly(executionId => Guid.TryParse(executionId, out _), executionIds);
            Assert.HasCount(4, executionIds.Distinct());
            string[] attemptIds = [.. tests.Select(test => test.GetProperty("attemptId").GetString()!)];
            Assert.ContainsOnly(attemptId => Guid.TryParse(attemptId, out _), attemptIds);
            Assert.HasCount(4, attemptIds.Distinct());
            Assert.IsEmpty(attemptIds.Intersect(executionIds, StringComparer.Ordinal));
        }

        string normalized = NormalizeCtrfReport(actual);

        const string expected = """
{
  "reportFormat": "CTRF",
  "specVersion": "0.3.0",
  "reportId": "<GUID>",
  "runId": "<RUN_ID>",
  "timestamp": "<TIMESTAMP>",
  "generatedBy": "Microsoft.Testing.Extensions.CtrfReport@<VERSION>",
  "extra": {
    "microsoft.testingplatform": {
      "documentRole": "execution"
    }
  },
  "results": {
    "tool": {
      "name": "DummyTestFramework",
      "version": "2.0.0",
      "extra": {
        "uid": "DummyTestFramework"
      }
    },
    "summary": {
      "tests": 4,
      "passed": 2,
      "failed": 2,
      "skipped": 0,
      "pending": 0,
      "other": 0,
      "flaky": 0,
      "start": <EPOCH_MS>,
      "stop": <EPOCH_MS>,
      "duration": <DURATION_MS>
    },
    "environment": {
      "osPlatform": "<OS_PLATFORM>",
      "osVersion": "<OS_VERSION>",
      "extra": {
        "user": "<USER>",
        "machine": "<MACHINE>",
        "exitCode": <EXIT_CODE>,
        "testApplication": "<TEST_APPLICATION_PATH>"
      }
    },
    "tests": [
      {
        "testId": "test-1",
        "executionId": "<EXECUTION_ID>",
        "attemptId": "<ATTEMPT_ID>",
        "name": "PassingTest",
        "status": "passed",
        "duration": <DURATION_MS>,
        "extra": {
          "uid": "test-1"
        }
      },
      {
        "testId": "test-2",
        "executionId": "<EXECUTION_ID>",
        "attemptId": "<ATTEMPT_ID>",
        "name": "FailingTest",
        "status": "failed",
        "duration": <DURATION_MS>,
        "message": "Expected 1 but got 2",
        "assertionFailures": [
          {
            "expected": "1",
            "actual": "2"
          }
        ],
        "attachments": [
          {
            "name": "failure.log",
            "contentType": "text/plain",
            "path": "<ATTACHMENT_PATH>",
            "extra": {
              "description": "Failure diagnostics"
            }
          }
        ],
        "extra": {
          "uid": "test-2"
        }
      },
      {
        "testId": "test-3",
        "executionId": "<EXECUTION_ID>",
        "attemptId": "<ATTEMPT_ID>",
        "name": "DuplicateUidFailure",
        "status": "failed",
        "duration": <DURATION_MS>,
        "message": "Transient failure",
        "assertionFailures": [
          {
            "actual": ""
          }
        ],
        "extra": {
          "uid": "test-3"
        }
      },
      {
        "testId": "test-3",
        "executionId": "<EXECUTION_ID>",
        "attemptId": "<ATTEMPT_ID>",
        "name": "DuplicateUidPass",
        "status": "passed",
        "duration": <DURATION_MS>,
        "extra": {
          "uid": "test-3"
        }
      }
    ]
  }
}
""";

        Assert.AreEqual(
            NormalizeLineEndings(expected),
            NormalizeLineEndings(normalized),
            $"Generated CTRF JSON does not match the expected snapshot.\n\nNormalized actual:\n{normalized}\n\nRaw actual:\n{actual}");
    }

    private static string NormalizeCtrfReport(string actual)
    {
        // Field-scoped regexes so per-test attribute order and JSON shape are still
        // anchored, but runtime-variable values are folded into stable tokens.
        string normalized = actual;
        normalized = Regex.Replace(normalized, @"""reportId"": ""[^""]+""", @"""reportId"": ""<GUID>""");
        normalized = Regex.Replace(normalized, @"""runId"": ""[^""]+""", @"""runId"": ""<RUN_ID>""");
        normalized = Regex.Replace(normalized, @"""executionId"": ""[^""]+""", @"""executionId"": ""<EXECUTION_ID>""");
        normalized = Regex.Replace(normalized, @"""attemptId"": ""[^""]+""", @"""attemptId"": ""<ATTEMPT_ID>""");
        normalized = Regex.Replace(normalized, @"""timestamp"": ""[^""]+""", @"""timestamp"": ""<TIMESTAMP>""");
        normalized = Regex.Replace(normalized, @"""generatedBy"": ""Microsoft\.Testing\.Extensions\.CtrfReport@[^""]+""", @"""generatedBy"": ""Microsoft.Testing.Extensions.CtrfReport@<VERSION>""");
        normalized = Regex.Replace(normalized, @"""start"": \d+", @"""start"": <EPOCH_MS>");
        normalized = Regex.Replace(normalized, @"""stop"": \d+", @"""stop"": <EPOCH_MS>");
        normalized = Regex.Replace(normalized, @"""duration"": \d+", @"""duration"": <DURATION_MS>");
        normalized = Regex.Replace(normalized, @"""osPlatform"": ""[^""]*""", @"""osPlatform"": ""<OS_PLATFORM>""");
        normalized = Regex.Replace(normalized, @"""osVersion"": ""[^""]*""", @"""osVersion"": ""<OS_VERSION>""");
        normalized = Regex.Replace(normalized, @"""user"": ""[^""]*""", @"""user"": ""<USER>""");
        normalized = Regex.Replace(normalized, @"""machine"": ""[^""]*""", @"""machine"": ""<MACHINE>""");
        normalized = Regex.Replace(normalized, @"""exitCode"": -?\d+", @"""exitCode"": <EXIT_CODE>");
        normalized = Regex.Replace(normalized, @"""testApplication"": ""[^""]*""", @"""testApplication"": ""<TEST_APPLICATION_PATH>""");
        normalized = Regex.Replace(normalized, @"""path"": ""[^""]*failure\.log""", @"""path"": ""<ATTACHMENT_PATH>""");
        return normalized;
    }

    private static string NormalizeLineEndings(string s) => s.Replace("\r\n", "\n").Trim('\n');

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        public const string AssetName = "CtrfReportTest";

        private const string TestCode = """
#file CtrfReportTest.csproj
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
        <ImplicitUsings>enable</ImplicitUsings>
        <Nullable>enable</Nullable>
        <OutputType>Exe</OutputType>
        <LangVersion>preview</LangVersion>
    </PropertyGroup>
    <ItemGroup>
        <PackageReference Include="Microsoft.Testing.Extensions.CtrfReport" Version="$MicrosoftTestingExtensionsCtrfReportVersion$" />
    </ItemGroup>
</Project>

#file Program.cs
using System.Reflection;

using Microsoft.Testing.Extensions;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestFramework;

public class Program
{
    public static async Task<int> Main(string[] args)
    {
        // Acceptance-only entry point for the merger in the consumed shipping package.
        int mergeOptionIndex = Array.IndexOf(args, "--merge-ctrf");
        if (mergeOptionIndex >= 0 && args.Length == mergeOptionIndex + 3)
        {
            string sourceDirectory = args[mergeOptionIndex + 1];
            string outputPath = args[mergeOptionIndex + 2];
            var reporter = Assembly.Load("Microsoft.Testing.Extensions.CtrfReport");
            Type merger = reporter.GetType("Microsoft.Testing.Extensions.CtrfReport.CtrfReportMerger", throwOnError: true)!;
            Type mergeMode = reporter.GetType("Microsoft.Testing.Extensions.CtrfReport.CtrfMergeMode", throwOnError: true)!;
            MethodInfo merge = merger.GetMethod(
                "Merge",
                BindingFlags.NonPublic | BindingFlags.Static,
                binder: null,
                types: [typeof(IReadOnlyList<string>), mergeMode],
                modifiers: null)!;
            string[] reports = Directory.GetFiles(sourceDirectory, "attempt-*.ctrf.json")
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => File.ReadAllText(path))
                .ToArray();
            string merged = (string)merge.Invoke(null, [reports, Enum.Parse(mergeMode, "CollapseRetryAttempts")])!;
            File.WriteAllText(outputPath, merged);
            Console.WriteLine($"MERGER_LOCATION={reporter.Location}");
            return 0;
        }

        ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
        builder.RegisterTestFramework(
            sp => new TestFrameworkCapabilities(),
            (_, __) => new DummyTestFramework());
        builder.AddCtrfReportProvider();
        using ITestApplication app = await builder.BuildAsync();
        return await app.RunAsync();
    }
}

public class DummyTestFramework : ITestFramework, IDataProducer
{
    public string Uid => nameof(DummyTestFramework);
    public string Version => "2.0.0";
    public string DisplayName => nameof(DummyTestFramework);
    public string Description => nameof(DummyTestFramework);
    public Type[] DataTypesProduced => [typeof(TestNodeUpdateMessage)];

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context)
        => Task.FromResult(new CreateTestSessionResult() { IsSuccess = true });

    public Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context)
        => Task.FromResult(new CloseTestSessionResult() { IsSuccess = true });

    public async Task ExecuteRequestAsync(ExecuteRequestContext context)
    {
        string? configuredAttachmentPath = Environment.GetEnvironmentVariable("TESTFX_CTRF_ATTACHMENT_PATH");
        // Concurrent runs share the output directory, so each process writes its own attachment.
        string attachmentPath = configuredAttachmentPath ?? Path.Combine(AppContext.BaseDirectory, $"{Guid.NewGuid():N}-failure.log");
        if (configuredAttachmentPath is null)
        {
            File.WriteAllText(attachmentPath, "Failure diagnostics");
        }

        // 1) A plain passing test.
        await context.MessageBus.PublishAsync(this, new TestNodeUpdateMessage(
            context.Request.Session.SessionUid,
            new TestNode()
            {
                Uid = "test-1",
                DisplayName = "PassingTest",
                Properties = new PropertyBag(PassedTestNodeStateProperty.CachedInstance),
            }));

        if (Environment.GetEnvironmentVariable("ONLYPASSINGTESTS") == "1")
        {
            context.Complete();
            return;
        }

        // 2) A comparison without an Exception: the explanation stays at test level
        //    while the explicit pair supplies assertionFailures.
        await context.MessageBus.PublishAsync(this, new TestNodeUpdateMessage(
            context.Request.Session.SessionUid,
            new TestNode()
            {
                Uid = "test-2",
                DisplayName = "FailingTest",
                Properties = new PropertyBag(
                    new FailedTestNodeStateProperty("Expected 1 but got 2"),
                    new AssertionFailureProperty("1", "2"),
                    new FileArtifactProperty(new FileInfo(attachmentPath), "failure.log", "Failure diagnostics")),
            }));

        if (Environment.GetEnvironmentVariable("CRASHPROCESS") == "1")
        {
            string journalPath = Environment.GetEnvironmentVariable("TESTINGPLATFORM_CTRFREPORT_JOURNAL")
                ?? throw new InvalidOperationException("CTRF report recovery journal was not configured.");
            bool journalReady = false;
            for (int i = 0; i < 100; i++)
            {
                using FileStream stream = File.Open(journalPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                int lineCount = 0;
                while (lineCount < 3 && reader.ReadLine() is not null)
                {
                    lineCount++;
                }

                if (lineCount == 3)
                {
                    journalReady = true;
                    break;
                }

                await Task.Delay(50);
            }

            if (!journalReady)
            {
                throw new TimeoutException("CTRF report recovery journal did not contain the expected results before the crash deadline.");
            }

            Console.WriteLine($"CRASHED_CHILD_PID={System.Diagnostics.Process.GetCurrentProcess().Id}");
            await Console.Out.FlushAsync();
            Environment.FailFast("CRASHPROCESS");
        }

        // 3) Distinct executions with the same UID must remain separate results.
        await context.MessageBus.PublishAsync(this, new TestNodeUpdateMessage(
            context.Request.Session.SessionUid,
            new TestNode()
            {
                Uid = "test-3",
                DisplayName = "DuplicateUidFailure",
                Properties = new PropertyBag(
                    new FailedTestNodeStateProperty("Transient failure"),
                    new AssertionFailureProperty(null, string.Empty)),
            }));
        await context.MessageBus.PublishAsync(this, new TestNodeUpdateMessage(
            context.Request.Session.SessionUid,
            new TestNode()
            {
                Uid = "test-3",
                DisplayName = "DuplicateUidPass",
                Properties = new PropertyBag(PassedTestNodeStateProperty.CachedInstance),
            }));

        context.Complete();
    }
}
""";

        public string TargetAssetPath => GetAssetPath(AssetName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate()
            => (AssetName, AssetName, CreateSourceCode(TargetFrameworks.All));

        internal static string CreateSourceCode(string[] targetFrameworks)
            => TestCode
                .PatchTargetFrameworks(targetFrameworks)
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion)
                .PatchCodeWithReplace("$MicrosoftTestingExtensionsCtrfReportVersion$", MicrosoftTestingExtensionsCtrfReportVersion);
    }

    public TestContext TestContext { get; set; }
}
