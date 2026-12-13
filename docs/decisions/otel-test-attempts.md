# OpenTelemetry test attempts: research and decisions

## Problem and contract

Use the existing OpenTelemetry stream to identify invocations that overlapped
and to distinguish a failed attempt from its successful retry. The first
increment represents each MSTest `ITestMethod.InvokeAsync` invocation as a
non-ambient `MSTest.TestAttempt` span, with the GUID from `TestContext`,
the MSTest in-process attempt number, display name, timestamps and raw MSTest
outcome. A skipped case that never invokes user execution has no attempt span.

The producer is the MSTest adapter in `MSTest.TestAdapter` (5.0 preview on
`main`), through the existing platform activity service in
`Microsoft.Testing.Extensions.OpenTelemetry` and `Microsoft.Testing.Platform`
(3.0 previews here). The application or MTP still owns the provider and exporter,
and decides what to sample and retain. No new registration, sink, handshake,
public API, or report schema is needed. Older adapters or traces with sampling
may lack attempt spans; that is not evidence that attempts did not run. No
change to test selection, scheduling, retries, or process exit codes.

## Research and decision

- 2026-12-11, base `8674662874b6fbbcf153b62b8f417458d51eb05f`:
  `MtpTestResultRecorder` aggregates folded rows and in-process retries
  under one `TestExecution` lease. Writing a single attempt ID on that span
  would overwrite earlier IDs. An event carrying the ID would preserve
  multiplicity but would require pairing boundaries to recover intervals.
- `TestMethodInfo.InvokeAsync` already creates the identity before global test
  initialization. A child span gives each invocation its own interval without
  making it current. Canonical test spans keep their existing IDs and outcomes,
  and HTTP/user spans still attach to the same parent. The existing factory
  also supports the noncanonical MTP path and is not installed by VSTest.
- TestFx already retains completed spans locally with `TestFxOpenTelemetry`.
  Reuse that and other OTel exporters; no new timeline format. Attempt spans
  do not represent late background work beyond a returned timeout or replace
  CrashDump/HangDump for spans that never end. Worker/chunk/lock metadata and
  analysis of overlapping intervals are separate increments: scheduler lanes
  are not managed threads, and overlap is not causation.

### Spans that start but never end (crash)

#### Phase 1 implementation contract (2026-12-11)

The controller and host consume aligned `Microsoft.Testing.Platform`,
`Microsoft.Testing.Extensions.CrashDump`, and
`Microsoft.Testing.Extensions.OpenTelemetry` 3.0 development packages. The
controller owns recovery and exporter disposal; the host owns the unchanged
v1 journal. No new handshake or public API is required. Older or disabled OTel
services simply omit recovery telemetry. Crash handling, cancellation, exit
codes, sequence-off behavior, and graceful-exit cleanup remain unchanged.

The controller forwards its current W3C context through
`TESTINGPLATFORM_TRACEPARENT` and `TESTINGPLATFORM_TRACESTATE`, also replacing
the child's standard variables because those take precedence in existing hosts.
This only modifies the child environment, not the controller's environment.
Each unmatched v1 start produces a distinct `TestExecution.Incomplete` span,
with the journal timestamp as its start and the controller's observed exit time
as its end. The latter is an **upper bound**, not the test's actual end; the
last journal timestamp is only a lower bound and is not used as the span end.
Error status, test identity/name, `test.case.result.status=error`,
`test.case.incomplete=true`, and dump/sequence file URIs distinguish recovery
from ordinary completed execution. Only dumps actually published by this
controller are associated. The v1 journal normalizes tabs and newlines in UIDs
to spaces, so a recovered UID is published as `test.case.id` only when it
contains no space (and is therefore provably lossless); otherwise it is published
as `test.host.crash.sequence.test_case.id` so it cannot be mistaken for, or
correlate with, a different canonical test.

Recovery uses a separate internal capability
(`IPlatformOpenTelemetryServiceWithLinkedTestExecutionActivities`) rather than a
new member on the existing test-execution interface, so an older OpenTelemetry
extension still loads against a newer platform and simply omits recovery spans.
Because the recovery span's link is also its parent, the span starts from the
full linked context and keeps the parent's tracestate even when no root
tracestate is propagated through the environment.

V1 contains no host span context. Consequently recovery spans are siblings of
the host root under the controller's current `Run` span, with an ActivityLink
to that launch context; **no link to the unknown canonical test span is fabricated**. A new
span ID is always allocated, even if a completed host span was flushed before
its journal end record. This prevents ID reuse, not two distinct records for
that uncertain boundary. Sampling and lost completed exports remain limitations.
Phase 2's per-attempt journal/context is explicitly deferred.

| Requirement / risk | Planned automated E2E evidence | Surface |
| --- | --- | --- |
| Real crash recovery, trace propagation with inherited parent, identity, upper-bound end, fresh IDs and dump association | Packed CrashDump + OTel consumer: journal two starts and one end, FailFast, parse exported controller and host spans, verify one incomplete span, dump and parent exit 7 | Export payload and files; nonvisual |
| Opt-in and lifecycle | Same consumer with OTel disabled, sequence disabled, and graceful completion; no synthetic records or false success | Existing crash summary unchanged |

Validation targets Windows x64 and the current .NET target first; existing
multi-target builds guard the internal abstraction. Each launch has its own
results directory and exporter file, and environment overrides belong only to
that child. Assembly scheduling remains method-parallel. No external collector,
reporter UI, or downstream SDK rollout changes are involved. This session owns
the increment through validation; release-branch/backport decisions remain with
the feature owner before rollout. No servicing branch is enabled here.

#### Phase 1 executed evidence

The Windows x64 Release pack (`.\build.cmd -pack -c Release -bl`) succeeded
with no warnings or errors using SDK `12.0.100-alpha.1.26571.102`.
The source state was base `efe3076900b9922b23d8b9f7c19772856a383cf4`
plus this increment. The retained `src`/`test` patch SHA-256 is
`BC9C3C43C64BA87B539CA6FCAF0E589B349B84B2A85378697423E90D77496120`.

The four source-declared names were independently discovered and then executed
by `CrashDumpOpenTelemetryTests.CrashRecovery_ExportsOnlyUnmatchedStartsWhenOptedIn`:
`CrashTelemetry_Crash`, `CrashTelemetry_OtelDisabled`,
`CrashTelemetry_SequenceDisabled`, and `CrashTelemetry_Graceful`.
All four passed, none failed or skipped, outer exit 0. The execution gate
independently reconciled planned/selected/executed/passed counts of 4 and a fresh
TRX. The outer runner targeted `net12.0`; its generated consumer actually ran
the `net11.0` reflection apphost, with OpenTelemetry `1.21.0`.
The fixture also built, but did not execute, its source-generated variant.

The consumer completed UID `completed`, started UID `crashing`, waited for the
real flushed journal, then called `Environment.FailFast`. The controller
returned 7 and published exactly one Mini dump and one journal. Exactly one
`TestExecution.Incomplete` represented `crashing`, alongside one completed
`completed` span with canonical status `pass`. Assertions checked trace and
tracestate inheritance despite an incoming standard traceparent, exact start,
bounded observed end, Error/incomplete attributes, unique span IDs, link and
parent identity, dump/journal URIs, and the absence of an attempt ID.
The opted-out crash cases still returned 7; graceful completion returned 0
without a dump, surviving journal, or recovery span.

Both processes reported the loaded Platform, CrashDump and OpenTelemetry DLL
paths and SHA-256 hashes. The test compared each DLL with its selected
`lib/net11.0` entry and compared the resolved cached package with the current
shipping `.nupkg`. All three package versions were `3.0.0-dev`:

| Shipping package | Green SHA-256 |
| --- | --- |
| `Microsoft.Testing.Platform.3.0.0-dev.nupkg` | `F2C026E2E017674E3C9BBE8DF98D9653A5BC8F19817AE0644D69E831924BCB36` |
| `Microsoft.Testing.Extensions.CrashDump.3.0.0-dev.nupkg` | `088CCD5C641DAD281766B1B89857B023D58581F565DE4BA071A8DD7D15A79DE6` |
| `Microsoft.Testing.Extensions.OpenTelemetry.3.0.0-dev.nupkg` | `56FB722DA4F25DCEDEB1475E235A8E3EF8175C8D4C3A8357C7CCD9BE18ADBF1F` |

After packing, the exact focused commands were:

```powershell
$project = 'test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj'
$filter = 'FullyQualifiedName~CrashDumpOpenTelemetryTests'
$results = Join-Path (Get-Location) 'artifacts\TestResults\Release\crash-green'
& .\.dotnet\dotnet.exe test --project $project -c Release --no-build --filter $filter --list-tests text -p:UsingDotNetTest=true -p:TestingPlatformCommandLineArguments= -p:TestRunnerAdditionalArguments= "-bl:$results\discovery.binlog"
& .\.dotnet\dotnet.exe test --project $project -c Release --no-build --filter $filter -p:UsingDotNetTest=true -p:TestRunnerAdditionalArguments= "-p:ArtifactsTestResultsDir=$results" "-bl:$results\test.binlog" --show-test-results all
```

The behavior-removal comparison used a separate worktree at the same base,
retaining this code patch and all tests, but passing `null` instead of
`serviceProvider.GetPlatformOTelService()` to the CrashDump lifetime handler
registration. This disables only recovery telemetry, leaving the APIs,
controller trace propagation, dump collection and journal replay intact.
Its full Release pack succeeded with no warnings or errors. The same test
command and selector, with comparison-local outputs and a new consumer cache,
executed all four rows: three passed, `CrashTelemetry_Crash` failed,
none skipped, outer exit 2. The intended failure was
`Assert.ContainsSingle(recovered)`: expected 1, actual 0, after the dump,
journal, parent exit, completed test and binary-provenance assertions passed.
This is a compiling behavior-removal experiment, not a pristine-base run.
The comparison's CrashDump package SHA-256 was
`35B645FDA42C4E8DEDB52152E05618CDADA70147EBB15D031DA826DE01F51603`.
The acceptance source SHA-256 was identical in both states:
`44091EED2336FD943569704EEA0AC5788A9109280548507F084B8557BF4CD424`.

The original enabled state was then executed again using the same command,
with `$results` ending in `crash-green-final`: all four rows passed, none
failed or skipped, outer exit 0. The execution gate again verified all four
planned cases. The green package hashes above were unchanged. Trace propagation
has executed topology assertions, but was not separately disabled in a mutation.
Logs, TRXs, restore manifests, package hashes, exported payloads and available
build binlogs were retained locally; no external evidence publication was
authorized.

The generated project was built by the fixture with `dotnet build <asset>
-c Release -p:MSBuildTreatWarningsAsErrors=true -p:TreatWarningsAsErrors=true`
and a binlog, then launched with `--crashdump --crashdump-type Mini
--crash-sequence on|off --results-directory <row-directory>`.
Initial test authoring runs caught a multiple-folder NuGet restore manifest,
the existing canonical status spelling `pass`, and the intermediate controller
`Run` activity. The fixture and assertions were corrected against those actual
contracts; those setup failures are not regression-sensitivity evidence.

Focused extension unit tests used the unchanged method-parallel assembly
scheduling (32 workers here). The selector was
`FullyQualifiedName~OpenTelemetryPlatformServiceTests|FullyQualifiedName~CrashDumpSequenceRecoveryBehaviorTests|FullyQualifiedName~CrashDumpTests`.
For each of `net10.0`, `net11.0`, `net462`, and `net472`, 138 passed,
none failed, and four existing crash-report cases were skipped because crash
reports are unsupported on Windows; both new tests passed on every target.
The command was `.\.dotnet\dotnet.exe
artifacts\bin\Microsoft.Testing.Extensions.UnitTests\Release\<TFM>\Microsoft.Testing.Extensions.UnitTests.dll
--filter <selector> --report-trx --results-directory <per-TFM-results>` for
modern .NET, or the corresponding `.exe` directly for .NET Framework.

**Compatibility:** Kept
`CrashDumpProcessLifetimeHandler(ICommandLineOptions, IMessageBus, IOutputDevice, CrashDumpConfiguration)`
and the four-argument `StartTestExecutionActivity(string, IEnumerable<KeyValuePair<string, object?>>?, string?, DateTimeOffset)`
unchanged because already-compiled friend callers bind to those signatures and
would otherwise encounter `MissingMethodException`. New overloads provide the
OTel service and linked timing contract; only InternalAPI unshipped records
were added. Existing focused tests exercised the old entry points alongside
the new service/recovery tests. No shipped API baseline changed.

The changed surface is an export payload, not a rendered UI; the existing
terminal crash summary is unchanged. The retained payload has Error status,
UID `crashing`, one dump URI, and a link to the controller `Run` span.
No external collector or hosted UI was published to. Linux/macOS crash
collection, live CI execution, and servicing/release-branch validation remain
unproven. The Windows Release acceptance shard selects this assembly with
`FastAcceptanceTest=true` and a class partition; these four rows have no opt-in
category or conditional gate.

#### Original investigation

- OTel SDK processors and exporters only receive spans when they end, and
  OTLP has no "started" record. When the host dies abruptly, in-flight spans
  and any batched completed spans that have not been flushed are lost. Making
  the in-process exporter more eager cannot fix this. Only a process that
  survives the crash can report it.
- MTP already has the crash-surviving pieces:
  - `--crashdump` runs `CrashDumpSequenceLogger` in the host. It writes
    `STARTED`/`ENDED` lines with AutoFlush, so each record reaches the OS
    before the next one.
  - On a non-graceful exit, `CrashDumpSequenceFileHandler` in the controller
    replays the file and prints the tests that were in flight.
  - HangDump asks a live host for its in-progress tests over IPC.
  - The controller process has its own `IPlatformOpenTelemetryService`.
- Gaps:
  - The controller does not export `TRACEPARENT` to the child host, so the
    controller trace and host trace are unrelated.
  - The journal does not carry the canonical span's trace or span ID. It is
    written while the in-progress message is consumed, and
    `TestExecutionActivityBroker.Activate` starts the span only after that
    publication.
  - Attempt IDs, `test.case.attempt.id`, are not in the journal.
- Recommended design:
  1. When OTel is enabled, the controller propagates its context to the host
     through `TESTINGPLATFORM_TRACEPARENT`, giving controller and host one
     trace.
  2. The journal gains the attempt ID, and optionally a pre-allocated span
     ID, while keeping the v1 line format backward-readable.
  3. After a crash, the controller emits one synthetic span for each unmatched
     `STARTED` record in the same trace. The span uses the journalled start
     time, the last journal timestamp or the observed exit time as its end,
     status Error, and attributes such as `test.case.id`,
     `test.case.attempt.id`, `test.case.result.status=error`, and
     `test.case.incomplete=true`. It is also linked to the dump artifact.
     The end time is an upper bound on the crash, not the real end.
     Synthetic spans must not reuse the host span's ID, because a host flush
     could otherwise create a duplicate. The span is therefore a sibling with
     a link, not a replacement.
- Phasing, because step 3's attempt attribute depends on step 2:
  - Phase 1 uses the existing v1 journal: steps 1 and 3, keyed by
    `test.case.id` and the journalled timestamps, without
    `test.case.attempt.id`.
  - Phase 2 adds the journal change in step 2, then the attempt attribute.
    It crosses components: MTP writes the journal from the in-progress
    message, while MSTest creates attempt IDs. A single in-progress execution
    can also cover several folded rows or in-process retries, so the journal
    needs one record per attempt rather than one attempt ID per test.
- Rejected alternatives:
  - A "started" OTel log or event from the host is still subject to batching
    and lost exports, so it only helps when the host gets to flush.
  - Reconstructing spans offline from the journal in `report_test_traces.py`
    is useful in this repository but gives shipped users nothing.
- Implementing this requires an opt-in combination of CrashDump and OTel.
  Validation must use a packed consumer with a test that kills its own host
  process. It must show that the parent exit code, the synthetic span,
  the dump, and the absence of duplicate spans all agree.

## Validation and demonstration

| Requirement | Packed consumer evidence | Surface |
| --- | --- | --- |
| Distinct invocations, including simultaneous tests, folded/unfolded rows and a fail-then-pass retry | `MSTestSdk_ApplicationOwnedOpenTelemetry_UsesOneCanonicalTestActivity`, packed MSTest SDK and OTel extension, `net10.0` and `net11.0`: compare exported attempts against body-observed IDs, parents, names, retry numbers and expected outcomes; assert overlap from the existing rendezvous | Exported activity payload, nonvisual |
| No fabricated invocation for a skip; no change to canonical counts, ambient parentage or outcomes | Same consumer verifies absence under the skipped span and retains its canonical, fixture, and HttpClient topology assertions | Other report/publishing surfaces unchanged |

The outer acceptance assembly uses MSTest method-level parallelism with
processor-count workers. The fixture runs each TFM in a separate process with
two method-level workers, an application-owned exporter, per-process probes
and loopback HTTP listeners. Attempt identity and export snapshots are matched
within that process. There are no new environment changes or shared paths.

On Windows x64, SDK `12.0.100-alpha.1.26571.102` built the Release shipping
packages with `.\Build.cmd -pack -c Release -bl`. The generated hosts used
`MSTest.Sdk`, `MSTest.TestAdapter`, and `MSTest.TestFramework` `5.0.0-dev`,
with `Microsoft.Testing.Platform` and `Microsoft.Testing.Extensions.OpenTelemetry`
`3.0.0-dev`.

- **Baseline:** The base above plus only the acceptance source changes
  (Git blob `0edab412c58aba46f4ff8c5366243552c0c780b7`) packed and built
  successfully. Discovery selected the `net10.0` and `net11.0` rows. Both
  generated hosts reported eight passes, one skip, and one fail-then-pass
  retry. Both outer cases then failed on `Expected 9 MSTest.TestAttempt
  activities, but found 0.` (outer exit 2). The cached packages matched the
  pack hashes, and the DLLs in `bin\Release\<TFM>` matched their selected
  package assets.
- The first implementation pack stopped at `IDE0007` for the GUID local
  declaration across all adapter targets. Corrected the declaration without
  changing the behavior or assertions; this build attempt is not red-phase
  evidence.
- **Instrumented:** Same base and test blob; `TestMethodInfo.cs` and
  `MSTestInstrumentation.cs` blobs `86a912140d00f66bd6485922838c7664ef15608e`
  and `89db2dcd7c55fbe855ce04c84a77da33cfb8e29e`. The Release repack passed.
  Both cases ran and passed (outer and child exits 0). Each exported nine
  attempts with distinct body-observed IDs, correct names, parents, retry
  numbers and raw outcomes, and intervals covering their bodies' probe
  timestamps. The two rendezvousing tests overlapped. Canonical results,
  fixture context, and custom and HTTP activity parentage remained intact.
  No attempt span was emitted for the skipped test.

The two runs used separate consumer caches and generated outputs. The
`MSTest.TestAdapter.5.0.0-dev.nupkg` SHA-256 changed from
`1865DC42A20BED3829FE1D1B3563DD50AE8624635B5E36841205AB3AFFEC7945` to
`18F843C244276B58BF3B2A5F48FDB92C46C0BC281049F1CC367599C8C54B18CA`.
Both runs verified the cached package hashes and the selected runtime DLLs
against the corresponding pack. The generated consumer used the reflection
layout; the fixture also built but did not execute its source-generated variant.

After packing, the outer runner used the following commands, with a different
results directory and package cache per run (`$project` is
`test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj`):

```powershell
$filter = 'FullyQualifiedName~OpenTelemetryActivityTopologyTests.MSTestSdk_ApplicationOwnedOpenTelemetry_UsesOneCanonicalTestActivity'
& .\.dotnet\dotnet.exe test --project $project -c Release --no-build --filter $filter -p:UsingDotNetTest=true --list-tests -p:TestingPlatformCommandLineArguments= -p:TestRunnerAdditionalArguments= "-bl:$results\discovery.binlog"
& .\.dotnet\dotnet.exe test --project $project -c Release --no-build --filter $filter -p:UsingDotNetTest=true "-p:ArtifactsTestResultsDir=$results" "-bl:$results\test.binlog" --show-test-results all
```

The fixture built the generated project with `dotnet build <asset> -c Release
-p:MSBuildTreatWarningsAsErrors=true -p:TreatWarningsAsErrors=true` and a unique
binlog, then ran each `bin\Release\<TFM>\MSTestOpenTelemetryActivityTopology.exe`
with `--ansi off --progress off`. The local session evidence retains the two
outer TRXs, build logs, binlogs, generated restore manifests, and package hashes.

With OTel disabled, the three existing `TestMethodInfoTests` guards for attempt
identity through lifecycle hooks, the timeout result, and cancellation passed
(three per target, exit 0) using `MSTestAdapter.PlatformServices.UnitTests.exe
--filter-uid <three case UIDs> --report-trx` on `net462`, `net48`, `net10.0`,
`net11.0`, and `net10.0-windows10.0.18362.0`. Abrupt termination and timeout
export behavior were not exercised in the packed OTel regression.

The Windows Release acceptance shard runs this assembly with
`-p:FastAcceptanceTest=true` and a partition selector. Neither of the two test
rows has an opt-in gate in the fixture. The local run is not CI execution
evidence or release-branch validation.
