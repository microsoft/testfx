// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Deployment;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

/// <summary>
/// Class responsible for execution of tests at assembly level and sending tests via framework handle.
/// </summary>
#pragma warning disable CA1852 // Seal internal types - This class is inherited in tests.
#pragma warning disable CA1001 // Types that own disposable fields should be disposable - not important to dispose the SemaphoreSlim, we don't access AvailableWaitHandle.
[StackTraceHidden]
internal partial class TestExecutionManager
#pragma warning restore CA1001 // Types that own disposable fields should be disposable
{
    /// <summary>
    /// Dictionary for test run parameters.
    /// </summary>
    private readonly IDictionary<string, object> _sessionParameters;
    private readonly Func<Func<Task>, Task> _taskFactory;
    private readonly SemaphoreSlim _progressReporterLock = new(1, 1);
    private long _progressTotalUnits;
    private long _progressCompletedUnits;

    // Tests that finished executing (skipped dependents excluded); the adaptive parallelism controller derives the
    // throughput it optimizes from it.
    private long _completedTestCount;
    // Stryker disable once Unary: Sealing the progress plan resets this before the first progress report.
    private int _lastReportedProgressPercentage = -1;

    /// <summary>
    /// Specifies whether the test run is canceled or not.
    /// </summary>
    private TestRunCancellationToken? _testRunCancellationToken;

    /// <summary>
    /// Random number generator used to shuffle test execution order when <see cref="MSTestSettings.RandomizeTestOrder"/> is enabled.
    /// Mutated only on the source-processing thread before parallel workers are started.
    /// </summary>
    private Random? _testOrderRandom;

    /// <summary>
    /// Recorder used to report test start/end/results back to the host. Supplied at the adapter boundary and set
    /// once per run in <see cref="ExecuteTestsAsync"/> before any source is processed.
    /// </summary>
    private ITestResultRecorder _testResultRecorder = null!;

    /// <summary>
    /// Initializes a new instance of the <see cref="TestExecutionManager"/> class.
    /// </summary>
    public TestExecutionManager()
        : this(null)
    {
    }

    internal TestExecutionManager(Func<Func<Task>, Task>? taskFactory = null)
    {
        _sessionParameters = new Dictionary<string, object>();
        _taskFactory = taskFactory ?? DefaultFactoryAsync;
    }

    private static Task DefaultFactoryAsync(Func<Task> taskGetter)
    {
        // Stryker disable once Equality: The STA branch also requires Windows and is never taken in the Linux mutation job.
        if (MSTestSettings.RunConfigurationSettings.ExecutionApartmentState == ApartmentState.STA
            && RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        // Stryker disable once Block: The Linux mutation job cannot use a Windows STA thread.
        {
            // This is best we can do to execute in STA thread.
            return StaThreadHelper.RunOnStaThreadAsync(taskGetter);
        }
        else
        {
            // On single-threaded wasm runtimes (browser-wasm / wasi-wasm) there is no thread pool, so
            // Task.Run would offload to a queue that never runs and the awaiting caller would hang.
            // Run inline instead; parallelism is irrelevant there since there is only one thread.
            if (!RuntimeContext.IsMultiThreaded)
            // Stryker disable once Block: This branch requires a single-threaded WASM runtime.
            {
                return taskGetter();
            }

            // NOTE: If you replace this with `return taskGetter()`, you will break parallel tests.
            return Task.Run(taskGetter);
        }
    }

    /// <summary>
    /// Provider for the test filter, supplied at the adapter boundary and set once per run in
    /// <see cref="ExecuteTestsAsync"/> so the filter is built at the same point (and with the same per-source
    /// timing) as before.
    /// </summary>
    private ITestElementFilterProvider? _testElementFilterProvider;
    private List<UnitTestElement>? _unpartitionedTests;

    internal TestPartition? Partition { get; set; }

    internal Func<long, long, bool, Task>? ProgressReporter { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the informational test parallelization banner is reported.
    /// </summary>
    internal bool ShowParallelizationBanner { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether any test executed has failed.
    /// </summary>
    private bool _hasAnyTestFailed;

    /// <summary>
    /// Set when a test became unresponsive and <c>RecycleOnUnresponsiveTest</c> is enabled: the process is considered
    /// contaminated, so no further test is started in it.
    /// </summary>
    private volatile bool _isRecycleRequested;
    private string? _unresponsiveTestName;

    /// <summary>
    /// Runs the tests.
    /// </summary>
    /// <param name="tests">Tests to be run.</param>
    /// <param name="deploymentContext">Host-provided test-run directory and run settings XML.</param>
    /// <param name="messageLogger">Logger used to report test messages back to the host.</param>
    /// <param name="testResultRecorder">Recorder used to report test results back to the host.</param>
    /// <param name="filterProvider">Provider for the test filter, or <see langword="null"/> for no filter.</param>
    /// <param name="runCancellationToken">Test run cancellation token.</param>
    internal async Task RunTestsAsync(IEnumerable<UnitTestElement> tests, DeploymentContext deploymentContext, IAdapterMessageLogger messageLogger, ITestResultRecorder testResultRecorder, ITestElementFilterProvider? filterProvider, TestRunCancellationToken runCancellationToken)
    {
        DebugEx.Assert(tests is not null, "tests");
        DebugEx.Assert(deploymentContext is not null, "deploymentContext");
        DebugEx.Assert(messageLogger is not null, "messageLogger");
        DebugEx.Assert(runCancellationToken is not null, "runCancellationToken");

        _testRunCancellationToken = runCancellationToken;
        _unpartitionedTests = null;
        _isRecycleRequested = false;
        _unresponsiveTestName = null;
        PlatformServiceProvider.Instance.TestRunCancellationToken = _testRunCancellationToken;

        bool isDeploymentDone = Deploy(tests, deploymentContext, messageLogger);

        // Placing this after deployment since we need information post deployment that we pass in as properties.
        CacheSessionParameters(deploymentContext.RunSettingsXml, messageLogger);

        // Execute the tests
        await ExecuteTestsAsync(tests, deploymentContext, messageLogger, testResultRecorder, filterProvider, isDeploymentDone).ConfigureAwait(false);

        if (!_hasAnyTestFailed)
        {
            PlatformServiceProvider.Instance.TestDeployment.Cleanup();
        }
    }

    internal async Task RunTestsAsync(IEnumerable<string> sources, DeploymentContext deploymentContext, IAdapterMessageLogger messageLogger, ITestResultRecorder testResultRecorder, ITestElementFilterProvider? filterProvider, ITestSourceHandler testSourceHandler, bool isMTP, TestRunCancellationToken cancellationToken)
    {
        _testRunCancellationToken = cancellationToken;
        _isRecycleRequested = false;
        _unresponsiveTestName = null;
        PlatformServiceProvider.Instance.TestRunCancellationToken = _testRunCancellationToken;
        _unpartitionedTests = Partition is null ? null : [];

        var discoverySink = new TestCaseDiscoverySink();

        var tests = new List<UnitTestElement>();

        IAdapterMessageLogger logger = messageLogger;

        // deploy everything first.
        foreach (string source in sources)
        {
            _testRunCancellationToken?.ThrowIfCancellationRequested();

            // discover the tests
            await GetUnitTestDiscoverer(testSourceHandler).DiscoverTestsInSourceAsync(source, logger, discoverySink, deploymentContext.RunSettingsXml, filterProvider, isMTP).ConfigureAwait(false);
            tests.AddRange(discoverySink.TestElements);

            // Clear discoverSinksTests so that it just stores test for one source at one point of time
            discoverySink.TestElements.Clear();
        }

        _progressTotalUnits = tests.Count;
        _progressCompletedUnits = 0;
        _lastReportedProgressPercentage = 0;

        // Publish the sealed plan even when it is empty: an explicit 0/0 snapshot is the only way a consumer can tell a
        // genuinely empty selection apart from a producer that never reported progress.
        if (ProgressReporter is { } progressReporter)
        {
            await progressReporter(0, _progressTotalUnits, true).ConfigureAwait(false);
        }

        bool isDeploymentDone = Deploy(tests, deploymentContext, messageLogger);

        // Placing this after deployment since we need information post deployment that we pass in as properties.
        CacheSessionParameters(deploymentContext.RunSettingsXml, messageLogger);

        // Run tests.
        await ExecuteTestsAsync(tests, deploymentContext, messageLogger, testResultRecorder, filterProvider, isDeploymentDone).ConfigureAwait(false);

        if (!_hasAnyTestFailed)
        {
            PlatformServiceProvider.Instance.TestDeployment.Cleanup();
        }
    }

    /// <summary>
    /// Runs deployment for the given tests via the platform-agnostic deployment service using the neutral
    /// <see cref="DeploymentContext"/> supplied by the adapter boundary.
    /// </summary>
    private static bool Deploy(IEnumerable<UnitTestElement> tests, DeploymentContext deploymentContext, IAdapterMessageLogger messageLogger)
        => PlatformServiceProvider.Instance.TestDeployment.Deploy(tests, deploymentContext, messageLogger);

    internal Func<ITestSourceHandler, UnitTestDiscoverer>? UnitTestDiscovererFactory { get; set; }

    internal virtual UnitTestDiscoverer GetUnitTestDiscoverer(ITestSourceHandler testSourceHandler)
    {
        if (Partition is { } partition)
        {
            // A UID-narrowed discovery cache cannot define stable partition placement.
            return new(testSourceHandler, partition, test => (_unpartitionedTests ??= []).Add(test));
        }

        return UnitTestDiscovererFactory?.Invoke(testSourceHandler) ?? new(testSourceHandler);
    }
}
