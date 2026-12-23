// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public sealed class TestMethodRunnerUnresponsiveRowMutationTests : TestContainer
{
    private readonly TestablePlatformServiceProvider _testablePlatformServiceProvider;
    private readonly MethodInfo _method = typeof(RowSubject).GetMethod(nameof(RowSubject.WithRows))!;

    public TestMethodRunnerUnresponsiveRowMutationTests()
    {
        _testablePlatformServiceProvider = new TestablePlatformServiceProvider();
        _testablePlatformServiceProvider.SetupMockReflectionOperations();
        PlatformServiceProvider.Instance = _testablePlatformServiceProvider;
        _testablePlatformServiceProvider.MockReflectionOperations
            .Setup(reflection => reflection.GetCustomAttributes(_method))
            .Returns([new DataRowAttribute(1), new DataRowAttribute(2)]);
    }

    protected override void Dispose(bool disposing)
    {
        MSTestSettings.Reset();
        PlatformServiceProvider.Instance = null;
        base.Dispose(disposing);
    }

    public async Task RecyclingStopsAfterARowWithAnyUnresponsiveResult()
    {
        PopulateSettings(recycleOnUnresponsiveTest: true);
        int executions = 0;
        TestMethodRunner runner = CreateRunner(
            _ => ++executions == 1
                ? [new TestResult { Outcome = UnitTestOutcome.Timeout, IsUnresponsive = true }, new TestResult { Outcome = UnitTestOutcome.Passed }]
                : [new TestResult { Outcome = UnitTestOutcome.Passed }],
            out _);

        TestResult[] results = await runner.ExecuteAsync(null, null, null, null);

        executions.Should().Be(1);
        results.Select(r => r.IsUnresponsive).Should().Equal(true, false);
    }

    public async Task ExecuteDataDrivenIteration_StopsWhenAnyResultIsUnresponsive()
    {
        PopulateSettings(recycleOnUnresponsiveTest: true);
        var classInfo = new TestClassInfo(typeof(RowSubject), typeof(RowSubject).GetConstructor([])!, isParameterlessConstructor: true, new TestClassAttribute(), new TestAssemblyInfo(typeof(RowSubject).Assembly));
        var testMethodInfo = new TestMethodInfo(_method, classInfo);
        var testMethod = new TestMethod(nameof(RowSubject.WithRows), typeof(RowSubject).FullName!, "dummyAssemblyName", displayName: null);
        using var context = new TestContextImplementation(testMethod, null, new Dictionary<string, object?>(), null, null);
        var results = new List<TestResult>();
        Func<ITestContext, TestMethodInfo, Task<TestResult[]>> executeRow = (_, _) => Task.FromResult(
            new[]
            {
                new TestResult { Outcome = UnitTestOutcome.Timeout, IsUnresponsive = true },
                new TestResult { Outcome = UnitTestOutcome.Passed },
            });
        MethodInfo executeIteration = typeof(TestMethodRunner).GetMethod("ExecuteDataDrivenIterationAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

        var next = (Task<TestMethodInfo?>)executeIteration.Invoke(
            null,
            [context, testMethodInfo, results, executeRow, true])!;

        (await next).Should().BeNull();
        results.Select(result => result.IsUnresponsive).Should().Equal(true, false);
    }

    public async Task ArgumentsAreOnlyResetAfterResponsiveRows()
    {
        PopulateSettings(recycleOnUnresponsiveTest: false);
        var executedInfos = new List<TestMethodInfo>();
        TestMethodRunner runner = CreateRunner(
            info =>
            {
                executedInfos.Add(info);
                return executedInfos.Count == 1
                    ? [new TestResult { Outcome = UnitTestOutcome.Timeout, IsUnresponsive = true }]
                    : [new TestResult { Outcome = UnitTestOutcome.Passed }];
            },
            out TestMethodInfo testMethodInfo);

        await runner.ExecuteAsync(null, null, null, null);

        executedInfos.Should().HaveCount(2);
        executedInfos[0].Should().BeSameAs(testMethodInfo);
        executedInfos[1].Should().NotBeSameAs(testMethodInfo);

        // The abandoned unresponsive row may still use its arguments, while the responsive row's arguments are released.
        testMethodInfo.Arguments.Should().Equal(1);
        executedInfos[1].Arguments.Should().BeNull();
    }

    private static void PopulateSettings(bool recycleOnUnresponsiveTest)
        => MSTestSettings.PopulateSettings(
            $"<RunSettings><MSTest><RecycleOnUnresponsiveTest>{recycleOnUnresponsiveTest.ToString().ToLowerInvariant()}</RecycleOnUnresponsiveTest></MSTest></RunSettings>",
            logger: null,
            configuration: null);

    private TestMethodRunner CreateRunner(Func<TestMethodInfo, TestResult[]> execute, out TestMethodInfo testMethodInfo)
    {
        var classInfo = new TestClassInfo(typeof(RowSubject), typeof(RowSubject).GetConstructor([])!, isParameterlessConstructor: true, new TestClassAttribute(), new TestAssemblyInfo(typeof(RowSubject).Assembly));
        testMethodInfo = new TestMethodInfo(_method, classInfo)
        {
            Executor = new DelegateExecutor(execute),
        };
        var testMethod = new TestMethod(nameof(RowSubject.WithRows), typeof(RowSubject).FullName!, "dummyAssemblyName", displayName: null);
        var testContext = new TestContextImplementation(testMethod, null, new Dictionary<string, object?>(), null, null);

        return new TestMethodRunner(testMethodInfo, testMethod, testContext);
    }

    public sealed class RowSubject
    {
        public void WithRows(int value)
        {
        }
    }

    private sealed class DelegateExecutor(Func<TestMethodInfo, TestResult[]> execute) : TestMethodAttribute
    {
        public override Task<TestResult[]> ExecuteAsync(ITestMethod testMethod) => Task.FromResult(execute((TestMethodInfo)testMethod));
    }
}
