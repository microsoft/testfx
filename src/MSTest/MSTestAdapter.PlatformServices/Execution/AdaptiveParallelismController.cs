// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

/// <summary>
/// Chooses how many parallel chunks may run at once by measuring the test completion rate the run actually
/// achieves (a hill-climbing search over a geometric ladder of concurrency levels that also contains the processor
/// count). It optimizes wall-clock time rather than CPU saturation: a level is only adopted when it completes tests
/// measurably faster than the current one, and the search never goes above the processor count while the process already saturates the CPUs.
/// </summary>
/// <remarks>
/// The controller is deliberately free of clocks, threads and process APIs: the caller feeds it cumulative samples,
/// which keeps every decision deterministic and unit-testable.
/// </remarks>
internal sealed class AdaptiveParallelismController
{
    // A level has to beat the current one by this ratio to be adopted. Test durations are heterogeneous, so
    // smaller differences are indistinguishable from noise and chasing them would only make the search wander.
    internal const double ImprovementThreshold = 1.10;

    // Going above the processor count costs threads and memory and, for synchronously blocking tests, relies on
    // the thread pool injecting threads; it therefore has to pay off more clearly than a move below it.
    internal const double OversubscriptionImprovementThreshold = 1.25;

    // Above the processor count, more concurrency can only help work that leaves the CPUs idle (blocking or
    // asynchronous waits). When the measured utilization is at least this fraction of the processors, the run is
    // CPU-bound and probing upward would just oversubscribe the machine.
    internal const double CpuSaturationThreshold = 0.75;

    // Number of completed windows to stay on a settled level before probing its neighbors again, so the search
    // can follow workloads whose shape changes during the run (for example, a slow integration class after
    // many fast unit classes). Every probe of a worse level costs throughput, so the interval doubles after each
    // fruitless re-probe, up to the maximum, and resets as soon as a probe finds a better level.
    internal const int SettledWindowsBeforeReprobe = 4;

    internal const int MaxSettledWindowsBeforeReprobe = 32;

    internal const int MinWindowCompletions = 8;

    internal static readonly TimeSpan MinWindowDuration = TimeSpan.FromMilliseconds(250);

    private readonly int[] _ladder;
    private readonly int _processorCount;
    private readonly double[] _throughput;

    private int _current;
    private int _origin;

    // CPU utilization measured while running the origin level. A rejected probe is measured at another level, so its
    // utilization must not decide where the search goes next from the origin.
    private double _originCpuUtilization = double.NaN;
    private ProbeState _state;
    private bool _triedUp;
    private bool _triedDown;
    private int _settledWindows;
    private int _reprobeInterval = SettledWindowsBeforeReprobe;
    private bool _improvedSinceSettled;

    private bool _hasWindow;
    private bool _warmedUp;
    private TimeSpan _windowStart;
    private long _windowStartCompleted;
    private TimeSpan? _windowStartCpu;

    public AdaptiveParallelismController(int processorCount, int maxConcurrency)
    {
        _processorCount = Math.Max(1, processorCount);
        _ladder = BuildLadder(Math.Max(1, maxConcurrency), _processorCount);
        _throughput = new double[_ladder.Length];
        _current = IndexAtMost(Math.Min(_processorCount, _ladder[_ladder.Length - 1]));
        _origin = _current;
        _state = ProbeState.Measuring;
    }

    private enum ProbeState
    {
        // Measuring the level the search currently believes is best.
        Measuring,

        // Measuring a neighbor of the origin level.
        Probing,

        // Staying on a local optimum for a few windows before re-probing.
        Settled,
    }

    /// <summary>
    /// Gets the number of chunks that may currently run at the same time.
    /// </summary>
    public int Limit => _ladder[_current];

    internal static int[] BuildLadder(int maxConcurrency, int processorCount)
    {
        // 1, 2, 3, 4, 6, 8, 12, 16, 24, 32, ...: roughly x1.5 per step, so that the search can both double quickly
        // and settle between powers of two. The ladder is sorted, which the processor count insertion below relies on.
        var ladder = new List<int>();
        for (int power = 1; power <= maxConcurrency; power *= 2)
        {
            ladder.Add(power);
            int intermediate = power + (power / 2);
            if (power >= 2 && intermediate <= maxConcurrency && intermediate < power * 2)
            {
                ladder.Add(intermediate);
            }

            if (power > int.MaxValue / 2)
            {
                break;
            }
        }

        if (ladder[ladder.Count - 1] != maxConcurrency)
        {
            ladder.Add(maxConcurrency);
        }

        // The processor count is the starting level and the boundary above which the CPU gating applies, so it has to
        // be a rung even when it is not geometric (for example 10 or 20). Otherwise a CPU-bound run would start, and
        // stay, on the rung below it.
        int clampedProcessorCount = Math.Min(Math.Max(1, processorCount), maxConcurrency);
        int index = ladder.BinarySearch(clampedProcessorCount);
        if (index < 0)
        {
            ladder.Insert(~index, clampedProcessorCount);
        }

        return [.. ladder];
    }

    /// <summary>
    /// Feeds a cumulative sample to the controller.
    /// </summary>
    /// <param name="elapsed">Monotonic time since the parallel phase started.</param>
    /// <param name="completedTests">Number of tests completed since the parallel phase started.</param>
    /// <param name="cpuTime">Processor time consumed by the process, or <see langword="null"/> when the platform cannot report it.</param>
    /// <returns><see langword="true"/> when <see cref="Limit"/> changed.</returns>
    public bool Observe(TimeSpan elapsed, long completedTests, TimeSpan? cpuTime)
    {
        if (!_hasWindow)
        {
            StartWindow(elapsed, completedTests, cpuTime);
            return false;
        }

        TimeSpan duration = elapsed - _windowStart;
        long completed = completedTests - _windowStartCompleted;
        if (duration < MinWindowDuration || completed < Math.Max(MinWindowCompletions, 2L * Limit))
        {
            return false;
        }

        double throughput = completed / duration.TotalSeconds;
        // Without a CPU reading the utilization is unknown (NaN), which every check below treats as saturated.
        double cpuUtilization = cpuTime is { } cpu && _windowStartCpu is { } windowStartCpu
            ? (cpu - windowStartCpu).TotalSeconds / duration.TotalSeconds / _processorCount
            : double.NaN;
        int previous = _current;
        if (!_warmedUp)
        {
            // The first window includes JIT, assembly and class initialization, so it would make every later
            // window look like an improvement. Discard it.
            _warmedUp = true;
        }
        else
        {
            Decide(throughput, cpuUtilization);
        }

        StartWindow(elapsed, completedTests, cpuTime);
        return previous != _current;
    }

    private void StartWindow(TimeSpan elapsed, long completedTests, TimeSpan? cpuTime)
    {
        _hasWindow = true;
        _windowStart = elapsed;
        _windowStartCompleted = completedTests;
        _windowStartCpu = cpuTime;
    }

    private void Decide(double throughput, double cpuUtilization)
    {
        switch (_state)
        {
            case ProbeState.Measuring:
                _throughput[_current] = throughput;
                _origin = _current;
                _originCpuUtilization = cpuUtilization;
                _triedUp = false;
                _triedDown = false;
                ProbeNext(cpuUtilization);
                break;

            case ProbeState.Probing:
                _throughput[_current] = throughput;
                double threshold = _ladder[_current] > _processorCount && _current > _origin
                    ? OversubscriptionImprovementThreshold
                    : ImprovementThreshold;
                if (throughput > _throughput[_origin] * threshold)
                {
                    // The neighbor is better: make it the new origin and keep going in the same direction.
                    _improvedSinceSettled = true;
                    bool wentUp = _current > _origin;
                    _origin = _current;
                    _originCpuUtilization = cpuUtilization;
                    _triedUp = !wentUp;
                    _triedDown = wentUp;
                    if (!TryProbe(wentUp, cpuUtilization))
                    {
                        Settle();
                    }
                }
                else
                {
                    _current = _origin;
                    ProbeNext(_originCpuUtilization);
                }

                break;

            case ProbeState.Settled:
                // Keep the measurement of the settled level fresh so later probes are compared with the current
                // phase of the run rather than with a stale one.
                _throughput[_current] = throughput;
                if (++_settledWindows >= _reprobeInterval)
                {
                    _origin = _current;
                    _originCpuUtilization = cpuUtilization;
                    _triedUp = false;
                    _triedDown = false;
                    ProbeNext(cpuUtilization);
                }

                break;
        }
    }

    private void ProbeNext(double cpuUtilization)
    {
        // Prefer the direction the CPU usage points to: an idle CPU suggests waiting tests that more concurrency can
        // overlap, a saturated CPU suggests contention that less concurrency can relieve.
        bool preferUp = cpuUtilization < CpuSaturationThreshold;
        if (!TryProbe(preferUp, cpuUtilization) && !TryProbe(!preferUp, cpuUtilization))
        {
            Settle();
        }
    }

    private bool TryProbe(bool up, double cpuUtilization)
    {
        if (up)
        {
            if (_triedUp)
            {
                return false;
            }

            _triedUp = true;
            int candidate = _origin + 1;

            // The processor count is inserted into the ladder and can sit just below a standard rung (10 then 12).
            // A step that small cannot clear the oversubscription threshold even when throughput scales linearly, so
            // probe the next rung that is at least a standard ladder step away instead.
            while (candidate + 1 < _ladder.Length
                && _ladder[candidate] > _processorCount
                && _ladder[candidate] * 3 < _ladder[_origin] * 4)
            {
                candidate++;
            }

            if (candidate >= _ladder.Length
                || (_ladder[candidate] > _processorCount && !(cpuUtilization < CpuSaturationThreshold)))
            {
                return false;
            }

            _current = candidate;
        }
        else
        {
            if (_triedDown)
            {
                return false;
            }

            _triedDown = true;
            if (_origin == 0)
            {
                return false;
            }

            _current = _origin - 1;
        }

        _state = ProbeState.Probing;
        return true;
    }

    private void Settle()
    {
        _current = _origin;
        _state = ProbeState.Settled;
        _settledWindows = 0;
        _reprobeInterval = _improvedSinceSettled
            ? SettledWindowsBeforeReprobe
            : Math.Min(_reprobeInterval * 2, MaxSettledWindowsBeforeReprobe);
        _improvedSinceSettled = false;
    }

    private int IndexAtMost(int value)
    {
        int index = 0;
        for (int i = 0; i < _ladder.Length; i++)
        {
            if (_ladder[i] <= value)
            {
                index = i;
            }
        }

        return index;
    }
}
