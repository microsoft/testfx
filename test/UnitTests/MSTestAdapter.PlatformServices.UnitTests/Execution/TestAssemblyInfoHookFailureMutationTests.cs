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

/// <summary>
/// Pins how a failing fixture scope hook is reported and which failures escape, and that a failing assembly
/// initialization is recorded in telemetry.
/// </summary>
public sealed class TestAssemblyInfoHookFailureMutationTests : TestContainer
{
    private readonly IPlatformServiceProvider _previousProvider = PlatformServiceProvider.Instance;
    private readonly TestablePlatformServiceProvider _provider = new();
    private readonly List<(MessageLevel Level, string Message)> _displayed = [];
    private readonly List<string> _warnings = [];

    public TestAssemblyInfoHookFailureMutationTests()
    {
        PlatformServiceProvider.Instance = _provider;
        _provider.MockTraceLogger.Setup(logger => logger.Warning(It.IsAny<string>())).Callback<string>(_warnings.Add);
    }

    protected override void Dispose(bool disposing)
    {
        if (!IsDisposed)
        {
            PlatformServiceProvider.Instance = _previousProvider;
            base.Dispose(disposing);
        }
    }

    public async Task AFailingHook_IsTracedAsAWarningAndDisplayedToTheUser()
    {
        _provider.MockTraceLogger.SetupGet(logger => logger.IsWarningEnabled).Returns(true);
        TestAssemblyInfo info = CreateAssemblyInfo(nameof(Hooks.Throwing));
        using TestContextImplementation testContext = CreateContext();

        await TestAssemblyInfo.InvokeFixtureScopeHooksAsync(info, starting: true, FixtureScopeKind.AssemblyInitialize, className: null, Guid.NewGuid(), exception: null, testContext);

        string expected = string.Format(CultureInfo.CurrentCulture, Resource.Execution_FixtureScopeHookFailed, $"{typeof(Hooks).FullName}.{nameof(Hooks.Throwing)}", Hooks.Failure);
        _warnings.Should().Equal(expected);
        _displayed.Should().Equal((MessageLevel.Warning, expected));
    }

    public async Task AFailingHook_IsNotTracedWhenWarningsAreDisabled()
    {
        _provider.MockTraceLogger.SetupGet(logger => logger.IsWarningEnabled).Returns(false);
        TestAssemblyInfo info = CreateAssemblyInfo(nameof(Hooks.Throwing));
        using TestContextImplementation testContext = CreateContext();

        await TestAssemblyInfo.InvokeFixtureScopeHooksAsync(info, starting: true, FixtureScopeKind.AssemblyInitialize, className: null, Guid.NewGuid(), exception: null, testContext);

        _warnings.Should().BeEmpty();
        _displayed.Should().ContainSingle().Which.Level.Should().Be(MessageLevel.Warning);
    }

    public async Task AHookThrowingAnAggregateWithOneFatalInnerException_IsNotSwallowed()
    {
        TestAssemblyInfo info = CreateAssemblyInfo(nameof(Hooks.ThrowingAggregateWithFatalInner));
        using TestContextImplementation testContext = CreateContext();

        Func<Task> invoke = () => TestAssemblyInfo.InvokeFixtureScopeHooksAsync(info, starting: true, FixtureScopeKind.AssemblyInitialize, className: null, Guid.NewGuid(), exception: null, testContext);

        System.Reflection.TargetInvocationException error = (await invoke.Should().ThrowExactlyAsync<System.Reflection.TargetInvocationException>("a single fatal inner exception makes the whole aggregate fatal")).Which;
        error.InnerException.Should().BeOfType<AggregateException>()
            .Which.InnerExceptions.Should().ContainSingle(inner => inner is OutOfMemoryException);
        _displayed.Should().BeEmpty();
    }

#if !WINDOWS_UWP
    public async Task AFailingAssemblyInitialize_IsRecordedInTelemetry()
    {
        var info = new TestAssemblyInfo(typeof(Hooks).Assembly)
        {
            AssemblyInitializeMethod = typeof(Hooks).GetMethod(nameof(Hooks.FailingAssemblyInitialize))!,
        };
        using TestContextImplementation testContext = CreateContext();
        var collector = new MSTestTelemetryDataCollector();
        MSTestTelemetryDataCollector? previousCollector = MSTestTelemetryDataCollector.Current;
        try
        {
            MSTestTelemetryDataCollector.Current = collector;

            TestResult result = await info.RunAssemblyInitializeAsync(testContext);

            result.Outcome.Should().Be(UnitTestOutcome.Failed);
            collector.BuildExecutionMetrics([], [], includeDiscoveryPayload: false)["mstest.execution.fixture_failures"]
                .Should().Be("""{"assembly_initialize_failed":1}""");
        }
        finally
        {
            MSTestTelemetryDataCollector.Current = previousCollector;
        }
    }
#endif

    private static TestAssemblyInfo CreateAssemblyInfo(string hook)
    {
        var info = new TestAssemblyInfo(typeof(Hooks).Assembly);
        info.FixtureScopeStartingHooks.Add(typeof(Hooks).GetMethod(hook)!);
        return info;
    }

    private TestContextImplementation CreateContext()
    {
        var logger = new Mock<IAdapterMessageLogger>();
        logger.Setup(value => value.SendMessage(It.IsAny<MessageLevel>(), It.IsAny<string>()))
            .Callback<MessageLevel, string>((level, message) => _displayed.Add((level, message)));
        return new TestContextImplementation(null, typeof(Hooks).FullName, new Dictionary<string, object?>(), logger.Object, null);
    }

    public static class Hooks
    {
        public static readonly InvalidOperationException Failure = new("hook failed");

        public static void Throwing(FixtureScopeContext context) => throw Failure;

        public static void ThrowingAggregateWithFatalInner(FixtureScopeContext context)
            => throw new AggregateException(new InvalidOperationException("not fatal"), new OutOfMemoryException("fatal"));

        public static void FailingAssemblyInitialize(TestContext context) => throw new InvalidOperationException("initialize failed");
    }
}
