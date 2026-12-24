// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

#if DEBUG && !NETFRAMEWORK
using Microsoft.Testing.TestInfrastructure;
#endif
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Discovery;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Resources;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using TestFramework.ForTestingMSTest;

using UnitTestElement = Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel.UnitTestElement;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Discovery;

public sealed class AssemblyEnumeratorMutationTests : TestContainer
{
    private const string Source = "discovery-source";

    private readonly IPlatformServiceProvider _previousPlatformServiceProvider = PlatformServiceProvider.Instance;
    private readonly TestablePlatformServiceProvider _testablePlatformServiceProvider = new();

    public AssemblyEnumeratorMutationTests()
    {
        // The real reflection operations are used on purpose: the fixtures below are real types.
        PlatformServiceProvider.Instance = _testablePlatformServiceProvider;
        _testablePlatformServiceProvider.MockFileOperations.Setup(fileOperations => fileOperations.LoadAssembly(Source)).Returns(typeof(Sample).Assembly);
        _testablePlatformServiceProvider.MockFileOperations.Setup(fileOperations => fileOperations.LoadAssembly(typeof(Sample).Assembly.Location)).Returns(typeof(Sample).Assembly);
    }

    protected override void Dispose(bool disposing)
    {
        if (!IsDisposed)
        {
            base.Dispose(disposing);
            ReflectHelper.ClearCache();
            PlatformServiceProvider.Instance = _previousPlatformServiceProvider;
        }
    }

#if DEBUG && !NETFRAMEWORK
    public void EnumerateAssemblyAssertsThatTheAssemblyFileNameIsNotBlank()
    {
        const string blankSource = " ";
        _testablePlatformServiceProvider.MockFileOperations.Setup(fileOperations => fileOperations.LoadAssembly(blankSource)).Returns(typeof(Sample).Assembly);
        var assertions = new List<string?>();
        using var observer = new DiagnosticAssertionObserver(assertions.Add);

        AssemblyEnumerationResult result = new AssemblyEnumerator().EnumerateAssembly(blankSource, false, false, [], null);

        result.TestElements.Should().BeEmpty();
        assertions.Should().Equal("Invalid assembly file name.");
    }
#endif

    public void EnumerateAssemblyOnlyEnumeratesTheProvidedTypesInsteadOfAllTheTypesOfTheAssembly()
    {
        var observedTypes = new List<Type>();

        AssemblyEnumerationResult result = new AssemblyEnumerator().EnumerateAssembly(Source, false, false, [typeof(Sample)], (type, _) => observedTypes.Add(type));

        observedTypes.Should().Equal(typeof(Sample), typeof(Sample));
        result.TestElements.Select(test => test.TestMethod.Name).Should().Contain(nameof(Sample.Plain));
    }

    public void EnumerateAssemblyReportsAndTracesTheTypesThatCannotBeInspected()
    {
        _testablePlatformServiceProvider.MockTraceLogger.SetupGet(logger => logger.IsInfoEnabled).Returns(true);
        string expectedWarning = string.Format(CultureInfo.CurrentCulture, Resource.CouldNotInspectTypeDuringDiscovery, typeof(Sample).FullName, Source, "boom");
        string expectedTrace = "AssemblyEnumerator: " + expectedWarning;

        AssemblyEnumerationResult result = new ThrowingAssemblyEnumerator().EnumerateAssembly(Source, false, false, [typeof(Sample)], null);

        result.TestElements.Should().BeEmpty();
        result.Warnings.Should().Equal(expectedWarning);
        _testablePlatformServiceProvider.MockTraceLogger.Verify(logger => logger.Info(expectedTrace), Times.Once);
    }

    public void EnumerateAssemblyStillReportsTheTypesThatCannotBeInspectedWhenInformationTracingIsDisabled()
    {
        _testablePlatformServiceProvider.MockTraceLogger.SetupGet(logger => logger.IsInfoEnabled).Returns(false);
        string expectedWarning = string.Format(CultureInfo.CurrentCulture, Resource.CouldNotInspectTypeDuringDiscovery, typeof(Sample).FullName, Source, "boom");

        AssemblyEnumerationResult result = new ThrowingAssemblyEnumerator().EnumerateAssembly(Source, false, false, [typeof(Sample)], null);

        result.Warnings.Should().Equal(expectedWarning);
        _testablePlatformServiceProvider.MockTraceLogger.Verify(logger => logger.Info(It.IsAny<string>()), Times.Never);
    }

    public void EnumerateAssemblyUsesTheDefaultDisplayNameForRowsWhenTheDataSourceDoesNotProvideOne()
    {
        AssemblyEnumerationResult result = Discover(nameof(Sample.Plain));

        result.TestElements.Select(test => test.TestMethod.DisplayName).Should().Equal("Plain (1,\"a\")", "Plain (2,\"b\")");
    }

    public void EnumerateAssemblyDoesNotCreateTestCategoriesFromAnEmptyListOfRowCategories()
    {
        AssemblyEnumerationResult result = Discover(nameof(Sample.EmptyRowCategories), clearCategories: true);

        UnitTestElement test = result.TestElements.Should().ContainSingle().Subject;
        test.TestMethod.ActualData.Should().Equal(1);
        test.TestCategory.Should().BeNull();
    }

    public void EnumerateAssemblyUsesTheRowCategoriesWhenTheTestHasNoCategories()
    {
        AssemblyEnumerationResult result = Discover(nameof(Sample.RowCategories), clearCategories: true);

        UnitTestElement test = result.TestElements.Should().ContainSingle().Subject;
        test.TestMethod.ActualData.Should().Equal(1);
        test.TestCategory.Should().Equal("row");
    }

    public void EnumerateAssemblyPutsTheRowCategoriesBeforeTheCategoriesOfTheTest()
    {
        AssemblyEnumerationResult result = Discover(nameof(Sample.RowCategories), clearCategories: false);

        UnitTestElement test = result.TestElements.Should().ContainSingle().Subject;
        test.TestMethod.ActualData.Should().Equal(1);
        test.TestCategory.Should().Equal("row", "method");
    }

    public void EnumerateAssemblyAsksTheTypeEnumeratorForGeneratedDescriptorsOnlyWhenRequested()
    {
        var withDescriptors = new RecordingAssemblyEnumerator();
        var withoutDescriptors = new RecordingAssemblyEnumerator();

        withDescriptors.EnumerateAssembly(Source, false, true, [typeof(Sample)], null);
        withoutDescriptors.EnumerateAssembly(Source, false, false, [typeof(Sample)], null);

        withDescriptors.Calls.Should().Equal("descriptors:True");
        withoutDescriptors.Calls.Should().Equal("reflection");
    }

    public Task EmptyInconclusiveDataSource_IsCountedOnceAcrossDiscoveryAndExecution()
        => AssertDataShapeAcrossDiscoveryAndExecutionAsync(
            nameof(Sample.EmptyDataSource), discoveredRows: 0, [UnitTestOutcome.Inconclusive], """{"Custom":1}""");

    public Task MixedDataSources_AreCountedOnceAcrossDiscoveryAndExecution()
        => AssertDataShapeAcrossDiscoveryAndExecutionAsync(
            nameof(Sample.MixedDataSources), discoveredRows: 1, [UnitTestOutcome.Inconclusive, UnitTestOutcome.Passed, UnitTestOutcome.Ignored], """{"Custom":2,"DataRow":1}""");

    private static async Task AssertDataShapeAcrossDiscoveryAndExecutionAsync(
        string method, int discoveredRows, UnitTestOutcome[] foldedOutcomes, string sourceKinds)
    {
        PropertyInfo currentSettings = typeof(MSTestSettings).GetProperty(nameof(MSTestSettings.CurrentSettings))!;
        MSTestSettings previousSettings = MSTestSettings.CurrentSettings;
        MSTestSettings settings = MSTestSettings.GetSettings(
            "<RunSettings><MSTest><ConsiderEmptyDataSourceAsInconclusive>true</ConsiderEmptyDataSourceAsInconclusive></MSTest></RunSettings>",
            MSTestSettings.SettingsName,
            logger: null)!;
        MSTestTelemetryDataCollector? previousCollector = MSTestTelemetryDataCollector.Current;
        var collector = new MSTestTelemetryDataCollector();

        try
        {
            currentSettings.SetValue(null, settings);
            MSTestTelemetryDataCollector.Current = collector;
            AssemblyEnumerationResult result = Discover(method);
            result.Warnings.Should().BeEmpty();
            UnitTestElement[] placeholders = result.TestElements.Where(test => test.TestMethod.DataType == DynamicDataType.None).ToArray();
            placeholders.Should().HaveCount(foldedOutcomes.Length - discoveredRows);
            result.TestElements.Should().HaveCount(foldedOutcomes.Length);
            AssertDataShape(collector);

            foreach (UnitTestElement element in result.TestElements)
            {
                TestResult[] executionResults = await ExecuteAsync(element);
                UnitTestOutcome[] expectedOutcomes = element.TestMethod.DataType == DynamicDataType.None
                    ? foldedOutcomes
                    : [UnitTestOutcome.Passed];
                executionResults.Select(testResult => testResult.Outcome).Should().BeEquivalentTo(expectedOutcomes);
            }

            AssertDataShape(collector);

            // The marker is specific to the discovery collector; a run with a fresh collector
            // still records data shape when it receives the same test element.
            var executionCollector = new MSTestTelemetryDataCollector();
            MSTestTelemetryDataCollector.Current = executionCollector;
            await ExecuteAsync(placeholders[0]);
            AssertDataShape(executionCollector);
        }
        finally
        {
            MSTestTelemetryDataCollector.Current = previousCollector;
            currentSettings.SetValue(null, previousSettings);
        }

        void AssertDataShape(MSTestTelemetryDataCollector dataCollector)
        {
            Dictionary<string, object> metrics = dataCollector.BuildDiscoveryMetrics();
            metrics["mstest.data_driven.tests"].Should().Be(1d);
            metrics["mstest.data_driven.rows_total"].Should().Be((double)discoveredRows);
            metrics["mstest.data_driven.rows_buckets"].Should().Be(discoveredRows == 0 ? """{"0":1}""" : """{"1":1}""");
            metrics["mstest.data_driven.source_kinds"].Should().Be(sourceKinds);
        }

        static async Task<TestResult[]> ExecuteAsync(UnitTestElement element)
        {
            TestMethod testMethod = element.WithUpdatedSource(typeof(Sample).Assembly.Location).TestMethod;
            TestMethodInfo? methodInfo = new TypeCache().GetTestMethodInfo(testMethod);
            methodInfo.Should().NotBeNull();
            using var context = new TestContextImplementation(testMethod, null, new Dictionary<string, object?>(), null, null);
            var runner = new TestMethodRunner(methodInfo!, testMethod, context);
            return await runner.ExecuteAsync(null, null, null, null);
        }
    }

    private static AssemblyEnumerationResult Discover(string method, bool clearCategories = false)
        => new SampleAssemblyEnumerator(method, clearCategories).EnumerateAssembly(Source, false, false, [typeof(Sample)], null);

    private sealed class RecordingAssemblyEnumerator : AssemblyEnumerator
    {
        public List<string> Calls { get; } = [];

        internal override TypeEnumerator GetTypeEnumerator(Type type, string assemblyFileName, bool discoverInternals)
            => new RecordingTypeEnumerator(type, assemblyFileName, Calls);
    }

    private sealed class RecordingTypeEnumerator(Type type, string source, List<string> calls)
        : TypeEnumerator(type, source, ReflectHelper.Instance, new TypeValidator(ReflectHelper.Instance), new TestMethodValidator(ReflectHelper.Instance, false))
    {
        internal override List<UnitTestElement>? Enumerate(List<string> warnings)
        {
            calls.Add("reflection");
            return [];
        }

        internal override List<UnitTestElement>? Enumerate(List<string> warnings, bool useGeneratedDescriptors)
        {
            calls.Add("descriptors:" + useGeneratedDescriptors);
            return [];
        }
    }

    private sealed class ThrowingAssemblyEnumerator : AssemblyEnumerator
    {
        internal override TypeEnumerator GetTypeEnumerator(Type type, string assemblyFileName, bool discoverInternals)
            => new ThrowingTypeEnumerator(type, assemblyFileName);
    }

    private sealed class ThrowingTypeEnumerator(Type type, string source)
        : TypeEnumerator(type, source, ReflectHelper.Instance, new TypeValidator(ReflectHelper.Instance), new TestMethodValidator(ReflectHelper.Instance, false))
    {
        internal override List<UnitTestElement>? Enumerate(List<string> warnings)
            => throw new InvalidOperationException("boom");
    }

    private sealed class SampleAssemblyEnumerator(string method, bool clearCategories) : AssemblyEnumerator
    {
        internal override TypeEnumerator GetTypeEnumerator(Type type, string assemblyFileName, bool discoverInternals)
            => new SampleTypeEnumerator(type, assemblyFileName, discoverInternals, method, clearCategories);
    }

    private sealed class SampleTypeEnumerator(Type type, string source, bool internals, string method, bool clearCategories)
        : TypeEnumerator(type, source, ReflectHelper.Instance, new TypeValidator(ReflectHelper.Instance, internals), new TestMethodValidator(ReflectHelper.Instance, internals))
    {
        internal override List<UnitTestElement>? Enumerate(List<string> warnings)
        {
            var tests = base.Enumerate(warnings)?.Where(test => test.TestMethod.Name == method).ToList();
            if (clearCategories && tests is not null)
            {
                foreach (UnitTestElement test in tests)
                {
                    test.TestCategory = null;
                }
            }

            return tests;
        }
    }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    private sealed class RowsAttribute(string kind) : Attribute, ITestDataSource, ITestDataSourceIgnoreCapability
    {
        public string? IgnoreMessage { get; set; }

        public IEnumerable<object?[]> GetData(MethodInfo methodInfo)
        {
            switch (kind)
            {
                case "plain":
                    yield return [1, "a"];
                    yield return [2, "b"];
                    break;
                case "emptyCategories":
                    yield return [new TestDataRow<int>(1) { TestCategories = [] }];
                    break;
                case "rowCategories":
                    yield return [new TestDataRow<int>(1) { TestCategories = ["row"] }];
                    break;
            }
        }

        public string? GetDisplayName(MethodInfo methodInfo, object?[]? data)
            => null;
    }

    [TestClass]
    public sealed class Sample
    {
        [TestMethod]
        [Rows("plain")]
        public void Plain(int number, string text)
        {
        }

        [TestMethod]
        [Rows("emptyCategories")]
        public void EmptyRowCategories(int number)
        {
        }

        [TestMethod]
        [TestCategory("method")]
        [Rows("rowCategories")]
        public void RowCategories(int number)
        {
        }

        [TestMethod]
        [Rows("empty")]
        public void EmptyDataSource()
        {
        }

        [TestMethod]
        [Rows("empty")]
        [DataRow(1)]
        [Rows("empty", IgnoreMessage = "ignored empty source")]
        public void MixedDataSources(int number)
        {
        }
    }
}
