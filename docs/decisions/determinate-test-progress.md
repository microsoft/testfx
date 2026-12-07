# Determinate test progress: research and design alternatives

Status: **proposed, not implemented.** This record compares designs; no option
is accepted yet. It follows [OSC 7501 program status](osc-7501-program-status.md),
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
| MTP status writer | Writes `state=…:app=mtp` under a lock; suppressed for `--no-progress`, server mode, and list-tests JSON | `src/MTP/Microsoft.Testing.Platform/OutputDevice/TerminalOutputDevice.ProgramStatus.cs` |
| MTP progress state | `TestProgressState.TotalTests` is a real total only in discovery mode; during a run it is the completed tally | `OutputDevice/Terminal/TestProgressState.cs` |
| MTP messages | `TestNodeUpdateMessage(SessionUid, TestNode, ParentTestNodeUid?)`; Discovered/InProgress/result states and `TestNodeExecutionCompletedProperty` | `Messages/TestNodeUpdateMessage.cs:14-25` |
| MTP execution lease | Experimental `ExecuteRequestContext.StartTestExecutionAsync` reserves a node (plus parent) and publishes its results on completion | `TestFramework/ExecuteRequestContext.cs` |
| Capabilities | Public `ITestFrameworkCapability`, `ITestPartitioningCapability`; internal `INamedFeatureCapability` | `Capabilities/` |
| MSTest run order | Discovers **all** sources before executing anything | `MSTestAdapter.PlatformServices/Execution/TestExecutionManager.cs:134-170` |
| MSTest filter | Applied per source just before that source runs (`tests.Where(MatchTestFilter)`), then optionally shuffled and materialized | `Execution/TestExecutionManager.SourceExecution.cs:26-135` |
| MSTest sharding | Partition applied during discovery; excluded tests go to `_unpartitionedTests` | `TestExecutionManager.cs:86,138,187`; `SourceExecution.cs:48` |
| Data-driven tests | Unfolded at discovery by default; folded with `DuringExecution`/`Fold`, or as a fallback when data cannot be expanded or serialized. A folded unit yields N results, where N is unknown beforehand | `Discovery/AssemblyEnumerator.cs:100-111,230-300`; `Execution/TestMethodRunner.DataRow.cs` |
| Parent completion | `MtpTestResultRecorder` keeps one `Occurrence` per element, with `RemainingResults = N`; the occurrence completes after the last result | `MSTest.TestAdapter/TestingPlatformAdapter/MtpTestResultRecorder.cs` |
| Retry | Relaunches the test host with `--filter-uid` for the failed tests; each attempt is a separate process | `Microsoft.Testing.Extensions.Retry/RetryArgumentsBuilder.cs:143` |
| `dotnet test` IPC | Protocol `1.0.0`–`1.5.0`; presence-aware handshake properties are bytes 0–24 (for example `TestInProgressSupported=22`), and unknown properties are ignored. Messages include Discovered, Results, TestInProgress, SessionEvent, and `ModuleTestsCompleted` (1.5.0) | `ServerMode/DotnetTest/IPC/Constants.cs` |
| Protocol vendoring | The SDK vendors the serializers, so any new message or field needs a coordinated dotnet/sdk change | `ServerMode/DotnetTest/DotnetTestProtocolContract.props` |

Key consequences:

- **Reliable before execution (MSTest):** the count of discovered units after
  partitioning. The post-filter count is exact per source and cheap to compute
  for the whole run, but nothing computes it today.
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
- Skipped, not-run, and cancelled-before-start units count as completed.
  On cancellation the producer reports `idle` without `progress`.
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
   argues that a reset of the command-wide percentage is misleading. **Adopted
   as the default:** retry attempts after the first are a separate phase with
   indeterminate progress, unless the retry orchestrator owns logical-unit
   settlement across processes (deferred).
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

Implement **B′ standalone first** (experimental MSTest + MTP), then **C** as the
coordinated dotnet/sdk follow-up, transporting the same snapshots under a
presence-aware handshake property. Reject A as the shipping design, because it
encodes "planned set" implicitly in the message stream. Its only reusable piece
is MSTest computing the run-wide post-filter count, which B′ needs anyway.
Do not claim `dotnet test` support until C ships.

Assumptions:

- The framework is the only reliable owner of the selected-unit total.
- Users prefer an honest indeterminate state over an estimate.
- Folded units are rare enough that per-unit (not per-result) granularity is
  acceptable.

## Unresolved decisions

1. **Public shape of the snapshot:** its name, a capability plus message
   versus a session-message property, and its experimental scope.
2. **Initial-attempt retry progress:** whether the first attempt shows its
   percentage while later attempts are indeterminate (proposed), or whether
   the orchestrator owns cross-process settlement.
3. **Fail-fast and `--maximum-failed-tests`:** whether the remaining units
   settle as not-run at abort, or the run simply ends.
4. SDK: whether to show a percentage before modules that have not yet launched
   report (requires knowing the module count up front).
5. Whether to also publish per-module child records (`dotnet-test/<module>`).

## Validation matrix (for the chosen option)

Use real packed MTP/MSTest packages (`build.cmd -pack`) and acceptance tests
that capture raw OSC output with forced ANSI:

| Scenario | Expected |
| --- | --- |
| Plain run, N unfolded tests | Monotonic 0..99, then final state without `progress` |
| Folded data-driven test (DuringExecution) | One unit; advances only after all rows finish |
| Unfold fallback (non-serializable data) | Same as folded |
| Filter selects subset / zero tests | Total equals selected count / no `progress` |
| Sharding/partition | Total reflects partition |
| Multiple sources, filter excludes a whole source | Total sealed before first source; no drop |
| Cancellation (Ctrl+C) | `idle`, no `progress` |
| Retry extension | First attempt determinate; later attempts indeterminate; never decreasing |
| Hot reload session, `NotFound` tests | Settled explicitly; reaches final state |
| Framework without capability | Indeterminate (today's behavior) |
| `--no-progress`, server mode, list-tests JSON | No OSC at all |
| C: multi-module `dotnet test`, mixed old/new MTP | Indeterminate until all modules report; old module forces indeterminate |
| C: module crash mid-run | Aggregate drops to indeterminate or error, never fake 100 |

No measurements were taken during this research.
