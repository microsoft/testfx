# Acceptance tests on Helix

## Problem and contract

The public Windows and Linux Release builds each produce both acceptance hosts
(`MSTest.Acceptance.IntegrationTests` and
`Microsoft.Testing.Platform.Acceptance.IntegrationTests`) and their NuGet feeds
once. Before this change, four Azure Pipelines agents each downloaded the
Windows output, restored the toolset and projects, and ran a class-preserving
MSTest partition, and a coverage job merged their coverage with the build leg's;
Linux ran both assemblies in its Release leg. The goal is to move remote
execution to Helix, not to change how acceptance tests are authored or how
generated applications choose packages.

By default (`RunAcceptanceTestsOnHelix`, see [Default rollout](#default-rollout)),
each Release leg queues the complete suites of both hosts to a public Helix
queue: `Windows.Amd64.VS2026.Open` with 10 MSTest and 6 MTP work items, and
`Ubuntu.2204.Amd64.Open` with 8 and 6. Each work item runs one class-preserving
`--partition` of one assembly. The producing job owns the SDK and package
versions; work items use the same build's runnable output and `global.json` SDK,
with no checkout, project restore, or build of the outer host on the worker. The
generated inner applications still restore/build against the staged package
feeds. Each worker uses its own writable directory and receives a Git root from
the producer (the root finder and Source Link need a valid Git root).

A work item fails when the host exits nonzero (it runs with
`--minimum-expected-tests 1`) or when its outer TRX is missing or has no
executed result; sibling work items run independently, and nothing falls back
inside a work item. Arcade's work-item timeout is 45 minutes
(`eng/helix/acceptance.proj`). The worker does not check expected test
identities; identity and outcome parity with the former Azure shards was
established by comparing TRX results across builds (below). Tests tagged
`NotSupportedOnHelix` are excluded on Helix and run on the Windows and Linux
Release agents instead. The Arcade monitor reads TRX from Helix, publishes it
from a separate Azure Pipelines job and fails the build on any failed test or
work item; public workers do not receive an Azure Pipelines token.

The sections up to and including the smoke-pilot validation below are
historical: they describe the opt-in pilot of commits `33a35f302` to
`3a4d358c4`, which sent one smoke test per host to Windows with a PowerShell
worker (`run-acceptance-pilot.ps1`, staged by `stage-acceptance-pilot.ps1`)
that also rejected a TRX without the exact expected passing test. Commit
`a81ac556a` replaced it with the Python full-suite worker, now
`eng/helix/run-acceptance.py`.

## Research and decision

- [SDK](https://github.com/dotnet/sdk/blob/main/test/HelixTasks/CreateHelixTestWorkItems.cs)
  supplies its own scheduler, including a class-preserving option, and runs
  build-as-test scenarios on Helix. Helix does not discover or balance test
  methods automatically.
- [Runtime's host tests](https://github.com/dotnet/runtime/blob/main/src/installer/tests/helixpublish.proj)
  run prebuilt test hosts, use correlation payloads for common inputs and
  produce TRX. This is the closest starting point for TestFx; our generated
  applications also need the pinned SDK and local package feeds.
- [Roslyn](https://github.com/dotnet/roslyn/blob/main/src/Tools/RunHelix/HelixTestRunner.cs)
  schedules tests using duration history and deduplicates common files. That is
  a useful second step if per-assembly items leave a long tail, not a
  prerequisite for the transport pilot.
- Keeping the current shards has known coverage and diagnostics but repeats
  project/toolset setup on every agent. Moving the existing `--partition` jobs
  verbatim to Helix would still require project restore and fixed-count
  partitioning. The pilot instead used explicit Arcade `HelixWorkItem` entries
  with one shared payload. No new scheduler or product API is needed. (The
  default design later reintroduced `--partition`, one assembly per work item;
  see [VS2026 queue results](#vs2026-queue-results-and-work-item-design).)
- [First public run](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1733771):
  [Helix](https://helix.dot.net/api/jobs/f2f538f0-65c5-4e91-b421-72b44cf680df/details)
  admitted both work items. Both exited 1 in setup because `git` was not on
  their PATH. Initialize an empty repository on the producer instead of copying
  the real checkout's metadata, bundling Git, or relying on a different worker
  image. Arcade archives files but not empty directories; the worker recreates
  the empty Git object/ref directories before invoking the host.
- Follow the [SDK PR pipeline](https://github.com/dotnet/sdk/blob/main/.vsts-pr.yml)
  by separating queueing from monitoring. Use the existing Arcade monitor
  rather than writing another Helix poller/result uploader or enabling legacy
  worker-side publication. Unlike the SDK's always-on monitor, the pilot
  started the monitor only after the Windows Release step reported a
  successful submission; see [Default rollout](#default-rollout) for the
  current monitor job. The monitor owns failure propagation and attempts cancellation;
  job cancellation and retries on the anonymous queue still require live proof.

## Historical smoke-pilot validation

This evidence covers the pilot worker of commits `33a35f302` to `3a4d358c4`
only; it does not validate the current worker, which does not check test
identities.

On base `3429846effb59627296fcdfefd3a32a5013b09b1` with the pilot patch
(executable-file manifest SHA-256
`A972F8BB89CF283D5A0E9FBC15AAFD0B201BDF87B287A272AA2BDEA2C62494E8`):

- `.\build.cmd -pack -c Release -bl` exited 0 with SDK
  `12.0.100-alpha.1.26609.104`. `.\eng\helix\stage-acceptance-pilot.ps1 -Destination <staging-root>`
  staged 1.38 GB uncompressed; that is not the uploaded size. Arcade evaluation
  returned two work items and one shared payload, with wait, failure propagation,
  and cancellation enabled and the legacy Azure Pipelines reporter disabled.
  The payload preflight rejected missing inputs before submission.
- Local Windows worker simulation: mapped `HELIX_CORRELATION_PAYLOAD\acceptance`
  to the staged `repo` directory, set fresh `HELIX_WORKITEM_ROOT` and
  `HELIX_WORKITEM_UPLOAD_ROOT` per item, and ran
  `powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File <staged-worker-script> -Project <assembly-name>`.
  Both Release `net12.0` x64 hosts exited 0. Each produced one passing TRX
  result with no skips: `AnalyzersShouldBeEnabledWhenUsingTestFrameworkPackage`
  and `ProgramStatus_HelpDoesNotStartATestRunRecord`. The generated `net11.0`
  restores recorded the hashes of the staged `MSTest.TestFramework/5.0.0-dev`
  and `Microsoft.Testing.Platform/3.0.0-dev` packages.
- A first worker layout omitted `Directory.Packages.props`; both tests failed
  initialization. With the props present, a dummy `.git` file caused the child
  SDK's Source Link targets to fail. The final layout includes the props and
  initializes Git. Both setup failures propagated exit 2 with a failing TRX.
- For the TRX identity check, a fresh local worker intentionally selected
  `ProgramStatus_JsonDiscoveryRemainsAStandaloneJsonDocument` without changing
  the expected name. The host ran and passed that one test, but the worker
  rejected its TRX. This was local evidence only; the first remote result is
  recorded above.

After the first public run, `.\build.cmd -pack -c Release -bl` exited 0.
The worker comparison restricted `PATH` to Windows system directories and
round-tripped Git metadata through a files-only ZIP as Arcade does. With the
worker script from `33a35f30266c548514ca907f0dbae474493129ab`, each invocation
exited 1 at `git init` with no TRX. With the revised script, both exited 0
and wrote one TRX with exactly the expected passing smoke test. Both generated
consumers' assets recorded the SHA-512 of the corresponding staged package.
This reproduces the launcher failure, not a failing product test.

The pinned monitor restored locally. Pipeline YAML checks verified the
Release-only queue output dependency. Arcade evaluation with
`EnableHelixJobMonitor=true` verified queue-only submission, the distinct
test-run name and no legacy worker-side publisher.

[Second public run](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1733938):
[both Helix work items](https://helix.dot.net/api/jobs/0d346474-c46a-4cfd-a53d-1d775cc7a460/details)
exited 0 and uploaded exactly one expected passing TRX result each. The Azure
Pipelines monitor failed before launch: its restore step runs
`./eng/common/dotnet.sh tool restore`, but TestFx checked out the script as
`100644`. The fix restores the pinned Arcade revision's `100755` mode without
changing the mirrored script's contents or forking the template.

On Linux x64, Git archives of `1d91ae99b0e91280a0d7f41c2426a30e9f63f761`
and the same source with only the executable bit restored contained
byte-identical scripts. `./eng/common/dotnet.sh tool restore` reproduced exit
126 before the fix and exited 0 after it, using SDK
`12.0.100-alpha.1.26609.104` to restore monitor `12.0.0-beta.26615.5`.
`./eng/common/dotnet.sh tool run dotnet-helix-job-monitor -- --help` reached
the tool and printed its option help (exit 2). Live job discovery, result
publishing, failure handling, and cancellation are separate from this check.

## Rollout gate

### Full-suite performance experiment

[The smoke run](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1734142)
proved submission, remote execution and publication of both TRXs by the monitor.
Expand the draft to the two regular Windows and Linux acceptance assemblies,
using the same Release `FastAcceptanceTest` binaries and packages as each
platform's baseline. Keep macOS and the dedicated interactive Windows App Model
leg out of this comparison. Keep the Azure Pipelines runs and coverage unchanged.

Windows uses the same class-preserving partition count as the manual Windows
shards; Linux keeps the assemblies unpartitioned, as in its existing Release
leg. Ship the producer's SDK, including its installed workloads, and preserve
Unix executable modes in a tar payload. Each worker extracts into a private
root, runs both assemblies even if one fails, and uploads separate TRXs.
Keep the monitor outside the workers; do not send pipeline credentials.

Compare results by platform and assembly, including skipped outcomes, before
interpreting timings. Report staging, upload/submission, queue delay, worker
execution and publication separately. Both producers queue after the existing
test steps; do not include that intentional delay in a projected Helix-only
critical path. Also report Windows shard agent time and coverage cost
separately: the Helix trial does not collect coverage. The monitor can wait for
unrelated Azure jobs after publishing results, so its job duration is not Helix
execution time. Differences in preinstalled tools (such as Node.js or Wasmtime),
skips, coverage or Linux module concurrency must be reported before comparing
wall times; this is not yet a replacement performance claim.

Pinned Arcade evaluation asserted the exact worker commands for Windows
partitions `1/4`–`4/4` and the unpartitioned Linux item. An isolated Linux
worker check used a tarred executable fixture: both commands ran with `2/4`;
two executed TRXs yielded exit 0, and a missing first TRX yielded exit 1
even though both commands exited 0 and the second TRX was present. This
checks the launcher and failure signal, not the live suite or its timings.

### First full-suite results

[Build 1736066](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1736066)
ran head `a81ac556a7ee2321a747f82b56e49b5af1bd2cf4`. Helix jobs:
Windows `1f08f354-372e-4445-9379-e43427a1aff2` on `Windows.11.Amd64.Client.Open`
and Linux `9dcca8d4-94af-4444-b401-00dcc5945b0c` on `Ubuntu.2204.Amd64.Open`.
Times come from step logs, worker consoles and TRX timestamps.

| Windows partition | Azure test step | Helix MSTest + MTP | Helix work item | Same totals |
| --- | ---: | ---: | ---: | --- |
| 1/4 | 16m 27s | 1787s + 643s | 43m 3s | 330 + 128 |
| 2/4 | 25m 28s | 1803s + 1514s | 1h 0m | 437 + 464 |
| 3/4 | 19m 19s | 1769s + 1049s | 57m 46s | 308 + 298 |
| 4/4 | 13m 47s | 1435s + 601s | ~35m (passed) | 272 + 129 |

Each Windows shard job also downloaded the payload (16–28s) and restored the
toolset and projects (1m 46s–2m 13s); Azure shard jobs took 19m 20s–30m 47s.
The Helix producer staged 1.61 GB in 13s and uploaded/submitted in 41s; each
worker unpacked in 39–65s and started within minutes. Helix Windows execution
was about 2–2.5 times slower: its MSTest reported 2 parallel workers, against 4
on the Azure agents. Azure shards also collect coverage and diagnostics, which
Helix did not, so the gap is not caused by those extras.

Linux executed the same 1,048 MSTest results (762 passed, 286 not executed)
and 752 MTP results as the Release leg. On Helix the assemblies ran
sequentially: MSTest 36m 45s and MTP 26m 56s. In the Release leg they ran
concurrently with the unit tests within one 41m 36s Test step (about 37–41m
and 33m respectively). The producer staged 2.39 GB in 18s and uploaded/submitted
in 49s. After the tests finished, the Linux item uploaded 44 kernel core files
(9.03 GB) from intentionally crashing child processes and was then restarted by
Helix, so no worker-level completion time exists for this run.

Helix-only failures were environmental, not test-identity gaps:

- The Windows client image has no Visual Studio, `vswhere` or MSVC linker, so
  native AOT publishing and .NET Framework MSBuild tests failed (8 cases).
- The staged Git root had no `origin`, so Arcade could not derive
  `PackageProjectUrl` and three `PackageMetadataGuardTests` failed on both OSes.
- `TestDataSourceFromAppConfig` could not open its data source on the client
  image.
- Helix Windows has Node.js, so seven `BrowserWasmExecutionTests` ran there;
  Azure shards skip them because Node.js is unavailable. On Helix, publish
  succeeded without producing the expected `AppBundle`, which is a pre-existing
  test/product gap exposed rather than caused by Helix.

The follow-up uses `Windows.Amd64.VS2026.Open`, as SDK does for tests needing
Visual Studio, adds the `origin` remote to the staged Git root and disables
kernel core files for Linux workers. Managed crash/hang dumps use `createdump`
and are unaffected. On the measured client queue, Helix lowers Azure agent
usage but does not shorten Windows wall time with four partitions; it would
need more partitions or larger machines.

### VS2026 queue results and work-item design

[Build 1736364](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1736364)
ran head `01232410ba88079af20e4614f1675c60acc2d749` on
`Windows.Amd64.VS2026.Open` (Helix job `b69c49ed-ef86-4c25-92ac-b48c98ea8856`),
which has 4 cores like the Azure agents. The four Helix work items took
20m 29s, 30m 42s, 33m 48s and 20m 51s; the matching Azure test steps took
16m 27s, 26m 5s, 22m 6s and 13m 13s. Only `TestDataSourceFromAppConfig` and
`RunUsingTestTargetWithNetfxMSBuild` still failed. Linux (job
`f22582b0-f8e7-40d5-90f4-a84ad20b200f`) passed in 68m on a 2-core worker,
with no kernel core files.

The TRXs of both builds were reconciled by assembly, class and test name. The
Windows partitions contain 1,347 MSTest and 1,019 MTP results, matching the
Azure shards; no test or class appeared in more than one partition. The few
duplicates inside one partition are data rows sharing a display name, mostly
`MSBuildTests_Test`. Linux has the same 1,048 MSTest and 752 MTP results as the
Release leg.

Four Helix work items were a like-for-like copy of the Azure shards, not the
intended Helix design. Helix distributes work items; it does not split one
assembly, so the two large assemblies still need partitioning. Each work item
now runs one class-preserving partition of one assembly, sized independently
of the Azure shards. From the measured totals (Windows MSTest 3,296s and MTP
1,900s on 4 cores; Linux 2,318s and 1,567s on 2 cores), Windows uses 10 MSTest
and 6 MTP work items and Linux 8 and 6, for about 5 minutes of tests each.

[Build 1738295](https://dev.azure.com/dnceng-public/public/_build/results?buildId=1738295)
ran this design at head `62e4d5cc3047ca4ab54efb6eaabf88542f0e9f4e`.

| | Windows (job `825b000d-afea-4c2a-9f6a-a879595c04e7`) | Linux (job `9e4c7536-5b16-4069-8255-f98b492de061`) |
| --- | --- | --- |
| Work items | 16, exit 0 except 2 | 14, all exit 0 |
| Submitted | 14:24:26 | 14:41:06 |
| First start - last finish | 14:24:26 - 14:47:16 | 14:56:20 - 15:11:49 |
| Per item test time | 172-587s | 139-538s |
| Azure baseline | Release ended 14:26:13; shards' test steps 14:31:29 - 15:04:46 | Test step (with unit tests) 13:51:51 - 14:34:49 |

All Windows acceptance tests finished 17.5 minutes before the last Azure shard
test step, about 23 minutes after submission. One Azure shard waited 5.5
minutes for its agent setup. Linux work items waited 15 minutes in the Ubuntu
queue and then ran in 15.5 minutes; this queue wait is outside the repository's
control and must be sampled across more runs. Results matched by identity: no
test appeared in more than one work item. Windows had 1,347 MSTest and 1,021 MTP
results; Linux had 1,048 and 754 (the merge ref picked up two new MTP rows since
build 1736364). Only `TestDataSourceFromAppConfig` and
`RunUsingTestTargetWithNetfxMSBuild` still fail on Helix Windows.

## Default rollout

Helix is now the default for the public pipeline. `RunAcceptanceTestsOnHelix`
(default true) replaces `EnableAcceptanceHelixPilot` and
`WindowsAcceptanceShardCount`; the `WindowsAcceptance` shard jobs, their payload
artifact and the separate `WindowsCoverage` job are removed. Each Release leg
queues its work items immediately after build and pack, so Helix runs the
acceptance tests while the agent runs `NonAcceptanceTests.slnf` (Windows) or
`NonWindowsNonAcceptanceTests.slnf` (Linux), both generated by
`eng/write-non-acceptance-slnf.ps1` so new test projects are included
automatically. Previously the Helix step ran after the agent's tests, which
serialized them and let an unrelated unit-test failure suppress acceptance.
The Monitor Helix Jobs job runs alongside the build jobs, as in dotnet/sdk and
dotnet/runtime: it waits for every job in the stage and every submitted work
item, cancels in-flight Helix jobs when the run is canceled, allows runs that
submit no Helix work, and fails the build on any failed test or work item (and
when any other job in the stage fails or is canceled). Each work item uploads
its TRX, a results zip (including any hang dump) and, when generated assets
were built, a binlogs zip. Setting the parameter to false restores
in-agent acceptance runs (no sharding) on both legs. macOS PR-excluded runs,
the Windows App Model job and the official pipeline are unchanged.

Fork PRs run the acceptance tests on the Release agents instead of Helix. Fork
jobs never receive `System.AccessToken`, so `$(System.AccessToken)` stays an
unexpanded literal and the monitor's Azure DevOps calls are rejected: build
1742039 (fork PR #13077) crashed with a `TerminalError` on its first request,
and even a monitor that started could not read or create test runs
(dotnet/arcade#17889). The pipeline therefore derives `_RunAcceptanceTestsOnHelix`
from the parameter and `System.PullRequest.IsFork`, which also omits the Monitor
Helix Jobs job for forks. Same-repository PRs, CI and scheduled builds still use
Helix on the anonymous public queues; the submit step strips the Azure
Pipelines token. The step no longer checks
`System.TeamProject`: this file only runs in the public project, and a silent
skip there would drop acceptance coverage unnoticed.

The two remaining Helix-only failures were environmental:

- `RunUsingTestTargetWithNetfxMSBuild` runs Visual Studio's MSBuild, whose SDK
  resolver searched `PATH` for a machine-wide .NET SDK. Azure agents have one;
  Helix only has the staged repository SDK. The test now sets
  `DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR` to the repository `.dotnet` for restore
  and build. Locally (VS 18.14) that fixed a run with every dotnet entry
  removed from `PATH`, but on the Helix VS2026 queue (MSBuild 18.12.2) build
  1739161 still reported "No .NET SDKs were found". The root cause on that
  image is not isolated, so the test is also tagged
  `NotSupportedOnHelix` and runs on the agent (below).
- `TestDataSourceFromAppConfig` needs the `Microsoft.ACE.OLEDB.12.0` provider,
  which the Azure Pipelines Windows image installs and the Helix image does not
  ("provider is not registered on the local machine"). It is tagged
  `NotSupportedOnHelix`; Helix work items exclude that category and the
  Windows and Linux Release agents run it from both acceptance projects
  (`Test acceptance cases not supported on Helix`) with the normal reporters,
  so these tests are relocated, not skipped.

Build 1739161 (first default run) also exposed false failures: the monitor
recursively scans each work item's upload directory, and the MTP TRX reporter
copies child-run TRX files there as `*.trx.txt` attachments. Intentionally
failing child tests (for example `DurationTests.OverBudgetFail`) were therefore
published as real failures. The worker now writes results outside the upload
directory, copies only the outer TRX into it, and zips the remaining result
files into `<project>-<partition>-results.zip` for diagnostics.

Build 1739441 then passed, but the monitor recognized 34 result files for 16
Windows work items. With the job monitor enabled, Arcade's Helix SDK appends a
post-command (`Microsoft.DotNet.Helix.Sdk.MonoQueue.targets`) that copies every
`*.trx` or JUnit-named file within five levels of the work item directory into
the upload root. That brought in the `results` copy of each outer TRX and, in
one item, two generated `rows.trx` child reports from test assets under
`repo/artifacts/bin`. The duplicate outer TRX did not change the published totals; the child reports
were published as extra results. The worker now deletes every such file under
`repo` and `results` after copying the outer TRX and zipping diagnostics.

Outcome parity with the Azure shards: the Windows Helix TRX files of build
1739441 had 2,371 rows (2,280 passed, 91 not executed). The `main` build
1738621 shards had 89 not-executed rows with the same reasons: application-model
gating, Unix-only, no `node` or `wasmtime`, and known skips. The two extra Helix
rows were the cross-volume rows of
`DotnetRun_CrossArchitectureApplicationPreservesLaunchProfileArguments`: they
are inconclusive unless the temporary directory and repository SDK are on
different volumes, which is true on the Azure Pipelines image but not on Helix.
That test is now also tagged `NotSupportedOnHelix`.

The same comparison on Linux (Helix job of build 1739570, 1,801 rows, 317 not
executed) found only OS-conditioned or package-layout reasons plus the
`wasmtime` cases, which `main`'s Linux agent also skips. No Linux test needs
the category today, but the Linux leg runs the same agent step so one can be
tagged later without pipeline changes.

[Acceptance tests not supported on Helix](../acceptance-tests-not-on-helix.md)
lists every tagged test, why it can't run on Helix, and the open questions for
the Helix team.

On build 1739161 both queue steps took about one minute, the Linux agent test
step dropped from about 41 to 6 minutes, and the Windows Release job took about
41 minutes. The monitor published 1,157 outer test methods per OS (Azure
DevOps groups data rows; OS-conditioned methods appear as not applicable).

Coverage: the Azure shards collected `.coverage` for the outer acceptance hosts
only. The generated coverage settings instrument `Microsoft.Testing.TestInfrastructure`
(sources excluded from the report) for MTP acceptance and, for MSTest
acceptance, the adapter assemblies that run the outer acceptance classes. The
product code exercised by acceptance tests runs in generated child processes,
which were never instrumented. Helix therefore does not collect coverage, and
the Windows Release leg merges and publishes its own coverage again. Collecting
outer-host coverage on Helix would need the monitor to download work-item
files and a merge job, for negligible product coverage. As on `main`, PR builds
using affected-test selection publish no coverage (subsets are partial);
scheduled, manual and fallback full runs do.

Open validation on the default pipeline: record the monitor-published test-run
totals against the TRX identities on a completed build, Linux queue-wait
variability across more runs, and cancellation of queued work items when the
build is cancelled. The TestFx CI owner owns these follow-ups and the
partition counts (`mstestPartitionCount`/`mtpPartitionCount` in
`eng/pipelines/steps/test-acceptance-helix.yml` and its callers), which should be
re-tuned from measured work-item durations. No servicing change is proposed.
