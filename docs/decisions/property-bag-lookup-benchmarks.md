# Property bag lookup benchmarks: research and decisions

## Problem and contract

MTP reporting consumers look up file-location properties on test nodes. The
current microbenchmark suite measures node conversion but does not isolate
property lookup as metadata grows or when the requested property is absent.

Add four prebuilt lookup workloads: eight or 32 metadata properties,
each with and without a file location. Every bag also contains one passed
state property. Add the location before metadata so a successful lookup visits
the metadata first in the current linked-list implementation. Measure
`FirstOrDefault<TestFileLocationProperty>`, used by the GitHub Actions reporters,
without including bag construction or reporter I/O.

The consumers are the existing BenchmarkDotNet executable and nightly JSON
collector. Keep existing benchmark identities and shipping behavior unchanged;
no new dependency, public production API, or timing gate. These are baseline
workloads, not a production optimization or evidence of a speedup.

## Research and experiments

- 2026-12-31, base `6fa55780d8d73d3d37d5ff76bcab3713680d5a88`:
  inspected `PropertyBag.cs`, `PropertyBagTests.cs`,
  `GitHubActionsAnnotationReporter.cs`, `GitHubActionsSummaryReporter.cs`, and
  `perf-timing-nightly.yml`. The lookup walks a linked list directly, without
  materializing an array. State properties have separate storage. Nightly
  wildcard collection includes new cases without a workflow change.
- The pinned Release benchmark build passed with zero warnings/errors before
  changes. The nightly allocation comparator's seven tests passed. The existing
  benchmark executable lists no property-bag lookup case; the complete open
  PropertyBag PR query returned no matches.
- Tree-node matching was considered first, but its constructor is internal and
  inaccessible to this benchmark assembly. Do not expand friend access or use
  reflection just to introduce that measurement. Public property lookup provides
  a smaller, independently measurable consumer operation.
- The first normal job executed six cases, including zero metadata. The
  state-only miss averaged 0.0085 ns and emitted `ZeroMeasurement`; its adjusted
  samples included zero. Remove zero-metadata workloads rather than publish an
  overhead-limited timing or risk a zero mean rejected by the nightly loader.
  Eight- and 32-metadata cases had positive samples and reported zero allocations.
  Normal-job outlier removal also reduced some sample counts below 15; validate
  each report's actual `N`, not an assumed fixed retained-sample count.
- Final validation executed all four cases with the normal job. Every benchmark
  process exited 0; all 59 retained samples were positive and finite. Exact
  identities, sample counts, recomputed means, and metrics matched the nightly
  loader. Its CLI produced exactly four collecting-baseline rows and one run.
- An independent temporary harness called the actual final benchmark setup and
  lookup methods. All 4106 checks passed across four fixtures and 4000 lookup
  calls: exact bag counts, metadata keys/values, cached state identity, location
  path/span, returned reference or null, and unchanged counts after lookup.
  The consumed MTP binary matched the producer's SHA-256. Harness sources and
  generated reports are not repository additions.
- The unchanged `AssertThatBenchmarks.That_SideEffectFree` executed successfully
  in ShortRun before the addition and against the final source (one case and
  three retained samples in each run). This verifies executable compatibility,
  not a performance change. Final Release build and focused formatting passed;
  full-project formatting still reports the pre-existing IDE0005 in
  `TestDataSourceUtilitiesBenchmarks.cs:4`. Do not include unrelated cleanup.

## Alternatives and decision

- No change: preserves a measurement gap in a reporting-consumer operation.
- Optimize lookup now: not selected; direct walking already avoids intermediate
  allocations, and there is no measured replacement or verified user complaint.
- Benchmark an entire reporter: useful separately, but includes asynchronous
  output and formatting rather than isolating lookup cost.
- Add a parameterized public-API benchmark: selected. Four cases expose successful
  full-list traversal and misses without production complexity. The trade-off is
  additional nightly runtime. Bag construction, state lookup, early-hit lookup,
  duplicate-location handling, and complete reporting are outside this scope.

## Validation and demonstration

| Contract | Executable evidence | Presentation |
| --- | --- | --- |
| Existing benchmark remains usable | `AssertThatBenchmarks.That_SideEffectFree`: ShortRun 1/1 before and after; both processes exit 0. | Existing identities stay unchanged. |
| Lookup workloads have the promised contents | Independent harness: 4/4 fixtures, 4106 checks and 4000 lookup calls pass. | Nonvisual operation; no product UI changes. |
| Nightly consumes all cases | Normal job 4/4; exact identities, 59 retained samples, and CLI baseline/summary verified. | Inspected the generated terminal table and four collecting-baseline rows. |

Use the repo-local toolchain and an absolute project path on Linux:

```sh
./build.sh -c Release --projects "$PWD/test/Performance/MSTest.Performance.Benchmarks/MSTest.Performance.Benchmarks.csproj" --disablePipelineSetResult -v quiet
./.dotnet/dotnet run --project test/Performance/MSTest.Performance.Benchmarks -c Release --no-build -- --filter '*PropertyBagLookupBenchmarks*' --exporters JSON --buildTimeout 600 --cli "$PWD/.dotnet/dotnet"
./.dotnet/dotnet run --project test/Performance/MSTest.Performance.Benchmarks -c Release --no-build -- --filter '*AssertThatBenchmarks*' --job short --exporters JSON --buildTimeout 600 --cli "$PWD/.dotnet/dotnet"
./.dotnet/dotnet format test/Performance/MSTest.Performance.Benchmarks/MSTest.Performance.Benchmarks.csproj --no-restore --include test/Performance/MSTest.Performance.Benchmarks/PropertyBagLookupBenchmarks.cs --verify-no-changes --verbosity quiet
python -B .github/scripts/test_compare_benchmark_allocations.py -v
```

These commands exited 0 on the final benchmark source; comparator tests passed
7/7. BenchmarkDotNet 0.15.8 used the pinned 12.0.100-alpha.1.26609.104 SDK and
.NET 10.0.15 runtime on Linux x64. High-priority setup was denied; no host or
permission changes were attempted. Exact commands and measured results are in
the PR rather than committed generated reports. Full .NET unit suites and
package-consuming reporters were not run for this isolated benchmark addition.

Compare the same parameter values on matched revisions and environments.
Present/absent locations and metadata counts are different workloads, not
before/after results. Product regression red/green and packaged reporter E2E
tests are inapplicable because no shipping behavior changes.

## Open questions

These synthetic metadata counts are coverage choices, not production-frequency
data. A future optimization needs matched performance and compatibility evidence;
this addition does not justify a representation change.
