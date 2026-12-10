# Runsettings migration warning

## Problem and contract

Encourage MSTest users on Microsoft.Testing.Platform (MTP) to use `testconfig.json`
without removing runsettings support or turning successful runs into failures.
The initial, deliberately conservative scope is an explicit `--settings` option,
including that option supplied through JSON command-line configuration. VSTest
and other frameworks using VSTestBridge are unchanged: JSON is not a universal
replacement for their configuration. Environment-only XML is excluded because
clients can inject it without the user choosing a runsettings file.

Emit one localized warning per native MSTest application registration, during
its first discovery or execution request with `--settings`. JSON-RPC server mode
creates a framework instance for each request, so the warning state must outlive
those instances while remaining isolated from distinct registrations. Use the
existing MTP diagnostic output path, not a discovery validation error. Do not
change settings precedence, test selection, result identities, cancellation, or
exit-code policy. Existing invalid-file validation remains authoritative. No new
public API or protocol, dependency change, handshake, or downstream rollout is
required.

## Research and experiments

2026-12-09, base `3a14b95a45beff557227987b5407c36960236c77`:

- `MSTestTestFramework.CreateRunSettings` is shared by native discovery and run.
  `MSTestFrameworkHandle.SendMessage` maps warnings directly to MTP
  `WarningMessageOutputDeviceData`; it does not add engine discovery errors.
- `MSTestRunSettings.ReadRunSettings` also reads environment-only XML. Warning
  unconditionally there would conflate explicit files with client-generated
  settings and repeat warnings on each request.
- `ConfigurationSettingsTests` already runs a packed MSTest consumer both with
  `--settings` plus JSON and with JSON alone. Extend these independent exit and
  summary checks with exact warning cardinality.

## Alternatives and decision

No change avoids noise but provides no migration guidance. Changing `--help`
alone would not reach normal runs. A build warning misses direct executable
invocation and can become an error under warnings-as-errors. Warning in the
shared bridge would recommend a format that may not configure another framework.
Choose an advisory native-MSTest runtime warning, once per application
registration lifetime, only for explicit `--settings`. Key its atomic state to
the `MSTestExtension` captured by the registration's framework factory: this
survives per-request framework construction without sharing state across
registrations. Do not call the format deprecated or announce a removal date.
Reconsider environment-file support separately if there is evidence of an
actionable user-authored path distinguishable from client-injected XML.

## Validation and demonstration

| Requirement / risk | Automated consumer evidence | Rendered check / gap |
| --- | --- | --- |
| Explicit settings produce one actionable warning without failing | `ConfigurationSettingsTests.TestConfigJson_AndRunSettingsWithoutMstest_OverrideRunConfigration`: packed adapter, exit 0, two passing tests, exactly one complete warning, on net462/net10.0/net11.0. | Actual packed net10.0 host inspected in an 80-column terminal. |
| JSON alone stays quiet and retains results | `ConfigurationSettingsTests.TestConfigJson_WithoutRunSettings_BuildSuccess`: exit 0, two passing tests, no migration warning, on the same three TFMs. | Same terminal surface. |
| Client-injected XML does not create migration noise | `EnvironmentOnlyRunSettingsDoNotShowMigrationWarning(True/False)`: inline XML and environment file path, exit 0, two passing tests each, no migration warning. | No separate layout change. |
| Discovery also nudges users | Focused `--list-tests` consumer case; both test names remain discoverable. | Terminal discovery output. |
| Repeated requests do not repeat the warning | Native framework harness and `MtpServerClientAcceptanceTests.RunSettingsMigrationWarning_IsReportedOnceAcrossDiscoveryAndExecutionRequests`: one real JSON-RPC server process discovers then runs a packed consumer; one warning, discovered and passed node updates, clean child exit. | Nonvisual cardinality contract. |

Tests use per-instance mocks and the existing per-harness temporary directory;
acceptance methods only read the generated shared asset and launch separate
processes. No shared configuration mutation or scheduling change is needed.
The adapter unit tests use the serial `TestContainer` runner; the acceptance
assembly uses method-level parallelism with CPU-count workers. New acceptance
cases pass environment overrides only to their own child processes and do not
modify the fixture's files. No exclusion or resource lock was added.

### Executed evidence

The tested source state is base `3a14b95a45beff557227987b5407c36960236c77` plus the
local implementation patch (including generated catalogs and tests), SHA-256
`416CAB1F67B2B7F2642CFA6E7A88867A5234C3E0023EECD6DE43E851CEB460EF`.
The baseline retained just the unit-test addition, patch SHA-256
`89FF5DCDE8C9739865AF9F6A6F94F717BB87340962A17C50ADAABE8A9C9E8183`.
Both states ran sequentially in this task's initially clean isolated worktree,
not the main checkout. The baseline was tested before implementing the warning;
no production files were temporarily reverted.

| Test-value evidence | Without warning | With warning |
| --- | --- | --- |
| `MSTestTestFrameworkContinuationTests.DiscoveryAndRunPublishExactSelectedNodes` | Executed: detected. One executed test failed at the expected output-device verification: expected once, actual zero; exit 2. Existing discovery/result assertions passed first. | Same assertion passed. Entire seven-test native-framework class passed on net462, net48, net10.0, net11.0, and net10.0-windows10.0.18362.0; 35 passed, zero failed/skipped. |
| Existing `MSTestRunSettingsTests` | No paired baseline run claimed. | Twelve tests on each of those five TFMs; 60 passed, zero failed/skipped. |
| Packed `ConfigurationSettingsTests` consumer | No old-package acceptance run claimed; missing-warning sensitivity is established by the unit comparison above. | Final selection: 12 executed/passed, zero failed/skipped, parent exit 0. Child configuration/discovery results and warning cardinality are asserted. Existing deliberate failure/inconclusive configuration cases retained their expected exits/results. |

Commands from the worktree root, using pinned SDK
`12.0.100-alpha.1.26571.102`:

- `.\build.cmd -projects test\UnitTests\MSTestAdapter.UnitTests\MSTestAdapter.UnitTests.csproj -c Debug -bl`
  - baseline and final builds exit 0, zero warnings/errors.
- `.\artifacts\bin\MSTestAdapter.UnitTests\Debug\net48\Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.exe --filter-uid Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.MSTestTestFrameworkContinuationTests.DiscoveryAndRunPublishExactSelectedNodes`
  - baseline exit 2 at the intended warning assertion, one failed test.
- `.\.dotnet\dotnet.exe msbuild src\MSTest\MSTest.TestAdapter\MSTest.TestAdapter.csproj /t:UpdateXlf -bl:artifacts\log\runsettings-localization.binlog -v:minimal`
  - exit 0; generated all 13 catalog entries, without hand-editing XLF.
- For each of the five TFMs above,
  `.\artifacts\bin\MSTestAdapter.UnitTests\Debug\<TFM>\Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.exe --treenode-filter "/*/*/MSTestTestFrameworkContinuationTests/*" --report-trx --results-directory artifacts\runsettings-unit-results\<TFM>`
  - exit 0, seven passed each. Repeated with
  `--treenode-filter "/*/*/MSTestRunSettingsTests/*"`: exit 0, twelve passed each.
- `.\build.cmd -pack -c Release -bl`
  - final exit 0, zero warnings/errors, package content/metadata validation passed.
- `.\build.cmd -projects test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj -c Release -bl`
  - exit 0 after adding the environment-only cases; no production/package changes
  after the successful pack.
- `.\.dotnet\dotnet.exe test --project test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj -c Release --no-build --no-ansi --no-progress -p:UsingDotNetTest=true -p:ArtifactsTestResultsDir=artifacts\runsettings-acceptance-final -- --filter "FullyQualifiedName~MSTest.Acceptance.IntegrationTests.ConfigurationSettingsTests" --show-test-results all`
  - exit 0, 12 passed. TRX:
  `artifacts\runsettings-acceptance-final\MSTest.Acceptance.IntegrationTests_net12.0_x64.trx`.

The fixture restored from the local Release shipping feed into its fresh,
run-specific `.packages` cache (verified in `obj\project.assets.json`).
`ConfigurationSettings.deps.json` resolves `MSTest.TestAdapter/5.0.0-dev`.
The executed net10.0 adapter DLL, Release producer output, and
`lib/net10.0/MSTest.TestAdapter.dll` inside the package all have SHA-256
`AEE422ACD6ABD7BCFA989B6AA077D8C69FAE353C45417B98D2650D8D39647668`.
Shipping package hashes:

| Package | SHA-256 |
| --- | --- |
| `MSTest.TestAdapter.5.0.0-dev.nupkg` | `D0575912217D028E61138E542146904F129609213410ACAFB2B37C7732F66BB8` |
| `MSTest.TestFramework.5.0.0-dev.nupkg` | `BF33764931316FA8D2F0128B4F4DDB44DFDFFF2B90DE429E73360F3C4AC442EF` |
| `Microsoft.Testing.Platform.3.0.0-dev.nupkg` | `E1F0077017D7FFA41BC44E4FB135876C083079AEEF00890AF0A57C4EE259A892` |

The actual packaged `ConfigurationSettings.exe --settings my.runsettings
--progress off --ansi off` rendered the complete warning and link with readable
terminal wrapping at 80 columns, followed by two passed tests and exit 0. This
plain-text transcript is preferable to a screenshot containing local paths.
ANSI-enabled and JSON-only terminal checks on the same retained consumer also
passed: two tests and exit 0 each, with the warning only for `--settings`.
No browser/report layout changes are involved; IDE presentation is unverified.
The source-generation variant was built by the fixture, not executed.

Corrected attempts, not red-phase evidence: the first changed-product build
required `UpdateXlf`; the first pack caught an incorrect test-helper name, which
was fixed before the successful pack; the first direct terminal invocation
used SDK-only `--no-ansi`/`--no-progress` options (exit 5), corrected to the
test-host options shown above.

### Localization gate

`python .github\scripts\test_check_localization.py`: 49 tests passed.
`python .github\scripts\check_localization.py`: exit 1, translation backlog
gate is not clean. Structural validation of the 13 changed adapter catalogs
reports zero findings. The new warning adds twelve unfinished non-Czech
translations generated by `UpdateXlf`; these require the translation pipeline.
Separately, PlatformServices already has 52 unfinished targets in the base
revision against a baseline allowance of four. That pre-existing backlog was
confirmed from `git show HEAD:<catalog>`, not attributed to this change.
No translations were fabricated, and the adapter project's zero baseline is
unchanged. The OneLocBuild template generates localization project metadata,
runs OneLocBuild with check-in PR creation enabled, and publishes localization
artifacts; it is separate from the catalog guard, which only validates checked-in
catalogs. The new resource must receive completed catalogs from the translation
pipeline before landing, after which the guard must be rerun. The independent
PlatformServices backlog remains outside this change.
Logs/patches are local ignored artifacts; concise evidence is preserved here.
Nothing was published to GitHub.
The task-retained generated consumer was removed after inspection; test results
and logs remain in ignored artifacts.

## Open questions

Scope is a reversible implementation assumption, not a commitment to deprecate
runsettings. No servicing/backport or downstream enablement is proposed.

## Follow-up: server request lifetime

2026-12-10, PR comment 4869799523: the per-framework warning flag is too narrow
for JSON-RPC server mode. `ServerTestHost` constructs a new framework for each
request, while `AddMSTest` closes over one `MSTestExtension` for the application
registration. Keep the warning atomic state keyed to that registration, and
exercise discovery followed by execution through one real server process. This
preserves one warning per application registration without suppressing warnings
from a distinct registration in the same process.

The test uses the real MTP server-mode client and a generated consumer restored
from `artifacts\packages\Release\Shipping`; its generated `NuGet.config` names
that exact local feed and its `.packages` cache is fresh per acceptance run. The
acceptance host is `net12.0|x64`; the generated consumer and server target
`net11.0`. Package IDs/versions are
`MSTest.TestAdapter/5.0.0-dev`, `MSTest.TestFramework/5.0.0-dev`, and
`Microsoft.Testing.Platform/3.0.0-dev`. The resolved
`MSTest.TestAdapter/5.0.0-dev` runtime assets are present in the generated
consumer's `project.assets.json` and `.deps.json`; the copied
`bin\Release\net11.0\MSTest.TestAdapter.dll` hash matches the DLL in the packed
adapter, and each `project.assets.json` package SHA-512 matches the exact
`MSTest.TestAdapter.5.0.0-dev.nupkg` used for its run. No visible UI changed;
IDE presentation is not exercised.

### Follow-up validation evidence

Pinned SDK: `12.0.100-alpha.1.26571.102`.

| State | Source/package evidence | Exact command and result |
| --- | --- | --- |
| Fixed | Head `c9768a15c0dfbd5d8ede209a7e52ed3419137d71` plus this change. `MSTest.TestAdapter.5.0.0-dev.nupkg` SHA-256 `E063E735A9332AD5517C85657BC2D7939CFC2C79E6D9051937699F0ADE9DF7F3`; `lib/net11.0/MSTest.TestAdapter.dll` and the generated consumer's copied DLL both SHA-256 `ECB419354C98500B8E9859FDD81E94C0F72BAA1F9A4217BEA0C9E03F6E322FA2`. | `.\build.cmd -pack -c Release -bl` — exit 0. `.\build.cmd -projects test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj -c Release -bl` — exit 0, zero warnings/errors. `.\artifacts\bin\MSTestAdapter.UnitTests\Debug\net10.0\Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.exe --filter-uid Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.MSTestTestFrameworkContinuationTests.DiscoveryAndRunPublishExactSelectedNodes` — exit 0, 1 passed. |
| Fixed, packed acceptance | Generated `project.assets.json` resolves `MSTest.TestAdapter/5.0.0-dev` for `net11.0`; its `deps.json` lists the adapter runtime assets and the copied DLL hash matches the packed DLL. | `.\.dotnet\dotnet.exe .\artifacts\bin\MSTest.Acceptance.IntegrationTests\Release\net12.0\MSTest.Acceptance.IntegrationTests.dll --list-tests --filter-uid MSTest.Acceptance.IntegrationTests.MtpServerClientAcceptanceTests.RunSettingsMigrationWarning_IsReportedOnceAcrossDiscoveryAndExecutionRequests` — exit 0, exactly 1 discovered. Execution command: `.\.dotnet\dotnet.exe .\artifacts\bin\MSTest.Acceptance.IntegrationTests\Release\net12.0\MSTest.Acceptance.IntegrationTests.dll --filter-uid MSTest.Acceptance.IntegrationTests.MtpServerClientAcceptanceTests.RunSettingsMigrationWarning_IsReportedOnceAcrossDiscoveryAndExecutionRequests --report-trx --report-trx-filename Q:\src\copilot-worktrees\testfx\dev-amauryleve-turbo-pancake\artifacts\TestResults\Release\runsettings-warning-green-5e2fba90ae554139abfe4179eb5ea19d\focused.trx --results-directory Q:\src\copilot-worktrees\testfx\dev-amauryleve-turbo-pancake\artifacts\TestResults\Release\runsettings-warning-green-5e2fba90ae554139abfe4179eb5ea19d --show-test-results all` — exit 0; TRX planned/selected/executed/passed `1/1/1/1`, failed/skipped `0/0`; server child exit 0. |
| Baseline behavior removal | Detached comparison at base `c9768a15c0dfbd5d8ede209a7e52ed3419137d71`, with only the new acceptance test file retained (same test-file SHA-256 `FFBE4D3F6814D8B1E7D2972C57470B9F791F5431CF243B26FA73034EADFF65C5` as green). The unchanged shipping feed was copied into the isolated worktree; only the adapter was repacked from baseline source. Baseline adapter package SHA-256 `14FF8B40259AF2790FECE56E4253C231FBCAA77AEF23045F6AF02ED662977204`; package DLL and generated consumer DLL both SHA-256 `A1B5DEB7B98329B7B876E8B62A758E6310F9CB1F4182B4855B8AE23C13D4A7E6`. | Baseline `.\build.cmd -pack -projects src\MSTest\MSTest.TestAdapter\MSTest.TestAdapter.csproj -c Release -bl` and `.\build.cmd -projects test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj -c Release -bl` both exited 0. Execution command: `& (Join-Path $red '.dotnet\dotnet.exe') (Join-Path $red 'artifacts\bin\MSTest.Acceptance.IntegrationTests\Release\net12.0\MSTest.Acceptance.IntegrationTests.dll') --filter-uid MSTest.Acceptance.IntegrationTests.MtpServerClientAcceptanceTests.RunSettingsMigrationWarning_IsReportedOnceAcrossDiscoveryAndExecutionRequests --report-trx --report-trx-filename $trx --results-directory $results --show-test-results all`, with `$red=Q:\src\copilot-comparisons\testfx-runsettings-warning-red-c9768a15` and unique `$results` under `artifacts\TestResults\Release`. One test executed in one server process and failed at the intended assertion: expected one warning, observed two; outer exit 2. This is the intended red-phase behavioral evidence. |

Two corrected setup attempts are not counted as behavioral evidence: the first
red run lacked the `NonShipping` feed required by the acceptance class initializer
and stopped before the test; after copying that feed, the test executed and
failed at the warning-count assertion. `dotnet test --project ... --list-tests
--filter ...` also passed a VSTest-style option unsupported by this MTP CLI;
direct invocation of the pinned acceptance host with `--list-tests
--filter-uid ...` discovered the exact test successfully.
Green/red TRX, execution logs, package assets, `.deps.json` files, and copied
adapter DLLs are retained under
`artifacts\TestResults\Release\runsettings-warning-counterfactual-4020681399234fb0acc58bda869f3e20`.
The generated `NuGet.config`, `project.nuget.cache`, and
`*.csproj.nuget.g.props`/`*.csproj.nuget.g.targets` files are retained there too.
Green TRX verification: `python .github\skills\testfx-acceptance-validation\scripts\verify_execution.py --trx artifacts\TestResults\Release\runsettings-warning-green-5e2fba90ae554139abfe4179eb5ea19d\focused.trx --expected-tests artifacts\TestResults\Release\runsettings-warning-green-5e2fba90ae554139abfe4179eb5ea19d\expected-tests.json --started-after 2026-12-10T11:11:01.9126385+00:00 --process-exit-code 0` — exit 0; planned/selected/executed/passed `1/1/1/1`, failed/skipped `0/0`.

The acceptance assembly retained method-level parallelization (32 workers); the
test owns its generated asset, process, and concurrent event queues. It adds no
shared test resource or scheduling declaration. Server initialization,
discovery, execution, exit, and shutdown are exercised in the same client
session; cancellation and timeout branches are not part of this warning-state
contract.
