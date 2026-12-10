// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.IPC;
using Microsoft.Testing.Platform.IPC.Models;
using Microsoft.Testing.Platform.IPC.Serializers;
using Microsoft.Testing.Platform.Messages;

namespace Microsoft.Testing.Platform;

internal sealed partial class DotnetTestConnection
{
    [UnsupportedOSPlatform("browser")]
    [UnsupportedOSPlatform("wasi")]
    internal static async Task SendFileArtifactsToPipeAsync(
        string pipeName,
        FileArtifactMessages message,
        IEnvironment environment,
        CancellationToken cancellationToken)
    {
        // The activated host owns the SDK handshake; replay its envelopes without announcing the controller's runtime.
        using var client = new NamedPipeClient(pipeName, environment);
        client.RegisterAllSerializers();
        await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
        await client.RequestReplyAsync<FileArtifactMessages, VoidResponse>(message, cancellationToken).ConfigureAwait(false);
    }

    internal async Task SendDisplayMessageAsync(DisplayMessage message, CancellationToken cancellationToken)
    {
        IClient transportClient = _transportClient
            ?? throw new InvalidOperationException("The dotnet test transport client is not connected.");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            _cancellationTokenSource.CancellationToken, cancellationToken);
        await transportClient.RequestReplyAsync<DisplayMessage, VoidResponse>(message, cancellation.Token).ConfigureAwait(false);
    }

    // Progress is advisory, so it is never started once the run is canceled. A started request is bounded by the
    // transport-lifetime budget instead of the run token: interrupting an in-flight reply would invalidate the shared
    // pipe that the session end, results and artifacts still need.
    internal async Task SendTestProgressAsync(TestProgressSnapshot snapshot)
    {
        IClient transportClient = _transportClient
            ?? throw new InvalidOperationException("The dotnet test transport client is not connected.");

        if (!IsTestProgressSupported || _cancellationTokenSource.CancellationToken.IsCancellationRequested)
        {
            return;
        }

        using CancellationTokenSource transportLifetime = new(ShutdownTimeouts.DefaultControllerFinalization);
        await transportClient.RequestReplyAsync<TestProgressSnapshot, VoidResponse>(snapshot, transportLifetime.Token).ConfigureAwait(false);
    }

    public async Task SendMessageAsync(IRequest message)
    {
        IClient transportClient = _transportClient
            ?? throw new InvalidOperationException("The dotnet test transport client is not connected.");

        switch (message)
        {
            case DiscoveredTestMessages discoveredTestMessages:
                await transportClient.RequestReplyAsync<DiscoveredTestMessages, VoidResponse>(discoveredTestMessages, _cancellationTokenSource.CancellationToken).ConfigureAwait(false);
                break;

            case TestResultMessages testResultMessages:
                await transportClient.RequestReplyAsync<TestResultMessages, VoidResponse>(testResultMessages, _cancellationTokenSource.CancellationToken).ConfigureAwait(false);
                break;

            case TestInProgressMessages testInProgressMessages when _isTestInProgressSupported:
                await transportClient.RequestReplyAsync<TestInProgressMessages, VoidResponse>(testInProgressMessages, _cancellationTokenSource.CancellationToken).ConfigureAwait(false);
                break;

            case FileArtifactMessages fileArtifactMessages:
                if (!IsCoverageSummarySupported && fileArtifactMessages.FileArtifacts.Any(artifact => artifact.CoverageSummary is not null))
                {
                    fileArtifactMessages = fileArtifactMessages with
                    {
                        FileArtifacts = [.. fileArtifactMessages.FileArtifacts.Select(artifact => artifact with { CoverageSummary = null })],
                    };
                }

                await transportClient.RequestReplyAsync<FileArtifactMessages, VoidResponse>(fileArtifactMessages, _cancellationTokenSource.CancellationToken).ConfigureAwait(false);
                break;

            case CoverageSummaryMessages coverageSummaryMessages when IsCoverageSummarySupported:
                await transportClient.RequestReplyAsync<CoverageSummaryMessages, VoidResponse>(coverageSummaryMessages, _cancellationTokenSource.CancellationToken).ConfigureAwait(false);
                break;

            case TestSessionEvent testSessionEvent:
                await transportClient.RequestReplyAsync<TestSessionEvent, VoidResponse>(testSessionEvent, _cancellationTokenSource.CancellationToken).ConfigureAwait(false);
                break;

            case AzureDevOpsLogMessage azureDevOpsLogMessage:
                await transportClient.RequestReplyAsync<AzureDevOpsLogMessage, VoidResponse>(azureDevOpsLogMessage, _cancellationTokenSource.CancellationToken).ConfigureAwait(false);
                break;

            case DisplayMessage displayMessage:
                await transportClient.RequestReplyAsync<DisplayMessage, VoidResponse>(displayMessage, _cancellationTokenSource.CancellationToken).ConfigureAwait(false);
                break;
        }
    }
}
