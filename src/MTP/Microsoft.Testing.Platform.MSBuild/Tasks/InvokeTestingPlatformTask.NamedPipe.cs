// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Build.Framework;
using Microsoft.Testing.Extensions.MSBuild.Serializers;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.IPC;
using Microsoft.Testing.Platform.IPC.Models;
using Microsoft.Testing.Platform.IPC.Serializers;

namespace Microsoft.Testing.Platform.MSBuild;

public partial class InvokeTestingPlatformTask
{
    /// <inheritdoc />
    protected override void ProcessStarted()
        => _connectionLoopTask = new SystemTask().Run(
            async () =>
            {
                try
                {
                    while (!_waitForConnections.IsCancellationRequested)
                    {
                        // Pass the connection loop's token (rather than CancellationToken.None) so connected servers stop
                        // their read loops when the task completes, and Dispose() on .NET Framework can close the pipe
                        // right away instead of waiting for the in-flight read.
                        NamedPipeServer pipeServer = new(_pipeNameDescription, HandleRequestAsync, new SystemEnvironment(), new MSBuildLogger(), new SystemTask(), maxNumberOfServerInstances: 100, _waitForConnections.Token);
                        try
                        {
                            pipeServer.RegisterSerializer(new ModuleInfoRequestSerializer(), typeof(ModuleInfoRequest));
                            pipeServer.RegisterSerializer(new VoidResponseSerializer(), typeof(VoidResponse));
                            pipeServer.RegisterSerializer(new FailedTestInfoRequestSerializer(), typeof(FailedTestInfoRequest));
                            pipeServer.RegisterSerializer(new RunSummaryInfoRequestSerializer(), typeof(RunSummaryInfoRequest));
                            // Stryker disable once Boolean: SystemTask.Run starts the connection loop on the thread pool without a synchronization context.
                            await pipeServer.WaitConnectionAsync(_waitForConnections.Token).ConfigureAwait(false);
                            _connections.Add(pipeServer);
                            Log.LogMessage(MessageImportance.Low, $"Client connected to '{_pipeNameDescription.Name}'");
                        }
                        finally
                        {
                            // Connected servers are tracked in _connections and disposed by Dispose(). A server that
                            // never got a client (cancelled at the end of the run or failed while waiting) is not, so
                            // dispose it here instead of leaking its pipe instance until finalization.
                            if (!pipeServer.WasConnected)
                            {
#if NET
                                // Stryker disable once Boolean: The connection loop runs on the thread pool without a synchronization context.
                                await pipeServer.DisposeAsync().ConfigureAwait(false);
#else
                                pipeServer.Dispose();
#endif
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (_waitForConnections.IsCancellationRequested)
                {
                    // Do nothing we're canceling
                }
                catch (Exception ex)
                {
                    // Losing the connection loop means module info, failure details and the run summary may never
                    // arrive; Execute() turns this into a failed task instead of trusting the child's exit code.
                    ReportInfrastructureError(ex, includeStackTrace: true);
                }
            },
            CancellationToken.None);
}
