// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

extern alias PlatformMSBuild;

using System.IO.Pipes;
using System.Reflection;

using Microsoft.Testing.Platform.Logging;

using Moq;

using PlatformSystemTask = PlatformMSBuild::Microsoft.Testing.Platform.Helpers.SystemTask;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class LinkedSharedHelperMutationTests(TestContext testContext)
{
    [TestMethod]
    public void TimeSpanParser_DistinguishesMillisecondsFromMinutes()
    {
        foreach (Type parser in LinkedPlatformHelpersTests.GetLinkedTypes("Helpers.TimeSpanParser"))
        {
            var parse = (Func<string?, TimeSpan>)parser.GetMethod("ParseRequireSuffix")!
                .CreateDelegate(typeof(Func<string?, TimeSpan>));
            Assert.AreEqual(TimeSpan.FromMilliseconds(2), parse("2ms"), parser.Assembly.GetName().Name);
            Assert.AreEqual(TimeSpan.FromMilliseconds(2), parse("2mil"), parser.Assembly.GetName().Name);
            Assert.AreEqual(TimeSpan.FromMinutes(2), parse("2min"), parser.Assembly.GetName().Name);
        }
    }

    [TestMethod]
    public async Task SystemTask_RunLongRunning_WithCanceledTokenDoesNotInvokeCallbackAsync()
    {
        int calls = 0;
        await new PlatformSystemTask().RunLongRunning(
            () =>
            {
                Interlocked.Increment(ref calls);
                return Task.CompletedTask;
            },
            "Canceled platform worker",
            new CancellationToken(canceled: true)).WaitAsync(TimeSpan.FromSeconds(10), testContext.CancellationToken);
        Assert.AreEqual(0, calls);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux | OperatingSystems.OSX)]
    public void NamedPipeServer_GetPipeName_RejectsAnOverlongUnixSocketPath()
    {
        string friendlyName = new('a', 104);
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            var getPipeName = (Func<string, object>)server.GetMethod("GetPipeName")!.CreateDelegate(typeof(Func<string, object>));
            InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => getPipeName(friendlyName));
            Assert.Contains(friendlyName, error.Message);
        }
    }

    [TestMethod]
    public void PlatformResources_UsesTheExpectedResourceBaseName()
    {
        const string BaseName = "Microsoft.Testing.Platform.Resources.PlatformResources";
        foreach (Type resources in LinkedPlatformHelpersTests.GetLinkedTypes("Resources.PlatformResources"))
        {
            const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
            var resourceManager = (System.Resources.ResourceManager)resources.GetProperty("ResourceManager", Flags)!.GetValue(null)!;
            Assert.AreEqual(BaseName, resourceManager.BaseName, resources.Assembly.GetName().Name);
        }
    }

    [TestMethod]
    public async Task NamedPipeServer_DisposeAsyncTimeoutLogsAndThrowsAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            var logger = new Mock<ILogger>();
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => throw new AssertFailedException("No request should be dispatched."),
                testContext.CancellationToken,
                logger.Object);
            var stream = (NamedPipeServerStream)server
                .GetField("_namedPipeServerStream", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(pair.Server)!;
            server.GetProperty("WasConnected")!.SetValue(pair.Server, true);
            server.GetField("_loopTask", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(pair.Server, Task.FromException(new TimeoutException("Simulated loop timeout.")));

            try
            {
                // DisposeAsync reads the message through PlatformResources, which uses CurrentUICulture.
                CultureInfo savedUiCulture = CultureInfo.CurrentUICulture;
                InvalidOperationException error;
                try
                {
                    CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
                    error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                        async () => await ((IAsyncDisposable)pair.Server).DisposeAsync());
                }
                finally
                {
                    CultureInfo.CurrentUICulture = savedUiCulture;
                }

                Assert.AreEqual("Method 'InternalLoopAsync' did not exit successfully", error.Message);

                IInvocation[] errors = logger.Invocations
                    .Where(invocation => invocation.Method.Name == nameof(ILogger.LogAsync)
                        && invocation.Arguments[0] is LogLevel.Error)
                    .ToArray();
                Assert.HasCount(1, errors);
                Assert.Contains($"NamedPipeServer.DisposeAsync: 'InternalLoopAsync' for pipe '{pair.PipeName}'", (string)errors[0].Arguments[1]!);
                Assert.Contains("did not complete within", (string)errors[0].Arguments[1]!);
            }
            finally
            {
                pair.CancelServer();
                pair.Client.Dispose();
                await pair.DisposeAsync();
                stream.Dispose();
                server.GetMethod("DisposeBuffers", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(pair.Server, null);
            }
        }
    }
}
