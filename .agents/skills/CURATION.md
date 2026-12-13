# Skill curation

The sections below preserve the guidance from the root `AGENTS.md`, with link
destinations adjusted for this directory.

## Repository-owned test guidance

The curated `dotnet-test` installation uses the upstream grading rubric,
including its result states, concrete improvement suggestions, and read-only
per-test pseudo-mutation assessment. TestFx-specific review conventions live
in `.github/workflows/shared/test-reviewer-shared.md`, not a fork of the skill.

The repository-owned `.github/skills/testfx-test-quality/SKILL.md` adapter
adds improvement/investigation follow-through without changing upstream scores
or result states. Repository instructions apply it to the managed
test-quality-auditor and both test-review workflows
also load it. Keep the upstream grading skill and managed auditor unchanged on
refresh; compare the adapter's report/permission contract with upstream changes.

The installation deliberately excludes the repository-owned review corrections
below so a refresh cannot silently overwrite them:

- [Code testing reference helper](code-testing-extensions/SKILL.md),
  [test analysis reference helper](test-analysis-extensions/SKILL.md),
  and [filter syntax reference](filter-syntax/SKILL.md)
  keep internal language guidance callable by the model while hidden from the
  user menu.
- [Python generation guidance](code-testing-extensions/extensions/python.md)
  preserves requested regression tests and reports production or tooling blockers.
- [Ruby generation guidance](code-testing-extensions/extensions/ruby.md)
  preserves the selected runner's exit status and uses real test counts rather
  than counting Rake tasks or falling back after a failure.
- [.NET generation guidance](code-testing-extensions/extensions/dotnet.md)
  distinguishes VSTest command mode from native MTP command mode.
- [Coverage setup discovery](coverage-analysis/references/setup-discovery.md)
  recognizes `.slnx`, preserves the selected repository/user entry point, and
  bounds test-project discovery to that root and its containing Git repository.
- [Test project scaffolding](scaffold-dotnet-test-project/SKILL.md)
  adds bridge properties only for VSTest command mode.
- [PowerShell pipeline example](code-testing-extensions/extensions/powershell-examples.md)
  loads module-defined types at parse time, uses valid Pester identity checks,
  and covers the planned missing-invoice path.
- [C++ pipeline example](code-testing-extensions/extensions/cpp-examples.md)
  includes the planned missing-invoice case and its required Catch2 header.
- [Kotlin](code-testing-extensions/extensions/kotlin-examples.md),
  [Ruby](code-testing-extensions/extensions/ruby-examples.md), and
  [Rust](code-testing-extensions/extensions/rust-examples.md)
  examples include the planned missing-invoice case and align their reports
  with the actual test counts.

These corrections are relative to upstream commit
`e468462d8a0900f5278331c1ae12f45e015bb656`. Compare each excluded file explicitly
on refresh and remove its exception once upstream carries the correction.
These excluded files are not checked by `gh copilot-curate verify`; that check
still verifies the remaining imported files. They do not fork the grading rubric.

The installation also excludes the `find-untested-sources` helper scripts:

- [Find-UntestedSources.cs](find-untested-sources/scripts/Find-UntestedSources.cs)
  (entry point and pipeline)
- [Find-UntestedSources.Discovery.cs](find-untested-sources/scripts/Find-UntestedSources.Discovery.cs)
  (file enumeration and test-project classification)
- [Find-UntestedSources.Analysis.cs](find-untested-sources/scripts/Find-UntestedSources.Analysis.cs)
  (source indexing and test-file scanning)

Upstream commit `0608d8924cd3173411e36650a7a01b4063e1f55a` ships one 508-line
file. This repository splits it with
[`#:include`](https://learn.microsoft.com/dotnet/core/sdk/file-based-apps#include)
to keep each file under 300 lines. The logic is moved verbatim into
`partial class Program` members, and the JSON output is unchanged, including
with `--top N`. The entry point also starts with `#!/usr/bin/env dotnet` because
multi-file apps report CA2266 without it, and every file keeps the UTF-8 BOM
required by `.editorconfig`. The documented `dotnet run Find-UntestedSources.cs`
invocation is unchanged. `#:include` requires .NET SDK 10.0.300 or later, which
the skill's SDK 11 prerequisite already covers.

These helpers are repository-owned, not checked by `gh copilot-curate verify`.
On refresh, compare upstream's single file with all three files and port any
upstream changes into the split layout. Preserve the C# encoding. The manifest's
include list keeps updates from overwriting them.

In this checkout, the documented command currently fails with `NU1008` because
the file app inherits central package management while specifying a package
version. To run it with the repo-local SDK without those inherited build settings,
use the following from the repository root:

```sh
./.dotnet/dotnet run .agents/skills/find-untested-sources/scripts/Find-UntestedSources.cs -p:ImportDirectoryBuildProps=false -p:ImportDirectoryBuildTargets=false -p:ManagePackageVersionsCentrally=false -p:PublishAot=false -- <repo-root> [--top N]
```

[Test generation guidance](../../.github/skills/code-testing/unit-test-generation.prompt.md)
adapts the retained workers' relative links to the `.agents/skills`
installation layout. The `code-testing` and `code-testing-agent` skills and
the `test-engineer` and `code-testing-generator` orchestrators are intentionally
not installed. References to those entry points in unmodified upstream guidance
do not make them available; handle test-generation requests directly instead.

## Repository-maintained testing skills

These skills retain their testing functionality without referrals to removed
framework/platform migration skills. They are excluded from upstream curation
updates to preserve that routing.

Framework/platform migration plugins remain intentionally absent.

- [MTP hot reload](mtp-hot-reload/SKILL.md) - Iterate on test fixes without rebuilding.
- [Running .NET tests](run-tests/SKILL.md) - Detect the current runner and select compatible commands.
- [Test filter syntax](filter-syntax/SKILL.md) - Reference filter syntax by platform and framework.
- [Test platform detection](platform-detection/SKILL.md) - Reference runner and framework detection.
- [Writing MSTest tests](writing-mstest-tests/SKILL.md) - Write and modernize MSTest tests without major-version migrations.
- [Test anti-patterns](test-anti-patterns/SKILL.md) - Diagnose test quality without offering an unavailable framework/version migration workflow.
- [Test tagging](test-tagging/SKILL.md) - Classify/tag tests while keeping framework/platform migrations out of scope.
- [Static dependency migration](migrate-static-to-wrapper/SKILL.md) - Replace static dependencies with testable abstractions, not test frameworks.

## Repository-maintained MSBuild guidance

Use [msbuild](msbuild/SKILL.md) as the general entry point.
The legacy `binlog-failure-analysis`, `binlog-generation`, `build-perf-baseline`,
`build-perf-diagnostics`, `eval-performance`, `extension-points`,
`incremental-build`, and `msbuild-antipatterns` skills have compact activation
descriptions; their original scope, routing rules, and full procedures remain in
their bodies.

- [copy-to-output-directory](copy-to-output-directory/SKILL.md): compatibility redirect to the umbrella's copy-mode reference.

These nine `SKILL.md` files are excluded from upstream curation; supporting
references remain managed. Compare the excluded files explicitly against
`plugins/dotnet-msbuild/skills/` in `dotnet/skills` during refreshes, preserving
their scope and correctness rules.

Paths shown in code spans are relative to the [repository root](../../).
