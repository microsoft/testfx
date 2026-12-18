# Unordered sequence input benchmarks: research and decisions

## Problem and contract

Unordered `Assert.AreSequenceEqual` counts non-null element occurrences in a
dictionary. The existing two benchmarks use distinct integers only; they cannot
show the allocation trade-off of sizing that dictionary by total input length
when many elements repeat or are null.

Add five successful comparisons of distinct, prebuilt nullable-integer arrays
with exactly 1000 elements each: all null, all equal, ten distinct values, half
null with ten distinct non-null values, and all distinct. Construction and
reversal stay outside the measured assertion. Keep existing benchmark identities
and all shipping behavior unchanged. No new dependencies or timing gates.

The consumer is the existing BenchmarkDotNet executable and the nightly wildcard
collector, not a shipping runner or reporter. These are baseline workloads, not
an optimization or evidence of a speedup.

## Research and experiments

- 2026-12-18, base `1e134d4`: inspected
  `Assert.SequenceEqual.Implementation.cs`, `CollectionAssertEquivalenceBenchmarks.cs`,
  `SequenceEqualBenchmarks.cs`, and `perf-timing-nightly.yml`. The dictionary
  starts without a capacity; nulls are counted separately. Existing integer
  workloads have 5 or 1000 unique values. Nightly `--filter "*"` includes new
  cases without a workflow change.
- The pinned-SDK Release benchmark build passed with zero warnings/errors before
  and after edits. The allocation-report comparator's seven tests passed.
- Both existing cases executed successfully before the addition (ShortRun).
  The expanded ShortRun executed all seven identities successfully, and the
  nightly parser accepted complete metrics for exactly those identities.
- The first mixed-null construction alternated nulls and used compound integer
  arithmetic. Focused formatting exposed conflicting IDE0047/SA1407 requirements
  for that expression. The final construction uses a null prefix followed by
  ten repeated values; it preserves the promised counts with simpler arithmetic.
- Final source: all five cases executed successfully with the normal job and
  complete exported metrics. A supplementary temporary reflection harness
  independently checked length, null count, distinct count, each non-null
  multiplicity, separate reversed arrays, and successful assertions for all five
  final inputs. No production code was changed or optimization attempted.

## Alternatives and decision

- No change: preserves the gap and leaves duplicate/null costs unmeasured.
- Pre-size the production dictionary immediately: not selected; input length
  is not distinct non-null count, so this could increase duplicate/null memory
  costs. No production optimization is being proposed.
- Replace the existing benchmarks: not selected; changes would discard their
  existing rolling-baseline identities and integer workloads.
- Add a separate five-case nullable workload: selected. A single parameterized
  benchmark isolates input distribution at fixed length. It adds nightly runtime
  and a small amount of benchmark code, but no production complexity.

## Validation and demonstration

| Contract | Executable evidence | Presentation |
| --- | --- | --- |
| Existing workloads remain usable | Both original cases passed before and after the addition in ShortRun, with complete exported metrics. | Existing identities remain unchanged. |
| Each input distribution executes a successful assertion | Final normal job: 5/5 cases, every benchmark process exited 0; supplementary input-shape checks 5/5. | Inspected the generated terminal summary and exact JSON identities. |
| Nightly can consume every case | `load_current_results` accepted exactly seven ShortRun identities and all five final normal-job identities with complete timing/allocation metrics. | No shipping UI changes; media is inapplicable. |

Use the repo-local toolchain:

```sh
TMPDIR=/tmp/gh-aw/agent ./build.sh -c Release --projects "$PWD/test/Performance/MSTest.Performance.Benchmarks/MSTest.Performance.Benchmarks.csproj" --disablePipelineSetResult
TMPDIR=/tmp/gh-aw/agent ./.dotnet/dotnet run --project test/Performance/MSTest.Performance.Benchmarks -c Release --no-build -- --filter '*CollectionAssertEquivalenceBenchmarks*' '*UnorderedSequenceEqualBenchmarks*' --job short --exporters JSON --buildTimeout 600 --cli "$PWD/.dotnet/dotnet" --artifacts /tmp/gh-aw/agent/unordered-after
TMPDIR=/tmp/gh-aw/agent ./.dotnet/dotnet run --project test/Performance/MSTest.Performance.Benchmarks -c Release --no-build -- --filter '*UnorderedSequenceEqualBenchmarks*' --exporters JSON --buildTimeout 600 --cli "$PWD/.dotnet/dotnet" --artifacts /tmp/gh-aw/agent/unordered-normal
TMPDIR=/tmp/gh-aw/agent ./.dotnet/dotnet format test/Performance/MSTest.Performance.Benchmarks/MSTest.Performance.Benchmarks.csproj --no-restore --include test/Performance/MSTest.Performance.Benchmarks/UnorderedSequenceEqualBenchmarks.cs --verify-no-changes --verbosity quiet
TMPDIR=/tmp/gh-aw/agent python -B .github/scripts/test_compare_benchmark_allocations.py -v
```

All commands exited 0 on the final code. BenchmarkDotNet 0.15.8 used the pinned
12.0.100-alpha.1.26609.104 SDK and .NET 10.0.15 runtime on Linux x64. High-priority
scheduling was denied; no permission or host changes were attempted. The
temporary reflection harness emitted trimming-analysis warnings, not repository
build warnings. Measurements and a readable result transcript are provided in
the PR rather than committing generated reports.

Compare only the same case on
matched revisions/environments; different distributions are not before/after
optimization results. Product regression red/green is inapplicable because no
production behavior changes. Full-suite and package-consumer tests are not
required to establish this isolated benchmark/export contract.

## Open questions

Production dictionary sizing remains deferred until matched normal-job results
cover duplicate/null as well as distinct input costs. This addition does not
cover custom comparers, failure diagnostics, or non-array input representations.
