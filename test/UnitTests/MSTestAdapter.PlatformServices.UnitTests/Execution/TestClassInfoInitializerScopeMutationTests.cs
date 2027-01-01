// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Resources;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.Execution;

public sealed class TestClassInfoInitializerScopeMutationTests : TestContainer
{
    public async Task ClassInitialize_ReportsTheStartingAndCompletedScopeOfTheClass()
    {
        using var harness = new Harness();
        harness.Class.ClassInitializeMethod = Method(nameof(ScopeFixture.InitializeClass));
        harness.Assembly.FixtureScopeStartingHooks.Add(Method(nameof(ScopeFixture.RecordStarting)));
        harness.Assembly.FixtureScopeCompletedHooks.Add(Method(nameof(ScopeFixture.RecordCompleted)));

        List<(string Phase, FixtureScopeContext Context)> scopes = await harness.CaptureScopesAsync(
            () => harness.Class.RunClassInitializeAsync(harness.CreateContext()));

        scopes.Select(s => (s.Phase, s.Context.Kind, s.Context.ClassName, s.Context.Exception)).Should().Equal(
            ("starting", FixtureScopeKind.ClassInitialize, typeof(ScopeFixture).FullName, null),
            ("completed", FixtureScopeKind.ClassInitialize, typeof(ScopeFixture).FullName, null));
        scopes[0].Context.ScopeId.Should().Be(scopes[1].Context.ScopeId);
        harness.Events.Should().Equal("class");
    }

    public async Task FailingClassInitialize_ReportsTheFailureToTheCompletedScopeOnly()
    {
        using var harness = new Harness();
        harness.Class.ClassInitializeMethod = Method(nameof(ScopeFixture.ThrowingInitialize));
        harness.Assembly.FixtureScopeStartingHooks.Add(Method(nameof(ScopeFixture.RecordStarting)));
        harness.Assembly.FixtureScopeCompletedHooks.Add(Method(nameof(ScopeFixture.RecordCompleted)));

        List<(string Phase, FixtureScopeContext Context)> scopes = await harness.CaptureScopesAsync(async () =>
        {
            Func<Task> run = () => harness.Class.RunClassInitializeAsync(harness.CreateContext());
            await run.Should().ThrowAsync<TestFailedException>();
        });

        scopes.Select(s => s.Phase).Should().Equal("starting", "completed");
        scopes[0].Context.Exception.Should().BeNull();
        scopes[1].Context.Exception.Should().NotBeNull();
        scopes[1].Context.Exception!.GetBaseException().Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("init failure");
    }

    public async Task FailingClassInitialize_IsCountedAsAFailedClassInitializeFixture()
    {
        using var harness = new Harness();
        harness.Class.ClassInitializeMethod = Method(nameof(ScopeFixture.ThrowingInitialize));
        var collector = new MSTestTelemetryDataCollector();
        MSTestTelemetryDataCollector? previous = MSTestTelemetryDataCollector.Current;
        MSTestTelemetryDataCollector.Current = collector;
        try
        {
            Func<Task> run = () => harness.Class.RunClassInitializeAsync(harness.CreateContext());
            await run.Should().ThrowAsync<TestFailedException>();
        }
        finally
        {
            MSTestTelemetryDataCollector.Current = previous;
        }

        collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false)["mstest.execution.fixture_failures"]
            .Should().Be("""{"class_initialize_failed":1}""");
    }

    public async Task ClassInitializeOfAClassThatIsNotAnStaTestClass_RunsOnTheCallingThread_WithoutRaisingTheNonWindowsWarning()
    {
        using var harness = new Harness();
        harness.Class.ClassInitializeMethod = Method(nameof(ScopeFixture.InitializeClassObservingTheThread));
        harness.Services.MockTraceLogger.SetupGet(logger => logger.IsWarningEnabled).Returns(true);
        TestContextImplementation context = harness.CreateContext();

        TestResult result = await Task.Run(() => harness.Class.GetResultOrRunClassInitializeAsync(context, null, null, null, null));

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        harness.Events.Should().Equal("pool=True,sta=False");
        harness.Services.MockTraceLogger.Verify(logger => logger.Warning(Resource.STAIsOnlySupportedOnWindowsWarning), Times.Never);
    }

    private static MethodInfo Method(string name)
        => typeof(ScopeFixture).GetMethod(name, BindingFlags.Public | BindingFlags.Static)!;

    private sealed class Harness : IDisposable
    {
        private readonly IPlatformServiceProvider _previous;

        internal Harness()
        {
            _previous = PlatformServiceProvider.Instance;
            Services = new TestablePlatformServiceProvider();
            Services.SetReflectionOperations(new ReflectionOperations());
            PlatformServiceProvider.Instance = Services;
            Assembly = new TestAssemblyInfo(typeof(ScopeFixture).Assembly);
            Class = new TestClassInfo(typeof(ScopeFixture), typeof(ScopeFixture).GetConstructor(Type.EmptyTypes), true, new TestClassAttribute(), Assembly);
        }

        internal TestablePlatformServiceProvider Services { get; }

        internal List<string> Events { get; } = [];

        internal TestClassInfo Class { get; }

        internal TestAssemblyInfo Assembly { get; }

        internal TestContextImplementation CreateContext()
            => new(null, typeof(ScopeFixture).FullName, new Dictionary<string, object?> { ["events"] = Events }, Mock.Of<IAdapterMessageLogger>(), null);

        internal async Task<List<(string Phase, FixtureScopeContext Context)>> CaptureScopesAsync(Func<Task> action)
        {
            List<(string Phase, FixtureScopeContext Context)> scopes = [];
            List<(string Phase, FixtureScopeContext Context)>? previous = ScopeFixture.Scopes.Value;
            ScopeFixture.Scopes.Value = scopes;
            try
            {
                await action();
            }
            finally
            {
                ScopeFixture.Scopes.Value = previous;
            }

            return scopes;
        }

        public void Dispose()
        {
            MSTestSettings.Reset();
            PlatformServiceProvider.Instance = _previous;
        }
    }

    public sealed class ScopeFixture
    {
        internal static readonly AsyncLocal<List<(string Phase, FixtureScopeContext Context)>?> Scopes = new();

        public static void RecordStarting(FixtureScopeContext context) => Scopes.Value!.Add(("starting", context));

        public static void RecordCompleted(FixtureScopeContext context) => Scopes.Value!.Add(("completed", context));

        public static void InitializeClass(TestContext context) => Record(context, "class");

        public static void ThrowingInitialize(TestContext context) => throw new InvalidOperationException("init failure");

        public static void InitializeClassObservingTheThread(TestContext context)
        {
            Thread thread = Thread.CurrentThread;
            Record(context, $"pool={thread.IsThreadPoolThread},sta={thread.GetApartmentState() == ApartmentState.STA}");
        }

        private static void Record(TestContext context, string entry) => ((List<string>)context.Properties["events"]!).Add(entry);
    }
}
