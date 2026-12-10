# Runsettings migration warning

## Problem and contract

Encourage MSTest users on Microsoft.Testing.Platform (MTP) to use `testconfig.json`
without removing runsettings support or turning successful runs into failures.
The initial, deliberately conservative scope is an explicit `--settings` option,
including that option supplied through JSON command-line configuration. VSTest
and other frameworks using VSTestBridge are unchanged: JSON is not a universal
replacement for their configuration. Environment-only XML is excluded because
clients can inject it without the user choosing a runsettings file.

Emit one localized warning per native MSTest framework instance, during its first
discovery or execution request with `--settings`. Use the existing MTP diagnostic
output path, not a discovery validation error. Do not change settings precedence,
test selection, result identities, cancellation, or exit-code policy. Existing
invalid-file validation remains authoritative. No new public API or protocol,
dependency change, handshake, or downstream rollout is required.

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
Choose an advisory native-MSTest runtime warning, once per framework lifetime,
only for explicit `--settings`. Do not call the format deprecated or announce a
removal date. Reconsider environment-file support separately if there is evidence
of an actionable user-authored path distinguishable from client-injected XML.

## Validation and demonstration

| Requirement / risk | Automated consumer evidence | Rendered check / gap |
| --- | --- | --- |
| Explicit settings produce one actionable warning without failing | `ConfigurationSettingsTests.TestConfigJson_AndRunSettingsWithoutMstest_OverrideRunConfigration`: packed adapter, exit 0, two passing tests, exactly one complete warning, on net462/net10.0/net11.0. | Actual packed net10.0 host inspected in an 80-column terminal. |
| JSON alone stays quiet and retains results | `ConfigurationSettingsTests.TestConfigJson_WithoutRunSettings_BuildSuccess`: exit 0, two passing tests, no migration warning, on the same three TFMs. | Same terminal surface. |
| Client-injected XML does not create migration noise | `EnvironmentOnlyRunSettingsDoNotShowMigrationWarning(True/False)`: inline XML and environment file path, exit 0, two passing tests each, no migration warning. | No separate layout change. |
| Discovery also nudges users | Focused `--list-tests` consumer case; both test names remain discoverable. | Terminal discovery output. |
| Repeated requests do not repeat the warning | Native framework harness: discovery followed by execution, one warning. | Nonvisual cardinality contract. |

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
No translations were fabricated. As an approved addition, the
`src/MSTest/MSTest.TestAdapter` unfinished-target baseline was raised from 0 to
12 to cover exactly the new resource's non-Czech catalogs; the PlatformServices
allowance was left unchanged because that backlog also fails on `main`.
Logs/patches are local ignored artifacts; concise evidence is preserved here.
Nothing was published to GitHub.
The task-retained generated consumer was removed after inspection; test results
and logs remain in ignored artifacts.

## Open questions

Scope is a reversible implementation assumption, not a commitment to deprecate
runsettings. No servicing/backport or downstream enablement is proposed.
The OneLoc translation pipeline completes the new resource's translations after
merge, as for other new strings; the reviewed baseline can then be lowered.
