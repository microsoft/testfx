// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Execution;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Helpers;

public class CancellationTimeoutHelperTests : TestContainer
{
    public async Task RunWithCooperativeCancellationAsyncWhenTimeoutFiresBeforeActionReturnsInvokesFailureFactoryWithTimeout()
    {
        using CancellationTokenSource outerCancellationTokenSource = new();
        bool? isTimeoutResult = null;
        int failureFactoryInvocationCount = 0;

        string result = await CancellationTimeoutHelper.RunWithCooperativeCancellationAsync(
            async _ =>
            {
                await Task.Delay(Timeout.Infinite, outerCancellationTokenSource.Token);
                return "unexpected";
            },
            outerCancellationTokenSource,
            timeout: 1,
            isTimeout =>
            {
                failureFactoryInvocationCount++;
                isTimeoutResult = isTimeout;
                return "failure";
            });

        result.Should().Be("failure");
        failureFactoryInvocationCount.Should().Be(1);
        isTimeoutResult.Should().BeTrue();
    }

    public async Task RunWithCooperativeCancellationAsyncWhenOuterTokenCancelsBeforeTimeoutInvokesFailureFactoryWithCancellation()
    {
        using CancellationTokenSource outerCancellationTokenSource = new();
        bool? isTimeoutResult = null;
        int failureFactoryInvocationCount = 0;

        string result = await CancellationTimeoutHelper.RunWithCooperativeCancellationAsync(
            async _ =>
            {
                outerCancellationTokenSource.CancelAfter(1);
                await Task.Delay(Timeout.Infinite, outerCancellationTokenSource.Token);
                return "unexpected";
            },
            outerCancellationTokenSource,
            timeout: 30_000,
            isTimeout =>
            {
                failureFactoryInvocationCount++;
                isTimeoutResult = isTimeout;
                return "failure";
            });

        result.Should().Be("failure");
        failureFactoryInvocationCount.Should().Be(1);
        isTimeoutResult.Should().BeFalse();
    }

    public async Task RunWithCooperativeCancellationAsyncWhenTimeoutIsZeroReturnsFailureWithoutCallingAction()
    {
        using CancellationTokenSource outerCancellationTokenSource = new();
        bool actionCalled = false;
        bool? isTimeoutResult = null;

        string result = await CancellationTimeoutHelper.RunWithCooperativeCancellationAsync(
            _ =>
            {
                actionCalled = true;
                return UnexpectedActionAsync();
            },
            outerCancellationTokenSource,
            timeout: 0,
            isTimeout =>
            {
                isTimeoutResult = isTimeout;
                return "failure";
            });

        result.Should().Be("failure");
        actionCalled.Should().BeFalse();
        isTimeoutResult.Should().BeTrue();
    }

    public async Task RunWithCooperativeCancellationAsyncWhenActionReturnsBeforeTimeoutReturnsActionResult()
    {
        using CancellationTokenSource outerCancellationTokenSource = new();
        bool failureFactoryCalled = false;

        string result = await CancellationTimeoutHelper.RunWithCooperativeCancellationAsync(
            timeoutTokenSource => SuccessfulActionAsync(timeoutTokenSource),
            outerCancellationTokenSource,
            timeout: 30_000,
            isTimeout =>
            {
                failureFactoryCalled = true;
                return isTimeout ? "timeout" : "cancelled";
            });

        result.Should().Be("success");
        outerCancellationTokenSource.IsCancellationRequested.Should().BeFalse();
        failureFactoryCalled.Should().BeFalse();
    }

    public async Task RunWithCooperativeCancellationAsyncWhenActionThrowsUnrelatedOperationCanceledExceptionPropagatesException()
    {
        using CancellationTokenSource outerCancellationTokenSource = new();
        using CancellationTokenSource unrelatedCancellationTokenSource = new();
        Func<Task> action = async () => await CancellationTimeoutHelper.RunWithCooperativeCancellationAsync(
            _ => ThrowUnrelatedOperationCanceledExceptionAsync(unrelatedCancellationTokenSource.Token),
            outerCancellationTokenSource,
            timeout: 30_000,
            _ => "failure");

        OperationCanceledException exception = (await action.Should().ThrowAsync<OperationCanceledException>()).Which;
        exception.CancellationToken.Should().Be(unrelatedCancellationTokenSource.Token);
    }

    private static async SynchronizationContextPreservingTask<string> SuccessfulActionAsync(CancellationTokenSource timeoutTokenSource)
    {
        await Task.Yield();
        timeoutTokenSource.IsCancellationRequested.Should().BeFalse();
        return "success";
    }

    private static async SynchronizationContextPreservingTask<string> UnexpectedActionAsync()
    {
        await Task.Yield();
        return "unexpected";
    }

    private static async SynchronizationContextPreservingTask<string> ThrowUnrelatedOperationCanceledExceptionAsync(CancellationToken cancellationToken)
    {
        await Task.Yield();
        throw new OperationCanceledException(cancellationToken);
    }

    public async Task RunWithCooperativeCancellationAsyncWhenActionIgnoresCancellationPastGracePeriodReturnsUnresponsiveResult()
    {
        const int WorkerCleanupTimeoutMilliseconds = 30_000;
        using CancellationTokenSource outerCancellationTokenSource = new();
        using CancellationTokenSource releaseAction = new();
        var actionCompleted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int failureFactoryInvocationCount = 0;

        string result = await CancellationTimeoutHelper.RunWithCooperativeCancellationAsync(
            async timeoutTokenSource =>
            {
                timeoutTokenSource.CancelAfter(Timeout.Infinite);
                timeoutTokenSource.Cancel();
                // Ignores the cooperative cancellation token on purpose.
                try
                {
                    await Task.Delay(Timeout.Infinite, releaseAction.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (releaseAction.IsCancellationRequested)
                {
                }
                finally
                {
                    actionCompleted.TrySetResult(true);
                }

                return "unexpected";
            },
            outerCancellationTokenSource,
            timeout: 30_000,
            _ =>
            {
                failureFactoryInvocationCount++;
                return "failure";
            },
            gracePeriod: 50,
            unresponsiveFactory: () => "unresponsive");

        releaseAction.Cancel();
        Task completed = actionCompleted.Task;
        if (await Task.WhenAny(completed, Task.Delay(WorkerCleanupTimeoutMilliseconds)) != completed)
        {
            throw new TimeoutException("The released action did not finish.");
        }

        result.Should().Be("unresponsive");
        failureFactoryInvocationCount.Should().Be(0);
        outerCancellationTokenSource.IsCancellationRequested.Should().BeTrue();
    }

    public async Task RunWithCooperativeCancellationAsyncWhenActionReturnsNormallyAfterDeadlineReturnsTimeoutFailure()
    {
        using CancellationTokenSource outerCancellationTokenSource = new();
        bool? isTimeoutResult = null;

        string result = await CancellationTimeoutHelper.RunWithCooperativeCancellationAsync(
            timeoutTokenSource =>
            {
                timeoutTokenSource.CancelAfter(Timeout.Infinite);
                timeoutTokenSource.Cancel();
                return new SynchronizationContextPreservingTask<string>(Task.FromResult("passed"));
            },
            outerCancellationTokenSource,
            timeout: 30_000,
            isTimeout =>
            {
                isTimeoutResult = isTimeout;
                return "failure";
            },
            gracePeriod: 30_000,
            unresponsiveFactory: () => "unresponsive");

        result.Should().Be("failure");
        isTimeoutResult.Should().BeTrue();
    }

    public async Task RunWithCooperativeCancellationAsyncWhenActionObservesCancellationWithinGracePeriodReturnsTimeoutFailure()
    {
        using CancellationTokenSource outerCancellationTokenSource = new();
        bool? isTimeoutResult = null;
        var started = new TaskCompletionSource<CancellationTokenSource>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string>? actionTask = null;
        Task<string> execution = RunAsync();
        try
        {
            await WaitForTaskAsync(started.Task, 30_000);
            started.Task.Result.Cancel();
            execution.IsCompleted.Should().BeFalse();
            release.TrySetResult(true);
            await WaitForTaskAsync(execution, 30_000);

            execution.Result.Should().Be("failure");
            isTimeoutResult.Should().BeTrue();
        }
        finally
        {
            release.TrySetResult(true);
            await WaitForTaskAsync(execution, 30_000);
            if (actionTask is not null)
            {
                try
                {
                    await WaitForTaskAsync(actionTask, 30_000);
                }
                catch (OperationCanceledException) when (outerCancellationTokenSource.IsCancellationRequested)
                {
                }
            }
        }

        async Task<string> RunAsync() => await CancellationTimeoutHelper.RunWithCooperativeCancellationAsync(
            source =>
            {
                source.CancelAfter(Timeout.Infinite);
                started.TrySetResult(source);
                actionTask = ActionAsync();
                return new SynchronizationContextPreservingTask<string>(actionTask);
            },
            outerCancellationTokenSource,
            timeout: 30_000,
            isTimeout =>
            {
                isTimeoutResult = isTimeout;
                return "failure";
            },
            gracePeriod: 30_000,
            unresponsiveFactory: () => "unresponsive");

        async Task<string> ActionAsync()
        {
            await release.Task;
            await Task.Delay(Timeout.Infinite, outerCancellationTokenSource.Token);
            return "unexpected";
        }
    }

    public Task RunWithCooperativeCancellationAsyncWhenCancellationCallbackBlocksReturnsUnresponsiveWithinGrace()
        => VerifyBlockingCancellationCallbackAsync(actionCompletes: false);

    public Task RunWithCooperativeCancellationAsyncWhenCancellationCallbackBlocksAndActionCompletesReturnsTimeoutWithinGrace()
        => VerifyBlockingCancellationCallbackAsync(actionCompletes: true);

    private static async Task VerifyBlockingCancellationCallbackAsync(bool actionCompletes)
    {
        using CancellationTokenSource outerCancellationTokenSource = new();
        using ManualResetEventSlim releaseCallback = new();
        var callbackStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var actionStarted = new TaskCompletionSource<CancellationTokenSource>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseAction = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration callback = outerCancellationTokenSource.Token.Register(() =>
        {
            callbackStarted.TrySetResult(true);
            releaseCallback.Wait();
        });
        Task<string>? actionTask = null;
        Task? cancellation = null;
        Task<string> execution = RunAsync();
        try
        {
            await WaitForTaskAsync(actionStarted.Task, 30_000);
            cancellation = Task.Run(actionStarted.Task.Result.Cancel);
            await WaitForTaskAsync(callbackStarted.Task, 30_000);
            if (actionCompletes)
            {
                releaseAction.TrySetResult(true);
            }

            Task completed = await Task.WhenAny(execution, Task.Delay(5_000));
            completed.Should().BeSameAs(execution, "a blocked cancellation callback must not delay the deadline result");
            (await execution).Should().Be(actionCompletes ? "failure" : "unresponsive");
        }
        finally
        {
            releaseCallback.Set();
            releaseAction.TrySetResult(true);
            if (cancellation is not null)
            {
                await WaitForTaskAsync(cancellation, 30_000);
            }

            await WaitForTaskAsync(execution, 30_000);
            if (actionTask is not null)
            {
                await WaitForTaskAsync(actionTask, 30_000);
            }
        }

        async Task<string> RunAsync() => await CancellationTimeoutHelper.RunWithCooperativeCancellationAsync(
            source =>
            {
                source.CancelAfter(Timeout.Infinite);
                actionStarted.TrySetResult(source);
                actionTask = ActionAsync();
                return new SynchronizationContextPreservingTask<string>(actionTask);
            },
            outerCancellationTokenSource,
            timeout: 30_000,
            _ => "failure",
            gracePeriod: actionCompletes ? 30_000 : 50,
            unresponsiveFactory: () => "unresponsive");

        async Task<string> ActionAsync()
        {
            await releaseAction.Task;
            return "completed";
        }
    }

    private static async Task WaitForTaskAsync(Task task, int timeoutMilliseconds)
    {
        if (await Task.WhenAny(task, Task.Delay(timeoutMilliseconds)) != task)
        {
            throw new TimeoutException("The test worker did not finish in time.");
        }

        await task;
    }

    public async Task RunWithCooperativeCancellationAsyncWithGracePeriodWhenActionCompletesBeforeDeadlineReturnsActionResult()
    {
        using CancellationTokenSource outerCancellationTokenSource = new();

        string result = await CancellationTimeoutHelper.RunWithCooperativeCancellationAsync(
            async _ =>
            {
                await Task.Yield();
                return "success";
            },
            outerCancellationTokenSource,
            timeout: 30_000,
            _ => "failure",
            gracePeriod: 50,
            unresponsiveFactory: () => "unresponsive");

        result.Should().Be("success");
        outerCancellationTokenSource.IsCancellationRequested.Should().BeFalse();
    }
}
