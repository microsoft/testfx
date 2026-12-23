// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public class AdaptiveParallelismControllerTests : TestContainer
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(50);

    public void LadderGrowsGeometricallyAndEndsAtTheMaximum()
    {
        AdaptiveParallelismController.BuildLadder(maxConcurrency: 1, processorCount: 1).Should().Equal(1);
        AdaptiveParallelismController.BuildLadder(maxConcurrency: 10, processorCount: 1).Should().Equal(1, 2, 3, 4, 6, 8, 10);
        AdaptiveParallelismController.BuildLadder(maxConcurrency: 32, processorCount: 1).Should().Equal(1, 2, 3, 4, 6, 8, 12, 16, 24, 32);
        AdaptiveParallelismController.BuildLadder(maxConcurrency: 128, processorCount: 1).Should().Equal(1, 2, 3, 4, 6, 8, 12, 16, 24, 32, 48, 64, 96, 128);
    }

    public void StartsAtTheProcessorCountClampedToTheMaximum()
    {
        new AdaptiveParallelismController(processorCount: 8, maxConcurrency: 32).Limit.Should().Be(8);
        new AdaptiveParallelismController(processorCount: 32, maxConcurrency: 5).Limit.Should().Be(5);
        new AdaptiveParallelismController(processorCount: 0, maxConcurrency: 0).Limit.Should().Be(1);
    }

    public void LadderContainsAProcessorCountThatIsNotAGeometricRung()
    {
        AdaptiveParallelismController.BuildLadder(maxConcurrency: 40, processorCount: 10).Should().Equal(1, 2, 3, 4, 6, 8, 10, 12, 16, 24, 32, 40);
        AdaptiveParallelismController.BuildLadder(maxConcurrency: 64, processorCount: 20).Should().Equal(1, 2, 3, 4, 6, 8, 12, 16, 20, 24, 32, 48, 64);

        // A processor count above the maximum is clamped, so it adds no rung.
        AdaptiveParallelismController.BuildLadder(maxConcurrency: 5, processorCount: 32).Should().Equal(1, 2, 3, 4, 5);
    }

    public void StartsExactlyAtAProcessorCountThatIsNotAGeometricRung()
    {
        new AdaptiveParallelismController(processorCount: 10, maxConcurrency: 40).Limit.Should().Be(10);
        new AdaptiveParallelismController(processorCount: 20, maxConcurrency: 64).Limit.Should().Be(20);
    }

    public void CpuBoundWorkloadSettlesOnAProcessorCountThatIsNotAGeometricRung()
    {
        // Throughput scales linearly up to the 10 processors and the CPUs saturate there. Settling on 8 would leave
        // 20% of the machine idle.
        List<int> limits = Simulate(
            processorCount: 10,
            maxConcurrency: 40,
            throughput: limit => 100.0 * Math.Min(limit, 10),
            cpuPerSecond: limit => Math.Min(limit, 10),
            duration: TimeSpan.FromSeconds(120));

        limits.Should().OnlyContain(limit => limit <= 10);
        SettledLimit(limits).Should().Be(10);
    }

    public void NoDecisionIsTakenBeforeAWindowHasEnoughCompletedTestsAndTime()
    {
        var controller = new AdaptiveParallelismController(processorCount: 4, maxConcurrency: 16);

        controller.Observe(TimeSpan.Zero, 0, TimeSpan.Zero).Should().BeFalse();

        // Plenty of time, but fewer completions than the window needs.
        controller.Observe(TimeSpan.FromSeconds(10), AdaptiveParallelismController.MinWindowCompletions - 1, TimeSpan.Zero).Should().BeFalse();

        // Plenty of completions, but not enough time.
        var fresh = new AdaptiveParallelismController(processorCount: 4, maxConcurrency: 16);
        fresh.Observe(TimeSpan.Zero, 0, TimeSpan.Zero);
        fresh.Observe(TimeSpan.FromMilliseconds(100), 1_000, TimeSpan.Zero).Should().BeFalse();

        controller.Limit.Should().Be(4);
        fresh.Limit.Should().Be(4);
    }

    public void FirstWindowIsTreatedAsWarmUpAndNeverMovesTheLimit()
    {
        var controller = new AdaptiveParallelismController(processorCount: 4, maxConcurrency: 16);
        controller.Observe(TimeSpan.Zero, 0, TimeSpan.Zero);

        // A complete first window with an idle CPU would justify probing upward if it were not the warm-up window.
        controller.Observe(TimeSpan.FromSeconds(1), 100, TimeSpan.Zero).Should().BeFalse();
        controller.Limit.Should().Be(4);

        // The second complete window is the first one that is acted upon.
        controller.Observe(TimeSpan.FromSeconds(2), 200, TimeSpan.Zero).Should().BeTrue();
        controller.Limit.Should().Be(6);
    }

    public void WaitingWorkloadRampsUpAboveTheProcessorCount()
    {
        // Tests that mostly wait: every extra concurrent test adds throughput and the CPU stays idle.
        List<int> limits = Simulate(
            processorCount: 4,
            maxConcurrency: 64,
            throughput: limit => 10.0 * limit,
            cpuPerSecond: _ => 0.2,
            duration: TimeSpan.FromSeconds(120));

        SettledLimit(limits).Should().Be(64);
        limits.Should().OnlyContain(limit => limit >= 1 && limit <= 64);
    }

    public void WaitingWorkloadRampsUpAboveTenProcessors() => AssertWaitingWorkloadRampsUpAboveANonLadderProcessorCount(10, 40, expectedSettledLimit: 32);

    public void WaitingWorkloadRampsUpAboveTwentyProcessors() => AssertWaitingWorkloadRampsUpAboveANonLadderProcessorCount(20, 80, expectedSettledLimit: 64);

    public void CpuBoundWorkloadNeverGoesAboveTheProcessorCount()
    {
        // Throughput keeps (slightly) rising with concurrency, but the CPUs are saturated: oversubscribing cannot help.
        List<int> limits = Simulate(
            processorCount: 8,
            maxConcurrency: 32,
            throughput: limit => 100.0 * Math.Min(limit, 8) * (limit > 8 ? 1.5 : 1),
            cpuPerSecond: limit => Math.Min(limit, 8),
            duration: TimeSpan.FromSeconds(120));

        limits.Should().OnlyContain(limit => limit <= 8);
        SettledLimit(limits).Should().Be(8);
    }

    public void RejectedDownwardProbeDoesNotUnlockOversubscription()
    {
        // At the processor count the CPUs are saturated (80%), so the search first probes downward. The lower level
        // leaves the CPUs partly idle (60%), but that utilization belongs to the probed level: after rejecting it,
        // the search must not use it to justify going above the processor count.
        List<int> limits = Simulate(
            processorCount: 8,
            maxConcurrency: 32,
            throughput: limit => 100.0 * Math.Min(limit, 8),
            cpuPerSecond: limit => Math.Min(limit, 8) * 0.8,
            duration: TimeSpan.FromSeconds(120));

        limits.Should().Contain(6, "the level below the processor count is probed first while the CPU is saturated");
        limits.Should().OnlyContain(limit => limit <= 8);
        SettledLimit(limits).Should().Be(8);
    }

    public void ContendedWorkloadBacksOffToTheBestLevel()
    {
        // Shared-resource contention: throughput peaks at 4 concurrent tests and collapses beyond it, while the
        // CPUs look busy (spinning, garbage collection).
        List<int> limits = Simulate(
            processorCount: 16,
            maxConcurrency: 64,
            throughput: limit => limit <= 4 ? 50.0 * limit : 200.0 * 4 / limit,
            cpuPerSecond: limit => Math.Min(limit, 16) * 0.9,
            duration: TimeSpan.FromSeconds(120));

        SettledLimit(limits).Should().Be(4);
    }

    public void FlatThroughputKeepsTheProcessorCount()
    {
        // No level is measurably better than another: the controller probes, finds nothing, and stays put.
        List<int> limits = Simulate(
            processorCount: 8,
            maxConcurrency: 32,
            throughput: _ => 400.0,
            cpuPerSecond: _ => 4.0,
            duration: TimeSpan.FromSeconds(120));

        SettledLimit(limits).Should().Be(8);
    }

    public void SteadyWorkloadReprobesLessAndLessOften()
    {
        // Flat throughput: every re-probe is fruitless, so the interval between re-probes doubles up to its cap.
        // A fixed interval would leave the settled level for two windows out of every six (about 160 probes here).
        List<int> limits = Simulate(
            processorCount: 8,
            maxConcurrency: 32,
            throughput: _ => 400.0,
            cpuPerSecond: _ => 4.0,
            duration: TimeSpan.FromSeconds(120));

        int excursions = limits.Zip(limits.Skip(1), (previous, next) => previous == 8 && next != 8).Count(started => started);
        excursions.Should().BeInRange(10, 40);
        SettledLimit(limits).Should().Be(8);
    }

    public void OversubscriptionNeedsALargerGainThanAMoveBelowTheProcessorCount()
    {
        // A 15% gain above the processor count is real but below the oversubscription threshold, so it is ignored.
        List<int> limits = Simulate(
            processorCount: 4,
            maxConcurrency: 16,
            throughput: limit => limit <= 4 ? 100.0 * limit : 460.0,
            cpuPerSecond: _ => 1.0,
            duration: TimeSpan.FromSeconds(60));

        SettledLimit(limits).Should().Be(4);
        limits.Should().Contain(6, "the level above the processor count is still probed while the CPU is idle");
    }

    public void UnknownCpuUsageNeverGoesAboveTheProcessorCount()
    {
        List<int> limits = Simulate(
            processorCount: 4,
            maxConcurrency: 32,
            throughput: limit => 10.0 * limit,
            cpuPerSecond: null,
            duration: TimeSpan.FromSeconds(60));

        limits.Should().OnlyContain(limit => limit <= 4);
        SettledLimit(limits).Should().Be(4);
    }

    public void SingleSlotNeverMoves()
    {
        List<int> limits = Simulate(
            processorCount: 8,
            maxConcurrency: 1,
            throughput: limit => 10.0 * limit,
            cpuPerSecond: _ => 0.1,
            duration: TimeSpan.FromSeconds(30));

        limits.Should().OnlyContain(limit => limit == 1);
    }

    public void SettledControllerFollowsAWorkloadWhoseShapeChanges()
    {
        // The first half of the run waits (more concurrency helps); the second half contends (less helps).
        var controller = new AdaptiveParallelismController(processorCount: 8, maxConcurrency: 64);
        List<int> waiting = Run(controller, TimeSpan.Zero, TimeSpan.FromSeconds(120), limit => 100.0 * limit, _ => 0.5, out TimeSpan end, out double completed, out double cpu);
        SettledLimit(waiting).Should().Be(64);

        List<int> contended = Run(controller, end, TimeSpan.FromSeconds(240), limit => 4000.0 / limit, _ => 7.5, out _, out _, out _, completed, cpu);
        SettledLimit(contended).Should().Be(1);
    }

    // The level the controller spends most of the second half of the run on: probes are short excursions from it.
    private static int SettledLimit(List<int> limits)
        => limits.Skip(limits.Count / 2).GroupBy(limit => limit).OrderByDescending(group => group.Count()).First().Key;

    private static void AssertWaitingWorkloadRampsUpAboveANonLadderProcessorCount(int processorCount, int maxConcurrency, int expectedSettledLimit)
    {
        // The processor count is inserted into the ladder just below a standard rung (10 then 12, 20 then 24). That
        // step is too small for a linear gain to clear the oversubscription threshold, so the search must look
        // further up instead of always falling back to the processor count. (The final rung is clamped to the maximum,
        // only 1.25 times the previous one, so a linear gain stops just below it.)
        List<int> limits = Simulate(
            processorCount,
            maxConcurrency,
            throughput: limit => 10.0 * limit,
            cpuPerSecond: _ => 0.2,
            duration: TimeSpan.FromSeconds(120));

        limits[0].Should().Be(processorCount);
        SettledLimit(limits).Should().Be(expectedSettledLimit);
    }

    private static List<int> Simulate(
        int processorCount,
        int maxConcurrency,
        Func<int, double> throughput,
        Func<int, double>? cpuPerSecond,
        TimeSpan duration)
    {
        var controller = new AdaptiveParallelismController(processorCount, maxConcurrency);
        return Run(controller, TimeSpan.Zero, duration, throughput, cpuPerSecond, out _, out _, out _);
    }

    // Drives the controller with a deterministic model: at a given limit the run completes throughput(limit) tests and
    // burns cpuPerSecond(limit) processor-seconds per second.
    private static List<int> Run(
        AdaptiveParallelismController controller,
        TimeSpan start,
        TimeSpan duration,
        Func<int, double> throughput,
        Func<int, double>? cpuPerSecond,
        out TimeSpan end,
        out double completed,
        out double cpu,
        double initialCompleted = 0,
        double initialCpu = 0)
    {
        var limits = new List<int> { controller.Limit };
        completed = initialCompleted;
        cpu = initialCpu;
        TimeSpan now = start;
        if (start == TimeSpan.Zero)
        {
            controller.Observe(now, 0, cpuPerSecond is null ? null : TimeSpan.Zero);
        }

        while (now < start + duration)
        {
            int limit = controller.Limit;
            completed += throughput(limit) * Tick.TotalSeconds;
            cpu += (cpuPerSecond?.Invoke(limit) ?? 0) * Tick.TotalSeconds;
            now += Tick;
            controller.Observe(now, (long)completed, cpuPerSecond is null ? null : TimeSpan.FromSeconds(cpu));
            limits.Add(controller.Limit);
        }

        end = now;
        return limits;
    }
}
