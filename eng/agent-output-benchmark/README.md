# Agent output retrieval experiments

Local, opt-in, diagnosis-only benchmark for issue #8827. Nothing here changes
shipping terminal output, defaults, public APIs, or production source.
The [decision record](../../docs/decisions/agent-output-experiments.md) owns
the research contract. Smaller producer text is **not** evidence of agent savings.

## Contract and arms

Each arm sees the same immutable terminal/report/identity evidence and can use
the same fallback. The exact expected answers live outside trial workspaces.
Ten arms: current agent-aware terminal; existing failure-only preferences;
additive index footer; index-first; CTRF failed-result query; TRX failed-result
query; JSONL identities/detail offsets; repeated-cause grouping; progressive
summary/index/detail; capped excerpts with explicit omissions.

All are harness projections, **not** implemented product features. CTRF/TRX
queries parse actual reports when available. TRX IDs are explicitly not promoted
to framework UIDs. Report absence requires ledger/detail fallback.
Grouping uses complete identical diagnostics, never just display names.

The initial helper payload has a **12,000-byte harness cap**, plus the clipping marker. Its marker
reports omitted bytes. This is intentionally not called the native host-tool
clipping threshold: that threshold remains uncalibrated. All raw evidence is
larger than the cap. `records` reports final outcomes; `detail UID OFFSET LENGTH`
supports bounded drilldown past large outer messages. `raw OFFSET LENGTH`
reads immutable terminal bytes. JSONL offsets address `details.bin`.
UTF-8 excerpts avoid splitting a scalar; JSON serialization escapes pipes,
backslashes, newlines and index-like sentinel text.

Three common real cases use a locally packed MSTest host: distinct failing rows;
large wrapper with actionable inner exception; retries retaining a final wrapper
failure while a transient test recovers. Self-tests separately cover partial,
aborted, zero/no failures, missing reports, duplicate display names and identity
collisions. These synthetic checks are not real cancellation/multi-module proof.
Corrupt or incompatible CTRF payloads explicitly request the same fallback.

## Reproduce on Windows

Prerequisites: the existing repository-pinned SDK, Node, installed Vally and a
supported authenticated native Copilot CLI. **No model is specified**: the
configured/default executor model is recorded from observed telemetry. No package
or tool installation is performed by the benchmark runner.

```powershell
$s = 'C:\path\to\task-owned\agent-output-benchmark'
$env:NUGET_PACKAGES = "$s\producer-cache"
# Bootstraps the pinned toolchain and packs the bounded producer graph.
.\build.cmd -pack -projects eng\agent-output-benchmark\Pack.proj /p:SkipUapTargetFramework=true
# The repo-wide shape audit can fail because this scoped pack omits classic UAP.
# Inspect that failure; it is infrastructure, not a negative test result.
# Pack.proj includes compatibility/UI payloads and the pack-time config generator.
# A previously bootstrapped SDK can execute the same scoped graph directly:
.\.dotnet\dotnet.exe msbuild eng\agent-output-benchmark\Pack.proj /restore /t:Build,Pack "/bl:$s\pack.binlog"
# Preserve the resulting shipping package closure in task-owned storage.
New-Item -ItemType Directory -Force "$s\shipping" | Out-Null
Copy-Item artifacts\packages\Debug\Shipping\*.nupkg "$s\shipping"
pwsh -NoProfile -File .\eng\agent-output-benchmark\capture.ps1 -Scratch "$s\capture" -Shipping "$s\shipping" -DependencyCache "$s\producer-cache"
pwsh -NoProfile -File .\eng\agent-output-benchmark\benchmark.ps1 -Scratch "$s\capture" `
  -InstalledVally 'C:\path\to\node_modules\@microsoft\vally' `
  -NativeCli 'C:\path\to\copilot.exe' -Runs 2
```

`capture.ps1` must use a **fresh output directory**, especially for the persisted
retry marker. It creates a separate consumer package cache, verifies resolved
shipping archive SHA-512 hashes, records loaded binary paths/SHA-256 hashes and
captures both baseline and existing failure-only CLI output. Package sources are
task-owned shipping/cache plus the repository's existing dotnet-public feed.
Keep producer and consumer caches separate. The host is invoked directly using
the pinned dotnet executable. Native SDK terminal rendering is **not validated**.
The separate PowerShell processes above contain the scripts' environment overrides.

`prepare.mjs SCRATCH real 2` generates JSON-as-YAML eval and experiment specs.
When the installed CLI/session-filesystem versions align, the standard path is:

```powershell
vally experiment run "$s\capture\real.experiment.yaml" --workers 10 --output-dir "$s\vally-results"
```

The recorded environment had two independent CLI-path blockers: bundled Copilot
rejected installed Node 27 alpha; installed native Copilot accepted the SDK but
its session filesystem requests escaped Vally's native-session log root.
`run-local.mjs` is an explicit fallback using the **same installed public Vally
CopilotSdkExecutor API**, omitting only optional native-session-file redirection.
It preserves raw SDK events, trajectories, local OpenTelemetry spans and
deterministic grader output. It runs all arms through one pool capped at ten
workers (60 trials at two repeats). It never replaces failed trials silently.
The runner does not use a mock executor or an LLM correctness judge.
The installed Vally CLI eval command also supports `--junit`; the API fallback
retains its native JSONL/trajectory format instead. Do not mistake a failed
CLI smoke validation or setup for an executed diagnosis.

`benchmark.ps1 -Mode synthetic` explicitly selects a labeled synthetic fallback;
never report that corpus as a real product run.

## Validation and results

```powershell
node eng\agent-output-benchmark\self-test.mjs
node eng\agent-output-benchmark\grader-self-test.mjs "$s\grader-checks"
node eng\agent-output-benchmark\reliability-self-test.mjs "$s\fresh-reliability-checks"
node eng\agent-output-benchmark\summarize.mjs "$s\capture" real 'C:\path\to\real-api-results-TIMESTAMP'
node eng\agent-output-benchmark\audit.mjs "$s\capture" 'C:\path\to\real-api-results-TIMESTAMP'
```

Self-tests protect final retries, identity/escaping, declared caps, UTF-8 bytes,
status distinctions and fallback. The exact grader rejects missing rows, wrong
module/cause, superseded failures, wrong completion and wrong exits.
`summary.json`/`summary.md` retain per-arm executed/pass/fail/infrastructure/timeout
counts, **actual** input/output/cache tokens, turns, reads, tool calls, raw provider
nanoAIU/premium-request cost when exposed, producer bytes and projection timing.
Input tokens already include cached input: do not add cache columns to input.
Unexposed currency costs are null, not zero. Read calls count observed read-tool
calls and shell commands containing explicit read operations; arbitrary shell
file I/O is not inferred.
Per-arm telemetry totals and token deltas are unavailable if any trial in the
arm lacks the corresponding metrics; partial totals are not comparable.
The reliability checks use a local fake executor, never an agent/model request.
They require a fresh scratch directory and verify failure handling, provenance,
and exact arm/scenario/repeat membership rather than row count alone.

Producer time is a single projection observation, not a statistically meaningful
microbenchmark. Repeated agent trials retain executor/model/case provenance;
do not rank a smaller but less correct arm as an improvement. This small pilot
does not validate repair, native SDK/IDE rendering, servicing branches,
multi-module/TFM aggregation, or every cancellation/legacy-report path.
Keep all unsuccessful attempts and raw traces alongside the final result.

### Observations from the recorded calibration

The six-test real fixture resolved MSTest `5.0.0-dev` and MTP/report extensions
`3.0.0-dev`, built using SDK `12.0.100-alpha.1.26570.125`, targeting `net10.0`.
Rows/wrapper/retry terminal captures were 56,955 / 25,402 / 51,653 bytes;
each exited 2 with the intended final failures, not infrastructure errors.
Retry consolidation retained six final tests, the recovered passing test and
its failed attempt. Full TRX retained the actionable inner messages.

For these intentionally very large exceptions, CTRF messages were truncated at
the reporter's diagnostic bound (16,421-character message including truncation
marker), and its short framework-provided stack did **not** contain the omitted
inner cause. The CTRF arm must therefore drill into the common full TRX/terminal
fallback. This is measured retention behavior, not a claim that CTRF always
loses inner exceptions. The identity ledger uses consolidated CTRF outcomes
and verified matching TRX IDs for this fixture; that identity equivalence is
not generalized to other frameworks.

Every arm, including baseline, has the same harness-generated identity ledger
as a fallback. Consequently this measures retrieval choices over a common
strong evidence interface, not a wholly unmodified out-of-box agent workflow.
Exact diagnostic grouping deliberately does not merge row-specific messages.
Two repeats and a fixed admission order do not control all cache/scheduling
effects or establish population-wide significance.

During the initial trial batch, an exact-grader defect sorted complete objects
using property insertion order and rejected one otherwise correct answer.
`grade.mjs` now sorts by the explicit identity tuple; the added property-order
self-test guards that fix. `regrade.mjs` reruns the same exact assertions against
all unchanged persisted answers, preserving original grader evidence in
`results-original.jsonl` and `originalGrader`. Regrading changes no model usage
and is not an agent retry.

The installed SDK also delivered each native event ID repeatedly during the
shared-client parallel run, inflating the uncorrected Vally adapter metrics.
`telemetry.mjs` deduplicates by actual native event ID (and rejects conflicting
duplicates); **all 60 trials reconcile exactly with the provider's final
shutdown token accounting**. Original raw deliveries/adapter metrics remain
preserved. Never use those uncorrected adapter totals for this run.

The completed 60-trial run wrote all results and shut down its executor, but the
SDK retained idle transport handles; its verified task-owned Node process was
then stopped. The delivered runner explicitly exits only after shutdown and
durable writes. A separate single-trial synthetic API smoke verified clean
exit 0 with this cleanup; it is not included in the measured real-product table.
The later malformed-CTRF fallback guard also was not exercised in those 60
trials; their immutable helper copies and original raw events remain retained.
Final runner/aggregation reliability corrections also postdate the measured
trials: shutdown errors now retain their artifact and force nonzero exit; the
driver binds a unique per-invocation result marker instead of choosing the newest
directory; summaries read source SHA from recorded provenance (null if unknown);
summary and audit reject duplicate, missing, or unexpected trial tuples. These
corrections were validated without paid agent trials, and summary/audit were
rerun over the retained 60 results. Earlier source archives/manifests remain
preserved alongside the updated reliability snapshot.

### Measured 60-trial pilot

All arms passed **6/6 exact diagnoses** after the property-order grader fix:
three identical tasks, two repeats, observed peak ten workers. The configured
default observed model was `claude-sonnet-5.5` (no model override).
Vally/API `0.9.0`, Copilot SDK `1.0.8`, native CLI `1.0.115-7`.
Totals below use unique provider events, including input-cache tokens once.

| Arm | Total input + output tokens | Change vs baseline | Read calls | Model turns |
| --- | ---: | ---: | ---: | ---: |
| 01 Current terminal | 1,464,071 | — | 24 | 40 |
| 02 Existing failure-only | 1,548,049 | +5.7% | 29 | 42 |
| 03 Additive footer | 1,394,781 | -4.7% | 26 | 38 |
| 04 Index-first | 1,276,591 | -12.8% | 28 | 40 |
| 05 CTRF query + fallback | 1,240,673 | -15.3% | 26 | 41 |
| 06 TRX query + fallback | 1,247,787 | -14.8% | 26 | 41 |
| 07 JSONL/detail offsets | 1,023,673 | -30.1% | 22 | 35 |
| 08 Exact diagnostic grouping | 1,528,871 | +4.4% | 30 | 42 |
| 09 Progressive disclosure | 1,320,239 | -9.8% | 30 | 44 |
| 10 Budgeted excerpts | 1,040,705 | -28.9% | 25 | 37 |

These are exploratory observations, not statistically established improvements.
JSONL/offsets reduced measured tokens and reads in this sample; budgeted excerpts
used slightly more tokens but lower reported nanoAIU than JSONL (cache/billing
mix matters). The additive footer **increased producer bytes** from 134,010
to 136,081 across the three tasks; its small observed retrieval difference is
not evidence for enabling an automatic footer. Existing failure-only output was
already close to the agent-aware baseline and did not improve this sample.

The result directory retains the full per-arm input/output/cache/billing/producer
table, exact unchanged answers, grader evidence, trajectories, raw native events
and local telemetry. `audit.mjs CAPTURE RESULT_DIR` verifies immutable evidence,
initial reads, exact diagnosis, accounting reconciliation and actual concurrency.

## Contemporaneous default VSTest comparison

The separate `comparison-*` scripts compare **new** captures and trials, not the
old 60-trial results. Two no-retry scenarios (three failing data rows and one
wrapper failure) run independently twice for each arm. VSTest's project uses
`dotnet test Fixture.csproj --no-build` with default logging and no report
extension. MTP runs its host directly with the optional TRX extension; #7
and #10 and the **new** combined arm are experimental projections from that
report. Their IDs are TRX test IDs, not framework UIDs. The default VSTest
workspace receives no TRX, index, detail store, or identity ledger.

For the run retained in the session's `files\agent-output-benchmark\comparison-raw`:
SDK `12.0.100-alpha.1.26570.125`, `net10.0`, Windows x64, MSTest
`5.0.0-dev`, MTP `3.0.0-dev`, Microsoft.NET.Test.Sdk/TestHost `17.14.1`,
TestPlatform.ObjectModel `18.12.0`. Source and loaded MSTest adapter/framework
binaries have matching SHA-256 across runners. VSTest outer exit was 1;
direct MTP exit was 2. Source, resolved package paths/hashes, loaded binaries,
environment, commands, full byte-preserving merged stdout/stderr and durations
are recorded for every run. NuGet content hashes and archive hashes differ for
some dependency packages; both, the cache metadata, and exact sources are
retained in `provenance-audit.json`, rather than treating them as identical.
The locally shipped MSTest/MTP archives do match the consumed archives.

Vally `0.9.0`'s Copilot SDK executor used the configured model
`claude-sonnet-5.5` without an override. Sixteen trials ran with observed peak
concurrency eight; every answer passed the exact grader, and each unique native
event accounting reconciled to provider shutdown. Cache is included in input.
Each arm below aggregates the same four tasks:

| Arm | Correct | Input | Output | Cache read / write | Reads / turns | NanoAIU | Diagnostic / all bytes | Process / projection ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Default VSTest | 4/4 | 592425 | 3998 | 469487 / 122896 | 10 / 17 | 39425270000 | 163848 / 188092 | 10204 / 0 |
| #7 offsets | 4/4 | 635008 | 4636 | 540079 / 94877 | 15 / 22 | 33766440000 | 529987 / 557750 | 7920 / 4294 |
| #10 excerpts | 4/4 | 506053 | 4177 | 426496 / 79511 | 11 / 19 | 28328910000 | 532233 / 559995 | 6270 / 4187 |
| NEW #7+#10 | 4/4 | 513263 | 4146 | 448547 / 64670 | 11 / 19 | 24808170000 | 532406 / 560168 | 6127 / 4122 |

Total input plus output changed +7.25%, -14.45%, and -13.25%, respectively,
versus VSTest. All diagnostic bytes count terminal, TRX, detail store, lookup
and projected index/excerpts, not just the first view. All bytes additionally
include process metadata, loaded-binary instrumentation, shared fixture source,
and observation helper/arm files. These are final retained sizes, not a count
of overwritten instrumentation writes or duplicate copies of a file. Process times include
the different host-launch mechanisms and, for MTP, TRX generation; projection
time includes spawning the PowerShell TRX parser. These are exploratory
measurements, not comparable CPU benchmarks or statistically significant
rankings. Premium-request cost was 4 per arm; USD cost was unavailable.
Read counts recognize observed read tools and shell operations, not opaque I/O.

Both runners received the same `Fixture.cs`, which contains the actual failure
messages: agents referenced it in 13 of 16 trials (14 tool calls). Thus a correct
answer is not proof that retrieval alone supplied the answer. Full raw logs and per-event
fallback calls remain available; actual helper detail calls occurred twice in
the offsets arm. The initial VSTest observations were actually clipped at
12,000 bytes by the **harness**, with full logs retained. No native tool-output
truncation was observed in the retained telemetry. No source repair, actual
cancellation/crash/zero-test behavior, multi-module runs, or statistical
significance was established.

Self-check and reproduction (use a **fresh** output folder and adjust paths):

```powershell
$root = 'C:\path\to\task-owned\agent-output-benchmark'
$s = "$root\comparison-fresh"
$vally = 'C:\path\to\node_modules\@microsoft\vally'
$cli = 'C:\path\to\copilot.exe'
pwsh -NoProfile -File eng\agent-output-benchmark\comparison-capture.ps1 -Scratch $s -Shipping "$root\shipping" -DependencyCache "$root\producer-cache"
node eng\agent-output-benchmark\comparison-prepare.mjs $s
node eng\agent-output-benchmark\comparison-console-audit.mjs $s
node eng\agent-output-benchmark\comparison-provenance.mjs $s
node eng\agent-output-benchmark\comparison-self-test.mjs $s
$env:TEMP = "$s\runtime"; $env:TMP = $env:TEMP; $env:COPILOT_CLI_PATH = $cli
node eng\agent-output-benchmark\comparison-run.mjs $s $vally
$r = (Get-Content "$s\result-marker.txt" -Raw).Trim()
node eng\agent-output-benchmark\comparison-summary.mjs $s $r
node eng\agent-output-benchmark\comparison-regrade.mjs $s $r
```

The paid run is not invoked by self-checks. On the recorded run, console audit,
package/source audit, eight focused grader/isolation checks, the 13 existing
projection checks, eight reliability checks, and 16 unchanged-answer regrades
all passed. Results and accounting: `comparison-results-1796057798014\summary.json`,
`measured-trials.json`, `regrade-audit.json`, and each trial's
`raw-sdk-events.jsonl` and `trajectory.json`; capture and package evidence:
`provenance.json`, `provenance-audit.json`, `console-audit.json`, and
`captures\`. One failed agent write outside its workspace targeted a nonexistent
task-owned path; the agent then wrote its answer in the correct workspace.

## Default VSTest versus unmodified MTP

The follow-up uses fresh runs of the **same fixture and two scenarios**, but
agent workspaces contain only the full raw stdout/stderr, an observation
helper, and harness-recorded parent exit. They contain no source, report,
index, or ledger. The three separate default invocations are:

- VSTest: `dotnet test Fixture.csproj --no-build` with VSTest selected and
  its default console logger.
- Direct MTP: `dotnet AgentOutputBenchmarkFixture.dll`, with **no host options**.
- SDK MTP: `dotnet test Fixture.csproj --no-build`, with `global.json`
  selecting `Microsoft.Testing.Platform` and its natural SDK rendering.

`--no-build` is a build-related option, not literally an option-free command.
None uses a reporter, retry or report extension. MTP's transitive package
closure includes telemetry and TRX **abstractions**, but not the TRX, CTRF or
retry extension assemblies; no report is produced. All three are independently
built in fresh directories using the pinned SDK `12.0.100-alpha.1.26570.125`,
`net10.0`, Windows x64, MSTest `5.0.0-dev`, MTP `3.0.0-dev`, and
VSTest Test SDK/TestHost `17.14.1`. Source and MSTest binary hashes match the
previous comparison. Full dependency archive, resolved-path, assembly, per-run
environment and command evidence is in `provenance.json` and
`provenance-audit.json`. VSTest exited 1, direct MTP exited 2, and SDK MTP's
outer `dotnet test` exited 2; these are distinct process contracts.
The unchanged fixture's test initialization records loaded assemblies in a
local metadata file on each test; its instrumentation cost is included in each
process time and does not add to stdout.

The **new** 12 Vally/Copilot trials used configured `claude-sonnet-5.5` with
no model override, two repeats of both scenarios per arm and peak concurrency
six. The table totals the same four tasks per arm; cache is already included
in input. Raw stdout is the actual default producer output, not a projection
or report. All captured stderr streams were empty.

| Arm | Correct / graded | Input | Output | Cache read / write | Reads / tools / turns | NanoAIU | Raw stdout bytes | Process ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| VSTest default | 3/4 | 621838 | 4415 | 501337 / 120457 | 9 / 15 / 18 | 39551420000 | 163848 | 10721 |
| MTP direct default | 4/4 | 546419 | 3780 | 426669 / 119710 | 9 / 12 / 16 | 37982190000 | 163158 | 4675 |
| MTP SDK default | 4/4 | 587391 | 4419 | 481853 / 105496 | 10 / 13 / 17 | 35619930000 | 166333 | 8923 |

Total input plus output was 626253, 550199, and 591810 respectively
(-12.14% and -5.50% against VSTest). **Correctness differs**, so these are
not equal-quality efficiency estimates. On the three task/repeat pairs all
arms answered correctly, totals were 487753, 411942 and 452420 tokens
(-15.54% and -7.24%); this post-hoc subset is also too small for inference.
VSTest's failed answer represented the escaped newline and backslash literally
in one data-row identity, although it gave the correct inner cause. That
incorrect answer and its original grader failure are retained, not retried.

All 12 provider token records reconciled after native event-ID deduplication.
Premium-request cost was 4 per arm; currency cost was unavailable. The helper
clipped each first observation at a **12,000-byte harness cap**; all complete
logs remained available and no native tool truncation was observed in the
retained telemetry. Agents inspected and condensed the actual full logs.
Read counts cover recognizable tools and shell operations, not opaque I/O.
Timings are wall times with different launch mechanisms, not CPU benchmarks.
The source-free prompt prohibits searching outside workspaces; no source or
ledger reads were observed. One agent created and removed a task-owned
placeholder outside its trial directory before writing the correct answer.
This is diagnosis-only: no real repair, retry, crash, cancellation, zero-test,
or multi-module behavior was evaluated.

Reproduce on Windows, using a fresh `$s`. The `default-run` command makes paid
model calls and returns nonzero for an incorrect diagnosis as well as an
infrastructure error; inspect persisted verdicts to distinguish them.

```powershell
$root = 'C:\path\to\task-owned\agent-output-benchmark'
$s = "$root\defaults-fresh"
$vally = 'C:\path\to\node_modules\@microsoft\vally'
$cli = 'C:\path\to\copilot.exe'
pwsh -NoProfile -File eng\agent-output-benchmark\default-capture.ps1 -Scratch $s -Shipping "$root\shipping" -DependencyCache "$root\comparison-raw\packages"
node eng\agent-output-benchmark\default-prepare.mjs $s
node eng\agent-output-benchmark\default-provenance.mjs $s "$root\comparison-raw"
node eng\agent-output-benchmark\default-count-audit.mjs $s
node eng\agent-output-benchmark\default-self-test.mjs $s
$env:TEMP = "$s\runtime"; $env:TMP = $env:TEMP; $env:COPILOT_CLI_PATH = $cli
node eng\agent-output-benchmark\default-run.mjs $s $vally
$r = (Get-Content "$s\result-marker.txt" -Raw).Trim()
node eng\agent-output-benchmark\default-summary.mjs $s $r
node eng\agent-output-benchmark\default-regrade.mjs $s $r
```

In the recorded `files\agent-output-benchmark\defaults-repro` directory,
the source/package audit, 12 console identity/cause checks, 12 final-count
checks, six focused self-checks, and regrading of all 12 original verdicts
passed. `default-results-1796059101268\summary.json`,
`measured-trials.json`, `regrade-audit.json`, raw events, trajectories and
`captures\` retain the result. A preliminary direct-host capture under
`defaults-20261130` failed because the harness split its single argument;
that launch was infrastructure failure, was corrected, and is not included in
the 12 trials. The prior 16 prototype trials remain unchanged.

## Source-free MTP excerpt/offset follow-up

This follow-up compares unmodified direct MTP output against #10 excerpts and
#7 + #10 excerpts/offsets. Unlike the earlier comparison, no agent workspace
contains fixture source. The two prototype arms share the **same** real MTP
capture, TRX, terminal, diagnostic store, lookup and fallback; only their
initial views differ. The combined view also uses JSONL rather than the
excerpt view's JSON object, so this is not a pure one-field offset ablation.
The default arm receives only its actual unmodified terminal output and
harness-recorded parent exit, with no report or diagnostic store.

The original row/wrapper captures are reused after package, source, binary
and output audits. Two fresh direct-host captures per arm add a mixed long
and short failure and a short-only case. The latter uses `--filter` solely
to select one test. Both use `BENCH_CASE=retry` for fixture behavior but **do
not enable the Retry extension**: the first-attempt failure is final. All
capture runs exit 2 with intentional test failures.

| Case | Executed | Failed | Why |
| --- | ---: | ---: | --- |
| rows | 6 | 3 | Large diagnostics, distinct escaped row identities. |
| wrapper | 6 | 1 | Large outer exception, actionable inner cause. |
| mixed | 6 | 2 | Long nested exception and a short first-attempt failure. |
| short | 1 | 1 | Ordinary short diagnostic below the observation cap. |

Four evaluator repeats per case/arm yield 48 trials. Each of the two product
captures per case is reused twice; these are separate model trials, not
four independent product captures. Initial observations have a 12,000-byte
harness cap, not a measured native tool limit. The full terminal is always
available. For candidates, enabling the optional TRX reporter produces
different terminal output and additional files; neither candidate is a
shipping index. Old candidate captures combined stdout/stderr; fresh captures
recorded them separately and confirmed empty stderr.

The package and loaded-binary provenance is audited against both old capture
roots, and the fresh capture checks the same framework, adapter and MTP
binary hashes before using those existing builds. Per-capture terminal
checks verify identity/cause association and final counts; per-report checks
independently verify identity/cause association. Trial self-checks enforce
the evidence-file allowlist, equal expected answers and candidate fallback,
explicit excerpt omissions, clipping behavior, and grader rejection of wrong
answers. Process exits are distinct from evaluator and grader exits.

Reproduce with fresh scratch storage after running both earlier capture
procedures; this command sequence executes paid evaluator requests:

```powershell
$root = 'C:\path\to\task-owned\agent-output-benchmark'
$s = "$root\sourcefree-fresh"
$vally = 'C:\path\to\node_modules\@microsoft\vally'
$cli = 'C:\path\to\copilot.exe'
node eng\agent-output-benchmark\default-provenance.mjs "$root\defaults-repro" "$root\comparison-raw"
node eng\agent-output-benchmark\comparison-provenance.mjs "$root\comparison-raw"
node eng\agent-output-benchmark\comparison-console-audit.mjs "$root\comparison-raw"
pwsh -NoLogo -NoProfile -File eng\agent-output-benchmark\sourcefree-capture.ps1 -Scratch $s -Defaults "$root\defaults-repro" -Comparison "$root\comparison-raw"
node eng\agent-output-benchmark\sourcefree-prepare.mjs $s "$root\defaults-repro" "$root\comparison-raw"
node eng\agent-output-benchmark\sourcefree-self-test.mjs $s
node eng\agent-output-benchmark\sourcefree-accounting-self-test.mjs $s
$env:TEMP = "$s\runtime"; $env:TMP = $env:TEMP; $env:COPILOT_CLI_PATH = $cli
node eng\agent-output-benchmark\sourcefree-run.mjs $s $vally
$r = (Get-Content "$s\result-marker.txt" -Raw).Trim()
node eng\agent-output-benchmark\sourcefree-summary.mjs $s $r
node eng\agent-output-benchmark\default-regrade.mjs $s $r
```

`sourcefree-run.mjs` returns nonzero for an incorrect answer as well as an
infrastructure error; inspect persisted verdicts. The summary audits exact
trial membership, immutable evidence, first helper observations, provider
accounting, and possible source/parent-path references. Tool trace inspection
is not an access-control boundary: the command sandbox is off. Raw events,
trajectories and the unchanged original answers remain in the result folder.

### Results

The 48 source-free trials completed with eight concurrent evaluators; all
three arms passed 16/16 exact diagnoses. The prior 16-trial comparison's
#10-only advantage did **not** recur:

| Arm | Correct | Input + output tokens | Change vs default MTP | Reads | Turns | Retained diagnostic bytes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Default MTP | 16/16 | 2,063,167 | Baseline | 32 | 63 | 432,560 |
| #10 excerpts | 16/16 | 2,157,600 | +4.58% | 52 | 80 | 1,438,992 |
| #7 + #10 | 16/16 | 1,917,453 | -7.06% | 42 | 73 | 1,439,544 |

The combined view used 11.13% fewer tokens than #10 over the 16 matched
tasks and was lower in 12 of those pairs. This is a small, deliberately
constructed diagnosis workload; the format difference and ordinary model
variation prevent attributing the difference to offsets alone.

| Case | Default MTP | #10 excerpts | #7 + #10 |
| --- | ---: | ---: | ---: |
| rows | 557,415 | 600,029 | 528,453 |
| wrapper | 584,671 | 545,070 | 458,719 |
| mixed | 591,484 | 590,155 | 517,092 |
| short | 329,597 | 422,346 | 413,189 |

On the short case, default output was not clipped and used fewer tokens than
either prototype. A policy that switches by diagnostic size has **not** been
implemented or tested. Retained diagnostic bytes include the optional TRX,
duplicated details, lookup, initial view and terminal output for prototypes;
they are not all model-consumed bytes or native default-output sizes.

All 48 unchanged answers were regraded successfully. Provider usage was
reconciled independently for all trials after deduplicating 68,509 repeated
event deliveries; the input count includes cached input once. No native
tool-output truncation or source/parent-path reads were observed in the tool
traces. The Node runner emitted a `MaxListenersExceededWarning`, but recorded
all 48 results and shut down successfully; accounting reconciled. The focused
source-free and accounting self-checks passed, including a synthetic detection
of source access and modified or missing evidence; those self-checks are not
paid trials.

The retained evidence is under
`files\agent-output-benchmark\sourcefree-20261130`, including
`capture-audit.json`, `extra-captures.json`,
`sourcefree-results-1796060294528\summary.json`,
`measured-trials.json`, `regrade-audit.json` and the raw per-trial events and
trajectories. These are local session artifacts, not published links.

## Shipped `agent-trx` projection comparison

This follow-up tests the shipping JSONL format, not the earlier prototype
sidecar. It runs the packed `agent-trx` tool over captured TRX files, then
compares its index/detail retrieval with direct MTP output. Each pair receives
the **same default terminal file**, process exit, prompt, fallback helper and
exact grader; only the candidate also receives the projection. The report is
kept outside the agent workspace. Four scenarios use four model trials each,
reusing two independent producer captures per scenario twice.

> **Evidence limitation:** The historical results below used the pre-correction
> helper, not the runner committed in this revision. They cannot be reproduced
> from this revision without rerunning the benchmark. That run did not record the
> TRX-report DLL hash, so its claimed match to the `3.0.0-dev` package is
> unverified. The figures are retained as reported; no new paid trials were run.

Run against the existing source-free fixtures and a copied Release host whose
TRX-report DLL matches the packed `3.0.0-dev` package:

The runner selects the repository-local `dotnet` executable by platform. The
end-to-end instructions below document Windows only (PowerShell and
`copilot.exe`); non-Windows execution has not been validated.

```powershell
$root = 'C:\path\to\task-owned\agent-output-benchmark'
$evidence = "$root\sourcefree-20261130"
$task = "$root\agent-trx-shipped-benchmark"
$toolHost = "$task\tool-host"
$vally = 'C:\path\to\node_modules\@microsoft\vally'
$cli = 'C:\path\to\copilot.exe'
$env:TEMP = "$task\runtime"; $env:TMP = $env:TEMP; $env:COPILOT_CLI_PATH = $cli
node eng\agent-output-benchmark\benchmark-shipped-projection.mjs $evidence $task $toolHost $vally $cli
```

The script records the capture revision, checkout revision, TRX-report DLL
hash, report hashes, projections, raw events, trajectories, exact grader
results and provider-accounting reconciliation under a timestamped output
directory. A checkout revision does not prove which source produced the
copied DLL; verify the DLL against the intended packed build separately. It
uses the configured default model, not a model override. The recorded run used capture revision
`9892cae32dedef87f95cf16a8472274bcb67b231`, tool revision
`217a89d1bec1cf05166fd32b397c2f19ca28f1e1`, Vally `0.9.0`, Node
`v27.0.0-alpha.0.0.0`, and observed model `claude-sonnet-5.5`. The historical
run did not record the loaded `net10.0` TRX-report DLL SHA-256, so a match to
`Microsoft.Testing.Extensions.TrxReport.3.0.0-dev.nupkg` cannot be verified.

### Results

Both arms passed all 16 exact diagnoses; all 32 token records reconciled with
provider shutdown accounting. The runner reached eight concurrent evaluators
and completed with no shutdown error.

| Arm | Correct | Input + output tokens | Change vs default | Agent read calls | Turns |
| --- | ---: | ---: | ---: | ---: | ---: |
| Default MTP | 16/16 | 2,563,559 | Baseline | 46 | 77 |
| Shipped `agent-trx` | 16/16 | 2,468,424 | -3.71% | 60 | 90 |

| Case | Default MTP | Shipped `agent-trx` | Change |
| --- | ---: | ---: | ---: |
| rows | 750,434 | 702,805 | -6.35% |
| wrapper | 697,046 | 699,740 | +0.39% |
| mixed | 707,515 | 654,547 | -7.49% |
| short | 408,564 | 411,332 | +0.68% |

The candidate used more helper reads (71 versus 27) and returned more helper
output bytes (389,164 versus 279,716); it was lower in only 7 of 16 matched
pairs. The short case was consistently slightly worse; the mixed case varied
substantially between repeats. The first exploratory run used different
terminal captures for the two arms and is excluded from these results. The
paired run controls terminal bytes, but the report was captured separately for
the same fixture scenario. These four synthetic cases and four repeats are too
small and variable to establish a dependable saving or a size-based policy.
The 12,000-byte helper cap is a harness limit, not a native tool limit. The
executor emitted a `MaxListenersExceededWarning`, but all trials completed,
accounting reconciled and shutdown succeeded.

After this run, the runner was corrected to mark clipped terminal reads, record
the tool DLL hash instead of treating the checkout revision as binary
provenance, and handle fixture manifests with a different number of trials.
The results above reflect the original captured helper, not a rerun with those
corrections, and cannot be reproduced from the committed revision without
rerunning.

Decision: keep `agent-trx` opt-in and do not add default repository-agent
instructions or CI behavior. Existing documentation remains the on-demand
usage path when an MTP TRX report is already available.
