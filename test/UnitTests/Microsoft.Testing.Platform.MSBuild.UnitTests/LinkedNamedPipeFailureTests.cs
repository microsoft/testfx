// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.IO.Pipes;
using System.Reflection;
using System.Text;

using Microsoft.Testing.Platform.Logging;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class LinkedNamedPipeFailureTests(TestContext testContext)
{
    [TestMethod]
    public void NamedPipeClient_RejectsANullNameAndSelectsCurrentUserPipeOptions()
    {
        const BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;
        foreach (Type client in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeClient"))
        {
            ConstructorInfo constructor = client.GetConstructors()
                .Single(c => c.GetParameters() is [var name, _, var exit] && name.ParameterType == typeof(string) && exit.ParameterType == typeof(bool));
            TargetInvocationException invocationError = Assert.ThrowsExactly<TargetInvocationException>(
                () => constructor.Invoke([null, null, false]));
            ArgumentNullException nameError = Assert.IsInstanceOfType<ArgumentNullException>(invocationError.InnerException);
            Assert.AreEqual("name", nameError.ParamName);

            Type security = client.Assembly.GetType("Microsoft.Testing.Platform.IPC.NamedPipeServerSecurity", throwOnError: true)!;
            string sandboxedPrefix = (string)security.GetField("SandboxedApplicationPipeNamePrefix", StaticNonPublic)!.GetRawConstantValue()!;
            var getOptions = (Func<string, PipeOptions>)client.GetMethod("GetPipeOptions", StaticNonPublic)!.CreateDelegate(typeof(Func<string, PipeOptions>));

            Assert.AreEqual(PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, getOptions("ordinary-pipe"));
            Assert.AreEqual(PipeOptions.Asynchronous, getOptions(sandboxedPrefix + "sandboxed-pipe"));
        }
    }

    [TestMethod]
    public void NamedPipeServer_RejectsANullPipeDescription()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            ConstructorInfo constructor = server.GetConstructors()
                .Single(c => c.GetParameters() is [var description, _, _, _, _, var instances, _, _]
                    && description.ParameterType.Name == "PipeNameDescription"
                    && instances.ParameterType == typeof(int));

            TargetInvocationException invocationError = Assert.ThrowsExactly<TargetInvocationException>(
                () => constructor.Invoke([null, null, null, null, null, 1, null, CancellationToken.None]));
            ArgumentNullException descriptionError = Assert.IsInstanceOfType<ArgumentNullException>(invocationError.InnerException);
            Assert.AreEqual("pipeNameDescription", descriptionError.ParamName);
        }
    }

    [TestMethod]
    public void EnsureSessionQualifiedNamedObjectPath_QualifiesOnlyUnqualifiedPaths()
    {
        const BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;
        foreach (Type security in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServerSecurity"))
        {
            var qualify = (Func<string, Func<uint>, string>)security
                .GetMethod("EnsureSessionQualifiedNamedObjectPath", StaticNonPublic)!
                .CreateDelegate(typeof(Func<string, Func<uint>, string>));

            Assert.AreEqual(@"Sessions\17\Package", qualify("Package", () => 17));
            Assert.AreEqual(@"sessions\9\Package", qualify(@"sessions\9\Package", () => throw new AssertFailedException("Existing session prefix must be preserved.")));
        }
    }

    [TestMethod]
    [DoNotParallelize]
    [OSCondition(OperatingSystems.Linux | OperatingSystems.OSX)]
    public void GetPipeName_UsesTheExplicitPipeDirectoryEnvironmentOverride()
    {
        const string PipeDirectoryVariable = "TESTINGPLATFORM_PIPE_DIRECTORY";
        string? originalValue = Environment.GetEnvironmentVariable(PipeDirectoryVariable);
        try
        {
            foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
            {
                string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
                Environment.SetEnvironmentVariable(PipeDirectoryVariable, directory);
                try
                {
                    var getPipeName = (Func<string, object>)server.GetMethod("GetPipeName")!.CreateDelegate(typeof(Func<string, object>));
                    object description = getPipeName("explicit-name");

                    Assert.AreEqual(Path.Combine(directory, "explicit-name"), description.GetType().GetProperty("Name")!.GetValue(description));
                    Assert.IsTrue(Directory.Exists(directory));
                    Assert.IsEmpty(Directory.EnumerateFileSystemEntries(directory));
                }
                finally
                {
                    if (Directory.Exists(directory))
                    {
                        Directory.Delete(directory, recursive: true);
                    }
                }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(PipeDirectoryVariable, originalValue);
        }
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task Client_ExitsWhenThePeerDisconnectsBeforeAResponseAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            TaskCompletionSource dispatched = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                async _ =>
                {
                    dispatched.SetResult();
                    await release.Task;
                },
                testContext.CancellationToken,
                exitProcessOnConnectionLoss: true);

            TextWriter originalError = Console.Error;
            using StringWriter capturedError = new();
            try
            {
                await pair.ConnectAsync();
                Console.SetError(capturedError);
                Task<object?> request = pair.RequestAsync(pair.CreateRequest("missing-response"), pair.Token);
                await dispatched.Task.WaitAsync(pair.Token);
                pair.DisconnectServerStream();
                release.TrySetResult();

                InvalidOperationException error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => request);
                Assert.AreEqual($"Pipe '{pair.PipeName}' was closed by the server before a response was received.", error.Message);
                Assert.AreEqual(
                    $"[NamedPipeClient] Pipe '{pair.PipeName}' was closed by the server before a response was received. The peer process likely exited or was killed. Terminating with exit code 1.",
                    capturedError.ToString().TrimEnd('\r', '\n'));
                pair.AssertExitCode(1);
                Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));
            }
            finally
            {
                Console.SetError(originalError);
                release.TrySetResult();
            }
        }
    }

    [TestMethod]
    [DoNotParallelize]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(5)]
    public async Task Client_DiagnosticWriteFailureDoesNotReplaceTheConnectionFailureAsync(int exceptionKind)
    {
        Exception writeFailure = exceptionKind switch
        {
            0 => new IOException("diagnostic"),
            1 => new ObjectDisposedException("diagnostic"),
            2 => new InvalidOperationException("diagnostic"),
            3 => new NotSupportedException("diagnostic"),
            4 => new ArgumentException("diagnostic"),
            5 => new OperationCanceledException("diagnostic"),
            _ => throw new ArgumentOutOfRangeException(nameof(exceptionKind)),
        };

        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            TaskCompletionSource dispatched = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                async _ =>
                {
                    dispatched.SetResult();
                    await release.Task;
                },
                testContext.CancellationToken,
                exitProcessOnConnectionLoss: true);

            TextWriter originalError = Console.Error;
            try
            {
                await pair.ConnectAsync();
                ThrowingTextWriter writer = new(writeFailure);
                Console.SetError(writer);
                Task<object?> request = pair.RequestAsync(pair.CreateRequest("failed-diagnostic"), pair.Token);
                await dispatched.Task.WaitAsync(pair.Token);
                pair.DisconnectServerStream();
                release.TrySetResult();

                InvalidOperationException error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => request);
                Assert.AreEqual($"Pipe '{pair.PipeName}' was closed by the server before a response was received.", error.Message);
                Assert.IsPositive(writer.WriteCalls);
                pair.AssertExitCode(1);
                Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));
            }
            finally
            {
                Console.SetError(originalError);
                release.TrySetResult();
            }
        }
    }

    [TestMethod]
    public async Task Client_CooperativeConnectionLossSurfacesAnIoExceptionWithoutExitingAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            TaskCompletionSource dispatched = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var pair = new LinkedNamedPipeLifecycleTests.PipePair(
                server,
                async _ =>
                {
                    dispatched.SetResult();
                    await release.Task;
                },
                testContext.CancellationToken,
                exitProcessOnConnectionLoss: true);

            pair.Client.GetType().GetMethod("AllowCooperativeConnectionLoss", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(pair.Client, null);
            await pair.ConnectAsync();
            Task<object?> request = pair.RequestAsync(pair.CreateRequest("cooperative-loss"), pair.Token);
            try
            {
                await dispatched.Task.WaitAsync(pair.Token);
                pair.DisconnectServerStream();
            }
            finally
            {
                // Always release so disposing the pair cannot wait for the blocked callback until the server's hang timeout.
                release.TrySetResult();
            }

            IOException error = await Assert.ThrowsExactlyAsync<IOException>(() => request);
            Assert.AreEqual($"Pipe '{pair.PipeName}' was closed by the server before a response was received.", error.Message);
            pair.AssertNoProcessTermination();
            Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));
        }
    }

    private sealed class ThrowingTextWriter(Exception exception) : TextWriter
    {
        public int WriteCalls { get; private set; }

        public override Encoding Encoding => Encoding.UTF8;

        public override Task WriteLineAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default)
        {
            WriteCalls++;
            return Task.FromException(exception);
        }

        public override Task WriteLineAsync(string? value)
        {
            WriteCalls++;
            return Task.FromException(exception);
        }

        public override void WriteLine(string? value)
        {
            WriteCalls++;
            throw exception;
        }

        public override void WriteLine(ReadOnlySpan<char> buffer)
        {
            WriteCalls++;
            throw exception;
        }
    }
}
