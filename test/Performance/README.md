# MSTest performance benchmarks

The performance suite has two complementary layers:

- `MSTest.Performance.Runner` measures complete test processes, including startup,
  discovery, execution, and shutdown.
- `MSTest.Performance.Benchmarks` uses BenchmarkDotNet for stable in-process hot
  paths and allocation measurements.

Neither layer is a pull-request timing gate. Hosted-agent timings vary too much
for reliable pass/fail thresholds; scheduled runs publish machine-readable
artifacts for trend analysis instead.

## End-to-end process benchmarks

Build the repository packages before running the generated test assets:

```powershell
.\build.cmd -pack -c Release
.\.dotnet\dotnet.exe run --project test\Performance\MSTest.Performance.Runner -c Release -- execute --pipelineNameFilter "*PlainProcess*"
```

Each pipeline performs one warmup and five measured runs. A run is accepted only
when the process exits successfully and reports the expected number of passing
tests. `Result.json` contains every sample plus median and interquartile timing,
CPU time, peak working set, target framework, build configuration, effective
worker count, runner runtime, CI image, and machine metadata.

CPU and peak-working-set values are reported only for standalone test-host
processes. They are `null` for `dotnet test`, because those values would describe
only the parent CLI process and omit the spawned test host.

The scenario matrix covers:

- MTP standalone and `dotnet test` server mode;
- VSTest through `dotnet test`;
- reflection, `Rooting`, and `ReflectionFree` discovery;
- NativeAOT;
- plain, data-driven, per-test lifecycle, and per-class lifecycle workloads;
- method-level and class-level parallel execution.

Compare results only when the OS and CI image, architecture, processor count,
runner runtime, target framework, configuration, worker count, and scenario all
match. The rolling baseline enforces these environment dimensions. Prefer
median and interquartile range over a single elapsed-time sample.

Set `MSTEST_PERFORMANCE_SKIP_ARCHIVE=1` to keep only the stable
`Results/<pipeline>/Result.json` outputs and skip compression of generated test
assets. Scheduled collection uses this mode.

## Allocation microbenchmarks

Run all microbenchmarks:

```powershell
.\.dotnet\dotnet.exe run --project test\Performance\MSTest.Performance.Benchmarks -c Release -- --filter "*" --buildTimeout 600 --generateBinLog
```

For a quick smoke run:

```powershell
.\.dotnet\dotnet.exe run --project test\Performance\MSTest.Performance.Benchmarks -c Release -- --filter "*" --job short --buildTimeout 600 --generateBinLog
```

Scheduled collection uses BenchmarkDotNet's normal job rather than `ShortRun`;
the latter is intended only to validate that a benchmark builds and executes.

Add a microbenchmark only for a stable, isolated hot path. Use the process
runner when the behavior includes process startup, assembly loading, test-host
protocols, NativeAOT, or publishing.

### Ordered sequence comparisons

`SequenceEqualBenchmarks` measures successful ordered `Assert.AreSequenceEqual`
calls with distinct, prebuilt arrays and Lists containing 0, 5, or 1000 integers.
Setup is outside the measured operation, and the empty inputs are distinct so
they cannot take the reference-equality shortcut.

The implementation materializes arrays but reuses Lists. These benchmarks make
that allocation cost visible without changing enumeration, comparer, or failure
diagnostic behavior. Compare each case with the same case in an earlier revision;
the array and List cases are different caller workloads, not before/after proof
of an optimization. No timing threshold or new dependency is introduced.

Run only these cases with the normal BenchmarkDotNet job:

```powershell
.\build.cmd -c Release -projects "$PWD\test\Performance\MSTest.Performance.Benchmarks\MSTest.Performance.Benchmarks.csproj"
.\.dotnet\dotnet.exe run --project test\Performance\MSTest.Performance.Benchmarks -c Release --no-build -- --filter "*SequenceEqualBenchmarks*" --exporters JSON --buildTimeout 600
```

On Linux/macOS, use `./build.sh` with an absolute `--projects` path and
`./.dotnet/dotnet` with forward-slash paths. The scheduled wildcard collection
also includes these cases automatically.

### Unordered input distributions

`UnorderedSequenceEqualBenchmarks` holds array length at 1000 nullable integers
and varies the input: all null, all equal, ten distinct values, half null with
ten distinct non-null values, and all distinct. Each actual array is a separate,
reversed copy, prepared outside the measured assertion. These cases complement
the existing distinct-integer `CollectionAssertEquivalenceBenchmarks` without
changing their rolling-baseline identities.

The matrix exposes occurrence-counting costs before attempting optimizations
such as dictionary pre-sizing: total input length need not equal distinct
non-null count. It is measurement coverage, not a speedup claim. See the
[research and decision record](../../docs/decisions/unordered-sequence-benchmarks.md).

Run these cases with the normal job after building the benchmark project:

```powershell
.\build.cmd -c Release -projects "$PWD\test\Performance\MSTest.Performance.Benchmarks\MSTest.Performance.Benchmarks.csproj"
.\.dotnet\dotnet.exe run --project test\Performance\MSTest.Performance.Benchmarks -c Release --no-build -- --filter "*UnorderedSequenceEqualBenchmarks*" --exporters JSON --buildTimeout 600
```

Use `--job short` only for executable/export smoke validation. Scheduled wildcard
collection includes these cases automatically; compare the same parameter value
across matched revisions and environments, not one distribution against another.

### MTP property-bag lookups

`PropertyBagLookupBenchmarks` isolates the file-location lookup used by MTP's
GitHub Actions reporting consumers. It prebuilds bags with eight or 32
metadata properties, one passed state property, and an optional file location.
The location is added before metadata so a successful lookup visits all metadata
in the current linked-list representation; absent-location cases measure misses.
Bag construction and reporter I/O are outside the measured operation.

These four cases provide baselines, not a production optimization. Compare only
the same parameter values across matched revisions and environments. See the
[research and decision record](../../docs/decisions/property-bag-lookup-benchmarks.md).

After building the benchmark project, run the normal job:

```powershell
.\.dotnet\dotnet.exe run --project test\Performance\MSTest.Performance.Benchmarks -c Release --no-build -- --filter "*PropertyBagLookupBenchmarks*" --exporters JSON --buildTimeout 600
```

On Linux/macOS, use `./.dotnet/dotnet` with forward-slash paths. The scheduled
wildcard collector includes these cases without a workflow change.
