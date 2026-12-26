// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using MSTestAdapter.PlatformServices.UnitTests.Helpers;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public class QuiescentPointGateTests : TestContainer
{
    private readonly Mock<IAdapterMessageLogger> _logger = new();

    public async Task SequentialTestsInvokeCallbackEveryIntervalCompletedTests()
    {
        var recorder = new CallbackRecorder();
        QuiescentPointGate gate = CreateGate(recorder, interval: 2);

        for (int i = 0; i < 5; i++)
        {
            await gate.EnterAsync();
            await gate.ExitAsync(_logger.Object);
        }

        recorder.InvocationCount.Should().Be(2);
        gate.CompletedTests.Should().Be(5);
    }

    public async Task CompletionBeforeFirstIntervalDoesNotPauseAdmission()
    {
        var recorder = new CallbackRecorder();
        QuiescentPointGate gate = CreateGate(recorder, interval: 3);
        await gate.EnterAsync();
        await gate.EnterAsync();
        await gate.ExitAsync(_logger.Object);

        Task admission = gate.EnterAsync();
        bool enteredBeforeSecondTestFinished = admission.IsCompleted;

        await gate.ExitAsync(_logger.Object);
        await WaitWithTimeoutAsync(admission, TimeSpan.FromSeconds(30));
        await gate.ExitAsync(_logger.Object);

        enteredBeforeSecondTestFinished.Should().BeTrue();
        recorder.InvocationCount.Should().Be(1);
        gate.CompletedTests.Should().Be(3);
    }

    public async Task StopReportsTheFirstUnresponsiveTestToLaterEntrants()
    {
        var gate = new QuiescentPointGate([], () => new Mock<TestContext>().Object);

        gate.RequestStop("first timed-out test");
        gate.RequestStop("second timed-out test");

        string? blockedBy = await gate.TryEnterTestAsync();

        blockedBy.Should().Be("first timed-out test");
    }

    public async Task ExitAsyncDoesNotCaptureTheCallingContextWhileWaitingForACallback()
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var recorder = new CallbackRecorder { CallbackCompletion = completion.Task };
        QuiescentPointGate gate = CreateGate(recorder, interval: 1, nameof(CallbackRecorder.PendingCallback));
        var probe = new ContinuationProbe();
        await gate.EnterAsync();

        Task exit = probe.Run(() => gate.ExitAsync(_logger.Object));
        bool wasWaiting = !exit.IsCompleted;
        completion.SetResult(true);
        await WaitWithTimeoutAsync(exit, TimeSpan.FromSeconds(30));

        wasWaiting.Should().BeTrue();
        probe.PostCount.Should().Be(0);
    }

    public async Task DueCallbackWaitsForInFlightTestsAndBlocksNewTestsUntilItCompletes()
    {
        var recorder = new CallbackRecorder();
        QuiescentPointGate gate = CreateGate(recorder, interval: 1);

        await gate.EnterAsync();
        await gate.EnterAsync();

        // The first completion makes the callback due, but another test is still running.
        await gate.ExitAsync(_logger.Object);
        recorder.InvocationCount.Should().Be(0);

        Task blockedEnter = gate.EnterAsync();
        await Task.Delay(50);
        blockedEnter.IsCompleted.Should().BeFalse("no new test may start while a quiescent point is pending");

        // The last in-flight test runs the callback and releases the scheduler.
        await gate.ExitAsync(_logger.Object);
        recorder.InvocationCount.Should().Be(1);
        await WaitWithTimeoutAsync(blockedEnter, TimeSpan.FromSeconds(30));
        await gate.ExitAsync(_logger.Object);

        recorder.InvocationCount.Should().Be(2);
    }

    public async Task FailingCallbackIsReportedAsWarningAndSchedulingResumes()
    {
        var recorder = new CallbackRecorder { Exception = new InvalidOperationException("boom") };
        QuiescentPointGate gate = CreateGate(recorder, interval: 1);

        await gate.EnterAsync();
        await gate.ExitAsync(_logger.Object);
        await WaitWithTimeoutAsync(gate.EnterAsync(), TimeSpan.FromSeconds(30));
        await gate.ExitAsync(_logger.Object);

        recorder.InvocationCount.Should().Be(2);
        _logger.Verify(l => l.SendMessage(MessageLevel.Warning, It.Is<string>(m => m.Contains(nameof(CallbackRecorder.Callback)) && m.Contains("boom"))), Times.Exactly(2));
    }

    public async Task AsyncCallbackFailuresAreReportedAsWarningsAndSchedulingResumes()
    {
        var recorder = new CallbackRecorder { Exception = new InvalidOperationException("async boom") };
        QuiescentPointGate gate = CreateGate(recorder, interval: 1, nameof(CallbackRecorder.AsyncCallback));

        await gate.EnterAsync();
        await gate.ExitAsync(_logger.Object);
        await gate.EnterAsync();
        await gate.ExitAsync(_logger.Object);

        recorder.InvocationCount.Should().Be(2);
        _logger.Verify(l => l.SendMessage(MessageLevel.Warning, It.Is<string>(m => m.Contains(nameof(CallbackRecorder.AsyncCallback)) && m.Contains("async boom"))), Times.Exactly(2));
    }

    public async Task CallbackContextIsDisposedAfterItsAsyncCallbackCompletes()
    {
        var recorder = new CallbackRecorder();
        var context = new Mock<TestContext>();
        bool isDisposed = false;
        context.As<IDisposable>().Setup(value => value.Dispose()).Callback(() => isDisposed = true);
        recorder.IsContextDisposed = () => isDisposed;
        QuiescentPointGate gate = CreateGate(recorder, interval: 1, nameof(CallbackRecorder.AsyncCallback), () => context.Object);

        await gate.EnterAsync();
        await gate.ExitAsync(_logger.Object);

        recorder.WasContextDisposedDuringCallback.Should().BeFalse();
        isDisposed.Should().BeTrue();
        context.As<IDisposable>().Verify(value => value.Dispose(), Times.Once);
    }

    public async Task ConcurrentTestsNeverRunWhileCallbackExecutes()
    {
        var recorder = new CallbackRecorder();
        QuiescentPointGate gate = CreateGate(recorder, interval: 3);
        int running = 0;
        int overlaps = 0;
        recorder.OnInvoke = () =>
        {
            if (Volatile.Read(ref running) != 0)
            {
                Interlocked.Increment(ref overlaps);
            }
        };

        await WaitWithTimeoutAsync(
            Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
            {
                for (int i = 0; i < 25; i++)
                {
                    await gate.EnterAsync();
                    Interlocked.Increment(ref running);
                    await Task.Yield();
                    Interlocked.Decrement(ref running);
                    await gate.ExitAsync(_logger.Object);
                }
            }))),
            TimeSpan.FromSeconds(60));

        gate.CompletedTests.Should().Be(200);
        overlaps.Should().Be(0);

        // Points that become due again while the gate drains are coalesced into the pending pause.
        recorder.InvocationCount.Should().BeInRange(1, 66);
        _logger.Verify(l => l.SendMessage(It.IsAny<MessageLevel>(), It.IsAny<string>()), Times.Never);
    }

    private static QuiescentPointGate CreateGate(
        CallbackRecorder recorder,
        int interval,
        string callbackName = nameof(CallbackRecorder.Callback),
        Func<TestContext>? contextFactory = null)
    {
        CallbackRecorder.Current.Value = recorder;
        return new QuiescentPointGate(
            [(typeof(CallbackRecorder).GetMethod(callbackName)!, interval)],
            contextFactory ?? (() => new Mock<TestContext>().Object));
    }

    private static async Task WaitWithTimeoutAsync(Task task, TimeSpan timeout)
    {
        var timeoutTask = Task.Delay(timeout);
        if (await Task.WhenAny(task, timeoutTask).ConfigureAwait(false) != task)
        {
            throw new TimeoutException($"The task did not complete within {timeout}.");
        }

        await task.ConfigureAwait(false);
    }

    public sealed class CallbackRecorder
    {
        internal static readonly AsyncLocal<CallbackRecorder?> Current = new();

        private int _invocationCount;

        public int InvocationCount => Volatile.Read(ref _invocationCount);

        public Exception? Exception { get; set; }

        public Action? OnInvoke { get; set; }

        public Func<bool>? IsContextDisposed { get; set; }

        public Task? CallbackCompletion { get; set; }

        public bool WasContextDisposedDuringCallback { get; private set; }

        public static void Callback(TestContext context)
        {
            CallbackRecorder recorder = Current.Value!;
            Interlocked.Increment(ref recorder._invocationCount);
            recorder.OnInvoke?.Invoke();
            if (recorder.Exception is not null)
            {
                throw recorder.Exception;
            }
        }

        public static async Task AsyncCallback(TestContext context)
        {
            CallbackRecorder recorder = Current.Value!;
            Interlocked.Increment(ref recorder._invocationCount);
            await Task.Yield();
            recorder.WasContextDisposedDuringCallback = recorder.IsContextDisposed?.Invoke() ?? false;
            if (recorder.Exception is not null)
            {
                throw recorder.Exception;
            }
        }

        public static Task PendingCallback(TestContext context)
            => Current.Value!.CallbackCompletion!;
    }
}
