// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.IO.Pipes;

using Microsoft.CodeAnalysis;
using Microsoft.Testing.Platform.Helpers;

namespace Microsoft.Testing.Platform.IPC;

[Embedded]
#if !MTP_MSBUILD_TASKS
[UnsupportedOSPlatform("browser")]
#if !NETFRAMEWORK
[UnsupportedOSPlatform("wasi")]
#endif
#endif
internal sealed class NamedPipeClient : NamedPipeConnectionBase, IClient
{
#if NET
    private const PipeOptions AsyncCurrentUserPipeOptions = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
#else
    private static readonly PipeOptions AsyncCurrentUserPipeOptions = PipeOptions.Asynchronous | NamedPipeServerSecurity.CurrentUserOnlyPipeOptionIfSupported;
#endif

    private readonly NamedPipeClientStream _namedPipeClientStream;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly IEnvironment _environment;
    private bool _exitProcessOnConnectionLoss;

    private bool _disposed;
    private bool _requestCancelled;

    public NamedPipeClient(string name)
        : this(name, new SystemEnvironment())
    {
    }

    public NamedPipeClient(string name, IEnvironment environment)
        : this(name, environment, exitProcessOnConnectionLoss: true)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="NamedPipeClient"/> class connecting to the named pipe
    /// <paramref name="name"/>.
    /// </summary>
    /// <param name="name">The OS-level named pipe name to connect to.</param>
    /// <param name="environment">The environment abstraction used for process-exit on connection loss.</param>
    /// <param name="exitProcessOnConnectionLoss">
    /// When <see langword="true"/> (the default) a lost connection - the server disconnecting while we write a
    /// request or before it sends a response - terminates the process via <see cref="IEnvironment.Exit(int)"/>.
    /// This is the default behavior for the primary data pipe. Set it to <see langword="false"/> for auxiliary
    /// channels (e.g. the reverse server-control pipe)
    /// where a dropped connection should surface as an exception the caller can handle cooperatively rather than
    /// killing the whole test host. An accepted coordinated owner also switches to cooperative handling so it can
    /// release resources if its SDK process disappears.
    /// </param>
    public NamedPipeClient(string name, IEnvironment environment, bool exitProcessOnConnectionLoss)
    {
        if (name is null)
        {
            throw new ArgumentNullException(nameof(name));
        }

        PipeOptions options = GetPipeOptions(name);
        _namedPipeClientStream = new(".", name, PipeDirection.InOut, options);
        PipeName = name;
        _environment = environment;
        _exitProcessOnConnectionLoss = exitProcessOnConnectionLoss;
    }

    private static PipeOptions GetPipeOptions(string name)
        => name.StartsWith(NamedPipeServerSecurity.SandboxedApplicationPipeNamePrefix, StringComparison.Ordinal)
            ? PipeOptions.Asynchronous
            : AsyncCurrentUserPipeOptions;

    public string PipeName { get; }

    public bool IsConnected => _namedPipeClientStream.IsConnected;

    internal void AllowCooperativeConnectionLoss()
        => Volatile.Write(ref _exitProcessOnConnectionLoss, false);

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        // Stryker disable once Boolean: continuation scheduling does not change connection completion.
        await _namedPipeClientStream.ConnectAsync(cancellationToken).ConfigureAwait(false);

#if !NET
        // .NET validates the pipe owner itself when PipeOptions.CurrentUserOnly is passed. .NET Framework has
        // no such option, so refuse to talk to a pipe that another identity created. AppContainer-local pipes
        // are owned by the controller outside the container and are protected by their DACL instead.
        if (NamedPipeServerSecurity.RequiresManualCurrentUserOnlyEnforcement
            && !PipeName.StartsWith(NamedPipeServerSecurity.SandboxedApplicationPipeNamePrefix, StringComparison.Ordinal))
        {
            try
            {
                NamedPipeServerSecurity.EnsurePipeIsOwnedByCurrentUser(_namedPipeClientStream.SafePipeHandle, PipeName);
            }
            catch
            {
                _namedPipeClientStream.Dispose();
                throw;
            }
        }
#endif
    }

    public async Task<TResponse> RequestReplyAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken)
       where TRequest : IRequest
       where TResponse : IResponse
    {
        // Stryker disable once Boolean: continuation scheduling does not change semaphore acquisition.
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_requestCancelled)
            {
                throw new InvalidOperationException($"Pipe '{PipeName}' cannot be reused after a request was cancelled.");
            }

            INamedPipeSerializer requestNamedPipeSerializer = GetSerializer(typeof(TRequest));

            // Serialize and send the request
            try
            {
                // Stryker disable once Boolean: continuation scheduling does not change the request bytes.
                // A reply already proves the peer consumed the request; WaitForPipeDrain is synchronous and cannot be cancelled.
                await WriteMessageAsync(_namedPipeClientStream, requestNamedPipeSerializer, request, cancellationToken, waitForPipeDrain: false).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // The server disconnected while we were writing the request. Mirror the read-EOF handling
                // below: if we cannot deliver the request there's no way to recover, so exit abnormally
                // instead of surfacing a raw IPC error to the caller.
                if (!Volatile.Read(ref _exitProcessOnConnectionLoss))
                {
                    // Let the caller observe the disconnect and react cooperatively.
                    throw;
                }

                _environment.Exit((int)ExitCode.GenericFailure);
                throw;
            }

            // Read the response
            // Stryker disable once Boolean: continuation scheduling does not change the response.
            object? response = await ReadNextMessageAsync(_namedPipeClientStream, cancellationToken).ConfigureAwait(false);
            if (response is null)
            {
                // We are reading a message response.
                // If we cannot get a response, there is no way we can recover and continue executing.
                // This can happen if the other processes gets killed or crashes while while it's sending the response.
                // This is especially important for 'dotnet test', where the user can simply kill the dotnet.exe process themselves.
                // In that case, we want the MTP process to also die.
                // Exit code 1 indicates abnormal termination due to IPC connection loss.
                if (!Volatile.Read(ref _exitProcessOnConnectionLoss))
                {
                    // Surface a dropped connection so the caller can react instead of killing the test host.
                    throw new IOException($"Pipe '{PipeName}' was closed by the server before a response was received.");
                }

                // Surface a diagnostic on stderr so the user has a chance to understand why this process is exiting.
                // We deliberately use Console.Error (and not stdout) to avoid corrupting any machine-readable output
                // that may be flowing through stdout.
                try
                {
                    string message = $"[NamedPipeClient] Pipe '{PipeName}' was closed by the server before a response was received. The peer process likely exited or was killed. Terminating with exit code {(int)ExitCode.GenericFailure}.";
#if NETCOREAPP
                    // Stryker disable once Boolean: Continuation scheduling does not affect the diagnostic or exit behavior.
                    await Console.Error.WriteLineAsync(message.AsMemory(), CancellationToken.None).ConfigureAwait(false);
#else
                    await Console.Error.WriteLineAsync(message).ConfigureAwait(false);
#endif
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or NotSupportedException or ArgumentException or OperationCanceledException)
                {
                    // Best-effort diagnostic only; never let logging failures shadow the original problem.
                }

                _environment.Exit((int)ExitCode.GenericFailure);

                // _environment.Exit normally terminates the process and never returns. Guard against
                // alternate IEnvironment implementations (e.g. tests) that don't terminate by throwing
                // explicitly — otherwise we would fall through to the cast below and return null.
                throw new InvalidOperationException($"Pipe '{PipeName}' was closed by the server before a response was received.");
            }

            return (TResponse)response!;
        }
        catch (OperationCanceledException)
        {
            // A partial frame or a late reply would corrupt the next request/reply exchange.
            _requestCancelled = true;
            throw;
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose()
    {
        // Stryker disable once Block: every owned resource below has idempotent disposal.
        if (_disposed)
        {
            // Stryker disable once Statement: every owned resource below also has idempotent disposal.
            return;
        }

        _lock.Dispose();
        DisposeBuffers();
        _namedPipeClientStream.Dispose();
        // Stryker disable once Boolean: Repeated disposal is safe because every owned resource has idempotent disposal.
        _disposed = true;
    }
}
