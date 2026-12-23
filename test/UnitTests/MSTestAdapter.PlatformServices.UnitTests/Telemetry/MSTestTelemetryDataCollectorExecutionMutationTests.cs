// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;

using TestFramework.ForTestingMSTest;

#if !WINDOWS_UWP && !WIN_UI
namespace MSTestAdapter.PlatformServices.UnitTests.Telemetry;

public sealed class MSTestTelemetryDataCollectorExecutionMutationTests : TestContainer
{
    public void TrackTestResultsCountsOnlyFinalPassedRetriesAsPassedAfterRetry()
    {
        var collector = new MSTestTelemetryDataCollector();

        collector.TrackTestResults([
            new TestResult { Outcome = UnitTestOutcome.Failed, RetryAttemptNumber = 1, IsSupersededRetryAttempt = true },
            new TestResult { Outcome = UnitTestOutcome.Passed, RetryAttemptNumber = 2 },
        ]);

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);

        metrics["mstest.retry.tests_retried"].Should().Be(1d);
        metrics["mstest.retry.tests_passed_after_retry"].Should().Be(1d);
        metrics["mstest.execution.outcomes"].Should().Be("""{"passed":1}""");
    }

    public void TrackTestResultsDoesNotCountFinalFailuresAsPassedAfterRetry()
    {
        var collector = new MSTestTelemetryDataCollector();

        collector.TrackTestResults([
            new TestResult { Outcome = UnitTestOutcome.Failed, RetryAttemptNumber = 1, IsSupersededRetryAttempt = true },
            new TestResult { Outcome = UnitTestOutcome.Failed, RetryAttemptNumber = 2 },
        ]);

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);

        metrics["mstest.retry.tests_retried"].Should().Be(1d);
        metrics["mstest.retry.tests_passed_after_retry"].Should().Be(0d);
        metrics["mstest.execution.outcomes"].Should().Be("""{"failed":1}""");
    }

    public void TrackTestResultsRecognizesRetryAttemptNumbersWithoutSupersededResults()
    {
        var collector = new MSTestTelemetryDataCollector();

        collector.TrackTestResults([new TestResult { Outcome = UnitTestOutcome.Passed, RetryAttemptNumber = 2 }]);

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);

        metrics["mstest.retry.tests_retried"].Should().Be(1d);
        metrics["mstest.retry.tests_passed_after_retry"].Should().Be(1d);
        metrics["mstest.retry.extra_attempts"].Should().Be(1d);
    }

    public void TrackTestResultsRecognizesSupersededAttemptsWithDefaultAttemptNumbers()
    {
        var collector = new MSTestTelemetryDataCollector();

        collector.TrackTestResults([
            new TestResult { Outcome = UnitTestOutcome.Failed, IsSupersededRetryAttempt = true },
            new TestResult { Outcome = UnitTestOutcome.Passed },
        ]);

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);

        metrics["mstest.retry.tests_retried"].Should().Be(1d);
        metrics["mstest.retry.tests_passed_after_retry"].Should().Be(1d);
    }

    public void BuildDiscoveryMetricsOmitsDataDrivenKeysWhenNoDataDrivenTestsWereTracked()
    {
        var collector = new MSTestTelemetryDataCollector();

        Dictionary<string, object> metrics = collector.BuildDiscoveryMetrics();

        metrics.Keys.Should().NotContain(key => key.StartsWith("mstest.data_driven.", StringComparison.Ordinal));
    }

    public void TrackTestResultsUsesEveryBoundedOutcomeKey()
    {
        var collector = new MSTestTelemetryDataCollector();
        UnitTestOutcome[] outcomes =
        [
            UnitTestOutcome.Passed,
            UnitTestOutcome.Failed,
            UnitTestOutcome.Inconclusive,
            UnitTestOutcome.Timeout,
            UnitTestOutcome.Ignored,
            UnitTestOutcome.NotRunnable,
            UnitTestOutcome.Error,
            UnitTestOutcome.Aborted,
            UnitTestOutcome.InProgress,
            (UnitTestOutcome)int.MaxValue,
        ];

        foreach (UnitTestOutcome outcome in outcomes)
        {
            collector.TrackTestResults([new TestResult { Outcome = outcome }]);
        }

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);
        Dictionary<string, long> actual = JsonSerializer.Deserialize<Dictionary<string, long>>(
            (string)metrics["mstest.execution.outcomes"])!;

        actual.Should().BeEquivalentTo(new Dictionary<string, long>
        {
            ["passed"] = 1,
            ["failed"] = 1,
            ["inconclusive"] = 1,
            ["timeout"] = 1,
            ["ignored"] = 1,
            ["not_runnable"] = 1,
            ["error"] = 1,
            ["aborted"] = 1,
            ["in_progress"] = 1,
            ["unknown"] = 1,
        });
    }

    public async Task TrackDataDrivenTestKeepsTheMaximumRowCountAcrossConcurrentUpdates()
    {
        const int workerCount = 8;
        const int rounds = 128;
        var rendezvousLimit = TimeSpan.FromSeconds(30);
        var completionLimit = TimeSpan.FromSeconds(30);
        using var barrier = new Barrier(workerCount + 1);
        var collectors = new MSTestTelemetryDataCollector[rounds];
        var workerExceptions = new ConcurrentQueue<Exception>();

        Task[] workers = Enumerable.Range(0, workerCount)
            .Select(worker => Task.Factory.StartNew(
                () =>
                {
                    try
                    {
                        for (int round = 0; round < rounds; round++)
                        {
                            if (!barrier.SignalAndWait(rendezvousLimit))
                            {
                                workerExceptions.Enqueue(new TimeoutException("A telemetry worker missed the start rendezvous."));
                                return;
                            }

                            try
                            {
                                collectors[round].TrackDataDrivenTest(worker + 1, []);
                            }
                            catch (Exception exception)
                            {
                                workerExceptions.Enqueue(exception);
                            }

                            if (!barrier.SignalAndWait(rendezvousLimit))
                            {
                                workerExceptions.Enqueue(new TimeoutException("A telemetry worker missed the completion rendezvous."));
                                return;
                            }
                        }
                    }
                    catch (Exception exception)
                    {
                        workerExceptions.Enqueue(exception);
                    }
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default))
            .ToArray();

        bool[] maximumsPreserved = new bool[rounds];
        bool cleanupExceeded = false;
        try
        {
            for (int round = 0; round < rounds; round++)
            {
                collectors[round] = new MSTestTelemetryDataCollector();
                if (!barrier.SignalAndWait(rendezvousLimit) || !barrier.SignalAndWait(rendezvousLimit))
                {
                    break;
                }

                Dictionary<string, object> metrics = collectors[round].BuildDiscoveryMetrics();
                maximumsPreserved[round] = metrics["mstest.data_driven.rows_max"].Equals((double)workerCount);
            }
        }
        finally
        {
            var allWorkers = Task.WhenAll(workers);
            cleanupExceeded = await Task.WhenAny(allWorkers, Task.Delay(completionLimit)) != allWorkers;
            await allWorkers;
        }

        cleanupExceeded.Should().BeFalse("all telemetry workers should stop within the cleanup limit");
        workerExceptions.Should().BeEmpty();
        maximumsPreserved.Should().OnlyContain(preserved => preserved);
    }
}
#endif
