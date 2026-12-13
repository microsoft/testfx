// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions.CommandLine;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.IPC;
using Microsoft.Testing.Platform.IPC.Models;
using Microsoft.Testing.Platform.IPC.Serializers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.ServerMode;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.Tools;

namespace Microsoft.Testing.Platform;

internal sealed partial class DotnetTestConnection : IPushOnlyProtocol, IDisposable
{
    private const int MaximumLocalArtifactTransferChunkBytes = 1024 * 1024;
    private const int MaximumLocalArtifactTransferFileCount = 10_000;

    private readonly CommandLineHandler _commandLineHandler;
    private readonly IEnvironment _environment;
    private readonly ITestApplicationModuleInfo _testApplicationModuleInfo;
    private readonly ITestApplicationCancellationTokenSource _cancellationTokenSource;
    private readonly ILogger _logger;
#if NET9_0_OR_GREATER
    private readonly Lock _artifactTransferLock = new();
#else
    private readonly object _artifactTransferLock = new();
#endif

    private IClient? _transportClient;
    private DotnetTestTransportKind _transportKind;

    private NamedPipeClient? _serverControlPipeClient;
    private DotnetTestHttpClient? _serverControlHttpClient;
    private Task? _serverControlListenerTask;
    private Task? _serverControlReadyTask;
    private CancellationTokenSource? _serverControlListenerCts;
    private string? _serverControlPipeName;
    private string? _serverControlTransport;
    private int _cancelRequested;
    private int _fileArtifactTransferMaxChunkBytes;
    private long _fileArtifactTransferMaxFileBytes;
    private long _fileArtifactTransferMaxModuleBytes;
    private long _reservedArtifactTransferBytes;
    private int _fileArtifactTransferMaxFileCount;
    private int _reservedArtifactTransferFileCount;
    private int _artifactTransferUnsupportedWarningEmitted;
    private bool _isTestInProgressSupported;

    public static string InstanceId { get; } = Guid.NewGuid().ToString("N");

    string IPushOnlyProtocol.InstanceId => InstanceId;

    public DotnetTestConnection(CommandLineHandler commandLineHandler, IEnvironment environment, ITestApplicationModuleInfo testApplicationModuleInfo, ITestApplicationCancellationTokenSource cancellationTokenSource)
        : this(commandLineHandler, environment, testApplicationModuleInfo, cancellationTokenSource, new NopLogger())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DotnetTestConnection"/> class with a logger for low-noise
    /// diagnostics of the control-pipe connect/listen/cancel/exit paths.
    /// </summary>
    public DotnetTestConnection(CommandLineHandler commandLineHandler, IEnvironment environment, ITestApplicationModuleInfo testApplicationModuleInfo, ITestApplicationCancellationTokenSource cancellationTokenSource, ILogger logger)
    {
        _commandLineHandler = commandLineHandler;
        _environment = environment;
        _testApplicationModuleInfo = testApplicationModuleInfo;
        _cancellationTokenSource = cancellationTokenSource;
        _logger = logger;
    }

    public bool IsServerMode => _transportClient?.IsConnected == true;

    public Task<IPushOnlyProtocolConsumer> GetDataConsumerAsync()
        => Task.FromResult((IPushOnlyProtocolConsumer)new DotnetTestDataConsumer(this, _environment));

    public async Task AfterCommonServiceSetupAsync()
    {
        if (_commandLineHandler.HasDotnetTestServerOption()
            && _commandLineHandler.TryGetDotnetTestTransport(out DotnetTestTransportKind transport))
        {
            // The execution id is used to identify the test execution
            // We are storing it as an env var so that it can be read by the test host, test host controller and the test host orchestrator
            // If it already exists, we don't overwrite it
            if (RoslynString.IsNullOrEmpty(_environment.GetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_DOTNETTEST_EXECUTIONID)))
            {
                _environment.SetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_DOTNETTEST_EXECUTIONID, Guid.NewGuid().ToString("N"));
            }

            _transportKind = transport;
            _transportClient = transport switch
            {
                DotnetTestTransportKind.Http => CreateHttpClient(),
                DotnetTestTransportKind.NamedPipe when !OperatingSystem.IsBrowser() && !OperatingSystem.IsWasi() => CreateNamedPipeClient(),
                DotnetTestTransportKind.NamedPipe => throw new PlatformNotSupportedException("The dotnet test named-pipe transport is not supported on WebAssembly."),
                _ => throw ApplicationStateGuard.Unreachable(),
            };

            ((NamedPipeBase)_transportClient).RegisterAllSerializers();

            await _transportClient.ConnectAsync(_cancellationTokenSource.CancellationToken).ConfigureAwait(false);
        }
    }

    [UnsupportedOSPlatform("browser")]
    [UnsupportedOSPlatform("wasi")]
    private NamedPipeClient CreateNamedPipeClient()
    {
        ApplicationStateGuard.Ensure(_commandLineHandler.TryGetOptionArgumentList(PlatformCommandLineProvider.DotNetTestPipeOptionKey, out string[]? arguments));
        return new NamedPipeClient(arguments[0], _environment);
    }

    private DotnetTestHttpClient CreateHttpClient()
    {
        ApplicationStateGuard.Ensure(_commandLineHandler.TryGetOptionArgumentList(PlatformCommandLineProvider.DotNetTestHttpEndpointOptionKey, out string[]? endpointArguments));
        ApplicationStateGuard.Ensure(_commandLineHandler.TryGetOptionArgumentList(PlatformCommandLineProvider.DotNetTestHttpTokenOptionKey, out string[]? tokenArguments));
        return new DotnetTestHttpClient(new Uri(endpointArguments[0], UriKind.Absolute), tokenArguments[0]);
    }

    public async Task HelpInvokedAsync()
    {
        IClient transportClient = _transportClient
            ?? throw new InvalidOperationException("The dotnet test transport client is not connected.");

        List<CommandLineOptionMessage> commandLineHelpOptions = [];
        foreach (ICommandLineOptionsProvider commandLineOptionProvider in _commandLineHandler.CommandLineOptionsProviders)
        {
            if (commandLineOptionProvider is IToolCommandLineOptionsProvider)
            {
                continue;
            }

            foreach (CommandLineOption commandLineOption in commandLineOptionProvider.GetCommandLineOptions())
            {
                commandLineHelpOptions.Add(new CommandLineOptionMessage(
                    commandLineOption.Name,
                    commandLineOption.Description,
                    commandLineOption.IsHidden,
                    commandLineOption.IsBuiltIn,
                    commandLineOptionProvider.Uid,
                    commandLineOption.Arity.Min,
                    commandLineOption.Arity.Max));
            }
        }

        await transportClient.RequestReplyAsync<CommandLineOptionMessages, VoidResponse>(new CommandLineOptionMessages(_testApplicationModuleInfo.GetCurrentTestApplicationFullPath(), [.. commandLineHelpOptions.OrderBy(option => option.Name)]), _cancellationTokenSource.CancellationToken).ConfigureAwait(false);
    }

    public bool IsIDE { get; private set; }

    // True once the handshake negotiated protocol version 1.2.0 or later, which is when the SDK is
    // able to receive AzureDevOpsLogMessage forwards. The host gates forwarding on this so an older
    // SDK (1.0.0/1.1.0) never receives an unknown message id.
    public bool IsLogForwardingSupported { get; private set; }

    // True once the handshake negotiated protocol version 1.3.0 or later, which is when the SDK is able to
    // receive generic DisplayMessage forwards (warning/error host diagnostics). The host gates forwarding on this
    // so an older SDK (<= 1.2.0) never receives an unknown message id.
    public bool IsDisplayMessageForwardingSupported { get; private set; }

    // True once the SDK advertised a reverse "server control" pipe name in its handshake reply. When set, the
    // test host opens a NamedPipeClient to that pipe and parks a long-poll so the SDK can push a
    // ServerControlMessage (e.g. CancelSession) at any time. The feature is gated on the presence of the handshake
    // property (a capability), not on the negotiated version string, so an older SDK simply never enables it.
    public bool IsServerControlChannelSupported { get; private set; }

    private bool IsFileArtifactTransferSupported { get; set; }

    public bool IsRequiredArtifactPostProcessingSupported { get; private set; }

    public bool IsCoverageSummarySupported { get; private set; }

    // True once the SDK replied with TestProgressSupported=true over a compatible base protocol. Only then does the
    // host send TestProgressSnapshot, so a peer that does not know serializer id 20 never receives it.
    public bool IsTestProgressSupported { get; private set; }

    public async Task<bool> IsCompatibleProtocolAsync(string hostType, IReadOnlyDictionary<byte, string>? additionalHandshakeProperties = null)
    {
        IClient transportClient = _transportClient
            ?? throw new InvalidOperationException("The dotnet test transport client is not connected.");

        string supportedProtocolVersions = ProtocolConstants.SupportedVersions;
        Dictionary<byte, string> properties = new()
        {
            { HandshakeMessagePropertyNames.PID, _environment.ProcessId.ToString(CultureInfo.InvariantCulture) },
            { HandshakeMessagePropertyNames.Architecture, RuntimeInformation.ProcessArchitecture.ToString() },
            { HandshakeMessagePropertyNames.Framework, RuntimeInformation.FrameworkDescription },
            { HandshakeMessagePropertyNames.OS, RuntimeInformation.OSDescription },
            { HandshakeMessagePropertyNames.SupportedProtocolVersions, supportedProtocolVersions },
            { HandshakeMessagePropertyNames.HostType, hostType },
            { HandshakeMessagePropertyNames.ModulePath, _testApplicationModuleInfo?.GetCurrentTestApplicationFullPath() ?? string.Empty },
            { HandshakeMessagePropertyNames.ExecutionId,  _environment.GetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_DOTNETTEST_EXECUTIONID) ?? string.Empty },
            { HandshakeMessagePropertyNames.InstanceId, InstanceId },
            { HandshakeMessagePropertyNames.ExecutionMode, GetExecutionMode() },
            { HandshakeMessagePropertyNames.CoverageSummaryVersion, ProtocolConstants.CoverageSummaryVersion },
        };

        if (hostType is HandshakeMessageHostTypes.TestHost or HandshakeMessageHostTypes.ServerTestHost)
        {
            properties.Add(HandshakeMessagePropertyNames.AttemptNumber, GetAttemptNumber());
        }

        if (hostType is HandshakeMessageHostTypes.TestHost or HandshakeMessageHostTypes.ServerTestHost or HandshakeMessageHostTypes.TestHostOrchestrator
            && TargetFrameworkParser.GetTargetFrameworkFromAssembly(Assembly.GetEntryAssembly()) is { } targetFramework)
        {
            properties.Add(HandshakeMessagePropertyNames.TargetFramework, targetFramework);
        }

        if (additionalHandshakeProperties is not null)
        {
            foreach (KeyValuePair<byte, string> property in additionalHandshakeProperties)
            {
                if (property.Key == HandshakeMessagePropertyNames.InvocationLifetimeHandlers
                    && _transportKind != DotnetTestTransportKind.NamedPipe)
                {
                    continue;
                }

                properties[property.Key] = property.Value;
            }
        }

        HandshakeMessage handshakeMessage = new(properties);

        IsCoverageSummarySupported = false;
        _isTestInProgressSupported = false;
        IsTestProgressSupported = false;
        IsInvocationLifetimeCoordinationAccepted = false;
        HandshakeMessage response = await transportClient.RequestReplyAsync<HandshakeMessage, HandshakeMessage>(handshakeMessage, _cancellationTokenSource.CancellationToken).ConfigureAwait(false);

        IsIDE = response.Properties?.TryGetValue(HandshakeMessagePropertyNames.IsIDE, out string? isIDEValue) == true &&
            bool.TryParse(isIDEValue, out bool isIDE) &&
            isIDE;
        IsRequiredArtifactPostProcessingSupported =
            response.Properties?.TryGetValue(HandshakeMessagePropertyNames.RequiredPostProcessingSupported, out string? requiredPostProcessingValue) is true
            && bool.TryParse(requiredPostProcessingValue, out bool requiredPostProcessingSupported)
            && requiredPostProcessingSupported;

        if (_transportKind == DotnetTestTransportKind.NamedPipe
            && response.Properties?.TryGetValue(HandshakeMessagePropertyNames.ServerControlPipeName, out string? serverControlPipeName) is true &&
            !RoslynString.IsNullOrEmpty(serverControlPipeName))
        {
            _serverControlPipeName = serverControlPipeName;
            IsServerControlChannelSupported = true;
        }
        else if (_transportKind == DotnetTestTransportKind.Http
            && response.Properties?.TryGetValue(HandshakeMessagePropertyNames.ServerControlTransport, out string? serverControlTransport) is true
            && serverControlTransport == ServerControlTransports.Http)
        {
            _serverControlTransport = serverControlTransport;
            IsServerControlChannelSupported = true;
        }

        int advertisedMaxChunkBytes = 0;
        IsFileArtifactTransferSupported =
            _transportKind == DotnetTestTransportKind.Http
            && response.Properties?.TryGetValue(HandshakeMessagePropertyNames.FileArtifactTransfer, out string? artifactTransfer) is true
            && artifactTransfer == FileArtifactTransferCapabilities.ChunkedV1
            && TryReadPositiveInt32(response, HandshakeMessagePropertyNames.FileArtifactTransferMaxChunkBytes, out advertisedMaxChunkBytes)
            && TryReadPositiveInt64(response, HandshakeMessagePropertyNames.FileArtifactTransferMaxFileBytes, out _fileArtifactTransferMaxFileBytes)
            && TryReadPositiveInt64(response, HandshakeMessagePropertyNames.FileArtifactTransferMaxModuleBytes, out _fileArtifactTransferMaxModuleBytes);
        if (IsFileArtifactTransferSupported)
        {
            _fileArtifactTransferMaxChunkBytes = Math.Min(
                advertisedMaxChunkBytes,
                MaximumLocalArtifactTransferChunkBytes);
            _fileArtifactTransferMaxFileCount =
                TryReadPositiveInt32(
                    response,
                    HandshakeMessagePropertyNames.FileArtifactTransferMaxFileCount,
                    out int advertisedMaxFileCount)
                    ? Math.Min(advertisedMaxFileCount, MaximumLocalArtifactTransferFileCount)
                    : MaximumLocalArtifactTransferFileCount;
        }

        if (response.Properties?.TryGetValue(HandshakeMessagePropertyNames.SupportedProtocolVersions, out string? protocolVersion) is true)
        {
            bool isCompatible = IsVersionCompatible(protocolVersion, supportedProtocolVersions);
            bool versionParsed = Version.TryParse(protocolVersion, out Version? negotiatedVersion);
            IsLogForwardingSupported = isCompatible && versionParsed && negotiatedVersion >= new Version(1, 2, 0);
            IsDisplayMessageForwardingSupported = isCompatible && versionParsed && negotiatedVersion >= new Version(1, 3, 0);
            IsCoverageSummarySupported = isCompatible
                && properties.TryGetValue(HandshakeMessagePropertyNames.CoverageSummaryVersion, out string? advertisedCoverageVersion)
                && advertisedCoverageVersion == ProtocolConstants.CoverageSummaryVersion
                && response.Properties.TryGetValue(HandshakeMessagePropertyNames.CoverageSummaryVersion, out string? coverageVersion)
                && coverageVersion == ProtocolConstants.CoverageSummaryVersion;
            _isTestInProgressSupported = isCompatible
                && response.Properties.TryGetValue(HandshakeMessagePropertyNames.TestInProgressSupported, out string? progressSupported)
                && bool.TryParse(progressSupported, out bool supportsProgress)
                && supportsProgress;
            IsTestProgressSupported = isCompatible
                && response.Properties.TryGetValue(HandshakeMessagePropertyNames.TestProgressSupported, out string? testProgressSupported)
                && bool.TryParse(testProgressSupported, out bool supportsTestProgress)
                && supportsTestProgress;
            IsInvocationLifetimeCoordinationAccepted = _transportKind == DotnetTestTransportKind.NamedPipe
                && IsInvocationLifetimeCoordinationAcknowledged(
                    isCompatible,
                    versionParsed,
                    negotiatedVersion,
                    IsServerControlChannelSupported,
                    properties.ContainsKey(HandshakeMessagePropertyNames.InvocationLifetimeHandlers),
                    response.Properties);
            if (IsInvocationLifetimeCoordinationAccepted && !OperatingSystem.IsBrowser() && !OperatingSystem.IsWasi()
                && _transportClient is NamedPipeClient ownerClient)
            {
                // The accepted owner must get a chance to release resources if the SDK disappears.
                ownerClient.AllowCooperativeConnectionLoss();
            }

            return isCompatible;
        }

        return false;
    }

    private string GetExecutionMode()
        => _commandLineHandler.ParseResult.HasTool
            ? HandshakeMessageExecutionModes.Tool
            : _commandLineHandler.IsHelpInvoked()
            ? HandshakeMessageExecutionModes.Help
            : _commandLineHandler.IsOptionSet(PlatformCommandLineProvider.DiscoverTestsOptionKey)
                ? HandshakeMessageExecutionModes.Discover
                : HandshakeMessageExecutionModes.Run;

    private string GetAttemptNumber()
    {
        string? value = _environment.GetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_DOTNETTEST_ATTEMPTNUMBER);
        return RoslynString.IsNullOrEmpty(value)
            ? "1"
            : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int attemptNumber) && attemptNumber >= 1
                ? attemptNumber.ToString(CultureInfo.InvariantCulture)
                : throw new InvalidOperationException($"Environment variable '{EnvironmentVariableConstants.TESTINGPLATFORM_DOTNETTEST_ATTEMPTNUMBER}' must contain a positive integer.");
    }

    public static bool IsVersionCompatible(string protocolVersion, string supportedProtocolVersions) => supportedProtocolVersions.Split(';').Contains(protocolVersion);

    private async Task ConnectAndListenForHttpServerControlAsync(
        DotnetTestHttpClient controlClient,
        Func<CancellationToken, Task> onCancelSessionRequestedAsync,
        CancellationToken cancellationToken)
    {
        try
        {
            await controlClient.ConnectAsync(cancellationToken).ConfigureAwait(false);
            while (!cancellationToken.IsCancellationRequested)
            {
                IResponse response = await controlClient.RequestReplyAsync<WaitForServerControlRequest, IResponse>(
                    WaitForServerControlRequest.CachedInstance,
                    cancellationToken).ConfigureAwait(false);

                if (response is ServerControlMessage { Kind: ServerControlKinds.CancelSession })
                {
                    await RequestCancelOnceAsync(onCancelSessionRequestedAsync).ConfigureAwait(false);
                    return;
                }

                if (response is ServerControlMessage { Kind: ServerControlKinds.CloseChannel })
                {
                    return;
                }

                if (response is VoidResponse)
                {
                    // The SDK bounds each long poll and returns VoidResponse when no command is pending.
                    // Yield before parking the next request so a broken peer cannot create a tight loop.
                    await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await TryLogAsync(LogLevel.Trace, "The HTTP server-control listener stopped: shutdown requested.").ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            await RequestCancelOnceAsync(onCancelSessionRequestedAsync).ConfigureAwait(false);
            await TryLogAsync(LogLevel.Debug, $"The HTTP server-control listener failed while the session was live; ensuring cooperative cancellation: {ex}").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await TryLogAsync(LogLevel.Trace, $"The HTTP server-control listener observed a shutdown race: {ex}").ConfigureAwait(false);
        }
    }

    private async Task<FileArtifactMessages?> PrepareFileArtifactsAsync(
        IClient transportClient,
        FileArtifactMessages fileArtifactMessages,
        CancellationToken cancellationToken)
    {
        if (_transportKind != DotnetTestTransportKind.Http)
        {
            return fileArtifactMessages;
        }

        if (!IsFileArtifactTransferSupported)
        {
            if (Interlocked.Exchange(ref _artifactTransferUnsupportedWarningEmitted, 1) == 0)
            {
                await ReportArtifactTransferWarningAsync(
                    transportClient,
                    "The dotnet test HTTP peer does not support remote test-host artifact export. Test-host-local artifact paths will not be reported as host artifacts.",
                    cancellationToken).ConfigureAwait(false);
            }

            return null;
        }

        List<FileArtifactMessage> exportedArtifacts = [];
        foreach (FileArtifactMessage artifact in fileArtifactMessages.FileArtifacts)
        {
            string fullPath = await ExportArtifactPathAsync(
                transportClient,
                fileArtifactMessages.ExecutionId,
                fileArtifactMessages.InstanceId,
                artifact.FullPath,
                cancellationToken).ConfigureAwait(false);

            string[]? inputArtifactPaths = null;
            if (artifact.InputArtifactPaths is { Length: > 0 })
            {
                inputArtifactPaths = new string[artifact.InputArtifactPaths.Length];
                for (int i = 0; i < artifact.InputArtifactPaths.Length; i++)
                {
                    string exportedInput = await ExportArtifactPathAsync(
                        transportClient,
                        fileArtifactMessages.ExecutionId,
                        fileArtifactMessages.InstanceId,
                        artifact.InputArtifactPaths[i],
                        cancellationToken).ConfigureAwait(false);
                    inputArtifactPaths[i] = exportedInput;
                }
            }

            exportedArtifacts.Add(artifact with
            {
                FullPath = fullPath,
                InputArtifactPaths = inputArtifactPaths,
            });
        }

        return exportedArtifacts.Count == 0
            ? null
            : fileArtifactMessages with { FileArtifacts = [.. exportedArtifacts] };
    }

    private Task<string> ExportArtifactPathAsync(
        IClient transportClient,
        string? executionId,
        string? instanceId,
        string? path,
        CancellationToken cancellationToken)
        => RoslynString.IsNullOrEmpty(path)
            ? FailArtifactTransferAsync(
                transportClient,
                "A test-host artifact cannot be exported because its path is empty.",
                cancellationToken)
            : ExportArtifactPathCoreAsync(
                transportClient,
                executionId,
                instanceId,
                path,
                cancellationToken);

    private async Task<string> ExportArtifactPathCoreAsync(
        IClient transportClient,
        string? executionId,
        string? instanceId,
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                return await FailArtifactTransferAsync(
                    transportClient,
                    $"Test-host artifact '{path}' could not be exported because it does not exist.",
                    cancellationToken).ConfigureAwait(false);
            }

            long fileLength = file.Length;
            if (fileLength > _fileArtifactTransferMaxFileBytes)
            {
                return await FailArtifactTransferAsync(
                    transportClient,
                    $"Test-host artifact '{path}' is {fileLength} bytes, exceeding the peer's {_fileArtifactTransferMaxFileBytes}-byte per-file export limit.",
                    cancellationToken).ConfigureAwait(false);
            }

            bool reserved = false;
            bool fileCountLimitReached = false;
            lock (_artifactTransferLock)
            {
                fileCountLimitReached = _reservedArtifactTransferFileCount >= _fileArtifactTransferMaxFileCount;
                if (!fileCountLimitReached
                    && _reservedArtifactTransferBytes <= _fileArtifactTransferMaxModuleBytes - fileLength)
                {
                    _reservedArtifactTransferBytes += fileLength;
                    _reservedArtifactTransferFileCount++;
                    reserved = true;
                }
            }

            if (!reserved)
            {
                return await FailArtifactTransferAsync(
                    transportClient,
                    fileCountLimitReached
                        ? $"Test-host artifact '{path}' was not exported because the peer's {_fileArtifactTransferMaxFileCount}-file per-module export limit was reached."
                        : $"Test-host artifact '{path}' was not exported because the peer's {_fileArtifactTransferMaxModuleBytes}-byte per-module export limit was reached.",
                    cancellationToken).ConfigureAwait(false);
            }

            bool committed = false;
            try
            {
                string transferId = Guid.NewGuid().ToString("N");
                long offset = 0;
                using FileStream stream = file.OpenRead();
                do
                {
                    int chunkLength = (int)Math.Min(_fileArtifactTransferMaxChunkBytes, fileLength - offset);
                    byte[] data = new byte[chunkLength];
                    int bytesRead = 0;
                    while (bytesRead < data.Length)
                    {
                        int read = await stream.ReadAsync(
                            data,
                            bytesRead,
                            data.Length - bytesRead,
                            cancellationToken).ConfigureAwait(false);
                        if (read == 0)
                        {
                            throw new EndOfStreamException($"Test-host artifact '{path}' ended before its declared length.");
                        }

                        bytesRead += read;
                    }

                    bool isFinal = offset + bytesRead == fileLength;
                    var request = new FileArtifactTransferRequest(
                        executionId,
                        instanceId,
                        transferId,
                        file.Name,
                        fileLength,
                        offset,
                        data,
                        isFinal);
                    FileArtifactTransferResponse response =
                        await transportClient.RequestReplyAsync<FileArtifactTransferRequest, FileArtifactTransferResponse>(
                            request,
                            cancellationToken).ConfigureAwait(false);
                    if (!RoslynString.IsNullOrEmpty(response.Error))
                    {
                        return await FailArtifactTransferAsync(
                            transportClient,
                            $"Test-host artifact '{path}' was rejected by the dotnet test peer: {response.Error}",
                            cancellationToken).ConfigureAwait(false);
                    }

                    long expectedNextOffset = offset + bytesRead;
                    if (response.NextOffset != expectedNextOffset)
                    {
                        return await FailArtifactTransferAsync(
                            transportClient,
                            $"Test-host artifact '{path}' export stopped because the peer acknowledged offset {response.NextOffset} instead of {expectedNextOffset}.",
                            cancellationToken).ConfigureAwait(false);
                    }

                    offset = expectedNextOffset;
                    if (isFinal)
                    {
                        if (RoslynString.IsNullOrEmpty(response.FullPath))
                        {
                            return await FailArtifactTransferAsync(
                                transportClient,
                                $"Test-host artifact '{path}' export completed without a committed host path.",
                                cancellationToken).ConfigureAwait(false);
                        }

                        committed = true;
                        return response.FullPath;
                    }
                }
                while (offset < fileLength);
            }
            finally
            {
                if (!committed)
                {
                    lock (_artifactTransferLock)
                    {
                        _reservedArtifactTransferBytes -= fileLength;
                        _reservedArtifactTransferFileCount--;
                    }
                }
            }

            return await FailArtifactTransferAsync(
                transportClient,
                $"Test-host artifact '{path}' export ended without a final acknowledgment.",
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ArtifactTransferException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw await CreateArtifactTransferExceptionAsync(
                transportClient,
                $"Test-host artifact '{path}' could not be exported: {ex.Message}",
                cancellationToken,
                ex).ConfigureAwait(false);
        }
    }

    private async Task<string> FailArtifactTransferAsync(
        IClient transportClient,
        string message,
        CancellationToken cancellationToken)
        => throw await CreateArtifactTransferExceptionAsync(
            transportClient,
            message,
            cancellationToken,
            innerException: null).ConfigureAwait(false);

    private async Task<ArtifactTransferException> CreateArtifactTransferExceptionAsync(
        IClient transportClient,
        string message,
        CancellationToken cancellationToken,
        Exception? innerException)
    {
        await TryLogAsync(LogLevel.Error, message).ConfigureAwait(false);
        if (IsDisplayMessageForwardingSupported)
        {
            await transportClient.RequestReplyAsync<DisplayMessage, VoidResponse>(
                new DisplayMessage(
                    _environment.GetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_DOTNETTEST_EXECUTIONID),
                    InstanceId,
                    DisplayMessageLevels.Error,
                    message),
                cancellationToken).ConfigureAwait(false);
        }

        return new ArtifactTransferException(message, innerException);
    }

    private async Task ReportArtifactTransferWarningAsync(
        IClient transportClient,
        string message,
        CancellationToken cancellationToken)
    {
        await TryLogAsync(LogLevel.Warning, message).ConfigureAwait(false);
        if (IsDisplayMessageForwardingSupported)
        {
            await transportClient.RequestReplyAsync<DisplayMessage, VoidResponse>(
                new DisplayMessage(
                    _environment.GetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_DOTNETTEST_EXECUTIONID),
                    InstanceId,
                    DisplayMessageLevels.Warning,
                    message),
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool TryReadPositiveInt32(HandshakeMessage response, byte propertyName, out int value)
    {
        value = 0;
        return response.Properties?.TryGetValue(propertyName, out string? text) is true
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && value > 0;
    }

    private static bool TryReadPositiveInt64(HandshakeMessage response, byte propertyName, out long value)
    {
        value = 0;
        return response.Properties?.TryGetValue(propertyName, out string? text) is true
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && value > 0;
    }

    private sealed class ArtifactTransferException : Exception
    {
        public ArtifactTransferException(string message, Exception? innerException)
            : base(message, innerException)
        {
        }
    }
}
