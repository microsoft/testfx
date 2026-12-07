# Parallel-safety diagnostics: research and decisions

## Problem and contract

Tracking issue: [#12712](https://github.com/microsoft/testfx/issues/12712).
The SDK harness needs to distinguish overlapping test attempts, bound hung
tests, and attribute process-state changes without blaming an innocent test.

The issue contains four independently significant contracts. All four are
implemented as opt-in, experimental (`MSTESTEXP`) features; the sections below
describe each contract. With none of them enabled or declared, existing timeout,
cancellation, retry, and scheduler behavior is unchanged.

For attempt identity:

- `TestContext.TestAttemptId` is a nullable GUID assigned immediately before
  the framework invokes global test initialization. The same value is visible
  in the constructor, local initialization, body, disposal, and global cleanup.
- Every framework invocation receives a new value, including folded and
  unfolded data rows, repeated display names, and in-process retries.
- The identity is execution-context-local, not a mutable field representing
  the latest attempt on a reused `TestContext`. An asynchronous continuation
  from an earlier attempt must not acquire a later attempt's identity.
- Fixture contexts, code outside an invocation, and execution by older adapters
  have no attempt ID (`null`), not an all-zero synthetic attempt.
- Identity does not imply that an attempt is still running. It flows like
  `TestContext.Current`; a harness must capture and explicitly pass it across
  suppressed execution-context flow, native callbacks, or unsafe work queues.
- `TestRunCount` already supplies the one-based in-process retry attempt number
  (initial attempt = 1). Do not introduce a second counter. It does not count
  MTP retry-extension orchestration across separate framework executions.

Producer: `MSTest.TestFramework` and `MSTest.TestAdapter` /
`MSTestAdapter.PlatformServices`. Consumer: global lifecycle hooks in a test
assembly, including the SDK harness. This is additive managed API, with no
new MTP protocol, launcher handshake, process termination, or result mapping.
An older adapter leaves the new property null. An older framework does not
provide the property; consumers using it must require the updated framework.

## Research and experiments

2026-12-07, baseline `4c0d48ab67be3b28297fd209e3804400ddf446b6`:

- `TestContext.TestRunCount` already exists. `TestMethodRunner.ExecuteAsync`
  increments it; folded iteration clones retain it.
- `TestMethodInfo.InvokeAsync` is the common invocation boundary for normal
  methods and data rows. `ExecuteInternalAsync` invokes global initialization
  before construction and eventually runs cleanup. Identity belongs at this
  boundary rather than at discovery or result publication.
- `UnitTestRunner.RunSingleTestAsync` reuses a runner/context for in-process
  retries. Assigning a new ordinary GUID field there would relabel outstanding
  work from an earlier attempt. An execution-context-local value avoids this
  without changing existing property-bag, cancellation, or retry semantics.
- Non-cooperative `ExecuteInternalWithTimeoutAsync` can return while its worker
  is running. Cooperative `CancellationTimeoutHelper` awaits the user action;
  cancellation alone cannot bound an uncooperative action.
- `TestExecutionManager` has ordinary parallel and dependency-graph paths, plus
  serial execution and cross-AppDomain/STA entry points. A pause added only to
  the ordinary parallel worker loop would not be a quiescence guarantee.
- `IsGracefulStopRequested` stops future scheduling but is not a host recycle
  contract. It does not prove that outstanding workers or fixture teardown
  completed, nor that remaining tests were reported as not run.
- The first baseline command used `-p:TargetFrameworks=net10.0`; PowerShell
  rejected the ambiguous parameter even though `build.cmd` returned zero.
  Corrected to `/p:TargetFrameworks=net10.0`; no build success is inferred from
  the rejected invocation.
- Global `/p:TargetFrameworks=net10.0` and `/p:TargetFramework=net10.0`
  overrides then incorrectly retargeted the single-target analyzer project.
  Build the graph's declared frameworks instead. SDK 12 also raises unrelated
  NU1510 warnings in reporting projects; validation uses the command-only
  `/p:WarningsNotAsErrors=NU1510`, without changing repository policy.
- A full pack with `-msbuildEngine dotnet` cannot build the classic UWP
  targets. The default desktop MSBuild pack succeeded after also recording the
  new property's forwarded public API in `MSTest.TestFramework.Extensions`.
- A buildable counterfactual retained the API and regression test but omitted
  the invocation-boundary assignment. The test executed and failed because
  the first observed ID was null. Restoring that one assignment, rebuilding,
  and executing the identical test passed.

## Alternatives and decision

Use an execution-context-local nullable GUID on `TestContext`, initialized by
the invocation boundary. Keep the existing retry counter. A generated result
execution ID is too late for initialization hooks and folded results rewrite
their execution IDs. A property-bag entry is mutable user state and inherited
by folded row clones. A GUID assigned only in the context constructor collapses
retries sharing that context. Cloning all retry contexts would change existing
property, output, and cancellation behavior unnecessarily.

The new API is experimental while the larger diagnostics contract is developed.
It does not claim to attribute arbitrary proce### Implemented contracts

1. **Soft deadline, grace and recycle** (`TestTimeoutGracePeriod` runsettings /
   `mstest:timeout:gracePeriod` testconfig, milliseconds, default `0` = off;
   `RecycleOnUnresponsiveTest` / `mstest:timeout:recycleOnUnresponsiveTest`,
   default `false`). Applies to cooperative test-method timeouts. At the
   `[Timeout]` deadline the test's token is canceled as today. If the invocation
   then completes within the grace period the existing timeout failure is
   reported. If it does not, the attempt is reported immediately as a timeout
   failure marked unresponsive, naming the test and its attempt ID, and the
   runner stops waiting for it; cleanup is not started concurrently with the
   still-running body. With recycle enabled, every test that has not started is
   reported as not run (naming the unresponsive test) so the host can be
   restarted with the remaining tests. Process termination, restart and dump
   collection remain host responsibilities: an in-process dump of a hung
   process is unreliable, so evidence collection is delegated to the HangDump
   extension, which the message points to.
2. **Quiescent points** (`[QuiescentPoint(testInterval)]` on a public static
   method taking `TestContext`, returning `void` or `Task`, in an assembly
   containing `[TestClass]`). One gate per assembly execution counts completed
   test executions (each `RunSingleTest`, so a folded data-driven method counts
   once). When a point becomes due, no new test is admitted; the last running
   test to finish invokes the due callbacks, so the pause cannot deadlock even
   when every worker waits. A callback runs at most once per pause: points that
   become due again while the gate drains are coalesced. A callback failure is
   reported as a warning and scheduling resumes. Fixtures are not counted and
   may run while tests are paused only if they belong to a test already
   admitted.
3. **Attempt identity** — described above.
4. **Fixture-scope observation** (`[GlobalFixtureScopeStarting]` and
   `[GlobalFixtureScopeCompleted]` on public static methods taking
   `FixtureScopeContext`). Hooks are paired around assembly initialize/cleanup
   and class initialize/cleanup (`FixtureScopeKind`). The context provides the
   assembly name, class name (for class scopes), a scope ID shared by the pair,
   and the fixture exception for the completed notification. A fixture has no
   test attempt ID. Hook failures are reported as warnings and never change the
   fixture outcome. Hooks observe; they do not isolate process-global state.

These are not substitutes for each other. A quiescent point cannot drain a
worker that has already escaped a timeout; the gate only counts invocations
that returned to the runner.
n TestFx and the SDK harness.

## Validation and demonstration

| Requirement / risk | Automated evidence | Surface |
| --- | --- | --- |
| Unique IDs through global/local hooks and retries | Executed: packed `TestContext_AttemptIdentity_DistinguishesRowsAndRetries` passes five cases: reflection on net462/net10.0/net11.0 and source generation on net10.0/net11.0. | Nonvisual managed API; no output/layout change. |
| Folded/unfolded rows and repeated display names | Each child exits 0 with five passing results; fixture cleanup checks exactly nine unique invocation records, including first/retry ordinal and row associations. Constructor, local/global hooks and disposal verify the same ID. | Consumer-side association assertions, not a terminal text-presence proxy. |
| No relabeling of outstanding work | Executed: `InvokeAsyncKeepsAttemptIdentityThroughHooksAndDoesNotRelabelEarlierContinuations` retains the first execution context through a second invocation; passes with no timeout and both timeout modes. | Test passes on all five adapter unit-test targets. The timeout-mode cases exercise successful invocation, not an actual deadline expiry. |
| Absence and compatibility | Executed: class/assembly fixtures see null; callers see null after invocation; existing default-context test passes on all four framework unit-test targets. Full pack validates public/internal and forwarded API baselines. | Older-adapter composition is not executed; absence is covered by the default-context case. Shipped baselines and existing signatures are unchanged. |

### Source identity and toolchain

These are local, uncommitted changes on baseline
`4c0d48ab67be3b28297fd209e3804400ddf446b6`, not a published PR or CI result.
The saved final `src`/`test` implementation patch has SHA-256
`1C7E86F76E7A84305CBBC6D87095744900D5C778FB1067BD369A7D1A6B4A03F5`.
The comparison retained the earlier support patch with SHA-256
`563F21D8BDF993475387E418F596A718E0F78659EA38823F9F5018EA51265865`
and removed only `TestContext.Context.TestAttemptId = Guid.NewGuid();`.
That support patch predates the forwarded API entry and the expanded acceptance
metadata matrix; neither changes the paired unit test. The complete unit-test
source is byte-identical in both worktrees (SHA-256
`4FA7287B1CD01CC89AEADE531C2ED23BA1484C9282D5EF7E0E238F785CF59C89`).

Builds use the repository-installed SDK `12.0.100-alpha.1.26570.125`, Debug
producer packages, and Windows x64. Generated consumers are Release builds.
The outer acceptance host targets net12.0; its child target frameworks are
listed separately above.

### Commands and results

Run from the worktree root:

```powershell
.\build.cmd -projects test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -msbuildEngine dotnet /p:WarningsNotAsErrors=NU1510 -bl
.\build.cmd -pack /p:WarningsNotAsErrors=NU1510 -bl
.\build.cmd -projects test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj /p:WarningsNotAsErrors=NU1510 -bl
```

All three completed with exit 0. The pack completed package-content/metadata
validation. No production source changed after that successful pack.

The paired test command, in the isolated comparison worktree, was:

```powershell
& "$env:DOTNET_INSTALL_DIR\dotnet.exe" artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --filter-uid Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestMethodInfoTests.InvokeAsyncKeepsAttemptIdentityThroughHooksAndDoesNotRelabelEarlierContinuations --report-trx --results-directory artifacts\TestResults\counterfactual
```

`DOTNET_INSTALL_DIR` selected the primary worktree's pinned `.dotnet` toolchain.
The same build command above rebuilt each comparison state. With the assignment
removed: exit 2, one executed/failed, zero skipped; assertion
`firstId.Should().NotBeNull()` failed with `Expected a value.` Restored:
exit 0, one executed/passed, zero skipped, with the results-directory argument
changed to `artifacts\TestResults\restored`. This is a behavior-removal
counterfactual, not a pristine-baseline compilation failure.

Focused green execution of that same test also passed once on each of
net462, net48, net10.0, net11.0 and net10.0-windows10.0.18362.0.
The existing invocation suite used:

```powershell
.\.dotnet\dotnet.exe artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --treenode-filter '/*/*/TestMethodInfoTests/*' --report-trx --results-directory artifacts\TestResults\attempt-identity-existing
```

Exit 0: 164 executed/passed, zero skipped, including the new test.
`MissingAndNullPropertiesHaveDefinedDefaults` also executed/passed once on each
of net48, net10.0, net11.0 and net10.0-windows10.0.18362.0/win-x64.

The final packed-consumer run used:

```powershell
.\.dotnet\dotnet.exe artifacts\bin\MSTest.Acceptance.IntegrationTests\Debug\net12.0\MSTest.Acceptance.IntegrationTests.dll --filter 'FullyQualifiedName~MSTest.Acceptance.IntegrationTests.TestContextTests.' --report-trx --results-directory artifacts\TestResults\attempt-identity-acceptance-final
```

Exit 0: 15 executed/passed, zero skipped, including all five new identity cases
and ten existing context cases. Each identity case launches the packaged apphost
with `--filter ClassName~TestContextAttemptIdentity --settings attempts.runsettings`;
each child exits 0 with five passing results and nine attempt records.
Initial reflection-only acceptance also passed three cases before the matrix
was extended.

### Shipping provenance, isolation, and gaps

The final run retained its generated asset using process-local
`Microsoft_Testing_TestInfrastructure_TempDirectory_Cleanup=0` and selected a
fresh, task-owned marked cache with `TESTFX_COLLECTION_NUGET_CACHE`.
`obj/project.assets.json` resolved the updated MSTest packages and MTP to
that cache; the generated `NuGet.config` includes the Debug shipping feed.
Cached `.nupkg` bytes matched these exact current shipping package SHA-256s:

| Package | SHA-256 |
| --- | --- |
| MSTest.TestFramework.5.0.0-dev.nupkg | `9EB1748B879AE84C56617C86AE139B2570404E618D88234A252769938DD0AA98` |
| MSTest.TestAdapter.5.0.0-dev.nupkg | `47E1D5C6A3E9CB59FAB320E80C811F66FC43377C1D6F7E77CBEC7866E93652FA` |
| Microsoft.Testing.Platform.3.0.0-dev.nupkg | `0F673EC5635E1504A217A4B8B39ACE0C3282A633DE36C82672ED25FED9E868F7` |

For all five executed consumer variants, the apphost's adjacent framework,
adapter, platform-services and MTP runtime DLLs matched their selected `.nupkg`
entries by SHA-256 (20 comparisons). Reflection uses `bin/Release/<tfm>`;
source generation uses `bin/SourceGen/Release/<tfm>`. The net462 consumer
selects MTP's netstandard2.0 asset. The provenance manifest records the concrete
paths, entries and hashes before owned cleanup.

The outer acceptance assembly retained method-level scheduling (32 workers).
The identity child opts into two method-level workers through its own
runsettings. Each child process owns its static concurrent dictionary; context
properties are per invocation, and the final record comparison occurs in
drained class cleanup. The unit runner remains serialized; its existing
per-test lifecycle resets the dummy hooks. No suite-wide scheduling or resource
declaration was weakened.

Evidence is local, not uploaded: `artifacts/TestResults/attempt-identity-*`,
the pack/build logs, and the saved session `attempt-identity-evidence` directory
contain TRX, counterfactual build/binlog, restored results, patches and package
provenance. These local paths are not remotely accessible reviewer artifacts.
The generated consumer and task-owned cache were removed after preserving the
relevant evidence. `git worktree remove --force` removed the comparison's Git
registration but failed to delete its directory with `Invalid argument`;
`Q:\src\copilot-worktrees\testfx\attempt-identity-585ffe27-comparison` remains
on disk. No broad repository-directory deletion was attempted to bypass that
failure, and no shared package cache was cleared.

### Test-value evidence

| Contract / case | Counterfactual | Without behavior | Correct implementation | Evidence / gap |
| --- | --- | --- | --- | --- |
| Invocation identity / `InvokeAsyncKeepsAttemptIdentityThroughHooksAndDoesNotRelabelEarlierContinuations` | Remove only ID assignment, retaining API/test | Executed: detected; null ID assertion, 1 failed, exit 2 | Executed: 1 passed after restoration, exit 0; five primary target runs passed | Same unit-test bytes and selector; successful rebuilt states, no skipped tests. |
| Packaged row/retry/hook association / `TestContext_AttemptIdentity_DistinguishesRowsAndRetries` | Not separately repacked as a counterfactual | Unverified at package boundary | Executed: five cases passed in the full 15-case context run | Exact current package/cache/binary hashes verified; behavioral sensitivity established at the common invocation boundary above, not separately for each metadata mode. |

No actual SDK harness checkout/adoption, release-branch servicing, legacy-adapter
composition, NativeAOT/reflection-free execution, or Linux/macOS runtime
execution is claimed. Media and rendered-surface checks are inapplicable to
these managed API additions; there is no changed user-facing layout.

### Deadline, quiescent-point and fixture-hook evidence

Unit tests, net10.0, `MSTestAdapter.PlatformServices.UnitTests` (all exit 0,
zero skipped): `QuiescentPointGateTests` 4/4 (interval, coalesced due callback
waits for drain, no test overlaps a running callback, callback failure becomes
a warning); `CancellationTimeoutHelperTests` 8/8 (grace completion versus
unresponsive result); `MSTestSettingsTests` 92/92 (runsettings and testconfig
grace/recycle keys); `TestClassInfoTests` 47/47 (paired class fixture hooks,
failure propagation to the completed hook, failing hook is a warning only);
`TestAssemblyInfoTests` 27/27, `TypeCacheTests` 50/50, `UnitTestRunnerTests`
41/41, `TestExecutionManagerTests` 35/35, `TestMethodInfoTests` 164/164 and
`TestContextImplementationTests` 73/73 remain green. Packaged acceptance and
counterfactual runs were not repeated for these three features; that remains a
validation gap.

## Open questions

- Host-level recycle (process restart with the not-run tests) and dump
  collection need an agreed contract with the SDK harness or MTP host; MSTest
  only reports the unresponsive attempt and the not-run tests.
- Grace applies to cooperative timeouts; non-cooperative timeouts already
  abandon the worker at the deadline.
- `TestRunCount` describes in-process retry only. A durable identity/ordinal
  across MTP orchestrator retries needs an explicit cross-component contract.
- Actual SDK harness adoption, compatible package flow, release-branch proof,
  servicing/backports, and rollout ownership have not been established.
