// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if !WINDOWS_UWP && !WIN_UI
using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.Telemetry;

public sealed class MSTestTelemetryDataCollectorExecutionTests : TestContainer
{
    public void BuildExecutionMetrics_WithoutExecutionData_OmitsExecutionKeys()
    {
        var collector = new MSTestTelemetryDataCollector();

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);

        metrics.Keys.Should().NotContain(key =>
            key.StartsWith("mstest.execution.", StringComparison.Ordinal)
            || key.StartsWith("mstest.retry.", StringComparison.Ordinal)
            || key.StartsWith("mstest.data_driven.", StringComparison.Ordinal)
            || key.StartsWith("mstest.attribute.parallelize", StringComparison.Ordinal)
            || key == "mstest.assertion_failure_usage");
    }

    public void BuildExecutionMetrics_IncludesAssertionFailureUsage()
    {
        var collector = new MSTestTelemetryDataCollector();

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics(
            new Dictionary<string, long> { ["Assert.AreEqual"] = 5, ["Assert.IsTrue"] = 2 },
            new Dictionary<string, long> { ["Assert.AreEqual"] = 3 },
            includeDiscoveryPayload: false);

        metrics["mstest.assertion_failure_usage"].Should().Be("""{"Assert.AreEqual":3}""");
    }

    public void TrackTestResults_CountsFinalOutcomesAndRetries()
    {
        var collector = new MSTestTelemetryDataCollector();

        collector.TrackTestExecution();
        collector.TrackTestResults([new TestResult { Outcome = UnitTestOutcome.Passed }]);
        collector.TrackTestExecution();
        collector.TrackTestResults([new TestResult { Outcome = UnitTestOutcome.Inconclusive }]);
        collector.TrackTestExecution();
        collector.TrackTestResults([new TestResult { Outcome = UnitTestOutcome.Timeout }]);

        // Retried twice then passed: superseded attempts must not count as outcomes.
        collector.TrackTestExecution();
        collector.TrackTestResults([
            new TestResult { Outcome = UnitTestOutcome.Failed, RetryAttemptNumber = 1, IsSupersededRetryAttempt = true },
            new TestResult { Outcome = UnitTestOutcome.Failed, RetryAttemptNumber = 2, IsSupersededRetryAttempt = true },
            new TestResult { Outcome = UnitTestOutcome.Passed, RetryAttemptNumber = 3 },
        ]);

        // Retried once and still failed.
        collector.TrackTestExecution();
        collector.TrackTestResults([
            new TestResult { Outcome = UnitTestOutcome.Failed, RetryAttemptNumber = 1, IsSupersededRetryAttempt = true },
            new TestResult { Outcome = UnitTestOutcome.Failed, RetryAttemptNumber = 2 },
        ]);

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);

        metrics["mstest.execution.tests_executed"].Should().Be(5d);
        metrics["mstest.execution.results"].Should().Be(5d);
        metrics["mstest.execution.outcomes"].Should().Be("""{"failed":1,"inconclusive":1,"passed":2,"timeout":1}""");
        metrics["mstest.retry.tests_retried"].Should().Be(2d);
        metrics["mstest.retry.tests_passed_after_retry"].Should().Be(1d);
        metrics["mstest.retry.extra_attempts"].Should().Be(3d);
    }

    public void TrackTestResults_CountsReportedResultsWithoutCountingExecution()
    {
        var collector = new MSTestTelemetryDataCollector();

        collector.TrackTestResults([new TestResult { Outcome = UnitTestOutcome.Ignored }]);

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);

        metrics["mstest.execution.tests_executed"].Should().Be(0d);
        metrics["mstest.execution.results"].Should().Be(1d);
        metrics["mstest.execution.outcomes"].Should().Be("""{"ignored":1}""");
    }

    public void TrackFixtureFailure_SeparatesTimeoutsFromFailures()
    {
        var collector = new MSTestTelemetryDataCollector();

        collector.TrackFixtureFailure(MSTestTelemetryDataCollector.AssemblyInitializeFixture, UnitTestOutcome.Timeout);
        collector.TrackFixtureFailure(MSTestTelemetryDataCollector.ClassInitializeFixture, UnitTestOutcome.Failed);
        collector.TrackFixtureFailure(MSTestTelemetryDataCollector.ClassInitializeFixture, UnitTestOutcome.Inconclusive);
        collector.TrackFixtureFailure(MSTestTelemetryDataCollector.TestCleanupFixture, UnitTestOutcome.Timeout);

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);

        metrics["mstest.execution.fixture_failures"].Should()
            .Be("""{"assembly_initialize_timeout":1,"class_initialize_failed":2,"test_cleanup_timeout":1}""");
        metrics.Should().NotContainKey("mstest.execution.tests_executed");
    }

    public void TrackFixtureFailure_WithException_UsesWrappedOutcomeAndCountsOtherExceptionsAsFailed()
    {
        var collector = new MSTestTelemetryDataCollector();

        collector.TrackFixtureFailure(MSTestTelemetryDataCollector.AssemblyCleanupFixture, new TestFailedException(UnitTestOutcome.Timeout, "timed out"));
        collector.TrackFixtureFailure(MSTestTelemetryDataCollector.ClassInitializeFixture, new TestFailedException(UnitTestOutcome.Inconclusive, "inconclusive"));
        collector.TrackFixtureFailure(MSTestTelemetryDataCollector.TestInitializeFixture, new InvalidOperationException("plain"));

        // Telemetry only honors the outcome carried by a TestFailedException; a raw assertion exception is not mapped
        // with the fixture-result rule and must still be bucketed as a failure.
        collector.TrackFixtureFailure(MSTestTelemetryDataCollector.TestInitializeFixture, new AssertInconclusiveException("raw"));

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);

        metrics["mstest.execution.fixture_failures"].Should()
            .Be("""{"assembly_cleanup_timeout":1,"class_initialize_failed":1,"test_initialize_failed":2}""");
    }

    public void TrackDataDrivenTest_AggregatesRowsAndSourceKinds()
    {
        var collector = new MSTestTelemetryDataCollector();

        collector.TrackDataDrivenTest(3, [new TestMethodAttribute(), new DataRowAttribute(1), new DataRowAttribute(2), new DataRowAttribute(3)]);
        collector.TrackDataDrivenTest(120, [new DynamicDataAttribute("Data", DynamicDataSourceType.Method)]);
        collector.TrackDataDrivenTest(1, [new CustomDataSourceAttribute()]);

        Dictionary<string, object> metrics = collector.BuildDiscoveryMetrics();

        metrics["mstest.data_driven.tests"].Should().Be(3d);
        metrics["mstest.data_driven.rows_total"].Should().Be(124d);
        metrics["mstest.data_driven.rows_max"].Should().Be(120d);
        metrics["mstest.data_driven.rows_buckets"].Should().Be("""{"1":1,"2-5":1,">100":1}""");
        metrics["mstest.data_driven.source_kinds"].Should().Be("""{"Custom":1,"DataRow":3,"DynamicData.Method":1}""");
    }

    public void GetRowBucket_UsesBoundedBuckets()
    {
        int[] rowCounts = [0, 1, 2, 5, 6, 10, 11, 50, 51, 100, 101];

        rowCounts.Select(MSTestTelemetryDataCollector.GetRowBucket).Should().Equal(
            "0", "1", "2-5", "2-5", "6-10", "6-10", "11-50", "11-50", "51-100", "51-100", ">100");
    }

    public void TrackAssemblyParallelization_EmitsAttributeKeysAndFirstAssemblyWins()
    {
        var collector = new MSTestTelemetryDataCollector();

        collector.TrackAssemblyParallelization(parallelizePresent: true, workers: 4, Microsoft.VisualStudio.TestTools.UnitTesting.ExecutionScope.MethodLevel, hasDoNotParallelize: false);
        collector.TrackAssemblyParallelization(parallelizePresent: false, workers: -1, Microsoft.VisualStudio.TestTools.UnitTesting.ExecutionScope.ClassLevel, hasDoNotParallelize: true);

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);

        metrics["mstest.attribute.parallelize_present"].Should().Be("true");
        metrics["mstest.attribute.assembly_do_not_parallelize"].Should().Be("false");
        metrics["mstest.attribute.parallelize_workers"].Should().Be(4d);
        metrics["mstest.attribute.parallelize_scope"].Should().Be("MethodLevel");
    }

    public void TrackAssemblyParallelization_WithoutParallelize_OmitsWorkersAndScope()
    {
        var collector = new MSTestTelemetryDataCollector();

        collector.TrackAssemblyParallelization(parallelizePresent: false, workers: -1, Microsoft.VisualStudio.TestTools.UnitTesting.ExecutionScope.ClassLevel, hasDoNotParallelize: true);

        Dictionary<string, object> metrics = collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false);

        metrics["mstest.attribute.parallelize_present"].Should().Be("false");
        metrics["mstest.attribute.assembly_do_not_parallelize"].Should().Be("true");
        metrics.Should().NotContainKey("mstest.attribute.parallelize_workers");
        metrics.Should().NotContainKey("mstest.attribute.parallelize_scope");
    }

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class CustomDataSourceAttribute : Attribute, ITestDataSource
    {
        public IEnumerable<object?[]> GetData(System.Reflection.MethodInfo methodInfo) => [[1]];

        public string? GetDisplayName(System.Reflection.MethodInfo methodInfo, object?[]? data) => null;
    }
}
#endif
