# Timeout cancellation analyzer: research and decisions

## Problem and contract

MSTest cancels the test context token when a test times out. A test that ignores
the token can continue running after a non-cooperative timeout, or prevent a
cooperative timeout from completing. MSTEST0094 identifies timed test methods
that do not observe that token. It applies to positive method-level timeouts
and to a global timeout explicitly mirrored in analyzer configuration.

The adapter reads global `TestTimeout`/`timeout:test` at test execution; Roslyn
analyzers cannot infer those runtime settings from the compilation. The
`mstest_test_timeout` analyzer option is therefore a separate mirror, not an
automatic read of runsettings or `testconfig.json`. A method-level timeout
overrides the global setting. Runtime cancellation, test results, and public
framework APIs are unchanged.

MSTEST0049 and MSTEST0094 remain separate: MSTEST0049 identifies individual
calls that could receive a token and offers a fix; MSTEST0094 detects a timed
test that never observes its token. To avoid duplicate diagnostics,
MSTEST0094 defers to an applicable, unsuppressed MSTEST0049 diagnostic.

## Research and experiments

- The adapter's `TimeoutInfo` and `TestMethodInfo.Execution.Timeout.cs` confirm
  that both cooperative and non-cooperative timeouts signal the context token.
- `TestMethodInfo.ArgumentResolution.cs` injects the context token only into an
  omitted trailing token parameter. Data sources can explicitly supply other
  token values; an arbitrary `CancellationToken` is not proof of observation.
- The original deduplication hid MSTEST0094 when MSTEST0049 was suppressed.
  At `e44c162903fcdc55d5ecaa33d3254b72ba0f31d5`, the same 17 interaction
  cases executed with four intended failures: global/file configuration,
  pragma, and `SuppressMessage` suppression each produced no diagnostic.
  The suppression-aware implementation passed all 17 and the two related
  analyzer classes passed 69 tests on .NET 10.
- Review of the implementation found that non-trailing data parameters were
  incorrectly treated as injected tokens, `CancellationTokenSource` parameters
  were also treated as injected, and passing a null `TestContext` was treated
  as handing the test context to a helper. Before the fix, the seven-case
  focused selection executed four nested-call interaction cases successfully
  and failed all three regression cases because no MSTEST0094 diagnostic was
  reported (expected one).
- A second review found that `nameof(TestContext.CancellationToken)` was counted
  as token observation despite not evaluating the property. Its regression
  test executed and failed before excluding references inside `nameof`.
- Review of `f08fae4cf4b85b69239329a751e7e0e745c88e10` identified repeated
  traversal of nested linked-token-source arguments. Both callers already walk
  each expression's descendants, so the provenance check can leave argument
  traversal to those callers rather than recursively walking the same subtree.
  This avoids a mutable provenance cache and its invalidation when the set of
  token-carrying locals changes. With the new tests retained, the old analysis
  performed 27 lookups at four nested levels and 2,187 at eight; the respective
  bounds are 16 and 32. Diagnostic cases for unrelated and test tokens passed
  both before and after the change.
- The localization guard added on `main` allows 18 unfinished non-Czech
  analyzer targets. MSTEST0094 adds its title, message, and description in
  12 such catalogs, increasing the count to 54. This PR proposes raising only
  that project's baseline to 54 for reviewer approval; it does not fabricate
  translations or change the guard. OneLoc remains responsible for translating
  the new strings.
- A final review checked timeout detection, rule registration, suppression and
  overlap handling, and packaged-consumer assertions. It found no additional
  confirmed defect.
- At `1c3ce2a676c5ebb31a69d54518feeac139bf2343`, a real packaged consumer
  showed that `info` is not a valid analyzer-config severity; the compiler
  emitted `InvalidSeverityInAnalyzerConfig`. The valid spelling for an
  informational diagnostic is `suggestion`.
- A Windows x64 consumer using SDK `12.0.100-alpha.1.26570.125`, isolated
  package cache, and the shipping Debug packages tested category-wide and
  global `none` against `suggestion`, `warning`, `none`, and no explicit
  MSTEST0049 setting. SARIF showed exactly the applicable rule in all 16
  combinations. The package's default global configuration explicitly sets
  MSTEST0049 to `suggestion`, which takes precedence over bulk settings; when
  the consumer excludes the package's build configuration, bulk `none`
  suppresses MSTEST0049 unless it is explicitly re-enabled. An explicit
  `suggestion` overrides bulk suppression in both configurations.
- Follow-up review identified token values written through `out` or `ref` and
  read from arrays as potential false positives. At
  `ed8b2f14859c2161e193788f3aa2c0571cdda4f4`, with the new regression test
  file SHA-256 `560E6752AAC8020229F5CF2490B8E9DC0B709D176A61CD525C2906CA43201EB8`,
  all 20 cases executed: eight `out`/`ref` observations and two array reads
  produced unexpected MSTEST0094 diagnostics; ten preservation cases passed.
  The token-source array case already passed because its `Token` member uses
  the existing unknown-provenance fallback.
- The first `out`/`ref` fix treated every read of a written local as possible
  observation when a method contained a `try`. Three retained cases showed
  that an unrelated read before the write, including the input to the writing
  call, could then hide MSTEST0094. The refined fallback preserves that order
  when it is safe; loops, gotos, exception filters, and uncertain aliases or
  captures still use conservative handling.

## Alternatives and decision

Leaving the existing MSTEST0049 rule alone misses blocking work or explicitly
unrelated tokens. Reporting both diagnostics for the same unflowed call creates
duplicate guidance. Retaining separate rules with suppression-aware deduplication
preserves the distinct method-level and call-site contracts.

The analysis is intentionally conservative about token values supplied by
helpers or stored in fields, whose provenance may not be available locally.
A trailing by-value `CancellationToken` parameter is assumed injected, even
though a data source can explicitly supply it. Passing a non-null
`TestContext` to a helper is considered observation, while known unrelated or
null values must not be.

For `out`/`ref` writes, treating every use of a local as unknown would also
retroactively count earlier unrelated reads, or the input to the writing call.
The proposed fix reuses Roslyn control flow to track possibly replaced values
after a call and through branches and loops; uncertain control flow remains
conservative. In exception regions, a read cannot result from a later `ref` or
`out` write when the relevant execution order is known. An array-element read
has unknown provenance, like a field, while an assignment or `out` target alone
is not an observation.

## Validation and demonstration

The feature ships in `MSTest.Analyzers` as a Roslyn analyzer, not as a change to
the test host protocol. The producer is the shipping `MSTest.Analyzers` package
and its `analyzers/dotnet/cs/MSTest.Analyzers.dll`; the consumer is a C#
project compiled with the repository-pinned SDK and the matching shipping
`MSTest.TestFramework` package. Roslyn loads the analyzer during compilation;
there is no test-host handshake, runner lifecycle change, or downstream
component rollout. The intended branch is `main`.

| Requirement | Packaged consumer evidence | Surface |
| --- | --- | --- |
| Explicit positive timeout and unrelated tokens | `PackagedTimeoutAnalyzer_ReportsApplicableRule` asserts the rule and source file for each diagnostic. | Compiler diagnostics; IDE presentation is not exercised. |
| Global timeout | The same test independently exercises `.editorconfig` and `CompilerVisibleProperty`; an absent mirror does not trigger the rule. | Compiler diagnostics; runtime configuration remains separately configured. |
| MSTEST0049 interaction | The same test verifies call-site deferral and fallback when MSTEST0049 is suppressed, plus the absence of a diagnostic for an observed token. | Compiler diagnostics; the unit-level interaction tests additionally exercise the code fix. |
| Severity precedence | `PackagedTimeoutAnalyzer_RespectsBulkSeverityPrecedence` exercises both bulk settings with the packaged default and with that configuration excluded, including an explicit `suggestion` override. | Compiler SARIF, including informational diagnostics omitted from ordinary build output. |

The acceptance cases use independent generated assets and package caches,
verify the package identities and hashes, and compare the restored analyzer
DLL with the shipping package. No live IDE surface is needed to exercise the
compiler contract; rendering in an IDE remains unverified.

The following earlier feature validation used
`e44c162903fcdc55d5ecaa33d3254b72ba0f31d5` plus the review patch (SHA-256
`7F34AC502BAA17E53CBDADDF3C3950D65FCB75FEFB6E4338E991C20C913FD7D2`).
The repository SDK was `12.0.100-alpha.1.26570.125` on Windows x64. The
shipping packages consumed by the tests were:

| Package | SHA-256 |
| --- | --- |
| `MSTest.Analyzers.5.0.0-dev.nupkg` | `23559C1068D3A3046D5CDC78CA65BE82BF8155E9C28AC3B22AB12F63B740DFA7` |
| `MSTest.TestFramework.5.0.0-dev.nupkg` | `384D7947BF4DE66B7B199A18F69132E17821744D010DF619A9DEF943FF25135D` |

Each generated consumer restored to its own cache; its resolved package hashes
matched the shipping packages. The restored analyzer DLL had SHA-256
`1F67C169D32EFCB83537E6B3096957B9852D416239BD361D5386B37926B71F53`.
A consumer binlog shows that DLL as a `Csc` analyzer input. The consumer
targeted `net11.0`; its outer acceptance host targeted `net12.0`.

The following commands ran from the repository root with the repository-local
SDK on `PATH`. `$results` was a separate, initially empty results directory
for each run.

```powershell
.\build.cmd -pack -c Release -bl

.\.dotnet\dotnet.exe build test\UnitTests\MSTest.Analyzers.UnitTests\MSTest.Analyzers.UnitTests.csproj -c Debug -f net10.0 --no-restore -v:q -nologo "-bl:$results\build.binlog"

.\.dotnet\dotnet.exe artifacts\bin\MSTest.Analyzers.UnitTests\Debug\net10.0\MSTest.Analyzers.UnitTests.dll --filter 'FullyQualifiedName~TestWithTimeoutShouldObserveCancellationTokenAnalyzerTests|FullyQualifiedName~FlowTestContextCancellationTokenAnalyzerTests' --report-trx --results-directory $results --minimum-expected-tests 75 --progress off

.\.dotnet\dotnet.exe artifacts\bin\MSTest.Analyzers.UnitTests\Debug\net10.0\MSTest.Analyzers.UnitTests.dll --report-trx --results-directory $results --minimum-expected-tests 3200 --progress off

.\.dotnet\dotnet.exe artifacts\bin\MSTest.Acceptance.IntegrationTests\Release\net12.0\MSTest.Acceptance.IntegrationTests.dll --list-tests text --filter 'FullyQualifiedName~AnalyzersTests.PackagedTimeoutAnalyzer_ReportsApplicableRule'

.\.dotnet\dotnet.exe artifacts\bin\MSTest.Acceptance.IntegrationTests\Release\net12.0\MSTest.Acceptance.IntegrationTests.dll --filter 'FullyQualifiedName~AnalyzersTests.PackagedTimeoutAnalyzer_ReportsApplicableRule' --report-trx --results-directory $results --show-test-results all --minimum-expected-tests 4 --progress off
```

Pack and build exited 0 without warnings or errors. The two related analyzer
classes executed and passed 75 tests. The full analyzer run exited 0 with
3,285 passed and one Unix-only test skipped; its `TEMP` and `TMP` were
isolated for that retry. An earlier full run had 3,284 passes, the same skip,
and one `UnauthorizedAccessException` while a pre-existing
`GlobalConfigGeneratorContinuationTests` case deleted an analyzer DLL. Its
class recheck and the full retry passed; the initial cleanup failure's cause
was not established.

The acceptance discovery and run each selected the four named cases in the
matrix above: `AttributeTimeout`, `GlobalAnalyzerConfig`,
`GlobalMSBuildProperty`, and `GlobalTimeoutWithSuppressedFlowRule`. All four
executed and passed, with no skips; the execution verifier also passed. As an
accessible demonstration, the attribute case produced these actual compiler
messages (paths and documentation links omitted):

```text
Unflowed.cs(8,43): warning MSTEST0049: Consider using the overload that accepts a CancellationToken and pass 'TestContext.CancellationToken'
ExplicitTimeout.cs(7,17): warning MSTEST0094: Test method 'ExplicitTimeout' has a timeout but never observes the test cancellation token
Unrelated.cs(8,23): warning MSTEST0094: Test method 'Unrelated' has a timeout but never observes the test cancellation token
```

The global cases additionally reported `GlobalTimeout`; suppressing MSTEST0049
changed the unflowed call to an MSTEST0094 diagnostic. The observed-token case
produced neither rule. The text transcript is more useful here than a screenshot
of the same compiler output; live IDE rendering remains a separate gap.

For packaged-feature sensitivity, an isolated clone retained the identical
acceptance source (SHA-256
`B4B81549CC165E1B9F24B855CC58CBEE6AABA92FAC809AB6CF7CA68240420E01`)
and review patch. A buildable mutation made MSTEST0094 register its operation
action only when the compilation's assembly name is null, disabling the rule
for these ordinary consumers. The mutation patch had SHA-256
`C6C76D97EAF415F71D72502D77BAFC711F11650F06E88DD85D231791BDC08EE5`;
this is a behavior-removal comparison, not a pristine baseline.

The clone used its own SDK, build outputs, and NuGet cache. After packing, the
acceptance project was built and the same discovery and execution commands
above were run from the clone, with `RestoreAdditionalProjectFallbackFolders`
removed from the acceptance process environment. The pack and acceptance build
exited 0. Discovery found the same four cases; all four executed and failed
their diagnostic-count assertions, with zero skipped and outer exit 2. Their
consumer builds all succeeded. The attribute case expected three diagnostics
and found only MSTEST0049; the two global configuration cases expected four
and found only MSTEST0049; the suppressed-flow case expected four and found
none. With the actual implementation, the same four cases passed.

The red-phase `MSTest.Analyzers.5.0.0-dev.nupkg` SHA-256 was
`BF2F0244D24C4BEAE5983815453F25C83ED7738D418617D078C2F6195413BC43`;
`MSTest.TestFramework.5.0.0-dev.nupkg` was
`A45798C0538FAD77DBE3FEA33CE64B073A07274F52BAE877D06C6B77EBCCB321`.
Each red consumer's restored package hashes matched these packages, and each
binlog recorded the mutated DLL (SHA-256
`ECC96DB97F7D33811D330BAA202EA11A1EFD4B3512B37CD91DB4219E19F454E9`)
as an executed `Csc` analyzer input. An earlier comparison run inherited a
shared NuGet fallback and loaded different analyzer bits; it was discarded as
evidence. The initial isolated pack also needed a missing `PackageDownload`
file staged in the clone cache and the clone's origin URL corrected before it
could succeed.

For the suppression fix, the same 17 interaction cases executed against
`e44c162903fcdc55d5ecaa33d3254b72ba0f31d5` with the tests retained: four
failed because the expected MSTEST0094 diagnostic was missing. All 17 passed
after the fix. For the first review fixes, seven retained cases executed:
three missing-diagnostic assertions failed before the fix, and all seven
passed afterward. The `nameof` regression likewise failed before the second
fix and passed afterward. These are behavioral assertion failures, not build
failures.

### Follow-up review fixes

The follow-up validation used
`1c3ce2a676c5ebb31a69d54518feeac139bf2343` plus a source-and-test-only
patch with SHA-256
`D1B1408667BCB350E5FF98BBAA44E57639A269F52348F6AAD51A2D0F654F160E`.
The hash excludes this decision record and is reproducible from the raw
`git diff` bytes, before or after committing the changes:

```powershell
python -c "import hashlib,subprocess; print(hashlib.sha256(subprocess.check_output(['git','--no-pager','diff','--binary','--no-ext-diff','--no-color','1c3ce2a676c5ebb31a69d54518feeac139bf2343','--',r'src\MSTest\MSTest.Analyzers\TestWithTimeoutShouldObserveCancellationTokenAnalyzer.cs',r'test\UnitTests\MSTest.Analyzers.UnitTests\TestWithTimeoutShouldObserveCancellationTokenAnalyzerTests.cs',r'test\IntegrationTests\MSTest.Acceptance.IntegrationTests\AnalyzersTests.cs'])).hexdigest().upper())"
```

`out TestContext` is write-only and does not count as observation; `ref`
remains a possible observation. The analyzer tracks definite overwrites of an
injected token through control flow. To avoid false positives, it remains
conservative for exception regions, ref/out aliases, captured parameters, and
tuple assignment targets that may replace the token. Tuple reads on the
right-hand side remain analyzable.

The commands below ran on Windows x64 from the repository root with the local
SDK on `PATH`. Each `$results` and `$binlog` was a distinct output path. The
unit and acceptance builds exited 0 with no warnings or errors. The first
parallel Release pack failed with `MSB3026` because an MSBuild fixture file was
in use; the shown single-node retry exited 0 with no warnings or errors.

```powershell
.\build.cmd -pack -c Release '-mt:$false' '/m:1' "/bl:$binlog"
.\.dotnet\dotnet.exe build test\UnitTests\MSTest.Analyzers.UnitTests\MSTest.Analyzers.UnitTests.csproj -c Debug -f net10.0 --no-restore -v:q -nologo "-bl:$binlog"
.\.dotnet\dotnet.exe build test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj -c Release -f net12.0 --no-restore -v:q -nologo -m:1 "-bl:$binlog"

$unitFilter = 'FullyQualifiedName~Timeout_OverwrittenTokenParameter_Reports|FullyQualifiedName~Timeout_TokenParameterMayStillBeObserved_DoesNotReport|FullyQualifiedName~Timeout_OutTestContextDoesNotObserveCancellation_Reports|FullyQualifiedName~Timeout_RefTestContextPassedToHelper_DoesNotReport'
.\.dotnet\dotnet.exe artifacts\bin\MSTest.Analyzers.UnitTests\Debug\net10.0\MSTest.Analyzers.UnitTests.dll --filter $unitFilter --report-trx --results-directory $results --show-test-results all --minimum-expected-tests 17 --progress off
.\.dotnet\dotnet.exe artifacts\bin\MSTest.Analyzers.UnitTests\Debug\net10.0\MSTest.Analyzers.UnitTests.dll --filter 'FullyQualifiedName~TestWithTimeoutShouldObserveCancellationTokenAnalyzerTests|FullyQualifiedName~FlowTestContextCancellationTokenAnalyzerTests' --report-trx --results-directory $results --minimum-expected-tests 102 --progress off

$acceptanceFilter = 'FullyQualifiedName~AnalyzersTests.PackagedTimeoutAnalyzer_'
.\.dotnet\dotnet.exe artifacts\bin\MSTest.Acceptance.IntegrationTests\Release\net12.0\MSTest.Acceptance.IntegrationTests.dll --list-tests text --filter $acceptanceFilter
.\.dotnet\dotnet.exe artifacts\bin\MSTest.Acceptance.IntegrationTests\Release\net12.0\MSTest.Acceptance.IntegrationTests.dll --filter $acceptanceFilter --report-trx --results-directory $results --show-test-results all --minimum-expected-tests 10 --progress off
```

The focused unit selection executed 17 cases, all passed, none skipped
(exit 0). Its identities are the seven overwrite rows (`None`, `Default`,
`UnrelatedSource`, `CopiedAfterOverwrite`, `DeconstructedAfterOverwrite`,
`BothBranches`, `OverwriteInsideLoop`), seven possible-observation rows
(`ReadBeforeOverwrite`, `OneBranch`, `GotoSkipsOverwrite`,
`PossibleReplacement`, `CapturedReplacement`, `LoopPossibleReplacement`,
`TupleReplacement`), two out-context rows (`DeclaredLocal`, `OutDeclaration`),
and `Timeout_RefTestContextPassedToHelper_DoesNotReport`. The broader
MSTEST0094/MSTEST0049 selection passed 102/102, with no skips (exit 0).

The same focused unit runner, with the actual pre-fix analyzer from
`1c3ce2a676c5ebb31a69d54518feeac139bf2343` in an isolated output layout,
executed all 17: nine failed with an expected-one/actual-zero diagnostic count,
eight passed, and none skipped (exit 2). A separate intermediate analyzer that
tracked simple assignments but not tuple replacements produced an unwanted
MSTEST0094 for `TupleReplacement`: one failed, 16 passed, none skipped (exit 2).
The identical unit runner DLL SHA-256 was
`B3D9726F3ED4BE7FA690641962CC8A8191CE06165D15D936964F336200397C31`;
the intermediate Debug analyzer DLL SHA-256 was
`C9ADE55DD9B605612ED3BB1ABFB97A51C790191554CAB4B7B0DA9DDC07289B1B`.

The acceptance discovery and execution selected the four timeout cases above
and six severity cases: `CategoryPackageDefault`, `GlobalPackageDefault`,
`CategoryBulkSuppressesFlow`, `GlobalBulkSuppressesFlow`,
`CategorySuggestionOverridesBulk`, and `GlobalSuggestionOverridesBulk`. All
ten passed with no skips (exit 0), and the execution verifier confirmed the
planned identities. The same runner DLL (SHA-256
`30CA1B374AA06535ACC8452CFB495D16106382B7FC3990528FDE98CE7EAE25C7`)
and selection were used with each separately packed comparison:

| Consumer package state | Passed | Failed | Intended assertion failure |
| --- | ---: | ---: | --- |
| Follow-up fix | 10 | 0 | None; exit 0. |
| Actual pre-fix analyzer | 6 | 4 | Four timeout cases lacked the `OutContext` and `OverwrittenToken` diagnostics; exit 2. |
| Intermediate tuple-fault analyzer | 6 | 4 | Four timeout cases saw an additional `TupleReplacement` diagnostic; exit 2. |
| Feature-disabled mutation described above | 4 | 6 | Four timeout cases and two bulk-suppression cases lacked MSTEST0094; exit 2. This is not a pristine baseline. |

No cases were skipped, and all 40 child consumer builds succeeded. The runs
deliberately inherited a conflicting NuGet fallback cache; each generated
consumer cleared the fallback, restored to its own cache, and used the package
hashes below. Its `project.assets.json`, package files and analyzer DLL were
checked independently; representative consumer binlogs recorded the matching
DLL as an executed `Csc` analyzer input. Package IDs and versions were
`MSTest.Analyzers` and `MSTest.TestFramework` `5.0.0-dev`.

| Package state | Analyzer package SHA-256 | Framework package SHA-256 | Analyzer DLL SHA-256 |
| --- | --- | --- | --- |
| Follow-up fix | `B5C4F59A2E1BAAB3DF61E063F2EBA27C5A72CE03235D0123D9437314EBDAE72B` | `66017C58488CF6304ABC377E46916F7F93DED029D3C2AD4FDEFA4F9F04BA7D81` | `FB05AF5333553E561187C8D721B0B1F1273D1C2A1394A6C45D7E9F5CA0A55934` |
| Actual pre-fix | `D50D6AF88F597046AFBCA83CE53DD6EAB38AFC31AE7B209AC9130DC4BCE367AA` | `33336DA402C47D18DBF26B6A43BB4B755298B1136AF6FCBD0527F3168D2B17F7` | `3EF7E3DB9A0D8DD80EED8EE4A5D7C52061296B11AC69C8A48588169BB50912BB` |
| Intermediate tuple fault | `65382F62F94702145DE74F836FDB6F63007040C450F6BB487BBB51FECE65E1CE` | `BC9B7E5A754129112791CE74F0FA7FC66C39E9E1AEF474B1C8688FC7395A2180` | `FB1F1CAF06EFC51E0BBB01DCE80B14D6C013E9C7C6D3786E66CA20DADF173073` |
| Feature-disabled mutation | `BF2F0244D24C4BEAE5983815453F25C83ED7738D418617D078C2F6195413BC43` | `A45798C0538FAD77DBE3FEA33CE64B073A07274F52BAE877D06C6B77EBCCB321` | `ECC96DB97F7D33811D330BAA202EA11A1EFD4B3512B37CD91DB4219E19F454E9` |

Both test assemblies ran with 32 method-level workers. Each new acceptance row
creates its own `TempDirectory` and package cache; no new assembly-wide
serialization or process-global environment mutation is needed. The default
Linux Release CI configuration includes both projects in `NonWindowsTests.slnf`
and runs that solution when product changes are selected and tests are not
skipped. A CI run for the final revision has not been inspected.

### Ref/out and array review fixes

The comparison used base `ed8b2f14859c2161e193788f3aa2c0571cdda4f4`,
the final analyzer patch SHA-256
`E66CC6E10003BC07C498547828E435BF93441B70E91A9716B1DDE8DAC1A9870A`,
and unit-test source SHA-256
`35CFDF4F48F9CC2BA2EBC3C23F0B1BC487E53937F0D533EACEAC616AF6C2C815`.
With those same 27 cases, the first version of the review fix (patch SHA-256
`BDF3D154545E8EB2E3130086149198152CC236DD5D4FA8849359B2569E6EA9CE`)
executed 24 passing and three failing cases, with no skips and exit 2. The
failures were the missing diagnostics for `RefUnrelatedTokenAfterTry`,
`ReadBeforeOutAfterTry`, and `OtherArgumentReadBeforeOutAfterTry`. The final
fix passed all 27, including the loop, goto, and exception-filter cases, and
the broader two-rule selection passed 133/133 with no skips.

For the packaged comparison, the acceptance source SHA-256 was
`206A90BEB019C557778FE7C18CAA3C25F3622BD33DE79858585B2E24DCB0D855`
in both states. The four named timeout cases executed against the actual
pre-fix package and failed their diagnostic-count assertions because
`OutObserved`, `RefObserved`, and `ArrayObserved` produced extra MSTEST0094
diagnostics: 0 passed, 4 failed, 0 skipped, exit 2. The same four cases passed
with the final package, as did the six severity-precedence cases; each
selection's execution verifier confirmed its exact identities and counts.
All child consumer builds succeeded. A post-run script initially failed to
find the passing consumers in console output; their paths were recovered from
the passing TRX output and their package provenance was then verified.

| State | Analyzer package SHA-256 | Framework package SHA-256 | Analyzer DLL SHA-256 |
| --- | --- | --- | --- |
| Pre-fix | `9323D37DC8AB2DF8CB18A3504E1335D9CF9EA231BF481F29A3E5233D1B047727` | `D6AAB06F6C9B3FDD8B80B132FE90274256A122D4F02ACE77A723F287EB8FECEE` | `038C5458148E5731AE7EA1CFEDCA7C3A73B95EC71ED4A46AD2661C59C337D33D` |
| Final fix | `8C51DF2932F308C623EA4F72A28C3D8CB820A13143FC3EECBFAD401E089DDA70` | `D6AAB06F6C9B3FDD8B80B132FE90274256A122D4F02ACE77A723F287EB8FECEE` | `C4DE55D4D78571901A588836B46B8A9CC04804235867EBE6D5B48D41459C8136` |

Each of the eight timeout consumers used a separate package cache; its package
and DLL hashes matched its shipping state, and its binlog recorded that DLL as
an executed `Csc` analyzer input. The consumer targeted `net11.0`; the outer
acceptance host targeted `net12.0`. Windows x64 used repository SDK
`12.0.100-alpha.1.26570.125`. The pre-fix state was packed with the full
Release pack command above. After restoring the final source, the changed
shipping package was rebuilt with the repository script and the unchanged
framework package was retained:

```powershell
.\build.cmd -pack -c Release -projects 'src\MSTest\MSTest.Analyzers.Package\MSTest.Analyzers.Package.csproj' '-mt:$false' '/m:1' "/bl:$binlog"
.\.dotnet\dotnet.exe build test\UnitTests\MSTest.Analyzers.UnitTests\MSTest.Analyzers.UnitTests.csproj -c Debug -f net10.0 --no-restore -v:q -nologo -m:1 "-bl:$binlog"
.\.dotnet\dotnet.exe artifacts\bin\MSTest.Analyzers.UnitTests\Debug\net10.0\MSTest.Analyzers.UnitTests.dll --filter 'FullyQualifiedName~TestWithTimeoutShouldObserveCancellationTokenAnalyzerTests|FullyQualifiedName~FlowTestContextCancellationTokenAnalyzerTests' --report-trx --results-directory $results --show-test-results failed --minimum-expected-tests 133 --progress off
.\.dotnet\dotnet.exe build test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj -c Release -f net12.0 --no-restore -v:q -nologo -m:1 "-bl:$binlog"
.\.dotnet\dotnet.exe artifacts\bin\MSTest.Acceptance.IntegrationTests\Release\net12.0\MSTest.Acceptance.IntegrationTests.dll --filter 'FullyQualifiedName~AnalyzersTests.PackagedTimeoutAnalyzer_ReportsApplicableRule' --report-trx --results-directory $results --show-test-results all --minimum-expected-tests 4 --progress off
.\.dotnet\dotnet.exe artifacts\bin\MSTest.Acceptance.IntegrationTests\Release\net12.0\MSTest.Acceptance.IntegrationTests.dll --filter 'FullyQualifiedName~AnalyzersTests.PackagedTimeoutAnalyzer_RespectsBulkSeverityPrecedence' --report-trx --results-directory $results --show-test-results failed --minimum-expected-tests 6 --progress off
```

Pack, builds, and final test runs exited 0 without build warnings or errors.
Both test assemblies used 32 method-level workers; generated consumers and
caches were isolated per case. The four- and eight-level nested-token
provenance bounds also passed. IDE presentation and CI on the eventual
published head remain unverified.

### Bounded nested-token traversal

The comparison used Windows x64, SDK `12.0.100-alpha.1.26570.125`, and the
published analyzer at `f08fae4cf4b85b69239329a751e7e0e745c88e10`. The retained
test-only patch had SHA-256
`82BBB57A785A42FBCAE0B26BF1AD6F51965B69AFDF630B03CEF693837B4ED96C`;
the fixed source-and-test patch had SHA-256
`00A58E3CBC88AC31B4B668882EE54EE95D8B163E3C0280DF3C9B266D71D92908`.
The test source had the same SHA-256
`5070B5454E86D26F498535C119C6E04DFA4608E9A330D23F8DE7B7041B294FAA`
in both states. Each build output was copied to a separate test layout before
execution; the runs used distinct results directories.

```powershell
.\.dotnet\dotnet.exe build test\UnitTests\MSTest.Analyzers.UnitTests\MSTest.Analyzers.UnitTests.csproj -c Debug -f net10.0 --no-restore -v:q -nologo -m:1 "-bl:$binlog"
$filter = 'FullyQualifiedName~NestedUnrelatedLinkedTokenSources_ProvenanceWorkIsBounded|FullyQualifiedName~Timeout_NestedLinkedTokenSources_RespectTokenOrigin'
.\.dotnet\dotnet.exe "$layout\MSTest.Analyzers.UnitTests.dll" --filter $filter --report-trx --results-directory $results --show-test-results all --minimum-expected-tests 4 --progress off
.\.dotnet\dotnet.exe "$layout\MSTest.Analyzers.UnitTests.dll" --filter 'FullyQualifiedName~TestWithTimeoutShouldObserveCancellationTokenAnalyzerTests|FullyQualifiedName~FlowTestContextCancellationTokenAnalyzerTests' --report-trx --results-directory $results --minimum-expected-tests 106 --progress off
.\.dotnet\dotnet.exe build test\UnitTests\MSTest.Analyzers.UnitTests\MSTest.Analyzers.UnitTests.csproj -c Debug -f net472 --no-restore -v:q -nologo -m:1 "-bl:$binlog"
.\artifacts\bin\MSTest.Analyzers.UnitTests\Debug\net472\MSTest.Analyzers.UnitTests.exe --filter $filter --report-trx --results-directory $results --show-test-results all --minimum-expected-tests 4 --progress off
```

In the old state, both `NestedUnrelatedLinkedTokenSources_ProvenanceWorkIsBounded`
rows failed their lookup bounds; the two
`Timeout_NestedLinkedTokenSources_RespectTokenOrigin` rows passed. Four cases
executed, two passed, two failed, none skipped; exit 2. In the fixed state, all
four passed on .NET 10 and .NET Framework 4.7.2; each run exited 0 with no
skips. The related MSTEST0094/MSTEST0049 selection passed 106/106 on .NET 10
(exit 0). All three builds exited 0 with no warnings. The isolated test layouts
contained analyzer DLLs with SHA-256
`DABD69F186BB474E754BC4DE90FE8C5D73171426B55042BCA27B52A1EC8037FC`
before and
`7085A44D5F99EF8159B777F5EC503C0EAAADF09B8232991F064F96B8EE05B0ED`
after the fix.

The lookup test bounds this specific nested-argument provenance traversal, not
the total runtime of all analyzer operations. Each case creates its own Roslyn
workspace, analysis instance, and counting comparer; the tests ran with 32
method-level workers without changing shared process state.

### Merged-source review validation

The following ran on Windows x64 with SDK `12.0.100-alpha.1.26570.125`, after
merging `main` at source commit `65c42657fb7423c08c0ee51aa148795cc7964574`.
Only the documentation and proposed localization-baseline edits were
uncommitted; neither changes the packaged analyzer or its tests. The Release
pack exited 0 with no warnings or errors. `$binlog` is a new file, and `$temp`
and each `$results` designate distinct, initially empty directories.

```powershell
.\eng\build.ps1 -configuration Release -build -pack "/bl:$binlog"
$env:DOTNET_ROOT = (Resolve-Path '.\.dotnet').Path
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
$env:TEMP = $temp
$env:TMP = $temp
$env:Microsoft_Testing_TestInfrastructure_TempDirectory_Cleanup = '0'
$unitFilter = 'FullyQualifiedName~TestWithTimeoutShouldObserveCancellationTokenAnalyzerTests|FullyQualifiedName~FlowTestContextCancellationTokenAnalyzerTests'
$boundedFilter = 'FullyQualifiedName~NestedUnrelatedLinkedTokenSources_ProvenanceWorkIsBounded|FullyQualifiedName~Timeout_NestedLinkedTokenSources_RespectTokenOrigin'
$acceptanceFilter = 'FullyQualifiedName~AnalyzersTests.PackagedTimeoutAnalyzer_'
.\.dotnet\dotnet.exe artifacts\bin\MSTest.Analyzers.UnitTests\Release\net10.0\MSTest.Analyzers.UnitTests.dll --filter $unitFilter --report-trx --results-directory $results --show-test-results all --minimum-expected-tests 106 --progress off
.\artifacts\bin\MSTest.Analyzers.UnitTests\Release\net472\MSTest.Analyzers.UnitTests.exe --filter $boundedFilter --report-trx --results-directory $results --show-test-results all --minimum-expected-tests 4 --progress off
.\.dotnet\dotnet.exe artifacts\bin\MSTest.Acceptance.IntegrationTests\Release\net12.0\MSTest.Acceptance.IntegrationTests.dll --list-tests text --filter $acceptanceFilter
.\.dotnet\dotnet.exe artifacts\bin\MSTest.Acceptance.IntegrationTests\Release\net12.0\MSTest.Acceptance.IntegrationTests.dll --filter $acceptanceFilter --report-trx --results-directory $results --show-test-results all --minimum-expected-tests 10 --progress off
python .github\scripts\test_check_localization.py
python .github\scripts\check_localization.py
```

The .NET 10 selection executed 106 cases: 84 MSTEST0094 and 22 MSTEST0049;
all passed, none skipped, exit 0. The four bounded-traversal and token-origin
cases passed on .NET Framework 4.7.2, none skipped, exit 0. Acceptance discovery
and execution matched the ten planned timeout and severity cases listed above:
all ten passed, none skipped, exit 0. The `net12.0` acceptance host compiled
`net11.0` consumers, each with its own package cache. All ten restored analyzer
DLLs matched the freshly packed DLL SHA-256
`C6736EDD65DCB8B64E253EA08783B6698DA036CE5A5F936B78C0FA166D66744C`;
representative normal, suppressed-flow, and bulk-suppression build logs show
that DLL as a `Csc` analyzer input. The shipping package SHA-256 values were:

| Package | SHA-256 |
| --- | --- |
| `MSTest.Analyzers.5.0.0-dev.nupkg` | `9EAC6E7DEE75C208EAFFA4B6804CB4F83932B2EBE48E6F24AB2730C4AF7709FC` |
| `MSTest.TestFramework.5.0.0-dev.nupkg` | `9A2F322CFC0FCC64663903C3EC338CC5053C797144CA5F544D03964BA6D7F989` |

With the proposed analyzer baseline increase from 18 to 54, the localization
guard checked 364 catalogs and exited 0; its 49 self-tests also passed, exit 0.
The increase is a request for review, not evidence that translations have been
completed or that maintainers have approved the additional backlog.

## Open questions

IDE rendering and non-Windows execution have not been verified locally. Release
branch servicing or backports have not been requested or validated; the
maintainers owning the feature should decide those before any downstream rollout.
