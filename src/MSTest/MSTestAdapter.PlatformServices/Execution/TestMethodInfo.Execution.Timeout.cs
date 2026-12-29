// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Execution;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

#pragma warning disable CA1852 // Seal internal types - This class is inherited in tests.
internal partial class TestMethodInfo
{
    /// <summary>
    /// Execute test with a timeout.
    /// </summary>
    /// <param name="arguments">The arguments to be passed.</param>
    /// <returns>The result of execution.</returns>
    [SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Justification = "Requirement is to handle all kinds of user exceptions and message appropriately.")]
    private async Task<TestResult> ExecuteInternalWithTimeoutAsync(object?[]? arguments)
    {
        DebugEx.Assert(IsTimeoutSet, "Timeout should be set");

        if (TimeoutInfo.CooperativeCancellation)
        {
            async SynchronizationContextPreservingTask<TestResult> ExecuteWithTimeoutTokenAsync(CancellationTokenSource timeoutTokenSource)
                => await ExecuteInternalAsync(arguments, timeoutTokenSource).ConfigureAwait(false);

            return await CancellationTimeoutHelper.RunWithCooperativeCancellationAsync<TestResult>(
                ExecuteWithTimeoutTokenAsync,
                TestContext.Context.CancellationTokenSource,
                TimeoutInfo.Timeout,
                isTimeout => new()
                {
                    Outcome = UnitTestOutcome.Timeout,
                    TestFailureException = new TestFailedException(
                        UnitTestOutcome.Timeout,
                        isTimeout
                            ? string.Format(CultureInfo.CurrentCulture, Resource.Execution_Test_Timeout, TestMethodName, TimeoutInfo.Timeout)
                            : string.Format(CultureInfo.CurrentCulture, Resource.Execution_Test_Cancelled, TestMethodName)),
                },
                MSTestSettings.CurrentSettings.TestTimeoutGracePeriod,
                CreateUnresponsiveResult).ConfigureAwait(false);
        }

        TestResult? result = null;
        Exception? failure = null;
        var invocationState = new TestInvocationState();
        var executionCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenSource cancellationTokenSource = TestContext.Context.CancellationTokenSource;
        CancellationToken? runCancellationToken = PlatformServiceProvider.Instance.TestRunCancellationToken?.CancellationToken;
        CancellationTokenSource timeoutTokenSource = new();
        int timeoutSourceOwners = 2;
        int executionState = 0;
        using CancellationTokenSource monitorCancellationTokenSource = new();
        using CancellationTokenRegistration testCancellationRegistration = cancellationTokenSource.Token.Register(() =>
        {
            // Fixture cancellation must not end the whole-test wait while cleanup is still running.
            if (!invocationState.IsCleanupStarted)
            {
                monitorCancellationTokenSource.Cancel();
            }
        });
        using CancellationTokenRegistration? runCancellationRegistration =
            runCancellationToken?.Register(monitorCancellationTokenSource.Cancel);
        using CancellationTokenRegistration timeoutRegistration =
            timeoutTokenSource.Token.Register(() => TestContext.Context.CancellationTokenSource.Cancel());
        TaskScheduler? synchronizationContextScheduler = SynchronizationContext.Current is null
            ? null
            : TaskScheduler.FromCurrentSynchronizationContext();
        bool executionCompleted;
        var executionTimer = Stopwatch.StartNew();

        try
        {
            if (synchronizationContextScheduler is null)
            {
                executionCompleted = PlatformServiceProvider.Instance.ThreadOperations.Execute(
                    ExecuteAsyncAction, TimeoutInfo.Timeout, monitorCancellationTokenSource.Token);
            }
            else
            {
                // Queue the invocation on its original dispatcher without blocking the message pump.
                // A new STA thread cannot access controls owned by this UI thread.
                Task executionTask = Task.Factory.StartNew(
                    ExecuteOnSynchronizationContextAsync,
                    monitorCancellationTokenSource.Token,
                    TaskCreationOptions.DenyChildAttach | TaskCreationOptions.HideScheduler,
                    synchronizationContextScheduler).Unwrap();
                using var timeoutCancellation = CancellationTokenSource.CreateLinkedTokenSource(monitorCancellationTokenSource.Token);
                var timeoutTask = Task.Delay(TimeoutInfo.Timeout, timeoutCancellation.Token);
                Task completedTask = await Task.WhenAny(executionTask, timeoutTask).ConfigureAwait(false);
                executionCompleted = completedTask == executionTask && !executionTask.IsCanceled;
#pragma warning disable VSTHRD103 // CancelAsync is not available on all supported target frameworks.
                // Stryker disable once Statement: only releases the losing Task.Delay timer early; the outcome is already decided.
                timeoutCancellation.Cancel();
#pragma warning restore VSTHRD103 // CancelAsync is not available on all supported target frameworks.
            }

            if (executionCompleted)
            {
                if (failure is not null)
                {
                    throw failure;
                }

                DebugEx.Assert(result is not null, "result is not null");
                if (result.Outcome == UnitTestOutcome.Passed
                    && (cancellationTokenSource.IsCancellationRequested || TestContext.Context.CancellationTokenSource.IsCancellationRequested))
                {
                    result.Outcome = UnitTestOutcome.Timeout;
                    result.TestFailureException = new TestFailedException(
                        UnitTestOutcome.Timeout,
                        string.Format(CultureInfo.CurrentCulture, Resource.Execution_Test_Cancelled, TestMethodName));
                }

                return result;
            }

            int remainingTimeout = (int)Math.Max(0, TimeoutInfo.Timeout - executionTimer.ElapsedMilliseconds);
            bool isTimeout = !monitorCancellationTokenSource.IsCancellationRequested || remainingTimeout == 0;
            string errorMessage = isTimeout
                ? string.Format(CultureInfo.CurrentCulture, Resource.Execution_Test_Timeout, TestMethodName, TimeoutInfo.Timeout)
                : string.Format(CultureInfo.CurrentCulture, Resource.Execution_Test_Cancelled, TestMethodName);
#pragma warning disable VSTHRD103 // Call async methods when in an async method - likely fine in this context. CancelAsync is .NET Core only. We prefer having the same behavior between .NET Core and .NET Framework.
            if (isTimeout)
            {
                timeoutTokenSource.Cancel();
            }
            else
            {
                if (runCancellationToken?.IsCancellationRequested == true)
                {
                    TestContext.Context.CancellationTokenSource.Cancel();
                }

                // A body cancellation may already have been consumed by fresh cleanup; only the original deadline may cancel it again.
                timeoutTokenSource.CancelAfter(remainingTimeout);
            }
#pragma warning restore VSTHRD103 // Call async methods when in an async method

            TestResult timeoutResult = new() { Outcome = UnitTestOutcome.Timeout, TestFailureException = new TestFailedException(UnitTestOutcome.Timeout, errorMessage) };
            CancellationTokenSource? cleanupTimeoutSource = isTimeout ? null : timeoutTokenSource;
            bool cleanupCompleted = false;

            // Execution context propagation here may still not be accurate.
            // if test init was successfully executed by ExecuteAsyncAction, but then the test itself timed out or cancelled,
            // then at this point we will run the cleanup on an execution context that doesn't have any state set by the test initialize.
            if (synchronizationContextScheduler is null)
            {
                // Stryker disable once Boolean: no synchronization context is current on this branch and the continuation only updates locals, so where it resumes is unobservable.
                cleanupCompleted = await RunTestCleanupMethodAsync(timeoutResult, cleanupTimeoutSource, invocationState).ConfigureAwait(false);
            }
            else if (!invocationState.IsCleanupStarted
                && invocationState.TryGetCleanupSnapshot(out TestInvocationCleanupSnapshot snapshot))
            {
                if (!HasCleanupsToInvoke(snapshot.ClassInstanceLease))
                {
                    // Cancellation bookkeeping does not need a dispatcher blocked by synchronous user code.
                    // Stryker disable once Boolean: without cleanups to invoke the cleanup completes synchronously, so the await never captures a context.
                    cleanupCompleted = await RunTestCleanupMethodAsync(timeoutResult, cleanupTimeoutSource, invocationState).ConfigureAwait(false);
                }
                else
                {
                    const int CleanupDispatchTimeoutMilliseconds = 1_000;
                    int cleanupDispatchClaimed = 0;
                    Task cleanupTask = Task.Factory.StartNew(
                        async () =>
                        {
                            // Either the dispatcher starts cleanup, or the monitor leaves it to the original invocation.
                            if (Interlocked.CompareExchange(ref cleanupDispatchClaimed, 1, 0) == 0)
                            {
                                // Stryker disable once Boolean: this runs on the test's context and the cleanup resumes its own awaits there, so the continuation is inline either way.
                                cleanupCompleted = await RunTestCleanupMethodAsync(timeoutResult, cleanupTimeoutSource, invocationState).ConfigureAwait(false);
                            }
                        },
                        CancellationToken.None,
                        TaskCreationOptions.DenyChildAttach | TaskCreationOptions.HideScheduler,
                        synchronizationContextScheduler).Unwrap();
                    using var dispatchTimeoutCancellation = new CancellationTokenSource();
                    await Task.WhenAny(
                        cleanupTask,
                        Task.Delay(CleanupDispatchTimeoutMilliseconds, dispatchTimeoutCancellation.Token)).ConfigureAwait(false);
#pragma warning disable VSTHRD103 // CancelAsync is not available on all supported target frameworks.
                    // Stryker disable once Statement: only releases the losing Task.Delay timer early; the outcome is already decided.
                    dispatchTimeoutCancellation.Cancel();
#pragma warning restore VSTHRD103 // CancelAsync is not available on all supported target frameworks.
                    if (Interlocked.CompareExchange(ref cleanupDispatchClaimed, 1, 0) != 0)
                    {
                        // Stryker disable once Boolean: the monitor resumed from Task.WhenAny without a context, or the cleanup already completed.
                        await cleanupTask.ConfigureAwait(false);
                    }
                    else if (PlatformServiceProvider.Instance.AdapterTraceLogger.IsVerboseEnabled)
                    {
                        PlatformServiceProvider.Instance.AdapterTraceLogger.Verbose(
                            "MSTest.TestMethodInfo: Cleanup for timed out test '{0}' is deferred because its synchronization context did not become available within {1}ms.",
                            TestMethodName,
                            CleanupDispatchTimeoutMilliseconds);
                    }
                }
            }

            if (!cleanupCompleted && invocationState.IsCleanupStarted && !timeoutTokenSource.IsCancellationRequested)
            {
                using var cleanupWaitCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                    timeoutTokenSource.Token,
                    runCancellationToken ?? CancellationToken.None);
                await Task.WhenAny(
                    executionCompletion.Task,
                    Task.Delay(Timeout.Infinite, cleanupWaitCancellation.Token)).ConfigureAwait(false);
#pragma warning disable VSTHRD103 // CancelAsync is not available on all supported target frameworks.
                // Stryker disable once Statement: only releases the losing Task.Delay timer early; the outcome is already decided.
                cleanupWaitCancellation.Cancel();
#pragma warning restore VSTHRD103 // CancelAsync is not available on all supported target frameworks.
            }

            return timeoutResult;
        }
        finally
        {
            // Stryker disable once Block,Statement: skipping a release only leaves the internal timeout source undisposed.
            if (Interlocked.CompareExchange(ref executionState, 2, 0) == 0)
            {
                // Stryker disable once Statement: skipping a release only leaves the internal timeout source undisposed.
                ReleaseTimeoutSource();
            }

            // Stryker disable once Statement: skipping a release only leaves the internal timeout source undisposed.
            ReleaseTimeoutSource();
        }

        // Local functions
        async Task ExecuteOnSynchronizationContextAsync()
        {
            if (Interlocked.CompareExchange(ref executionState, 1, 0) != 0)
            {
                return;
            }

            try
            {
                result = await ExecuteInternalAsync(arguments, timeoutTokenSource, invocationState).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                // Stryker disable once Statement: skipping a release only leaves the internal timeout source undisposed.
                ReleaseTimeoutSource();

                // Stryker disable once Boolean: the completion value is never read; only the completion itself is awaited.
                executionCompletion.TrySetResult(true);
            }
        }

        void ExecuteAsyncAction()
        {
            if (Interlocked.CompareExchange(ref executionState, 1, 0) != 0)
            {
                return;
            }

            try
            {
                result = ExecuteInternalAsync(arguments, timeoutTokenSource, invocationState).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                // Stryker disable once Statement: the monitor already released its share, so skipping the worker's release only leaves the internal timeout source undisposed after its last reader finished.
                ReleaseTimeoutSource();

                // Stryker disable once Boolean: the completion value is never read; only the completion itself is awaited.
                executionCompletion.TrySetResult(true);
            }
        }

        void ReleaseTimeoutSource()
        {
            // A timed-out worker may still be unwinding after the monitor returns.
            // Stryker disable once Block,Statement: the last owner has finished with the internal timeout source; skipping the disposal only leaks it.
            if (Interlocked.Decrement(ref timeoutSourceOwners) == 0)
            {
                timeoutTokenSource.Dispose();
            }
        }
    }

    private TestResult CreateUnresponsiveResult()
        => new()
        {
            Outcome = UnitTestOutcome.Timeout,
            IsUnresponsive = true,
            TestFailureException = new TestFailedException(
                UnitTestOutcome.Timeout,
                string.Format(
                    CultureInfo.CurrentCulture,
                    Resource.Execution_Test_Unresponsive,
                    TestMethodName,
                    TimeoutInfo.Timeout,
                    MSTestSettings.CurrentSettings.TestTimeoutGracePeriod,
                    TestContext.Context.TestAttemptId)),
        };

    private sealed class TestInvocationState
    {
        private const int TestContextSetupIncomplete = 0;
        private const int TestContextSetupFailed = 1;
        private const int TestContextSetupSucceeded = 2;

        private object? _classInstance;
        private ITestClassInstanceLease? _classInstanceLease;
        private int _testContextSetupState;
        private int _cleanupStarted;

        public bool IsCleanupStarted => Volatile.Read(ref _cleanupStarted) != 0;

        public SynchronizationContext? TestSynchronizationContext { get; private set; }

        public void CaptureTestSynchronizationContext()
            => TestSynchronizationContext = SynchronizationContext.Current;

        public bool IsRunningOnTestSynchronizationContext()
            => IsRunningOnSynchronizationContext(TestSynchronizationContext);

        public void PublishActivation(object classInstance, ITestClassInstanceLease? classInstanceLease)
        {
            _classInstance = classInstance;
            _classInstanceLease = classInstanceLease;
        }

        public void CompleteTestContextSetup(bool successful)
            => Volatile.Write(
                ref _testContextSetupState,
                successful ? TestContextSetupSucceeded : TestContextSetupFailed);

        public bool TryGetCleanupSnapshot(out TestInvocationCleanupSnapshot snapshot)
        {
            int testContextSetupState = Volatile.Read(ref _testContextSetupState);
            if (testContextSetupState == TestContextSetupIncomplete)
            {
                snapshot = default;
                return false;
            }

            snapshot = new(
                _classInstance,
                _classInstanceLease,
                testContextSetupState == TestContextSetupSucceeded);
            return true;
        }

        public bool TryBeginCleanup()
            => Interlocked.Exchange(ref _cleanupStarted, 1) == 0;
    }
}
