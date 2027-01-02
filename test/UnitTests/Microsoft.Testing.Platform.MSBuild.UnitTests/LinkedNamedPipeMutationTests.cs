// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.IO.Pipes;
using System.Net.Sockets;

using Microsoft.Testing.Platform.Logging;

using Moq;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class LinkedNamedPipeMutationTests(TestContext testContext)
{
    private const string DisposalTimeoutChildEnvironmentVariable = "TESTFX_LINKED_PIPE_TIMEOUT_CHILD";
    private const string DisconnectLoopChildEnvironmentVariable = "TESTFX_LINKED_PIPE_DISCONNECT_CHILD";
    private const string ChildResultsDirectoryEnvironmentVariable = "TESTFX_LINKED_PIPE_CHILD_RESULTS_DIRECTORY";
    private const string UnprivilegedPeerUser = "nobody";
    private const int UnreachableSocketExitCode = 3;

    // Slightly below the server's one-second logging bound so timer granularity cannot fail a legitimate expiry.
    private static readonly TimeSpan MinimumLoggingBound = TimeSpan.FromMilliseconds(900);

    [TestMethod]
    public async Task Server_DisposeAsyncWaitsForTheInFlightRequestAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            TaskCompletionSource callbackStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource releaseCallback = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ =>
                {
                    callbackStarted.SetResult();
                    return releaseCallback.Task;
                },
                testContext.CancellationToken);

            await pair.ConnectAsync();
            Task<object?> request = pair.RequestAsync(pair.CreateRequest("dispose"), pair.Token);
            try
            {
                await callbackStarted.Task.WaitAsync(pair.Token);
            }
            catch
            {
                // Without the release, disposing the pair waits for the blocked callback until the server's hang timeout.
                releaseCallback.TrySetResult();
                throw;
            }

            Task dispose = ((IAsyncDisposable)pair.Server).DisposeAsync().AsTask();
            try
            {
                Assert.IsFalse(dispose.IsCompleted);

                releaseCallback.SetResult();
                Assert.AreSame(pair.Response, await request.WaitAsync(pair.Token));
                pair.Client.Dispose();
                await dispose.WaitAsync(pair.Token);
            }
            finally
            {
                releaseCallback.TrySetResult();
                pair.Client.Dispose();
                await dispose.WaitAsync(pair.Token);
                if (!request.IsCompleted)
                {
                    await request.WaitAsync(pair.Token);
                }
            }

            pair.AssertNoProcessTermination();
        }
    }

    [TestMethod]
    public async Task ClientAndServerDisposalReleasesOwnedResourcesAsync()
    {
        foreach (Type client in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeClient"))
        {
            var endpoint = (IDisposable)Activator.CreateInstance(client, $"unused-{Guid.NewGuid():N}")!;
            var gate = (SemaphoreSlim)client.GetField("_lock", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(endpoint)!;

            endpoint.Dispose();

            Assert.ThrowsExactly<ObjectDisposedException>(() => gate.Wait(0, testContext.CancellationToken));
            AssertBuffersDisposed(endpoint);
            endpoint.Dispose();
        }

        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            await using var synchronousPair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => throw new AssertFailedException("No request should be dispatched."),
                testContext.CancellationToken);
            synchronousPair.Server.Dispose();
            AssertBuffersDisposed(synchronousPair.Server);

            await using var asynchronousPair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => throw new AssertFailedException("No request should be dispatched."),
                testContext.CancellationToken);
            await ((IAsyncDisposable)asynchronousPair.Server).DisposeAsync();
            AssertBuffersDisposed(asynchronousPair.Server);
        }
    }

    [TestMethod]
    public async Task Server_WaitForDisconnectReturnsFalseWhenConnectedWithoutLoopTaskAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => throw new AssertFailedException("No request should be dispatched."),
                testContext.CancellationToken);
            server.GetProperty("WasConnected")!.SetValue(pair.Server, true);

            Assert.IsFalse(await pair.WaitForDisconnectAsync(TimeSpan.Zero));
        }
    }

    [TestMethod]
    [ResourceLock(WellKnownResources.EnvironmentVariables, Mode = ResourceAccessMode.Read)]
    public async Task Server_DisconnectReturnsFromTheReadLoopInAChildProcessAsync()
    {
        if (Environment.GetEnvironmentVariable(DisconnectLoopChildEnvironmentVariable) == "1")
        {
            await RunDisconnectLoopChildAsync();
            return;
        }

        ProcessStartInfo startInfo = CreateTestRunnerStartInfo(nameof(Server_DisconnectReturnsFromTheReadLoopInAChildProcessAsync));
        startInfo.Environment[DisconnectLoopChildEnvironmentVariable] = "1";

        (int exitCode, string output) = await RunChildProcessAsync(startInfo);

        Assert.AreEqual(0, exitCode, output);
        Assert.Contains("  total: 1", output);
        Assert.Contains("  succeeded: 1", output);
    }

    [TestMethod]
    public async Task WaitForDisconnectAsync_PropagatesLoopFailureAsync()
    {
        InvalidOperationException logFailure = new("The error logger failed.");
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            var logger = new Mock<ILogger>();
            logger.Setup(x => x.LogAsync(
                    LogLevel.Error,
                    It.IsAny<string>(),
                    It.IsAny<Exception?>(),
                    It.IsAny<Func<string, Exception?, string>>()))
                .ThrowsAsync(logFailure);

            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => Task.FromException(new InvalidOperationException("The callback failed.")),
                testContext.CancellationToken,
                logger.Object,
                exitProcessOnConnectionLoss: false);

            await pair.ConnectAsync();
            Task<object?> request = pair.RequestAsync(pair.CreateRequest("loop-failure"), pair.Token);

            InvalidOperationException observed = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));
            Assert.AreSame(logFailure, observed);

            pair.DisconnectServerStream();
            pair.Client.Dispose();
            await Assert.ThrowsAsync<Exception>(() => request);
            AggregateException disposeFailure = Assert.ThrowsExactly<AggregateException>(() => pair.Server.Dispose());
            Assert.AreSame(logFailure, disposeFailure.InnerException);
            pair.AssertNoProcessTermination();
        }
    }

    [TestMethod]
    public async Task Server_CallbackFailureReportsTheErrorMessageAsync()
    {
        InvalidOperationException callbackFailure = new("The callback failed.");
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => Task.FromException(callbackFailure),
                testContext.CancellationToken);

            await pair.ConnectAsync();
            Task<object?> request = pair.RequestAsync(pair.CreateRequest("callback-failure"), pair.Token);

            Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));
            pair.AssertFailFast(callbackFailure);

            var environment = (Mock?)typeof(LinkedNamedPipeLifecycleTests.PipePair)
                .GetField("_mockEnvironment", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(pair);
            if (environment is not null)
            {
                IInvocation failFast = Assert.ContainsSingle(
                    environment.Invocations.Where(invocation => invocation.Method.Name == "FailFast"));
                Assert.StartsWith("[NamedPipeServer] Unhandled exception:", (string)failFast.Arguments[0]!);
            }

            pair.Client.Dispose();
            await Assert.ThrowsAsync<Exception>(() => request);
        }
    }

    [TestMethod]
    public async Task Server_ReplyFailureWaitsForBestEffortLoggingAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            TaskCompletionSource loggingStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource releaseLogging = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var logger = new Mock<ILogger>();
            logger.Setup(x => x.LogAsync(
                    LogLevel.Debug,
                    It.Is<string>(message => message.Contains("closed while writing reply", StringComparison.Ordinal)),
                    It.IsAny<Exception?>(),
                    It.IsAny<Func<string, Exception?, string>>()))
                .Returns(() =>
                {
                    loggingStarted.SetResult();
                    return releaseLogging.Task;
                });

            LinkedNamedPipeLifecycleTests.PipePair? pair = null;
            await using (pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ =>
                {
                    DisposeClientStream(pair!.Client);
                    return Task.CompletedTask;
                },
                testContext.CancellationToken,
                logger.Object))
            {
                try
                {
                    await pair.ConnectAsync();

                    // Taken before the request so it precedes the server's one-second logging delay, which starts once the
                    // logging worker is queued; a late-scheduled worker therefore cannot make a legitimate exit look early.
                    long requestSentAt = Stopwatch.GetTimestamp();
                    Task<object?> request = pair.RequestAsync(pair.CreateRequest("logging"), pair.Token);
                    await loggingStarted.Task.WaitAsync(pair.Token);

                    // The server bounds best-effort logging to one second, so an early disconnect is only a fault when it is
                    // observed before that bound could have elapsed; a delayed observer under load legitimately sees the loop exit.
                    bool disconnectedWhileLogging = await pair.WaitForDisconnectAsync(TimeSpan.Zero);
                    TimeSpan observedAfter = Stopwatch.GetElapsedTime(requestSentAt);
                    if (disconnectedWhileLogging)
                    {
                        Assert.IsGreaterThanOrEqualTo(MinimumLoggingBound, observedAfter, "The reply-failure path stopped waiting for its best-effort log before the one-second bound.");
                    }

                    releaseLogging.SetResult();
                    Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));
                    await Assert.ThrowsAsync<Exception>(() => request);
                    pair.AssertNoProcessTermination();
                }
                finally
                {
                    releaseLogging.TrySetResult();
                }
            }
        }
    }

    [TestMethod]
    public async Task Server_WaitConnectionDoesNotScheduleTheLoopAfterDisposalAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => throw new AssertFailedException("No request should be dispatched."),
                testContext.CancellationToken);
            FieldInfo disposedField = server.GetField("_disposed", BindingFlags.Instance | BindingFlags.NonPublic)!;
            FieldInfo streamField = server.GetField("_namedPipeServerStream", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var stream = (NamedPipeServerStream)streamField.GetValue(pair.Server)!;
            var waitForConnection = (Task)server.GetMethod("WaitConnectionAsync")!.Invoke(pair.Server, [pair.Token])!;
            disposedField.SetValue(pair.Server, true);
            var connect = (Task)pair.Client.GetType().GetMethod("ConnectAsync")!.Invoke(pair.Client, [pair.Token])!;

            try
            {
                await connect.WaitAsync(pair.Token);
                await waitForConnection.WaitAsync(pair.Token);
                Assert.IsFalse(pair.WasConnected);
                pair.AssertNoProcessTermination();
            }
            finally
            {
                pair.CancelServer();
                pair.Client.Dispose();
                stream.Dispose();
                var loopTask = (Task?)server.GetField("_loopTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pair.Server);
                if (loopTask is not null)
                {
                    await loopTask.WaitAsync(pair.Token);
                }
            }
        }
    }

    [TestMethod]
    public async Task Server_DisposalClosesTheUnconnectedListenerAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => throw new AssertFailedException("No request should be dispatched."),
                testContext.CancellationToken);
            FieldInfo streamField = server.GetField("_namedPipeServerStream", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var stream = (NamedPipeServerStream)streamField.GetValue(pair.Server)!;

            pair.Server.Dispose();

            await Assert.ThrowsExactlyAsync<ObjectDisposedException>(
                () => stream.WaitForConnectionAsync(CancellationToken.None));
        }
    }

    [TestMethod]
    public async Task Client_RequestAfterServerDisconnectExitsAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => Task.CompletedTask,
                testContext.CancellationToken,
                exitProcessOnConnectionLoss: true);

            await pair.ConnectAsync();
            pair.DisconnectServerStream();
            Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));

            // Depending on the pipe implementation, the write fails or the response read reaches EOF.
            Exception error = await Assert.ThrowsAsync<Exception>(
                () => pair.RequestAsync(pair.CreateRequest("write-after-disconnect"), pair.Token));
            if (error.GetType() == typeof(InvalidOperationException))
            {
                Assert.AreEqual($"Pipe '{pair.PipeName}' was closed by the server before a response was received.", error.Message);
            }
            else
            {
                Assert.AreEqual(typeof(IOException), error.GetType(), error.ToString());
            }

            AssertClientExit(pair);
        }
    }

    [TestMethod]
    public async Task ReadNextMessage_PropagatesSerializerSocketExceptionAfterCompleteFrameAsync()
    {
        IOException serializerFailure = new("The serializer failed after a complete frame.", new SocketException((int)SocketError.ConnectionReset));
        foreach (Type client in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeClient"))
        {
            Type serializerInterface = client.Assembly.GetType("Microsoft.Testing.Platform.IPC.INamedPipeSerializer", throwOnError: true)!;
            var serializer = (ThrowingSerializerProxy)DispatchProxy.Create(serializerInterface, typeof(ThrowingSerializerProxy));
            serializer.SerializerId = 317;
            serializer.DeserializationException = serializerFailure;

            object endpoint = Activator.CreateInstance(client, $"unused-{Guid.NewGuid():N}")!;
            using var disposableEndpoint = (IDisposable)endpoint;
            using var frame = new MemoryStream();
            client.GetMethod("RegisterSerializer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
                .Invoke(endpoint, [serializer, typeof(object)]);
            frame.Write(BitConverter.GetBytes(sizeof(int)));
            frame.Write(BitConverter.GetBytes(serializer.SerializerId));
            frame.Position = 0;

            MethodInfo readMessage = client.GetMethod(
                "ReadNextMessageAsync",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                [typeof(Stream), typeof(CancellationToken), typeof(int)],
                modifiers: null)!;
            var read = (Task<object?>)readMessage.Invoke(endpoint, [frame, testContext.CancellationToken, int.MaxValue])!;

            IOException observed = await Assert.ThrowsExactlyAsync<IOException>(() => read);
            Assert.AreSame(serializerFailure, observed);
        }
    }

    [TestMethod]
    public async Task ReadNextMessage_AfterWrite_DeserializesOnlyTheIncomingPayloadAsync()
    {
        byte[] outgoingPayload = Enumerable.Repeat((byte)0xAB, 64).ToArray();
        byte[] incomingPayload = [1, 2];
        foreach (Type client in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeClient"))
        {
            Type serializerInterface = client.Assembly.GetType("Microsoft.Testing.Platform.IPC.INamedPipeSerializer", throwOnError: true)!;
            var serializer = (PayloadCapturingSerializerProxy)DispatchProxy.Create(serializerInterface, typeof(PayloadCapturingSerializerProxy));
            serializer.SerializerId = 318;
            serializer.OutgoingPayload = outgoingPayload;

            object endpoint = Activator.CreateInstance(client, $"unused-{Guid.NewGuid():N}")!;
            using var disposableEndpoint = (IDisposable)endpoint;
            client.GetMethod("RegisterSerializer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
                .Invoke(endpoint, [serializer, typeof(object)]);

            MethodInfo writeMessage = client.GetMethod(
                "WriteMessageAsync",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                [typeof(Stream), serializerInterface, typeof(object), typeof(CancellationToken), typeof(bool)],
                modifiers: null)!;
            using var sink = new MemoryStream();
            await (Task)writeMessage.Invoke(endpoint, [sink, serializer, new object(), testContext.CancellationToken, false])!;
            Assert.AreEqual((2 * sizeof(int)) + outgoingPayload.Length, sink.Length);

            using var frame = new MemoryStream();
            frame.Write(BitConverter.GetBytes(sizeof(int) + incomingPayload.Length));
            frame.Write(BitConverter.GetBytes(serializer.SerializerId));
            frame.Write(incomingPayload);
            frame.Position = 0;

            MethodInfo readMessage = client.GetMethod(
                "ReadNextMessageAsync",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                [typeof(Stream), typeof(CancellationToken), typeof(int)],
                modifiers: null)!;
            object? received = await (Task<object?>)readMessage.Invoke(endpoint, [frame, testContext.CancellationToken, int.MaxValue])!;

            Assert.AreSequenceEqual(incomingPayload, (byte[])received!, client.Assembly.GetName().Name);
        }
    }

    [TestMethod]
    public async Task Server_DisposeAsyncClosesTheUnconnectedListenerAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => throw new AssertFailedException("No request should be dispatched."),
                testContext.CancellationToken);
            var stream = (NamedPipeServerStream)server
                .GetField("_namedPipeServerStream", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(pair.Server)!;

            await ((IAsyncDisposable)pair.Server).DisposeAsync();

            await Assert.ThrowsExactlyAsync<ObjectDisposedException>(
                () => stream.WaitForConnectionAsync(CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(5), testContext.CancellationToken));
        }
    }

    [TestMethod]
    public async Task Server_DisposeAsyncRacingAnAcceptedConnectionDoesNotScheduleTheLoopAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => throw new AssertFailedException("A disposed listener must not dispatch requests."),
                testContext.CancellationToken);
            object lifecycleSync = server.GetField("_lifecycleSync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(pair.Server)!;
            var stream = (NamedPipeServerStream)server
                .GetField("_namedPipeServerStream", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(pair.Server)!;
            Task? waitConnection = null;

            try
            {
                WithLifecycleLock(lifecycleSync, () =>
                {
                    waitConnection = (Task)server.GetMethod("WaitConnectionAsync")!.Invoke(pair.Server, [pair.Token])!;
                    var connect = (Task)pair.Client.GetType().GetMethod("ConnectAsync")!.Invoke(pair.Client, [pair.Token])!;
                    connect.GetAwaiter().GetResult();
                    Assert.IsTrue(SpinWait.SpinUntil(() => stream.IsConnected, TimeSpan.FromSeconds(10)));
                    ((IAsyncDisposable)pair.Server).DisposeAsync().GetAwaiter().GetResult();
                });

                await (waitConnection ?? throw new InvalidOperationException("The listener wait task was not created.")).WaitAsync(pair.Token);
                var loopTask = (Task?)server.GetField("_loopTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pair.Server);
                if (loopTask is not null)
                {
                    await loopTask.WaitAsync(pair.Token);
                }

                Assert.IsNull(loopTask);
                Assert.IsFalse(pair.WasConnected);
                pair.AssertNoProcessTermination();
            }
            finally
            {
                pair.CancelServer();
                pair.Client.Dispose();
                stream.Dispose();
                var loopTask = (Task?)server.GetField("_loopTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pair.Server);
                if (loopTask is not null)
                {
                    await loopTask.WaitAsync(pair.Token);
                }
            }
        }
    }

    [TestMethod]
    [ResourceLock(WellKnownResources.EnvironmentVariables, Mode = ResourceAccessMode.Read)]
    public async Task Server_DisposeTimeoutLogsAndThrowsAsync()
    {
        if (Environment.GetEnvironmentVariable(DisposalTimeoutChildEnvironmentVariable) == "1")
        {
            await RunDisposalTimeoutChildAsync();
            return;
        }

        ProcessStartInfo startInfo = CreateTestRunnerStartInfo(nameof(Server_DisposeTimeoutLogsAndThrowsAsync));
        startInfo.Environment[DisposalTimeoutChildEnvironmentVariable] = "1";
        startInfo.Environment["TESTINGPLATFORM_DEFAULT_HANG_TIMEOUT"] = "0s";

        (int exitCode, string output) = await RunChildProcessAsync(startInfo);

        Assert.AreEqual(0, exitCode, output);
        Assert.Contains("  total: 1", output);
        Assert.Contains("  succeeded: 1", output);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    [ResourceLock(WellKnownResources.EnvironmentVariables, Mode = ResourceAccessMode.Read)]
    public async Task Server_RejectsUnixConnectionsFromAnotherUserAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            var logger = new Mock<ILogger>();
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => throw new AssertFailedException("No request should be dispatched."),
                testContext.CancellationToken,
                logger.Object);
            UnixFileMode currentMode = File.GetUnixFileMode(pair.PipeName);
            File.SetUnixFileMode(pair.PipeName, currentMode | UnixFileMode.OtherRead | UnixFileMode.OtherWrite);
            using var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(pair.Token);
            var waitConnection = (Task)server.GetMethod("WaitConnectionAsync")!.Invoke(pair.Server, [waitCancellation.Token])!;

            try
            {
                ProcessStartInfo startInfo = CreateUnixRejectionChildStartInfo(pair.PipeName);
                int exitCode = 0;
                string output = string.Empty;
                System.ComponentModel.Win32Exception? startFailure = null;
                try
                {
                    (exitCode, output) = await RunChildProcessAsync(startInfo);
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    startFailure = ex;
                }

                if (startFailure is not null)
                {
                    Assert.Inconclusive($"Connecting as the unprivileged '{UnprivilegedPeerUser}' account requires '{startInfo.FileName}', which could not be started: {startFailure.Message}");
                }

                if (exitCode != 0 && output.Contains("sudo:", StringComparison.Ordinal))
                {
                    Assert.Inconclusive($"Connecting as the unprivileged '{UnprivilegedPeerUser}' account requires passwordless sudo: {output}");
                }

                if (exitCode == UnreachableSocketExitCode)
                {
                    Assert.Inconclusive($"The '{UnprivilegedPeerUser}' account cannot reach '{pair.PipeName}', for example inside a sandboxed temporary directory.");
                }

                Assert.AreEqual(0, exitCode, output);

                var connect = (Task)pair.Client.GetType().GetMethod("ConnectAsync")!.Invoke(pair.Client, [pair.Token])!;
                await Task.WhenAll(waitConnection, connect).WaitAsync(pair.Token);

                IInvocation[] rejectionLogs = logger.Invocations
                    .Where(invocation => invocation.Method.Name == nameof(ILogger.LogAsync)
                        && invocation.Arguments[1] is string message
                        && message.StartsWith($"Rejected a connection to pipe '{pair.PipeName}':", StringComparison.Ordinal))
                    .ToArray();
                Assert.HasCount(2, rejectionLogs);
                Assert.AreEqual(LogLevel.Warning, rejectionLogs[0].Arguments[0]);
                Assert.AreEqual(LogLevel.Debug, rejectionLogs[1].Arguments[0]);
                pair.AssertNoProcessTermination();
            }
            finally
            {
                waitCancellation.Cancel();
                pair.Client.Dispose();
                if (!waitConnection.IsCompleted)
                {
                    await Assert.ThrowsAsync<OperationCanceledException>(() => waitConnection);
                }
            }
        }
    }

    [TestMethod]
    public void CreateFrameRegexPattern_MatchesRuntimeStackTraceUnderNonInvariantCulture()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        CultureInfo originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            string stackTrace = new StackTrace(CreateCapturedException(), true).ToString();

            Type[] helpers = LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer")
                .Select(server => server.Assembly.GetType("Microsoft.Testing.Platform.Helpers.StackTraceRegexHelper"))
                .Where(helper => helper is not null)
                .Cast<Type>()
                .Distinct()
                .ToArray();
            Assert.IsNotEmpty(helpers);

            foreach (Type helper in helpers)
            {
                string pattern = (string)helper.GetMethod(
                    "CreateFrameRegexPattern",
                    BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [true])!;
                var regex = new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Multiline);
                Assert.IsTrue(regex.IsMatch(stackTrace), stackTrace);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    private async Task RunDisposalTimeoutChildAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            await AssertDisposalTimeoutAsync(server, disposeAsynchronously: false);
            await AssertDisposalTimeoutAsync(server, disposeAsynchronously: true);
        }
    }

    private async Task RunDisconnectLoopChildAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => throw new AssertFailedException("No request should be dispatched."),
                testContext.CancellationToken);
            await pair.ConnectAsync();
            pair.Client.Dispose();

            Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(2)));
        }
    }

    private async Task AssertDisposalTimeoutAsync(Type server, bool disposeAsynchronously)
    {
        var logger = new Mock<ILogger>();
        var pair = new LinkedNamedPipeLifecycleTests.PipePair(
            server,
            _ => throw new AssertFailedException("No request should be dispatched."),
            testContext.CancellationToken,
            logger.Object);
        var loopRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = (NamedPipeServerStream)server
            .GetField("_namedPipeServerStream", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(pair.Server)!;

        try
        {
            server.GetProperty("WasConnected")!.SetValue(pair.Server, true);
            server.GetField("_loopTask", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(pair.Server, loopRelease.Task);

            InvalidOperationException error;
            if (disposeAsynchronously)
            {
                error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                    async () => await ((IAsyncDisposable)pair.Server).DisposeAsync());
                AssertDisposalTimeoutLog(logger, "DisposeAsync");
            }
            else
            {
                error = Assert.ThrowsExactly<InvalidOperationException>(() => pair.Server.Dispose());
                AssertDisposalTimeoutLog(logger, "Dispose");
            }

            Assert.Contains("InternalLoopAsync", error.Message);
        }
        finally
        {
            loopRelease.TrySetResult();
            await pair.DisposeAsync();
            stream.Dispose();
            server.GetMethod("DisposeBuffers", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(pair.Server, null);
        }
    }

    private static void AssertDisposalTimeoutLog(Mock<ILogger> logger, string methodName)
    {
        IInvocation[] errors = logger.Invocations
            .Where(invocation => invocation.Arguments.Count > 1
                && Equals(invocation.Arguments[0], LogLevel.Error))
            .ToArray();
        Assert.HasCount(1, errors);
        string message = (string)errors[0].Arguments[1]!;
        Assert.StartsWith($"NamedPipeServer.{methodName}:", message);
        Assert.Contains("did not complete within", message);
    }

    private static void AssertBuffersDisposed(IDisposable connection)
    {
        Type connectionBase = connection.GetType().BaseType!;
        foreach (string fieldName in new[] { "_serializationBuffer", "_messageBuffer" })
        {
            var buffer = (MemoryStream)connectionBase.GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(connection)!;
            Assert.IsFalse(buffer.CanWrite, fieldName);
        }
    }

    private static void AssertClientExit(LinkedNamedPipeLifecycleTests.PipePair pair)
    {
        PropertyInfo? terminationCallsProperty = pair.Environment.GetType().GetProperty("TerminationCalls");
        if (terminationCallsProperty is not null)
        {
            string[] terminationCalls = ((IEnumerable<string>)terminationCallsProperty.GetValue(pair.Environment)!).ToArray();
            Assert.AreEqual("1", Assert.ContainsSingle(terminationCalls.Where(call => call == "1")));
            return;
        }

        var environment = (Mock)typeof(LinkedNamedPipeLifecycleTests.PipePair)
            .GetField("_mockEnvironment", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(pair)!;
        IInvocation exit = Assert.ContainsSingle(environment.Invocations.Where(invocation => invocation.Method.Name == "Exit"));
        Assert.AreEqual(1, exit.Arguments[0]);
    }

    private async Task<(int ExitCode, string Output)> RunChildProcessAsync(ProcessStartInfo startInfo)
    {
        string resultsDirectory = startInfo.Environment[ChildResultsDirectoryEnvironmentVariable]!;

        try
        {
            using Process child = Process.Start(startInfo) ?? throw new InvalidOperationException("The child test process did not start.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, testContext.CancellationToken);
            Task<string> standardOutput = child.StandardOutput.ReadToEndAsync(cancellation.Token);
            Task<string> standardError = child.StandardError.ReadToEndAsync(cancellation.Token);

            try
            {
                await child.WaitForExitAsync(cancellation.Token);
            }
            finally
            {
                if (!child.HasExited)
                {
                    try
                    {
                        child.Kill(entireProcessTree: true);
                    }
                    catch (InvalidOperationException) when (child.HasExited)
                    {
                    }

                    await child.WaitForExitAsync(CancellationToken.None);
                }
            }

            return (child.ExitCode, (await standardOutput) + (await standardError));
        }
        finally
        {
            if (Directory.Exists(resultsDirectory))
            {
                Directory.Delete(resultsDirectory, recursive: true);
            }
        }
    }

    private static ProcessStartInfo CreateTestRunnerStartInfo(string testName)
    {
        string processPath = Environment.ProcessPath ?? throw new InvalidOperationException("The current process path is unavailable.");
        ProcessStartInfo startInfo = new(processPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        ConfigureChildTestHost(startInfo);
        string runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string dotnetRoot = Path.GetFullPath(Path.Combine(runtimeDirectory, "..", "..", ".."));
        string resultsDirectory = Path.Combine(Path.GetTempPath(), $"testfx-linked-pipe-results-{Guid.NewGuid():N}");
        Directory.CreateDirectory(resultsDirectory);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                resultsDirectory,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
                    | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute);
        }

        startInfo.Environment["DOTNET_ROOT"] = dotnetRoot;
        startInfo.Environment["DOTNET_ROOT_X64"] = dotnetRoot;
        startInfo.Environment[ChildResultsDirectoryEnvironmentVariable] = resultsDirectory;
        startInfo.Environment.Remove("TESTINGPLATFORM_CRASHDUMP_SEQUENCE_FILE");

        if (Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        }

        startInfo.ArgumentList.Add("--results-directory");
        startInfo.ArgumentList.Add(resultsDirectory);
        startInfo.ArgumentList.Add("--filter");
        startInfo.ArgumentList.Add($"FullyQualifiedName~{nameof(LinkedNamedPipeMutationTests)}.{testName}");
        return startInfo;
    }

    internal static void ConfigureChildTestHost(ProcessStartInfo startInfo)
    {
        // Bazel-built hosts resolve dependencies through probing paths relative to the runfiles directory, not the
        // module directory, so the child must start from there to load its dependencies.
        startInfo.WorkingDirectory = Environment.GetEnvironmentVariable("TEST_SRCDIR") is { Length: > 0 } runfiles
            && Environment.GetEnvironmentVariable("TEST_WORKSPACE") is { Length: > 0 } workspace
                ? Path.Combine(runfiles, workspace)
                : AppContext.BaseDirectory;

        // Children are deliberately crashed or killed, so they must not leave partial traces in the job's trace archive.
        startInfo.Environment["OTEL_SDK_DISABLED"] = "true";
        startInfo.Environment.Remove("TESTFX_OTEL_TRACE_DIRECTORY");
    }

    private static ProcessStartInfo CreateUnixRejectionChildStartInfo(string pipeName)
    {
        // The peer only needs to open the socket as another user, so a tiny script avoids running the test assembly under a different (and possibly privileged) account.
        const string ConnectTwiceScript = """
            import socket, sys
            for _ in range(2):
                peer = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
                peer.settimeout(5)
                try:
                    peer.connect(sys.argv[1])
                    peer.recv(1)
                except PermissionError:
                    sys.exit(3)
                except OSError:
                    pass
                finally:
                    peer.close()
            """;
        string resultsDirectory = Path.Combine(Path.GetTempPath(), $"testfx-linked-pipe-peer-{Guid.NewGuid():N}");
        Directory.CreateDirectory(resultsDirectory);
        var sudo = new ProcessStartInfo("sudo")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = resultsDirectory,
        };
        sudo.ArgumentList.Add("-n");
        sudo.ArgumentList.Add("-u");
        sudo.ArgumentList.Add(UnprivilegedPeerUser);
        sudo.ArgumentList.Add("--");
        sudo.ArgumentList.Add("/usr/bin/env");
        sudo.ArgumentList.Add("python3");
        sudo.ArgumentList.Add("-c");
        sudo.ArgumentList.Add(ConnectTwiceScript);
        sudo.ArgumentList.Add(pipeName);
        sudo.Environment[ChildResultsDirectoryEnvironmentVariable] = resultsDirectory;
        return sudo;
    }

    private static Exception CreateCapturedException()
    {
        try
        {
            throw new InvalidOperationException("Localized stack trace test.");
        }
        catch (InvalidOperationException exception)
        {
            return exception;
        }
    }

    private static void WithLifecycleLock(object lifecycleSync, Action action)
    {
#if NET9_0_OR_GREATER
        using (((System.Threading.Lock)lifecycleSync).EnterScope())
        {
            action();
        }
#else
        lock (lifecycleSync)
        {
            action();
        }
#endif
    }

    private static void DisposeClientStream(IDisposable client)
        => ((IDisposable)client.GetType().GetField("_namedPipeClientStream", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(client)!).Dispose();

    public class ThrowingSerializerProxy : DispatchProxy
    {
        public int SerializerId { get; set; }

        public Exception? DeserializationException { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod!.Name switch
            {
                "get_Id" => SerializerId,
                "Serialize" => null,
                "Deserialize" => throw DeserializationException!,
                _ => throw new NotSupportedException($"Unexpected serializer method: {targetMethod.Name}."),
            };
    }

    public class PayloadCapturingSerializerProxy : DispatchProxy
    {
        public int SerializerId { get; set; }

        public byte[] OutgoingPayload { get; set; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case "get_Id":
                    return SerializerId;
                case "Serialize":
                    ((Stream)args![1]!).Write(OutgoingPayload);
                    return null;
                case "Deserialize":
                    using (var remaining = new MemoryStream())
                    {
                        ((Stream)args![0]!).CopyTo(remaining);
                        return remaining.ToArray();
                    }

                default:
                    throw new NotSupportedException($"Unexpected serializer method: {targetMethod.Name}.");
            }
        }
    }
}
