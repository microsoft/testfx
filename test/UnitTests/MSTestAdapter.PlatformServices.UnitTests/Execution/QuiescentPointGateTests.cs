// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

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
        await blockedEnter.WaitAsync(TimeSpan.FromSeconds(30));
        await gate.ExitAsync(_logger.Object);

        recorder.InvocationCount.Should().Be(2);
    }

    public async Task FailingCallbackIsReportedAsWarningAndSchedulingResumes()
    {
        var recorder = new CallbackRecorder { Exception = new InvalidOperationException("boom") };
        QuiescentPointGate gate = CreateGate(recorder, interval: 1);

        await gate.EnterAsync();
        await gate.ExitAsync(_logger.Object);
        await gate.EnterAsync().WaitAsync(TimeSpan.FromSeconds(30));
        await gate.ExitAsync(_logger.Object);

        recorder.InvocationCount.Should().Be(2);
        _logger.Verify(l => l.SendMessage(MessageLevel.Warning, It.Is<string>(m => m.Contains(nameof(CallbackRecorder.Callback)) && m.Contains("boom"))), Times.Exactly(2));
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

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            for (int i = 0; i < 25; i++)
            {
                await gate.EnterAsync();
                Interlocked.Increment(ref running);
                await Task.Yield();
                Interlocked.Decrement(ref running);
                await gate.ExitAsync(_logger.Object);
            }
        }))).WaitAsync(TimeSpan.FromSeconds(60));

        gate.CompletedTests.Should().Be(200);
        overlaps.Should().Be(0);

        // Points that become due again while the gate drains are coalesced into the pending pause.
        recorder.InvocationCount.Should().BeInRange(1, 66);
        _logger.Verify(l => l.SendMessage(It.IsAny<MessageLevel>(), It.IsAny<string>()), Times.Never);
    }

    private static QuiescentPointGate CreateGate(CallbackRecorder recorder, int interval)
    {
        CallbackRecorder.Current.Value = recorder;
        return new QuiescentPointGate(
            [(typeof(CallbackRecorder).GetMethod(nameof(CallbackRecorder.Callback))!, interval)],
            () => new Mock<TestContext>().Object);
    }

    public sealed class CallbackRecorder
    {
        internal static readonly AsyncLocal<CallbackRecorder?> Current = new();

        private int _invocationCount;

        public int InvocationCount => Volatile.Read(ref _invocationCount);

        public Exception? Exception { get; set; }

        public Action? OnInvoke { get; set; }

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
    }
}
