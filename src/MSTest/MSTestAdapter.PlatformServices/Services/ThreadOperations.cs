// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Extensions;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;

/// <summary>
/// This service is responsible for any Async operations specific to a platform.
/// </summary>
internal sealed class ThreadOperations : IThreadOperations
{
    /// <summary>
    /// Execute the given action synchronously on a background thread in the given timeout.
    /// </summary>
    /// <param name="action">The action to execute.</param>
    /// <param name="timeout">Timeout for the specified action in milliseconds.</param>
    /// <param name="cancelToken">Token to cancel the execution.</param>
    /// <returns>Returns true if the action executed before the timeout. returns false otherwise.</returns>
    public bool Execute(Action action, int timeout, CancellationToken cancelToken)
    {
#if NETFRAMEWORK
        return ExecuteWithCustomThread(action, timeout, cancelToken);
#else
        // IDE0046 is suppressed on purpose: a conditional expression's forced-false mutant would be equivalent on the
        // Linux mutation run, so the guard stays an 'if' whose negation is measured.
#pragma warning disable IDE0046 // Convert to conditional expression
        // Stryker disable once Logical,Equality,Block: only Windows threads can be STA, so on the Linux mutation runners these variants still select the thread pool and the STA body never runs.
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            return ExecuteWithCustomThread(action, timeout, cancelToken);
        }
#pragma warning restore IDE0046 // Convert to conditional expression

        return ExecuteWithThreadPool(action, timeout, cancelToken);
#endif
    }

#if !NETFRAMEWORK
    private static bool ExecuteWithThreadPool(Action action, int timeout, CancellationToken cancellationToken)
    {
        try
        {
            var executionTask = Task.Run(action, cancellationToken);

            // False means execution timed out.
            return executionTask.Wait(timeout, cancellationToken);
        }
        catch (Exception ex) when (ex.IsOperationCanceledExceptionFromToken(cancellationToken))
        {
            // Task execution canceled.
            return false;
        }
    }
#endif

    // Stryker disable once all: on .NET this method only runs on Windows STA threads; the mutation run targets .NET on Linux, where it is unreachable.
    [SupportedOSPlatform("windows")]
    private static bool ExecuteWithCustomThread(Action action, int timeout, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        Thread executionThread = new(new ThreadStart(action))
        {
            IsBackground = true,
            Name = "MSTest Test Execution Thread",
        };

        executionThread.SetApartmentState(Thread.CurrentThread.GetApartmentState());
        executionThread.Start();

        try
        {
            // Creates a Task<bool> that represents the results of the execution thread.
            Task<bool> executionTask = Task.Run(() => executionThread.Join(timeout), cancellationToken);
            executionTask.Wait(cancellationToken);

            // If the execution thread completes before the timeout, the task will return true, otherwise false.
            return executionTask.Result;
        }
        catch (Exception ex) when (ex.IsOperationCanceledExceptionFromToken(cancellationToken))
        {
            // Task execution canceled.
            return false;
        }
    }
}
