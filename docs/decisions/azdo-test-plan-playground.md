# Azure DevOps Test Plan selection and publishing: research and decisions

## Shipped implementation decision (2026-12-01)

The user requested implementation after the private prototype demonstrated
plan-point selection and write-back. The implementation is in the shipped
`Microsoft.Testing.Extensions.AzureDevOpsReport` source. It is an MTP extension
feature; MSTest running on MTP uses its full-name-to-test-UID mapping. Other
frameworks are supported only when their test-node UIDs equal the Azure DevOps
`AutomatedTestName` value.

The CLI contract is
`--publish-azdo-test-results --publish-azdo-test-plan <planId>
--publish-azdo-test-configuration <configurationId>`, with optional,
repeatable `--publish-azdo-test-suite <suiteId>`. Configuration is required
because a point is specific to a test case, suite, and configuration. Omitted
suites select all suites in the plan. The run name is generated from existing
pipeline/build context.

The filter and publisher share one resolved plan snapshot. Selection uses the
test case's automated status, storage matching the current test module, and
automated test name. The extension creates one plan-linked run per test module
with matching points, binds Azure DevOps' pre-created result rows to those
points, and publishes observed outcomes. Tests without a final result are
published as `NotExecuted`; data-driven rows sharing an automated test name
aggregate to the worst outcome and sum of durations. The standalone
`--publish-azdo-test-results` publisher and retry orchestrator are disabled in
plan mode to avoid a second unrelated run.

The feature fails closed for invalid IDs, missing configuration or credentials,
unknown suites, unsupported server-mode requests, zero matching points,
selection/API failures, and retry combined with plan mode. It adds internal
implementation types tracked in `InternalAPI.Unshipped.txt`, but no new public
.NET API. The earlier private playground proof exercised a separate prototype
and does not validate this shipping implementation.

The initial implementation commits through
`85966de962099b8ebbb11b46e92dedc99890f05d` follow merged feasibility PR
[#12678](https://github.com/microsoft/testfx/pull/12678).

### Validation and test-value evidence

Validation used the repository-pinned SDK
`12.0.100-alpha.1.26570.125` on Windows:

- `.\build.cmd -pack -c Release -bl` succeeded. The packed
  `Microsoft.Testing.Extensions.AzureDevOpsReport.3.0.0-dev.nupkg` SHA-256 is
  `A77EE29D1CF74C238B1181E78F960800B5B5834475BF0F1809368699CEC8FFBD`.
- `dotnet run --project test\UnitTests\Microsoft.Testing.Extensions.UnitTests
  -f net10.0 -- --filter "FullyQualifiedName~AzureDevOpsTestPlan"` passed all
  52 selected tests.
- The Release acceptance project built with 0 warnings and 0 errors. All 9
  selected help, short-help, and info cases passed across `net10.0`, `net11.0`,
  and `net462`. Both rows of
  `TestPlanSelection_PublishesMSTestOutcomesToMatchingConfigurationPoints`
  passed (2 passed, 0 failed, 0 skipped). The tests consume the packed
  shipping package; package hashes and test logs are retained under
  `artifacts\TestResults\Release\testplan-acceptance-0b7627bf`.
- **Test-value evidence:** the packed-consumer tests assert selected point
  identities, configuration association, and outcomes against the HTTP stub.
  The original source passed both
  `TestPlanSelection_PublishesMSTestOutcomesToMatchingConfigurationPoints`
  rows (2 passed, 0 failed, 0 skipped). In a task-owned isolated worktree, the
  counterfactual removed the configuration-ID predicate from
  `AzureDevOpsTestPlanSelection.SelectPoints`. The full
  `.\build.cmd -pack -c Release -bl` failed before test execution: the
  `TestingPlatformSelfRegisteredExtensions` task failed in its task host
  (`MetadataLoadContext` was disposed and a task constructor was not found),
  while `FSharpPlayground` reported 18 missing reference DLLs. This setup
  failure is not counted as red-phase evidence.

  A targeted pack of the mutated Azure DevOps extension succeeded with 0
  warnings and 0 errors. Its shipping package SHA-256 was
  `B1DFE247BFBFEE1A52E9B05202C3BBA7FE93F675707B7A30BEC4A89E5C1473C6`.
  The same two packed-consumer rows then ran against that package on `net10.0`
  and both failed at the intended sequence assertion: expected two automated
  test names, but received three, with `PlanPass` duplicated for the additional
  configuration point. This demonstrates that the test detects removal of
  configuration filtering.

  The counterfactual commands were:

  ```powershell
  .\build.cmd -pack -c Release -projects 'src\MTP\Microsoft.Testing.Extensions.AzureDevOpsReport\Microsoft.Testing.Extensions.AzureDevOpsReport.csproj' -bl
  .\.dotnet\dotnet.exe restore test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj -p:NetCurrent=net10.0 --force --verbosity minimal
  .\.dotnet\dotnet.exe test test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj -f net10.0 -p:NetCurrent=net10.0 -c Release --no-restore --filter "FullyQualifiedName~TestPlanSelection_PublishesMSTestOutcomesToMatchingConfigurationPoints" --report-trx --report-trx-filename TestPlanCounterfactual.trx --results-directory artifacts\TestResults\Release\counterfactual
  ```

  The restore/test commands used the isolated counterfactual package cache and
  the package feed in that worktree. The matching shipping dependency packages
  and the required AzureFoundry non-shipping fixture package were reused from
  the green Release package output; the Azure DevOps report package above was
  the counterfactual build. The retained TRX records both data rows failing at
  the expected assertion. Live Azure DevOps API behavior, Tests UI rendering,
  and multi-module plan execution remain unverified.

  A provenance rerun disabled test-infrastructure temp cleanup for the process,
  then repeated the same two-row selector. Both rows again executed and failed
  at the intended sequence assertion (exit 2; 2 failed, 0 passed, 0 skipped).
  From the isolated worktree root, the rerun used:

  ```powershell
  $env:NUGET_PACKAGES = Join-Path (Get-Location) 'artifacts\tmp\Release\counterfactual-nuget'
  $env:Microsoft_Testing_TestInfrastructure_TempDirectory_Cleanup = '0'
  .\.dotnet\dotnet.exe test test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj -f net10.0 -p:NetCurrent=net10.0 -c Release --no-restore --filter "FullyQualifiedName~TestPlanSelection_PublishesMSTestOutcomesToMatchingConfigurationPoints" --report-trx --report-trx-filename TestPlanCounterfactualProvenance.trx --results-directory artifacts\TestResults\Release\counterfactual
  ```

  The TRX is `artifacts\TestResults\Release\counterfactual\TestPlanCounterfactualProvenance.trx`.
  The test host launched the generated consumer from
  `artifacts\tmp\Release\testsuite\gMzIs\AzureDevOpsLivePublishing\bin\Release\net10.0`.
  Its `obj\project.assets.json` resolves
  `Microsoft.Testing.Extensions.AzureDevOpsReport/3.0.0-dev` with
  `lib/net10.0/Microsoft.Testing.Extensions.AzureDevOpsReport.dll` as the
  runtime asset, and its `.deps.json` contains the same package identity.
  The counterfactual `.nupkg` SHA-256 is
  `B1DFE247BFBFEE1A52E9B05202C3BBA7FE93F675707B7A30BEC4A89E5C1473C6`;
  both its `lib/net10.0/Microsoft.Testing.Extensions.AzureDevOpsReport.dll`
  member and the consumer output DLL hash to
  `8494CABDAB040B48B8E177A14D15B3BC522CB251C11E7D41B10A3E7CEC7EFE7C`.
  The assets file records the local Release Shipping feed and a per-test
  temporary `.packages` folder, which was not present after the run; the
  matching runtime DLL hash verifies the consumer output against the exact
  mutant package payload.

| Requirement / risk | Automated E2E evidence | Rendered check / gap |
| --- | --- | --- |
| Plan selection and outcome publishing | `TestPlanSelection_PublishesMSTestOutcomesToMatchingConfigurationPoints` runs the packed `net10.0` MSTest consumer against a loopback Azure DevOps API stub. The two outer data rows passed; the failure row intentionally observes one failed child test. Assertions cover plan 1, suites 2 and 3, point IDs 201 and 301, case IDs 10 and 11, exact automated test names, and per-point outcomes. | The request/response contract is asserted, but the live Azure DevOps Tests UI grouping and presentation are not verified. |
| Opt-in, default behavior, and CLI visibility | The 52 focused unit tests include no-plan behavior and invalid option combinations. All 9 selected help, short-help, and info acceptance cases passed across `net10.0`, `net11.0`, and `net462`. | CLI help is text output; no visual UI applies. |
| Shipping consumer provenance | Release packages include AzureDevOpsReport and MTP `3.0.0-dev` plus MSTest `5.0.0-dev`; the acceptance project ran under the pinned SDK and the generated consumer targeted `net10.0`. Package hashes are in `package-provenance.json`. | Live Azure DevOps authentication/API behavior is unverified. Multi-module plan execution is also unverified. |

The current shipping implementation has not been exercised against live Azure
DevOps APIs or the Azure DevOps Tests UI. Multi-module plan execution also
remains unverified.

## Prototype problem and contract (2026-11-30; superseded)

The playground proof currently selects a Test Plan point through environment
variables, then a separate script creates and completes a plan-linked run. The
user-facing prototype should instead accept a plan ID and optional suite IDs on
the test command line. When suite IDs are omitted, selection covers all suites
in the plan. A configuration ID remains required because Azure DevOps points
are specific to a test case, suite, and configuration.

This is a playground prototype, not a feature of the shipped
`Microsoft.Testing.Extensions.AzureDevOpsReport` package. It does not add
TestFx public API. Plan selection and plan-point write-back remain a prototype
provider and script; the shipped reporter must not also create a standalone run
for the same execution. The prototype and hosted artifacts are in a private
playground and are not included in this repository.

Fail closed for invalid IDs, unknown suites, missing credentials, unsupported
server requests, unassociated automated tests, zero matching points, ambiguous
duplicate mappings, and API errors. Preserve the existing passing/failing
execution behavior and only write outcomes from the actual test results.

## Research and experiments

- 2026-11-30: The playground `PlanNameFilterProvider` read plan, suite, and
  configuration IDs from `MTP_DEMO_*` environment variables and only queried
  the configured suite. The pipeline also enabled `--publish-azdo-test-results`
  and assigned a run name, producing a second standalone run before the
  prototype script published the plan-linked run.
- 2026-11-30: Hosted builds 11 and 13 demonstrated that plan-linked result
  write-back can record the selected test's actual failed and passed outcomes.
  Build 13 ran the then-current prototype source and passed. The Test Plans
  Execute view showed the point passed; the Progress Report discrepancy
  (`LastResultOutcome=None`) remained unresolved.
- 2026-11-30: A prior one-point prototype did not follow continuation tokens.
  The updated suite-query path must handle or explicitly reject pagination;
  silently truncating a plan is not acceptable.
- 2026-11-30: Registering a custom `CommandLineOptionsProviderBase` against
  released MTP 2.5.2 failed because that base class is marked `TPINTERNAL` for
  external consumers. Replaced that approach with a prototype-local parser in
  `Program.cs`, which removes the three plan-selection arguments before
  `TestApplication.CreateBuilderAsync`; no MTP or shipped TestFx API is added.
- 2026-11-30: With SDK 10.0.404, the prototype built successfully with zero
  warnings and errors. The unfiltered run passed both `Other` and `Selected`.
  A plan ID without configuration was rejected with exit 1 and the expected
  validation message. Supplying plan and configuration reached the provider;
  without `MTP_DEMO_SELECTION_PATH` or `SYSTEM_ACCESSTOKEN`, it failed before
  calling Azure DevOps and wrote no selection manifest.
- 2026-11-30: Local end-to-end execution against Azure DevOps remains
  unavailable because this environment has no `SYSTEM_ACCESSTOKEN`; Azure CLI
  authentication is available for read-only inspection. The live plan contains
  an empty parent suite 2 and child suite 3, with case 4 and point 1 on
  configuration 1.
- 2026-11-30: Hosted build 14 on prototype commit
  `62665f47d66900f821f6347dcfca076032aed149` ran the baseline correctly but
  did not apply plan selection: `DotNetCoreCLI@2` consumed the custom plan
  flags instead of forwarding them to the application. The selected-result
  verifier observed both `Selected` and `Other`, and the subsequent publisher
  failed because no selection manifest existed. The pipeline arguments now
  place the custom options after `--`.
- 2026-11-30: The MTP reporter launches a controlled child process whose
  arguments omit application-specific plan options. Added a process-environment
  handoff from the CLI parent to the child, consumed only when the internal
  `--internal-testhostcontroller-pid` marker is present; ordinary runs clear
  the value. With SDK 10.0.404, Release build succeeded with zero warnings and
  errors, and the unfiltered `dotnet test` baseline still passed both tests.
  Re-running the pipeline-style `dotnet test ... -- --azdo-test-plan 1
  --azdo-test-configuration 1` without credentials reached the child filter
  provider and failed closed on the missing `SYSTEM_ACCESSTOKEN` (exit 7,
  zero tests, no manifest). This confirms option forwarding and child handoff,
  but not successful API selection or write-back.

## Prototype alternatives and decision (historical)

- Keep environment-variable selection: simple for a fixed pipeline, but it does
  not provide the requested CLI interface or optional all-suites behavior.
- Add the behavior to the shipped Azure DevOps reporter now: rejected for this
  iteration because the live run/point lifecycle, multi-configuration
  semantics, module aggregation, and Progress Report behavior are not yet
  established by the prototype.
- Implement plan and suite options in the playground consumer: chosen to
  validate the requested invocation shape while keeping the work reversible and
  separate from shipped API commitments. Omitted suite IDs mean all plan
  suites; configuration ID is explicit; plan mode does not enable the
  standalone reporter.

Reconsider shipping the feature after pagination, duplicate test-point
semantics, multiple configurations/modules, retries, cancellation, and the
Progress Report discrepancy have been resolved and validated against the
composed shipping packages.

## Prototype validation and demonstration (historical)

Local validation used the playground's pinned SDK 10.0.404 from the prototype
directory. The commands below use relative paths in place of the original
machine-specific paths:

```powershell
& "C:\Program Files\dotnet\dotnet.exe" build .\PlanFilterFeasibility.csproj --configuration Release --no-restore "-bl:.\local-proof\cli-parser-build.binlog" --verbosity minimal
& "C:\Program Files\dotnet\dotnet.exe" test --project .\PlanFilterFeasibility.csproj --configuration Release --no-build --report-trx --results-directory .\local-proof\parser-baseline
& "C:\Program Files\dotnet\dotnet.exe" test --project .\PlanFilterFeasibility.csproj --configuration Release --no-build -- --azdo-test-plan 1
& "C:\Program Files\dotnet\dotnet.exe" test --project .\PlanFilterFeasibility.csproj --configuration Release --no-build --report-trx --results-directory .\local-proof\handoff-baseline
& "C:\Program Files\dotnet\dotnet.exe" test --project .\PlanFilterFeasibility.csproj --configuration Release --no-build --report-trx --results-directory .\local-proof\dotnet-test-handoff --diagnostic --diagnostic-output-directory .\local-proof\dotnet-test-diagnostics -- --azdo-test-plan 1 --azdo-test-configuration 1
```

The build succeeded (0 warnings, 0 errors); the unfiltered run passed both
tests (2 passed, 0 failed, 0 skipped). The invalid CLI invocation exited 1
before test execution and printed that `--azdo-test-plan` requires
`--azdo-test-configuration`. The pipeline-style command with `--` and a
selection path but no token reached the child filter provider, then exited 7
because `SYSTEM_ACCESSTOKEN` was absent; it ran zero tests and created no
manifest. This is a fail-closed handoff check, not successful plan selection.
The prototype currently reports missing provider configuration as an
unhandled provider exception, so the negative check does not prove polished
error presentation.

### Hosted end-to-end proof

The Azure Pipelines definition `MTP Test Plan E2E prototype` (pipeline 2) ran
the updated branch `copilot/plan-selection-cli` at source commit
`a20703264c47288c6b4177bc12b03bf5c58d817e`, using plan 1, configuration 1,
and omitted suite IDs:

| Run | Pipeline result | Selected consumer result | Plan-linked write-back |
| --- | --- | --- | --- |
| 14, pre-fix commit `62665f47d66900f821f6347dcfca076032aed149` | Failed | TRX contained both `Selected` and `Other` (2/2); no selection manifest. | None; publisher had no selection. |
| 15, fixed commit | Succeeded | Baseline 2/2 passed; plan run selected only `Selected` (1/1 passed). | Run 29 completed; point 1 / case 4 / configuration 1 read back as passed. |
| 16, fixed commit with `outcome=Failed` | Failed as intentionally configured | Only `Selected` ran and failed at the deliberate assertion; TRX exit was 2. | Despite the test failure, publisher completed run 30 and point 1 read back as failed. |
| 17, fixed commit with `outcome=Passed` | Succeeded | Baseline 2/2 passed; plan run selected only `Selected` (1/1 passed). | Run 31 completed; point 1 / case 4 / configuration 1 read back as passed. |
| 18, fixed commit with `suiteIds=3` | Succeeded | Explicit suite selection ran only `Selected` (1/1 passed). | Run 32 completed; point 1 / case 4 / configuration 1 read back as passed. |

Build 14's downloaded TRX and missing manifest establish the pre-fix
counterfactual; builds 15 and 17 demonstrate the same plan selection after the
fix. Build 16 demonstrates failure propagation and outcome mapping. Independent
Azure DevOps REST read-backs confirmed each plan-linked run, result identity,
outcome, and point `lastTestRunId`; the final live point state is **Passed** in
run 32. With suite IDs omitted, the selection manifest lists all plan suites
`[2, 3]`, including empty suite 2, while selecting the matching point in suite
3. Explicit `suiteIds=3` selected only suite 3 and the same associated test.

The hosted consumer used .NET SDK 10.0.404, `net10.0` / `win-x64`, and
`D:\a\1\s\bin\Release\net10.0\PlanFilterFeasibility.dll` with package cache
`D:\a\_temp\plan-demo-packages`. Package provenance is retained in each run's
`plan-proof` artifact (`provenance.json` and `project.assets.json`): MSTest
Adapter and TestFramework 4.5.2; Microsoft.Testing.Platform,
Microsoft.Testing.Platform.MSBuild, TrxReport, and AzureDevOpsReport 2.5.2.
The Release assembly SHA-256 is
`410173678B63A635F5C06ADDC75016B33DD12B4575F62CB88AC61ABE0238891A`.
Package SHA-256 values from the artifact are:

| Package | SHA-256 |
| --- | --- |
| MSTest.TestAdapter 4.5.2 | `74B506D5CBCB8D3C8D57FFF567640BAD8AD7F7FCF649799E0DB8D617589251AE` |
| MSTest.TestFramework 4.5.2 | `6EB163AAA8DDECAAD54D756B76423F964AB892B15FB728A7D140F7F65EE936A2` |
| Microsoft.Testing.Platform 2.5.2 | `9AC2D8D4FF97A506EEBA446BA1BC5B7A77E882D1823FB45373A60DFD0B7D2463` |
| Microsoft.Testing.Platform.MSBuild 2.5.2 | `04616888E7EEE5E6E6E042354EEB41F5AD34D60BFB015681596A372A0F904E64` |
| Microsoft.Testing.Extensions.TrxReport 2.5.2 | `5DFDA1BDF0C405C1BE7D2AC18ABD92A6C6D5FEEC31A66DC89AD5CE420ED38EEB` |
| Microsoft.Testing.Extensions.AzureDevOpsReport 2.5.2 | `63F10C326045B39AA38EB21D7ACCFFEB201452BF4811446C93525DD1969B53EE` |

The `--` argument separator is required by `DotNetCoreCLI@2`; the process
environment handoff then carries the parsed options into MTP's controlled
child host. No TestFx shipped API was added.

The live Test Plans point/result APIs were verified, but the Azure DevOps UI's
Tests-tab grouping and Progress Report display remain unverified. This
prototype also does not cover all configurations, multiple modules, retries,
or cancellation.

## Prototype open questions (historical)

- The Progress Report still did not reflect the point outcome during the prior
  observation window; its cause is unknown.
- Multiple automated test points that map to the same test identity remain
  rejected rather than being inferred as a single execution across points.
- This iteration is not a decision to add plan support to the shipped
  AzureDevOpsReport extension.
