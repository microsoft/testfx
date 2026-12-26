# Azure DevOps history in TestFx CI

## Contract

Exercise flaky-failure annotations and historical slow-test thresholds in trusted TestFx Azure Pipelines jobs without changing test outcomes. Forks and other jobs without credentials must keep ordinary reports but must not ask the extension to query history. An explicitly configured external consumer still receives the extension's existing diagnostics.

## Research and alternatives

- The parent fix ([#13113](https://github.com/microsoft/testfx/pull/13113)) repairs query limits and definition-ID discovery. Its real-pipeline probe still timed out: enumerating 501 runs took about 13 seconds before any results were read. Raising the budget or run cap would add requests against unrelated modules and would delay every test host.
- On December 22, 2026, an authenticated query of the public pipeline (definition 209) confirmed that Analytics `TestResultsDaily` can group 30 days of pass/fail counts by `Test/FullyQualifiedTestName` and container. A query for `Microsoft.Testing.Extensions.UnitTests.dll` returned 3,728 groups in about nine seconds. The daily entity has duration sums, not individual samples; a mean is not a substitute for p95 or p99. Analytics rejected an anonymous request; an interactive user token does not establish access for the pipeline job identity.
- Both MSBuild-evaluated test invocations and Windows `--test-modules` need a credential gate. Keep it at the CI call sites rather than suppressing extension diagnostics, which would mask real misconfigurations for consumers.
- The raw `TestResults` entity rejected the `percentile` aggregate, but accepts a duration histogram using `compute(ceiling(DurationSeconds mul 10) as Bucket)`. A comparison with exact durations showed that real positive millisecond samples landed in the expected 100 ms upper-bound buckets. Grouping by outcome in the same query preserves actual pass/fail totals. The 30-day histogram exceeded 35 seconds with and without a branch filter; the first pages of three representative 24-hour histograms took 3.5–3.9 seconds. Two required pagination.
- Analytics has historical results for both `.exe` and `.dll` test containers, even for the same assembly. The combined 24-hour query for the extensions unit-test assembly returned 14,294 rows in two pages (about eight seconds total, using an interactive token). Its continuation stayed on the original project and endpoint.

## Decision

Opt TestFx CI into module-scoped Analytics with a rolling one-day window, rather than asking every host to enumerate 30 days of unrelated runs. Preserve the existing REST behavior and duration calculations outside this opt-in. The Analytics source reports the upper bound of the bucket containing each nearest-rank percentile (at most 100 ms above the sample) and never substitutes an average. Zero-duration results count toward flakiness but not toward duration history. Both statistics use the same test identity and window. Do not retry failures with a pipeline-wide scan; that can exceed the same startup budget and hides which source failed.

The public PR/main and Windows Debug slim YAMLs opt in explicitly. The Windows solution, app-model, non-Windows, and affected-test/fallback steps already map the job token where they run ordinary project-based tests. Both Windows `--test-modules` launchers apply their own token check because they do not evaluate project targets. The dedicated current-user pipes check and Helix acceptance work do not pass history options. Collection and other pipelines without a credential or source opt-in keep ordinary reports only.

## Evidence required

Check that configured jobs supply both history options and unauthenticated jobs supply neither, including both launch paths. Separately, a real trusted PR run must show history loaded with stats keyed to the test name and show the corresponding annotation or threshold. Neither a warning-free log nor an interactive Analytics query proves that history loaded in CI.

## Local validation

- Evaluated `TestingPlatformCommandLineArguments` with the pinned SDK and invoked `eng/get-azdo-test-history-arguments.ps1` for the same trusted, fork, missing, unresolved-macro, whitespace-token, and local inputs. Both returned the complete option group only for the trusted credentialed invocation.
- Built via `.\build.cmd -projects test\UnitTests\Microsoft.Testing.Extensions.UnitTests\Microsoft.Testing.Extensions.UnitTests.csproj -bl` and ran `--filter 'FullyQualifiedName~AzureDevOpsHistory|FullyQualifiedName~AzureDevOpsSlowTestHistory'`: 123 passed on each of `net462`, `net472`, `net10.0`, and `net11.0`. The fixture checks module/date filters, two separately named test results, exact weighted p95/p99 and outcome counts, and rejection of continuations outside the original endpoint.
- Launched the built `net10.0` extensions test host with `--report-azdo --report-azdo-flaky-history 1 --report-azdo-slow-test-history 1 --diagnostic --diagnostic-verbosity trace --filter 'FullyQualifiedName~AzureDevOpsHistoryClientTests'`, using the actual public project and definition ID with an interactive Azure token. Its trace reported 3,725 tests with outcomes and 3,713 with durations; 52 selected cases passed. This exercises the real host and service but does not establish pipeline job-token access or a rendered annotation.
