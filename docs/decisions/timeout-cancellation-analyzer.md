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
- A final review checked timeout detection, rule registration, suppression and
  overlap handling, and packaged-consumer assertions. It found no additional
  confirmed defect.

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

The acceptance cases use independent generated assets and package caches,
verify the package identities and hashes, and compare the restored analyzer
DLL with the shipping package. No live IDE surface is needed to exercise the
compiler contract; rendering in an IDE remains unverified.

The validated source state was `e44c162903fcdc55d5ecaa33d3254b72ba0f31d5`
plus the review patch (SHA-256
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

Both test assemblies ran with 32 method-level workers. Each new acceptance row
creates its own `TempDirectory` and package cache; no new assembly-wide
serialization or process-global environment mutation is needed. The default
Linux Release CI configuration includes both projects in `NonWindowsTests.slnf`
and runs that solution when product changes are selected and tests are not
skipped. A CI run for the final revision has not been inspected.

## Open questions

IDE rendering and non-Windows execution have not been verified locally. Release
branch servicing or backports have not been requested or validated; the
maintainers owning the feature should decide those before any downstream rollout.
