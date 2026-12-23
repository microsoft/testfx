// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;

internal static class FixtureMethodRunner
{
    internal static async SynchronizationContextPreservingTask<TestFailedException?> RunWithTimeoutAndCancellationAsync(
        Func<SynchronizationContextPreservingTask> action, CancellationTokenSource cancellationTokenSource, TimeoutInfo? timeoutInfo, MethodInfo methodInfo,
        ExecutionContext? executionContext, string methodCanceledMessageFormat, string methodTimedOutMessageFormat,
        // When a test method is marked with [Timeout], this timeout is applied from ctor to destructor, so we need to take
        // that into account when processing the OCE of the action.
        (CancellationTokenSource TokenSource, int Timeout)? testTimeoutInfo = default)
    {
        if (cancellationTokenSource.Token.IsCancellationRequested)
        {
            return new(
                UnitTestOutcome.Timeout,
                string.Format(CultureInfo.InvariantCulture, methodCanceledMessageFormat, methodInfo.DeclaringType!.FullName, methodInfo.Name));
        }

        // If no timeout is specified, we can run the action directly. This avoids any overhead of creating a task/thread and
        // ensures that the execution context is preserved (as we run the action on the current thread).
        if (timeoutInfo is null)
        {
            try
            {
                await ExecutionContextHelpers.RunOnContextAsync(executionContext, action).ConfigureAwait(false);
                return null;
            }
            catch (Exception ex)
                when (ex.GetRealException().IsOperationCanceledExceptionFromToken(cancellationTokenSource.Token))
            {
                return new(
                    UnitTestOutcome.Timeout,
                    testTimeoutInfo?.TokenSource.Token.IsCancellationRequested == true
                        ? string.Format(
                            CultureInfo.InvariantCulture,
                            methodTimedOutMessageFormat,
                            methodInfo.DeclaringType!.FullName,
                            methodInfo.Name,
                            testTimeoutInfo.Value.Timeout)
                        : string.Format(
                            CultureInfo.InvariantCulture,
                            methodCanceledMessageFormat,
                            methodInfo.DeclaringType!.FullName,
                            methodInfo.Name));
            }
        }

        TimeoutInfo timeout = timeoutInfo.Value;
        if (timeout.CooperativeCancellation)
        {
            async SynchronizationContextPreservingTask<TestFailedException?> ExecuteWithTimeoutTokenAsync(CancellationTokenSource timeoutTokenSource)
            {
                await ExecutionContextHelpers.RunOnContextAsync(executionContext, action).ConfigureAwait(false);
                return null;
            }

            return await CancellationTimeoutHelper.RunWithCooperativeCancellationAsync<TestFailedException?>(
                ExecuteWithTimeoutTokenAsync,
                cancellationTokenSource,
                timeout.Timeout,
                isTimeout => new TestFailedException(
                    UnitTestOutcome.Timeout,
                    isTimeout
                        ? string.Format(
                            CultureInfo.InvariantCulture,
                            methodTimedOutMessageFormat,
                            methodInfo.DeclaringType!.FullName,
                            methodInfo.Name,
                            timeout.Timeout)
                        : string.Format(
                            CultureInfo.InvariantCulture,
                            methodCanceledMessageFormat,
                            methodInfo.DeclaringType!.FullName,
                            methodInfo.Name))).ConfigureAwait(false);
        }

        // We need to start a thread to handle "cancellation" and "timeout" scenarios.
        // IDE0046 is suppressed on purpose: a conditional expression's forced-false mutant would be equivalent on the
        // Linux mutation run, so the guard stays an 'if' whose negation is measured.
#pragma warning disable IDE0046 // Convert to conditional expression
        // Stryker disable once Logical,Equality,Block: a thread can only be STA on Windows; on the Linux mutation run these variants still pick the thread pool and the STA body never runs.
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            return RunWithTimeoutAndCancellationWithSTAThread(action, executionContext, cancellationTokenSource, timeout.Timeout, methodInfo, methodCanceledMessageFormat, methodTimedOutMessageFormat);
        }
#pragma warning restore IDE0046 // Convert to conditional expression

        return RunWithTimeoutAndCancellationWithThreadPool(action, executionContext, cancellationTokenSource, timeout.Timeout, methodInfo, methodCanceledMessageFormat, methodTimedOutMessageFormat);
    }

    private static TestFailedException? RunWithTimeoutAndCancellationWithThreadPool(
        Func<SynchronizationContextPreservingTask> action, ExecutionContext? executionContext, CancellationTokenSource cancellationTokenSource, int timeout, MethodInfo methodInfo,
        string methodCanceledMessageFormat, string methodTimedOutMessageFormat)
    {
        Exception? realException = null;
        Task? executionTask;
        try
        {
            executionTask = Task.Run(
                () =>
                {
                    try
                    {
                        ExecutionContextHelpers.RunOnContextAsync(executionContext, action).GetAwaiter().GetResult();
                    }
                    catch (Exception ex)
                    {
                        realException = ex;
                        throw;
                    }
                }, cancellationTokenSource.Token);
        }
        catch (TaskCanceledException)
        {
            return new(
                UnitTestOutcome.Timeout,
                string.Format(CultureInfo.InvariantCulture, methodCanceledMessageFormat, methodInfo.DeclaringType!.FullName, methodInfo.Name));
        }

        try
        {
            if (executionTask.Wait(timeout, cancellationTokenSource.Token))
            {
                // If we reach this line then the task has completed successfully.
                return null;
            }

            // Timed out. For cancellation, either OCE or AggregateException with TCE will be thrown.
            return new(
                UnitTestOutcome.Timeout,
                string.Format(
                    CultureInfo.InvariantCulture,
                    methodTimedOutMessageFormat,
                    methodInfo.DeclaringType!.FullName,
                    methodInfo.Name,
                    timeout));
        }
        catch (Exception ex) when (ex.IsOperationCanceledExceptionFromToken(cancellationTokenSource.Token))
        {
            return new(
                UnitTestOutcome.Timeout,
                string.Format(CultureInfo.InvariantCulture, methodCanceledMessageFormat, methodInfo.DeclaringType!.FullName, methodInfo.Name));
        }
        catch (Exception) when (realException is not null)
        {
            // We throw the real exception to have the original stack trace to elaborate up the chain.
            throw realException;
        }
    }

    // Stryker disable once all: only Windows STA threads use this method; the mutation run targets Linux, where it is unreachable.
    [SupportedOSPlatform("windows")]
    private static TestFailedException? RunWithTimeoutAndCancellationWithSTAThread(
        Func<SynchronizationContextPreservingTask> action, ExecutionContext? executionContext, CancellationTokenSource cancellationTokenSource, int timeout, MethodInfo methodInfo,
        string methodCanceledMessageFormat, string methodTimedOutMessageFormat)
    {
        TaskCompletionSource<int> tcs = new();
        Exception? realException = null;
        Thread executionThread = new(() =>
        {
            try
            {
                ExecutionContextHelpers.RunOnContextAsync(executionContext, action).GetAwaiter().GetResult();
                tcs.SetResult(0);
            }
            catch (Exception ex)
            {
                realException = ex;
                tcs.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "MSTest Fixture Execution Thread",
        };

        executionThread.SetApartmentState(ApartmentState.STA);
        executionThread.Start();

        try
        {
            // If the execution thread completes before the timeout, the task will return true, otherwise false.
            if (tcs.Task.Wait(timeout, cancellationTokenSource.Token))
            {
                return null;
            }

            // Timed out. For cancellation, either OCE or AggregateException with TCE will be thrown.
            return new(
                UnitTestOutcome.Timeout,
                string.Format(
                    CultureInfo.InvariantCulture,
                    methodTimedOutMessageFormat,
                    methodInfo.DeclaringType!.FullName,
                    methodInfo.Name,
                    timeout));
        }
        catch (Exception ex) when (ex.IsOperationCanceledExceptionFromToken(cancellationTokenSource.Token))
        {
            return new(
                UnitTestOutcome.Timeout,
                string.Format(CultureInfo.InvariantCulture, methodCanceledMessageFormat, methodInfo.DeclaringType!.FullName, methodInfo.Name));
        }
        catch (Exception) when (realException is not null)
        {
            // We throw the real exception to have the original stack trace to elaborate up the chain.
            throw realException;
        }
        catch (Exception) when (tcs.Task.Exception is not null)
        {
            // The tcs.Task.Exception can be an AggregateException, so we favor the "real exception".
            throw tcs.Task.Exception;
        }
    }
}
