// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.IPC;
using Microsoft.Testing.Platform.IPC.Models;
using Microsoft.Testing.Platform.IPC.Serializers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Platform.Hosts;

internal sealed partial class TestHostControllersTestHost
{
    private SessionFileArtifact[] _controllerSummaryArtifacts = [];

    private NamedPipeServer CreateTestHostControllerIpc(
        IReadOnlyList<string>? authorizedSecurityIdentities,
        CancellationToken cancellationToken)
    {
        NamedPipeServer testHostControllerIpc = new(
            $"MONITORTOHOST_{Guid.NewGuid():N}",
            HandleRequestAsync,
            _environment,
            _loggerFactory.CreateLogger<NamedPipeServer>(),
            ServiceProvider.GetTask(),
            authorizedSecurityIdentities,
            cancellationToken);
        testHostControllerIpc.RegisterAllSerializers();
        testHostControllerIpc.RegisterSerializer(new TestHostControllerProgressRequestSerializer(), typeof(TestHostControllerProgressRequest));
        return testHostControllerIpc;
    }

    private Task<IResponse> HandleRequestAsync(IRequest request)
    {
        try
        {
            switch (request)
            {
                case TestHostCompletedRequest testHostCompletedRequest:
                    _controllerSummaryArtifacts = testHostCompletedRequest.SummaryArtifacts;
                    _testHostCompletedReceived = true;
                    _testHostExitCodeReceived = testHostCompletedRequest.ExitCode;
                    _testHostUnfilteredExitCodeReceived = testHostCompletedRequest.UnfilteredExitCode;
                    return Task.FromResult<IResponse>(VoidResponse.CachedInstance);

                case TestHostProcessPIDRequest testHostProcessPIDRequest:
                    _testHostPID = testHostProcessPIDRequest.PID;
                    _waitForPid.Set();
                    return Task.FromResult<IResponse>(VoidResponse.CachedInstance);

                case TestHostControllerProgressRequest progressRequest:
#pragma warning disable TPEXP // The controller relays the experimental progress snapshot internally.
                    if (ServiceProvider.GetOutputDevice() is ProxyOutputDevice { OriginalOutputDevice: TerminalOutputDevice terminalOutputDevice })
                    {
                        terminalOutputDevice.ReportProgramProgress(new TestProgressMessage(
                            progressRequest.SessionUid,
                            progressRequest.CompletedUnits,
                            progressRequest.TotalUnits,
                            progressRequest.IsPlanSealed));
                    }
#pragma warning restore TPEXP

                    return Task.FromResult<IResponse>(VoidResponse.CachedInstance);

                default:
                    throw new NotSupportedException($"Request '{request}' not supported");
            }
        }
        catch (Exception ex)
        {
            _environment.FailFast($"[TestHostControllersTestHost] Unhandled exception:\n{ex}", ex);
            throw;
        }
    }
}
