// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Resources;

using Moq;

using TestFramework.ForTestingMSTest;

using ITestMethod = Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface.ObjectModel.ITestMethod;

namespace MSTestAdapter.PlatformServices.UnitTests.Execution;

public class ConsoleRouterTests : TestContainer
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

    // Generous bound that is only reached when a lock-ordering regression makes the scenario deadlock.
    private static readonly TimeSpan DeadlockDetectionTimeout = TimeSpan.FromSeconds(30);

    private readonly Mock<ITestMethod> _testMethod = new();

    private TestContextImplementation CreateTestContext()
        => new(_testMethod.Object, null, new Dictionary<string, object?>(), null, null);

    private static Func<TestOutputCaptureMode> Mode(TestOutputCaptureMode mode) => () => mode;

    public void ConsoleOutRouter_InLiveMode_WritesToBothTestContextAndOriginalConsole()
    {
        var original = new StringWriter();
        TestContextImplementation testContext = CreateTestContext();
        var router = new ConsoleOutRouter(original, Mode(TestOutputCaptureMode.Live));

        using (TestContextImplementation.SetCurrentTestContext(testContext))
        {
            router.Write("hello");
            router.Write(' ');
            router.Write("world".ToCharArray(), 0, 5);
        }

        // Captured into the test result and echoed live to the original console.
        testContext.GetAndClearOutput().Should().Be("hello world");
        original.ToString().Should().Be("hello world");
    }

    public void ConsoleOutRouter_InResultMode_WritesOnlyToTestContext()
    {
        var original = new StringWriter();
        TestContextImplementation testContext = CreateTestContext();
        var router = new ConsoleOutRouter(original, Mode(TestOutputCaptureMode.Result));

        using (TestContextImplementation.SetCurrentTestContext(testContext))
        {
            router.Write("hello");
        }

        testContext.GetAndClearOutput().Should().Be("hello");
        original.ToString().Should().BeEmpty();
    }

    public void ConsoleOutRouter_InNoneMode_PassesThroughWithoutCapturing()
    {
        var original = new StringWriter();
        TestContextImplementation testContext = CreateTestContext();
        var router = new ConsoleOutRouter(original, Mode(TestOutputCaptureMode.None));

        using (TestContextImplementation.SetCurrentTestContext(testContext))
        {
            router.Write("hello");
        }

        // None does not capture even when a test is running; output flows straight to the console.
        testContext.GetAndClearOutput().Should().BeNull();
        original.ToString().Should().Be("hello");
    }

    public void ConsoleErrorRouter_InLiveMode_WritesToBothTestContextAndOriginalConsole()
    {
        var original = new StringWriter();
        TestContextImplementation testContext = CreateTestContext();
        var router = new ConsoleErrorRouter(original, Mode(TestOutputCaptureMode.Live));

        using (TestContextImplementation.SetCurrentTestContext(testContext))
        {
            router.Write("boom");
        }

        testContext.GetAndClearError().Should().Be("boom");
        original.ToString().Should().Be("boom");
    }

    public void ConsoleRouter_WithoutTestContext_WritesToOriginalConsoleOnly()
    {
        var original = new StringWriter();
        TestContextImplementation testContext = CreateTestContext();
        var router = new ConsoleOutRouter(original, Mode(TestOutputCaptureMode.Live));

        // No current test context -> passthrough to the original console, nothing captured.
        router.Write("outside");

        original.ToString().Should().Be("outside");
        testContext.GetAndClearOutput().Should().BeNull();
    }

    public void ConsoleOutRouter_HonorsModeChangeBetweenWrites()
    {
        var original = new StringWriter();
        TestContextImplementation testContext = CreateTestContext();
        TestOutputCaptureMode mode = TestOutputCaptureMode.Result;
        var router = new ConsoleOutRouter(original, () => mode);

        using (TestContextImplementation.SetCurrentTestContext(testContext))
        {
            router.Write("a");
            mode = TestOutputCaptureMode.Live;
            router.Write("b");
        }

        // Both writes are captured; only the second (Live) is echoed live.
        testContext.GetAndClearOutput().Should().Be("ab");
        original.ToString().Should().Be("b");
    }

    public void ConsoleRouter_WhenOriginalConsoleHolderWaitsForCurrentConsole_DoesNotDeadlock()
    {
        // Models the console objects after Console.SetOut(router): the original Console.Out is a synchronized writer
        // captured by user code, and the current Console.Out is the synchronized wrapper around the router.
        var originalOutput = new StringWriter();
        var originalConsole = TextWriter.Synchronized(originalOutput);
        using var routerEntered = new ManualResetEventSlim();
        var router = new ConsoleOutRouter(
            originalConsole,
            () =>
            {
                routerEntered.Set();
                return TestOutputCaptureMode.None;
            },
            deferWritesWhenOriginalConsoleIsBusy: true,
            ConsoleRouter.DefaultMaxPendingWriteLength);
        var currentConsole = TextWriter.Synchronized(router);

        Task currentConsoleWrite;
        bool currentConsoleAcquired;

        // This thread writes through the original writer. On Unix, the runtime's console stream then locks the current
        // Console.Out while the original writer's lock is still held; this models that lock order explicitly.
        lock (originalConsole)
        {
            // Models a logger writing through the current Console.Out, which holds its lock while routing.
            currentConsoleWrite = Task.Factory.StartNew(
                () => currentConsole.Write("from current 1;"),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);

            routerEntered.Wait(DeadlockDetectionTimeout).Should().BeTrue("the write should reach the router");

            // Without the fix, the router waits for the original writer while holding the current console's lock, so
            // this only returns, unsuccessfully, after the timeout.
            currentConsoleAcquired = Monitor.TryEnter(currentConsole, DeadlockDetectionTimeout);
            if (currentConsoleAcquired)
            {
                try
                {
                    originalConsole.Write("from original;");

                    // This thread can reenter the original writer's lock, so only the pending queue keeps this write
                    // behind the one deferred by the other thread.
                    currentConsole.Write("from current 2;");
                }
                finally
                {
                    Monitor.Exit(currentConsole);
                }
            }
        }

        currentConsoleAcquired.Should().BeTrue("the router must not block on the original console while the current console's lock is held");
        currentConsoleWrite.Wait(DeadlockDetectionTimeout).Should().BeTrue("writes through the current console should complete");

        // The writes made while the original console was busy are forwarded afterwards, in order.
        router.WaitForPendingWrites(DeadlockDetectionTimeout).Should().BeTrue();
        originalOutput.ToString().Should().Be("from original;from current 1;from current 2;");
    }

    public void ConsoleRouter_WhenOriginalConsoleIsBusy_ForwardsEachCallWithItsOverload()
    {
        var recorder = new RecordingWriter();
        var originalConsole = TextWriter.Synchronized(recorder);
        ConsoleOutRouter router = CreateDeferringRouter(originalConsole);
        char[] buffer = "xdex".ToCharArray();

        WriteWhileOriginalConsoleIsBusy(originalConsole, () =>
        {
            router.Write('a');
            router.Write("bc");
            router.Write("bc");
            router.Write(buffer, 1, 2);

            // The caller may reuse its buffer once the write returns.
            buffer[1] = 'z';
            router.Write((string?)null);
        });

        router.WaitForPendingWrites(DeadlockDetectionTimeout).Should().BeTrue();
        recorder.Calls.Should().Equal(
            "Write(char 'a')",
            "Write(string \"bc\")",
            "Write(string \"bc\")",
            "Write(char[] \"de\")",
            "Write(string null)");
    }

    public void ConsoleRouter_WhenOriginalConsoleIsBusy_RejectsInvalidBufferArguments()
    {
        var originalOutput = new StringWriter();
        var originalConsole = TextWriter.Synchronized(originalOutput);
        ConsoleOutRouter router = CreateDeferringRouter(originalConsole);

        WriteWhileOriginalConsoleIsBusy(originalConsole, () =>
        {
            router.Invoking(r => r.Write(null!, 0, 0)).Should().ThrowExactly<ArgumentNullException>().WithParameterName("buffer");
            router.Invoking(r => r.Write(new char[1], -1, 0)).Should().ThrowExactly<ArgumentOutOfRangeException>().WithParameterName("index");
            router.Invoking(r => r.Write(new char[1], 0, -1)).Should().ThrowExactly<ArgumentOutOfRangeException>().WithParameterName("count");
            router.Invoking(r => r.Write(new char[1], 1, 1)).Should().ThrowExactly<ArgumentException>();
        });

        router.WaitForPendingWrites(DeadlockDetectionTimeout).Should().BeTrue();
        originalOutput.ToString().Should().BeEmpty();
    }

    public void ConsoleRouter_WhenPendingOutputExceedsLimit_DiscardsAndReportsOverflowInOrder()
    {
        var originalOutput = new StringWriter();
        var originalConsole = TextWriter.Synchronized(originalOutput);
        ConsoleOutRouter router = CreateDeferringRouter(originalConsole, maxPendingWriteLength: 4);

        WriteWhileOriginalConsoleIsBusy(originalConsole, () =>
        {
            router.Write("ab");
            router.Write("cd");
            router.Write("ef");
            router.Write('g');
        });

        router.WaitForPendingWrites(DeadlockDetectionTimeout).Should().BeTrue();

        // Once drained, the full limit is available again: the forwarded notice must not leave extra room behind.
        WriteWhileOriginalConsoleIsBusy(originalConsole, () =>
        {
            router.Write("ijkl".ToCharArray(), 0, 4);
            router.Write('m');
        });

        router.WaitForPendingWrites(DeadlockDetectionTimeout).Should().BeTrue();

        // Once forwarded, the limit no longer applies.
        router.Write("h");

        string firstNotice = string.Format(CultureInfo.CurrentCulture, Resource.ConsoleRouterOutputDiscarded, 3);
        string secondNotice = string.Format(CultureInfo.CurrentCulture, Resource.ConsoleRouterOutputDiscarded, 1);
        string expected = $"""
            abcd
            {firstNotice}
            ijkl
            {secondNotice}
            h
            """;
        originalOutput.ToString().Replace("\r\n", "\n").Should().Be(expected.Replace("\r\n", "\n"));
    }

#if NET
    public void ConsoleRouter_WhenPendingOutputIsFull_DiscardsBufferSliceWithoutCopyingIt()
    {
        var originalOutput = new StringWriter();
        var originalConsole = TextWriter.Synchronized(originalOutput);
        ConsoleOutRouter router = CreateDeferringRouter(originalConsole, maxPendingWriteLength: 4);
        char[] largeBuffer = new char[100_000];
        long allocatedBytes = 0;

        WriteWhileOriginalConsoleIsBusy(originalConsole, () =>
        {
            router.Write("abcd");

            long before = GC.GetAllocatedBytesForCurrentThread();
            router.Write(largeBuffer, 0, largeBuffer.Length);
            allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        });

        // A copy of the slice would allocate about 200 KB.
        allocatedBytes.Should().BeLessThan(16 * 1024);
        router.WaitForPendingWrites(DeadlockDetectionTimeout).Should().BeTrue();
        string notice = string.Format(CultureInfo.CurrentCulture, Resource.ConsoleRouterOutputDiscarded, largeBuffer.Length);
        originalOutput.ToString().Should().Be("abcd" + Environment.NewLine + notice + Environment.NewLine);
    }
#endif

    public void ConsoleRouter_WhenDiscardedOutputExceedsInt32Range_ReportsExactTotal()
    {
        var originalOutput = new StringWriter();
        var originalConsole = TextWriter.Synchronized(originalOutput);
        ConsoleOutRouter router = CreateDeferringRouter(originalConsole, maxPendingWriteLength: 4);
        string largeWrite = new('x', 1024 * 1024);
        const int RejectedWrites = 2048;

        WriteWhileOriginalConsoleIsBusy(originalConsole, () =>
        {
            router.Write("abcd");
            for (int i = 0; i < RejectedWrites; i++)
            {
                router.Write(largeWrite);
            }
        });

        router.WaitForPendingWrites(DeadlockDetectionTimeout).Should().BeTrue();

        // 2,048 rejected writes of 1,048,576 characters total 2,147,483,648, one more than int.MaxValue.
        long discarded = (long)RejectedWrites * largeWrite.Length;
        string notice = string.Format(CultureInfo.CurrentCulture, Resource.ConsoleRouterOutputDiscarded, discarded);
        originalOutput.ToString().Should().Be("abcd" + Environment.NewLine + notice + Environment.NewLine);
    }

    public void ConsoleRouter_WhenPendingOutputIsAtLimit_DropsEmptyWritesWithoutNotice()
    {
        var originalOutput = new StringWriter();
        var originalConsole = TextWriter.Synchronized(originalOutput);
        ConsoleOutRouter router = CreateDeferringRouter(originalConsole, maxPendingWriteLength: 2);

        WriteWhileOriginalConsoleIsBusy(originalConsole, () =>
        {
            router.Write("ab");
            router.Write(string.Empty);
        });

        router.WaitForPendingWrites(DeadlockDetectionTimeout).Should().BeTrue();
        originalOutput.ToString().Should().Be("ab");
    }

    public void ConsoleRouter_WhenOriginalConsoleIsBusyAndFlowIsSuppressed_ForwardsWrite()
    {
        var originalOutput = new StringWriter();
        var originalConsole = TextWriter.Synchronized(originalOutput);
        ConsoleOutRouter router = CreateDeferringRouter(originalConsole);

        WriteWhileOriginalConsoleIsBusy(originalConsole, () =>
        {
            using (ExecutionContext.SuppressFlow())
            {
                router.Write("while suppressed");
            }
        });

        router.WaitForPendingWrites(DeadlockDetectionTimeout).Should().BeTrue();
        originalOutput.ToString().Should().Be("while suppressed");
    }

    public void ConsoleRouter_WaitForPendingWrites_IsBoundedWhileOriginalConsoleIsBusy()
    {
        var originalOutput = new StringWriter();
        var originalConsole = TextWriter.Synchronized(originalOutput);
        ConsoleOutRouter router = CreateDeferringRouter(originalConsole);

        lock (originalConsole)
        {
            WriteWhileOriginalConsoleIsBusy(originalConsole, () => router.Write("pending"));
            router.WaitForPendingWrites(TimeSpan.FromMilliseconds(100)).Should().BeFalse("the original console is still busy");
        }

        router.WaitForPendingWrites(DeadlockDetectionTimeout).Should().BeTrue();
        originalOutput.ToString().Should().Be("pending");
    }

    public void TraceTextWriter_InLiveMode_WritesToBothTestContextAndConsole()
    {
        var console = new StringWriter();
        TestContextImplementation testContext = CreateTestContext();
        var writer = new TraceTextWriter(console, Mode(TestOutputCaptureMode.Live));

        using (TestContextImplementation.SetCurrentTestContext(testContext))
        {
            writer.Write("trace-line");
        }

        testContext.GetAndClearTrace().Should().Be("trace-line");
        console.ToString().Should().Be("trace-line");
    }

    public void TraceTextWriter_InResultMode_CapturesWithoutEcho()
    {
        var console = new StringWriter();
        TestContextImplementation testContext = CreateTestContext();
        var writer = new TraceTextWriter(console, Mode(TestOutputCaptureMode.Result));

        using (TestContextImplementation.SetCurrentTestContext(testContext))
        {
            writer.Write("trace-line");
        }

        testContext.GetAndClearTrace().Should().Be("trace-line");
        console.ToString().Should().BeEmpty();
    }

    public void TraceTextWriter_InNoneMode_DoesNotCapture()
    {
        var console = new StringWriter();
        TestContextImplementation testContext = CreateTestContext();
        var writer = new TraceTextWriter(console, Mode(TestOutputCaptureMode.None));

        using (TestContextImplementation.SetCurrentTestContext(testContext))
        {
            writer.Write("trace-line");
        }

        // None leaves trace to the default listeners; our writer neither captures nor echoes.
        testContext.GetAndClearTrace().Should().BeNull();
        console.ToString().Should().BeEmpty();
    }

    public void LiveOutputWriterScope_RestoresPreviousWriter()
    {
        var firstWriter = new StringWriter();
        var secondWriter = new StringWriter();
        MSTestSettings.PopulateSettings(
            """
            <RunSettings>
              <MSTestV2>
                <CaptureTraceOutput>Live</CaptureTraceOutput>
              </MSTestV2>
            </RunSettings>
            """,
            null,
            null);

        try
        {
            using (TestContextImplementation.SetLiveOutputWriterForTesting(firstWriter))
            {
                TestContextImplementation firstContext = CreateTestContext();
                using (TestContextImplementation.SetCurrentTestContext(firstContext))
                {
                    firstContext.WriteLine("first");
                }

                using (TestContextImplementation.SetLiveOutputWriterForTesting(secondWriter))
                {
                    TestContextImplementation secondContext = CreateTestContext();
                    using (TestContextImplementation.SetCurrentTestContext(secondContext))
                    {
                        secondContext.WriteLine("second");
                    }
                }

                TestContextImplementation restoredContext = CreateTestContext();
                using (TestContextImplementation.SetCurrentTestContext(restoredContext))
                {
                    restoredContext.WriteLine("restored");
                }
            }

            firstWriter.ToString().Should().Contain("first").And.Contain("restored").And.NotContain("second");
            secondWriter.ToString().Should().Contain("second").And.NotContain("restored");
        }
        finally
        {
            MSTestSettings.Reset();
        }
    }

    public async Task LiveOutput_ConcurrentTestContextAndConsoleWrites_DoNotInvertConsoleWriterLocks()
    {
        TextWriter previousConsoleOut = Console.Out;

        MSTestSettings.PopulateSettings(
            """
            <RunSettings>
              <MSTestV2>
                <CaptureTraceOutput>Live</CaptureTraceOutput>
              </MSTestV2>
            </RunSettings>
            """,
            null,
            null);

        try
        {
            var capturedWriter = new LockCycleTextWriter();
            LockCycleResult capturedWriterResult = await RunLockCycleScenarioAsync(
                capturedWriter,
                capturedWriter,
                testContext => testContext.WriteLine("test-context"));
            capturedWriterResult.LockInversionObserved.Should().BeTrue(
                "the controlled writer should reproduce the captured/current console lock inversion");

            capturedWriter = new LockCycleTextWriter();
            var standardOutput = new ReentrantConsoleStream();
            TextWriter liveOutputWriter = UnitTestRunner.CreateLiveOutputWriter(
                standardOutput,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            LockCycleResult dedicatedWriterResult = await RunLockCycleScenarioAsync(
                capturedWriter,
                liveOutputWriter,
                testContext => testContext.WriteLine("test-context"));

            dedicatedWriterResult.LockInversionObserved.Should().BeFalse(
                "TestContext live output must not hold the captured console writer while the standard output stream consults Console.Out");
            dedicatedWriterResult.TestContextMessages.Should().Contain("test-context");
            dedicatedWriterResult.TestContextOutput.Should().Contain("console-logger");
            capturedWriter.Output.Should().Contain("console-logger").And.Contain("standard-output-write");
            standardOutput.Output.Should().NotStartWith("\uFEFF").And.Contain("test-context");
        }
        finally
        {
            Console.SetOut(previousConsoleOut);
            MSTestSettings.Reset();
        }
    }

    public async Task LiveTrace_ConcurrentTraceAndConsoleWrites_DoNotInvertConsoleWriterLocks()
    {
        TextWriter previousConsoleOut = Console.Out;
        MSTestSettings.PopulateSettings(
            """
            <RunSettings>
              <MSTestV2>
                <CaptureTraceOutput>Live</CaptureTraceOutput>
              </MSTestV2>
            </RunSettings>
            """,
            null,
            null);

        try
        {
            var capturedWriter = new LockCycleTextWriter(reenterCurrentConsoleOnFirstWrite: true);
            var capturedTraceWriter = new TraceTextWriter(capturedWriter, Mode(TestOutputCaptureMode.Live));
            LockCycleResult capturedWriterResult = await RunLockCycleScenarioAsync(
                capturedWriter,
                capturedWriter,
                _ => capturedTraceWriter.Write("trace"));
            capturedWriterResult.LockInversionObserved.Should().BeTrue(
                "the controlled writer should reproduce the trace/current console lock inversion");

            capturedWriter = new LockCycleTextWriter();
            var standardOutput = new ReentrantConsoleStream();
            TextWriter liveOutputWriter = UnitTestRunner.CreateLiveOutputWriter(
                standardOutput,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            var dedicatedTraceWriter = new TraceTextWriter(liveOutputWriter, Mode(TestOutputCaptureMode.Live));

            LockCycleResult dedicatedWriterResult = await RunLockCycleScenarioAsync(
                capturedWriter,
                liveOutputWriter,
                _ => dedicatedTraceWriter.Write("trace"));

            dedicatedWriterResult.LockInversionObserved.Should().BeFalse(
                "trace live output must not hold the captured console writer while the standard output stream consults Console.Out");
            dedicatedWriterResult.TraceOutput.Should().Contain("trace");
            capturedWriter.Output.Should().Contain("console-logger").And.Contain("standard-output-write");
            standardOutput.Output.Should().NotStartWith("\uFEFF").And.Contain("trace");
        }
        finally
        {
            Console.SetOut(previousConsoleOut);
            MSTestSettings.Reset();
        }
    }

    private async Task<LockCycleResult> RunLockCycleScenarioAsync(
        LockCycleTextWriter capturedWriter,
        TextWriter liveOutputWriter,
        Action<TestContextImplementation> liveWrite)
    {
        using IDisposable liveOutputWriterScope = TestContextImplementation.SetLiveOutputWriterForTesting(liveOutputWriter);
        TestContextImplementation testContext = CreateTestContext();
        Console.SetOut(new ConsoleOutRouter(capturedWriter, capturedWriter.EnterCurrentWriter));

        try
        {
            using (TestContextImplementation.SetCurrentTestContext(testContext))
            {
                var liveOutputWrite = Task.Run(() => liveWrite(testContext));

                var firstWriterTimeout = Task.Delay(WaitTimeout);
                Task firstWriterEntered = await Task.WhenAny(
                    capturedWriter.CapturedWriterEntered,
                    capturedWriter.CurrentWriterEntered,
                    firstWriterTimeout);
                firstWriterEntered.Should().NotBeSameAs(
                    firstWriterTimeout,
                    "one output path should enter a console writer before the timeout");

                var consoleLoggerWrite = Task.Run(() => Console.Write("console-logger"));
                capturedWriter.ReleaseCurrentWriter();

                var allWrites = Task.WhenAll(liveOutputWrite, consoleLoggerWrite);
                Task completedTask = await Task.WhenAny(allWrites, Task.Delay(WaitTimeout));
                completedTask.Should().BeSameAs(allWrites, "both controlled output paths should complete");
                await allWrites;
            }

            return new(
                capturedWriter.LockInversionObserved,
                testContext.GetDiagnosticMessages(),
                testContext.GetAndClearOutput(),
                testContext.GetAndClearTrace());
        }
        finally
        {
            capturedWriter.ReleaseAll();
        }
    }

    private sealed record LockCycleResult(
        bool LockInversionObserved,
        string? TestContextMessages,
        string? TestContextOutput,
        string? TraceOutput);

    private sealed class LockCycleTextWriter : TextWriter
    {
        private readonly bool _reenterCurrentConsoleOnFirstWrite;
        private readonly object _capturedWriterLock = new();
        private readonly StringBuilder _output = new();
        private readonly TaskCompletionSource<object?> _capturedWriterEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<object?> _currentWriterEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<object?> _releaseCurrentWriter = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _capturedWriterOwnerThreadId;
        private int _currentWriterEntryCount;
        private int _lockInversionObserved;
        private int _writeReentryStarted;

        internal LockCycleTextWriter(bool reenterCurrentConsoleOnFirstWrite = false)
            => _reenterCurrentConsoleOnFirstWrite = reenterCurrentConsoleOnFirstWrite;

        public override Encoding Encoding => Encoding.UTF8;

        internal Task CapturedWriterEntered => _capturedWriterEntered.Task;

        internal Task CurrentWriterEntered => _currentWriterEntered.Task;

        internal bool LockInversionObserved => Volatile.Read(ref _lockInversionObserved) == 1;

        internal string Output
        {
            get
            {
                lock (_capturedWriterLock)
                {
                    return _output.ToString();
                }
            }
        }

        internal TestOutputCaptureMode EnterCurrentWriter()
        {
            if (Interlocked.Increment(ref _currentWriterEntryCount) == 1)
            {
                _currentWriterEntered.TrySetResult(null);
                _releaseCurrentWriter.Task.GetAwaiter().GetResult();
            }

            return TestOutputCaptureMode.Live;
        }

        internal void ReleaseCurrentWriter()
            => _releaseCurrentWriter.TrySetResult(null);

        internal void ReleaseAll()
        {
            _currentWriterEntered.TrySetResult(null);
            _releaseCurrentWriter.TrySetResult(null);
        }

        public override void Write(string? value)
        {
            if (_reenterCurrentConsoleOnFirstWrite
                && Interlocked.CompareExchange(ref _writeReentryStarted, 1, 0) == 0)
            {
                lock (_capturedWriterLock)
                {
                    Volatile.Write(ref _capturedWriterOwnerThreadId, Environment.CurrentManagedThreadId);
                    try
                    {
                        _capturedWriterEntered.TrySetResult(null);
                        _currentWriterEntered.Task.GetAwaiter().GetResult();
                        Console.Write("stream-writer-reentry");
                        _output.Append(value);
                    }
                    finally
                    {
                        Volatile.Write(ref _capturedWriterOwnerThreadId, 0);
                    }
                }

                return;
            }

            if (!Monitor.TryEnter(_capturedWriterLock))
            {
                if (Volatile.Read(ref _capturedWriterOwnerThreadId) != 0)
                {
                    Volatile.Write(ref _lockInversionObserved, 1);
                    return;
                }

                lock (_capturedWriterLock)
                {
                    _output.Append(value);
                }

                return;
            }

            try
            {
                _output.Append(value);
            }
            finally
            {
                Monitor.Exit(_capturedWriterLock);
            }
        }

        public override void WriteLine(string? value)
        {
            lock (_capturedWriterLock)
            {
                Volatile.Write(ref _capturedWriterOwnerThreadId, Environment.CurrentManagedThreadId);
                try
                {
                    _capturedWriterEntered.TrySetResult(null);
                    _currentWriterEntered.Task.GetAwaiter().GetResult();

                    // Models the Unix StreamWriter/ConsolePal path consulting the current Console.Out
                    // while the originally captured synchronized writer is still held.
                    Console.Write("stream-writer-reentry");
                    _output.AppendLine(value);
                }
                finally
                {
                    Volatile.Write(ref _capturedWriterOwnerThreadId, 0);
                }
            }
        }
    }

    private sealed class ReentrantConsoleStream : Stream
    {
        private readonly MemoryStream _output = new();

        internal string Output
        {
            get
            {
                lock (_output)
                {
                    return Encoding.UTF8.GetString(_output.ToArray());
                }
            }
        }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set
            {
                _ = value;
                throw new NotSupportedException();
            }
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin)
            => throw new NotSupportedException();

        public override void SetLength(long value)
            => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            // Models ConsolePal.WriteFromConsoleStream consulting the current Console.Out.
            Console.Write("standard-output-write");

            lock (_output)
            {
                _output.Write(buffer, offset, count);
            }
        }
    }

    public void ErrorRouterModeChangesApplyToCharsAndBufferSlices()
    {
        var original = new StringWriter();
        TestContextImplementation context = CreateTestContext();
        TestOutputCaptureMode mode = TestOutputCaptureMode.Result;
        var router = new ConsoleErrorRouter(original, () => mode);

        using (TestContextImplementation.SetCurrentTestContext(context))
        {
            router.Write('a');
            router.Write("_bc_".ToCharArray(), 1, 2);
            mode = TestOutputCaptureMode.Live;
            router.Write('d');
            router.Write("_ef_".ToCharArray(), 1, 2);
            mode = TestOutputCaptureMode.None;
            router.Write('g');
            router.Write("_hi_".ToCharArray(), 1, 2);
        }

        context.GetAndClearError().Should().Be("abcdef");
        context.GetAndClearOutput().Should().BeNull();
        original.ToString().Should().Be("defghi");
    }

    public void NoContextCharAndBufferWritesPassThroughWithoutCapturing()
    {
        var original = new StringWriter();
        var router = new ConsoleErrorRouter(original, Mode(TestOutputCaptureMode.Result));

        using (TestContextImplementation.SetCurrentTestContext(null))
        {
            router.Write('a');
            router.Write("_bc_".ToCharArray(), 1, 2);
        }

        original.ToString().Should().Be("abc");
        router.Encoding.Should().BeSameAs(Encoding.UTF8);
    }

    public void TraceCharWritesHonorModeChangesAndIgnoreNoContext()
    {
        var original = new StringWriter();
        TestContextImplementation context = CreateTestContext();
        TestOutputCaptureMode mode = TestOutputCaptureMode.Result;
        var writer = new TraceTextWriter(original, () => mode);
        using (TestContextImplementation.SetCurrentTestContext(null))
        {
            writer.Write('x');
        }

        using (TestContextImplementation.SetCurrentTestContext(context))
        {
            writer.Write('a');
            mode = TestOutputCaptureMode.Live;
            writer.Write('b');
            mode = TestOutputCaptureMode.None;
            writer.Write('c');
        }

        context.GetAndClearTrace().Should().Be("ab");
        original.ToString().Should().Be("b");
        writer.Encoding.Should().BeSameAs(Encoding.UTF8);
    }

    private static ConsoleOutRouter CreateDeferringRouter(TextWriter originalConsole, int maxPendingWriteLength = ConsoleRouter.DefaultMaxPendingWriteLength)
        => new(originalConsole, Mode(TestOutputCaptureMode.None), deferWritesWhenOriginalConsoleIsBusy: true, maxPendingWriteLength);

    // Runs the writes on another thread while this thread holds the original console's lock, as a thread writing
    // through the original console would.
    private static void WriteWhileOriginalConsoleIsBusy(TextWriter originalConsole, Action writes)
    {
        lock (originalConsole)
        {
            Task.Factory.StartNew(writes, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)
                .Wait(DeadlockDetectionTimeout).Should().BeTrue("writes must not wait for the busy original console");
        }
    }

    private sealed class RecordingWriter : TextWriter
    {
        public List<string> Calls { get; } = [];

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value) => Calls.Add($"Write(char '{value}')");

        public override void Write(string? value) => Calls.Add(value is null ? "Write(string null)" : $"Write(string \"{value}\")");

        public override void Write(char[] buffer, int index, int count) => Calls.Add($"Write(char[] \"{new string(buffer, index, count)}\")");
    }
}
