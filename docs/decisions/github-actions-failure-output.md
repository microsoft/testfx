# Captured output in GitHub Actions failure details

[Issue #12904](https://github.com/microsoft/testfx/issues/12904) reports that
test frameworks publish captured stdout and stderr but GitHub Actions job
summaries omit both. Inspection showed that the terminal and Azure DevOps
reporters already consume the test-node properties; the GitHub Actions reporter
keeps failure state and location but drops the streams before taking its snapshot.

Use the existing `--report-gh-failure-details` setting rather than introducing
two new options. Capture only output attached to failed results, omit empty
streams, and label and fence each stream separately. Reuse the failure-detail
truncation marker, character and line limits, and the final UTF-8 byte budget.
Do not change terminal output, annotations, test results, or the exit code.

The `Microsoft.Testing.Extensions.GitHubActionsReport` package owns both direct
summary rendering and rendering in the artifact worker. Add optional fields
to the existing summary fragment so older fragments still render and SDKs
without artifact post-processing still use the per-module fallback. The SDK
continues to own the aggregate exit; session and cancellation ownership are
unchanged. No package handshake or configuration changes are required.

The acceptance regressions exercise the packed reporter in a direct failing
host with details enabled and disabled, and through native `dotnet test` with
distinct passing and failing modules. They check the failed test's exact output
blocks, literal Markdown delimiters, and the truncation notice, alongside the
existing exit and module count contracts.

Clip the streams before retaining them in pending failure records, rather than
retaining full logs until session finish. The existing failure-count cap then
bounds retained output independently of the size and number of test logs.

The two labels are translatable resources, consistent with Exception and
Location. `UpdateXlf` generated two new units per locale. The proposed
GitHubActionsReport baseline increase (44 to 68 non-Czech unfinished targets)
accounts for these units only; OneLoc still owns the translations.

## Validation

The original implementation at `fe4d639f947bb80462a3d39c43e74ab7d45ceb1c`
was packed in Release with `.\build.cmd -pack -c Release -bl -projects
Microsoft.Testing.Platform.slnf` using SDK `12.0.100-alpha.1.26571.102`.
`MSTest.slnf` was also packed to supply the acceptance fixture's dependencies.
The red run selected three cases in the `net12.0` acceptance host: the
standalone enabled case and the mixed-module native SDK case failed at the
missing output heading, and the disabled case passed (exit 2, no skips).
The native SDK generated an overall summary through the actual artifact worker.
The failing module's `net11.0` reporter DLL matched the corresponding asset in
`Microsoft.Testing.Extensions.GitHubActionsReport.3.0.0-dev.nupkg`.

The fixed Release pack built with the same command (exit 0) and package version.
Its SHA-256 was `527F68369D4AB0C202F7942E908C5B7660A2DD3EC1058F16BE65FB39CC936D74`;
the failing module's `net11.0` reporter DLL matched the package asset
(`8BE3413F760190C4DA43B051706EA2F9CCCF41D229DBCF6928E7FA7FBEC1B1D9`).
The tested code and localization baseline diff has stable patch ID
`6baa633f2ffe5eb5f4cba78d2849315f1dd35266` against the original revision.

Invocations from the repository root, with `.dotnet` on `PATH` and set as
`DOTNET_ROOT` (the session result directory was passed with `--results-directory`):

- Red: `.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Release\net12.0\Microsoft.Testing.Platform.Acceptance.IntegrationTests.dll --filter 'FullyQualifiedName~WhenTestFailsWithCapturedOutput|FullyQualifiedName~DotnetTest_MixedModules_PreservesCapturedOutput' --report-trx --report-trx-filename github-summary-baseline.trx --show-test-results all` — exit 2, 1 passed, 2 failed, 0 skipped.
- Green: `.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Release\net12.0\Microsoft.Testing.Platform.Acceptance.IntegrationTests.dll --filter 'FullyQualifiedName~GitHubActionsReportTests|FullyQualifiedName~GitHubActionsDotnetTestTests' --report-trx --report-trx-filename github-summary-fixed.trx --show-test-results all` — exit 0, 70 passed (including all three regression cases), 0 failed, 0 skipped.
- Unit: `.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Extensions.UnitTests\Release\net11.0\Microsoft.Testing.Extensions.UnitTests.dll --filter 'FullyQualifiedName~GitHubActionsSummaryReporterTests' --report-trx --report-trx-filename github-summary-unit.trx` — exit 0, 183 passed (including the fragment rendering test), 0 failed, 6 skipped.

The fixed native run produced a merged artifact and an overall summary for
one passing and one failing test; the SDK returned exit 2. In a local
CommonMark browser preview at 1280 × 720 and at a 360-pixel content width,
the expanded failure displayed both code blocks without clipping, including
the literal backticks, `</details>`, and the truncation marker. GitHub-hosted
rendering was not exercised. The localization guard found only the existing
MSTest adapter backlog (12 unfinished targets); no adapter catalogs changed.

## Code review follow-up

The review checked capture and retry ownership, the shared fragment contract,
Markdown formatting, and the final writer's byte cap. It found that the
clipping helper normalized the entire log before taking a short prefix. Because
the reporter clips under its state lock, a large CRLF stream allocated a full
temporary copy even when only a few lines were retained. Normalize only the
prefix needed to enforce the existing limits. The prefix allows for CRLF
compression, and trailing whitespace is excluded before clipping so it cannot
trigger a false truncation marker.

The `.NET 11` allocation test failed before the review fix (4,457,032 bytes
allocated, above the 16 KiB test bound) and passed afterward with the same
expected text. The UTF-8 test passed in both runs: it shows that a multibyte
stdout block that would fit by character count is omitted by the byte budget,
while the failed test's compact entry and omission note are kept.

Final validation used `main` at `6b03d2f3f344b9db462e583ce23d93f7d7913ce9`
plus stable code patch ID `d6a3626a30581e048af5580a0e5291a434162762`.
The original red comparison remains applicable: none of the reporter or
acceptance fixture sources changed upstream between the two bases.

- Before the review fix: `.\build.cmd -c Release -bl -projects test\UnitTests\Microsoft.Testing.Extensions.UnitTests\Microsoft.Testing.Extensions.UnitTests.csproj` — exit 0. Ran the `.NET 11` unit host with `--filter 'FullyQualifiedName~Clip_LargeCrLfOutput|FullyQualifiedName~BuildMarkdown_CapturedOutputExceedsByteBudget' --report-trx --report-trx-filename github-summary-review-before.trx`; exit 2, 1 passed, 1 failed, 0 skipped.
- Final: `.\build.cmd -pack -c Release -bl -projects Microsoft.Testing.Platform.slnf` — exit 0, no warnings. The reporter package SHA-256 was `EF850A9A1283A0F731A95E7934D72F8EE7C01137AACB3C27988A8BFBCB1581D2`; the failing consumer's loaded `net11.0` asset matched the package DLL (`2EB4FC229CF3C92B876E03C89E6FDAB06E8288455F02A09DBCD8A1F04CF0A4E1`).
- Final acceptance: same `.NET 12` command and filter above, with `--report-trx-filename github-summary-review-acceptance.trx` — exit 0, 70 passed, 0 failed, 0 skipped. The native SDK again generated the merged artifact; its output blocks were identical to the ones in the local browser preview.
- Final unit: `.\.dotnet\dotnet.exe artifacts\bin\Microsoft.Testing.Extensions.UnitTests\Release\<TFM>\Microsoft.Testing.Extensions.UnitTests.dll --filter 'FullyQualifiedName~GitHubActionsSummaryReporterTests|FullyQualifiedName~CiRunSummaryHistoryAggregationTests' --report-trx --report-trx-filename github-summary-review-unit-<TFM>.trx` on `net10.0` and `net11.0`, and their corresponding `.exe` hosts directly on `net462` and `net472` with the same arguments. All exited 0: 205 passed and 6 skipped on each modern runtime; 204 passed and 0 skipped on each .NET Framework runtime.
