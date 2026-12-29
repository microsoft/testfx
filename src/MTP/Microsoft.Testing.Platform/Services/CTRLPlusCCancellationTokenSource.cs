// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;

namespace Microsoft.Testing.Platform.Services;

internal sealed class CTRLPlusCCancellationTokenSource : ITestApplicationCancellationTokenSource, IDisposable
{
    private const int StateIdle = 0;
    private const int StateCancelling = 1;
    private const int StateForcing = 2;

    private const int CancellationRequestedByTimeout = 1;
    private const int CancellationRequestedByOtherSource = 2;

    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private readonly IEnvironment _environment;
    private readonly ILogger? _logger;
    private readonly IConsole? _subscribedConsole;
    private CancellationTokenSource? _timeoutCancellationTokenSource;
    private Action? _forceExitAction;
    private Action? _forceExitStatusAction;
    private int _state = StateIdle;
    private int _firstCancellationRequest;
    private int _sigtermReceived;
    private int _disposed;

    public CTRLPlusCCancellationTokenSource(IConsole? console = null, ILogger? logger = null, IEnvironment? environment = null)
    {
        if (console is not null && !IsCancelKeyPressNotSupported())
        {
            console.CancelKeyPress += OnConsoleCancelKeyPressed;
            _subscribedConsole = console;
        }

        _environment = environment ?? new SystemEnvironment();
        _logger = logger;
    }

    internal TimeSpan ForceExitStatusTimeout { get; set; } = TimeSpan.FromMilliseconds(250);

    [SupportedOSPlatformGuard("android")]
    [SupportedOSPlatformGuard("ios")]
    [SupportedOSPlatformGuard("tvos")]
    [SupportedOSPlatformGuard("wasi")]
    [SupportedOSPlatformGuard("browser")]
    private static bool IsCancelKeyPressNotSupported()
        => OperatingSystem.IsAndroid() ||
            OperatingSystem.IsIOS() ||
            OperatingSystem.IsTvOS() ||
            OperatingSystem.IsWasi() ||
            OperatingSystem.IsBrowser();

    public void CancelAfter(TimeSpan timeout)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            throw new ObjectDisposedException(nameof(CTRLPlusCCancellationTokenSource));
        }

        if (_timeoutCancellationTokenSource is null)
        {
            _timeoutCancellationTokenSource = new();
            _ = _timeoutCancellationTokenSource.Token.Register(
                static state => ((CTRLPlusCCancellationTokenSource)state!).CancelFromTimeout(), this);
        }

        _timeoutCancellationTokenSource.CancelAfter(timeout);
    }

    private void CancelFromTimeout()
    {
        Interlocked.CompareExchange(ref _firstCancellationRequest, CancellationRequestedByTimeout, 0);
        try
        {
            _cancellationTokenSource.Cancel();
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0)
        {
            // The timeout can race application disposal.
        }
    }

    public CancellationToken CancellationToken
        => _cancellationTokenSource.Token;

    public bool WasCancellationRequestedByConsole
        => Volatile.Read(ref _state) != StateIdle;

    internal bool WasSigtermReceived => Volatile.Read(ref _sigtermReceived) != 0;

    internal void MarkSigtermReceived() => Volatile.Write(ref _sigtermReceived, 1);

    internal bool WasCancellationRequestedByTimeout
        => Volatile.Read(ref _firstCancellationRequest) == CancellationRequestedByTimeout;

    public IDisposable RegisterForceExitAction(Action forceExitAction)
    {
        Volatile.Write(ref _forceExitAction, forceExitAction);
        return new ForceExitRegistration(this, forceExitAction);
    }

    public IDisposable RegisterForceExitStatusAction(Action forceExitStatusAction)
    {
        IDisposable? sigtermRegistration = null;
#if NETCOREAPP
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            sigtermRegistration = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                // Leave termination to the runtime, without replacing the signal exit with MTP's Ctrl+C exit code.
                if (!context.Cancel)
                {
                    MarkSigtermReceived();
                    TryReportStatusBeforeExit();
                }
            });
        }
#endif

        Volatile.Write(ref _forceExitStatusAction, forceExitStatusAction);
        return new ForceExitStatusRegistration(this, forceExitStatusAction, sigtermRegistration);
    }

    private void OnConsoleCancelKeyPressed(object? sender, ConsoleCancelEventArgs e)
    {
        // Suppress the runtime's default Ctrl+C handling so we control the exit code on
        // both the first (cooperative) and the second (force-exit) press.
        e.Cancel = true;

        // The state machine counts user Ctrl+C presses *independently* of external cancellation
        // sources (timeout, max-failed-tests, explicit Cancel()). This honors the contract
        // advertised next to the "Cancelling..." message ("Press Ctrl+C again to force exit.")
        // regardless of who initiated the cancellation: the user must always press Ctrl+C twice
        // to force-exit.
        if (Interlocked.CompareExchange(ref _state, StateCancelling, StateIdle) == StateIdle)
        {
            // First user Ctrl+C: cooperative cancellation. If the token was already cancelled
            // by an external source this is effectively a no-op, but we still transitioned the
            // state so the next press goes to force-exit.
            Cancel();

            return;
        }

        // Second user Ctrl+C: force-exit. We intentionally do not print an extra
        // "Forcing exit..." message here because the IConsole abstraction has no stderr channel
        // and writing to stdout would corrupt the JSON document produced by --list-tests json.
        // The user already saw the "Press Ctrl+C again to force exit." hint, so the exit itself
        // is the confirmation. Any subsequent presses are suppressed by the StateForcing guard.
        if (Interlocked.CompareExchange(ref _state, StateForcing, StateCancelling) == StateCancelling)
        {
            try
            {
                try
                {
                    Volatile.Read(ref _forceExitAction)?.Invoke();
                }
                catch (Exception ex) when (NonFatalExceptionFilter.IsNonFatalForStatusReporting(ex))
                {
                    // Do not log during force-exit: synchronous diagnostic writes can block this path.
                }

                TryReportStatusBeforeExit();
            }
            finally
            {
                _environment.Exit((int)ExitCode.TestSessionAborted);
            }
        }
    }

    private void TryReportStatusBeforeExit()
    {
        try
        {
            Action? statusAction = Volatile.Read(ref _forceExitStatusAction);
            if (statusAction is not null)
            {
                Task.Run(statusAction).Wait(ForceExitStatusTimeout);
            }
        }
        catch (Exception ex) when (IsExpectedStatusReportingException(ex))
        {
            // Synchronous diagnostic writes could block termination.
        }
    }

    private static bool IsExpectedStatusReportingException(Exception exception)
        => exception is AggregateException aggregateException
            ? aggregateException.Flatten().InnerExceptions.All(NonFatalExceptionFilter.IsNonFatalForStatusReporting)
            : exception is OperationCanceledException
                or ObjectDisposedException
                or InvalidOperationException
                or TaskSchedulerException;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        // We stored the console reference only when subscription was actually performed
        // (i.e. when CancelKeyPress is supported on this platform), so we can safely call -=
        // on the same supported-platform paths.
        if (_subscribedConsole is not null && !IsCancelKeyPressNotSupported())
        {
            _subscribedConsole.CancelKeyPress -= OnConsoleCancelKeyPressed;
        }

        // The timer source owns its registration. Disposing that registration separately would
        // wait for in-flight application cancellation callbacks and could hang teardown.
        _timeoutCancellationTokenSource?.Dispose();
        _cancellationTokenSource.Dispose();
    }

    public void Cancel()
    {
        Interlocked.CompareExchange(ref _firstCancellationRequest, CancellationRequestedByOtherSource, 0);
        try
        {
            _cancellationTokenSource.Cancel();
        }
        catch (AggregateException ex)
        {
            _logger?.LogWarning($"Exception during CTRLPlusCCancellationTokenSource cancel:\n{ex}");
        }
    }

    private sealed class ForceExitRegistration(CTRLPlusCCancellationTokenSource owner, Action forceExitAction) : IDisposable
    {
        public void Dispose()
            => Interlocked.CompareExchange(ref owner._forceExitAction, null, forceExitAction);
    }

    private sealed class ForceExitStatusRegistration(
        CTRLPlusCCancellationTokenSource owner,
        Action forceExitStatusAction,
        IDisposable? sigtermRegistration) : IDisposable
    {
        public void Dispose()
        {
            Interlocked.CompareExchange(ref owner._forceExitStatusAction, null, forceExitStatusAction);
            sigtermRegistration?.Dispose();
        }
    }
}
