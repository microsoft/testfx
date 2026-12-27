// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.TestHost;

namespace Microsoft.Testing.Platform.Hosts;

#pragma warning disable TPEXP // This host consumes the experimental test progress message internally.
internal sealed class ProgramStatusHost(
    IHost innerHost,
    Action<string> reportStatus,
    CTRLPlusCCancellationTokenSource cancellationSource,
    Func<bool> wasUserCancellationRequested,
    bool isHotReloadEnabled,
    IServiceProvider serviceProvider,
    Action? statusLockContentionObserver) : IHost, IDisposable
{
    private readonly StatusReporter _statusReporter = new(reportStatus, cancellationSource, statusLockContentionObserver);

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

    internal void ReportProgress(TestProgressMessage progress)
        => _statusReporter.ReportProgress(progress);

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
            catch (Exception reportingException) when (NonFatalExceptionFilter.IsNonFatalForStatusReporting(reportingException))
            {
                throw new AggregateException(hostException, reportingException);
            }

            throw;
        }

        string finalStatus = (wasUserCancellationRequested(), exitCode) switch
        {
            (true, _) => "idle",
            (false, 0) => "done",
            _ => "error",
        };

        _statusReporter.ReportFinalStatus(finalStatus);
        return exitCode;
    }

    private sealed class StatusReporter(
        Action<string> reportStatus,
        CTRLPlusCCancellationTokenSource cancellationSource,
        Action? statusLockContentionObserver)
    {
#pragma warning disable IDE0330 // System.Threading.Lock is unavailable on all target frameworks.
        private readonly object _statusLock = new();
#pragma warning restore IDE0330
        private int _activeReports;
        private bool _finalStatusReported;
        private SessionUid? _progressSessionUid;
        private long? _progressTotalUnits;
        private int _lastProgress = -1;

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
                if (_finalStatusReported)
                {
                    return;
                }

                if (state == "working")
                {
                    _progressSessionUid = null;
                    _progressTotalUnits = null;
                    _lastProgress = -1;
                }

                reportStatus(state);
            });

        public void ReportProgress(TestProgressMessage progress)
        {
            if (!progress.IsPlanSealed || progress.TotalUnits == 0)
            {
                return;
            }

            int progressPercentage = (int)Math.Min(
                99m,
                decimal.Floor((decimal)progress.CompletedUnits * 100 / progress.TotalUnits));

            WithStatusLock(() =>
            {
                if (_finalStatusReported
                    || (_progressSessionUid is { } sessionUid && !sessionUid.Equals(progress.SessionUid))
                    || (_progressTotalUnits is { } totalUnits && totalUnits != progress.TotalUnits)
                    || progressPercentage <= _lastProgress)
                {
                    return;
                }

                _progressSessionUid ??= progress.SessionUid;
                _progressTotalUnits ??= progress.TotalUnits;
                _lastProgress = progressPercentage;
                reportStatus($"working:progress={progressPercentage}");
            });
        }

        public void ReportFinalStatus(string state)
            => WithStatusLock(() =>
            {
                if (_finalStatusReported)
                {
                    return;
                }

                _finalStatusReported = true;
                reportStatus(cancellationSource.WasSigtermReceived ? "idle" : state);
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

    public void Dispose()
        => (innerHost as IDisposable)?.Dispose();
}
#pragma warning restore TPEXP
