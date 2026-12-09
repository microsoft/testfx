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
    IServiceProvider serviceProvider,
    Action? statusLockContentionObserver) : IHost, IDisposable
{
    private readonly StatusReporter _statusReporter = new(reportStatus, statusLockContentionObserver);

    internal ProgramStatusHost(
        IHost innerHost,
        Action<string> reportStatus,
        CTRLPlusCCancellationTokenSource cancellationSource,
        Func<bool> wasUserCancellationRequested,
        bool isHotReloadEnabled,
        IServiceProvider serviceProvider)
        : this(innerHost, reportStatus, cancellationSource, wasUserCancellationRequested, isHotReloadEnabled, serviceProvider, statusLockContentionObserver: null)
    {
    }

    internal IServiceProvider ServiceProvider => serviceProvider;

    internal void ReportIntermediateStatus(string state)
        => _statusReporter.ReportIntermediateStatus(state);

    public async Task<int> RunAsync()
    {
        using IDisposable forceExitRegistration = cancellationSource.RegisterForceExitStatusAction(() => _statusReporter.ReportFinalStatus("idle"));
        _statusReporter.ReportInitialStatus(isHotReloadEnabled ? "idle" : "working");

        int exitCode;
        try
        {
            exitCode = await innerHost.RunAsync().ConfigureAwait(false);
        }
        catch (Exception hostException)
        {
            try
            {
                _statusReporter.ReportFinalStatus(wasUserCancellationRequested() ? "idle" : "error");
            }
            catch (Exception reportingException) when (IsNonFatalException(reportingException))
            {
                throw new AggregateException(hostException, reportingException);
            }

            throw;
        }

        _statusReporter.ReportFinalStatus(wasUserCancellationRequested() ? "idle" : exitCode == 0 ? "done" : "error");
        return exitCode;
    }

    private sealed class StatusReporter(Action<string> reportStatus, Action? statusLockContentionObserver)
    {
#pragma warning disable IDE0330 // System.Threading.Lock is unavailable on all target frameworks.
        private readonly object _statusLock = new();
#pragma warning restore IDE0330
        private int _activeReports;
        private bool _finalStatusReported;

        public void ReportInitialStatus(string state)
            => WithStatusLock(() =>
            {
                if (!_finalStatusReported)
                {
                    reportStatus(state);
                }
            });

        public void ReportIntermediateStatus(string state)
            => WithStatusLock(() =>
            {
                if (!_finalStatusReported)
                {
                    reportStatus(state);
                }
            });

        public void ReportFinalStatus(string state)
            => WithStatusLock(() =>
            {
                if (_finalStatusReported)
                {
                    return;
                }

                _finalStatusReported = true;
                reportStatus(state);
            });

        private void WithStatusLock(Action report)
        {
            if (statusLockContentionObserver is not null)
            {
                Interlocked.Increment(ref _activeReports);
            }

            try
            {
                if (Volatile.Read(ref _activeReports) > 1)
                {
                    statusLockContentionObserver?.Invoke();
                }

                lock (_statusLock)
                {
                    report();
                }
            }
            finally
            {
                if (statusLockContentionObserver is not null)
                {
                    Interlocked.Decrement(ref _activeReports);
                }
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
