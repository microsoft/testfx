# Agent output retrieval: research and experiments

## Problem and contract

The requested outcome is lower total token consumption and more efficient AI
diagnosis of MTP and MSTest runs, related to
[#8827](https://github.com/microsoft/testfx/issues/8827). Smaller emitted text
alone is not the outcome: correctness, detail retrieval, model turns, and
producer overhead must be measured.

The starting revision is `9892cae32dedef87f95cf16a8472274bcb67b231`.
Experiments are local and opt-in. Existing human and agent output defaults,
public APIs, execution selection, and exit codes remain unchanged until evidence
supports an independently validated product change. A prototype retrieval view
is not a shipping terminal feature.

The producer owns complete immutable diagnostics and reports. The consuming
agent receives a bounded initial view and may retrieve the same underlying
evidence. Keep module/TFM, framework UID, data-row, and attempt identity; a display
name is not a rerun key. Final failures exclude superseded failures followed by
passing retries. Preserve process exits, completion status, zero-test outcomes,
cancellation, infrastructure errors, and explicit omissions. An absent index
does not prove success. Missing or incompatible reports require diagnostic
fallback, not success-shaped defaults.

No new process handshake or reporter protocol is proposed. Direct MTP-host
output and native SDK-rendered output have different owners: a host-only
prototype does not validate the SDK's vendored reporter. Package-consuming
calibration must identify the exact built MTP, MSTest, and report-extension
versions and resolved binary paths.

## Research and experiments

### 2026-11-30: establish baseline and evaluation scope

Read the issue and both evaluation follow-ups. The October pilot used eight
synthetic scenarios and two real-output calibrations; its results are not a
ranking for clipped logs or repair tasks. The November follow-up recommends a
retrieval experiment rather than an automatic footer.

Read `docs/mtp-for-agents.md`, the terminal reporter's completion and summary
paths, its existing output preferences, and the CTRF package contract. Current
options already support failure-only result blocks and captured output.
Completion bookkeeping reconciles retries; textual failure blocks alone do not
identify final outcomes. CTRF retains inner exception traces and attempt
identity but report lineage does not prove all expected modules completed.

Ten candidate arms are planned:

1. Current agent-aware terminal output.
2. Existing minimal/failure-only output preferences.
3. Unchanged terminal output plus an additive failure index.
4. Tail/index-first retrieval with full-detail drill-down.
5. CTRF final-failure query with full diagnostics available.
6. TRX final-failure query with full diagnostics available.
7. Identity-keyed JSON-lines index with detail offsets.
8. Grouped repeated diagnostics retaining every test identity.
9. Progressive disclosure of summary, failures, then details.
10. Budgeted diagnostic excerpts with explicit omissions and fallback.

These are proposed, not executed results. Use common tasks, evidence, exact
graders, and fallback across arms. Exercise logs exceeding an explicitly
recorded consuming-tool clipping threshold. Distinguish measured model tokens
from character counts or token estimates. Include total reads/turns and
correctness, not only initial-view size. Record failures and unsuccessful
attempts rather than excluding them from comparisons.

## Alternatives and decision

Retain current defaults while benchmarking. An additive footer increases
producer output and can only reduce consumption if retrieval changes. Existing
structured reports may provide sufficient identity and diagnostics without a
new terminal protocol. Grouping must not conflate distinct rows or modules.
First-line summaries cannot replace inner exceptions, expected/actual values,
or captured output.

Select a candidate only after comparable executed evidence. A small local pilot
does not establish population-wide efficiency or justify changing defaults.

## Validation and demonstration

| Requirement / risk | Automated evidence planned | Rendered check / gap |
| --- | --- | --- |
| Real MTP and MSTest consumer output | Pinned-toolchain build/pack and deterministic product-run capture. | Inspect actual terminal output; transformed text is only a prototype. |
| Diagnosis correctness under clipping | Same tasks and exact answers across ten arms, with complete diagnostic fallback. | Record clipping policy and long/escaped labels. |
| Identity, retries, completeness | Distinguishable modules/rows, superseded attempts, zero/aborted runs, and omissions. | Do not infer completion from absence of failures. |
| Total efficiency | Actual evaluator token usage, reads, turns, producer timings and bytes. | Character/token estimates are not measured model usage. |

### Executed calibration and comparison

The local fixture used SDK `12.0.100-alpha.1.26570.125`, `net10.0`,
locally packed MSTest `5.0.0-dev`, and MTP/TRX/CTRF/Retry `3.0.0-dev`.
`capture.ps1` verified resolved package archive hashes and recorded loaded
binary paths/hashes. Three direct-host cases exercised distinct failing rows,
a large outer exception with an actionable inner cause, and a recovered retry
alongside a final failure. Each ran six final tests and exited 2. Terminal
captures were 56,955 / 25,402 / 51,653 bytes.

The initial observation applied a **12,000-byte harness cap** with declared
omissions. This is actual clipping inside the retrieval helper, not a measured
limit of the desktop command tool. All arms could retrieve an identical
identity ledger and complete diagnostic fallback. The baseline is therefore
current terminal text over an enhanced common evidence interface, **not an
untouched out-of-box agent workflow**.

Vally `0.9.0` / Copilot SDK `1.0.8` / native CLI `1.0.115-7` executed
ten arms, three common diagnosis tasks, and two repeats: 60 trials, observed
peak concurrency ten. No executor model override was supplied; the observed
configured model is retained in the result metadata. All 60 exact diagnoses
passed after uniformly correcting an object-property-order grader defect
against the unchanged persisted answers. There were no trial infrastructure
errors or timeouts in this completed batch.

| Arm | Total input + output tokens | Change from baseline | Observed read calls | Model turns |
| --- | ---: | ---: | ---: | ---: |
| Current terminal | 1,464,071 | Baseline | 24 | 40 |
| Existing failure-only | 1,548,049 | +5.7% | 29 | 42 |
| Additive footer | 1,394,781 | -4.7% | 26 | 38 |
| Index-first | 1,276,591 | -12.8% | 28 | 40 |
| CTRF query + fallback | 1,240,673 | -15.3% | 26 | 41 |
| TRX query + fallback | 1,247,787 | -14.8% | 26 | 41 |
| JSONL/detail offsets | 1,023,673 | -30.1% | 22 | 35 |
| Exact diagnostic grouping | 1,528,871 | +4.4% | 30 | 42 |
| Progressive disclosure | 1,320,239 | -9.8% | 30 | 44 |
| Budgeted excerpts | 1,040,705 | -28.9% | 25 | 37 |

These are actual aggregate provider token counts, including cached input once,
not token estimates. Cache columns overlap input and must not be added again.
Native event IDs were delivered repeatedly under shared-client concurrency;
the accounting helper deduplicates by actual event ID, rejects conflicting
duplicates, and reconciled every trial to provider shutdown accounting. Raw
deliveries and original adapter metrics remain retained. Reads count observed
read tools and explicit shell read operations, not arbitrary inferred I/O.
Provider nanoAIU is retained separately; it is not USD or energy.

The additive footer increased producer bytes across the three tasks from
134,010 to 136,081. Its small observed retrieval difference is not a reason to
enable it automatically. Single-sample projection timings are recorded but are
not statistically meaningful producer-performance rankings.

Large CTRF messages hit their diagnostic bound before the inner cause, while
the fixture's framework-provided stack did not retain that omitted message.
Full TRX/terminal fallback was needed. This is a result for these deliberately
large exceptions, not a claim that CTRF always drops inner exceptions.

### Attempts that did not produce the measured result

The standard Vally CLI route encountered two setup incompatibilities: its
bundled Copilot rejected the installed Node 27 alpha, and the native CLI path
then encountered a session-filesystem root mismatch. The delivered explicit
fallback uses the installed Vally `CopilotSdkExecutor` API, without optional
native-session-file redirection; it does not mock model execution.

An initial scoped pack encountered the repository-wide package-shape audit
because classic UAP assets were omitted. The bounded producer graph was packed
using the already bootstrapped pinned SDK. Build/launch failures are recorded
as infrastructure, never behavioral negative evidence.

The initial grader sorted whole objects using insertion order. Its corrected
identity-tuple sorting was applied uniformly to all unchanged saved answers,
with original verdicts preserved. The completed executor also retained idle
transport handles after durable writes and shutdown; its task-owned process
was stopped. The delivered runner's explicit post-shutdown exit was verified
in a separate synthetic smoke run, not counted among the 60 real trials.

### Reproduction and retained evidence

The reusable implementation and exact commands are in
[`eng/agent-output-benchmark/README.md`](../../eng/agent-output-benchmark/README.md).
The local evidence root is the session's `files\agent-output-benchmark` directory:
`result-index.json` indexes provenance, raw trajectories/events, unchanged
answers, grader evidence, source hashes/archive, and
`real-capture-v2\real-api-results-1796054833516\summary.json` plus `audit.json`.
Raw evidence is local and not a publicly downloadable artifact; this versioned
record preserves the comparison and its limits without implying publication.

The benchmark was bound to the starting production revision above plus the
experimental harness. Source hashes distinguish the exact trial helpers from
later runner hardening. No shipping product code was changed.

### Test-value evidence

The harness's 13 self-checks passed, and eight exact-grader checks passed.
A deliberate mutation preferring earlier retry attempts caused
`final-retry-excludes-superseded-failure` to execute and fail (exit 1).
The unchanged self-check selection passed against the correct helper (exit 0).
This establishes sensitivity of the **experimental retrieval bookkeeping**,
not a product regression fix. The trial audit verified immutable evidence,
initial reads, exact diagnosis, provider-accounting reconciliation and peak
concurrency. The README lists commands and local evidence retains outputs.

| Contract / case | Counterfactual | Without behavior | Correct helper | Evidence |
| --- | --- | --- | --- | --- |
| Final retry selection / `final-retry-excludes-superseded-failure` | Prefer older instead of final attempts | Executed: detected, first assertion fails, exit 1 | Executed: 13/13 checks pass, exit 0 | `test-value-evidence-final.json` and isolated mutation source |
| Exact diagnosis grader / eight named grader cases | Missing row, wrong cause/module/exit/status, or recovered retry incorrectly listed | Executed: each bad answer rejected | Executed: exact and property-reordered answers accepted | `grader-self-test.mjs` and retained per-case logs |

The correct retrieval helper SHA-256 for the paired check is
`8AB9181907FB04F9C6928DE1076DB39A953A17E1FA3AE1BA3B496430B86CEB07`;
the isolated mutation helper is
`E9FBD2D55867A9D40A43A0E6743CD19DA50B99FF583A0429AF38097521A900BA`.
The base production SHA is recorded above. Relevant commands were
`node eng\agent-output-benchmark\self-test.mjs` and the same self-check file
in the owned `mutation-check-delivered` comparison directory. The grader
command is `node eng\agent-output-benchmark\grader-self-test.mjs <owned-output>`.
A parent rerun also observed 13/13 and 8/8, both exits 0.

Post-trial reliability hardening makes shutdown failures nonzero, binds result
selection to the current invocation, derives source provenance from the recorded
manifest, and rejects duplicate/missing arm/scenario/repeat tuples. Eight
additional reliability checks passed, including child-process failure probes;
the parent reran them and the full 60-trial immutable/accounting audit (exit 0
for both). These checks run no paid model trials. The unchanged measured
answers/tokens were reaggregated and the original source archive preserved.
`reliability-20261130\index.json` indexes exact commands, counterfactuals and the
separate final source archive. No new product-efficiency measurements are
attributed to that later runner revision.

Identity/escaping, missing/corrupt reports, partial/aborted/zero status and
cross-module key partitions also have synthetic helper checks. They are not
real multi-module or cancellation end-to-end runs. No changed shipping layout
is claimed; terminal captures establish emitted text, not an interactive
viewport/layout demonstration.

Concurrency isolation is per arm/scenario/repeat workspace: evidence files are
copied read-only in intent and checked byte-for-byte afterward; answer and
retrieval-log writes are trial-local. Package captures run before the evaluator
pool with separate producer/consumer caches and per-capture retry-marker paths.
The fixture does not enable method parallelization. The ten concurrent sessions
do not share fixture outputs or answer files. Telemetry uses event IDs rather
than assuming an unfiltered callback delivery belongs to exactly one trial.
No existing test scheduling, resource declarations or exclusions are changed.

### Decision after the pilot

Retain all ten opt-in experimental views and the reproducible harness. Prioritize
identity-keyed detail offsets and budgeted excerpts for further evaluation:
they were the strongest measured candidates in this sample without losing
diagnostic correctness. Do not select by first-read bytes alone, replace full
diagnostics, or enable a new default footer. Existing failure-only preferences
were not beneficial for these already failure-dominated logs.

## Open questions

Two repeats and fixed admission order do not control all cache/scheduling
effects or establish statistical significance. Real repair outcomes,
uncalibrated native tool clipping, untouched-default baseline, native SDK
renderer, real multi-module/TFM/cancellation, legacy-report compatibility, and
interactive terminal widths remain unvalidated. Native SDK ownership,
release-branch/backport decisions, and downstream rollout remain out of scope
until a shipping change is selected. No claim is made that the pilot fully
satisfies #8827's proposed shipping acceptance criteria.

## Follow-up: default VSTest compared with MTP prototypes

The requested comparison is default VSTest with MSTest against MTP with the
identity/offset and bounded-excerpt prototypes. The combined prototype is a
separate arm, not an already-measured result. Run both against the same MSTest
source, rows, framework version, target framework, and diagnosis questions.
Preserve the unmodified VSTest default invocation and its full output; do not
give that baseline the previous pilot's MTP-specific identity ledger.

Measure agent correctness, provider tokens, reads and turns as well as output
bytes and producer overhead. The MTP index is an experimental projection, not
a shipping capability. Account for the reports and diagnostic store it needs.
The earlier MTP retry-extension scenario is not automatically equivalent to a
default VSTest run. Do not equate VSTest's outer command exit with the direct
MTP host's exit or infer shared identity from display names.

### Results: 2026-11-30

Sixteen contemporaneous diagnosis trials covered two common failure scenarios,
two repeats and four arms; each arm passed 4/4 exact diagnoses. VSTest used
`dotnet test Fixture.csproj --no-build` with default logging. The direct MTP
host opted into TRX, and all three MTP views were generated experimentally
from that report. This comparison therefore does not demonstrate a shipping
MTP index, and its TRX IDs are not framework UIDs.

| Arm | Input + output tokens | Change vs VSTest | Read calls | Turns | Retained diagnostic bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| Default VSTest | 596,423 | Baseline | 10 | 17 | 163,848 |
| MTP #7: offsets | 639,644 | +7.25% | 15 | 22 | 529,987 |
| MTP #10: excerpts | 510,230 | -14.45% | 11 | 19 | 532,233 |
| MTP #7 + #10 | 517,409 | -13.25% | 11 | 19 | 532,406 |

Retained diagnostic bytes include the unmodified console output and, for MTP,
the opt-in TRX, copied full-detail store, lookup and projection; they are not
a claim about the console stream alone. The extra artifact copies explain
much of the difference. Timings and provider accounting are in the harness
README and local summary, not interpreted as statistically robust speed or
cost rankings.

Both runners used the same fixture source and MSTest `5.0.0-dev`, `net10.0`
and SDK `12.0.100-alpha.1.26570.125`; loaded framework/adapter binary hashes
matched. VSTest used Test SDK/TestHost `17.14.1`, returned outer exit 1, and
the direct MTP `3.0.0-dev` host returned exit 2. The 12,000-byte observation
cap was imposed by the harness, not a measured native tool limit. Both arms
retained full logs for fallback.

The shared fixture source directly contains the failure messages, and agents
referenced it in 13 of the 16 trials. Thus correct diagnoses do not prove that
the output view alone supplied the answer. There were no repair, retry,
cancellation, crash, zero-test or multi-module cases, and two repeats cannot
establish a population-wide ranking. This result narrows the earlier
recommendation: the offsets-only arm did not beat default VSTest here;
excerpts and the combination are candidates for further realistic validation,
not evidence that they should be enabled by default.

The comparison's eight focused checks, 13 existing projection checks, console
audit and package/source audit were rerun successfully. The console audit
checked identity and cause association in all 16 real captures; the provenance
audit checked package and loaded-binary hashes. Original trajectories,
provider accounting and reproducible commands are indexed in
`eng\agent-output-benchmark\README.md` and the session-local
`files\agent-output-benchmark\comparison-raw` directory.

### Planned follow-up: default output on both platforms

The previous comparison did **not** compare default MTP with default VSTest.
Repeat the same two MSTest scenarios with default VSTest logging and an
unmodified MTP host, without optional reports, indexes or detail stores. If the
installed SDK supports it, also compare native MTP `dotnet test` separately
from the direct host. The VSTest and native SDK commands may use `--no-build`
to isolate test output; record the exact invocation and process exit.

Give each diagnosis agent the same unmodified captured output and full-log
fallback, but omit the fixture source from all workspaces to prevent the
previous source-literal shortcut. Measure correct diagnoses, actual model
tokens, reads, turns and emitted bytes. Label any harness-imposed clipping,
and do not treat absent reports or differing launcher exits as product defects.

### Results: default output on both platforms

The follow-up executed all three real runner paths: default VSTest logging,
the direct MTP host with no options, and native SDK MTP. Neither MTP path
enabled TRX, CTRF, retry, an index or a detail store. VSTest and native SDK MTP
used `dotnet test Fixture.csproj --no-build`; `--no-build` isolates test output
and does not customize the logger. Direct MTP invoked the built test DLL
without host arguments. Both platforms used the same six-test fixture,
MSTest `5.0.0-dev`, `net10.0`, and SDK `12.0.100-alpha.1.26570.125`.
VSTest's outer exit was 1; direct and SDK MTP each returned 2.

Twelve contemporaneous agent trials covered two scenarios, two repeats and
three runners. Captured streams and a harness-recorded parent exit were the
only evidence; no fixture source, reports or identity ledger were provided.

| Runner | Exact diagnoses | Input + output tokens | Change vs VSTest | Raw stdout bytes |
| --- | ---: | ---: | ---: | ---: |
| VSTest default | 3/4 | 626,253 | Baseline | 163,848 |
| MTP direct default | 4/4 | 550,199 | -12.14% | 163,158 |
| MTP SDK default | 4/4 | 591,810 | -5.50% | 166,333 |

These token totals do not represent equal-quality outcomes: one VSTest answer
encoded a row's backslash and newline literally rather than preserving the
actual row value. Its inner cause was correct; the original failed answer was
retained and not retried. The same row occurs in both MTP outputs, so this is
an observed agent error, not proof of a VSTest product defect.

The 12,000-byte first-read cap was imposed by the harness, not a measured
native tool limit; full logs were available to every agent. The fixture uses
intentionally large exceptions, and the sample is too small to establish a
general ranking. It is diagnosis-only and does not cover repair, retries,
zero tests, cancellation, crashes or multiple modules.

All 12 provider token records reconciled after native-event deduplication.
The output-only isolation and six focused self-checks passed; independent
count and source/package/loaded-binary/command audits each passed for all
12 captures. Original answers were regraded without modification. A preliminary
capture failed due to a harness argument-splitting error and is retained as
infrastructure evidence, not counted among the trials. Exact commands, raw
events, logs, provenance and regrade results are indexed in
`eng\agent-output-benchmark\README.md` and the session-local
`files\agent-output-benchmark\defaults-repro` directory.

## Follow-up: excerpts versus excerpts with offsets

The previous comparison used 510,230 tokens for #10 alone and 517,409 for
\#7 + #10, so #10 was 7,179 tokens (1.39%) lower in that sample. Both passed
4/4 diagnoses, but source was accessible and the difference is too small
and the sample too narrow to establish that offsets are unnecessary. The
combined arm also had lower reported provider nanoAIU; that is not a dollar
cost or evidence of a stable cost advantage.

Repeat the comparison without fixture source in any agent workspace. Include
unmodified direct MTP as a baseline, then #10 and #7 + #10 derived from the
same report, complete diagnostics and captured terminal evidence. Hold the
fallback constant between the candidates so the comparison concerns their
initial views; note that their JSON and JSONL formats also differ. Reuse
verified real captures of the row and wrapper scenarios, and investigate
whether existing built fixtures can provide additional short and mixed failure
scenarios without changing the product. Record every executed scenario and
any unavailable setup rather than treating plans as results.

The existing fixture can also produce a mixed long/short failure run and a
single short failure selected by `--filter`; this filters execution but does
not change the logger. Fresh captures confirmed the intended failing test
counts. Despite the test's `RetryThenPass` name, these captures do **not**
enable or exercise retries: the first-attempt failure is final in this run.
Together with the two earlier scenarios, these make four diagnosis cases.
Use four evaluator repeats per case and arm, reusing each of two independent
producer captures twice; evaluator repeats are not new test-host executions.

### Results: source-free comparison

The 48 contemporaneous evaluator trials covered four cases, four repeats and
three arms, with eight concurrent evaluators. All arms passed 16/16 exact
diagnoses; all original verdicts were reproduced with the same exact grader.

| Arm | Input + output tokens | Change vs default MTP | Reads | Turns | Retained diagnostic bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| Default MTP | 2,063,167 | Baseline | 32 | 63 | 432,560 |
| #10 excerpts | 2,157,600 | +4.58% | 52 | 80 | 1,438,992 |
| #7 + #10 | 1,917,453 | -7.06% | 42 | 73 | 1,439,544 |

Here the combined arm used 240,147 fewer tokens than #10 alone (-11.13%),
with lower consumption in 12 of 16 matched pairs. That reverses the earlier
small difference and does not establish a stable winner. Both candidate
arms used the same report, complete diagnostics and fallback, but #10's
initial view was JSON while the combined view was JSONL, so the difference
cannot be attributed solely to offsets.

| Case | Default MTP | #10 excerpts | #7 + #10 |
| --- | ---: | ---: | ---: |
| rows | 557,415 | 600,029 | 528,453 |
| wrapper | 584,671 | 545,070 | 458,719 |
| mixed | 591,484 | 590,155 | 517,092 |
| short | 329,597 | 422,346 | 413,189 |

Default MTP was lower for the short, unclipped case. The prototype byte
totals include optional TRX and copied full-detail artifacts; they are not
terminal bytes or directly consumed model bytes. Continue to evaluate the
combined view for large diagnostics and retain the unchanged default as a
serious baseline, especially for short output. An adaptive selection policy
is only an untested hypothesis, not a feature decision.

All 48 token records reconciled with provider shutdown accounting after
native-event deduplication. No source was present in the workspaces and no
source/parent-path reads were observed in the recorded tool calls; the
unsandboxed executor means that observation is not a confinement guarantee.
The 12,000-byte cap is harness-imposed, not a measured native tool limit.
The synthetic fixture, repeated captures and diagnosis-only tasks do not
establish real-world repair, retry, cancellation or multi-module behavior.
No shipping product was modified.

The existing source/package audits, 16 capture identity/cause/count
checks, source-free self-checks, synthetic accounting counterchecks and all
48 unchanged-answer regrades passed. The runner emitted a Node listener
warning but completed and shut down; the warning is not an omitted trial.
Exact commands and locally retained source, capture and event evidence are
indexed in `eng\agent-output-benchmark\README.md` and the session-local
`files\agent-output-benchmark\sourcefree-20261130` directory.

## Implementation investigation: combined index and diagnostics

The user selected the combined experiment for implementation. Its benchmark
projection is not an existing product protocol: it parses a completed TRX,
copies diagnostic bytes to a separate file, and supplies a JSONL index and a
local lookup helper. It uses TRX identifiers, not guaranteed framework UIDs.
The benchmark does not establish that enabling the projection by default is
better for short failures.

An initial design review considered adding an index and diagnostic sidecar to
the TRX producer. Do not treat this as implemented or as an approved design:

* The TRX streaming extractor caps individual fields at 1 MiB; TRX output is
  not necessarily complete diagnostics. A missing, truncated, or partial
  report must not look like a complete successful run.
* Retry post-processing selects and replaces artifacts by kind independently.
  An index and a separate byte store cannot be assumed to move, merge, or
  survive crash recovery together. Any implementation needs an atomic
  association or a self-contained artifact, validated through real retries.
* TRX test IDs describe test definitions, not necessarily distinct execution
  rows, and execution IDs are generated during report construction. A stable
  identity and explicit attempt/row association are required.
* A crash-recovery TRX can contain only recovered results; in-process crashes
  and cancellation can leave no report. A module report is not proof that
  every module in a logical run completed.
* The terminal reporter is vendored into the .NET SDK; modifying only the
  in-process host will not change native SDK output. Any cross-component
  rollout requires aligned shipping binaries and separately verified behavior.

CTRF's existing retry metadata is useful prior art but its captured diagnostics
are bounded too, so switching to CTRF alone would not satisfy the experiment's
complete-detail fallback. Compare a self-contained artifact with coordinated
sidecars, define their lifecycle and fallback, and prove the final consumer
reads the same bytes after retry and multi-module aggregation before choosing a
shipping boundary. Continue with opt-in behavior until a real adaptive policy
has been measured.

### Selected first shipping boundary

Implement an explicitly invoked `agent-trx` tool in the existing
`Microsoft.Testing.Extensions.TrxReport` package. It reads one completed TRX
and writes one self-contained UTF-8 JSONL file: a bounded failure index first,
followed by full diagnostic records from that TRX. Index rows carry byte ranges
into the same file. This is a report projection, not a replacement for the
terminal log or a claim that TRX retained every diagnostic.

The producer is the TRX extension; the consumer is an agent running the
MSTest/MTP test application with that extension registered. Validation uses
the repository's `3.0.0-dev` MTP/TRX packages and `5.0.0-dev` MSTest package,
`net11.0` on Windows with the SDK pinned by this branch. Existing output and
exit codes remain unchanged. The tool has no handshake, child process, retry
or cancellation authority over the test run; cancellation affects only its own
projection. It accepts a caller-selected final report, including a merged TRX
where applicable, and must not infer that other reports or modules completed.
An absent/invalid report fails explicitly; a report or projection never proves
that the original test process succeeded. The original process exit and terminal
log remain authoritative fallbacks.

The index identifies both TRX definition and execution IDs, records each row
independently, and includes explicit report-completeness and diagnostic-retention
uncertainty. It must not advertise TRX IDs as framework rerun UIDs. Because
the output is one file, a copy cannot separate byte offsets from their target;
because generation is explicit and occurs after report selection, no retry
postprocessor can independently relocate one half. Users must select the final
report for every module; this first boundary does not promise automatic logical
run aggregation, capture raw diagnostics discarded by TRX, or alter the
separately shipped SDK renderer.

| Requirement | Planned evidence | Surface |
| --- | --- | --- |
| Opt-in projection and unchanged normal run | Pack and run a real MSTest application with and without the tool; assert exits, report paths and absence of an index by default. | Direct MTP executable and its JSONL output; SDK renderer is unchanged. |
| Rows, offsets and excerpts | Parse a packed consumer's index and seek every range, asserting row identity, outcome, excerpt and diagnostic association for multiple distinct failures. | Inspect the actual UTF-8 JSONL with long and escaped text. |
| Input/fallback safety | Exercise missing, malformed, zero-failure, duplicate identity and cancellation cases without overwriting existing files. | Incomplete input and missing reports remain errors or explicitly unknown. |
| Retry/multi-module boundary | Use a selected final report and independent module reports; do not treat attempt reports as a reconciled whole. | No automatic retry or multi-module aggregation is claimed. |

This session owns implementation and evidence on the current main-based branch;
downstream SDK adoption, servicing/backports and promotion from opt-in require
separate decisions after this boundary is verified.

### Implementation observations

The production projection differs from the measured prototype: it uses a
512-byte excerpt rather than 256 bytes, and splits TRX `<Output>` XML into
JSON detail records rather than exposing the prototype's separate raw diagnostic
byte file. The trial's token savings therefore do not establish savings for this
implementation. The JSON detail records must be decoded and concatenated to
recover their XML; the original terminal log remains a fallback for long or
truncated diagnostics.

A direct invocation against a captured six-result TRX produced three distinct
failure records. A malformed TRX initially caused an unhandled process
exception. The tool now reports expected parse and file errors through the
platform output device with a nonzero exit, without publishing an index.

An initial full Release pack failed on a `System.Text.Json` dependency downgrade.
The projection instead reuses the platform's existing cross-target JSON writer.
The next pack exposed test-assembly errors on .NET Framework and analyzer
diagnostics; these were corrected before the successful pack below.

### Validation on 2026-11-30

The tested source was based on `9892cae32dedef87f95cf16a8472274bcb67b231`;
the tracked source patch SHA-256 was
`C412F801DA05A76FF851E77A780FB7037ED84C58087CA912CC38468904231388`.
Untracked implementation and tests had these SHA-256 hashes:

| File | SHA-256 |
| --- | --- |
| `AgentTrxTool.cs` | `B0F44B9AC3B1E1EB1DC659DA715C6F42C5D2267119A284BBF11956ED6271134B` |
| `AgentTrxToolTests.cs` | `9BAD17AEF54D82910F5235651683F9849BAFA33293B78C34D318B9513C856C8B` |
| `AgentTrxProjectionAcceptanceTests.cs` | `752F60EEA14DE9F3F51EAD4333FA3A4938FB42EE6F2DC45FF85C991E23DE7722` |

* `.\build.cmd -pack -c Release -bl`: exit 0, zero warnings/errors; package
  content and metadata validation passed. TRX package SHA-256:
  `C0E43FA4723264ADA43BA71990942AFF616ABE163985777591363EBA270EF01E`;
  platform package SHA-256:
  `EDC9F7FCF03913B3DE3B80D737C2791D7C64F32CD048E93B6A487616AAE768A6`.
* `.\.dotnet\dotnet.exe run --project test\UnitTests\Microsoft.Testing.Extensions.UnitTests\Microsoft.Testing.Extensions.UnitTests.csproj -f net10.0 -c Release --no-build --no-launch-profile -- --filter 'FullyQualifiedName~AgentTrxToolTests' --progress off`:
  exit 0, 11 executed and passed, none skipped.
* `.\.dotnet\dotnet.exe test --project test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj -c Release --no-build --filter 'FullyQualifiedName~AgentTrxProjectionAcceptanceTests' -p:UsingDotNetTest=true -p:ArtifactsTestResultsDir=artifacts\TestResults\Release\agent-trx-acceptance --show-test-results all`:
  exit 0, three independently discovered and executed cases passed:
  `AgentTrx_FailingRowsPreserveIdentityExcerptsAndSeekableDetails`,
  `AgentTrx_PassingReportProducesHeaderWithoutFailures`, and
  `AgentTrx_InvalidPathsDoNotCreateOrOverwriteOutput`. Their outer TRX recorded
  three passed, zero failed/skipped. The first case's real child run exited 2
  with two distinct failed rows and one passed test; the opt-in projection
  exited 0 and preserved their identities and associated details.
* The outer acceptance host used `net12.0`; its generated MSTest consumer used
  `net11.0`, package versions `MSTest/5.0.0-dev`,
  `Microsoft.Testing.Platform/3.0.0-dev` and
  `Microsoft.Testing.Extensions.TrxReport/3.0.0-dev`. Its restore used a fresh
  fixture-owned package cache and the Release shipping feed. SHA-256 of both
  the consumer's platform and TRX extension DLLs matched their respective
  `lib/net11.0` entries in those packages.
* The existing `HelpInfoAllExtensionsTests` help and info methods each passed
  for `net462`, `net10.0`, and `net11.0` with Release packed dependencies.
* The packed application projected a previously captured six-result report
  into a 66,914-byte JSONL file with three failures. Its initial index was
  2,915 bytes; the input TRX was 66,259 bytes. This measures bytes, not model
  tokens or task efficiency. No terminal layout was changed; the JSONL itself
  is the consumer surface.
* A targeted, buildable counterfactual changed only the indexed name to an
  empty string. In a separate worktree with the test retained, clean rebuilds
  and the same `Index_EmptyTestNamePreservesOtherFailures` selection produced
  green (1/1), red (1/1 failed: expected `named`, actual empty; exit 2), and
  restored green (1/1). This detects lost name association, not every possible
  omission or failure of the feature.
* A separate packed-consumer comparison retained the same acceptance test and
  replaced only `writer.WriteString("name", failure.Name)` with an empty
  string in the isolated worktree. Each state was packed using
  `.\build.cmd -pack -c Release -bl '/p:RestoreFallbackFolders=Q:\.tools\.nuget\packages'`
  with an isolated `NUGET_PACKAGES`. With the pinned SDK, the selection
  `dotnet test --project test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj -c Release --no-build --filter 'FullyQualifiedName~AgentTrx_FailingRowsPreserveIdentityExcerptsAndSeekableDetails' -p:UsingDotNetTest=true -p:ArtifactsTestResultsDir=artifacts\TestResults\Release\agent-trx-red --show-test-results all`
  executed one test: the correct package passed (exit 0), while the mutated
  package failed at the name assertion (exit 2; expected `row-alpha` and
  `row-beta`, actual two empty strings; zero skipped). Repacking the restored
  source and repeating the selection passed 1/1 (exit 0). The green and mutated
  TRX packages had SHA-256
  `479BD110535225539CFA22EACC64D68A5D43361B5D704ED43F371FDC9FA667BC`
  and `AD9652A49C3772CC9FCFDADEF0BAA216613D472E33F1262AEAA72E5BF9AF40CC`;
  their respective generated consumer extension DLLs matched their package's
  `lib/net11.0` asset hashes
  `A3CBF793904AB6903F120C78DA7DF971192CA229792160CF4F407422423BD249`
  and `5FF0615B922A377D33F97C67F8DF2BEDAB42C15B7988A2EF90584BEF86251472`.
  The mutated and restored consumer hashes were observed while their fixtures
  existed. The restored package SHA-256 was
  `633A997D2DB44E03C3CAF73C2AEBC0F1AEEA077C1D6B4A66A86FE0371AA8E3B1`;
  its consumer DLL again matched the `A3CB...` hash above. Green and restored
  runs used `agent-trx-green` and `agent-trx-restored` result directories
  respectively, otherwise the same selection and arguments. This is a targeted
  mutation, not a pristine baseline or proof of all failure paths.

The acceptance and unit assemblies use method-level parallelism; these cases
use per-test temporary result directories and read a shared, immutable built
consumer. They do not change process-wide environment or overwrite another
test's results. XML parsing checks cancellation between input reads, results,
index rows and detail chunks; cancellation while a single synchronous CPU or
filesystem operation is executing is not bounded by these checks. In-flight
cancellation and multi-module selection have not been independently exercised.
The feature remains opt-in and does not change SDK-rendered output or claim
automatic retries, module aggregation, or savings for the shipped projection.

### 2026-12-01: incomplete benchmark telemetry

Review found that the ten-arm summary could sum only the available trial
telemetry and report a misleading token saving. Token and billing totals now
require the corresponding metrics for every trial in the arm; a missing
baseline also makes token deltas unavailable. The separate source-free
summarizer already requires every trial's measurement.

With the regression test retained on parent
`f279af78d97ccf63aa8d00f6e4e21377a21bedb4`, the command
`node .\eng\agent-output-benchmark\reliability-self-test.mjs $scratch` used
a fresh task-owned scratch directory and exited 1: the
`summary-requires-complete-arm-telemetry` assertion expected null but got 90
input tokens after one of two trial logs was removed. With the fix and a fresh
scratch directory, the same command exited 0 with 9/9 cases passing, including
missing arm, missing baseline, and missing billing telemetry. No paid agent
trials ran. The earlier 60-trial run had all usage events reconciled; this fix
does not establish token savings for the shipped projection.

### 2026-12-01: shipped projection benchmark

> **Evidence limitation:** The historical results below used the pre-correction
> helper, not the runner committed in this revision, and cannot be reproduced
> from this revision without rerunning the benchmark. The historical run did not
> record the loaded TRX-report DLL hash, so its claimed match to the
> `3.0.0-dev` package is unverified. The figures are retained as reported; no
> new paid trials were run.

The prototype comparison did not measure the shipping format, so a separate
paired source-free benchmark ran the current packed `agent-trx` tool over
captured TRX reports. Each model pair received the exact same default MTP
terminal file, parent exit, prompt, fallback helper and grader. Only the
candidate workspace received the generated JSONL projection; the report stayed
outside the agent workspace. The report came from a separate capture of the
same fixture scenario. This controls the visible fallback but does not prove a
fully composed same-process workflow.

The first exploratory run instead paired each arm's own terminal capture.
Those captures differed in stream handling, so that run is excluded. The
corrected run had four scenarios, four repeats per scenario and arm, with two
independent producer captures per scenario reused twice: 32 model trials, with
peak eight-way concurrency. Both arms passed all 16 exact diagnoses; all 32
provider token records reconciled to shutdown accounting. Vally `0.9.0`,
Node `v27.0.0-alpha.0.0.0`, no model override, observed model
`claude-sonnet-5.5`. Capture source was
`9892cae32dedef87f95cf16a8472274bcb67b231`; the tool source was
`217a89d1bec1cf05166fd32b397c2f19ca28f1e1`. The loaded `net10.0`
TRX-report DLL hash was not recorded in the historical run, so a match to the
`3.0.0-dev` shipping package is unverified.

| Arm | Exact diagnoses | Input + output tokens | Change | Agent read calls | Turns |
| --- | ---: | ---: | ---: | ---: | ---: |
| Default MTP | 16/16 | 2,563,559 | Baseline | 46 | 77 |
| Shipped `agent-trx` | 16/16 | 2,468,424 | -3.71% | 60 | 90 |

| Scenario | Default MTP | Shipped `agent-trx` | Change |
| --- | ---: | ---: | ---: |
| rows | 750,434 | 702,805 | -6.35% |
| wrapper | 697,046 | 699,740 | +0.39% |
| mixed | 707,515 | 654,547 | -7.49% |
| short | 408,564 | 411,332 | +0.68% |

The 3.71% aggregate reduction is not a robust general saving: `agent-trx` used
more model read calls and turns, made 71 helper reads versus 27, returned
389,164 helper bytes versus 279,716, and was lower in only 7/16 matched pairs.
The short case was slightly worse in all four repeats; the mixed case had
large repeat-to-repeat swings. Four synthetic scenarios with four repeats are
insufficient to establish a reliable size-based policy. The 12,000-byte
observation cap was imposed by the harness, not measured from a native tool.
The runner emitted a Node listener warning but completed all trials and shut
down successfully.

Decision: retain the tool as opt-in. Do not make it the default in repository
agent instructions and do not add CI behavior; the small, mixed reduction does
not justify the extra retrieval turns. The existing
[`docs/mtp-for-agents.md`](../mtp-for-agents.md) procedure remains the
on-demand path for a report that is already available. Runner, exact command
shape and benchmark limitations are recorded in
[`eng/agent-output-benchmark/README.md`](../../eng/agent-output-benchmark/README.md);
raw events, answers and trajectories remain in task-owned session storage at
`files\agent-trx-shipped-benchmark\shipped-projection-1796122617689\results-1796122636821`.
