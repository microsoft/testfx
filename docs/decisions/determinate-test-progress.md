# Determinate test progress: research and design alternatives

Status: **implementation approved for the standalone MTP/MSTest increment;
SDK aggregation remains a follow-up.** The user approved proceeding with the
recommended direction on 2026-12-09. See
[Implemented contract and deferred SDK direction](#implemented-contract-and-deferred-sdk-direction). It follows [OSC 7501 program status](osc-7501-program-status.md),
which ships root `working`/`idle`/`error` status and explicitly excludes
percentages.

## Problem

While tests run, a terminal (tab, taskbar) could show a real percentage via the
OSC 7501 `progress` key instead of an indeterminate spinner. A percentage is only
useful if it is honest: it must not jump backwards, sit at 100% while work
continues, or be computed from an estimate presented as fact. The design must
work for standalone MTP/MSTest runs and for native SDK `dotnet test`, which
aggregates many modules and owns its own `app=dotnet-test` record.

## Authoritative protocol semantics

From [Program Status Protocol rev 0.4](https://www.superlogical.com/rex/docs/build/program-status):

- `progress` is an integer `0..100`, valid only with `working` or `blocked`.
  Absent means indeterminate; any invalid value is treated as absent.
- Each report replaces the whole record, so `app` must be repeated.
- Child ids (for example `build/test`) exist, but no current producer uses them.
- The spec says nothing about monotonicity and requires no heartbeat.
  Terminals rate-limit external effects, so producers should throttle writes.
- Monotonicity, capping below 100 and throttling are therefore **our** policy
  choices, not protocol requirements.

## What exists today (source inventory)

| Area | Fact | Source |
| --- | --- | --- |
| MTP status writer | `TerminalOutputDevice.WriteProgramStatus` writes `state=…:app=mtp` without a lock; the lock and the final-status guard live in `ProgramStatusHost`. Suppressed for `--progress off`, server mode, and list-tests JSON. Final states: `done` (exit 0), `error`, and `idle` (user cancellation) | `OutputDevice/TerminalOutputDevice.ProgramStatus.cs:35-56`; `Hosts/ProgramStatusHost.cs:32-119` |
| MTP status ownership | Only the outermost process owns program status: not a test host with a controller (default `--report-trx`, CrashDump, HangDump and similar), not a `--retry-failed-tests` child, not a nested orchestrator, not server mode | `Hosts/TestHostBuilder.cs:111-136` |
| MTP progress state | `TestProgressState.TotalTests` is a real total only in discovery mode; during a run it is the completed tally | `OutputDevice/Terminal/TestProgressState.cs` |
| MTP messages | `TestNodeUpdateMessage(SessionUid, TestNode, ParentTestNodeUid?)`; Discovered/InProgress/result states and `TestNodeExecutionCompletedProperty` | `Messages/TestNodeUpdateMessage.cs:14-25` |
| MTP execution lease | Experimental `ExecuteRequestContext.StartTestExecutionAsync` reserves a node (plus parent) and publishes its results on completion | `TestFramework/ExecuteRequestContext.cs` |
| Capabilities | Public `ITestFrameworkCapability`, `ITestPartitioningCapability`; internal `INamedFeatureCapability` | `Capabilities/` |
| MSTest run order | Discovers **all** sources before executing anything | `MSTestAdapter.PlatformServices/Execution/TestExecutionManager.cs:134-170` |
| MSTest filter | Applied **twice**: at discovery (`UnitTestDiscoverer.SendTestCasesAsync` applies the filter and the partition per source before a test is sent), and again per source just before that source runs (`tests.Where(MatchTestFilter)`; `MatchTestFilter` re-evaluates with `WithUpdatedSource`) | `Discovery/UnitTestDiscoverer.cs:139-175`; `Execution/TestExecutionManager.SourceExecution.cs:132` |
| MSTest sharding | Partition applied during discovery; excluded tests go to `_unpartitionedTests` | `TestExecutionManager.cs:86,138,187`; `SourceExecution.cs:48` |
| Data-driven tests | Unfolded at discovery by default; folded with `DuringExecution`/`Fold`, or as a fallback when data cannot be expanded or serialized. A folded unit yields N results, where N is unknown beforehand | `Discovery/AssemblyEnumerator.cs:100-111,230-300`; `Execution/TestMethodRunner.DataRow.cs` |
| Parent completion | `MtpTestResultRecorder` keeps one `Occurrence` per element, with `RemainingResults = N`; the occurrence completes after the last result | `MSTest.TestAdapter/TestingPlatformAdapter/MtpTestResultRecorder.cs` |
| Retry | Relaunches the test host with `--filter-uid` for the failed tests; each attempt is a separate process | `Microsoft.Testing.Extensions.Retry/RetryArgumentsBuilder.cs:143` |
| `dotnet test` IPC | Protocol `1.0.0`–`1.5.0`; presence-aware handshake properties are bytes 0–24 (for example `TestInProgressSupported=22`), and unknown properties are ignored. Messages include Discovered, Results, TestInProgress, SessionEvent, and `ModuleTestsCompleted` (1.5.0) | `ServerMode/DotnetTest/IPC/Constants.cs` |
| Protocol vendoring | The SDK vendors the serializers, so any new message or field needs a coordinated dotnet/sdk change | `ServerMode/DotnetTest/DotnetTestProtocolContract.props` |

Key consequences:

- **Reliable before execution (MSTest, native MTP path):** the count of units
  collected after the discovery loop (`tests.Count`, `TestExecutionManager.cs:157`),
  which is already post-filter and post-partition. The second per-source filter
  at run time is expected to agree with it on the MTP path, but this is a
  claim to prove with a test, not to assume.
- **Unknown before execution:** the number of results a folded data-driven unit
  produces, and the units a non-MSTest framework will run unless it says so.
- **Already implemented:** the semantics "a parent unit is done when its last
  child finishes" (MSTest `Occurrence` on the lease path).

## Progress unit

All alternatives use the same unit: **one selected discovery-time test unit.**
A folded or dynamically expanded test is one unit, and it completes only when
all of its runtime children have finished. This keeps the denominator fixed
once announced, so the percentage is monotonic by construction. Counting
individual results would make the total grow during the run (and the
percentage move backwards). Duration weighting is out of scope because there
is no reliable duration source before the first run.

Shared policy for every determinate option:

- Report `progress` only after the total is known and is greater than zero.
  Zero selected tests, or an unknown total, means progress is absent
  (indeterminate).
- The value is `floor(100 * completed / total)`, clamped to be non-decreasing
  and capped at 99 until the session's final result; then the final state
  (`idle`, or `error` for failures) replaces the record.
- A skipped or not-run unit settles only when the framework emits its explicit
  terminal result batch. Unstarted units are not fabricated as completed; on
  cancellation the producer reports `idle` without progress.
- Writes are throttled (coalesced to changes of at least 1%, at bounded
  frequency) and suppressed wherever OSC status is already suppressed.

## Alternatives

### A. Reuse existing messages only (no new public API)

MTP derives a total only from data that already flows. For example, the
framework publishes `Discovered` nodes for the selected set before execution
(MSTest already has them), or an MSTest-to-MTP channel using existing
internal/assembly-friend types carries the count. If no total is present,
progress stays indeterminate, as it is today.

- **Ownership:** the MTP terminal output device in a standalone run. In
  `dotnet test`, nothing changes; the SDK record stays indeterminate.
- **Compatibility:** no API or protocol change. Old frameworks behave exactly
  as today.
- **Weaknesses:**
  - Publishing `Discovered` nodes during a run changes the message stream that
    every data consumer sees (TRX, retry, and third-party consumers) and
    costs time on large suites.
  - Inferring "this is the planned set" from discovery messages is implicit
    and fragile. There is no signal that discovery is complete or that the
    filter was applied.
  - An internal channel works only for MSTest and is invisible to other
    frameworks.
- **Touchpoints:** `MSTestTestFramework.RunTestsAsync`,
  `TerminalOutputDevice.DataConsumption`, `TestProgressState`.

### B. Presence-aware framework-reported total (standalone MTP)

Add an experimental, presence-aware contract: a framework capability (for
example `ITestProgressTotalCapability`) and a single message, published once
per session before the first result, carrying the expected number of
**selected units** (after discovery, partitioning and filtering). Execution
updates for children reference their parent unit through `ParentTestNodeUid`
or the execution lease, and the unit completes when its lease completes
(`TestNodeExecutionCompletedProperty` or `Occurrence` completion).

- **Ownership:** the framework owns the total (only it knows the filter result
  and fold state); MTP owns counting completed units and emitting OSC.
- **Compatibility:**
  - If the capability is absent, progress is indeterminate.
  - New MTP with an old MSTest shows today's behavior.
  - New MSTest with an old MTP: the message type does not exist, so MSTest
    must check the capability or version before publishing.
  - The API is `[Experimental]`, with the mandatory remark. No `init`
    accessors.
- **MSTest work:** compute the run-wide post-filter count. This requires
  hoisting per-source filtering (or computing a filtered count) before the
  first source executes, then publishing the total once. Folded units are
  already one element each.
- **Retry:** each attempt is a separate process with its own UID-filtered
  total, so each attempt's percentage restarts from zero. An orchestrator
  that wants combined progress must own it (see the unresolved decisions).
- **Hot reload:** recomputed per session. `NotFound` emits no result, so B
  needs an explicit settlement; see B′.

### C. SDK-coordinated multi-module progress

This extends B over the `dotnet test` pipe. It adds a new handshake capability
(proposed as the next free byte, `25`, pending reservation with dotnet/sdk) and a
per-module, per-attempt expected-total message keyed by
`ExecutionId`/`InstanceId`. The SDK aggregates:
`sum(completedUnits) / sum(expectedUnits)` across modules.

- The SDK shows a percentage only once the module roster is sealed **and**
  every module has reported a sealed plan. Until then it stays indeterminate,
  so the percentage never drops when a late module arrives.
- A module whose peer lacks the capability, that never reports, or that
  crashes forces the aggregate to stay or become indeterminate. The
  percentage is never fabricated.
- **Ownership:** the SDK owns `app=dotnet-test`; MTP children still write no
  OSC records.
- **Compatibility:**
  - Absence of byte 25 means unsupported, and old SDKs ignore unknown
    properties.
  - Requires synchronized changes to vendored serializers in dotnet/sdk,
    which ship in a later SDK band.
  - Answers the earlier question about version sync: negotiation belongs in
    the existing presence-aware handshake properties, not a new protocol
    version gate.

### Comparison

| Criterion | A: reuse | B/B′: framework plan (B′ = snapshots) | C: SDK aggregate |
| --- | --- | --- | --- |
| New public API | None | Experimental capability + message | B + IPC property/message |
| Ships independently | Yes (testfx only) | Yes (MTP + MSTest) | Needs dotnet/sdk |
| Accuracy | Fragile/implicit | Exact unit count | Exact once all modules report |
| Monotonic | Only if no late discovery | Yes (fixed denominator) | Yes (gate on all totals) |
| Late expansion | Not modeled | Parent = 1 unit | Same as B |
| Filters/sharding | Implicit | Explicit after filter | Per module |
| Other frameworks | MSTest only | Opt-in | Opt-in |
| `dotnet test` | Indeterminate | Indeterminate | Determinate |
| Legacy behavior | Unchanged | Indeterminate | Indeterminate |

## Multi-model critique synthesis

The primary analysis was done on Claude Opus with source inspection. An
independent critique was produced by a second model (gpt-6.1-sol), which saw
the same source inventory but did not check the sources itself.

**Agreements:**

- Count one selected unit, with a folded parent settling after its children.
- Leave estimates and unknown totals indeterminate.
- Reject A as a general design.
- Phase standalone work first, then the SDK.
- On cancellation, report `idle`; never a synthetic 100.
- In the SDK, a legacy module keeps the aggregate indeterminate.

**Disagreements and resolutions:**

1. **Total-only versus completed/total snapshots.** The original B had the
   framework report only a total, with MTP reconstructing completion from
   result messages. The critique pointed out a numerator/denominator mismatch:
   MTP (and the SDK) would count results while the denominator counts parent
   units. Missing results (hot reload `NotFound`, fail-fast, not-run) would also
   never settle a unit. **Resolved in favor of the critique:** the framework
   publishes cumulative `completedUnits/totalUnits` snapshots (variant B′
   below). MTP and the SDK only present them or sum them.
2. **"Reliable before execution."** The source inventory claimed MSTest's
   discover-all-first behavior gives a reliable total. The critique correctly
   noted that filtering happens per source, just before execution
   (`SourceExecution.cs`). A total is exact only once the plan is **sealed**,
   after partitioning *and* filtering. MSTest must compute the run-wide
   filtered plan before the first source executes.
3. **Hot reload / not-run units.** The original draft said they "count as
   completed". The critique required an explicit disposition, because no
   result message is emitted. **Adopted:** the framework settles them in its
   snapshot rather than fabricating results.
4. **Retry.** The original draft accepted a per-attempt reset. The critique
   argues that resetting the command-wide percentage is misleading and
   suggests indeterminate later attempts, unless the retry orchestrator owns
   logical-unit settlement across processes. **Left open** (see the
   unresolved decisions).
5. **Byte 25.** This is only a proposal; it must be reserved through
   coordinated protocol work with dotnet/sdk.
6. **SDK gating.** The original gate required every *started* module to report.
   The critique requires a **sealed module roster** as well. **Adopted:**
   otherwise, modules that launch late can lower the percentage.

### B′. Framework-owned cumulative snapshots (refined B, recommended)

The framework, which owns the sealed plan, publishes an experimental,
presence-aware message carrying `{ completedUnits, totalUnits, isSealed }`.
It is published when the plan is sealed and again after each unit settles.
MTP throttles these snapshots and maps them to the OSC `progress` value; it
does not reconstruct completion from result messages.

- **MSTest touchpoints:**
  - `TestExecutionManager` computes the filtered run-wide plan before the first
    source executes.
  - The `MtpTestResultRecorder` `Occurrence` completion settles units.
  - Not-run, `NotFound`, and fail-fast skips settle explicitly.
- **SDK (option C):** transports the snapshots per module, session, and attempt
  (keeping the integers, never rounded percentages). It sums the integers only
  when every module in a sealed roster reports a sealed plan.

## Recommendation

Implement **B′ standalone first** (experimental MSTest + MTP). This increment
includes a private test-host-controller relay, enabled only when the parent
advertises support to its child. Without that signal, the child sends no new
IPC message and progress remains indeterminate. This is needed because the
outermost process owns OSC status; common controller-hosted runs such as
`--report-trx` otherwise cannot report the child's framework progress. The
relay is part of the same MTP controller/child package version and is not the
dotnet-test SDK protocol.

The coordinated dotnet/sdk IPC forwarding and aggregation (C) remain a separate
follow-up. Do not claim `dotnet test` progress until C ships. Reject A as the
shipping design, because it encodes "planned set" implicitly in the message
stream. Its only reusable piece is MSTest computing the run-wide post-filter
count, which B′ needs anyway.

Assumptions:

- The framework is the only reliable owner of the selected-unit total.
- Users prefer an honest indeterminate state over an estimate.
- Folded units are rare enough that per-unit (not per-result) granularity is
  acceptable.

## Implementation decision (2026-12-09)

The user approved implementing the first increment. Confirmed scope:

- Add an experimental, optional `TestProgressMessage` carrying cumulative
  `CompletedUnits`, `TotalUnits`, and `IsPlanSealed`. MSTest is the first
  producer; absence means indeterminate progress.
- MSTest seals its selected plan after source discovery and partitioning, then
  settles one logical `UnitTestElement` after its complete result batch. Folded
  rows and in-process retries remain one unit.
- MTP reports exact OSC 7501 progress only for a sealed, positive denominator:
  `min(99, floor(100 * completed / total))`. Progress never decreases, is
  throttled to changed percentages, and is suppressed after the final state.
  Empty selection, cancellation, fail-fast, and unstarted work never become a
  fabricated 100%.
- For controller-hosted runs, the outer controller advertises progress relay
  support through a per-child environment marker only when it owns reportable
  OSC status. The child uses the existing private controller pipe to forward
  snapshots. If the marker is absent (old peer, disabled/redirected terminal,
  or server mode), it sends no new request and existing behavior remains.
- Retry orchestration and dotnet-test SDK aggregation are out of scope.

The simpler no-bridge increment would support only an outermost standalone
process and leave the default `--report-trx` acceptance path indeterminate.
The controller bridge is selected because it retains the same OSC owner and
adds an explicit absent-handshake fallback without changing the public
dotnet-test protocol. The affected consumer journey is: packed MSTest consumer
discovers a filtered plan → MSTest emits cumulative snapshots → MTP terminal
consumer writes standalone OSC or forwards through the controller pipe →
controller writes OSC → final `done`/`error`/`idle` replaces progress.

## Implemented contract and deferred SDK direction

**User's preferred direction:** "I like the idea of a progress message emited
or not byt the framework. For dotnet test, we can capture and reroute it so we
can aggregate or something else." The user later approved the standalone-first
implementation; SDK handling remains open.

The selected shape is an **optional, experimental cumulative snapshot** on the
existing message bus. There is no capability and no new service: emitting the
message *is* the opt-in, and its absence means indeterminate progress. The
standalone increment consumes it in MTP; a controller-hosted child relays it
through the controller's private pipe so the process that owns OSC can report
it. Native `dotnet test` protocol forwarding and SDK handling are a separate,
unimplemented follow-up; possible SDK behaviors are listed below.

Retry behavior remains open and is not implemented.

### Message type (MTP, experimental public API)

```csharp
[Experimental("TPEXP")]
public sealed class TestProgressMessage(SessionUid sessionUid, long completedUnits, long totalUnits, bool isPlanSealed)
    : DataWithSessionUid(...)
{
    public long CompletedUnits { get; } = completedUnits;
    public long TotalUnits { get; } = totalUnits;
    public bool IsPlanSealed { get; } = isPlanSealed;
}
```

- It derives from `DataWithSessionUid` (`Messages/DataWithSessionUid.cs:11`),
  like `TestNodeUpdateMessage`, so it flows through the existing bus.
  The XML docs carry the mandatory experimental remark. Properties are
  get-only; there are no `init` accessors.
- **Contract:**
  - A producer publishes cumulative snapshots. `0 <= CompletedUnits <= TotalUnits`.
    Completed units never decrease within the session.
  - Once `IsPlanSealed` is true, `TotalUnits` never changes for that session.
  - A unit is one selected scheduled test. A folded or dynamically expanded
    parent counts as one unit, settled after its last child. Skipped, not-run
    and `NotFound` units settle only when the framework reports their terminal
    result batch; unstarted units are not settled.
  - A snapshot with `IsPlanSealed=false` never produces a percentage. A sealed
    total is immutable for that session; consumers ignore conflicting session or
    total snapshots rather than silently changing the denominator.
- Integers, not percentages, so that aggregation stays exact.
- A framework declares the type in `DataTypesProduced`. Consumers that don't
  list it in `DataTypesConsumed` never see it, so old extensions are
  unaffected.

### MSTest emission points

| Point | Action | Source |
| --- | --- | --- |
| `MSTestTestFramework.DataTypesProduced` | Add `TestProgressMessage` | `MSTestTestFramework.cs:90-94` |
| After the discovery loop, before the first source executes | Publish `(0, tests.Count, sealed: true)`; discovery applies filter and partition on this path. If the total is 0, publish an explicit `(0, 0, sealed: true)` so consumers can tell a genuinely empty selection from a producer that never reported (changed by the native forwarding increment below; standalone `ProgramStatusHost` still ignores total 0 and shows no numeric OSC progress). | `TestExecutionManager.cs:134-170`, `UnitTestDiscoverer.cs:139-175` |
| Unit settlement | Settle once per `UnitTestElement` after its complete result batch, including skipped dependents, **not** per result in `MtpTestResultRecorder`. The recorder's `Occurrence` exists only when `SupportsExecutionActivityLease` is true (not under .NET Framework AppDomains), so counting per result there would over-count folded rows and in-process retries. | `TestExecutionManager.Runner.cs:11-35,111`; `TestExecutionManager.DependencyGraphExecution.cs:46-75`; `MtpTestResultRecorder.cs:109` |
| Not-run / `NotFound` (hot reload) | Such units settle only when the execution path reports a result batch through `SendTestResultsAsync`; unstarted units are not fabricated as completed. | `MtpTestResultRecorder.cs:166-199` |
| Cancellation, fail-fast, `--maximum-failed-tests` | Do **not** settle unstarted units. Progress simply stops and the host emits the final `idle`/`error`; a jump to 99% would be dishonest | `TestExecutionManager.Runner.cs:75-79` |
| Throttle | Publish the initial sealed snapshot and subsequent snapshots only when the integer percentage changes; final completion remains represented by the host's final status. | `TestExecutionManager.Runner.cs:35-65` |

MSTest publishes progress only when this experimental API is available at
compile time. A host whose output device does not consume the message remains
indeterminate; the absence of a progress producer does not affect test results.

### MTP consumption (standalone OSC)

- `TerminalOutputDevice` adds `TestProgressMessage` to `DataTypesConsumed`.
  Standalone writes are routed through `ProgramStatusHost.ReportProgress`, so a
  late update cannot overwrite the final `done`/`error`/`idle` record. It emits
  `:progress=<n>` in the `working` record when:
  - The latest snapshot is sealed and `TotalUnits > 0`.
  - The OSC status is not already suppressed (`--progress off`, server mode,
    list-tests JSON).
  - The terminal status path is enabled and owns status output.
- For controller-hosted runs, the controller sets a per-child relay marker only
  when it owns reportable OSC status. The child registers the private request
  serializer only when that marker is present, and forwards snapshots on the
  existing controller pipe. Old or unsupported peers do not receive the new
  request. The controller routes received snapshots through the same status
  reporter and final-state guard.
- `n = min(99, floor(100 * completed / total))`, clamped to be non-decreasing.
  A write happens only when `n` changes. The final state replaces progress
  without a `progress` key; cancellation reports `idle`.

### Deferred: native `dotnet test` IPC forwarding (option C)

> The MTP/MSTest half of this forwarding was implemented later; see
> [Native `dotnet test` forwarding (MTP half)](#native-dotnet-test-forwarding-mtp-half).
> The text below is the original deferral record.

- No native `dotnet test` protocol changes are included in this increment. A
  future coordinated SDK/MTP change could add `TestProgressMessage` to
  `DotnetTestDataConsumer.DataTypesConsumed`, following the
  `TestCoverageMessage` precedent (`DotnetTestDataConsumer.cs:31-37`).
- **Throttle before sending:** `DotnetTestConnection.SendMessageAsync` awaits a
  pipe reply per message (`DotnetTestConnection.Messaging.cs:35-75`), and the
  bus consumer queue is unbounded (`AsyncConsumerDataProcessor.net.cs:19-74`).
  Coalesce in the producer and again before the IPC send, always flushing
  sealed-state transitions.
- **Handshake:** a new presence-aware property (number to be reserved with
  dotnet/sdk; 25 is the next free byte). MTP sends it only to an SDK that
  advertised support; an older SDK never receives the message.
- **New IPC request:**
  `TestProgressSnapshot(string? ExecutionId, string? InstanceId, long CompletedUnits, long TotalUnits, bool IsPlanSealed)`.
  It is keyed like `TestInProgressMessages`
  (`IPC/Models/TestInProgressMessages.cs:8`) and serialized in the vendored
  serializer set (`DotnetTestProtocolContract.props`), so it needs a matching
  dotnet/sdk change.
- **SDK handling is open.** The user said "aggregate or something else". Once
  the SDK receives per-module snapshots, it could:
  1. **Aggregate:** report
     `progress = floor(100 * Σcompleted / Σtotal)` on `app=dotnet-test`, only
     when the module roster is sealed and every module has a sealed snapshot.
     Any legacy module, missing snapshot or crash keeps it indeterminate.
  2. **Module-weighted:** report the fraction of finished modules, refined by
     the in-flight modules' snapshots. This works with a partial roster, but
     treats modules of different sizes as equal.
  3. **Per-module child records:** report `dotnet-test/<module>` records with
     each module's own percentage, and keep the root indeterminate. This needs
     no roster sealing; it depends on terminal support for child ids.
  4. **Terminal output only:** show `completed/total` per module in the SDK's
     live progress lines, without OSC `progress`.
  5. **Ignore:** keep today's behavior while still negotiating the handshake,
     which reserves the transport for later.

  These options can be combined (for example 1 and 3). The choice belongs to
  the SDK change and does not affect the MTP or MSTest contract.

  Review ranking (two independent reviewers agreed on the direction): 4 and 1
  first, then 3, then 5; 2 is the weakest. Reasons: option 2 weights a 5-test
  module like a 5,000-test one and can regress with a partial roster. Option 1
  is blind for much of a large run, because `--max-parallel-test-modules` and
  build pipelining delay module launches, and a roster is only sealed when
  shard counts (`InstanceId`s per `ExecutionId`) and attempts
  (`AttemptNumber > 1`) are also accounted for. Each module must report a
  snapshot, including `(0, 0, sealed)` for a known-empty plan; missing never
  counts as zero. Option 3 has no producer using child ids today.

## Deferred decisions

1. **Retry progress (open):** possible approaches are:
   - Each attempt shows its own percentage, which resets.
   - The first attempt is determinate and later attempts are indeterminate.
   - The retry orchestrator owns cross-process settlement, giving one
     combined percentage.
2. **SDK handling of forwarded snapshots:** choose among the options listed
   in the IPC section.
3. **Fail-fast and `--maximum-failed-tests`:** unstarted units are not settled;
   the run ends with its normal final status, without fabricated completion.
4. **SDK roster:** whether to show a percentage before modules that have not
   yet launched report (requires knowing the module count and shard counts up
   front), and whether to publish per-module child records
   (`dotnet-test/<module>`).

## Is "test discovered" a good assumption? (four-framework survey)

Source reading only, no measurements (xunit/xunit @2236895,
nunit3-vs-adapter plus VSTestBridge, thomhurst/TUnit @62b7033c, this repo for
MSTest). Verdict: **true at the test-case/node level once discovery and the
final filter have finished, but never exposed to MTP today, and with
framework-specific exceptions. "Plan sealed by the framework" is the sound
foundation, not "discovered messages seen".**

| Framework | Total known before first test? | Exceptions that matter |
| --- | --- | --- |
| MSTest | Yes: `tests.Count` after the discovery loop, post-filter and post-partition | Folded/dynamic data rows (one parent unit); in-process retry; hot-reload `NotFound`; cancel/fail-fast leave units unstarted |
| xUnit v3 | Yes: `DiscoveryComplete.TestCasesToRun`, but the MTP adapter drops it | Delay-enumerated theories (1 case, N tests, one Uid); explicit tests that become dropped `ITestNotRun`; `--stop-on-fail`/cancel |
| NUnit | Per assembly only (`Explore` count); the adapter publishes none | The adapter can widen the filter after exploring (`AssemblySelectLimit`, explicit-test rewriting, `[DependsOn]`), so the explored count can be smaller than the executed set; Finish events can occur without Start; after cancel the adapter exits |
| TUnit | Yes: discovery materializes and filters the full list (with `[DependsOn]` pull-ins) before execution | `DeferEnumeration` placeholders; runtime `AddDynamicTest`/`CreateTestVariant` grow the total mid-run; discovery runs user data-source code (5-minute timeout) |

Consequences for the design:

- `IsPlanSealed` is essential: only a framework can say when no unit can still
  be added. NUnit and TUnit must stay unsealed (indeterminate) when they cannot
  prove it.
- Completion is keyed to a terminal outcome per unit, never to a Start event.
- The unit is framework-defined (MSTest `UnitTestElement`, xUnit test case,
  NUnit leaf, TUnit node), which is why the message carries integers.
- MTP cannot infer the total from Discovered/InProgress/result messages in any
  of the four, so alternative A stays rejected.
- Only MSTest is implementable in this repository; the others are evidence
  for the contract, not work items.

## Second multi-model review (gpt-6.2-sol, gemini-4-neon)

Both reviewers returned **agree-with-changes**. They agreed with B′ (a
framework-emitted cumulative snapshot) over MTP inference, a capability plus
service, or a per-framework callback. Changes adopted into this record:

1. Seal the **execution plan**, not a discovery count; the discovery-time
   count is exact for MSTest on the MTP path (discovery applies filter and
   partition), which supersedes the earlier "hoist the filter" plan.
2. Settle per `UnitTestElement` at the result-batch boundary in
   `TestExecutionManager`, not via `Occurrence` (not available under .NET
   Framework AppDomains).
3. Do not fabricate settlement for unstarted units on cancel or fail-fast.
4. Route writes through `ProgramStatusHost`; account for controller-hosted
   and retry-child processes, which do not own program status.
5. Throttle before the bus and before IPC.
6. SDK: terminal `completed/total` and a sealed-roster aggregate before child
   records; drop module weighting.
7. Corrected claims: the CLI switch is `--progress off`; success is `done`;
   `WriteProgramStatus` itself takes no lock.

Disagreements and how they were weighed:

- **Retry default.** One reviewer proposed keeping orchestrated retry runs
  indeterminate from attempt 1; the other proposed determinate on attempt 1
  and indeterminate afterwards. In practice a retry child never owns status
  today, so both collapse to "indeterminate" until the orchestrator owns
  progress. The choice stays open and is not decided here.
- **Cut scope.** One reviewer would cut the SDK IPC work until standalone is
  validated; the other kept it as the second step. This record keeps the
  standalone-first order and treats the IPC as a coordinated follow-up.
- **Where to emit.** Both preferred the message bus; one noted a private
  MSTest callback is the smallest internal seam. The bus is kept because
  other frameworks and the SDK forwarder consume it.

## Implemented first increment

The implementation adds:

1. Experimental `TestProgressMessage` with validated cumulative unit counts.
2. MSTest emission from `TestExecutionManager`: the filtered/partitioned plan is
   sealed after discovery, and each `UnitTestElement` settles after its full
   result batch; snapshots are sent only when the integer percentage changes.
3. MTP standalone OSC reporting with a monotonic 0–99% range and final-state
   protection.
4. A controller-private relay, enabled only when the parent owns reportable OSC
   output, plus packed-consumer acceptance coverage for standalone,
   controller-hosted, failing, and empty-selection behavior.

Left out: retry aggregation across processes, native `dotnet test` protocol
forwarding and SDK aggregation, child records, and module weighting.

## Validation matrix

Use real packed MTP/MSTest packages (`.\build.cmd -pack -c Release -bl`) and
acceptance tests that capture raw OSC output with forced ANSI. The focused
acceptance test source asserts:

| Scenario | Expected |
| --- | --- |
| Standalone one-test passing/failing run | Initial 0%, final capped at 99%, then exact `done`/`error` without progress |
| Default controller-hosted (`--report-trx`) run | Child relays snapshots to the process owning OSC |
| Two selected units, one pass and one fail | Exact `0%`, `50%`, `99%`, then final `error`; TRX associates both distinct test names with their respective outcomes |
| Empty selection | Existing zero-test exit and no numeric progress |
| Disabled/redirected status path | No OSC record |

The other scenarios in the earlier design matrix remain validation targets, not
claims of coverage. Record exact package provenance and execution evidence below.

## Validation

**Original validation source state (before PR preparation):** uncommitted
worktree based on `4aeb01ee92e5931ebf4c4925b71197b662c508da`.

**Builds and focused tests:**

| Command | Result |
| --- | --- |
| `.\.dotnet\dotnet.exe build src\MTP\Microsoft.Testing.Platform\Microsoft.Testing.Platform.csproj -c Release --no-restore -v:minimal` | Exit 0 for `net10.0`, `net11.0`, and `netstandard2.0`; 0 warnings, 0 errors. |
| `.\.dotnet\dotnet.exe build src\MSTest\MSTestAdapter.PlatformServices\MSTestAdapter.PlatformServices.csproj -c Release -f <tfm> --no-restore -v:minimal`, with `<tfm>` set to `net10.0`, `net11.0`, `net462`, and `net10.0-windows10.0.18362.0` | Each explicit target exited 0; 0 warnings, 0 errors. The all-target build also attempted `uap10.0.16299` and failed because desktop MSBuild is required. |
| `.\.dotnet\dotnet.exe build src\MSTest\MSTest.TestAdapter\MSTest.TestAdapter.csproj -c Release -f <tfm> --no-restore -v:minimal`, with `<tfm>` set to `net10.0`, `net11.0`, and `net462` | Each explicit target exited 0; 0 warnings, 0 errors. |
| `.\.dotnet\dotnet.exe build test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj -c Release -f net12.0 --no-restore -v:minimal` | Exit 0; acceptance project compiled against source product builds targeting `net11.0`; 0 warnings, 0 errors. This verifies compilation only, not the packed consumer. |
| `.\.dotnet\dotnet.exe run --project test\UnitTests\Microsoft.Testing.Platform.UnitTests -f net10.0 -c Release -- --filter "FullyQualifiedName~ProgramStatusHostTests"` | Exit 0; 18 selected, 18 passed, 0 failed, 0 skipped. |
| `.\.dotnet\dotnet.exe run --project test\UnitTests\Microsoft.Testing.Platform.UnitTests -f net10.0 --no-build -c Release -- --filter "FullyQualifiedName~ReportProgress_RequiresASealedPlanAndRemainsMonotonicBelowCompletion"` | Exit 0; 1 selected, 1 passed. |

`git diff --check HEAD` passed, and the final encoding audit confirmed every
changed C# file is UTF-8 with BOM.

**Regression sensitivity:** the same focused MTP mapping test passed above.
In an isolated worktree based on the same base commit, the current changes and
tests were retained, then `ProgramStatusHost.ReportProgress` was changed to a
no-op. Running
`.\.dotnet\dotnet.exe run --project <comparison>\test\UnitTests\Microsoft.Testing.Platform.UnitTests -f net10.0 --no-restore -c Release -- --filter "FullyQualifiedName~ReportProgress_RequiresASealedPlanAndRemainsMonotonicBelowCompletion"`
compiled and executed one test, which failed at the intended equality assertion:
expected `working\nworking:progress=0\nworking:progress=50\nworking:progress=99\ndone`,
actual `working\ndone` (exit 2). This is a behavior-removal check for the MTP
status mapping, not proof of the MSTest producer or packaged-consumer path.

**Hot Reload review follow-up:** the first code-review round found that each
Hot Reload cycle emits an intermediate `working` status while the status host
retained the prior cycle's session, denominator, and monotonic percentage.
`ProgramStatusHost.ReportIntermediateStatus("working")` now resets that
per-cycle progress state. `ProgramStatusHostTests.ReportProgress_RestartsForEachHotReloadSession`
uses the same session UID in both cycles and asserts the exact sequence through
fresh 0% and 50% updates.

The same selector was run in a task-owned comparison worktree based on
`4aeb01ee92e5931ebf4c4925b71197b662c508da`, with the feature and regression
test retained. The counterfactual removed only the new reset block from
`ProgramStatusHost.cs` (mutated file SHA-256
`C7D5945B3E4F1B1B0A1808945FF46EFD51714735A7141A211ADAE2DAB60A74B1`;
fixed file SHA-256
`E8C99F82F3A37207813932C67053FC62AC5172A78805D249A16110CB1D3B9B7E`).

- Fixed code before mutation: from the comparison worktree, `.\.dotnet\dotnet.exe clean test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -c Debug -p:TargetFramework=net10.0 -v:quiet` exited 0, then `.\.dotnet\dotnet.exe test test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -f net10.0 -c Debug --no-restore --filter "FullyQualifiedName~ProgramStatusHostTests.ReportProgress_RestartsForEachHotReloadSession" -bl:artifacts\tmp\progress-counterfactual-green-rawstring.binlog` — exit 0; 1 selected, 1 passed, 0 failed, 0 skipped.
- Reset removed: `.\.dotnet\dotnet.exe test test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -f net10.0 -c Debug --no-restore --filter "FullyQualifiedName~ProgramStatusHostTests.ReportProgress_RestartsForEachHotReloadSession" -bl:artifacts\tmp\progress-counterfactual-red-rawstring.binlog` — exit 2; 1 selected, 1 failed at the exact output equality assertion. Expected fresh `working:progress=0` and `working:progress=50`; actual output ended after the second `working`, then `done`.
- Fixed code restored: the clean command above exited 0, then `.\.dotnet\dotnet.exe test test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -f net10.0 -c Debug --no-restore --filter "FullyQualifiedName~ProgramStatusHostTests.ReportProgress_RestartsForEachHotReloadSession" -bl:artifacts\tmp\progress-counterfactual-green-after-rawstring.binlog` — exit 0; 1 selected, 1 passed, 0 failed, 0 skipped. The assertion uses a raw string and normalizes line endings on both operands.

After the fix, `.\.dotnet\dotnet.exe test test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -c Debug --no-restore --filter "FullyQualifiedName~ProgramStatusHostTests"` passed on all three Windows targets: 19/19 each on `net10.0`, `net11.0`, and `net462` (runtime `net481`), for 57/57 total.

**Acceptance-test parallel-safety preflight:** `Program.cs` enables method-level parallelism with `Workers = 0` (one worker per logical processor). `ProgramStatusTests` shares one fixture-generated executable, but fixture setup/build completes before its methods run and fixture disposal follows them; methods read that executable and write TRX only under per-invocation GUID results directories. `TestHost.ExecuteAsync` builds a fresh environment-variable dictionary per invocation and uses a shared semaphore only to bound concurrent launches. No conflicting mutation of the shared asset or result path was found, so no `[DoNotParallelize]` or resource lock is needed.

A second independent code-review pass found no additional high-confidence actionable defect. Shipping-package acceptance and actual terminal rendering remain unverified as described below.

**Packed-consumer validation remains blocked.** The required
`.\build.cmd -pack -c Release -bl` did not produce the Release Shipping package
set: the Visual Studio 18.12/Universal workload was unavailable, and the
`dotnet` MSBuild fallback failed on UWP projects requiring desktop MSBuild.
Separate direct `dotnet pack` attempts also failed: `-f` was forwarded as an
unsupported switch, while overriding `TargetFrameworks` to `net11.0` left the
source-generator project's assets without that target. No current package
hashes or consumer-resolved package paths are therefore available. The new
`ProgramStatus_Progress_ReportsCumulativeSelectedUnits` case and the other
MSTest acceptance cases were compiled but **not executed** against packed
Shipping packages. The prior source-built terminal-canvas run passed its
18/18 unit tests, but its rendered-text reader did not expose raw OSC control
records; direct terminal rendering remains unverified.

The acceptance tests consume packed Shipping packages; the outer project build,
unit tests, and behavior-removal check do not substitute for that evidence.

## PR preparation on main

The original parent, [#12701](https://github.com/microsoft/testfx/pull/12701),
was merged and its branch deleted. The user selected `main` for this follow-up.
The four progress commits were rebased onto
`519cd259d4cf74d930f9912896a754e089625aba`. The only manual conflict resolution
kept both imports in `ProgramStatusHost.cs`: the progress-message namespace and
the helper namespace required by main's shared non-fatal exception filter.
`git range-diff` confirmed no other change to the progress patches.

The tested implementation revision is
`efca255588844ee15994296e58a6e126138710ac`. Main pins SDK
`12.0.100-alpha.1.26571.102`. The first test launch failed before executing
tests because that SDK was not yet installed (exit `-2147450725`).
Repository bootstrap then installed the pinned SDK and rebuilt the focused
project:

```powershell
.\eng\build.ps1 -restore -build -projects test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -msbuildEngine dotnet -c Debug -bl
```

Result: exit 0, zero warnings and errors. The focused selector was rerun with
TRX output:

```powershell
.\.dotnet\dotnet.exe test test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -c Debug --no-restore --filter "FullyQualifiedName~ProgramStatusHostTests" --report-trx --results-directory Q:\src\copilot-worktrees\testfx\dev-amauryleve-animated-journey\artifacts\tmp\progress-pr-main-results "-bl:artifacts\tmp\progress-pr-main-unit.binlog"
```

Result: exit 0; 57 executed, 57 passed, 0 failed, 0 skipped: 19 each on
`net10.0`, `net11.0`, and `net462` (runtime `net481`). The merged TRX counters
independently report the same totals. Local artifacts are
`artifacts\tmp\progress-pr-main-bootstrap.log`,
`artifacts\tmp\progress-pr-main-unit.binlog`, and
`artifacts\tmp\progress-pr-main-results\merged\merged-7fe5526e47d1c240461bb41257ce8668.trx`;
these files are not publicly attached.

The earlier paired counterfactuals were not repeated after this rebase; their
source-state provenance remains recorded above. The new run revalidates the
correct implementation, not a new red/green pair or the MSTest producer.
Shipping-package acceptance and actual rendered-terminal progress remain
unverified. `git diff --check` passed, and all 19 changed C# files retain their
UTF-8 BOM.

## PR review follow-up

Review of `2491fb53e86d1757a1ce152f564fb822b2124567` identified an in-flight
progress request using the run cancellation token on the primary controller
connection. Canceling a named-pipe exchange intentionally invalidates that
connection, so the subsequent completion request can lose exit information and
artifact metadata. The correction checks cancellation before starting and does
not pass a cancelable token to the started request. `NamedPipeClient` marks its
shared connection unusable after any canceled request/reply, including a local
timeout, so catching that timeout cannot preserve later completion, results, or
artifact traffic. Consequently, a started progress request has no cancellation
deadline: it waits for the reply or a real transport failure. This can delay
later messages if the peer stalls; bounding that wait safely requires a
protocol/lifecycle change such as an independently framed connection, not
canceling this shared exchange. The regression cancels the run from the mocked
transport callback before its reply returns, and verifies the request remains
uncanceled and succeeds.

The regression uses an isolated child, the real controlled-host builder and
private progress serializer, and a controller peer that withholds the progress
reply until the framework observes cooperative cancellation. Completion must
still preserve both exit codes and the session, path, display name, description,
and kind of a retained artifact. These are transport assertions, not a claim
that a packaged TRX reporter or rendered terminal was exercised.

The native MSTest harness also now checks sealed `0/2`, `1/2`, `2/2` snapshots
for one passing and one failing selected test, and no progress for an empty
selection. Its nine focused tests passed on `net10.0` before the relay change.
The stale produced-types assertion responsible for the Bazel adapter-test
failure now includes `TestProgressMessage`. The Markdown fragment reported by
CI is corrected. The existing acceptance case is named `WithAndWithoutTrx`;
`--report-trx` alone is not treated as proof of the process role or relay path.

### Review validation

The tested source state is `2491fb53e86d1757a1ce152f564fb822b2124567` plus
the correction and test-support patch
`artifacts\tmp\progress-pr-review-source.patch`, SHA256
`0E931399979236F75138F8C6E2610B94DBDD7081593C5880EEB362220B8B49A2`.
That patch contains the relay, the MTP test project and harness, and the native
MSTest tests. The acceptance-test rename and this documentation are outside
that behavioral patch. Runs used the pinned SDK above, Debug, Windows x64.

The following commands ran from the feature worktree. `$workspace` denotes its
absolute path; the result directories and binlogs are retained local artifacts,
not public attachments.

```powershell
.\.dotnet\dotnet.exe test test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -c Debug --no-restore --filter "FullyQualifiedName~TestApplicationCreationTests|FullyQualifiedName~ProgramStatusHostTests" --report-trx --results-directory "$workspace\artifacts\tmp\progress-pr-review-mtp-results" "-bl:artifacts\tmp\progress-pr-review-mtp.binlog"
.\.dotnet\dotnet.exe test test\UnitTests\MSTestAdapter.UnitTests\MSTestAdapter.UnitTests.csproj -c Debug -f net10.0 --no-restore --report-trx --results-directory "$workspace\artifacts\tmp\progress-pr-review-adapter-full-results" "-bl:artifacts\tmp\progress-pr-review-adapter-full.binlog"
.\.dotnet\dotnet.exe test test\UnitTests\MSTestAdapter.UnitTests\MSTestAdapter.UnitTests.csproj -c Debug -f net462 --no-restore --treenode-filter "/*/*/MSTestTestFrameworkContinuationTests/*" --report-trx --results-directory "$workspace\artifacts\tmp\progress-pr-review-adapter-legacy-results" "-bl:artifacts\tmp\progress-pr-review-adapter-legacy.binlog"
```

All exited 0 with no failures or skips: MTP 155/155 (52 each on `net10.0` and
`net11.0`, 51 on `net462` running on `net481`); the complete adapter suite
212/212 on `net10.0`; native MSTest producer/lifecycle tests 9/9 on `net462`.
The nine native tests also passed on `net10.0` before the complete-suite run.
The cancellation test additionally passed with process-scoped `TF_BUILD=True`,
restored afterward:

```powershell
.\.dotnet\dotnet.exe test test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -c Debug -f net10.0 --no-build --filter "FullyQualifiedName~BuildAsync_ControlledProgressCancellationPreservesCompletion" --report-trx --results-directory "$workspace\artifacts\tmp\progress-pr-review-ci-env-results" "-bl:artifacts\tmp\progress-pr-review-ci-env.binlog"
```

Result: exit 0, 1 executed and passed, no skips. This last invocation reused
the already-built correct binaries to vary the CI environment only.

### PR #12890 started-request timeout review (2026-12-10)

`NamedPipeClient.RequestReplyAsync` catches any `OperationCanceledException`,
sets `_requestCancelled`, and rethrows. A timeout caught by
`SendTestProgressAsync` would therefore leave the shared connection unusable;
the timeout was removed rather than caught. The started-request regression
cancels the run inside the mock's transport callback and asserts the request
uses `CancellationToken.None` and succeeds. A temporary timeout-token
counterfactual executed the same test and failed at that assertion (exit 2);
the restored implementation passed it (1/1). This counterfactual used the
task-owned PR worktree rather than a separate comparison worktree.

On review diff atop PR head `d5dca222855263dd9e78ed0c2ad77bb0f9b83eaa`, the
focused unit-project build succeeded with three IDE0005 warnings. The final `net10.0`
rebuild succeeded with one IDE0005 warning; the regression and the existing
`SendTestProgressAsync_TransportFailureIsNotSwallowed` test each passed 1/1.
The existing real named-pipe
`BuildAsync_ControlledProgressCancellationPreservesCompletion` test passed 1/1.
The red-phase temporary mutation restored a 30-second CTS token; its build
succeeded and the same regression failed on the `CancellationToken.None`
assertion (1 failed, exit 2). That targeted counterfactual ran in the task
worktree, not a separate comparison worktree.

```powershell
.\eng\build.ps1 -restore -build -projects test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -warnAsError $false -binaryLog -installWindowsSdk
.\.dotnet\dotnet.exe build test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -f net10.0 -c Debug --no-restore -p:TreatWarningsAsErrors=false -bl:artifacts\pr12890-progress-review\counterfactual.binlog
.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Platform.UnitTests\Debug\net10.0\Microsoft.Testing.Platform.UnitTests.dll --filter-uid 120d6935-a46f-8977-a7de-f03506459f26 --show-test-results all
.\.dotnet\dotnet.exe build test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -f net10.0 -c Debug --no-restore -p:TreatWarningsAsErrors=false -bl:artifacts\pr12890-progress-review\final-build.binlog
.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Platform.UnitTests\Debug\net10.0\Microsoft.Testing.Platform.UnitTests.dll --filter-uid 120d6935-a46f-8977-a7de-f03506459f26 --show-test-results all
.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Platform.UnitTests\Debug\net10.0\Microsoft.Testing.Platform.UnitTests.dll --filter-uid 10e4c6c1-1089-80b4-a68d-a696cbad3093 --show-test-results all
.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Platform.UnitTests\Debug\net10.0\Microsoft.Testing.Platform.UnitTests.dll --filter-uid 15e1d672-dbfb-8e0f-93cb-8cb81ed4a5fa --show-test-results all --timeout 3m
```

### Folded-result progress regression coverage

PR review added `RunPublishesOneProgressIncrementForFoldedResults` and a folded
two-row fixture alongside one ordinary selected test. The test asserts the
sealed `0/2`, `1/2`, `2/2` snapshots, all three passing result messages, two
distinct folded child results, and that final progress follows both folded
results. The source change was limited to the unit-test fixture and the Bazel
source links; production progress behavior did not change.

At source revision `ac781efae575bad79391c6af3689f56f129a6fa1` plus the code
patch (SHA256
`8DBA59E3854D0E74CFCF9DF37B5C09460381AEEB58FB6E9C4134BFB14BF9E259`), the
focused class passed 10/10 on both targets:

```powershell
.\.dotnet\dotnet.exe test test\UnitTests\MSTestAdapter.UnitTests\MSTestAdapter.UnitTests.csproj -c Debug -f net10.0 --no-restore --treenode-filter "/*/*/MSTestTestFrameworkContinuationTests/*" --report-trx --results-directory artifacts\tmp\progress-pr-review-final-net10 "-bl:artifacts\tmp\progress-pr-review-final-net10.binlog"
.\.dotnet\dotnet.exe test test\UnitTests\MSTestAdapter.UnitTests\MSTestAdapter.UnitTests.csproj -c Debug -f net462 --no-restore --treenode-filter "/*/*/MSTestTestFrameworkContinuationTests/*" --report-trx --results-directory artifacts\tmp\progress-pr-review-final-net462 "-bl:artifacts\tmp\progress-pr-review-final-net462.binlog"
```

Both commands exited 0 with 10 passed, zero failed, and zero skipped; `net462`
ran on `net481`. Two exploratory mutation probes also ran the new test alone on
`net10.0` in the shared PR worktree, with separate results/binlogs but shared
build outputs; they are not isolated counterfactual proof. Moving progress
reporting inside the per-result loop compiled and failed at the sealed-plan
runtime guard (`The number of completed test units exceeded the sealed progress
plan.`), 1 failed, exit 2. Moving reporting before the result loop compiled and
failed the ordering assertion (`Expected foldedBatchProgressIndex to be greater
than 7, but found 5.`), 1 failed, exit 2. Both mutations were reverted; the
normal 10/10 runs above rebuilt and passed. The mutation results and binlogs
remain in `artifacts\pr-12861-progress-regression`; the final passing results
and binlogs remain in `artifacts\tmp`.

The mutation commands used the same single-test selection and rebuilt on
`net10.0`:

```powershell
.\.dotnet\dotnet.exe test test\UnitTests\MSTestAdapter.UnitTests\MSTestAdapter.UnitTests.csproj -c Debug -f net10.0 --no-restore --treenode-filter "/*/*/MSTestTestFrameworkContinuationTests/RunPublishesOneProgressIncrementForFoldedResults" --report-trx --results-directory artifacts\pr-12861-progress-regression\counterfactual-net10 "-bl:artifacts\pr-12861-progress-regression\counterfactual-net10.binlog"
.\.dotnet\dotnet.exe test test\UnitTests\MSTestAdapter.UnitTests\MSTestAdapter.UnitTests.csproj -c Debug -f net10.0 --no-restore --treenode-filter "/*/*/MSTestTestFrameworkContinuationTests/RunPublishesOneProgressIncrementForFoldedResults" --report-trx --results-directory artifacts\pr-12861-progress-regression\counterfactual-early-progress-net10 "-bl:artifacts\pr-12861-progress-regression\counterfactual-early-progress-net10.binlog"
```

The Bazel target was also attempted:

```powershell
.\eng\bazel.ps1 build //:platform_tests_app
```

It exited 1 during Bazel analysis because NuGet's `https://api.nuget.org/v3/index.json`
could not be fetched (`SSLHandshakeException: handshake_failure`) for the
`Microsoft.NETCore.App.Ref` 10.0.12 targeting pack. Compilation did not start,
so Bazel linkage remains unverified despite the two source links being present
in `platform_tests_app.linked_srcs`.

MTP's method-parallel scheduling was retained. The transport regression owns
its child process and unique pipes, uses a cancellation-observed rendezvous
rather than a delay, restores all three prior relay/control environment values,
and joins the child through the existing bounded process harness. The adapter's
internal TestContainer runner remains serial. No assembly scheduling changed.

### Review counterfactuals

An isolated checkout outside the repository was detached at the same base and
given the identical source/test patch above. Its initial test launch failed
during setup with MSB4036 (`GenerateFileFromTemplate` unavailable); no test ran,
so this is not red-phase evidence. Repository bootstrap with `-restore -build`
for the MTP test project and `-restore` for the adapter project, using
`-msbuildEngine dotnet -c Debug -bl`, repaired that setup. Both controls then
passed, both targeted faults were detected, and both passed again after
restoring byte-identical production and test inputs. Each test command rebuilt
the selected project; none of these paired runs used `--no-build`.

The retained counterfactual patches are:

| Fault | Patch under `artifacts\tmp` | SHA256 |
| --- | --- | --- |
| Restore the original run-token relay | `progress-pr-review-counterfactual-relay.patch` | `AE53FDC3DC0C5DD4CBEA3D370B3E2CE461B42D70C730A06B819B9837B1BA3D6B` |
| Remove only native `ProgressReporter` wiring, retaining the API and tests | `progress-pr-review-counterfactual-producer.patch` | `8FC707CBFDDC919FDEB30B5D5C6D6A369AD46676AB5DFC30F96B79419194BA0F` |

Commands ran from the isolated checkout. `$dotnet` was the feature worktree's
`.dotnet\dotnet.exe`, also selected by `DOTNET_INSTALL_DIR`; `$evidence` was
`$workspace\artifacts\tmp`. Only artifact prefixes differed between phases:
`$phase` was `green`, `red`, then `green-after`.

```powershell
& $dotnet test test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -c Debug -f net10.0 --no-restore --filter "FullyQualifiedName~BuildAsync_ControlledProgressCancellationPreservesCompletion" --report-trx --results-directory "$evidence\progress-pr-review-comparison-$phase-relay-results" "-bl:$evidence\progress-pr-review-comparison-$phase-relay.binlog"
& $dotnet test test\UnitTests\MSTestAdapter.UnitTests\MSTestAdapter.UnitTests.csproj -c Debug -f net10.0 --no-restore --treenode-filter "/*/*/MSTestTestFrameworkContinuationTests/RunPublishesSealedProgressForSelectedTests" --report-trx --results-directory "$evidence\progress-pr-review-comparison-$phase-producer-results" "-bl:$evidence\progress-pr-review-comparison-$phase-producer.binlog"
```

**Test-value evidence:** each row selected and executed exactly one test in
each phase, with no skips and unchanged assertions.

| Contract / case | Without correction or behavior | Correct implementation, before and after |
| --- | --- | --- |
| `BuildAsync_ControlledProgressCancellationPreservesCompletion` | Executed: detected; 1 failed, test-command exit 2. Child expected 0 but exited `-532462766`; `TestHostControlledHost.RunAsync` threw `InvalidOperationException` because the primary pipe "cannot be reused after a request was cancelled." | Executed: 1 passed, exit 0 in each run. Completion retains exit/unfiltered exit 3 and the exact session-associated artifact metadata. |
| `RunPublishesSealedProgressForSelectedTests` | Executed: detected; 1 failed, exit 2. The exact session-tagged, sealed `(0,2)`, `(1,2)`, `(2,2)` sequence assertion found an empty collection. | Executed: 1 passed, exit 0 in each run, including the passed/failed selected-result associations. |

TRX, logs and binlogs use the same phase/component prefixes above. The relay
counterfactual restores the real defect; the producer counterfactual is a
buildable feature-ablation check, not a pristine-base comparison. The native
producer harness and controlled-host transport were exercised, but Shipping
package acceptance and actual rendered-terminal progress remain unverified
because the required Windows packaging toolchain is unavailable locally.
No SDK aggregation or downstream enablement is claimed.

## Progress demonstration recordings

On 2026-12-09, recorded real native MSTest-on-MTP runs from behavioral revision
`7aaa521ee9fa86ec335a3a8305f4059350babaa0`, using freshly rebuilt Debug/net10.0
DLLs and pinned SDK `12.0.100-alpha.1.26571.102` on Windows x64. The demo's copies
of `MSTest.TestFramework`, `MSTest.TestAdapter`, `MSTestAdapter.PlatformServices`
and `Microsoft.Testing.Platform` were SHA256-identical to the source-built
outputs. These are DLL-reference consumers, not packed Shipping-package tests.

The recordings use a real Windows pseudo-terminal, xterm.js 6.0.0 and
Edge 158.0.4370.61, captured at 1152 x 820 pixels with 114 columns and 22 rows.
The upper strip is an explicitly labeled OSC 7501 viewer, **not a new MTP UI**.
It displays the application's actual records; it does not infer percentages
from result text. The lower pane renders the application's unmodified output.
The final green `Done` indication comes from `state=done`, not an emitted 100%.

| Recording | Observed progress and results |
| --- | --- |
| [Normal MSTest run](https://github.com/user-attachments/assets/70570f19-d53f-44bf-a385-610935397bbe) | Eight selected methods: 0, 12, 25, 37, 50, 62, 75, 87, 99%, then `done`. Eight passed, zero failed/skipped; exit 0. |
| [Folded data-driven run](https://github.com/user-attachments/assets/c1fcf208-e3ea-49a8-b7b8-4424aa464490) | Two parents with four rows each: 0, 50, 99%, then `done`. Each parent settles after its rows finish. Eight distinct row results passed, zero failed/skipped; exit 0. |

The purpose-built fixture uses `AddMSTest`, serial execution and
`[assembly: TestDataSourceOptions(TestDataSourceUnfoldingStrategy.Fold)]`.
Its eight ordinary methods and two four-row methods perform JSON string
round-trips, with 900 ms pauses solely to make the recording readable.
The fixture, recorder, exact records, assembly hashes and source frames are
retained under the task-owned `artifacts\tmp\progress-media` directory.
The published GIFs are 13.26 seconds / 77,696 bytes and 13.38 seconds /
59,410 bytes respectively.

```powershell
.\.dotnet\dotnet.exe build src\MSTest\MSTest.TestAdapter\MSTest.TestAdapter.csproj -c Debug -f net10.0 --no-restore -v:quiet -bl:artifacts\tmp\progress-media-native-build.binlog
.\.dotnet\dotnet.exe build artifacts\tmp\progress-media\Demo\ProgressDemo.csproj -c Debug --no-restore -v:quiet -bl:artifacts\tmp\progress-media\demo-build.binlog
```

Both builds succeeded with zero warnings and errors. From the demo output
directory, using the repository-local `dotnet`, the recorded commands were:

```powershell
dotnet ProgressDemo.dll --filter FullyQualifiedName~Standard --ansi on --progress on --show-test-results all
dotnet ProgressDemo.dll --filter FullyQualifiedName~Folded --ansi on --progress on --show-test-results all
```

Both commands exited 0 with eight executed, passing results. The recorder also
asserted the complete OSC sequence and rendered summary for each run. Inspected
middle and final GIF frames: progress, names, escaped quotes/markup, a long data
label and summary remained readable without clipping or overlap at this size.
An initial redirected-stdout capture was discarded because its console encoding
and dimensions did not match the renderer; the published recordings use the
matching pseudo-terminal instead.

These demonstrations establish source-built execution and rendering in this
viewer. They do not close Shipping-package acceptance, native terminal-client
interoperability, SDK aggregation, or the broader narrow/empty/error-state
presentation matrix. The earlier red/green evidence remains unchanged; no
production or test-suite behavior was changed for this media follow-up.

## Native `dotnet test` forwarding (MTP half)

This increment implements the TestFx producer/transport half of option C. The
paired dotnet/sdk change (module presentation and conservative command
aggregation) is separate. This increment adds no shard-roster or retry protocol.

### Wire contract (agreed with the SDK change)

- **Serializer id 20**: `TestProgressSnapshot(string? ExecutionId, string? InstanceId, string? SessionUid, long? CompletedUnits, long? TotalUnits, bool? IsPlanSealed) : IRequest`
  (`IPC/Models/TestProgressSnapshot.cs`, `IPC/Serializers/TestProgressSnapshotSerializer.cs`).
  Id 19 stays private to `TestHostControllerProgressRequestSerializer` on the
  controller pipe and is absent from the shared map.
- **Fields** (`ObjectFieldIds.TestProgressSnapshotFieldsId`): ExecutionId 1,
  InstanceId 2, SessionUid 3, CompletedUnits 4 (`long`), TotalUnits 5
  (`long`), IsPlanSealed 6 (`bool`). The record uses standard `BaseSerializer`
  field-list framing and the existing execution/instance header helpers.
  - The serializer omits null fields, so a missing field stays distinguishable
    from a default value.
  - The deserializer skips unknown field ids.
  - The sender always provides all six fields.
- **Handshake property 25** (`HandshakeMessagePropertyNames.TestProgressSupported`):
  - It is reply-only: the host never sends it.
  - `DotnetTestConnection.IsTestProgressSupported` is `true` only when the SDK
    reply has a compatible base protocol *and* the property parses as
    `bool.TryParse` true.
  - Missing, `false` or malformed values (for example `"1"`) mean the feature
    is unsupported.
  - Every handshake resets the flag, so renegotiation without the property
    clears it.
  - The base protocol version is unchanged.
- The files live in the globbed `IPC/Models` and `IPC/Serializers` folders, so
  `DotnetTestProtocolContract.props` shares them automatically with the
  vendored SDK contract. The repository has no Bazel or explicit source lists.

### Lifecycle and transport decisions

- **Inline, in bus order; no worker or coalescer.**
  - `DotnetTestDataConsumer` forwards each `TestProgressMessage` from
    `ConsumeAsync` when progress is negotiated, using the connection's
    execution and instance ids and the message's `SessionUid`.
  - The message bus already gives each consumer an unbounded queue
    (`AsyncConsumerDataProcessor`), so slow IPC never blocks the producer.
  - **MSTest only:** MSTest emits on whole-percent changes, plus the initial
    and terminal snapshots, so it sends at most about 102 requests per
    session. That bound is a property of the MSTest producer, not of the
    transport. `TestProgressMessage` is a public experimental type, and other
    producers are not necessarily throttled: the transport sends one
    request/reply per published message.
  - `CommonTestHost.NotifyTestSessionEndAsync` drains the bus before it calls
    `OnTestSessionFinishingAsync`, so the latest (terminal, sealed) snapshot
    is sent before `TestSessionEnd`.
  - Extension session handlers run `OnTestSessionStartingAsync` before the
    protocol consumer, and the bus pumps what they publish meanwhile. The
    consumer therefore holds a snapshot consumed before it sent
    `TestSessionStart` (latest wins; counts are cumulative) and flushes it right
    after `TestSessionStart`. A small gate serializes progress sends with that
    transition, so `TestSessionStart` precedes every snapshot (PR #12890 review).
    That flush owns the gate until its reply arrives, but the start callback only
    waits for it until the session is canceled, so a peer that withholds the reply
    cannot block startup after cancellation; the exchange itself is never canceled.
  - Nothing is coalesced, so sealed transitions and terminal counts are never
    dropped. Not coalescing at forwarding time is a deliberate tradeoff for
    now; it does not mean the number of requests is bounded in general.
- **Unthrottled third-party producers (analysis, no new machinery):** the
  existing bus and teardown behavior bounds cancellation and abort, but not a
  normal run.
  - **Normal completion:** the session-end drain and
    `AsyncConsumerDataProcessor.CompleteAddingAsync` wait without a limit
    (`Timeout.InfiniteTimeSpan`) for the queued backlog. A producer that
    publishes N snapshots costs N in-order round-trips before
    `TestSessionEnd`, the same per-message cost as test results and other
    forwarded messages. The SDK still sees correct, ordered, cumulative data;
    the only risk is a slower end of session in proportion to the producer's
    own rate.
  - **Cancellation and abort:**
    - Once the application token is canceled, each queued snapshot is dropped
      immediately without IPC. `DotnetTestConnection` and the bus share the
      `ITestApplicationCancellationTokenSource` token.
    - A started request is not canceled by a timeout because
      `NamedPipeClient` poisons the shared connection on any canceled exchange.
      It waits for the reply or an actual transport failure; a stalled peer can
      therefore keep the consumer pump waiting and delay subsequent messages.
      Once that request completes, queued snapshots are dropped without more
      IPC.
    - Both `AsyncConsumerDataProcessor` drain waits observe the run token. On
      cancellation, a drain marker queued behind the stalled request is awaited
      only for `DefaultCanceledConsumerCompletion`, so session teardown cannot
      hang, while a responsive consumer still flushes earlier messages.
    - `CompleteAddingAsync` switches to the bounded
      `DefaultCanceledConsumerCompletion` wait.
    - The consumer-completion bound does not cancel or recover the in-flight
      shared-pipe request. Safely bounding that request needs a separate
      protocol/lifecycle change.
  - No contract gap has been shown: MSTest is throttled at the source and
    other producers pay a cost proportional to their own publishing rate.
    Latest-wins coalescing in the consumer stays a possible future
    optimization, for when a real producer shows excessive request volume.
    It would need to keep sealed transitions and the terminal snapshot before
    `TestSessionEnd`.
- **Cancellation (lesson from #12861):** `SendTestProgressAsync` skips a
  snapshot when the run is already canceled.
  - A request that has started uses `CancellationToken.None`, so run
    cancellation and timeout cancellation cannot poison the shared pipe.
    It waits for its reply or a real transport failure; a stalled peer can
    delay subsequent completion and artifact messages. If the run is then
    canceled, bus drains and consumer completion both fall back to the bounded
    `DefaultCanceledConsumerCompletion` wait.
  - Out of scope: the invocation-lifetime lifecycle messages
    (`ModuleTestsCompleted`, `InvocationCleanupCompleted`) are also sent with
    `CancellationToken.None` and awaited during cleanup, so a live peer that
    withholds any reply on the shared pipe already blocks a coordinated owner's
    cleanup. A withheld progress reply joins that existing stalled-peer case; it
    does not create a new one. A disconnect fails the pending request and releases
    the transport. Bounding invocation cleanup is a separate protocol decision.
  - A skipped snapshot is an intentional no-op. A transport failure in a
    started request propagates; it is not swallowed.
- **Empty selection:** MSTest now always publishes the initial sealed snapshot,
  including `(0, 0, sealed)` for a genuinely empty selected plan
  (`TestExecutionManager.RunTestsAsync`).
  - Nothing infers emptiness from a missing message, exit code 8 or zero
    results.
  - `ProgramStatusHost` still ignores total 0, so standalone OSC behavior is
    unchanged.
  - Cancellation and fail-fast still never settle unstarted units.

### Validation (Windows, repository-pinned SDK 12.0.100-alpha.1.26571.102)

| Command | Result |
| --- | --- |
| `.\build.cmd -pack` | exit 0; 0 errors |
| `dotnet run --project test\UnitTests\Microsoft.Testing.Platform.UnitTests -f net10.0 --no-build` | 5087/5087 passed |
| same, `--filter "FullyQualifiedName~DotnetTestConnectionTests\|FullyQualifiedName~DotnetTestDataConsumerTests\|FullyQualifiedName~ProtocolTests"` | 221/221 passed |
| `dotnet run --project test\UnitTests\Microsoft.Testing.Platform.DotnetTestProtocolContract.UnitTests -f net10.0 --no-build` | 32/32 passed |
| `dotnet run --project test\UnitTests\MSTestAdapter.UnitTests -f net10.0 --no-build` | 213/213 passed |
| `dotnet run --project test\UnitTests\MSTestAdapter.PlatformServices.UnitTests -f net10.0 --no-build` | 2383/2383 passed |
| `dotnet run --project test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests --no-build -- --filter "FullyQualifiedName~DotnetTestPipeTestProgressTests\|FullyQualifiedName~DotnetTestPipeBaselineTests\|FullyQualifiedName~ProgramStatus"` (net12.0, packed Shipping packages) | 19/19 passed, including 5 new `DotnetTestPipeTestProgressTests` cases |
| `dotnet run --project test\IntegrationTests\MSTest.Acceptance.IntegrationTests --no-build -- --filter "FullyQualifiedName~ProgramStatusTests"` | 9/9 passed (standalone OSC unchanged, including empty selection) |

The coverage of the new tests is:

- **Serializer:** the pinned wire layout, checked against an independent
  `BinaryWriter` encoder; round-trip; missing fields versus defaults; unknown
  fields; registration of id 20; id 19 throwing.
- **Capability gating:** true, absent, false, malformed and an incompatible base
  protocol; the host never advertising property 25; renegotiation clearing
  support.
- **Cancellation:** the started-request token is not the run token, and no new
  request starts after cancellation.
- **Transport:** a transport failure propagates.
- **Consumer:** no forwarding without the capability; ordering of start,
  snapshot, result, snapshot and end.
- **MSTest:** an empty plan publishes a sealed 0/0.
- **Real MSTest asset over the pipe with the fake SDK:**
  - 3 units and 4 results (folded data rows) give snapshots 0/3 through 3/3,
    sealed, with matching execution, instance and session ids, between the
    session events; exit code 2.
  - An absent, false or `"1"` capability sends no id-20 frames and leaves
    results unchanged.
  - An empty filter gives exactly one sealed 0/0 between the session events;
    exit code 8.

**Counterfactual: a non-isolated, in-place probe, not isolated red/green
proof.**

- The mutations were applied in place, in this worktree's shared source tree
  and `artifacts\bin` output. No separate task-owned worktree or output folder
  was used.
- The sources were byte-restored from a temporary backup. Their timestamps
  were then refreshed to force an incremental rebuild, because the restored
  copies kept older write times and MSBuild first skipped them.
- The packed Shipping packages were built **before** the probe and were not
  rebuilt during it.

Source states:

- **Green:** the committed revision (the `Forward determinate MSTest progress
  to native dotnet test` commit).
- **Red:** the same tree with this exact patch applied:

```diff
--- a/src/MTP/Microsoft.Testing.Platform/ServerMode/DotnetTest/IPC/DotnetTestDataConsumer.cs
+++ b/src/MTP/Microsoft.Testing.Platform/ServerMode/DotnetTest/IPC/DotnetTestDataConsumer.cs
-                await _dotnetTestConnection.SendTestProgressAsync(new TestProgressSnapshot(
+                _ = Task.FromResult(new TestProgressSnapshot(
--- a/src/MTP/Microsoft.Testing.Platform/ServerMode/DotnetTest/DotnetTestConnection.cs
+++ b/src/MTP/Microsoft.Testing.Platform/ServerMode/DotnetTest/DotnetTestConnection.cs
-            IsTestProgressSupported = isCompatible
+            IsTestProgressSupported = true || isCompatible
--- a/src/MSTest/MSTestAdapter.PlatformServices/Execution/TestExecutionManager.cs
+++ b/src/MSTest/MSTestAdapter.PlatformServices/Execution/TestExecutionManager.cs
-        if (ProgressReporter is { } progressReporter)
+        if (_progressTotalUnits > 0 && ProgressReporter is { } progressReporter)
```

Commands, run for both states after building each test project with
`dotnet build <project> -f net10.0`:

- `dotnet run --project test\UnitTests\Microsoft.Testing.Platform.UnitTests -f net10.0 --no-build -- --filter "FullyQualifiedName~DotnetTestConnectionTests|FullyQualifiedName~DotnetTestDataConsumerTests|FullyQualifiedName~ProtocolTests"`
- `dotnet run --project test\UnitTests\MSTestAdapter.UnitTests -f net10.0 --no-build`

Red results:

- **MTP: exit 2, 6 of 221 failed.**
  - `DotnetTestConnectionTests.SendTestProgressAsync_RequiresCompatibleBaseAndAffirmativeCapability`
    failed for the DataRows `TestProgressAbsent`, `TestProgressFalse`,
    `TestProgressMalformed` and `TestProgressIncompatibleBase`, at
    `Assert.AreEqual(supported, fixture.Connection.IsTestProgressSupported)`.
  - `DotnetTestConnectionTests.SendTestProgressAsync_RenegotiationWithoutCapabilityClearsSupport`
    failed at `Assert.IsFalse(fixture.Connection.IsTestProgressSupported)`.
  - `DotnetTestDataConsumerTests.SessionWithProgress_SendsSnapshotsBetweenSessionEventsInBusOrder`
    failed at `Assert.HasCount(5, sent)`.
- **MSTestAdapter: exit 2, 1 of 213 failed.**
  - `MSTestTestFrameworkContinuationTests.RunWithNoSelectedTestsPublishesSealedEmptyPlan`
    failed with an `AssertFailedException` reporting a progress-sequence
    mismatch.

Green results: exit 0, with 221/221 and 213/213 passing.

The acceptance-level counterfactual was not run, because it needs the
packages re-packed. The isolated comparison below supersedes this probe as the
unit-level regression-sensitivity evidence.

**Isolated unit-level counterfactual (task-owned, outside the repository
tree).**

Setup:

- Created a detached worktree with
  `git worktree add --detach Q:\cfx\mtpprog 464d06850c7cc707cadebeb9ab931133d18e9bb5`.
  It has its own source and its own `Q:\cfx\mtpprog\artifacts` output.
- Only the repository-pinned `.dotnet` toolchain was reused, read-only.
- The development worktree, its `artifacts\packages\Debug\Shipping` packages
  (SHA-256 prefixes unchanged afterwards) and commit `464d06850` were not
  touched.
- Each state was produced by `git checkout -- .` followed by one byte-exact
  mutation (`Q:\cfx\mutate.py`), and was then built and run by
  `Q:\cfx\run.ps1`. That script runs `dotnet build <project> -f net10.0` for
  both test projects, then the selectors below.

Selectors (smallest covering forwarding and ordering, capability gating, and
empty-plan production):

- MTP:
  `dotnet run --project test\UnitTests\Microsoft.Testing.Platform.UnitTests -f net10.0 --no-build -- --filter "FullyQualifiedName~DotnetTestDataConsumerTests.SessionWithProgress_SendsSnapshotsBetweenSessionEventsInBusOrder|FullyQualifiedName~DotnetTestDataConsumerTests.ConsumeAsync_ProgressIsNotForwardedWithoutCapability|FullyQualifiedName~DotnetTestConnectionTests.SendTestProgressAsync_RequiresCompatibleBaseAndAffirmativeCapability|FullyQualifiedName~DotnetTestConnectionTests.SendTestProgressAsync_RenegotiationWithoutCapabilityClearsSupport" --show-test-results all`.
  It executes 10 tests:
  - `SessionWithProgress_SendsSnapshotsBetweenSessionEventsInBusOrder`;
  - `ProgressCapabilityAbsent` and `ProgressCapabilityFalse`;
  - `TestProgressAffirmative`, `TestProgressAffirmativeCaseInsensitive`,
    `TestProgressAbsent`, `TestProgressFalse`, `TestProgressMalformed` and
    `TestProgressIncompatibleBase`;
  - `SendTestProgressAsync_RenegotiationWithoutCapabilityClearsSupport`.
- MSTestAdapter:
  `dotnet run --project test\UnitTests\MSTestAdapter.UnitTests -f net10.0 --no-build -- --treenode-filter "/*/*/MSTestTestFrameworkContinuationTests/RunWithNoSelectedTestsPublishesSealedEmptyPlan" --show-test-results all`.
  It executes one test. This harness accepts `--treenode-filter`, not
  `--filter`; a first attempt with `--filter` exited 5 and was discarded as a
  setup error, not counted as red.

Mutations, applied one at a time; each built with 0 errors:

- **M1 (forwarding):** in `DotnetTestDataConsumer.cs`, replace
  `await _dotnetTestConnection.SendTestProgressAsync(new TestProgressSnapshot(`
  with `_ = Task.FromResult(new TestProgressSnapshot(`.
- **M2 (gating):** in `DotnetTestConnection.cs`, replace
  `IsTestProgressSupported = isCompatible` with
  `IsTestProgressSupported = true || isCompatible`.
- **M3 (empty plan):** in `TestExecutionManager.cs`, replace
  `if (ProgressReporter is { } progressReporter)` with
  `if (_progressTotalUnits > 0 && ProgressReporter is { } progressReporter)`.

| State | MTP selector | MSTestAdapter selector | Failing tests and assertions |
| --- | --- | --- | --- |
| Green baseline (`464d06850`) | exit 0, 10/10 | exit 0, 1/1 | none |
| M1 | exit 2, 1 of 10 failed | exit 0, 1/1 | `SessionWithProgress_SendsSnapshotsBetweenSessionEventsInBusOrder`: `Assert.HasCount(5, sent)` |
| M2 | exit 2, 7 of 10 failed | exit 0, 1/1 | `TestProgressAbsent`, `TestProgressFalse`, `TestProgressMalformed`, `TestProgressIncompatibleBase`: `Assert.AreEqual(supported, fixture.Connection.IsTestProgressSupported)` (expected false). `SendTestProgressAsync_RenegotiationWithoutCapabilityClearsSupport`: `Assert.IsFalse(fixture.Connection.IsTestProgressSupported)`. `ProgressCapabilityAbsent`, `ProgressCapabilityFalse`: `Assert.IsEmpty(fixture.Client.Mock.Invocations)` |
| M3 | exit 0, 10/10 | exit 2, 1 of 1 failed | `RunWithNoSelectedTestsPublishesSealedEmptyPlan`: `AssertFailedException`, progress sequence not equal to the expected `(Session, 0, 0, true)` |
| Green restored (`git checkout -- .`) | exit 0, 10/10 | exit 0, 1/1 | none |

Each mutation fails only the tests that guard it, and the affirmative gating
rows keep passing under M2. Afterwards the temporary worktree was removed.
The scripts and per-state logs (with the exact `git diff` of each state) were
kept as session artifacts.

This is unit-level proof only. The packaged integration evidence is separate:
the 19/19 MTP acceptance run, which includes the five
`DotnetTestPipeTestProgressTests` cases against the packed Shipping packages,
ran green only. No re-packed acceptance counterfactual was run.

### Downstream composed SDK evidence (reported by the paired SDK session)

This evidence was produced by the paired dotnet/sdk session, not in this
repository. It is recorded here as reported, with its boundaries. It is
separate from, and does not replace, the isolated unit-level counterfactual
above. That counterfactual proves regression sensitivity; this section shows
green composition with the real SDK. All of it is bound to SDK commit
`e8a432f6`; later SDK review fixes are not covered by it. The TestFx packages
it used were never published; they were built locally from `464d06850`.

#### Provenance

| Component | Revision or artifact |
| --- | --- |
| SDK | dotnet/sdk `e8a432f6fa76101a1551802d20af2921c2b36173`, built on the OSC prerequisite `8e6d564d5b52949cdb284b92ec51c0b04dc6961b`, run as redist `12.0.100-dev` |
| Producer | TestFx `464d06850c7cc707cadebeb9ab931133d18e9bb5`, using the unchanged Debug Shipping packages listed above |

- The packages were not re-packed.
- The SDK session restored them by exact hash into a private cache and
  verified the DLLs that were actually loaded.
- The final SDK binary (`sdk\12.0.100-dev\dotnet.dll` in the redist layout)
  has SHA-256
  `5EA5AD8DF1D09EA4D78ABECE6FC64C669EC3B68FC56F01F91EB6728DACE45843`.
- The exact commands, per-case outputs and TRX files are kept in the SDK
  session's local evidence (`MATRIX.md`, `EVIDENCE.md`). The coordinator read
  back the TRX files, binary hash, matrix and filters. They are not published.

#### Existing native-MTP integration tests in dotnet/sdk

These were run against that binary from the SDK repository root:

```powershell
.\.dotnet\dotnet.exe scripts\RunTests.cs -- --project test\dotnet.Tests\dotnet.Tests.csproj --filter "<filter>"
```

| Filter | Result |
| --- | --- |
| `FullyQualifiedName~RunTestProjectWithTests_ShouldReturnExitCodeSuccess\|FullyQualifiedName~RunMultipleTestProjectsWithFailingTests_ShouldReturnExitCodeAtLeastOneTestFailed\|FullyQualifiedName~RunTestProjectWithWithRetryFeature_ShouldSucceed\|FullyQualifiedName~RunTestSessionFailure_ShouldNotReportPassedSummary\|FullyQualifiedName~RunTestProjectWithNoTests_ShouldReturnExitCodeZeroTests\|FullyQualifiedName~RunMTPProjectWithGlobalTimeoutReturnsTestSessionAborted\|FullyQualifiedName~GivenDotnetTestRunsConsoleAppWithoutHandshake` | 16/16 passed. Covers success, multi-module failure, session failure, zero tests, retry, session-timeout abort and a console app with no handshake, in Debug and Release. |
| `FullyQualifiedName~GivenDotnetTestBuildsAndDiscoversTests\|FullyQualifiedName~GivenDotnetTestOutput\|FullyQualifiedName~GivenDotnetTestForwardsTestHostOutput` | 39/39 passed. Covers discovery (no progress tracker), CI and ANSI output selection, and forwarding of test-host output. |

#### Real-package scenarios

19 scenarios ran on the final binary using real
packaged MSTest through ConPTY. Each used
`<redist>\dotnet.exe test --solution mst.slnx --no-build [--filter ...]`, or
`--project` for the single-project and HTTP cases.

Every intended outcome was observed:

| Case | Observed outcome |
| --- | --- |
| Two modules | Each module had 13 progress units and 19 results. |
| Forced-fold filter | Each module had 2 units and 8 results. The root went 0, 25, 50, 75, 99, then done. |
| Single project, filter, and a delayed module launch | Ran as intended. |
| Explicit empty selection | Sealed `0/0`, exit 8, root state `error`. |
| Failing tests | Exit 2, root state `error`. |
| Cooperative cancellation | Exit 3, root state `idle`. |
| Forced cancellation | Exit 130, root state `idle`. |
| Retry extension | Root stays indeterminate; each attempt reports its own module progress. |
| Old SDK with new producer, new SDK with old peer, and mixed peers | Fall back correctly. |
| Redirected output or `--no-progress` | No capability is advertised and no snapshots are sent. |

#### Boundaries (not claimed)

- The HTTP transport case used a real desktop MSTest host presented as
  `wasi-wasm` so that HTTP was selected. That proves the transport, not a real
  browser or WASI host.
- No shard orchestrator was available. The SDK leaves any orchestrated root
  indeterminate.
- Retry aggregation across attempts remains deferred.
- No repository-level test yet consumes published forwarder packages.
- This evidence is green-only composition. Regression sensitivity comes from
  the unit-level counterfactual above; no re-packed acceptance counterfactual
  was run.
