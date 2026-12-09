// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Net.Http;

using Microsoft.Testing.Extensions.AzureDevOpsReport;
using Microsoft.Testing.Extensions.AzureDevOpsReport.Resources;
using Microsoft.Testing.Extensions.Reporting;
using Microsoft.Testing.Extensions.UnitTests.Helpers;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.CommandLine;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.OutputDevice;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.TestHost;

using Moq;

using AggregatedOutcome = Microsoft.Testing.Extensions.AzureDevOpsReport.AzureDevOpsTestPlanPublisher.AggregatedOutcome;

namespace Microsoft.Testing.Extensions.UnitTests;

#pragma warning disable TPEXP // Test execution filter providers are experimental.

[TestClass]
public sealed class AzureDevOpsTestPlanTests
{
    private const string Storage = "plansample.dll";
    private const string AutomatedTestId = "0b0c3c1e-0e0e-4c3a-8a4d-6e1d1c3b8f10";

    [TestMethod]
    public async Task ValidateCommandLineOptionsAsync_ReturnsInvalid_WhenSuiteIsUsedWithoutPlanAsync()
    {
        ValidationResult result = await ValidateAsync(new() { [AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestSuiteOptionName] = ["2"] }).ConfigureAwait(false);

        Assert.AreEqual(AzureDevOpsResources.PublishAzdoTestPlanSubOptionsRequireTestPlan, result.ErrorMessage);
    }

    [TestMethod]
    public async Task ValidateCommandLineOptionsAsync_ReturnsInvalid_WhenConfigurationIsUsedWithoutPlanAsync()
    {
        ValidationResult result = await ValidateAsync(new() { [AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestConfigurationOptionName] = ["1"] }).ConfigureAwait(false);

        Assert.AreEqual(AzureDevOpsResources.PublishAzdoTestPlanSubOptionsRequireTestPlan, result.ErrorMessage);
    }

    [TestMethod]
    public async Task ValidateCommandLineOptionsAsync_ReturnsInvalid_WhenPlanIsUsedWithoutPublishingResultsAsync()
    {
        ValidationResult result = await ValidateAsync(new() { [AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestPlanOptionName] = ["1"] }).ConfigureAwait(false);

        Assert.AreEqual(AzureDevOpsResources.PublishAzdoTestPlanRequiresPublishAzdoTestResults, result.ErrorMessage);
    }

    [TestMethod]
    public async Task ValidateCommandLineOptionsAsync_ReturnsInvalid_WhenPlanIsUsedWithoutConfigurationAsync()
    {
        ValidationResult result = await ValidateAsync(new()
        {
            [AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestResultsOptionName] = [],
            [AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestPlanOptionName] = ["1"],
        }).ConfigureAwait(false);

        Assert.AreEqual(AzureDevOpsResources.PublishAzdoTestPlanRequiresConfiguration, result.ErrorMessage);
    }

    [TestMethod]
    public async Task ValidateCommandLineOptionsAsync_ReturnsInvalid_WhenPlanIsCombinedWithRetryAsync()
    {
        ValidationResult result = await ValidateAsync(new()
        {
            [AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestResultsOptionName] = [],
            [AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestPlanOptionName] = ["1"],
            [AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestConfigurationOptionName] = ["1"],
            [AzureDevOpsCommandLineOptions.RetryFailedTestsOptionName] = ["2"],
        }).ConfigureAwait(false);

        Assert.AreEqual(AzureDevOpsResources.PublishAzdoTestPlanConflictsWithRetry, result.ErrorMessage);
    }

    [TestMethod]
    public async Task ValidateCommandLineOptionsAsync_ReturnsValid_WhenPlanSuiteAndConfigurationArePublishedAsync()
    {
        ValidationResult result = await ValidateAsync(new()
        {
            [AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestResultsOptionName] = [],
            [AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestPlanOptionName] = ["1"],
            [AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestSuiteOptionName] = ["2", "3"],
            [AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestConfigurationOptionName] = ["1"],
        }).ConfigureAwait(false);

        Assert.IsTrue(result.IsValid, result.ErrorMessage);
    }

    [TestMethod]
    [DataRow(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestPlanOptionName, "0")]
    [DataRow(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestPlanOptionName, "-1")]
    [DataRow(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestConfigurationOptionName, "+1")]
    [DataRow(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestSuiteOptionName, "abc")]
    public async Task ValidateOptionArgumentsAsync_ReturnsInvalid_WhenIdentifierIsNotPositiveAsync(string optionName, string argument)
    {
        AzureDevOpsCommandLineProvider provider = new();
        CommandLineOption option = provider.GetCommandLineOptions().Single(o => o.Name == optionName);

        ValidationResult result = await provider.ValidateOptionArgumentsAsync(option, [argument]).ConfigureAwait(false);

        Assert.AreEqual(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidAzureDevOpsIdentifier, argument, optionName), result.ErrorMessage);
    }

    [TestMethod]
    public async Task ValidateOptionArgumentsAsync_ReturnsInvalid_WhenSuiteIsRepeatedAsync()
    {
        AzureDevOpsCommandLineProvider provider = new();
        CommandLineOption option = provider.GetCommandLineOptions().Single(o => o.Name == AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestSuiteOptionName);

        ValidationResult result = await provider.ValidateOptionArgumentsAsync(option, ["2", "2"]).ConfigureAwait(false);

        Assert.AreEqual(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidAzureDevOpsIdentifier, "2", option.Name), result.ErrorMessage);
    }

    [TestMethod]
    public void SelectPoints_ReturnsAssignedPoints_WhenTestCaseIsAutomatedForThisModule()
    {
        AzureDevOpsPlanTestCase testCase = CreateTestCase(4, "PlanSample.PlanTests.Selected", new AzureDevOpsPlanPointAssignment(1, 1));

        AzureDevOpsSelectedTestPoint[] points = [.. AzureDevOpsTestPlanSelection.SelectPoints(testCase, 2, 1, Storage)];

        Assert.HasCount(1, points);
        Assert.AreEqual(new AzureDevOpsSelectedTestPoint(2, 4, 1, "PlanSample.PlanTests.Selected", Storage, AutomatedTestId), points[0]);
    }

    [TestMethod]
    public void SelectPoints_ReturnsNothing_WhenTestCaseIsNotAutomatedOrBelongsToAnotherModule()
    {
        AzureDevOpsPlanTestCase planned = CreateTestCase(4, "PlanSample.PlanTests.Selected", new AzureDevOpsPlanPointAssignment(1, 1)) with { AutomationStatus = "Planned" };
        AzureDevOpsPlanTestCase otherModule = CreateTestCase(5, "Other.Tests.Test", new AzureDevOpsPlanPointAssignment(2, 1)) with { AutomatedTestStorage = "other.dll" };
        AzureDevOpsPlanTestCase blankName = CreateTestCase(6, " ", new AzureDevOpsPlanPointAssignment(3, 1));

        Assert.IsEmpty(AzureDevOpsTestPlanSelection.SelectPoints(planned, 2, 1, Storage));
        Assert.IsEmpty(AzureDevOpsTestPlanSelection.SelectPoints(otherModule, 2, 1, Storage));
        Assert.IsEmpty(AzureDevOpsTestPlanSelection.SelectPoints(blankName, 2, 1, Storage));
    }

    [TestMethod]
    public void SelectPoints_Throws_WhenAutomatedTestIdIsNotAGuid()
    {
        AzureDevOpsPlanTestCase testCase = CreateTestCase(4, "PlanSample.PlanTests.Selected", new AzureDevOpsPlanPointAssignment(1, 1)) with { AutomatedTestId = "not-a-guid" };

        InvalidOperationException exception = Assert.ThrowsExactly<InvalidOperationException>(() => AzureDevOpsTestPlanSelection.SelectPoints(testCase, 2, 1, Storage));

        Assert.AreEqual(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanInvalidAutomatedTestId, 4), exception.Message);
    }

    [TestMethod]
    public void SelectPoints_KeepsOnlyRequestedConfiguration()
    {
        AzureDevOpsPlanTestCase testCase = CreateTestCase(4, "PlanSample.PlanTests.Selected", new AzureDevOpsPlanPointAssignment(10, 1), new AzureDevOpsPlanPointAssignment(11, 2));

        AzureDevOpsSelectedTestPoint[] points = [.. AzureDevOpsTestPlanSelection.SelectPoints(testCase, 2, 2, Storage)];

        Assert.HasCount(1, points);
        Assert.AreEqual(11, points[0].PointId);
    }

    [TestMethod]
    public async Task ResolveAsync_SelectsPointsOfEverySuiteOnce_WhenNoSuiteIsRequestedAsync()
    {
        FakeTestPlanClient client = new();
        client.Suites[1] = [2, 3];
        client.TestCases[2] = [CreateTestCase(4, "PlanSample.PlanTests.Selected", new AzureDevOpsPlanPointAssignment(1, 1))];
        client.TestCases[3] =
        [
            CreateTestCase(4, "PlanSample.PlanTests.Selected", new AzureDevOpsPlanPointAssignment(1, 1)),
            CreateTestCase(5, "PlanSample.PlanTests.Other", new AzureDevOpsPlanPointAssignment(7, 1)),
        ];

        AzureDevOpsResolvedTestPlan plan = await CreateSelection(client, plan: "1", configuration: "1").ResolveAsync(TestExecutionRequestKind.Run, CancellationToken.None).ConfigureAwait(false);

        Assert.AreEqual(1, plan.PlanId);
        Assert.AreSequenceEqual(new[] { 2, 3 }, plan.SuiteIds.ToArray());
        Assert.AreSequenceEqual(new[] { (2, 4, 1), (3, 5, 7) }, plan.Points.Select(static p => (p.SuiteId, p.TestCaseId, p.PointId)).ToArray());
        Assert.AreSequenceEqual(new[] { "PlanSample.PlanTests.Selected", "PlanSample.PlanTests.Other" }, plan.TestNames.ToArray());
        Assert.AreSequenceEqual(new[] { 2, 3 }, client.RequestedSuites);
    }

    [TestMethod]
    public async Task ResolveAsync_ReadsOnlyRequestedSuitesAsync()
    {
        FakeTestPlanClient client = new();
        client.Suites[1] = [2, 3];
        client.TestCases[3] = [CreateTestCase(5, "PlanSample.PlanTests.Other", new AzureDevOpsPlanPointAssignment(7, 1))];

        AzureDevOpsResolvedTestPlan plan = await CreateSelection(client, plan: "1", suites: ["3"], configuration: "1").ResolveAsync(TestExecutionRequestKind.Run, CancellationToken.None).ConfigureAwait(false);

        Assert.AreEqual(7, plan.Points.Single().PointId);
        Assert.AreSequenceEqual(new[] { 3 }, client.RequestedSuites);
    }

    [TestMethod]
    public async Task ResolveAsync_Throws_WhenRequestedSuiteIsNotInPlanAsync()
    {
        FakeTestPlanClient client = new();
        client.Suites[1] = [2];

        InvalidOperationException exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => CreateSelection(client, plan: "1", suites: ["9"], configuration: "1").ResolveAsync(TestExecutionRequestKind.Run, CancellationToken.None)).ConfigureAwait(false);

        Assert.AreEqual(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanUnknownSuite, 9, 1), exception.Message);
        Assert.IsEmpty(client.RequestedSuites);
    }

    [TestMethod]
    public async Task ResolveAsync_Throws_WhenNoPointMatchesThisModuleAsync()
    {
        FakeTestPlanClient client = new();
        client.Suites[1] = [2];
        client.TestCases[2] = [CreateTestCase(5, "Other.Tests.Test", new AzureDevOpsPlanPointAssignment(7, 1)) with { AutomatedTestStorage = "other.dll" }];

        InvalidOperationException exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => CreateSelection(client, plan: "1", configuration: "1").ResolveAsync(TestExecutionRequestKind.Run, CancellationToken.None)).ConfigureAwait(false);

        Assert.AreEqual(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanNoMatchingPoints, Storage), exception.Message);
    }

    [TestMethod]
    public async Task GetFilterAsync_ReturnsNull_WhenNoPlanIsRequestedAsync()
    {
        FakeTestPlanClient client = new();
        AzureDevOpsTestPlanFilterProvider provider = new(CreateSelection(client, plan: null), Mock.Of<IOutputDevice>(), Mock.Of<ITestApplicationProcessExitCode>());

        ITestExecutionFilter? filter = await provider.GetFilterAsync(new TestExecutionFilterContext(TestExecutionRequestKind.Run, TestExecutionRequestOrigin.Console), CancellationToken.None).ConfigureAwait(false);

        Assert.IsNull(filter);
        Assert.IsFalse(await provider.IsEnabledAsync().ConfigureAwait(false));
    }

    [TestMethod]
    public async Task GetFilterAsync_ReturnsPlanTestNamesAsync()
    {
        FakeTestPlanClient client = new();
        client.Suites[1] = [2];
        client.TestCases[2] =
        [
            CreateTestCase(4, "PlanSample.PlanTests.Selected", new AzureDevOpsPlanPointAssignment(1, 1)),
            CreateTestCase(5, "PlanSample.PlanTests.Other", new AzureDevOpsPlanPointAssignment(7, 1)),
        ];
        AzureDevOpsTestPlanFilterProvider provider = new(CreateSelection(client, plan: "1", configuration: "1"), Mock.Of<IOutputDevice>(), Mock.Of<ITestApplicationProcessExitCode>());

        ITestExecutionFilter? filter = await provider.GetFilterAsync(new TestExecutionFilterContext(TestExecutionRequestKind.Run, TestExecutionRequestOrigin.Console), CancellationToken.None).ConfigureAwait(false);

        TestNodeUidListFilter uidFilter = Assert.IsInstanceOfType<TestNodeUidListFilter>(filter);
        Assert.AreSequenceEqual(new[] { "PlanSample.PlanTests.Selected", "PlanSample.PlanTests.Other" }, uidFilter.TestNodeUids.Select(static uid => uid.Value).ToArray());
    }

    [TestMethod]
    public async Task GetFilterAsync_Throws_WhenRequestComesFromServerModeAsync()
    {
        FakeTestPlanClient client = new();
        AzureDevOpsTestPlanFilterProvider provider = new(CreateSelection(client, plan: "1", configuration: "1"), Mock.Of<IOutputDevice>(), Mock.Of<ITestApplicationProcessExitCode>());

        InvalidOperationException exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => provider.GetFilterAsync(new TestExecutionFilterContext(TestExecutionRequestKind.Run, TestExecutionRequestOrigin.Server), CancellationToken.None)).ConfigureAwait(false);

        Assert.AreEqual(AzureDevOpsResources.AzureDevOpsTestPlanServerModeNotSupported, exception.Message);
        Assert.IsEmpty(client.RequestedSuites);
    }

    [TestMethod]
    public async Task GetFilterAsync_ReportsFailureAndReturnsEmptyFilter_WhenPlanCannotBeResolvedAsync()
    {
        FakeTestPlanClient client = new();
        client.Suites[1] = [2];
        Mock<ITestApplicationProcessExitCode> exitCode = new();
        exitCode.Setup(x => x.SetTestAdapterTestSessionFailureAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        AzureDevOpsTestPlanFilterProvider provider = new(CreateSelection(client, plan: "1", suites: ["9"], configuration: "1"), Mock.Of<IOutputDevice>(), exitCode.Object);

        ITestExecutionFilter? filter = await provider.GetFilterAsync(
            new TestExecutionFilterContext(TestExecutionRequestKind.Run, TestExecutionRequestOrigin.Console), CancellationToken.None).ConfigureAwait(false);

        string reason = string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanUnknownSuite, 9, 1);
        string error = string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanSelectionFailed, 1, reason);
        Assert.IsEmpty(Assert.IsInstanceOfType<TestNodeUidListFilter>(filter).TestNodeUids);
        exitCode.Verify(x => x.SetTestAdapterTestSessionFailureAsync(error, CancellationToken.None), Times.Once);
    }

    [TestMethod]
    public async Task GetFilterAsync_ReportsFailureAndReturnsEmptyFilter_WhenPlanServiceIsUnavailableAsync()
    {
        Mock<IAzureDevOpsTestPlanClient> client = new();
        client.Setup(x => x.GetTestSuiteIdsAsync(It.IsAny<AzureDevOpsPublishConfiguration>(), 1, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Service unavailable"));
        Mock<ITestApplicationProcessExitCode> exitCode = new();
        exitCode.Setup(x => x.SetTestAdapterTestSessionFailureAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        AzureDevOpsTestPlanFilterProvider provider = new(CreateSelection(client.Object, plan: "1", configuration: "1"), Mock.Of<IOutputDevice>(), exitCode.Object);

        ITestExecutionFilter? filter = await provider.GetFilterAsync(
            new TestExecutionFilterContext(TestExecutionRequestKind.Run, TestExecutionRequestOrigin.Console), CancellationToken.None).ConfigureAwait(false);

        string error = string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanSelectionFailed, 1, "Service unavailable");
        Assert.IsEmpty(Assert.IsInstanceOfType<TestNodeUidListFilter>(filter).TestNodeUids);
        exitCode.Verify(x => x.SetTestAdapterTestSessionFailureAsync(error, CancellationToken.None), Times.Once);
    }

    [TestMethod]
    public async Task GetFilterAsync_PropagatesCancellation_WhenPlanResolutionIsCanceledAsync()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        Mock<IAzureDevOpsTestPlanClient> client = new();
        client.Setup(x => x.GetTestSuiteIdsAsync(It.IsAny<AzureDevOpsPublishConfiguration>(), 1, cancellation.Token))
            .Returns(Task.FromCanceled<IReadOnlyList<int>>(cancellation.Token));
        Mock<ITestApplicationProcessExitCode> exitCode = new();
        AzureDevOpsTestPlanFilterProvider provider = new(CreateSelection(client.Object, plan: "1", configuration: "1"), Mock.Of<IOutputDevice>(), exitCode.Object);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => provider.GetFilterAsync(new TestExecutionFilterContext(TestExecutionRequestKind.Run, TestExecutionRequestOrigin.Console), cancellation.Token)).ConfigureAwait(false);

        exitCode.Verify(x => x.SetTestAdapterTestSessionFailureAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public void CreateUpdates_MapsOutcomesToPointsAndPublishesMissingTestsAsNotExecuted()
    {
        AzureDevOpsResolvedTestPlan plan = CreatePlan(
            new AzureDevOpsSelectedTestPoint(2, 4, 1, "Tests.Passing", Storage, AutomatedTestId),
            new AzureDevOpsSelectedTestPoint(2, 5, 2, "Tests.Missing", Storage, AutomatedTestId),
            new AzureDevOpsSelectedTestPoint(3, 5, 3, "Tests.Missing", Storage, AutomatedTestId));
        Dictionary<string, AggregatedOutcome> outcomes = new() { ["Tests.Passing"] = new(AzureDevOpsLivePublishingConstants.PassedTestOutcome, 12, null, null) };

        IReadOnlyList<AzureDevOpsPlanResultUpdate> updates = AzureDevOpsTestPlanPublisher.CreateUpdates(plan, outcomes, out IReadOnlyList<string> missingTests);

        Assert.AreSequenceEqual(
            new[]
            {
                (1, 4, AzureDevOpsLivePublishingConstants.PassedTestOutcome, 12L, "Tests.Passing"),
                (2, 5, AzureDevOpsLivePublishingConstants.NotExecutedTestOutcome, 0L, "Tests.Missing"),
                (3, 5, AzureDevOpsLivePublishingConstants.NotExecutedTestOutcome, 0L, "Tests.Missing"),
            },
            updates.Select(static u => (u.Result.PointId, u.Result.TestCaseId, u.Outcome, u.DurationInMs, u.AutomatedTestName)).ToArray());
        Assert.AreSequenceEqual(new[] { "Tests.Missing" }, missingTests.ToArray());
    }

    [TestMethod]
    public void BindResults_ReplacesPlaceholdersWithRunResultOfSamePoint()
    {
        AzureDevOpsPlanResultUpdate first = CreateUpdate(pointId: 1);
        AzureDevOpsPlanResultUpdate second = CreateUpdate(pointId: 2);
        AzureDevOpsPlanRunResult runResult1 = new(100, 1, 4, 3, "Selected");
        AzureDevOpsPlanRunResult runResult2 = new(101, 2, 5, 1, "Other");

        IReadOnlyList<AzureDevOpsPlanResultUpdate> bound = AzureDevOpsTestPlanPublisher.BindResults([first, second], [runResult2, runResult1]);

        Assert.AreEqual(runResult1, bound[0].Result);
        Assert.AreEqual(runResult2, bound[1].Result);
        Assert.AreEqual(first.Outcome, bound[0].Outcome);
    }

    [TestMethod]
    public void BindResults_Throws_WhenRunHasNoResultForAPoint()
    {
        InvalidOperationException exception = Assert.ThrowsExactly<InvalidOperationException>(
            () => AzureDevOpsTestPlanPublisher.BindResults([CreateUpdate(pointId: 1)], [new AzureDevOpsPlanRunResult(100, 9, 4, 1, null)]));

        Assert.AreEqual(AzureDevOpsResources.AzureDevOpsLivePublishingInvalidResponse, exception.Message);
    }

    [TestMethod]
    public void AggregatedOutcome_KeepsWorstOutcomeAndSumsDurations()
    {
        AggregatedOutcome outcome = AggregatedOutcome.From(CreateResult(AzureDevOpsLivePublishingConstants.PassedTestOutcome, 5, null))
            .Add(CreateResult(AzureDevOpsLivePublishingConstants.FailedTestOutcome, 7, "row 2 failed"))
            .Add(CreateResult(AzureDevOpsLivePublishingConstants.NotExecutedTestOutcome, 11, "row 3 skipped"))
            .Add(CreateResult(AzureDevOpsLivePublishingConstants.PassedTestOutcome, 13, null));

        Assert.AreEqual(new AggregatedOutcome(AzureDevOpsLivePublishingConstants.FailedTestOutcome, 36, "row 2 failed", null), outcome);
    }

    [TestMethod]
    public async Task OnTestSessionFinishingAsync_PublishesAccumulatedPointResultsForRun()
    {
        FakeTestPlanClient client = new();
        client.Suites[1] = [2];
        client.TestCases[2] = [CreateTestCase(4, "PlanSample.PlanTests.Selected", new AzureDevOpsPlanPointAssignment(11, 1))];
        client.RunResults = [new AzureDevOpsPlanRunResult(101, 11, 4, 3, "Selected")];
        AzureDevOpsTestPlanSelection selection = CreateSelection(client, plan: "1", configuration: "1");
        await selection.ResolveAsync(TestExecutionRequestKind.Run, CancellationToken.None).ConfigureAwait(false);

        Mock<IOutputDevice> outputDevice = new();
        outputDevice.Setup(value => value.DisplayAsync(It.IsAny<IOutputDeviceDataProducer>(), It.IsAny<IOutputDeviceData>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        Mock<ITestApplicationProcessExitCode> processExitCode = new();
        processExitCode.SetupGet(value => value.HasTestAdapterTestSessionFailure).Returns(false);
        processExitCode.Setup(value => value.GetProcessExitCode()).Returns(0);
        using CiReporterFixture fixture = new();
        AzureDevOpsTestPlanPublisher publisher = new(selection, client, outputDevice.Object, processExitCode.Object, Mock.Of<ILoggerFactory>(), fixture.Clock.Object);
        CiReporterFixture.Session session = new();

        await publisher.OnTestSessionStartingAsync(session).ConfigureAwait(false);
        fixture.Now = fixture.Now.AddHours(1);
        await publisher.ConsumeAsync(null!, CiReporterFixture.Update("PlanSample.PlanTests.Selected", new PassedTestNodeStateProperty()), CancellationToken.None).ConfigureAwait(false);

        Assert.IsEmpty(client.CreatedRuns);
        Assert.IsEmpty(client.UpdatedResults);
        Assert.IsEmpty(client.UpdatedRunStates);

        await publisher.OnTestSessionFinishingAsync(session).ConfigureAwait(false);
        await ((IAsyncCleanableExtension)publisher).CleanupAsync().ConfigureAwait(false);

        (int planId, int[] pointIds) = Assert.ContainsSingle(client.CreatedRuns);
        Assert.AreEqual(1, planId);
        Assert.AreEqual(CiReporterFixture.Epoch, client.StartedDate);
        Assert.AreSequenceEqual(new[] { 11 }, pointIds);
        AzureDevOpsPlanResultUpdate update = Assert.ContainsSingle(client.UpdatedResults);
        Assert.AreEqual(new AzureDevOpsPlanRunResult(101, 11, 4, 3, "Selected"), update.Result);
        Assert.AreEqual(AzureDevOpsLivePublishingConstants.PassedTestOutcome, update.Outcome);
        Assert.AreSequenceEqual(new[] { (73, AzureDevOpsLivePublishingConstants.CompletedTestRunState) }, client.UpdatedRunStates.ToArray());
    }

    [TestMethod]
    public async Task CleanupAsync_PublishesPartialResultsAsAborted_WhenSessionFinishingIsSkipped()
    {
        FakeTestPlanClient client = new();
        client.Suites[1] = [2];
        client.TestCases[2] =
        [
            CreateTestCase(4, "PlanSample.PlanTests.First", new AzureDevOpsPlanPointAssignment(11, 1)),
            CreateTestCase(5, "PlanSample.PlanTests.Second", new AzureDevOpsPlanPointAssignment(12, 1)),
        ];
        client.RunResults =
        [
            new AzureDevOpsPlanRunResult(101, 11, 4, 3, "First"),
            new AzureDevOpsPlanRunResult(102, 12, 5, 3, "Second"),
        ];
        AzureDevOpsTestPlanSelection selection = CreateSelection(client, plan: "1", configuration: "1");
        await selection.ResolveAsync(TestExecutionRequestKind.Run, CancellationToken.None).ConfigureAwait(false);
        using CiReporterFixture fixture = new();
        AzureDevOpsTestPlanPublisher publisher = new(selection, client, fixture.Output.Object, fixture.ExitCode.Object, fixture.LoggerFactory.Object, fixture.Clock.Object);
        using CancellationTokenSource cancellation = new();
        CiReporterFixture.Session session = new(cancellation.Token);

        await publisher.OnTestSessionStartingAsync(session).ConfigureAwait(false);
        await publisher.ConsumeAsync(null!, CiReporterFixture.Update("PlanSample.PlanTests.First", new PassedTestNodeStateProperty()), CancellationToken.None).ConfigureAwait(false);
        cancellation.Cancel();
        await ((IAsyncCleanableExtension)publisher).CleanupAsync().ConfigureAwait(false);
        await ((IAsyncCleanableExtension)publisher).CleanupAsync().ConfigureAwait(false);

        Assert.HasCount(1, client.CreatedRuns);
        Assert.AreSequenceEqual(
            new[]
            {
                (11, AzureDevOpsLivePublishingConstants.PassedTestOutcome),
                (12, AzureDevOpsLivePublishingConstants.NotExecutedTestOutcome),
            },
            client.UpdatedResults.OrderBy(static update => update.Result.PointId).Select(static update => (update.Result.PointId, update.Outcome)));
        Assert.AreSequenceEqual(new[] { (73, AzureDevOpsLivePublishingConstants.AbortedTestRunState) }, client.UpdatedRunStates);
    }

    [TestMethod]
    public async Task CleanupAsync_DoesNotPublish_WhenSessionDidNotStart()
    {
        FakeTestPlanClient client = new();
        client.Suites[1] = [2];
        client.TestCases[2] = [CreateTestCase(4, "PlanSample.PlanTests.Selected", new AzureDevOpsPlanPointAssignment(11, 1))];
        AzureDevOpsTestPlanSelection selection = CreateSelection(client, plan: "1", configuration: "1");
        await selection.ResolveAsync(TestExecutionRequestKind.Run, CancellationToken.None).ConfigureAwait(false);
        using CiReporterFixture fixture = new();
        AzureDevOpsTestPlanPublisher publisher = new(selection, client, fixture.Output.Object, fixture.ExitCode.Object, fixture.LoggerFactory.Object, fixture.Clock.Object);

        await ((IAsyncCleanableExtension)publisher).CleanupAsync().ConfigureAwait(false);

        Assert.IsEmpty(client.CreatedRuns);
    }

    [TestMethod]
    public async Task PublicationFailure_AbortsCreatedRunWithIndependentToken()
    {
        CancellationToken publicationToken = default;
        FakeTestPlanClient client = new()
        {
            GetResults = token =>
            {
                publicationToken = token;
                return Task.FromException<IReadOnlyList<AzureDevOpsPlanRunResult>>(new OperationCanceledException(token));
            },
        };
        client.Suites[1] = [2];
        client.TestCases[2] = [CreateTestCase(4, "PlanSample.PlanTests.Selected", new AzureDevOpsPlanPointAssignment(11, 1))];
        AzureDevOpsTestPlanSelection selection = CreateSelection(client, plan: "1", configuration: "1");
        await selection.ResolveAsync(TestExecutionRequestKind.Run, CancellationToken.None).ConfigureAwait(false);
        using CiReporterFixture fixture = new();
        AzureDevOpsTestPlanPublisher publisher = new(selection, client, fixture.Output.Object, fixture.ExitCode.Object, fixture.LoggerFactory.Object, fixture.Clock.Object);
        CiReporterFixture.Session session = new();

        await publisher.OnTestSessionStartingAsync(session).ConfigureAwait(false);
        await publisher.OnTestSessionFinishingAsync(session).ConfigureAwait(false);

        Assert.AreSequenceEqual(new[] { (73, AzureDevOpsLivePublishingConstants.AbortedTestRunState) }, client.UpdatedRunStates);
        Assert.IsTrue(client.StateUpdateToken.CanBeCanceled);
        Assert.IsFalse(client.StateUpdateToken.IsCancellationRequested);
        Assert.AreNotEqual(publicationToken, client.StateUpdateToken);
    }

    [TestMethod]
    public async Task RetriedRows_AggregateOnlyFinalOutcomes()
    {
        FakeTestPlanClient client = new();
        client.Suites[1] = [2];
        client.TestCases[2] = [CreateTestCase(4, "PlanSample.PlanTests.Selected", new AzureDevOpsPlanPointAssignment(11, 1))];
        client.RunResults = [new AzureDevOpsPlanRunResult(101, 11, 4, 3, "Selected")];
        AzureDevOpsTestPlanSelection selection = CreateSelection(client, plan: "1", configuration: "1");
        await selection.ResolveAsync(TestExecutionRequestKind.Run, CancellationToken.None).ConfigureAwait(false);
        using CiReporterFixture fixture = new();
        AzureDevOpsTestPlanPublisher publisher = new(selection, client, fixture.Output.Object, fixture.ExitCode.Object, fixture.LoggerFactory.Object, fixture.Clock.Object);
        CiReporterFixture.Session session = new();
        await publisher.OnTestSessionStartingAsync(session).ConfigureAwait(false);

        await publisher.ConsumeAsync(null!, CiReporterFixture.Update("PlanSample.PlanTests.Selected", new FailedTestNodeStateProperty(new InvalidOperationException("superseded")), new RetryAttemptProperty(1, isSuperseded: true)), CancellationToken.None).ConfigureAwait(false);
        await publisher.ConsumeAsync(null!, CiReporterFixture.Update("PlanSample.PlanTests.Selected", PassedTestNodeStateProperty.CachedInstance, new RetryAttemptProperty(2, isSuperseded: false)), CancellationToken.None).ConfigureAwait(false);
        await publisher.ConsumeAsync(null!, CiReporterFixture.Update("PlanSample.PlanTests.Selected", new FailedTestNodeStateProperty(new InvalidOperationException("final failure")), new RetryAttemptProperty(2, isSuperseded: false)), CancellationToken.None).ConfigureAwait(false);
        await publisher.OnTestSessionFinishingAsync(session).ConfigureAwait(false);

        AzureDevOpsPlanResultUpdate result = Assert.ContainsSingle(client.UpdatedResults);
        Assert.AreEqual(AzureDevOpsLivePublishingConstants.FailedTestOutcome, result.Outcome);
        Assert.Contains("final failure", result.ErrorMessage);
    }

    [TestMethod]
    public async Task OnTestSessionFinishingAsync_UsesSelectedUidWhenDisplayNameDiffers()
    {
        FakeTestPlanClient client = new();
        client.Suites[1] = [2];
        client.TestCases[2] =
        [
            CreateTestCase(4, "PlanSample.PlanTests.First", new AzureDevOpsPlanPointAssignment(11, 1)),
            CreateTestCase(5, "PlanSample.PlanTests.Second", new AzureDevOpsPlanPointAssignment(12, 1)),
        ];
        client.RunResults =
        [
            new AzureDevOpsPlanRunResult(101, 11, 4, 3, "First"),
            new AzureDevOpsPlanRunResult(102, 12, 5, 3, "Second"),
        ];
        AzureDevOpsTestPlanSelection selection = CreateSelection(client, plan: "1", configuration: "1");
        await selection.ResolveAsync(TestExecutionRequestKind.Run, CancellationToken.None).ConfigureAwait(false);

        Mock<IOutputDevice> outputDevice = new();
        outputDevice.Setup(value => value.DisplayAsync(It.IsAny<IOutputDeviceDataProducer>(), It.IsAny<IOutputDeviceData>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        Mock<ITestApplicationProcessExitCode> processExitCode = new();
        processExitCode.Setup(value => value.GetProcessExitCode()).Returns(0);
        AzureDevOpsTestPlanPublisher publisher = new(selection, client, outputDevice.Object, processExitCode.Object, Mock.Of<ILoggerFactory>(), Mock.Of<IClock>());
        await publisher.OnTestSessionStartingAsync(new CiReporterFixture.Session()).ConfigureAwait(false);

        await publisher.ConsumeAsync(null!, new TestNodeUpdateMessage(new SessionUid("session"), new TestNode
        {
            Uid = new TestNodeUid("PlanSample.PlanTests.First"),
            DisplayName = "PlanSample.PlanTests.Second",
            Properties = new PropertyBag(PassedTestNodeStateProperty.CachedInstance),
        }), CancellationToken.None).ConfigureAwait(false);
        await publisher.ConsumeAsync(null!, new TestNodeUpdateMessage(new SessionUid("session"), new TestNode
        {
            Uid = new TestNodeUid("PlanSample.PlanTests.Second"),
            DisplayName = "Friendly failing test",
            Properties = new PropertyBag(new FailedTestNodeStateProperty(new InvalidOperationException("Failure"))),
        }), CancellationToken.None).ConfigureAwait(false);

        await publisher.OnTestSessionFinishingAsync(new CiReporterFixture.Session()).ConfigureAwait(false);

        Assert.AreSequenceEqual(
            new[]
            {
                (11, "PlanSample.PlanTests.First", AzureDevOpsLivePublishingConstants.PassedTestOutcome),
                (12, "PlanSample.PlanTests.Second", AzureDevOpsLivePublishingConstants.FailedTestOutcome),
            },
            client.UpdatedResults.OrderBy(static update => update.Result.PointId)
                .Select(static update => (update.Result.PointId, update.AutomatedTestName, update.Outcome)));
    }

    [TestMethod]
    public async Task OnTestSessionFinishingAsync_DoesNotPublishPlanResultsForDiscovery()
    {
        FakeTestPlanClient client = new();
        client.Suites[1] = [2];
        client.TestCases[2] = [CreateTestCase(4, "PlanSample.PlanTests.Selected", new AzureDevOpsPlanPointAssignment(11, 1))];
        AzureDevOpsTestPlanSelection selection = CreateSelection(client, plan: "1", configuration: "1");
        await selection.ResolveAsync(TestExecutionRequestKind.Discovery, CancellationToken.None).ConfigureAwait(false);

        AzureDevOpsTestPlanPublisher publisher = new(
            selection,
            client,
            Mock.Of<IOutputDevice>(),
            Mock.Of<ITestApplicationProcessExitCode>(),
            Mock.Of<ILoggerFactory>(),
            Mock.Of<IClock>());
        CiReporterFixture.Session session = new();
        await publisher.OnTestSessionStartingAsync(session).ConfigureAwait(false);
        await publisher.ConsumeAsync(null!, CiReporterFixture.Update("PlanSample.PlanTests.Selected", new PassedTestNodeStateProperty()), CancellationToken.None).ConfigureAwait(false);

        await publisher.OnTestSessionFinishingAsync(session).ConfigureAwait(false);
        await ((IAsyncCleanableExtension)publisher).CleanupAsync().ConfigureAwait(false);

        Assert.IsEmpty(client.CreatedRuns);
        Assert.IsEmpty(client.UpdatedResults);
        Assert.IsEmpty(client.UpdatedRunStates);
    }

    private static Task<ValidationResult> ValidateAsync(Dictionary<string, string[]> options)
        => new AzureDevOpsCommandLineProvider().ValidateCommandLineOptionsAsync(new TestCommandLineOptions(options));

    private static AzureDevOpsPlanTestCase CreateTestCase(int testCaseId, string automatedTestName, params AzureDevOpsPlanPointAssignment[] assignments)
        => new(testCaseId, automatedTestName, "Automated", automatedTestName, Storage, AutomatedTestId, assignments);

    private static AzureDevOpsResolvedTestPlan CreatePlan(params AzureDevOpsSelectedTestPoint[] points)
        => new(new AzureDevOpsPublishConfiguration("https://dev.azure.com/example/", "My Project", "token", 123, "run", Storage, "results"), 1, [2, 3], points);

    private static AzureDevOpsPlanResultUpdate CreateUpdate(int pointId)
        => new(new AzureDevOpsPlanRunResult(0, pointId, 4, 0, null), AzureDevOpsLivePublishingConstants.PassedTestOutcome, 1, null, null, "Tests.Passing", Storage, AutomatedTestId);

    private static AzureDevOpsTestCaseResult CreateResult(string outcome, long durationInMs, string? errorMessage)
        => new("Tests.Data", Storage, "Tests.Data", outcome, durationInMs, errorMessage, null, null, null);

    private static AzureDevOpsTestPlanSelection CreateSelection(IAzureDevOpsTestPlanClient client, string? plan, string[]? suites = null, string? configuration = null)
    {
        Dictionary<string, string[]> options = new() { [AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestResultsOptionName] = [] };
        if (plan is not null)
        {
            options[AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestPlanOptionName] = [plan];
        }

        if (suites is not null)
        {
            options[AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestSuiteOptionName] = suites;
        }

        if (configuration is not null)
        {
            options[AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestConfigurationOptionName] = [configuration];
        }

        Mock<IConfiguration> configurationMock = new();
        configurationMock.Setup(x => x[PlatformConfigurationConstants.PlatformResultDirectory]).Returns("test-results");

        Mock<IEnvironment> environment = new();
        environment.SetupGet(x => x.MachineName).Returns("machine-name");
        environment.Setup(x => x.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        environment.Setup(x => x.GetEnvironmentVariable("SYSTEM_COLLECTIONURI")).Returns("https://dev.azure.com/example/");
        environment.Setup(x => x.GetEnvironmentVariable("SYSTEM_TEAMPROJECT")).Returns("My Project");
        environment.Setup(x => x.GetEnvironmentVariable("SYSTEM_ACCESSTOKEN")).Returns("access-token");
        environment.Setup(x => x.GetEnvironmentVariable("BUILD_BUILDID")).Returns("123");

        Mock<ITestApplicationModuleInfo> moduleInfo = new();
        moduleInfo.Setup(x => x.TryGetAssemblyName()).Returns("PlanSample");
        moduleInfo.Setup(x => x.GetCurrentTestApplicationFullPath()).Returns("artifacts/PlanSample.dll");

        return new AzureDevOpsTestPlanSelection(new TestCommandLineOptions(options), configurationMock.Object, environment.Object, moduleInfo.Object, client);
    }

    private sealed class FakeTestPlanClient : IAzureDevOpsTestPlanClient
    {
        public Dictionary<int, int[]> Suites { get; } = [];

        public Dictionary<int, AzureDevOpsPlanTestCase[]> TestCases { get; } = [];

        public List<int> RequestedSuites { get; } = [];

        public List<(int PlanId, int[] PointIds)> CreatedRuns { get; } = [];

        public List<AzureDevOpsPlanResultUpdate> UpdatedResults { get; } = [];

        public List<(int RunId, string State)> UpdatedRunStates { get; } = [];

        public IReadOnlyList<AzureDevOpsPlanRunResult> RunResults { get; set; } = [];

        public DateTimeOffset StartedDate { get; private set; }

        public Func<CancellationToken, Task<IReadOnlyList<AzureDevOpsPlanRunResult>>>? GetResults { get; set; }

        public CancellationToken StateUpdateToken { get; private set; }

        public Task<IReadOnlyList<int>> GetTestSuiteIdsAsync(AzureDevOpsPublishConfiguration configuration, int planId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<int>>(Suites[planId]);

        public Task<IReadOnlyList<AzureDevOpsPlanTestCase>> GetSuiteTestCasesAsync(AzureDevOpsPublishConfiguration configuration, int planId, int suiteId, CancellationToken cancellationToken)
        {
            RequestedSuites.Add(suiteId);
            return Task.FromResult<IReadOnlyList<AzureDevOpsPlanTestCase>>(TestCases.TryGetValue(suiteId, out AzureDevOpsPlanTestCase[]? testCases) ? testCases : []);
        }

        public Task<int> CreateTestPlanRunAsync(AzureDevOpsPublishConfiguration configuration, int planId, IReadOnlyList<int> pointIds, DateTimeOffset startedDate, CancellationToken cancellationToken)
        {
            CreatedRuns.Add((planId, [.. pointIds]));
            StartedDate = startedDate;
            return Task.FromResult(73);
        }

        public Task<IReadOnlyList<AzureDevOpsPlanRunResult>> GetTestRunResultsAsync(AzureDevOpsPublishConfiguration configuration, int runId, CancellationToken cancellationToken)
            => GetResults is null ? Task.FromResult(RunResults) : GetResults(cancellationToken);

        public Task UpdateTestPlanResultsAsync(AzureDevOpsPublishConfiguration configuration, int runId, IReadOnlyList<AzureDevOpsPlanResultUpdate> results, CancellationToken cancellationToken)
        {
            UpdatedResults.AddRange(results);
            return Task.CompletedTask;
        }

        public Task UpdateTestRunStateAsync(AzureDevOpsPublishConfiguration configuration, int runId, string state, CancellationToken cancellationToken)
        {
            UpdatedRunStates.Add((runId, state));
            StateUpdateToken = cancellationToken;
            return Task.CompletedTask;
        }
    }
}
