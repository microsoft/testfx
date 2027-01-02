# Glossary

This glossary defines key terms and concepts used throughout the MSTest and Microsoft.Testing.Platform (MTP) documentation and codebase.

## A

### Affected-test selection

An experimental, Microsoft.Testing.Platform-only CI workflow (from [dotnet/sdk#55574](https://github.com/dotnet/sdk/pull/55574), building on the composable filter-provider support added in [testfx#10235](https://github.com/microsoft/testfx/pull/10235)) that narrows a test run to only the tests affected by a given change, using the `Microsoft.Testing.Extensions.AffectedTests` package and a provider-specific storage package (this repository uses `Microsoft.Testing.Extensions.AffectedTests.Storage.AzureDevOps`). A trusted main-branch build runs `--collect-test-map` to publish a per-module test-to-source mapping shard to build-artifact storage; a PR build runs `--affected-tests` to select and execute only the tests whose mapped sources changed since the newest compatible baseline shard. A missing, stale, incompatible, or inaccessible map artifact is treated as an expected fallback state — the extension conservatively runs the full test suite rather than under-selecting — and `eng/validate-affected-tests.ps1` validates the package versions, hook registration, and fallback wiring. See [docs/affected-test-selection.md](affected-test-selection.md). Introduced in [PR #11364](https://github.com/microsoft/testfx/pull/11364).

### agent-trx tool

An opt-in subcommand of the TRX extension (`Microsoft.Testing.Extensions.TrxReport`), available in the development version, that writes a UTF-8 JSONL index from one final TRX report so an agent can retrieve failure details selectively instead of loading the whole report. Run it on the **test application** that registered the extension, not on `dotnet test`: `dotnet Tests.dll agent-trx --input-trx <report.trx> --output-jsonl <index.jsonl>`. The index starts with a header, followed by one record per failure with a bounded excerpt, followed by detail records that each failure can seek to by byte `offset` and `length`. The tool does not change the test run or its exit code, and a successfully created index does not prove the run was complete. Added in [PR #12671](https://github.com/microsoft/testfx/pull/12671). See [MTP for agents and CI tools](mtp-for-agents.md#index-a-trx-report-for-selective-retrieval).

### AOT reflection source generator

The `MSTest.SourceGeneration` generator emits test metadata and invokers for trimming and Native AOT scenarios. Its `AOTSG0001`–`AOTSG0005` warnings describe test class or member shapes that cannot be included in the generated registry. See [AOT source-generator diagnostics](source-generator/diagnostics.md).

### ArchitectureConditionAttribute

An MSTest attribute (`[ArchitectureConditionAttribute]`) in `Microsoft.VisualStudio.TestTools.UnitTesting` that conditionally controls whether a test class or test method runs based on the current process architecture. Available only on .NET (not .NET Framework). Accepts a [ConditionMode](#conditionmode) argument and a [TestArchitectures](#testarchitectures) flags value; the single-argument overload defaults to `ConditionMode.Include`. Detection uses `RuntimeInformation.ProcessArchitecture`. The attribute is not inherited — applying it to a base class does not affect derived classes. Because its `GroupName` (`"ArchitectureCondition"`) differs from that of [OSConditionAttribute](#osconditionattribute) (`"OSCondition"`), the two compose with logical AND, making it easy to gate a test on both OS and architecture:

```csharp
[TestMethod, OSCondition(OperatingSystems.Windows), ArchitectureCondition(TestArchitectures.X64)]
public void RunsOnlyOnWindowsX64() { }
```

Introduced in [PR #9233](https://github.com/microsoft/testfx/pull/9233). Inherits from [ConditionBaseAttribute](#conditionbaseattribute).

### AwesomeAssertions

A .NET fluent-assertion library ([NuGet: AwesomeAssertions](https://www.nuget.org/packages/AwesomeAssertions)) used in some unit and integration test suites in this repository. It provides a human-readable, chainable assertion API (e.g., `result.Should().Be(42)`). AwesomeAssertions is the community-maintained fork of `FluentAssertions` created after FluentAssertions changed its license from Apache 2.0 to a commercial model; the two libraries share the same API surface. Assertion policy in this repository varies by project: some `BannedSymbols.txt` files require `AwesomeAssertions` instead of the built-in MSTest `Assert` type, while others ban `AwesomeAssertions`.

### ArgumentArity

An MTP struct (`ArgumentArity.cs`) that defines the minimum and maximum number of values a command-line option accepts. Provides five predefined constants: `Zero` (0,0), `ZeroOrOne` (0,1), `ZeroOrMore` (0,∞), `ExactlyOne` (1,1), and `OneOrMore` (1,∞). Used by `ICommandLineOptionsProvider` implementations to declare option shapes.

### ArtifactNamingHelper

A shared static helper compiled into MTP extensions via file linking (no NuGet service registration or InternalsVisibleTo required) that provides template-based naming for test artifact files (dump files, report files, etc.). Templates are strings containing `{placeholder}` tokens (case-sensitive, lowercase): `{pname}` (process name), `{pid}` (process ID), `{asm}` (entry-assembly name), `{tfm}` (target framework moniker, best-effort runtime detection), `{arch}` (process architecture), and `{time}` (high-precision UTC timestamp). Custom per-call overrides can replace default placeholder values via a `Dictionary<string, string>`. Used directly by the [HangDump](#hangdump) and [CrashDump](#crashdump) extensions, and indirectly by the report extensions ([HtmlReport](#htmlreport), [JUnitReport](#junitreport), and [TrxReport](#trxreport)) via the shared `ReportFileNameHelper`. HangDump uses `{pid}` in MTP 3 and no longer substitutes the legacy `%p` pattern. The [CrashDump](#crashdump) consumer passes the .NET runtime's `%e` and `%p` placeholders as the `processName` and `processId` arguments so `{pname}` and `{pid}` resolve to `%e` and `%p` respectively — those are then expanded by the runtime's `createdump` at crash-write time (the testhost PID is not yet known when the environment variables are configured).

### AssemblyFixtureProviderAttribute

An MSTest assembly-level attribute (`[assembly: AssemblyFixtureProvider(typeof(T))]`) in `Microsoft.VisualStudio.TestTools.UnitTesting` that enables cross-assembly assembly fixtures. Introduced in MSTest 4.3.0 by [PR #8677](https://github.com/microsoft/testfx/pull/8677), it exposes `[AssemblyInitialize]` and `[AssemblyCleanup]` methods on `FixtureType` once per consuming test assembly with a direct or transitive compiled reference to the marked library. The consumer need not execute a call into that library; an otherwise-unused project/package reference omitted by the compiler is insufficient. The attribute opts into **supplying** fixtures, not into **discovering** them.

Local hooks take precedence independently, and providers fill only missing slots. Both local hooks bypass provider discovery; one local hook does not. Multiple markers are supported, but multiple eligible methods for the same unfilled slot produce the existing duplicate-fixture diagnostic rather than a pipeline. The consumer can also apply the marker to expose fixtures from an unmodifiable library. Shared providers are unsupported when dynamic code is unavailable; the AOT guard and MSTEST0072 were added in 4.4.

Discovery can load and lock otherwise-unused DLLs on .NET Framework: MSTest reads metadata where the binding is unambiguous, but strong-named references are resolved by the CLR. If you do not need automatic discovery in referenced assemblies, set `<DiscoverReferencedAssemblyFixtureProviders>false</DiscoverReferencedAssemblyFixtureProviders>` under `<RunSettings><MSTest>` in `.runsettings`, or set `mstest.execution.discoverReferencedAssemblyFixtureProviders` to `false` in `testconfig.json`. This skips both direct and transitive reference searches. Local hooks and markers declared on the test assembly itself still work; fixtures supplied only by markers on dependencies will not run. The default is `true`. See the [discovery decision and validation record](decisions/assembly-fixture-provider-discovery.md) for binding and servicing details.

### PreloadReferencedAssemblies

An opt-in MSTest setting (default `false`) that loads referenced libraries before MSTest announces the first test in a source. Enable it with `<PreloadReferencedAssemblies>true</PreloadReferencedAssemblies>` under `<RunSettings><MSTest>` in `.runsettings` (VSTest), or `mstest.execution.preloadReferencedAssemblies` in `testconfig.json` (Microsoft.Testing.Platform).

MSTest follows direct and transitive references by name, skipping framework and test-platform libraries. This can move loading cost out of a test, but can also increase startup time and lock otherwise-unused DLLs. It does not precompile test methods or change timeout accounting. See the [configuration examples and runtime limits](testconfig.schema.md#preloading-referenced-assemblies).

### Assert.ContainsEntry

An MSTest assertion (`Assert.ContainsEntry<TKey, TValue>(key, expectedValue, dictionary)`) that passes when a dictionary, or any key-value pair sequence, contains the given key with the expected value. It reports a missing key and a wrong value as distinct failures, which the generic `Assert.Contains(KeyValuePair)` form does not do. `IDictionary<TKey, TValue>` and `IReadOnlyDictionary<TKey, TValue>` are looked up once through the dictionary's own key comparer. Other sequences match when any pair with the key has the expected value, so repeated keys such as HTTP headers work. See [ContainsEntry research and decisions](decisions/assert-contains-entry.md).

### Assert.Scope (soft assertions)

An experimental MSTest feature (`[MSTESTEXP]`) that defers assertion failures instead of throwing immediately. Calling `Assert.Scope()` returns an `IDisposable` scope; while the scope is active, assertion failures are collected rather than thrown. When the scope is disposed, all collected failures are reported together as a single `AssertFailedException`. Nesting scopes is not allowed. `Assert.Fail()` and `Assert.Inconclusive()` still throw immediately inside a scope; all other assertions participate in soft collection. Use this to check multiple conditions in one test pass without stopping on the first failure:

```csharp
using (Assert.Scope())
{
    Assert.AreEqual(1, actual.X);  // collected, execution continues
    Assert.AreEqual(2, actual.Y);  // collected, execution continues
}
// Dispose() throws a single AssertFailedException containing all failures
```

See `docs/RFCs/011-Soft-Assertions-Nullability-Design.md` for the nullability-annotation design decisions.

### Assertion failure diagnostics

An opt-in MSTest capture feature, enabled by setting `mstest:execution:captureAssertionFailureDiagnostics` to `true` in `testconfig.json` (or the equivalent legacy `<CaptureAssertionFailureDiagnostics>` element under `<MSTest>` in `.runsettings`), that attaches a bounded JSON diagnostic artifact to a failed test for each of its first three assertion failures. Each artifact — validated against [`mstest-assertion-failure-state.schema.json`](mstest-assertion-failure-state.schema.json) — records the assertion message and comparison values, managed stack frames, other tests concurrently running in the same test host, runtime and operating-system details, current cultures, test-host CPU and memory measurements, process I/O (file/pipe/console/network/device transfers on Windows; `/proc/self/io` `rchar`/`wchar` on Linux), and free/total space for the result volume. Disabled by default; a snapshot created for an assertion the test itself catches is deleted if the test ultimately passes. Because the artifact can contain source paths, test names, assertion values, and process metadata, CI systems should apply appropriate access and retention controls. The initial capture uses in-process stack inspection (frame identities and source locations, not local-variable values) and runs before stack unwinding, serving as the integration point for a future out-of-process debugger provider; capture is skipped on UWP, WinUI, browser/WASI, and wherever runtime code generation is unavailable (e.g., NativeAOT). Assertions raised from work queued without flowing `ExecutionContext` are not captured, since neither the active diagnostic scope nor `TestContext.Current` can be attributed safely on that worker. Introduced in [PR #11244](https://github.com/microsoft/testfx/pull/11244).

### AzureDevOpsReport

An MTP extension (`Microsoft.Testing.Extensions.AzureDevOpsReport`) that formats and reports test results to Azure DevOps pipelines. It generates pipeline-compatible output including TFM and test name details for richer CI reporting. Its optional Extensions-tab Markdown summary is aggregated across modules through artifact post-processing when the SDK advertises the required capability. The summary lists flaky tests. For tests that recover on an in-process retry, it shows failure details only if the first failed attempt provides them; it does not use details from later attempts. Live publishing to the Azure DevOps Tests tab instead marks flaky results with the `IsTestResultFlaky` custom field. Flaky and slow-test context can also come from [Azure DevOps test history](#azure-devops-test-history). When using [MSTest.Sdk](#mstestsdk), opt in with `<EnableMicrosoftTestingExtensionsAzureDevOpsReport>true</EnableMicrosoftTestingExtensionsAzureDevOpsReport>`; the extension is enabled automatically by the `AllMicrosoft` profile. It is not supported in NativeAOT mode (MSTest.Sdk emits a build warning) or VSTest mode.

### Azure DevOps Test Plan publishing

An MTP feature of the `Microsoft.Testing.Extensions.AzureDevOpsReport` extension that selects Azure Test Plan points matching the test module and publishes results to a plan-linked run. Enable it with `--publish-azdo-test-results --publish-azdo-test-plan <planId> --publish-azdo-test-configuration <configurationId>`. The configuration is required because a plan point is specific to a test case, suite, and configuration. The optional, repeatable `--publish-azdo-test-suite <suiteId>` restricts selection; when omitted, all suites in the plan are selected. The extension creates one plan-linked run per test module, binds the pre-created result rows, and publishes observed outcomes. Points without a final result are published as `NotExecuted`. Data-driven rows that share an automated test name aggregate to the worst outcome and the sum of their durations. Added in [PR #12686](https://github.com/microsoft/testfx/pull/12686). See [AzureDevOpsReport](#azuredevopsreport).

### Azure DevOps test history

Historical test results that the [AzureDevOpsReport](#azuredevopsreport) extension reads from Azure DevOps to add context to CI output. History never changes a test's recorded outcome. Two independent features use it, and each requires `--report-azdo`:

- **Flaky history** (`--report-azdo-flaky-history <days>`, 1–90): annotates reported failures with flakiness context, for example `[flaky: failed 3/10 in last 7d]`. `--report-azdo-demote-known-flaky` (a flag) reports failures whose historical failure rate reaches a fixed threshold, 25%, as warnings instead of errors. It requires flaky history to be enabled, and it changes only the severity of the CI annotation.
- **Slow-test history** (`--report-azdo-slow-test-history <days>`, 1–90): lowers the "still running" threshold for tests with a known-short historical runtime. The threshold is `min(60 seconds, p99 × multiplier)`, where the multiplier is set with `--report-azdo-slow-test-history-multiplier` (default 3.0). History is used only after a minimum number of samples, set with `--report-azdo-slow-test-history-min-sample` (default 10). The feature runs only when `TF_BUILD` is `true`.

If history cannot load, or does not finish within its time budget, the run continues without history annotations.

By default, history comes from the Azure DevOps REST API. Setting `TESTINGPLATFORM_AZDO_HISTORY_SOURCE=analytics` instead queries Azure DevOps Analytics, scoped to the test module, and reports duration percentiles as the upper bound of the 100 ms bucket containing the nearest-rank percentile, never as an average.

### Aspire testing

The `Aspire.Hosting.Testing` integration for testing .NET Aspire distributed applications. When using [MSTest.Sdk](#mstestsdk), set `<EnableAspireTesting>true</EnableAspireTesting>` to add the package and its implicit using. This feature is supported in the default MSTest runner and VSTest modes, but not when `PublishAot=true`; MSTest.Sdk emits a build error for that combination.

### AzureFoundry

An MTP extension (`Microsoft.Testing.Extensions.AzureFoundry`) that integrates [Azure AI Foundry](https://azure.microsoft.com/products/ai-foundry) (Azure OpenAI) with Microsoft.Testing.Platform as an [IChatClientProvider](#ichatclientprovider) implementation. It reads Azure OpenAI connection settings from three environment variables — `AZURE_OPENAI_ENDPOINT` (required), `AZURE_OPENAI_DEPLOYMENT_NAME` (required), and `AZURE_OPENAI_API_KEY` (optional) — and supplies AI chat-client capabilities to any testing extension that consumes the [Microsoft.Testing.Platform.AI](#microsofttestingplatformai) abstractions. Authentication uses `DefaultAzureCredential` (Managed Identity, Workload Identity, Azure CLI, Visual Studio, and other credential-chain sources) by default, which is recommended for Azure-hosted scenarios so no secret needs to be provisioned; providing `AZURE_OPENAI_API_KEY` switches to key-based authentication instead. To target a specific user-assigned managed identity, set `AZURE_CLIENT_ID` to its client ID. This is the reference implementation of the `Microsoft.Testing.Platform.AI` abstractions.

## B

### Bazel build

An experimental, staged native build of this repository (`eng/bazel.ps1`, `docs/bazel.md`) that compiles the source projects without running MSBuild or consuming its outputs. It is not a drop-in replacement for the shipping MSBuild/Arcade pipeline, and the existing release and packing workflows do not use it. See the [Bazel build decision record](decisions/bazel-build.md).

### BuildXL

An experimental build engine from Microsoft that schedules and caches the existing MSBuild projects, with pipeline legs for Windows and Linux (`eng/pipelines/jobs/buildxl.yml` and `eng/pipelines/jobs/buildxl-linux.yml`). The local entry point is `eng/buildxl.ps1`, which defaults to the `TestFx.slnx` solution. Since December 2026, BuildXL builds and packs run side by side with the Arcade build on each eligible PR, main, and manual build, so that performance and package output can be compared. The Arcade build remains the shipping authority, and its packages, tests, and coverage are the ones that ship. The `EnableBuildXL` pipeline parameter controls these legs. See the [BuildXL decision record](decisions/buildxl-build.md) and the [developer guide](dev-guide.md).

## C

### CancellationToken parameter (test method)

MSTest test methods may declare one additional, trailing, by-value `CancellationToken` parameter. A parameterless test can take the token alone; a data-driven test can take its data parameters followed by the token as the last parameter. The adapter binds the current `TestContext.CancellationToken` immediately before the test body runs — after initialization and inside the existing timeout/cancellation scope — without requiring a new attribute, capability handshake, or opt-in. Only a trailing, non-nullable, by-value `CancellationToken` is recognized; nullable tokens, token sources, and by-reference tokens are not injected. An explicit trailing token already supplied by a custom data source is left untouched rather than overwritten. Ordinary `params` arrays (including `params CancellationToken[]`) remain data, since C# requires `params` to be last. Discovery, display names, `TestContext.TestData`, serialization, `CombinatorialDataAttribute`, and `DataRowShouldBeValidAnalyzer` all exclude the injected token from the declared data arity. See `docs/decisions/test-method-cancellation-token.md` for the full design record. Introduced in [PR #11991](https://github.com/microsoft/testfx/pull/11991).

### CIConditionAttribute

An MSTest attribute (`[CIConditionAttribute]`) in `Microsoft.VisualStudio.TestTools.UnitTesting` that conditionally controls whether a test class or test method runs based on whether the test is executing in a CI environment. Accepts a `ConditionMode` argument: `Include` (run only in CI) or `Exclude` (skip in CI). Detection is delegated to `CIEnvironmentDetector`, which checks well-known CI environment variables (e.g., `CI`, `TF_BUILD`). The attribute is not inherited — applying it to a base class does not affect derived classes. Inherits from [ConditionBaseAttribute](#conditionbaseattribute).

### CodeCoverage

An MTP extension (`Microsoft.Testing.Extensions.CodeCoverage`) that instruments .NET assemblies and collects code-coverage data during a test run. It is developed and maintained in the `devdiv/DevDiv/vs-code-coverage` repository and consumed by this project as a Maestro-managed dependency. The extension supports the `--coverage` command-line option. VSTest-compatible `--collect "XPlat Code Coverage"` and `--collect "Code Coverage"` forms are rejected with migration guidance rather than mapped to MTP options.

### Collection evidence

The aligned `collection:` line that MSTest adds to failure messages for collection assertions such as `HasCount`, `IsEmpty`, `ContainsSingle`, `Contains`, and `DoesNotContain`. It shows the collection's contents next to the counts or items being compared. The preview includes at most the first 32 top-level elements and reports any omitted ones as `... (+N)`. Nested collections show their type rather than their contents by default. Lazy inputs are not enumerated again just to build a preview, so `HasCount`, `IsEmpty`, and the count-based `ContainsSingle` overload report only the count for them. See [RFC 012](RFCs/012-Structured-Assertion-Messages.md#collection-evidence).

### Combinatorial data

The MSTest attribute family in `Microsoft.VisualStudio.TestTools.UnitTesting.Combinatorial` that runs a test method once for every combination of its parameter values. `[CombinatorialData]` on the method produces the Cartesian product of the values for each parameter, so a method with two parameters that each have three values runs nine test cases. Each parameter takes its values from one provider attribute: `[CombinatorialValues]` (explicit values), `[CombinatorialRange]` (a constant integer range), or `[CombinatorialRandomData]` (random integers, optionally seeded). A parameter without a provider falls back to built-in inference: `bool` yields `true` and `false`, `int` yields only `0` and `1`, enums yield their declared values in unsigned numeric order, and nullable forms add a leading `null`. Custom value sources implement `ICombinatorialValuesProvider`; a parameter with more than one provider is an error. The analyzers MSTEST0092 (warning, validates combinatorial configuration) and MSTEST0095/MSTEST0096 (informational, recommend replacing matching plain `[DataRow]` rows with `[CombinatorialData]` or removing a redundant `[CombinatorialValues]`) never rewrite the test, and only MSTEST0095 and MSTEST0096 are suggestions. See [combinatorial data recommendations](decisions/combinatorial-data-recommendations.md) for the recommendation contract.

### CommandLineOptionMapping

A rejected MTP extensibility proposal (see `docs/RFCs/015-Command-Line-Option-Mappings.md`) that would have allowed extensions to rewrite VSTest-style options into canonical MTP options. MTP instead keeps those options invalid and provides value-aware migration diagnostics. The decision can be revisited if migration data demonstrates that actionable diagnostics are insufficient.

### ConditionBaseAttribute

An abstract MSTest attribute base class in `Microsoft.VisualStudio.TestTools.UnitTesting` for implementing custom conditional test execution. Derived attributes override `IsConditionMet` (returns `true` when the condition is met) and `GroupName` (used to group multiple condition attributes on the same test). Multiple `ConditionBaseAttribute`-derived attributes are evaluated with OR logic within a group and AND logic across groups: a test is skipped only if every attribute in at least one group evaluates to `false`. The `IgnoreMessage` property supplies the skip reason displayed in test output. Built-in concrete implementations include [ArchitectureConditionAttribute](#architectureconditionattribute), [CIConditionAttribute](#ciconditionattribute), [ExecutableConditionAttribute](#executableconditionattribute), [MemberConditionAttribute](#memberconditionattribute), [OSConditionAttribute](#osconditionattribute), and `IgnoreAttribute`.

### ConditionMode

A public enum in `Microsoft.VisualStudio.TestTools.UnitTesting` used with [ConditionBaseAttribute](#conditionbaseattribute)-derived attributes to control whether the condition is reversed. `Include` (default): run the test only when the condition is met. `Exclude`: skip (ignore) the test when the condition is met, reversing the condition.

### Coverage threshold options (`--coverage-threshold-line` / `--coverage-threshold-branch`)

Two independent MTP command-line options that each accept an inclusive percentage (0–100, invariant-culture decimals) and make an otherwise-successful run fail with exit code `CoverageThresholdFailed` (14) when the collector's authoritative overall [CoverageMetric](#coveragemetric) measurement for the run falls below the requested value. Both requirements must pass when both options are supplied. Evaluation reads only the platform's existing coverage read model ([ITestCoverageResult](#itestcoverageresult)) — it does not average per-module percentages, parse report files, or merge collectors — so terminal output, CI summaries, and the run verdict always agree. Missing, unsupported, empty, or ambiguous required measurements fail explicitly, even for a threshold of zero. An enabled controller-side coverage producer owns evaluation after collection; a controller's child process defers evaluation until out-of-process data is available. Combining these options with process-level retries is rejected with an explicit configuration error, because retries need merged coverage and an independent full-run verdict. Collection enablement, instrumentation filters, and report formats remain owned by the collector (e.g. [CodeCoverage](#codecoverage)). Introduced in [PR #11814](https://github.com/microsoft/testfx/pull/11814).

### CoverageAggregation

A public enum in `Microsoft.Testing.Platform.Extensions.Messages` (append-only, treat unrecognized values non-exhaustively) that specifies how per-scope coverage values are combined when evaluating a threshold. Values: `None` (0, not an aggregate — a single scope's own value), `Total` (aggregate covered / aggregate coverable across the population), `Minimum` (worst scope), `Average` (mean of per-scope percentages), `Maximum` (best scope). Used by [TestCoverageThresholdMessage](#testcoveragethresholdmessage) together with `AggregatedOver` (a [CoverageScopeLevel](#coveragescopelevel)) to express the threshold evaluation: for example, `Minimum` over `Module` is a distinct evaluation from `Minimum` over `File`. Introduced in [PR #9896](https://github.com/microsoft/testfx/pull/9896).

### CoverageMetric

A public enum in `Microsoft.Testing.Platform.Extensions.Messages` (closed but append-only; consumers must handle unknown values non-exhaustively) that identifies a code-coverage metric. Well-known values: `Line` (0), `Statement` (1), `Branch` (2), `Method` (3), `Function` (4), `Block` (5, the primary metric of Microsoft.CodeCoverage / dotnet-coverage), `Instruction` (6, JaCoCo), `Region` (7, llvm-cov), `Class` (8, JaCoCo / PHPUnit), `Condition` (9), `Complexity` (10, JaCoCo cyclomatic complexity), and `Custom` (255, escape hatch for proprietary metrics such as MC/DC — carries its identifier in `CustomMetricName`). Used by [TestCoverageMessage](#testcoveragemessage) and [TestCoverageThresholdMessage](#testcoveragethresholdmessage). Introduced in [PR #9896](https://github.com/microsoft/testfx/pull/9896).

### CoverageMetricResult

A public sealed class in `Microsoft.Testing.Platform.Services` that represents a single correlated coverage measurement (one [CoverageMetric](#coveragemetric) for one [CoverageScope](#coveragescope)) exposed through [ITestCoverageResult](#itestcoverageresult). Carries `CoveredCount` and `CoverableCount` as `long` values; `Percentage` is derived (`CoveredCount / CoverableCount * 100`, or 0 when nothing is coverable). Also carries `ProducerId` (the collector), `Metric`, and optionally `CustomMetricName` when `Metric == CoverageMetric.Custom`. Introduced in [PR #9896](https://github.com/microsoft/testfx/pull/9896).

### CoverageReportFormat

A public enum in `Microsoft.Testing.Platform.Extensions.Messages` that identifies the on-disk format of a coverage report artifact referenced by [TestCoverageReportMessage](#testcoveragereportmessage) and [CoverageReportReference](#coveragereportreference). Values: `Unknown` (0), `Cobertura` (1), `OpenCover` (2), `Lcov` (3), `CoverageXml` (4, Microsoft.CodeCoverage XML), `Custom` (255, proprietary format identified by `CustomFormatName`). Introduced in [PR #9896](https://github.com/microsoft/testfx/pull/9896).

### CoverageReportReference

A public sealed class in `Microsoft.Testing.Platform.Services` that is a pointer to a rich coverage report artifact, correlated through [ITestCoverageResult](#itestcoverageresult). Carries the report's `SessionUid`, `Path`, [CoverageReportFormat](#coveragereportformat), and collector `ProducerId`, plus an optional `CustomFormatName` when the format is `Custom`. Deep consumers (HTML / UI report generators) parse the referenced artifact for per-line data that the summary intentionally omits. Populated from [TestCoverageReportMessage](#testcoveragereportmessage) by the platform's coverage result aggregator. Introduced in [PR #9896](https://github.com/microsoft/testfx/pull/9896).

### CoverageScope

A public readonly struct in `Microsoft.Testing.Platform.Extensions.Messages` that identifies the entity a coverage measurement or threshold entry describes. Combines a [CoverageScopeLevel](#coveragescopelevel) and an optional string `Name` (module path, type name, file path, etc.; `null` only for `Overall`). An optional `ContainerHint` carries a non-authoritative UI grouping hint (e.g. the enclosing module for a namespace scope) used by report generators; it is not part of scope identity or exact containment. The static `CoverageScope.Overall` convenience member creates an `Overall`-level scope. Used by [TestCoverageMessage](#testcoveragemessage), [TestCoverageThresholdMessage](#testcoveragethresholdmessage), and [CoverageScopeSummary](#coveragescopesummary). Introduced in [PR #9896](https://github.com/microsoft/testfx/pull/9896).

### CoverageScopeLevel

A public enum in `Microsoft.Testing.Platform.Extensions.Messages` (append-only) that specifies the granularity of a [CoverageScope](#coveragescope). Values: `Overall` (0, the whole run), `Module` (1, an assembly file on disk), `Assembly` (2), `Namespace` (3), `Type` (4), `File` (5, a source file). Used with [CoverageScope](#coveragescope) and as the `AggregatedOver` parameter of [TestCoverageThresholdMessage](#testcoveragethresholdmessage). Introduced in [PR #9896](https://github.com/microsoft/testfx/pull/9896).

### CoverageScopeSummary

A public sealed class in `Microsoft.Testing.Platform.Services` that aggregates all coverage metrics for a single [CoverageScope](#coveragescope) in a single session. It is the primary summary-layer surface for report generators: one instance per scope, with every [CoverageMetricResult](#coveragemetricresult) that scope reported. Exposes an indexer `summary[CoverageMetric.Line]` for convenient well-known metric lookup (returns `null` if absent; throws for `CoverageMetric.Custom` — use `GetCustom(name)` instead). Populated and exposed through [ITestCoverageResult](#itestcoverageresult). Introduced in [PR #9896](https://github.com/microsoft/testfx/pull/9896).

### CrashDump

An MTP extension (`Microsoft.Testing.Extensions.CrashDump`) that automatically captures a process memory dump when the test host crashes. Useful for diagnosing unexpected process termination during test runs.

### CtrfReport

An MTP extension (`Microsoft.Testing.Extensions.CtrfReport`) that generates a [CTRF](https://github.com/ctrf-io/ctrf) (Common Test Report Format) JSON report at the end of a test run. CTRF is a vendor-neutral open standard for structured test results, consumed by GitHub Actions test-summary tools, Slack/Teams notifiers, dashboards, and other CI tooling. The next-major reporter emits `specVersion: 0.3.0`, including attempt-local `assertionFailures` with available formatted expected/actual comparisons. It retains native final-attempt identities in `tests[].attemptId` and preserves legacy attempt identities when merging older reports. Enable via `--report-ctrf`; override the output filename with `--report-ctrf-filename`. When using [MSTest.Sdk](#mstestsdk), opt in with `<EnableMicrosoftTestingExtensionsCtrfReport>true</EnableMicrosoftTestingExtensionsCtrfReport>`. The producer uses the same package version as MTP; the stable 2.x line retains its documented 0.2.0 semantics. This does not guarantee framework UID stability or make producer-specific diagnostic metadata a stable protocol. See the [package compatibility policy](../src/MTP/Microsoft.Testing.Extensions.CtrfReport/PACKAGE.md#compatibility).

## D

### DelayBackoffType

A public enum in the `Microsoft.VisualStudio.TestTools.UnitTesting` namespace that specifies the delay strategy used between retries by the `[Retry]` attribute. Values: `Constant` (fixed delay between each attempt) and `Exponential` (delay doubles with each attempt: base × 2^(n−1)).

### DependsOnAttribute

An MSTest attribute (`Microsoft.VisualStudio.TestTools.UnitTesting.DependsOnAttribute`, applicable to classes and methods, `AllowMultiple = true`) that declares that a test must run after one or more other tests. Dependencies form a directed acyclic graph: tests that share a prerequisite can run concurrently under the in-assembly parallel scheduler. If a prerequisite does not pass, its dependents are skipped rather than failed, and the skip propagates; set `ProceedOnFailure = true` to run a dependent anyway. Equivalent declarations can be made in `testconfig.json`, which is supported only on the Microsoft.Testing.Platform path. See [RFC 022 - Test Dependencies](RFCs/022-Test-Dependencies.md).

### DynamicData

An MSTest attribute (`[DynamicData]`) for data-driven tests where test data is sourced from a static property, method, or field rather than inline `[DataRow]` values. The data source name is passed as a constructor argument; `DynamicDataSourceType` controls how the source is located (`Property`, `Method`, `Field`, or `AutoDetect`). Unlike `[DataRow]`, a single `[DynamicData]` source can be shared across multiple test methods and can produce any number of test cases at runtime. See `docs/RFCs/006-DynamicData-Attribute.md` for the original design.

### Determinate progress

An experimental, opt-in way for a test framework to report how much of its selected work has finished, so a terminal can show a percentage instead of an indeterminate "working" state. The framework publishes a `TestProgressMessage` (`Microsoft.Testing.Platform.Extensions.Messages.TestProgressMessage`, `[Experimental("TPEXP")]`) carrying cumulative `CompletedUnits`, `TotalUnits`, and `IsPlanSealed`. A unit is one selected scheduled test; a folded or dynamically expanded data-driven test counts as one unit, settled after its last child. Progress is shown only once the plan is sealed. MTP then reports `working:progress=N` through [OSC 7501 program status](#osc-7501-program-status), where `N` is `floor(CompletedUnits × 100 / TotalUnits)` capped at 99, so a percentage never reaches 100 while work continues. The value never decreases within a session, and a sealed `TotalUnits` does not change. Final `done`, `error`, and `idle` records still come from the host. Frameworks that do not publish the message stay indeterminate, and so do cancelled, fail-fast, or unstarted units, which are never counted as completed. MSTest publishes this message from its native MTP execution path. Introduced in [PR #12861](https://github.com/microsoft/testfx/pull/12861). See also [TestRun](#testrun) and [PlannedTest](#plannedtest).

## E

### --enable-dynamic-extensions

An MTP command-line option (`--enable-dynamic-extensions`, no arguments) that turns on dynamically resolved extensions for a single run. The feature is off by default. When enabled, the platform reads JSON extension manifests (files ending in `.testingplatformextensions.json`) from the test application's own directory, loads each declared assembly into an isolated load context, and invokes its static `AddExtensions(ITestApplicationBuilder, string[])` hook. Setting `enabled: false` in a manifest disables one extension without deleting the file. See [RFC 023 - Dynamically resolved extensions](RFCs/023-Dynamic-Extension-Loading.md).

### environmentVariableDefaults

A top-level section of [`testconfig.json`](#testconfigjson) that declares fallback values for environment variables on the test host process. A default is written to the child only when the variable is absent from the inherited environment or inherited as an empty value, so a non-empty value from CI, the shell, or `dotnet test -e` always wins. This makes defaults suitable for committed placeholders used in local runs. Defaults must be non-empty scalar values; a name also declared in `environmentVariables` is a configuration error. A non-empty section enables the controller process model even when no default is applied. Defaults change only the test host child's environment, never the controller's. CLI `--list-tests` skips the controller and neither applies nor validates these defaults. See the [testconfig environment variable defaults decision record](decisions/testconfig-environment-variable-defaults.md).

### ExecutableConditionAttribute

An MSTest attribute (`[ExecutableConditionAttribute]`) in `Microsoft.VisualStudio.TestTools.UnitTesting` that conditionally controls whether a test class or test method runs based on executable availability. The presence-only overload (`[ExecutableCondition("dotnet")]`) resolves a command through `PATH` and, on Windows, `PATHEXT`; the command overload (`[ExecutableCondition("dotnet", "--info")]`) runs the executable with the supplied arguments and requires exit code 0. `TimeoutSeconds` controls how long command execution may take and defaults to 30 seconds. Each distinct executable, arguments, and `ConditionMode` combination has its own `GroupName`, so different commands or opposite modes compose with logical AND while repeated attributes for the same command and mode compose with logical OR. Presence checks and command executions use distinct group and cache keys, and command cache keys also include the timeout. The attribute is not inherited, and executable availability is evaluated immediately before test execution rather than validated statically. Introduced in [PR #9369](https://github.com/microsoft/testfx/pull/9369). Inherits from [ConditionBaseAttribute](#conditionbaseattribute).

### ExecuteRequestContext

A sealed MTP class (`Microsoft.Testing.Platform.Extensions.TestFramework.ExecuteRequestContext`) passed to `ITestFramework.ExecuteRequestAsync(ExecuteRequestContext)`. Exposes the `Request`, `MessageBus`, and `CancellationToken` for the execution, a `Complete()` method that signals the request has finished, and the experimental `StartTestExecutionAsync(dataProducer, inProgressMessage)` method (`[Experimental("TPEXP")]`) that starts a canonical [TestExecution](#testexecution) and publishes its in-progress message. The class predates [PR #11630](https://github.com/microsoft/testfx/pull/11630), which introduced `StartTestExecutionAsync` alongside `TestExecution`.

## F

### FixtureScopeContext

The experimental context passed to `[GlobalFixtureScopeStarting]` and `[GlobalFixtureScopeCompleted]` methods. It exposes the `Kind` (a `FixtureScopeKind`: `AssemblyInitialize`, `AssemblyCleanup`, `ClassInitialize`, or `ClassCleanup`), the test `AssemblyName`, the `ClassName` for class-level scopes (`null` for assembly-level scopes), a `ScopeId` shared by the starting and completed notifications of the same scope, and the fixture `Exception` that made the scope fail (reported only to the completed notification).

### FQN (Fully Qualified Name)

A unique string that identifies a test by its complete namespace, class, and method path (e.g., `MyNamespace.MyClass.MyTestMethod`). Used in IDE integration and JSON-RPC protocol messages to unambiguously reference individual tests.

### Formal Verification (FV)

The practice of using formal mathematical proofs to establish correctness properties of code. In this project, FV uses [Lean 4](#lean-4) to prove properties about selected MTP components (see [FV Target](#fv-target)). FV artifacts live in the `formal-verification/` directory.

### FV Target

A specific code component (function, struct, or class) selected for formal verification. Each FV target progresses through defined phases: (1) identified, (2) informal spec extracted, (3) Lean 4 formal spec written, (4) implementation model extracted, (5) proofs completed. Current targets are listed in `formal-verification/TARGETS.md`.

### F# test containers

Support for discovering `[<TestMethod>]` functions declared directly in F# modules, without requiring the module to carry `[<TestClass>]` (previously mandatory, which conflicted with F#'s idiomatic module-based style). The shared MSTest adapter recognizes F# compiler-generated module metadata without taking an `FSharp.Core` dependency, and runs the static test and lifecycle functions through the existing execution pipeline. Module declarations honor existing class-level attributes (categories, properties, ignore, retry, parallelization controls); nested modules are independent containers, and module-level mutable state is shared across tests and retries within that module. Supported return types are `void`, `Task`, and non-generic `ValueTask`; F# `Async<unit>` and source-generator/AOT support are not covered. C#, VB, and ordinary F# classes keep their existing attribute and instance-method requirements. Introduced in [PR #11830](https://github.com/microsoft/testfx/pull/11830).

## G

### GlobalFixtureScopeStarting / GlobalFixtureScopeCompleted

Experimental MSTest attributes (`[GlobalFixtureScopeStarting]` and `[GlobalFixtureScopeCompleted]` in `Microsoft.VisualStudio.TestTools.UnitTesting`, `[Experimental("MSTESTEXP")]`) that mark public static methods to observe assembly and class initialization and cleanup scopes. The starting method runs immediately before a scope that has a user fixture method, and the completed method runs immediately after the scope. Each method takes a single [`FixtureScopeContext`](#fixturescopecontext) parameter and returns `void`, `Task`, or `ValueTask`. Exceptions thrown by these methods are reported as warnings and never change a fixture or test outcome. The hooks observe only; they do not isolate process-global state.

### GitHubActionsReport

An MTP extension (`Microsoft.Testing.Extensions.GitHubActionsReport`) that emits GitHub Actions-native workflow commands so test runs on GitHub Actions produce a first-class CI experience. The extension activates only when the test run executes inside GitHub Actions (`GITHUB_ACTIONS=true`) and the `--report-gh` master switch is passed; it no-ops otherwise. When active, it provides five independently toggleable features:

- **Per-assembly log groups** (`--report-gh-groups`): emits `::group::`/`::endgroup::` workflow commands so each test assembly's output is collapsed by default in the runner UI.
- **Failure and skip annotations** (`--report-gh-annotations`): emits a `::error` workflow command for each failing test and a `::warning` workflow command for each skipped test; both surface in the workflow **Annotations** tab. The `file:line` location is taken from the failure's exception stack trace when a frame resolves inside the workspace, and otherwise from the test's own `TestFileLocationProperty` (the only location available for a skipped test), so annotations also appear on the PR "Files changed" diff gutter. `TestFileLocationProperty` is populated by the MSTest adapter and by the [VSTestBridge](#vstestbridge), which covers xUnit/NUnit and other bridged frameworks that report source information.
- **Job summary** (`--report-gh-step-summary`): writes a markdown roll-up to the file pointed to by `GITHUB_STEP_SUMMARY`, which GitHub renders on the workflow run summary page. Set it to `on-failure` to write only when the test invocation fails. `--report-gh-step-summary-sections` independently selects `test-results`, `coverage`, `slow-tests`, or any combination (`all`, the default); values may be repeated, space-separated, or comma-separated. A capable SDK aggregates multi-module `dotnet test` runs into one authoritative overall section with per-assembly detail through artifact post-processing; mixed module selections are combined so the aggregate includes every requested section, and older fragments retain full output. Each failed test is expanded into a collapsible `<details>` section carrying its failure message, exception type, source location and stack trace; turn this off with `--report-gh-failure-details off` to keep the compact one-line-per-failure list. Diagnostics are bounded on four axes — message and stack trace are each clipped by length *and* by line count, the failure list is capped, and expansion stops once the shared UTF-8 byte budget is spent — so this reporter's own contribution stays well inside GitHub's 1 MiB limit no matter how many test projects write to it, and every truncation is stated in the rendered output. The remaining headroom absorbs what other steps and test frameworks append to the same file, which this reporter can observe but not control.
- **Slow-test notices** (`--report-gh-slow-test-notices`): emits a `::notice` workflow command for any test running past a configured threshold (default 60 seconds; set with `--report-gh-slow-test-threshold`).
- **Test history** (`--report-gh-history`): reads and updates a bounded, versioned JSON snapshot at a workflow-managed local path. Prior default-branch results can then decorate failures with historical pass/fail context without exposing GitHub credentials to the test process. `--report-gh-history-window` controls the retained 1–90 day window (30 days by default), and `--report-gh-history-window-runs` (1–1000) further limits flaky-test context to the most recent run attempts within that window.
- **Failed-test attachments** (`--report-gh-attachments <absolute-directory>`): stages the attachments of failed tests, plus a manifest that maps each test to its staged files, in the given directory. The workflow, not the test process, uploads that directory and links the artifact; the extension does not authenticate to GitHub. Attachment paths are listed in each failure's collapsible details section.
- **Failure details** (`--report-gh-failure-details`): expands each failed test into a collapsible section with its message, exception type, source location, stack trace, and the captured standard output and standard error of that failed test. Set it to `off` for the compact one-line-per-failure list.

When using [MSTest.Sdk](#mstestsdk), opt in with `<EnableMicrosoftTestingExtensionsGitHubActionsReport>true</EnableMicrosoftTestingExtensionsGitHubActionsReport>`; the extension is enabled automatically when `TestingExtensionsProfile` is set to `AllMicrosoft`. It is not supported in NativeAOT mode (MSTest.Sdk emits a build warning) or VSTest mode. Introduced in [PR #9541](https://github.com/microsoft/testfx/pull/9541); skipped-test `::warning` annotations were added in [PR #9641](https://github.com/microsoft/testfx/pull/9641).

## H

### HangDump

An MTP extension (`Microsoft.Testing.Extensions.HangDump`) that captures a process memory dump when a test exceeds a configured timeout. Helps diagnose deadlocks, infinite loops, or unexpectedly slow tests.

### Helix acceptance tests

The public pipeline's default way of running the Windows and Linux acceptance integration tests (`MSTest.Acceptance.IntegrationTests` and `Microsoft.Testing.Platform.Acceptance.IntegrationTests`) on [Helix](https://github.com/dotnet/arcade/tree/main/src/Microsoft.DotNet.Helix). Each Release leg queues one work item per class-preserving `--partition` of each acceptance assembly (`eng/helix`), reusing the build's packed output, and runs the remaining test projects on its own agent. Controlled by the `RunAcceptanceTestsOnHelix` pipeline parameter, which defaults to `true`; fork PRs always run them on the agents because fork jobs lack the token the Helix Job Monitor needs. Tests that cannot run on Helix are listed in [acceptance tests not supported on Helix](acceptance-tests-not-on-helix.md). See the [Helix decision record](decisions/helix-acceptance-tests.md).

### HtmlReport

An MTP extension (`Microsoft.Testing.Extensions.HtmlReport`) that generates a self-contained HTML test report at the end of a test session. The report inlines all CSS, JavaScript, and test data into a single `.html` file with no external dependencies, making it suitable for archiving as a CI artifact, attaching to PR comments, or sharing by email. Features include failed-test-first ordering, free-text search, sort/filter by outcome or duration, an expandable per-test detail panel (error message, stack trace, stdout/stderr), and automatic light/dark theme following the system preference. Pagination keeps the report usable for very large test runs. Currently **experimental** — CLI option, layout, and on-disk format may change without notice. Enable via the `--report-html` CLI option.

## I

### IChatClientProvider

An MTP interface (`Microsoft.Testing.Platform.AI.IChatClientProvider`) that defines the contract for AI provider integrations in the testing platform. Exposes four members: `IsAvailable` (whether required configuration, e.g. environment variables, is present), `HasToolsCapability` (whether the provider supports tool/function calling, e.g. MCP tools), `ModelName` (the model in use), and `CreateChatClientAsync` (factory that returns an `IChatClient` from [Microsoft.Extensions.AI](https://www.nuget.org/packages/Microsoft.Extensions.AI)). Extensions that need AI capabilities consume an injected `IChatClientProvider` rather than implementing provider-specific logic themselves. The interface is shipped in [Microsoft.Testing.Platform.AI](#microsofttestingplatformai); the reference implementation is [AzureFoundry](#azurefoundry).

### IDiagnosticLoggingInformation

An experimental MTP service (`Microsoft.Testing.Platform.Logging.IDiagnosticLoggingInformation`) that exposes the current built-in diagnostic log file, its minimum log level, and whether writes are synchronous. Extensions retrieve it with `IServiceProvider.GetDiagnosticLoggingInformation()`; a `null` result means diagnostic logging is disabled. The service is live because MTP can relocate the log to the effective results directory while the test application is being built, so early extension factories should retain the service and read `LogFile` when the path is needed rather than caching the returned `FileInfo`. Its `Directory` or `DirectoryName` gives the current diagnostic output directory.

### IInvocationLifetimeHandler

An experimental MTP extension interface (`Microsoft.Testing.Platform.Extensions.InvocationLifetime`, `[Experimental("TPEXP")]`) with `OnInvocationStartingAsync` and `OnInvocationCompletedAsync` hooks that run once before and once after all tests of one invocation, rather than once per test host process. The hooks run in the outermost process of the invocation: the [orchestrator](#orchestrator) when one is active, otherwise the test host controller when one is active, otherwise the test host. Processes launched by that owner do not run the hooks again. The hooks never run for `--help`, `--info`, tools, test discovery, or `--list-tests`. In server mode they run around each `testing/runTests` request. Coordination across the modules of a `dotnet test` invocation requires a supporting SDK; older SDKs keep per-module behavior. Added in [PR #12602](https://github.com/microsoft/testfx/pull/12602) and [PR #12633](https://github.com/microsoft/testfx/pull/12633).

### Informal Spec (FV)

An intermediate artifact in the [Formal Verification (FV)](#formal-verification-fv) workflow that documents the behavioural properties of an [FV Target](#fv-target) in plain English (or structured natural language), before writing formal [Lean 4](#lean-4) proofs. An informal spec lists preconditions, postconditions, edge-case expectations, and any confirmed bugs discovered during analysis. It corresponds to Phase 2 of the FV target lifecycle and lives in the `formal-verification/specs/` directory.

### IsTestingPlatformApplication

An MSBuild property (`<IsTestingPlatformApplication>true</IsTestingPlatformApplication>`) that marks a project as an MTP test application. When set, the project builds into a self-contained test runner executable rather than a class library consumed by a separate test host.

### ITestCoverageCapabilities

A public interface in `Microsoft.Testing.Platform.Services` that describes the test-coverage messaging capabilities available in the current test application. Exposes `SupportsTestCoverageMessages` (whether the platform supports the coverage message contract) and `EnabledProducerUids` (UIDs of registered data producers that declare at least one coverage message type, as a snapshot taken at query time). Extensions should query this from a test-session lifecycle callback rather than from their constructor. Introduced in [PR #9896](https://github.com/microsoft/testfx/pull/9896). See also [TestCoverageMessage](#testcoveragemessage) and [ITestCoverageResult](#itestcoverageresult).

### ITestCoverageResult

A public interface in `Microsoft.Testing.Platform.Services` that is the application-scoped read model for all coverage data published during a test run. It aggregates raw [TestCoverageMessage](#testcoveragemessage), [TestCoverageThresholdMessage](#testcoveragethresholdmessage), and [TestCoverageReportMessage](#testcoveragereportmessage) messages into three queryable collections: `Scopes` (list of [CoverageScopeSummary](#coveragescopesummary)), `Thresholds` (list of threshold evaluation results), and `Reports` (list of [CoverageReportReference](#coveragereportreference)). `GetOverall(SessionUid)` retrieves the whole-run summary for a specific session, and `HasThresholdFailure` is `true` when any threshold did not pass. The terminal output device and the exit-code policy both read from this interface rather than buffering their own copies. Retrieve via `IServiceProvider`. Introduced in [PR #9896](https://github.com/microsoft/testfx/pull/9896).

### ITestFilter

An MSTest interface (`Microsoft.VisualStudio.TestTools.UnitTesting.ITestFilter`, `[Experimental("MSTESTEXP")]` — suppress with `#pragma warning disable MSTESTEXP`) that enables programmatic test filtering, evaluated **before** any test type is loaded and before `[AssemblyInitialize]` or `[ClassInitialize]` runs. The single method is `TestFilterResult Filter(TestFilterContext context)`. Implement this interface and register it with `[assembly: TestFilterProvider(typeof(MyFilter))]` (or, when targeting .NET, the type-safe `[assembly: TestFilterProvider<MyFilter>]`) to include, drop, or skip tests based on categories, traits, priority, or name — without incurring type-loading cost. Exceptions thrown from `Filter` produce an error result (`UTA078`) rather than silently dropping tests. The filter instance is resolved once per source assembly and cached for the entire run. Introduced in [PR #8896](https://github.com/microsoft/testfx/pull/8896). See also [TestFilterContext](#testfiltercontext), [TestFilterProvider](#testfilterprovider), and [TestFilterResult](#testfilterresult).

### ITestHostHandle

An experimental MTP interface (`Microsoft.Testing.Platform.Extensions.TestHostControllers.ITestHostHandle`, `[Experimental("TPEXP")]`) representing the lifecycle of a test host started by an [ITestHostLauncher](#itesthostlauncher). Exposes: `WaitForExitAsync(CancellationToken)`, `ExitCode`, `HasExited`, `Terminate`, `IDisposable`, and an optional `string? Identifier` for diagnostics — free-form and could be a PID string, container id, AUMID token, `host:pid`, or `null`; the platform never uses it for control flow. Returned by `ITestHostLauncher.LaunchTestHostAsync`. Introduced in [PR #9454](https://github.com/microsoft/testfx/pull/9454).

### ITestHostLauncher

An experimental MTP interface (`Microsoft.Testing.Platform.Extensions.TestHostControllers.ITestHostLauncher`, `[Experimental("TPEXP")]`) that lets an extension replace the default `Process.Start` used to start the out-of-process test host. Register via `ITestHostControllersManager.AddTestHostLauncher(...)`. The platform assembles all arguments, environment variables, and the IPC pipe, then delegates the actual launch to `LaunchTestHostAsync(TestHostLaunchContext, CancellationToken)`; the launcher returns an [ITestHostHandle](#itesthosthandle) and the platform resumes ownership of monitoring and exit-code reconciliation. At most one launcher may be registered per run. Motivating scenario: packaged Windows apps (UWP / WinUI) that require AUMID activation rather than `Process.Start`. See `docs/RFCs/017-TestHost-Launcher.md` and [PR #9454](https://github.com/microsoft/testfx/pull/9454). See also [Microsoft.Testing.Extensions.PackagedApp](#microsofttestingextensionspackagedapp).

## J

### JSON-RPC Protocol

The communication protocol used between a test runner executable (server) and a client (IDE, CLI, or CI tool). Based on [JSON-RPC 2.0](https://www.jsonrpc.org/specification), it defines messages for test discovery (`testing/discoverTests`), test execution (`testing/runTests`), result reporting, debugger attachment, and telemetry.

### JUnitReport

An MTP extension (`Microsoft.Testing.Extensions.JUnitReport`) that emits a JUnit-style XML test report at the end of a test run. The report conforms to the Jenkins/Surefire `<testsuites><testsuite><testcase>` schema and is accepted by Jenkins (`junit` step), GitLab CI (`junit:` artifact reports), Azure DevOps (`PublishTestResults@2` with `testResultsFormat: 'JUnit'`), CircleCI, GitHub Actions test reporters, and most other CI tooling. MTP's hierarchical [TestNode](#testnode) tree is preserved as a `<property name="testpath" value="…"/>` element inside each `<testcase>`, allowing tools to reconstruct hierarchy. Auto-registers via the `TestingPlatformBuilderHook` MSBuild item declared in the package's `buildMultiTargeting` props (imported by the `build` and `buildTransitive` props), so adding a `<PackageReference>` to the package is sufficient — no opt-in property is required at the package level. When using [MSTest.Sdk](#mstestsdk), the package is not added by default; opt in with `<EnableMicrosoftTestingExtensionsJUnitReport>true</EnableMicrosoftTestingExtensionsJUnitReport>` to have MSTest.Sdk add the `<PackageReference>` for you. The stable extension follows the platform package version and preserves its API, CLI and documented XML semantics within that major version. See the [package compatibility policy](../src/MTP/Microsoft.Testing.Extensions.JUnitReport/PACKAGE.md#compatibility). It is not supported in NativeAOT mode (MSTest.Sdk emits a build warning) or VSTest mode. Enable via `--report-junit`; override filename with `--report-junit-filename`.

## L

### Lean 4

A theorem prover and interactive proof assistant used in this project for [Formal Verification (FV)](#formal-verification-fv). Lean 4 proofs are written in the `formal-verification/lean/FVSquad/` directory and compiled via `lake build`. The CI workflow (`lean-proofs.yml`) automatically builds and checks these proofs.

### Lean–C# Correspondence (FV)

A document (`formal-verification/CORRESPONDENCE.md`) that records how each [Lean 4](#lean-4) formal model corresponds to its C# source counterpart. For every [FV Target](#fv-target) it captures the type/function mappings, deliberate approximations and simplifications, properties explicitly excluded from the model, and open questions for maintainer review. Auto-generated and maintained by the [Lean Squad](#lean-squad) FV agent.

### Lean Squad

An automated agentic workflow (`.github/workflows/lean-squad.md`) that manages the formal verification lifecycle for this project. It identifies [FV Targets](#fv-target), extracts informal specs, writes [Lean 4](#lean-4) formal models, and maintains the Lean–C# correspondence documentation.

### --list-tests json

An optional argument value for the MTP `--list-tests` command-line option that switches test discovery output from the default human-readable text to a machine-readable JSON document emitted on stdout. Introduced in [PR #8280](https://github.com/microsoft/testfx/pull/8280).

| Invocation | Behavior |
| --- | --- |
| `--list-tests` | Default human-readable text output (unchanged) |
| `--list-tests text` | Explicit alias for the default text mode |
| `--list-tests json` | JSON document on stdout; banner, progress, and per-test text are suppressed; errors go to stderr |

The JSON document conforms to **schema v1**: a top-level object with `schemaVersion` (integer) and `tests` (array). Each test entry always includes `uid` and `displayName`, and optionally includes `type` (assembly full name, namespace, type name, method name, arity, return type, parameter types — from `TestMethodIdentifierProperty`), `location` (file path, start/end lines — from `TestFileLocationProperty`), `traits` (from `TestMetadataProperty`), and `properties` (from `SerializableKeyValuePairStringProperty`). Absent fields are omitted rather than emitted as `null`; `traits` and `properties` are arrays of `{ key, value }` objects so duplicate keys are preserved. The `schemaVersion` field is incremented on any breaking schema change.

## M

### MemberConditionAttribute

An MSTest attribute (`[MemberConditionAttribute]`) in `Microsoft.VisualStudio.TestTools.UnitTesting` that conditionally controls whether a test class or test method runs based on the value of one or more `public static bool` members (property, field, or parameterless method) on a specified type. Accepts a [ConditionMode](#conditionmode) argument and one or more member names; when multiple names are supplied they are combined with logical AND — the condition is met only when every referenced member is `true`. Each `[MemberConditionAttribute]` instance forms its own group, so stacking multiple attributes on the same target is also combined with AND. Throws `InvalidOperationException` at test discovery time if a referenced member cannot be resolved, surfacing typos as errors rather than silent skips. The attribute is not inherited — applying it to a base class does not affect derived classes. Introduced in [PR #9071](https://github.com/microsoft/testfx/pull/9071). Inherits from [ConditionBaseAttribute](#conditionbaseattribute).

### MSTEST0086 (redundant test method attribute)

An MSTest analyzer (`RedundantTestMethodAttributeAnalyzer`, informational severity, enabled by default) that flags a method-level attribute as redundant when the containing `[TestClass]` already establishes equivalent or more restrictive behavior, so the method-level copy has no effect. Covered attribute pairs include `[OSCondition]`, `[ArchitectureCondition]`, `[CICondition]`, `[DoNotParallelize]`, `[ResourceLock]`, `[Retry]`, `[Ignore]`, `[TestCategory]`, `[TestProperty]`, `[DeploymentItem]`, and `[DependsOn]`. A companion C# code fix (`RedundantTestMethodAttributeFixer`) removes the flagged attribute. Introduced in [PR #11267](https://github.com/microsoft/testfx/pull/11267). See also [ResourceLockAttribute](#resourcelockattribute).

### MSTEST0087 (duplicate DataRow display name)

An MSTest analyzer (`DuplicateDataRowDisplayNameAnalyzer`, warning severity, enabled by default) that flags a `[DataRow(DisplayName = "...")]` argument on a `[TestMethod]` when another `[DataRow]` on the same method already declares the same non-blank `DisplayName`. Duplicate display names produce ambiguous or colliding test-result identities in reports and test explorers. Comparison is ordinal (case-sensitive) and only considers explicit non-blank `DisplayName` values — missing, null, empty, or whitespace-only names are not compared. Introduced in [PR #11409](https://github.com/microsoft/testfx/pull/11409).

### MSTEST0089 (conflicting data-row display names)

An MSTest analyzer (`ConflictingDataRowDisplayNamesAnalyzer`, warning severity, enabled by default) that reports constant `DisplayName` and `ArgumentsDisplayName` values supplied together on `[DataRow]`, `new DataRowAttribute(...)`, or `new TestDataRow<T>(...)` when the full name makes the non-blank argument label ineffective. A blank full name is unset on `DataRowAttribute`, but any non-null full name takes precedence on `TestDataRow<T>`. Null or blank argument labels, values not known at compile time, generated code, and custom derived attributes are not reported. Remove `ArgumentsDisplayName` to preserve the existing full name, or remove `DisplayName` to retain the method name with the argument label. The analyzer does not change runtime precedence.

### MSTEST0094 (timed test should observe cancellation token)

An MSTest analyzer (`TestWithTimeoutShouldObserveCancellationTokenAnalyzer`, informational severity, enabled by default) that reports a test method with a positive timeout that never reads the test cancellation token (`TestContext.CancellationToken`, a trailing `CancellationToken` parameter, or a `TestContext` passed to a helper). MSTest cancels that token when the timeout elapses, so a test that ignores it can keep running after the timeout. Configure the global timeout for tests without `[Timeout]` by mirroring it in `.editorconfig` or `.globalconfig` as `mstest_test_timeout`, because the analyzer cannot read runsettings or `testconfig.json`.

### MSTest

Microsoft's unit testing framework for .NET. Provides attributes (`[TestClass]`, `[TestMethod]`, `[DataRow]`, etc.), assertions (`Assert`), and lifecycle hooks for writing and organizing tests. Packaged as `MSTest.TestFramework`, `MSTest.TestAdapter`, `MSTest.Analyzers`, and `MSTest.Sdk`.

### MSTest Runner

The self-contained test runner mode for MSTest, built on top of Microsoft.Testing.Platform. When `IsTestingPlatformApplication` is set, the test project compiles into a standalone executable that runs tests directly without requiring `dotnet test` or `vstest.console`.

### MSTest.Sdk

An MSBuild project SDK that configures MSTest, its runner, and selected Microsoft.Testing.Platform extensions. A minimal project needs only the SDK and a target framework:

```xml
<Project Sdk="MSTest.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
</Project>
```

Specify the SDK version in the `Sdk` attribute (`MSTest.Sdk/x.y.z`) or through the `msbuild-sdks` section of `global.json`.

#### Runner mode

Runner selection uses the following precedence:

| `UseVSTest` | `PublishAot` | Mode | Result |
| --- | --- | --- | --- |
| `true` | Any value | VSTest | Adds `Microsoft.NET.Test.Sdk` and uses `MSTest.TestAdapter`; MTP extension properties are not supported |
| `false` (default) | `true` | NativeAOT | Builds a self-contained MTP test application using `MSTest.SourceGeneration`; only the NativeAOT-compatible extension subset is available |
| `false` (default) | Unset or `false` | ClassicEngine (MSTest runner) | Builds an executable MTP test application and supports the full extension configuration |

UWP and WinUI use the MTP default. For a packaged application, MSTest.Sdk starts its full-trust app-model sidecar controller and activates the selected package application as the test host; `UseVSTest=true` remains an explicit legacy opt-in.

`IsTestApplication` controls whether the project is an executable test application or a reusable test library. It defaults to `true`, except for .NET Standard targets where it defaults to `false`. Set it to `false` for a project that contains shared test helpers or inherited tests and is referenced by an executable test project:

```xml
<Project Sdk="MSTest.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <IsTestApplication>false</IsTestApplication>
  </PropertyGroup>
</Project>
```

In ClassicEngine and VSTest modes, test libraries receive `MSTest.TestFramework` but do not receive the adapter, runner, or testing extensions. Reference the library from an `IsTestApplication=true` project that supplies the executable test host. NativeAOT is intended for executable test applications; its source-generation, platform MSBuild, TrxReport, and CodeCoverage references are added even if `IsTestApplication=false`.

#### Extension profiles

`TestingExtensionsProfile` controls the predefined extension set in ClassicEngine mode:

| Value | Extensions enabled automatically |
| --- | --- |
| `Default` (default) | TrxReport and CodeCoverage |
| `AllMicrosoft` | Everything in `Default`, plus CrashDump, HangDump, HotReload, Retry, AzureDevOpsReport, GitHubActionsReport, HtmlReport, and Fakes |
| `None` | No extensions |

Set an individual `Enable*` property to `false` to remove an extension supplied by a ClassicEngine profile, or to `true` to opt into an extension independently. CtrfReport, JUnitReport and OpenTelemetry are opt-in; none are enabled by any profile. `EnableMicrosoftTestingExtensionsPackagedApp` is independent of profiles and defaults to `true` for packaged WinUI and UWP test applications because it is required to register and activate the test host; set it to `false` only when a custom launcher owns activation. In NativeAOT mode, profiles enable only TrxReport and CodeCoverage.

| Property | `Default` | `AllMicrosoft` | `None` | NativeAOT | VSTest |
| --- | --- | --- | --- | --- | --- |
| `EnableMicrosoftTestingExtensionsTrxReport` | On | On | Off | Supported | Build error |
| `EnableMicrosoftTestingExtensionsCodeCoverage` | On | On | Off | Supported | Build error |
| `EnableMicrosoftTestingExtensionsCrashDump` | Off | On | Off | Not added; emits warning if enabled | Build error |
| `EnableMicrosoftTestingExtensionsHangDump` | Off | On | Off | Not added; emits warning if enabled | Build error |
| `EnableMicrosoftTestingExtensionsHotReload` | Off | On | Off | Not added; emits warning if enabled | Build error |
| `EnableMicrosoftTestingExtensionsRetry` | Off | On | Off | Not added; emits warning if enabled | Build error |
| `EnableMicrosoftTestingExtensionsAzureDevOpsReport` | Off | On | Off | Not added; emits unsupported warning | Build error |
| `EnableMicrosoftTestingExtensionsGitHubActionsReport` | Off | On | Off | Not added; emits unsupported warning | Build error |
| `EnableMicrosoftTestingExtensionsHtmlReport` | Off | On | Off | Not available | Build error |
| `EnableMicrosoftTestingExtensionsFakes` | Off | On | Off | Not available | Not added |
| `EnableMicrosoftTestingExtensionsCtrfReport` | Off | Off | Off | Not available | Build error |
| `EnableMicrosoftTestingExtensionsJUnitReport` | Off | Off | Off | Not added; emits unsupported warning | Build error |
| `EnableMicrosoftTestingExtensionsOpenTelemetry` | Off | Off | Off | Not available | Build error |
| `EnableMicrosoftTestingExtensionsPackagedApp` | Packaged WinUI/UWP | Packaged WinUI/UWP | Packaged WinUI/UWP | Packaged WinUI/UWP | Build error |
| `EnableAspireTesting` | Off | Off | Off | Build error | Supported |
| `EnablePlaywright` | Off | Off | Off | Build error | Supported |
| `EnableWindowsUIAutomation` | Off | Off | Off | Build error | Supported |
| `EnableMSTestReadyToRun` | Off | Off | Off | Build error | Build error |

Individual extension toggles remain unset and disabled when a profile does not enable them. This differs from explicitly setting a toggle to `false`: VSTest rejects any non-empty MTP extension toggle. NativeAOT warnings and errors are reported during the build. Properties marked "Not available" or "Not added" do not add their package in NativeAOT mode.

#### Platform integration and version properties

| Property | Behavior |
| --- | --- |
| `TestingPlatformDotnetTestSupport` | Deprecated compatibility integration used by `dotnet test` before the .NET SDK introduced native MTP runner selection. Do not set it in new projects; select `Microsoft.Testing.Platform` through `global.json` instead. For test applications it defaults to `true` with .NET SDK 9 and earlier, and remains unset/disabled with .NET SDK 10 and later. |
| `EnableMicrosoftTestingPlatform` | Advanced version-alignment escape hatch. When `true` for an `IsTestApplication=true` ClassicEngine or NativeAOT project, adds an explicit `Microsoft.Testing.Platform` package reference using `MicrosoftTestingPlatformVersion`. It is ignored for test libraries and VSTest. It is normally unnecessary and does not select the runner or change `IsTestingPlatformApplication`. |
| `EnableMSTestSourceGeneration` | Adds `MSTest.SourceGeneration` to non-NativeAOT projects. For reusable test libraries, it also adds `MSTest.TestAdapter`, which provides the runtime hooks referenced by generated code. .NET Standard is not supported because the adapter does not ship compatible runtime hooks. NativeAOT projects always include source generation. |
| `MSTestVersion` | Overrides the versions of the MSTest framework, adapter, and source generator supplied by the SDK. |
| `MSTestWindowsUIAutomationVersion` | Overrides the `MSTest.Windows.UIAutomation` package version added when `EnableWindowsUIAutomation=true`. The package version defaults to the MSTest.Sdk version. |
| `MicrosoftTestingExtensionsPackagedAppVersion` | Overrides the packaged-app launcher version supplied to packaged WinUI and UWP MTP projects. |

`EnableMSTestRunner` is set by MSTest.Sdk and should not normally be set by projects. Component-specific properties such as `MicrosoftTestingPlatformVersion`, `MicrosoftTestingExtensionsCommonVersion`, and the individual `MicrosoftTestingExtensions*Version` properties are advanced version-alignment controls.

For assembly-level parallelization properties, see [MSTestParallelizeScope / MSTestParallelizeWorkers](#mstestparallelizescope--mstestparallelizeworkers).

### MSTest.SourceGeneration

A Roslyn C# source-generator package (`MSTest.SourceGeneration`) that enables MSTest test projects to be published with Native AOT (`PublishAot=true`) or trimming (`PublishTrimmed=true`) without IL2026/IL3050 warnings or `MissingMethodException` failures at runtime. At compile time the generator scans all `[TestClass]`-decorated types and emits a `[ModuleInitializer]`-decorated registration method containing `[DynamicDependency]` hints and a pre-resolved `MethodInfo` dictionary, replacing the per-startup `Assembly.GetTypes()` and `Type.GetMethods()` reflection scans. MSTest.Sdk includes the package automatically for NativeAOT projects; set `<EnableMSTestSourceGeneration>true</EnableMSTestSourceGeneration>` to opt in for other configurations. Without MSTest.Sdk, add a `<PackageReference>` to `MSTest.SourceGeneration`. Existing test code needs no changes. Several shapes are outside the generator's current scope (generic test classes, inherited `[TestClass]`, `file`-local types, etc.) — see `docs/source-generator/design.md` for the full scope and known limitations.

### MSTest.Windows.UIAutomation

A [MSTest.Sdk](#mstestsdk)-integrated package (`MSTest.Windows.UIAutomation`) that provides desktop UI Automation helpers for tests targeting a Windows target framework (e.g., `net8.0-windows`); the SDK errors at build time if the project's `TargetFramework` does not resolve to the `windows` target platform identifier. Opt in with `<EnableWindowsUIAutomation>true</EnableWindowsUIAutomation>`, which adds the package reference and (when `ImplicitUsings` is enabled) an implicit `using Microsoft.VisualStudio.TestTools.UnitTesting.Windows.UIAutomation;`. `MSTestWindowsUIAutomationVersion` overrides the package version, defaulting to the MSTest.Sdk version. Introduced in [PR #10862](https://github.com/microsoft/testfx/pull/10862).

### MSTestParallelizeScope / MSTestParallelizeWorkers

MSBuild properties that let users opt in to MSTest assembly-level parallelization without authoring a C# source file. Setting `<MSTestParallelizeScope>` emits `[assembly: Parallelize(Scope = ExecutionScope.X)]`; setting `<MSTestParallelizeWorkers>` emits `[assembly: Parallelize(Workers = N)]`; both together emit `[assembly: Parallelize(Scope = …, Workers = …)]`. Setting scope to `None` emits `[assembly: DoNotParallelize]` instead. Both properties require `GenerateAssemblyInfo` to be `true` and act via the standard `AssemblyAttribute` MSBuild item. Introduced in [PR #8233](https://github.com/microsoft/testfx/pull/8233).

### MSTestTestFramework

The native `ITestFramework` implementation that drives MSTest directly on Microsoft.Testing.Platform without routing execution through the [VSTestBridge](#vstestbridge). Introduced as part of RFC 018 (`docs/RFCs/018-Native-MTP-Integration-For-MSTest.md`) and shipped across several phases in [PR #9706](https://github.com/microsoft/testfx/pull/9706), [#9743](https://github.com/microsoft/testfx/pull/9743), [#9748](https://github.com/microsoft/testfx/pull/9748), and [#9755](https://github.com/microsoft/testfx/pull/9755) (MSTest 4.4).

In the native path the engine (`TestExecutionManager`, `UnitTestDiscoverer`) still operates on MSTest's own neutral models (`UnitTestElement`, `FrameworkTestResult`). At the host boundary three native seams replace the former VSTest intermediaries:

| Native seam | Role |
| --- | --- |
| `MtpUnitTestElementSink` | Converts discovered `UnitTestElement`s to `TestNodeUpdateMessage` (replaces VSTest `ITestCaseDiscoverySink`) |
| `MtpTestResultRecorder` | Converts `FrameworkTestResult` to `TestNodeUpdateMessage` (replaces VSTest `IFrameworkHandle`) |
| `MSTestTestNodeConverter` | Shared converter mapping `UnitTestElement` + `FrameworkTestResult` to a fully-populated MTP `TestNode` |

`MSTestTestFramework` obtains `IConfiguration`, `IOutputDevice`, and `ICommandLineOptions` from MTP's `IServiceProvider`, and reads `IMessageBus` and `ITestExecutionFilter` from the per-request `ExecuteRequestContext`/request objects — eliminating the VSTest `IRunContext`/`IRunSettings` round-trip and the double object-model conversion that the bridge imposed. As of MSTest 4.4, MSTest no longer references `Microsoft.Testing.Extensions.VSTestBridge` on the MTP code path; the [VSTestBridge](#vstestbridge) extension is still used by NUnit, Expecto, and other third-party VSTest adapters. The VSTest adapter path (real VSTest host via `MSTestDiscoverer`/`MSTestExecutor`) is unaffected.

See RFC 018 (`docs/RFCs/018-Native-MTP-Integration-For-MSTest.md`) for the design.

### Mutation testing module

A unit of the weekly mutation-testing workflow (`.github/workflows/mutation-testing.yml`) that runs [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/) against one source project and its selected test projects. Modules are declared in `eng/mutation-testing/modules.json`, which assigns each module a weekday group, its test projects, and an optional shard count. Every source project with compiled production code must appear either as a module or in `excludedProjects` with a pinned list of its C# files, so new code cannot escape mutation testing silently. Each module can run on a different target framework and runner, and a large module can be split into shards by a stable hash of each source file's repository-relative path. A daily run covers only that day's group; the `all` option runs the full calibration matrix. See [weekly mutation coverage](decisions/weekly-mutation-coverage.md) and the [inventory README](../eng/mutation-testing/README.md).

### MTP

See **Microsoft.Testing.Platform**.

### Microsoft.Testing.Platform (MTP)

A lightweight, extensible test platform for .NET that serves as a modern alternative to VSTest. MTP ships as a NuGet package (`Microsoft.Testing.Platform`) and provides the core infrastructure for running tests: command-line parsing, test session management, result reporting, and an extension model. Test frameworks (e.g., MSTest, xUnit adapters) and extensions (e.g., CrashDump, HangDump) plug into MTP.

### Microsoft.Testing.Platform.AI

A NuGet package (`Microsoft.Testing.Platform.AI`) that provides AI extensibility abstractions for Microsoft.Testing.Platform. It defines the [IChatClientProvider](#ichatclientprovider) interface and leverages [Microsoft.Extensions.AI](https://www.nuget.org/packages/Microsoft.Extensions.AI) types so that test frameworks and extensions can consume Large Language Model (LLM) capabilities — flaky test analysis, crash dump analysis, test failure root-cause analysis, and more — without implementing provider-specific logic. This package ships the **abstractions only**; an AI provider implementation such as [Microsoft.Testing.Extensions.AzureFoundry](#azurefoundry) must also be registered to supply actual AI capabilities. See `docs/microsoft.testing.platform/001-AI-Extensibility.md` for the design RFC.

### Microsoft.Testing.Platform.ServerMode.Client.Sources

A source-only NuGet package that provides a client implementation for launching and communicating with an MTP test host running in [Server Mode](#server-mode). Its C# sources are compiled as internal types directly into the consuming project, avoiding a runtime dependency or separate assembly while keeping the client wire-compatible with the MTP server protocol. Added in [PR #10085](https://github.com/microsoft/testfx/pull/10085).

### Microsoft.Testing.Extensions.Configuration

An experimental MTP extension (`Microsoft.Testing.Extensions.Configuration`, `[TPEXP]`) that imports an externally owned `Microsoft.Extensions.Configuration.IConfiguration` as a read-only snapshot while the MTP application is built. The default order is `2`, after MTP command-line and environment sources and before `testconfig.json`. Reload notifications and later mutations are intentionally not propagated, and MTP does not dispose the external configuration.

### Microsoft.Testing.Extensions.Hosting

An experimental MTP extension (`Microsoft.Testing.Extensions.Hosting`, `[TPEXP]`) that runs MTP inside an application-owned `IHost` through `RunTestingPlatformAsync()`. It borrows the host's configuration and logger factory, applies borrowed `ITestingPlatformBuilderConfigurator` services before the caller registration callback, starts the host before MTP is built, links both the caller cancellation token and host stopping to MTP cooperative cancellation, returns the MTP exit code, and stops the host afterward without disposing it or creating a second Microsoft.Extensions dependency-injection container. Set `<TestingPlatformHostFactory>Contoso.Tests.TestHost.CreateHost</TestingPlatformHostFactory>` to generate the C#, Visual Basic, or F# composition; the parameterless factory returns `Task<IHost>`, receives no MTP arguments, and transfers disposal ownership to generated code. See the [ASP.NET Core and Aspire samples](../samples/public/MTPHostIntegration).

### MSTest.Extensions.Hosting

An experimental MSTest integration (`MSTest.Extensions.Hosting`, `[MSTESTEXP]`) that lets a hosted MTP application construct MSTest test classes from its caller-owned Microsoft.Extensions service provider. Opt in with `builder.Services.AddMSTestTestClassInjection()`. Each test invocation, data row, and retry receives a new dependency-injection scope; MSTest owns the activation lease, disposes the test instance after `TestCleanup`, then disposes the scope, while the host and root provider remain caller-owned. The package produces deterministic build errors for NativeAOT, browser WebAssembly, AOT compilation, and source-generated execution in this first reflection-based version.

### Microsoft.Testing.Extensions.Logging

An experimental MTP extension (`Microsoft.Testing.Extensions.Logging`, `[TPEXP]`) that bridges Microsoft Testing Platform diagnostic logs to any `Microsoft.Extensions.Logging` provider (e.g., Console, Serilog, Application Insights, OpenTelemetry exporters). Register via `AddMicrosoftExtensionsLogging()` on `ITestApplicationBuilder`, passing either an existing `ILoggerFactory` or a configuration delegate for the logging builder. The minimum log level is bounded by the platform's effective diagnostic level; per-category filters in the `ILoggingBuilder` can narrow but not widen it. MTP core (`Microsoft.Testing.Platform`) does not depend on `Microsoft.Extensions.Logging`; this package provides an additive opt-in bridge only. Currently **experimental** — API surface may change without notice. See `docs/RFCs/013-Microsoft-Extensions-Bridges.md` for the design.

### Microsoft.Testing.Extensions.PackagedApp

An MTP extension (`Microsoft.Testing.Extensions.PackagedApp`) that enables testing packaged Windows apps by registering the layout with the `PackageManager` and activating it by AUMID through the [ITestHostLauncher](#itesthostlauncher) extension point, rather than a plain `Process.Start`. `packagedClassicApp`/`win32App` hosts receive normal `argv` (including classic AppContainer hosts); `windowsApp`/UWP hosts call `PackagedAppExtensions.GetTestApplicationArguments(LaunchActivatedEventArgs.Arguments)` before creating the MTP builder to restore the same logical arguments. For a selected AppContainer application, the launcher also contributes its exact package SID through `ITestHostControllerConnectionAuthorizer`, and the platform grants only the minimum controller-pipe client rights. Register via `builder.AddPackagedAppDeployment()`, or simply by referencing the package (its MSBuild props register the hook). The launcher only enables itself when the test application is a packaged layout — a manifest in the app's own directory, or an ancestor `AppxManifest.xml` whose `Application/@Executable` resolves back to the app directory — so referencing it from an **unpackaged** app does not force the test host controller process model or copy the build output; `TESTINGPLATFORM_PACKAGEDAPP_LAUNCHER` (`auto`/`always`/`never`) overrides that decision. MSTest.Sdk uses a full-trust sidecar controller to apply this path to classic UWP, modern UWP, packaged WinUI, and AppContainer-configured WinUI without VSTest. Introduced in [PR #9454](https://github.com/microsoft/testfx/pull/9454); AUMID activation added in [PR #9970](https://github.com/microsoft/testfx/pull/9970). See also [ITestHostLauncher](#itesthostlauncher) and [docs/winui-testing.md](winui-testing.md).

### Microsoft.Testing.Extensions.Telemetry

An optional, opt-in MTP extension (`Microsoft.Testing.Extensions.Telemetry`) that sends usage telemetry about Microsoft.Testing.Platform itself to help the MTP team prioritize improvements. It is separate from the customer-configurable [OpenTelemetry extension](#opentelemetry-extension): it exports through its own private OpenTelemetry pipeline to Azure Monitor and does not configure or send data through your application's OpenTelemetry pipeline. Telemetry is disabled when `TESTINGPLATFORM_TELEMETRY_OPTOUT` or `DOTNET_CLI_TELEMETRY_OPTOUT` is set to `1` or `true`. In IDE-hosted JSON-RPC (server mode) runs, the platform forwards telemetry events to the host, which owns the export. The export pipeline moved from the Application Insights SDK to OpenTelemetry in [PR #12857](https://github.com/microsoft/testfx/pull/12857). See the [decision record](decisions/mtp-product-telemetry-export.md).

## N

### NopFilter

A built-in MTP test filter that matches no tests. Used primarily in scenarios where filtering is required by the API but no tests should be selected (e.g., for dry-run or diagnostic purposes).

## O

### Orchestrator

A component in MTP that coordinates multi-process test execution. One orchestrator runs per process. Multiple enabled orchestrators can participate in the same invocation if they opt into distinct stages: Selection, Distribution, Repetition, then Recovery. Each outer stage launches the next as a child; Retry runs in Recovery. See the [composition contract](decisions/multiple-test-orchestrators.md#phase-2-process-nesting-ordered-by-stage).

### OpenTelemetry extension

An MTP extension (`Microsoft.Testing.Extensions.OpenTelemetry`) that exposes test-session activities and metrics using the [OpenTelemetry](https://opentelemetry.io/) standard. `AddTestingPlatformDiagnostics()` activates the MTP diagnostics producer; application-owned providers configured through `HostApplicationBuilder`, Aspire ServiceDefaults, or another composition root subscribe with `AddTestingPlatformInstrumentation()`. For generated hosting, `<TestingPlatformOpenTelemetryMode>HostOwned</TestingPlatformOpenTelemetryMode>` contributes a builder hook that calls only `AddTestingPlatformDiagnostics()` and never creates a second provider, exporter, resource identity, or container. Setting the `TESTINGPLATFORM_OTEL_PROCESS_METRICS` environment variable opts in to test-host process resource metrics (`test.host.process.cpu.time`, `test.host.process.memory.working_set`, `test.host.process.memory.private`, `test.host.process.cpu.logical_count`), which cover only the test host process and exclude child processes. The focused `AddTestingPlatformTestResource()` and `AddTestingPlatformCIResource()` helpers add test and CI metadata without replacing application-owned `service.*`, host, OS, or process identity. See the [`HostApplicationBuilder` sample](../samples/public/MTPOTel).

### OSC 7501 program status

In the MTP 3.0 development version, Microsoft.Testing.Platform writes a terminal progress signal as an OSC 7501 escape sequence (`ESC ] 7501 ; state=<state>:app=mtp ESC \`) so that a terminal can show whether a test run is `working`, `idle`, `done`, or `error` without parsing screen text. The sequence is written only to an ANSI-capable interactive console (or when `--ansi on` is passed explicitly); it is never written in server mode, `--list-tests` JSON output, or when `--progress off` is set. Each record replaces the previous one until a final record is written. Normal completion reports `done` or `error`; explicit user cancellation reports `idle`. On .NET on Linux or macOS, SIGTERM also reports `idle` if no final record has been written. When a framework publishes a sealed [determinate progress](#determinate-progress) plan, the `working` record may also carry a `progress=<0-99>` value (for example `ESC ] 7501 ; state=working:progress=42:app=mtp ESC \`). Terminals that do not support the sequence are expected to ignore it.

### OSConditionAttribute

An MSTest attribute (`[OSConditionAttribute]`) in `Microsoft.VisualStudio.TestTools.UnitTesting` that conditionally controls whether a test assembly, test class, or test method runs based on the current operating system. Accepts a [ConditionMode](#conditionmode) argument and an `OperatingSystems` flags enum value (combinable values: `Linux`, `OSX`, `Windows`, `FreeBSD`). The single-argument overload defaults to `ConditionMode.Include`. The attribute is not inherited — applying it to a base class does not affect derived classes. Inherits from [ConditionBaseAttribute](#conditionbaseattribute).

Use an assembly guard to restrict every test in an assembly without repeating the attribute on each class:

```csharp
[assembly: OSCondition(OperatingSystems.Windows)]
```

Assembly, class, and method conditions are combined with AND, so a class or method cannot re-enable a test excluded by its assembly. Existing condition grouping applies independently within each scope. An excluded assembly produces skipped results with the condition's `IgnoreMessage` (or its default reason), without running assembly, class, or test initialization or cleanup. MSTEST0084 recognizes an assembly guard when checking consistency with `SupportedOSPlatform` and `UnsupportedOSPlatform` metadata. Use compatible framework and adapter packages containing this support; older adapters do not enforce assembly conditions.

### OutputCaptureMode

An internal MSTest output-capture mode selected through the RunSettings setting `<MSTestV2><CaptureTraceOutput>...</CaptureTraceOutput></MSTestV2>`. It controls how Console/Trace output produced while a test runs is handled and whether `TestContext.Write` and `TestContext.WriteLine` output is echoed live. Backed by the internal `TestOutputCaptureMode` enum with three values:

| Value | Behavior |
| --- | --- |
| `None` | Output is not captured; Console/Trace writes flow to their normal destination. Equivalent to the legacy `CaptureTraceOutput=false`. |
| `Result` (default) | Output is captured and attached to the test result, then surfaced once the test completes. Equivalent to the legacy `CaptureTraceOutput=true`. |
| `Live` | Console/Trace output is captured and attached to the test result **and** additionally echoed live to the original console as the test runs. `TestContext.Write` and `TestContext.WriteLine` output remains buffered in the completed result and is also echoed live, similar to xUnit's `showLiveOutput` option. |

The `CaptureTraceOutput` setting accepts the mode names as well as the legacy boolean form, with `true` mapped to `Result` and `false` mapped to `None`. The modes were introduced in [PR #10013](https://github.com/microsoft/testfx/pull/10013), and live streaming for `TestContext.Write` and `TestContext.WriteLine` was added in [PR #10040](https://github.com/microsoft/testfx/pull/10040).

## P

### --partition index/count

A native MSTest option (for example, `--partition 2/4`) that selects one numbered part of a test assembly. `index` and `count` are positive decimal integers; partitions are numbered from `1` through `count`, so `1/1` selects the same work as an ordinary run. The option does not start extra processes or enable in-process parallelism. To spread work across machines, run each index in a separate CI job with the same count, test binaries, and selection inputs. It requires an MSTest build that includes partition selection and is not a VSTest option. See [MSTest partitioning](mstest-partitioning.md).

### Playwright

The `Microsoft.Playwright.MSTest.v4` integration for browser end-to-end tests. When using [MSTest.Sdk](#mstestsdk), set `<EnablePlaywright>true</EnablePlaywright>` to add the package and its implicit using. This feature is supported in the default MSTest runner and VSTest modes, but not when `PublishAot=true`; MSTest.Sdk emits a build error for that combination.

### PlannedTest

A sealed class (`Microsoft.VisualStudio.TestTools.UnitTesting.PlannedTest`, currently `[Experimental("MSTESTEXP")]`) that describes a test that has been discovered and passed the active filter for the current assembly, before execution begins. Exposes the test's `FullyQualifiedTestClassName`, `TestName`, `TestDisplayName`, `AssemblyPath`, `ManagedTypeName`, `ManagedMethodName`, source file location (`DeclaringFilePath`, `DeclaringLineNumber`), `TestCategories` (from `[TestCategory]`), and `TestProperties` (from `[TestProperty]` and [TestPropertiesBaseAttribute](#testpropertiesbaseattribute)-derived attributes). Instances are accessed via `TestRun.Current.PlannedTests`. Data-driven tests whose rows are resolved only at execution time (non-serializable data, `TestDataSourceUnfoldingStrategy.Fold` set via `[TestMethod(UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Fold)]`, `[DataSource]`) appear as a single `PlannedTest` entry rather than one per row. See also [TestRun](#testrun) and RFC 014 (`docs/RFCs/014-TestRun-Current-PlannedTests.md`).

### --progress

An MTP terminal-reporter command-line option that controls progress output during a test run. Accepts three values:

| Value | Behavior |
| --- | --- |
| `auto` (default) | Update progress in place on cursor-capable terminals; emit bounded durable progress on non-cursor terminals. Test-host controllers, `--list-tests`, and server mode do not render progress. |
| `on` | Same as `auto` |
| `off` | Suppress all progress output |

Introduced in [PR #9145](https://github.com/microsoft/testfx/pull/9145) as a replacement for the former `--no-progress` flag. MTP 2.x accepts `--no-progress` as a deprecated alias; MTP 3 removes that application option, so use `--progress off`. This does not remove the native SDK's separately parsed `dotnet test --no-progress` option.

On CI, piped, and redirected non-cursor terminals, a progress line is emitted after
60 seconds without visible reporter output. Hidden passing results do not postpone
it. The line reports cumulative completed/failed counts, active modules, and the
age of the last test completion (or that no test has completed yet); a heartbeat
does not imply that work completed. `MTP_PROGRESS_SILENCE_SECONDS` overrides this
interval and `0` disables it. Slow-test notices retain their independent
`MTP_PROGRESS_SLOW_TEST_SECONDS` threshold and exponential backoff. The threshold
can also be set with `platformOptions:slowTestThresholdSeconds` in
`testconfig.json`; the environment variable takes precedence and `0` disables
slow-test notices.

Non-cursor run summaries place the verdict, aggregate counts, and failures before
artifact paths. Successful module results already printed at completion are not
repeated in the final summary. Artifact paths and failure diagnostics remain
available in full; cursor-capable interactive output is unchanged.

Experimental: on cursor-capable terminals, setting `MTP_PROGRESS_SCROLL_REGION` to
`1`, `true`, `on`, or `enable` pins in-place progress to reserved bottom rows using a
terminal scroll region, so text that tests write directly to the console is no longer
overwritten or erased by progress redraws. It is off by default and has no effect on
non-cursor output or with `--progress off`. See the
[decision record](decisions/scroll-region-progress.md) and
[#4425](https://github.com/microsoft/testfx/issues/4425).

### PropertyBag

An MTP class (`Microsoft.Testing.Platform.Extensions.Messages.PropertyBag`) that holds a typed collection of `IProperty` instances attached to a [TestNode](#testnode). Extension authors populate a `PropertyBag` with properties such as `TimingProperty`, `TestFileLocationProperty`, and `TestMetadataProperty` to communicate rich metadata about a test to the platform and to other extensions. A `PropertyBag` enforces that at most one `TestNodeStateProperty` may be present at a time.

## Q

### QuiescentPointAttribute

An experimental MSTest attribute (`Microsoft.VisualStudio.TestTools.UnitTesting.QuiescentPointAttribute`, `[Experimental("MSTESTEXP")]`) that marks a public static method for invocation at a quiescent point. After every `testInterval` completed tests, MSTest stops admitting new tests, waits until every admitted test and its class or assembly fixture work has finished, runs the method, and then resumes scheduling. The method must take a single `TestContext` parameter and return `void`, `Task`, or `ValueTask`. Use it to sample or reset shared process state, such as static caches or environment variables, without racing concurrently running tests. Exceptions thrown by the method are reported as warnings and do not fail any test. A non-positive `testInterval` disables the quiescent point.

## R

### ReadyToRun builds

An opt-in [MSTest.Sdk](#mstestsdk) feature that reduces test host startup time. Set `<EnableMSTestReadyToRun>true</EnableMSTestReadyToRun>` to precompile the MSTest and Microsoft.Testing.Platform assemblies of a .NET 6+ test application with ReadyToRun during a regular `dotnet build`. By default only those assemblies are compiled (`<MSTestReadyToRunScope>Core</MSTestReadyToRunScope>`, four compiler runs in a default project); set the scope to `All` to compile every NuGet package assembly, including extensions and their dependencies. The test assembly and project references stay IL-only, so editing tests does not trigger recompilation; package images are reused until a package, the SDK, the ReadyToRun compiler, the runtime pack or the runtime identifier changes. The build output becomes runtime-specific for the current machine (for example `bin/Release/net10.0/win-x64/`), and `dotnet publish` of the project also produces ReadyToRun output; publish ignores the scope and follows the SDK's ReadyToRun settings, which by default compile every assembly, including the test assembly and project references. `dotnet msbuild -t:Publish` publishes the build's images instead unless `-p:_IsPublishing=true` is passed. The build always compiles one image per assembly, even when `PublishReadyToRunComposite` is set. The first build pays the compilation cost, so consider disabling it on CI, for example with `Condition=" '$(ContinuousIntegrationBuild)' != 'true' "`. The feature is only available with the default MSTest runner; VSTest and `PublishAot=true` emit a build error.

### ResourceLockAttribute

An MSTest attribute (`[ResourceLockAttribute]` in `Microsoft.VisualStudio.TestTools.UnitTesting`, applicable to classes and methods, `AllowMultiple = true`, `Inherited = true`) that declares a named shared resource a test or test class contends on, so the in-assembly parallel scheduler serializes it only against other tests declaring the same resource key — instead of forcing a whole class or assembly to opt out of parallelization with `[DoNotParallelizeAttribute]`. The resource is an opaque, ordinal case-sensitive string key with no hierarchical meaning; prefer `const` fields or the built-in `WellKnownResources` constants (`CurrentDirectory`, `EnvironmentVariables`, `Console`) over inline literals so a typo becomes a compile error rather than a silent race. The optional `Mode` property is a `ResourceAccessMode` (`ReadWrite`, the default and exclusive; or `Read`, which allows concurrent readers and blocks only against a writer). Locking scope is the current test host process only — it does not coordinate across processes or machines. What forms a locking "chunk" depends on `ParallelizeAttribute.Scope`: under `ExecutionScope.ClassLevel` (the default) the chunk is the whole class, so a class-level lock is held across every test plus `[ClassInitialize]`/`[ClassCleanup]`; under `ExecutionScope.MethodLevel` each test acquires and releases its locks individually. If a test is also marked `[DoNotParallelizeAttribute]`, that attribute takes precedence and the declared locks have no effect. This attribute is the recommended replacement for broad `[DoNotParallelizeAttribute]` usage where only a specific shared resource — not the whole class — needs serialization; the repository runs a dedicated recurring "ResourceLock refactoring" workflow that narrows existing `[DoNotParallelizeAttribute]` usages to `[ResourceLockAttribute]` where appropriate (see PRs [#11192](https://github.com/microsoft/testfx/pull/11192), [#11210](https://github.com/microsoft/testfx/pull/11210), [#11229](https://github.com/microsoft/testfx/pull/11229)).

### Retry

An MTP extension (`Microsoft.Testing.Extensions.Retry`) that automatically re-runs failed tests a configurable number of times by restarting the test host and filtering each new run to the tests that failed previously. It is independent from MSTest's in-process [`RetryAttribute`](#retryattribute) and [`RetryBaseAttribute`](#retrybaseattribute). When both mechanisms are enabled, their attempt counts multiply: a test using `[Retry(n)]` can run up to `(n + 1) * (--retry-failed-tests + 1)` times, so avoid combining them unless that is intended.

### RetryAttribute

An MSTest attribute (`Microsoft.VisualStudio.TestTools.UnitTesting.RetryAttribute`) that retries a failed or timed-out test within the same test-host run. It can be applied to a test method or test class and supports a maximum retry count, a delay between attempts, and constant or exponential backoff. It derives from [`RetryBaseAttribute`](#retrybaseattribute), which can be used to implement a custom retry policy. See also the process-level [`Microsoft.Testing.Extensions.Retry`](#retry) extension.

### RetryBaseAttribute

An MSTest extensibility point (`Microsoft.VisualStudio.TestTools.UnitTesting.RetryBaseAttribute`) for implementing custom in-process retry policies. A derived attribute overrides the experimental `[Experimental("MSTESTEXP")]` method `ExecuteAsync(RetryContext)`, inspects the initial failed results, invokes the supplied test delegate for each retry attempt, and returns every attempt in a [`RetryResult`](#retryresult). The implementation owns the retry loop and decides when to stop. The attribute can be applied to a test method or test class; a method-level attribute takes precedence over a class-level attribute, and class-level attributes are not inherited.

### RetryContext

An experimental MSTest structure (`Microsoft.VisualStudio.TestTools.UnitTesting.RetryContext`, `[Experimental("MSTESTEXP")]`) passed to `RetryBaseAttribute.ExecuteAsync`. `FirstRunResults` contains the results from the initial failed or timed-out execution, and `ExecuteTaskGetter` re-executes the test and returns the next attempt's results. See also [`RetryBaseAttribute`](#retrybaseattribute) and [`RetryResult`](#retryresult).

### RetryResult

An experimental MSTest class (`Microsoft.VisualStudio.TestTools.UnitTesting.RetryResult`, `[Experimental("MSTESTEXP")]`) used by custom [`RetryBaseAttribute`](#retrybaseattribute) implementations to return retry attempts in execution order through `AddResult`. `AllResults` exposes every added attempt. Under Microsoft.Testing.Platform, earlier attempts are reported as superseded and the last attempt determines the test outcome; VSTest receives only the final attempt.

### RFC

Request for Comments document in the `docs/RFCs/` folder. RFCs describe design decisions, proposed features, and implementation details for MSTest and MTP.

### Runner policy

The authoritative final exit verdict of a test invocation, shown separately from the raw test counts in the GitHub Actions step summary and the Azure DevOps summary. The shared renderer prints it as `**Runner policy:** ✅ accepted · exit code **0**` when the exit code is `Success` (for example, because `--ignore-exit-code` mapped a failing code to `0`), or `❌ failed` for any other code, followed by the exit-code name and its reason. The line is omitted unless the SDK supplies an authoritative run summary. An accepted policy describes only the exit: failed tests remain in the counts and failure details. See [CI diagnostic context](decisions/ci-diagnostic-context.md#authoritative-policy-follow-up).

## S

### SequenceOrder

A public enum in `Microsoft.VisualStudio.TestTools.UnitTesting` that controls whether elements must appear in the same position when comparing sequences with `Assert.AreSequenceEqual` and `Assert.AreNotSequenceEqual`. Values: `InOrder` (0, default) — elements must appear in the same order in both sequences (LINQ `SequenceEqual` semantics); `InAnyOrder` (1) — elements may appear in any order, but each element must appear the same number of times in both sequences (multiset equality). Introduced in [PR #8334](https://github.com/microsoft/testfx/pull/8334).

### Server Mode

An MTP execution mode in which the test host process runs as a server and communicates with a client (such as an IDE, CLI, or CI tool) over the [JSON-RPC Protocol](#json-rpc-protocol). The client can initialize the server, request test discovery or execution, receive test updates, and stop the server when finished.

### --shard-count N

A Microsoft.Testing.Platform option that distributes one test module across N local child processes. Each shard runs one MSTest [partition](mstest-partitioning.md) (`i/N`) exactly once, with at most N child processes running concurrently, bounded by the logical CPU count. MTP owns scheduling, cancellation, and the aggregate exit code; the framework owns partitioning. The option is exposed only when the test framework declares support through `ITestPartitioningCapability`, and local process distribution requires .NET 10 or later. Use relative report filenames under the results directory for per-shard isolation; explicitly configured absolute report filenames or external output paths are not rewritten and may collide. Reports are not merged across shards, and Retry runs independently inside each shard. Passing `--shard-count` and `--partition` together on the command line is invalid. This is the Distribution stage of the [orchestrator](#orchestrator). Added in [PR #12625](https://github.com/microsoft/testfx/pull/12625). See [MSTest partitioning](mstest-partitioning.md#shard-one-invocation-across-local-processes).

### showMessage negotiation

An optional [Server Mode](#server-mode) capability (`capabilities.testing.showMessage`) that lets a client request the `client/showMessage` JSON-RPC method instead of the legacy `client/log` for user-facing output. The server only switches methods after the client requests support and the server acknowledges it in the initialization response; missing or `false` support retains `client/log`. Both methods carry the same `{level, message}` payload, so acknowledgment selects the transport method only — it is not exclusive rendering, and a client displaying both console and RPC output may see duplicates. Introduced in [PR #11712](https://github.com/microsoft/testfx/pull/11712).

### Skipped test

A test result reported with `SkippedTestNodeStateProperty`: the test framework intentionally did not run the test in this invocation. Causes include `[Ignore]`, [ConditionBaseAttribute](#conditionbaseattribute)-derived conditions such as [CIConditionAttribute](#ciconditionattribute), explicit-only tests that were not requested (for example, xUnit.net `[Fact(Explicit = true)]`), a runtime `Assert.Skip`, and MSTest's `Assert.Inconclusive` (unless `MapInconclusiveToFailed` is enabled). A skip means "not applicable in this run", whatever the mechanism. A test that should have run but could not, such as one whose required environment is missing on a CI agent, should fail rather than skip: use a condition that only allows the skip outside CI, or, for tests that report MSTest's `Assert.Inconclusive`, set `MapInconclusiveToFailed` (RunSettings) or `mstest:execution:mapInconclusiveToFailed` ([`testconfig.json`](#testconfigjson)) to `true`. That setting only turns inconclusive results into failures; other skip mechanisms such as `[Ignore]`, condition attributes, and `Assert.Skip` still report skipped. Use `--zero-tests-policy strict` to fail a run in which every test was skipped. Reports keep skipped tests distinct from passed and failed tests: [TRX](#trx-test-results-xml) writes `NotExecuted`, JUnit writes `<skipped/>`, CTRF writes `skipped`, and the [AzureDevOpsReport](#azuredevopsreport) publisher writes `NotExecuted`. Azure DevOps counts `NotExecuted` results in its pass-rate denominator, so a run with skipped tests shows less than 100% even when every executed test passed. This is tracked in [microsoft/azure-pipelines-tasks#23009](https://github.com/microsoft/azure-pipelines-tasks/issues/23009). See [skipped tests and the pass rate](decisions/skipped-tests-pass-rate.md).

## T

### TestArchitectures

A `[Flags]` public enum in `Microsoft.VisualStudio.TestTools.UnitTesting` that specifies one or more processor architectures used with [ArchitectureConditionAttribute](#architectureconditionattribute). Available only on .NET (not .NET Framework). Flag values: `X86`, `X64`, `Arm`, `Arm64`, `Wasm`, `S390x`, `LoongArch64`, `Armv6`, `Ppc64le`, and (on .NET 9+) `RiscV64`. Values may be combined with bitwise OR to target multiple architectures (e.g. `TestArchitectures.X64 | TestArchitectures.Arm64`). The enum is named `TestArchitectures` rather than `Architecture` to avoid clashing with `System.Runtime.InteropServices.Architecture`, following the same pluralised `[Flags]`-enum pattern as `OperatingSystems`. Introduced in [PR #9233](https://github.com/microsoft/testfx/pull/9233).

### TestAttemptId

An experimental MSTest property (`Microsoft.VisualStudio.TestTools.UnitTesting.TestContext.TestAttemptId`, `[Experimental("MSTESTEXP")]`, type `Guid?`) that identifies one framework invocation of a test. MSTest assigns a new value before global test initialization and keeps the same value through the constructor, initialization, test body, disposal, and global cleanup of that invocation. Each data row and each in-process retry receives its own value. Fixture contexts and runs executed by older adapters have no attempt ID and report `null`. The value is execution-context-local, so an asynchronous continuation from an earlier attempt does not observe a later attempt's identity. Having an attempt ID does not mean the attempt is still running. `TestContext.TestRunCount` remains the one-based in-process retry number and is not a substitute for this identifier.

### testconfig.json

The per-project configuration file for Microsoft.Testing.Platform, placed at the project root and read at test startup. Supports multiple top-level sections; a key one is `environmentVariables`, which declares environment variables to set on the test host process — mirroring the `<EnvironmentVariables>` element of legacy `.runsettings` and removing the need to write a custom `ITestHostEnvironmentVariableProvider` (see `docs/microsoft.testing.platform/002-TestConfig-EnvironmentVariables.md`). When either `environmentVariables` or `environmentVariableDefaults` is non-empty, MTP activates the **controller process model**: the launching process becomes the controller, configures the child's environment in `ProcessStartInfo`, and spawns the test host as a child process. This happens even when every default is already satisfied by a non-empty inherited value. CLI `--list-tests` skips the controller and neither applies nor validates the environment settings in either section. See [environmentVariableDefaults](#environmentvariabledefaults) for the fallback rules.

### TestContainer

An abstract base class (`TestFramework.ForTestingMSTest.TestContainer`) in the internal [`TestFramework.ForTestingMSTest`](../test/Utilities/TestFramework.ForTestingMSTest) framework used to unit-test MSTest itself. Any class that inherits from `TestContainer` is treated as a test class; every `public` parameterless method on that class is treated as a test — no `[TestClass]` or `[TestMethod]` attributes are needed. The constructor runs before each test and `Dispose(bool)` runs after each test. This framework is used only in `test/UnitTests/TestFramework.UnitTests`; all other test projects in this repository use standard MSTest or MTP.

### TestCoverageMessage

A public sealed class in `Microsoft.Testing.Platform.Extensions.Messages` (extends `DataWithSessionUid`) published to the MTP message bus by a coverage collector to report a single coverage measurement. Carries: `Scope` ([CoverageScope](#coveragescope)), `Metric` ([CoverageMetric](#coveragemetric)), `CoveredCount`, `CoverableCount` (both `long`), `ProducerId` (a stable, non-empty collector identifier), and optionally `CustomMetricName` (when `Metric == CoverageMetric.Custom`). The platform's [ITestCoverageResult](#itestcoverageresult) aggregator consumes these messages using last-write-wins correlation on the full key `(SessionUid, ProducerId, Scope, Metric, CustomMetricName)`. `Percentage` is a convenience computed property. Introduced in [PR #9896](https://github.com/microsoft/testfx/pull/9896). See also [TestCoverageThresholdMessage](#testcoveragethresholdmessage), [TestCoverageReportMessage](#testcoveragereportmessage).

### TestCoverageReportMessage

A public sealed class in `Microsoft.Testing.Platform.Extensions.Messages` (extends `DataWithSessionUid`) published by a coverage collector to register a rich coverage report artifact. Carries `ReportPath` (path to the file on disk), `Format` ([CoverageReportFormat](#coveragereportformat)), `ProducerId`, and optionally `CustomFormatName` (when `Format == CoverageReportFormat.Custom`). The platform stores a [CoverageReportReference](#coveragereportreference) per unique `(SessionUid, ProducerId, ReportPath)` key and exposes it through [ITestCoverageResult](#itestcoverageresult). Deep consumers such as HTML/UI report generators use this reference to locate and parse the artifact. Introduced in [PR #9896](https://github.com/microsoft/testfx/pull/9896). See also [TestCoverageMessage](#testcoveragemessage), [TestCoverageThresholdMessage](#testcoveragethresholdmessage).

### TestCoverageThresholdMessage

A public sealed class in `Microsoft.Testing.Platform.Extensions.Messages` (extends `DataWithSessionUid`) published by a coverage collector to report the result of a coverage threshold evaluation. Carries the same metric identification as [TestCoverageMessage](#testcoveragemessage) plus: `Aggregation` ([CoverageAggregation](#coverageaggregation)), `AggregatedOver` (optional [CoverageScopeLevel](#coveragescopelevel)), `ActualPercentage`, `RequiredPercentage`, `HasCoverableData`, `TreatNoDataAsFailure`, and `Passed` (derived: a threshold with no coverable data passes unless `TreatNoDataAsFailure` is set). When any threshold message has `Passed == false`, `ITestCoverageResult.HasThresholdFailure` returns `true`; an otherwise-successful run then exits with `CoverageThresholdFailed`, while an existing non-success exit code retains precedence. Introduced in [PR #9896](https://github.com/microsoft/testfx/pull/9896). See also [TestCoverageMessage](#testcoveragemessage), [ITestCoverageResult](#itestcoverageresult).

### TestExecution

An experimental MTP sealed class (`Microsoft.Testing.Platform.Extensions.TestFramework.TestExecution`, `[Experimental("TPEXP")]`) that represents one canonical test execution occurrence, obtained by calling `ExecuteRequestContext.StartTestExecutionAsync(dataProducer, inProgressMessage)` with an in-progress `TestNodeUpdateMessage`. It gives a test framework adapter a single object to run the test body through — via `Run`/`RunAsync` (optionally returning a value) — so any registered execution-activity tracking (for example, telemetry spans) wraps the callback consistently, and to publish the ordered result messages through `CompleteAsync(resultMessages, executionEndTime)`. Disposing an uncompleted `TestExecution` abandons it without inventing an outcome or publishing a result. Replaces ad hoc, adapter-owned `TestExecutionActivityBroker` plumbing that MSTest's own adapter previously wired up manually; MSTest's `MtpTestResultRecorder` was updated to use it in the same change. Introduced in [PR #11630](https://github.com/microsoft/testfx/pull/11630). See also [ExecuteRequestContext](#executerequestcontext), [OpenTelemetry extension](#opentelemetry-extension).

### TestFilterContext

A sealed MSTest class (`Microsoft.VisualStudio.TestTools.UnitTesting.TestFilterContext`, `[Experimental("MSTESTEXP")]`) passed to `ITestFilter.Filter()`. Exposes test metadata available **without loading the test type**. Always-populated: `FullyQualifiedName`, `DisplayName`, `MethodName`, `Source` (assembly file path). Optionally populated — parsed from the managed name with no reflection or type-load: `Namespace`, `ClassName`, `ManagedTypeName`, `ManagedMethodName`, `MethodArity`, `ParameterTypeFullNames`. Test metadata: `Categories`, `Traits`, `Priority`. Uses a parameterless constructor with mutable properties (no `init`) so new fields can be added additively in future releases without breaking existing callers. Introduced in [PR #8896](https://github.com/microsoft/testfx/pull/8896). See also [ITestFilter](#itestfilter).

### TestFilterProvider

An MSTest assembly-level attribute (`[assembly: TestFilterProvider(typeof(T))]` in `Microsoft.VisualStudio.TestTools.UnitTesting`, `[Experimental("MSTESTEXP")]`) that registers an [ITestFilter](#itestfilter) implementation for the test assembly. `AllowMultiple = false` — applying more than one raises error `UTA079`. The filter type must be non-generic and instantiable (a concrete class or a struct, but not `ref struct`), implement `ITestFilter`, and have a public parameterless constructor; violations produce `UTA074`–`UTA077` (`UTA073` is reported separately when the `[TestFilterProvider]` marker itself fails to load from the assembly). Because the filter type is passed as a `Type`, none of those requirements are checked by the compiler; the `MSTEST0081` analyzer reports them at build time instead. When targeting .NET, the generic variant `[assembly: TestFilterProvider<T>]` (`TestFilterProviderAttribute<TFilter>`, constrained to `ITestFilter, new()`) enforces the interface and constructor requirements through the type system; the rest are still only reported by `MSTEST0081`. Both attributes are sealed and implement the internal `ITestFilterProviderAttribute` contract, so the set of shapes that can register a filter is closed to exactly those two. The adapter resolves the shipped non-generic attribute through its own concrete type and consults `ITestFilterProviderAttribute` only once its metadata probe has seen a generic marker, so a newer adapter running against an older `MSTest.TestFramework` — which has neither the contract nor the generic attribute — still discovers the non-generic registration instead of failing with `UTA073`. Mixing the two forms in one assembly is still `UTA079` (the compiler does not see it as a duplicate attribute because they are distinct types, so `MSTEST0081` reports it). The generic form is deliberately unavailable on .NET Framework, whose reflection stack throws `NotSupportedException` ("Generic types are not valid.") when it materializes a generic custom attribute. Introduced in [PR #8896](https://github.com/microsoft/testfx/pull/8896). See also [ITestFilter](#itestfilter).

### TestFilterResult

A readonly MSTest struct (`Microsoft.VisualStudio.TestTools.UnitTesting.TestFilterResult`, `[Experimental("MSTESTEXP")]`) returned by `ITestFilter.Filter()` that declares the filtering decision for a test. Three static members:

- `TestFilterResult.Run` — execute the test normally.
- `TestFilterResult.Drop` — silently exclude the test (zero `[AssemblyInitialize]` / `[ClassInitialize]` cost, no result emitted).
- `TestFilterResult.Skip(string reason)` — mark the test Skipped (outcome: `Skipped`) with the given reason (throws `ArgumentNullException` if `reason` is `null`, `ArgumentException` if empty or whitespace-only).

The underlying `TestFilterAction` enum values are `Run = 0`, `Drop = 1`, `Skip = 2`. Introduced in [PR #8896](https://github.com/microsoft/testfx/pull/8896). See also [ITestFilter](#itestfilter).

### TestHostExecutionOrchestratorMiddleware

An experimental MTP interface (`Microsoft.Testing.Platform.Extensions.TestHostOrchestrator.ITestHostExecutionOrchestratorMiddleware`, `[TPEXP]`) that composes a single-invocation boundary around the one active [Orchestrator](#orchestrator) (`ITestHostExecutionOrchestrator`) invocation for a run. Register middleware with `ITestHostOrchestratorManager.AddTestHostExecutionOrchestratorMiddleware(Func<IServiceProvider, ITestHostExecutionOrchestratorMiddleware>)` (the extension method on `TestHostOrchestratorManagerExtensions`, which throws `NotSupportedException` if the manager does not implement the optional `ITestHostExecutionOrchestratorMiddlewareManager` capability). Middleware is composed outermost-first in registration order — the first middleware registered is the outermost layer, the last is innermost, closest to the wrapped orchestrator — with no numeric ordering key. Each middleware's `next` delegate can be invoked at most once, and that invocation must begin before the middleware method returns or throws; a middleware that invokes `next` must return its downstream exit code unchanged (it cannot rewrite the verdict), while a middleware that never invokes `next` (short-circuiting the pipeline) must return a non-success exit code. This v1 composition boundary preserves the existing single-orchestrator-per-run model, legacy orchestrator registration, `--retry-failed-tests` behavior, handshake metadata, and protocol semantics; it does not provide typed multi-run retry, stress, sharding, or protocol metadata composition. Introduced in [PR #11607](https://github.com/microsoft/testfx/pull/11607).

### TestNode

A core MTP class (`Microsoft.Testing.Platform.Extensions.Messages.TestNode`) that represents a single test item — either discovered or executed. Each `TestNode` carries a unique `Uid` (`TestNodeUid`), a human-readable `DisplayName`, and a [PropertyBag](#propertybag) of typed properties (state, timing, file location, metadata, etc.). `TestNode` instances are published to the `IMessageBus` by test framework adapters during discovery and execution phases.

### TestPropertiesBaseAttribute

An abstract MSTest attribute base class (`Microsoft.VisualStudio.TestTools.UnitTesting.TestPropertiesBaseAttribute`) for custom attributes that apply several test properties at once, such as a `[TestFeature]` attribute that emits `Component`, `Feature`, and `Owner`. A derived attribute passes the name/value pairs to the protected constructor, which snapshots them into `Properties`. The pairs become traits like those from `[TestProperty]`: they can be filtered on, are reported as test metadata, and appear in `TestContext.Properties` and `PlannedTest.TestProperties`. Derived attributes should declare their own `AttributeUsage`, because reflection honors only the concrete attribute type's usage when collecting inherited attributes. See `docs/decisions/multi-property-test-attributes.md`.

### TestRun

A static ambient class (`Microsoft.VisualStudio.TestTools.UnitTesting.TestRun`, currently `[Experimental("MSTESTEXP")]`) that exposes run-wide information about the currently executing test session via `TestRun.Current` (type `ITestRunInfo`). `Current` is never `null`: before discovery is complete for an assembly it returns an empty `ITestRunInfo`; once the adapter has finished filtering, `Current.PlannedTests` contains one [PlannedTest](#plannedtest) per test that will run. Unlike `TestContext.Current` (which is `null` outside test execution), `TestRun.Current` is accessible from `[AssemblyInitialize]`, helper classes, fixtures, and extension code. Scoped per process and per AppDomain (on .NET Framework). See also [PlannedTest](#plannedtest) and RFC 014 (`docs/RFCs/014-TestRun-Current-PlannedTests.md`).

### TestTempDirectory

A `TestContext` property (`Microsoft.VisualStudio.TestTools.UnitTesting.TestContext.TestTempDirectory`, `string?`) that returns a scratch directory unique to the currently executing test. The directory is created lazily on first access, and each test, including each `[DataRow]` case, gets its own. Its contents are deleted when the test passes and retained when it fails, or when a passing test registers a file in it as a result attachment via `AddResultFile`. Setting the `MSTEST_TEST_TEMP_DIRECTORY_RETAIN` environment variable to `1` or `true` retains it regardless of outcome. Use it instead of a shared path, so parallel tests do not race on the same files. See [RFC 021 - Per-test temporary directory](RFCs/021-Per-Test-Temporary-Directory.md).

### TFM (Target Framework Moniker)

A short string that identifies a specific .NET target framework (e.g., `net9.0`, `net48`, `netstandard2.0`). Used to distinguish test runs across multiple frameworks in multi-targeted projects.

### Timeout grace period

An opt-in, experimental MSTest setting that gives a cooperatively canceled test method a bounded window to finish after its `[Timeout]` deadline. Set it with `TestTimeoutGracePeriod` in RunSettings or `mstest:timeout:gracePeriod` in [`testconfig.json`](#testconfigjson), in milliseconds. The default `0` disables it. When the deadline passes, the test's cancellation token is canceled as usual. If the test then completes within the grace period, MSTest reports the ordinary timeout failure. If it does not, MSTest reports the attempt immediately as an unresponsive timeout failure, naming the test and its attempt ID, and stops waiting for it. The still-running body is not terminated. Process restart and dump collection remain the host's responsibility, so use the [HangDump](#hangdump) extension for evidence. Set `RecycleOnUnresponsiveTest` in RunSettings or `mstest:timeout:recycleOnUnresponsiveTest` in `testconfig.json` (default `false`) to stop starting new tests in that process after an unresponsive attempt; tests that have not started are reported as not run and name the unresponsive test.

### TrxReport

An MTP extension (`Microsoft.Testing.Extensions.TrxReport`) that generates a `.trx` (Test Results XML) file upon test session completion. TRX files are the standard Visual Studio and Azure DevOps test result format.

### TRX (Test Results XML)

The XML-based test result file format used by Visual Studio, Azure DevOps, and `vstest.console`. Contains test run metadata, individual test outcomes, error messages, and stack traces. Generated by the **TrxReport** extension. The TRX schema (`vstst.xsd`) has no dedicated skipped outcome, so [skipped tests](#skipped-test) are written as `NotExecuted`, matching VSTest's TRX logger.

### --trx-mode

A TRX extension option (`--trx-mode in-process` or `--trx-mode out-of-process`, requires `--report-trx`) that selects how a [TRX](#trx-test-results-xml) report is produced. `out-of-process` uses a TRX controller, which is the default on supported platforms and can recover a report after the test host crashes, hangs, or is terminated. `in-process` generates the report without a controller, so it cannot recover a report in those cases. Added in [PR #12318](https://github.com/microsoft/testfx/pull/12318).

### TreeNodeFilter

An MTP component (`TreeNodeFilter.cs`) that evaluates filter expressions against test node properties to select which tests to run. Filter expressions support Boolean algebra: `&` (AND), `|` (OR), `!` (NOT), and property comparisons (e.g., `/**[Tag=Smoke]`). Wildcard patterns (`*`) are supported in both path segments and property values. Internally, filter expressions are parsed into a `FilterExpression` tree and evaluated recursively.

## U

### UseUwpTools

An MSBuild property consumed by [MSTest.Sdk](#mstestsdk) to explicitly select the modern UWP application model. The desktop Visual Studio UWP targets set `UseUwpTools=true` automatically, after MSTest.Sdk has already declared its package references and before those packages select their specialized assemblies; MSTest.Sdk preserves the UWP application model during that earlier evaluation while `UseUwpTools` is still unset. Set `<UseUwpTools>false</UseUwpTools>` alongside `<UseUwp>true</UseUwp>` to consume UWP XAML references from a non-UWP MTP test application — this selects the ordinary MSTest assemblies and the direct MTP runner instead of UWP package activation. See [docs/winui-testing.md](winui-testing.md). Adopted as the MSTest.Sdk application-model selector in [PR #11614](https://github.com/microsoft/testfx/pull/11614).

## V

### VideoRecorder

An experimental MTP extension (`Microsoft.Testing.Extensions.VideoRecorder`, `[Experimental("TPEXP")]`, ships as `1.0.0-alpha`) that records the screen during a test run using an external **ffmpeg** process and attaches the produced video clips as session artifacts. Recording is **continuous** — not started/stopped per test — to avoid races with parallel tests: the extension runs a rolling segment mux throughout the session and losslessly slices per-test clips (or a single chaptered session video) from timing data after each test completes.

| Option | Values | Description |
| --- | --- | --- |
| `--capture-video` | *(none)*, `on-failure`, `always` | Enable recording. Default retention: `on-failure` (keep only failing-test clips). |
| `--capture-video-granularity` | `test` (default), `session` | One clip per test, or one chaptered video for the whole session. |
| `--capture-video-source` | `screen` (default), `window` | Full screen, or the current-process window (Windows; falls back to screen on headless/CI). |
| `--capture-video-max-duration` | seconds | Rolling buffer cap — keep ~the last N seconds on disk. |
| `--capture-video-chapters` | `on` (default), `off` | Chapter bookmarks in the per-session video. |
| `--capture-video-args` | any string | Extra arguments forwarded to ffmpeg. |

Register via `builder.AddVideoRecorderProvider()`. See `src/MTP/Microsoft.Testing.Extensions.VideoRecorder/DESIGN.md` for format and licensing notes. Introduced in [PR #9377](https://github.com/microsoft/testfx/pull/9377).

### VSTest

Microsoft's previous-generation test platform (`vstest.console.exe`, `Microsoft.TestPlatform.*`). MSTest v2 originally ran on top of VSTest. MTP is the modern successor to VSTest, offering better performance and a simplified extension model.

### VSTestBridge

An MTP extension (`Microsoft.Testing.Extensions.VSTestBridge`) that provides backward compatibility for test adapters written against the VSTest API. Allows existing VSTest-based test frameworks and adapters (NUnit, Expecto, and third-party VSTest adapters) to run on MTP without a full rewrite. Note: as of MSTest 4.4, **MSTest no longer depends on VSTestBridge** on the MTP code path — MSTest uses [MSTestTestFramework](#mstesttestframework) as a native `ITestFramework` instead (see RFC 018 in `docs/RFCs/018-Native-MTP-Integration-For-MSTest.md` and [PR #9755](https://github.com/microsoft/testfx/pull/9755)).
