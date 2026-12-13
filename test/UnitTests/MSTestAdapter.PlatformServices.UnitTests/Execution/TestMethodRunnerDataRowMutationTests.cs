// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;
using AwesomeAssertions.Execution;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;

using Moq;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public sealed class TestMethodRunnerDataRowMutationTests : TestContainer
{
    private const int RendezvousTimeoutSeconds = 30;
    private const int CleanupTimeoutSeconds = 30;

    private readonly TestablePlatformServiceProvider _testablePlatformServiceProvider;
    private readonly TestContextImplementation _testContextImplementation;
    private readonly TestClassInfo _testClassInfo;

    public TestMethodRunnerDataRowMutationTests()
    {
        _testablePlatformServiceProvider = new TestablePlatformServiceProvider();
        _testablePlatformServiceProvider.SetupMockReflectionOperations();
        PlatformServiceProvider.Instance = _testablePlatformServiceProvider;
        _testContextImplementation = new TestContextImplementation(DefaultTestMethod(), null, new Dictionary<string, object?>(), null, null);
        _testClassInfo = new TestClassInfo(typeof(DataRowSubject), typeof(DataRowSubject).GetConstructor([])!, isParameterlessConstructor: true, new TestClassAttribute(), new TestAssemblyInfo(typeof(DataRowSubject).Assembly));
    }

    public async Task LegacyDataSource_SetsTheDisplayNameOfEachRowOnItsContext()
    {
        SetupLegacyRows(rowCount: 2);
        var displayNames = new List<string?>();
        TestMethodRunner runner = CreateLegacyRunner(info =>
        {
            displayNames.Add(info.TestContext.Context.TestDisplayName);

            return Passed();
        });

        TestResult[] results = await runner.RunTestMethodAsync();

        displayNames.Should().Equal("NoArgs (Data Row 0)", "NoArgs (Data Row 1)");
        results.Select(r => r.DisplayName).Should().Equal("NoArgs (Data Row 0)", "NoArgs (Data Row 1)");
    }

    public async Task ExecuteAsync_CountsDataDrivenShapeOnlyOnTheFirstAttempt()
    {
        MSTestTelemetryDataCollector? previousCollector = MSTestTelemetryDataCollector.Current;
        var collector = new MSTestTelemetryDataCollector();
        MSTestTelemetryDataCollector.Current = collector;

        try
        {
            MethodInfo methodInfo = typeof(DataRowSubject).GetMethod(nameof(DataRowSubject.WithRows))!;
            _testablePlatformServiceProvider.MockReflectionOperations
                .Setup(reflection => reflection.GetCustomAttributes(methodInfo))
                .Returns([new DataRowAttribute(1), new DataRowAttribute(2), new DataRowAttribute(3)]);

            var testMethodInfo = new TestMethodInfo(methodInfo, _testClassInfo)
            {
                Executor = new DelegateExecutor(_ => Passed()),
            };
            var testMethod = new TestMethod(nameof(DataRowSubject.WithRows), typeof(DataRowSubject).FullName!, "dummyAssemblyName", displayName: null);
            var testContext = new TestContextImplementation(testMethod, null, new Dictionary<string, object?>(), null, null);
            var runner = new TestMethodRunner(testMethodInfo, testMethod, testContext);

            await runner.ExecuteAsync(null, null, null, null);
            await runner.ExecuteAsync(null, null, null, null);

            testContext.Context.TestRunCount.Should().Be(2);
            Dictionary<string, object> metrics = collector.BuildDiscoveryMetrics();
            metrics["mstest.data_driven.tests"].Should().Be(1d);
            metrics["mstest.data_driven.rows_total"].Should().Be(3d);
            metrics["mstest.data_driven.rows_buckets"].Should().Be("""{"2-5":1}""");
            metrics["mstest.data_driven.source_kinds"].Should().Be("""{"DataRow":3}""");
        }
        finally
        {
            MSTestTelemetryDataCollector.Current = previousCollector;
        }
    }

    public async Task FoldedDataSource_OverlappingUnresponsiveRowsKeepTheirOwnContextThroughCleanup()
    {
        const int TestTimeoutMilliseconds = 1_000;
        const int GracePeriodMilliseconds = 100;
        MSTestSettings.PopulateSettings(
            $"<RunSettings><MSTest><TestTimeoutGracePeriod>{GracePeriodMilliseconds}</TestTimeoutGracePeriod><RecycleOnUnresponsiveTest>false</RecycleOnUnresponsiveTest></MSTest></RunSettings>",
            logger: null,
            configuration: null);
        var probe = new OverlappingRowsProbe();
        OverlappingRowsSubject.Probe = probe;

        MethodInfo method = typeof(OverlappingRowsSubject).GetMethod(nameof(OverlappingRowsSubject.TestMethod))!;
        _testablePlatformServiceProvider.MockReflectionOperations
            .Setup(rf => rf.GetCustomAttributes(method))
            .Returns([new DataRowAttribute(1), new DataRowAttribute(2)]);

        var classInfo = new TestClassInfo(
            typeof(OverlappingRowsSubject),
            typeof(OverlappingRowsSubject).GetConstructor([]),
            isParameterlessConstructor: true,
            new TestClassAttribute(),
            new TestAssemblyInfo(typeof(OverlappingRowsSubject).Assembly))
        {
            TestCleanupMethod = typeof(OverlappingRowsSubject).GetMethod(nameof(OverlappingRowsSubject.TestCleanup)),
        };
        var testMethodInfo = new TestMethodInfo(method, classInfo)
        {
            Executor = new AsyncDelegateExecutor(async info =>
            {
                probe.RegisterTestMethodInfo((TestContextImplementation)info.TestContext, info);
                TestResult result = await info.InvokeAsync(null).ConfigureAwait(false);
                probe.Results.Add(result);
                return [result];
            }),
            TimeoutInfo = TimeoutInfo.FromTimeoutAttribute(
                new TimeoutAttribute(TestTimeoutMilliseconds) { CooperativeCancellation = true }),
        };
        var testMethod = new TestMethod(nameof(OverlappingRowsSubject.TestMethod), typeof(OverlappingRowsSubject).FullName!, "dummyAssemblyName", displayName: null);
        var runner = new TestMethodRunner(testMethodInfo, testMethod, _testContextImplementation);
        Task<TestResult[]>? execution = null;

        try
        {
            execution = runner.ExecuteAsync(null, null, null, null);
            await WaitAsync(probe.SecondRowStarted.Task, RendezvousTimeoutSeconds);

            probe.Results.Should().ContainSingle().Which.IsUnresponsive.Should().BeTrue();
            TestContextImplementation secondContext = probe.SecondRowContext!;
            UnitTestOutcome secondRowInitialOutcome = secondContext.CurrentTestOutcome;
            CancellationTokenSource secondRowCancellationTokenSource = secondContext.CancellationTokenSource;
            // A late cleanup must not replace a cancelled token source belonging to the next row.
            secondRowCancellationTokenSource.Cancel();
            probe.ReleaseFirstRow.TrySetResult(true);

            Task firstWorker = probe.FirstWorker ?? throw new InvalidOperationException("The first row worker was not captured.");
            await WaitAsync(firstWorker, CleanupTimeoutSeconds);
            await WaitAsync(probe.FirstRowCleanupCompleted.Task, CleanupTimeoutSeconds);

            TestContextImplementation? firstRowCleanupContext = probe.FirstRowCleanupContext;
            UnitTestOutcome secondRowOutcomeAfterFirstCleanup = secondContext.CurrentTestOutcome;
            CancellationTokenSource secondRowCancellationTokenSourceAfterFirstCleanup = secondContext.CancellationTokenSource;
            probe.ReleaseSecondRow.TrySetResult(true);
            TestResult[] results = await WaitAsync(execution, CleanupTimeoutSeconds);
            using (new AssertionScope())
            {
                firstRowCleanupContext.Should().BeSameAs(probe.FirstRowContext);
                secondRowOutcomeAfterFirstCleanup.Should().Be(secondRowInitialOutcome);
                secondRowCancellationTokenSourceAfterFirstCleanup.Should().BeSameAs(secondRowCancellationTokenSource);
                secondRowCancellationTokenSource.IsCancellationRequested.Should().BeTrue();
                results.Select(result => result.Outcome).Should().Equal(UnitTestOutcome.Timeout, UnitTestOutcome.Passed);
                results[0].IsUnresponsive.Should().BeTrue();
            }
        }
        finally
        {
            probe.ReleaseFirstRow.TrySetResult(true);
            probe.ReleaseSecondRow.TrySetResult(true);
            try
            {
                if (execution is not null)
                {
                    await WaitAsync(execution, CleanupTimeoutSeconds);
                }

                if (probe.FirstWorker is { } firstWorker)
                {
                    await WaitAsync(firstWorker, CleanupTimeoutSeconds);
                    await WaitAsync(probe.FirstRowCleanupCompleted.Task, CleanupTimeoutSeconds);
                }

                if (probe.SecondRowContext is not null)
                {
                    await WaitAsync(probe.SecondRowCleanupCompleted.Task, CleanupTimeoutSeconds);
                }
            }
            finally
            {
                OverlappingRowsSubject.Probe = null;
                MSTestSettings.Reset();
            }
        }
    }

    public async Task LegacyDataSource_ReportsTheSameDurationForEveryResultOfARow()
    {
        SetupLegacyRows(rowCount: 1);
        TestMethodRunner runner = CreateLegacyRunner(_ =>
        {
            SpinUntilStopwatchAdvances();

            return PassedResults(2000);
        });

        TestResult[] results = await runner.RunTestMethodAsync();

        // The runner stops the stopwatch of the row once its method is done, so every result gets the very same duration.
        results.Select(r => r.Duration).Distinct().Should().ContainSingle().Which.Should().BeGreaterThan(TimeSpan.Zero);
    }

    public async Task ExecuteTestWithDataRow_PublishesTheRowToTheContextOnlyWhileTheRowRuns()
    {
        // Only .NET Framework exposes the row through TestContext.DataRow, so the publication is verified on the context itself.
        // The method is private and its context is always a TestContextImplementation when reached through RunTestMethodAsync.
        object row = new();
        var events = new List<string>();
        var context = new Mock<ITestContext>();
        context.Setup(c => c.SetDataRow(It.IsAny<object?>()))
            .Callback<object?>(published => events.Add(published is null ? "clear row" : "set row"));
        TestMethodRunner runner = CreateLegacyRunner(_ =>
        {
            events.Add("run method");

            return Passed();
        });
        MethodInfo executeTestWithDataRow = typeof(TestMethodRunner).GetMethod("ExecuteTestWithDataRowAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var testMethodInfo = (TestMethodInfo)typeof(TestMethodRunner).GetField("_testMethodInfo", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runner)!;

        TestResult[] results = await (Task<TestResult[]>)executeTestWithDataRow.Invoke(runner, [context.Object, row, 3, testMethodInfo])!;

        events.Should().Equal("set row", "run method", "clear row");
        context.Verify(c => c.SetDataRow(row), Times.Once());
        results.Should().ContainSingle().Which.DisplayName.Should().Be("NoArgs (Data Row 3)");
    }

#if !WINDOWS_UWP && !WIN_UI
    public async Task LegacyDataSource_AttachesTheDiagnosticsCapturedByARowWithoutResultToTheResultOfTheRun()
    {
        EnableCapture();
        using var scope = new TempDirectoryScope();
        using TestContextImplementation outerContext = CreateContextWithResultsDirectory(scope.Root);
        SetupLegacyRows(rowCount: 1);
        TestMethodRunner runner = CreateLegacyRunner(
            _ =>
            {
                TestContextImplementation.CaptureAssertionFailureDiagnostics("row without result", "expected", "actual");

                return [];
            },
            outerContext);

        TestResult[] results = await runner.RunTestMethodAsync();

        TestResult result = results.Should().ContainSingle().Which;
        result.Outcome.Should().Be(UnitTestOutcome.Unknown);
        IList<string>? resultFiles = result.ResultFiles;
        resultFiles.Should().ContainSingle().Which.Should().EndWith(".json");
        File.Exists(resultFiles![0]).Should().BeTrue();
    }

    public async Task LegacyDataSource_AttachesTheDiagnosticsOfARowToTheResultOfThatRow()
    {
        EnableCapture();
        using var scope = new TempDirectoryScope();
        using TestContextImplementation outerContext = CreateContextWithResultsDirectory(scope.Root);
        SetupLegacyRows(rowCount: 2);
        int call = 0;
        TestMethodRunner runner = CreateLegacyRunner(
            _ =>
            {
                if (call++ == 1)
                {
                    TestContextImplementation.CaptureAssertionFailureDiagnostics("second row failure", "expected", "actual");
                }

                return Failed();
            },
            outerContext);

        TestResult[] results = await runner.RunTestMethodAsync();

        results.Should().HaveCount(2);
        results[0].ResultFiles.Should().BeNullOrEmpty();
        IList<string>? secondRowFiles = results[1].ResultFiles;
        secondRowFiles.Should().ContainSingle().Which.Should().EndWith(".json");
        File.Exists(secondRowFiles![0]).Should().BeTrue();
    }

    public async Task LegacyDataSource_SharesTheCaptureBudgetOfTheTestAcrossItsRows()
    {
        EnableCapture();
        using var scope = new TempDirectoryScope();
        using TestContextImplementation outerContext = CreateContextWithResultsDirectory(scope.Root);
        SetupLegacyRows(rowCount: 2);
        TestMethodRunner runner = CreateLegacyRunner(
            _ =>
            {
                // More captures than the budget allows for one test, so that the first row exhausts it.
                for (int capture = 0; capture < 5; capture++)
                {
                    TestContextImplementation.CaptureAssertionFailureDiagnostics($"failure {capture}", "expected", "actual");
                }

                return Failed();
            },
            outerContext);

        TestResult[] results = await runner.RunTestMethodAsync();

        results.Should().HaveCount(2);
        results[0].ResultFiles.Should().NotBeNullOrEmpty();
        results[1].ResultFiles.Should().BeNullOrEmpty("the budget is only reset once the whole test is done");
    }
#endif

    protected override void Dispose(bool disposing)
    {
        if (!IsDisposed)
        {
            base.Dispose(disposing);
            PlatformServiceProvider.Instance = null;
            MSTestSettings.Reset();
        }
    }

    private static TestResult[] Passed()
        => [new TestResult { Outcome = UnitTestOutcome.Passed }];

    private static TestResult[] PassedResults(int count)
    {
        var results = new TestResult[count];
        for (int i = 0; i < results.Length; i++)
        {
            results[i] = new TestResult { Outcome = UnitTestOutcome.Passed };
        }

        return results;
    }

    private static TestMethod DefaultTestMethod()
        => new(nameof(DataRowSubject.NoArgs), typeof(DataRowSubject).FullName!, "dummyAssemblyName", displayName: null);

    // Makes sure the stopwatch of the runner, which is already running, has measured a non-zero duration whatever the clock resolution.
    private static void SpinUntilStopwatchAdvances()
    {
        var spinner = Stopwatch.StartNew();
        while (spinner.Elapsed == TimeSpan.Zero)
        {
            // Wait for the stopwatch clock resolution to advance.
        }
    }

#if !WINDOWS_UWP && !WIN_UI
    private static TestResult[] Failed()
        => [new TestResult { Outcome = UnitTestOutcome.Failed }];

    private static void EnableCapture()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTest>
                <CaptureAssertionFailureDiagnostics>true</CaptureAssertionFailureDiagnostics>
              </MSTest>
            </RunSettings>
            """;

        MSTestSettings settings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, logger: null)!;
        MSTestSettings.PopulateSettings(settings);
    }

    private static TestContextImplementation CreateContextWithResultsDirectory(string resultsDirectory)
    {
        var context = new TestContextImplementation(DefaultTestMethod(), null, new Dictionary<string, object?> { ["TestResultsDirectory"] = resultsDirectory }, null, null);
        context.Context.TestRunCount = 1;

        return context;
    }
#endif

    private TestMethodRunner CreateLegacyRunner(Func<TestMethodInfo, TestResult[]> execute, TestContextImplementation? testContext = null)
    {
        MethodInfo method = typeof(DataRowSubject).GetMethod(nameof(DataRowSubject.NoArgs))!;
        _testablePlatformServiceProvider.MockReflectionOperations
            .Setup(rf => rf.GetCustomAttributes(method))
            .Returns([new DataSourceAttribute("DummyConnectionString", "DummyTableName")]);
        var testMethodInfo = new TestMethodInfo(method, _testClassInfo) { Executor = new DelegateExecutor(execute) };

        return new TestMethodRunner(testMethodInfo, DefaultTestMethod(), testContext ?? _testContextImplementation);
    }

    private void SetupLegacyRows(int rowCount)
        => _testablePlatformServiceProvider.MockTestDataSource
            .Setup(tds => tds.GetData(It.IsAny<ITestMethod>(), It.IsAny<ITestContext>()))
            .Returns(Enumerable.Range(0, rowCount).Cast<object>());

    private static async Task<TResult> WaitAsync<TResult>(Task<TResult> task, int guardSeconds)
    {
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(guardSeconds));
        Task completed = await Task.WhenAny(task, Task.Delay(Timeout.Infinite, guard.Token));
        completed.Should().BeSameAs(task, "the operation is expected to complete within its guard time");

        return await task;
    }

    private static async Task WaitAsync(Task task, int guardSeconds)
    {
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(guardSeconds));
        Task completed = await Task.WhenAny(task, Task.Delay(Timeout.Infinite, guard.Token));
        completed.Should().BeSameAs(task, "the worker is expected to complete within its guard time");
        await task;
    }

    public sealed class DataRowSubject
    {
        public void NoArgs()
        {
        }

        public void WithRows(int value)
        {
        }
    }

    private sealed class AsyncDelegateExecutor(Func<TestMethodInfo, Task<TestResult[]>> execute) : TestMethodAttribute
    {
        public override Task<TestResult[]> ExecuteAsync(ITestMethod testMethod) => execute((TestMethodInfo)testMethod);
    }

    internal sealed class OverlappingRowsProbe
    {
        private int _cleanupCount;

        public TaskCompletionSource<bool> SecondRowStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> ReleaseFirstRow { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> ReleaseSecondRow { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> FirstRowCleanupCompleted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> SecondRowCleanupCompleted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<TestResult> Results { get; } = [];

        public Task? FirstWorker { get; set; }

        public TestContextImplementation? FirstRowContext { get; set; }

        public TestContextImplementation? SecondRowContext { get; set; }

        public TestContextImplementation? FirstRowCleanupContext { get; set; }

        private Dictionary<TestContextImplementation, TestMethodInfo> TestMethodInfos { get; } = [];

        public Task StartRow(int row, TestContextImplementation context)
        {
            if (row == 1)
            {
                FirstRowContext = context;
                FirstWorker = RunFirstRowAsync();
                return FirstWorker;
            }

            SecondRowContext = context;
            SecondRowStarted.TrySetResult(true);
            return ReleaseSecondRow.Task;
        }

        public void CompleteCleanup(TestContextImplementation context)
        {
            if (Interlocked.Increment(ref _cleanupCount) == 1)
            {
                FirstRowCleanupContext = context;
                FirstRowCleanupCompleted.TrySetResult(true);
            }
            else
            {
                SecondRowCleanupCompleted.TrySetResult(true);
            }
        }

        public void RegisterTestMethodInfo(TestContextImplementation context, TestMethodInfo testMethodInfo)
            => TestMethodInfos[context] = testMethodInfo;

        public TestMethodInfo GetTestMethodInfo(TestContextImplementation context)
            => TestMethodInfos[context];

        private async Task RunFirstRowAsync()
            => await ReleaseFirstRow.Task.ConfigureAwait(false);
    }

    public sealed class OverlappingRowsSubject
    {
        internal static OverlappingRowsProbe? Probe { get; set; }

        public TestContext? TestContext { get; set; }

        public Task TestMethod(int row)
            => Probe!.StartRow(row, (TestContextImplementation)Microsoft.VisualStudio.TestTools.UnitTesting.TestContext.Current!);

        public void TestCleanup()
        {
            var context = (TestContextImplementation)Microsoft.VisualStudio.TestTools.UnitTesting.TestContext.Current!;
            Probe!.CompleteCleanup((TestContextImplementation)Probe.GetTestMethodInfo(context).TestContext);
        }
    }

    private sealed class DelegateExecutor(Func<TestMethodInfo, TestResult[]> execute) : TestMethodAttribute
    {
        public override Task<TestResult[]> ExecuteAsync(ITestMethod testMethod) => Task.FromResult(execute((TestMethodInfo)testMethod));
    }

#if !WINDOWS_UWP && !WIN_UI
    private sealed class TempDirectoryScope : IDisposable
    {
        public TempDirectoryScope()
        {
            Root = Path.Combine(Path.GetTempPath(), "MSTestRunnerDataRowMutationTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
#endif
}
