# OSC 7501 program status: research and decisions

## Problem and contract

MTP test runs and native MTP-mode `dotnet test` can tell a terminal whether
they are working, finished, failed, or interrupted without requiring the
terminal to infer that state from screen text. The original implementation
excluded percentages; the later [determinate progress decision](determinate-test-progress.md)
defines when producers can report them.

The [Program Status Protocol, revision 0.4](https://www.superlogical.com/rex/docs/build/program-status)
defines a root record written as `OSC 7501 ; state=<state>:app=<app> ST`.
Each report replaces the preceding record, so the app identifier is repeated.
`working` is indeterminate without `progress`; `done` and `error` survive a
shell prompt; and a user interrupt reports `idle`. No feature-detection query
is needed, so this feature must not read or consume terminal input. Initial
reports omit free-text `msg` and `title`, avoiding untrusted text, localization
and size-limit ambiguities. There is no `blocked` state without a genuine
interactive permission, question or authentication request.

The outermost process that owns the invocation owns its root record:

- A standalone MTP application owns its console run, including a controller or
  orchestrator when one launches child processes. Its `done` or `error` must
  follow the actual host result and cleanup, not a preliminary test-result
  count. Explicit user cancellation reports `idle`; timeouts and other
  unsuccessful exits report `error`.
- The SDK's `dotnet test` command owns the aggregate record for all modules.
  MTP processes using server mode, controller/retry descendants and other
  nested workers do not write competing records. SDK output must reflect its
  own final effective exit after build, launch, fallback, aggregation and
  post-processing; a failed child alone is not necessarily the final verdict.
- No new handshake or capability is necessary for this root-only contract.
  The existing SDK/MTP handshake retains its current meaning; absent,
  intentionally suppressed, older or incompatible handshakes must not cause
  duplicate records or change existing fallback and exit behavior. A future
  capability for per-test progress would need presence-aware negotiation and is
  not part of this change.

Automatic output is limited to a real ANSI-capable interactive terminal, not
redirected or CI/agent output. Explicit `--ansi on` permits redirected ANSI
output as it already does for the renderer. Explicit `--ansi off` and
`--progress off` suppress status; the latter preserves the documented
`--ansi on --progress off` colors-only behavior. Existing automatic NO_COLOR
and LLM suppression is retained. Server/IDE protocols and JSON discovery never
receive OSC reports, even with forced ANSI. No new public API or option is
planned. An unsupported terminal is expected to ignore a well-formed OSC;
interoperability must still be checked in a real terminal.

Hot reload must not stay `working` while waiting for the next update. An
initial or between-cycle wait is `idle`; an executing cycle is `working`.
Only the process's eventual result supplies a final `done` or `error`.
An uncatchable termination cannot reliably emit a final record.

### Enablement and acceptance consumers

There is deliberately no separate OSC mode switch or capability to register.
Standalone MTP and MSTest-on-MTP applications use the same terminal output
settings: automatic in an interactive ANSI terminal, or explicitly
`dotnet .\Tests\bin\Debug\net10.0\Tests.dll --ansi on --progress on`. The explicit
progress argument also overrides any passive progress-off configuration.
`--ansi off` and `--progress off` suppress records. Forced ANSI is useful when
capturing raw records in acceptance tests, whose stdout is redirected; it is not
a recommendation to add terminal control sequences to CI logs.

The [consumer guide](../mtp-for-agents.md#terminal-program-status-osc-7501-mtp-30-development)
documents these commands and distinguishes a direct test application from
native SDK `dotnet test`. No production behavior or CLI option is changed by
this clarification. Existing MTP acceptance cases use a custom test framework,
so they prove standalone MTP without relying on MSTest's adapter. MSTest's
separately packaged application boundary also needs direct acceptance coverage;
unit tests or the custom-framework consumer alone do not prove it.

### Shipping and ownership

The producer is `Microsoft.Testing.Platform` (repository version prefix
`3.0.0`); the standalone consumer is a packaged MTP test application targeting
the supported .NET runtimes, including the `netstandard2.0` platform asset
where applicable. The native CLI consumer is the separately built
`dotnet/sdk` `dotnet test` command and its vendored terminal reporter. The
SDK and MTP are independent shipping components: in-repository linked-source
tests do not prove the real SDK uses the changed packages.

The coordinated SDK work is owned by the same delivery effort through the
eventual source/dependency flow, downstream rollout, release-branch validation,
and any required servicing decision. Neither a release branch nor a backport
is assumed to be validated by local work on the development branches.
Package suffixes, exact built package hashes, SDK revision, target/RID and
release branches must be recorded from the actual validation rather than
inferred from a version prefix.

## Research and experiments

- 2026-12-01: Reviewed [Mitchell Hashimoto's introduction](https://mitchellh.com/writing/program-status-osc7501)
  and the current protocol specification. The protocol is a whole-record
  replacement, not a patch, and unknown sequences need no synchronous query.
- 2026-12-01: TestFx baseline
  `e562c30d1d0a18adb9c6a747ab6e216a74ecc82d`. MTP's terminal reporter is
  finalized before the final host verdict; `CommonHost`, controller and
  orchestrator paths can still change the result during cleanup. Therefore
  terminal reporter completion alone is not a suitable final-outcome hook.
- 2026-12-01: The SDK redirects MTP child output and aggregates modules. It
  vendors a separate copy of the reporter, so changing only the TestFx reporter
  cannot enable the outer command. The SDK baseline inspected during research
  was `cc60935a69990e6d778015c07c03487e740ccc1c`; the locally built SDK
  implementation used for the composed checks is identified below.
- 2026-12-01: MTP's `--progress off` documentation promises colors-only when
  combined with `--ansi on`. In automatic mode the existing reporter also
  suppresses ANSI for nonempty `NO_COLOR` and recognized LLM environments.
  Preserve those explicit/existing output contracts rather than treating a
  status report as permission to write escapes.
- 2026-12-01: The selected unit-test assembly uses MSTest method-level
  parallelism with CPU-count workers. New status tests should use per-test
  fake consoles, fake hosts and explicit inputs; tests that alter the real
  console must use the existing console resource lock. Process tests use
  separate generated assets and process-local environment overrides.
- 2026-12-01: The baseline build
  `.\build.cmd -c Debug -projects 'test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj' -bl`
  exited 0 after bootstrapping the pinned SDK. It built the platform and test
  assets; it did not execute tests. The build log is
  `artifacts\log\Debug\Build.binlog`.
- 2026-12-01: Direct status writes can race the terminal reporter's refresh and
  cancellation callbacks: they share a `SystemConsole` writer. Status writes
  must use the reporter's existing terminal lock and emit one whole record,
  including on exception and hot-reload paths. The lock access will be added
  as an MTP-only partial rather than changing SDK-vendored reporter sources.
  Windows console virtual-terminal mode must also be restored after the final
  write, because normal host cleanup can restore it before the exit is known.
- Windows ConPTY composition, using SDK commit
  `909b633c5b90cb619614e612c4795cd511ecd6d0` and TestFx baseline
  `e562c30d1d0a18adb9c6a747ab6e216a74ecc82d` plus the original local patch,
  exposed premature cancellation reporting: a non-cooperative test continued
  running after the first Ctrl+C, but the platform emitted `idle` immediately
  and emitted it again at completion. The corrected contract keeps the current
  state until execution and cleanup finish, then emits one `idle`. The second
  Ctrl+C force-exit path must still emit `idle` immediately before exiting,
  after invoking any existing child-termination action.
- With the regression test retained and the original cancellation callback
  still present, the `net10.0` test
  `ProgramStatusHostTests.RunAsync_WaitsForHostCompletionBeforeReportingCancellation`
  executed both data rows: the user-cancellation row failed because the
  observed pre-completion state was `working\nidle` instead of `working`;
  the non-user-cancellation row passed. The same test passes after removing
  the early callback. The force-exit status registration is separately
  disposed and does not replace the controller's existing child-stop action.
- Final lifecycle review identified another force-exit risk: a progress write
  can hold the terminal lock while stdout is blocked, so synchronously writing
  the final status on the second Ctrl+C could prevent the requested exit.
  `SecondCtrlC_ExitsWhenStatusReportingIsBlocked` reproduced it: with the
  callback blocked, the original code failed its exit-before-release assertion.
  The status callback now gets a bounded 250 ms best-effort opportunity after
  child termination; force exit continues whether or not the status write
  finishes within that budget. Force-exit diagnostics are omitted because
  synchronous diagnostic logging can block indefinitely and prevent exit. A
  timeout does not establish that the terminal received a final record.
- A follow-up race review found that an already-running final status write was
  marked complete before the write finished. A second Ctrl+C could therefore
  skip the status callback and exit without using the bounded wait. Final status
  writes are now serialized per host: the force-exit callback waits behind an
  in-progress write, while the existing 250 ms wait still bounds force exit.
  `SecondCtrlC_WaitsForInProgressFinalStatusBeforeBoundedExit` reproduces the
  missing timeout warning before this correction.
- A packaged hot-reload process stopped by its deadline emitted
  `idle → working → idle → error` (exit 15). The intermediate `idle` came
  from the cycle-completion callback even though the deadline prevented
  another cycle. A framework that returns normally after cancellation can
  reach the same callback before host cleanup. The lifecycle must not report
  an idle wait when an already-signalled stop is ending the host.

## Alternatives and decision

- **No change:** avoids control sequences but leaves terminals and agents
  dependent on incomplete screen-text heuristics.
- **Emit status from the existing terminal reporter:** smallest code change,
  but its current completion callback precedes the authoritative exit and can
  misreport cleanup, ignored exit codes, retries, or zero-test policy.
- **Root-only status at the outer application/command lifecycle:** chosen.
  It preserves one authoritative owner and does not require wire changes.
  The standalone implementation needs explicit suppression for nested and
  machine-readable modes; the SDK needs its own command-level lifecycle.
- **New IPC messages or a percentage capability now:** more expressive but
  unnecessary for the root record. Deferred until a consumer actually needs
  per-module or progress data.
- **Cancellation-token callback:** rejected after the ConPTY experiment because
  a cancellation request does not mean work has stopped. A process-exit event
  could cover forced exit but would add a process-global subscription; instead
  use the platform's existing second-Ctrl+C force-exit lifecycle, keeping its
  child-termination callback independent and preserving the normal final result.
  Synchronous force-exit status output was then rejected because a blocked
  terminal could keep the process alive. The bounded best-effort write can lose
  the last record when the terminal is blocked or the worker cannot be scheduled
  promptly; preserving the user's force-exit request takes precedence.

The standalone implementation wraps only the eligible root host after builder
mode selection. When status writes succeed, it preserves the underlying host's
result, cancellation registration and disposal; a separately signalled Ctrl+C
or external cancellation is `idle`, whereas a timeout's aborted exit is
`error`. The initial `working` is emitted before entering the host, and the
final record after the host returns, including host cleanup. Status-write
failures are surfaced rather than silently ignored: an initial write failure
prevents the host from starting, a final write failure escapes, and concurrent
host and reporting failures are aggregated. Final writes on forced Ctrl+C
and supported SIGTERM paths are bounded and best-effort. Hot reload starts
`idle` and uses its existing cycle callbacks for `working` and `idle`.
Informational commands, early builder failures and
unsupported or nested/machine-readable consumers do not start this lifecycle.

These are implementation decisions, not a claim that OSC 7501 is implemented
by every terminal. Reconsider the gating or a shared encoder if composed tests
show inconsistent behavior between shipping SDK and MTP versions.

## Validation and demonstration

The following are local Windows results, not CI or published artifacts. The
TestFx base is `e562c30d1d0a18adb9c6a747ab6e216a74ecc82d`; the implementation
and tests are uncommitted. The earlier force-exit pack used tracked patch
SHA-256 `46EB4D9099C0127741D8C1B1BA3552A26F5DBCD1A4880D775687D7DECD6285CE`
and source manifest SHA-256
`951CB50226B05ADDF2CC2A7C45B27ECEFECD2FE2D52B1D38308F80F4CC8C9482`.
The hot-reload stop correction below was made and repacked afterwards.

### Build and focused tests

The repository-pinned SDK `12.0.100-alpha.1.26570.125` ran
`.\build.cmd -pack -c Release -bl`: exit 0. The final feed contained MTP
`3.0.0-dev` and MSTest `5.0.0-dev`; the
`Microsoft.Testing.Platform.3.0.0-dev.nupkg` SHA-256 was
`A99B9544E2B99C62919EE830C76236566B4AFD4C251ADE0F6085326F4B1EA0C1`.
All 15 changed C# files matched embedded source checksums in the built platform,
unit-test, acceptance-test and test-infrastructure assemblies. Their individual
hashes are retained in the session's `final-source-symbol-verification.txt`.

The focused unit selection was run with the following command, using a distinct
owned `$results` directory for each framework and preserving each binlog:

```powershell
$project = 'test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj'
$filter = 'FullyQualifiedName~ProgramStatusHostTests|FullyQualifiedName~TerminalOutputDeviceTests.ProgramStatus_|FullyQualifiedName~CTRLPlusCCancellationTokenSourceTests'
.\.dotnet\dotnet.exe test --project $project --framework $tfm --configuration Release --no-build --no-restore --filter $filter -p:UsingDotNetTest=true "-p:ArtifactsTestResultsDir=$results" "-bl:$results\execution.binlog" --show-test-results all
```

For each of `$tfm = net10.0`, `net11.0`, and `net462`, the process exited 0:
41 selected and executed, 41 passed, 0 failed, 0 skipped. The cases include
status framing and gating, final result and exception classification,
hot-reload transitions and stops, and force-exit ordering and blocked-output cleanup.
The assembly uses method-level parallelism; terminal tests retain the existing
console resource lock. The new cancellation tests use per-test fakes and
release and join their original blocked tasks.

The follow-up race regression was first run before the per-host final-status
lock, using the same test assertions retained in the final tree:

```powershell
.\.dotnet\dotnet.exe test --project test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -f net10.0 -c Debug --filter 'FullyQualifiedName~SecondCtrlC_WaitsForInProgressFinalStatusBeforeBoundedExit' --report-trx --results-directory $results "-bl:$results\red.binlog"
```

The test was discovered and executed once, failed with exit 2 at the intended
assertion (`logger.WarningCount`: expected 1, actual 0), confirming that the
second Ctrl+C skipped waiting for the blocked final write. After the lock fix,
the final test source was run with the status-host and cancellation test classes
across net10.0, net11.0 and net462:

```powershell
.\.dotnet\dotnet.exe test --project test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -c Debug --no-restore --filter 'FullyQualifiedName~ProgramStatusHostTests|FullyQualifiedName~CTRLPlusCCancellationTokenSourceTests' --report-trx --results-directory $results "-bl:$results\verified.binlog"
```

The command exited 0: 96 executed, 96 passed, 0 failed, 0 skipped (32 per
target framework). The TRX files were parsed and each reported the expected
test count and no non-passing results. The new callback uses a bounded wait,
and the force-exit task uses the MSTest cancellation token so test-owned work
is released and joined deterministically.

The review regression
`BuildAsync_ProgramStatusHostKeepsServiceProviderAccessibleWithExternalCancellation`
reproduced an `InvalidCastException` before the fix: forced ANSI installed the
root `ProgramStatusHost` around the externally cancellable host, but
`TestApplication.ServiceProvider` attempted to cast that inner wrapper to
`CommonHost`. The same test was retained and passed after the fix, which carries
the build context's service provider on `ProgramStatusHost`; it passed along
with the focused selection on net10.0, net11.0 and net462. The test exercises
the real builder/wrapper chain in an isolated child process.

### Packed acceptance and test sensitivity

The selected acceptance cases were independently discovered, then executed
with the same filter against a Release pack. `$results` and the generated
consumers' package caches were unique to each production state:

```powershell
$project = 'test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj'
$filter = 'FullyQualifiedName~ProgramStatus_|FullyQualifiedName~AbortWithCTRLPlusC_ReportsIdleOnceAfterTestCleanup|FullyQualifiedName~WhenDeadlineStopsAnActiveHotReloadRun_StatusRemainsWorkingUntilFinalError|FullyQualifiedName~WhenDeadlineStopsAHotReloadRun_ReportersFinalize|FullyQualifiedName~WhenDeadlineStopsIdleHotReload_ReportersFinalize'
.\.dotnet\dotnet.exe test --project $project --framework net12.0 --configuration Release --no-build --no-restore --list-tests text --filter $filter -p:UsingDotNetTest=true -p:TestingPlatformCommandLineArguments= -p:TestRunnerAdditionalArguments= "-bl:$results\discovery.binlog"
.\.dotnet\dotnet.exe test --project $project --framework net12.0 --configuration Release --no-build --no-restore --filter $filter -p:UsingDotNetTest=true "-p:ArtifactsTestResultsDir=$results" "-bl:$results\execution.binlog" --show-test-results all
```

On the package after the hot-reload stop correction, discovery and execution both exited 0: 14
planned, selected and executed, 14 passed, 0 failed, 0 skipped. The generated
`AnsiOptionTest`, `Abort` and `AbortAtDeadlineTests` consumers resolved
`lib/net11.0/Microsoft.Testing.Platform.dll`; each executed DLL matched the
packed DLL SHA-256
`1ED13A60523685FFDF6BF8F59772AD5ADD63D8BF1B726F8A774A5EDCBD079298`.
The cases assert ordered `working` and final records, effective success,
failure and ignored exits, post-cleanup cancellation, and suppressed,
machine-readable and nested modes, plus hot-reload deadline behavior.

After the concurrent final-status callback fix, the repository-pinned
`.\build.cmd -pack -c Release -bl` completed with 0 warnings and 0 errors.
The rebuilt `Microsoft.Testing.Platform.3.0.0-dev.nupkg` SHA-256 is
`62C17A15E42CA7EAD0CE6EB9F7197F00FA91E8A751D994AA1D62FA95A2603239`;
its `lib/net11.0/Microsoft.Testing.Platform.dll` SHA-256
`EC38DA7119ACE2DD86313F54466D967E020E823A9DE97E8FBB01AAEF2D478DB8`
matches the Release build output. The same focused acceptance filter then
executed 14 cases: 14 passed, 0 failed, 0 skipped. Its fresh,
marked `TESTFX_COLLECTION_NUGET_CACHE` contained a package with the same
SHA-256 and an extracted net11.0 DLL with the same hash as the rebuilt package.
The parsed TRX is under
`artifacts\TestResults\Release\osc-review-acceptance-verified-b23b3d26d8e649bb8553f5973e708b0e`.

A subsequent review found that two temporal assertions in this acceptance
selection were inverted: `ProgramStatus_ReportsTheEffectiveExitAfterTheTestRun`
now requires `working < Test1 < final status`, and
`AbortWithCTRLPlusC_ReportsIdleOnceAfterTestCleanup` requires the cleanup marker
before the final `idle`. After correcting them, the packed Release acceptance
selection executed 14 cases with 14 passed, 0 failed, 0 skipped; the focused
Release MTP unit selection executed 41 cases with 41 passed, 0 failed, 0
skipped.

The final acceptance run independently discovered 14 cases from the filter
above, and the source-derived expected identities matched discovery before
execution. The green-phase `verify_execution.py` gate passed against the fresh
TRX: 14 planned, selected and executed; 14 passed, 0 failed, 0 skipped; process
exit 0. The pack hash and extracted `lib/net11.0` DLL hash in the isolated
`TESTFX_COLLECTION_NUGET_CACHE` were respectively
`62C17A15E42CA7EAD0CE6EB9F7197F00FA91E8A751D994AA1D62FA95A2603239` and
`EC38DA7119ACE2DD86313F54466D967E020E823A9DE97E8FBB01AAEF2D478DB8`, matching
the current Release pack. Discovery, execution logs/binlogs, expected identities
and TRX are retained under
`artifacts\TestResults\Release\osc-review-acceptance-final-ada19550354948f9888f1b099e913b1c`;
the isolated package cache is
`artifacts\obj\osc7501-review-cache-final-7d54e37d9a17447aa99baf5f1bee66fc`.

The changed acceptance project is included in the Windows full-validation
`dotnet test --solution TestFx.slnx` step and in the Linux/macOS
`dotnet test --solution NonWindowsTests.slnf` step; the solution filter contains
`Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj`. Both Release
test steps are gated by `SkipTests` and their pipeline conditions. This confirms
the configured selection path, not execution on CI for this branch; no CI result
was inspected.

### Standalone MTP and MSTest acceptance coverage

The enablement follow-up reused nine plain-MTP `AnsiOptionTests.ProgramStatus_*`
cases and added six cases in MSTest acceptance `ProgramStatusTests`. The generated
MSTest application uses its normal `EnableMSTestRunner=true` configuration and
packed adapter/framework/TRX packages. Both suites passed independent discovery
and the fresh-TRX execution gate: MTP 9/9 and MSTest 6/6, no failures or skips,
outer exits 0.

| Requirement | Acceptance evidence |
| --- | --- |
| MTP without the MSTest adapter emits effective status | `AnsiOptionTests.ProgramStatus_ReportsTheEffectiveExitAfterTheTestRun` (three rows); existing suppression, JSON, help and nested-owner cases also passed. |
| MSTest explicitly enables status through existing options | `ProgramStatusTests.ProgramStatus_ExplicitAnsiAndProgress_ReportEffectiveExit` uses `--ansi on --progress on`; passing, failing and ignored-failure rows assert exact ST-terminated records and child exits 0/2/0, plus associated Passed/Failed/Failed TRX identities and counters. |
| MSTest respects redirection and explicit opt-outs | `ProgramStatusTests.ProgramStatus_DisabledOrRedirected_DoesNotEmitRecords` covers default redirected output, ANSI off and progress off while proving the selected test actually ran successfully. |

Validation used SDK `12.0.100-alpha.1.26570.125`, Release outer hosts on net12.0
and generated consumers on net11.0/win-x64. A fresh
`.\build.cmd -pack -c Release -bl` passed with 0 warnings/errors. The MTP selection
used `dotnet test --project` with
`FullyQualifiedName~AnsiOptionTests.ProgramStatus_`. MSTest acceptance was built
successfully and run through its MTP application entry point with `dotnet run`.
An initial native `dotnet test` discovery invocation failed during the
`global.json` runner check before discovering tests; that failure is not counted
as test evidence. The direct host's default `TestingPlatformCommandLineArguments`
also enables JUnit and CTRF reporting, which conflicts with `--list-tests`, so
the successful direct invocation clears that property.

Exact expanded commands, source snapshots, expected identities, discovery logs,
TRX and verification results are retained in the session's
`files\osc7501\consumer-acceptance\status.md`, `provenance.json`,
`mtp-green-verified` and `mstest-green-verified`. A fresh marked `verified-cache`
matched all four shipping nupkgs. Both executed consumers' platform DLL matched
`EC38DA7119ACE2DD86313F54466D967E020E823A9DE97E8FBB01AAEF2D478DB8`;
the platform nupkg remained
`62C17A15E42CA7EAD0CE6EB9F7197F00FA91E8A751D994AA1D62FA95A2603239`.
The current adapter nupkg hash was
`CB86201297CE6E8CAE8AC0B2FDA4070E24A5965E8F24DB846A274731321446B5`.
An earlier cache held stale adapter bits after repacking; that run was excluded
and both suites rerun against the fresh cache.

**Test-value evidence:** all 15 outer acceptance cases executed and passed.
The new MSTest cases statically detect missing/duplicate/malformed records,
incorrect effective-exit mapping and suppression failures; no isolated
behavior-removal comparison was executed for these six cases. Earlier plain-MTP
counterfactuals below do not prove execution of the new MSTest tests. CI,
non-Windows runs, source-generated execution and OSC-aware terminal rendering
remain unverified in this follow-up.

### Review-fix follow-up (2026-12-02)

The review fixes were tested against PR head
`4ae4cbdbabcaa47865f6012ebf47b20a55945ef5`. The test-only patch retained in the
comparison and primary worktree has SHA-256
`8BA2540E789F29A11C7260A8A73E145E1A2F6FC592BB78A6794069FC55E506D2`; the
production-plus-test review-fix patch has SHA-256
`8E629B1DACBEBD04C053906E3D59C54EB130E759A9E5D2A166D0FBDCCFA792B0`.

The five focused regressions for fatal status-write failures, initial/final
status ordering, and force-exit with a throwing logger executed and failed for
the intended defects before the fixes, then all five passed with the fixes.
The broader affected unit classes passed 37/37 on each of `net10.0`, `net11.0`
and `net462`. The packed MTP acceptance case
`WhenHotReloadUsesTestHostController_DoesNotEmitUnforwardedStatus` was
discovered in both states; the pre-fix run failed its no-OSC assertion and the
fixed-package run passed.

The review-fix Release pack used the repository-pinned SDK
`12.0.100-alpha.1.26570.125`:
`.\build.cmd -pack -c Release -bl` exited 0 with 0 warnings and 0 errors.
The pre-fix MTP package and generated net11.0 consumer DLL hashes were
`8889CBD3660F508335B33D219D84A6E51A2D46EED8E1A85B386C1F94FE2095A9` and
`101B44317BE6E0F3677717C4F7A103B40E4F1C2CDDA5910957CF5E8AFAA999EC`.
The fixed package and generated consumer DLL hashes were
`0B6E5E024864BF6B2C00BABD30742ED383CD89DFF849DA451128C8C9F7D6C331` and
`9361FF9E2F5E1936249BEF1CE184B472D629749BDAC05096559B58AECB0D8904`;
the acceptance fixture resolved the fixed package from its isolated cache.

The MSTest acceptance project was independently discovered through its direct
MTP host, then the six `ProgramStatusTests` rows were run with:

```powershell
.\.dotnet\dotnet.exe run --project test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj -f net12.0 --no-build -c Release -p:TestingPlatformCommandLineArguments= -- --list-tests json
.\.dotnet\dotnet.exe run --project test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj -f net12.0 --no-build -c Release -p:TestingPlatformCommandLineArguments= -- --filter 'FullyQualifiedName~ProgramStatusTests' --show-test-results all --report-trx --report-trx-filename osc7501-mstest-acceptance.trx --results-directory artifacts\TestResults\Release\osc7501-review-mstest-direct
```

Discovery exited 0 and included all six `ProgramStatusTests` data rows; the
filtered execution exited 0: 6 executed, 6 passed, 0 failed, 0 skipped. The generated
asset's `net11.0` `project.assets.json` resolved
`Microsoft.Testing.Platform/3.0.0-dev` from
`artifacts\obj\osc-review-mstest-cache-5906bfe6f16d43089d0df6be712d634c`;
its package and platform DLL hashes match the fixed pack above. The outer
acceptance TRX is at
`artifacts\TestResults\Release\osc7501-review-mstest-direct\osc7501-mstest-acceptance.trx`.
No separate pre-fix counterfactual was run for these six MSTest acceptance
cases; the red/green sensitivity evidence above is for the review regressions.

Two earlier buildable counterfactuals retained the same tests and assertions
in a separate owned comparison checkout, before the hot-reload stop correction:

- Removing only the terminal append, patch SHA-256
  `12AB1536F31B391549AB353892AE0E9E32E3DE53D01A2CA8F5EF4ED17BDB6B59`,
  produced 10 executed cases: 4 failed at the intended missing-record
  assertions and 6 passed, with process exit 2. Restoring the emitter and
  repacking produced 10 passed, 0 failed, 0 skipped, exit 0. The no-output
  and restored package hashes were respectively
  `B7C789CA0689B34970B379FB9A65E0AAA61C264F55D6C36EF8978A6A32365DC7`
  and `812FA01B08B866C65A24D6DA2B741E3052CB799DE0718135FCA6A01706621A34`.
  The separate consumer caches and both executed consumer DLLs matched each
  state's packed net11.0 DLL.
- Restoring the original synchronous force-exit status callback, patch SHA-256
  `33C8B56750DE7C1DD1B70EA55F811AF02D6A6EA28D0CBBCC25B1A313034D47EA`,
  made `SecondCtrlC_ExitsWhenStatusReportingIsBlocked` fail its
  exit-before-release assertion: 1 executed, 1 failed, 0 skipped, exit 2.
  Restoring and rebuilding the bounded callback made the same test pass:
  1 executed, 1 passed, 0 skipped, exit 0. The comparison's loaded platform
  DLL changed from SHA-256
  `48BF519DED8504BDAF4A074A5D419D5EFB8C264831EB3F5E95651B1BE389F5D0`
  to `B73BB5808C4AF824711BABD8C7D41053E4CCE606B6D7181ADC71A14D8B2B60D0`.

The comparison's first full pack failed on an unrelated F# sample dependency.
A targeted pack then exposed a duplicate nonshipping package in the flattened
feed; restoring its correct directory allowed the targeted pack and package
validation to pass. An attempted fixed-state test before rebuilding used a
stale binary because its restored source timestamp was older; it is not counted
as evidence. The reported paired runs above use rebuilt, hash-verified binaries.

The hot-reload stop regression was reproduced before applying its guard, with
the new tests retained. Its tracked patch SHA-256 was
`314813533E7F94369C2E8464D2FD207B1D93EFA50197D16DADFA3BCC5F8E43DB`;
the source manifest SHA-256 was
`9E6EE6394B2D367BE6B7FB1EEDEE4071B2CE42CF426C80EB707EB2DB3D3FC931`.
`ProgramStatus_HotReloadDoesNotReportIdleWhenTheHostIsStopping` failed both
deadline and cancellation rows because an extra `idle` was emitted; the
normal-cycle control passed. After the guard, the same three net11.0 cases
passed: red exit 2, green exit 0, with no skips. The paired filter was:

```powershell
$filter = 'FullyQualifiedName~ProgramStatus_HotReloadDoesNotReportIdleWhenTheHostIsStopping|FullyQualifiedName~ProgramStatus_HotReloadCyclesAlternateWorkingAndIdleWithoutLosingTheRootRecord'
.\.dotnet\dotnet.exe test --project test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj --framework net11.0 --configuration Release --no-build --no-restore --filter $filter -p:UsingDotNetTest=true "-p:ArtifactsTestResultsDir=$results" "-bl:$results\unit-test.binlog" --show-test-results all
```

The independently discovered packed acceptance case
`WhenDeadlineStopsAnActiveHotReloadRun_StatusRemainsWorkingUntilFinalError`
also failed before the guard at the expected record-count assertion
(4 instead of 3; exit 2), then passed after repacking (1 executed, 1 passed,
exit 0). Both phases used the same selector and isolated consumer caches.
The red and green cached packages matched their packs; their executed net11.0
platform DLLs had SHA-256
`0718C69F10F4CB92640D3558404E5F3C80C53DBBD7737FEEEEECAE3CE7D2F802` and
`1ED13A60523685FFDF6BF8F59772AD5ADD63D8BF1B726F8A774A5EDCBD079298`.
Its command was the acceptance invocation above with only
`FullyQualifiedName~WhenDeadlineStopsAnActiveHotReloadRun_StatusRemainsWorkingUntilFinalError`
as the filter.

### Force-exit logger follow-up (2026-12-07)

The second-Ctrl+C path previously logged failures and status timeouts
synchronously after its bounded status wait. With
`--diagnostic --diagnostic-synchronous-write`, that diagnostic write can block
indefinitely, so the force-exit path could remain stuck after the 250 ms status
budget. The path now omits those diagnostics and always reaches the existing
environment-exit call; ordinary cancellation logging is unchanged.

The fix is based on PR head `61ae745c3e710401ddec60d5da1217dbf232abba`.
The combined production-and-test patch has SHA-256
`93CCAEC0D4FC52E1073120757E8A0099C54F88D5822983D5AAF11E1BAB7FFA22`; the
test-only patch retained in the red phase has SHA-256
`9893232229B59F8AC5A6690FC886A384F317D81FD26F263A14CF65CCE175C15D`.
The new `SecondCtrlC_ForceActionFailureWithBlockingLogger_StillExits` test
failed against the pre-fix production source restored from the base revision:
the blocking logger started before the environment exit callback (1 executed,
1 failed, 0 passed, 0 skipped, exit 2). The build completed with exit 0.
With the fix restored and rebuilt, the same test passed on all three supported
test targets. The full `CTRLPlusCCancellationTokenSourceTests` class passed
24/24 on each of `net10.0`, `net11.0`, and `net462`.

Build command for both states:

```powershell
.\build.cmd -projects test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -bl
```

The focused red command was:

```powershell
.\.dotnet\dotnet.exe run --project test\UnitTests\Microsoft.Testing.Platform.UnitTests -f net10.0 --no-build -c Debug -- --filter 'FullyQualifiedName~SecondCtrlC_ForceActionFailureWithBlockingLogger_StillExits' --show-test-results all
```

For the green class runs, replace the filter with
`FullyQualifiedName~CTRLPlusCCancellationTokenSourceTests` and use each
`-f net10.0`, `-f net11.0`, and `-f net462`. Each test command exited 0 with
24 passed, 0 failed, and 0 skipped; the same new regression passed on each
target. The standalone MTP unit project was rebuilt with the repository-pinned
SDK after each source-state change. The same build output paths were reused
sequentially, and each test run used `--no-build` only after its matching
source state had been rebuilt.

### Hot-reload cycle synchronization follow-up (2026-12-07)

CI build 1711889 exposed a scheduling assumption in two ordering tests, and
the Windows Bazel run 47856345293 exposed the same assumption in the
hot-reload cycle test. The status callback can be delayed beyond the
production 250 ms best-effort force-exit budget under full-suite load. The
intended contract permits exit after that budget, so tests of ordering before
the budget expires use a per-instance 15-second budget. The default
production budget and the separate bounded-exit test remain unchanged.
The ordering tests retain their rendezvous and exact assertions.

On Windows, the pinned SDK built the unit-test project with `.\build.cmd
-projects test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj
-bl` (exit 0, no warnings or errors). The built test hosts were then run with
`--filter "FullyQualifiedName~CTRLPlusCCancellationTokenSourceTests|FullyQualifiedName~ProgramStatusHostTests"`:
39 passed, none failed or skipped on each of `net10.0`, `net11.0`, and
`net462`, with method-level parallelism and 32 workers. This includes
`SecondCtrlC_ExitsWhenStatusReportingIsBlocked`, which retains the default
budget. A `net10.0` filter selecting that test and the three CI-failing tests
passed all four cases in each of five further runs. This establishes local
execution, not a reproduction of the loaded CI scheduler; no new
counterfactual was run for this test-only timing adjustment. The BuildXL
failure's individual test results were not recovered; the fix has not yet been
verified by CI.

Hot-reload cycle status writes previously bypassed the status reporter's lock
and final-status guard. A cycle that resumed after force-exit could therefore
append `working` and `idle` after the final cancellation `idle`. The terminal
device now routes cycle transitions through `ProgramStatusHost`'s intermediate
status reporter, which serializes them with final reporting and ignores them
after a final status has been selected.

`SecondCtrlC_AfterHotReloadCycleIsReady_DoesNotAppendWorkingAfterFinalIdle`
holds the cycle at a rendezvous, sends two Ctrl+C events, then resumes the
cycle; the observed records remain `idle\nidle`. The
`SecondCtrlC_WaitsForInProgressFinalStatusBeforeBoundedExit` test separately
observes lock contention without relying on logging and confirms the
controller does not exit before the in-progress final write is released.

The project build and focused tests were run with the pinned SDK:

```powershell
.\build.cmd -projects test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -bl
$project = 'test\UnitTests\Microsoft.Testing.Platform.UnitTests'
$filters = @('SecondCtrlC', 'ProgramStatus_HotReload', 'ProgramStatusHostTests')
$frameworks = @('net10.0', 'net11.0', 'net462')
foreach ($tfm in $frameworks) {
    foreach ($filter in $filters) {
        .\.dotnet\dotnet.exe run --project $project -f $tfm --no-build -c Debug -- --filter "FullyQualifiedName~$filter" --show-test-results all
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
}
```

Each of the three filters passed on `net10.0`, `net11.0`, and `net462`:
`SecondCtrlC` 13/13, `ProgramStatus_HotReload` 4/4, and
`ProgramStatusHostTests` 14/14; no failures or skips. The build completed
with zero warnings and errors.

Counterfactuals retained the regression tests. Bypassing the intermediate
status guard made `SecondCtrlC_AfterHotReloadCycleIsReady_DoesNotAppendWorkingAfterFinalIdle`
observe `idle\nidle\nworking\nidle` instead of `idle\nidle` and fail. Moving
the final-status early return before lock acquisition made
`SecondCtrlC_WaitsForInProgressFinalStatusBeforeBoundedExit` fail at its
controlled contention observation (exit 2). The comparison worktree was
removed after validation; counterfactual patch hashes were not recorded, and
the process exit code for the intermediate-guard counterfactual was not
captured.

### Composed SDK checks

The earlier force-exit feed was exercised on Windows ConPTY at 220 by 40 with the
locally built SDK commit `909b633c5b90cb619614e612c4795cd511ecd6d0`
(`12.0.100-dev`) and shipped SDKs `11.0.100` and `10.0.404`. The harness
created isolated package caches for new MTP/MSTest, mixed new and legacy
modules, legacy MTP `2.5.3`/MSTest `4.5.3`, and each shipped SDK. All 33
feed packages matched the force-exit feed's SHA-256 manifest, and every cached
MSTest or Microsoft.Testing package matched its source feed. The new
net11.0/net12.0 consumers loaded platform DLL SHA-256
`0718C69F10F4CB92640D3558404E5F3C80C53DBBD7737FEEEEECAE3CE7D2F802`;
the net10.0 consumers loaded
`D4BCF874F4A936C3656A104A63A0160A13F8693E40AFF0978A726FC393B9AE89`.
All five fixture builds exited 0 with no warnings or errors.

The driver ran `python harness.py <dotnet.exe> <fixture> <isolated-home>`
for each fixture, with `FIXTURE_TFM` set to its target framework and
`DOTNET_ROOT`, `DOTNET_CLI_HOME` and `NUGET_PACKAGES` set for that fixture.
Representative commands were `dotnet test --project ModA`,
`dotnet test --solution Compose.slnx`, and `ModA.exe --ansi on`. The complete
per-scenario results and raw output were retained in the SDK session's
`%TEMP%\osc7501compose-forceexit\results-*.jsonl` and `home-*\*.log`.

Of 255 runs, 228 met the complete expected behavior. Another 24 demonstrated
the SDK-main first-Ctrl+C regression below; the remaining three received a
rapid second Ctrl+C, so they do not isolate first-press behavior. OSC framing
and ownership were correct in all 255: every record was ST-terminated, no
`app=mtp` record appeared under `dotnet test`, and no test worker remained
alive after exit.

- SDK main emitted one `app=dotnet-test` stream for successful, failing,
  ignored-exit, zero-test, multi-module, retry, missing-project and build
  failure cases. Forced child ANSI did not create an MTP stream. Explicit
  no-ANSI/no-progress, JSON discovery and redirected output suppressed it.
- Standalone new MTP emitted `app=mtp` with the effective final result.
  While a test remained blocked after the first Ctrl+C, no final record
  appeared. Releasing it produced one final `idle` and exit 3; a second
  Ctrl+C also produced one `idle`, exited 3 and left no worker. The final
  status write is best effort and can be absent if the terminal is blocked.
- Shipped SDKs 10 and 11 produced no aggregate status themselves and suppressed
  child MTP status, including forced child ANSI. Their cancellation remained
  cooperative; standalone new MTP still emitted status.

In 27 SDK-main cancellation runs, `dotnet test` exited 130 and emitted
`working` then `idle`, but the blocked test did not complete. In 24 runs it
exited before the test was released or a second Ctrl+C was sent; the other
three received a second Ctrl+C after 0.15 seconds. The shipped SDKs remained
cooperative after the first Ctrl+C. This is a separate SDK-main cancellation
regression, not attributed to the OSC change; no fix has been published.

The same SDK and feed were also exercised with a plain test-marked console
application that accepted the server arguments but exited without a handshake.
Native MTP `dotnet test` has no non-server fallback: it classified the missing
handshake as a failure. A child exit of 0 became parent exit 1 and
`working → error`; child exit 5 remained 5; ignoring exit 1 produced 0 and
`working → done`. A mixed solution with a normal MTP module and the
no-handshake module exited 1 with `working → error`; a failing normal module
made the aggregate exit 2. Forced ANSI did not create child status records,
and no-ANSI and redirected output remained silent. All records were
ST-terminated and owned by `dotnet-test`. The retained results are
`%TEMP%\osc7501compose-forceexit\results-fx-nohs.jsonl`.

An explicitly rejected handshake, such as a mismatched protocol version, and
a child that hangs without handshaking were not exercised end to end. Existing
SDK unit tests cover rejected handshakes; the shared failure aggregation makes
the same OSC result a static expectation, not an executed observation.

After the hot-reload correction, the same SDK was rerun against the final
feed in fresh caches using the same `python harness.py <dotnet.exe> <fixture>
<isolated-home>` driver. On Windows ConPTY, 51 new-package scenarios, 51
mixed-package scenarios and 10 missing-handshake scenarios matched the earlier
feed's exit, status, framing, cancellation-marker and worker outcomes.
All 33 feed packages matched the producer's manifest; the new consumer loaded
platform DLL SHA-256
`1ED13A60523685FFDF6BF8F59772AD5ADD63D8BF1B726F8A774A5EDCBD079298`.
The 18 SDK-main cancellation cases ended with exit 130 and no completion
marker: 16 exited before release or a second Ctrl+C, while two received a
rapid second Ctrl+C and cannot isolate first-press behavior. Standalone
cancellation remained cooperative until release or a second Ctrl+C. No
hot-reload scenario or shipped SDK was rerun in this composed matrix. Results
and raw output are retained in `%TEMP%\osc7501compose-hotreload\results-*.jsonl`
and `home-*\*.log`.

### Hot reload and remaining gaps

A retained acceptance fixture consumed the final packed MTP and HotReload
`3.0.0-dev` packages. Its net11.0 platform DLL matched the hash above, and
its HotReload DLL SHA-256 was
`9440DAD20DD9B20B667B8A569FE58AD7B55A15F9AE95B0E05E3BE26245C80B68`.
An earlier force-exit-feed run of `WhenNoDeadlineIsSet_DoesNotStop` passed.
An initial run with a global `NUGET_PACKAGES` override instead reported that
the test project used VSTest; the successful runs used the separate
`TESTFX_COLLECTION_NUGET_CACHE`.

With the same packages, a real hot-reload edit was exercised under ConPTY:

```powershell
dotnet watch --project AbortAtDeadlineTests.csproj -f net11.0 -c Debug --no-restore run -- --ansi on --output Detailed
```

The first cycle printed `Test1` and emitted `idle`, `working`, `idle`.
Changing the generated fixture's test name to `Test2` produced the watcher's
`C# and Razor changes applied` message, printed `Test2` in the same test
application process, and emitted `working`, `idle`. Ctrl+C while waiting
then produced the final `idle`; the watcher exited 0, the child exited 3,
and tracked child processes were gone. The generated source was restored.
The watcher's MSBuild invocations used unique binlogs. An initial watch
attempt needed an explicit framework; a Release build could not apply the
edit, so only the successful Debug run is evidence of an actual update.

In separate active-cycle checks on the final package, a deadline produced
`idle → working → error` and exit 15. When Ctrl+C preceded the deadline, the
generated framework stayed blocked for three seconds with status `working`;
the deadline released it, after which the host emitted one `idle` and exited 3.
These checks captured raw ConPTY output, not terminal UI rendering.

No OSC-7501-aware terminal UI, Linux or macOS terminal, SDK older than 10,
NUnit/xUnit/TUnit consumer, or MTP builder failure before host creation was
validated. The standalone acceptance fixtures use a custom test framework.
The SDK change was local at the time of these runs. It subsequently merged
into SDK `main` in [dotnet/sdk#57504](https://github.com/dotnet/sdk/pull/57504),
including negotiated aggregate progress. This does not establish rollout in an
installed SDK or validate an 11.0.2xx backport. For standalone numeric progress,
see the later [determinate progress decision](determinate-test-progress.md).

Standalone SIGTERM follow-up: on modern .NET on Linux and macOS, the root
owner should make one bounded, best-effort attempt to report `idle` when it
receives SIGTERM. The handler records termination intent before queuing the
write. If normal or exceptional host completion wins the race to write the
final record, it uses `idle` instead of `done` or `error`. Reuse the
forced-Ctrl+C status-write budget without setting
`PosixSignalContext.Cancel`, changing the default process exit, or running
the Ctrl+C-specific child-stop action. The callback can observe cancellation
set by handlers that have already run, but .NET reports no final disposition
to the callback. If another handler suppresses termination afterward, the
process can continue after MTP has already reported `idle` and ended status
reporting. This path is designed for standalone runs with default SIGTERM
termination, not hosts that repurpose the signal. A packaged standalone child
that sends itself SIGTERM once a test is executing can distinguish a missing
`idle` from startup failures and verify that the signal exit remains 143.

On Linux x64, the same `TerminateWithSIGTERM_ReportsIdleWithoutChangingSignalExitCode`
case ran against two Release packs based on `b0b240ba08cb6acddb65d7e19481df0a80e4bcda`.
The child used the net11.0 asset of `Microsoft.Testing.Platform` `3.0.0-dev`
in each pack; its resolved DLL matched that pack byte for byte. With the
original implementation, the child exited 143 and emitted only
`working:app=mtp` (one acceptance failure, runner exit 2). With the fix, it
exited 143 and emitted exactly `working:app=mtp` then `idle:app=mtp`
(one acceptance pass, runner exit 0).

Both archive snapshots were packed with SDK `12.0.100-alpha.1.26609.104` using
`./build.sh -c Release -pack -bl -projects "$PWD/OscRegressionClosure.slnf"`.
The scratch filter selected the acceptance project and its required package
producers. The pack supplied repository URL/commit metadata missing from the
archives and disabled build-time code-style enforcement in both snapshots
after identical baseline formatting errors. The acceptance project was run
with `dotnet run --no-build -c Release` and the single-case filter. A separate
unit test run passed all 25 existing `CTRLPlusCCancellationTokenSourceTests`
on each of net10.0 and net11.0 on Linux. The follow-up did not validate macOS,
an OSC-aware terminal UI, or a native `dotnet test` invocation using the SDK
emitter.

The review follow-up exercised successful and throwing host completion before
the queued SIGTERM status write. With the final-state override removed, the
same two unit cases emitted `done` and `error` instead of `idle` and failed on
both net10.0 and net11.0. With the override, all 46 focused host-status and
Ctrl+C cases passed on each target. The repacked Linux net11.0 standalone
regression still emitted `working` then `idle` with exit 143.

### Recorded extension demonstrations

Seven GIFs were prepared from real Windows ConPTY runs using the current
Release Shipping feed, after `.\build.cmd -pack -c Release -bl` completed
with exit 0 and no warnings or errors. The standalone consumers use automatic
interactive ANSI/progress detection; no new mode or status flag is involved.

| Recording | Consumer / extensions | Observed result |
| --- | --- | --- |
| `mtp-standalone.gif` | Custom MTP framework, no MSTest adapter | 3 passed; exit 0; `working -> done`. |
| `mstest-reporters-pass.gif` | MSTest, TRX and HTML | 3 passed; exit 0; `working -> done`. |
| `mstest-reporters-fail.gif` | MSTest, TRX and HTML | 2 passed, `SubmitOrder` failed; exit 2; `working -> error`. |
| `mstest-retry-recovers.gif` | MSTest, Retry and TRX | `SubmitOrder` failed then passed; 3 final passes, flaky 1; exit 0; `working -> done`. |
| `sdk-multimodule-pass.gif` | Native MTP `dotnet test`, three modules | 18 passed; exit 0; root `working -> done`. |
| `sdk-multimodule-fail.gif` | Same modules, one failing Parser scenario | 17 passed, 1 failed; exit 2; root `working -> error`. |
| `sdk-retry-trx.gif` | Native MTP `dotnet test`, Retry and TRX | 6 final passes, flaky 1, merged TRX; exit 0; root `working -> done`. |

Each recording contains exactly two ST-terminated records. Standalone records
use `app=mtp`; SDK recordings use `app=dotnet-test` with no child MTP records.
TRX results were parsed to verify test identities and associated outcomes,
including the failed and successful retry attempts. HTML artifact generation
was checked, not its browser presentation.

The current platform nupkg SHA-256 is
`62C17A15E42CA7EAD0CE6EB9F7197F00FA91E8A751D994AA1D62FA95A2603239`;
the executed platform DLL is
`EC38DA7119ACE2DD86313F54466D967E020E823A9DE97E8FBB01AAEF2D478DB8`.
Shipping and isolated-cache packages and standalone output DLLs were compared.
The SDK redist remains `12.0.100-dev` at
`909b633c5b90cb619614e612c4795cd511ecd6d0`; its fixtures consumed the same feed.

**Presentation limitation:** these are 1x xterm.js replays with an explicitly
labeled **instrumented OSC 7501 decoder, not a native terminal UI**. Absolute
local paths are redacted. The 1330 x 900 GIFs use 6 fps and a 2.5-second final
hold; terminal captures cover 100/120 columns and 24/28/30 rows. Start, active
and final frames were inspected for readable, unclipped output and the correct
decoded status. They do not prove native terminal integration.

The seven clips, PR-ready captions/reproduction commands (`PR-media.md`),
raw timed recordings, report manifests and package/binary/media hashes
(`manifest.json`) are retained under the task's `files\osc7501\media` artifacts.
The GIFs and captions are prepared for delivery as session attachments; no PR
existed in either repository at preparation time, and nothing was uploaded to
GitHub. Cancellation, non-Windows terminals and native OSC-aware terminal UI
remain outside these recordings.

## Open questions

- Terminal support and actual rendered behavior have not yet been verified.
- Shipping branches, downstream package flow and servicing/backport decisions
  remain open; the locally validated SDK and MTP versions are not a rollout.
- A builder failure before an application/host exists may need a higher-level
  lifecycle hook; do not claim that path is covered without evidence.
