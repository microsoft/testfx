# MSTest adaptive parallelism (`Workers=auto`)

Status: not pursued. Evaluated in microsoft/testfx#13133 over four evaluation rounds (below); none justified
continuing, so no product code was merged. The full implementation, including its unit and acceptance tests, is
preserved at commit `062f51cba0c8c144cf67310733e86ac50c7945eb` (branch
`dev/amauryleve/mstest-adaptive-parallelism-archive` on the Evangelink/testfx fork). Class and file names
below refer to that commit.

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

### Second evaluation round (after review fixes)

After fixing three review findings (a slot leak when cancellation raced a grant, adaptive workers losing the STA
apartment after queuing, and a ladder that skipped non-ladder processor counts such as 10), the evaluation was
repeated with real MSTest suites from this repository and more kinds of synthetic tests. 285 runs, all with the
expected test count and exit code 0. Median wall seconds, default is `Workers=0`:

| Workload | CPUs | Default | `auto` | `auto` vs default | Best fixed measured |
|---|---|---|---|---|---|
| MSTest.Analyzers.UnitTests (real, 3346 Roslyn compile-heavy tests) | 32 | 46.4 | 51.5 | +11 % | default |
| MSTest.Analyzers.UnitTests | 8 | 70.9 | 73.1 | +3 % (runs spread 57-110 s) | default |
| MSTest.SourceGeneration.UnitTests (real, 331 generator tests) | 32 | 6.96 | 6.89 | -1 % | default |
| MSTest.SourceGeneration.UnitTests | 8 | 8.85 | 9.16 | +3 % | default |
| cpu | 32 / 8 | 4.00 / 10.25 | 3.94 / 10.29 | about 0 % | |
| alloc | 32 / 8 | 9.33 / 9.80 | 9.50 / 9.87 | +1-2 % | |
| tiny (scheduling overhead) | 32 / 8 | 0.78 / 0.82 | 0.78 / 0.83 | +1-2 % | |
| file I/O (write-through) | 32 / 8 | 3.17 / 4.22 | 3.14 / 4.30 | about 0 % | 3.62 (32 workers, 8 CPUs) |
| process spawn | 32 / 8 | 10.7 / 14.1 | 10.4 / 13.9 | -2-3 % | |
| async | 32 / 8 | 8.22 / 26.8 | 5.22 / 11.4 | -37 % / -57 % | 5.4 (64) / 8.4 (32), first round |
| sync-over-async | 32 / 8 | 4.83 / 15.2 | 3.88 / 10.6 | -20 % / -30 % | 3.16 (64) / 5.74 (32) |
| blocking sleeps, method scope | 32 / 8 | 7.47 / 26.4 | 7.43 / 18.8 | -1 % / -29 % | 18.5 (32, 8 CPUs), first round |
| mixed CPU + blocking | 32 / 8 | 5.87 / 16.9 | 6.02 / 14.7 | +3 % / -13 % | 11.8 (32, 8 CPUs), first round |
| phase change (CPU classes, then async classes) | 32 / 8 | 5.81 / 16.7 | 5.35 / 10.7 | -8 % / -36 % | 4.08 (64) / 7.16 (32) |

Findings:

- On the real, Roslyn-based suites, the closest available proxy for the motivating Roslyn `Rebuild` scenario,
  `auto` showed no reliable gain over `Workers=0`; in this round it was slower in every Analyzers run on 32 CPUs.
- `auto` wins only for suites dominated by waiting (async, sync-over-async, sleeps). There a fixed `Workers` of two
  to four times the processor count is faster still, and `auto` varies much more between runs.
- Everywhere else it is within a few percent of `Workers=0`.

### Third evaluation round: this repository's acceptance suites

The MSTest and MTP acceptance hosts were built against this branch's adapter and run on one 32-logical-CPU Windows
machine, interleaving configurations. The MSTest suite ran in full. The MTP suite ran in full except for
`Invoke_TestTarget_With_Incompatible_Arch`, which was filtered out because it hangs on this x64 machine regardless of
the configuration. Workers were set through `--config-file` (`mstest.parallelism.workers`). The first run of each
suite was a discarded warm-up. Every run exited with code 2 because of the failures listed below. Wall seconds per run:

| Suite (tests) | `Workers=0` | `auto` | `Workers=64` (2 x P) | Parallel phase: 0 / auto / 64 | `[DoNotParallelize]` serial tail |
|---|---|---|---|---|---|
| MSTest acceptance (1683) | 1121, 1134 | 1148, 1108 | 1091 | 659-664 / 627-667 / 593 | 460-495 s (42 %) |
| MTP acceptance (1336) | 815, 760 | 779, 764 | 745 | 360-383 / 359-373 / 322 | 398-430 s (53 %) |

- Every run executed the same tests (1683 MSTest, 1336 MTP). They were not all green:
  - MSTest: `TestDataSourceFromAppConfig` failed in every run and every configuration (1 failed, 1626 passed,
    56 skipped).
  - MTP: `Trx_WhenReportTrxAndResultsDirectoryAreSpecifiedWithArtifact_ArtifactIsCopiedUnderRelativeResultsDirectory`
    (net462) failed in every run and every configuration (1 failed, 1303 passed, 32 skipped).
  - The second MSTest `auto` run had 5 failures instead of 1. The extra 4 were three
    `TestOutcomeShouldBeRespectedCorrectly` cases (AotSourceGeneration) and
    `WindowTest_WhenLauncherExitsBeforeChildWindow_DiscoversAndStopsChild` (net10.0-windows).
  - Those extra 4 match two pre-existing test-infrastructure races: `TestHost.LocateFrom` enumerating a folder while
    a sibling case writes `Deploy_*`, and a PID-file race inside a generated WindowsUIAutomation asset. Neither
    involves the scheduler, but this is a single occurrence and was not reproduced further.
- `auto` is indistinguishable from `Workers=0` (within run-to-run noise of about 50 s). A single `Workers=64` run
  was 3-5 % faster on wall time.
- The acceptance hosts also cap concurrent child processes at the processor count (`CommandLine.MaxOutstandingCommands`),
  which limits what any worker count above P can gain.
- About half of the wall time is the serial phase for `[DoNotParallelize]` classes (largest: `PartitionTests` about
  214 s, `TrxTests` about 124 s, `AzureDevOpsLivePublishingTests` about 74 s). No worker-count policy can shorten it.
  Narrowing those classes' isolation, for example per shared asset, is a larger lever for these suites.

### Fourth evaluation round: thread-pool interference and variants

Question: does the .NET thread pool's own thread injection (it adds threads gradually above its minimum, which
starts at the processor count) hide the benefit of higher limits from the controller? Variants were switched by
internal environment variables on the same binaries (patches kept outside the repository):

- V0: the controller as described above.
- V1: V0, plus `ThreadPool.SetMinThreads(limit + P)` whenever the limit rises, restored at the end.
- V2: V1, plus discarding the first window after each limit change (settling).
- V3: V2, plus remembering the best level per assembly and processor count in a file. The next run starts there,
  settled, and re-probes after 16 windows. "Cold" is the first run, "warm" the next.
- V4 (added after V1 cost about 5 % on Roslyn `Rebuild`): V1, but the minimum is raised only while the limit is
  above the processor count.
- Controls: fixed 2×P and 4×P, and 4×P with the thread-pool minimum raised to the worker count plus P ("4×P+min").

The method was the same as above (median and range of 3 interleaved runs, Windows, 32 logical CPUs, 8 by affinity).
The real suites were MSTest.Analyzers.UnitTests, MSTest.SourceGeneration.UnitTests and Roslyn `Rebuild`. `Rebuild`
was run as a copy of its net10.0 test output with this branch's MSTest and MTP assemblies swapped in, using method
scope like its `[assembly: Parallelize]`. Every run of a suite reported the same test count and outcome except for
three: one analyzers V1 run and one shipped-V4 analyzers run (one and two failures), described below.

Median wall seconds (range); P = processor count:

| Workload | P | `Workers=0` | 2×P | 4×P | 4×P+min | V0 | V1 | V2 | V3 cold | V3 warm |
|---|---|---|---|---|---|---|---|---|---|---|
| block | 32 | 7.45 | 7.25 | 7.25 | **2.79** | 7.25 | 4.04 | 4.64 | 4.67 | 4.37 |
| block | 8 | 27.8 | 18.2 | 18.7 | **7.54** | 21.8 | 9.35 | 9.55 | 9.88 | 7.47 |
| async | 32 | 8.23 | 5.33 | **3.64** | 3.58 | 6.45 | 5.38 | 6.24 | 5.87 | 5.31 |
| async | 8 | 27.5 | 15.3 | **8.26** | 8.23 | 14.2 | 13.6 | 14.6 | 11.3 | 9.02 |
| mixed | 32 | 5.86 | 5.46 | 4.49 | **3.43** | 6.08 | 4.22 | 5.66 | 5.61 | 5.82 |
| mixed | 8 | 16.9 | 11.7 | 11.3 | **6.07** | 11.9 | 7.93 | 11.3 | 11.3 | 8.76 |
| cpu | 32 / 8 | 7.04 / 10.5 | 4.86 / 10.4 | 5.35 / 10.4 | 4.91 / 10.2 | 5.38 / 10.5 | 6.73 / 10.7 | 4.43 / 13.8 | 5.02 / 13.8 | 5.17 / 10.5 |
| alloc | 32 | **9.43** | 9.36 | 9.61 | 10.87 | 9.55 | 9.50 | 9.44 | 9.51 | 9.43 |
| SourceGeneration | 32 | **6.32** | 6.59 | 6.34 | 8.12 | 6.42 | 6.20 | 6.29 | 6.32 | 6.60 |
| Analyzers | 32 | 50.6 (44.5-57.3) | 52.5 | 50.0 | 59.9 | 46.4 | 54.2 (50.8-69.5) | 59.5 | 51.7 | 51.5 |
| Roslyn `Rebuild` | 32 | **35.1** (34.4-35.4) | 39.0 | 38.4 | 53.1 | 34.9 | 36.9 (36.4-37.0) | 36.3 | 35.5 | 35.6 |

The `cpu` cells at 8 CPUs and the Analyzers cells had outliers of up to 3× from host noise. Compare the minima and
the paired runs there, not single values.

V4 on the same binaries (`Workers=0` in parentheses): block 4.12 / 9.73 (7.48 / 26.4) at P = 32 / 8, mixed
4.79 / 7.36 (5.84 / 16.8), async 6.38 / 11.6 (8.20 / 26.9),
SourceGeneration 6.43, `Rebuild` 35.7 (V0 36.0, V1 36.5). A clean V4 implementation (no knobs, with deterministic
unit tests for the thread-pool scope) was then validated as `Workers=auto`. It reproduced those wins (block 4.18 /
10.3 against 7.48 / 26.4 for `Workers=0`) but not on MSTest.Analyzers.UnitTests:

| MSTest.Analyzers.UnitTests, 32 CPUs, 5 interleaved runs | Median | Runs |
|---|---|---|
| `Workers=0` | 48.3 | 45.3, 46.0, 48.3, 51.2, 66.9 |
| V0 (as implemented) | 47.8 | 46.5, 47.0, 47.8, 50.6, 54.1 |
| V4 | 53.0 | 50.4, 51.9, 53.0, 53.5, 59.1 |

In an earlier 3-run validation, V4 measured 64.6 s against 49.1 s for `Workers=0`. In this suite the controller
climbs to 48-96 because CPU utilization stays under 75 %. Without the thread pool's throttling, that
oversubscription now really happens, and it costs time.

Findings:

- **The interference is real and large for synchronously blocking tests.** Without raising the thread-pool minimum,
  even a fixed 4×P is no faster than `Workers=0` for blocking tests (7.25 against 7.45 s); with it, 2.6× faster.
  This also means that today a fixed `Workers` above the processor count barely helps blocking tests. Users can get
  the benefit without any MSTest change: the `ThreadPoolMinThreads` MSBuild property,
  `System.Threading.ThreadPool.MinThreads` in runtimeconfig, or `DOTNET_ThreadPool_ForceMinWorkerThreads`. Verified
  on the blocking workload with `Workers=128` on P = 32: 7.41 s without the minimum and 3.47 s with 160 (two runs
  each).
- Async waits do not hold threads, so they are unaffected: fixed 4×P is the best there, with or without the minimum.
- Settling (V2) never helped and slowed the climb (mixed: 5.66 against V1 4.22). Cross-run memory (V3) helps only
  when the cold run already found the right level, and it copies the cold run's mistakes (mixed at 32: warm 5.82
  against V1 4.22). It also adds persisted state.
- A fixed oversubscription default is ruled out. 4×P+min is the fastest on every waiting workload, but costs 15 %
  (alloc), 28 % (SourceGeneration) and 51 % (`Rebuild`) on CPU-heavy suites. Plain 2×P and 4×P (no thread-pool
  minimum) cost less there (`Rebuild` about 11 % and 9 %, SourceGeneration about 4 % and 0.3 %), but barely help
  blocking tests.
- No variant showed a reliable gain over `Workers=0` on any real suite measured (Analyzers, SourceGeneration,
  `Rebuild`, and earlier the acceptance suites). Some adaptive medians were lower (Analyzers V0 46.4 against
  50.6 s, `Rebuild` V0 34.9 against 35.1 s), but within run-to-run noise: a 5-run repeat on Analyzers gave V0
  47.8 against 48.3 s.   V1 and V4 have the largest adaptive wins on waiting workloads, with neither consistently ahead of the other, but V4 regresses the compile-heavy Analyzers suite by about 10-30 %
  and V1 costs about 5 % on `Rebuild`, so no variant clearly wins.
- Failures seen: one analyzers V1 run (8 CPUs) and one shipped-V4 analyzers run (32 CPUs) failed one and two tests.
  The V4 failures were `GlobalConfigGeneratorContinuationTests` cleanup races (`UnauthorizedAccessException` deleting
  a directory that still holds `MSTest.Analyzers.dll`); the V1 failure output was not kept. Neither recurred in
  repeated runs, and test counts were unchanged. Higher concurrency exposes test-isolation races like these, which
  is a risk for any oversubscribing default.

## Decision

Drop `Workers=auto`, the within-run adaptive controller. After four rounds, no variant showed a reliable gain over
`Workers=0` on any real suite (differences in medians stayed within run-to-run noise). The variant that fixes the thread-pool interference (V4) is faster than `Workers=0` on waiting workloads
(1.2-1.3× for mixed and async on 32 CPUs, 1.8× for blocking on 32 CPUs, 2.3-2.7× on 8 CPUs), but
regresses the compile-heavy Analyzers suite by about 10-30 %, so making the throttling go away also makes wrong
climbs expensive. The controller also adds non-trivial concurrency code (three correctness issues were found in
review). Settling and cross-run memory did not change this.

A fixed oversubscription default is also rejected. Plain 2×P or 4×P costs CPU-heavy suites up to about 11 %
(`Rebuild`) and barely helps blocking tests. Adding the thread-pool minimum (4×P+min) fixes blocking tests but
costs CPU-heavy suites 15-51 %.

Simpler directions for waiting-dominated suites, in order of cost:

- Document today's recipe: set `Workers` to two to four times the processor count. For synchronously blocking
  tests, also raise the thread-pool minimum to about the worker count plus the processor count (`ThreadPoolMinThreads`
  MSBuild property, `System.Threading.ThreadPool.MinThreads`, or `DOTNET_ThreadPool_ForceMinWorkerThreads`).
  Without the minimum, a higher `Workers` barely helps blocking tests.
- Optionally, a follow-up opt-in setting that makes MSTest raise the thread-pool minimum to the fixed worker count
  when it exceeds the processor count. It must stay opt-in, because it changes what an existing positive `Workers`
  value costs (4×P+min was 51 % slower on `Rebuild`).
- Cross-run tuning (best count per assembly and machine from recorded wall times) and a parent-coordinated budget in
  `dotnet test` and orchestrators remain the only candidates for "best count on every machine". Each is a separate
  design with its own state or protocol contract.
