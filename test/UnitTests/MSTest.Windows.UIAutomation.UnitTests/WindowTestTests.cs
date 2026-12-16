// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Reflection;
using System.Windows.Automation;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestTools.UnitTesting.Windows.UIAutomation;

using TestFramework.ForTestingMSTest;

namespace MSTest.Windows.UIAutomation.UnitTests;

public sealed class WindowTestTests : TestContainer
{
    // Generous bound for helper process startup, window creation and teardown on loaded CI agents.
    private static readonly TimeSpan RendezvousLimit = TimeSpan.FromSeconds(60);

    public void FindWindow_ExitedApplication_ReportsItsExitCode()
    {
        using var application = new TestWindowApplication(HelperApplication.CreateStartInfo("exit", "3"), RendezvousLimit);
        application.ApplicationSetup();
        application.Application.WaitForExit(RendezvousLimit).Should().BeTrue();

        Action findWindow = () => application.FindCurrentWindow();

        findWindow.Should().ThrowExactly<InvalidOperationException>()
            .WithMessage($"Application '{Environment.ProcessPath}' exited with code 3 before a window was discovered.");
    }

    public void FindWindow_WindowlessApplication_ReturnsNull()
    {
        using var application = new TestWindowApplication(HelperApplication.CreateStartInfo("sleep"), RendezvousLimit);
        application.ApplicationSetup();

        application.FindCurrentWindow().Should().BeNull();
    }

    public async Task WindowSetup_WindowShownLater_ExposesItAsTheMainWindow()
    {
        foreach (TimeSpan discoveryTimeout in new[] { RendezvousLimit, Timeout.InfiniteTimeSpan })
        {
            string signalFile = Path.Combine(Path.GetTempPath(), $"mstest-uia-{Guid.NewGuid():N}.signal");
            try
            {
                using var cancellation = new CancellationTokenSource();
                using var application = new TestWindowApplication(
                    HelperApplication.CreateStartInfo("window-on-signal", signalFile), discoveryTimeout, cancellation)
                {
                    OnFirstMiss = () => File.WriteAllText(signalFile, string.Empty),
                };
                application.ApplicationSetup();

                var setup = Task.Run(application.WindowSetup);
                try
                {
                    await setup.WaitAsync(RendezvousLimit);
                }
                catch (TimeoutException) when (!setup.IsCompleted)
                {
                    cancellation.Cancel();
                    Func<Task> join = () => setup.WaitAsync(RendezvousLimit);
                    await join.Should().ThrowAsync<OperationCanceledException>();
                    throw;
                }

                application.MainWindow.Current.Name.Should().Be(HelperApplication.FirstWindowTitle);
                application.Application.Refresh();
                application.MainWindow.Current.NativeWindowHandle.Should().Be((int)application.Application.MainWindowHandle);
                application.FindWindowCalls.Should().BeGreaterThan(1, "the helper cannot show its window before the first miss");
            }
            finally
            {
                File.Delete(signalFile);
            }
        }
    }

    public async Task WindowSetup_WindowlessApplication_TimesOutAfterPolling()
    {
        using var application = new TestWindowApplication(HelperApplication.CreateStartInfo("sleep"), TimeSpan.FromMilliseconds(300));
        application.ApplicationSetup();

        Func<Task> setup = () => Task.Run(application.WindowSetup).WaitAsync(RendezvousLimit);

        await setup.Should().ThrowExactlyAsync<TimeoutException>()
            .WithMessage($"Application '{Environment.ProcessPath}' did not expose a window within 00:00:00.3000000.");
        application.FindWindowCalls.Should().BeGreaterThanOrEqualTo(1);
    }

    public async Task WindowSetup_ZeroTimeout_ChecksOnceThenTimesOut()
    {
        using var application = new TestWindowApplication(HelperApplication.CreateStartInfo("sleep"), TimeSpan.Zero);
        application.ApplicationSetup();

        Func<Task> setup = () => Task.Run(application.WindowSetup).WaitAsync(RendezvousLimit);

        await setup.Should().ThrowExactlyAsync<TimeoutException>();
        application.FindWindowCalls.Should().Be(1);
    }

    public void WindowPollDelay_UsesRemainingBudgetUpToThePollingInterval()
    {
        Func<TimeSpan, TimeSpan> getDelay = typeof(WindowTest)
            .GetMethod("GetWindowPollDelay", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Func<TimeSpan, TimeSpan>>();

        getDelay(TimeSpan.FromSeconds(30)).Should().Be(TimeSpan.FromMilliseconds(50));
        getDelay(TimeSpan.FromMilliseconds(20)).Should().Be(TimeSpan.FromMilliseconds(20));
    }

    public void WindowSetup_NegativeTimeout_ThrowsBeforeLookingForTheWindow()
    {
        var timeout = TimeSpan.FromMilliseconds(-2);
        using var application = new TestWindowApplication(HelperApplication.CreateStartInfo("sleep"), timeout);

        Action setup = application.WindowSetup;

        ArgumentOutOfRangeException exception = setup.Should().ThrowExactly<ArgumentOutOfRangeException>().Which;
        exception.ParamName.Should().Be("WindowDiscoveryTimeout");
        exception.ActualValue.Should().Be(timeout);
        application.FindWindowCalls.Should().Be(0);
    }

    public async Task WindowSetup_WhenCanceled_ThrowsBeforeLookingForTheWindow()
    {
        using var cancellation = new CancellationTokenSource();
        using var application = new TestWindowApplication(HelperApplication.CreateStartInfo("sleep"), TimeSpan.FromMilliseconds(300), cancellation);
        application.ApplicationSetup();
        cancellation.Cancel();

        Func<Task> setup = () => Task.Run(application.WindowSetup).WaitAsync(RendezvousLimit);

        await setup.Should().ThrowAsync<OperationCanceledException>();
        application.FindWindowCalls.Should().Be(0);
    }

    public async Task FindWindow_AfterTheMainWindowIsReplaced_ReturnsTheCurrentWindow()
    {
        string signalFile = Path.Combine(Path.GetTempPath(), $"mstest-uia-{Guid.NewGuid():N}.signal");
        try
        {
            using var application = new TestWindowApplication(HelperApplication.CreateStartInfo("replace", signalFile), RendezvousLimit);
            application.ApplicationSetup();
            await Task.Run(application.WindowSetup).WaitAsync(RendezvousLimit);
            application.MainWindow.Current.Name.Should().Be(HelperApplication.FirstWindowTitle);

            File.WriteAllText(signalFile, string.Empty);

            var stopwatch = Stopwatch.StartNew();
            string? currentName = null;
            while (currentName != HelperApplication.SecondWindowTitle && stopwatch.Elapsed < RendezvousLimit)
            {
                Thread.Sleep(50);
                try
                {
                    currentName = application.FindCurrentWindow()?.Current.Name;
                }
                catch (ElementNotAvailableException)
                {
                    // The window closed between being found and being read.
                }
            }

            currentName.Should().Be(HelperApplication.SecondWindowTitle);
        }
        finally
        {
            File.Delete(signalFile);
        }
    }

    private sealed class TestWindowApplication : WindowTest
    {
        private readonly ProcessStartInfo _startInfo;
        private readonly TimeSpan _discoveryTimeout;

        public TestWindowApplication(ProcessStartInfo startInfo, TimeSpan discoveryTimeout, CancellationTokenSource? cancellation = null)
        {
            _startInfo = startInfo;
            _discoveryTimeout = discoveryTimeout;
            TestContext = new StubTestContext(cancellation ?? new CancellationTokenSource());
        }

        public int FindWindowCalls { get; private set; }

        public Action? OnFirstMiss { get; init; }

        public Process Application => AppProcess;

        protected override TimeSpan WindowDiscoveryTimeout => _discoveryTimeout;

        protected override TimeSpan ApplicationShutdownTimeout => TimeSpan.FromSeconds(10);

        public AutomationElement? FindCurrentWindow() => base.FindWindow(AppProcess);

        protected override ProcessStartInfo CreateProcessStartInfo() => _startInfo;

        protected override AutomationElement? FindWindow(Process applicationProcess)
        {
            FindWindowCalls++;
            AutomationElement? window = base.FindWindow(applicationProcess);
            if (FindWindowCalls == 1 && window is null)
            {
                OnFirstMiss?.Invoke();
            }

            return window;
        }
    }
}
