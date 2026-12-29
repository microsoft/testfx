// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Logging;

using Moq;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class LinkedNamedPipeServerLoopTests(TestContext testContext)
{
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public async Task Server_TransportFailureAfterShutdownRequest_ExitsWithoutFailingFastAsync(int exceptionKind)
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            var logger = new Mock<ILogger>();
            LinkedNamedPipeLifecycleTests.PipePair? pair = null;
            await using (pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ =>
                {
                    pair!.CancelServer();
                    Exception failure = exceptionKind switch
                    {
                        0 => new IOException("The transport closed during shutdown."),
                        1 => new ObjectDisposedException("pipe"),
                        2 => new OperationCanceledException("Canceled by another token.", new CancellationToken(canceled: true)),
                        _ => throw new ArgumentOutOfRangeException(nameof(exceptionKind)),
                    };
                    return Task.FromException(failure);
                },
                testContext.CancellationToken,
                logger.Object))
            {
                await pair.ConnectAsync();
                Task<object?> request = pair.RequestAsync(pair.CreateRequest("shutdown"), pair.Token);

                Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));
                pair.AssertNoProcessTermination();
                Assert.IsEmpty(logger.Invocations.Where(invocation => invocation.Arguments.Count > 0 && invocation.Arguments[0] is LogLevel.Error));

                pair.Client.Dispose();
                await Assert.ThrowsAsync<Exception>(() => request);
            }
        }
    }

    [TestMethod]
    public async Task Server_ReplyWriteFailure_LogsTheClosedTransportAndExitsTheLoopAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            var logger = new Mock<ILogger>();
            var loggingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            logger.Setup(x => x.LogAsync(LogLevel.Debug, It.Is<string>(message => message.Contains("closed while writing reply")), It.IsAny<Exception?>(), It.IsAny<Func<string, Exception?, string>>()))
                .Callback(() => loggingStarted.TrySetResult())
                .Returns(Task.CompletedTask);
            LinkedNamedPipeLifecycleTests.PipePair? pair = null;
            await using (pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ =>
                {
                    pair!.DisconnectServerStream();
                    return Task.CompletedTask;
                },
                testContext.CancellationToken,
                logger.Object))
            {
                await pair.ConnectAsync();
                Task<object?> request = pair.RequestAsync(pair.CreateRequest("closed-before-reply"), pair.Token);

                await loggingStarted.Task.WaitAsync(pair.Token);
                Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));
                await Assert.ThrowsAsync<Exception>(() => request);

                Assert.AreSequenceEqual(
                    new[]
                    {
                        $"Waiting for connection for the pipe name {pair.PipeName}",
                        $"Client connected to {pair.PipeName}",
                        $"Pipe '{pair.PipeName}' closed while writing reply; exiting server loop.",
                    },
                    logger.Invocations.Where(invocation => invocation.Method.Name == nameof(ILogger.LogAsync)
                        && invocation.Arguments[0] is LogLevel.Debug).Select(invocation => (string)invocation.Arguments[1]).ToArray());
                pair.AssertNoProcessTermination();
            }
        }
    }

    [TestMethod]
    public async Task Server_ReplyWriteFailure_RemainsGracefulWhenLoggingFailsAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            var logger = new Mock<ILogger>();
            logger.Setup(x => x.LogAsync(LogLevel.Debug, It.Is<string>(message => message.Contains("closed while writing reply")), It.IsAny<Exception?>(), It.IsAny<Func<string, Exception?, string>>()))
                .ThrowsAsync(new InvalidOperationException("The logging provider failed."));
            LinkedNamedPipeLifecycleTests.PipePair? pair = null;
            await using (pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ =>
                {
                    pair!.DisconnectServerStream();
                    return Task.CompletedTask;
                },
                testContext.CancellationToken,
                logger.Object))
            {
                await pair.ConnectAsync();
                Task<object?> request = pair.RequestAsync(pair.CreateRequest("logging-failure"), pair.Token);

                Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));
                await Assert.ThrowsAsync<Exception>(() => request);
                logger.Verify(x => x.LogAsync(LogLevel.Debug, It.Is<string>(message => message.Contains("closed while writing reply")), It.IsAny<Exception?>(), It.IsAny<Func<string, Exception?, string>>()), Times.AtLeastOnce());
                pair.AssertNoProcessTermination();
            }
        }
    }
}
