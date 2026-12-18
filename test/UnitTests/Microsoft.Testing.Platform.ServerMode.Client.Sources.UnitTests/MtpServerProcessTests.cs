// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;

#if NET
using Microsoft.Win32.SafeHandles;
#endif

namespace Microsoft.Testing.Platform.ServerMode.Client.Sources.UnitTests;

/// <summary>
/// Tests for how <see cref="MtpServerProcess"/> chooses between a sibling apphost and <c>dotnet &lt;dll&gt;</c>.
/// </summary>
/// <remarks>
/// The scenario these guard is a test payload built on a Windows agent and executed on a Linux machine. Two
/// things go wrong there: a Windows PE <c>App.exe</c> travels next to <c>App.dll</c> and is not a Linux
/// executable, and a zip round trip does not carry POSIX permission bits, so the real extensionless apphost
/// can arrive without its execute bit. Launching either one aborts the run with <c>Permission denied</c>, so
/// the launcher has to reject both and fall back to <c>dotnet &lt;dll&gt;</c>.
/// <para>
/// <see cref="FailedLaunchDisposesProcessHandles"/> retains its method-level
/// <see cref="DoNotParallelizeAttribute"/> for the repeated real-process teardown scenario. It observes each
/// failed launch's own process and handle rather than an ambient handle-count delta on the test host.
/// Isolating only that method keeps the remaining tests in the parallel set instead of deferring the whole class
/// to the serial tail.
/// </para>
/// </remarks>
[TestClass]
public sealed class MtpServerProcessTests
{
    internal const string StandardOutputFloodEnvironmentVariable = "TESTFX_FLOOD_SERVER_STDOUT";
    internal const string StartupStandardErrorEnvironmentVariable = "TESTFX_SERVER_STARTUP_STDERR";
    internal const string NaturalExitReleaseFileEnvironmentVariable = "TESTFX_SERVER_NATURAL_EXIT_RELEASE_FILE";
    internal const string StartupStandardError = "expected-startup-error";

    // Any value works: BuildLaunch only formats the port into the argument string, it never binds it.
    private const int Port = 12345;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(StandardOutputFloodEnvironmentVariable)]
    [DataRow(StartupStandardErrorEnvironmentVariable)]
    [DataRow(NaturalExitReleaseFileEnvironmentVariable)]
    public async Task ProcessFixture_MissingServerArguments_ExitsWithoutRecursivelyRunningTests(string fixtureVariable)
    {
        using Process process = CreateFixtureProcess();
        process.StartInfo.EnvironmentVariables[fixtureVariable] = "1";
        process.Start();
#if NETCOREAPP
        Task<string> output = process.StandardOutput.ReadToEndAsync(TestContext.CancellationToken);
        Task<string> error = process.StandardError.ReadToEndAsync(TestContext.CancellationToken);
#else
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
#endif
        try
        {
            // This bounds profiled child startup, not the product's connection timeout.
            const int FixtureExitLimitMilliseconds = 60_000;
            Assert.IsTrue(
                await Task.Run(() => process.WaitForExit(FixtureExitLimitMilliseconds), TestContext.CancellationToken),
                "A fixture without server arguments must terminate instead of launching another test suite.");
            Assert.AreEqual(17, process.ExitCode);
            Assert.AreEqual(string.Empty, await output);
            Assert.AreEqual($"The process fixture requires the complete server-mode arguments.{Environment.NewLine}", await error);
        }
        finally
        {
            KillProcessIfRunning(process);
            await Task.WhenAll(output, error);
        }
    }

    [TestMethod]
    public async Task StartAsync_NullSource_RejectsBeforeLaunching()
    {
        ArgumentNullException asynchronous = await Assert.ThrowsExactlyAsync<ArgumentNullException>(
            () => MtpServerProcess.StartAsync(null!, cancellationToken: TestContext.CancellationToken));
        ArgumentNullException synchronous = Assert.ThrowsExactly<ArgumentNullException>(() => MtpServerProcess.Start(null!));

        Assert.AreEqual("source", asynchronous.ParamName);
        Assert.AreEqual("source", synchronous.ParamName);
    }

    [TestMethod]
    public void ProcessState_WhenUnderlyingProcessHasNoReadableState_ReturnsSafeDefaults()
    {
        using Process process = new();
        TcpListener listener = new(IPAddress.Loopback, 0);
        using MtpJsonRpcConnection connection = new(new EmptyMessageHandler());
        ConstructorInfo constructor = typeof(MtpServerProcess).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        using var owner = (MtpServerProcess)constructor.Invoke(
            [listener, process, connection, new StringBuilder("  startup diagnostic  "), NullMtpClientLogger.Instance]);

        Assert.AreEqual(0, owner.ProcessId);
        Assert.IsNull(owner.ExitCode);
        Assert.AreEqual("Standard error: startup diagnostic", owner.GetStandardError());
        owner.Dispose();
        Assert.AreEqual(0, owner.ProcessId);
        Assert.IsNull(owner.ExitCode);
        Assert.AreEqual("Standard error: startup diagnostic", owner.GetStandardError());
    }

    [TestMethod]
    public void ProcessState_WhenUnderlyingProcessIsDisposed_ReturnsSafeDefaults()
    {
        using Process process = new();
        TcpListener listener = new(IPAddress.Loopback, 0);
        using MtpJsonRpcConnection connection = new(new EmptyMessageHandler());
        ConstructorInfo constructor = typeof(MtpServerProcess).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        using var owner = (MtpServerProcess)constructor.Invoke(
            [listener, process, connection, new StringBuilder(), NullMtpClientLogger.Instance]);

        process.Dispose();

        Assert.AreEqual(0, owner.ProcessId);
        Assert.IsNull(owner.ExitCode);
    }

    [TestMethod]
    public void ExitCode_WhileServerIsRunning_IsNullWithoutThrowingInternally()
    {
        using Process process = StartLongRunningProcess();
        try
        {
            TcpListener listener = new(IPAddress.Loopback, 0);
            using MtpJsonRpcConnection connection = new(new EmptyMessageHandler());
            ConstructorInfo constructor = typeof(MtpServerProcess).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
            using var owner = (MtpServerProcess)constructor.Invoke(
                [listener, process, connection, new StringBuilder(), NullMtpClientLogger.Instance]);

            // Callers poll ExitCode while the server runs. Reading Process.ExitCode at that point throws and is
            // caught, so this observes first-chance exceptions to require the exception-free HasExited check.
            int testThread = Environment.CurrentManagedThreadId;
            var firstChanceExceptions = new List<Exception>();
            void OnFirstChanceException(object? sender, FirstChanceExceptionEventArgs e)
            {
                if (Environment.CurrentManagedThreadId == testThread)
                {
                    firstChanceExceptions.Add(e.Exception);
                }
            }

            int? exitCode;
            AppDomain.CurrentDomain.FirstChanceException += OnFirstChanceException;
            try
            {
                exitCode = owner.ExitCode;
            }
            finally
            {
                AppDomain.CurrentDomain.FirstChanceException -= OnFirstChanceException;
            }

            Assert.IsNull(exitCode);
            Assert.IsEmpty(firstChanceExceptions, string.Join(Environment.NewLine, firstChanceExceptions));
        }
        finally
        {
            KillProcessIfRunning(process);
        }
    }

    [TestMethod]
    public async Task ShutdownAsync_UnexpectedProcessDisposalFailure_IsLoggedOnceWithoutEscaping()
    {
        var process = new ThrowingDisposeProcess();
        var entries = new List<(MtpClientLogLevel Level, string Message)>();
        var logger = new DelegateMtpClientLogger((level, message) => entries.Add((level, message)));
        TcpListener listener = new(IPAddress.Loopback, 0);
        using MtpJsonRpcConnection connection = new(new EmptyMessageHandler());
        ConstructorInfo constructor = typeof(MtpServerProcess).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        using var owner = (MtpServerProcess)constructor.Invoke([listener, process, connection, new StringBuilder(), logger]);

        await owner.ShutdownAsync();
        owner.Dispose();

        Assert.AreEqual(1, process.DisposeCount);
        (MtpClientLogLevel Level, string Message) diagnostic = Assert.ContainsSingle(entry => entry.Level == MtpClientLogLevel.Error, entries);
        Assert.StartsWith("Tearing down the MTP server process threw: System.IO.IOException: process dispose failure", diagnostic.Message);
    }

    [TestMethod]
    public async Task StartAsyncWithCustomOptionsUsesLoggerAndPreservesLaunchDetails()
    {
        using var temp = TempDirectory.Create();
        string source = Path.Combine(temp.Path, "Missing.exe");
        var log = new List<(MtpClientLogLevel Level, string Message)>();
        var options = new MtpServerClientOptions
        {
            ConnectionTimeout = TimeSpan.FromMilliseconds(100),
            Logger = new DelegateMtpClientLogger((level, message) => log.Add((level, message))),
        };

        _ = await Assert.ThrowsExactlyAsync<Win32Exception>(
            () => MtpServerProcess.StartAsync(source, options, TestContext.CancellationToken));

        (MtpClientLogLevel Level, string Message) launch = Assert.ContainsSingle(
            entry => entry.Message.Contains("Launching MTP server", StringComparison.Ordinal),
            log);
        Assert.AreEqual(MtpClientLogLevel.Debug, launch.Level);
        Assert.Contains(source, launch.Message);
        Assert.Contains("--server --client-port", launch.Message);
        Assert.Contains("--no-banner", launch.Message);
        Assert.MatchesRegex(
            $@"\(cwd '{Regex.Escape(temp.Path)}'\) listening on port \d+\.$",
            launch.Message);
    }

#if NET
    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows, IgnoreMessage = "Uses a Windows batch file.")]
    public async Task StartAsyncTimeoutKillsProcessAndReleasesListener()
    {
        using var temp = TempDirectory.Create();
        string releaseFile = Path.Combine(temp.Path, "release.txt");
        string survivedFile = Path.Combine(temp.Path, "survived.txt");
        string source = temp.CreateFile(
            "NeverConnects.cmd",
            "@echo off\r\n"
            // Keep the launched batch process alive until the test releases it. This avoids racing a delayed
            // timeout probe with natural process exit, while the marker verifies that teardown killed the process.
            + "for /l %%i in (1,1,120) do (\r\n"
            + $"  if exist \"{releaseFile}\" echo survived>\"{survivedFile}\"\r\n"
            + $"  if exist \"{releaseFile}\" exit /b 0\r\n"
            + "  ping 127.0.0.1 -n 2 > nul\r\n"
            + ")\r\n");
        var log = new List<string>();
        var options = new MtpServerClientOptions
        {
            ConnectionTimeout = TimeSpan.FromMilliseconds(300),
            Logger = new DelegateMtpClientLogger((_, message) => log.Add(message)),
        };

        MtpServerConnectionClosedException exception = await Assert.ThrowsExactlyAsync<MtpServerConnectionClosedException>(
            () => MtpServerProcess.StartAsync(source, options, TestContext.CancellationToken));

        Assert.Contains("did not connect back within", exception.Message);
        string launchMessage = Assert.ContainsSingle(
            message => message.Contains("listening on port", StringComparison.Ordinal),
            log);
        Match portMatch = Regex.Match(launchMessage, @"listening on port (?<port>\d+)\.");
        Assert.IsTrue(portMatch.Success, launchMessage);
        int port = int.Parse(portMatch.Groups["port"].Value, CultureInfo.InvariantCulture);

        File.WriteAllText(releaseFile, string.Empty);
        await Task.Delay(TimeSpan.FromSeconds(3), TestContext.CancellationToken);
        Assert.IsFalse(File.Exists(survivedFile), "The timed-out launch must kill the process before it can continue.");

        await AssertPortCanBeReboundAsync(port);
    }
#endif

    [TestMethod]
    public async Task StartAsyncDrainsStandardOutputBeforeItCanBlockServerConnection()
    {
        string source = typeof(MtpServerProcessTests).Assembly.Location;
        // A full pipe must be bounded, while allowing loaded CI agents time to start the child process.
        var options = new MtpServerClientOptions
        {
            ConnectionTimeout = TimeSpan.FromSeconds(20),
            EnvironmentVariables = { [StandardOutputFloodEnvironmentVariable] = "1" },
        };

        using MtpServerProcess process = await MtpServerProcess.StartAsync(source, options, TestContext.CancellationToken);
        Process launchedProcess = GetPrivateInstanceField<Process>(process, "_process");
#if NET
        TcpListener listener = GetPrivateInstanceField<TcpListener>(process, "_listener");
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
#endif

        Assert.IsGreaterThan(0, process.ProcessId);
        Assert.IsNull(process.ExitCode);
        await process.ShutdownAsync();
        Assert.AreEqual(0, process.ProcessId);
        Assert.IsNull(process.ExitCode, "A process killed during shutdown must not expose the forced-termination exit code.");
        Assert.ThrowsExactly<ObjectDisposedException>(process.Connection.Start);
        Assert.ThrowsExactly<InvalidOperationException>(() => _ = launchedProcess.Id);
#if NET
        await AssertPortCanBeReboundAsync(port);
#endif
    }

    [TestMethod]
    public async Task StartAsyncDoesNotCaptureSynchronizationContext()
    {
        string source = typeof(MtpServerProcessTests).Assembly.Location;
        var options = new MtpServerClientOptions
        {
            ConnectionTimeout = TimeSpan.FromMinutes(1),
            EnvironmentVariables = { [StandardOutputFloodEnvironmentVariable] = "1" },
        };
        await AssertDoesNotCaptureSynchronizationContextAsync(
            async () =>
            {
                using MtpServerProcess process = await MtpServerProcess.StartAsync(source, options, TestContext.CancellationToken).ConfigureAwait(false);
                Assert.IsGreaterThan(0, process.ProcessId);
                await process.ShutdownAsync().ConfigureAwait(false);
            },
            static () => { });
    }

    [TestMethod]
    public async Task StartAsyncWhenAlreadyCanceledDoesNotAttemptToLaunch()
    {
        using var temp = TempDirectory.Create();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        string source = Path.Combine(temp.Path, "missing-directory", "App.dll");

        OperationCanceledException exception = await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => MtpServerProcess.StartAsync(source, cancellationToken: cancellation.Token));

        Assert.AreEqual(cancellation.Token, exception.CancellationToken);
    }

    [TestMethod]
    public async Task StartAsyncWhenManagedAssemblyIsMissingReportsEarlyExit()
    {
        using var temp = TempDirectory.Create();
        string source = Path.Combine(temp.Path, "Missing.dll");
        var options = new MtpServerClientOptions { ConnectionTimeout = TimeSpan.FromMinutes(5) };
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        // Bound a missing exit probe, not startup performance: allow a minute for muxer startup and stderr
        // draining on loaded agents, well below the five-minute connection timeout.
        var startupHangTimeout = TimeSpan.FromMinutes(1);
        cancellation.CancelAfter(startupHangTimeout);

        MtpServerConnectionClosedException exception = await Assert.ThrowsExactlyAsync<MtpServerConnectionClosedException>(
            () => MtpServerProcess.StartAsync(source, options, cancellation.Token));

        Assert.Contains("exited with code", exception.Message);
        Assert.Contains("before connecting back", exception.Message);
        Assert.DoesNotContain("did not connect back within", exception.Message);
    }

    [TestMethod]
    public async Task StartAsyncWhenProcessExitsReportsStandardError()
    {
        string source = typeof(MtpServerProcessTests).Assembly.Location;
        var options = new MtpServerClientOptions
        {
            ConnectionTimeout = TimeSpan.FromSeconds(20),
            EnvironmentVariables =
            {
                [StartupStandardErrorEnvironmentVariable] = "1",
                [StandardOutputFloodEnvironmentVariable] = null,
            },
        };

        MtpServerConnectionClosedException exception = await Assert.ThrowsExactlyAsync<MtpServerConnectionClosedException>(
            () => MtpServerProcess.StartAsync(source, options, TestContext.CancellationToken));

        Assert.Contains("exited with code 17 before connecting back", exception.Message);
        Assert.Contains("Standard error:", exception.Message);
        Assert.EndsWith(StartupStandardError, exception.Message);
    }

    [TestMethod]
    [OSCondition(
        ConditionMode.Exclude,
        OperatingSystems.Windows,
        IgnoreMessage = "Uses the standard Unix 'false' executable to produce a silent nonzero exit.")]
    public async Task StartAsyncWhenProcessExitsWithoutStandardErrorOmitsStandardErrorSuffix()
    {
        const string FalseExecutable = "/usr/bin/false";
        var options = new MtpServerClientOptions { ConnectionTimeout = TimeSpan.FromSeconds(20) };

        MtpServerConnectionClosedException exception = await Assert.ThrowsExactlyAsync<MtpServerConnectionClosedException>(
            () => MtpServerProcess.StartAsync(FalseExecutable, options, TestContext.CancellationToken));

        Assert.Contains("exited with code", exception.Message);
        Assert.DoesNotContain("Standard error:", exception.Message);
    }

#if NET
    [TestMethod]
    [OSCondition(
        ConditionMode.Exclude,
        OperatingSystems.Windows,
        IgnoreMessage = "Uses a Unix shell script and POSIX executable permissions.")]
    [UnsupportedOSPlatform("windows")]
    public async Task StartAsyncWhenStoppedProcessHasDescendantConnectAndKeepStandardErrorOpenReportsEarlyExit()
    {
        using var temp = TempDirectory.Create();
        string script = temp.CreateFile("App");
        // A terminated process remains visible to kill -0 while it is a zombie, so the descendant waits until
        // Process.HasExited observes and reaps the launched shell before connecting and holding stderr open.
        File.WriteAllText(
            script,
            "#" + "!/bin/bash\n"
            + "while [[ \"$1\" != \"--client-port\" && \"$#\" -gt 0 ]]; do shift; done\n"
            + "port=\"$2\"\n"
            + "parent_pid=$$\n"
            + "(\n"
            + "  while kill -0 \"$parent_pid\" 2>/dev/null; do sleep 0.01; done\n"
            + "  exec 3<>\"/dev/tcp/127.0.0.1/$port\"\n"
            + "  sleep 5\n"
            + ") &\n"
            + "echo inherited-standard-error >&2\n"
            + "exit 7\n");
        MakeExecutable(script);
        var options = new MtpServerClientOptions { ConnectionTimeout = TimeSpan.FromSeconds(1) };
        var maximumExpectedDuration = TimeSpan.FromMilliseconds(4500);
        var stopwatch = Stopwatch.StartNew();

        MtpServerConnectionClosedException exception = await Assert.ThrowsExactlyAsync<MtpServerConnectionClosedException>(
            () => MtpServerProcess.StartAsync(script, options, TestContext.CancellationToken));
        stopwatch.Stop();

        Assert.Contains("exited with code 7", exception.Message);
        Assert.Contains("inherited-standard-error", exception.Message);
        Assert.DoesNotContain("did not connect back within", exception.Message);
        Assert.IsLessThan(
            maximumExpectedDuration,
            stopwatch.Elapsed,
            "The stopped-process probe includes a two-second stderr grace plus process startup and polling allowance, "
            + "but must finish before the descendant's five-second pipe hold.");
    }
#endif

    [TestMethod]
    public void BuildLaunchWhenSourceIsExeLaunchesItDirectly()
    {
        using var temp = TempDirectory.Create();
        string exe = temp.CreateFile("App.exe");

        MtpServerProcess.LaunchCommand launch = MtpServerProcess.BuildLaunch(exe, Port);

        Assert.AreEqual(exe, launch.FileName, "A native executable source must be launched directly.");
        Assert.AreEqual(temp.Path, launch.WorkingDirectory);
        Assert.AreEqual($"--server --client-port {Port} --no-banner", launch.Arguments);
    }

    [TestMethod]
    public void BuildLaunchWhenDllHasNoApphostFallsBackToDotnet()
    {
        using var temp = TempDirectory.Create();
        string dll = temp.CreateFile("App.dll");

        MtpServerProcess.LaunchCommand launch = MtpServerProcess.BuildLaunch(dll, Port);

        Assert.AreEqual("dotnet", launch.FileName, "Without an apphost the assembly must be launched by the muxer.");
        Assert.Contains($"\"{dll}\"", launch.Arguments, "The muxer needs the quoted assembly path as its first argument.");
        Assert.AreEqual(temp.Path, launch.WorkingDirectory);
    }

    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows, IgnoreMessage = "A '.exe' apphost is only launchable on Windows.")]
    public void BuildLaunchOnWindowsSelectsSiblingExeApphost()
    {
        using var temp = TempDirectory.Create();
        string dll = temp.CreateFile("App.dll");
        string exe = temp.CreateFile("App.exe");

        MtpServerProcess.LaunchCommand launch = MtpServerProcess.BuildLaunch(dll, Port);

        Assert.AreEqual(exe, launch.FileName, "On Windows the sibling '.exe' apphost is the preferred launch target.");
    }

    [TestMethod]
    [OSCondition(
        ConditionMode.Exclude,
        OperatingSystems.Windows,
        IgnoreMessage = "Asserts that a Windows PE sibling is rejected, which only matters off Windows.")]
    public void BuildLaunchOnUnixIgnoresSiblingWindowsExeAndFallsBackToDotnet()
    {
        using var temp = TempDirectory.Create();
        string dll = temp.CreateFile("App.dll");

        // The Windows apphost that rode along in the payload. It exists, but it is a Windows PE binary.
        _ = temp.CreateFile("App.exe");

        MtpServerProcess.LaunchCommand launch = MtpServerProcess.BuildLaunch(dll, Port);

        Assert.AreEqual("dotnet", launch.FileName, "A Windows '.exe' must never be selected as the apphost on Unix.");
    }

#if NET
    [TestMethod]
    [OSCondition(
        ConditionMode.Exclude,
        OperatingSystems.Windows,
        IgnoreMessage = "Unix file modes are a Unix concept.")]
    [UnsupportedOSPlatform("windows")]
    public void BuildLaunchOnUnixSelectsExecutableExtensionlessApphost()
    {
        using var temp = TempDirectory.Create();
        string dll = temp.CreateFile("App.dll");
        string apphost = temp.CreateFile("App");
        MakeExecutable(apphost);

        MtpServerProcess.LaunchCommand launch = MtpServerProcess.BuildLaunch(dll, Port);

        Assert.AreEqual(apphost, launch.FileName, "An executable extensionless apphost is the preferred launch target on Unix.");
    }

    [TestMethod]
    [OSCondition(
        ConditionMode.Exclude,
        OperatingSystems.Windows,
        IgnoreMessage = "Unix file modes are a Unix concept.")]
    [UnsupportedOSPlatform("windows")]
    public void BuildLaunchOnUnixIgnoresNonExecutableApphostAndFallsBackToDotnet()
    {
        using var temp = TempDirectory.Create();
        string dll = temp.CreateFile("App.dll");

        // The apphost survived the trip but the archive dropped its permission bits.
        string apphost = temp.CreateFile("App");
        File.SetUnixFileMode(apphost, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        MtpServerProcess.LaunchCommand launch = MtpServerProcess.BuildLaunch(dll, Port);

        Assert.AreEqual(
            "dotnet",
            launch.FileName,
            "Starting a file with no execute bit throws 'Permission denied', so the launch must fall back to the muxer.");
    }

    [TestMethod]
    [OSCondition(
        ConditionMode.Exclude,
        OperatingSystems.Windows,
        IgnoreMessage = "Unix script interpreter permissions do not apply on Windows.")]
    [UnsupportedOSPlatform("windows")]
    [DataRow(false)]
    [DataRow(true)]
    public async Task StartAsyncOnUnixRetriesThroughDotnetWhenApphostInterpreterIsNotExecutable(bool useProcessFactory)
    {
        using var temp = TempDirectory.Create();
        string dll = temp.CreateFile("App.dll");
        string interpreter = Path.Combine(temp.Path, "interpreter");
        File.Copy("/bin/sh", interpreter);
        string apphost = temp.CreateFile("App", "#" + $"!{interpreter}\n");

        // CodeQL runs text interpreters through a shell, bypassing their execute bits. A native interpreter
        // without execute permission still produces EACCES, including for a privileged process.
        File.SetUnixFileMode(interpreter, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        MakeExecutable(apphost);

        var log = new StringBuilder();
        var options = new MtpServerClientOptions
        {
            ConnectionTimeout = TimeSpan.FromSeconds(5),
            Logger = new DelegateMtpClientLogger((_, message) => log.AppendLine(message)),
        };

        var ownedProcesses = new List<Process>();
        Func<Process> processFactory = () =>
        {
            var process = new Process();
            ownedProcesses.Add(process);
            return process;
        };
        try
        {
            _ = await Assert.ThrowsExactlyAsync<MtpServerConnectionClosedException>(
                () => MtpServerProcess.StartAsync(
                    dll,
                    options,
                    TestContext.CancellationToken,
                    useProcessFactory ? processFactory : null));

            Assert.HasCount(useProcessFactory ? 2 : 0, ownedProcesses, "Both launch attempts must use the caller's process factory.");
            Assert.Contains(
                "The sibling apphost could not be executed; retrying through 'dotnet",
                log.ToString(),
                "The EACCES failure should be recovered by retrying the managed assembly through dotnet.");
        }
        finally
        {
            foreach (Process process in ownedProcesses)
            {
                process.Dispose();
            }
        }
    }
#endif

    [TestMethod]
    public void IsApphostCandidateReturnsFalseWhenFileMissing()
    {
        using var temp = TempDirectory.Create();

        Assert.IsFalse(MtpServerProcess.IsApphostCandidate(Path.Combine(temp.Path, "Missing")));
    }

    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows, IgnoreMessage = "Exercises Windows short-circuit behavior in the apphost retry predicate.")]
    [DataRow("App.exe", "Apphost.exe", 13)]
    [DataRow("App.dll", "Apphost.exe", 1)]
    [DataRow("App.dll", "Apphost.exe", 13)]
    [DataRow("App.dll", "dotnet", 13)]
    public void ShouldRetryApphostThroughDotnetRejectsIncompleteRetryConditionsOnWindows(
        string source,
        string fileName,
        int nativeErrorCode)
    {
        var launch = new MtpServerProcess.LaunchCommand(fileName, string.Empty, string.Empty);
        var exception = new Win32Exception(nativeErrorCode);

        bool result = InvokePrivateStatic<bool>("ShouldRetryApphostThroughDotnet", source, launch, exception);

        Assert.IsFalse(result);
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows, IgnoreMessage = "Apphost permission retries apply only on Unix.")]
    [DataRow("App.exe", "Apphost", 13, false)]
    [DataRow("App.dll", "Apphost", 1, false)]
    [DataRow("App.dll", "Apphost", 13, true)]
    [DataRow("App.DLL", "Apphost", 13, true)]
    [DataRow("App.dll", "dotnet", 13, false)]
    [DataRow("App.dll", "DOTNET", 13, false)]
    public void ShouldRetryApphostThroughDotnetOnUnixRequiresManagedApphostAndPermissionDenied(
        string source,
        string fileName,
        int nativeErrorCode,
        bool expected)
    {
        var launch = new MtpServerProcess.LaunchCommand(fileName, string.Empty, string.Empty);
        var exception = new Win32Exception(nativeErrorCode);

        bool result = InvokePrivateStatic<bool>("ShouldRetryApphostThroughDotnet", source, launch, exception);

        Assert.AreEqual(expected, result);
    }

    [TestMethod]
    public async Task TryGetProcessStoppedFailureAsyncReturnsNullForRunningProcess()
    {
        using Process process = StartLongRunningProcess();
        try
        {
            Task<Exception?> resultTask = InvokePrivateStatic<Task<Exception?>>(
                "TryGetProcessStoppedFailureAsync",
                process,
                "Running.exe",
                new StringBuilder(),
                Task.CompletedTask,
                CancellationToken.None);

            Assert.IsNull(await resultTask.ConfigureAwait(false));
        }
        finally
        {
            KillProcessIfRunning(process);
        }
    }

    [TestMethod]
    public async Task TryGetProcessStoppedFailureAsyncReturnsExitFailureForStoppedProcess()
    {
        using Process process = StartExitedProcess(17);
        var standardError = new StringBuilder("failure details");

        Task<Exception?> resultTask = InvokePrivateStatic<Task<Exception?>>(
            "TryGetProcessStoppedFailureAsync",
            process,
            "Stopped.exe",
            standardError,
            Task.CompletedTask,
            CancellationToken.None);

        MtpServerConnectionClosedException exception = Assert.IsInstanceOfType<MtpServerConnectionClosedException>(
            await resultTask.ConfigureAwait(false));
        Assert.Contains("exited with code 17", exception.Message);
        Assert.Contains("Standard error: failure details", exception.Message);
    }

    [TestMethod]
    public async Task WaitForStandardErrorAndCreateEarlyExitFailureAsyncHonorsCancellationAfterDrain()
    {
        using Process process = StartExitedProcess(3);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Task<Exception?> resultTask = InvokePrivateStatic<Task<Exception?>>(
            "WaitForStandardErrorAndCreateEarlyExitFailureAsync",
            process,
            "Stopped.exe",
            new StringBuilder(),
            Task.CompletedTask,
            cancellation.Token);

        OperationCanceledException exception = await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => resultTask);
        Assert.AreEqual(cancellation.Token, exception.CancellationToken);
    }

    [TestMethod]
    public async Task WaitForStandardErrorAndCreateEarlyExitFailureAsyncDoesNotCaptureSynchronizationContext()
    {
        using Process process = StartExitedProcess(4);
        var drained = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<Exception?>? resultTask = null;

        await AssertDoesNotCaptureSynchronizationContextAsync(
            () =>
            {
                resultTask = InvokePrivateStatic<Task<Exception?>>(
                    "WaitForStandardErrorAndCreateEarlyExitFailureAsync",
                    process,
                    "Stopped.exe",
                    new StringBuilder(),
                    drained.Task,
                    CancellationToken.None);
                return resultTask;
            },
            () => drained.SetResult(null));

        Assert.IsInstanceOfType<MtpServerConnectionClosedException>(await resultTask!.ConfigureAwait(false));
    }

    [TestMethod]
    public async Task CreateTimeoutOrStoppedFailureAsyncReturnsStoppedFailureWhenProcessExited()
    {
        using Process process = StartExitedProcess(19);

        Task<Exception> resultTask = InvokePrivateStatic<Task<Exception>>(
            "CreateTimeoutOrStoppedFailureAsync",
            process,
            "Stopped.exe",
            new StringBuilder("last error"),
            Task.CompletedTask,
            TimeSpan.FromSeconds(12),
            CancellationToken.None);

        MtpServerConnectionClosedException exception = Assert.IsInstanceOfType<MtpServerConnectionClosedException>(
            await resultTask.ConfigureAwait(false));
        Assert.Contains("exited with code 19", exception.Message);
        Assert.Contains("Standard error: last error", exception.Message);
        Assert.DoesNotContain("did not connect back within", exception.Message);
    }

    [TestMethod]
    public async Task CreateTimeoutOrStoppedFailureAsyncHonorsCancellationForRunningProcess()
    {
        using Process process = StartLongRunningProcess();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        try
        {
            Task<Exception> resultTask = InvokePrivateStatic<Task<Exception>>(
                "CreateTimeoutOrStoppedFailureAsync",
                process,
                "Running.exe",
                new StringBuilder(),
                Task.CompletedTask,
                TimeSpan.FromSeconds(12),
                cancellation.Token);

            OperationCanceledException exception = await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => resultTask);
            Assert.AreEqual(cancellation.Token, exception.CancellationToken);
        }
        finally
        {
            KillProcessIfRunning(process);
        }
    }

    [TestMethod]
    public async Task CreateTimeoutOrStoppedFailureAsyncDoesNotCaptureSynchronizationContext()
    {
        using Process process = StartExitedProcess(21);
        var drained = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<Exception>? resultTask = null;

        await AssertDoesNotCaptureSynchronizationContextAsync(
            () =>
            {
                resultTask = InvokePrivateStatic<Task<Exception>>(
                    "CreateTimeoutOrStoppedFailureAsync",
                    process,
                    "Stopped.exe",
                    new StringBuilder(),
                    drained.Task,
                    TimeSpan.FromSeconds(12),
                    CancellationToken.None);
                return resultTask;
            },
            () => drained.SetResult(null));

        MtpServerConnectionClosedException exception = Assert.IsInstanceOfType<MtpServerConnectionClosedException>(
            await resultTask!.ConfigureAwait(false));
        Assert.Contains("exited with code 21", exception.Message);
    }

    [TestMethod]
    public void GetStandardErrorReturnsEmptyStringForWhitespaceOnlyBuffer()
    {
        string result = InvokePrivateStatic<string>("GetStandardError", new StringBuilder(" \r\n\t "));

        Assert.AreEqual(string.Empty, result);
    }

    [TestMethod]
    public void GetStandardErrorTrimsAndPrefixesNonEmptyBuffer()
    {
        string result = InvokePrivateStatic<string>("GetStandardError", new StringBuilder(" \r\n details \r\n "));

        Assert.AreEqual("Standard error: details", result);
    }

    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows, IgnoreMessage = "Uses a Windows batch file to produce redirected stderr.")]
    public async Task CreateProcessEnablesEventsAndSignalsCleanStandardErrorDrain()
    {
        using var temp = TempDirectory.Create();
        string source = temp.CreateFile("NoStandardError.cmd", "@echo off\r\nexit /b 0\r\n");
        var startInfo = new ProcessStartInfo
        {
            FileName = source,
            WorkingDirectory = temp.Path,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        var standardError = new StringBuilder();
        object?[] arguments = [startInfo, standardError, null];

        using Process process = InvokePrivateStatic<Process>("CreateProcess", arguments);
        Task standardErrorDrained = Assert.IsInstanceOfType<Task>(arguments[2]);

        Assert.IsTrue(process.EnableRaisingEvents);
        process.Start();
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();
        await Task.Run(process.WaitForExit, TestContext.CancellationToken);

        Task completed = await Task.WhenAny(standardErrorDrained, Task.Delay(TimeSpan.FromSeconds(5), TestContext.CancellationToken)).ConfigureAwait(false);
        Assert.AreSame(standardErrorDrained, completed);
        Assert.IsTrue(Assert.IsInstanceOfType<Task<bool>>(standardErrorDrained).Result);
        Assert.AreEqual(0, standardError.Length, "The end-of-stream callback must return after signaling the drain.");
    }

    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows, IgnoreMessage = "Uses a Windows batch file to produce redirected stderr.")]
    public async Task CreateProcessCapturesShortStandardErrorLine()
    {
        using var temp = TempDirectory.Create();
        string source = temp.CreateFile("WritesStandardError.cmd", "@echo off\r\necho expected-error 1>&2\r\n");
        var startInfo = new ProcessStartInfo
        {
            FileName = source,
            WorkingDirectory = temp.Path,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        var standardError = new StringBuilder();
        object?[] arguments = [startInfo, standardError, null];

        using Process process = InvokePrivateStatic<Process>("CreateProcess", arguments);
        Task standardErrorDrained = Assert.IsInstanceOfType<Task>(arguments[2]);
        process.Start();
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();
        await Task.Run(process.WaitForExit, TestContext.CancellationToken);
        await standardErrorDrained.ConfigureAwait(false);

        Assert.AreEqual("expected-error", standardError.ToString().Trim());
    }

    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows, IgnoreMessage = "Uses a Windows batch file to produce redirected stderr.")]
    public async Task CreateProcessRetainsOnlyMaximumStandardErrorTail()
    {
        using var temp = TempDirectory.Create();
        string source = temp.CreateFile(
            "WritesLargeStandardError.cmd",
            "@echo off\r\n"
            + "powershell.exe -NoProfile -Command \"[Console]::Error.WriteLine('x' * 70000)\"\r\n");
        var startInfo = new ProcessStartInfo
        {
            FileName = source,
            WorkingDirectory = temp.Path,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        var standardError = new StringBuilder();
        object?[] arguments = [startInfo, standardError, null];

        using Process process = InvokePrivateStatic<Process>("CreateProcess", arguments);
        Task standardErrorDrained = Assert.IsInstanceOfType<Task>(arguments[2]);
        process.Start();
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();
        await Task.Run(process.WaitForExit, TestContext.CancellationToken);
        await standardErrorDrained.ConfigureAwait(false);

        Assert.AreEqual(64 * 1024, standardError.Length);
        Assert.EndsWith(Environment.NewLine, standardError.ToString());
        Assert.IsTrue(standardError.ToString().TrimEnd().All(character => character == 'x'));
    }

    [TestMethod]
    public void SafeKillReturnsFalseForProcessThatAlreadyExited()
    {
        using Process process = StartExitedProcess(0);

        bool killed = InvokePrivateStatic<bool>("SafeKill", process, NullMtpClientLogger.Instance);

        Assert.IsFalse(killed);
    }

    [TestMethod]
    public void SafeKillKillsRunningProcessAndReturnsTrue()
    {
        using Process process = StartLongRunningProcess();
        var log = new List<string>();
        try
        {
            bool killed = InvokePrivateStatic<bool>(
                "SafeKill",
                process,
                new DelegateMtpClientLogger((_, message) => log.Add(message)));

            Assert.IsTrue(killed);
            Assert.IsTrue(process.HasExited);
            Assert.IsEmpty(log);
        }
        finally
        {
            KillProcessIfRunning(process);
        }
    }

    [TestMethod]
    public void SafeKillLogsFailureForUnstartedProcess()
    {
        using var process = new Process();
        var log = new List<(MtpClientLogLevel Level, string Message)>();

        bool killed = InvokePrivateStatic<bool>(
            "SafeKill",
            process,
            new DelegateMtpClientLogger((level, message) => log.Add((level, message))));

        Assert.IsFalse(killed);
        (MtpClientLogLevel Level, string Message) entry = Assert.ContainsSingle(log);
        Assert.AreEqual(MtpClientLogLevel.Debug, entry.Level);
        Assert.Contains("Killing the MTP server process threw:", entry.Message);
        Assert.Contains(nameof(InvalidOperationException), entry.Message);
    }

#if NET
    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows, IgnoreMessage = "Uses a Windows child process to distinguish whole-tree termination.")]
    public async Task SafeKillTerminatesEntireProcessTree()
    {
        using var temp = TempDirectory.Create();
        string childIdFile = Path.Combine(temp.Path, "child-id.txt");
        string survivedFile = Path.Combine(temp.Path, "child-survived.txt");
        string readyEventName = $"TestFx-ready-{Guid.NewGuid():N}";
        string releaseEventName = $"TestFx-release-{Guid.NewGuid():N}";
        using var readyEvent = new EventWaitHandle(false, EventResetMode.ManualReset, readyEventName);
        using var releaseEvent = new EventWaitHandle(false, EventResetMode.ManualReset, releaseEventName);
        string escapedChildIdFile = childIdFile.Replace("'", "''");
        string escapedSurvivedFile = survivedFile.Replace("'", "''");
        string source = temp.CreateFile(
            "ProcessTree.cmd",
            "@echo off\r\n"
            // Mutation runners can terminate the test host before finally executes. Bound both fixtures
            // independently so a broken product kill cannot leave an orphaned process tree indefinitely.
            + $"start \"\" /min powershell.exe -NoProfile -NonInteractive -Command \"[IO.File]::WriteAllText('{escapedChildIdFile}', $PID.ToString()); $ready = [Threading.EventWaitHandle]::OpenExisting('{readyEventName}'); $release = [Threading.EventWaitHandle]::OpenExisting('{releaseEventName}'); $null = $ready.Set(); if ($release.WaitOne([TimeSpan]::FromMinutes(2))) {{ [IO.File]::WriteAllText('{escapedSurvivedFile}', 'survived') }}\"\r\n"
            + "for /l %%i in (1,1,120) do ping 127.0.0.1 -n 2 > nul\r\n");
        using Process process = Process.Start(new ProcessStartInfo
        {
            FileName = source,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        Process? child = null;

        try
        {
            // Allow profiled PowerShell startup, but synchronize termination with an explicit rendezvous.
            var readinessLimit = TimeSpan.FromMinutes(1);
            Assert.IsTrue(
                readyEvent.WaitOne(readinessLimit),
                "The child process did not start before whole-tree termination was exercised.");
            child = Process.GetProcessById(int.Parse(File.ReadAllText(childIdFile), CultureInfo.InvariantCulture));

            bool killed = InvokePrivateStatic<bool>("SafeKill", process, NullMtpClientLogger.Instance);

            Assert.IsTrue(killed);
            releaseEvent.Set();
            using var completionTimeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
            completionTimeout.CancelAfter(TimeSpan.FromSeconds(30));
            await child.WaitForExitAsync(completionTimeout.Token);
            Assert.IsFalse(File.Exists(survivedFile), "Whole-tree termination must not leave the child process running.");
        }
        finally
        {
            releaseEvent.Set();
            if (child is not null)
            {
                KillProcessIfRunning(child);
                child.Dispose();
            }

            KillProcessIfRunning(process);
        }
    }
#endif

    [TestMethod]
    public async Task ShutdownPreservesNaturalExitCodeAfterDisposingProcess()
    {
        using var temp = TempDirectory.Create();
        string releaseFile = Path.Combine(temp.Path, "release.txt");
        // Program.cs runs this assembly as a child fixture that returns 23 when releaseFile is created.
        string source = typeof(MtpServerProcessTests).Assembly.Location;
        // Match the existing self-host fixture's allowance for profiled startup, not a product timeout.
        var readinessLimit = TimeSpan.FromMinutes(1);
        var options = new MtpServerClientOptions
        {
            ConnectionTimeout = readinessLimit,
            EnvironmentVariables = { [NaturalExitReleaseFileEnvironmentVariable] = releaseFile },
        };

        using MtpServerProcess process = await MtpServerProcess.StartAsync(source, options, TestContext.CancellationToken);
        Process launchedProcess = GetPrivateInstanceField<Process>(process, "_process");
        Assert.IsGreaterThan(0, process.ProcessId);
        Assert.IsNull(process.ExitCode);
        File.WriteAllText(releaseFile, string.Empty);
        using var completionTimeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        completionTimeout.CancelAfter(readinessLimit);
        await launchedProcess.WaitForExitAsync(completionTimeout.Token);
        Assert.AreEqual(23, process.ExitCode);
        Assert.AreEqual(0, process.ProcessId);

        await process.ShutdownAsync();

        Assert.AreEqual(23, process.ExitCode);
    }

#if NET
    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows, IgnoreMessage = "Uses repeated Windows batch-file process launches.")]
    // Retain the existing scheduling exclusion, but observe only resources owned by each failed launch.
    [DoNotParallelize]
    public async Task FailedLaunchDisposesProcessHandles()
    {
        using var temp = TempDirectory.Create();
        string source = temp.CreateFile(
            "NeverConnects.cmd",
            "@echo off\r\n"
            + "ping 127.0.0.1 -n 31 > nul\r\n");
        var options = new MtpServerClientOptions { ConnectionTimeout = TimeSpan.FromMilliseconds(50) };

        for (int i = 0; i < 12; i++)
        {
            var process = new DisposalTrackingProcess();
            try
            {
                _ = await Assert.ThrowsExactlyAsync<MtpServerConnectionClosedException>(
                    () => MtpServerProcess.StartAsync(source, options, TestContext.CancellationToken, () => process));

                Assert.AreEqual(1, process.DisposeCount, "Each failed launch must dispose its process exactly once before returning.");
                SafeProcessHandle handle = Assert.IsInstanceOfType<SafeProcessHandle>(process.HandleAtDisposal);
                Assert.IsFalse(handle.IsInvalid, "The failed launch must own a valid native process handle.");
                Assert.IsTrue(handle.IsClosed, "The failed launch must close its own process handle before returning.");
            }
            finally
            {
                // Keep fixture cleanup independent of the product path, including when disposal regresses.
                KillProcessIfRunning(process);
                process.Dispose();
            }
        }
    }
#endif

    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows, IgnoreMessage = "Windows has no execute bit, so this asserts the Windows-only branch.")]
    public void IsApphostCandidateOnWindowsReturnsTrueForExistingFile()
    {
        using var temp = TempDirectory.Create();
        string apphost = temp.CreateFile("App.exe");

        Assert.IsTrue(MtpServerProcess.IsApphostCandidate(apphost), "Windows has no execute bit, so existence is the whole check there.");
    }

#if NET
    [TestMethod]
    [OSCondition(
        ConditionMode.Exclude,
        OperatingSystems.Windows,
        IgnoreMessage = "Unix file modes are a Unix concept.")]
    [UnsupportedOSPlatform("windows")]
    public void IsApphostCandidateOnUnixReturnsFalseForNonExecutableFile()
    {
        using var temp = TempDirectory.Create();
        string apphost = temp.CreateFile("App");
        File.SetUnixFileMode(apphost, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        Assert.IsFalse(MtpServerProcess.IsApphostCandidate(apphost));
    }

    [TestMethod]
    [OSCondition(
        ConditionMode.Exclude,
        OperatingSystems.Windows,
        IgnoreMessage = "Unix file modes are a Unix concept.")]
    [UnsupportedOSPlatform("windows")]
    public void IsApphostCandidateOnUnixReturnsTrueForExecutableFile()
    {
        using var temp = TempDirectory.Create();
        string apphost = temp.CreateFile("App");
        MakeExecutable(apphost);

        Assert.IsTrue(MtpServerProcess.IsApphostCandidate(apphost));
    }

    /// <summary>
    /// Grants the owner execute permission only, so the test also proves the check does not require all three
    /// execute bits.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private static void MakeExecutable(string path)
        => File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
#endif

    private sealed class EmptyMessageHandler : Microsoft.Testing.Platform.ServerMode.IMessageHandler
    {
        public Task<Microsoft.Testing.Platform.ServerMode.RpcMessage?> ReadAsync(CancellationToken cancellationToken)
            => Task.FromResult<Microsoft.Testing.Platform.ServerMode.RpcMessage?>(null);

        public Task WriteRequestAsync(Microsoft.Testing.Platform.ServerMode.RpcMessage message, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    private sealed class TempDirectory : IDisposable
    {
        private TempDirectory(string path) => Path = path;

        public string Path { get; }

        public static TempDirectory Create()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"mtp-apphost-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(path);
            return new TempDirectory(path);
        }

        /// <summary>
        /// Creates an empty file in the directory and returns its full path. The content is irrelevant: the
        /// launcher only looks at the path, its existence, and its permissions.
        /// </summary>
        public string CreateFile(string fileName, string content = "")
        {
            string fullPath = System.IO.Path.Combine(Path, fileName);
            File.WriteAllText(fullPath, content);
            return fullPath;
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup: a temp directory left behind must never fail a test.
            }
        }
    }

    private sealed class ThrowingDisposeProcess : Process
    {
        public int DisposeCount { get; private set; }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                DisposeCount++;
                throw new IOException("process dispose failure");
            }
        }
    }

#if NET
    private sealed class DisposalTrackingProcess : Process
    {
        public int DisposeCount { get; private set; }

        public SafeProcessHandle? HandleAtDisposal { get; private set; }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeCount++;
                HandleAtDisposal ??= SafeHandle;
            }

            base.Dispose(disposing);
        }
    }
#endif

    internal static Process CreateFixtureProcess()
    {
        var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
#if NETCOREAPP
                FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
#else
                FileName = typeof(MtpServerProcessTests).Assembly.Location,
#endif
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
        };
#if NETCOREAPP
        process.StartInfo.ArgumentList.Add(typeof(MtpServerProcessTests).Assembly.Location);
#endif
        return process;
    }

    internal static void KillProcessIfRunning(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
#if NET
                process.Kill(entireProcessTree: true);
#else
                process.Kill();
#endif
                Assert.IsTrue(process.WaitForExit(30_000), "The test-owned process did not terminate after fixture cleanup killed it.");
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static Process StartExitedProcess(int exitCode)
    {
        Process process = Environment.OSVersion.Platform == PlatformID.Win32NT
            ? Process.Start(new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe",
                Arguments = $"/d /c exit {exitCode}",
                UseShellExecute = false,
            })!
            : Process.Start(new ProcessStartInfo
            {
                FileName = "/bin/sh",
                Arguments = $"-c \"exit {exitCode}\"",
                UseShellExecute = false,
            })!;
        process.WaitForExit();
        return process;
    }

    private static Process StartLongRunningProcess() => Environment.OSVersion.Platform == PlatformID.Win32NT
            ? Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "ping.exe"),
                Arguments = "127.0.0.1 -n 31",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            })!
            : Process.Start(new ProcessStartInfo
            {
                FileName = "/bin/sleep",
                Arguments = "30",
                UseShellExecute = false,
            })!;

    private static T InvokePrivateStatic<T>(string methodName, params object?[] arguments)
    {
        MethodInfo method = typeof(MtpServerProcess)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Single(candidate =>
            {
                if (candidate.Name != methodName)
                {
                    return false;
                }

                ParameterInfo[] parameters = candidate.GetParameters();
                if (parameters.Length != arguments.Length)
                {
                    return false;
                }

                for (int i = 0; i < parameters.Length; i++)
                {
                    if (parameters[i].IsOut || arguments[i] is null)
                    {
                        continue;
                    }

                    if (!parameters[i].ParameterType.IsInstanceOfType(arguments[i]))
                    {
                        return false;
                    }
                }

                return true;
            });

        try
        {
            return (T)method.Invoke(null, arguments)!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
    }

    private static T GetPrivateInstanceField<T>(object instance, string fieldName)
        => (T)(instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)
            ?? throw new InvalidOperationException($"Field '{fieldName}' is null."));

#if NET
    private async Task AssertPortCanBeReboundAsync(int port)
    {
        var stopwatch = Stopwatch.StartNew();
        SocketException? lastException = null;
        while (stopwatch.Elapsed < TimeSpan.FromSeconds(5))
        {
            var replacement = new TcpListener(IPAddress.Loopback, port);
            try
            {
                replacement.Start();
                return;
            }
            catch (SocketException ex)
            {
                lastException = ex;
                await Task.Delay(50, TestContext.CancellationToken);
            }
            finally
            {
                replacement.Stop();
            }
        }

        Assert.Fail($"Port {port} could not be rebound after server shutdown: {lastException}");
    }
#endif

    private async Task AssertDoesNotCaptureSynchronizationContextAsync(Func<Task> startOperation, Action releaseOperation)
    {
        var context = new RecordingSynchronizationContext();
        SynchronizationContext? previous = SynchronizationContext.Current;
        Task operation;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            operation = startOperation();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        releaseOperation();
        // This is a deadlock watchdog, not a startup benchmark: the profiled child has one minute to connect
        // and still needs time for teardown. PostCount detects context capture independently of scheduling speed.
        var completionLimit = TimeSpan.FromMinutes(2);
        Task completed = await Task.WhenAny(operation, Task.Delay(completionLimit, TestContext.CancellationToken)).ConfigureAwait(false);

        Assert.AreSame(operation, completed, "The operation did not complete before the deadlock watchdog expired.");
        await operation.ConfigureAwait(false);
        Assert.AreEqual(0, context.PostCount, "The operation captured and posted back to the caller's synchronization context.");
    }

    private sealed class RecordingSynchronizationContext : SynchronizationContext
    {
        private int _postCount;

        public int PostCount => _postCount;

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _postCount);
            ThreadPool.QueueUserWorkItem(_ => d(state));
        }
    }
}
