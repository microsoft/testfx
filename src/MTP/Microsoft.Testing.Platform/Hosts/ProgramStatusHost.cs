// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Platform.Hosts;

internal sealed class ProgramStatusHost(
    IHost innerHost,
    Action<string> reportStatus,
    CTRLPlusCCancellationTokenSource cancellationSource,
    Func<bool> wasUserCancellationRequested,
    bool isHotReloadEnabled,
    IServiceProvider serviceProvider) : IHost, IDisposable
{
    internal IServiceProvider ServiceProvider => serviceProvider;

    public async Task<int> RunAsync()
    {
        bool finalStatusReported = false;
        object finalStatusLock = new();
        using IDisposable forceExitRegistration = cancellationSource.RegisterForceExitStatusAction(() => ReportFinalStatus("idle"));
        ReportInitialStatus(isHotReloadEnabled ? "idle" : "working");

        int exitCode;
        try
        {
            exitCode = await innerHost.RunAsync().ConfigureAwait(false);
        }
        catch (Exception hostException)
        {
            try
            {
                ReportFinalStatus(wasUserCancellationRequested() ? "idle" : "error");
            }
            catch (Exception reportingException) when (IsNonFatalException(reportingException))
            {
                throw new AggregateException(hostException, reportingException);
            }

            throw;
        }

        ReportFinalStatus(wasUserCancellationRequested() ? "idle" : exitCode == 0 ? "done" : "error");
        return exitCode;

        void ReportInitialStatus(string state)
        {
            lock (finalStatusLock)
            {
                if (!finalStatusReported)
                {
                    reportStatus(state);
                }
            }
        }

        void ReportFinalStatus(string state)
        {
            lock (finalStatusLock)
            {
                if (finalStatusReported)
                {
                    return;
                }

                finalStatusReported = true;
                reportStatus(state);
            }
        }
    }

    private static bool IsNonFatalException(Exception exception)
        => exception is AggregateException aggregateException
            ? aggregateException.Flatten().InnerExceptions.All(IsNonFatalException)
            : exception is not OutOfMemoryException
                and not StackOverflowException
                and not AccessViolationException
                and not AppDomainUnloadedException
                and not BadImageFormatException
                and not CannotUnloadAppDomainException
                and not InvalidProgramException
                and not ThreadAbortException;

    public void Dispose()
        => (innerHost as IDisposable)?.Dispose();
}
