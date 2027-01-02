// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

extern alias PlatformMSBuild;

using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Reflection;

using SystemTask = PlatformMSBuild::Microsoft.Testing.Platform.Helpers.SystemTask;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class LinkedNamedPipeProtocolTests(TestContext testContext)
{
    private const BindingFlags InstanceMethods = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    internal const string RunLongRunningFaultChildArgument = "--run-long-running-fault-child";
    private const string WorkerFaultMarker = "UNHANDLED_WORKER_TASK_FAULTED";

    [TestMethod]
    public async Task WriteMessage_FramesTheResponseAndReadsFragmentedInputAsync()
    {
        foreach (Type client in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeClient"))
        {
            using var endpoint = new ClientEndpoint(client);
            using MemoryStream frame = new();

            await endpoint.WriteAsync(frame, testContext.CancellationToken);

            byte[] bytes = frame.ToArray();
            Assert.AreEqual(bytes.Length - sizeof(int), BitConverter.ToInt32(bytes));
            Assert.AreEqual(endpoint.SerializerId, BitConverter.ToInt32(bytes, sizeof(int)));
            Assert.HasCount(sizeof(int) * 2, bytes);

            using var fragmented = new FragmentedStream(bytes, maximumReadSize: 2);
            Assert.AreSame(endpoint.Response, await endpoint.ReadAsync(fragmented, cancellationToken: testContext.CancellationToken));
        }
    }

    [TestMethod]
    public async Task ReadNextMessage_ReturnsNullForEofAndSocketResetBeforeACompleteFrameAsync()
    {
        byte[][] partialFrames =
        [
            [],
            [1, 2],
            [8, 0, 0, 0, 1, 2],
        ];

        foreach (Type client in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeClient"))
        {
            using var endpoint = new ClientEndpoint(client);
            foreach (byte[] bytes in partialFrames)
            {
                using var stream = new FragmentedStream(bytes, maximumReadSize: 1);
                Assert.IsNull(await endpoint.ReadAsync(stream, cancellationToken: testContext.CancellationToken));
            }

            using var resetStream = new FragmentedStream(
                [],
                maximumReadSize: 1,
                new IOException("The peer reset the connection.", new SocketException((int)SocketError.ConnectionReset)));
            Assert.IsNull(await endpoint.ReadAsync(resetStream, cancellationToken: testContext.CancellationToken));
        }
    }

    [TestMethod]
    public async Task ReadNextMessage_RejectsFrameLengthsOutsideTheConfiguredBoundsAsync()
    {
        foreach (Type client in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeClient"))
        {
            using var endpoint = new ClientEndpoint(client);
            foreach (int invalidLength in new[] { -1, 0, sizeof(int) - 1, 5 })
            {
                using var stream = new MemoryStream(BitConverter.GetBytes(invalidLength));
                IOException error = await Assert.ThrowsExactlyAsync<IOException>(
                    () => endpoint.ReadAsync(stream, maximumFrameSize: 8, testContext.CancellationToken));
                Assert.AreEqual($"The transport returned an invalid frame payload length of {invalidLength} bytes.", error.Message);
            }
        }
    }

    [TestMethod]
    public async Task WriteMessage_FailureDoesNotCorruptTheNextFrameAsync()
    {
        foreach (Type client in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeClient"))
        {
            using var endpoint = new ClientEndpoint(client);
            await Assert.ThrowsExactlyAsync<IOException>(
                () => endpoint.WriteAsync(new FailingWriteStream(), testContext.CancellationToken));

            using MemoryStream frame = new();
            await endpoint.WriteAsync(frame, testContext.CancellationToken);
            frame.Position = 0;
            Assert.AreSame(endpoint.Response, await endpoint.ReadAsync(frame, cancellationToken: testContext.CancellationToken));
        }
    }

    [TestMethod]
    public async Task Client_WriteFailureAppliesTheConfiguredConnectionLossPolicyAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            await using (var exitingPair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => Task.CompletedTask,
                testContext.CancellationToken,
                exitProcessOnConnectionLoss: true))
            {
                await exitingPair.ConnectAsync();
                DisposeClientStream(exitingPair.Client);
                await Assert.ThrowsExactlyAsync<ObjectDisposedException>(
                    () => exitingPair.RequestAsync(exitingPair.CreateRequest("write-failure"), exitingPair.Token));
                exitingPair.AssertExitCode(1);
            }

            await using var cooperativePair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => Task.CompletedTask,
                testContext.CancellationToken,
                exitProcessOnConnectionLoss: false);
            await cooperativePair.ConnectAsync();
            DisposeClientStream(cooperativePair.Client);
            await Assert.ThrowsExactlyAsync<ObjectDisposedException>(
                () => cooperativePair.RequestAsync(cooperativePair.CreateRequest("cooperative-write-failure"), cooperativePair.Token));
            cooperativePair.AssertNoProcessTermination();
        }
    }

    [TestMethod]
    public async Task Server_WaitConnectionCancellationDoesNotMarkItConnectedAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                _ => throw new AssertFailedException("No request should be dispatched."),
                testContext.CancellationToken);
            using CancellationTokenSource canceled = new();
            await canceled.CancelAsync();

            var wait = (Task)server.GetMethod("WaitConnectionAsync")!.Invoke(pair.Server, [canceled.Token])!;
            await Assert.ThrowsAsync<OperationCanceledException>(() => wait);

            Assert.IsFalse(pair.WasConnected);
            Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.Zero));
        }
    }

    [TestMethod]
    [ResourceLock(WellKnownResources.EnvironmentVariables, Mode = ResourceAccessMode.Read)]
    public async Task RunLongRunning_PropagatesCallbackFaultAsUnhandledInChildProcessAsync()
    {
        string processPath = Environment.ProcessPath ?? throw new InvalidOperationException("The current process path is unavailable.");
        ProcessStartInfo startInfo = new(processPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        LinkedNamedPipeMutationTests.ConfigureChildTestHost(startInfo);
        string runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string dotnetRoot = Path.GetFullPath(Path.Combine(runtimeDirectory, "..", "..", ".."));
        startInfo.Environment["DOTNET_ROOT"] = dotnetRoot;
        startInfo.Environment["DOTNET_ROOT_X64"] = dotnetRoot;

        if (Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        }

        startInfo.ArgumentList.Add(RunLongRunningFaultChildArgument);

        using Process child = Process.Start(startInfo) ?? throw new InvalidOperationException("The child test process did not start.");
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(20));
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

        string error = await standardError;
        string output = (await standardOutput) + error;
        Assert.AreNotEqual(0, child.ExitCode, output);
        Assert.Contains($"{WorkerFaultMarker}=True", error.Split('\n').Select(line => line.TrimEnd('\r')), output);
    }

    internal static async Task RunLongRunningFaultChildAsync()
    {
        var started = new TaskCompletionSource<Thread>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new InvalidOperationException("Expected child-process worker failure.");
        Task? workerTask = null;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Console.Error.WriteLine($"{WorkerFaultMarker}={args.IsTerminating && ReferenceEquals(args.ExceptionObject, failure) && ReferenceEquals(workerTask?.Exception?.InnerException, failure)}");

        workerTask = new SystemTask().RunLongRunning(
            async () =>
            {
                started.SetResult(Thread.CurrentThread);
                await release.Task.ConfigureAwait(false);
                throw failure;
            },
            "Failing child worker",
            CancellationToken.None);

        Thread worker = await started.Task;
        release.SetResult();

        // Keep the process alive until the worker rethrows. Awaiting the faulted task can exit before the event fires.
        worker.Join();
    }

    private static void DisposeClientStream(IDisposable client)
        => ((IDisposable)client.GetType().GetField("_namedPipeClientStream", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(client)!).Dispose();

    private sealed class ClientEndpoint : IDisposable
    {
        private readonly object _client;
        private readonly MethodInfo _writeMessage;
        private readonly MethodInfo _readMessage;
        private readonly object _serializer;

        public ClientEndpoint(Type clientType)
        {
            Assembly assembly = clientType.Assembly;
            Type responseType = assembly.GetType("Microsoft.Testing.Platform.IPC.Models.VoidResponse", throwOnError: true)!;
            Type serializerType = assembly.GetType("Microsoft.Testing.Platform.IPC.Serializers.VoidResponseSerializer", throwOnError: true)!;
            Type serializerInterface = assembly.GetType("Microsoft.Testing.Platform.IPC.INamedPipeSerializer", throwOnError: true)!;
            _serializer = Activator.CreateInstance(serializerType)!;
            Response = responseType.GetField("CachedInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(null)!;
            _client = Activator.CreateInstance(clientType, $"unused-{Guid.NewGuid():N}")!;

            clientType.GetMethod("RegisterSerializer", InstanceMethods)!.Invoke(_client, [_serializer, responseType]);
            _writeMessage = clientType.GetMethod(
                "WriteMessageAsync",
                InstanceMethods,
                binder: null,
                [typeof(Stream), serializerInterface, typeof(object), typeof(CancellationToken), typeof(bool)],
                modifiers: null)!;
            _readMessage = clientType.GetMethod(
                "ReadNextMessageAsync",
                InstanceMethods,
                binder: null,
                [typeof(Stream), typeof(CancellationToken), typeof(int)],
                modifiers: null)!;
            SerializerId = (int)serializerType.GetProperty("Id")!.GetValue(_serializer)!;
        }

        public object Response { get; }

        public int SerializerId { get; }

        public async Task WriteAsync(Stream stream, CancellationToken cancellationToken)
            => await ((Task)_writeMessage.Invoke(_client, [stream, _serializer, Response, cancellationToken, false])!)
                .WaitAsync(cancellationToken);

        public async Task<object?> ReadAsync(
            Stream stream,
            int maximumFrameSize = int.MaxValue,
            CancellationToken cancellationToken = default)
            => await ((Task<object?>)_readMessage.Invoke(_client, [stream, cancellationToken, maximumFrameSize])!)
                .WaitAsync(cancellationToken);

        public void Dispose()
            => ((IDisposable)_client).Dispose();
    }

    private sealed class FragmentedStream : Stream
    {
        private readonly MemoryStream _content;
        private readonly int _maximumReadSize;
        private readonly Exception? _readFailure;
        private bool _hasThrownReadFailure;

        public FragmentedStream(byte[] content, int maximumReadSize, Exception? readFailure = null)
        {
            _content = new MemoryStream(content, writable: false);
            _maximumReadSize = maximumReadSize;
            _readFailure = readFailure;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
            => _content.Read(buffer, offset, Math.Min(count, _maximumReadSize));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_readFailure is not null && !_hasThrownReadFailure)
            {
                _hasThrownReadFailure = true;
                return ValueTask.FromException<int>(_readFailure);
            }

            return _content.ReadAsync(buffer[..Math.Min(buffer.Length, _maximumReadSize)], cancellationToken);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override long Seek(long offset, SeekOrigin origin)
            => throw new NotSupportedException();

        public override void SetLength(long value)
            => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _content.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class FailingWriteStream : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
            => throw new NotSupportedException();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromException(new IOException("The output stream failed."));

        public override int Read(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin)
            => throw new NotSupportedException();

        public override void SetLength(long value)
            => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();
    }
}
