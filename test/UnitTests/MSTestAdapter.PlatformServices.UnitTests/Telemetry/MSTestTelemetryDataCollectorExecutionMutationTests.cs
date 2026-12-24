// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection;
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

    public void TrackTestExecutionIsReportedBeforeAnyResultIsAvailable()
    {
        var collector = new MSTestTelemetryDataCollector();

        collector.TrackTestExecution();

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);

        metrics["mstest.execution.tests_executed"].Should().Be(1d);
        metrics["mstest.execution.results"].Should().Be(0d);
        metrics.Should().NotContainKey("mstest.execution.outcomes");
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
        (UnitTestOutcome Outcome, string Key)[] mappings =
        [
            (UnitTestOutcome.Passed, "passed"),
            (UnitTestOutcome.Failed, "failed"),
            (UnitTestOutcome.Inconclusive, "inconclusive"),
            (UnitTestOutcome.Timeout, "timeout"),
            (UnitTestOutcome.Ignored, "ignored"),
            (UnitTestOutcome.NotRunnable, "not_runnable"),
            (UnitTestOutcome.Error, "error"),
            (UnitTestOutcome.Aborted, "aborted"),
            (UnitTestOutcome.InProgress, "in_progress"),
            ((UnitTestOutcome)int.MaxValue, "unknown"),
        ];
        var expected = new Dictionary<string, long>();

        // Each outcome is recorded a distinct number of times, so swapping any two outcome mappings changes the counts.
        for (int i = 0; i < mappings.Length; i++)
        {
            long count = i + 1;
            for (long recorded = 0; recorded < count; recorded++)
            {
                collector.TrackTestResults([new TestResult { Outcome = mappings[i].Outcome }]);
            }

            expected[mappings[i].Key] = count;
        }

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);
        Dictionary<string, long> actual = JsonSerializer.Deserialize<Dictionary<string, long>>(
            (string)metrics["mstest.execution.outcomes"])!;

        actual.Should().BeEquivalentTo(expected);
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

    public void TrackDataDrivenTestRetriesAfterAConcurrentMaximumUpdate()
    {
        MethodInfo updateMaximum = typeof(MSTestTelemetryDataCollector).GetMethod(
            "UpdateDataDrivenRowsMax",
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Type compareExchangeType = updateMaximum.GetParameters()[2].ParameterType;
        var simulatedCompareExchange = new SimulatedCompareExchange();
        var compareExchange = Delegate.CreateDelegate(
            compareExchangeType,
            simulatedCompareExchange,
            typeof(SimulatedCompareExchange).GetMethod(nameof(SimulatedCompareExchange.CompareExchange), BindingFlags.Public | BindingFlags.Instance)!);
        object?[] arguments = [10, 5L, compareExchange];

        updateMaximum.Invoke(null, arguments);

        ((long)arguments[1]!).Should().Be(10);
        simulatedCompareExchange.CallCount.Should().BeGreaterThanOrEqualTo(2);
    }

    private sealed class SimulatedCompareExchange
    {
        public int CallCount { get; private set; }

        public long CompareExchange(ref long location, long value, long comparand)
        {
            CallCount++;
            if (CallCount == 1)
            {
                location = comparand + 2;
                return location;
            }

            long previous = location;
            if (previous == comparand)
            {
                location = value;
            }

            return previous;
        }
    }
}
#endif
