// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection.Emit;

using AwesomeAssertions;
using AwesomeAssertions.Execution;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.SourceGeneration;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public sealed class UnitTestRunnerTests : TestContainer
{
    private const OperatingSystems AllOperatingSystems = OperatingSystems.Windows | OperatingSystems.Linux | OperatingSystems.OSX | OperatingSystems.FreeBSD;

    private readonly Dictionary<string, object?> _testRunParameters;
    private readonly TestablePlatformServiceProvider _testablePlatformServiceProvider;
    private readonly Mock<IMessageLogger> _mockMessageLogger;

    public UnitTestRunnerTests()
    {
        _testRunParameters = [];
        _testablePlatformServiceProvider = new TestablePlatformServiceProvider();
        _mockMessageLogger = new Mock<IMessageLogger>();
        PlatformServiceProvider.Instance = _testablePlatformServiceProvider;
    }

#pragma warning disable MSTESTEXP // Exercise the actual adapter programmatic test-filter bridge.
    public void FilterContextPreservesHierarchyGenericsParametersAndDuplicateTraitOrder()
    {
        TestMethod method = new(
            "Method`2(System.Int32,System.String[])",
            ["assembly", "Actual.Namespace", "Outer+Inner`1", "Method"],
            "Method",
            "Actual.Namespace.Outer+Inner`1[[System.Int32, Framework]]",
            "metadata.dll",
            "display method",
            null);
        UnitTestElement element = new(method)
        {
            TestCategory = ["fast", "unit"],
            Traits = [new TestTrait("case", "one"), new TestTrait("case", "two")],
            Priority = 42,
        };

        TestFilterContext context = CreateActualFilterContext(element);

        context.FullyQualifiedName.Should().Be("Actual.Namespace.Outer+Inner`1[[System.Int32, Framework]].Method");
        context.DisplayName.Should().Be("display method");
        context.MethodName.Should().Be("Method");
        context.Source.Should().Be("metadata.dll");
        context.Namespace.Should().Be("Actual.Namespace");
        context.ClassName.Should().Be("Outer+Inner`1");
        context.ManagedTypeName.Should().Be("Actual.Namespace.Outer+Inner`1");
        context.ManagedMethodName.Should().Be("Method`2(System.Int32,System.String[])");
        context.MethodArity.Should().Be(2);
        context.ParameterTypeFullNames.Should().Equal("System.Int32", "System.String[]");
        context.Categories.Should().Equal("fast", "unit");
        context.Traits.Should().Equal(new KeyValuePair<string, string?>("case", "one"), new KeyValuePair<string, string?>("case", "two"));
        context.Priority.Should().Be(42);
    }

    public void FilterContextMissingAndMalformedMetadataDoesNotInventStructuredNamesOrParameters()
    {
        foreach (string? managed in new[] { null, "Method`x()" })
        {
            foreach (string?[]? hierarchy in new string?[]?[] { null, [], ["short"] })
            {
                TestMethod method = new(managed, hierarchy, "Method", "Namespace.Class", "source.dll", null, null);
                TestFilterContext context = CreateActualFilterContext(new UnitTestElement(method));
                context.FullyQualifiedName.Should().Be("Namespace.Class.Method");
                context.DisplayName.Should().Be("Method");
                context.Namespace.Should().BeNull();
                context.ClassName.Should().BeNull();
                context.ManagedTypeName.Should().Be("Namespace.Class");
                context.MethodArity.Should().BeNull();
                context.ParameterTypeFullNames.Should().BeNull();
                context.Categories.Should().BeEmpty();
                context.Traits.Should().BeEmpty();
                context.Priority.Should().BeNull();
            }
        }

        TestFilterContext parameterless = CreateActualFilterContext(
            new UnitTestElement(new TestMethod("Method", null, "Method", "Class", "source.dll", null, null)));
        parameterless.MethodArity.Should().Be(0);
        parameterless.ParameterTypeFullNames.Should().BeEmpty();
    }

    public void ApplyActualFilterDistinguishesRunDropSkipAndOriginalExceptionDiagnostics()
    {
        const string source = "scoped-filter.dll";
        AssemblyName name = new("ScopedFilter" + Guid.NewGuid().ToString("N"));
#if NETFRAMEWORK
        AssemblyBuilder assembly = AppDomain.CurrentDomain.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run);
#else
        var assembly = AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run);
#endif
        ConstructorInfo constructor = typeof(TestFilterProviderAttribute).GetConstructor([typeof(Type)])!;
        assembly.SetCustomAttribute(new CustomAttributeBuilder(constructor, [typeof(ObservedProgrammaticFilter)]));
        _testablePlatformServiceProvider.MockFileOperations.Setup(value => value.LoadAssembly(source)).Returns(assembly);
        var reflection = new Mock<IReflectionOperations>();
        reflection.Setup(value => value.GetCustomAttributes(assembly, typeof(TestFilterProviderAttribute)))
            .Returns([new TestFilterProviderAttribute(typeof(ObservedProgrammaticFilter))]);
        _testablePlatformServiceProvider.SetupMockReflectionOperations(reflection);
        TestMethod method = CreateTestMethod("Method", "Namespace.Class", source, "display");
        UnitTestElement element = new(method);
        UnitTestRunner runner = CreateUnitTestRunner([element]);
        var cache = (TypeCache)typeof(UnitTestRunner).GetField("_typeCache", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runner)!;
        var filter = (ObservedProgrammaticFilter)cache.GetOrLoadTestFilter(source)!;
        MethodInfo apply = typeof(UnitTestRunner).GetMethod("ApplyTestFilter", BindingFlags.Instance | BindingFlags.NonPublic)!;
        TestResult[]? Invoke() => (TestResult[]?)apply.Invoke(runner, [element]);

        filter.Result = TestFilterResult.Run;
        Invoke().Should().BeNull();
        filter.Result = TestFilterResult.Drop;
        Invoke().Should().BeEmpty();
        filter.Result = TestFilterResult.Skip("explicit skip");
        TestResult skipped = Invoke()!.Should().ContainSingle().Subject;
        skipped.Outcome.Should().Be(UnitTestOutcome.Ignored);
        skipped.IgnoreReason.Should().Be("explicit skip");
        filter.Error = new InvalidOperationException("filter sentinel");
        TestResult failed = Invoke()!.Should().ContainSingle().Subject;
        failed.Outcome.Should().Be(UnitTestOutcome.Error);
        failed.TestFailureException!.Message.Should().Contain("filter sentinel").And.Contain("Namespace.Class.Method").And.Contain(nameof(ObservedProgrammaticFilter));
        filter.Context!.FullyQualifiedName.Should().Be("Namespace.Class.Method");
        filter.Context.DisplayName.Should().Be("display");
        filter.Context.Source.Should().Be(source);
    }

    private static TestFilterContext CreateActualFilterContext(UnitTestElement element)
        => (TestFilterContext)typeof(UnitTestRunner).GetMethod("CreateFilterContext", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [element])!;

    public sealed class ObservedProgrammaticFilter : ITestFilter
    {
        public TestFilterResult Result { get; set; }

        public Exception? Error { get; set; }

        public TestFilterContext? Context { get; private set; }

        public TestFilterResult Filter(TestFilterContext context)
        {
            Context = context;
            return Error is null ? Result : throw Error;
        }
    }
#pragma warning restore MSTESTEXP

    private TestMethod CreateTestMethod(string methodName, string typeFullName, string assemblyName, string? displayName)
        => new(methodName, null, methodName, typeFullName, assemblyName, displayName, null);

    private UnitTestRunner CreateUnitTestRunner(UnitTestElement[] testsToRun)
        => new(GetSettingsWithDebugTrace(false), testsToRun);

    protected override void Dispose(bool disposing)
    {
        if (!IsDisposed)
        {
            base.Dispose(disposing);
            AssertionFailureSettings.CaptureDiagnosticsOnFailure = null;
            PlatformServiceProvider.Instance = null;
        }
    }

    #region Constructor tests

    public void ConstructorShouldPopulateSettings()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTest>
                <TestTimeout>12</TestTimeout>
              </MSTest>
            </RunSettings>
            """;

        _testablePlatformServiceProvider.MockSettingsProvider.Setup(sp => sp.Load(It.IsAny<XmlReader>()))
            .Callback((XmlReader actualReader) =>
            {
                actualReader.Read();
                actualReader.ReadInnerXml();
            });

        var adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger());
        adapterSettings.Should().NotBeNull();
        var assemblyEnumerator = new UnitTestRunner(adapterSettings, []);

        MSTestSettings.CurrentSettings.TestTimeout.Should().Be(12);
    }

#if !WINDOWS_UWP && !WIN_UI
    public void ConstructorShouldConfigureAssertionFailureDiagnosticsCallback()
    {
        string runSettingsXml =
            """
            <RunSettings>
              <MSTest>
                <CaptureAssertionFailureDiagnostics>true</CaptureAssertionFailureDiagnostics>
              </MSTest>
            </RunSettings>
            """;

        MSTestSettings adapterSettings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        _ = new UnitTestRunner(adapterSettings, []);

        AssertionFailureSettings.CaptureDiagnosticsOnFailure.Should().NotBeNull();
    }

    public void ConstructorShouldClearAssertionFailureDiagnosticsCallbackWhenDisabled()
    {
        AssertionFailureSettings.CaptureDiagnosticsOnFailure = static (_, _, _) => { };

        _ = CreateUnitTestRunner([]);

        AssertionFailureSettings.CaptureDiagnosticsOnFailure.Should().BeNull();
    }
#endif

    #endregion

    #region RunSingleTest tests

    public async Task RunSingleTestShouldThrowIfTestMethodIsNull()
    {
        UnitTestRunner unitTestRunner = CreateUnitTestRunner([]);
        Func<Task> func = () => unitTestRunner.RunSingleTestAsync(null!, null!, null!);
        await func.Should().ThrowAsync<ArgumentNullException>();
    }

    public async Task RunSingleTestShouldThrowIfTestRunParametersIsNull()
    {
        TestMethod testMethod = CreateTestMethod("M", "C", "A", displayName: null);
        var unitTestElement = new UnitTestElement(testMethod);
        UnitTestRunner unitTestRunner = CreateUnitTestRunner([unitTestElement]);
        Func<Task> func = () => unitTestRunner.RunSingleTestAsync(unitTestElement, null!, null!);
        await func.Should().ThrowAsync<ArgumentNullException>();
    }

    public void CombineRetryAttempts_WhenRetriesProduceResults_FlattensAndTagsAttempts()
    {
        var initialFailure = new TestResult { Outcome = UnitTestOutcome.Failed };
        var firstRetryFailure = new TestResult { Outcome = UnitTestOutcome.Timeout };
        var finalSuccess = new TestResult { Outcome = UnitTestOutcome.Passed };
        var retryResult = new RetryResult();
        retryResult.AddResult([firstRetryFailure]);
        retryResult.AddResult([finalSuccess]);

        TestResult[] combined = UnitTestRunner.CombineRetryAttempts([initialFailure], retryResult);

        combined.Should().Equal(initialFailure, firstRetryFailure, finalSuccess);
        combined.Select(result => result.RetryAttemptNumber).Should().Equal(1, 2, 3);
        combined.Select(result => result.IsSupersededRetryAttempt).Should().Equal(true, true, false);
    }

    public void CombineRetryAttempts_WhenLastRetryProducesNoResults_ReturnsEmptyResult()
    {
        var initialFailure = new TestResult { Outcome = UnitTestOutcome.Failed };
        var retryFailure = new TestResult { Outcome = UnitTestOutcome.Failed };
        var retryResult = new RetryResult();
        retryResult.AddResult([retryFailure]);
        retryResult.AddResult([]);

        TestResult[] combined = UnitTestRunner.CombineRetryAttempts([initialFailure], retryResult);

        combined.Should().BeEmpty();
        // The empty final attempt returns before tagging, so the supplied results must remain unchanged.
        initialFailure.IsSupersededRetryAttempt.Should().BeFalse();
        retryFailure.IsSupersededRetryAttempt.Should().BeFalse();
    }

    public void CombineRetryAttempts_WhenRetryProducesNoAttempts_ThrowsUnreachableException()
    {
        Action act = () => UnitTestRunner.CombineRetryAttempts(
            [new TestResult { Outcome = UnitTestOutcome.Failed }],
            new RetryResult());

        Exception exception = act.Should().Throw<Exception>().Which;
        // UnreachableException is an internal, per-assembly polyfill on non-NETCOREAPP TFMs, so a generic type
        // assertion would compare the adapter's copy with this test assembly's copy and fail on type identity.
        exception.GetType().FullName.Should().Be("System.Diagnostics.UnreachableException");
    }

    public void CombineRetryAttempts_WhenResultIsReused_PreservesReferencesAndLastMutation()
    {
        var shared = new TestResult { Outcome = UnitTestOutcome.Failed };
        var retryResult = new RetryResult();
        retryResult.AddResult([]);
        retryResult.AddResult([shared]);

        TestResult[] combined = UnitTestRunner.CombineRetryAttempts([shared], retryResult);

        combined.Should().HaveCount(2);
        combined[0].Should().BeSameAs(shared);
        combined[1].Should().BeSameAs(shared);
        shared.RetryAttemptNumber.Should().Be(3);
        shared.IsSupersededRetryAttempt.Should().BeFalse();
    }

    public void CombineRetryAttempts_WhenIntermediateAttemptIsNull_ThrowsBeforeTagging()
    {
        var initial = new TestResult { Outcome = UnitTestOutcome.Failed };
        var retryResult = new RetryResult();
        retryResult.AddResult(null!);
        retryResult.AddResult([new TestResult { Outcome = UnitTestOutcome.Passed }]);

        Action act = () => UnitTestRunner.CombineRetryAttempts([initial], retryResult);

        act.Should().Throw<NullReferenceException>();
        initial.RetryAttemptNumber.Should().Be(1);
        initial.IsSupersededRetryAttempt.Should().BeFalse();
    }

    public async Task RunSingleTestShouldReturnTestResultIndicateATestNotFoundIfTestMethodCannotBeFound()
    {
        TestMethod testMethod = CreateTestMethod("M", "C", "A", displayName: null);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());

        var unitTestElement = new UnitTestElement(testMethod);
        UnitTestRunner unitTestRunner = CreateUnitTestRunner([unitTestElement]);
        TestResult[] results = await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

        results.Should().NotBeNull();
        results.Length.Should().Be(1);
        results[0].Outcome.Should().Be(UnitTestOutcome.NotFound);
        results[0].IgnoreReason.Should().Be("Test method M was not found.");
    }

#if !WINDOWS_UWP && !WIN_UI
    public async Task RunSingleTestShouldAttachAssertionFailureDiagnostics()
    {
        string resultsDirectory = Path.Combine(Path.GetTempPath(), "MSTestAssertionFailureDiagnostics", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(resultsDirectory);
        _testRunParameters["TestResultsDirectory"] = resultsDirectory;

        try
        {
            string runSettingsXml =
                """
                <RunSettings>
                  <MSTest>
                    <CaptureAssertionFailureDiagnostics>true</CaptureAssertionFailureDiagnostics>
                  </MSTest>
                </RunSettings>
                """;
            MSTestSettings settings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

            Type type = typeof(DummyTestClassWithAssertionFailure);
            MethodInfo methodInfo = type.GetMethod(nameof(DummyTestClassWithAssertionFailure.TestMethod))!;
            TestMethod testMethod = CreateTestMethod(methodInfo.Name, type.FullName!, "A", displayName: null);
            _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
                .Returns(Assembly.GetExecutingAssembly());

            var unitTestElement = new UnitTestElement(testMethod);
            var unitTestRunner = new UnitTestRunner(settings, [unitTestElement]);

            TestResult[] results = await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

            results.Should().ContainSingle();
            results[0].Outcome.Should().Be(UnitTestOutcome.Failed);
            string artifactPath = results[0].ResultFiles.Should().ContainSingle().Which;
            string json = File.ReadAllText(artifactPath);
            json.Should().Contain($"\"fullyQualifiedName\":\"{type.FullName}.{methodInfo.Name}\"");
            json.Should().Contain("\"expected\":\"42\"");
            json.Should().Contain("\"actual\":\"41\"");
            json.Should().Contain("\"activeTests\"");
            json.Should().Contain("\"process\"");
            json.Should().Contain("\"stackFrames\"");
        }
        finally
        {
            if (Directory.Exists(resultsDirectory))
            {
                Directory.Delete(resultsDirectory, recursive: true);
            }
        }
    }

    public async Task RunSingleTestShouldAttachDiagnosticsForAssertionInCustomTestMethodAttribute()
    {
        string resultsDirectory = Path.Combine(Path.GetTempPath(), "MSTestAssertionFailureDiagnostics", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(resultsDirectory);
        _testRunParameters["TestResultsDirectory"] = resultsDirectory;

        try
        {
            string runSettingsXml =
                """
                <RunSettings>
                  <MSTest>
                    <CaptureAssertionFailureDiagnostics>true</CaptureAssertionFailureDiagnostics>
                  </MSTest>
                </RunSettings>
                """;
            MSTestSettings settings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

            Type type = typeof(DummyTestClassWithAttributeAssertionFailure);
            MethodInfo methodInfo = type.GetMethod(nameof(DummyTestClassWithAttributeAssertionFailure.TestMethod))!;
            TestMethod testMethod = CreateTestMethod(methodInfo.Name, type.FullName!, "A", displayName: null);
            _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
                .Returns(Assembly.GetExecutingAssembly());

            var unitTestElement = new UnitTestElement(testMethod);
            var unitTestRunner = new UnitTestRunner(settings, [unitTestElement]);

            TestResult[] results = await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

            results.Should().ContainSingle();
            results[0].Outcome.Should().Be(UnitTestOutcome.Failed);
            string artifactPath = results[0].ResultFiles.Should().ContainSingle().Which;
            File.ReadAllText(artifactPath).Should().Contain("attribute failure");
        }
        finally
        {
            if (Directory.Exists(resultsDirectory))
            {
                Directory.Delete(resultsDirectory, recursive: true);
            }
        }
    }

    public async Task RunSingleTestShouldAttachDiagnosticsWhenCustomAttributeReturnsNoResults()
    {
        string resultsDirectory = Path.Combine(Path.GetTempPath(), "MSTestAssertionFailureDiagnostics", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(resultsDirectory);
        _testRunParameters["TestResultsDirectory"] = resultsDirectory;

        try
        {
            string runSettingsXml =
                """
                <RunSettings>
                  <MSTest>
                    <CaptureAssertionFailureDiagnostics>true</CaptureAssertionFailureDiagnostics>
                  </MSTest>
                </RunSettings>
                """;
            MSTestSettings settings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

            Type type = typeof(DummyTestClassWithEmptyAttributeResult);
            MethodInfo methodInfo = type.GetMethod(nameof(DummyTestClassWithEmptyAttributeResult.TestMethod))!;
            TestMethod testMethod = CreateTestMethod(methodInfo.Name, type.FullName!, "A", displayName: null);
            _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
                .Returns(Assembly.GetExecutingAssembly());

            var unitTestElement = new UnitTestElement(testMethod);
            var unitTestRunner = new UnitTestRunner(settings, [unitTestElement]);

            TestResult[] results = await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

            results.Should().ContainSingle();
            results[0].Outcome.Should().NotBe(UnitTestOutcome.Passed);
            results[0].TestFailureException.Should().NotBeNull();
            string artifactPath = results[0].ResultFiles.Should().ContainSingle().Which;
            File.ReadAllText(artifactPath).Should().Contain("empty result failure");
        }
        finally
        {
            if (Directory.Exists(resultsDirectory))
            {
                Directory.Delete(resultsDirectory, recursive: true);
            }
        }
    }
#endif

    public async Task ExecuteShouldSkipTestAndFillInClassIgnoreMessageIfIgnoreAttributeIsPresentOnTestClassAndHasMessage()
    {
        Type type = typeof(TypeCacheTests.DummyTestClassWithIgnoreClassWithMessage);
        MethodInfo methodInfo = type.GetMethod("TestMethod")!;
        TestMethod testMethod = CreateTestMethod(methodInfo.Name, type.FullName!, "A", displayName: null);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());

        var unitTestElement = new UnitTestElement(testMethod);
        UnitTestRunner unitTestRunner = CreateUnitTestRunner([unitTestElement]);
        TestResult[] results = await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

        results.Should().NotBeNull();
        results.Length.Should().Be(1);
        results[0].Outcome.Should().Be(UnitTestOutcome.Ignored);
        results[0].IgnoreReason.Should().Be("IgnoreTestClassMessage");
    }

    public async Task AssemblyOSCondition_IncludeExcludeAndAbsentGuards_ControlExecutionAndLifecycle()
    {
        await AssertAssemblyOSConditionAsync(
            new OSConditionAttribute(ConditionMode.Include, AllOperatingSystems),
            [], [], UnitTestOutcome.Passed, null);
        await AssertAssemblyOSConditionAsync(
            new OSConditionAttribute(ConditionMode.Include, default) { IgnoreMessage = "assembly include rejection" },
            [], [], UnitTestOutcome.Ignored, "assembly include rejection");
        await AssertAssemblyOSConditionAsync(
            new OSConditionAttribute(ConditionMode.Exclude, AllOperatingSystems),
            [], [], UnitTestOutcome.Ignored, "Test is not supported on Linux, OSX, Windows, FreeBSD");
        await AssertAssemblyOSConditionAsync(
            new OSConditionAttribute(ConditionMode.Exclude, default),
            [], [], UnitTestOutcome.Passed, null);
        await AssertAssemblyOSConditionAsync(
            null, [], [], UnitTestOutcome.Passed, null);
    }

    public async Task AssemblyOSCondition_FailedAssemblyCannotBeReenabledByNarrowerScopes()
    {
        await AssertAssemblyOSConditionAsync(
            new OSConditionAttribute(default) { IgnoreMessage = "assembly wins" },
            [new OSConditionAttribute(AllOperatingSystems)],
            [new OSConditionAttribute(AllOperatingSystems), new AssemblyOSAlternativeConditionAttribute(true)],
            UnitTestOutcome.Ignored, "assembly wins");

        await AssertAssemblyOSConditionAsync(
            new OSConditionAttribute(default) { IgnoreMessage = "assembly wins" },
            [new OSConditionAttribute(default) { IgnoreMessage = "class must not replace assembly" }],
            [new OSConditionAttribute(default) { IgnoreMessage = "method must not replace assembly" }],
            UnitTestOutcome.Ignored, "assembly wins");
    }

    public async Task AssemblyOSCondition_MatchingAssemblyAllowsNarrowerScopesToSkip()
    {
        await AssertAssemblyOSConditionAsync(
            new OSConditionAttribute(AllOperatingSystems),
            [new OSConditionAttribute(default) { IgnoreMessage = "class rejection" }],
            [new OSConditionAttribute(AllOperatingSystems)],
            UnitTestOutcome.Ignored, "class rejection");

        await AssertAssemblyOSConditionAsync(
            new OSConditionAttribute(AllOperatingSystems),
            [new OSConditionAttribute(AllOperatingSystems)],
            [new OSConditionAttribute(default) { IgnoreMessage = "method rejection" }],
            UnitTestOutcome.Ignored, "method rejection");
    }

    public async Task AssemblyOSCondition_SameGroupAlternativesRemainWithinTheirScope()
        => await AssertAssemblyOSConditionAsync(
            new OSConditionAttribute(AllOperatingSystems),
            [new OSConditionAttribute(default), new AssemblyOSAlternativeConditionAttribute(true)],
            [new OSConditionAttribute(default), new AssemblyOSAlternativeConditionAttribute(true)],
            UnitTestOutcome.Passed, null);

    private async Task AssertAssemblyOSConditionAsync(
        OSConditionAttribute? assemblyCondition,
        Attribute[] classConditions,
        Attribute[] methodConditions,
        UnitTestOutcome expectedOutcome,
        string? expectedReason)
    {
        Type type = typeof(AssemblyOSConditionProbe);
        MethodInfo test = type.GetMethod(nameof(AssemblyOSConditionProbe.Test))!;
        List<string> lifecycle = [];
        Dictionary<MethodInfo, Func<object?, object?[]?, object?>> invokers = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .ToDictionary<MethodInfo, MethodInfo, Func<object?, object?[]?, object?>>(
                method => method,
                method => (_, _) =>
                {
                    lifecycle.Add(method.Name);
                    return Task.CompletedTask;
                });
        _testablePlatformServiceProvider.SetReflectionOperations(new SourceGeneratedReflectionOperations(
            new SourceGeneratedReflectionDataProvider
            {
                Assembly = type.Assembly,
                AssemblyName = type.Assembly.GetName().Name!,
                Types = [type],
                TypesByName = new Dictionary<string, Type> { [type.FullName!] = type },
                AssemblyAttributes = assemblyCondition is null ? [] : [assemblyCondition],
                TypeAttributes = new Dictionary<Type, Attribute[]>
                {
                    [type] = [new TestClassAttribute(), .. classConditions],
                },
                TypeMethodAttributes = new Dictionary<MethodInfo, Attribute[]>
                {
                    [test] = [new TestMethodAttribute(), .. methodConditions],
                    [type.GetMethod(nameof(AssemblyOSConditionProbe.AssemblyInitialize))!] = [new AssemblyInitializeAttribute()],
                    [type.GetMethod(nameof(AssemblyOSConditionProbe.AssemblyCleanup))!] = [new AssemblyCleanupAttribute()],
                    [type.GetMethod(nameof(AssemblyOSConditionProbe.ClassInitialize))!] = [new ClassInitializeAttribute()],
                    [type.GetMethod(nameof(AssemblyOSConditionProbe.ClassCleanup))!] = [new ClassCleanupAttribute()],
                    [type.GetMethod(nameof(AssemblyOSConditionProbe.TestInitialize))!] = [new TestInitializeAttribute()],
                    [type.GetMethod(nameof(AssemblyOSConditionProbe.TestCleanup))!] = [new TestCleanupAttribute()],
                },
                TypeMethodInvokers = invokers,
                TypeConstructorsInvoker = new Dictionary<Type, SourceGeneratedReflectionDataProvider.ConstructorInvoker[]>
                {
                    [type] =
                    [
                        new()
                        {
                            Invoker = _ =>
                            {
                                lifecycle.Add("Constructor");
                                return new AssemblyOSConditionProbe();
                            },
                        },
                    ],
                },
            }));
        const string source = "assembly-os-condition-source";
        _testablePlatformServiceProvider.MockFileOperations.Setup(value => value.LoadAssembly(source)).Returns(type.Assembly);
        var element = new UnitTestElement(CreateTestMethod(test.Name, type.FullName!, source, null));
        UnitTestRunner runner = CreateUnitTestRunner([element]);
        IAdapterMessageLogger logger = _mockMessageLogger.Object.ToAdapterMessageLogger();

        TestResult[] results = await runner.RunSingleTestAsync(element, _testRunParameters, logger);
        if (expectedOutcome == UnitTestOutcome.Ignored)
        {
            // Exercise the graceful-stop fallback on cached, uninitialized scopes.
            // A normally completed runnable test has already performed its cleanup.
            runner.ForceCleanup(_testRunParameters, logger);
        }

        TestResult result = results.Should().ContainSingle().Which;
        result.Outcome.Should().Be(expectedOutcome);
        result.IgnoreReason.Should().Be(expectedReason);
        result.TestFailureException.Should().BeNull();
        string[] expectedLifecycle = expectedOutcome == UnitTestOutcome.Passed
            ? ["AssemblyInitialize", "ClassInitialize", "Constructor", "TestInitialize", "Test", "TestCleanup", "ClassCleanup", "AssemblyCleanup"]
            : [];
        lifecycle.Should().Equal(expectedLifecycle);
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
    private sealed class AssemblyOSAlternativeConditionAttribute(bool isConditionMet) : ConditionBaseAttribute(ConditionMode.Include)
    {
        public override bool IsConditionMet => isConditionMet;

        public override string GroupName => "OSCondition";
    }

    // Lifecycle attributes live only in the per-case metadata above. Putting real
    // AssemblyInitialize/Cleanup attributes here would pollute other runner tests
    // that intentionally inspect this unit-test assembly with ordinary reflection.
    private sealed class AssemblyOSConditionProbe
    {
        public AssemblyOSConditionProbe()
        {
        }

        public static void AssemblyInitialize(TestContext context)
        {
        }

        public static void AssemblyCleanup()
        {
        }

        public static void ClassInitialize(TestContext context)
        {
        }

        public static void ClassCleanup()
        {
        }

        public void TestInitialize()
        {
        }

        public void TestCleanup()
        {
        }

        public void Test()
        {
        }
    }

    public async Task AssemblyCleanupRunsOnceWhenTheLastClassesCompleteConcurrently()
        => await AssertAssemblyCleanupRunsOnceWhenTheLastClassesCompleteConcurrentlyAsync(firstLastClassCompletesThroughATestThatDidNotRun: false);

    public async Task AssemblyCleanupRunsOnceWhenATestThatDidNotRunCompletesOneOfTheLastClassesConcurrently()
        => await AssertAssemblyCleanupRunsOnceWhenTheLastClassesCompleteConcurrentlyAsync(firstLastClassCompletesThroughATestThatDidNotRun: true);

    private async Task AssertAssemblyCleanupRunsOnceWhenTheLastClassesCompleteConcurrentlyAsync(bool firstLastClassCompletesThroughATestThatDidNotRun)
    {
        const string source = "concurrent-cleanup-source";

        // The unguarded end-of-assembly check lost the race in about 1-3% of the iterations before the fix.
        const int iterations = 1000;
        Type assemblyProbe = typeof(ConcurrentCleanupAssemblyProbe);
        Type[] lastClasses = [typeof(ConcurrentCleanupFirstLastClassProbe), typeof(ConcurrentCleanupSecondLastClassProbe)];
        MethodInfo notRunTest = lastClasses[0].GetMethod(nameof(ConcurrentCleanupFirstLastClassProbe.NotRunTest))!;
        int assemblyCleanups = 0;
        Barrier? classCleanupRendezvous = null;

        Dictionary<MethodInfo, Attribute[]> methodAttributes = new()
        {
            [assemblyProbe.GetMethod(nameof(ConcurrentCleanupAssemblyProbe.Test))!] = [new TestMethodAttribute()],
            [assemblyProbe.GetMethod(nameof(ConcurrentCleanupAssemblyProbe.AssemblyInitialize))!] = [new AssemblyInitializeAttribute()],
            [assemblyProbe.GetMethod(nameof(ConcurrentCleanupAssemblyProbe.AssemblyCleanup))!] = [new AssemblyCleanupAttribute()],
            [notRunTest] = [new TestMethodAttribute()],
        };
        Dictionary<MethodInfo, Func<object?, object?[]?, object?>> invokers = new()
        {
            [assemblyProbe.GetMethod(nameof(ConcurrentCleanupAssemblyProbe.Test))!] = (_, _) => Task.CompletedTask,
            [assemblyProbe.GetMethod(nameof(ConcurrentCleanupAssemblyProbe.AssemblyInitialize))!] = (_, _) => Task.CompletedTask,
            [assemblyProbe.GetMethod(nameof(ConcurrentCleanupAssemblyProbe.AssemblyCleanup))!] = (_, _) =>
            {
                Interlocked.Increment(ref assemblyCleanups);
                return Task.CompletedTask;
            },
            [notRunTest] = (_, _) => throw new InvalidOperationException("A test that did not run must not be invoked."),
        };
        Dictionary<Type, SourceGeneratedReflectionDataProvider.ConstructorInvoker[]> constructors = new()
        {
            [assemblyProbe] = [new() { Invoker = _ => new ConcurrentCleanupAssemblyProbe() }],
            [lastClasses[0]] = [new() { Invoker = _ => new ConcurrentCleanupFirstLastClassProbe() }],
            [lastClasses[1]] = [new() { Invoker = _ => new ConcurrentCleanupSecondLastClassProbe() }],
        };
        foreach (Type lastClass in lastClasses)
        {
            MethodInfo test = lastClass.GetMethod("Test")!;
            MethodInfo classCleanup = lastClass.GetMethod("ClassCleanup")!;
            methodAttributes[test] = [new TestMethodAttribute()];
            methodAttributes[classCleanup] = [new ClassCleanupAttribute()];
            invokers[test] = (_, _) => Task.CompletedTask;

            // Both last classes finish their cleanup at the same instant, so both workers then complete their class
            // and decide about the end-of-assembly cleanup concurrently.
            invokers[classCleanup] = (_, _) =>
            {
                classCleanupRendezvous!.SignalAndWait(TimeSpan.FromSeconds(30)).Should().BeTrue();
                return Task.CompletedTask;
            };
        }

        _testablePlatformServiceProvider.SetReflectionOperations(new SourceGeneratedReflectionOperations(
            new SourceGeneratedReflectionDataProvider
            {
                Assembly = assemblyProbe.Assembly,
                AssemblyName = assemblyProbe.Assembly.GetName().Name!,
                Types = [assemblyProbe, .. lastClasses],
                TypesByName = new[] { assemblyProbe }.Concat(lastClasses).ToDictionary(type => type.FullName!),
                TypeAttributes = new[] { assemblyProbe }.Concat(lastClasses).ToDictionary(type => type, _ => new Attribute[] { new TestClassAttribute() }),
                TypeMethodAttributes = methodAttributes,
                TypeMethodInvokers = invokers,
                TypeConstructorsInvoker = constructors,
            }));
        _testablePlatformServiceProvider.MockFileOperations.Setup(value => value.LoadAssembly(source)).Returns(assemblyProbe.Assembly);
        IAdapterMessageLogger logger = _mockMessageLogger.Object.ToAdapterMessageLogger();

        List<int> cleanupCounts = [];
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            var first = new UnitTestElement(CreateTestMethod("Test", assemblyProbe.FullName!, source, null));
            var lastA = new UnitTestElement(CreateTestMethod("Test", lastClasses[0].FullName!, source, null));
            var lastANotRun = new UnitTestElement(CreateTestMethod(notRunTest.Name, lastClasses[0].FullName!, source, null));
            var lastB = new UnitTestElement(CreateTestMethod("Test", lastClasses[1].FullName!, source, null));
            UnitTestRunner runner = CreateUnitTestRunner(firstLastClassCompletesThroughATestThatDidNotRun ? [first, lastA, lastANotRun, lastB] : [first, lastA, lastB]);
            (await runner.RunSingleTestAsync(first, _testRunParameters, logger)).Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Passed);
            if (firstLastClassCompletesThroughATestThatDidNotRun)
            {
                // The class still owes its [ClassCleanup], which the test that did not run triggers as the last one of the class.
                (await runner.RunSingleTestAsync(lastA, _testRunParameters, logger)).Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Passed);
            }

            using Barrier rendezvous = new(2);
            classCleanupRendezvous = rendezvous;
            Volatile.Write(ref assemblyCleanups, 0);
            Task<TestResult[]> completeLastA = firstLastClassCompletesThroughATestThatDidNotRun
                ? Task.Run(() => runner.NotifyTestNotRunAsync(lastANotRun, _testRunParameters, _testRunParameters, logger))
                : Task.Run(() => runner.RunSingleTestAsync(lastA, _testRunParameters, logger));
            Task<TestResult[]> completeLastB = Task.Run(() => runner.RunSingleTestAsync(lastB, _testRunParameters, logger));
            TestResult[][] results = await Task.WhenAll(completeLastA, completeLastB);

            // A test that did not run reports no result of its own; cleanup failures would surface as extra results.
            results[0].Select(result => result.Outcome).Should().Equal(firstLastClassCompletesThroughATestThatDidNotRun ? [] : [UnitTestOutcome.Passed]);
            results[1].Select(result => result.Outcome).Should().Equal(UnitTestOutcome.Passed);
            cleanupCounts.Add(Volatile.Read(ref assemblyCleanups));
        }

        cleanupCounts.Should().AllBeEquivalentTo(1, "[AssemblyCleanup] runs exactly once per runner (counts: {0})", string.Join(",", cleanupCounts.GroupBy(count => count).Select(group => $"{group.Key}x{group.Count()}")));
    }

    // Lifecycle attributes live only in the per-case metadata above, like AssemblyOSConditionProbe.
    private sealed class ConcurrentCleanupAssemblyProbe
    {
        public static void AssemblyInitialize(TestContext context)
        {
        }

        public static void AssemblyCleanup()
        {
        }

        public void Test()
        {
        }
    }

    private sealed class ConcurrentCleanupFirstLastClassProbe
    {
        public static void ClassCleanup()
        {
        }

        public void Test()
        {
        }

        public void NotRunTest()
        {
        }
    }

    private sealed class ConcurrentCleanupSecondLastClassProbe
    {
        public static void ClassCleanup()
        {
        }

        public void Test()
        {
        }
    }

    public async Task ExecuteShouldSkipTestAndSkipFillingIgnoreMessageIfIgnoreAttributeIsPresentOnTestClassButHasNoMessage()
    {
        Type type = typeof(TypeCacheTests.DummyTestClassWithIgnoreClass);
        MethodInfo methodInfo = type.GetMethod("TestMethod")!;
        TestMethod testMethod = CreateTestMethod(methodInfo.Name, type.FullName!, "A", displayName: null);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());

        var unitTestElement = new UnitTestElement(testMethod);
        UnitTestRunner unitTestRunner = CreateUnitTestRunner([unitTestElement]);
        TestResult[] results = await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

        results.Should().NotBeNull();
        results.Length.Should().Be(1);
        results[0].Outcome.Should().Be(UnitTestOutcome.Ignored);
        results[0].IgnoreReason.Should().Be(string.Empty);
    }

    public async Task ExecuteShouldSkipTestAndFillInMethodIgnoreMessageIfIgnoreAttributeIsPresentOnTestMethodAndHasMessage()
    {
        Type type = typeof(TypeCacheTests.DummyTestClassWithIgnoreTestWithMessage);
        MethodInfo methodInfo = type.GetMethod("TestMethod")!;
        TestMethod testMethod = CreateTestMethod(methodInfo.Name, type.FullName!, "A", displayName: null);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());

        var unitTestElement = new UnitTestElement(testMethod);
        UnitTestRunner unitTestRunner = CreateUnitTestRunner([unitTestElement]);
        TestResult[] results = await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

        results.Should().NotBeNull();
        results.Length.Should().Be(1);
        results[0].Outcome.Should().Be(UnitTestOutcome.Ignored);
        results[0].IgnoreReason.Should().Be("IgnoreTestMessage");
    }

    public async Task ExecuteShouldSkipTestAndSkipFillingIgnoreMessageIfIgnoreAttributeIsPresentOnTestMethodButHasNoMessage()
    {
        Type type = typeof(TypeCacheTests.DummyTestClassWithIgnoreTest);
        MethodInfo methodInfo = type.GetMethod("TestMethod")!;
        TestMethod testMethod = CreateTestMethod(methodInfo.Name, type.FullName!, "A", displayName: null);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());

        var unitTestElement = new UnitTestElement(testMethod);
        UnitTestRunner unitTestRunner = CreateUnitTestRunner([unitTestElement]);
        TestResult[] results = await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

        results.Should().NotBeNull();
        results.Length.Should().Be(1);
        results[0].Outcome.Should().Be(UnitTestOutcome.Ignored);
        results[0].IgnoreReason.Should().Be(string.Empty);
    }

    public async Task ExecuteShouldSkipTestAndFillInClassIgnoreMessageIfIgnoreAttributeIsPresentOnBothClassAndMethod()
    {
        Type type = typeof(TypeCacheTests.DummyTestClassWithIgnoreClassAndIgnoreTestWithMessage);
        MethodInfo methodInfo = type.GetMethod("TestMethod")!;
        TestMethod testMethod = CreateTestMethod(methodInfo.Name, type.FullName!, "A", displayName: null);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());

        var unitTestElement = new UnitTestElement(testMethod);
        UnitTestRunner unitTestRunner = CreateUnitTestRunner([unitTestElement]);
        TestResult[] results = await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

        results.Should().NotBeNull();
        results.Length.Should().Be(1);
        results[0].Outcome.Should().Be(UnitTestOutcome.Ignored);
        results[0].IgnoreReason.Should().Be("IgnoreTestClassMessage");
    }

    public async Task ExecuteShouldSkipTestAndFillInMethodIgnoreMessageIfIgnoreAttributeIsPresentOnBothClassAndMethodButClassHasNoMessage()
    {
        Type type = typeof(TypeCacheTests.DummyTestClassWithIgnoreClassWithNoMessageAndIgnoreTestWithMessage);
        MethodInfo methodInfo = type.GetMethod("TestMethod")!;
        TestMethod testMethod = CreateTestMethod(methodInfo.Name, type.FullName!, "A", displayName: null);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());

        var unitTestElement = new UnitTestElement(testMethod);
        UnitTestRunner unitTestRunner = CreateUnitTestRunner([unitTestElement]);
        TestResult[] results = await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

        results.Should().NotBeNull();
        results.Length.Should().Be(1);
        results[0].Outcome.Should().Be(UnitTestOutcome.Ignored);
        results[0].IgnoreReason.Should().Be("IgnoreTestMessage");
    }

    public async Task RunSingleTestShouldReturnTestResultIndicatingFailureIfThereIsAnyTypeInspectionExceptionWhenInspectingTestMethod()
    {
        Type type = typeof(TypeCacheTests.DummyTestClassWithTestMethods);
        TestMethod testMethod = CreateTestMethod("ImaginaryTestMethod", type.FullName!, "A", displayName: null);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());

        var unitTestElement = new UnitTestElement(testMethod);
        UnitTestRunner unitTestRunner = CreateUnitTestRunner([unitTestElement]);
        TestResult[] results = await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

        string expectedMessage = string.Format(
            CultureInfo.InvariantCulture,
            "Method {0}.{1} does not exist.",
            testMethod.FullClassName,
            testMethod.Name);

        results.Should().NotBeNull();
        results.Length.Should().Be(1);
        results[0].Outcome.Should().Be(UnitTestOutcome.Error);
        results[0].IgnoreReason.Should().Be(expectedMessage);
    }

    public async Task RunSingleTestShouldReturnTestResultsForAPassingTestMethod()
    {
        Type type = typeof(TypeCacheTests.DummyTestClassWithTestMethods);
        MethodInfo methodInfo = type.GetMethod("TestMethod")!;
        TestMethod testMethod = CreateTestMethod(methodInfo.Name, type.FullName!, "A", displayName: null);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());

        var unitTestElement = new UnitTestElement(testMethod);
        UnitTestRunner unitTestRunner = CreateUnitTestRunner([unitTestElement]);
        TestResult[] results = await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

        results.Should().NotBeNull();
        results.Length.Should().Be(1);
        results[0].Outcome.Should().Be(UnitTestOutcome.Passed);
        results[0].IgnoreReason.Should().BeNull();
    }

    public async Task RunSingleTestShouldSetTestsAsInProgressInTestContext()
    {
        Type type = typeof(DummyTestClass);
        MethodInfo methodInfo = type.GetMethod("TestMethodToTestInProgress")!;
        TestMethod testMethod = CreateTestMethod(methodInfo.Name, type.FullName!, "A", displayName: null);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());

        // Asserting in the test method execution flow itself.
        var unitTestElement = new UnitTestElement(testMethod);
        UnitTestRunner unitTestRunner = CreateUnitTestRunner([unitTestElement]);
        TestResult[] results = await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

        results.Should().NotBeNull();
        results.Length.Should().Be(1);
        results[0].Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    public async Task RunSingleTestShouldCallAssemblyInitializeAndClassInitializeMethodsInOrder()
    {
        var mockReflectHelper = new Mock<ReflectHelper>();

        Type type = typeof(DummyTestClassWithInitializeMethods);
        MethodInfo methodInfo = type.GetMethod("TestMethod")!;
        TestMethod testMethod = CreateTestMethod(methodInfo.Name, type.FullName!, "A", displayName: null);
        var unitTestElement = new UnitTestElement(testMethod);
        var unitTestRunner = new UnitTestRunner(new MSTestSettings(), [unitTestElement], mockReflectHelper.Object);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());
        mockReflectHelper.Setup(
            rh => rh.IsAttributeDefined<AssemblyInitializeAttribute>(type.GetMethod("AssemblyInitialize")!))
            .Returns(true);

        int validator = 1;
        DummyTestClassWithInitializeMethods.AssemblyInitializeMethodBody = () => validator <<= 2;
        DummyTestClassWithInitializeMethods.ClassInitializeMethodBody = () => validator >>= 2;

        await unitTestRunner.RunSingleTestAsync(unitTestElement, _testRunParameters, null!);

        validator.Should().Be(1);
    }

    public async Task RunSingleTestWhenAssemblyAndClassInitializeAlreadyPassedShouldTakeFastPathAndSkipContextAllocation()
    {
        var mockReflectHelper = new Mock<ReflectHelper>();

        Type type = typeof(DummyTestClassWithInitializeMethods);
        TestMethod testMethod1 = CreateTestMethod("TestMethod", type.FullName!, "A", displayName: null);
        TestMethod testMethod2 = CreateTestMethod("TestMethod2", type.FullName!, "A", displayName: null);
        // A third (never executed) test keeps the class "incomplete" so that running the second
        // test does not trigger class/assembly cleanup, isolating the init fast-path allocations.
        TestMethod testMethod3 = CreateTestMethod("TestMethod3", type.FullName!, "A", displayName: null);
        var unitTestElement1 = new UnitTestElement(testMethod1);
        var unitTestElement2 = new UnitTestElement(testMethod2);
        var unitTestElement3 = new UnitTestElement(testMethod3);
        var unitTestRunner = new UnitTestRunner(new MSTestSettings(), [unitTestElement1, unitTestElement2, unitTestElement3], mockReflectHelper.Object);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());
        mockReflectHelper.Setup(
            rh => rh.IsAttributeDefined<AssemblyInitializeAttribute>(type.GetMethod("AssemblyInitialize")!))
            .Returns(true);

        DummyTestClassWithInitializeMethods.AssemblyInitializeMethodBody = () => { };
        DummyTestClassWithInitializeMethods.ClassInitializeMethodBody = () => { };

        // First test in the assembly/class goes through the slow path, which allocates dedicated
        // contexts for assembly initialize and class initialize.
        TestResult[] firstResults = await unitTestRunner.RunSingleTestAsync(unitTestElement1, _testRunParameters, null!);
        firstResults[0].Outcome.Should().Be(UnitTestOutcome.Passed);
        int contextsAllocatedForFirstRun = _testablePlatformServiceProvider.GetTestContextCallCount;

        // Second test takes both the assembly-init and class-init fast paths, so neither an
        // assembly-init nor a class-init context is allocated, and the test still passes.
        TestResult[] secondResults = await unitTestRunner.RunSingleTestAsync(unitTestElement2, _testRunParameters, null!);
        secondResults[0].Outcome.Should().Be(UnitTestOutcome.Passed);
        int contextsAllocatedForSecondRun = _testablePlatformServiceProvider.GetTestContextCallCount - contextsAllocatedForFirstRun;

        // The fast-path run allocates strictly fewer TestContext instances than the slow-path run
        // because it skips both the assembly-init and class-init contexts.
        contextsAllocatedForSecondRun.Should().BeLessThan(contextsAllocatedForFirstRun);
    }

    public async Task RunSingleTestWhenClassInitializeAlreadyFailedShouldTakeFastPathAndReturnCachedFailure()
    {
        Type type = typeof(DummyTestClassWithFailingClassInitialize);
        TestMethod testMethod1 = CreateTestMethod("TestMethod", type.FullName!, "A", displayName: null);
        TestMethod testMethod2 = CreateTestMethod("TestMethod2", type.FullName!, "A", displayName: null);
        // A third (never executed) test keeps the class "incomplete" so that running the second
        // test does not trigger class/assembly cleanup, isolating the init fast-path allocations.
        TestMethod testMethod3 = CreateTestMethod("TestMethod3", type.FullName!, "A", displayName: null);
        var unitTestElement1 = new UnitTestElement(testMethod1);
        var unitTestElement2 = new UnitTestElement(testMethod2);
        var unitTestElement3 = new UnitTestElement(testMethod3);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());

        UnitTestRunner unitTestRunner = CreateUnitTestRunner([unitTestElement1, unitTestElement2, unitTestElement3]);

        // First test in the class runs class initialize through the slow path (allocating a
        // dedicated class-init context) and it fails.
        TestResult[] firstResults = await unitTestRunner.RunSingleTestAsync(unitTestElement1, _testRunParameters, null!);
        firstResults[0].Outcome.Should().Be(UnitTestOutcome.Failed);
        int contextsAllocatedForFirstRun = _testablePlatformServiceProvider.GetTestContextCallCount;

        // Second test takes the class-init fast path: it returns the cached failure clone without
        // allocating a class-init context, while still reporting the cached failure outcome.
        TestResult[] secondResults = await unitTestRunner.RunSingleTestAsync(unitTestElement2, _testRunParameters, null!);
        secondResults[0].Outcome.Should().Be(UnitTestOutcome.Failed);
        int contextsAllocatedForSecondRun = _testablePlatformServiceProvider.GetTestContextCallCount - contextsAllocatedForFirstRun;

        // The fast-path run allocates strictly fewer TestContext instances than the slow-path run
        // because it skips the class-init context.
        contextsAllocatedForSecondRun.Should().BeLessThan(contextsAllocatedForFirstRun);
    }

    public async Task RunSingleTestShouldDeferClassCleanupContextAllocationToLastTestInClass()
    {
        Type type = typeof(DummyTestClassWithCleanupMethods);
        TestMethod testMethod1 = CreateTestMethod("TestMethod", type.FullName!, "A", displayName: null);
        TestMethod testMethod2 = CreateTestMethod("TestMethod2", type.FullName!, "A", displayName: null);
        TestMethod testMethod3 = CreateTestMethod("TestMethod3", type.FullName!, "A", displayName: null);
        var unitTestElement1 = new UnitTestElement(testMethod1);
        var unitTestElement2 = new UnitTestElement(testMethod2);
        var unitTestElement3 = new UnitTestElement(testMethod3);
        UnitTestRunner unitTestRunner = CreateUnitTestRunner([unitTestElement1, unitTestElement2, unitTestElement3]);

        _testablePlatformServiceProvider.MockFileOperations.Setup(fo => fo.LoadAssembly("A"))
            .Returns(Assembly.GetExecutingAssembly());

        DummyTestClassWithCleanupMethods.ClassCleanupMethodBody = () => { };
        DummyTestClassWithCleanupMethods.AssemblyCleanupMethodBody = () => { };

        // Run the first test to warm up assembly/class initialize (slow path, sets cached results).
        TestResult[] firstResults = await unitTestRunner.RunSingleTestAsync(unitTestElement1, _testRunParameters, null!);
        firstResults[0].Outcome.Should().Be(UnitTestOutcome.Passed);

        // Second test (non-last): both assembly-init and class-init take the fast path (no contexts),
        // and the class-cleanup context is NOT allocated (deferred to the last test).
        int countBeforeSecond = _testablePlatformServiceProvider.GetTestContextCallCount;
        TestResult[] secondResults = await unitTestRunner.RunSingleTestAsync(unitTestElement2, _testRunParameters, null!);
        secondResults[0].Outcome.Should().Be(UnitTestOutcome.Passed);
        int allocationsForSecond = _testablePlatformServiceProvider.GetTestContextCallCount - countBeforeSecond;

        // Third test (last in class): takes fast paths for init, but allocates a class-cleanup context
        // and an assembly-cleanup context. Allocation count must exceed the middle test's count.
        int countBeforeThird = _testablePlatformServiceProvider.GetTestContextCallCount;
        TestResult[] thirdResults = await unitTestRunner.RunSingleTestAsync(unitTestElement3, _testRunParameters, null!);
        thirdResults[0].Outcome.Should().Be(UnitTestOutcome.Passed);
        int allocationsForThird = _testablePlatformServiceProvider.GetTestContextCallCount - countBeforeThird;

        // The last-test run allocates exactly two more contexts than a non-last test: the class-cleanup
        // context and the assembly-cleanup context, both of which are deferred from all non-last tests.
        // Asserting the exact delta (rather than a loose "greater than") catches the regression this test
        // guards against, where a non-last test mistakenly allocates the deferred class-cleanup context.
        allocationsForThird.Should().Be(allocationsForSecond + 2);
    }

    #endregion

    #region private helpers

    private MSTestSettings GetSettingsWithDebugTrace(bool captureDebugTraceValue)
    {
        string runSettingsXml =
            $"""
             <RunSettings>
               <MSTest>
                 <CaptureTraceOutput>{captureDebugTraceValue}</CaptureTraceOutput>
               </MSTest>
             </RunSettings>
             """;

        _testablePlatformServiceProvider.MockSettingsProvider.Setup(sp => sp.Load(It.IsAny<XmlReader>()))
            .Callback((XmlReader actualReader) =>
            {
                actualReader.Read();
                actualReader.ReadInnerXml();
            });

        var settings = MSTestSettings.GetSettings(runSettingsXml, MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger());
        settings.Should().NotBeNull();
        return settings;
    }

    #endregion

    #region Dummy implementations

    [DummyTestClass]
    private class DummyTestClass
    {
        public TestContext TestContext { get; set; } = null!;

        [TestMethod]
#pragma warning disable RS0030 // Do not use banned APIs
        public void TestMethodToTestInProgress() => Assert.AreEqual(UnitTestOutcome.InProgress, TestContext.CurrentTestOutcome);
#pragma warning restore RS0030 // Do not use banned APIs
    }

#if !WINDOWS_UWP && !WIN_UI
    [DummyTestClass]
    private class DummyTestClassWithAssertionFailure
    {
        public TestContext TestContext { get; set; } = null!;

        [TestMethod]
#pragma warning disable RS0030 // Do not use banned APIs - exercising the framework assertion hook through the adapter.
        public async Task TestMethod()
        {
            await Task.Yield();
            Assert.AreEqual(42, 41);
        }
#pragma warning restore RS0030 // Do not use banned APIs
    }

    private sealed class AssertionBeforeInvokeTestMethodAttribute : TestMethodAttribute
    {
#pragma warning disable RS0030 // Do not use banned APIs - exercising assertion capture in custom attribute code.
        public override Task<TestResult[]> ExecuteAsync(ITestMethod testMethod)
        {
            Assert.Fail("attribute failure");
            return Task.FromResult(Array.Empty<TestResult>());
        }
#pragma warning restore RS0030 // Do not use banned APIs
    }

    private sealed class AssertionThenEmptyResultsTestMethodAttribute : TestMethodAttribute
    {
#pragma warning disable RS0030 // Do not use banned APIs - exercising assertion capture before an empty result.
        public override Task<TestResult[]> ExecuteAsync(ITestMethod testMethod)
        {
            try
            {
                Assert.Fail("empty result failure");
            }
            catch (AssertFailedException)
            {
            }

            return Task.FromResult(Array.Empty<TestResult>());
        }
#pragma warning restore RS0030 // Do not use banned APIs
    }

    [DummyTestClass]
    private class DummyTestClassWithAttributeAssertionFailure
    {
        [AssertionBeforeInvokeTestMethod]
        public void TestMethod()
        {
        }
    }

    [DummyTestClass]
    private class DummyTestClassWithEmptyAttributeResult
    {
        [AssertionThenEmptyResultsTestMethod]
        public void TestMethod()
        {
        }
    }
#endif

    [DummyTestClass]
    private class DummyTestClassWithInitializeMethods
    {
        public static Action AssemblyInitializeMethodBody { get; set; } = null!;

        public static Action ClassInitializeMethodBody { get; set; } = null!;

        // The reflectHelper instance would set the AssemblyInitialize attribute here before running any tests.
        // Setting an attribute causes conflicts with other tests.
        public static void AssemblyInitialize(TestContext tc) => AssemblyInitializeMethodBody.Invoke();

        [ClassInitialize]
        public static void ClassInitialize(TestContext tc) => ClassInitializeMethodBody.Invoke();

        [TestMethod]
        public void TestMethod()
        {
        }

        [TestMethod]
        public void TestMethod2()
        {
        }

        [TestMethod]
        public void TestMethod3()
        {
        }
    }

    [DummyTestClass]
    private class DummyTestClassWithFailingClassInitialize
    {
        [ClassInitialize]
        public static void ClassInitialize(TestContext tc) => throw new InvalidOperationException("Class initialize failure.");

        [TestMethod]
        public void TestMethod()
        {
        }

        [TestMethod]
        public void TestMethod2()
        {
        }

        [TestMethod]
        public void TestMethod3()
        {
        }
    }

    [DummyTestClass]
    private class DummyTestClassWithCleanupMethods
    {
        public static Action AssemblyCleanupMethodBody { get; set; } = null!;

        public static Action ClassCleanupMethodBody { get; set; } = null!;

        public static Action<TestContext> TestMethodBody { get; set; } = null!;

        public TestContext TestContext { get; set; } = null!;

        [AssemblyCleanup]
        public static void AssemblyCleanup() => AssemblyCleanupMethodBody?.Invoke();

        [ClassCleanup]
        public static void ClassCleanup() => ClassCleanupMethodBody?.Invoke();

        [TestMethod]
        public void TestMethod() => TestMethodBody?.Invoke(TestContext);

        [TestMethod]
        public void TestMethod2() => TestMethodBody?.Invoke(TestContext);

        [TestMethod]
        public void TestMethod3() => TestMethodBody?.Invoke(TestContext);
    }

    private class DummyTestClassAttribute : TestClassAttribute;

    #endregion

    public void LiveWriterEncodingPreservesCodecBoundariesWithoutEmittingPreamble()
    {
        using var stream = new MemoryStream();
        using TextWriter writer = UnitTestRunner.CreateLiveOutputWriter(stream, new UTF8Encoding(true, true));
        writer.Write("AΩ中");
        writer.Flush();
        byte[] expected = [0x41, 0xCE, 0xA9, 0xE4, 0xB8, 0xAD];
        stream.ToArray().Should().Equal(expected);
        Encoding codec = writer.Encoding;
        char[] input = ['A', 'Ω', '中'];
        codec.GetByteCount(input, 0, 3).Should().Be(6);
        byte[] bytes = new byte[10];
        codec.GetBytes(input, 0, 3, bytes, 2).Should().Be(6);
        bytes.Should().Equal(0, 0, 0x41, 0xCE, 0xA9, 0xE4, 0xB8, 0xAD, 0, 0);
        codec.GetCharCount(expected, 0, expected.Length).Should().Be(3);
        char[] output = ['?', '?', '?', '?', '?'];
        codec.GetChars(expected, 0, expected.Length, output, 1).Should().Be(3);
        output.Should().Equal('?', 'A', 'Ω', '中', '?');
        codec.GetMaxByteCount(3).Should().Be(12);
        codec.GetMaxCharCount(6).Should().Be(7);
        Decoder decoder = codec.GetDecoder();
        char[] first = new char[3];
        decoder.GetChars(expected, 0, 2, first, 0, false).Should().Be(1);
        first[0].Should().Be('A');
        char[] rest = new char[3];
        decoder.GetChars(expected, 2, 4, rest, 0, true).Should().Be(2);
        rest.Take(2).Should().Equal('Ω', '中');
        Action malformed = () => codec.GetBytes(['\uD800'], 0, 1, bytes, 0);
        malformed.Should().ThrowExactly<EncoderFallbackException>();
    }

    public async Task SynchronousAndNotRunEntryPointsPreserveCountdownAndValidation()
    {
        var element = new UnitTestElement(CreateTestMethod("Missing", "MissingType", "source", null));
        _testablePlatformServiceProvider.MockFileOperations.Setup(value => value.LoadAssembly("source")).Returns(typeof(UnitTestRunnerTests).Assembly);
        UnitTestRunner synchronous = CreateUnitTestRunner([element]);
        TestResult[] missing = synchronous.RunSingleTest(element, _testRunParameters, _mockMessageLogger.Object.ToAdapterMessageLogger());
        missing.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.NotFound);
        UnitTestRunner notify = CreateUnitTestRunner([element]);
        notify.NotifyTestNotRun(element, _testRunParameters, _testRunParameters, _mockMessageLogger.Object.ToAdapterMessageLogger()).Should().BeEmpty();
        UnitTestRunner invalid = CreateUnitTestRunner([element]);
        Func<Task> absentElement = () => invalid.NotifyTestNotRunAsync(null!, _testRunParameters, _testRunParameters, _mockMessageLogger.Object.ToAdapterMessageLogger());
        Func<Task> absentLifecycle = () => invalid.RunSingleTestAsync(element, _testRunParameters, null!, _mockMessageLogger.Object.ToAdapterMessageLogger());

        (await absentElement.Should().ThrowExactlyAsync<ArgumentNullException>()).WithParameterName("unitTestElement");
        (await absentLifecycle.Should().ThrowExactlyAsync<ArgumentNullException>()).WithParameterName("lifecycleContextProperties");
    }

    public async Task CleanupFailuresAfterIgnoredTailAreAttributedToTheLastRunnableTest()
    {
        Type type = typeof(DummyTestClassWithCleanupMethods);
        MethodInfo ignored = type.GetMethod(nameof(DummyTestClassWithCleanupMethods.TestMethod2))!;
        _testablePlatformServiceProvider.SetReflectionOperations(new Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.SourceGeneration.SourceGeneratedReflectionOperations(
            new Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.SourceGeneration.SourceGeneratedReflectionDataProvider
            {
                Assembly = type.Assembly,
                AssemblyName = type.Assembly.GetName().Name!,
                Types = [type],
                TypeMethodAttributes = new Dictionary<MethodInfo, Attribute[]> { [ignored] = [new TestMethodAttribute(), new IgnoreAttribute("selected but ignored")] },
            }));
        _testablePlatformServiceProvider.MockFileOperations.Setup(value => value.LoadAssembly("cleanup-source")).Returns(type.Assembly);
        var first = new UnitTestElement(CreateTestMethod(nameof(DummyTestClassWithCleanupMethods.TestMethod), type.FullName!, "cleanup-source", null));
        var last = new UnitTestElement(CreateTestMethod(nameof(DummyTestClassWithCleanupMethods.TestMethod2), type.FullName!, "cleanup-source", null));
        Action oldAssembly = DummyTestClassWithCleanupMethods.AssemblyCleanupMethodBody;
        Action oldClass = DummyTestClassWithCleanupMethods.ClassCleanupMethodBody;
        Action<TestContext> oldBody = DummyTestClassWithCleanupMethods.TestMethodBody;
        DummyTestClassWithCleanupMethods.AssemblyCleanupMethodBody = () => throw new InvalidOperationException("assembly cleanup sentinel");
        DummyTestClassWithCleanupMethods.ClassCleanupMethodBody = () => throw new InvalidOperationException("class cleanup sentinel");
        DummyTestClassWithCleanupMethods.TestMethodBody = context => context.WriteLine("body executed");
        try
        {
            UnitTestRunner runner = CreateUnitTestRunner([first, last]);
            TestResult[] passed = await runner.RunSingleTestAsync(first, _testRunParameters, _mockMessageLogger.Object.ToAdapterMessageLogger());
            passed.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Passed);

            TestResult[] tail = await runner.RunSingleTestAsync(last, _testRunParameters, _mockMessageLogger.Object.ToAdapterMessageLogger());

            tail.Select(result => result.Outcome).Should().Equal(UnitTestOutcome.Ignored, UnitTestOutcome.Failed, UnitTestOutcome.Failed);
            tail[0].IgnoreReason.Should().Be("selected but ignored");
            tail[1].AssociatedUnitTestElement.Should().BeSameAs(first);
            tail[2].AssociatedUnitTestElement.Should().BeSameAs(first);
            tail[1].TestFailureException.Should().BeOfType<TestFailedException>().Which.InnerException!.Message.Should().Be("class cleanup sentinel");
            tail[2].TestFailureException.Should().BeOfType<TestFailedException>().Which.InnerException!.Message.Should().Be("assembly cleanup sentinel");
        }
        finally
        {
            DummyTestClassWithCleanupMethods.AssemblyCleanupMethodBody = oldAssembly;
            DummyTestClassWithCleanupMethods.ClassCleanupMethodBody = oldClass;
            DummyTestClassWithCleanupMethods.TestMethodBody = oldBody;
        }
    }

    public async Task AssemblyContextFailureProducesTheOriginalInfrastructureDiagnostic()
    {
        Type type = typeof(DummyTestClassWithInitializeMethods);
        _testablePlatformServiceProvider.SetReflectionOperations(new Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.SourceGeneration.SourceGeneratedReflectionOperations(
            new Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.SourceGeneration.SourceGeneratedReflectionDataProvider
            {
                Assembly = type.Assembly,
                AssemblyName = type.Assembly.GetName().Name!,
                Types = [type],
            }));
        _testablePlatformServiceProvider.MockFileOperations.Setup(value => value.LoadAssembly("context-source")).Returns(type.Assembly);
        var proxy = new Mock<IPlatformServiceProvider>();
        proxy.SetupGet(value => value.ReflectionOperations).Returns(_testablePlatformServiceProvider.ReflectionOperations);
        proxy.SetupGet(value => value.FileOperations).Returns(_testablePlatformServiceProvider.FileOperations);
        proxy.SetupGet(value => value.AdapterTraceLogger).Returns(_testablePlatformServiceProvider.AdapterTraceLogger);
        proxy.SetupGet(value => value.ThreadOperations).Returns(_testablePlatformServiceProvider.ThreadOperations);
        proxy.SetupProperty(value => value.TestRunCancellationToken, new TestRunCancellationToken());
        bool injected = false;
        proxy.Setup(value => value.GetTestContext(
            It.IsAny<Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface.ObjectModel.ITestMethod?>(),
            It.IsAny<string?>(), It.IsAny<IDictionary<string, object?>>(), It.IsAny<IAdapterMessageLogger>(), It.IsAny<UnitTestOutcome>()))
            .Returns<Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface.ObjectModel.ITestMethod?, string?, IDictionary<string, object?>, IAdapterMessageLogger, UnitTestOutcome>(
                (method, className, properties, logger, outcome) =>
                {
                    ITestContext context = _testablePlatformServiceProvider.GetTestContext(method, className, properties, logger, outcome);
                    if (method is null && className is null && !injected)
                    {
                        injected = true;
                        var failing = new Mock<ITestContext>();
                        failing.SetupSequence(value => value.Context).Throws(new InvalidOperationException("assembly context unavailable")).Returns(context.Context);
                        return failing.Object;
                    }

                    return context;
                });
        var element = new UnitTestElement(CreateTestMethod(nameof(DummyTestClassWithInitializeMethods.TestMethod), type.FullName!, "context-source", null));
        PlatformServiceProvider.Instance = proxy.Object;
        try
        {
            UnitTestRunner runner = CreateUnitTestRunner([element]);

            TestResult[] result = await runner.RunSingleTestAsync(element, _testRunParameters, _mockMessageLogger.Object.ToAdapterMessageLogger());

            result.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Error);
            result[0].TestFailureException.Should().BeOfType<TestFailedException>().Which.Message.Should().Be("assembly context unavailable");
            injected.Should().BeTrue();
        }
        finally
        {
            PlatformServiceProvider.Instance = _testablePlatformServiceProvider;
        }
    }

    public Task RunSingleTestExpectedDuration_IOExceptionPreservesResultsAndCleanup()
        => AssertExpectedDurationDeliveryFailureAsync(
            new IOException("warning transport failed"),
            "System.IO.IOException: warning transport failed");

    public Task RunSingleTestExpectedDuration_OperationCanceledExceptionPreservesResultsAndCleanup()
        => AssertExpectedDurationDeliveryFailureAsync(
            new OperationCanceledException("warning transport cancelled"),
            "System.OperationCanceledException: warning transport cancelled");

    public Task RunSingleTestExpectedDuration_HostExceptionPreservesResultsAndCleanup()
        => AssertExpectedDurationDeliveryFailureAsync(
            new InvalidOperationException("warning host failed"),
            "System.InvalidOperationException: warning host failed");

    public Task RunSingleTestExpectedDuration_TraceFailurePreservesResultsAndCleanup()
        => AssertExpectedDurationDeliveryFailureAsync(
            new IOException("warning transport failed"),
            "System.IO.IOException: warning transport failed",
            new InvalidOperationException("trace transport failed"),
            "System.InvalidOperationException: trace transport failed");

    public Task RunSingleTestExpectedDuration_ThrowingExceptionMessagePreservesResultsAndCleanup()
    {
        string exceptionType = typeof(ThrowingWarningMessageException).FullName!;
        return AssertExpectedDurationDeliveryFailureAsync(
            new ThrowingWarningMessageException(),
            $"{exceptionType}: (Failed to get the message for an exception of type {exceptionType} due to an exception.)");
    }

    private async Task AssertExpectedDurationDeliveryFailureAsync(
        Exception deliveryException,
        string formattedDeliveryFailure,
        Exception? traceException = null,
        string? formattedTraceFailure = null)
    {
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUICulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            CultureInfo.CurrentUICulture = new CultureInfo("en-US");
            Type type = typeof(DummyTestClassWithCleanupMethods);
            MethodInfo method = type.GetMethod(nameof(DummyTestClassWithCleanupMethods.TestMethod))!;
            MethodInfo classCleanup = type.GetMethod(nameof(DummyTestClassWithCleanupMethods.ClassCleanup))!;
            MethodInfo assemblyCleanup = type.GetMethod(nameof(DummyTestClassWithCleanupMethods.AssemblyCleanup))!;
            List<string> cleanupEvents = [];
            var originalFailure = new InvalidOperationException("completed failure sentinel");
            var passedId = new Guid("10101010-1010-1010-1010-101010101010");
            var failedId = new Guid("20202020-2020-2020-2020-202020202020");
            var parentId = new Guid("30303030-3030-3030-3030-303030303030");
            TestResult[] completed =
            [
                new()
                {
                    Outcome = UnitTestOutcome.Passed,
                    DisplayName = "passing row",
                    Duration = TimeSpan.FromTicks(1_501_250),
                    ExecutionId = passedId,
                    ParentExecId = parentId,
                    TestContextMessages = "passing authored output",
                    LogOutput = "passing stdout",
                },
                new()
                {
                    Outcome = UnitTestOutcome.Failed,
                    DisplayName = "failing row",
                    Duration = TimeSpan.FromTicks(2_005_000),
                    ExecutionId = failedId,
                    ParentExecId = parentId,
                    TestFailureException = originalFailure,
                    TestContextMessages = "failing authored output",
                    LogError = "failing stderr",
                },
            ];
            var executor = new CompletedDurationResultsAttribute(completed);
            _testablePlatformServiceProvider.SetReflectionOperations(new SourceGeneratedReflectionOperations(
                new SourceGeneratedReflectionDataProvider
                {
                    Assembly = type.Assembly,
                    AssemblyName = type.Assembly.GetName().Name!,
                    Types = [type],
                    TypeMethodAttributes = new Dictionary<MethodInfo, Attribute[]>
                    {
                        [method] = [executor, new ExpectedDurationAttribute(100)],
                    },
                    TypeMethodInvokers = new Dictionary<MethodInfo, Func<object?, object?[]?, object?>>
                    {
                        [classCleanup] = (_, _) =>
                        {
                            cleanupEvents.Add("class cleanup");
                            return Task.CompletedTask;
                        },
                        [assemblyCleanup] = (_, _) =>
                        {
                            cleanupEvents.Add("assembly cleanup");
                            return Task.CompletedTask;
                        },
                    },
                }));
            _testablePlatformServiceProvider.MockFileOperations.Setup(value => value.LoadAssembly("duration-warning-source"))
                .Returns(type.Assembly);
            _testablePlatformServiceProvider.MockTraceLogger.SetupGet(value => value.IsWarningEnabled).Returns(true);
            if (traceException is not null)
            {
                _testablePlatformServiceProvider.MockTraceLogger.Setup(value => value.Warning(It.IsAny<string>()))
                    .Throws(traceException);
            }

            List<string> warningAttempts = [];
            var logger = new Mock<IAdapterMessageLogger>();
            logger.Setup(value => value.SendMessage(MessageLevel.Warning, It.IsAny<string>()))
                .Callback<MessageLevel, string>((_, message) =>
                {
                    warningAttempts.Add(message);
                    if (warningAttempts.Count == 1)
                    {
                        throw deliveryException;
                    }
                });
            var element = new UnitTestElement(CreateTestMethod(method.Name, type.FullName!, "duration-warning-source", null));
            UnitTestRunner runner = CreateUnitTestRunner([element]);
            TestResult[] results = [];
            Exception? escaped = null;
            try
            {
                results = await runner.RunSingleTestAsync(element, _testRunParameters, logger.Object);
            }
            catch (Exception exception)
            {
                // A hostile virtual Message getter can also escape the outer runner's
                // error-conversion path. Treat that as the regression, not a harness fault.
                escaped = exception;
            }

            string identity = $"{type.FullName}.TestMethod";
            string passedWarning = $"Test '{identity} (passing row)' took 150.1250 ms, exceeding its expected maximum duration of 100 ms.";
            string failedWarning = $"Test '{identity} (failing row)' took 200.5000 ms, exceeding its expected maximum duration of 100 ms.";
            string deliveryFailure = $"Failed to display the expected-duration warning for test '{identity} (passing row)': {formattedDeliveryFailure}";
            using (new AssertionScope())
            {
                escaped.Should().BeNull("an advisory sink must not throw out of the test runner");
                results.Select(result => result.Outcome).Should().Equal(
                    [UnitTestOutcome.Passed, UnitTestOutcome.Failed],
                    "advisory delivery failures must not replace completed results with Error");
                cleanupEvents.Should().Equal("class cleanup", "assembly cleanup");
                executor.Calls.Should().Be(1);
                warningAttempts.Should().Equal(passedWarning, failedWarning);
                _testablePlatformServiceProvider.MockTraceLogger.Invocations
                    .Where(invocation => invocation.Method.Name == nameof(ITraceLogger.Warning) && invocation.Arguments.Count == 1)
                    .Select(invocation => (string)invocation.Arguments[0])
                    .Should().Equal(deliveryFailure);

                if (results.Length == 2)
                {
                    results.Select(result => result.ExecutionId).Should().Equal(passedId, failedId);
                    results.Select(result => result.ParentExecId).Should().Equal(parentId, parentId);
                    results.Select(result => result.Duration).Should().Equal(TimeSpan.FromTicks(1_501_250), TimeSpan.FromTicks(2_005_000));
                    results.Select(result => result.DisplayName).Should().Equal("passing row", "failing row");
                    results[0].TestFailureException.Should().BeNull();
                    results[1].TestFailureException.Should().BeSameAs(originalFailure);
                    results[1].ExceptionMessage.Should().Be("completed failure sentinel");
                    results[0].LogOutput.Should().Be("passing stdout");
                    results[1].LogError.Should().Be("failing stderr");
                    List<string> expectedPassingOutput = ["passing authored output", passedWarning, deliveryFailure];
                    if (traceException is not null)
                    {
                        expectedPassingOutput.Add($"Failed to trace the expected-duration warning delivery failure: {formattedTraceFailure}");
                    }

                    DiagnosticLines(results[0].TestContextMessages).Should().Equal(expectedPassingOutput);
                    DiagnosticLines(results[1].TestContextMessages).Should().Equal("failing authored output", failedWarning);
                }
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUICulture;
        }
    }

    private static IEnumerable<string> DiagnosticLines(string? output)
        => (output ?? string.Empty).Replace("\r\n", "\n").Split('\n').Where(line => line.Length != 0);

    private sealed class CompletedDurationResultsAttribute(TestResult[] results) : TestMethodAttribute
    {
        internal int Calls { get; private set; }

        public override Task<TestResult[]> ExecuteAsync(ITestMethod testMethod)
        {
            Calls++;
            return Task.FromResult(results);
        }
    }

    private sealed class ThrowingWarningMessageException : Exception
    {
        public override string Message => throw new InvalidOperationException("warning Message getter failed");
    }

#if WIN_UI || WINDOWS_UWP
    public void UnsupportedDiagnosticsCaptureIsReportedAndDisabled()
    {
        AssertionFailureSettings.CaptureDiagnosticsOnFailure = static (_, _, _) => { };
        MSTestSettings settings = MSTestSettings.GetSettings(
            "<RunSettings><MSTest><CaptureAssertionFailureDiagnostics>true</CaptureAssertionFailureDiagnostics></MSTest></RunSettings>",
            MSTestSettings.SettingsName, _mockMessageLogger.Object.ToAdapterMessageLogger())!;

        _ = new UnitTestRunner(settings, []);

        _testablePlatformServiceProvider.MockTraceLogger.Verify(
            value => value.Warning(
            "CaptureAssertionFailureDiagnostics is not supported on UWP or WinUI and will be ignored."), Times.Once);
        AssertionFailureSettings.CaptureDiagnosticsOnFailure.Should().BeNull();
    }
#endif
}
