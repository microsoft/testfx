# GitHub Copilot Instructions

This is a .NET based repository that contains the MSTest testing framework and Microsoft.Testing.Platform (aka MTP) testing platform. Please follow these guidelines when contributing:

## Repository layout

The codebase ships several distinct (but related) products. Knowing which product a change belongs to is essential because they have different conventions, target frameworks, and public API surfaces:

The only source subfolders are `MTP`, `MSTest`, and `Polyfills`. MSTest projects sit directly under `src/MSTest`, without adapter, analyzer, framework, or package grouping folders. `Shared` and `APIHistory` hold shared sources and archived API records; `Polyfills` contains compatibility sources shared across both products.

- `src/MTP/Microsoft.Testing.Platform` — Microsoft.Testing.Platform (MTP), a lightweight, in-process test host that replaces VSTest. Most other folders under `src/MTP/` are MTP extensions (`TrxReport`, `CrashDump`, `HangDump`, `HotReload`, `Retry`, `Telemetry`, `HtmlReport`, `AzureDevOpsReport`, `MSBuild`, `VSTestBridge`, …).
- `src/MSTest/TestFramework` — MSTest itself: the public `Microsoft.VisualStudio.TestTools.UnitTesting` API (attributes, `Assert`, `TestContext`, …). The sibling `MSTest.TestFramework.Extensions` project builds the compatibility DLL that forwards older non-UI type references to the core framework.
- `src/MSTest/MSTest.TestAdapter` and `src/MSTest/MSTestAdapter.PlatformServices` — bridge MSTest to test hosts (the VSTest adapter and platform-services abstraction shared by both hosts).
- `src/MSTest/MSTest.Analyzers*` — Roslyn analyzers and code fixes shipped as `MSTest.Analyzers`.
- `src/MSTest/MSTest.Sdk` — the MSBuild project SDK that wires the pieces together for consumers.
- `test/UnitTests/<Project>.UnitTests` — fast unit tests for each project.
- `test/IntegrationTests/<Project>.IntegrationTests` or `<Package>.Acceptance.IntegrationTests` — file-system / process-level tests; acceptance tests consume the packed NuGets from `artifacts/packages/<Configuration>/Shipping`.
- `test/Utilities/TestFramework.ForTestingMSTest` — the internal `TestContainer`-based framework used to unit-test MSTest itself (any public parameterless method on a `TestContainer` subclass is a test; no `[TestMethod]` needed).
- `test/Utilities/Microsoft.Testing.TestInfrastructure` — shared helpers for acceptance/integration tests (test asset fixtures, runners, etc.).
- `eng/` — Arcade-based build infrastructure. Do not hand-edit `eng/common/`: it is mirrored from `dotnet/arcade` and overwritten by automation.

Solution files: `TestFx.slnx` is the full solution; `MSTest.slnf`, `Microsoft.Testing.Platform.slnf`, and `NonWindowsTests.slnf` are filtered views.

## Session delivery gate

Use [session-delivery-hygiene](skills/session-delivery-hygiene/SKILL.md) for guidance-change requests, before editing or pushing PR-linked work, when diagnosing package/output provenance or cleaning task resources, and before implementation handoff. Apply only its relevant risk gates; it does not authorize review publication, GitHub mutation, or changes outside the requested scope.

## Feature delivery and decision evidence

Use [feature-delivery](skills/feature-delivery/SKILL.md) before implementing a new feature or making a material design/architecture decision, when adding regression coverage, and when preparing feature PR evidence. Keep a versioned decision record with the feature: research and sources, approaches actually tried and their outcomes, alternatives, assumptions, and why the chosen direction won. Update it as the work changes; a final summary reconstructed from memory is not a substitute.

Challenge material design choices before coding, especially when the request gives no rationale or constraints. Compare the existing design and simpler alternatives, make compatibility/lifecycle/failure contracts explicit, and distinguish confirmed requirements from assumptions. Missing rationale is a reason to investigate, not permission to invent requirements.

## Build, test, and debug commands

Always use the repo-local toolchain via the build scripts — they restore the pinned .NET SDK from `global.json` into `.dotnet/` (or reuse a matching `DOTNET_INSTALL_DIR`) and prepend that `dotnet` location to `PATH`.

| Task | Windows | Linux/macOS |
| --- | --- | --- |
| Restore + build (Debug) | `.\build.cmd` | `./build.sh` |
| Release build | `.\build.cmd -c Release` | `./build.sh -c Release` |
| Produce NuGet packages | `.\build.cmd -pack` | `./build.sh -pack` |
| Unit tests | `.\build.cmd -test` | `./build.sh -test` |
| Integration + acceptance tests | `.\build.cmd -pack -test -integrationTest` | `./build.sh -pack -test -integrationTest` |
| Open the solution in VS with the right env | `.\open-vs.cmd` | n/a |

Acceptance integration tests (anything under `test/IntegrationTests/*.Acceptance.IntegrationTests`) consume the packed NuGets from `artifacts/packages/<Configuration>/Shipping`, so you **must** run `-pack` (and rerun it after every source change you want to test) before invoking them. Plain unit tests do not need `-pack`.

### Running a single test

Once the desired project has been built, invoke its test host directly. `--filter-uid` is built into Microsoft.Testing.Platform. `Microsoft.Testing.Platform.UnitTests` uses MSTest, which registers `--filter` for test-case expressions but does not support tree-node filtering. The `--treenode-filter` option must be registered by the framework or an extension, and the framework must support tree-node filtering.

```powershell
# Filter by test UID
dotnet run --project test\UnitTests\MSTest.Analyzers.UnitTests -f net10.0 --no-build -c Debug -- --filter-uid <TestUid>

# Filter by test name with MSTest
dotnet run --project test\UnitTests\Microsoft.Testing.Platform.UnitTests -f net10.0 --no-build -c Debug -- --filter "FullyQualifiedName~MyTestClass.MyTestMethod"
```

For acceptance tests that drive generated assets, prefer running them through the test explorer or `dotnet test --filter "FullyQualifiedName~MyTest"` on the specific project, after `-pack`.

### Repository scripting

For repository-local scripting, prefer PowerShell over Python only when functionality (including supported platforms), security, and performance are preserved. Keep Python where that parity is not established; do not force migrations with regressions or rewrite unrelated existing tools.

## Code Standards

You MUST follow all code-formatting and naming conventions defined in [`.editorconfig`](../.editorconfig).

All C# and Visual Basic code files (`*.cs`, `*.csx`, `*.vb`, and `*.vbx`) MUST be encoded as UTF-8 with BOM, as required by `.editorconfig`. When creating or rewriting one of these files, preserve or add the BOM; do not emit BOM-less UTF-8.

In addition to the rules enforced by `.editorconfig`, you SHOULD:

- Favor style and conventions that are consistent with the existing codebase.
- Prefer file-scoped namespace declarations and single-line using directives.
- Ensure that the final return statement of a method is on its own line.
- Use pattern matching and switch expressions wherever possible.
- Use `nameof` instead of string literals when referring to member names.
- Always use `is null` or `is not null` instead of `== null` or `!= null`.
- Trust the C# null annotations and don't add null checks when the type system says a value cannot be null.
- Prefer `?.` if applicable (e.g. `scope?.Dispose()`).
- Use `ObjectDisposedException.ThrowIf` where applicable.
- For dictionary initializers, prefer the indexer syntax `[key] = value` over the `Add`-style `{ { key, value } }` initializer when possible (e.g. `new Dictionary<string, int> { ["a"] = 1 }` rather than `new Dictionary<string, int> { { "a", 1 } }`); note that indexer initializers use the indexer setter (different duplicate-key behavior than `Add`).
- Respect StyleCop.Analyzers rules, in particular:
  - SA1028: Code must not contain trailing whitespace
  - SA1316: Tuple element names should use correct casing
  - SA1518: File is required to end with a single newline character

Preserve trailing whitespace that is part of a string literal, including raw-string test fixtures; `pwsh -File .github/scripts/check-csharp-whitespace.ps1` checks tracked C# code without changing fixture data.

You MUST minimize adding public API surface area but any newly added public API MUST be declared in the related `PublicAPI.Unshipped.txt` file.

## NuGet restore sources

Do not add or recommend nuget.org as a package restore source for repository builds, CI, or generated test assets. The internal build prohibits direct restores from nuget.org, even for a single package. This applies to `NuGet.config`, MSBuild restore properties, command-line source overrides, and scripts that download packages into a local feed.

Use the approved feeds already configured for the repository, such as `dotnet-public`. If the required version is missing, report the blocker and coordinate with the feed owners to make it available. Do not bypass the feed policy or suppress NuGet audit warnings to unblock a restore. The existing nuget.org audit source provides vulnerability metadata only; leave it in place.

## NuGet package metadata guidelines

Every packable project must carry the metadata that nuget.org renders on the package page. This is enforced at pack time by the `_ValidatePackageMetadata` target in the root [`Directory.Build.targets`](../Directory.Build.targets), which fails the build when a packable project is missing either piece — including packages that are `IsShipping=false`, because those still reach nuget.org.

- Write `<PackageDescription>` so it **leads with what the package does**, and close it with `$(CommonProductDescription)` — the shared product sentence, defaulted per product area in [`src/Directory.Build.props`](../src/Directory.Build.props) (MSTest) and [`src/MTP/Directory.Build.props`](../src/MTP/Directory.Build.props) (Microsoft.Testing.Platform). nuget.org truncates the description in search results, so the package-specific sentence has to come first.
- Wrap the value in `<![CDATA[ ... ]]>` and keep its continuation lines unindented. MSBuild trims a property value but not the indentation of its inner lines, so an indented multi-line description leaks the .csproj whitespace into the published text. Property references such as `$(CommonProductDescription)` are still expanded inside CDATA.
- NEVER leave the description unset. NuGet's pack targets substitute the literal placeholder `Package Description` during evaluation, which is why Arcade's own "PackageDescription must be specified" check cannot catch it and why the repo-level guard exists.
- Add a `PACKAGE.md` next to the project file. It is picked up automatically as `PackageReadmeFile` and packed into the root of the `.nupkg`.

## Localization Guidelines

When making change to resource files, you MUST:

- Add a corresponding entry in the resource file (`.resx`).
- NEVER manually modify `*.xlf` files. Instead, regenerate them by running `dotnet msbuild <project>.csproj /t:UpdateXlf` on the owning project (e.g. `src/MTP/Microsoft.Testing.Platform/Microsoft.Testing.Platform.csproj`, `src/MSTest/TestFramework/TestFramework.csproj`, or the matching analyzer project). A full repo build also regenerates them but is slower.
- A few resource accessors are hand-maintained — notably `PlatformResources.cs` has an `IS_MTP_UNIT_TESTS` block that must be updated when a unit test needs to read a newly added string.
- `{Locked="…"}` markers in a resource `<comment>` are matched as **substrings, not whole words**. A short locked token therefore also freezes every longer word that contains it, which blocks a legitimately translatable word. For example, `{Locked="const"}` on a message that also contains the English word *constant* locks `const` inside `constant`, so translators cannot localize it. Make each locked token unambiguous:
  - Every locked token MUST occur verbatim in the corresponding `<value>`. Do not lock an option name or other contextual identifier that the user-facing string does not actually contain.
  - Prefer locking the bare invariant token so translators can localize surrounding punctuation, including quotation marks.
  - Include surrounding punctuation only when it is itself invariant or is required to prevent a substring collision. For example, write `{Locked="'const'"}` when the same message also contains *constant*.
  - Prefer the longest form that identifies the token (`{Locked="Assert.AreEqual"}`, `{Locked="[TestClass]"}`) over a bare fragment.
  - Before adding a marker, re-read the whole message and confirm the locked text does not appear as a substring of another word that should stay translatable.

## Public API guidelines

- Treat adding an overload as a potential source-breaking change, even when it is binary-compatible. Existing calls can become ambiguous when an argument converts to multiple parameter types, especially across `Span<T>`, `ReadOnlySpan<T>`, arrays, generic interfaces such as `IEnumerable<T>`, and overloads with optional parameters.
  - Before adding or changing overloads, enumerate representative existing call shapes and compare all applicable implicit conversions and generic type-inference paths.
  - For `Assert` overload changes, update the manually maintained implicit consumer call shapes in [`AssertSourceCompatibilityTests.cs`](../test/IntegrationTests/MSTest.Acceptance.IntegrationTests/AssertSourceCompatibilityTests.cs). The test compiles them against the packed `MSTest.TestFramework` using C# 12 and automatically requires every public `Assert` method family to have at least one representative scenario.
  - Add equivalent package-consuming compilation coverage for overload changes in other public API types, using the oldest relevant default C# language version and target framework. Repository projects use `LangVersion=preview`, so an ordinary in-repo unit test does not detect overload-resolution regressions that only affect older compilers.
  - During review, do not treat successful compilation under the repository's language version as sufficient evidence of source compatibility.
- Public API for MSTest and Microsoft.Testing.Platform MUST NOT use `init` accessors.
  - Exception: Existing APIs in Microsoft.Testing.Platform, because changing them right now would be a breaking change. However, we MUST NOT introduce **new** APIs using `init` accessors.
  - IMPORTANT: Make sure to apply this rule strictly both during PR review and when working on code changes.
- Every API marked with `[Experimental]` MUST include this sentence in its XML documentation `<remarks>`: `This API is experimental. It may change, break, or be removed at any time without notice.` Documentation tooling does not reliably surface the attribute itself.
  - Add the sentence in a `<para>` when `<remarks>` already contains other text; otherwise, add a new `<remarks>` block.
  - Apply this rule to experimental members as well as types.
- Every externally visible `[Obsolete]` API MUST set `DiagnosticId` (and `UrlFormat`, e.g. `https://aka.ms/mstest/diagnostics#{0}`) so consumers can suppress it precisely. Down-level targets whose `ObsoleteAttribute` lacks these properties (netstandard2.0, net462) are exempt; do not shadow `System.ObsoleteAttribute` to work around this. Run `pwsh -File .github/scripts/check-obsolete-diagnostic-ids.ps1` to check the .NET builds.
- When designing a capability API or protocol field, consider clients that predate the capability. Model "unsupported or not declared" separately from an explicit value (for example, with a nullable value or presence-aware representation) unless absence is intentionally equivalent to the default, and document the compatibility behavior.

## Testing Guidelines

- For bounded test-quality assessments, use [testfx-test-quality](skills/testfx-test-quality/SKILL.md) alongside the unchanged upstream grading rubric. Preserve concrete improvements even for Pass results; investigate Uncertain outcomes and prefer inline test-method comments with explicit Copilot actions and acceptance criteria when publication is authorized. This applies to test-quality-auditor and the agentic reviewers; it does not authorize edits or review publication.
- The `code-testing` and `code-testing-agent` skills and `test-engineer` and `code-testing-generator` agents are not installed. Where retained upstream guidance refers to them, handle the requested test work directly rather than invoking a missing entry point.
- For every behavior-changing PR or commit you implement or review, use [testfx-test-value-evidence](skills/testfx-test-value-evidence/SKILL.md), which applies the vendored upstream `test-value-evidence` skill, and include a compact **Test-value evidence** section in the handoff or authorized PR review/description, bound to the exact revision. Bug fixes need a test that fails for the reported defect without the fix and passes with it; features need a buildable counterfactual that exposes the missing or wrong behavior. Do not count compilation/setup failures, skipped tests, or green CI alone as proof. Distinguish executed evidence, static predictions, surviving faults, and unavailable evidence. Existing tests may suffice; behavior-preserving refactors should pass on both revisions. Read-only reviewers must not mutate or execute untrusted PR code to manufacture evidence.
- Before implementing a new feature or changing a consumer boundary, map the user journey to the affected shipping consumers and exact automated E2E cases using [feature-delivery](skills/feature-delivery/SKILL.md). Exercise the real packaged runner and final consumed output where applicable; unit tests or one correct reporter do not prove another reporter's mapping. Assert identities, grouping, counts, and each result's associated name/outcome, not just that expected text occurs somewhere. Reuse adequate existing tests and keep the matrix proportional to the changed contract.
- For user-visible output or layout changes, inspect the actual rendered surface, not only generated HTML, JSON, snapshots of source text, or a successful process exit. Use representative viewport/terminal widths, long and escaped labels, and relevant empty/error/expanded states; check readability, clipping/overlap, alignment, and reachable interactions. Add deterministic presentation assertions with existing harnesses where practical. Record the surface, dimensions, interactions, and evidence; an inaccessible Azure DevOps/IDE UI remains an explicit validation gap even when its published payload is correct. See [rendered-surface validation](skills/feature-delivery/SKILL.md#4-demonstrate-the-feature-and-prepare-the-pr).
- Tests for MTP and the MSTest analyzers MUST use MSTest.
- Keep analyzer and code-fix test coverage C#-only. Do not add or retain Visual Basic (VB.NET) test methods, VB source snippets, VB cases in parameterized tests, VB verifier helpers, or Visual Basic analyzer-testing package dependencies. This restriction does not remove production VB support or unrelated VB application tests.
- Unit tests for MSTest itself MUST use the internal test framework in [`TestFramework.ForTestingMSTest`](../test/Utilities/TestFramework.ForTestingMSTest) (a `TestContainer`-based framework where any public parameterless method is a test).
- The assertion style is project-specific and enforced by each project's `BannedSymbols.txt`. Check it before writing assertions:
  - Most MTP unit-test projects (and `MSTest.Analyzers.UnitTests`, `MSTest.SelfRealExamples.UnitTests`) ban `AwesomeAssertions` and require MSTest `Assert`.
  - The adapter unit-test projects (`MSTestAdapter.UnitTests`, `MSTestAdapter.PlatformServices.UnitTests`) ban MSTest's `Assert` family and require `AwesomeAssertions` (FluentAssertions-style API).
- For deterministic multiline output, always prefer one exact equality assertion with a C# raw string literal (`"""..."""`) over multiple `Assert.Contains` assertions or a containment assertion with escaped line breaks. Express line breaks directly in the raw string instead of using `\n`, `\r\n`, or concatenating `Environment.NewLine`. Preserve ordering, indentation, blank lines, and trailing newlines in the expectation. Normalize both operands when production text can legitimately mix line-ending styles or uses platform-native newlines that may differ from the source checkout's raw-string line endings. When surrounding output is genuinely variable, match the deterministic block with a raw string instead of checking its individual lines.
- Choose assertions against the behavior the test claims to protect, not just fragments that happen to appear. Ask what plausible wrong output would still pass: for example, missing or duplicated entries, reordered sections, an outcome attached to the wrong test, or `total: 30` satisfying a substring check for `total: 3`. For structured output, parse it and assert the relevant records, identities, values, and counts together; for sequences, assert the expected members and order where order is contractual. For generated source, check the relevant complete descriptor or structure and its cardinality, and compile it when validity is part of the test.
- Partial matches and negative assertions are appropriate for intentionally partial contracts or variable output, but must be specific enough to prove the behavior. Bound matches to the relevant line, section, or record; pair absence checks with positive evidence that the expected output was produced; and handle variable fields narrowly rather than masking the surrounding structure with `.*`. Do not snapshot unrelated implementation details or require a full-output match when only a stable part is contractual.
- Acceptance integration tests run with assembly-level method parallelization. Classes that share a single generated mutable test asset across multiple methods must be marked `[DoNotParallelize]` to avoid races on `bin/obj` outputs.
- When asserting on test-host output that contains a rendered test **duration** (e.g. `failed MyTest (040ms)`), NEVER hard-code `\(\d+ms\)`. The duration format grows leading parts (`(1s 040ms)`, `(2m 03s 040ms)`, …) on slower machines (often macOS, sometimes Windows), so a `\d+ms`-only pattern is a classic source of timing flakiness. Use the shared `AcceptanceAssert.DurationPattern` constant (or, where a duration only ever applies to skipped tests, the deterministic `(0ms)`) instead.
- Prefer deterministic output, marker, or rendezvous assertions over wall-clock timing. When an acceptance test must assert an upper bound on `Stopwatch.Elapsed` around a real process launch, use a named limit with a generous allowance for process startup, JIT, and teardown on loaded CI agents, and add a comment explaining its relationship to the configured timeout or expected operation.
- When running acceptance tests, you must first run `./build.sh -pack` on Linux/macOS or `.\build.cmd -pack` on Windows.
- Keep regression tests present while removing the relevant production change in an isolated, task-owned comparison. Show that the same tests execute and fail for the intended behavioral reason without the change, then pass with it. Record source states, exact commands, exits, test identities/counts, and assertion failures using [feature-delivery](skills/feature-delivery/SKILL.md). Compilation, restore, launch failures, and skipped/zero tests are not red-phase proof. For behavior-preserving changes, record focused green-before/green-after evidence instead.

## CLI options guidelines

When you add a new CLI option, rename an existing one, or change the description/arguments of an existing one (typically by editing an `ICommandLineOptionsProvider` implementation such as `PlatformCommandLineProvider`, `TerminalTestReporterCommandLineOptionsProvider`, `MSTestExtension`'s options provider, or a `*CommandLineOptionsProvider`), you MUST update the corresponding `--help` and `--info` acceptance test expectations so they keep matching the actual output.

All CLI option and extension descriptions must end with terminal punctuation (normally a period).

The wildcard-match expectations live in:

- [`test/IntegrationTests/Microsoft.Testing.Platform.Acceptance.IntegrationTests/HelpInfoTests.cs`](../test/IntegrationTests/Microsoft.Testing.Platform.Acceptance.IntegrationTests/HelpInfoTests.cs) — MTP help/info with no extensions registered.
- [`test/IntegrationTests/Microsoft.Testing.Platform.Acceptance.IntegrationTests/HelpInfoAllExtensionsTests.cs`](../test/IntegrationTests/Microsoft.Testing.Platform.Acceptance.IntegrationTests/HelpInfoAllExtensionsTests.cs) — MTP help/info with all platform extensions registered.
- [`test/IntegrationTests/Microsoft.Testing.Platform.Acceptance.IntegrationTests/MSBuild.KnownExtensionRegistration.cs`](../test/IntegrationTests/Microsoft.Testing.Platform.Acceptance.IntegrationTests/MSBuild.KnownExtensionRegistration.cs) — MSBuild known-extension registration help assertions.
- [`test/IntegrationTests/MSTest.Acceptance.IntegrationTests/HelpInfoTests.cs`](../test/IntegrationTests/MSTest.Acceptance.IntegrationTests/HelpInfoTests.cs) — MSTest help/info.

Keep options sorted alphabetically as they appear in the existing expectation strings, preserve the indentation, and update both the `--help` and the `--info` blocks where the option surfaces. Run the acceptance tests for these files (after `./build.sh -pack` on Linux/macOS or `.\build.cmd -pack` on Windows) to confirm the patterns still match.

## Agentic workflow guidelines

Agentic workflows live in `.github/workflows/*.md` and `*.agent.md` and are compiled to `*.lock.yml` files via the `gh aw` GitHub CLI extension.

- Always compile in **strict mode**. Strict mode is the default unless a workflow's frontmatter sets `strict: false`, so:
  - NEVER add `strict: false` to a workflow's frontmatter.
  - When in doubt, pass `--strict` explicitly to `gh aw compile` to enforce strict-mode validation across all workflows (action pinning, network config, safe-outputs, no write permissions, no deprecated fields).
- After editing any agentic workflow `.md` source (or its frontmatter), run `gh aw compile <workflow-id>` and commit the regenerated `.lock.yml` in the same change. NEVER hand-edit `.lock.yml` files.
- Always review the `.lock.yml` diff after compiling. A locally installed `gh aw` build can silently rewrite action pins — downgrading `actions/checkout` or replacing an immutable SHA with a mutable tag — even when its `compiler_version` header matches CI ([#10258](https://github.com/microsoft/testfx/issues/10258)). Any unintended change to a `uses:` line means the local toolchain is not aligned; recompile on the pinned `github/gh-aw-actions/setup-cli` toolchain instead. Run `python .github/scripts/check_action_pins.py` to verify before pushing; CI enforces the same audit via `.github/workflows/check-action-pins.yml`.

## TODO comment policy

`TODO` comments without a tracked issue are rejected during review. Every `TODO` MUST reference a GitHub issue, e.g. `// TODO(#1234): Refactor this once the new API is available`. If the note doesn't warrant an issue, rewrite it as a plain comment explaining the rationale.

Run `pwsh -File .github/scripts/check-csharp-todos.ps1` to check the format of `// TODO` comments in tracked C# source and test files. The check ignores string contents (including embedded test sources) and runs offline; reviewers still need to verify that the cited issue tracks the work.

## GitHub issue creation guidelines

When creating new issues — or triaging existing ones — through **any** surface (manual edits in the GitHub UI, `gh issue create` / `gh issue edit`, the REST or GraphQL API, an agentic workflow, a webhook bot, or a label-sync rule) the issue category MUST be expressed through the repository's native **GitHub Issue Type** field. The legacy `type/bug`, `type/feature`, and `type/task` **labels** are banned and MUST NOT be added by anyone (humans, Copilot, bots, or automation).

- Use the `Bug` issue type for an unexpected problem or regression.
- Use the `Feature` issue type for a new capability or enhancement.
- Use the `Task` issue type for a piece of work that is neither a bug nor a feature (refactor, follow-up, chore, RFC follow-up, …).
- `type/bug`, `type/feature`, and `type/task` labels are **deprecated and forbidden**. They duplicate the Issue Type field and make triage queries inconsistent. Do not add them — set the Issue Type field instead.
- Other `type/*` labels (`type/automation`, `type/tech-debt`, `type/test-gap`, `type/regression`, `type/breaking-change`, `type/rfc`, `type/pr-fix`, `type/qa`, `type/ai-inspected`, `type/announcement`, `type/discussion`, `type/flaky-test`, `type/partner-request`, `type/question`) are **not** covered by native issue types and MUST continue to be used as labels.

How to set the Issue Type from each surface:

- **Issue templates** (`.github/ISSUE_TEMPLATE/*.md`): set `type:` in the frontmatter (already done for `bug-report.md` and `feature-request.md`). New templates that map to a native type MUST include the matching `type:` field and MUST NOT list `type/bug` / `type/feature` / `type/task` under `labels:`.
- **GitHub web UI**: pick the type from the "Type" picker in the right sidebar of the issue editor. Do not add `type/bug`, `type/feature`, or `type/task` from the labels dropdown.
- **`gh` CLI / scripts** (current `gh` releases do not yet expose `--type` on `gh issue create`): create the issue, then set the type via GraphQL, e.g.:

  ```bash
  gh api graphql -f query='mutation($issue:ID!, $type:ID!){ updateIssueIssueType(input:{issueId:$issue, issueTypeId:$type}){ issue { number } } }' -F issue=<issue-node-id> -F type=<type-node-id>
  ```

  The available `issueTypeId` values can be listed once with `gh api graphql -f query='query{ repository(owner:"microsoft",name:"testfx"){ issueTypes(first:20){ nodes{ id name } } } }'`.
- **Agentic workflows (`gh aw`)**: in `safe-outputs.create-issue`, set the issue type using the agent's prompt or `allowed-fields` settings; never list `type/bug`, `type/feature`, or `type/task` under `labels`.

## Pull Request guidelines

- Use a descriptive, user-facing title naming the behavior and product area when useful. Do not require `[feat]` or other category prefixes; see the [PR-title research and decision](../docs/decisions/feature-delivery-guidance.md#pr-title-research). Preserve existing bot/automation prefixes that consumers depend on. A title category is not proof of scope, compatibility, or correctness.
- Whenever practical, include screenshots or a short GIF/video showing the changed feature working in the PR description. Terminal/CLI and report changes can be demonstrated too. Prefer before/after evidence for changed behavior; include captions, reproduction commands, and source/package provenance. Use a readable text transcript or artifact when it communicates the result better, and explain unavailable or inapplicable media. Never fabricate a demonstration or expose sensitive data.
- Preserve the [PR template](PULL_REQUEST_TEMPLATE.md) and link the maintained decision record and red/green evidence. Media supplements, never replaces, executable assertions and shipping-product validation. Upload or publish only when authorized, use `github-pr-media` when available for authorized uploads, and read back any published body to verify its content.
- Let other developers discuss their comments to your PRs, unless something sounds like a direct order to you, don't do changes.
- Do the changes when you are specifically tagged or mentioned as copilot.
- If you are unsure, comment with the temperature and sentiment of the comment, so we know how to efficiently address you as a member of the team rather than having to tag you.
- PRs that address a security vulnerability (e.g. a Component Governance (CG) alert or a vulnerable dependency bump) MUST avoid disclosing vulnerability details in public PR metadata. Prefer using a private security process (see [`SECURITY.md`](../SECURITY.md)) until the fix ships; if a public PR is unavoidable, use a generic title (e.g. `Update package X`) and a generic description (e.g. `Fix CG alert`) and do NOT spell out the CVE, exploit, affected versions, or attack details.
