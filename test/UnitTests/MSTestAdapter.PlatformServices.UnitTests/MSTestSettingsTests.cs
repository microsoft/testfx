// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Resources;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Adapter;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;

using Moq;

using TestFramework.ForTestingMSTest;

using ExecutionScope = Microsoft.VisualStudio.TestTools.UnitTesting.ExecutionScope;
using FixtureKind = Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers.FixtureKind;
using TimeoutInfo = Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution.TimeoutInfo;
#pragma warning disable CS0618 // Type or member is obsolete

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests;

public class MSTestSettingsTests : TestContainer
{
    private readonly TestablePlatformServiceProvider _testablePlatformServiceProvider;
    private readonly Mock<IDiscoveryContext> _mockDiscoveryContext;
    private readonly Mock<IRunSettings> _mockRunSettings;
    private readonly Mock<IMessageLogger> _mockMessageLogger;

    public MSTestSettingsTests()
    {
        _testablePlatformServiceProvider = new TestablePlatformServiceProvider();
        _mockDiscoveryContext = new Mock<IDiscoveryContext>();
        _mockRunSettings = new Mock<IRunSettings>();
        _mockMessageLogger = new Mock<IMessageLogger>();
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

    #region Property validation.

    public void MapInconclusiveToFailedIsByDefaultFalseWhenNotSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.MapInconclusiveToFailed.Should().BeFalse();
    }

    public void MapNotRunnableToFailedIsByDefaultTrueWhenNotSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.MapNotRunnableToFailed.Should().BeTrue();
    }

    public void MapInconclusiveToFailedShouldBeConsumedFromRunSettingsWhenSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <MapInconclusiveToFailed>True</MapInconclusiveToFailed>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.MapInconclusiveToFailed.Should().BeTrue();
    }

    public void RunSettings_WithInvalidValues_GettingAWarningForEachInvalidSetting()
    {
        string runSettingsXml =
            """
            <RunSettings>
                <MSTestV2>
                    <CooperativeCancellationTimeout>3</CooperativeCancellationTimeout>
                    <TestCleanupTimeout>timeout</TestCleanupTimeout>
                    <TestInitializeTimeout>timeout</TestInitializeTimeout>
                    <ClassCleanupTimeout>timeout</ClassCleanupTimeout>
                    <ClassInitializeTimeout>timeout</ClassInitializeTimeout>
                    <AssemblyInitializeTimeout>timeout</AssemblyInitializeTimeout>
                    <ConsiderEmptyDataSourceAsInconclusive>3</ConsiderEmptyDataSourceAsInconclusive>
                    <AssemblyCleanupTimeout>timeout</AssemblyCleanupTimeout>
                    <CaptureTraceOutput>3</CaptureTraceOutput>
                    <MapInconclusiveToFailed>3</MapInconclusiveToFailed>
                    <MapNotRunnableToFailed>3</MapNotRunnableToFailed>
                    <TreatDiscoveryWarningsAsErrors>3</TreatDiscoveryWarningsAsErrors>
                    <TestTimeout>timeout</TestTimeout>
               </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger());

        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, It.IsAny<string>()), Times.Exactly(13));
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '3' for runsettings entry 'CooperativeCancellationTimeout', setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'TestCleanupTimeout'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'ClassCleanupTimeout'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'AssemblyCleanupTimeout'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '3' for runsettings entry 'CaptureTraceOutput', setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '3' for runsettings entry 'MapNotRunnableToFailed', setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'TestInitializeTimeout'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'ClassInitializeTimeout'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'AssemblyInitializeTimeout'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'TestTimeout'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '3' for runsettings entry 'TreatDiscoveryWarningsAsErrors', setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '3' for runsettings entry 'MapInconclusiveToFailed', setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '3' for runsettings entry 'ConsiderEmptyDataSourceAsInconclusive', setting will be ignored."), Times.Once);
    }

    public void RunSettings_WithZeroTimeout_GettingAWarningAndTimeoutIsNotSet()
    {
        // "0" parses as an integer but is rejected by the strictly-positive guard (issue #9403).
        string runSettingsXml =
            """
            <RunSettings>
                <MSTestV2>
                    <TestTimeout>0</TestTimeout>
               </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.TestTimeout.Should().Be(0);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '0' for runsettings entry 'TestTimeout'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
    }

    public void MapNotRunnableToFailedShouldBeConsumedFromRunSettingsWhenSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <MapNotRunnableToFailed>True</MapNotRunnableToFailed>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.MapNotRunnableToFailed.Should().BeTrue();
    }

    public void CaptureDebugTracesShouldBeTrueByDefault()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.CaptureDebugTraces.Should().BeTrue();
    }

    public void CaptureAssertionFailureDiagnosticsShouldBeFalseByDefault()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.CaptureAssertionFailureDiagnostics.Should().BeFalse();
    }

    public void CaptureAssertionFailureDiagnosticsShouldBeConsumedFromRunSettingsWhenSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <CaptureAssertionFailureDiagnostics>true</CaptureAssertionFailureDiagnostics>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.CaptureAssertionFailureDiagnostics.Should().BeTrue();
    }

    public void PreloadReferencedAssembliesShouldBeFalseByDefault()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.PreloadReferencedAssemblies.Should().BeFalse();
    }

    public void PreloadReferencedAssembliesShouldBeConsumedFromRunSettingsWhenSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <PreloadReferencedAssemblies>true</PreloadReferencedAssemblies>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.PreloadReferencedAssemblies.Should().BeTrue();
    }

    public void PreloadReferencedAssembliesShouldWarnAndStayDisabledForInvalidRunSettingsValue()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <PreloadReferencedAssemblies>3</PreloadReferencedAssemblies>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.PreloadReferencedAssemblies.Should().BeFalse();
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '3' for runsettings entry 'PreloadReferencedAssemblies', setting will be ignored."), Times.Once);
    }

    public void PreloadReferencedAssembliesShouldBeConsumedFromConfigWhenSpecified()
    {
        var configDictionary = new Dictionary<string, string>
        {
            { "mstest:execution:preloadReferencedAssemblies", "true" },
        };

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
                  .Returns((string key) => configDictionary.TryGetValue(key, out string? value) ? value : null);

        var settings = new MSTestSettings();
        MSTestSettings.SetSettingsFromConfig(mockConfig.Object, _mockMessageLogger.Object.ToAdapterMessageLogger(), settings);

        settings.PreloadReferencedAssemblies.Should().BeTrue();
    }

    public void CaptureDebugTracesShouldBeConsumedFromRunSettingsWhenSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                  <CaptureTraceOutput>False</CaptureTraceOutput>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.CaptureDebugTraces.Should().BeFalse();
    }

    public void OutputCaptureModeShouldDefaultToResult()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.OutputCaptureMode.Should().Be(TestOutputCaptureMode.Result);
        adapterSettings.CaptureDebugTraces.Should().BeTrue();
    }

    public void OutputCaptureModeShouldMapLegacyBooleanTrueToResult()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                  <CaptureTraceOutput>True</CaptureTraceOutput>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.OutputCaptureMode.Should().Be(TestOutputCaptureMode.Result);
        adapterSettings.CaptureDebugTraces.Should().BeTrue();
    }

    public void OutputCaptureModeShouldMapLegacyBooleanFalseToNone()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                  <CaptureTraceOutput>False</CaptureTraceOutput>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.OutputCaptureMode.Should().Be(TestOutputCaptureMode.None);
        adapterSettings.CaptureDebugTraces.Should().BeFalse();
    }

    public void OutputCaptureModeShouldBeConsumedFromRunSettingsWhenSpecifiedAsEnum()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                  <CaptureTraceOutput>Live</CaptureTraceOutput>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.OutputCaptureMode.Should().Be(TestOutputCaptureMode.Live);
        adapterSettings.CaptureDebugTraces.Should().BeTrue();
    }

    public void OutputCaptureModeShouldRejectNumericValueAndKeepDefault()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                  <CaptureTraceOutput>2</CaptureTraceOutput>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        // Numeric input must not be treated as an enum ordinal (2 -> Live); it is rejected and the default is kept.
        adapterSettings.OutputCaptureMode.Should().Be(TestOutputCaptureMode.Result);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '2' for runsettings entry 'CaptureTraceOutput', setting will be ignored."), Times.Once);
    }

    public void TestTimeoutShouldBeConsumedFromRunSettingsWhenSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                  <TestTimeout>4000</TestTimeout>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.TestTimeout.Should().Be(4000);
    }

    public void TestTimeoutShouldBeSetToZeroIfNotSpecifiedInRunSettings()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.TestTimeout.Should().Be(0);
    }

    public void TreatDiscoveryWarningsAsErrorsShouldBeTrueByDefault()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.TreatDiscoveryWarningsAsErrors.Should().BeTrue();
    }

    public void TreatDiscoveryWarningsAsErrorsShouldBeConsumedFromRunSettingsWhenSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <TreatDiscoveryWarningsAsErrors>True</TreatDiscoveryWarningsAsErrors>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.TreatDiscoveryWarningsAsErrors.Should().BeTrue();
    }

    public void ParallelizationSettingsShouldNotBeSetByDefault()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.ParallelizationWorkers.HasValue.Should().BeFalse();
        adapterSettings.ParallelizationScope.HasValue.Should().BeFalse();
    }

    public void RandomizeTestOrderShouldBeFalseByDefault()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.RandomizeTestOrder.Should().BeFalse();
        adapterSettings.RandomTestOrderSeed.Should().BeNull();
    }

    public void RandomizeTestOrderShouldBeConsumedFromRunSettingsWhenSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <RandomizeTestOrder>True</RandomizeTestOrder>
                <RandomTestOrderSeed>42</RandomTestOrderSeed>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.RandomizeTestOrder.Should().BeTrue();
        adapterSettings.RandomTestOrderSeed.Should().Be(42);
    }

    public void RandomTestOrderSeedShouldAcceptNegativeValues()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <RandomTestOrderSeed>-7</RandomTestOrderSeed>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.RandomTestOrderSeed.Should().Be(-7);
    }

    public void RandomizeTestOrderShouldWarnWhenValueIsInvalid()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <RandomizeTestOrder>notabool</RandomizeTestOrder>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.RandomizeTestOrder.Should().BeFalse();
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'notabool' for runsettings entry 'RandomizeTestOrder', setting will be ignored."), Times.Once);
    }

    public void RandomTestOrderSeedShouldWarnWhenValueIsInvalid()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <RandomTestOrderSeed>notanint</RandomTestOrderSeed>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.RandomTestOrderSeed.Should().BeNull();
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'notanint' for runsettings entry 'RandomTestOrderSeed', setting will be ignored."), Times.Once);
    }

    public void PopulateSettingsShouldWarnWhenRandomizeTestOrderAndOrderTestsByNameInClassAreBothEnabled()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <RandomizeTestOrder>True</RandomizeTestOrder>
                <OrderTestsByNameInClass>True</OrderTestsByNameInClass>
              </MSTestV2>
            </RunSettings>
            """;

        _mockDiscoveryContext.Setup(dc => dc.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.Setup(rs => rs.SettingsXml).Returns(runSettingsXml);
        MSTestSettings.PopulateSettings(_mockDiscoveryContext.Object.RunSettings?.SettingsXml, _mockMessageLogger.Object.ToAdapterMessageLogger(), null);

        MSTestSettings.CurrentSettings.RandomizeTestOrder.Should().BeTrue();
        MSTestSettings.CurrentSettings.OrderTestsByNameInClass.Should().BeTrue();
        _mockMessageLogger.Verify(
            lm => lm.SendMessage(
                TestMessageLevel.Warning,
                "Both 'RandomizeTestOrder' and 'OrderTestsByNameInClass' are set. 'OrderTestsByNameInClass' will be ignored."),
            Times.Once);
    }

    public void PopulateSettingsShouldNotWarnWhenOnlyRandomizeTestOrderIsEnabled()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <RandomizeTestOrder>True</RandomizeTestOrder>
              </MSTestV2>
            </RunSettings>
            """;

        _mockDiscoveryContext.Setup(dc => dc.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.Setup(rs => rs.SettingsXml).Returns(runSettingsXml);
        MSTestSettings.PopulateSettings(_mockDiscoveryContext.Object.RunSettings?.SettingsXml, _mockMessageLogger.Object.ToAdapterMessageLogger(), null);

        MSTestSettings.CurrentSettings.RandomizeTestOrder.Should().BeTrue();
        MSTestSettings.CurrentSettings.OrderTestsByNameInClass.Should().BeFalse();
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, It.IsAny<string>()), Times.Never);
    }

    public void GetSettingsShouldThrowIfParallelizationWorkersIsNotInt()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize>
                  <Workers>GoneFishing</Workers>
                </Parallelize>
              </MSTestV2>
            </RunSettings>
            """;

        Action act = () => MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger());
        AdapterSettingsException exception = act.Should().Throw<AdapterSettingsException>().Which;

        exception.Message.Should().Contain("Invalid value 'GoneFishing' specified for 'Workers'. The value should be a non-negative integer or 'auto'.");
    }

    public void GetSettingsShouldThrowIfParallelizationWorkersIsNegative()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize>
                  <Workers>-1</Workers>
                </Parallelize>
              </MSTestV2>
            </RunSettings>
            """;

        Action act = () => MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger());
        AdapterSettingsException exception = act.Should().Throw<AdapterSettingsException>().Which;
        exception.Message.Should().Contain("Invalid value '-1' specified for 'Workers'. The value should be a non-negative integer or 'auto'.");
    }

    public void ParallelizationWorkersShouldBeConsumedFromRunSettingsWhenSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize>
                  <Workers>2</Workers>
                </Parallelize>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.ParallelizationWorkers.Should().Be(2);
    }

    public void ParallelizationWorkersShouldBeSetToProcessorCountWhenSetToZero()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize>
                  <Workers>0</Workers>
                </Parallelize>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.ParallelizationWorkers.Should().Be(Environment.ProcessorCount);
        adapterSettings.AdaptiveParallelizationWorkers.Should().BeFalse("0 keeps meaning a fixed processor-count pool");
    }

    public void ParallelizationWorkersShouldEnableAdaptiveModeWhenSetToAuto()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize>
                  <Workers> Auto </Workers>
                  <Scope>MethodLevel</Scope>
                </Parallelize>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.AdaptiveParallelizationWorkers.Should().BeTrue();
        adapterSettings.ParallelizationWorkers.Should().Be(Environment.ProcessorCount);
        adapterSettings.ParallelizationScope.Should().Be(ExecutionScope.MethodLevel);
    }

    public void ParallelizationWorkersShouldNotEnableAdaptiveModeForFixedCounts()
    {
        foreach (string workers in new[] { "1", "4", "127" })
        {
            string runSettingsXml =
                $"""
                <RunSettings>
                  <MSTestV2>
                    <Parallelize>
                      <Workers>{workers}</Workers>
                    </Parallelize>
                  </MSTestV2>
                </RunSettings>
                """;

            MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

            adapterSettings.AdaptiveParallelizationWorkers.Should().BeFalse(workers);
            adapterSettings.ParallelizationWorkers.Should().Be(int.Parse(workers, CultureInfo.InvariantCulture), workers);
        }
    }

    public void GetSettingsShouldThrowIfParallelizationWorkersIsAnUnknownWord()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize>
                  <Workers>automatic</Workers>
                </Parallelize>
              </MSTestV2>
            </RunSettings>
            """;

        Action act = () => MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger());
        act.Should().Throw<AdapterSettingsException>().Which.Message.Should().Contain("Invalid value 'automatic' specified for 'Workers'.");
    }

    public void ParallelizationSettingsShouldBeSetToDefaultsWhenNotSet()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize>
                </Parallelize>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.ParallelizationWorkers.Should().Be(Environment.ProcessorCount);
        adapterSettings.ParallelizationScope.Should().Be(ExecutionScope.ClassLevel);
        adapterSettings.AdaptiveParallelizationWorkers.Should().BeFalse("adaptive parallelism is opt-in");
    }

    public void ParallelizationSettingsShouldBeSetToDefaultsOnAnEmptyParalleizeSetting()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize/>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.ParallelizationWorkers.Should().Be(Environment.ProcessorCount);
        adapterSettings.ParallelizationScope.Should().Be(ExecutionScope.ClassLevel);
    }

    public void ParallelizationSettingsShouldBeConsumedFromRunSettingsWhenSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize>
                  <Workers>127</Workers>
                  <Scope>MethodLevel</Scope>
                </Parallelize>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.ParallelizationWorkers.Should().Be(127);
        adapterSettings.ParallelizationScope.Should().Be(ExecutionScope.MethodLevel);
    }

    public void GetSettingsShouldThrowIfParallelizationScopeIsNotValid()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize>
                  <Scope>JustParallelizeWillYou</Scope>
                </Parallelize>
              </MSTestV2>
            </RunSettings>
            """;

        Action act = () => MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger());
        AdapterSettingsException exception = act.Should().Throw<AdapterSettingsException>().Which;
        exception.Message.Should().Contain("Invalid value 'JustParallelizeWillYou' specified for 'Scope'. Supported scopes are ClassLevel, MethodLevel.");
    }

    public void ParallelizationScopeShouldBeConsumedFromRunSettingsWhenSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize>
                  <Scope>MethodLevel</Scope>
                </Parallelize>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.ParallelizationScope.Should().Be(ExecutionScope.MethodLevel);
    }

    public void GetSettingsShouldThrowWhenParallelizeHasInvalidElements()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize>
                  <Hola>Hi</Hola>
                </Parallelize>
              </MSTestV2>
            </RunSettings>
            """;

        Action act = () => MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger());
        AdapterSettingsException exception = act.Should().Throw<AdapterSettingsException>().Which;
        exception.Message.Should().Contain("MSTestAdapter encountered an unexpected element 'Hola' in its settings 'Parallelize'. Remove this element and try again.");
    }

    public void GetSettingsShouldBeAbleToReadAfterParallelizationSettings()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize>
                </Parallelize>
                <TestTimeout>12</TestTimeout>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.TestTimeout.Should().Be(12);
    }

    public void GetSettingsShouldBeAbleToReadAfterParallelizationSettingsWithData()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize>
                  <Workers>127</Workers>
                  <Scope>MethodLevel</Scope>
                </Parallelize>
                <TestTimeout>12</TestTimeout>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.TestTimeout.Should().Be(12);
        adapterSettings.ParallelizationWorkers.Should().Be(127);
        adapterSettings.ParallelizationScope.Should().Be(ExecutionScope.MethodLevel);
    }

    public void GetSettingsShouldBeAbleToReadAfterParallelizationSettingsOnEmptyParallelizationNode()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <Parallelize/>
                <TestTimeout>12</TestTimeout>
              </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.TestTimeout.Should().Be(12);
    }

    public void DisableParallelizationShouldBeFalseByDefault()
    {
        string runSettingsXml =
            """
            <RunSettings>
            </RunSettings>
            """;

        _mockDiscoveryContext.Setup(dc => dc.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.Setup(rs => rs.SettingsXml).Returns(runSettingsXml);
        MSTestSettings.PopulateSettings(_mockDiscoveryContext.Object.RunSettings?.SettingsXml, _mockMessageLogger.Object.ToAdapterMessageLogger(), null);

        MSTestSettings.CurrentSettings.DisableParallelization.Should().BeFalse();
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, It.IsAny<string>()), Times.Never);
    }

    public void DisableParallelizationShouldBeConsumedFromRunSettingsWhenSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <RunConfiguration>
                <DisableParallelization>True</DisableParallelization>
              </RunConfiguration>
            </RunSettings>
            """;

        _mockDiscoveryContext.Setup(dc => dc.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.Setup(rs => rs.SettingsXml).Returns(runSettingsXml);
        MSTestSettings.PopulateSettings(_mockDiscoveryContext.Object.RunSettings?.SettingsXml, _mockMessageLogger.Object.ToAdapterMessageLogger(), null);

        MSTestSettings.CurrentSettings.DisableParallelization.Should().BeTrue();
    }

    public void DisableParallelization_WithInvalidValue_GettingAWarning()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <RunConfiguration>
                <DisableParallelization>3</DisableParallelization>
              </RunConfiguration>
            </RunSettings>
            """;

        _mockDiscoveryContext.Setup(dc => dc.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.Setup(rs => rs.SettingsXml).Returns(runSettingsXml);
        MSTestSettings.PopulateSettings(_mockDiscoveryContext.Object.RunSettings?.SettingsXml, _mockMessageLogger.Object.ToAdapterMessageLogger(), null);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '3' for runsettings entry 'DisableParallelization', setting will be ignored."), Times.Once);
    }

    #endregion

    #region GetSettings Tests

    public void GetSettingsShouldProbePlatformSpecificSettingsAlso()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTest>
                 <DummyPlatformSpecificSetting>True</DummyPlatformSpecificSetting>
              </MSTest>
            </RunSettings>
            """;

        _testablePlatformServiceProvider.MockSettingsProvider.Setup(sp => sp.Load(It.IsAny<XmlReader>()))
            .Callback((XmlReader actualReader) =>
            {
                actualReader.Read();
                actualReader.ReadInnerXml();
            });

        MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger());
        _testablePlatformServiceProvider.MockSettingsProvider.Verify(sp => sp.Load(It.IsAny<XmlReader>()), Times.Once);
    }

    public void GetSettingsShouldOnlyPassTheElementSubTreeToPlatformService()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTest>
                <MapInconclusiveToFailed>True</MapInconclusiveToFailed>
                <DummyPlatformSpecificSetting>True</DummyPlatformSpecificSetting>
              </MSTest>
            </RunSettings>
            """;

        string expectedRunSettingXml = "<DummyPlatformSpecificSetting>True</DummyPlatformSpecificSetting>";
        string? observedXml = null;

        _testablePlatformServiceProvider.MockSettingsProvider.Setup(sp => sp.Load(It.IsAny<XmlReader>()))
            .Callback((XmlReader actualReader) =>
            {
                actualReader.Read();
                observedXml = actualReader.ReadOuterXml();
            });

        MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger());
        (expectedRunSettingXml == observedXml).Should().BeTrue();
    }

    public void GetSettingsShouldBeAbleToReadSettingsAfterThePlatformServiceReadsItsSettings()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTest>
                <MapInconclusiveToFailed>True</MapInconclusiveToFailed>
                <MapNotRunnableToFailed>True</MapNotRunnableToFailed>
                <DummyPlatformSpecificSetting>True</DummyPlatformSpecificSetting>
                <TestTimeout>12</TestTimeout>
              </MSTest>
            </RunSettings>
            """;

        bool dummyPlatformSpecificSetting = false;

        _testablePlatformServiceProvider.MockSettingsProvider.Setup(sp => sp.Load(It.IsAny<XmlReader>()))
            .Callback((XmlReader reader) =>
            {
                reader.Read();
                while (reader.NodeType == XmlNodeType.Element)
                {
                    string elementName = reader.Name.ToUpperInvariant();
                    switch (elementName)
                    {
                        case "DUMMYPLATFORMSPECIFICSETTING":
                            {
                                if (bool.TryParse(reader.ReadInnerXml(), out bool result))
                                {
                                    dummyPlatformSpecificSetting = result;
                                }
                            }

                            break;
                        default:
                            {
                                reader.Skip();
                                break;
                            }
                    }
                }
            });

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        // Assert.
        dummyPlatformSpecificSetting.Should().BeTrue();
        adapterSettings.MapInconclusiveToFailed.Should().BeTrue();
        adapterSettings.MapNotRunnableToFailed.Should().BeTrue();
        adapterSettings.TestTimeout.Should().Be(12);
    }

    public void GetSettingsShouldBeAbleToReadSettingsIfThePlatformServiceDoesNotUnderstandASetting()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTest>
                <MapInconclusiveToFailed>True</MapInconclusiveToFailed>
                <MapNotRunnableToFailed>True</MapNotRunnableToFailed>
                <UnReadableSetting>foobar</UnReadableSetting>
                <DummyPlatformSpecificSetting>True</DummyPlatformSpecificSetting>
                <TestTimeout>12</TestTimeout>
              </MSTest>
            </RunSettings>
            """;

        bool dummyPlatformSpecificSetting = false;

        _testablePlatformServiceProvider.MockSettingsProvider.Setup(sp => sp.Load(It.IsAny<XmlReader>()))
            .Callback((XmlReader reader) =>
            {
                reader.Read();
                while (reader.NodeType == XmlNodeType.Element)
                {
                    string elementName = reader.Name.ToUpperInvariant();
                    switch (elementName)
                    {
                        case "DUMMYPLATFORMSPECIFICSETTING":
                            {
                                if (bool.TryParse(reader.ReadInnerXml(), out bool result))
                                {
                                    dummyPlatformSpecificSetting = result;
                                }
                            }

                            break;
                        default:
                            {
                                reader.Skip();
                                break;
                            }
                    }
                }
            });

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        // Assert.
        dummyPlatformSpecificSetting.Should().BeTrue();
        adapterSettings.MapInconclusiveToFailed.Should().BeTrue();
        adapterSettings.MapNotRunnableToFailed.Should().BeTrue();
        adapterSettings.TestTimeout.Should().Be(12);
    }

    public void GetSettingsShouldOnlyReadTheAdapterSection()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTest>
                <MapInconclusiveToFailed>True</MapInconclusiveToFailed>
                <DummyPlatformSpecificSetting>True</DummyPlatformSpecificSetting>
              </MSTest>
              <BadElement>Bad</BadElement>
            </RunSettings>
            """;

        bool outOfScopeCall = false;

        _testablePlatformServiceProvider.MockSettingsProvider.Setup(sp => sp.Load(It.IsAny<XmlReader>()))
            .Callback((XmlReader reader) =>
            {
                reader.Read();
                while (reader.NodeType == XmlNodeType.Element)
                {
                    string elementName = reader.Name.ToUpperInvariant();
                    switch (elementName)
                    {
                        case "BADELEMENT":
                            {
                                reader.ReadInnerXml();
                                outOfScopeCall = true;
                            }

                            break;
                        default:
                            {
                                reader.Skip();
                                break;
                            }
                    }
                }
            });

        MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger());

        // Assert.
        outOfScopeCall.Should().BeFalse();
    }

    public void GetSettingsShouldWorkIfThereAreCommentsInTheXML()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <!-- MSTest runsettings -->
              <MSTest>
                <!-- Map inconclusive -->
                <MapInconclusiveToFailed>True</MapInconclusiveToFailed>
                <MapNotRunnableToFailed>True</MapNotRunnableToFailed>
                <DummyPlatformSpecificSetting>True</DummyPlatformSpecificSetting>
              </MSTest>
              <BadElement>Bad</BadElement>
            </RunSettings>
            """;

        bool dummyPlatformSpecificSetting = false;

        _testablePlatformServiceProvider.MockSettingsProvider.Setup(sp => sp.Load(It.IsAny<XmlReader>()))
            .Callback((XmlReader reader) =>
            {
                reader.Read();
                while (reader.NodeType == XmlNodeType.Element)
                {
                    string elementName = reader.Name.ToUpperInvariant();
                    switch (elementName)
                    {
                        case "DUMMYPLATFORMSPECIFICSETTING":
                            {
                                if (bool.TryParse(reader.ReadInnerXml(), out bool result))
                                {
                                    dummyPlatformSpecificSetting = result;
                                }
                            }

                            break;
                        default:
                            {
                                reader.Skip();
                                break;
                            }
                    }
                }
            });

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        // Assert.
        dummyPlatformSpecificSetting.Should().BeTrue();
        adapterSettings.MapInconclusiveToFailed.Should().BeTrue();
        adapterSettings.MapNotRunnableToFailed.Should().BeTrue();
    }

    #endregion

    #region CurrentSettings tests

    public void CurrentSettingShouldReturnDefaultSettingsIfNotSet()
    {
        MSTestSettings.Reset();
        MSTestSettings adapterSettings = MSTestSettings.CurrentSettings;

        adapterSettings.Should().NotBeNull();

        // Validating the default value of a random setting.
        adapterSettings.MapInconclusiveToFailed.Should().BeFalse();
    }

    public void CurrentSettingShouldReturnCachedLoadedSettings()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTest>
                 <TestTimeout>12</TestTimeout>
              </MSTest>
            </RunSettings>
            """;

        _mockDiscoveryContext.Setup(dc => dc.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.Setup(rs => rs.SettingsXml).Returns(runSettingsXml);
        MSTestSettings.PopulateSettings(_mockDiscoveryContext.Object.RunSettings?.SettingsXml, _mockMessageLogger.Object.ToAdapterMessageLogger(), null);

        MSTestSettings adapterSettings = MSTestSettings.CurrentSettings;
        MSTestSettings adapterSettings2 = MSTestSettings.CurrentSettings;

        adapterSettings.Should().NotBeNull();
        adapterSettings.TestTimeout.Should().Be(12);

        (adapterSettings == adapterSettings2).Should().BeTrue();
    }

    #endregion

    #region PopulateSettings tests.

    public void PopulateSettingsShouldFillInSettingsFromSettingsObject()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTest>
                <CaptureTraceOutput>False</CaptureTraceOutput>
                <MapInconclusiveToFailed>True</MapInconclusiveToFailed>
                <MapNotRunnableToFailed>True</MapNotRunnableToFailed>
                <TestTimeout>12</TestTimeout>
              </MSTest>
            </RunSettings>
            """;

        var settings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger());
        settings.Should().NotBeNull();
        MSTestSettings.PopulateSettings(settings);

        MSTestSettings.CurrentSettings.CaptureDebugTraces.Should().BeFalse();
        MSTestSettings.CurrentSettings.MapInconclusiveToFailed.Should().BeTrue();
        MSTestSettings.CurrentSettings.MapNotRunnableToFailed.Should().BeTrue();
        MSTestSettings.CurrentSettings.TestTimeout.Should().Be(12);
    }

    public void PopulateSettingsShouldInitializeDefaultAdapterSettingsWhenDiscoveryContextIsNull()
    {
        MSTestSettings.PopulateSettings(null, _mockMessageLogger.Object.ToAdapterMessageLogger(), null);

        MSTestSettings adapterSettings = MSTestSettings.CurrentSettings;
        adapterSettings.CaptureDebugTraces.Should().BeTrue();
        adapterSettings.MapInconclusiveToFailed.Should().BeFalse();
        adapterSettings.MapNotRunnableToFailed.Should().BeTrue();
        adapterSettings.TreatDiscoveryWarningsAsErrors.Should().BeTrue();
    }

    public void PopulateSettingsShouldInitializeDefaultSettingsWhenRunSettingsIsNull()
    {
        MSTestSettings.PopulateSettings(_mockDiscoveryContext.Object.RunSettings?.SettingsXml, _mockMessageLogger.Object.ToAdapterMessageLogger(), null);

        MSTestSettings adapterSettings = MSTestSettings.CurrentSettings;
        adapterSettings.CaptureDebugTraces.Should().BeTrue();
        adapterSettings.MapInconclusiveToFailed.Should().BeFalse();
        adapterSettings.MapNotRunnableToFailed.Should().BeTrue();
        adapterSettings.TreatDiscoveryWarningsAsErrors.Should().BeTrue();
    }

    public void PopulateSettingsShouldInitializeDefaultSettingsWhenRunSettingsXmlIsEmpty()
    {
        _mockDiscoveryContext.Setup(md => md.RunSettings!.SettingsXml).Returns(string.Empty);
        MSTestSettings.PopulateSettings(_mockDiscoveryContext.Object.RunSettings?.SettingsXml, _mockMessageLogger.Object.ToAdapterMessageLogger(), null);

        MSTestSettings adapterSettings = MSTestSettings.CurrentSettings;
        adapterSettings.CaptureDebugTraces.Should().BeTrue();
        adapterSettings.MapInconclusiveToFailed.Should().BeFalse();
        adapterSettings.MapNotRunnableToFailed.Should().BeTrue();
        adapterSettings.TreatDiscoveryWarningsAsErrors.Should().BeTrue();
    }

    public void PopulateSettingsShouldInitializeSettingsToDefaultIfNotSpecified()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <FooUnit>
               <TestTimeout>12</TestTimeout>
              </FooUnit>
            </RunSettings>
            """;

        _mockDiscoveryContext.Setup(dc => dc.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.Setup(rs => rs.SettingsXml).Returns(runSettingsXml);
        MSTestSettings.PopulateSettings(_mockDiscoveryContext.Object.RunSettings?.SettingsXml, _mockMessageLogger.Object.ToAdapterMessageLogger(), null);

        MSTestSettings adapterSettings = MSTestSettings.CurrentSettings;

        adapterSettings.Should().NotBeNull();

        // Validating the default value of a random setting.
        adapterSettings.MapInconclusiveToFailed.Should().BeFalse();
    }

    public void PopulateSettingsShouldInitializeSettingsFromMSTestSection()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTest>
                <MapInconclusiveToFailed>True</MapInconclusiveToFailed>
                <MapNotRunnableToFailed>True</MapNotRunnableToFailed>
                <TestTimeout>12</TestTimeout>
              </MSTest>
            </RunSettings>
            """;

        _mockDiscoveryContext.Setup(dc => dc.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.Setup(rs => rs.SettingsXml).Returns(runSettingsXml);
        MSTestSettings.PopulateSettings(_mockDiscoveryContext.Object.RunSettings?.SettingsXml, _mockMessageLogger.Object.ToAdapterMessageLogger(), null);

        MSTestSettings adapterSettings = MSTestSettings.CurrentSettings;

        adapterSettings.Should().NotBeNull();

        adapterSettings.MapInconclusiveToFailed.Should().BeTrue();
        adapterSettings.MapNotRunnableToFailed.Should().BeTrue();
        adapterSettings.TestTimeout.Should().Be(12);
    }

    public void PopulateSettingsShouldInitializeSettingsFromMSTestV2Section()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <MapInconclusiveToFailed>True</MapInconclusiveToFailed>
                <MapNotRunnableToFailed>True</MapNotRunnableToFailed>
                <TestTimeout>12</TestTimeout>
              </MSTestV2>
            </RunSettings>
            """;

        _mockDiscoveryContext.Setup(dc => dc.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.Setup(rs => rs.SettingsXml).Returns(runSettingsXml);
        MSTestSettings.PopulateSettings(_mockDiscoveryContext.Object.RunSettings?.SettingsXml, _mockMessageLogger.Object.ToAdapterMessageLogger(), null);

        MSTestSettings adapterSettings = MSTestSettings.CurrentSettings;

        adapterSettings.Should().NotBeNull();

        adapterSettings.MapInconclusiveToFailed.Should().BeTrue();
        adapterSettings.MapNotRunnableToFailed.Should().BeTrue();
        adapterSettings.TestTimeout.Should().Be(12);
    }

    public void PopulateSettingsShouldInitializeSettingsFromMSTestV2OverMSTestV1Section()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTestV2>
                <MapInconclusiveToFailed>True</MapInconclusiveToFailed>
                <MapNotRunnableToFailed>True</MapNotRunnableToFailed>
              </MSTestV2>
              <MSTest>
                <CaptureDebugTraces>False</CaptureDebugTraces>
                <TestTimeout>12</TestTimeout>
              </MSTest>
            </RunSettings>
            """;

        _mockDiscoveryContext.Setup(dc => dc.RunSettings).Returns(_mockRunSettings.Object);
        _mockRunSettings.Setup(rs => rs.SettingsXml).Returns(runSettingsXml);
        MSTestSettings.PopulateSettings(_mockDiscoveryContext.Object.RunSettings?.SettingsXml, _mockMessageLogger.Object.ToAdapterMessageLogger(), null);

        MSTestSettings adapterSettings = MSTestSettings.CurrentSettings;

        adapterSettings.Should().NotBeNull();

        adapterSettings.MapInconclusiveToFailed.Should().BeTrue();
        adapterSettings.MapNotRunnableToFailed.Should().BeTrue();
        adapterSettings.CaptureDebugTraces.Should().BeTrue();
        adapterSettings.TestTimeout.Should().Be(0);
    }

    #endregion

    #region ConfigJson
    public void ConfigJson_WithInvalidValues_GettingAWarningForEachInvalidSetting()
    {
        // Arrange - setting up invalid configuration values
        var configDictionary = new Dictionary<string, string>
        {
            { "mstest:timeout:assemblyInitialize", "timeout" },
            { "mstest:timeout:assemblyCleanup", "timeout" },
            { "mstest:timeout:classInitialize", "timeout" },
            { "mstest:timeout:classCleanup", "timeout" },
            { "mstest:timeout:testInitialize", "timeout" },
            { "mstest:timeout:testCleanup", "timeout" },
            { "mstest:timeout:test", "timeout" },
            { "mstest:timeout:useCooperativeCancellation", "3" },
            { "mstest:execution:mapInconclusiveToFailed", "3" },
            { "mstest:execution:mapNotRunnableToFailed", "3" },
            { "mstest:execution:treatDiscoveryWarningsAsErrors", "3" },
            { "mstest:execution:considerEmptyDataSourceAsInconclusive", "3" },
        };

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
                  .Returns((string key) => configDictionary.TryGetValue(key, out string? value) ? value : null);

        var settings = new MSTestSettings();
        MSTestSettings.SetSettingsFromConfig(mockConfig.Object, _mockMessageLogger.Object.ToAdapterMessageLogger(), settings);

        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, It.IsAny<string>()), Times.Exactly(12));
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '3' for runsettings entry 'timeout:useCooperativeCancellation', setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'timeout:assemblyInitialize'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'timeout:assemblyCleanup'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'timeout:classInitialize'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '3' for runsettings entry 'execution:mapNotRunnableToFailed', setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'timeout:classCleanup'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'timeout:testInitialize'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'timeout:testCleanup'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value 'timeout' for runsettings entry 'timeout:test'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '3' for runsettings entry 'execution:treatDiscoveryWarningsAsErrors', setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '3' for runsettings entry 'execution:mapInconclusiveToFailed', setting will be ignored."), Times.Once);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '3' for runsettings entry 'execution:considerEmptyDataSourceAsInconclusive', setting will be ignored."), Times.Once);
    }

    public void ConfigJson_WithZeroTimeout_GettingAWarningAndTimeoutIsNotSet()
    {
        // Arrange - "0" parses as an integer but is rejected by the strictly-positive guard.
        // This is the exact scenario from issue #9403: a parseable value that silently has no effect.
        var configDictionary = new Dictionary<string, string>
        {
            { "mstest:timeout:test", "0" },
        };

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
                  .Returns((string key) => configDictionary.TryGetValue(key, out string? value) ? value : null);

        var settings = new MSTestSettings();
        MSTestSettings.SetSettingsFromConfig(mockConfig.Object, _mockMessageLogger.Object.ToAdapterMessageLogger(), settings);

        settings.TestTimeout.Should().Be(0);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '0' for runsettings entry 'timeout:test'. The timeout must be a strictly positive integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default (no timeout). The setting will be ignored."), Times.Once);
    }

    public void ConfigJson_WithValidValues_ValuesAreSetCorrectly()
    {
        // Arrange - setting up valid configuration values
        var configDictionary = new Dictionary<string, string>
        {
            { "mstest:timeout:assemblyInitialize", "300" },
            { "mstest:timeout:assemblyCleanup", "300" },
            { "mstest:timeout:classInitialize", "200" },
            { "mstest:timeout:classCleanup", "200" },
            { "mstest:timeout:testInitialize", "100" },
            { "mstest:timeout:testCleanup", "100" },
            { "mstest:timeout:globalTestInitialize", "150" },
            { "mstest:timeout:globalTestCleanup", "150" },
            { "mstest:timeout:test", "60" },
            { "mstest:timeout:useCooperativeCancellation", "true" },
            { "mstest:parallelism:enabled", "true" },
            { "mstest:parallelism:workers", "4" },
            { "mstest:parallelism:scope", "class" },
            { "mstest:execution:mapInconclusiveToFailed", "true" },
            { "mstest:execution:mapNotRunnableToFailed", "true" },
            { "mstest:execution:treatDiscoveryWarningsAsErrors", "true" },
            { "mstest:execution:considerEmptyDataSourceAsInconclusive", "true" },
            { "mstest:execution:orderTestsByNameInClass", "true" },
            { "mstest:execution:randomizeTestOrder", "true" },
            { "mstest:execution:randomTestOrderSeed", "-12345" },
            { "mstest:execution:captureAssertionFailureDiagnostics", "true" },
            { "mstest:execution:discoverReferencedAssemblyFixtureProviders", "false" },
            { "mstest:output:captureTrace", "true" },
        };

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
                  .Returns((string key) => configDictionary.TryGetValue(key, out string? value) ? value : null);

        var settings = new MSTestSettings();

        // Act
        MSTestSettings.SetSettingsFromConfig(mockConfig.Object, _mockMessageLogger.Object.ToAdapterMessageLogger(), settings);

        // Assert
        settings.OrderTestsByNameInClass.Should().BeTrue();
        settings.RandomizeTestOrder.Should().BeTrue();
        settings.RandomTestOrderSeed.Should().Be(-12345);
        settings.CaptureAssertionFailureDiagnostics.Should().BeTrue();
        settings.DiscoverReferencedAssemblyFixtureProviders.Should().BeFalse();
        settings.CaptureDebugTraces.Should().BeTrue();
        settings.CooperativeCancellationTimeout.Should().BeTrue();
        settings.MapInconclusiveToFailed.Should().BeTrue();
        settings.MapNotRunnableToFailed.Should().BeTrue();
        settings.TreatDiscoveryWarningsAsErrors.Should().BeTrue();
        settings.ConsiderEmptyDataSourceAsInconclusive.Should().BeTrue();

        settings.TestTimeout.Should().Be(60);
        settings.AssemblyInitializeTimeout.Should().Be(300);
        settings.AssemblyCleanupTimeout.Should().Be(300);
        settings.ClassInitializeTimeout.Should().Be(200);
        settings.ClassCleanupTimeout.Should().Be(200);
        settings.TestInitializeTimeout.Should().Be(100);
        settings.TestCleanupTimeout.Should().Be(100);
        settings.GlobalTestInitializeTimeout.Should().Be(150);
        settings.GlobalTestCleanupTimeout.Should().Be(150);

        settings.DisableParallelization.Should().BeFalse();
        settings.ParallelizationWorkers.Should().Be(4);
        settings.ParallelizationScope.Should().Be(ExecutionScope.ClassLevel);
    }

    public void ConfigJson_OutputCaptureMode_AcceptsEnumValue()
    {
        // Arrange
        var configDictionary = new Dictionary<string, string>
        {
            { "mstest:output:captureTrace", "Live" },
        };

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
                  .Returns((string key) => configDictionary.TryGetValue(key, out string? value) ? value : null);

        var settings = new MSTestSettings();

        // Act
        MSTestSettings.SetSettingsFromConfig(mockConfig.Object, _mockMessageLogger.Object.ToAdapterMessageLogger(), settings);

        // Assert
        settings.OutputCaptureMode.Should().Be(TestOutputCaptureMode.Live);
        settings.CaptureDebugTraces.Should().BeTrue();
    }

    public void ConfigJson_OutputCaptureMode_MapsLegacyBooleanFalseToNone()
    {
        // Arrange
        var configDictionary = new Dictionary<string, string>
        {
            { "mstest:output:captureTrace", "false" },
        };

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
                  .Returns((string key) => configDictionary.TryGetValue(key, out string? value) ? value : null);

        var settings = new MSTestSettings();

        // Act
        MSTestSettings.SetSettingsFromConfig(mockConfig.Object, _mockMessageLogger.Object.ToAdapterMessageLogger(), settings);

        // Assert
        settings.OutputCaptureMode.Should().Be(TestOutputCaptureMode.None);
        settings.CaptureDebugTraces.Should().BeFalse();
    }

    public void ConfigJson_OutputCaptureMode_RejectsNumericValue()
    {
        // Arrange
        var configDictionary = new Dictionary<string, string>
        {
            { "mstest:output:captureTrace", "2" },
        };

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
                  .Returns((string key) => configDictionary.TryGetValue(key, out string? value) ? value : null);

        var settings = new MSTestSettings();

        // Act
        MSTestSettings.SetSettingsFromConfig(mockConfig.Object, _mockMessageLogger.Object.ToAdapterMessageLogger(), settings);

        // Assert - numeric input must not be treated as an enum ordinal (2 -> Live); it is rejected and the default is kept.
        settings.OutputCaptureMode.Should().Be(TestOutputCaptureMode.Result);
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, "Invalid value '2' for runsettings entry 'output:captureTrace', setting will be ignored."), Times.Once);
    }

    public void RunSettings_WithGlobalFixtureTimeouts_ValuesAreSetCorrectly()
    {
        string runSettingsXml =
            """
            <RunSettings>
                <MSTestV2>
                    <GlobalTestInitializeTimeout>150</GlobalTestInitializeTimeout>
                    <GlobalTestCleanupTimeout>250</GlobalTestCleanupTimeout>
                </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.GlobalTestInitializeTimeout.Should().Be(150);
        adapterSettings.GlobalTestCleanupTimeout.Should().Be(250);
    }

    public void TimeoutGracePeriodAndRecycle_DefaultToDisabled()
    {
        var settings = new MSTestSettings();

        settings.TestTimeoutGracePeriod.Should().Be(0);
        settings.RecycleOnUnresponsiveTest.Should().BeFalse();
    }

    public void RunSettings_WithTimeoutGracePeriodAndRecycle_ValuesAreSetCorrectly()
    {
        string runSettingsXml =
            """
            <RunSettings>
                <MSTestV2>
                    <TestTimeoutGracePeriod>750</TestTimeoutGracePeriod>
                    <RecycleOnUnresponsiveTest>true</RecycleOnUnresponsiveTest>
                </MSTestV2>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsNameAlias, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        adapterSettings.TestTimeoutGracePeriod.Should().Be(750);
        adapterSettings.RecycleOnUnresponsiveTest.Should().BeTrue();
    }

    public void ConfigJson_WithTimeoutGracePeriodAndRecycle_ValuesAreSetCorrectly()
    {
        var settings = new MSTestSettings();
        MSTestSettings.SetSettingsFromConfig(
            BuildConfig(new()
            {
                { "mstest:timeout:gracePeriod", "500" },
                { "mstest:timeout:recycleOnUnresponsiveTest", "true" },
            }),
            _mockMessageLogger.Object.ToAdapterMessageLogger(),
            settings);

        settings.TestTimeoutGracePeriod.Should().Be(500);
        settings.RecycleOnUnresponsiveTest.Should().BeTrue();
    }

    public void GlobalFixtureTimeout_WhenDedicatedKeySet_IsUsedInsteadOfSharedTestKey()
    {
        var settings = new MSTestSettings();
        MSTestSettings.SetSettingsFromConfig(
            BuildConfig(new()
            {
                { "mstest:timeout:testInitialize", "100" },
                { "mstest:timeout:testCleanup", "200" },
                { "mstest:timeout:globalTestInitialize", "1100" },
                { "mstest:timeout:globalTestCleanup", "2200" },
            }),
            _mockMessageLogger.Object.ToAdapterMessageLogger(),
            settings);
        MSTestSettings.PopulateSettings(settings);

        // The dedicated global keys take precedence over the per-test initialize/cleanup keys.
        TimeoutInfo.FromFixtureSettings(FixtureKind.GlobalTestInitialize).Timeout.Should().Be(1100);
        TimeoutInfo.FromFixtureSettings(FixtureKind.GlobalTestCleanup).Timeout.Should().Be(2200);
    }

    public void GlobalFixtureTimeout_WhenDedicatedKeyNotSet_FallsBackToSharedTestKey()
    {
        var settings = new MSTestSettings();
        MSTestSettings.SetSettingsFromConfig(
            BuildConfig(new()
            {
                { "mstest:timeout:testInitialize", "100" },
                { "mstest:timeout:testCleanup", "200" },
            }),
            _mockMessageLogger.Object.ToAdapterMessageLogger(),
            settings);
        MSTestSettings.PopulateSettings(settings);

        // With no dedicated global key, global fixtures keep honoring the per-test initialize/cleanup keys.
        TimeoutInfo.FromFixtureSettings(FixtureKind.GlobalTestInitialize).Timeout.Should().Be(100);
        TimeoutInfo.FromFixtureSettings(FixtureKind.GlobalTestCleanup).Timeout.Should().Be(200);
    }

    private static IConfiguration BuildConfig(Dictionary<string, string> values)
    {
        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
                  .Returns((string key) => values.TryGetValue(key, out string? value) ? value : null);
        return mockConfig.Object;
    }

    public void ConfigJson_WithRemovedFlatOrderTestsByNameInClassKey_KeyIsIgnoredWithoutWarning()
    {
        // The removed key must not enable ordering or emit a deprecation warning.
        var configDictionary = new Dictionary<string, string>
        {
            { "mstest:orderTestsByNameInClass", "true" },
        };

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
                  .Returns((string key) => configDictionary.TryGetValue(key, out string? value) ? value : null);

        var settings = new MSTestSettings();

        // Act
        MSTestSettings.SetSettingsFromConfig(mockConfig.Object, _mockMessageLogger.Object.ToAdapterMessageLogger(), settings);

        // Assert
        settings.OrderTestsByNameInClass.Should().BeFalse();
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, It.IsAny<string>()), Times.Never);
    }

    public void ConfigJson_WithInvalidRemovedFlatOrderTestsByNameInClassKey_KeyIsIgnoredWithoutWarning()
    {
        var settings = new MSTestSettings();

        MSTestSettings.SetSettingsFromConfig(
            BuildConfig(new() { ["mstest:orderTestsByNameInClass"] = "not-a-boolean" }),
            _mockMessageLogger.Object.ToAdapterMessageLogger(),
            settings);

        settings.OrderTestsByNameInClass.Should().BeFalse();
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, It.IsAny<string>()), Times.Never);
    }

    public void ConfigJson_WithExecutionOrderTestsByNameInClassKey_ValueIsSetAndNoWarningIsEmitted()
    {
        // Arrange - using the supported grouped key
        var configDictionary = new Dictionary<string, string>
        {
            { "mstest:execution:orderTestsByNameInClass", "true" },
        };

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
                  .Returns((string key) => configDictionary.TryGetValue(key, out string? value) ? value : null);

        var settings = new MSTestSettings();

        // Act
        MSTestSettings.SetSettingsFromConfig(mockConfig.Object, _mockMessageLogger.Object.ToAdapterMessageLogger(), settings);

        // Assert
        settings.OrderTestsByNameInClass.Should().BeTrue();
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, It.IsAny<string>()), Times.Never);
    }

    public void ConfigJson_WithExecutionOrderTestsByNameInClassKeyFalse_UpdatesPreviouslyEnabledSetting()
    {
        var settings = new MSTestSettings();
        MSTestSettings.SetSettingsFromConfig(
            BuildConfig(new() { ["mstest:execution:orderTestsByNameInClass"] = "true" }),
            _mockMessageLogger.Object.ToAdapterMessageLogger(),
            settings);
        settings.OrderTestsByNameInClass.Should().BeTrue();

        MSTestSettings.SetSettingsFromConfig(
            BuildConfig(new() { ["mstest:execution:orderTestsByNameInClass"] = "false" }),
            _mockMessageLogger.Object.ToAdapterMessageLogger(),
            settings);

        settings.OrderTestsByNameInClass.Should().BeFalse();
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, It.IsAny<string>()), Times.Never);
    }

    public void ConfigJson_WithBothOrderTestsByNameInClassKeys_ExecutionTrueIsAppliedWithoutWarning()
    {
        // The supported grouped key is applied and the conflicting removed key is ignored.
        var configDictionary = new Dictionary<string, string>
        {
            { "mstest:orderTestsByNameInClass", "false" },
            { "mstest:execution:orderTestsByNameInClass", "true" },
        };

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
                  .Returns((string key) => configDictionary.TryGetValue(key, out string? value) ? value : null);

        var settings = new MSTestSettings();

        // Act
        MSTestSettings.SetSettingsFromConfig(mockConfig.Object, _mockMessageLogger.Object.ToAdapterMessageLogger(), settings);

        // Assert
        settings.OrderTestsByNameInClass.Should().BeTrue();
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, It.IsAny<string>()), Times.Never);
    }

    public void ConfigJson_WithBothOrderTestsByNameInClassKeys_ExecutionFalseIsAppliedWithoutWarning()
    {
        var settings = new MSTestSettings();
        MSTestSettings.SetSettingsFromConfig(
            BuildConfig(new() { ["mstest:execution:orderTestsByNameInClass"] = "true" }),
            _mockMessageLogger.Object.ToAdapterMessageLogger(),
            settings);
        settings.OrderTestsByNameInClass.Should().BeTrue();

        MSTestSettings.SetSettingsFromConfig(
            BuildConfig(new()
            {
                ["mstest:orderTestsByNameInClass"] = "true",
                ["mstest:execution:orderTestsByNameInClass"] = "false",
            }),
            _mockMessageLogger.Object.ToAdapterMessageLogger(),
            settings);

        settings.OrderTestsByNameInClass.Should().BeFalse();
        _mockMessageLogger.Verify(lm => lm.SendMessage(TestMessageLevel.Warning, It.IsAny<string>()), Times.Never);
    }

    public void ConfigJson_Parllelism_Enabled_True() => ConfigJson_Parllelism_Enabled_Core(true);

    public void ConfigJson_Parllelism_Enabled_False() => ConfigJson_Parllelism_Enabled_Core(false);

    private void ConfigJson_Parllelism_Enabled_Core(bool parallelismEnabled)
    {
        // Arrange - setting up valid configuration values
        var configDictionary = new Dictionary<string, string>
        {
            { "mstest:parallelism:enabled", parallelismEnabled.ToString().ToLowerInvariant() },
            { "mstest:parallelism:workers", "4" },
            { "mstest:parallelism:scope", "class" },
        };

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
                  .Returns((string key) => configDictionary.TryGetValue(key, out string? value) ? value : null);

        var settings = new MSTestSettings();

        // Act
        MSTestSettings.SetSettingsFromConfig(mockConfig.Object, _mockMessageLogger.Object.ToAdapterMessageLogger(), settings);

        // Assert
        settings.DisableParallelization.Should().Be(!parallelismEnabled);
        settings.ParallelizationWorkers.Should().Be(4);
        settings.ParallelizationScope.Should().Be(ExecutionScope.ClassLevel);
    }

    public void ConfigJson_WithValidValues_MethodScope()
    {
        // Arrange - setting up valid configuration values
        var configDictionary = new Dictionary<string, string> { ["mstest:parallelism:scope"] = "method" };

        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
            .Returns((string key) => configDictionary.TryGetValue(key, out string? value) ? value : null);

        var settings = new MSTestSettings();

        // Act
        MSTestSettings.SetSettingsFromConfig(mockConfig.Object, _mockMessageLogger.Object.ToAdapterMessageLogger(), settings);

        // Assert
        settings.ParallelizationScope.Should().Be(ExecutionScope.MethodLevel);
    }

    #endregion

    #region Dependency declaration configuration tests

    /// <summary>
    /// Parses a flattened key/value configuration - the shape the JSON provider produces - through the real
    /// settings parser, so these tests exercise the same indexer-only surface it sees at run time.
    /// </summary>
    private MSTestSettings ParseDependencies(Dictionary<string, string> values)
    {
        var mockConfig = new Mock<IConfiguration>();
        mockConfig.Setup(config => config[It.IsAny<string>()])
            .Returns((string key) => values.TryGetValue(key, out string? value) ? value : null);

        var settings = new MSTestSettings();
        MSTestSettings.SetSettingsFromConfig(mockConfig.Object, _mockMessageLogger.Object.ToAdapterMessageLogger(), settings);
        return settings;
    }

    public void DependencyConfig_ChainsProduceAnEdgePerAdjacentPair()
    {
        MSTestSettings settings = ParseDependencies(new()
        {
            { "mstest:execution:dependencies:chains:0:0", "Ns.C.First" },
            { "mstest:execution:dependencies:chains:0:1", "Ns.C.Second" },
            { "mstest:execution:dependencies:chains:0:2", "Ns.C.Third" },
        });

        settings.DeclaredDependencies.Should().NotBeNull();
        settings.DeclaredDependencies!.Length.Should().Be(2);
        settings.DeclaredDependencies[0].Dependent.Should().Be("Ns.C.Second");
        settings.DeclaredDependencies[0].Prerequisite.Should().Be("Ns.C.First");
        settings.DeclaredDependencies[1].Dependent.Should().Be("Ns.C.Third");
        settings.DeclaredDependencies[1].Prerequisite.Should().Be("Ns.C.Second");
    }

    public void DependencyConfig_AChainOfOneDeclaresNoEdge()
    {
        MSTestSettings settings = ParseDependencies(new()
        {
            { "mstest:execution:dependencies:chains:0:0", "Ns.C.Only" },
        });

        settings.DeclaredDependencies.Should().BeNull();
    }

    public void DependencyConfig_AnEmptyChainIsWarnedAboutAndDoesNotTruncateTheRest()
    {
        // An empty element stores nothing under its index, which through the indexer is indistinguishable
        // from the end of the array - so without the lookahead every later chain would silently vanish.
        MSTestSettings settings = ParseDependencies(new()
        {
            { "mstest:execution:dependencies:chains:1:0", "Ns.C.First" },
            { "mstest:execution:dependencies:chains:1:1", "Ns.C.Second" },
        });

        settings.DeclaredDependencies.Should().ContainSingle();
        settings.DeclaredDependencies![0].Dependent.Should().Be("Ns.C.Second");
        _mockMessageLogger.Verify(
            lm => lm.SendMessage(TestMessageLevel.Warning, It.Is<string>(m => m.Contains("chain at index 0"))),
            Times.Once);
    }

    public void DependencyConfig_NodesCarryEveryPrerequisiteAndProceedOnFailure()
    {
        MSTestSettings settings = ParseDependencies(new()
        {
            { "mstest:execution:dependencies:nodes:0:test", "Ns.C.Audit" },
            { "mstest:execution:dependencies:nodes:0:dependsOn:0", "Ns.C.One" },
            { "mstest:execution:dependencies:nodes:0:dependsOn:1", "Ns.C.Two" },
            { "mstest:execution:dependencies:nodes:0:proceedOnFailure", "true" },
        });

        settings.DeclaredDependencies!.Length.Should().Be(2);
        settings.DeclaredDependencies.Should().OnlyContain(d => d.Dependent == "Ns.C.Audit" && d.ProceedOnFailure);
    }

    public void DependencyConfig_ProceedOnFailureDefaultsToFalseAndWarnsWhenNotABoolean()
    {
        MSTestSettings settings = ParseDependencies(new()
        {
            { "mstest:execution:dependencies:nodes:0:test", "Ns.C.Dependent" },
            { "mstest:execution:dependencies:nodes:0:dependsOn:0", "Ns.C.Prereq" },
            { "mstest:execution:dependencies:nodes:0:proceedOnFailure", "maybe" },
        });

        // Fails closed: an unparseable value must not become "run anyway".
        settings.DeclaredDependencies!.Single().ProceedOnFailure.Should().BeFalse();
        _mockMessageLogger.Verify(
            lm => lm.SendMessage(TestMessageLevel.Warning, It.Is<string>(m => m.Contains("maybe"))),
            Times.Once);
    }

    public void DependencyConfig_ANodeWithoutPrerequisitesIsWarnedAbout()
    {
        MSTestSettings settings = ParseDependencies(new()
        {
            { "mstest:execution:dependencies:nodes:0:test", "Ns.C.Lonely" },
        });

        settings.DeclaredDependencies.Should().BeNull();
        _mockMessageLogger.Verify(
            lm => lm.SendMessage(TestMessageLevel.Warning, It.Is<string>(m => m.Contains("Ns.C.Lonely"))),
            Times.Once);
    }

    public void DependencyConfig_ANodeMissingItsTestIsWarnedAboutAndDoesNotTruncateTheRest()
    {
        MSTestSettings settings = ParseDependencies(new()
        {
            { "mstest:execution:dependencies:nodes:1:test", "Ns.C.Dependent" },
            { "mstest:execution:dependencies:nodes:1:dependsOn:0", "Ns.C.Prereq" },
        });

        settings.DeclaredDependencies.Should().ContainSingle();
        settings.DeclaredDependencies![0].Dependent.Should().Be("Ns.C.Dependent");
        _mockMessageLogger.Verify(
            lm => lm.SendMessage(TestMessageLevel.Warning, It.Is<string>(m => m.Contains("node at index 0"))),
            Times.Once);
    }

    public void DependencyConfig_WhenNoDependenciesAreDeclaredNothingIsSet()
        => ParseDependencies(new() { { "mstest:execution:randomizeTestOrder", "true" } })
            .DeclaredDependencies.Should().BeNull();

    #endregion
}
