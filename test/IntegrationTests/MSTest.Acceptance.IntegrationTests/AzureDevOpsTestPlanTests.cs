// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

using Microsoft.Testing.Platform.Acceptance.IntegrationTests;
using Microsoft.Testing.Platform.Acceptance.IntegrationTests.Helpers;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.TestInfrastructure;

namespace MSTest.Acceptance.IntegrationTests;

/// <summary>
/// Runs a packed MSTest consumer against a local Azure Test Plans service to prove that MSTest test identities
/// (nested and inherited classes, display names, ignored tests, class initialization failures and data rows)
/// select and publish the associated test points.
/// </summary>
[TestClass]
public sealed class AzureDevOpsTestPlanTests : AcceptanceTestBase<AzureDevOpsTestPlanTests.TestAssetFixture>
{
    private const string AssetName = "MSTestAzureDevOpsTestPlan";
    private const string Storage = "mstestazuredevopstestplan.dll";

    private static readonly PlanTestCase[] PlanTestCases =
    [
        new(2, 20, "PlanSample.OuterTests+NestedTests.NestedPass", (201, 1), (202, 2)),
        new(2, 21, "PlanSample.DerivedTests.InheritedPass", (211, 1)),
        new(2, 22, "PlanSample.PlanTests.DisplayNamedPass", (221, 1)),
        new(3, 30, "PlanSample.PlanTests.IgnoredTest", (301, 1)),
        new(3, 31, "PlanSample.ClassInitializeFailureTests.BlockedByClassInitialize", (311, 1)),
        new(3, 32, "PlanSample.PlanTests.DataDriven", (321, 1), (322, 2)),
        new(4, 40, "PlanSample.PlanTests.OtherSuitePass", (401, 1)),
    ];

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task TestPlan_RunsOnlyAssociatedMSTestTestsAndPublishesTheirOutcomes()
    {
        await using AzureTestPlansService service = new(PlanTestCases);
        TestHostResult result = await RunAsync(service, "--publish-azdo-test-plan 7 --publish-azdo-test-configuration 1");

        result.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);

        // NotInPlan and BaseOnly would fail if they ran, and the configuration 2 points must not be published.
        result.AssertOutputContainsSummary(failed: 2, passed: 5, skipped: 1);
        Assert.AreSequenceEqual(
            new[]
            {
                (201, 20, "PlanSample.OuterTests+NestedTests.NestedPass", "Passed"),
                (211, 21, "PlanSample.DerivedTests.InheritedPass", "Passed"),
                (221, 22, "PlanSample.PlanTests.DisplayNamedPass", "Passed"),
                (301, 30, "PlanSample.PlanTests.IgnoredTest", "NotExecuted"),
                (311, 31, "PlanSample.ClassInitializeFailureTests.BlockedByClassInitialize", "Failed"),
                (321, 32, "PlanSample.PlanTests.DataDriven", "Failed"),
                (401, 40, "PlanSample.PlanTests.OtherSuitePass", "Passed"),
            },
            service.ResultUpdates.OrderBy(static update => update.PointId).Select(static update => (update.PointId, update.TestCaseId, update.AutomatedTestName, update.Outcome)));
        Assert.AreSequenceEqual(new[] { 2, 3, 4 }, service.RequestedSuites.Order());
        Assert.AreSequenceEqual(new[] { 201, 211, 221, 301, 311, 321, 401 }, Assert.ContainsSingle(service.RunPointIds).Order());
        Assert.AreSequenceEqual(new[] { "Completed" }, service.RunStates);
    }

    [TestMethod]
    public async Task TestPlan_SuiteSelectionRunsAndPublishesOnlyThatSuite()
    {
        await using AzureTestPlansService service = new(PlanTestCases);
        TestHostResult result = await RunAsync(service, "--publish-azdo-test-plan 7 --publish-azdo-test-configuration 1 --publish-azdo-test-suite 2");

        result.AssertExitCodeIs(ExitCode.Success);
        result.AssertOutputContainsSummary(failed: 0, passed: 3, skipped: 0);
        Assert.AreSequenceEqual(
            new[]
            {
                (201, 20, "PlanSample.OuterTests+NestedTests.NestedPass", "Passed"),
                (211, 21, "PlanSample.DerivedTests.InheritedPass", "Passed"),
                (221, 22, "PlanSample.PlanTests.DisplayNamedPass", "Passed"),
            },
            service.ResultUpdates.OrderBy(static update => update.PointId).Select(static update => (update.PointId, update.TestCaseId, update.AutomatedTestName, update.Outcome)));
        Assert.AreSequenceEqual(new[] { 2 }, service.RequestedSuites);
        Assert.AreSequenceEqual(new[] { 201, 211, 221 }, Assert.ContainsSingle(service.RunPointIds).Order());
        Assert.AreSequenceEqual(new[] { "Completed" }, service.RunStates);
    }

    [TestMethod]
    public async Task TestPlan_RetryThatEventuallyPassesPublishesPassed()
    {
        await using AzureTestPlansService service = new([new(5, 50, "PlanSample.PlanTests.RetryPass", (501, 1))]);
        TestHostResult result = await RunAsync(service, "--publish-azdo-test-plan 7 --publish-azdo-test-configuration 1");

        result.AssertExitCodeIs(ExitCode.Success);
        result.AssertOutputContainsSummary(failed: 0, passed: 1, skipped: 0);
        Assert.AreSequenceEqual(
            new[] { (501, 50, "PlanSample.PlanTests.RetryPass", "Passed") },
            service.ResultUpdates.Select(static update => (update.PointId, update.TestCaseId, update.AutomatedTestName, update.Outcome)));
        Assert.AreSequenceEqual(new[] { "Completed" }, service.RunStates);
        JsonElement run = Assert.ContainsSingle(service.RunRequests);
        JsonElement pipeline = run.GetProperty("pipelineReference");
        Assert.AreEqual(123, pipeline.GetProperty("pipelineId").GetInt32());
        Assert.AreEqual("Build", pipeline.GetProperty("stageReference").GetProperty("stageName").GetString());
        Assert.AreEqual(2, pipeline.GetProperty("stageReference").GetProperty("attempt").GetInt32());
        Assert.AreEqual("RunTests", pipeline.GetProperty("phaseReference").GetProperty("phaseName").GetString());
        Assert.AreEqual(3, pipeline.GetProperty("phaseReference").GetProperty("attempt").GetInt32());
        Assert.AreEqual("Test", pipeline.GetProperty("jobReference").GetProperty("jobName").GetString());
        Assert.AreEqual(4, pipeline.GetProperty("jobReference").GetProperty("attempt").GetInt32());
    }

    private async Task<TestHostResult> RunAsync(AzureTestPlansService service, string planArguments)
    {
        var host = TestHost.LocateFrom(AssetFixture.GetAssetPath(AssetName), AssetName, TargetFrameworks.NetCurrent);
        return await host.ExecuteAsync(
            $"--publish-azdo-test-results {planArguments}",
            new Dictionary<string, string?>
            {
                ["TF_BUILD"] = "true",
                ["SYSTEM_COLLECTIONURI"] = service.CollectionUri,
                ["SYSTEM_TEAMPROJECT"] = "project",
                ["SYSTEM_ACCESSTOKEN"] = "local-test-token",
                ["BUILD_BUILDID"] = "123",
                ["SYSTEM_STAGENAME"] = "Build",
                ["SYSTEM_STAGEATTEMPT"] = "2",
                ["SYSTEM_PHASENAME"] = "RunTests",
                ["SYSTEM_PHASEATTEMPT"] = "3",
                ["SYSTEM_JOBNAME"] = "Test",
                ["SYSTEM_JOBATTEMPT"] = "4",
                ["TESTINGPLATFORM_AZUREDEVOPS_TESTRUNID"] = null,
                ["TESTINGPLATFORM_AZUREDEVOPS_RESULTMAP"] = null,
            },
            cancellationToken: TestContext.CancellationToken);
    }

    private sealed record PlanTestCase(int SuiteId, int TestCaseId, string AutomatedTestName, params (int PointId, int ConfigurationId)[] Points);

    /// <summary>
    /// A minimal loopback implementation of the Azure Test Plans and Test Runs REST endpoints used by plan publishing.
    /// </summary>
    private sealed class AzureTestPlansService : IAsyncDisposable
    {
        private readonly PlanTestCase[] _testCases;
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cancellation = new();
        private readonly ConcurrentBag<Task> _requests = [];
        private readonly ConcurrentQueue<int> _requestedSuites = new();
        private readonly ConcurrentQueue<int[]> _runPointIds = new();
        private readonly ConcurrentQueue<JsonElement> _runRequests = new();
        private readonly ConcurrentQueue<string> _runStates = new();
        private readonly ConcurrentDictionary<int, (int PointId, int TestCaseId, string AutomatedTestName)> _runResults = new();
        private readonly ConcurrentQueue<(int PointId, int TestCaseId, string AutomatedTestName, string Outcome)> _resultUpdates = new();
        private readonly Task _acceptLoop;

        public AzureTestPlansService(PlanTestCase[] testCases)
        {
            _testCases = testCases;
            _listener.Start();
            CollectionUri = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/";
            _acceptLoop = AcceptAsync();
        }

        public string CollectionUri { get; }

        public IEnumerable<int> RequestedSuites => _requestedSuites;

        public IEnumerable<int[]> RunPointIds => _runPointIds;

        public IEnumerable<JsonElement> RunRequests => _runRequests;

        public IEnumerable<string> RunStates => _runStates;

        public IEnumerable<(int PointId, int TestCaseId, string AutomatedTestName, string Outcome)> ResultUpdates => _resultUpdates;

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
                while (headerBytes.Count < 4 || headerBytes[^4] != 13 || headerBytes[^3] != 10 || headerBytes[^2] != 13 || headerBytes[^1] != 10)
                {
                    await stream.ReadExactlyAsync(next, _cancellation.Token);
                    headerBytes.Add(next[0]);
                    if (headerBytes.Count > 16 * 1024)
                    {
                        throw new InvalidOperationException("Unexpectedly large HTTP headers.");
                    }
                }

                string[] headers = Encoding.ASCII.GetString([.. headerBytes]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                string[] requestLine = headers[0].Split(' ');
                string? lengthHeader = headers.FirstOrDefault(static header => header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
                int length = lengthHeader is null ? 0 : int.Parse(lengthHeader["Content-Length:".Length..], CultureInfo.InvariantCulture);
                byte[] body = new byte[length];
                if (length > 0)
                {
                    await stream.ReadExactlyAsync(body, _cancellation.Token);
                }

                using var json = JsonDocument.Parse(length > 0 ? body : "{}"u8.ToArray());
                string payload = Respond(requestLine[0], requestLine[1].Split('?')[0], json.RootElement);
                byte[] responseBody = Encoding.UTF8.GetBytes(payload);
                byte[] responseHeaders = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {responseBody.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(responseHeaders, _cancellation.Token);
                await stream.WriteAsync(responseBody, _cancellation.Token);
            }
        }

        private string Respond(string method, string path, JsonElement body)
        {
            string[] segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

            // {project}/_apis/testplan/Plans/{plan}/Suites[/{suite}/TestCase]
            if (method == "GET" && segments is [_, "_apis", "testplan", "Plans", "7", "Suites"])
            {
                return JsonSerializer.Serialize(new { value = _testCases.Select(static testCase => testCase.SuiteId).Distinct().Select(static id => new { id }) });
            }

            if (method == "GET" && segments is [_, "_apis", "testplan", "Plans", "7", "Suites", string suite, "TestCase"])
            {
                int suiteId = int.Parse(suite, CultureInfo.InvariantCulture);
                _requestedSuites.Enqueue(suiteId);
                return JsonSerializer.Serialize(new { value = _testCases.Where(testCase => testCase.SuiteId == suiteId).Select(CreateTestCase) });
            }

            // {project}/_apis/test/runs[/{run}[/results]]
            if (method == "POST" && segments is [_, "_apis", "test", "runs"])
            {
                Assert.AreEqual("7", body.GetProperty("plan").GetProperty("id").GetString());
                _runRequests.Enqueue(body.Clone());
                int[] pointIds = [.. body.GetProperty("pointIds").EnumerateArray().Select(static pointId => pointId.GetInt32())];
                _runPointIds.Enqueue(pointIds);
                foreach (int pointId in pointIds)
                {
                    PlanTestCase testCase = _testCases.Single(testCase => testCase.Points.Any(point => point.PointId == pointId));
                    _runResults[1000 + pointId] = (pointId, testCase.TestCaseId, testCase.AutomatedTestName);
                }

                return JsonSerializer.Serialize(new { id = 1, plan = new { id = 7 } });
            }

            if (method == "GET" && segments is [_, "_apis", "test", "runs", "1", "results"])
            {
                return JsonSerializer.Serialize(new
                {
                    value = _runResults.Select(static result => new
                    {
                        id = result.Key,
                        testPoint = new { id = result.Value.PointId },
                        testCase = new { id = result.Value.TestCaseId },
                        testCaseRevision = 1,
                        testCaseTitle = result.Value.AutomatedTestName,
                    }),
                });
            }

            if (method == "PATCH" && segments is [_, "_apis", "test", "runs", "1", "results"])
            {
                foreach (JsonElement result in body.EnumerateArray())
                {
                    (int pointId, int testCaseId, string automatedTestName) = _runResults[result.GetProperty("id").GetInt32()];
                    Assert.AreEqual(pointId.ToString(CultureInfo.InvariantCulture), result.GetProperty("testPoint").GetProperty("id").GetString());
                    Assert.AreEqual(testCaseId.ToString(CultureInfo.InvariantCulture), result.GetProperty("testCase").GetProperty("id").GetString());
                    Assert.AreEqual(automatedTestName, result.GetProperty("automatedTestName").GetString());
                    Assert.AreEqual(Storage, result.GetProperty("automatedTestStorage").GetString());
                    _resultUpdates.Enqueue((pointId, testCaseId, automatedTestName, result.GetProperty("outcome").GetString()!));
                }

                return "{}";
            }

            if (method == "PATCH" && segments is [_, "_apis", "test", "runs", "1"])
            {
                _runStates.Enqueue(body.GetProperty("state").GetString()!);
                return "{}";
            }

            throw new InvalidOperationException($"Unexpected Azure DevOps request: {method} {path}");
        }

        private static object CreateTestCase(PlanTestCase testCase)
            => new
            {
                workItem = new
                {
                    id = testCase.TestCaseId,
                    name = testCase.AutomatedTestName,
                    workItemFields = new object[]
                    {
                        new Dictionary<string, string> { ["Microsoft.VSTS.TCM.AutomationStatus"] = "Automated" },
                        new Dictionary<string, string> { ["Microsoft.VSTS.TCM.AutomatedTestName"] = testCase.AutomatedTestName },
                        new Dictionary<string, string> { ["Microsoft.VSTS.TCM.AutomatedTestStorage"] = Storage },
                        new Dictionary<string, string> { ["Microsoft.VSTS.TCM.AutomatedTestId"] = "0b0c3c1e-0e0e-4c3a-8a4d-6e1d1c3b8f10" },
                    },
                },
                pointAssignments = testCase.Points.Select(static point => new { id = point.PointId, configurationId = point.ConfigurationId }),
            };
    }

    public sealed class TestAssetFixture : TestAssetFixtureBase
    {
        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (AssetName, AssetName,
            Sources
                .PatchCodeWithReplace("$TargetFramework$", TargetFrameworks.NetCurrent)
                .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion)
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion));

        private const string Sources = """
#file MSTestAzureDevOpsTestPlan.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$TargetFramework$</TargetFramework>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <GenerateTestingPlatformEntryPoint>false</GenerateTestingPlatformEntryPoint>
    <LangVersion>preview</LangVersion>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="MSTest.TestAdapter" Version="$MSTestVersion$" />
    <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
    <PackageReference Include="Microsoft.Testing.Platform" Version="$MicrosoftTestingPlatformVersion$" />
    <PackageReference Include="Microsoft.Testing.Extensions.AzureDevOpsReport" Version="$MicrosoftTestingPlatformVersion$" />
  </ItemGroup>
</Project>

#file Program.cs
using Microsoft.Testing.Extensions;
using Microsoft.Testing.Platform.Builder;
using Microsoft.VisualStudio.TestTools.UnitTesting;

ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
builder.AddMSTest(() => new[] { typeof(PlanSample.PlanTests).Assembly });
builder.AddAzureDevOpsProvider();
using ITestApplication app = await builder.BuildAsync();
return await app.RunAsync();

#file PlanTests.cs
using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PlanSample;

[TestClass]
public sealed class PlanTests
{
    private static int s_attempt;

    [TestMethod]
    [Retry(1, MillisecondsDelayBetweenRetries = 0)]
    public void RetryPass() => Assert.IsGreaterThan(1, System.Threading.Interlocked.Increment(ref s_attempt));

    [TestMethod("A friendly display name")]
    public void DisplayNamedPass() { }

    [TestMethod]
    [Ignore("Not ready yet")]
    public void IgnoredTest() => throw new InvalidOperationException("An ignored test must not run.");

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void DataDriven(int value) => Assert.AreEqual(1, value);

    [TestMethod]
    public void OtherSuitePass() { }

    [TestMethod]
    public void NotInPlan() => throw new InvalidOperationException("A test without a selected point must not run.");
}

public static class OuterTests
{
    [TestClass]
    public sealed class NestedTests
    {
        [TestMethod]
        public void NestedPass() { }
    }
}

[TestClass]
public abstract class BaseTests
{
    [TestMethod]
    public void InheritedPass() { }
}

[TestClass]
public sealed class DerivedTests : BaseTests
{
}

[TestClass]
public sealed class ClassInitializeFailureTests
{
    [ClassInitialize]
    public static void Initialize(TestContext context) => throw new InvalidOperationException("Class initialization failed.");

    [TestMethod]
    public void BlockedByClassInitialize() { }
}
""";
    }
}
