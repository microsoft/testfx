# Analyzer rule policy: research and decisions

## Problem and contract

Review the analyzer rules already available to this repository, enable the
disabled rules that provide a useful and maintainable signal, and record why
other disabled rules remain off. This is a source-policy change only: it does
not add analyzers or change shipped product behavior.

The review covers every analyzer diagnostic explicitly disabled in the
repository's `.editorconfig` files, the SDK analyzer baseline and
MSTest-specific analysis mode, and all 146 CA rules disabled by default in the
pinned SDK's 320-rule CA catalog. It does not change compiler `CS####`
diagnostics: those are compiler warnings/errors, not analyzer rules.

## Research and experiments

### 2026-12-01: repository analyzer baseline

- `eng/Analyzers.props` enables .NET analyzers at `preview-recommended`, enforces
  code style during builds, and references Public API, Banned API, C# null-check,
  StyleCop, and Visual Studio threading analyzers.
- `test/Directory.Build.targets` selects MSTest analyzer `Recommended` mode.
  The root, `src`, `test`, `samples`, and focused subtree `.editorconfig` files
  add warning, suggestion, and suppression policy.
- Roslyn documents RS0041 and RS0057 as checks that public and internal members,
  respectively, do not expose oblivious reference types:
  [PublicApiAnalyzers rule reference](https://github.com/dotnet/dotnet/blob/main/src/roslyn/src/RoslynAnalyzers/PublicApiAnalyzers/Microsoft.CodeAnalysis.PublicApiAnalyzers.md).
- The solution enables nullable analysis globally and source projects track
  APIs. Requiring explicit nullable annotations on public and internal members
  is therefore consistent with the existing contract and analyzer setup.
- `IDE0370` is disabled at the root despite a target-specific `NoWarn` in
  `Directory.Build.props` for legacy TFMs. Enabling it globally would surface
  unnecessary null-forgiving operators on supported targets.
- The pinned SDK's initial build reported 8 IDE0370 diagnostics and 2 RS0057
  diagnostics on `ObjectPool<T>` constructors in the `netstandard2.0` MTP
  target. A subsequent full build with IDE0370 enabled reported 57
  CodeAnalysis errors across 28 distinct diagnostics, including many existing
  null-forgiving operators across source and test projects. RS0057 was
  disabled in that run; RS0041 produced no diagnostics.
- The IDE0370 count and spread are disproportionate to this focused policy
  change, so the rule remains disabled rather than causing repository-wide
  annotation churn. The RS0057 report remains limited to the generic
  `ObjectPool<T>` delegate-constructor signature despite nullable-enabled
  compilation; keep it disabled pending a minimal upstream reproducer.
- The pinned SDK's analyzer catalog marks CA2012, CA2014, and CA2254 as
  enabled by default (CA2012 and CA2254 at informational severity, CA2014 as a
  warning); the repo's `preview-recommended` analysis level already includes
  these rules. The Microsoft.CodeAnalysis.NetAnalyzers 10.0.403 catalog
  contains 320 CA rules, 146 disabled by default. CA2213 is disabled by
  default. A full build with CA2213 promoted to warning reported 13 distinct
  field sites (40 occurrences across target frameworks). The diagnostics
  include borrowed `TextWriter`/console state as well as owned synchronization
  and cancellation resources, so a warning cannot be applied mechanically.
  Selected suggestion severity to expose the ownership checks in IDEs without
  turning ambiguous ownership into a build failure.
- Warning-level probes of CA2000, CA2025, and CA1849 were run with
  `.\build.cmd -binaryLog`. CA2000 reported 45 distinct sites and CA2025 two
  sites. CA2000 spans ownership transfer and cleanup paths; CA2025's two sites
  are in code with explicit async lifetime coordination. CA1849 reported 13
  distinct synchronous-call sites across async code, including supported
  synchronous boundaries and framework compatibility paths. The combined
  warning probe failed with 41 build errors (CA1849) after the earlier
  CA2000/CA2025 probe failed with 152 errors. Kept CA2000 and CA2025
  unconfigured pending focused site-by-site review; enabled CA1849 as a
  suggestion so the useful async-over-sync signal is visible without blocking
  builds.

## Alternatives and decision

Enable RS0041 as a warning. Keep RS0057 and IDE0370 disabled: the former has an
observed nullable generic false positive, while the latter produces dozens of
existing findings across unrelated code. Keep API diagnostics out of
generated files and preserve the source-only client project's existing
explicit `NoWarn` list. Do not globally enable the remaining disabled
diagnostics: their current scopes, platform constraints, overlapping rules, or
low-value style changes make a blanket warning policy inappropriate. The
reasons below apply to this repository's current targets and conventions, not
as a claim that the diagnostics are invalid for every consumer.

| Disabled rule(s) | Decision and reason |
| --- | --- |
| `IDE0090` | Keep disabled. Target-typed `new` is a syntax preference, not a correctness rule; explicit type names improve clarity in constructors and nested expressions. The preference setting alone does not justify broad build diagnostics or churn. |
| `IDE0305` | Keep disabled. Collection-expression rewrites can change construction/collection semantics and must remain suitable for the repository's older target frameworks. The test tree only opts into the narrower `IDE0300` as a suggestion. |
| `IDE0320` | Suggestion, not a warning. SDK `12.0.100-alpha.1.26609.104` (Arcade update [#12932](https://github.com/microsoft/testfx/pull/12932)) reports this new "make anonymous function static" rule under `AnalysisLevel=preview-recommended`. Its CI builds failed with 254 distinct IDE0320 errors across 70 files before dependent projects compiled, and no other diagnostic. The rule mirrors the enforced `IDE0062` static-local-function policy, so keep it visible in IDEs, but adopting it is a repository-wide mechanical cleanup that does not belong in a dependency update. Promote it to a warning after that cleanup. |
| `IDE0370` | Keep disabled. The initial build found 8 diagnostics; the full build with it enabled found 57 CodeAnalysis errors across 28 distinct diagnostics in source and test projects. Enabling it repo-wide would create broad annotation-only churn. Reconsider after a targeted cleanup or once its findings can be scoped to a useful subset. |
| `CA1510` | Keep disabled globally. `ArgumentNullException.ThrowIfNull` is not uniformly available on the repository's legacy targets; using this rule across shared multi-targeted source would require target-specific implementation changes. |
| `CA1863` | Keep disabled. The existing `.editorconfig` rationale is that adopting `CompositeFormat` complicates multi-targeting. Revisit if the supported target set or shared compatibility helpers change. |
| `CA2012`, `CA2014`, `CA2254` | No new configuration is needed. The installed .NET analyzer catalog marks these enabled by default, and `AnalysisLevel=preview-recommended` is already active. They cover ValueTask correctness, stack allocation inside loops, and stable logging templates. |
| `CA2213` | Enable as a suggestion, not a warning. A warning-level probe reported 13 distinct sites (40 target-framework occurrences), including borrowed console/text-writer fields as well as disposable synchronization resources. Suggestion severity surfaces each ownership question without failing the build on ambiguous ownership. |
| `CA1849` | Enable as a suggestion. The warning-level probe found 13 distinct synchronous-call sites in async code, several at intentional synchronous or legacy-target boundaries. The rule is useful for future async code, but this baseline is not suitable for a build-breaking warning. |
| `CA2000`, `CA2025` | Leave at the SDK default for now. Warning-level probes found 45 and 2 distinct sites respectively, spanning ownership-transfer and async resource-lifetime paths. A site-by-site correctness review is needed before turning these into repository policy; the probe's nonzero build was not treated as proof that every diagnostic is a defect. |
| `MSTESTOBS` | Keep disabled. Obsolete members remain part of compatibility and analyzer self-test surfaces; warning on every internal use would conflate intentional compatibility coverage with consumer migration guidance. |
| `RS0041` | Enable as a warning. It prevents public API contracts from silently exposing oblivious reference types, consistent with nullable-enabled source and tracked APIs. The initial build found no violations. |
| `RS0057` | Keep disabled. The initial `netstandard2.0` build reported both `ObjectPool<T>` constructor signatures as oblivious, although nullable analysis is enabled and their factory returns non-nullable, class-constrained `T`. Treat this as a false positive rather than suppressing individual constructors; reconsider when the analyzer is fixed or a minimal reproducer demonstrates a real contract gap. |
| `SA1010` | Keep disabled while the cited [StyleCop bug](https://github.com/DotNetAnalyzers/StyleCopAnalyzers/issues/3687) remains applicable. |
| `SA1101` | Keep disabled because it requires `this.` qualification, contrary to the root `dotnet_style_qualification_* = false` conventions. |
| `SA1115`, `SA1117`, `SA1118`, `SA1143`, `SA1515`, `SA1108` | Keep disabled as build rules. These enforce line wrapping, comment spacing, or layout preferences rather than correctness and overlap with formatter/editor conventions. `SA1118` is only a suggestion in tests. |
| `SA1124` | Keep disabled. Region use is an organization preference; it has no correctness benefit and can be useful for grouping large API sections. |
| `SA1201`, `SA1202`, `SA1204` | Keep disabled as build rules. Member-order rules can separate related overloads or partial-type sections and create broad mechanical diffs. `SA1201` remains a suggestion in tests only. |
| `SA1308`, `SA1309` | Keep disabled because they reject meaningful prefixes and conflict directly with the repository's `_field` / `s_field` naming rules. |
| `SA1313` | Keep disabled. The repository has no parameter-name rule, and public parameter names are source-compatible named-argument surface; establishing this policy requires more than a StyleCop default. |
| `SA1315` | Keep disabled because `CA1725` already enforces base/override parameter-name matching. |
| `SA1402`, `SA1649` | Keep disabled. Requiring one type per file and matching the first type to the file name conflicts with colocated helper types, partial types, and generated/linked source layouts. |
| `SA1504` | Keep disabled because it conflicts with the configured expression-bodied-accessor preference (`IDE0027`). |
| `SA1611`, `SA1615`, `SA1600`, `SA1601`, `SA1602` | Keep disabled. Broad XML-documentation requirements overlap compiler documentation checks, include implementation details beyond the public contract, and are explicitly excluded in test/sample scopes. |
| `SA1633` | Keep disabled because `file_header_template` and `IDE0073` already govern headers. |
| `SA1653` | Keep disabled. Duplicate partial documentation is a narrow documentation-maintenance concern, not a useful repository-wide build gate without evidence of recurring defects. |
| `VSTHRD002` | Keep disabled globally. Synchronous waits occur at intentional synchronous host/adapter boundaries and in tests; the analyzer needs a scoped baseline to distinguish those from accidental blocking. |
| `VSTHRD003` | Keep disabled globally. Awaiting tasks from another component is common at the platform boundary; enabling it without a reviewed boundary-specific baseline risks noisy findings. |
| `VSTHRD105` | Keep disabled. Correct use of `TaskScheduler.Current` depends on the scheduling contract; a repository-wide warning would require manual review of each scheduler boundary. |
| `MSTESTEXP`, `TPEXP` | Keep disabled for in-repository usage. `Directory.Build.props` documents that the solution intentionally consumes experimental APIs for first-party integration and testing. |
| `AnalysisLevel=preview-recommended` | Keep the current SDK analyzer set. Moving to `preview-all` would activate a broad additional catalog, not a bounded set of diagnostics with demonstrated value; establish a candidate list and baseline before considering that change. |
| `MSTestAnalysisMode=Recommended` | Keep the in-repository test setting. Switching to `All` would enable extra MSTest diagnostics without first reviewing their behavior against this repository's own tests; consumer projects retain the package's separate default mode. |
| Test-only `CA1018`, `CA1707`, `CA1711`, `CA1816`, `CA1822`, `CA1852`, `CA1859`, `CA1861`, `CA2007`, `CA2201`, `CA3075`, `IDE0060` | Preserve `test/.editorconfig` suppressions. Test names intentionally use scenario separators; fixtures need instance members and inheritance; allocation/performance findings are not product concerns; test cases may intentionally throw reserved exceptions or exercise XML security boundaries; and unused parameters can be part of analyzer/test-framework shapes. `CA1822` remains enabled for source in `src/.editorconfig`. |
| Test-only `SA1311`, `SA1602`, `SA1300`, `SA1203`, `SA1009`, `SA1111`, `SA1414` | Preserve their narrow test suppressions. They concern member/enum naming or ordering and syntax/tuple formatting in test declarations, not production correctness. |
| Sample-only documentation rules, `CA2007`, `MSTEST0001` | Preserve `samples/.editorconfig`. Samples are consumer examples; documentation completeness, forced continuation-context configuration, or explicit test parallelization should not obscure minimal usage patterns. |
| Roslyn-helper subtree `IDE0003`, `IDE0005`, `IDE0008`, `IDE0011`, `IDE0045`, `IDE0046`, `IDE0073`, `IDE0161`, `IDE1006`; `SA1025`, `SA1028`, `SA1108`, `SA1116`, `SA1127`, `SA1201`, `SA1214`, `SA1311`, `SA1314`, `SA1405`, `SA1413`, `SA1502`, `SA1503`, `SA1512`, `SA1516`, `SA1602`, `SA1604`, `SA1618`, `SA1629`, `SA1636`; `RS1035` | Preserve the narrow suppressions under `src/MSTest/*/RoslynAnalyzerHelpers`. These vendored compiler-host helper sources have their own compatibility/style conventions; do not infer a repository-wide policy from this isolated subtree. |
| `test/UnitTests/Microsoft.Testing.Platform.UnitTests` `VSTHRD200`, `SA1300`, `SA1203`, `SA1009`, `SA1111`, `SA1414`, `CA1861` | Preserve the local test suppressions. They allow test-specific async naming, public test entry-point casing, field/layout conventions, unnamed tuple examples, and inline arrays used as inputs. |
| Generated source `RS0051`, `RS0052`, `RS0053`, `RS0054`, `RS0055`, `RS0056`, `RS0058`, `RS0059`, `RS0060`, `RS0061` | Preserve generated-file suppressions. Generated code is not a stable hand-maintained API surface and must not be added to API baselines. |

Other `none` entries applying to generated files remain unchanged so generated
code is not treated as a hand-maintained API surface. Existing downgraded
suggestions (for example `VSTHRD103`, `VSTHRD200`, `CA1000`, `SA1118`, and
`SA1201` in tests) are not proposed as new rules.

### Default-off CA catalog dispositions

The following IDs are the complete set of 146 CA rules that the pinned SDK
catalog marks disabled by default. IDs are grouped by category with their
shared rationale; specific enabled exceptions and probe results are recorded
above. Existing scoped `.editorconfig` overrides remain authoritative.

| Category (count) | Rules reviewed | Why not enabled repo-wide |
| --- | --- | --- |
| Design (33) | `CA1002`, `CA1003`, `CA1005`, `CA1008`, `CA1012`, `CA1014`, `CA1017`, `CA1019`, `CA1021`, `CA1024`, `CA1027`, `CA1028`, `CA1030`, `CA1031`, `CA1032`, `CA1033`, `CA1034`, `CA1040`, `CA1043`, `CA1044`, `CA1045`, `CA1046`, `CA1052`, `CA1054`, `CA1055`, `CA1056`, `CA1058`, `CA1060`, `CA1062`, `CA1063`, `CA1064`, `CA1065`, `CA1066` | These mix public API shape, exception behavior, validation, and implementation guidance. Applying them to shipped framework APIs needs compatibility and product-specific review; for example, `CA1062`'s runtime null checks must not override this repo's nullable-annotation convention. |
| Globalization (3) | `CA1303`, `CA1307`, `CA1308` | Literal localization and comparison/casing semantics depend on whether text is user-facing, protocol data, or test output. No uniform culture/localization contract justifies changing these across products. |
| Maintainability (7) | `CA1501`, `CA1502`, `CA1505`, `CA1506`, `CA1508`, `CA1509`, `CA1515` | These are metric thresholds, flow-analysis findings, a metrics-configuration validity check, or API visibility suggestions. Enable only with a reviewed baseline and explicit thresholds; otherwise they can create broad findings without prioritizing user-visible risk. |
| Naming (4) | `CA1700`, `CA1713`, `CA1721`, `CA1724` | These enforce narrow naming conventions, and public names are compatibility surface. No repository-wide naming defect or migration plan justified imposing them. |
| Performance (12) | `CA1802`, `CA1810`, `CA1812`, `CA1813`, `CA1814`, `CA1815`, `CA1819`, `CA1820`, `CA1823`, `CA1849`, `CA1851`, `CA1867` | These trade readability, allocation, or API shape for potential performance gains and can be target/runtime dependent. `CA1849` is the exception: it is enabled as a suggestion above, while its warning-level baseline is reviewed. |
| Reliability (5) | `CA2000`, `CA2002`, `CA2007`, `CA2008`, `CA2025` | Resource/task lifetime rules require ownership and scheduler context; `CA2000` and `CA2025` were probed and deferred pending review of their existing coordination sites. `CA2007` is already a source warning with narrower test/sample suppressions. The remaining rules have no reviewed build baseline. |
| Security (70) | `CA2100`, `CA2119`, `CA2153`, `CA2300`, `CA2301`, `CA2302`, `CA2305`, `CA2310`, `CA2311`, `CA2312`, `CA2315`, `CA2321`, `CA2322`, `CA2326`, `CA2327`, `CA2328`, `CA2329`, `CA2330`, `CA2350`, `CA2351`, `CA2352`, `CA2353`, `CA2354`, `CA2355`, `CA2356`, `CA2361`, `CA2362`, `CA3001`, `CA3002`, `CA3003`, `CA3004`, `CA3005`, `CA3006`, `CA3007`, `CA3008`, `CA3009`, `CA3010`, `CA3011`, `CA3012`, `CA5358`, `CA5361`, `CA5362`, `CA5367`, `CA5375`, `CA5376`, `CA5377`, `CA5378`, `CA5380`, `CA5381`, `CA5382`, `CA5383`, `CA5386`, `CA5387`, `CA5388`, `CA5389`, `CA5390`, `CA5391`, `CA5392`, `CA5393`, `CA5394`, `CA5395`, `CA5396`, `CA5398`, `CA5399`, `CA5400`, `CA5401`, `CA5402`, `CA5403`, `CA5404`, `CA5405` | This catalog category combines deserialization, injection source/sink, cryptography, and framework-specific checks. Their coverage depends on source/sink trust boundaries and supported frameworks; no blanket severity was selected without a security-specific baseline and triage plan. This is not a claim that these rules are irrelevant to security review. |
| Usage (12) | `CA2207`, `CA2213`, `CA2214`, `CA2216`, `CA2217`, `CA2225`, `CA2226`, `CA2227`, `CA2234`, `CA2235`, `CA2237`, `CA2243` | These prescribe implementation/API patterns with differing compatibility and ownership consequences. `CA2213` is enabled as a suggestion above; the others lack a demonstrated repository-wide defect baseline. |

This catalog decision is limited to the pinned SDK's CA rules. It is not a
claim that every possible analyzer package or every compiler `CS####` warning
has been individually evaluated.

## Validation and demonstration

| Requirement | Evidence | Surface / limitation |
| --- | --- | --- |
| Final analyzer policy builds | `.\build.cmd -binaryLog` passed with the pinned SDK: 0 errors and 0 warnings. RS0041 is enabled; CA1849 and CA2213 are suggestions; IDE0370, RS0057, CA2000, and CA2025 remain off for the documented baseline findings. | Analyzer diagnostics are compile-time feedback; no rendered surface applies. |
| Rule policy matches repository configuration | The decision record inventories all 146 disabled-by-default CA rules and records the explicit disabled rules and scoped suppressions in root, test, sample, Roslyn-helper, and generated-file configs. | No product runtime behavior changes. |

## Open questions

- Reconsider deferred rules only when target-framework support changes, a
  focused diagnostic baseline is available, or recurring defects justify a
  build-enforced style/async policy.
