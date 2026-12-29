// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

extern alias ExtensionsMSBuild;

using System.Runtime.InteropServices;

using Microsoft.Testing.Extensions.MSBuild;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;

using Moq;

using ModuleInfoRequest = ExtensionsMSBuild::Microsoft.Testing.Extensions.MSBuild.Serializers.ModuleInfoRequest;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class MSBuildModuleInfoContinuationTests
{
    [TestMethod]
    public async Task BeforeRunAsync_WhenConnectCompletesSynchronously_DoesNotPostAfterModuleInfoReply()
    {
        IConfiguration configuration = Mock.Of<IConfiguration>(x => x["platformOptions:resultDirectory"] == "results");
        TestLifecycle lifecycle = new(configuration);
        TaskCompletionSource reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RecordingSynchronizationContext context = new();
        bool connected = false;
        List<ModuleInfoRequest> requests = [];

        Task sending = context.Start(() => lifecycle.SendModuleInfoAsync(
            _ =>
            {
                connected = true;
                return Task.CompletedTask;
            },
            (request, token) =>
            {
                Assert.IsTrue(connected);
                requests.Add(request);
                return reply.Task.WaitAsync(token);
            }));
        bool wasPendingBeforeAcknowledgement = !sending.IsCompleted;
        reply.SetResult();
        await sending;

        Assert.IsTrue(wasPendingBeforeAcknowledgement);
        Assert.AreEqual(
            new ModuleInfoRequest(RuntimeInformation.FrameworkDescription, RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(), "results"),
            Assert.ContainsSingle(requests));
        Assert.AreEqual(0, context.PostCount);
    }

    private sealed class TestLifecycle(IConfiguration configuration)
        : MSBuildLifecycleCallbacksBase(configuration, Mock.Of<ICommandLineOptions>())
    {
        public Task SendModuleInfoAsync(Func<CancellationToken, Task> connect, Func<ModuleInfoRequest, CancellationToken, Task> send)
            => ConnectAndSendModuleInfoAsync(connect, send, CancellationToken.None);
    }
}
