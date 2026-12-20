# Flaky reproduction and polluter search: research and decisions

## Problem and contract

Explore a single per-process recipe, recorded during ordinary execution and
written only on failure, followed by explicit replay and on-demand polluter
search. This is a feasibility prototype, not a shipping CLI or compatibility
commitment. No existing production settings or public APIs change.

The prototype lives in `samples/public/FlakyRepro`. An MTP data consumer owns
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
MSTest alphabetical ordering. Explicit arbitrary-order selection, random-order
subset replay, partitioning and sharding are unsupported, not approximated.
The recipe labels these limits. A failed replay returns 2; inconclusive search,
invalid input, infrastructure errors, and exceeded budgets return 3.

Search first establishes that the target passes alone and fails after its
recorded prefix. It tests both halves when necessary, retains order, and
independently confirms a final two-test failure. If neither half fails, report
multi-test interaction/non-monotonicity or nondeterminism, not a polluter.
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

| Requirement / risk | Automated E2E evidence | Rendered check / gap |
| --- | --- | --- |
| One recipe for multiple failures; none for success | `validate.ps1`: 9 observed records, 8 executed tests, 4 failures, 4 passes, 1 skip; one recipe. Success case writes none. | Actual terminal recipe line |
| Replay preserves executed identity/order and failure | Fresh-process prefix replay exits 2; unknown UID, layout hash, schema, incomplete and parallel recipes rejected. | Terminal result and replay status |
| Find one polluter; reject joint dependency and non-reproduction | Both victims find `C_Polluter`; target-alone, full-prefix, both halves and independent pair executed. Joint dependency/always-fail/non-reproduction exit 3. | Actual 80-column terminal |
| Privacy and malformed/unsupported recipes | JSON excludes assertion messages; ambient runsettings rejected without values; numeric, malformed/error-target and write-error paths executed. | Nonvisual |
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
| Rubber-duck: display names can expose row arguments; child errors print output | Child output is drained to `Stream.Null` and never echoed. This sample has only static parameterless test names. Shipping schema needs sanitized identity; parameterized rows are out of scope. |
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
| R12 | GPT code, Claude impl | Deadline case did not prove a running child was killed. | Fixed. Test-only `--prototype-child-delay-seconds` keeps a child alive; validation asserts that `Probe 1 launched (pid N)` was printed, that the process is gone, and exit 42. |
| R13 | Claude impl | Exit 3 was overloaded and collides with MTP `TestSessionAborted`. | Fixed. Prototype codes are 40 (inconclusive), 41 (invalid), 42 (budget/deadline) and 43 (infrastructure); MTP codes reach 15. |
| R14 | Claude impl | Most negative cases asserted only an exit code; `Recipe.Validate` branches untested; budget assertion vacuous; temp leaks unchecked; advertised commands reconstructed rather than run. | Fixed. Every case asserts a message. Validator branches are table-driven, with an exact 8-probe count. The temp-directory snapshot is diffed. Printed `Repro:` and two-test commands are executed verbatim. |
| R15 | Claude impl | README's documented build used MSTest 4.5.3 but only 5.0.0-dev was validated. | Fixed by validating both (see below). |
| R16 | GPT design | Hash computed on every successful run. | Fixed. Success without an observation request does no hashing or I/O. |
| R17 | Claude impl | Probe directory delete in `finally` could turn a verdict into a failure. | Fixed. Deletion failure is a warning. |
| R18 | Claude impl | Cross-process state makes the target fail alone and gives a conservative wrong verdict. | Documented as a README limit; not fixed. |
| R19 | Claude impl | `--prototype-observation` hidden and writes on success; Ctrl+C claim unvalidated; no `#requires` / license header. | README documents internal hooks; Ctrl+C wording softened; script has `#requires -Version 7` and the header. |
| R20 | GPT design | Lifecycle (class init/cleanup, static ctors) is not captured by an ordered UID list. | Open question; the sample has no fixtures. Fidelity levels added below. |
| R21 | GPT design | Receive timestamps cannot prove execution serialism or concurrency. | Accepted; already observation-only. Parallel prefix bisection stays rejected. |
| R22 | GPT design | Retry attempts, persistent IDE hosts and multi-process runs need separate identities; "write only on failure" is ambiguous for failed-then-passed attempts. | Open question for shipping; captured below. |
| R23 | GPT design | Ownership split. | Accepted as the recommended direction: MTP captures and publishes; the framework advertises order, identity and lifecycle capabilities; an external orchestrator searches; SDK/IDE transport and present. |
| R24 | GPT design | Display names may contain parameter data. | Open; parameterized rows remain out of scope. |
| R25 | Claude Opus | No false-verdict, exit-masking or privacy defects found in the original bisection/cleanup paths beyond R4/R5. | Recorded. |

#### Mutation sensitivity (answers R14 and the earlier "replay/search sensitivity unproven")

Harness: each mutation is a single literal replacement in a copy of the sample
outside the repository, built against the default 4.5.3 packages and run with
the unchanged `validate.ps1`. Result for the round-1 code:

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

### Rendered demonstration and remaining gaps

The actual test-host polluter search was run in the app's terminal canvas at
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

## Open questions

Shipping needs exact framework-owned start/end events, repeat/attempt identities,
process/session cardinality, a bounded timeline overflow policy, artifact
publication and write-error policy, explicit-order capability and scheduler
support. Parallel replay cannot promise scheduling equivalence. Normal-run
overhead and very large failure sets are unmeasured.

Recipe environment/configuration capture needs a value-level allowlist and
explicit redaction policy; a name allowlist alone is not enough. Retry must
separate attempts, and sharding/process isolation must preserve process identity.
Reporter per-result links, the SDK `dotnet test` pipe, IDE sessions, version
skew, servicing and rollout ownership remain unproven. No PR is requested.
