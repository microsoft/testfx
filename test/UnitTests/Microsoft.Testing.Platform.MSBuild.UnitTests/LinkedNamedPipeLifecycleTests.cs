// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

extern alias PlatformMSBuild;

using System.Collections;
using System.IO.Pipes;
using System.Reflection;

using Microsoft.Testing.Platform.Logging;

using Moq;

using TaskEnvironment = PlatformMSBuild::Microsoft.Testing.Platform.Helpers.IEnvironment;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class LinkedNamedPipeLifecycleTests(TestContext testContext)
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Server_WaitsForThePeerAndHandlesMultipleRequestsAsync(bool disposeAsynchronously)
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            List<object> received = [];
            var logger = new Mock<ILogger>();
            await using var pair = new PipePair(server, request =>
            {
                received.Add(request);
                return Task.CompletedTask;
            }, testContext.CancellationToken, logger.Object);

            Assert.IsFalse(pair.WasConnected);
            Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.Zero));
            await pair.ConnectAsync();
            Assert.IsTrue(pair.WasConnected);
            Assert.IsFalse(await pair.WaitForDisconnectAsync(TimeSpan.Zero));

            object first = pair.CreateRequest("first");
            object second = pair.CreateRequest(new string('x', 512 * 1024));
            Assert.AreSame(pair.Response, await pair.RequestAsync(first, pair.Token));
            Assert.AreSame(pair.Response, await pair.RequestAsync(second, pair.Token));

            pair.Client.Dispose();
            Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));
            Assert.AreSequenceEqual(new[] { first, second }, received);
            Assert.AreSequenceEqual(
                new[]
                {
                    $"Waiting for connection for the pipe name {pair.PipeName}",
                    $"Client connected to {pair.PipeName}",
                    $"Client disconnected from pipe '{pair.PipeName}', exiting read loop",
                },
                logger.Invocations.Where(invocation => invocation.Method.Name == nameof(ILogger.LogAsync)
                    && invocation.Arguments[0] is LogLevel.Debug).Select(invocation => (string)invocation.Arguments[1]).ToArray());
            if (disposeAsynchronously)
            {
                await pair.DisposeAsync();
            }
            else
            {
                pair.Server.Dispose();
            }

            pair.AssertNoProcessTermination();
        }
    }

    [TestMethod]
    public async Task RequestReplyAsync_CanceledAfterDispatch_RejectsReuseAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            TaskCompletionSource received = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var pair = new PipePair(server, _ =>
            {
                received.SetResult();
                return release.Task;
            }, testContext.CancellationToken);
            using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(pair.Token);

            try
            {
                await pair.ConnectAsync();
                Task<object?> pending = pair.RequestAsync(pair.CreateRequest("cancel"), requestCancellation.Token);
                await received.Task.WaitAsync(pair.Token);
                requestCancellation.Cancel();
                await Assert.ThrowsAsync<OperationCanceledException>(() => pending);

                InvalidOperationException error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                    () => pair.RequestAsync(pair.CreateRequest("retry"), pair.Token));
                Assert.AreEqual($"Pipe '{pair.PipeName}' cannot be reused after a request was cancelled.", error.Message);
            }
            finally
            {
                pair.Client.Dispose();
                release.TrySetResult();
            }

            Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));
            pair.AssertNoProcessTermination();
        }
    }

    [TestMethod]
    public async Task Server_CanceledLifetime_StopsWaitingAndReportsConnectionLossAsync()
    {
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            await using var pair = new PipePair(server, _ => throw new AssertFailedException("No request should be dispatched."), testContext.CancellationToken);
            await pair.ConnectAsync();

            pair.CancelServer();

            Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));
            pair.Server.Dispose();
            await Assert.ThrowsAsync<IOException>(() => pair.RequestAsync(pair.CreateRequest("after shutdown"), pair.Token));
            pair.AssertNoProcessTermination();
        }
    }

    [TestMethod]
    public async Task Server_CallbackCanceledWithDifferentToken_ReportsTheFailureAsync()
    {
        using CancellationTokenSource callbackCancellation = new();
        await callbackCancellation.CancelAsync();
        OperationCanceledException callbackError = new(callbackCancellation.Token);
        foreach (Type server in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeServer"))
        {
            var logger = new Mock<ILogger>();
            await using var pair = new PipePair(server, _ => Task.FromException(callbackError), testContext.CancellationToken, logger.Object);
            using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(pair.Token);
            await pair.ConnectAsync();
            Task<object?> pending = pair.RequestAsync(pair.CreateRequest("callback-cancellation"), requestCancellation.Token);
            try
            {
                Assert.IsTrue(await pair.WaitForDisconnectAsync(TimeSpan.FromSeconds(10)));
                logger.Verify(x => x.LogAsync(LogLevel.Error, $"Exception on pipe: {pair.PipeName}", callbackError, It.IsAny<Func<string, Exception?, string>>()), Times.Once);
                pair.AssertFailFast(callbackError);
            }
            finally
            {
                await requestCancellation.CancelAsync();
                await Assert.ThrowsAsync<OperationCanceledException>(() => pending);
            }
        }
    }

    private static Func<TRequest, Task<TResponse>> AdaptCallback<TRequest, TResponse>(Func<object, Task> handle, object response)
        where TRequest : notnull
        => async request =>
        {
            await handle(request);
            return (TResponse)response;
        };

    internal sealed class PipePair : IAsyncDisposable
    {
        private readonly Type _serverType;
        private readonly Type _requestType;
        private readonly MethodInfo _request;
        private readonly CancellationTokenSource _deadline;
        private readonly CancellationTokenSource _serverLifetime;
        private readonly RecordingEnvironment? _recordingEnvironment;
        private readonly Mock? _mockEnvironment;
        private bool _disposed;

        public PipePair(
            Type serverType,
            Func<object, Task> handle,
            CancellationToken testCancellation,
            ILogger? logger = null,
            bool exitProcessOnConnectionLoss = false)
        {
            _serverType = serverType;
            Assembly assembly = serverType.Assembly;
            Type client = assembly.GetType("Microsoft.Testing.Platform.IPC.NamedPipeClient", throwOnError: true)!;
            _requestType = assembly.GetType("Microsoft.Testing.Extensions.MSBuild.Serializers.ModuleInfoRequest", throwOnError: true)!;
            Type requestSerializer = assembly.GetType("Microsoft.Testing.Extensions.MSBuild.Serializers.ModuleInfoRequestSerializer", throwOnError: true)!;
            Type response = assembly.GetType("Microsoft.Testing.Platform.IPC.Models.VoidResponse", throwOnError: true)!;
            Type responseSerializer = assembly.GetType("Microsoft.Testing.Platform.IPC.Serializers.VoidResponseSerializer", throwOnError: true)!;
            Response = response.GetField("CachedInstance")!.GetValue(null)!;
            _request = client.GetMethod("RequestReplyAsync")!.MakeGenericMethod(_requestType, response);

            ConstructorInfo constructor = serverType.GetConstructors()
                .Single(c => c.GetParameters() is [var name, _, _, _, _, _] && name.ParameterType == typeof(string));
            ParameterInfo[] parameters = constructor.GetParameters();
            Type[] callbackTypes = parameters[1].ParameterType.GetGenericArguments();
            object callback = typeof(LinkedNamedPipeLifecycleTests).GetMethod(nameof(AdaptCallback), BindingFlags.Static | BindingFlags.NonPublic)!
                .MakeGenericMethod(callbackTypes[0], callbackTypes[1].GetGenericArguments()[0]).Invoke(null, [handle, Response])!;
            Type environmentType = parameters[2].ParameterType;
            object environment;
            if (environmentType == typeof(TaskEnvironment))
            {
                environment = _recordingEnvironment = new RecordingEnvironment();
            }
            else
            {
                _mockEnvironment = (Mock)Activator.CreateInstance(typeof(Mock<>).MakeGenericType(environmentType))!;
                environment = _mockEnvironment.Object;
            }

            Environment = environment;

            Type taskType = parameters[4].ParameterType.Assembly.GetType("Microsoft.Testing.Platform.Helpers.SystemTask", throwOnError: true)!;
            _deadline = CancellationTokenSource.CreateLinkedTokenSource(testCancellation);
            _deadline.CancelAfter(TimeSpan.FromSeconds(10));
            _serverLifetime = CancellationTokenSource.CreateLinkedTokenSource(_deadline.Token);
            Server = (IDisposable)constructor.Invoke([Guid.NewGuid().ToString("N"), callback, environment, logger ?? new Mock<ILogger>().Object, Activator.CreateInstance(taskType), _serverLifetime.Token]);
            object description = _serverType.GetProperty("PipeName")!.GetValue(Server)!;
            PipeName = (string)description.GetType().GetProperty("Name")!.GetValue(description)!;
            Client = (IDisposable)(exitProcessOnConnectionLoss
                ? Activator.CreateInstance(client, PipeName, environment)!
                : Activator.CreateInstance(client, PipeName, environment, false)!);

            foreach (IDisposable endpoint in new[] { Server, Client })
            {
                MethodInfo register = endpoint.GetType().GetMethod("RegisterSerializer")!;
                register.Invoke(endpoint, [Activator.CreateInstance(requestSerializer), _requestType]);
                register.Invoke(endpoint, [Activator.CreateInstance(responseSerializer), response]);
            }
        }

        public IDisposable Client { get; }

        public IDisposable Server { get; }

        public object Environment { get; }

        public object Response { get; }

        public string PipeName { get; }

        public bool WasConnected => (bool)_serverType.GetProperty("WasConnected")!.GetValue(Server)!;

        public CancellationToken Token => _deadline.Token;

        public Task ConnectAsync()
            => Task.WhenAll(
                (Task)_serverType.GetMethod("WaitConnectionAsync")!.Invoke(Server, [Token])!,
                (Task)Client.GetType().GetMethod("ConnectAsync")!.Invoke(Client, [Token])!).WaitAsync(Token);

        public async Task<object?> RequestAsync(object request, CancellationToken cancellationToken)
        {
            var pending = (Task)_request.Invoke(Client, [request, cancellationToken])!;
            await pending.WaitAsync(Token);
            return pending.GetType().GetProperty("Result")!.GetValue(pending);
        }

        public Task<bool> WaitForDisconnectAsync(TimeSpan timeout)
            => ((Task<bool>)_serverType.GetMethod("WaitForDisconnectAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(Server, [timeout])!).WaitAsync(Token);

        public object CreateRequest(string framework)
            => Activator.CreateInstance(_requestType, framework, "test-architecture", "test-results")!;

        public void CancelServer() => _serverLifetime.Cancel();

        public void DisconnectServerStream()
            => ((NamedPipeServerStream)_serverType.GetField("_namedPipeServerStream", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Server)!).Dispose();

        public void AssertNoProcessTermination()
        {
            if (_recordingEnvironment is not null)
            {
                Assert.IsEmpty(_recordingEnvironment.TerminationCalls);
            }
            else
            {
                Assert.IsEmpty(_mockEnvironment!.Invocations.Where(invocation => invocation.Method.Name is "Exit" or "FailFast"));
            }
        }

        public void AssertExitCode(int exitCode)
        {
            if (_recordingEnvironment is not null)
            {
                Assert.AreEqual(exitCode.ToString(CultureInfo.InvariantCulture), Assert.ContainsSingle(_recordingEnvironment.TerminationCalls));
            }
            else
            {
                IInvocation call = Assert.ContainsSingle(_mockEnvironment!.Invocations.Where(invocation => invocation.Method.Name == "Exit"));
                Assert.AreEqual(exitCode, call.Arguments[0]);
            }
        }

        public void AssertFailFast(Exception error)
        {
            if (_recordingEnvironment is not null)
            {
                Assert.StartsWith("[NamedPipeServer] Unhandled exception:", Assert.ContainsSingle(_recordingEnvironment.TerminationCalls));
            }
            else
            {
                IInvocation call = Assert.ContainsSingle(_mockEnvironment!.Invocations.Where(invocation => invocation.Method.Name is "Exit" or "FailFast"));
                Assert.AreEqual("FailFast", call.Method.Name);
                Assert.AreSame(error, call.Arguments[1]);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            using (_deadline)
            using (_serverLifetime)
            {
                Client.Dispose();
                await _serverLifetime.CancelAsync();
                await ((IAsyncDisposable)Server).DisposeAsync();
            }
        }
    }

    private sealed class RecordingEnvironment : TaskEnvironment
    {
        public List<string> TerminationCalls { get; } = [];

        public string CommandLine => throw new NotSupportedException();

        public string MachineName => throw new NotSupportedException();

        public string NewLine => System.Environment.NewLine;

        public int ProcessId => throw new NotSupportedException();

        public string OsVersion => throw new NotSupportedException();

        public string? ProcessPath => throw new NotSupportedException();

        public string[] GetCommandLineArgs() => throw new NotSupportedException();

        public string? GetEnvironmentVariable(string name) => throw new NotSupportedException();

        public IDictionary GetEnvironmentVariables() => throw new NotSupportedException();

        public string GetFolderPath(Environment.SpecialFolder folder, Environment.SpecialFolderOption option) => throw new NotSupportedException();

        public void FailFast(string? message, Exception? exception) => TerminationCalls.Add(message ?? nameof(FailFast));

        public void FailFast(string? message) => TerminationCalls.Add(message ?? nameof(FailFast));

        public void SetEnvironmentVariable(string variable, string? value) => throw new NotSupportedException();

        public void Exit(int exitCode) => TerminationCalls.Add(exitCode.ToString(CultureInfo.InvariantCulture));
    }
}
