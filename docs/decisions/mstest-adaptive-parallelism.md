# MSTest adaptive parallelism (`Workers=auto`)

Status: experimental, opt-in, proposed in a draft PR.

## Problem

`Parallelize.Workers=0` means "one worker per logical processor". That saturates cores, but it does not
minimize wall-clock time on every machine and workload:

- CPU-heavy suites can run faster with fewer workers than processors (microsoft/testfx#1738 reported 16 workers
  beating 32).
- Suites that wait (async I/O, timers, sleeps, out-of-process calls) run faster with more workers than processors.
- Allocation-heavy or lock-heavy suites (Roslyn-like) have a non-monotonic, noisy landscape. A same-binary Roslyn
  `Rebuild` sweep (786 cases, one shared 32-logical-processor host) gave, in wall seconds for two runs of
  2/4/8/16/32 workers: net10.0 53.41/52.44, 48.89/46.28, 44.91/80.30, 37.55/45.26, 43.16/77.08 and net472
  78.55/111.75, 89.58/75.26, 47.81/61.45, 54.58/57.66, 71.37/167.12. The ranking flipped between runs and
  runtimes.

The request is a mode that picks a good worker count for the machine and workload, aiming at wall-clock time,
without changing `Workers=0`, positive fixed counts, or non-parallel behavior.

## Confirmed requirements

- Opt-in only. `Workers=0` stays `Environment.ProcessorCount`; positive counts stay fixed; `DoNotParallelize`
  tests and the non-parallel phase are unchanged.
- Preserve scope (method or class), exclusions, cancellation, failure reporting, exit codes, and run every test
  exactly once.
- No claim of optimality.

## Prior art and rejected alternatives

- **CPU-count formula** (microsoft/testfx#1738, closed as won't-do): no scalar of `ProcessorCount` is right for
  both CPU-bound and waiting workloads, so a formula only moves the problem.
- **Machine-wide budget across modules**: `dotnet test` with MTP runs modules in parallel
  (`MicrosoftTestingPlatformTestCommand.GetDegreeOfParallelism`, `Environment.ProcessorCount` by default), and
  orchestrators such as Roslyn's RunTests have their own caps. One test process cannot see the others, so this
  mode is explicitly **process-local**. A parent-coordinated budget is a separate SDK/orchestrator contract and
  future work, not a dependency of this mode.
- **Offline tuning from previous runs** (store the best count per assembly): needs persisted state and breaks
  on new machines; possible future work that could seed the online search.
- **Dedicated threads for synchronously blocking tests**: would make oversubscription cheaper for blocking
  workloads, but changes threading semantics; out of scope.

## Design

`Workers=auto` (runsettings `MSTest/Parallelize/Workers`, or `mstest:parallelism:workers` in
`testconfig.json`, case-insensitive) enables an online hill-climbing controller:

- The parallel phase starts `MaxConcurrency = min(chunkCount, 4 * ProcessorCount)` workers. Each worker waits on
  an `AdaptiveConcurrencyLimiter` slot before dequeuing a chunk and releases it when the chunk ends, so the limit
  only gates **new** chunks; lowering it never interrupts running tests and class-level chunks stay intact.
- A sampler reads the number of completed tests and the process CPU time every 50 ms and feeds the pure
  `AdaptiveParallelismController`, which has no clock, thread, or process dependency and is unit-tested
  deterministically.
- The controller starts at `ProcessorCount` and moves along a geometric ladder (1, 2, 3, 4, 6, 8, 12, 16, …).
  A window closes after at least 250 ms and max(8, 2 × limit) completed tests; the first window is warm-up.
  It probes the neighbor that CPU utilization points to (up if utilization < 75 %, otherwise down), and adopts it
  only if throughput improves by more than 10 % (25 % above the processor count, and only while the CPUs are not
  saturated; unknown CPU time counts as saturated).
- Once settled, it re-probes to follow workloads whose shape changes, with an interval that doubles after each
  fruitless re-probe (4 → 32 windows) and resets after a successful one.
- The dependency-graph scheduling path is not adaptive and keeps the fixed processor count.
- No public API: `ParallelizeAttribute.Workers` is an `int`, so `auto` is available only through runsettings
  and `testconfig.json`, which already override the attribute.

## Evidence

### Method

An external benchmark (100 classes × 10 methods, a deterministic heavy-tail duration in [1, 8] units per test),
consuming Release packages packed from this branch, run as the real MTP executable. Processor counts were
constrained with process affinity (inherited, so `Environment.ProcessorCount` shrinks too). Worker values were
interleaved within each repetition; three repetitions; median wall seconds. Workloads: `cpu` (spin), `async`
(`Task.Delay`), `block` (`Thread.Sleep`, method scope), `mixed` (CPU + async), `alloc` (allocation-heavy). All
runs reported 1 000 tests and exit code 0.

### Results

Median wall seconds (process start to exit). "Default" is `Workers=0` (32 or 8 workers). Change is auto vs default.

| CPUs | Workload | Default | Best fixed | `auto` | `auto` vs default |
|---|---|---|---|---|---|
| 32 | cpu | 4.60 | 4.36 (64) | 4.77 | +4 % |
| 32 | async | 8.35 | 5.42 (64) | 5.34 | -36 % |
| 32 | block (method scope) | 7.74 | 7.44 (64) | 7.76 | 0 % |
| 32 | mixed | 6.11 | 5.58 (64) | 6.44 | +5 % |
| 32 | alloc | 11.23 | 11.23 (32) | 11.56 | +3 % (runs spread 10.3-12.5) |
| 8 | cpu | 10.88 | 10.88 (8) | 11.17 | +3 % |
| 8 | async | 26.97 | 8.44 (32) | 14.34 | -47 % |
| 8 | block (method scope) | 27.13 | 18.51 (32) | 19.15 | -29 % |
| 8 | mixed | 16.86 | 11.77 (32) | 13.41 | -20 % |
| 8 | alloc | 9.97 | 9.42 (32) | 10.25 | +3 % |

Reading: `auto` removes most of the loss of `Workers=0` on waiting workloads (up to 2× faster), and costs about
3-5 % on CPU-bound or allocation-bound runs, which is the price of probing. It does not reach the best fixed
count when the best count is far from the processor count and the run is short (8 CPUs, async: the climb from 8
to 32 takes a significant part of a 10-second run).

### Limits

- One shared, noisy Windows host; three repetitions; synthetic workloads. Not a statistical guarantee.
- Lock-contention runs (21-43 s for the same configuration) were too noisy to rank and were dropped.
- Roslyn was not run with this branch; its landscape suggests that within-run hill climbing cannot reliably find
  the best level when run-to-run variance exceeds the differences between levels.

## Decision

Ship as an opt-in, experimental, process-local mode in a draft PR, positioned as "good for waiting workloads,
close to `Workers=0` elsewhere", and gather feedback before considering it as a default.
