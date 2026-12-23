# Mutation-testing project inventory

Every project under `src/` must appear in `modules.json`, either as a mutation
module or with an explicit exclusion reason. `knownTargetCount` must equal the
number of source projects. The mutation workflow checks this inventory when it
builds the module matrix, and its configuration tests check it against the
repository.

## Daily rotation and immediate calibration

The workflow runs at 05:00 UTC every day. Every enabled module must declare a
`day`; a manual dispatch defaults to `all` to run the complete week immediately,
with up to twenty independent jobs in parallel. Select a weekday to rerun only
that group. Actual concurrency also depends on the organization's runner quota.

| UTC day | Project group |
| --- | --- |
| Monday | Core MTP (8 shards) |
| Tuesday | Telemetry, OpenTelemetry, logging, Azure Foundry and platform AI |
| Wednesday | Configuration, hosting, crash/hang dumps, hot reload, packaged app, retry and video |
| Thursday | Reporters and TRX abstractions |
| Friday | MSBuild, VSTest bridge, MSTest adapter/hosting and platform services (4 shards) |
| Saturday | MSTest framework, analyzers/code fixes, source generation and global-config generator |
| Sunday | ServerMode client (4 shards), MSTest WinUI, UWP and Windows UI Automation (Windows) |

```powershell
gh workflow run mutation-testing.yml --ref <branch> -f day=all
python .github\scripts\mutation_testing.py matrix --manifest eng\mutation-testing\modules.json --day monday
```

The starting layout has 50 jobs for 37 enabled projects. Only six source
projects are excluded: five compile no production code of their own (packaging
projects, the meta-package, the MSBuild SDK and the type-forwarding facade), and
the packaged-app controller is a Windows executable whose only code,
`Program.Main`, runs out-of-process inside a packaged app and is covered by
acceptance tests. Each exclusion lists its C# files in `sourceFiles`
(often none). The planner fails when C# files are added to or removed from an
excluded project, so new code cannot silently escape mutation testing: onboard
the project as a module or justify the new files.

## Windows-only projects

Modules may set `runsOn: windows-latest` (default `ubuntu-latest`). The Windows
job builds with `build.cmd` and otherwise runs the same bash steps through Git
Bash. Its build subprocess prefers native Windows tools so SDK extraction does
not use Git's tar, which rejects drive-letter archive paths.
Pick a Windows execution TFM, for example `net10.0-windows10.0.18362.0`
for the WinUI/UWP test host.
UI Automation also installs the matching Windows Desktop runtime into `.dotnet`
using the runtime version pinned in `global.json`, because its WPF reference
requires that framework to start the test host.

Stryker launches test hosts with `dotnet <dll>`, which bypasses the apphost.
The self-contained Windows App SDK registers its WinRT classes through the
apphost manifest, so tests that activate those classes fail under Stryker even
though they pass in normal runs. Mutation builds define `MUTATION_TESTING` in
test projects; wrap only such host-dependent tests in `#if !MUTATION_TESTING`.
Keep the initial-test failure check enabled and the rest of the suite selected.

Stryker keeps each test host alive across mutants. On Linux, glibc's dynamic
mmap threshold can retain the large native buffers that Roslyn metadata references
allocate. Source-generation hosts then grew past 10 GB and exhausted the runner.
The workflow sets `MALLOC_MMAP_THRESHOLD_=131072` on the Stryker step. Set the
same variable when reproducing a Linux mutation run locally.

## Coverage analysis

Modules may set `coverageAnalysis` (`off`, `all`, `perTest` or
`perTestInIsolation`) to override Stryker's `coverage-analysis` setting for
that module only. Stryker's reused-process `perTest` capture can stall on
10-second coverage relay timeouts for large MTP suites; `perTestInIsolation`
restarts the test host per test and avoids the relay. Platform core and the
ServerMode client use it.

The pinned Stryker release uses the official MTP ServerMode client and each
test's reported duration to estimate timeouts. It also avoids contention when
parallel tests read the active mutant ID. Keep `perTestInIsolation` for the
platform core and ServerMode client unless a full shard run demonstrates that
another mode reliably produces complete reports.

## Projects without a referencing test project

Stryker mutates a project only when a selected test project references it.
Set `injectTestReference: true` (with exactly one test project) when tests
exercise a project only indirectly, for example by type name, reflection or a
child process. Mutation builds then add an aliased (`MutationTestingTarget`)
`ProjectReference` to that test project only; normal builds are unchanged.
The host must support a TFM compatible with the referenced project; forcing an
unsupported Windows TFM can break otherwise unrelated host tests.
Mutants reachable only indirectly will mostly be reported as not covered or
survived, which is the honest signal for that code.

`global-configs-generator` runs as a child process. Its analyzer tests stage
the tool's runtime layout per test and load the generator DLL from Stryker's
injection directory. Coverage pruning is disabled because child processes that
abort on unhandled errors do not flush their coverage. Set
`MutationTestingModule=global-configs-generator` when running the module
locally to match CI: the analyzer host limits discovery to the generator
fixture, so each mutant runs only the tests that invoke the tool.

## Source sharding

Set `shardCount` on a large module to split it without filtering its tests.
After building the generated solution, the workflow evaluates MSBuild's
`Compile` items for that project's mutation TFM. `create-config` assigns each
physical source path (including linked sources) to exactly one shard using
SHA-256 of its repository-relative path modulo the shard count. This is stable
across checkout roots and platforms. Existing generated-source exclusions remain
in force. Filters retain both normalized paths and original `Compile.Identity`
spellings because Stryker does not normalize linked `../` paths. Reports use
normalized keys so linked mutants are included exactly once.
Build-generated sources added by execution targets are not inputs.
Changing a path or shard count can move files; compare durations at one revision.
New files participate automatically; there is no hand-maintained directory list.

Each artifact contains the evaluated items, selected files, generated Stryker
config, console logs and results. JSON counts include only the selected source
files; `mutation-report.unfiltered.json` retains Stryker's original report.
The original HTML report can show files ignored by the shard's mutate filter.
The mutation subprocess has twenty minutes less than the job's hard timeout so
failure metadata and diagnostics can upload even when mutation execution hangs.

Daily aggregates require only that day's shards. `all` requires every enabled
shard. Neither combines different days or commits into a misleading full score.
Missing/failed shards fail the aggregate. The legacy `mutation-testing-report`
artifact is emitted only after all ServerMode client shards succeed at the same
revision; it combines their disjoint JSON reports and namespaces mutant/test IDs.
Other days intentionally do not emit that artifact.

Tune shard counts using actual durations and diagnostics, not just file counts.
Each shard repeats the complete initial test/coverage run; coverage-relay delays
can dominate and must not be hidden by dropping tests. See the
[decision and evidence record](../../docs/decisions/weekly-mutation-coverage.md).

## Target frameworks and test ownership

Modules may set `targetFramework` to override the default `net10.0` framework
used to execute the mutation tests. The workflow passes it to Stryker and sets
the test-project targets through
`MutationTestingTargetFramework`; manual mutation builds that omit this property
continue to use `net10.0`. Select an execution TFM supported by the test projects
that can consume the mutated production assembly. The production project need
not declare the same TFM: `mstest-analyzers`, `analyzer-code-fixes`, and
`mstest-source-generation` mutate `netstandard2.0` assemblies while their tests
execute on `net10.0`.

Mutation builds reference the source MSTest framework directly: the adapter's
framework dependency is private on non-Windows. They retain the source MSTest
analyzer for test-host compilation and delay-sign the core with its Microsoft
public key to preserve its assembly identity during mutation.

Choose test projects that exercise the mutated production assembly. Inspect both
`ProjectReference` dependencies and `<Compile Include>` source links: tests
against linked copies do not exercise mutations in that assembly. In particular,
`Microsoft.Testing.Platform.UnitTests` links selected platform source files
with `<Compile Include>` instead of referencing the core platform project.
The `platform-core` module selects `net10.0` and includes that suite as well as
`MSTest.SelfRealExamples.UnitTests`, whose `net10.0` target references the core
project and lets Stryker run those tests against the mutated platform assembly.
The configuration check resolves `$(SupportedNetFrameworks)` from the root
`Directory.Build.props` when checking the test project's declared TFMs.
