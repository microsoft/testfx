# Test Improver Notes — microsoft/testfx

## Run 2027-01-01 (53212484828)

- Task 2: inspected TreeNodeFilter at `8b5f1ba` after #13314. Unit cases cover precedence, path length, properties, and malformed syntax; the platform acceptance fixture exercises mixed precedence through discovery and execution. Real-framework packaged coverage is a candidate for further investigation, not an established gap. No tests or coverage run.
- Task 4: open `[test-improver]` PR search returned zero. Task 5: #11698 and #5346 remain integrity-filtered; cursor stays pending. Readable #8761 has no newer activity than previously assessed. No comment or PR published; monthly summary lookup skipped.

## Run 2026-12-31 (53051655807)

- Task 4: open `test-improver` PR search returned zero. Task 5: #11698 and #5346 remained integrity-filtered; cursor stays pending. #8761 has no newer activity than previously assessed; no comment posted.
- Task 6: at `6fa5578`, acceptance fixtures isolate reflection/source-generation build outputs, process diagnostics preserve failure output, and Windows Release CI merges and publishes Cobertura. No actionable infrastructure change established. No tests or coverage run; monthly summary lookup skipped.

## Run 2026-12-30 (52857159113)

- Task 2: inspected retry threshold policy at `26846f7`. Existing unit tests cover strict boundaries, folded-result versus distinct-test counts, empty runs, and diagnostic output; acceptance tests exercise both CLI thresholds. No actionable gap established and no tests or coverage run.
- Task 4: open `test-improver` PR search returned zero. Task 5: #11698 and #5346 were integrity-filtered; cursor remains pending. #8761 has no newer activity than previously assessed. No comment or PR published; monthly summary lookup skipped.

## Run 2026-12-29 (52631774288)

- Task 4: open `[test-improver]` PR search returned zero. Task 5: #11698 and #5346 remained integrity-filtered; cursor stays pending. Readable #8761 has no newer activity than previously assessed; no comment posted.
- Task 6: inspected affected-test fallback, Helix acceptance partitioning and shared process diagnostics. No actionable infrastructure change established. No tests or coverage run; monthly summary lookup skipped.

## Run 2026-12-28 (52403348180)

- Task 2: rechecked `Assert.ContainsEntry` diagnostics at `2c92b41`; existing tests cover dictionary truncation at 25 entries, repeated-value truncation at 25, and sequence truncation. Exact preview boundaries remain a low-priority static candidate, not an established gap; no mutation, tests, or coverage run.
- Task 4: open `[test-improver]` PR search returned zero. Task 5: #11698 and #5346 remained integrity-filtered; cursor remains pending. Readable #8761 has no newer activity than previously assessed. No comment or PR published; monthly summary lookup skipped.

## Run 2026-12-27 (52184313343)

- Task 4: open `test-improver` PR search returned zero. Task 5: #11698 and #5346 remained integrity-filtered; cursor remains pending. Readable #8761 has no newer activity than previously assessed; no comment posted.
- Task 6: inspected shared temporary-directory and asset fixtures; they already isolate generated assets. No actionable infrastructure change established. No tests or coverage run; monthly summary lookup skipped.

## Run 2026-12-26 (52021178531)

- Task 2: statically inspected MSTEST0081 provider validation and its C# tests at `bb2ae6b`. The suite covers valid, generic, non-instantiable, interface, constructor, null, compiler-error, and duplicate-provider paths; no high-value new case established. No mutation, test run, or coverage measurement.
- Task 4: open `test-improver` PR search returned zero. Task 5: #11698 and #5346 were integrity-filtered; cursor remains pending. #8761 has no newer activity than previously assessed. No comment or PR published; monthly summary lookup skipped.

## Run 2026-12-25 (51860496555)

- Task 1: at `770605f`, `TMPDIR=/tmp/gh-aw/agent ./build.sh --projects /home/runner/work/testfx/testfx/test/UnitTests/Microsoft.Testing.Platform.UnitTests/Microsoft.Testing.Platform.UnitTests.csproj -test -v minimal` passed net10.0 and net11.0, with zero warnings/errors; aggregate counts were not printed. SDK: `12.0.100-alpha.1.26609.104`. Windows Release CI merges and publishes Cobertura; no coverage comparison was made.
- Task 4: no open `[test-improver]`-matching PRs found. Task 5: #11698 and #5346 remained integrity-filtered; cursor remains pending. Readable #8761 has no newer activity since the earlier assessment; no comment posted.
- No test change or substantive publication; monthly summary lookup skipped.

## Run 2026-12-24 (51681945571)

- Task 2: rechecked `ContainsEntry` preview tests and implementation; 25-entry dictionary and 12-entry sequence truncation are covered, while exact 9/10/11 boundaries remain a low-priority static candidate, not an established gap.
- Task 4: no open `[test-improver]`-prefixed PRs found. Task 5: #11698 and #5346 remained integrity-filtered; cursor remains pending. Readable #8761 has no newer activity since the earlier assessment; no comment posted.
- No changes, test runs, coverage measurement, or substantive publication; monthly summary lookup skipped.

## Run 2026-12-23 (51458005295)

- Task 4: no open `[test-improver]`-prefixed PRs found. Task 5: testing-labeled #11698 remained integrity-filtered; cursor remains pending and no comment was posted.
- Task 6: acceptance fixtures use isolated temporary assets and build reflection/source-generation variants; Helix partitions by class, and Windows CI publishes test results and coverage. No justified infrastructure change identified. No tests or coverage run; monthly summary lookup skipped.

## Run 2026-12-22 (51191598117)

- Task 4: no open `[test-improver]`-prefixed PRs found; no maintenance required.
- Task 5: #11698 and #5346 were integrity-filtered; cursor remains pending. Readable #8761 has no newer activity since the earlier assessment; no comment posted.
- Task 6: acceptance fixtures isolate generated assets and build reflection/source-generation variants; Helix partitions acceptance tests by class, and Windows Release publishes merged Cobertura. No justified infrastructure change identified. No tests or coverage run; monthly summary lookup skipped.

## Run 2026-12-21 (50919389013)

- Task 2: confirmed the unknown-control-message/missing-cleanup-defaults case is present in `DotnetTestConnectionTests.cs`. Reviewed current `Assert.ContainsEntry` diagnostics: 25-entry truncation and short lists are covered, but exact preview boundaries 9/10/11 are a low-priority static candidate for a future focused test; no mutation or coverage evidence collected.
- Task 4: no open `[test-improver]`-prefixed PRs found. Task 5: #11698 and #5346 were integrity-filtered; readable #8761 has no newer activity since the earlier assessment. Cursor remains pending; no comment posted.
- Task 7: monthly search returned integrity-filtered results, preventing safe reconciliation; no issue updated or created. No tests run or coverage measured.

## Run 2026-12-20 (50691383884)

- Task 3 reconciliation: #13057 merged on 2026-12-20; the real-pipe unknown-message and missing-cleanup-defaults test is present on main. Do not duplicate the previous work.
- Task 4: no open `[test-improver]`-prefixed PRs found. Task 5: #11698 and #5346 were integrity-filtered; cursor remains pending. Readable #8761 has no newer activity since the previous assessment; no comment posted.
- Task 6: shared acceptance utilities remain available, and Windows Release CI merges and publishes Cobertura and test results. No justified infrastructure change identified. No tests or coverage run; monthly summary lookup skipped.

## Run 2026-12-19 (50550549929)

- Task 3 reconciliation: #13057 is open and describes the same control-channel fallback scenario prepared in the previous run; its file contents were integrity-filtered. Avoid duplicate implementation. The returned checks were successful at the time of inspection.
- Task 4: no open `[test-improver]`-prefixed PRs found. Task 5: #11698 was integrity-filtered; cursor remains pending and no comment was posted.
- Task 6: acceptance fixtures isolate build variants; Windows acceptance shards preserve class grouping and publish results; Windows Release merges and publishes Cobertura. No justified infrastructure change identified. No tests or coverage run; monthly summary lookup skipped.

## Run 2026-12-18 (50405728176)

- Task 3: prepared draft PR from `test-assist/control-message-defaults-50405728176` at `d3a71e64` for unknown control kind followed by cleanup with missing fields. At base `b01548d`, Platform unit project baseline passed net10/net11; net10 test class passed 105/105 after the change. Two isolated, buildable mutations (stop on unknown kind; default missing aggregate exit code to success) each caused the new focused test to fail for its expected assertion. No whole-project coverage comparison claimed.
- Task 4: no open `[test-improver]` PR found. Task 5: #11698 was integrity-filtered; cursor unchanged. Task 7: monthly search returned integrity-filtered results, so no summary was created or updated. Verify PR publication before treating the prepared branch as submitted.

## Run 2026-12-17 (50177747484)

- Task 1: at `5be3debb`, `TMPDIR=/tmp/gh-aw/agent ./build.sh --projects /home/runner/work/testfx/testfx/test/UnitTests/Microsoft.Testing.Platform.UnitTests/Microsoft.Testing.Platform.UnitTests.csproj -test -v minimal '-bl:/tmp/gh-aw/agent/test-improver-baseline.binlog'` passed both net10.0 and net11.0, with zero warnings/errors; aggregate counts were not printed. The focused net10.0 `AcceptedOwner_KeepsListeningAfterCancelAndReceivesRunInvocationCleanup` selection passed both cases, none skipped, using the runtime-directory fallback documented below.
- Task 4: open `[test-improver]` PR search returned zero. Task 5: the testing-label result #11698 was integrity-filtered; cursor unchanged and no comment published.
- No test change or substantive publication; monthly summary lookup skipped. Control-channel candidates remain unverified and were not claimed as coverage improvements.

## Run 2026-12-16 (49925897526)

- Task 4: open `[test-improver]` PR search returned zero; no maintenance required.
- Task 5: testing-label search filtered #11698 and test/coverage search filtered #5346; cursor unchanged. Readable #8761 has no newer activity since the previous assessment; no comment published.
- Task 6: acceptance fixtures isolate generated assets and compile reflection/source-generation variants; Windows acceptance shards preserve class grouping and publish results, and CI merges coverage to Cobertura. No justified infrastructure change identified. No tests or coverage run.
- No substantive publishable activity; monthly summary lookup skipped.

## Run 2026-12-15 (49668296347)

- Task 1: at revision `8dfe319`, `TMPDIR=/tmp/gh-aw/agent ./build.sh --projects /home/runner/work/testfx/testfx/test/UnitTests/Microsoft.Testing.Platform.UnitTests/Microsoft.Testing.Platform.UnitTests.csproj -test -v minimal` passed for net10.0 and net11.0, with zero build warnings/errors. An initial relative `--projects` path failed because it was resolved from the toolset build directory; use an absolute path. SDK pin was `12.0.100-alpha.1.26609.104`.
- The direct net10.0 focused baseline for `AcceptedOwner_KeepsListeningAfterCancelAndReceivesRunInvocationCleanup` first exited 7 during coverage finalization with a missing runtime directory and two recovered results marked incomplete. Repeating with the build script's runtime-directory fallback (`env -u XDG_RUNTIME_DIR TMPDIR=/tmp/gh-aw/agent ./.dotnet/dotnet run --project test/UnitTests/Microsoft.Testing.Platform.UnitTests -f net10.0 -c Debug --no-build -- --filter 'FullyQualifiedName~AcceptedOwner_KeepsListeningAfterCancelAndReceivesRunInvocationCleanup'`) passed both cases, none skipped.
- Task 2: rechecked the real control-pipe test and production listener. Unknown message followed by cleanup and a cleanup message lacking an aggregate exit code remain static candidates, not verified survivor evidence; no tests were added and no coverage comparison made. Windows Release CI publishes merged Cobertura.
- Task 4: open `[test-improver]` PR search returned zero. Task 7: monthly search returned integrity-filtered results, so no summary was updated or created. No GitHub publication.

## Run 2026-12-14 (49413784070)

- Task 4: open `[test-improver]` PR search returned zero; no maintenance required.
- Task 5: testing-label search filtered #11698 and test/coverage search filtered #5346; cursor unchanged. The only readable result, #8761, has no updates since the prior assessment; no comment published.
- Task 6: shared acceptance utilities remain available; CI publishes test results and merges Windows Release coverage into Cobertura. No justified infrastructure change identified. No tests or coverage run.
- No substantive publishable activity; monthly summary lookup skipped.

## Run 2026-12-13 (49175410745)

- Task 1: `TMPDIR=/tmp/gh-aw/agent ./build.sh -test` installed pinned SDK 12.0.100-alpha.1.26571.102 and exited 1. The Extensions net10.0 host exited 137 during `AzureDevOpsTestResultsClient_AttachmentAtOrBelowSizeLimitIsUploaded`; 4,763 recovered results are incomplete and the cause is unconfirmed. Extensions net11.0 passed (4,770 total, 84 skipped); Platform net10.0 and net11.0 each passed (5,091 total, 30 skipped). Other bridge, MSBuild, server-mode client, and analyzer suites reported success on both TFMs.
- Task 2/3: server-control unknown-kind-then-cleanup and missing aggregate exit code remain static candidates, not verified gaps. No tests were added and no coverage comparison was made; the full baseline was not green.
- Task 4: no open `[test-improver]` PR found. Testing-issue search results were integrity-filtered and remain unassessed; cursor unchanged. No issue, comment, or PR published.

## Run 2026-12-12 (49037092545)

- Task 4: open `[test-improver]` PR search returned zero; no maintenance required.
- Task 5: testing-label search filtered #11698 and title search filtered #5346; neither was assessed and the cursor remains unchanged. No comment published.
- Task 6: acceptance assets already have isolated temporary directories and reflection/source-generation builds; Windows acceptance shards preserve class grouping and publish results and coverage. No justified infrastructure change identified. No tests or coverage run.
- No substantive publishable activity; monthly summary lookup skipped.

## Run 2026-12-11 (48893352428)

- Task 1: `./build.sh -test` built and ran tests, but exited 1: both Extensions unit-test hosts (net10.0/net11.0) exited 137 during attachment-size cases; recovered reports are incomplete and the cause is unconfirmed. Platform, analyzer, bridge, MSBuild, and server-mode client unit suites reported success on both TFMs.
- A separate net10.0 `--filter 'FullyQualifiedName~AzureDevOpsTestResultsClient_AttachmentAtOrBelowSizeLimitIsUploaded'` run recovered 8 results, 0 failures, 0 skipped, but exited 7 during coverage finalization because the runtime directory was absent; the report is incomplete. An attempted `--treenode-filter` was unsupported by this host; use `--filter` instead.
- Task 2: unknown server-control message followed by cleanup and cleanup without an aggregate exit code remain static test candidates, not verified gaps. No test changes or coverage comparison were made.
- Task 4: no open `[test-improver]` PR found. Task 5: the testing-labeled issue was integrity-filtered; cursor unchanged. Task 7: monthly search results were integrity-filtered, preventing reconciliation or a safe update. No issue, comment, or PR published.

## Run 2026-12-10 (48667189957)

- Task 1: `./build.sh -test` installed pinned SDK 12.0.100-alpha.1.26571.102 but exited 1 during NuGet first-use migration because `/run/user/1001` was missing; no build or tests ran. This is an environment-specific blocker, not evidence of a repository defect.
- Task 4: open `[test-improver]` PR search returned zero. Task 5: the only testing-labeled issue was integrity-filtered; no comment could be assessed.
- No changes or substantive publishable activity; monthly summary lookup skipped. Existing control-channel testing candidates remain unverified.

## Run 2026-12-09 (48425267773)

- Task 4: open `[test-improver]` PR search returned zero; no maintenance required.
- Task 5: testing-label search filtered one issue; inspected #8761 and its discussion, but found no novel actionable comment. Maintainers value investigation as well as quarantine, and noted that missing results after hangs or crashes cannot establish stability.
- Task 6: acceptance fixtures already isolate assets and build reflection/source-generation variants; Windows acceptance tests are partitioned by class, and CI publishes merged Cobertura plus test reports. No justified infrastructure change identified. No tests or coverage run.
- No substantive publishable activity; monthly summary lookup skipped. Task 5 coverage remains incomplete due to the filtered issue.

## Run 2026-12-08 (48181408968)

- Task 4: no open `[test-improver]`-prefixed PRs found.
- Task 2: confirmed the existing real-pipe control test covers cancellation followed by cleanup with explicit exit code 3, but not an unknown control kind followed by cleanup or a missing aggregate exit code. Potential focused tests should verify continued polling and `GenericFailure`, respectively; no execution or coverage evidence collected.
- Tasks 5/7: integrity filtering hid the only testing-labeled issue and all five monthly-summary search results. Cannot reconcile the current issue or maintainer checkboxes; no comment or monthly update published.

## Run 2026-12-07 (47939064259)

- Task 4: no open `[test-improver]`-prefixed PRs found.
- Task 5: the only testing-labeled issue was integrity-filtered; no comment could be assessed.
- Task 7: all five monthly-summary search results were integrity-filtered. The current issue, maintainer checkboxes, and rollover cannot be reconciled; no update or replacement was published.

## Run 2026-12-06 (47712996389)

- Task 4: no open `[test-improver]` PRs found; no maintenance required.
- Tasks 5/7: integrity filtering hid the only testing-labeled issue and all six monthly-summary search results. Could not reconcile maintainer actions or safely update/create the monthly issue. No issue, comment, PR, or test change published.

## Run 2026-12-05 (47579538768)

- Task 1: `./build.sh -test` installed the pinned SDK but exited 1 before build/test: .NET first-use NuGet migration could not open the missing runtime directory `/run/user/1001`. No tests ran. The previously built test host was absent. `global.json` now pins SDK 12.0.100-alpha.1.26570.125, superseding older SDK 11 notes. Windows Release CI still merges `.coverage` files to Cobertura.
- Task 2: inspected `DotnetTestConnection.ServerControl.cs` and its unit tests. Candidate for further bounded gap analysis: a real control peer sending an unknown kind followed by cleanup should keep polling and deliver cleanup; missing aggregate exit code should fail rather than report success. Existing tests cover normal cancellation/cleanup and connection failures. Verify other consumer coverage and current PRs before implementing.
- Task 4: open `[test-improver]` PR search returned zero. Task 5/7: issue search results were integrity-filtered; could not reconcile monthly issue, maintainer actions, or safely create a replacement. No issue or PR published.

## Run 2026-12-04 (47442358380)

- Task 4: search found no open PRs with the `[test-improver]` prefix.
- Task 6: reviewed shared acceptance fixture and temporary-directory helpers, plus CI: Windows Release merges and publishes Cobertura; non-Windows runs the filtered solution and publishes test reports. No sufficiently justified infrastructure change identified.
- Tasks 5/7: GitHub search filtered the testing issue and all six monthly-summary results, preventing issue/comment reconciliation and safe monthly rollover. Revisit when access is available. No coverage measurements or test changes this run.

## Run 2026-12-03 (47222414881)

- Task 4: GitHub search returned no open `[test-improver]` or `test-assist` PRs; no maintenance performed.
- Task 5/7: the only testing-labeled issue returned was filtered by the integration integrity policy, so its body and maintainer actions could not be reconciled; monthly rollover was not attempted. Revisit when access is available.
- Infrastructure: shared test utilities are under `test/Utilities/Microsoft.Testing.TestInfrastructure`; `eng/pipelines/steps/test-windows-configuration-tests.yml` merges Windows Release coverage into Cobertura and publishes it. No coverage measurements collected this run.

## Build/Test Commands (Validated from docs — confirmed working 2026-08-05)

- **Build (Debug)**: `./build.sh` (Linux) / `.\build.cmd` (Windows)
- **Build (Release)**: `./build.sh -c Release`
- **Restore SDK**: `./build.sh --restore` (installs .dotnet/ SDK + runtimes) — CONFIRMED working in sandbox 2026-08-05 (SDK 11 preview restored successfully via `./build.sh -restore`, ~2 min).
- **Unit Tests**: `./build.sh -test`
- **Pack NuGets**: `./build.sh -pack`
- **Integration Tests**: `./build.sh -pack -test -integrationTest`
- **Build single project**: `export PATH="$PWD/.dotnet:$PATH" && dotnet build test/UnitTests/<Project>/<Project>.csproj -c Debug`
- **Run all tests in project directly (fast, avoids MTP CLI filter quirks)**: run the built dll directly, e.g. `./artifacts/bin/MSTest.Analyzers.UnitTests/Debug/net8.0/MSTest.Analyzers.UnitTests` (no args) — runs full suite in ~50s for MSTest.Analyzers.UnitTests (1718 tests).
- **`--treenode-filter` gotcha**: `dotnet run --project ... -- --treenode-filter "..."` frequently fails to match (prints help instead) for MSTest.Analyzers.UnitTests — don't fight the filter syntax, just run the whole (fast) suite directly via the built binary instead.
- **NOTE**: The SDK pin and environment can change; see the latest validation result above rather than assuming an older restore or test run still works.

## Testing Frameworks & Patterns

- MTP + MSTest Analyzer unit tests → use **MSTest** (`Assert`/`StringAssert`/`CollectionAssert`)
- Adapter unit tests (`MSTestAdapter.UnitTests`, `MSTestAdapter.PlatformServices.UnitTests`) → use **AwesomeAssertions** (FluentAssertions-style)
- MSTest itself (`TestFramework.UnitTests`) → use **AwesomeAssertions** in partial class `AssertTests : TestContainer` (TestContainer framework)
- Each project has `BannedSymbols.txt` listing disallowed assertion APIs
- **No VB.NET tests** for analyzers — repo constraint, maintainers not interested
- Various test pattern notes (see below)

## Key Test Pattern Notes

- **IgnoreAttribute is sealed** — cannot derive from it in test scenarios
- **sealed + inheritance in tests**: first level class must NOT be sealed for multi-level inheritance tests
- **`[Experimental("MSTESTEXP")]` types**: don't inherit from `RetryBaseAttribute` in test strings; use `[Retry]` directly
- **Static classes in Roslyn**: NOT abstract (`IsAbstract=false`); `IsStatic=true`
- **Nullable annotation (CS8632)**: avoid `object?` in analyzer test code strings unless `#nullable enable` is added
- **ManagedMethod/ManagedType**: dead code in TestContextPropertyUsageAnalyzer restriction sets (properties don't exist on TestContext)
- **VerifyCodeFixAsync for "no fix" case**: `VerifyCodeFixAsync(code, diagnostic, code)` (same string for source and fixed-source) is valid when no fix is registered
- **OperationAnalysisContext.ContainingSymbol for lambdas**: resolves to enclosing named method, not the lambda
- **Discard variable name clash**: don't use `_` as param name if test code also uses `_ = expr`
- **`Assert.AreSame(null, null)` is a compile error**: use `(object)null` or typed variable
- **AvoidAssertAreSameWithValueTypes fires for struct-constrained T**: generic `where T : struct` has `IsValueType == true`
- **`[TestClass]` on structs**: CS0592 — only valid on classes
- **CultureMutation / CurrentDirectory / UndeclaredProcessGlobalStateMutation parallel-safety analyzers** (MSTEST0074/0075/0076) all share `ParallelSafetyHelper`, producing 3 fixture branches each:
  1. `[TestInitialize]`/`[ClassInitialize]` (class-scoped) → diagnostic + fix at class scope
  2. `[AssemblyInitialize]`/`[AssemblyCleanup]` → NO diagnostic (serialized behind semaphore, no race possible)
  3. `[GlobalTestInitialize]`/`[GlobalTestCleanup]` (global fixture) → diagnostic fires but NO fix offered (`GetResourceLockFixScope` returns null — global fixture has no effective single-class lock target)
  - As of 2026-08-05 all three analyzers' test files now cover all 3 branches (MSTEST0075 covered since PR #10383; MSTEST0074 and MSTEST0076 gap filled 2026-08-05).

## Testing Opportunities Backlog

1. **DependsOnShouldBeValidAnalyzer / TestFilterProviderShouldBeValidAnalyzer (MSTEST0078/0081)** — internal-target-class and accessibility gaps closed; revisit only if a concrete behavioral gap emerges.
2. **Analyzer edge cases (ongoing)** — Continue systematic coverage of untested paths in MSTest.Analyzers. MSTEST0074/0075/0076 fixture-branch gaps all closed.

## Tasks Run History (summarized)

| Date | Tasks |
|------|-------|
| 2026-10-07 | Task 2/3 (ConfigurationProviderHelpers.GetChildKeys: 9 tests), Task 7. |
| 2026-10-06 | Task 2/3 (MSBuild ModuleInfoRequest/RunSummaryInfoRequest serializer tests: 7 tests), Task 7. |
| 2026-10-05 | Task 2/3 (MSBuildCompatibilityHelper: 3 tests), Task 7. |
| 2026-10-04 | Task 2/3 (MSBuild FailedTestHelper.FromFailedTest: 9 tests), Task 7. |
| 2026-10-03 | Task 2/3 (HangDump serializer tests: ActivitySignalRequest/ConsumerPipeNameRequest/GetInProgressTestsRequest+Response, 6 tests), Task 7. |
| 2026-10-02 | Task 2/3 (Retry serializer round-trip tests: FailedTestRequest/GetListOfFailedTestsRequest+Response/TestRunCountsRequest/ArtifactRequest, 9 tests), Task 7. |
| 2026-10-01 | Task 2/3 (TcpMessageHandler reset/bare-LF: 2 tests), Task 7. |
| 2026-09-27 | Task 2/3 (ServerModeManager.Build: 3 tests), Task 7. |
| 2026-08-17 | Task 2 (broad Assert/CollectionAssert/StringAssert audit — no new zero-coverage gaps found; area is saturated), Task 5 (closed issue #10316 as confirmed-complete, 3rd verification), Task 7. No new PR this run — did not find a genuine, undertested, non-trivial gap after build validated. |
| 2026-08-13 | Task 3 (ReportFileWriterHelper.RetryWhenIOExceptionAsync unit tests, SharedExtensionHelpers), corrected #10316 status (still open, not closed as previously logged), Task 7. |
| 2026-08-10 | Task 2/5 (verified & closed issue #10316 — all File.* allowlist entries confirmed covered), Task 7. No new PR this run (DependsOnShouldBeValidAnalyzer checked, already has broad rule coverage). |
| 2026-08-09 | Task 3 (SharedFileSystemPathInTestAnalyzer MSTEST0077: File.CreateSymbolicLink pathToTarget negative, per issue #10316), Task 7 |
| 2026-08-08 | Task 3 (TestFilterProviderShouldBeValidAnalyzer MSTEST0081: filter-type vs constructor accessibility edge cases), Task 7 |
| 2026-08-07 | Task 3 (DependsOnShouldBeValidAnalyzer MSTEST0078: internal target class HasValidAccessibility edge cases), Task 7 |
| 2026-08-06 | Task 3 (MSTEST0077 SharedFileSystemPathInTestAnalyzer: AssemblyInitialize no-diagnostic + GlobalTestInitialize diagnostic edge cases), Task 7 |
| 2026-08-05 | Task 3 (MSTEST0074 + MSTEST0076: GlobalTestInitialize "diagnostic without fix" branch tests), Task 7 |
| 2026-08-02 | Task 3 (MSTEST0054 + MSTEST0044 edge-case tests), Task 7 |
| 2026-07-31 | Task 3 (CurrentDirectoryMutationUnderParallelizationAnalyzer: TestInitialize+AssemblyInitialize fixture edge cases), Task 7 |
| 2026-07-29 | Task 3 (CultureMutationUnderParallelizationAnalyzer MSTEST0076: 2 edge-case tests), Task 7 |
| 2026-07-28 | Task 3 (UnusedParameterSuppressor MSTEST0047: 2 edge-case tests), Task 7 |
| 2026-07-25 | Task 3 (DoNotStoreStaticTestContextAnalyzer: 2 edge-case tests), Task 7 |
| 2026-07-18 | Task 3 (NonNullableReferenceNotInitializedSuppressor: 2 edge-case tests), Task 7 |
| 2026-07-17 | Task 3 (MSTEST0038 AvoidAssertAreSameWithValueTypes: 3 edge-case tests), Task 7 |
| 2026-07-16 | Task 3 (MSTEST0070 MemberConditionShouldBeValid: 3 tests), Task 7 |
| 2026-07-15 | Task 3 (AvoidOutParameterOnAssertIsInstanceOfTypeFixer: 2 tests), Task 7 |
| 2026-07-14 | Task 3 (TestClassShouldBeValid static-class guard: 2 tests), Task 7 |
| 2026-07-13 | Task 3 (MSTEST0035 UseRetryWithTestMethod: 4 tests), Task 7 |
| 2026-07-10 | Task 3 (MSTEST0063: 4 tests), Task 7 |
| 2026-07-09 | Task 3 (MSTEST0061 + MSTEST0029 edge cases), Task 7 |
| 2026-07-07 | Task 3 (MSTEST0062), Task 4, Task 7 |
| ≤2026-07-06 | Tasks 3/4/7 for many MSTEST00xx analyzers |

An August sweep found extensive coverage for Assert/CollectionAssert/StringAssert methods; reassess against current code before proposing additional coverage.

## Run 2026-10-11 (run 38182339774) — DotnetTestConnection.IsVersionCompatible tests

- Task reconciliation: PR #11878 (retry-attempt supersession) and #11876 (console test execution filter selection) both green CI but blocked mergeable_state (awaiting maintainer review) — not actionable. No open testing-labeled issues.
- Task 2/3: continued core-internals sweep into ServerMode/DotnetTest/. `DotnetTestConnection` (474 LOC, internal, `InternalsVisibleTo` to `Microsoft.Testing.Platform.UnitTests`) is mostly async orchestration (handshake, named-pipe/http transport, server control channel) but has one pure static method: `IsVersionCompatible(protocolVersion, supportedProtocolVersions)` — semicolon-split exact-entry containment, zero direct tests.
- Added `DotnetTestConnectionTests.cs` (6 DataRow tests): exact match (first/mid/last position), absent version, partial-string non-match, substring-of-another-entry non-match (`"1.2.0"` vs `"1.20.0"` entry).
- Verified red/green: replaced `Split(';').Contains(...)` with raw `.Contains(...)` — 1/2872 failed exactly at `PartialVersionIsNotAMatch` (Actual: true); reverted — 0/2872 net8.0, 0/2873 net9.0, 22 pre-existing skips.
- Build succeeded (0 warnings) net8.0+net9.0. `dotnet format whitespace --verify-no-changes` clean.
- Created PR "Add unit tests for DotnetTestConnection.IsVersionCompatible" on branch `test-assist/dotnet-test-connection-version-compatibility`.
- Remaining candidates for future runs: rest of `DotnetTestConnection` (handshake property building via mocked `IClient`/`CommandLineHandler`, server control channel listen/cancel loop) — moderate effort, needs IClient/NamedPipeClient mocking; or pivot to Task 6 (test infrastructure) since pure-function low-hanging fruit is thinning.

## Run 2026-10-10 (run 38093201907) — ConsoleTestExecutionFilterFactory tests

- Task reconciliation: no open `[test-improver]`-prefixed PRs found (search returned 0). PR #11851 (FileLoggerProvider skip-move guard) confirmed merged 2026-10-09. RetryAttemptPropertyExtensions PR from 2026-10-09 run also merged. No open issues labeled `testing` found — Task 5 had nothing to action.
- Task 2/3: continued the `Microsoft.Testing.Platform` core-internals sweep (Requests/). Found `ConsoleTestExecutionFilterFactory` (selects TreeNodeFilter/TestNodeUidListFilter/NopFilter based on `--treenode-filter`/`--filter-uid` CLI options, wired into `ConsoleTestHost`) had zero direct unit tests.
- Added `ConsoleTestExecutionFilterFactoryTests.cs` (4 tests): neither-option→NopFilter, only-treenode-filter→TreeNodeFilter(exact pattern), only-uid-filter→TestNodeUidListFilter(exact ordered uids), both-set→throws (UnreachableException, asserted via full type name per `ApplicationStateGuardTests`'s cross-TFM pattern since UnreachableException is an internal polyfill on non-netcoreapp TFMs).
- Verified red/green: swapped the `(true,false)` switch arm to return `NopFilter` instead of `TreeNodeFilter` — new test failed exactly as expected (actual type NopFilter), 1/2870 failed; reverted, reran — 0/2870 net8.0, 0/2871 net9.0, 22 pre-existing skips.
- Build succeeded (0 warnings) net8.0+net9.0. `dotnet format whitespace --verify-no-changes` clean.
- Created PR "Add unit tests for ConsoleTestExecutionFilterFactory" on branch `test-assist/console-test-execution-filter-factory-tests`.
- Remaining candidates for future runs: `ServerTestExecutionFilterFactory`/`ServerTestExecutionRequestFactory` (trivial one-liner wrappers, likely too thin); Messages/ `TimingProperty`/`FileLocationProperty`/`OutputProperties` Equals/GetHashCode members are untested but no production code currently relies on their equality semantics (only ToString() is tested in TestNodePropertiesTests.cs) — low value unless a real equality-dependent consumer surfaces. Consider Task 6 (test infrastructure) next run since Requests/ low-hanging fruit is thinning.

## Run 2026-10-08 (run 37856580472) — FileLoggerProvider skip-move guard tests

- Task reconciliation: PR #11811 (ConfigurationProviderHelpers.GetChildKeys, originally our branch) was recreated/merged by a maintainer from `dev/amauryleve/configuration-child-key-tests` and closed as merged — treat as resolved, nothing to maintain. No open `[test-improver]`-prefixed PRs found.
- Task 2/3: continued the `Microsoft.Testing.Platform` core-internals sweep (Logging/). `TypeNameHelper` confirmed `[ExcludeFromCodeCoverage]` ported runtime code — not a candidate. Found `FileLoggerProvider.CheckLogFolderAndMoveToTheNewIfNeededAsync`'s early-return guard (`_customDirectory || testResultDirectory == currentDir`) had zero direct coverage — only the "needs to move" paths were tested in `DiagnosticLoggingInformationTests.cs`. Confirmed `customDirectory: true` is a real production path (set in `TestApplication.CreateLoggingState` for `--results-directory`/`--diagnostic-output-directory`/matching env vars).
- Added 2 tests to `DiagnosticLoggingInformationTests.cs`: custom-directory skip, already-in-target-directory skip. Both use `MockBehavior.Strict` `IFileSystem` so an unexpected `MoveFile` call fails loudly.
- Verified red/green: replaced the guard with `if (false)` — both new tests failed with `Moq.MockException` on the strict `MoveFile` setup (2/2866 failed); reverted, reran — 0/2866 failed, 22 pre-existing skips.
- Build succeeded (0 warnings) net8.0+net9.0. `dotnet format whitespace --verify-no-changes` clean.
- Created PR "Add unit tests for FileLoggerProvider relocation skip-move guard" on branch `test-assist/file-logger-provider-skip-move-tests`.
- Task 7: updated October issue #11698 — new Run History entry prepended, added new PR to Suggested Actions.
- Remaining candidates for future runs: `Microsoft.Testing.Platform` core internals still have zero-direct-test areas (Messages/ property types, `FileLoggerCategory` thin forwarding — likely too trivial); MSTest.Engine internal classes (architecturally blocked, unchanged). Consider Task 5 (issue comments) or Task 6 (test infrastructure) next run.

## Run 2026-10-09 (run 38001888846) — RetryAttemptPropertyExtensions.IsSupersededRetryAttempt tests

- Task reconciliation: no open `[test-improver]`-prefixed PRs found needing maintenance (search returned 0 open).
- Task 2/3: continued the `Microsoft.Testing.Platform` core-internals sweep (Messages/). Found `RetryAttemptPropertyExtensions.IsSupersededRetryAttempt` (internal extension on `TestNode`) had zero direct unit tests despite being consumed by 11+ report/consumer types (AzureDevOpsReporter, MSBuildConsumer, JUnitReportGenerator, RetryDataConsumer, HangDumpActivityIndicator, AbortForMaxFailedTestsExtension, SimplifiedConsoleOutputDeviceBase, TestApplicationResult, TrxDataConsumer, SlowTestReporterBase, VideoRecorderSessionHandler, GitHubActionsAnnotationReporter).
- Added `RetryAttemptPropertyExtensionsTests.cs` (4 tests): no property → false, IsSuperseded=true → true, IsSuperseded=false (final attempt) → false (the key distinguishing case), unrelated property present → false.
- Verified red/green: replaced `is { IsSuperseded: true }` with `is not null` (presence-only check) — 5 tests failed (new distinguishing test + 4 existing consumer tests that rely on the real semantics); reverted, reran — 0 failed.
- Build succeeded (0 warnings) net8.0+net9.0. Full `Microsoft.Testing.Platform.UnitTests` suite: 2870 total net8.0 (was 2866), 2871 total net9.0 (was 2866), 0 failed, 22 skipped (pre-existing), no regressions. `dotnet format whitespace --verify-no-changes` clean.
- Created PR "Add unit tests for RetryAttemptPropertyExtensions.IsSupersededRetryAttempt" on branch `test-assist/retry-attempt-property-extensions-tests`.
- Task 7: updated October issue #11698 — new Run History entry prepended, added new PR to Suggested Actions.
- Remaining candidates for future runs: `Microsoft.Testing.Platform` Messages/ area still has other property types worth a pass (e.g. `TimingProperties`, `OutputProperties`, `FileLocationProperties` — check for zero-direct-test gaps); MSTest.Engine internal classes (architecturally blocked, unchanged); Logging/ thin forwarders mostly trivial per prior runs.

## Last Run

2026-10-19 UTC (run 39338194570)

## Last Run (previous)

2026-10-18 UTC (run 39174297592)

## Run 2026-10-19 (run 39338194570) — CiRunSummaryExitCode tests

- Reconciliation: confirmed #12005/#12006 both merged 2026-10-19 (not just flagged — maintainer actually merged them directly rather than closing as redundant; their content landed as additional/duplicate-but-harmless commits). The *agent's own* `CiRunSummaryModuleIdentityTests.cs` work was separately re-landed by maintainer/Copilot-coding-agent as PR #12022 (confirmed merged, 10 tests, file present on `main` matches exactly). No open `[test-improver]`-prefixed PRs found. No open `testing`-labeled issues besides the Monthly Activity issue itself.
- Task 2/3: per prior run's suggestion, audited other `SharedExtensionHelpers` members for the same zero-direct-test pattern as `HasDuplicateModuleIdentity`. Found `CiRunSummaryExitCode` (IsTestResultOutcome/IndicatesFailure/GetName/GetReason, source-linked into both AzureDevOpsReport and GitHubActionsReport) had zero direct tests — only indirect exercise via each reporter's end-to-end markdown tests (e.g. `AzureDevOpsSummaryReporterTests.BuildAggregateMarkdown_ExplainsModuleAndRunExitCodes`).
- Added `CiRunSummaryExitCodeTests.cs` (7 tests, both reporter copies via the `ghactions` extern-alias pattern): IsTestResultOutcome/IndicatesFailure semantics, GetName known/out-of-range, GetReason known-code/out-of-range-fallback/final-hardcoded-literal-fallback (via a minimal `ResourceManager` subclass overriding `GetString` to return null, avoiding any dependency on an unrelated BCL resource set).
- Verified red/green: simultaneously swapped `IndicatesFailure`'s comparison to `GenericFailure` and dropped the final hardcoded fallback literal to `string.Empty` — exactly 3 of the new tests failed at the intended assertions (plus 7 pre-existing consumer tests rippled, confirming real-path wiring); reverted (clean diff), reran — 0/2862 failed net8.0 and net9.0, 66 skipped (pre-existing).
- Build succeeded (0 warnings) net8.0+net9.0. `dotnet format whitespace --verify-no-changes` clean (only the expected harmless F# warning).
- Created PR "Add unit tests for CiRunSummaryExitCode" on branch `test-assist/ci-run-summary-exit-code-tests`.
- Remaining candidates for future runs: `SharedExtensionHelpers` sweep for `CiRunSummaryModuleIdentity`/`CiRunSummaryExitCode` now complete — both have direct tests. `DotnetTestConnection`'s remaining async orchestration (needs fake `IClient`/`NamedPipeClient`) still open; otherwise consider Task 6 (test infrastructure) or a fresh area.

## Run 2026-10-17 (run 39076994810) — DotnetTestConnection.StartServerControlChannelAsync guard tests (redo)

- **Orphaned-PR discrepancy recurred again**: the 2026-10-16 run's reported PR (branch `test-assist/dotnet-test-connection-control-channel-guards`) never landed on `main` — `DotnetTestConnectionTests.cs` on `main` still had zero `StartServerControlChannelAsync` guard tests at the start of this run (confirmed via local checkout + grep, not GitHub search, per the established reconciliation process). No open `[test-improver]`-prefixed PRs found needing maintenance via GitHub search either. No open testing-labeled issues found this run. Issue #11698 (October Monthly Activity) only listed that one (now-confirmed-missing) PR as a suggested action.
- Task 2/3: redid the same goal — added 3 tests to `DotnetTestConnectionTests.cs` on a freshly named branch: `StartServerControlChannelAsync_EmptyPipeNameDespiteNegotiatedSupportDoesNotConnect`, `StartServerControlChannelAsync_AlreadyStartedDoesNotReplaceTheExistingClient`, `StartServerControlChannelAsync_CapabilityNotNegotiatedDoesNotConnectEvenWithAPipeName`. Added a `GetField<T>` helper alongside the existing `SetField` (extended to fall back to property reflection for `IsServerControlChannelSupported`, a private-setter auto-property, not a field).
- Verified red/green: simultaneously dropped all 3 guard terms (empty-pipe-name, already-started, capability-not-negotiated) — exactly 3/3273 failed at the intended assertions; reverted (file diff confirmed empty), reran — 0/3273 net8.0, 0/3274 net9.0, 22 pre-existing skips.
- Build succeeded (0 warnings) net8.0+net9.0. `dotnet format whitespace --verify-no-changes` clean.
- Created PR "Add unit tests for DotnetTestConnection.StartServerControlChannelAsync guard conditions" on branch `test-assist/dotnet-test-connection-control-channel-guards-2`.
- **Process note**: the orphaned-PR discrepancy, previously thought resolved after 2026-09-21, has now recurred at least once more (2026-10-16). Future runs MUST verify a prior run's claimed PR against local `main`/git history (grep for the expected test names) before trusting the Monthly Activity issue's "Suggested Actions" list at face value — do this reconciliation even when the issue only lists one item.
- Remaining candidates for future runs: `DotnetTestConnection`'s remaining async orchestration (`ConnectAndListenForServerControlAsync` connect-timeout/exception branches, `ListenForServerControlAsync` message loop incl. unknown-control-kind forward-compat branch, `OnExitAsync` bounded-wait-timeout branch) — needs a fake/mock `NamedPipeClient`-shaped `IClient` to drive the listen loop without a real OS pipe; moderate-to-high effort. Otherwise `DotnetTestConnection` is now close to fully covered — consider pivoting to Task 6 (test infrastructure) or a fresh area next run.

## Run 2026-10-12 (run 38319495889) — DotnetTestConnection.GetExecutionMode / GetAttemptNumber tests

- Task reconciliation: all 3 previously-tracked PRs confirmed merged — #11876 (console test execution filter selection), #11878 (retry-attempt supersession), #11889 (DotnetTestConnection.IsVersionCompatible). No open testing-labeled issues (Task 5 had nothing to action).
- Task 2/3: continued the `DotnetTestConnection` sweep. Found `GetExecutionMode` (Tool/Help/Discover/Run precedence) and `GetAttemptNumber` (env-var parsing with `>= 1` guard) — both private, zero direct tests.
- Added `DotnetTestConnectionGetExecutionModeAndAttemptNumberTests.cs` (12 tests) via reflection-invoked private methods on a real `DotnetTestConnection` built with the `DotnetTestHelperTests.cs` `CommandLineHandler` construction pattern. Covers precedence (Tool > Help > Discover > Run, including a `CommandLineParseResult` with non-null `ToolName` to exercise `HasTool`) and attempt-number edge cases (absent/empty→"1", valid positive ints, 0/negative/non-numeric→`InvalidOperationException`).
- Verified red/green: injected 2 simultaneous faults (precedence swap Discover-before-Help; dropped `>= 1` guard) — exactly 2/2945 failed at the intended assertions; reverted, reran — 0/2945 net8.0, 0/2946 net9.0, 22 pre-existing skips.
- Build succeeded (0 warnings) net8.0+net9.0. `dotnet format whitespace --verify-no-changes` clean.
- Created PR "Add unit tests for DotnetTestConnection.GetExecutionMode and GetAttemptNumber" on branch `test-assist/dotnet-test-connection-execution-mode-attempt-number`.
- Remaining candidates for future runs: `DotnetTestConnection`'s remaining async orchestration (`IsCompatibleProtocolAsync` handshake property building, server control channel listen/cancel loop, `SendMessageAsync`, `OnExitAsync`) — needs `IClient`/`NamedPipeClient` mocking, moderate effort; or pivot to Task 6 (test infrastructure) since pure-function low-hanging fruit in this class is now largely exhausted.

## Completed Work (recent, summarized)

Analyzer edge-case PRs from 2026-06 through 2026-08 (MSTEST0007/0024/0028/0029/0035/0038/0044/0047/0054/0061/0063/0070/0074/0076/0077/0078/0081, TestClassShouldBeValid, AvoidOutParameterOnAssertIsInstanceOfTypeFixer, UseExecuteAsyncOverrideFixer, DependsOnShouldBeValidAnalyzer, SharedFileSystemPathInTestAnalyzer) — all merged, analyzer area now saturated (see "Key Test Pattern Notes" above for the lasting gotchas these runs surfaced). PR (2026-08-12) RetryArtifactProcessor.ProcessAsync: 8 tests. PR (2026-08-13) ReportFileWriterHelper.RetryWhenIOExceptionAsync: 4 tests. PR (2026-09-08) MicrosoftExtensionsLoggingBuilderExtensions: 9 tests (gotcha: MEL vs MTP `ILoggerFactory`/`ILogger` namespace clash — use `MtpILogger`/`MtpILoggerFactory` aliases).

## Duplicate Monthly Activity Issues Note — RESOLVED 2026-08-06

Maintainer closed #10154 (as not_planned) on 2026-08-06. #10389 is now the sole open Monthly Activity 2026-08 issue — continue updating #10389 going forward. Do not recreate #10154.

## Testing Notes / Gotchas

- `--treenode-filter`/`--filter-uid` sometimes silently fall back to printing `--help` output for MSTest.Analyzers.UnitTests and Microsoft.Testing.Extensions.UnitTests instead of running tests. Workaround: run the assembly directly with no args (fast, full suite), or add `--report-trx --results-directory <dir>` and grep the generated `.trx` for specific test names to confirm they ran.
- `Microsoft.Testing.Extensions.UnitTests` uses MSTest Assert + Moq (not AwesomeAssertions). `ServiceProvider` (Platform, internal) and internal Retry types (e.g. `RetryArtifactProcessor`) are accessible via `InternalsVisibleTo`. Pattern: instantiate a real `ServiceProvider()` + `.AddService(fakeProcessor)` to register fake `IArtifactPostProcessor`s (mirrors `CtrfArtifactPostProcessorTests`).
- `IArtifactPostProcessor`/`ArtifactPostProcessingContext`/etc. are `[Experimental("TPEXP")]` — add `#pragma warning disable TPEXP` to any test file touching them.
- VSTHRD103 forbids sync `CancellationTokenSource.Cancel()` — use `await cts.CancelAsync()`.
- `[Embedded]`-decorated internal types (e.g. `DisposeHelper`, `TimeoutHelper`, `ApplicationStateGuard`) are compiled as *linked source* into consumer projects rather than shipped in `Microsoft.Testing.Platform.dll` proper — `InternalsVisibleTo` alone does NOT make them visible to `Microsoft.Testing.Platform.UnitTests` (CS0103). Fix: add a `<Compile Include="...\Helpers\XHelper.cs" Link="Helpers\XHelper.cs" />` line in the test `.csproj`'s existing "Embedded helpers from Microsoft.Testing.Platform" ItemGroup, following the pattern already used for `TimeoutHelper.cs` etc.
- New `.cs` test files MUST have UTF-8 BOM or `dotnet format whitespace --verify-no-changes` fails with `CHARSET: Fix file encoding`.

2026-08-18 UTC

## Completed Work (recent)

- PR (2026-08-18) — DisposeHelper.DisposeAsync (Microsoft.Testing.Platform, internal `[Embedded]` helper, previously 0 tests): added 6 tests covering null input, IAsyncCleanableExtension-only, IAsyncDisposable+IDisposable combo (net8/net9 — verifies DisposeAsync preferred over Dispose), IDisposable-only (netcoreapp vs net462 variants), both cleanable+disposable together, and plain object (no-op). Required linking DisposeHelper.cs into the test csproj (see gotcha above) since InternalsVisibleTo wasn't sufficient. Full Microsoft.Testing.Platform.UnitTests suite (net8.0): 2213 total, 2194 succeeded, 0 failed, 19 skipped (pre-existing).
- Confirmed PR #10635 (human-authored, open) already covers ReportFileWriterHelper.RetryWhenIOExceptionAsync — do not duplicate.
- Fallback candidates not yet used (still viable next run): `RetryThresholdPolicy` (Microsoft.Testing.Extensions.Retry, no tests — requires constructing a real `RetryFailedTestsPipeServer` with IServiceProvider/named-pipe deps; deprioritized as too heavy to mock cleanly).

## Older Run Details (2026-08-19 to 2026-09-06) — summarized

Full detail for these runs has been trimmed to keep this file within size limits; key lasting facts are captured in the 'Testing Notes / Gotchas' and 'Key Test Pattern Notes' sections above, and in the 'Tasks Run History (summarized)' table. Notable PRs from this window (all merged unless noted): StackTraceRegexHelper, ArtifactPostProcessingHelper (IsReparsePoint + OrderInputs), RunSettingsConfigurationProvider, SlowTestReporterBase (superseded-retry branch), ReportGeneratorBase, RunSettingsCommandLineOptionsProviderBase (browser guard), AzureDevOpsPublishConfigurationFactory, AzureDevOpsCommandLineProvider validation gaps, HangDump/CrashDump command-line providers, VideoRecorderCommandLineProvider, MicrosoftExtensionsLogging bridge (recovered from orphaned-PR discrepancy twice: 2026-09-05 and 2026-09-06).

## 2026-09-08 UTC (this run)

- Task 3: PR "Add unit tests for MicrosoftExtensionsLoggingBuilderExtensions" created (9 tests, both `AddMicrosoftExtensionsLogging` overloads). Full details above in "Completed Work" section.
- Task 7: issue #10920 (September) updated — new Run History entry prepended with this run's link, added new PR to Suggested Actions, removed the now-addressed backlog item, refreshed Discovered Commands wording (clarified `--treenode-filter`/`--filter-uid` unreliability applies broadly, not just one project).
- Task 2/3/4/5: not performed this run — full time budget spent on diagnosis + recovery of the orphaned PR + verification build/tests.
- Remaining candidates for future runs (unchanged): `MicrosoftExtensionsLoggingBuilderExtensions` (2 `AddMicrosoftExtensionsLogging` overloads, needs real `ILoggerFactory`/`ITestApplicationBuilder`); `Microsoft.Testing.Extensions.Telemetry` (`AppInsightTelemetryClient`/`AppInsightTelemetryClientFactory`, ~400 LOC, mock AppInsights SDK — do not hit live endpoint, firewall-blocked); `Microsoft.Testing.Extensions.AzureFoundry` (`OpenAIChatClientProvider`) unswept.

## Runs 2026-09-08 to 2026-09-15 — condensed summary

PRs from this window (all merged): #11130 (AppInsightTelemetryClientFactory + AppInsightsTelemetryProviderExtensions), #11199 (SummaryBudget, fixed once per Copilot Test Reviewer feedback), #11214 (GitHubActionsRepositoryRoot), #11232 (StepSummaryWriter.GetSummaryLength), #11254/#11260 (BoundedUtf8LineReader — #11260 superseded #11254 with maintainer review feedback), #11282 (PipeNameEnvironmentVariableProviderBase), #11329 (ReportEngineBase).

Key lasting gotchas from this window:
- **Copilot Test Reviewer bot** posts a mutation-style grading comment on every test-improver PR — check PR comments at the start of Task-4 passes; it catches weak assertions (relative comparisons, degenerate boundary values) that build+test-pass alone won't catch.
- Fetching an issue body via `issue_read` returns HTML-entity-escaped text (`&amp;`, `&#34;`) — run through `html.unescape()` before treating as literal markdown; also strip the trailing bot-generated footer before treating a fetched body as a clean editable base.
- Adding an optional `CancellationToken cancellationToken = default` parameter to a test helper triggers MSTEST0049 at every call site that doesn't pass an explicit argument — pass `CancellationToken.None` explicitly once introduced.
- GitHubActionsReport area (SummaryBudget → GitHubActionsRepositoryRoot → StepSummaryWriter) and BoundedUtf8LineReader/CI-run-summary-aggregation area are now considered well-covered/exhausted.

## Runs 2026-09-16 to 2026-09-22 — condensed summary

PRs from this window (all merged unless noted): RandomIdTests (Microsoft.Testing.Extensions.Retry.RandomId — 4 tests), RetryExtensionsTests (RetryExtensions.AddRetryProvider — 3 tests, required 2 recreation attempts due to a recurring "create_pull_request reports success but PR never appears on GitHub" discrepancy across 2026-09-17→20, confirmed present on `main` as of 2026-09-22), ActivityWrapper/OpenTelemetryEnvironmentVariables gap coverage (also hit the same orphaned-PR discrepancy; final version merged as PR #11451), CrashDumpFileNameHelper.GetDumpSearchPattern (4 tests).

Key lasting gotchas from this window:
- **Orphaned-PR discrepancy** (`create_pull_request` reports `success` but the PR/branch never appears on GitHub) recurred repeatedly (2026-08-30, 09-02, 09-05, 09-06, 09-17 through 09-20 for two items simultaneously) but did NOT recur from 2026-09-21 onward — process fix: always reconcile against local `main` file tree (not just GitHub search) at the start of each run before starting new work, since a shallow clone reliably reflects `main` while GitHub search/branch listing can lag.
- `RetryLifecycleCallbacks.IsEnabledAsync()` gates on the **pipename** option (`RetryFailedTestsPipeNameOptionName`), not `--retry-failed-tests` itself.
- `RetryDataConsumer.InitializeAsync()` requires `RetryLifecycleCallbacks` registered into the `ServiceProvider` before `BuildDataConsumersAsync` is called (mirrors real `TestHostBuilder.Modes.cs` order).
- `BuildDataConsumersAsync`/`BuildTestSessionLifetimeHandleAsync` for `CompositeExtensionFactory<T>`-registered extensions must share the same `alreadyBuiltServices` list across both calls or each creates its own singleton instance.
- `Activity.IsAllDataRequested` is always `true` for a plain `new Activity().Start()` regardless of listeners — need a dedicated `ActivitySource`+`ActivityListener` pair sampling `PropagationData` to get `IsRecording == false`.
- Internal API surface is tracked too: `InternalAPI/InternalAPI.Unshipped.txt` (parallel to `PublicAPI.*.txt`) — adding an internal forwarding method via `InternalsVisibleTo` requires an entry there or RS0051 fails the build.
- Analyzers area reconfirmed saturated (apparent gaps are just filename/project differences, e.g. source-generator variants live in `MSTest.SourceGeneration.UnitTests`). AzureFoundry, GitHubActionsReport/HtmlReport/JUnitReport, RandomId/RetryExtensions all confirmed resolved and removed from backlog.
## Runs 2026-09-23 to 2026-09-30 — condensed summary (ServerMode/IPC sweep)

PRs from this window (all merged): TestHostProcessPIDRequestSerializer, RpcIdParser.TryParseNumericId, DotnetTestHelper (PR #11545), PerRequestServerDataConsumer (PR #11552), ServerModeManager.Build, ServerControlMessage/WaitForServerControlRequest serializers, PassiveNode invalid-params/attachments (PR #11685).

Key lasting gotchas:
- `[Embedded]`-linked source files need explicit `<Compile Include=...>` entries in the test csproj — `InternalsVisibleTo` alone is not sufficient.
- `RpcIdParser` lives in namespace `Microsoft.Testing.Platform.ServerMode`, not the top-level namespace.
- Jsonite/`Json.*` family deprioritized as low-value (trivial wrappers or already covered indirectly).
- Hand-maintained resource accessors (`PlatformResources.cs` `IS_MTP_UNIT_TESTS` block) must be updated when a unit test needs a newly-referenced resource string (hit for `MissingClientPortFoJsonRpc`).
- `ServerModeManager`/ServerMode top-level + IPC serializer + `PassiveNode` sweep now largely exhausted.

## Run 2026-10-07 (run 37699199542) — ConfigurationProviderHelpers.GetChildKeys tests

- Task reconciliation: both prior-run PRs merged — #11787 (MSBuild IPC serializers) and #11767 (MSBuildCompatibilityHelper). No open `[test-improver]`-prefixed PRs found needing maintenance.
- Task 2/3: with the MSBuild/serializer sweep exhausted, pivoted to core `Microsoft.Testing.Platform` internals (Configurations/, Helpers/, Messages/, Requests/, Logging/) flagged in prior runs as "zero-direct-test but needs a dedicated look". Found `ConfigurationProviderHelpers.GetChildKeys` — the hierarchical key-splitting logic shared by `CommandLineConfigurationProvider`, `EnvironmentVariablesConfigurationProvider`, and `JsonConfigurationProvider` — had zero direct unit tests (only incidental exercise via hand-rolled test-double providers in `CommandLineConfigurationProviderTests.cs`/`AggregatedConfigurationTests.cs`).
- Added `ConfigurationProviderHelpersTests.cs` (9 tests): top-level segments (null parent), immediate-children extraction, dedup, non-matching-prefix exclusion, exact-parent-path-match exclusion (empty remainder), case-insensitive prefix match, case-insensitive dedup, empty input, no-delimiter key with null parent.
- Gotcha confirmed: MSTEST0068/MSTEST0037 analyzers push `Assert.AreSequenceEqual(expected, actual, SequenceOrder.InAnyOrder)` over `CollectionAssert.AreEquivalent`, and `Assert.HasCount`/`Assert.IsEmpty` over `Assert.AreEqual(count, ...)` — worth remembering as the default pattern for new collection-equality assertions in this repo (not just `CollectionAssert.Subset`/`Membership` as previously noted).
- Build succeeded (0 warnings) net8.0+net9.0. Full `Microsoft.Testing.Platform.UnitTests` suite: 2789 total net8.0 (was 2780), 2790 total net9.0 (was 2781), 0 failed, 22 skipped (pre-existing), no regressions. `dotnet format whitespace --verify-no-changes` clean.
- Created PR "Add unit tests for ConfigurationProviderHelpers.GetChildKeys" on branch `test-assist/configuration-provider-helpers-tests`.
- Task 7: updated October issue #11698 — new Run History entry prepended, added new PR to Suggested Actions, confirmed both prior PRs (#11787, #11767) merged and removed from action list.
- Remaining candidates for future runs: `Microsoft.Testing.Platform` core internals still have many zero-direct-test classes (Messages/ property types, Requests/TreeNodeFilter internals already covered via `TreeNodeFilterTests.cs`, Logging/ `TypeNameHelper`/`FileLoggerProvider`) — worth another targeted pass; `ObjectPool<T>` is `[ExcludeFromCodeCoverage]` ported Roslyn code, not a candidate; `CountDownEventExtensions`/`ArgumentGuard` already have adequate coverage via `CountDownEventTests.cs` and indirect `ArgumentGuard.Ensure` exercise (initially misidentified as gaps — corrected after closer look at `test/UnitTests/Microsoft.Testing.Platform.UnitTests/Helpers/`); MSTest.Engine internal classes (architecturally blocked, unchanged).

## Run 2026-10-06 (run 37543546908) — MSBuild ModuleInfoRequest/RunSummaryInfoRequest serializer tests

- Task reconciliation: PR #11741 (HangDump serializers) and #11750 (FailedTestHelper) merged. PR #11728 (Retry serializers) merged. PR #11767 "Add direct unit tests for MSBuildCompatibilityHelper" is open (state/approved, blocked mergeable_state — likely branch-protection/review gate, not a CI failure) — not actionable by this agent, left for maintainer.
- Task 2/3: swept remaining Platform extension projects for zero-direct-test classes (CrashDump, VideoRecorder, GitHubActionsReport, Hosting, Configuration, Telemetry, OpenTelemetry, AzureFoundry all confirmed already covered). Found `ModuleInfoRequestSerializer` and `RunSummaryInfoRequestSerializer` (`src/Platform/Microsoft.Testing.Extensions.MSBuild/Serializers/`) — MSBuild IPC serializers analogous to the already-covered Retry/HangDump ones — had zero direct tests (only `FailedTestInfoRequestSerializer` was covered, via `FailedTestHelperTests.cs` indirectly through `FailedTestInfoRequest`).
- Added `MSBuildSerializersTests.cs` (7 tests) in `Microsoft.Testing.Platform.MSBuild.UnitTests`: serializer ID assertions, `ModuleInfoRequest` round-trip (all fields + empty strings), `RunSummaryInfoRequest` round-trip (all fields, null-duration→empty-string normalization, AllowSkipped=false). Reused the `extern alias PlatformMSBuild` + reflection-based Serialize/Deserialize invocation pattern from `RetrySerializersTests.cs`/`HangDumpSerializersTests.cs` (serializer base type is `[Embedded]`, source-linked into both `Microsoft.Testing.Extensions.MSBuild` and `Microsoft.Testing.Platform.MSBuild`).
- Build succeeded (0 warnings) net8.0+net9.0. Full `Microsoft.Testing.Platform.MSBuild.UnitTests` suite: 219 total (was 216), 0 failed, 1 skipped (pre-existing), no regressions. `dotnet format whitespace --verify-no-changes` clean.
- Created PR "Add unit tests for MSBuild ModuleInfoRequest/RunSummaryInfoRequest serializers" on branch `test-assist/msbuild-serializers-tests`.
- Task 7: updated October issue #11698 — new Run History entry prepended, added new PR to Suggested Actions, noted #11728 (Retry serializers) merged, and #11767 (MSBuildCompatibilityHelper) is open+approved but blocked (not actionable here).
- Remaining candidates for future runs: MSTest.Engine internal classes (architecturally blocked, unchanged); `Microsoft.Testing.Platform.MSBuild` + `Microsoft.Testing.Extensions.MSBuild` area now considered well-covered (FailedTestHelper, MSBuildCompatibilityHelper, and both MSBuild serializers done); broader `src/Platform/Microsoft.Testing.Platform` core (Messages/, Requests/, OutputDevice/Terminal/, Logging/, Configurations/, Helpers/) has many zero-direct-test internal classes but most are large/complex orchestration types (TestFrameworkManager, OutputDeviceManager, terminal rendering) better suited for a dedicated future deep-dive rather than a quick sweep; pivot next run to Task 5 (issue comments) or Task 6 (test infrastructure) given the extension-project low-hanging fruit is now largely exhausted.

## Run 2026-10-05 (run 37385432650) — MSBuildCompatibilityHelper tests

- Task reconciliation: no open `[test-improver]`-prefixed PRs found (search returned 0 open; PRs #11741/#11728/#11685/etc. all previously merged/closed) — nothing to maintain this run.
- Task 2/3: picked up standing backlog item `MSBuildCompatibilityHelper` (`src/Platform/Microsoft.Testing.Platform.MSBuild/Tasks/MSBuildCompatibilityHelper.cs`) — had zero direct tests.
- Added `MSBuildCompatibilityHelperTests.cs` (3 tests): `SupportsMultiLine`/`SupportsTerminalLoggerWithExtendedMessages` assert `true` against the real loaded MSBuild 17.11.48 assembly (repo-pinned version already exceeds the 17.10.0 feature thresholds — faking an older MSBuild version isn't practical, documented via comment instead); `TryWriteExtendedMessage` happy-path test uses a mocked `IBuildEngine` (same Moq pattern as `MSBuildTests.cs`) and asserts the logged `ExtendedBuildMessageEventArgs` type/message/importance/metadata.
- Verified via scratch console app that `Features.CheckFeatureAvailability("TerminalLogger_MultiLineHandler")` returns `Available` and `AssemblyFileVersionAttribute` on `Microsoft.Build.Framework` resolves to `17.11.48.46605` in this sandbox — confirms the "Supports*" tests exercise the true positive branch deterministically.
- Build succeeded (0 warnings) net8.0+net9.0. Full `Microsoft.Testing.Platform.MSBuild.UnitTests` suite: 216 total (was 213), 0 failed, 1 skipped (pre-existing), no regressions. `dotnet format whitespace --verify-no-changes` clean.
- Created PR "Add unit tests for MSBuildCompatibilityHelper" on branch `test-assist/msbuild-compatibility-helper-tests`.
- Task 7: updated October issue #11698 — new Run History entry prepended, added new PR to Suggested Actions, removed the now-addressed MSBuildCompatibilityHelper backlog item.
- Remaining candidates for future runs: MSTest.Engine internal classes (architecturally blocked, unchanged); other report-provider command-line providers not yet swept; consider Task 5 (issue comments) or Task 6 (test infrastructure) next run since MSBuild platform area is now well-covered.

## Run 2026-10-04 (run 37241816633) — MSBuild FailedTestHelper tests

- Task reconciliation: no open `[test-improver]`-prefixed PRs needed maintenance; PR #11741 (HangDump serializers) is green/approved by Copilot reviewer, awaiting maintainer merge. PR #11728 (Retry serializers) was merged; PR #11708 (TcpMessageHandler) was merged.
- Task 2/3: ServerMode/IPC/Retry/HangDump serializer sweep confirmed exhausted (checked CrashDump/VideoRecorder — no named-pipe serializers there; checked Configuration/AI/OpenTelemetry extension areas — all already covered). Found `FailedTestHelper.FromFailedTest` (`src/Platform/Microsoft.Testing.Platform.MSBuild/Tasks/FailedTestHelper.cs`) — builds the MSBuild failed-test error message/location — had zero direct tests.
- Added `FailedTestHelperTests.cs` (9 tests): stack-trace location resolution + CodeFilePath/targetPath fallbacks, canceled vs failed error code, multiline message (expected/actual/stack trace sections), non-multiline message (lowPriorityMessage, single-line stripping, place omission, long-message shortening).
- **New gotcha**: `FailedTestInfoRequest` (in `Microsoft.Testing.Extensions.MSBuild.Serializers` namespace) is source-linked (`<Compile Include>`) into both `Microsoft.Testing.Extensions.MSBuild.csproj` and `Microsoft.Testing.Platform.MSBuild.csproj`. The `Microsoft.Testing.Platform.MSBuild.UnitTests` test project references both assemblies unaliased, so an unaliased reference to this type is CS0433-ambiguous. Fix: alias the `Microsoft.Testing.Platform.MSBuild` ProjectReference with `Aliases="global,PlatformMSBuild"` (keeps it usable unaliased for other files) and in the new test file add `extern alias PlatformMSBuild;` + `using FailedTestInfoRequest = PlatformMSBuild::Microsoft.Testing.Extensions.MSBuild.Serializers.FailedTestInfoRequest;`.
- MSTEST0046 requires `Assert.Contains(substring, value)` (not `StringAssert.Contains(value, substring)`) for new substring checks in this repo; MSTEST0037 requires `Assert.IsLessThanOrEqualTo(upperBound, value)` instead of `Assert.IsTrue(value <= bound)`.
- Build succeeded (0 warnings) net8.0+net9.0. Full `Microsoft.Testing.Platform.MSBuild.UnitTests` suite: 148 total (was 139), 0 failed, 1 skipped (pre-existing, platform-gated), no regressions on both TFMs. `dotnet format whitespace --verify-no-changes` clean.
- Created PR "Add unit tests for FailedTestHelper.FromFailedTest" on branch `test-assist/msbuild-failed-test-helper-tests`.
- Task 7: updated October issue #11698 — new Run History entry prepended, added new PR to Suggested Actions, refined backlog (MSBuild area: FailedTestHelper done, MSBuildCompatibilityHelper remains a candidate — needs faking MSBuild's assembly version / Features.CheckFeatureAvailability, moderate effort).
- Remaining candidates for future runs: `MSBuildCompatibilityHelper` (version/feature-gate helper in same project); MSTest.Engine internal classes (architecturally blocked, unchanged); other report-provider command-line providers not yet swept.

## Run 2026-10-03 (run 37162750314) — HangDump named-pipe serializer tests

- Task reconciliation: no open `[test-improver]`-prefixed PRs needed maintenance (PR #11708 Retry serializers still pending review).
- Task 2/3: picked up standing backlog item (HangDump IPC serializers) — found `ActivitySignalRequestSerializer`, `ConsumerPipeNameRequestSerializer`, `GetInProgressTestsRequestSerializer`, `GetInProgressTestsResponseSerializer` (all in `src/Platform/Microsoft.Testing.Extensions.HangDump/Serializers/`) had zero direct serializer-level tests.
- Added `HangDumpSerializersTests.cs` (6 tests): singleton round-trip, pipe-name round-trip, empty-record request, response with multiple entries/empty array/Unicode test name.
- Build succeeded (0 warnings). Full `Microsoft.Testing.Extensions.UnitTests` net9.0 suite: 2081 total (was 2075), 0 failed, 51 skipped (pre-existing), no regressions. `dotnet format whitespace --verify-no-changes` clean.
- Created PR "Add unit tests for HangDump named-pipe serializers" on branch `test-assist/hangdump-serializer-tests`.
- Task 7: updated October issue #11698 — new Run History entry prepended, added new PR to Suggested Actions, removed the now-addressed HangDump backlog item, noted ServerMode/IPC/Retry/HangDump sweep as fully exhausted.
- Remaining candidates for future runs: MSTest.Engine internal classes (architecturally blocked, unchanged); pivot to Task 5 (issue comments) or Task 6 (test infrastructure), or re-scan other extension projects (CrashDump, VideoRecorder) for similar thin-plumbing zero-coverage gaps.

## Runs 2026-10-01 to 2026-10-02 — condensed summary

PR (2026-10-01, merged): TcpMessageHandler IOException-wrapped reset + bare-LF tolerance (2 tests). PR (2026-10-02, merged): Retry named-pipe serializers (9 tests, `RetrySerializersTests.cs`).
Key lasting gotcha: `NamedPipeSerializer<T>`/`INamedPipeSerializer` are `[Embedded]` linked-source types — each consuming project compiles its own private copy, so they are NOT type-identical across assemblies even with `InternalsVisibleTo`. Use the reflection-based `Serialize`/`Deserialize` invocation pattern (`GetMethods(...).Single(...)`), not a shared generic helper typed on the embedded base class.
