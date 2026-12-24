// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Resources;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.Execution;

public sealed class ConsoleRouterMutationBoundaryTests : TestContainer
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);

    private static Func<TestOutputCaptureMode> Mode(TestOutputCaptureMode mode) => () => mode;

    public void DefaultRouter_DefersWritesWhenTheOriginalConsoleIsBusyOnNonWindows()
    {
        StringWriter output = new();
        var originalConsole = TextWriter.Synchronized(output);
        ConsoleOutRouter router = new(originalConsole, Mode(TestOutputCaptureMode.None));

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            router.Write("direct");
            output.ToString().Should().Be("direct");
            return;
        }

        WriteWhileOriginalConsoleIsBusy(originalConsole, () => router.Write("deferred"));

        router.WaitForPendingWrites(WaitTimeout).Should().BeTrue();
        output.ToString().Should().Be("deferred");
    }

    public void DeferredBufferValidation_UsesTheRouterArgumentErrorForAnInvalidSlice()
    {
        var originalConsole = TextWriter.Synchronized(new StringWriter());
        ConsoleOutRouter router = CreateDeferringRouter(originalConsole);

        WriteWhileOriginalConsoleIsBusy(
            originalConsole,
            () => router.Invoking(r => r.Write(['x'], 1, 1))
                .Should()
                .ThrowExactly<ArgumentException>()
                .WithMessage(Resource.ConsoleRouterInvalidBufferSlice));

        router.WaitForPendingWrites(WaitTimeout).Should().BeTrue();
    }

    public void DeferredBufferWrite_AcceptsAnEmptySliceWithoutOutput()
    {
        StringWriter output = new();
        var originalConsole = TextWriter.Synchronized(output);
        ConsoleOutRouter router = CreateDeferringRouter(originalConsole);

        WriteWhileOriginalConsoleIsBusy(originalConsole, () => router.Write([], 0, 0));

        router.WaitForPendingWrites(WaitTimeout).Should().BeTrue();
        output.ToString().Should().BeEmpty();
    }

    public void DeferredWrite_UsesTheNamedBackgroundForwarderThread()
    {
        ThreadRecordingWriter writer = new();
        var originalConsole = TextWriter.Synchronized(writer);
        ConsoleOutRouter router = CreateDeferringRouter(originalConsole);

        WriteWhileOriginalConsoleIsBusy(originalConsole, () => router.Write("queued"));

        router.WaitForPendingWrites(WaitTimeout).Should().BeTrue();
        writer.Value.Should().Be("queued");
        writer.IsBackground.Should().BeTrue();
        writer.ThreadName.Should().Be("MSTest console output forwarder");
    }

    public void SynchronousWrite_ReleasesTheOriginalConsoleLock()
    {
        var originalConsole = TextWriter.Synchronized(new StringWriter());
        ConsoleOutRouter router = CreateDeferringRouter(originalConsole);
        using ManualResetEventSlim firstWriteCompleted = new();
        using ManualResetEventSlim releaseFirstWriter = new();
        Thread firstWriter = new(() =>
        {
            router.Write("first");
            firstWriteCompleted.Set();
            releaseFirstWriter.Wait();
        })
        {
            IsBackground = true,
        };

        Task? secondWrite = null;
        bool secondWriteObserved = false;
        firstWriter.Start();
        try
        {
            firstWriteCompleted.Wait(WaitTimeout).Should().BeTrue();

            secondWrite = Task.Factory.StartNew(
                () => originalConsole.Write("second"),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);

            bool lockWasReleased = secondWrite.Wait(WaitTimeout);
            releaseFirstWriter.Set();
            firstWriter.Join(WaitTimeout).Should().BeTrue();
            secondWrite.Wait(WaitTimeout).Should().BeTrue();
            secondWriteObserved = true;
            secondWrite.GetAwaiter().GetResult();

            lockWasReleased.Should().BeTrue("the router must release its monitor before returning");
        }
        finally
        {
            releaseFirstWriter.Set();
            firstWriter.Join(WaitTimeout).Should().BeTrue();
            if (secondWrite is not null && !secondWriteObserved)
            {
                secondWrite.Wait(WaitTimeout).Should().BeTrue();
                secondWrite.GetAwaiter().GetResult();
            }
        }
    }

    public void NonDeferringRouter_DoesNotDeferWhenOriginalConsoleIsBusy()
    {
        ThreadRecordingWriter writer = new();
        var originalConsole = TextWriter.Synchronized(writer);
        ConsoleOutRouter router = new(originalConsole, Mode(TestOutputCaptureMode.None), deferWritesWhenOriginalConsoleIsBusy: false, ConsoleRouter.DefaultMaxPendingWriteLength);
        Task? writeTask = null;
        Thread? callerThread = null;

        try
        {
            lock (originalConsole)
            {
                writeTask = Task.Factory.StartNew(
                    () =>
                    {
                        callerThread = Thread.CurrentThread;
                        router.Write("synchronous");
                    },
                    CancellationToken.None,
                    TaskCreationOptions.LongRunning,
                    TaskScheduler.Default);

                SpinWait.SpinUntil(
                    () => writeTask.IsCompleted || (callerThread is not null && (callerThread.ThreadState & System.Threading.ThreadState.WaitSleepJoin) != 0),
                    WaitTimeout).Should().BeTrue();
                writeTask.IsCompleted.Should().BeFalse("the non-deferring router should wait on the original console");
            }

            writeTask.Wait(WaitTimeout).Should().BeTrue();
            writeTask.GetAwaiter().GetResult();
            writer.Value.Should().Be("synchronous");
            writer.WritingThread.Should().BeSameAs(callerThread);
        }
        finally
        {
            if (writeTask is not null)
            {
                writeTask.Wait(WaitTimeout).Should().BeTrue();
                writeTask.GetAwaiter().GetResult();
            }

            router.WaitForPendingWrites(WaitTimeout).Should().BeTrue();
            writer.ForwarderThread?.Join(WaitTimeout).Should().BeTrue();
        }
    }

    public void DiscardedBytesAreAggregatedWhileAnEarlierWriteIsBlocked()
    {
        using ManualResetEventSlim writeStarted = new();
        using ManualResetEventSlim releaseWrite = new();
        BlockingFirstWriteWriter writer = new(writeStarted, releaseWrite);
        var originalConsole = TextWriter.Synchronized(writer);
        ConsoleOutRouter router = CreateDeferringRouter(originalConsole, maxPendingWriteLength: 4);

        try
        {
            WriteWhileOriginalConsoleIsBusy(originalConsole, () =>
            {
                router.Write("abcd");
                router.Write("12345");
            });

            writeStarted.Wait(WaitTimeout).Should().BeTrue();
            router.Write("67890");
        }
        finally
        {
            releaseWrite.Set();
            router.WaitForPendingWrites(WaitTimeout).Should().BeTrue();
            writer.ForwarderThread?.Join(WaitTimeout).Should().BeTrue();
        }

        string notice = Environment.NewLine + string.Format(CultureInfo.CurrentCulture, Resource.ConsoleRouterOutputDiscarded, 10) + Environment.NewLine;
        writer.Value.Should().Be("abcd" + notice);
        writer.WriteWaitTimedOut.Should().BeFalse();
    }

    public void ForwarderStartFailure_IsPropagatedAndAllowsAnotherForwarder()
    {
        InvalidOperationException expectedException = new("The forwarder could not start.");
        int startCount = 0;
        Thread? forwarder = null;
        Action<ThreadStart> startForwarder = start =>
        {
            if (Interlocked.Increment(ref startCount) == 1)
            {
                throw expectedException;
            }

            forwarder = new Thread(start)
            {
                IsBackground = true,
                Name = "MSTest console output forwarder",
            };
            forwarder.Start();
        };
        StringWriter output = new();
        var originalConsole = TextWriter.Synchronized(output);
        ConsoleOutRouter router = new(
            originalConsole,
            Mode(TestOutputCaptureMode.None),
            deferWritesWhenOriginalConsoleIsBusy: true,
            ConsoleRouter.DefaultMaxPendingWriteLength,
            startForwarder);
        Exception? observedException = null;

        WriteWhileOriginalConsoleIsBusy(originalConsole, () =>
        {
            try
            {
                router.Write("first");
            }
            catch (Exception exception)
            {
                observedException = exception;
            }
        });

        try
        {
            observedException.Should().BeSameAs(expectedException);
            router.Write("second");
            router.WaitForPendingWrites(WaitTimeout).Should().BeTrue();
            output.ToString().Should().Be("firstsecond");
        }
        finally
        {
            router.WaitForPendingWrites(WaitTimeout).Should().BeTrue();
            forwarder?.Join(WaitTimeout).Should().BeTrue();
        }
    }

    private static ConsoleOutRouter CreateDeferringRouter(TextWriter originalConsole)
        => new(originalConsole, Mode(TestOutputCaptureMode.None), deferWritesWhenOriginalConsoleIsBusy: true, ConsoleRouter.DefaultMaxPendingWriteLength);

    private static ConsoleOutRouter CreateDeferringRouter(TextWriter originalConsole, int maxPendingWriteLength)
        => new(originalConsole, Mode(TestOutputCaptureMode.None), deferWritesWhenOriginalConsoleIsBusy: true, maxPendingWriteLength);

    private static void WriteWhileOriginalConsoleIsBusy(TextWriter originalConsole, Action write)
    {
        Task? task = null;
        bool taskObserved = false;
        try
        {
            lock (originalConsole)
            {
                task = Task.Factory.StartNew(write, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                task.Wait(WaitTimeout).Should().BeTrue("a deferred write must not wait for the busy original console");
                taskObserved = true;
                task.GetAwaiter().GetResult();
            }
        }
        finally
        {
            if (task is not null)
            {
                task.Wait(WaitTimeout).Should().BeTrue("the write worker must terminate after the original console is released");
                if (!taskObserved)
                {
                    task.GetAwaiter().GetResult();
                }
            }
        }
    }

    private sealed class ThreadRecordingWriter : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public string? Value { get; private set; }

        public bool IsBackground { get; private set; }

        public string? ThreadName { get; private set; }

        public Thread? WritingThread { get; private set; }

        public Thread? ForwarderThread { get; private set; }

        public override void Write(string? value)
        {
            Value = value;
            WritingThread = Thread.CurrentThread;
            IsBackground = WritingThread.IsBackground;
            ThreadName = WritingThread.Name;
            ForwarderThread = WritingThread;
        }
    }

    private sealed class BlockingFirstWriteWriter(ManualResetEventSlim writeStarted, ManualResetEventSlim releaseWrite) : TextWriter
    {
        private readonly StringBuilder _value = new();
        private int _writeCount;

        public override Encoding Encoding => Encoding.UTF8;

        public string Value => _value.ToString();

        public bool WriteWaitTimedOut { get; private set; }

        public Thread? ForwarderThread { get; private set; }

        public override void Write(string? value)
        {
            ForwarderThread = Thread.CurrentThread;
            if (Interlocked.Increment(ref _writeCount) == 1)
            {
                writeStarted.Set();
                WriteWaitTimedOut = !releaseWrite.Wait(WaitTimeout);
            }

            _value.Append(value);
        }
    }
}
