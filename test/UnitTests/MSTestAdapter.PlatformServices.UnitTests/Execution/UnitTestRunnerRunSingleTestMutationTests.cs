// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

using AwesomeAssertions;

#if DEBUG && !NETFRAMEWORK
using Microsoft.Testing.TestInfrastructure;
#endif

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.SourceGeneration;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;

using Moq;

using TestFramework.ForTestingMSTest;

using ITestMethod = Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface.ObjectModel.ITestMethod;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public sealed class UnitTestRunnerRunSingleTestMutationTests : TestContainer
{
    private const string Source = "run-single-test-source";

    private readonly IPlatformServiceProvider _previousProvider = PlatformServiceProvider.Instance;
    private readonly CapturingPlatformServiceProvider _provider = new();

    public UnitTestRunnerRunSingleTestMutationTests()
    {
        PlatformServiceProvider.Instance = _provider;
    }

    protected override void Dispose(bool disposing)
    {
        TestRun.SetCurrent(null);
        MSTestSettings.Reset();
        PlatformServiceProvider.Instance = _previousProvider;
        base.Dispose(disposing);
    }

    public async Task RunSingleTestAsyncRejectsANullTestElement()
    {
        ProbeRun run = CreateProbeRun();

        // The other arguments are valid so that only the element guard can reject the call.
        Func<Task> act = () => run.RunAsync(null, new Dictionary<string, object?>(), new Dictionary<string, object?>());

        (await act.Should().ThrowExactlyAsync<ArgumentNullException>()).WithParameterName("unitTestElement");
    }

    public async Task RunSingleTestAsyncRejectsNullTestContextProperties()
    {
        ProbeRun run = CreateProbeRun();

#if DEBUG && !NETFRAMEWORK
        // Without its guard the runner would hand the null dictionary to the test context, whose constructor asserts
        // on it; an unobserved failed assertion terminates the test host.
        List<string?> assertions = [];
        using var observer = new DiagnosticAssertionObserver(assertions.Add);
#endif

        // The lifecycle properties are valid so that only the test context properties guard can reject the call.
        Func<Task> act = () => run.RunAsync(run.Element(0), null, new Dictionary<string, object?>());

        (await act.Should().ThrowExactlyAsync<ArgumentNullException>()).WithParameterName("testContextProperties");
#if DEBUG && !NETFRAMEWORK
        assertions.Should().BeEmpty("because the guard rejects the call before any diagnostic assertion can fire");
#endif
    }

    public async Task RunSingleTestAsyncDisposesEveryContextItCreates()
    {
        ProbeRun run = CreateProbeRun(
            assemblyInitialize: _ => { },
            classInitialize: _ => { },
            classCleanup: _ => { },
            assemblyCleanup: _ => { });

        await RunPassingAsync(run, 0);

        CancelAndDescribeContexts(0).Should().Equal(
            ["test:disposed", "assembly:disposed", "class:disposed", "class:disposed", "assembly:disposed"],
            "because a disposed context is no longer linked to the run cancellation token");
    }

    public async Task RunSingleTestAsyncDisposesContextWhenStopIsSeenAtLateGateAdmission()
    {
        Type type = typeof(QuiescentPointFixtureProbeClassA);
        MethodInfo test = type.GetMethod(nameof(QuiescentPointFixtureProbeClassA.Test))!;
        MethodInfo callback = type.GetMethod(nameof(QuiescentPointFixtureProbeClassA.Callback))!;
        _provider.SetReflectionOperations(new SourceGeneratedReflectionOperations(
            new SourceGeneratedReflectionDataProvider
            {
                Assembly = type.Assembly,
                AssemblyName = type.Assembly.GetName().Name!,
                Types = [type],
                TypesByName = new Dictionary<string, Type> { [type.FullName!] = type },
                TypeAttributes = new Dictionary<Type, Attribute[]> { [type] = [new TestClassAttribute()] },
                TypeMethodAttributes = new Dictionary<MethodInfo, Attribute[]>
                {
                    [test] = [new TestMethodAttribute()],
                    [callback] = [new QuiescentPointAttribute(1)],
                },
            }));
        _provider.MockFileOperations.Setup(value => value.LoadAssembly(Source)).Returns(type.Assembly);

        var element = new UnitTestElement(new TestMethod(test.Name, null, test.Name, type.FullName!, Source, null, null));
        var run = new ProbeRun(new UnitTestRunner(CreateSettings(TestOutputCaptureMode.None), [element]), [element]);
        var gate = new QuiescentPointGate([], () => throw new InvalidOperationException("No callback is registered."));
        gate.RequestStop("EarlierTest");

        // Publish the stopped gate after this run has passed the first admission and created its context.
        _provider.OnTestContextCreated = () => run.SetQuiescentPointGate(gate);

        TestResult skipped = (await run.RunAsync(0)).Should().ContainSingle().Subject;

        skipped.Outcome.Should().Be(UnitTestOutcome.Ignored);
        skipped.IgnoreReason.Should().Contain("EarlierTest");
        CancelAndDescribeContexts(0).Should().Equal("test:disposed");
    }

    public async Task RunSingleTestAsyncFlowsTheAssemblyAndClassInitializePropertiesToTheClassInitializeTheTestAndTheClassCleanup()
    {
        List<string> observed = [];
        ProbeRun run = CreateProbeRun(
            assemblyInitialize: context => context.Properties["assembly-key"] = "assembly-value",
            classInitialize: context =>
            {
                observed.Add(Describe("class initialize", context, "assembly-key"));
                context.Properties["class-key"] = "class-value";
            },
            testBody: context => observed.Add(Describe("test", context, "class-key")),
            classCleanup: context => observed.Add(Describe("class cleanup", context, "class-key")));

        await RunPassingAsync(run, 0);

        observed.Should().Equal(
            [
                "class initialize sees assembly-key=assembly-value",
                "test sees class-key=class-value",
                "class cleanup sees class-key=class-value",
            ]);
    }

    public async Task RunSingleTestAsyncFlowsTheAssemblyInitializePropertiesToTheTestAndTheClassCleanupWhenThereIsNoClassInitialize()
    {
        // Without a [ClassInitialize] no class-level snapshot exists, so the runner's own merges are the only way
        // the AssemblyInitialize properties can reach the test and the class cleanup.
        List<string> observed = [];
        ProbeRun run = CreateProbeRun(
            assemblyInitialize: context => context.Properties["assembly-key"] = "assembly-value",
            testBody: context => observed.Add(Describe("test", context, "assembly-key")),
            classCleanup: context => observed.Add(Describe("class cleanup", context, "assembly-key")));

        await RunPassingAsync(run, 0);

        observed.Should().Equal(
            [
                "test sees assembly-key=assembly-value",
                "class cleanup sees assembly-key=assembly-value",
            ]);
    }

    public async Task RunSingleTestAsyncHandsTheClassInitializeOutcomeToTheTest()
    {
        UnitTestOutcome? observed = null;
        ProbeRun run = CreateProbeRun(
            classInitialize: context => ((TestContextImplementation)context).SetOutcome(UnitTestOutcome.Inconclusive),
            testBody: context => observed = context.CurrentTestOutcome);

        await RunPassingAsync(run, 0);

        observed.Should().Be(UnitTestOutcome.Inconclusive, "because the outcome of the class initialize context is handed to the context of the test");
    }

#if DEBUG && !NETFRAMEWORK
    public async Task RunSingleTestAsyncAssertsThatTheClassInitializeWasExecutedBeforeUsingItsCachedResult()
    {
        ProbeRun run = CreateProbeRun(testCount: 2, classInitialize: _ => { });
        await RunPassingAsync(run, 0);
        run.ClassInfo().IsClassInitializeExecuted.Should().BeTrue("because the first test ran the class initialize");

        // The cached result is only trusted together with the flag that records that the class initialize ran.
        run.ClassInfo().IsClassInitializeExecuted = false;
        List<string?> assertions = [];
        using var observer = new DiagnosticAssertionObserver(assertions.Add);

        await RunPassingAsync(run, 1);

        assertions.Should().Equal("IsClassInitializeExecuted should be true after attempting to run it.");
    }
#endif

    public async Task RunSingleTestAsyncFailsEveryTestOfTheAssemblyWhenAssemblyInitializeFailed()
    {
        int testBodyCount = 0;
        ProbeRun run = CreateProbeRun(
            testCount: 2,
            assemblyInitialize: _ => throw new InvalidOperationException("assembly initialize failure"),
            testBody: _ => testBodyCount++);

        TestResult[] first = await run.RunAsync(0);
        TestResult[] second = await run.RunAsync(1);

        first.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Failed);
        second.Should().ContainSingle("because the cached AssemblyInitialize failure is reported again").Which.Outcome.Should().Be(UnitTestOutcome.Failed);
        testBodyCount.Should().Be(0, "because no test may run once its assembly failed to initialize");
    }

    public async Task QuiescentCallbackWaitsForClassAndAssemblyFixturesOnTheRealRunner()
    {
        var state = new QuiescentPointFixtureState();
        Type classA = typeof(QuiescentPointFixtureProbeClassA);
        Type classB = typeof(QuiescentPointFixtureProbeClassB);
        MethodInfo testA = classA.GetMethod(nameof(QuiescentPointFixtureProbeClassA.Test))!;
        MethodInfo callback = classA.GetMethod(nameof(QuiescentPointFixtureProbeClassA.Callback))!;
        MethodInfo testB = classB.GetMethod(nameof(QuiescentPointFixtureProbeClassB.Test))!;
        MethodInfo assemblyInitialize = classB.GetMethod(nameof(QuiescentPointFixtureProbeClassB.AssemblyInitialize))!;
        MethodInfo classInitialize = classB.GetMethod(nameof(QuiescentPointFixtureProbeClassB.ClassInitialize))!;
        MethodInfo classCleanup = classB.GetMethod(nameof(QuiescentPointFixtureProbeClassB.ClassCleanup))!;
        MethodInfo assemblyCleanup = classB.GetMethod(nameof(QuiescentPointFixtureProbeClassB.AssemblyCleanup))!;
        var methodAttributes = new Dictionary<MethodInfo, Attribute[]>
        {
            [testA] = [new TestMethodAttribute()],
            [callback] = [new QuiescentPointAttribute(1)],
            [testB] = [new TestMethodAttribute()],
            [assemblyInitialize] = [new AssemblyInitializeAttribute()],
            [classInitialize] = [new ClassInitializeAttribute()],
            [classCleanup] = [new ClassCleanupAttribute()],
            [assemblyCleanup] = [new AssemblyCleanupAttribute()],
        };
        var invokers = new Dictionary<MethodInfo, Func<object?, object?[]?, object?>>
        {
            [testA] = (_, _) => Task.CompletedTask,
            [callback] = (_, _) => state.InvokeCallbackAsync(),
            [testB] = (_, _) => Task.CompletedTask,
            [assemblyInitialize] = (_, _) => Task.CompletedTask,
            [classInitialize] = (_, _) => state.InvokeClassInitializeAsync(),
            [classCleanup] = (_, _) => state.InvokeClassCleanupAsync(),
            [assemblyCleanup] = (_, _) => state.InvokeAssemblyCleanupAsync(),
        };
        _provider.SetReflectionOperations(new SourceGeneratedReflectionOperations(
            new SourceGeneratedReflectionDataProvider
            {
                Assembly = classA.Assembly,
                AssemblyName = classA.Assembly.GetName().Name!,
                Types = [classA, classB],
                TypesByName = new Dictionary<string, Type> { [classA.FullName!] = classA, [classB.FullName!] = classB },
                AssemblyAttributes = [],
                TypeAttributes = new Dictionary<Type, Attribute[]>
                {
                    [classA] = [new TestClassAttribute()],
                    [classB] = [new TestClassAttribute()],
                },
                TypeMethodAttributes = methodAttributes,
                TypeMethodInvokers = invokers,
                TypeConstructorsInvoker = new Dictionary<Type, SourceGeneratedReflectionDataProvider.ConstructorInvoker[]>
                {
                    [classA] = [new() { Invoker = _ => new QuiescentPointFixtureProbeClassA() }],
                    [classB] = [new() { Invoker = _ => new QuiescentPointFixtureProbeClassB() }],
                },
            }));
        _provider.MockFileOperations.Setup(value => value.LoadAssembly(Source)).Returns(classA.Assembly);

        var elementA = new UnitTestElement(new TestMethod(testA.Name, null, testA.Name, classA.FullName!, Source, null, null));
        var elementB = new UnitTestElement(new TestMethod(testB.Name, null, testB.Name, classB.FullName!, Source, null, null));
        var runner = new UnitTestRunner(CreateSettings(TestOutputCaptureMode.None), [elementA, elementB]);
        IAdapterMessageLogger logger = new Mock<IAdapterMessageLogger>().Object;
        Task<TestResult[]>? runA = null;
        Task<TestResult[]>? runB = null;

        try
        {
            runB = runner.RunSingleTestAsync(elementB, new Dictionary<string, object?>(), new Dictionary<string, object?>(), logger);
            await WaitWithTimeoutAsync(state.ClassInitializeStarted.Task, TimeSpan.FromSeconds(30));

            runA = runner.RunSingleTestAsync(elementA, new Dictionary<string, object?>(), new Dictionary<string, object?>(), logger);
            var timeoutTask = Task.Delay(TimeSpan.FromSeconds(30));
            Task firstCompletion = await Task.WhenAny(runA, state.CallbackStarted.Task, timeoutTask);
            firstCompletion.Should().NotBe(timeoutTask, "the admitted test or its callback should reach the rendezvous");
            bool callbackStartedBeforeClassInitializeFinished = state.CallbackStarted.Task.IsCompleted
                && state.IsClassInitializeRunning;

            state.AllowClassInitialize.TrySetResult(null);
            await WaitWithTimeoutAsync(state.ClassCleanupStarted.Task, TimeSpan.FromSeconds(30));
            bool callbackStartedDuringClassCleanup = state.CallbackStarted.Task.IsCompleted;
            state.AllowClassCleanup.TrySetResult(null);

            await WaitWithTimeoutAsync(state.AssemblyCleanupStarted.Task, TimeSpan.FromSeconds(30));
            bool callbackStartedDuringAssemblyCleanup = state.CallbackStarted.Task.IsCompleted;
            state.AllowAssemblyCleanup.TrySetResult(null);

            await WaitWithTimeoutAsync(state.CallbackStarted.Task, TimeSpan.FromSeconds(30));
            TestResult[] resultsA = await WaitWithTimeoutAsync(runA, TimeSpan.FromSeconds(30));
            TestResult[] resultsB = await WaitWithTimeoutAsync(runB, TimeSpan.FromSeconds(30));

            callbackStartedBeforeClassInitializeFinished.Should().BeFalse("the callback must wait for an admitted class initialization");
            callbackStartedDuringClassCleanup.Should().BeFalse("the callback must wait for class cleanup");
            callbackStartedDuringAssemblyCleanup.Should().BeFalse("the callback must wait for assembly cleanup");
            state.CallbackObservedClassInitialize.Should().BeFalse();
            state.CallbackObservedClassCleanup.Should().BeFalse();
            state.CallbackObservedAssemblyCleanup.Should().BeFalse();
            resultsA.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Passed);
            resultsB.Should().ContainSingle().Which.Outcome.Should().Be(UnitTestOutcome.Passed);
        }
        finally
        {
            state.AllowClassInitialize.TrySetResult(null);
            state.AllowClassCleanup.TrySetResult(null);
            state.AllowAssemblyCleanup.TrySetResult(null);
            Task<TestResult[]>[] runningTasks = [.. new[] { runA, runB }.OfType<Task<TestResult[]>>()];
            await WaitWithTimeoutAsync(Task.WhenAll(runningTasks), TimeSpan.FromSeconds(30));
        }
    }

    public async Task SourceGeneratedQuiescentCallbackSynchronousFailureIsReportedAsWarning()
    {
        Type callbackType = typeof(QuiescentPointFixtureProbeClassA);
        MethodInfo callback = callbackType.GetMethod(nameof(QuiescentPointFixtureProbeClassA.Callback))!;
        int invocationCount = 0;
        var invokers = new Dictionary<MethodInfo, Func<object?, object?[]?, object?>>
        {
            [callback] = (_, _) => Interlocked.Increment(ref invocationCount) == 1
                ? throw new InvalidOperationException("direct callback failure")
                : Task.CompletedTask,
        };
        _provider.SetReflectionOperations(new SourceGeneratedReflectionOperations(
            new SourceGeneratedReflectionDataProvider
            {
                Assembly = callbackType.Assembly,
                AssemblyName = callbackType.Assembly.GetName().Name!,
                Types = [callbackType],
                TypesByName = new Dictionary<string, Type> { [callbackType.FullName!] = callbackType },
                AssemblyAttributes = [],
                TypeAttributes = new Dictionary<Type, Attribute[]> { [callbackType] = [new TestClassAttribute()] },
                TypeMethodAttributes = new Dictionary<MethodInfo, Attribute[]>
                {
                    [callback] = [new QuiescentPointAttribute(1)],
                },
                TypeMethodInvokers = invokers,
            }));

        var logger = new Mock<IAdapterMessageLogger>();
        var gate = new QuiescentPointGate([(callback, 1)], () => new Mock<TestContext>().Object);

        await gate.EnterAsync();
        await gate.ExitAsync(logger.Object);
        await gate.EnterAsync();
        await gate.ExitAsync(logger.Object);

        invocationCount.Should().Be(2, "because scheduling resumes after the synchronous callback failure");
        logger.Verify(
            value => value.SendMessage(MessageLevel.Warning, It.Is<string>(message => message.Contains("direct callback failure"))),
            Times.Once);
    }

    public async Task RunSingleTestAsyncRetriesOnlyTheTestsThatDidNotPass()
    {
        (string Description, bool Fails, int ExpectedInvocations, UnitTestOutcome[] ExpectedOutcomes)[] cases =
        [
            ("a passing test", false, 1, [UnitTestOutcome.Passed]),
            ("a failing test", true, 3, [UnitTestOutcome.Failed, UnitTestOutcome.Failed, UnitTestOutcome.Failed]),
        ];

        foreach ((string description, bool fails, int expectedInvocations, UnitTestOutcome[] expectedOutcomes) in cases)
        {
            int invocations = 0;
            ProbeRun run = CreateProbeRun(
                retryAttempts: 2,
                testBody: _ =>
                {
                    invocations++;
                    if (fails)
                    {
                        throw new InvalidOperationException("test failure");
                    }
                });

            TestResult[] results = await run.RunAsync(0);

            invocations.Should().Be(expectedInvocations, "because of {0}", description);
            results.Select(result => result.Outcome).Should().Equal(expectedOutcomes, "because of {0}", description);
        }
    }

    public async Task RunSingleTestAsyncDoesNotAdmitAWaitingTestAfterAnUnresponsiveTestBeforeTheQuiescentGateResumes()
    {
        const int RendezvousTimeoutSeconds = 30;
        const int WorkerCleanupTimeoutSeconds = 30;
        var state = new QuiescentRecycleState();
        IAdapterMessageLogger logger = new Mock<IAdapterMessageLogger>().Object;
        ProbeRun run = CreateProbeRun(
            testCount: 2,
            timeoutAttribute: new TimeoutAttribute(50) { CooperativeCancellation = true },
            recycleOnUnresponsiveTest: true,
            testTimeoutGracePeriod: 50,
            testInvoker: (name, _) => name == "Test1" ? state.RunUnresponsiveAsync() : state.MarkObserverStarted());

        TestContext gateContext = new TestContextImplementation(
            testMethod: null,
            testClassFullName: null,
            new Dictionary<string, object?> { ["gate-state"] = state },
            logger,
            new TestRunCancellationToken()).Context;
        MethodInfo callback = typeof(UnitTestRunnerRunSingleTestMutationTests).GetMethod(
            nameof(WaitForGateReleaseAsync),
            BindingFlags.Static | BindingFlags.NonPublic)!;
        var gate = new QuiescentPointGate([(callback, 1)], () => gateContext);
        run.SetQuiescentPointGate(gate);

        bool manualGateEntry = false;
        Task? manualGateExit = null;
        Task<TestResult[]>? unresponsiveRun = null;
        Task<TestResult[]>? waitingRun = null;
        ExceptionDispatchInfo? runFailure = null;
        try
        {
            await gate.EnterAsync();
            manualGateEntry = true;
            unresponsiveRun = run.RunAsync(0);
            await WaitWithTimeoutAsync(state.UnresponsiveStarted, TimeSpan.FromSeconds(RendezvousTimeoutSeconds));

            manualGateExit = gate.ExitAsync(logger, testCompleted: true);
            manualGateEntry = false;

            waitingRun = run.RunAsync(1);
            waitingRun.IsCompleted.Should().BeFalse("because the quiescent callback has closed admission");
            state.ObserverStarted.IsCompleted.Should().BeFalse("because the second test is waiting at the gate");

            await WaitWithTimeoutAsync(state.CallbackStarted, TimeSpan.FromSeconds(RendezvousTimeoutSeconds));
            state.AllowCallback.TrySetResult(null);

            await WaitWithTimeoutAsync(manualGateExit, TimeSpan.FromSeconds(WorkerCleanupTimeoutSeconds));
            TestResult[] unresponsiveResults = await WaitWithTimeoutAsync(unresponsiveRun, TimeSpan.FromSeconds(WorkerCleanupTimeoutSeconds));
            unresponsiveResults.Should().ContainSingle().Which.IsUnresponsive.Should().BeTrue();

            TestResult skipped = (await WaitWithTimeoutAsync(waitingRun, TimeSpan.FromSeconds(WorkerCleanupTimeoutSeconds)))
                .Should().ContainSingle().Subject;
            skipped.Outcome.Should().Be(UnitTestOutcome.Ignored);
            skipped.IgnoreReason.Should().Contain("Test1");
            state.ObserverStarted.IsCompleted.Should().BeFalse("because stop state was published before gate admission resumed");
        }
        catch (Exception exception)
        {
            runFailure = ExceptionDispatchInfo.Capture(exception);
        }
        finally
        {
            state.AllowCallback.TrySetResult(null);
            state.ReleaseUnresponsive.TrySetResult(null);
            if (manualGateEntry)
            {
                try
                {
                    await gate.ExitAsync(logger, testCompleted: false);
                }
                catch (Exception exception)
                {
                    runFailure = CombineFailures(runFailure, exception);
                }
            }

            foreach (Task worker in new[] { manualGateExit, unresponsiveRun, waitingRun }.OfType<Task>())
            {
                try
                {
                    await WaitWithTimeoutAsync(worker, TimeSpan.FromSeconds(WorkerCleanupTimeoutSeconds));
                }
                catch (Exception exception)
                {
                    runFailure = CombineFailures(runFailure, exception);
                }
            }

            if (state.UnresponsiveStarted.IsCompleted)
            {
                try
                {
                    await WaitWithTimeoutAsync(state.UnresponsiveBodyCompleted, TimeSpan.FromSeconds(WorkerCleanupTimeoutSeconds));
                }
                catch (Exception exception)
                {
                    runFailure = CombineFailures(runFailure, exception);
                }
            }
        }

        runFailure?.Throw();
    }

    public async Task RunSingleTestAsyncStopsRetryingAfterAnAttemptBecomesUnresponsive()
    {
        const int RendezvousTimeoutSeconds = 30;
        const int WorkerCleanupTimeoutSeconds = 30;
        var state = new QuiescentRecycleState();
        ProbeRun run = CreateProbeRun(
            retryAttempts: 2,
            timeoutAttribute: new TimeoutAttribute(1_000) { CooperativeCancellation = true },
            recycleOnUnresponsiveTest: true,
            testTimeoutGracePeriod: 50,
            testInvoker: (_, _) => state.RunFailureThenUnresponsiveRetryAsync());
        Task<TestResult[]>? execution = null;
        ExceptionDispatchInfo? runFailure = null;

        try
        {
            execution = run.RunAsync(0);
            await WaitWithTimeoutAsync(state.UnresponsiveStarted, TimeSpan.FromSeconds(RendezvousTimeoutSeconds));

            TestResult[] results = await WaitWithTimeoutAsync(execution, TimeSpan.FromSeconds(WorkerCleanupTimeoutSeconds));

            state.AttemptCount.Should().Be(2, "because the timeout result from retry attempt 2 must stop retry attempt 3");
            results.Select(result => result.Outcome).Should().Equal(UnitTestOutcome.Failed, UnitTestOutcome.Timeout);
            results[0].IsSupersededRetryAttempt.Should().BeTrue();
            results[1].IsSupersededRetryAttempt.Should().BeFalse();
            results[1].IsUnresponsive.Should().BeTrue();
        }
        catch (Exception exception)
        {
            runFailure = ExceptionDispatchInfo.Capture(exception);
        }
        finally
        {
            state.ReleaseUnresponsive.TrySetResult(null);
            if (execution is not null)
            {
                try
                {
                    await WaitWithTimeoutAsync(execution, TimeSpan.FromSeconds(WorkerCleanupTimeoutSeconds));
                }
                catch (Exception exception)
                {
                    runFailure = CombineFailures(runFailure, exception);
                }
            }

            if (state.UnresponsiveStarted.IsCompleted)
            {
                try
                {
                    await WaitWithTimeoutAsync(state.UnresponsiveBodyCompleted, TimeSpan.FromSeconds(WorkerCleanupTimeoutSeconds));
                }
                catch (Exception exception)
                {
                    runFailure = CombineFailures(runFailure, exception);
                }
            }
        }

        runFailure?.Throw();
    }

    public void AlignAttemptNumberCarriesTheAttemptOfTheLastResultThatIsNotSuperseded()
    {
        // The results given to the method end with the final attempt, which is never superseded, so the loop can
        // only be told apart from its mutations with arrays that the runner does not produce itself.
        (string Description, TestResult[] Preceding, int Expected)[] cases =
        [
            ("a final attempt after a superseded one", [Attempt(1, isSuperseded: true), Attempt(2, isSuperseded: false)], 2),
            ("a superseded attempt after the final one", [Attempt(3, isSuperseded: false), Attempt(1, isSuperseded: true)], 3),
            ("two results that are not superseded", [Attempt(2, isSuperseded: false), Attempt(3, isSuperseded: false)], 3),
        ];
        MethodInfo align = typeof(UnitTestRunner).GetMethod("AlignAttemptNumber", BindingFlags.Static | BindingFlags.NonPublic)!;

        foreach ((string description, TestResult[] preceding, int expected) in cases)
        {
            var cleanupResult = new TestResult();

            var aligned = (TestResult)align.Invoke(null, [cleanupResult, preceding])!;

            aligned.Should().BeSameAs(cleanupResult, "because of {0}", description);
            aligned.RetryAttemptNumber.Should().Be(expected, "because of {0}", description);
        }
    }

    private static TestResult Attempt(int attemptNumber, bool isSuperseded)
        => new() { RetryAttemptNumber = attemptNumber, IsSupersededRetryAttempt = isSuperseded };

    private static string Describe(string phase, TestContext context, string key)
        => $"{phase} sees {key}={ReadProperty(context, key) ?? "<absent>"}";

    private static string? ReadProperty(TestContext context, string key)
        => context.Properties.TryGetValue(key, out object? value) ? value as string : null;

    private static async Task WaitWithTimeoutAsync(Task task, TimeSpan timeout)
    {
        var timeoutTask = Task.Delay(timeout);
        if (await Task.WhenAny(task, timeoutTask).ConfigureAwait(false) != task)
        {
            throw new TimeoutException($"The operation did not complete within {timeout}.");
        }

        await task.ConfigureAwait(false);
    }

    private static async Task<T> WaitWithTimeoutAsync<T>(Task<T> task, TimeSpan timeout)
    {
        await WaitWithTimeoutAsync((Task)task, timeout).ConfigureAwait(false);
        return await task.ConfigureAwait(false);
    }

    private static async Task RunPassingAsync(ProbeRun run, int index)
    {
        TestResult[] results = await run.RunAsync(index);

        TestResult result = results.Should().ContainSingle("because the arrangement runs the test normally").Subject;
        result.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    private static MSTestSettings CreateSettings(
        TestOutputCaptureMode captureMode,
        bool recycleOnUnresponsiveTest = false,
        int testTimeoutGracePeriod = 0)
    {
        var settings = new MSTestSettings();
        SetSetting(settings, nameof(MSTestSettings.OutputCaptureMode), captureMode);
        SetSetting(settings, nameof(MSTestSettings.RecycleOnUnresponsiveTest), recycleOnUnresponsiveTest);
        SetSetting(settings, nameof(MSTestSettings.TestTimeoutGracePeriod), testTimeoutGracePeriod);
        return settings;
    }

    private static void SetSetting<T>(MSTestSettings settings, string name, T value)
        => typeof(MSTestSettings)
            .GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(settings, value);

    private static void AddLifecycleMethod(
        Dictionary<MethodInfo, Attribute[]> methodAttributes,
        Dictionary<MethodInfo, Func<object?, object?[]?, object?>> invokers,
        string methodName,
        Attribute attribute,
        Action<TestContext>? body)
    {
        if (body is null)
        {
            return;
        }

        MethodInfo method = typeof(RunProbe).GetMethod(methodName)!;
        methodAttributes[method] = [attribute];
        invokers[method] = (_, arguments) =>
        {
            body((TestContext)arguments![0]!);
            return Task.CompletedTask;
        };
    }

    // The probe's lifecycle attributes are supplied per case through the source-generated metadata: real attributes on
    // the type would also be picked up by the other runner tests that inspect this assembly with ordinary reflection.
    private ProbeRun CreateProbeRun(
        int testCount = 1,
        Action<TestContext>? assemblyInitialize = null,
        Action<TestContext>? classInitialize = null,
        Action<TestContext>? classCleanup = null,
        Action<TestContext>? assemblyCleanup = null,
        Action<TestContext>? testBody = null,
        int retryAttempts = 0,
        TimeoutAttribute? timeoutAttribute = null,
        bool recycleOnUnresponsiveTest = false,
        int testTimeoutGracePeriod = 0,
        Func<string, TestContext, object?>? testInvoker = null)
    {
        Type type = typeof(RunProbe);
        var methodAttributes = new Dictionary<MethodInfo, Attribute[]>();
        var invokers = new Dictionary<MethodInfo, Func<object?, object?[]?, object?>>();
        var elements = new UnitTestElement[testCount];
        for (int i = 0; i < elements.Length; i++)
        {
            string name = $"Test{i + 1}";
            MethodInfo test = type.GetMethod(name)!;
            List<Attribute> attributes = [new TestMethodAttribute()];
            if (retryAttempts > 0)
            {
                attributes.Add(new RetryAttribute(retryAttempts));
            }

            if (timeoutAttribute is not null)
            {
                attributes.Add(timeoutAttribute);
            }

            methodAttributes[test] = [.. attributes];
            invokers[test] = (_, _) =>
            {
                if (testInvoker is not null)
                {
                    return testInvoker(name, TestContext.Current!);
                }

                testBody?.Invoke(TestContext.Current!);
                return Task.CompletedTask;
            };
            elements[i] = new UnitTestElement(new TestMethod(name, null, name, type.FullName!, Source, null, null));
        }

        AddLifecycleMethod(methodAttributes, invokers, nameof(RunProbe.AssemblyInitialize), new AssemblyInitializeAttribute(), assemblyInitialize);
        AddLifecycleMethod(methodAttributes, invokers, nameof(RunProbe.ClassInitialize), new ClassInitializeAttribute(), classInitialize);
        AddLifecycleMethod(methodAttributes, invokers, nameof(RunProbe.ClassCleanup), new ClassCleanupAttribute(), classCleanup);
        AddLifecycleMethod(methodAttributes, invokers, nameof(RunProbe.AssemblyCleanup), new AssemblyCleanupAttribute(), assemblyCleanup);

        _provider.SetReflectionOperations(new SourceGeneratedReflectionOperations(
            new SourceGeneratedReflectionDataProvider
            {
                Assembly = type.Assembly,
                AssemblyName = type.Assembly.GetName().Name!,
                Types = [type],
                TypesByName = new Dictionary<string, Type> { [type.FullName!] = type },
                AssemblyAttributes = [],
                TypeAttributes = new Dictionary<Type, Attribute[]> { [type] = [new TestClassAttribute()] },
                TypeMethodAttributes = methodAttributes,
                TypeMethodInvokers = invokers,
                TypeConstructorsInvoker = new Dictionary<Type, SourceGeneratedReflectionDataProvider.ConstructorInvoker[]>
                {
                    [type] = [new() { Invoker = _ => new RunProbe() }],
                },
            }));
        _provider.MockFileOperations.Setup(value => value.LoadAssembly(Source)).Returns(type.Assembly);

        return new ProbeRun(
            new UnitTestRunner(CreateSettings(TestOutputCaptureMode.None, recycleOnUnresponsiveTest, testTimeoutGracePeriod), elements),
            elements);
    }

    private static Task WaitForGateReleaseAsync(TestContext context)
        => ((QuiescentRecycleState)context.Properties["gate-state"]!).WaitInCallbackAsync();

    private static ExceptionDispatchInfo CombineFailures(ExceptionDispatchInfo? priorFailure, Exception newFailure)
        => priorFailure is null
            ? ExceptionDispatchInfo.Capture(newFailure)
            : ExceptionDispatchInfo.Capture(new AggregateException(priorFailure.SourceException, newFailure));

    // Cancelling the shared token reaches exactly the contexts that were not disposed.
    private List<string> CancelAndDescribeContexts(int skip)
    {
        _provider.SharedToken.Cancel();

        List<string> descriptions = [];
        foreach (RecordedContext recorded in _provider.Contexts.Skip(skip))
        {
            string disposition = recorded.Context.Context.CancellationTokenSource.IsCancellationRequested ? "alive" : "disposed";
            descriptions.Add($"{recorded.Kind}:{disposition}");
        }

        return descriptions;
    }

    private sealed class ProbeRun
    {
        private readonly UnitTestRunner _runner;
        private readonly UnitTestElement[] _elements;
        private readonly IAdapterMessageLogger _logger = new Mock<IAdapterMessageLogger>().Object;

        public ProbeRun(UnitTestRunner runner, UnitTestElement[] elements)
        {
            _runner = runner;
            _elements = elements;
        }

        public UnitTestElement Element(int index)
            => _elements[index];

#if DEBUG && !NETFRAMEWORK
        public TestClassInfo ClassInfo()
        {
            var typeCache = (TypeCache)typeof(UnitTestRunner).GetField("_typeCache", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_runner)!;
            return typeCache.ClassInfoCache.Single()!;
        }
#endif

        public Task<TestResult[]> RunAsync(int index)
            => RunAsync(_elements[index], new Dictionary<string, object?>(), new Dictionary<string, object?>());

        public Task<TestResult[]> RunAsync(UnitTestElement? element, IDictionary<string, object?>? testContextProperties, IDictionary<string, object?>? lifecycleContextProperties)
            => _runner.RunSingleTestAsync(element!, testContextProperties!, lifecycleContextProperties!, _logger);

        public void SetQuiescentPointGate(QuiescentPointGate gate)
            => typeof(UnitTestRunner).GetField("_quiescentPointGate", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_runner, gate);
    }

    private sealed class QuiescentRecycleState
    {
        private readonly TaskCompletionSource<object?> _unresponsiveStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<object?> _unresponsiveBodyCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private TaskCompletionSource<object?> AllowUnresponsiveSignal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource<object?> _callbackStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private TaskCompletionSource<object?> AllowCallbackSignal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource<object?> _observerStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _attemptCount;

        internal Task UnresponsiveStarted => _unresponsiveStarted.Task;

        internal Task UnresponsiveBodyCompleted => _unresponsiveBodyCompleted.Task;

        internal Task CallbackStarted => _callbackStarted.Task;

        internal TaskCompletionSource<object?> AllowCallback => AllowCallbackSignal;

        internal TaskCompletionSource<object?> ReleaseUnresponsive => AllowUnresponsiveSignal;

        internal Task ObserverStarted => _observerStarted.Task;

        internal int AttemptCount => Volatile.Read(ref _attemptCount);

        internal async Task WaitInCallbackAsync()
        {
            _callbackStarted.TrySetResult(null);
            await AllowCallbackSignal.Task.ConfigureAwait(false);
        }

        internal Task MarkObserverStarted()
        {
            _observerStarted.TrySetResult(null);
            return Task.CompletedTask;
        }

        internal Task RunUnresponsiveAsync()
        {
            _unresponsiveStarted.TrySetResult(null);
            return WaitUntilReleasedAsync();
        }

        internal Task RunFailureThenUnresponsiveRetryAsync()
        {
            int attempt = Interlocked.Increment(ref _attemptCount);
            if (attempt == 1)
            {
                return Task.FromException(new InvalidOperationException("initial attempt failure"));
            }

            if (attempt == 2)
            {
                _unresponsiveStarted.TrySetResult(null);
                return WaitUntilReleasedAsync();
            }

            return Task.CompletedTask;
        }

        private async Task WaitUntilReleasedAsync()
        {
            try
            {
                await AllowUnresponsiveSignal.Task.ConfigureAwait(false);
            }
            finally
            {
                _unresponsiveBodyCompleted.TrySetResult(null);
            }
        }
    }

    private sealed class RecordedContext
    {
        public RecordedContext(string kind, TestContextImplementation context)
        {
            Kind = kind;
            Context = context;
        }

        public string Kind { get; }

        public TestContextImplementation Context { get; }
    }

    private sealed class CapturingPlatformServiceProvider : TestablePlatformServiceProvider, IPlatformServiceProvider
    {
        public ConcurrentQueue<RecordedContext> Contexts { get; } = new();

        public TestRunCancellationToken SharedToken { get; } = new();

        public Action? OnTestContextCreated { get; set; }

        public new ITestContext GetTestContext(ITestMethod? testMethod, string? testClassFullName, IDictionary<string, object?> properties, IAdapterMessageLogger messageLogger, UnitTestOutcome outcome)
        {
            var context = new TestContextImplementation(testMethod, testClassFullName, properties, messageLogger, SharedToken);
            context.SetOutcome(outcome);

            string kind = testMethod is not null ? "test" : testClassFullName is null ? "assembly" : "class";
            Contexts.Enqueue(new RecordedContext(kind, context));
            if (testMethod is not null)
            {
                OnTestContextCreated?.Invoke();
            }

            return context;
        }
    }

    private sealed class RunProbe
    {
        public RunProbe()
        {
        }

        public static void AssemblyInitialize(TestContext context)
        {
        }

        public static void ClassInitialize(TestContext context)
        {
        }

        public static void ClassCleanup(TestContext context)
        {
        }

        public static void AssemblyCleanup(TestContext context)
        {
        }

        public Task Test1() => Task.CompletedTask;

        public Task Test2() => Task.CompletedTask;
    }

    private sealed class QuiescentPointFixtureState
    {
        internal TaskCompletionSource<object?> ClassInitializeStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<object?> AllowClassInitialize { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<object?> ClassCleanupStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<object?> AllowClassCleanup { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<object?> AssemblyCleanupStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<object?> AllowAssemblyCleanup { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<object?> CallbackStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _classInitializeIsRunning;

        private int _classCleanupIsRunning;

        private int _assemblyCleanupIsRunning;

        internal bool IsClassInitializeRunning => Volatile.Read(ref _classInitializeIsRunning) != 0;

        private bool IsClassCleanupRunning => Volatile.Read(ref _classCleanupIsRunning) != 0;

        private bool IsAssemblyCleanupRunning => Volatile.Read(ref _assemblyCleanupIsRunning) != 0;

        internal bool CallbackObservedClassInitialize { get; private set; }

        internal bool CallbackObservedClassCleanup { get; set; }

        internal bool CallbackObservedAssemblyCleanup { get; set; }

        internal async Task InvokeClassInitializeAsync()
        {
            Volatile.Write(ref _classInitializeIsRunning, 1);
            ClassInitializeStarted.TrySetResult(null);
            try
            {
                await AllowClassInitialize.Task.ConfigureAwait(false);
            }
            finally
            {
                Volatile.Write(ref _classInitializeIsRunning, 0);
            }
        }

        internal async Task InvokeClassCleanupAsync()
        {
            Volatile.Write(ref _classCleanupIsRunning, 1);
            ClassCleanupStarted.TrySetResult(null);
            try
            {
                await AllowClassCleanup.Task.ConfigureAwait(false);
            }
            finally
            {
                Volatile.Write(ref _classCleanupIsRunning, 0);
            }
        }

        internal async Task InvokeAssemblyCleanupAsync()
        {
            Volatile.Write(ref _assemblyCleanupIsRunning, 1);
            AssemblyCleanupStarted.TrySetResult(null);
            try
            {
                await AllowAssemblyCleanup.Task.ConfigureAwait(false);
            }
            finally
            {
                Volatile.Write(ref _assemblyCleanupIsRunning, 0);
            }
        }

        internal Task InvokeCallbackAsync()
        {
            CallbackStarted.TrySetResult(null);
            CallbackObservedClassInitialize = IsClassInitializeRunning;
            CallbackObservedClassCleanup = IsClassCleanupRunning;
            CallbackObservedAssemblyCleanup = IsAssemblyCleanupRunning;
            return Task.CompletedTask;
        }
    }
}

public sealed class QuiescentPointFixtureProbeClassA
{
    public void Test()
    {
    }

    public static Task Callback(TestContext context)
        => Task.CompletedTask;
}

public sealed class QuiescentPointFixtureProbeClassB
{
    public static Task AssemblyInitialize(TestContext context)
        => Task.CompletedTask;

    public static Task ClassInitialize(TestContext context)
        => Task.CompletedTask;

    public void Test()
    {
    }

    public static Task ClassCleanup(TestContext context)
        => Task.CompletedTask;

    public static Task AssemblyCleanup(TestContext context)
        => Task.CompletedTask;
}
