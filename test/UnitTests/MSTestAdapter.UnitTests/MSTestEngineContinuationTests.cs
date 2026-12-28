// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if !WIN_UI && !WINDOWS_UWP
using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Deployment;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests;

public sealed class MSTestEngineContinuationTests : TestContainer
{
    public async Task DiscoveryAndBothExecutionEntryPointsPublishAndResetSessionTelemetry()
    {
        const string PlatformOptOut = "TESTINGPLATFORM_TELEMETRY_OPTOUT";
        const string CliOptOut = "DOTNET_CLI_TELEMETRY_OPTOUT";
        const string Settings = "<RunSettings><MSTest><DeploymentEnabled>false</DeploymentEnabled></MSTest></RunSettings>";
        string? previousPlatformOptOut = Environment.GetEnvironmentVariable(PlatformOptOut);
        string? previousCliOptOut = Environment.GetEnvironmentVariable(CliOptOut);
        IPlatformServiceProvider previous = PlatformServiceProvider.Instance;
        MSTestTelemetryDataCollector? previousCollector = MSTestTelemetryDataCollector.Current;
        var services = new TestablePlatformServiceProvider();
        services.MockFileOperations.Setup(value => value.GetFullFilePath("source.dll")).Returns("source.dll");
        services.MockFileOperations.Setup(value => value.DoesFileExist("source.dll")).Returns(true);
        var sourceHandler = new Mock<ITestSourceHandler>();
        sourceHandler.SetupGet(value => value.ValidSourceExtensions).Returns([".dll"]);
        sourceHandler.Setup(value => value.GetTestSources(It.IsAny<IEnumerable<string>>())).Returns(Array.Empty<string>());
        IAdapterMessageLogger logger = Mock.Of<IAdapterMessageLogger>();
        List<string> eventNames = [];
        TaskCompletionSource<bool>? pendingTelemetry = null;
        var engine = new MSTestEngine(CancellationToken.None, (name, _) =>
        {
            eventNames.Add(name);
            return pendingTelemetry!.Task;
        });

        try
        {
            Environment.SetEnvironmentVariable(PlatformOptOut, null);
            Environment.SetEnvironmentVariable(CliOptOut, null);
            PlatformServiceProvider.Instance = services;
            MSTestTelemetryDataCollector.Current = null;
            await VerifyTelemetryDoesNotCaptureContextAsync(() =>
                engine.DiscoverAsync(["source.dll"], Settings, logger, Mock.Of<IUnitTestElementSink>(), null, null, sourceHandler.Object, isMTP: false));
            MSTestTelemetryDataCollector.Current.Should().BeNull();
            await VerifyTelemetryDoesNotCaptureContextAsync(() =>
                engine.RunFromSourcesAsync(["source.dll"], Settings, null, logger, CreateRecorder, null, null, sourceHandler.Object, isMTP: false));
            MSTestTelemetryDataCollector.Current.Should().BeNull();
            await VerifyTelemetryDoesNotCaptureContextAsync(() =>
                engine.RunFromTestElementsAsync(() => [], ["source.dll"], Settings, null, logger, CreateRecorder, null, null, sourceHandler.Object));
            MSTestTelemetryDataCollector.Current.Should().BeNull();

            eventNames.Should().Equal(
                "dotnet/testingplatform/mstest/discovery",
                "dotnet/testingplatform/mstest/sessionexit",
                "dotnet/testingplatform/mstest/sessionexit");
        }
        finally
        {
            await MSTestTelemetryDataCollector.SendExecutionTelemetryAndResetAsync(null);
            MSTestTelemetryDataCollector.Current = previousCollector;
            MSTestSettings.Reset();
            PlatformServiceProvider.Instance = previous;
            Environment.SetEnvironmentVariable(CliOptOut, previousCliOptOut);
            Environment.SetEnvironmentVariable(PlatformOptOut, previousPlatformOptOut);
        }

        async Task VerifyTelemetryDoesNotCaptureContextAsync(Func<Task> action)
        {
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            pendingTelemetry = release;
            var context = new Mock<SynchronizationContext> { CallBase = true };
            SynchronizationContext? previousContext = SynchronizationContext.Current;
            Task operation;
            bool wasPending;
            SynchronizationContext.SetSynchronizationContext(context.Object);
            try
            {
                operation = action();
                wasPending = !operation.IsCompleted;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousContext);
                release.SetResult(true);
            }

            await operation;
            wasPending.Should().BeTrue("the engine must finish sending telemetry before completing the request");
            context.Invocations.Select(invocation => invocation.Method.Name).Should().NotContain(nameof(SynchronizationContext.Post));
        }

        static ITestResultRecorder CreateRecorder(MSTestSettings _)
        {
            // An empty run emits no execution payload after discovery unless the collector has execution data.
            MSTestTelemetryDataCollector.Current?.TrackTestExecution();
            return Mock.Of<ITestResultRecorder>();
        }
    }

    public async Task SelectedElementsAreMaterializedOnlyAfterSettingsAndUseResolvedRecorder()
    {
        IPlatformServiceProvider previous = PlatformServiceProvider.Instance;
        var services = new TestablePlatformServiceProvider();
        var sourceHandler = new Mock<ITestSourceHandler>();
        sourceHandler.SetupGet(value => value.ValidSourceExtensions).Returns([".dll"]);
        var recorder = new Mock<ITestResultRecorder>(MockBehavior.Strict);
        var factory = new UnusedFactory();
        List<string> events = [];
        var execution = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = new Mock<TestExecutionManager>();
        manager.Setup(value => value.ExecuteTestsAsync(
                It.IsAny<IEnumerable<UnitTestElement>>(), It.IsAny<DeploymentContext>(), It.IsAny<IAdapterMessageLogger>(),
                recorder.Object, null, It.IsAny<bool>()))
            .Returns(execution.Task);
        var engine = new MSTestEngine(CancellationToken.None, testExecutionManager: manager.Object) { TestClassInstanceFactory = factory };
        TestRunCancellationToken? completedRunToken = null;
        services.MockTestDeployment.Setup(value => value.Cleanup()).Callback(() =>
        {
            completedRunToken = services.TestRunCancellationToken;
            events.Add("cleanup");
        });

        try
        {
            PlatformServiceProvider.Instance = services;
            var context = new Mock<SynchronizationContext> { CallBase = true };
            SynchronizationContext? previousContext = SynchronizationContext.Current;
            Task run;
            bool wasPending;
            SynchronizationContext.SetSynchronizationContext(context.Object);
            try
            {
                run = engine.RunFromTestElementsAsync(
                    () =>
                    {
                        TestClassInstanceFactoryProvider.Current.Should().BeSameAs(factory);
                        MSTestSettings.CurrentSettings.MapInconclusiveToFailed.Should().BeTrue();
                        events.Add("elements");
                        return Array.Empty<UnitTestElement>();
                    },
                    ["source.dll"], "<RunSettings><MSTest><MapInconclusiveToFailed>true</MapInconclusiveToFailed></MSTest></RunSettings>", "results",
                    Mock.Of<IAdapterMessageLogger>(), settings =>
                    {
                        settings.Should().BeSameAs(MSTestSettings.CurrentSettings);
                        events.Add("recorder");
                        return recorder.Object;
                    }, null, null, sourceHandler.Object);
                wasPending = !run.IsCompleted;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousContext);
                execution.SetResult(true);
            }

            await run;
            wasPending.Should().BeTrue("the engine must await the execution manager");
            context.Invocations.Select(invocation => invocation.Method.Name).Should().NotContain(nameof(SynchronizationContext.Post));
            events.Should().Equal("elements", "recorder", "cleanup");
            TestClassInstanceFactoryProvider.Current.Should().BeNull();
            recorder.VerifyNoOtherCalls();
            engine.Cancel();
            completedRunToken.Should().NotBeNull();
            completedRunToken!.Canceled.Should().BeFalse("canceling after completion must not affect the completed run");
        }
        finally
        {
            MSTestSettings.Reset();
            PlatformServiceProvider.Instance = previous;
        }
    }

    public async Task CancellationIsObservedWithoutLeakingTheActivationFactory()
    {
        IPlatformServiceProvider previous = PlatformServiceProvider.Instance;
        var services = new TestablePlatformServiceProvider();
        var sourceHandler = new Mock<ITestSourceHandler>();
        sourceHandler.SetupGet(value => value.ValidSourceExtensions).Returns([".dll"]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var engine = new MSTestEngine(cancellation.Token);
        var factory = new UnusedFactory();
        engine.TestClassInstanceFactory = factory;
        try
        {
            PlatformServiceProvider.Instance = services;
            Func<Task> run = () => engine.RunFromTestElementsAsync(
                () => [new UnitTestElement(new TestMethod("Method", "Type", "source.dll", null))],
                ["source.dll"], null, null, Mock.Of<IAdapterMessageLogger>(), _ => Mock.Of<ITestResultRecorder>(), null, null, sourceHandler.Object);

            (await run.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(cancellation.Token);
            TestClassInstanceFactoryProvider.Current.Should().BeNull();
            services.MockTestSourceHost.Invocations.Should().BeEmpty();
        }
        finally
        {
            MSTestSettings.Reset();
            PlatformServiceProvider.Instance = previous;
        }
    }

    private sealed class UnusedFactory : ITestClassInstanceFactory
    {
        public ITestClassInstanceLease CreateInstance(Type testClassType, TestContext testContext)
            => throw new InvalidOperationException("An empty or canceled run must not activate a test class.");
    }

    public async Task CanceledApartmentWaitReportsHostSpecificDiagnosticAndCompletesOwnedWork()
    {
        IPlatformServiceProvider previous = PlatformServiceProvider.Instance;
        var services = new TestablePlatformServiceProvider();
        var sourceHandler = new Mock<ITestSourceHandler>();
        sourceHandler.SetupGet(value => value.ValidSourceExtensions).Returns([".dll"]);
        using var cancellation = new CancellationTokenSource();
        var completed = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Thread? entryThread = null;
        services.MockTestDeployment.Setup(value => value.Cleanup()).Callback(() =>
        {
            entryThread = Thread.CurrentThread;
            completed.TrySetResult(null);
        });
        List<(MessageLevel Level, string Text)> messages = [];
        var logger = new Mock<IAdapterMessageLogger>();
        logger.Setup(value => value.SendMessage(It.IsAny<MessageLevel>(), It.IsAny<string>()))
            .Callback<MessageLevel, string>((level, text) => messages.Add((level, text)));
        bool windows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        ApartmentState requested = windows && Thread.CurrentThread.GetApartmentState() == ApartmentState.STA
            ? ApartmentState.MTA : ApartmentState.STA;
        var engine = new MSTestEngine(cancellation.Token);
        try
        {
            PlatformServiceProvider.Instance = services;
            await engine.RunFromTestElementsAsync(
                () => Array.Empty<UnitTestElement>(), ["source.dll"],
                $"<RunSettings><RunConfiguration><ExecutionThreadApartmentState>{requested}</ExecutionThreadApartmentState></RunConfiguration></RunSettings>",
                null, logger.Object, _ =>
                {
                    cancellation.Cancel();
                    return Mock.Of<ITestResultRecorder>();
                }, null, null, sourceHandler.Object);
            await completed.Task;
            if (entryThread != Thread.CurrentThread)
            {
                entryThread!.Join();
            }

            if (windows)
            {
                messages.Where(message => message.Level == MessageLevel.Error).Should().ContainSingle()
                    .Which.Text.Should().Contain(typeof(TaskCanceledException).FullName);
            }
            else
            {
                messages.Where(message => message.Level == MessageLevel.Error).Should().BeEmpty();
                messages.Where(message => message.Level == MessageLevel.Warning).Select(message => message.Text).Should().Equal(
                    Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Resources.Resource.STAIsOnlySupportedOnWindowsWarning);
            }
        }
        finally
        {
            if (entryThread is { IsAlive: true } && entryThread != Thread.CurrentThread)
            {
                entryThread.Join();
            }

            MSTestSettings.Reset();
            PlatformServiceProvider.Instance = previous;
        }
    }
}
#endif
