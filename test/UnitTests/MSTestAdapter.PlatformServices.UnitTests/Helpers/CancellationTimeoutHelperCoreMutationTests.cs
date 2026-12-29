// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Extensions;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.Helpers;

public sealed class CancellationTimeoutHelperCoreMutationTests : TestContainer
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly MethodInfo CoreMethod = typeof(CancellationTimeoutHelper).GetMethod(
        "RunWithCooperativeCancellationAsyncCoreAsync",
        BindingFlags.NonPublic | BindingFlags.Static)!;

    public async Task RunCore_WhenTheTimeoutSourceIsAlreadyCancelled_ReportsTimeoutWithoutInvokingTheAction()
    {
        using var outerCancellationTokenSource = new CancellationTokenSource();
        using var timeoutTokenSource = new CancellationTokenSource();
        timeoutTokenSource.Cancel();
        bool actionInvoked = false;
        bool? reportedTimeout = null;
        int failureFactoryInvocations = 0;

        string result = await RunCore(
            action: _ =>
            {
                actionInvoked = true;
                return new SynchronizationContextPreservingTask<string>(Task.FromResult("unexpected"));
            },
            outerCancellationTokenSource: outerCancellationTokenSource,
            timeout: 1,
            failureFactory: isTimeout =>
            {
                failureFactoryInvocations++;
                reportedTimeout = isTimeout;
                return "timeout";
            },
            gracePeriod: 0,
            unresponsiveFactory: null,
            timeoutTokenSource: timeoutTokenSource,
            delayAsync: static (delay, cancellationToken) => Task.Delay(delay, cancellationToken));

        result.Should().Be("timeout");
        actionInvoked.Should().BeFalse();
        reportedTimeout.Should().BeTrue();
        failureFactoryInvocations.Should().Be(1);
        outerCancellationTokenSource.IsCancellationRequested.Should().BeTrue();
        Action readToken = () => _ = timeoutTokenSource.Token;
        readToken.Should().Throw<ObjectDisposedException>("the already-cancelled source is disposed before returning");
    }

    public async Task RunCore_WhenTheActionCompletesBeforeItsTimeout_DisposesItsTimeoutSource()
    {
        using var outerCancellationTokenSource = new CancellationTokenSource();
        using var timeoutTokenSource = new CancellationTokenSource();

        string result = await RunCore(
            action: _ => new SynchronizationContextPreservingTask<string>(Task.FromResult("passed")),
            outerCancellationTokenSource: outerCancellationTokenSource,
            timeout: 1,
            failureFactory: _ => "timeout",
            gracePeriod: 0,
            unresponsiveFactory: null,
            timeoutTokenSource: timeoutTokenSource,
            delayAsync: static (delay, cancellationToken) => Task.Delay(delay, cancellationToken));

        result.Should().Be("passed");
        Action readToken = () => _ = timeoutTokenSource.Token;
        readToken.Should().Throw<ObjectDisposedException>("the completed run disposes its timeout source");
    }

    public async Task RunCore_WhenTheActionCompletesBeforeTheDeadline_CancelsTheDeadlineWait()
    {
        using var outerCancellationTokenSource = new CancellationTokenSource();
        using var timeoutTokenSource = new CancellationTokenSource();
        var deadlineWait = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration deadlineRegistration = default;
        bool deadlineWaitRequested = false;

        Task DelayAsync(int delay, CancellationToken cancellationToken)
        {
            deadlineWaitRequested = true;
            deadlineRegistration = cancellationToken.Register(() => deadlineWait.TrySetResult(true));
            return deadlineWait.Task;
        }

        try
        {
            string result = await RunCore(
                action: _ => new SynchronizationContextPreservingTask<string>(Task.FromResult("passed")),
                outerCancellationTokenSource: outerCancellationTokenSource,
                timeout: 1,
                failureFactory: _ => "timeout",
                gracePeriod: 1,
                unresponsiveFactory: () => "unresponsive",
                timeoutTokenSource: timeoutTokenSource,
                delayAsync: DelayAsync);

            result.Should().Be("passed");
            deadlineWaitRequested.Should().BeTrue("the grace-enabled path starts a deadline wait");
            deadlineWait.Task.IsCompleted.Should().BeTrue("an action that finishes first cancels its deadline wait");
        }
        finally
        {
            deadlineWait.TrySetResult(true);
            deadlineRegistration.Dispose();
        }
    }

    public async Task RunCore_WhenTheActionCompletesDuringGrace_CancelsTheGraceWait()
    {
        using var outerCancellationTokenSource = new CancellationTokenSource();
        using var timeoutTokenSource = new CancellationTokenSource();
        var actionGate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deadlineWait = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var graceWait = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var graceWaitStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration deadlineRegistration = default;
        CancellationTokenRegistration graceRegistration = default;
        Task<string>? execution = null;

        Task DelayAsync(int delay, CancellationToken cancellationToken)
        {
            if (delay == System.Threading.Timeout.Infinite)
            {
                deadlineRegistration = cancellationToken.Register(() => deadlineWait.TrySetResult(true));
                return deadlineWait.Task;
            }

            graceWaitStarted.TrySetResult(true);
            graceRegistration = cancellationToken.Register(() => graceWait.TrySetResult(true));
            return graceWait.Task;
        }

        try
        {
            execution = RunCore(
                action: _ => new SynchronizationContextPreservingTask<string>(actionGate.Task),
                outerCancellationTokenSource: outerCancellationTokenSource,
                timeout: 1,
                failureFactory: _ => "timeout",
                gracePeriod: 1,
                unresponsiveFactory: () => "unresponsive",
                timeoutTokenSource: timeoutTokenSource,
                delayAsync: DelayAsync);

            timeoutTokenSource.Cancel();
            await WaitFor(graceWaitStarted.Task);
            actionGate.SetResult("late result");

            (await execution).Should().Be("timeout");
            graceWait.Task.IsCompleted.Should().BeTrue("a completed action cancels its grace-period wait");
            await WaitForTimeoutSourceDisposalAsync(timeoutTokenSource);
        }
        finally
        {
            deadlineWait.TrySetResult(true);
            graceWait.TrySetResult(true);
            actionGate.TrySetResult("late result");
            deadlineRegistration.Dispose();
            graceRegistration.Dispose();
            if (execution is not null)
            {
                await WaitFor(execution);
            }
        }
    }

    public async Task RunCore_WhenAnUnresponsiveActionFinishesAfterTheTimeout_DisposesItsTimeoutSource()
    {
        using var outerCancellationTokenSource = new CancellationTokenSource();
        using var timeoutTokenSource = new CancellationTokenSource();
        var actionGate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var graceDelayStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var graceDelayGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string>? execution = null;

        Task DelayAsync(int delay, CancellationToken cancellationToken)
        {
            if (delay == System.Threading.Timeout.Infinite)
            {
                return Task.Delay(delay, cancellationToken);
            }

            graceDelayStarted.TrySetResult(true);
            return graceDelayGate.Task;
        }

        try
        {
            execution = RunCore(
                action: _ => new SynchronizationContextPreservingTask<string>(actionGate.Task),
                outerCancellationTokenSource: outerCancellationTokenSource,
                timeout: 1,
                failureFactory: _ => "timeout",
                gracePeriod: 1,
                unresponsiveFactory: () => "unresponsive",
                timeoutTokenSource: timeoutTokenSource,
                delayAsync: DelayAsync);

            timeoutTokenSource.Cancel();
            await WaitFor(graceDelayStarted.Task);
            graceDelayGate.SetResult(true);

            (await execution).Should().Be("unresponsive");
            timeoutTokenSource.Token.CanBeCanceled.Should().BeTrue("the source remains live until its unresponsive action finishes");

            actionGate.SetResult("late result");
            await WaitForTimeoutSourceDisposalAsync(timeoutTokenSource);
        }
        finally
        {
            graceDelayGate.TrySetResult(true);
            actionGate.TrySetResult("late result");
            if (execution is not null)
            {
                await WaitFor(execution);
            }
        }
    }

    public async Task RunCore_WhenADeadlineCallbackIsStillRunning_KeepsTheTimeoutSourceAliveUntilItReturns()
    {
        using var outerCancellationTokenSource = new CancellationTokenSource();
        using var timeoutTokenSource = new CancellationTokenSource();
        var actionGate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callbackStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseCallback = new ManualResetEventSlim();
        bool? sourceUsableAfterCallbackRelease = null;
        using CancellationTokenRegistration userCallback = outerCancellationTokenSource.Token.Register(() =>
        {
            callbackStarted.TrySetResult(true);
            releaseCallback.Wait();
            sourceUsableAfterCallbackRelease = TryReadToken(timeoutTokenSource);
        });
        Task<string>? execution = null;
        Task? cancellation = null;

        try
        {
            execution = RunCore(
                action: _ => new SynchronizationContextPreservingTask<string>(actionGate.Task),
                outerCancellationTokenSource: outerCancellationTokenSource,
                timeout: 1,
                failureFactory: isTimeout => isTimeout ? "timeout" : "cancelled",
                gracePeriod: 1,
                unresponsiveFactory: () => "unresponsive",
                timeoutTokenSource: timeoutTokenSource,
                delayAsync: static (delay, cancellationToken) => delay == System.Threading.Timeout.Infinite
                    ? Task.Delay(delay, cancellationToken)
                    : new TaskCompletionSource<bool>().Task);

            // The deadline fires on another thread and blocks inside the user's cancellation callback.
            cancellation = Task.Run(() => timeoutTokenSource.Cancel());
            await WaitFor(callbackStarted.Task);
            actionGate.SetResult("late result");

            (await execution).Should().Be("timeout");
            bool disposedWhileCallbackRuns = await Task.Run(() => SpinWait.SpinUntil(() => !TryReadToken(timeoutTokenSource), TimeSpan.FromMilliseconds(500)));
            disposedWhileCallbackRuns.Should().BeFalse("disposing the registration waits for the running cancellation callback");

            releaseCallback.Set();
            await WaitFor(cancellation);
            sourceUsableAfterCallbackRelease.Should().BeTrue("the timeout source outlives the cancellation callback");
            await WaitForTimeoutSourceDisposalAsync(timeoutTokenSource);
        }
        finally
        {
            releaseCallback.Set();
            actionGate.TrySetResult("late result");
            if (cancellation is not null)
            {
                await WaitFor(cancellation);
            }

            if (execution is not null)
            {
                await WaitFor(execution);
            }
        }

        static bool TryReadToken(CancellationTokenSource source)
        {
            try
            {
                _ = source.Token;
                return true;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }
    }

    private static Task<TResult> RunCore<TResult>(
        Func<CancellationTokenSource, SynchronizationContextPreservingTask<TResult>> action,
        CancellationTokenSource outerCancellationTokenSource,
        int timeout,
        Func<bool, TResult> failureFactory,
        int gracePeriod,
        Func<TResult>? unresponsiveFactory,
        CancellationTokenSource timeoutTokenSource,
        Func<int, CancellationToken, Task> delayAsync)
    {
        var core = (SynchronizationContextPreservingTask<TResult>)CoreMethod.MakeGenericMethod(typeof(TResult)).Invoke(
            null,
            [action, outerCancellationTokenSource, timeout, failureFactory, gracePeriod, unresponsiveFactory, timeoutTokenSource, delayAsync])!;
        return AsTask(core);
    }

    private static async Task<TResult> AsTask<TResult>(SynchronizationContextPreservingTask<TResult> task)
        => await task.ConfigureAwait(false);

    private static async Task WaitForTimeoutSourceDisposalAsync(CancellationTokenSource timeoutTokenSource)
    {
        bool disposed = await Task.Run(
            () => SpinWait.SpinUntil(
                () =>
                {
                    try
                    {
                        _ = timeoutTokenSource.Token;
                        return false;
                    }
                    catch (ObjectDisposedException)
                    {
                        return true;
                    }
                },
                TimeSpan.FromSeconds(5)));

        disposed.Should().BeTrue("the timeout source should be disposed after its action completes");
    }

    private static async Task WaitFor(Task task)
    {
        Task completed = await Task.WhenAny(task, Task.Delay(Timeout));
        completed.Should().BeSameAs(task, "the timeout helper operation did not complete");
        await task;
    }
}
