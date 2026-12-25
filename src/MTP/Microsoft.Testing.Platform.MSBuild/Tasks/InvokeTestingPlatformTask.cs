// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Runtime.ExceptionServices;

using Microsoft.Build.Framework;
using Microsoft.Testing.Extensions.MSBuild.Serializers;
using Microsoft.Testing.Platform.IPC;

using Task = System.Threading.Tasks.Task;

namespace Microsoft.Testing.Platform.MSBuild;

/// <summary>
/// Task that invokes the Testing Platform.
/// </summary>
public partial class InvokeTestingPlatformTask : Build.Utilities.ToolTask, IDisposable
{
    private const string MonoRunnerName = "mono";

    // Common file-name limit: 255 UTF-16 code units on Windows, 255 UTF-8 bytes on Linux and macOS.
    private const int MaxFileNameLength = 255;

    // Longest full path, without the terminating null character, that legacy Windows path APIs accept.
    private const int MaxLegacyPathLength = 259;

    // Stryker disable once all: The inactive platform branch and its literal are unobservable on the current operating system.
    private static readonly string DotnetRunnerName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "dotnet.exe" : "dotnet";

    private readonly IFileSystem _fileSystem;
    private readonly PipeNameDescription _pipeNameDescription;
    private readonly CancellationTokenSource _waitForConnections = new();
    private readonly List<IDisposable> _connections = [];
    private readonly StringBuilder _output = new();

#if NET9_0_OR_GREATER
    private readonly Lock _initLock = new();
    private readonly Lock _outputLogLock = new();
#else
    private readonly object _initLock = new();
    private readonly object _outputLogLock = new();
#endif

    private readonly Architecture _currentProcessArchitecture = RuntimeInformation.ProcessArchitecture;
    private readonly ConcurrentQueue<(Exception Exception, bool IncludeStackTrace)> _pendingInfrastructureErrors = new();

    private Task? _connectionLoopTask;
    private ModuleInfoRequest? _moduleInfo;
    private bool _receivedRunSummaryInfoRequest;
    private string? _outputFileName;
    private StreamWriter? _outputFileStream;
    private volatile bool _outputLogClosed;
    private string? _toolCommand;
    private bool _captureOutput;
    private bool _showTestsFailure;
    // Written from pipe-connection threads and read on the task thread.
    private volatile bool _hasInfrastructureError;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="InvokeTestingPlatformTask"/> class.
    /// </summary>
    public InvokeTestingPlatformTask()
       : this(new FileSystem())
    // Stryker disable once Block: The constructor body only contains the opt-in debugger hook.
    {
        // Stryker disable once String,Equality,Block,Statement: The opt-in debugger hook cannot be exercised safely by an automated unit test.
        if (Environment.GetEnvironmentVariable("TESTINGPLATFORM_MSBUILD_LAUNCH_ATTACH_DEBUGGER") == "1")
        // Stryker disable once Block: Automated tests cannot activate the opt-in debugger.
        {
            // Stryker disable once Statement: Automated tests cannot attach a debugger.
            Debugger.Launch();
        }
    }

    internal InvokeTestingPlatformTask(IFileSystem fileSystem)
    {
        _fileSystem = fileSystem;
        _pipeNameDescription = NamedPipeServer.GetPipeName(Guid.NewGuid().ToString("N"));
    }

    /// <summary>
    /// Gets or sets the target path.
    /// </summary>
    [Required]
    public required ITaskItem TargetPath { get; set; }

    // -------- BEGIN the following properties shouldn't be used. See https://github.com/microsoft/testfx/issues/5091 --------

    /// <summary>
    /// Gets or sets the value of MSBuild property UseAppHost.
    /// </summary>
    public ITaskItem? UseAppHost { get; set; }

    /// <summary>
    /// Gets or sets the value of MSBuild property _IsExecutable.
    /// </summary>
    public ITaskItem? IsExecutable { get; set; }

    /// <summary>
    /// Gets or sets the value of MSBuild property TargetDir.
    /// </summary>
    public ITaskItem? TargetDir { get; set; }

    /// <summary>
    /// Gets or sets the value of MSBuild property AssemblyName.
    /// </summary>
    public ITaskItem? AssemblyName { get; set; }

    /// <summary>
    /// Gets or sets the value of MSBuild property _NativeExecutableExtension.
    /// </summary>
    public ITaskItem? NativeExecutableExtension { get; set; }

    // -------- END the previous properties shouldn't be used. See https://github.com/microsoft/testfx/issues/5091 --------

    /// <summary>
    /// Gets or sets the target framework.
    /// </summary>
    [Required]
    public required ITaskItem TargetFramework { get; set; }

    /// <summary>
    /// Gets or sets the test architecture.
    /// </summary>
    [Required]
    public required ITaskItem TestArchitecture { get; set; }

    /// <summary>
    /// Gets or sets the target framework identifier.
    /// </summary>
    [Required]
    public required ITaskItem TargetFrameworkIdentifier { get; set; }

    /// <summary>
    /// Gets or sets the testing platform show tests failure.
    /// </summary>
    [Required]
    public required ITaskItem TestingPlatformShowTestsFailure { get; set; }

    /// <summary>
    /// Gets or sets the testing platform capture output.
    /// </summary>
    [Required]
    public required ITaskItem TestingPlatformCaptureOutput { get; set; }

    /// <summary>
    /// Gets or sets the project full path.
    /// </summary>
    [Required]
    public required ITaskItem ProjectFullPath { get; set; }

    /// <summary>
    /// Gets or sets the dotnet host path.
    /// </summary>
    public ITaskItem? DotnetHostPath { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether automatic DOTNET_ROOT_&lt;ARCH&gt; configuration is disabled for apphost launches.
    /// </summary>
    public bool TestingPlatformDisableAppHostDotnetRoot { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="TargetPath"/> is an executable that must be started directly.
    /// </summary>
    public bool TestingPlatformUseDirectExecutable { get; set; }

    /// <summary>
    /// Gets or sets the testing platform command line arguments.
    /// </summary>
    public ITaskItem? TestingPlatformCommandLineArguments { get; set; }

    /// <summary>
    /// Gets or sets the VSTestCLI run settings.
    /// </summary>
    public ITaskItem[]? VSTestCLIRunSettings { get; set; }

    private bool IsNetCoreApp => TargetFrameworkIdentifier.ItemSpec == ".NETCoreApp";

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // Attempt every step even when one fails, so a failing server neither leaves the other pipes open nor the log
        // file locked. The log is closed last, after the connection loop has stopped and disposal of every server has
        // been attempted: until then, a ModuleInfoRequest handled on a connection can still create the log.
        List<Exception>? failures = null;
        Attempt(() => _waitForConnections.Cancel());
        Attempt(() => _connectionLoopTask?.Wait());

        foreach (IDisposable serverInstance in _connections)
        {
            Attempt(() => serverInstance.Dispose());
        }

        Attempt(() =>
        {
            // A request can outlive a timed-out connection. Close publication without waiting for its file I/O.
            lock (_outputLogLock)
            {
                _outputLogClosed = true;
            }

            _outputFileStream?.Dispose();
        });

        GC.SuppressFinalize(this);
        if (failures is [Exception failure])
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
        else if (failures is not null)
        {
            throw new AggregateException(failures);
        }

        void Attempt(Action step)
        {
            try
            {
                step();
            }
            catch (Exception ex)
            {
                (failures ??= []).Add(ex);
            }
        }
    }
}
