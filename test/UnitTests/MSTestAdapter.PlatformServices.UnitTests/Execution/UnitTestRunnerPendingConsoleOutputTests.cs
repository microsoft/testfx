// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.Execution;

public sealed class UnitTestRunnerPendingConsoleOutputTests : TestContainer
{
    private static readonly TimeSpan GenerousTimeout = TimeSpan.FromSeconds(30);

    public void ReturnsTrueWhenNeitherRouterHasPendingOutput()
    {
        using RouterConsole outConsole = new();
        using RouterConsole errorConsole = new();

        UnitTestRunner.WaitForPendingConsoleOutput(outConsole.Router, errorConsole.Router, GenerousTimeout).Should().BeTrue();
    }

    public void ReturnsFalseWithoutWaitingForStandardErrorWhenStandardOutputDoesNotDrain()
    {
        using RouterConsole outConsole = new();
        using RouterConsole errorConsole = new();
        using BusyConsole busyOut = new(outConsole.Synchronized);
        outConsole.Router.Write("out");

        UnitTestRunner.WaitForPendingConsoleOutput(outConsole.Router, errorConsole.Router, TimeSpan.FromMilliseconds(100)).Should().BeFalse();

        outConsole.Output.ToString().Should().BeEmpty();
    }

    public void WaitsForStandardErrorWithTheTimeLeftAfterStandardOutputDrains()
    {
        using RouterConsole outConsole = new();
        using RouterConsole errorConsole = new();
        bool result;
        using (BusyConsole busyError = new(errorConsole.Synchronized))
        {
            errorConsole.Router.Write("error");
            Task<bool> waiting = Task.Factory.StartNew(
                () => UnitTestRunner.WaitForPendingConsoleOutput(outConsole.Router, errorConsole.Router, GenerousTimeout),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
            Thread.Sleep(100);
            waiting.IsCompleted.Should().BeFalse("standard error still has pending output");

            busyError.Release();
            result = waiting.Result;
        }

        result.Should().BeTrue();
        errorConsole.Output.ToString().Should().Be("error");
    }

    public void StandardErrorOnlyGetsTheTimeThatStandardOutputLeftOfTheOverallTimeout()
    {
        TimeSpan elapsed = TimeSpan.Zero;
        List<TimeSpan> outWaits = [];
        List<TimeSpan> errorWaits = [];

        bool result = UnitTestRunner.WaitForPendingConsoleOutput(
            waitForOut: timeout =>
            {
                outWaits.Add(timeout);

                // Standard output drains 0.9s into the 1s budget, so the elapsed time must be read after this wait.
                elapsed = TimeSpan.FromMilliseconds(900);
                return true;
            },
            waitForError: timeout =>
            {
                errorWaits.Add(timeout);
                return false;
            },
            TimeSpan.FromSeconds(1),
            () => elapsed);

        result.Should().BeFalse("the result of the standard error wait is returned");
        outWaits.Should().Equal(TimeSpan.FromSeconds(1));
        errorWaits.Should().Equal(TimeSpan.FromMilliseconds(100));
    }

    public void StandardErrorGetsNoTimeWhenStandardOutputUsedTheWholeTimeout()
    {
        List<TimeSpan> errorWaits = [];

        bool result = UnitTestRunner.WaitForPendingConsoleOutput(
            waitForOut: _ => true,
            waitForError: timeout =>
            {
                errorWaits.Add(timeout);
                return true;
            },
            TimeSpan.FromSeconds(1),
            () => TimeSpan.FromSeconds(3));

        result.Should().BeTrue();
        errorWaits.Should().Equal(TimeSpan.Zero);
    }

    private sealed class RouterConsole : IDisposable
    {
        public RouterConsole()
        {
            Synchronized = TextWriter.Synchronized(Output);
            Router = new ConsoleOutRouter(Synchronized, static () => TestOutputCaptureMode.None, deferWritesWhenOriginalConsoleIsBusy: true, ConsoleRouter.DefaultMaxPendingWriteLength);
        }

        public StringWriter Output { get; } = new();

        public TextWriter Synchronized { get; }

        public ConsoleOutRouter Router { get; }

        public void Dispose()
        {
            Router.WaitForPendingWrites(GenerousTimeout).Should().BeTrue();
            Router.Dispose();
            Output.Dispose();
        }
    }

    // Holds the original console's lock on another thread, as a thread writing through the original console would.
    private sealed class BusyConsole : IDisposable
    {
        private readonly ManualResetEventSlim _release = new();
        private readonly Thread _holder;

        public BusyConsole(TextWriter console)
        {
            using ManualResetEventSlim acquired = new();
            _holder = new Thread(() =>
            {
                lock (console)
                {
                    acquired.Set();
                    _release.Wait();
                }
            })
            {
                IsBackground = true,
            };
            _holder.Start();
            acquired.Wait();
        }

        public void Release() => _release.Set();

        public void Dispose()
        {
            _release.Set();
            _holder.Join();
            _release.Dispose();
        }
    }
}
