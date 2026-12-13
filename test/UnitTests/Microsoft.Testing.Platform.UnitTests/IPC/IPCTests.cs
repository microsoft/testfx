// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.IO.Pipes;

using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.IPC;
using Microsoft.Testing.Platform.IPC.Models;
using Microsoft.Testing.Platform.IPC.Serializers;
using Microsoft.Testing.Platform.Logging;

using Moq;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
[UnsupportedOSPlatform("browser")]
public sealed class IPCTests
{
    private readonly TestContext _testContext;

    public IPCTests(TestContext testContext)
        => _testContext = testContext;

    [TestMethod]
    public void ResolvePipeDirectory_WhenOverrideProvided_UsesOverrideAsExplicit()
    {
        (string directory, bool isExplicitOverride) = NamedPipeServer.ResolvePipeDirectory("/custom/pipe/dir", "/tmp");

        Assert.AreEqual("/custom/pipe/dir", directory);
        Assert.IsTrue(isExplicitOverride);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public void ResolvePipeDirectory_WhenOverrideMissing_FallsBackToTempPath(string? overrideDirectory)
    {
        (string directory, bool isExplicitOverride) = NamedPipeServer.ResolvePipeDirectory(overrideDirectory, "/var/folders/tmp");

        Assert.AreEqual("/var/folders/tmp", directory);
        Assert.IsFalse(isExplicitOverride);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public void ResolvePipeDirectory_WhenNeitherOverrideNorTempPathAvailable_FallsBackToTmp(string? tempPath)
    {
        (string directory, bool isExplicitOverride) = NamedPipeServer.ResolvePipeDirectory(overrideDirectory: null, tempPath);

        Assert.AreEqual("/tmp", directory);
        Assert.IsFalse(isExplicitOverride);
    }

    [TestMethod]
    public void EnsureDirectoryIsWritable_WhenDirectoryMissingButCreatable_CreatesItAndDoesNotThrow()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"mtp.pipedir.{Guid.NewGuid():N}");
        try
        {
            NamedPipeServer.EnsureDirectoryIsWritable(directory);

            Assert.IsTrue(Directory.Exists(directory));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [TestMethod]
    public void EnsureDirectoryIsWritable_WhenDirectoryCannotBeCreated_ThrowsInvalidOperationException()
    {
        // Create a regular file, then target a directory *beneath* that file. Directory.CreateDirectory cannot
        // create a directory under an existing file, so this deterministically fails on Windows and Unix.
        string filePath = Path.Combine(Path.GetTempPath(), $"mtp.pipefile.{Guid.NewGuid():N}");
        File.WriteAllText(filePath, string.Empty);
        try
        {
            string invalidDirectory = Path.Combine(filePath, "sub");

            Assert.ThrowsExactly<InvalidOperationException>(() => NamedPipeServer.EnsureDirectoryIsWritable(invalidDirectory));
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [TestMethod]
    public void EnsurePathLengthWithinLimit_WhenWithinLimit_DoesNotThrow()
    {
        string path = "/tmp/" + new string('a', NamedPipeServer.MaxUnixDomainSocketPathLengthInBytes - "/tmp/".Length);

        // Should not throw.
        NamedPipeServer.EnsurePathLengthWithinLimit(path);
    }

    [TestMethod]
    public void EnsurePathLengthWithinLimit_WhenExceedsLimit_Throws()
    {
        string path = "/tmp/" + new string('a', NamedPipeServer.MaxUnixDomainSocketPathLengthInBytes);

        Assert.ThrowsExactly<InvalidOperationException>(() => NamedPipeServer.EnsurePathLengthWithinLimit(path));
    }

    [TestMethod]
    public void EnsurePathLengthWithinLimit_WhenMultibyteExceedsByteLimitButNotCharLimit_Throws()
    {
        // '好' (U+597D) is 3 bytes in UTF-8. 40 of them plus the "/tmp/" prefix is only 45 characters -
        // comfortably under the 103 limit if it were (incorrectly) measured in characters - but 125 bytes,
        // which exceeds it. This proves the guard measures UTF-8 bytes (matching sun_path) and not characters.
        string path = "/tmp/" + new string('好', 40);

        Assert.IsLessThan(NamedPipeServer.MaxUnixDomainSocketPathLengthInBytes, path.Length, "Test setup: character count must stay under the limit so only a byte-based check can fail.");
        Assert.IsGreaterThan(NamedPipeServer.MaxUnixDomainSocketPathLengthInBytes, System.Text.Encoding.UTF8.GetByteCount(path), "Test setup: UTF-8 byte count must exceed the limit.");

        Assert.ThrowsExactly<InvalidOperationException>(() => NamedPipeServer.EnsurePathLengthWithinLimit(path));
    }

    [TestMethod]
    public async Task WaitForDisconnectAsync_WhenNeverConnected_ReturnsTrueBeforeAndAfterDisposal()
    {
        using NamedPipeServer server = new(
            NamedPipeServer.GetPipeName(Guid.NewGuid().ToString("N")),
            _ => throw new UnreachableException(),
            new SystemEnvironment(),
            new Mock<ILogger>().Object,
            new SystemTask(),
            _testContext.CancellationToken);

        Assert.IsFalse(server.WasConnected);
        Assert.IsTrue(await server.WaitForDisconnectAsync(TimeSpan.Zero));

        server.Dispose();

        Assert.IsFalse(server.WasConnected);
        Assert.IsTrue(await server.WaitForDisconnectAsync(TimeSpan.Zero));
    }

    [TestMethod]
    public async Task SingleConnectionNamedPipeServer_MultipleConnection_Fails()
    {
        PipeNameDescription pipeNameDescription = NamedPipeServer.GetPipeName(Guid.NewGuid().ToString("N"));

        List<NamedPipeServer> openedPipe = [];
        List<Exception> exceptions = [];

        ManualResetEventSlim waitException = new(false);
        var waitTask = Task.Run(
            async () =>
            {
                try
                {
                    while (true)
                    {
                        NamedPipeServer singleConnectionNamedPipeServer = new(
                            pipeNameDescription,
                            async _ => await Task.FromResult(VoidResponse.CachedInstance),
                            new SystemEnvironment(),
                            new Mock<ILogger>().Object,
                            new SystemTask(),
                            _testContext.CancellationToken);

                        await singleConnectionNamedPipeServer.WaitConnectionAsync(_testContext.CancellationToken);
                        openedPipe.Add(singleConnectionNamedPipeServer);
                    }
                }
                catch (Exception ex)
                {
                    exceptions.Add(ex);
                    waitException.Set();
                }
            }, _testContext.CancellationToken);

        NamedPipeClient namedPipeClient1 = new(pipeNameDescription.Name);
        await namedPipeClient1.ConnectAsync(_testContext.CancellationToken);
        waitException.Wait(_testContext.CancellationToken);

        Assert.HasCount(1, openedPipe);
        Assert.HasCount(1, exceptions);
        Assert.AreEqual(typeof(IOException), exceptions[0].GetType());
        Assert.Contains("All pipe instances are busy.", exceptions[0].Message);

        await waitTask;
#if NETCOREAPP
        namedPipeClient1.Dispose();
        await openedPipe[0].DisposeAsync();
#else
        namedPipeClient1.Dispose();
        openedPipe[0].Dispose();
#endif

        // Verify double dispose
#if NETCOREAPP
        namedPipeClient1.Dispose();
        await openedPipe[0].DisposeAsync();
#else
        namedPipeClient1.Dispose();
        openedPipe[0].Dispose();
#endif
    }

    [TestMethod]
    public async Task SingleConnectionNamedPipeServer_RequestReplySerialization_Succeeded()
    {
        Queue<object> receivedMessages = new();
        PipeNameDescription pipeNameDescription = NamedPipeServer.GetPipeName(Guid.NewGuid().ToString("N"));
        NamedPipeClient namedPipeClient = new(pipeNameDescription.Name);
        namedPipeClient.RegisterSerializer(new VoidResponseSerializer(), typeof(VoidResponse));
        namedPipeClient.RegisterSerializer(new TextMessageSerializer(), typeof(TextMessage));
        namedPipeClient.RegisterSerializer(new IntMessageSerializer(), typeof(IntMessage));
        namedPipeClient.RegisterSerializer(new LongMessageSerializer(), typeof(LongMessage));
        namedPipeClient.RegisterSerializer(new TestHostCompletedRequestSerializer(), typeof(TestHostCompletedRequest));

        ManualResetEventSlim manualResetEventSlim = new(false);
        var clientConnected = Task.Run(
            async () =>
            {
                while (true)
                {
                    try
                    {
                        await namedPipeClient.ConnectAsync(CancellationToken.None);
                        manualResetEventSlim.Set();
                        break;
                    }
                    catch (OperationCanceledException ct) when (ct.CancellationToken == _testContext.CancellationToken)
                    {
                        throw new OperationCanceledException("SingleConnectionNamedPipeServer_RequestReplySerialization_Succeeded cancellation during connect, testContext.CancellationTokenSource.Token");
                    }
                    catch (OperationCanceledException)
                    {
                        throw new OperationCanceledException("SingleConnectionNamedPipeServer_RequestReplySerialization_Succeeded cancellation during connect");
                    }
                    catch (Exception)
                    {
                    }
                }
            }, _testContext.CancellationToken);
        NamedPipeServer singleConnectionNamedPipeServer = new(
            pipeNameDescription,
            request =>
            {
                receivedMessages.Enqueue(request);
                return Task.FromResult<IResponse>(VoidResponse.CachedInstance);
            },
            new SystemEnvironment(),
            new Mock<ILogger>().Object,
            new SystemTask(),
            CancellationToken.None);
        singleConnectionNamedPipeServer.RegisterSerializer(new VoidResponseSerializer(), typeof(VoidResponse));
        singleConnectionNamedPipeServer.RegisterSerializer(new TextMessageSerializer(), typeof(TextMessage));
        singleConnectionNamedPipeServer.RegisterSerializer(new IntMessageSerializer(), typeof(IntMessage));
        singleConnectionNamedPipeServer.RegisterSerializer(new LongMessageSerializer(), typeof(LongMessage));
        singleConnectionNamedPipeServer.RegisterSerializer(new LegacyTestHostCompletedRequestSerializer(), typeof(TestHostCompletedRequest));
        await singleConnectionNamedPipeServer.WaitConnectionAsync(CancellationToken.None);
        manualResetEventSlim.Wait(_testContext.CancellationToken);

        await clientConnected.WithCancellationAsync(CancellationToken.None);

        await namedPipeClient.RequestReplyAsync<IntMessage, VoidResponse>(new IntMessage(10), CancellationToken.None);
        Assert.AreEqual(receivedMessages.Dequeue(), new IntMessage(10));

        await namedPipeClient.RequestReplyAsync<LongMessage, VoidResponse>(new LongMessage(11), CancellationToken.None);
        Assert.AreEqual(receivedMessages.Dequeue(), new LongMessage(11));

        await namedPipeClient.RequestReplyAsync<TestHostCompletedRequest, VoidResponse>(
            new TestHostCompletedRequest((int)ExitCode.AtLeastOneTestFailed, (int)ExitCode.CoverageThresholdFailed),
            CancellationToken.None);
        var legacyCompletion = (TestHostCompletedRequest)receivedMessages.Dequeue();
        Assert.AreEqual((int)ExitCode.AtLeastOneTestFailed, legacyCompletion.ExitCode);
        Assert.AreEqual(legacyCompletion.ExitCode, legacyCompletion.UnfilteredExitCode);

        Random random = new();
        int currentRound = 100;

        while (currentRound > 0)
        {
            string currentString = RandomString(random.Next(1024, 1024 * 1024 * 2), random);
            await namedPipeClient.RequestReplyAsync<TextMessage, VoidResponse>(new TextMessage(currentString), CancellationToken.None);
            Assert.HasCount(1, receivedMessages);
            Assert.AreEqual(receivedMessages.Dequeue(), new TextMessage(currentString));
            currentRound--;
        }

#if NETCOREAPP
        namedPipeClient.Dispose();
        await singleConnectionNamedPipeServer.DisposeAsync();
#else
        namedPipeClient.Dispose();
        singleConnectionNamedPipeServer.Dispose();
#endif
    }

    [TestMethod]
    public async Task SingleConnectionNamedPipeServer_ClientDisconnectsBeforeReply_LogsConciseClosure()
    {
        PipeNameDescription pipeNameDescription = NamedPipeServer.GetPipeName(Guid.NewGuid().ToString("N"));
        TaskCompletionSource<IRequest> requestReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> releaseResponse = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<string> loggedMessage = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock<ILogger> logger = new();
        logger
            .Setup(x => x.LogAsync(LogLevel.Debug, It.IsAny<string>(), null, LoggingExtensions.Formatter))
            .Callback<LogLevel, string, Exception?, Func<string, Exception?, string>>(
                (_, message, _, _) =>
                {
                    if (message.Contains("while writing reply", StringComparison.Ordinal))
                    {
                        loggedMessage.TrySetResult(message);
                    }
                })
            .Returns(Task.CompletedTask);

        NamedPipeServer server = new(
            pipeNameDescription,
            async request =>
            {
                requestReceived.TrySetResult(request);
                await releaseResponse.Task.ConfigureAwait(false);
                return VoidResponse.CachedInstance;
            },
            new SystemEnvironment(),
            logger.Object,
            new SystemTask(),
            _testContext.CancellationToken);
        IntMessageSerializer requestSerializer = new();
        server.RegisterSerializer(requestSerializer, typeof(IntMessage));
        server.RegisterSerializer(new VoidResponseSerializer(), typeof(VoidResponse));
        // This server-side scenario needs no client reply read. Dispose the idle peer before releasing the
        // response, without racing the client's pending read and its buffer/semaphore cleanup.
        NamedPipeClientStream client = new(
            ".",
            pipeNameDescription.Name,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);

        try
        {
            Task waitConnectionTask = server.WaitConnectionAsync(_testContext.CancellationToken);
            await client.ConnectAsync(_testContext.CancellationToken);
            await waitConnectionTask;

            byte[] requestBytes =
            [
                .. BitConverter.GetBytes(sizeof(int) * 2),
                .. BitConverter.GetBytes(requestSerializer.Id),
                .. BitConverter.GetBytes(42),
            ];
            await client.WriteAsync(requestBytes, 0, requestBytes.Length, _testContext.CancellationToken);
            await requestReceived.Task.TimeoutAfterAsync(TimeoutHelper.DefaultHangTimeSpanTimeout);
            Assert.AreEqual(new IntMessage(42), await requestReceived.Task);
            client.Dispose();

            // Observe transport EOF while the reply is gated, rather than racing the peer's handle closure.
            Task<int> disconnectTask = server.GetServerStream().ReadAsync(new byte[1], 0, 1, _testContext.CancellationToken);
            await disconnectTask.TimeoutAfterAsync(TimeoutHelper.DefaultHangTimeSpanTimeout);
            Assert.AreEqual(0, await disconnectTask);
            releaseResponse.TrySetResult(true);

            await loggedMessage.Task.TimeoutAfterAsync(TimeoutHelper.DefaultHangTimeSpanTimeout);
            string message = await loggedMessage.Task;
            Assert.AreEqual(
                $"Pipe '{pipeNameDescription.Name}' closed while writing reply; exiting server loop.",
                message);
            Assert.IsTrue(
                await server.WaitForDisconnectAsync(TimeoutHelper.DefaultHangTimeSpanTimeout),
                "The server loop did not observe the closed pipe.");
        }
        finally
        {
            releaseResponse.TrySetResult(true);
            client.Dispose();
#if NETCOREAPP
            await server.DisposeAsync();
#else
            server.Dispose();
#endif
        }
    }

    [TestMethod]
    public async Task ConnectionNamedPipeServer_MultipleConnection_Succeeds()
    {
        PipeNameDescription pipeNameDescription = NamedPipeServer.GetPipeName(Guid.NewGuid().ToString("N"));

        List<NamedPipeServer> pipes = [];
        for (int i = 0; i < 3; i++)
        {
            pipes.Add(new(
                pipeNameDescription,
                async _ => await Task.FromResult(VoidResponse.CachedInstance),
                new SystemEnvironment(),
                new Mock<ILogger>().Object,
                new SystemTask(),
                maxNumberOfServerInstances: 3,
                _testContext.CancellationToken));
        }

        IOException exception = Assert.ThrowsExactly<IOException>(() =>
             new NamedPipeServer(
                pipeNameDescription,
                async _ => await Task.FromResult(VoidResponse.CachedInstance),
                new SystemEnvironment(),
                new Mock<ILogger>().Object,
                new SystemTask(),
                maxNumberOfServerInstances: 3,
                _testContext.CancellationToken));
        Assert.Contains("All pipe instances are busy.", exception.Message);

        List<Task> waitConnectionTask = [];
        int connectionCompleted = 0;
        foreach (NamedPipeServer namedPipeServer in pipes)
        {
            waitConnectionTask.Add(Task.Run(
                async () =>
                {
                    await namedPipeServer.WaitConnectionAsync(_testContext.CancellationToken);
                    Interlocked.Increment(ref connectionCompleted);
                }, _testContext.CancellationToken));
        }

        List<NamedPipeClient> connectedClients = [];
        for (int i = 0; i < waitConnectionTask.Count; i++)
        {
            NamedPipeClient namedPipeClient = new(pipeNameDescription.Name);
            connectedClients.Add(namedPipeClient);
            await namedPipeClient.ConnectAsync(_testContext.CancellationToken);
        }

        await Task.WhenAll([.. waitConnectionTask]);

        Assert.AreEqual(3, connectionCompleted);

#pragma warning disable VSTHRD103 // Call async methods when in an async method
        foreach (NamedPipeClient namedPipeClient in connectedClients)
        {
            namedPipeClient.Dispose();
        }

        foreach (NamedPipeServer namedPipeServer in pipes)
        {
            namedPipeServer.Dispose();
        }
#pragma warning restore VSTHRD103 // Call async methods when in an async method
    }

#if NETCOREAPP
    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    [SupportedOSPlatform("linux")]
    public async Task NamedPipeServer_OnUnix_KeepsWaitingAfterRejectingAnotherUser()
    {
        PipeNameDescription pipeNameDescription = NamedPipeServer.GetPipeName(Guid.NewGuid().ToString("N"));
        RecordingLogger logger = new();
        await using NamedPipeServer server = new(
            pipeNameDescription,
            _ => Task.FromResult<IResponse>(VoidResponse.CachedInstance),
            new SystemEnvironment(),
            logger,
            new SystemTask(),
            _testContext.CancellationToken);
        server.RegisterSerializer(new VoidResponseSerializer(), typeof(VoidResponse));
        server.RegisterSerializer(new IntMessageSerializer(), typeof(IntMessage));
        Task waitConnection = server.WaitConnectionAsync(_testContext.CancellationToken);

        // The peer must run as another user. As root, connect as 'nobody', which also needs access to the socket
        // file (recent runtimes create it as owner-only); otherwise, connect as root through passwordless sudo.
        string[] runAsOtherUser;
        if (Environment.IsPrivilegedProcess)
        {
            File.SetUnixFileMode(
                pipeNameDescription.Name,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite);
            runAsOtherUser = ["runuser", "-u", "nobody", "--"];
        }
        else
        {
            runAsOtherUser = ["sudo", "-n"];
        }

        // Two rejected peers: the first is logged as a warning, the second at debug level.
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            (PeerOutcome outcome, string details) = await ConnectAsOtherUserAsync(runAsOtherUser, pipeNameDescription.Name, _testContext.CancellationToken);

            // Only the first attempt can show that the environment cannot run a peer as another user; after that, a
            // peer that cannot connect is a failure of the server.
            if (outcome == PeerOutcome.Unavailable && attempt == 1)
            {
                Assert.Inconclusive($"Cannot connect as another user with '{string.Join(' ', runAsOtherUser)}': {details}");
            }

            Assert.AreEqual(PeerOutcome.Rejected, outcome, $"The server did not close the connection of another user: {details}");
            await WaitUntilAsync(() => logger.Entries.Count(entry => entry.Message.StartsWith("Rejected a connection", StringComparison.Ordinal)) == attempt || waitConnection.IsCompleted);
            Assert.IsFalse(waitConnection.IsCompleted, "The server stopped waiting after rejecting a peer.");
        }

        using NamedPipeClient client = new(pipeNameDescription.Name);
        client.RegisterSerializer(new VoidResponseSerializer(), typeof(VoidResponse));
        client.RegisterSerializer(new IntMessageSerializer(), typeof(IntMessage));
        await client.ConnectAsync(_testContext.CancellationToken);
        await waitConnection;
        await client.RequestReplyAsync<IntMessage, VoidResponse>(new IntMessage(42), _testContext.CancellationToken);

        LogLevel[] rejectionLevels = [.. logger.Entries.Where(entry => entry.Message.StartsWith("Rejected a connection", StringComparison.Ordinal)).Select(entry => entry.Level)];
        Assert.AreSequenceEqual(new[] { LogLevel.Warning, LogLevel.Debug }, rejectionLevels);
    }

    private static async Task<(PeerOutcome Outcome, string Details)> ConnectAsOtherUserAsync(string[] runAsOtherUser, string socketPath, CancellationToken cancellationToken)
    {
        const string ConnectedMarker = "PEER_CONNECTED";
        const string TimedOutMarker = "PEER_TIMED_OUT";
        ProcessStartInfo startInfo = new(runAsOtherUser[0])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in runAsOtherUser.Skip(1))
        {
            startInfo.ArgumentList.Add(argument);
        }

        // The peer runs as another user, so this process may not be allowed to kill it: it bounds itself. 'timeout'
        // kills it after 20 seconds, and the socket timeout limits both connecting and waiting. The peer waits until
        // the server closes the socket, which it does right after rejecting the peer.
        startInfo.ArgumentList.Add("timeout");
        startInfo.ArgumentList.Add("-s");
        startInfo.ArgumentList.Add("KILL");
        startInfo.ArgumentList.Add("20");
        startInfo.ArgumentList.Add("python3");
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add(
            "import socket, sys\n"
            + "s = socket.socket(socket.AF_UNIX)\n"
            + "s.settimeout(10)\n"
            + "try:\n"
            + "    s.connect(sys.argv[1])\n"
            + "    print('" + ConnectedMarker + "', flush=True)\n"
            + "    s.recv(1)\n"
            + "except socket.timeout:\n"
            + "    print('" + TimedOutMarker + "')\n"
            + "    sys.exit(3)\n"
            + "except ConnectionResetError:\n"
            + "    pass\n");
        startInfo.ArgumentList.Add(socketPath);

        Process process;
        try
        {
            process = Process.Start(startInfo)!;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return (PeerOutcome.Unavailable, ex.Message);
        }

        using (process)
        {
            // Bound every wait, so a peer that does not exit can neither hang the test nor be left running.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            Task<string> output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> error = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
                string standardOutput = await output;
                string details = $"exit code {process.ExitCode}: {standardOutput}{await error}";
                return standardOutput.Contains(TimedOutMarker, StringComparison.Ordinal) ? (PeerOutcome.KeptOpen, details)
                    : !standardOutput.Contains(ConnectedMarker, StringComparison.Ordinal) ? (PeerOutcome.Unavailable, details)
                    : process.ExitCode == 0 ? (PeerOutcome.Rejected, details)
                    : (PeerOutcome.Failed, details);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is AggregateException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // The peer exited meanwhile, or part of it runs as another user that this process cannot signal;
                    // 'timeout' still ends it.
                }

                // Reap the peer, bounded in case it cannot be signaled.
                using var reapTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                try
                {
                    await process.WaitForExitAsync(reapTimeout.Token);
                }
                catch (OperationCanceledException)
                {
                }

                cancellationToken.ThrowIfCancellationRequested();
                return (PeerOutcome.KeptOpen, "The peer did not exit within 30 seconds and was killed.");
            }
        }
    }

    private enum PeerOutcome
    {
        Rejected,
        KeptOpen,
        Unavailable,
        Failed,
    }

    private async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_testContext.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (!condition())
        {
            await Task.Delay(50, timeout.Token);
        }
    }
#endif

    private static string RandomString(int length, Random random)
    {
        const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        return new string([.. Enumerable.Repeat(chars, length).Select(s => s[random.Next(s.Length)])]);
    }

    private abstract record BaseMessage : IRequest;

    private sealed record TextMessage(string Text) : BaseMessage;

    private sealed class TextMessageSerializer : NamedPipeSerializer<TextMessage>, INamedPipeSerializer
    {
        public override int Id => 2;

        protected override TextMessage DeserializeCore(Stream stream) => new(ReadString(stream));

        protected override void SerializeCore(TextMessage objectToSerialize, Stream stream) => WriteString(stream, objectToSerialize.Text);
    }

    private sealed record IntMessage(int Integer) : BaseMessage;

    private sealed class IntMessageSerializer : NamedPipeSerializer<IntMessage>, INamedPipeSerializer
    {
        public override int Id => 3;

        protected override IntMessage DeserializeCore(Stream stream) => new(ReadInt(stream));

        protected override void SerializeCore(IntMessage objectToSerialize, Stream stream) => WriteInt(stream, objectToSerialize.Integer);
    }

    private sealed record LongMessage(long Long) : BaseMessage;

    private sealed class LongMessageSerializer : NamedPipeSerializer<LongMessage>, INamedPipeSerializer
    {
        public override int Id => 4;

        protected override LongMessage DeserializeCore(Stream stream) => new(ReadLong(stream));

        protected override void SerializeCore(LongMessage objectToSerialize, Stream stream) => WriteLong(stream, objectToSerialize.Long);
    }

    private sealed class LegacyTestHostCompletedRequestSerializer
        : NamedPipeSerializer<TestHostCompletedRequest>, INamedPipeSerializer
    {
        public override int Id => TestHostCompletedRequestFieldsId.MessagesSerializerId;

        protected override TestHostCompletedRequest DeserializeCore(Stream stream) => new(ReadInt(stream));

        protected override void SerializeCore(TestHostCompletedRequest objectToSerialize, Stream stream)
            => WriteInt(stream, objectToSerialize.ExitCode);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task Client_SerializerWriteFailuresPreserveIdentityAndPrimaryExitPolicy(bool primary, bool disposed)
    {
        Exception expected = disposed
            ? new ObjectDisposedException("owned serializer")
            : new IOException("owned serialization failure");
        Mock<IEnvironment> environment = new();
        using NamedPipeClient client = new(Guid.NewGuid().ToString("N"), environment.Object, primary);
        client.RegisterSerializer(new WriteFailureSerializer(expected), typeof(IntMessage));

        Exception actual = disposed
            ? await Assert.ThrowsExactlyAsync<ObjectDisposedException>(
                () => client.RequestReplyAsync<IntMessage, VoidResponse>(new(42), _testContext.CancellationToken))
            : await Assert.ThrowsExactlyAsync<IOException>(
                () => client.RequestReplyAsync<IntMessage, VoidResponse>(new(42), _testContext.CancellationToken));

        Assert.AreSame(expected, actual);
        environment.Verify(e => e.Exit(1), primary ? Times.Once() : Times.Never());
    }

#if NETCOREAPP
    [TestMethod]
    public async Task Client_CancelledWaitingRequestDoesNotPreventLaterRequests()
    {
        PipeNameDescription name = NamedPipeServer.GetPipeName("queued-request-" + Guid.NewGuid().ToString("N"));
        TaskCompletionSource<bool> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<int> values = [];
        NamedPipeServer server = new(
            name,
            async request =>
            {
                int value = ((IntMessage)request).Integer;
                values.Add(value);
                if (value == 42)
                {
                    received.TrySetResult(true);
                    await release.Task;
                }

                return VoidResponse.CachedInstance;
            },
            new SystemEnvironment(),
            Mock.Of<ILogger>(),
            new SystemTask(),
            _testContext.CancellationToken);
        server.RegisterSerializer(new IntMessageSerializer(), typeof(IntMessage));
        server.RegisterSerializer(new VoidResponseSerializer(), typeof(VoidResponse));
        using NamedPipeClient client = new(name.Name, Mock.Of<IEnvironment>(), exitProcessOnConnectionLoss: false);
        client.RegisterSerializer(new IntMessageSerializer(), typeof(IntMessage));
        client.RegisterSerializer(new VoidResponseSerializer(), typeof(VoidResponse));
        using CancellationTokenSource queuedCancellation = new();
        Task<VoidResponse>? first = null;
        try
        {
            Task accepted = server.WaitConnectionAsync(_testContext.CancellationToken);
            await client.ConnectAsync(_testContext.CancellationToken);
            await accepted;
            first = client.RequestReplyAsync<IntMessage, VoidResponse>(new(42), _testContext.CancellationToken);
            await received.Task.TimeoutAfterAsync(TimeoutHelper.DefaultHangTimeSpanTimeout);
            Task<VoidResponse> queued = client.RequestReplyAsync<IntMessage, VoidResponse>(new(43), queuedCancellation.Token);
            queuedCancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => queued.TimeoutAfterAsync(TimeSpan.FromSeconds(5)));
            release.TrySetResult(true);
            await first.TimeoutAfterAsync(TimeoutHelper.DefaultHangTimeSpanTimeout);
            await client.RequestReplyAsync<IntMessage, VoidResponse>(new(44), _testContext.CancellationToken)
                .TimeoutAfterAsync(TimeoutHelper.DefaultHangTimeSpanTimeout);
            Assert.AreSequenceEqual(new[] { 42, 44 }, values);
        }
        finally
        {
            release.TrySetResult(true);
            try
            {
                if (first is not null)
                {
                    await first.TimeoutAfterAsync(TimeoutHelper.DefaultHangTimeSpanTimeout);
                }
            }
            finally
            {
                client.Dispose();
                await server.DisposeAsync();
            }
        }
    }

    [TestMethod]
    public async Task Client_CancelledInFlightRequestDoesNotReusePipeForAnotherRequest()
    {
        string name = NamedPipeServer.GetPipeName("cancelled-request-" + Guid.NewGuid().ToString("N")).Name;
        using System.IO.Pipes.NamedPipeServerStream peer = new(
            name, System.IO.Pipes.PipeDirection.InOut, 1, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        using NamedPipeClient client = new(name, Mock.Of<IEnvironment>(), exitProcessOnConnectionLoss: false);
        client.RegisterSerializer(new IntMessageSerializer(), typeof(IntMessage));
        VoidResponseSerializer responseSerializer = new();
        client.RegisterSerializer(responseSerializer, typeof(VoidResponse));
        using CancellationTokenSource requestCancellation = new();
        Task accepted = peer.WaitForConnectionAsync(_testContext.CancellationToken);
        await client.ConnectAsync(_testContext.CancellationToken);
        await accepted;
        Task<VoidResponse> first = Task.Run(
            () => client.RequestReplyAsync<IntMessage, VoidResponse>(new(42), requestCancellation.Token),
            CancellationToken.None);
        Task<VoidResponse>? second = null;
        Task? lateReplyWrite = null;
        using CancellationTokenSource replyCancellation = new();
        try
        {
            byte[] frame = new byte[12];
            int offset = 0;
            while (offset < frame.Length)
            {
                int read = await peer.ReadAsync(frame, offset, frame.Length - offset, _testContext.CancellationToken);
                Assert.IsGreaterThan(0, read);
                offset += read;
            }

            byte[] expectedFrame = [.. BitConverter.GetBytes(8), .. BitConverter.GetBytes(3), .. BitConverter.GetBytes(42)];
            Assert.AreSequenceEqual(expectedFrame, frame);
            requestCancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => first.TimeoutAfterAsync(TimeSpan.FromSeconds(5)));
            byte[] lateReply = [.. BitConverter.GetBytes(sizeof(int)), .. BitConverter.GetBytes(responseSerializer.Id)];
            lateReplyWrite = Task.Run(() => peer.WriteAsync(lateReply, 0, lateReply.Length, replyCancellation.Token), CancellationToken.None);
            second = Task.Run(
                () => client.RequestReplyAsync<IntMessage, VoidResponse>(new(43), _testContext.CancellationToken),
                CancellationToken.None);
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => second.TimeoutAfterAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            requestCancellation.Cancel();
            replyCancellation.Cancel();
            peer.Dispose();
            if (lateReplyWrite is not null)
            {
                try
                {
                    await lateReplyWrite.TimeoutAfterAsync(TimeoutHelper.DefaultHangTimeSpanTimeout);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
                {
                }
            }

            if (second is not null)
            {
                try
                {
                    await second.TimeoutAfterAsync(TimeoutHelper.DefaultHangTimeSpanTimeout);
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
                {
                }
            }

            if (!first.IsCompleted)
            {
                await Assert.ThrowsAsync<Exception>(() => first.TimeoutAfterAsync(TimeoutHelper.DefaultHangTimeSpanTimeout));
            }
        }
    }

    [TestMethod]
    public async Task Client_CancellationDoesNotWaitForPeerToDrainRequest()
    {
        string name = NamedPipeServer.GetPipeName("undrained-request-" + Guid.NewGuid().ToString("N")).Name;
        using System.IO.Pipes.NamedPipeServerStream peer = new(
            name, System.IO.Pipes.PipeDirection.InOut, 1, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        using NamedPipeClient client = new(name, Mock.Of<IEnvironment>(), exitProcessOnConnectionLoss: false);
        client.RegisterSerializer(new IntMessageSerializer(), typeof(IntMessage));
        using CancellationTokenSource requestCancellation = new();
        Task accepted = peer.WaitForConnectionAsync(_testContext.CancellationToken);
        await client.ConnectAsync(_testContext.CancellationToken);
        await accepted;
        Task<VoidResponse> request = Task.Run(
            () => client.RequestReplyAsync<IntMessage, VoidResponse>(new(42), requestCancellation.Token),
            CancellationToken.None);
        try
        {
            byte[] firstByte = new byte[1];
            Assert.AreEqual(1, await peer.ReadAsync(firstByte, 0, 1, _testContext.CancellationToken));
            requestCancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => request.TimeoutAfterAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            requestCancellation.Cancel();
            peer.Dispose();
            if (!request.IsCompleted)
            {
                await Assert.ThrowsAsync<Exception>(() => request.TimeoutAfterAsync(TimeoutHelper.DefaultHangTimeSpanTimeout));
            }
        }
    }
#endif

    [TestMethod]
    [DataRow("primary")]
    [DataRow("auxiliary")]
    [DataRow("broken-stderr")]
    public async Task Client_PeerEofPreservesPrimaryAndAuxiliaryDiagnostics(string kind)
    {
        SystemWrappersTests.ChildResult child = await SystemWrappersTests.RunChildAsync("pipe-eof-" + kind);

        Assert.AreEqual(0, child.ExitCode, child.Error);
        Assert.AreSequenceEqual(
            new[] { "request-frame:8,3,42", "eof-contract:" + kind },
            ReadPipeChildRecords(child.Output));
    }

    [TestMethod]
    [DataRow("sync")]
    [DataRow("missing-loop")]
#if NETCOREAPP
    [DataRow("async")]
#endif
    public async Task Server_ZeroOwnedHangTimeoutReportsBlockedLoopAndNullLoopCompletes(string kind)
    {
        SystemWrappersTests.ChildResult child = await SystemWrappersTests.RunChildAsync("pipe-lifecycle-" + kind);

        Assert.AreEqual(0, child.ExitCode, child.Error);
        string[] expected = kind == "missing-loop"
            ? ["disconnect:False", "dispose:completed", "errors:0"]
            : ["disconnect:False", "dispose:Method 'InternalLoopAsync' did not exit successfully", "errors:1"];
        Assert.AreSequenceEqual(expected, ReadPipeChildRecords(child.Output));
    }

    internal static async Task RunPeerEofChildAsync(string mode, Action<string> record)
    {
        bool primary = mode != "pipe-eof-auxiliary";
        bool brokenDiagnostic = mode == "pipe-eof-broken-stderr";
        string name = NamedPipeServer.GetPipeName("eof-" + Guid.NewGuid().ToString("N")).Name;
        using System.IO.Pipes.NamedPipeServerStream peer = new(
            name, System.IO.Pipes.PipeDirection.InOut, 1, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        Mock<IEnvironment> environment = new();
        using NamedPipeClient client = new(name, environment.Object, primary);
        client.RegisterSerializer(new IntMessageSerializer(), typeof(IntMessage));
        Task accepted = peer.WaitForConnectionAsync(CancellationToken.None);
        await client.ConnectAsync(CancellationToken.None);
        await accepted;
        TextWriter originalError = Console.Error;
        using StringWriter diagnostic = new(CultureInfo.InvariantCulture);
        using ThrowingPipeDiagnosticWriter unavailableDiagnostic = new();
        Console.SetError(brokenDiagnostic ? unavailableDiagnostic : diagnostic);
        try
        {
            // Windows pipe draining may complete synchronously; let the owned peer drain in parallel.
            Task<VoidResponse> request = Task.Run(
                () => client.RequestReplyAsync<IntMessage, VoidResponse>(new(42), CancellationToken.None),
                CancellationToken.None);
            byte[] frame = new byte[12];
            int offset = 0;
            while (offset < frame.Length)
            {
                int read = await peer.ReadAsync(frame, offset, frame.Length - offset, CancellationToken.None);
                Assert.IsGreaterThan(0, read);
                offset += read;
            }

            byte[] expectedFrame = [.. BitConverter.GetBytes(8), .. BitConverter.GetBytes(3), .. BitConverter.GetBytes(42)];
            Assert.AreSequenceEqual(expectedFrame, frame);
            record("request-frame:8,3,42");
            peer.Dispose();
            Exception failure = primary
                ? await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => request)
                : await Assert.ThrowsExactlyAsync<IOException>(() => request);
            Assert.AreEqual($"Pipe '{name}' was closed by the server before a response was received.", failure.Message);
            environment.Verify(e => e.Exit(1), primary ? Times.Once() : Times.Never());
            string expectedDiagnostic = primary && !brokenDiagnostic
                ? $"[NamedPipeClient] Pipe '{name}' was closed by the server before a response was received. The peer process likely exited or was killed. Terminating with exit code 1." + Environment.NewLine
                : string.Empty;
            Assert.AreEqual(expectedDiagnostic, diagnostic.ToString());
            record("eof-contract:" + mode["pipe-eof-".Length..]);
        }
        finally
        {
            Console.SetError(originalError);
        }
    }

    internal static async Task RunLifecycleChildAsync(string mode, Action<string> record)
    {
        Environment.SetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_DEFAULT_HANG_TIMEOUT, "0s");
        Assert.AreEqual(TimeSpan.Zero, TimeoutHelper.DefaultHangTimeSpanTimeout);
        bool missingLoop = mode == "pipe-lifecycle-missing-loop";
        TaskCompletionSource<bool> loop = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock<ITask> task = new();
        task.Setup(t => t.Run(It.IsAny<Func<Task>>(), CancellationToken.None))
            .Returns(missingLoop ? null! : loop.Task);
        List<string> errors = [];
        PipeErrorLogger logger = new(errors);
        NamedPipeServer server = new(
            "lifecycle-" + Guid.NewGuid().ToString("N"),
            _ => throw new UnreachableException(),
            Mock.Of<IEnvironment>(), logger, task.Object, CancellationToken.None);
        try
        {
            using System.IO.Pipes.NamedPipeClientStream client = new(
                ".", server.PipeName.Name, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
            Task accepted = server.WaitConnectionAsync(CancellationToken.None);
            await client.ConnectAsync(CancellationToken.None);
            await accepted;
            Assert.IsTrue(server.WasConnected);
            bool disconnected = await server.WaitForDisconnectAsync(TimeSpan.Zero);
            Assert.IsFalse(disconnected);
            record("disconnect:" + disconnected);
            if (missingLoop)
            {
                server.Dispose();
                Assert.IsEmpty(errors);
                record("dispose:completed");
            }
            else
            {
                InvalidOperationException failure;
#if NETCOREAPP
                if (mode == "pipe-lifecycle-async")
                {
                    failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () => await server.DisposeAsync());
                }
                else
#endif
                {
                    Action dispose = server.Dispose;
                    failure = Assert.ThrowsExactly<InvalidOperationException>(dispose);
                }

                Assert.AreEqual("Method 'InternalLoopAsync' did not exit successfully", failure.Message);
                string method = mode == "pipe-lifecycle-async" ? "DisposeAsync" : "Dispose";
                Assert.AreEqual(
                    $"NamedPipeServer.{method}: 'InternalLoopAsync' for pipe '{server.PipeName.Name}' did not complete within 00:00:00. WasConnected=True, LoopTaskStatus=WaitingForActivation.",
                    Assert.ContainsSingle(errors));
                record("dispose:" + failure.Message);
            }

            record("errors:" + errors.Count.ToString(CultureInfo.InvariantCulture));
            task.Verify(t => t.Run(It.IsAny<Func<Task>>(), CancellationToken.None), Times.Once);
        }
        finally
        {
            loop.TrySetResult(true);
            server.GetServerStream().Dispose();
            server.Dispose();
        }
    }

    private static string[] ReadPipeChildRecords(string output)
        => output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimStart('\uFEFF'))
            .Where(line => line.StartsWith("PROBE|", StringComparison.Ordinal))
            .Select(line => Encoding.UTF8.GetString(Convert.FromBase64String(line["PROBE|".Length..])))
            .ToArray();

    private sealed class WriteFailureSerializer(Exception failure) : NamedPipeSerializer<IntMessage>
    {
        public override int Id => 99;

        protected override IntMessage DeserializeCore(Stream stream) => throw new UnreachableException();

        protected override void SerializeCore(IntMessage objectToSerialize, Stream stream) => throw failure;
    }

    private sealed class ThrowingPipeDiagnosticWriter : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override Task WriteLineAsync(string? value) => Task.FromException(new IOException("owned unavailable stderr"));

#if NETCOREAPP
        public override Task WriteLineAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default)
            => Task.FromException(new IOException("owned unavailable stderr"));
#endif
    }

    private sealed class PipeErrorLogger(List<string> errors) : ILogger
    {
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
            {
                errors.Add(formatter(state, exception));
            }
        }

        public Task LogAsync<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Log(logLevel, state, exception, formatter);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Enqueue((logLevel, formatter(state, exception)));

        public Task LogAsync<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Log(logLevel, state, exception, formatter);
            return Task.CompletedTask;
        }
    }
}
