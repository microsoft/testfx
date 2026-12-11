// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.IPC;
using Microsoft.Testing.Platform.IPC.Models;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Platform.Hosts;

[UnsupportedOSPlatform("browser")]
[UnsupportedOSPlatform("wasi")]
[StackTraceHidden]
internal sealed class TestHostControlledHost : IHost, IDisposable
#if NETCOREAPP
#pragma warning disable SA1001 // Commas should be spaced correctly
    , IAsyncDisposable
#pragma warning restore SA1001 // Commas should be spaced correctly
#endif
{
    private readonly NamedPipeClient _namedPipeClient;
    private readonly IHost _innerHost;
    private readonly CTRLPlusCCancellationTokenSource? _applicationCancellationTokenSource;
    private readonly CancellationToken _cancellationToken;
    private readonly TestApplicationResult? _testApplicationResult;
    private TestCoverageResult? _coverageResult;
    private TestHostControllerCancellationListener? _testHostControllerCancellationListener;

    public TestHostControlledHost(
        NamedPipeClient testHostControllerPipeClient,
        IHost innerHost,
        CancellationToken cancellationToken)
        : this(testHostControllerPipeClient, innerHost, cancellationToken, testApplicationResult: null)
    {
    }

    public TestHostControlledHost(
        NamedPipeClient testHostControllerPipeClient,
        IHost innerHost,
        CancellationToken cancellationToken,
        TestApplicationResult? testApplicationResult = null)
        : this(testHostControllerPipeClient, innerHost, cancellationToken, testApplicationResult, applicationCancellationTokenSource: null)
    {
    }

    private TestHostControlledHost(
        NamedPipeClient testHostControllerPipeClient,
        IHost innerHost,
        CancellationToken cancellationToken,
        TestApplicationResult? testApplicationResult,
        CTRLPlusCCancellationTokenSource? applicationCancellationTokenSource)
    {
        _namedPipeClient = testHostControllerPipeClient;
        _innerHost = innerHost;
        _applicationCancellationTokenSource = applicationCancellationTokenSource;
        _cancellationToken = cancellationToken;
        _testApplicationResult = testApplicationResult;
    }

    internal static TestHostControlledHost Create(
        NamedPipeClient testHostControllerPipeClient,
        IHost innerHost,
        CTRLPlusCCancellationTokenSource applicationCancellationTokenSource,
        TestApplicationResult testApplicationResult)
        => new(testHostControllerPipeClient, innerHost, applicationCancellationTokenSource.CancellationToken, testApplicationResult, applicationCancellationTokenSource);

    public void SetCancellationListener(TestHostControllerCancellationListener? testHostControllerCancellationListener)
        => _testHostControllerCancellationListener = testHostControllerCancellationListener;

    internal void SetCoverageResult(TestCoverageResult coverageResult)
        => _coverageResult = coverageResult;

    public async Task<int> RunAsync()
    {
        int exitCode = await _innerHost.RunAsync().ConfigureAwait(false);

        // Only a child-owned timeout that already canceled the run gets the bounded completion window.
        bool completedTimedOutRun = exitCode == (int)ExitCode.TestSessionAborted
            && _cancellationToken.IsCancellationRequested
            && _applicationCancellationTokenSource?.WasCancellationRequestedByTimeout == true;
        using CancellationTokenSource completionCancellationTokenSource = new();
        using CancellationTokenRegistration completionCancellationRegistration = RegisterCompletionCancellationTransition(
            _cancellationToken,
            () => completedTimedOutRun || _testHostControllerCancellationListener?.ShouldReportCompletionAfterCancellation == true,
            completionCancellationTokenSource,
            ShutdownTimeouts.DefaultControllerFinalization);
        try
        {
            int unfilteredExitCode = _testApplicationResult?.GetProcessExitCode() == exitCode
                ? _testApplicationResult.GetProcessExitCodeWithoutIgnore()
                : exitCode;
            await _namedPipeClient.RequestReplyAsync<TestHostCompletedRequest, VoidResponse>(
                new TestHostCompletedRequest(exitCode, unfilteredExitCode, _coverageResult?.ControllerSummaryArtifacts ?? []),
                completionCancellationTokenSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException oc) when (
            oc.CancellationToken == _cancellationToken
            || oc.CancellationToken == completionCancellationTokenSource.Token)
        {
            // The controller still checks whether it received completion before the child exited.
        }
        finally
        {
            await DisposeHelper.DisposeAsync(_testHostControllerCancellationListener).ConfigureAwait(false);
            await DisposeHelper.DisposeAsync(_namedPipeClient).ConfigureAwait(false);
        }

        return exitCode;
    }

    internal static CancellationTokenRegistration RegisterCompletionCancellationTransition(
        CancellationToken applicationCancellationToken,
        Func<bool> shouldReportCompletionAfterCancellation,
        CancellationTokenSource completionCancellationTokenSource,
        TimeSpan cooperativeCompletionTimeout)
        => applicationCancellationToken.Register(
            () =>
            {
                if (shouldReportCompletionAfterCancellation())
                {
                    completionCancellationTokenSource.CancelAfter(cooperativeCompletionTimeout);
                }
                else
                {
                    completionCancellationTokenSource.Cancel();
                }
            });

    public void Dispose()
    {
        (_innerHost as IDisposable)?.Dispose();
        _testHostControllerCancellationListener?.Dispose();
        _namedPipeClient.Dispose();
    }

#if NETCOREAPP
    public async ValueTask DisposeAsync()
    {
        await DisposeHelper.DisposeAsync(_innerHost).ConfigureAwait(false);
        await DisposeHelper.DisposeAsync(_testHostControllerCancellationListener).ConfigureAwait(false);
        _namedPipeClient.Dispose();
    }
#endif
}
