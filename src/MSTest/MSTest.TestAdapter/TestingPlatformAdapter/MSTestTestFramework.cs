// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.Telemetry;
using Microsoft.Testing.Platform.TestHost;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Extensions;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Resources;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.TestingPlatformAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;

using CreateTestSessionContext = Microsoft.Testing.Platform.Extensions.TestFramework.CreateTestSessionContext;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// A native Microsoft.Testing.Platform (MTP) test framework for MSTest. It does not derive from the VSTest bridge
/// and it no longer routes through the VSTest <c>MSTestDiscoverer</c> / <c>MSTestExecutor</c> classes: it handles the
/// MTP discovery/run requests directly, builds the run context, filter and runsettings natively
/// (see <see cref="MSTestRunContext"/> / <see cref="MSTestDiscoveryContext"/> / <see cref="MSTestRunSettings"/>),
/// publishes test nodes through the native <see cref="MtpUnitTestElementSink"/> / <see cref="MtpTestResultRecorder"/>,
/// and drives discovery/execution through the platform-agnostic <see cref="MSTestEngine"/>.
/// </summary>
[SuppressMessage("ApiDesign", "RS0030:Do not use banned APIs", Justification = "We can use MTP from this folder")]
[StackTraceHidden]
internal sealed class MSTestTestFramework : ITestFramework, IDataProducer, IDisposable
{
#pragma warning disable IDE0028 // ConditionalWeakTable does not support collection expressions for the net462 target.
    private static readonly ConditionalWeakTable<MSTestExtension, RunSettingsWarningState> RunSettingsWarningStates = new();
#pragma warning restore IDE0028

    private readonly MSTestExtension _extension;
    private readonly Func<IEnumerable<Assembly>> _getTestAssemblies;
    private readonly IServiceProvider _serviceProvider;
    private readonly RunSettingsWarningState _runSettingsWarningState;
    private readonly ITrxReportCapability? _trxReportCapability;
    private readonly IMSTestOrderedTestExecutionCapability? _orderedExecutionCapability;
    private readonly PlatformServicesConfigurationAdapter _configuration;
    private readonly ILoggerFactory _loggerFactory;
    private readonly MSTestGracefulStopTestExecutionCapability _gracefulStopCapability;
    private readonly string _resultFilesStagingDirectory;
    private readonly CountdownEvent _incomingRequestCounter = new(1);
    private int _nextResultFileStagingDirectory;
    private int _resultFilesStagingDirectoryCreated;
    private int _hasDurableResultFiles;
    private bool? _isTrxEnabled;
    private bool _isDisposed;
    private SessionUid? _sessionUid;

    public MSTestTestFramework(MSTestExtension extension, Func<IEnumerable<Assembly>> getTestAssemblies,
        IServiceProvider serviceProvider, ITestFrameworkCapabilities capabilities)
    {
        _extension = extension;
        _runSettingsWarningState = RunSettingsWarningStates.GetValue(extension, static _ => new());
        _getTestAssemblies = getTestAssemblies;
        _serviceProvider = serviceProvider;
        _trxReportCapability = capabilities.GetCapability<ITrxReportCapability>();
        _orderedExecutionCapability = capabilities.GetCapability<IOrderedTestExecutionCapability>() as IMSTestOrderedTestExecutionCapability;
        _configuration = new(serviceProvider.GetConfiguration());
        _loggerFactory = serviceProvider.GetRequiredService<ILoggerFactory>();
        _gracefulStopCapability = (MSTestGracefulStopTestExecutionCapability)capabilities.GetCapability<IGracefulStopTestExecutionCapability>()!;
        // Retained roots need more entropy than a temporary cache without excessive legacy path growth.
        _resultFilesStagingDirectory = Path.Combine(
            Path.GetFullPath(serviceProvider.GetConfiguration().GetTestResultDirectory()),
            $"MSTest-{Guid.NewGuid().ToString("N")[..20]}");
        ((Microsoft.Testing.Platform.Services.ServiceProvider)serviceProvider)
            .AddService(new ResultFilesStagingDirectoryCleanup(CleanupResultFilesStagingDirectory));
        PlatformServiceProvider.Instance.AdapterTraceLogger = new MTPTraceLogger(_loggerFactory.CreateLogger("mstest-trace"));
        _gracefulStopCapability.NotifyTestExecutionPending();

        // Let the engine emit fixture/test-method spans that nest under the platform's test-case spans. This is a
        // no-op unless the OpenTelemetry extension is registered.
        MSTestPlatformActivity.TryEnable(serviceProvider);
    }

    internal ITestClassInstanceFactory? TestClassInstanceFactory { get; set; }

    internal MSTestDiscoveryCache? DiscoveryCache { get; set; }

    public string Uid => _extension.Uid;

    public string Version => _extension.Version;

    public string DisplayName => _extension.DisplayName;

    public string Description => _extension.Description;

    public Type[] DataTypesProduced { get; } =
    [
        typeof(TestNodeUpdateMessage),
        typeof(TestProgressMessage),
        typeof(SessionFileArtifact),
    ];

    private bool IsTrxEnabled
        => _isTrxEnabled ??= _trxReportCapability is IMSTestTrxReportCapability internalCapability
            ? internalCapability.IsTrxEnabled
            : _trxReportCapability is { IsSupported: true };

    public Task<bool> IsEnabledAsync() => _extension.IsEnabledAsync();

    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();

        if (_sessionUid is not null)
        {
            throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, PlatformAdapterResources.VSTestBridgedTestFrameworkSessionAlreadyCreatedErrorMessage, _sessionUid.Value.Value));
        }

        _sessionUid = context.SessionUid;
        return Task.FromResult(new CreateTestSessionResult { IsSuccess = true });
    }

    public async Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context)
    {
        _incomingRequestCounter.Signal();
        await _incomingRequestCounter.WaitAsync(context.CancellationToken).ConfigureAwait(false);
        _sessionUid = null;
        return new CloseTestSessionResult { IsSuccess = true };
    }

    public async Task ExecuteRequestAsync(ExecuteRequestContext context)
    {
        _incomingRequestCounter.AddCount();
        try
        {
            switch (context.Request)
            {
                case DiscoverTestExecutionRequest discoverRequest:
                    await DiscoverTestsAsync(discoverRequest, context.MessageBus, context.CancellationToken).ConfigureAwait(false);
                    break;

                case RunTestExecutionRequest runRequest:
                    await RunTestsAsync(runRequest, context).ConfigureAwait(false);
                    break;

                default:
                    throw new NotSupportedException($"The native MSTest framework does not support requests of type '{context.Request.GetType()}'.");
            }
        }
        finally
        {
            _incomingRequestCounter.Signal();
            context.Complete();
        }
    }

    private async Task DiscoverTestsAsync(DiscoverTestExecutionRequest request, IMessageBus messageBus, CancellationToken cancellationToken)
    {
        if (Environment.GetEnvironmentVariable("MSTEST_DEBUG_DISCOVERTESTS") == "1" && !Debugger.IsAttached)
        {
            Debugger.Launch();
        }

        SessionUid sessionUid = _sessionUid!.Value;
        string[] assemblyPaths = GetAssemblyPaths();
        var handle = new MSTestFrameworkHandle(_serviceProvider.GetOutputDevice(), _extension, cancellationToken);
        MSTestRunSettings runSettings = CreateRunSettings(handle);
        var discoveryContext = new MSTestDiscoveryContext(_serviceProvider.GetCommandLineOptions(), runSettings, request.Filter);
        var elementSink = new MtpUnitTestElementSink(messageBus, this, sessionUid, IsTrxEnabled);

        // Call the platform-agnostic engine directly with neutral inputs; the native MTP path no longer routes
        // through the VSTest MSTestDiscoverer class. The MTP-specific filter provider evaluates the filter from the
        // neutral UnitTestElement model so this path never materializes a vstest TestCase (see #9769).
        var engine = new MSTestEngine(cancellationToken, CreateTelemetrySender(), CreateExecutionManager(filter: null))
        {
            TestClassInstanceFactory = TestClassInstanceFactory,
        };
        await engine.DiscoverAsync(
                assemblyPaths,
                runSettings.SettingsXml,
                handle.ToAdapterMessageLogger(),
                elementSink,
                new MtpTestElementFilterProvider(discoveryContext),
                _configuration,
                new TestSourceHandler(),
                isMTP: true)
            .ConfigureAwait(false);
    }

    private async Task RunTestsAsync(RunTestExecutionRequest request, ExecuteRequestContext context)
    {
        CancellationToken cancellationToken = context.CancellationToken;
        if (Environment.GetEnvironmentVariable("MSTEST_DEBUG_RUNTESTS") == "1" && !Debugger.IsAttached)
        {
            Debugger.Launch();
        }

        SessionUid sessionUid = _sessionUid!.Value;
        Assembly[] assemblies = [.. _getTestAssemblies()];
        string[] assemblyPaths = [.. assemblies.Select(GetAssemblyPath)];
        var handle = new MSTestFrameworkHandle(_serviceProvider.GetOutputDevice(), _extension, cancellationToken);
        MSTestRunSettings runSettings = CreateRunSettings(handle);
        var runContext = new MSTestRunContext(_serviceProvider.GetCommandLineOptions(), runSettings, request.Filter);

        // Call the platform-agnostic engine directly with neutral inputs; the native MTP path no longer routes
        // through the VSTest MSTestExecutor class. Results are published natively via MtpTestResultRecorder and the
        // MTP-specific filter provider evaluates the filter from the neutral UnitTestElement model so this path
        // never materializes a vstest TestCase (see #9769).
        _gracefulStopCapability.NotifyTestExecutionStarting();
        try
        {
            TestExecutionManager executionManager = CreateExecutionManager(request.Filter);
            string? enableCache = Environment.GetEnvironmentVariable(MSTestDiscoveryCache.EnableEnvironmentVariable);
            string? disableCache = Environment.GetEnvironmentVariable(MSTestDiscoveryCache.DisableEnvironmentVariable);
            if (executionManager.Partition is null
                && enableCache is "1" or "true"
                && disableCache is not ("1" or "true")
                && DiscoveryCache is { } cache
                && TestClassInstanceFactory is null
                // Match MTP's JSON-RPC protocol resolution, not its one-shot dotnet-test pipe.
                && _serviceProvider.GetCommandLineOptions().TryGetOptionArgumentList("server", out string[]? protocolName)
                && (protocolName is null || protocolName.Length == 0
                    || protocolName[0].Equals("jsonrpc", StringComparison.OrdinalIgnoreCase))
                && request.Filter is TestNodeUidListFilter uidFilter
                && uidFilter.TestNodeUids.All(uid => Guid.TryParse(uid.Value, out _)))
            {
                cache.SetSources(assemblyPaths);
                executionManager.UnitTestDiscovererFactory = sourceHandler
                    => cache.CreateDiscoverer(sourceHandler, assemblies, uidFilter.TestNodeUids, cancellationToken);
            }

            var engine = new MSTestEngine(cancellationToken, CreateTelemetrySender(), executionManager)
            {
                TestClassInstanceFactory = TestClassInstanceFactory,
            };
#pragma warning disable TPEXP // MSTest produces the experimental MTP progress message.
            executionManager.ProgressReporter = (completedUnits, totalUnits, isPlanSealed) =>
                context.MessageBus.PublishAsync(
                    this,
                    new TestProgressMessage(sessionUid, completedUnits, totalUnits, isPlanSealed));
#pragma warning restore TPEXP
            await engine.RunFromSourcesAsync(
                    assemblyPaths,
                    runSettings.SettingsXml,
                    runContext.TestRunDirectory,
                    handle.ToAdapterMessageLogger(),
                    settings => new MtpTestResultRecorder(
                        context,
                        this,
                        sessionUid,
                        IsTrxEnabled,
                        settings,
                        StageResultFiles),
                    new MtpTestElementFilterProvider(runContext),
                    _configuration,
                    new TestSourceHandler(),
                    isMTP: true)
                .ConfigureAwait(false);
        }
        finally
        {
            _gracefulStopCapability.NotifyTestExecutionCompleted();
        }
    }

    private TestExecutionManager CreateExecutionManager(ITestExecutionFilter? filter)
    {
        var executionManager = new TestExecutionManager();
        if (_orderedExecutionCapability is { IsEnabled: true } && filter is TestNodeUidListFilter orderedFilter)
        {
            // Replay of a recorded sequence: run exactly the listed tests, one at a time, in list order.
            var positions = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < orderedFilter.TestNodeUids.Length; i++)
            {
                string uid = orderedFilter.TestNodeUids[i].Value;
                if (!positions.ContainsKey(uid))
                {
                    positions[uid] = i;
                }
            }

            executionManager.ExplicitTestPosition = element
                => positions.TryGetValue(element.GetTestId().ToString(), out int position) ? position : null;
        }

        if (_serviceProvider.GetCommandLineOptions().TryGetOptionArgumentList(MSTestPartitionCommandLineOptionsProvider.PartitionOptionName, out string[]? arguments))
        {
            if (arguments is not [string value] || !TestPartition.TryParse(value, out TestPartition? partition))
            {
                throw ApplicationStateGuard.Unreachable();
            }

            executionManager.Partition = partition;
        }

        // '--output minimal' asks the terminal reporter to keep the console quiet, so drop the informational
        // parallelization banner (#12526). The option is owned by the MTP terminal reporter.
        if (_serviceProvider.GetCommandLineOptions().TryGetOptionArgumentList("output", out string[]? outputArguments)
            && outputArguments is [string outputArgument]
            && outputArgument.Equals("minimal", StringComparison.OrdinalIgnoreCase))
        {
            executionManager.ShowParallelizationBanner = false;
        }

        return executionManager;
    }

    private MSTestRunSettings CreateRunSettings(MSTestFrameworkHandle handle)
    {
        var runSettings = new MSTestRunSettings(
            _serviceProvider.GetCommandLineOptions(),
            _serviceProvider.GetFileSystem(),
            _serviceProvider.GetConfiguration(),
            _serviceProvider.GetClientInfo(),
            handle);

        if (_serviceProvider.GetCommandLineOptions().TryGetOptionArgumentList(MSTestRunSettingsCommandLineOptionsProvider.RunSettingsOptionName, out _)
            && _runSettingsWarningState.TryReport())
        {
            handle.SendMessage(TestMessageLevel.Warning, PlatformAdapterResources.RunSettingsMigrationWarning);
        }

        return runSettings;
    }

    private string[] GetAssemblyPaths()
        => [.. _getTestAssemblies().Select(GetAssemblyPath)];

    [UnconditionalSuppressMessage("SingleFile", "IL3000:Avoid accessing Assembly file path when publishing as a single file", Justification = "Empty Assembly.Location is handled explicitly by falling back to the assembly simple name.")]
    private static string GetAssemblyPath(Assembly assembly)
    {
        string location = assembly.Location;
        if (!string.IsNullOrEmpty(location))
        {
            return location;
        }

        string name = assembly.GetName().Name
            ?? throw new InvalidOperationException($"Cannot determine the name of assembly '{assembly}'.");

        return name + ".dll";
    }

    private sealed class RunSettingsWarningState
    {
        private int _reported;

        public bool TryReport() => Interlocked.Exchange(ref _reported, 1) == 0;
    }

    private Func<string, IDictionary<string, object>, Task>? CreateTelemetrySender()
    {
        ITelemetryInformation telemetryInformation = _serviceProvider.GetTelemetryInformation();
        if (!telemetryInformation.IsEnabled)
        {
            return null;
        }

        ITelemetryCollector telemetryCollector = _serviceProvider.GetTelemetryCollector();
        return (eventName, metrics) => telemetryCollector.LogEventAsync(eventName, metrics, CancellationToken.None);
    }

    private void StageResultFiles(TestResult result)
    {
        if (result.ResultFiles is not { Count: > 0 } resultFiles)
        {
            return;
        }

        var durableResultFiles = new List<string>(resultFiles.Count);
        foreach (string resultFile in resultFiles)
        {
            string sourcePath = PlatformServiceProvider.Instance.FileOperations.GetFullFilePath(resultFile);
            try
            {
                int directoryId = Interlocked.Increment(ref _nextResultFileStagingDirectory);
                string stagingDirectory = Path.Combine(_resultFilesStagingDirectory, directoryId.ToString(CultureInfo.InvariantCulture));
                string stagedPath = Path.Combine(stagingDirectory, GetFileName(sourcePath));

                Directory.CreateDirectory(GetPathForFileSystemAccess(stagingDirectory));
                Volatile.Write(ref _resultFilesStagingDirectoryCreated, 1);
                File.Copy(
                    GetPathForFileSystemAccess(sourcePath),
                    GetPathForFileSystemAccess(stagedPath));

                durableResultFiles.Add(stagedPath);
                Volatile.Write(ref _hasDurableResultFiles, 1);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Preserve the existing reporter behavior: leave the original path in place so each
                // consumer can surface its normal attachment-copy warning or failure.
                durableResultFiles.Add(resultFile);
            }
        }

        result.ResultFiles = durableResultFiles;
    }

    private static string GetPathForFileSystemAccess(string path)
    {
#if NETCOREAPP
        return path;
#else
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            || path.StartsWith(@"\\?\", StringComparison.Ordinal)
            || path.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return path;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (PathTooLongException) when (Path.IsPathRooted(path) && !ContainsRelativePathSegments(path))
        {
            fullPath = path;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }

        return fullPath.Length < 260
            ? path
            : fullPath.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + fullPath.Substring(2)
                : @"\\?\" + fullPath;
#endif
    }

    private static string GetFileName(string path)
    {
        int separatorIndex = path.LastIndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
        return separatorIndex < 0 ? path : path.Substring(separatorIndex + 1);
    }

#if !NETCOREAPP
    private static bool ContainsRelativePathSegments(string path)
    {
        foreach (string segment in path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment is "." or "..")
            {
                return true;
            }
        }

        return false;
    }
#endif

    private void CleanupResultFilesStagingDirectory()
    {
        // Published copies must outlive the host; only unsuccessful staging attempts can be removed.
        if (Volatile.Read(ref _resultFilesStagingDirectoryCreated) == 0
            || Volatile.Read(ref _hasDurableResultFiles) != 0)
        {
            return;
        }

        try
        {
            Directory.Delete(GetPathForFileSystemAccess(_resultFilesStagingDirectory), recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
            // The desired cleanup state has already been reached.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PlatformServiceProvider.Instance.AdapterTraceLogger.Warning(
                "Failed to delete result-file staging directory '{0}': {1}",
                _resultFilesStagingDirectory,
                ex);
        }
    }

    public void Dispose()
    {
        if (!_isDisposed)
        {
            _gracefulStopCapability.NotifyTestExecutionCompleted();
            CleanupResultFilesStagingDirectory();
            _incomingRequestCounter.Dispose();
            _isDisposed = true;
        }
    }

    private sealed class ResultFilesStagingDirectoryCleanup(Action cleanup) : IDisposable
    {
        private Action? _cleanup = cleanup;

        public void Dispose()
            => Interlocked.Exchange(ref _cleanup, null)?.Invoke();
    }
}
