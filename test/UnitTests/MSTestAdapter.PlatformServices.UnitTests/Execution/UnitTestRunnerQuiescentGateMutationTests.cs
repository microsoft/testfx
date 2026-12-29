// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection.Emit;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.SourceGeneration;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using MSTestAdapter.PlatformServices.UnitTests.Helpers;

using TestFramework.ForTestingMSTest;

using ITestMethod = Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface.ObjectModel.ITestMethod;

namespace MSTestAdapter.PlatformServices.UnitTests.Execution;

/// <summary>
/// Pins how <see cref="UnitTestRunner"/> enters and leaves the <see cref="QuiescentPointGate"/> on every path of a
/// single test run: the admission count must return to zero, only executed tests count as completed, a failing gate
/// exit is never followed by a second exit, and no gate await resumes on the caller's synchronization context.
/// </summary>
public sealed class UnitTestRunnerQuiescentGateMutationTests : TestContainer
{
    private const string Source = "quiescent-gate-probe-source";
    private const string FilteredSource = "quiescent-gate-filtered-source";
    private const string LoggerFailure = "logger failure";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, Func<int, Task>> _behaviors = [];
    private readonly Dictionary<string, int> _calls = [];
    private readonly IPlatformServiceProvider _previousProvider = PlatformServiceProvider.Instance;
    private readonly HookingPlatformServiceProvider _provider = new();
    private readonly IAdapterMessageLogger _logger = Mock.Of<IAdapterMessageLogger>();

    public UnitTestRunnerQuiescentGateMutationTests()
        => PlatformServiceProvider.Instance = _provider;

    protected override void Dispose(bool disposing)
    {
        if (!IsDisposed)
        {
            MSTestSettings.Reset();
            PlatformServiceProvider.Instance = _previousProvider;
            base.Dispose(disposing);
        }
    }

    public async Task ATestWhoseMethodCannotBeResolved_LeavesTheGateWithoutCountingAsACompletedTest()
    {
        RegisterProbe();
        QuiescentPointGate gate = CreateGate(interval: 1_000);
        UnitTestElement missing = CreateElement("MissingTest");
        UnitTestRunner runner = CreateRunner(gate, missing);

        TestResult[] results = await runner.RunSingleTestAsync(missing, NewProperties(), NewProperties(), _logger);

        results.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Error, "resolving a method that does not exist fails the run of that test");
        gate.CompletedTests.Should().Be(0, "a test that did not execute must not advance the quiescent point counter");
        InFlight(gate).Should().Be(0, "the runner must leave the gate it entered");
    }

    public async Task AnExecutedTest_LeavesTheGateAsACompletedTest()
    {
        RegisterProbe();
        QuiescentPointGate gate = CreateGate(interval: 1_000);
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(gate, element);

        TestResult[] results = await runner.RunSingleTestAsync(element, NewProperties(), NewProperties(), _logger);

        results.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Passed);
        gate.CompletedTests.Should().Be(1);
        InFlight(gate).Should().Be(0);
    }

    public async Task AFailingGateExitAfterAnExecutedTest_IsReportedWithoutLeavingTheGateASecondTime()
    {
        RegisterProbe();
        QuiescentPointGate gate = CreateGate(interval: 1, contextFactory: () => throw new InvalidOperationException("no callback context"));
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(gate, element);

        TestResult[] results = await runner.RunSingleTestAsync(element, NewProperties(), NewProperties(), CreateThrowingLogger());

        TestResult error = results.Should().ContainSingle().Subject;
        error.Outcome.Should().Be(UnitTestOutcome.Error);
        error.IgnoreReason.Should().Be(LoggerFailure);
        gate.CompletedTests.Should().Be(1, "the failing exit is the only exit of the executed test");
        InFlight(gate).Should().Be(0);
    }

    public async Task ATestStoppedAfterAnUnresponsiveTest_IsSkippedInsideTheGateWithoutCountingAsCompleted()
    {
        RegisterProbe();
        QuiescentPointGate gate = CreateGate(interval: 1_000);
        gate.RequestStop("EarlierTest");
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(gate, element);
        int inFlightDuringBookkeeping = -1;
        _provider.OnTestContextCreated = () => inFlightDuringBookkeeping = InFlight(gate);

        TestResult[] results = await runner.RunSingleTestAsync(element, NewProperties(), NewProperties(), _logger);

        TestResult skipped = results.Should().ContainSingle().Subject;
        skipped.Outcome.Should().Be(UnitTestOutcome.Ignored);
        skipped.IgnoreReason.Should().Contain("EarlierTest");
        inFlightDuringBookkeeping.Should().Be(1, "the bookkeeping of a stopped test runs inside the gate");
        gate.CompletedTests.Should().Be(0, "a stopped test did not run");
        InFlight(gate).Should().Be(0);
        CallCount(nameof(GateProbe.Test1)).Should().Be(0);
    }

    public async Task AFailureWhileSkippingAStoppedTest_LeavesTheGate()
    {
        RegisterProbe();
        QuiescentPointGate gate = CreateGate(interval: 1_000);
        gate.RequestStop("EarlierTest");
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(gate, element);
        _provider.OnTestContextCreated = () => throw new InvalidOperationException("context failure");

        TestResult[] results = await runner.RunSingleTestAsync(element, NewProperties(), NewProperties(), _logger);

        TestResult error = results.Should().ContainSingle().Subject;
        error.Outcome.Should().Be(UnitTestOutcome.Error);
        error.IgnoreReason.Should().Be("context failure");
        InFlight(gate).Should().Be(0, "the gate entered for the bookkeeping must be left when it fails");
    }

    public async Task AFailingGateExitOfAStoppedTest_IsReportedWithoutLeavingTheGateASecondTime()
    {
        RegisterProbe();
        QuiescentPointGate gate = CreateGate(interval: 1, contextFactory: () => throw new InvalidOperationException("no callback context"));
        gate.RequestStop("EarlierTest");
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(gate, element);
        _provider.OnTestContextCreated = () => CompleteAnotherTest(gate);

        TestResult[] results = await runner.RunSingleTestAsync(element, NewProperties(), NewProperties(), CreateThrowingLogger());

        TestResult error = results.Should().ContainSingle().Subject;
        error.Outcome.Should().Be(UnitTestOutcome.Error);
        error.IgnoreReason.Should().Be(LoggerFailure);
        gate.CompletedTests.Should().Be(1, "only the concurrently completed test counts");
        InFlight(gate).Should().Be(0);
    }

    public async Task AFilteredOutTest_LeavesTheGateWithoutCountingAsACompletedTest()
    {
        RegisterProbe();
        RegisterDropFilterAssembly();
        QuiescentPointGate gate = CreateGate(interval: 1_000);
        UnitTestElement filteredOut = CreateElement(nameof(GateProbe.Test1), FilteredSource);
        UnitTestRunner runner = CreateRunner(gate, filteredOut);

        TestResult[] results = await runner.RunSingleTestAsync(filteredOut, NewProperties(), NewProperties(), _logger);

        results.Should().BeEmpty();
        gate.CompletedTests.Should().Be(0, "a filtered-out test did not run");
        InFlight(gate).Should().Be(0);
    }

    public async Task AFailingGateExitOfAFilteredOutTest_IsReportedWithoutLeavingTheGateASecondTime()
    {
        RegisterProbe();
        RegisterDropFilterAssembly();
        QuiescentPointGate gate = CreateGate(interval: 1, contextFactory: () => throw new InvalidOperationException("no callback context"));
        UnitTestElement filteredOut = CreateElement(nameof(GateProbe.Test1), FilteredSource);
        UnitTestRunner runner = CreateRunner(gate, filteredOut);
        _provider.OnTestContextCreated = () => CompleteAnotherTest(gate);

        TestResult[] results = await runner.RunSingleTestAsync(filteredOut, NewProperties(), NewProperties(), CreateThrowingLogger());

        TestResult error = results.Should().ContainSingle().Subject;
        error.Outcome.Should().Be(UnitTestOutcome.Error);
        error.IgnoreReason.Should().Be(LoggerFailure);
        gate.CompletedTests.Should().Be(1);
        InFlight(gate).Should().Be(0);
    }

    public async Task WithRecycleOnUnresponsiveTest_AResponsiveTestDoesNotStopTheFollowingTests()
    {
        RegisterProbe();
        UnitTestElement first = CreateElement(nameof(GateProbe.Test1));
        UnitTestElement second = CreateElement(nameof(GateProbe.Test2));
        UnitTestRunner runner = CreateRunner(null, recycleOnUnresponsiveTest: true, first, second);

        (await runner.RunSingleTestAsync(first, NewProperties(), NewProperties(), _logger))
            .Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Passed);
        TestResult[] results = await runner.RunSingleTestAsync(second, NewProperties(), NewProperties(), _logger);

        results.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Passed, "only an unresponsive test stops the run");
        CallCount(nameof(GateProbe.Test2)).Should().Be(1);
    }

    public async Task WithRecycleOnUnresponsiveTest_OneUnresponsiveResultAmongSeveralStopsTheFollowingTests()
    {
        RegisterProbe(new MixedResultsTestMethodAttribute());
        UnitTestElement first = CreateElement(nameof(GateProbe.Test1));
        UnitTestElement second = CreateElement(nameof(GateProbe.Test2));
        UnitTestRunner runner = CreateRunner(null, recycleOnUnresponsiveTest: true, first, second);

        (await runner.RunSingleTestAsync(first, NewProperties(), NewProperties(), _logger))
            .Select(result => result.IsUnresponsive).Should().Equal(false, true);
        TestResult[] results = await runner.RunSingleTestAsync(second, NewProperties(), NewProperties(), _logger);

        TestResult skipped = results.Should().ContainSingle().Subject;
        skipped.Outcome.Should().Be(UnitTestOutcome.Ignored);
        skipped.IgnoreReason.Should().Contain(nameof(GateProbe.Test1));
        CallCount(nameof(GateProbe.Test2)).Should().Be(0);
    }

    public async Task WithRecycleOnUnresponsiveTest_AResponsiveFailingRetryAttemptDoesNotStopTheRetries()
    {
        RegisterProbe(new RetryAttribute(3));
        _behaviors[nameof(GateProbe.Test1)] = call => call < 3
            ? Task.FromException(new InvalidOperationException($"attempt {call} fails"))
            : Task.CompletedTask;
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(null, recycleOnUnresponsiveTest: true, element);

        TestResult[] results = await runner.RunSingleTestAsync(element, NewProperties(), NewProperties(), _logger);

        results.Select(result => result.Outcome).Should().Equal(UnitTestOutcome.Failed, UnitTestOutcome.Failed, UnitTestOutcome.Passed);
        CallCount(nameof(GateProbe.Test1)).Should().Be(3);
    }

    public async Task WithRecycleOnUnresponsiveTest_AFailingRunWithOneUnresponsiveResultIsNotRetried()
    {
        var attempts = new ScriptedResultsTestMethodAttribute(
            () => [new TestResult { Outcome = UnitTestOutcome.Passed }, new TestResult { Outcome = UnitTestOutcome.Timeout, IsUnresponsive = true }]);
        RegisterProbe(attempts, new RetryAttribute(3));
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(null, recycleOnUnresponsiveTest: true, element);

        TestResult[] results = await runner.RunSingleTestAsync(element, NewProperties(), NewProperties(), _logger);

        results.Select(result => result.Outcome).Should().Equal(UnitTestOutcome.Passed, UnitTestOutcome.Timeout);
        attempts.Calls.Should().Be(1, "a run containing an unresponsive result must not be retried");
    }

    public async Task WithRecycleOnUnresponsiveTest_ARetryAttemptWithOneUnresponsiveResultStopsTheRetriesAndTheFollowingTests()
    {
        var attempts = new ScriptedResultsTestMethodAttribute(
            () => [new TestResult { Outcome = UnitTestOutcome.Failed }],
            () => [new TestResult { Outcome = UnitTestOutcome.Passed }, new TestResult { Outcome = UnitTestOutcome.Timeout, IsUnresponsive = true }],
            () => [new TestResult { Outcome = UnitTestOutcome.Passed }]);
        RegisterProbe(attempts, new RetryAttribute(3));
        UnitTestElement first = CreateElement(nameof(GateProbe.Test1));
        UnitTestElement second = CreateElement(nameof(GateProbe.Test2));
        UnitTestRunner runner = CreateRunner(null, recycleOnUnresponsiveTest: true, first, second);

        await runner.RunSingleTestAsync(first, NewProperties(), NewProperties(), _logger);
        attempts.Calls.Should().Be(2, "the retry attempt with an unresponsive result must be the last one");
        TestResult[] results = await runner.RunSingleTestAsync(second, NewProperties(), NewProperties(), _logger);

        TestResult skipped = results.Should().ContainSingle().Subject;
        skipped.Outcome.Should().Be(UnitTestOutcome.Ignored);
        skipped.IgnoreReason.Should().Contain(nameof(GateProbe.Test1));
        CallCount(nameof(GateProbe.Test2)).Should().Be(0);
    }

    public async Task AdmissionWaitingForAPausedGate_NeverResumesOnTheCapturedSynchronizationContext()
    {
        RegisterProbe();
        TaskCompletionSource<bool> callback = Pend(nameof(GateProbe.Callback));
        QuiescentPointGate gate = CreateGate(interval: 1);
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(gate, element);
        Task pause = PauseAsync(gate);

        TestResult[] results = await RunProbedAsync(
            () => runner.RunSingleTestAsync(element, NewProperties(), NewProperties(), _logger),
            callback,
            "a test waiting for gate admission must not capture the caller's synchronization context");

        await WaitFor(pause);
        results.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    public async Task LateAdmissionWaitingForAPausedGate_NeverResumesOnTheCapturedSynchronizationContext()
    {
        RegisterProbe();
        TaskCompletionSource<bool> callback = Pend(nameof(GateProbe.Callback));
        QuiescentPointGate gate = CreateGate(interval: 1);
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(null, recycleOnUnresponsiveTest: false, element);
        Task pause = PauseAsync(gate);

        // Publishing the paused gate after the run read the field routes the run through the late admission.
        _provider.OnTestContextCreated = () => SetGate(runner, gate);

        TestResult[] results = await RunProbedAsync(
            () => runner.RunSingleTestAsync(element, NewProperties(), NewProperties(), _logger),
            callback,
            "a test waiting for late gate admission must not capture the caller's synchronization context");

        await WaitFor(pause);
        results.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    public async Task AStoppedTestWaitingForAPausedGate_NeverResumesOnTheCapturedSynchronizationContext()
    {
        RegisterProbe();
        TaskCompletionSource<bool> callback = Pend(nameof(GateProbe.Callback));
        QuiescentPointGate gate = CreateGate(interval: 1);
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(gate, element);
        Task pause = PauseAsync(gate);
        gate.RequestStop("EarlierTest");

        TestResult[] results = await RunProbedAsync(
            () => runner.RunSingleTestAsync(element, NewProperties(), NewProperties(), _logger),
            callback,
            "a stopped test waiting for gate admission must not capture the caller's synchronization context");

        await WaitFor(pause);
        results.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Ignored);
    }

    public async Task AStoppedTestWithAPendingClassCleanup_NeverResumesOnTheCapturedSynchronizationContext()
    {
        RegisterProbe();
        QuiescentPointGate gate = CreateGate(interval: 1_000);
        UnitTestElement first = CreateElement(nameof(GateProbe.Test1));
        UnitTestElement second = CreateElement(nameof(GateProbe.Test2));
        UnitTestRunner runner = CreateRunner(gate, first, second);
        (await runner.RunSingleTestAsync(first, NewProperties(), NewProperties(), _logger))
            .Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Passed);
        gate.RequestStop(nameof(GateProbe.Test1));
        TaskCompletionSource<bool> classCleanup = Pend(nameof(GateProbe.ClassCleanup));

        TestResult[] results = await RunProbedAsync(
            () => runner.RunSingleTestAsync(second, NewProperties(), NewProperties(), _logger),
            classCleanup,
            "the class cleanup owed by a stopped test must not capture the caller's synchronization context");

        results.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Ignored);
        CallCount(nameof(GateProbe.ClassCleanup)).Should().Be(1);
    }

    public async Task AStoppedTestRunningDueCallbacksOnExit_NeverResumesOnTheCapturedSynchronizationContext()
    {
        RegisterProbe();
        TaskCompletionSource<bool> callback = Pend(nameof(GateProbe.Callback));
        QuiescentPointGate gate = CreateGate(interval: 1);
        gate.RequestStop("EarlierTest");
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(gate, element);
        _provider.OnTestContextCreated = () => CompleteAnotherTest(gate);

        TestResult[] results = await RunProbedAsync(
            () => runner.RunSingleTestAsync(element, NewProperties(), NewProperties(), _logger),
            callback,
            "the quiescent callbacks run by a stopped test must not capture the caller's synchronization context");

        results.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Ignored);
        CallCount(nameof(GateProbe.Callback)).Should().Be(1);
    }

    public async Task AFilteredOutTestRunningDueCallbacksOnExit_NeverResumesOnTheCapturedSynchronizationContext()
    {
        RegisterProbe();
        RegisterDropFilterAssembly();
        TaskCompletionSource<bool> callback = Pend(nameof(GateProbe.Callback));
        QuiescentPointGate gate = CreateGate(interval: 1);
        UnitTestElement filteredOut = CreateElement(nameof(GateProbe.Test1), FilteredSource);
        UnitTestRunner runner = CreateRunner(gate, filteredOut);
        _provider.OnTestContextCreated = () => CompleteAnotherTest(gate);

        TestResult[] results = await RunProbedAsync(
            () => runner.RunSingleTestAsync(filteredOut, NewProperties(), NewProperties(), _logger),
            callback,
            "the quiescent callbacks run by a filtered-out test must not capture the caller's synchronization context");

        results.Should().BeEmpty();
        CallCount(nameof(GateProbe.Callback)).Should().Be(1);
    }

    public async Task AnExecutedTestRunningDueCallbacksOnExit_NeverResumesOnTheCapturedSynchronizationContext()
    {
        RegisterProbe();
        TaskCompletionSource<bool> callback = Pend(nameof(GateProbe.Callback));
        QuiescentPointGate gate = CreateGate(interval: 1);
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(gate, element);

        TestResult[] results = await RunProbedAsync(
            () => runner.RunSingleTestAsync(element, NewProperties(), NewProperties(), _logger),
            callback,
            "the quiescent callbacks run by an executed test must not capture the caller's synchronization context");

        results.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Passed);
        CallCount(nameof(GateProbe.Callback)).Should().Be(1);
    }

    public async Task AFailedRunRunningDueCallbacksOnExit_NeverResumesOnTheCapturedSynchronizationContext()
    {
        RegisterProbe();
        TaskCompletionSource<bool> callback = Pend(nameof(GateProbe.Callback));
        QuiescentPointGate gate = CreateGate(interval: 1);
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(gate, element);
        _provider.OnTestContextCreated = () =>
        {
            CompleteAnotherTest(gate);
            throw new InvalidOperationException("context failure");
        };

        TestResult[] results = await RunProbedAsync(
            () => runner.RunSingleTestAsync(element, NewProperties(), NewProperties(), _logger),
            callback,
            "the quiescent callbacks run after a failed run must not capture the caller's synchronization context");

        results.Should().ContainSingle().Which.IgnoreReason.Should().Be("context failure");
        CallCount(nameof(GateProbe.Callback)).Should().Be(1);
    }

    public async Task ATestReportedAsNotRun_LeavesTheGateWithoutCountingAsACompletedTest()
    {
        RegisterProbe();
        QuiescentPointGate gate = CreateGate(interval: 1_000);
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(gate, element);
        int admittedDuringRun = -1;
        _provider.OnTestContextCreated = () => admittedDuringRun = InFlight(gate);

        await runner.NotifyTestNotRunAsync(element, NewProperties(), NewProperties(), _logger);

        admittedDuringRun.Should().Be(1, "reporting a test that did not run happens inside the gate");
        gate.CompletedTests.Should().Be(0, "a test that did not run must not advance the quiescent point counter");
        InFlight(gate).Should().Be(0, "the runner must leave the gate it entered");
    }

    public async Task ATestReportedAsNotRunWaitingForAPausedGate_NeverResumesOnTheCapturedSynchronizationContext()
    {
        RegisterProbe();
        TaskCompletionSource<bool> callback = Pend(nameof(GateProbe.Callback));
        QuiescentPointGate gate = CreateGate(interval: 1);
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(gate, element);
        Task pause = PauseAsync(gate);

        await RunProbedAsync(
            () => runner.NotifyTestNotRunAsync(element, NewProperties(), NewProperties(), _logger),
            callback,
            "reporting a test that did not run while waiting for gate admission must not capture the caller's synchronization context");

        await WaitFor(pause);
        InFlight(gate).Should().Be(0);
    }

    public async Task ATestReportedAsNotRunRunningDueCallbacksOnExit_NeverResumesOnTheCapturedSynchronizationContext()
    {
        RegisterProbe();
        TaskCompletionSource<bool> callback = Pend(nameof(GateProbe.Callback));
        QuiescentPointGate gate = CreateGate(interval: 1);
        UnitTestElement element = CreateElement(nameof(GateProbe.Test1));
        UnitTestRunner runner = CreateRunner(gate, element);
        _provider.OnTestContextCreated = () => CompleteAnotherTest(gate);

        await RunProbedAsync(
            () => runner.NotifyTestNotRunAsync(element, NewProperties(), NewProperties(), _logger),
            callback,
            "the quiescent callbacks run when reporting a test that did not run must not capture the caller's synchronization context");

        CallCount(nameof(GateProbe.Callback)).Should().Be(1);
        gate.CompletedTests.Should().Be(1, "only the other test completed");
    }

    private static Dictionary<string, object?> NewProperties() => [];

    private static UnitTestElement CreateElement(string methodName, string source = Source)
        => new(new TestMethod(methodName, null, methodName, typeof(GateProbe).FullName!, source, null, null));

    private static int InFlight(QuiescentPointGate gate)
        => (int)typeof(QuiescentPointGate).GetField("_inFlight", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(gate)!;

    private static void SetGate(UnitTestRunner runner, QuiescentPointGate gate)
        => typeof(UnitTestRunner).GetField("_quiescentPointGate", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(runner, gate);

    private static IAdapterMessageLogger CreateThrowingLogger()
    {
        var logger = new Mock<IAdapterMessageLogger>();
        logger.Setup(value => value.SendMessage(MessageLevel.Warning, It.IsAny<string>())).Throws(new InvalidOperationException(LoggerFailure));
        return logger.Object;
    }

    // Another test completing while the probed run is inside the gate makes the callback due without running it yet.
    private static void CompleteAnotherTest(QuiescentPointGate gate)
    {
        gate.EnterAsync().GetAwaiter().GetResult();
        Task exit = gate.ExitAsync(Mock.Of<IAdapterMessageLogger>(), testCompleted: true);
        exit.IsCompleted.Should().BeTrue("the probed run is still inside the gate, so the callback is only scheduled");
    }

    private static async Task<T> WaitFor<T>(Task<T> task)
    {
        await WaitFor((Task)task);
        return await task;
    }

    private static async Task WaitFor(Task task)
    {
        Task completed = await Task.WhenAny(task, Task.Delay(Timeout));
        completed.Should().BeSameAs(task, "the awaited operation timed out");
        await task;
    }

    private static UnitTestRunner CreateRunner(QuiescentPointGate? gate, params UnitTestElement[] elements)
        => CreateRunner(gate, recycleOnUnresponsiveTest: false, elements);

    private static UnitTestRunner CreateRunner(QuiescentPointGate? gate, bool recycleOnUnresponsiveTest, params UnitTestElement[] elements)
    {
        var settings = new MSTestSettings();
        SetSetting(settings, nameof(MSTestSettings.OutputCaptureMode), TestOutputCaptureMode.None);
        SetSetting(settings, nameof(MSTestSettings.RecycleOnUnresponsiveTest), recycleOnUnresponsiveTest);
        var runner = new UnitTestRunner(settings, elements);
        if (gate is not null)
        {
            SetGate(runner, gate);
        }

        return runner;
    }

    private static void SetSetting<T>(MSTestSettings settings, string name, T value)
        => typeof(MSTestSettings)
            .GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(settings, value);

    // Pauses the gate: a completed test makes the callback due and runs it while no test is admitted.
    private static Task PauseAsync(QuiescentPointGate gate)
    {
        gate.EnterAsync().GetAwaiter().GetResult();
        Task exit = gate.ExitAsync(Mock.Of<IAdapterMessageLogger>(), testCompleted: true);
        exit.IsCompleted.Should().BeFalse("the pending callback keeps the gate paused");
        return exit;
    }

    private QuiescentPointGate CreateGate(int interval, Func<TestContext>? contextFactory = null)
    {
        TestContext context = new TestContextImplementation(null, null, NewProperties(), _logger, null).Context;
        return new QuiescentPointGate([(typeof(GateProbe).GetMethod(nameof(GateProbe.Callback))!, interval)], contextFactory ?? (() => context));
    }

    private Task Invoke(string method)
    {
        int call;
        lock (_calls)
        {
            call = _calls.TryGetValue(method, out int previous) ? previous + 1 : 1;
            _calls[method] = call;
        }

        return _behaviors.TryGetValue(method, out Func<int, Task>? behavior) ? behavior(call) : Task.CompletedTask;
    }

    private TaskCompletionSource<bool> Pend(string method)
    {
        TaskCompletionSource<bool> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _behaviors[method] = _ => pending.Task;
        return pending;
    }

    private int CallCount(string method)
    {
        lock (_calls)
        {
            return _calls.TryGetValue(method, out int count) ? count : 0;
        }
    }

    private async Task<TestResult[]> RunProbedAsync(Func<Task<TestResult[]>> start, TaskCompletionSource<bool> pending, string because)
    {
        var probe = new ContinuationProbe();
        Task<TestResult[]> run = probe.Run(start);

        run.IsCompleted.Should().BeFalse("the run must be suspended on the pending operation");

        pending.SetResult(true);
        TestResult[] results = await WaitFor(run);

        probe.PostCount.Should().Be(0, because);
        return results;
    }

    private void RegisterProbe(params Attribute[] firstTestAttributes)
    {
        Type type = typeof(GateProbe);
        Dictionary<MethodInfo, Func<object?, object?[]?, object?>> invokers = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .ToDictionary<MethodInfo, MethodInfo, Func<object?, object?[]?, object?>>(
                method => method,
                method => (_, _) => Invoke(method.Name));
        Attribute[] firstAttributes = firstTestAttributes.OfType<TestMethodAttribute>().Any()
            ? firstTestAttributes
            : [new TestMethodAttribute(), .. firstTestAttributes];
        _provider.SetReflectionOperations(new SourceGeneratedReflectionOperations(
            new SourceGeneratedReflectionDataProvider
            {
                Assembly = type.Assembly,
                AssemblyName = type.Assembly.GetName().Name!,
                Types = [type],
                TypesByName = new Dictionary<string, Type> { [type.FullName!] = type },
                AssemblyAttributes = [],
                TypeAttributes = new Dictionary<Type, Attribute[]> { [type] = [new TestClassAttribute()] },
                TypeMethodAttributes = new Dictionary<MethodInfo, Attribute[]>
                {
                    [type.GetMethod(nameof(GateProbe.Test1))!] = firstAttributes,
                    [type.GetMethod(nameof(GateProbe.Test2))!] = [new TestMethodAttribute()],
                    [type.GetMethod(nameof(GateProbe.ClassInitialize))!] = [new ClassInitializeAttribute()],
                    [type.GetMethod(nameof(GateProbe.ClassCleanup))!] = [new ClassCleanupAttribute()],
                    [type.GetMethod(nameof(GateProbe.Callback))!] = [new QuiescentPointAttribute(1_000)],
                },
                TypeMethodInvokers = invokers,
                TypeConstructorsInvoker = new Dictionary<Type, SourceGeneratedReflectionDataProvider.ConstructorInvoker[]>
                {
                    [type] = [new() { Invoker = _ => new GateProbe() }],
                },
            }));
        _provider.MockFileOperations.Setup(value => value.LoadAssembly(Source)).Returns(type.Assembly);
    }

#pragma warning disable MSTESTEXP // The programmatic test-filter API is experimental; exercised here under test.
    private void RegisterDropFilterAssembly()
    {
        AssemblyName name = new("QuiescentGateDropFilter" + Guid.NewGuid().ToString("N"));
#if NETFRAMEWORK
        AssemblyBuilder assembly = AppDomain.CurrentDomain.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run);
#else
        var assembly = AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run);
#endif
        ConstructorInfo constructor = typeof(TestFilterProviderAttribute).GetConstructor([typeof(Type)])!;
        assembly.SetCustomAttribute(new CustomAttributeBuilder(constructor, [typeof(DropFilter)]));
        _provider.MockFileOperations.Setup(value => value.LoadAssembly(FilteredSource)).Returns(assembly);
    }

    public sealed class DropFilter : ITestFilter
    {
        public TestFilterResult Filter(TestFilterContext context) => TestFilterResult.Drop;
    }
#pragma warning restore MSTESTEXP

    // Lifecycle attributes live only in the metadata registered by RegisterProbe so that runner tests that inspect this
    // assembly with ordinary reflection are not affected.
    public sealed class GateProbe
    {
        public static void ClassInitialize(TestContext context)
        {
        }

        public static void ClassCleanup()
        {
        }

        public static Task Callback(TestContext context) => Task.CompletedTask;

        public void Test1()
        {
        }

        public void Test2()
        {
        }
    }

    private sealed class MixedResultsTestMethodAttribute : TestMethodAttribute
    {
        public override Task<TestResult[]> ExecuteAsync(Microsoft.VisualStudio.TestTools.UnitTesting.ITestMethod testMethod)
            => Task.FromResult<TestResult[]>(
            [
                new TestResult { Outcome = UnitTestOutcome.Passed },
                new TestResult { Outcome = UnitTestOutcome.Timeout, IsUnresponsive = true },
            ]);
    }

    private sealed class ScriptedResultsTestMethodAttribute(params Func<TestResult[]>[] attempts) : TestMethodAttribute
    {
        public int Calls { get; private set; }

        public override Task<TestResult[]> ExecuteAsync(Microsoft.VisualStudio.TestTools.UnitTesting.ITestMethod testMethod)
            => Task.FromResult(attempts[Math.Min(Calls++, attempts.Length - 1)]());
    }

    private sealed class HookingPlatformServiceProvider : TestablePlatformServiceProvider, IPlatformServiceProvider
    {
        public Action? OnTestContextCreated { get; set; }

        public new ITestContext GetTestContext(ITestMethod? testMethod, string? testClassFullName, IDictionary<string, object?> properties, IAdapterMessageLogger messageLogger, UnitTestOutcome outcome)
        {
            var context = new TestContextImplementation(testMethod, testClassFullName, properties, messageLogger, testRunCancellationToken: null);
            context.SetOutcome(outcome);
            if (testMethod is not null && OnTestContextCreated is { } hook)
            {
                OnTestContextCreated = null;
                hook();
            }

            return context;
        }
    }
}
