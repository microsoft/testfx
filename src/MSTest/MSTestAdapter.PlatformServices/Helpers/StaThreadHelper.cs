// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Helpers;

/// <summary>
/// Helper for running async operations on a Windows apartment thread when required.
/// </summary>
internal static class StaThreadHelper
{
    internal static async Task<T> RunOnApartmentThreadIfNeededAsync<T>(
        ApartmentState? requestedApartmentState,
        string threadName,
        Func<Task<T>> action,
        Func<T> threadResultFactory,
        Func<Thread, Task> waitForThreadAsync,
        Func<Thread, Exception, T> exceptionHandler,
        Action warningHandler)
    {
        bool isWindowsOS = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        // Stryker disable once Block: Only Windows enters the apartment-thread branch.
        if (isWindowsOS
            // Stryker disable once Equality: The Windows guard makes this check unreachable on Linux.
            && requestedApartmentState is not null
            // Stryker disable once Equality: The Windows guard makes this check unreachable on Linux.
            && Thread.CurrentThread.GetApartmentState() != requestedApartmentState)
        {
            T threadResult = default!;
            // Stryker disable once Boolean: Only Windows starts the requested apartment thread.
            bool hasThreadResult = false;
            // Stryker disable once Block: Only Windows starts the requested apartment thread.
            Thread entryPointThread = new(() =>
            // Stryker disable once Block: Only Windows starts the requested apartment thread.
                {
                    threadResult = action().GetAwaiter().GetResult();
                    // Stryker disable once Boolean: Only Windows starts the requested apartment thread.
                    hasThreadResult = true;
                })
            {
                Name = threadName,
            };

            // Stryker disable once Statement: Only Windows sets the thread's apartment state.
            entryPointThread.SetApartmentState(requestedApartmentState.Value);
            // Stryker disable once Statement: Only Windows starts the requested apartment thread.
            entryPointThread.Start();

            // Stryker disable once Block: Only Windows waits for the requested apartment thread.
            try
            {
                // Stryker disable once Statement,Boolean: Only Windows waits for the requested apartment thread.
                await waitForThreadAsync(entryPointThread).ConfigureAwait(false);
                // Stryker disable once Conditional: The Linux mutation job runs the action on the calling thread instead.
                return hasThreadResult ? threadResult : threadResultFactory();
            }
            catch (Exception ex)
            // Stryker disable once Block: Only Windows can fail while waiting for the requested apartment thread.
            {
                return exceptionHandler(entryPointThread, ex);
            }
        }

        if (!isWindowsOS && requestedApartmentState is ApartmentState.STA)
        {
            warningHandler();
        }

        return await action().ConfigureAwait(false);
    }

    [SupportedOSPlatform("windows")]
    internal static Task RunOnStaThreadAsync(Func<Task> action)
    {
        TaskCompletionSource<int> tcs = new();
        Thread entryPointThread = new(() =>
        {
            // Stryker disable once Block: This callback is started only by the Windows-only STA helper.
            try
            {
                Task task = action();
                // Stryker disable once Statement: This helper is called only on Windows.
                task.GetAwaiter().GetResult();
                // Stryker disable once Statement: This helper is called only on Windows.
                tcs.SetResult(0);
            }

            // Stryker disable once Block: This callback is started only by the Windows-only STA helper.
            catch (Exception ex)
            {
                // Stryker disable once Statement: This helper is called only on Windows.
                tcs.SetException(ex);
            }
        });

        entryPointThread.SetApartmentState(ApartmentState.STA);
        // Stryker disable once Statement: This helper is called only on Windows.
        entryPointThread.Start();
        return tcs.Task;
    }
}
