// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

internal abstract class ConsoleRouter : TextWriter
{
    private readonly TextWriter _originalConsole;
    private readonly Func<TestOutputCaptureMode> _modeProvider;

    // Writes that could not be forwarded to the original console without blocking, in order. The lock only guards
    // the queue and is never held while calling into another writer.
    private readonly Queue<string> _pendingWrites = new();
#if NET9_0_OR_GREATER
    private readonly Lock _pendingWritesLock = new();
#else
    private readonly object _pendingWritesLock = new();
#endif
    private bool _isForwardingPendingWrites;

    protected ConsoleRouter(TextWriter originalConsole, Func<TestOutputCaptureMode> modeProvider)
    {
        _originalConsole = originalConsole;
        _modeProvider = modeProvider;
    }

    public override Encoding Encoding => Encoding.UTF8;

    // The routers are installed once per process, but the capture mode is read on every write so a
    // reused host that changes OutputCaptureMode between runs is honored:
    //   None   -> pass straight through to the console (do not capture)
    //   Result -> capture into the current test result (do not echo)
    //   Live   -> capture into the current test result and echo live to the console
    // Writes made when no test is running always pass straight through.
    public override void Write(char value)
    {
        TestOutputCaptureMode mode = _modeProvider();
        if (mode != TestOutputCaptureMode.None && TestContext.Current is TestContextImplementation testContext)
        {
            WriteToTestContext(testContext, value);
            if (mode == TestOutputCaptureMode.Live)
            {
                ForwardToOriginalConsole(value);
            }
        }
        else
        {
            ForwardToOriginalConsole(value);
        }
    }

    public override void Write(string? value)
    {
        TestOutputCaptureMode mode = _modeProvider();
        if (mode != TestOutputCaptureMode.None && TestContext.Current is TestContextImplementation testContext)
        {
            WriteToTestContext(testContext, value);
            if (mode == TestOutputCaptureMode.Live)
            {
                ForwardToOriginalConsole(value);
            }
        }
        else
        {
            ForwardToOriginalConsole(value);
        }
    }

    public override void Write(char[] buffer, int index, int count)
    {
        TestOutputCaptureMode mode = _modeProvider();
        if (mode != TestOutputCaptureMode.None && TestContext.Current is TestContextImplementation testContext)
        {
            WriteToTestContext(testContext, buffer, index, count);
            if (mode == TestOutputCaptureMode.Live)
            {
                ForwardToOriginalConsole(buffer, index, count);
            }
        }
        else
        {
            ForwardToOriginalConsole(buffer, index, count);
        }
    }

    // Console.SetOut/SetError always wrap the router in a synchronized writer, so every call reaches the router while
    // the current Console.Out/Console.Error lock is held. The original console writer is usually the runtime's own
    // synchronized writer, and on Unix its console stream locks the current Console.Out while that writer's lock is
    // held. Blocking on the original writer here would take the two locks in the opposite order and can deadlock with
    // any thread writing through a reference to the original console captured before the routers were installed.
    // Instead, we only forward synchronously when the original writer's lock is free; otherwise the write is queued
    // and forwarded, in order, from a background thread that holds no other lock.
    private void ForwardToOriginalConsole(char value)
    {
        if (TryEnterOriginalConsole())
        {
            try
            {
                _originalConsole.Write(value);
            }
            finally
            {
                Monitor.Exit(_originalConsole);
            }
        }
        else
        {
            EnqueuePendingWrite(value.ToString());
        }
    }

    private void ForwardToOriginalConsole(string? value)
    {
        if (TryEnterOriginalConsole())
        {
            try
            {
                _originalConsole.Write(value);
            }
            finally
            {
                Monitor.Exit(_originalConsole);
            }
        }
        else if (value is { Length: > 0 })
        {
            EnqueuePendingWrite(value);
        }
    }

    private void ForwardToOriginalConsole(char[] buffer, int index, int count)
    {
        if (TryEnterOriginalConsole())
        {
            try
            {
                _originalConsole.Write(buffer, index, count);
            }
            finally
            {
                Monitor.Exit(_originalConsole);
            }
        }
        else if (count > 0)
        {
            EnqueuePendingWrite(new string(buffer, index, count));
        }
    }

    // TextWriter.Synchronized writers lock on themselves, so this is the lock the original writer takes for each write.
    private bool TryEnterOriginalConsole()
    {
        lock (_pendingWritesLock)
        {
            if (_pendingWrites.Count > 0)
            {
                // Keep this write behind the ones that are still waiting to be forwarded.
                return false;
            }
        }

        return Monitor.TryEnter(_originalConsole);
    }

    private void EnqueuePendingWrite(string value)
    {
        lock (_pendingWritesLock)
        {
            _pendingWrites.Enqueue(value);
            if (_isForwardingPendingWrites)
            {
                return;
            }

            _isForwardingPendingWrites = true;
        }

        try
        {
            var forwarder = new Thread(ForwardPendingWrites)
            {
                IsBackground = true,
                Name = "MSTest console output forwarder",
            };

            // The forwarder does not need the writing test's async-local state (such as TestContext.Current).
            using (ExecutionContext.SuppressFlow())
            {
                forwarder.Start();
            }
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

    private void ForwardPendingWrites()
    {
        while (true)
        {
            string text;
            int count;
            lock (_pendingWritesLock)
            {
                count = _pendingWrites.Count;
                if (count == 0)
                {
                    _isForwardingPendingWrites = false;
                    return;
                }

                text = count == 1 ? _pendingWrites.Peek() : string.Concat(_pendingWrites);
            }

            try
            {
                // Blocking here is safe: this thread holds no other lock.
                _originalConsole.Write(text);
            }
#pragma warning disable CA1031 // Do not catch general exception types: there is no caller to report to, and an unhandled exception would crash the test host.
            catch (Exception)
#pragma warning restore CA1031
            {
                // Drop the output, like a console write that failed on the writing thread.
            }

            // Only dequeue once written, so an empty queue means every earlier write has reached the original console.
            lock (_pendingWritesLock)
            {
                for (int i = 0; i < count; i++)
                {
                    _pendingWrites.Dequeue();
                }
            }
        }
    }

    protected abstract void WriteToTestContext(TestContextImplementation testContext, char value);

    protected abstract void WriteToTestContext(TestContextImplementation testContext, string? value);

    protected abstract void WriteToTestContext(TestContextImplementation testContext, char[] buffer, int index, int count);
}
