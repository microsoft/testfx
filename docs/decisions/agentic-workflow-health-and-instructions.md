# Agentic workflow health and instruction maintenance: research and decisions

## Problem and contract

Add separate, low-noise workflows for operational health and instruction drift:

- **Agent Job Health** measures GitHub Actions run outcomes and scheduled-workflow heartbeats. It opens or updates an issue only for a novel, actionable failure; otherwise it uses `noop`.
- **Agentic Workflow Adoption** reports observable lifecycle states of workflow-attributed issues, PRs, and discussions. This is an adoption proxy, not a measure of workflow value, causal impact, or maintainer time saved. It must not recommend tuning or retirement from sparse or incomplete evidence.
- **Instructions Janitor** periodically audits a bounded, rotating set of active repository instruction sources. It may propose a narrow, human-reviewed PR for a directly evidenced, low-risk correction, or create one actionable issue when a decision or protected path is involved. It must not rewrite managed or generated content.

All three keep the agent job read-only, gather required GitHub evidence deterministically before inference, use only configured safe outputs, and use `noop` when evidence does not justify a visible action. No workflow is dispatched during implementation.

## Research and experiments

### 2026-12-01 — Repository scope and prior art

- The repository has an existing daily Repository Quality Improver, plus dedicated Markdown linting and link-checking workflows. A general janitor would overlap those systems, so the new janitor is limited to semantic instruction drift and a rotating source subset.
- The measured instruction-oriented source inventory includes 38 workflow Markdown files (500,650 bytes), 20 agent prompts (255,003 bytes), and 11 `.github/skills` documents (118,424 bytes), before root instructions. A full-corpus review on every run would be unnecessarily large.
- Root `AGENTS.md` includes a `gh-copilot-curate` managed section; `.agents/skills` contains repository-owned and curated upstream material with separate curation rules. The janitor must exclude `.agents/skills`, generated lock files, and managed sections from autonomous edits.
- Existing deterministic data-collection patterns are in `.github/workflows/weekly-issue-activity.md`; `link-checker.md` demonstrates path-restricted safe-output PRs; `.github/workflows/README.md` requires strict compilation and action-pin checks.

### 2026-12-01 — gh-aw measurement capability

- The repository pins gh-aw v1.2.2. Its workflow documentation supports deterministic pre-agent collection, `gh-proxy`, read-only agent access, and safe outputs.
- The pinned gh-aw v1.2.2 binary does not provide a standalone `gh aw value` command (`gh-aw.exe value --help` returns `unknown command "value"`). It does support custom value graders, but those require a direct outcome metric backed by accepted evidence in the unified session; lifecycle observations alone do not satisfy that contract ([pinned intent guidance](https://github.com/github/gh-aw/blob/v1.2.2/.github/aw/intent.md#infer-operational-value)).
- Decision: name the second workflow **Agentic Workflow Adoption**. Report only attributable lifecycle observations, explicitly mark missing or uncertain evidence, and do not infer causal value or efficacy. A direct operational-value grader remains a separate future design requiring a defensible, independently verifiable outcome metric.

### 2026-12-01 — Discussion close reasons

- GitHub's [GraphQL Discussions schema](https://docs.github.com/en/graphql/reference/discussions) exposes `stateReason` values including `DUPLICATE`, `OUTDATED`, and `RESOLVED`. The collector already treated outdated discussions as superseded and resolved discussions as a distinct non-adoption outcome, but routed duplicate discussions to generic `closed`.
- Decision: classify duplicate discussions as superseded too, and add a regression case using the schema's uppercase enum values. This preserves the rule that a closed discussion is not evidence of adoption or rejection. The regression test failed before the fix and passed afterward.

### 2026-12-01 — Review feedback and output credential

- Corrected job annotation lookup to use the job's `check_run_url`; absent or malformed check-run identity remains unknown rather than querying with an Actions job ID. The health workflow now grants `checks: read`.
- Closure enrichment now covers closed pull requests, preserves GraphQL closure reasons, and identifies the actor type. Only verified human users count as human decisions; automated and unknown actors remain unverified. Expired pull requests count as expired unless merged.
- Issue and discussion searches include both `app/github-actions` and the documented `nohwnd-bot` publisher identity. Workflow-marker attribution remains the source of workflow ownership.
- The janitor excludes gh-copilot-curated agent prompts from audit inputs and scope metadata, limits safe-output PRs to repository-owned guidance, and partitions eligible sources into byte-bounded batches before rotating so every source gets a turn.
- The compiled janitor output uses the existing `BACKPORT_MACHINE_USER_PAT` secret only in `jobs.safe_outputs` for PR checkout, branch push, and the safe-output handler; the agent job does not receive it. The generated handler is constrained to `microsoft/testfx`, `nohwnd-bot/testfx`, base `main`, `instructions-janitor/*` branches, and the existing narrow file allowlist. The compiler's restricted-secret warning is expected and requires the accompanying PR security note. This reuses the repository-documented ResourceLock publisher credential; it does not add a secret or grant the agent write access.

### 2026-12-01 — Review feedback on health windows and attribution

- Accepted five collector corrections: heartbeat history must cover two expected fires for sparse schedules, begin at workflow registration, and exclude the grace-period runs from older expected fires; longer heartbeat history must not widen the separate seven-day run comparisons; annotations belong only to their originating failure cluster; and normalized issues, PRs, and discussions must be filtered to the exact cohort interval.
- Heartbeat history expands from seven days until it includes two due fires, bounded by the workflow registration date and an eight-year maximum. If registration is unknown or fewer than two fires have occurred, the heartbeat is `insufficient_history`, not a missed-run finding. Seven-day run outcome comparisons remain clamped to their original intervals.
- The Agent Job Health instructions now explain cadence-aware heartbeat history, registration and grace boundaries, and the insufficient-history outcome. The collector groups annotations by workflow/phase/step and increments each run once per key. Adoption filters normalized records to `[since, now]` before closure enrichment and summarization.

## Alternatives and decision

- **One combined health/value/janitor workflow:** rejected because the evidence sources, cadence, audience, and action thresholds differ. Separate workflows keep failures, adoption observations, and instruction edits from being conflated.
- **Output volume or an AI's own success claim as value:** rejected because neither demonstrates the intended repository outcome.
- **Audit every instruction file on every run:** rejected due the measured corpus size and existing general-quality workflows. The janitor instead uses deterministic round-robin batches over active instruction sources.
- **Autonomous edits to any instruction file:** rejected. PRs are limited to repository-owned, non-generated instruction paths; findings in managed, protected, or workflow-source files require a human-reviewed issue because workflow changes also require recompilation.

## Validation and demonstration

Source state: original implementation base commit
`510649f7b0b3a16939aa18a103b4b32166637fb6` plus the implementation and review
fixes in this PR. Review-fix counterfactuals use the PR base commit
`573fd55076e252999f2c5b6c25ad29198d6740e1` with the current regression tests
retained.

| Requirement / risk | Automated evidence | Rendered check / gap |
| --- | --- | --- |
| Health uses correct run windows, denominators, heartbeat grace, and failure grouping | `python -B .github/scripts/test_agentic_workflow_health.py -v` — exit 0, 22 tests passed. Coverage includes `test_weekly_heartbeat_uses_two_expected_fires_outside_the_seven_day_window`, `test_new_workflow_heartbeat_starts_at_registration_and_waits_for_two_fires`, `test_grace_period_run_does_not_cover_older_missed_fires`, `test_job_health_fetches_runs_for_the_cadence_aware_history_window`, `test_long_heartbeat_history_does_not_expand_seven_day_run_comparisons`, `test_failure_annotations_are_scoped_to_job_cluster_and_runs_count_once_per_key`, and `test_adoption_filters_issues_prs_and_discussions_to_exact_time_window`, plus the earlier collector regressions | No live workflow dispatch or GitHub issue publication |
| Adoption classifies only observed lifecycle outcomes and preserves uncertainty | Included in the health collector suite; merged, human-completed, expired, unverified, partial-error, and truncation cases are covered | No live cohort report; lifecycle observations are not causal value evidence |
| Janitor stays within its source and edit boundaries | `python -B .github/scripts/test_instructions_janitor.py -v` — exit 0, 8 tests passed, including `test_curated_agents_are_excluded_from_audit_sources`, `test_pr_file_allowlist_only_includes_repository_owned_guidance`, and `test_byte_limited_batches_cover_every_source_before_repeating` | No live model run or safe-output PR |
| New workflows assign the native GitHub Issue Type | `python .github/scripts/test_agentic_workflow_issue_types.py` — exit 0, 1 test passed | Static configuration validation does not prove hosted output application |
| Generated workflows retain repository action pins and least-privilege output credentials | Pinned gh-aw v1.2.2 strict compilation and ShellCheck — 3 workflows succeeded; ShellCheck processed 174 run-step resources. One expected restricted-secret warning identifies the new janitor use of the existing `BACKPORT_MACHINE_USER_PAT`; the compiled lock confines it to the safe-output job. After the heartbeat update, `& "$env:TEMP\ajh\v122\gh-aw.exe" compile agent-job-health --strict --no-check-update --shellcheck` exited 0 with 1 workflow compiled and 0 warnings. `python -B .github/scripts/check_action_pins.py` passed with 3,096 references across 63 files. | Compilation and local lock inspection do not prove hosted credential availability or safe-output application |
| Patch is whitespace-clean | `git diff --check` — exit 0 | Not applicable |

### Test-value evidence

For the original implementation, the same focused test methods passed against
the feature and failed at their intended assertions in isolated source
mutations. Each counterfactual SHA-256 covers the copied test/source set for
that experiment:

| Test | Counterfactual mutation and SHA-256 | Observed result |
| --- | --- | --- |
| `AgenticWorkflowHealthTests.test_disabled_schedule_is_not_misreported_as_a_missed_heartbeat` | Disabled-schedule handling allowed to become a missed heartbeat; `6ab77c6440f6a8f2004b171db38c6a2a30a1548879ddb0b23cfa8458e74039e4` | One selected test failed because the disabled workflow was classified as missed. |
| `AgenticWorkflowHealthTests.test_adoption_signals_require_a_minimum_decision_sample` | Minimum decided-output threshold lowered from five to four; `41cbcf096606923d26826ff0eb0dda7ce500f233e047c954fa1d3243a2d67662` | One selected test failed because the four-output sample incorrectly received `low_adoption`. |
| `InstructionsJanitorTests.test_curated_and_generated_content_is_excluded` | Curated-source exclusion removed; `6ba56dc6cd718aae73d965b3996a90dc97b20fe64602a48e69189cfb9cc06be8` | One selected test failed because `.github/instructions/copilot-curate.instructions.md` entered the source inventory. An initial harness matcher expected the wrong failure text; the corrected run confirmed the intended assertion. |
| `AgenticWorkflowIssueTypeTests.test_created_issues_receive_the_native_task_type` | Health workflow's native type changed from `Task` to `Bug`; `1f404cdb04160ea767d8ce7fedca865b3e1c7964b660551970ed3f4316e652cd` | One selected test failed on the `Task` versus `Bug` mismatch. |
| `AgenticWorkflowHealthTests.test_discussion_close_reasons_are_not_misclassified_as_adoption` | Duplicate-discussion handling removed; `17ce2c9a304a2f62b1423fecdd5e5d8a98e3ce4887a0be0f50044fc6a672c0e5` | One selected test failed because `DUPLICATE` was classified as generic `closed`; the test passes with the fix. |

Review-fix counterfactual: `573fd55076e252999f2c5b6c25ad29198d6740e1`
production sources and workflow source, with the current tests retained in an
isolated temporary directory. A `python -B -` harness used `git show` to copy
the base files and ran each selector individually. All nine selected tests
executed once and failed at assertions distinguishing the reported defect:

| Test | Pre-fix assertion failure |
| --- | --- |
| `test_job_annotations_use_check_run_id_not_actions_job_id` | Requested check-run ID `98765` was replaced by Actions job ID `7`. |
| `test_missing_check_run_url_keeps_annotations_unknown` | An annotation result was returned despite the missing check-run URL. |
| `test_expired_pull_requests_count_as_expired_but_merged_prs_remain_merged` | The expired PR was not counted as expired. |
| `test_automated_or_unknown_closers_are_unverified_for_both_issue_decisions` | Automation and an unknown actor type entered the decision denominator. |
| `test_machine_user_published_outputs_are_discovered_and_attributed_by_marker` | The publisher search omitted `author:nohwnd-bot`. |
| `test_graphql_closure_reason_supplies_missing_search_reason` | The GraphQL `COMPLETED` reason did not produce a decided output. |
| `test_curated_agents_are_excluded_from_audit_sources` | Curated agent prompts appeared in the source inventory. |
| `test_pr_file_allowlist_only_includes_repository_owned_guidance` | The source allowed every `.github/agents/**` file. |
| `test_byte_limited_batches_cover_every_source_before_repeating` | The same first two documents were selected repeatedly; five sources were expected across three runs. |

For the follow-up health-window and attribution fixes, a `python -B -` harness
copied the current collector and tests into isolated temporary directories and
applied one targeted behavior-removal mutation per selector. The cluster
counterfactual restored the `cluster_failures` implementation from
`dba719f7257a2beb2a4719ccc0972585ea183f67`; the other mutations independently
removed the corresponding new boundary or behavior. Each selected test ran
once and failed at its intended assertion (exit 1); the corrected
implementation passes in the 22-test health suite. Each SHA-256 fingerprints
the mutated collector source concatenated with the test file:

| Test | Targeted counterfactual and observed failure | SHA-256 |
| --- | --- | --- |
| `test_weekly_heartbeat_uses_two_expected_fires_outside_the_seven_day_window` | Fixed heartbeat lookback at seven days; expected `missed`, got `insufficient_history`. | `c64486c0555d89d5d8a3c8cd1bac0ebb187504f6eeaa2178330e6b1be382f545` |
| `test_new_workflow_heartbeat_starts_at_registration_and_waits_for_two_fires` | Removed the registration lower bound; expected `insufficient_history`, got `missed`. | `f889d73ceb92d538602cd7de0202af34c5a00057fd5febe57b0180115d0d7636` |
| `test_grace_period_run_does_not_cover_older_missed_fires` | Included grace-period runs in heartbeat matching; expected `missed`, got `ok`. | `5c1e46716d02fecde0373fed343ce95514cf197410ac08a56186e20ba2ef4e6d` |
| `test_job_health_fetches_runs_for_the_cadence_aware_history_window` | Reverted run fetch to the 14-day comparison start; expected the August history start, got November. | `c181369630245e0fd9976f3cdbd54724a0b8e0180dafbaeb24cea2460705453b` |
| `test_long_heartbeat_history_does_not_expand_seven_day_run_comparisons` | Allowed fetched cadence history into the previous-week comparison; expected one counted run, got three. | `9bd8284c3665f717609cb179e02c4467c5f31cfbe0dc57aae5ba95f486122b94` |
| `test_failure_annotations_are_scoped_to_job_cluster_and_runs_count_once_per_key` | Restored the prior cross-job annotation aggregation; agent diagnostics were displaced by activation diagnostics. | `b039033b6a8d481e45407d09dcc6897829d77430bed7772ee0fa3f2159cb7116` |
| `test_adoption_filters_issues_prs_and_discussions_to_exact_time_window` | Disabled the exact cohort-window filter; expected six outputs, got ten. | `3ef8b4ef140e089e80e845fa5047c380b57d53c05d014a80a8743c225399aac1` |

No hosted workflow was dispatched, and no safe-output issue or PR was applied
or read back. These local checks establish collector behavior, source guards,
compilation, and action-pin consistency only; they do not establish live
GitHub permissions, safe-output behavior, or maintainer acceptance.

## Open questions

- Revisit a true operational-value report only when a direct, independently
  verifiable outcome metric can be specified and frozen before examining its
  cohort. The pinned toolchain supports custom graders, but lifecycle
  observations alone are not a defensible value metric.
- Live scheduled behavior, safe-output permissions, and human acceptance remain unverified until an authorized run is reviewed.
