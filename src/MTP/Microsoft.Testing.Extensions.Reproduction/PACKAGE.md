# Microsoft.Testing.Extensions.Reproduction

Microsoft.Testing.Extensions.Reproduction is an extension for [Microsoft.Testing.Platform](https://www.nuget.org/packages/Microsoft.Testing.Platform) that records how a failing test run executed, replays that failure, and searches for the earlier test that pollutes it.

Microsoft.Testing.Platform is open source. You can find `Microsoft.Testing.Extensions.Reproduction` code in the [microsoft/testfx](https://github.com/microsoft/testfx) GitHub repository.

> This extension is experimental. Its options, recipe format, and behavior may change, break, or be removed at any time without notice.

## Install the package

```dotnetcli
dotnet add package Microsoft.Testing.Extensions.Reproduction
```

## About

This package extends Microsoft.Testing.Platform with:

- **Reproduction recipe**: during a normal run, the extension records the order, timing, and outcome of every test in the test-host process. When at least one test fails, it writes one `*.repro.json` file per process to the test results directory and prints how to replay it. Passing runs write nothing.
- **Replay** (`--repro <recipe>`): reruns the recorded target failure (`--repro-test <uid>`, defaulting to the first failure) after the tests that ran before it, serially and in the recorded order.
- **Polluter search** (`--repro <recipe> --find-polluter`): checks that the target passes alone and fails after its predecessors, then bisects the predecessors to find a single test whose earlier execution makes the target fail. It writes a minimal two-test recipe when it succeeds.

Replay and search require a test framework that implements the experimental ordered-execution capability. MSTest implements it; other frameworks get an explicit "unsupported" error instead of a best-effort replay.

## Usage

Recording works with `dotnet test`, `dotnet run` and direct execution. Replay and search launch the test application themselves, so run them against the test application directly rather than through `dotnet test`, which starts it in server mode:

```dotnetcli
dotnet test
# 1 failed test(s) recorded in reproduction recipe 'TestResults/MyTests_20260101120000000_1234.repro.json'. ...

dotnet run --project MyTests -- --repro TestResults/MyTests_20260101120000000_1234.repro.json
dotnet run --project MyTests -- --repro TestResults/MyTests_20260101120000000_1234.repro.json --find-polluter
```

| Option | Description |
| --- | --- |
| `--repro <path>` | Replay the failure recorded in the recipe. |
| `--repro-test <uid>` | Select which recorded failure to replay. Defaults to the first failure. |
| `--find-polluter` | Search the preceding tests for one that makes the target fail. |
| `--repro-max-runs <n>` | Maximum number of test-host runs for replay or search (default 64). |
| `--repro-timeout <timespan>` | Maximum total time for replay or search (default 30m). |

Exit codes: replay returns `2` when the failure reproduces and `0` when it does not. A search returns `0` when it finds a polluter and `1` when the result is inconclusive. Both return `15` when the run or time budget is exhausted and `5` for an invalid recipe or option combination. These exit codes are verdicts of the tool, not test-run results: `0` from a replay means the failure did not reproduce.

## Behavior and limits

- **One recipe per process.** Retry attempts, shards, and isolated processes each write their own recipe; they are never merged.
- **Parallel runs** are recorded with `concurrent: true`. Replay is always serial, so a failure caused by concurrency may not reproduce; the tool warns about this.
- **Random order** is replayed from the recorded order, not from the seed.
- **Server mode**: recording is disabled for IDE (JSON-RPC) sessions. Runs launched through `dotnet test` still record. `--repro` cannot be combined with `--server`, `--retry-failed-tests`, sharding, or test filters.
- **Ordered selection, not lifecycle replay**: replay runs the selected tests in the recorded order, but class and assembly initialization and cleanup run around that subset, which can differ from the recorded run.
- **Data rows** reported under one test identifier (for example folded rows) are replayed as one unit; if any row failed, the test counts as failed.
- **Privacy**: the recipe contains test identifiers, display names, timings, and outcomes. Display names can include data-row values. It does not capture environment variables or test output.
- Only single-test pollution is searched; failures that need several earlier tests together are reported as inconclusive.

## Documentation

For comprehensive documentation, see <https://aka.ms/testingplatform>.

## Feedback & contributing

Microsoft.Testing.Platform is an open source project. Provide feedback or report issues in the [microsoft/testfx](https://github.com/microsoft/testfx/issues) GitHub repository.
