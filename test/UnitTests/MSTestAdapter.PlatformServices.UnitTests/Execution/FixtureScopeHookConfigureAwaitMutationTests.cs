// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using MSTestAdapter.PlatformServices.UnitTests.Helpers;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.Execution;

/// <summary>
/// Pins that awaiting a pending fixture scope hook never resumes the fixture on the caller's synchronization context.
/// </summary>
public sealed class FixtureScopeHookConfigureAwaitMutationTests : TestContainer
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    public async Task RunAssemblyInitializeAsync_WithPendingStartingHook_NeverResumesOnTheCapturedSynchronizationContext()
    {
        var probe = new ContinuationProbe();
        TaskCompletionSource<bool> gate = Hooks.Arm();
        var assemblyInfo = new TestAssemblyInfo(typeof(Hooks).Assembly)
        {
            AssemblyInitializeMethod = Method(nameof(Hooks.NoOp)),
        };
        assemblyInfo.FixtureScopeStartingHooks.Add(Method(nameof(Hooks.Pending)));
        using TestContextImplementation testContext = CreateContext();

        Task<TestResult> runner = probe.Run(() => assemblyInfo.RunAssemblyInitializeAsync(testContext));

        runner.IsCompleted.Should().BeFalse("the starting hook is still pending");
        gate.SetResult(true);
        await WaitFor(runner);

        (await runner).Outcome.Should().Be(UnitTestOutcome.Passed);
        probe.PostCount.Should().Be(0, "the assembly initialization must not resume on the caller's synchronization context after the starting hook");
    }

    public async Task RunAssemblyInitializeAsync_WithPendingCompletedHook_NeverResumesOnTheCapturedSynchronizationContext()
    {
        var probe = new ContinuationProbe();
        TaskCompletionSource<bool> gate = Hooks.Arm();
        var assemblyInfo = new TestAssemblyInfo(typeof(Hooks).Assembly)
        {
            AssemblyInitializeMethod = Method(nameof(Hooks.NoOp)),
        };
        assemblyInfo.FixtureScopeCompletedHooks.Add(Method(nameof(Hooks.Pending)));
        using TestContextImplementation testContext = CreateContext();

        Task<TestResult> runner = probe.Run(() => assemblyInfo.RunAssemblyInitializeAsync(testContext));

        runner.IsCompleted.Should().BeFalse("the completed hook is still pending");
        gate.SetResult(true);
        await WaitFor(runner);

        (await runner).Outcome.Should().Be(UnitTestOutcome.Passed);
        probe.PostCount.Should().Be(0, "the assembly initialization must not resume on the caller's synchronization context after the completed hook");
    }

    public async Task ExecuteAssemblyCleanupAsync_WithPendingCompletedHook_NeverResumesOnTheCapturedSynchronizationContext()
    {
        var probe = new ContinuationProbe();
        TaskCompletionSource<bool> gate = Hooks.Arm();
        var assemblyInfo = new TestAssemblyInfo(typeof(Hooks).Assembly)
        {
            AssemblyCleanupMethod = Method(nameof(Hooks.NoOp)),
        };
        assemblyInfo.FixtureScopeCompletedHooks.Add(Method(nameof(Hooks.Pending)));
        using TestContextImplementation testContext = CreateContext();

        Task<TestFailedException?> runner = probe.Run(() => assemblyInfo.ExecuteAssemblyCleanupAsync(testContext));

        runner.IsCompleted.Should().BeFalse("the completed hook is still pending");
        gate.SetResult(true);
        await WaitFor(runner);

        (await runner).Should().BeNull();
        probe.PostCount.Should().Be(0, "the assembly cleanup must not resume on the caller's synchronization context after the completed hook");
    }

    public async Task ExecuteAssemblyCleanupAsync_WithPendingStartingHook_NeverResumesOnTheCapturedSynchronizationContext()
    {
        var probe = new ContinuationProbe();
        TaskCompletionSource<bool> gate = Hooks.Arm();
        var assemblyInfo = new TestAssemblyInfo(typeof(Hooks).Assembly)
        {
            AssemblyCleanupMethod = Method(nameof(Hooks.NoOp)),
        };
        assemblyInfo.FixtureScopeStartingHooks.Add(Method(nameof(Hooks.Pending)));
        using TestContextImplementation testContext = CreateContext();

        Task<TestFailedException?> runner = probe.Run(() => assemblyInfo.ExecuteAssemblyCleanupAsync(testContext));

        runner.IsCompleted.Should().BeFalse("the starting hook is still pending");
        gate.SetResult(true);
        await WaitFor(runner);

        (await runner).Should().BeNull();
        probe.PostCount.Should().Be(0, "the assembly cleanup must not resume on the caller's synchronization context after the starting hook");
    }

    public async Task RunClassInitializeAsync_WithPendingStartingHook_NeverResumesOnTheCapturedSynchronizationContext()
    {
        var probe = new ContinuationProbe();
        TaskCompletionSource<bool> gate = Hooks.Arm();
        TestClassInfo classInfo = CreateClassInfo();
        classInfo.Parent.FixtureScopeStartingHooks.Add(Method(nameof(Hooks.Pending)));
        using TestContextImplementation testContext = CreateContext();

        Task runner = probe.Run(() => classInfo.RunClassInitializeAsync(testContext));

        runner.IsCompleted.Should().BeFalse("the starting hook is still pending");
        gate.SetResult(true);
        await WaitFor(runner);

        classInfo.IsClassInitializeExecuted.Should().BeTrue();
        probe.PostCount.Should().Be(0, "the class initialization must not resume on the caller's synchronization context after the starting hook");
    }

    public async Task RunClassInitializeAsync_WithPendingCompletedHook_NeverResumesOnTheCapturedSynchronizationContext()
    {
        var probe = new ContinuationProbe();
        TaskCompletionSource<bool> gate = Hooks.Arm();
        TestClassInfo classInfo = CreateClassInfo();
        classInfo.Parent.FixtureScopeCompletedHooks.Add(Method(nameof(Hooks.Pending)));
        using TestContextImplementation testContext = CreateContext();

        Task runner = probe.Run(() => classInfo.RunClassInitializeAsync(testContext));

        runner.IsCompleted.Should().BeFalse("the completed hook is still pending");
        gate.SetResult(true);
        await WaitFor(runner);

        classInfo.IsClassInitializeExecuted.Should().BeTrue();
        probe.PostCount.Should().Be(0, "the class initialization must not resume on the caller's synchronization context after the completed hook");
    }

    private static MethodInfo Method(string name) => typeof(Hooks).GetMethod(name)!;

    private static TestContextImplementation CreateContext()
        => new(null, typeof(Hooks).FullName, new Dictionary<string, object?>(), null, null);

    private static TestClassInfo CreateClassInfo()
    {
        var classInfo = new TestClassInfo(typeof(Hooks), null, true, new TestClassAttribute(), new TestAssemblyInfo(typeof(Hooks).Assembly))
        {
            ClassInitializeMethod = typeof(Hooks).GetMethod(nameof(Hooks.NoOp))!,
        };
        return classInfo;
    }

    private static async Task WaitFor(Task task)
    {
        Task completed = await Task.WhenAny(task, Task.Delay(WaitTimeout));
        completed.Should().BeSameAs(task, "the awaited operation timed out");
        await task;
    }

    public static class Hooks
    {
        private static TaskCompletionSource<bool>? s_gate;

        public static TaskCompletionSource<bool> Arm()
            => s_gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        public static Task Pending(FixtureScopeContext context) => s_gate!.Task;

        public static void NoOp()
        {
        }
    }
}
