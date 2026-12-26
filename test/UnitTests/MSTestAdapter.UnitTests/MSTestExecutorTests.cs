// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.VSTestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;
using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Adapter;

using Moq;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests;

public class MSTestExecutorTests : TestContainer
{
    private readonly Mock<IRunContext> _mockRunContext;
    private readonly Mock<IRunSettings> _mockRunSettings;
    private readonly Mock<IFrameworkHandle> _mockFrameworkHandle;
    private readonly MSTestExecutor _mstestExecutor;

    public MSTestExecutorTests()
    {
        _mockRunContext = new Mock<IRunContext>();
        _mockRunSettings = new Mock<IRunSettings>();
        _mockFrameworkHandle = new Mock<IFrameworkHandle>();
        _mstestExecutor = new MSTestExecutor();
    }

    public void MSTestExecutorShouldProvideTestExecutionUri()
    {
        var testExecutor = new MSTestExecutor();

        var extensionUriString = (ExtensionUriAttribute)testExecutor.GetType().GetCustomAttributes(typeof(ExtensionUriAttribute), false).Single();

        extensionUriString.ExtensionUri.Should().Be(EngineConstants.ExecutorUriString);
    }

    public void ModuleInitializerInstallsTheVSTestLogger()
    {
        IPlatformServiceProvider previous = PlatformServiceProvider.Instance;
        var services = new Mock<IPlatformServiceProvider>();
        try
        {
            PlatformServiceProvider.Instance = services.Object;

            MSTestExecutor.MSTestModuleInitializer();

            services.VerifySet(provider => provider.AdapterTraceLogger = EqtTraceLogger.Instance, Times.Once());
        }
        finally
        {
            PlatformServiceProvider.Instance = previous;
        }
    }

#if !WIN_UI && !WINDOWS_UWP
    public async Task ExecutorAwaitsTelemetryWithoutPostingFromEitherEntryPoint()
    {
        const string PlatformOptOut = "TESTINGPLATFORM_TELEMETRY_OPTOUT";
        const string CliOptOut = "DOTNET_CLI_TELEMETRY_OPTOUT";
        string? previousPlatformOptOut = Environment.GetEnvironmentVariable(PlatformOptOut);
        string? previousCliOptOut = Environment.GetEnvironmentVariable(CliOptOut);
        MSTestTelemetryDataCollector? previousCollector = MSTestTelemetryDataCollector.Current;
        string source = Assembly.GetExecutingAssembly().Location;
        var testCase = new TestCase("Example.Type.Method", EngineConstants.ExecutorUri, source);
        _mockRunContext.SetupGet(context => context.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.SetupGet(settings => settings.SettingsXml)
            .Returns("<RunSettings><MSTest><Parallelize><Scope>Pond</Scope></Parallelize></MSTest></RunSettings>");

        try
        {
            Environment.SetEnvironmentVariable(PlatformOptOut, null);
            Environment.SetEnvironmentVariable(CliOptOut, null);
            await VerifyEntryPointAsync(executor => executor.RunTestsAsync([testCase], _mockRunContext.Object, _mockFrameworkHandle.Object, configuration: null));
            await VerifyEntryPointAsync(executor => executor.RunTestsAsync([source], _mockRunContext.Object, _mockFrameworkHandle.Object, configuration: null, isMTP: false));
        }
        finally
        {
            MSTestTelemetryDataCollector.Current = previousCollector;
            MSTestSettings.Reset();
            Environment.SetEnvironmentVariable(PlatformOptOut, previousPlatformOptOut);
            Environment.SetEnvironmentVariable(CliOptOut, previousCliOptOut);
        }

        async Task VerifyEntryPointAsync(Func<MSTestExecutor, Task> invoke)
        {
            MSTestTelemetryDataCollector.Current = null;
            MSTestTelemetryDataCollector.EnsureInitialized().TrackTestExecution();
            var telemetry = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            string? eventName = null;
            var executor = new MSTestExecutor(CancellationToken.None, (name, _) =>
            {
                eventName = name;
                return telemetry.Task;
            });
            var context = new Mock<SynchronizationContext> { CallBase = true };
            SynchronizationContext? previousContext = SynchronizationContext.Current;
            Task operation;
            bool wasPending;
            SynchronizationContext.SetSynchronizationContext(context.Object);
            try
            {
                operation = invoke(executor);
                wasPending = !operation.IsCompleted;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousContext);
                telemetry.SetResult(true);
            }

            await operation;
            eventName.Should().Be("dotnet/testingplatform/mstest/sessionexit");
            wasPending.Should().BeTrue("the executor must await session telemetry");
            context.Invocations.Select(invocation => invocation.Method.Name).Should().NotContain(nameof(SynchronizationContext.Post));
        }
    }
#endif

    public void ExecutorTracesTheEntryPointOnlyWhenInformationalTracingIsEnabled()
    {
        IPlatformServiceProvider previous = PlatformServiceProvider.Instance;
        try
        {
            foreach (bool infoEnabled in new[] { false, true })
            {
                var services = new TestablePlatformServiceProvider();
                services.MockTraceLogger.SetupGet(value => value.IsInfoEnabled).Returns(infoEnabled);
                PlatformServiceProvider.Instance = services;
                var executor = (ITestExecutor)_mstestExecutor;
                Action runCases = () => executor.RunTests(Array.Empty<TestCase>(), _mockRunContext.Object, _mockFrameworkHandle.Object);
                Action runSources = () => executor.RunTests(Array.Empty<string>(), _mockRunContext.Object, _mockFrameworkHandle.Object);

                runCases.Should().ThrowExactly<ArgumentException>().WithParameterName("tests");
                runSources.Should().ThrowExactly<ArgumentException>().WithParameterName("sources");

                services.MockTraceLogger.Verify(value => value.Info("MSTestExecutor.RunTests: Running tests from testcases."), infoEnabled ? Times.Once() : Times.Never());
                services.MockTraceLogger.Verify(value => value.Info("MSTestExecutor.RunTests: Running tests from sources."), infoEnabled ? Times.Once() : Times.Never());
                services.MockTraceLogger.VerifyGet(value => value.IsInfoEnabled, Times.Exactly(2));
                services.MockTraceLogger.VerifyNoOtherCalls();
            }
        }
        finally
        {
            PlatformServiceProvider.Instance = previous;
        }
    }

    public async Task RunTestsShouldReportErrorAndBailOutOnSettingsException()
    {
        var testCase = new TestCase("DummyName", new Uri("executor://MSTestAdapter/v4"), Assembly.GetExecutingAssembly().Location);
        TestCase[] tests = [testCase];
        string runSettingsXml =
            """
            <RunSettings>
              <MSTest>
                <Parallelize>
                  <Scope>Pond</Scope>
                </Parallelize>
              </MSTest>
            </RunSettings>
            """;
        _mockRunContext.Setup(dc => dc.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.Setup(rs => rs.SettingsXml).Returns(runSettingsXml);

        // Act.
        await _mstestExecutor.RunTestsAsync(tests, _mockRunContext.Object, _mockFrameworkHandle.Object, null);

        // Assert.
        _mockFrameworkHandle.Verify(fh => fh.RecordStart(tests[0]), Times.Never);
        _mockFrameworkHandle.Verify(fh => fh.SendMessage(TestPlatform.ObjectModel.Logging.TestMessageLevel.Error, "Invalid value 'Pond' specified for 'Scope'. Supported scopes are ClassLevel, MethodLevel."), Times.Once);
    }

    public async Task RunTestsWithSourcesShouldReportErrorAndBailOutOnSettingsException()
    {
        var sources = new List<string> { Assembly.GetExecutingAssembly().Location };
        string runSettingsXml =
            """
            <RunSettings>
              <MSTest>
                <Parallelize>
                  <Scope>Pond</Scope>
                </Parallelize>
              </MSTest>
            </RunSettings>
            """;
        _mockRunContext.Setup(dc => dc.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.Setup(rs => rs.SettingsXml).Returns(runSettingsXml);

        // Act.
        await _mstestExecutor.RunTestsAsync(sources, _mockRunContext.Object, _mockFrameworkHandle.Object, null, isMTP: false);

        // Assert.
        _mockFrameworkHandle.Verify(fh => fh.RecordStart(It.IsAny<TestCase>()), Times.Never);
        _mockFrameworkHandle.Verify(fh => fh.SendMessage(TestPlatform.ObjectModel.Logging.TestMessageLevel.Error, "Invalid value 'Pond' specified for 'Scope'. Supported scopes are ClassLevel, MethodLevel."), Times.Once);
    }

    public void LegacyEntryPointsRejectInvalidInputsWithExactParameterNames()
    {
        Action<IEnumerable<TestCase>?, IRunContext?, IFrameworkHandle?> runCases = GetLegacyEntryPoint<TestCase>();
        Action<IEnumerable<string>?, IRunContext?, IFrameworkHandle?> runSources = GetLegacyEntryPoint<string>();
        Action missingCases = () => runCases(null, null, _mockFrameworkHandle.Object);
        Action missingSources = () => runSources(null, null, _mockFrameworkHandle.Object);
        Action missingCaseHandle = () => runCases(new[] { new TestCase("Type.Method", EngineConstants.ExecutorUri, "source.dll") }, null, null);
        Action missingSourceHandle = () => runSources(new[] { "source.dll" }, null, null);
        Action emptyCases = () => runCases(Array.Empty<TestCase>(), null, _mockFrameworkHandle.Object);
        Action emptySources = () => runSources(Array.Empty<string>(), null, _mockFrameworkHandle.Object);

        missingCases.Should().ThrowExactly<ArgumentNullException>().WithParameterName("tests");
        missingSources.Should().ThrowExactly<ArgumentNullException>().WithParameterName("sources");
        missingCaseHandle.Should().ThrowExactly<ArgumentNullException>().WithParameterName("frameworkHandle");
        missingSourceHandle.Should().ThrowExactly<ArgumentNullException>().WithParameterName("frameworkHandle");
        emptyCases.Should().ThrowExactly<ArgumentException>().WithParameterName("tests");
        emptySources.Should().ThrowExactly<ArgumentException>().WithParameterName("sources");
        _mockFrameworkHandle.Verify(value => value.RecordResult(It.IsAny<ObjectModel.TestResult>()), Times.Never);
    }

    private Action<IEnumerable<T>?, IRunContext?, IFrameworkHandle?> GetLegacyEntryPoint<T>()
    {
        // Exercise the retained binary API, not a recommended source-level call to an obsolete method.
        MethodInfo? method = typeof(MSTestExecutor).GetMethod(
            nameof(MSTestExecutor.RunTests),
            [typeof(IEnumerable<T>), typeof(IRunContext), typeof(IFrameworkHandle)]);
        method.Should().NotBeNull();

        return (Action<IEnumerable<T>?, IRunContext?, IFrameworkHandle?>)method!.CreateDelegate(
            typeof(Action<IEnumerable<T>?, IRunContext?, IFrameworkHandle?>), _mstestExecutor);
    }

    public async Task SelectedCasesExecuteThroughTheNeutralEngineAndPreserveHostRecording()
    {
        IPlatformServiceProvider previous = PlatformServiceProvider.Instance;
        try
        {
            PlatformServiceProvider.Instance = null!;
            var executor = new MSTestExecutor(CancellationToken.None);
            Type fixture = typeof(MSTestDiscovererTests.DummyClass);
            var testCase = new TestCase(fixture.FullName + ".DummyTestMethod", EngineConstants.ExecutorUri, fixture.Assembly.Location);
            testCase.SetPropertyValue(AdapterTestProperties.TestClassNameProperty, fixture.FullName);
            testCase.SetPropertyValue(MSTest.TestAdapter.Extensions.TestCaseExtensions.ManagedTypeProperty, fixture.FullName);
            testCase.SetPropertyValue(MSTest.TestAdapter.Extensions.TestCaseExtensions.ManagedMethodProperty, "DummyTestMethod");
            _mockRunContext.Setup(value => value.RunSettings).Returns(_mockRunSettings.Object);
            _mockRunSettings.SetupGet(value => value.SettingsXml).Returns("<RunSettings><MSTest><DeploymentEnabled>false</DeploymentEnabled></MSTest></RunSettings>");
            List<ObjectModel.TestResult> results = [];
            _mockFrameworkHandle.Setup(value => value.RecordResult(It.IsAny<ObjectModel.TestResult>()))
                .Callback<ObjectModel.TestResult>(results.Add);

            await executor.RunTestsAsync(new[] { testCase }, _mockRunContext.Object, _mockFrameworkHandle.Object, null);
            executor.Cancel();

            results.Should().ContainSingle();
            results[0].TestCase.Should().BeSameAs(testCase);
            results[0].Outcome.Should().Be(TestOutcome.Passed, "nested diagnostic: {0}", results[0].ErrorMessage);
            _mockFrameworkHandle.Verify(value => value.RecordStart(testCase), Times.Once);
            _mockFrameworkHandle.Verify(value => value.RecordEnd(testCase, TestOutcome.Passed), Times.Once);
        }
        finally
        {
            MSTestSettings.Reset();
            PlatformServiceProvider.Instance = previous;
        }
    }
}
