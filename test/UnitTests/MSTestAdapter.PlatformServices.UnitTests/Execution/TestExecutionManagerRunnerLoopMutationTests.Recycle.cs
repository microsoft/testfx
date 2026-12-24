// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Runtime.ExceptionServices;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public sealed partial class TestExecutionManagerRunnerLoopMutationTests
{
    public async Task LaterTestsStillRunWhenRecyclingIsEnabledButNoTestIsUnresponsive()
    {
        using var harness = new LoopHarness("<RecycleOnUnresponsiveTest>true</RecycleOnUnresponsiveTest>");
        UnitTestElement[] tests = [Managed<AlphaFixture>(nameof(AlphaFixture.One)), Managed<AlphaFixture>(nameof(AlphaFixture.Two))];

        await harness.ExecuteAsync(tests, usesAppDomains: false, harness.CreateRunner(tests));

        harness.Recorder.Events.Where(e => e.Kind.StartsWith("RecordResult:", StringComparison.Ordinal)).Select(e => $"{e.Test} {e.Kind}")
            .Should().Equal("AlphaFixture.One RecordResult:Passed", "AlphaFixture.Two RecordResult:Passed");
    }

    public async Task RecycleIsRequestedWhenOnlyOneRowOfATestIsUnresponsive()
    {
        const int CleanupTimeoutMilliseconds = 30_000;
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        PartiallyUnresponsiveFixture.BeginRun(release.Task);
        using var harness = new LoopHarness(
            """
            <TestTimeoutGracePeriod>50</TestTimeoutGracePeriod>
            <RecycleOnUnresponsiveTest>true</RecycleOnUnresponsiveTest>
            """);
        UnitTestElement[] tests = [Managed<PartiallyUnresponsiveFixture>(nameof(PartiallyUnresponsiveFixture.HangsOnSecondRow)), Managed<ObserverFixture>(nameof(ObserverFixture.After))];
        Task? run = null;
        ExceptionDispatchInfo? runFailure = null;

        try
        {
            run = harness.ExecuteAsync(tests, usesAppDomains: false, harness.CreateRunner(tests));
            await WaitWithTimeoutAsync(run, TimeSpan.FromMilliseconds(CleanupTimeoutMilliseconds));
        }
        catch (Exception ex)
        {
            runFailure = ExceptionDispatchInfo.Capture(ex);
        }
        finally
        {
            release.TrySetResult(true);
        }

        if (run is not null)
        {
            try
            {
                await WaitWithTimeoutAsync(run, TimeSpan.FromMilliseconds(CleanupTimeoutMilliseconds));
            }
            catch (Exception ex)
            {
                runFailure ??= ExceptionDispatchInfo.Capture(ex);
            }
        }

        try
        {
            await WaitWithTimeoutAsync(PartiallyUnresponsiveFixture.AllRowsCleanedUp!, TimeSpan.FromMilliseconds(CleanupTimeoutMilliseconds));
        }
        catch (Exception ex)
        {
            runFailure ??= ExceptionDispatchInfo.Capture(ex);
        }

        PartiallyUnresponsiveFixture.EndRun();
        runFailure?.Throw();
        harness.Recorder.Events.Where(e => e.Kind.StartsWith("RecordResult:", StringComparison.Ordinal)).Select(e => $"{e.Test} {e.Kind}")
            .Should().Equal(
                "PartiallyUnresponsiveFixture.HangsOnSecondRow RecordResult:Passed",
                "PartiallyUnresponsiveFixture.HangsOnSecondRow RecordResult:Timeout",
                "ObserverFixture.After RecordResult:Ignored");
    }

    [TestClass]
    public sealed class PartiallyUnresponsiveFixture
    {
        private const int RowCount = 2;
        private static TaskCompletionSource<bool>? s_allRowsCleanedUp;
        private static int s_cleanupCount;

        internal static Task? Release { get; private set; }

        internal static Task? AllRowsCleanedUp => s_allRowsCleanedUp?.Task;

        internal static void BeginRun(Task release)
        {
            s_cleanupCount = 0;
            s_allRowsCleanedUp = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Release = release;
        }

        internal static void EndRun()
        {
            Release = null;
            s_allRowsCleanedUp = null;
        }

        [TestMethod]
        [DataRow(1)]
        [DataRow(2)]
        [Timeout(1_000, CooperativeCancellation = true)]
        public Task HangsOnSecondRow(int row)
            => row == 1 ? Task.CompletedTask : Release!;

        [TestCleanup]
        public void Cleanup()
        {
            if (Interlocked.Increment(ref s_cleanupCount) == RowCount)
            {
                s_allRowsCleanedUp?.TrySetResult(true);
            }
        }
    }
}
