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

### Live-service failure-path investigation

A pre-merge shipping consumer selected the intended points in a private Azure
DevOps playground and published both passing and intentionally failing
outcomes. This was a local run against the service, not a hosted pipeline run.
With a configuration that matched no points, selection correctly prevented
unfiltered execution, but its exception escaped request creation and terminated
the host abnormally. Returning no filter would risk running every test.

The correction reports the selection error through the platform's
session-failure service and returns an empty UID filter, whose contract selects
no tests. Cancellation still propagates, and the publisher does not create a
plan run when resolution failed. The packed-consumer regression below exercises
the unmatched-configuration case before and after the correction.

### Framework-neutral outcome identity

Plan selection is based on test-node UIDs, but the initial publisher keyed
outcomes only by method metadata or display name. An MTP framework can emit a
UID matching the plan while using a different display name and no method
metadata, causing an executed point to be reported as `NotExecuted`. A selected
UID should take precedence when associating an outcome; method metadata remains
the fallback for MSTest data rows whose individual UIDs differ from the
associated method name. A packed custom-framework regression and a focused
identity-collision test exercise both the selection and result mapping.

### Cancellation investigation

A packed custom-framework consumer was paused after publishing one selected
test result, then canceled through the platform's `--timeout 15s` option.
The native `dotnet test` command exited 3 after approximately 16 seconds and
reported an aborted session, but created no plan run; the playground points
therefore retained their earlier Passed outcomes. The consumer used the same
AzureDevOpsReport DLL as the validated shipping package.

The platform can skip session-finishing handlers when its framework invoker
throws cancellation. Rather than changing every platform handler's lifecycle,
the plan publisher now finalizes a started, resolved session during asynchronous
extension cleanup when normal finishing was skipped. Normal finishing and
cleanup share one publication attempt, and discovery or unresolved selection
remains side-effect free. The packed regression retains the same partial-result
and aborted-run assertions before and after the correction.

### Initial validation and test-value evidence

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
  the expected assertion. This loopback test alone does not establish live
  Azure DevOps API or UI behavior; later live-service evidence is recorded
  below. Multi-module plan execution remains unverified.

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

### Intermediate package and live-service evidence (2026-12-01)

The intermediate Release pack, after the selection-error fix and package documentation
update, ran with `.\build.cmd -pack -c Release -bl`: exit 0, 0 warnings, and
0 errors. The aligned packages were AzureDevOpsReport and MTP `3.0.0-dev` and
MSTest.TestAdapter and MSTest.TestFramework `5.0.0-dev`. The AzureDevOpsReport
package SHA-256 was
`817D843263121108EAC43D282458D50AC9C9AB73799DB1E6A4C269A2A5D53203`.
The generated `net10.0` consumer's `project.assets.json` resolved
`Microsoft.Testing.Extensions.AzureDevOpsReport/3.0.0-dev` from a fresh,
marked test-owned package cache. The cached nupkg matched the shipping nupkg,
and both the cached `lib/net10.0` DLL and the executed consumer's DLL had
SHA-256 `181A804028683109CEDEF8BDC9B11BF272C8111D81E6FAA75F02715DC1ED3B1F`.
The live consumer below used this same DLL; the subsequent package change
affected its README, not the executed DLL.

The 31 focused `AzureDevOpsTestPlanTests` unit cases passed. The following
packed-consumer command was run from each source root with separate result
directories and fresh marked `TESTFX_COLLECTION_NUGET_CACHE` directories.
`$results` was the respective absolute result directory, and
`Microsoft_Testing_TestInfrastructure_TempDirectory_Cleanup=0` retained the
generated consumers for provenance inspection:

```powershell
.\.dotnet\dotnet.exe run --project test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj -c Release -f net10.0 -p:NetCurrent=net10.0 --no-build --no-restore -- --filter 'FullyQualifiedName~AzureDevOpsLivePublishingTests.TestPlanSelection_' --report-trx --results-directory $results --report-trx-filename TestPlanDelivery.trx
```

In the fixed source state the outer host exited 0: all three planned cases
executed and passed, with no skips. The execution verifier reconciled the two
`TestPlanSelection_PublishesMSTestOutcomesToMatchingConfigurationPoints`
data rows and `TestPlanSelection_NoMatchingPointsFailsWithoutRunningTests`.
The intentionally failing child in one passing outer case exited 2, as expected.
The acceptance assembly used method-level parallelization with 32 workers;
the shared mutable generated asset remains protected by the class-level
`[DoNotParallelize]`. Each case owns its loopback service and temporary
directory, and the service is asynchronously disposed.

For the failure-path counterfactual, an isolated copy at
`55dd85f8337dc21cd04a91b19925c4a6ccf05b3c` retained the identical acceptance
test file (SHA-256
`BAB2FCAFAD2C187C2DBB0F11F10BAAB81300377AC26F7BA80211BE5EB453539D`)
but not the subsequent provider correction. Its separately packed nupkg and
fresh cache both had SHA-256
`EDA607DD52EB0E7AF81E2D7409C1F61850B89E0296EAF44D637054AAA5D34E4E`;
the cached and executed `net10.0` DLLs both had SHA-256
`9F6DE47A31BB08E9219B2D2EBC033323B7CCA7F59C90505D782636DF38413BE3`.
The same selector and arguments, with its own results directory and report
filename, executed all three cases: two passed and the unmatched-selection case
failed at the intended exit-code assertion, expecting 10 but observing
`-532462766` and an unhandled exception. The outer host exited 2. A prior
attempt with an unmarked cache failed in fixture initialization and is not
counted as behavioral evidence.

The packed MSTest consumer was also run locally against a private Azure DevOps
playground, using the following application arguments with its plan and
configuration IDs supplied as variables:

```powershell
.\AzureDevOpsLivePublishing.exe --publish-azdo-test-results --publish-azdo-test-plan $planId --publish-azdo-test-configuration $configurationId
```

With an unmatched configuration the child exited 10, executed zero tests,
created no plan run, and left both existing points unchanged. With an
intentional failure it exited 2, and the completed plan run contained exactly
two point results: `PlanFailure` failed and `PlanPass` passed. A final passing
run exited 0 and restored both points to Passed. In each successful selection,
three MSTest rows were executed and aggregated into those two point results.
The actual Azure DevOps Test Plans Execute view and the failed run's summary
were inspected at 1280x720 CSS pixels; the run summary showed the failed and
passed results associated with the expected test cases. The Execute table
required horizontal scrolling to expose the outcome and case columns. A
redacted transcript is used here instead of a screenshot containing private
playground information.

| Requirement / risk | Automated E2E evidence | Rendered check / gap |
| --- | --- | --- |
| Plan selection and outcome publishing | `TestPlanSelection_PublishesMSTestOutcomesToMatchingConfigurationPoints` runs the packed `net10.0` MSTest consumer against a loopback Azure DevOps API stub. The two outer data rows passed; the failure row intentionally observes one failed child test. Assertions cover plan 1, suites 2 and 3, point IDs 201 and 301, case IDs 10 and 11, exact automated test names, and per-point outcomes. `TestPlanSelection_NoMatchingPointsFailsWithoutRunningTests` covers the fail-closed path. | The live Test Plans Execute view and run summary showed the expected point identities and outcomes in the private playground. A later hosted shipping-package proof is described below. |
| Opt-in, default behavior, and CLI visibility | The 52 focused unit tests include no-plan behavior and invalid option combinations. All 9 selected help, short-help, and info acceptance cases passed across `net10.0`, `net11.0`, and `net462`. | CLI help is text output; no visual UI applies. |
| Shipping consumer provenance | Release packages include AzureDevOpsReport and MTP `3.0.0-dev` plus MSTest `5.0.0-dev`; the acceptance project ran under the pinned SDK and the generated consumer targeted `net10.0`. The nupkg, restored cache, and consumer DLL hashes are recorded above. | Live authentication and publishing, including hosted execution, cancellation, and multi-module execution, were exercised as described below. |

The earlier hosted proof used a separate prototype, not this implementation.
The subsequent validation below exercises the shipping implementation. The
earlier prototype's Test Plans Progress Report discrepancy remains unexplained;
the Execute view is the validated surface.

### Final package, lifecycle, and multi-module evidence

The final source contains the UID identity and cancellation corrections described
above. On Windows with the pinned SDK `12.0.100-alpha.1.26570.125`,
`.\eng\build.ps1 -installWindowsSdk -restore -build -pack -c Release
-msbuildMultiThreaded:$false -bl` succeeded with 0 warnings and 0 errors. An
earlier parallel pack encountered transient MSBuild copy conflicts in the
Platform.MSBuild package staging folder; it was not counted as a successful
pack. That full-pack AzureDevOpsReport `3.0.0-dev` nupkg SHA-256 was
`CCADD177083516F39E2EFED75F5FD62CCDDBA1C119B1E837C14B62DB67297D7F`.
After clarifying the package documentation, the targeted command
`.\build.cmd -pack -c Release -projects 'src\MTP\Microsoft.Testing.Extensions.AzureDevOpsReport\Microsoft.Testing.Extensions.AzureDevOpsReport.csproj' -bl`
succeeded with 0 warnings and 0 errors. Its final nupkg SHA-256 is
`A96D54E97C6F50334A02A6147F4CCE23D0A1FF116B2F6B13F60E081992BB8C8E`.
The package documentation states that plan-linked runs do not upload
per-test or run-level attachments; the production DLLs did not change.
The aligned package set uses MTP `3.0.0-dev` and MSTest `5.0.0-dev`.
The extension's `net10.0` and `net11.0` DLL SHA-256 values are respectively
`F48BDF427DCA2ED30DB244D737EC00A486DB097E05BF48F0FC4112424050DD35` and
`34019FB802ECDBF2BC83D081CBB5F8DCD68EDE1C8882FEB0D0832D363194A86E`.

The focused unit command
`.\.dotnet\dotnet.exe run --project test\UnitTests\Microsoft.Testing.Extensions.UnitTests\Microsoft.Testing.Extensions.UnitTests.csproj -c Release -f net10.0 -p:NetCurrent=net10.0 --no-build --no-restore -- --filter 'FullyQualifiedName~AzureDevOpsTestPlanTests'`
exited 0 with 34 tests passed and none skipped. The unit assembly used 32
method-level workers; the tests use per-test clients and mocked environment
values rather than process-global mutation.
The acceptance project was restored and built for `net10.0`; after the final
documentation-only repack, the existing host was rerun using a fresh, marked,
task-owned package cache. The cached nupkg and DLL matched the final shipping
package and DLL hashes. From the repository root, with `$results` set to the
absolute result directory and `TESTFX_COLLECTION_NUGET_CACHE` set to its marked
`packages` directory:

```powershell
.\.dotnet\dotnet.exe restore test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj -p:NetCurrent=net10.0 --verbosity minimal "-bl:$results\restore.binlog"
.\.dotnet\dotnet.exe build test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj -c Release -f net10.0 -p:NetCurrent=net10.0 --no-restore --verbosity minimal "-bl:$results\build.binlog"
.\.dotnet\dotnet.exe run --project test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj -c Release -f net10.0 -p:NetCurrent=net10.0 --no-build --no-restore -- --filter 'FullyQualifiedName~AzureDevOpsLivePublishingTests.TestPlanSelection_' --report-trx --results-directory $results --report-trx-filename FinalDelivery.trx
```

The outer host exited 0: five cases executed and passed, with no skips. They
were the two MSTest outcome rows, the no-matching-points case, the custom MTP
UID case, and the cancellation case. The assembly used 32 method-level
workers; the class retains `[DoNotParallelize]` for its shared mutable
generated asset. Loopback services and temporary directories are owned per
case and disposed. These checks use the real packed consumer and a loopback
Azure DevOps API, not the live service. The final TRX and cache are retained
under `artifacts\TestResults\Release\testplan-final-968f6f4daa764664aee2bd94ef84e134`;
this local path is not a public artifact link.

**Test-value evidence:** against the pre-correction identity behavior,
`OnTestSessionFinishingAsync_UsesSelectedUidWhenDisplayNameDiffers` executed
and failed its point/outcome sequence assertion: expected Passed and Failed,
but observed NotExecuted and Passed. It passed with the correction. The packed
custom-framework test also passed with the correction and verifies selection
and the association of distinct UIDs and display names.

For cancellation, the identical acceptance test file had SHA-256
`ED8C765AD6FEF09A4E597C2B7BE214CCD43A71752138CDF6F008E06CB8326EC3`.
Against the pre-cleanup package (SHA-256
`A5476D589DFA821DF0202364D16ABBD41FAFC28B52AAFB3A04C0623D591CD619`),
`TestPlanSelection_CanceledSessionPublishesPartialResultsAsAborted` executed
once and failed at the intended assertion: two point results were expected,
but none were published; the outer host exited 2. The same test executed and
passed with the corrected package; the final five-case run above also passed.
This is behavioral red/green evidence, not a compilation or setup failure.

An independent live-service cancellation run used native `dotnet test` with
`--timeout 15s`. The parent exited 3; REST readback verified one aborted,
plan-linked run with the completed point Passed and the unfinished point
NotExecuted. The publication URL was absent from the stopped console output,
because cleanup occurred after output shutdown. Diagnostic logging may be the
only indication of a teardown publication failure.

A second native invocation ran `net10.0` and `net11.0` concurrently: one
framework intentionally failed one test and the other passed all three.
The parent exited 2 (6 executed, 5 passed, 1 failed, 0 skipped). Independent
REST readback verified two completed plan-linked runs, each with both expected
test-case/point identities and its own module's outcomes. These runs update
the same points independently: the latest point outcome is not a worst-outcome
aggregate across modules. Consumers should inspect each run or use separate
configurations. A final passing invocation restored both playground points.

### Hosted shipping-package proof

A private Azure Pipelines job ran the shipping MSTest consumer with SDK
10.0.404 and `DotNetCoreCLI@2`. The task used the original NuGet configuration
for custom restore, then build and test. In the pipeline workspace, the
relevant task arguments were:

```text
restore shipping-proof\AzureDevOpsLivePublishing.csproj --configfile shipping-proof\NuGet.config --verbosity minimal
build shipping-proof\AzureDevOpsLivePublishing.csproj --configuration Release --no-restore
test shipping-proof\AzureDevOpsLivePublishing.csproj --configuration Release --framework net10.0 --no-build --no-restore -p:IsTestProject=true -p:IsTestingPlatformApplication=true -- --publish-azdo-test-results --publish-azdo-test-plan <planId> --publish-azdo-test-configuration <configurationId>
```

An unassociated test deliberately failed if selected. The normal job passed
three selected MSTest rows, and REST readback verified two plan points and
their matching case names and Passed outcomes. A second job intentionally
failed one selected test: the test process exited 2 with two passed and one
failed, and independent readback verified one Failed and one Passed point in
the build-associated plan run. A final passing job restored both points and
used the final documented nupkg; its cached nupkg hash was
`A96D54E97C6F50334A02A6147F4CCE23D0A1FF116B2F6B13F60E081992BB8C8E`
and its executed `net10.0` output DLL hash was
`F48BDF427DCA2ED30DB244D737EC00A486DB097E05BF48F0FC4112424050DD35`.
The preceding failure job used the full-pack nupkg with the same DLL hash.
The pipeline verifier checked the build association, exact point/case/name
and outcome mapping, and restored package/output hashes. The proof artifacts
are private, so this redacted transcript is the public evidence.

### MSTest-shape acceptance coverage

`MSTest.Acceptance.IntegrationTests\AzureDevOpsTestPlanTests.cs` runs a packed
MSTest consumer against a per-test loopback fake of the Azure Test Plans
endpoints, so it needs no live organization. It pins the MSTest-specific
identity contract that users must type into the test case's automated test
name: nested classes use `Outer+Nested.Method`, inherited methods use the
derived class, and `[TestMethod("display name")]` and data rows do not change
the name. It also checks that an `[Ignore]` test publishes NotExecuted, a
`[ClassInitialize]` failure publishes Failed, a data-driven test with one
failing row publishes Failed, an unassociated failing test is never run, and
`--publish-azdo-test-suite` restricts the requested suites, executed tests, and
run points.

With `Release` packages and a fresh collection cache, both tests passed (exit
0), and the existing 13 `AzureDevOpsLivePublishingTests` still passed. As a
counterfactual, `AggregatedOutcome.Add` was changed to keep the least severe
outcome and only the AzureDevOpsReport package was repacked: the first test
failed (exit 2) because point 321 (`PlanTests.DataDriven`) was published
Passed instead of Failed. Reverting and repacking restored 2/2 passing.

### Review follow-up: lifecycle, retries, and pipeline context

The review identified four plan-mode discrepancies: superseded MSTest retry
attempts enter the row aggregate; abort uses the expired publication token;
the run start is recorded at upload time; and the run lacks pipeline stage and
job attribution. Plan mode should use the existing superseded-attempt helper,
capture the session start from the platform clock, and reuse the standalone
publisher's pipeline-reference mapping. Abort should have its own bounded
cleanup budget: reusing the publishing budget cannot work after a timeout,
while an unbounded token could hang process shutdown.

The intended checks are a packed MSTest fail-then-pass retry, a deterministic
publisher test of the abort token, and protocol and lifecycle tests for the
start time and pipeline fields. A loopback service can verify outgoing payloads
but not Azure DevOps' rendered stage attribution.

On parent `c9cc5fc021932e0660778377a1661b7f54f697d6`, a new packed MSTest
retry test executed once and failed: point 501 was Failed instead of Passed.
After the fix, the Release `net12.0` acceptance host ran all three
`AzureDevOpsTestPlanTests`, including the retry and pipeline fields, with exit
0 and 3 passed. The repacked AzureDevOpsReport `3.0.0-dev` package and its
fresh-cache copy both had SHA-256
`7DBA384FF63585066608AE8E4A3D57C1FBCA4FCFF39C2F4D02C28E7FF121A5C5`.
The original red retry test did not yet include the later pipeline assertions;
the retry assertion itself was unchanged.

An isolated comparison retained the new tests and API shape while restoring
three old behaviors: publication-time clock, shared abort token, and omitted
pipeline reference. The three selected `net10.0` unit tests failed (exit 2):
`OnTestSessionFinishingAsync_PublishesAccumulatedPointResultsForRun` observed
13:00 instead of the 12:00 session start;
`PublicationFailure_AbortsCreatedRunWithIndependentToken` observed the same
token; and `TestPlanClient_MapsSelectionAndPointResultOperationsToAzureDevOpsProtocol`
found no pipeline reference. The same three tests passed on the fixed source
(exit 0). The token test simulates a publication cancellation exception and
verifies token independence; it does not wait for the real five-minute budget.

Commands (with `DOTNET_ROOT` set to the repo-local `.dotnet`):

```powershell
.\build.cmd -c Release -projects "$PWD\test\UnitTests\Microsoft.Testing.Extensions.UnitTests\Microsoft.Testing.Extensions.UnitTests.csproj" -bl
.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Extensions.UnitTests\Release\net10.0\Microsoft.Testing.Extensions.UnitTests.dll --filter 'FullyQualifiedName~OnTestSessionFinishingAsync_PublishesAccumulatedPointResultsForRun|FullyQualifiedName~PublicationFailure_AbortsCreatedRunWithIndependentToken|FullyQualifiedName~TestPlanClient_MapsSelectionAndPointResultOperationsToAzureDevOpsProtocol'
.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Extensions.UnitTests\Release\net10.0\Microsoft.Testing.Extensions.UnitTests.dll --filter 'FullyQualifiedName~AzureDevOpsTestPlanTests|FullyQualifiedName~AzureDevOpsClientBehaviorTests'
.\build.cmd -c Release -pack -projects "$PWD\src\MTP\Microsoft.Testing.Extensions.AzureDevOpsReport\Microsoft.Testing.Extensions.AzureDevOpsReport.csproj" -bl
.\.dotnet\dotnet.exe artifacts\bin\MSTest.Acceptance.IntegrationTests\Release\net12.0\MSTest.Acceptance.IntegrationTests.dll --filter 'FullyQualifiedName~AzureDevOpsTestPlanTests'
.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Release\net12.0\Microsoft.Testing.Platform.Acceptance.IntegrationTests.dll --filter 'FullyQualifiedName~AzureDevOpsLivePublishingTests'
```

The broader unit filter passed 60 cases on both `net10.0` and `net11.0`.
The acceptance runs used separate fresh marked `TESTFX_COLLECTION_NUGET_CACHE`
directories. Hosted stage attribution and a real publication-budget expiry
were not exercised.

Real third-party test frameworks remain unverified. The Progress Report
discrepancy noted for the prototype remains unresolved. Plan-linked runs do
not include the standalone publisher's result or coverage attachments. This
change targets the main branch; release-branch validation and any backport or
downstream rollout remain to be decided by the feature owner.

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
