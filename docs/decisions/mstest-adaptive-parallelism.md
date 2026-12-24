# MSTest adaptive parallelism (`Workers=auto`)

Status: not pursued. Evaluated in a draft PR; the second evaluation round (below) did not justify continuing.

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
  `auto` never beat `Workers=0` and was slower in every Analyzers run on 32 CPUs.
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

## Decision

Do not continue the within-run adaptive controller. Its only clear benefit, for waiting-dominated suites, is
available today and larger by setting a fixed `Workers` above the processor count, while it adds non-trivial
concurrency code (three correctness issues were found in review) and gives nothing for compile-heavy suites like
Roslyn. More promising directions for "the best count on every machine":

- Document that waiting-dominated suites benefit from `Workers` greater than the processor count.
- Cross-run tuning: record per-assembly wall time per worker count and pick the best on later runs on the same
  machine, which tolerates the run-to-run noise that defeats a search inside one run.
- A parent-coordinated budget in `dotnet test` / orchestrators, so concurrently running modules do not
  oversubscribe the machine together.
