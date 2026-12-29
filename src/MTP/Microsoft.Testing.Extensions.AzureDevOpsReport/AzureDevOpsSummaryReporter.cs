// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.AzureDevOpsReport.Resources;
using Microsoft.Testing.Extensions.Reporting;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.OutputDevice;
using Microsoft.Testing.Platform.Extensions.TestHost;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Extensions.AzureDevOpsReport;

internal sealed partial class AzureDevOpsSummaryReporter : IDataConsumer, IDataProducer, ITestSessionLifetimeHandler, IOutputDeviceDataProducer
{
    private const string DefaultSummaryFileNameFormat = "azdo-summary-{0}-{1}-{2}.md";
    private const string MSTestDependencyPropertyKey = "mstest.TestCase.Dependency";
    private const int MaxFailureMessageLength = 4 * 1024;
    private const int MaxDependenciesPerTest = 32;
    private const int MaxDependencyCandidatesPerTest = 64;
    private const int MaxDependencyLength = 1024;
    private const int MaxCapturedDependencies = 1_000;
    private const int MaxFirstFailingFqns = 10;

    private readonly ICommandLineOptions _commandLineOptions;
    private readonly IConfiguration _configuration;
    private readonly IEnvironment _environment;
    private readonly IFileSystem _fileSystem;
    private readonly IMessageBus _messageBus;
    private readonly IOutputDevice _outputDevice;
    private readonly ITestApplicationModuleInfo _testApplicationModuleInfo;
    private readonly ILogger _logger;
    private readonly Lazy<string> _targetFrameworkMoniker;
    private readonly ITestApplicationProcessExitCode _testApplicationProcessExitCode;
    private readonly ITestCoverageResult _testCoverageResult;
    private readonly IAzureDevOpsHistoryService? _historyService;
    private readonly Func<bool> _shouldDeferToArtifactPostProcessing;

#if NET9_0_OR_GREATER
    private readonly System.Threading.Lock _stateLock = new();
#else
    private readonly object _stateLock = new();
#endif
    private readonly List<SummaryRow> _rows = [];
#pragma warning disable IDE0028 // Collection initialization can be simplified - target-typed `new` cannot pass the comparer in the same syntactic form expected.
    private readonly Dictionary<string, int> _finalRowCountsByUid = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly Dictionary<string, List<int>> _flakyRowIndicesByUid = new Dictionary<string, List<int>>(StringComparer.Ordinal);
    private readonly HashSet<string> _inProcessFailedTests = new HashSet<string>(StringComparer.Ordinal);
    private readonly Dictionary<string, TestFailureDetails> _firstSupersededFailures = new Dictionary<string, TestFailureDetails>(StringComparer.Ordinal);
    private readonly HashSet<string> _notRecoveredTests = new HashSet<string>(StringComparer.Ordinal);
#pragma warning restore IDE0028
    private readonly bool _isEnabled;

    private bool _emitAzureDevOpsCommands;

    public AzureDevOpsSummaryReporter(
        ICommandLineOptions commandLineOptions,
        IConfiguration configuration,
        IEnvironment environment,
        IFileSystem fileSystem,
        IMessageBus messageBus,
        IOutputDevice outputDevice,
        ITestApplicationModuleInfo testApplicationModuleInfo,
        ITestApplicationProcessExitCode testApplicationProcessExitCode,
        ITestCoverageResult testCoverageResult,
        ILoggerFactory loggerFactory,
        Func<bool> shouldDeferToArtifactPostProcessing)
        : this(
            commandLineOptions,
            configuration,
            environment,
            fileSystem,
            messageBus,
            outputDevice,
            testApplicationModuleInfo,
            testApplicationProcessExitCode,
            testCoverageResult,
            loggerFactory,
            shouldDeferToArtifactPostProcessing,
            historyService: null)
    {
    }

    public AzureDevOpsSummaryReporter(
        ICommandLineOptions commandLineOptions,
        IConfiguration configuration,
        IEnvironment environment,
        IFileSystem fileSystem,
        IMessageBus messageBus,
        IOutputDevice outputDevice,
        ITestApplicationModuleInfo testApplicationModuleInfo,
        ITestApplicationProcessExitCode testApplicationProcessExitCode,
        ITestCoverageResult testCoverageResult,
        ILoggerFactory loggerFactory,
        Func<bool> shouldDeferToArtifactPostProcessing,
        IAzureDevOpsHistoryService? historyService)
    {
        _commandLineOptions = commandLineOptions;
        _configuration = configuration;
        _environment = environment;
        _fileSystem = fileSystem;
        _messageBus = messageBus;
        _outputDevice = outputDevice;
        _testApplicationModuleInfo = testApplicationModuleInfo;
        _testApplicationProcessExitCode = testApplicationProcessExitCode;
        _testCoverageResult = testCoverageResult;
        _historyService = historyService;
        _logger = loggerFactory.CreateLogger<AzureDevOpsSummaryReporter>();
        _isEnabled = commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsSummary);
        _targetFrameworkMoniker = new(TargetFrameworkMonikerHelper.GetTargetFrameworkMonikerIncludingPlatform);
        _shouldDeferToArtifactPostProcessing = shouldDeferToArtifactPostProcessing;
    }

    public Type[] DataTypesConsumed { get; } = [typeof(TestNodeUpdateMessage)];

    public Type[] DataTypesProduced { get; } = [typeof(SessionFileArtifact)];

    public string Uid => nameof(AzureDevOpsSummaryReporter);

    public string Version => ExtensionVersion.DefaultSemVer;

    public string DisplayName => AzureDevOpsResources.DisplayName;

    public string Description => AzureDevOpsResources.Description;

    public Task<bool> IsEnabledAsync() => Task.FromResult(_isEnabled);

    private sealed class SummaryRow(
        string uid,
        TestRecord record,
        CiRunSummaryHistoryTest? historyTest,
        CiRunSummaryDependency[] dependencies)
    {
        public string Uid { get; } = uid;

        public TestRecord Record { get; set; } = record;

        public CiRunSummaryHistoryTest? HistoryTest { get; } = historyTest;

        public CiRunSummaryDependency[] Dependencies { get; } = dependencies;
    }
}
