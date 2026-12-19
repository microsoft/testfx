// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Hosts;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
public sealed class CTRLPlusCCancellationTokenSourceTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void FirstCtrlC_CancelsToken_AndDoesNotExitProcess()
    {
        var console = new CancelableConsole();
        var environment = new RecordingEnvironment();
        using var source = new CTRLPlusCCancellationTokenSource(console, logger: null, environment);

        console.FireCancelKeyPress();

        Assert.IsTrue(source.CancellationToken.IsCancellationRequested);
        Assert.IsTrue(source.WasCancellationRequestedByConsole);
        Assert.IsNull(environment.ExitCode, "Environment.Exit must not be called on the first Ctrl+C press.");
    }

    [TestMethod]
    public void SecondCtrlC_TriggersForceExit_WithTestSessionAbortedExitCode()
    {
        var console = new CancelableConsole();
        var environment = new RecordingEnvironment();
        using var source = new CTRLPlusCCancellationTokenSource(console, logger: null, environment);

        console.FireCancelKeyPress();
        console.FireCancelKeyPress();

        Assert.IsTrue(source.CancellationToken.IsCancellationRequested);
        Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
    }

    [TestMethod]
    public void SecondCtrlC_InvokesForceExitActionBeforeExitingController()
    {
        var console = new CancelableConsole();
        var environment = new RecordingEnvironment();
        using var source = new CTRLPlusCCancellationTokenSource(console, logger: null, environment);
        bool forceExitActionInvoked = false;
        using IDisposable registration = source.RegisterForceExitAction(() =>
        {
            Assert.IsNull(environment.ExitCode, "The child force-exit action must run before the controller exits.");
            forceExitActionInvoked = true;
        });

        console.FireCancelKeyPress();
        console.FireCancelKeyPress();

        Assert.IsTrue(forceExitActionInvoked);
        Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
    }

    [TestMethod]
    public void DisposedForceExitRegistration_DoesNotInvokeAction()
    {
        var console = new CancelableConsole();
        var environment = new RecordingEnvironment();
        using var source = new CTRLPlusCCancellationTokenSource(console, logger: null, environment);
        bool forceExitActionInvoked = false;
        source.RegisterForceExitAction(() => forceExitActionInvoked = true).Dispose();

        console.FireCancelKeyPress();
        console.FireCancelKeyPress();

        Assert.IsFalse(forceExitActionInvoked);
        Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
    }

    [TestMethod]
    public async Task SecondCtrlC_ReportsStatusAfterStoppingTheChildAndBeforeExiting()
    {
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        using CTRLPlusCCancellationTokenSource source = new(console, logger: null, environment) { ForceExitStatusTimeout = Timeout.InfiniteTimeSpan };
        List<string> events = [];
        using IDisposable childRegistration = source.RegisterForceExitAction(() => events.Add("stop child"));
        using IDisposable statusRegistration = source.RegisterForceExitStatusAction(() =>
        {
            Assert.IsNull(environment.ExitCode);
            events.Add("idle");
        });

        console.FireCancelKeyPress();
        Assert.IsEmpty(events);
        await StartForceExit(console).TimeoutAfterAsync(TimeSpan.FromSeconds(30));

        Assert.AreEqual("stop child\nidle", string.Join("\n", events));
        Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
    }

    [TestMethod]
    [UnsupportedOSPlatform("browser")]
    public async Task SecondCtrlC_ExitsWhenStatusReportingIsBlocked()
    {
        // The product's bounded wait is much shorter; allow for loaded test agents and worker scheduling.
        var observationLimit = TimeSpan.FromSeconds(15);
        var cleanupLimit = TimeSpan.FromSeconds(30);
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        RecordingLogger logger = new();
        using CTRLPlusCCancellationTokenSource source = new(console, logger, environment);
        using ManualResetEventSlim releaseStatus = new();
        TaskCompletionSource<bool> statusStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> statusStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable registration = source.RegisterForceExitStatusAction(() =>
        {
            statusStarted.TrySetResult(true);
            try
            {
                releaseStatus.Wait(CancellationToken.None);
            }
            finally
            {
                statusStopped.TrySetResult(true);
            }
        });

        console.FireCancelKeyPress();
        var forceExit = Task.Run(console.FireCancelKeyPress, CancellationToken.None);
        bool exitedBeforeRelease;
        int? exitCodeBeforeRelease;
        try
        {
            await statusStarted.Task.TimeoutAfterAsync(cleanupLimit);
            exitedBeforeRelease = await Task.WhenAny(forceExit, Task.Delay(observationLimit, CancellationToken.None)) == forceExit;
            exitCodeBeforeRelease = environment.ExitCode;
        }
        finally
        {
            releaseStatus.Set();
            await forceExit.TimeoutAfterAsync(cleanupLimit);
            await statusStopped.Task.TimeoutAfterAsync(cleanupLimit);
        }

        Assert.IsTrue(exitedBeforeRelease, "Force exit must not wait indefinitely for terminal status output.");
        Assert.AreEqual((int)ExitCode.TestSessionAborted, exitCodeBeforeRelease);
        Assert.AreEqual(0, logger.WarningCount);
        Assert.IsNull(logger.LastWarning);
    }

    [TestMethod]
    public void DisposedForceExitStatusRegistration_DoesNotReplaceTheChildAction()
    {
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        using CTRLPlusCCancellationTokenSource source = new(console, logger: null, environment);
        List<string> events = [];
        using IDisposable childRegistration = source.RegisterForceExitAction(() => events.Add("stop child"));
        source.RegisterForceExitStatusAction(() => events.Add("idle")).Dispose();

        console.FireCancelKeyPress();
        console.FireCancelKeyPress();

        Assert.AreEqual("stop child", string.Join("\n", events));
        Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
    }

    [TestMethod]
    public async Task ForceExit_ReportsIdleOnceWhenTheHostLaterCompletes()
    {
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        using CTRLPlusCCancellationTokenSource source = new(console, logger: null, environment) { ForceExitStatusTimeout = Timeout.InfiniteTimeSpan };
        TaskCompletionSource<int> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> states = [];
        using ProgramStatusHost host = new(
            new DeferredHost(completion.Task), states.Add, source, () => source.WasCancellationRequestedByConsole,
            isHotReloadEnabled: false, serviceProvider: new ServiceProvider());

        Task<int> run = host.RunAsync();
        try
        {
            console.FireCancelKeyPress();
            Assert.AreEqual("working", string.Join("\n", states));
            await StartForceExit(console).TimeoutAfterAsync(TimeSpan.FromSeconds(30));
            Assert.AreEqual("working\nidle", string.Join("\n", states));
        }
        finally
        {
            completion.TrySetResult((int)ExitCode.TestSessionAborted);
            await run.TimeoutAfterAsync(TimeSpan.FromSeconds(30));
        }

        Assert.AreEqual((int)ExitCode.TestSessionAborted, await run);
        Assert.AreEqual("working\nidle", string.Join("\n", states));
    }

    [TestMethod]
    [UnsupportedOSPlatform("browser")]
    public async Task SecondCtrlC_WaitsForInProgressFinalStatusBeforeExiting()
    {
        var observationLimit = TimeSpan.FromSeconds(30);
        var cleanupLimit = TimeSpan.FromSeconds(30);
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        RecordingLogger logger = new();
        // This test checks ordering, not the force-exit deadline covered by SecondCtrlC_ExitsWhenStatusReportingIsBlocked.
        using CTRLPlusCCancellationTokenSource source = new(console, logger, environment) { ForceExitStatusTimeout = Timeout.InfiniteTimeSpan };
        using ManualResetEventSlim releaseStatus = new();
        TaskCompletionSource<bool> statusStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> statusLockContentionObserved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<int> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<string> events = new();
        environment.OnExit = _ => events.Enqueue("exit");
        using ProgramStatusHost host = new(
            new DeferredHost(completion.Task),
            state =>
            {
                if (state == "idle")
                {
                    statusStarted.TrySetResult(true);
                    releaseStatus.Wait(TestContext.CancellationToken);
                }

                events.Enqueue(state);
            },
            source,
            () => source.WasCancellationRequestedByConsole,
            isHotReloadEnabled: false,
            serviceProvider: new ServiceProvider(),
            statusLockContentionObserver: () => statusLockContentionObserved.TrySetResult(true));

        Task<int> run = host.RunAsync();
        Task? forceExit = null;
        try
        {
            console.FireCancelKeyPress();
            completion.TrySetResult((int)ExitCode.TestSessionAborted);
            await statusStarted.Task.TimeoutAfterAsync(observationLimit);

            forceExit = StartForceExit(console);
            Task<Task> firstCompletion = Task.WhenAny(statusLockContentionObserved.Task, forceExit);
            await firstCompletion.TimeoutAfterAsync(observationLimit);
            Task observedFirst = await firstCompletion;
            Assert.AreSame(
                statusLockContentionObserved.Task,
                observedFirst,
                "Force exit must wait to acquire the final-status lock before exiting.");
            Assert.IsFalse(forceExit.IsCompleted, "Force exit must remain blocked until the final status write completes.");
            Assert.AreSequenceEqual(["working"], events);
        }
        finally
        {
            releaseStatus.Set();
            await Task.WhenAll(run, forceExit ?? Task.CompletedTask).TimeoutAfterAsync(cleanupLimit);
        }

        Assert.AreSequenceEqual(["working", "idle", "exit"], events);
        Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
        Assert.AreEqual(0, logger.WarningCount);
        Assert.IsNull(logger.LastWarning);
    }

    [TestMethod]
    public async Task ForceExit_AfterInitialStatusReport_ReportsIdleBeforeExiting()
    {
        var cleanupLimit = TimeSpan.FromSeconds(30);
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        using CTRLPlusCCancellationTokenSource source = new(console, logger: null, environment) { ForceExitStatusTimeout = Timeout.InfiniteTimeSpan };
        TaskCompletionSource<int> hostCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> hostStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<string> events = new();
        environment.OnExit = _ =>
        {
            events.Enqueue("exit");
            hostCompletion.TrySetResult((int)ExitCode.TestSessionAborted);
        };
        using ProgramStatusHost host = new(
            new DeferredHost(hostCompletion.Task, () => hostStarted.TrySetResult(true)),
            events.Enqueue,
            source,
            () => source.WasCancellationRequestedByConsole,
            isHotReloadEnabled: false,
            serviceProvider: new ServiceProvider());

        Task<int> run = Task.Run(host.RunAsync, CancellationToken.None);
        Task? secondCtrlC = null;
        try
        {
            await hostStarted.Task.TimeoutAfterAsync(cleanupLimit);
            console.FireCancelKeyPress();
            secondCtrlC = StartForceExit(console);
            await secondCtrlC.TimeoutAfterAsync(cleanupLimit);
            await run.TimeoutAfterAsync(cleanupLimit);
        }
        finally
        {
            hostCompletion.TrySetResult((int)ExitCode.TestSessionAborted);
            if (secondCtrlC is not null)
            {
                await secondCtrlC.TimeoutAfterAsync(cleanupLimit);
            }

            await run.TimeoutAfterAsync(cleanupLimit);
        }

        Assert.AreEqual((int)ExitCode.TestSessionAborted, await run);
        Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
        Assert.AreEqual(1, environment.ExitCallCount);
        Assert.AreSequenceEqual(["working", "idle", "exit"], events);
    }

    [TestMethod]
    [UnsupportedOSPlatform("browser")]
    public async Task SecondCtrlC_DuringBlockedInitialWorkingStatus_DoesNotAppendWorkingAfterFinalIdle()
    {
        var cleanupLimit = TimeSpan.FromSeconds(30);
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        using CTRLPlusCCancellationTokenSource source = new(console, logger: null, environment);
        using ManualResetEventSlim releaseWorkingStatus = new();
        TaskCompletionSource<bool> workingStatusStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> idleStatusReported = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<int> hostCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<int> exitCalled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> states = [];
        object statesLock = new();
        environment.OnExit = exitCode =>
        {
            hostCompletion.TrySetResult(exitCode);
            exitCalled.TrySetResult(exitCode);
        };
        using ProgramStatusHost host = new(
            new DeferredHost(hostCompletion.Task),
            state =>
            {
                if (state == "working")
                {
                    workingStatusStarted.TrySetResult(true);
                    releaseWorkingStatus.Wait(CancellationToken.None);
                }

                lock (statesLock)
                {
                    states.Add(state);
                }

                if (state == "idle")
                {
                    idleStatusReported.TrySetResult(true);
                }
            },
            source,
            () => source.WasCancellationRequestedByConsole,
            isHotReloadEnabled: false,
            serviceProvider: new ServiceProvider());

        Task<int> run = Task.Run(host.RunAsync, CancellationToken.None);
        Task? secondCtrlC = null;
        try
        {
            await workingStatusStarted.Task.TimeoutAfterAsync(cleanupLimit);
            console.FireCancelKeyPress();
            secondCtrlC = Task.Run(console.FireCancelKeyPress, CancellationToken.None);
            await exitCalled.Task.TimeoutAfterAsync(cleanupLimit);
        }
        finally
        {
            releaseWorkingStatus.Set();
            hostCompletion.TrySetResult((int)ExitCode.TestSessionAborted);
            if (secondCtrlC is not null)
            {
                await secondCtrlC.TimeoutAfterAsync(cleanupLimit);
            }

            await run.TimeoutAfterAsync(cleanupLimit);
        }

        await idleStatusReported.Task.TimeoutAfterAsync(cleanupLimit);

        Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
        Assert.AreEqual((int)ExitCode.TestSessionAborted, await run);
        lock (statesLock)
        {
            Assert.HasCount(2, states);
            Assert.AreEqual("working", states[0]);
            Assert.AreEqual("idle", states[1]);
        }
    }

    [TestMethod]
    public async Task SecondCtrlC_AfterHotReloadCycleIsReady_DoesNotAppendWorkingAfterFinalIdle()
    {
        var cleanupLimit = TimeSpan.FromSeconds(30);
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        using CTRLPlusCCancellationTokenSource source = new(console, logger: null, environment) { ForceExitStatusTimeout = Timeout.InfiniteTimeSpan };
        TaskCompletionSource<bool> cycleReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> resumeCycle = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<int> hostCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> states = [];
        ProgramStatusHost? statusHost = null;
        var cycle = Task.Run(
            async () =>
            {
                await cycleReady.Task.ConfigureAwait(false);
                await resumeCycle.Task.ConfigureAwait(false);
                statusHost!.ReportIntermediateStatus("working");
                statusHost.ReportIntermediateStatus("idle");
            },
            CancellationToken.None);
        using ProgramStatusHost host = new(
            new DeferredHost(hostCompletion.Task, () => cycleReady.TrySetResult(true)),
            states.Add,
            source,
            () => source.WasCancellationRequestedByConsole,
            isHotReloadEnabled: true,
            serviceProvider: new ServiceProvider());
        statusHost = host;

        Task<int> run = host.RunAsync();
        try
        {
            await cycleReady.Task.TimeoutAfterAsync(cleanupLimit);
            console.FireCancelKeyPress();
            await StartForceExit(console).TimeoutAfterAsync(cleanupLimit);

            Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
            Assert.AreEqual("idle\nidle", string.Join("\n", states));

            resumeCycle.TrySetResult(true);
            hostCompletion.TrySetResult((int)ExitCode.TestSessionAborted);
            await cycle.TimeoutAfterAsync(cleanupLimit);
            await run.TimeoutAfterAsync(cleanupLimit);
        }
        finally
        {
            resumeCycle.TrySetResult(true);
            hostCompletion.TrySetResult((int)ExitCode.TestSessionAborted);
            await cycle.TimeoutAfterAsync(cleanupLimit);
            await run.TimeoutAfterAsync(cleanupLimit);
        }

        Assert.AreEqual("idle\nidle", string.Join("\n", states));
    }

    [TestMethod]
    public void CtrlC_AfterExternalCancel_DoesNotForceExit_ButSecondCtrlCDoes()
    {
        var console = new CancelableConsole();
        var environment = new RecordingEnvironment();
        using var source = new CTRLPlusCCancellationTokenSource(console, logger: null, environment);

        // Simulate cancellation from another source (timeout, max-failed-tests, etc.).
        source.Cancel();

        // The user has not yet seen the "Press Ctrl+C again to force exit." hint, so the first
        // user Ctrl+C must not force-exit — it should be treated as the first cooperative press.
        console.FireCancelKeyPress();
        Assert.IsNull(environment.ExitCode, "First user Ctrl+C must not force-exit even when cancellation was already requested externally.");

        // The second user Ctrl+C should then force-exit.
        console.FireCancelKeyPress();
        Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
    }

    [TestMethod]
    public void RepeatedCtrlC_AfterForceExit_DoesNotCallExitAgain()
    {
        var console = new CancelableConsole();
        var environment = new RecordingEnvironment();
        using var source = new CTRLPlusCCancellationTokenSource(console, logger: null, environment);

        console.FireCancelKeyPress();
        console.FireCancelKeyPress();
        console.FireCancelKeyPress();
        console.FireCancelKeyPress();

        Assert.AreEqual(1, environment.ExitCallCount);
        Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
    }

    [TestMethod]
    public void FirstCtrlC_WhenCancelCallbackThrows_LogsWarningAndSuppressesException()
    {
        var console = new CancelableConsole();
        var environment = new RecordingEnvironment();
        var logger = new RecordingLogger();
        using var source = new CTRLPlusCCancellationTokenSource(console, logger, environment);

        // Registering a throwing callback on the token causes CancellationTokenSource.Cancel()
        // to throw AggregateException, exercising the catch/log path in OnConsoleCancelKeyPressed.
        source.CancellationToken.Register(() => throw new InvalidOperationException("boom"));

        console.FireCancelKeyPress();

        Assert.IsTrue(source.CancellationToken.IsCancellationRequested);
        Assert.IsNull(environment.ExitCode, "First Ctrl+C must not force-exit even when the cancel callback throws.");
        Assert.AreEqual(1, logger.WarningCount, "The AggregateException must be logged as a warning.");
        Assert.IsNotNull(logger.LastWarning);
        Assert.Contains("CTRLPlusCCancellationTokenSource cancel", logger.LastWarning!);
    }

    [TestMethod]
    public void ExternalCancel_WhenCallbackThrows_LogsWarningAndSuppressesException()
    {
        var logger = new RecordingLogger();
        using var source = new CTRLPlusCCancellationTokenSource(console: null, logger);
        source.CancellationToken.Register(() => throw new InvalidOperationException("boom"));

        source.Cancel();

        Assert.IsTrue(source.CancellationToken.IsCancellationRequested);
        Assert.AreEqual(1, logger.WarningCount);
        Assert.IsNotNull(logger.LastWarning);
        Assert.Contains("CTRLPlusCCancellationTokenSource cancel", logger.LastWarning!);
    }

    [TestMethod]
    public void ConcurrentFirstCtrlC_OnlyTransitionsStateOnce_AndAllPressesCombinedNeverExitMoreThanOnce()
    {
        var console = new CancelableConsole();
        var environment = new RecordingEnvironment();
        using var source = new CTRLPlusCCancellationTokenSource(console, logger: null, environment);

        // Registering a callback on the token lets us count how many times the underlying
        // CancellationTokenSource.Cancel() was actually invoked. The state machine guarantees
        // only the first thread that wins the StateIdle -> StateCancelling transition calls
        // Cancel(), so the callback must fire exactly once even under heavy contention.
        int cancelCallbackInvocations = 0;
        source.CancellationToken.Register(() => Interlocked.Increment(ref cancelCallbackInvocations));

        Parallel.For(0, 16, _ => console.FireCancelKeyPress());

        Assert.IsTrue(source.CancellationToken.IsCancellationRequested);
        Assert.AreEqual(1, cancelCallbackInvocations, "Only the thread that wins the state transition must call Cancel().");
        Assert.AreEqual(1, environment.ExitCallCount, "Across many concurrent presses Exit() must be called at most once.");
    }

    [TestMethod]
    public void Constructor_WithNullConsole_DoesNotCrash_AndCancelStillWorks()
    {
        var environment = new RecordingEnvironment();
        using var source = new CTRLPlusCCancellationTokenSource(console: null, logger: null, environment);

        source.Cancel();

        Assert.IsTrue(source.CancellationToken.IsCancellationRequested);
        Assert.IsFalse(source.WasCancellationRequestedByConsole);
        Assert.IsNull(environment.ExitCode, "Without a console there is no Ctrl+C handler and Exit must never be called.");
    }

    [TestMethod]
    public void Dispose_UnsubscribesCancelKeyPressHandler()
    {
        var console = new CancelableConsole();
        var environment = new RecordingEnvironment();
        var source = new CTRLPlusCCancellationTokenSource(console, logger: null, environment);

        source.Dispose();

        // After disposal the handler must be detached so a late Ctrl+C cannot touch the disposed
        // CancellationTokenSource (which would throw ObjectDisposedException).
        Assert.IsFalse(console.HasCancelKeyPressSubscribers);

        // Firing the event after dispose must be a no-op.
        console.FireCancelKeyPress();
        Assert.IsNull(environment.ExitCode);
    }

    // Keep the blocking Ctrl+C handler off the pool so the status callback can run.
    private static Task StartForceExit(CancelableConsole console)
        => Task.Factory.StartNew(console.FireCancelKeyPress, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private sealed class CancelableConsole : IConsole
    {
        public event ConsoleCancelEventHandler? CancelKeyPress;

        public int BufferHeight => int.MaxValue;

        public int BufferWidth => int.MaxValue;

        public int WindowHeight => int.MaxValue;

        public int WindowWidth => int.MaxValue;

        public bool IsOutputRedirected => false;

        public bool HasCancelKeyPressSubscribers => CancelKeyPress is not null;

        public void FireCancelKeyPress()
        {
            ConsoleCancelEventHandler? handler = CancelKeyPress;
            handler?.Invoke(this, CreateConsoleCancelEventArgs());
        }

        public void Clear() => throw new NotImplementedException();

        public ConsoleColor GetForegroundColor() => ConsoleColor.White;

        public void SetForegroundColor(ConsoleColor color)
        {
            // do nothing
        }

        public void Write(string? value)
        {
            // do nothing
        }

        public void Write(StringBuilder value)
        {
            // do nothing
        }

        public void WriteAtomically(StringBuilder value)
        {
            // do nothing
        }

        public void Write(char value)
        {
            // do nothing
        }

        public void WriteLine()
        {
            // do nothing
        }

        public void WriteLine(string? value)
        {
            // do nothing
        }

        // ConsoleCancelEventArgs has no public constructor; use reflection to instantiate it
        // for the purposes of the test.
        private static ConsoleCancelEventArgs CreateConsoleCancelEventArgs()
        {
            ConstructorInfo? constructor = typeof(ConsoleCancelEventArgs).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                types: [typeof(ConsoleSpecialKey)],
                modifiers: null);

            Assert.IsNotNull(constructor, "Failed to locate internal ConsoleCancelEventArgs constructor.");
            return (ConsoleCancelEventArgs)constructor.Invoke([ConsoleSpecialKey.ControlC]);
        }
    }

    private sealed class DeferredHost(Task<int> completion, Action? onRun = null) : IHost
    {
        public Task<int> RunAsync()
        {
            onRun?.Invoke();
            return completion;
        }
    }

    private sealed class RecordingEnvironment : IEnvironment
    {
        public int? ExitCode { get; private set; }

        public int ExitCallCount { get; private set; }

        public Action<int>? OnExit { get; set; }

        public string CommandLine => string.Empty;

        public string MachineName => string.Empty;

        public string NewLine => Environment.NewLine;

        public int ProcessId => 0;

        public string OsVersion => string.Empty;

#if NETCOREAPP
        public string? ProcessPath => null;
#endif

        public string[] GetCommandLineArgs() => [];

        public string? GetEnvironmentVariable(string name) => null;

        public IDictionary GetEnvironmentVariables() => new Dictionary<string, string>();

        public string GetFolderPath(Environment.SpecialFolder folder, Environment.SpecialFolderOption option) => string.Empty;

        public void FailFast(string? message, Exception? exception)
        {
            // do nothing
        }

        public void FailFast(string? message)
        {
            // do nothing
        }

        public void SetEnvironmentVariable(string variable, string? value)
        {
            // do nothing
        }

        public void Exit(int exitCode)
        {
            ExitCode = exitCode;
            ExitCallCount++;
            OnExit?.Invoke(exitCode);

            // The real implementation never returns; ours does, so subsequent presses still
            // observe ExitCallCount accurately for the test.
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        private int _warningCount;

        public int WarningCount => _warningCount;

        public string? LastWarning { get; private set; }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Interlocked.Increment(ref _warningCount);
                LastWarning = formatter(state, exception);
            }
        }

        public Task LogAsync<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Log(logLevel, state, exception, formatter);
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingWarningLogger : ILogger
    {
        private int _warningCount;

        public InvalidOperationException Exception { get; } = new("logger disposed");

        public int WarningCount => Volatile.Read(ref _warningCount);

        public string? LastWarning { get; private set; }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                LastWarning = formatter(state, exception);
                Interlocked.Increment(ref _warningCount);
                throw Exception;
            }
        }

        public Task LogAsync<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Log(logLevel, state, exception, formatter);
            return Task.CompletedTask;
        }
    }

    [UnsupportedOSPlatform("browser")]
    private sealed class BlockingWarningLogger(
        ManualResetEventSlim releaseWarning,
        TaskCompletionSource<bool> warningStarted,
        TaskCompletionSource<bool> warningStopped) : ILogger
    {
        private int _warningCount;

        public int WarningCount => Volatile.Read(ref _warningCount);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Interlocked.Increment(ref _warningCount);
                warningStarted.TrySetResult(true);
                try
                {
                    releaseWarning.Wait(CancellationToken.None);
                }
                finally
                {
                    warningStopped.TrySetResult(true);
                }
            }
        }

        public Task LogAsync<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Log(logLevel, state, exception, formatter);
            return Task.CompletedTask;
        }
    }

    [TestMethod]
    public async Task SecondCtrlC_ForceActionFailureDoesNotLogAndStillExitsExactlyOnce()
    {
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        RecordingLogger logger = new();
        using CTRLPlusCCancellationTokenSource source = new(console, logger, environment) { ForceExitStatusTimeout = Timeout.InfiniteTimeSpan };
        int invoked = 0;
        bool statusReported = false;
        using IDisposable statusRegistration = source.RegisterForceExitStatusAction(() => statusReported = true);
        using IDisposable registration = source.RegisterForceExitAction(() =>
        {
            invoked++;
            throw new InvalidOperationException("force action failed");
        });

        console.FireCancelKeyPress();
        await StartForceExit(console).TimeoutAfterAsync(TimeSpan.FromSeconds(30));
        console.FireCancelKeyPress();

        Assert.AreEqual(1, invoked);
        Assert.IsTrue(statusReported);
        Assert.AreEqual(3, environment.ExitCode);
        Assert.AreEqual(1, environment.ExitCallCount);
        Assert.AreEqual(0, logger.WarningCount);
        Assert.IsNull(logger.LastWarning);
    }

    [TestMethod]
    public void SecondCtrlC_StatusActionFailureDoesNotLogAndStillExits()
    {
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        RecordingLogger logger = new();
        using CTRLPlusCCancellationTokenSource source = new(console, logger, environment);
        using IDisposable registration = source.RegisterForceExitStatusAction(() => throw new IOException("status failed"));

        console.FireCancelKeyPress();
        console.FireCancelKeyPress();

        Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
        Assert.AreEqual(1, environment.ExitCallCount);
        Assert.AreEqual(0, logger.WarningCount);
        Assert.IsNull(logger.LastWarning);
    }

    [TestMethod]
    public void SecondCtrlC_StatusFailureWithThrowingLogger_StillExitsWithoutLogging()
    {
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        ThrowingWarningLogger logger = new();
        using CTRLPlusCCancellationTokenSource source = new(console, logger, environment);
        using IDisposable registration = source.RegisterForceExitStatusAction(() => throw new IOException("status failed"));

        console.FireCancelKeyPress();
        console.FireCancelKeyPress();

        Assert.AreEqual(0, logger.WarningCount);
        Assert.IsNull(logger.LastWarning);
        Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
        Assert.AreEqual(1, environment.ExitCallCount);
    }

    [TestMethod]
    [UnsupportedOSPlatform("browser")]
    public async Task SecondCtrlC_ThrowingLoggerDuringStatusTimeout_IsNotInvokedAndExitContinues()
    {
        var cleanupLimit = TimeSpan.FromSeconds(30);
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        ThrowingWarningLogger logger = new();
        using CTRLPlusCCancellationTokenSource source = new(console, logger, environment);
        using ManualResetEventSlim releaseStatus = new();
        TaskCompletionSource<bool> statusStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> statusStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable registration = source.RegisterForceExitStatusAction(() =>
        {
            statusStarted.TrySetResult(true);
            try
            {
                releaseStatus.Wait(CancellationToken.None);
            }
            finally
            {
                statusStopped.TrySetResult(true);
            }
        });

        console.FireCancelKeyPress();
        var forceExit = Task.Run(console.FireCancelKeyPress, CancellationToken.None);
        try
        {
            await statusStarted.Task.TimeoutAfterAsync(cleanupLimit);
            await forceExit.TimeoutAfterAsync(cleanupLimit);
        }
        finally
        {
            releaseStatus.Set();
            await forceExit.TimeoutAfterAsync(cleanupLimit);
            await statusStopped.Task.TimeoutAfterAsync(cleanupLimit);
        }

        Assert.AreEqual(0, logger.WarningCount);
        Assert.IsNull(logger.LastWarning);
        Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
        Assert.AreEqual(1, environment.ExitCallCount);
    }

    [TestMethod]
    [UnsupportedOSPlatform("browser")]
    public async Task SecondCtrlC_ForceActionFailureWithBlockingLogger_StillExits()
    {
        var observationLimit = TimeSpan.FromSeconds(15);
        var cleanupLimit = TimeSpan.FromSeconds(30);
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        using ManualResetEventSlim releaseWarning = new();
        TaskCompletionSource<bool> warningStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> warningStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> exitCalled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        BlockingWarningLogger logger = new(releaseWarning, warningStarted, warningStopped);
        using CTRLPlusCCancellationTokenSource source = new(console, logger, environment);
        environment.OnExit = _ => exitCalled.TrySetResult(true);
        using IDisposable registration = source.RegisterForceExitAction(() => throw new IOException("force action failed"));

        console.FireCancelKeyPress();
        var forceExit = Task.Run(console.FireCancelKeyPress, CancellationToken.None);
        try
        {
            Task<Task<bool>> firstSignalTask = Task.WhenAny(exitCalled.Task, warningStarted.Task);
            await firstSignalTask.TimeoutAfterAsync(observationLimit);
            Task<bool> firstSignal = await firstSignalTask;

            Assert.AreSame(exitCalled.Task, firstSignal, "Force-exit must reach Environment.Exit before attempting warning logging.");
            await forceExit.TimeoutAfterAsync(cleanupLimit);
            Assert.AreEqual(0, logger.WarningCount);
            Assert.AreEqual((int)ExitCode.TestSessionAborted, environment.ExitCode);
            Assert.AreEqual(1, environment.ExitCallCount);
        }
        finally
        {
            releaseWarning.Set();
            await forceExit.TimeoutAfterAsync(cleanupLimit);
            if (logger.WarningCount > 0)
            {
                await warningStopped.Task.TimeoutAfterAsync(cleanupLimit);
            }
        }
    }

    [TestMethod]
    public void CancelAfter_DisabledTimerDoesNotCancelAndDisposeIsIdempotent()
    {
        CancelableConsole console = new();
        RecordingEnvironment environment = new();
        CTRLPlusCCancellationTokenSource source = new(console, null, environment);
        source.CancelAfter(Timeout.InfiniteTimeSpan);
        Assert.IsFalse(source.CancellationToken.IsCancellationRequested);
        source.Cancel();
        Assert.IsTrue(source.CancellationToken.IsCancellationRequested);
        source.Dispose();
        source.Dispose();

        Assert.IsFalse(console.HasCancelKeyPressSubscribers);
        console.FireCancelKeyPress();
        Assert.AreEqual(0, environment.ExitCallCount);
    }
}
