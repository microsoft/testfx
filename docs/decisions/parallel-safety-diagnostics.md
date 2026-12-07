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

The new APIs are experimental while the larger diagnostics contract is
developed. They do not claim to attribute arbitrary process-global writes to a
thread.

### Implemented contracts

1. **Soft deadline, grace and recycle** (`TestTimeoutGracePeriod` runsettings /
   `mstest:timeout:gracePeriod` testconfig, milliseconds, default `0` = off;
   `RecycleOnUnresponsiveTest` / `mstest:timeout:recycleOnUnresponsiveTest`,
   default `false`). Applies to cooperative test-method timeouts. At the
   `[Timeout]` deadline the test's token is canceled as today. If the invocation
   then completes within the grace period the existing timeout failure is
   reported. If it does not, the attempt is reported immediately as a timeout
   failure marked unresponsive, naming the test and its attempt ID, and the
   runner stops waiting for the invocation. The still-running body may overlap
   class or assembly teardown; safe publication and teardown behavior for an
   abandoned worker remain an open lifecycle contract. With recycle enabled,
   tests that have not started are reported as not run, naming the unresponsive
   test. Process termination, restart and dump collection remain host
   responsibilities: an in-process dump of a hung process is unreliable, so
   evidence collection is delegated to the HangDump extension, which the
   message points to. The action must return control to the helper before its
   deadline monitor can run; a body that synchronously blocks before its first
   incomplete await is not bounded by this grace path.
2. **Quiescent points** (`[QuiescentPoint(testInterval)]` on a public static
   method taking `TestContext`, returning `void`, `Task`, or `ValueTask`, in an
   assembly containing `[TestClass]`). One gate per assembly execution counts
   completed test executions (each `RunSingleTest`, so a folded data-driven
   method counts once). Admission starts before assembly/class initialization
   and remains held through class and assembly cleanup, so a callback cannot
   overlap fixture execution. When a point becomes due, no new test is
   admitted; the last admitted test to finish its fixture work invokes the due
   callbacks, so the pause cannot deadlock even when every worker waits.
   Selected-but-not-run and filtered tests participate in admission when the
   gate already exists but do not increment the completed-test count. A
   callback runs at most once per pause: points that become due again while the
   gate drains are coalesced. A callback failure is reported as a warning and
   scheduling resumes.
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
that returned to the runner. Host restart, dump collection and teardown after
an abandoned worker still need an agreed contract between TestFx and the SDK
harness or MTP host.

## Validation and demonstration

| Requirement / risk | Automated evidence | Surface |
| --- | --- | --- |
| Unique IDs through global/local hooks and retries | Executed: packed `TestContext_AttemptIdentity_DistinguishesRowsAndRetries` passes five cases: reflection on net462/net10.0/net11.0 and source generation on net10.0/net11.0. | Nonvisual managed API; no output/layout change. |
| Folded/unfolded rows and repeated display names | Each child exits 0 with five passing results; fixture cleanup checks exactly nine unique invocation records, including first/retry ordinal and row associations. Constructor, local/global hooks and disposal verify the same ID. | Consumer-side association assertions, not a terminal text-presence proxy. |
| No relabeling of outstanding work | Executed: `InvokeAsyncKeepsAttemptIdentityThroughHooksAndDoesNotRelabelEarlierContinuations` retains the first execution context through a second invocation; passes with no timeout and both timeout modes. | Test passes on all five adapter unit-test targets. The timeout-mode cases exercise successful invocation, not an actual deadline expiry. |
| Absence and compatibility | Executed: class/assembly fixtures see null; callers see null after invocation; existing default-context test passes on all four framework unit-test targets. Full pack validates public/internal and forwarded API baselines. | Older-adapter composition is not executed; absence is covered by the default-context case. Shipped baselines and existing signatures are unchanged. |

### Source identity and toolchain

The initial implementation was validated locally against baseline
`4c0d48ab67be3b28297fd209e3804400ddf446b6`, before publication; the results
below are local evidence, not CI. The initial `src`/`test` implementation patch
has SHA-256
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
validation. At that validation point, no production source changed after the
pack. The later PR-review changes described below were rebuilt and unit-tested
but were not repacked for acceptance testing.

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
| Cooperative timeout classification / `RunWithCooperativeCancellationAsyncWhenActionReturnsNormallyAfterDeadlineReturnsTimeoutFailure` | Add only the regression test to PR base `d54a885b9e6a83909b4fe5a4dcd767f4f9d11e2f` | Executed: actual result was `passed`, expected `failure`; 1 failed, 0 skipped, exit 2 | Same selector on the review changes: 1 passed, 0 skipped, exit 0 | Buildable behavior-removal counterfactual proves a normal completion after deadline cancellation stays a timeout failure; this is unit-level, not packaged acceptance. |
| Fixture-wide quiescence / `QuiescentCallbackWaitsForClassAndAssemblyFixturesOnTheRealRunner` | Move gate admission after class initialization, retaining the test and support patch | Executed in isolated worktree: callback began during class initialization, 1 failed, exit 2 | Same selector passed, 1 passed, exit 0 | Counterfactual and fixed states both based on `d54a885b9e6a83909b4fe5a4dcd767f4f9d11e2f` plus the review patch; no skips. |
| Source-generated callback warnings / `SourceGeneratedQuiescentCallbackSynchronousFailureIsReportedAsWarning` | Narrow the synchronous catch to `TargetInvocationException`, retaining the test | Executed in isolated worktree: direct `InvalidOperationException` escaped `ExitAsync`, 1 failed, exit 2 | Same selector passed, 1 passed, exit 0; warning was logged and gate resumed | The focused counterfactual isolated this behavior change; no skips. |

No actual SDK harness checkout/adoption, release-branch servicing, legacy-adapter
composition, NativeAOT/reflection-free execution, or Linux/macOS runtime
execution is claimed. Media and rendered-surface checks are inapplicable to
these managed API additions; there is no changed user-facing layout.

### Deadline, quiescent-point and fixture-hook evidence

The subsequent review of `f6464084514d70592824eb420d87b30df084c4b1` found
that the grace-observation test can pass without starting its action: the
one-millisecond timer may trigger the early timeout guard. A baseline run of
that test passed once, but its assertions cannot determine which path executed.
The test needs a rendezvous that starts the action, triggers the deadline, and
holds the action in grace until released; merely increasing the timeout would
not prove that path.

For the blocking-callback review, the net10.0 test
`CancellationTimeoutHelperTests.RunWithCooperativeCancellationAsyncWhenCancellationCallbackBlocksReturnsUnresponsiveWithinGrace`
executed on the unchanged production helper and failed its assertion: after a
5-second observation the helper was still waiting for a cancellation callback,
despite a 50 ms grace period. Keeping synchronous registration disposal on the
return path would retain that defect. When a deadline fires after the action
has started, the chosen change transfers both the registration and timeout
source to asynchronous cleanup after that action completes. This also covers
an action that finishes during grace while a cancellation callback remains
blocked. Other paths retain synchronous cleanup. The framework's
`TestContext.CancellationTokenSource` is intentionally not disposed, but this
change does not establish a host restart or dump contract.

On `f6464084514d70592824eb420d87b30df084c4b1` with the new tests retained and
the production helper unchanged, the following net10.0 build succeeded and
the indicated test executed once, failed its intended assertion, and exited 2:

```powershell
.\.dotnet\dotnet.exe build test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net10.0 --no-restore -c Debug '-bl:artifacts\review-12774-cancellation-red.binlog' -v:q
.\.dotnet\dotnet.exe artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --filter-uid Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Helpers.CancellationTimeoutHelperTests.RunWithCooperativeCancellationAsyncWhenCancellationCallbackBlocksReturnsUnresponsiveWithinGrace --report-trx --results-directory artifacts\TestResults\pr-12774-cancellation-red
```

With the helper change, these commands succeeded (exit 0): the focused suite
executed 11 tests, and the complete PlatformServices suite executed 2,370,
with no failures or skips. The net462 test project also built successfully.

```powershell
.\.dotnet\dotnet.exe build test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net10.0 --no-restore -c Debug '-bl:artifacts\review-12774-cancellation-green2.binlog' -v:q
.\.dotnet\dotnet.exe artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --treenode-filter '/*/*/CancellationTimeoutHelperTests/*' --report-trx --results-directory artifacts\TestResults\pr-12774-cancellation-green2
.\.dotnet\dotnet.exe artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --report-trx --results-directory artifacts\TestResults\pr-12774-cancellation-full
.\.dotnet\dotnet.exe build test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net462 --no-restore -c Debug '-bl:artifacts\review-12774-cancellation-net462.binlog' -v:q
```

These are local artifacts, not downloadable PR evidence. The revised
grace-observation test now asserts that the action started and that execution
remains incomplete until it is released; a separate mutation proving its
sensitivity to the early-guard path has not been run.

Review of `9f9138337c73a60b725a794ae298f2eb4499a8c7` identified two
additional ordering risks. The grace-path task bridge awaits without suppressing
the caller's synchronization context, so an unavailable context can turn a
completed action into an apparent unresponsive timeout. Separately, assembly
initialization publishes its fast-path flag before asynchronous completion
hooks finish, allowing another worker to proceed before observers see the end
of the fixture scope. The narrow candidates are a context-free bridge await and
publication in a finally after the completion hooks; regression tests must
first reproduce each behavior without the production changes.
With the new tests retained and production unchanged at that revision, each
selected test executed once and failed its intended assertion (exit 2): the
grace bridge posted once to the captured context, and the assembly flag was
already true while the completed hook was blocked.

The final tests were also run unchanged in a separate task-owned worktree at
`9f9138337c73a60b725a794ae298f2eb4499a8c7`, with separate outputs and NuGet
package cache. The test-only patch SHA-256 was
`2fc765c1dd19dd21778a32367756f73b20bf6135119c86baab537803d0831c48`;
both test source hashes matched the fixed worktree. The pinned SDK was
`12.0.100-alpha.1.26570.125`. The comparison restore and build succeeded,
then each selector executed one test, failed the intended assertion, skipped
none and exited 2. Commands in the comparison, with `$dotnet` set to the
repo-local SDK executable:

```powershell
& $dotnet restore test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj '/p:WarningsNotAsErrors=NU1510' '-bl:artifacts\review-tick3-restore.binlog' -v:q
& $dotnet build test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net10.0 --no-restore -c Debug '-bl:artifacts\review-tick3-counterfactual.binlog' -v:q
& $dotnet artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --filter-uid MSTestAdapter.PlatformServices.UnitTests.Helpers.CancellationTimeoutHelperConfigureAwaitMutationTests.RunWithCooperativeCancellationAsync_WithGraceNeverResumesOnTheCapturedSynchronizationContext --report-trx --results-directory artifacts\TestResults\context-red
& $dotnet artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --filter-uid Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestAssemblyInfoMutationTests.RunAssemblyInitializeAsyncWaitsForCompletedHooksBeforePublishingInitialization --report-trx --results-directory artifacts\TestResults\assembly-red
```

In the fixed worktree the same selectors each passed once with no skips. A
separate test also verified that a fatal completed-hook exception still
publishes the initialization flag. The final net10.0 suite passed all 2,373
tests with no skips; the final net462 test project build succeeded. All
following commands exited 0:

```powershell
.\.dotnet\dotnet.exe build test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net10.0 --no-restore -c Debug '-bl:artifacts\review-12774-tick3-final.binlog' -v:q
.\.dotnet\dotnet.exe artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --filter-uid MSTestAdapter.PlatformServices.UnitTests.Helpers.CancellationTimeoutHelperConfigureAwaitMutationTests.RunWithCooperativeCancellationAsync_WithGraceNeverResumesOnTheCapturedSynchronizationContext --report-trx --results-directory artifacts\TestResults\pr-12774-tick3-context-green
.\.dotnet\dotnet.exe artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --filter-uid Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestAssemblyInfoMutationTests.RunAssemblyInitializeAsyncWaitsForCompletedHooksBeforePublishingInitialization --report-trx --results-directory artifacts\TestResults\pr-12774-tick3-assembly-green
.\.dotnet\dotnet.exe artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --filter-uid Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestAssemblyInfoMutationTests.RunAssemblyInitializeAsyncPublishesInitializationWhenCompletedHookThrowsFatalException --report-trx --results-directory artifacts\TestResults\pr-12774-tick3-fatal-green
.\.dotnet\dotnet.exe artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --report-trx --results-directory artifacts\TestResults\pr-12774-tick3-final
.\.dotnet\dotnet.exe build test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net462 --no-restore -c Debug '-bl:artifacts\review-12774-tick3-final-net462.binlog' -v:q
```

The comparison binlog and TRX files were retained in session-local evidence;
they are not downloadable from the PR. No new packaged consumer run was
performed for these review fixes.

On `3948447e42ebf9f52127a85dbae106b7d28f1058`, a fatal assembly-cleanup
completion-hook exception could bypass semaphore release. The regression test
asserts that the original exception propagates, the semaphore is released,
and a subsequent cleanup can complete. The test restores its static hook in
`finally`; the owning `TestContainer` assembly runs serially.

An isolated comparison at that revision retained the identical test-only
patch (SHA-256 `d3f83e39f8fab5d3e425a1fb55e9d214037f99068fc4d4dac37e460674cdbe56`)
and used separate outputs and packages. Both test files had SHA-256
`bf68b936db8bda14d7faa39a4c3c9aaa1dfc42277279ffe9cd973f40cd88a974`.
With the pinned SDK `12.0.100-alpha.1.26570.125`, the comparison restore and
build succeeded, and the selected test failed its intended assertion:
semaphore count 0 instead of 1 (exit 2; 1 failed, 0 skipped). The same
selector passed with the nested release `finally` (exit 0; 1 passed,
0 skipped). The full `TestAssemblyInfoMutationTests` selection passed
16 tests, and the net462 test project built successfully.

Comparison commands, from its worktree with `$dotnet` set to the repo-local
SDK and `$env:NUGET_PACKAGES` set to its `artifacts\comparison-packages`:

```powershell
& $dotnet restore test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj '/p:WarningsNotAsErrors=NU1510' "-p:RestorePackagesPath=$env:NUGET_PACKAGES" '-bl:artifacts\tick4-red-restore.binlog' -nodeReuse:false -v:q
& $dotnet build test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net10.0 --no-restore -c Debug "-p:RestorePackagesPath=$env:NUGET_PACKAGES" -p:UseSharedCompilation=false '-bl:artifacts\tick4-red-build.binlog' -nodeReuse:false -v:q
& $dotnet artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --filter-uid Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestAssemblyInfoMutationTests.ExecuteAssemblyCleanupAsyncReleasesTheExecutionSemaphoreWhenCompletedHookThrows --report-trx --results-directory artifacts\TestResults\tick4-red
```

Fixed-worktree commands, all exit 0:

```powershell
.\.dotnet\dotnet.exe build test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net10.0 --no-restore -c Debug -p:UseSharedCompilation=false '-bl:artifacts\review-12774-tick4-green.binlog' -nodeReuse:false -v:q
.\.dotnet\dotnet.exe artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --filter-uid Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestAssemblyInfoMutationTests.ExecuteAssemblyCleanupAsyncReleasesTheExecutionSemaphoreWhenCompletedHookThrows --report-trx --results-directory artifacts\TestResults\pr-12774-tick4-green
.\.dotnet\dotnet.exe artifacts\bin\MSTestAdapter.PlatformServices.UnitTests\Debug\net10.0\MSTestAdapter.PlatformServices.UnitTests.dll --treenode-filter '/*/*/TestAssemblyInfoMutationTests/*' --report-trx --results-directory artifacts\TestResults\pr-12774-tick4-assembly
.\.dotnet\dotnet.exe build test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net462 --no-restore -c Debug -p:UseSharedCompilation=false '-bl:artifacts\review-12774-tick4-net462.binlog' -nodeReuse:false -v:q
```

The comparison binlogs and TRX are retained locally and are not downloadable
from the PR. Packaged-consumer behavior was not revalidated for this fix.

Unit tests, net10.0, `MSTestAdapter.PlatformServices.UnitTests` (all exit 0,
zero skipped): `QuiescentPointGateTests` 4/4 (interval, coalesced due callback
waits for drain, no test overlaps a running callback, callback failure becomes
a warning); `CancellationTimeoutHelperTests` 9/9 (grace completion versus
unresponsive result); `MSTestSettingsTests` 92/92 (runsettings and testconfig
grace/recycle keys); `TestClassInfoTests` 47/47 (paired class fixture hooks,
failure propagation to the completed hook, failing hook is a warning only);
`TestAssemblyInfoTests` 27/27, `TypeCacheTests` 50/50, `UnitTestRunnerTests`
41/41, `TestExecutionManagerTests` 35/35, `TestMethodInfoTests` 164/164 and
`TestContextImplementationTests` 73/73 remain green. The full unit-test
assembly run at the combined review state passed 2,368 tests, with 0 failures
and 0 skipped tests; its local TRX is
`artifacts/TestResults/pr-12774-review/MSTestAdapter.PlatformServices.UnitTests_net10.0_x64.trx`.
Packaged acceptance for deadline, quiescent-point and fixture-hook behavior
remains unverified.

The real-runner fixture-boundary regression
`QuiescentCallbackWaitsForClassAndAssemblyFixturesOnTheRealRunner` was also
executed in net10.0 Debug. In the fixed worktree it passed (1 executed, 0
skipped). In a separate worktree based on `d54a885b9e6a83909b4fe5a4dcd767f4f9d11e2f`,
the same patch and test were retained, but gate admission was moved from before
class initialization to immediately before the test body. The identical
selector executed and failed at the intended assertion:
`callbackStartedBeforeClassInitializeFinished` was `True`; exit 2, 1 failed,
0 skipped. The fixed worktree's same selector passed; exit 0, 1 passed,
0 skipped. This is a task-owned behavior-removal counterfactual, not a pristine
baseline. The comparison build used the repository-pinned SDK
`12.0.100-alpha.1.26570.125` and a separate `artifacts` output root. A
`build.cmd` attempt with a global target-framework override first failed in
restore on NU1510; the comparison was restored without that override and then
built successfully with the pinned local `dotnet.exe`. The fixture test is
nonvisual; it exercises class and assembly initialization/cleanup through the
real runner. Its concurrent runner calls use per-test rendezvous state and
thread-safe context capture; the owning `TestContainer` suite itself has no
parallel scheduler. Callback exception handling retains reflection's
`TargetInvocationException` path while also warning on a synchronous exception
from a source-generated direct invoker; the focused test verifies scheduling
resumes after the warning. With that test retained, an isolated worktree based
on the same patch but narrowed to `catch (TargetInvocationException)` failed
for the intended reason: `InvalidOperationException: direct callback failure`
escaped `ExitAsync` (exit 2, 1 failed, 0 skipped). The fixed implementation
passed the identical selector (exit 0, 1 passed, 0 skipped).

Focused validation used the pinned local SDK from the worktree root:

```powershell
.\.dotnet\dotnet.exe build test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net10.0 --no-restore -c Debug -bl:artifacts\quiescent-review-12774-final-build.binlog
.\.dotnet\dotnet.exe run --project test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net10.0 --no-build -c Debug -- --filter-uid Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.UnitTestRunnerRunSingleTestMutationTests.QuiescentCallbackWaitsForClassAndAssemblyFixturesOnTheRealRunner
.\.dotnet\dotnet.exe run --project test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net10.0 --no-build -c Debug -- --filter-uid Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.UnitTestRunnerRunSingleTestMutationTests.SourceGeneratedQuiescentCallbackSynchronousFailureIsReportedAsWarning
.\.dotnet\dotnet.exe run --project test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net10.0 --no-build -c Debug -- --treenode-filter '/*/*/QuiescentPointGateTests/*'
.\.dotnet\dotnet.exe run --project test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net10.0 --no-build -c Debug -- --treenode-filter '/*/*/UnitTestRunnerRunSingleTestMutationTests/*'
.\.dotnet\dotnet.exe run --project test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net10.0 --no-build -c Debug -- --treenode-filter '/*/*/CancellationTimeoutHelperTests/*'
.\.dotnet\dotnet.exe build test\UnitTests\MSTestAdapter.PlatformServices.UnitTests\MSTestAdapter.PlatformServices.UnitTests.csproj -f net462 --no-restore -c Debug -bl:artifacts\quiescent-review-12774-net462.binlog
.\eng\build.ps1 -build -restore:$false -projects 'src\MSTest\MSTestAdapter.PlatformServices\MSTestAdapter.PlatformServices.csproj' -warnAsError:$false -binaryLog /p:TargetFramework=uap10.0.16299
```

The net10.0, net462 and classic UWP (`uap10.0.16299`) builds passed with zero
warnings/errors. The three
individually selected runs passed with 1, 1 and 6 tests respectively; the
broader runner, gate and cancellation-helper runs passed with 12, 6 and 9
tests respectively. All had zero failures or skips. The isolated callback
behavior-removal build passed with a duplicate
global analyzer-config warning caused by nesting the comparison worktree below
the primary checkout; the one selected test then failed at the direct callback
exception as expected. The fixture-boundary counterfactual retained its test
and failed at `callbackStartedBeforeClassInitializeFinished`; the fixed-state
selector passed. These checks cover the runner gate and its callback behavior,
not packaged acceptance or host-level execution. An earlier full unit-test run
had one assertion mismatch in `FatalFixtureScopeHookExceptionIsNotSuppressed`:
reflection propagated a wrapping `TargetInvocationException`. The assertion
was updated to verify that the fatal `OutOfMemoryException` remains unsuppressed
through that reflection wrapper; the final full run passed.

## Open questions

- Host-level recycle (process restart with the not-run tests) and dump
  collection need an agreed contract with the SDK harness or MTP host; MSTest
  only reports the unresponsive attempt and the not-run tests.
- Grace applies to cooperative timeouts; non-cooperative timeouts already
  abandon the worker at the deadline.
- A cooperative body that synchronously blocks before yielding can prevent the
  helper from starting its deadline/grace wait. Addressing this requires an
  execution model that preserves the test's synchronization-context and STA
  requirements.
- `TestRunCount` describes in-process retry only. A durable identity/ordinal
  across MTP orchestrator retries needs an explicit cross-component contract.
- Actual SDK harness adoption, compatible package flow, release-branch proof,
  servicing/backports, and rollout ownership have not been established.
