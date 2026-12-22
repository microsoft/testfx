// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Discovery;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;
using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Adapter;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;

using Moq;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests;

public class MSTestDiscovererTests : TestContainer
{
    private readonly TestablePlatformServiceProvider _testablePlatformServiceProvider;

    private readonly Mock<IMessageLogger> _mockMessageLogger;
    private readonly Mock<ITestCaseDiscoverySink> _mockTestCaseDiscoverySink;
    private readonly Mock<IDiscoveryContext> _mockDiscoveryContext;
    private readonly Mock<IRunSettings> _mockRunSettings;
    private readonly Mock<ITestSourceHandler> _mockTestSourceHandler;
    private readonly MSTestDiscoverer _discoverer;

    public MSTestDiscovererTests()
    {
        _testablePlatformServiceProvider = new TestablePlatformServiceProvider();

        _mockMessageLogger = new Mock<IMessageLogger>();
        _mockTestCaseDiscoverySink = new Mock<ITestCaseDiscoverySink>();
        _mockDiscoveryContext = new Mock<IDiscoveryContext>();
        _mockRunSettings = new Mock<IRunSettings>();
        _mockTestSourceHandler = new();
        _discoverer = new MSTestDiscoverer(_mockTestSourceHandler.Object);

        _testablePlatformServiceProvider = new TestablePlatformServiceProvider();
        PlatformServiceProvider.Instance = _testablePlatformServiceProvider;
    }

    protected override void Dispose(bool disposing)
    {
        if (!IsDisposed)
        {
            base.Dispose(disposing);
            PlatformServiceProvider.Instance = null;
        }
    }

    public void MSTestDiscovererHasMSTestAdapterAsExecutorUri()
    {
        DefaultExecutorUriAttribute attribute = typeof(MSTestDiscoverer).GetCustomAttributes<DefaultExecutorUriAttribute>().First();
        attribute.Should().NotBeNull();
        attribute.ExecutorUri.Should().Be("executor://MSTestAdapter/v4");
    }

    public void MSTestDiscovererHasXapAsFileExtension()
    {
        IEnumerable<FileExtensionAttribute> attributes = typeof(MSTestDiscoverer).GetCustomAttributes<FileExtensionAttribute>();
        attributes.Should().NotBeNull();
        attributes.Count(attribute => attribute.FileExtension == ".xap").Should().Be(1);
    }

    public void MSTestDiscovererHasAppxAsFileExtension()
    {
        IEnumerable<FileExtensionAttribute> attributes = typeof(MSTestDiscoverer).GetCustomAttributes<FileExtensionAttribute>();
        attributes.Should().NotBeNull();
        attributes.Count(attribute => attribute.FileExtension == ".appx").Should().Be(1);
    }

    public void MSTestDiscovererHasDllAsFileExtension()
    {
        IEnumerable<FileExtensionAttribute> attributes = typeof(MSTestDiscoverer).GetCustomAttributes<FileExtensionAttribute>();
        attributes.Should().NotBeNull();
        attributes.Count(attribute => attribute.FileExtension == ".dll").Should().Be(1);
    }

    public void MSTestDiscovererHasExeAsFileExtension()
    {
        IEnumerable<FileExtensionAttribute> attributes = typeof(MSTestDiscoverer).GetCustomAttributes<FileExtensionAttribute>();
        object value = attributes.Should().NotBeNull();
        attributes.Count(attribute => attribute.FileExtension == ".exe").Should().Be(1);
    }

    public void DiscoverTestsShouldThrowIfSourcesIsNull()
    {
        Action action = () => _discoverer.DiscoverTests(null!, _mockDiscoveryContext.Object, _mockMessageLogger.Object, _mockTestCaseDiscoverySink.Object);
        action.Should().Throw<ArgumentNullException>();
    }

    public void DiscoverTestsShouldThrowIfDiscoverySinkIsNull()
    {
        Action action = () => _discoverer.DiscoverTests(new List<string>(), _mockDiscoveryContext.Object, _mockMessageLogger.Object, null!);
        action.Should().ThrowExactly<ArgumentNullException>().WithParameterName("discoverySink");
        Action bothMissing = () => _discoverer.DiscoverTests(null!, _mockDiscoveryContext.Object, _mockMessageLogger.Object, null!);
        bothMissing.Should().ThrowExactly<ArgumentNullException>().WithParameterName("discoverySink");
        _mockTestSourceHandler.VerifyNoOtherCalls();
    }

#if !WIN_UI && !WINDOWS_UWP
    public async Task DiscoveryOverloadsAwaitTelemetryWithoutPostingToTheCallerContext()
    {
        const string PlatformOptOut = "TESTINGPLATFORM_TELEMETRY_OPTOUT";
        const string CliOptOut = "DOTNET_CLI_TELEMETRY_OPTOUT";
        const string Source = "source.dll";
        string? previousPlatformOptOut = Environment.GetEnvironmentVariable(PlatformOptOut);
        string? previousCliOptOut = Environment.GetEnvironmentVariable(CliOptOut);
        MSTestTelemetryDataCollector? previousCollector = MSTestTelemetryDataCollector.Current;
        _mockTestSourceHandler.SetupGet(value => value.ValidSourceExtensions).Returns([".dll"]);
        _mockTestSourceHandler.Setup(value => value.GetTestSources(It.IsAny<IEnumerable<string>>())).Returns(Array.Empty<string>());
        _testablePlatformServiceProvider.MockFileOperations.Setup(value => value.GetFullFilePath(Source)).Returns(Source);
        _testablePlatformServiceProvider.MockFileOperations.Setup(value => value.DoesFileExist(Source)).Returns(true);

        try
        {
            Environment.SetEnvironmentVariable(PlatformOptOut, null);
            Environment.SetEnvironmentVariable(CliOptOut, null);
            MSTestTelemetryDataCollector.Current = null;
            await VerifyOverloadAsync(discoverer => discoverer.DiscoverTestsAsync(
                [Source], _mockDiscoveryContext.Object, _mockMessageLogger.Object, _mockTestCaseDiscoverySink.Object, configuration: null, isMTP: false));
            await VerifyOverloadAsync(discoverer => discoverer.DiscoverTestsAsync(
                [Source], _mockDiscoveryContext.Object, _mockMessageLogger.Object, Mock.Of<IUnitTestElementSink>(), configuration: null, isMTP: false));
        }
        finally
        {
            MSTestTelemetryDataCollector.Current = previousCollector;
            MSTestSettings.Reset();
            Environment.SetEnvironmentVariable(PlatformOptOut, previousPlatformOptOut);
            Environment.SetEnvironmentVariable(CliOptOut, previousCliOptOut);
        }

        async Task VerifyOverloadAsync(Func<MSTestDiscoverer, Task> invoke)
        {
            var telemetry = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            string? eventName = null;
            var discoverer = new MSTestDiscoverer(_mockTestSourceHandler.Object, (name, _) =>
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
                operation = invoke(discoverer);
                wasPending = !operation.IsCompleted;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousContext);
                telemetry.SetResult(true);
            }

            await operation;
            eventName.Should().Be("dotnet/testingplatform/mstest/discovery");
            wasPending.Should().BeTrue("the discoverer must await discovery telemetry");
            context.Invocations.Select(invocation => invocation.Method.Name).Should().NotContain(nameof(SynchronizationContext.Post));
        }
    }
#endif

    public void DiscoverTestsShouldThrowIfLoggerIsNull()
    {
        Action action = () => _discoverer.DiscoverTests(new List<string>(), _mockDiscoveryContext.Object, null!, _mockTestCaseDiscoverySink.Object);
        action.Should().Throw<ArgumentNullException>();
    }

    public void DiscoverTestsShouldThrowIfSourcesAreNotValid()
    {
        // Setup Mocks.
        _mockTestSourceHandler.Setup(tsv => tsv.ValidSourceExtensions)
            .Returns(new List<string> { });

        Action action = () => _discoverer.DiscoverTests(new List<string>(), _mockDiscoveryContext.Object, _mockMessageLogger.Object, _mockTestCaseDiscoverySink.Object);
        action.Should().Throw<NotSupportedException>();
    }

    public void DiscoverTestsShouldNotThrowIfDiscoveryContextIsNull()
    {
        string source = GetCurrentAssembly();

        _mockTestSourceHandler.Setup(tsv => tsv.ValidSourceExtensions)
            .Returns(new List<string> { ".dll" });
        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.GetFullFilePath(source))
            .Returns(source);
        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.DoesFileExist(source))
            .Returns(true);

        // This call should not throw a null reference exception.
        _discoverer.DiscoverTests(new List<string> { source }, null!, _mockMessageLogger.Object, _mockTestCaseDiscoverySink.Object);
    }

    public void DiscoverTestsShouldDiscoverTests()
    {
        string source = GetCurrentAssembly();

        // Setup mocks.
        _mockTestSourceHandler.Setup(tsv => tsv.ValidSourceExtensions)
            .Returns(new List<string> { ".dll" });
        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.GetFullFilePath(source))
            .Returns(source);
        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.DoesFileExist(source))
            .Returns(true);
        _mockTestSourceHandler.Setup(
            tsv => tsv.IsAssemblyReferenced(It.IsAny<AssemblyName>(), source)).Returns(true);
        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly(source))
            .Returns(Assembly.GetExecutingAssembly());
        _testablePlatformServiceProvider.MockTestSourceHost.Setup(
            ih => ih.CreateInstanceForType(It.IsAny<Type>(), It.IsAny<object[]>()))
            .Returns(new AssemblyEnumerator());

        _discoverer.DiscoverTests(new List<string> { source }, _mockDiscoveryContext.Object, _mockMessageLogger.Object, _mockTestCaseDiscoverySink.Object);

        // Assert.
        _mockTestCaseDiscoverySink.Verify(ds => ds.SendTestCase(It.IsAny<TestCase>()), Times.AtLeastOnce);
    }

    private static string GetCurrentAssembly()
        => Assembly.GetExecutingAssembly().Location.Replace(".exe", ".dll");

    public void DiscoveryShouldReportAndBailOutOnSettingsException()
    {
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
        _mockDiscoveryContext.Setup(dc => dc.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.Setup(rs => rs.SettingsXml).Returns(runSettingsXml);
        _mockTestSourceHandler.SetupGet(ts => ts.ValidSourceExtensions).Returns(new List<string> { ".dll" });

        string source = GetCurrentAssembly();
        _discoverer.DiscoverTests(new List<string> { source }, _mockDiscoveryContext.Object, _mockMessageLogger.Object, _mockTestCaseDiscoverySink.Object);

        // Assert.
        _mockTestCaseDiscoverySink.Verify(ds => ds.SendTestCase(It.IsAny<TestCase>()), Times.Never);
        _mockMessageLogger.Verify(fh => fh.SendMessage(TestMessageLevel.Error, "Invalid value 'Pond' specified for 'Scope'. Supported scopes are ClassLevel, MethodLevel."), Times.Once);
    }

    public void AreValidSourcesShouldThrowIfPlatformsValidSourceExtensionsIsNull()
    {
        _mockTestSourceHandler.SetupGet(ts => ts.ValidSourceExtensions).Returns((List<string>)null!);
        var sources = new List<string> { "dummy" };
        Action action = () => MSTestDiscovererHelpers.AreValidSources(sources, _mockTestSourceHandler.Object);
        action.Should().Throw<ArgumentNullException>();
    }

    public void AreValidSourcesShouldReturnFalseIfValidSourceExtensionsIsEmpty()
    {
        _mockTestSourceHandler.SetupGet(ts => ts.ValidSourceExtensions).Returns(new List<string> { });
        MSTestDiscovererHelpers.AreValidSources(new List<string> { "dummy.te" }, _mockTestSourceHandler.Object).Should().BeFalse();
    }

    public void AreValidSourcesShouldReturnTrueForValidSourceExtensions()
    {
        _mockTestSourceHandler.SetupGet(ts => ts.ValidSourceExtensions).Returns(new List<string> { ".te" });
        MSTestDiscovererHelpers.AreValidSources(new List<string> { "dummy.te" }, _mockTestSourceHandler.Object).Should().BeTrue();
    }

    public void AreValidSourcesShouldReturnFalseForInvalidSourceExtensions()
    {
        _mockTestSourceHandler.SetupGet(ts => ts.ValidSourceExtensions).Returns(new List<string> { ".nte", ".tep" });
        MSTestDiscovererHelpers.AreValidSources(new List<string> { "dummy.te" }, _mockTestSourceHandler.Object).Should().BeFalse();
    }

    public void GetSettingsExceptionMessageShouldReturnPlainMessageWhenThereIsNoInnerException()
    {
        var ex = new AdapterSettingsException("Invalid value 'Pond' specified for 'Scope'.");

        MSTestDiscovererHelpers.GetSettingsExceptionMessage(ex).Should().Be("Invalid value 'Pond' specified for 'Scope'.");
    }

    public void GetSettingsExceptionMessageShouldIncludeMalformedXmlDetailsFromPopulateSettings()
    {
        Action act = () => MSTestSettings.PopulateSettings("<RunSettings><MSTest>", null, null);
        AdapterSettingsException ex = act.Should().Throw<AdapterSettingsException>().Which;

        string message = MSTestDiscovererHelpers.GetSettingsExceptionMessage(ex);

        ex.InnerException.Should().BeOfType<XmlException>();
        message.Should().Contain(ex.Message);
        message.Should().Contain(nameof(XmlException));
        message.Should().Contain(ex.InnerException.Message);
    }

    public void AdapterSettingsExceptionShouldSetInnerExceptionWhenProvided()
    {
        var innerException = new FormatException("bad format");
        var ex = new AdapterSettingsException("outer message", innerException);

        ex.Message.Should().Be("outer message");
        ex.InnerException.Should().BeSameAs(innerException);
    }

    [TestClass]
    public class DummyClass
    {
        [TestMethod]
        public void DummyTestMethod()
        {
            // This is a dummy test method to ensure that the MSTestDiscoverer can discover tests.
            // It does not perform any assertions or operations.
        }
    }

    public async Task NeutralDiscoveryRejectsNullSinkAndBoundaryArguments()
    {
        Func<Task> missingSink = () => _discoverer.DiscoverTestsAsync(
            ["source.dll"], _mockDiscoveryContext.Object, _mockMessageLogger.Object, (IUnitTestElementSink)null!, null, true);
        Func<Task> missingSources = () => _discoverer.DiscoverTestsAsync(
            null!, _mockDiscoveryContext.Object, _mockMessageLogger.Object, Mock.Of<IUnitTestElementSink>(), null, true);
        Func<Task> missingLogger = () => _discoverer.DiscoverTestsAsync(
            ["source.dll"], _mockDiscoveryContext.Object, null!, Mock.Of<IUnitTestElementSink>(), null, true);
        Action syncMissingSink = () => _discoverer.DiscoverTests(
            ["source.dll"], _mockDiscoveryContext.Object, _mockMessageLogger.Object, null!);

        (await missingSink.Should().ThrowExactlyAsync<ArgumentNullException>()).WithParameterName("elementSink");
        (await missingSources.Should().ThrowExactlyAsync<ArgumentNullException>()).WithParameterName("sources");
        (await missingLogger.Should().ThrowExactlyAsync<ArgumentNullException>()).WithParameterName("logger");
        syncMissingSink.Should().ThrowExactly<ArgumentNullException>().WithParameterName("discoverySink");
    }

    public async Task NeutralDiscoveryStopsBeforePublishingWhenSettingsAreInvalid()
    {
        const string Settings = "<RunSettings><MSTest><Parallelize><Scope>Pond</Scope></Parallelize></MSTest></RunSettings>";
        _mockTestSourceHandler.SetupGet(value => value.ValidSourceExtensions).Returns([".dll"]);
        _mockDiscoveryContext.SetupGet(value => value.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.SetupGet(value => value.SettingsXml).Returns(Settings);
        var sink = new Mock<IUnitTestElementSink>(MockBehavior.Strict);
        var discoverer = new MSTestDiscoverer(_mockTestSourceHandler.Object, (_, _) => Task.CompletedTask);

        await discoverer.DiscoverTestsAsync(["source.dll"], _mockDiscoveryContext.Object, _mockMessageLogger.Object, sink.Object, null, true);

        sink.VerifyNoOtherCalls();
        _mockMessageLogger.Verify(
            value => value.SendMessage(
            TestMessageLevel.Error,
            "Invalid value 'Pond' specified for 'Scope'. Supported scopes are ClassLevel, MethodLevel."), Times.Once);
        _mockTestSourceHandler.Verify(value => value.GetTestSources(It.IsAny<IEnumerable<string>>()), Times.Never);
    }
}
