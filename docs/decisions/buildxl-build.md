# BuildXL build: research and decisions

## 2026-12-22: BuildXL package refresh does not resolve Linux slowness

Pin `0.1.0-20261211.9.2`, the newest version published for both `win-x64`
and `linux-x64` on the public `BuildXL.External` feed. TestFx chose the previous
pin, `0.1.0-20261211.9`, over the [public BuildXL LKG](#public-feed-migration-december-2026)
`0.1.0-20261208.5` to pick up an eBPF sandbox startup fix for kernels that
inline `do_readlinkat`. The extracted Linux payload is byte-for-byte identical
to `0.1.0-20261211.9` apart from the BuildXL version manifest and NuGet metadata.
It does not contain a new compiler-server fix.

A focused WSL2 Ubuntu 24.04 trial on kernel `6.18.64.2-microsoft-standard-WSL2`
used strict eBPF, four jobs, the pinned SDK `12.0.100-alpha.1.26609.104`, and
TestFx source `91a9d159c5a71b771ec2f38f046d577b59f52b40`. It ran
`eng/buildxl.ps1 -Project src/MTP/Microsoft.Testing.Platform/Microsoft.Testing.Platform.csproj -Configuration Release -CI -Jobs 4`
with a fresh output and action cache for each invocation. The new pin passed
all four pips with Linux shared compilation disabled (the default). With shared
compilation forced on in the disposable checkout, both pins failed with DX0041
naming the surviving `VBCSCompiler` apphost. Keep shared compilation and the
Linux replacement pilot disabled.

The earlier eBPF attach failure used BuildXL `0.1.0-20261030.6` on
`6.18.58.1-microsoft-standard-WSL2`. We did not retest that kernel; the successful
trial used both a different kernel and a different BuildXL version.

The previous pin's three cache-cold hosted runs
([1742750](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1742750),
[1742444](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1742444),
[1742146](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1742146))
took a median of 1,362 s (range 1,331–1,470 s) for the Linux BuildXL producer
step versus 491 s (474–535 s) for the matched Arcade producer step. These
are pre-bump hosted timings, not a hosted benchmark of the new pin.

## 2026-12-16: side-by-side build and pack on Windows and Linux

Run full BuildXL build and pack next to the Arcade jobs on every eligible PR,
main, and manual build, so performance can be compared over many runs before
either OS is switched over. Arcade remains the producer for PR packages, tests,
and coverage; BuildXL outputs are only retained for comparison. Package diffs
are post-processed manually from the published artifacts.

- **Windows** (`eng/pipelines/jobs/buildxl.yml`, Debug and Release): the
  existing side-by-side job now runs the pilot's validated invocation,
  `-MSBuildRuntime FullFramework -Pack -FastAcceptanceTest -CI`, after
  installing Windows SDK 10.0.16299 (as the Arcade Windows job does, for the
  UAP projects) and the same `InstallDotNetCore` preparation. The .NET Core runtime would skip UAP and
  could not produce Arcade's package set. It keeps the change journal, the
  action cache, the Bazel-matched unit suites, and the cache summary, and its
  `buildxl-<Configuration>-Attempt<N>` artifact now includes `packages`.
- **Linux** (`eng/pipelines/jobs/buildxl-linux.yml`, Release): a new job runs
  the pilot's preflight, root-owned eBPF provisioning, and
  `NonWindowsTests.slnf` build and pack, with the same PR-discarding action
  cache. It publishes `linux-buildxl-package-evidence-Attempt<N>` (packages and
  `SHA256SUMS`) and `buildxl-linux-Release-Attempt<N>` (engine and MSBuild logs,
  including `BuildXL.stats` and `phase-timings.json`).

`EnableBuildXL` (default `true`) controls both jobs. Each is omitted while its
OS's replacement pilot is selected, because the pilot runs the same work in the
Arcade job. Both jobs stay blocking, matching the Windows job's established
policy: a BuildXL failure is reported rather than hidden.

**Pack without hardlinks.** The first hosted run (build 1734138) failed in
both Windows legs. The pack shards' no-build `Pack` reran
`GenerateVersionSourceFile`: MSBuild reported the source template as newer than
the graph's just-built `BuildInfo.cs`. It also rewrote restore asset caches and
generated XLF resources, and BuildXL blocked those writes (DX0500 `DW`,
`UnauthorizedAccessException`). This job initializes the change journal, so
BuildXL hardlinked outputs from its cache. The pilots, which passed with the
same arguments, ran on agents without an active journal, where the driver
already disables hardlinks. In Windows journal mode, `-Pack` now passes
`/useHardlinks-` while keeping journal-backed input tracking; Linux is
unchanged.

Not decided here: Linux shared compilation remains disabled pending the BuildXL
engine fix, so Linux was 2.74x slower cold in the last matched pair. Switching
an OS from Arcade to BuildXL needs repeated side-by-side data that shows a
consistent end-to-end advantage, and remains a separate change.

Validation: `python -m unittest test_buildxl_pipeline` from `.github/scripts`
passed all 67 tests. Run against unchanged `main`
(`38ba16bd2d4d1f020170e03d6d995abf92548118`), the new Windows prepare/package
and full-command tests and the Linux import gate test failed at their
assertions. The Linux job contract test errored because the template does not
exist there.

## 2026-12-14: opt-in Windows hosted pilot

The Linux sandbox issue does not block Windows. Trial the new producer in the
existing Windows Debug and Release matrix, not in another job. Select the pilot
only on a manually queued `dev/*` branch run with `EnableWindowsBuildXLPilot`
set to `true`. Keep automatic PR validation,
main, release branches, the official pipeline, and non-Windows jobs unchanged
until the hosted trial passes. Suppress the supplementary Windows BuildXL
matrix for that run only; it would repeat the work and cannot prove that the
existing Windows jobs can consume BuildXL outputs.

The Windows job owns tool and runtime preparation, then BuildXL owns restore,
build and pack for `TestFx.slnx` using desktop MSBuild (including classic UWP),
the SDK and runtimes in `global.json`, and the checksum-pinned Windows BuildXL
deployment. Its outputs are the configuration-matched `-ci` Shipping and
NonShipping packages, test binaries and generated settings under the existing
`artifacts` layout, and the auxiliary acceptance package feed. Keep the
existing no-build test, acceptance payload, shard, and coverage steps. A failed
bootstrap, restore, build, pack, or package verification fails the job rather
than falling back to Arcade. Cancellation remains owned by the pipeline task;
there is no new background producer, shared output directory across jobs, or
cache snapshot reuse in this pilot.

The existing Release experiment below establishes local producer feasibility
with BuildXL `0.1.0-20261030.6` and the repo-pinned SDK, not hosted parity.
Before cutover, require both Windows configurations on the hosted image, the
existing Windows tests and Release acceptance shards, and their published
results and coverage. In particular, verify the `MSTest.TestAdapter` classic
UWP entries, the x64 and arm64 controller assets, and the three acceptance
package feeds with the existing package verifier and packed consumers. A missing
package or unsuccessful producer must not result in a successful consumer run.
This pilot is non-shipping: Arcade signing is not performed by the BuildXL
producer, and the dedicated Windows app-activation job stays on Arcade. The
TestFx pipeline owner owns the pilot and removal of the temporary flag once the
default cutover is qualified; no servicing or downstream rollout is proposed.

The first isolated Windows run bootstrapped the pinned SDK and runtimes, then
failed before the graph ran: the old `mseng/PipelineTools` package feed returned
`TF1600012` (disabled). The
[upstream public bootstrap](https://github.com/microsoft/BuildXL/blob/b1a8c9f5c98d8a8938ac942615bea5bd63506984/Shared/Scripts/BuildXLLkgVersionPublic.cmd)
now uses `artifacts-public/PublicTools`. An anonymous download from that feed
of `Microsoft.BuildXL.win-x64` `0.1.0-20261030.6` matched the existing SHA-256
pin. The driver switches feeds without changing the engine version or hash.
The updated driver also downloaded and extracted the pinned executable from
an empty BuildXL tool cache (`-PrepareOnly -SkipRestore`, exit 0).

On the same source revision and pack changes as the pilot, a separate local
Windows Release build used that checksum-matched tool. The Arcade
`InstallDotNetCore` bootstrap exited 0, and
`.\eng\buildxl.ps1 -Configuration Release -MSBuildRuntime FullFramework -Pack -ConventionalLayout -FastAcceptanceTest -CI -OutputId windows-pr-pilot`
exited 0 with SDK `12.0.100-alpha.1.26571.102` and desktop Visual Studio Insiders
MSBuild. Restore took 132 seconds; the cold graph ran 210 pips in 695 seconds
with no hits. `.\eng\verify-nupkgs.ps1 -configuration Release` exited 0:
the build produced 32 Shipping and 1 NonShipping package, plus both auxiliary
feed packages.

The pipeline's staging script copied all six payload directories into a
separate Windows checkout; all 33 package hashes matched across the transfer.
After restoring with `FastAcceptanceTest=true`, `dotnet test --no-build` ran
three selected `net12.0` x64 cases: the classic UWP builder hook and complete
x64/arm64 controller payload in MSTest acceptance (2/2), and generated
PackagedApp builder registration in MTP acceptance (1/1). Both hosts exited 0.
The generated consumer's assets file matched the SHA-512 hashes of the staged
`Microsoft.Testing.Platform.MSBuild` and
`Microsoft.Testing.Extensions.PackagedApp` `3.0.0-ci` packages. Local commands,
hashes, binlogs and TRX are in `artifacts/buildxl-pr-trial/windows-pilot-*`.
This does not exercise hosted template expansion, full sharding, result
publication, Debug execution, or packaged-app activation.

Local pipeline contract evidence on `6a05f18b37ec03f3a7f220cf98520ead87b1e848`
plus the working-tree changes: `python .github\scripts\test_buildxl_pipeline.py`
passed all 60 tests. In isolated copies, removing the manual-trigger check and
making BuildXL failures non-blocking each failed its corresponding new contract
test (exit 1, one assertion failure); the same selections passed with the pilot
intact (exit 0). The default Windows steps match the baseline exactly after
excluding the pilot branch. These are local YAML and script checks, not Azure
Pipelines template expansion or hosted job execution.

### First hosted comparison

The existing [TestFx pipeline](https://dev.azure.com/dnceng-public/public/_build?definitionId=209)
ran [BuildXL](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1728094)
and [Arcade](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1728098)
on source `8f25adc5fcfa4d99346a5e841c32e621b1a06d5d`. Both runs were manual,
kept tests enabled and four Release acceptance shards, and used the same
`windows.vs2026preview.scout.amd64.open` image version `2026.1112.023519`.
Only `EnableWindowsBuildXLPilot` differed; `EnableBuildXL=false` in both runs
prevented a supplemental BuildXL leg.

| Windows configuration | Arcade producer | BuildXL producer | BuildXL delta |
|---|---:|---:|---:|
| Debug | 1,016.8 s | 1,352.8 s | +336.0 s (+33.0%) |
| Release | 1,009.4 s | 1,430.3 s | +420.9 s (+41.7%) |

These are elapsed Azure task boundaries: the Arcade `Build` step versus
BuildXL SDK setup through package verification, including the BuildXL
restore, build, and pack task. They exclude queue time, shared prerequisites,
payload publishing, and tests. Both BuildXL graphs finished all 210 processes
with zero cache hits and passed package verification; both Release jobs
published `AcceptancePayload_Windows_Attempt1`. The Debug and Release jobs
passed and published Windows test-result artifacts in both runs. Their complete
job times were 2,640.1 s and 2,759.2 s for BuildXL versus 2,177.3 s and
2,275.9 s for Arcade.

At the 16:30 UTC readback, the first BuildXL shard and all four Arcade shards
had downloaded their run's payload. Acceptance completion and merged coverage
were not yet verified. This is one cold BuildXL sample per configuration,
not a warm-cache measurement. It does not support making BuildXL the default
on Windows.

### Why the pilot is slower than the supplemental BuildXL leg

The supplemental `buildxl.yml` leg (about 820–910 s for its BuildXL step,
versus 985–1,175 s for the Arcade `Build` step across seven recent runs) is
also cold, uses `/maxProc:4` on the same 4-core agents and produced 0–8
cache hits out of 226 processes. Cache reuse and scheduling concurrency are
therefore not the difference. Comparing side run 1727984 with pilot 1728094
(Release), BuildXL execution rose from 755.9 s to 1,221.5 s and summed
process time from 2,940.7 s to 4,511.0 s (+53%). Nearly every project took
1.5–3× longer; for example the `Microsoft.Testing.Extensions.UnitTests`
`net472` compile went from 40.3 s to 137.1 s and its analyzer time from
56.1 s to 237.1 s, uniformly across analyzers.

The pilot runs desktop Visual Studio MSBuild (`-MSBuildRuntime
FullFramework`, needed for the classic UWP projects); the side leg runs the
SDK's .NET MSBuild. That choice has two measured costs:

1. **Compiler server without tiered JIT.** Roslyn's .NET Framework `Csc` task
   sets `DOTNET_TieredCompilation=0` when the variable is unset
   (`RuntimeHostInfo.ShouldDisableTieredCompilation`, intended for Visual
   Studio startup), so the shared `bincore` compiler server it starts never
   promotes ReadyToRun code to tier 1. The pilot binlog shows this setting; the
   side binlog does not.
2. **A fresh .NET task host in every process.** Arcade's XliffTasks and
   Templating tasks are .NET-only, so desktop MSBuild starts the SDK task host
   (`MSBuild.exe /nodemode:2 /nodereuse:False`) in each BuildXL process
   (`NumProcesses` 3 instead of 1). A single Arcade MSBuild invocation can
   reuse it; BuildXL's per-project processes cannot. On .NET MSBuild these
   tasks load in-process.

A local experiment built the 90-process
`Microsoft.Testing.Extensions.UnitTests` closure cold with `-Configuration
Release -Jobs 4 -NoJournal`, pinned to four cores (affinity `0xF`, inherited by
BuildXL, MSBuild, and the compiler server), with a temporary pass-through of
`DOTNET_TieredCompilation` that was then removed:

| Variant | Wall | Execute | Summed process time | `Extensions.UnitTests` per TFM |
|---|---:|---:|---:|---:|
| .NET MSBuild | 403.1 s | 380.6 s | 1,412.9 s | 86.7–92.2 s |
| Desktop MSBuild | 490.0 s | 454.9 s | 1,743.7 s | 174.9–176.3 s |
| Desktop MSBuild, `DOTNET_TieredCompilation=1` | 442.5 s | 407.1 s | 1,520.7 s | 84.3–87.5 s |

Re-enabling tiered compilation removes the compile penalty: processes that
take 10 s or more summed 1,160 s, 1,419 s and 1,155 s respectively. The
remaining gap comes from processes under 10 s (218 s on .NET versus 293–331 s
on desktop MSBuild), which is the per-process desktop MSBuild and task-host
startup. A separate build tracked the compiler-server process ID and confirmed
that a single server lives for the whole build. Without CPU pinning, on 32
cores, the same variants took 123.1 s, 170.7 s and 168.6 s, so the
tiered-compilation cost only shows under CPU contention like the 4-core agents.

The Arcade build also uses desktop MSBuild (`MSBuildRuntimeType=Full`) and also
logs `Setting DOTNET_TieredCompilation to '0'`. That penalty therefore explains
why the supplemental .NET leg beats Arcade. It does not by itself explain why
the pilot is slower than Arcade; the per-process task host and desktop MSBuild
startup, which Arcade amortizes in one invocation, do. Smaller, pilot-only
costs are the `Pack` aggregator (88 s), the UWP target frameworks (about 80 s
in total), and a 100 s restore versus 40 s. FullHashing is not a material
cost: the BuildXL engine itself averaged 2–3% CPU in both runs, while the
machine averaged 95–99%.

The candidate follow-ups are:

- Pass `DOTNET_TieredCompilation=1` through the BuildXL environment for the
  desktop-MSBuild pilot. This is a one-line `config.dsc` change and removes the
  compile penalty measured above.
- Build everything except the classic UWP projects with .NET MSBuild and only
  those projects with desktop MSBuild. This also removes the per-process task
  host.

The first change is measured on hosted agents below; the second has not been tried.

### Hosted run with tiered JIT re-enabled

Commit `da0ca3695f19be1526f791eed571a06c02a72277` makes `config.dsc` pass
`DOTNET_TieredCompilation=1` to BuildXL processes only when
`TESTFX_BUILDXL_RUNTIME` is `FullFramework`, so the supplemental .NET MSBuild
legs keep their environment and cache keys. A local desktop-MSBuild build
confirmed that the `Csc` task no longer logs `Setting DOTNET_TieredCompilation
to '0'`. A fresh pair of manual runs used the same parameters as the first
comparison:
[BuildXL 1728684](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1728684)
and [Arcade 1728685](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1728685).

| Windows configuration | Arcade producer | BuildXL producer | BuildXL delta | Previous delta |
|---|---:|---:|---:|---:|
| Debug | 1,185.9 s | 1,281.2 s | +95.3 s (+8.0%) | +33.0% |
| Release | 997.6 s | 1,133.9 s | +136.3 s (+13.7%) | +41.7% |

BuildXL pip execution, which does not depend on the Arcade control's agent,
fell from 1,153.2 s to 1,047.0 s in Debug and from 1,221.5 s to 937.5 s in
Release. Both graphs again ran all 210 processes with zero cache hits, and
package verification passed. All four Windows Debug and Release jobs succeeded
in both runs. The Arcade Debug producer itself varied from 1,016.8 s to
1,185.9 s between the two control runs, so single-run deltas carry roughly
±15% agent noise.

The remaining gap comes from the per-process .NET task host, the serialized
`Pack` aggregator at the end of the graph (the last process ran alone for about
70 s), and the separate restore. A cold BuildXL build therefore still does not
beat Arcade. BuildXL can only pay off on PRs through cache reuse, which the
supplemental legs show is currently near zero.

## 2026-12-15: sharding and Linux pilot evidence

The Windows pilot now restores with `/m:$Jobs` and divides the pack tail into
independent graph shards. On hosted pair 1, BuildXL producer totals (SDK
preparation through package verification) were 1,164.6 s Debug and 1,118.9 s
Release; Arcade `Build` was 1,180.1 s and 1,125.4 s respectively (-1.3% and
-0.6%). Both runs completed successfully, including Windows Debug/Release,
Windows acceptance shards, application-model acceptance, and the Linux job.
This is one matched pair and not enough to establish a stable speedup.

On hosted pair 2, the same producer boundary measured 1,141.0 s Debug and
1,083.6 s Release for BuildXL, against 983.2 s and 964.0 s for Arcade (+16.1%
and +12.4%). The Windows Debug and Release jobs succeeded in both runs. Two
additional matched pairs on source `743f53ce628ef70ff0f83cbe256e9c5af63c09ed`
completed their producer tasks successfully. Pair 3 (BuildXL/Arcade runs
1730919/1730920) measured 1,146/1,006 s Debug and 1,125/998 s Release
(+13.9%/+12.7%). Pair 4 (1730921/1730923) measured 1,123/1,014 s Debug and
1,148/1,031 s Release (+10.7%/+11.3%). These two additional pairs both favor
Arcade; their overall pipeline runs were still processing downstream test and
coverage jobs when recorded. Across four pairs, only the first showed BuildXL
slightly faster. The present evidence does not justify enabling the Windows
pilot by default.

The Linux path is opt-in via `EnableLinuxBuildXLPilot`, only for manual
`dev/*` runs, and replaces the existing Linux Arcade build step rather than
adding another job. It preflights kernel 6.6+, required libraries, `sudo`,
`setcap`, and bpffs; downloads and hash-verifies the pinned Linux BuildXL
package before extracting it as root outside the checkout; and fails closed if
the eBPF sandbox cannot run. The existing no-build test template remains after
the producer. Local WSL setup is not treated as hosted-agent proof.

At source `3b54af7624578b387a45adb6aa6a159b9326e142`, the Linux BuildXL WSL
trial completed 162/162 pips, with no DX0500 and only DX15010 for the
unsupported Debian 13 distribution. Against the Arcade Linux package manifest
from the same source, all 33 package identities, versions, shipping
classifications, and normalized archive-entry sets matched. All 2,287 stable
entry payloads had identical SHA-256 hashes when both clones used the same
canonical `.git` remote and commit; only per-pack archive metadata containing
random IDs was excluded. The initial comparison used a remote URL without the
`.git` suffix and therefore changed embedded repository metadata; that run was
discarded for byte-parity claims.

Hosted Linux run 1730771 passed its prerequisite check on Ubuntu 22.04
(kernel `6.8.0-1077-azure`, non-interactive sudo and bpffs available) and
completed 162/162 BuildXL pips in 1,377.7 s. Its package verifier then failed:
`eng/verify-nupkgs.ps1` requires Windows-only UAP, WinUI and .NET Framework
payloads, and an independent run of that verifier on matched-source Arcade
Linux packages failed for the same missing entries. The Linux template now
omits this Windows-specific verifier, as the existing Arcade Linux job does.
In corrected hosted run 1730918, BuildXL build/pack passed and the unchanged
no-build test command reached its consumers, but failed on
`DrainDataAsync_Loop_ShouldFail [net11.0]`: it expected an
`InvalidOperationException`, which was not thrown. The same Linux `Test` step
passed in matched Arcade run 1730920 (30,260 passed, 622 skipped). The
BuildXL run had 30,259 passed, 622 skipped, and one failed. The failure is
addressed by [#12965](https://github.com/microsoft/testfx/pull/12965), merged
as `9e9ee162fc1ccaba7d797acceaf76d5d8af2c294`; the pilot branch is based on
`743f53ce628ef70ff0f83cbe256e9c5af63c09ed` and does not contain that fix.
A separate complete strict-eBPF no-build consumer run on the BuildXL output layout at source
`3b54af7624578b387a45adb6aa6a159b9326e142` passed all 14 modules: 30,251
passed, 631 skipped, zero failed. The hosted failure is not yet resolved by a
same-source test of the fixed product. Do not infer a candidate-only defect or
a clean hosted replacement from the local result; the next Linux pair must
include the merged fix in both producers.

The downloaded BuildXL artifact for 1730918 contains zero `.nupkg` files;
the Arcade artifact for 1730920 contains 33 packages and 2,287 stable entries.
The existing package-gathering `CopyFiles` step runs only on `succeeded()`, so
the test failure prevented package staging after the successful producer.
Hosted package parity was therefore not measured by this pair. For the next
Linux pair, preserve the normal test gate and capture the `Shipping` packages
or a manifest immediately after the producer succeeds, before consumer tests.
The pilot now copies the actual `Shipping` `.nupkg` files into a dedicated
pre-test pipeline artifact and writes a SHA-256 manifest beside them. A
manifest alone is insufficient to compare package entries and payloads, while
the existing post-test gather cannot preserve packages when a consumer test
fails. This does not change the consumer test gate or its failure semantics.
The artifact name includes `System.JobAttempt` so retrying the job after a
consumer failure can publish evidence without colliding with the prior attempt.
The refreshed branch merges `origin/main` at
`67020a351915692a974723d0002b3ab96a90f4d2`, so the next Linux pair will also
contain the #12965 drain-race fix absent from source `743f53ce`.

The refreshed BuildXL pilot run 1731161 then failed before build/pack with
`BuildXL Linux pilot preflight: missing libz.so.1`. Follow-up review found the
preflight's `ldconfig -p | grep -q` check runs under `pipefail`; an early grep
exit can SIGPIPE `ldconfig` when the cache output is large and falsely report
a missing library. The failed agent's linker cache was not captured, so actual
absence of `libz.so.1` is unconfirmed. The corrected preflight captures the
cache once, searches exact library-name tokens with `awk`, logs matching
entries, and still fails closed when a dependency is missing. In pilot
1731216, it passed on kernel
`6.8.0-1077-azure` and logged exact matches for `libelf.so.1`, `libz.so.1`,
and `libnuma.so.1`. The same-source Arcade control is 1731220; both builds
used source `043af95d21a3664c320565c90c6eca8ca1ea2104`.

The Linux BuildXL NuGet home stays outside the checkout and is keyed by the
full output path to preserve fingerprints without sharing scratch state across
checkouts. The driver locks that home before clearing it and holds the lock
through the build; overlapping invocations for the same output fail rather than
delete active state. `toolchain.json` records shared compilation as disabled for
Linux BuildXL builds and enabled for Windows BuildXL and direct MSBuild builds.
The focused driver and pipeline tests passed locally. With the tests retained
in isolated copies, restoring the old artifact name, leaf-only home identity,
unlocked cleanup, or constant provenance each failed its corresponding test.
The Bash preflight test also failed when the early-exit pipeline was restored,
the required `libz.so.1` check was omitted, or either failure guard was removed.
These checks do not replace the hosted package and consumer evidence below.
At PR head `1cbddc936d65e39cbc222efa9a5c353701d77946`, running
`python -m unittest test_buildxl_pipeline` from `.github/scripts` passed all 64
tests.

The follow-up review changes preserve the caller's `PATH` when selecting the
pinned SDK and tighten Linux pilot provisioning and scratch-directory isolation.
With the same tests retained, two PowerShell fixtures on WSL Debian reproduced
the incorrect path entries and scratch-directory placement on
`d3715d42964838ca4ce9ff360049b7d500830411`; both passed with the fixes.
The provisioning contract test failed on the old template and passed on the
updated template. These checks do not exercise hosted eBPF provisioning.

The pilot BuildXL build/pack and Linux no-build consumer test succeeded. Pilot
test log 214 reports 30,485 passed, 622 skipped, and 0 failed (31,107 total);
the control's identical consumer test in log 164 reports the same counts.
Pilot artifact 53922998 (`linux-buildxl-package-evidence`) contains 32
Shipping packages, all matching its producer `SHA256SUMS`. The same-source
Arcade Shipping artifact 53925468 was compared by package basename and
uncompressed archive-entry SHA-256: all 32 package names and all 2,270 stable
entry payloads match. The comparison excludes only `_rels/.rels` and NuGet
generated `package/services/metadata/core-properties/*.psmdcp` entries.
An independent follow-up download of Arcade artifact 53925468 had outer ZIP
SHA-256 `F5017398E1FADBAEED45BCDF6C56DBE804F972B044CB940C86902E70C61D364B`
and reproduced the 32-package, 2,270-entry comparison with no differences.
The original failed run's linker cache was not captured, so this verifies the
new host's prerequisites, not the actual `libz.so.1` presence on 1731161.
The full pipeline runs remain in progress while Windows acceptance partitions
and test-result publication finish.

The new Linux BuildXL producer step took 1,321 s (22m 01s), versus 483 s
(8m 03s) for Arcade: 2.74x slower. This is producer-step timing, not total job
duration. Windows was near parity in the same pair: BuildXL took 1,027 s
(17m 07s) Debug versus Arcade's 992 s (16m 32s), and 1,061 s (17m 41s)
Release versus Arcade's 1,046 s (17m 26s). The earlier Linux sample was also
2.84x slower (1,377.7 s versus 485.0 s). Across the 162 per-pip MSBuild
performance summaries from that sample, `Csc` accounts for 4,188 of 4,957
summed pip-seconds. The hosted machine had four CPUs and BuildXL ran
`/maxProc:4`.

Linux shared compilation is currently disabled because its compiler server
previously survived the pip boundary (DX0041). The pinned BuildXL Linux
breakaway rule only matches `dotnet VBCSCompiler.dll`, while Roslyn launches
the `VBCSCompiler` apphost when present. A focused WSL run with both
`UseSharedCompilation=true` and `useManagedSharedCompilation=true` confirmed
the gap: the 8-process `Microsoft.Testing.Platform` project trial failed 3
pips, with DX0041 naming
`.../Roslyn/bincore/VBCSCompiler` as the surviving child on netstandard2.0 and
net11.0. Related missing-dependency DX0500 reports also occurred. This
experiment used a disposable local clone and changed no BuildXL engine source.
Do not retry eBPF locally while another WSL consumer run is active; contention
previously caused DX14311 before graph construction and invalidated timings.

**Decision:** keep both pilot flags disabled by default. Hosted package and
consumer parity is now demonstrated, and Windows producer timing is near
parity, but Linux remains materially slower. A measured Linux path to remove
the cold-compiler penalty is still required before enabling the pilot. The
BuildXL PR owner owns the apphost breakaway fix; this TestFx pilot owner owns
the Linux template, package/consumer parity, and eventual cutover decision.

### Test-value evidence

| Contract / test case | Counterfactual | Without behavior | Correct implementation | Evidence / gap |
|---|---|---|---|---|
| Linux pilot remains manual `dev/*`-only, pins the driver/tool package consistently, and fails closed before invoking tests | Set `EnableLinuxBuildXLPilot` default to true in an isolated copy; YAML SHA-256 `5961FCFB9A3A35E0726D68858738D021501C0B2F0D419337B84DE3F999979C80` | Executed: same test failed at `self.assertIs(False, pilot["default"])`; one test failed, not setup | Executed: `python -m unittest -k test_linux_pilot test_buildxl_pipeline` passed; `python -m unittest test_buildxl_pipeline` passed all 61 tests | The copied subset included the pipeline test's `buildxl.yml` setup dependency. Hosted YAML/template expansion is established only for the executed runs, not by unit tests. |
| Linux preflight recognizes present linker-cache entries without `grep -q`/`pipefail` false negatives and rejects genuinely missing libraries | Restore the `grep -q` pipeline while retaining the new pipeline contract test; red comparison at base `4d5e0db44285c3295a781f6ebbaec373b528157a`, test-only patch `e4e2a8464e4af721805139f8101539ea353a99e0` | Executed: `python -m unittest test_buildxl_pipeline.BuildXLPipelineTests.test_linux_pilot_replaces_only_the_linux_arcade_build_and_fails_closed` exited 1; one test failed at the missing captured-cache assertion | Executed: the identical command exited 0 in an isolated worktree with corrected YAML; one test passed. A synthetic large-cache Bash fixture reproduced exit 141 for the old `pipefail` pipeline; the corrected preflight exited 0 with all entries and exited 1 with the explicit `missing libz.so.1` diagnostic when that entry was removed. Hosted pilot 1731216 passed preflight and logged all three exact linker-cache matches. | The original failed host's linker cache was not captured, so its actual library presence remains unknown. |
| Linux BuildXL packages are consumed by existing no-build tests | The initial run stopped at the Windows-only `verify-nupkgs` step before tests | Executed: hosted 1730918 had 30,259 passed / 622 skipped / 1 failed on the known `DrainDataAsync_Loop_ShouldFail [net11.0]` defect; matched Arcade run 1730920 passed 30,260 / 622 / 0 | Executed: hosted 1731216 BuildXL and 1731220 Arcade ran the same Linux no-build consumer; both report 30,485 passed / 622 skipped / 0 failed (31,107 total), in logs 214 and 164 respectively. | Older local strict-eBPF run passed 30,251/30,251 executed tests across 14 modules but is not the hosted parity proof. Full pipeline runs remain in progress while Windows acceptance partitions and test-result publication finish. |
| Hosted Linux BuildXL package artifact is available for parity analysis | Remove the new stage/publish steps from an isolated template copy and rerun `python -m unittest test_buildxl_pipeline.BuildXLPipelineTests.test_linux_pilot_replaces_only_the_linux_arcade_build_and_fails_closed` | Executed: test failed at the expected producer-to-package-evidence step-order assertion; hosted 1730918 artifact had zero `.nupkg` files because post-test gathering was skipped | Executed: `python -m unittest test_buildxl_pipeline` passed all 61 tests; staging fixture passed. Hosted pilot 1731216 published artifact 53922998 with 32 Shipping packages and a SHA-256 manifest; all 32 archive hashes match the manifest. | Same-source Arcade artifact 53925468 was also available and compared below. |
| Linux BuildXL package payload matches Arcade | Same-source, same-URL Arcade producer | Executed locally: package identities, normalized entry sets and all 2,287 stable entry payload hashes matched | Executed hosted for source `043af95d21a3664c320565c90c6eca8ca1ea2104`: artifacts 53922998 and 53925468 have 32/32 package basenames and 2,270/2,270 stable entry payload SHA-256 matches. Only `_rels/.rels` and NuGet-generated `.psmdcp` metadata entries are excluded. | Hosted comparison uses the exact same source SHA; package archives were verified against the BuildXL producer manifest. |
| Hosted Linux replacement improves or matches Arcade | Same-source Arcade build step | Executed: Arcade producer step 483 s (8m 03s) | Executed: BuildXL producer step 1,321 s (22m 01s) | BuildXL is 2.74x slower in this sample; this is producer-step timing, not whole-job timing. Shared compilation is disabled pending an engine fix. |
| Windows producer parity | Matched Arcade build step | Executed: pair 3 1,006 s Debug / 998 s Release; pair 4 1,014 s / 1,031 s; latest Arcade pair 992 s Debug / 1,046 s Release | Executed: pair 1 -1.3%/-0.6%; pair 2 +16.1%/+12.4%; pair 3 +13.9%/+12.7%; pair 4 +10.7%/+11.3%; latest BuildXL pair 1,027 s Debug / 1,061 s Release | Latest BuildXL producer was 35 s slower in Debug and 15 s slower in Release. This is near parity; overall pipeline runs still have Windows acceptance partitions in progress. |

## 2026-12-12: PR build and pack replacement results

This section supersedes the open conclusions of the 2026-12-11 entry below.
The goal is unchanged: replace the normal Windows and Linux PR build and pack
(instead of adding more legs), keep every existing consumer, and treat any
failure as a failure, with no silent Arcade fallback.

### Design

- **Build, then pack from the same graph.** `-Pack` generates
  `TestFx.BuildXL.Pack.proj`, an aggregator entry project that references every
  solution project. The graph builds each project as its own cached pip; one
  final aggregator pip runs `Pack` with `NoBuild=true` over those outputs.
  Separate per-project `Build;Pack` nodes dropped satellite assemblies, hit
  MSB4057 errors on non-packable projects, and caused double writes. A separate
  Pack-only invocation (2026-12-11) did not share ownership of the build outputs.
- `eng\buildxl\pack.targets` (imported only in pack mode):
  - disables the RAR state-file rewrite during the `NoBuild` pack;
  - points the per-TFM inner builds at the graph's existing nodes;
  - strips the controller-only global properties from reference queries.
  - The `MSTest.Sdk` and `PackagedApp.MSBuild` projects honor `NoBuild` for
    their pack-time payload builds.
- `-ConventionalLayout` writes `artifacts\bin|obj|packages\<Configuration>`, so
  `dotnet test --no-build`, `eng\verify-nupkgs.ps1`, and the acceptance tests
  consume BuildXL output without any path changes.
- `-FastAcceptanceTest` and `-CI` mirror the PR command line
  (`/p:FastAcceptanceTest=true` and Arcade's `-ci`, which sets
  `ContinuousIntegrationBuild=true`). Without `-CI`, packages get the `-dev`
  suffix instead of `-ci`.
- **Windows CI SymStore fix.** With `ContinuousIntegrationBuild=true` on Windows,
  Arcade imports `SymStore.targets`, whose output path has no RID. Both per-RID
  controller pack builds then wrote different PDBs to the same path (BuildXL
  DX0500 double write). Only the `win-x64` build deploys that PDB now. Under
  Arcade the last writer silently wins; PR builds do not publish symbols.
- Classic UWP builds with `-MSBuildRuntime FullFramework` (desktop MSBuild).
  The .NET Core MSBuild cannot build classic UWP.

### Windows results (Release, `FullFramework`)

Command, in a clean separate clone:
`.\eng\buildxl.ps1 -MSBuildRuntime FullFramework -Configuration Release -Pack -ConventionalLayout -FastAcceptanceTest -CI`.

| Check | Result |
| --- | --- |
| Cold build and pack (no change journal on that volume) | Exit 0, 210/210 pips, 9:07–11:41 wall time. |
| Package parity with Arcade `-pack -c Release` | Same 33 packages (32 Shipping and 1 NonShipping) and identical entry lists, including both controller RIDs and the UWP resources. |
| `eng\verify-nupkgs.ps1 -configuration Release` | Exit 0. An earlier exit 1 was the partial output of the DX0500 run. |
| Cache | Unchanged rerun: 210/210 hits. Changed input: 68% hits. Editing `pack.targets` correctly invalidates every pip. |
| Non-acceptance `--no-build` tests | 0 failures. PlatformServices net48/net462 crash at exit with 0xC0000005; Arcade-built output does the same. |
| Acceptance shards on BuildXL packages | MSTest.Acceptance 16/16 and MTP.Acceptance 10/10 passed. |

### Linux results (`NonWindowsTests.slnf`, Release)

Trials ran on a native WSL2 Debian 13 filesystem with the pinned
`Microsoft.BuildXL.linux-x64 0.1.0-20261030.6` package, the Detours sandbox, and
`UseSharedCompilation=false`. Debian 13 is not a supported BuildXL OS; it only
triggers warning DX15010.

- **Strict mode is blocked by a BuildXL bug.** 108 pips succeeded and 14 failed,
  all with MSB4018 from `CreateAppHost`.
  - .NET `HostWriter` always creates an anonymous memory-mapped file (memfd)
    and has no opt-out. BuildXL's native Detours interposer checks `ftruncate`
    against the fd path `/memfd:... (deleted)` and denies it as an undeclared
    write, which surfaces as EPERM.
  - BuildXL's managed sandbox layers already ignore `/memfd:` paths. Its own
    test of this case only runs with unexpected accesses not treated as errors.
  - This reproduces on the small `MSTest.GlobalConfigsGenerator` project.
- **Rejected workarounds:**
  - Disabling the ptrace sandbox has no effect.
  - An untracked scope cannot cover the memfd path, whose parent is `/`.
  - `UseAppHost=false` breaks graph construction (DX11415) when passed as a
    global property. The packaged-app controller ships its own apphost, so
    disabling it would drop payload anyway.
  - With BuildXL `0.1.0-20261030.6`, eBPF failed to load under WSL2
    (`do_readlink_entry: -ENOENT`). This was not a hosted Ubuntu trial.
- **Non-blocking mode works.** `/unsafe_UnexpectedFileAccessesAreErrors-` gives:
  - Exit 0, 153 pips, 33 packages in 603 s cold. Arcade's cold
    `cibuild.sh --pack` baseline took 363 s on the same machine.
  - **Zero** unexpected-file-access warnings across the whole graph;
    `BuildXL.wrn` contains only DX0902 and DX15010.
- **Package parity.**
  - Against the Arcade Linux baseline: the same 33 packages, 0 entry-list
    differences, and nuspecs that differ only in version and repository commit.
  - With both producers at the same checkout path and commit, 2,243 of 2,254
    package files are byte-identical. One DLL differs only in deterministic IDs.
  - The other 10 DLLs embed an older commit SHA in their SourceLink data, and
    that cascades into MVIDs. BuildXL's MSBuild resolver deliberately untracks
    `.git`, so after a commit-only change a cache hit can replay the previous
    commit's SourceLink and informational-version data. That is acceptable for
    unpublished PR validation, but disqualifying for shipping builds.
- **Consumers.**
  - `dotnet test --solution NonWindowsTests.slnf --no-build -c Release`
    including acceptance: 30,882 total, 30,250 passed, 631 skipped, **1 failed**.
  - The one failure,
    `PackagedNet6Consumer_WhenSiblingApphostCannotExecute_RetriesThroughDotnet`,
    comes from the environment: the trial ran as root. The test sets mode
    `u=rw,g=x` and expects EACCES, but root may execute a file with any execute
    bit. A mode-0610 script runs as root (exit 0) and fails as `nobody` (exit 126).
  - An earlier run, before packages existed, failed only acceptance tests
    ("expecting to find a single NuGet package"); every non-acceptance test passed.
- A run that reused a local cache damaged by WSL restarts failed with DX2703
  ("could not locate the CasHash entry"). That is a cache-store integrity issue
  outside the sandbox: a corrupted cache must fail the build, as it did, rather
  than produce outputs.

### Test-value evidence

Every fault below is caught by an executed red/green check:

| Fault | Red (without the change) | Green |
| --- | --- | --- |
| Per-project `Build;Pack` nodes | Satellite assemblies missing from packages; MSB4057; DX0500 | Aggregator pack: 33 packages with Arcade-identical entry lists |
| No CI parity switch | Package versions with `-dev` instead of `-ci` | `-CI`: `MSTest.TestFramework.5.0.0-ci.nupkg` |
| Controller SymStore with `-CI` | DX0500 on `SymStore\...\mstest-appmodel-controller.pdb`, exit 1 | 210/210 pips, one x64 PDB per TFM, `verify-nupkgs` exit 0 |
| Linux Detours memfd | 14 `CreateAppHost` EPERM failures, exit 1 | No green in strict mode yet; non-blocking mode reports zero violations |
| Pack-targets contract | `test_pack_targets_load_only_in_pack_mode_and_address_graph_nodes` fails on the second controller group until the SymStore guard is asserted | `python .github\scripts\test_buildxl_pipeline.py`: 58 tests pass |

### Decision and cutover plan

- **Windows is ready for a CI trial** of the PR job. In
  `eng\pipelines\steps\build-test-windows.yml`, replace `CIBuild.cmd ... -pack`
  with:
  1. Arcade toolset and runtime restore only, so the `global.json` runtimes the
     tests need are installed;
  2. `eng\buildxl.ps1 -MSBuildRuntime FullFramework -Configuration
     $(_BuildConfig) -Pack -ConventionalLayout -FastAcceptanceTest -CI`;
  3. an explicit `eng\verify-nupkgs.ps1`, because Arcade's
     `_VerifyNuGetPackages` no longer runs;
  4. the unchanged test and acceptance steps.

  Then remove the separate BuildXL legs.
  - The PR job loses Arcade's signing validation; the official build keeps it.
  - The cache must use the GitHub remote identity.
- **Linux is not ready.** The driver needs a Linux path (`linux-trial.ps1`
  shows what it must do). Strict sandboxing needs either:
  - the eBPF sandbox validated on the real `build.ubuntu.2204.amd64.open` agent
    (bpffs, libelf1, libnuma1, and the required capabilities); or
  - a fixed BuildXL release (memfd paths ignored by the native interposer).

  The fallback option is non-blocking mode plus a gate that fails the job when
  `BuildXL.wrn` contains any unexpected-access warning. That keeps the observed
  zero-violation property enforced, but it relaxes the sandbox's guarantee from
  "blocked" to "detected", which is a team decision rather than an
  implementation detail.
- PR YAML is unchanged until a CI run proves the hosted agents. The official
  build stays on Arcade.

## 2026-12-11: qualify BuildXL as the PR build and pack producer

### Problem and contract

The requested end state replaces normal **Windows and Linux PR build/pack
steps**, rather than keeping extra BuildXL legs. The official shipping build
and release branches are not part of this rollout. Existing PR tests, package
checks, application-model coverage, and acceptance sharding must not disappear.
The existing pipeline stays authoritative until the replacement passes the
same consumers. This session owns the experiment and any resulting integration.

The producer is the checksum-pinned BuildXL deployment, the repository-pinned
.NET SDK, and (for classic UWP) an explicitly selected Visual Studio desktop
MSBuild. Consumers are the existing no-build unit/integration commands, generated
acceptance assets restoring the current MSTest/MTP packages, package-shape
verification, and Windows acceptance payload shards. Restore and graph execution
must agree on toolset, configuration, target frameworks, and global properties.
Build, restore, graph, pack, and verification failures remain failures; there is
no silent Arcade fallback. The invoking task owns cancellation and child teardown.
Test execution remains uncached. Build-only, build/pack, and different toolsets
must not share unqualified output or cache identities.

| Requirement / risk | Trial and acceptance criterion | Surface / gap |
| --- | --- | --- |
| Classic UWP survives Windows replacement | Desktop resolver builds `MSTest.Uwp` and adapter, followed by full-solution `Build;Pack`; package shapes and `WindowsApplicationModelPackageTests` require the classic assets. | Nonvisual package contract; real activation remains separately required. |
| Linux does native scheduled work | Run the pinned Linux engine on a native Linux filesystem, first a small project and then `NonWindowsTests.slnf` build/pack. Verify real no-build consumers. | Local WSL is not proof of hosted Ubuntu compatibility. |
| Existing consumers find the new outputs | Preserve or explicitly configure bin/obj/package locations, coverage settings, auxiliary acceptance feeds, and shard payloads. | No stale Arcade output may satisfy a BuildXL trial. |
| Cache is correct, not merely fast | Cold, unchanged, changed-input, missing-output, and deliberate-failure trials with distinct output IDs; preserve engine statistics and binlogs. | Compare equal workloads before reporting speedups. |
| Complete package payload | Compare normalized archive entry sets and relevant contents, including both controller RIDs and UWP resources; run the existing package verifier. | Package counts alone are insufficient. |
| No loss of CI validation | Replace existing PR build steps only after consumer parity; retain main/nightly/shipping authority and fail-closed errors. | Hosted execution is not established by YAML tests. |

### Research and experiments

- Source baseline: `6a05f18b37ec03f3a7f220cf98520ead87b1e848`.
- The existing driver selects `DotNetCore` and skips classic UWP. Upstream
  supports `FullFramework`, and the exact pinned Windows package contains
  `tools/MsBuildGraphBuilder/net472/ProjectGraphBuilder.exe`. This establishes
  an available route, not a successful UWP build.
- Debian 13 under WSL2 is available, with PowerShell 7.5.4 and kernel BTF.
  The pinned `Microsoft.BuildXL.linux-x64` package exists on the same public
  feed. Trials must not change host kernel settings or shared installations.
- Baseline `python .github\scripts\test_buildxl_pipeline.py`: exit 1, 54
  tests, six failed subcases in the existing controller-pack override parity
  test and one SDK-dependent skip. The production package now includes
  win-arm64 as well as win-x64, but BuildXL's override still packs only x64.
  This is directly in scope for build/pack replacement.
- Initial Windows Arcade Release build/pack
  (`.\build.cmd -pack -c Release -bl /p:UpdateXlfOnBuild=false`) overlapped
  the isolated-output BuildXL experiment in the same checkout. It exited 1
  with missing `artifacts\obj\...\ref`/`refint` directories. BuildXL's
  shared-opaque scrubbing can touch default obj directories despite an
  `OutputId`; concurrent producers in one checkout are not an isolation
  boundary. This attempt is invalid baseline evidence. Subsequent Arcade
  baseline work uses a separate task-owned clone.
- The first desktop-UWP attempt exited 1 before scheduling: DScript requires
  the literal `DotNetCore | FullFramework` union, not an arbitrary environment
  string (DX9234). A literal-valued ternary fixed configuration evaluation.
- The next desktop-UWP graph scheduled 13 process pips: 11 succeeded, one
  failed, one skipped. Classic UWP reached the Windows resource targets but
  failed MSB4252 on `GetPackagingOutputs` for its `TestFramework` reference.
  The existing WinUI graph-target declaration must cover classic UWP too;
  neither disabling isolation nor dropping that framework is acceptable.
- Linux SDK/workload bootstrap completed, but its first restore/build command
  passed `--projects` a relative path, which Arcade resolved under its toolset
  project (MSB3202). Subsequent probes use an absolute entry-point path. The
  Linux engine starts after granting execute permission to task-owned extracted
  binaries; NuGet ZIP attributes alone did not mark `bxl` executable.
- The negotiated-framework fix subsequently built classic and modern UWP with
  desktop x64 MSBuild: `-MSBuildRuntime FullFramework -Project
  src\MSTest\MSTest.Uwp\MSTest.Uwp.csproj -Configuration Release -OutputId uwp
  -Jobs 8 -NoJournal -SkipRestore`, exit 0, 13 process pips and two cache hits.
  Both assemblies were verified in the redirected output. This proves native
  graph compilation, not app activation.
- The separate baseline clone at the baseline commit completed
  `.\build.cmd -pack -c Release -bl /p:UpdateXlfOnBuild=false`, exit 0:
  32 Shipping packages, one NonShipping package, and the existing package
  verifier passed. This is a local Release baseline, not PR signing parity.
- The x64 desktop toolset cannot parse the full `.slnx` through the pinned
  graph builder: its directory lacks `Microsoft.VisualStudio.SolutionPersistence`.
  The primary VS `Bin` toolset resolves that dependency, but its executable is
  **32-bit**. With that toolset the full native `Build;Pack` graph ran 233
  processes: 151 succeeded, six failed, 76 skipped, exit 1. Four failures
  collect compatibility facades before they build; two are arm64 controller
  transitive-reference queries inheriting its private RID selector.
- A subsequent Windows experiment made the framework **outer pack**
  node depend on its companion projects and collect their payloads. Inner
  framework compilation cannot depend on the facade/UI projects, which
  themselves depend on the inner framework. Moving collection to the outer
  node was intended to preserve the dependency DAG; merely adding inner
  references would cycle. It did **not** solve ordering: the outer pack still
  collected before the facade existed. The run exited 1, with 155 processes
  succeeding, three failing, and 75 skipped. The failed collection override
  was removed, not left as a purported fix. Its source is retained locally as
  `pack-companions-failed.targets`. A distinct pack-stage graph/target
  protocol needs investigation; collecting companions in framework inner
  builds cannot introduce a cyclic dependency.
- Removing the private controller RID from late-added transitive-reference
  queries fixed the first controller failure. Compilation then reached
  `Microsoft.Testing.Extensions.CodeCoverage`'s
  `MsCoverageExtensionReferencedPathMaps`, whose nested MSBuild query
  transforms `AnnotatedProjects` to bare paths and forwards the private RID.
  It does not honor reference removal metadata or
  `_GlobalPropertiesToRemoveFromProjectReferences`. That package boundary
  remains an MSB4252 blocker; suppressing coverage mapping is not parity.
- The complete Windows **Build-only** graph passed with the primary desktop
  toolset: `.\eng\buildxl.ps1 -MSBuildRuntime FullFramework -Configuration
  Release -OutputId wbuild -Jobs 8 -NoJournal`, exit 0, all 230 process pips
  succeeded with zero cache hits. Repeating that command with `-SkipRestore`
  passed with **230/230 process cache hits** and zero executed processes.
  The reported elapsed times were 4:32 and 0:28. These are not controlled
  comparisons with Arcade and do not establish a speedup or changed-input
  invalidation correctness. Logs are `windows-complete-build.log` and
  `windows-complete-warm.log`; their statistics/toolchain records were
  preserved under `complete-build` and `warm-build` before subsequent runs.
- The existing no-build consumer
  `.\eng\buildxl\run-unit-tests.ps1 -Configuration Release -OutputId wbuild
  -TestJobs 4 -TestTimeoutSeconds 600` passed, exit 0. Its 13 outer TRX files
  independently total **Passed: 19357, Failed: 0, Skipped: 45**
  (19402 selected, 19357 executed). Every retained TRX SHA-256 matches
  `artifacts\buildxl-runs\wbuild\logs\unit-tests\unit-test-timings.json`.
  The nested `eqt-child-...\child.trx` is an intentional child test artifact,
  not a fourteenth suite. The assemblies target net10.0, but this runner's
  SDK runtime policy uses runtime `12.0.0-alpha.1.26571.102` with
  `LatestMajor` roll-forward; it does not prove the full PR TFM/runtime matrix.
  The combined 13-suite results were opened in the local results canvas.
- Native Debian execution passed restore but lacked `libnuma`. A task-local
  library lets the engine start, not its sanitized-environment eBPF daemon:
  three initialization timeouts, then exit 255 with DX14311/DX0059.
- A disposable Ubuntu 26.04.1 container, a distribution supported by the
  pinned engine, was run on its native writable layer, not a Windows source
  bind mount. `libnuma1`, `libelf1t64`, `binutils`, `libcap2-bin`, and `sudo`
  were installed only inside the owned container. BPF/PERFMON/SYS_RESOURCE
  capabilities were insufficient: the daemon executable's file capabilities
  require DAC_OVERRIDE/SYS_ADMIN/SYS_NICE. Adding SYS_ADMIN/SYS_NICE allowed
  launch; mounting bpffs **inside the private container namespace** allowed
  loading to proceed. The eBPF attempt with BuildXL `0.1.0-20261030.6` still
  exited 255:
  `libbpf: prog 'do_readlink_entry': BPF program load failed: -ENOENT`,
  followed by DX14311/DX0059. The host kernel is
  `6.18.58.1-microsoft-standard-WSL2`. This was a BuildXL eBPF/kernel-boundary
  failure, not a command-sandbox restriction or proof that native Ubuntu CI
  cannot work. No shared kernel, sysctl, WSL setting, or service was changed.
- The exact engine's verbose help also advertises its alternate Linux
  Detours backend and static-binary ptrace fallback. A separate trial keeps
  `/sandboxKind:Default` enforcement, selects `/enableLinuxEBPFSandbox-`
  and `/enableLinuxPTraceSandbox+`, and does **not** disable sandboxing.
  It reaches native project execution and rejects an undeclared NuGet mutex
  write. Redirecting `NUGET_SCRATCH` into owned outputs and excluding only
  its `lock` subdirectory gets past that failure. Tracked shared compilation
  then fails augmented-access reporting and leaves a compiler-server child;
  disabling shared compilation explicitly in both the resolver and MSBuild
  properties passes the small graph: six executed processes, exit 0.
  These are scratch-driver experiments, not delivered Linux support.
- Repeating the small Linux trial after applying the recorded implementation
  patch passed with six executed processes; its immediate `-SkipRestore` run
  passed with **6/6 cache hits**. The Linux clone subsequently needed its empty
  `.git/refs` directory restored to be recognized by Git. Moving its metadata
  with `git init --separate-git-dir` outside the shared output root and mounting
  that directory read-only preserved the source revision for further trials.
  Preservation of an ordinary checkout's Git directories is an additional
  rollout gate, not something to hide by disabling Git metadata.
- The patched Linux `NonWindowsTests.slnf` graph restored successfully and
  scheduled 164 processes: **108 succeeded, 14 failed, 42 skipped**, exit 1.
  Executable projects failed `CreateAppHost` with `UnauthorizedAccessException`
  / `Operation not permitted` in
  `MemoryMappedFile.CreateSharedBackingObjectUsingMemoryMemfdCreate`.
  This includes the global-config generator, controller apphosts, and test
  hosts. The same pinned SDK, source, restored packages, and redirected outputs
  built `MSTest.GlobalConfigsGenerator` **outside BuildXL** in that same
  container, exit 0, and produced its executable under `Release/net12.0`.
  Thus this is a remaining Detours/.NET 12 compatibility boundary, not a
  general inability of that container to create apphosts. Disabling apphosts
  would remove required package/test assets and is not an acceptable workaround.
- The aggregate Windows Pack-only trial scheduled one sandboxed MSBuild pip
  in documented legacy isolation mode, using the previously built native
  outputs and ordinary product pack targets. It exited 1 when the analyzer
  global-config generator could not find
  `wbuild\bin\MSTest.Analyzers.Package\Release\netstandard2.0\MSTest.Analyzers.dll`.
  Expected MSTest output directories were absent afterwards. This separate
  invocation has no declared graph dependencies on the prior Build outputs;
  a sequential shell barrier alone does not establish output preservation or
  ownership. It is not a working alternative, and any partial conventional
  package outputs from this attempt are **not** a qualified feed. Its scripts
  remain task-local; the production driver is unchanged by the experiment.
- Rerunning the original Windows Build-only command after that failed pack
  experiment restored the complete native outputs: exit 0, 230 successful
  pips, 56 cache hits and 174 executions. The 13 no-build consumer suites were
  then rerun successfully. This confirms usable final build outputs, not
  cross-phase cache isolation; the much lower hit count is another reason not
  to adopt the aggregate prototype without ownership/invalidation analysis.

### Test-value evidence

The implementation is uncommitted on baseline
`6a05f18b37ec03f3a7f220cf98520ead87b1e848`. The five implementation/test files
are captured in `artifacts\buildxl-pr-trial\implementation.patch`, SHA-256
`CF5CAD24E95DCA73D659392B3293AB4379EBAB643D60508540603A314F253E12`.
Documentation changes are outside that executable patch identity.

`python .github\scripts\test_buildxl_pipeline.py` passed all 57 tests, with
no skips. `python artifacts\buildxl-pr-trial\counterfactual.py` exited 0
only after checking the following **executed targeted counterfactuals**.
The same tests/assertions are retained in isolated temporary comparisons;
neither the source checkout nor shared SDK/cache contents are mutated.

| Contract / test | Without the behavior | Correct implementation | Boundary / gap |
| --- | --- | --- | --- |
| `test_desktop_runtime_retains_classic_uwp_in_restore_and_graph` | Forcing UAP suppression fails both FullFramework build/pack subcases; default SDK subcases pass. | Passed. | Checks actual driver settings and resolver contract; real UWP compilation also passed. |
| `test_classic_uwp_packaging_queries_the_negotiated_reference_framework` | Removing the helper executes both queries; classic UWP fails with `uap10.0.16299` instead of `netstandard2.0`. | Both queries passed, preserving Release/AnyCPU. | Real MSBuild task execution, not a string-only fixture. |
| `test_controller_rid_does_not_leak_into_late_project_reference_queries` | Removing the late-reference property strip fails with `selector=win-arm64`; the direct reference remains correct. | Both reference queries passed. | Does not fix CodeCoverage's separate metadata-dropping query. |
| Two-RID package override | Existing product/override metadata parity assertions pass. | Complete native package unverified. | A passing XML contract test is not a successful Pack graph or package-consumer result. |

These are three executed test methods and four intended failing subcases,
with zero setup errors or skips. Counterfactual harness exit 0 means the faults
were detected, not that the mutated tests passed. Logs and scripts are retained
in the task-owned trial directory; they have not been published.
After the isolated comparisons, the same three methods were rerun together
with `python .github\scripts\test_buildxl_pipeline.py
BuildXLPipelineTests.test_desktop_runtime_retains_classic_uwp_in_restore_and_graph
BuildXLPipelineTests.test_classic_uwp_packaging_queries_the_negotiated_reference_framework
BuildXLPipelineTests.test_controller_rid_does_not_leak_into_late_project_reference_queries -v`:
exit 0, three passed, zero skips. This completes the focused green/red/green
sequence; `green-after-counterfactuals.log` retains the final green.

Parallel-safety scope is Python `unittest` with per-test temporary projects
and bounded child processes. No MSTest assembly scheduling or process-global
test environment is changed. SDK files are borrowed read-only; comparison
junctions and temporary directories are removed by their owning harness.

### Alternatives and decision

Keep the current authoritative jobs while qualifying native BuildXL scheduling.
Wrapping an entire Arcade invocation in one cached process would not establish
project-level scheduling or reliable dependency tracking. First try desktop
MSBuild for the Windows graph and SDK MSBuild for Linux. A split Windows graph
is a fallback design to investigate only if the desktop full graph cannot build
modern projects; the successful complete Build-only run did not require a split
compilation graph. The aggregate pack trial kept that native Build and
ran a subsequent aggregate solution Pack-only pip under BuildXL's documented
legacy MSBuild isolation mode, scoped to that aggregate node. This lets Pack
perform ordinary nested metadata/controller queries without pretending they
are independent project-level Pack nodes. It is not a wrapper around the whole
Arcade build. The tradeoffs are coarse pack caching, a sequential phase barrier,
and possible output-ownership/cache interactions. It must prove tracked inputs
and outputs, both controller RIDs, solution package verification, consumer
provenance, warm reuse, and failure propagation before adoption. It is not
implemented in the production driver or equivalent to a qualified `Build;Pack`
resolver graph. No production pipeline cutover is justified by tool availability
or compilation success alone.

### Validation and open questions

Trial logs are task-owned under `artifacts\buildxl-pr-trial`; outputs remain
redirected and are not safe for concurrent Arcade work in the same checkout.
Complete Windows compilation, one warm-cache run, the existing 13-suite smoke
consumer, and the focused counterfactuals have passed. Full native Pack,
normalized package contents and package verification, package-consuming
acceptance tests, full PR test/runtime matrix, signing flags, conventional
payload layout and acceptance shards, application activation, and supported-host
Linux build/pack and cache-correctness qualification remain outstanding.
The experimental driver is still Windows-only. Current normal producer jobs
and supplementary BuildXL jobs remain unchanged. No PR or remote publication
is requested.

The Linux scratch command is
`pwsh -File /trial/linux-trial.ps1 -RepositoryRoot /trial/repo -DetoursSandbox`,
followed by `-SkipRestore` for the small warm run, and
`-Project NonWindowsTests.slnf -OutputId linuxfull` for the full graph.
`linux-detours-evidence` contains the small cold/warm logs and statistics;
`linux-detours-full-failure` contains the full graph diagnostics.
`container-direct-apphost.sh` and `linux-direct-apphost.log` retain the
ordinary-MSBuild comparison. `windows-pack-pip.ps1` and
`windows-pack-aggregate.log` retain the failed aggregate pack experiment.
These scratch scripts are local reproduction evidence, not shipped entry points.
The final Linux scratch driver has SHA-256
`AB7F74CB5130E5858C292ECAB41BA74B13A852CFCCBF6AAC404467ED2A2932AA`;
it differs from the Windows-only driver and is outside the implementation patch.

Both owned Docker containers and the owned local snapshot image were removed
after copying their logs and the direct-apphost comparison binlog. The borrowed
SDK image was untouched. The owned 2.56 GB transfer tar was deleted. Local trial
evidence, the conventional Windows baseline clone/packages, the native WSL clone,
and its task-local PowerShell/native-dependency bootstrap remain for diagnosis.
The baseline clone is `Q:\bxl-pr-base-3aee6476`; the WSL clone location is retained
in `artifacts\buildxl-pr-trial\linux-root.txt`. No shared package cache was cleared.

## 2026-12-10: restore compatible snapshots across SDK changes

### Problem and contract

`global.json` is part of the BuildXL Cache@2 key. Before this change, it was
also part of the only restore-key prefix. When the pinned SDK changes, neither
the exact key nor the restore prefix can select the preceding `main` snapshot,
so PR builds run cold until a successful `main` build saves a snapshot under
the new SDK hash. The action cache is an optimization, not the correctness
boundary: BuildXL still computes and checks each process pip's fingerprints
against the restored store.

### Research and experiment

On 2026-12-09, dependency PR #12793 changed `global.json` and merged at
12:56 UTC. The prior batched `main` run (1716303) used source commit
`4ee92dc0`, queued at 11:52 and finished at 14:26 UTC. The first subsequent
`main` run (1716624) queued at 14:26; its BuildXL job started at 14:38 and its
Debug cache snapshot was saved at 14:56 UTC. Six sampled Debug PR builds
(1716501, 1716545, 1716552, 1716601, 1716628, and 1716633) ran during the
interval and had no cache snapshot to restore. The resolved key included the
new `global.json` hash. This shows the key boundary makes the PRs cold while
the new snapshot is not yet available; it does not prove that the older
snapshot would have produced a particular hit count.

The dependency update changed the SDK, so those zero-hit PR builds should not
be treated as evidence that an ordinary `Directory.Packages.props` edit makes
all actions miss. Separately, PR #12807 changed only the central Hosting
package version and restored a snapshot but reported 0/226 Debug action hits.
That is a distinct hypothesis, not addressed by this key change; the package
change may invalidate the whole workload through its real project inputs.

### Alternatives and decision

- Keeping `global.json` in the restore prefix preserves the current cold-start
  behavior.
- Disabling batching at the root pipeline would affect every main-branch push
  and increase concurrent pipeline demand.
- Instead, keep `global.json` in each immutable exact snapshot key, after the
  stable OS, configuration, BuildXL driver, and BuildXL configuration
  fingerprint. Try a trusted-main restore prefix that stops before
  `global.json`; this allows a snapshot from another SDK revision only when the
  BuildXL configuration fingerprint matches. Keep the old exact-SDK restore
  prefix second so existing snapshots from the previous key layout can still
  be restored during migration. BuildXL remains responsible for rejecting
  action fingerprints that changed. Build IDs and attempts still make exact
  snapshots immutable. PR cache saves remain isolated and discarded.

Reconsider this choice if the hosted run shows a restored cross-SDK snapshot
cannot be read by the pinned BuildXL engine, fails to improve compatible
action hits, or introduces cache correctness concerns.

### Validation

Before the pipeline edit, the existing focused contract test passed against the
old key. After strengthening it to require the SDK hash in the exact key but
not the first restore prefix, plus a legacy prefix for snapshots from the
previous key layout, the same test failed against the old YAML at the key
segment order assertion. The test also failed when the new restore prefix was
present but the legacy prefix was absent. It passed with both prefixes.

`python .github\scripts\test_buildxl_pipeline.py BuildXLPipelineTests.test_action_cache_uses_qualified_immutable_key_and_compatible_restore_prefix BuildXLPipelineTests.test_action_cache_restores_only_actions_between_checkout_and_native_build BuildXLPipelineTests.test_action_cache_hit_never_skips_native_build BuildXLPipelineTests.test_pull_requests_save_under_a_prefix_no_restore_key_matches BuildXLPipelineTests.test_pull_request_cache_snapshot_is_discarded_last -v`
passed all five selected tests. YAML parsing separately confirmed the exact
key retains `global.json` and the restore prefix excludes it while retaining
the BuildXL configuration hash.

The full `python .github\scripts\test_buildxl_pipeline.py -v` run exited 1:
54 tests run, six failed subcases in the existing
`test_pack_overrides_track_the_product_targets_they_replace` test, and one
test skipped because the repository-local .NET SDK was not restored. The six
pack-override failures are unrelated to the three changed files and were
previously observed on the base as well. The focused cache tests all passed.
Local YAML tests prove the configured key shape; they do not prove Azure
Cache@2 restore selection or CI hit rates. A hosted cross-SDK restore and
comparison of resulting hit counts remain necessary to validate the pilot's
effectiveness.

## 2026-12-01: measure cache reuse and stop saving unused PR snapshots

### Measured cache reuse

All figures come from `BuildXL.stats` in the published `buildxl-<Configuration>-Attempt*`
artifacts of pipeline definition 209 (dnceng-public). Process-pip hit rates:

- main, scheduled and batched CI combined: 50.5%. Scheduled builds rebuild the same SHA
  as the preceding CI build, which inflates this figure.
- main, batched CI only: 25.8% (932/3616).
- pull requests: 3.4%.

Without hits, BuildXL is still faster. Over 30 builds (60 legs), a cold BuildXL build took
828.7 s against 968.2 s for MSBuild. That is a 15.8% paired saving, or 8.8% once
Cache@2 restore/save is included. The MSBuild reference also packs, so the comparison
is indicative, not equal-work.

Notes on the version:

- The commit SHA appears only in `SourceRevisionId` and the SourceLink PDB data, not in
  `InformationalVersion` or the package version (`5.0.0-dev`).
- A SHA change alone does not cause misses: build 1703187 had 219 hits out of 226 process
  pips.

### Why pull requests miss

A PR restores main's latest snapshot through `restoreKeys`. Its own save goes to the PR
merge scope, which restore logs (for example build 1702498) never searched; only the
source-branch and `main` scopes were queried.

Main's snapshot lags behind its merges because the CI trigger is batched. Latency from
merge to snapshot was 21 min minimum, 129 min median and 173 min maximum. Keeping
batching was an accepted tradeoff: unbatching multiplies the agent cost and does not fix
PRs whose merge base sits beyond the snapshot.

Misses then cascade from root changes:

- In build 1701122, OneLoc `PlatformResources.*.xlf` updates invalidated 3 Microsoft.Testing.Platform
  pips. That cascaded to 187 pips. Found with `bxlanalyzer /m:FingerprintText`.
- Changes to `eng\Versions.props` or other core inputs invalidate nearly everything.

### Changes

- `eng\buildxl.ps1` passes `/cacheMiss+` and records
  `CacheMissAnalysis = LocalFingerprintStore`. The FingerprintStore under
  `artifacts\buildxl\cache\EngineCache` is persisted by Cache@2, so the run compares against
  the restored snapshot. Per-pip reasons are written to `logs\BuildXL.CacheMiss.log` in the
  existing build artifact.
- A new always-run step, "Summarize BuildXL cache reuse", reads `BuildXL.stats` and
  writes `logs\cache-summary.json` and `logs\cache-summary.md` (also uploaded to the build
  summary). They hold hits, misses, hit rate, weak/strong misses, frontier misses (misses
  whose dependencies all hit, i.e. root causes), time to first pip, engine time, and the
  Cache@2 restore outcome. If the engine did not produce statistics, the step writes
  nothing and succeeds. On the Release leg of build 1703448, it reported 0 of 226 hits,
  with 11 frontier misses behind the 226 weak-fingerprint misses.
- The BuildXL task removes `BuildXL.stats` before invoking the driver. Azure retries the
  whole task, so a retry that fails during NuGet restore must not publish counters left
  by an earlier engine attempt.
- Pull requests save under the `buildxl-pr-discard-v1` prefix, which no `restoreKeys`
  entry matches. A final PR-only step replaces the cache directory with a marker file.
  Cache@2 has no option to skip the save, so this avoids uploading roughly 5.4 GB per leg
  (about 100 s) for a snapshot that is never restored. PRs still restore main's snapshot.
- Changing `eng\buildxl.ps1` changes the Cache@2 key hash, so each configuration runs one
  cold build after merge.

Open question: Microsoft Learn documents the PR merge scope as readable, but the restore
logs show otherwise. If PR-to-PR reuse becomes observable, revisit the discard step.

### Test-value evidence

On base `e562c30d1d0a18adb9c6a747ab6e216a74ecc82d`, the new tests were run with only
`eng\buildxl.ps1` and `eng\pipelines\jobs\buildxl.yml` restored to that revision. The
command was `python .github\scripts\test_buildxl_pipeline.py -v`. All six new tests and
the rewritten cache-key test failed or errored, because the step, prefix and
`/cacheMiss+` argument were missing. With the change applied, they pass.

Six subtests of `test_pack_overrides_track_the_product_targets_they_replace` fail
identically on the base and with the change. They predate this change and are unrelated.

### 2026-12-02: prevent stale statistics after a task retry

The BuildXL task permits one retry. If the first driver invocation writes `BuildXL.stats`
and fails, then the retry fails during restore before starting the engine, the always-run
summary step would otherwise publish the first attempt's counters. The task now deletes
the stats file before each driver invocation.

`test_native_build_retry_does_not_publish_statistics_from_previous_attempt` simulates an
engine failure that writes counters, followed by a pre-engine restore failure. On the
fixed worktree, `python .github\scripts\test_buildxl_pipeline.py BuildXLPipelineTests.test_native_build_retry_does_not_publish_statistics_from_previous_attempt -v`
exited 0 (1 selected, 1 passed): the summary step wrote no JSON/Markdown and uploaded no
summary. Python 3.12.10 and PowerShell 7.7.0 were used.

For the red check, an isolated minimal checkout retained the same test and removed only
the task's stats-cleanup block. Its pipeline YAML SHA-256 was
`d809880079ebe7db5352f5408d96e7a80a5b17499ce03aad8ffdcc7ec9b1a191`. The same test exited
1 (1 selected, 1 failed) at the assertion that no prior-attempt summary JSON is published;
the output showed the stale 36/226 hit count and the `task.uploadsummary` command.

The PR cache-discard step runs only when preceding steps succeeded. Cache@2 skips saving
failed or cancelled jobs, so cleanup is unnecessary on those paths; on a successful job,
cleanup remains blocking so a failed discard cannot be followed by a large snapshot save.
`test_pull_request_cache_snapshot_is_discarded_last` and
`test_buildxl_failures_are_blocking_without_benchmark_or_msbuild_fallback` both passed
with this condition. In an isolated checkout, changing only the condition back to
`always()` made the first test fail at its condition assertion. This verifies the pipeline
contract, not the hosted Azure Cache@2 behavior for failed or cancelled jobs.

## 2026-11-19: run the BuildXL unit suites on all agent cores

The CI step (renamed from "Run Bazel-matched unit tests with BuildXL outputs"
to "Run unit tests") previously ran 2 suites at a time to match Bazel's dogfood
`-TestJobs 2`. `eng\buildxl\run-unit-tests.ps1 -TestJobs` now defaults to `0`,
which runs one suite per logical processor, capped at the 13 workload suites.
The report and summary still record the effective `TestJobs`. Consequence: the
CI test phase is no longer equal-concurrency with Bazel; pass `-TestJobs 2` for
the parity measurements below.

PowerShell also applies the explicit `0..64` parameter validation on later
assignments. Automatic concurrency therefore uses a separate effective value:
custom workloads can use more than 64 processors without changing the existing
explicit `-TestJobs` limit. The focused regression case
`test_unit_test_runner_auto_concurrency_can_exceed_explicit_limit` sets
`DOTNET_PROCESSOR_COUNT=65` for the runner and supplies 65 workload entries.
On parent `064e3b535c2aa1d9854a186deba89fca2a275849` with the test retained,
`python .github\scripts\test_buildxl_pipeline.py BuildXLPipelineTests.test_unit_test_runner_auto_concurrency_can_exceed_explicit_limit -v`
failed because the automatic assignment could not validate 65. With the fix,
the same test passes after reaching the expected missing-assemblies precondition.
`test_unit_test_runner_rejects_explicit_concurrency_above_limit` separately
checks that explicit `-TestJobs 65` remains invalid. No 65 suites were actually
executed by these cases.

The boundary test now also asserts the reported effective value is 65. In an
isolated worktree at `5a87a3183450b2da637050c780c74a68ed2c700b`, the same
test passed, failed with `65 != 64` after a deliberate 64-job cap was added,
and passed again after restoring the runner. Each run selected one test; the
test patch SHA-256 was
`CF4C721554D845010A1BB3796FC57B5CCD3C23B1B570CCB75A32A5A4AA85D08E`.
The command was the focused Python invocation above; this probes the reported
limit before any suite starts, not actual process overlap.

The same change fixes runtime discovery: under `Set-StrictMode`, reading the
unmatched prerelease group of a stable runtime (for example the `10.0.15` that
`global.json` installs into `.dotnet`) threw before any suite started.

Validation: a synthetic output (13 placeholder assemblies, 32-core machine)
reported `TestJobs=13` and `13 at a time` by default and `2 at a time` with
`-TestJobs 2`; both exited 1 with per-suite failures. A real BuildXL build was not
possible locally (no change journal on the volume, SharedOpaque cleanup errors).

`dotnet test` (MTP mode, `--test-modules`) was considered and rejected: it hosts
every module with the SDK muxer and one environment, so it cannot run
`analyzer_tests` and `server_client_tests` on the workload-pinned private
runtime, set per-suite roll-forward or the generator hook, or keep per-suite
stdout/stderr. It would also bypass the build-output preconditions.

## 2026-11-17: run the Bazel-matched unit suites on BuildXL outputs

### Problem and contract

The Bazel and BuildXL CI legs were not comparable per phase: Bazel restores,
builds and runs 13 unit suites, while BuildXL only built. Whole-job medians
(Bazel about 17 minutes, BuildXL about 16 minutes build-only) therefore mix
different work. The request: run at least the exact same tests as Bazel on
BuildXL so restore, build and test time can be compared precisely.

Confirmed requirements: the same test selection as Bazel's `windows-net10-unit`
dogfood workload (`eng\bazel\dogfood-workload.json`), per-phase timings, and no
change to the shipping Arcade jobs.

Assumptions (unattended work, reversible): the matched set is the 13 net10.0
product unit suites; Debug is the GitHub-Bazel-comparable leg (`fastbuild`),
while the dogfood experiment is Release/`opt`, so both BuildXL legs run tests.

Non-goals: native BuildXL test pips, acceptance suites, the 3 Bazel-specific
suites, the 8 compatibility/graph-analysis targets, the 11 samples (including
the 3 scale samples), and pack. These stay Bazel-only and are listed as gaps.

Failure contract: the test step runs only after a successful native build,
refuses to run against output from a different revision, configuration or
failed build, fails the job when any matched suite fails, is not retried, and
never uses `continueOnError`. Queueing the pipeline with `SkipTests=true` removes
only this step at template-expansion time; the native build still runs.

### Alternatives and decision

| Option | Outcome |
| --- | --- |
| Do nothing; keep comparing job medians | Rejected: different work, not a precise comparison. |
| Native BuildXL test pips | Rejected: tests are sandbox-hostile (child processes, network, temp state), would be cached and not comparable to Bazel's uncached run, and need a second graph. |
| Extend `eng\bazel\dogfood.ps1` | Rejected: coupled to Bazel, its lock and source state. |
| Run tests in the build step | Rejected: that script is pinned by contract tests and is the only step allowed to retry; a retried test run would double count. |
| **Separate post-build step, `eng\buildxl\run-unit-tests.ps1`** | **Chosen.** It executes uncached assemblies from `<out>\bin`, reuses Bazel's TRX identity parser (`eng\bazel\dogfood-results.psm1`) and the same workload file, so the same tests are provable by hash. |

`eng\buildxl.ps1` now also writes `logs\phase-timings.json` (restore and build
seconds and exit codes) from its `finally` block, and `toolchain.json` gains an
additive `DotNetRoot`. The runner writes `logs\unit-tests\unit-test-timings.json`,
`unit-test-summary.md`, per-suite TRX and stdout/stderr. The existing collector
already copies `logs` recursively, so no allowlist changes. Before running a
suite, the runner also requires the recorded `Project` to be `TestFx.slnx` and
`TargetFramework` to be the project defaults or the workload's TFM: a narrower
build into the same output rewrites `toolchain.json` but keeps a wider build's
older test assemblies, which the revision check alone would mislabel.

Hosting mirrors Bazel's `runtime` policy in the workload. The 11 `sdk` suites run
on the repository SDK's bundled runtime; `analyzer_tests` and
`server_client_tests` (`selfContained`) run on a private runtime at the version
the workload pins (10.0.14), installed with `eng\common\dotnet-install.ps1` into
`artifacts\buildxl-tools\runtimes\<version>` before the test stopwatch starts
(reported separately as `RuntimeInstallSeconds`). Two consequences of building
with MSBuild instead of Bazel:

- The SDK here ships only a runtime newer than the net10.0 target, and
  MSBuild-built runtimeconfigs carry no roll-forward policy, so the `sdk` suites
  run with `DOTNET_ROLL_FORWARD=LatestMajor` (the Bazel-built ones carry that
  policy themselves). The private-runtime suites use `LatestPatch`.
- `analyzer_tests` reads the global-config generator through
  `TESTFX_BAZEL_GLOBAL_CONFIGS_GENERATOR`, the hook Bazel uses
  (`eng\bazel\analyzer-tests.bzl`). The runner points it at the generator
  BuildXL built, which targets the repository's current framework, so that suite
  keeps `DOTNET_ROOT` on the SDK root while the test process itself runs on
  10.0.14 through `--fx-version`.

Comparability limits:

- `SelectionHash` proves test identity, not the host runtime or the build
  configuration; the report records `Runtime`, `RollForward` and `BazelRuntime`
  per suite.
- Debug BuildXL against the GitHub Bazel job (`fastbuild`) is the comparable
  pair; Release BuildXL pairs with the Release/`opt` dogfood experiment.
- BuildXL packs only with the opt-in `eng\buildxl.ps1 -Pack` (see
  [opt-in pack](#2026-11-17-xlf-parity-and-opt-in-pack-on-buildxl)); the CI legs
  and the runs below do not pass it (`Pack | not run` in the summary). With
  `-Pack`, Build and Pack are one MSBuild invocation, so the summary reads
  `Build (includes Pack)` and `Pack | included in Build`. Bazel's
  pack validation builds experimental native packages, not the 33 MSBuild `Pack`
  outputs, so package work is not equal even with `-Pack`.
- BuildXL's job still builds the whole solution, so its build phase covers more
  projects than Bazel's matched set; compare the `Build` row as "what each
  engine needs to produce the tests", not as the same compile graph.

Reconsider if hosted runs show the test step dominating job time (consider
sharding) or if the CI legs adopt `-Pack`.

### Research and experiments

All runs below used revision `172f4e9dcdeb2de086df30d813d2fe4d1f2db869` plus the
uncommitted changes of this task, repository-pinned SDK `12.0.100-alpha.1.26562.108`,
Windows x64, 32 logical processors, Debug, output id `parity-debug`.

1. Cold BuildXL Debug build (`eng\buildxl.ps1`): 228 pips, 0 cache hits, 67
   projects; restore 12.3 s, build 388.9 s. The output layout is
   `bin\<Project>\Debug\net10.0\<assembly>.dll`, which the runner relies on.
2. First runner attempt failed before any test: the repository `.dotnet` has no
   10.x runtime. Outcome: install the workload-pinned runtime privately, as
   Bazel does.
3. Second attempt, abandoned design (every suite on the SDK root with
   `LatestPatch`): the 11 `sdk` suites produced no TRX. `--report-trx` makes the
   Microsoft.Testing.Platform controller start a child host as
   `<root>\dotnet.exe <dll>` without `--fx-version`; that child could not
   resolve `Microsoft.NETCore.App 10.0.0` (exit `-2147450730`, framework
   missing). Probes on `Microsoft.Testing.Platform.UnitTests`: `LatestPatch`
   fails; `LatestMajor` runs and writes a TRX. Decision: `LatestMajor` for `sdk`
   suites.
4. Same attempt, `analyzer_tests`: 10 of 3051 tests failed, all in
   `GlobalConfigGeneratorContinuationTests`, because the tool path falls back to
   `artifacts\bin\MSTest.GlobalConfigsGenerator\...\net12.0`, which the BuildXL
   layout does not produce. Decision: use Bazel's environment-variable hook and
   a precondition that exactly one built generator exists.
5. Final design, full run: 13 of 13 suites pass, exit 0 (see Validation).

Untried: running the matched suites on the 12 runtime only, or building the
generator for net10.0; both would change what is being compared.

### Validation and demonstration

Command: `pwsh -NoProfile -File .\eng\buildxl\run-unit-tests.ps1 -Configuration Debug -OutputId parity-debug`.

| Phase | Seconds |
| --- | ---: |
| Restore | 12.3 |
| Build (cold, 0 cache hits) | 388.9 |
| Runtime bootstrap | 0 (runtime already installed; a cold install was not timed) |
| Unit tests, 13 suites, 2 concurrent | 119.6 (final run; an earlier identical run took 128.4) |
| Pack | not run |

| Suite | Total | Passed | Skipped | Runtime |
| --- | ---: | ---: | ---: | --- |
| `adapter_tests` | 197 | 197 | 0 | SDK |
| `analyzer_tests` | 3051 | 3050 | 1 | 10.0.14 |
| `extension_tests` | 3876 | 3850 | 26 | SDK |
| `framework_tests` | 1679 | 1679 | 0 | SDK |
| `msbuild_tests` | 466 | 461 | 5 | SDK |
| `platform_services_tests` | 1474 | 1474 | 0 | SDK |
| `platform_tests` | 4159 | 4157 | 2 | SDK |
| `protocol_contract_tests` | 28 | 28 | 0 | SDK |
| `self_real_tests` | 24 | 24 | 0 | SDK |
| `server_client_tests` | 603 | 595 | 8 | 10.0.14 |
| `source_generation_tests` | 199 | 199 | 0 | SDK |
| `terminal_contract_tests` | 16 | 16 | 0 | SDK |
| `vstest_bridge_tests` | 210 | 210 | 0 | SDK |

Total 15,982 tests, 15,940 passed, 42 skipped, 0 failed, 0 other. Per-suite
`SelectionHash` and `OutcomeHash`, TRX SHA-256 and stdout/stderr are in
`logs\unit-tests\unit-test-timings.json` next to the TRX files.

Coverage matrix:

| Requirement / risk | Evidence |
| --- | --- |
| Same tests as Bazel | The runner reads `eng\bazel\dogfood-workload.json` and Bazel's TRX parser; contract test `test_unit_test_runner_uses_the_bazel_dogfood_workload_and_matches_its_assemblies`. Verified against a local Bazel `opt` run: identical `SelectionHash` and per-test outcomes in all 13 suites (see the parity measurement below). |
| Runs only after a good build, blocks the job | `test_unit_tests_run_only_after_a_successful_native_build_and_block_the_job`; no retry, no `continueOnError`. |
| Fails closed | Executed: no output (`test_unit_test_runner_fails_closed_without_build_output`), failed build (`test_unit_test_runner_rejects_build_output_without_a_successful_build`), configuration mismatch, revision mismatch, missing generator, missing test assembly: each exit 1 with a specific message and no tests started. |
| Timeout and cleanup | `-TestTimeoutSeconds 4`: 10 suites killed, exit 1, report `Success=False`, no test host left running. |
| Failing suites are reported | Attempts 3 and 4 above: runner exited 1 with per-suite errors. |
| Rendered surface | Terminal text and Azure DevOps summary markdown only; the Azure DevOps summary tab was not inspected (no hosted run). |

`python .github\scripts\test_buildxl_pipeline.py`: 38 tests, OK.

### Local parity measurement: Bazel `opt` vs BuildXL Release

Both engines ran on the same 32-core Windows machine, one after the other, at
source `172f4e9dcdeb2de086df30d813d2fe4d1f2db869` plus this change. Each engine
ran once. Settings:

- Action caches were cold: BuildXL had 0 of 228 cache hits, and Bazel used a
  fresh output root and an empty disk cache.
- The NuGet cache and Bazel download cache were warm.
- Bazel used 32 jobs and BuildXL used its default scheduler.
- Both engines ran 2 test suites at a time.
- Neither engine packed. BuildXL can with `-Pack`; see
  [opt-in pack](#2026-11-17-xlf-parity-and-opt-in-pack-on-buildxl).

Commands:

- Bazel: `eng\bazel\dogfood.ps1 -Mode Cold -Jobs 32 -TestJobs 2`. Its
  workload configuration is `Release`, which builds with
  `--compilation_mode=opt` for net10.0.
- BuildXL: `eng\buildxl.ps1 -Configuration Release -OutputId parity-release`,
  then `eng\buildxl\run-unit-tests.ps1 -Configuration Release -OutputId parity-release`.

The Bazel run below had already downloaded its dependencies; a first run that
also downloaded them took 499 s.

| Phase | Bazel `opt` (s) | BuildXL Release (s) |
| --- | ---: | ---: |
| Restore | No separate step. Target selection (7.0) plus fetch, extraction and analysis (27.4) | 7.0 (MSBuild restore) |
| Build | 206.2 actions (234.4 for the whole `bazel build` command) | 268.5 (about 13 s graph construction, 255.4 pips) |
| Tests, 13 suites, 2 concurrent | 129.3, 12 of 13 suites (`adapter_tests` failed to start) | 111.1, 13 of 13 suites |
| Extra steps | 14.9 (toolchain and runtime queries, `testlogs`, `shutdown`) | 4.8 (installs the private 10.0.14 runtime) |
| Pack | Not run | Not run |
| Wall clock | 391.2 | 394.0 |

The Bazel figures above include `--guard_against_concurrent_changes`, which
the dogfood harness then passed in every mode. A later profile found that the
flag alone costs minutes on a cold full-graph build (see the
[equal-work measurement](#equal-work-measurement)). This scoped run was not
repeated without it, so treat its Bazel build time as an upper bound.

All 13 suites ran the same tests on both engines: 15,972 tests with equal
`SelectionHash` values and equal per-test outcomes.
`adapter_tests` was run manually from Bazel's output for this comparison.
Summed per-suite test time:

| Suites | Bazel (s) | BuildXL (s) |
| --- | ---: | ---: |
| The 12 that Bazel ran | 211.6 | 186.7 |

The largest gap is `analyzer_tests`: Bazel 76.7 s, BuildXL 50.1 s. The other
suites are within a few seconds of each other.

What one engine does that the other does not:

- **Build scope.**
  - BuildXL builds the whole `TestFx.slnx`: 66 projects, with 161 per-framework
    builds plus 66 outer builds. The per-framework builds are net10.0 61,
    net11.0 47, netstandard2.0 30, net462 14, net472 3, net48 3 and net12.0 3.
    BuildXL also builds the acceptance tests, performance projects, 5 samples
    and the packaging projects.
  - Bazel builds only what the 13 suites need: about 51 assemblies for
    net10.0, plus netstandard2.0 for the analyzers and generators and the
    libraries they reference.
  - Bazel runs 432 C# compile actions:
    - 364 build satellite resource assemblies (13 cultures);
    - the rest build the assemblies, with reference assemblies compiled as
      separate actions.
  - BuildXL therefore does about 3 times more per-framework compilation work.
- **Extra Bazel actions:**
  - It generates XLF, RESX, metadata and analyzer global configurations.
    BuildXL builds the same 13-culture satellites from the checked-in XLF
    files and generates the global configurations only with `-Pack`.
  - It creates publish layouts and apphost shims for 5 suites.
  - It builds runfiles and symlink trees (630 symlink actions).
  - It runs extra `bazel` commands after the build.
- **Extra BuildXL work:** it installs the private 10.0.14 runtime. The
  self-contained analyzer and server-client suites run on 10.0.14 in both
  engines; the other suites run on the SDK runtime.
- **Restore.** BuildXL restores explicitly against a warm NuGet cache. Bazel
  fetches and extracts its external repositories while it analyzes the build,
  so the two "restore" numbers cover different work.
- **Configuration.** Bazel used `opt` and BuildXL used Release. The hosted
  Bazel job uses `fastbuild`.
- **Test launch.**
  - Bazel starts tests through `.bat` launchers and runfiles, and copies a
    writable layout for `platform_services_tests`.
  - BuildXL runs `dotnet exec` or the apphost directly.
- **`adapter_tests` fails locally under Bazel.** Its apphost cannot load
  `System.Runtime.InteropServices` because the path is too long. The path is
  261 characters: the dogfood output base
  `<drive>:\tfbd\<hash>\o\...\adapter_tests.bat.runfiles` plus the long
  engineering-SDK repository name.
  - The same binaries pass through a 180-character junction: 197 tests in
    3.6 s.
  - They fail through a 299-character junction.
  - Hosted CI uses a different output root and passes this suite.

### Open questions

- No hosted run was authorized. The first Azure DevOps run must confirm the
  agent can download the 10.0.14 runtime (a new network dependency for this
  job, shared with Bazel), the real test phase duration on `NetCore-Public`,
  and the step timeout (30 minutes).
- Bazel/BuildXL selection and outcome equality is verified locally (see the
  parity measurement). It has not been checked against a hosted run.
- The local Bazel dogfood path overflows `MAX_PATH` for `adapter_tests`. Fix
  by shortening the runfiles or SDK repository name, or by giving it a short
  writable layout like `platform_services_tests`.
- Debug test counts can differ from Release/`opt`; compare like with like.
- Owner for the follow-up above: the BuildXL/Bazel comparison maintainer.

## 2026-11-17: XLF parity and opt-in pack on BuildXL

### Problem and contract

For a fair Bazel/BuildXL comparison, BuildXL must also do the work of Bazel's
full `//...` build that it skipped: build localized satellites from the
checked-in XLF files (Bazel reads XLF and never rewrites it), pack, and generate
the analyzer global configurations (`_GenerateGlobalConfigs`).

Contract: packing is opt-in (`eng\buildxl.ps1 -Pack`); the default stays
`Build` only and the CI job is unchanged. `-Pack` produces the same 33 `.nupkg`
files as `.\build.cmd -pack` (every project with `IsPackable=true`) in the
output's own `packages\<Configuration>\Shipping|NonShipping`, without changing
product projects. Failures fail the command.

### XLF finding

- BuildXL already built satellites from the checked-in XLF files through
  XliffTasks (`TranslateSourceFromXlf`), as Bazel does. In the full Release
  build there are 1,092 satellite assemblies: net10.0 299 (23 localized
  projects x 13 cultures), net11.0 299, netstandard2.0 273, net462 65, and
  156 across the Windows TFMs.
- It also synced RESX into XLF, which Bazel does not. Arcade's
  `Localization.targets` sets `UpdateXlfOnBuild=true` unless
  `ContinuousIntegrationBuild=true`; the outer-build binlog of `xlf-before`
  shows `UpdateXlfOnBuild` running. The driver and `config.dsc` now set
  `UpdateXlfOnBuild=false` on every build, which fails that target's condition,
  so only the verify-only path below remains; after the runs, `git status` shows
  no XLF or RESX change.
- The verify-only `_UpdateXlf` (`AllowModification=false`, about 0.1 s per
  project) still runs because `ErrorOnOutOfDateXlf` stays true. It is kept so
  that a stale XLF fails rather than silently differing; Bazel has no such check.

### Pack design

| Option | Outcome |
| --- | --- |
| Run `build.cmd -pack` after BuildXL | Rejected: not scheduled or cached by BuildXL; rebuilds. |
| A second BuildXL graph with `Pack` | Not tried: repeats graph construction and splits the build-to-pack dependency. |
| **`initialTargets: ["Build", "Pack"]` in the same graph** | **Chosen.** Still 228 pips; packing runs inside the existing project pips. |

`eng\buildxl\pack.targets` is imported by `msbuild.targets` only when
`TestFxBuildXLPack=true`. It is never read by build-only runs, so the CI cache
key is unchanged. It contains:

- `ProjectReferenceTargets` for `Pack`: `_GetProjectVersion` on references
  and the inner-build targets NuGet calls from a multi-targeting outer build.
- An isolation exemption for product projects. NuGet's
  `_GetProjectReferenceVersions` calls every project in `project.assets.json`,
  including ones with no graph edge. The packing project is removed from its
  own exemption.
- `BuildProjectReferences` undefined in MSBuild.Sdk.Extras' flavor matrix so
  that its inner calls address the graph's inner nodes.
- Overrides of two product targets. The product target's original behavior
  does not work under isolation:

  | Target | Product behavior | Override |
  | --- | --- | --- |
  | `_GenerateGlobalConfigs` | `dotnet run --no-build`, which re-evaluates the generator without the redirected `ArtifactsBinDir` | Runs the graph's `$(NetCurrent)` generator with the same `OUTPUT_PATH` (ordered by the `TestFx.slnx` `BuildDependency`) |
  | `_AddPackagedAppControllerToPackage` | Nested `Build` of the win-x64 controller with different global properties | Packs the controller outputs the graph already built through the `ProjectReference` |

- `CustomAfterMicrosoftCommonCrossTargetingTargets`, because outer builds do not
  import `CustomBeforeDirectoryBuildTargets`.

### Experiments

All runs were Release, at `172f4e9dc` plus uncommitted changes, on 32 logical
processors, each with a fresh `-OutputId` and 0 cache hits.

1. **`xlf-before`** (TestFramework, before the XLF change): 9 pips, exit 0.
   `UpdateXlfOnBuild` ran, and there were 13 satellites per TFM.
2. **`pack-small`** (TrxReport, `-Pack`): 12 pips, exit 0.
3. **`pack-dev`** (`TestFx.slnx`, `-Pack`): exit 1 after 181 s, with DX0500, a
   double write of `TestFramework.Extensions.csproj.AssemblyReference.cache`.
   MSBuild.Sdk.Extras' `_WalkEachTargetPerFramework` calls inner builds with
   `BuildProjectReferences=false`, a configuration the graph never built. The
   project's self-exemption let it run that build unisolated, rewriting the
   inner node's `obj` file.
   - Fix: remove the self-exemption and undefine the property.
4. **`pack-tfx`** (TestFramework.Extensions): 19 pips, exit 0.
5. **`pack-dev2`** (`TestFx.slnx`): 228 pips, exit 0, all 33 packages (32
   Shipping, 1 NonShipping).
   - `MSTest.Analyzers` contains 4 `globalconfigs/*.globalconfig`.
   - `PackagedApp.MSBuild` contains `tools/AppModelController/net10.0` (141
     files) and `net11.0` (140 files).
6. **Cold timing, one sample each.** Both runs are below; pack-cold's packages
   were later scrubbed by the next graph (see the catch-all output note below),
   so its package list was taken from `BuildXL.log`:

| Run | Restore (s) | Build (s) | Pip execution (s) | Pips | Wall (s) |
| --- | ---: | ---: | ---: | ---: | ---: |
| `pack-cold` (`Build;Pack`) | 7.5 | 241.1 | 220.9 | 228 | 250 |
| `build-cold` (`Build`, run straight after) | 6.9 | 265.8 | 248.1 | 228 | 274 |
| `pack-dev2` (`Build;Pack`) | 7.2 | 277.1 | 260.0 | 228 | 286 |

Packing adds no pips. Its cost was below this machine's run-to-run spread:
241-277 s with pack and 266-269 s without (including the parity baseline
above), so these samples do not measure the overhead.

### Remaining asymmetry

- Bazel packs only its 8 experimental native packages; BuildXL `-Pack` packs
  the 33 MSBuild packages.
- The solution-level `_VerifyNuGetPackages` (`eng\AfterSolutionBuild.targets`)
  does not run: the graph has no solution node.
- XLF is verified (`_UpdateXlf`) only on BuildXL.
- BuildXL also builds `Dependabot.Dependencies`, which `TestFx.slnx` marks
  `Build="false"`; the graph still produced its net10.0 assembly.

### Validation

- `python .github\scripts\test_buildxl_pipeline.py`: 42 tests, OK. The 4 new
  tests check:
  - the driver's targets and properties in both modes;
  - that `config.dsc` matches the driver;
  - the pack import and graph addressing;
  - that the overrides still match the product targets they replace.
- Sensitivity: three faults were injected together and then restored. With
  them, 3 of the 4 new tests failed; after restoring, all 4 pass. The faults
  were:
  - `Pack` dropped from `initialTargets`;
  - `UpdateXlfOnBuild=true` in the driver;
  - the self-exemption `Remove` dropped.
- Not run: the MSBuild reference pack (`-Engine MSBuild -Pack`), a hosted job,
  and a byte comparison against Arcade's packages.

### Equal-work measurement

Goal: give both engines the same kind of work, then name everything that still
differs. For this run:

- Bazel built the whole graph (`//...`) before testing, through the new
  `eng\bazel\dogfood.ps1 -FullGraph` switch. That covers every TFM and project
  Bazel models, including the net10.0 and net11.0 unit-test apps; see the
  [Bazel record](bazel-build.md#equal-work-comparison-scope-2026-11-17).
- BuildXL built `TestFx.slnx`, built satellites from the XLF files and packed,
  as described above.
- Both ran the same 13 unit suites, 2 at a time.

Both engines ran once, one after the other, on the same idle 32-core Windows
machine at `172f4e9dcdeb2de086df30d813d2fe4d1f2db869` plus this change:

- Action caches were cold (BuildXL 0 of 228 cache hits; Bazel a fresh output
  root and disk cache). The NuGet and Bazel download caches were warm.
- Both used SDK `12.0.100-alpha.1.26562.108` and its 12.0 runtime. Bazel gets
  it from the dogfood engineering toolchain
  (`DOGFOOD_TOOLCHAIN|12.0.100-alpha.1.26562.108` in its toolchain query).

Commands:

- Bazel: `eng\bazel\dogfood.ps1 -Mode Cold -FullGraph -Jobs 32 -TestJobs 2`.
- BuildXL: `eng\buildxl.ps1 -Configuration Release -Pack -OutputId eq-pack`,
  then `eng\buildxl\run-unit-tests.ps1 -Configuration Release -OutputId eq-pack`.

| Phase | Bazel `//...` `opt` (s) | BuildXL Release + pack (s) |
| --- | ---: | ---: |
| Restore | No separate step: target selection 6.7; fetching is inside build | 7.8 (MSBuild restore) |
| Build | 337.4 (533.4 with the guard, see below) | 318.0 (299.5 executing pips) |
| Tests, 2 concurrent | 136.1, 12 of 13 suites | 109.0, 13 of 13 suites |
| Extra steps | 15.4: toolchain 4.4, execution root 0.9, published runtimes 7.4, `testlogs` 1.4, `shutdown` 1.3 | 4.6: installs the private 10.0.14 runtime |
| Total | 503.9 (harness wall clock, including 8.4 s of harness overhead) | 439.4 (sum of phases; driver overhead not timed) |

Bazel's build analyzed 2,224 targets and ran 5,835 actions (critical path
85.3 s). BuildXL ran 228 pips, one per project build. The units differ, so
the counts are not comparable. The largest Bazel action groups were:

| Bazel action | Count |
| --- | ---: |
| `Symlink` | 1,573 |
| `CSharpCompile` | 1,182 |
| `TestFxMetadata` | 1,155 |
| `TestFxXlf` (78 RESX files x 13 cultures) | 1,014 |
| `FileWrite` | 344 |
| Runfiles and repository-mapping actions (4 kinds, 92 each) | 368 |
| `TestFxResx` | 78 |
| `NuGetPack` | 8 |

Both engines executed the same tests. Each suite's TRX counters match, and no
test failed:

| Suite | Passed / total | Bazel (s) | BuildXL (s) |
| --- | ---: | ---: | ---: |
| adapter | 197 / 197 on BuildXL only | 4.2, failed to start | 4.8 |
| extension | 3,842 / 3,868 | 21.2 | 26.9 |
| framework | 1,677 / 1,677 | 8.9 | 9.9 |
| analyzer | 3,050 / 3,051 | 64.7 | 50.9 |
| msbuild | 461 / 466 | 2.9 | 2.9 |
| platform | 4,157 / 4,159 | 11.6 | 11.4 |
| protocol contract | 28 / 28 | 1.7 | 1.8 |
| self real examples | 24 / 24 | 2.3 | 2.0 |
| platform services | 1,474 / 1,474 | 41.5 | 41.0 |
| server client | 595 / 603 | 28.0 | 27.8 |
| source generation | 199 / 199 | 10.1 | 9.5 |
| terminal contract | 16 / 16 | 2.1 | 1.8 |
| VSTest bridge | 210 / 210 | 2.0 | 2.1 |
| **12 suites both ran** | **15,733 / 15,775** | **197.0** | **188.0** |

`adapter_tests` fails to start under the local Bazel output root because of
`MAX_PATH`, as in the [parity measurement](#local-parity-measurement-bazel-opt-vs-buildxl-release).

What only Bazel does:

- Builds targets outside `TestFx.slnx`: the non-solution samples, its own
  build-tool, analysis and compatibility test targets and probes, and the
  Blazor WebAssembly publish with static web assets.
- Uses hand-written entry points for the xunit and NUnit samples instead of
  the generated `Program.cs`.
- Creates publish layouts, 16 apphost shims and about 1,940 symlink and
  runfiles actions.
- Converts XLF to RESX (1,014 actions) and writes assembly metadata (1,155
  actions) as separate actions. BuildXL does both inside each project's pip.
- Runs 5 extra `bazel` commands after the build, and fetches and extracts
  external repositories during analysis, inside the build time.

What only BuildXL does:

- Builds projects Bazel does not model: the acceptance tests,
  `Performance.Runner`, the net12.0 projects, the net4x and WinUI test hosts,
  the Windows TFMs, the F# `FSharpPlayground`, `Playground` and
  `Dependabot.Dependencies`.
- Verifies XLF (`_UpdateXlf`).
- Packs 33 MSBuild packages; Bazel packs 8 native packages.
- Installs the private 10.0.14 runtime, timed separately above.
- Runs `adapter_tests` (197 tests, 4.8 s).

What both or neither do:

- Both build 13-culture satellites from the checked-in XLF files and generate
  the analyzer global configurations.
- Both run tests for net10.0 only. The analyzer and server-client suites run
  self-contained on 10.0.14; the others run on the SDK's 12.0 runtime.
- Neither runs `_VerifyNuGetPackages`.
- Bazel uses `opt` and BuildXL uses Release.

Reading the result:

- Neither engine strictly does more build work, so the 19 s build gap is not
  engine efficiency alone. It is also well within BuildXL's run-to-run spread:
  its three cold `Build;Pack` builds on this machine took 241.1, 277.1 and
  318.0 s (`pack-cold`, `pack-dev2` and this run; see the
  [experiments](#experiments)). Bazel's two cold full-graph builds without
  the guard took 331.3 s (profiled) and 337.4 s.
- Bazel's test phase was 27 s longer with one fewer suite. `analyzer_tests`
  explains 14 s; the rest is spread across launchers and scheduling (the test
  command's critical path was 131.8 s).
- In the earlier full-graph run with `--guard_against_concurrent_changes`, the
  Bazel build took 533.4 s and the harness 710.3 s. Profiles of the same
  build were 521.1 s with the flag and 331.3 s without. The flag makes Bazel
  check each action's inputs; `TestFxMetadata` actions went from about 1.3 s
  to 3.7 s. The harness now passes it only in the `BuildCache` and `Cached`
  modes, which share a persistent disk cache. `Cold` mode uses a per-run cache
  and already fails if the source changes during the measured run.

Open items:

- Every figure above comes from one run per engine. Repeat both several times,
  and on hosted agents, before reading anything into gaps smaller than the
  77 s BuildXL spread above.
- The scoped parity measurement above has not been repeated without the guard.
- In `eq-pack`, BuildXL wrote `FailedPips` dumps for three
  `Microsoft.Testing.Platform.MSBuild.csproj` pips even though the build
  succeeded and stored their cache entries. The cause is unknown.
- Bazel gaps are listed in the
  [Bazel record](bazel-build.md#equal-work-comparison-scope-2026-11-17).

### Review corrections

Two defects that review of this change found:

- The unit-test summary always printed `Pack | not run`, even after a
  `-Pack` build. It now reads the recorded `Targets` from
  `logs\phase-timings.json`.
- The new unit-test step ignored the pipeline's `SkipTests`. The BuildXL
  template now declares `SkipTests`, `azure-pipelines.yml` forwards it, and a
  compile-time `${{ if }}` removes only the test step.

Evidence: `test_unit_test_summary_reports_pack_from_the_recorded_build_targets`
runs the real runner on fabricated build output for `Build;Pack`, `Build` and
an absent `Targets`. `test_skip_tests_removes_only_the_unit_test_step` and the
updated `test_buildxl_is_enabled_by_default_independently_of_skip_tests` cover
the pipeline gate. With the three production files reverted, those tests failed
(the Pack row mismatch, a missing template `parameters` block, and an import
without `SkipTests`). With the fix, `python .github\scripts\test_buildxl_pipeline.py`
ran 44 tests, all passing.

## 2026-11-11: preserve journals when a query fails

Review of `9435e80cf4736dc2cfaadf843bb88d821fd928b3` identified an
error-handling gap in the new CI prerequisite: a failed query does not prove a
journal is inactive, so unconditionally creating one could resize an active
journal. This violates the existing preservation contract.

A real, read-only `fsutil.exe usn queryjournal Q:` probe exited 1 and reported
`Error 1179: The volume change journal is not active.` The command's exit code
alone is insufficient. Create only when a failed query reports Win32
`ERROR_JOURNAL_NOT_ACTIVE` (1179) in the diagnostic's error-code position.
Do not match English message text or a number occurring in journal metadata.
Retain the query diagnostic and fail without mutation for other errors,
including access denial, deletion in progress, and unrecognized output.
The existing local-driver fallback remains unchanged.

Extend the actual-inline-script tests with those query-error cases and a
non-English error prefix. Keep all journal commands faked inside their existing
child-process boundary; no real volume settings may change.

### Query-error correction: test-value evidence

The tested source is `9435e80cf4736dc2cfaadf843bb88d821fd928b3` plus the
correction. Its executable-only `git diff --binary` patch SHA-256 is
`D038BC6D96116A9A4505190FA4B51ABC7519259F1664ED0F39F371B8A06DEE9A`.
Runner versions and the child-process isolation contract are unchanged.

Keep the changed regression script with the original job YAML in an isolated
comparison outside the checkout, then replace only that YAML for the paired
run. `test_change_journal_query_failure_preserves_existing_journal` provides
successful fake creation/verification responses too, so the old implementation
actually issues the unwanted mutation and incorrectly exits 0; a fixture error
cannot manufacture the red result.

| Executed command / source state | Result |
| --- | --- |
| `python "$comparison\.github\scripts\test_buildxl_pipeline.py" -k query_failure` / original job YAML at `9435e80cf4736dc2cfaadf843bb88d821fd928b3` | Exit 1; one method executes and fails its intended nonzero-exit assertion in all four subcases: access denied, deletion in progress, unrecognized output, and a journal-metadata number collision. No errors or skips. |
| Same command and unchanged tests / corrected job YAML | Exit 0; the method and all four subcases pass, requiring that only the query executes and its diagnostic/code are retained. |
| `python .github\scripts\test_buildxl_pipeline.py` / corrected worktree | Exit 0; all 29 methods pass, with no failures, errors, or skips. |

This is **executed: detected** for the reported query-error defect.
`test_missing_change_journal_is_created_and_verified` also still creates and
verifies an inactive journal with both English and German error prefixes.
The only real filesystem command was the read-only probe above; no real journal
was created, resized, or deleted. Hosted validation of the corrected revision
remains pending.

## 2026-11-11: initialize the CI workspace change journal

[Azure build 1676185](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1676185)
reports DX7135 for the workspace's D-volume in both BuildXL configurations.
That run uses `d12b49e407477117dcdf6dbef1b1499988782529`, before the
read-only automatic filesystem-mode detection below. Neither revision provisions
the agent's journal, and the reported run already requests `-NoJournal`.
Disabling journal-backed optimizations is therefore not a substitute for
initializing the CI volume.

Initialize only the checkout volume in the BuildXL job, after checkout and
before restoring its action cache or invoking the driver. Derive the volume
from `BUILD_SOURCESDIRECTORY`, rather than assuming D:. An existing journal
must remain unchanged: Microsoft's [fsutil usn reference](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/fsutil-usn)
documents that `createjournal` also resizes existing journals. Query first;
create a missing journal with BuildXL's recommended 512 MiB maximum and
128 MiB allocation delta, then query again to verify activation.
Creation or verification failure must fail this prerequisite with the native
diagnostic and exit code, not silently continue with the same warning.
The [fsutil permission requirement](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/fsutil)
means the Windows CI agent must run elevated; do not launch an interactive UAC
prompt or change an agent-wide policy.

Keep the local driver read-only and preserve its explicit `-NoJournal` override
and full-hashing fallback. Do not change other volumes, disable sandbox checks,
or change the pinned BuildXL/SDK, native build, retry, cache isolation, or shipping
Arcade jobs. The journal belongs to the CI agent volume's lifetime, not a local
build invocation; do not delete it during job cleanup.

Extend `test_buildxl_pipeline.py` to check setup ordering and execute the actual
inline PowerShell against a child-process-local `fsutil.exe` fake. Cover an
existing journal, missing journal on different drive letters, creation failure,
and failed verification. The existing suite's 23 cases pass before this change.
Tests must never create or modify a real developer-volume journal. Hosted
activation, agent permissions, and disappearance of DX7135 require a run of the
changed pipeline; local mocked execution alone cannot establish those outcomes.

### Journal setup validation and test-value evidence

Tested source: `50b513022be7c356cb342866a3b755a4b18bf97d` plus the local
pipeline and regression-test changes. The executable-only `git diff --binary`
patch SHA-256 is
`ADA79F2F1A845DEFE6C7E2E563F7EFA15B3BB770C5EC0ECFC7F25CF05AF5A601`;
documentation is excluded to avoid a self-referential identity.
Runners: PowerShell 7.6.9 (`pwsh`) on Windows, Python 3.12.10, PyYAML 6.0.2.

| Contract | Retained regression |
| --- | --- |
| Setup runs after checkout, before cache restore and native build | `test_change_journal_is_initialized_before_cache_and_build` |
| Existing journals are queried without resizing | `test_existing_change_journal_is_preserved` |
| Missing journals are created and verified on D: and an alternate drive | `test_missing_change_journal_is_created_and_verified` |
| Creation errors block setup and retain the native diagnostic/code | `test_change_journal_creation_failure_blocks_build` |
| A successful create command alone is insufficient | `test_change_journal_verification_failure_blocks_build` |

For the isolated comparison, copy the base `azure-pipelines.yml` and
`eng\pipelines\jobs\buildxl.yml`, retaining the changed
`.github\scripts\test_buildxl_pipeline.py` at the same relative location.
`$comparison` below denotes that task-owned directory outside the checkout.
Replace only its job YAML with the fixed version for the second run;
the regression-test bytes and selection remain identical.

| Executed command / source state | Result |
| --- | --- |
| `python "$comparison\.github\scripts\test_buildxl_pipeline.py" -k change_journal` / base job YAML | Exit 1; five methods execute with six intended assertion failures, including both missing-journal subcases. No errors or skips; the absent setup issues no journal commands and incorrectly succeeds in failure scenarios. |
| Same command and retained tests / fixed job YAML | Exit 0; all five methods pass. |
| `python .github\scripts\test_buildxl_pipeline.py -k change_journal` / fixed worktree | Exit 0; all five methods pass. |
| `python .github\scripts\test_buildxl_pipeline.py` / fixed worktree | Exit 0; all 28 methods pass, with no errors, failures, or skips. This retains all 23 existing pipeline, collector, and read-only local-driver cases. |

This is **executed: detected** evidence for the CI setup contract, not proof of
real journal activation or a hosted performance improvement. Tests run serially
through `unittest`; each PowerShell child owns its environment and command fake.
No real `fsutil` command or volume mutation occurs. No shipping binaries,
packages, public APIs, or test-assembly scheduling change, so no product rebuild
or package validation is needed. The hosted-agent permission requirement and
absence of DX7135 remain unverified; no pipeline was queued or GitHub content
published as part of this local fix.

## 2026-11-11: correct the performance setup

The setup audit of [Azure build 1674906](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1674906)
confirmed a successful Release build with 226 cache misses, no hits, and no
uncacheable processes. The job had no persisted action cache, disabled managed
shared compilation, and scheduled eight processes on four logical CPUs. Its
32-minute engine execution averaged 100% CPU; graph construction took about
10 seconds. The matching MTP `net10.0` main compiler task took 160.5 seconds,
versus 23.4 seconds in normal CI. These observations identify setup differences,
not the isolated contribution of each difference.

The requested correction preserves native project scheduling, analyzers,
sandbox/file-access enforcement, project frameworks, and blocking failures:

- Enable the resolver's supported managed shared compiler and its file-access
  logger, rather than manually breaking an arbitrary compiler out of the sandbox.
  Keep the MSBuild reference backend's compiler-reuse setting aligned.
- Default concurrency to the process's available logical CPU count, capped at
  the existing 64-worker limit; retain explicit `-Jobs` overrides.
- Restore and save the local action cache with Azure's branch-scoped `Cache@2`.
  Use toolchain/configuration-qualified, immutable run keys with a compatible
  restore prefix. Keep checkout cleaning, and do not cache binary/intermediate
  output directories, running compiler state, credentials, or the whole checkout.
  The engine's default cache root includes content, fingerprints, and serialized
  graph-cache metadata; BuildXL validates restored entries before reuse.
  Use a stable checkout-local
  NuGet path instead of embedding build/attempt IDs in tracked process inputs.
- Detect journal availability read-only. Use journal/content-table/hardlink
  optimizations when available, otherwise explicitly report the full-hashing
  fallback. Preserve `-NoJournal` as an explicit override. Never enable a volume
  journal or disable sandbox checks as part of this script.
- Retain .NET SDK MSBuild for the native resolver and the `-Engine MSBuild`
  comparison. Normal shipping CI must keep desktop MSBuild for classic UAP;
  changing that job merely to make its timing comparable would drop coverage.
  Record the effective compiler, concurrency, and filesystem policy, and use the
  matched reference command for engine-only comparisons.

The producer remains the checksum-pinned public BuildXL deployment and the
SDK pinned by `global.json`; the consumers are the existing local driver and
Windows Debug/Release jobs. A missing cache is a normal cold build, not a reason
to skip restore/build or fall back to another engine. Azure owns cache
authorization and branch isolation. Each action still validates its actual
inputs before reusing outputs; a pipeline cache hit is not itself an action hit.
Cancellation/failure ownership and the bounded native-build retry are unchanged.
No shipping package/API or release-branch behavior is changed by this experiment.

Validation extends the existing script suites: parsed pipeline cache
contracts, automatic/default and explicit settings, real shared-compiler
input invalidation (including preserved timestamps), unchanged action hits,
missing-output recovery, and failure propagation. Real native builds and the
SDK-matched reference must still produce equivalent assemblies. Hosted cache
restore/save and a hosted performance improvement remain unproven until the
changed pipeline runs; no new speedup is claimed from configuration alone.

The corrected defaults have completed a real Release `TestFx.slnx` build:

```powershell
pwsh -NoLogo -NoProfile -File .\eng\buildxl.ps1 `
    -Project TestFx.slnx -Configuration Release -OutputId r
```

Exit 0; all 67 solution project paths reconcile to 226 process-instance binlogs,
with 226 cache misses, no hits, and no failed processes. The effective default
was 32 workers on this 32-CPU Windows host. Read-only probing reported the
unavailable Q-volume journal and selected full hashing without an explicit
`-NoJournal` switch. The native compiler binlog records
`UseSharedCompilation=True` and `CompilerServer: server - server processed
compilation`, including the resolver's compiler-access logger.
The same selector on the available C-volume journal selects `Journal`, while
the explicit override selects `FullHashing`. No volume settings were changed.
This local coverage result is not a comparison with the four-CPU hosted run.

Repeating that full-solution command exited 0 with **226 hits, zero misses**.
The engine's execution phase was 22.8 seconds; this is one unchanged local
cache check, not a three-sample timing baseline or a hosted-CI speedup.
A separate fresh-output recovery probe saved only the default cache directory,
removed its task-owned binary/intermediate/object directories, restored the
snapshot, and rebuilt the TRX graph. All six actions were cache hits, all 67
output files returned, and the three expected assembly identities matched.
This tests actual persisted-cache recovery rather than leaving old DLLs on disk.
The SDK-matched `-Engine MSBuild` TRX build also exited 0 with the same 67-file
inventory and three assembly identities. Metadata confirms identical SDK,
MSBuild/compiler paths, shared compilation, CPU limit, framework/configuration,
and resolved filesystem mode in the two backends. Embedded source/output paths
can differ, so this is not a byte-identical-binary claim.

### Correction validation and test-value evidence

Source state is base `cb020393f8c050fd794f575ca69be4ddf673d2ea` plus the
uncommitted setup correction. The actual producer versions remain SDK
`12.0.100-alpha.1.26556.115` and BuildXL `0.1.0-20261030.6`.
The retained executable-only patch SHA-256 is
`08617CAEE31D6053CEABEB0B0323B29CAB8132E7F2EA47D40AB568EDACBCB3CB`;
it includes the driver, resolver, benchmark, validator, pipeline job, and Python
regressions, but excludes documentation so this identity is not self-referential.

| Requirement | Evidence |
| --- | --- |
| Reusable, qualified, branch-scoped cache snapshots | `test_action_cache_uses_qualified_immutable_key_and_compatible_restore_prefix`, `test_action_cache_restores_only_actions_between_checkout_and_native_build`, and `test_action_cache_hit_never_skips_native_build`; real saved-cache recovery restores six actions and 67 files without old binaries/intermediates. |
| Stable package paths and native auto-settings | `test_checkout_and_nuget_cache_are_job_isolated` and `test_native_build_targets_full_solution_and_preserves_exit_code`. |
| CPU-sized defaults, explicit worker limits, and SDK-matched backends | `SettingsAndProvenance` checks default and explicit 1/64 workers, existing pinned compiler files, equal backend profiles, and prepare-only behavior. The real SDK reference also produces equivalent outputs. |
| Shared compilation still tracks source content | `SharedCompilerTracksChangedInputs` compiles assembly version `1.0.0.0`, changes the source to `2.0.0.0` with the original timestamp, requires a cache miss and the new version, then requires an unchanged cache hit. SDK analyzers and shared compilation remain enabled. |
| Read-only journal detection and explicit fallback | `test_journal_mode_checks_every_relevant_volume_read_only`, `test_missing_journal_falls_back_with_diagnostics`, and `test_no_journal_explicitly_forces_full_hashing`. These execute the actual helper with an isolated fake journal command. Available/unavailable real local volumes were also checked read-only. |
| Preserve framework selection, errors, caller state, and output recovery | All nine pre-existing native cases remain, including `SolutionBuildPreservesProjectFrameworks`, `BuildFailurePropagates`, `CallerStateRestored`, `UnchangedBuildUsesCache`, and `MissingOutputRestoredFromCache`. |

Executed commands:

| Command | Result |
| --- | --- |
| `python .github\scripts\test_buildxl_pipeline.py` | Exit 0; 23 executed/passed, zero failures/errors/skips. All 17 original case identities remain. |
| `pwsh -NoLogo -NoProfile -File .\eng\buildxl\validate.ps1` | Exit 0; all 11 named cases executed/passed. The parsed `results.json` reconciles 19 child invocations; the two deliberately failing children retain exit 1 and every other child exits 0. |
| `pwsh -NoLogo -NoProfile -File .\eng\buildxl\benchmark.ps1 -SelfTest` | Exit 0; all six existing statistics/output/export self-checks pass. |
| Full-solution Release command above, repeated unchanged | Both exit 0; cold 226 misses, unchanged 226 hits/zero misses. |
| `pwsh -NoLogo -NoProfile -File .\eng\buildxl.ps1 -Project src\MTP\Microsoft.Testing.Extensions.TrxReport\Microsoft.Testing.Extensions.TrxReport.csproj -TargetFramework net10.0 -Engine MSBuild -OutputId m` | Exit 0; settings, 67 output paths, and three primary assembly identities match the native backend. |

Native regression results are retained in
`artifacts/buildxl-validation/16c0d77f5fb2468686bc17bdd79d7676/results.json`.
The generated C# fixture's UTF-8 BOM was independently checked.
The tests remain serial: child journal mocks cannot alter real volumes,
collector trees are per-test, and the compiler fixture precedes the shared TRX
closure/cache checks. No test scheduling or shipping package layout changed.

The same retained assertions also ran against isolated counterfactuals, without
changing the real worktree or its generated outputs:

| Contract / retained test | Without the correction | Correct controls |
| --- | --- | --- |
| Old pipeline / cache-key, package-path, native-command tests | Actual base job YAML: all three methods execute and fail their intended assertions; zero errors/skips. | Five selected methods pass before and after the pipeline/journal counterfactuals. |
| Missing-journal fallback / `test_missing_journal_falls_back_with_diagnostics` | A buildable helper mutation ignoring failed queries produces three expected assertion failures across its three subcases; zero errors/skips. | Same method passes before/after. |
| Explicit override / `test_no_journal_explicitly_forces_full_hashing` | Ignoring `-NoJournal` produces one expected assertion failure, not a launch/setup error. | Same method passes before/after. |
| CPU default / `SettingsAndProvenance` | Restore only the fixed eight-worker default in a comparison clone outside the repository: one case executes and fails `Expected <32>, got <8>.`; its child preparation exits 0. | The same case passes before and after both settings counterfactuals. |
| Shared compiler / `SettingsAndProvenance` | Restore disabled compilation policy and matching metadata in that clone: one case executes and fails `Expected <True>, got <False>.`; child preparation exits 0. | The same case passes before/after. The real shared-compiler invalidation case separately passes. |

These are **executed: detected** assertions. The settings/helper mutations are
targeted counterfactuals, not claims that the new API shape existed at the base
revision. The comparison clone shared only the existing pinned SDK/tool
deployment, performed no native compilation, and was removed along with its
borrowed tool junction. Pipeline-cache service transfer, hosted performance,
and native journal-optimized execution on this journal-less checkout remain
unverified. Do not equate the local 226-hit result with a hosted cache hit rate.

## 2026-11-10: build the repository instead of benchmarking in CI

The requested outcome is a real BuildXL repository build, with performance
analysis deferred until useful build data exists. The three-project,
18-sample comparison does not provide that coverage.

The entry point is the existing Windows solution, `TestFx.slnx`,
rather than a second manually maintained project list. Preserve each project's
declared target frameworks, project references, analyzers, generators, and build
checks. Include product, test, utility, and sample projects selected by that
solution; do not pack, sign, or replace the shipping Arcade jobs. Tests are no
longer excluded: see [2026-11-17](#2026-11-17-run-the-bazel-matched-unit-suites-on-buildxl-outputs).
The solution remains the maintained project inventory; do not add a separate
manually curated project allowlist.

The native resolver uses .NET MSBuild. The existing
`SkipUapTargetFramework=true` escape hatch excludes classic `uap10.0.16299`,
which requires desktop MSBuild through MSBuild.Sdk.Extras. This is a declared
toolchain limitation, not permission to force every project to `net10.0` or
silently drop other failing projects. Modern Windows targets remain in scope.
Native Debug and Release verification below covers all 67 solution projects and
226 project instances per configuration.

The producer is the checksum-pinned BuildXL deployment plus Arcade's pinned
SDK; the consumer is a separate Windows Azure Pipelines job. Restore must
complete with the same global properties before the native resolver schedules
`Build`. Restore, graph, sandbox, and compilation failures fail the job without
falling back to MSBuild. Cancellation remains owned by the pipeline task and
its child process tree. Outputs/cache stay checkout-local and isolated from
shipping outputs. Do not introduce remote caches or credentials.

The job runs one repository build per Debug/Release configuration, streams
its real output, and retains
source/toolchain provenance, engine counters/execution logs, and per-project
binlogs on success or failure. Remove benchmark repetitions, synthetic source
markers, and benchmark-as-test publication from CI. Keep the explicit local
comparison command available as a separate experiment.

| Requirement / risk | Automated evidence | Rendered check / gap |
| --- | --- | --- |
| Build the solution rather than the TRX graph | `DefaultBuildSelectsRepositorySolution`; real native Debug/Release `TestFx.slnx` builds, each with 226 executed processes and all 67 project paths reconciled to the solution. | Native console output inspected; a hosted run of the changed YAML has not been queued. |
| Preserve project-specific framework declarations | A two-project solution fixture with distinct framework declarations and independently expected outputs. | Nonvisual build contract. |
| Keep native execution and failures authoritative | Existing native closure, failure propagation, invalidation, cache reuse, and output recovery cases. | Retain real child-process diagnostics, not only a timing summary. |
| Keep CI build-only and retain useful evidence | Sixteen parsed-YAML/real-collector cases; both full native builds' project logs retained and verified byte-for-byte. | Azure job/artifact UI requires a run of the changed YAML. |

Research: `eng/Build.props` selects `TestFx.slnx` for normal Windows builds;
`Directory.Build.props` documents the classic-UAP/.NET-MSBuild incompatibility.
BuildXL's `MsBuildWorkspaceResolver.TryRetrieveParsingEntryPoint` accepts
explicit relative entry points without restricting them to its automatic
`.proj`/`.sln` discovery extensions. Solution-format compatibility must still
be exercised with the pinned deployment.

Alternatives: retaining the benchmark does not meet the requested coverage;
forcing one TFM would discard supported framework/platform branches; wrapping
`build.cmd` in a single cached process would not use native project scheduling.
Start with the existing solution and only narrow scope for demonstrated,
documented incompatibilities.

## Original experiment: problem and contract

Experiment with BuildXL scheduling and caching the existing TestFx MSBuild
projects. This is an opt-in Windows x64 development experiment, not a replacement
for Arcade, the existing Bazel experiment, or the shipping pipeline.

The initial workload is `Microsoft.Testing.Extensions.TrxReport` and its project
references, targeting `net10.0`. This exercises the platform, reporter, resource
generation, analyzers, and project-to-project dependencies without requiring
UWP, WinUI, browser, or WASI workloads. Windows-only scope and this initial
workload are reversible assumptions, not a request to drop other targets.

- Arcade's existing bootstrap owns the SDK pinned by `global.json`. NuGet
  restore precedes BuildXL and uses the same properties as compilation.
- BuildXL's native MSBuild resolver owns project scheduling and caching;
  wrapping an entire `build.cmd` invocation in one cached process is not the
  experiment.
- Experimental binaries, intermediates, engine state, cache, and logs must not
  overwrite normal Arcade outputs. Existing project definitions, analyzers,
  generated resources, and API validation remain authoritative.
- Failed restore, graph construction, sandbox validation, or compilation must
  fail the command. There is no silent fallback to the ordinary build.
- Builds are local-only. No remote cache, distributed execution, credentials,
  CI changes, package publication, or release-branch enablement is implied.
- Pack, signing, acceptance testing, the full solution/workload matrix, and
  non-Windows execution remain with the existing build until separately proven.

## Running the experiment

Run from the checkout root with **PowerShell 7** on Windows x64. The default
builds `TestFx.slnx` using each project's declared frameworks:

```powershell
pwsh -NoProfile -File .\eng\buildxl.ps1
```

The driver checks the source, SDK, package, and output volumes read-only. When
their journals are available, it uses journal-backed input tracking, the file
content table, and hardlinks. On ReFS or another volume without an accessible
journal, it reports the reason and automatically uses full input hashing.
Force that compatibility profile explicitly with:

```powershell
pwsh -NoProfile -File .\eng\buildxl.ps1 -NoJournal
pwsh -NoProfile -File .\eng\buildxl\validate.ps1 -NoJournal
```

The first invocation downloads the checksum-pinned public BuildXL deployment
and uses Arcade's existing helper to acquire the exact repository SDK. It does
not install system tools or the full solution's optional workloads.

`-Project` accepts a checkout-local `.csproj`, `.fsproj`, `.sln`, `.slnx`, or
`.slnf`; `-Configuration Debug|Release` selects the build configuration.
Without `-TargetFramework`, no global framework override is applied.
`-TargetFramework net10.0|net11.0|netstandard2.0` remains available for an
explicitly constrained project experiment:

```powershell
pwsh -NoProfile -File .\eng\buildxl.ps1 `
    -Project src\MTP\Microsoft.Testing.Extensions.TrxReport\Microsoft.Testing.Extensions.TrxReport.csproj `
    -TargetFramework net10.0 -NoJournal
```

Both restore and compilation set `SkipUapTargetFramework=true`: classic UAP
requires desktop MSBuild, while the resolver uses .NET MSBuild. This does not
exclude the modern Windows TFMs. The build remains experimental; the executed
coverage and any additional limitations are recorded below rather than inferred
from the solution's existence.
`-SkipRestore` is available only after a successful matching restore.
`-Pack` runs `Build;Pack` in the same graph and writes the packages to
`<output>\packages\<Configuration>\Shipping|NonShipping` instead of Arcade's
`artifacts\packages`; see
[opt-in pack](#2026-11-17-xlf-parity-and-opt-in-pack-on-buildxl). Every build
sets `UpdateXlfOnBuild=false`, so BuildXL never rewrites the checked-in XLF files.

Binaries are in `artifacts\buildxl\bin`, intermediates in
`artifacts\obj\buildxl`, and the local action cache and engine logs are under
`artifacts\buildxl`. The pinned deployment is in `artifacts\buildxl-tools`.
Concurrency defaults to the available logical CPU count (at most 64); `-Jobs`
overrides that limit for controlled experiments. Per-project MSBuild binlogs are under
`artifacts\buildxl\Out\Logs\MSBuild`; restore writes
`artifacts\buildxl\logs\restore.binlog`. `toolchain.json` records the source
revision, SDK/BuildXL versions, configuration, framework policy, concurrency,
compiler-reuse policy, SDK MSBuild/compiler paths, and the resolved filesystem mode.
The validation script retains separate console logs, counters, and a parsed
per-case `results.json` in a unique `artifacts\buildxl-validation` directory.
It intentionally exercises a failing build and deletes/retrieves one generated
reporter DLL; it does not edit product sources. Its cache/closure checks still
select the small TRX graph explicitly, while its solution fixture checks distinct
project-framework declarations and its default-selection case checks
`TestFx.slnx`.

Do not run this backend, its validator, or another builder concurrently in
the **same checkout**. Different invocations share this checkout's BuildXL
outputs and cache. The source mount is not declared scrubbable, but BuildXL
does clean its own recorded generated outputs. The local driver does not configure
a remote cache backend. CI restores/saves this local cache through Azure's
branch-scoped pipeline cache; it never reuses shipping outputs.
The engine server remains disabled. Managed compiler reuse is enabled through
the native resolver's supported compiler-access logger, retaining input tracking
and sandbox enforcement rather than manually exempting compiler accesses.

Keep the checkout and any `-OutputId` short when building Windows app-model
projects. The Windows SDK's native PRI tool can exceed its path limit after
adding temporary suffixes, even when the `.pri` output path itself fits.
The CI job uses the short default layout; local full-solution verification uses
one-character `d`/`r` output IDs rather than benchmark-style descriptive IDs.

`-NoJournal` still emits BuildXL's missing-journal warning. It disables
metadata/journal optimizations, **not** sandbox enforcement or content hashing.
Do not enable a shared volume's journal or suppress file-access violations just
to make this experiment pass.

## Comparing build performance

The comparison is now a **local-only experiment**, not the CI workload:

```powershell
pwsh -NoProfile -File .\eng\buildxl\benchmark.ps1 -SelfTest
pwsh -NoProfile -File .\eng\buildxl\benchmark.ps1 -Samples 3
```

By default, results go into a new `artifacts\buildxl-perf\<run-id>` directory.
`-ResultsDirectory <new-absolute-directory>` selects a different evidence
directory; it must not exist. Binary/intermediate/action-cache directories use
unique `-OutputId` values under `artifacts\buildxl-runs` and
`artifacts\obj\buildxl-runs`, so the experiment neither cleans the regular build
nor borrows an old action cache. Generated benchmark input and import files
live in `artifacts\buildxl-perf-fixtures`, not the product source tree.

The benchmark explicitly selects the TRX project and `net10.0`; it does not
inherit the driver's full-solution default. The shared driver also supports
`-Engine MSBuild` for the reference build,
`-Jobs` for equal concurrency limits, `-AdditionalTargets` for a checkout-local
benchmark import, and `-PrepareOnly` for untimed tool/package acquisition.
Its default engine remains BuildXL. Do not compare the reference backend
against the shipping Arcade pipeline's complete pack/test job: this comparison
is deliberately limited to equivalent builds of the TRX project graph.
Both backends use the pinned SDK's MSBuild/Roslyn and shared compilation, unlike
normal Windows shipping CI's desktop MSBuild. For a full-solution SDK-matched
reference build, invoke the driver with `-Engine MSBuild -Project TestFx.slnx`;
keep configuration, `-Jobs`, source/output starting state, and restore policy
matched. That command alone is not a repeated performance baseline.
New benchmark results use the `SharedCompilation.v2` trend series and record
the resolved filesystem profile. The historical measurements below used
compiler reuse disabled and are not measurements of the corrected defaults.

### Observed local results

Command executed from the checkout root:

```powershell
& .\eng\buildxl\benchmark.ps1 -Samples 3 -Jobs 8 -NoJournal `
    -ResultsDirectory (Join-Path $PWD 'artifacts\buildxl-perf\local-20261109-01')
```

It exited **0**, with **18 selected/executed/verified benchmark samples**: three
per engine/scenario. The order alternated MSBuild/BuildXL, BuildXL/MSBuild,
MSBuild/BuildXL. The host was Windows x64 `10.0.26300.0`, ReFS, 32 logical
processors, PowerShell `7.6.9`; both engines were capped at eight workers.
SDK and BuildXL versions match the original experiment above.

| Scenario | MSBuild median (observed range), seconds | BuildXL median (observed range), seconds | BuildXL elapsed increase |
| --- | ---: | ---: | ---: |
| Output-cold | 53.906 (53.865-61.192) | 70.400 (68.869-80.902) | 30.6% |
| Changed input | 55.537 (50.892-56.876) | 64.769 (63.027-74.125) | 16.6% |
| No-op | 6.861 (6.592-7.114) | 12.533 (10.082-13.731) | 82.7% |

BuildXL was **slower for this small local workload**; the result does not justify
replacing the default build. This is not a cache failure: every BuildXL cold
sample had six misses and zero hits, each changed-input sample had three misses
and three hits, and all no-op samples had six hits and zero misses.

All nine paired output inventories matched at **67 files**, and primary assembly
identities and the expected baseline/changed metadata marker were checked in
every sample. An untimed successful baseline build preceded each measured
changed-input or no-op run. Fresh output directories establish the output-cold
state without deleting any shared or earlier-run outputs.

Elapsed times include fresh PowerShell/driver startup, explicit restore, engine
initialization, build/cache lookup, and binary/console logging. Package/tool
downloads and scenario preparation are outside the timer; NuGet and OS caches
were not cleared. Both backends keep compiler analyzers enabled, use no reusable
engine/compiler server, and disable the same non-hermetic IDE-cache side effect.
BuildXL uses its real per-project binlogs and the reference uses a normal
MSBuild invocation's binlog; logging is enabled in both, not assumed free.

These are medians/ranges from three samples on **one machine, one small graph,
one SDK/BuildXL pair, and the ReFS full-hashing profile**. There is no independent
rerun or statistical-significance claim, and the measurements do not establish
full-solution, NTFS-journal, clean-network, packaging, testing, or whole-CI
performance. No part of the gap is attributed to a particular cause without
separate diagnostic evidence.

### Repository pipeline build and retained data

`azure-pipelines.yml` imports `eng/pipelines/jobs/buildxl.yml` as the independent
**BuildXL** job with **Debug** and **Release** matrix entries.
`EnableBuildXL` defaults to **true**; queue-time `false` omits both entries.
Since 2026-12-16 it also controls the Linux side-by-side job, and the Windows
job builds and packs.
This replaces the previous `EnableBuildXLPerformance` queue-time parameter.
The existing trusted path classification and unknown-classification fallback
are preserved. The gate now accepts **product or sample changes**, because
samples are part of the solution; infrastructure-only and XML-doc-only changes
retain their exclusions. `SkipTests` does not omit these jobs; since
2026-11-17 it removes only their Bazel-matched unit-test step.

Each entry invokes `eng/buildxl.ps1 -Project TestFx.slnx` with its configuration,
CPU-sized concurrency, tracked shared compilation, and automatic filesystem
profile selection. There is one normal restore/build, no warm-up,
synthetic source marker, benchmark repetition, or comparison threshold.
Before starting the engine, the wrapper pre-caches the Visual Studio telemetry
MAC hash that MSIX packaging tasks would otherwise compute by launching
`getmac` inside a pip. A failed task can retry the same native build once to
recover from any remaining Windows child-process teardown race; a second
failure still fails the job.
The native engine's stdout/stderr reaches the Azure task directly instead of
being redirected to a benchmark sample log. Tests are compiled as part of the
solution and are not represented as synthetic benchmark tests. Since
2026-11-17 a separate step also executes the Bazel-matched unit suites from the
BuildXL outputs (see that entry).
The ordinary Arcade build/pack/test jobs remain the shipping authority.

The job retains `toolchain.json`, the consumed `config.dsc`, engine `logs`
(including counters and execution logs), and `Out/Logs/MSBuild` project binlogs
in **buildxl-Debug-Attempt&lt;attempt&gt;** or
**buildxl-Release-Attempt&lt;attempt&gt;**. Collection runs after success or
failure, tolerates absent/partial output trees, and never includes the local
action cache or binary tree in the log artifact. Publication requires actual
evidence to exist.
These raw build artifacts support later performance analysis without claiming
matched workloads or a speedup now.

The standalone job preserves Arcade's public-project
`Codeql.SkipTaskAutoInjection` and `skipComponentGovernanceDetection` policy.
The earlier injected tracer wrote `build-tracer.log` and `tags.db` outside
BuildXL's declared outputs; sandbox enforcement remains enabled.
CodeQL scanning remains in the official and dedicated CodeQL pipelines.
No BuildXL remote backend or custom cache credentials are configured.
`Cache@2` separately persists `artifacts/buildxl/cache` with Azure's native
branch/pipeline isolation. Keys bind the OS, configuration, SDK/toolchain files,
and driver/resolver imports; a build/attempt suffix creates a new immutable
snapshot while a compatible prefix restores the latest prior one. Pull requests
save under a non-restorable prefix with an emptied directory (see 2026-12-01).
`NUGET_PACKAGES` is the stable checkout-local `.packages` path, so build IDs
do not salt tracked package paths. A clean checkout prevents leftover local
state from bypassing the pipeline cache's authorization scope. Cache restoration
never skips restore or the native engine, and actual engine counters remain the
authority for action reuse. Version metadata and other legitimate changed inputs
can still cause misses even after a pipeline cache restore.

### Previous benchmark pipeline and trends (historical)

Before the repository-build change, `azure-pipelines.yml` imported
`eng/pipelines/jobs/buildxl-performance.yml` as the independent
**BuildXLPerformance** job. `EnableBuildXLPerformance` defaulted to **true**;
queue-time `false` omitted it. The job followed product-change classification and
ran on main CI, nightly, manual builds, and product-changing PRs; samples-only,
infrastructure-only, and XML-doc-only changes retain the existing skip behavior.
Unknown classification runs the comparison. `SkipTests` still controls the
existing product tests, not this build benchmark.

The Windows image, three paired samples, eight-worker limit, and `-NoJournal`
policy are explicit and match the local command. No remote/action cache is
restored, and each job has a fresh package cache primed outside measured work.
The job fails on build/output/cache-contract errors or an incomplete sample
matrix, **not** on a noisy percentage threshold.

The standalone job applies Arcade's existing public-project policy for
`Codeql.SkipTaskAutoInjection` and `skipComponentGovernanceDetection`. Without
those defaults, the CodeQL tracer injected into
[run 1672558](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1672558)
wrote `build-tracer.log` and `tags.db` outside BuildXL's declared outputs,
failing sandbox validation. Keep sandbox enforcement enabled; CodeQL scanning
remains in the official and dedicated CodeQL pipelines.

After success or failure, that job uploaded the Markdown summary and retained
`results.json`, `timings.csv`, console logs, counters, tool/source/host
provenance, and binlogs in the `buildxl-performance-Attempt<attempt>` artifact.
Per-project logs replayed by a BuildXL cache hit are historical cached action
logs, not evidence that a compiler ran in that sample; the fresh process
counters distinguish those cases.

Its `PublishTestResults@2` step sent the actual measured durations to Azure Test
Analytics with stable series
`TestFx.BuildPerformance.Trx.Debug.net10.Jobs8.FullHashing.v1` and 18 stable
names such as `BuildXL.Cold.Sample1` and `MSBuild.NoOp.Sample3`.
These are **newly executed benchmark cases, not product tests or coverage**.
`benchmark.junit.xml` preserves each sample's own elapsed duration; the JSON and
summary carry medians/ranges and signed savings. Incomplete runs publish a
failing `Benchmark.Completion` case rather than a green empty result.
Use the retained SDK/BuildXL/image metadata when interpreting trends across
toolchain or hosted-image changes.

Local YAML checks covered enabled/disabled expansion, the job's conditions,
publication-on-failure wiring, and its fresh-cache/no-token contract. All
existing affected-test rollout/gating self-tests still pass. The original
`BuildXLPerformance` check succeeded in
[Azure build 1671415](https://dev.azure.com/dnceng-public/cbb18261-c48f-4abb-8651-8cdcb5474649/_build/results?buildId=1671415)
for PR head `5c211fbaa7a9d5252248d6d35111bb925dea3712`. Live Test
Analytics/summary rendering has not been visually inspected, and this result
does not validate subsequent source revisions.

### Performance evidence and regression sensitivity

The local result directory above contains complete JSON, CSV, console/binlogs,
and JUnit. All **18 exported names and durations** were independently reconciled
against the 18 measured samples, and all nine paired inventories were checked.
The run's base is `19bfd517ba336e27bbeed4967fc5629e956ccc23`, with source-patch
identity `769F4BDD7BE6BBFBA9331A6A6DC51740B647323A676024F7A4DA30691A5E362A`.
Subsequent documentation does not change the measured executable inputs:

| Measured executable/configuration | SHA-256 |
| --- | --- |
| `eng/buildxl.ps1` | `3515FBC42FBFA2E1CC22F2DB7F6EE02AED6DF1D4079CB9C8FE83DCCD17440865` |
| `eng/buildxl/config.dsc` | `04FE9ECC6FD80B86171EAF21C8F692A98E6E83C09600A409B86810C22DD40FDF` |
| `eng/buildxl/benchmark.ps1` | `EF373F0B2F17A1795817EAC5EBEB52084B8C6F349DB9324ABADC917559E8E6E7` |
| `eng/buildxl/validate.ps1` | `B117B597572761C8F059376D486830E87AF05A26D46C2A7504D6A6340E001FD1` |
| `azure-pipelines.yml` | `96897A94587C06451B1D1F55458BF1C6BE97C61B730798F28855A4DECF26122E` |
| `eng/pipelines/jobs/buildxl-performance.yml` | `3900DBBFE5C4CDD07BF1C8CEF5C249DC6BBCA6204CCFDEFE01539953E0A1F481` |

**Test-value evidence:**

| Contract / case | Executed evidence |
| --- | --- |
| Correct statistics / `MedianAndObservedRange`, `EvenSampleMedian`, `InvalidTimingRejected` | Six benchmark self-checks pass with `-SelfTest`, exit 0. An isolated copy reporting the minimum as the median fails the retained `MedianAndObservedRange` assertion, exit 1; the unchanged script passes again. |
| Complete matching outputs / `MissingOutputRejected`, paired sample validation | The self-check rejects a missing output, and all 18 real samples verify inventories, identities, and changed-input markers. |
| Trend export / `CompleteBenchmarkExport`, `IncompleteRunExportFails` | JSON/JUnit self-checks pass; incomplete data exports a failing completion case. All actual XML durations match their measured JSON samples to the exported precision. |
| Reference failure and original driver contracts | `-Engine MSBuild` preserves a real `BUILDXLTEST001` failure as exit 1. The updated seven-case native smoke suite passes, including caller-state restoration, failure propagation, invalidation, cache reuse, and output recovery. |

The full smoke command was `& .\eng\buildxl\validate.ps1 -NoJournal` (exit 0,
seven selected/executed/passed, zero failures/skips), with report
`artifacts/buildxl-validation/ea2befe1240d4acb8cc0bdd517cf1e45/results.json`.
Self-check fixture cleanup initially hit Windows temporary-directory
permissions; the corrected harness uses and cleans its unique ignored
repository artifact directory instead. That failed setup attempt is not
counted as red-phase behavioral evidence.

## Research and experiments

### 2026-11-11: hosted child-process cleanup failure

[Azure build 1674906](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1674906)
tested merge `e31e4478f393a724d4f93d7ad98991f575b1e4b1` for PR head
`5c5201ff95c01ab7b0ed9f756f02ebc613bbdad9`. The full BuildXL Release job
passed. Debug's WinUI framework compilation exited 0 and produced the assembly,
but BuildXL rejected a surviving `C:\Windows\System32\getmac.exe` child.
The Debug graph therefore finished with 165 successful, one failed, and
60 skipped processes, rather than a successful full build.

The pinned native resolver sets a fixed 500 ms nested-process termination
timeout in `PipConstructor.TryConfigureProcessBuilder`. Its implementation does
not consume the similarly named generic resolver timeout setting, so adding
that setting here would not fix this deployment. Do not allowlist `getmac`,
break it away from the sandbox, suppress the error, or disable build tooling.
The chosen bounded recovery is one Azure task retry of the same native build.
Successful cached projects can be recovered; the failed project must complete
normally. Both attempts retain failure semantics, and a second failure still
fails the job. This is a retry for an observed teardown race, not a benchmark
sample or a claim that the upstream process-lifetime issue is fixed.

The ordinary Windows/Linux jobs failed in `TestFxOpenTelemetryTests`, which
was added on the base side of the merge and is unchanged by this PR. Its child
host receives unsupported `--no-ansi` arguments. Those independent product-test
failures must not be hidden or patched into this build-infrastructure change.
The GitHub analysis upload and review activation also hit installation API
quota limits. A manual retry of the dynamic code-quality run was rejected by
GitHub; a pushed correction will start fresh checks instead.

Local regression coverage checks the bounded retry and preserved final exit
code in the parsed pipeline, alongside the existing native-command and
failure-publication checks. Actual automatic retry behavior remains a hosted
CI validation gap until the changed task runs.

**Test-value evidence:** against base
`5c5201ff95c01ab7b0ed9f756f02ebc613bbdad9`, the retained command
`python .github\scripts\test_buildxl_pipeline.py
BuildXLPipelineTests.test_native_build_retry_is_bounded_and_preserves_failure`
executed one case and exited 1 at `1 != 0` without the retry setting.
After adding the setting, `python .github\scripts\test_buildxl_pipeline.py`
exited 0 with all 17 cases executed/passed and no failures/errors/skips.
This proves the pipeline contract, not execution of Azure's task-retry engine.
The YAML SHA-256 is
`C719704B9CF8D6558C1DE98FB3A4453704B7FFD57AE2527E2F11C4012BEA08D4`;
the retained test SHA-256 is
`CCA770D92B47F67D45ACE75BBF3E4C26D3D57A698578EE7DCFB3DF78FB4F110F`.

### 2026-11-12: preserve summaries across hosted retries

[Azure build 1677171](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1677171),
at `4988a1e87e24722d7ae29ac1f6b021384ddfd060`, exercised the bounded recovery above:
both native configurations initially rejected a surviving `getmac.exe`, then succeeded on their
automatic retry. This closes the hosted retry-execution gap; it does not fix the upstream
500 ms child-process lifetime constraint or justify weakening the sandbox.

Both successful retries also reported `Error writing AzureDevOps summary file` because the
previous attempt's `BuildXL.Summary.md` still occupied the path. Before a native engine invocation,
the wrapper now moves that one existing file to a uniquely named file under
`logs/summary-history`. The current summary path, cache, statistics, and recursive artifact
collection remain unchanged. Deleting the previous file would lose failure evidence, while
changing every invocation's log root would unnecessarily change existing consumers.

**Test-value evidence:** the unchanged
`.\eng\buildxl\validate.ps1 -Case SummaryRolloverPreservesPreviousAttempt -NoJournal`
executes the real pinned BuildXL engine against the TRX project. Without rollover, the engine
exits 0 but the test exits 1 because the expected archived-summary count is 1 and the actual
count is 0. With rollover, the engine and test both exit 0, the previous bytes are retained,
and the current path accepts the summary writer's `CreateNew` contract. Outside Azure DevOps,
the test probes that file contract rather than claiming a hosted summary upload.
The validator SHA-256 is identical in both runs:
`C6264D7025DD71F8887BE00B83C3ABE003AD2A78D2D29B8D626A839F94B51B72`.
The wrapper changes from
`DA1EE775329C8D44D6A338641B02191670BD74B3809FC264E05AEB2F90ADE798` to
`A0B58CEC3266414DE38FC6F4713B8F43CABAA2C0032E0103C20BF5EDFFE89145`.
Results are retained in `artifacts/buildxl-validation/9c0d81afc1454f49b9a026632268bd16/results.json`
and `artifacts/buildxl-validation/b1948fcfb057478aab203f5f7caca0a2/results.json`.
The existing pipeline contracts also pass all 23 cases; the retry limit and final-exit checks
are unchanged. Hosted summary publication with this wrapper remains unverified until CI runs it.

An earlier local setup attempt failed while renaming the extracted tool directory. Extracting
the same hash-verified package directly into a new task-owned deployment completed installation;
that setup failure is not counted as behavioral red evidence.

### 2026-11-13: seed the Visual Studio telemetry MAC cache

[Azure build 1680271](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1680271)
failed Debug's first attempt again with `DX0041`/`DX0064` for a surviving
`C:\Windows\System32\getmac.exe` under `TestFramework.Extensions.csproj` at
`net10.0-windows10.0.18362.0`. The compiler succeeded and the bounded retry
passed. This was the third occurrence after builds 1674906 and 1677171, so the
source of the child process was traced instead of relying only on the retry.

Decompiling the pinned packages shows the cause chain. The WinUI target
(`Microsoft.WindowsAppSDK.WinUI` 1.8) imports
`Microsoft.Windows.SDK.BuildTools.MSIX` 1.7.20250829.1. Its packaging task
helper creates a Visual Studio telemetry session through
`TelemetryService.DefaultSession` when no `VSTelemetrySession` string is
supplied, as on CI. Session startup asks `MACInformationProvider` for the
machine hash. If `HKCU\Software\Microsoft\VisualStudio\Telemetry\PersistentPropertyBag`
has no valid `mac.address` value, it starts `getmac` without waiting and
persists `s:<sha256>` from the completion callback. When the MSBuild node
finishes first, BuildXL's fixed 500 ms nested-process timeout rejects the
survivor. The retry succeeds because the first attempt's callbacks have already
written the cache, and BuildXL does not virtualize HKCU. The package has no
telemetry opt-out for this path, and the existing `DOTNET_CLI_TELEMETRY_OPTOUT`
does not reach it.

Before invoking the native engine, the wrapper now seeds that cache outside the
sandbox. It applies the provider's read rule: a string value is valid unless its
`d:` suffix parses as a double, and it must contain a case-sensitive,
unanchored `[a-f0-9]{64}` match. A valid value is left untouched. Otherwise the
wrapper runs `getmac` synchronously, takes the first non-zero MAC that matches the
provider's pattern, and stores `s:` plus the lowercase SHA-256 of its UTF-8
text. A nonzero exit, missing executable, absent usable address, or registry
error logs a message and continues. The build then keeps its previous behavior,
and the bounded retry remains its backstop. PrepareOnly and MSBuild-engine runs
exit before the helper is reached.

Rejected alternatives: allowlisting `getmac` or letting it break away weakens
the sandbox. Suppressing `DX0041` hides real survivors. Disabling MSIX/MRT
tasks changes build output. An explicit empty `VSTelemetrySession` still
creates a session. Raising the retry count accepts the race instead of
removing its cause. The cache is the provider's documented persistent property
bag. A real value written by Visual Studio would be reused unchanged, so the
helper does not alter telemetry identity.

**Test-value evidence:** in a worktree of base
`2cf92e4e5a532c91adb1035b52969fa8ad944a50` outside the repository, the retained
test file (SHA-256
`6174C5588C5F4DD69DA986D84EB8D8D2831B6C34B5D32898C8E642F78FEC8498`) ran
`python .github\scripts\test_buildxl_pipeline.py BuildXLPipelineTests.test_wrapper_seeds_telemetry_mac_cache_only_before_native_buildxl`.
It executed one case and exited 1 at `1 != 0`, because the base wrapper never
seeds the cache. The base full suite also reports 13 helper-extraction failures.
Those are setup failures and are not counted as red evidence. Copying the new
wrapper (working-tree SHA-256
`606856D775535D69D7CA9BBF60DB339A11A6465088FCFED6D5A7AF9FA316312A`) into
the same worktree made `python .github\scripts\test_buildxl_pipeline.py`
exit 0 with all 34 cases passing. The Windows-only harness runs the extracted
helper against a unique HKCU key with a mocked `getmac` and deletes the key
afterwards. Seven helper mutants each made the five MAC-cache tests exit 1 on
assertions: the old rejection of non-numeric `d:` values, ignoring numeric
`d:` values, case-insensitive matching, accepting zero MACs, lowercasing before
hashing, ignoring the `getmac` exit code, and propagating errors.

A task-owned differential probe also loaded the exact
`tools\net6.0\Microsoft.VisualStudio.Telemetry.dll` shipped in the MSIX
package. For eight cached forms (prefixed, repeated-prefix, unprefixed and
non-numeric `d:` hashes, plus uppercase, short, numeric `d:` and DWORD values),
the helper replaced the value exactly when the real provider would launch
`getmac`. In every case the provider no longer needed `getmac` afterwards. With
no cache, the real provider launched `getmac`, and the value it persisted was
byte-identical to the helper's value. The probe exited 0 with zero mismatches.
A case-insensitive mutant exited 1 on the uppercase-hash case. Probe keys were
removed afterwards. The probe script was a session artifact and is not retained.

Not run locally: a full native BuildXL build. The race is intermittent, so a
local pass would not prove absence. The hosted gap stays open until the BuildXL
job's first attempt logs
`Cached the Visual Studio telemetry MAC hash before starting BuildXL.` and
reports no `getmac` `DX0041` on agents with an empty cache.

### 2026-11-10: native full-solution integration

Base source: `129aff748a337473ebd9a2b9417a6779cd6619d3`, with the
repository-build changes recorded in this section. The original, unchanged
TRX driver completed a fresh native baseline with:

```powershell
& .\eng\buildxl.ps1 -OutputId repo-baseline-d9ab2acb -NoJournal
```

Exit 0; six process instances executed with no cache hits. The pinned SDK was
initially absent (`dotnet --version` reported the repository's SDK-not-found
message); the existing driver bootstrapped it through Arcade and verified the
pinned BuildXL package.

The first expanded invocation was:

```powershell
& .\eng\buildxl.ps1 -Configuration Debug -OutputId repository-debug-d9ab2acb -NoJournal
```

Restore and solution graph construction succeeded, producing 226 project
instances. Execution failed with `MSB4252` when references requested
`GetTargetFrameworks` using a different configuration/platform identity.
The failed project binlogs and the [native pip constructor][pip-constructor]
show why: BuildXL deliberately omits `CurrentSolutionConfigurationContents`
from project command lines. The SDK's `AssignProjectConfiguration` otherwise
unsets configuration/platform for unmatched solution references.
Both restore and execution now set
`ShouldUnsetParentConfigurationAndPlatform=false`, preserving the explicitly
selected configuration. Empty optional import properties are also omitted
rather than serialized as an empty quoted MSBuild argument.

The next expanded invocation, with output ID
`repository-debug-2-d9ab2acb`, reached compilation across the graph and exposed
a second real integration issue in the WinUI TFM. The Microsoft.Windows.SDK
MRT targets call `GetPackagingOutputs` on project references during `Build`,
but do not declare that edge to MSBuild's static target protocol. The new
`eng/buildxl/msbuild.targets` import adds that target dependency only to the
WinUI inner build. `GetPackagingOutputs` already exists, including an empty
implementation for ordinary SDK projects. This keeps the Windows target and
its resource work instead of disabling it or allowing untracked nested builds.
The same import is supplied to restore, reference MSBuild, and BuildXL.

Initial focused checks also caught two setup errors: DScript configuration
must remain a single `config(...)` expression, and bare solution fixtures need
`DefaultTargets="Build"` rather than accidentally selecting their first
`Restore` target. Neither failure is counted as behavioral sensitivity.
After those corrections, `DefaultBuildSelectsRepositorySolution`,
`SolutionBuildPreservesProjectFrameworks`, `InvalidProjectRejected`, and
`BuildFailurePropagates` all passed (four selected/executed, exit 0).
The solution fixture now also asserts the explicit Release configuration and
the reference-configuration policy.

The first protocol-import attempt used `CustomBeforeMicrosoftCommonTargets`.
A focused native framework build exposed why that hook is unsuitable here:
Arcade chained it a second time (`MSB4011`), and the WinUI package explicitly
rejected the overridden MSIX initialization hook. The import now uses the SDK's
independent `CustomBeforeDirectoryBuildTargets` extension point. This preserves
Arcade/MSIX initialization instead of suppressing either diagnostic.

With the bridge in place, the focused `TestFramework.Extensions.csproj` graph
completed all 17 native processes successfully, including modern UWP and WinUI.
The next full-solution attempt completed 223 of 226 processes, exposing two
additional integration/environment constraints rather than a reason to drop
projects:

- The F# SDK selects its `dotnet`-hosted compiler only when `DOTNET_HOST_PATH`
  is available. The resolver's explicit environment omitted it, so F# looked
  for the nonexistent SDK `FSharp\fsc.exe` (`MSB6004`). The tracked environment
  now supplies the exact pinned SDK's `dotnet.exe` to both graph construction
  and project execution.
- The long local output ID made the WinUI unit project's PRI output path
  256 characters before the native tool's `.intermediate` suffix. Its binlog
  records `PRI175`/`PRI222`, with no C# compilation failure. Subsequent
  verification uses short isolated output IDs, retaining the WinUI framework
  and its resource generation rather than disabling either.

The final Debug command succeeded:

```powershell
pwsh -NoLogo -NoProfile -File .\eng\buildxl.ps1 -Project TestFx.slnx `
    -Configuration Debug -Jobs 8 -OutputId d -NoJournal
```

Exit 0; **67 distinct projects, 226 process instances, 226 cache misses, zero
cache hits, zero failed/skipped processes**. This includes F#, modern Windows
resource generation, product libraries, analyzers, test projects, and samples.
The actual YAML collector then retained **1,159 files**, including **226
per-project-instance binlogs**, `BuildXL.xlg`, `DirectedGraph`, `PipGraph`,
counters, and source/toolchain metadata. This is native execution and real
consumer-side log collection, not an empty graph or synthetic benchmark report.

The matching Release command also succeeded:

```powershell
pwsh -NoLogo -NoProfile -File .\eng\buildxl.ps1 -Project TestFx.slnx `
    -Configuration Release -Jobs 8 -OutputId r -NoJournal
```

Exit 0; **226 executed processes, 226 misses, zero hits, failures, or skips**.
Its actual YAML collector also retained 226 per-project-instance binlogs and the
engine graph/counters. Both cold builds used SDK
`12.0.100-alpha.1.26556.115`, BuildXL `0.1.0-20261030.6`, eight workers, and
full hashing. These are build-coverage results, not a performance comparison.

The final complete command `pwsh -NoLogo -NoProfile -File
.\eng\buildxl\validate.ps1 -NoJournal` exited 0 with **nine
selected/executed/passed, zero failed/skipped**. Its parsed JSON confirms all
named cases and records the explicit TRX project/framework arguments for
`CallerStateRestored`. An intermediate harness-only attempt incorrectly used a
string array to splat named arguments into an in-process PowerShell script;
explicit named invocation corrected the binding error. That failed setup is
not counted as sensitivity evidence. Final validator SHA-256:
`6797D2B0E23E1C08BA6333B350464D3B99AB817BC6F64B0AC25D3A65BFB866FC`.

Collect each configuration's evidence before starting the next graph in the
same checkout. The native resolver's catch-all shared output can scrub recorded
generated files from a previous graph even when it used another `OutputId`.
CI matrix entries have separate checkouts; local comparison/verification
retains logs before switching configurations.
After the smoke suite, untimed native cache-recovery runs materialized each
configuration again (226 cache hits, zero misses, exit 0). All **1,130
project-log files per configuration** matched the originally collected files
byte-for-byte, including all 226 binlogs. These cached logs are historical
action logs, not additional compiler executions. The final Release binaries
and WinUI unit-test PRI remain materialized; isolated counterfactual checkouts
and their tool links were removed without changing shared tools.

The reproducible executable-input snapshot includes the changed/new scripts,
target bridge, pipeline YAML, tests, base revision, and removed-path manifest.
It is retained locally as `buildxl-executable-inputs-final.zip`, SHA-256
`242604D32545C044989A7BBAE3C293A25D173580ED1F8257E45B8A0BED8D4496`;
`buildxl-source-identity.json` SHA-256 is
`F02F67A0A7F703D597A14B994031F9E777C1D759B715C374591A6C61D952EF8C`.
Publication and hosted execution were not requested and have not been performed.

#### Repository-build test-value evidence

The retained `SolutionBuildPreservesProjectFrameworks` case ran in an isolated
comparison checkout outside the repository tree, sharing only the pinned SDK
and verified tool deployment read-only. It executed a real two-project native
solution build with distinct framework declarations and Release configuration.
The same validator and assertions were retained in all three runs:

```powershell
pwsh -NoLogo -NoProfile -File "$comparison\eng\buildxl\validate.ps1" `
    -NoJournal -Case SolutionBuildPreservesProjectFrameworks
```

| State | Driver SHA-256 | Executed result |
| --- | --- | --- |
| Correct framework-default behavior | `8D15E08592842A41F36F6FC1A24C237501E0835CCA095F0E3976BE8714E64AB5` | One selected/executed/passed, exit 0. |
| Counterfactual: restore a global `net10.0` default | `7669B8951D3DB457C7F33883D087983817FE19DC00331CE2F0B048C70C4263AC` | One selected/executed/failed, exit 1, at the exact output assertion. |
| Correct behavior restored | `8D15E08592842A41F36F6FC1A24C237501E0835CCA095F0E3976BE8714E64AB5` | The same case passed again, exit 0. |

Validator SHA-256 in every state:
`6EECE745377E28B9AD42A44E82935BEF5BAD9CF7010C540D8F4D850A25085B72`.
Configuration SHA-256:
`2DE6E407C2F5FD90D8648C3F7CF4872D046280F864E43206A7D6F8B8CB00C04E`.
The complete green/red/green comparison was repeated after the F# host
environment change, with the same results and unchanged driver/validator hashes.
The later caller-state argument-recording correction changes the complete
validator hash, but an AST/text comparison confirms this framework case and
all reached helpers are byte-identical to the paired runs. The final complete
smoke suite also exercises that corrected command reporting.
All child builds succeeded and scheduled two native processes, including the
counterfactual. The failing assertion expected both `net462` and `net10.0`
from the first project's declared frameworks, but observed only `net10.0`;
this is **executed: detected**, not a compilation/setup failure or zero-work
success. Green/red/green results, counters, console logs, and the exact mutated
driver are retained in the session's `buildxl-framework-evidence` artifacts.

The YAML contract suite,
`python .github\scripts\test_buildxl_pipeline.py`, passed all 14 cases (exit 0).
Its collector cases execute the actual YAML PowerShell against complete,
partial/failure, absent, and cache-only trees, asserting exact retained paths,
bytes, and evidence markers. An isolated YAML snapshot changing only the native
command's project from `TestFx.slnx` back to the TRX project failed
`test_native_build_targets_full_solution_and_preserves_exit_code` at the
expected command assertion: 13 passed, one failed, exit 1. The unchanged real
YAML passed the same 14 tests again, exit 0. Source YAML and test hashes were
unchanged across that comparison. No hosted pipeline run or artifact
publication is claimed by these local checks.

The collector iteration had **15** passing cases, including
`test_collector_repeated_collection_does_not_nest_log_directories`.
It executes collection twice into the same staging tree. An isolated
counterfactual restoring `Copy-Item -Destination $destination` passed the
first collection but failed the second at the exact file-map assertion:
`logs/logs/...` and `Out/Logs/MSBuild/MSBuild/...` were incorrectly nested.
Both PowerShell processes exited 0 and reported evidence; this was an output
layout failure, not setup failure. The corrected destination-parent copy passed
all 15 retained cases again, exit 0. CI staging is also configuration- and
attempt-specific to avoid borrowing a previous retry's evidence.

The final suite has **16** passing cases (exit 0), adding
`test_buildxl_job_gate_includes_product_or_sample_changes_and_fails_open`.
It protects the exact product-or-sample gate and infrastructure/XML exclusions;
the old product-only condition would silently omit the newly included F#
sample on sample-only changes. All three isolated counterfactuals were rerun
against the final YAML/test bytes: product-only gate, TRX-only project, and
nested repeated-copy destination each produced 15 passes and one intended
assertion failure (exit 1), with no setup errors/skips. The final real suite
passed all 16 cases again. Final test SHA-256:
`1F7507CE678B4BBDDC895F26FF0617789AFF5F08A783BB23DB050EB093A65ADC`;
job YAML SHA-256:
`F15F508DA17829ADAE4D23B7461C0570C24D72CC558BA6E372C0D9DD24FEDC18`.

### 2026-11-09: review correction for caller diagnostics

Review identified one additional environment side effect of the existing
Arcade bootstrap: `eng/common/tools.ps1` initializes `MSBUILDDEBUGPATH` when
it is absent. The driver did not include that variable in its restoration
snapshot, so direct invocation in an existing PowerShell session leaked the
checkout-specific diagnostic destination to later, unrelated builds.

The fix adds `MSBUILDDEBUGPATH` to the existing snapshot and `finally`
restoration rather than changing the shared Arcade helper or build behavior.
`CallerStateRestored` now explicitly starts with that variable absent and
checks it alongside the other caller state. Its cleanup preserves the original
value or absence even when the assertion fails.

**Test-value evidence:** the same retained test ran before and after the
driver fix with `& .\eng\buildxl\validate.ps1 -NoJournal -Case CallerStateRestored`.
The pre-fix run selected/executed one case and exited 1 with
`Caller environment variable MSBUILDDEBUGPATH changed from absent to present.`;
the native build itself exited 0. The corrected run selected/executed/passed
the same case and exited 0. The retained validator SHA-256 was
`9547EC0865F6C949B5E4085CAD17ADB1E42D0CAD7F656801DEA0C6287DB17E65`
in both runs. Driver hashes were:

| State | Driver SHA-256 |
| --- | --- |
| Pre-fix, PR head `5c211fbaa7a9d5252248d6d35111bb925dea3712` | `3515FBC42FBFA2E1CC22F2DB7F6EE02AED6DF1D4079CB9C8FE83DCCD17440865` |
| Corrected snapshot | `5FC6D69EE37C4F29D0DFD1817AF1559ADC24335DA0915F2DC3E98584F68AB28B` |

Red/green reports are retained locally as
`artifacts/buildxl-experiment/msbuild-debug-path-red.json` and
`msbuild-debug-path-green.json`. The complete
`& .\eng\buildxl\validate.ps1 -NoJournal` run also exited 0 with seven
selected/executed/passed cases and no failures/skips; its report is
`artifacts/buildxl-validation/700e8ee574754224849d7a5b2f59f232/results.json`.
`& .\eng\buildxl\benchmark.ps1 -SelfTest` exited 0 with all six self-checks
passing. The original 18-sample performance table remains bound to its
original measured hashes; it was not rerun or relabeled as the new revision.

The review suggestion to disable or make the performance job non-blocking
would change this PR's intended default-on tracking policy, not correct a
demonstrated defect. The default and queue-time opt-out remain unchanged;
timing variance does not fail the job, while build/output/report errors remain
visible.

CI triage for the original head found one unrelated Windows Debug failure:
`AnalyzerWaitCancellation [net472]` in the unchanged
`AnalyzerCompatibilityTests.WaitForExit_OwnedChildCancellation_CompletesAndReleasesItsWait`
failed `Assert.IsFalse(waiting.IsCompleted)` in Azure build 1671415,
log 65. That test and its product paths were not changed by this PR, so no
unrelated test fix or weakened assertion is included.

### 2026-11-09: matched local performance and pipeline leg

The follow-up request is to measure the local performance difference and enable
a separate pipeline leg for ongoing observation. The workload remains the
three-project TRX graph, **Debug/net10.0**, with analyzers and binary logging
enabled. Both engines use eight workers, fresh processes, no compiler server,
the exact pinned SDK, and the same explicit restore followed by Build.

The measured boundary includes PowerShell/driver startup, restore, graph or
MSBuild initialization, compilation/cache lookup, and log writes. Tool and
package acquisition is primed outside the timer. These are output-cold builds
with a warm NuGet/OS cache, not clean-machine or cold-network measurements.
Every pair gets fresh, separate binary/intermediate directories and an empty
BuildXL action cache, without deleting another run's files.

At least three alternating engine pairs will measure:

- **Cold:** fresh outputs/intermediates and empty action cache.
- **Changed:** an untimed successful baseline build, then a controlled assembly
  metadata source change in a generated, task-owned file compiled only into MTP.
- **NoOp:** restore the baseline marker and build it outside the timer, then
  measure the identical command with no input changes.

The marker is injected with a temporary MSBuild import shared by both engines,
not by editing repository product sources. Each sample must produce the exact
expected marker, complete matching output inventory, and primary assembly
identities. BuildXL no-op samples must report actual process cache hits.
Record all elapsed samples, medians/ranges, order, cache counters, source hashes,
SDK/BuildXL/host versions, and exact commands. Compare the same successful
workload, not a warm BuildXL action cache against an output-cold MSBuild build.

The existing Azure pipeline will gain a separate Windows job, enabled by
default with a queue-time opt-out. It will retain JSON/CSV/binlogs and a job
summary. Stable JUnit **benchmark-case** names and measured sample durations
will provide Azure Test Analytics duration history; these are not product unit
test executions. No percentage threshold is introduced before a reliable
machine/image baseline exists. The new job does not supply shipping outputs,
use remote action caching, or change ordinary test selection.

### 2026-11-09: integration research

Source state: TestFx `19bfd517ba336e27bbeed4967fc5629e956ccc23`.

The [BuildXL MSBuild frontend documentation][msbuild] confirms that the resolver
uses MSBuild's static project graph and schedules a process per project instance.
It has only been tested on Windows. The [resolver schema][schema] provides
`msBuildRuntime: "DotNetCore"`, explicit MSBuild and `dotnet` search locations,
entry points, global properties, output directories, and per-project binlogs.
The [example][example] restores dependencies before invoking BuildXL.

The [installation page][installation] says external users should build BuildXL
from source; there are no GitHub release assets. However, the repository's
[public bootstrap pin][bootstrap] identifies
`Microsoft.BuildXL.win-x64` version `0.1.0-20261030.6` on its
`BuildXL.External` Azure Artifacts feed. Feed discovery succeeds without
credentials; the subsequent experiments established package availability and
SDK compatibility.

The installed system SDKs do not satisfy TestFx's pinned .NET 12 engineering
SDK: `dotnet --version` fails with the repository's SDK-not-found message.
Arcade's `InitializeDotNetCli` successfully bootstrapped
`12.0.100-alpha.1.26556.115` into this worktree. An initial runtime probe also
installed the graph builder's default .NET `10.0.14` runtime locally. Inspection
of the deployed version's [graph-builder launch code][graph-builder] then
confirmed that explicit MSBuild search locations select the SDK's own
`MSBuild.runtimeconfig.json`; the wrapper therefore does not require that extra
runtime installation for compilation.

The public bootstrap package downloaded successfully and `bxl.exe /help:Verbose`
exited 0. Its SHA-256 is
`460832AD3CB34CB9D6B7DF3B5CF6059E172045206C48E6D48B9A3A401B0C5802`.
The engine identifies its source as
`aab9f814e31aa8a05607bbc4f051e44eb6e2afc7`.

The ordinary-MSBuild baseline compiled the three-project TRX workload
successfully with analyzers enabled and isolated binaries/intermediates
(`artifacts/buildxl-baseline/bin` and `artifacts/obj/buildxl-baseline`).
The first native BuildXL attempt restored successfully but failed DScript
configuration type checking (exit 1): output declarations require `Path`,
not `Directory`. This is a setup failure, not regression-sensitivity evidence.
The configuration now uses the deployed schema's path-valued declarations.
The next attempt rejected the backslash-relative DScript root (exit 1).
The resolver now receives the absolute checkout directory from the wrapper,
avoiding DScript path-literal escaping.

The third attempt loaded the configuration but failed the change-journal
prerequisite (exit 1, `DX0906`). The workspace is on ReFS. No volume settings
were changed. BuildXL's [engine contract][engine-configuration] explicitly
supports running without a journal, with file-content-table and change-tracker
optimizations disabled. The opt-in `-NoJournal` profile disables journal
verification/scanning, the file content table, and hardlinks. It must still
hash inputs and enforce sandbox/file-access violations; none of those checks
are disabled.

The wrapper copies its DScript configuration into `artifacts/buildxl` before
launch. This also keeps BuildXL's configuration-relative default output/log
directories inside ignored artifacts rather than under `eng`.

The fourth attempt constructed the .NET 12 MSBuild graph but could not schedule
outputs outside the configuration directory's default mount (exit -1).
The native resolver [always declares a catch-all shared output at its root][pip-constructor].
An explicit readable/writable, **non-scrubbable** checkout mount is therefore
required, along with a read-only mount for the effective NuGet package cache.
The unused in-box DScript SDK resolver is disabled.

The fifth attempt exposed a multi-targeting issue (exit -1): setting the global
`TargetFramework` left referenced projects' outer and inner builds in the graph,
including unwanted frameworks, and the native resolver assigned colliding log
paths to the outer build and the selected inner build. The experiment now
restricts **`TargetFrameworks`**, letting MSBuild's graph protocol distinguish
outer and inner builds and preserve fixed-target analyzer/tool projects.
Restore and the ordinary baseline must use this same property.

The sixth attempt scheduled and ran six project instances; compilation emitted
the expected assemblies and satellite resources. The build correctly failed
(exit 1) because the SDK's opportunistic language-service project-data writer
tried to update a donor-index lock in the **shared Git directory outside this
worktree**. The sandbox was not weakened and that directory was not allowlisted.
For this opt-in experiment only, `EnableProjectDataOnBuild=false` avoids that
non-hermetic IDE-cache side effect. Compiler analyzers, API checks, localization,
and binary generation remain enabled. Language-service project-data publication
is not part of this backend's contract. The matched baseline must use the same
switch.

Compilation receives an explicit tracked environment rather than all caller
variables. SDK paths and the effective package cache are included; unrelated
shell variables and feed credentials are not propagated to build processes.

The seventh attempt succeeded: all **six** outer/inner MSBuild process nodes
executed for the three-project graph, with no sandbox violations (exit 0).
An identical repeat reloaded the graph, reported **6/6 process cache hits** and
zero process cache misses, and exited 0. This establishes local cache reuse,
not a comparative speedup over ordinary MSBuild.

The matched baseline and BuildXL each produced **67 files**. Of these, **61
were byte-identical**. The six remaining files are the three primary assemblies
and their dependency copies; all three assembly identities match. Embedded-PDB
inspection confirms that generated-source document paths differ between the
isolated `buildxl-baseline` and `buildxl` intermediate directories. Binary
identity must not be claimed for these assemblies.

The smoke harness initially failed all six cases because a single PowerShell
switch string was splatted as characters. After making the argument list a
typed string array, four cases passed. The two remaining fixture checks exposed
an authoring error: bare MSBuild projects without the target protocol use their
default target, which was the first, empty `Restore` target. Giving those
fixtures explicit `DefaultTargets="Build"` made both focused checks pass.
These were harness/setup failures, not red-phase product evidence.

A final direct-invocation probe then found a real wrapper defect: PowerShell
converts an untyped null passed to `Environment.SetEnvironmentVariable` into an
empty string, changing previously absent caller variables into present-empty
values. The added `CallerStateRestored` regression executed a successful native
build and then failed specifically on the changed presence of
`DOTNET_INSTALL_DIR`. The fix passes `[NullString]::Value` for absent values.
The same retained case also checks the caller's working directory, tracked
environment values, and an existing cached-SDK sentinel.
After correcting environment absence, that same case exposed the second half
of restoration: `Get-Variable` returns a live `PSVariable`, whose value becomes
null when `Remove-Variable` runs. The wrapper now snapshots the **value** before
temporarily replacing the SDK cache. Both failures occurred after successful
native builds and are behavioral regression evidence, not setup failures.

## Alternatives and decision

| Approach | Decision |
| --- | --- |
| Keep only Arcade/MSBuild | Remains the default and shipping authority. |
| Cache the whole Arcade build as one process | Rejected: does not test BuildXL's project scheduling or dependency graph. |
| Translate projects into DScript compiler actions | Not attempted: duplicates framework, analyzer, resource, and package policy. |
| Use the native MSBuild resolver after restore | Selected for the bounded experiment; preserves existing project semantics and exposes real compatibility limits. |

No speedup or cache-correctness claim is established by configuration alone.
Successful equivalent outputs and actual BuildXL execution/cache statistics are
required before drawing conclusions.

## Validation and demonstration

| Requirement / risk | Executable evidence | Surface / gap |
| --- | --- | --- |
| Native resolver builds real projects | `NativeBuildProducesClosure`: six process nodes and the three expected assembly identities. | BuildXL console/log transcript; no TestFx UI/layout changes. |
| Existing build remains independent | Ordinary MSBuild builds the same workload into separate outputs; compare inventories and assembly identities. | 67 files in each layout; no full-binary-identity claim. |
| Cache reuse is real | `UnchangedBuildUsesCache`: six cache hits, zero misses. | Counters, not an inferred speedup. |
| Cache is not just leaving old files on disk | `MissingOutputRestoredFromCache`: delete the generated reporter DLL, rebuild, and require its exact SHA-256 with six cache hits. | No source or shared-cache deletion. |
| Changed inputs invalidate the cache | `ChangedInputInvalidatesCache`: change a real task-read input from `alpha` to `bravo`, preserve size and timestamp, require one cache miss and the new exact output. | Relevant to the full-hashing ReFS profile. |
| Failures remain failures | `InvalidProjectRejected` and `BuildFailurePropagates`: reject an absent project and execute the `BUILDXLTEST001` failing target. | The intentional child failure must remain exit 1. |
| Direct invocation preserves the caller | `CallerStateRestored`: start in `docs`, arrange absent variables and existing sentinels, run the real build, and require the exact original environment/SDK-cache state and directory. | Includes the observed null-to-empty restoration regression. |

Baseline and bootstrap logs are in ignored, task-owned artifact storage under
`artifacts/buildxl-experiment` and `artifacts/buildxl-tools`. Native BuildXL
compilation and local cache reuse have succeeded.

### Initial experiment executed results

The initial verified source state is the base commit above plus the three files
identified below. Documentation changes do not change these executable hashes.
Host: Windows x64, ReFS, PowerShell `7.6.9` on .NET `10.0.14`; build SDK
`12.0.100-alpha.1.26556.115`; BuildXL `0.1.0-20261030.6`.

| Executable input | SHA-256 |
| --- | --- |
| `eng/buildxl.ps1` | `DE5A35970534400B391A70E8862FDEEAF3EACA74961BEF2F6A48477AC109BBE2` |
| `eng/buildxl/config.dsc` | `88BDAB189306BDCBD5A55532351122421B45B47B6EB6635888942CAE4A4570E8` |
| `eng/buildxl/validate.ps1` | `404FDBC410E270088261179044A65428D4FD27CB33CF1BB93CE17E4E928E19E9` |

| Executed command | Result |
| --- | --- |
| `& .\eng\buildxl.ps1 -NoJournal` | Exit 0; final run: six process nodes, six cache hits, zero misses. |
| `& .\eng\buildxl\validate.ps1 -NoJournal` | Exit 0; seven selected/executed/passed cases, no failures or skips. |
| `& .\eng\buildxl\validate.ps1 -NoJournal -Case CallerStateRestored` | Exit 0 after the fixes; the same assertions previously failed after successful native builds. |
| `& .\eng\buildxl\validate.ps1 -NoJournal -Case BuildFailurePropagates` | Exit 0; the intentional native MSBuild/BuildXL failure remains child exit 1. |

The equivalent ordinary-MSBuild baseline was bootstrapped through
`eng/common/tools.ps1`, then executed with these arguments (exit 0):

```powershell
. .\eng\common\tools.ps1
$sdk = InitializeDotNetCli -install:$true -createSdkLocationFile:$false
$bin = Join-Path $PWD 'artifacts\buildxl-baseline\bin\'
$obj = Join-Path $PWD 'artifacts\obj\buildxl-baseline\'
& (Join-Path $sdk 'dotnet.exe') msbuild `
    .\src\MTP\Microsoft.Testing.Extensions.TrxReport\Microsoft.Testing.Extensions.TrxReport.csproj `
    /restore /t:Build /p:TargetFrameworks=net10.0 /p:Configuration=Debug `
    /p:EnableProjectDataOnBuild=false /p:UseSharedCompilation=false `
    "/p:ArtifactsBinDir=$bin" "/p:ArtifactsObjDir=$obj" /nr:false /nologo /v:minimal `
    "/bl:$PWD\artifacts\buildxl-experiment\baseline-no-shared-compiler.binlog"
```

Final output comparison: identical 67-file inventories, matching primary
assembly identities, and 61 byte-identical files; the six assembly copies
identified above are not byte-identical. The recorded result is
`artifacts/buildxl-experiment/final-output-comparison.json`. No comparative
wall-time benchmark was performed.

The complete final smoke report is
`artifacts/buildxl-validation/a3ab05026d4f4420b2f8e572395eb694/results.json`;
it records the seven exact case names, command exits, and executable hashes.
The directories and logs are local evidence, **not published artifacts or CI
results**. The commands and concise observed results are preserved here so
another checkout can reproduce them without those local files.

### Test-value evidence

| Contract / retained test | Counterfactual / pre-fix state | Without correct behavior | Correct implementation |
| --- | --- | --- | --- |
| Failure aggregation / `BuildFailurePropagates` | An isolated script copy returns zero after the real engine exits 1. | **Executed: detected.** One selected/executed case fails `Expected <1>, got <0>.`; validator exit 1. | Same final validator: one selected/executed/passed case, exit 0; real failing child remains exit 1. |
| Caller state / `CallerStateRestored` | Pre-fix environment restoration converts absence to empty; then a live `PSVariable` loses the saved SDK value. | **Executed: detected.** Native builds exit 0, but the outer case fails on variable presence, then the SDK sentinel. Each run selects/executes one case and exits 1. | One focused case and the complete seven-case suite pass after both fixes; all original assertions remain. |
| Cache data and output recovery / `ChangedInputInvalidatesCache`, `UnchangedBuildUsesCache`, `MissingOutputRestoredFromCache` | Controlled input-content change with the original timestamp, and deletion of one generated DLL. | Wrong stale/missing outcomes are rejected by exact output, hash, and counter assertions. No modified BuildXL cache implementation was run. | **Executed correctness probes:** new input gives one cache miss and `bravo`; unchanged/recovery builds give six hits, and recovery restores the exact DLL hash. |

The exit-code counterfactual uses the same final validator hash above. Its
script-copy hash is
`3B1245E1A7246EAD0AB8A33FF565FDC9A607C5C8A65C42C3E21E6A882EC444B6`.
The support patch points the external driver copy at the unchanged tooling and
configuration, and redirects binary/intermediate/cache outputs into separate
`buildxl-counterfactual` roots. Product sources and the original driver are
unchanged. The red/green report directories are
`artifacts/buildxl-validation/ad0386f7bc0b4d2e95fc63098d6637a3` and
`artifacts/buildxl-validation/eec1da192d8c48a8ac8f53c3a27ab8f2`.

Caller-state red reports are retained as
`artifacts/buildxl-experiment/caller-state-red.json` and
`caller-sdk-cache-red.json`. The pre-fix driver hashes are, respectively,
`28C1599F9037FE62B2E142EAA97ED0D5D163992FD7C1B3DC3612B0348D57A4D8` and
`21C0300D95EC7EE00CADA4794D4DFB7517E738741B87D81C365E4BA0CF265E2A`.
The validator's cleanup snapshot was hardened along with the second fix; the
tested assertions and selection did not change.

Parallel-safety scope is a standalone, sequential PowerShell smoke runner, not
a changed MSTest assembly. Fixtures/evidence use a unique run directory;
build outputs are shared only within the explicitly non-concurrent checkout
contract. Caller state is restored in `finally`, child processes are joined,
and no worktree build processes remain. There are no TestFx UI/layout changes;
the real BuildXL console transcripts are the demonstration.

**Cleanup limitation:** Windows denied deletion of two SDK-installer temporary
download archives. No permissions were changed or shared processes terminated.
Their exact paths and sizes are recorded in the local
`artifacts/buildxl-experiment/cleanup.json`; the installed SDK, tool deployment,
cache, and evidence are intentionally retained for repeat experiments.

## Public feed migration (December 2026)

The former `mseng/PipelineTools` public `BuildXL.External` feed now returns
`TF1600012` because the feed is disabled. BuildXL's
[public bootstrap at revision b1a8c9f5c98d8a8938ac942615bea5bd63506984](https://github.com/microsoft/BuildXL/blob/b1a8c9f5c98d8a8938ac942615bea5bd63506984/Shared/Scripts/BuildXLLkgVersionPublic.cmd)
uses `https://pkgs.dev.azure.com/artifacts-public/PublicTools/_packaging/BuildXL.External/nuget/v3/index.json`.
That feed still contains our pinned `Microsoft.BuildXL.win-x64`
`0.1.0-20261030.6`. Change only the feed URL: retain the version and SHA-256
verification, and keep the BuildXL CI legs blocking. Disabling CI is
unnecessary. The nuget.org package page returns HTTP 404.

The same upstream bootstrap now pins `0.1.0-20261208.5`, which the new feed
also hosts. Upgrading to it was considered and deferred: the outage was caused
by the feed location, not the engine, and an engine upgrade would change the
executed tool, its SHA-256 pin, and every Cache@2 restore key while the BuildXL
legs block every open PR. Upgrade separately, with its own local and CI
validation, when a newer engine is needed.

On Windows, the actual bootstrap command below downloaded, verified, extracted,
and prepared the pinned package successfully (exit 0), including project restore
with the repository-pinned SDK:

```powershell
pwsh -NoLogo -NoProfile -File .\eng\buildxl.ps1 -Project src\MTP\Microsoft.Testing.Platform\Microsoft.Testing.Platform.csproj -TargetFramework net10.0 -PrepareOnly -OutputId feed-validation -NoJournal
```

This proves the replacement-feed bootstrap, not full-solution CI. No product
behavior or package version changed.

## Open questions

- The default journal-enabled NTFS profile has not been exercised on this ReFS
  worktree; the full-hashing profile is the local proof.
- The native resolver's catch-all output declaration and SDK project-data
  side effect need reconsideration before wider adoption.
- Full-solution, other project/framework combinations, packaging, product tests,
  cancellation, cross-machine reuse, and remote/distributed caching are outside
  this initial proof. The independent CI benchmark passed for the original PR
  head; live UI checks, later revisions, downstream rollout, and
  servicing/backport decisions remain unverified. Arcade remains responsible
  for shipping and release validation.

[msbuild]: https://github.com/microsoft/BuildXL/blob/7c7fa36383a4a4ccc8e3cba45a4c7f486e2856e5/Documentation/Wiki/Frontends/MSBuild/Main.md
[schema]: https://github.com/microsoft/BuildXL/blob/7c7fa36383a4a4ccc8e3cba45a4c7f486e2856e5/Public/Sdk/Public/Prelude/Prelude.Configuration.Resolvers.dsc
[example]: https://github.com/microsoft/BuildXL/blob/7c7fa36383a4a4ccc8e3cba45a4c7f486e2856e5/Examples/MsBuildHelloWorld/HelloWorldCS/README.md
[installation]: https://github.com/microsoft/BuildXL/blob/7c7fa36383a4a4ccc8e3cba45a4c7f486e2856e5/Documentation/Wiki/Installation.md
[bootstrap]: https://github.com/microsoft/BuildXL/blob/7c7fa36383a4a4ccc8e3cba45a4c7f486e2856e5/Shared/Scripts/BuildXLLkgVersionPublic.cmd
[graph-builder]: https://github.com/microsoft/BuildXL/blob/aab9f814e31aa8a05607bbc4f051e44eb6e2afc7/Public/Src/FrontEnd/MsBuild/MsBuildWorkspaceResolver.cs
[engine-configuration]: https://github.com/microsoft/BuildXL/blob/aab9f814e31aa8a05607bbc4f051e44eb6e2afc7/Public/Src/Utilities/Configuration/IEngineConfiguration.cs
[pip-constructor]: https://github.com/microsoft/BuildXL/blob/aab9f814e31aa8a05607bbc4f051e44eb6e2afc7/Public/Src/FrontEnd/MsBuild/PipConstructor.cs
