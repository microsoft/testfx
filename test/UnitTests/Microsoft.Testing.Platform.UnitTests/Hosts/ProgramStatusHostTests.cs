// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Hosts;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Platform.UnitTests.Hosts;

[TestClass]
public sealed class ProgramStatusHostTests
{
    private static readonly TimeSpan CleanupLimit = TimeSpan.FromSeconds(30);

    [TestMethod]
    [DataRow(0, "done")]
    [DataRow(1, "error")]
    [DataRow(3, "error")]
    public async Task RunAsync_ReportsTheFinalHostResultAfterCleanup(int exitCode, string finalState)
    {
        List<string> events = [];
        using CallbackHost innerHost = new(() =>
        {
            events.Add("host cleanup");
            return Task.FromResult(exitCode);
        });
        using CTRLPlusCCancellationTokenSource cancellation = new();
        using ProgramStatusHost host = new(innerHost, events.Add, cancellation, () => false, isHotReloadEnabled: false, serviceProvider: new ServiceProvider());

        int actualExitCode = await host.RunAsync();

        Assert.AreEqual(exitCode, actualExitCode);
        Assert.AreEqual($"working\nhost cleanup\n{finalState}", string.Join("\n", events));
    }

    [TestMethod]
    [DataRow(true, "idle")]
    [DataRow(false, "error")]
    public async Task RunAsync_DistinguishesUserCancellationFromOtherAbortedRuns(bool userCancellation, string finalState)
    {
        List<string> states = [];
        bool cancellationObserved = false;
        using CallbackHost innerHost = new(() =>
        {
            cancellationObserved = userCancellation;
            return Task.FromResult(3);
        });
        using CTRLPlusCCancellationTokenSource cancellation = new();
        using ProgramStatusHost host = new(innerHost, states.Add, cancellation, () => cancellationObserved, isHotReloadEnabled: false, serviceProvider: new ServiceProvider());

        int exitCode = await host.RunAsync();

        Assert.AreEqual(3, exitCode);
        Assert.AreEqual($"working\n{finalState}", string.Join("\n", states));
    }

    [TestMethod]
    [DataRow(false, "error")]
    [DataRow(true, "idle")]
    public async Task RunAsync_ReportsExceptionOrCancellationAndRethrowsTheOriginal(bool userCancellation, string finalState)
    {
        List<string> states = [];
        InvalidOperationException expected = new("host failed");
        using CallbackHost innerHost = new(() => Task.FromException<int>(expected));
        using CTRLPlusCCancellationTokenSource cancellation = new();
        using ProgramStatusHost host = new(innerHost, states.Add, cancellation, () => userCancellation, isHotReloadEnabled: false, serviceProvider: new ServiceProvider());

        InvalidOperationException actual = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => host.RunAsync());

        Assert.AreSame(expected, actual);
        Assert.AreEqual($"working\n{finalState}", string.Join("\n", states));
    }

    [TestMethod]
    public async Task RunAsync_PreservesHostAndReportingFailures()
    {
        InvalidOperationException hostFailure = new("host failed");
        IOException reportingFailure = new("status write failed");
        using CallbackHost innerHost = new(() => Task.FromException<int>(hostFailure));
        using CTRLPlusCCancellationTokenSource cancellation = new();
        using ProgramStatusHost host = new(innerHost, state =>
        {
            if (state == "error")
            {
                throw reportingFailure;
            }
        }, cancellation, () => false, isHotReloadEnabled: false, serviceProvider: new ServiceProvider());

        AggregateException actual = await Assert.ThrowsExactlyAsync<AggregateException>(() => host.RunAsync());

        Assert.HasCount(2, actual.InnerExceptions);
        Assert.AreSame(hostFailure, actual.InnerExceptions[0]);
        Assert.AreSame(reportingFailure, actual.InnerExceptions[1]);
    }

    [TestMethod]
    public async Task RunAsync_DoesNotAggregateFatalReportingFailure()
    {
        OutOfMemoryException reportingFailure = new("fatal status write failure");
        using CallbackHost innerHost = new(() => Task.FromException<int>(new InvalidOperationException("host failed")));
        using CTRLPlusCCancellationTokenSource cancellation = new();
        using ProgramStatusHost host = new(innerHost, state =>
        {
            if (state == "error")
            {
                throw reportingFailure;
            }
        }, cancellation, () => false, isHotReloadEnabled: false, serviceProvider: new ServiceProvider());

        OutOfMemoryException actual = await Assert.ThrowsExactlyAsync<OutOfMemoryException>(() => host.RunAsync());

        Assert.AreSame(reportingFailure, actual);
    }

    [TestMethod]
    public async Task RunAsync_DoesNotAggregateInvalidProgramReportingFailure()
    {
        InvalidProgramException reportingFailure = new("invalid status writer");
        using CallbackHost innerHost = new(() => Task.FromException<int>(new InvalidOperationException("host failed")));
        using CTRLPlusCCancellationTokenSource cancellation = new();
        using ProgramStatusHost host = new(innerHost, state =>
        {
            if (state == "error")
            {
                throw reportingFailure;
            }
        }, cancellation, () => false, isHotReloadEnabled: false, serviceProvider: new ServiceProvider());

        InvalidProgramException actual = await Assert.ThrowsExactlyAsync<InvalidProgramException>(() => host.RunAsync());

        Assert.AreSame(reportingFailure, actual);
    }

    [TestMethod]
    public async Task RunAsync_HotReloadStartsIdleAndReportsTheProcessResult()
    {
        List<string> states = [];
        using CallbackHost innerHost = new(() => Task.FromResult(0));
        using CTRLPlusCCancellationTokenSource cancellation = new();
        using ProgramStatusHost host = new(innerHost, states.Add, cancellation, () => false, isHotReloadEnabled: true, serviceProvider: new ServiceProvider());

        int exitCode = await host.RunAsync();

        Assert.AreEqual(0, exitCode);
        Assert.AreEqual("idle\ndone", string.Join("\n", states));
    }

    [TestMethod]
    public void Dispose_ForwardsToTheUnderlyingHost()
    {
        CallbackHost innerHost = new(() => Task.FromResult(0));
        using CTRLPlusCCancellationTokenSource cancellation = new();
        ProgramStatusHost host = new(innerHost, _ => { }, cancellation, () => false, isHotReloadEnabled: false, serviceProvider: new ServiceProvider());

        host.Dispose();

        Assert.IsTrue(innerHost.IsDisposed);
    }

    [TestMethod]
    [DataRow(true, "working", "working\nidle")]
    [DataRow(false, "working", "working\nerror")]
    public async Task RunAsync_WaitsForHostCompletionBeforeReportingCancellation(
        bool userCancellation, string expectedBeforeCompletion, string expectedAfterCompletion)
    {
        List<string> states = [];
        using CTRLPlusCCancellationTokenSource cancellation = new();
        TaskCompletionSource<int> hostCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CallbackHost innerHost = new(() => hostCompletion.Task);
        using ProgramStatusHost host = new(innerHost, states.Add, cancellation, () => userCancellation, isHotReloadEnabled: false, serviceProvider: new ServiceProvider());

        Task<int> run = host.RunAsync();
        string beforeCompletion;
        try
        {
            cancellation.Cancel();
            beforeCompletion = string.Join("\n", states);
        }
        finally
        {
            hostCompletion.TrySetResult(3);
            await run.TimeoutAfterAsync(CleanupLimit);
        }

        Assert.AreEqual(expectedBeforeCompletion, beforeCompletion);
        Assert.AreEqual(3, await run);
        Assert.AreEqual(expectedAfterCompletion, string.Join("\n", states));
    }

    private sealed class CallbackHost(Func<Task<int>> run) : IHost, IDisposable
    {
        public bool IsDisposed { get; private set; }

        public Task<int> RunAsync() => run();

        public void Dispose() => IsDisposed = true;
    }
}
