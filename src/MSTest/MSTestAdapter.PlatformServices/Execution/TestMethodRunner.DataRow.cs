// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using UTF = Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

/// <summary>
/// Handles folded / <c>DynamicData</c>-style (<see cref="UTF.ITestDataSource"/>) data-driven tests.
/// </summary>
internal sealed partial class TestMethodRunner
{
    private async Task<bool> TryExecuteFoldedDataDrivenTestsAsync(List<TestResult> results)
    {
        bool hasTestDataSource = false;
        int rowCount = 0;
        var outerContext = (TestContextImplementation)_testContext.Context;
        TestMethodInfo testMethodInfo = _testMethodInfo;
        Attribute[] attributes = PlatformServiceProvider.Instance.ReflectionOperations.GetCustomAttributesCached(testMethodInfo.MethodInfo);

        foreach (Attribute attribute in attributes)
        {
            if (attribute is not UTF.ITestDataSource testDataSource)
            {
                continue;
            }

            hasTestDataSource = true;
            if (testDataSource is ITestDataSourceIgnoreCapability { IgnoreMessage: { } ignoreMessage })
            {
                results.Add(TestResult.CreateIgnoredResult(ignoreMessage));
                continue;
            }

            // This code is to execute tests. To discover the tests code is in AssemblyEnumerator.TryUnfoldITestDataSource.
            // Any change made here should be reflected in AssemblyEnumerator.TryUnfoldITestDataSource as well.
            bool dataSourceHasData = false;
            foreach (object?[] data in testDataSource.GetData(_testMethodInfo.MethodInfo))
            {
                dataSourceHasData = true;
                rowCount++;

                TestMethodInfo? nextTestMethodInfo = await ExecuteDataDrivenIterationAsync(
                    outerContext,
                    testMethodInfo,
                    results,
                    (iterationContext, iterationTestMethodInfo) => ExecuteTestWithDataSourceAsync(
                        iterationContext,
                        testDataSource,
                        data,
                        actualDataAlreadyHandledDuringDiscovery: false,
                        testMethodInfo: iterationTestMethodInfo),
                    resetArgumentsAfterResponsiveIteration: true).ConfigureAwait(false);
                if (nextTestMethodInfo is null)
                {
                    break;
                }

                testMethodInfo = nextTestMethodInfo;
            }

            if (MSTestSettings.CurrentSettings.RecycleOnUnresponsiveTest
                && results.Any(static result => result.IsUnresponsive))
            {
                break;
            }

            if (!dataSourceHasData)
            {
                if (!MSTestSettings.CurrentSettings.ConsiderEmptyDataSourceAsInconclusive)
                {
                    throw testDataSource.GetExceptionForEmptyDataSource(_testMethodInfo.MethodInfo);
                }

                var inconclusiveResult = new TestResult
                {
                    Outcome = UnitTestOutcome.Inconclusive,
                };
                results.Add(inconclusiveResult);
            }
        }

#if !WINDOWS_UWP
        if (hasTestDataSource
            && _testContext.Context.TestRunCount == 1
            && MSTestTelemetryDataCollector.Current is { } collector
            && !(_test.DataShapeTrackedBy?.TryGetTarget(out MSTestTelemetryDataCollector? trackedBy) == true && ReferenceEquals(trackedBy, collector)))
        {
            collector.TrackDataDrivenTest(rowCount, attributes);
        }
#endif

        return hasTestDataSource;
    }

    private async Task<TestResult[]> ExecuteTestWithDataRowAsync(ITestContext executionContext, object dataRow, int rowIndex, TestMethodInfo testMethodInfo)
    {
        string displayName = string.Format(CultureInfo.CurrentCulture, Resource.DataDrivenResultDisplayName, _test.DisplayName, rowIndex);
        Stopwatch? stopwatch = null;

        TestResult[]? testResults;
        try
        {
            stopwatch = Stopwatch.StartNew();
            executionContext.SetDataRow(dataRow);
            executionContext.SetDisplayName(displayName);
            testResults = await ExecuteTestAsync(executionContext, testMethodInfo).ConfigureAwait(false);
        }
        finally
        {
            stopwatch?.Stop();
            executionContext.SetDataRow(null);
        }

        foreach (TestResult testResult in testResults)
        {
            testResult.DisplayName = displayName;
            testResult.Duration = stopwatch.Elapsed;
        }

        return testResults;
    }

    /// <summary>
    /// Executes one row of a data-driven test (folded <see cref="UTF.ITestDataSource"/> or
    /// <see cref="DataSourceAttribute"/>) in its own cloned <see cref="TestContextImplementation"/>.
    /// </summary>
    /// <param name="outerContext">The test context the per-row context is cloned from.</param>
    /// <param name="testMethodInfo">The test method info to run the row with.</param>
    /// <param name="results">The list the row results are appended to.</param>
    /// <param name="executeRow">Runs the row with the cloned context and the given test method info.</param>
    /// <param name="resetArgumentsAfterResponsiveIteration">
    /// Whether to clear the test method arguments after the row when it was not unresponsive.
    /// </param>
    /// <returns>
    /// The test method info to use for the next row, or <see langword="null"/> when the
    /// remaining rows must not run (unresponsive row with <c>RecycleOnUnresponsiveTest</c>).
    /// </returns>
    private static async Task<TestMethodInfo?> ExecuteDataDrivenIterationAsync(
        TestContextImplementation outerContext,
        TestMethodInfo testMethodInfo,
        List<TestResult> results,
        Func<ITestContext, TestMethodInfo, Task<TestResult[]>> executeRow,
        bool resetArgumentsAfterResponsiveIteration)
    {
        // Create a fresh TestContextImplementation per iteration so the data-driven paths are
        // structurally equivalent to the unfolded path (where each row gets its own context).
        // This isolates per-row state (captured output, diagnostic messages, result files,
        // outcome, exception, property bag mutations, ...) so a leak in any current or future
        // TestContextImplementation field cannot accumulate across rows.
        // See https://github.com/microsoft/testfx/issues/7933.
        TestContextImplementation iterationContext = outerContext.CloneForDataDrivenIteration();
        bool isUnresponsive = false;
        try
        {
            TestResult[] testResults = await executeRow(iterationContext, testMethodInfo).ConfigureAwait(false);
            FinalizeIterationAssertionFailureDiagnostics(iterationContext, outerContext, testResults);

            // Sync the iteration context's outcome with the final (post-cleanup) result before it
            // is disposed. RunTestMethod sets the context outcome *before* running
            // [TestCleanup]/Dispose, so a row whose body passes but whose cleanup fails would
            // otherwise dispose the clone while it still reports "Passed" — causing per-test
            // resources keyed off the outcome (e.g. TestTempDirectory retention) to treat a failed
            // row as passing. The fast path already does this via SetOutcome after aggregation.
            iterationContext.SetOutcome(GetAggregateOutcome(testResults));

            results.AddRange(testResults);
            isUnresponsive = testResults.Any(static result => result.IsUnresponsive);

            // An unresponsive row recycles the host (stop iterating) or gets a fresh
            // TestMethodInfo, since the previous instance may still be used by the abandoned row.
            return !isUnresponsive
                ? testMethodInfo
                : MSTestSettings.CurrentSettings.RecycleOnUnresponsiveTest
                    ? null
                    : testMethodInfo.CloneForDataRowAfterUnresponsiveTest();
        }
        finally
        {
            if (resetArgumentsAfterResponsiveIteration && !isUnresponsive)
            {
                testMethodInfo.SetArguments(null);
            }

            iterationContext.Dispose();
        }
    }

    private static void FinalizeIterationAssertionFailureDiagnostics(
        TestContextImplementation iterationContext,
        TestContextImplementation outerContext,
        TestResult[] results)
    {
#if !WINDOWS_UWP && !WIN_UI
        if (results.Length == 0)
        {
            iterationContext.TransferAssertionFailureDiagnosticsTo(outerContext);
        }
        else
        {
            iterationContext.FinalizeAssertionFailureDiagnosticsExecution(results, resetCaptureBudget: false);
        }
#endif
    }
}
