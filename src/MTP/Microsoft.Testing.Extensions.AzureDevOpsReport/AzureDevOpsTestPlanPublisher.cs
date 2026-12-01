// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.AzureDevOpsReport.Resources;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.OutputDevice;
using Microsoft.Testing.Platform.Extensions.TestHost;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Extensions.AzureDevOpsReport;

#pragma warning disable TPEXP // Test execution filter providers are experimental.

/// <summary>
/// Publishes the outcomes of the tests selected by <see cref="AzureDevOpsTestPlanFilterProvider"/> to the
/// matching Azure Test Plan points, so the plan's execution view shows the latest automated outcome.
/// </summary>
/// <remarks>
/// A run linked to a plan must be created with its point IDs: Azure DevOps then pre-creates one result per
/// point, which is the only way a result updates the point's outcome. Results therefore cannot stream while
/// tests run; they are aggregated per test and published once at session end.
/// </remarks>
internal sealed class AzureDevOpsTestPlanPublisher : IDataConsumer, ITestSessionLifetimeHandler, IAsyncCleanableExtension, IOutputDeviceDataProducer
{
    private const int UpdateBatchSize = 100;

    private readonly AzureDevOpsTestPlanSelection _selection;
    private readonly IAzureDevOpsTestPlanClient _client;
    private readonly IOutputDevice _outputDevice;
    private readonly ITestApplicationProcessExitCode _testApplicationProcessExitCode;
    private readonly ILogger _logger;
    private readonly IClock _clock;
    private readonly Dictionary<string, AggregatedOutcome> _outcomes = [with(StringComparer.Ordinal)];
#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif

    private HashSet<string>? _selectedTestNames;
    private bool _sessionStarted;
    private DateTimeOffset _sessionStartedAt;
    private Task? _publicationTask;

    public AzureDevOpsTestPlanPublisher(
        AzureDevOpsTestPlanSelection selection,
        IAzureDevOpsTestPlanClient client,
        IOutputDevice outputDevice,
        ITestApplicationProcessExitCode testApplicationProcessExitCode,
        ILoggerFactory loggerFactory,
        IClock clock)
    {
        _selection = selection;
        _client = client;
        _outputDevice = outputDevice;
        _testApplicationProcessExitCode = testApplicationProcessExitCode;
        _logger = loggerFactory.CreateLogger<AzureDevOpsTestPlanPublisher>();
        _clock = clock;
    }

    public string Uid => nameof(AzureDevOpsTestPlanPublisher);

    public string Version => ExtensionVersion.DefaultSemVer;

    public string DisplayName => AzureDevOpsResources.DisplayName;

    public string Description => AzureDevOpsResources.Description;

    public Type[] DataTypesConsumed { get; } = [typeof(TestNodeUpdateMessage)];

    public Task<bool> IsEnabledAsync()
        => Task.FromResult(_selection.Options is not null);

    public Task ConsumeAsync(IDataProducer dataProducer, IData value, CancellationToken cancellationToken)
    {
        if (value is not TestNodeUpdateMessage { TestNode: { } testNode } || testNode.IsSupersededRetryAttempt())
        {
            return Task.CompletedTask;
        }

        AzureDevOpsTestCaseResult? result = AzureDevOpsTestResultsPublisher.CreateTestCaseResult(testNode, string.Empty)?.Result;
        if (result is null)
        {
            return Task.CompletedTask;
        }

        lock (_lock)
        {
            if (_selectedTestNames is null && _selection.TryGetResolved() is { } plan)
            {
                _selectedTestNames = new HashSet<string>(plan.TestNames, StringComparer.Ordinal);
            }

            // A selected UID is authoritative even when a framework uses a different display name.
            string testName = _selectedTestNames?.Contains(testNode.Uid.Value) == true
                ? testNode.Uid.Value
                : TestNodeIdentity.GetTestName(testNode);

            // Data-driven rows share the test case: the point takes the worst outcome of all rows.
            _outcomes[testName] = _outcomes.TryGetValue(testName, out AggregatedOutcome? existing)
                ? existing.Add(result)
                : AggregatedOutcome.From(result);
        }

        return Task.CompletedTask;
    }

    public Task OnTestSessionStartingAsync(ITestSessionContext testSessionContext)
    {
        lock (_lock)
        {
            _sessionStarted = true;
            _sessionStartedAt = _clock.UtcNow;
        }

        return Task.CompletedTask;
    }

    public Task OnTestSessionFinishingAsync(ITestSessionContext testSessionContext)
        => PublishOnceAsync(testSessionContext.CancellationToken.IsCancellationRequested
            || _testApplicationProcessExitCode.HasTestAdapterTestSessionFailure
            || _testApplicationProcessExitCode.GetProcessExitCode() is not ((int)ExitCode.Success or (int)ExitCode.AtLeastOneTestFailed));

    Task IAsyncCleanableExtension.CleanupAsync()
    {
        lock (_lock)
        {
            // Cancellation can skip the session-finishing callback; the host drains consumers before cleanup.
            return _sessionStarted ? _publicationTask ??= PublishAsync(abort: true) : Task.CompletedTask;
        }
    }

    private Task PublishOnceAsync(bool abort)
    {
        lock (_lock)
        {
            return _publicationTask ??= PublishAsync(abort);
        }
    }

    private async Task PublishAsync(bool abort)
    {
        // Nothing to publish when selection failed (the run already failed) or the request was a discovery.
        if (_selection.RequestKind != TestExecutionRequestKind.Run
            || _selection.TryGetResolved() is not { } plan)
        {
            return;
        }

        IReadOnlyList<AzureDevOpsPlanResultUpdate> updates;
        IReadOnlyList<string> missingTests;
        lock (_lock)
        {
            updates = CreateUpdates(plan, _outcomes, out missingTests);
        }

        foreach (string missingTest in missingTests)
        {
            await WarnAsync(
                string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanTestNotExecuted, missingTest, string.Join(", ", plan.Points.Where(point => point.AutomatedTestName == missingTest).Select(static point => point.TestCaseId).Distinct())),
                CancellationToken.None).ConfigureAwait(false);
        }

        // Finalization runs on its own token so a canceled session still leaves the run in a final state.
        using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        CancellationToken cancellationToken = cancellationTokenSource.Token;
        int? runId = null;
        try
        {
            runId = await _client.CreateTestPlanRunAsync(plan.Configuration, plan.PlanId, [.. plan.Points.Select(static point => point.PointId)], _sessionStartedAt, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<AzureDevOpsPlanRunResult> runResults = await _client.GetTestRunResultsAsync(plan.Configuration, runId.Value, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<AzureDevOpsPlanResultUpdate> resultUpdates = BindResults(updates, runResults);
            for (int index = 0; index < resultUpdates.Count; index += UpdateBatchSize)
            {
                await _client.UpdateTestPlanResultsAsync(plan.Configuration, runId.Value, [.. resultUpdates.Skip(index).Take(UpdateBatchSize)], cancellationToken).ConfigureAwait(false);
            }

            await _client.UpdateTestRunStateAsync(
                plan.Configuration,
                runId.Value,
                abort ? AzureDevOpsLivePublishingConstants.AbortedTestRunState : AzureDevOpsLivePublishingConstants.CompletedTestRunState,
                cancellationToken).ConfigureAwait(false);

            await DisplayAsync(
                new SessionMessageOutputDeviceData(string.Format(
                    CultureInfo.InvariantCulture,
                    AzureDevOpsResources.AzureDevOpsTestPlanPublished,
                    resultUpdates.Count,
                    plan.PlanId,
                    AzureDevOpsPublishConfigurationFactory.BuildTestRunUrl(plan.Configuration, runId.Value))),
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (runId is { } createdRunId)
            {
                try
                {
                    using var abortCancellation = new CancellationTokenSource(TimeSpan.FromMinutes(1));
                    await _client.UpdateTestRunStateAsync(plan.Configuration, createdRunId, AzureDevOpsLivePublishingConstants.AbortedTestRunState, abortCancellation.Token).ConfigureAwait(false);
                }
                catch (Exception abortException)
                {
                    TryLogWarning(abortException.Message);
                }
            }

            await WarnAsync(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanPublishFailed, plan.PlanId, ex.Message), CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Builds one update per selected point. A selected test that never reported a final state is
    /// published as not executed, so a stale outcome never survives on the point.
    /// </summary>
    internal static IReadOnlyList<AzureDevOpsPlanResultUpdate> CreateUpdates(AzureDevOpsResolvedTestPlan plan, IReadOnlyDictionary<string, AggregatedOutcome> outcomes, out IReadOnlyList<string> missingTests)
    {
        List<string> missing = [];
        List<AzureDevOpsPlanResultUpdate> updates = [];
        foreach (AzureDevOpsSelectedTestPoint point in plan.Points)
        {
            AggregatedOutcome outcome;
            if (!outcomes.TryGetValue(point.AutomatedTestName, out AggregatedOutcome? reported))
            {
                outcome = AggregatedOutcome.NotExecuted;
                if (!missing.Contains(point.AutomatedTestName))
                {
                    missing.Add(point.AutomatedTestName);
                }
            }
            else
            {
                outcome = reported;
            }

            // The run result placeholder is bound to the point later, once the run exists.
            updates.Add(new AzureDevOpsPlanResultUpdate(
                new AzureDevOpsPlanRunResult(0, point.PointId, point.TestCaseId, 0, null),
                outcome.Outcome,
                outcome.DurationInMs,
                outcome.ErrorMessage,
                outcome.StackTrace,
                point.AutomatedTestName,
                point.AutomatedTestStorage,
                point.AutomatedTestId));
        }

        missingTests = missing;
        return updates;
    }

    /// <summary>
    /// Replaces the point placeholders with the results Azure DevOps pre-created for the run.
    /// </summary>
    internal static IReadOnlyList<AzureDevOpsPlanResultUpdate> BindResults(IReadOnlyList<AzureDevOpsPlanResultUpdate> updates, IReadOnlyList<AzureDevOpsPlanRunResult> runResults)
    {
        Dictionary<int, AzureDevOpsPlanRunResult> resultsByPoint = [];
        foreach (AzureDevOpsPlanRunResult runResult in runResults)
        {
            resultsByPoint[runResult.PointId] = runResult;
        }

        return
        [
            .. updates.Select(update => resultsByPoint.TryGetValue(update.Result.PointId, out AzureDevOpsPlanRunResult? runResult)
                ? update with { Result = runResult }
                : throw new InvalidOperationException(AzureDevOpsResources.AzureDevOpsLivePublishingInvalidResponse)),
        ];
    }

    private async Task WarnAsync(string message, CancellationToken cancellationToken)
    {
        TryLogWarning(message);
        await DisplayAsync(new WarningMessageOutputDeviceData(message), cancellationToken).ConfigureAwait(false);
    }

    private async Task DisplayAsync(IOutputDeviceData data, CancellationToken cancellationToken)
    {
        try
        {
            await _outputDevice.DisplayAsync(this, data, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Losing the console copy is preferable to failing the test run from the session-end handler.
            TryLogWarning(ex.Message);
        }
    }

    private void TryLogWarning(string message)
    {
        try
        {
            _logger.LogWarning(message);
        }
        catch (Exception)
        {
            // The diagnostic logger is the last sink; there is nowhere left to report this.
        }
    }

    internal sealed record AggregatedOutcome(string Outcome, long DurationInMs, string? ErrorMessage, string? StackTrace)
    {
        public static AggregatedOutcome NotExecuted { get; } = new(AzureDevOpsLivePublishingConstants.NotExecutedTestOutcome, 0, null, null);

        public static AggregatedOutcome From(AzureDevOpsTestCaseResult result)
            => new(result.Outcome, result.DurationInMs ?? 0, result.ErrorMessage, result.StackTrace);

        public AggregatedOutcome Add(AzureDevOpsTestCaseResult result)
        {
            AggregatedOutcome other = From(result);
            AggregatedOutcome worst = GetSeverity(other.Outcome) > GetSeverity(Outcome) ? other : this;
            return worst with { DurationInMs = DurationInMs + other.DurationInMs };
        }

        private static int GetSeverity(string outcome)
            => outcome switch
            {
                AzureDevOpsLivePublishingConstants.FailedTestOutcome => 2,
                AzureDevOpsLivePublishingConstants.NotExecutedTestOutcome => 1,
                _ => 0,
            };
    }
}
