# Skipped tests and the pass rate: research and decisions

## Problem and contract

[#13145](https://github.com/microsoft/testfx/issues/13145) asked for
`--report-exclude-skipped` and `--console-exclude-skipped` options that leave
skipped tests out of report files and console totals. The user's real problem is
the Azure DevOps **Tests** tab. A run where every executed test passed shows a
pass rate below 100% when it contains skipped tests: explicit-only xUnit.net
tests that were not requested, and environment-dependent `Assert.Skip` calls.
Trend charts then show a moving percentage instead of a flat 100%.

Confirmed requirements:

- Skipped tests must not hide real problems. A run that tested nothing because
  its environment was missing must not look like a clean pass.
- All outputs of one run (console, TRX, JUnit, CTRF, HTML, CI publishers, exit
  code) must keep agreeing on what happened.
- Reports must stay compatible with existing TRX/JUnit consumers.

Non-goals: a new test-node state for explicit tests (see
[#2538](https://github.com/microsoft/testfx/issues/2538)) and changing the exit
code or `--zero-tests-policy` semantics.

## Research and experiments

### 2026-12-24/26 — What a skip means

Every skip mechanism is a condition. MSTest's `[Ignore]`, `[OSCondition]`,
`[CICondition]`, `[ArchitectureCondition]`, `[ExecutableCondition]` and
`[MemberCondition]` all derive from `ConditionBaseAttribute` and produce an
ignored (skipped) result when the condition is not met
(`src/MSTest/MSTestAdapter.PlatformServices/Helpers/AttributeHelpers.cs`).
`Assert.Inconclusive` also maps to skipped unless `MapInconclusiveToFailed` is
set (`src/MSTest/MSTest.TestAdapter/Helpers/UnitTestOutcomeHelper.cs`). An
explicit-only test is a condition on the invocation ("was this test selected").
A runtime `Assert.Skip` is the same condition written inline.

The issue distinguished "doesn't normally run" from "was supposed to run but
didn't". That distinction depends on the environment, not on the test or the
skip API: the same `Assert.Skip` is correct on a machine without the dependency
and a defect on a CI agent that should have it. No framework-reported category
can express it. The conclusion is that a test which should have run but could
not must **fail**, so every skip means "not applicable in this run".

### 2026-12-26 — How Azure DevOps reads skipped results

Source: the public agent's legacy readers in
[microsoft/azure-pipelines-agent](https://github.com/microsoft/azure-pipelines-agent),
`src/Agent.Worker/TestResults/Legacy/TrxResultReader.cs` and
`JunitResultReader.cs`. The hosted PublishTestResults task may use a newer
library; this mapping was not re-verified against it.

| Source | Value | Azure DevOps outcome |
| --- | --- | --- |
| TRX `outcome` | `failed` or missing | Failed |
| TRX `outcome` | `passed` | Passed |
| TRX `outcome` | `inconclusive` | Inconclusive |
| TRX `outcome` | any other value | NotExecuted |
| JUnit | `<skipped/>` | NotExecuted |

Azure DevOps counts NotExecuted ("Others") in the pass-rate denominator, but
excludes `NotImpacted` and *Not applicable* results
([ResultsSummaryByOutcome](https://learn.microsoft.com/javascript/api/azure-devops-extension-api/resultssummarybyoutcome),
[test runs](https://learn.microsoft.com/azure/devops/test/test-runs)). No TRX or
JUnit value reaches those outcomes, so a report producer cannot make a skipped
test pass-rate neutral.

### 2026-12-26 — TRX outcome semantics

`vstst.xsd` (shipped with Visual Studio under `Xml\Schemas`) defines
`TestOutcome` as 14 bare enumeration values without descriptions. VSTest's
TrxLogger `ObjectModel/TestOutcome.cs` documents them. None of them means
"skipped": `NotExecuted` is described as a user gesture such as stopping the run,
and `NotRunnable` as "had its chance to be executed but was not". VSTest's
`Converter.ToOutcome` writes Skipped, None and NotFound as `NotExecuted`, and the
MTP TRX report does the same (`TrxReportEngine.Results.cs`).

`NotRunnable` reads closer to a condition-based skip, but existing consumers
treat it as a failure: dorny/test-reporter's `dotnet-trx-parser.ts` reports every
outcome other than `Passed`, `PassedButRunAborted`, `NotExecuted` and
`Inconclusive` as failed, the MTP `agent-trx` tool classifies `NotRunnable` as a
failure (`AgentTrxTool.cs`), and MSTest uses NotRunnable for invalid tests
(`MapNotRunnableToFailed` defaults to `true`). Azure DevOps folds it into
NotExecuted anyway. `Inconclusive` would also still count in the Azure DevOps
denominator and would conflate skipped tests with unresolved verdicts.

## Alternatives and decision

| Option | Outcome |
| --- | --- |
| Exclude skipped tests from reports and console totals (the #13145 proposal) | Rejected. It hides every skip by state, including forgotten `[Ignore]` and misconfigured environments. Two switches let the console and the reports disagree, and the exit code and CI publishers still count skips. |
| Skip categories (`explicit`, `condition`, `dynamic`) reported by frameworks | Rejected for now. Categories describe the mechanism, not whether the skip was expected, so they do not solve the problem. Reconsider if a consumer needs to act on the mechanism. |
| Map skipped tests to `NotRunnable` or `Inconclusive` in TRX | Rejected. Breaks existing TRX consumers and does not change the Azure DevOps pass rate. |
| Keep reporting skipped tests as `NotExecuted`; document the semantics; ask Azure DevOps to exclude skipped results from the pass rate | **Chosen.** Our outputs are already correct and consistent with VSTest. The calculation belongs to the consumer. |

The Azure DevOps request is
[microsoft/azure-pipelines-tasks#23009](https://github.com/microsoft/azure-pipelines-tasks/issues/23009).
Interim options for users: keep the trait plus `--filter` workaround for
explicit-only tests, or compute `passed / (passed + failed)` from Azure DevOps
Analytics.

Reconsider if Azure DevOps declines the change: the
`Microsoft.Testing.Extensions.AzureDevOpsReport` publisher calls the REST API
directly and could publish skipped results with a pass-rate-neutral outcome
behind an opt-in. Also reconsider a skipped-count guard (similar to
`--minimum-expected-tests`) if users ask to detect sudden increases in skipped
tests.

## Validation and demonstration

Documentation-only change: the [glossary](../glossary.md#skipped-test) entry and
this record. No product behavior changed, so no tests or media apply. The
Azure DevOps mapping above comes from source inspection; it was not verified
against a live Azure DevOps project.

## Open questions

- Whether the hosted PublishTestResults task uses the same outcome mapping as
  the legacy reader.
- The Azure DevOps team's response to the pass-rate request.
