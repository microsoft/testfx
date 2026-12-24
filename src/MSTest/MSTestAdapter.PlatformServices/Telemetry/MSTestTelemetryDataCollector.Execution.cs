// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if !WINDOWS_UWP
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;

/// <summary>
/// Execution-time counters: test outcomes, retries, fixture failures/timeouts, data-driven rows,
/// and assembly-level parallelization attributes. All counters are bounded-cardinality and never
/// contain user identifiers (test, class, or assembly names).
/// </summary>
internal sealed partial class MSTestTelemetryDataCollector
{
    internal const string AssemblyInitializeFixture = "assembly_initialize";
    internal const string AssemblyCleanupFixture = "assembly_cleanup";
    internal const string ClassInitializeFixture = "class_initialize";
    internal const string ClassCleanupFixture = "class_cleanup";
    internal const string TestInitializeFixture = "test_initialize";
    internal const string TestCleanupFixture = "test_cleanup";

    private const string AttributeSuffix = "Attribute";

    private readonly ConcurrentDictionary<string, long> _outcomeCounts = new();
    private readonly ConcurrentDictionary<string, long> _fixtureCounts = new();
    private readonly ConcurrentDictionary<string, long> _dataDrivenRowBuckets = new();
    private readonly ConcurrentDictionary<string, long> _dataSourceKinds = new();
    private static readonly RowCountCompareExchange RowCountCompareExchangeImpl = Interlocked.CompareExchange;
    private long _testsExecuted;
    private long _testResults;
    private long _testsRetried;
    private long _testsPassedAfterRetry;
    private long _retryExtraAttempts;
    private long _dataDrivenTests;
    private long _dataDrivenRowsTotal;
    private long _dataDrivenRowsMax;

    // Assembly parallelization is captured once per session (first assembly wins).
    private AssemblyParallelizationInfo? _assemblyParallelization;

    /// <summary>
    /// Records the results reported for one test element. Superseded retry attempts are excluded from outcome counts.
    /// </summary>
    /// <param name="results">The results returned by the test runner.</param>
    internal void TrackTestResults(TestResult[] results)
    {
        bool retried = false;
        // Stryker disable once Equality: An empty result set has no retry attempts, so this value is never observed.
        bool allFinalPassed = results.Length > 0;
        int maxAttempt = 1;
        foreach (TestResult result in results)
        {
            // Stryker disable once Equality: Assigning the existing maximum again has no observable effect.
            if (result.RetryAttemptNumber > maxAttempt)
            {
                maxAttempt = result.RetryAttemptNumber;
            }

            if (result.IsSupersededRetryAttempt)
            {
                retried = true;
                continue;
            }

            Interlocked.Increment(ref _testResults);
            Increment(_outcomeCounts, GetOutcomeKey(result.Outcome));
            if (result.Outcome != UnitTestOutcome.Passed)
            {
                allFinalPassed = false;
            }
        }

        if (maxAttempt > 1)
        {
            retried = true;
        }

        if (!retried)
        {
            return;
        }

        Interlocked.Increment(ref _testsRetried);
        Interlocked.Add(ref _retryExtraAttempts, maxAttempt - 1);
        if (allFinalPassed)
        {
            Interlocked.Increment(ref _testsPassedAfterRetry);
        }
    }

    /// <summary>
    /// Records a test element that was actually executed, separately from results reported for skipped tests.
    /// </summary>
    internal void TrackTestExecution()
        => Interlocked.Increment(ref _testsExecuted);

    /// <summary>
    /// Records that a fixture (assembly/class/test initialize or cleanup) failed or timed out.
    /// </summary>
    /// <param name="fixtureKind">One of the <c>*Fixture</c> constants.</param>
    /// <param name="outcome">The outcome assigned to the fixture failure.</param>
    internal void TrackFixtureFailure(string fixtureKind, UnitTestOutcome outcome)
        => Increment(_fixtureCounts, fixtureKind + (outcome == UnitTestOutcome.Timeout ? "_timeout" : "_failed"));

    /// <summary>
    /// Records that a fixture failed with <paramref name="exception"/>. A <see cref="TestFailedException"/> contributes
    /// its <see cref="TestFailedException.Outcome"/>; any other exception is recorded as <see cref="UnitTestOutcome.Failed"/>.
    /// </summary>
    /// <param name="fixtureKind">One of the <c>*Fixture</c> constants.</param>
    /// <param name="exception">The exception produced by the fixture.</param>
    internal void TrackFixtureFailure(string fixtureKind, Exception exception)
        => TrackFixtureFailure(fixtureKind, exception is TestFailedException { Outcome: var outcome } ? outcome : UnitTestOutcome.Failed);

    /// <summary>
    /// Records a data-driven test method with the number of rows it produced and the data source attributes it uses.
    /// </summary>
    /// <param name="rowCount">The number of data rows produced by all data sources of the method.</param>
    /// <param name="attributes">The attributes applied to the method; only <see cref="ITestDataSource"/> ones are considered.</param>
    internal void TrackDataDrivenTest(int rowCount, Attribute[] attributes)
    {
        Interlocked.Increment(ref _dataDrivenTests);
        Interlocked.Add(ref _dataDrivenRowsTotal, rowCount);

        UpdateDataDrivenRowsMax(rowCount, ref _dataDrivenRowsMax, RowCountCompareExchangeImpl);

        Increment(_dataDrivenRowBuckets, GetRowBucket(rowCount));

        foreach (Attribute attribute in attributes.Where(static a => a is ITestDataSource))
        {
            Increment(_dataSourceKinds, GetDataSourceKind(attribute));
        }
    }

    private delegate long RowCountCompareExchange(ref long location, long value, long comparand);

    private static void UpdateDataDrivenRowsMax(int rowCount, ref long maximum, RowCountCompareExchange compareExchange)
    {
        long currentMax = Interlocked.Read(ref maximum);
        // Stryker disable once Equality: Setting the same maximum again is an equivalent compare-exchange.
        while (rowCount > currentMax)
        {
            long previous = compareExchange(ref maximum, rowCount, currentMax);
            // Stryker disable once Block,Statement: Without this break, one extra compare-exchange observes the same maximum.
            if (previous == currentMax)
            {
                break;
            }

            currentMax = previous;
        }
    }

    /// <summary>
    /// Records the assembly-level parallelization attributes. Only the first call per session is kept.
    /// </summary>
    /// <param name="parallelizePresent">Whether <c>[assembly: Parallelize]</c> is present.</param>
    /// <param name="workers">The effective worker count from the attribute (0 is resolved to the processor count).</param>
    /// <param name="scope">The scope from the attribute.</param>
    /// <param name="hasDoNotParallelize">Whether <c>[assembly: DoNotParallelize]</c> is present.</param>
    internal void TrackAssemblyParallelization(bool parallelizePresent, int workers, Microsoft.VisualStudio.TestTools.UnitTesting.ExecutionScope scope, bool hasDoNotParallelize)
    {
        var info = new AssemblyParallelizationInfo(
            parallelizePresent,
            // Stryker disable once Conditional: Worker count is emitted only when parallelizePresent is true.
            parallelizePresent ? workers : 0,
            // Stryker disable once Conditional: Scope is emitted only when parallelizePresent is true.
            parallelizePresent ? scope.ToString() : null,
            hasDoNotParallelize);
        Interlocked.CompareExchange(ref _assemblyParallelization, info, null);
    }

    internal static string GetRowBucket(int rowCount)
        => rowCount switch
        {
            <= 0 => "0",
            1 => "1",
            <= 5 => "2-5",
            <= 10 => "6-10",
            <= 50 => "11-50",
            <= 100 => "51-100",
            _ => ">100",
        };

    internal static string GetDataSourceKind(Attribute attribute)
    {
        if (attribute is DynamicDataAttribute dynamicData)
        {
            return "DynamicData." + dynamicData.SourceType;
        }

        Type attributeType = attribute.GetType();

        // Only name MSTest's own data source attributes; user-defined sources are bucketed to avoid
        // leaking user type names and to keep cardinality bounded.
        if (attributeType.Assembly != typeof(DataRowAttribute).Assembly)
        {
            return "Custom";
        }

        string name = attributeType.Name;
        // Stryker disable once Conditional: All in-assembly ITestDataSource attributes end with Attribute; custom attributes are bucketed above.
        return name.EndsWith(AttributeSuffix, StringComparison.Ordinal)
            ? name.Substring(0, name.Length - AttributeSuffix.Length)
            : name;
    }

    private void AddExecutionCounterMetrics(Dictionary<string, object> metrics)
    {
        long testsExecuted = Interlocked.Read(ref _testsExecuted);
        long testResults = Interlocked.Read(ref _testResults);
        if (testsExecuted > 0 || testResults > 0)
        {
            metrics["mstest.execution.tests_executed"] = (double)testsExecuted;
            metrics["mstest.execution.results"] = (double)testResults;
            if (!_outcomeCounts.IsEmpty)
            {
                metrics["mstest.execution.outcomes"] = SerializeDictionary(_outcomeCounts);
            }

            metrics["mstest.retry.tests_retried"] = (double)Interlocked.Read(ref _testsRetried);
            metrics["mstest.retry.tests_passed_after_retry"] = (double)Interlocked.Read(ref _testsPassedAfterRetry);
            metrics["mstest.retry.extra_attempts"] = (double)Interlocked.Read(ref _retryExtraAttempts);
        }

        if (!_fixtureCounts.IsEmpty)
        {
            metrics["mstest.execution.fixture_failures"] = SerializeDictionary(_fixtureCounts);
        }

        if (Volatile.Read(ref _assemblyParallelization) is { } parallelization)
        {
            metrics["mstest.attribute.parallelize_present"] = AsTelemetryBool(parallelization.ParallelizePresent);
            metrics["mstest.attribute.assembly_do_not_parallelize"] = AsTelemetryBool(parallelization.DoNotParallelize);
            if (parallelization.ParallelizePresent)
            {
                metrics["mstest.attribute.parallelize_workers"] = (double)parallelization.Workers;
                if (parallelization.Scope is { } scope)
                {
                    metrics["mstest.attribute.parallelize_scope"] = scope;
                }
            }
        }
    }

    private void AddDataDrivenMetrics(Dictionary<string, object> metrics)
    {
        long dataDrivenTests = Interlocked.Read(ref _dataDrivenTests);
        if (dataDrivenTests == 0)
        {
            return;
        }

        metrics["mstest.data_driven.tests"] = (double)dataDrivenTests;
        metrics["mstest.data_driven.rows_total"] = (double)Interlocked.Read(ref _dataDrivenRowsTotal);
        metrics["mstest.data_driven.rows_max"] = (double)Interlocked.Read(ref _dataDrivenRowsMax);
        metrics["mstest.data_driven.rows_buckets"] = SerializeDictionary(_dataDrivenRowBuckets);
        if (!_dataSourceKinds.IsEmpty)
        {
            metrics["mstest.data_driven.source_kinds"] = SerializeDictionary(_dataSourceKinds);
        }
    }

    private static string GetOutcomeKey(UnitTestOutcome outcome)
        => outcome switch
        {
            UnitTestOutcome.Passed => "passed",
            UnitTestOutcome.Failed => "failed",
            UnitTestOutcome.Inconclusive => "inconclusive",
            UnitTestOutcome.Timeout => "timeout",
            UnitTestOutcome.Ignored => "ignored",
            UnitTestOutcome.NotRunnable => "not_runnable",
            UnitTestOutcome.Error => "error",
            UnitTestOutcome.Aborted => "aborted",
            UnitTestOutcome.InProgress => "in_progress",
            _ => "unknown",
        };

    private static void Increment(ConcurrentDictionary<string, long> counts, string key)
        => counts.AddOrUpdate(key, 1, static (_, count) => count + 1);

    private sealed class AssemblyParallelizationInfo
    {
        public AssemblyParallelizationInfo(bool parallelizePresent, int workers, string? scope, bool doNotParallelize)
        {
            ParallelizePresent = parallelizePresent;
            Workers = workers;
            Scope = scope;
            DoNotParallelize = doNotParallelize;
        }

        public bool ParallelizePresent { get; }

        public int Workers { get; }

        public string? Scope { get; }

        public bool DoNotParallelize { get; }
    }
}
#endif
