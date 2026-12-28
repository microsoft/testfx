// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

extern alias PlatformMSBuild;

using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Microsoft.Testing.Platform.Helpers;

using Moq;

using FailedTestInfoRequest = PlatformMSBuild::Microsoft.Testing.Extensions.MSBuild.Serializers.FailedTestInfoRequest;
using FailedTestInfoRequestSerializer = PlatformMSBuild::Microsoft.Testing.Extensions.MSBuild.Serializers.FailedTestInfoRequestSerializer;
using ModuleInfoRequest = PlatformMSBuild::Microsoft.Testing.Extensions.MSBuild.Serializers.ModuleInfoRequest;
using ModuleInfoRequestSerializer = PlatformMSBuild::Microsoft.Testing.Extensions.MSBuild.Serializers.ModuleInfoRequestSerializer;
using RunSummaryInfoRequest = PlatformMSBuild::Microsoft.Testing.Extensions.MSBuild.Serializers.RunSummaryInfoRequest;
using RunSummaryInfoRequestSerializer = PlatformMSBuild::Microsoft.Testing.Extensions.MSBuild.Serializers.RunSummaryInfoRequestSerializer;
using Task = System.Threading.Tasks.Task;
using TaskSystemEnvironment = PlatformMSBuild::Microsoft.Testing.Platform.Helpers.SystemEnvironment;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
[ResourceLock(MSBuildCompatibilityHelperTests.MSBuildCompatibilityHelperCacheResource, Mode = ResourceAccessMode.Read)]
public sealed class InvokeTestingPlatformTaskTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(true, DisplayName = "Captured output stays out of live sinks")]
    [DataRow(false, DisplayName = "Live output uses the appropriate sink")]
    [ResourceLock(WellKnownResources.Console)]
    public void Execute_CaptureOutputRoutesLiveLinesAndPersistsCompleteLog(bool captureOutput)
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        task.TestingPlatformCaptureOutput = new TaskItem(captureOutput.ToString(CultureInfo.InvariantCulture));
        string[] lines =
        [
            "ordinary 'quoted' & <tag>",
            "##[group]wire <&>",
            "##vso[task.logissue type=warning]wire",
            "##[endgroup]",
        ];
        List<BuildMessageEventArgs> messages = [];
        List<BuildErrorEventArgs> errors = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogMessageEvent(It.IsAny<BuildMessageEventArgs>())).Callback<BuildMessageEventArgs>(messages.Add);
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(errors.Add);
        task.BuildEngine = engine.Object;
        task.OnSimulatedLaunch = current =>
        {
            foreach (string line in lines)
            {
                current.InvokeLogEventsFromTextOutput(line);
            }

            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", "results"));
            current.DeliverRequest(new RunSummaryInfoRequest(1, 0, 1, 0, "1s", AllowSkipped: true));
        };
        TextWriter originalOut = Console.Out;
        using StringWriter stdout = new();
        Console.SetOut(stdout);
        try
        {
            Assert.IsTrue(task.Execute());
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        Assert.IsEmpty(errors);
        Assert.AreSequenceEqual(
            captureOutput ? [] : [(MessageImportance.High, "simulated output"), (MessageImportance.High, lines[0])],
            messages.Where(message => message.Message == "simulated output" || lines.Contains(message.Message))
                .Select(message => (message.Importance, message.Message)));
        Assert.AreEqual(
            captureOutput
                ? string.Empty
                : """
                ##[group]wire <&>
                ##vso[task.logissue type=warning]wire
                ##[endgroup]

                """.ReplaceLineEndings(),
            stdout.ToString().ReplaceLineEndings());
        const string ExpectedLog = """
            simulated output
            ordinary 'quoted' & <tag>
            ##[group]wire <&>
            ##vso[task.logissue type=warning]wire
            ##[endgroup]

            === COMMAND LINE ===
            simulated command


            """;
        MemoryStream log = fileSystem.CreatedFiles[Assert.ContainsSingle(fileSystem.CreatedFiles.Keys)];
        Assert.AreEqual(ExpectedLog.ReplaceLineEndings(), Encoding.Unicode.GetString(log.ToArray()).TrimStart('\uFEFF').ReplaceLineEndings());
        Assert.IsFalse(log.CanWrite);
    }

    [TestMethod]
    public async System.Threading.Tasks.Task ProcessStarted_HandlesRequestsFromTwoConnectedClients()
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        List<BuildErrorEventArgs> errors = [];
        System.Collections.Concurrent.ConcurrentQueue<BuildMessageEventArgs> messages = new();
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(errors.Add);
        engine.Setup(value => value.LogMessageEvent(It.IsAny<BuildMessageEventArgs>())).Callback<BuildMessageEventArgs>(messages.Enqueue);
        task.BuildEngine = engine.Object;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromSeconds(30));
        task.StartConnectionLoop();
        Type clientType = GetEmbeddedPipeType("Microsoft.Testing.Platform.IPC.NamedPipeClient");
        Type responseType = GetEmbeddedPipeType("Microsoft.Testing.Platform.IPC.Models.VoidResponse");
        using (IDisposable firstClient = CreateClient())
        using (IDisposable secondClient = CreateClient())
        {
            await (Task)clientType.GetMethod("ConnectAsync")!.Invoke(firstClient, [cancellation.Token])!;
            await SendAsync(firstClient, new ModuleInfoRequest("framework", "x64", "wire-results"));
            await (Task)clientType.GetMethod("ConnectAsync")!.Invoke(secondClient, [cancellation.Token])!;
            await SendAsync(secondClient, new RunSummaryInfoRequest(1, 0, 1, 0, "1s", AllowSkipped: true));
            await SendAsync(firstClient, new FailedTestInfoRequest("wire-failure", false, "1s", "wire failure message", "source stack", null, null, "wire.cs", 42));
        }

        Assert.IsTrue(task.Execute());
        Assert.AreEqual(1, task.SimulatedLaunches);
        Assert.HasCount(2, task.GetConnections());
        Assert.IsEmpty(errors);
        Assert.AreEqual(2, messages.Count(message => message.Importance == MessageImportance.Low && message.Message == $"Client connected to '{task.GetPipeName()}'"));
        string outputPath = Assert.ContainsSingle(fileSystem.CreatedFiles.Keys);
        Assert.AreEqual(Path.Combine("wire-results", "apphost_net9.0_x64.log"), outputPath);
        Assert.IsFalse(fileSystem.CreatedFiles[outputPath].CanWrite);
        Assert.AreEqual(
            """
            simulated output

            === COMMAND LINE ===
            simulated command


            """.ReplaceLineEndings(),
            Encoding.Unicode.GetString(fileSystem.CreatedFiles[outputPath].ToArray()).TrimStart('\uFEFF').ReplaceLineEndings());

        IDisposable CreateClient()
        {
            var client = (IDisposable)Activator.CreateInstance(clientType, task.GetPipeName(), new TaskSystemEnvironment(), false)!;
            MethodInfo register = clientType.GetMethod("RegisterSerializer")!;
            register.Invoke(client, [new ModuleInfoRequestSerializer(), typeof(ModuleInfoRequest)]);
            register.Invoke(client, [new FailedTestInfoRequestSerializer(), typeof(FailedTestInfoRequest)]);
            register.Invoke(client, [new RunSummaryInfoRequestSerializer(), typeof(RunSummaryInfoRequest)]);
            register.Invoke(client, [Activator.CreateInstance(GetEmbeddedPipeType("Microsoft.Testing.Platform.IPC.Serializers.VoidResponseSerializer")), responseType]);
            return client;
        }

        Task SendAsync(IDisposable client, object request)
        {
            MethodInfo send = clientType.GetMethod("RequestReplyAsync")!.MakeGenericMethod(request.GetType(), responseType);
            return (Task)send.Invoke(client, [request, cancellation.Token])!;
        }
    }

    [TestMethod]
    public async Task ProcessStarted_UnexpectedConnectionFailureIsReportedWithItsStackTrace()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, new StubFileSystem());
        task.TestingPlatformUseDirectExecutable = true;
        List<BuildErrorEventArgs> errors = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogMessageEvent(It.Is<BuildMessageEventArgs>(message => message.Message == $"Client connected to '{task.GetPipeName()}'")))
            .Throws(new InvalidOperationException("The listener could not log the accepted connection."));
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(errors.Add);
        task.BuildEngine = engine.Object;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromSeconds(30));

        task.StartConnectionLoop();
        Type clientType = GetEmbeddedPipeType("Microsoft.Testing.Platform.IPC.NamedPipeClient");
        using var client = (IDisposable)Activator.CreateInstance(clientType, task.GetPipeName(), new TaskSystemEnvironment(), false)!;
        await (Task)clientType.GetMethod("ConnectAsync")!.Invoke(client, [cancellation.Token])!;
        await task.GetConnectionLoop().WaitAsync(cancellation.Token);

        Assert.IsFalse(task.Execute());
        string message = Assert.ContainsSingle(errors).Message!;
        Assert.Contains("The listener could not log the accepted connection.", message);
        Assert.Contains("ProcessStarted", message);
    }

    [TestMethod]
    public void FileSystem_CreateNew_ExistingFileIsNotTruncated()
    {
        using AppHostTaskFixture fixture = new();
        string path = Path.Combine(fixture.DotnetRoot, "existing.log");
        const string original = "previous output must remain intact";
        File.WriteAllText(path, original);
        FileSystem fileSystem = new();

        Assert.ThrowsExactly<IOException>(() =>
        {
            using Stream stream = fileSystem.CreateNew(path);
        });

        Assert.AreEqual(original, File.ReadAllText(path));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void FileSystem_CreateNew_AcceptsWindowsDevicePath()
    {
        using AppHostTaskFixture fixture = new();
        string path = Path.Combine(fixture.DotnetRoot, "device.log");
        FileSystem fileSystem = new();

        using (Stream stream = fileSystem.CreateNew(@"\\.\" + path))
        {
            stream.WriteByte(42);
        }

        Assert.AreSequenceEqual(new byte[] { 42 }, File.ReadAllBytes(path));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FileSystem_CreateNew_SymbolicLinkIsNotFollowed(bool targetExists)
    {
        using AppHostTaskFixture fixture = new();
        string path = Path.Combine(fixture.DotnetRoot, "linked.log");
        string target = Path.Combine(fixture.DotnetRoot, "target.txt");
        const string original = "unrelated target";
        if (targetExists)
        {
            File.WriteAllText(target, original);
        }

        CreateSymbolicLinkOrSkip(path, target);
        FileSystem fileSystem = new();

        Assert.ThrowsExactly<IOException>(() =>
        {
            using Stream stream = fileSystem.CreateNew(path);
        });

        Assert.AreEqual(target, new FileInfo(path).LinkTarget);
        if (targetExists)
        {
            Assert.AreEqual(original, File.ReadAllText(target));
        }
        else
        {
            Assert.IsFalse(File.Exists(target));
        }
    }

    [TestMethod]
    [DataRow(true, 0, true)]
    [DataRow(false, 0, false)]
    [DataRow(true, 2, false)]
    public void Execute_ReconcilesToolExitAndRequiredHandshakeWithoutLaunchingProcess(bool direct, int exitCode, bool expectedSuccess)
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        string target = task.TargetPath.ItemSpec;
        task.TestingPlatformUseDirectExecutable = direct;
        task.SimulatedExitCode = exitCode;
        List<BuildMessageEventArgs> messages = [];
        List<BuildErrorEventArgs> errors = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogMessageEvent(It.IsAny<BuildMessageEventArgs>())).Callback<BuildMessageEventArgs>(messages.Add);
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(errors.Add);
        task.BuildEngine = engine.Object;

        Assert.AreEqual(expectedSuccess, task.Execute());
        Assert.AreEqual(1, task.SimulatedLaunches);
        Assert.AreEqual(exitCode, task.ExitCode);
        Assert.Contains("=== COMMAND LINE ===", task.GetCapturedOutput());
        Assert.Contains("simulated command", task.GetCapturedOutput());
        Assert.Contains(
            message => message.Importance == MessageImportance.Low && message.Message == "Tool command: 'simulated command'",
            messages);
        Assert.Contains(
            message => message.Importance == MessageImportance.High
                && message.Message == $"Run tests: '{target}' [{task.TargetFramework.ItemSpec}|{task.TestArchitecture.ItemSpec}]",
            messages);
        if (expectedSuccess)
        {
            Assert.IsEmpty(errors);
            Assert.Contains(
                message => message.Importance == MessageImportance.High
                    && message.Message == $"Tests succeeded: '{target}' [{task.TargetFramework.ItemSpec}|{task.TestArchitecture.ItemSpec}]",
                messages);
        }
        else
        {
            BuildErrorEventArgs error = Assert.ContainsSingle(errors);
            if (exitCode == 0)
            {
                Assert.Contains("apphost", error.Message!);
            }
            else
            {
                Assert.AreEqual(target, error.File);
                Assert.AreEqual("run failed", error.Code);
                Assert.Contains("simulated output", error.Message!);
            }
        }
    }

    [TestMethod]
    [DataRow(0, 0, 0, 0, true, "Failed!")]
    [DataRow(0, 0, 0, 0, false, "Failed!")]
    [DataRow(3, 0, 0, 3, true, "Passed!")]
    [DataRow(3, 0, 0, 3, false, "Failed!")]
    [DataRow(4, 0, 1, 3, false, "Passed!")]
    [DataRow(4, 1, 3, 0, true, "Failed!")]
    public void Execute_RunSummaryPreservesZeroTestsPolicyAndAllCounters(
        int total, int failed, int passed, int skipped, bool allowSkipped, string verdict)
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        List<BuildMessageEventArgs> messages = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogMessageEvent(It.IsAny<BuildMessageEventArgs>())).Callback<BuildMessageEventArgs>(messages.Add);
        task.BuildEngine = engine.Object;
        task.OnSimulatedLaunch = current =>
        {
            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", "first-results"));
            current.DeliverRequest(new RunSummaryInfoRequest(total, failed, passed, skipped, "3.5s", allowSkipped));
        };

        Assert.IsTrue(task.Execute(), "The summary's presentation must not replace the tool's exit code.");
        BuildMessageEventArgs summary = Assert.ContainsSingle(messages.Where(message => message.Message!.StartsWith(verdict, StringComparison.Ordinal)));
        Assert.Contains($"Failed: {failed}", summary.Message!);
        Assert.Contains($"Passed: {passed}", summary.Message!);
        Assert.Contains($"Skipped: {skipped}", summary.Message!);
        Assert.Contains($"Total: {total}", summary.Message!);
        Assert.Contains("3.5s", summary.Message!);
        Assert.Contains($"{Path.GetFileName(task.TargetPath.ItemSpec)} (net9.0|x64)", summary.Message!);
        Assert.AreEqual(1, task.SimulatedLaunches);
    }

    [TestMethod]
    public void Execute_PassesArchitectureSpecificDotnetRootToAppHost()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask(new FileSystem());
        task.TestingPlatformUseDirectExecutable = true;
        task.SimulatedExitCode = 0;
        task.EnvironmentVariables = ["CUSTOM_VARIABLE=value"];
        task.OnSimulatedLaunch = current => Assert.AreSequenceEqual(
            [$"{GetDotnetRootArchitectureVariableName()}={fixture.DotnetRoot}", "CUSTOM_VARIABLE=value"],
            current.EnvironmentVariables!);

        Assert.IsTrue(task.Execute());
        Assert.AreEqual(1, task.SimulatedLaunches);
    }

    [TestMethod]
    public void Execute_FirstModuleOwnsOutputFileAndCompleteHandshakeAllowsSuccess()
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        List<BuildMessageEventArgs> messages = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogMessageEvent(It.IsAny<BuildMessageEventArgs>())).Callback<BuildMessageEventArgs>(messages.Add);
        task.BuildEngine = engine.Object;
        task.OnSimulatedLaunch = current =>
        {
            current.DeliverRequest(new ModuleInfoRequest("first-framework", "first-architecture", "original-results"));
            current.DeliverRequest(new ModuleInfoRequest("retry-framework", "retry-architecture", "retry-results"));
            current.DeliverRequest(new RunSummaryInfoRequest(1, 0, 1, 0, "1s", AllowSkipped: true));
        };

        Assert.IsTrue(task.Execute());
        string path = Assert.ContainsSingle(fileSystem.CreatedFiles.Keys);
        Assert.AreEqual(Path.Combine("original-results", "apphost_net9.0_x64.log"), path);
        Assert.AreEqual("original-results", Assert.ContainsSingle(fileSystem.CreatedDirectories));
        string output = Encoding.Unicode.GetString(fileSystem.CreatedFiles[path].ToArray()).TrimStart('\uFEFF');
        Assert.AreEqual($"simulated output{Environment.NewLine}{Environment.NewLine}=== COMMAND LINE ==={Environment.NewLine}simulated command{Environment.NewLine}{Environment.NewLine}", output);
        Assert.IsFalse(fileSystem.CreatedFiles[path].CanWrite, "Execute must dispose the output stream.");
        Assert.ContainsSingle(messages.Where(message => message.Importance == MessageImportance.High
            && message.Message == $"Tests succeeded: '{task.TargetPath.ItemSpec}' [{task.TargetFramework.ItemSpec}|{task.TestArchitecture.ItemSpec}]"));
        Assert.DoesNotContain(message => message.Importance == MessageImportance.Low && message.Message!.Contains("=== COMMAND LINE ===", StringComparison.Ordinal), messages);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Execute_ModuleInfoCreatesResultsDirectoryBeforeOpeningLog(bool resultsDirectoryExists)
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask(new FileSystem());
        string resultsDirectory = Path.Combine(fixture.DotnetRoot, "nested", "results");
        if (resultsDirectoryExists)
        {
            Directory.CreateDirectory(resultsDirectory);
        }

        task.TestArchitecture = new TaskItem("x64");
        task.SimulatedExitCode = 0;
        task.OnSimulatedLaunch = current =>
        {
            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", resultsDirectory));
            current.DeliverRequest(new RunSummaryInfoRequest(1, 0, 1, 0, "1s", AllowSkipped: true));
        };

        Assert.IsTrue(task.Execute());
        Assert.IsTrue(Directory.Exists(resultsDirectory));
        string logPath = Path.Combine(resultsDirectory, "apphost_net9.0_x64.log");
        Assert.AreEqual(
            """
            simulated output

            === COMMAND LINE ===
            simulated command


            """.ReplaceLineEndings(),
            File.ReadAllText(logPath, Encoding.Unicode).ReplaceLineEndings());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Execute_RepeatedRunPreservesPreviousLog(bool hasModule)
    {
        using AppHostTaskFixture fixture = new();
        string resultsDirectory = hasModule
            ? Path.Combine(fixture.DotnetRoot, "custom results")
            : Path.Combine(fixture.DotnetRoot, "TestResults");
        Directory.CreateDirectory(resultsDirectory);
        string previousLog = Path.Combine(resultsDirectory, "apphost_net9.0_x64.log");
        const string previousOutput = "previous run output";
        File.WriteAllText(previousLog, previousOutput);
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask(new FileSystem());
        task.TestArchitecture = new TaskItem("x64");
        task.SimulatedExitCode = hasModule ? 0 : 5;
        if (hasModule)
        {
            task.OnSimulatedLaunch = current =>
            {
                current.DeliverRequest(new ModuleInfoRequest("framework", "x64", resultsDirectory));
                current.DeliverRequest(new RunSummaryInfoRequest(1, 0, 1, 0, "1s", AllowSkipped: true));
            };
        }

        Assert.AreEqual(hasModule, task.Execute());

        Assert.AreEqual(previousOutput, File.ReadAllText(previousLog));
        string newLog = Assert.ContainsSingle(Directory.GetFiles(resultsDirectory, "apphost_net9.0_x64_*.log"));
        Assert.AreEqual(
            """
            simulated output

            === COMMAND LINE ===
            simulated command


            """.ReplaceLineEndings(),
            File.ReadAllText(newLog, Encoding.Unicode).ReplaceLineEndings());
    }

    [TestMethod]
    [DataRow("a", 215)]
    [DataRow("\u00E9", 107)]
    [DataRow("\U0001F600", 53)]
    public void Execute_RepeatedRunWithLongAssemblyNameKeepsUniqueLogNameWithinLimit(string unit, int unixRetainedUnits)
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        string extension = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ".exe" : string.Empty;

        // Near the 255-byte limit, so the stable name still fits but a plain '_<guid>' suffix would not. The ASCII
        // prefix makes the surrogate-pair row end its shortened name exactly in the middle of a pair.
        string assemblyName = "abc" + string.Concat(Enumerable.Repeat(unit, 237 / Encoding.UTF8.GetByteCount(unit)));
        string target = Path.Combine(fixture.DotnetRoot, assemblyName + extension);

        // Direct execution, like the other simulated tests, so the result does not depend on finding a dotnet muxer
        // for the requested architecture. MSBuild's ToolTask requires that executable to exist on disk.
        File.WriteAllText(target, string.Empty);
        fileSystem.ExistingPaths.Add(target);
        task.TargetPath = new TaskItem(target);
        task.AssemblyName = new TaskItem(assemblyName);
        task.TargetFramework = new TaskItem("net9.0");
        task.TestArchitecture = new TaskItem("x64");
        task.TestingPlatformUseDirectExecutable = true;
        task.SimulatedExitCode = 5;
        string stableLog = Path.Combine(fixture.DotnetRoot, "TestResults", $"{assemblyName}_net9.0_x64.log");
        Assert.IsLessThanOrEqualTo(255, Encoding.UTF8.GetByteCount(Path.GetFileName(stableLog)));
        fileSystem.ExistingPaths.Add(stableLog);

        Assert.IsFalse(task.Execute());

        string newLog = Path.GetFileName(Assert.ContainsSingle(fileSystem.CreatedFiles.Keys));
        Assert.IsLessThanOrEqualTo(255, Encoding.UTF8.GetByteCount(newLog), newLog);
        Assert.MatchesRegex($"^abc(?:{unit})+_[0-9a-f]{{32}}\\.log$", newLog);
        if (!OperatingSystem.IsWindows())
        {
            Assert.AreEqual(3 + (unit.Length * unixRetainedUnits), newLog.LastIndexOf('_'));
        }
    }

    [TestMethod]
    [DataRow(217, false, "apph")]
    [DataRow(221, false, "")]
    [DataRow(217, true, "apph")]
    [DataRow(221, true, "")]
    public void Execute_RepeatedRunInDeepResultsDirectoryTruncatesOnlyOnWindows(int directoryLength, bool trailingSeparator, string windowsBaseName)
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        task.TargetFramework = new TaskItem("net9.0");
        task.TestArchitecture = new TaskItem("x64");
        task.TestingPlatformUseDirectExecutable = true;

        // The stable log path fits MAX_PATH, but a plain '_<guid>' suffix would not. The second row leaves exactly
        // enough room for the suffix alone: 259 - 221 (directory) - 1 (separator) = 37 = '_<guid>.log'.
        const string stableName = "apphost_net9.0_x64.log";
        string directory = Path.Combine(fixture.DotnetRoot, new string('d', directoryLength - fixture.DotnetRoot.Length - 1));
        Assert.AreEqual(directoryLength, directory.Length);
        string resultsDirectory = trailingSeparator ? directory + Path.DirectorySeparatorChar : directory;
        string stableLog = Path.Combine(resultsDirectory, stableName);
        fileSystem.ExistingPaths.Add(stableLog);
        task.OnSimulatedLaunch = current =>
        {
            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", resultsDirectory));
            current.DeliverRequest(new RunSummaryInfoRequest(1, 0, 1, 0, "1s", AllowSkipped: true));
        };

        Assert.IsTrue(task.Execute());

        string newLog = Assert.ContainsSingle(fileSystem.CreatedFiles.Keys);
        Assert.AreEqual(directory, Path.GetDirectoryName(newLog));
        string expectedBaseName = OperatingSystem.IsWindows() ? windowsBaseName : Path.GetFileNameWithoutExtension(stableName);
        if (OperatingSystem.IsWindows())
        {
            Assert.IsLessThanOrEqualTo(259, newLog.Length, newLog);
        }

        Assert.MatchesRegex($"^{expectedBaseName}_[0-9a-f]{{32}}\\.log$", Path.GetFileName(newLog));
    }

    [TestMethod]
    public void Execute_LogCollisionDisappearsBeforeFallbackStillCreatesUniqueLog()
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        string resultsDirectory = Path.Combine(fixture.DotnetRoot, "results");
        string stableLog = Path.Combine(resultsDirectory, "apphost_net9.0_x64.log");
        fileSystem.ExistingPaths.Add(stableLog);
        List<string> attempts = [];
        fileSystem.OnCreateNew = path =>
        {
            attempts.Add(path);
            if (path == stableLog)
            {
                Assert.IsTrue(fileSystem.ExistingPaths.Remove(path));
                throw new IOException("The log existed at create-new, but was removed before the exception was handled.");
            }
        };
        task.OnSimulatedLaunch = current =>
        {
            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", resultsDirectory));
            current.DeliverRequest(new RunSummaryInfoRequest(1, 0, 1, 0, "1s", AllowSkipped: true));
        };

        Assert.IsTrue(task.Execute());

        string newLog = Assert.ContainsSingle(fileSystem.CreatedFiles.Keys);
        Assert.AreSequenceEqual(new[] { stableLog, newLog }, attempts);
        Assert.AreEqual(resultsDirectory, Path.GetDirectoryName(newLog));
        Assert.MatchesRegex("^apphost_net9\\.0_x64_[0-9a-f]{32}\\.log$", Path.GetFileName(newLog));
        Assert.AreEqual(
            """
            simulated output

            === COMMAND LINE ===
            simulated command


            """.ReplaceLineEndings(),
            Encoding.Unicode.GetString(fileSystem.CreatedFiles[newLog].ToArray()).TrimStart('\uFEFF').ReplaceLineEndings());
        Assert.IsFalse(fileSystem.CreatedFiles[newLog].CanWrite);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Execute_ModuleInfoLogCreationFailureFailsWithoutUnboundedRetries(bool accessDenied)
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedLogTask(fixture, fileSystem, out List<BuildErrorEventArgs> errors);
        Exception? failure = null;
        List<string> attempts = [];
        fileSystem.OnCreateNew = path =>
        {
            attempts.Add(path);
            failure = accessDenied ? new UnauthorizedAccessException($"access denied: {path}") : new IOException($"write failed: {path}");
            throw failure;
        };
        string resultsDirectory = Path.Combine(fixture.DotnetRoot, "results");
        task.OnSimulatedLaunch = current =>
        {
            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", resultsDirectory));
            current.DeliverRequest(new RunSummaryInfoRequest(1, 0, 1, 0, "1s", AllowSkipped: true));
        };

        Assert.IsFalse(task.Execute());
        Assert.HasCount(2, attempts);
        Assert.AreEqual(Path.Combine(resultsDirectory, "apphost_net9.0_x64.log"), attempts[0]);
        Assert.AreEqual(resultsDirectory, Path.GetDirectoryName(attempts[1]));
        Assert.MatchesRegex("^apphost_net9\\.0_x64_[0-9a-f]{32}\\.log$", Path.GetFileName(attempts[1]));
        Assert.ContainsSingle(error => error.Message!.Contains(failure!.Message!, StringComparison.Ordinal), errors);
        Assert.IsEmpty(fileSystem.CreatedFiles);
    }

    [TestMethod]
    public void Execute_ExistingLogDirectorySymbolicLinkUsesUniqueLogWithoutChangingTarget()
    {
        using AppHostTaskFixture fixture = new();
        string resultsDirectory = Path.Combine(fixture.DotnetRoot, "results");
        Directory.CreateDirectory(resultsDirectory);
        string logPath = Path.Combine(resultsDirectory, "apphost_net9.0_x64.log");
        string target = Path.Combine(fixture.DotnetRoot, "target");
        Directory.CreateDirectory(target);
        string sentinel = Path.Combine(target, "sentinel.txt");
        const string original = "unrelated directory contents";
        File.WriteAllText(sentinel, original);
        CreateSymbolicLinkOrSkip(logPath, target, isDirectory: true);
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask(new FileSystem());
        task.TestArchitecture = new TaskItem("x64");
        task.SimulatedExitCode = 0;
        task.OnSimulatedLaunch = current =>
        {
            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", resultsDirectory));
            current.DeliverRequest(new RunSummaryInfoRequest(1, 0, 1, 0, "1s", AllowSkipped: true));
        };

        Assert.IsTrue(task.Execute());

        Assert.AreEqual(target, new DirectoryInfo(logPath).LinkTarget);
        Assert.AreEqual(sentinel, Assert.ContainsSingle(Directory.GetFileSystemEntries(target)));
        Assert.AreEqual(original, File.ReadAllText(sentinel));
        string newLog = Assert.ContainsSingle(Directory.GetFiles(resultsDirectory, "apphost_net9.0_x64_*.log"));
        Assert.AreEqual(
            """
            simulated output

            === COMMAND LINE ===
            simulated command


            """.ReplaceLineEndings(),
            File.ReadAllText(newLog, Encoding.Unicode).ReplaceLineEndings());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Execute_ExistingLogSymbolicLinkDoesNotCorruptTarget(bool targetExists)
    {
        using AppHostTaskFixture fixture = new();
        string resultsDirectory = Path.Combine(fixture.DotnetRoot, "custom results");
        Directory.CreateDirectory(resultsDirectory);
        string logPath = Path.Combine(resultsDirectory, "apphost_net9.0_x64.log");
        string target = Path.Combine(fixture.DotnetRoot, "target.txt");
        const string original = "unrelated target";
        if (targetExists)
        {
            File.WriteAllText(target, original);
        }

        CreateSymbolicLinkOrSkip(logPath, target);
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask(new FileSystem());
        task.TestArchitecture = new TaskItem("x64");
        task.SimulatedExitCode = 0;
        List<BuildErrorEventArgs> errors = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(errors.Add);
        task.BuildEngine = engine.Object;
        task.OnSimulatedLaunch = current =>
        {
            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", resultsDirectory));
            current.DeliverRequest(new RunSummaryInfoRequest(1, 0, 1, 0, "1s", AllowSkipped: true));
        };

        Assert.IsTrue(task.Execute());

        Assert.AreEqual(target, new FileInfo(logPath).LinkTarget);
        Assert.IsEmpty(errors);
        Assert.ContainsSingle(Directory.GetFiles(resultsDirectory, "apphost_net9.0_x64_*.log"));
        if (targetExists)
        {
            Assert.AreEqual(original, File.ReadAllText(target));
        }
        else
        {
            Assert.IsFalse(File.Exists(target));
        }
    }

    [TestMethod]
    [DataRow(false, false, 5, 1)]
    [DataRow(false, true, 5, 1)]
    [DataRow(true, false, 0, 0)]
    [DataRow(true, true, 0, 0)]
    [DataRow(true, false, -1, 1)]
    public void Execute_OutputFileCreationFailureFailsTask(bool hasModule, bool accessDenied, int exitCode, int expectedRunFailedErrors)
    {
        using AppHostTaskFixture fixture = new();
        const string message = "Cannot create the task-owned output log.";
        StubFileSystem fileSystem = new()
        {
            CreateFailure = accessDenied ? new UnauthorizedAccessException(message) : new IOException(message),
        };
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        task.TestingPlatformUseDirectExecutable = true;
        task.SimulatedExitCode = exitCode;
        task.MirrorLoggedErrorExitCode = true;
        List<BuildErrorEventArgs> errors = [];
        List<BuildMessageEventArgs> messages = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(errors.Add);
        engine.Setup(value => value.LogMessageEvent(It.IsAny<BuildMessageEventArgs>())).Callback<BuildMessageEventArgs>(messages.Add);
        task.BuildEngine = engine.Object;
        task.OnSimulatedLaunch = hasModule ? current => current.DeliverRequest(new ModuleInfoRequest("framework", "x64", "results")) : null;

        Assert.IsFalse(task.Execute());

        // The log-creation error is reported once. A run that passed (exit code 0) gets no "run failed" error. A
        // failed run without a log (invalid command line, or a real -1 exit) reports its captured output instead.
        BuildErrorEventArgs creationError = Assert.ContainsSingle(errors.Where(error => error.Message!.Contains(message, StringComparison.Ordinal)));
        Assert.DoesNotContain($"{nameof(StubFileSystem)}.{nameof(StubFileSystem.CreateNew)}", creationError.Message!);
        Assert.HasCount(1 + expectedRunFailedErrors, errors);
        Assert.AreSame(creationError, errors[0]);
        Assert.AreEqual(expectedRunFailedErrors, errors.Count(error => error.Code == "run failed" && error.Message!.Contains("simulated output", StringComparison.Ordinal)));
        BuildMessageEventArgs[] backupLogs = messages.Where(value => value.Importance == MessageImportance.Low
            && value.Message!.Contains("=== COMMAND LINE ===", StringComparison.Ordinal)).ToArray();
        if (hasModule && exitCode == 0)
        {
            Assert.AreEqual(
                """
                simulated output

                === COMMAND LINE ===
                simulated command

                """.ReplaceLineEndings(),
                Assert.ContainsSingle(backupLogs).Message!.ReplaceLineEndings());
        }
        else
        {
            Assert.IsEmpty(backupLogs);
        }
    }

    [TestMethod]
    public void Execute_ServerDisposalFailureStillReleasesOtherServersAndLog()
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        task.TestingPlatformUseDirectExecutable = true;
        List<BuildErrorEventArgs> errors = [];
        List<BuildMessageEventArgs> messages = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(errors.Add);
        engine.Setup(value => value.LogMessageEvent(It.IsAny<BuildMessageEventArgs>())).Callback<BuildMessageEventArgs>(messages.Add);
        task.BuildEngine = engine.Object;
        RecordingDisposable failingServer = new(new InvalidOperationException("Cannot stop the pipe server."));
        RecordingDisposable otherServer = new(failure: null);
        task.OnSimulatedLaunch = current =>
        {
            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", "results"));
            current.DeliverRequest(new RunSummaryInfoRequest(1, 0, 1, 0, "1s", AllowSkipped: true));
            current.AddConnection(failingServer);
            current.AddConnection(otherServer);
        };

        // The failure is reported as an error instead of escaping from Execute().
        Assert.IsFalse(task.Execute());

        Assert.IsTrue(failingServer.Disposed);
        Assert.IsTrue(otherServer.Disposed);
        Assert.IsFalse(Assert.ContainsSingle(fileSystem.CreatedFiles.Values).CanWrite);
        BuildErrorEventArgs error = Assert.ContainsSingle(errors);
        Assert.Contains("Cannot stop the pipe server.", error.Message!);
        Assert.Contains($"{nameof(RecordingDisposable)}.{nameof(RecordingDisposable.Dispose)}", error.Message!);
        Assert.DoesNotContain(message => message.Importance == MessageImportance.Low && message.Message!.Contains("=== COMMAND LINE ===", StringComparison.Ordinal), messages);
    }

    [TestMethod]
    public async Task Execute_LogCreationFinishingAfterConnectionTimeoutReleasesStreamAsync()
    {
        using AppHostTaskFixture fixture = new();
        using ManualResetEventSlim creatingLog = new();
        using ManualResetEventSlim releaseCreation = new();
        var rendezvousTimeout = TimeSpan.FromSeconds(30);
        StubFileSystem fileSystem = new()
        {
            OnCreateNew = _ =>
            {
                creatingLog.Set();
#pragma warning disable MSTEST0049 // The worker is released by the test's finally block, even on cancellation.
                Assert.IsTrue(releaseCreation.Wait(rendezvousTimeout + rendezvousTimeout), "The test did not release log creation.");
#pragma warning restore MSTEST0049
            },
        };
        using TestableInvokeTestingPlatformTask task = CreateSimulatedLogTask(fixture, fileSystem, out List<BuildErrorEventArgs> errors);
        const string TimeoutMessage = "The pipe server request loop did not stop before its deadline.";
        Task? request = null;
        task.OnSimulatedLaunch = current =>
        {
            current.AddConnection(new RecordingDisposable(new InvalidOperationException(TimeoutMessage)));
            request = Task.Run(() => current.DeliverRequest(new ModuleInfoRequest("framework", "x64", "results")), TestContext.CancellationToken);
            Assert.IsTrue(creatingLog.Wait(rendezvousTimeout, TestContext.CancellationToken), "The request did not reach log creation.");
        };

        try
        {
            Assert.IsFalse(task.Execute());
            Assert.Contains(TimeoutMessage, Assert.ContainsSingle(errors).Message!);
        }
        finally
        {
            releaseCreation.Set();
            if (request is not null)
            {
#pragma warning disable MSTEST0049 // Join the worker even if the test was canceled.
                await request.WaitAsync(rendezvousTimeout);
#pragma warning restore MSTEST0049
            }
        }

        using MemoryStream output = Assert.ContainsSingle(fileSystem.CreatedFiles.Values);
        Assert.IsFalse(output.CanWrite, "A log stream created after task teardown must be closed.");
    }

    [TestMethod]
    public void Dispose_ServerDisposalFailureRethrowsOriginalExceptionAfterReleasingEverything()
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        task.DeliverRequest(new ModuleInfoRequest("framework", "x64", "results"));
        InvalidOperationException failure = new("Cannot stop the pipe server.");
        RecordingDisposable failingServer = new(failure);
        RecordingDisposable otherServer = new(failure: null);
        task.AddConnection(failingServer);
        task.AddConnection(otherServer);

        Assert.AreSame(failure, Assert.ThrowsExactly<InvalidOperationException>(task.Dispose));

        Assert.IsTrue(otherServer.Disposed);
        Assert.IsFalse(Assert.ContainsSingle(fileSystem.CreatedFiles.Values).CanWrite);
    }

    [TestMethod]
    public void Dispose_SeveralServerDisposalFailuresAreAllReportedAfterReleasingEverything()
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        task.DeliverRequest(new ModuleInfoRequest("framework", "x64", "results"));
        InvalidOperationException firstFailure = new("Cannot stop the first pipe server.");
        IOException secondFailure = new("Cannot stop the second pipe server.");
        RecordingDisposable otherServer = new(failure: null);
        task.AddConnection(new RecordingDisposable(firstFailure));
        task.AddConnection(otherServer);
        task.AddConnection(new RecordingDisposable(secondFailure));

        AggregateException failure = Assert.ThrowsExactly<AggregateException>(task.Dispose);

        Assert.AreSequenceEqual(new Exception[] { firstFailure, secondFailure }, failure.InnerExceptions);
        Assert.IsTrue(otherServer.Disposed);
        Assert.IsFalse(Assert.ContainsSingle(fileSystem.CreatedFiles.Values).CanWrite);
    }

    [TestMethod]
    public void Execute_UniqueLogCreationFailureFailsTask()
    {
        using AppHostTaskFixture fixture = new();
        const string message = "Cannot create the unique output log.";
        string stableLog = Path.Combine("results", "apphost_net9.0_x64.log");
        StubFileSystem fileSystem = new()
        {
            CreateFailureForPath = path => path == stableLog ? null : new IOException(message),
        };
        fileSystem.ExistingPaths.Add(stableLog);
        using TestableInvokeTestingPlatformTask task = CreateSimulatedLogTask(fixture, fileSystem, out List<BuildErrorEventArgs> errors);
        task.OnSimulatedLaunch = current =>
        {
            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", "results"));
            current.DeliverRequest(new RunSummaryInfoRequest(1, 0, 1, 0, "1s", AllowSkipped: true));
        };

        Assert.IsFalse(task.Execute());

        // The fallback name already failed; the task reports that failure instead of letting it escape.
        Assert.Contains(message, Assert.ContainsSingle(errors).Message!);
        Assert.IsEmpty(fileSystem.CreatedFiles);
    }

    [TestMethod]
    public void Execute_ModuleInfoRetryCreatesLogAfterFailedFirstAttempt()
    {
        using AppHostTaskFixture fixture = new();
        const string message = "Cannot create the first output log.";
        StubFileSystem fileSystem = new() { CreateFailure = new IOException(message) };
        using TestableInvokeTestingPlatformTask task = CreateSimulatedLogTask(fixture, fileSystem, out List<BuildErrorEventArgs> errors);
        task.OnSimulatedLaunch = current =>
        {
            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", "first"));
            fileSystem.CreateFailure = null;
            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", "retry"));
            current.DeliverRequest(new RunSummaryInfoRequest(1, 0, 1, 0, "1s", AllowSkipped: true));
        };

        Assert.IsFalse(task.Execute());

        // A failed first attempt must not claim the module, so a later request (e.g. from Retry) creates the log.
        Assert.Contains(message, Assert.ContainsSingle(errors).Message!);
        Assert.AreEqual(Path.Combine("retry", "apphost_net9.0_x64.log"), Assert.ContainsSingle(fileSystem.CreatedFiles.Keys));
    }

    private static TestableInvokeTestingPlatformTask CreateSimulatedLogTask(AppHostTaskFixture fixture, StubFileSystem fileSystem, out List<BuildErrorEventArgs> errors)
    {
        TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        task.TargetFramework = new TaskItem("net9.0");
        task.TestArchitecture = new TaskItem("x64");
        task.TestingPlatformUseDirectExecutable = true;
        task.SimulatedExitCode = 0;
        task.MirrorLoggedErrorExitCode = true;
        List<BuildErrorEventArgs> loggedErrors = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(loggedErrors.Add);
        task.BuildEngine = engine.Object;
        errors = loggedErrors;
        return task;
    }

    [TestMethod]
    public void Execute_OutputWriterInitializationFailureDisposesStreamAndFailsTask()
    {
        using AppHostTaskFixture fixture = new();

        // Setting StreamWriter.AutoFlush to true flushes immediately, so the writer's initialization in
        // TryInitializeOutputFile fails before the writer owns the stream.
        using FailingFlushStream stream = new();
        StubFileSystem fileSystem = new() { OutputStream = stream };
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        task.TestingPlatformUseDirectExecutable = true;
        task.OnSimulatedLaunch = current => current.DeliverRequest(new ModuleInfoRequest("framework", "x64", "results"));
        List<BuildErrorEventArgs> errors = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(errors.Add);
        task.BuildEngine = engine.Object;

        Assert.IsFalse(task.Execute());

        Assert.IsFalse(stream.CanWrite);
        Assert.Contains(error => error.Message!.Contains("Cannot flush the output log.", StringComparison.Ordinal), errors);
    }

    [TestMethod]
    public void Execute_ModuleWithoutRunSummaryRejectsSuccessfulToolExit()
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        List<BuildErrorEventArgs> errors = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(errors.Add);
        task.BuildEngine = engine.Object;
        task.OnSimulatedLaunch = current => current.DeliverRequest(new ModuleInfoRequest("framework", "x64", "results"));

        Assert.IsFalse(task.Execute());
        Assert.AreEqual(0, task.ExitCode);
        Assert.Contains("run summary", Assert.ContainsSingle(errors).Message!.ToLowerInvariant());
        Assert.IsFalse(Assert.ContainsSingle(fileSystem.CreatedFiles.Values).CanWrite);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux | OperatingSystems.OSX)]
    public async Task Dispose_RemovesTheUnixListenerEvenIfNoClientConnected()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromSeconds(30));
        string socketPath = task.GetPipeName();
        var listenerCreated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new FileSystemWatcher(Path.GetDirectoryName(socketPath)!, Path.GetFileName(socketPath))
        {
            NotifyFilter = NotifyFilters.FileName,
        };
        watcher.Created += (_, _) => listenerCreated.TrySetResult();
        watcher.Error += (_, eventArgs) => listenerCreated.TrySetException(eventArgs.GetException());
        watcher.EnableRaisingEvents = true;

        task.StartConnectionLoop();
        if (File.Exists(socketPath))
        {
            listenerCreated.TrySetResult();
        }

        await listenerCreated.Task.WaitAsync(cancellation.Token);
        task.Dispose();

        Assert.IsFalse(File.Exists(socketPath), $"The unaccepted listener still owns '{socketPath}'.");
    }

    [TestMethod]
    public void Dispose_ReportsAConnectionLoopFailureAndReleasesConnectedServers()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        var failure = new InvalidOperationException("The listener failed.");
        var otherServer = new RecordingDisposable(failure: null);
        task.SetConnectionLoop(Task.FromException(failure));
        task.AddConnection(otherServer);

        AggregateException error = Assert.ThrowsExactly<AggregateException>(task.Dispose);

        Assert.AreSame(failure, Assert.ContainsSingle(error.InnerExceptions));
        Assert.IsTrue(otherServer.Disposed);
    }

    [TestMethod]
    public void Dispose_SuppressesFinalizationOfADerivedTask()
    {
        TaskCompletionSource finalized = new(TaskCreationOptions.RunContinuationsAsynchronously);
        WeakReference task = CreateAndDispose(finalized);

        GC.Collect();
        GC.WaitForPendingFinalizers();

        Assert.IsFalse(task.IsAlive);
        Assert.IsFalse(finalized.Task.IsCompleted);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference CreateAndDispose(TaskCompletionSource finalized)
        {
            FinalizableInvokeTestingPlatformTask task = new(finalized)
            {
                TargetPath = new TaskItem("test.dll"),
                TargetFramework = new TaskItem("net10.0"),
                TestArchitecture = new TaskItem("AnyCPU"),
                TargetFrameworkIdentifier = new TaskItem(".NETCoreApp"),
                TestingPlatformShowTestsFailure = new TaskItem("false"),
                TestingPlatformCaptureOutput = new TaskItem("false"),
                ProjectFullPath = new TaskItem("test.csproj"),
            };
            task.Dispose();
            return new WeakReference(task);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [ResourceLock(StackTraceHelperTests.RegexCacheResource, Mode = ResourceAccessMode.Read)]
    public void Execute_FailedTestRequestHonorsShowFailuresAndPreservesSourceLocation(bool showFailures)
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        task.TestingPlatformUseDirectExecutable = true;
        task.TestingPlatformShowTestsFailure = new TaskItem(showFailures.ToString(CultureInfo.InvariantCulture));
        List<BuildErrorEventArgs> errors = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(errors.Add);
        task.BuildEngine = engine.Object;
        task.OnSimulatedLaunch = current => current.DeliverRequest(
            new FailedTestInfoRequest("failure-name", false, "1s", "expected error", "source stack", null, null, "source.cs", 42));

        Assert.IsTrue(task.Execute());
        if (showFailures)
        {
            BuildErrorEventArgs error = Assert.ContainsSingle(errors);
            Assert.AreEqual("source.cs", error.File);
            Assert.AreEqual(42, error.LineNumber);
            Assert.Contains("failure-name", error.Message!);
            Assert.Contains("expected error", error.Message!);
        }
        else
        {
            Assert.IsEmpty(errors);
        }
    }

    internal static void AssertLegacyRunLogs()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, new StubFileSystem());
        task.TestingPlatformShowTestsFailure = new TaskItem("true");
        List<BuildMessageEventArgs> messages = [];
        List<BuildErrorEventArgs> errors = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogMessageEvent(It.IsAny<BuildMessageEventArgs>())).Callback<BuildMessageEventArgs>(messages.Add);
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(errors.Add);
        task.BuildEngine = engine.Object;
        task.OnSimulatedLaunch = current =>
        {
            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", "results"));
            current.DeliverRequest(new FailedTestInfoRequest("legacy failure", false, "1s", "failure details", null, null, null, "legacy.cs", 27));
            current.DeliverRequest(new RunSummaryInfoRequest(1, 1, 0, 0, "1s", AllowSkipped: true));
        };

        Assert.IsTrue(task.Execute());

        Assert.AreEqual("legacy.cs", Assert.ContainsSingle(errors).File);
        Assert.ContainsSingle(message => message.Importance == MessageImportance.Low && message.Message == $"legacy failure (1s): failure details{Environment.NewLine}", messages);
        BuildMessageEventArgs summary = Assert.ContainsSingle(messages.Where(message => message.Importance == MessageImportance.High
            && message.Message!.StartsWith("Failed!", StringComparison.Ordinal)));
        Assert.AreEqual(typeof(BuildMessageEventArgs), summary.GetType());
        Assert.Contains("Failed: 1", summary.Message!);
    }

    [TestMethod]
    [DataRow(false, 5)]
    [DataRow(true, 2)]
    [DataRow(true, 5)]
    public void Execute_FailedToolPersistsOutputInDefaultOrModuleOwnedLog(bool hasModule, int exitCode)
    {
        using AppHostTaskFixture fixture = new();
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, fileSystem);
        task.SimulatedExitCode = exitCode;
        List<BuildErrorEventArgs> errors = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(errors.Add);
        task.BuildEngine = engine.Object;
        if (hasModule)
        {
            task.OnSimulatedLaunch = current => current.DeliverRequest(new ModuleInfoRequest("framework", "x64", "module-results"));
        }

        Assert.IsFalse(task.Execute());
        string directory = hasModule ? "module-results" : Path.Combine(fixture.DotnetRoot, "TestResults");
        string path = Path.Combine(directory, "apphost_net9.0_x64.log");
        Assert.AreEqual(path, Assert.ContainsSingle(fileSystem.CreatedFiles.Keys));
        Assert.Contains("simulated output", Encoding.Unicode.GetString(fileSystem.CreatedFiles[path].ToArray()));
        Assert.Contains("simulated command", Encoding.Unicode.GetString(fileSystem.CreatedFiles[path].ToArray()));
        Assert.Contains(path, Assert.ContainsSingle(errors).Message!);
        Assert.AreEqual("run failed", errors[0].Code);
        Assert.AreEqual(task.TargetPath.ItemSpec, errors[0].File);
        Assert.AreEqual(exitCode, task.ExitCode);
        Assert.IsFalse(fileSystem.CreatedFiles[path].CanWrite);
        Assert.AreEqual(directory, Assert.ContainsSingle(fileSystem.CreatedDirectories));
    }

    [TestMethod]
    public void Execute_RunSummaryPublishesExactTerminalLoggerMetadata()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = CreateSimulatedTask(fixture, new StubFileSystem());
        List<BuildMessageEventArgs> messages = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogMessageEvent(It.IsAny<BuildMessageEventArgs>())).Callback<BuildMessageEventArgs>(messages.Add);
        task.BuildEngine = engine.Object;
        task.OnSimulatedLaunch = current =>
        {
            current.DeliverRequest(new ModuleInfoRequest("framework", "x64", "results"));
            current.DeliverRequest(new RunSummaryInfoRequest(19, 3, 11, 5, "1s 234ms", AllowSkipped: true));
        };

        Assert.IsTrue(task.Execute());

        ExtendedBuildMessageEventArgs summary = Assert.ContainsSingle(messages.OfType<ExtendedBuildMessageEventArgs>());
        Assert.AreEqual("TLTESTFINISH", summary.ExtendedType);
        Assert.AreEqual(MessageImportance.High, summary.Importance);
        Assert.AreEqual(
            $"Failed! - Failed: 3, Passed: 11, Skipped: 5, Total: 19, Duration: 1s 234ms - {Path.GetFileName(task.TargetPath.ItemSpec)} (net9.0|x64)",
            summary.Message);
        Assert.IsNotNull(summary.ExtendedMetadata);
        Assert.HasCount(5, summary.ExtendedMetadata);
        Assert.AreEqual("19", summary.ExtendedMetadata["total"]);
        Assert.AreEqual("11", summary.ExtendedMetadata["passed"]);
        Assert.AreEqual("5", summary.ExtendedMetadata["skipped"]);
        Assert.AreEqual("3", summary.ExtendedMetadata["failed"]);
        Assert.AreEqual("1s 234ms", summary.ExtendedMetadata["duration"]);
    }

    private static void CreateSymbolicLinkOrSkip(string path, string target, bool isDirectory = false)
    {
        try
        {
            if (isDirectory)
            {
                Directory.CreateSymbolicLink(path, target);
            }
            else
            {
                File.CreateSymbolicLink(path, target);
            }
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            Assert.Inconclusive($"Creating a symbolic link on Windows requires Developer Mode or the symbolic link privilege: {ex.Message}");
        }
    }

    private static TestableInvokeTestingPlatformTask CreateSimulatedTask(AppHostTaskFixture fixture, StubFileSystem fileSystem)
    {
        string extension = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ".exe" : string.Empty;
        string target = Path.Combine(fixture.DotnetRoot, $"apphost{extension}");
        fileSystem.ExistingPaths.Add(target);
        return new TestableInvokeTestingPlatformTask(fileSystem)
        {
            TargetPath = new TaskItem(target),
            SimulatedExitCode = 0,
            TargetDir = new TaskItem($"{fixture.DotnetRoot}{Path.DirectorySeparatorChar}"),
            AssemblyName = new TaskItem("apphost"),
            NativeExecutableExtension = new TaskItem(extension),
            UseAppHost = new TaskItem("true"),
            IsExecutable = new TaskItem("true"),
        };
    }

    // Embedded transport types are intentionally hidden from cross-assembly C# consumers.
    private static Type GetEmbeddedPipeType(string fullName)
        => typeof(InvokeTestingPlatformTask).Assembly.GetType(fullName, throwOnError: true)!;

    [TestMethod]
    [OSCondition(OperatingSystems.Linux | OperatingSystems.OSX)]
    public void ToolResolution_TargetWithoutExeSuffixUsesItsOwnToolName()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.TargetPath = new TaskItem(Path.Combine(fixture.DotnetRoot, "custom-test-runner"));
        task.UseAppHost = new TaskItem("false");

        Assert.AreEqual("custom-test-runner", task.GetToolName());
    }

    [TestMethod]
    public void ToolResolution_DirectExecutableUsesTargetPathEvenWithAppHostInputs()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.TestingPlatformUseDirectExecutable = true;
        string target = Path.Combine(fixture.DotnetRoot, "direct target.exe");
        task.TargetPath = new TaskItem(target);

        Assert.AreEqual("direct target.exe", task.GetToolName());
        Assert.AreEqual(target, task.GetFullToolPath());
        Assert.ThrowsExactly<NotSupportedException>(() => task.ToolExe = "override.exe");
    }

    [TestMethod]
    public void ToolResolution_AppHostUsesConstructedRunCommandInsteadOfMuxer()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        string expected = Path.Combine(fixture.DotnetRoot, RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "apphost.exe" : "apphost");
        task.TargetPath = new TaskItem(Path.Combine(fixture.DotnetRoot, "assembly.dll"));
        List<string> events = [];
        task.BuildEngine = CreateToolResolutionEngine(events);

        Assert.AreEqual(Path.GetFileName(expected), task.GetToolName());
        Assert.AreSequenceEqual([$"message:Low:Constructed target path via similar logic as to RunCommand: '{expected}'"], events);
        Assert.AreEqual(expected, task.GetFullToolPath());
        string command = task.GetGeneratedCommandLine();
        Assert.DoesNotContain("exec", command);
        Assert.DoesNotContain("assembly.dll", command);
        Assert.Contains(task.GetPipeName(), command);
    }

    [TestMethod]
    [DataRow("false", "true")]
    [DataRow("invalid", "true")]
    [DataRow("true", "false")]
    [DataRow("true", "invalid")]
    public void ToolResolution_NonAppHostFlagsUseCompatibleExplicitMuxer(string executable, string appHost)
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.TargetPath = new TaskItem(Path.Combine(fixture.DotnetRoot, "assembly.DLL"));
        task.IsExecutable = new TaskItem(executable);
        task.UseAppHost = new TaskItem(appHost);
        List<string> events = [];
        task.BuildEngine = CreateToolResolutionEngine(events);

        string muxerName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "dotnet.exe" : "dotnet";
        Assert.AreEqual(muxerName, task.GetToolName());
        events.Clear();
        Assert.AreEqual(task.DotnetHostPath!.ItemSpec, task.GetFullToolPath());
        Assert.AreSequenceEqual(
            [
                $"message:Low:Target path is a dll '{task.TargetPath.ItemSpec}'",
                $"message:Low:Tool name: '{muxerName}'",
                $"message:Low:dotnet muxer tool path found using DOTNET_HOST_PATH environment variable: '{task.DotnetHostPath.ItemSpec}'",
            ],
            events);
        Assert.IsTrue(task.GetGeneratedCommandLine().StartsWith("exec ", StringComparison.Ordinal));
        Assert.Contains("assembly.DLL", task.GetGeneratedCommandLine());
    }

    [TestMethod]
    public void ToolResolution_MissingConstructedAppHostFallsBackToCompatibleMuxer()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.AssemblyName = new TaskItem("missing-apphost");
        task.TargetPath = new TaskItem(Path.Combine(fixture.DotnetRoot, "assembly.dll"));

        Assert.AreEqual(RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "dotnet.exe" : "dotnet", task.GetToolName());
        Assert.AreEqual(task.DotnetHostPath!.ItemSpec, task.GetFullToolPath());
    }

    [TestMethod]
    public void GenerateCommandLineCommands_QuotesTargetAndPreservesUserArgumentsAndRunSettings()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        string target = Path.Combine(fixture.DotnetRoot, "assembly with spaces.dll");
        task.TargetPath = new TaskItem(target);
        task.UseAppHost = new TaskItem("false");
        task.TestingPlatformCommandLineArguments = new TaskItem("--filter \"name contains spaces\"");
        task.VSTestCLIRunSettings = [new TaskItem("--setting first=value"), new TaskItem("--setting second=value")];

        string actual = task.GetGeneratedCommandLine();

        Assert.AreEqual(
            $"exec \"{target}\" --internal-msbuild-node {task.GetPipeName()} --filter \"name contains spaces\"  --setting first=value --setting second=value",
            actual);
    }

    [TestMethod]
    public void ValidateParameters_ReportsExactInvalidTargetAndAcceptsExistingTarget()
    {
        StubFileSystem fileSystem = new();
        using TestableInvokeTestingPlatformTask task = new(fileSystem);
        List<BuildErrorEventArgs> errors = [];
        var engine = new Mock<IBuildEngine>();
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>())).Callback<BuildErrorEventArgs>(errors.Add);
        task.BuildEngine = engine.Object;
        task.TargetPath = new TaskItem("missing-target.dll");

        Assert.IsFalse(task.InvokeValidateParameters());
        Assert.Contains("missing-target.dll", Assert.ContainsSingle(errors).Message!);
        fileSystem.ExistingPaths.Add("missing-target.dll");
        Assert.IsTrue(task.InvokeValidateParameters());
        Assert.ContainsSingle(errors);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void ToolResolution_FrameworkExecutableIsRunDirectlyOnWindows()
    {
        using TestableInvokeTestingPlatformTask task = new();
        task.TargetFrameworkIdentifier = new TaskItem(".NETFramework");
        task.TargetPath = new TaskItem("framework.exe");

        Assert.AreEqual("framework.exe", task.GetToolName());
        Assert.AreEqual("framework.exe", task.GetFullToolPath());
        Assert.DoesNotContain("exec", task.GetGeneratedCommandLine());
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void ToolResolution_FrameworkIgnoresExistingAppHostInputs()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.TargetFrameworkIdentifier = new TaskItem(".NETFramework");
        string target = Path.Join(fixture.DotnetRoot, "framework tests.exe");
        task.TargetPath = new TaskItem(target);

        Assert.AreEqual("framework tests.exe", task.GetToolName());
        Assert.AreEqual(target, task.GetFullToolPath());
        Assert.AreEqual($"--internal-msbuild-node {task.GetPipeName()}", task.GetGeneratedCommandLine());
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void GenerateCommandLineCommands_FrameworkExecutableNamedDotnetDoesNotUseExec()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.TargetFrameworkIdentifier = new TaskItem(".NETFramework");
        string target = Path.Join(fixture.DotnetRoot, "dotnet.exe");
        task.TargetPath = new TaskItem(target);

        Assert.AreEqual("dotnet.exe", task.GetToolName());
        Assert.AreEqual(target, task.GetFullToolPath());
        Assert.AreEqual($"--internal-msbuild-node {task.GetPipeName()}", task.GetGeneratedCommandLine());
    }

    [TestMethod]
    [DataRow("##[group]Tests: MyAssembly (net9.0)", true)]
    [DataRow("##[endgroup]", true)]
    [DataRow("##[section]Section", true)]
    [DataRow("##vso[task.logissue type=error]boom", true)]
    [DataRow("##vso[task.uploadsummary]/path/to/summary.md", true)]
    [DataRow("Passed! - MyTest (1ms)", false)]
    [DataRow("Running tests: MyAssembly.dll", false)]
    [DataRow("  ##[group]indented is not a command", false)]
    [DataRow("#[group]not-a-command", false)]
    [DataRow("", false)]
    public void IsAzureDevOpsLoggingCommand_ClassifiesLinesCorrectly(string line, bool expected)
        => Assert.AreEqual(expected, InvokeTestingPlatformTask.IsAzureDevOpsLoggingCommand(line));

    [TestMethod]
    [ResourceLock(WellKnownResources.Console)] // Mutates process-wide Console.Out; must not overlap with other tests capturing/using the console.
    public void LogEventsFromTextOutput_AzureDevOpsCommands_AreWrittenToStdoutAtColumnZero_NotThroughMSBuildLog()
    {
        List<string> loggedMessages = [];
        Mock<IBuildEngine> buildEngine = new();
        buildEngine
            .Setup(x => x.LogMessageEvent(It.IsAny<BuildMessageEventArgs>()))
            .Callback<BuildMessageEventArgs>(e => loggedMessages.Add(e.Message ?? string.Empty));

        TestableInvokeTestingPlatformTask task = new() { BuildEngine = buildEngine.Object };

        TextWriter originalOut = Console.Out;
        using StringWriter capturedStdout = new();
        Console.SetOut(capturedStdout);
        try
        {
            task.InvokeLogEventsFromTextOutput("##[group]Tests: MyAssembly (net9.0)");
            task.InvokeLogEventsFromTextOutput("##[endgroup]");
            task.InvokeLogEventsFromTextOutput("normal output line");
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        string[] stdoutLines = capturedStdout.ToString().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);

        // Azure DevOps commands are written verbatim to stdout at column 0 (exact element match => no indentation).
        Assert.IsTrue(stdoutLines.Contains("##[group]Tests: MyAssembly (net9.0)"), capturedStdout.ToString());
        Assert.IsTrue(stdoutLines.Contains("##[endgroup]"), capturedStdout.ToString());

        // ...and are NOT routed through the MSBuild logger, which would indent them and break Azure DevOps parsing.
        string joinedMessages = string.Join('\n', loggedMessages);
        Assert.DoesNotContain("##[group]", joinedMessages);
        Assert.DoesNotContain("##[endgroup]", joinedMessages);

        // Regular output keeps flowing through the MSBuild logger and does not leak to stdout.
        Assert.Contains("normal output line", loggedMessages);
        Assert.DoesNotContain("normal output line", capturedStdout.ToString());
        Assert.AreEqual(
            "##[group]Tests: MyAssembly (net9.0)"
                + Environment.NewLine
                + "##[endgroup]"
                + Environment.NewLine
                + "normal output line"
                + Environment.NewLine,
            task.GetCapturedOutput());
    }

    [TestMethod]
    public void AddAppHostDotnetRootEnvironmentVariable_SkipsAnExplicitHostWithoutDirectory()
    {
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        string host = $"testfx-relative-host-{Guid.NewGuid():N}";
        using (File.Open(host, FileMode.CreateNew))
        {
        }

        try
        {
            task.DotnetHostPath = new TaskItem(host);
            task.EnvironmentVariables = ["CUSTOM_VARIABLE=value"];

            task.InvokeAddAppHostDotnetRootEnvironmentVariable();

            Assert.AreSequenceEqual(["CUSTOM_VARIABLE=value"], task.EnvironmentVariables);
        }
        finally
        {
            File.Delete(host);
        }
    }

    [TestMethod]
    public void AddAppHostDotnetRootEnvironmentVariable_AddsArchitectureSpecificVariableBeforeUserVariables()
    {
        using AppHostTaskFixture fixture = new();
        TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.EnvironmentVariables = ["CUSTOM_VARIABLE=value"];

        task.InvokeAddAppHostDotnetRootEnvironmentVariable();

        Assert.IsNotNull(task.EnvironmentVariables);
        Assert.HasCount(2, task.EnvironmentVariables);
        Assert.AreEqual($"{GetDotnetRootArchitectureVariableName()}={fixture.DotnetRoot}", task.EnvironmentVariables[0]);
        Assert.AreEqual("CUSTOM_VARIABLE=value", task.EnvironmentVariables[1]);
    }

    [TestMethod]
    public void AddAppHostDotnetRootEnvironmentVariable_WithNoUserVariables_AddsOnlyResolvedVariableAndLogsIt()
    {
        using AppHostTaskFixture fixture = new();
        List<BuildMessageEventArgs> messages = [];
        Mock<IBuildEngine> buildEngine = new();
        buildEngine
            .Setup(engine => engine.LogMessageEvent(It.IsAny<BuildMessageEventArgs>()))
            .Callback<BuildMessageEventArgs>(messages.Add);
        TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.BuildEngine = buildEngine.Object;

        task.InvokeAddAppHostDotnetRootEnvironmentVariable();

        Assert.IsNotNull(task.EnvironmentVariables);
        Assert.AreSequenceEqual(
            [$"{GetDotnetRootArchitectureVariableName()}={fixture.DotnetRoot}"],
            task.EnvironmentVariables);
        Assert.Contains(
            message => message.Importance == MessageImportance.Low
                && message.Message == $"Setting '{GetDotnetRootArchitectureVariableName()}' to '{fixture.DotnetRoot}' for apphost runtime resolution.",
            messages);
    }

    [TestMethod]
    public void AddAppHostDotnetRootEnvironmentVariable_UsesRequestedEnvironmentVariableComparison()
    {
        using AppHostTaskFixture fixture = new();
        string variableName = GetDotnetRootArchitectureVariableName();

        TestableInvokeTestingPlatformTask windowsTask = fixture.CreateTask();
        windowsTask.EnvironmentVariables = [$"{variableName.ToLowerInvariant()}=explicit"];
        windowsTask.InvokeAddAppHostDotnetRootEnvironmentVariable(
            RuntimeInformation.ProcessArchitecture,
            isWindows: true,
            Environment.Is64BitOperatingSystem);
        Assert.AreSequenceEqual(
            [$"{variableName.ToLowerInvariant()}=explicit"],
            windowsTask.EnvironmentVariables!);

        TestableInvokeTestingPlatformTask unixTask = fixture.CreateTask();
        unixTask.EnvironmentVariables = [$"{variableName.ToLowerInvariant()}=explicit"];
        unixTask.InvokeAddAppHostDotnetRootEnvironmentVariable(
            RuntimeInformation.ProcessArchitecture,
            isWindows: false,
            Environment.Is64BitOperatingSystem);
        Assert.AreSequenceEqual(
            [$"{variableName}={fixture.DotnetRoot}", $"{variableName.ToLowerInvariant()}=explicit"],
            unixTask.EnvironmentVariables!);
    }

    [TestMethod]
    public void AddAppHostDotnetRootEnvironmentVariable_DoesNotOverrideExplicitDotnetRoot()
    {
        using AppHostTaskFixture fixture = new();
        TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.EnvironmentVariables = ["DOTNET_ROOT=explicit"];

        task.InvokeAddAppHostDotnetRootEnvironmentVariable();

        Assert.IsNotNull(task.EnvironmentVariables);
        Assert.HasCount(2, task.EnvironmentVariables);
        Assert.AreEqual($"{GetDotnetRootArchitectureVariableName()}=", task.EnvironmentVariables[0]);
        Assert.AreEqual("DOTNET_ROOT=explicit", task.EnvironmentVariables[1]);
    }

    [TestMethod]
    public void AddAppHostDotnetRootEnvironmentVariable_DoesNotOverrideExplicitArchitectureSpecificDotnetRoot()
    {
        using AppHostTaskFixture fixture = new();
        TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        string explicitVariable = $"{GetDotnetRootArchitectureVariableName()}=explicit";
        task.EnvironmentVariables = [explicitVariable];

        task.InvokeAddAppHostDotnetRootEnvironmentVariable();

        Assert.IsNotNull(task.EnvironmentVariables);
        Assert.HasCount(1, task.EnvironmentVariables);
        Assert.AreEqual(explicitVariable, task.EnvironmentVariables[0]);
    }

    [TestMethod]
    public void AddAppHostDotnetRootEnvironmentVariable_ExplicitDotnetRootInWindowsX86Process_ClearsBothArchitectureSpecificVariables()
    {
        using AppHostTaskFixture fixture = new();
        TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.TestArchitecture = new TaskItem("X86");
        task.EnvironmentVariables = ["DOTNET_ROOT=explicit"];

        task.InvokeAddAppHostDotnetRootEnvironmentVariable(Architecture.X86, isWindows: true, is64BitOperatingSystem: true);

        Assert.IsNotNull(task.EnvironmentVariables);
        Assert.HasCount(3, task.EnvironmentVariables);
        Assert.AreEqual("DOTNET_ROOT_X86=", task.EnvironmentVariables[0]);
        Assert.AreEqual("DOTNET_ROOT(x86)=", task.EnvironmentVariables[1]);
        Assert.AreEqual("DOTNET_ROOT=explicit", task.EnvironmentVariables[2]);
    }

    [TestMethod]
    public void AddAppHostDotnetRootEnvironmentVariable_ExplicitWindowsX86DotnetRoot_ClearsOnlyArchitectureSpecificVariable()
    {
        using AppHostTaskFixture fixture = new();
        TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.TestArchitecture = new TaskItem("X86");
        task.EnvironmentVariables = ["DOTNET_ROOT(x86)=explicit"];

        task.InvokeAddAppHostDotnetRootEnvironmentVariable(Architecture.X86, isWindows: true, is64BitOperatingSystem: true);

        Assert.IsNotNull(task.EnvironmentVariables);
        Assert.HasCount(2, task.EnvironmentVariables);
        Assert.AreEqual("DOTNET_ROOT_X86=", task.EnvironmentVariables[0]);
        Assert.AreEqual("DOTNET_ROOT(x86)=explicit", task.EnvironmentVariables[1]);
    }

    [TestMethod]
    public void AddAppHostDotnetRootEnvironmentVariable_DoesNothingWhenDisabled()
    {
        using AppHostTaskFixture fixture = new();
        TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.TestingPlatformDisableAppHostDotnetRoot = true;

        task.InvokeAddAppHostDotnetRootEnvironmentVariable();

        Assert.IsNull(task.EnvironmentVariables);
    }

    [TestMethod]
    public void AddAppHostDotnetRootEnvironmentVariable_DoesNothingWithoutAppHost()
    {
        using AppHostTaskFixture fixture = new();
        TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.UseAppHost = new TaskItem("false");

        task.InvokeAddAppHostDotnetRootEnvironmentVariable();

        Assert.IsNull(task.EnvironmentVariables);
    }

    [TestMethod]
    public void AddAppHostDotnetRootEnvironmentVariable_DoesNothingForIncompatibleArchitecture()
    {
        using AppHostTaskFixture fixture = new();
        TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        task.TestArchitecture = new TaskItem(RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.X86 ? "arm64" : "x64");

        task.InvokeAddAppHostDotnetRootEnvironmentVariable();

        Assert.IsNull(task.EnvironmentVariables);
    }

    [TestMethod]
    [DataRow("X86", true, true, true)]
    [DataRow("X86", true, false, false)]
    [DataRow("X86", false, true, false)]
    [DataRow("X64", true, true, false)]
    public void IsWindowsX86ProcessOn64BitOperatingSystem_ReturnsExpectedResult(
        string architecture,
        bool isWindows,
        bool is64BitOperatingSystem,
        bool expected)
        => Assert.AreEqual(
            expected,
            InvokeTestingPlatformTask.IsWindowsX86ProcessOn64BitOperatingSystem(
                Enum.Parse<Architecture>(architecture),
                isWindows,
                is64BitOperatingSystem));

    [TestMethod]
    public void Constructor_UsesPlatformSpecificPipeName()
    {
        TestableInvokeTestingPlatformTask task = new();
        string pipeName = task.GetPipeName();
        const string Prefix = "testingplatform.pipe.";

        if (Path.DirectorySeparatorChar == '/')
        {
            Assert.IsTrue(Path.IsPathRooted(pipeName));
            Assert.IsTrue(Guid.TryParseExact(Path.GetFileName(pipeName), "N", out _));
        }
        else
        {
            Assert.StartsWith(Prefix, pipeName);
            Assert.DoesNotContain(Path.DirectorySeparatorChar.ToString(), pipeName);
            Assert.IsTrue(Guid.TryParseExact(pipeName[Prefix.Length..], "N", out _));
        }
    }

    private static string GetDotnetRootArchitectureVariableName()
        => $"DOTNET_ROOT_{RuntimeInformation.ProcessArchitecture.ToString().ToUpperInvariant()}";

    private sealed class TestableInvokeTestingPlatformTask : InvokeTestingPlatformTask
    {
        // MSBuild is the one that normally supplies the [Required] inputs; stub them out here so the test can focus
        // on the output-logging behavior.
        [SetsRequiredMembers]
        public TestableInvokeTestingPlatformTask()
            : this(new StubFileSystem())
        {
        }

        [SetsRequiredMembers]
        public TestableInvokeTestingPlatformTask(IFileSystem fileSystem)
            : base(fileSystem)
        {
            BuildEngine = Mock.Of<IBuildEngine>();
            TargetPath = new TaskItem("MyAssembly.dll");
            TargetFramework = new TaskItem("net9.0");
            TestArchitecture = new TaskItem("x64");
            TargetFrameworkIdentifier = new TaskItem(".NETCoreApp");
            TestingPlatformShowTestsFailure = new TaskItem("false");
            TestingPlatformCaptureOutput = new TaskItem("true");
            ProjectFullPath = new TaskItem("MyProject.csproj");
        }

        public void InvokeLogEventsFromTextOutput(string singleLine)
            => LogEventsFromTextOutput(singleLine, MessageImportance.High);

        public string? SimulatedCurrentProcessFileName { get; set; }

        private protected override Microsoft.Testing.Platform.MSBuild.Tasks.DotnetMuxerLocator CreateDotnetMuxerLocator(Action<string> resolutionLog)
            => SimulatedCurrentProcessFileName is null
                ? base.CreateDotnetMuxerLocator(resolutionLog)
                : new Microsoft.Testing.Platform.MSBuild.Tasks.DotnetMuxerLocator(resolutionLog, "/etc/dotnet/", "/usr/share/dotnet", currentProcessFileName: SimulatedCurrentProcessFileName);

        public string GetToolName() => ToolName;

        public void StartConnectionLoop() => ProcessStarted();

        public Task GetConnectionLoop()
            => (Task)typeof(InvokeTestingPlatformTask).GetField("_connectionLoopTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(this)!;

        public void SetConnectionLoop(Task connectionLoop)
            => typeof(InvokeTestingPlatformTask).GetField("_connectionLoopTask", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(this, connectionLoop);

        public int? SimulatedExitCode { get; set; }

        public bool MirrorLoggedErrorExitCode { get; set; }

        public int SimulatedLaunches { get; private set; }

        public Action<TestableInvokeTestingPlatformTask>? OnSimulatedLaunch { get; set; }

        public string? GetFullToolPath() => GenerateFullPathToTool();

        public string GetGeneratedCommandLine() => GenerateCommandLineCommands();

        public bool InvokeValidateParameters() => ValidateParameters();

        protected override int ExecuteTool(string pathToTool, string responseFileCommands, string commandLineCommands)
        {
            if (SimulatedExitCode is not int exitCode)
            {
                return base.ExecuteTool(pathToTool, responseFileCommands, commandLineCommands);
            }

            SimulatedLaunches++;
            LogToolCommand("simulated command");
            LogEventsFromTextOutput("simulated output", MessageImportance.High);
            OnSimulatedLaunch?.Invoke(this);

            // ToolTask.ExecuteTool reports a clean exit with logged errors as -1.
            return MirrorLoggedErrorExitCode && exitCode == 0 && HasLoggedErrors ? -1 : exitCode;
        }

        public void DeliverRequest(object request)
            => ((System.Threading.Tasks.Task)typeof(InvokeTestingPlatformTask)
                .GetMethod("HandleRequestAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(this, [request])!).GetAwaiter().GetResult();

        // Adds a connection that Dispose() must release, as the connection loop does for each connected client.
        public List<IDisposable> GetConnections()
            => (List<IDisposable>)typeof(InvokeTestingPlatformTask)
                .GetField("_connections", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(this)!;

        public void AddConnection(IDisposable connection) => GetConnections().Add(connection);

        public void InvokeAddAppHostDotnetRootEnvironmentVariable()
            => AddAppHostDotnetRootEnvironmentVariable();

        public void InvokeAddAppHostDotnetRootEnvironmentVariable(
            Architecture currentProcessArchitecture,
            bool isWindows,
            bool is64BitOperatingSystem)
            => AddAppHostDotnetRootEnvironmentVariable(currentProcessArchitecture, isWindows, is64BitOperatingSystem);

        public string GetCapturedOutput()
            => ((StringBuilder)typeof(InvokeTestingPlatformTask)
                .GetField("_output", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(this)!).ToString();

        public string GetPipeName()
        {
            object description = typeof(InvokeTestingPlatformTask)
                .GetField("_pipeNameDescription", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(this)!;
            return (string)description.GetType().GetProperty("Name")!.GetValue(description)!;
        }
    }

    private sealed class AppHostTaskFixture : IDisposable
    {
        private readonly string _appHostExtension = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ".exe" : string.Empty;

        public AppHostTaskFixture()
        {
            Directory.CreateDirectory(DotnetRoot);
            File.WriteAllText(Path.Combine(DotnetRoot, $"apphost{_appHostExtension}"), string.Empty);
            File.WriteAllText(Path.Combine(DotnetRoot, RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "dotnet.exe" : "dotnet"), string.Empty);
        }

        public string DotnetRoot { get; } = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        public TestableInvokeTestingPlatformTask CreateTask(IFileSystem? fileSystem = null)
            => new(fileSystem ?? new StubFileSystem())
            {
                TargetPath = new TaskItem(Path.Combine(DotnetRoot, $"apphost{_appHostExtension}")),
                TargetDir = new TaskItem($"{DotnetRoot}{Path.DirectorySeparatorChar}"),
                AssemblyName = new TaskItem("apphost"),
                NativeExecutableExtension = new TaskItem(_appHostExtension),
                UseAppHost = new TaskItem("true"),
                IsExecutable = new TaskItem("true"),
                TestArchitecture = new TaskItem(RuntimeInformation.ProcessArchitecture.ToString()),
                DotnetHostPath = new TaskItem(Path.Combine(DotnetRoot, RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "dotnet.exe" : "dotnet")),
            };

        public void Dispose() => Directory.Delete(DotnetRoot, recursive: true);
    }

    private sealed class RecordingDisposable(Exception? failure) : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
            if (failure is not null)
            {
                throw failure;
            }
        }
    }

    private sealed class FinalizableInvokeTestingPlatformTask(TaskCompletionSource finalized) : InvokeTestingPlatformTask
    {
        ~FinalizableInvokeTestingPlatformTask() => finalized.TrySetResult();
    }

    private sealed class StubFileSystem : IFileSystem
    {
        public HashSet<string> ExistingPaths { get; } = [];

        public Dictionary<string, MemoryStream> CreatedFiles { get; } = [];

        public List<string> CreatedDirectories { get; } = [];

        public Exception? CreateFailure { get; set; }

        public Func<string, Exception?>? CreateFailureForPath { get; set; }

        public MemoryStream? OutputStream { get; set; }

        public Action<string>? OnCreateNew { get; set; }

        public bool Exist(string path) => ExistingPaths.Contains(path) || CreatedFiles.ContainsKey(path);

        public void CreateDirectory(string directory) => CreatedDirectories.Add(directory);

        public Stream CreateNew(string path)
        {
            OnCreateNew?.Invoke(path);

            if (CreateFailure is not null)
            {
                throw CreateFailure;
            }

            if (CreateFailureForPath?.Invoke(path) is Exception pathFailure)
            {
                throw pathFailure;
            }

            if (Exist(path))
            {
                throw new IOException($"The file '{path}' already exists.");
            }

            MemoryStream stream = OutputStream ?? new();
            CreatedFiles.Add(path, stream);
            return stream;
        }

        public void CopyFile(string source, string destination) => throw new NotSupportedException();

        public string ReadAllText(string path) => throw new NotSupportedException();

        public void WriteAllText(string path, string? contents) => throw new NotSupportedException();
    }

    [TestMethod]
    public void ToolResolution_MissingExplicitHostReportsTheCurrentDotnetMuxer()
    {
        string muxerName = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        using AppHostTaskFixture fixture = new();
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        string processPath = Path.Combine(fixture.DotnetRoot, "host", muxerName);
        task.SimulatedCurrentProcessFileName = processPath;
        task.UseAppHost = new TaskItem("false");
        task.TargetPath = new TaskItem(Path.Combine(fixture.DotnetRoot, "assembly.dll"));
        task.DotnetHostPath = new TaskItem(Path.Combine(fixture.DotnetRoot, "missing-host"));
        List<string> events = [];
        task.BuildEngine = CreateToolResolutionEngine(events);

        Assert.AreEqual(processPath, task.GetFullToolPath());
        Assert.AreSequenceEqual(
            [
                $"message:Low:Target path is a dll '{task.TargetPath.ItemSpec}'",
                $"message:Low:Tool name: '{muxerName}'",
                $"message:Low:Current process architecture '{RuntimeInformation.ProcessArchitecture}'. Requested test architecture '{task.TestArchitecture.ItemSpec}'",
                $"message:Low:DotnetHostHelper.TryGetDotnetPathByArchitecture: Target architecture is the same as the current process architecture '{task.TestArchitecture.ItemSpec.ToUpperInvariant()}', and the current process is a muxer, using that: '{processPath}'{Environment.NewLine}",
                $"message:Low:dotnet muxer tool path found using architecture: '{task.TestArchitecture.ItemSpec}' '{processPath}'",
            ],
            events);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    [DataRow(false)]
    [DataRow(true)]
    public void ToolResolution_UnusableExplicitHost_UsesConfiguredArchitectureMuxer(bool existingIncompatibleHost)
    {
        using AppHostTaskFixture fixture = new();
        using ToolResolutionEnvironment environment = new(fixture.DotnetRoot);
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        string requestedArchitecture = RuntimeInformation.ProcessArchitecture == Architecture.X86 ? "x64" : "x86";
        string architecture = requestedArchitecture.ToUpperInvariant();
        string variable = $"DOTNET_ROOT_{architecture}";
        string muxer = CreateResolutionMuxer(fixture.DotnetRoot, "configured", requestedArchitecture == "x86" ? (ushort)0x014c : (ushort)0x8664);
        Environment.SetEnvironmentVariable(variable, Path.GetDirectoryName(muxer));
        task.UseAppHost = new TaskItem("false");
        task.TargetPath = new TaskItem(Path.Combine(fixture.DotnetRoot, "assembly.DLL"));
        task.TestArchitecture = new TaskItem(requestedArchitecture);
        if (!existingIncompatibleHost)
        {
            task.DotnetHostPath = new TaskItem(Path.Combine(fixture.DotnetRoot, "missing-dotnet.exe"));
        }

        List<string> events = [];
        task.BuildEngine = CreateToolResolutionEngine(events);

        string? actual = task.GetFullToolPath();

        Assert.AreEqual(muxer, actual);
        string resolutionLog = string.Join(
            Environment.NewLine,
            [
                "DotnetHostHelper.TryGetDotnetPathByArchitecture: Searching for muxer named 'dotnet.exe'",
                $"DotnetHostHelper.IsValidArchitectureMuxer: Compatible architecture muxer, target architecture '{architecture}', actual '{architecture}'",
                $"DotnetHostHelper.TryGetDotnetPathByArchitecture: Muxer compatible with '{architecture}' resolved from env variable '{variable}' in '{muxer}'",
            ]) + Environment.NewLine;
        Assert.AreSequenceEqual(
            [
                $"message:Low:Target path is a dll '{task.TargetPath.ItemSpec}'",
                "message:Low:Tool name: 'dotnet.exe'",
                $"message:Low:Current process architecture '{RuntimeInformation.ProcessArchitecture}'. Requested test architecture '{requestedArchitecture}'",
                $"message:Low:{resolutionLog}",
                $"message:Low:dotnet muxer tool path found using architecture: '{requestedArchitecture}' '{muxer}'",
            ],
            events);
    }

    [TestMethod]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void ToolResolution_InvalidConfiguredRoot_LogsResolutionBeforeArchitectureError(bool containsIncompatibleMuxer, bool hasIncompatibleExplicitHost)
    {
        using AppHostTaskFixture fixture = new();
        using ToolResolutionEnvironment environment = new(fixture.DotnetRoot);
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        string requestedArchitecture = RuntimeInformation.ProcessArchitecture == Architecture.X86 ? "x64" : "x86";
        string architecture = requestedArchitecture.ToUpperInvariant();
        string actualArchitecture = OperatingSystem.IsWindows() ? requestedArchitecture == "x86" ? "X64" : "X86" : string.Empty;
        string muxerName = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        string variable = $"DOTNET_ROOT_{architecture}";
        string configuredRoot = Path.Combine(fixture.DotnetRoot, "configured");
        Directory.CreateDirectory(configuredRoot);
        if (containsIncompatibleMuxer)
        {
            if (OperatingSystem.IsWindows())
            {
                CreateResolutionMuxer(fixture.DotnetRoot, "configured", requestedArchitecture == "x86" ? (ushort)0x8664 : (ushort)0x014c);
            }
            else
            {
                File.WriteAllText(Path.Combine(configuredRoot, muxerName), string.Empty);
            }
        }

        string fallback = CreateResolutionMuxer(fixture.DotnetRoot, "fallback", requestedArchitecture == "x86" ? (ushort)0x014c : (ushort)0x8664);
        Environment.SetEnvironmentVariable(variable, configuredRoot);
        Environment.SetEnvironmentVariable("PATH", Path.GetDirectoryName(fallback));
        task.UseAppHost = new TaskItem("false");
        task.TargetPath = new TaskItem(Path.Combine(fixture.DotnetRoot, "assembly.dll"));
        task.TestArchitecture = new TaskItem(requestedArchitecture);
        if (!hasIncompatibleExplicitHost)
        {
            task.DotnetHostPath = null;
        }

        List<string> events = [];
        task.BuildEngine = CreateToolResolutionEngine(events);

        string? actual = task.GetFullToolPath();

        Assert.IsNull(actual);
        List<string> resolutionMessages = [$"DotnetHostHelper.TryGetDotnetPathByArchitecture: Searching for muxer named '{muxerName}'"];
        if (containsIncompatibleMuxer)
        {
            if (OperatingSystem.IsMacOS())
            {
                resolutionMessages.Add("DotnetHostHelper.GetMuxerArchitectureByMachoOnMac: Invalid Mach-O magic bytes: 0x00000000");
            }

            resolutionMessages.Add($"DotnetHostHelper.IsValidArchitectureMuxer: Incompatible architecture muxer, target architecture '{architecture}', actual '{actualArchitecture}'");
            resolutionMessages.Add($"DotnetHostHelper: Invalid muxer resolved using env var key '{variable}' in '{configuredRoot}'");
        }
        else
        {
            resolutionMessages.Add($"DotnetHostHelper.TryGetDotnetPathByArchitecture: Folder specified by env variable does not contain any muxer: '{configuredRoot}={variable}'");
        }

        string resolutionLog = string.Join(Environment.NewLine, resolutionMessages) + Environment.NewLine;
        string expectedError = string.Format(
            CultureInfo.InvariantCulture,
            Microsoft.Testing.Platform.MSBuild.Resources.MSBuildResources.IncompatibleArchitecture,
            muxerName,
            requestedArchitecture);
        Assert.AreSequenceEqual(
            [
                $"message:Low:Target path is a dll '{task.TargetPath.ItemSpec}'",
                $"message:Low:Tool name: '{muxerName}'",
                $"message:Low:Current process architecture '{RuntimeInformation.ProcessArchitecture}'. Requested test architecture '{requestedArchitecture}'",
                $"message:Low:{resolutionLog}",
                $"error:{expectedError}",
            ],
            events);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    public void ToolResolution_FrameworkExecutableOnUnix_UsesFirstMonoRunnerFromPath()
    {
        using AppHostTaskFixture fixture = new();
        using ToolResolutionEnvironment environment = new(fixture.DotnetRoot);
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        string wrongNameRoot = Path.Combine(fixture.DotnetRoot, "wrong-name");
        string firstRoot = Path.Combine(fixture.DotnetRoot, "first runner");
        string secondRoot = Path.Combine(fixture.DotnetRoot, "second runner");
        Directory.CreateDirectory(wrongNameRoot);
        Directory.CreateDirectory(firstRoot);
        Directory.CreateDirectory(secondRoot);
        File.WriteAllText(Path.Combine(wrongNameRoot, "mono.exe"), string.Empty);
        string first = Path.Combine(firstRoot, "mono");
        File.WriteAllText(first, string.Empty);
        File.WriteAllText(Path.Combine(secondRoot, "mono"), string.Empty);
        Environment.SetEnvironmentVariable(
            "PATH",
            string.Join(Path.PathSeparator.ToString(), Path.Combine(fixture.DotnetRoot, "missing"), wrongNameRoot, firstRoot, secondRoot));
        task.TargetFrameworkIdentifier = new TaskItem(".NETFramework");
        task.TargetPath = new TaskItem(Path.Combine(fixture.DotnetRoot, "framework tests.EXE"));
        List<string> events = [];
        task.BuildEngine = CreateToolResolutionEngine(events);
        string selectingMono = $"message:Low:Target is an '.exe' on '{RuntimeInformation.OSDescription}' trying with the mono runner.";

        Assert.AreEqual("mono", task.GetToolName());
        Assert.AreSequenceEqual([selectingMono], events);
        events.Clear();

        Assert.AreEqual(first, task.GetFullToolPath());
        Assert.AreSequenceEqual(
            [
                selectingMono,
                "message:Low:Tool name: 'mono'",
                $"message:Low:Runner tool path found using PATH environment variable: '{first}'",
            ],
            events);
        events.Clear();

        Assert.AreEqual($"\"{task.TargetPath.ItemSpec}\" --internal-msbuild-node {task.GetPipeName()}", task.GetGeneratedCommandLine());
        Assert.AreSequenceEqual([selectingMono, selectingMono], events);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    [DataRow(false)]
    [DataRow(true)]
    public void ToolResolution_FrameworkExecutableOnUnix_ReportsMissingMonoRunner(bool hasPath)
    {
        using AppHostTaskFixture fixture = new();
        using ToolResolutionEnvironment environment = new(fixture.DotnetRoot);
        using TestableInvokeTestingPlatformTask task = fixture.CreateTask();
        Environment.SetEnvironmentVariable(
            "PATH",
            hasPath ? string.Join(Path.PathSeparator.ToString(), fixture.DotnetRoot, Path.Combine(fixture.DotnetRoot, "missing")) : null);
        task.TargetFrameworkIdentifier = new TaskItem(".NETFramework");
        task.TargetPath = new TaskItem(Path.Combine(fixture.DotnetRoot, "framework.exe"));
        List<string> events = [];
        task.BuildEngine = CreateToolResolutionEngine(events);

        Assert.IsNull(task.GetFullToolPath());

        string expectedError = string.Format(
            CultureInfo.InvariantCulture,
            Microsoft.Testing.Platform.MSBuild.Resources.MSBuildResources.FullPathToolCalculationFailed,
            "mono");
        Assert.AreSequenceEqual(
            [
                $"message:Low:Target is an '.exe' on '{RuntimeInformation.OSDescription}' trying with the mono runner.",
                "message:Low:Tool name: 'mono'",
                $"error:{expectedError}",
            ],
            events);
    }

    private static IBuildEngine CreateToolResolutionEngine(List<string> events)
    {
        Mock<IBuildEngine> engine = new();
        engine.Setup(value => value.LogMessageEvent(It.IsAny<BuildMessageEventArgs>()))
            .Callback<BuildMessageEventArgs>(message => events.Add($"message:{message.Importance}:{message.Message}"));
        engine.Setup(value => value.LogErrorEvent(It.IsAny<BuildErrorEventArgs>()))
            .Callback<BuildErrorEventArgs>(error => events.Add($"error:{error.Message}"));
        engine.Setup(value => value.LogWarningEvent(It.IsAny<BuildWarningEventArgs>()))
            .Callback<BuildWarningEventArgs>(warning => events.Add($"warning:{warning.Message}"));
        return engine.Object;
    }

    private static string CreateResolutionMuxer(string root, string directory, ushort machine)
    {
        string muxerRoot = Path.Combine(root, directory);
        Directory.CreateDirectory(muxerRoot);
        string path = Path.Combine(muxerRoot, "dotnet.exe");
        byte[] header = new byte[90];
        BitConverter.GetBytes(0x40u).CopyTo(header, 0x3C);
        BitConverter.GetBytes(0x00004550u).CopyTo(header, 0x40);
        BitConverter.GetBytes(machine).CopyTo(header, 0x44);
        BitConverter.GetBytes((ushort)0x020B).CopyTo(header, 0x58);
        File.WriteAllBytes(path, header);
        return path;
    }

    private sealed class ToolResolutionEnvironment : IDisposable
    {
        private readonly Dictionary<string, string?> _originalValues = [];

        public ToolResolutionEnvironment(string path)
        {
            string[] keys =
            [
                "DOTNET_ROOT_X86", "DOTNET_ROOT_X64", "DOTNET_ROOT_ARM", "DOTNET_ROOT_ARM64",
                "DOTNET_ROOT(x86)", "DOTNET_ROOT", "PATH",
            ];
            foreach (string key in keys)
            {
                _originalValues[key] = Environment.GetEnvironmentVariable(key);
                Environment.SetEnvironmentVariable(key, null);
            }

            Environment.SetEnvironmentVariable("PATH", path);
        }

        public void Dispose()
        {
            foreach (KeyValuePair<string, string?> entry in _originalValues)
            {
                Environment.SetEnvironmentVariable(entry.Key, entry.Value);
            }
        }
    }

    [TestMethod]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    public void ToolResolution_OverriddenMonoRunner_UsesFirstExistingPathEntry()
    {
        using AppHostTaskFixture fixture = new();
        using ToolResolutionEnvironment environment = new(fixture.DotnetRoot);
        string wrongNameRoot = Path.Combine(fixture.DotnetRoot, "wrong-name");
        string firstRoot = Path.Combine(fixture.DotnetRoot, "first runner");
        string secondRoot = Path.Combine(fixture.DotnetRoot, "second runner");
        Directory.CreateDirectory(wrongNameRoot);
        Directory.CreateDirectory(firstRoot);
        Directory.CreateDirectory(secondRoot);
        File.WriteAllText(Path.Combine(wrongNameRoot, "mono.exe"), string.Empty);
        string first = Path.Combine(firstRoot, "mono");
        File.WriteAllText(first, string.Empty);
        File.WriteAllText(Path.Combine(secondRoot, "mono"), string.Empty);
        Environment.SetEnvironmentVariable(
            "PATH",
            string.Join(Path.PathSeparator.ToString(), Path.Combine(fixture.DotnetRoot, "missing"), wrongNameRoot, firstRoot, secondRoot));
        using MonoRunnerInvokeTestingPlatformTask task = new(new TaskItem(Path.Combine(fixture.DotnetRoot, "custom.dll")));
        List<string> events = [];
        task.BuildEngine = CreateToolResolutionEngine(events);

        string? actual = task.GetFullToolPath();

        Assert.AreEqual(first, actual);
        Assert.AreSequenceEqual(
            [
                "message:Low:Tool name: 'mono'",
                $"message:Low:Runner tool path found using PATH environment variable: '{first}'",
            ],
            events);
    }

    [TestMethod]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    [DataRow(false)]
    [DataRow(true)]
    public void ToolResolution_OverriddenMonoRunner_ReportsMissingPathCandidate(bool hasPath)
    {
        using AppHostTaskFixture fixture = new();
        using ToolResolutionEnvironment environment = new(fixture.DotnetRoot);
        Environment.SetEnvironmentVariable(
            "PATH",
            hasPath ? string.Join(Path.PathSeparator.ToString(), fixture.DotnetRoot, Path.Combine(fixture.DotnetRoot, "missing")) : null);
        using MonoRunnerInvokeTestingPlatformTask task = new(new TaskItem(Path.Combine(fixture.DotnetRoot, "custom.dll")));
        List<string> events = [];
        task.BuildEngine = CreateToolResolutionEngine(events);

        string? actual = task.GetFullToolPath();

        Assert.IsNull(actual);
        string expectedError = string.Format(
            CultureInfo.InvariantCulture,
            Microsoft.Testing.Platform.MSBuild.Resources.MSBuildResources.FullPathToolCalculationFailed,
            "mono");
        Assert.AreSequenceEqual(
            [
                "message:Low:Tool name: 'mono'",
                $"error:{expectedError}",
            ],
            events);
    }

    private sealed class MonoRunnerInvokeTestingPlatformTask : InvokeTestingPlatformTask
    {
        [SetsRequiredMembers]
        public MonoRunnerInvokeTestingPlatformTask(ITaskItem targetPath)
            : base(new StubFileSystem())
        {
            BuildEngine = Mock.Of<IBuildEngine>();
            TargetPath = targetPath;
            TargetFramework = new TaskItem("net9.0");
            TestArchitecture = new TaskItem("x64");
            TargetFrameworkIdentifier = new TaskItem(".NETCoreApp");
            TestingPlatformShowTestsFailure = new TaskItem("false");
            TestingPlatformCaptureOutput = new TaskItem("true");
            ProjectFullPath = new TaskItem("MyProject.csproj");
        }

        protected override string ToolName => "mono";

        public string? GetFullToolPath() => GenerateFullPathToTool();
    }

    private sealed class FailingFlushStream : MemoryStream
    {
        public override void Flush() => throw new IOException("Cannot flush the output log.");
    }
}
