# Weekly mutation coverage

## Problem and contract

Run a daily subset of source projects, covering every enabled mutation module
over seven days. Manual dispatch defaults to all days concurrently so partition
sizes can be measured immediately. Every source project with compiled
production code is a module. Only six projects are excluded: five without their
own compiled code (packaging, meta-package, SDK, type-forwarding facade) and the
out-of-process packaged-app controller executable. Each exclusion pins its C#
file inventory so new code cannot silently escape.

The manifest owns project-to-test mappings, weekday assignments and shard counts.
Each shard retains the module's complete test set and existing mutation exclusions.
Shards partition evaluated MSBuild `Compile` items, including linked sources, by
a stable hash of repository-relative physical paths. Each source file belongs to
exactly one shard; changing the shard count requires a fresh measurement.
Generated sources added during compilation are not partition inputs.

GitHub Actions runs isolated checkouts with fail-fast disabled and at most twenty
concurrent mutation jobs. Daily reports aggregate only the selected day's shards,
all at one source SHA. Missing, canceled, unsuccessful or mismatched results fail
the aggregate; no cross-day score combines different source revisions. The
ServerMode improver retains its original artifact and logical module identity:
publish its combined JSON only when every client shard succeeded at the same SHA.
Cancellation must not be reported as successful coverage.

## Research and experiments

- 2026-12-02: Existing configuration inventories all 43 source projects: 32 enabled
  modules and 11 explicit exclusions. The workflow runs everything on Sunday,
  limited to six concurrent jobs.
- Inspected [run 46227337275](https://github.com/microsoft/testfx/actions/runs/46227337275),
  source `0ddfcf6687abb04efa343d47ac922113c4a05658`: 28 modules succeeded;
  core MTP, ServerMode client and MSTest platform services reached six hours.
  Source generation lost its runner (exit 143), rather than failing a test.
  Core had 14,263 mutants to test, services 6,247 and client 2,120.
  Their logs also contain coverage-relay acknowledgement timeouts, so source
  partitioning alone is not proof of acceptable duration.
- Baseline: `python .github/scripts/test_mutation_testing.py`: 37 passed.
- Stryker's `FilePatternMutantFilter` matches physical full paths as well as
  relative paths; a downloaded real JSON report uses absolute physical paths.
  This supports exact file selection without guessing MSBuild `Link` aliases.
  Sources: [filter](https://github.com/stryker-mutator/stryker-net/blob/master/src/Stryker.Core/Stryker.Core/MutantFilters/FilePatternMutantFilter.cs),
  [mutate input](https://github.com/stryker-mutator/stryker-net/blob/master/src/Stryker.Configuration/Options/Inputs/MutateInput.cs).

- Review feedback: excluding 11 of 43 projects did not meet "cover all src
  projects". Six had mutable code: TestFramework.SourceGeneration,
  GlobalConfigsGenerator, MSTest.WinUI, MSTest.Uwp, Windows UI Automation and
  the packaged-app controller. The first five are now modules; the Windows ones
  run on `windows-latest`.
- UWP and UI Automation have no test project that references them. Tried: rely
  on the existing references (Stryker refuses to mutate an unreferenced
  project). Chosen: mutation-only aliased `ProjectReference` injected by
  `test/Directory.Build.targets` into one test host, gated on
  `MutationTestingReferenceHost`/`Project`.
- Tried the same injection for the packaged-app controller into
  `Microsoft.Testing.Extensions.UnitTests` on `net10.0-windows10.0.19041.0`
  (required by the controller). It built, but Stryker's initial run had 80
  unrelated failures (TRX file names embedding the Windows TFM, and many
  `ArgumentNullException`s under `dotnet <dll>`). No unit test calls the
  controller's only code, `Program.Main`, so every mutant would be uncovered
  anyway. Decision: exclude it with its `Program.cs` inventory pinned; its
  argument contract is in the mutated packaged-app module and the executable is
  exercised by packaged-app acceptance tests.
- Local Stryker 5.0.0 on `mstest-uwp` failed the initial run: three WinUI tests
  error with `ClassFactory cannot supply requested class`. Reproduced with
  `dotnet TestFramework.UnitTests.dll --filter-uid ...` (exit 2) while the
  apphost exe passes: Stryker's MTP runner launches `dotnet <dll>`, bypassing
  the apphost manifest that registers the self-contained WinAppSDK classes.
  Tried `test-case-filter` (ignored by the MTP runner) and
  `break-on-initial-test-failure: false` (Stryker then aborts claiming more than
  50% failing). Chosen: a `MUTATION_TESTING` define in mutation builds and
  `#if !MUTATION_TESTING` around only the activation-dependent tests. Rerun:
  1,896 tests, 9 mutants (4 ignored, 5 survived), exit 0.
- Live calibration exposed a linked-source filter defect: MSBuild's `FullPath`
  removes `../`, but Stryker matches the original `Compile.Identity` spelling.
  Client shard 1 created 3,506 mutants but selected only six executable mutants;
  its normalized filters silently excluded linked code. Preserve both normalized
  paths and evaluated identities in filters, hash only normalized physical paths,
  and normalize report keys before selecting/merging them. The initial sharded
  scores and timings are therefore not evidence of full linked-source coverage.
- The first Windows Actions run downloaded the pinned SDK but failed extraction.
  Git Bash put GNU tar ahead of Windows tar; reproduced locally with a small
  archive: Git tar rejects `Q:\...` as a remote host (exit 2), while native tar
  reads it (exit 0). Prepend `%SystemRoot%\System32` only to the Windows build
  subprocess's PATH; do not change Arcade or the pinned SDK.
- With SDK bootstrap fixed, UWP completed successfully on Actions. UI Automation
  built but its test host could not start: the injected WPF reference requires
  `Microsoft.WindowsDesktop.App` 10, absent from the repo-local runtime layout.
  Reproduced locally by launching the exact test DLL; only Desktop runtime 12
  was present. Install the matching Desktop runtime pinned by `global.json`'s
  core-runtime version for this module only, without modifying global runtimes.
- Source generation's exit 143 recurred in runs 46865178551 and 46884629627
  about 3.5 minutes into testing, followed by the runner shutdown signal: the
  hosted VM ran out of memory, not a test failure. A Linux container (Ubuntu
  24.04, 16 GB, 4 CPUs, same source, pinned Stryker, default concurrency)
  reproduced it. Long-lived MTP test hosts grew from 2.3 GB to 7-10.7 GB RSS.
  The cgroup OOM-killed hosts seven times, and Stryker logged six crashed
  servers and six timeouts. A gcdump showed only about 18 MB of live managed
  heap, while RSS was about 99% anonymous memory and stayed after a forced GC.
  The tests repeatedly create Roslyn metadata references over framework
  assemblies, whose images are read into native memory. glibc's dynamic mmap
  threshold then keeps those freed multi-MB blocks in heap arenas. Windows
  (concurrency 2) showed no growth.
  Setting `MALLOC_MMAP_THRESHOLD_=131072` on the Stryker step alone, the same
  container completed the whole module with exit 0. All 1,309 mutants were
  tested in 74.6 minutes: 1,308 were killed and one survived (score 99.92%).
  There were zero OOM kills, crashed servers or timeouts. Host RSS peaked at
  4.2 GB and the cgroup at 8.2 GB.
  The variable is inherited by the test hosts, ignored on Windows, and changes
  no mutants, filters or test selection.
- Platform-core calibration shards 1-7 hit the 340-minute Stryker limit (exit
  124) without reports. Every shard first captured per-test coverage for 5,038
  tests in the core and self-examples hosts, which took about 5h20m: 3,801 tests
  waited the full 10-second "coverage relay ack" timeout and were marked
  Dubious. Server-mode-client showed the same stall (303 of 606 tests) but
  finished. Adding shards cannot help because each shard repeats the capture.
  Stryker 5.0.0's MTP runner offers `perTestInIsolation`, which restarts the
  host per test and reads coverage without the relay. Both modules now set the
  manifest's `coverageAnalysis` to that mode.
- In the [December 14](https://github.com/microsoft/testfx/actions/runs/49217300599)
  and [December 21](https://github.com/microsoft/testfx/actions/runs/50732833376)
  scheduled runs, core shards 1-4 completed coverage capture but hit the
  340-minute mutation deadline without reports; shards 5-8 finished. The
  December 21 shard artifacts recorded exit 124. Shards 1 and 2 had fewer
  eligible mutants (1,209 and 1,213) than any successful shard, and their logs
  contained JSON-RPC disconnects while stopping mutated test hosts. Shard 2
  also logged invalid JSON frames. Pin Stryker 5.2.0 to replace its
  [handwritten RPC client](https://github.com/stryker-mutator/stryker-net/pull/3837),
  remove [contention when reading the active mutant](https://github.com/stryker-mutator/stryker-net/pull/3917),
  and base [timeouts on individual tests' durations](https://github.com/stryker-mutator/stryker-net/pull/3957)
  instead of the suite average. Keep the existing eight shards, coverage mode,
  test projects, and deadlines. The smaller failed shards show that mutant
  count alone does not explain the stalls.
- A wire replay confirmed that MTP ignores `testCases`, but a paired probe
  against the Linux `net10.0` mutation build of `MSTest.SelfRealExamples.UnitTests`
  at `c634ef8890ed8c196adc009d4ef83a4745385375` did not reproduce that behavior
  with the published 5.0.0 runner. Both versions discovered 24 tests and ran
  only the requested base `VirtualTestMethodInBaseAndDerived` case (exit 0).
- A paired duration probe used the published runner assemblies and the same
  Linux `net10.0` mutation build of `Microsoft.Testing.Platform.UnitTests`.
  Both versions discovered 5,124 tests and passed the two selected
  `TaskExtensionsTests` cases. Stryker 5.0.0 assigned the same 1,479 ms estimate
  to `TimeoutAfterAsync_Succeeds` and `CancellationAsync_Cancellation_Succeeds`
  (probe exit 1); 5.2.0 retained their individual durations of 2,061 ms and
  45 ms (probe exit 0). This verifies the changed duration input to Stryker's
  timeout calculation, not the cause of every hosted stall.
- A scoped Linux `platform-core-2` run used the generated solution and both
  real `net10.0` hosts with `perTestInIsolation`. Using only
  `CompositeTestExecutionFilter.cs` and three related test classes, Stryker
  5.2.0 captured 31 tests and finished in 419 seconds (exit 0). The workflow's
  `record-module` and `check-module` accepted its report: all 11 executed
  mutants were killed, each with a killing test ID, and none timed out. The
  source and test filters were local validation overrides, not CI changes.
- The full `platform-core-2` configuration, with both test projects and
  eight local workers, captured all 5,148 tests in 48 minutes and finished in
  5,389 seconds (exit 0) on the same Linux build. The shard gate accepted the
  JSON report. It recorded 801 killed, 295 survived, 30 timeouts, 92 runtime
  errors, and five pending mutants. Mutated test hosts still produced
  transport errors, but the campaign finished and reported them instead of
  hitting the overall deadline without a report. This comparison uses the
  current base and a local Linux runner, not the exact December 21 checkout
  and runner. Shards 1, 3, and 4 and the hosted aggregate remain unverified
  with this pin.

## Alternatives and decision

Keep the existing project inventory rather than creating seven drifting workflows.
Use one daily schedule and a day selector shared by planning and aggregation.
Start with eight core shards and four each for services and client; retain other
modules intact. Hashing files is simpler and automatically includes new/linked
files; unlike directory lists, it cannot silently miss a new directory. It does
not balance runtime or split a single large file. Tune counts from actual runs.
Directory or text-span partitions remain untried alternatives if hashing leaves
hotspots. Do not filter tests merely to make measurements faster.

## Validation and demonstration

The consuming surface is Actions' matrix and uploaded JSON/HTML artifacts, not
a shipping product/package. Focused Python tests cover weekday selection,
all-week completeness, shard disjointness including linked files, scoped result
counts, partial aggregation and the legacy artifact. Actionlint checks workflow
wiring. Real Actions measurements remain necessary to establish runtime balance
and Stryker/MSBuild integration; configuration tests cannot establish that.

The ServerMode-only improver is a downstream consumer of the existing legacy
artifact. Daily runs that do not select it produce `artifactStatus: not-scheduled`
and explicitly noop without editing the monthly issue. A manual improver run
searches the latest 30 completed main-branch runs for a ServerMode-eligible run,
not merely yesterday's unrelated project group. Old run titles remain supported.

### Monthly results issue (all modules)

Results were only visible as step summaries and 30/90-day artifacts, and the
improver's monthly issue (for example #12166) covers ServerMode only. A
deterministic `monthly-report` job in `mutation-testing.yml` now feeds one
`[mutation-testing] Monthly Report YYYY-MM` issue (Issue Type `Task`, labels
`type/automation` and `type/test-gap`) from every `main` run, including partial
ones. Each module keeps its newest result of the month (by run creation time,
then ID); a failed module keeps its last successful counts and is listed as an
action. Failed reruns link to the failed attempt separately from the successful
attempt whose counts they retain. The aggregate records the attempt that
produced its artifact, so retrying only the publisher preserves that provenance.
Older artifacts without an attempt link to the run without claiming one.
Older attempts cannot replace newer run-history entries. The latest aggregate's
shard layout determines which measurements count; stale layouts cannot restore
obsolete shard results. On first reading an older state without layout data,
keep the run history but rebuild measurements from layout-aware aggregates.
State lives in a hidden marker in the issue body, so no extra storage is needed.
Only issues authored by GitHub Actions are read, updated, reopened, or closed.
The previous month's report is closed when the next one opens.

Alternatives: widening the agentic improver to all modules would spend AI
credits on pure aggregation and mix reporting with PR authoring; a comment per
run would bury the current picture. A separate title prefix keeps the improver's
issue untouched. Focused tests cover merge, rerun deduplication, stale-run
ordering, failure retention, rendering, state round-trip and `gh` calls; three
in-memory mutants of those guards each fail them. Rendering run 48233785192's
real artifact produced 8/37 modules at 63.77% with repository-relative hotspot
paths. Live issue creation and the Issue Type mutation are unverified until the
first scheduled `main` run.

### Executed configuration evidence (2026-12-02)

Base: `ed36a5a55b4446f1e003fe5b0d693de7348c8166`. Tested Python source SHA-256:
`5F50BED0ACB951FFA2818F4A662CD5A882591B56040AF07C26EE1EEE138AB58D`;
test source SHA-256:
`1CA6A5571CACF55E016E8D34E36864E955C209119DEDD1583BBF16926C912E5E`.

- `python .github/scripts/test_mutation_testing.py`: exit 0, 46 tests passed.
- `actionlint .github/workflows/mutation-testing.yml`: exit 0.
- Task-local, checksum-verified gh-aw **v1.2.2**:
  `gh-aw-v1.2.2.exe compile mutation-test-improver --strict --no-check-update`:
  exit 0; generated diff contains metadata/description changes only, no action
  pin changes. The user-installed compiler is older and was not upgraded.
- `python .github/scripts/check_action_pins.py`: exit 0, 3,096 references
  across 63 files checked. `git diff --check`: exit 0.

**Test-value evidence:** an isolated in-memory counterfactual harness loaded
the unchanged tests and replaced only one production function at a time.
The same two tests executed in all four runs (no skips). Correct/ignore-day/
drop-linked/correct exits were 0/1/1/0.

| Contract / exact test | Executed counterfactual | Observation |
| --- | --- | --- |
| `test_weekly_rotation_covers_each_shard_once` | Wrap `enabled_modules(manifest, day)` to always call the original with `day="all"`. | Detected: each day's exact project-set assertion fails, then the weekly cardinality assertion fails. Correct implementation passes. |
| `test_shard_files_are_stable_disjoint_and_include_linked_sources` | Wrap `shard_files` to discard Compile items whose physical path contains the `Shared` directory. | Detected: the independently enumerated expected file set is missing 20 linked files. Correct implementation passes. |
| `test_daily_aggregate_does_not_require_other_days`, `test_shard_reports_and_legacy_merge_preserve_identity_without_double_counting`, `test_prepare_improver_skips_intentionally_unselected_groups` | No paired fault executed for these contracts. | Green configuration evidence only; real Actions/Stryker validation remains required. |

Harness SHA-256:
`4F04C8C460C24DC992AFE7D4949AE1C73F76F287289F3A9592176D664116B453`.
It invoked those two named unittest methods with production-function wrappers;
no repository source, test assertions, SDK or shared cache was changed.
Python unittest remains sequential and each fixture owns its temporary directory.
Actions jobs own separate checkouts; no test-assembly scheduling was changed.

### Live calibration launch

Dispatched `gh workflow run mutation-testing.yml --ref
dev/amauryleve/weekly-mutation-coverage -f day=all` on 2026-12-02:
[run 46865178551](https://github.com/microsoft/testfx/actions/runs/46865178551)
uses source `ff1e970658f83b4f84eff28787d519f39d749a90`.
The plan passed and created all 45 mutation jobs. At 10:55 UTC, twenty jobs
were running and twenty-five queued. ServerMode client shards 1/4 and 4/4
successfully built, evaluated real MSBuild Compile items and generated their
Stryker configuration; their mutation steps were running. Unsharded CTRF,
JUnit and OpenTelemetry jobs also passed configuration and entered mutation.
These observations establish startup, not completed mutation reports or balanced
runtime. The remaining timings and aggregate artifact are pending this run.
This evidence-only follow-up does not change the running workflow's source.

### Calibration corrections

The expanded manifest at `f1a81c983166f0f37562de1d67286401e9fb25ae`
has 37 modules, 50 shards and six inventoried exclusions.
`python .github/scripts/test_mutation_testing.py` passed all 49 tests.
A normal `build.cmd -projects
test\UnitTests\TestFramework.UnitTests\TestFramework.UnitTests.csproj`
succeeded; the WinUI apphost with
`--treenode-filter "/*/*/WinUIExtensionTests/*"` executed six tests, all passing.
This confirms the mutation-only exclusions do not remove normal WinUI coverage.

The first calibration uploaded 28 module reports before it was superseded.
One source-generation job lost its runner (exit 143); core shards were still
running after roughly 90 minutes. Those sharded measurements are invalidated by
the linked-path defect described above. The queued full run
[46871044942](https://github.com/microsoft/testfx/actions/runs/46871044942)
and the first calibration were canceled rather than spending more runner time
on known-defective filters. The separate Sunday validation run
[46883231508](https://github.com/microsoft/testfx/actions/runs/46883231508)
exposed the Windows SDK extraction failure and was also superseded.

**Test-value evidence:** retained two new tests against production state
`f1a81c983166f0f37562de1d67286401e9fb25ae`:
`test_create_config_retains_linked_source_spellings` failed because the raw
linked-path filter was missing; `test_record_module_preserves_linked_source_mutants`
failed for both Linux and Windows path spellings because the selected report was
empty. The same complete 51-test command then passed after the filter/accounting
fix (red exit 1, three assertion failures; green exit 0, no skips).
Tests own temporary directories, remain sequential, and do not change shared
process state or test-assembly scheduling. Native-tool PATH selection was
checked through the same Git Bash/`cmd.exe` boundary: native tar is first.
Actionlint and the action-pin audit also passed after the workflow correction.

Corrected full calibration:
[46884629627](https://github.com/microsoft/testfx/actions/runs/46884629627),
source `ebb17edfce05affb4f12f713750b5cc4392d03c1`. The planner created all
50 shards and twenty ran concurrently. A replay of its predecessor's actual
client Compile items through the corrected planner assigned all 114 sources
exactly once, including 91 linked identities; every original Stryker path now
matches an exact generated filter. This establishes filter coverage, not kills.

Separate Windows check:
[46884661834](https://github.com/microsoft/testfx/actions/runs/46884661834),
same source. Uploaded reports confirm UWP passed in 151 seconds (five survived,
four ignored), and WinUI passed in 202 seconds (three killed, six timed out,
three survived, 38 uncovered, nine compile errors and 25 ignored).
UI Automation exposed the missing Desktop runtime described above.
After installing the pinned Desktop runtime locally, the same Stryker command
completed with exit 0: 1,896 tests, 80 mutants (61 survived, 18 ignored, one
compile error). This is an execution baseline, not evidence that these projects
have adequate mutation scores. The full calibration remains in progress;
partition balance and the combined legacy artifact are not yet verified.

UI Automation reproduction used the generated solution/config for
`windows-ui-automation`, `MutationTesting=true`,
`MutationTestingTargetFramework=net10.0-windows10.0.18362.0`,
`MutationTestingReferenceHost=TestFramework.UnitTests`,
`MutationTestingReferenceProject=src/MSTest/TestFramework.Windows.UIAutomation/TestFramework.Windows.UIAutomation.csproj`,
and `DOTNET_ROOT`/`PATH` pointing to the checkout's `.dotnet`:

```powershell
.\build.cmd -binaryLog -projects MutationTesting.generated.slnx
.\.dotnet\dotnet-install.ps1 -Runtime windowsdesktop -Version 10.0.15 -InstallDir .\.dotnet -NoPath
.\artifacts\tools\stryker\dotnet-stryker.exe --config-file artifacts\mutation-testing\windows-ui-automation\stryker-config.json --solution MutationTesting.generated.slnx --project TestFramework.Windows.UIAutomation.csproj --target-framework net10.0-windows10.0.18362.0 --output artifacts\mutation-testing\windows-ui-automation --skip-version-check --log-to-file
```

Build and final Stryker exits were both 0; before the runtime installation the
same test DLL failed to launch because Desktop framework 10 was missing.

Latest Windows confirmation:
[46888036772](https://github.com/microsoft/testfx/actions/runs/46888036772),
source `f904a58326cd6d121eb960bfbcdb659e281c1501`. The uploaded UI Automation
module result confirms exit 0 in 156 seconds, with exactly the same 80-mutant
status counts as the local run. UWP also passed on this revision.
The full calibration remains on `ebb17edfce05affb4f12f713750b5cc4392d03c1`;
its unaffected Linux measurements remain useful, but its UI Automation job
does not contain the Desktop-runtime fix. Do not combine these revisions into
a complete aggregate or claim a full green calibration.

### Scheduled-run mutation score follow-up (2026-12-15)

The linked scheduled run [49070119035](https://github.com/microsoft/testfx/actions/runs/49070119035)
used source `6a05f18b37ec03f3a7f220cf98520ead87b1e848`. Its downloaded module
artifacts report UI Automation at 0% (61 survived, 18 ignored, one compile
error), WinUI at 18.75% (three killed, six timed out, three survived, 36 with
no coverage, nine compile errors and 25 ignored), and UWP at 0% (five survived,
four ignored). The four ServerMode client shards range from 93.38% to 96.47%.

For UWP, the only production path in `UITestMethodAttribute.ExecuteAsync`
directly reads `CoreApplication.MainView`, which is available only in the UWP
app container; the injected `TestFramework.UnitTests` host cannot execute it.
The existing packaged UWP acceptance test
`ClassicUwp_ConsumesUapAssets_AndRunsPlainAndUiTestsThroughMtp` exercises the
real UI-dispatch path, but it does not load Stryker's mutated assembly. A local
Stryker run with the app-container statements ignored still left the whole-method
block mutant alive (one survivor, eight ignored, 0%). Moving the ignore directive
above the method ignored all nine mutants and produced no score, so that
experiment was rejected rather than reported as 100%.

Decision: keep the public constructor and real UWP dispatcher as the production
default, but inject the dispatcher as a per-instance delegate behind an internal
test constructor. Mutation-only friend access lets the existing `TestContainer`
unit-test assembly exercise `ExecuteAsync`'s result/exception orchestration;
only the private `CoreApplication.MainView` adapter remains excluded because it
requires the app container. Do not suppress the whole method or change the
scheduled score calculation. No shared mutable test state or parallel-safety
declaration is needed: the test engine is the sequential `TestContainer` engine.
An app-container-aware Stryker host remains an alternative, but is not part of
this bounded change.

The shipping producer is `src/MSTest/MSTest.Uwp`, packed as `MSTest.Uwp.dll`
inside `MSTest.TestFramework` 5.0.0. Its classic UWP asset targets
`uap10.0.16299`; the modern UWP asset targets the repository's .NET 10 Windows
TFM. The consumer boundary is
`ClassicUwpTests.ClassicUwp_ConsumesUapAssets_AndRunsPlainAndUiTestsThroughMtp`
in `test/IntegrationTests/MSTest.Acceptance.IntegrationTests/ClassicUwpTests.cs`.
Its three data rows (`MSTest.Sdk`, `MSTest`, `MSTest.TestAdapter`) build and
launch the packed application in a real UWP app container. Each row expects six
distinct passed tests, including `UITestMethod_RunsOnCoreWindowDispatcher`;
the generated consumer writes TRX, and its unique package identity is cleaned
up by the existing acceptance helper. Running all three rows is the selected
shipping-consumer check for the production-default dispatcher. The Windows App
Model preflight passed locally on 2026-12-15. On worktree
`5476c5526e04c75d18eb921edb31472acb639e63`
with the mutation follow-up changes present, `.\build.cmd -pack -c Release -bl`
exited 0 in 5m07s with no warnings or errors. The Release consumer restores
targeted `uap10.0.16299`; all three `project.assets.json` files resolve the
current `MSTest.TestFramework/5.0.0-dev`, `MSTest.TestAdapter/5.0.0-dev`,
`Microsoft.Testing.Platform/3.0.0-dev`, and
`Microsoft.Testing.Extensions.PackagedApp.MSBuild/3.0.0-dev` from the
acceptance fixture's isolated
`artifacts/tmp/Release/testsuite/DPNbk/.packages` cache.

The focused acceptance execution selected the three expected package rows in
`expected-tests.json`; the fresh outer TRX reports 3/3 passed, 0 failed, 0
skipped, and exit 0. Each generated UWP child TRX reports 6/6 passed,
including `UITestMethod_RunsOnCoreWindowDispatcher`. The `MSTest.Uwp.dll`
payload in `MSTest.TestFramework.5.0.0-dev.nupkg` and in all three
`_MtpPackageLayout` outputs has SHA-256
`BDFB811FF6A68D8725243DEDF0AA8666B5BE63A1B95DF09CAF2D509DA9AB326A`.

The relevant Release package provenance from
`artifacts/TestResults/Release/uwp-mutation-coverage-6a05f18b/package-provenance.json`
is:

| Package | Version | SHA-256 |
| --- | --- | --- |
| `MSTest.Sdk` | `5.0.0-dev` | `0A46D1CBAEFB8C992D1AE6306B3242EEBCDA611994C19233D82EE1E7487F43C8` |
| `MSTest` | `5.0.0-dev` | `45065EFB04580D6167B7DA9DC0364CB8C12FF1EBE73997F38E8BFAEF68090B39` |
| `MSTest.TestAdapter` | `5.0.0-dev` | `DA66D352A3E29EE9FCF005BB1041749C39B0B299DB2054FB56C33B606A03F585` |
| `MSTest.TestFramework` | `5.0.0-dev` | `A0F1EEC3E86C94321734E883F1A08E711D88A78AF9066FC0CCD0F1F60103860F` |
| `Microsoft.Testing.Extensions.PackagedApp.MSBuild` | `3.0.0-dev` | `50B35507A0E5F5D44252898D0AB510B1ACCF76820CA4F0091AAC8D33ADCEB6DD` |
| `Microsoft.Testing.Platform` | `3.0.0-dev` | `A6606DAD953C36E4E9B15889A9E58F9854F0DEFE3C72FF3447B41BA673C97161` |

The outer TRX, execution log, package provenance, generated assets, and child
TRXs are retained under `artifacts/TestResults/Release/uwp-mutation-coverage-6a05f18b`
and `artifacts/tmp/Release/testsuite`; these are local task artifacts, not
published reviewer-accessible attachments.

### Local mutation reruns (2026-12-15)

The follow-up worktree is based on
`5476c5526e04c75d18eb921edb31472acb639e63` with uncommitted task changes; these
are local Windows results, not a rerun of scheduled Actions run 49070119035.
The updated UI module reports have no surviving mutants: UWP had 10 killed and
5 ignored; WinUI had 35 killed, 3 timeouts, 9 compile errors and 35 ignored;
Windows UI Automation had 33 killed, 13 timeouts and 34 ignored. Stryker counts
timeouts as kills, so their absence of survivors is not equivalent to
assertion-backed kills.

The four ServerMode client shards each captured 697 tests. They scored
96.48%, 97.17%, 95.52% and 95.72%, respectively; combined Stryker score was
96.24% (1,949 killed, 48 survived, 32 no coverage and 98 timeouts). There were
also 5 runtime errors, 634 compile errors and 759 ignored mutants, which Stryker
excludes from its score. The Windows native suite passed 682 of 697 tests,
with 15 skipped and no failures. The new missing-`id` test passed and killed a
diagnostic-string mutant; a guard-removal mutant survived because the later
`BindRpcId` check throws the same exception and message. This is equivalent
behavior, not a missing contract assertion.

The scheduled ServerMode module runs on Ubuntu. WSL builds were attempted with
both the current SDK (`12.0.100-alpha.1.26609.104`) and the scheduled revision's
SDK (`12.0.100-alpha.1.26571.102`); both stopped on IDE0055 formatting
diagnostics in unchanged `IMessageFormatter.cs`. The historical SDK installed
successfully. The existing Windows-built managed `net10.0` test layout did run
under Linux `.NET 10.0.15`: 685 passed, 12 skipped, zero failed, including the
new missing-`id` test. This verifies runtime execution but not a Linux build or
Stryker score; those remain unverified. No filters or mutation exclusions were
changed to improve these local scores. The TRX and failed-build log are local
artifacts under
`artifacts/mutation-testing/server-mode-client-followup-final/linux/`.

### Review follow-up: comparison and conditional mutants (2026-12-16)

The earlier UI scores excluded four expression-level mutation groups that
contained real faults as well as equivalent variants. The review removed those
directives. The boundary-only variants remain enabled: WinUI's `>=` differs only
at the exact elapsed tick; UI Automation's forced `FromHandle` path still returns
null for a zero handle via the existing catch; `<` at exactly zero remaining
time can add a zero-length poll; and the two delay branches are equal at 50 ms.
None of these observations justifies suppressing the entire operator group.

The local WinUI rerun reported 36 killed, three timeouts, and one survivor
(97.50%). Stryker identified `StartupWaitCompletesOrReportsThreadExitAndTimeout`
as one of the tests that killed the inverted `<` comparison; `>=` survived.

The local Stryker 5.0.0 Windows UI Automation rerun reported 35 killed, 16
timeouts, and three survivors (94.44%). The inverted discovery timeout was
killed. The forced-null valid-handle mutant and the forced full-budget delay
timed out in that campaign, not assertion-backed kills. The deterministic
`WindowPollDelay_UsesRemainingBudgetUpToThePollingInterval` test asserts both
sides of the cap directly without waiting for wall time. The three survivors
were the zero-handle fallback, the exact-zero deadline comparison, and the
50-ms equality boundary.

## Open questions

The initial shard counts are experimental. Repeated coverage-capture overhead
may dominate individual shards. Injected-reference modules and the
out-of-process GlobalConfigsGenerator will mostly report survived/no-coverage
mutants until they gain direct in-process tests; that is the honest signal.
This is main-branch CI infrastructure, with no servicing/backport requirement.
