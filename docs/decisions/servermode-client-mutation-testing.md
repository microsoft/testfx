# ServerMode client mutation-testing experiment

## Scope and decision

This experiment targets `MutationTesting.slnx`: the ServerMode client source
validation assembly and `Microsoft.Testing.Platform.ServerMode.Client.Sources.UnitTests`.
It is not a repository-wide mutation score.

Use mutation results to add missing behavioral assertions, not to change correct
production code or introduce exclusions just to reach 100%. The one production
edit removes a dead, race-prone `SetResult` call that mutation testing exposed.
Keep equivalent, platform-specific, and defensive failure-path mutations
visible, each with a recorded proof. Test additions
must exercise the target assembly, including its embedded helpers, rather than a
different copy of a linked source file in the test assembly.

No public API, package dependency, or assembly scheduling changes. The only
shipping-code change is the `TaskExtensions.WithCancellationAsync<T>` cleanup
described under the last 28 mutants.
The native suite retains method-level parallelization with CPU-count workers.
The server-deserializer tests temporarily replace a process-global registry and
therefore run in the existing nonparallel phase, restoring the exact saved table
in `finally`. Other additions use per-test objects and owned resources.

## Research and experiments

Initial source: `158bf6e13e0c5ebb648577f93b2b3deaedb0eec1`.
Final test revision of the first PR iteration: `6bd38106cade1b272cf7aa25b6fbd1969846c8e2`.
The repair revision that resolves the last 28 mutants follows it.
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

In the first PR revision the score stayed at 98.0%; the next section resolves
the remainder. The last two reports still classified
53 and 54 other kills as timeout kills, respectively; only five/six were
individually re-scored alone before the tool stopped that check after consecutive
confirmed hangs. Their stable statuses do not prove every kill's cause.
The tool recycled 40/41 warm workers. This supports repeatable results for this
bounded experiment, not an unconditional endorsement of its timeout scoring or
drop-in CI adoption.

Native Linux passes establish execution of Unix-only cases, not Linux mutation
kills.

### Resolving the last 28 mutants

The first PR revision left 13 survivors and 15 uncovered mutants on Windows.
Each one now has one of four outcomes: a test kills it, removing dead
production code removes it, the Linux suite kills it, or a stated proof shows
no test can tell it apart from the original. No mutation exclusions were added.

| Mutants | Outcome | Evidence |
| --- | --- | --- |
| `204` | Killed | `ExitCode_WhileServerIsRunning_IsNullWithoutThrowingInternally` watches first-chance exceptions on the test thread while it reads `ExitCode` on a running server. The mutant forces a read of `Process.ExitCode`, which throws and is then caught. Targeted Windows run: 14/14 killed. |
| `1420`, `1421` | Removed: dead code | `WithCancellationAsync<T>` called `taskCompletionSource.SetResult(true)` after the original task won `Task.WhenAny`. Nothing reads that source. If cancellation fired between `WhenAny` and `SetResult`, `SetResult` threw `InvalidOperationException` instead of returning the result. The line is gone; the non-generic overload already delegates to `WaitAsync`. A cancellation that wins still throws `OperationCanceledException(cancellationToken)`. The campaign now generates 1,424 mutants instead of 1,426. |
| `218`, `225`, `226`, `229`, `231`, `232`, `234`, `262`, `263` | Killed on Linux | A Mutato 0.9.3 run in `mcr.microsoft.com/dotnet/sdk:11.0.100`, building with the repo SDK via `build.sh`, over `MtpServerProcess.LaunchCommand.cs` and `MtpServerProcess.Startup.cs` killed all nine. That run left three kinds of mutant alive: the `.exe` branch, the Windows-only candidate result, and five `Startup.cs` mutants whose tests need Windows batch files. The Windows campaigns kill all of them. |
| `1373`-`1375` | Equivalent | With the invariant culture, an empty format resolves to `DateTimeOffsetPattern`. That pattern is `MM/dd/yyyy HH:mm:ss zzz`: the calendar is Gregorian, so the time-only special case never applies. For `TimeSpan`, an empty format resolves to `c`. Checked by execution on .NET 11.0.1 and .NET Framework 4.8 over 20,006 values each, including the minimum and maximum values and offsets of ±14 hours: 0 differences. |
| `831`, `832` | Equivalent | `skipInputValidation` only turns validation on or off. The raw value is a quoted round-trip (`o`) timestamp, which contains only digits and `-`, `:`, `.`, `T`, `Z`, `+`, so it is always valid JSON. The bytes written are identical either way. |
| `368`, `372`, `377` | Equivalent | The only caller (`Json.Deserializers.Errors.cs`) passes `GetRawText()` of a `JsonValueKind.Number` element that System.Text.Json has already validated. Such a number has at most one exponent marker and one decimal point, so `IndexOf` and `LastIndexOf` return the same index. |
| `1134` | Equivalent | Both constructors and `Add` store a `TestNodeStateProperty` in its dedicated field, never in the linked list. The list walk that the mutant enables therefore finds no match and returns the same empty array. |
| `214` | Equivalent on net10.0 | `Path.GetDirectoryName` returns null only for a root, such as `\\server\App.dll`. For that path .NET also returns an empty `GetFileNameWithoutExtension`, so both variants probe a nameless `.exe`. To tell them apart, a test would need a file literally named `.exe` in the current directory. It would also encode behavior that differs on .NET Framework, which returns `App`. I tried such a test and removed it. |
| `45` | Unreachable | The read loop catches every exception, and `Close` cannot throw. `readLoop.Wait` can therefore fault only if an exception's `ToString()` throws inside that catch block. In that case, the logging argument at this site would throw again. A test would lock in that latent behavior, so none was added. |
| `121` | Unreachable without fault injection | Binding a loopback listener on port 0 fails only under OS resource exhaustion or a sandbox policy. No production seam was introduced. |
| `132` | Unreachable on .NET | On .NET 10, `TcpListener.Stop` only disposes the socket and clears state ([source](https://github.com/dotnet/runtime/blob/release/10.0/src/libraries/System.Net.Sockets/src/System/Net/Sockets/TCPListener.cs)), so it never throws `SocketException`. The catch remains for .NET Framework consumers, and the net10.0 campaign cannot run it. |
| `142`, `143` | Unreachable on supported test hosts | `IsBrowser()` is true only on browser-wasm, which cannot host this loopback-socket suite. |
| `244` | Unreachable without an unkillable process | This branch needs a process that is still running after `Kill(entireProcessTree: true)` and the fixed wait. |

The decisive measure is the union across the two operating systems that CI
runs: every mutant except the 16 proven equivalent or unreachable above is
killed on Windows or Linux.

| Final campaign | Mutants | Killed | Survived | No coverage | Wall seconds | Audit |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| Windows full 1 | 1,424 | 1,399 | 10 | 15 | 294.3 | Not requested |
| Windows full 2 | 1,424 | 1,399 | 10 | 15 | 361.3 | Clean, 1,406 re-decided |
| Linux launch/startup 1 | 59 | 50 | 6 | 3 | 277.3 | Not requested |
| Linux launch/startup 2 | 59 | 50 | 6 | 3 | 132.0 | Clean, 56 re-decided |

Each pair of campaigns produced identical statuses for every mutant
fingerprint. The Windows survivors and uncovered mutants are exactly the original
28 minus `204`, `1420` and `1421`. Every Linux non-kill except `214` is killed on
Windows, and each of the nine Unix mutants listed above failed a named test
assertion in both Linux campaigns. The Windows campaigns again credit 51 and
54 kills to timeouts. Mutato re-scored five of them alone and all five hung
again, so this file treats timeout kills elsewhere as signals, not assertion
proof. With the build cache warm, a full Windows campaign took about 5-6
minutes.

Native validation at this revision: Windows net462 533 passed / 8 skipped,
net10.0 669 / 15, net11.0 669 / 15, all with 0 failures. The Linux unmutated baseline
inside Mutato ran all 684 cases green twice. The net462 host must use a short
`--results-directory` in this worktree: its default JUnit temporary path is
261 characters and exceeds .NET Framework's path limit.

### Test-value evidence

Apart from the dead-code removal in `TaskExtensions`, this change adds safety nets
and is not a production bug fix. Correct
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
| Exception-free exit-code poll / `204` | `ExitCode_WhileServerIsRunning_IsNullWithoutThrowingInternally` | Expected no first-chance exceptions; captured `InvalidOperationException: Process must exit before requested information can be determined`. |
| Unix permission retry / `234` (Linux) | `ShouldRetryApphostThroughDotnetOnUnixRequiresManagedApphostAndPermissionDenied ("App.dll","Apphost",13,True)` | Expected true, actual false. |
| Retry uses caller's factory / `263` (Linux) | `StartAsyncOnUnixRetriesThroughDotnetWhenApphostInterpreterIsNotExecutable (True)` | Expected 2 owned processes, actual 1. |

The `TaskExtensions` edit removes code rather than adding behavior. The suite
passes on every target framework both before and after it, and the
cancellation-wins path still throws `OperationCanceledException` for the caller's
token. Its only behavioral effect is removing an `InvalidOperationException` that
could occur when cancellation raced a completed task. That race has no
deterministic trigger, so no test claims to reproduce it.

Reports, exact commands, source-patch hashes, and TRX files are retained in the
experiment's task-local artifacts; they are not public URLs. This record includes
the reviewer-visible results and failure excerpts rather than linking local
filesystem paths. Timeout-only kills elsewhere in the campaign are not credited
as assertion proof. No shipping API, protocol, package, or rendered surface
changed, so package-consuming acceptance and visual demonstrations are
inapplicable here.

These safety nets add tests only: correct production code should remain
green, and deliberate compiling mutations should fail for the intended
behavioral reason. Native runs establish scheduling behavior separately from
Mutato's in-process VSTest lanes. Linux validation uses the same built managed
layout in an isolated .NET 10 runtime container, not the Windows apphost.

### 2026-12-15: sharded Stryker continuation

The source/assertion review selected only observable gaps for additional
coverage: `MtpServerProcess` state reads after its owned `Process` has been
disposed, the explicit `TestProgressMessage` validation message, the bounded
grace period for a connection-reset diagnostic, and the JSON-RPC `2.0` version
and numeric error-ID fallback in the actual JSON serializer. The existing
stdout/stderr flood tests already exercise both pipe-drain paths; their
connection timeout was shortened to 20 seconds so a missing drain produces
a bounded test failure instead of a Stryker worker timeout.

No tests were added for equivalent or unreachable survivors: constant hash
codes remain valid for equal objects; state-property linked-list branches cannot
be reached through valid `PropertyBag` construction; the null formatter's
removed return only falls through to `StringBuilder.Append(null)`; the
`TaskExtensions` survivors are completed-task or default-scheduler paths; and
the invariant date/time formats and raw JSON validation have identical
observable output. No production code, mutation filters, exclusions, or
assembly scheduling were changed.

The uncovered-mutant audit selected the missing-`id` error envelope as one
additional caller-visible case. `Json_DeserializeError_RejectsMissingId`
asserts that the exact input
`{"jsonrpc":"2.0","error":{"code":-1,"message":"failure"}}` throws
`MessageFormatException("'id' field is missing")`. In shard 1, both mutants at
`Json.Deserializers.Errors.cs:18` were covered by that test: mutant `1767`,
which replaces the diagnostic with an empty string, was killed; mutant `1766`,
which removes the guard body, survived. The latter is behaviorally equivalent:
`BindRpcId` at lines 91–94 independently detects the missing property and throws
the same exception with the same message. The test therefore adds direct
contract coverage and kills a diagnostic mutation, but does not kill the
redundant-guard mutant.

The remaining no-coverage entries are not test additions for this Windows
campaign: the Unix apphost-mode and retry branches require Unix; the browser
guard requires a browser/WASM runtime; the primitive JSON fallback arms accept
`JsonValueKind.Undefined`, which cannot be produced by parsing JSON bytes; and
the apphost path's null-directory fallback cannot occur for the non-null managed
assembly path accepted by its caller. The other entries are best-effort cleanup
or debug-log paths that require process/socket failures with no deterministic existing seam. The read-loop
wait path already has a rendezvous test; its uncovered mutation is the
exception-only debug log.

The survivor review also distinguishes non-behavioral or invalid mutations
from coverage gaps. Removing the first `_closedReason` check in
`MtpJsonRpcConnection.SendRequestAsync` still reaches the post-registration
check, which removes the request and throws the same latched exception. The
two reported `MtpServerProcess` catch-body removals are invalid C# when applied
literally: a focused compiler probe reports CS0161 for the empty catch bodies
in these non-void getters, so their Stryker "Survived" status is not evidence
of a testable behavioral mutant. No tests or filters will be added for those
cases.

The focused Windows native run used the repository toolchain, Debug/net10.0,
and x64. Its TRX reports 697 tests: 682 passed, 15 skipped, zero failed; the
new missing-`id` test passed. Four fresh Windows Stryker 5.0.0 shards captured
the same 697 tests:

| Shard | Killed | Survived | No coverage | Timeout | Runtime errors | Score |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 541 | 20 | 0 | 7 | 0 | 96.48% |
| 2 | 512 | 7 | 9 | 38 | 0 | 97.17% |
| 3 | 655 | 19 | 14 | 48 | 3 | 95.52% |
| 4 | 241 | 2 | 9 | 5 | 2 | 95.72% |

Combined, the reports contain 1,949 killed, 48 survived, 32 no coverage, 98
timeouts, 5 runtime errors, 634 compile errors and 759 ignored mutants.
Stryker counts timeouts as kills and excludes runtime/compile errors and ignored
mutants from its score, yielding 2,047 / 2,127 = **96.24%**. This local
Windows result is below 100% and is not a replacement for the scheduled Linux
run; it is based on worktree commit `5476c5526e04c75d18eb921edb31472acb639e63`
plus uncommitted task changes.

Linux validation was attempted in WSL with both SDK
`12.0.100-alpha.1.26609.104` and the scheduled revision's
`12.0.100-alpha.1.26571.102`. Both builds failed on IDE0055 formatting
diagnostics in unchanged `IMessageFormatter.cs` (eight diagnostics on lines
15, 24–28 and 32). The historical SDK installed successfully. Separately, the
existing Windows-built managed `net10.0` test layout ran under Linux
`.NET 10.0.15`: 685 passed, 12 skipped, zero failed, including the new
missing-`id` test. This is Linux runtime execution, not a Linux build or Stryker
run; those remain incomplete. No conclusion about the scheduled Linux score is
drawn from the Windows campaigns. The Linux TRX and failed-build log are
retained under
`artifacts/mutation-testing/server-mode-client-followup-final/linux/`.
