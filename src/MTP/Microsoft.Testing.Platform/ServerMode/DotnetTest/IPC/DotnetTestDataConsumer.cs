// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.IPC.Models;
using Microsoft.Testing.Platform.ServerMode;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Platform.IPC;

[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The progress gate's wait handle is never created, so it holds no resource to release.")]
internal sealed partial class DotnetTestDataConsumer : IPushOnlyProtocolConsumer
{
    internal const string DeferredTrxRootEnvironmentVariable = "TESTINGPLATFORM_RETRY_DEFERRED_TRX_ROOT";
    internal const string DeferredTrxDirectoryEnvironmentVariable = "TESTINGPLATFORM_RETRY_DEFERRED_TRX_DIRECTORY";
    internal const string ArtifactReplayPipeEnvironmentVariable = "TESTINGPLATFORM_DOTNETTEST_ARTIFACT_REPLAY_PIPE";

    private readonly DotnetTestConnection _dotnetTestConnection;
    private readonly string? _executionId;
    private readonly string? _deferredTrxRoot;
    private readonly string? _deferredTrxDirectory;

    // Serializes progress sends with the session start transition. Extension handlers run their
    // OnTestSessionStartingAsync before this consumer, so a snapshot can be consumed before TestSessionStart was sent;
    // the latest one is held (counts are cumulative) and flushed right after TestSessionStart.
    private readonly SemaphoreSlim _progressGate = new(1, 1);
    private bool _sessionStarted;
    private TestProgressSnapshot? _pendingProgress;
    private Task? _startupFlush;

    public DotnetTestDataConsumer(DotnetTestConnection dotnetTestConnection, IEnvironment environment)
    {
        _dotnetTestConnection = dotnetTestConnection;
        _executionId = environment.GetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_DOTNETTEST_EXECUTIONID);
        _deferredTrxRoot = environment.GetEnvironmentVariable(DeferredTrxRootEnvironmentVariable);
        _deferredTrxDirectory = environment.GetEnvironmentVariable(DeferredTrxDirectoryEnvironmentVariable);
    }

    public Type[] DataTypesConsumed =>
    [
        typeof(TestNodeUpdateMessage),
        typeof(SessionFileArtifact),
        typeof(FileArtifact),
        typeof(TestCoverageMessage),
#pragma warning disable TPEXP // The dotnet test consumer forwards the experimental progress snapshot.
        typeof(TestProgressMessage),
#pragma warning restore TPEXP
    ];

    public string Uid => nameof(DotnetTestDataConsumer);

    public string Version => PlatformVersion.Version;

    public string DisplayName => nameof(DotnetTestDataConsumer);

    public string Description => "Send information back to the dotnet test.";

    public async Task ConsumeAsync(IDataProducer dataProducer, IData value, CancellationToken cancellationToken)
    {
        switch (value)
        {
            case TestNodeUpdateMessage testNodeUpdateMessage:

                TestNodeDetails? testNodeDetails = GetTestNodeDetails(testNodeUpdateMessage);
                if (testNodeDetails is null)
                {
                    return;
                }

                switch (testNodeDetails.State)
                {
                    case TestStates.Discovered:
                        // Only stream the full discovery details (file location, method identifier,
                        // traits) when the consumer asked for them. We reuse the existing IsIDE flag
                        // for that — despite the name, it is the handshake signal a consumer sets when
                        // it wants the complete discovery object (e.g. an IDE, or the SDK when running
                        // `dotnet test --list-tests json`). Plain runs keep the payload minimal.
                        TestFileLocationProperty? testFileLocationProperty = null;
                        TestMethodIdentifierProperty? testMethodIdentifierProperty = null;
                        TraitMessage[] traits = [];
                        if (_dotnetTestConnection.IsIDE)
                        {
                            testFileLocationProperty = testNodeUpdateMessage.TestNode.Properties.SingleOrDefault<TestFileLocationProperty>();
                            testMethodIdentifierProperty = testNodeUpdateMessage.TestNode.Properties.SingleOrDefault<TestMethodIdentifierProperty>();
                            // Convert the platform's TestMetadataProperty to the shared, platform-decoupled wire type.
                            traits = [.. testNodeDetails.Traits.Select(static t => new TraitMessage(t.Key, t.Value))];
                        }

                        DiscoveredTestMessages discoveredTestMessages = new(
                            _executionId,
                            DotnetTestConnection.InstanceId,
                            [
                                new DiscoveredTestMessage(
                                    testNodeUpdateMessage.TestNode.Uid.Value,
                                    testNodeUpdateMessage.TestNode.DisplayName,
                                    testFileLocationProperty?.FilePath,
                                    testFileLocationProperty?.LineSpan.Start.Line,
                                    testMethodIdentifierProperty?.Namespace,
                                    testMethodIdentifierProperty?.TypeName,
                                    testMethodIdentifierProperty?.MethodName,
                                    testMethodIdentifierProperty?.ParameterTypeFullNames,
                                    traits),
                            ]);

                        await _dotnetTestConnection.SendMessageAsync(discoveredTestMessages).ConfigureAwait(false);
                        break;

                    case TestStates.Passed:
                    case TestStates.Skipped:
                    case TestStates.InProgress when _dotnetTestConnection.IsIDE:
                        TestResultMessages testResultMessages = new(
                            _executionId,
                            DotnetTestConnection.InstanceId,
                            [
                                new SuccessfulTestResultMessage(
                                   testNodeUpdateMessage.TestNode.Uid.Value,
                                   testNodeUpdateMessage.TestNode.DisplayName,
                                   testNodeDetails.State,
                                   testNodeDetails.Duration,
                                   testNodeDetails.Reason ?? string.Empty,
                                   testNodeDetails.StandardOutput ?? string.Empty,
                                   testNodeDetails.StandardError ?? string.Empty,
                                   testNodeUpdateMessage.SessionUid.Value,
                                   testNodeDetails.RetryAttemptNumber,
                                   testNodeDetails.IsSuperseded),
                            ],
                            []);

                        await _dotnetTestConnection.SendMessageAsync(testResultMessages).ConfigureAwait(false);
                        break;

                    case TestStates.InProgress:
                        // Non-IDE consumers (e.g. `dotnet test` with MTP) render in-progress events as a
                        // separate "currently running tests" panel; they don't expect them as TestResultMessages.
                        TestInProgressMessages inProgressMessages = new(
                            _executionId,
                            DotnetTestConnection.InstanceId,
                            [
                                new TestInProgressMessage(
                                    testNodeUpdateMessage.TestNode.Uid.Value,
                                    testNodeUpdateMessage.TestNode.DisplayName),
                            ]);

                        await _dotnetTestConnection.SendMessageAsync(inProgressMessages).ConfigureAwait(false);
                        break;

                    case TestStates.Failed:
                    case TestStates.Error:
                    case TestStates.Timeout:
                    case TestStates.Cancelled:
                        testResultMessages = new(
                            _executionId,
                            DotnetTestConnection.InstanceId,
                            [],
                            [
                                new FailedTestResultMessage(
                                   testNodeUpdateMessage.TestNode.Uid.Value,
                                   testNodeUpdateMessage.TestNode.DisplayName,
                                   testNodeDetails.State,
                                   testNodeDetails.Duration,
                                   testNodeDetails.Reason ?? string.Empty,
                                   testNodeDetails.Exceptions,
                                   testNodeDetails.StandardOutput ?? string.Empty,
                                   testNodeDetails.StandardError ?? string.Empty,
                                   testNodeUpdateMessage.SessionUid.Value,
                                   testNodeDetails.Expected,
                                   testNodeDetails.Actual,
                                   testNodeDetails.RetryAttemptNumber,
                                   testNodeDetails.IsSuperseded),
                            ]);

                        await _dotnetTestConnection.SendMessageAsync(testResultMessages).ConfigureAwait(false);
                        break;
                }

                foreach (FileArtifactProperty artifact in testNodeDetails.Artifacts)
                {
                    FileArtifactMessages testFileArtifactMessages = new(
                        _executionId,
                        DotnetTestConnection.InstanceId,
                        [
                            new FileArtifactMessage(
                                artifact.FileInfo.FullName,
                                artifact.DisplayName,
                                artifact.Description ?? string.Empty,
                                testNodeUpdateMessage.TestNode.Uid.Value,
                                testNodeUpdateMessage.TestNode.DisplayName,
                                testNodeUpdateMessage.SessionUid.Value,
                                null),
                        ]);

                    if (!TryDeferTrxArtifacts(testFileArtifactMessages, _deferredTrxRoot, _deferredTrxDirectory))
                    {
                        await _dotnetTestConnection.SendMessageAsync(testFileArtifactMessages).ConfigureAwait(false);
                    }
                }

                break;

            case SessionFileArtifact sessionFileArtifact:
                FileArtifactMessages fileArtifactMessages = CreateFileArtifactMessages(_executionId, sessionFileArtifact);

                if (!TryDeferTrxArtifacts(fileArtifactMessages, _deferredTrxRoot, _deferredTrxDirectory))
                {
                    await _dotnetTestConnection.SendMessageAsync(fileArtifactMessages).ConfigureAwait(false);
                }

                break;

            case FileArtifact fileArtifact:
                fileArtifactMessages = CreateFileArtifactMessages(_executionId, fileArtifact);

                if (!TryDeferTrxArtifacts(fileArtifactMessages, _deferredTrxRoot, _deferredTrxDirectory))
                {
                    await _dotnetTestConnection.SendMessageAsync(fileArtifactMessages).ConfigureAwait(false);
                }

                break;

            case TestCoverageMessage coverage when _dotnetTestConnection.IsCoverageSummarySupported
                && coverage.Scope.Level is CoverageScopeLevel.Overall or CoverageScopeLevel.Module:
                await _dotnetTestConnection.SendMessageAsync(new CoverageSummaryMessages(
                    _executionId,
                    DotnetTestConnection.InstanceId,
                    [
                        new CoverageSummaryMessage(
                            coverage.SessionUid.Value,
                            coverage.ProducerId,
                            (int)coverage.Scope.Level,
                            coverage.Scope.Name,
                            (int)coverage.Metric,
                            coverage.CustomMetricName,
                            coverage.CoveredCount,
                            coverage.CoverableCount),
                    ])).ConfigureAwait(false);
                break;

#pragma warning disable TPEXP // The dotnet test consumer forwards the experimental progress snapshot.
            case TestProgressMessage progress when _dotnetTestConnection.IsTestProgressSupported:
                // Forwarded inline, in bus order: the bus already decouples the producer from this IPC, MSTest only
                // publishes on whole-percent changes, and the platform drains the bus before OnTestSessionFinishingAsync.
                // The gate holds snapshots consumed before TestSessionStart, so every snapshot reaches the SDK after
                // TestSessionStart and before TestSessionEnd.
                TestProgressSnapshot snapshot = new(
                    _executionId,
                    DotnetTestConnection.InstanceId,
                    progress.SessionUid.Value,
                    progress.CompletedUnits,
                    progress.TotalUnits,
                    progress.IsPlanSealed);
                await _progressGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                try
                {
                    if (!_sessionStarted)
                    {
                        _pendingProgress = snapshot;
                        break;
                    }

                    _pendingProgress = null;
                    await _dotnetTestConnection.SendTestProgressAsync(snapshot).ConfigureAwait(false);
                }
                finally
                {
                    _progressGate.Release();
                }

                break;
#pragma warning restore TPEXP
        }
    }

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public async Task OnTestSessionStartingAsync(ITestSessionContext testSessionContext)
    {
        TestSessionEvent sessionStartEvent = new(
            SessionEventTypes.TestSessionStart,
            testSessionContext.SessionUid.Value,
            _executionId);

        await _dotnetTestConnection.SendMessageAsync(sessionStartEvent).ConfigureAwait(false);

        await _progressGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        _sessionStarted = true;
        if (_pendingProgress is not { } pending)
        {
            _progressGate.Release();
            return;
        }

        _pendingProgress = null;

        // The started exchange must not be canceled (that would poison the pipe), but the lifecycle must not hang on a
        // peer that withholds the reply after the run is canceled. The flush therefore owns the gate until its reply
        // arrives, which keeps later snapshots ordered after it, while this callback only waits for it until cancellation.
        _startupFlush = FlushAndReleaseGateAsync(pending);
        await _startupFlush.WaitAsync(testSessionContext.CancellationToken).ConfigureAwait(false);
    }

    public async Task OnTestSessionFinishingAsync(ITestSessionContext testSessionContext)
    {
        // Surface a failure of a startup flush whose wait was abandoned on cancellation; one still pending is left to
        // the bounded teardown rather than awaited here.
        if (_startupFlush is { IsCompleted: true } startupFlush)
        {
            await startupFlush.ConfigureAwait(false);
        }

        TestSessionEvent sessionEndEvent = new(
            SessionEventTypes.TestSessionEnd,
            testSessionContext.SessionUid.Value,
            _executionId);

        await _dotnetTestConnection.SendMessageAsync(sessionEndEvent).ConfigureAwait(false);
    }

    private async Task FlushAndReleaseGateAsync(TestProgressSnapshot pending)
    {
        try
        {
            await _dotnetTestConnection.SendTestProgressAsync(pending).ConfigureAwait(false);
        }
        finally
        {
            _progressGate.Release();
        }
    }
}
