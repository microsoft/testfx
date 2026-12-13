# Localization untranslated-target baseline

## Problem and contract

The localization workflow validates XLIFF structure, neutral-resource
correspondence, placeholders, and locked tokens, but does not prevent unfinished
translations (`target state="new"`) from accumulating. Keep the existing backlog
buildable while making any increase in the non-Czech locale catalogs visible and
blocking in the existing localization workflow.

The issue comment on [#9222](https://github.com/microsoft/testfx/issues/9222#issuecomment-7425833859)
reported 468 unfinished targets. On the current checkout, after the December 7,
2026 OneLocBuild localization sync, XML parsing finds 110 unfinished targets
across eight source projects and 48 locale catalogs. The gate uses the committed
current per-project counts as a baseline; a project absent from that baseline
has an allowed count of zero. Czech catalogs (`*.cs.xlf`) are excluded, matching
the reported counting convention.
Lower counts are always allowed. Raising a baseline requires an explicit,
reviewed baseline update.

## Research and experiments

- 2026-12-07: Read the issue and follow-up comment, `.github/workflows/check-localization.yml`,
  `.github/scripts/check_localization.py`, its 41 existing unit tests, and the
  localization validation guidance. The workflow already runs for `.resx` and
  `.xlf` changes, but the checker has no `state="new"` threshold.
- 2026-12-07: Ran `python .github\scripts\test_check_localization.py` (41 passed,
  exit 0) and `python .github\scripts\check_localization.py` (364 catalogs
  checked, clean, exit 0) before changes.
- 2026-12-07: Independently parsed all 336 non-`*.cs.xlf` catalogs with Python
  XML and counted 110 unfinished direct translation targets in eight source
  projects. The result differs from the issue comment's 468 because the current
  checkout includes a later localization sync; use the current source snapshot,
  not the stale reported total, as the baseline.

## Alternatives and decision

| Choice | Alternative considered | Decision |
| --- | --- | --- |
| Compare each source project's current count with a checked-in baseline. | Fail on any unfinished target. | Keep CI green for existing translator-owned backlog while preventing aggregate project backlog growth. |
| Use the existing localization workflow and checker. | Add a separate workflow or compare every catalog to its own baseline. | The existing workflow already covers localization changes; a project-level baseline directly follows the issue's recommendation without hundreds of per-catalog entries or a second workflow. |
| Require an intentional baseline edit when a project's count grows. | Dynamically compare with the PR base. | A fixed reviewed baseline also protects pushes and manual runs and makes the accepted backlog explicit in source control. |

This gate is a guardrail, not a translation-quality check or a replacement for
OneLoc handoff. It does not generate translations, edit XLIFF, or change runtime
behavior. Baseline updates should be limited to approved additions or a
re-baseline after localization work.

## Validation and demonstration

The change is nonvisual and only affects the CI localization check; no rendered
surface or media applies. The implementation and tests were validated in
worktree state based on `bcef1a410b3d6fd6e72d012ed2d5a41e797ec3ed`. The
implementation patch identity is SHA-256
`8e80f27f53eafd91a2690da645f42fe2078585e8757d86f1618ce81b5ee45c4f`. It hashes
the tracked checker/test/workflow diff from the base plus the untracked baseline
JSON, excluding this decision record. Reproduce it with SHA-256 over the bytes
shown below, where `git_diff_binary` is the binary Git diff for the checker,
test, and workflow against the base.

```python
b"testfx-localization-guard-patch-v1\0" + base_sha + b"\0" + git_diff_binary \
    + b"\0untracked\0.github/scripts/localization-untranslated-target-baseline.json\0" \
    + baseline_json_bytes
```

- `python .github\scripts\test_check_localization.py`: 47 tests passed, exit 0.
  The new contract is directly asserted by
  `test_untranslated_target_growth_exceeds_project_baseline`,
  `test_source_project_growth_uses_project_root_for_baseline`,
  `test_untranslated_target_at_or_below_project_baseline_is_allowed`,
  `test_untranslated_targets_are_aggregated_across_project_catalogs`,
  `test_csharp_source_catalog_is_excluded_from_untranslated_baseline`, and
  `test_untranslated_target_baseline_rejects_invalid_counts`.
- `python .github\scripts\check_localization.py`: 364 catalogs checked, exit 0;
  the current counts are within the committed project baselines.
- **Targeted behavior-removal counterfactual:** retained
  `test_source_project_growth_uses_project_root_for_baseline` and monkeypatched
  `CHECK.validate` to call the original structural validator without passing the
  baseline. The selected test executed and failed at its expected
  `untranslated-target-growth` assertion (expected one finding, got none);
  selected/executed 1, passed 0, failed 1, skipped 0; test process exit 1.
  This demonstrates test sensitivity to the missing guard, not a pristine-base
  run.
- Final `git diff --check`: passed, exit 0. The GitHub workflow was not
  dispatched; local execution does not establish a live CI result.

### Review corrections

On 2026-12-07, against parent
`3a740c0062aac818bfbe28cbb4c06a9c3e35be7f` and checker/test diff SHA-256
`c3671a2266e33487aa727d557cbae66f9db3aad345d7e4f208ccbdbe0dc78f18`
(`git diff --binary HEAD -- .github/scripts/check_localization.py
.github/scripts/test_check_localization.py`), the direct-target regression
exposed the false positive before the fix:

- `python .github\scripts\test_check_localization.py LocalizationTests.test_untranslated_baseline_ignores_alternative_targets LocalizationTests.test_cli_fails_for_untranslated_target_growth`:
  exit 1, two executed, one failed and one passed. The failure was the
  unexpected `untranslated-target-growth` finding for a completed direct target
  with an unfinished alternative.
- With the correction, `python .github\scripts\test_check_localization.py`:
  exit 0, 49 passed; `python .github\scripts\check_localization.py`: exit 0,
  364 catalogs checked.
- In an isolated temporary directory, copied the checker and tests, removed only
  the baseline argument from the CLI call to `validate`, then executed
  `python <temporary>\test_check_localization.py LocalizationTests.test_cli_fails_for_untranslated_target_growth`.
  The selected test executed and failed (expected exit 1, got exit 0; one
  failed, zero skipped). This is a targeted behavior-removal counterfactual, not
  a pristine-base comparison.

## Open questions

None. The guard allows actual counts below the checked-in ceiling; to ensure
completed translations permanently reduce the allowance, maintainers must lower
the corresponding baseline explicitly.
