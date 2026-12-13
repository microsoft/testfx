# ServerMode client mutation-testing experiment

## Scope and decision

This experiment targets `MutationTesting.slnx`: the ServerMode client source
validation assembly and `Microsoft.Testing.Platform.ServerMode.Client.Sources.UnitTests`.
It is not a repository-wide mutation score.

Use mutation results to add missing behavioral assertions, not to change correct
production code or introduce exclusions just to reach 100%. Keep equivalent,
platform-specific, and defensive failure-path mutations visible. Test additions
must exercise the target assembly, including its embedded helpers, rather than a
different copy of a linked source file in the test assembly.

No shipping behavior, public API, package dependency, or assembly scheduling changes.
The native suite retains method-level parallelization with CPU-count workers.
The server-deserializer tests temporarily replace a process-global registry and
therefore run in the existing nonparallel phase, restoring the exact saved table
in `finally`. Other additions use per-test objects and owned resources.

## Research and experiments

Initial source: `158bf6e13e0c5ebb648577f93b2b3deaedb0eec1`.
Final test revision: `6bd38106cade1b272cf7aa25b6fbd1969846c8e2`.
The following documentation commit changes no test or production code.

The evaluated tool is `dotnet-mutato` 0.9.3
([source revision](https://github.com/StuDevLabs/mutato/tree/dca03de483f4066aab72d282c636b0767e7a38f9)),
whose command is `mutato`. The native baseline executed 606 cases: 598 passed,
8 platform skips, and no failures.

| Initial Windows campaign | Result |
| --- | --- |
| Configuration | Debug, net10.0, eight warm workers, auto-selected VSTest host |
| Wall time | 349.48 seconds |
| Mutants | 1,426 |
| Killed | 1,305, including 55 timeout kills |
| Survived / no coverage | 31 / 90 |
| Reported score | 91.5% |

Timeouts are not behavioral assertion proof. A successful campaign exit is not
proof that every kill is reliable. Repeated campaigns below therefore disable
history reuse and increase the per-mutant ceiling to 30 seconds; the isolation
audit changes warm-lane composition to check verdict stability.

The repository-pinned Stryker 5.0.0 comparison was inconclusive: its default
coverage mode hit coverage-relay delays, and the repository's
`perTestInIsolation` mode did not finish within a twelve-minute execution cutoff.
Its operators and mutant count also differ. This is not a measured speedup ratio.

### Build-output isolation

Mutato 0.9.3 leaves generated sources under project-local `obj/mutato`, while this
repository normally places intermediates under `artifacts/obj`. Those leftover
sources were included by a subsequent ordinary build, producing duplicate
declarations. Move or remove only the experiment-owned `obj/mutato` directories
before the next normal build. Do not remove unrelated `obj` directories or clear
shared package caches.

Keep the tool installation, reports, history, and cache task-local; the tool's
default history is shared by worktrees. Run in a disposable checkout when
possible. This experiment does not add Mutato to the repository's CI or tool
manifest.

## Added safety nets

- Server and client JSON-RPC envelope decoding, typed parameters, malformed
  locations, optional versions, capability identity, error correlation, and
  explicit node-type preservation independent of property order.
- Model identity, progress invariants, target-assembly collection guards,
  exception details, and stopwatch startup.
- Null test-update notifications, dispatcher installation before detachment,
  async read-loop identity, launch working-directory diagnostics, and stderr
  retention after disposal.
- Cancellation priority over stopped-server diagnostics, without invoking the
  diagnostic callback for an already-canceled connection attempt.
- Unix apphost retry conditions and caller-provided process ownership during
  an actual permission-denied retry.

Embedded helper types are hidden from compile-time references. Their tests bind
methods from the source validation assembly explicitly and verify that identity;
they do not credit the polyfill copy linked into the test executable.

## Validation

Commands use the repository-pinned toolchain:
SDK `12.0.100-alpha.1.26571.102`, Debug/net10.0, on a machine reporting
32 logical processors. Output-path placeholders below denote task-owned paths.

```powershell
$env:MutationTesting = 'true'
$project = "$PWD\test\UnitTests\Microsoft.Testing.Platform.ServerMode.Client.Sources.UnitTests\Microsoft.Testing.Platform.ServerMode.Client.Sources.UnitTests.csproj"
.\eng\build.ps1 -restore -build -projects $project -msbuildEngine dotnet -verbosity minimal -nobl -nodeReuse:$false /p:UseSharedCompilation=false "/bl:<unique-binlog>"
$env:DOTNET_ROOT = "$PWD\.dotnet"
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Platform.ServerMode.Client.Sources.UnitTests\Debug\net10.0\Microsoft.Testing.Platform.ServerMode.Client.Sources.UnitTests.dll --report-trx --results-directory <results>
mutato --project src\MTP\Microsoft.Testing.Platform.ServerMode.Client.Sources\Microsoft.Testing.Platform.ServerMode.Client.Sources.csproj --test-project test\UnitTests\Microsoft.Testing.Platform.ServerMode.Client.Sources.UnitTests\Microsoft.Testing.Platform.ServerMode.Client.Sources.UnitTests.csproj --configuration Debug --target-framework net10.0 --host vstest --workers 8 --no-history --no-reuse --recheck --timeout 30 --audit-percent 100 --plain --json <report.json> --html <report.html>
```

An earlier targeted build reused already-built, unchanged dependencies and
succeeded with no warnings or errors. Final validation uses the restore/build
command above. Do not switch `MutationTesting` without restoring: a clean rebuild
without restore encountered 871 duplicate-reference errors because the old
assets still selected signed MSTest 5 packages while mutation configuration
selected locally built open-key MSTest projects. Restore the matching
configuration rather than changing project references or clearing shared caches.

The first strengthened native suite added 76 cases (a subsequent cancellation
priority case brings the final addition to 77):

| Native run | Passed | Failed | Skipped | Total | Test duration |
| --- | ---: | ---: | ---: | ---: | ---: |
| Windows | 667 | 0 | 15 | 682 | 39.258 seconds |
| Linux | 670 | 0 | 12 | 682 | 23.066 seconds |

Both runs exited zero with method-level parallelization and 32 workers. Linux
uses the identical built test layout in `mcr.microsoft.com/dotnet/runtime:10.0`
(runtime 10.0.15), with networking disabled, a read-only test-layout mount, and
a separate writable results mount:

```powershell
docker run --rm --network none --mount "type=bind,source=<built-layout>,target=/tests,readonly" --mount "type=bind,source=<results>,target=/results" -e TESTINGPLATFORM_TELEMETRY_OPTOUT=1 -w /tmp mcr.microsoft.com/dotnet/runtime:10.0 dotnet /tests/Microsoft.Testing.Platform.ServerMode.Client.Sources.UnitTests.dll --report-trx --report-trx-filename linux-strengthened.trx --results-directory /results
```

After the final campaigns, all 22 experiment-owned `obj/mutato` directories
were isolated before rebuilding. The matching restore rebuilt the dependencies;
a final targeted build with `BuildProjectReferences=false` passed with zero
warnings/errors after an `IDE0008` explicit-type correction. That last
`var clock` to `Stopwatch clock` correction produced byte-identical method IL
to the campaign's stopwatch test. No assertions changed after the final paired
campaigns. The rebuilt target has no Mutato assembly references or types.

Three fresh native processes per OS then ran the final 683-case suite:

| Final native OS | Runs | Passed per run | Failed | Skipped per run | Duration range |
| --- | ---: | ---: | ---: | ---: | --- |
| Windows | 3 | 668 | 0 | 15 | 27.286-29.008 seconds |
| Linux | 3 | 671 | 0 | 12 | 21.550-21.728 seconds |

All six processes exited zero, with the same test identities and outcomes in
each OS's repeats. Scheduling remained method-level with 32 workers. The Linux
TRXs confirm six retry truth-table rows and both real EACCES/process-factory
variants passed. These runs use the same clean managed layout, not instrumented
outputs. Other target frameworks (`net11.0`, `net462`) were not executed.

### Mutation iterations

The first strengthened full campaign exited zero: 1,398 killed, 13 survived,
15 uncovered, and a reported 98.0% score. All 1,426 fingerprints
(source path, location, operator, replacement) matched the original campaign.
Of the original 121 non-killed mutants, 93 became killed; none of the original
1,305 kills became non-killed. Both unmutated baseline passes were clean.
The 100% isolation audit re-decided 1,407 warm mutants with no verdict changes.

This more thorough run was not uniformly fast: external wall time was
1,553.35 seconds, including a 776.8-second instrumented build and
109.4-second native precompilation. Mutato's own phase accounting reported
919.0 seconds for build, 221.6 seconds for coverage, 227.3 seconds for the
initial warm sweep, and 131.5 seconds for its audit. Do not extrapolate the
initial 349.48-second benchmark to a clean or contended build.

Of those 93 new kills, 91 had named test failures; two were timeout-only
(`#124` and `#1418`). This prompted another iteration, rather than crediting
both as assertion proof:

- The stopwatch test now checks the underlying clock's running state directly,
  avoiding a timing-dependent counterfactual that the tool terminated before
  the elapsed-time assertion ran.
- The cancellation pre-check is not equivalent when the diagnostic callback
  reports a stopped server: removing it can replace cancellation with that
  failure. A new case checks the cancellation token and that the callback was
  not invoked.
- Read-loop cleanup releases its pending read even if an earlier assertion
  fails, then joins the original loop task.

| Full campaign | Cases | Killed | Survived | No coverage | External seconds | Audit |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| First additions | 682 | 1,398 | 13 | 15 | 1,553.35 | Clean, 1,407 re-decided |
| Deterministic stopwatch | 682 | 1,397 | 14 | 15 | 487.51 | Clean, 1,408 re-decided |
| Cancellation priority | 683 | 1,398 | 13 | 15 | 402.81 | Clean, 1,408 re-decided |
| Unchanged final repeat | 683 | 1,398 | 13 | 15 | 412.62 | Clean, 1,408 re-decided |

Every campaign exited zero with fresh verdicts, no history reuse, two clean
unmutated passes, and a 100% isolation audit. The second campaign exposed the
timeout-only cancellation verdict as a survivor; a clean isolation audit alone
was not sufficient evidence. The final two campaigns used identical test-source
hashes and produced identical statuses for all 1,426 fingerprints. All 93
addressed original non-killed mutants failed through named tests in both final
campaigns, not timeout-only outcomes.

The final score remains 98.0%, not 100%. The last two reports still classified
53 and 54 other kills as timeout kills, respectively; only five/six were
individually re-scored alone before the tool stopped that check after consecutive
confirmed hangs. Their stable statuses do not prove every kill's cause.
The tool recycled 40/41 warm workers. This supports repeatable results for this
bounded experiment, not an unconditional endorsement of its timeout scoring or
drop-in CI adoption.

Native Linux passes establish execution of Unix-only cases, not Linux mutation
kills.

### Remaining-mutant accounting

No mutation exclusions or production changes were added. The following
identifiers refer to Mutato 0.9.3 at the source revision above; they are not
portable mutation identities.

| Mutants | Disposition and limit |
| --- | --- |
| `204` | For a running process, reading `ExitCode` throws and the existing catch returns null; forcing the preceding `HasExited` branch preserves that result. |
| `218` | Forcing the Windows apphost branch is indistinguishable on Windows. The opposite path has native Linux coverage, not an executed Linux mutation verdict. |
| `368`, `372`, `377` | Valid JSON number tokens have at most one exponent marker and one decimal point. First/last occurrence selects the same position; invalid repeated separators are rejected before this parser. |
| `831`, `832` | Validating an already-valid, quoted round-trip date/time JSON string changes validation work, not the output or accepted typed values. |
| `1134` | The state-property fast path keeps state properties out of the ordinary property list. The mutated condition can add an empty-list scan, not change the returned properties. |
| `1373`-`1375` | Empty invariant `DateTimeOffset`/`TimeSpan` formats select the same defaults as the explicit formats. |
| `1420` | The private completion signal's Boolean value is never read. |
| `1421` | Removing completion of a private signal after the original task wins does not change the intended result. It may remove an accidental cancellation-race exception; unrestricted equivalence is **not** claimed, and no test requires that exception. |
| `225`, `226`, `229`, `231`, `232`, `234`, `262`, `263` | Unix executable permissions and apphost retry paths are uncovered in Windows mutation runs. Native Linux runs exercise executable/non-executable apphosts, retry truth-table rows, the warning, and both process-factory variants. Linux mutation sensitivity remains unmeasured. |
| `142`, `143` | Browser/WASM unsupported-transport diagnostics are outside the desktop socket suite. |
| `214` | The fallback is unreachable for a managed DLL path: its directory name is a string, possibly empty, rather than null. |
| `45` | Diagnostic for an abnormally faulted private read-loop task; ordinary transport failures are already handled inside that loop. |
| `121`, `132` | Listener binding/stop OS-failure cleanup and diagnostics. No OS-resource exhaustion or production-only injection seam was introduced. |
| `244` | Diagnostic when process termination exceeds its fixed bound. No deliberately unkillable process or timing-sensitive assertion was introduced. |

These are explicit limits, not a 100% coverage claim. A new supported consumer
or reproducible failure should reopen the corresponding disposition.

### Test-value evidence

This is a test-only safety-net change, not a production bug fix. Correct
production passed before and after the additions. Mutato's compiling
counterfactuals change production behavior while retaining the tests; they are
not pristine-baseline runs. The third full campaign killed all 93 addressed
original non-killed mutants through named test failures, including the two
previously supported only by timeout outcomes.

Representative executed counterfactuals:

| Contract / mutant | Test | Observed failure with mutation |
| --- | --- | --- |
| Read-loop identity / `14` | `JsonRpcConnection_ReadLoopIdentity_FlowsAcrossAwaitWithoutLeakingToCaller` | `Assert.IsFalse(connection.IsOnReadLoopFlow)`: actual true. |
| Installed dispatcher / `15` | `ShutdownAsync_DetachesNotificationAndServerRequestHandlers` | Dispatcher unexpectedly null before shutdown. |
| Cancellation priority / `124` | `AcceptAsyncWhenAlreadyCanceledDoesNotProbeServerState` | Expected `OperationCanceledException`, caught `InvalidOperationException: server stopped`. |
| Working-directory field / `256` | `StartAsyncWithCustomOptionsUsesLoggerAndPreservesLaunchDetails` | The bounded cwd-field pattern did not match; the executable's path alone no longer satisfies the assertion. |
| Stderr preservation / `269` | `ProcessState_WhenUnderlyingProcessHasNoReadableState_ReturnsSafeDefaults` | Expected `Standard error: startup diagnostic`, actual empty string. |
| Null-id error validation / `290` | `ClientDecoder_UncorrelatedErrorWithMethod_IsRejectedAsAnErrorEnvelope` | Expected protocol diagnostic differed (expected length 66, actual 25). |
| Target-assembly guard / `306` | `EnsureNotEmpty_EmptySequences_RejectTheNamedArgument` | Expected exact `ArgumentException`; no exception thrown. |
| Started stopwatch / `1418` | `SystemStopwatch_StartNew_StartsMeasuringWithoutAnExplicitStart` | `Assert.IsTrue(clock.IsRunning)`: actual false. |

Reports, exact commands, source-patch hashes, and TRX files are retained in the
experiment's task-local artifacts; they are not public URLs. This record includes
the reviewer-visible results and failure excerpts rather than linking local
filesystem paths. Timeout-only kills elsewhere in the campaign are not credited
as assertion proof. No shipping API, protocol, package, or rendered surface
changed, so package-consuming acceptance and visual demonstrations are
inapplicable to this test-only change.

These are test-only safety-net additions: correct production code should remain
green, and deliberate compiling mutations should fail for the intended
behavioral reason. Native runs establish scheduling behavior separately from
Mutato's in-process VSTest lanes. Linux validation uses the same built managed
layout in an isolated .NET 10 runtime container, not the Windows apphost.
