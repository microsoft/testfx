# Windows acceptance tests on Helix

## Problem and contract

The public Windows Release build produces both acceptance hosts and their
NuGet feeds once. Today four Azure Pipelines agents each download that output,
restore the toolset and projects, and run a class-preserving MSTest partition.
The coverage job merges their coverage with the build leg's. The goal is to
move remote execution to Helix, not to change how acceptance tests are authored
or how generated applications choose packages.

The opt-in pilot sends one existing packed-consumer smoke case from each
Release host (`MSTest.Acceptance.IntegrationTests` and
`Microsoft.Testing.Platform.Acceptance.IntegrationTests`) to a public Windows
x64 queue. The producing job owns the SDK and package versions; work items use
the same build's runnable output and `global.json` SDK, with no checkout,
project restore, or build of the outer host on the worker. The generated inner
applications still restore/build against the staged package feeds. Each worker
uses its own writable directory and initializes an empty Git repository (the
root finder and Source Link need a valid Git root). A missing or skipped
expected result or nonzero runner exit fails that work item; sibling work items
run independently. Arcade waits for completion and owns job cancellation.
Nothing falls back inside a work item. The normal pipeline and coverage remain
authoritative during the comparison. The pilot stores TRX in Helix rather than
forwarding an Azure Pipelines token to public workers for legacy ingestion.

## Research and decision

- [SDK](https://github.com/dotnet/sdk/blob/main/test/HelixTasks/CreateHelixTestWorkItems.cs)
  supplies its own scheduler, including a class-preserving option, and runs
  build-as-test scenarios on Helix. Helix does not discover or balance test
  methods automatically.
- [Runtime's host tests](https://github.com/dotnet/runtime/blob/main/src/installer/tests/helixpublish.proj)
  run prebuilt test hosts, use correlation payloads for common inputs and
  produce TRX. This is the closest starting point for TestFx; our generated
  applications also need the pinned SDK and local package feeds.
- [Roslyn](https://github.com/dotnet/roslyn/blob/main/src/Tools/RunTests/HelixTestRunner.cs)
  schedules tests using duration history and deduplicates common files. That is
  a useful second step if per-assembly items leave a long tail, not a
  prerequisite for the transport pilot.
- Keeping the current shards has known coverage and diagnostics but repeats
  project/toolset setup on every agent. Moving the existing `--partition` jobs
  verbatim to Helix would still require project restore and fixed-count
  partitioning. The pilot instead uses explicit Arcade `HelixWorkItem` entries
  with one shared payload. No new scheduler or product API is needed.

## Local validation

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
  rejected its TRX. No live Helix job was submitted; queue admission, image
  prerequisites, Azure Pipelines expansion and remote artifact upload are
  unverified.

## Rollout gate

The public PR pipeline temporarily enables the pilot only for same-repository
PRs from `dev/amauryleve/helix-acceptance-tests`. Remove this branch-specific
enablement before merging. For a manual public `dev/*` run, enable
`EnableWindowsAcceptanceHelixPilot`. Keep the existing shard count in both cases.
Local evaluation of the YAML conditions covered both GitHub source-branch
forms, other PRs, forks, internal and Debug jobs, skipped tests, failed producer
steps, XML-only changes, manual opt-in/default-off, and ordinary CI (13 cases).
Compare source/job identity, worker queue and exit status, both named TRX
results and console logs. Measure
payload bytes, queue delay, worker setup/run time, and total critical path
against the existing jobs before expanding.

Before removing manual shards, demonstrate complete test identity/outcome
parity (including intentional skips), Azure Pipelines result ingestion, coverage
collection and merge, failure/cancellation, and useful artifacts on failure.
Check workload and image-specific tests separately; the Windows App Model job,
official builds, and non-Windows jobs are outside the pilot. If class grouping
is needed for throughput, preserve class boundaries and use measured runtimes
to decide whether the existing partitioning is sufficient. Keep the existing
mechanism until these gates pass on main; the TestFx CI owner should own the
cutover and removal of the pilot flag. No servicing change is proposed.
