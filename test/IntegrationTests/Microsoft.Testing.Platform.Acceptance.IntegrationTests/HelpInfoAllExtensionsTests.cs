// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

[TestClass]
public sealed class HelpInfoAllExtensionsTests : AcceptanceTestBase<HelpInfoAllExtensionsTests.TestAssetFixture>
{
    [TestMethod]
    public async Task CoverageThreshold_WithProcessRetries_FailsConfigurationValidation()
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.AllExtensionsTargetAssetPath, TestAssetFixture.AllExtensionsAssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            "--coverage-threshold-line 80 --retry-failed-tests 1",
            cancellationToken: TestContext.CancellationToken);

        result.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        result.AssertOutputContains("Coverage from separate process attempts must be merged before evaluating an overall threshold.");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Help_WithAllExtensionsRegistered_OutputFullHelpContent(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.AllExtensionsTargetAssetPath, TestAssetFixture.AllExtensionsAssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--help", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);

        string wildcardPattern = $$"""
Microsoft.Testing.Platform v*
Usage {{TestAssetFixture.AllExtensionsAssetName}}* [option providers] [extension option providers]
Execute a .NET Test Application.
Options:
    --ansi
        Control whether ANSI escape characters are emitted.
        Valid values are 'auto' (default), 'on' (also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0').
        'on' forces ANSI escape codes (including cursor movement) even when stdout is redirected; pair it with --progress off if you only want colors.
    --config-file
        Specifies a testconfig.json file.
    --coverage-threshold-branch
        Specifies the minimum overall branch coverage percentage, from 0 to 100. Requires non-empty coverage data from a compatible collector.
    --coverage-threshold-line
        Specifies the minimum overall line coverage percentage, from 0 to 100. Requires non-empty coverage data from a compatible collector.
    --debug
        Allows to pause execution in order to attach to the process for debug purposes.
    --diagnostic
        Enable the diagnostic logging. The default log level is 'Trace'.
        The file will be written in the output directory with the name log_[yyMMddHHmmssfff].diag.
    --diagnostic-file-prefix
        Replace '[log]_.' with the specified log file name prefix.
    --diagnostic-output-directory
        Output directory of the diagnostic logging.
        If not specified the file will be generated inside the default 'TestResults' directory.
    --diagnostic-synchronous-write
        Force the built-in file logger to write the log synchronously.
        Useful for scenario where you don't want to lose any log (i.e. in case of crash).
        Note that this is slowing down the test execution.
    --diagnostic-verbosity
        Define the level of the verbosity for the --diagnostic.
        The available values are 'Trace', 'Debug', 'Information', 'Warning', 'Error', and 'Critical'.
    --enable-dynamic-extensions
        Enable loading test platform extensions declared by '*.testingplatformextensions.json' manifests found next to the test application. Disabled by default.
    --exit-on-process-exit
        Exit the test process if dependent process exits. PID must be provided.
    --filter-uid
        Provides a list of test node UIDs to filter by.
    --help
        Show the command line help.
    --ignore-exit-code
        Do not report a non-successful exit value for the specified exit codes.
        For example, '--ignore-exit-code 8;9' ignores exit codes 8 and 9 and returns 0 in those cases.
        For more information about exit codes, see https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-troubleshooting#exit-codes.
    --info
        Display .NET test application information.
    --list-tests
        List available tests.
        Optionally accepts 'text' (the default human-readable output) or 'json' to print the discovered tests as a JSON document on standard output.
    --minimum-expected-tests
        Specifies the minimum number of tests that are expected to run.
    --output
        Preset the per-test result blocks shown in the terminal.
        Valid values are 'Minimal', 'Normal', 'Detailed'. Default is 'Normal'. Use '--show-test-results' for precise outcome selection.
    --progress
        Control whether progress is reported to screen.
        Valid values are 'auto' (default), 'on' (also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0').
        'auto' shows progress unless the terminal cannot update in place (for example with --ansi off or in CI).
    --results-directory
        The directory where the test results are going to be placed.
        If the specified directory doesn't exist, it's created.
        The default is TestResults in the directory that contains the test application.
    --show-flaky-tests
        Control whether tests that failed at least once but eventually passed after a retry are listed in the run summary.
        Valid values are 'on' (the default, also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0').
        Passing the option without a value turns it on.
    --show-slowest-tests
        Show the specified number of slowest tests (by reported execution duration) in the run summary. Expects a positive integer.
    --show-stderr
        Determines when to show captured error output of a test.
        Valid values are 'All', 'Failed', 'None'. Default is 'Failed'.
    --show-stdout
        Determines when to show captured standard output of a test.
        Valid values are 'All', 'Failed', 'None'. Default is 'Failed'.
    --show-test-results
        Selects which test outcomes render a per-test result block (with its informative details, stack trace, and captured output) in the terminal.
        Valid values are 'passed', 'failed' (also covers errored, timed out, and canceled tests), 'skipped', 'all', and 'none'. Combine multiple values as a comma- or space-separated list, or by repeating the option; 'all' and 'none' cannot be combined with any other value.
        Default is 'failed' when '--output' is 'Minimal', 'failed' and 'skipped' when it is 'Normal' or omitted, and 'all' when it is 'Detailed'. An explicit '--show-test-results' always takes precedence over '--output', regardless of the order they are passed in.
    --timeout
        A global test execution timeout.
        Takes one argument as a time value with an explicit unit suffix. Accepted suffixes are 'ms'/'mil(s)'/'millisecond(s)', 's'/'sec(s)'/'second(s)', 'm'/'min(s)'/'minute(s)', 'h'/'hour(s)', and 'd'/'day(s)', e.g. '500ms', '5400s', '90m', '1.5h', '1d'.
    --zero-tests-policy
        Specifies how a run that executed no tests is treated.
        Valid values are 'allow-skipped' (the default) which counts skipped tests as run, so only a run where no test was found at all fails with exit code 8, and 'strict' which treats skipped tests as not run, so a run where every test was skipped (or no test was found) fails with exit code 8.
Extension options:
    --capture-video
        Record the screen during the test run. Optionally specify when to keep the video: 'on-failure' (default, keep only failing tests' footage) or 'always'.
    --capture-video-args
        Extra arguments passed to the underlying recorder (currently ffmpeg), as output/encoding options. Requires --capture-video. Because the value usually starts with '-', use the '=' delimiter so it is not parsed as a separate option, e.g. --capture-video-args="-vf scale=1280:-1".
    --capture-video-chapters
        Whether the per-session video includes one chapter bookmark per test: 'on' (default) or 'off'. Only applies with --capture-video-granularity session. Requires --capture-video.
    --capture-video-granularity
        How recordings are split: 'test' (default, one video per test) or 'session' (one chaptered video for the whole run). Requires --capture-video.
    --capture-video-max-duration
        Limit retained footage to roughly the last N seconds (a rolling buffer) to bound disk usage on long runs. Older footage that no running test needs is pruned. Requires --capture-video.
    --capture-video-source
        What to capture: 'screen' (default, the full screen) or 'window' (only the current process window; Windows only, falls back to full screen elsewhere). Requires --capture-video.
    --crash-report
        [Linux/macOS only] Generate a JSON crash report when the test process crashes. Combine with '--crashdump' to also generate a dump file. Requires .NET 7+ when used alone; .NET 6+ when combined with '--crashdump'. This runtime requirement is not enforced by the tool: on unsupported runtimes no crash report will be emitted. Not supported on Windows due to a .NET runtime limitation (dotnet/runtime#80191); use '--crash-report-if-supported' to silently skip the option there.
    --crash-report-if-supported
        Same as '--crash-report' but silently ignored (with an informational message) on platforms where crash report generation is not supported. Use this option to keep the same command line across CI matrices that include Windows. Mutually exclusive with '--crash-report'.
    --crash-sequence
        Control whether a sequence file listing the tests started and ended during the test session is generated alongside the crash dump or crash report.
        The file makes it possible to identify the tests that were running at the time of the crash without having to inspect the dump.
        Valid values are 'on' (default; also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0').
    --crashdump
        [net6.0+ only] Generate a dump file if the test process crashes.
    --crashdump-filename
        Specify the name of the dump file.
        Supports the following placeholders: {pname} (process executable name, deferred to the .NET runtime as "%e"), {pid} (process ID, deferred to the .NET runtime as "%p"), {asm} (entry assembly name), {tfm} (target framework moniker), {time} (timestamp when the crashdump environment is configured). The legacy %p / %e / %h / %t tokens consumed directly by the .NET runtime's createdump are also supported.
    --crashdump-type
        Specify the type of the dump.
        Valid values are 'Mini', 'Heap', 'Triage' or 'Full'. Default type is 'Full'.
        For more information visit https://learn.microsoft.com/dotnet/core/diagnostics/collect-dumps-crash#types-of-mini-dumps.
    --find-polluter
        Searches the tests that ran before the replayed failure for a single test whose earlier execution makes it fail.
    --hangdump
        Generate a dump file if the test process hangs.
    --hangdump-filename
        Specify the name of the dump file.
        Supports the following placeholders: {pname} (test application name), {pid} (process ID), {asm} (entry assembly name), {tfm} (target framework moniker), {arch} (process architecture), {time} (timestamp).
    --hangdump-timeout
        Specify the timeout after which the dump will be generated.
        The timeout value is specified in one of the following formats:
            500ms, 500mil, 500millisecond, 500milliseconds,
            5400s, 5400sec, 5400second, 5400seconds,
            90m, 90min, 90minute, 90minutes,
            1.5h, 1.5hour, 1.5hours,
            1d, 1day, 1days.
            A bare number (with no suffix) is interpreted as milliseconds.
            Default is 30m.
    --hangdump-type
        Specify the type of the dump.
        Valid values are {{GetExpectedHangDumpDescriptionOptions(tfm)}}.
        Default type is 'Full'.
    --hangdump-type-if-supported
        Same as '--hangdump-type' but silently falls back (with an informational message) to the closest supported dump type when the requested type is not available on the current runtime (e.g. 'Triage' is only supported on .NET Core and falls back to 'Mini' on .NET Framework). Use this option to keep the same command line across CI matrices that mix .NET Framework and .NET. Valid values are 'Mini', 'Heap', 'Full', 'Triage', 'None'. Mutually exclusive with '--hangdump-type'.
    --publish-azdo-run-name
        Custom Azure DevOps test run name for live test-result publishing.
    --publish-azdo-test-configuration
        The required Azure Test Plans configuration identifier whose test points are run and published.
    --publish-azdo-test-plan
        Run only the automated test cases of the given Azure Test Plans plan identifier and publish their outcomes to the plan's test points. Requires '--publish-azdo-test-results' and '--publish-azdo-test-configuration'.
    --publish-azdo-test-results
        Publish test results to an Azure DevOps test run as tests complete. The run is listed in the build's Tests tab once the test session finishes.
    --publish-azdo-test-suite
        One or more Azure Test Plans suite identifiers that restrict which suites of the plan are used. By default, all suites of the plan are used.
    --report-azdo
        Enable Azure DevOps report generator to write errors to the output in a way that Azure DevOps understands.
    --report-azdo-annotations
        Enable or disable Azure DevOps failure annotations ('on' or 'off'). Defaults to 'on'. Requires '--report-azdo'.
    --report-azdo-demote-known-flaky
        Demote failures with an Azure DevOps flaky history of at least 25% in the selected window to warnings.
    --report-azdo-flaky-history
        Query Azure DevOps test result history for the past N days (1-90) and annotate reported failures with flakiness context.
    --report-azdo-groups
        Enable or disable per-assembly Azure DevOps log groups ('on' or 'off'). Defaults to 'off'. Requires '--report-azdo'.
    --report-azdo-quarantine-file
        Path to a text file that lists quarantined test fully qualified names or glob patterns. Matching failures are reported as warnings.
    --report-azdo-severity
        Severity to use for the reported event. Options are: error (default) and warning.
    --report-azdo-slow-test-history
        Query Azure DevOps test result history for the past N days (1-90) and lower the per-test 'still running' threshold for tests with a known-short historical runtime. Requires '--report-azdo'.
    --report-azdo-slow-test-history-min-sample
        Minimum number of historical samples required before a test's history is used to adjust its slow-test threshold or decorate emitted lines. Defaults to 10. Requires '--report-azdo-slow-test-history'.
    --report-azdo-slow-test-history-multiplier
        Multiplier applied to a test's historical p99 duration to derive its slow-test threshold (threshold = min(static default, p99 * multiplier)). Defaults to 3. Requires '--report-azdo-slow-test-history'.
    --report-azdo-stackframe-filter
        Additional regex patterns (matched against the fully-qualified type prefix of each stack frame) that should be skipped when looking for the user's call site to annotate. Repeatable; up to 16 patterns. Compiled with a 500ms match timeout. Additive to the extension's built-in MSTest assertion-implementation prefixes.
    --report-azdo-summary
        Write a Markdown job summary at the end of the test run and upload it to the Azure DevOps Extensions tab. An optional file path argument overrides the default location ('{testResultsDir}/azdo-summary-{assembly}-{tfm}-{arch}.md'). Requires '--report-azdo'.
    --report-azdo-upload-artifact-exclude
        Exclude files from Azure DevOps artifact upload using glob patterns relative to the test results directory.
    --report-azdo-upload-artifact-include
        Include files in Azure DevOps artifact upload using glob patterns relative to the test results directory. Defaults to '**/*'.
    --report-azdo-upload-artifact-name
        Override the Azure DevOps artifact container name. Defaults to 'TestResults_{assemblyName}_{tfm}'.
    --report-azdo-upload-artifacts
        Upload test result files and/or add build tags to Azure DevOps. Options are: off (default), tags-only, files, and all.
    --report-ctrf
        Enable generating a CTRF (Common Test Report Format) JSON report.
    --report-ctrf-filename
        The name of the generated CTRF report. May include a relative or absolute path; relative paths are resolved against the test results directory and missing directories are created.
        Supports the following placeholders: {pname} (test application name), {pid} (process ID), {asm} (entry assembly name), {tfm} (target framework moniker), {time} (timestamp).
        Example: 'MyReport_{tfm}.ctrf.json'.
    --report-gh
        Enable GitHub Actions report generator to emit workflow commands so test runs produce a first-class experience on GitHub Actions.
    --report-gh-annotations
        Enable or disable GitHub Actions annotations for failed and skipped tests. Valid values are 'on' (also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0'). Defaults to 'on' when running on GitHub Actions.
    --report-gh-attachments
        Stage failed-test attachments and a manifest in the specified absolute directory. The workflow is responsible for uploading this directory and linking the resulting artifact. Requires '--report-gh'.
    --report-gh-failure-details
        Enable or disable expanding each failed test in the job summary into a collapsible section with its failure message, exception type, source location and stack trace. Valid values are 'on' (also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0'). Defaults to 'on' when running on GitHub Actions.
    --report-gh-groups
        Enable or disable per-assembly log groups. Valid values are 'on' (also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0'). Defaults to 'on' when running on GitHub Actions.
    --report-gh-history
        Read and update a bounded GitHub Actions test history snapshot at the specified path. The workflow is responsible for downloading the prior snapshot before the test run and uploading the updated file afterward. Requires '--report-gh'.
    --report-gh-history-window
        Number of days of test history to retain and use for flaky-test context (1-90). Defaults to 30. Requires '--report-gh-history'.
    --report-gh-history-window-runs
        Limit flaky-test context to the most recent 1-1000 run attempts within the day-based history window. By default, use all retained attempts. Requires '--report-gh-history'.
    --report-gh-slow-test-notices
        Enable or disable GitHub Actions slow-test notices. Valid values are 'on' (also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0'). Defaults to 'on' when running on GitHub Actions.
    --report-gh-slow-test-threshold
        The duration a test may run before a GitHub Actions slow-test notice is emitted. Accepts a bare number of seconds or a value with a unit suffix such as '90s', '2m', or '1.5h'. Defaults to 60s.
    --report-gh-step-summary
        Control writing a markdown job summary to the GITHUB_STEP_SUMMARY file. Valid values are 'on' (also accepts 'true', 'enable', '1'), 'off' (also accepts 'false', 'disable', '0'), or 'on-failure' to write only when the test invocation fails. Defaults to 'on' when running on GitHub Actions.
    --report-gh-step-summary-sections
        Select the content included in the GitHub Actions job summary. Specify one or more values, repeated, space-separated, or comma-separated: 'test-results', 'slow-tests', 'coverage', or 'all'. Defaults to 'all'. Requires '--report-gh'.
    --report-html
        Enable generating an HTML report.
    --report-html-filename
        The name of the generated HTML report. May include a relative or absolute path; relative paths are resolved against the test results directory and missing directories are created.
        Supports the following placeholders: {pname} (test application name), {pid} (process ID), {asm} (entry assembly name), {tfm} (target framework moniker), {arch} (process architecture), {time} (timestamp).
        Example: 'MyReport_{tfm}.html'.
    --report-junit
        Enable generating a JUnit XML report.
    --report-junit-filename
        The name of the generated JUnit XML report. May include a relative or absolute path; relative paths are resolved against the test results directory and missing directories are created.
        Supports the following placeholders: {pname} (test application name), {pid} (process ID), {asm} (entry assembly name), {tfm} (target framework moniker), {arch} (process architecture), {time} (timestamp).
        Example: 'MyReport_{tfm}.xml'.
    --report-trx
        Enable generating TRX report.
    --report-trx-filename
        The name of the generated TRX report. May include a relative or absolute path; relative paths are resolved against the test results directory and missing directories are created.
        Supports the following placeholders: {pname} (test application name), {pid} (process ID), {asm} (entry assembly name), {tfm} (target framework moniker), {arch} (process architecture), {time} (timestamp).
        Example: 'MyReport_{tfm}.trx'.
    --repro
        Replays a failure recorded in the specified reproduction recipe file by running the tests that preceded it serially, in their recorded order.
    --repro-max-runs
        Sets the maximum number of test host processes that a replay or polluter search can launch. Defaults to 64.
    --repro-test
        Selects which recorded failure to replay, by test UID. Defaults to the first failure in the recipe.
    --repro-timeout
        Sets the overall time limit of a replay or polluter search, for example 90s or 30m. Defaults to 30m.
    --retry-failed-tests
        Retry failed tests the given number of times.
    --retry-failed-tests-delay
        Add a delay between retries. The delay is expressed as a time value, e.g. 200, 500ms, 1s, 2.5m, 1h, 1d. Default unit is milliseconds.
    --retry-failed-tests-max-percentage
        Disable retry mechanism if the percentage of failed tests is greater than the specified value.
    --retry-failed-tests-max-tests
        Disable retry mechanism if the number of failed tests is greater than the specified value.
    --trx-mode
        TRX generation mode: 'in-process' disables controller-backed recovery; 'out-of-process' enables it (the default on supported platforms). Requires '--report-trx'.
""";

        testHostResult.AssertOutputMatchesLines(wildcardPattern);
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task HelpShortName_WithAllExtensionsRegistered_OutputFullHelpContent(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.AllExtensionsTargetAssetPath, TestAssetFixture.AllExtensionsAssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("-?", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);

        string wildcardPattern = $$"""
Microsoft.Testing.Platform v*
Usage {{TestAssetFixture.AllExtensionsAssetName}}* [option providers] [extension option providers]
Execute a .NET Test Application.
Options:
""";

        testHostResult.AssertOutputMatchesLines(wildcardPattern);
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Info_WithAllExtensionsRegistered_OutputFullInfoContent(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.AllExtensionsTargetAssetPath, TestAssetFixture.AllExtensionsAssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--info", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);

        string wildcardPattern = $$"""
Microsoft.Testing.Platform v* [*]
Microsoft Testing Platform:
  Version: *
  Dynamic Code Supported: True
  Runtime information: *
  {{(tfm != TargetFrameworks.NetFramework[0] ? "###SKIP###" : "Runtime location: *")}}
  Test module: *{{TestAssetFixture.AllExtensionsAssetName}}*
Built-in command line providers:
  PlatformCommandLineProvider
    Name: Platform command line provider
    Version: *
    Description: Microsoft Testing Platform command line provider.
    Options:
      --?
        Arity: 0
        Hidden: True
        Description: Show the command line help.
      --client-host
        Arity: 1
        Hidden: True
        Description: Specify the hostname of the client.
      --client-port
        Arity: 1
        Hidden: True
        Description: Specify the port of the client.
      --config-file
        Arity: 1
        Hidden: False
        Description: Specifies a testconfig.json file.
      --coverage-threshold-branch
        Arity: 1
        Hidden: False
        Description: Specifies the minimum overall branch coverage percentage, from 0 to 100. Requires non-empty coverage data from a compatible collector.
      --coverage-threshold-line
        Arity: 1
        Hidden: False
        Description: Specifies the minimum overall line coverage percentage, from 0 to 100. Requires non-empty coverage data from a compatible collector.
      --debug
        Arity: 0
        Hidden: False
        Description: Allows to pause execution in order to attach to the process for debug purposes.
      --diagnostic
        Arity: 0
        Hidden: False
        Description: Enable the diagnostic logging. The default log level is 'Trace'.
        The file will be written in the output directory with the name log_[yyMMddHHmmssfff].diag.
      --diagnostic-file-prefix
        Arity: 1
        Hidden: False
        Description: Replace '[log]_.' with the specified log file name prefix.
      --diagnostic-output-directory
        Arity: 1
        Hidden: False
        Description: Output directory of the diagnostic logging.
        If not specified the file will be generated inside the default 'TestResults' directory.
      --diagnostic-synchronous-write
        Arity: 0
        Hidden: False
        Description: Force the built-in file logger to write the log synchronously.
        Useful for scenario where you don't want to lose any log (i.e. in case of crash).
        Note that this is slowing down the test execution.
      --diagnostic-verbosity
        Arity: 1
        Hidden: False
        Description: Define the level of the verbosity for the --diagnostic.
        The available values are 'Trace', 'Debug', 'Information', 'Warning', 'Error', and 'Critical'.
      --dotnet-test-http-endpoint
        Arity: 1
        Hidden: True
        Description: Specifies the authenticated HTTP endpoint for the dotnet test protocol.
      --dotnet-test-http-token
        Arity: 1
        Hidden: True
        Description: Specifies the per-run HTTP bearer token for the dotnet test protocol.
      --dotnet-test-pipe
        Arity: 1
        Hidden: True
        Description: dotnet test pipe.
      --dotnet-test-transport
        Arity: 1
        Hidden: True
        Description: Selects the pre-launch transport for the dotnet test protocol.
      --enable-dynamic-extensions
        Arity: 0
        Hidden: False
        Description: Enable loading test platform extensions declared by '*.testingplatformextensions.json' manifests found next to the test application. Disabled by default.
      --exit-on-process-exit
        Arity: 1
        Hidden: False
        Description: Exit the test process if dependent process exits. PID must be provided.
      --filter-uid
        Arity: 1..N
        Hidden: False
        Description: Provides a list of test node UIDs to filter by.
      --help
        Arity: 0
        Hidden: False
        Description: Show the command line help.
      --ignore-exit-code
        Arity: 1
        Hidden: False
        Description: Do not report a non-successful exit value for the specified exit codes.
        For example, '--ignore-exit-code 8;9' ignores exit codes 8 and 9 and returns 0 in those cases.
        For more information about exit codes, see https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-troubleshooting#exit-codes.
      --info
        Arity: 0
        Hidden: False
        Description: Display .NET test application information.
      --internal-appmodel-activation-payload
        Arity: 1
        Hidden: True
        Description: Specifies the app-model activation payload.
      --internal-testhostcontroller-pid
        Arity: 0..1
        Hidden: True
        Description: Eventual parent test host controller PID.
      --internal-testingplatform-skipbuildercheck
        Arity: 0
        Hidden: True
        Description: For testing purposes.
      --list-tests
        Arity: 0..1
        Hidden: False
        Description: List available tests.
        Optionally accepts 'text' (the default human-readable output) or 'json' to print the discovered tests as a JSON document on standard output.
      --minimum-expected-tests
        Arity: 0..1
        Hidden: False
        Description: Specifies the minimum number of tests that are expected to run.
      --no-banner
        Arity: 0..1
        Hidden: True
        Description: Do not display the startup banner, the copyright message or the telemetry banner.
      --results-directory
        Arity: 1
        Hidden: False
        Description: The directory where the test results are going to be placed.
        If the specified directory doesn't exist, it's created.
        The default is TestResults in the directory that contains the test application.
      --server
        Arity: 0..1
        Hidden: True
        Description: Enable the server mode.
      --timeout
        Arity: 1
        Hidden: False
        Description: A global test execution timeout.
        Takes one argument as a time value with an explicit unit suffix. Accepted suffixes are 'ms'/'mil(s)'/'millisecond(s)', 's'/'sec(s)'/'second(s)', 'm'/'min(s)'/'minute(s)', 'h'/'hour(s)', and 'd'/'day(s)', e.g. '500ms', '5400s', '90m', '1.5h', '1d'.
      --zero-tests-policy
        Arity: 1
        Hidden: False
        Description: Specifies how a run that executed no tests is treated.
        Valid values are 'allow-skipped' (the default) which counts skipped tests as run, so only a run where no test was found at all fails with exit code 8, and 'strict' which treats skipped tests as not run, so a run where every test was skipped (or no test was found) fails with exit code 8.
  TerminalTestReporterCommandLineOptionsProvider
    Name: Terminal test reporter
    Version: *
    Description: Writes test results to terminal.
    Options:
      --ansi
        Arity: 1
        Hidden: False
        Description: Control whether ANSI escape characters are emitted.
        Valid values are 'auto' (default), 'on' (also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0').
        'on' forces ANSI escape codes (including cursor movement) even when stdout is redirected; pair it with --progress off if you only want colors.
      --output
        Arity: 1
        Hidden: False
        Description: Preset the per-test result blocks shown in the terminal.
        Valid values are 'Minimal', 'Normal', 'Detailed'. Default is 'Normal'. Use '--show-test-results' for precise outcome selection.
      --progress
        Arity: 1
        Hidden: False
        Description: Control whether progress is reported to screen.
        Valid values are 'auto' (default), 'on' (also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0').
        'auto' shows progress unless the terminal cannot update in place (for example with --ansi off or in CI).
      --show-flaky-tests
        Arity: 0..1
        Hidden: False
        Description: Control whether tests that failed at least once but eventually passed after a retry are listed in the run summary.
        Valid values are 'on' (the default, also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0').
        Passing the option without a value turns it on.
      --show-slowest-tests
        Arity: 1
        Hidden: False
        Description: Show the specified number of slowest tests (by reported execution duration) in the run summary. Expects a positive integer.
      --show-stderr
        Arity: 1
        Hidden: False
        Description: Determines when to show captured error output of a test.
        Valid values are 'All', 'Failed', 'None'. Default is 'Failed'.
      --show-stdout
        Arity: 1
        Hidden: False
        Description: Determines when to show captured standard output of a test.
        Valid values are 'All', 'Failed', 'None'. Default is 'Failed'.
      --show-test-results
        Arity: 1..N
        Hidden: False
        Description: Selects which test outcomes render a per-test result block (with its informative details, stack trace, and captured output) in the terminal.
        Valid values are 'passed', 'failed' (also covers errored, timed out, and canceled tests), 'skipped', 'all', and 'none'. Combine multiple values as a comma- or space-separated list, or by repeating the option; 'all' and 'none' cannot be combined with any other value.
        Default is 'failed' when '--output' is 'Minimal', 'failed' and 'skipped' when it is 'Normal' or omitted, and 'all' when it is 'Detailed'. An explicit '--show-test-results' always takes precedence over '--output', regardless of the order they are passed in.
Registered command line providers:
  AzureDevOpsCommandLineProvider
    Name: Azure DevOps report generator
    Version: *
    Description: Azure DevOps report generator to write errors to the output in a way that Azure DevOps understands.
    Options:
      --publish-azdo-run-name
        Arity: 1
        Hidden: False
        Description: Custom Azure DevOps test run name for live test-result publishing.
      --publish-azdo-test-configuration
        Arity: 1
        Hidden: False
        Description: The required Azure Test Plans configuration identifier whose test points are run and published.
      --publish-azdo-test-plan
        Arity: 1
        Hidden: False
        Description: Run only the automated test cases of the given Azure Test Plans plan identifier and publish their outcomes to the plan's test points. Requires '--publish-azdo-test-results' and '--publish-azdo-test-configuration'.
      --publish-azdo-test-results
        Arity: 0
        Hidden: False
        Description: Publish test results to an Azure DevOps test run as tests complete. The run is listed in the build's Tests tab once the test session finishes.
      --publish-azdo-test-suite
        Arity: 1..N
        Hidden: False
        Description: One or more Azure Test Plans suite identifiers that restrict which suites of the plan are used. By default, all suites of the plan are used.
      --report-azdo
        Arity: 0
        Hidden: False
        Description: Enable Azure DevOps report generator to write errors to the output in a way that Azure DevOps understands.
      --report-azdo-annotations
        Arity: 1
        Hidden: False
        Description: Enable or disable Azure DevOps failure annotations ('on' or 'off'). Defaults to 'on'. Requires '--report-azdo'.
      --report-azdo-demote-known-flaky
        Arity: 0
        Hidden: False
        Description: Demote failures with an Azure DevOps flaky history of at least 25% in the selected window to warnings.
      --report-azdo-flaky-history
        Arity: 1
        Hidden: False
        Description: Query Azure DevOps test result history for the past N days (1-90) and annotate reported failures with flakiness context.
      --report-azdo-groups
        Arity: 1
        Hidden: False
        Description: Enable or disable per-assembly Azure DevOps log groups ('on' or 'off'). Defaults to 'off'. Requires '--report-azdo'.
      --report-azdo-quarantine-file
        Arity: 1
        Hidden: False
        Description: Path to a text file that lists quarantined test fully qualified names or glob patterns. Matching failures are reported as warnings.
      --report-azdo-severity
        Arity: 1
        Hidden: False
        Description: Severity to use for the reported event. Options are: error (default) and warning.
      --report-azdo-slow-test-history
        Arity: 1
        Hidden: False
        Description: Query Azure DevOps test result history for the past N days (1-90) and lower the per-test 'still running' threshold for tests with a known-short historical runtime. Requires '--report-azdo'.
      --report-azdo-slow-test-history-min-sample
        Arity: 1
        Hidden: False
        Description: Minimum number of historical samples required before a test's history is used to adjust its slow-test threshold or decorate emitted lines. Defaults to 10. Requires '--report-azdo-slow-test-history'.
      --report-azdo-slow-test-history-multiplier
        Arity: 1
        Hidden: False
        Description: Multiplier applied to a test's historical p99 duration to derive its slow-test threshold (threshold = min(static default, p99 * multiplier)). Defaults to 3. Requires '--report-azdo-slow-test-history'.
      --report-azdo-stackframe-filter
        Arity: 1..N
        Hidden: False
        Description: Additional regex patterns (matched against the fully-qualified type prefix of each stack frame) that should be skipped when looking for the user's call site to annotate. Repeatable; up to 16 patterns. Compiled with a 500ms match timeout. Additive to the extension's built-in MSTest assertion-implementation prefixes.
      --report-azdo-summary
        Arity: 0..1
        Hidden: False
        Description: Write a Markdown job summary at the end of the test run and upload it to the Azure DevOps Extensions tab. An optional file path argument overrides the default location ('{testResultsDir}/azdo-summary-{assembly}-{tfm}-{arch}.md'). Requires '--report-azdo'.
      --report-azdo-upload-artifact-exclude
        Arity: 0..N
        Hidden: False
        Description: Exclude files from Azure DevOps artifact upload using glob patterns relative to the test results directory.
      --report-azdo-upload-artifact-include
        Arity: 0..N
        Hidden: False
        Description: Include files in Azure DevOps artifact upload using glob patterns relative to the test results directory. Defaults to '**/*'.
      --report-azdo-upload-artifact-name
        Arity: 1
        Hidden: False
        Description: Override the Azure DevOps artifact container name. Defaults to 'TestResults_{assemblyName}_{tfm}'.
      --report-azdo-upload-artifacts
        Arity: 1
        Hidden: False
        Description: Upload test result files and/or add build tags to Azure DevOps. Options are: off (default), tags-only, files, and all.
  CrashDumpCommandLineProvider
    Name: Crash dump
    Version: *
    Description: [net6.0+ only] Produce crash dump files when the test execution process crashes unexpectedly.
    Options:
      --crash-report
        Arity: 0
        Hidden: False
        Description: [Linux/macOS only] Generate a JSON crash report when the test process crashes. Combine with '--crashdump' to also generate a dump file. Requires .NET 7+ when used alone; .NET 6+ when combined with '--crashdump'. This runtime requirement is not enforced by the tool: on unsupported runtimes no crash report will be emitted. Not supported on Windows due to a .NET runtime limitation (dotnet/runtime#80191); use '--crash-report-if-supported' to silently skip the option there.
      --crash-report-if-supported
        Arity: 0
        Hidden: False
        Description: Same as '--crash-report' but silently ignored (with an informational message) on platforms where crash report generation is not supported. Use this option to keep the same command line across CI matrices that include Windows. Mutually exclusive with '--crash-report'.
      --crash-sequence
        Arity: 1
        Hidden: False
        Description: Control whether a sequence file listing the tests started and ended during the test session is generated alongside the crash dump or crash report.
        The file makes it possible to identify the tests that were running at the time of the crash without having to inspect the dump.
        Valid values are 'on' (default; also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0').
      --crashdump
        Arity: 0
        Hidden: False
        Description: [net6.0+ only] Generate a dump file if the test process crashes.
      --crashdump-filename
        Arity: 1
        Hidden: False
        Description: Specify the name of the dump file.
        Supports the following placeholders: {pname} (process executable name, deferred to the .NET runtime as "%e"), {pid} (process ID, deferred to the .NET runtime as "%p"), {asm} (entry assembly name), {tfm} (target framework moniker), {time} (timestamp when the crashdump environment is configured). The legacy %p / %e / %h / %t tokens consumed directly by the .NET runtime's createdump are also supported.
      --crashdump-type
        Arity: 1
        Hidden: False
        Description: Specify the type of the dump.
        Valid values are 'Mini', 'Heap', 'Triage' or 'Full'. Default type is 'Full'.
        For more information visit https://learn.microsoft.com/dotnet/core/diagnostics/collect-dumps-crash#types-of-mini-dumps.
  CtrfReportGeneratorCommandLine
    Name: CTRF report generator
    Version: *
    Description: Produce a CTRF (Common Test Report Format) JSON report for the current test session (https://ctrf.io).
    Options:
      --report-ctrf
        Arity: 0
        Hidden: False
        Description: Enable generating a CTRF (Common Test Report Format) JSON report.
      --report-ctrf-filename
        Arity: 1
        Hidden: False
        Description: The name of the generated CTRF report. May include a relative or absolute path; relative paths are resolved against the test results directory and missing directories are created.
        Supports the following placeholders: {pname} (test application name), {pid} (process ID), {asm} (entry assembly name), {tfm} (target framework moniker), {time} (timestamp).
        Example: 'MyReport_{tfm}.ctrf.json'.
  GitHubActionsCommandLineProvider
    Name: GitHub Actions report generator
    Version: *
    Description: GitHub Actions report generator to emit workflow commands so test runs produce a first-class experience on GitHub Actions.
    Options:
      --report-gh
        Arity: 0
        Hidden: False
        Description: Enable GitHub Actions report generator to emit workflow commands so test runs produce a first-class experience on GitHub Actions.
      --report-gh-annotations
        Arity: 1
        Hidden: False
        Description: Enable or disable GitHub Actions annotations for failed and skipped tests. Valid values are 'on' (also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0'). Defaults to 'on' when running on GitHub Actions.
      --report-gh-attachments
        Arity: 1
        Hidden: False
        Description: Stage failed-test attachments and a manifest in the specified absolute directory. The workflow is responsible for uploading this directory and linking the resulting artifact. Requires '--report-gh'.
      --report-gh-failure-details
        Arity: 1
        Hidden: False
        Description: Enable or disable expanding each failed test in the job summary into a collapsible section with its failure message, exception type, source location and stack trace. Valid values are 'on' (also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0'). Defaults to 'on' when running on GitHub Actions.
      --report-gh-groups
        Arity: 1
        Hidden: False
        Description: Enable or disable per-assembly log groups. Valid values are 'on' (also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0'). Defaults to 'on' when running on GitHub Actions.
      --report-gh-history
        Arity: 1
        Hidden: False
        Description: Read and update a bounded GitHub Actions test history snapshot at the specified path. The workflow is responsible for downloading the prior snapshot before the test run and uploading the updated file afterward. Requires '--report-gh'.
      --report-gh-history-window
        Arity: 1
        Hidden: False
        Description: Number of days of test history to retain and use for flaky-test context (1-90). Defaults to 30. Requires '--report-gh-history'.
      --report-gh-history-window-runs
        Arity: 1
        Hidden: False
        Description: Limit flaky-test context to the most recent 1-1000 run attempts within the day-based history window. By default, use all retained attempts. Requires '--report-gh-history'.
      --report-gh-slow-test-notices
        Arity: 1
        Hidden: False
        Description: Enable or disable GitHub Actions slow-test notices. Valid values are 'on' (also accepts 'true', 'enable', '1') or 'off' (also accepts 'false', 'disable', '0'). Defaults to 'on' when running on GitHub Actions.
      --report-gh-slow-test-threshold
        Arity: 1
        Hidden: False
        Description: The duration a test may run before a GitHub Actions slow-test notice is emitted. Accepts a bare number of seconds or a value with a unit suffix such as '90s', '2m', or '1.5h'. Defaults to 60s.
      --report-gh-step-summary
        Arity: 1
        Hidden: False
        Description: Control writing a markdown job summary to the GITHUB_STEP_SUMMARY file. Valid values are 'on' (also accepts 'true', 'enable', '1'), 'off' (also accepts 'false', 'disable', '0'), or 'on-failure' to write only when the test invocation fails. Defaults to 'on' when running on GitHub Actions.
      --report-gh-step-summary-sections
        Arity: 1..N
        Hidden: False
        Description: Select the content included in the GitHub Actions job summary. Specify one or more values, repeated, space-separated, or comma-separated: 'test-results', 'slow-tests', 'coverage', or 'all'. Defaults to 'all'. Requires '--report-gh'.
  HangDumpCommandLineProvider
    Name: Hang dump
    Version: *
    Description: Produce hang dump files when a test execution exceed a given time.
    Options:
      --hangdump
        Arity: 0
        Hidden: False
        Description: Generate a dump file if the test process hangs.
      --hangdump-filename
        Arity: 1
        Hidden: False
        Description: Specify the name of the dump file.
        Supports the following placeholders: {pname} (test application name), {pid} (process ID), {asm} (entry assembly name), {tfm} (target framework moniker), {arch} (process architecture), {time} (timestamp).
      --hangdump-timeout
        Arity: 1
        Hidden: False
        Description: Specify the timeout after which the dump will be generated.
        The timeout value is specified in one of the following formats:
            500ms, 500mil, 500millisecond, 500milliseconds,
            5400s, 5400sec, 5400second, 5400seconds,
            90m, 90min, 90minute, 90minutes,
            1.5h, 1.5hour, 1.5hours,
            1d, 1day, 1days.
            A bare number (with no suffix) is interpreted as milliseconds.
            Default is 30m.
      --hangdump-type
        Arity: 1
        Hidden: False
        Description: Specify the type of the dump.
        Valid values are {{GetExpectedHangDumpDescriptionOptions(tfm)}}.
        Default type is 'Full'.
      --hangdump-type-if-supported
        Arity: 1
        Hidden: False
        Description: Same as '--hangdump-type' but silently falls back (with an informational message) to the closest supported dump type when the requested type is not available on the current runtime (e.g. 'Triage' is only supported on .NET Core and falls back to 'Mini' on .NET Framework). Use this option to keep the same command line across CI matrices that mix .NET Framework and .NET. Valid values are 'Mini', 'Heap', 'Full', 'Triage', 'None'. Mutually exclusive with '--hangdump-type'.
  HtmlReportGeneratorCommandLine
    Name: HTML report generator
    Version: *
    Description: Produce a self-contained HTML report for the current test session.
    Options:
      --report-html
        Arity: 0
        Hidden: False
        Description: Enable generating an HTML report.
      --report-html-filename
        Arity: 1
        Hidden: False
        Description: The name of the generated HTML report. May include a relative or absolute path; relative paths are resolved against the test results directory and missing directories are created.
        Supports the following placeholders: {pname} (test application name), {pid} (process ID), {asm} (entry assembly name), {tfm} (target framework moniker), {arch} (process architecture), {time} (timestamp).
        Example: 'MyReport_{tfm}.html'.
  JUnitReportGeneratorCommandLine
    Name: JUnit XML report generator
    Version: *
    Description: Produce a JUnit XML report for the current test session.
    Options:
      --report-junit
        Arity: 0
        Hidden: False
        Description: Enable generating a JUnit XML report.
      --report-junit-filename
        Arity: 1
        Hidden: False
        Description: The name of the generated JUnit XML report. May include a relative or absolute path; relative paths are resolved against the test results directory and missing directories are created.
        Supports the following placeholders: {pname} (test application name), {pid} (process ID), {asm} (entry assembly name), {tfm} (target framework moniker), {arch} (process architecture), {time} (timestamp).
        Example: 'MyReport_{tfm}.xml'.
  MSBuildCommandLineProvider
    Name: MSBuild integration
    Version: *
    Description: Extension used to pass parameters from MSBuild node and the hosts.
    Options:
      --internal-msbuild-node
        Arity: 1
        Hidden: True
        Description: Used to pass the MSBuild node handle.
  ReproductionCommandLineOptionsProvider
    Name: Test failure reproduction
    Version: *
    Description: Records a reproduction recipe when tests fail, replays a recorded failure, and searches for the test that pollutes it.
    Options:
      --find-polluter
        Arity: 0
        Hidden: False
        Description: Searches the tests that ran before the replayed failure for a single test whose earlier execution makes it fail.
      --internal-reproduction-observation
        Arity: 1
        Hidden: True
        Description: *
      --repro
        Arity: 1
        Hidden: False
        Description: Replays a failure recorded in the specified reproduction recipe file by running the tests that preceded it serially, in their recorded order.
      --repro-max-runs
        Arity: 1
        Hidden: False
        Description: Sets the maximum number of test host processes that a replay or polluter search can launch. Defaults to 64.
      --repro-test
        Arity: 1
        Hidden: False
        Description: Selects which recorded failure to replay, by test UID. Defaults to the first failure in the recipe.
      --repro-timeout
        Arity: 1
        Hidden: False
        Description: Sets the overall time limit of a replay or polluter search, for example 90s or 30m. Defaults to 30m.
  RetryCommandLineOptionsProvider
    Name: Retry failed tests
    Version: *
    Description: Retry failed tests feature allows to restart test execution upon failure.
    Options:
      --internal-retry-pipename
        Arity: 1
        Hidden: True
        Description: Communication between the test host and the retry infra.
      --retry-failed-tests
        Arity: 1
        Hidden: False
        Description: Retry failed tests the given number of times.
      --retry-failed-tests-delay
        Arity: 1
        Hidden: False
        Description: Add a delay between retries. The delay is expressed as a time value, e.g. 200, 500ms, 1s, 2.5m, 1h, 1d. Default unit is milliseconds.
      --retry-failed-tests-max-percentage
        Arity: 1
        Hidden: False
        Description: Disable retry mechanism if the percentage of failed tests is greater than the specified value.
      --retry-failed-tests-max-tests
        Arity: 1
        Hidden: False
        Description: Disable retry mechanism if the number of failed tests is greater than the specified value.
  TrxReportGeneratorCommandLine
    Name: TRX report generator
    Version: *
    Description: Produce a TRX report for the current test session.
    Options:
      --report-trx
        Arity: 0
        Hidden: False
        Description: Enable generating TRX report.
      --report-trx-filename
        Arity: 1
        Hidden: False
        Description: The name of the generated TRX report. May include a relative or absolute path; relative paths are resolved against the test results directory and missing directories are created.
        Supports the following placeholders: {pname} (test application name), {pid} (process ID), {asm} (entry assembly name), {tfm} (target framework moniker), {arch} (process architecture), {time} (timestamp).
        Example: 'MyReport_{tfm}.trx'.
      --trx-mode
        Arity: 1
        Hidden: False
        Description: TRX generation mode: 'in-process' disables controller-backed recovery; 'out-of-process' enables it (the default on supported platforms). Requires '--report-trx'.
  VideoRecorderCommandLineProvider
    Name: Video recorder
    Version: *
    Description: Command-line options for the video recorder extension.
    Options:
      --capture-video
        Arity: 0..1
        Hidden: False
        Description: Record the screen during the test run. Optionally specify when to keep the video: 'on-failure' (default, keep only failing tests' footage) or 'always'.
      --capture-video-args
        Arity: 1
        Hidden: False
        Description: Extra arguments passed to the underlying recorder (currently ffmpeg), as output/encoding options. Requires --capture-video. Because the value usually starts with '-', use the '=' delimiter so it is not parsed as a separate option, e.g. --capture-video-args="-vf scale=1280:-1".
      --capture-video-chapters
        Arity: 1
        Hidden: False
        Description: Whether the per-session video includes one chapter bookmark per test: 'on' (default) or 'off'. Only applies with --capture-video-granularity session. Requires --capture-video.
      --capture-video-granularity
        Arity: 1
        Hidden: False
        Description: How recordings are split: 'test' (default, one video per test) or 'session' (one chaptered video for the whole run). Requires --capture-video.
      --capture-video-max-duration
        Arity: 1
        Hidden: False
        Description: Limit retained footage to roughly the last N seconds (a rolling buffer) to bound disk usage on long runs. Older footage that no running test needs is pruned. Requires --capture-video.
      --capture-video-source
        Arity: 1
        Hidden: False
        Description: What to capture: 'screen' (default, the full screen) or 'window' (only the current process window; Windows only, falls back to full screen elsewhere). Requires --capture-video.
Registered tools:
  Microsoft.Testing.Extensions.TrxReport.AgentTool
    Command: agent-trx
    Name: TRX agent index tool
    Version: *
    Description: Creates an indexed diagnostic view of one TRX report.
    Tool command line providers:
      Microsoft.Testing.Extensions.TrxReport.AgentTool
        Name: TRX agent index tool
        Version: *
        Description: Creates an indexed diagnostic view of one TRX report.
        Options:
          --input-trx
            Arity: 1
            Hidden: False
            Description: The input TRX report path.
          --output-jsonl
            Arity: 1
            Hidden: False
            Description: The new JSONL output file path.
  Microsoft.Testing.Extensions.TrxReport.MergeTool
    Command: merge-trx
    Name: TRX report merge tool
    Version: *
    Description: Merges multiple TRX files into one from the command line.
    Tool command line providers:
      Microsoft.Testing.Extensions.TrxReport.MergeTool
        Name: TRX report merge tool
        Version: *
        Description: Merges multiple TRX files into one from the command line.
        Options:
          --input
            Arity: 2..N
            Hidden: False
            Description: Two or more input TRX file paths.
          --output-trx
            Arity: 1
            Hidden: False
            Description: The output TRX file path.
  TrxCompareTool
    Command: ms-trxcompare
    Name: TRX comparer tool
    Version: *
    Description: This tool allows to compare and highlights differences between 2 TRX reports.
    Tool command line providers:
      TrxCompareTool
        Name: TRX comparer tool
        Version: *
        Description: This tool allows to compare and highlights differences between 2 TRX reports.
        Options:
          --baseline-trx
            Arity: 1
            Hidden: False
            Description: The baseline TRX file.
          --trx-to-compare
            Arity: 1
            Hidden: False
            Description: The TRX file to compare with the baseline.
""";

        testHostResult.AssertOutputMatchesLines(wildcardPattern);
    }

    private static string GetExpectedHangDumpDescriptionOptions(string tfm)
        => TargetFrameworks.NetFramework.Contains(tfm)
            ? "'Mini', 'Heap', 'Full', 'None'"
            : "'Mini', 'Heap', 'Full', 'Triage', 'None'";

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        public const string AllExtensionsAssetName = "AllExtensionsInfoTest";

        private const string AllExtensionsTestCode = """
#file AllExtensionsInfoTest.csproj
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
        <ImplicitUsings>enable</ImplicitUsings>
        <Nullable>enable</Nullable>
        <OutputType>Exe</OutputType>
        <LangVersion>preview</LangVersion>
        <GenerateTestingPlatformEntryPoint>false</GenerateTestingPlatformEntryPoint>
        <IsTestingPlatformApplication>true</IsTestingPlatformApplication>
    </PropertyGroup>
    <ItemGroup>
        <PackageReference Include="Microsoft.Testing.Platform.MSBuild" Version="$MicrosoftTestingPlatformVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.AzureDevOpsReport" Version="$MicrosoftTestingPlatformVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.AzureFoundry" Version="$MicrosoftTestingExtensionsAzureFoundryVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.CrashDump" Version="$MicrosoftTestingPlatformVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.CtrfReport" Version="$MicrosoftTestingExtensionsCtrfReportVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.GitHubActionsReport" Version="$MicrosoftTestingExtensionsGitHubActionsReportVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.HangDump" Version="$MicrosoftTestingPlatformVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.HotReload" Version="$MicrosoftTestingPlatformVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.HtmlReport" Version="$MicrosoftTestingPlatformVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.JUnitReport" Version="$MicrosoftTestingExtensionsJUnitReportVersion$" />
        <!-- PackagedApp ships only for .NET (no netstandard2.0 / net462 asset), so exclude it on .NET Framework. -->
        <PackageReference Include="Microsoft.Testing.Extensions.PackagedApp" Version="$MicrosoftTestingExtensionsPackagedAppVersion$" Condition=" '$(TargetFramework)' != 'net462' " />
        <PackageReference Include="Microsoft.Testing.Extensions.Reproduction" Version="$MicrosoftTestingPlatformVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.Retry" Version="$MicrosoftTestingPlatformVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.Telemetry" Version="$MicrosoftTestingPlatformVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="$MicrosoftTestingPlatformVersion$" />
        <PackageReference Include="Microsoft.Testing.Extensions.VideoRecorder" Version="$MicrosoftTestingExtensionsVideoRecorderVersion$" />
    </ItemGroup>
</Project>

#file Program.cs
using AllExtensionsInfoTest;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Services;

public class Program
{
    public static async Task<int> Main(string[] args)
    {
        ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
        builder.RegisterTestFramework(
            sp => new TestFrameworkCapabilities(),
            (_,__) => new DummyTestFramework());
        builder.AddSelfRegisteredExtensions(args);
        using ITestApplication app = await builder.BuildAsync();
        return await app.RunAsync();
    }
}

public class DummyTestFramework : ITestFramework
{
    public string Uid => nameof(DummyTestFramework);

    public string Version => "2.0.0";

    public string DisplayName => nameof(DummyTestFramework);

    public string Description => nameof(DummyTestFramework);

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context)
        => Task.FromResult(new CreateTestSessionResult() { IsSuccess = true });
    public Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context)
        => Task.FromResult(new CloseTestSessionResult() { IsSuccess = true });
    public Task ExecuteRequestAsync(ExecuteRequestContext context)
    {
       context.Complete();
       return Task.CompletedTask;
    }
}
""";

        public string AllExtensionsTargetAssetPath => GetAssetPath(AllExtensionsAssetName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (AllExtensionsAssetName, AllExtensionsAssetName,
                AllExtensionsTestCode
                .PatchTargetFrameworks(TargetFrameworks.All)
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion)
                .PatchCodeWithReplace("$MicrosoftTestingExtensionsCtrfReportVersion$", MicrosoftTestingExtensionsCtrfReportVersion)
                .PatchCodeWithReplace("$MicrosoftTestingExtensionsJUnitReportVersion$", MicrosoftTestingExtensionsJUnitReportVersion)
                .PatchCodeWithReplace("$MicrosoftTestingExtensionsGitHubActionsReportVersion$", MicrosoftTestingExtensionsGitHubActionsReportVersion)
                .PatchCodeWithReplace("$MicrosoftTestingExtensionsPackagedAppVersion$", MicrosoftTestingExtensionsPackagedAppVersion)
                .PatchCodeWithReplace("$MicrosoftTestingExtensionsVideoRecorderVersion$", MicrosoftTestingExtensionsVideoRecorderVersion)
                .PatchCodeWithReplace("$MicrosoftTestingExtensionsAzureFoundryVersion$", MicrosoftTestingExtensionsAzureFoundryVersion));
    }

    public TestContext TestContext { get; set; }
}
