# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/)

## <a name="5.0.0" />[5.0.0] - Unreleased

See full log [of v4.5.3...main](https://github.com/microsoft/testfx/compare/v4.5.3...main)

For the Microsoft.Testing.Platform changes included with this release, see [3.0.0](Changelog-Platform.md#3.0.0).

### Breaking changes

* For calls to `Assert.HasCount`, `Assert.IsEmpty`, and `Assert.IsNotEmpty` with a statically typed `IQueryable<T>`, overload resolution now selects provider-side operations instead of enumerable evaluation. The new overloads also make explicit-generic null/default calls such as `Assert.IsEmpty<int>(default!)` ambiguous (`CS0121`) across all three assertion families, even without queryable calls. Cast to `IEnumerable<T>` to retain enumerable behavior or disambiguate these calls, for example `Assert.IsEmpty<int>((IEnumerable<int>)default!)`, in [#12603](https://github.com/microsoft/testfx/pull/12603).
* Remove `StringAssert` and `CollectionAssert`. Use the corresponding `Assert` APIs; the [complete migration table](decisions/legacy-assertion-removal.md#complete-collection-migration) covers every collection assertion, comparer differences, and custom extension hooks. See [#12354](https://github.com/microsoft/testfx/issues/12354).
* Remove the obsolete, unused `TestResult.InnerResultsCount`, `DatarowIndex`, and `ReturnValue` properties. Stop reading or assigning these properties; they had no supported effect. See [#12312](https://github.com/microsoft/testfx/issues/12312).
* Remove the deprecated `mstest:orderTestsByNameInClass` configuration fallback. Move the setting to `mstest:execution:orderTestsByNameInClass`; the flat key is now ignored. See [#12312](https://github.com/microsoft/testfx/issues/12312).
* Remove the .NET Framework `microsoft.visualstudio.qualitytools` (Beta2) app.config section fallback. Rename its section declaration and element to `microsoft.visualstudio.testtools`; app.config data-source support remains available with the canonical name. See [the configuration-section migration decision](decisions/mstest-appconfig-section-migration.md).

* Seal `DiscoverInternalsAttribute`, `DoNotParallelizeAttribute`, `ParallelizeAttribute`, `TestDataSourceDiscoveryAttribute`, `STATestClassAttribute`, `WinUITestTargetAttribute`, and the UWP/WinUI `UITestMethodAttribute` implementations. Use `TestClassAttribute` or `TestMethodAttribute` for custom execution attributes. `DataRowAttribute` remains extensible, including its `GetDisplayName` override point. See [#7374](https://github.com/microsoft/testfx/issues/7374) and [#12212](https://github.com/microsoft/testfx/pull/12212).
* Remove `DataTestMethodAttribute`. Replace `[DataTestMethod]` with `[TestMethod]` for data-driven tests. Unlike `DataTestMethodAttribute`, `TestMethodAttribute` is not inherited: explicitly apply `[TestMethod]` to overrides that previously inherited `[DataTestMethod]` from a virtual base method, or those overrides will no longer be discovered. See [#7374](https://github.com/microsoft/testfx/issues/7374) and [#12212](https://github.com/microsoft/testfx/pull/12212).
* Raise the minimum compiler host for `MSTest.Analyzers` and its code fixes to Roslyn 4.14: Visual Studio 2022 17.14 or .NET SDK 9.0.300 or newer. Roslyn is supplied by the host, not bundled with the package; older hosts can continue using `MSTest.Analyzers` 4.x. See [#10446](https://github.com/microsoft/testfx/issues/10446) and [#12201](https://github.com/microsoft/testfx/pull/12201).
* Drop .NET 8 and .NET 9 support from MSTest, including the framework, adapter, SDK, hosting and UI Automation packages, and the modern UWP/WinUI assets. The supported modern .NET targets are .NET 10 and .NET 11; .NET Framework, .NET Standard and classic UWP assets remain where previously provided, in [#12185](https://github.com/microsoft/testfx/pull/12185).
* Remove `DeploymentItemAttribute` from the .NET Standard 2.0 assembly. Projects using `[DeploymentItem]` must target a supported .NET Framework or .NET version; deployment remains unsupported for UWP and WinUI, in [#12223](https://github.com/microsoft/testfx/pull/12223).
* On modern .NET, create per-run directories when deployment is enabled even if no deployment items are present. `TestRunDirectory`, `ResultsDirectory`, `TestRunResultsDirectory`, and `TestResultsDirectory` no longer fall back to the assembly directory; `DeploymentDirectory` is unchanged. Set `mstest:deployment:createDirectoriesWithoutDeploymentItems` to `false` to restore v4 behavior. See [#12598](https://github.com/microsoft/testfx/issues/12598).

### Added

* Add `Assert.ContainsOnly` for collections whose elements must all match a predicate, report the first offending index and value for it and predicate-based `Assert.DoesNotContain`, and extend MSTEST0037 to guide positive LINQ `All` assertions. See [#12260](https://github.com/microsoft/testfx/issues/12260).
* Add `IQueryable<T>` overloads for `Assert.HasCount`, `Assert.IsEmpty`, and `Assert.IsNotEmpty` that use provider-side scalar operations. Explicitly viewing the query as `IEnumerable<T>` retains enumerable behavior, in [#12603](https://github.com/microsoft/testfx/pull/12603).
* Add the `DiscoverReferencedAssemblyFixtureProviders` setting to opt out of discovery through referenced assemblies while retaining explicitly marked providers on the test assembly. Automatic reference discovery remains the default, in [#12589](https://github.com/microsoft/testfx/pull/12589).
* Add [`--partition index/count`](mstest-partitioning.md) to native MSTest applications on Microsoft.Testing.Platform for deterministic class-preserving CI selections, keeping declared dependency components together and preserving normal filtering, Retry, and zero-test policies. Relates to [#4068](https://github.com/microsoft/testfx/issues/4068).
* Add method-level `[ExpectedDuration(milliseconds)]` budgets that warn on final passed or failed results exceeding their reported duration budget without changing outcomes, cancellation, or timeout behavior. See [#12245](https://github.com/microsoft/testfx/issues/12245).
* Support assembly-level `OSCondition` attributes, combining them with class and method conditions and skipping excluded tests before fixture initialization. The framework and adapter must both support the assembly-level condition, in [#12388](https://github.com/microsoft/testfx/pull/12388).
* Add opt-in `mstest:execution:preloadReferencedAssemblies` / `PreloadReferencedAssemblies` to load direct and transitive references before the first test starts. This moves assembly-loading work rather than guaranteeing a faster run, in [#12624](https://github.com/microsoft/testfx/pull/12624).
* Add MSTEST0091 to suppress CA1515 for public MSTest test classes, and add MSTEST0092 and MSTEST0093 to detect invalid combinatorial data and test attribute values, in [#12538](https://github.com/microsoft/testfx/pull/12538) and [#12627](https://github.com/microsoft/testfx/pull/12627).
* Add MSTEST0094 to report test methods that run with cooperative cancellation, through `[Timeout]` or the `mstest_cooperative_cancellation_timeout` and `mstest_test_timeout` analyzer configuration, but never observe the test cancellation token.
* Add MSTEST0037 suggestions for type, identity, regular-expression, sign, range, and element-type assertions, and improve analyzer diagnostics and safe fixes, in [#12610](https://github.com/microsoft/testfx/pull/12610), [#12626](https://github.com/microsoft/testfx/pull/12626), and [#12627](https://github.com/microsoft/testfx/pull/12627).
* Discover annotated F# module functions without requiring `[<TestClass>]`, with module-level attributes and lifecycle functions for reflection-based execution on both test hosts, by @Evangelink in [#11830](https://github.com/microsoft/testfx/pull/11830)
* Add opt-in experimental reflection-metadata reuse for eligible repeated MSTest JSON-RPC server-mode selections through `MSTEST_EXPERIMENTAL_DISCOVERY_CACHE=1`, without caching test instances or data-source results, by @Evangelink in [#11853](https://github.com/microsoft/testfx/pull/11853)
* Add MSTEST0090 to flag assertions that enumerate `IQueryable` instead of keeping count and existence operations on the query provider. The rule is advisory and does not provide an automatic fix; direct calls to the new provider-aware overloads are not flagged, in [#11892](https://github.com/microsoft/testfx/pull/11892) and [#12603](https://github.com/microsoft/testfx/pull/12603).
* Allow test methods to declare a trailing `CancellationToken` that MSTest supplies from the current `TestContext.CancellationToken` when it is omitted from the test data, including data-driven and source-generated execution while preserving explicitly supplied tokens, by @Evangelink in [#11991](https://github.com/microsoft/testfx/pull/11991)

### Changed

* Ship ordinary `MSTest.TestAdapter` assemblies as NuGet `lib` assets and select the UWP and WinUI payloads through the existing application-model properties. UWP and WinUI libraries can consume framework UI APIs without taking an adapter dependency, in [#12515](https://github.com/microsoft/testfx/pull/12515) and [#12578](https://github.com/microsoft/testfx/pull/12578).
* Extend MSTEST0032 to warn when `Assert.IsTrue` or `Assert.IsFalse` is guaranteed to pass by its enclosing branch; projects treating warnings as errors may see new diagnostics, in [#12684](https://github.com/microsoft/testfx/pull/12684).
* Hide the MSTest parallelization banner when Microsoft.Testing.Platform uses `--output minimal`, in [#12530](https://github.com/microsoft/testfx/pull/12530).
* Report class and assembly cleanup failures as hierarchy nodes on the native Microsoft.Testing.Platform path, preserving test outcomes and canonical test counts. Clients without hierarchy support receive a flat failure projection; VSTest is unchanged, in [#12639](https://github.com/microsoft/testfx/pull/12639).

### Fixed

* Preserve binary references to MSTest APIs relocated into the core framework, including existing Playwright integrations and legacy assembly-qualified configuration names.
* Preserve the MSTest synchronization context through asynchronous test cleanup, in [#12567](https://github.com/microsoft/testfx/pull/12567).
* Preserve nullable flow information after successful containment assertions, in [#12500](https://github.com/microsoft/testfx/pull/12500).
* Allow `UseVSTest=true` for unpackaged WinUI applications in `MSTest.Sdk`, while retaining Microsoft.Testing.Platform as the default host, by @Evangelink in [#12121](https://github.com/microsoft/testfx/pull/12121)
* Exclude copied MSTest adapter satellite assemblies from PRI resource indexing to avoid WinUI packaging build failures, by @dotMorten in [#12134](https://github.com/microsoft/testfx/pull/12134)

## <a name="4.5.3" />[4.5.3] - 2026-11-11

See full log [of v4.5.2...v4.5.3](https://github.com/microsoft/testfx/compare/v4.5.2...v4.5.3)

For the Microsoft.Testing.Platform changes included with this release, see [2.5.3](Changelog-Platform.md#2.5.3).

### Changed

* Inspect assembly metadata before loading dependencies during assembly-fixture provider discovery, avoiding unnecessary loads of unmarked libraries while preserving transitive providers, runtime binding and diagnosed fallback, by @Evangelink in [#12291](https://github.com/microsoft/testfx/pull/12291)
* Update the `Microsoft.NET.Test.Sdk` dependency selected by `MSTest.Sdk` to 18.10.2, by @Evangelink in [#12366](https://github.com/microsoft/testfx/pull/12366)

### Fixed

* Allow `UseVSTest=true` for unpackaged WinUI applications in `MSTest.Sdk`, while retaining Microsoft.Testing.Platform as the default host, by @Evangelink in [#12128](https://github.com/microsoft/testfx/pull/12128)
* Exclude copied MSTest adapter satellite assemblies from PRI resource indexing to avoid WinUI packaging build failures, by @dotMorten in [#12145](https://github.com/microsoft/testfx/pull/12145)
* Preserve global test cleanup after a locally canceled or timed-out test cleanup, retain original deadlines and cancellation-source ownership, and aggregate independent cleanup failures without losing timeout or inconclusive outcomes, including nested aggregate messages on .NET Framework, by @Evangelink in [#12220](https://github.com/microsoft/testfx/pull/12220) and [#12292](https://github.com/microsoft/testfx/pull/12292)
* Keep `TestContext.AddResultFile` attachments readable after Microsoft.Testing.Platform host shutdown by retaining copied files in visible `MSTest-<random-id>` result folders, subject to the caller's results-retention policy, by @Evangelink in [#12247](https://github.com/microsoft/testfx/pull/12247)
* Avoid duplicate Microsoft.Testing.Platform runtime DLLs in the classic UWP adapter payload by restoring dependencies from their owning NuGet packages and including the resolved assemblies in AppX deployment, by @Evangelink in [#12248](https://github.com/microsoft/testfx/pull/12248)
* Await all scheduled workers when cancellation occurs during ordinary or dependency-ordered parallel execution, preventing canceled runs from returning before their workers finish, by @Evangelink in [#12297](https://github.com/microsoft/testfx/pull/12297)

## <a name="4.5.2" />[4.5.2] - 2026-10-27

See full log [of v4.5.1...v4.5.2](https://github.com/microsoft/testfx/compare/v4.5.1...v4.5.2)

For the Microsoft.Testing.Platform fixes included with this release, see [2.5.2](Changelog-Platform.md#2.5.2).

### Changed

* Add documentation links to the MSTest source generator's `AOTSG0001` through `AOTSG0005` diagnostics, by @Evangelink in [#11972](https://github.com/microsoft/testfx/pull/11972)
* Update localized MSTest adapter and analyzer messages, by @Evangelink and @nohwnd-bot in [#11898](https://github.com/microsoft/testfx/pull/11898), [#11899](https://github.com/microsoft/testfx/pull/11899), [#11900](https://github.com/microsoft/testfx/pull/11900), [#11973](https://github.com/microsoft/testfx/pull/11973), [#12024](https://github.com/microsoft/testfx/pull/12024) and [#12090](https://github.com/microsoft/testfx/pull/12090)

### Fixed

* Materialize array `Type` arguments such as `[DataRow(typeof(int[]))]` in Native AOT tests, while checking the accessibility of array elements and enclosing generic type arguments, by @Evangelink and @Sergio0694 in [#12030](https://github.com/microsoft/testfx/pull/12030)
* Keep timed UI test initialization, execution and cleanup on their original synchronization context, avoiding WinUI dispatcher deadlocks while preserving timeout and cancellation handling, by @Evangelink in [#12029](https://github.com/microsoft/testfx/pull/12029)
* Allow `MSTEST0032` assertions that intentionally compare a literal with a constant from another assembly to pin a dependency's contract, by @drognanar in [#12087](https://github.com/microsoft/testfx/pull/12087)
* Report `MSTEST0025` for exact-type assertions against abstract classes, and avoid offering an `Assert.Fail` replacement when the assertion's return value is used, by @Evangelink in [#12099](https://github.com/microsoft/testfx/pull/12099)
* Register copied MSTest adapter satellite assemblies in MSBuild's clean manifest so incremental cleanup and `Clean` can remove stale generated localized outputs, by @Copilot in [#12107](https://github.com/microsoft/testfx/pull/12107)

## <a name="4.5.1" />[4.5.1] - 2026-10-07

See full log [of v4.5.0...v4.5.1](https://github.com/microsoft/testfx/compare/v4.5.0...v4.5.1)

There was a problem with the release infrastructure preventing us from shipping `4.5.0`.

## <a name="4.5.0" />[4.5.0] - Unreleased

See full log [of v4.4.1...v4.5.0](https://github.com/microsoft/testfx/compare/v4.4.1...v4.5.0)

### Added

* Add the preview `MSTest.Windows.UIAutomation` package for MSTest-managed application lifecycle and UIA2 window access in unpackaged Win32, WinForms and WPF tests, with opt-in `MSTest.Sdk` integration for Microsoft.Testing.Platform and VSTest, by @Evangelink in [#10862](https://github.com/microsoft/testfx/pull/10862)
* Run classic UWP, modern UWP, and AppContainer-configured WinUI test applications end to end through Microsoft.Testing.Platform using the MSTest.Sdk app-model sidecar controller, with AUMID activation, exact package-SID IPC authorization, UI-thread tests, TRX, HangDump, Retry, and encrypted activation payloads, by @Evangelink in [#11484](https://github.com/microsoft/testfx/pull/11484)
* Ship the MSTest adapter's Microsoft.Testing.Platform integration and required runtime assets for classic and modern UWP targets while retaining VSTest routing for true UWP/AppContainer `MSTest.Sdk` applications, by @Evangelink in [#11118](https://github.com/microsoft/testfx/pull/11118)
* Add opt-in assertion failure diagnostics through `CaptureAssertionFailureDiagnostics` / `mstest:execution:captureAssertionFailureDiagnostics`, producing bounded per-test artifacts with assertion values, source frames, concurrent tests and process state for supported VSTest and Microsoft.Testing.Platform runs, by @Evangelink in [#11244](https://github.com/microsoft/testfx/pull/11244)
* Add the opt-in prerelease `MSTest.Extensions.Hosting` package so MSTest test classes can be constructed from a caller-owned Microsoft.Extensions.Hosting service provider with one dependency-injection scope per test invocation, data row and retry, by @Evangelink in [#11635](https://github.com/microsoft/testfx/pull/11635)
* Add MSTEST0084 and a code fix to align MSTest `OSCondition` attributes with `SupportedOSPlatformAttribute` and `UnsupportedOSPlatformAttribute`, including safe handling of versioned platform constraints, by @Evangelink in [#11044](https://github.com/microsoft/testfx/pull/11044) and [#11302](https://github.com/microsoft/testfx/pull/11302)
* Add MSTEST0085 to report `[TestClass]` and derived attributes on abstract classes that MSTest cannot discover directly, by @Evangelink in [#11240](https://github.com/microsoft/testfx/pull/11240)
* Add MSTEST0086 and a code fix to remove method-level MSTest attributes whose effective behavior is already supplied by the containing test class, by @Evangelink in [#11267](https://github.com/microsoft/testfx/pull/11267)
* Add MSTEST0087 to report duplicate explicit `DataRow` display names within the same test method, by @Evangelink in [#11409](https://github.com/microsoft/testfx/pull/11409)
* Add MSTEST0088 to reject hosted test-class injection with Native AOT, browser WebAssembly, AOT compilation or MSTest source generation, and update MSTEST0063 to validate dependency-injected test-class constructors, by @Evangelink in [#11635](https://github.com/microsoft/testfx/pull/11635)
* Add opt-in `ArgumentsDisplayName` properties to `DataRowAttribute` and `TestDataRow<T>` so a data row can label only its arguments while retaining the test method's display name. Existing full `DisplayName` overrides retain precedence, and dynamic row labels require an updated adapter, by @Evangelink in [#11775](https://github.com/microsoft/testfx/pull/11775)
* Add MSTEST0089 to report conflicting constant `DisplayName` and `ArgumentsDisplayName` values in C# and Visual Basic data-row declarations, by @Evangelink in [#11775](https://github.com/microsoft/testfx/pull/11775)

### Changed

* Use direct collection counts and indexers across `Assert.IsNotEmpty`, `Assert.HasCount`, `Assert.IsEmpty`, `Assert.ContainsSingle` and `CollectionAssert` equivalence checks, avoiding unnecessary enumeration for collection-backed inputs, by @Evangelink in [#10980](https://github.com/microsoft/testfx/pull/10980), [#11326](https://github.com/microsoft/testfx/pull/11326) and [#11353](https://github.com/microsoft/testfx/pull/11353)
* Reduce reflection, resource lookup, allocation and array-enumeration overhead when generating data-driven test display names, by @Evangelink in [#11019](https://github.com/microsoft/testfx/pull/11019)
* Escape control characters and unpaired surrogates in automatically generated data-driven test display names while preserving valid surrogate pairs and distinguishing literal escape-sequence text, by @Evangelink in [#11428](https://github.com/microsoft/testfx/pull/11428)
* Avoid double enumeration and unnecessary allocation when converting VSTest test traits into Microsoft.Testing.Platform properties, by @Evangelink in [#11452](https://github.com/microsoft/testfx/pull/11452)
* Reduce one-shot `Assert.That` expression overhead by using interpreted expression compilation where supported, and cache invalid path and file-name character sets used by deployment and test temporary-directory sanitization, by @Evangelink in [#11554](https://github.com/microsoft/testfx/pull/11554), [#11555](https://github.com/microsoft/testfx/pull/11555) and [#11561](https://github.com/microsoft/testfx/pull/11561)
* Run native Microsoft.Testing.Platform MSTest user code inside one canonical test activity so automatic and custom child activities correlate with the logical test without duplicate test spans, by @Evangelink in [#11596](https://github.com/microsoft/testfx/pull/11596)
* Use `UseUwpTools` to select the specialized MSTest UWP application model, allowing `UseUwpTools=false` to retain UWP XAML references while opting into direct Microsoft.Testing.Platform execution, by @Sergio0694 in [#11614](https://github.com/microsoft/testfx/pull/11614)
* Use the separately shipped `Microsoft.Testing.Extensions.PackagedApp.MSBuild` package for `MSTest.Sdk` packaged Windows application execution instead of embedding duplicate controller tools. MSTest metapackage and adapter-only consumers can opt in to the same integration explicitly with `EnableMSTestRunner=true`, by @Evangelink in [#11777](https://github.com/microsoft/testfx/pull/11777)
* Update the Code Coverage extension selected by `MSTest.Sdk` to stable 18.12.0, by @Evangelink in [#11789](https://github.com/microsoft/testfx/pull/11789)
* Synchronize the vendored xxHash implementation with dotnet/runtime, using inline-array state buffers on modern .NET while preserving hash output and stable test IDs, by @Evangelink in [#11771](https://github.com/microsoft/testfx/pull/11771)
* Enable trimming and Native AOT compatibility analysis for modern .NET builds of the MSTest framework and adapter, by @Copilot in [#11729](https://github.com/microsoft/testfx/pull/11729)

### Fixed

* Copy requested classic UWP adapter satellite assemblies independently of the build-machine culture when `EnableMSTestRunner=true`, by @Evangelink in [#11112](https://github.com/microsoft/testfx/pull/11112)
* Prevent the MSTest source generator from crashing on null array attribute arguments such as `[DataRow(null)]`, preserving the value as one null test argument, by @Sergio0694 in [#11371](https://github.com/microsoft/testfx/pull/11371)
* Restore source compatibility when asserting a non-null value against a collection with nullable element types, by @Sergio0694 in [#11374](https://github.com/microsoft/testfx/pull/11374)
* Preserve `TestContext.AddResultFile` attachments for deferred Microsoft.Testing.Platform reporters after MSTest deployment cleanup, including same-named files and long TRX paths, by @Evangelink in [#11606](https://github.com/microsoft/testfx/pull/11606)
* Launch .NET 10 modern UWP tests through Microsoft.Testing.Platform when the AppX recipe names the published executable differently from its source path, by @Evangelink in [#11609](https://github.com/microsoft/testfx/pull/11609)
* Fix MSTest-only and standalone `MSTest.Sdk` restore/build/pack failures caused by missing packaged-app controller restore assets, and keep `MSTest.Extensions.Hosting` prerelease while its Microsoft.Testing.Platform hosting dependency remains alpha, by @Evangelink in [#11773](https://github.com/microsoft/testfx/pull/11773)
* Warn when custom top-level `.runsettings` sections are ignored by MSTest on Microsoft.Testing.Platform, naming the sections and explaining that VSTest `ISettingsProvider` extensions are not invoked, by @Evangelink in [#11785](https://github.com/microsoft/testfx/pull/11785)
* Correct the MSTEST0033 suppression justification to explain that MSTest initializes writable `TestContext` properties rather than requiring constructor initialization, by @Copilot in [#11768](https://github.com/microsoft/testfx/pull/11768)

## <a name="4.4.1" />[4.4.1] - 2026-09-15

See full log [of v4.4.0...v4.4.1](https://github.com/microsoft/testfx/compare/v4.4.0...v4.4.1)

### Changed

* Narrow the members rooted by the MSTest source generator for trimming and Native AOT while preserving the constructors and accessible inherited members required at runtime, by @Evangelink in [#10998](https://github.com/microsoft/testfx/pull/10998)

### Fixed

* Fix the MSTest.Sdk Native AOT validation warning for the Retry extension incorrectly referring to Hot Reload, by @Evangelink in [#10981](https://github.com/microsoft/testfx/pull/10981)
* Respect `SatelliteResourceLanguages` when copying MSTest adapter satellite assemblies into Microsoft.Testing.Platform test outputs, by @Evangelink in [#10987](https://github.com/microsoft/testfx/pull/10987)
* Emit compilable, type-preserving source-generated literals for narrow integral values, enums, control characters, `NaN` and infinities, by @Evangelink in [#10996](https://github.com/microsoft/testfx/pull/10996)
* Exclude inaccessible and hidden inherited test members when source-generating metadata for a derived test class whose base type is declared in another assembly, by @Evangelink in [#11014](https://github.com/microsoft/testfx/pull/11014)
* Restore C# 12 source compatibility for array and dual-convertible collection calls across the affected `Assert` overload families, by @Evangelink in [#11038](https://github.com/microsoft/testfx/pull/11038)
* Make whitespace-only differences visible in bounded `Assert.AreEqual` string comparison previews, by @Evangelink in [#11109](https://github.com/microsoft/testfx/pull/11109)
* Allow `MSTEST0032` assertions that intentionally compare an enum member converted to its underlying integral type with a numeric literal, by @Evangelink in [#11175](https://github.com/microsoft/testfx/pull/11175)

## <a name="4.4.0" />[4.4.0] - 2026-09-02

See full log [of v4.3.3...v4.4.0](https://github.com/microsoft/testfx/compare/v4.3.3...main)

### Added

* Add `Span<T>` and `Memory<T>` overloads to `Assert.IsEmpty`, `Assert.IsNotEmpty` and the remaining collection assertion APIs by @Evangelink in [#9793](https://github.com/microsoft/testfx/pull/9793) and [#9798](https://github.com/microsoft/testfx/pull/9798)
* Add `TestOutputCaptureMode` configuration for live `Console`, `Trace` and `TestContext` output while a test is running by @Evangelink in [#10013](https://github.com/microsoft/testfx/pull/10013) and [#10040](https://github.com/microsoft/testfx/pull/10040)
* Enable MSTest execution through Microsoft.Testing.Platform on `browser-wasm` and `wasi-wasm` by @Evangelink in [#9781](https://github.com/microsoft/testfx/pull/9781) and [#9857](https://github.com/microsoft/testfx/pull/9857)
* Add MSTEST0072, which warns that `[AssemblyFixtureProvider]` is unsupported under Native AOT; provider discovery is skipped there rather than failing at runtime by @Evangelink in [#9941](https://github.com/microsoft/testfx/pull/9941)
* Add `[ResourceLock]` for fine-grained parallel-test isolation around named shared resources, plus MSTEST0073 to prefer reusable constant lock names, by @Evangelink in [#10234](https://github.com/microsoft/testfx/pull/10234)
* Add `TestContext.TestTempDirectory`, a lazily created per-test temporary directory that is deleted after a passing test and retained for diagnostics after a failure, by @Evangelink in [#10233](https://github.com/microsoft/testfx/pull/10233)
* Add MSTEST0074 through MSTEST0077 to detect process-global state, current-directory, culture and shared-file-system mutations that are unsafe under parallel execution. MSTEST0074 and MSTEST0075 include code fixes that add the appropriate `[ResourceLock]`, by @Evangelink in [#10248](https://github.com/microsoft/testfx/pull/10248) and [#10430](https://github.com/microsoft/testfx/pull/10430)
* Add `[DependsOn]` and equivalent `testconfig.json` declarations (`mstest:execution:dependencies`, with `chains` for straight sequences and `nodes` for fan-in/fan-out) to declare that a test runs after one or more other tests. Declarations form a directed acyclic graph rather than a flat order, so tests that share a prerequisite still run in parallel with each other; a test whose prerequisite does not pass is skipped (transitively) unless it sets `ProceedOnFailure`, and dependency cycles are reported before the run starts. The attribute works on both hosts; the `testconfig.json` declarations are Microsoft.Testing.Platform only. MSTEST0078 validates statically decidable references and cycles at build time. See [RFC 022](RFCs/022-Test-Dependencies.md), [#10260](https://github.com/microsoft/testfx/pull/10260) and [#10294](https://github.com/microsoft/testfx/pull/10294)
* Add dedicated timeout configuration for `[GlobalTestInitialize]` / `[GlobalTestCleanup]` fixtures via the `timeout:globalTestInitialize` / `timeout:globalTestCleanup` `testconfig.json` keys (RunSettings XML: `GlobalTestInitializeTimeout` / `GlobalTestCleanupTimeout`). These fall back to the per-test `testInitialize` / `testCleanup` timeouts when unset, and global fixture timeout/cancellation diagnostics now use dedicated messages ("Global test initialize/cleanup method ...") in [#9985](https://github.com/microsoft/testfx/issues/9985)
* Add an opt-in prototype for deadline-aware cancellation so CI can ask MSTest to stop scheduling tests before a hard job deadline, allowing in-flight tests and report extensions to finish cleanly, by @nohwnd and @Evangelink in [#10018](https://github.com/microsoft/testfx/pull/10018)
* Add a code fix for MSTEST0041 that adds `[TestClass]` to a type decorated with a `ConditionBaseAttribute`-derived attribute in [#10283](https://github.com/microsoft/testfx/pull/10283)
* Add MSTEST0079, which suggests replacing a `RuntimeInformation.ProcessArchitecture` guard at the top of a test method (early `return` or `Assert.Inconclusive`) with `[ArchitectureCondition]`, along with a code fix in [#10271](https://github.com/microsoft/testfx/issues/10271)
* Add MSTEST0080, which suggests replacing a null check on the `CI` environment variable at the top of a test method (early `return` or `Assert.Inconclusive`) with `[CICondition]`, along with a code fix in [#10271](https://github.com/microsoft/testfx/issues/10271)
* Add the experimental generic `[assembly: TestFilterProvider<TFilter>]` attribute, a type-safe alternative to `[assembly: TestFilterProvider(typeof(TFilter))]` whose `ITestFilter, new()` constraints let the compiler enforce the filter contract. It is only available when targeting .NET, because .NET Framework reflection cannot materialize a generic custom attribute; multi-targeted projects can select the shape with `#if NET`. Also add MSTEST0081, which validates the filter type passed to the non-generic attribute (non-generic, instantiable, implements `ITestFilter`, has a public parameterless constructor, and at most one provider per assembly) at build time instead of failing the run with `UTA073`-`UTA077` and `UTA079` in [#10318](https://github.com/microsoft/testfx/pull/10318)
* Add `RetryResult.AllResults` so custom `RetryBaseAttribute` implementations can expose every retry attempt in order by @Evangelink in [#9936](https://github.com/microsoft/testfx/pull/9936)
* Support testing unpackaged WinUI applications under Microsoft.Testing.Platform by @Evangelink in [#10330](https://github.com/microsoft/testfx/pull/10330)
* Report assertion expected/actual values through a dedicated platform property so IDEs and reporters can consume structured assertion details by @Evangelink in [#10353](https://github.com/microsoft/testfx/pull/10353)
* Preserve `[WorkItem]` and `[GitHubWorkItem]` metadata in Microsoft.Testing.Platform TRX reports so CI dashboards and downstream triage tools retain their work-item links, by @Evangelink in [#10861](https://github.com/microsoft/testfx/pull/10861)
* Emit OpenTelemetry spans for MSTest tests and fixture methods as part of the expanded testing semantic conventions by @Evangelink in [#10358](https://github.com/microsoft/testfx/pull/10358)
* Add MSTEST0082 to detect lifecycle and test members inherited from a base class compiled against a different major MSTest framework version, where the assembly rename between v3 and v4 would otherwise make those members silently undiscoverable, by @nohwnd and @Evangelink in [#10508](https://github.com/microsoft/testfx/pull/10508) and [#10637](https://github.com/microsoft/testfx/pull/10637)
* Add MSTEST0083 and a code fix to replace executable-file guards before matching `Process.Start` calls with `[ExecutableCondition]`, by @Evangelink in [#10634](https://github.com/microsoft/testfx/pull/10634)
* Add exhaustive combinatorial test data through `CombinatorialData`, with explicit, inferred, range and random parameter-value providers, by @AArnott in [#10896](https://github.com/microsoft/testfx/pull/10896)

### Changed

* Report every `[Retry]` attempt to the test host instead of discarding all but the last one. A retried test now shows its attempts in the terminal (`failed (try 1) MyTest`), is reconciled in the run summary's `flaky:` / `retried:` lines and listed by name under `Flaky tests:`, and is finally detected as `flaky` (with `retries` / `retryAttempts[]`) by the CTRF report. Superseded attempts do not affect the process exit code and are filtered out of the TRX and JUnit reports, so those keep one row per test in [#10292](https://github.com/microsoft/testfx/issues/10292)
* Make MSTest's Microsoft.Testing.Platform path native-only: `MSTest.TestAdapter` no longer depends on `Microsoft.Testing.Extensions.VSTestBridge` and now references `Microsoft.Testing.Extensions.TrxReport.Abstractions`, `Microsoft.Testing.Extensions.Telemetry`, and `Microsoft.TestPlatform.ObjectModel` directly by @Evangelink in [#9755](https://github.com/microsoft/testfx/pull/9755)
* Make `DynamicData` and reflection-free source-generation metadata safer under trimming and Native AOT, reducing trim warnings and retaining the members needed for discovery and execution by @Evangelink in [#9832](https://github.com/microsoft/testfx/pull/9832), [#9861](https://github.com/microsoft/testfx/pull/9861) and [#10136](https://github.com/microsoft/testfx/pull/10136)
* Clarify the `[Retry]` documentation that a data-driven attempt continues retrying while any row failed or timed out; an inconclusive row only stops retrying when no sibling row in that attempt failed or timed out, by @Evangelink in [#9936](https://github.com/microsoft/testfx/pull/9936)
* Graduate `MSTest.SourceGeneration` from its independently versioned alpha line so it ships at the MSTest version. Non-NativeAOT MSTest.Sdk projects can opt in with `<EnableMSTestSourceGeneration>true</EnableMSTestSourceGeneration>`, by @Evangelink in [#10477](https://github.com/microsoft/testfx/pull/10477)
* Use source-generated descriptors to bypass runtime discovery and validation for supported synchronous `[TestMethod]` and `[DataRow]` methods on Microsoft.Testing.Platform, while preserving per-method fallback for unsupported shapes and leaving VSTest unchanged, by @Evangelink in [#10777](https://github.com/microsoft/testfx/pull/10777)
* Reduce data-driven display-name allocations by formatting scalar and recursively nested array arguments into one buffer while preserving existing display names and culture-sensitive formatting, by @Evangelink in [#10528](https://github.com/microsoft/testfx/pull/10528)
* Reduce reflection-free source-generation startup time and generated output size by removing unused metadata and streamlining runtime registration, by @Evangelink in [#10545](https://github.com/microsoft/testfx/pull/10545)
* Reduce assertion telemetry contention during parallel test execution, by @Evangelink in [#10560](https://github.com/microsoft/testfx/pull/10560)
* Make non-generic `ICollection` overloads of `Assert.HasCount` and `Assert.IsEmpty` use the collection's O(1) `Count` instead of enumerating it, by @Evangelink in [#10575](https://github.com/microsoft/testfx/pull/10575)
* Reuse string-pattern regular expressions in `Assert.Matches` and `Assert.DoesNotMatch` through a bounded, culture-aware cache, by @Evangelink in [#10661](https://github.com/microsoft/testfx/pull/10661)
* Cache immutable Microsoft.Testing.Platform node properties when converting MSTest test elements, reducing per-message allocations while preserving isolated mutable property bags, by @Evangelink in [#10694](https://github.com/microsoft/testfx/pull/10694)

### Fixed

* Fix `CloneWithUpdatedSource` mutating `this` instead of the clone by @Evangelink in [#9581](https://github.com/microsoft/testfx/pull/9581)
* Make missing `TestContext` properties return `null` consistently for custom property dictionaries, and extend the fixture analyzer to understand string-keyed `TestContext.Properties` access by @Evangelink in [#9701](https://github.com/microsoft/testfx/pull/9701)
* Skip adapter telemetry on `wasi-wasm` to avoid a `PlatformNotSupportedException` from SHA-256 during test startup by @Evangelink in [#9930](https://github.com/microsoft/testfx/pull/9930)
* Fix live MSTest output deadlocking when test execution and output forwarding contend during completion by @Evangelink in [#10169](https://github.com/microsoft/testfx/pull/10169)
* Fix MSTEST0024 not reporting coalesce (`s_testContext ??= tc`) and deconstruction (`(s_testContext, _) = (tc, 0)`) assignments of a `TestContext` parameter to a static member. Projects treating warnings as errors may see new MSTEST0024 diagnostics on code that previously went unreported by @Evangelink in [#10244](https://github.com/microsoft/testfx/pull/10244)
* Prevent long-running .NET Framework tests from losing cross-AppDomain assembly-resolution logging after the remoting lease expires, and keep fallback diagnostics from being misclassified as MSBuild errors, by @Evangelink and @nohwnd in [#10532](https://github.com/microsoft/testfx/pull/10532) and [#10604](https://github.com/microsoft/testfx/pull/10604)
* Preserve user-declared source-generated method attributes for async tests while merging only compiler-generated async metadata at runtime, by @Evangelink in [#10700](https://github.com/microsoft/testfx/pull/10700)
* Mark `MSTestAdapter.PlatformServices` as non-packable because it is embedded in `MSTest.TestAdapter`, preventing direct pack invocations from producing an unintended standalone package, by @Evangelink in [#10728](https://github.com/microsoft/testfx/pull/10728)
* Make `TestContext.TestTempDirectory` creation consistent across supported platforms and extend its acceptance coverage, by @Evangelink in [#10800](https://github.com/microsoft/testfx/pull/10800)

## <a name="4.3.3" />[4.3.3] - 2026-07-28

See full log [of v4.3.2...v4.3.3](https://github.com/microsoft/testfx/compare/v4.3.2...v4.3.3)

### Changed

* Produce portable PDBs for official builds so symbols can be published to symbol servers by @Evangelink in [#10006](https://github.com/microsoft/testfx/pull/10006)

### Fixed

* Restore compatibility between Microsoft.Testing.Platform and the deprecated MSTest.Engine used by source-generated test projects by @Evangelink in [#9938](https://github.com/microsoft/testfx/pull/9938)
* Fix MSTEST0037 incorrectly rewriting non-generic `IDictionary.Contains` calls by @Evangelink in [#9968](https://github.com/microsoft/testfx/pull/9968)
* Fix MSTEST0065 incorrectly reporting on collection types that declare their own equality by @Evangelink in [#9978](https://github.com/microsoft/testfx/pull/9978)
* Fix self-comparison analyzers incorrectly reporting `Assert.AreEqual` calls that use user-defined equality by @Evangelink in [#10008](https://github.com/microsoft/testfx/pull/10008)
* Regenerate MSTest.Sdk source-generated entry points and extension registrations after the MSBuild task assembly is updated by @Evangelink in [#10082](https://github.com/microsoft/testfx/pull/10082)
* Fix MSTEST0063 failing to validate constructors on classes using derived `[TestClass]` attributes, including `[STATestClass]` by @Evangelink in [#9851](https://github.com/microsoft/testfx/pull/9851)
* Keep `[TestProperty]`, test categories and host-provided properties scoped to the individual test lifecycle by @Evangelink in [#10080](https://github.com/microsoft/testfx/pull/10080)
* Restore bounded string difference indicators in `Assert.AreEqual` failure messages by @Evangelink in [#10145](https://github.com/microsoft/testfx/pull/10145)

## <a name="4.3.2" />[4.3.2] - 2026-07-13

See full log [of v4.3.0...v4.3.2](https://github.com/microsoft/testfx/compare/v4.3.0...v4.3.2)

### Changed

* Make `ReflectionFree` the default `MSTestSourceGenMode` for Native AOT / trimmed consumers by @Evangelink in [#9777](https://github.com/microsoft/testfx/pull/9777)
* Point MSTest.Sdk back to the classic source generation + engine wiring (as shipped in 4.2.3) by @Evangelink in [#9825](https://github.com/microsoft/testfx/pull/9825)
* Update localized MSTest analyzer diagnostic messages by @Evangelink in [#9860](https://github.com/microsoft/testfx/pull/9860)

### Fixed

* Fix localization placeholder in MSTest analyzer resources by @Evangelink in [#9891](https://github.com/microsoft/testfx/pull/9891)

## <a name="4.3.0" />[4.3.0] - 2026-07-08

See full log [of v4.2.3...v4.3.0](https://github.com/microsoft/testfx/compare/v4.2.3...v4.3.0)

### Added

* Apply structured assertion messages to IsTrue, IsFalse, IsNull, IsNotNull by @Evangelink in [#8187](https://github.com/microsoft/testfx/pull/8187)
* Add MSTestParallelizeScope/Workers MSBuild properties by @Evangelink in [#8233](https://github.com/microsoft/testfx/pull/8233)
* Add Assert.ContainsAll and Assert.DoesNotContainAll with structured assertion messages by @Evangelink in [#8234](https://github.com/microsoft/testfx/pull/8234)
* Add Assert.AreAllNotNull / AreAllDistinct / AreAllOfType by @Evangelink in [#8237](https://github.com/microsoft/testfx/pull/8237)
* Add MSTEST0064 to prefer async assertions by @Copilot in [#8256](https://github.com/microsoft/testfx/pull/8256)
* Add Assert.AreEquivalent for deep structural comparison by @Evangelink in [#8266](https://github.com/microsoft/testfx/pull/8266)
* Add Assert.AreSequenceEqual / AreNotSequenceEqual with SequenceOrder option by @Evangelink in [#8334](https://github.com/microsoft/testfx/pull/8334)
* Add MSTEST0065 analyzer: Avoid Assert.AreEqual on collection types by @Evangelink in [#8337](https://github.com/microsoft/testfx/pull/8337)
* Flow TestContext.Properties through Assembly/Class lifecycle by @Evangelink in [#8386](https://github.com/microsoft/testfx/pull/8386)
* RFC 014 + impl: experimental TestRun.Current / PlannedTests API by @Evangelink in [#8461](https://github.com/microsoft/testfx/pull/8461)
* Support class-level \[Retry] attribute by @Evangelink in [#8566](https://github.com/microsoft/testfx/pull/8566)
* Add MSTest reflection source generator (issue #1837) by @Evangelink in [#8586](https://github.com/microsoft/testfx/pull/8586)
* Add MSTEST0069: flag test classes relying on an inherited \[TestClass] attribute incompatible with MSTest source generation by @Evangelink in [#8586](https://github.com/microsoft/testfx/pull/8586)
* Add MSTEST0067 analyzer to flag Thread.Sleep/Task.Wait/Task&lt;T&gt;.Result in tests by @Evangelink in [#8646](https://github.com/microsoft/testfx/pull/8646)
* Add opt-in random test order to MSTest adapter by @Evangelink in [#8647](https://github.com/microsoft/testfx/pull/8647)
* Add MSTEST0066: \[Ignore] should have a justification message by @Evangelink in [#8649](https://github.com/microsoft/testfx/pull/8649)
* Add \[AssemblyFixtureProvider] for cross-assembly assembly fixtures by @Evangelink in [#8677](https://github.com/microsoft/testfx/pull/8677)
* Add MSTEST0068 - CollectionAssert to Assert analyzer and code fix by @Evangelink in [#8768](https://github.com/microsoft/testfx/pull/8768)
* \[MSTest.Sdk] Wire Microsoft.Testing.Extensions.JUnitReport into MSTest.Sdk (opt-in) by @Evangelink in [#8956](https://github.com/microsoft/testfx/pull/8956)
* Add \[MemberCondition] attribute for static-member-based test conditions by @Evangelink in [#9071](https://github.com/microsoft/testfx/pull/9071)
* Add MSTEST0070 analyzer validating \[MemberCondition] member references by @Evangelink in [#9076](https://github.com/microsoft/testfx/pull/9076)
* Add Assert.AddValueFormatter for customizing assertion failure rendering by @Evangelink in [#9148](https://github.com/microsoft/testfx/pull/9148)
* Add Span\<T> and Memory\<T> overloads to Assert.HasCount and extend MSTEST0037 coverage by @Evangelink in [#9176](https://github.com/microsoft/testfx/pull/9176)
* Add [ArchitectureConditionAttribute] to gate tests by process architecture by @Evangelink in [#9233](https://github.com/microsoft/testfx/pull/9233)
* Add MSTEST0071 analyzer and code fix for redundant test method display name by @Evangelink in [#9272](https://github.com/microsoft/testfx/pull/9272)
* Add [ExecutableConditionAttribute] to conditionally run tests based on tool availability by @Evangelink in [#9369](https://github.com/microsoft/testfx/pull/9369)
* Move `orderTestsByNameInClass` testconfig.json key to `mstest:execution:orderTestsByNameInClass` (flat `mstest:orderTestsByNameInClass` still works but emits a deprecation warning) by @Evangelink in [#9430](https://github.com/microsoft/testfx/pull/9430)
* Add experimental `ITestFilter` / `[TestFilterProviderAttribute]` for programmatic per-test filtering (before any class is loaded) by @Evangelink in [#8896](https://github.com/microsoft/testfx/pull/8896)

### Fixed

* Fix Assert.That: single-pass evaluation (#6690) and consistent method-call display by @Evangelink in [#8306](https://github.com/microsoft/testfx/pull/8306)
* Apply \[StackTraceHidden] to Assert/CollectionAssert/StringAssert by @Evangelink in [#8393](https://github.com/microsoft/testfx/pull/8393)
* Fix folded data-driven tests sharing TestContextImplementation across iterations by @Evangelink in [#8439](https://github.com/microsoft/testfx/pull/8439)
* MSTEST0005: Stop reporting on fields of type TestContext by @Evangelink in [#8629](https://github.com/microsoft/testfx/pull/8629)
* Fix MSTEST0066 false positive for \[Ignore(IgnoreMessage = "...")] by @Evangelink in [#8662](https://github.com/microsoft/testfx/pull/8662)
* Add \[StackTraceHidden] to assertion API internals by @Evangelink in [#8853](https://github.com/microsoft/testfx/pull/8853)
* Render BCL values with full precision in assertion failure messages by @Evangelink in [#8964](https://github.com/microsoft/testfx/pull/8964)
* Apply DebuggerDisableUserUnhandledExceptionsAttribute to Assert.Throws helpers by @Evangelink in [#9041](https://github.com/microsoft/testfx/pull/9041)
* Flag `Assert.AreEqual(x, x)` / `AreSame(x, x)` / `AreNotEqual(x, x)` / `AreNotSame(x, x)` by @Evangelink in [#9088](https://github.com/microsoft/testfx/pull/9088)
* Remove redundant `actual type:` line from Assert.Throws\* failure message by @Evangelink in [#9195](https://github.com/microsoft/testfx/pull/9195)
* Include full exception (stack trace + inner exceptions) in Assert.Throws\* failure messages by @Evangelink in [#9212](https://github.com/microsoft/testfx/pull/9212)
* Fix `[ClassCleanup]` resource leak when `ITestFilter` drops the last test of an initialized class by @Evangelink in [#9503](https://github.com/microsoft/testfx/pull/9503)

### Changed

* Lower `MSTEST0050` (`GlobalTestFixtureShouldBeValidAnalyzer`) severity from `Error` to `Warning`, matching the six peer fixture analyzers (MSTEST0008–0013) by @Evangelink in [#9670](https://github.com/microsoft/testfx/pull/9670)

## <a name="4.2.3" />[4.2.3] - 2026-05-14

See full log [of v4.2.2...v4.2.3](https://github.com/microsoft/testfx/compare/v4.2.2...v4.2.3)

### Fixed

* Fix log accumulation across DynamicData test invocations by @Evangelink in [#7925](https://github.com/microsoft/testfx/pull/7925)
* Fix async TestInitialize/TestCleanup causing COMException in WinUI UITestMethod by @Copilot in [#8119](https://github.com/microsoft/testfx/pull/8119)

### Artifacts

* MSTest: [4.2.3](https://www.nuget.org/packages/MSTest/4.2.3)
* MSTest.TestFramework: [4.2.3](https://www.nuget.org/packages/MSTest.TestFramework/4.2.3)
* MSTest.TestAdapter: [4.2.3](https://www.nuget.org/packages/MSTest.TestAdapter/4.2.3)
* MSTest.Analyzers: [4.2.3](https://www.nuget.org/packages/MSTest.Analyzers/4.2.3)
* MSTest.Sdk: [4.2.3](https://www.nuget.org/packages/MSTest.Sdk/4.2.3)
* MSTest.SourceGeneration: [2.0.0-alpha.26228.3](https://www.nuget.org/packages/MSTest.SourceGeneration/2.0.0-alpha.26228.3)
* MSTest.Engine: [2.0.0-alpha.26228.3](https://www.nuget.org/packages/MSTest.Engine/2.0.0-alpha.26228.3)

## <a name="4.2.2" />[4.2.2] - 2026-04-30

See full log [of v4.2.1...v4.2.2](https://github.com/microsoft/testfx/compare/v4.2.1...v4.2.2)

### Fixed

* Fix log accumulation across DynamicData test invocations by @Evangelink in [#7925](https://github.com/microsoft/testfx/pull/7925)
* Fix WinUI TestContext.Current being null by @Youssef1313 in [#7749](https://github.com/microsoft/testfx/pull/7749)

### Artifacts

* MSTest: [4.2.2](https://www.nuget.org/packages/MSTest/4.2.2)
* MSTest.TestFramework: [4.2.2](https://www.nuget.org/packages/MSTest.TestFramework/4.2.2)
* MSTest.TestAdapter: [4.2.2](https://www.nuget.org/packages/MSTest.TestAdapter/4.2.2)
* MSTest.Analyzers: [4.2.2](https://www.nuget.org/packages/MSTest.Analyzers/4.2.2)
* MSTest.Sdk: [4.2.2](https://www.nuget.org/packages/MSTest.Sdk/4.2.2)
* MSTest.SourceGeneration: [2.0.0-alpha.26228.3](https://www.nuget.org/packages/MSTest.SourceGeneration/2.0.0-alpha.26228.3)
* MSTest.Engine: [2.0.0-alpha.26228.3](https://www.nuget.org/packages/MSTest.Engine/2.0.0-alpha.26228.3)

## <a name="4.2.1" />[4.2.1] - 2026-04-07

See full log [of v4.1.0...v4.2.1](https://github.com/microsoft/testfx/compare/v4.1.0...v4.2.1)

### Added

* \[Experimental] Add TestContext.Current by @Evangelink in [#7315](https://github.com/microsoft/testfx/pull/7315)
* Add settings to launch debugger on test failure by @Evangelink in [#7318](https://github.com/microsoft/testfx/pull/7318)
* Include categories in test context properties by @Youssef1313 in [#7349](https://github.com/microsoft/testfx/pull/7349)
* Produce separate result for class/assembly cleanup failures and report on last unignored test by @Youssef1313 in [#7390](https://github.com/microsoft/testfx/pull/7390)
* Extend MSTEST0037 to cover array.Length, enumerable.Count(), Any(), and Contains with comparer by @Copilot in [#7540](https://github.com/microsoft/testfx/pull/7540)

### Fixed

* Fix false positive with proper assert analyzer and IComparable by @Evangelink in [#7405](https://github.com/microsoft/testfx/pull/7405)
* Add missing cases to UseProperAssertMethod analyzer by @Evangelink in [#7406](https://github.com/microsoft/testfx/pull/7406)
* Fix issue with exception flattener by @Evangelink in [#7414](https://github.com/microsoft/testfx/pull/7414)
* Fix MSTEST0037 to detect LINQ Enumerable.Contains on interface types by @Evangelink in [#7487](https://github.com/microsoft/testfx/pull/7487)
* Fix MSTEST0049 false positives inside expression trees by @Evangelink in [#7592](https://github.com/microsoft/testfx/pull/7592)
* Avoid serialization for parameterized tests when running MTP+DisableAppDomain by @Youssef1313 in [#7602](https://github.com/microsoft/testfx/pull/7602)
* Fix MSTEST0037 false positive for non-int count argument by @Copilot in [#7624](https://github.com/microsoft/testfx/pull/7624)
* Fix MSTEST0017 false positive with user-defined conversion operators by @Copilot in [#7626](https://github.com/microsoft/testfx/pull/7626)

### Removed

* Remove unneeded setting `EnableBaseClassTestMethodsFromOtherAssemblies` by @Youssef1313 in [#7404](https://github.com/microsoft/testfx/pull/7404)

### Artifacts

* MSTest: [4.2.1](https://www.nuget.org/packages/MSTest/4.2.1)
* MSTest.TestFramework: [4.2.1](https://www.nuget.org/packages/MSTest.TestFramework/4.2.1)
* MSTest.TestAdapter: [4.2.1](https://www.nuget.org/packages/MSTest.TestAdapter/4.2.1)
* MSTest.Analyzers: [4.2.1](https://www.nuget.org/packages/MSTest.Analyzers/4.2.1)
* MSTest.Sdk: [4.2.1](https://www.nuget.org/packages/MSTest.Sdk/4.2.1)
* MSTest.SourceGeneration: [2.0.0-alpha.26202.7](https://www.nuget.org/packages/MSTest.SourceGeneration/2.0.0-alpha.26202.7)
* MSTest.Engine: [2.0.0-alpha.26202.7](https://www.nuget.org/packages/MSTest.Engine/2.0.0-alpha.26202.7)

## <a name="4.1.0" />[4.1.0] - 2026-02-03

See full log [of v4.0.2...v4.1.0](https://github.com/microsoft/testfx/compare/v4.0.2...v4.1.0)

### Added

* Add analyzer to detect assertions in catch blocks (MSTEST0058) by @Copilot in [#6801](https://github.com/microsoft/testfx/pull/6801)
* Analyzer implementation to enhance assertions by @AtolagbeMuiz in [#6720](https://github.com/microsoft/testfx/pull/6720)
* implemented non-generic overload for Assert.ContainsSingle by @AtolagbeMuiz in [#6736](https://github.com/microsoft/testfx/pull/6736)
* Codefix for MSTEST0023 by @AtolagbeMuiz in [#6796](https://github.com/microsoft/testfx/pull/6796)
* Add MSTEST0059: Detect conflicting Parallelize and DoNotParallelize attributes by @Copilot in [#6823](https://github.com/microsoft/testfx/pull/6823)
* Add IsExactInstanceOfType assertion methods by @Copilot in [#7077](https://github.com/microsoft/testfx/pull/7077)
* MSTEST0061: Add analyzer for OSCondition by @Copilot in [#7015](https://github.com/microsoft/testfx/pull/7015)
* MSTEST0060: Add analyzer for duplicate test method attributes by @Copilot in [#7076](https://github.com/microsoft/testfx/pull/7076)
* Add analyzer and code fix for test methods with out/ref parameters by @Copilot in [#7108](https://github.com/microsoft/testfx/pull/7108)
* Add UseSTASynchronizationContext to STATestMethod by @Youssef1313 in [#7192](https://github.com/microsoft/testfx/pull/7192)
* Add analyzer for invalid test class constructors (MSTEST0063) by @Copilot in [#7276](https://github.com/microsoft/testfx/pull/7276)

### Fixed

* Ensure TestContext.WriteLine is writing to the given TestContext by @Youssef1313 in [#6731](https://github.com/microsoft/testfx/pull/6731)
* Fix deployment regression by @Youssef1313 in [#6718](https://github.com/microsoft/testfx/pull/6718)
* Fix DeploymentItem when appdomain is disabled or not available by @Youssef1313 in [#6772](https://github.com/microsoft/testfx/pull/6772)
* Fix diff marker in Assert.AreEqual when strings are compared to not point at '...' by @nohwnd in [#6794](https://github.com/microsoft/testfx/pull/6794)
* Remove InvokeAsSynchronousTask and switch to async by @Youssef1313 in [#6832](https://github.com/microsoft/testfx/pull/6832)
* Use .. range indicator for IsInRange by @nohwnd in [#6875](https://github.com/microsoft/testfx/pull/6875)
* Fix DisableAppDomain default value when not running in isolation under VSTest by @Copilot in [#6900](https://github.com/microsoft/testfx/pull/6900)
* Fix MSTEST0057 false positive on static constructors by @Copilot in [#6937](https://github.com/microsoft/testfx/pull/6937)
* Allow minValue and maxValue to equal in Assert.IsInRange by @Youssef1313 in [#6976](https://github.com/microsoft/testfx/pull/6976)
* Fix typo in Assert.Throws doc by @Youssef1313 in [#7016](https://github.com/microsoft/testfx/pull/7016)
* Cleanup and fix FixtureMethodFixture by @Youssef1313 in [#7020](https://github.com/microsoft/testfx/pull/7020)
* Fix OSConditionAttribute to detect OS via reflection for .NET Framework on Mono by @Copilot in [#7001](https://github.com/microsoft/testfx/pull/7001)
* MSTEST0037: Report diagnostics for user-defined operators when they originate from BCL by @Youssef1313 in [#7037](https://github.com/microsoft/testfx/pull/7037)
* Fix MSTEST0037 ContainsSingle codefix removing wrong arguments by @Copilot in [#7091](https://github.com/microsoft/testfx/pull/7091)
* Fix MSTEST0056 when wrapping TestMethodAttribute by @Evangelink in [#7142](https://github.com/microsoft/testfx/pull/7142)
* Fix IsTestApplication default for .NET Standard by @Youssef1313 in [#7199](https://github.com/microsoft/testfx/pull/7199)
* MSTEST0037: Fix false positive with enums by @Youssef1313 in [#7206](https://github.com/microsoft/testfx/pull/7206)
* Fix AssemblyCleanup running when not all class cleanups might have finished by @Youssef1313 in [#7173](https://github.com/microsoft/testfx/pull/7173)
* Fix TypeCache to throw on duplicate attributes when necessary by @Youssef1313 in [#7223](https://github.com/microsoft/testfx/pull/7223)
* Downgrade some analyzers back to info by @Youssef1313 in [#7233](https://github.com/microsoft/testfx/pull/7233)
* Avoid using init for TestMethod attribute properties by @Youssef1313 in [#7241](https://github.com/microsoft/testfx/pull/7241)
* Ensure code fixers are handling indentation/newlines correctly by @Evangelink in [#7235](https://github.com/microsoft/testfx/pull/7235)
* Fix SynchronizationContext which is set in TestInitialize not preserved in test method by @Copilot in [#7202](https://github.com/microsoft/testfx/pull/7202)
* Fix MSTEST0037 false positive for char overloads by @Youssef1313 in [#7263](https://github.com/microsoft/testfx/pull/7263)
* Fix Assert.Inconclusive in constructor to behave consistently with TestInitialize by @Copilot in [#7304](https://github.com/microsoft/testfx/pull/7304)

### Removed

* Remove ConsiderFixturesAsSpecialTests by @Youssef1313 in [#7189](https://github.com/microsoft/testfx/pull/7189)

### Housekeeping

* Update polyfill and use EmbeddedAttribute by @Youssef1313 in [#6701](https://github.com/microsoft/testfx/pull/6701)
* Cleanup MSTestSettings in adapter by @Youssef1313 in [#6722](https://github.com/microsoft/testfx/pull/6722)
* Cleanup deployment item for UWP/WinUI by @Youssef1313 in [#6851](https://github.com/microsoft/testfx/pull/6851)
* Update WinAppSDK by @Youssef1313 in [#6940](https://github.com/microsoft/testfx/pull/6940)

### New Contributors

* @mmitche made their first contribution in [#6944](https://github.com/microsoft/testfx/pull/6944)

### Artifacts

* MSTest: [4.1.0](https://www.nuget.org/packages/MSTest/4.1.0)
* MSTest.TestFramework: [4.1.0](https://www.nuget.org/packages/MSTest.TestFramework/4.1.0)
* MSTest.TestAdapter: [4.1.0](https://www.nuget.org/packages/MSTest.TestAdapter/4.1.0)
* MSTest.Analyzers: [4.1.0](https://www.nuget.org/packages/MSTest.Analyzers/4.1.0)
* MSTest.Sdk: [4.1.0](https://www.nuget.org/packages/MSTest.Sdk/4.1.0)
* MSTest.SourceGeneration: [2.0.0-alpha.26103.11](https://www.nuget.org/packages/MSTest.SourceGeneration/2.0.0-alpha.26103.11)
* MSTest.Engine: [2.0.0-alpha.26103.11](https://www.nuget.org/packages/MSTest.Engine/2.0.0-alpha.26103.11)

## <a name="4.0.2" />[4.0.2] - 2025-11-11

See full log [of v4.0.1...v4.0.2](https://github.com/microsoft/testfx/compare/v4.0.1...v4.0.2)

### Fixed

* Fix DisableAppDomain default value when not running in isolation under VSTest by @Copilot in [#6909](https://github.com/microsoft/testfx/pull/6909)
* Update Microsoft.NET.Test.Sdk version to 18.0.1 by @nohwnd in [#6924](https://github.com/microsoft/testfx/pull/6924)

### Housekeeping

* Update Microsoft.Build.Utilities.Core to 17.11.48 by @Youssef1313 in [#6846](https://github.com/microsoft/testfx/pull/6846)

### Artifacts

* MSTest: [4.0.2](https://www.nuget.org/packages/MSTest/4.0.2)
* MSTest.TestFramework: [4.0.2](https://www.nuget.org/packages/MSTest.TestFramework/4.0.2)
* MSTest.TestAdapter: [4.0.2](https://www.nuget.org/packages/MSTest.TestAdapter/4.0.2)
* MSTest.Analyzers: [4.0.2](https://www.nuget.org/packages/MSTest.Analyzers/4.0.2)
* MSTest.Sdk: [4.0.2](https://www.nuget.org/packages/MSTest.Sdk/4.0.2)
* MSTest.SourceGeneration: [2.0.0-alpha.25561.4](https://www.nuget.org/packages/MSTest.SourceGeneration/2.0.0-alpha.25561.4)
* MSTest.Engine: [2.0.0-alpha.25561.4](https://www.nuget.org/packages/MSTest.Engine/2.0.0-alpha.25561.4)

## <a name="4.0.1" />[4.0.1] - 2025-10-14

See full log [of v4.0.0...v4.0.1](https://github.com/microsoft/testfx/compare/v4.0.0...v4.0.1)

### Fixed

* Fix deployment regression by @Youssef1313 in [#6718](https://github.com/microsoft/testfx/pull/6718)

### Artifacts

* MSTest: [4.0.1](https://www.nuget.org/packages/MSTest/4.0.1)
* MSTest.TestFramework: [4.0.1](https://www.nuget.org/packages/MSTest.TestFramework/4.0.1)
* MSTest.TestAdapter: [4.0.1](https://www.nuget.org/packages/MSTest.TestAdapter/4.0.1)
* MSTest.Analyzers: [4.0.1](https://www.nuget.org/packages/MSTest.Analyzers/4.0.1)
* MSTest.Sdk: [4.0.1](https://www.nuget.org/packages/MSTest.Sdk/4.0.1)
* MSTest.SourceGeneration: [2.0.0-alpha.25514.6](https://www.nuget.org/packages/MSTest.SourceGeneration/2.0.0-alpha.25514.6)
* MSTest.Engine: [2.0.0-alpha.25514.6](https://www.nuget.org/packages/MSTest.Engine/2.0.0-alpha.25514.6)

## <a name="4.0.0" />[4.0.0] - 2025-10-07

See full log [of v3.11.0...v4.0.0](https://github.com/microsoft/testfx/compare/v3.11.0...v4.0.0)

### Added

* Support for `CallerArgumentExpression` in all Assert APIs for better messages of assertion failures.
* Added `Assert.That`, which provides easy way to write any assertion boolean expression with clear error message in case of assertion failures.

### Changed

* Breaking changes: see [Migrate from MSTest v3 to MSTest v4](https://learn.microsoft.com/dotnet/core/testing/unit-testing-mstest-migration-v3-v4).

### Artifacts

* MSTest: [4.0.0](https://www.nuget.org/packages/MSTest/4.0.0)
* MSTest.TestFramework: [4.0.0](https://www.nuget.org/packages/MSTest.TestFramework/4.0.0)
* MSTest.TestAdapter: [4.0.0](https://www.nuget.org/packages/MSTest.TestAdapter/4.0.0)
* MSTest.Analyzers: [4.0.0](https://www.nuget.org/packages/MSTest.Analyzers/4.0.0)
* MSTest.Sdk: [4.0.0](https://www.nuget.org/packages/MSTest.Sdk/4.0.0)
* MSTest.SourceGeneration: [2.0.0-alpha.25507.7](https://www.nuget.org/packages/MSTest.SourceGeneration/2.0.0-alpha.25507.7)
* MSTest.Engine: [2.0.0-alpha.25507.7](https://www.nuget.org/packages/MSTest.Engine/2.0.0-alpha.25507.7)

## <a name="3.11.1" />[3.11.1] - 2025-11-11

See full log [of v3.11.0...v3.11.1](https://github.com/microsoft/testfx/compare/v3.11.0...v3.11.1)

### Fixed

* Fix deployment regression by @Youssef1313 in [#6904](https://github.com/microsoft/testfx/pull/6904)

### Housekeeping

* Update Microsoft.Build.Utilities.Core to 17.11.48 by @Youssef1313 in [#6847](https://github.com/microsoft/testfx/pull/6847)

### Artifacts

* MSTest: [3.11.1](https://www.nuget.org/packages/MSTest/3.11.1)
* MSTest.TestFramework: [3.11.1](https://www.nuget.org/packages/MSTest.TestFramework/3.11.1)
* MSTest.TestAdapter: [3.11.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.11.1)
* MSTest.Analyzers: [3.11.1](https://www.nuget.org/packages/MSTest.Analyzers/3.11.1)
* MSTest.Sdk: [3.11.1](https://www.nuget.org/packages/MSTest.Sdk/3.11.1)
* MSTest.SourceGeneration: [1.0.0-alpha.25561.5](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25561.5)
* MSTest.Engine: [1.0.0-alpha.25561.5](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25561.5)

## <a name="3.11.0" />[3.11.0] - 2025-10-01

See full log [of v3.10.5...v3.11.0](https://github.com/microsoft/testfx/compare/v3.10.5...v3.11.0)

### Added

* Allow to opt-out of Microsoft.NET.Test.Sdk by @Evangelink in [#6233](https://github.com/microsoft/testfx/pull/6233)
* Add analyzer to flag Assert.Throws with multiple statements (MSTEST0051) by @Copilot in [#6190](https://github.com/microsoft/testfx/pull/6190)
* Add field support to DynamicDataAttribute by @Copilot in [#6203](https://github.com/microsoft/testfx/pull/6203)
* Add analyzer for DynamicDataSourceType usage (MSTEST0052) by @Copilot in [#6261](https://github.com/microsoft/testfx/pull/6261)
* Enhance Assert.AreEqual string comparison with smart context windowing and visual difference indicators by @Copilot in [#6163](https://github.com/microsoft/testfx/pull/6163)
* MSTEST0037: Recognize IsTrue(collection.\[Count|Length] \[==|>|!=] 0) patterns and cleanup by @Youssef1313 in [#6416](https://github.com/microsoft/testfx/pull/6416)
* Improve collection.Count/Length detection in MSTEST0037 by @Youssef1313 in [#6428](https://github.com/microsoft/testfx/pull/6428)
* Add analyzer for Assert APIs with format parameters (MSTEST0053) by @Copilot in [#6294](https://github.com/microsoft/testfx/pull/6294)
* Add analyzer and codefix to move from `TestContext.CancellationTokenSource.Token` to `TestContext.CancellationToken` by @Copilot in [#6429](https://github.com/microsoft/testfx/pull/6429)
* Add analyzer for ignoring string method return values (MSTEST0055) by @Copilot in [#6482](https://github.com/microsoft/testfx/pull/6482)
* Is subsetof return non subset values of the superset (relates to #662) by @AtolagbeMuiz in [#6292](https://github.com/microsoft/testfx/pull/6292)
* Implement assert contains overload to accept non-generic collection by @AtolagbeMuiz in [#6417](https://github.com/microsoft/testfx/pull/6417)
* Fix swapped expected/actual analyzer to handle typeof() expressions by @Copilot in [#6555](https://github.com/microsoft/testfx/pull/6555)

### Fixed

* Fix equal sign in file name by @nohwnd in [#6389](https://github.com/microsoft/testfx/pull/6389)
* Fix MSTEST0046 code fix removing empty lines by preserving leading trivia by @Copilot in [#6363](https://github.com/microsoft/testfx/pull/6363)
* Fix OneLoc syntax: Replace natural language locking instructions with proper {Locked=""} format by @Copilot in [#6442](https://github.com/microsoft/testfx/pull/6442)
* Fix some bugs with TestMethodShouldBeValidCodeFix by @Evangelink in [#6450](https://github.com/microsoft/testfx/pull/6450)
* Fix MSTEST0017 false positive when comparing literals to properties with "expected" names by @Copilot in [#6456](https://github.com/microsoft/testfx/pull/6456)
* More async usage by @Youssef1313 in [#6582](https://github.com/microsoft/testfx/pull/6582)
* Fix MSTEST0025 false positive for reference types in Assert.IsNull() by @Copilot in [#6601](https://github.com/microsoft/testfx/pull/6601)
* Fix MSTEST0037 false positive for Contains with type different from the generic parameter of `IEnumerable<T>` by @Youssef1313 in [#6607](https://github.com/microsoft/testfx/pull/6607)
* Don't suggest HasCount when Length/Count access is on the "expected" side by @Youssef1313 in [#6608](https://github.com/microsoft/testfx/pull/6608)
* Fix flow cancellation token codefix to use named arg when necessary by @Youssef1313 in [#6617](https://github.com/microsoft/testfx/pull/6617)
* Performance improvements:
  * Performance: Reduce unnecessary logic in UpdateInfoIfTestInitializeOrCleanupMethod by @Youssef1313 in [#6318](https://github.com/microsoft/testfx/pull/6318)
  * Avoid ManagedNameHelper when possible by @Youssef1313 in [#6319](https://github.com/microsoft/testfx/pull/6319)
  * Avoid accessing TestCase.Traits when possible by @Youssef1313 in [#6353](https://github.com/microsoft/testfx/pull/6353)
  * Cleanup TestContextImplementation by @Youssef1313 in [#6352](https://github.com/microsoft/testfx/pull/6352)
  * Prevent unnecessary `List<TestCase>` allocations by @Youssef1313 in [#6370](https://github.com/microsoft/testfx/pull/6370)
  * Avoid iterator allocations by @Youssef1313 in [#6369](https://github.com/microsoft/testfx/pull/6369)
  * Optimize tcm properties by @Youssef1313 in [#6372](https://github.com/microsoft/testfx/pull/6372)
  * Early exit RunTestCleanupMethodAsync if no cleanups by @Youssef1313 in [#6379](https://github.com/microsoft/testfx/pull/6379)
  * Don't store fixture tests when the feature isn't used by @Youssef1313 in [#6378](https://github.com/microsoft/testfx/pull/6378)
  * Avoid LINQ in TryExecuteFoldedDataDrivenTestsAsync by @Youssef1313 in [#6376](https://github.com/microsoft/testfx/pull/6376)

### Housekeeping

* Update copilot-instructions.md by @nohwnd in [#6280](https://github.com/microsoft/testfx/pull/6280)
* Fix missing "throw" for unreachable code path in FormatStringComparisonMessage by @Youssef1313 in [#6299](https://github.com/microsoft/testfx/pull/6299)
* Made changes to dev-guide by @AtolagbeMuiz in [#6254](https://github.com/microsoft/testfx/pull/6254)
* Fix build incrementality by @Youssef1313 in [#6443](https://github.com/microsoft/testfx/pull/6443)
* Make acceptance tests cancellable quickly by @Evangelink in [#6502](https://github.com/microsoft/testfx/pull/6502)
* Remove extra reference to MSTest.Analyzers by @Youssef1313 in [#6548](https://github.com/microsoft/testfx/pull/6548)
* Fix typo in protocol introduction by @nohwnd in [#6588](https://github.com/microsoft/testfx/pull/6588)
* Update Playwright version to 1.55.0 by @Youssef1313 in [#6631](https://github.com/microsoft/testfx/pull/6631)
* Update AspireHostingTestingVersion to 9.5.0 by @Youssef1313 in [#6629](https://github.com/microsoft/testfx/pull/6629)

### New Contributors

* @AtolagbeMuiz made their first contribution in [#6254](https://github.com/microsoft/testfx/pull/6254)

### Artifacts

* MSTest: [3.11.0](https://www.nuget.org/packages/MSTest/3.11.0)
* MSTest.TestFramework: [3.11.0](https://www.nuget.org/packages/MSTest.TestFramework/3.11.0)
* MSTest.TestAdapter: [3.11.0](https://www.nuget.org/packages/MSTest.TestAdapter/3.11.0)
* MSTest.Analyzers: [3.11.0](https://www.nuget.org/packages/MSTest.Analyzers/3.11.0)
* MSTest.Sdk: [3.11.0](https://www.nuget.org/packages/MSTest.Sdk/3.11.0)
* MSTest.SourceGeneration: [1.0.0-alpha.25501.5](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25501.5)
* MSTest.Engine: [1.0.0-alpha.25501.5](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25501.5)

## <a name="3.10.5" />[3.10.5] - 2025-09-30

See full log [of v3.10.4...v3.10.5](https://github.com/microsoft/testfx/compare/v3.10.4...v3.10.5)

### Fixed

* Include TestFramework.Extensions.dll in TestAdapter NuGet package for .NET Framework by @Youssef1313 in [#6625](https://github.com/microsoft/testfx/pull/6625)

### Artifacts

* MSTest: [3.10.5](https://www.nuget.org/packages/MSTest/3.10.5)
* MSTest.TestFramework: [3.10.5](https://www.nuget.org/packages/MSTest.TestFramework/3.10.5)
* MSTest.TestAdapter: [3.10.5](https://www.nuget.org/packages/MSTest.TestAdapter/3.10.5)
* MSTest.Analyzers: [3.10.5](https://www.nuget.org/packages/MSTest.Analyzers/3.10.5)
* MSTest.Sdk: [3.10.5](https://www.nuget.org/packages/MSTest.Sdk/3.10.5)
* MSTest.SourceGeneration: [1.0.0-alpha.25480.6](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25480.6)
* MSTest.Engine: [1.0.0-alpha.25480.6](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25480.6)

## <a name="3.10.4" />[3.10.4] - 2025-09-02

See full log [of v3.10.3...v3.10.4](https://github.com/microsoft/testfx/compare/v3.10.3...v3.10.4)

### Fixed

* Synchronize _testContextMessageStringBuilder by @Youssef1313 in [#6459](https://github.com/microsoft/testfx/pull/6459)
* Fix MSTEST0001 (parallelization analyzer) to work with VSTest by @Youssef1313 in [#6480](https://github.com/microsoft/testfx/pull/6480)
* Fix StringAssertToAssertFixer to swap StringComparison and message arguments by @Youssef1313 in [#6481](https://github.com/microsoft/testfx/pull/6481)
* Fix MSTEST0002 codefix to not change modifier order by @Youssef1313 in [#6479](https://github.com/microsoft/testfx/pull/6479)

### Artifacts

* MSTest: [3.10.4](https://www.nuget.org/packages/MSTest/3.10.4)
* MSTest.TestFramework: [3.10.4](https://www.nuget.org/packages/MSTest.TestFramework/3.10.4)
* MSTest.TestAdapter: [3.10.4](https://www.nuget.org/packages/MSTest.TestAdapter/3.10.4)
* MSTest.Analyzers: [3.10.4](https://www.nuget.org/packages/MSTest.Analyzers/3.10.4)
* MSTest.Sdk: [3.10.4](https://www.nuget.org/packages/MSTest.Sdk/3.10.4)
* MSTest.SourceGeneration: [1.0.0-alpha.25452.8](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25452.8)
* MSTest.Engine: [1.0.0-alpha.25452.8](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25452.8)

## <a name="3.10.3" />[3.10.3] - 2025-08-26

See full log [of v3.10.2...v3.10.3](https://github.com/microsoft/testfx/compare/v3.10.2...v3.10.3)

### Fixed

* No change, released to keep version aligned with Microsoft.Testing.Platform.

### Artifacts

* MSTest: [3.10.3](https://www.nuget.org/packages/MSTest/3.10.3)
* MSTest.TestFramework: [3.10.3](https://www.nuget.org/packages/MSTest.TestFramework/3.10.3)
* MSTest.TestAdapter: [3.10.3](https://www.nuget.org/packages/MSTest.TestAdapter/3.10.3)
* MSTest.Analyzers: [3.10.3](https://www.nuget.org/packages/MSTest.Analyzers/3.10.3)
* MSTest.Sdk: [3.10.3](https://www.nuget.org/packages/MSTest.Sdk/3.10.3)
* MSTest.SourceGeneration: [1.0.0-alpha.25425.9](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25425.9)
* MSTest.Engine: [1.0.0-alpha.25425.9](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25425.9)

## <a name="3.10.2" />[3.10.2] - 2025-08-12

See full log [of v3.10.1...v3.10.2](https://github.com/microsoft/testfx/compare/v3.10.1...v3.10.2)

### Fixed

* Revert Assert.That obsoletion by @Youssef1313 in [#6323](https://github.com/microsoft/testfx/pull/6323)

### Artifacts

* MSTest: [3.10.2](https://www.nuget.org/packages/MSTest/3.10.2)
* MSTest.TestFramework: [3.10.2](https://www.nuget.org/packages/MSTest.TestFramework/3.10.2)
* MSTest.TestAdapter: [3.10.2](https://www.nuget.org/packages/MSTest.TestAdapter/3.10.2)
* MSTest.Analyzers: [3.10.2](https://www.nuget.org/packages/MSTest.Analyzers/3.10.2)
* MSTest.Sdk: [3.10.2](https://www.nuget.org/packages/MSTest.Sdk/3.10.2)
* MSTest.SourceGeneration: [1.0.0-alpha.25411.2](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25411.2)
* MSTest.Engine: [1.0.0-alpha.25411.2](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25411.2)

## <a name="3.10.1" />[3.10.1] - 2025-08-05

See full log [of v3.10.0...v3.10.1](https://github.com/microsoft/testfx/compare/v3.10.0...v3.10.1)

### Fixed

* Add compat overload for GetPipeName by @Youssef1313 in [#6227](https://github.com/microsoft/testfx/pull/6227)
* Fix race in TestContextImplementation by @Youssef1313 in [#6249](https://github.com/microsoft/testfx/pull/6249)
* Fix codefix of analyzer for flowing cancellation token by @Copilot in [#6239](https://github.com/microsoft/testfx/pull/6239)
* Don't return null types from AssemblyEnumerator when ReflectionTypeLoadException is encountered by @Youssef1313 in [#6276](https://github.com/microsoft/testfx/pull/6276)
* Fix analyzer false positives for collection asserts by @Youssef1313 in [#6300](https://github.com/microsoft/testfx/pull/6300)

### Artifacts

* MSTest: [3.10.1](https://www.nuget.org/packages/MSTest/3.10.1)
* MSTest.TestFramework: [3.10.1](https://www.nuget.org/packages/MSTest.TestFramework/3.10.1)
* MSTest.TestAdapter: [3.10.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.10.1)
* MSTest.Analyzers: [3.10.1](https://www.nuget.org/packages/MSTest.Analyzers/3.10.1)
* MSTest.Sdk: [3.10.1](https://www.nuget.org/packages/MSTest.Sdk/3.10.1)
* MSTest.SourceGeneration: [1.0.0-alpha.25405.1](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25405.1)
* MSTest.Engine: [1.0.0-alpha.25405.1](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25405.1)

## <a name="3.10.0" />[3.10.0] - 2025-07-29

See full log [of v3.9.3...v3.10.0](https://github.com/microsoft/testfx/compare/v3.9.3...v3.10.0)

### Added

* Inherit OwnerAttribute and PriorityAttribute from TestPropertyAttribute by @Youssef1313 in [#5591](https://github.com/microsoft/testfx/pull/5591)
* Better handling of MSTest.TestAdapter under .NET Standard by @Youssef1313 in [#5647](https://github.com/microsoft/testfx/pull/5647)
* Add implicit using even when not using MSTest.Sdk by @Youssef1313 in [#5589](https://github.com/microsoft/testfx/pull/5589)
* Allow serialization of DateOnly/TimeOnly for parameterized tests by @Youssef1313 in [#5676](https://github.com/microsoft/testfx/pull/5676)
* Implement analyzer/codefix to move from DataTestMethodAttribute to TestMethodAttribute by @Copilot in [#5706](https://github.com/microsoft/testfx/pull/5706)
* Error if framework/adapter versions are mismatched at runtime by @Youssef1313 in [#5703](https://github.com/microsoft/testfx/pull/5703)
* Add predicate-based overloads for Assert.ContainsSingle API by @Copilot in [#5767](https://github.com/microsoft/testfx/pull/5767)
* Add Assert.IsInRange API with three overloads by @Copilot in [#5765](https://github.com/microsoft/testfx/pull/5765)
* Add comparison Assert APIs (IsGreaterThan, IsLessThan, IsPositive, IsNegative) by @Copilot in [#5790](https://github.com/microsoft/testfx/pull/5790)
* Add analyzer to suggest using cooperative cancellation for timeout by @Copilot in [#5786](https://github.com/microsoft/testfx/pull/5786)
* Deprecates `That` property and suggest `Instance` instead by @Evangelink in [#5811](https://github.com/microsoft/testfx/pull/5811)
* Improve error message for all Assert.Contains.cs APIs by @Copilot in [#5793](https://github.com/microsoft/testfx/pull/5793)
* Add Assert StartsWith/DoesNotStartWith, EndsWith/DoesNotEndsWith, MatchesRegex/DoesNotMatchRegex by @Evangelink in [#5768](https://github.com/microsoft/testfx/pull/5768)
* Obsolete Assert.Equals and add obsolete Assert.ReferenceEquals by @Copilot in [#5815](https://github.com/microsoft/testfx/pull/5815)
* Bump AvoidExpectedExceptionAttributeAnalyzer to warning by @Youssef1313 in [#5864](https://github.com/microsoft/testfx/pull/5864)
* Bump UseNewerAssertThrowsAnalyzer to warning by @Youssef1313 in [#5863](https://github.com/microsoft/testfx/pull/5863)
* Add analyzer and code fix to migrate from StringAssert to Assert APIs by @Copilot in [#5792](https://github.com/microsoft/testfx/pull/5792)
* Improve DataRow type mismatch error messages with descriptive parameter information by @Copilot in [#5819](https://github.com/microsoft/testfx/pull/5819)
* Inherit DescriptionAttribute from TestPropertyAttribute by @Youssef1313 in [#6004](https://github.com/microsoft/testfx/pull/6004)
* Add CIConditionAttribute to support CI-specific test execution control by @Copilot in [#5797](https://github.com/microsoft/testfx/pull/5797)
* Obsolete CssIteration and CssProjectStructure attributes for v3.10 by @Copilot in [#5981](https://github.com/microsoft/testfx/pull/5981)
* Support passing arguments to DynamicData methods by @Youssef1313 in [#5892](https://github.com/microsoft/testfx/pull/5892)
* Add TestCategories property to ITestDataRow for per-test-case categorization by @Copilot in [#5795](https://github.com/microsoft/testfx/pull/5795)
* Add diagnostic suppressor for IDE0060 warnings on TestContext parameters in MSTest fixture methods by @Copilot in [#6055](https://github.com/microsoft/testfx/pull/6055)
* Add analyzer for incorrect TestContext property usage in fixture methods by @Copilot in [#5990](https://github.com/microsoft/testfx/pull/5990)
* Update UseProperAssertMethodsAnalyzer to handle more use cases by @Copilot in [#6058](https://github.com/microsoft/testfx/pull/6058)
* Add analyzer to flow TestContext.CTS.Token by @Youssef1313 in [#6126](https://github.com/microsoft/testfx/pull/6126)
* Obsolete `TestTimeout` by @Evangelink in [#6144](https://github.com/microsoft/testfx/pull/6144)
* Make ConditionBaseAttribute.IgnoreMessage settable by @Evangelink in [#6150](https://github.com/microsoft/testfx/pull/6150)
* Add GlobalTestInitializeAttribute and GlobalTestCleanupAttribute by @Youssef1313 in [#6132](https://github.com/microsoft/testfx/pull/6132)

### Fixed

* OSConditionAttribute: Make ignore message depend on ConditionMode by @Youssef1313 in [#5587](https://github.com/microsoft/testfx/pull/5587)
* Fix MSTEST0004 analyzer to recognize TestClass-derived attributes by @Copilot in [#5600](https://github.com/microsoft/testfx/pull/5600)
* Fix MSTEST0005 false positive when using null-checking with TestContext constructor parameter by @Copilot in [#5601](https://github.com/microsoft/testfx/pull/5601)
* Fix async void analyzer to detect StringAssert and CollectionAssert by @Copilot in [#5650](https://github.com/microsoft/testfx/pull/5650)
* Fix leak in TestRunCancellationToken by @Youssef1313 in [#5730](https://github.com/microsoft/testfx/pull/5730)
* Fix TraceListenerManager thread safety issue by @Youssef1313 in [#5750](https://github.com/microsoft/testfx/pull/5750)
* Store the actual data to instead of deserializing by @Youssef1313 in [#5778](https://github.com/microsoft/testfx/pull/5778)
* Fix STA regression when async method completes asynchronously between sync methods by @Youssef1313 in [#5922](https://github.com/microsoft/testfx/pull/5922)
* Call GetDisplayName with the right arguments when tuples are used by @Youssef1313 in [#5929](https://github.com/microsoft/testfx/pull/5929)
* Fix MSTEST0020 codefix placing code in static constructors by @Copilot in [#5935](https://github.com/microsoft/testfx/pull/5935)
* Fix MSTEST0020 codefix constructor added in place of the TestInitialize method by @Copilot in [#5944](https://github.com/microsoft/testfx/pull/5944)
* Fix TypeContainingTestMethodShouldBeATestClassAnalyzer to handle structs with TestMethod by @Copilot in [#5818](https://github.com/microsoft/testfx/pull/5818)
* MSTest configuration improvement by @Youssef1313 in [#6078](https://github.com/microsoft/testfx/pull/6078)
* Fix nullability suppressor for TestContext when explicit constructor is declared by @Youssef1313 in [#6139](https://github.com/microsoft/testfx/pull/6139)
* Fix codefix behavior for partial classes with TestCleanup and Dispose in different parts by @Copilot in [#6164](https://github.com/microsoft/testfx/pull/6164)
* Add missing `Func<object?>` overload to ThrowsExactly by @Youssef1313 in [#6195](https://github.com/microsoft/testfx/pull/6195)

### Housekeeping

* Simplify reflection by @Youssef1313 in [#4702](https://github.com/microsoft/testfx/pull/4702)
* remove redudnant cast to IReadOnlyList and add a not null ckeck in AssemblyEnumeratorTests by @SimonCropp in [#5402](https://github.com/microsoft/testfx/pull/5402)
* use more collection expressions and mark as error in editorconfig by @SimonCropp in [#5377](https://github.com/microsoft/testfx/pull/5377)
* Add `copilot-instructions.md` by @Evangelink in [#5798](https://github.com/microsoft/testfx/pull/5798)
* Move files from adapter to platform services project by @Evangelink in [#5713](https://github.com/microsoft/testfx/pull/5713)
* Use ConfigureAwait(false) by @Youssef1313 in [#5719](https://github.com/microsoft/testfx/pull/5719)
* Add Dependabot configuration for .NET SDK updates by @JamieMagee in [#5861](https://github.com/microsoft/testfx/pull/5861)
* projects should inherit defined constants by @SimonCropp in [#5893](https://github.com/microsoft/testfx/pull/5893)
* check logging level in BridgedTraceLogger by @SimonCropp in [#5904](https://github.com/microsoft/testfx/pull/5904)
* fix nullability of CreateBindCtx by @SimonCropp in [#5907](https://github.com/microsoft/testfx/pull/5907)
* remove-zero-width-spaces-from-banned-symbols by @SimonCropp in [#5912](https://github.com/microsoft/testfx/pull/5912)
* use some string interpolation by @SimonCropp in [#5915](https://github.com/microsoft/testfx/pull/5915)
* use char based overloads by @SimonCropp in [#5916](https://github.com/microsoft/testfx/pull/5916)
* use some computed properties by @SimonCropp in [#5961](https://github.com/microsoft/testfx/pull/5961)
* remove some dead consts in EngineConstants by @SimonCropp in [#5967](https://github.com/microsoft/testfx/pull/5967)
* redundant null check in TryAddSearchDirectoriesSpecifiedInRunSettingsToAssemblyResolver by @SimonCropp in [#5966](https://github.com/microsoft/testfx/pull/5966)
* avoid dictionary lookups using TryAdd by @SimonCropp in [#5983](https://github.com/microsoft/testfx/pull/5983)
* remove redundnant escapedClassFullName in AppendAssemblyTestNodeBuilderContent by @SimonCropp in [#6012](https://github.com/microsoft/testfx/pull/6012)
* use the in built StringBuilder append char count by @SimonCropp in [#6013](https://github.com/microsoft/testfx/pull/6013)
* remove some un-used variables by @SimonCropp in [#6010](https://github.com/microsoft/testfx/pull/6010)
* Dont generate documentation for tests and samples by @SimonCropp in [#5441](https://github.com/microsoft/testfx/pull/5441)
* remove some empty type declarations by @SimonCropp in [#6041](https://github.com/microsoft/testfx/pull/6041)
* simplify IsNaN checks by @SimonCropp in [#6043](https://github.com/microsoft/testfx/pull/6043)
* use some exception filters by @SimonCropp in [#6049](https://github.com/microsoft/testfx/pull/6049)
* remove some un-used polyfills by @SimonCropp in [#6042](https://github.com/microsoft/testfx/pull/6042)
* fix Coxtext typo by @SimonCropp in [#6051](https://github.com/microsoft/testfx/pull/6051)
* Fix incorrect comments by @martincostello in [#6189](https://github.com/microsoft/testfx/pull/6189)

### New Contributors

* @JamieMagee made their first contribution in [#5861](https://github.com/microsoft/testfx/pull/5861)
* @martincostello made their first contribution in [#6198](https://github.com/microsoft/testfx/pull/6189)

### Artifacts

* MSTest: [3.10.0](https://www.nuget.org/packages/MSTest/3.10.0)
* MSTest.TestFramework: [3.10.0](https://www.nuget.org/packages/MSTest.TestFramework/3.10.0)
* MSTest.TestAdapter: [3.10.0](https://www.nuget.org/packages/MSTest.TestAdapter/3.10.0)
* MSTest.Analyzers: [3.10.0](https://www.nuget.org/packages/MSTest.Analyzers/3.10.0)
* MSTest.Sdk: [3.10.0](https://www.nuget.org/packages/MSTest.Sdk/3.10.0)
* MSTest.SourceGeneration: [1.0.0-alpha.25379.8](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25379.8)
* MSTest.Engine: [1.0.0-alpha.25379.8](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25379.8)

## <a name="3.9.3" />[3.9.3] - 2025-06-17

See full log [of v3.9.2...v3.9.3](https://github.com/microsoft/testfx/compare/v3.9.2...v3.9.3)

### Fixed

* No change, released to keep version aligned with Microsoft.Testing.Platform.

### Artifacts

* MSTest: [3.9.3](https://www.nuget.org/packages/MSTest/3.9.3)
* MSTest.TestFramework: [3.9.3](https://www.nuget.org/packages/MSTest.TestFramework/3.9.3)
* MSTest.TestAdapter: [3.9.3](https://www.nuget.org/packages/MSTest.TestAdapter/3.9.3)
* MSTest.Analyzers: [3.9.3](https://www.nuget.org/packages/MSTest.Analyzers/3.9.3)
* MSTest.Sdk: [3.9.3](https://www.nuget.org/packages/MSTest.Sdk/3.9.3)
* Microsoft.Testing.Extensions.CrashDump: [1.7.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.7.3)
* Microsoft.Testing.Extensions.HangDump: [1.7.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.7.3)
* Microsoft.Testing.Extensions.HotReload: [1.7.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.7.3)
* Microsoft.Testing.Extensions.Retry: [1.7.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.7.3)
* Microsoft.Testing.Extensions.TrxReport: [1.7.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.7.3)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25317.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25317.1)
* MSTest.SourceGeneration: [1.0.0-alpha.25317.1](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25317.1)
* MSTest.Engine: [1.0.0-alpha.25317.1](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25317.1)

## <a name="3.9.2" />[3.9.2] - 2025-06-10

See full log [of v3.9.1...v3.9.2](https://github.com/microsoft/testfx/compare/v3.9.1...v3.9.2)

### Fixed

* Fix MSTEST0042 (duplicate data row) false positive with Zero/NegativeZero by @Youssef1313 in [#5684](https://github.com/microsoft/testfx/pull/5684)
* Ensure TestMethodAttribute.Execute is run on the correct execution context by @Youssef1313 in [#5688](https://github.com/microsoft/testfx/pull/5688)
* Avoid loading System.Threading.Tasks.Extensions when not needed by @Youssef1313 in [#5694](https://github.com/microsoft/testfx/pull/5694)
* Fix UseAsync property in TestMethodAttribute derived classes to use type checks by @Youssef1313 and @Copilot in [#5708](https://github.com/microsoft/testfx/pull/5708)
* Fix UnitTestRunner leaking some test class instances by @Youssef1313 in [#5715](https://github.com/microsoft/testfx/pull/5715)

### Artifacts

* MSTest: [3.9.2](https://www.nuget.org/packages/MSTest/3.9.2)
* MSTest.TestFramework: [3.9.2](https://www.nuget.org/packages/MSTest.TestFramework/3.9.2)
* MSTest.TestAdapter: [3.9.2](https://www.nuget.org/packages/MSTest.TestAdapter/3.9.2)
* MSTest.Analyzers: [3.9.2](https://www.nuget.org/packages/MSTest.Analyzers/3.9.2)
* MSTest.Sdk: [3.9.2](https://www.nuget.org/packages/MSTest.Sdk/3.9.2)
* Microsoft.Testing.Extensions.CrashDump: [1.7.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.7.2)
* Microsoft.Testing.Extensions.HangDump: [1.7.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.7.2)
* Microsoft.Testing.Extensions.HotReload: [1.7.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.7.2)
* Microsoft.Testing.Extensions.Retry: [1.7.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.7.2)
* Microsoft.Testing.Extensions.TrxReport: [1.7.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.7.2)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25310.6](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25310.6)
* MSTest.SourceGeneration: [1.0.0-alpha.25310.6](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25310.6)
* MSTest.Engine: [1.0.0-alpha.25310.6](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25310.6)

## <a name="3.9.1" />[3.9.1] - 2025-05-27

See full log [of v3.9.0...v3.9.1](https://github.com/microsoft/testfx/compare/v3.9.0...v3.9.1)

### Fixed

* Make ConditionBaseAttribute.Mode public by @Youssef1313 in [#5581](https://github.com/microsoft/testfx/pull/5581)
* Add missing overload for Assert.Throws by @Youssef1313 in [#5619](https://github.com/microsoft/testfx/pull/5619)
* Fix System.MissingMethodException for KeyValuePair Deconstruction by @Youssef1313 in [#5633](https://github.com/microsoft/testfx/pull/5633)
* Run the whole ExecuteInternal logic under the right execution context by @Youssef1313 in [#5636](https://github.com/microsoft/testfx/pull/5636)

### Artifacts

* MSTest: [3.9.1](https://www.nuget.org/packages/MSTest/3.9.1)
* MSTest.TestFramework: [3.9.1](https://www.nuget.org/packages/MSTest.TestFramework/3.9.1)
* MSTest.TestAdapter: [3.9.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.9.1)
* MSTest.Analyzers: [3.9.1](https://www.nuget.org/packages/MSTest.Analyzers/3.9.1)
* MSTest.Sdk: [3.9.1](https://www.nuget.org/packages/MSTest.Sdk/3.9.1)
* Microsoft.Testing.Extensions.CrashDump: [1.7.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.7.1)
* Microsoft.Testing.Extensions.HangDump: [1.7.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.7.1)
* Microsoft.Testing.Extensions.HotReload: [1.7.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.7.1)
* Microsoft.Testing.Extensions.Retry: [1.7.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.7.1)
* Microsoft.Testing.Extensions.TrxReport: [1.7.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.7.1)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25277.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25277.3)
* MSTest.SourceGeneration: [1.0.0-alpha.25277.3](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25277.3)
* MSTest.Engine: [1.0.0-alpha.25277.3](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25277.3)

## <a name="3.9.0" />[3.9.0] - 2025-05-20

See full log [of v3.8.3...v3.9.0](https://github.com/microsoft/testfx/compare/v3.8.3...v3.9.0)

### Added

* Allow async test methods for UITestMethod on UWP and WinUI by @Youssef1313 in [#5297](https://github.com/microsoft/testfx/pull/5297)
* Add analyzer for duplicate data row by @Youssef1313 in [#5144](https://github.com/microsoft/testfx/pull/5144)
* Add `Func<object>` overloads for Assert.Throws[Exactly] by @Youssef1313 in [#5313](https://github.com/microsoft/testfx/pull/5313)
* Add TestRunCount to TestContext by @Youssef1313 in [#5425](https://github.com/microsoft/testfx/pull/5425)

### Fixed

* Fix ClassCleanup not called when the first test in class is ignored by @Youssef1313 in [#5070](https://github.com/microsoft/testfx/pull/5070)
* Write warnings outside of appdomain by @nohwnd in [#5371](https://github.com/microsoft/testfx/pull/5371)
* Fix MSTEST0038 message by @Youssef1313 in [#5008](https://github.com/microsoft/testfx/pull/5008)
* Fix parameterized test treated as ignored when using VSTest in Test Explorer by @Youssef1313 in [#5020](https://github.com/microsoft/testfx/pull/5020)
* Avoid handling tuples for test methods with only object[] parameter by @Youssef1313 in [#5013](https://github.com/microsoft/testfx/pull/5013)
* Follow-up to ignore fix by @Youssef1313 in [#5042](https://github.com/microsoft/testfx/pull/5042)
* Fix discard handling for newer Assert.Throws codefix by @Youssef1313 in [#5117](https://github.com/microsoft/testfx/pull/5117)
* Ship props/targets of MSTest.TestFramework and MSTest.TestAdapter in both build and buildTransitive by @Youssef1313 in [#5220](https://github.com/microsoft/testfx/pull/5220)
* Fix TestFailedException outcome not propagating to TestResult outcome by @Youssef1313 in [#5236](https://github.com/microsoft/testfx/pull/5236)
* Fix stackoverflow in Assert.DoesNotContain by @Youssef1313 in [#5275](https://github.com/microsoft/testfx/pull/5275)
* Fix typo in docs for StringAssert.That by @YoshiRulz in [#5281](https://github.com/microsoft/testfx/pull/5281)
* Fix TypeCache re-calculating info when running in parallel by @Youssef1313 in [#5291](https://github.com/microsoft/testfx/pull/5291)
* Fix test property not considering the test class correctly by @Youssef1313 in [#5293](https://github.com/microsoft/testfx/pull/5293)
* Fix typo in TestMethodAttribute documentation by @bjornhellander in [#5300](https://github.com/microsoft/testfx/pull/5300)
* Fix parameterized UI tests for WinUI by @Youssef1313 in [#5305](https://github.com/microsoft/testfx/pull/5305)
* Fix MSTEST0032 false positive with nullability analysis by @Youssef1313 in [#5315](https://github.com/microsoft/testfx/pull/5315)
* Move System.Threading.Tasks.Extensions to TestFramework by @Youssef1313 in [#5330](https://github.com/microsoft/testfx/pull/5330)
* remove redundant null check in WriteExceptionAsync by @SimonCropp in [#5393](https://github.com/microsoft/testfx/pull/5393)
* remove redundant null checks in DeploymentItemUtility by @SimonCropp in [#5399](https://github.com/microsoft/testfx/pull/5399)
* add disable CS0618 to MSTestSettingsTests by @SimonCropp in [#5389](https://github.com/microsoft/testfx/pull/5389)
* remove redundant catch by @SimonCropp in [#5376](https://github.com/microsoft/testfx/pull/5376)
* remove redundant ReflectHelper constructor by @SimonCropp in [#5379](https://github.com/microsoft/testfx/pull/5379)
* remove redundant braces and mark as error in rider and R# by @SimonCropp in [#5380](https://github.com/microsoft/testfx/pull/5380)
* avoid redundant where and mark as an error for rider and r# by @SimonCropp in [#5384](https://github.com/microsoft/testfx/pull/5384)
* Update MSTestSettingsTests.cs by @SimonCropp in [#5388](https://github.com/microsoft/testfx/pull/5388)
* remove redundant null checks in UnitTestRunnerTests by @SimonCropp in [#5390](https://github.com/microsoft/testfx/pull/5390)
* remove redundant null checks in AssemblyEnumeratorTests by @SimonCropp in [#5391](https://github.com/microsoft/testfx/pull/5391)
* remove redundant null check in UnitTestElement by @SimonCropp in [#5400](https://github.com/microsoft/testfx/pull/5400)
* fix nullability in TestableMSTestAdapterSettings by @SimonCropp in [#5387](https://github.com/microsoft/testfx/pull/5387)
* Downgrade error entries in .editorconfig to warning by @Youssef1313 in [#5416](https://github.com/microsoft/testfx/pull/5416)
* Conditional expression can be rewritten as null-coalescing and mark as warning by @SimonCropp in [#5429](https://github.com/microsoft/testfx/pull/5429)
* remove un-used IParameterInfo by @SimonCropp in [#5431](https://github.com/microsoft/testfx/pull/5431)
* remove Trimming, AOT, and SingleFile config from MSTest.SourceGeneration by @SimonCropp in [#5433](https://github.com/microsoft/testfx/pull/5433)
* Add test for TestContext.TestRunCount by @Youssef1313 in [#5440](https://github.com/microsoft/testfx/pull/5440)
* Add test for TestProperty attribute by @Youssef1313 in [#5439](https://github.com/microsoft/testfx/pull/5439)
* remove dead code from SourceGeneration by @SimonCropp in [#5446](https://github.com/microsoft/testfx/pull/5446)
* use-char-based-replace-in-string by @SimonCropp in [#5447](https://github.com/microsoft/testfx/pull/5447)
* remove un-used static class EquatableArray by @SimonCropp in [#5445](https://github.com/microsoft/testfx/pull/5445)
* Fix exception in assembly initialize shown as aggregate exception by @Youssef1313 in [#5498](https://github.com/microsoft/testfx/pull/5498)
* Skip analyzing TestContext fields that are generated via primary constructor parameters by @Youssef1313 in [#5501](https://github.com/microsoft/testfx/pull/5501)
* Fix MSTEST0017 (actual/expected order) false negative for conversions by @Youssef1313 in [#5502](https://github.com/microsoft/testfx/pull/5502)
* Avoid overwriting TestFailureException by @Youssef1313 in [#5505](https://github.com/microsoft/testfx/pull/5505)
* Add some unit tests for Assert.Contains/DoesNotContain by @Evangelink in [#5541](https://github.com/microsoft/testfx/pull/5541)
* Fix false positive of Assert.IsTrue(x == null) when x is a pointer type by @Youssef1313 in [#5548](https://github.com/microsoft/testfx/pull/5548)

### Artifacts

* MSTest: [3.9.0](https://www.nuget.org/packages/MSTest/3.9.0)
* MSTest.TestFramework: [3.9.0](https://www.nuget.org/packages/MSTest.TestFramework/3.9.0)
* MSTest.TestAdapter: [3.9.0](https://www.nuget.org/packages/MSTest.TestAdapter/3.9.0)
* MSTest.Analyzers: [3.9.0](https://www.nuget.org/packages/MSTest.Analyzers/3.9.0)
* MSTest.Sdk: [3.9.0](https://www.nuget.org/packages/MSTest.Sdk/3.9.0)
* Microsoft.Testing.Extensions.CrashDump: [1.7.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.7.0)
* Microsoft.Testing.Extensions.HangDump: [1.7.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.7.0)
* Microsoft.Testing.Extensions.HotReload: [1.7.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.7.0)
* Microsoft.Testing.Extensions.Retry: [1.7.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.7.0)
* Microsoft.Testing.Extensions.TrxReport: [1.7.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.7.0)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25256.6](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25256.6)
* MSTest.SourceGeneration: [1.0.0-alpha.25256.6](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25256.6)
* MSTest.Engine: [1.0.0-alpha.25256.6](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25256.6)

## <a name="3.8.3" />[3.8.3] - 2025-03-17

See full log [of v3.8.2...v3.8.3](https://github.com/microsoft/testfx/compare/v3.8.2...v3.8.3)

### Fixed

* Fix discard handling for newer Assert.Throws codefix by @Youssef1313 in [#5118](https://github.com/microsoft/testfx/pull/5118)
* Fix `parallelism:enabled` incorrectly setting `OrderTestsByNameInClass` by @Youssef1313 in [#5114](https://github.com/microsoft/testfx/pull/5114)
* Ship props/targets of MSTest.TestFramework and MSTest.TestAdapter in both build and buildTransitive by @Youssef1313 in [#5221](https://github.com/microsoft/testfx/pull/5221)
* Fix TestFailedException outcome not propagating to TestResult outcome by @Youssef1313 in [#5244](https://github.com/microsoft/testfx/pull/5244)
* Remove extra space by @nohwnd in [#5252](https://github.com/microsoft/testfx/pull/5252)

### Artifacts

* MSTest: [3.8.3](https://www.nuget.org/packages/MSTest/3.8.3)
* MSTest.TestFramework: [3.8.3](https://www.nuget.org/packages/MSTest.TestFramework/3.8.3)
* MSTest.TestAdapter: [3.8.3](https://www.nuget.org/packages/MSTest.TestAdapter/3.8.3)
* MSTest.Analyzers: [3.8.3](https://www.nuget.org/packages/MSTest.Analyzers/3.8.3)
* MSTest.Sdk: [3.8.3](https://www.nuget.org/packages/MSTest.Sdk/3.8.3)
* Microsoft.Testing.Extensions.CrashDump: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.6.3)
* Microsoft.Testing.Extensions.HangDump: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.6.3)
* Microsoft.Testing.Extensions.HotReload: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.6.3)
* Microsoft.Testing.Extensions.Retry: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.6.3)
* Microsoft.Testing.Extensions.TrxReport: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.6.3)
* MSTest.SourceGeneration: [1.0.0-alpha.25167.5](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25167.5)
* MSTest.Engine: [1.0.0-alpha.25167.5](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25167.5)

## <a name="3.8.2" />[3.8.2] - 2025-02-19

See full log [of v3.8.1...v3.8.2](https://github.com/microsoft/testfx/compare/v3.8.1...v3.8.2)

### Fixed

* Fix ClassCleanup not called when the first test in class is ignored by @Youssef1313 in [#5071](https://github.com/microsoft/testfx/pull/5071)

### Artifacts

* MSTest: [3.8.2](https://www.nuget.org/packages/MSTest/3.8.2)
* MSTest.TestFramework: [3.8.2](https://www.nuget.org/packages/MSTest.TestFramework/3.8.2)
* MSTest.TestAdapter: [3.8.2](https://www.nuget.org/packages/MSTest.TestAdapter/3.8.2)
* MSTest.Analyzers: [3.8.2](https://www.nuget.org/packages/MSTest.Analyzers/3.8.2)
* MSTest.Sdk: [3.8.2](https://www.nuget.org/packages/MSTest.Sdk/3.8.2)
* Microsoft.Testing.Extensions.CrashDump: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.6.2)
* Microsoft.Testing.Extensions.HangDump: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.6.2)
* Microsoft.Testing.Extensions.HotReload: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.6.2)
* Microsoft.Testing.Extensions.Retry: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.6.2)
* Microsoft.Testing.Extensions.TrxReport: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.6.2)
* MSTest.SourceGeneration: [1.0.0-alpha.25119.7](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25119.7)
* MSTest.Engine: [1.0.0-alpha.25119.7](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25119.7)

## <a name="3.8.1" />[3.8.1] - 2025-02-18

See full log [of v3.8.0...v3.8.1](https://github.com/microsoft/testfx/compare/v3.8.0...v3.8.1)

### Fixed

* Fix MSTEST0038 message by @Youssef1313 in [#5011](https://github.com/microsoft/testfx/pull/5011)
* Fix parameterized test treated as ignored when using VSTest in Test Explorer by @Youssef1313 in [#5023](https://github.com/microsoft/testfx/pull/5023)
* Avoid handling tuples for test methods with only `object[]` parameter by @Youssef1313 [#5022](https://github.com/microsoft/testfx/pull/5022)
* Set packages README correctly by @Youssef1313 in [#5030](https://github.com/microsoft/testfx/pull/5030)
* Fix serialization of exceptions by BinaryFormatter in .NET Framework by @nohwnd in [#5055](https://github.com/microsoft/testfx/pull/5055)

### Artifacts

* MSTest: [3.8.1](https://www.nuget.org/packages/MSTest/3.8.1)
* MSTest.TestFramework: [3.8.1](https://www.nuget.org/packages/MSTest.TestFramework/3.8.1)
* MSTest.TestAdapter: [3.8.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.8.1)
* MSTest.Analyzers: [3.8.1](https://www.nuget.org/packages/MSTest.Analyzers/3.8.1)
* MSTest.Sdk: [3.8.1](https://www.nuget.org/packages/MSTest.Sdk/3.8.1)
* Microsoft.Testing.Extensions.CrashDump: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.6.1)
* Microsoft.Testing.Extensions.HangDump: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.6.1)
* Microsoft.Testing.Extensions.HotReload: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.6.1)
* Microsoft.Testing.Extensions.Retry: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.6.1)
* Microsoft.Testing.Extensions.TrxReport: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.6.1)
* MSTest.SourceGeneration: [1.0.0-alpha.25118.9](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25118.9)
* MSTest.Engine: [1.0.0-alpha.25118.9](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25118.9)

## <a name="3.8.0" />[3.8.0] - 2025-02-12

See full log [of v3.7.3...v3.8.0](https://github.com/microsoft/testfx/compare/v3.7.3...v3.8.0)

### Added

* Introduce Assert.Throws(Async) and Assert.ThrowsExactly(Async) APIs by @Evangelink in [#4350](https://github.com/microsoft/testfx/pull/4350)
* Support generic test method by @Youssef1313 in [#4204](https://github.com/microsoft/testfx/pull/4204)
* Add support for ValueTuple for all target frameworks by @Evangelink in [#4360](https://github.com/microsoft/testfx/pull/4360)
* Auto detect DynamicDataSourceType by @Youssef1313 in [#4340](https://github.com/microsoft/testfx/pull/4340)
* Open source Retry and Hot Reload extensions by @Evangelink in [#4354](https://github.com/microsoft/testfx/pull/4354)
* Add DisplayMessage to TestContext by @Youssef1313 in [#4345](https://github.com/microsoft/testfx/pull/4345)
* Allow any IEnumerable as return type to DynamicData source member by @Evangelink in [#4389](https://github.com/microsoft/testfx/pull/4389)
* Allow AssemblyCleanup/ClassCleanup to have TestContext parameter by @Youssef1313 in [#4387](https://github.com/microsoft/testfx/pull/4387)
* Update ExpectedException codefix to use the new Assert.Throws\[Exactly\]\[Async\] overloads by @Youssef1313 in [#4504](https://github.com/microsoft/testfx/pull/4504)
* Introduce interpolated string handler overloads for assertions by @Youssef1313 in [#4476](https://github.com/microsoft/testfx/pull/4476)
* Add analyzer for value type usage with Assert.AreSame by @Youssef1313 in [#4493](https://github.com/microsoft/testfx/pull/4493)
* Allow DynamicData source to be on base types by @Youssef1313 in [#4482](https://github.com/microsoft/testfx/pull/4482)
* Use different message for Assert.AreEqual when string difference is casing only by @Youssef1313 in [#4525](https://github.com/microsoft/testfx/pull/4525)
* Report diagnostic when AreNotSame is passed value type by @Youssef1313 in [#4523](https://github.com/microsoft/testfx/pull/4523)
* Implement analyzer and codefix to switch to Assert.ThrowsExactly\[Async\] by @Youssef1313 in [#4459](https://github.com/microsoft/testfx/pull/4459)
* Update ExpectedException analyzer message/description to use the new Assert.Throws methods (and fix typo) by @Youssef1313 in [#4527](https://github.com/microsoft/testfx/pull/4527)
* Add ability to ignore specific test cases by @Youssef1313 in [#4457](https://github.com/microsoft/testfx/pull/4457)
* Implement codefix for MSTEST0026: Avoid conditional access in assertions (and small analyzer false positive) by @Youssef1313 in [#4502](https://github.com/microsoft/testfx/pull/4502)
* Add messageBuilder overloads for Assert.Throws\[Exactly\]\[Async\] by @Youssef1313 in [#4541](https://github.com/microsoft/testfx/pull/4541)
* Implement codefix for 'Are\[Not\]Same' usage with value types by @Youssef1313 in [#4584](https://github.com/microsoft/testfx/pull/4584)
* Implement analyzer to warn for use of Assert methods in async void by @Youssef1313 in [#4640](https://github.com/microsoft/testfx/pull/4640)
* Introduce `RetryAttribute` for test methods by @Youssef1313 in [#4586](https://github.com/microsoft/testfx/pull/4586)
* Obsolete InternalTestFailureException and GenericParameterHelper by @Evangelink in [#4703](https://github.com/microsoft/testfx/pull/4703)
* Implement MSTestAnalysisMode by @Youssef1313 in [#4712](https://github.com/microsoft/testfx/pull/4712)
* Add Assert.HasCount by @Evangelink in [#4748](https://github.com/microsoft/testfx/pull/4748)
* Add UsingMSTestSdk property by @aelij in [#4754](https://github.com/microsoft/testfx/pull/4754)
* Add Assert.HasCount, Assert.IsEmpty, Assert.IsNotEmpty and Assert.ContainsSingle by @Evangelink in [#4756](https://github.com/microsoft/testfx/pull/4756)
* Support conditional tests by @Youssef1313 in [#4734](https://github.com/microsoft/testfx/pull/4734)
* MSTEST0030: add codefix by @Evangelink in [#4769](https://github.com/microsoft/testfx/pull/4769)
* Add Contains/DoesNotContain assert APIs by @Evangelink in [#4799](https://github.com/microsoft/testfx/pull/4799)
* Add GitHubWorkItem by @Evangelink in [#4813](https://github.com/microsoft/testfx/pull/4813)
* Add MSTest trace logs when using MTP by @Evangelink in [#4833](https://github.com/microsoft/testfx/pull/4833)
* Add string Contains/DoesNotContain assertions by @Evangelink in [#4842](https://github.com/microsoft/testfx/pull/4842)
* Add UWP .NET 9 support for MSTest extensions by @Sergio0694 in [#3848](https://github.com/microsoft/testfx/pull/3848)
* Add TrxReport dependency to MSTest metapackage by @Youssef1313 in [#4956](https://github.com/microsoft/testfx/pull/4956)
* Add TestDataRow class by @Youssef1313 in [#4930](https://github.com/microsoft/testfx/pull/4930)
* Add SourceGen + Engine by @Evangelink in [#4966](https://github.com/microsoft/testfx/pull/4966)
* Add CodeCoverage to MSTest metapackage by @Youssef1313 in [#4962](https://github.com/microsoft/testfx/pull/4962)

### Fixed

* Don't consider TestClassAttribute for inheritance when calculating assembly initialize/cleanup by @Youssef1313 in [#4318](https://github.com/microsoft/testfx/pull/4318)
* Fix false positive for PreferTestCleanupOverDispose on non-test classes by @Youssef1313 in [#4378](https://github.com/microsoft/testfx/pull/4378)
* Report diagnostic if DynamicData is referencing a member that's not method/property (e.g, field) (and some cleanup) by @Youssef1313 in [#4383](https://github.com/microsoft/testfx/pull/4383)
* Fix MSTestV2Files msbuild items by @Evangelink in [#4405](https://github.com/microsoft/testfx/pull/4405)
* method scope fix by @SimonCropp in [#4415](https://github.com/microsoft/testfx/pull/4415)
* Fix analyzer messages not localized by @Youssef1313 in [#4434](https://github.com/microsoft/testfx/pull/4434)
* Best effort tracking for properties assigned indirectly via fields for TestContext analyzer by @Youssef1313 in [#4439](https://github.com/microsoft/testfx/pull/4439)
* Better handling of CTS and timeout tokens by @Evangelink in [#4444](https://github.com/microsoft/testfx/pull/4444)
* Don't report MSTEST0001 when TestAdapter isn't referenced by @Youssef1313 in [#4481](https://github.com/microsoft/testfx/pull/4481)
* Don't report diagnostic for DeploymentItem on abstract class by @Youssef1313 in [#4538](https://github.com/microsoft/testfx/pull/4538)
* Fix NaN behavior for Assert.AreEqual/AreNotEqual by @Youssef1313 in [#4536](https://github.com/microsoft/testfx/pull/4536)
* Fix ExpectedException codefix to handle few edge cases by @Youssef1313 in [#4560](https://github.com/microsoft/testfx/pull/4560)
* Fix MSTEST0002 (Test classes should have valid layout) codefix crash on records by @SimonCropp in [#4580](https://github.com/microsoft/testfx/pull/4580)
* MSTEST0018: Fix FP with types implementing IEnumerable by @Evangelink in [#4924](https://github.com/microsoft/testfx/pull/4924)
* Preserve TestIdGenerationStrategy in the execution AppDomain by @Youssef1313 in [#4942](https://github.com/microsoft/testfx/pull/4942)
* Ensure to use the test execution AppDomain for loading the test assembly by @Youssef1313 in [#4952](https://github.com/microsoft/testfx/pull/4952)
* MSTEST0029 do not report on implementation of interface by @Evangelink in [#4803](https://github.com/microsoft/testfx/pull/4803)
* Reword unhandled TestMethodAttribute.Execute exception message by @Evangelink in [#4641](https://github.com/microsoft/testfx/pull/4641)
* Fix bad nullability annotation on CultureInfo by @Evangelink in [#4670](https://github.com/microsoft/testfx/pull/4670)
* Remove incorrect isReportedAtCompilationEnd for UseParallelizeAttributeAnalyzer by @Youssef1313 in [#4737](https://github.com/microsoft/testfx/pull/4737)
* Disable MSTEST0026 by default by @Evangelink in [#4816](https://github.com/microsoft/testfx/pull/4816)
* Ensure all public APIs are documented by @Evangelink in [#4920](https://github.com/microsoft/testfx/pull/4920)
* Fix some missing xml docs by @Evangelink in [#4841](https://github.com/microsoft/testfx/pull/4841)

### Housekeeping

* Move TATF based tests to MSTest by @Evangelink in [#4348](https://github.com/microsoft/testfx/pull/4348)
* Reduce alloc in GetStackTraceInformation by @SimonCropp in [#4367](https://github.com/microsoft/testfx/pull/4367)
* Remove unused resources in TestAdapter by @Youssef1313 in [#4379](https://github.com/microsoft/testfx/pull/4379)
* Improve some flaky tests by @Evangelink in [#4381](https://github.com/microsoft/testfx/pull/4381)
* Fix flakiness on test Log_WhenAsyncFlush_StreamWriterIsCalledOnlyWhenLogLevelAllowsIt by @Evangelink in [#4394](https://github.com/microsoft/testfx/pull/4394)
* Simplify adapter props and targets by @Evangelink in [#4397](https://github.com/microsoft/testfx/pull/4397)
* Fix typo in analyzer message by @Youssef1313 in [#4452](https://github.com/microsoft/testfx/pull/4452)
* Hide DataTestMethodAttribute from IntelliSense by @Youssef1313 in [#4465](https://github.com/microsoft/testfx/pull/4465)
* Add API docs feedback template by @Youssef1313 in [#4687](https://github.com/microsoft/testfx/pull/4687)
* Drop unused source gen related code by @Evangelink in [#4662](https://github.com/microsoft/testfx/pull/4662)
* Don't make TestDataSourceDiscoveryOption obsolete by @Evangelink in [#4366](https://github.com/microsoft/testfx/pull/4366)
* Drop dependency to System.ValueTuple by @Evangelink in [#4398](https://github.com/microsoft/testfx/pull/4398)
* Remove AsyncTestProperty by @Youssef1313 in [#4725](https://github.com/microsoft/testfx/pull/4725)
* Cleanup VB entrypoint by @Youssef1313 in [#4884](https://github.com/microsoft/testfx/pull/4884)
* Fix doc about supported tfms by @Evangelink in [#4825](https://github.com/microsoft/testfx/pull/4825)
* Fix MSTest metapackage README by @Youssef1313 in [#4887](https://github.com/microsoft/testfx/pull/4887)
* Many cleanup PRs by @SimonCropp!

### New Contributors

* @aelij made their first contribution in [#4754](https://github.com/microsoft/testfx/pull/4754)
* @Sergio0694 made their first contribution in [#3848](https://github.com/microsoft/testfx/pull/3848)

### Artifacts

* MSTest: [3.8.0](https://www.nuget.org/packages/MSTest/3.8.0)
* MSTest.TestFramework: [3.8.0](https://www.nuget.org/packages/MSTest.TestFramework/3.8.0)
* MSTest.TestAdapter: [3.8.0](https://www.nuget.org/packages/MSTest.TestAdapter/3.8.0)
* MSTest.Analyzers: [3.8.0](https://www.nuget.org/packages/MSTest.Analyzers/3.8.0)
* MSTest.Sdk: [3.8.0](https://www.nuget.org/packages/MSTest.Sdk/3.8.0)
* Microsoft.Testing.Extensions.CrashDump: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.6.0)
* Microsoft.Testing.Extensions.HangDump: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.6.0)
* Microsoft.Testing.Extensions.HotReload: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.6.0)
* Microsoft.Testing.Extensions.Retry: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.6.0)
* Microsoft.Testing.Extensions.TrxReport: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.6.0)
* MSTest.SourceGeneration: [1.0.0-alpha.25112.8](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25112.8)
* MSTest.Engine: [1.0.0-alpha.25112.8](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25112.8)

## <a name="3.7.3" />[3.7.3] - 2025-01-27

See full log [of v3.7.2...v3.7.3](https://github.com/microsoft/testfx/compare/v3.7.2...v3.7.3)

### Fixed

* Fix `Could not load type 'System.Threading.Lock'` error for WinUI when using net9.0 by @dependabot in [#4794](https://github.com/microsoft/testfx/pull/4794)

### Artifacts

* MSTest: [3.7.3](https://www.nuget.org/packages/MSTest/3.7.3)
* MSTest.TestFramework: [3.7.3](https://www.nuget.org/packages/MSTest.TestFramework/3.7.3)
* MSTest.TestAdapter: [3.7.3](https://www.nuget.org/packages/MSTest.TestAdapter/3.7.3)
* MSTest.Analyzers: [3.7.3](https://www.nuget.org/packages/MSTest.Analyzers/3.7.3)
* MSTest.Sdk: [3.7.3](https://www.nuget.org/packages/MSTest.Sdk/3.7.3)
* Microsoft.Testing.Extensions.CrashDump: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.5.3)
* Microsoft.Testing.Extensions.HangDump: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.5.3)
* Microsoft.Testing.Extensions.HotReload: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.5.3)
* Microsoft.Testing.Extensions.Retry: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.5.3)
* Microsoft.Testing.Extensions.TrxReport: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.5.3)

## <a name="3.7.2" />[3.7.2] - 2025-01-21

See full log [of v3.7.1...v3.7.2](https://github.com/microsoft/testfx/compare/v3.7.1...v3.7.2)

### Fixed

* Drop package ref to System.Memory by @Evangelink in [#4652](https://github.com/microsoft/testfx/pull/4652)
* Fix Tuple/ValueTuple handling of TRest by @Youssef1313 in [#4653](https://github.com/microsoft/testfx/pull/4653)

### Artifacts

* MSTest: [3.7.2](https://www.nuget.org/packages/MSTest/3.7.2)
* MSTest.TestFramework: [3.7.2](https://www.nuget.org/packages/MSTest.TestFramework/3.7.2)
* MSTest.TestAdapter: [3.7.2](https://www.nuget.org/packages/MSTest.TestAdapter/3.7.2)
* MSTest.Analyzers: [3.7.2](https://www.nuget.org/packages/MSTest.Analyzers/3.7.2)
* MSTest.Sdk: [3.7.2](https://www.nuget.org/packages/MSTest.Sdk/3.7.2)
* Microsoft.Testing.Extensions.CrashDump: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.5.2)
* Microsoft.Testing.Extensions.HangDump: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.5.2)
* Microsoft.Testing.Extensions.HotReload: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.5.2)
* Microsoft.Testing.Extensions.Retry: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.5.2)
* Microsoft.Testing.Extensions.TrxReport: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.5.2)

## <a name="3.7.1" />[3.7.1] - 2024-01-13

See full log [of v3.7.0...v3.7.1](https://github.com/microsoft/testfx/compare/v3.7.0...v3.7.1)

### Fixed

* Don't report MSTEST0001 when TestAdapter isn't referenced (#4481) by @Evangelink in [#4509](https://github.com/microsoft/testfx/pull/4509)
* Fix MSTEST0017 false positive when both actual/expected are constants (#4460) by @Evangelink in [#4510](https://github.com/microsoft/testfx/pull/4510)
* MSTEST0037 (proper assert analyzer): Don't report for user defined eq… by @Evangelink in [#4511](https://github.com/microsoft/testfx/pull/4511)
* Fix typo in analyzer message (#4452) by @Evangelink in [#4512](https://github.com/microsoft/testfx/pull/4512)
* method scope fix (#4415) by @Evangelink in [#4513](https://github.com/microsoft/testfx/pull/4513)
* Fix analyzer messages not localized (#4434) by @Evangelink in [#4514](https://github.com/microsoft/testfx/pull/4514)
* Fix "Could not load file or assembly 'Microsoft.Testing.Platform'" exception by @Evangelink in [#4537](https://github.com/microsoft/testfx/pull/4537)
* Don't report diagnostic for DeploymentItem on abstract class by @Youssef1313 in [#4539](https://github.com/microsoft/testfx/pull/4539)
* Fix DynamicData.GetData regression preventing it to work without adapter by @Youssef1313 in [#4626](https://github.com/microsoft/testfx/pull/4626)

### Artifacts

* MSTest: [3.7.1](https://www.nuget.org/packages/MSTest/3.7.1)
* MSTest.TestFramework: [3.7.1](https://www.nuget.org/packages/MSTest.TestFramework/3.7.1)
* MSTest.TestAdapter: [3.7.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.7.1)
* MSTest.Analyzers: [3.7.1](https://www.nuget.org/packages/MSTest.Analyzers/3.7.1)
* MSTest.Sdk: [3.7.1](https://www.nuget.org/packages/MSTest.Sdk/3.7.1)
* Microsoft.Testing.Extensions.CrashDump: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.5.1)
* Microsoft.Testing.Extensions.HangDump: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.5.1)
* Microsoft.Testing.Extensions.HotReload: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.5.1)
* Microsoft.Testing.Extensions.Retry: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.5.1)
* Microsoft.Testing.Extensions.TrxReport: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.5.1)

## <a name="3.7.0" />[3.7.0] - 2024-12-20

See full log [of v3.6.4...v3.7.0](https://github.com/microsoft/testfx/compare/v3.6.4...v3.7.0)

### Added

* MSTEST0029 code fix by @engyebrahim in [#3747](https://github.com/microsoft/testfx/pull/3747)
* Add codefix for MSTEST0025 by @engyebrahim in [#3756](https://github.com/microsoft/testfx/pull/3756)
* Add codefix for MSTEST0022 by @engyebrahim in [#3770](https://github.com/microsoft/testfx/pull/3770)
* Add codefix for MSTEST0020 by @engyebrahim in [#3798](https://github.com/microsoft/testfx/pull/3798)
* Add code fix for MSTEST0019 by @engyebrahim in [#3812](https://github.com/microsoft/testfx/pull/3812)
* Add support for testconfig.json entries in MSTest by @engyebrahim in [#3872](https://github.com/microsoft/testfx/pull/3872)
* Implement method lookup for dynamic data by @nohwnd in [#3892](https://github.com/microsoft/testfx/pull/3892)
* Add TestData property to the TestContext by @Evangelink in [#4015](https://github.com/microsoft/testfx/pull/4015)
* Add TestException property to the TestContext by @Evangelink in [#4018](https://github.com/microsoft/testfx/pull/4018)
* Add code fix for MSTEST0021 by @engyebrahim in [#3827](https://github.com/microsoft/testfx/pull/3827)
* Add TestDisplayName property to the TestContext by @Evangelink in [#4037](https://github.com/microsoft/testfx/pull/4037)
* Implement codefix for MSTEST0006 (AvoidExpectedException) by @Youssef1313 in [#4038](https://github.com/microsoft/testfx/pull/4038)
* Implement 'Use proper Assert methods' analyzer by @Youssef1313 in [#4052](https://github.com/microsoft/testfx/pull/4052)
* Support ValueTask-returning test methods for all target frameworks by @Youssef1313 in [#4059](https://github.com/microsoft/testfx/pull/4059)
* Support rsp in MTP by @Youssef1313 in [#4072](https://github.com/microsoft/testfx/pull/4072)
* Enable UseProperAssertMethodsAnalyzer by default by @Youssef1313 in [#4076](https://github.com/microsoft/testfx/pull/4076)
* Add property to SDK for Fakes feature by @Evangelink in [#4121](https://github.com/microsoft/testfx/pull/4121)
* Support VS/.NET CLI localization in MTP, and add our own env variable as well by @Youssef1313 in [#4122](https://github.com/microsoft/testfx/pull/4122)
* Implement `--config` for specifying testconfig.json file by @Youssef1313 in [#4124](https://github.com/microsoft/testfx/pull/4124)
* Add mac os on pr pipeline by @Evangelink in [#4155](https://github.com/microsoft/testfx/pull/4155)
* Implement codefix for MSTEST0037: Use proper 'Assert' methods by @Youssef1313 in [#4162](https://github.com/microsoft/testfx/pull/4162)
* Build targeting net9.0 by @Evangelink in [#4167](https://github.com/microsoft/testfx/pull/4167)
* Add a MSTest sample with a program.cs by @Evangelink in [#4201](https://github.com/microsoft/testfx/pull/4201)
* Obsolete public types that should not be public by @Evangelink in [#4208](https://github.com/microsoft/testfx/pull/4208)
* Allow to disable test expansion on implementations of ITestDataSource by @Evangelink in [#4269](https://github.com/microsoft/testfx/pull/4269)
* Display an error when '--maximum-failed-tests' is used with a framewo… by @Evangelink in [#4326](https://github.com/microsoft/testfx/pull/4326)
* Make MSTest.TestFramework depends upon MSTest.Analyzers (#4351) by @Evangelink in [#4361](https://github.com/microsoft/testfx/pull/4361)
* Add support for ValueTuple for all target frameworks (#4360) by @Evangelink in [#4364](https://github.com/microsoft/testfx/pull/4364)
* Support 'TestPropertyAttribute' on test classes by @Youssef1313 in [#4249](https://github.com/microsoft/testfx/pull/4249)
* Support '--maximum-failed-tests' to abort test run when failure threshold is reached by @Youssef1313 in [#4238](https://github.com/microsoft/testfx/pull/4238)

### Fixed

* Fix MSTEST0034 doesn't handle ClassCleanupExecutionAttribute by @engyebrahim in [#3741](https://github.com/microsoft/testfx/pull/3741)
* fix code format in readme by @SimonCropp in [#3750](https://github.com/microsoft/testfx/pull/3750)
* Fix running cleanup after first test method by @nohwnd in [#3766](https://github.com/microsoft/testfx/pull/3766)
* Fix timedout test does not fail test run (in ui) by @nohwnd in [#3772](https://github.com/microsoft/testfx/pull/3772)
* Fix typo by @engyebrahim in [#3797](https://github.com/microsoft/testfx/pull/3797)
* MSTEST0018: fix false positive with data member visibility by @Evangelink in [#3866](https://github.com/microsoft/testfx/pull/3866)
* Fix localization of test adapter messages by @nohwnd in [#3867](https://github.com/microsoft/testfx/pull/3867)
* Fix localization info to avoid translating workers and scope by @nohwnd in [#3869](https://github.com/microsoft/testfx/pull/3869)
* Fix resources included in MSTest.TestAdapter nupkg by @Evangelink in [#3874](https://github.com/microsoft/testfx/pull/3874)
* Fix MSTEST0036 is shown for cases where no shadowing happens by @engyebrahim in [#3881](https://github.com/microsoft/testfx/pull/3881)
* Fix MSTest hook to be always generated by @Evangelink in [#3889](https://github.com/microsoft/testfx/pull/3889)
* Fix CollectionAssert.AreEqual fails for list of strings using IEqualityComparer following by @engyebrahim in [#3886](https://github.com/microsoft/testfx/pull/3886)
* Fix CollectionAssert.AreEqual for collection of collections ignores even-items by @engyebrahim in [#3893](https://github.com/microsoft/testfx/pull/3893)
* Fix mstest0036 by @engyebrahim in [#3895](https://github.com/microsoft/testfx/pull/3895)
* Fix casing for event key value by @MarcoRossignoli in [#3915](https://github.com/microsoft/testfx/pull/3915)
* Fix concurrency issue with registering callback on TestRunCancellationToken by @Evangelink in [#3958](https://github.com/microsoft/testfx/pull/3958)
* Fix MSTEST0030 to correctly handle all methods by @Evangelink in [#3973](https://github.com/microsoft/testfx/pull/3973)
* Fix MSTEST0018 FP with IEnumerable<SomeType[]> by @Evangelink in [#3978](https://github.com/microsoft/testfx/pull/3978)
* Handle trivia properly in PreferTestCleanupOverDisposeFixer by @Youssef1313 in [#4000](https://github.com/microsoft/testfx/pull/4000)
* Only ship TestAdapter related resources by @nohwnd in [#4012](https://github.com/microsoft/testfx/pull/4012)
* Fix IsNonDerived implementation for attribute comparison by @Youssef1313 in [#4024](https://github.com/microsoft/testfx/pull/4024)
* Partially improve CollectionAssert message by @Youssef1313 in [#4027](https://github.com/microsoft/testfx/pull/4027)
* Respect custom ExpectedExceptionBase attribute implementations by @Youssef1313 in [#4045](https://github.com/microsoft/testfx/pull/4045)
* Consider readonly TestContext as valid by @Youssef1313 in [#4053](https://github.com/microsoft/testfx/pull/4053)
* Fix DataSourceAttribute not being discovered with TestDataSourceDiscoveryOption.DuringDiscovery by @Youssef1313 in [#4058](https://github.com/microsoft/testfx/pull/4058)
* Ensure `--minimum-expected-tests` description is localized by @Youssef1313 in [#4125](https://github.com/microsoft/testfx/pull/4125)
* Improve Regex to Reduce Matching Time by @thomhurst in [#4160](https://github.com/microsoft/testfx/pull/4160)
* Refactor WarnOnUnsupportedEntries by @Youssef1313 in [#4182](https://github.com/microsoft/testfx/pull/4182)
* Mark IgnoreAttribute as not inherited by @Youssef1313 in [#4183](https://github.com/microsoft/testfx/pull/4183)
* Small XML doc refreshing by @Youssef1313 in [#4184](https://github.com/microsoft/testfx/pull/4184)
* Fix local warning (and fix typo) by @Youssef1313 in [#4185](https://github.com/microsoft/testfx/pull/4185)
* Fix analyzers package to support VB.NET by @Evangelink in [#4224](https://github.com/microsoft/testfx/pull/4224)
* Preserve message and parameters in MSTEST0025 fixer by @Youssef1313 in [#4301](https://github.com/microsoft/testfx/pull/4301)
* Throw exception if ExpectedExceptionBaseAttribute is applied more than once by @Youssef1313 in [#4359](https://github.com/microsoft/testfx/pull/4359)
* Fix false positive for PreferTestCleanupOverDispose on non-test classes by @Youssef1313 in [#4380](https://github.com/microsoft/testfx/pull/4380)
* Simplify adapter props and targets by @Evangelink in [#4403](https://github.com/microsoft/testfx/pull/4403)
* Don't reference MTP in UWP by @Evangelink in [#4402](https://github.com/microsoft/testfx/pull/4402)
* Fix MSTestV2Files msbuild items by @Evangelink in [#4406](https://github.com/microsoft/testfx/pull/4406)

### Housekeeping

* Avoid nuspec when creating M.T.P.MSBuild package by @ViktorHofer in [#4004](https://github.com/microsoft/testfx/pull/4004)
* Move off validate arg from VSTest ObjectModel by @SimonCropp in [#4019](https://github.com/microsoft/testfx/pull/4019)
* [main] Bump System.Management from 8.0.0 to 9.0.0 by @dependabot in [#4136](https://github.com/microsoft/testfx/pull/4136)
* [main] Bump MicrosoftCodeAnalysisAnalyzersVersion from 3.11.0-beta1.24527.2 to 3.11.0-beta1.24574.2 by @dependabot in [#4137](https://github.com/microsoft/testfx/pull/4137)
* Bump version of playwright by @Evangelink in [#4140](https://github.com/microsoft/testfx/pull/4140)
* Update Fakes package version by @drognanar in [#4143](https://github.com/microsoft/testfx/pull/4143)
* Use Polyfill lock by @Evangelink in [#4153](https://github.com/microsoft/testfx/pull/4153)
* Further `System.Threading.Lock` usages by @thomhurst in [#4156](https://github.com/microsoft/testfx/pull/4156)
* Use VS version 17.12 by @Evangelink in [#4176](https://github.com/microsoft/testfx/pull/4176)
* Bump version in samples by @Evangelink in [#4232](https://github.com/microsoft/testfx/pull/4232)
* Sort UnsupportedRunConfigurationSettings by @Youssef1313 in [#4234](https://github.com/microsoft/testfx/pull/4234)
* Fix server mode in playground by @MarcoRossignoli in [#4243](https://github.com/microsoft/testfx/pull/4243)
* Cleanup FailedStates in TrxReportEngine by @Youssef1313 in [#4247](https://github.com/microsoft/testfx/pull/4247)
* [main] Bump MicrosoftCodeAnalysisAnalyzersVersion from 3.11.0-beta1.24574.2 to 3.11.0-beta1.24605.2 by @dependabot in [#4252](https://github.com/microsoft/testfx/pull/4252)
* Use `ValidationResult.ValidTask` instead of `Task.FromResult(ValidationResult.Valid())` by @Youssef1313 in [#4262](https://github.com/microsoft/testfx/pull/4262)
* Avoid Linq allocations from usage of Union by @Youssef1313 in [#4265](https://github.com/microsoft/testfx/pull/4265)
* Avoid repetitive string.Format call for every character of command-line options by @Youssef1313 in [#4264](https://github.com/microsoft/testfx/pull/4264)
* More efficient reflection by @Youssef1313 in [#4263](https://github.com/microsoft/testfx/pull/4263)
* [Performance] Avoid System.Action allocations for test context cancellation by @Youssef1313 in [#4272](https://github.com/microsoft/testfx/pull/4272)
* [Performance] Avoid TraitCollection.AddRange call with empty array by @Youssef1313 in [#4274](https://github.com/microsoft/testfx/pull/4274)
* [Performance] Don't parse the same runsettings for each class in the assembly by @Youssef1313 in [#4270](https://github.com/microsoft/testfx/pull/4270)
* Simplify Ignore handling in IsTestMethodRunnable by @Youssef1313 in [#4281](https://github.com/microsoft/testfx/pull/4281)
* Simplify AttributeComparer.IsDerived by @Youssef1313 in [#4280](https://github.com/microsoft/testfx/pull/4280)
* [Performance] Create dictionary with the right capacity by @Youssef1313 in [#4276](https://github.com/microsoft/testfx/pull/4276)
* [Performance] Avoid repetitive string allocations from TestRunDirectories by @Youssef1313 in [#4275](https://github.com/microsoft/testfx/pull/4275)
* cleanup SourceGeneratedFileOperations by @SimonCropp in [#4285](https://github.com/microsoft/testfx/pull/4285)
* remove some un-used parameters by @SimonCropp in [#4283](https://github.com/microsoft/testfx/pull/4283)
* remove redundant ascending by @SimonCropp in [#4287](https://github.com/microsoft/testfx/pull/4287)
* remove param values where same as default by @SimonCropp in [#4286](https://github.com/microsoft/testfx/pull/4286)
* [Performance] Ensure ReflectionOperations return `Attribute[]` when possible by @Youssef1313 in [#4271](https://github.com/microsoft/testfx/pull/4271)
* leverage out null pattern in IsValidDeploymentItem by @SimonCropp in [#4048](https://github.com/microsoft/testfx/pull/4048)
* Refactor GetTestFromMethod by @Youssef1313 in [#4279](https://github.com/microsoft/testfx/pull/4279)
* Avoid dictionary resizes when the size is approximately known by @Youssef1313 in [#4313](https://github.com/microsoft/testfx/pull/4313)
* Cleanup duplicate logic for timeout handling when creating assembly info by @Youssef1313 in [#4317](https://github.com/microsoft/testfx/pull/4317)
* Use `List<T>` rather than `Collection<T>` by @Youssef1313 in [#4315](https://github.com/microsoft/testfx/pull/4315)
* Cleanup MSTest.Sdk now that analyzers are deps of framework by @Evangelink in [#4407](https://github.com/microsoft/testfx/pull/4407)

### Artifacts

* MSTest: [3.7.0](https://www.nuget.org/packages/MSTest/3.7.0)
* MSTest.TestFramework: [3.7.0](https://www.nuget.org/packages/MSTest.TestFramework/3.7.0)
* MSTest.TestAdapter: [3.7.0](https://www.nuget.org/packages/MSTest.TestAdapter/3.7.0)
* MSTest.Analyzers: [3.7.0](https://www.nuget.org/packages/MSTest.Analyzers/3.7.0)
* MSTest.Sdk: [3.7.0](https://www.nuget.org/packages/MSTest.Sdk/3.7.0)
* Microsoft.Testing.Extensions.CrashDump: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.5.0)
* Microsoft.Testing.Extensions.HangDump: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.5.0)
* Microsoft.Testing.Extensions.HotReload: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.5.0)
* Microsoft.Testing.Extensions.Retry: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.5.0)
* Microsoft.Testing.Extensions.TrxReport: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.5.0)

## <a name="3.6.4" />[3.6.4] - 2024-12-03

See full log [of v3.6.3...v3.6.4](https://github.com/microsoft/testfx/compare/v3.6.3...v3.6.4)

### Fixed

* Bump MS CC to 17.13.0 by @Evangelink in [#4212](https://github.com/microsoft/testfx/pull/4212)
* Bump vulnerable deps by @Evangelink in [#4218](https://github.com/microsoft/testfx/pull/4218)

### Artifacts

* MSTest: [3.6.4](https://www.nuget.org/packages/MSTest/3.6.4)
* MSTest.TestFramework: [3.6.4](https://www.nuget.org/packages/MSTest.TestFramework/3.6.4)
* MSTest.TestAdapter: [3.6.4](https://www.nuget.org/packages/MSTest.TestAdapter/3.6.4)
* MSTest.Analyzers: [3.6.4](https://www.nuget.org/packages/MSTest.Analyzers/3.6.4)
* MSTest.Sdk: [3.6.4](https://www.nuget.org/packages/MSTest.Sdk/3.6.4)
* Microsoft.Testing.Extensions.CrashDump: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.4.3)
* Microsoft.Testing.Extensions.HangDump: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.4.3)
* Microsoft.Testing.Extensions.HotReload: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.4.3)
* Microsoft.Testing.Extensions.Retry: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.4.3)
* Microsoft.Testing.Extensions.TrxReport: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.4.3)

## <a name="3.6.3" />[3.6.3] - 2024-11-12

See full log [of v3.6.2...v3.6.3](https://github.com/microsoft/testfx/compare/v3.6.2...v3.6.3)

### Fixed

* Only ship TestAdapter related resources by @nohwnd in [#4013](https://github.com/microsoft/testfx/pull/4013)

### Artifacts

* MSTest: [3.6.3](https://www.nuget.org/packages/MSTest/3.6.3)
* MSTest.TestFramework: [3.6.3](https://www.nuget.org/packages/MSTest.TestFramework/3.6.3)
* MSTest.TestAdapter: [3.6.3](https://www.nuget.org/packages/MSTest.TestAdapter/3.6.3)
* MSTest.Analyzers: [3.6.3](https://www.nuget.org/packages/MSTest.Analyzers/3.6.3)
* MSTest.Sdk: [3.6.3](https://www.nuget.org/packages/MSTest.Sdk/3.6.3)
* Microsoft.Testing.Extensions.CrashDump: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.4.3)
* Microsoft.Testing.Extensions.HangDump: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.4.3)
* Microsoft.Testing.Extensions.HotReload: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.4.3)
* Microsoft.Testing.Extensions.Retry: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.4.3)
* Microsoft.Testing.Extensions.TrxReport: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.4.3)

## <a name="3.6.2" />[3.6.2] - 2024-10-31

See full log [of v3.6.1...v3.6.2](https://github.com/microsoft/testfx/compare/v3.6.1...v3.6.2)

### Fixed

* Fix localization of test adapter messages by @nohwnd in [#3949](https://github.com/microsoft/testfx/pull/3949)
* Fix call to EqtTrace by @nohwnd in [#3952](https://github.com/microsoft/testfx/pull/3952)
* Fix concurrency issue with registering callback on TestRunCancellationToken by @Evangelink in [#3958](https://github.com/microsoft/testfx/pull/3958)
* Fix MSTEST0030 to correctly handle all methods by @Evangelink in [#3974](https://github.com/microsoft/testfx/pull/3974)
* Fix displaying inner exceptions by @Evangelink in [#3965](https://github.com/microsoft/testfx/pull/3965)
* Fix MSTEST0018 FP with IEnumerable<SomeType[]> by @Evangelink in [#3978](https://github.com/microsoft/testfx/pull/3978)

### Artifacts

* MSTest: [3.6.2](https://www.nuget.org/packages/MSTest/3.6.2)
* MSTest.TestFramework: [3.6.2](https://www.nuget.org/packages/MSTest.TestFramework/3.6.2)
* MSTest.TestAdapter: [3.6.2](https://www.nuget.org/packages/MSTest.TestAdapter/3.6.2)
* MSTest.Analyzers: [3.6.2](https://www.nuget.org/packages/MSTest.Analyzers/3.6.2)
* MSTest.Sdk: [3.6.2](https://www.nuget.org/packages/MSTest.Sdk/3.6.2)
* Microsoft.Testing.Extensions.CrashDump: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.4.2)
* Microsoft.Testing.Extensions.HangDump: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.4.2)
* Microsoft.Testing.Extensions.HotReload: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.4.2)
* Microsoft.Testing.Extensions.Retry: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.4.2)
* Microsoft.Testing.Extensions.TrxReport: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.4.2)

## <a name="3.6.1" />[3.6.1] - 2024-10-03

See full log [of v3.6.0...v3.6.1](https://github.com/microsoft/testfx/compare/v3.6.0...v3.6.1)

### Fixed

* MSTEST0016: Fix typo in rule message and description by @Evangelink in [#3808](https://github.com/microsoft/testfx/pull/3808)
* MSTEST0018: fix false positive with data member visibility by @Evangelink in [#3866](https://github.com/microsoft/testfx/pull/3866)
* Fix MSTEST0036 is shown for cases where no shadowing happens by @engyebrahim [#3881](https://github.com/microsoft/testfx/pull/3881)
* Bump VSTest to v17.11.1 by @Evangelink
* Fix MSTest hook to be always generated by @Evangelink in [#3889](https://github.com/microsoft/testfx/pull/3889)
* Fix CollectionAssert.AreEqual fails for list of strings using IEqualityComparer following by @engyebrahim in [#3886](https://github.com/microsoft/testfx/pull/3886)
* Fix CollectionAssert.AreEqual for collection of collections ignores even-items by @engyebrahim in [#3893](https://github.com/microsoft/testfx/pull/3893)

### Artifacts

* MSTest: [3.6.1](https://www.nuget.org/packages/MSTest/3.6.1)
* MSTest.TestFramework: [3.6.1](https://www.nuget.org/packages/MSTest.TestFramework/3.6.1)
* MSTest.TestAdapter: [3.6.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.6.1)
* MSTest.Analyzers: [3.6.1](https://www.nuget.org/packages/MSTest.Analyzers/3.6.1)
* MSTest.Sdk: [3.6.1](https://www.nuget.org/packages/MSTest.Sdk/3.6.1)
* Microsoft.Testing.Extensions.CrashDump: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.4.1)
* Microsoft.Testing.Extensions.HangDump: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.4.1)
* Microsoft.Testing.Extensions.HotReload: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.4.1)
* Microsoft.Testing.Extensions.Retry: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.4.1)
* Microsoft.Testing.Extensions.TrxReport: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.4.1)

## <a name="3.6.0" />[3.6.0] - 2024-09-11

See full log [of v3.5.2...v3.6.0](https://github.com/microsoft/testfx/compare/v3.5.2...v3.6.0)

### Added

* Feat: Add code suppressor for CS8618 on TestContext property by @Evangelink in [#3271](https://github.com/microsoft/testfx/pull/3271)
* Feature: add support for injecting TestContext in ctor by @Evangelink in [#3267](https://github.com/microsoft/testfx/pull/3267)
* Feat: Add `[STATestClass]` by @Evangelink in [#3278](https://github.com/microsoft/testfx/pull/3278)
* Feat: Add [STATestMethod] by @Evangelink in [#3286](https://github.com/microsoft/testfx/pull/3286)
* Feat: add support for overloaded parameterized tests by @Evangelink in [#3298](https://github.com/microsoft/testfx/pull/3298)
* Improve display name for DynamicDataAttribute by @Evangelink in [#3293](https://github.com/microsoft/testfx/pull/3293)
* Feat: allow cooperative timeout by @Evangelink in [#3314](https://github.com/microsoft/testfx/pull/3314)
* MSTEST0010: report when class is abstract and inheritance is not set by @engyebrahim in [#3347](https://github.com/microsoft/testfx/pull/3347)
* MSTEST0011: report when class is abstract and inheritance is not specified by @engyebrahim in [#3352](https://github.com/microsoft/testfx/pull/3352)
* MSTEST0010: report if InheritanceBehavior.BeforeEachDerivedClass is set on a sealed class by @engyebrahim in [#3369](https://github.com/microsoft/testfx/pull/3369)
* MSTEST0011: report if InheritanceBehavior.BeforeEachDerivedClass is set on a sealed class by @engyebrahim in [#3370](https://github.com/microsoft/testfx/pull/3370)
* MSTEST0018: DynamicData usage should be valid by @Evangelink in [#3374](https://github.com/microsoft/testfx/pull/3374)
* Add analyzer for DeploymentItem by @engyebrahim in [#3387](https://github.com/microsoft/testfx/pull/3387)
* MSTEST0004: Add code fix by @engyebrahim in [#3482](https://github.com/microsoft/testfx/pull/3482)
* MSTEST0003: Add code fix  by @engyebrahim in [#3493](https://github.com/microsoft/testfx/pull/3493)
* Warn on invalid DisableParallelization configuration entry by @engyebrahim in [#3526](https://github.com/microsoft/testfx/pull/3526)
* MSTEST0007: Add code fix by @engyebrahim in [#3540](https://github.com/microsoft/testfx/pull/3540)
* MSTEST0002: Add code fix by @engyebrahim in [#3554](https://github.com/microsoft/testfx/pull/3554)
* MSTEST0005: Add code fix by @engyebrahim in [#3571](https://github.com/microsoft/testfx/pull/3571)
* MSTest.Sdk handles library mode by @Evangelink in [#3581](https://github.com/microsoft/testfx/pull/3581)
* MSTest.Sdk warn or error on invalid or untested properties by @Evangelink in [#3603](https://github.com/microsoft/testfx/pull/3603)
* MSTEST0036: Add analyzer for when a test member is shadowing another member by @engyebrahim in [#3589](https://github.com/microsoft/testfx/pull/3589)
* Allows to cancel at multiple points before test execution by @Evangelink in [#3723](https://github.com/microsoft/testfx/pull/3723)
* Add option to order tests by name by @Evangelink in [#3796](https://github.com/microsoft/testfx/pull/3796)

### Fixed

* Fix timeout message to reflect that 0 is not allowed by @Evangelink in [#3279](https://github.com/microsoft/testfx/pull/3279)
* Fix TestInitialize and TestCleanup analyzers to allow generic class by @Evangelink in [#3280](https://github.com/microsoft/testfx/pull/3280)
* Fix test case id filtering for server mode by @MarcoRossignoli in [#3284](https://github.com/microsoft/testfx/pull/3284)
* Fix collectionAssert.AreEqual fails for list of lists by @engyebrahim in [#3275](https://github.com/microsoft/testfx/pull/3275)
* MSTEST0034: Use CleanupBehavior.EndOfClass on ClassCleanupAttribute by @engyebrahim in [#3289](https://github.com/microsoft/testfx/pull/3289)
* Fix MSTEST0029 false positive on TestInitialize/TestCleanup by @engyebrahim in [#3318](https://github.com/microsoft/testfx/pull/3318)
* Fix passing null to DataRow when signature is object[] by @Evangelink in [#3331](https://github.com/microsoft/testfx/pull/3331)
* Fix spelling issues by @Evangelink in [#3330](https://github.com/microsoft/testfx/pull/3330)
* Fix: TestCleanup is always called in case of timeout by @Evangelink in [#3334](https://github.com/microsoft/testfx/pull/3334)
* Fix cooperative cancellation for TestInit/TestCleanup by @Evangelink in [#3333](https://github.com/microsoft/testfx/pull/3333)
* Fix message when step is canceled through TestContext by @Evangelink in [#3335](https://github.com/microsoft/testfx/pull/3335)
* Fix: Skip AssemblyInitialize/Cleanup when all tests are skipped by @Evangelink in [#3339](https://github.com/microsoft/testfx/pull/3339)
* Fix XmlDataConnection by @Evangelink in [#3346](https://github.com/microsoft/testfx/pull/3346)
* Fix class initialization/cleanup calls by @Evangelink in [#3362](https://github.com/microsoft/testfx/pull/3362)
* Fix Assert.VerifyThrows to use standard message pattern by @Evangelink in [#3363](https://github.com/microsoft/testfx/pull/3363)
* Refactor TestMethod DisplayName by @Evangelink in [#3365](https://github.com/microsoft/testfx/pull/3365)
* Fix display name for parameterized tests by @Evangelink in [#3366](https://github.com/microsoft/testfx/pull/3366)
* Fix settings parsing ignore invalid values by @engyebrahim in [#3338](https://github.com/microsoft/testfx/pull/3338)
* use GetExceptionMessage instead of ex.Message in TestDataSource by @SimonCropp in [#3415](https://github.com/microsoft/testfx/pull/3415)
* Fix MSTEST0036 to report only on ordinary methods by @Evangelink in [#3711](https://github.com/microsoft/testfx/pull/3711)
* fix: TRLPlusCCancellationTokenSource doesn't cancel current TestRun by @engyebrahim in [#3672](https://github.com/microsoft/testfx/pull/3672)
* Fix running cleanup after first test method  by @nohwnd in [#3764](https://github.com/microsoft/testfx/pull/3764)

### Housekeeping

* Perf: avoid creation of tasks by @Evangelink in [#3282](https://github.com/microsoft/testfx/pull/3282)
* For fixtures in STA thread, use TCS instead of Task.Run by @Evangelink in [#3308](https://github.com/microsoft/testfx/pull/3308)
* Fix typo in initialized by @nohwnd in [#3319](https://github.com/microsoft/testfx/pull/3319)
* Highlight C# code in analyzer tests by @Evangelink in [#3327](https://github.com/microsoft/testfx/pull/3327)
* MSTest.Sdk use Playwright 1.45.1 by @Evangelink in [#3380](https://github.com/microsoft/testfx/pull/3380)
* MSTest.Sdk use aspire 8.1.0 by @Evangelink in [#3379](https://github.com/microsoft/testfx/pull/3379)
* Update description for (init/cleanup) analyzers by @engyebrahim in [#3391](https://github.com/microsoft/testfx/pull/3391)
* use SupportedOSPlatform from polyfill by @SimonCropp in [#3409](https://github.com/microsoft/testfx/pull/3409)
* use Guard from Polyfill  by @SimonCropp in [#3508](https://github.com/microsoft/testfx/pull/3508)
* Save all code files with UTF8BOM by @nohwnd in [#3536](https://github.com/microsoft/testfx/pull/3536)
* Save all project files with UTF8 (NOBOM) by @nohwnd in [#3539](https://github.com/microsoft/testfx/pull/3539)
* Reduce verbosity of internal test framework by @Evangelink in [#3537](https://github.com/microsoft/testfx/pull/3537)

### Artifacts

* MSTest: [3.6.0](https://www.nuget.org/packages/MSTest/3.6.0)
* MSTest.TestFramework: [3.6.0](https://www.nuget.org/packages/MSTest.TestFramework/3.6.0)
* MSTest.TestAdapter: [3.6.0](https://www.nuget.org/packages/MSTest.TestAdapter/3.6.0)
* MSTest.Analyzers: [3.6.0](https://www.nuget.org/packages/MSTest.Analyzers/3.6.0)
* MSTest.Sdk: [3.6.0](https://www.nuget.org/packages/MSTest.Sdk/3.6.0)
* Microsoft.Testing.Extensions.CrashDump: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.4.0)
* Microsoft.Testing.Extensions.HangDump: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.4.0)
* Microsoft.Testing.Extensions.HotReload: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.4.0)
* Microsoft.Testing.Extensions.Retry: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.4.0)
* Microsoft.Testing.Extensions.TrxReport: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.4.0)

## <a name="3.5.2" />[3.5.2] - 2024-08-13

See full log [of v3.5.1...v3.5.2](https://github.com/microsoft/testfx/compare/v3.5.1...v3.5.2)

### Artifacts

* MSTest: [3.5.2](https://www.nuget.org/packages/MSTest/3.5.2)
* MSTest.TestFramework: [3.5.2](https://www.nuget.org/packages/MSTest.TestFramework/3.5.2)
* MSTest.TestAdapter: [3.5.2](https://www.nuget.org/packages/MSTest.TestAdapter/3.5.2)
* MSTest.Analyzers: [3.5.2](https://www.nuget.org/packages/MSTest.Analyzers/3.5.2)
* MSTest.Sdk: [3.5.2](https://www.nuget.org/packages/MSTest.Sdk/3.5.2)
* Microsoft.Testing.Extensions.CrashDump: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.3.2)
* Microsoft.Testing.Extensions.HangDump: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.3.2)
* Microsoft.Testing.Extensions.HotReload: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.3.2)
* Microsoft.Testing.Extensions.Retry: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.3.2)
* Microsoft.Testing.Extensions.TrxReport: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.3.2)

## <a name="3.5.1" />[3.5.1] - 2024-08-05

See full log [of v3.5.0...v3.5.1](https://github.com/microsoft/testfx/compare/v3.5.0...v3.5.1)

### Fixed

* Fix XmlDataConnection by @Evangelink in [#3346](https://github.com/microsoft/testfx/pull/3346)
* Fix timeout message to reflect that 0 is not allowed by @Evangelink in [#3279](https://github.com/microsoft/testfx/pull/3279)
* Fix Fix TestInitialize and TestCleanup analyzers to allow generic classes by @Evangelink in [#3280](https://github.com/microsoft/testfx/pull/3280)

### Artifacts

* MSTest: [3.5.1](https://www.nuget.org/packages/MSTest/3.5.1)
* MSTest.TestFramework: [3.5.1](https://www.nuget.org/packages/MSTest.TestFramework/3.5.1)
* MSTest.TestAdapter: [3.5.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.5.1)
* MSTest.Analyzers: [3.5.1](https://www.nuget.org/packages/MSTest.Analyzers/3.5.1)
* MSTest.Sdk: [3.5.1](https://www.nuget.org/packages/MSTest.Sdk/3.5.1)
* Microsoft.Testing.Extensions.CrashDump: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.3.2)
* Microsoft.Testing.Extensions.HangDump: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.3.2)
* Microsoft.Testing.Extensions.HotReload: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.3.2)
* Microsoft.Testing.Extensions.Retry: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.3.2)
* Microsoft.Testing.Extensions.TrxReport: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.3.2)

## <a name="3.5.0" />[3.5.0] - 2024-07-15

See full log [of v3.4.3...v3.5.0](https://github.com/microsoft/testfx/compare/v3.4.3...v3.5.0)

### Added

* Add overloads to `CollectionAssert.AreEquivalent`/`AreNotEquivalent` with `IEqualityComparer<T>` by @engyebrahim in [#3130](https://github.com/microsoft/testfx/pull/3130)
* Add code fix for MSTEST0017 by @engyebrahim in [#3091](https://github.com/microsoft/testfx/pull/3091)
* Add SDK samples from rel/3.4 by @nohwnd in [#3074](https://github.com/microsoft/testfx/pull/3074)
* Add suppressors for VSTHRD200 by @Evangelink in [#2926](https://github.com/microsoft/testfx/pull/2926)
* Add code fix for TestInitializeShouldBeValidAnalyzer by @Evangelink in [#2890](https://github.com/microsoft/testfx/pull/2890)
* Add code fix for ClassCleanupShouldBeValidAnalyzer by @Evangelink in [#2883](https://github.com/microsoft/testfx/pull/2883)
* Add code fix for AssemblyInitializeShouldBeValidAnalyzer by @Evangelink in [#2882](https://github.com/microsoft/testfx/pull/2882)
* Add code fix for ClassInitializeShouldBeValidAnalyzer by @Evangelink in [#2884](https://github.com/microsoft/testfx/pull/2884)
* Add code fixes for AssemblyCleanupShouldBeValidAnalyzer by @Evangelink in [#2866](https://github.com/microsoft/testfx/pull/2866)
* Add sample of MSTest runner for WinUI by @Evangelink in [#2834](https://github.com/microsoft/testfx/pull/2834)
* MSTEST0032: Always pass assertions by @engyebrahim in [#3238](https://github.com/microsoft/testfx/pull/3238)
* MSTEST0025: add support for Assert.IsNull by @engyebrahim in [#3233](https://github.com/microsoft/testfx/pull/3233)
* Update fixture analyzers to report on missing [TestClass] by @Evangelink in [#3252](https://github.com/microsoft/testfx/pull/3252)
* Customize MSTest runner banner by @Evangelink in [#3235](https://github.com/microsoft/testfx/pull/3235)
* Analyzer: Ensure to use Microsoft.VisualStudio.TestTools.UnitTesting.DescriptionAttribute and not System.ComponentModel.DescriptionAttribute by @engyebrahim in [#3202](https://github.com/microsoft/testfx/pull/3202)
* MSTEST0030: Type containing [TestMethod] must be a [TestClass] by @engyebrahim in [#3199](https://github.com/microsoft/testfx/pull/3199)
* leverage DoesNotReturnIfAttribute for better assertion by @SimonCropp in [#3168](https://github.com/microsoft/testfx/pull/3168)
* Assertions: add support for [StringSyntax(CompositeFormat)] by @Evangelink in [#3185](https://github.com/microsoft/testfx/pull/3185)
* Display fixture (Assembly/Class Initialize/Cleanup) methods as "test" entries by @fhnaseer in [#2904](https://github.com/microsoft/testfx/pull/2904)
* Improve display name for string and char by @MichelZ in [#3082](https://github.com/microsoft/testfx/pull/3082)
* Improve display name when DataRow contains arrays by @MichelZ in [#3053](https://github.com/microsoft/testfx/pull/3053)
* TestCaseFilter with custom properties by @engyebrahim in [#3015](https://github.com/microsoft/testfx/pull/3015)
* MSTEST0029: Public methods should be test methods by @engyebrahim in [#3065](https://github.com/microsoft/testfx/pull/3065)
* Avoid conditionals inside assertions analyzer by @fhnaseer in [#2848](https://github.com/microsoft/testfx/pull/2848)
* Localize console service by @nohwnd in [#2900](https://github.com/microsoft/testfx/pull/2900)
* Code fix for TestCleanupShouldBeValidAnalyzer by @Evangelink in [#2887](https://github.com/microsoft/testfx/pull/2887)
* Run and fail tests when ITestDataSource.GetData returns empty IEnumerable by @fhnaseer in [#2865](https://github.com/microsoft/testfx/pull/2865)
* Include timeout duration in timeout message by @engyebrahim in [#2877](https://github.com/microsoft/testfx/pull/2877)
* Flow execution context across fixture methods when using timeout by @Evangelink in [#2843](https://github.com/microsoft/testfx/pull/2843)
* MSTest runner: allow overriding TestRunParameters by @Evangelink in [#3106](https://github.com/microsoft/testfx/pull/3106)

### Housekeeping

* Fix some IDEXXX warnings by @Evangelink in [#2844](https://github.com/microsoft/testfx/pull/2844)
* fix install-windows-sdk path by @SimonCropp in [#2930](https://github.com/microsoft/testfx/pull/2930)
* Fix release years in changelog by @Evangelink in [#3001](https://github.com/microsoft/testfx/pull/3001)
* Fix some diagnostics happening only in VS by @Evangelink in [#3016](https://github.com/microsoft/testfx/pull/3016)
* Add acceptance tests for info with all extensions by @Evangelink in [#3119](https://github.com/microsoft/testfx/pull/3119)
* Refactor STA pool code by @MarcoRossignoli in [#3231](https://github.com/microsoft/testfx/pull/3231)
* Make IProcess disposable by @Evangekunj in [#3120](https://github.com/microsoft/testfx/pull/3120)
* Use GetTypes() instead of DefinedTypes by @SimonCropp in [#3112](https://github.com/microsoft/testfx/pull/3112)
* Use ConcurrentDictionary for attribute cache, and avoid func by @nohwnd in [#3062](https://github.com/microsoft/testfx/pull/3062)
* Lower reflection overhead by @nohwnd in [#2839](https://github.com/microsoft/testfx/pull/2839)
* avoid array alloc in CommandLineParseResult by using IReadOnlyList by @SimonCropp in [#3027](https://github.com/microsoft/testfx/pull/3027)
* remove set for toolname on CommandLineParseResult by @SimonCropp in [#3028](https://github.com/microsoft/testfx/pull/3028)
* remove redundant array alloc in CommandLineOptionsProviderCache by @SimonCropp in [#3026](https://github.com/microsoft/testfx/pull/3026)
* use some StringSyntax Xml by @SimonCropp in [#2974](https://github.com/microsoft/testfx/pull/2974)
* Use polyfill package by @Evangelink in [#3014](https://github.com/microsoft/testfx/pull/3014)
* Use concurrent dictionary for attribute cache by @nohwnd in [#3061](https://github.com/microsoft/testfx/pull/3061)
* MSTest.Sdk: do not use IsImplictlyDefined by @Evangelink in [#2880](https://github.com/microsoft/testfx/pull/2880)

### Fixed

* Fix ResultFiles placement in TRX report by @nohwnd in [#3264](https://github.com/microsoft/testfx/pull/3264)
* Use short date for platform build date on banner by @Evangelink in [#3249](https://github.com/microsoft/testfx/pull/3249)
* Skipped tests count as not run by @Evangelink in [#3243](https://github.com/microsoft/testfx/pull/3243)
* Fix running parallelized tests in STA thread by @eengyebrahim in [#3213](https://github.com/microsoft/testfx/pull/3213)
* Fix `Assert.AreEqual` using null dynamic by @Evangelink in [#3181](https://github.com/microsoft/testfx/pull/3181)
* Fix test run footer color to be red when not successful by @Evangelink in [#3180](https://github.com/microsoft/testfx/pull/3180)
* Fix --info and --help when tools are registered by @Evangelink in [#3123](https://github.com/microsoft/testfx/pull/3123)
* Fix --info when tools are present by @Evangelink in [#3118](https://github.com/microsoft/testfx/pull/3118)
* Fix MSTEST0029 by @engyebrahim in [#3090](https://github.com/microsoft/testfx/pull/3090)
* Fix assembly resolution with DeploymentItem (#3034) by @XXX in [#3036](https://github.com/microsoft/testfx/pull/3036)
* Fix assembly resolution error by @XXX in [#2948](https://github.com/microsoft/testfx/pull/2948)
* Fix property name for enabling aspire in MSTest.Sdk by @XXX in [#2888](https://github.com/microsoft/testfx/pull/2888)
* Fix MSTEST0014 FP with arrays by @XXX in [#2857](https://github.com/microsoft/testfx/pull/2857)
* Workaround the UWP release mode issue with DataRow data by @XXX in [#3240](https://github.com/microsoft/testfx/pull/3240)
* Handle InvalidOperationException when accessing process ID by @XXX in [#3250](https://github.com/microsoft/testfx/pull/3250)
* MSTEST0004: Report only on non-abstract, non-static, classes by @XXX in [#3230](https://github.com/microsoft/testfx/pull/3230)
* Downgrade some log levels from info to debug by @Evangelink in [#3206](https://github.com/microsoft/testfx/pull/3206)
* Retrieve PID inside try/catch by @Evangelink in [#3193](https://github.com/microsoft/testfx/pull/3193)
* Shorten pipe names by @Evangelink in [#3183](https://github.com/microsoft/testfx/pull/3183)
* dispose of IProcess by @SimonCropp in [#3141](https://github.com/microsoft/testfx/pull/3141)
* ClassCleanup are not executed if testclass is ignored by @Evangelink in [#3142](https://github.com/microsoft/testfx/pull/3142)
* Ensure ValueTask test methods are awaited by @Evangelink in [#3137](https://github.com/microsoft/testfx/pull/3137)
* Print exceptions occurring during Task.WaitAll by @Evangelink in [#3128](https://github.com/microsoft/testfx/pull/3128)
* Discriminate MissingMethodException from hot reload by @Evangelink in [#3098](https://github.com/microsoft/testfx/pull/3098)
* Check that Reflect Helper caches inherited and non-inherited attributes separately by @nohwnd in [#3117](https://github.com/microsoft/testfx/pull/3117)
* Fixes displaying arity for many (N instead of int.Max) by @engyebrahim in [#3115](https://github.com/microsoft/testfx/pull/3115)

### New Contributors

* @Mertsch made their first contribution in [#3045](https://github.com/microsoft/testfx/pull/3045)
* @MichelZ made their first contribution in [#3053](https://github.com/microsoft/testfx/pull/3053)

### Artifacts

* MSTest: [3.5.0](https://www.nuget.org/packages/MSTest/3.5.0)
* MSTest.TestFramework: [3.5.0](https://www.nuget.org/packages/MSTest.TestFramework/3.5.0)
* MSTest.TestAdapter: [3.5.0](https://www.nuget.org/packages/MSTest.TestAdapter/3.5.0)
* MSTest.Analyzers: [3.5.0](https://www.nuget.org/packages/MSTest.Analyzers/3.5.0)
* MSTest.Sdk: [3.5.0](https://www.nuget.org/packages/MSTest.Sdk/3.5.0)
* Microsoft.Testing.Extensions.CrashDump: [1.3.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.3.1)
* Microsoft.Testing.Extensions.HangDump: [1.3.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.3.1)
* Microsoft.Testing.Extensions.HotReload: [1.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.3.0)
* Microsoft.Testing.Extensions.Retry: [1.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.3.0)
* Microsoft.Testing.Extensions.TrxReport: [1.3.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.3.1)

## <a name="3.4.3" />[3.4.3] - 2024-05-30

See full log [of v3.4.2...v3.4.3](https://github.com/microsoft/testfx/compare/v3.4.2...v3.4.3)

### Fixed

* Revert version of Code Coverage to 17.10.4 by @Evangelink in [#3048](https://github.com/microsoft/testfx/pull/3048)

### Artifacts

* MSTest: [3.4.3](https://www.nuget.org/packages/MSTest/3.4.3)
* MSTest.TestFramework: [3.4.3](https://www.nuget.org/packages/MSTest.TestFramework/3.4.3)
* MSTest.TestAdapter: [3.4.3](https://www.nuget.org/packages/MSTest.TestAdapter/3.4.3)
* MSTest.Analyzers: [3.4.3](https://www.nuget.org/packages/MSTest.Analyzers/3.4.3)
* MSTest.Sdk: [3.4.3](https://www.nuget.org/packages/MSTest.Sdk/3.4.3)
* Microsoft.Testing.Extensions.CrashDump: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.2.1)
* Microsoft.Testing.Extensions.HangDump: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.2.1)
* Microsoft.Testing.Extensions.HotReload: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.2.1)
* Microsoft.Testing.Extensions.Retry: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.2.1)
* Microsoft.Testing.Extensions.TrxReport: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.2.1)

## <a name="3.4.2" />[3.4.2] - 2024-05-30

See full log [of v3.4.1...v3.4.2](https://github.com/microsoft/testfx/compare/v3.4.1...v3.4.2)

### Fixed

* Use latest released version for Playwright and Aspire by @Evangelink in [#3024](https://github.com/microsoft/testfx/pull/3024)
* Fix project samples for 3.4 by @Evangelink in [#3032](https://github.com/microsoft/testfx/pull/3032)
* Fix assembly resolution with DeploymentItem by @Evangelink in [#3034](https://github.com/microsoft/testfx/pull/3034)

### Artifacts

* MSTest: [3.4.2](https://www.nuget.org/packages/MSTest/3.4.2)
* MSTest.TestFramework: [3.4.2](https://www.nuget.org/packages/MSTest.TestFramework/3.4.2)
* MSTest.TestAdapter: [3.4.2](https://www.nuget.org/packages/MSTest.TestAdapter/3.4.2)
* MSTest.Analyzers: [3.4.2](https://www.nuget.org/packages/MSTest.Analyzers/3.4.2)
* MSTest.Sdk: [3.4.2](https://www.nuget.org/packages/MSTest.Sdk/3.4.2)
* Microsoft.Testing.Extensions.CrashDump: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.2.1)
* Microsoft.Testing.Extensions.HangDump: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.2.1)
* Microsoft.Testing.Extensions.HotReload: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.2.1)
* Microsoft.Testing.Extensions.Retry: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.2.1)
* Microsoft.Testing.Extensions.TrxReport: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.2.1)

## <a name="3.4.1" />[3.4.1] - 2024-05-27

See full log [of v3.4.0...v3.4.1](https://github.com/microsoft/testfx/compare/v3.4.0...v3.4.1)

### Fixed

* Fix assembly resolution error by @Evangelink in [#2948](https://github.com/microsoft/testfx/pull/2948)

### Artifacts

* MSTest: [3.4.1](https://www.nuget.org/packages/MSTest/3.4.1)
* MSTest.TestFramework: [3.4.1](https://www.nuget.org/packages/MSTest.TestFramework/3.4.1)
* MSTest.TestAdapter: [3.4.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.4.1)
* MSTest.Analyzers: [3.4.1](https://www.nuget.org/packages/MSTest.Analyzers/3.4.1)
* MSTest.Sdk: [3.4.1](https://www.nuget.org/packages/MSTest.Sdk/3.4.1)
* Microsoft.Testing.Extensions.CrashDump: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.2.1)
* Microsoft.Testing.Extensions.HangDump: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.2.1)
* Microsoft.Testing.Extensions.HotReload: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.2.1)
* Microsoft.Testing.Extensions.Retry: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.2.1)
* Microsoft.Testing.Extensions.TrxReport: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.2.1)

## <a name="3.4.0" />[3.4.0] - 2024-05-23

See full log [of v3.3.1...v3.4.0](https://github.com/microsoft/testfx/compare/v3.3.1...v3.4.0)

### Added

* MSTEST0017: Assertion arguments should be passed in the correct order by @Evangelink in [#2556](https://github.com/microsoft/testfx/pull/2556)
* Support "Central Package Management" with the MSTest.Sdk by @MarcoRossignoli in [#2581](https://github.com/microsoft/testfx/pull/2581)
* MSTEST0019: Prefer TestInitialize over ctor by @Evangelink in [#2580](https://github.com/microsoft/testfx/pull/2580)
* MSTEST0020: Prefer ctors over TestInitialize methods by @Evangelink in [#2582](https://github.com/microsoft/testfx/pull/2582)
* MSTEST0021: Prefer Dispose over TestCleanup methods by @Evangelink in [#2585](https://github.com/microsoft/testfx/pull/2585)
* MSTEST0022: Prefer 'TestCleanup' methods over Dispose by @Evangelink in [#2586](https://github.com/microsoft/testfx/pull/2586)
* MSTEST0023: Do not negate boolean assertions by @Evangelink in [#2594](https://github.com/microsoft/testfx/pull/2594)
* MSTEST0024: Do not store TestContext in static members by @Evangelink in [#2597](https://github.com/microsoft/testfx/pull/2597)
* Use System.Text.Json instead of Jsonite y @mariam-abdulla in [#2564](https://github.com/microsoft/testfx/pull/2564)
* Update MSTest.Sdk to handle playwright by @Evangelink in [#2598](https://github.com/microsoft/testfx/pull/2598)
* Add support for runner in WinUI mode by @Evangelink in [#2617](https://github.com/microsoft/testfx/pull/2617)
* Init and cleanup timeout by @engyebrahim in [#2570](https://github.com/microsoft/testfx/pull/2570)
* Add project samples for MSTest.Sdk by @Evangelink in [#2675](https://github.com/microsoft/testfx/pull/2675)
* Cache CommandLineOption from the providers by @MarcoRossignoli in [#2680](https://github.com/microsoft/testfx/pull/2680)
* Simplify Microsoft.Testing.Platform banner by @Evangelink in [#2686](https://github.com/microsoft/testfx/pull/2686)
* Add support for STA thread by @Evangelink in [#2682](https://github.com/microsoft/testfx/pull/2682)
* Improve error message when dynamic data source layout is invalid by @Evangelink in [#2690](https://github.com/microsoft/testfx/pull/2690)
* Add global using feature in MSTest.Sdk by @Varorbc in [#2701](https://github.com/microsoft/testfx/pull/2701)
* Added AssertInstanceOf overloads with out parameter by @Mrxx99 in [#2717](https://github.com/microsoft/testfx/pull/2717)
* Improve error message for mismatched data driven test by @Evangelink in [#2691](https://github.com/microsoft/testfx/pull/2691)
* SDK: add playwright default using by @Evangelink in [#2730](https://github.com/microsoft/testfx/pull/2730)
* SDK: add global usings to VSTest targets by @Evangelink in [#2731](https://github.com/microsoft/testfx/pull/2731)
* MSTest.Sdk: add support for Aspire by @Evangelink in [#2758](https://github.com/microsoft/testfx/pull/2758)
* Ensure that fixtures also support sta threading by @Evangelink in [#2769](https://github.com/microsoft/testfx/pull/2769)
* Add option to consider empty data of DynamicData as inconclusive by @engyebrahim in [#2771](https://github.com/microsoft/testfx/pull/2771)
* Add PreferAssertFailOverAlwaysFalseConditionsAnalyzer by @Youssef1313 in [#2799](https://github.com/microsoft/testfx/pull/2799)

### Fixed

* Get real exception in case of error in AssemblyInitialize by @nohwnd in [#2571](https://github.com/microsoft/testfx/pull/2571)
* Fix MSTEST0014 to handle optional parameters by @Evangelink in [#2574](https://github.com/microsoft/testfx/pull/2574)
* Get real exception for AssemblyCleanup/ClassInitialize/ClassCleanup by @Evangelink in [#2576](https://github.com/microsoft/testfx/pull/2576)
* Fix MSTEST0014 problems with arrays by @Evangelink in [#2607](https://github.com/microsoft/testfx/pull/2607)
* Fix MSTest version under testing platform by @Evangelink in [#2629](https://github.com/microsoft/testfx/pull/2629)
* Fix MSTEST0005 to report only inside test classes by @Evangelink in [#2641](https://github.com/microsoft/testfx/pull/2641)
* Fix TestHostControllersTestHost startup by @MarcoRossignoli in [#2659](https://github.com/microsoft/testfx/pull/2659)
* Fix ITestHostEnvironmentVariableProvider tests by @MarcoRossignoli in [#2660](https://github.com/microsoft/testfx/pull/2660)
* Simplify added logic for AssemblyResolution in netcore by @Evangelink in [#2654](https://github.com/microsoft/testfx/pull/2654)
* add Tests for --list-tests does not work with --filter by @engyebrahim in [#2699](https://github.com/microsoft/testfx/pull/2699)
* Fix false positive in TestClassShouldHaveTestMethodAnalyzer (MSTEST0016) for derived class by @engyebrahim in [#2715](https://github.com/microsoft/testfx/pull/2715)
* Fix ThreadOperations to handle TaskCanceledException by @Evangelink in [#2722](https://github.com/microsoft/testfx/pull/2722)
* Update PackageReferences to be properly defined by @dansiegel in [#2727](https://github.com/microsoft/testfx/pull/2727)
* Tests for --info shows incorrect version for MSTest by @engyebrahim in [#2745](https://github.com/microsoft/testfx/pull/2745)
* Fix typo by @thomhurst in [#2749](https://github.com/microsoft/testfx/pull/2749)
* Fix localappdata folder for Linux and Mac by @Evangelink in [#2765](https://github.com/microsoft/testfx/pull/2765)
* Fix deserializers for DiscoveryRequestArgs and RunRequestArgs by @mariam-abdulla in [#2768](https://github.com/microsoft/testfx/pull/2768)
* Don't start thread/task when not using timeout for fixture methods by @Evangelink in [#2825](https://github.com/microsoft/testfx/pull/2825)
* Fix parameters/arguments check for data driven tests by @nohwnd in [#2829](https://github.com/microsoft/testfx/pull/2829)
* Cleaning command line validations and adding unit tests by @fhnaseer in [#2847](https://github.com/microsoft/testfx/pull/2847)
* Fix MSTEST0014 FP with arrays by @Evangelink in [#2857](https://github.com/microsoft/testfx/pull/2857)
* Flow execution context across fixture methods when using timeout by @Evangelink [#2843](https://github.com/microsoft/testfx/pull/2843)

### Housekeeping

* Use dotnet-public instead of nuget feed for samples by @Evangelink in [#2623](https://github.com/microsoft/testfx/pull/2623)
* Update NativeAOT runner example by @nohwnd in [#2634](https://github.com/microsoft/testfx/pull/2634)
* Use Platform.MSBuild to setup nativeAot example by @nohwnd in [#2645](https://github.com/microsoft/testfx/pull/2645)
* Remove IsPackable from the DemoMSTestSdk by @Varorbc in [#2696](https://github.com/microsoft/testfx/pull/2696)
* allow rollForward of sdk to latestFeature by @SimonCropp in [#2714](https://github.com/microsoft/testfx/pull/2714)
* Onboard Central Package Management by @Evangelink in [#2728](https://github.com/microsoft/testfx/pull/2728)
* Add dependabot by @Evangelink in [#2737](https://github.com/microsoft/testfx/pull/2737)
* perf: reduce allocations and calls to ToArray by @Evangelink in [#2747](https://github.com/microsoft/testfx/pull/2747)
* Add test for resource recursion problem by @nohwnd in [#2778](https://github.com/microsoft/testfx/pull/2778)
* Opt-out from CPM in samples by @Evangelink in [#2805](https://github.com/microsoft/testfx/pull/2805)

### New Contributors

* @mariam-abdulla made their first contribution in [#2564](https://github.com/microsoft/testfx/pull/2564)
* @Varorbc made their first contribution in [#2696](https://github.com/microsoft/testfx/pull/2696)
* @skanda890 made their first contribution in [#2706](https://github.com/microsoft/testfx/pull/2706)
* @SimonCropp made their first contribution in [#2714](https://github.com/microsoft/testfx/pull/2714)
* @Mrxx99 made their first contribution in [#2717](https://github.com/microsoft/testfx/pull/2717)
* @dansiegel made their first contribution in [#2727](https://github.com/microsoft/testfx/pull/2727)
* @thomhurst made their first contribution in [#2749](https://github.com/microsoft/testfx/pull/2749)
* @Youssef1313 made their first contribution in [#2799](https://github.com/microsoft/testfx/pull/2799)

### Artifacts

* MSTest: [3.4.0](https://www.nuget.org/packages/MSTest/3.4.0)
* MSTest.TestFramework: [3.4.0](https://www.nuget.org/packages/MSTest.TestFramework/3.4.0)
* MSTest.TestAdapter: [3.4.0](https://www.nuget.org/packages/MSTest.TestAdapter/3.4.0)
* MSTest.Analyzers: [3.4.0](https://www.nuget.org/packages/MSTest.Analyzers/3.4.0)
* MSTest.Sdk: [3.4.0](https://www.nuget.org/packages/MSTest.Sdk/3.4.0)
* Microsoft.Testing.Extensions.CrashDump: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.2.1)
* Microsoft.Testing.Extensions.HangDump: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.2.1)
* Microsoft.Testing.Extensions.HotReload: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.2.1)
* Microsoft.Testing.Extensions.Retry: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.2.1)
* Microsoft.Testing.Extensions.TrxReport: [1.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.2.1)

## <a name="3.3.1" />[3.3.1] - 2024-04-04

See full log [of v3.3.0...v3.3.1](https://github.com/microsoft/testfx/compare/v3.3.0...v3.3.1)

### Fixed

* Fix `MSTest.SDK` deps by @MarcoRossignoli in [#2650](https://github.com/microsoft/testfx/pull/2650)

### Artifacts

* MSTest: [3.3.1](https://www.nuget.org/packages/MSTest/3.3.1)
* MSTest.TestFramework: [3.3.1](https://www.nuget.org/packages/MSTest.TestFramework/3.3.1)
* MSTest.TestAdapter: [3.3.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.3.1)
* MSTest.Analyzers: [3.3.1](https://www.nuget.org/packages/MSTest.Analyzers/3.3.1)
* MSTest.Sdk: [3.3.1](https://www.nuget.org/packages/MSTest.Sdk/3.3.1)
* Microsoft.Testing.Extensions.CrashDump: [1.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.1.0)
* Microsoft.Testing.Extensions.HangDump: [1.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.1.0)
* Microsoft.Testing.Extensions.HotReload: [1.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.1.0)
* Microsoft.Testing.Extensions.Retry: [1.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.1.0)
* Microsoft.Testing.Extensions.TrxReport: [1.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.1.0)

## <a name="3.3.0" />[3.3.0] - 2024-04-03

See full log [of v3.2.2...v3.3.0](https://github.com/microsoft/testfx/compare/v3.2.2...v3.3.0)

### Added

* MSTEST0007: [<\Test Attributes>] can only be set on methods marked with [TestMethod] by @cvpoienaru in [#2221](https://github.com/microsoft/testfx/pull/2221)
* MSTEST0008: `[TestInitialize]` should be valid by @engyebrahim in [#2292](https://github.com/microsoft/testfx/pull/2292)
* MSTEST0009: `[TestCleanup]` should have valid layout by @cvpoienaru in [#2312](https://github.com/microsoft/testfx/pull/2312)
* MSTEST0010: `[ClassInitialize]` should be valid by @engyebrahim in [#2354](https://github.com/microsoft/testfx/pull/2354)
* MSTEST0011: `[ClassCleanup]` should be valid  by @engyebrahim in [#2356](https://github.com/microsoft/testfx/pull/2356)
* MSTEST0012: `[AssemblyInitialize]` should be valid by @engyebrahim in [#2328](https://github.com/microsoft/testfx/pull/2328)
* MSTEST0013: `[AssemblyCleanup]` should be valid by @engyebrahim in [#2353](https://github.com/microsoft/testfx/pull/2353)
* MSTEST0014: `[DataRow]` should be valid by @cvpoienaru in [#2352](https://github.com/microsoft/testfx/pull/2352)
* MSTEST0015: Test method should not be ignored by @engyebrahim in [#2429](https://github.com/microsoft/testfx/pull/2429)
* MSTEST0016: Test class should have test method by @engyebrahim in [#2518](https://github.com/microsoft/testfx/pull/2518)
* Add support for ValueTask return type by @Evangelink in [#2208](https://github.com/microsoft/testfx/pull/2208)
* Allow IEnumerable of tuple for DynamicData source by @Evangelink in [#2226](https://github.com/microsoft/testfx/pull/2226)
* Add a console logger sample for the runner by @Evangelink in [#2246](https://github.com/microsoft/testfx/pull/2246)
* Create preview.md by @nohwnd in [#2268](https://github.com/microsoft/testfx/pull/2268)
* Use Task.Run for Assembly/Class init to allow exiting by @Evangelink in [#2265](https://github.com/microsoft/testfx/pull/2265)
* Document logging public APIs by @Evangelink in [#2290](https://github.com/microsoft/testfx/pull/2290)
* Document test framework public APIs by @Evangelink in [#2286](https://github.com/microsoft/testfx/pull/2286)
* Document messages public APIs by @Evangelink in [#2287](https://github.com/microsoft/testfx/pull/2287)
* Document command line public APIs by @Evangelink in [#2285](https://github.com/microsoft/testfx/pull/2285)
* Document requests public APIs by @Evangelink in [#2289](https://github.com/microsoft/testfx/pull/2289)
* Document builder public API by @Evangelink in [#2283](https://github.com/microsoft/testfx/pull/2283)
* Document configuration public APIs by @Evangelink in [#2291](https://github.com/microsoft/testfx/pull/2291)
* Document testhost related public APIs by @Evangelink in [#2284](https://github.com/microsoft/testfx/pull/2284)
* Document extensions/services public APIs by @Evangelink in [#2288](https://github.com/microsoft/testfx/pull/2288)
* Document messages public api by @MarcoRossignoli in [#2357](https://github.com/microsoft/testfx/pull/2357)
* Complete public api docs by @MarcoRossignoli in [#2359](https://github.com/microsoft/testfx/pull/2359)
* Assert.AreEqual allow IEquatable<\T> for actual and expected by @Evangelink in [#2381](https://github.com/microsoft/testfx/pull/2381)
* Introduce `--exit-on-process-exit` by @MarcoRossignoli in [#2434](https://github.com/microsoft/testfx/pull/2434)
* Add example for simple framework without VSTest bridge by @nohwnd in [#2446](https://github.com/microsoft/testfx/pull/2446)
* Add graph query filtering doc draft by @MarcoRossignoli in [#2460](https://github.com/microsoft/testfx/pull/2460)

### Fixed

* MSTEST0002: fix false-positive with static TestClass by @Evangelink in [#2182](https://github.com/microsoft/testfx/pull/2182)
* Fix code samples by @Evangelink in [#2217](https://github.com/microsoft/testfx/pull/2217)
* Fix setup of MSBuild Reference item entry by @Evangelink in [#2220](https://github.com/microsoft/testfx/pull/2220)
* Fix support of WinUI for net6+ by @Evangelink in [#2222](https://github.com/microsoft/testfx/pull/2222)
* Fix MSTEST0002 - Generic TestClass is valid by @Evangelink in [#2428](https://github.com/microsoft/testfx/pull/2428)
* Fix MSTEST0005 to report only inside test classes by @Evangelink in [#2642](https://github.com/microsoft/testfx/pull/2642)
* Preserve real exception and fix tests by @MarcoRossignoli in [#2272](https://github.com/microsoft/testfx/pull/2272)
* Shorten server pipe name by @MarcoRossignoli in [#2302](https://github.com/microsoft/testfx/pull/2302)
* Fix `TestMethod` should be valid analyzer description by @engyebrahim in [#2295](https://github.com/microsoft/testfx/pull/2295)
* Fix command line banner output by @MarcoRossignoli in [#2314](https://github.com/microsoft/testfx/pull/2314)
* Workaround harmless MSBuild warning in VS by @Evangelink in [#2349](https://github.com/microsoft/testfx/pull/2349)
* Fix analyzers doc link by @Evangelink in [#2361](https://github.com/microsoft/testfx/pull/2361)
* Remove the `TestingPlatformServer` if the runner is disabled by @MarcoRossignoli in [#2409](https://github.com/microsoft/testfx/pull/2409)
* Honor request.Complete() by @MarcoRossignoli in [#2448](https://github.com/microsoft/testfx/pull/2448)
* Make `RootDeploymentDirectory` name unique by @MarcoRossignoli in [#2456](https://github.com/microsoft/testfx/pull/2456)

### Housekeeping

* Reduce calls to GetTypeInfo() by @Evangelink in [#2426](https://github.com/microsoft/testfx/pull/2426)
* Improve warning message for generic non-abstract test classes by @Evangelink in [#2427](https://github.com/microsoft/testfx/pull/2427)
* Remove the `Microsoft.Testing.Extensions.Telemetry` from the package by @MarcoRossignoli in [#2454](https://github.com/microsoft/testfx/pull/2454)

### Artifacts

* MSTest: [3.3.0](https://www.nuget.org/packages/MSTest/3.3.0)
* MSTest.TestFramework: [3.3.0](https://www.nuget.org/packages/MSTest.TestFramework/3.3.0)
* MSTest.TestAdapter: [3.3.0](https://www.nuget.org/packages/MSTest.TestAdapter/3.3.0)
* MSTest.Analyzers: [3.3.0](https://www.nuget.org/packages/MSTest.Analyzers/3.3.0)
* Microsoft.Testing.Extensions.CrashDump: [1.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.1.0)
* Microsoft.Testing.Extensions.HangDump: [1.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.1.0)
* Microsoft.Testing.Extensions.HotReload: [1.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.1.0)
* Microsoft.Testing.Extensions.Retry: [1.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.1.0)
* Microsoft.Testing.Extensions.TrxReport: [1.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.1.0)

## <a name="3.2.2" />[3.2.2] - 2024-02-22

See full log [of v3.2.1...v3.2.2](https://github.com/microsoft/testfx/compare/v3.2.1...v3.2.2)

### Fixed

* [rel/3.2] Workaround harmless MSBuild warning in VS by @Evangelink in [#2350](https://github.com/microsoft/testfx/pull/2350)
* [rel/3.2] Fix analyzers doc link by @Evangelink in [#2362](https://github.com/microsoft/testfx/pull/2362)
* Assert.AreEqual allow IEquatable<T\> for actual and expected by @Evangelink in [#2382](https://github.com/microsoft/testfx/pull/2382)
* Fix msbuild integration (#2389) by @MarcoRossignoli in [#2395](https://github.com/microsoft/testfx/pull/2395)
* Remove the `TestingPlatformServer` if the runner is disabled (#2409) by @MarcoRossignoli in [#2410](https://github.com/microsoft/testfx/pull/2410)

### Artifacts

* MSTest: [3.2.2](https://www.nuget.org/packages/MSTest/3.2.2)
* MSTest.TestFramework: [3.2.2](https://www.nuget.org/packages/MSTest.TestFramework/3.2.2)
* MSTest.TestAdapter: [3.2.2](https://www.nuget.org/packages/MSTest.TestAdapter/3.2.2)
* MSTest.Analyzers: [3.2.2](https://www.nuget.org/packages/MSTest.Analyzers/3.2.2)
* Microsoft.Testing.Extensions.CrashDump: [1.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.0.2)
* Microsoft.Testing.Extensions.HangDump: [1.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.0.2)
* Microsoft.Testing.Extensions.HotReload: [1.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.0.2)
* Microsoft.Testing.Extensions.Retry: [1.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.0.2)
* Microsoft.Testing.Extensions.TrxReport: [1.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.0.2)

## <a name="3.2.1" />[3.2.1] - 2024-02-13

See full log [of v3.2.0...v3.2.1](https://github.com/microsoft/testfx/compare/v3.2.0...v3.2.1)

### Fixed

* MSTEST0002: fix false-positive with static TestClass (#2182) by @Evangelink in [#2199](https://github.com/microsoft/testfx/pull/2199)
* Bump version of coverage and platform by @Evangelink in [#2280](https://github.com/microsoft/testfx/pull/2280)
* Fix command line output validation (#2314) by @MarcoRossignoli in [#2317](https://github.com/microsoft/testfx/pull/2317)

### Housekeeping

* Remove unused localization entries by @Evangelink in [#2192](https://github.com/microsoft/testfx/pull/2192)
* Remove version fixup workaround (#2209) by @Evangelink in [#2212](https://github.com/microsoft/testfx/pull/2212)

### Artifacts

* MSTest: [3.2.1](https://www.nuget.org/packages/MSTest/3.2.1)
* MSTest.TestFramework: [3.2.1](https://www.nuget.org/packages/MSTest.TestFramework/3.2.1)
* MSTest.TestAdapter: [3.2.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.2.1)
* MSTest.Analyzers: [3.2.1](https://www.nuget.org/packages/MSTest.Analyzers/3.2.1)
* Microsoft.Testing.Extensions.CrashDump: [1.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.0.1)
* Microsoft.Testing.Extensions.HangDump: [1.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.0.1)
* Microsoft.Testing.Extensions.HotReload: [1.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.0.1)
* Microsoft.Testing.Extensions.Retry: [1.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.0.1)
* Microsoft.Testing.Extensions.TrxReport: [1.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.0.1)

## <a name="3.2.0" />[3.2.0] - 2024-01-24

See full log [of v3.1.1...v.3.2.0](https://github.com/microsoft/testfx/compare/v3.1.1...v.3.2.0)

### Added

* MSTest runner by @Evangelink in [#1775](https://github.com/microsoft/testfx/pull/1775)
* Add analyzers by @Evangelink in [#1870](https://github.com/microsoft/testfx/pull/1870)
* Add more analyzers by @Evangelink in [#1974](https://github.com/microsoft/testfx/pull/1974)
* Rework MSTEST0002 and MSTEST0003 by @Evangelink in [#1985](https://github.com/microsoft/testfx/pull/1985)
* Update description of MSTEST0001 by @Evangelink in [#1988](https://github.com/microsoft/testfx/pull/1988)
* MSTEST0004: Public types should be test classes by @Evangelink in [#1989](https://github.com/microsoft/testfx/pull/1989)
* Add readme to MSTest.Analyzer package by @Evangelink in [#2006](https://github.com/microsoft/testfx/pull/2006)
* Add `--ignore-exit-code` and `TESTINGPLATFORM_EXITCODE_IGNORE` by @MarcoRossignoli in [#2057](https://github.com/microsoft/testfx/pull/2057)
* Add samples of runner vs dotnet test by @Evangelink in [#2063](https://github.com/microsoft/testfx/pull/2063)
* Add mstest runner samples by @nohwnd in [#2068](https://github.com/microsoft/testfx/pull/2068)
* Add comparison stats by @MarcoRossignoli in [#2069](https://github.com/microsoft/testfx/pull/2069)
* Performance measurements by @jakubch1 in [#2071](https://github.com/microsoft/testfx/pull/2071)
* Add protocol documentation by @drognanar in [#2073](https://github.com/microsoft/testfx/pull/2073)
* Cache platform command line options by @MarcoRossignoli in [#2127](https://github.com/microsoft/testfx/pull/2127)

### Fixed

* Don't stop by @nohwnd in [#1737](https://github.com/microsoft/testfx/pull/1737)
* Fix DataRowAttribute to be cls compliant by @Evangelink in [#1878](https://github.com/microsoft/testfx/pull/1878)
* Workaround issue with managed type name utility by @Evangelink in [#1876](https://github.com/microsoft/testfx/pull/1876)
* Fix path normalization by @Evangelink in [#1880](https://github.com/microsoft/testfx/pull/1880)
* MSTEST0005: TestContext should be valid by @Evangelink in [#2019](https://github.com/microsoft/testfx/pull/2019)
* MSTEST0006: Avoid '[ExpectedException]' by @Evangelink in [#2025](https://github.com/microsoft/testfx/pull/2025)
* Hide MissingMethodException when in hot reload mode by @Evangelink in [#2028](https://github.com/microsoft/testfx/pull/2028)
* Fix running tests with UWP by @Evangelink in [#2047](https://github.com/microsoft/testfx/pull/2047)
* Fix rules help link URL by @Evangelink in [#2048](https://github.com/microsoft/testfx/pull/2048)
* Fix short link to telemetry doc by @Evangelink in [#2064](https://github.com/microsoft/testfx/pull/2064)
* Avoid some allocations by @MarcoRossignoli in [#2079](https://github.com/microsoft/testfx/pull/2079)
* MSTEST0001: Set default severity to Info by @Evangelink in [#2077](https://github.com/microsoft/testfx/pull/2077)
* Remove `IEnumerable` extensions by @MarcoRossignoli in [#2090](https://github.com/microsoft/testfx/pull/2090)
* Simplify substring by @Evangelink in [#2092](https://github.com/microsoft/testfx/pull/2092)
* Fix mstest runner namespace by @Evangelink in [#2078](https://github.com/microsoft/testfx/pull/2078)
* Cleanup `ICommandLineOptionsProvider` api by @MarcoRossignoli in [#2093](https://github.com/microsoft/testfx/pull/2093)
* Update ToHumanReadableDuration by @MarcoRossignoli in [#2094](https://github.com/microsoft/testfx/pull/2094)
* [bug] Do not wait timeout duration in case of user cancellation by @Evangelink in [#2104](https://github.com/microsoft/testfx/pull/2104)
* TrimStackTrace should handle empty stacktrace by @Evangelink in [#2113](https://github.com/microsoft/testfx/pull/2113)
* Update Public API by @Evangelink in [#2116](https://github.com/microsoft/testfx/pull/2116)
* Fix issue #2121 DataTestMethodAttribute is missing a constructor by @HannoZ in [#2125](https://github.com/microsoft/testfx/pull/2125)

### Chores

* Bump and cleanup global versions by @Evangelink in [#1754](https://github.com/microsoft/testfx/pull/1754)
* Eng and global.json housekeeping by @Evangelink in [#1756](https://github.com/microsoft/testfx/pull/1756)
* Code clean-up  by @ViktorHofer in [#1757](https://github.com/microsoft/testfx/pull/1757)
* Bump StyleCop analyzers version by @Evangelink in [#1761](https://github.com/microsoft/testfx/pull/1761)
* Bump version of test dependencies by @Evangelink in [#1762](https://github.com/microsoft/testfx/pull/1762)
* Bump VSTest deps to 17.7.2 by @Evangelink in [#1769](https://github.com/microsoft/testfx/pull/1769)
* Pin Moq to 4.18.4 for security by @Evangelink in [#1770](https://github.com/microsoft/testfx/pull/1770)
* Clean nuget.config by @Evangelink in [#1772](https://github.com/microsoft/testfx/pull/1772)
* Fix warnings and cleanup infra by @Evangelink in [#1773](https://github.com/microsoft/testfx/pull/1773)
* Drop ruleset in favor of editorconfig by @Evangelink in [#1780](https://github.com/microsoft/testfx/pull/1780)
* Enable CA1001 by @Evangelink in [#1811](https://github.com/microsoft/testfx/pull/1811)
* Set analysis level to latest-recommended by @Evangelink in [#1816](https://github.com/microsoft/testfx/pull/1816)
* Use modern styles and rules by @Evangelink in [#1852](https://github.com/microsoft/testfx/pull/1852)
* Add third-parties licenses by @Evangelink in [#1955](https://github.com/microsoft/testfx/pull/1955)

### New Contributors

* @ViktorHofer made their first contribution in [#1757](https://github.com/microsoft/testfx/pull/1757)
* @jakubch1 made their first contribution in [#2071](https://github.com/microsoft/testfx/pull/2071)
* @drognanar made their first contribution in [#2073](https://github.com/microsoft/testfx/pull/2073)
* @HannoZ made their first contribution in [#2125](https://github.com/microsoft/testfx/pull/2125)

### Artifacts

* MSTest: [3.2.0](https://www.nuget.org/packages/MSTest/3.2.0)
* MSTest.TestFramework: [3.2.0](https://www.nuget.org/packages/MSTest.TestFramework/3.2.0)
* MSTest.TestAdapter: [3.2.0](https://www.nuget.org/packages/MSTest.TestAdapter/3.2.0)
* MSTest.Analyzers: [3.2.0](https://www.nuget.org/packages/MSTest.Analyzers/3.2.0)
* Microsoft.Testing.Extensions.CrashDump: [1.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.0.0)
* Microsoft.Testing.Extensions.HangDump: [1.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.0.0)
* Microsoft.Testing.Extensions.HotReload: [1.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.0.0)
* Microsoft.Testing.Extensions.Retry: [1.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.0.0)
* Microsoft.Testing.Extensions.TrxReport: [1.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.0.0)

## <a name="3.2.0-preview.24069.3" />[3.2.0-preview.24069.3] - 2024-01-19

See full log [of v3.2.0-preview.23623.1...v3.2.0-preview.24069.3](https://github.com/microsoft/testfx/compare/v3.2.0-preview.23623.1...v3.2.0-preview.24069.3)

### Added

* Add readme to MSTest.Analyzer package by @Evangelink in [#2006](https://github.com/microsoft/testfx/pull/2006)
* Add `--ignore-exit-code` and `TESTINGPLATFORM_EXITCODE_IGNORE` by @MarcoRossignoli in [#2057](https://github.com/microsoft/testfx/pull/2057)
* Add samples of runner vs dotnet test by @Evangelink in [#2063](https://github.com/microsoft/testfx/pull/2063)
* Add mstest runner samples by @nohwnd in [#2068](https://github.com/microsoft/testfx/pull/2068)
* Add comparison stats by @MarcoRossignoli in [#2069](https://github.com/microsoft/testfx/pull/2069)
* Performance measurements by @jakubch1 in [#2071](https://github.com/microsoft/testfx/pull/2071)
* Add protocol documentation by @drognanar in [#2073](https://github.com/microsoft/testfx/pull/2073)
* Cache platform command line options by @MarcoRossignoli in [#2127](https://github.com/microsoft/testfx/pull/2127)

### Fixed

* MSTEST0005: TestContext should be valid by @Evangelink in [#2019](https://github.com/microsoft/testfx/pull/2019)
* MSTEST0006: Avoid '[ExpectedException]' by @Evangelink in [#2025](https://github.com/microsoft/testfx/pull/2025)
* Hide MissingMethodException when in hot reload mode by @Evangelink in [#2028](https://github.com/microsoft/testfx/pull/2028)
* Fix running tests with UWP by @Evangelink in [#2047](https://github.com/microsoft/testfx/pull/2047)
* Fix rules help link URL by @Evangelink in [#2048](https://github.com/microsoft/testfx/pull/2048)
* Fix short link to telemetry doc by @Evangelink in [#2064](https://github.com/microsoft/testfx/pull/2064)
* Avoid some allocations by @MarcoRossignoli in [#2079](https://github.com/microsoft/testfx/pull/2079)
* MSTEST0001: Set default severity to Info by @Evangelink in [#2077](https://github.com/microsoft/testfx/pull/2077)
* Remove `IEnumerable` extensions by @MarcoRossignoli in [#2090](https://github.com/microsoft/testfx/pull/2090)
* Simplify substring by @Evangelink in [#2092](https://github.com/microsoft/testfx/pull/2092)
* Fix mstest runner namespace by @Evangelink in [#2078](https://github.com/microsoft/testfx/pull/2078)
* Cleanup `ICommandLineOptionsProvider` api by @MarcoRossignoli in [#2093](https://github.com/microsoft/testfx/pull/2093)
* Update ToHumanReadableDuration by @MarcoRossignoli in [#2094](https://github.com/microsoft/testfx/pull/2094)
* [bug] Do not wait timeout duration in case of user cancellation by @Evangelink in [#2104](https://github.com/microsoft/testfx/pull/2104)
* TrimStackTrace should handle empty stacktrace by @Evangelink in [#2113](https://github.com/microsoft/testfx/pull/2113)
* Update Public API by @Evangelink in [#2116](https://github.com/microsoft/testfx/pull/2116)
* Fix issue #2121 DataTestMethodAttribute is missing a constructor by @HannoZ in [#2125](https://github.com/microsoft/testfx/pull/2125)

### New Contributors

* @jakubch1 made their first contribution in [#2071](https://github.com/microsoft/testfx/pull/2071)
* @drognanar made their first contribution in [#2073](https://github.com/microsoft/testfx/pull/2073)
* @HannoZ made their first contribution in [#2125](https://github.com/microsoft/testfx/pull/2125)

### Artifacts

* MSTest: [3.2.0-preview.24069.3](https://www.nuget.org/packages/MSTest/3.2.0-preview.24069.3)
* MSTest.TestFramework: [3.2.0-preview.24069.3](https://www.nuget.org/packages/MSTest.TestFramework/3.2.0-preview.24069.3)
* MSTest.TestAdapter: [3.2.0-preview.24069.3](https://www.nuget.org/packages/MSTest.TestAdapter/3.2.0-preview.24069.3)
* MSTest.Analyzers: [3.2.0-preview.24069.3](https://www.nuget.org/packages/MSTest.Analyzers/3.2.0-preview.24069.3)
* Microsoft.Testing.Extensions.CrashDump: [1.0.0-preview.24068.6](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.0.0-preview.24068.6)
* Microsoft.Testing.Extensions.HangDump: [1.0.0-preview.24068.6](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.0.0-preview.24068.6)
* Microsoft.Testing.Extensions.HotReload: [1.0.0-preview.24068.6](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.0.0-preview.24068.6)
* Microsoft.Testing.Extensions.Retry: [1.0.0-preview.24068.6](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.0.0-preview.24068.6)
* Microsoft.Testing.Extensions.TrxReport: [1.0.0-preview.24068.6](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.0.0-preview.24068.6)

## <a name="3.2.0-preview.23623.1" />[3.2.0-preview.23623.1] - 2023-12-23

See full log [of v3.2.0-preview.23622.1...v3.2.0-preview.23623.1](https://github.com/microsoft/testfx/compare/v3.2.0-preview.23622.1...v3.2.0-preview.23623.1)

### Fixed

* Add auto-generated header to generated entry point (through upgrade of `Microsoft.Testing.Platform.MSBuild` to 1.0.0-preview.23622.9)

### Artifacts

* MSTest: [3.2.0-preview.23623.1](https://www.nuget.org/packages/MSTest/3.2.0-preview.23623.1)
* MSTest.TestFramework: [3.2.0-preview.23623.1](https://www.nuget.org/packages/MSTest.TestFramework/3.2.0-preview.23623.1)
* MSTest.TestAdapter: [3.2.0-preview.23623.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.2.0-preview.23623.1)
* MSTest.Analyzers: [3.2.0-preview.23623.1](https://www.nuget.org/packages/MSTest.Analyzers/3.2.0-preview.23623.1)

## <a name="3.2.0-preview.23622.1" />[3.2.0-preview.23622.1] - 2023-12-22

See full log [of v3.1.1...v3.2.0-preview.23622.1](https://github.com/microsoft/testfx/compare/v3.1.1...v3.2.0-preview.23622.1)

### Added

* MSTest runner by @Evangelink in [#1775](https://github.com/microsoft/testfx/pull/1775)
* Add analyzers by @Evangelink in [#1870](https://github.com/microsoft/testfx/pull/1870)
* Add more analyzers by @Evangelink in [#1974](https://github.com/microsoft/testfx/pull/1974)
* Rework MSTEST0002 and MSTEST0003 by @Evangelink in [#1985](https://github.com/microsoft/testfx/pull/1985)
* Update description of MSTEST0001 by @Evangelink in [#1988](https://github.com/microsoft/testfx/pull/1988)
* MSTEST0004: Public types should be test classes by @Evangelink in [#1989](https://github.com/microsoft/testfx/pull/1989)

### Fixed

* Don't stop by @nohwnd in [#1737](https://github.com/microsoft/testfx/pull/1737)
* Fix DataRowAttribute to be cls compliant by @Evangelink in [#1878](https://github.com/microsoft/testfx/pull/1878)
* Workaround issue with managed type name utility by @Evangelink in [#1876](https://github.com/microsoft/testfx/pull/1876)
* Fix path normalization by @Evangelink in [#1880](https://github.com/microsoft/testfx/pull/1880)

### Chores

* Bump and cleanup global versions by @Evangelink in [#1754](https://github.com/microsoft/testfx/pull/1754)
* Eng and global.json housekeeping by @Evangelink in [#1756](https://github.com/microsoft/testfx/pull/1756)
* Code clean-up  by @ViktorHofer in [#1757](https://github.com/microsoft/testfx/pull/1757)
* Bump StyleCop analyzers version by @Evangelink in [#1761](https://github.com/microsoft/testfx/pull/1761)
* Bump version of test dependencies by @Evangelink in [#1762](https://github.com/microsoft/testfx/pull/1762)
* Bump VSTest deps to 17.7.2 by @Evangelink in [#1769](https://github.com/microsoft/testfx/pull/1769)
* Pin Moq to 4.18.4 for security by @Evangelink in [#1770](https://github.com/microsoft/testfx/pull/1770)
* Clean nuget.config by @Evangelink in [#1772](https://github.com/microsoft/testfx/pull/1772)
* Fix warnings and cleanup infra by @Evangelink in [#1773](https://github.com/microsoft/testfx/pull/1773)
* Drop ruleset in favor of editorconfig by @Evangelink in [#1780](https://github.com/microsoft/testfx/pull/1780)
* Enable CA1001 by @Evangelink in [#1811](https://github.com/microsoft/testfx/pull/1811)
* Set analysis level to latest-recommended by @Evangelink in [#1816](https://github.com/microsoft/testfx/pull/1816)
* Use modern styles and rules by @Evangelink in [#1852](https://github.com/microsoft/testfx/pull/1852)
* Add third-parties licenses by @Evangelink in [#1955](https://github.com/microsoft/testfx/pull/1955)

### New Contributors

* @ViktorHofer made their first contribution in [#1757](https://github.com/microsoft/testfx/pull/1757)

### Artifacts

* MSTest: [3.2.0-preview.23622.1](https://www.nuget.org/packages/MSTest/3.2.0-preview.23622.1)
* MSTest.TestFramework: [3.2.0-preview.23622.1](https://www.nuget.org/packages/MSTest.TestFramework/3.2.0-preview.23622.1)
* MSTest.TestAdapter: [3.2.0-preview.23622.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.2.0-preview.23622.1)
* MSTest.Analyzers: [3.2.0-preview.23622.1](https://www.nuget.org/packages/MSTest.Analyzers/3.2.0-preview.23622.1)

## <a name="3.1.1" />[3.1.1] - 2023-07-14

### Fixed

* Artifact `3.1.0` was corrupted during pipeline and for security reasons we cannot regenerate it.

See full log [of v3.1.0...v3.1.1](https://github.com/microsoft/testfx/compare/v3.1.0...v3.1.1)

### Artifacts

* MSTest: [3.1.1](https://www.nuget.org/packages/MSTest/3.1.1)
* MSTest.TestFramework: [3.1.1](https://www.nuget.org/packages/MSTest.TestFramework/3.1.1)
* MSTest.TestAdapter: [3.1.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.1.1)

## <a name="3.1.0" />[3.1.0] - 2023-07-14

See full log [of v3.0.4...v3.1.0](https://github.com/microsoft/testfx/compare/v3.0.4...v3.1.0)

### Added

* Add AsyncLocal warning [#1710](https://github.com/Microsoft/testfx/pull/1710)
* Adding warning that AssemblyResolution works only with .NET Frameworks [#1669](https://github.com/Microsoft/testfx/pull/1669)
* Onboarding to GitOps.ResourceManagement [#1688](https://github.com/Microsoft/testfx/pull/1688)
* Document data source configuration [#1595](https://github.com/Microsoft/testfx/pull/1595)
* Enable TestContext.AddResultFile API for WinUI [#1593](https://github.com/Microsoft/testfx/pull/1593)
* Add documentation for [DeploymentItem] attribute [#1581](https://github.com/Microsoft/testfx/pull/1581)
* Docs: add links to MS learning docs [#1577](https://github.com/Microsoft/testfx/pull/1577)
* Document LegacySettings- support as discontinued delta from MSTestV1 [#1571](https://github.com/Microsoft/testfx/pull/1571)
* Add link to MSTest element settings in the Documentation page [#1552](https://github.com/Microsoft/testfx/pull/1552)
* Add TreatDiscoveryWarningsAsErrors setting [#1547](https://github.com/Microsoft/testfx/pull/1547)

### Changed

* Rename Helper.cs into Guard.cs
* Update Changelog.md
* Bump TestPlatform to 17.6.0 [#1666](https://github.com/Microsoft/testfx/pull/1666)

### Fixed

* Avoid crash when method is not found using FQN [#1714](https://github.com/Microsoft/testfx/pull/1714)
* Prevent swallowing inner exception in async error [#1712](https://github.com/Microsoft/testfx/pull/1712)
* DeploymentItem: add test for file deployment using Windows/Linux path [#1710](https://github.com/Microsoft/testfx/pull/1710)
* Fix parallel output isolation [#1705](https://github.com/Microsoft/testfx/pull/1705)
* Fix DeploymentItem to support trailing directory separator [#1703](https://github.com/Microsoft/testfx/pull/1703)
* Fix Logger.LogMessage to not call string.Format when no arguments are provided [#1702](https://github.com/Microsoft/testfx/pull/1702)
* Update AreEqual/AreNotEqual XML documentation [#1563](https://github.com/Microsoft/testfx/pull/1563)

### New Contributors

* @unsegnor made their first contribution in <https://github.com/microsoft/testfx/pull/1104>
* @JasonMurrayCole made their first contribution in <https://github.com/microsoft/testfx/pull/1119>
* @engyebrahim made their first contribution in <https://github.com/microsoft/testfx/pull/1172>
* @johnthcall made their first contribution in <https://github.com/microsoft/testfx/pull/1547>

### Artifacts

* MSTest: [3.1.0](https://www.nuget.org/packages/MSTest/3.1.0)
* MSTest.TestFramework: [3.1.0](https://www.nuget.org/packages/MSTest.TestFramework/3.1.0)
* MSTest.TestAdapter: [3.1.0](https://www.nuget.org/packages/MSTest.TestAdapter/3.1.0)

## <a name="3.0.4" />[3.0.4] - 2023-06-01

See full log [of v3.0.3...v3.0.4](https://github.com/microsoft/testfx/compare/v3.0.3...v3.0.4)

### Fixed

* Fix out of range exception in deployment tool [#1682](https://github.com/microsoft/testfx/pull/1682)
* Fix issue/crash with deployment items and disabled app domains [#1681](https://github.com/microsoft/testfx/pull/1681)

### Artifacts

* MSTest: [3.0.4](https://www.nuget.org/packages/MSTest/3.0.4)
* MSTest.TestFramework: [3.0.4](https://www.nuget.org/packages/MSTest.TestFramework/3.0.4)
* MSTest.TestAdapter: [3.0.4](https://www.nuget.org/packages/MSTest.TestAdapter/3.0.4)

## <a name="3.0.3" />[3.0.3] - 2023-05-24

See full log [of v3.0.2...v3.0.3](https://github.com/microsoft/testfx/compare/v3.0.2...v3.0.3)

### Changed

* Use Test Platform 17.4.1 instead of 17.4.0

### Fixed

* Revert change for timeout test execution [#1675](https://github.com/Microsoft/testfx/pull/1675)
* Fix assembly resolution error [#1670](https://github.com/Microsoft/testfx/pull/1670)
* Revert usage of System.Collections.Immutable for TypeCache
* Remove DataRowAttribute argument count limitation [#1646](https://github.com/Microsoft/testfx/pull/1646)

### Artifacts

* MSTest: [3.0.3](https://www.nuget.org/packages/MSTest/3.0.3)
* MSTest.TestFramework: [3.0.3](https://www.nuget.org/packages/MSTest.TestFramework/3.0.3)
* MSTest.TestAdapter: [3.0.3](https://www.nuget.org/packages/MSTest.TestAdapter/3.0.3)

## <a name="3.0.2" />[3.0.2] - 2022-12-27

See full log [of v3.0.1...v3.0.2](https://github.com/microsoft/testfx/compare/v3.0.1...v3.0.2)

### Fixed

* Fix issue cannot load Microsoft.TestPlatform.CoreUtilities [#1502](https://github.com/microsoft/testfx/pull/1502)

### Artifacts

* MSTest: [3.0.2](https://www.nuget.org/packages/MSTest/3.0.2)
* MSTest.TestFramework: [3.0.2](https://www.nuget.org/packages/MSTest.TestFramework/3.0.2)
* MSTest.TestAdapter: [3.0.2](https://www.nuget.org/packages/MSTest.TestAdapter/3.0.2)

## <a name="3.0.1" />[3.0.1] - 2022-12-20

See full log [of v3.0.0...v3.0.1](https://github.com/microsoft/testfx/compare/v3.0.0...v3.0.1)

### Fixed

* Fix some race condition issue [#1477](https://github.com/microsoft/testfx/pull/1477)
* Fix cleanup inheritance calls [#1475](https://github.com/microsoft/testfx/pull/1475)
* Fix class/assembly cleanups log collect and attachment [#1470](https://github.com/microsoft/testfx/pull/1470)
* Allow most APIs to accept nullable values or arguments [#1467](https://github.com/microsoft/testfx/pull/1467)
* Add console, trace and debug writeline calls to the lifecycle integration tests [#1464](https://github.com/microsoft/testfx/pull/1464)
* Revert Framework.Extension project to be CLSCompliant [#1450](https://github.com/microsoft/testfx/pull/1450)
* Fix regressions with DataRow supported arguments [#1446](https://github.com/microsoft/testfx/pull/1446)
* Add parent domain assembly resolver for netfx [#1443](https://github.com/microsoft/testfx/pull/1443)
* Remove unneeded dash in InformationalVersion for RTM builds
* Add NotNullAttribute postcondition to Assert APIs [#1441](https://github.com/microsoft/testfx/pull/1441)

### Artifacts

* MSTest: [3.0.1](https://www.nuget.org/packages/MSTest/3.0.1)
* MSTest.TestFramework: [3.0.1](https://www.nuget.org/packages/MSTest.TestFramework/3.0.1)
* MSTest.TestAdapter: [3.0.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.0.1)

## <a name="3.0.0" />[3.0.0] - 2022-12-06

See full log [of v2.2.10...v3.0.0](https://github.com/microsoft/testfx/compare/v2.2.10...v3.0.0)

Breaking changes announcements [#1274](https://github.com/microsoft/testfx/issues/1274)

### Added

* Assert.AreEqual/AreNotEqual overloads with IEquatable [#1433](https://github.com/microsoft/testfx/pull/1433)
* Add DoesNotReturn attribute for Assert.Inconclusive methods [#1422](https://github.com/microsoft/testfx/pull/1422)
* Allow to override GetDisplayName method from DataRowAttribute [#1413](https://github.com/microsoft/testfx/pull/1413)
* Add computer name on the test result [#1409](https://github.com/microsoft/testfx/pull/1409)
* Add public api analyzers [#1318](https://github.com/microsoft/testfx/pull/1318)
* Enable nullable for TestAdapter project [#1370](https://github.com/microsoft/testfx/pull/1370)
* Enable nullable for Platform Services [#1366](https://github.com/microsoft/testfx/pull/1366)
* Enable nullables for Framework [#1365](https://github.com/microsoft/testfx/pull/1365)
* Enable nullable for TestFramework.Extensions [#1363](https://github.com/microsoft/testfx/pull/1363)
* [breaking change] Introduce strategies for test ID generation [#1306](https://github.com/microsoft/testfx/pull/1306)
* Add support for AsyncDisposable cleanup [#1288](https://github.com/microsoft/testfx/pull/1288)
* Add Assert.IsInstanceOfType\<T\> [#1241](https://github.com/microsoft/testfx/pull/1241)

### Changed

* [breaking change] Follow supported .NET frameworks:
  * Dropped support for .NET Framework before 4.6.2 (net462)
  * Dropped support for .NET Standard before 2.0 (netstandard2.0)
  * Dropped support for UWP before 16299
  * Dropped support for WinUI before 18362
  * Replaced support of .NET 5 by .NETCore 3.1 and .NET 6.0
* [breaking change] Assert.AreSame/AreNotSame use generic instead of object [#1430](https://github.com/microsoft/testfx/pull/1430)
* Make BeginTimer and EndTimer methods obsolete [#1425](https://github.com/microsoft/testfx/pull/1425)
* [breaking change] Unify DeploymentDirectory location across target frameworks [#1414](https://github.com/microsoft/testfx/pull/1414)
* [breaking change] Add class/assembly cleanup/init messages to first/last test [#1390](https://github.com/microsoft/testfx/pull/1390)
* Document that DeploymentItemAttribute only works for a test class with test method [#1399](https://github.com/microsoft/testfx/pull/1399)
* Use NewtonsoftJson v13.0.1 [#1361](https://github.com/microsoft/testfx/pull/1361)
* [breaking change] Merge timeout behaviors for .NET Core and .NET Framework [#1296](https://github.com/microsoft/testfx/pull/1296)
* Mark exceptions with SerializableAttribute [#1186](https://github.com/microsoft/testfx/pull/1186)

### Removed

* [breaking change] Remove Assert.AreEqual/AreNotEqual overloads with object object [#1429](https://github.com/microsoft/testfx/pull/1429)

### Fixed

* Propagate UI culture to appdomain [#1401](https://github.com/microsoft/testfx/pull/1401)
* Include localization in Test Framework NuGet [#1397](https://github.com/microsoft/testfx/pull/1397)
* [breaking change] Refactor available ctors for DataRowAttribute [#1332](https://github.com/microsoft/testfx/pull/1332)
* Fix issue causing null ref when test class has no namespace [#1283](https://github.com/microsoft/testfx/pull/1283)
* [breaking change] Unwrap real exception from TargetInvocationException [#1254](https://github.com/microsoft/testfx/pull/1254)
* Fixed the case ignoring in AreEqual() with culture parameter [#1216](https://github.com/microsoft/testfx/pull/1216)

### Artifacts

* MSTest: [3.0.0](https://www.nuget.org/packages/MSTest/3.0.0)
* MSTest.TestFramework: [3.0.0](https://www.nuget.org/packages/MSTest.TestFramework/3.0.0)
* MSTest.TestAdapter: [3.0.0](https://www.nuget.org/packages/MSTest.TestAdapter/3.0.0)

## <a name="3.0.0-preview-20221122-01" />[3.0.0-preview-20221122-01] - 2022-11-23

See full log [of v3.0.0-preview-20221110-04...v3.0.0-preview-20221122-01](https://github.com/microsoft/testfx/compare/v3.0.0-preview-20221110-04...v3.0.0-preview-20221122-01)

### Added

* Enable proper tooling for localization [#1393](https://github.com/microsoft/testfx/pull/1393)
* Include localization in Test Framework NuGet [#1397](https://github.com/microsoft/testfx/pull/1397)
* Propagate UI culture to appdomain [#1401](https://github.com/microsoft/testfx/pull/1401)

### Changed

* Visual Studio grouping tests by `Traits` rendering has changed. To keep something similar to the past, you will have to use group by `Traits` + `Class`. [#1634](https://github.com/microsoft/testfx/issues/1634)
* Disable again the generation of localization files
* Cleanup TestFx.Loc.props
* Update xlf files [#1387](https://github.com/microsoft/testfx/pull/1387)
* Reformat scripts
* Re-enable localization of dlls in CI [#1386](https://github.com/microsoft/testfx/pull/1386)
* Move platformservices localization files to the right folder [#1384](https://github.com/microsoft/testfx/pull/1384)
* Reformat and simplify build.ps1
* Replace other instances of Env.CurrentDir with Assembly.GetExecutingA… [#1380](https://github.com/microsoft/testfx/pull/1380)
* Update testfx repo detection mechanism [#1378](https://github.com/microsoft/testfx/pull/1378)
* Rename folder containing localization dlls in MSTest.TestAdapter NuGet package [#1398](https://github.com/microsoft/testfx/pull/1398)

### Fixed

* Fix TestContext nullabilities [#1382](https://github.com/microsoft/testfx/pull/1382)
* Fix ThrowsException methods return nullability [#1381](https://github.com/microsoft/testfx/pull/1381)
* Fix all markdown issues in releases.md
* Fix some failing debug assertions [#1379](https://github.com/microsoft/testfx/pull/1379)
* DeploymentItemAttribute only works for a test class with test method [#1399](https://github.com/microsoft/testfx/pull/1399)

### Removed

* Remove unused build switch
* Remove DependsOnTargets="TestFxLocalization" for signing
* Remove stale xlf.lcl files

### Artifacts

* MSTest: [3.0.0-preview-20221122-01](https://www.nuget.org/packages/MSTest/3.0.0-preview-20221122-01)
* MSTest.TestFramework: [3.0.0-preview-20221122-01](https://www.nuget.org/packages/MSTest.TestFramework/3.0.0-preview-20221122-01)
* MSTest.TestAdapter: [3.0.0-preview-20221122-01](https://www.nuget.org/packages/MSTest.TestAdapter/3.0.0-preview-20221122-01)

## <a name="3.0.0-preview-20221110-04" />[3.0.0-preview-20221110-04] - 2022-11-11

See full log [of v2.3.0-preview-20220810-02...v3.0.0-preview-20221110-04](https://github.com/microsoft/testfx/compare/v2.3.0-preview-20220810-02...v3.0.0-preview-20221110-04)

### Added

* Enable and fix CA1806 violations [#1227](https://github.com/microsoft/testfx/pull/1227)
* Enable and fix CA1822 (make member static) violations [#1226](https://github.com/microsoft/testfx/pull/1226)
* Enable and fix performance analyzers [#1223](https://github.com/microsoft/testfx/pull/1223)
* Id generator logic restored. [#1174](https://github.com/microsoft/testfx/pull/1174)
* Enable nullable for TestAdapter project [#1370](https://github.com/microsoft/testfx/pull/1370)
* Enable nullable for Platform Services [#1366](https://github.com/microsoft/testfx/pull/1366)
* Enable nullables for Framework [#1365](https://github.com/microsoft/testfx/pull/1365)
* Enable nullable for TestFramework.Extensions [#1363](https://github.com/microsoft/testfx/pull/1363)
* Add tests to document test suite messages [#1313](https://github.com/microsoft/testfx/pull/1313)
* Add support for AsyncDisposable cleanup [#1288](https://github.com/microsoft/testfx/pull/1288)
* Added version parameter to build script [#1264](https://github.com/microsoft/testfx/pull/1264)
* Add WinUI tests to PlatformServices [#1234](https://github.com/microsoft/testfx/pull/1234)
* Add net6.0 tests for PlatformServices [#1233](https://github.com/microsoft/testfx/pull/1233)
* Add Assert.IsInstanceOfType\<T\> [#1241](https://github.com/microsoft/testfx/pull/1241)
* Add some simple test framwork to allow testing MSTest [#1242](https://github.com/microsoft/testfx/pull/1242)
* Merge testfx-docs repo here and update links [#1326](https://github.com/microsoft/testfx/pull/1326)
* Install required .NET before build instead of before test [#1290](https://github.com/microsoft/testfx/pull/1290)
* Allow mirroring. **BYPASS_SECRET_SCANNING**
* List files in case Pdb2Pdb.exe is not found
* List files in case Pdb2Pdb.exe is not found
* Align MicrosoftDiaSymReaderPdb2PdbVersion with arcade one
* Use Foreach-Object to display contents
* Define and apply field naming conventions [#1198](https://github.com/microsoft/testfx/pull/1198)

### Changed

* Improve release notes generator [#1374](https://github.com/microsoft/testfx/pull/1374)
* Bump version to v3.0.0 [#1373](https://github.com/microsoft/testfx/pull/1373)
* Sort lines in public API files
* Refactor reflection helper to return strongly typed attributes [#1369](https://github.com/microsoft/testfx/pull/1369)
* Use NewtonsoftJson v13.0.1 [#1361](https://github.com/microsoft/testfx/pull/1361)
* Refactor integration tests to use FluentAssertions [#1349](https://github.com/microsoft/testfx/pull/1349)
* Revert temporary hack related to .net 6.0.10 [#1346](https://github.com/microsoft/testfx/pull/1346)
* Naming and using cleanup [#1347](https://github.com/microsoft/testfx/pull/1347)
* Update links to official MSTest documentation
* Revisit RFCs [#1342](https://github.com/microsoft/testfx/pull/1342)
* Refactor available ctors for DataRowAttribute [#1332](https://github.com/microsoft/testfx/pull/1332)
* Refactor solution items to add UnitTests folder
* Update prerequisites section
* Bring back stylecop analyzers [#1314](https://github.com/microsoft/testfx/pull/1314)
* Update version of Microsoft.CodeAnalysis.PublicApiAnalyzers
* Update GitHub issues and PR templates [#1315](https://github.com/microsoft/testfx/pull/1315)
* Update Install-DotNetCli end to use similar wording as other steps
* Update PlatformServices.Desktop.Component.Tests to use new test fwk [#1252](https://github.com/microsoft/testfx/pull/1252)
* Update comment about assembly version in TestFx.targets
* Update azure-pipelines.yml
* Update azure-pipelines.yml
* Various styling refactoring [#1334](https://github.com/microsoft/testfx/pull/1334)
* Merge extension projects into one [#1202](https://github.com/microsoft/testfx/pull/1202)
* Merge various PlatformServices.XXX.UnitTests projects together [#1232](https://github.com/microsoft/testfx/pull/1232)
* Merge interfaces into PlatformServices [#1293](https://github.com/microsoft/testfx/pull/1293)
* Merge all implementations of TestContext [#1302](https://github.com/microsoft/testfx/pull/1302)
* Merge timeout behaviors for .NET Core and .NET Framework [#1296](https://github.com/microsoft/testfx/pull/1296)
* Merge TFM specific classes together [#1209](https://github.com/microsoft/testfx/pull/1209)
* Merge TFM specific PlatformServices into a single PlatformServices [#1208](https://github.com/microsoft/testfx/pull/1208)
* Try to simplify automation.cli and support of different TFMs [#1312](https://github.com/microsoft/testfx/pull/1312)
* Don't exclude TestAssets from source control [#1298](https://github.com/microsoft/testfx/pull/1298)
* Rename projects to better match assembly [#1291](https://github.com/microsoft/testfx/pull/1291)
* Convert PlatformServices tests to use new test framework [#1249](https://github.com/microsoft/testfx/pull/1249)
* Convert test.core.unit.tests to use local test framework [#1259](https://github.com/microsoft/testfx/pull/1259)
* Convert smoke.e2e.tests and DiscoveryAndExecutionTests to use local test framework [#1261](https://github.com/microsoft/testfx/pull/1261)
* Ensure we run core tests for all supported TFMs [#1268](https://github.com/microsoft/testfx/pull/1268)
* Ensure we run adapter tests for all supported TFMs [#1267](https://github.com/microsoft/testfx/pull/1267)
* Cleanup solution and test projects [#1282](https://github.com/microsoft/testfx/pull/1282)
* Cleanup on MSTest.CoreAdapter.UnitTests [#1257](https://github.com/microsoft/testfx/pull/1257)
* Unwrap real exception from TargetInvocationException [#1254](https://github.com/microsoft/testfx/pull/1254)
* Convert MSTest.CoreAdapter.Unit.Tests to use new test framework [#1245](https://github.com/microsoft/testfx/pull/1245)
* Revert CallerArgumentExpression attribute changes [#1251](https://github.com/microsoft/testfx/pull/1251)
* Do not fail generate release task notes when skipping
* Display full packages folder
* Discard auto PRs in write-release-notes.ps1 [#1173](https://github.com/microsoft/testfx/pull/1173)
* Split Assert class per group of feature [#1238](https://github.com/microsoft/testfx/pull/1238)
* Improve assembly versions and available metadata [#1231](https://github.com/microsoft/testfx/pull/1231)
* More project/files simplification for PlatformServices [#1221](https://github.com/microsoft/testfx/pull/1221)
* Projects cleanup [#1219](https://github.com/microsoft/testfx/pull/1219)
* Factorize out some project properties [#1217](https://github.com/microsoft/testfx/pull/1217)
* Find TP package version using Versions.props [#1211](https://github.com/microsoft/testfx/pull/1211)
* Simplify Link references in csproj
* Review compiler directives [#1203](https://github.com/microsoft/testfx/pull/1203)
* Ignore commit 4bb533 from revision logs
* Use newer C# syntaxes [#1200](https://github.com/microsoft/testfx/pull/1200)
* Ignore commit "Define and apply field naming conventions"
* Ignore convert to file-scoped namespace revision
* Convert to file-scoped namespaces [#1197](https://github.com/microsoft/testfx/pull/1197)
* Target .NET 6 instead of .NET 5 [#1196](https://github.com/microsoft/testfx/pull/1196)
* Prefer specific tfm over generic ones [#1192](https://github.com/microsoft/testfx/pull/1192)
* Simplify projects dependencies and files [#1193](https://github.com/microsoft/testfx/pull/1193)
* Target netstandard2.0 as minimal netstandard [#1194](https://github.com/microsoft/testfx/pull/1194)
* Simplify UWP projects [#1191](https://github.com/microsoft/testfx/pull/1191)
* Make private fields readonly when possible [#1188](https://github.com/microsoft/testfx/pull/1188)
* Favor inline initialization over static ctor [#1189](https://github.com/microsoft/testfx/pull/1189)
* Mark exceptions with SerializableAttribute [#1186](https://github.com/microsoft/testfx/pull/1186)
* Apply modern C# features/syntaxes [#1183](https://github.com/microsoft/testfx/pull/1183)
* Rename MSTest.CoreAdapter into MSTest.TestAdapter [#1181](https://github.com/microsoft/testfx/pull/1181)
* Move test projects to SDK style [#1179](https://github.com/microsoft/testfx/pull/1179)

### Fixed

* Fix broken tests and refactor test API [#1352](https://github.com/microsoft/testfx/pull/1352)
* Fix issue causing null ref when test class has no namespace [#1283](https://github.com/microsoft/testfx/pull/1283)
* Fix localization path
* Fix .gitignore
* Fix included package [#1280](https://github.com/microsoft/testfx/pull/1280)
* Fix common.lib.ps1 to download latest patched SDKs [#1279](https://github.com/microsoft/testfx/pull/1279)
* Fix included package [#1280](https://github.com/microsoft/testfx/pull/1280)
* Fix common.lib.ps1 to download latest patched SDKs [#1279](https://github.com/microsoft/testfx/pull/1279)
* Fix broken unit tests
* Fix testasset of ComponentTests
* Fix some typos in test names
* Fix some typos
* Fix NuGet packages content + support netcoreapp3.1 [#1228](https://github.com/microsoft/testfx/pull/1228)
* Fix broken tests on main [#1265](https://github.com/microsoft/testfx/pull/1265)
* Fixed the case ignoring in AreEqual() with culture parameter [#1216](https://github.com/microsoft/testfx/pull/1216)
* Fix behavior for netcore TFMs [#1230](https://github.com/microsoft/testfx/pull/1230)
* Fixed package restore.

### Removed

* Remove class/assembly initialization messages from logs. [#1339](https://github.com/microsoft/testfx/pull/1339)
* Remove unexpected dll in target [#1308](https://github.com/microsoft/testfx/pull/1308)

### Artifacts

* MSTest: [3.0.0-preview-20221110-04](https://www.nuget.org/packages/MSTest/3.0.0-preview-20221110-04)
* MSTest.TestFramework: [3.0.0-preview-20221110-04](https://www.nuget.org/packages/MSTest.TestFramework/3.0.0-preview-20221110-04)
* MSTest.TestAdapter: [3.0.0-preview-20221110-04](https://www.nuget.org/packages/MSTest.TestAdapter/3.0.0-preview-20221110-04)

## <a name="2.3.0-preview-20220810-02" />[2.3.0-preview-20220810-02] 2022-08-10

A list of changes since last release are available [of v2.2.10...v2.3.0-preview-20220810-02](https://github.com/microsoft/testfx/compare/v2.2.10...v2.3.0-preview-20220810-02)

### Added

* [Add whitespace editorconfig and run dotnet format whitespace](https://github.com/microsoft/testfx/pull/1090)
* [Adding Microsoft SECURITY.MD](https://github.com/microsoft/testfx/pull/1109)

### Changed

* [Better messages for XXXInitialize and XXXCleanup](https://github.com/microsoft/testfx/pull/1147)
* [TestResults folder names are now cross platform compatible, as per #678](https://github.com/microsoft/testfx/pull/1119)
* Bumped up version to 2.3.0
* [Assert failure messages](https://github.com/microsoft/testfx/pull/1172)
* [Ensure assertions do not fail with FormatException](https://github.com/microsoft/testfx/pull/1126)
* [Prevent format exceptions when parameters array is empty](https://github.com/microsoft/testfx/pull/1124)

### Fixed

* [Fixed issues with SDK style projects.](https://github.com/microsoft/testfx/pull/1171)

### Removed

* [Remove unused classes](https://github.com/microsoft/testfx/pull/1089)

### Artifacts

* MSTest: [2.3.0-preview-20220810-02](https://www.nuget.org/packages/MSTest/2.3.0-preview-20220810-02)
* MSTest.TestFramework: [2.3.0-preview-20220810-02](https://www.nuget.org/packages/MSTest.TestFramework/2.3.0-preview-20220810-02)
* MSTest.TestAdapter: [2.3.0-preview-20220810-02](https://www.nuget.org/packages/MSTest.TestAdapter/2.3.0-preview-20220810-02)

## <a name="2.2.10" />[2.2.10] - 2022-04-26

A list of changes since last release are available [of v2.2.10-preview-20220414-01...v2.2.10](https://github.com/microsoft/testfx/compare/v2.2.10-preview-20220414-01...v2.2.10)

### Added

* [Added more fail paths for data serialization.](https://github.com/microsoft/testfx/pull/1084)
* [Added MSTest meta-package.](https://github.com/microsoft/testfx/pull/1076)
* [Static init of StackTraceHelper.typesToBeExcluded](https://github.com/microsoft/testfx/pull/1055)

### Changed

* [Update description of the Nuget packages](https://github.com/microsoft/testfx/pull/981)
* [Converted files to utf-8 so they can be diffed.](https://github.com/microsoft/testfx/pull/1070)
* [Run dotnet format whitespace](https://github.com/microsoft/testfx/pull/1085)

### Fixed

* [Test execution bugs in specific TFMs addressed.](https://github.com/microsoft/testfx/pull/1071)

### Artifacts

* MSTest: [2.2.10](https://www.nuget.org/packages/MSTest/2.2.10)
* MSTest.TestFramework: [2.2.10](https://www.nuget.org/packages/MSTest.TestFramework/2.2.10)
* MSTest.TestAdapter: [2.2.10](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.10)

## <a name="2.2.10-preview-20220414-01" />[2.2.10-preview-20220414-01] - 2022-04-14

### Fixed

* [Fix write conflicts in parallel output](https://github.com/microsoft/testfx/pull/1068)
* [Fixed test run executable files.](https://github.com/microsoft/testfx/pull/1064)
* [\[UITestMethod\] should invoke test method with null](https://github.com/microsoft/testfx/pull/1045)

### Artifacts

* MSTest.TestFramework: [2.2.10-preview-20220414-01](https://www.nuget.org/packages/MSTest.TestFramework/2.2.10-preview-20220414-01)
* MSTest.TestAdapter: [2.2.10-preview-20220414-01](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.10-preview-20220414-01)

## <a name="2.2.9" />[2.2.9] 2022-04-08

A list of changes since last release are available [of v2.2.8...v2.2.9](https://github.com/microsoft/testfx/compare/v2.2.8...v2.2.9)

### Parallel output

> 🙇 Shout out to @SimonCropp, for bringing this functionality to XUnit in his <https://github.com/SimonCropp/XunitContext> project. And being an inspiration for implementing this.

MSTest 2.2.9 captures all Console output and attaches it to the correct test, even if you are running tests in parallel. This output is captured from your test code as well as from the tested code. And it requires no special setup.

#### Before

In 2.2.8, test output is scattered among tests, in our example, one unlucky test gets all the output of other tests just mixed together:

![image](https://user-images.githubusercontent.com/5735905/162252520-0572d932-c798-4b7e-8961-44f39b5a32b9.png)

#### After

With 2.2.9, each output is correctly attached to the test that produced it:

![image](https://user-images.githubusercontent.com/5735905/162252738-2dae4ff3-d7bf-473a-9304-66cf25510a89.png)
![image](https://user-images.githubusercontent.com/5735905/162252762-4304b9c0-1e60-4089-83e3-e8f341cb9329.png)

Also notice that we are also capturing debug, trace and error. And we are not awaiting the FastChild method, and the output is still assigned correctly.  [Souce code.](https://gist.github.com/nohwnd/2936753d94301d7991059660d1d63a8a)

#### Limitations

Due to the way that class and assembly initialize, and cleanup are invoked, their output will end up in the first test that run (or last for cleanup). This is unfortunately not easily fixable.

### Artifacts

* MSTest.TestFramework: [2.2.9](https://www.nuget.org/packages/MSTest.TestFramework/2.2.9)
* MSTest.TestAdapter: [2.2.9](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.9)

## <a name="2.2.8" />[2.2.8] - 2021-11-23

A list of changes since last release are available [of v2.2.7...v2.2.8](https://github.com/microsoft/testfx/compare/v2.2.7...v2.2.8)

### Added

* [Added internal versioning](https://github.com/microsoft/testfx/pull/1012)
* [Added 500ms overhead to parallel execution tests.](https://github.com/microsoft/testfx/pull/962)
* [Downgrade uwp](https://github.com/microsoft/testfx/pull/1008)
* [Add DoesNotReturnIf to Assert.IsTrue/Assert.IsFalse](https://github.com/microsoft/testfx/pull/1005)
* [Implement Class Cleanup Lifecycle selection](https://github.com/microsoft/testfx/pull/968)

### Changed

* Dependency version updates.
* [Added 500ms overhead to parallel execution tests.](https://github.com/microsoft/testfx/pull/962)
* [Updated to WindowsAppSDK 1.0.0 GA](https://github.com/microsoft/testfx/pull/1009)
* [Updated to WindowsAppSDK 1.0.0-preview1](https://github.com/microsoft/testfx/pull/985)
* [Cherry-picking the changes from 2.2.7](https://github.com/microsoft/testfx/pull/958)

### Fixed

* [Fixed .nuspec files to mitigate NU5050 error.](https://github.com/microsoft/testfx/pull/1011)
* [Fix concurrent issues in DataSerializationHelper](https://github.com/microsoft/testfx/pull/998)
* [Fix for incorrect Microsoft.TestPlatform.AdapterUtilities.dll for net45 target (#980)](https://github.com/microsoft/testfx/pull/988)
* [CVE-2017-0247 fixed](https://github.com/microsoft/testfx/pull/976)

### Artifacts

* MSTest.TestFramework: [2.2.8](https://www.nuget.org/packages/MSTest.TestFramework/2.2.8)
* MSTest.TestAdapter: [2.2.8](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.8)

## <a name="2.2.7" />[2.2.7] - 2021-09-03

A list of changes since last release are available [of v2.2.6...v2.2.7](https://github.com/microsoft/testfx/compare/v2.2.6...v2.2.7)

### Changed

* [Resolve dependencies from GAC](https://github.com/microsoft/testfx/pull/951)

### Fixed

* [Fixed missing strong-name and Authenticode signatures](https://github.com/microsoft/testfx/pull/956)

### Artifacts

* MSTest.TestFramework: [2.2.7](https://www.nuget.org/packages/MSTest.TestFramework/2.2.7)
* MSTest.TestAdapter: [2.2.7](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.7)

## <a name="2.2.6" />[2.2.6] - 2021-08-25

A list of changes since last release are available [of v2.2.5...v2.2.6](https://github.com/microsoft/testfx/compare/v2.2.5...v2.2.6)

### Changed

* [Enable internal testclass discovery (#937)](https://github.com/microsoft/testfx/pull/944)
* Allow opting-out of ITestDataSource test discovery.

### Fixed

* [Fix DateTime looses significant digits in DynamicData (#875)](https://github.com/microsoft/testfx/pull/907)

### Artifacts

* MSTest.TestFramework: [2.2.6](https://www.nuget.org/packages/MSTest.TestFramework/2.2.6)
* MSTest.TestAdapter: [2.2.6](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.6)

## <a name="2.2.5" />[2.2.5] - 2021-06-28

A list of changes since last release are available [of v2.2.4...v2.2.5](https://github.com/microsoft/testfx/compare/v2.2.4...v2.2.5)

### Added

* [Added missing framework references for WinUI](https://github.com/microsoft/testfx/pull/890)

### Changed

* [Upgraded winui to 0.8.0](https://github.com/microsoft/testfx/pull/888)
* [Replaced license file with an expression.](https://github.com/microsoft/testfx/pull/846)

### Fixed

* [Fixes #799 by testing logged messages against "null or whitespace" instead of "null or empty"](https://github.com/microsoft/testfx/pull/892)
* [Fixed a bug in `ITestDataSource` data deserialization](https://github.com/microsoft/testfx/pull/864)
* [Fixed DataSource deserialization.](https://github.com/microsoft/testfx/pull/859)
* [Fixed a serialization issue with DataRows.](https://github.com/microsoft/testfx/pull/847)

### Artifacts

* MSTest.TestFramework: [2.2.5](https://www.nuget.org/packages/MSTest.TestFramework/2.2.5)
* MSTest.TestAdapter: [2.2.5](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.5)

## <a name="2.2.4" />[2.2.4] - 2021-05-25

A list of changes since last release are available [of 0b95a26282eae17f896d732381e5c77b9a603382...v2.2.4](https://github.com/microsoft/testfx/compare/0b95a26282eae17f896d732381e5c77b9a603382...v2.2.4)

### Artifacts

* MSTest.TestFramework: [2.2.4](https://www.nuget.org/packages/MSTest.TestFramework/2.2.4)
* MSTest.TestAdapter: [2.2.4](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.4)

## <a name="2.2.4-preview-20210331-02" />[2.2.4-preview-20210331-02] - 2021-04-02

A list of changes since last release are available [of v2.2.3...v2.2.4-preview-20210331-02](https://github.com/microsoft/testfx/compare/v2.2.3...v2.2.4-preview-20210331-02)

### Added

* [Added basic WinUI3 support.](https://github.com/microsoft/testfx/pull/782)

### Changed

* [Some code clean-up and refactoring](https://github.com/microsoft/testfx/pull/800)

### Fixed

* [Fix StackOverflowException in StringAssert.DoesNotMatch](https://github.com/microsoft/testfx/pull/806)
* [MSBuild scripts fixed.](https://github.com/microsoft/testfx/pull/801)

### Artifacts

* MSTest.TestFramework: [2.2.4-preview-20210331-02](https://www.nuget.org/packages/MSTest.TestFramework/2.2.4-preview-20210331-02)
* MSTest.TestAdapter: [2.2.4-preview-20210331-02](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.4-preview-20210331-02)

## <a name="2.2.3" />[2.2.3] - 2021-03-16

A list of changes since last release are available [of v2.2.2...v2.2.3](https://github.com/microsoft/testfx/compare/v2.2.2...v2.2.3)

### Added

* [Added missing library to the NuGet package.](https://github.com/microsoft/testfx/pull/798)

### Artifacts

* MSTest.TestFramework: [2.2.3](https://www.nuget.org/packages/MSTest.TestFramework/2.2.3)
* MSTest.TestAdapter: [2.2.3](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.3)

## <a name="2.2.2" />[2.2.2] - 2021-03-15

A list of changes since last release are available [of v2.2.1...v2.2.2](https://github.com/microsoft/testfx/compare/v2.2.1...v2.2.2)

### Added

* [Missing assembly added to TestAdapter package](https://github.com/microsoft/testfx/pull/796)

### Fixed

* [NuGet package dependencies fixed.](https://github.com/microsoft/testfx/pull/797)
* [Unit test display name issue fixed.](https://github.com/microsoft/testfx/pull/795)
* [Fix infinite iteration in Matches method](https://github.com/microsoft/testfx/pull/792)

### Artifacts

* MSTest.TestFramework: [2.2.2](https://www.nuget.org/packages/MSTest.TestFramework/2.2.2)
* MSTest.TestAdapter: [2.2.2](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.2)

## <a name="2.2.1" />[2.2.1] - 2021-03-01

A list of changes since last release are available [of v2.2.0-preview-20210115-03...v2.2.1](https://github.com/microsoft/testfx/compare/v2.2.0-preview-20210115-03...v2.2.1)

### Added

* [Merge parameters safely](https://github.com/microsoft/testfx/pull/778)
* [Merge settings safely](https://github.com/microsoft/testfx/pull/771)

### Changed

* [Prepend MSTest to log messages, without formatting](https://github.com/microsoft/testfx/pull/785)
* [TestPlatform version updated to v16.9.1](https://github.com/microsoft/testfx/pull/784)
* [Forward logs to EqtTrace on netcore](https://github.com/microsoft/testfx/pull/776)
* [ManagedNames impl. refactored.](https://github.com/microsoft/testfx/pull/766)

### Fixed

* [Fixed concurrency issues in the TypeCache class.](https://github.com/microsoft/testfx/pull/758)

### Removed

* [WIP: Remove .txt extension from LICENSE file](https://github.com/microsoft/testfx/pull/781)

### Artifacts

* MSTest.TestFramework: [2.2.1](https://www.nuget.org/packages/MSTest.TestFramework/2.2.1)
* MSTest.TestAdapter: [2.2.1](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.1)

## <a name="2.2.0-preview-20210115-03" />[2.2.0-preview-20210115-03] - 2021-01-20

A list of changes since last release are available [of v2.2.0-preview-20201126-03...v2.2.0-preview-20210115-03](https://github.com/microsoft/testfx/compare/v2.2.0-preview-20201126-03...v2.2.0-preview-20210115-03)

### Changed

* [Updates](https://github.com/microsoft/testfx/pull/755)
* [Refactored `TypesToLoadAttribute` into `TestExtensionTypesAttribute`](https://github.com/microsoft/testfx/pull/754)

### Fixed

* [Fixing pdb2pdb package](https://github.com/microsoft/testfx/pull/760)
* [Fixing nugets](https://github.com/microsoft/testfx/pull/759)
* [Fixed TypesToLoadAttribute compatibility](https://github.com/microsoft/testfx/pull/753)
* [BugFix: WorkItemAttribute not extracted](https://github.com/microsoft/testfx/pull/749)
* [Pdb2Pbp path fix](https://github.com/microsoft/testfx/pull/761)

### Removed

* [Removed unnecessary whitespace](https://github.com/microsoft/testfx/pull/752)
* [Removed MyGet references from README.md](https://github.com/microsoft/testfx/pull/751)

### Artifacts

* MSTest.TestFramework: [2.2.0-preview-20210115-03](https://www.nuget.org/packages/MSTest.TestFramework/2.2.0-preview-20210115-03)
* MSTest.TestAdapter: [2.2.0-preview-20210115-03](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.0-preview-20210115-03)

## <a name="2.2.0-preview-20201126-03" />[2.2.0-preview-20201126-03] - 2020-11-26

A list of changes since last release are available [of v2.1.2...v2.2.0-preview-20201126-03](https://github.com/microsoft/testfx/compare/v2.1.2...v2.2.0-preview-20201126-03)

### Added

* [Added support for ManagedType and ManagedClass](https://github.com/microsoft/testfx/pull/737)
* [Add nullable-annotated Assert.IsNotNull](https://github.com/microsoft/testfx/pull/744)
* [Add support to treat class/assembly warnings as errors](https://github.com/microsoft/testfx/pull/717)
* [Added StringComparison to StringAssert Contains(), EndsWith(), and StartsWith()](https://github.com/microsoft/testfx/pull/691)

### Changed

* [Replaced deprecated certificate](https://github.com/microsoft/testfx/pull/742)
* [Assert.IsTrue() & False() to handle nullable bools](https://github.com/microsoft/testfx/pull/690)

### Fixed

* [Fix XML doc comments (code -> c)](https://github.com/microsoft/testfx/pull/730)
* [Fix null ref bug when base class cleanup fails when there is no derived class cleanup method](https://github.com/microsoft/testfx/pull/716)

### Removed

* [Load specific types from adapter](https://github.com/microsoft/testfx/pull/746)

### Artifacts

* MSTest.TestFramework: [2.2.0-preview-20201126-03](https://www.nuget.org/packages/MSTest.TestFramework/2.2.0-preview-20201126-03)
* MSTest.TestAdapter: [2.2.0-preview-20201126-03](https://www.nuget.org/packages/MSTest.TestAdapter/2.2.0-preview-20201126-03)

## <a name="2.1.2" />[2.1.2] - 2020-06-08

A list of changes since last release are available [of v2.1.1...v2.1.2](https://github.com/microsoft/testfx/compare/v2.1.1...v2.1.2)

### Changed

* [Set IsClassInitializeExecuted=true after base class init to avoid repeated class init calls](https://github.com/microsoft/testfx/pull/705)
* [Change NuGet package to use `None` ItemGroup to copy files to output directory](https://github.com/microsoft/testfx/pull/703)
* [Improve CollectionAssert.Are*Equal docs (#711)](https://github.com/microsoft/testfx/pull/712)
* [enhance documentation on when the TestCleanup is executed](https://github.com/microsoft/testfx/pull/709)
* [Make AssemblyCleanup/ClassCleanup execute even if Initialize fails.](https://github.com/microsoft/testfx/pull/696)

### Fixed

* [Fixed documentation for the TestMethodAttribute](https://github.com/microsoft/testfx/pull/715)

### Artifacts

* MSTest.TestFramework: [2.1.2](https://www.nuget.org/packages/MSTest.TestFramework/2.1.2)
* MSTest.TestAdapter: [2.1.2](https://www.nuget.org/packages/MSTest.TestAdapter/2.1.2)

## <a name="2.1.1" />[2.1.1] - 2020-04-01

A list of changes since last release are available [of v2.1.0...v2.1.1](https://github.com/microsoft/testfx/compare/v2.1.0...v2.1.1)

### Added

* [Add FSharp E2E test](https://github.com/microsoft/testfx/pull/683)
* [Create Write() in TestContext](https://github.com/microsoft/testfx/pull/686)

### Changed

* [switch arguments for expected and actual in Assert.AreEquals in multiple tests](https://github.com/microsoft/testfx/pull/685)

### Fixed

* [fix blog link](https://github.com/microsoft/testfx/pull/677)
* [Spelling / conventions and grammar fixes](https://github.com/microsoft/testfx/pull/688)

### Removed

* [remove unused usings](https://github.com/microsoft/testfx/pull/694)

### Artifacts

* MSTest.TestFramework: [2.1.1](https://www.nuget.org/packages/MSTest.TestFramework/2.1.1)
* MSTest.TestAdapter: [2.1.1](https://www.nuget.org/packages/MSTest.TestAdapter/2.1.1)

## <a name="2.1.0" />[2.1.0] - 2020-02-03

A list of changes since last release are available [of v2.1.0-beta2...v2.1.0](https://github.com/microsoft/testfx/compare/v2.1.0-beta2...v2.1.0)

### Changed

* [Record test start/end events for data driven tests](https://github.com/microsoft/testfx/pull/631)

### Fixed

* [Fix parameters in tests](https://github.com/microsoft/testfx/pull/680)
* [Fix bugs in parent class init/cleanup logic](https://github.com/microsoft/testfx/pull/660)

### Artifacts

* MSTest.TestFramework: [2.1.0](https://www.nuget.org/packages/MSTest.TestFramework/2.1.0)
* MSTest.TestAdapter: [2.1.0](https://www.nuget.org/packages/MSTest.TestAdapter/2.1.0)

## <a name="2.1.0-beta2" />[2.1.0-beta2] - 2019-12-18

A list of changes since last release are available [of v2.1.0-beta...v2.1.0-beta2](https://github.com/microsoft/testfx/compare/v2.1.0-beta...v2.1.0-beta2)

### Changed

* [Friendly test names](https://github.com/microsoft/testfx/pull/466)

### Artifacts

* MSTest.TestFramework: [2.1.0-beta2](https://www.nuget.org/packages/MSTest.TestFramework/2.1.0-beta2)
* MSTest.TestAdapter: [2.1.0-beta2](https://www.nuget.org/packages/MSTest.TestAdapter/2.1.0-beta2)

## <a name="2.1.0-beta" />[2.1.0-beta] - 2019-11-28

A list of changes since last release are available [of v2.0.0...v2.1.0-beta](https://github.com/microsoft/testfx/compare/v2.0.0...v2.1.0-beta)

### Fixed

* [Fix incompatibility between multiple versions of mstest adapter present in a solution](https://github.com/Microsoft/testfx/pull/659)
* [Build script fix to work with VS2019](https://github.com/Microsoft/testfx/pull/641)

### Artifacts

* MSTest.TestFramework: [2.1.0-beta](https://www.nuget.org/packages/MSTest.TestFramework/2.1.0-beta)
* MSTest.TestAdapter: [2.1.0-beta](https://www.nuget.org/packages/MSTest.TestAdapter/2.1.0-beta)

## <a name="2.0.0" />[2.0.0] 2019-09-03

A list of changes since last release are available [of v2.0.0-beta4...v2.0.0](https://github.com/microsoft/testfx/compare/v2.0.0-beta4...v2.0.0)

### Added

* [Implemented 'AddResultFile' for NetCore TestContext](https://github.com/Microsoft/testfx/pull/609)
* [Implemented Initialize Inheritance for ClassInitialize attribute](https://github.com/Microsoft/testfx/issues/577)

### Changed

* [Apply TestCategory from derived class on inherited test methods](https://github.com/Microsoft/testfx/issues/513)
* [Setting MapNotRunnableToFailed to true by default](https://github.com/Microsoft/testfx/issues/610)
* [Datarow tests - support methods with optional parameters](https://github.com/Microsoft/testfx/pull/604)

### Fixed

* [Fixed IsNotInstanceOfType failing when objected being asserted on is null](https://github.com/Microsoft/testfx/issues/622)

### Artifacts

* MSTest.TestFramework: [2.0.0](https://www.nuget.org/packages/MSTest.TestFramework/2.0.0)
* MSTest.TestAdapter: [2.0.0](https://www.nuget.org/packages/MSTest.TestAdapter/2.0.0)

## <a name="2.0.0-beta4" />[2.0.0-beta4] - 2019-04-10

A list of changes since last release are available [of 2.0.0-beta2...v2.0.0-beta4](https://github.com/microsoft/testfx/compare/v2.0.0-beta2...v2.0.0-beta4)

### Changed

* [Deployment Item support in .NET Core](https://github.com/Microsoft/testfx/pull/565)
* [Support for CancellationTokenSource in TestContext to help in timeout scenario](https://github.com/Microsoft/testfx/pull/585)
* [Correcting error message when DynamicData doesn't have any data](https://github.com/Microsoft/testfx/issues/443)

### Artifacts

* MSTest.TestFramework: [2.0.0-beta4](https://www.nuget.org/packages/MSTest.TestFramework/2.0.0-beta4)
* MSTest.TestAdapter: [2.0.0-beta4](https://www.nuget.org/packages/MSTest.TestAdapter/2.0.0-beta4)

## <a name="2.0.0-beta2" />[2.0.0-beta2] - 2019-02-15

A list of changes since last release are available [of 1.4.0...2.0.0-beta2](https://github.com/microsoft/testfx/compare/1.4.0...v2.0.0-beta2)

### Changed

* (BREAKING CHANGE) [TestContext Properties type fixed to be IDictionary](https://github.com/Microsoft/testfx/pull/563)
* [Base class data rows should not be executed](https://github.com/Microsoft/testfx/pull/546)
* [Setting option for marking not runnable tests as failed](https://github.com/Microsoft/testfx/pull/524)

### Artifacts

* MSTest.TestFramework: [2.0.0-beta2](https://www.nuget.org/packages/MSTest.TestFramework/2.0.0-beta2)
* MSTest.TestAdapter: [2.0.0-beta2](https://www.nuget.org/packages/MSTest.TestAdapter/2.0.0-beta2)

## <a name="1.4.0" />[1.4.0] - 2018-11-26

A list of changes since last release are available [of 1.4.0-beta...1.4.0](https://github.com/microsoft/testfx/compare/v1.4.0-beta...1.4.0)

### Added

* [Added new runsettings configuration to deploy all files from test source location i.e. DeployTestSourceDependencies](https://github.com/Microsoft/testfx/pull/391) [enhancement]

### Changed

* (BREAKING CHANGE) [Description, WorkItem, CssIteration, CssProjectStructure Attributes will not be treated as traits](https://github.com/Microsoft/testfx/pull/482)
* [Allow test methods returning Task to run without suppling async keyword](https://github.com/Microsoft/testfx/pull/510) [Contributed by [Paul Spangler](https://github.com/spanglerco)]

### Removed

* [Removed Test discovery warnings in Test Output pane](https://github.com/Microsoft/testfx/pull/480) [Contributed by [Carlos Parra](https://github.com/parrainc)]

### Artifacts

* MSTest.TestFramework: [1.4.0](https://www.nuget.org/packages/MSTest.TestFramework/1.4.0)
* MSTest.TestAdapter: [1.4.0](https://www.nuget.org/packages/MSTest.TestAdapter/1.4.0)

## <a name="1.4.0-beta" />[1.4.0-beta] 2018-10-17

A list of changes since last release are available [of 1.3.2...1.4.0-beta](https://github.com/microsoft/testfx/compare/v1.3.2...v1.4.0-beta)

### Added

* [Adding appropriate error message for TestMethods expecting parameters but parameters not provided](https://github.com/Microsoft/testfx/pull/457)

### Changed

* [Enabling Tfs properties in test context object](https://github.com/Microsoft/testfx/pull/472) [enhancement]
* [Description, WorkItem, CssIteration, CssProjectStructure Attributes should not be treated as traits](https://github.com/Microsoft/testfx/pull/482)

### Artifacts

* MSTest.TestFramework: [1.4.0-beta](https://www.nuget.org/packages/MSTest.TestFramework/1.4.0-beta)
* MSTest.TestAdapter: [1.4.0-beta](https://www.nuget.org/packages/MSTest.TestAdapter/1.4.0-beta)

## <a name="1.3.2" />[1.3.2] - 2018-06-06

A list of changes since last release are available [of v1.3.1...v1.3.2](https://github.com/microsoft/testfx/compare/v1.3.1...v1.3.2)

### Changed

* [Hierarchical view support for data-driven tests](https://github.com/Microsoft/testfx/pull/417)

### Artifacts

* MSTest.TestFramework: [1.3.2](https://www.nuget.org/packages/MSTest.TestFramework/1.3.2)
* MSTest.TestAdapter: [1.3.2](https://www.nuget.org/packages/MSTest.TestAdapter/1.3.2)

## <a name="1.3.1" />[1.3.1] - 2018-05-25

A list of changes since last release are available [of v1.3.0...v1.3.1](https://github.com/microsoft/testfx/compare/v1.3.0...v1.3.1)

### Changed

* [AppDomain creation should honor runsettings](https://github.com/Microsoft/testfx/pull/427)
* [Don't delete resource folder while clean/rebuild](https://github.com/Microsoft/testfx/pull/424)

### Artifacts

* MSTest.TestFramework: [1.3.1](https://www.nuget.org/packages/MSTest.TestFramework/1.3.1)
* MSTest.TestAdapter: [1.3.1](https://www.nuget.org/packages/MSTest.TestAdapter/1.3.1)

## <a name="1.3.0" />[1.3.0] - 2018-05-11

A list of changes since last release are available [of v1.2.1...v1.3.0](https://github.com/microsoft/testfx/compare/v1.2.1...v1.3.0)

### Changed

* [Run Class Cleanup in sync with Class Initialize](https://github.com/Microsoft/testfx/pull/372)
* [TestTimeout configurable via RunSettings](https://github.com/Microsoft/testfx/pull/403) [enhancement]
* [Consistent behavior of GenericParameterHelper's while running and debugging](https://github.com/Microsoft/testfx/issues/362) [Contributed by [walterlv](https://github.com/walterlv)]
* [Customize display name for DynamicDataAttribute](https://github.com/Microsoft/testfx/pull/373) [Contributed by [Brad Stoney](https://github.com/bstoney)] [enhancement]

### Fixed

* [Fix incompatibility between multiple versions of mstest adapter present in a solution](https://github.com/Microsoft/testfx/pull/404)
* [Fix multiple results not returning for custom TestMethod](https://github.com/Microsoft/testfx/pull/363) [Contributed by [Cédric Bignon](https://github.com/bignoncedric)]
* [Fix to show right error message on assembly load exception during test run](https://github.com/Microsoft/testfx/issues/395)

### Artifacts

* MSTest.TestFramework: [1.3.0](https://www.nuget.org/packages/MSTest.TestFramework/1.3.0)
* MSTest.TestAdapter: [1.3.0](https://www.nuget.org/packages/MSTest.TestAdapter/1.3.0)

## <a name="1.3.0-beta2" />[1.3.0-beta2] - 2018-01-15

A list of changes since last release are available [of v1.2.0...v1.3.0-beta2](https://github.com/microsoft/testfx/compare/v1.2.0...v1.3.0-beta2)

### Added

* [Add information about which assembly failed to discover test](https://github.com/Microsoft/testfx/pull/299) [Contributed by [Andrey Kurdyumov](https://github.com/kant2002)]
* [Adding warning message for vsmdi file](https://github.com/Microsoft/testfx/issues/61)
* [Add missing Microsoft.Internal.TestPlatform.ObjectModel](https://github.com/Microsoft/testfx/pull/301) [Contributed by [Andrey Kurdyumov](https://github.com/kant2002)]

### Changed

* [Update File version for adapter and framework dlls](https://github.com/Microsoft/testfx/issues/268)
* [In-Assembly Parallel Feature](https://github.com/Microsoft/testfx/pull/296)

### Fixed

* [Fixing Key collision for test run parameters](https://github.com/Microsoft/testfx/issues/298)
* [Fix for csv x64 scenario](https://github.com/Microsoft/testfx/issues/325)
* [DataRow DisplayName Fix in .Net framework](https://github.com/Microsoft/testfx/issues/284)

### Artifacts

* MSTest.TestFramework: [1.3.0-beta2](https://www.nuget.org/packages/MSTest.TestFramework/1.3.0-beta2)
* MSTest.TestAdapter: [1.3.0-beta2](https://www.nuget.org/packages/MSTest.TestAdapter/1.3.0-beta2)

## <a name="1.2.1" />[1.2.1] - 2018-04-05

### Changed

* [Don't call Class Cleanup if Class Init not called](https://github.com/Microsoft/testfx/pull/372)

### Removed

* [Fixing Key collision for test run parameters](https://github.com/Microsoft/testfx/pull/328)
* [Fix masking assembly load failure error message](https://github.com/Microsoft/testfx/pull/382)
* [Fix UWP tests discovery](https://github.com/Microsoft/testfx/pull/332)

### Artifacts

* MSTest.TestFramework: [1.2.1](https://www.nuget.org/packages/MSTest.TestFramework/1.2.1)
* MSTest.TestAdapter: [1.2.1](https://www.nuget.org/packages/MSTest.TestAdapter/1.2.1)

## <a name="1.2.0" />[1.2.0] - 2017-10-11

A list of changes since last release are available [of v1.2.0-beta3...v1.2.0](https://github.com/microsoft/testfx/compare/v1.2.0-beta3...v1.2.0)

### Added

* [Adding support for DiaNavigation in UWP test adapter](https://github.com/Microsoft/testfx/pull/258)
* [Adding filtering support at discovery](https://github.com/Microsoft/testfx/pull/271)
* [DataSourceAttribute Implementation](https://github.com/Microsoft/testfx/pull/238)

### Changed

* [Improve handling of Assert.Inconclusive](https://github.com/Microsoft/testfx/pull/277)
* [Arguments order for ArgumentException](https://github.com/Microsoft/testfx/pull/262)

### Artifacts

* MSTest.TestFramework: [1.2.0](https://www.nuget.org/packages/MSTest.TestFramework/1.2.0)
* MSTest.TestAdapter: [1.2.0](https://www.nuget.org/packages/MSTest.TestAdapter/1.2.0)

## <a name="1.2.0-beta3" />[1.2.0-beta3] - 2017-08-09

A list of changes since last release are available [of v1.2.0-beta...v1.2.0-beta3](https://github.com/microsoft/testfx/compare/v1.2.0-beta...v1.2.0-beta3)

### Added

* [Added Mapping for TestOutcome.None to the UnitTestOutcome Enum to achieve NotExecuted behaviour in VSTS](https://github.com/Microsoft/testfx/issues/217) [Contributed By [Irguzhav](https://github.com/irguzhav)] [enhancement]

### Changed

* [All the Assert constructor's has been made private and the classes sealed](https://github.com/Microsoft/testfx/issues/223)
* [Adapter is not sending TestCategory traits in Testcase object to Testhost](https://github.com/Microsoft/testfx/issues/189)
* [TestMethod failures masked by TestCleanUp exceptions](https://github.com/Microsoft/testfx/issues/58)
* [Multiple copies added for same test on running multiple times in IntelliTest](https://github.com/Microsoft/testfx/issues/92)

### Artifacts

* MSTest.TestFramework: [1.2.0-beta3](https://www.nuget.org/packages/MSTest.TestFramework/1.2.0-beta3)
* MSTest.TestAdapter: [1.2.0-beta3](https://www.nuget.org/packages/MSTest.TestAdapter/1.2.0-beta3)

## <a name="1.2.0-beta" />[1.2.0-beta] - 2017-06-29

A list of changes since last release are available [of v1.1.18...v1.2.0-beta](https://github.com/microsoft/testfx/compare/v1.1.18...v1.2.0-beta)

### Changed

* [Support for Dynamic Data Attribute](https://github.com/Microsoft/testfx/issues/141) [extensibility]
* [Make discovering test methods from base classes defined in another assembly the default](https://github.com/Microsoft/testfx/issues/164) [enhancement]
* [CollectSourceInformation awareness to query source information](https://github.com/Microsoft/testfx/issues/119) [enhancement]

### Artifacts

* MSTest.TestFramework: [1.2.0-beta](https://www.nuget.org/packages/MSTest.TestFramework/1.2.0-beta)
* MSTest.TestAdapter: [1.2.0-beta](https://www.nuget.org/packages/MSTest.TestAdapter/1.2.0-beta)

## <a name="1.1.18" />[1.1.18] - 2017-06-01

A list of changes since last release are available [of v1.1.17...v1.1.18](https://github.com/microsoft/testfx/compare/v1.1.17...v1.1.18)

### Changed

* [Ability to provide a reason for Ignored tests](https://github.com/Microsoft/testfx/issues/126) [enhancement]
* [VB unit test project templates that ship in VS 2017 do not reference MSTest V2 nuget packages](https://github.com/Microsoft/testfx/issues/132) [enhancement]
* [Assert.IsInstanceOf passes on value null](https://github.com/Microsoft/testfx/issues/178) [Contributed By [LarsCelie](https://github.com/larscelie)]
* [Test methods in a base class defined in a different assembly are not navigable in Test Explorer](https://github.com/Microsoft/testfx/issues/163) [Contributed By [ajryan](https://github.com/ajryan)]
* [Enable MSTest framework based tests targeting .NET Core to be run and debugged from within VSCode](https://github.com/Microsoft/testfx/issues/182)
* [Web project templates that ship in VS 2017 do not reference MSTest V2 nuget packages](https://github.com/Microsoft/testfx/issues/167)

### Artifacts

* MSTest.TestFramework: [1.1.18](https://www.nuget.org/packages/MSTest.TestFramework/1.1.18)
* MSTest.TestAdapter: [1.1.18](https://www.nuget.org/packages/MSTest.TestAdapter/1.1.18)

## <a name="1.1.17" />[1.1.17] - 2017-04-21

A list of changes since last release are available [of v1.1.14...v1.1.17](https://github.com/microsoft/testfx/compare/v1.1.14...v1.1.17)

### Changed

* [Console.WriteLine support for .NetCore Projects](https://github.com/Microsoft/testfx/issues/18) [enhancement]
* [Inheritance support for base classes that resides in different assemblies](https://github.com/Microsoft/testfx/issues/23) [enhancement]
* [TestContext.Writeline does not output messages](https://github.com/Microsoft/testfx/issues/120)
* [Logger.LogMessage logs a message mutliple times](https://github.com/Microsoft/testfx/issues/114)
* [TestContext.CurrentTestOutcome is always InProgress in the TestCleanup method](https://github.com/Microsoft/testfx/issues/89)
* [An inconclusive in a test initialize fails the test if it has an ExpectedException](https://github.com/Microsoft/testfx/issues/136)

### Artifacts

* MSTest.TestFramework: [1.1.17](https://www.nuget.org/packages/MSTest.TestFramework/1.1.17)
* MSTest.TestAdapter: [1.1.17](https://www.nuget.org/packages/MSTest.TestAdapter/1.1.17)

## <a name="1.1.14" />[1.1.14] - 2017-03-31

A list of changes since last release are available [of v1.1.13...v1.1.14](https://github.com/microsoft/testfx/compare/v1.1.13...v1.1.14)

### Changed

* [Ability to add custom assertions](https://github.com/Microsoft/testfx/issues/116) [enhancement]

### Fixed

* [Problems with null in DataRow](https://github.com/Microsoft/testfx/issues/70)

### Artifacts

* MSTest.TestFramework: [1.1.14](https://www.nuget.org/packages/MSTest.TestFramework/1.1.14)
* MSTest.TestAdapter: [1.1.14](https://www.nuget.org/packages/MSTest.TestAdapter/1.1.14)

## <a name="1.1.13" />[1.1.13] - 2017-03-10

This is also the first release from GitHub and with source code building against Dev15 tooling.

### Changed

* [Tests with Deployment Item do not run](https://github.com/Microsoft/testfx/issues/91)
* [Run tests fail intermittently with a disconnected from server exception](https://github.com/Microsoft/testfx/issues/28)
* [Templates and Wizards vsix should be built with RC3 tooling](https://github.com/Microsoft/testfx/issues/77)

### Artifacts

* MSTest.TestFramework: [1.1.13](https://www.nuget.org/packages/MSTest.TestFramework/1.1.13)
* MSTest.TestAdapter: [1.1.13](https://www.nuget.org/packages/MSTest.TestAdapter/1.1.13)

## <a name="1.1.11" />[1.1.11] - 2017-02-17

Initial release.

### Artifacts

* MSTest.TestFramework: [1.1.11](https://www.nuget.org/packages/MSTest.TestFramework/1.1.11)
* MSTest.TestAdapter: [1.1.11](https://www.nuget.org/packages/MSTest.TestAdapter/1.1.11)
