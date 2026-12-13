// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Internal.Framework;
using Microsoft.Testing.Platform.AI;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions.ArtifactPostProcessing;
using Microsoft.Testing.Platform.Extensions.InvocationLifetime;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Resources;
using Microsoft.Testing.Platform.ServerMode;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.Telemetry;
using Microsoft.Testing.Platform.TestHost;
using Microsoft.Testing.Platform.TestHostControllers;
using Microsoft.Testing.Platform.TestHostOrchestrator;
using Microsoft.Testing.Platform.Tools;

namespace Microsoft.Testing.Platform.Hosts;

internal sealed partial class TestHostBuilder(IFileSystem fileSystem, IRuntimeFeature runtimeFeature, IEnvironment environment, IProcessHandler processHandler, ITestApplicationModuleInfo testApplicationModuleInfo) : ITestHostBuilder
{
    private const string BuilderHostTypeOTelKey = "HostType";
    private readonly IEnvironment _environment = environment;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IProcessHandler _processHandler = processHandler;
    private readonly IRuntimeFeature _runtimeFeature = runtimeFeature;
    private readonly ITestApplicationModuleInfo _testApplicationModuleInfo = testApplicationModuleInfo;
    private readonly PlatformOutputDeviceManager _outputDisplay = new();

    public IChatClientManager ChatClientManager { get; } = new ChatClientManager();

    public ITestFrameworkManager? TestFramework { get; set; }

    public ITestHostManager TestHost { get; } = new TestHostManager();

    public IConfigurationManager Configuration { get; } = new ConfigurationManager(fileSystem, testApplicationModuleInfo, environment);

    public ILoggingManager Logging { get; } = new LoggingManager();

    public ICommandLineManager CommandLine { get; } = CreateCommandLineManager(runtimeFeature, testApplicationModuleInfo);

    public ITelemetryManager Telemetry { get; } = new TelemetryManager();

    public ITestHostControllersManager TestHostControllers { get; } = new TestHostControllersManager();

    public IToolsManager Tools { get; } = CreateToolsManager();

    public IArtifactPostProcessingManager ArtifactPostProcessing { get; } = new ArtifactPostProcessingManager();

    public IInvocationLifetimeManager InvocationLifetime { get; } = new InvocationLifetimeManager();

    private readonly TestHostOrchestratorManager _testHostOrchestratorManager = CreateTestHostOrchestratorManager();

    public ITestHostOrchestratorManager TestHostOrchestrator => _testHostOrchestratorManager;

    private static CommandLineManager CreateCommandLineManager(IRuntimeFeature runtimeFeature, ITestApplicationModuleInfo testApplicationModuleInfo)
    {
        CommandLineManager manager = new(runtimeFeature, testApplicationModuleInfo);
        manager.AddProvider(() => new ArtifactPostProcessingDispatcherToolCommandLine());
        manager.AddProvider(() => new ShardingCommandLineOptionsProvider());
        return manager;
    }

    private static TestHostOrchestratorManager CreateTestHostOrchestratorManager()
    {
        TestHostOrchestratorManager manager = new();
        if (!OperatingSystem.IsBrowser() && !OperatingSystem.IsWasi() && !OperatingSystem.IsIOS() && !OperatingSystem.IsTvOS())
        {
            manager.AddTestHostOrchestrator(serviceProvider =>
                !OperatingSystem.IsBrowser() && !OperatingSystem.IsWasi() && !OperatingSystem.IsIOS() && !OperatingSystem.IsTvOS()
                    ? new ShardingOrchestrator(serviceProvider)
                    : throw new PlatformNotSupportedException(PlatformResources.ShardCountUnsupportedMode));
        }

        return manager;
    }

    private static ToolsManager CreateToolsManager()
    {
        ToolsManager manager = new();
        manager.AddTool(serviceProvider => new ArtifactPostProcessingDispatcherTool(
            serviceProvider.GetCommandLineOptions(),
            [.. serviceProvider.GetServicesInternal<IArtifactPostProcessor>()],
            serviceProvider.GetServiceInternal<IPushOnlyProtocol>(),
            serviceProvider.GetEnvironment(),
            serviceProvider.GetOutputDevice()));
        return manager;
    }

    public async Task<IHost> BuildAsync(
        ApplicationLoggingState loggingState,
        TestApplicationOptions testApplicationOptions,
        IUnhandledExceptionsHandler unhandledExceptionsHandler,
        DateTimeOffset createBuilderStart)
    {
        ApplicationStateGuard.Ensure(TestFramework is not null);
        BuildContext context = await SetupCommonServicesAsync(loggingState, testApplicationOptions, unhandledExceptionsHandler, createBuilderStart).ConfigureAwait(false);
        context.GlobalTestTimeout = context.EarlyHost is null ? GetGlobalTestTimeout(context.CommandLineHandler) : null;
        bool isNestedOrchestrator = !RoslynString.IsNullOrEmpty(
            _environment.GetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_TESTHOSTORCHESTRATORCHAIN));
        IHost host = await BuildHostAsync(context).ConfigureAwait(false);

        // The test-execution timeout belongs exclusively to the test host. Controller and orchestrator owners
        // apply the same duration to setup through a separate token, leaving their application token available
        // for finalization and avoiding two processes racing the test-execution deadline.
        if (context.EarlyHost is null
            && context.PoliciesService.ProcessRole is TestProcessRole.TestHost
            && context.GlobalTestTimeout is { } timeout)
        {
            context.TestApplicationCancellationTokenSource.CancelAfter(timeout);
        }

        if (testApplicationOptions.CancellationToken.CanBeCanceled)
        {
            host = new ExternallyCancellableHost(
                host,
                context.TestApplicationCancellationTokenSource,
                testApplicationOptions.CancellationToken);
        }

        if (!OperatingSystem.IsBrowser()
            && context.EarlyHost is null
            && !context.IsHelpCommand
            && !context.IsInfoCommand
            && !context.LoggingState.CommandLineParseResult.HasTool
            && !context.CommandLineHandler.IsOptionSet(PlatformCommandLineProvider.ServerOptionKey)
            && !context.CommandLineHandler.IsOptionSet(RetryPipeNameOptionKey)
            && !context.TestHostControllerInfo.HasTestHostController
            && !(context.TestHostControllerInfo.IsCurrentProcessTestHostController is true
                && (_runtimeFeature.IsHotReloadEnabled || IsHotReloadRequested(context.SystemEnvironment)))
            && !isNestedOrchestrator
            && context.ProxyOutputDevice.OriginalOutputDevice is TerminalOutputDevice { CanReportProgramStatus: true } terminal)
        {
            terminal.OwnsProgramStatus = true;
            var programStatusHost = new ProgramStatusHost(
                host,
                terminal.WriteProgramStatus,
                context.TestApplicationCancellationTokenSource,
                () => context.TestApplicationCancellationTokenSource.WasCancellationRequestedByConsole
                    || testApplicationOptions.CancellationToken.IsCancellationRequested,
                _runtimeFeature.IsHotReloadEnabled,
                context.ServiceProvider);
            terminal.HotReloadProgramStatusReporter = programStatusHost.ReportIntermediateStatus;
#pragma warning disable TPEXP // The status host consumes the experimental test progress message internally.
            terminal.ProgramStatusProgressReporter = programStatusHost.ReportProgress;
#pragma warning restore TPEXP
            host = programStatusHost;
        }

        return host;
    }

    private static bool IsHotReloadRequested(SystemEnvironment environment)
        => environment.GetEnvironmentVariable(EnvironmentVariableConstants.DOTNET_WATCH) == "1"
            || environment.GetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_HOTRELOAD_ENABLED) == "1";

    private static TimeSpan? GetGlobalTestTimeout(CommandLineHandler commandLineHandler)
        => commandLineHandler.IsOptionSet(PlatformCommandLineProvider.TimeoutOptionKey)
            && commandLineHandler.TryGetOptionArgumentList(PlatformCommandLineProvider.TimeoutOptionKey, out string[]? args)
                ? TimeSpanParser.TryParseRequireSuffix(args[0], out TimeSpan timeout)
                    ? timeout
                    : throw ApplicationStateGuard.Unreachable()
                : null;

    private sealed class ExternallyCancellableHost : IHost, IDisposable
    {
        private readonly IHost _innerHost;
        private readonly CancellationTokenRegistration _cancellationRegistration;
        private int _registrationDisposed;

        public ExternallyCancellableHost(
            IHost innerHost,
            ITestApplicationCancellationTokenSource cancellationTokenSource,
            CancellationToken cancellationToken)
        {
            _innerHost = innerHost;
            _cancellationRegistration = cancellationToken.Register(
                static state => ((ITestApplicationCancellationTokenSource)state!).Cancel(),
                cancellationTokenSource);
        }

        public async Task<int> RunAsync()
        {
            try
            {
                return await _innerHost.RunAsync().ConfigureAwait(false);
            }
            finally
            {
                DisposeCancellationRegistration();
            }
        }

        public void Dispose()
        {
            DisposeCancellationRegistration();
            (_innerHost as IDisposable)?.Dispose();
        }

        private void DisposeCancellationRegistration()
        {
            if (Interlocked.Exchange(ref _registrationDisposed, 1) == 0)
            {
                _cancellationRegistration.Dispose();
            }
        }
    }

    private sealed class BuildContext(
        ApplicationLoggingState loggingState,
        TestApplicationOptions testApplicationOptions,
        IUnhandledExceptionsHandler unhandledExceptionsHandler,
        DateTimeOffset createBuilderStart,
        SystemClock systemClock,
        DateTimeOffset buildBuilderStart,
        Dictionary<string, object> builderMetrics,
        SystemEnvironment systemEnvironment,
        ServiceProvider serviceProvider,
        TestHostControllerInfo testHostControllerInfo)
    {
        public ApplicationLoggingState LoggingState { get; } = loggingState;

        public TestApplicationOptions TestApplicationOptions { get; } = testApplicationOptions;

        public IUnhandledExceptionsHandler UnhandledExceptionsHandler { get; } = unhandledExceptionsHandler;

        public DateTimeOffset CreateBuilderStart { get; } = createBuilderStart;

        public SystemClock SystemClock { get; } = systemClock;

        public DateTimeOffset BuildBuilderStart { get; } = buildBuilderStart;

        public Dictionary<string, object> BuilderMetrics { get; } = builderMetrics;

        public SystemEnvironment SystemEnvironment { get; } = systemEnvironment;

        public ServiceProvider ServiceProvider { get; } = serviceProvider;

        public TestHostControllerInfo TestHostControllerInfo { get; } = testHostControllerInfo;

        public AggregatedConfiguration Configuration { get; set; } = null!;

        public IPlatformActivity? BuilderActivity { get; set; }

        public CTRLPlusCCancellationTokenSource TestApplicationCancellationTokenSource { get; set; } = null!;

        public CommandLineHandler CommandLineHandler { get; set; } = null!;

        public ProxyOutputDevice ProxyOutputDevice { get; set; } = null!;

        public ITestFrameworkCapabilities TestFrameworkCapabilities { get; set; } = null!;

        public StopPoliciesService PoliciesService { get; set; } = null!;

        public ILoggerFactory LoggerFactory { get; set; } = null!;

        public SystemMonitorAsyncFactory SystemMonitorAsyncFactory { get; set; } = null!;

        public bool IsJsonRpcProtocol { get; set; }

        public bool IsHelpCommand { get; set; }

        public bool IsInfoCommand { get; set; }

        public IHost? EarlyHost { get; set; }

        public TimeSpan? GlobalTestTimeout { get; set; }

        // Null when the current process does not own the invocation lifetime hooks.
        public IReadOnlyList<IInvocationLifetimeHandler>? InvocationLifetimeHandlers { get; set; }

        public bool IsInvocationLifetimeOwnerRole { get; set; }

        public IReadOnlyList<string>? UncoordinatedInvocationLifetimeHandlerUids { get; set; }
    }
}
