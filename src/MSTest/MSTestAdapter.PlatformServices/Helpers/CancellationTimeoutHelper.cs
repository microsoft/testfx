// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Extensions;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;

internal static class CancellationTimeoutHelper
{
    internal static async SynchronizationContextPreservingTask<TResult> RunWithCooperativeCancellationAsync<TResult>(
        Func<CancellationTokenSource, SynchronizationContextPreservingTask<TResult>> action,
        CancellationTokenSource outerCancellationTokenSource,
        int timeout,
        Func<bool, TResult> failureFactory,
        int gracePeriod = 0,
        Func<TResult>? unresponsiveFactory = null)
    {
        CancellationTokenSource timeoutTokenSource = new(timeout);
        bool leaveTimeoutSourceToAbandonedAction = false;
        using CancellationTokenRegistration registration = timeoutTokenSource.Token.Register(outerCancellationTokenSource.Cancel);

        // A timeout of 0 means "no time to run", so fail immediately without invoking the action. We can't rely on
        // timeoutTokenSource.Token.IsCancellationRequested here: new CancellationTokenSource(0) schedules the
        // cancellation on a timer rather than cancelling synchronously, so the token may not be cancelled yet at
        // this point (a race that intermittently let the action run).
        if (timeout == 0 || timeoutTokenSource.Token.IsCancellationRequested)
        {
            timeoutTokenSource.Dispose();
            return failureFactory(true);
        }

        try
        {
            if (gracePeriod <= 0 || unresponsiveFactory is null)
            {
                return await action(timeoutTokenSource).ConfigureAwait(false);
            }

            Task<TResult> actionTask = AsTaskAsync(action(timeoutTokenSource));
            using var deadlineWaitCancellation = new CancellationTokenSource();
            using (var deadlineOrCompletion = CancellationTokenSource.CreateLinkedTokenSource(timeoutTokenSource.Token, deadlineWaitCancellation.Token))
            {
                var deadline = Task.Delay(Timeout.Infinite, deadlineOrCompletion.Token);
                await Task.WhenAny(actionTask, deadline).ConfigureAwait(false);
                if (!timeoutTokenSource.IsCancellationRequested)
                {
#pragma warning disable VSTHRD103 // CancelAsync is not available on all supported target frameworks.
                    deadlineWaitCancellation.Cancel();
#pragma warning restore VSTHRD103
                    return await actionTask.ConfigureAwait(false);
                }
            }

            // The soft deadline fired: give the test a bounded grace period to observe cancellation instead of waiting forever.
            using var graceCancellation = new CancellationTokenSource();
            var grace = Task.Delay(gracePeriod, graceCancellation.Token);
            await Task.WhenAny(actionTask, grace).ConfigureAwait(false);
            if (actionTask.IsCompleted)
            {
#pragma warning disable VSTHRD103 // CancelAsync is not available on all supported target frameworks.
                graceCancellation.Cancel();
#pragma warning restore VSTHRD103
                await actionTask.ConfigureAwait(false);
                return failureFactory(true);
            }

            // Observe any later fault so it is not reported as an unobserved task exception.
            // The abandoned action may still observe its token, so it owns the source from now on.
            leaveTimeoutSourceToAbandonedAction = true;
            _ = actionTask.ContinueWith(_ => timeoutTokenSource.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            _ = actionTask.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return unresponsiveFactory();
        }

        // Only OCEs originating from outerCancellationTokenSource.Token are converted to
        // Timeout/Cancelled results. Unrelated OCEs (e.g. from user cleanup code that captures
        // an independent token) are intentionally allowed to propagate; ExecuteInternalAsync
        // handles OCEs from user test code internally.
        catch (Exception ex) when (ex.IsOperationCanceledExceptionFromToken(outerCancellationTokenSource.Token))
        {
            return failureFactory(timeoutTokenSource.Token.IsCancellationRequested);
        }
        finally
        {
            if (!leaveTimeoutSourceToAbandonedAction)
            {
                timeoutTokenSource.Dispose();
            }
        }

        static async Task<TResult> AsTaskAsync(SynchronizationContextPreservingTask<TResult> task)
            => await task;
    }
}
