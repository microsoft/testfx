// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

internal abstract class ConsoleRouter : TextWriter
{
    // Upper bound, in characters, of the output kept in memory while the original console is busy (about 2 MB).
    internal const int DefaultMaxPendingWriteLength = 1024 * 1024;

    private readonly TextWriter _originalConsole;
    private readonly Func<TestOutputCaptureMode> _modeProvider;
    private readonly bool _deferWritesWhenOriginalConsoleIsBusy;
    private readonly int _maxPendingWriteLength;
    private readonly Action<ThreadStart> _startForwarder;

    // Writes that could not be forwarded to the original console without blocking, in order. The lock only guards
    // the queue state and is never held while calling into another writer.
    private readonly Queue<PendingWrite> _pendingWrites = new();
#if NET9_0_OR_GREATER
    private readonly Lock _pendingWritesLock = new();
#else
    private readonly object _pendingWritesLock = new();
#endif
    private readonly ManualResetEventSlim _pendingWritesForwarded = new(initialState: true);

    // Cost of the queued writes, including the one being forwarded, bounded by _maxPendingWriteLength.
    private int _pendingWriteLength;
    private bool _isForwardingPendingWrites;

    // The notice at the tail of the queue that further discarded writes are added to, if any.
    private PendingWrite? _discardNotice;

    protected ConsoleRouter(TextWriter originalConsole, Func<TestOutputCaptureMode> modeProvider)
        : this(originalConsole, modeProvider, deferWritesWhenOriginalConsoleIsBusy: !RuntimeInformation.IsOSPlatform(OSPlatform.Windows), DefaultMaxPendingWriteLength)
    {
    }

    private protected ConsoleRouter(TextWriter originalConsole, Func<TestOutputCaptureMode> modeProvider, bool deferWritesWhenOriginalConsoleIsBusy, int maxPendingWriteLength)
        : this(originalConsole, modeProvider, deferWritesWhenOriginalConsoleIsBusy, maxPendingWriteLength, StartForwarderThread)
    {
    }

    private protected ConsoleRouter(TextWriter originalConsole, Func<TestOutputCaptureMode> modeProvider, bool deferWritesWhenOriginalConsoleIsBusy, int maxPendingWriteLength, Action<ThreadStart> startForwarder)
    {
        _originalConsole = originalConsole;
        _modeProvider = modeProvider;
        _deferWritesWhenOriginalConsoleIsBusy = deferWritesWhenOriginalConsoleIsBusy;
        _maxPendingWriteLength = maxPendingWriteLength;
        _startForwarder = startForwarder;
    }

    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        bool forwardToConsole = ShouldForwardToOriginalConsole(out TestContextImplementation? testContext);
        if (testContext is not null)
        {
            WriteToTestContext(testContext, value);
        }

        if (forwardToConsole)
        {
            ForwardToOriginalConsole(value);
        }
    }

    public override void Write(string? value)
    {
        bool forwardToConsole = ShouldForwardToOriginalConsole(out TestContextImplementation? testContext);
        if (testContext is not null)
        {
            WriteToTestContext(testContext, value);
        }

        if (forwardToConsole)
        {
            ForwardToOriginalConsole(value);
        }
    }

    public override void Write(char[] buffer, int index, int count)
    {
        bool forwardToConsole = ShouldForwardToOriginalConsole(out TestContextImplementation? testContext);
        if (testContext is not null)
        {
            WriteToTestContext(testContext, buffer, index, count);
        }

        if (forwardToConsole)
        {
            ForwardToOriginalConsole(buffer, index, count);
        }
    }

    /// <summary>
    /// Waits, up to <paramref name="timeout"/>, until every write deferred while the original console was busy has
    /// been forwarded to it. Callers must not hold any console lock.
    /// </summary>
    /// <returns><see langword="true"/> if no deferred write is pending; otherwise, <see langword="false"/>.</returns>
    internal bool WaitForPendingWrites(TimeSpan timeout)
        => _pendingWritesForwarded.Wait(timeout);

    // The routers are installed once per process, but the capture mode is read on every write so a
    // reused host that changes OutputCaptureMode between runs is honored:
    //   None   -> pass straight through to the console (do not capture)
    //   Result -> capture into the current test result (do not echo)
    //   Live   -> capture into the current test result and echo live to the console
    // Writes made when no test is running always pass straight through.
    private bool ShouldForwardToOriginalConsole(out TestContextImplementation? testContext)
    {
        TestOutputCaptureMode mode = _modeProvider();
        testContext = mode == TestOutputCaptureMode.None ? null : TestContext.Current as TestContextImplementation;
        return testContext is null || mode == TestOutputCaptureMode.Live;
    }

    private void ForwardToOriginalConsole(char value)
    {
        if (TryAcquireOriginalConsole(out OriginalConsoleLease lease))
        {
            using (lease)
            {
                _originalConsole.Write(value);
            }
        }
        else
        {
            EnqueuePendingWrite(length: 1, PendingWrite.ForChar(value));
        }
    }

    private void ForwardToOriginalConsole(string? value)
    {
        if (TryAcquireOriginalConsole(out OriginalConsoleLease lease))
        {
            using (lease)
            {
                _originalConsole.Write(value);
            }
        }
        else
        {
            EnqueuePendingWrite(value?.Length ?? 0, PendingWrite.ForString(value));
        }
    }

    private void ForwardToOriginalConsole(char[] buffer, int index, int count)
    {
        if (TryAcquireOriginalConsole(out OriginalConsoleLease lease))
        {
            using (lease)
            {
                _originalConsole.Write(buffer, index, count);
            }
        }
        else
        {
            // Reject the same arguments the original writer would have rejected. The slice is only copied if it is
            // accepted into the queue (the caller may reuse its buffer once this call returns).
            ValidateBufferArguments(buffer, index, count);
            EnqueuePendingWrite(count, write: null, buffer, index);
        }
    }

    private static void ValidateBufferArguments(char[] buffer, int index, int count)
    {
        if (buffer is null)
        {
            throw new ArgumentNullException(nameof(buffer));
        }

        if (index < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        if (buffer.Length - index < count)
        {
            throw new ArgumentException(Resource.ConsoleRouterInvalidBufferSlice);
        }
    }

    // Console.SetOut/SetError always wrap the router in a synchronized writer, so every call reaches the router while
    // the current Console.Out/Console.Error lock is held. The original console writer is usually the runtime's own
    // synchronized writer, and on Unix its console stream locks the current Console.Out while that writer's lock is
    // held. Blocking on the original writer here would take the two locks in the opposite order and can deadlock with
    // any thread writing through a reference to the original console captured before the routers were installed.
    // On Unix we therefore only forward synchronously when the original writer's lock is free; otherwise the write is
    // queued and forwarded, in order and with the same TextWriter call, from a background thread that holds no other
    // lock. The Windows console stream does not lock Console.Out, so writes there are always forwarded synchronously.
    private bool TryAcquireOriginalConsole(out OriginalConsoleLease lease)
    {
        lease = default;
        if (!_deferWritesWhenOriginalConsoleIsBusy)
        {
            return true;
        }

        lock (_pendingWritesLock)
        {
            if (_pendingWrites.Count > 0)
            {
                // Keep this write behind the ones that are still waiting to be forwarded.
                return false;
            }
        }

        // TextWriter.Synchronized writers lock on themselves, so this is the lock the original writer takes.
        if (!Monitor.TryEnter(_originalConsole))
        {
            return false;
        }

        lease = new OriginalConsoleLease(_originalConsole);
        return true;
    }

    // Queues a write of the given length. When write is null, it is a copy of buffer[index..index + length], made only
    // once the write is accepted so that discarded writes do not allocate.
    private void EnqueuePendingWrite(int length, PendingWrite? write, char[]? buffer = null, int index = 0)
    {
        // Every queued call counts at least one, so empty writes cannot grow the queue without bound either.
        int cost = Math.Max(length, 1);
        lock (_pendingWritesLock)
        {
            if (cost > _maxPendingWriteLength - _pendingWriteLength)
            {
                if (length == 0)
                {
                    // No output is lost, so there is nothing to report.
                    return;
                }

                // The original console is not keeping up. Blocking here could deadlock (see TryAcquireOriginalConsole),
                // so discard the write and report it, in order, once the original console accepts output again.
                if (_discardNotice is null)
                {
                    _discardNotice = PendingWrite.ForDiscardNotice();
                    _pendingWrites.Enqueue(_discardNotice);
                }

                _discardNotice.DiscardedLength += length;
            }
            else
            {
                if (write is null)
                {
                    char[] slice = new char[length];
                    Array.Copy(buffer!, index, slice, 0, length);
                    write = PendingWrite.ForChars(slice);
                }

                _discardNotice = null;
                _pendingWrites.Enqueue(write);
                _pendingWriteLength += cost;
            }

            _pendingWritesForwarded.Reset();
            if (_isForwardingPendingWrites)
            {
                return;
            }

            _isForwardingPendingWrites = true;
        }

        try
        {
            _startForwarder(ForwardPendingWrites);
        }
        catch
        {
            lock (_pendingWritesLock)
            {
                _isForwardingPendingWrites = false;
            }

            throw;
        }
    }

    private static void StartForwarderThread(ThreadStart start)
    {
        var forwarder = new Thread(start)
        {
            IsBackground = true,
            Name = "MSTest console output forwarder",
        };

        // The forwarder does not need the writing test's async-local state (such as TestContext.Current).
#if NET6_0_OR_GREATER
        forwarder.UnsafeStart();
#else
        if (ExecutionContext.IsFlowSuppressed())
        {
            forwarder.Start();
        }
        else
        {
            using (ExecutionContext.SuppressFlow())
            {
                forwarder.Start();
            }
        }
#endif
    }

    private void ForwardPendingWrites()
    {
        while (true)
        {
            PendingWrite write;
            lock (_pendingWritesLock)
            {
                if (_pendingWrites.Count == 0)
                {
                    _isForwardingPendingWrites = false;
                    _pendingWritesForwarded.Set();
                    return;
                }

                write = _pendingWrites.Peek();
                if (ReferenceEquals(write, _discardNotice))
                {
                    // Writes discarded from now on are reported by a new notice, after this one.
                    _discardNotice = null;
                }
            }

            try
            {
                // Blocking here is safe: this thread holds no other lock.
                write.WriteTo(_originalConsole);
            }
#pragma warning disable CA1031 // Do not catch general exception types: there is no caller to report to, and an unhandled exception would crash the test host.
            catch (Exception)
#pragma warning restore CA1031
            {
                // Drop the output, like a console write that failed on the writing thread.
            }

            // Only dequeue once written, so an empty queue means every earlier write has reached the original console
            // and the write being forwarded still counts against the limit.
            lock (_pendingWritesLock)
            {
                _pendingWrites.Dequeue();
                _pendingWriteLength -= write.Cost;
            }
        }
    }

    protected abstract void WriteToTestContext(TestContextImplementation testContext, char value);

    protected abstract void WriteToTestContext(TestContextImplementation testContext, string? value);

    protected abstract void WriteToTestContext(TestContextImplementation testContext, char[] buffer, int index, int count);

    private readonly struct OriginalConsoleLease(TextWriter? writer) : IDisposable
    {
        public void Dispose()
        {
            if (writer is not null)
            {
                Monitor.Exit(writer);
            }
        }
    }

    // A deferred call to the original console, replayed with the same TextWriter overload.
    private sealed class PendingWrite
    {
        private readonly PendingWriteKind _kind;
        private readonly char _char;
        private readonly string? _string;
        private readonly char[]? _chars;

        private PendingWrite(PendingWriteKind kind, char @char = default, string? @string = null, char[]? chars = null)
        {
            _kind = kind;
            _char = @char;
            _string = @string;
            _chars = chars;
        }

        private enum PendingWriteKind
        {
            Char,
            String,
            Chars,
            DiscardNotice,
        }

        public int Length => _kind switch
        {
            PendingWriteKind.Char => 1,
            PendingWriteKind.String => _string?.Length ?? 0,
            PendingWriteKind.Chars => _chars!.Length,
            _ => 0,
        };

        // Matches the cost added when the write was queued. Discard notices are not counted against the limit.
        public int Cost => _kind == PendingWriteKind.DiscardNotice ? 0 : Math.Max(Length, 1);

        // Only meaningful for discard notices; guarded by the router's pending writes lock. A long, because a blocked
        // original console can reject an unbounded number of writes and the total can exceed int.MaxValue.
        public long DiscardedLength { get; set; }

        public static PendingWrite ForChar(char value) => new(PendingWriteKind.Char, @char: value);

        public static PendingWrite ForString(string? value) => new(PendingWriteKind.String, @string: value);

        public static PendingWrite ForChars(char[] value) => new(PendingWriteKind.Chars, chars: value);

        public static PendingWrite ForDiscardNotice() => new(PendingWriteKind.DiscardNotice);

        public void WriteTo(TextWriter writer)
        {
            switch (_kind)
            {
                case PendingWriteKind.Char:
                    writer.Write(_char);
                    break;

                case PendingWriteKind.String:
                    writer.Write(_string);
                    break;

                case PendingWriteKind.Chars:
                    writer.Write(_chars!, 0, _chars!.Length);
                    break;

                default:
                    writer.Write(Environment.NewLine + string.Format(CultureInfo.CurrentCulture, Resource.ConsoleRouterOutputDiscarded, DiscardedLength) + Environment.NewLine);
                    break;
            }
        }
    }
}
