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

### Spans that start but never end (crash) — investigated, not implemented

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
