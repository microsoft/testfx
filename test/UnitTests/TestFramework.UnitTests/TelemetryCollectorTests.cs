// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests;

public sealed class TelemetryCollectorTests : TestContainer
{
    public void TrackAssertionCall_AccumulatesCounts()
    {
        TelemetryCollector.DrainAssertionCallCounts();

        TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.First", isEnabled: true);
        TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.First", isEnabled: true);
        TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.Second", isEnabled: true);

        Dictionary<string, long> counts = TelemetryCollector.DrainAssertionCallCounts();
        counts["TelemetryCollectorTests.First"].Should().Be(2);
        counts["TelemetryCollectorTests.Second"].Should().Be(1);
    }

    public void TrackAssertionCall_ConcurrentCallsDoNotLoseUpdates()
    {
        const int CallCount = 100_000;
        TelemetryCollector.DrainAssertionCallCounts();

        Parallel.For(
            0,
            CallCount,
            static _ => TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.Concurrent", isEnabled: true));

        Dictionary<string, long> counts = TelemetryCollector.DrainAssertionCallCounts();
        counts["TelemetryCollectorTests.Concurrent"].Should().Be(CallCount);
    }

    public void DrainAssertionCallCounts_ResetsCounts()
    {
        TelemetryCollector.DrainAssertionCallCounts();
        TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.Reset", isEnabled: true);

        Dictionary<string, long> first = TelemetryCollector.DrainAssertionCallCounts();
        Dictionary<string, long> second = TelemetryCollector.DrainAssertionCallCounts();

        first["TelemetryCollectorTests.Reset"].Should().Be(1);
        second.Should().NotContainKey("TelemetryCollectorTests.Reset");
    }

    public void ConcurrentDrains_PartitionCompletedUpdatesWithoutDuplication()
    {
        const int CallCount = 100_000;
        TelemetryCollector.DrainAssertionCallCounts();
        for (int i = 0; i < CallCount; i++)
        {
            TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.ConcurrentDrain", isEnabled: true);
        }

        using var start = new ManualResetEventSlim();
        Task<Dictionary<string, long>> firstDrain = Task.Run(() =>
        {
            start.Wait();
            return TelemetryCollector.DrainAssertionCallCounts();
        });
        Task<Dictionary<string, long>> secondDrain = Task.Run(() =>
        {
            start.Wait();
            return TelemetryCollector.DrainAssertionCallCounts();
        });

        start.Set();
        Task.WaitAll(firstDrain, secondDrain);

        firstDrain.Result.TryGetValue("TelemetryCollectorTests.ConcurrentDrain", out long firstCount);
        secondDrain.Result.TryGetValue("TelemetryCollectorTests.ConcurrentDrain", out long secondCount);
        (firstCount + secondCount).Should().Be(CallCount);
    }

    public void TrackingWhileDraining_DoesNotDuplicateUpdates()
    {
        const int WorkerCount = 4;
        const int CallsPerWorker = 25_000;
        const int ExpectedCallCount = WorkerCount * CallsPerWorker;
        TelemetryCollector.DrainAssertionCallCounts();

        long drainedCount = 0;
        var workers = new Task[WorkerCount];
        for (int worker = 0; worker < workers.Length; worker++)
        {
            workers[worker] = Task.Run(() =>
            {
                for (int i = 0; i < CallsPerWorker; i++)
                {
                    TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.RacingDrain", isEnabled: true);
                }
            });
        }

        while (!Task.WaitAll(workers, millisecondsTimeout: 0))
        {
            Dictionary<string, long> counts = TelemetryCollector.DrainAssertionCallCounts();
            if (counts.TryGetValue("TelemetryCollectorTests.RacingDrain", out long count))
            {
                drainedCount += count;
            }
        }

        Dictionary<string, long> finalCounts = TelemetryCollector.DrainAssertionCallCounts();
        if (finalCounts.TryGetValue("TelemetryCollectorTests.RacingDrain", out long finalCount))
        {
            drainedCount += finalCount;
        }

        drainedCount.Should().BeLessThanOrEqualTo(ExpectedCallCount);
    }

    public void TrackAssertionCall_WhenDisabled_DoesNotRecordCount()
    {
        TelemetryCollector.DrainAssertionCallCounts();

        TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.Disabled", isEnabled: false);

        TelemetryCollector.DrainAssertionCallCounts().Should().NotContainKey("TelemetryCollectorTests.Disabled");
    }

#if NET8_0_OR_GREATER
    public void TrackAssertionCall_DoesNotAllocateAfterCounterExists()
    {
        const int CallCount = 10_000;
        TelemetryCollector.DrainAssertionCallCounts();

        // Warm the measuring method too, so first-use runtime/JIT work is not charged to the hot path.
        _ = TrackCallsAndGetAllocatedBytes();

        long allocatedBytes = TrackCallsAndGetAllocatedBytes();
        allocatedBytes.Should().Be(0);
        TelemetryCollector.DrainAssertionCallCounts()["TelemetryCollectorTests.Allocations"].Should().Be(2 * CallCount);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long TrackCallsAndGetAllocatedBytes()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < CallCount; i++)
            {
                TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.Allocations", isEnabled: true);
            }

            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }
#endif

    public void TrackAssertionCall_InvalidNameCannotEscapeOrCorruptOtherCounters()
    {
        const string Name = "FrameworkCoverage.InvalidTelemetryNeighbor";
        TelemetryCollector.DrainAssertionCallCounts();
        TelemetryCollector.TrackAssertionCall(Name, isEnabled: true);
        TelemetryCollector.TrackAssertionCall(Name, isEnabled: true);
        Action invalid = () => TelemetryCollector.TrackAssertionCall(null!, isEnabled: true);
        invalid.Should().NotThrow();
        TelemetryCollector.TrackAssertionCall(Name, isEnabled: true);

        Dictionary<string, long> snapshot = TelemetryCollector.DrainAssertionCallCounts();
        snapshot[Name].Should().Be(3);
        TelemetryCollector.DrainAssertionCallCounts().Should().NotContainKey(Name);
    }

    public void TrackAssertionFailure_IsAttributedToLastTrackedAssertionOnThread()
    {
        TelemetryCollector.DrainAssertionFailureCounts();

        TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.FailFirst", isEnabled: true);
        TelemetryCollector.TrackAssertionFailure(isEnabled: true);
        TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.FailSecond", isEnabled: true);
        TelemetryCollector.TrackAssertionFailure(isEnabled: true);
        TelemetryCollector.TrackAssertionFailure(isEnabled: true);

        Dictionary<string, long> failures = TelemetryCollector.DrainAssertionFailureCounts();
        failures["TelemetryCollectorTests.FailFirst"].Should().Be(1);
        failures["TelemetryCollectorTests.FailSecond"].Should().Be(2);
        TelemetryCollector.DrainAssertionFailureCounts().Should().NotContainKey("TelemetryCollectorTests.FailSecond");
    }

    public void SetCurrentAssertion_RedirectsFailureWithoutCountingCall()
    {
        TelemetryCollector.DrainAssertionCallCounts();
        TelemetryCollector.DrainAssertionFailureCounts();

        TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.Outer", isEnabled: true);
        TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.Inner", isEnabled: true);
        TelemetryCollector.SetCurrentAssertion("TelemetryCollectorTests.Outer", isEnabled: true);
        TelemetryCollector.TrackAssertionFailure(isEnabled: true);

        TelemetryCollector.DrainAssertionCallCounts()["TelemetryCollectorTests.Outer"].Should().Be(1);
        Dictionary<string, long> failures = TelemetryCollector.DrainAssertionFailureCounts();
        failures["TelemetryCollectorTests.Outer"].Should().Be(1);
        failures.Should().NotContainKey("TelemetryCollectorTests.Inner");
    }

    public void TrackAssertionFailure_WhenDisabled_DoesNotRecordFailure()
    {
        TelemetryCollector.DrainAssertionFailureCounts();

        TelemetryCollector.TrackAssertionCall("TelemetryCollectorTests.DisabledFailure", isEnabled: true);
        TelemetryCollector.TrackAssertionFailure(isEnabled: false);

        TelemetryCollector.DrainAssertionFailureCounts().Should().NotContainKey("TelemetryCollectorTests.DisabledFailure");
    }
}
