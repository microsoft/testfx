// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Runtime.ExceptionServices;

using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.InvocationLifetime;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Extensions.TestHostControllers;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Hosts;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.TestHostControllers;
using Microsoft.Testing.Platform.UnitTests.Helpers;

using Moq;

using BackCompat = Microsoft.Testing.Platform.Extensions.TestHostOrchestrator;
using PublicApi = Microsoft.Testing.Platform.TestHostOrchestrator;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
[UnsupportedOSPlatform("browser")]
public sealed class TestHostBuilderTests
{
    [TestMethod]
    [DoNotParallelize]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    public async Task BuildAsync_WhenTimeoutArgumentIsInvalid_ReturnsInvalidCommandLineExitCode()
    {
        string[] args = ["--timeout", "5", "--no-banner"];
        CommandLineParseResult parseResult = CommandLineParser.Parse(args, new SystemEnvironment());
        TestApplicationBuilder builder = new(
            new ApplicationLoggingState(LogLevel.None, parseResult),
            DateTimeOffset.UtcNow,
            new TestApplicationOptions(),
            Mock.Of<IUnhandledExceptionsHandler>(),
            args);
        builder.RegisterTestFramework(
            _ => new TestFrameworkCapabilities(),
            (_, _) => Mock.Of<ITestFramework>());

        // The real host writes to the console; on Azure Pipelines it would surface the expected
        // invalid-option message as a pipeline error annotation, so opt out of log issues here.
        string? originalAzdoOutput = Environment.GetEnvironmentVariable("TESTINGPLATFORM_AZDO_OUTPUT");
        try
        {
            Environment.SetEnvironmentVariable("TESTINGPLATFORM_AZDO_OUTPUT", "off");
            using ITestApplication application = await builder.BuildAsync();

            Assert.AreEqual((int)ExitCode.InvalidCommandLine, await application.RunAsync());
        }
        finally
        {
            Environment.SetEnvironmentVariable("TESTINGPLATFORM_AZDO_OUTPUT", originalAzdoOutput);
        }
    }

    [TestMethod]
    public async Task ControllerPreLaunch_StartsLifetimeHandlersBeforePublishingEnvironment()
    {
        string endpoint = "unqualified";
        string? publishedEndpoint = null;
        Mock<ITestHostProcessLifetimeHandler> handler = new();
        handler.Setup(x => x.BeforeTestHostProcessStartAsync(It.IsAny<CancellationToken>()))
            .Callback(() => endpoint = @"LOCAL\qualified")
            .Returns(Task.CompletedTask);
        Mock<ITestHostEnvironmentVariableProvider> provider = new();
        provider.Setup(x => x.UpdateAsync(It.IsAny<IEnvironmentVariables>()))
            .Callback(() => publishedEndpoint = endpoint)
            .Returns(Task.CompletedTask);

        await TestHostControllersTestHost.ApplyControllerExtensionPreLaunchAsync(
            [handler.Object],
            [provider.Object],
            new EnvironmentVariables(new Mock<ILoggerFactory>().Object),
            CancellationToken.None);

        Assert.AreEqual(@"LOCAL\qualified", publishedEndpoint);
    }

    [TestMethod]
    public async Task ControllerPreLaunch_CooperativeShutdownTimeoutUsesFinalProviderValue()
    {
        Mock<ITestHostEnvironmentVariableProvider> provider = new();
        provider.SetupGet(x => x.Uid).Returns("provider");
        provider.SetupGet(x => x.DisplayName).Returns("provider");
        provider.Setup(x => x.UpdateAsync(It.IsAny<IEnvironmentVariables>()))
            .Callback<IEnvironmentVariables>(environmentVariables => environmentVariables.SetVariable(new(
                EnvironmentVariableConstants.TESTINGPLATFORM_MESSAGEBUS_CANCELED_SHUTDOWN_TIMEOUT_SECONDS,
                "60",
                isSecret: false,
                isLocked: false)))
            .Returns(Task.CompletedTask);
        Mock<ILoggerFactory> loggerFactory = new();
        loggerFactory.Setup(x => x.CreateLogger(It.IsAny<string>())).Returns(new NopLogger());
        var environmentVariables = new EnvironmentVariables(loggerFactory.Object);

        await TestHostControllersTestHost.ApplyControllerExtensionPreLaunchAsync(
            [],
            [provider.Object],
            environmentVariables,
            CancellationToken.None);

        Assert.AreEqual(
            TimeSpan.FromSeconds(75),
            TestHostControllersTestHost.GetTestHostCooperativeShutdownTimeout(environmentVariables));
        Assert.AreEqual(
            TimeSpan.FromSeconds(60),
            ShutdownTimeouts.GetCanceledConsumerCompletion("60"));
    }

    // Mutates a real process-global environment variable (via SystemEnvironment, not a mock) under the
    // assembly's method-level parallelism. No other test in this assembly reads or writes the same
    // PID-qualified TESTINGPLATFORM_TESTHOSTCONTROLLER_PIPENAME_<pid> key (the other tests in this class use
    // mocked ITestHostEnvironmentVariableProvider/IEnvironmentVariables, never the real Environment), so a
    // method-level lock is sufficient without serializing the rest of the class.
    [TestMethod]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    public async Task ConnectToTestHostProcessMonitorIfAvailableAsync_MissingPipeName_ReportsPidQualifiedEnvironmentVariable()
    {
        const int testHostControllerPid = 123456789;
        string pipeEnvironmentVariable = $"{EnvironmentVariableConstants.TESTINGPLATFORM_TESTHOSTCONTROLLER_PIPENAME}_{testHostControllerPid}";
        SystemEnvironment environment = new();
        string? previousPipeName = environment.GetEnvironmentVariable(pipeEnvironmentVariable);
        environment.SetEnvironmentVariable(pipeEnvironmentVariable, null);

        try
        {
            MethodInfo method = typeof(TestHostBuilder).GetMethod("ConnectToTestHostProcessMonitorIfAvailableAsync", BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new InvalidOperationException("Could not find TestHostBuilder.ConnectToTestHostProcessMonitorIfAvailableAsync.");
            TestHostControllerInfo testHostControllerInfo = new(new CommandLineParseResult(
                null,
                [new CommandLineParseOption(PlatformCommandLineProvider.TestHostControllerPIDOptionKey, [testHostControllerPid.ToString(CultureInfo.InvariantCulture)])],
                []));
            CurrentTestApplicationModuleInfo testApplicationModuleInfo = new(environment, new SystemProcessHandler());
            AggregatedConfiguration configuration = new([], testApplicationModuleInfo, new SystemFileSystem(), environment, new(null, [], []));

            InvalidOperationException exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => ConnectToTestHostProcessMonitorIfAvailableAsync(method, testHostControllerInfo, configuration, environment));

            Assert.AreEqual($"Unexpected null pipe name from environment variable '{pipeEnvironmentVariable}'", exception.Message);
        }
        finally
        {
            environment.SetEnvironmentVariable(pipeEnvironmentVariable, previousPipeName);
        }
    }

    [TestMethod]
    public void ShouldSkipTestHostControllersHost_RetryChild_RetainsControllerComposition()
    {
        TestHostControllerInfo controllerInfo = CreateTestHostControllerInfo(testHostControllerPid: null);
        var commandLineOptions = new TestCommandLineOptions(new()
        {
            ["internal-retry-pipename"] = ["retry-pipe"],
        });

        Assert.IsFalse(TestHostBuilder.ShouldSkipTestHostControllersHost(
            controllerInfo,
            commandLineOptions,
            Mock.Of<IEnvironment>()));
    }

    [TestMethod]
    public void ShouldSkipTestHostControllersHost_PackagedRetryChildWithSkipMarker_SkipsControllerComposition()
    {
        TestHostControllerInfo controllerInfo = CreateTestHostControllerInfo(testHostControllerPid: null);
        var commandLineOptions = new TestCommandLineOptions(new()
        {
            ["internal-retry-pipename"] = ["retry-pipe"],
        });
        Mock<IEnvironment> environment = new();
        environment
            .Setup(x => x.GetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_TESTHOSTCONTROLLER_SKIPEXTENSION))
            .Returns("1");

        Assert.IsTrue(TestHostBuilder.ShouldSkipTestHostControllersHost(
            controllerInfo,
            commandLineOptions,
            environment.Object));
    }

    [TestMethod]
    public void ShouldSkipTestHostControllersHost_ControllerChildWithSkipMarker_SkipsControllerComposition()
    {
        const int ControllerPid = 42;
        TestHostControllerInfo controllerInfo = CreateTestHostControllerInfo(ControllerPid);
        Mock<IEnvironment> environment = new();
        environment
            .Setup(x => x.GetEnvironmentVariable(
                $"{EnvironmentVariableConstants.TESTINGPLATFORM_TESTHOSTCONTROLLER_SKIPEXTENSION}_{ControllerPid}"))
            .Returns("1");

        Assert.IsTrue(TestHostBuilder.ShouldSkipTestHostControllersHost(
            controllerInfo,
            new TestCommandLineOptions([]),
            environment.Object));
    }

    [TestMethod]
    public void ShouldSkipTestHostControllersHost_ControllerChildWithoutSkipMarker_RetainsControllerComposition()
    {
        TestHostControllerInfo controllerInfo = CreateTestHostControllerInfo(testHostControllerPid: 42);

        Assert.IsFalse(TestHostBuilder.ShouldSkipTestHostControllersHost(
            controllerInfo,
            new TestCommandLineOptions([]),
            Mock.Of<IEnvironment>()));
    }

    [TestMethod]
    public void ValidateTestHostOrchestratorMiddlewareConfiguration_WithNoOrchestrator_ThrowsWithCount()
    {
        InvalidOperationException exception = Assert.ThrowsExactly<InvalidOperationException>(
            () => TestHostBuilder.ValidateTestHostOrchestratorMiddlewareConfiguration(orchestratorCount: 0, middlewareCount: 1));

        Assert.Contains("0", exception.Message, StringComparison.Ordinal);
    }

    [TestMethod]
    public void ValidateTestHostOrchestratorMiddlewareConfiguration_WithMultipleOrchestrators_ThrowsWithCount()
    {
        InvalidOperationException exception = Assert.ThrowsExactly<InvalidOperationException>(
            () => TestHostBuilder.ValidateTestHostOrchestratorMiddlewareConfiguration(orchestratorCount: 2, middlewareCount: 1));

        Assert.Contains("2", exception.Message, StringComparison.Ordinal);
    }

    [DataRow(0)]
    [DataRow(2)]
    [TestMethod]
    public async Task BuilderRegistrationWithInvalidOrchestratorCount_ThrowsWithCount(int orchestratorCount)
    {
        var builder = new TestApplicationBuilder(
            new ApplicationLoggingState(LogLevel.None, new CommandLineParseResult(null, [], [])),
            DateTimeOffset.UtcNow,
            new TestApplicationOptions(),
            Mock.Of<IUnhandledExceptionsHandler>(),
            ["--no-banner"]);
        builder.RegisterTestFramework(
            _ => new TestFrameworkCapabilities(),
            (_, _) => Mock.Of<ITestFramework>());
        var orchestratorManager = (PublicApi.TestHostOrchestratorManager)((ITestApplicationBuilder)builder).TestHostOrchestrator;
        for (int i = 0; i < orchestratorCount; i++)
        {
            int orchestratorIndex = i;
            orchestratorManager.AddTestHostOrchestrator(
                _ =>
                {
                    Mock<BackCompat.ITestHostExecutionOrchestrator> orchestrator = new();
                    orchestrator.SetupGet(x => x.Uid).Returns($"orchestrator-{orchestratorIndex}");
                    orchestrator.Setup(x => x.IsEnabledAsync()).ReturnsAsync(true);
                    return orchestrator.Object;
                });
        }

        orchestratorManager.AddTestHostExecutionOrchestratorMiddleware(
            _ =>
            {
                Mock<BackCompat.ITestHostExecutionOrchestratorMiddleware> middleware = new();
                middleware.SetupGet(x => x.Uid).Returns("middleware");
                middleware.Setup(x => x.IsEnabledAsync()).ReturnsAsync(true);
                return middleware.Object;
            });

        InvalidOperationException exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => builder.BuildAsync());

        if (orchestratorCount == 0)
        {
            Assert.Contains("Found 0 orchestrator(s) instead.", exception.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("orchestrator-0", exception.Message, StringComparison.Ordinal);
            Assert.Contains("orchestrator-1", exception.Message, StringComparison.Ordinal);
            Assert.Contains(nameof(BackCompat.IComposableTestHostExecutionOrchestrator), exception.Message, StringComparison.Ordinal);
        }
    }

    [TestMethod]
    public async Task BuilderRegistrationWithMultipleLegacyOrchestrators_RejectsBeforeBuildingLifetimes()
    {
        var builder = new TestApplicationBuilder(
            new ApplicationLoggingState(LogLevel.None, new CommandLineParseResult(null, [], [])),
            DateTimeOffset.UtcNow,
            new TestApplicationOptions(),
            Mock.Of<IUnhandledExceptionsHandler>(),
            ["--no-banner"]);
        builder.RegisterTestFramework(
            _ => new TestFrameworkCapabilities(),
            (_, _) => Mock.Of<ITestFramework>());
        var orchestratorManager = (PublicApi.TestHostOrchestratorManager)((ITestApplicationBuilder)builder).TestHostOrchestrator;
        orchestratorManager.AddTestHostOrchestrator(_ => CreateEnabledOrchestrator("first-legacy"));
        orchestratorManager.AddTestHostOrchestrator(_ => CreateEnabledOrchestrator("second-legacy"));

        bool lifetimeFactoryInvoked = false;
        orchestratorManager.AddTestHostOrchestratorApplicationLifetime(_ =>
        {
            lifetimeFactoryInvoked = true;
            return Mock.Of<BackCompat.ITestHostOrchestratorApplicationLifetime>();
        });

        InvalidOperationException exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => builder.BuildAsync());

        Assert.Contains("first-legacy", exception.Message, StringComparison.Ordinal);
        Assert.Contains("second-legacy", exception.Message, StringComparison.Ordinal);
        Assert.IsFalse(lifetimeFactoryInvoked);
    }

    private static BackCompat.ITestHostExecutionOrchestrator CreateEnabledOrchestrator(string uid)
    {
        Mock<BackCompat.ITestHostExecutionOrchestrator> orchestrator = new();
        orchestrator.SetupGet(x => x.Uid).Returns(uid);
        orchestrator.Setup(x => x.IsEnabledAsync()).ReturnsAsync(true);
        return orchestrator.Object;
    }

    [TestMethod]
    public async Task Discovery_WithTwoLegacyOrchestrators_DoesNotBuildAnOrchestratorHost()
    {
        var builder = new TestApplicationBuilder(
            new ApplicationLoggingState(LogLevel.None, new CommandLineParseResult(null, [new CommandLineParseOption("list-tests", [])], [])),
            DateTimeOffset.UtcNow,
            new TestApplicationOptions(),
            Mock.Of<IUnhandledExceptionsHandler>(),
            ["--list-tests"]);
        builder.RegisterTestFramework(_ => new TestFrameworkCapabilities(), (_, _) => Mock.Of<ITestFramework>());
        PublicApi.ITestHostOrchestratorManager manager = ((ITestApplicationBuilder)builder).TestHostOrchestrator;
        int factoriesInvoked = 0;
        manager.AddTestHostOrchestrator(_ => CreateEnabledOrchestrator($"one-{++factoriesInvoked}"));
        manager.AddTestHostOrchestrator(_ => CreateEnabledOrchestrator($"two-{++factoriesInvoked}"));

        using ITestApplication application = await builder.BuildAsync();
        Assert.AreEqual(0, factoriesInvoked);
    }

#pragma warning disable TPEXP // Invocation lifetime handlers are experimental.
    // The invocation-lifetime tests below depend on process-wide TESTINGPLATFORM_INVOCATIONLIFETIME_* variables.
    // Every test that builds a test host clears them, and most of those tests do not take the environment lock,
    // so these tests must not run concurrently with any other test.
    [TestMethod]
    [DataRow(1)]
    [DataRow(3)]
    [DoNotParallelize]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    public async Task BuilderFilteringFailure_DisposesEveryHandlerOnceAndPreservesOriginalException(int failingIndex)
    {
        const string ownerVariable = EnvironmentVariableConstants.TESTINGPLATFORM_INVOCATIONLIFETIME_OWNER;
        const string coordinatedVariable = EnvironmentVariableConstants.TESTINGPLATFORM_INVOCATIONLIFETIME_COORDINATED;
        string? originalOwner = Environment.GetEnvironmentVariable(ownerVariable);
        string? originalCoordinated = Environment.GetEnvironmentVariable(coordinatedVariable);
        try
        {
            Environment.SetEnvironmentVariable(ownerVariable, null);
            Environment.SetEnvironmentVariable(coordinatedVariable, """["handler-1","handler-3"]""");
            var builder = new TestApplicationBuilder(
                new ApplicationLoggingState(LogLevel.None, new CommandLineParseResult(null, [], [])),
                DateTimeOffset.UtcNow,
                new TestApplicationOptions(),
                Mock.Of<IUnhandledExceptionsHandler>(),
                ["--no-banner"]);
            builder.RegisterTestFramework(_ => new TestFrameworkCapabilities(), (_, _) => Mock.Of<ITestFramework>());
            InvalidOperationException expected = new("Suppressed handler disposal failed.");
            List<Mock<IInvocationLifetimeHandler>> handlers = [];
            List<Mock<IDisposable>> disposals = [];
            for (int i = 0; i < 5; i++)
            {
                Mock<IInvocationLifetimeHandler> handler = new();
                handler.SetupGet(h => h.Uid).Returns($"handler-{i}");
                handler.Setup(h => h.IsEnabledAsync()).ReturnsAsync(true);
                Mock<IDisposable> disposal = handler.As<IDisposable>();
                if (i == failingIndex)
                {
                    disposal.Setup(d => d.Dispose()).Throws(expected);
                }
                else if (i == 4)
                {
                    disposal.Setup(d => d.Dispose()).Throws(new IOException("Subsequent disposal failed."));
                }

                handlers.Add(handler);
                disposals.Add(disposal);
                builder.InvocationLifetime.AddInvocationLifetimeHandler(_ => handler.Object);
            }

            InvalidOperationException exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => builder.BuildAsync());
            Assert.AreSame(expected, exception);
            foreach (Mock<IDisposable> disposal in disposals)
            {
                disposal.Verify(d => d.Dispose(), Times.Once);
            }

            foreach (Mock<IInvocationLifetimeHandler> handler in handlers)
            {
                handler.Verify(h => h.OnInvocationStartingAsync(It.IsAny<InvocationStartingContext>(), It.IsAny<CancellationToken>()), Times.Never);
                handler.Verify(h => h.OnInvocationCompletedAsync(It.IsAny<InvocationCompletedContext>(), It.IsAny<CancellationToken>()), Times.Never);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(ownerVariable, originalOwner);
            Environment.SetEnvironmentVariable(coordinatedVariable, originalCoordinated);
        }
    }

    [TestMethod]
    [DoNotParallelize]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    public async Task BuilderHostConstructionFailure_DisposesInvocationLifetimeHandlersWithoutCompletion()
    {
        const string ownerVariable = EnvironmentVariableConstants.TESTINGPLATFORM_INVOCATIONLIFETIME_OWNER;
        SystemEnvironment environment = new();
        string? originalOwnerValue = environment.GetEnvironmentVariable(ownerVariable);
        environment.SetEnvironmentVariable(ownerVariable, null);

        try
        {
            var builder = new TestApplicationBuilder(
                new ApplicationLoggingState(LogLevel.None, new CommandLineParseResult(null, [], [])),
                DateTimeOffset.UtcNow,
                new TestApplicationOptions(),
                Mock.Of<IUnhandledExceptionsHandler>(),
                ["--no-banner"]);
            builder.RegisterTestFramework(
                _ => new TestFrameworkCapabilities(),
                (_, _) => Mock.Of<ITestFramework>());
            Mock<IInvocationLifetimeHandler> handler = new();
            handler.SetupGet(h => h.Uid).Returns("invocation");
            handler.Setup(h => h.IsEnabledAsync()).ReturnsAsync(true);
            Mock<IDisposable> disposable = handler.As<IDisposable>();
            disposable.Setup(d => d.Dispose()).Throws(new ObjectDisposedException("invocation"));
            builder.InvocationLifetime.AddInvocationLifetimeHandler(_ => handler.Object);
            ((PublicApi.TestHostOrchestratorManager)((ITestApplicationBuilder)builder).TestHostOrchestrator)
                .AddTestHostExecutionOrchestratorMiddleware(_ =>
                {
                    Mock<BackCompat.ITestHostExecutionOrchestratorMiddleware> middleware = new();
                    middleware.SetupGet(x => x.Uid).Returns("middleware");
                    middleware.Setup(x => x.IsEnabledAsync()).ReturnsAsync(true);
                    return middleware.Object;
                });

            InvalidOperationException exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => builder.BuildAsync());

            Assert.Contains("Found 0 orchestrator(s) instead.", exception.Message, StringComparison.Ordinal);
            disposable.Verify(d => d.Dispose(), Times.Once);
            handler.Verify(
                h => h.OnInvocationCompletedAsync(It.IsAny<InvocationCompletedContext>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }
        finally
        {
            environment.SetEnvironmentVariable(ownerVariable, originalOwnerValue);
        }
    }

    [TestMethod]
    [DoNotParallelize]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    public async Task BuilderHostConstructionFailure_PropagatesFatalHandlerDisposalException()
    {
        const string ownerVariable = EnvironmentVariableConstants.TESTINGPLATFORM_INVOCATIONLIFETIME_OWNER;
        SystemEnvironment environment = new();
        string? originalOwnerValue = environment.GetEnvironmentVariable(ownerVariable);
        environment.SetEnvironmentVariable(ownerVariable, null);

        try
        {
            var builder = new TestApplicationBuilder(
                new ApplicationLoggingState(LogLevel.None, new CommandLineParseResult(null, [], [])),
                DateTimeOffset.UtcNow,
                new TestApplicationOptions(),
                Mock.Of<IUnhandledExceptionsHandler>(),
                ["--no-banner"]);
            builder.RegisterTestFramework(
                _ => new TestFrameworkCapabilities(),
                (_, _) => Mock.Of<ITestFramework>());
            Mock<IInvocationLifetimeHandler> handler = new();
            handler.SetupGet(h => h.Uid).Returns("invocation");
            handler.Setup(h => h.IsEnabledAsync()).ReturnsAsync(true);
            Mock<IDisposable> disposable = handler.As<IDisposable>();
            disposable.Setup(d => d.Dispose()).Throws(new OutOfMemoryException("Fatal disposal failure."));
            builder.InvocationLifetime.AddInvocationLifetimeHandler(_ => handler.Object);
            ((PublicApi.TestHostOrchestratorManager)((ITestApplicationBuilder)builder).TestHostOrchestrator)
                .AddTestHostExecutionOrchestratorMiddleware(_ =>
                {
                    Mock<BackCompat.ITestHostExecutionOrchestratorMiddleware> middleware = new();
                    middleware.SetupGet(x => x.Uid).Returns("middleware");
                    middleware.Setup(x => x.IsEnabledAsync()).ReturnsAsync(true);
                    return middleware.Object;
                });

            OutOfMemoryException exception = await Assert.ThrowsExactlyAsync<OutOfMemoryException>(
                () => builder.BuildAsync());

            Assert.AreEqual("Fatal disposal failure.", exception.Message);
            disposable.Verify(d => d.Dispose(), Times.Once);
            handler.Verify(
                h => h.OnInvocationCompletedAsync(It.IsAny<InvocationCompletedContext>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }
        finally
        {
            environment.SetEnvironmentVariable(ownerVariable, originalOwnerValue);
        }
    }
#pragma warning restore TPEXP

    private static TestHostControllerInfo CreateTestHostControllerInfo(int? testHostControllerPid)
        => new(new CommandLineParseResult(
            null,
            testHostControllerPid.HasValue
                ? [
                    new CommandLineParseOption(
                    PlatformCommandLineProvider.TestHostControllerPIDOptionKey,
                    [testHostControllerPid.Value.ToString(CultureInfo.InvariantCulture)]),
                ]
                : [],
            []));

    private static async Task ConnectToTestHostProcessMonitorIfAvailableAsync(
        MethodInfo method,
        TestHostControllerInfo testHostControllerInfo,
        AggregatedConfiguration configuration,
        SystemEnvironment environment)
    {
        using CTRLPlusCCancellationTokenSource cancellationTokenSource = new();
        Task connectTask;
        try
        {
            connectTask = (Task?)method.Invoke(null, [cancellationTokenSource, new NopLogger(), testHostControllerInfo, configuration, environment])
                ?? throw new InvalidOperationException("TestHostBuilder.ConnectToTestHostProcessMonitorIfAvailableAsync returned null.");
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }

        await connectTask;
    }
}
