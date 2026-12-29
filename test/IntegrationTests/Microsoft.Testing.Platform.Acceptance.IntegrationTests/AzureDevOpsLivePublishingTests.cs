// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

using Microsoft.Testing.Platform.Acceptance.IntegrationTests.DotnetTestPipe;

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

[TestClass]
public sealed class AzureDevOpsLivePublishingTests : AcceptanceTestBase<AzureDevOpsLivePublishingTests.TestAssetFixture>
{
    private const string AssetName = "AzureDevOpsLivePublishing";
    private const string DataDrivenTargetFramework = "net10.0";

    public TestContext TestContext { get; set; } = null!;

    public static IEnumerable<object[]> DataDrivenMetadataModes()
    {
        foreach (MetadataMode mode in MetadataModesToRun)
        {
            if (mode is MetadataMode.Reflection or MetadataMode.SourceGeneration)
            {
                yield return [mode];
            }
        }
    }

    [TestMethod]
    [DynamicData(nameof(DataDrivenMetadataModes))]
    public async Task DataDrivenRows_PublishDistinctAutomatedTestNames(MetadataMode metadataMode)
    {
        using TempDirectory directory = new();
        await using AzureDevOpsService service = new();
        service.AllowFirstCompletion.SetResult(true);
        var host = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, DataDrivenTargetFramework, metadataMode: metadataMode);
        TestContext.WriteLine($"Packaged DataRow consumer: {host.DirectoryName}");
        Dictionary<string, string?> environment = new()
        {
            ["TF_BUILD"] = "true",
            ["SYSTEM_COLLECTIONURI"] = service.CollectionUri,
            ["SYSTEM_TEAMPROJECT"] = "project",
            ["SYSTEM_ACCESSTOKEN"] = "local-test-token",
            ["BUILD_BUILDID"] = "123",
            ["TESTINGPLATFORM_AZUREDEVOPS_TESTRUNID"] = null,
            ["TESTINGPLATFORM_AZUREDEVOPS_RESULTMAP"] = null,
            ["AZDO_DATA_ROWS"] = "true",
            ["AZDO_NATIVE_RENDEZVOUS"] = "false",
            ["AZDO_FAIL"] = "false",
            ["AZDO_MODULE"] = "DataRows",
            ["AZDO_RENDEZVOUS"] = directory.Path,
        };
        TestHostResult result = await host.ExecuteAsync(
            $"--publish-azdo-test-results --filter \"FullyQualifiedName~AzureDevOpsDataRows\" --results-directory \"{directory.Path}\"",
            environment,
            cancellationToken: TestContext.CancellationToken);

        result.AssertExitCodeIs(ExitCode.Success);
        result.AssertOutputContainsSummary(failed: 0, passed: 7, skipped: 0);
        (string AutomatedTestName, string TestCaseTitle)[] expected =
        [
            ("AzureDevOpsDataRows.AuthenticationTests.Collision (1)", "1"),
            ("AzureDevOpsDataRows.AuthenticationTests.Collision (Collision (1))", "Collision (1)"),
            ("""AzureDevOpsDataRows.AuthenticationTests.Folded (Folded ("administrator","wrongPassword"))""", """Folded ("administrator","wrongPassword")"""),
            ("""AzureDevOpsDataRows.AuthenticationTests.Folded (Folded ("nonExistentUser","password"))""", """Folded ("nonExistentUser","password")"""),
            ("AzureDevOpsDataRows.AuthenticationTests.Ordinary", "Ordinary"),
            ("""AzureDevOpsDataRows.AuthenticationTests.Unfolded (Unfolded ("administrator","wrongPassword"))""", """Unfolded ("administrator","wrongPassword")"""),
            ("""AzureDevOpsDataRows.AuthenticationTests.Unfolded (Unfolded ("nonExistentUser","password"))""", """Unfolded ("nonExistentUser","password")"""),
        ];
        (string AutomatedTestName, string TestCaseTitle)[] actual = [.. service.TestIdentities.OrderBy(identity => identity.AutomatedTestName, StringComparer.Ordinal)];
        TestContext.WriteLine(JsonSerializer.Serialize(actual.Select(identity => new { identity.AutomatedTestName, identity.TestCaseTitle })));
        Assert.AreSequenceEqual(expected, actual);
        Assert.AreEqual(1, service.CreatedRunCount);
        Assert.AreEqual(1, service.CompletedRunCount);
        Assert.AreEqual(0, service.RejectedResultCount);
        Assert.HasCount(6, service.CanonicalMetadata);
        foreach ((string automatedTestName, string comment) in service.CanonicalMetadata)
        {
            string expectedComment = automatedTestName.StartsWith("AzureDevOpsDataRows.AuthenticationTests.Collision (", StringComparison.Ordinal)
                ? "MTP.CanonicalTestName/1:49"
                : automatedTestName.StartsWith("AzureDevOpsDataRows.AuthenticationTests.Folded (", StringComparison.Ordinal)
                    ? "MTP.CanonicalTestName/1:46"
                    : "MTP.CanonicalTestName/1:48";
            Assert.AreEqual(expectedComment, comment);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task TestPlanSelection_PublishesMSTestOutcomesToMatchingConfigurationPoints(bool failPlannedTest)
    {
        using TempDirectory directory = new();
        await using AzureDevOpsService service = new();
        service.AllowFirstCompletion.SetResult(true);
        var host = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, DataDrivenTargetFramework);
        TestContext.WriteLine($"Packed MSTest Test Plan consumer: {host.DirectoryName}");
        Dictionary<string, string?> environment = new()
        {
            ["TF_BUILD"] = "true",
            ["SYSTEM_COLLECTIONURI"] = service.CollectionUri,
            ["SYSTEM_TEAMPROJECT"] = "project",
            ["SYSTEM_ACCESSTOKEN"] = "local-test-token",
            ["BUILD_BUILDID"] = "123",
            ["TESTINGPLATFORM_AZUREDEVOPS_TESTRUNID"] = null,
            ["TESTINGPLATFORM_AZUREDEVOPS_RESULTMAP"] = null,
            ["AZDO_DATA_ROWS"] = "true",
            ["AZDO_PLAN_FAIL"] = failPlannedTest ? "true" : "false",
            ["AZDO_NATIVE_RENDEZVOUS"] = "false",
            ["AZDO_RENDEZVOUS"] = directory.Path,
        };
        TestHostResult result = await host.ExecuteAsync(
            $"--publish-azdo-test-results --publish-azdo-test-plan 1 --publish-azdo-test-configuration 1 --results-directory \"{directory.Path}\"",
            environment,
            cancellationToken: TestContext.CancellationToken);

        result.AssertExitCodeIs(failPlannedTest ? ExitCode.AtLeastOneTestFailed : ExitCode.Success);
        result.AssertOutputContainsSummary(failed: failPlannedTest ? 1 : 0, passed: failPlannedTest ? 2 : 3, skipped: 0);
        Assert.AreSequenceEqual(
            new[] { "AzureDevOpsPlanDataRows.PlanTests.PlanFailure", "AzureDevOpsPlanDataRows.PlanTests.PlanPass" },
            service.PlanResultUpdates.Select(static update => update.AutomatedTestName).OrderBy(static name => name, StringComparer.Ordinal));
        Assert.AreSequenceEqual(
            new[]
            {
                (201, 10, "AzureDevOpsPlanDataRows.PlanTests.PlanPass", "Passed"),
                (301, 11, "AzureDevOpsPlanDataRows.PlanTests.PlanFailure", failPlannedTest ? "Failed" : "Passed"),
            },
            service.PlanResultUpdates
                .OrderBy(static update => update.PointId)
                .Select(static update => (update.PointId, update.TestCaseId, update.AutomatedTestName, update.Outcome)));
        Assert.AreSequenceEqual(new[] { 2, 3 }, service.RequestedSuites.OrderBy(static suiteId => suiteId));
        Assert.AreSequenceEqual(new[] { 201, 301 }, service.PlanRunPointIds.Single().OrderBy(static pointId => pointId));
        Assert.AreSequenceEqual(new[] { 1 }, service.PlanRunPlanIds);
        Assert.AreEqual(1, service.PlanRunCount);
        Assert.AreEqual(1, service.CreatedRunCount);
        Assert.AreEqual(1, service.CompletedRunCount);
        Assert.AreEqual(0, service.RejectedResultCount);
    }

    [TestMethod]
    public async Task TestPlanSelection_NoMatchingPointsFailsWithoutRunningTests()
    {
        using TempDirectory directory = new();
        await using AzureDevOpsService service = new();
        service.AllowFirstCompletion.SetResult(true);
        var host = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, DataDrivenTargetFramework);
        Dictionary<string, string?> environment = new()
        {
            ["TF_BUILD"] = "true",
            ["SYSTEM_COLLECTIONURI"] = service.CollectionUri,
            ["SYSTEM_TEAMPROJECT"] = "project",
            ["SYSTEM_ACCESSTOKEN"] = "local-test-token",
            ["BUILD_BUILDID"] = "123",
            ["TESTINGPLATFORM_AZUREDEVOPS_TESTRUNID"] = null,
            ["TESTINGPLATFORM_AZUREDEVOPS_RESULTMAP"] = null,
            ["AZDO_DATA_ROWS"] = "true",
            ["AZDO_PLAN_FAIL"] = "true",
            ["AZDO_NATIVE_RENDEZVOUS"] = "false",
            ["AZDO_RENDEZVOUS"] = directory.Path,
        };
        TestHostResult result = await host.ExecuteAsync(
            $"--publish-azdo-test-results --publish-azdo-test-plan 1 --publish-azdo-test-configuration 999 --results-directory \"{directory.Path}\"",
            environment,
            cancellationToken: TestContext.CancellationToken);

        result.AssertExitCodeIs(ExitCode.TestAdapterTestSessionFailure);
        result.AssertOutputContains("Unable to select tests from Azure Test Plans plan 1: No automated test point in the selected suites is associated with test storage 'azuredevopslivepublishing.dll'. Refusing to run tests unfiltered.");
        result.AssertOutputDoesNotContain("Unhandled exception");
        Assert.DoesNotContain("Unhandled exception", result.StandardError, StringComparison.Ordinal);
        result.AssertOutputContains("Test run summary: Failed!");
        result.AssertOutputContains(
            """
              total: 0
              failed: 0
              succeeded: 0
              skipped: 0
            """);
        Assert.AreSequenceEqual(new[] { 2, 3 }, service.RequestedSuites.OrderBy(static suiteId => suiteId));
        Assert.IsEmpty(service.PlanResultUpdates);
        Assert.AreEqual(0, service.CreatedRunCount);
    }

    [TestMethod]
    public async Task TestPlanSelection_PublishesMtpUidOutcomesWithoutMethodMetadata()
    {
        using TempDirectory directory = new();
        await using AzureDevOpsService service = new();
        service.AllowFirstCompletion.SetResult(true);
        var host = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, DataDrivenTargetFramework);
        Dictionary<string, string?> environment = new()
        {
            ["TF_BUILD"] = "true",
            ["SYSTEM_COLLECTIONURI"] = service.CollectionUri,
            ["SYSTEM_TEAMPROJECT"] = "project",
            ["SYSTEM_ACCESSTOKEN"] = "local-test-token",
            ["BUILD_BUILDID"] = "123",
            ["TESTINGPLATFORM_AZUREDEVOPS_TESTRUNID"] = null,
            ["TESTINGPLATFORM_AZUREDEVOPS_RESULTMAP"] = null,
            ["AZDO_DATA_ROWS"] = "plan-uid",
            ["AZDO_PLAN_CANCEL"] = null,
            ["AZDO_NATIVE_RENDEZVOUS"] = "false",
            ["AZDO_RENDEZVOUS"] = directory.Path,
        };
        TestHostResult result = await host.ExecuteAsync(
            $"--publish-azdo-test-results --publish-azdo-test-plan 1 --publish-azdo-test-configuration 1 --results-directory \"{directory.Path}\"",
            environment,
            cancellationToken: TestContext.CancellationToken);

        result.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        result.AssertOutputContainsSummary(failed: 1, passed: 1, skipped: 0);
        result.AssertOutputContains("Executed: AzureDevOpsPlanDataRows.PlanTests.PlanPass");
        result.AssertOutputContains("Executed: AzureDevOpsPlanDataRows.PlanTests.PlanFailure");
        result.AssertOutputDoesNotContain("Executed: AzureDevOpsPlanDataRows.PlanTests.Unassociated");
        Assert.AreSequenceEqual(
            new[]
            {
                (201, 10, "AzureDevOpsPlanDataRows.PlanTests.PlanPass", "Passed"),
                (301, 11, "AzureDevOpsPlanDataRows.PlanTests.PlanFailure", "Failed"),
            },
            service.PlanResultUpdates
                .OrderBy(static update => update.PointId)
                .Select(static update => (update.PointId, update.TestCaseId, update.AutomatedTestName, update.Outcome)));
        Assert.AreSequenceEqual(new[] { 201, 301 }, service.PlanRunPointIds.Single().OrderBy(static pointId => pointId));
        Assert.AreEqual(1, service.CompletedRunCount);
        Assert.AreEqual(0, service.RejectedResultCount);
    }

    [TestMethod]
    public async Task TestPlanSelection_CanceledSessionPublishesPartialResultsAsAborted()
    {
        using TempDirectory directory = new();
        await using AzureDevOpsService service = new();
        service.AllowFirstCompletion.SetResult(true);
        var host = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, DataDrivenTargetFramework);
        Dictionary<string, string?> environment = new()
        {
            ["TF_BUILD"] = "true",
            ["SYSTEM_COLLECTIONURI"] = service.CollectionUri,
            ["SYSTEM_TEAMPROJECT"] = "project",
            ["SYSTEM_ACCESSTOKEN"] = "local-test-token",
            ["BUILD_BUILDID"] = "123",
            ["TESTINGPLATFORM_AZUREDEVOPS_TESTRUNID"] = null,
            ["TESTINGPLATFORM_AZUREDEVOPS_RESULTMAP"] = null,
            ["AZDO_DATA_ROWS"] = "plan-uid",
            ["AZDO_PLAN_CANCEL"] = "true",
            ["AZDO_NATIVE_RENDEZVOUS"] = "false",
            ["AZDO_RENDEZVOUS"] = directory.Path,
        };
        TestHostResult result = await host.ExecuteAsync(
            $"--timeout 15s --publish-azdo-test-results --publish-azdo-test-plan 1 --publish-azdo-test-configuration 1 --results-directory \"{directory.Path}\"",
            environment,
            cancellationToken: TestContext.CancellationToken);

        result.AssertExitCodeIs(ExitCode.TestSessionAborted);
        result.AssertOutputContainsSummary(failed: 0, passed: 1, skipped: 0, aborted: true);
        result.AssertOutputContains("Cancellation probe ready.");
        result.AssertOutputContains("Cancellation probe observed cancellation.");
        result.AssertOutputDoesNotContain("Executed: AzureDevOpsPlanDataRows.PlanTests.PlanFailure");
        Assert.AreSequenceEqual(
            new[]
            {
                (201, 10, "AzureDevOpsPlanDataRows.PlanTests.PlanPass", "Passed"),
                (301, 11, "AzureDevOpsPlanDataRows.PlanTests.PlanFailure", "NotExecuted"),
            },
            service.PlanResultUpdates
                .OrderBy(static update => update.PointId)
                .Select(static update => (update.PointId, update.TestCaseId, update.AutomatedTestName, update.Outcome)));
        Assert.AreSequenceEqual(new[] { 201, 301 }, service.PlanRunPointIds.Single().OrderBy(static pointId => pointId));
        Assert.AreEqual(1, service.PlanRunCount);
        Assert.AreEqual(1, service.AbortedRunCount);
        Assert.AreEqual(0, service.CompletedRunCount);
        Assert.AreEqual(0, service.RejectedResultCount);
    }

    [TestMethod]
    public async Task ShardsWithRetry_UpdateTheOriginalAzureDevOpsResult()
    {
        using TempDirectory directory = new();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromMinutes(3));
        CancellationToken token = cancellation.Token;
        await using AzureDevOpsService service = new();
        service.AllowFirstCompletion.SetResult(true);
        var host = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, DataDrivenTargetFramework);
        TestContext.WriteLine($"Packaged shard consumer: {host.DirectoryName}");
        Dictionary<string, string?> environment = new()
        {
            ["DOTNET_PROCESSOR_COUNT"] = "2",
            ["TF_BUILD"] = "true",
            ["SYSTEM_COLLECTIONURI"] = service.CollectionUri,
            ["SYSTEM_TEAMPROJECT"] = "project",
            ["SYSTEM_ACCESSTOKEN"] = "local-test-token",
            ["BUILD_BUILDID"] = "123",
            ["TESTINGPLATFORM_AZUREDEVOPS_TESTRUNID"] = null,
            ["TESTINGPLATFORM_AZUREDEVOPS_RESULTMAP"] = null,
            ["AZDO_DATA_ROWS"] = "true",
            ["AZDO_NATIVE_RENDEZVOUS"] = "false",
            ["AZDO_MODULE"] = "Shards",
            ["AZDO_RENDEZVOUS"] = directory.Path,
        };
        Task<TestHostResult> execution = host.ExecuteAsync(
            $"--publish-azdo-test-results --shard-count 2 --retry-failed-tests 1 --retry-failed-tests-delay 30s --filter \"FullyQualifiedName~AzureDevOpsShards\" --results-directory \"{directory.Path}\"",
            environment,
            cancellationToken: token);

        try
        {
            await WaitForMapAsync(directory.Path, "AzureDevOpsShards.FirstTests", token);
            File.WriteAllText(Path.Combine(directory.Path, "shard.release"), string.Empty);
            await WaitForMapAsync(directory.Path, "AzureDevOpsShards.ThirdTests", token);
            Assert.IsFalse(File.Exists(Path.Combine(directory.Path, "shard.retry")), "Both initial maps must be saved before the retry starts.");

            TestHostResult result = await execution;
            result.AssertExitCodeIs(ExitCode.Success);
            Assert.AreSequenceEqual(
                new[] { "AzureDevOpsShards.FirstTests.Flaky", "AzureDevOpsShards.ThirdTests.Passing" },
                service.TestIdentities.Select(identity => identity.AutomatedTestName).OrderBy(name => name, StringComparer.Ordinal));
            Assert.AreSequenceEqual(
                new[] { ("AzureDevOpsShards.FirstTests.Flaky", "Failed"), ("AzureDevOpsShards.ThirdTests.Passing", "Passed") },
                service.PublishedOutcomes.OrderBy(result => result.Name, StringComparer.Ordinal));
            Assert.AreEqual(1, service.CreatedRunCount);
            Assert.AreEqual(1, service.CompletedRunCount);
            Assert.AreEqual(0, service.RejectedResultCount);
            (string Name, string Outcome, string[] Attempts) retry = service.RetriedResults.Single();
            Assert.AreEqual("AzureDevOpsShards.FirstTests.Flaky", retry.Name);
            Assert.AreEqual("Passed", retry.Outcome);
            Assert.AreSequenceEqual(new[] { "Failed", "Passed" }, retry.Attempts);
            Assert.IsEmpty(Directory.GetFiles(directory.Path, "azdo-results.*", SearchOption.TopDirectoryOnly));
        }
        finally
        {
            File.WriteAllText(Path.Combine(directory.Path, "shard.release"), string.Empty);
            if (!execution.IsCompleted)
            {
                // The retry delay is 30 seconds; allow both attempts to stop before disposing the listener.
                if (await Task.WhenAny(execution, Task.Delay(TimeSpan.FromMinutes(1), CancellationToken.None)) != execution)
                {
                    TestContext.WriteLine("The child did not exit within the cleanup limit; canceling it.");
                    await cancellation.CancelAsync();
                }
            }

            await execution;
        }
    }

    private static async Task WaitForMapAsync(string directory, string testName, CancellationToken token)
    {
        while (true)
        {
            foreach (string path in Directory.GetFiles(directory, "azdo-results.*", SearchOption.TopDirectoryOnly))
            {
                if (!path.EndsWith(".tmp", StringComparison.Ordinal))
                {
                    try
                    {
                        await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        using StreamReader reader = new(stream);
                        if ((await reader.ReadToEndAsync(token)).Contains(testName, StringComparison.Ordinal))
                        {
                            return;
                        }
                    }
                    catch (FileNotFoundException)
                    {
                        // A retry can invalidate a map between enumeration and reading.
                    }
                }
            }

            await Task.Delay(50, token);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task NativeSdk_ParallelModulesPublishAllResultsAndPreserveFailureExitStatus(bool failingTests)
    {
        using TempDirectory directory = new();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        // Bound the rendezvous if the SDK stops launching concurrent modules, allowing loaded agents
        // ample time for three process startups and teardown.
        cancellation.CancelAfter(TimeSpan.FromMinutes(2));
        await using AzureDevOpsService service = new();
        service.AllowFirstCompletion.SetResult(true);
        var host = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        foreach (string module in new[] { "First", "Second", "Third" })
        {
            await directory.CopyDirectoryAsync(host.DirectoryName, Path.Combine(directory.Path, module), retainAttributes: !OperatingSystem.IsWindows());
        }

        // Optional overrides let the same packaged test exercise a servicing SDK without changing the
        // repository's toolchain or rebuilding its packages with that SDK.
        string muxer = Environment.GetEnvironmentVariable("TESTFX_AZDO_VALIDATION_DOTNET")
            ?? Path.Combine(RootFinder.Find(), ".dotnet", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        string? sdkVersion = Environment.GetEnvironmentVariable("TESTFX_AZDO_VALIDATION_SDK");
        string globalJson = sdkVersion is null
            ? """{"test":{"runner":"Microsoft.Testing.Platform"}}"""
            : JsonSerializer.Serialize(new { sdk = new { version = sdkVersion, rollForward = "disable" }, test = new { runner = "Microsoft.Testing.Platform" } });
        File.WriteAllText(Path.Combine(directory.Path, "global.json"), globalJson);
        Dictionary<string, string?> environment = new()
        {
            ["TF_BUILD"] = "true",
            ["SYSTEM_COLLECTIONURI"] = service.CollectionUri,
            ["SYSTEM_TEAMPROJECT"] = "project",
            ["SYSTEM_ACCESSTOKEN"] = "local-test-token",
            ["BUILD_BUILDID"] = "123",
            ["TESTINGPLATFORM_AZUREDEVOPS_TESTRUNID"] = null,
            ["TESTINGPLATFORM_AZUREDEVOPS_RESULTMAP"] = null,
            ["AZDO_DATA_ROWS"] = "false",
            ["AZDO_NATIVE_RENDEZVOUS"] = "true",
            ["AZDO_RENDEZVOUS"] = directory.Path,
            ["AZDO_FAIL"] = failingTests ? "true" : "false",
            ["DOTNET_ROOT"] = Path.GetDirectoryName(muxer),
        };
        TestInfrastructure.CommandLine command = new();
        int exitCode = await command.RunAsyncAndReturnExitCodeAsync(
            $"\"{muxer}\" test --test-modules \"{Path.Combine("*", AssetName + ".dll")}\" --max-parallel-test-modules 3 --publish-azdo-test-results --results-directory \"{directory.Path}\" --no-ansi --progress off",
            environmentVariables: environment,
            workingDirectory: directory.Path,
            cancellationToken: cancellation.Token);

        if (failingTests)
        {
            Assert.IsGreaterThan(0, exitCode, command.StandardOutput + command.ErrorOutput);
        }
        else
        {
            Assert.AreEqual((int)ExitCode.Success, exitCode, command.StandardOutput + command.ErrorOutput);
        }

        Assert.AreSequenceEqual(new[] { "First", "Second", "Third" }, service.TestNames.OrderBy(name => name, StringComparer.Ordinal));
        Assert.AreEqual(1, service.CreatedRunCount);
        Assert.AreEqual(1, service.CompletedRunCount);
        Assert.AreEqual(0, service.RejectedResultCount);
    }

    // Replaces the process-wide TestHost.MaxOutstandingExecutions semaphore, which would make concurrent
    // TestHost.ExecuteAsync calls release into the new instance (SemaphoreFullException), so it runs alone.
    [TestMethod]
    [DoNotParallelize]
    [DataRow(null, false)]
    [DataRow("1.0.0", false)]
    [DataRow("1.3.0", true)]
    public async Task ParallelModulesAndLateSuccessor_PublishEveryResultAndReportOversizedCoverage(string? protocolVersion, bool failingSuccessor)
    {
        using TempDirectory directory = new();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromMinutes(2));
        CancellationToken token = cancellation.Token;
        await using AzureDevOpsService service = new();
        var host = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);

        async Task RunModuleAsync(string module)
        {
            Dictionary<string, string?> environment = new()
            {
                ["TF_BUILD"] = "true",
                ["SYSTEM_COLLECTIONURI"] = service.CollectionUri,
                ["SYSTEM_TEAMPROJECT"] = "project",
                ["SYSTEM_ACCESSTOKEN"] = "local-test-token",
                ["BUILD_BUILDID"] = "123",
                ["TESTINGPLATFORM_AZUREDEVOPS_TESTRUNID"] = null,
                ["TESTINGPLATFORM_AZUREDEVOPS_RESULTMAP"] = null,
                ["AZDO_DATA_ROWS"] = "false",
                ["AZDO_MODULE"] = module,
                ["AZDO_NATIVE_RENDEZVOUS"] = "false",
                ["AZDO_RENDEZVOUS"] = directory.Path,
                ["AZDO_FAIL"] = module == "C" && failingSuccessor ? "true" : "false",
            };
            string arguments = $"--publish-azdo-test-results --results-directory \"{directory.Path}\"";
            ExitCode expectedExitCode = module == "C" && failingSuccessor ? ExitCode.AtLeastOneTestFailed : ExitCode.Success;
            if (protocolVersion is null)
            {
                TestHostResult result = await host.ExecuteAsync(arguments, environment, cancellationToken: token);
                TestContext.WriteLine($"Module {module}: {result}");
                result.AssertExitCodeIs(expectedExitCode);
                if (module == "B")
                {
                    result.AssertOutputContains("B.coverage");
                    result.AssertOutputContains("exceeds the limit");
                }
            }
            else
            {
                FakeDotnetTestSdkResult result = await FakeDotnetTestSdk.RunAsync(host, arguments, environment, protocolVersion, cancellationToken: token);
                TestContext.WriteLine($"Module {module}: {result.TestHostResult}");
                result.TestHostResult.AssertExitCodeIs(expectedExitCode);
                Assert.AreEqual(protocolVersion, result.NegotiatedProtocolVersion);
                string?[] warnings = [
                    .. result.MessagesWithSerializerId(DotnetTestPipeProtocol.SerializerIds.DisplayMessage)
                    .Select(message => DotnetTestPipeProtocol.DecodeDisplayMessageBody(message.Body))
                    .Where(message => message.Level == DotnetTestPipeProtocol.DisplayMessageLevels.Warning)
                    .Select(message => message.Text),
                ];
                if (protocolVersion == "1.0.0")
                {
                    Assert.IsEmpty(warnings, "Legacy SDKs must not receive unsupported display messages.");
                }
                else if (module == "B")
                {
                    Assert.Contains(warning => warning is not null && warning.Contains("B.coverage") && warning.Contains("exceeds the limit"), warnings);
                }
            }
        }

        List<Task> modules = [];
        // Rendezvous needs overlapping hosts even on single-core agents. This test runs serialized while
        // temporarily raising the shared infrastructure limit, and restore it after every child exits.
        int previousProcessLimit = TestInfrastructure.TestHost.MaxOutstandingExecutions;
        TestInfrastructure.TestHost.MaxOutstandingExecutions = Math.Max(3, previousProcessLimit);
        try
        {
            modules.Add(RunModuleAsync("A"));
            await WaitForFileAsync(Path.Combine(directory.Path, "A.ready"), token);
            modules.Add(RunModuleAsync("B"));
            await WaitForFileAsync(Path.Combine(directory.Path, "B.ready"), token);
            File.WriteAllText(Path.Combine(directory.Path, "A.release"), string.Empty);
            await service.FirstResultPublished.Task.WaitAsync(token);
            File.WriteAllText(Path.Combine(directory.Path, "B.release"), string.Empty);
            await service.FirstCompletionStarted.Task.WaitAsync(token);

            // Launch a real shipping test host while completion is held at the HTTP boundary.
            modules.Add(RunModuleAsync("C"));
            await WaitForFileAsync(Path.Combine(directory.Path, "C.started"), token);
            service.AllowFirstCompletion.TrySetResult(true);
            await Task.WhenAll(modules);

            Assert.AreSequenceEqual(new[] { "A", "B", "C" }, service.TestNames.OrderBy(name => name, StringComparer.Ordinal));
            Assert.AreEqual(2, service.CreatedRunCount);
            Assert.AreEqual(2, service.CompletedRunCount);
            (string fileName, long size) = Assert.ContainsSingle(service.Attachments);
            Assert.AreEqual("A.coverage", fileName);
            Assert.AreEqual(34_360_600L, size);
            Assert.AreEqual(0, service.RejectedResultCount);
            Assert.IsFalse(File.Exists(Path.Combine(directory.Path, "azdo-runid.123.owner")));
            Assert.IsFalse(File.Exists(Path.Combine(directory.Path, "azdo-runid.123.json")));
        }
        finally
        {
            service.AllowFirstCompletion.TrySetResult(true);
            await cancellation.CancelAsync();
            try
            {
                await Task.WhenAll(modules);
            }
            catch (OperationCanceledException)
            {
                // Release every child process before removing its rendezvous directory.
            }
            finally
            {
                TestInfrastructure.TestHost.MaxOutstandingExecutions = previousProcessLimit;
            }
        }
    }

    private static async Task WaitForFileAsync(string path, CancellationToken cancellationToken)
    {
        while (!File.Exists(path))
        {
            await Task.Delay(50, cancellationToken);
        }
    }

    private sealed class AzureDevOpsService : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cancellation = new();
        private readonly ConcurrentBag<Task> _requests = [];
        private readonly ConcurrentDictionary<int, string> _states = new();
        private readonly ConcurrentBag<string> _testNames = [];
        private readonly ConcurrentBag<(string AutomatedTestName, string TestCaseTitle)> _testIdentities = [];
        private readonly ConcurrentDictionary<(int RunId, int ResultId), string> _namesByResult = new();
        private readonly ConcurrentDictionary<string, string> _canonicalMetadata = new();
        private readonly ConcurrentBag<(string Name, string Outcome)> _publishedOutcomes = [];
        private readonly ConcurrentBag<(string Name, string Outcome, string[] Attempts)> _retriedResults = [];
        private readonly ConcurrentBag<(string FileName, long Size)> _attachments = [];
        private readonly ConcurrentDictionary<int, int[]> _planRunPointIds = new();
        private readonly ConcurrentBag<int> _planRunPlanIds = [];
        private readonly ConcurrentDictionary<(int RunId, int ResultId), (int PointId, int TestCaseId, string AutomatedTestName)> _planRunResults = new();
        private readonly ConcurrentBag<(int PointId, int TestCaseId, string AutomatedTestName, string Outcome)> _planResultUpdates = [];
        private readonly ConcurrentBag<int> _requestedSuites = [];
        private readonly Task _acceptLoop;
        private int _nextRunId;
        private int _nextResultId;
        private int _rejectedResultCount;

        public AzureDevOpsService()
        {
            _listener.Start();
            CollectionUri = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/";
            _acceptLoop = AcceptAsync();
        }

        public string CollectionUri { get; }

        public TaskCompletionSource<bool> FirstResultPublished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> FirstCompletionStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> AllowFirstCompletion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IEnumerable<string> TestNames => _testNames;

        public IEnumerable<(string AutomatedTestName, string TestCaseTitle)> TestIdentities => _testIdentities;

        public IEnumerable<KeyValuePair<string, string>> CanonicalMetadata => _canonicalMetadata;

        public IEnumerable<(string Name, string Outcome)> PublishedOutcomes => _publishedOutcomes;

        public IEnumerable<(string Name, string Outcome, string[] Attempts)> RetriedResults => _retriedResults;

        public int CompletedRunCount => _states.Count(state => state.Value == "Completed");

        public int AbortedRunCount => _states.Count(state => state.Value == "Aborted");

        public int CreatedRunCount => _states.Count;

        public IEnumerable<(string FileName, long Size)> Attachments => _attachments;

        public IEnumerable<int> RequestedSuites => _requestedSuites;

        public IEnumerable<int[]> PlanRunPointIds => _planRunPointIds.Values;

        public IEnumerable<int> PlanRunPlanIds => _planRunPlanIds;

        public IEnumerable<(int PointId, int TestCaseId, string AutomatedTestName, string Outcome)> PlanResultUpdates => _planResultUpdates;

        public int PlanRunCount => _planRunPointIds.Count;

        public int RejectedResultCount => _rejectedResultCount;

        public async ValueTask DisposeAsync()
        {
            await _cancellation.CancelAsync();
            try
            {
                await _acceptLoop;
            }
            catch (OperationCanceledException)
            {
                // Stopping an idle accept is expected.
            }

            try
            {
                await Task.WhenAll(_requests);
            }
            catch (OperationCanceledException)
            {
                // A deliberately held completion is canceled during cleanup.
            }
            finally
            {
                _listener.Stop();
                _cancellation.Dispose();
            }
        }

        private async Task AcceptAsync()
        {
            while (true)
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(_cancellation.Token);
                _requests.Add(HandleAsync(client));
            }
        }

        private async Task HandleAsync(TcpClient client)
        {
            using (client)
            {
                NetworkStream stream = client.GetStream();
                List<byte> headerBytes = [];
                byte[] next = new byte[1];
                while (true)
                {
                    await stream.ReadExactlyAsync(next, _cancellation.Token);
                    headerBytes.Add(next[0]);
                    if (headerBytes.Count >= 4 && headerBytes[^4] == 13 && headerBytes[^3] == 10 && headerBytes[^2] == 13 && headerBytes[^1] == 10)
                    {
                        break;
                    }

                    if (headerBytes.Count > 16 * 1024)
                    {
                        throw new InvalidOperationException("Unexpectedly large HTTP headers.");
                    }
                }

                string[] headers = Encoding.ASCII.GetString([.. headerBytes]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                string[] request = headers[0].Split(' ');
                string? lengthHeader = headers.FirstOrDefault(header => header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
                int length = lengthHeader is null
                    ? 0
                    : int.Parse(lengthHeader["Content-Length:".Length..], CultureInfo.InvariantCulture);
                if (length is < 0 or > 64 * 1024 * 1024)
                {
                    throw new InvalidOperationException("Unexpected HTTP body length.");
                }

                byte[] body = new byte[length];
                if (length > 0)
                {
                    await stream.ReadExactlyAsync(body, _cancellation.Token);
                }

                using JsonDocument json = length > 0 ? JsonDocument.Parse(body) : JsonDocument.Parse("{}");
                (int status, string payload) = await RespondAsync(request[0], request[1].Split('?')[0], json.RootElement);
                byte[] responseBody = Encoding.UTF8.GetBytes(payload);
                byte[] responseHeaders = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Response\r\nContent-Type: application/json\r\nContent-Length: {responseBody.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(responseHeaders, _cancellation.Token);
                await stream.WriteAsync(responseBody, _cancellation.Token);
            }
        }

        private async Task<(int Status, string Payload)> RespondAsync(string method, string path, JsonElement body)
        {
            string[] segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 6 && segments[1] == "_apis" && segments[2] == "testplan" && segments[3] == "Plans" && segments[5] == "Suites" && method == "GET")
            {
                return (200, """{"value":[{"id":2},{"id":3}]}""");
            }

            if (segments.Length == 8 && segments[1] == "_apis" && segments[2] == "testplan" && segments[3] == "Plans" && segments[5] == "Suites" && segments[7] == "TestCase" && method == "GET")
            {
                int suiteId = int.Parse(segments[6], CultureInfo.InvariantCulture);
                _requestedSuites.Add(suiteId);
                object[] testCases = suiteId switch
                {
                    2 =>
                    [
                        CreatePlanTestCase(10, "PlanPass", (201, 1), (202, 2)),
                    ],
                    3 =>
                    [
                        CreatePlanTestCase(11, "PlanFailure", (301, 1)),
                    ],
                    _ => [],
                };
                return (200, JsonSerializer.Serialize(new { value = testCases }));
            }

            if (segments.Length == 4 && method == "POST")
            {
                int id = Interlocked.Increment(ref _nextRunId);
                _states[id] = "InProgress";
                if (body.TryGetProperty("plan", out JsonElement plan) && TryParseIdentifier(plan, out int planId))
                {
                    int[] pointIds = [.. body.GetProperty("pointIds").EnumerateArray().Select(static pointId => pointId.GetInt32())];
                    _planRunPointIds[id] = pointIds;
                    _planRunPlanIds.Add(planId);
                    foreach (int pointId in pointIds)
                    {
                        (int testCaseId, string automatedTestName) = pointId switch
                        {
                            201 => (10, "AzureDevOpsPlanDataRows.PlanTests.PlanPass"),
                            301 => (11, "AzureDevOpsPlanDataRows.PlanTests.PlanFailure"),
                            _ => throw new InvalidOperationException($"Unexpected Test Plan point: {pointId}"),
                        };
                        int resultId = Interlocked.Increment(ref _nextResultId);
                        _planRunResults[(id, resultId)] = (pointId, testCaseId, automatedTestName);
                    }

                    return (200, JsonSerializer.Serialize(new { id, plan = new { id = planId } }));
                }

                return (200, JsonSerializer.Serialize(new { id }));
            }

            int runId = int.Parse(segments[4], CultureInfo.InvariantCulture);
            if (segments.Length == 5 && method == "PATCH")
            {
                if (runId == 1)
                {
                    FirstCompletionStarted.TrySetResult(true);
                    await AllowFirstCompletion.Task.WaitAsync(_cancellation.Token);
                }

                _states[runId] = body.GetProperty("state").GetString()!;
                return (200, "{}");
            }

            if (segments.Length == 6 && segments[5] == "results" && method == "GET")
            {
                object[] results =
                [
                    .. _planRunResults
                    .Where(result => result.Key.RunId == runId)
                    .Select(result => new
                    {
                        id = result.Key.ResultId,
                        testPoint = new { id = result.Value.PointId },
                        testCase = new { id = result.Value.TestCaseId },
                        testCaseRevision = 1,
                        testCaseTitle = result.Value.AutomatedTestName,
                    }),
                ];
                return (200, JsonSerializer.Serialize(new { count = results.Length, value = results }));
            }

            if (segments.Length == 6 && segments[5] == "results" && method == "POST")
            {
                if (_states[runId] != "InProgress")
                {
                    Interlocked.Add(ref _rejectedResultCount, body.GetArrayLength());
                    return (400, """{"message":"The run is already completed."}""");
                }

                var results = body.EnumerateArray().Select(result =>
                {
                    string testCaseTitle = result.GetProperty("testCaseTitle").GetString()!;
                    string automatedTestName = result.GetProperty("automatedTestName").GetString()!;
                    _testNames.Add(testCaseTitle);
                    _testIdentities.Add((automatedTestName, testCaseTitle));
                    _publishedOutcomes.Add((automatedTestName, result.GetProperty("outcome").GetString()!));
                    int id = Interlocked.Increment(ref _nextResultId);
                    _namesByResult[(runId, id)] = automatedTestName;
                    return new { id, automatedTestName };
                }).ToArray();
                FirstResultPublished.TrySetResult(true);
                return (200, JsonSerializer.Serialize(new { count = results.Length, value = results }));
            }

            if (segments.Length == 6 && segments[5] == "results" && method == "PATCH")
            {
                if (_planRunPointIds.ContainsKey(runId))
                {
                    foreach (JsonElement result in body.EnumerateArray())
                    {
                        int resultId = result.GetProperty("id").GetInt32();
                        (int pointId, int testCaseId, string automatedTestName) = _planRunResults[(runId, resultId)];
                        int publishedPointId = int.Parse(result.GetProperty("testPoint").GetProperty("id").GetString()!, CultureInfo.InvariantCulture);
                        int publishedTestCaseId = int.Parse(result.GetProperty("testCase").GetProperty("id").GetString()!, CultureInfo.InvariantCulture);
                        string publishedName = result.GetProperty("automatedTestName").GetString()!;
                        Assert.AreEqual(pointId, publishedPointId);
                        Assert.AreEqual(testCaseId, publishedTestCaseId);
                        Assert.AreEqual(automatedTestName, publishedName);
                        _planResultUpdates.Add((pointId, testCaseId, publishedName, result.GetProperty("outcome").GetString()!));
                    }

                    return (200, "{}");
                }

                List<object> results = [];
                foreach (JsonElement result in body.EnumerateArray())
                {
                    int id = result.GetProperty("id").GetInt32();
                    string automatedTestName = _namesByResult[(runId, id)];
                    if (result.TryGetProperty("automatedTestName", out JsonElement publishedName))
                    {
                        Assert.AreEqual(automatedTestName, publishedName.GetString());
                    }

                    if (result.TryGetProperty("subResults", out JsonElement subResults) && subResults.ValueKind == JsonValueKind.Array)
                    {
                        _retriedResults.Add((
                            automatedTestName,
                            result.GetProperty("outcome").GetString()!,
                            [.. subResults.EnumerateArray().Select(subResult => subResult.GetProperty("outcome").GetString()!)]));
                        results.Add(new
                        {
                            id,
                            automatedTestName,
                            subResults = subResults.EnumerateArray().Select(subResult => new
                            {
                                id = 1000 + subResult.GetProperty("sequenceId").GetInt32(),
                                sequenceId = subResult.GetProperty("sequenceId").GetInt32(),
                            }).ToArray(),
                        });
                        continue;
                    }

                    _canonicalMetadata[automatedTestName] = result.GetProperty("comment").GetString()!;
                    results.Add(new { id, automatedTestName });
                }

                return (200, JsonSerializer.Serialize(new { count = results.Count, value = results }));
            }

            if (segments.Length == 6 && segments[5] == "attachments" && method == "POST")
            {
                _attachments.Add((body.GetProperty("fileName").GetString()!, body.GetProperty("stream").GetBytesFromBase64().LongLength));
                return (200, "{}");
            }

            throw new InvalidOperationException($"Unexpected Azure DevOps request: {method} {path}");
        }

        private static object CreatePlanTestCase(int testCaseId, string methodName, params (int PointId, int ConfigurationId)[] assignments)
        {
            string automatedTestName = $"AzureDevOpsPlanDataRows.PlanTests.{methodName}";
            return new
            {
                workItem = new
                {
                    id = testCaseId,
                    name = methodName,
                    workItemFields = new object[]
                    {
                        new Dictionary<string, string> { ["Microsoft.VSTS.TCM.AutomationStatus"] = "Automated" },
                        new Dictionary<string, string> { ["Microsoft.VSTS.TCM.AutomatedTestName"] = automatedTestName },
                        new Dictionary<string, string> { ["Microsoft.VSTS.TCM.AutomatedTestStorage"] = $"{AssetName.ToLowerInvariant()}.dll" },
                        new Dictionary<string, string> { ["Microsoft.VSTS.TCM.AutomatedTestId"] = "0b0c3c1e-0e0e-4c3a-8a4d-6e1d1c3b8f10" },
                    },
                },
                pointAssignments = assignments.Select(static assignment => new { id = assignment.PointId, configurationId = assignment.ConfigurationId }),
            };
        }

        private static bool TryParseIdentifier(JsonElement element, out int identifier)
        {
            identifier = 0;
            return element.ValueKind == JsonValueKind.Object
                && element.TryGetProperty("id", out JsonElement value)
                && (value.ValueKind == JsonValueKind.Number
                    ? value.TryGetInt32(out identifier)
                    : value.ValueKind == JsonValueKind.String
                        && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out identifier));
        }
    }

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        private const string Sources = """
#file AzureDevOpsLivePublishing.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
    <OutputType>Exe</OutputType>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <LangVersion>preview</LangVersion>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.Testing.Extensions.AzureDevOpsReport" Version="$MicrosoftTestingPlatformVersion$" />
    <PackageReference Include="Microsoft.Testing.Extensions.Retry" Version="$MicrosoftTestingPlatformVersion$" />
    <PackageReference Include="MSTest.TestAdapter" Version="$MSTestVersion$" />
    <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
  </ItemGroup>
</Project>

#file Program.cs
using Microsoft.Testing.Extensions;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.TestHost;
using Microsoft.VisualStudio.TestTools.UnitTesting;

bool nativeRendezvous = Environment.GetEnvironmentVariable("AZDO_NATIVE_RENDEZVOUS") == "true";
string? dataRowsMode = Environment.GetEnvironmentVariable("AZDO_DATA_ROWS");
bool dataRows = dataRowsMode == "true";
bool planUidFramework = dataRowsMode == "plan-uid";
string module = nativeRendezvous
    ? new DirectoryInfo(AppContext.BaseDirectory).Name
    : Environment.GetEnvironmentVariable("AZDO_MODULE")!;
string rendezvous = Environment.GetEnvironmentVariable("AZDO_RENDEZVOUS")!;
if (!dataRows && !planUidFramework)
{
    File.WriteAllText(Path.Combine(rendezvous, $"{module}.started"), string.Empty);
}
ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
if (planUidFramework)
{
    builder.RegisterTestFramework(_ => new TestFrameworkCapabilities(), (_, _) => new PlanUidFramework());
}
else if (dataRows)
{
    builder.AddMSTest(() => [typeof(AzureDevOpsDataRows.AuthenticationTests).Assembly]);
}
else
{
    builder.RegisterTestFramework(_ => new TestFrameworkCapabilities(), (_, _) => new Framework(module, rendezvous, nativeRendezvous));
}
builder.AddAzureDevOpsProvider();
builder.AddRetryProvider();
using ITestApplication app = await builder.BuildAsync();
return await app.RunAsync();

sealed class Framework(string module, string rendezvous, bool nativeRendezvous) : ITestFramework, IDataProducer
{
    public string Uid => nameof(Framework);
    public string Version => "1.0.0";
    public string DisplayName => nameof(Framework);
    public string Description => nameof(Framework);
    public Type[] DataTypesProduced => [typeof(TestNodeUpdateMessage), typeof(SessionFileArtifact)];
    public Task<bool> IsEnabledAsync() => Task.FromResult(true);
    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context)
        => Task.FromResult(new CreateTestSessionResult { IsSuccess = true });
    public Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context)
        => Task.FromResult(new CloseTestSessionResult { IsSuccess = true });
    public async Task ExecuteRequestAsync(ExecuteRequestContext context)
    {
        File.WriteAllText(Path.Combine(rendezvous, $"{module}.ready"), string.Empty);
        if (nativeRendezvous)
        {
            // Session-start publishing has registered every module before its framework writes ready.
            // No publisher can finish until all three have acquired the same active run.
            string[] modules = ["First", "Second", "Third"];
            while (modules.Any(name => !File.Exists(Path.Combine(rendezvous, $"{name}.ready"))))
            {
                await Task.Delay(50, context.CancellationToken);
            }
        }
        else if (module != "C")
        {
            while (!File.Exists(Path.Combine(rendezvous, $"{module}.release")))
            {
                await Task.Delay(50, context.CancellationToken);
            }
        }

        SessionUid session = new(module);
        IProperty state = Environment.GetEnvironmentVariable("AZDO_FAIL") == "true"
            ? new FailedTestNodeStateProperty(new InvalidOperationException("Intentional test failure"))
            : PassedTestNodeStateProperty.CachedInstance;
        await context.MessageBus.PublishAsync(this, new TestNodeUpdateMessage(session, new TestNode
        {
            Uid = new TestNodeUid(module),
            DisplayName = module,
            Properties = new PropertyBag(state),
        }));
        if (module is "A" or "B")
        {
            string path = Path.Combine(rendezvous, $"{module}.coverage");
            using (FileStream file = File.OpenWrite(path))
            {
                file.SetLength(module == "B" ? (75L * 1024 * 1024) + 1 : 34_360_600L);
            }
            await context.MessageBus.PublishAsync(this, new SessionFileArtifact(session, new FileInfo(path), "coverage"));
        }
        context.Complete();
    }
}

sealed class PlanUidFramework : ITestFramework, IDataProducer
{
    public string Uid => nameof(PlanUidFramework);
    public string Version => "1.0.0";
    public string DisplayName => nameof(PlanUidFramework);
    public string Description => nameof(PlanUidFramework);
    public Type[] DataTypesProduced => [typeof(TestNodeUpdateMessage)];
    public Task<bool> IsEnabledAsync() => Task.FromResult(true);
    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context)
        => Task.FromResult(new CreateTestSessionResult { IsSuccess = true });
    public Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context)
        => Task.FromResult(new CloseTestSessionResult { IsSuccess = true });
    public async Task ExecuteRequestAsync(ExecuteRequestContext context)
    {
        TestExecutionRequest request = (TestExecutionRequest)context.Request;
        TestNodeUidListFilter filter = (TestNodeUidListFilter)request.Filter;
        (string Uid, string DisplayName, IProperty State)[] tests =
        [
            ("AzureDevOpsPlanDataRows.PlanTests.PlanPass", "Friendly passing test", PassedTestNodeStateProperty.CachedInstance),
            ("AzureDevOpsPlanDataRows.PlanTests.PlanFailure", "Friendly failing test", new FailedTestNodeStateProperty(new InvalidOperationException("Intentional planned test failure"))),
            ("AzureDevOpsPlanDataRows.PlanTests.Unassociated", "Unassociated test", PassedTestNodeStateProperty.CachedInstance),
        ];
        foreach ((string uid, string displayName, IProperty state) in tests)
        {
            if (!filter.TestNodeUids.Any(testUid => testUid.Value == uid))
            {
                continue;
            }

            Console.WriteLine($"Executed: {uid}");
            await context.MessageBus.PublishAsync(this, new TestNodeUpdateMessage(request.Session.SessionUid, new TestNode
            {
                Uid = new TestNodeUid(uid),
                DisplayName = displayName,
                Properties = new PropertyBag(state),
            }));
            if (Environment.GetEnvironmentVariable("AZDO_PLAN_CANCEL") == "true")
            {
                Console.WriteLine("Cancellation probe ready.");
                try
                {
                    await Task.Delay(Timeout.Infinite, context.CancellationToken);
                }
                catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
                {
                    Console.WriteLine("Cancellation probe observed cancellation.");
                    context.Complete();
                    return;
                }
            }
        }

        context.Complete();
    }
}

#file AuthenticationTests.cs
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AzureDevOpsDataRows;

[TestClass]
public sealed class AuthenticationTests
{
    [TestMethod(UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Unfold)]
    [DataRow("nonExistentUser", "password")]
    [DataRow("administrator", "wrongPassword")]
    public void Unfolded(string username, string password)
        => Assert.AreNotEqual(username, password);

    [TestMethod(UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Fold)]
    [DataRow("nonExistentUser", "password")]
    [DataRow("administrator", "wrongPassword")]
    public void Folded(string username, string password)
        => Assert.AreNotEqual(username, password);

    [TestMethod]
    [DataRow(1)]
    [DataRow(2, DisplayName = "1")]
    public void Collision(int value)
        => Assert.IsGreaterThan(0, value);

    [TestMethod]
    public void Ordinary()
    {
    }
}

#file PlanTests.cs
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AzureDevOpsPlanDataRows;

[TestClass]
public sealed class PlanTests
{
    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void PlanPass(int value)
        => Assert.IsGreaterThan(0, value);

    [TestMethod]
    public void PlanFailure()
    {
        if (Environment.GetEnvironmentVariable("AZDO_PLAN_FAIL") == "true")
        {
            Assert.Fail("Intentional planned test failure.");
        }
    }
}

#file ShardTests.cs
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AzureDevOpsShards;

[TestClass]
public sealed class FirstTests
{
    [TestMethod]
    public async Task Flaky()
    {
        string directory = Environment.GetEnvironmentVariable("AZDO_RENDEZVOUS")!;
        string first = Path.Combine(directory, "shard.first");
        if (File.Exists(first))
        {
            File.WriteAllText(Path.Combine(directory, "shard.retry"), string.Empty);
            return;
        }

        File.WriteAllText(first, string.Empty);
        while (!File.Exists(Path.Combine(directory, "shard.third")))
        {
            await Task.Delay(50);
        }

        Assert.Fail("First attempt fails intentionally.");
    }
}

[TestClass]
public sealed class ThirdTests
{
    [TestMethod]
    public async Task Passing()
    {
        string directory = Environment.GetEnvironmentVariable("AZDO_RENDEZVOUS")!;
        File.WriteAllText(Path.Combine(directory, "shard.third"), string.Empty);
        while (!File.Exists(Path.Combine(directory, "shard.release")))
        {
            await Task.Delay(50);
        }
    }
}
""";

        public string TargetAssetPath => GetAssetPath(AssetName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (AssetName, AssetName,
            Sources.PatchTargetFrameworks(TargetFrameworks.NetCurrent, DataDrivenTargetFramework)
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion)
                .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion));
    }
}
