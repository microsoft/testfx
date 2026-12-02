# Weekly mutation coverage

## Problem and contract

Run a daily subset of source projects, covering every enabled mutation module
over seven days. Manual dispatch defaults to all days concurrently so partition
sizes can be measured immediately. Packaging-only, forwarding-only, unsupported
Windows projects and projects without a suitable test host remain explicitly
excluded in `eng/mutation-testing/modules.json`; inventory is not mutation coverage.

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

## Open questions

The initial shard counts are experimental. Repeated coverage-capture overhead
may dominate individual shards. Excluded projects are not claimed as mutated;
onboarding Windows-only code or a new generator test host is separate work.
This is main-branch CI infrastructure, with no servicing/backport requirement.
