---
name: Agentic Workflow Adoption
description: Summarize human-visible lifecycle signals for attributable agentic workflow outputs
intent: Help maintainers inspect whether published agentic-workflow outputs receive observable human adoption without presenting lifecycle proxies as causal value.
on:
  schedule: weekly on monday
  workflow_dispatch:
permissions:
  actions: read
  contents: read
  discussions: read
  issues: read
  pull-requests: read
  copilot-requests: write
network:
  allowed: []
tools:
  bash: [cat]
  edit: false
  github: false
steps:
  - name: Collect attributed workflow output outcomes
    env:
      GH_TOKEN: ${{ secrets.GITHUB_TOKEN }}
      REPOSITORY: ${{ github.repository }}
    run: |
      set -euo pipefail
      python .github/scripts/agentic_workflow_health.py adoption \
        --repository "$REPOSITORY" \
        --days 56 \
        --output-dir /tmp/gh-aw/agent/data
safe-outputs:
  threat-detection:
    enabled: ${{ needs.agent.outputs.output_types != '' }}
    model: detection
    engine:
      id: copilot
  create-issue:
    title-prefix: "[agentic-workflow-adoption] "
    labels: [type/automation]
    close-older-issues: true
    max: 1
  set-issue-type:
    allowed: [Task]
    target: "*"
    required-labels: [type/automation]
    required-title-prefix: "[agentic-workflow-adoption] "
    max: 2
  noop:
    report-as-issue: false
---

# Agentic Workflow Adoption

Report the 56-day rolling lifecycle observations in
`/tmp/gh-aw/agent/data/workflow-adoption.json`. The cohort ends at the collector's
UTC generation time. Use only its data; do not query GitHub or invent missing
outcomes.

This report is an **adoption proxy**, not an operational-value score, causal
impact estimate, or measure of maintainer time saved. It covers only issues,
pull requests, and discussions attributed by gh-aw workflow markers. No-op runs
and comments on existing items are outside the denominator. A merged PR or
human-closed completed issue is an observable action, not proof the workflow
caused a repository improvement. A closed unmerged PR, an unverified issue
closure, and a resolved discussion must not be called a rejection or adoption.

Create one rolling issue only when at least one attributable output exists.
Report per-workflow counts by output kind and lifecycle outcome, the
`decision_adoption_rate` only with its exact numerator and denominator, and
the sample size. Treat fewer than five decided outputs as insufficient for
comparative claims. Distinguish open/pending, expired, superseded, rejected,
and unverified outcomes; include data-quality notes and representative output
links. Comments/reactions are engagement context only, not evidence of value.

Do not rank workflows, recommend tuning or retirement, claim effectiveness, or
extrapolate across workflows from these proxies. If collection is incomplete,
make the affected unknowns explicit and do not interpret a partial count as a
complete cohort. For the report issue, use a unique `temporary_id` in
`create_issue`, then call `set_issue_type` with `issue_number` set to that ID
prefixed with `#` and `issue_type: "Task"`. Do not use the custom `fields`
array for the native issue type or add a `type/task` label. If no attributable
outputs exist, call `noop` with the evaluated window and reason.
