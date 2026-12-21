# Flaky reproduction and polluter search: research and decisions

Status (2026-12-21): the sample prototype was promoted into the experimental
`Microsoft.Testing.Extensions.Reproduction` package, backed by a new experimental
platform capability. The sections before
[Promotion to an MTP extension](#promotion-to-an-mtp-extension) describe the
sample and are kept as the record of what was tried.

## Problem and contract

Explore a single per-process recipe, recorded during ordinary execution and
written only on failure, followed by explicit replay and on-demand polluter
search. This is a feasibility prototype, not a shipping CLI or compatibility
commitment. No existing production settings or public APIs change.

The prototype lived in `samples/public/FlakyRepro` (removed when it was promoted;
see [Promotion to an MTP extension](#promotion-to-an-mtp-extension) and commit
`d57ea45` for the last sample revision). An MTP data consumer owns
the in-memory test-node timeline. One completed host invocation writes at most
one recipe, containing all terminal results and failed UIDs. No environment
values, test arguments, exception messages, or arbitrary command lines are
captured; the sample's names are static parameterless method names, not a safe
general-purpose display-name policy. Monotonic receive timestamps describe observation, not exact framework
execution timestamps. Module content hash prevents silent replay against new
tests. Failed/error/timeout results count as failures; incomplete timelines
cannot be replayed. A successful normal invocation writes no recipe.

Replay accepts data, never an executable or command from the recipe. It launches
the current sample binary in a fresh process, uses MTP's UID filter, and checks
the actual observed order, executed identities, outcomes, and exit code.
The sample deliberately uses one class, assembly-level no-parallelization and
MSTest's by-name ordering. Explicit arbitrary-order selection, random-order
subset replay, partitioning and sharding are unsupported, not approximated.
The recipe labels these limits. Exit codes (superseded 2026-12-20 by R13):
replay that fails again with identical prefix outcomes returns 2; inconclusive
or divergent evidence returns 40; invalid input 41; exhausted budgets or
deadlines 42; infrastructure failures, including a child that did not execute
exactly the selection, 43.

Search first establishes that the target passes alone and fails after its
executed prefix (skipped tests are never candidates). It tests both halves when
necessary and retains order. It then requires interleaved controls: pair
fails, standalone passes, pair fails again, with the candidate behaving as
recorded (superseded 2026-12-20 by R2 and round 2). If neither half fails,
it reports multi-test interaction, non-monotonicity or nondeterminism, not a
polluter.
A passing prefix is not evidence of a timing bug: report non-reproduction,
without asserting a timing cause. A run budget and overall/per-child
deadline bound the number and duration of fresh host processes.

## Research and experiments

### 2026-12-13: existing contracts

- `TestExecutionManager.Utilities.cs` seeds Fisher-Yates shuffling. Applying the
  same seed to a smaller selection does not preserve the original order.
- `TestExecutionManager.SourceExecution.cs` and `.Runner.cs` already support
  `OrderTestsByNameInClass`. Restricting the sample to one class makes filtered
  alphabetical replay feasible without adding a production selector.
- `CustomReportExtension` demonstrates `IDataConsumer` and
  `ITestSessionLifetimeHandler` registration through a composite factory.
  This is sufficient to prove platform-level capture without MSTest hooks.
- [detect-test-pollution](https://github.com/asottile/detect-test-pollution)
  establishes passes-alone/fails-with-group before bisection and double-checks
  the pair. Its single-polluter assumptions do not prove arbitrary subset
  monotonicity.
- [pytest-randomly](https://github.com/pytest-dev/pytest-randomly) controls both
  ordering and random state. MSTest's test-order seed alone cannot reproduce
  arbitrary random data or thread scheduling.
- Build bootstrap initially rejected duplicate `-restore -build` supplied by
  `build.cmd`, then rejected ambiguous `-p:`. Use `build.cmd -pack -projects ...`
  with `/p:` properties. Neither invocation established build evidence.

## Alternatives and decision

No change: the existing seed banner helps only when discovery and scheduling
stay identical. TRX post-processing would be simpler, but cannot prove
in-memory capture or framework-independent start notifications.

Chosen: a sample MTP extension plus a same-binary orchestrator. This is
reversible, consumes shipping packages, and avoids prematurely making new
schema, replay and scheduler APIs permanent. Capture and replay are separate:
the production direction should be platform-owned capture with a
framework-advertised ordered-replay capability and presence-aware support.

Rejected for this experiment: changing the MSTest scheduler or MTP core before
proving the oracle and search failure modes. The sample does not implement
`dotnet test --repro`; it implements the proposed switches on its test-host
executable. Integrating SDK/server-mode transport requires separate contracts.

## Validation and demonstration

| Requirement / risk | Automated E2E evidence (current `validate.ps1`) | Rendered check / gap |
| --- | --- | --- |
| One recipe for multiple failures; none for success | 10 observed records, 9 executed tests, 4 failures, 5 passes, 1 skip; one recipe, one `Repro:` line. A success case writes nothing. | Actual terminal recipe line |
| Replay preserves executed identity/order and failure | The printed `Repro:` command runs verbatim and exits 2. Reversed `--filter-uid` arguments still run in name order. Swapped or unknown prefix or target identities exit 43; prefix divergence exits 40. | Terminal result and replay status |
| Find one polluter; reject joint dependency and non-reproduction | Both victims find `C_Polluter` with exactly 8 probes; the printed two-test command runs verbatim. Joint dependency, fails-alone, non-reproduction and disagreeing scripted controls exit 40. | 80-column terminal (pre-round-1 wording; see below) |
| Privacy and malformed/unsupported recipes | JSON excludes assertion messages. Ambient runsettings are rejected in both casings without exposing values. Table-driven corruption cases, invalid paths and numbers, and write errors are executed. | Nonvisual |
| Budgets, deadlines and cleanup | Run budget exhausted (42). The deadline kills a live child (PID verified gone, 42). No probe temp directory or process remains. | Nonvisual |
| Retry, shards, process isolation, IDE and SDK pipe | Not implemented | Explicit integration gap |

Experiments and independent review dispositions are updated below as executed.

### 2026-12-13: two independent adversarial reviews

Both agents reviewed the decision record and all executable prototype sources
read-only; they did not execute or publish reviews. Their evidence was static
and predated the fixes and executed validation below.

| Reviewer / finding | Disposition |
| --- | --- |
| Rubber-duck: invalid-data exceptions and invalid numeric/access input escape exit 3 | Fixed: explicit typed exception mapping and `TryParse`; exercised malformed JSON, schema/hash rejection and numeric overflow. |
| Code-review: invalid numeric/access input escapes exit 3 | Same fix; independent agreement. |
| Rubber-duck: skipped prefix prevents replay | Fixed: validate complete skipped records and allow them in prefix observations; target must actually pass/fail. Kept skipped entries for exact selection/order, rather than removing them silently. |
| Rubber-duck: recipe I/O masks host exit | Fixed: explicit warning preserves host exit; atomic create-new write and cleanup avoid truncated final recipes. Child observation I/O still fails the oracle. |
| Code-review: ambient runsettings triggers an incompatible controller relaunch | Fixed conservatively: reject ambient MSTest/runsettings inputs without printing values; no relaunch-capable configurations accepted. |
| Rubber-duck: hash covers only main DLL | Fixed: bind copied dependency DLLs, deps/runtimeconfig, fixed and automatic testconfig files, plus runtime version. TOCTOU and full environment equivalence remain unproven. |
| Rubber-duck: metadata is hardcoded | Scope decision: fields describe the explicitly restricted sample, not inferred scheduling capabilities. Fixed config and observed order are checked; a shipping producer must derive settings. |
| Rubber-duck: missing start can look like zero-duration execution; overlap not reported | Fixed missing-start validation. Receive timestamps still do not prove execution overlap; removed any promise of reporting concurrency from this serial sample. |
| Rubber-duck and code-review: different errors can count as original failure | Distinguish error/timeout states and reject them as search targets. Exact assertion fingerprints remain unimplemented; a confirmed pair means sampled target failure, not the identical defect or unique cause. |
| Rubber-duck: one observation can be flaky; hidden 30-second child cap | Retain sampled inference with independent final pair confirmation, explicit inconclusive branches and documented cap. Statistical confirmation is deferred, not claimed. |
| Both: deadline/drain/parent-interruption cleanup incomplete | Bound wait and discarded-output drains; Ctrl+C cancels the owned process tree and joins it with a separate cleanup deadline. Forced parent termination, leaked descendants and externally held files remain unproven. |
| Rubber-duck: display names can expose row arguments; child errors print output | Child output is drained to `Stream.Null` and never echoed (regressed during round 1 by a stderr tail in error messages; removed again in round 3, RRR3). This sample has only static parameterless test names. Shipping schema needs sanitized identity; parameterized rows are out of scope. |
| Rubber-duck: crash/abnormal termination incomplete | Explicit limitation: capture finalizes only after the host returns. No crash-resilient journal claimed. |
| Rubber-duck: quadratic indexing and unreadable oversized outputs | Fixed dictionary indexing and matching 10000-entry / 4-MiB bounds with explicit errors. Large-run performance remains unmeasured. |
| Both: validation was planned, not executed | First executed stable-package run: 8 reported nodes, 7 executed tests, 3 failed, 4 passed, 1 skipped; one recipe. `validate.ps1` then passed 39 assertions over normal, success, replay, both victims, joint dependency, budgets, invalid input, zero selection and write failure. Later additions are revalidated below. |

### Isolation and lifecycle preflight

The sample uses MSTest on net10.0, `[assembly: DoNotParallelize]` and a single
class: scheduling is off, one test at a time. `C_Polluter` deliberately writes
the static Boolean read by `E_Victim` and `F_AnotherVictim`; `B_FirstIngredient`
and `D_SecondIngredient` write the pair read by `G_JointVictim`. This is the
intentional order-dependent defect, not a parallel race or a production change.
Every probe owns a fresh process, so no reset hook hides pollution.
The extension list/index is protected across bus callbacks. Each search owns
one uniquely named temporary directory and deletes only that directory after
joining its process. The validation script alters one environment value and
restores its exact previous value in `finally`.

### Executed packed-consumer validation

Source base: `af40c0388eecf3f759639f88f30e60be6d0742aa`; new sample and
decision record added on the dedicated prototype branch. No shipping source
code was modified. SDK `12.0.100-alpha.1.26571.102`, Debug/net10.0/x64,
repository-local runtime `10.0.15`.

The first public-package experiment used MSTest 4.5.3 / MTP 2.5.3, matching
other public samples. The final experiment used locally packed
MSTest 5.0.0-dev / MTP 3.0.0-dev. `project.assets.json` identified only the
task-owned `artifacts/flaky-prototype/local-packages` cache for the consumer.
The adapter/framework/platform consumer DLL hashes exactly matched their
producer `artifacts/bin/<project>/Debug/net10.0` bytes:

| Binary | SHA-256 |
| --- | --- |
| MSTest.TestAdapter.dll | `EB12DB665960F583D59AB0240E3926EE368B0661E7F1B4B9B29C1B0929FFE569` |
| MSTest.TestFramework.dll | `C6D50FC72A87FDB8AA1C339BD20D49D68BE31321098A5E70356214F7FA5851E1` |
| Microsoft.Testing.Platform.dll | `EB0A93B17E568424DF4692D8D8B8258BA8EF77C52CF4C1548BA546EFE1308F59` |

Build/pack attempts were kept honest: global `/p:TargetFrameworks=net10.0`
initially broke the analyzer's netstandard2.0 restore. Restricting
`SupportedNetFrameworks` instead built and packed the adapter, but the full
post-pack audit rejected the intentionally partial package set (missing
net11/UWP and unrelated packages). No package-shape baselines were changed.
Scoped owning-project packs then succeeded for the seven consumed package IDs.
Analyzer packing first required building GlobalConfigsGenerator; framework
packing required building compatibility/WinUI/UWP sidecars. Those prerequisites
were built, not faked or removed from the package. This proves net10 consumption,
not full-platform package-shape validation.

An initial sample compile rejected missing cancellation propagation (CA2016);
drains were made deadline-bound. Concurrent `build.cmd -bl` invocations collided
on the common Build.binlog; subsequent builds used explicit separate filenames.
Passing literal `{}` through `build.cmd` was mangled by its wrapper, so explicit
filenames were used there and quoted unique placeholders only on direct dotnet
commands. These failures were setup/build failures, never behavioral red proof.

Reproduction commands from the worktree root (each scoped pack additionally
captured a distinct binlog):

```powershell
# Initial repository-script pack attempt: produced adapter, audit exit 1.
.\build.cmd -pack -projects src\MSTest\MSTest.TestAdapter\MSTest.TestAdapter.csproj /p:SupportedNetFrameworks=net10.0 /p:SkipUapTargetFramework=true

# Successful scoped pack, repeated for each consumed owning project:
# Microsoft.Testing.Platform, Microsoft.Testing.Platform.MSBuild,
# Microsoft.Testing.Extensions.Telemetry, TrxReport.Abstractions,
# MSTest.Analyzers.Package, TestFramework, plus the previously packed adapter.
.\.dotnet\dotnet.exe msbuild <owning-project.csproj> /restore /t:Pack /p:Configuration=Debug /p:SupportedNetFrameworks=net10.0 /p:SkipUapTargetFramework=true '-bl:artifacts\flaky-prototype\pack-{}.binlog'

$config = (Resolve-Path artifacts\flaky-prototype\local.NuGet.config).Path
$cache = Join-Path (Get-Location) 'artifacts\flaky-prototype\local-packages'
.\build.cmd -projects samples\public\FlakyRepro\FlakyRepro.csproj /p:MSTestVersion=5.0.0-dev "/p:RestoreConfigFile=$config" "/p:RestorePackagesPath=$cache" /bl:artifacts\flaky-prototype\sample-final.binlog
# Exit 0, no warnings/errors.

$env:DOTNET_ROOT = Join-Path (Get-Location) '.dotnet'
.\samples\public\FlakyRepro\validate.ps1 -Executable .\samples\public\FlakyRepro\bin\Debug\net10.0\FlakyRepro.exe -EvidenceDirectory .\artifacts\flaky-prototype\green-final
# Exit 0: PASS: 49 assertions.
```

The local NuGet configuration uses `artifacts/packages/Debug/Shipping` with
exact mappings for those seven package IDs and public feeds for unrelated
dependencies. It is task-owned evidence, not a repository-wide configuration
change. `validate.ps1` logs each outer case separately; it checks intentionally
nonzero child exits rather than treating them as failed outer assertions.

Decisive observed output:

```text
normal exit=2
replay exit=2
search exit=0
confirmed-pair exit=2
another-victim exit=0
joint-dependency exit=3
fails-alone exit=3
run-budget exit=3
time-budget exit=3
write-failure exit=2
ambient-runsettings exit=3
PASS: 49 assertions; real host capture, replay, search and invalid/inconclusive paths.
```

The first target's search uses 8 fresh host processes. It confirms
`C_Polluter` (`107ae91e-48d1-8f8b-9134-6c682e01c076`) followed by
`E_Victim` (`1e4b1673-2f97-8284-ae25-647a9d6d315f`).
`F_AnotherVictim` independently yields the same polluter. Searching
`G_JointVictim` reaches two passing-target halves, even though one child exits
2 for an unrelated failure: the oracle correctly rejects a single-polluter
verdict. Deadline validation confirms no matching sample process remains.

### Test-value evidence

A task-owned comparison outside the repository copied the final sample sources
and removed only the two `AddDataConsumer` /
`AddTestSessionLifetimeHandler` registration lines. API shape, sample tests,
assertions, selection, SDK and locally packed versions remained unchanged.
The counterfactual built successfully with a separate binlog and separate
package cache. The **same** `validate.ps1` then ran the normal host, observing
9 reported records / 8 executed tests (4 failures, 4 passes, 1 skip), exit 2,
and failed at the intended assertion:

```text
normal exit=2
ASSERTION FAILED: Four failures must share exactly one recipe.
```

Outer validation exit 1 is behavioral red, not a compilation/discovery failure.
With registration present, the unchanged validation passes 49 assertions.
This is a capture-registration behavior-removal check, not a pristine-base
comparison. Replay/search are exercised end to end but have no separate
executed algorithm-removal mutation; their specific sensitivity remains
unproven. Comparison source/resources are task-owned and cleaned after retaining
the exact mutation patch and logs.

Validation-script SHA-256:
`4D8F9B4796F024B696D222A58BFA47792281E24C5F2282E37A77BB3BA7BCF600`.
Retained capture-removal patch SHA-256:
`359C4A936AB16543B9FB8B8CD986452B68C97194BEA0A3083BBC575A08062BB9`.
The latter is a local path-bearing evidence file, not a portable apply path;
the exact two-line mutation is described above. Both red and green use the
same script bytes and package versions.

### Revision-bound revalidation

The runs above preceded the prototype commit. Both phases were repeated
against commit `718c238b0585e0eaa9747768e422f73d37105ec5`, which changes only
this record and `samples/public/FlakyRepro`. The packed producer packages were
unchanged.

- Green: `samples/public/FlakyRepro/bin` and `obj` were deleted and the sample
  was rebuilt with a fresh package cache
  (`artifacts/flaky-prototype/local-packages-head`, binlog
  `sample-head-718c238b0.binlog`): exit 0, no warnings. `project.assets.json`
  listed only that cache, at 5.0.0-dev / 3.0.0-dev. The adapter, framework
  and platform DLL hashes matched the table above.
  `pwsh -NoLogo -NoProfile -File .\samples\public\FlakyRepro\validate.ps1 -Executable .\samples\public\FlakyRepro\bin\Debug\net10.0\FlakyRepro.exe -EvidenceDirectory .\artifacts\flaky-prototype\green-head-718c238b0-pwsh`
  ran all 24 cases. Each matched its expected child exit, including those
  listed above, and the script printed
  `PASS: 49 assertions`, with script exit 0.
- Red: `git archive HEAD` extracted the sample, the
  `samples/public/Directory.*` files and
  `eng/Net11FrameworkReferences.targets` into `%TEMP%`, outside the repository.
  The first build failed with MSB4019 because the imported targets file was
  missing. That was a setup failure, not red evidence, and was fixed by
  extracting the file. The only other change removed the two capture
  registration lines in `Program.cs`. The copy built with exit 0 against the
  same packages and DLL hashes. The same script produced
  `normal exit=2` with total 9, failed 4 and skipped 1, then
  `ASSERTION FAILED: Four failures must share exactly one recipe.` and script
  exit 1. The temporary tree was deleted afterwards.

### 2026-12-20: multi-model adversarial review, round 1

Four independent read-only reviews of commit `2210c8312`, two model families:
code-review (Claude Opus 5.5), code-review (GPT-6.2 Sol), rubber-duck design
review (GPT-6.3 Astra) and rubber-duck implementation/validation review
(Claude Sonnet 5.5). Several of the findings below invalidate earlier claims in
this record; the earlier sections are kept as history and superseded here.

| # | Reviewer(s) | Finding | Disposition |
| --- | --- | --- | --- |
| R1 | GPT design | Replay oracle accepted any target failure; prefix outcomes unchecked (a recorded-skipped polluter that actually ran still "reproduced"). | Fixed. Every probe requires identical skipped/executed status per prefix entry (mismatch is exit 43). Full replay also requires identical prefix outcomes, otherwise "Replay diverged" exit 40. Message no longer says "reproduced the failure"; failure equivalence is stated as unchecked. Fingerprints remain open. |
| R2 | GPT design, GPT code | Bisection could name a skipped (never-executed) test, and one flaky observation could produce "Confirmed pair" (12.5% for a p=0.5 victim). | Fixed. Skipped entries are never candidates. Verdict requires interleaved controls (standalone pass at start, then pair fail, standalone pass, pair fail) and is worded "Observed failing pair ... 2/2". Statistical confidence for genuinely flaky victims is still open. |
| R3 | GPT design | `--filter-uid` order is a selection, not a schedule; sample success relies on subset-stable name order. | Accepted; added validation case passing victim before polluter, asserting execution is still `C_Polluter,E_Victim`. Shipping needs a framework-owned explicit-order capability. |
| R4 | Claude code | Recipe validation demanded ordinal order but MSTest sorts method names culture-sensitively; such recipes were advertised but never replayable. | Fixed. Static order check removed; every probe already verifies the observed order equals the selection. Capture validates the recipe before printing `Repro:`. |
| R5 | Claude code, GPT design | Each prefix UID was a command-line argument: about 850 GUIDs exceed the Windows 32,767-character limit, while recipes allow 10,000 entries. | Fixed. Probes pass the selection through a temp file (`--prototype-selection`). Large-recipe replay is still unmeasured. |
| R6 | GPT code | Deadline not checked after the last probe or during recipe load; verdict could print after cancellation. | Fixed. Deadline starts before loading; cancellation is checked after each observation and before any verdict. |
| R7 | GPT code, Claude impl | Pipe readers never disposed; non-cancellation exceptions left the child running. | Fixed. Readers are disposed; any exception kills the child tree and joins it. A child exceeding the 30-second cap is reported as budget exhaustion. |
| R8 | GPT code | Runsettings guard compared variable names case-sensitively. | Fixed (ordinal-ignore-case). Validation sets both casings. |
| R9 | GPT code | Missing `Parallel` field silently deserialized as `false` (serial). | Fixed with `RespectRequiredConstructorParameters` and `RespectNullableAnnotations`; validated. |
| R10 | GPT code | Empty `--output` let tests run, then masked exit 2 with 3. | Fixed. Empty values and malformed paths are rejected during parsing; replay-only and host-only options are mutually exclusive. |
| R11 | GPT code | Printed commands broke on typographic apostrophes. | Fixed with one PowerShell quoting helper. Validation copies the host to a path containing `’` and `'` and runs the printed `Repro:` command verbatim. |
| R12 | GPT code, Claude impl | Deadline case did not prove a running child was killed. | Fixed. Test-only `--prototype-child-delay-seconds` keeps a child alive; validation asserts that `Probe 1 launched (pid N)` was printed, that the process is gone, and exit 42. Round 2: the apphost child has no descendants, so only single-process kill is validated; `entireProcessTree` is untested. |
| R13 | Claude impl | Exit 3 was overloaded and collides with MTP `TestSessionAborted`. | Fixed. Prototype codes are 40 (inconclusive), 41 (invalid), 42 (budget/deadline) and 43 (infrastructure); MTP codes reach 15. |
| R14 | Claude impl | Most negative cases asserted only an exit code; `Recipe.Validate` branches untested; budget assertion vacuous; temp leaks unchecked; advertised commands reconstructed rather than run. | Fixed. Every case asserts a message. Validator branches are table-driven, with an exact 8-probe count. The temp-directory snapshot is diffed. Printed `Repro:` and two-test commands are executed verbatim. Round 2 found this overstated (no message on two cases, missing validator branches); corrected as RR6. |
| R15 | Claude impl | README's documented build used MSTest 4.5.3 but only 5.0.0-dev was validated. | Fixed by validating both; evidence recorded under "Final validation" (round 2 found it was initially missing, RR8). |
| R16 | GPT design | Hash computed on every successful run. | Fixed. Success without an observation request does no hashing or I/O. |
| R17 | Claude impl | Probe directory delete in `finally` could turn a verdict into a failure. | Fixed. Deletion failure is a warning. |
| R18 | Claude impl | Cross-process state makes the target fail alone and gives a conservative wrong verdict. | Documented as a README limit; not fixed. |
| R19 | Claude impl | `--prototype-observation` hidden and writes on success; Ctrl+C claim unvalidated; no `#requires` / license header. | README documents internal hooks; Ctrl+C wording softened; script has `#requires -Version 7` and the header. |
| R20 | GPT design | Lifecycle (class init/cleanup, static ctors) is not captured by an ordered UID list. | Open question; the sample has no fixtures. Fidelity levels are in Open questions (added in round 2, RR9). |
| R21 | GPT design | Receive timestamps cannot prove execution serialism or concurrency. | Accepted; already observation-only. Parallel prefix bisection stays rejected. |
| R22 | GPT design | Retry attempts, persistent IDE hosts and multi-process runs need separate identities; "write only on failure" is ambiguous for failed-then-passed attempts. | Open question for shipping; captured below. |
| R23 | GPT design | Ownership split. | Accepted as the recommended direction: MTP captures and publishes; the framework advertises order, identity and lifecycle capabilities; an external orchestrator searches; SDK/IDE transport and present. |
| R24 | GPT design | Display names may contain parameter data. | Open; parameterized rows remain out of scope. |
| R25 | Claude Opus | No false-verdict, exit-masking or privacy defects found in the original bisection/cleanup paths beyond R4/R5. | Recorded. |

#### Mutation sensitivity (answers R14 and the earlier "replay/search sensitivity unproven")

Harness: each mutation is a single literal replacement in a copy of the sample
outside the repository, built against the default 4.5.3 packages and run with
the `validate.ps1` of that moment. Result for the round-1 code. These results used earlier script bytes (two script bugs were fixed during the run); the final matrix below supersedes them:

| Mutation | Killed by |
| --- | --- |
| M2 bisection replaced by linear scan | `search` exact probe count (10 instead of 8) |
| M3 skipped tests kept as candidates | `search` exact probe count |
| M4 interleaved controls removed | `search` exact probe count (7) |
| M5 prefix-divergence check removed | `prefix-divergence` |
| M6 probe directory not deleted | temp-directory diff |
| M7 child not killed on deadline | `deadline-kills-child` |
| M8 only ASCII apostrophes quoted | `quoted-normal` / printed command |
| M9 case-sensitive runsettings guard | lowercase ambient case |
| M10 required JSON fields not enforced | `missing-parallel` |
| M11 skipped-status probe check removed | `skipped-polluter` |
| M1 only `AddDataConsumer` removed | **Survived, equivalent:** MTP also registers a lifetime handler that implements `IDataConsumer` as a consumer (`TestHostBuilder.Framework.cs:102-106`). Removing both registrations is the real capture counterfactual. |
| M12 hash computed on success | **Survived, equivalent in output:** performance only; no recipe is written. |

The run also exposed a validation bug: case-differing log names collided on
the case-insensitive file system. Logs are now named `-upper` and `-lower`.
A second latent bug: clearing a variable through `[Environment]` in
PowerShell 7 still passes an empty entry to native children, which made later
cases fail. The script now uses `Env:` items.

### 2026-12-20: multi-model adversarial review, round 2

Two independent read-only reviews of commit `d9bb2559`: code-review (GPT-6.1
Sol) and rubber-duck (Claude Opus 5.5). Neither found a defect that produces a
false verdict on the sample; both found classification, test-gap and
record-accuracy problems.

| # | Reviewer(s) | Finding | Disposition |
| --- | --- | --- | --- |
| RR1 | GPT code | Malformed `--repro`/`--output` paths surfaced as infrastructure failure (43), not invalid input (41). | Fixed. `FullPath` rejects invalid characters and maps path exceptions to `ArgumentException` (41). Case `invalid-path`. |
| RR2 | GPT code | Recipe load ran before the deadline could interrupt it. | Fixed. Load runs under `WaitAsync(cancellationToken)`. Not killed by any validation case (Mk survives; see below). |
| RR3 | GPT code | The 3-second deadline case could flake on a loaded machine. | Fixed. Budget is 10 s with a 60 s child delay; assertion is "under 45 s" and the child PID gone. |
| RR4 | Claude | Untested branches: standalone control, first pair, order check, exit-code check, target-outcome check, validate-before-advertise, timestamp checks, tree kill. | Partly fixed. Added `I_Scripted` (outcomes scripted by `FLAKYREPRO_SCRIPT`) and cases for standalone-control failure, first-pair pass, second-pair pass, swapped/unknown prefix and negative timestamps. Ma, Mb, Mc, Mi are now killed. Md, Me, Mh, Mj remain survivors (below). |
| RR5 | Claude | The candidate's own outcome in the pair was not compared to the recording. | Fixed in code (`PairFailsAsync` raises 40 on mismatch). No fixture exercises it (Mm survives). |
| RR6 | Claude | An order-dependent error, skip or timeout of the target was reported as infrastructure (43) instead of inconclusive (40). | Fixed. `InconclusiveException` maps to 40; order/identity mismatch stays 43. |
| RR7 | Claude | Contract text, validation table and README had stale wording (exit 3, "Confirmed pair", "process tree"). | Fixed in this record and README. |
| RR8 | Claude | R12, R14, R15, R20, R22, R23 dispositions overstated what was done. | Corrected in place above, each with a round-2 note. |
| RR9 | Claude | Fidelity levels, identity/attempts and ownership were not written down as open decisions. | Added under Open questions. |
| RR10 | Claude | Residual false-pair rate about 2.5% at p ≈ 0.6 with 4 candidates. | Accepted as a known limit; demonstrated by `controls-consistent-false-pair` (scripted exit 0 against `A_Innocent`). Shipping needs a confidence model. |
| RR11 | Claude | Printed commands are PowerShell-only. | Documented in README; shell-neutral rendering is a shipping item. |
| RR12 | Claude | The order-mismatch path in `PairFailsAsync` looks unreachable. | Rejected as dead code: reachable when the target or a candidate is nondeterministic; kept. |

#### Final mutation matrix (round 2)

Revision `f66257e74ea2647b0a66ff5acda0020f21b65d18`, `validate.ps1` SHA-256
`E006B48A52447B183248A11102CCB27DB7584AA5FC12E14C75C70F07B59D7E04`, default
4.5.3 packages, each mutant in a `git archive` copy outside the repository.
24 mutants: 16 killed, 2 equivalent, 6 surviving.

| Mutation | Result |
| --- | --- |
| M1 both capture registrations removed | Killed by `normal` |
| M2 linear scan, M3 skipped candidates, M4 no second pair | Killed by `search` exact probe count |
| M5 no prefix-divergence check | Killed by `prefix-divergence` |
| M6 probe directory leaked | Killed by temp-directory diff |
| M7 no kill on deadline | Killed by `deadline-kills-child` |
| M8 only ASCII apostrophes quoted | Killed by `quoted-normal` |
| M9 case-sensitive runsettings guard | Killed by `ambient-runsettings-lower` |
| M10 required fields not enforced | Killed by `missing-parallel` |
| M11 no skip-status check | Killed by `skipped-polluter` |
| Ma standalone control ignored | Killed by `controls-standalone-fails` |
| Mb first pair ignored | Killed by `controls-first-pair-passes` |
| Mc order-insensitive probe check | Killed by `swapped-prefix` |
| Mi no timestamp sign check | Killed by `negative-start` |
| Ml no path-character check | Killed by `invalid-path` |
| M1b consumer line only, M12 hash on success | Equivalent (see round 1) |
| Md no child exit-code check | **Survived:** the sample host never exits inconsistently with its observations. |
| Me no target error/timeout check | **Survived:** no fixture ends the target as error or timeout. |
| Mh no validation before advertising | **Survived:** capture never produces an invalid snapshot on the sample. |
| Mj `Kill()` instead of tree kill | **Survived:** the child has no descendants. |
| Mk recipe load not cancellable | **Survived:** loading the sample recipe is instantaneous. |
| Mm no candidate-outcome check in pair | **Survived:** no fixture changes a candidate's outcome between recording and pair. |

The survivors are defensive checks that need fixtures beyond this prototype
(scripted candidate outcomes, an erroring target, a slow loader, a grandchild
process). They are recorded as unproven, not as validated behavior.

### 2026-12-20: adversarial review, round 3

One independent read-only code review of commit `925fee65` with a third model
(GPT-6.3 Astra), asked for new substantive issues only.

| # | Finding | Disposition |
| --- | --- | --- |
| RRR1 | A child that executed zero tests (unknown target in the standalone probe) failed observation validation and surfaced as invalid input (41), not infrastructure (43). | Fixed. Child-observation parse/validation errors are rethrown as infrastructure failures. Case `unknown-target-uid` (43, `Child observation invalid`); the `f66257e` host returns 41. |
| RRR2 | Probes compared prefix names but not the target's name, so a UID now naming a different failing test (E/F swapped) gave a successful replay. | Fixed. The whole observed name sequence, target included, must match the recording. Case `swapped-target-uid` (43); the `f66257e` host returns 2, a false replay. |
| RRR3 | Error messages interpolated up to 2,000 characters of child stderr, contradicting "child output is never echoed". | Fixed. Stderr is drained to `Stream.Null`; messages carry exit codes only. No automated assertion checks absence of child output. |
| RRR4 | The deadline case could pass through the independent 30-second per-child cap even if the overall deadline were disconnected. | Fixed. The overall deadline reports `Search deadline of N seconds reached`; the case asserts that text and the absence of `per-child cap`. The `f66257e` host fails this assertion. |

### 2026-12-20: review, round 4

An independent read-only code review of the round-3 fix commit `d6ba5c60` with
another model (Claude Sonnet 5.5) found no substantive issues. It checked deadline vs.
child-cap classification, Ctrl+C, the scope of the observation wrapping, the target name in
replay, standalone and pair probes, the new cases and residual stderr echo. Residual
note, accepted: `Child observation invalid` messages can include test names or UIDs
from validation errors, never raw child output. Review rounds stop here.

### Final validation

Run on the final sample sources, identical to commit `d6ba5c60f0e0f23a8ffd30da66438c94d6b24310` (later commits change only documentation). `validate.ps1` SHA-256 is
`61B006AB98A5BA9AAAF376396CE3CF1DD1B89EAB1E5D804651F0B73B1F9CB309`. `DOTNET_ROOT` is set to the repository's `.dotnet`.

| Run | Command | Result |
| --- | --- | --- |
| Green, default packages | `.\.dotnet\dotnet.exe build samples\public\FlakyRepro\FlakyRepro.csproj -c Debug`; `pwsh -NoLogo -NoProfile -File samples\public\FlakyRepro\validate.ps1 -Executable samples\public\FlakyRepro\bin\Debug\net10.0\FlakyRepro.exe -EvidenceDirectory <new dir>` | Build exit 0. MSTest DLLs 4.5.3. Validate exit 0: `PASS: 148 assertions`. |
| Green, locally packed | `git archive` copy outside the repository; build with `/p:MSTestVersion=5.0.0-dev /p:RestoreConfigFile=artifacts\flaky-prototype\local.NuGet.config` and a fresh `RestorePackagesPath`; same validate command | Build exit 0. Adapter 5.0.0-dev `EB12DB66…FFE569`, framework `C6D50FC7…5851E1`, platform 3.0.0-dev `EB0A93B1…308F59` (same as the packed producers). Validate exit 0: `PASS: 148 assertions`. |
| Red, capture | `git archive` copy outside the repository with both `AddDataConsumer(factory)` and `AddTestSessionLifetimeHandler(factory)` removed; default packages; same validate command | Build exit 0. The host ran all 10 tests (4 failed, 5 passed, 1 skipped) but wrote no recipe. Validate exit 1 at the first case: `ASSERTION FAILED: normal output must contain: 4 failures recorded`. |
| Red, round 3 | Final `validate.ps1` against the `f66257e` host; then the deadline expectation reverted, then `swapped-target-uid` removed, to reach each new case | Exit 1 each time: `deadline-kills-child output must contain: Search deadline of 10 seconds reached`; `swapped-target-uid exit: expected 43, got 2`; `unknown-target-uid exit: expected 43, got 41`. |

The earlier final run on `f66257e` (143 assertions, green on both package sets,
red at `4 failures recorded`) is superseded by this table.

All `.cs` files in the sample start with a UTF-8 BOM.

### Rendered demonstration and remaining gaps

On 2026-12-13, on revision `718c238b0` (before round 1, so with the old
"Confirmed pair" wording and exit 3), the actual test-host polluter search was run in the app's terminal canvas at
80 columns by 24 rows. Probe lines, final verdict and two-test command were
read from rendered terminal output. Long absolute executable paths and UID
pairs wrap at this width; the command remains in scrollback and uses a quoted
PowerShell invocation of the actual host. The transcript is preferable to a
screenshot for copying the long command. A second viewport, Ctrl+C interaction,
ANSI variants, large-run overhead, crash journaling and statistically flaky
samples were not validated.

No SDK/IDE/server-mode, Retry, parallel scheduler or sibling process-isolation
branch was exercised. The full repository pack audit and release/servicing
branches remain unproven. Recommended next decision: define a framework-owned
explicit-order capability before promoting switches into MTP/SDK; then design
attempt-aware capture, sanitized config/failure fingerprints, statistical
confirmation, and real packaged SDK/Retry/isolation acceptance cases. Do not
enable downstream CI search based only on this bounded sample.

## Promotion to an MTP extension

On 2026-12-21 the user approved moving the prototype into MTP "either core or
part of an extension". The sample was removed in the same change; its
validation script and mutation matrix above remain the evidence for the search
algorithm. Review round 5 (below) changed that algorithm on purpose: skipped
predecessors are now polluter candidates, replay also verifies skip status, and
a probe whose tests overlapped is rejected.

### Shape decision

| Option | Outcome |
| --- | --- |
| Feature in MTP core | Rejected. Recording, two CLI options families and a child-process orchestrator would ship in every test application, and an experimental feature would share the platform's versioning and compatibility bar. |
| MSTest-only feature | Rejected. MTP owns process orchestration, artifacts and the command line; other frameworks could not participate. |
| Keep the sample | Rejected. It reimplemented ordering through MSTest's by-name sort and could not replay a random order or a subset. |
| Opt-in extension plus a core capability | Chosen. `Microsoft.Testing.Extensions.Reproduction` (auto-registered through the MSBuild hook, like Retry) owns recording, `--repro` and `--find-polluter`. The only core addition is the experimental `IOrderedTestExecutionCapability`, so any framework can opt in and the extension rejects frameworks that do not. |

The name "Reproduction" was preferred to "FlakyRepro": the feature also helps
deterministic order-dependent failures, and "flaky" is already used by the
reporters for "failed then passed on retry".

### Contracts

- **Capability.** `IOrderedTestExecutionCapability` has `IsSupported` and
  `Enable()`, both `[Experimental("TPEXP")]` with the required remarks
  sentence. After `Enable()`, a run request with a `TestNodeUidListFilter` runs
  exactly the listed tests, serially, in list order. Randomization, by-name
  ordering and parallelization do not apply, and declared test dependencies are
  not used to reorder (MSTest builds no dependency graph in this mode, so a
  dependent test runs even if its prerequisite is absent). Without the
  capability the list is only a selection, and `--repro` exits with 4
  (`InvalidPlatformSetup`) and an explicit "unsupported" message.
- **MSTest implementation.** `MSTestCapabilities` implements the capability.
  `MSTestTestFramework` maps each UID in the filter to its first position and
  sets the internal `TestExecutionManager.ExplicitTestPosition`;
  `SourceExecution` then drops unlisted tests, orders by position, disables
  parallelization and skips the by-name sort and dependency graph.
- **Filter composition caveat.** `TestExecutionFilterComposer` reorders UIDs
  ordinally when another `ITestExecutionFilterProvider` contributes a filter.
  The orchestrator verifies every child's executed UIDs and names against the
  requested order and reports an infrastructure failure (exit 1) instead of a
  wrong verdict.
- **Recording.** An `IDataConsumer` records each test node's start and final
  state in the test-host process. A session lifetime handler writes
  `<results>/<module>_<yyyyMMddHHmmssfff>_<pid>.repro.json` only if at least one
  test failed, errored or timed out, publishes it as a `SessionFileArtifact`,
  and prints the replay hint. Recording stops (with a warning and no recipe)
  after 100,000 tests. The recipe (`kind`
  `microsoft.testing.reproduction.recipe`, `schemaVersion` 1) contains module
  name and SHA-256, process ID, framework identity, a `concurrent` flag, the
  ordered tests (UID, display name, outcome, start and end offsets), the
  failed UIDs and an optional `targetUid` for the default replay target. It
  captures no environment variables, arguments or output.
- **Replay and search.** `--repro` is handled by an
  `ITestHostExecutionOrchestrator`. It validates the recipe (invalid: exit 5),
  rejects a different module, warns when the module hash changed, then launches
  the current test application with the original arguments minus the owned
  options, plus a response file with `--filter-uid` and a hidden observation
  option. Each child writes an observation file that the orchestrator checks
  before trusting any verdict.

| Outcome | Exit code |
| --- | --- |
| Replay: the target failed again | 2 |
| Replay: the target passed | 0 |
| Search: polluter found | 0 |
| Inconclusive or infrastructure failure | 1 |
| Ordered execution unsupported | 4 |
| Invalid recipe or option combination | 5 |
| Run or time budget exhausted | 15 |

### Behavior by mode

| Mode | Behavior | Evidence |
| --- | --- | --- |
| Retry | Each attempt is a separate process and writes its own recipe under `Retries/<id>/<attempt>/`; Retry also copies the final attempt's recipe to the results root. Attempts are never merged. `--repro` rejects `--retry-failed-tests`. | Acceptance `RetriedRun_WritesOneRecipePerAttempt`. |
| Sharding and partitions | One recipe per shard process. `--repro` rejects `--shard-count` and `--partition`; the recipe already holds the shard's exact selection. | Static (option validation unit test). |
| Parallel runs | Recorded with `concurrent: true` when any intervals overlap. Replay is serial and warns that timing-dependent interactions may not reproduce. | Acceptance `ParallelRun_IsRecordedAsConcurrentAndReplayedSerially` (method-level parallelism with 4 workers is recorded as concurrent, and the replay warns and still reproduces serially). |
| Random order | The actual order is recorded; replay and search follow it and ignore the shuffle, even if the same settings are passed. | Acceptance `RandomizedRun_RecordsTheActualOrderAndReplaysItInsteadOfTheShuffle`. |
| IDE / JSON-RPC server | Not recorded. | Static (`IsRecordingEnabled` unit test). |
| `dotnet test` (`--server dotnettestcli`) | Recorded; `--repro` is rejected with `--server`, so replay runs the test application directly. | Static; not run end to end. |
| Test filters | `--repro` rejects `--filter-uid`, `--treenode-filter`, MSTest `--filter`, `--list-tests`, `--ignore-exit-code` and `--minimum-expected-tests`. A runsettings `TestCaseFilter` cannot be detected up front; the probe verification rejects the resulting selection instead. | Acceptance `Repro_WithATestFilter_IsRejected` and unit tests. |
| In-process MSTest `[Retry]` | Superseded attempts are ignored, so only the final attempt counts, as for the platform exit code. | Unit test `Recorder_SupersededRetryAttempt_IsNotRecorded`. |
| Folded data rows | One UID can report several results. The worst outcome wins and the interval spans all results, so a failing row followed by a passing row is still a failure. The rows are replayed as one unit. | Acceptance `FoldedDataRows_FailingRowFollowedByPassingRow_IsRecordedAndReplayedAsAFailure`. |
| Several test assemblies in one host | Sources run in the order of their first requested test; tests of different sources cannot interleave, and the probe verification rejects an order that MSTest could not honor. | MSTest unit test `RunTests_ExplicitTestPosition_RunsSourcesInTheOrderOfTheirFirstRequestedTest`. |

The recipe is a session artifact, not an attachment on the failed result: it is
only known at session end, after reporters have consumed the per-test results.
Reporters that list session artifacts show it; per-result links remain a gap.

### Promotion evidence

All commands ran on Windows x64 against SDK `12.0.100-alpha.1.26609.104`.

| Check | Command | Result |
| --- | --- | --- |
| Extension unit tests | `dotnet run --project test\UnitTests\Microsoft.Testing.Extensions.UnitTests -f net10.0 --no-build -- --filter "FullyQualifiedName~Reproduction"` | 39 passed. |
| MSTest explicit order | `dotnet run --project test\UnitTests\MSTestAdapter.PlatformServices.UnitTests -f net10.0 --no-build -- --treenode-filter "/*/*/TestExecutionManagerSourceExecutionMutationTests/*"` | 22 passed, including `RunTests_ExplicitTestPosition_RunsOnlyRequestedTestsSeriallyInRequestedOrder`. |
| MSTest explicit order, red | Same test with `explicitPosition` forced to `null` | Failed: `Expected StartedTests() to be equal to {"Third", "Alpha"}, but {"Zulu", "Alpha", "Third"} contains 1 item(s) too many.` |
| Packages | `.\build.cmd -pack` | Exit 0; `Microsoft.Testing.Extensions.Reproduction.3.0.0-dev.nupkg` produced. |
| Acceptance, packed packages | `dotnet run --project test\IntegrationTests\MSTest.Acceptance.IntegrationTests -f net12.0 --no-build -- --filter "FullyQualifiedName~ReproductionTests"` | 10 passed. |
| Acceptance red 1: adapter ignores the order | Ordering wiring in `MSTestTestFramework` disabled, adapter repacked | 1 failed: the randomized-order test, with `Test host run 1 did not run exactly the requested tests in the requested order (exit code 0).` The other 9 passed because the asset's declared order equals its recorded order. |
| Acceptance red 2: no recording | Recorder registration removed, extension repacked | 7 failed (every recipe-dependent test); the passing-run, invalid-recipe and rejected-filter tests passed, as expected. |
| Help and info | `dotnet run --project test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests -f net12.0 --no-build -- --filter "FullyQualifiedName~HelpInfoAllExtensionsTests"` | 10 passed. |

The packed `--find-polluter` run on the acceptance asset printed seven probe
runs and `Polluter found: 'E_Victim' fails after 'C_Polluter'. The pair failed
in 2 of 2 runs, and 'E_Victim' passed alone in 2 of 2 runs.`, then wrote a
minimal recipe that replays with exit 2.

### 2026-12-21: multi-model adversarial review, round 5

Three independent reviewers read commit `851e6654c`: a Claude code review, a
GPT code review and a GPT rubber-duck design review. Findings are numbered by
reviewer.

| Finding | Disposition |
| --- | --- |
| GPT 1, Claude 1: a framework that reports several results for one UID (folded data rows) lets a later passing row overwrite an earlier failure, so the recipe is lost. | Fixed. The worst outcome wins and the interval spans every result. Acceptance test added; red/green below. |
| GPT 2, Claude 2: draining child output ignores cancellation, so a grandchild holding the pipes can hang the orchestrator past `--repro-timeout`. | Fixed. Draining races the cancellation token. |
| Claude 3: the kill-timeout cancellation replaces the original exception. | Fixed. The timeout is caught and the original exception propagates. |
| GPT 3, duck 5: class and assembly fixtures run at different boundaries in a subset, so replay is not lifecycle replay. | Documented. The tool replays an ordered selection; fixture boundaries can differ, and the package readme says so. |
| GPT 4, duck 3: several sources in one host ran in shuffled source order. | Partly fixed. Sources now follow the first requested test of each; interleaving across sources is impossible and the probe verification reports it. |
| GPT 5: `--repro` inherited from a configuration file made the child replay again and reject its own `--filter-uid`. | Fixed. Replay is only requested when the hidden observation option is absent, and validation in a child ignores inherited replay options. |
| GPT 6: MSTest `--filter` was not rejected. | Fixed for the command line. A runsettings filter is caught by the probe verification. |
| GPT 7: skipped predecessors were never polluter candidates, although a skipped test's class initialization can pollute. | Fixed. Search tests updated. |
| Claude 4, duck 1: a composite filter from another provider can run tests out of order or in parallel. | Partly fixed. The probe now also rejects overlapping intervals (`ProbeConcurrent`). Carrying order metadata on the request is deferred to the capability design. |
| Claude 5: acceptance coverage missed data rows and parallel runs. | Fixed. Two acceptance tests added. |
| Duck 2: the capability is negotiated once per session, not per request. | Deferred. Acceptable while only the orchestrator enables it; record for API review. |
| Duck 4: replay did not verify that the target's skip status matched. | Fixed. The check always applies. |
| Duck 6: display names can contain data-row values, which end up in the recipe. | Documented as a privacy note; an opt-out is a follow-up. |
| Duck 7: attempt and occurrence model, including in-process `[Retry]`. | Partly fixed by the worst-outcome rule; documented. |
| Duck 8: a failure to write the recipe throws at session end. | Fixed. It warns (`RecipeWriteFailed`) and the run result is unchanged. |
| Duck 9: the readme showed `dotnet test -- --repro`, which is rejected because `dotnet test` passes `--server`. | Fixed. The readme shows direct invocation. |
| Duck 10: "ported unchanged in behavior" was no longer true. | Fixed above. |
| Duck 11: exit codes are tool verdicts, not run success. | Accepted and documented in the readme. |

Round-5 evidence, after the fixes and a targeted repack of `MSTest.TestAdapter`
and the extension:

| Check | Result |
| --- | --- |
| Extension unit tests (`--filter "FullyQualifiedName~Reproduction"`, net10.0) | 42 passed. |
| MSTest `TestExecutionManagerSourceExecutionMutationTests` | 23 passed. |
| Acceptance `ReproductionTests`, packed packages | 12 passed. |
| Red: last result wins again (the outcome guard forced to always true), extension repacked | `FoldedDataRows_...` failed: the run failed but no recipe was written (`Sequence contains no elements` on the recipe lookup). Restored and repacked: 12 passed. |

The first run of the two new acceptance tests failed because the test helper
passed one environment dictionary to two runs and `TestHost` adds telemetry
keys to it. The helper now copies the dictionary.

### 2026-12-21: multi-model adversarial review, round 6

Three reviewers read commit `e4017fa78`: a Claude Opus code review, a GPT
code review and a GPT rubber-duck design review. Two findings were regressions
introduced by round 5, both caught by more than one model.

| Finding | Disposition |
| --- | --- |
| Claude 1: worst-outcome-wins also applied to superseded in-process `[Retry]` attempts, so a green run wrote a recipe, and probes containing that test reported an exit-code mismatch (exit 1). | Fixed. The recorder ignores results whose `RetryAttemptProperty.IsSuperseded` is true, matching the platform's exit-code rule. Unit test added; red when the filter is removed. |
| Claude 2, GPT 2: for the second and later results of one UID, the asynchronous receipt time was folded into the end, so a serial host looked concurrent and the round-5 overlap check failed the probe. | Fixed. Receipt time is only used for results without framework timing. Unit test where a row arrives after the next test started; red when receipt time is folded in again. |
| GPT 1: the folded test's display name changed with the worst outcome, so replaying a fixed test failed the identity check (exit 1) instead of reporting "not reproduced". | Fixed. The first result's display name is the identity. The folded acceptance test now also replays with the fix; red (exit 1) with the round-5 naming. |
| GPT 3: a replay child inherited `repro-timeout` or `repro-max-runs` from configuration and failed the "requires `--repro`" check. | Fixed. A replay child skips the sub-option checks. Unit test; red without the fix. |
| GPT 4: after the drain deadline, the output pumps kept their pipes and could keep forwarding. | Fixed. Forwarding stops, both readers are disposed, and pump faults are observed. Static; no test forces a pipe-holding grandchild. |
| GPT 5, duck 1: when the polluter also fails, the minimal recipe listed it first and the default replay targeted the polluter. | Fixed. Recipes gain an optional `targetUid` (must be a recorded failure) that the default replay uses; minimal recipes set it to the victim. Acceptance test with a failing polluter; red when the default ignores `targetUid`. |
| GPT 6, duck 2: a recipe over 64 MiB threw `InvalidOperationException` at session end, bypassing the write-failure warning. | Fixed. The size limit is reported as an `IOException`, which the writer turns into the `RecipeWriteFailed` warning. Static; not exercised with a 64 MiB recipe. |
| Duck 3: the capability said "before the test session starts" while the extension enables it in `OnTestSessionStartingAsync`. | Fixed in the contract: `Enable()` is called no later than the session-starting callbacks, before the first run request, and frameworks must read the activation when they handle a run request. A second framework implementation remains the real test of the contract. |

Round-6 evidence (targeted repack of the extension; the MSTest packages are
unchanged since round 5):

| Check | Result |
| --- | --- |
| Extension unit tests, net10.0 and net462 | 46 passed on each. |
| Unit red checks: superseded filter removed; receipt time folded in; child validates sub-options | 1, 2 and 1 failures respectively, each in the new test (plus one existing timing test for the second). |
| Acceptance `ReproductionTests`, packed | 13 passed. |
| Acceptance red: default target ignores `targetUid` | `FindPolluter_WhenThePolluterAlsoFails_...` failed: the replay ran `C_Polluter` and the expected `Reproduced: 'E_Victim'` line was missing. |
| Acceptance red: display name follows the outcome | `FoldedDataRows_...` failed: the fixed replay exited 1 instead of 0. |

### 2026-12-21: review round 7 (verification)

The same three reviewers verified the round-6 commit `8bc4b8cf3`. The Claude
review reported no new substantive findings and confirmed each fix by reading
the code.

| Finding | Disposition |
| --- | --- |
| GPT 1: a recipe written by the round-5 build stores a different display name for a folded test, so replaying it with this build reports a selection mismatch. | Rejected. Round-5 recipes were only produced inside this unshipped draft. Display names stay part of the identity check on purpose: they catch a rebuilt module where a UID now names a different test. Schema changes before the first release do not need compatibility shims. |
| GPT 2, Claude (minor), duck: after the drain deadline, disposing the readers does not end a pending pipe read on Windows .NET Framework (the duck reproduced this with a small external program); the pump stays blocked until the descendant closes the pipe. | Partly fixed. On .NET 8 and later, reads now take a token that is cancelled at the deadline. On older runtimes the limit is documented: the verdict and exit code are unaffected and no further output is forwarded, but a pool thread can stay blocked until the descendant exits. No regression test spawns a pipe-holding grandchild. |

No reviewer raised a new correctness issue in recording, replay verdicts or
search, so the review loop stops here.

### Remaining gaps after promotion

- Per-result recipe links in TRX, CTRF, HTML, Azure DevOps and GitHub Actions.
- `dotnet test` end to end, IDE sessions, .NET Framework and non-Windows hosts.
- Bazel targets were added but not built locally.
- Display names of data-driven tests can be ambiguous in messages; UIDs remain
  the identity.
- Only single-test pollution is searched.
- Replay is an ordered selection, not lifecycle replay: class and assembly
  initialization and cleanup can run at different points than in the recording.
- Display names may contain data-row values and are written to the recipe.

## Open questions

### Replay fidelity levels (R20)

A shipping contract must say which level it provides and must not advertise a
higher level from evidence for a lower one:

1. **Selection replay:** the same test identities execute.
2. **Ordered replay:** the same identities execute in a verified order. This
   needs a framework-owned explicit-order capability; `--filter-uid` order is
   only a selection (demonstrated by `reverse-order-selection`). This sample
   reaches level 2 only because MSTest's by-name order is stable under subsets.
3. **Lifecycle-aware replay:** class/assembly initialize and cleanup, static
   constructors and data-source evaluation happen at compatible boundaries.
   Removing the last test of a class moves its cleanup. Not attempted; the
   sample has no fixtures.

Each probe is a fresh process, so state outside the process (files, registry,
databases, services) is neither reset nor replayed.

### Identity, attempts and hosts (R22)

Shipping needs separate identities for the logical run, the session or request,
the process instance, the shard, the execution attempt and the test. Decide
whether a test that failed and then passed on retry writes a recipe. Writing
one preserves exactly the evidence a flakiness investigation needs. Persistent
IDE/server hosts run several requests in one process, so "one recipe per
process" is undefined there. Retry and process isolation create several
processes for one logical run. Search probes should disable retries.

### Ownership (R23)

Recommended split: MTP captures observations and publishes sanitized
artifacts; the framework advertises order, identity, lifecycle and
failure-equivalence capabilities and executes ordered selections; an external
orchestrator owns fresh-process search, budgets and controls; the SDK and IDE
own transport, module selection, artifact discovery and presentation.

### Oracle strength

- Failure equivalence is unchecked: "failed again" can be a different
  assertion. A privacy-safe fingerprint (exception type and frame, no message)
  is needed.
- The verdict needs 2/2 interleaved pair failures and 2/2 standalone passes,
  and the candidate must behave as recorded in the pair. Bisection probes
  check only executed/skipped status, not every outcome. For a target that
  fails at random with probability p, independent of order, a false pair is
  still possible. Round-2 review estimated about 2.5% per search at p ≈ 0.6
  with 4 candidates. `controls-consistent-false-pair` demonstrates such an
  outcome sequence deterministically. Shipping search needs a confidence model
  with repeated controls and an explicit budget.
- Multiple sufficient polluters, cleaners that mask polluters and joint
  dependencies give a reported pair that is real but not necessarily the
  original mechanism; multi-test minimization is a separate capability.

### Other shipping gaps

Shipping needs framework-owned start/end events (receive timestamps do not
prove serialism or concurrency), a bounded timeline overflow policy that
disables capture rather than failing tests, artifact publication and
write-error policy, crash-resilient journaling, and a selection transport
for large recipes (the selection file is unmeasured beyond the sample).
Parallel replay cannot promise scheduling equivalence. Normal-run overhead and
very large failure sets are unmeasured.

Recipe environment/configuration capture needs a value-level allowlist and an
explicit redaction policy; a name allowlist alone is not enough. Display names
can embed parameter values (R24). Printed commands use PowerShell syntax only.
Reporter per-result links, the SDK `dotnet test` pipe, IDE sessions, version
skew, servicing and rollout ownership remain unproven.
