# Diagnostic log quality: investigation and decisions

## Problem and contract

Make MSTest and Microsoft.Testing.Platform `.diag` files useful when read away
from the machine that produced them. Preserve log levels, message bodies,
exception details, redaction, flushing, file naming, and process exit behavior.
No new public API or command-line options are needed.

The producer is `Microsoft.Testing.Platform` and its `FileLogger`; consumers
include MSTest's synchronous trace bridge and asynchronous platform/extensions
logging. The diagnostic file is plain text, not a terminal-rendering protocol.
Use the existing round-trip timestamp/category/level/message format for every
write path. Consumers parsing the old synchronous bracketed format must adapt.
No handshake, fallback protocol, or package-version negotiation changes.

## Research and experiments

2026-11-30, baseline: generated six logs from the net10.0 MTP unit-test host
(MSTest runner) using passing, synchronous-flush, unmatched-filter, malformed
UTF-8, unknown-option, and Warning-only runs. Observed exits were respectively
0, 0, 8, 0, 5, and 8. The malformed-UTF-8 case is an existing passing test,
not an intentionally failed test. Local captures are in
`artifacts/diag-audit/baseline` (not committed; may contain machine-local data).

Confirmed findings:

| Finding | Decision |
| --- | --- |
| Synchronous flush mixes ISO timestamps with `[HH:mm:ss.fff category - LEVEL]` in the same file. | Route synchronous `Log` through the same formatter as `LogAsync` and queued writes. Preserve complete dates and offsets. |
| Relative arguments cannot be resolved from the log alone because the working directory is absent. | Log the process working directory at Information level. Do not confuse the CLI's results-directory base override with the process working directory. |
| `TotalAvailableMemoryBytes(GB): 137` has contradictory units and discards precision. | Report the actual byte count as `TotalAvailableMemoryBytes`. |
| `TESTINGPLATFORM_DEFAULT_HANG_TIMEOUT: ''` gives no effective timeout. | Retain the raw override and also log the effective infrastructure timeout. This is not the test timeout or hang-dump timeout. |
| A missing configuration file throws to stderr but the log stops before recording the cause. | Log host-construction exceptions and dispose/drain the unowned diagnostic provider before rethrowing. Preserve the original exception type and stack; retain non-fatal diagnostic-write and disposal failures independently in `Exception.Data` under `Microsoft.Testing.Platform.DiagnosticLogWriteFailure` and `Microsoft.Testing.Platform.DiagnosticLogDisposeFailure`. |
| Warning-only logs can be empty on a successful or zero-test run. | Expected severity filtering; do not bypass the requested level or invent warnings. |
| Trace messages include verbose test-node records and repeated assembly-resolution details. | Retain detail at the selected level in this change; compact record design and MSTest discovery logging need separate behavioral investigation. |

The initial targeted build with a global `TargetFrameworks=net10.0` override
hit NU1510 in unrelated reporter references. Overriding `NoWarn` then replaced
the repository's TPINTERNAL suppression. Neither is a product regression;
subsequent validation uses the unmodified framework configuration.

Eleven additional runs used packed `Microsoft.Testing.Platform` 3.0.0-dev
and `MSTest.TestAdapter` / `MSTest.TestFramework` 5.0.0-dev on net10.0:
MTP mixed logging with each flush mode, MSTest pass/fail/skip/discovery/no-match,
MSTest synchronous flush, invalid CLI, Information verbosity, and missing config.
The missing-config process retained the Windows CLR exception exit
`-532462766`; its log contained no exception. The two synchronous samples had
respectively 2 and 11 bracketed records mixed with ISO records.

The full SDK-MSBuild pack initially failed on UWP targets requiring desktop
MSBuild. `.\build.cmd -pack -bl` then succeeded. Independently generated
consumers required explicitly disabling inherited repository build/central
package settings and replacing inherited source mappings. These setup failures
are not diagnostic product failures.

### Review iterations

1. Formatter/caller review found three existing category/relocation assertions
   still encoding the old synchronous prefix. Updated them to the shared format
   rather than weakening their exact-output checks.
2. Cross-target/lifetime review found a new assertion depending on modern .NET's
   async stack formatting; .NET Framework uses compiler-generated state-machine
   frame names. Assert the exception identity, file path, and provider frame
   instead. The startup regression opens the log exclusively before explicit
   builder cleanup, proving that the failing build releases the handle itself.
   Added real package-consuming cases to the existing serialized diagnostic
   acceptance fixture, with child-only environment overrides and distinct output
   folders per invocation. A full pack also caught MSTEST0049 on the new
   asynchronous test-file read; use a synchronous read for this small local file,
   consistent with the existing helper.
3. Package/provenance and final-diff review caught an incorrect new acceptance
   expectation: the infrastructure launches children in the executable's
   directory, not the outer host's current directory
   (`ProcessFactory.Start`). Corrected the expected child directory and reran
   the complete diagnostic class. Reviewed disabled/severity-filtered paths,
   original exception propagation, unchanged registration guards, API baselines,
   source linking, per-test state, and oldest-target APIs; no further product
   findings remained. Both test assemblies retain method-level parallelism with
   CPU-count workers. Existing class-level exclusions protect process-global
   environment/culture mutations and the shared generated acceptance asset;
   standalone formatter tests use instance-owned mocks and streams.
4. Review of simultaneous startup-write/disposal failure and the global
   unhandled-exception subscription changed the failure contract: wrapping the
   construction exception in `AggregateException` breaks caller type filters,
   while a subscribed process handler can retain a logger that failed-build
   cleanup has disposed. The builder now clears that logger before cleanup,
   keeps the exit policy subscribed, and records the two secondary failures on
   the original exception under the keys above. Non-fatal filters protect both
   construction diagnostics and cleanup; fatal exceptions propagate. Added
   focused unit and child-process regressions. The fatal-filter unit case
   verifies that an `AccessViolationException` is rethrown without clearing or
   disposing the logger; this case was not separately run against a
   behavior-removal counterfactual. Both builder tests and all four existing
   unhandled-handler cases passed; the package-consuming child-process
   regression also passed with the fixed package. The original-package
   counterfactual failed at its intended finalizer-timeout assertion.

## Alternatives and decision

Keep the established asynchronous format rather than inventing a third format,
adding a parser/schema, or changing all asynchronous callers to the older
time-only format. Only prefix formatting changes; multiline bodies stay intact.
Header additions use existing environment/timeout services and do not enumerate
environment variables or weaken argument redaction.

Keep startup reporting at the builder ownership boundary rather than catching
only JSON errors: extension/service construction can fail there too, and no
application is returned to dispose the logger. Registration/multiple-build
guards stay outside the catch so invalid calls cannot dispose a running
application's provider. Preserve the construction exception rather than
aggregating it with diagnostic failures: the caller may depend on its concrete
type, and `throw;` keeps the original stack. Diagnostic write and disposal
exceptions remain independently inspectable through the documented
`Exception.Data` keys, so neither is silently discarded. Clear the global
handler's logger under the same lock used for logging before disposing the
provider; this waits for an in-flight log and prevents subsequent callbacks
from touching the disposed sink, without unsubscribing or changing the
process-exit policy. Fatal exceptions are excluded from diagnostic and cleanup
catches. No public API, timeout, or console write is introduced.

## Validation and demonstration

The isolated comparison combines the original platform binary from baseline
`e1bfb271d1553456678842dafc9a7103ede13da2` with the newly compiled tests.
Seven focused cases executed: six detected missing behavior, one passed
(queued logging already had the correct format), zero skipped, process exit 2.
The failed-build cases detected the still-open diagnostic file before checking
its content; this is the intended missing teardown contract, not test setup.
The other failures detected the old prefix, missing working directory, missing
effective timeout, and mislabeled memory. These final assertions were rerun in
both source states after review.

| Requirement / risk | Automated E2E evidence | Surface |
| --- | --- | --- |
| Both write APIs preserve dates, offsets, markup, quotes, and Unicode. | `Diag_MixedLogging_HasConsistentRecordsAndActionableHeader`, both flush modes for every supported consumer TFM; `Log_MixedSyncAndAsyncCalls_PreserveTimestampAndExceptionDetails` adds midnight rollover and a nonzero offset. | Plain-text `.diag` records; no terminal/HTML protocol. |
| Useful startup context without bypassing verbosity. | Same packed mixed-logging case plus existing diagnostic verbosity/header unit tests; packed MSTest execution/discovery scenarios. | Header working directory, timeout and memory units; empty Warning-level logs remain permitted. |
| Failed host construction preserves and flushes the original cause. | `Diag_WhenConfigurationIsMissing_FlushesOriginalException`, both modes for every consumer TFM, and `Diagnostic_WhenBuildFails_FlushesExceptionBeforeRethrowing`. | Exception type, missing file path, original stack, and released file handle. |
| Secondary diagnostic write and disposal failures do not replace the construction exception. | `BuildAsync_WhenDiagnosticWriteAndDisposeFail_PreservesConstructionExceptionAndBothDiagnosticFailures`. | Release/net10.0: 1 passed. Asserts original exception identity/type/stack, both `Exception.Data` failures, and clearing the handler logger before disposal. The original-production comparison failed at the exception-type assertion. |
| Fatal construction exceptions bypass diagnostic logging and cleanup. | `BuildAsync_WhenFatalConstructionFailureOccurs_DoesNotWriteOrDisposeDiagnosticProvider`. | Release/net10.0: passed in the focused six-test run; verifies exception identity and that the logger remains registered until normal cleanup. No separate behavior-removal counterfactual was run for this case. |
| A post-subscription capabilities-factory failure leaves unhandled-exception logging safe and preserves fail-fast behavior. | `Diagnostic_WhenCapabilitiesFactoryFailsAfterUnhandledExceptionSubscription_ExitPolicyRemainsSafe`, using a package-consuming child process. | Fixed package: 1 passed; the child fails under the unobserved-task policy, records the handler marker and original exception, and has no finalizer timeout or `ObjectDisposedException`. The original-package run failed at the expected finalizer-timeout assertion. |

Final validation also uses packed MTP-only/MSTest consumers exercising
pass/fail/skip/discovery/no-match, configuration failure, and both flush modes.
Inspect actual text files, not terminal wrapping, because `.diag` files are the
affected surface. No HTML, IDE, or hosted-service UI is changed.

### Executed results

Windows x64, Debug, pinned SDK `12.0.100-alpha.1.26570.125`, .NET 10.0.15,
.NET 11.0.0, and .NET Framework 4.8 (net462 target):

| Run | Result |
| --- | --- |
| `.\build.cmd -pack -bl` | Exit 0, 0 warnings/errors. Desktop MSBuild packs the full shipping layout. |
| Focused unit selection on net10.0 / net11.0 / net462 | Exits 0; respectively 205 / 205 / 201 passed, none failed/skipped. Includes file logging, category forwarding, relocation, headers, verbosity and startup-failure cases. |
| Same seven final unit regression cases with the original platform binary | Exit 2; 6 failed, 1 passed, 0 skipped. This predates the review-fix tests below. |
| Complete `DiagnosticTests` package-consuming acceptance class | Exit 0; 65 passed, none failed/skipped. Inner consumers target net10.0, net11.0 and net462. |
| Same six new acceptance cases with the original packed platform | Exit 2; 6 failed at the intended missing-header/error assertions, none skipped. This predates the review-fix child-process test below. |
| Same six new acceptance cases after restoring the fixed package | Exit 0; 6 passed, none skipped. Execution verifier reconciled all six source-planned identities with TRX. This predates the review-fix child-process test below. |
| Review-fix unit regressions and existing handler cases | Both `TestApplicationBuilderDiagnosticFailureTests` methods passed; `UnhandledExceptionHandler_RealChildEventsPreserveWorkflowConsoleAndCriticalLog` passed all 4 data rows. Combined result: 6 passed, none failed/skipped. Ran from the Release/net10.0 unit-test host with method-level parallelism (32 workers). |
| Review-fix package-consuming acceptance regression | Release/net12.0 outer host: independent discovery found 1 test; execution verifier reported planned/selected/executed/passed = 1/1/1/1, failed/skipped = 0/0, exit 0. The inner host targets net11.0. |
| Fresh-cache manual MTP/MSTest consumers | Twelve scenarios passed independent exit/content checks. No bracketed record prefixes remain. Pass/fail/skip/discovery/empty/invalid exits remain 0/2/0/0/8/5. Uncaught missing-config exit remains `-532462766` and now has exception details in the log. |
| Configured infrastructure timeout (`TESTINGPLATFORM_DEFAULT_HANG_TIMEOUT=17s`) | Fresh process exits 8 for its empty framework; header reports `00:00:17`, not the default. |
| Diagnostics-disabled MSTest passing run | Exit 0. Existing unit and acceptance cases also cover diagnostic opt-out. |
| Warning-only successful MSTest run | Exit 0; generated diagnostic file remains empty, preserving severity filtering. |

Commands from the worktree root (invoke the Framework unit-test `.exe` directly
instead of `dotnet <dll>`; substitute net11.0 for the other modern target):

```powershell
.\.dotnet\dotnet.exe build test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -c Debug -bl:artifacts\diag-audit\green-build.binlog
.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Platform.UnitTests\Debug\net10.0\Microsoft.Testing.Platform.UnitTests.dll --filter "FullyQualifiedName~FileLogger|FullyQualifiedName~DiagnosticLoggingInformationTests|FullyQualifiedName~TestApplicationDiagnostic" --report-trx --report-trx-filename net10.0.trx --results-directory artifacts\diag-audit\green-final
.\.dotnet\dotnet.exe build test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj -c Debug -bl:artifacts\diag-audit\acceptance-build.binlog
.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Debug\net12.0\Microsoft.Testing.Platform.Acceptance.IntegrationTests.dll --filter "FullyQualifiedName~DiagnosticTests" --report-trx --report-trx-filename diagnostics.trx --results-directory artifacts\diag-audit\acceptance-green
```

Each listed build succeeded with exit 0. The outer acceptance host targets
net12.0; this is distinct from its generated net10.0/net11.0/net462 consumers.
The review-fix acceptance host build used
`.\.dotnet\dotnet.exe build test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj -c Release -f net12.0 --no-restore -bl:artifacts\tmp\ReviewLifecycleFatal\acceptance-build.binlog`
and succeeded with zero warnings/errors. Its exact filtered run was:

```powershell
$env:DOTNET_ROOT = Join-Path (Get-Location) '.dotnet'
.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Release\net12.0\Microsoft.Testing.Platform.Acceptance.IntegrationTests.dll --filter-uid 104860f7-7d5d-8153-a2e4-a3d8da41f4ab --report-trx --report-trx-filename diagnostic-lifecycle-final.trx --results-directory artifacts\tmp\ReviewLifecycleFatal\acceptance
```

Result: exit 0; 1 planned/selected/executed/passed, 0 failed/skipped. The
separate Release/net10.0 unit build with a global TFM narrowing emitted the
test and references but exited 1 because existing NU1510 warnings in
JUnitReport/CtrfReport were elevated; this is not counted as a successful
build. The full all-target unit-project build below succeeded.

After adding the fatal-exception regression, the full unit-test project was
built successfully for all configured target frameworks with
`.\build.cmd -projects test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -c Release -bl`
(exit 0, zero warnings/errors). The focused Release/net10.0 run used:

```powershell
.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Platform.UnitTests\Release\net10.0\Microsoft.Testing.Platform.UnitTests.dll --filter 'FullyQualifiedName~BuildAsync_WhenDiagnosticWriteAndDisposeFail_PreservesConstructionExceptionAndBothDiagnosticFailures|FullyQualifiedName~BuildAsync_WhenFatalConstructionFailureOccurs_DoesNotWriteOrDisposeDiagnosticProvider|FullyQualifiedName~UnhandledExceptionHandler_RealChildEventsPreserveWorkflowConsoleAndCriticalLog' --report-trx --report-trx-filename review-fix.trx --results-directory artifacts\tmp\ReviewLifecycleFatal\results
```

Result: exit 0; 6 passed, none failed/skipped, with method-level parallelism
enabled at 32 workers. The TRX is local at
`artifacts\tmp\ReviewLifecycleFatal\results\review-fix.trx`.

The fixed shipping package used by the acceptance run was
`Microsoft.Testing.Platform.3.0.0-dev.nupkg`, SHA-256
`1F01A21F19450AF986192656EECD00851A28A36EB3A43167E531D614F3A9AF4E`.
The generated consumer's `project.assets.json` resolved
`Microsoft.Testing.Platform/3.0.0-dev` from its run-specific package cache and
selected `lib/net11.0/Microsoft.Testing.Platform.dll`. That package member,
the generated consumer output, and the cloned child-host sidecar all had SHA-256
`FA03FE89F5492C4A83389858C088EF3778DA9A5BD71FBF120969CEB0ED8CEB37`.
The cache was removed by assembly cleanup; the retained restore assets and
executed clone establish the selected package path and payload provenance.

The targeted build command without restore must use the repository's existing
`NUGET_PACKAGES` value. An earlier attempt with an empty, overridden cache failed
before test execution because the VSTestBridge filtering references were absent;
this was a restore/cache setup failure, not product evidence.
The red unit selection is the union of
`Log_MixedSyncAndAsyncCalls_PreserveTimestampAndExceptionDetails`,
`Diagnostic_LogStartsWithVersionRuntimeAndProcessInformation`,
`Diagnostic_AtTraceLevel_LogsMachineInformation`,
`Diagnostic_LogsEffectiveInfrastructureHangTimeout`, and
`Diagnostic_WhenBuildFails_FlushesExceptionBeforeRethrowing`.
The red/green acceptance selection is the union of the two new `Diag_*`
methods in the requirement matrix, expanded across all three consumer TFMs.
Green runs exercise synchronous and queued flushing. Each red method stops
at its first failing assertion; the independently parameterized unit regressions
also demonstrate the synchronous formatting defect directly.

The acceptance comparison changed only the run-owned shipping-feed copy of
`Microsoft.Testing.Platform.3.0.0-dev.nupkg`, restored in `finally`. Each outer
run created fresh generated consumers/caches with the same final acceptance
tests; no restore/build/launch failure was counted as a behavioral failure.
Manual consumers used separate `baseline-cache` and `fixed-cache` directories.
Their `project.assets.json` files resolve the respective cache, the cached
package archives match their feed archives, and both consumer output DLLs match
the corresponding cached net10.0 payload:

| SHA-256 | Original packed platform | Fixed packed platform |
| --- | --- | --- |
| `.nupkg` | `857AF80242189B40851BF1CA312B227EFFC44459C40D2C4C927D3F33E457518A` | `5F6F4DC02DC37A0AEC19F2F6D5115A900994749A8BEC14F4E43C2027378B2051` |
| Executed net10.0 DLL | `C2CF490E6974B953F7BE6A659D5518A4DF5E5A59BF99B3694B1D38C98968487B` | `18A5C042A091677ABE8EB1C1E24CF44C0CBBED135342F6F9D42101E8D49C3047` |

The isolated unit comparison is a separate baseline build, not the package
payload: its original product and test-output DLLs both have SHA-256
`93B38ACD3A4EC4E987B193CC5099F478B0999FC27AE29B7CA868D40DC6D7C9DF`.
Only the final test assembly was copied into that comparison layout.
Local TRX/binlogs, scenario summaries and provenance JSON live under
`artifacts/diag-audit`; raw logs are not committed because they include
machine-local paths and environment details. The code/test source used in
these runs is retained in this change; binaries were built before the
implementation commit, not by CI.

### Actual text demonstration

Excerpts from the real packed MTP synchronous-flush runs, preserving their
timestamps and message text:

Before:

```text
[17:59:48.329 Framework - INFORMATION] Synchronous message: <markup> "quotes" λ
2026-11-30T17:59:48.3292217+00:00 Framework INFORMATION Asynchronous message: <markup> "quotes" λ
```

After:

```text
2026-11-30T18:17:07.9401979+00:00 Framework INFORMATION Synchronous message: <markup> "quotes" λ
2026-11-30T18:17:07.9403708+00:00 Framework INFORMATION Asynchronous message: <markup> "quotes" λ
```

The new startup-failure record is followed by the normal exception-detail
separator, `System.IO.FileNotFoundException`, the missing configuration path,
and its stack. This was absent in the original file. A text transcript is
clearer than a screenshot for this plain-text file contract. Record structure,
ordering, markup/quote/Unicode preservation and multiline exception contents
were inspected; no terminal viewport/layout behavior is being claimed.

### Follow-up review: logger ownership and exception data

The process-wide unhandled-exception handler can receive registrations from
multiple builders. A failed builder must clear its own registration before
disposing its provider, but must not clear a newer registration owned by
another builder. The handler's existing lock must cover the ownership check as
well as the clear. Leaving the unconditional clear can suppress diagnostics;
unconditionally keeping the logger can use a disposed provider.

An exception subclass can reject access to `Data` or reject writes to its
dictionary. Such an attachment failure must not replace the construction
exception or prevent diagnostic-provider disposal. Secondary failures will be
attached when the dictionary accepts them; otherwise no reliable diagnostic
sink remains, so the construction exception takes precedence.

On the original production state `f13d6ccba034b645be79b002b09ebeec766c937c`,
the new tests were built with
`.\build.cmd -projects test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -c Release -bl`
(exit 0). The net10.0 test host was run with the two
`BuildAsync_WhenExceptionDataIsUnavailable_PreservesConstructionExceptionAndDisposesProvider`
and `BuildAsync_WhenAnotherProviderIsRegistered_PreservesItsUnhandledExceptionLogging`
filters; three cases executed at 32 method-level workers, exit 2, all three
failed at their behavioral assertions. The data cases received a
`NotSupportedException` or `InvalidOperationException` instead of the original
exception, and the other-provider case found no expected critical-log marker.
The red TRX is `artifacts\tmp\DiagnosticOwnershipReview\red\review-ownership-red.trx`.

The fix checks the registered category's provider by reference under the
handler's existing lock. This avoids changing the shipped `SetLogger`
signature and leaves another builder's logger intact. Failure to attach
secondary exceptions is ignored only when non-fatal: the diagnostic sink is
already failing, and replacing the construction exception would hide the
actionable failure. Each attachment is attempted independently.

The same Release unit-project build succeeded after the fix (exit 0, no
warnings/errors). The following focused selection passed on net10.0, net11.0
and net462 with 9 executed, 9 passed, 0 skipped per target and 32 method-level
workers:

```powershell
$env:DOTNET_ROOT = Join-Path (Get-Location) '.dotnet'
$f = 'FullyQualifiedName~TestApplicationBuilderDiagnosticFailureTests|FullyQualifiedName~UnhandledExceptionHandler_RealChildEventsPreserveWorkflowConsoleAndCriticalLog'
foreach ($tfm in @('net10.0', 'net11.0', 'net462')) {
    $p = "artifacts\bin\Microsoft.Testing.Platform.UnitTests\Release\$tfm\Microsoft.Testing.Platform.UnitTests"
    if ($tfm -eq 'net462') {
        & "$p.exe" --filter $f --report-trx --report-trx-filename "$tfm.trx" --results-directory artifacts\tmp\DiagnosticOwnershipReview\green
    } else {
        & .\.dotnet\dotnet.exe "$p.dll" --filter $f --report-trx --report-trx-filename "$tfm.trx" --results-directory artifacts\tmp\DiagnosticOwnershipReview\green
    }
}
```

`.\build.cmd -pack -c Release -bl` passed (exit 0). The Release/net12.0
acceptance host was rebuilt and the existing packed lifecycle regression ran
as follows (exit 0, one selected/executed/passed, zero skipped):

```powershell
.\.dotnet\dotnet.exe build test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj -c Release -f net12.0 --no-restore '-bl:artifacts\tmp\DiagnosticOwnershipReview\acceptance-build.binlog'
$env:DOTNET_ROOT = Join-Path (Get-Location) '.dotnet'
$env:Microsoft_Testing_TestInfrastructure_TempDirectory_Cleanup = '0'
.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Release\net12.0\Microsoft.Testing.Platform.Acceptance.IntegrationTests.dll --filter-uid 104860f7-7d5d-8153-a2e4-a3d8da41f4ab --report-trx --report-trx-filename diagnostic-lifecycle.trx --results-directory artifacts\tmp\DiagnosticOwnershipReview\acceptance
```

The package SHA-256 was
`BF232A435D03F78D3ABC9DBF2072CB83BBCED4E80846F83F28E00B7C2C8AD579`.
Its net11.0 member, the fresh-cache generated consumer output and the executed
child sidecar all matched
`9226BE5E85B899487287ED2242D0900FF2A7BC34BEB470519848857814B39ACA`.
The generated consumer's assets file resolved `Microsoft.Testing.Platform/3.0.0-dev`
from its run-specific package cache. The unit test covers a superseded
registration on a real handler and verifies the other provider's log output;
the packed child regression covers disposal of the failed builder's own
registration. A separate packed two-builder scenario was not executed.

## Open questions

No downstream enablement or temporary flag is required. Target `main`; no
servicing/backport is proposed without evidence that a supported release needs
these diagnostic improvements. Linux/macOS and browser/WASI were not exercised.
CI for the final pushed commit remains pending; local red/green evidence for
both review-fix regressions is recorded above.
There is no external protocol change, multi-module aggregation change, or
downstream package rollout to enable; ordinary package release remains owned
by the TestFx maintainers.
