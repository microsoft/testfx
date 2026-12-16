// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestTools.UnitTesting.Windows.UIAutomation;

using TestFramework.ForTestingMSTest;

namespace MSTest.Windows.UIAutomation.UnitTests;

public sealed class ApplicationTestTests : TestContainer
{
    // Generous bound for helper process startup and teardown on loaded CI agents.
    private static readonly TimeSpan RendezvousLimit = TimeSpan.FromSeconds(30);

    public void ApplicationSetup_WhenAlreadyCanceled_ThrowsBeforeCreatingTheProcess()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var application = new TestApplication(HelperApplication.CreateStartInfo("sleep"), TimeSpan.FromSeconds(5), cancellation);

        Action setup = application.ApplicationSetup;

        setup.Should().Throw<OperationCanceledException>();
        application.StartInfoRequests.Should().Be(0);
    }

    public void ApplicationSetup_WithInvalidShutdownTimeout_ThrowsBeforeCreatingTheProcess()
    {
        foreach (TimeSpan timeout in new[] { TimeSpan.FromMilliseconds(-2), TimeSpan.FromTicks((int.MaxValue + 1L) * TimeSpan.TicksPerMillisecond) })
        {
            using var application = new TestApplication(HelperApplication.CreateStartInfo("sleep"), timeout);

            Action setup = application.ApplicationSetup;

            ArgumentOutOfRangeException exception = setup.Should().ThrowExactly<ArgumentOutOfRangeException>().Which;
            exception.ParamName.Should().Be("ApplicationShutdownTimeout");
            exception.ActualValue.Should().Be(timeout);
            application.StartInfoRequests.Should().Be(0);
        }
    }

    public void ApplicationSetup_WithBoundaryShutdownTimeouts_StartsTheProcess()
    {
        foreach (TimeSpan timeout in new[] { TimeSpan.Zero, TimeSpan.FromTicks(1), TimeSpan.FromTicks(int.MaxValue * TimeSpan.TicksPerMillisecond), Timeout.InfiniteTimeSpan })
        {
            using var application = new TestApplication(HelperApplication.CreateStartInfo("sleep"), timeout);
            application.ApplicationSetup();
            Process process = application.Application;
            try
            {
                application.StartInfoRequests.Should().Be(1);
                process.HasExited.Should().BeFalse();
            }
            finally
            {
                // Stop it here: with a zero timeout, the base class would not wait for the termination.
                process.Kill();
                process.WaitForExit(RendezvousLimit).Should().BeTrue();
            }
        }
    }

    public void AppProcess_OutsideTheApplicationLifetime_Throws()
    {
        using var application = new TestApplication(HelperApplication.CreateStartInfo("sleep"), TimeSpan.FromSeconds(5));
        Action beforeSetup = () => _ = application.Application;
        beforeSetup.Should().ThrowExactly<InvalidOperationException>()
            .WithMessage("The application process is available only after application setup and before disposal.");

        // Disposing before setup has nothing to stop.
        application.Dispose();
        beforeSetup.Should().ThrowExactly<InvalidOperationException>();
    }

    public void Dispose_WindowlessApplication_KillsTheProcessTreeWithoutWaitingForTheShutdownTimeout()
    {
        string pidFile = Path.Combine(Path.GetTempPath(), $"mstest-uia-{Guid.NewGuid():N}.pid");
        try
        {
            // The shutdown timeout is far above the bound below: a windowless application cannot be asked to
            // close, so it must be terminated right away rather than after waiting for it to exit by itself.
            using var application = new TestApplication(HelperApplication.CreateStartInfo("tree", pidFile), TimeSpan.FromSeconds(60));
            application.ApplicationSetup();
            Process process = application.Application;
            using var child = Process.GetProcessById(WaitForPid(pidFile));
            try
            {
                var stopwatch = Stopwatch.StartNew();
                application.Dispose();
                stopwatch.Elapsed.Should().BeLessThan(RendezvousLimit);

                child.WaitForExit(RendezvousLimit).Should().BeTrue("the entire process tree is terminated");
                Action disposedProcess = () => _ = process.HasExited;
                disposedProcess.Should().ThrowExactly<InvalidOperationException>("the process is disposed");
                Action disposedApplication = () => _ = application.Application;
                disposedApplication.Should().ThrowExactly<InvalidOperationException>();
            }
            finally
            {
                if (!child.HasExited)
                {
                    child.Kill();
                }
            }
        }
        finally
        {
            File.Delete(pidFile);
        }
    }

    public void Dispose_WindowedApplication_ClosesTheMainWindowGracefully()
    {
        using var application = new TestApplication(HelperApplication.CreateStartInfo("window", "0"), TimeSpan.FromSeconds(10));
        application.ApplicationSetup();
        WaitForMainWindow(application.Application);

        application.Dispose();

        application.ExitCodeAfterStop.Should().Be(0, "a closed window ends the application normally rather than being killed");
    }

    public async Task Dispose_WindowedApplicationIgnoringClose_KillsItAfterTheShutdownTimeout()
    {
        var application = new TestApplication(HelperApplication.CreateStartInfo("stubborn"), TimeSpan.FromMilliseconds(500));
        application.ApplicationSetup();
        using var process = Process.GetProcessById(application.Application.Id);
        Task? disposeTask = null;
        try
        {
            WaitForMainWindow(application.Application);

            disposeTask = Task.Run(application.Dispose);
            await disposeTask.WaitAsync(RendezvousLimit);

            application.ExitCodeAfterStop.Should().Be(-1, "the application is terminated");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }

            if (disposeTask is null)
            {
                application.Dispose();
            }
            else
            {
                await disposeTask.WaitAsync(RendezvousLimit);
            }
        }
    }

    public void Dispose_ExitedApplication_OnlyReleasesTheProcess()
    {
        var application = new TestApplication(HelperApplication.CreateStartInfo("exit", "3"), TimeSpan.FromSeconds(5));
        application.ApplicationSetup();
        Process process = application.Application;
        process.WaitForExit(RendezvousLimit).Should().BeTrue();

        application.Dispose();

        Action disposedApplication = () => _ = application.Application;
        disposedApplication.Should().ThrowExactly<InvalidOperationException>();
    }

    public void Dispose_SuppressesFinalizationOfDerivedClasses()
    {
        FinalizableApplication.Finalized.Clear();
        CreateApplications();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        FinalizableApplication.Finalized.Should().Equal("undisposed");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CreateApplications()
    {
        _ = new FinalizableApplication("undisposed");
        new FinalizableApplication("disposed").Dispose();
    }

    private static int WaitForPid(string pidFile)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < RendezvousLimit)
        {
            try
            {
                if (File.Exists(pidFile) && int.TryParse(File.ReadAllText(pidFile), NumberStyles.None, CultureInfo.InvariantCulture, out int pid))
                {
                    return pid;
                }
            }
            catch (IOException)
            {
                // The helper is still writing the file.
            }

            Thread.Sleep(50);
        }

        throw new TimeoutException($"The helper did not write its child process id to '{pidFile}'.");
    }

    internal static void WaitForMainWindow(Process process)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < RendezvousLimit)
        {
            process.Refresh();
            if (process.MainWindowHandle != nint.Zero)
            {
                return;
            }

            Thread.Sleep(50);
        }

        throw new TimeoutException("The helper did not show its window.");
    }

    private sealed class TestApplication : ApplicationTest
    {
        private readonly ProcessStartInfo _startInfo;
        private readonly TimeSpan _shutdownTimeout;

        public TestApplication(ProcessStartInfo startInfo, TimeSpan shutdownTimeout, CancellationTokenSource? cancellation = null)
        {
            _startInfo = startInfo;
            _shutdownTimeout = shutdownTimeout;
            TestContext = new StubTestContext(cancellation ?? new CancellationTokenSource());
        }

        public int StartInfoRequests { get; private set; }

        public Process Application => AppProcess;

        public int? ExitCodeAfterStop { get; private set; }

        protected override TimeSpan ApplicationShutdownTimeout => _shutdownTimeout;

        protected override void StopApplication(Process applicationProcess)
        {
            base.StopApplication(applicationProcess);
            ExitCodeAfterStop = applicationProcess.HasExited ? applicationProcess.ExitCode : null;
        }

        protected override ProcessStartInfo CreateProcessStartInfo()
        {
            StartInfoRequests++;
            return _startInfo;
        }
    }

    private sealed class FinalizableApplication : ApplicationTest
    {
        private readonly string _name;

        public FinalizableApplication(string name) => _name = name;

        ~FinalizableApplication() => Finalized.Add(_name);

        public static List<string> Finalized { get; } = [];

        protected override ProcessStartInfo CreateProcessStartInfo() => throw new NotSupportedException();
    }
}
