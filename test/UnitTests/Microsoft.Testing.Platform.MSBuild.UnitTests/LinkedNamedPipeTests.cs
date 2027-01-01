// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.IO.Pipes;
using System.Net.Sockets;
using System.Reflection;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class LinkedNamedPipeTests(TestContext testContext)
{
    [TestMethod]
    [DataRow("/custom", "/temporary", "/custom", true)]
    [DataRow(null, "/temporary", "/temporary", false)]
    [DataRow(" ", "/temporary", "/temporary", false)]
    [DataRow(null, null, "/tmp", false)]
    [DataRow("", " ", "/tmp", false)]
    public void ResolvePipeDirectory_HonorsOverrideThenTempThenFallback(
        string? pipeDirectory, string? tempDirectory, string expectedDirectory, bool isExplicit)
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            var resolve = (Func<string?, string?, (string, bool)>)server
                .GetMethod("ResolvePipeDirectory", BindingFlags.Static | BindingFlags.NonPublic, null, [typeof(string), typeof(string)], null)!
                .CreateDelegate(typeof(Func<string?, string?, (string, bool)>));

            Assert.AreEqual((expectedDirectory, isExplicit), resolve(pipeDirectory, tempDirectory), server.Assembly.GetName().Name);
        }
    }

    [TestMethod]
    public void EnsurePathLengthWithinLimit_UsesUtf8ByteCountAndAcceptsExactLimit()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            var validate = (Action<string>)server.GetMethod("EnsurePathLengthWithinLimit", BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate(typeof(Action<string>));
            validate("/" + new string('a', 102));
            validate("/" + new string('\u00e9', 51));

            string tooLong = "/" + new string('\u00e9', 51) + "a";
            InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => validate(tooLong));
            Assert.Contains(tooLong, error.Message);
            Assert.Contains("104", error.Message);
            Assert.Contains("103", error.Message);
            Assert.Contains("TESTINGPLATFORM_PIPE_DIRECTORY", error.Message);
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux | OperatingSystems.OSX)]
    public void GetPipeName_RejectsAnOverlongUnixSocketPathBeforeCreatingTheServer()
    {
        string friendlyName = new('a', 104);
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            var getPipeName = (Func<string, object>)server.GetMethod("GetPipeName")!.CreateDelegate(typeof(Func<string, object>));

            InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => getPipeName(friendlyName));

            Assert.Contains(friendlyName, error.Message);
            Assert.Contains("TESTINGPLATFORM_PIPE_DIRECTORY", error.Message);
        }
    }

    [TestMethod]
    public void EnsureDirectoryIsWritable_CreatesDirectoryWithoutLeavingProbeAndRejectsFile()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            var ensureWritable = (Action<string>)server.GetMethod("EnsureDirectoryIsWritable", BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate(typeof(Action<string>));
            string directory = Path.Combine(testContext.TestTempDirectory!, server.Assembly.GetName().Name!);
            ensureWritable(directory);
            Assert.IsTrue(Directory.Exists(directory));
            Assert.IsEmpty(Directory.EnumerateFileSystemEntries(directory));

            string file = Path.Combine(directory, "not-a-directory");
            File.WriteAllText(file, "existing file");
            InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => ensureWritable(file));
            Assert.IsInstanceOfType<IOException>(error.InnerException);
            Assert.Contains(file, error.Message);
            Assert.Contains("TESTINGPLATFORM_PIPE_DIRECTORY", error.Message);
            Assert.AreEqual("existing file", File.ReadAllText(file));
        }
    }

    [TestMethod]
    public async Task Framing_LeavesFollowingFrameUnreadAndWritesExactHeaderAsync()
    {
        foreach (Type client in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeClient"))
        {
            using var connection = new FramingProbe(client);
            using MemoryStream output = new();
            using BufferedStream bufferedOutput = new(output);
            await connection.WriteAsync(bufferedOutput);
            byte[] frame = CreateVoidFrame();
            Assert.AreSequenceEqual(frame, output.ToArray(), client.Assembly.GetName().Name);

            using var input = new FragmentedPipeStream([.. frame, .. frame], fragmentFirstReadOnly: true);
            Assert.AreSame(connection.Response, await connection.ReadAsync(input, frame.Length));
            Assert.AreEqual(frame.Length, input.Position);
            Assert.AreSame(connection.Response, await connection.ReadAsync(input, frame.Length));
            Assert.IsNull(await connection.ReadAsync(input, frame.Length));
        }
    }

    [TestMethod]
    [DataRow(2)]
    [DataRow(6)]
    public async Task Framing_UnfinishedFrameIsDiscardedOnPeerDisconnectAsync(int prefixLength)
    {
        foreach (Type client in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeClient"))
        {
            using var connection = new FramingProbe(client);
            byte[] frame = CreateVoidFrame();
            using var eof = new FragmentedPipeStream(frame[..prefixLength]);
            Assert.IsNull(await connection.ReadAsync(eof, frame.Length));
            using var reset = new FragmentedPipeStream(frame[..prefixLength], new IOException("Peer disconnected", new SocketException((int)SocketError.ConnectionReset)));
            Assert.IsNull(await connection.ReadAsync(reset, frame.Length));
            using var aborted = new FragmentedPipeStream(frame[..prefixLength], new IOException("Peer disconnected", new SocketException((int)SocketError.ConnectionAborted)));
            Assert.IsNull(await connection.ReadAsync(aborted, frame.Length));

            var failure = new IOException("Other transport failure");
            using var failed = new FragmentedPipeStream(frame[..prefixLength], failure);
            IOException actual = await Assert.ThrowsExactlyAsync<IOException>(() => connection.ReadAsync(failed, frame.Length));
            Assert.AreSame(failure, actual);

            using var complete = new FragmentedPipeStream(frame);
            Assert.AreSame(connection.Response, await connection.ReadAsync(complete, frame.Length));
        }
    }

    [TestMethod]
    public async Task Framing_RejectsFrameExceedingConfiguredLimitAsync()
    {
        foreach (Type client in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeClient"))
        {
            using var connection = new FramingProbe(client);
            byte[] frame = CreateVoidFrame();
            using var stream = new FragmentedPipeStream(frame);

            IOException error = await Assert.ThrowsExactlyAsync<IOException>(() => connection.ReadAsync(stream, frame.Length - 1));

            Assert.AreEqual("The transport returned an invalid frame payload length of 4 bytes.", error.Message);
            Assert.AreEqual(sizeof(int), stream.Position);
        }
    }

    [TestMethod]
    public async Task ConnectAsync_ConnectsToNamedPeerAndDisposalClosesTheStreamAsync()
    {
        foreach (Type client in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeClient"))
        {
            string pipeName = Guid.NewGuid().ToString("N");
            using NamedPipeServerStream peer = new(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(testContext.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));

            var connection = (IDisposable)Activator.CreateInstance(client, pipeName)!;
            using (connection)
            {
                PropertyInfo connected = client.GetProperty("IsConnected")!;
                Assert.AreEqual(pipeName, (string)client.GetProperty("PipeName")!.GetValue(connection)!);
                Assert.IsFalse((bool)connected.GetValue(connection)!);

                var connect = (Task)client.GetMethod("ConnectAsync")!.Invoke(connection, [timeout.Token])!;
                await Task.WhenAll(connect, peer.WaitForConnectionAsync(timeout.Token));

                Assert.IsTrue((bool)connected.GetValue(connection)!);
            }

            Assert.AreEqual(0, await peer.ReadAsync(new byte[1], timeout.Token));
        }
    }

    private static byte[] CreateVoidFrame() => [.. BitConverter.GetBytes(4), .. BitConverter.GetBytes(0)];

    private sealed class FramingProbe : IDisposable
    {
        private readonly IDisposable _client;
        private readonly object _serializer;
        private readonly MethodInfo _read;
        private readonly MethodInfo _write;

        public FramingProbe(Type client)
        {
            Assembly assembly = client.Assembly;
            Type response = assembly.GetType("Microsoft.Testing.Platform.IPC.Models.VoidResponse", throwOnError: true)!;
            Type serializer = assembly.GetType("Microsoft.Testing.Platform.IPC.Serializers.VoidResponseSerializer", throwOnError: true)!;
            _client = (IDisposable)Activator.CreateInstance(client, Guid.NewGuid().ToString("N"))!;
            _serializer = Activator.CreateInstance(serializer)!;
            Response = response.GetField("CachedInstance")!.GetValue(null)!;
            client.GetMethod("RegisterSerializer")!.Invoke(_client, [_serializer, response]);
            _read = client.BaseType!.GetMethod("ReadNextMessageAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            _write = client.BaseType.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(method => method.Name == "WriteMessageAsync" && method.GetParameters().Length == 4);
        }

        public object Response { get; }

        public Task<object?> ReadAsync(Stream stream, int maximumFrameSize)
            => (Task<object?>)_read.Invoke(_client, [stream, CancellationToken.None, maximumFrameSize])!;

        public Task WriteAsync(Stream stream)
            => (Task)_write.Invoke(_client, [stream, _serializer, Response, CancellationToken.None])!;

        public void Dispose() => _client.Dispose();
    }

    private sealed class FragmentedPipeStream(byte[] bytes, IOException? failure = null, bool fragmentFirstReadOnly = false) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => Position == Length && failure is not null
                ? ValueTask.FromException<int>(failure)
                : base.ReadAsync(fragmentFirstReadOnly && Position > 0 ? buffer : buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }
}
