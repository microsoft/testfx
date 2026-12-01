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

## Alternatives and decision

- **One combined health/value/janitor workflow:** rejected because the evidence sources, cadence, audience, and action thresholds differ. Separate workflows keep failures, adoption observations, and instruction edits from being conflated.
- **Output volume or an AI's own success claim as value:** rejected because neither demonstrates the intended repository outcome.
- **Audit every instruction file on every run:** rejected due the measured corpus size and existing general-quality workflows. The janitor instead uses deterministic round-robin batches over active instruction sources.
- **Autonomous edits to any instruction file:** rejected. PRs are limited to repository-owned, non-generated instruction paths; findings in managed, protected, or workflow-source files require a human-reviewed issue because workflow changes also require recompilation.

## Validation and demonstration

Source state: base commit `510649f7b0b3a16939aa18a103b4b32166637fb6` plus the
uncommitted implementation patch. The SHA-256 of all changed implementation
files (excluding this decision record) is
`693169761785e7ae1696b10830ec9c52628b877fb6575066cc32e8627ab44128`.

| Requirement / risk | Automated evidence | Rendered check / gap |
| --- | --- | --- |
| Health uses correct run windows, denominators, heartbeat grace, and failure grouping | `python .github/scripts/test_agentic_workflow_health.py` — exit 0, 9 tests passed | No live workflow dispatch or GitHub issue publication |
| Adoption classifies only observed lifecycle outcomes and preserves uncertainty | Included in the health collector suite; merged, human-completed, expired, unverified, partial-error, and truncation cases are covered | No live cohort report; lifecycle observations are not causal value evidence |
| Janitor stays within its source and edit boundaries | `python .github/scripts/test_instructions_janitor.py` — exit 0, 5 tests passed | No live model run or safe-output PR |
| New workflows assign the native GitHub Issue Type | `python .github/scripts/test_agentic_workflow_issue_types.py` — exit 0, 1 test passed | Static configuration validation does not prove hosted output application |
| Generated workflows retain repository action pins | Pinned gh-aw v1.2.2 strict compilation and ShellCheck — 3 workflows succeeded, 0 warnings; ShellCheck processed 174 run-step resources. `python .github/scripts/check_action_pins.py` passed with 3,096 references across 63 files. | Compilation and local checks do not prove runtime output application |
| Patch is whitespace-clean | `git diff --check` — exit 0 | Not applicable |

### Test-value evidence

The same focused test methods passed against the implementation and failed at
their intended assertions in isolated source mutations. Each counterfactual
SHA-256 covers the copied test/source set for that experiment:

| Test | Counterfactual mutation and SHA-256 | Observed result |
| --- | --- | --- |
| `AgenticWorkflowHealthTests.test_disabled_schedule_is_not_misreported_as_a_missed_heartbeat` | Disabled-schedule handling allowed to become a missed heartbeat; `6ab77c6440f6a8f2004b171db38c6a2a30a1548879ddb0b23cfa8458e74039e4` | One selected test failed because the disabled workflow was classified as missed. |
| `AgenticWorkflowHealthTests.test_adoption_signals_require_a_minimum_decision_sample` | Minimum decided-output threshold lowered from five to four; `41cbcf096606923d26826ff0eb0dda7ce500f233e047c954fa1d3243a2d67662` | One selected test failed because the four-output sample incorrectly received `low_adoption`. |
| `InstructionsJanitorTests.test_curated_and_generated_content_is_excluded` | Curated-source exclusion removed; `6ba56dc6cd718aae73d965b3996a90dc97b20fe64602a48e69189cfb9cc06be8` | One selected test failed because `.github/instructions/copilot-curate.instructions.md` entered the source inventory. An initial harness matcher expected the wrong failure text; the corrected run confirmed the intended assertion. |
| `AgenticWorkflowIssueTypeTests.test_created_issues_receive_the_native_task_type` | Health workflow's native type changed from `Task` to `Bug`; `1f404cdb04160ea767d8ce7fedca865b3e1c7964b660551970ed3f4316e652cd` | One selected test failed on the `Task` versus `Bug` mismatch. |
| `AgenticWorkflowHealthTests.test_discussion_close_reasons_are_not_misclassified_as_adoption` | Duplicate-discussion handling removed; `17ce2c9a304a2f62b1423fecdd5e5d8a98e3ce4887a0be0f50044fc6a672c0e5` | One selected test failed because `DUPLICATE` was classified as generic `closed`; the test passes with the fix. |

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
