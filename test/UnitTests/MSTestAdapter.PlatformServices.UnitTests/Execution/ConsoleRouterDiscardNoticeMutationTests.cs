// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Resources;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.Execution;

public sealed class ConsoleRouterDiscardNoticeMutationTests : TestContainer
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);

    public void ForwarderStartsANewDiscardNoticeAfterThePreviousNoticeBeginsWriting()
    {
        using ManualResetEventSlim noticeStarted = new();
        using ManualResetEventSlim releaseNotice = new();
        var writer = new BlockingNoticeWriter(noticeStarted, releaseNotice);
        var originalConsole = TextWriter.Synchronized(writer);
        Thread? forwarder = null;
        Action<ThreadStart> startForwarder = start =>
        {
            forwarder = new Thread(start) { IsBackground = true };
            forwarder.Start();
        };
        var router = new ConsoleOutRouter(
            originalConsole,
            () => TestOutputCaptureMode.None,
            deferWritesWhenOriginalConsoleIsBusy: true,
            maxPendingWriteLength: 4,
            startForwarder: startForwarder);

        try
        {
            WriteWhileOriginalConsoleIsBusy(originalConsole, () =>
            {
                router.Write("abcd");
                router.Write("12345");
            });

            noticeStarted.Wait(WaitTimeout).Should().BeTrue("the first discard notice must be in flight");
            router.Write("67890");
        }
        finally
        {
            releaseNotice.Set();
            bool pendingWritesFinished = router.WaitForPendingWrites(WaitTimeout);
            bool forwarderFinished = forwarder?.Join(WaitTimeout) ?? true;
            pendingWritesFinished.Should().BeTrue("all queued writes and notices must finish");
            forwarderFinished.Should().BeTrue("the forwarder must terminate before the test disposes its gates");
        }

        string notice = Environment.NewLine
            + string.Format(CultureInfo.CurrentCulture, Resource.ConsoleRouterOutputDiscarded, 5)
            + Environment.NewLine;
        writer.Value.Should().Be("abcd" + notice + notice);
    }

    public void DiscardsAfterAnOrdinaryWriteIsPeekedAreAddedToTheNoticeQueuedBehindIt()
    {
        using ManualResetEventSlim writeStarted = new();
        using ManualResetEventSlim releaseWrite = new();
        var writer = new BlockingOrdinaryWriteWriter("cd", writeStarted, releaseWrite);
        var originalConsole = TextWriter.Synchronized(writer);
        Thread? forwarder = null;
        Action<ThreadStart> startForwarder = start =>
        {
            forwarder = new Thread(start) { IsBackground = true };
            forwarder.Start();
        };
        var router = new ConsoleOutRouter(
            originalConsole,
            () => TestOutputCaptureMode.None,
            deferWritesWhenOriginalConsoleIsBusy: true,
            maxPendingWriteLength: 4,
            startForwarder: startForwarder);

        try
        {
            // Queue "ab", "cd" and, behind them, a notice for the discarded "12345".
            WriteWhileOriginalConsoleIsBusy(originalConsole, () =>
            {
                router.Write("ab");
                router.Write("cd");
                router.Write("12345");
            });

            // The forwarder has peeked "cd", an ordinary write with the notice still queued behind it.
            writeStarted.Wait(WaitTimeout).Should().BeTrue("the forwarder must be writing the ordinary write");
            router.Write("67890");
        }
        finally
        {
            releaseWrite.Set();
            bool pendingWritesFinished = router.WaitForPendingWrites(WaitTimeout);
            bool forwarderFinished = forwarder?.Join(WaitTimeout) ?? true;
            pendingWritesFinished.Should().BeTrue("all queued writes and notices must finish");
            forwarderFinished.Should().BeTrue("the forwarder must terminate before the test disposes its gates");
        }

        string notice = Environment.NewLine
            + string.Format(CultureInfo.CurrentCulture, Resource.ConsoleRouterOutputDiscarded, 10)
            + Environment.NewLine;
        writer.Value.Should().Be("abcd" + notice);
    }

    private static void WriteWhileOriginalConsoleIsBusy(TextWriter originalConsole, Action write)
    {
        Task? worker = null;
        try
        {
            lock (originalConsole)
            {
                worker = Task.Factory.StartNew(write, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                worker.Wait(WaitTimeout).Should().BeTrue("a deferred write must not wait for the busy original console");
                worker.GetAwaiter().GetResult();
            }
        }
        finally
        {
            if (worker is not null)
            {
                worker.Wait(WaitTimeout).Should().BeTrue("the writer worker must terminate after releasing the original console");
                worker.GetAwaiter().GetResult();
            }
        }
    }

    private sealed class BlockingNoticeWriter(ManualResetEventSlim noticeStarted, ManualResetEventSlim releaseNotice) : TextWriter
    {
        private readonly StringBuilder _output = new();
        private int _blockFirstNotice = 1;

        public override Encoding Encoding => Encoding.UTF8;

        public string Value => _output.ToString();

        public override void Write(string? value)
        {
            if (value?.StartsWith(Environment.NewLine, StringComparison.Ordinal) == true
                && Interlocked.Exchange(ref _blockFirstNotice, 0) == 1)
            {
                noticeStarted.Set();
                if (!releaseNotice.Wait(WaitTimeout))
                {
                    throw new TimeoutException("The test did not release the blocked discard notice.");
                }
            }

            _output.Append(value);
        }
    }

    private sealed class BlockingOrdinaryWriteWriter(string blockedValue, ManualResetEventSlim writeStarted, ManualResetEventSlim releaseWrite) : TextWriter
    {
        private readonly StringBuilder _output = new();

        public override Encoding Encoding => Encoding.UTF8;

        public string Value => _output.ToString();

        public override void Write(string? value)
        {
            if (value == blockedValue)
            {
                writeStarted.Set();
                if (!releaseWrite.Wait(WaitTimeout))
                {
                    throw new TimeoutException("The test did not release the blocked write.");
                }
            }

            _output.Append(value);
        }
    }
}
