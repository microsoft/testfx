# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/)

## <a name="3.0.0" />[3.0.0] - Unreleased

See full log [of v4.5.3...main](https://github.com/microsoft/testfx/compare/v4.5.3...main)

### Breaking changes

* Replace `ITestHostProcessInformation.HasExitedGracefully` with `HasReceivedTestHostCompletedMessage`, which reports receipt of the test host's completion message rather than successful process termination. Update custom implementations and rebuild extensions using this interface alongside MTP 3, including CrashDump, HangDump, and report-recovery consumers. Exit-code handling, recovery decisions, the IPC protocol, and the existing telemetry payload key are unchanged. See [#12358](https://github.com/microsoft/testfx/issues/12358).
* Remove the obsolete `CancelledTestNodeStateProperty` in-process result state. Test frameworks must throw `OperationCanceledException` with the cancellation token supplied by Microsoft.Testing.Platform instead. Extensions compiled against the removed type must upgrade alongside the platform. Cancellation requests and older-peer wire-state representations remain supported. See [#12312](https://github.com/microsoft/testfx/issues/12312).
* Remove `TestApplication.CreateServerModeBuilderAsync`. Use `TestApplication.CreateBuilderAsync` and explicitly include exactly one `--server` argument, preserving the old helper's server-mode selection. See [#12312](https://github.com/microsoft/testfx/issues/12312).
* Remove the obsolete internal `Helpers.AppVersion.DefaultSemVer` shim. Use `PlatformVersion.Version` instead. CrashDump, HangDump, Retry, and TRX 2.2.1 binaries still bind this shim and must upgrade. The compatibility fixture retains HotReload/Telemetry 2.2.1 and TRX 2.3.0, using matching current CrashDump/HangDump/Retry/MSBuild builds where older versions also bind the removed cancellation state. See [#12312](https://github.com/microsoft/testfx/issues/12312).
* Remove the diagnostic environment-variable aliases `TESTINGPLATFORM_DIAGNOSTIC_OUTPUT_FILEPREFIX` and `TESTINGPLATFORM_DIAGNOSTIC_FILELOGGER_SYNCHRONOUSWRITE`. Use `TESTINGPLATFORM_DIAGNOSTIC_FILE_PREFIX` and `TESTINGPLATFORM_DIAGNOSTIC_SYNCHRONOUS_WRITE`, respectively; the old names are now ignored. See [#12312](https://github.com/microsoft/testfx/issues/12312).
* Retire the old execution-orchestrator facade/concrete builder getter and parameterless internal process wait. Rebuild extensions against `ITestApplicationBuilder.TestHostOrchestrator` / `ITestHostExecutionOrchestrator` and pass an explicit cancellation token to `WaitForExitAsync`; these removals require Retry 2.3.0 or later, independently of other MTP 3 breaks. See [the migration boundaries](decisions/mtp-3-legacy-extension-contracts.md) and [#12314](https://github.com/microsoft/testfx/issues/12314).
* Stop exporting legacy extension polyfills from the platform, while retaining supported legacy-target helpers in TRX/JUnit and other consumers. Upgrade affected Telemetry, TRX report/abstractions, and VSTestBridge legacy-target assets from 2.0.x to 2.1.0 or later. This does not retire all 2.x extension binaries; see [the package-specific evidence](decisions/mtp-3-legacy-extension-contracts.md).
* End platform-internals friend access for the retired `Microsoft.Testing.Framework` and `MSTest.Engine` assemblies. Migrate those old engines to current `MSTest.SourceGeneration`; current source generation remains supported, tracked by [#12314](https://github.com/microsoft/testfx/issues/12314).
* Remove the MTP application's `--no-ansi` and `--no-progress` options; use `--ansi off` and `--progress off`. The native SDK's separately owned switches are unaffected. Build runners must also migrate their application arguments; see the [Arcade delivery prerequisite](decisions/legacy-cli-migrations.md#remaining-prerequisite), tracked in [#12314](https://github.com/microsoft/testfx/issues/12314).
* Remove HangDump's legacy `%p` filename substitution; use `{pid}`. Other supported templates, configured root names, and results-directory path rules are preserved. CrashDump's .NET runtime-owned percent tokens are unaffected, tracked in [#12314](https://github.com/microsoft/testfx/issues/12314).
* Emit only canonical OpenTelemetry attributes and instruments. Remove legacy test aliases, `Extension.*`, `SessionUid` / `RequestType` tags, `tests.*` instruments, and the `TESTINGPLATFORM_OTEL_EMIT_LEGACY_ATTRIBUTES` switch. Migrate `passed` / `failed` to `pass` / `fail`, and `tests.duration` milliseconds to `test.case.duration` seconds; span durations remain in milliseconds. See the [complete migration map](decisions/canonical-telemetry.md#migration-map) and [#12314](https://github.com/microsoft/testfx/issues/12314).

* Drop the dedicated .NET 8 and .NET 9 assets from Microsoft.Testing.Platform and its extensions, including the packaged-app controllers. The supported modern .NET targets are .NET 10 and .NET 11; existing .NET Standard and .NET Framework assets remain where provided, in [#12185](https://github.com/microsoft/testfx/pull/12185).
* Retarget the modern `Microsoft.Testing.Platform.ServerMode.Client.Sources` source slice to .NET 10. Consumers below .NET 10, including .NET 8 and .NET 9, now select the preserved Jsonite fallback instead of the in-box System.Text.Json source slice; legacy source compilation remains covered, in [#12185](https://github.com/microsoft/testfx/pull/12185).
* Default `--show-stdout` and `--show-stderr` to `Failed` in all environments, instead of `All` outside AI-agent environments. To keep captured output for visible passing and skipped test results, pass `--show-stdout all --show-stderr all`, in [#12206](https://github.com/microsoft/testfx/pull/12206).
* Remove the obsolete `ITestHostManager.AddTestSessionLifetimeHandle` registration aliases. Use the existing `AddTestSessionLifetimeHandler` overloads instead, in [#12200](https://github.com/microsoft/testfx/pull/12200).
* Remove the legacy `TestRequestExecutionTimeInfo` compatibility shim used by `Microsoft.Testing.Platform.MSBuild` 2.2.x and earlier. Update older MSBuild integrations alongside the platform, in [#12189](https://github.com/microsoft/testfx/pull/12189).

### Added

* Show the first failure (exception type and message) of tests recovered by in-process retry in the Azure DevOps job summary's flaky tests list, in [#13178](https://github.com/microsoft/testfx/pull/13178).
* Add [`--shard-count N`](mstest-partitioning.md#shard-one-invocation-across-local-processes) to distribute a supported framework's test module across local child processes. MSTest opts in using its existing partition selector; Retry runs inside each shard, and results-directory isolation applies to relative report filenames, while explicitly configured absolute filenames and external output paths are not rewritten and may collide. Local process distribution requires .NET 10 or later, in [#12625](https://github.com/microsoft/testfx/pull/12625).
* Add experimental invocation lifetime handlers for setup and cleanup around a test application or server run request. Invocation-wide coordination across `dotnet test` modules requires a supporting SDK; older SDKs retain per-module behavior, in [#12602](https://github.com/microsoft/testfx/pull/12602) and [#12633](https://github.com/microsoft/testfx/pull/12633).
* Add an experimental controller data-consumer capability for extensions to observe data published by an existing test-host controller without starting one solely for observation, in [#12586](https://github.com/microsoft/testfx/pull/12586).
* Add `--trx-mode:in-process` for TRX generation without a TRX controller, and `--trx-mode:out-of-process` to explicitly request controller-backed recovery. In-process mode cannot recover reports after a crash, hang, or termination, in [#12318](https://github.com/microsoft/testfx/pull/12318).
* Add opt-in test-host CPU and memory instruments through `TESTINGPLATFORM_OTEL_PROCESS_METRICS=1`. Measurements cover the current host process and require the application to activate MTP diagnostics and a metrics listener or provider; the setting does not configure an exporter or change scheduling, in [#12640](https://github.com/microsoft/testfx/pull/12640).
* Add `--report-gh-history-window-runs` to limit GitHub Actions history to recent run attempts within the configured day window, in [#12613](https://github.com/microsoft/testfx/pull/12613).
* Add `--coverage-threshold-line` and `--coverage-threshold-branch` to require minimum overall coverage per test application using collector-provided measurements. Missing or ambiguous measurements fail the requirement; violations return exit code 14 when the run would otherwise succeed, by @Evangelink in [#11814](https://github.com/microsoft/testfx/pull/11814)
* Forward collector-provided coverage summaries and validated artifact post-processing measurements through native `dotnet test` when both peers negotiate support, preserving artifact and exit-code behavior with older SDKs rather than inventing solution-wide totals, by @Evangelink in [#12114](https://github.com/microsoft/testfx/pull/12114)
* Negotiate JSON-RPC `client/showMessage` user output between the server and source-only client, retaining `client/log` for legacy or unacknowledged peers, by @drognanar in [#11712](https://github.com/microsoft/testfx/pull/11712)
* Include available UTC start and stop timestamps alongside test durations in JSON-RPC results, consistently across the System.Text.Json and legacy Jsonite serializers while omitting unknown endpoints, by @Evangelink in [#12191](https://github.com/microsoft/testfx/pull/12191)
* Add `--report-gh-attachments <directory>` to stage failed-test attachments and per-test association manifests for workflow-managed upload and download links. The option requires an absolute directory and does not authenticate to GitHub or upload files from the test process, by @Evangelink in [#12184](https://github.com/microsoft/testfx/pull/12184)
* Ship native `win-arm64` packaged-app controller layouts in `Microsoft.Testing.Extensions.PackagedApp.MSBuild`, beside `win-x64`, so ARM64 machines run packaged WinUI and UWP tests without an x64 .NET runtime or emulation. The controller layouts moved to `tools/AppModelController/<tfm>/<rid>/`; the targets select the architecture from the .NET SDK in use (override with `TestingPlatformPackagedAppControllerArchitecture` set to `x64` or `arm64`). The controller's architecture is independent of the packaged application's architecture.
* Add experimental, opt-in scroll-region progress for cursor-capable terminals. Set `MTP_PROGRESS_SCROLL_REGION=1` to pin in-place progress to reserved bottom rows so text that tests write directly to the console is not overwritten or erased by progress redraws; see [#4425](https://github.com/microsoft/testfx/issues/4425) and the [decision record](decisions/scroll-region-progress.md), by @Evangelink
* Allow configuring the slow-test notice threshold (default 60 seconds, `0` disables) through `platformOptions:slowTestThresholdSeconds` in `testconfig.json`. The `MTP_PROGRESS_SLOW_TEST_SECONDS` environment variable still takes precedence, by @Evangelink.

### Changed

* Keep stable `Microsoft.Testing.Extensions.CtrfReport` 2.x packages, including 2.5.3, on CTRF 0.2.0; the upcoming 3.0.0 package aligned with Microsoft.Testing.Platform 3.0 adopts CTRF 0.3.0 by default, including structured assertion failures, while retaining support for compatible older report inputs. The extension remains opt-in in MSTest.Sdk, by @Evangelink in [#11953](https://github.com/microsoft/testfx/pull/11953), [#11958](https://github.com/microsoft/testfx/pull/11958), and [#12313](https://github.com/microsoft/testfx/pull/12313).
* Allow compatible opt-in test orchestrators to compose in stage order, including sharding and Retry, while preserving the standalone contract for orchestrators that do not opt in, in [#12599](https://github.com/microsoft/testfx/pull/12599) and [#12625](https://github.com/microsoft/testfx/pull/12625).
* Include an AI-agent detection flag and a normalized `COPILOT_AGENT_SESSION_ID` correlation value in optional usage telemetry; existing telemetry opt-outs remain in effect, in [#12508](https://github.com/microsoft/testfx/pull/12508).
* Show passing tests with prior failures in GitHub Actions summaries when history is enabled, without changing their outcomes, in [#12635](https://github.com/microsoft/testfx/pull/12635).
* Show artifact file counts in terminal headings, render unselected affected-test modules as normal module completions, and recognize foot and WezTerm as ANSI-capable terminals, in [#12563](https://github.com/microsoft/testfx/pull/12563), [#12537](https://github.com/microsoft/testfx/pull/12537), and [#12587](https://github.com/microsoft/testfx/pull/12587).
* Increase the default non-cursor progress heartbeat silence threshold from 30 to 60 seconds and measure it from visible reporter output, so hidden test results no longer postpone heartbeats. `MTP_PROGRESS_SILENCE_SECONDS` still overrides the interval, and `0` disables the heartbeat, by @Evangelink in [#12141](https://github.com/microsoft/testfx/pull/12141)
* Put non-cursor terminal verdicts and failing-module diagnostics before optional slow-test lists and artifacts, while retaining interactive summary ordering, by @Evangelink in [#12141](https://github.com/microsoft/testfx/pull/12141)
* Distinguish elapsed time from cumulative test time in CI summaries, explain runner-policy exits separately from failed test results, and group Azure DevOps skips by reason and execution platform without inferring missing history, by @Evangelink in [#11970](https://github.com/microsoft/testfx/pull/11970) and [#12142](https://github.com/microsoft/testfx/pull/12142)
* Render Azure DevOps skip-reason groups as wrapping list entries rather than tables, and show shared module and platform context once for single-module summaries, by @Evangelink in [#12236](https://github.com/microsoft/testfx/pull/12236)
* Coalesce HangDump activity notifications instead of performing one IPC round trip per test result, while ensuring a dump is never triggered before the configured inactivity timeout, by @thomhurst in [#12167](https://github.com/microsoft/testfx/pull/12167)
* Update the MessagePack dependency to 3.1.12 in [#12039](https://github.com/microsoft/testfx/pull/12039)

### Fixed

* Preserve tree-node filter operator precedence, in [#12574](https://github.com/microsoft/testfx/pull/12574).
* Complete Azure DevOps test runs correctly when a completion request must be retried, in [#12588](https://github.com/microsoft/testfx/pull/12588).
* Report invalid TRX producer data as a failed session instead of crashing, and provide a fallback class name for nodes without type information, in [#12510](https://github.com/microsoft/testfx/pull/12510) and [#12466](https://github.com/microsoft/testfx/pull/12466).
* Prevent the .NET Framework file logger from starving its shutdown work under thread-pool pressure, in [#12608](https://github.com/microsoft/testfx/pull/12608).
* Include data-row arguments and custom display names in GitHub Actions failure, flaky-test and slowest-test summaries while retaining fully qualified method names, by @Evangelink in [#12139](https://github.com/microsoft/testfx/pull/12139)
* Preserve Azure DevOps data-row display names and their associated durations while retaining canonical method identities for history. Retry interrupted result-metadata updates without republishing accepted test results, by @Evangelink in [#12150](https://github.com/microsoft/testfx/pull/12150)
* Detect OpenCode through its `OPENCODE` environment variable so AI-agent terminal defaults apply correctly, by @Evangelink in [#12174](https://github.com/microsoft/testfx/pull/12174)

## <a name="2.5.3" />[2.5.3] - 2026-11-11

See full log [of v4.5.2...v4.5.3](https://github.com/microsoft/testfx/compare/v4.5.2...v4.5.3)

### Changed

* Coalesce HangDump activity notifications instead of performing one IPC round trip per test result, while ensuring a dump is never triggered before the configured inactivity timeout, by @thomhurst and @Evangelink in [#12231](https://github.com/microsoft/testfx/pull/12231)
* Distinguish elapsed time from cumulative test time in CI summaries, show bounded Azure DevOps skip-reason groups with platform context, and report authoritative runner-policy exits separately from failed test results, by @Evangelink in [#12149](https://github.com/microsoft/testfx/pull/12149)
* Localize Azure DevOps live-publishing and history diagnostics, by @Evangelink in [#12209](https://github.com/microsoft/testfx/pull/12209)
* Render Azure DevOps skip-reason groups as wrapping list entries rather than tables, and show shared module and platform context once for single-module summaries, by @Evangelink in [#12246](https://github.com/microsoft/testfx/pull/12246)

### Fixed

* Include data-row arguments and custom display names in GitHub Actions failure, flaky-test and slowest-test summaries while retaining fully qualified method names, by @Evangelink in [#12144](https://github.com/microsoft/testfx/pull/12144)
* Preserve Azure DevOps data-row display names and their associated durations while retaining canonical method identities for history. Retry interrupted result-metadata updates without republishing accepted test results, by @Evangelink in [#12163](https://github.com/microsoft/testfx/pull/12163)
* Detect OpenCode through its `OPENCODE` environment variable so AI-agent terminal defaults apply correctly, by @Evangelink in [#12178](https://github.com/microsoft/testfx/pull/12178)
* Diagnose uncorrelated JSON-RPC errors with `id: null` without ending server sessions, replying to the error or completing unrelated pending client requests, while preserving request accounting, by @Evangelink in [#12286](https://github.com/microsoft/testfx/pull/12286)
* Correct TRX artifact publication with Retry, moving the final default or relative report to the results directory while retaining earlier attempt reports under `Retries`, preserving attachment paths and forwarding relocated artifacts through native `dotnet test` and packaged-app controllers, by @Evangelink in [#12290](https://github.com/microsoft/testfx/pull/12290)
* Preserve nested and aggregate exception causes in CTRF, HTML and JUnit reports while retaining explicit failure explanations and existing simple-exception stack traces, by @Evangelink in [#12297](https://github.com/microsoft/testfx/pull/12297)
* Preserve complete CTRF attachment paths instead of truncating references longer than 4,096 characters, while retaining diagnostic size limits for attachment names and descriptions, by @Evangelink in [#12359](https://github.com/microsoft/testfx/pull/12359)

## <a name="2.5.2" />[2.5.2] - 2026-10-27

See full log [of v4.5.1...v4.5.2](https://github.com/microsoft/testfx/compare/v4.5.1...v4.5.2)

### Changed

* Reduce startup work when parsing build metadata, validating extension options and resolving services, by @thomhurst in [#12085](https://github.com/microsoft/testfx/pull/12085) and [#12086](https://github.com/microsoft/testfx/pull/12086)
* Increase the Azure DevOps live-publishing attachment limit from 16 MiB to 75 MiB per file, while continuing to report oversized or unreadable attachments without failing otherwise successful tests, by @Evangelink in [#12101](https://github.com/microsoft/testfx/pull/12101)
* Update the MessagePack dependency to 3.1.11, by @Evangelink in [#12026](https://github.com/microsoft/testfx/pull/12026)
* Update localized platform, Azure DevOps report, GitHub Actions report and packaged-app messages, by @Evangelink and @nohwnd-bot in [#11898](https://github.com/microsoft/testfx/pull/11898), [#11899](https://github.com/microsoft/testfx/pull/11899), [#11900](https://github.com/microsoft/testfx/pull/11900), [#11973](https://github.com/microsoft/testfx/pull/11973), [#12025](https://github.com/microsoft/testfx/pull/12025) and [#12090](https://github.com/microsoft/testfx/pull/12090)
* Mark blocking file-logger disposal as unsupported on browser and WASI runtimes, where shutdown must await asynchronous disposal, by @Evangelink in [#12098](https://github.com/microsoft/testfx/pull/12098)

### Fixed

* Restore native `dotnet test` routing for packaged full-trust Windows applications, including project-local controller staging, preserved launch-profile arguments and informational help/discovery requests, by @Sergio0694 and @Evangelink in [#11818](https://github.com/microsoft/testfx/pull/11818) and [#11854](https://github.com/microsoft/testfx/pull/11854)
* Forward MSTest's `--filter` expression through the packaged-app sidecar for native `dotnet test` and `InvokeTestingPlatform`, preserving argument boundaries and leaving filter evaluation to the activated host, by @Sergio0694 in [#11837](https://github.com/microsoft/testfx/pull/11837)
* Generate sidecar launcher configuration for packaged Test Explorer sources without overwriting caller-owned launcher files, and accept Test Explorer's JSON-RPC server arguments for discovery and execution, by @Evangelink in [#12054](https://github.com/microsoft/testfx/pull/12054)
* Preserve a shared logical CTRF `runId` across coordinated modules and retries without substituting a module-local `dotnet test` execution ID, by @Evangelink in [#11832](https://github.com/microsoft/testfx/pull/11832)
* Keep CTRF execution lifecycles and physical retry-attempt identities distinct, preserving stable lifecycle IDs through retry consolidation and retaining ambiguous or legacy results without guessing their history, by @Evangelink in [#11835](https://github.com/microsoft/testfx/pull/11835)
* Preserve the invocation working directory for ordinary controller-launched test hosts so relative paths such as `--coverage-settings test.runsettings` keep working under `dotnet run`, while retaining the configured working directory for custom test host launchers, by @Evangelink in [#11858](https://github.com/microsoft/testfx/pull/11858)
* Escape non-ASCII discovery JSON characters so headless Windows console encodings cannot corrupt test names or introduce invalid JSON control characters, by @Evangelink in [#11904](https://github.com/microsoft/testfx/pull/11904)
* Actually remove environment variables requested by a test-host configuration provider instead of retaining their previous values, by @Evangelink in [#11974](https://github.com/microsoft/testfx/pull/11974)
* Align terminal summary verdicts with framework-session failures, minimum executed-test counts that exclude skipped tests, and explicit zero-test allowances, by @Evangelink in [#12031](https://github.com/microsoft/testfx/pull/12031)
* Write warnings and errors to the console when startup fails before the native `dotnet test` pipe handshake, allowing the SDK to surface the failure diagnostics, by @Evangelink in [#12027](https://github.com/microsoft/testfx/pull/12027)
* Preserve GitHub Actions groups, failure/skip annotations and slow-test notices through native `dotnet test` when the SDK negotiates protocol 1.3.0 or later; older SDKs require running the test executable directly for those workflow commands, by @Evangelink in [#12055](https://github.com/microsoft/testfx/pull/12055)
* Restore MSBuild module information and result reporting for ordinary controller-backed test hosts while keeping AppContainer children off the outer build pipe, and create the result directory before initializing the module log, by @Evangelink in [#12057](https://github.com/microsoft/testfx/pull/12057)
* Correct the experimental diagnostic documentation link for `IChatClientProvider`, by @Evangelink in [#11901](https://github.com/microsoft/testfx/pull/11901)

## <a name="2.5.1" />[2.5.1] - 2026-10-07

See full log [of v4.5.0...v4.5.1](https://github.com/microsoft/testfx/compare/v4.5.0...v4.5.1)

### Added

* Add `Microsoft.Testing.Extensions.PackagedApp.MSBuild`, an MTP-versioned package containing shared MSBuild targets, a classic UWP bootstrap, and complete .NET 8 and .NET 9 `win-x64` out-of-process controller layouts for packaged Windows test applications. The integration is shared by `MSTest.Sdk` and explicit MSTest metapackage/adapter consumers without adding a Windows controller dependency to ordinary adapter projects, by @Evangelink in [#11777](https://github.com/microsoft/testfx/pull/11777)

### Changed

* Use a blocking wait instead of CPU-spinning by default when the VSTest bridge synchronously waits for discovery and result publication, by @Evangelink in [#11786](https://github.com/microsoft/testfx/pull/11786)
* Update the Code Coverage extension dependency to stable 18.12.0, by @Evangelink in [#11789](https://github.com/microsoft/testfx/pull/11789)
* Synchronize TRX reporting's vendored xxHash implementation with dotnet/runtime, using inline-array state buffers on modern .NET while preserving hash output and test-ID generation, by @Evangelink in [#11771](https://github.com/microsoft/testfx/pull/11771)

### Fixed

* Resolve controller-backed test result paths once at startup so tests that change the current directory cannot redirect or orphan TRX recovery sidecars, while preserving controller ownership of result directories, by @Evangelink in [#11772](https://github.com/microsoft/testfx/pull/11772)
* Serialize shared Azure DevOps run admission, owner election, completion and cleanup so late modules cannot join a closing run or lose their successor's run-id file. Report oversized, missing and unreadable attachment upload failures explicitly while continuing subsequent uploads, by @Evangelink in [#11774](https://github.com/microsoft/testfx/pull/11774)
* Allow in-process server-mode cancellation callbacks to finish within the remaining shutdown grace period before abandoning their cancellation source, by @dotnet-maestro in [#11751](https://github.com/microsoft/testfx/pull/11751)

## <a name="2.5.0" />[2.5.0] - 2026-10-05

See full log [of v4.4.1...v4.5.0](https://github.com/microsoft/testfx/compare/v4.4.1...v4.5.0)

### Added

* Introduce an experimental `ITestHostExecutionOrchestratorMiddleware` composed around exactly one existing `ITestHostExecutionOrchestrator` invocation, as a v1 single-invocation composition boundary. Register middleware via the new `AddTestHostExecutionOrchestratorMiddleware` extension method on `ITestHostOrchestratorManager`. This is not a typed multi-run retry/stress/shard engine: middleware cannot repeat, shard, or rewrite the wrapped orchestrator's result, must propagate downstream exceptions and cancellation unchanged, and the existing `--retry-failed-tests` orchestrator is unaffected, by @Evangelink in [#11607](https://github.com/microsoft/testfx/pull/11607)
* Enable native Microsoft.Testing.Platform execution for UWP and AppContainer Windows test hosts through a full-trust sidecar controller, including exact package-SID authorization for controller and extension pipes, LocalState artifact recovery, and multi-host Retry activation, by @Evangelink in [#11484](https://github.com/microsoft/testfx/pull/11484)
* Add provider-independent activation of Microsoft.Testing.Platform activities and metrics, plus focused OpenTelemetry resource helpers for composing test and CI provenance with application-owned providers such as Aspire ServiceDefaults, by @Evangelink in [#11521](https://github.com/microsoft/testfx/pull/11521) and [#11526](https://github.com/microsoft/testfx/pull/11526)
* Add `Microsoft.Testing.Extensions.Configuration` to import a caller-owned Microsoft.Extensions.Configuration snapshot, unambiguous platform-service lookup APIs for applications using Microsoft.Extensions.DependencyInjection, and provider/arity metadata for `dotnet test` command-line options, by @Evangelink in [#11563](https://github.com/microsoft/testfx/pull/11563)
* Generate opt-in C#, Visual Basic and F# entry points that run Microsoft.Testing.Platform inside a caller-owned Microsoft.Extensions.Hosting host, with cooperative cancellation, deterministic host ownership and optional host-owned OpenTelemetry, by @Evangelink in [#11595](https://github.com/microsoft/testfx/pull/11595)
* Add the experimental `ITestingPlatformBuilderConfigurator` extension point so caller-owned host services can configure the Microsoft.Testing.Platform application builder before execution, by @Evangelink in [#11635](https://github.com/microsoft/testfx/pull/11635)
* Add the experimental `ExecuteRequestContext.StartTestExecutionAsync` and `TestExecution` APIs so test frameworks can publish a canonical test lifecycle without depending on internal activity, reservation or message-bus types, by @Evangelink in [#11630](https://github.com/microsoft/testfx/pull/11630)
* Expose experimental `IDiagnosticLoggingInformation` to extensions, providing the active diagnostic log file, minimum level and synchronous-write mode while preserving relocation and disabled-logging semantics, by @Evangelink in [#11653](https://github.com/microsoft/testfx/pull/11653)

### Changed

* Align the CTRF reporter with the first internally consistent upstream specification release by emitting `specVersion: 0.1.0` and pinning documentation to the immutable `v0.1.0` schema, by @Evangelink in [#11731](https://github.com/microsoft/testfx/pull/11731)
* Populate CTRF `testId`, `executionId` and retry `attemptId` fields with stable logical-test and per-execution identities while retaining the bounded `extra.uid` field for compatibility, by @Evangelink in [#11602](https://github.com/microsoft/testfx/pull/11602)
* Correlate asynchronously produced test-result spans with actual framework execution and use canonical MSTest execution activities so automatic and custom child spans retain the correct test topology, by @Evangelink in [#11529](https://github.com/microsoft/testfx/pull/11529) and [#11596](https://github.com/microsoft/testfx/pull/11596)
* Reduce duplicate test-identity computation when merging HTML reports, by @Evangelink in [#11076](https://github.com/microsoft/testfx/pull/11076)
* Replace repeated LINQ passes in Azure DevOps result-date calculations with allocation-free single-pass scans, by @Evangelink in [#11403](https://github.com/microsoft/testfx/pull/11403)
* Enrich and redesign Azure DevOps job summaries with pass rates, flaky-test history, duration comparisons, dependency edges, focused failure diagnostics and compact deterministic multi-module presentation, by @Evangelink in [#11337](https://github.com/microsoft/testfx/pull/11337) and [#11335](https://github.com/microsoft/testfx/pull/11335)
* Reuse a static Jsonite type-dispatch table for .NET Framework and `netstandard2.0` server-mode serialization, avoiding a dictionary and captured delegates on every JSON message, by @Evangelink in [#11522](https://github.com/microsoft/testfx/pull/11522)
* Normalize Retry artifact-recovery containment prefixes once per directory instead of recomputing them for every recovered record and artifact, by @Evangelink in [#11671](https://github.com/microsoft/testfx/pull/11671)

### Fixed

* Preserve the native `dotnet test` execution ID across PackagedApp AUMID activation so packaged WinUI hosts reconnect to the controller's existing test session instead of generating a conflicting handshake, while retaining the explicit environment allowlist and one-shot cleanup, by @Evangelink in [#11499](https://github.com/microsoft/testfx/pull/11499)
* Re-register the requested PackagedApp development layout when Windows still points the package identity at an older build directory, while preserving application data and refusing to replace conflicting non-development registrations, by @Sergio0694 in [#11372](https://github.com/microsoft/testfx/pull/11372)
* Prevent a cancellation callback ordering race in the Hot Reload extension from allowing another test run after shutdown has started, by @Evangelink in [#11401](https://github.com/microsoft/testfx/pull/11401)
* Keep each Hot Reload iteration active until the test framework reports request completion, avoiding premature message-bus draining and iteration shutdown, by @Copilot in [#11646](https://github.com/microsoft/testfx/pull/11646)
* Log normal cooperative-cancellation pipe closure as a concise lifecycle event instead of an exception-shaped DEBUG diagnostic, by @Evangelink in [#11416](https://github.com/microsoft/testfx/pull/11416)
* Publish Azure DevOps retry metadata and flaky-result fields so tests that pass on rerun display the native flaky badge and retain their attempt history, by @Evangelink in [#11598](https://github.com/microsoft/testfx/pull/11598) and [#11610](https://github.com/microsoft/testfx/pull/11610)
* Launch .NET 10 modern UWP tests when the AppX recipe names the published executable differently from its source path, while preserving exact-path matching and package manifest validation, by @Evangelink in [#11609](https://github.com/microsoft/testfx/pull/11609)
* Reject negative, truncated, undersized and malformed nested `dotnet test` IPC payloads without consuming later fields or allocating from invalid collection counts, by @Evangelink in [#11649](https://github.com/microsoft/testfx/pull/11649)
* Stop publishing additional test results after cancellation and preserve both the original framework exception and any canonical execution-scope cleanup failure, by @Evangelink in [#11666](https://github.com/microsoft/testfx/pull/11666)

## <a name="2.4.1" />[2.4.1] - 2026-09-15

See full log [of v4.4.0...v4.4.1](https://github.com/microsoft/testfx/compare/v4.4.0...v4.4.1)

### Fixed

* Prevent the Application Insights telemetry consumer from being starved by the thread pool on .NET Framework, by @Evangelink in [#10988](https://github.com/microsoft/testfx/pull/10988)
* Preserve and safely regenerate response-file arguments when the Retry extension relaunches a test application, including nested response-file diagnostics and command-line redaction, by @Evangelink in [#10963](https://github.com/microsoft/testfx/pull/10963) and [#10997](https://github.com/microsoft/testfx/pull/10997)
* Honor passive terminal-reporter defaults in directly launched test hosts while preserving explicit command-line overrides, by @Evangelink in [#11010](https://github.com/microsoft/testfx/pull/11010)
* Report actionable Azure DevOps authentication diagnostics for redirects, unauthorized responses and browser transports instead of surfacing misleading JSON failures, by @Evangelink in [#10999](https://github.com/microsoft/testfx/pull/10999)
* Preserve the distinction between an undeclared, explicitly stateless and stateful server-mode client capability while retaining compatibility with clients that predate the capability, by @Evangelink in [#11037](https://github.com/microsoft/testfx/pull/11037)
* Preserve graceful cancellation through the test-host controller and force termination only after the bounded cleanup period expires, by @Evangelink in [#11054](https://github.com/microsoft/testfx/pull/11054)
* Avoid a timing-sensitive self-wait when disposing an in-process server-mode client from a notification handler, by @Evangelink in [#11074](https://github.com/microsoft/testfx/pull/11074)
* Avoid connection-reset failures when disposing a named-pipe server with a client connected but no request in flight, by @Evangelink in [#11113](https://github.com/microsoft/testfx/pull/11113)
* Mark terminal Azure DevOps live-published test results as completed so finished runs report accurate passed, failed and incomplete counts, by @Evangelink in [#11142](https://github.com/microsoft/testfx/pull/11142)
* Handle test-host controller pipe timeouts and early child-process exits as normal platform failures with actionable diagnostics instead of crashing the parent process, by @Evangelink in [#11152](https://github.com/microsoft/testfx/pull/11152)
* Preserve nested and aggregate exception details in server-mode test results so IDE clients receive the same failure context as terminal and `dotnet test` output, by @Evangelink in [#11221](https://github.com/microsoft/testfx/pull/11221)
* Stop `Microsoft.Testing.Platform.ServerMode.Client.Sources` from overriding the target-framework C# language default in consuming projects, by @Evangelink in [#11258](https://github.com/microsoft/testfx/pull/11258)

## <a name="2.4.0" />[2.4.0] - 2026-09-02

See full log [of v4.3.3...v4.4.0](https://github.com/microsoft/testfx/compare/v4.3.3...main)

### Added

* Add managed-identity authentication to `Microsoft.Testing.Extensions.AzureFoundry`, while keeping `Azure.Identity` optional for consumers that provide their own `TokenCredential`, by @Evangelink in [#9707](https://github.com/microsoft/testfx/pull/9707) and [#9779](https://github.com/microsoft/testfx/pull/9779)
* Add the client-declared `IsStateful` capability to the Microsoft.Testing.Platform server-mode protocol, allowing editor and IDE clients to declare that they retain test-node state for the whole session, by @Evangelink in [#9789](https://github.com/microsoft/testfx/pull/9789)
* Add the public injectable `IArtifactNamingService` for extensions that need platform-consistent artifact names by @Evangelink in [#9783](https://github.com/microsoft/testfx/pull/9783)
* Allow overriding the Unix directory used for IPC named pipes, enabling test execution in sandboxes where the default temporary directory is unavailable, by @Evangelink in [#9846](https://github.com/microsoft/testfx/pull/9846)
* Add `--show-slowest-tests <count>` to the core terminal reporter to list the requested number of slowest completed tests at the end of a run by @Evangelink in [#9894](https://github.com/microsoft/testfx/pull/9894)
* Add code-coverage messages, coverage-threshold checks and an end-of-run coverage summary to the platform's coverage consumer model by @james-newell-forge in [#9896](https://github.com/microsoft/testfx/pull/9896)
* Add artifact post-processing for `dotnet test`, including automatic TRX, JUnit, CTRF and HTML merge processors and their merge engines, artifact-kind metadata, provenance for every merged input and an opt-in contract for processors that can accept an incomplete set of complete artifacts from a policy-truncated run. The built-in report processors do not opt in, and partially written or malformed artifacts remain invalid inputs, by @Evangelink in [#9805](https://github.com/microsoft/testfx/pull/9805), [#10086](https://github.com/microsoft/testfx/pull/10086), [#10445](https://github.com/microsoft/testfx/pull/10445), [#10463](https://github.com/microsoft/testfx/pull/10463), [#10506](https://github.com/microsoft/testfx/pull/10506), [#10507](https://github.com/microsoft/testfx/pull/10507) and [#10529](https://github.com/microsoft/testfx/pull/10529)
* Add packaged-app identity detection, MSIX registration, AUMID activation, AppContainer argument delivery and controller-pipe authorization to `Microsoft.Testing.Extensions.PackagedApp`, and support unpackaged WinUI test applications under Microsoft.Testing.Platform, by @Evangelink in [#9914](https://github.com/microsoft/testfx/pull/9914), [#9970](https://github.com/microsoft/testfx/pull/9970), [#10330](https://github.com/microsoft/testfx/pull/10330), [#10489](https://github.com/microsoft/testfx/pull/10489) and [#10491](https://github.com/microsoft/testfx/pull/10491)
* Enable Microsoft.Testing.Platform test execution on `browser-wasm` and `wasi-wasm`, using HTTP transport for the browser `dotnet test` protocol and cooperative active/slow-test reporting on the single-threaded browser runtime, by @Evangelink in [#9781](https://github.com/microsoft/testfx/pull/9781), [#9857](https://github.com/microsoft/testfx/pull/9857), [#10129](https://github.com/microsoft/testfx/pull/10129), [#10143](https://github.com/microsoft/testfx/pull/10143) and [#10128](https://github.com/microsoft/testfx/pull/10128)
* Add composable test-execution filter providers, so framework and extension filters can participate in one ordered filtering pipeline, by @Evangelink in [#10235](https://github.com/microsoft/testfx/pull/10235)
* Add `--report-azdo-groups <on|off>` and `--report-azdo-annotations <on|off>` toggles to Azure DevOps report extension by @Evangelink in [#9542](https://github.com/microsoft/testfx/pull/9542)
* Re-print errored assemblies in dotnet test end-of-run recap by @Evangelink in [#9545](https://github.com/microsoft/testfx/pull/9545)
* Add server-initiated session cancellation to the dotnet test IPC protocol by @Evangelink in [#9549](https://github.com/microsoft/testfx/pull/9549)
* Add `RetryAttemptProperty`, a `TestNode` property that lets a test framework report several in-process attempts of the same test under one test node uid (`AttemptNumber` plus `IsSuperseded`). The terminal reporter annotates the attempts (`failed (try 1) MyTest`) and counts the test once, the process exit code and the TRX / JUnit / Azure DevOps reports ignore superseded attempts, and the CTRF report collapses them into `retries` / `retryAttempts[]` / `flaky` in [#10292](https://github.com/microsoft/testfx/issues/10292)
* Add `AssertionFailureProperty` and forward structured expected/actual values over the `dotnet test` protocol, allowing IDEs and reporters to consume assertion details without parsing the failure message, by @Evangelink in [#9826](https://github.com/microsoft/testfx/pull/9826) and [#10353](https://github.com/microsoft/testfx/pull/10353)
* Report the Azure DevOps test run URL when `--publish-azdo-test-results` creates the run, so results can be followed while the tests are still running, and clarify that the build's Tests tab only lists the run once it completes in [#10191](https://github.com/microsoft/testfx/issues/10191)
* Allow setting environment variables on the test process launched by the `InvokeTestingPlatform` MSBuild target (`/t:Test`) through the `TestingPlatformEnvironmentVariable` item: `<TestingPlatformEnvironmentVariable Include="DOTNET_ROOT" Value="$(DotNetRoot)" />`. The value is carried by item metadata, which is not subject to MSBuild's `;` splitting, so values containing a `;` reach the test process as authored. The variables are applied on top of the environment inherited from MSBuild, so declaring none keeps the previous behavior in [#10342](https://github.com/microsoft/testfx/issues/10342)
* Pin `Microsoft.Testing.Extensions.GitHubActionsReport` annotations to the test's declared source location (`TestFileLocationProperty`) when the failure's stack trace yields no frame inside the workspace, and use it to place skipped-test `::warning` annotations on the pull request diff gutter instead of emitting them title-only. The property is populated by the MSTest adapter and by the VSTest bridge, so xUnit, NUnit and other bridged frameworks are covered too in [#9003](https://github.com/microsoft/testfx/issues/9003)
* Add opt-in dynamically resolved extensions through JSON manifests. `--enable-dynamic-extensions` allows test applications to discover and load extension assemblies that are not statically referenced, by @Evangelink in [#10406](https://github.com/microsoft/testfx/pull/10406)
* Add the source-only `Microsoft.Testing.Platform.ServerMode.Client.Sources` package, providing a canonical dependency-free, Native AOT-compatible client for the platform's server-mode JSON-RPC protocol, by @nohwnd in [#10085](https://github.com/microsoft/testfx/pull/10085)
* Aggregate GitHub Actions and Azure DevOps Markdown summaries across all modules in a `dotnet test` invocation while retaining deterministic per-assembly details and authoritative run totals, duration and exit verdict, by @Evangelink in [#10530](https://github.com/microsoft/testfx/pull/10530)
* Add provider-neutral code-coverage counts, percentages, threshold results and partial-coverage indicators to aggregated GitHub Actions and Azure DevOps summaries, by @Evangelink in [#10693](https://github.com/microsoft/testfx/pull/10693)
* Add bounded, collapsible failure details to GitHub Actions step summaries, add `on-failure` support to `--report-gh-step-summary`, and add `--report-gh-step-summary-sections` for selecting `test-results`, `slow-tests`, `coverage` or `all`, by @azat-msft in [#10633](https://github.com/microsoft/testfx/pull/10633) and @Evangelink in [#10695](https://github.com/microsoft/testfx/pull/10695) and [#10697](https://github.com/microsoft/testfx/pull/10697)
* Add bounded GitHub Actions test-history snapshots through `--report-gh-history`, including historical failure context, retry-aware results, and workflow-managed artifact persistence in [#10770](https://github.com/microsoft/testfx/issues/10770)
* Add `IConfigurationRoot`, `IConfigurationSection` and `IHierarchicalConfigurationProvider` so extensions can consume merged nested configuration without reparsing source-specific JSON, by @Evangelink in [#10699](https://github.com/microsoft/testfx/pull/10699)
* Add `--show-test-results <outcomes>` to filter which passed, failed, skipped, error and timeout result blocks the terminal reporter displays without changing progress or summary counts, by @Evangelink in [#10737](https://github.com/microsoft/testfx/pull/10737)
* Add an opt-in prototype for deadline-aware cancellation so CI can request a graceful test-framework stop before a hard job deadline, leaving time for reports to finalize and for HangDump to capture a wedged test host, by @nohwnd and @Evangelink in [#10018](https://github.com/microsoft/testfx/pull/10018)
* Suggest uniquely matching command-line options for likely typos and identify the extension package that provides a known but unregistered option, by @Evangelink in [#10798](https://github.com/microsoft/testfx/pull/10798)
* Preserve MSTest `[WorkItem]` and `[GitHubWorkItem]` metadata as schema-compatible work-item definitions in MTP-generated TRX reports, by @Evangelink in [#10861](https://github.com/microsoft/testfx/pull/10861)
* Add `MtpServerClient.LaunchInProcessAsync` to `Microsoft.Testing.Platform.ServerMode.Client.Sources`, so embedded hosts such as MAUI or Android/iOS test apps can drive a Microsoft.Testing.Platform application hosted in their own process without `Process.Start`. The client still owns the loopback listener, the server-mode arguments, the connect race, the transport setup and a bounded shutdown (`MtpServerClientOptions.ServerShutdownTimeout`); the caller only supplies how to build and run the test application. `IMtpServerClient` also gains `ShutdownAsync()` for a non-blocking teardown and `ServerExitCode` for the value the application returned. The path is loopback TCP, so it fails fast with `PlatformNotSupportedException` on browser/WASM in [#10890](https://github.com/microsoft/testfx/issues/10890)

### Changed

* Give platform extension packages a `[current major, next major)` dependency range on `Microsoft.Testing.Platform`, preventing NuGet from combining an extension with an unsupported future platform major by @Evangelink in [#9730](https://github.com/microsoft/testfx/pull/9730)
* Stabilize built-in extension UIDs and their naming rules so extension identity remains consistent across releases and hosts by @Evangelink in [#9773](https://github.com/microsoft/testfx/pull/9773)
* Make the CTRF report writer's existing-file behavior match TRX, HTML and JUnit report writers by @Evangelink in [#9782](https://github.com/microsoft/testfx/pull/9782)
* Distinguish individual parameterized-test instances in Azure DevOps and GitHub Actions slow-test output by @Evangelink in [#9940](https://github.com/microsoft/testfx/pull/9940)
* Include the final exit-code verdict and clearer per-assembly results in GitHub Actions job summaries by @Evangelink in [#9974](https://github.com/microsoft/testfx/pull/9974)
* Send `pipelineReference` (stage, phase and job, with their attempt numbers) and `startedDate` when `--publish-azdo-test-results` creates an Azure DevOps test run, so the run is attributed to the stage and job that produced it in multi-stage pipelines instead of only to the build, by @Evangelink in [#10331](https://github.com/microsoft/testfx/pull/10331)
* Expand OpenTelemetry support with testing semantic conventions, environment-driven configuration, resource detection and spans for MSTest tests and fixtures by @Evangelink in [#10358](https://github.com/microsoft/testfx/pull/10358)
* Publish Azure DevOps retry attempts as sub-results of one logical test result, so a test recovered by retry has the final outcome while retaining its attempt history, by @Evangelink in [#10431](https://github.com/microsoft/testfx/pull/10431)
* Preserve in-process retry attempt metadata over the `dotnet test` pipe, make retry-consolidated HTML reports retain a visible flaky-test history, and list recovered tests in GitHub Actions summaries. GitHub summary fragments remain composable with solution-wide artifact post-processing, while TRX intentionally keeps its existing final-attempt behavior, by @Evangelink in [#10761](https://github.com/microsoft/testfx/pull/10761)
* Promote the OpenTelemetry, PackagedApp and GitHub Actions report extensions from experimental alpha versioning to the Microsoft.Testing.Platform release line, while keeping the generic test-host launcher contract experimental, by @Evangelink in [#10476](https://github.com/microsoft/testfx/pull/10476)
* Default Azure DevOps per-assembly log groups to `off` because parallel assembly output can interleave anonymous groups; use `--report-azdo-groups on` to opt in, by @Evangelink in [#10474](https://github.com/microsoft/testfx/pull/10474)
* Suppress redundant in-progress server-mode updates when the same emitted batch contains a terminal update for that test UID, by @Evangelink in [#10483](https://github.com/microsoft/testfx/pull/10483)
* Defer Application Insights client initialization until the first telemetry payload, avoiding initialization and flush overhead for runs that emit no telemetry, by @Evangelink in [#10544](https://github.com/microsoft/testfx/pull/10544)
* Reduce allocations in VSTestBridge custom-property lookup and server-mode notification serialization without changing protocol shape or ordering, by @Evangelink in [#10586](https://github.com/microsoft/testfx/pull/10586) and [#10670](https://github.com/microsoft/testfx/pull/10670)
* Label Azure DevOps retry sub-results as `Attempt# <n> - <test>` and upload each retry attempt's artifacts to the sub-result that produced them, by @Evangelink in [#10704](https://github.com/microsoft/testfx/pull/10704) and [#10723](https://github.com/microsoft/testfx/pull/10723)
* Harden server-mode JSON-RPC lifecycle and error handling, add independent protocol-version negotiation, align the System.Text.Json and Jsonite serializers, and publish a versioned JSON Schema, by @Evangelink in [#10779](https://github.com/microsoft/testfx/pull/10779)
* Use controller-backed TRX recovery by default whenever the platform supports a test-host controller, while retaining the in-process compatibility path on browser, WASI, iOS and tvOS, by @Evangelink in [#10808](https://github.com/microsoft/testfx/pull/10808)
* Include concise descriptions for known non-success Microsoft.Testing.Platform exit codes in run and discovery summaries, by @Evangelink in [#10882](https://github.com/microsoft/testfx/pull/10882)

### Fixed

* Emit Azure DevOps logging commands at column zero from the in-process MSBuild node, so Azure Pipelines recognizes them. Multi-node `dotnet test -m` workers cannot forward these commands because their `Console.Out` output is discarded, by @Evangelink in [#9895](https://github.com/microsoft/testfx/pull/9895)
* Fix artifact merge output paths being corrupted by the file-system case-sensitivity probe by @Evangelink in [#10014](https://github.com/microsoft/testfx/pull/10014)
* Include exception messages, in addition to exception types and stack traces, in JUnit failure and error bodies by @Evangelink in [#10286](https://github.com/microsoft/testfx/pull/10286)
* Make the `InvokeTestingPlatform` MSBuild target set `DOTNET_ROOT_<ARCH>` from `DOTNET_HOST_PATH` when launching a compatible apphost, matching `dotnet test` runtime resolution. Set `TestingPlatformDisableAppHostDotnetRoot` to `true` to opt out; an explicit applicable `TestingPlatformEnvironmentVariable` remains authoritative in [#10408](https://github.com/microsoft/testfx/issues/10408)
* Fix `--report-trx` crashing with `PlatformNotSupportedException` on single-threaded WebAssembly runtimes (`browser-wasm` / `wasi-wasm`): the TRX streaming store now serializes records inline instead of starting a dedicated writer thread and draining a `BlockingCollection<T>` in [#2196](https://github.com/microsoft/testfx/issues/2196)
* Keep the Azure DevOps and GitHub Actions slow-test reporters dormant on single-threaded WebAssembly runtimes instead of attempting to start a background scan loop that cannot run there. `ITask.RunLongRunning` throws `PlatformNotSupportedException` on `browser-wasm` / `wasi-wasm`; the reporter caught and logged it to the diagnostic log, then stayed marked active with no scan loop, so the failure was invisible outside `--diagnostic` in [#2196](https://github.com/microsoft/testfx/issues/2196)
* Report test and session file artifacts through the simplified console output used by `browser-wasm` and `wasi-wasm`, including each artifact's display name and virtual file-system path, in [#10311](https://github.com/microsoft/testfx/issues/10311)
* Fix `Microsoft.Testing.Extensions.AzureDevOpsReport` crashing with `ObjectDisposedException` during teardown, after results were already published, when the platform disposes the live test-results publisher more than once in [#10191](https://github.com/microsoft/testfx/issues/10191)
* Report Azure DevOps live-publishing failures (missing configuration, test run creation, unpublished results, attachment uploads and run finalization) on the output device instead of only in the opt-in diagnostic log, so `--publish-azdo-test-results` no longer fails silently in [#10191](https://github.com/microsoft/testfx/issues/10191)
* Fix `Microsoft.Testing.Extensions.AzureDevOpsReport` throwing `PlatformNotSupportedException` on `browser-wasm` (and `wasi-wasm`): the shared `HttpClient` now only opts into `HttpClientHandler.AutomaticDecompression` where the handler supports it, since `fetch` and `wasi:http` already decode `gzip`/`deflate` responses themselves in [#10313](https://github.com/microsoft/testfx/issues/10313)
* Fix `--report-azdo` faulting the test run with `Could not find solution root, .git not found in ... or any parent directory.` when annotating a failing test from an application that does not run inside a git checkout (a published app, a container, or `browser-wasm`, whose virtual filesystem has no `.git`); the reporter now degrades to a message-only annotation, matching the GitHub Actions reporter in [#10313](https://github.com/microsoft/testfx/issues/10313)
* Fix TRX attachments being silently dropped on .NET Framework when the destination path exceeds the Windows `MAX_PATH` limit. Both per-test `ResultFile` entries and session-level `CollectorDataEntries` attachments (crash dumps, hang dumps and other extension artifacts) could disappear from the report while the run still reported success in [#10312](https://github.com/microsoft/testfx/issues/10312)
* Report attachments that could not be copied into the TRX results directory on the output device instead of only in the `RunInfos` section of the generated TRX in [#10312](https://github.com/microsoft/testfx/issues/10312)
* Fix `--publish-azdo-test-results` creating and completing one Azure DevOps test run per `--retry-failed-tests` attempt instead of one run for the build. The run's lifetime now belongs to the retry orchestrator process, which outlives every attempt: it creates the run once, hands its id to the attempts through the inherited `TESTINGPLATFORM_AZUREDEVOPS_TESTRUNID` variable, and completes it once. Orchestrator processes take part in the existing per-build coordination too, so several test projects sharing a results directory still publish into a single run in [#10360](https://github.com/microsoft/testfx/issues/10360)
* Keep an Azure DevOps test run open while a peer test project that is still running has yet to publish into it. The owner previously gave up after a fixed 30 second grace period, so in a multi-project build a project that finished early could complete the run and make every result the remaining projects sent afterwards be rejected. Participants whose process is provably alive are now waited for, bounded by a hard cap so a leaked process cannot stall a build in [#10360](https://github.com/microsoft/testfx/issues/10360)
* Release what an `ITestHostOrchestratorApplicationLifetime` acquired in `BeforeRunAsync` when the orchestration is canceled or fails. `AfterRunAsync` was only invoked when the orchestrator completed normally, so an Azure DevOps test run created before a cancellation — or before `--retry-failed-tests` rejected server mode or hot reload — was left `InProgress` and never appeared in the build's Tests tab in [#10360](https://github.com/microsoft/testfx/issues/10360)
* Surface the underlying error when the diagnostic log file cannot be created instead of reporting only the follow-on logger failure by @Evangelink in [#10374](https://github.com/microsoft/testfx/pull/10374)
* Reject GitHub Actions report sub-options unless `--report-gh` is also specified, instead of accepting options that can never take effect, by @Evangelink in [#10500](https://github.com/microsoft/testfx/pull/10500)
* Consolidate JUnit and CTRF results across `--retry-failed-tests` attempts so top-level reports retain tests that passed before the final narrowed attempt and represent each logical test's final outcome, by @Evangelink in [#10542](https://github.com/microsoft/testfx/pull/10542)
* Fix a TRX process-lifetime handshake race that could fail fast, zero-selection runs when TRX and crash-dump reporting were enabled under thread-pool contention, by @Evangelink in [#10682](https://github.com/microsoft/testfx/pull/10682)
* Publish Azure DevOps live test results with their canonical fully qualified test name and TRX-compatible assembly storage identity instead of an opaque test-node UID, restoring history matching with `PublishTestResults@2`, by @Evangelink in [#10706](https://github.com/microsoft/testfx/pull/10706)
* Preserve every untagged duplicate-UID CTRF result, collapse only unambiguous retry sequences, and serialize per-test and retry-attempt file artifacts as CTRF attachments, by @Evangelink in [#10769](https://github.com/microsoft/testfx/pull/10769)
* Preserve report inputs and let the run continue when TRX or CTRF artifact post-processing cannot create its merged output directory, by @Evangelink in [#10734](https://github.com/microsoft/testfx/pull/10734)
* Fall back to `dotnet <assembly>` when a Unix server-mode apphost exists but is not executable, instead of failing the launch with `Permission denied`, by @nohwnd in [#10641](https://github.com/microsoft/testfx/pull/10641)
* Let controller-side extensions complete bounded cleanup after a test timeout, preserving non-success exit semantics and recovering completed TRX data from an aborted child process, by @Evangelink in [#10797](https://github.com/microsoft/testfx/pull/10797)
* Publish each Azure DevOps retry sub-result exactly once and retain stable attachment targets across retry processes, by @Evangelink in [#10795](https://github.com/microsoft/testfx/pull/10795)
* Publish superseded in-process MSTest retry attempts to Azure DevOps as ordered rerun sub-results with their durations and attachments, by @Evangelink in [#10845](https://github.com/microsoft/testfx/pull/10845)
* Authorize TRX, HangDump and Retry extension pipes for sandboxed test-host identities supplied by a custom launcher, by @Evangelink in [#10842](https://github.com/microsoft/testfx/pull/10842)
* Recover partial HTML, JUnit and CTRF reports after an abnormal test-host termination on platforms with a test-host controller, by @Evangelink in [#10894](https://github.com/microsoft/testfx/pull/10894)
* Use wall-clock elapsed time instead of the sum of individual test durations for HTML report summaries, so parallel test runs report an accurate duration, by @Evangelink in [#10944](https://github.com/microsoft/testfx/pull/10944)

## <a name="2.3.3" />[2.3.3] - 2026-07-28

See full log [of v4.3.2...v4.3.3](https://github.com/microsoft/testfx/compare/v4.3.2...v4.3.3)

### Changed

* Produce portable PDBs for official builds so symbols can be published to symbol servers by @Evangelink in [#10006](https://github.com/microsoft/testfx/pull/10006)

### Fixed

* Restore compatibility with the deprecated MSTest.Engine used by source-generated test projects by @Evangelink in [#9938](https://github.com/microsoft/testfx/pull/9938)
* Regenerate source-generated entry points and extension registrations after the Microsoft.Testing.Platform.MSBuild task assembly is updated by @Evangelink in [#10082](https://github.com/microsoft/testfx/pull/10082)
* Fix VSTestBridge throwing `IndexOutOfRangeException` when a UID after the first starts with a filter operator by @azat-msft in [#9771](https://github.com/microsoft/testfx/pull/9771)
* Prevent diagnostic file-logger shutdown from crashing an otherwise successful test run under thread-pool starvation by @Evangelink in [#9802](https://github.com/microsoft/testfx/pull/9802)
* Fix VSTestBridge interpreting a GUID-shaped fully-qualified test name as a test ID by @Evangelink in [#9794](https://github.com/microsoft/testfx/pull/9794)
* Support comments in `testconfig.json` on .NET Framework by @Evangelink in [#10144](https://github.com/microsoft/testfx/pull/10144)
* Fix `Microsoft.Testing.Extensions.AzureDevOpsReport` crashing during teardown from duplicate data-consumer disposal after a successful test run by @Evangelink in [#10195](https://github.com/microsoft/testfx/pull/10195)

## <a name="2.3.2" />[2.3.2] - 2026-07-13

Servicing release to keep Microsoft.Testing.Platform aligned with the MSTest 4.3.2 release. No functional platform changes beyond the localization updates below.

### Changed

* Update localized resources for the Azure DevOps, GitHub Actions and Retry extensions and terminal output by @Evangelink in [#9847](https://github.com/microsoft/testfx/pull/9847)

### Fixed

* Fix localization placeholder in the GitHub Actions report resources by @Evangelink in [#9891](https://github.com/microsoft/testfx/pull/9891)

## <a name="2.3.1" />[2.3.1] - 2026-07-08

### Fixed

* Fix forward-compat crash (`MissingMethodException`) loading old 2.x extensions (Telemetry, TrxReport, VSTestBridge) on .NET Framework by @Evangelink in [#9739](https://github.com/microsoft/testfx/pull/9739)

## <a name="2.3.0" />[2.3.0] - 2026-07-07

See full log [of v4.2.3...v4.3.0](https://github.com/microsoft/testfx/compare/v4.2.3...v4.3.0)

### Added

* Add --crash-report option to the CrashDump extension by @Copilot in [#8191](https://github.com/microsoft/testfx/pull/8191)
* Support placeholders in --report-trx-filename by @Evangelink in [#8223](https://github.com/microsoft/testfx/pull/8223)
* Stream TRX test results to disk and recover partial TRX on test host crash by @Evangelink in [#8263](https://github.com/microsoft/testfx/pull/8263)
* Add --list-tests json for machine-readable test discovery output by @Evangelink in [#8280](https://github.com/microsoft/testfx/pull/8280)
* Add Microsoft.Testing.Extensions.HtmlReport extension by @Evangelink in [#8283](https://github.com/microsoft/testfx/pull/8283)
* Add live Azure DevOps test result publishing by @Evangelink in [#8297](https://github.com/microsoft/testfx/pull/8297)
* Add Microsoft.Testing.Extensions.Logging bridge to Microsoft.Extensions.Logging by @Evangelink in [#8344](https://github.com/microsoft/testfx/pull/8344)
* Add new diagnostic env var names matching renamed CLI options by @Evangelink in [#8388](https://github.com/microsoft/testfx/pull/8388)
* Support environmentVariables section in testconfig.json by @Evangelink in [#8391](https://github.com/microsoft/testfx/pull/8391)
* Allow paths in --report-trx-filename by @Evangelink in [#8406](https://github.com/microsoft/testfx/pull/8406)
* Add --ansi &lt;auto|on|off&gt; CLI option for explicit ANSI control by @Evangelink in [#8493](https://github.com/microsoft/testfx/pull/8493)
* Add --crash-sequence option to MTP CrashDump extension by @Evangelink in [#8526](https://github.com/microsoft/testfx/pull/8526)
* Add two-stage Ctrl+C cancellation UX by @Evangelink in [#8581](https://github.com/microsoft/testfx/pull/8581)
* Add TestInProgressMessages IPC for dotnet test active-test rendering by @Evangelink in [#8652](https://github.com/microsoft/testfx/pull/8652)
* Read CLI options from testconfig.json via IConfiguration by @Evangelink in [#8664](https://github.com/microsoft/testfx/pull/8664)
* Add --crash-report-if-supported and --hangdump-type-if-supported options by @Evangelink in [#8666](https://github.com/microsoft/testfx/pull/8666)
* Suppress banner and default stdout/stderr to `failed` in LLM environments by @Evangelink in [#8771](https://github.com/microsoft/testfx/pull/8771)
* Add AzDO summary, progress and stack-frame filter options (#5951 item 4) by @Evangelink in [#8778](https://github.com/microsoft/testfx/pull/8778)
* Add Azure DevOps result-level attachments and run-level coverage upload by @Evangelink in [#8782](https://github.com/microsoft/testfx/pull/8782)
* Add Microsoft.Testing.Extensions.JUnitReport extension by @Evangelink in [#8850](https://github.com/microsoft/testfx/pull/8850)
* Add Microsoft.Testing.Extensions.CtrfReport extension (CTRF reporter) by @Evangelink in [#8903](https://github.com/microsoft/testfx/pull/8903)
* Add --progress {auto|on|off} and deprecate --no-progress in MTP terminal reporter by @Evangelink in [#9145](https://github.com/microsoft/testfx/pull/9145)
* Add silence-driven progress heartbeat for SimpleAnsi/NoAnsi output modes by @Evangelink in [#9147](https://github.com/microsoft/testfx/pull/9147)
* Add Azure DevOps per-assembly log groups by @Evangelink in [#9177](https://github.com/microsoft/testfx/pull/9177)
* Add Azure DevOps history-driven slow-test threshold enricher by @Evangelink in [#9182](https://github.com/microsoft/testfx/pull/9182)
* Handshake from the test host orchestrator in the dotnet test pipe protocol, advertising the orchestration feature (e.g. retry) by @Copilot in [#9215](https://github.com/microsoft/testfx/pull/9215)
* Add --zero-tests-policy &lt;allow-skipped|strict&gt; and make 'allow-skipped' the default so an all-skipped run no longer fails with exit code 8 (use 'strict' for the previous behavior) by @Evangelink in [#9415](https://github.com/microsoft/testfx/pull/9415)
* Add testconfig.json JSON schema for SchemaStore publication and IDE validation by @Evangelink in [#9405](https://github.com/microsoft/testfx/pull/9405)
* Add experimental `IBlockingDataConsumer` marker interface for synchronous inline data consumption by @Evangelink in [#9426](https://github.com/microsoft/testfx/pull/9426)
* Add experimental `Microsoft.Testing.Extensions.VideoRecorder` extension for screen recording during test runs (requires ffmpeg; `--capture-video` opt-in) by @Evangelink in [#9377](https://github.com/microsoft/testfx/pull/9377)
* Add experimental `ITestHostLauncher` extension point and `Microsoft.Testing.Extensions.PackagedApp` reference extension for packaged app test host deployment by @Evangelink in [#9454](https://github.com/microsoft/testfx/pull/9454)
* Forward Azure DevOps logging commands over the dotnet test pipe for multi-assembly test runs by @Evangelink in [#9463](https://github.com/microsoft/testfx/pull/9463)
* Add `PropertyBag.FirstOrDefault<TProperty>()` for efficient single-property lookup without per-call array allocation by @Evangelink in [#9488](https://github.com/microsoft/testfx/pull/9488)
* Add experimental `Microsoft.Testing.Extensions.GitHubActionsReport` extension emitting GitHub Actions workflow commands (per-assembly log groups, failure annotations, job summary, slow-test notices) by @azat-msft in [#9541](https://github.com/microsoft/testfx/pull/9541)
* Emit `::warning` annotations for skipped tests in `Microsoft.Testing.Extensions.GitHubActionsReport` by @Evangelink in [#9641](https://github.com/microsoft/testfx/pull/9641)
* Let an explicit `--minimum-expected-tests N` govern the zero-tests verdict, so a run of fewer than N tests reports the minimum-expected violation (exit code 9) instead of "zero tests ran" (exit code 8) even when no tests ran. This lets a `dotnet test --test-modules` orchestrator tell a stricter local-minimum violation apart from an empty module (#7457) by @Copilot in [#9709](https://github.com/microsoft/testfx/pull/9709)

### Fixed

* Clarify TreeNodeFilter OR-pattern diagnostics for unsupported parenthesized full-path expressions by @Evangelink in [#7415](https://github.com/microsoft/testfx/pull/7415)
* Fix TRX result attachment layout to include per-test relative results directory by @Copilot in [#8188](https://github.com/microsoft/testfx/pull/8188)
* Prevent telemetry host termination on boolean MSTest setting payloads by @Copilot in [#8189](https://github.com/microsoft/testfx/pull/8189)
* Avoid duplicate async cleanup for test host lifecycle callbacks by @Copilot in [#8254](https://github.com/microsoft/testfx/pull/8254)
* Include full command line in MTP validation errors by @Copilot in [#8255](https://github.com/microsoft/testfx/pull/8255)
* Stop forcing verbose createdump diagnostics in CrashDump extension by @Evangelink in [#8350](https://github.com/microsoft/testfx/pull/8350)
* Fix HangDump GetParentPidLinux mis-parsing /proc/&lt;pid&gt;/stat when comm contains spaces by @Evangelink in [#8381](https://github.com/microsoft/testfx/pull/8381)
* Fix RetryOrchestrator leaking CancellationTokenSource and Process.Exited handler per attempt by @Evangelink in [#8382](https://github.com/microsoft/testfx/pull/8382)
* Report unclosed quotes in response files by @Copilot in [#8448](https://github.com/microsoft/testfx/pull/8448)
* Reject negative minimum expected test counts by @Copilot in [#8450](https://github.com/microsoft/testfx/pull/8450)
* Preserve supplementary Unicode in TRX reports by @Copilot in [#8451](https://github.com/microsoft/testfx/pull/8451)
* Validate retry option numeric ranges by @Copilot in [#8494](https://github.com/microsoft/testfx/pull/8494)
* Reject negative timeout values during command-line validation by @Copilot in [#8496](https://github.com/microsoft/testfx/pull/8496)
* Validate client port range during command-line parsing by @Copilot in [#8497](https://github.com/microsoft/testfx/pull/8497)
* Fail on conflicting TestingPlatformBuilderHook IDs by @Copilot in [#8508](https://github.com/microsoft/testfx/pull/8508)
* Fix HangDump artifact paths for Windows directories with spaces by @Copilot in [#8513](https://github.com/microsoft/testfx/pull/8513)
* Fix AzureDevOpsReport suppressing failures without reporting stack frame by @Copilot in [#8525](https://github.com/microsoft/testfx/pull/8525)
* Fix InvalidOperationException in BuildServerTestHostAsync when telemetry is enabled by @Evangelink in [#8553](https://github.com/microsoft/testfx/pull/8553)
* Add \[UnsupportedOSPlatform("wasi")] to HangDump / Console / Process surface by @Evangelink in [#8564](https://github.com/microsoft/testfx/pull/8564)
* Use args passed to CreateBuilderAsync in GetCurrentExecutableInfo by @Evangelink in [#8570](https://github.com/microsoft/testfx/pull/8570)
* Improve diagnostic logging across MTP crash and IPC paths by @Evangelink in [#8584](https://github.com/microsoft/testfx/pull/8584)
* IPC: handle disconnects and protocol corruption gracefully by @Evangelink in [#8602](https://github.com/microsoft/testfx/pull/8602)
* Reject invalid runId in JSON-RPC requests with InvalidParams error by @Evangelink in [#8665](https://github.com/microsoft/testfx/pull/8665)
* Make AOT-incompatible code paths a no-op at runtime in MTP/Native AOT mode by @Evangelink in [#8688](https://github.com/microsoft/testfx/pull/8688)
* Strip --minimum-expected-tests on retry attempts in RetryOrchestrator by @Evangelink in [#8719](https://github.com/microsoft/testfx/pull/8719)
* Honor NO_COLOR env var in TerminalOutputDevice by @Evangelink in [#8831](https://github.com/microsoft/testfx/pull/8831)
* Auto-promote scalar JSON values for arg-bearing CLI options (fixes #8830) by @Evangelink in [#8836](https://github.com/microsoft/testfx/pull/8836)
* Use deterministic `<asm>_<tfm>_<arch>` default for report and log file names by @Evangelink in [#8971](https://github.com/microsoft/testfx/pull/8971)
* Remove non-conforming top-level 'code' from JSON-RPC error envelope by @Evangelink in [#9050](https://github.com/microsoft/testfx/pull/9050)
* Flag bootstrap-only CLI options when set in testconfig.json by @Evangelink in [#9055](https://github.com/microsoft/testfx/pull/9055)
* Fix report file-name collision between net8.0 and net8.0-windows builds by @Evangelink in [#9121](https://github.com/microsoft/testfx/pull/9121)
* Harden report TFM resolution for custom/non-OS platforms (browserwasm) by @Evangelink in [#9137](https://github.com/microsoft/testfx/pull/9137)
* Fix --list-tests json output under --server mode by streaming discovered tests to the SDK over the dotnet-test pipe by @Evangelink in [#9192](https://github.com/microsoft/testfx/pull/9192)
* Make AzureDevOps summary report file name unique per assembly by @Evangelink in [#9264](https://github.com/microsoft/testfx/pull/9264)
* Fix `--treenode-filter` + `--filter-uid` mutual exclusion: validated during command-line validation (proper `InvalidCommandLine` exit code) instead of a late `NotSupportedException`; documentation gaps for the `!` NOT operator and property-filter semantics addressed by @Evangelink in [#9458](https://github.com/microsoft/testfx/pull/9458)

### Artifacts

* Microsoft.Testing.Platform: [2.3.0](https://www.nuget.org/packages/Microsoft.Testing.Platform/2.3.0)
* Microsoft.Testing.Platform.MSBuild: [2.3.0](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/2.3.0)
* Microsoft.Testing.Extensions.AzureDevOpsReport: [2.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/2.3.0)
* Microsoft.Testing.Extensions.CrashDump: [2.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/2.3.0)
* Microsoft.Testing.Extensions.HangDump: [2.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/2.3.0)
* Microsoft.Testing.Extensions.HotReload: [2.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/2.3.0)
* Microsoft.Testing.Extensions.HtmlReport: [2.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HtmlReport/2.3.0)
* Microsoft.Testing.Extensions.Retry: [2.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/2.3.0)
* Microsoft.Testing.Extensions.Telemetry: [2.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/2.3.0)
* Microsoft.Testing.Extensions.TrxReport: [2.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/2.3.0)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [2.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/2.3.0)
* Microsoft.Testing.Extensions.VSTestBridge: [2.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/2.3.0)
* Microsoft.Testing.Extensions.CtrfReport: [1.0.0-alpha.26357.13](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CtrfReport/1.0.0-alpha.26357.13)
* Microsoft.Testing.Extensions.GitHubActionsReport: [1.0.0-alpha.26357.13](https://www.nuget.org/packages/Microsoft.Testing.Extensions.GitHubActionsReport/1.0.0-alpha.26357.13)
* Microsoft.Testing.Extensions.JUnitReport: [1.0.0-alpha.26357.13](https://www.nuget.org/packages/Microsoft.Testing.Extensions.JUnitReport/1.0.0-alpha.26357.13)
* Microsoft.Testing.Extensions.Logging: [1.0.0-alpha.26357.13](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Logging/1.0.0-alpha.26357.13)
* Microsoft.Testing.Extensions.PackagedApp: [1.0.0-alpha.26357.13](https://www.nuget.org/packages/Microsoft.Testing.Extensions.PackagedApp/1.0.0-alpha.26357.13)
* Microsoft.Testing.Extensions.VideoRecorder: [1.0.0-alpha.26357.13](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VideoRecorder/1.0.0-alpha.26357.13)

## <a name="2.2.3" />[2.2.3] - 2026-05-14

See full log [of v4.2.2...v4.2.3](https://github.com/microsoft/testfx/compare/v4.2.2...v4.2.3)

### Artifacts

* Microsoft.Testing.Platform: [2.2.3](https://www.nuget.org/packages/Microsoft.Testing.Platform/2.2.3)
* Microsoft.Testing.Platform.MSBuild: [2.2.3](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/2.2.3)
* Microsoft.Testing.Extensions.CrashDump: [2.2.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/2.2.3)
* Microsoft.Testing.Extensions.HangDump: [2.2.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/2.2.3)
* Microsoft.Testing.Extensions.HotReload: [2.2.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/2.2.3)
* Microsoft.Testing.Extensions.Retry: [2.2.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/2.2.3)
* Microsoft.Testing.Extensions.Telemetry: [2.2.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/2.2.3)
* Microsoft.Testing.Extensions.TrxReport: [2.2.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/2.2.3)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [2.2.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/2.2.3)

## <a name="2.2.2" />[2.2.2] - 2026-04-30

See full log [of v4.2.1...v4.2.2](https://github.com/microsoft/testfx/compare/v4.2.1...v4.2.2)

### Artifacts

* Microsoft.Testing.Platform: [2.2.2](https://www.nuget.org/packages/Microsoft.Testing.Platform/2.2.2)
* Microsoft.Testing.Platform.MSBuild: [2.2.2](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/2.2.2)
* Microsoft.Testing.Extensions.CrashDump: [2.2.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/2.2.2)
* Microsoft.Testing.Extensions.HangDump: [2.2.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/2.2.2)
* Microsoft.Testing.Extensions.HotReload: [2.2.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/2.2.2)
* Microsoft.Testing.Extensions.Retry: [2.2.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/2.2.2)
* Microsoft.Testing.Extensions.Telemetry: [2.2.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/2.2.2)
* Microsoft.Testing.Extensions.TrxReport: [2.2.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/2.2.2)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [2.2.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/2.2.2)

## <a name="2.2.1" />[2.2.1] - 2026-04-07

See full log [of v4.1.0...v4.2.1](https://github.com/microsoft/testfx/compare/v4.1.0...v4.2.1)

### Added

* Open up orchestrator experimentally by @Evangelink in [#7409](https://github.com/microsoft/testfx/pull/7409)
* Display TFM and test name in Azure DevOps report by @Evangelink in [#7412](https://github.com/microsoft/testfx/pull/7412)
* Print out-of-process artifacts by @Youssef1313 in [#7534](https://github.com/microsoft/testfx/pull/7534)
* Add `--show-stdout` and `--show-stderr` command-line options by @Youssef1313 in [#7637](https://github.com/microsoft/testfx/pull/7637)
* Stabilize StdOut/StdErr MTP properties by @Youssef1313 in [#7640](https://github.com/microsoft/testfx/pull/7640)
* Avoid ANSI and progress output when running in LLM environment by @Youssef1313 in [#7649](https://github.com/microsoft/testfx/pull/7649)

### Fixed

* Fix cursor positioning when Console.BufferWidth exceeds Console.WindowWidth by @Copilot in [#7305](https://github.com/microsoft/testfx/pull/7305)
* HangDump should trigger even after test session finish by @Youssef1313 in [#7392](https://github.com/microsoft/testfx/pull/7392)
* Make tracing environment variable case insensitive by @Evangelink in [#7407](https://github.com/microsoft/testfx/pull/7407)
* Ensure post-session display runs after cancellation by @Evangelink in [#7410](https://github.com/microsoft/testfx/pull/7410)
* Fix TestMethod/name value in generated TRX by @Youssef1313 in [#7491](https://github.com/microsoft/testfx/pull/7491)
* Fix ArgumentException in `TestApplicationResult.ConsumeAsync` by @Youssef1313 in [#7496](https://github.com/microsoft/testfx/pull/7496)
* Fix MTP TRX handling of result files by @Youssef1313 in [#7516](https://github.com/microsoft/testfx/pull/7516)
* Guard MTP test targets with `IsTestingPlatformApplication` to prevent interference with VSTest projects by @Copilot in [#7539](https://github.com/microsoft/testfx/pull/7539)
* Fix test definition names in TRX to correspond to test case display names by @Youssef1313 in [#7595](https://github.com/microsoft/testfx/pull/7595)
* Avoid IndexOutOfRangeException in command-line parsing by @Youssef1313 in [#7648](https://github.com/microsoft/testfx/pull/7648)
* Fix TRX fully qualified type name to use TestMethodIdentifierProperty by @Youssef1313 in [#7650](https://github.com/microsoft/testfx/pull/7650)

### Changed

* Use the actual process exit code instead of IPC TestHostProcessExitRequest by @Youssef1313 in [#7430](https://github.com/microsoft/testfx/pull/7430)
* Improve ordering of `ITestSessionLifetimeHandler.OnTestSessionFinishingAsync` by @Youssef1313 in [#7520](https://github.com/microsoft/testfx/pull/7520)
* Make MSBuild extension more strict by @Youssef1313 in [#7525](https://github.com/microsoft/testfx/pull/7525)

### Artifacts

* Microsoft.Testing.Platform: [2.2.1](https://www.nuget.org/packages/Microsoft.Testing.Platform/2.2.1)
* Microsoft.Testing.Platform.MSBuild: [2.2.1](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/2.2.1)
* Microsoft.Testing.Extensions.CrashDump: [2.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/2.2.1)
* Microsoft.Testing.Extensions.HangDump: [2.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/2.2.1)
* Microsoft.Testing.Extensions.HotReload: [2.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/2.2.1)
* Microsoft.Testing.Extensions.Retry: [2.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/2.2.1)
* Microsoft.Testing.Extensions.Telemetry: [2.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/2.2.1)
* Microsoft.Testing.Extensions.TrxReport: [2.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/2.2.1)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [2.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/2.2.1)
* Microsoft.Testing.Extensions.VSTestBridge: [2.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/2.2.1)
* Microsoft.Testing.Extensions.AzureDevOpsReport: [2.2.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/2.2.1)
* Microsoft.Testing.Platform.AI: [1.0.0-alpha.26202.7](https://www.nuget.org/packages/Microsoft.Testing.Platform.AI/1.0.0-alpha.26202.7)
* Microsoft.Testing.Extensions.AzureFoundry: [1.0.0-alpha.26202.7](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureFoundry/1.0.0-alpha.26202.7)
* Microsoft.Testing.Extensions.OpenTelemetry: [1.0.0-alpha.26202.7](https://www.nuget.org/packages/Microsoft.Testing.Extensions.OpenTelemetry/1.0.0-alpha.26202.7)

## <a name="2.1.0" />[2.1.0] - 2026-02-03

See full log [of v4.0.2...v4.1.0](https://github.com/microsoft/testfx/compare/v4.0.2...v4.1.0)

### Added

* Add AI support to the `Microsoft.Testing.Platform` by @MarcoRossignoli in [#6777](https://github.com/microsoft/testfx/pull/6777)
  * this is currently a prototype only.
* Avoid BlockingCollection in AsyncConsumerDataProcessor by @Youssef1313 in [#6887](https://github.com/microsoft/testfx/pull/6887)
* \[MTP] Add initial support for OTel by @Evangelink in [#6511](https://github.com/microsoft/testfx/pull/6511)
* Remove experimental attr from NopFilter by @mariam-abdulla in [#7169](https://github.com/microsoft/testfx/pull/7169)
* Obsolete AddTestSessionLifetimeHandle in favor of AddTestSessionLifetimeHandler by @Youssef1313 in [#7200](https://github.com/microsoft/testfx/pull/7200)
* Allow none for --hangdump-type by @Youssef1313 in [#7213](https://github.com/microsoft/testfx/pull/7213)

### Fixed

* VSTestBridge: Don't add TRX properties when TRX not enabled by @Youssef1313 in [#6872](https://github.com/microsoft/testfx/pull/6872)
* Obsolete CancelledTestNodeStateProperty by @Copilot in [#6828](https://github.com/microsoft/testfx/pull/6828)
* Fix hangdump not working under dotnet test with .NET 10 SDK by @Copilot in [#6968](https://github.com/microsoft/testfx/pull/6968)
* Remove incorrect DefaultHangTimeSpanTimeout in HangDumpActivityIndicator by @Youssef1313 in [#7006](https://github.com/microsoft/testfx/pull/7006)
* Fix hangdump on macOS by @Youssef1313 in [#7005](https://github.com/microsoft/testfx/pull/7005)
* Include test display name in AzDO error reports by @Copilot in [#7026](https://github.com/microsoft/testfx/pull/7026)
* Fix race in HangDumpProcessLifetimeHandler for pipe server field read/write by @Youssef1313 in [#7048](https://github.com/microsoft/testfx/pull/7048)
* Fix MTP command-line parsing by @Youssef1313 in [#7044](https://github.com/microsoft/testfx/pull/7044)
* Fix TRX not produced under `dotnet test` when using `--crashdump` and crash happens by @Copilot in [#7040](https://github.com/microsoft/testfx/pull/7040)
* Fix: runsettings environment variables ignored during test discovery by @Copilot in [#7078](https://github.com/microsoft/testfx/pull/7078)
* Fix Jsonite implementation to handle surrogates correctly by @Youssef1313 in [#7201](https://github.com/microsoft/testfx/pull/7201)
* Fix MTP Trx handling of the final outcome by @Youssef1313 in [#7234](https://github.com/microsoft/testfx/pull/7234)
* Avoid duplicating exception message when running with dotnet test by @Youssef1313 in [#7250](https://github.com/microsoft/testfx/pull/7250)
* Disable progress on non-capable terminals by @Youssef1313 in [#7248](https://github.com/microsoft/testfx/pull/7248)
* Report discovered telemetry events correctly for MTP by @Youssef1313 in [#7219](https://github.com/microsoft/testfx/pull/7219)

### Housekeeping

* Cleanup TestApplication by @Youssef1313 in [#6728](https://github.com/microsoft/testfx/pull/6728)
* Cleanup Dispose implementations by @Youssef1313 in [#6730](https://github.com/microsoft/testfx/pull/6730)
* Clarify --retry-failed-tests requires a numeric argument by @Copilot in [#6830](https://github.com/microsoft/testfx/pull/6830)
* Cleanup vstest.TestCase.StandardError/vstest.TestCase.StandardOutput by @Youssef1313 in [#6870](https://github.com/microsoft/testfx/pull/6870)

### Artifacts

* Microsoft.Testing.Platform: [2.1.0](https://www.nuget.org/packages/Microsoft.Testing.Platform/2.1.0)
* Microsoft.Testing.Platform.MSBuild: [2.1.0](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/2.1.0)
* Microsoft.Testing.Extensions.CrashDump: [2.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/2.1.0)
* Microsoft.Testing.Extensions.HangDump: [2.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/2.1.0)
* Microsoft.Testing.Extensions.HotReload: [2.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/2.1.0)
* Microsoft.Testing.Extensions.Retry: [2.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/2.1.0)
* Microsoft.Testing.Extensions.Telemetry: [2.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/2.1.0)
* Microsoft.Testing.Extensions.TrxReport: [2.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/2.1.0)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [2.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/2.1.0)
* Microsoft.Testing.Extensions.VSTestBridge: [2.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/2.1.0)
* Microsoft.Testing.Extensions.AzureDevOpsReport [2.1.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/2.1.0)
* Microsoft.Testing.Platform.AI: [1.0.0-alpha.26103.11](https://www.nuget.org/packages/Microsoft.Testing.Platform.AI/1.0.0-alpha.26103.11)
* Microsoft.Testing.Extensions.AzureFoundry: [1.0.0-alpha.26103.11](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureFoundry/1.0.0-alpha.26103.11)
* Microsoft.Testing.Extensions.OpenTelemetry: [1.0.0-alpha.26103.11](https://www.nuget.org/packages/Microsoft.Testing.Extensions.OpenTelemetry/1.0.0-alpha.26103.11)

## <a name="2.0.2" />[2.0.2] - 2025-11-11

See full log [of v4.0.1...v4.0.2](https://github.com/microsoft/testfx/compare/v4.0.1...v4.0.2)

* No change, released to keep version aligned with MSTest.

### Artifacts

* Microsoft.Testing.Platform: [2.0.2](https://www.nuget.org/packages/Microsoft.Testing.Platform/2.0.2)
* Microsoft.Testing.Platform.MSBuild: [2.0.2](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/2.0.2)
* Microsoft.Testing.Extensions.CrashDump: [2.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/2.0.2)
* Microsoft.Testing.Extensions.HangDump: [2.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/2.0.2)
* Microsoft.Testing.Extensions.HotReload: [2.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/2.0.2)
* Microsoft.Testing.Extensions.Retry: [2.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/2.0.2)
* Microsoft.Testing.Extensions.Telemetry: [2.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/2.0.2)
* Microsoft.Testing.Extensions.TrxReport: [2.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/2.0.2)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [2.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/2.0.2)
* Microsoft.Testing.Extensions.VSTestBridge: [2.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/2.0.2)
* Microsoft.Testing.Extensions.AzureDevOpsReport [2.0.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/2.0.2)

## <a name="2.0.1" />[2.0.1] - 2025-10-14

See full log [of v4.0.0...v4.0.1](https://github.com/microsoft/testfx/compare/v4.0.0...v4.0.1)

### Fixed

* Fix _MTPTestTarget condition by @Youssef1313 in [#6672](https://github.com/microsoft/testfx/pull/6672)

### Artifacts

* Microsoft.Testing.Platform: [2.0.1](https://www.nuget.org/packages/Microsoft.Testing.Platform/2.0.1)
* Microsoft.Testing.Platform.MSBuild: [2.0.1](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/2.0.1)
* Microsoft.Testing.Extensions.CrashDump: [2.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/2.0.1)
* Microsoft.Testing.Extensions.HangDump: [2.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/2.0.1)
* Microsoft.Testing.Extensions.HotReload: [2.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/2.0.1)
* Microsoft.Testing.Extensions.Retry: [2.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/2.0.1)
* Microsoft.Testing.Extensions.Telemetry: [2.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/2.0.1)
* Microsoft.Testing.Extensions.TrxReport: [2.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/2.0.1)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [2.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/2.0.1)
* Microsoft.Testing.Extensions.VSTestBridge: [2.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/2.0.1)
* Microsoft.Testing.Extensions.AzureDevOpsReport [2.0.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/2.0.1)

## <a name="2.0.0" />[2.0.0] - 2025-10-07

See full log [of v3.11.0...v4.0.0](https://github.com/microsoft/testfx/compare/v3.11.0...v4.0.0)

### Changed

* Breaking changes: see <https://github.com/microsoft/testfx/issues/5762> for information.

### Artifacts

* Microsoft.Testing.Platform: [2.0.0](https://www.nuget.org/packages/Microsoft.Testing.Platform/2.0.0)
* Microsoft.Testing.Platform.MSBuild: [2.0.0](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/2.0.0)
* Microsoft.Testing.Extensions.CrashDump: [2.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/2.0.0)
* Microsoft.Testing.Extensions.HangDump: [2.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/2.0.0)
* Microsoft.Testing.Extensions.HotReload: [2.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/2.0.0)
* Microsoft.Testing.Extensions.Retry: [2.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/2.0.0)
* Microsoft.Testing.Extensions.Telemetry: [2.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/2.0.0)
* Microsoft.Testing.Extensions.TrxReport: [2.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/2.0.0)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [2.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/2.0.0)
* Microsoft.Testing.Extensions.VSTestBridge: [2.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/2.0.0)
* Microsoft.Testing.Extensions.AzureDevOpsReport [2.0.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/2.0.0)

## <a name="1.9.1" />[1.9.1] - 2025-11-11

See full log [of v4.0.1...v4.0.2](https://github.com/microsoft/testfx/compare/v4.0.1...v4.0.2)

* No change, released to keep version aligned with MSTest.

### Artifacts

* Microsoft.Testing.Platform: [1.9.1](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.9.1)
* Microsoft.Testing.Platform.MSBuild: [1.9.1](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.9.1)
* Microsoft.Testing.Extensions.CrashDump: [1.9.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.9.1)
* Microsoft.Testing.Extensions.HangDump: [1.9.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.9.1)
* Microsoft.Testing.Extensions.HotReload: [1.9.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.9.1)
* Microsoft.Testing.Extensions.Retry: [1.9.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.9.1)
* Microsoft.Testing.Extensions.Telemetry: [1.9.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.9.1)
* Microsoft.Testing.Extensions.TrxReport: [1.9.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.9.1)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.9.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.9.1)
* Microsoft.Testing.Extensions.VSTestBridge: [1.9.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.9.1)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.9.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.9.1)

## <a name="1.9.0" />[1.9.0] - 2025-10-01

See full log [of v3.10.5...v3.11.0](https://github.com/microsoft/testfx/compare/v3.10.5...v3.11.0)

### Added

* Make azdo extension stable by @Evangelink in [#6252](https://github.com/microsoft/testfx/pull/6252)
* Cleanup TerminalTestReporter by @Evangelink in [#6281](https://github.com/microsoft/testfx/pull/6281)
* Add missing pipe protocol features by @Youssef1313 in [#6342](https://github.com/microsoft/testfx/pull/6342) and [#6564](https://github.com/microsoft/testfx/pull/6564)
* Add `--debug` option to MTP by @Evangelink in [#6499](https://github.com/microsoft/testfx/pull/6499) and [#6516](https://github.com/microsoft/testfx/pull/6516)
* Dump child process on hang by @nohwnd in [#6574](https://github.com/microsoft/testfx/pull/6574)
* \[MTP] Support Trx Description by @Youssef1313 in [#6464](https://github.com/microsoft/testfx/pull/6464)
* \[MTP] Warn when VSTest arguments are passed via dotnet test when they will be ignored by @Copilot in #5698 (backport to rel/3.11) by @youssef-backport-bot in [#6634](https://github.com/microsoft/testfx/pull/6634)

### Fixed

* Fix terminal reporter when architecture is null by @Evangelink in [#6284](https://github.com/microsoft/testfx/pull/6284)
* Fix escape character handling in test display names with multi-target framework optimization by @Copilot in [#6174](https://github.com/microsoft/testfx/pull/6174)
* Fix handshake serialization if properties dictionary is null or empty by @Youssef1313 in [#6532](https://github.com/microsoft/testfx/pull/6532)
* Implement discovery indicator fixes - show neutral progress colors and error for zero tests by @Copilot in [#6579](https://github.com/microsoft/testfx/pull/6579)
* Add localized resource strings for TerminalTestReporter summary output by @Copilot in [#6602](https://github.com/microsoft/testfx/pull/6602)
* Add DiagnosticSource 6.0.0 to MTP telemetry by @Youssef1313 in [#6638](https://github.com/microsoft/testfx/pull/6638)
* Avoid unnecessary `List<string>` allocations in ObjectModelConverters by @Youssef1313 in [#6396](https://github.com/microsoft/testfx/pull/6396)

### Housekeeping

* Remove unused JsonRpc protocol properties by @Youssef1313 in [#6395](https://github.com/microsoft/testfx/pull/6395)
* Rename ReadShort and WriteShort to ReadUShort and WriteUShort by @Youssef1313 in [#6530](https://github.com/microsoft/testfx/pull/6530)

### Artifacts

* Microsoft.Testing.Platform: [1.9.0](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.9.0)
* Microsoft.Testing.Platform.MSBuild: [1.9.0](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.9.0)
* Microsoft.Testing.Extensions.CrashDump: [1.9.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.9.0)
* Microsoft.Testing.Extensions.HangDump: [1.9.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.9.0)
* Microsoft.Testing.Extensions.HotReload: [1.9.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.9.0)
* Microsoft.Testing.Extensions.Retry: [1.9.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.9.0)
* Microsoft.Testing.Extensions.Telemetry: [1.9.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.9.0)
* Microsoft.Testing.Extensions.TrxReport: [1.9.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.9.0)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.9.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.9.0)
* Microsoft.Testing.Extensions.VSTestBridge: [1.9.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.9.0)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.9.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.9.0)

## <a name="1.8.5" />[1.8.5] - 2025-09-30

See full log [of v3.10.4...v3.10.5](https://github.com/microsoft/testfx/compare/v3.10.4...v3.10.5)

### Fixed

* Avoid long path issues for pipes by @Youssef1313 in [#6536](https://github.com/microsoft/testfx/pull/6536)
* Clean TestProgressState on TestExecutionCompleted to fix HotReload by @Youssef1313 in [#6505](https://github.com/microsoft/testfx/pull/6551)

### Artifacts

* Microsoft.Testing.Platform: [1.8.5](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.8.5)
* Microsoft.Testing.Platform.MSBuild: [1.8.5](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.8.5)
* Microsoft.Testing.Extensions.CrashDump: [1.8.5](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.8.5)
* Microsoft.Testing.Extensions.HangDump: [1.8.5](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.8.5)
* Microsoft.Testing.Extensions.HotReload: [1.8.5](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.8.5)
* Microsoft.Testing.Extensions.Retry: [1.8.5](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.8.5)
* Microsoft.Testing.Extensions.Telemetry: [1.8.5](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.8.5)
* Microsoft.Testing.Extensions.TrxReport: [1.8.5](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.8.5)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.8.5](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.8.5)
* Microsoft.Testing.Extensions.VSTestBridge: [1.8.5](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.8.5)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25480.6](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25480.6)

## <a name="1.8.4" />[1.8.4] - 2025-09-02

See full log [of v3.10.3...v3.10.4](https://github.com/microsoft/testfx/compare/v3.10.3...v3.10.4)

### Fixed

* Fix command-line arguments escaping when retry and test host controllers start child processes by @Youssef1313 in [#6462](https://github.com/microsoft/testfx/pull/6462)
* Don't keep MTP process alive if pipe disconnects by @Youssef1313 in [#6477](https://github.com/microsoft/testfx/pull/6477)

### Artifacts

* Microsoft.Testing.Platform: [1.8.4](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.8.4)
* Microsoft.Testing.Platform.MSBuild: [1.8.4](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.8.4)
* Microsoft.Testing.Extensions.CrashDump: [1.8.4](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.8.4)
* Microsoft.Testing.Extensions.HangDump: [1.8.4](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.8.4)
* Microsoft.Testing.Extensions.HotReload: [1.8.4](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.8.4)
* Microsoft.Testing.Extensions.Retry: [1.8.4](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.8.4)
* Microsoft.Testing.Extensions.Telemetry: [1.8.4](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.8.4)
* Microsoft.Testing.Extensions.TrxReport: [1.8.4](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.8.4)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.8.4](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.8.4)
* Microsoft.Testing.Extensions.VSTestBridge: [1.8.4](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.8.4)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25452.8](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25452.8)

## <a name="1.8.3" />[1.8.3] - 2025-08-26

See full log [of v3.10.2...v3.10.3](https://github.com/microsoft/testfx/compare/v3.10.2...v3.10.3)

### Fixed

* Unify reading runsettings by @Youssef1313 in [#6434](https://github.com/microsoft/testfx/pull/6434)

### Artifacts

* Microsoft.Testing.Platform: [1.8.3](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.8.3)
* Microsoft.Testing.Platform.MSBuild: [1.8.3](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.8.3)
* Microsoft.Testing.Extensions.CrashDump: [1.8.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.8.3)
* Microsoft.Testing.Extensions.HangDump: [1.8.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.8.3)
* Microsoft.Testing.Extensions.HotReload: [1.8.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.8.3)
* Microsoft.Testing.Extensions.Retry: [1.8.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.8.3)
* Microsoft.Testing.Extensions.Telemetry: [1.8.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.8.3)
* Microsoft.Testing.Extensions.TrxReport: [1.8.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.8.3)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.8.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.8.3)
* Microsoft.Testing.Extensions.VSTestBridge: [1.8.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.8.3)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25425.9](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25425.9)

## <a name="1.8.2" />[1.8.2] - 2025-08-12

See full log [of v3.10.1...v3.10.2](https://github.com/microsoft/testfx/compare/v3.10.1...v3.10.2)

* No change, released to keep version aligned with MSTest.

### Artifacts

* Microsoft.Testing.Platform: [1.8.2](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.8.2)
* Microsoft.Testing.Platform.MSBuild: [1.8.2](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.8.2)
* Microsoft.Testing.Extensions.CrashDump: [1.8.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.8.2)
* Microsoft.Testing.Extensions.HangDump: [1.8.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.8.2)
* Microsoft.Testing.Extensions.HotReload: [1.8.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.8.2)
* Microsoft.Testing.Extensions.Retry: [1.8.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.8.2)
* Microsoft.Testing.Extensions.Telemetry: [1.8.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.8.2)
* Microsoft.Testing.Extensions.TrxReport: [1.8.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.8.2)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.8.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.8.2)
* Microsoft.Testing.Extensions.VSTestBridge: [1.8.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.8.2)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25411.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25411.2)

## <a name="1.8.1" />[1.8.1] - 2025-08-05

See full log [of v3.10.0...v3.10.1](https://github.com/microsoft/testfx/compare/v3.10.0...v3.10.1)

* No change, released to keep version aligned with MSTest.

### Artifacts

* Microsoft.Testing.Platform: [1.8.1](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.8.1)
* Microsoft.Testing.Platform.MSBuild: [1.8.1](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.8.1)
* Microsoft.Testing.Extensions.CrashDump: [1.8.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.8.1)
* Microsoft.Testing.Extensions.HangDump: [1.8.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.8.1)
* Microsoft.Testing.Extensions.HotReload: [1.8.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.8.1)
* Microsoft.Testing.Extensions.Retry: [1.8.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.8.1)
* Microsoft.Testing.Extensions.Telemetry: [1.8.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.8.1)
* Microsoft.Testing.Extensions.TrxReport: [1.8.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.8.1)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.8.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.8.1)
* Microsoft.Testing.Extensions.VSTestBridge: [1.8.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.8.1)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25405.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25405.1)

## <a name="1.8.0" />[1.8.0] - 2025-07-29

See full log [of v3.9.3...v3.10.0](https://github.com/microsoft/testfx/compare/v3.9.3...v3.10.0)

### Added

* Enable filtering with `TestMetadataProperty` in the treenode filter by @thomhurst in [#5679](https://github.com/microsoft/testfx/pull/5679)
* Show colors in AzDo and GH actions by @nohwnd in [#5535](https://github.com/microsoft/testfx/pull/5535)
* Handle metadata properties in TrxReport by @Youssef1313 in [#5891](https://github.com/microsoft/testfx/pull/5891)
* Obsolete `ITestApplicationLifecycleCallbacks` and add `ITestHostApplicationLifetime` by @Youssef1313 in [#5889](https://github.com/microsoft/testfx/pull/5889)
* Fix TrxReport not including test ignore reason by @Youssef1313 in [#5896](https://github.com/microsoft/testfx/pull/5896)
* Support `--filter-uid` on console by @Youssef1313 in [#6002](https://github.com/microsoft/testfx/pull/6002)
* Support unary not operator in TreeNodeFilter by @Youssef1313 in [#6127](https://github.com/microsoft/testfx/pull/6127)

### Fixed

* Fix MTP timeout parsing to use invariant culture instead of current culture by @Copilot in [#5705](https://github.com/microsoft/testfx/pull/5705)
* Add lifecycle callbacks to test host orchestrator by @Youssef1313 in [#5717](https://github.com/microsoft/testfx/pull/5717)
* Avoid potential clash with default TRX file name by @Youssef1313 in [#5939](https://github.com/microsoft/testfx/pull/5939)
* Ensure TestRun id for retries is the same in TRX by @Youssef1313 in [#5945](https://github.com/microsoft/testfx/pull/5945)
* Do not create TestResults dir for help and info options by @Evangelink in [#6020](https://github.com/microsoft/testfx/pull/6020)

### Housekeeping

* remove redundant Empty constructor and mark as warning by @SimonCropp in [#5378](https://github.com/microsoft/testfx/pull/5378)
* use char based APIs in TryUnescape by @SimonCropp in [#5608](https://github.com/microsoft/testfx/pull/5608)
* attribute param nullability in TryUnescape by @SimonCropp in [#5609](https://github.com/microsoft/testfx/pull/5609)
* Cleanup TestApplicationResult by @Youssef1313 in [#5615](https://github.com/microsoft/testfx/pull/5615)
* remove redundant fields by @SimonCropp in [#5610](https://github.com/microsoft/testfx/pull/5610)
* Rename RegisterTestFramework adapterFactory parameter to frameworkFactory by @Copilot in [#5691](https://github.com/microsoft/testfx/pull/5691)
* prefer specific scoped variables by @SimonCropp in [#5611](https://github.com/microsoft/testfx/pull/5611)
* \[VSTestBridge] Avoid creating Uri instance for every test case. by @Youssef1313 in [#5743](https://github.com/microsoft/testfx/pull/5743)
* avoid redundant string builder instance in ValidateTestHostEnvironmentVariablesAsync by @SimonCropp in [#5905](https://github.com/microsoft/testfx/pull/5905)
* remove redundant assignment in TryGetOptionArgumentList by @SimonCropp in [#5908](https://github.com/microsoft/testfx/pull/5908)
* remove redundant environment instance in TestHostBuilder by @SimonCropp in [#5914](https://github.com/microsoft/testfx/pull/5914)
* Avoid keeping instance of process in DotnetMuxerLocator by @SimonCropp in [#5911](https://github.com/microsoft/testfx/pull/5911)
* Add ProcessId to IEnvironment by @SimonCropp in [#5913](https://github.com/microsoft/testfx/pull/5913)
* CrashDumpEnvironmentVariableProvider prefixes can be static by @SimonCropp in [#5909](https://github.com/microsoft/testfx/pull/5909)
* remove unused SystemProcessHandler parameter by @SimonCropp in [#5918](https://github.com/microsoft/testfx/pull/5918)
* missing using in AttachDebuggerIfNeeded by @SimonCropp in [#5919](https://github.com/microsoft/testfx/pull/5919)
* redundant null checks in TrxProcessLifetimeHandler by @SimonCropp in [#5960](https://github.com/microsoft/testfx/pull/5960)
* remove redundant BuildConsumerProducersAsync by @SimonCropp in [#5962](https://github.com/microsoft/testfx/pull/5962)
* remove non generic ActionResult by @SimonCropp in [#5959](https://github.com/microsoft/testfx/pull/5959)
* fix nullablity in FromFailedTest by @SimonCropp in [#5971](https://github.com/microsoft/testfx/pull/5971)
* make dicts in NamedPipeBase strong typed by @SimonCropp in [#5973](https://github.com/microsoft/testfx/pull/5973)
* simplify reading installLocation content by @SimonCropp in [#5968](https://github.com/microsoft/testfx/pull/5968)
* update Polyfill and use Process.Kill by @SimonCropp in [#5943](https://github.com/microsoft/testfx/pull/5943)
* Simplify IProcess.MainModule by @SimonCropp in [#5955](https://github.com/microsoft/testfx/pull/5955)
* use ReadExactly from Polyfill by @SimonCropp in [#5972](https://github.com/microsoft/testfx/pull/5972)
* suppress TPEXP warning for solution by @SimonCropp in [#5984](https://github.com/microsoft/testfx/pull/5984)
* use ReadAllTextAsync from polyfill by @SimonCropp in [#5953](https://github.com/microsoft/testfx/pull/5953)
* use TryAdd instead of TryGetValue and Add in Async MessageBus by @SimonCropp in [#5963](https://github.com/microsoft/testfx/pull/5963)
* use XElement.LoadAsync in TrxCompareTool by @SimonCropp in [#5975](https://github.com/microsoft/testfx/pull/5975)
* fix RunSettingsEnvironmentVariableProvider file name by @SimonCropp in [#6007](https://github.com/microsoft/testfx/pull/6007)
* fix nullability of TestProgressState.DiscoveredTests by @SimonCropp in [#6011](https://github.com/microsoft/testfx/pull/6011)
* remove Uid from DiscoveredTests by @SimonCropp in [#6019](https://github.com/microsoft/testfx/pull/6019)
* remove predicate from RetryHelper by @SimonCropp in [#6027](https://github.com/microsoft/testfx/pull/6027)
* update Polyfill and simplify SHA256 usage by @SimonCropp in [#6029](https://github.com/microsoft/testfx/pull/6029)
* simplify TrxCompareTool using an inner type instead of tuples by @SimonCropp in [#6024](https://github.com/microsoft/testfx/pull/6024)
* reduce some linq alloc in AppendTestDiscoverySummary by @SimonCropp in [#6025](https://github.com/microsoft/testfx/pull/6025)
* fix Syncronous typo by @SimonCropp in [#6048](https://github.com/microsoft/testfx/pull/6048)

### Artifacts

* Microsoft.Testing.Platform: [1.8.0](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.8.0)
* Microsoft.Testing.Platform.MSBuild: [1.8.0](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.8.0)
* Microsoft.Testing.Extensions.CrashDump: [1.8.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.8.0)
* Microsoft.Testing.Extensions.HangDump: [1.8.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.8.0)
* Microsoft.Testing.Extensions.HotReload: [1.8.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.8.0)
* Microsoft.Testing.Extensions.Retry: [1.8.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.8.0)
* Microsoft.Testing.Extensions.Telemetry: [1.8.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.8.0)
* Microsoft.Testing.Extensions.TrxReport: [1.8.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.8.0)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.8.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.8.0)
* Microsoft.Testing.Extensions.VSTestBridge: [1.8.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.8.0)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25379.8](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25379.8)

## <a name="1.7.3" />[1.7.3] - 2025-06-17

See full log [of v3.9.2...v3.9.3](https://github.com/microsoft/testfx/compare/v3.9.2...v3.9.3)

### Fixed

* Simpler fix for dotnet test when using retry by @Youssef1313 in [#5731](https://github.com/microsoft/testfx/pull/5684)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.7.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.7.3)
* Microsoft.Testing.Extensions.HangDump: [1.7.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.7.3)
* Microsoft.Testing.Extensions.HotReload: [1.7.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.7.3)
* Microsoft.Testing.Extensions.Retry: [1.7.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.7.3)
* Microsoft.Testing.Extensions.TrxReport: [1.7.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.7.3)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25317.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25317.1)

## <a name="1.7.2" />[1.7.2] - 2025-06-10

See full log [of v3.9.1...v3.9.2](https://github.com/microsoft/testfx/compare/v3.9.1...v3.9.2)

### Fixed

* Allow framework authors to use TestCase.FullyQualifiedName as the TestNodeUid by @Youssef1313 in [#5658](https://github.com/microsoft/testfx/pull/5658)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.7.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.7.2)
* Microsoft.Testing.Extensions.HangDump: [1.7.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.7.2)
* Microsoft.Testing.Extensions.HotReload: [1.7.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.7.2)
* Microsoft.Testing.Extensions.Retry: [1.7.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.7.2)
* Microsoft.Testing.Extensions.TrxReport: [1.7.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.7.2)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25310.6](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25310.6)

## <a name="1.7.1" />[1.7.1] - 2025-05-27

See full log [of v3.9.0...v3.9.1](https://github.com/microsoft/testfx/compare/v3.9.0...v3.9.1)

### Fixed

* VSTestBridge: Handle TestPropertyAttributes.Trait instead of special casing specific properties by @Youssef1313 in [#5644](https://github.com/microsoft/testfx/pull/5644)

### Artifacts

* MSTest: [3.9.1](https://www.nuget.org/packages/MSTest/3.9.1)
* MSTest.TestFramework: [3.9.1](https://www.nuget.org/packages/MSTest.TestFramework/3.9.1)
* MSTest.TestAdapter: [3.9.1](https://www.nuget.org/packages/MSTest.TestAdapter/3.9.1)
* MSTest.Analyzers: [3.9.1](https://www.nuget.org/packages/MSTest.Analyzers/3.9.1)
* MSTest.Sdk: [3.9.1](https://www.nuget.org/packages/MSTest.Sdk/3.9.1)
* Microsoft.Testing.Extensions.CrashDump: [1.7.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.7.1)
* Microsoft.Testing.Extensions.HangDump: [1.7.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.7.1)
* Microsoft.Testing.Extensions.HotReload: [1.7.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.7.1)
* Microsoft.Testing.Extensions.Retry: [1.7.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.7.1)
* Microsoft.Testing.Extensions.TrxReport: [1.7.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.7.1)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25277.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25277.3)
* MSTest.SourceGeneration: [1.0.0-alpha.25277.3](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25277.3)
* MSTest.Engine: [1.0.0-alpha.25277.3](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25277.3)

## <a name="1.7.0" />[1.7.0] - 2025-05-20

See full log [of v3.8.3...v3.9.0](https://github.com/microsoft/testfx/compare/v3.8.3...v3.9.0)

### Added

* [Source Breaking (only for framework authors)]: Support test artifacts in VS by @Youssef1313 in [#5323](https://github.com/microsoft/testfx/pull/5323)
* Add (alpha) Azure DevOps extension to report errors by @nohwnd in [#5260](https://github.com/microsoft/testfx/pull/5260)
* Add banner for MSTest.Engine by @Youssef1313 in [#5051](https://github.com/microsoft/testfx/pull/5051)
* Use terminal logger for discovery by @nohwnd in [#4907](https://github.com/microsoft/testfx/pull/4907)
* Add RetryContext.FirstRunResults by @Youssef1313 in [#5314](https://github.com/microsoft/testfx/pull/5314)
* VSTestBridge: Add traits as TestMetadataProperty by @Youssef1313 in [#5316](https://github.com/microsoft/testfx/pull/5316)
* Mark APIs not supported in wasi by @Youssef1313 in [#5367](https://github.com/microsoft/testfx/pull/5367)
* Show disk info when hang dump fails by @Youssef1313 in [#5404](https://github.com/microsoft/testfx/pull/5404)
* Implement analyzer for RetryAttribute to be present on test methods by @Youssef1313 in [#5437](https://github.com/microsoft/testfx/pull/5437)
* Add TestMethodIdentifierProperty constructor with arity parameter by @Youssef1313 in [#5528](https://github.com/microsoft/testfx/pull/5528)

### Fixed

* Kill testhost if writing hang dump fails by @Youssef1313 in [#5538](https://github.com/microsoft/testfx/pull/5538)
* Simplify generated file name by using DefaultLanguageSourceExtension by @Youssef1313 in [#5026](https://github.com/microsoft/testfx/pull/5026)
* Fix handling of unsupported platforms of CancelKeyPress by @Youssef1313 in [#5038](https://github.com/microsoft/testfx/pull/5038)
* Refactor logic around GetCurrentTestApplicationFullPath by @Youssef1313 in [#5037](https://github.com/microsoft/testfx/pull/5037)
* Enable platform compatibility warnings for android, ios, tvos, and browser by @Youssef1313 in [#5046](https://github.com/microsoft/testfx/pull/5046)
* Improve MSTest.SourceGeneration incrementality by @Youssef1313 in [#5053](https://github.com/microsoft/testfx/pull/5053)
* remove redundant IPlatformOutputDeviceManager by @SimonCropp in [#4848](https://github.com/microsoft/testfx/pull/4848)
* Avoid using unsupported APIs by @Youssef1313 in [#5057](https://github.com/microsoft/testfx/pull/5057)
* Fix binlog base name for .NET Framework tests by @Youssef1313 in [#5102](https://github.com/microsoft/testfx/pull/5102)
* Improve ExecutionContext propagation by @Youssef1313 in [#5156](https://github.com/microsoft/testfx/pull/5156)
* use StringBuilder AppendJoin by @SimonCropp in [#5167](https://github.com/microsoft/testfx/pull/5167)
* Update README.md with MSTest.Sdk information by @stan-sz in [#5214](https://github.com/microsoft/testfx/pull/5214)
* Add assembly name by @nohwnd in [#5235](https://github.com/microsoft/testfx/pull/5235)
* Correct branding as Microsoft.Testing.Platform by @Youssef1313 in [#5240](https://github.com/microsoft/testfx/pull/5240)
* Remove extra space by @nohwnd in [#5238](https://github.com/microsoft/testfx/pull/5238)
* Fix Retry for dotnet test by @Youssef1313 in [#5261](https://github.com/microsoft/testfx/pull/5261)
* Onboard to new dotnet test experience by @Evangelink in [#5111](https://github.com/microsoft/testfx/pull/5111)
* Add InstanceId to communication with dotnet test by @mariam-abdulla in [#5279](https://github.com/microsoft/testfx/pull/5279)
* Add instance id to dotnet test protocol by @mariam-abdulla in [#5287](https://github.com/microsoft/testfx/pull/5287)
* Use FileAccess.Read when reading testconfig.json file by @Youssef1313 in [#5264](https://github.com/microsoft/testfx/pull/5264)
* Fix double empty line by @nohwnd in [#5317](https://github.com/microsoft/testfx/pull/5317)
* Remove SessionUid from FileArtifactProperty by @Youssef1313 in [#5347](https://github.com/microsoft/testfx/pull/5347)
* Fix typo in DotnetTestDataConsumer causes only first artifact to be sent by @Youssef1313 in [#5349](https://github.com/microsoft/testfx/pull/5349)
* fix nullability in GetRepoRoot by @SimonCropp in [#5392](https://github.com/microsoft/testfx/pull/5392)
* remove redundant null check in FormatInnerExceptions by @SimonCropp in [#5397](https://github.com/microsoft/testfx/pull/5397)
* fix nullability of CreateBindCtx by @SimonCropp in [#5385](https://github.com/microsoft/testfx/pull/5385)
* remove redundant control flow statements by @SimonCropp in [#5403](https://github.com/microsoft/testfx/pull/5403)
* fix nullability of InvokeTestingPlatformTask _outputFileName by @SimonCropp in [#5394](https://github.com/microsoft/testfx/pull/5394)
* fix nullability of argument in GetProcessExitCodeAsync_IgnoreExitCodes by @SimonCropp in [#5386](https://github.com/microsoft/testfx/pull/5386)
* remove redundant null check for OpenBaseKey return by @SimonCropp in [#5395](https://github.com/microsoft/testfx/pull/5395)
* remove redundant null check in GetStringFromIndexOrDefault by @SimonCropp in [#5396](https://github.com/microsoft/testfx/pull/5396)
* fix nullability in FileLoggerProvider by @SimonCropp in [#5398](https://github.com/microsoft/testfx/pull/5398)
* remove un-used TestNodeProcessor by @SimonCropp in [#5430](https://github.com/microsoft/testfx/pull/5430)
* Rename MTP entrypoint to MicrosoftTestingPlatformEntryPoint by @Youssef1313 in [#5423](https://github.com/microsoft/testfx/pull/5423)
* use null propagation and mark as warning in editorconfig by @SimonCropp in [#5383](https://github.com/microsoft/testfx/pull/5383)
* FindNode cant return null by @SimonCropp in [#5448](https://github.com/microsoft/testfx/pull/5448)
* remove un-used methods in UnicodeCharacterUtilities by @SimonCropp in [#5444](https://github.com/microsoft/testfx/pull/5444)
* remove ServerLogMessageInMemoryStore by @SimonCropp in [#5456](https://github.com/microsoft/testfx/pull/5456)
* Remove some redundant casts and mark as a warning for rider and R# by @SimonCropp in [#5459](https://github.com/microsoft/testfx/pull/5459)
* Use GetFileNameWithoutExtension for crashdump file name to be consistent with hangdump by @Youssef1313 in [#5454](https://github.com/microsoft/testfx/pull/5454)
* Remove dead --internal-vstest-adapter by @Youssef1313 in [#5450](https://github.com/microsoft/testfx/pull/5450)
* Consistent command-line options provider properties by @Youssef1313 in [#5452](https://github.com/microsoft/testfx/pull/5452)
* Update Fakes dependency by @stan-sz in [#5482](https://github.com/microsoft/testfx/pull/5482)
* Use PlatformVersion.Version as the server version by @Youssef1313 in [#5486](https://github.com/microsoft/testfx/pull/5486)
* Handle DebugOrTraceTrxMessage in TrxReportEngine by @Youssef1313 in [#5510](https://github.com/microsoft/testfx/pull/5510)
* Few improvements to AzDO extension by @Youssef1313 in [#5513](https://github.com/microsoft/testfx/pull/5513)
* VSTestBridge+MSTest: Use TestMethodIdentifierProperty and stop sending VSTest-specifics by @Youssef1313 in [#5409](https://github.com/microsoft/testfx/pull/5409)
* Add vstest.TestCase.CodeFilePath and vstest.TestCase.LineNumber by @Youssef1313 in [#5539](https://github.com/microsoft/testfx/pull/5539)

### Artifacts

* MSTest: [3.9.0](https://www.nuget.org/packages/MSTest/3.9.0)
* MSTest.TestFramework: [3.9.0](https://www.nuget.org/packages/MSTest.TestFramework/3.9.0)
* MSTest.TestAdapter: [3.9.0](https://www.nuget.org/packages/MSTest.TestAdapter/3.9.0)
* MSTest.Analyzers: [3.9.0](https://www.nuget.org/packages/MSTest.Analyzers/3.9.0)
* MSTest.Sdk: [3.9.0](https://www.nuget.org/packages/MSTest.Sdk/3.9.0)
* Microsoft.Testing.Extensions.CrashDump: [1.7.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.7.0)
* Microsoft.Testing.Extensions.HangDump: [1.7.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.7.0)
* Microsoft.Testing.Extensions.HotReload: [1.7.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.7.0)
* Microsoft.Testing.Extensions.Retry: [1.7.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.7.0)
* Microsoft.Testing.Extensions.TrxReport: [1.7.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.7.0)
* Microsoft.Testing.Extensions.AzureDevOpsReport [1.0.0-alpha.25256.6](https://www.nuget.org/packages/Microsoft.Testing.Extensions.AzureDevOpsReport/1.0.0-alpha.25256.6)
* MSTest.SourceGeneration: [1.0.0-alpha.25256.6](https://www.nuget.org/packages/MSTest.SourceGeneration/1.0.0-alpha.25256.6)
* MSTest.Engine: [1.0.0-alpha.25256.6](https://www.nuget.org/packages/MSTest.Engine/1.0.0-alpha.25256.6)

## <a name="1.6.3" />[1.6.3] - 2025-03-17

See full log [of v3.8.2...v3.8.3](https://github.com/microsoft/testfx/compare/v3.8.2...v3.8.3)

### Fixed

* Fix typo in determining `_TestArchitecture` by @Youssef1313 in [#5115](https://github.com/microsoft/testfx/pull/5115)
* Update InvokeTestingPlatformTask to prefer running Exe over `dotnet exec dll` by @Youssef1313 in [#5128](https://github.com/microsoft/testfx/pull/5128)
* Fix serializing special characters in Jsonite by @nohwnd in [#5125](https://github.com/microsoft/testfx/pull/5125)
* Fix TestingPlatformSelfRegisteredExtensions to allow empty RootNamespace by @Youssef1313 in [#5162](https://github.com/microsoft/testfx/pull/5162)
* Fix possible deadlock when writing to console by @Youssef1313 in [#5183](https://github.com/microsoft/testfx/pull/5183)
* Consider `--results-directory` before configuration by @Youssef1313 in [#5204](https://github.com/microsoft/testfx/pull/5204)
* Refactor MSBuild props/targets by @Youssef1313 in [#5219](https://github.com/microsoft/testfx/pull/5219)
* Move logic relevant to core MTP out of MTP.MSBuild by @Youssef1313 in [#5223](https://github.com/microsoft/testfx/pull/5223)
* Add assembly name to test run summary by @nohwnd in [#5247](https://github.com/microsoft/testfx/pull/5247)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.6.3)
* Microsoft.Testing.Extensions.HangDump: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.6.3)
* Microsoft.Testing.Extensions.HotReload: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.6.3)
* Microsoft.Testing.Extensions.Retry: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.6.3)
* Microsoft.Testing.Extensions.Telemetry: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.6.3)
* Microsoft.Testing.Extensions.TrxReport: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.6.3)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.6.3)
* Microsoft.Testing.Extensions.VSTestBridge: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.6.3)
* Microsoft.Testing.Platform: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.6.3)
* Microsoft.Testing.Platform.MSBuild: [1.6.3](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.6.3)

## <a name="1.6.2" />[1.6.2] - 2025-02-19

See full log [of v3.8.1...v3.8.2](https://github.com/microsoft/testfx/compare/v3.8.1...v3.8.2)

### Fixed

* Handle if RootNamespace contains invalid identifier characters by @Youssef1313 in [#5069](https://github.com/microsoft/testfx/pull/5069)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.6.2)
* Microsoft.Testing.Extensions.HangDump: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.6.2)
* Microsoft.Testing.Extensions.HotReload: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.6.2)
* Microsoft.Testing.Extensions.Retry: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.6.2)
* Microsoft.Testing.Extensions.Telemetry: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.6.2)
* Microsoft.Testing.Extensions.TrxReport: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.6.2)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.6.2)
* Microsoft.Testing.Extensions.VSTestBridge: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.6.2)
* Microsoft.Testing.Platform: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.6.2)
* Microsoft.Testing.Platform.MSBuild: [1.6.2](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.6.2)

## <a name="1.6.1" />[1.6.1] - 2025-02-18

See full log [of v3.8.0...v3.8.1](https://github.com/microsoft/testfx/compare/v3.8.0...v3.8.1)

### Fixed

* Revert _IncludeGenerateAutoRegisteredExtensionsIntoCompilation target rename by @Youssef1313 in [#5045](https://github.com/microsoft/testfx/pull/5045)
* Use `global::` prefix for generated code by @Youssef1313 in [#5033](https://github.com/microsoft/testfx/pull/5033)
* Fix breaking change with telemetry by @Evangelink in [#5050](https://github.com/microsoft/testfx/pull/5050)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.6.1)
* Microsoft.Testing.Extensions.HangDump: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.6.1)
* Microsoft.Testing.Extensions.HotReload: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.6.1)
* Microsoft.Testing.Extensions.Retry: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.6.1)
* Microsoft.Testing.Extensions.Telemetry: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.6.1)
* Microsoft.Testing.Extensions.TrxReport: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.6.1)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.6.1)
* Microsoft.Testing.Extensions.VSTestBridge: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.6.1)
* Microsoft.Testing.Platform: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.6.1)
* Microsoft.Testing.Platform.MSBuild: [1.6.1](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.6.1)

## <a name="1.6.0" />[1.6.0] - 2025-02-12

See full log [of v3.7.3...v3.8.0](https://github.com/microsoft/testfx/compare/v3.7.3...v3.8.0)

### Added

* Implement != operator for filtering by @Youssef1313 in [#4494](https://github.com/microsoft/testfx/pull/4494)
* VSTestBridge: support filter at discovery + runsettings TestCaseFilter by @Youssef1313 in [#4921](https://github.com/microsoft/testfx/pull/4921)
* Add ability to wait for debugger attach by @Evangelink in [#4829](https://github.com/microsoft/testfx/pull/4829)
* Open experimentally Configuration and Logging by @Evangelink in [#4795](https://github.com/microsoft/testfx/pull/4795)

### Fixed

* Fix outputting of unhandled exception through OutputDevice by @Youssef1313 in [#4926](https://github.com/microsoft/testfx/pull/4926)
* Remove wrong closing double quotes in diag messages by @Evangelink in [#4826](https://github.com/microsoft/testfx/pull/4826)
* TestHost controller support mono by @Evangelink in [#4831](https://github.com/microsoft/testfx/pull/4831)
* Fix MTP MSBuild targets to run before BeforeCompile and XamlPreCompile by @Youssef1313 in [#4777](https://github.com/microsoft/testfx/pull/4777)
* Don't inject Test target when `TestingPlatformDisableCustomTestTarget` is true by @Youssef1313 in [#4838](https://github.com/microsoft/testfx/pull/4838)
* Make SelfRegisteredExtensions and EntryPoint types part of namespace by @Evangelink in [#4814](https://github.com/microsoft/testfx/pull/4814)
* Fix InvokeTestingPlatformTask to handle running with msbuild.exe and 'Test' target by @Youssef1313 in [#4840](https://github.com/microsoft/testfx/pull/4840)
* Fix ordering in server mode data consume by @Evangelink in [#4953](https://github.com/microsoft/testfx/pull/4953)
* Overwrite trx when file name is explicitly provided by @Youssef1313 in [#4654](https://github.com/microsoft/testfx/pull/4654)
* pass some missing cancellationTokens by @SimonCropp in [#4857](https://github.com/microsoft/testfx/pull/4857)
* avoid 2x string allocs in TerminalOutputDevice by @SimonCropp in [#4894](https://github.com/microsoft/testfx/pull/4894)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.6.0)
* Microsoft.Testing.Extensions.HangDump: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.6.0)
* Microsoft.Testing.Extensions.HotReload: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.6.0)
* Microsoft.Testing.Extensions.Retry: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.6.0)
* Microsoft.Testing.Extensions.Telemetry: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.6.0)
* Microsoft.Testing.Extensions.TrxReport: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.6.0)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.6.0)
* Microsoft.Testing.Extensions.VSTestBridge: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.6.0)
* Microsoft.Testing.Platform: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.6.0)
* Microsoft.Testing.Platform.MSBuild: [1.6.0](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.6.0)

## <a name="1.5.3" />[1.5.3] - 2025-01-27

See full log [of v3.7.2...v3.7.3](https://github.com/microsoft/testfx/compare/v3.7.2...v3.7.3)

### Fixed

* Fix `MissingMethodException` for init-only properties when code is compiled against netstandard2.0 and runs on net9.0 at runtime by @dependabot in [#4794](https://github.com/microsoft/testfx/pull/4794)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.5.3)
* Microsoft.Testing.Extensions.HangDump: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.5.3)
* Microsoft.Testing.Extensions.HotReload: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.5.3)
* Microsoft.Testing.Extensions.Retry: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.5.3)
* Microsoft.Testing.Extensions.Telemetry: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.5.3)
* Microsoft.Testing.Extensions.TrxReport: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.5.3)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.5.3)
* Microsoft.Testing.Extensions.VSTestBridge: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.5.3)
* Microsoft.Testing.Platform: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.5.3)
* Microsoft.Testing.Platform.MSBuild: [1.5.3](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.5.3)

## <a name="1.5.2" />[1.5.2] - 2025-01-21

See full log [of v3.7.1...v3.7.2](https://github.com/microsoft/testfx/compare/v3.7.1...v3.7.2)

### Fixed

* Ensure IProperty record implementation have nice array display by @Evangelink in [#4659](https://github.com/microsoft/testfx/pull/4659)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.5.2)
* Microsoft.Testing.Extensions.HangDump: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.5.2)
* Microsoft.Testing.Extensions.HotReload: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.5.2)
* Microsoft.Testing.Extensions.Retry: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.5.2)
* Microsoft.Testing.Extensions.Telemetry: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.5.2)
* Microsoft.Testing.Extensions.TrxReport: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.5.2)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.5.2)
* Microsoft.Testing.Extensions.VSTestBridge: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.5.2)
* Microsoft.Testing.Platform: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.5.2)
* Microsoft.Testing.Platform.MSBuild: [1.5.2](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.5.2)

## <a name="1.5.1" />[1.5.1] - 2025-01-13

See full log [of v3.7.0...v3.7.1](https://github.com/microsoft/testfx/compare/v3.7.0...v3.7.1)

### Fixed

* Fix match all filter not working when property expression is present (#4495) by @Evangelink in [#4507](https://github.com/microsoft/testfx/pull/4507)
* Fix "Found multiple properties of type 'Microsoft.Testing.Platform.Ex… by @Evangelink in [#4563](https://github.com/microsoft/testfx/pull/4563)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.5.1)
* Microsoft.Testing.Extensions.HangDump: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.5.1)
* Microsoft.Testing.Extensions.HotReload: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.5.1)
* Microsoft.Testing.Extensions.Retry: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.5.1)
* Microsoft.Testing.Extensions.Telemetry: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.5.1)
* Microsoft.Testing.Extensions.TrxReport: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.5.1)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.5.1)
* Microsoft.Testing.Extensions.VSTestBridge: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.5.1)
* Microsoft.Testing.Platform: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.5.1)
* Microsoft.Testing.Platform.MSBuild: [1.5.1](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.5.1)

## <a name="1.5.0" />[1.5.0] - 2024-12-20

See full log [of v1.4.3...v1.5.0](https://github.com/microsoft/testfx/compare/a6b6696371...378afeba899)

### Added

* Expose `ExecuteRequestContext` ctor for testability by @MarcoRossignoli in [#3717](https://github.com/microsoft/testfx/pull/3717)
* Add `StandardOutputProperty` and `StandardErrorProperty` by @MarcoRossignoli in [#3748](https://github.com/microsoft/testfx/pull/3748)
* Optimize the server mode discovery workflow by @MarcoRossignoli in [#3877](https://github.com/microsoft/testfx/pull/3877)
* Add yy/mm to the log filename for better ordering by @MarcoRossignoli in [#3894](https://github.com/microsoft/testfx/pull/3894)
* Add logic to read env var for runsettings path in VSTestBridge by @mariam-abdulla in [#3909](https://github.com/microsoft/testfx/pull/3909)
* Support runsettings environment variables by @MarcoRossignoli in [#3918](https://github.com/microsoft/testfx/pull/3918)
* Write standard output and error, and respect execution id by @nohwnd in [#3934](https://github.com/microsoft/testfx/pull/3934)
* Add key only overload to TestMetadataProperty by @Evangelink in [#4041](https://github.com/microsoft/testfx/pull/4041)
* Pass multiple errors by @nohwnd in [#4054](https://github.com/microsoft/testfx/pull/4054)
* Introduce and use warning and error output messages by @Evangelink in [#4217](https://github.com/microsoft/testfx/pull/4217)
* Show running tests by @drognanar in [#4221](https://github.com/microsoft/testfx/pull/4221)

### Fixed

* Ensure correct exit code in case of cancellation and add `OnExit` phase for for `IPushOnlyProtocol` by @MarcoRossignoli in [#3820](https://github.com/microsoft/testfx/pull/3820)
* Fix writing dark colors by @nohwnd in [#3825](https://github.com/microsoft/testfx/pull/3825)
* Fix: do not show telemetry banner if no telemetry provider is registered by @Evangelink in [#3862](https://github.com/microsoft/testfx/pull/3862)
* Fix RunSettings/RunConfiguration/ResultsDirectory by @MarcoRossignoli in [#3902](https://github.com/microsoft/testfx/pull/3902)
* Fix concurrency issue in TerminalTestReporter by @mariam-abdulla in [#4229](https://github.com/microsoft/testfx/pull/4229)
* Only push output device messages to Test Explorer, don't push logs by @Youssef1313 in [#4178](https://github.com/microsoft/testfx/pull/4178)
* Fix missing skip reason by @MarcoRossignoli in [#3754](https://github.com/microsoft/testfx/pull/3754)
* Fix skipped Test isn't shown as skipped/not executed in Trx Report  by @engyebrahim in [#3773](https://github.com/microsoft/testfx/pull/3773)
* Fix Timed Out Test isn't shown under timeout counter in Trx Report by @engyebrahim in [#3788](https://github.com/microsoft/testfx/pull/3788)
* Fix trx in case of exit code != 0 by @MarcoRossignoli in [#3887](https://github.com/microsoft/testfx/pull/3887)
* Fix SelfRegisteredExtensions type to be internal by @Evangelink in [#3891](https://github.com/microsoft/testfx/pull/3891)
* Display inner exceptions by @Evangelink in [#3920](https://github.com/microsoft/testfx/pull/3920)
* Fix publishing as docker image via /t:PublishContainer by @nohwnd in [#3929](https://github.com/microsoft/testfx/pull/3929)
* Fix conflict with Microsoft.Win32.Registry by @Evangelink in [#3988](https://github.com/microsoft/testfx/pull/3988)
* Fix live output with HotReload (#3983) by @nohwnd in [#3993](https://github.com/microsoft/testfx/pull/3993)
* Fix hangdump not showing tests in progress (#3992) by @nohwnd in [#3999](https://github.com/microsoft/testfx/pull/3999)
* Fix hangdump space in dump path (#3994) by @nohwnd in [#4001](https://github.com/microsoft/testfx/pull/4001)
* Improve error message for incompatible architecture by @Youssef1313 in [#4144](https://github.com/microsoft/testfx/pull/4144)
* StopUpdate in Finally Block by @thomhurst in [#4147](https://github.com/microsoft/testfx/pull/4147)
* Set IsTestingPlatformApplication to true in ClassicEngine.targets by @mariam-abdulla in [#4151](https://github.com/microsoft/testfx/pull/4151)
* Fix displaying progress in non-ansi terminal by @Evangelink in [#4320](https://github.com/microsoft/testfx/pull/4320)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.5.0)
* Microsoft.Testing.Extensions.HangDump: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.5.0)
* Microsoft.Testing.Extensions.HotReload: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.5.0)
* Microsoft.Testing.Extensions.Retry: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.5.0)
* Microsoft.Testing.Extensions.Telemetry: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.5.0)
* Microsoft.Testing.Extensions.TrxReport: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.5.0)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.5.0)
* Microsoft.Testing.Extensions.VSTestBridge: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.5.0)
* Microsoft.Testing.Platform: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.5.0)
* Microsoft.Testing.Platform.MSBuild: [1.5.0](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.5.0)

## <a name="1.4.3" />[1.4.3] - 2024-11-12

See full log [of v1.4.2...v1.4.3](https://github.com/microsoft/testfx/compare/a945cf69c1...a6b6696371)

### Fixed

* Fix live output with HotReload by @nohwnd in [#3983](https://github.com/microsoft/testfx/pull/3983)
* Fix hangdump space in dump path by @nohwnd in [#3994](https://github.com/microsoft/testfx/pull/3994)
* Fix hangdump not showing tests in progress by @nohwnd in [#3992](https://github.com/microsoft/testfx/pull/3992)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.4.3)
* Microsoft.Testing.Extensions.HangDump: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.4.3)
* Microsoft.Testing.Extensions.HotReload: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.4.3)
* Microsoft.Testing.Extensions.Retry: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.4.3)
* Microsoft.Testing.Extensions.Telemetry: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.4.3)
* Microsoft.Testing.Extensions.TrxReport: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.4.3)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.4.3)
* Microsoft.Testing.Extensions.VSTestBridge: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.4.3)
* Microsoft.Testing.Platform: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.4.3)
* Microsoft.Testing.Platform.MSBuild: [1.4.3](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.4.3)

## <a name="1.4.2" />[1.4.2] - 2024-10-31

See full log [of v1.4.1...v1.4.2](https://github.com/microsoft/testfx/compare/dba3aeeb5d...a945cf69c1)

### Fixed

* Fix casing for event key value by @MarcoRossignoli in [#3915](https://github.com/microsoft/testfx/pull/3915)
* Fix publishing as docker image via /t:PublishContainer by @nohwnd in [#3929](https://github.com/microsoft/testfx/pull/3929)
* Fix displaying inner exceptions in output by @Evangelink in [#3965](https://github.com/microsoft/testfx/pull/3965)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.4.2)
* Microsoft.Testing.Extensions.HangDump: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.4.2)
* Microsoft.Testing.Extensions.HotReload: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.4.2)
* Microsoft.Testing.Extensions.Retry: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.4.2)
* Microsoft.Testing.Extensions.Telemetry: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.4.2)
* Microsoft.Testing.Extensions.TrxReport: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.4.2)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.4.2)
* Microsoft.Testing.Extensions.VSTestBridge: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.4.2)
* Microsoft.Testing.Platform: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.4.2)
* Microsoft.Testing.Platform.MSBuild: [1.4.2](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.4.2)

## <a name="1.4.1" />[1.4.1] - 2024-10-03

See full log [of v1.4.0...v1.4.1](https://github.com/microsoft/testfx/compare/cebfeb7f80...dba3aeeb5d)

### Fixed

* Fix writing dark colors by @nohwnd in [#3828](https://github.com/microsoft/testfx/pull/3828)
* Fix: do not show telemetry banner if no telemetry provider is registered by @Evangelink in [#3862](https://github.com/microsoft/testfx/pull/3862)
* Fix SelfRegisteredExtensions type to be internal by @Evangelink in [#3891](https://github.com/microsoft/testfx/pull/3891)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.4.1)
* Microsoft.Testing.Extensions.HangDump: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.4.1)
* Microsoft.Testing.Extensions.HotReload: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.4.1)
* Microsoft.Testing.Extensions.Retry: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.4.1)
* Microsoft.Testing.Extensions.Telemetry: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.4.1)
* Microsoft.Testing.Extensions.TrxReport: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.4.1)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.4.1)
* Microsoft.Testing.Extensions.VSTestBridge: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.4.1)
* Microsoft.Testing.Platform: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.4.1)
* Microsoft.Testing.Platform.MSBuild: [1.4.1](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.4.1)

## <a name="1.4.0" />[1.4.0] - 2024-09-11

See full log [of v1.3.2...v1.4.0](https://github.com/microsoft/testfx/compare/a99d437f8e...cebfeb7f80)

### Added

* Handle `--` for msbuild dotnet test integration by @MarcoRossignoli in [#3309](https://github.com/microsoft/testfx/pull/3309)
* Support StandardOutput/StandardError for TA in VS by @MarcoRossignoli in [#3486](https://github.com/microsoft/testfx/pull/3486)
* Interactive display for terminals by @nohwnd in [#3292](https://github.com/microsoft/testfx/pull/3292)
* Add --? alias for --help by @engyebrahim in [#3522](https://github.com/microsoft/testfx/pull/3522)
* Platform.MSBuild should allow generating a helper for registration of extensions by @MarcoRossignoli in [#3525](https://github.com/microsoft/testfx/pull/3525)
* Humanize progress time, and reduce update to 500ms by @nohwnd in [#3535](https://github.com/microsoft/testfx/pull/3535)
* Add `--no-progress` and `--no-ansi` by @nohwnd in [#3550](https://github.com/microsoft/testfx/pull/3550)
* Add `--output` option by @nohwnd in [#3565](https://github.com/microsoft/testfx/pull/3565)
* Warn about unsupported runsettings entries by @Evangelink in [#3647](https://github.com/microsoft/testfx/pull/3647)
* Allow digit inside option name by @MarcoRossignoli in [#3651](https://github.com/microsoft/testfx/pull/3651)
* Expose `TestFrameworkCapabilitiesExtensions` in experimental mode by @MarcoRossignoli in [#3653](https://github.com/microsoft/testfx/pull/3653)
* Platform should expose a timeout option by @engyebrahim in [#3642](https://github.com/microsoft/testfx/pull/3642)
* Bridge message logger also forward info to output by @Evangelink in [#3712](https://github.com/microsoft/testfx/pull/3712)
* Add `StandardOutputProperty` and `StandardErrorProperty` (#3748) by @MarcoRossignoli in [#3749](https://github.com/microsoft/testfx/pull/3749)
* Fix missing skip reason (#3754) by @MarcoRossignoli in [#3755](https://github.com/microsoft/testfx/pull/3755)

### Fixed

* Fix ResultFiles placement in TRX report by @nohwnd in [#3265](https://github.com/microsoft/testfx/pull/3265)
* Fix: VSTest bridge - use TestCase.Id for the TestNodeUID by @Evangelink in [#3270](https://github.com/microsoft/testfx/pull/3270)
* Fix test case id filtering for server mode by @MarcoRossignoli in [#3284](https://github.com/microsoft/testfx/pull/3284)
* Fix TE tests execution for TA mode by @MarcoRossignoli in [#3290](https://github.com/microsoft/testfx/pull/3290)
* Fix MessageBusProxy.InitAsync to be proxying _messageBus.InitAsync by @SimonCropp in [#3300](https://github.com/microsoft/testfx/pull/3300)
* Fix shutdown order for server mode by @MarcoRossignoli in [#3306](https://github.com/microsoft/testfx/pull/3306)
* Fix possible deadlock inside MSBuild task by @MarcoRossignoli in [#3307](https://github.com/microsoft/testfx/pull/3307)
* avoid marshing async to sync when there is a sync alternative by @SimonCropp in [#3383](https://github.com/microsoft/testfx/pull/3383)
* pass cancellationToken where possible by @SimonCropp in [#3465](https://github.com/microsoft/testfx/pull/3465)
* reuse TestRun node in AddArtifactsAsync and throw a more accurate exception by @SimonCropp in [#3463](https://github.com/microsoft/testfx/pull/3463)
* Remove Condition=" '$(GenerateTestingPlatformEntryPoint)' == 'True' " from extensions  by @engyebrahim in [#3524](https://github.com/microsoft/testfx/pull/3524)
* Exclude tool-related options in help option by @mariam-abdulla in [#3542](https://github.com/microsoft/testfx/pull/3542)
* Fix shortening TFM and architecture by @nohwnd in [#3583](https://github.com/microsoft/testfx/pull/3583)
* Fix `Content-Length` by @MarcoRossignoli in [#3641](https://github.com/microsoft/testfx/pull/3641)
* Fix `CommandLineHandler` duplication check message by @MarcoRossignoli in [#3660](https://github.com/microsoft/testfx/pull/3660)
* Localize proxies exceptions by @MarcoRossignoli in [#3678](https://github.com/microsoft/testfx/pull/3678)
* Manual resolution of the muxer for `dotnet test` MSBuild extension by @MarcoRossignoli in [#3703](https://github.com/microsoft/testfx/pull/3703)
* Fix the usage of the DOTNET_HOST_PATH by @MarcoRossignoli in [#3707](https://github.com/microsoft/testfx/pull/3707)
* Fix timedout test does not fail test run (in ui) by @nohwnd in [#3774](https://github.com/microsoft/testfx/pull/3774)
* Cherry-pick fix skipped Test isn't shown as skipped/not executed in Trx Report by @engyebrahim in [#3787](https://github.com/microsoft/testfx/pull/3787)

### Housekeeping

* improve perf of PropertyBag.SingleOrDefault by @SimonCropp in [#3302](https://github.com/microsoft/testfx/pull/3302)
* Modulename is never empty by @nohwnd in [#3328](https://github.com/microsoft/testfx/pull/3328)
* dont attach callback if there is no OnExit configured by @SimonCropp in [#3438](https://github.com/microsoft/testfx/pull/3438)
* missing process using in DebuggerUtility by @SimonCropp in [#3434](https://github.com/microsoft/testfx/pull/3434)
* remove triple enumeration evaluation and linq usage in CollectEntriesAndErrors by @SimonCropp in [#3451](https://github.com/microsoft/testfx/pull/3451)
* use XDocument.SaveAsync from polyfill by @SimonCropp in [#3448](https://github.com/microsoft/testfx/pull/3448)
* Save all code files with UTF8BOM by @nohwnd in [#3536](https://github.com/microsoft/testfx/pull/3536)
* Save all project files with UTF8 (NOBOM) by @nohwnd in [#3539](https://github.com/microsoft/testfx/pull/3539)
* Give to json default protocol a name `--server jsonrpc` by @MarcoRossignoli in [#3655](https://github.com/microsoft/testfx/pull/3655)
* Change --help formatting (and fix --info) by @nohwnd in [#3649](https://github.com/microsoft/testfx/pull/3649)
* Disable out of process extensions in case of `--list-tests` by @MarcoRossignoli in [#3722](https://github.com/microsoft/testfx/pull/3722)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.4.0)
* Microsoft.Testing.Extensions.HangDump: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.4.0)
* Microsoft.Testing.Extensions.HotReload: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.4.0)
* Microsoft.Testing.Extensions.Retry: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.4.0)
* Microsoft.Testing.Extensions.Telemetry: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.4.0)
* Microsoft.Testing.Extensions.TrxReport: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.4.0)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.4.0)
* Microsoft.Testing.Extensions.VSTestBridge: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.4.0)
* Microsoft.Testing.Platform: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.4.0)
* Microsoft.Testing.Platform.MSBuild: [1.4.0](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.4.0)

## <a name="1.3.2" />[1.3.2] - 2024-08-05

See full log [of v1.3.1...v1.3.2](https://github.com/microsoft/testfx/compare/v1.3.1...v1.3.2)

### Fixed

* Fix accessing PID in TestHostControllersTestHost by @Evangelink in [637e764](https://github.com/microsoft/testfx/commit/637e7647b805ea9a1c3121beced3c6a726ca0e16)
* Fix MessageBusProxy.InitAsync to be proxying _messageBus.InitAsync by @SimonCropp in [#3300](https://github.com/microsoft/testfx/pull/3300)
* Fix shutdown order for server mode by @MarcoRossignoli in [#3306](https://github.com/microsoft/testfx/pull/3306)
* Fix possible deadlock inside MSBuild task by @MarcoRossignoli in [#3307](https://github.com/microsoft/testfx/pull/3307)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.3.2)
* Microsoft.Testing.Extensions.HangDump: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.3.2)
* Microsoft.Testing.Extensions.HotReload: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.3.2)
* Microsoft.Testing.Extensions.Retry: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.3.2)
* Microsoft.Testing.Extensions.Telemetry: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.3.2)
* Microsoft.Testing.Extensions.TrxReport: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.3.2)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.3.2)
* Microsoft.Testing.Extensions.VSTestBridge: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.3.2)
* Microsoft.Testing.Platform: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.3.2)
* Microsoft.Testing.Platform.MSBuild: [1.3.2](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.3.2)

## <a name="1.3.1" />[1.3.1] - 2024-07-15

See full log [of v1.2.1...v1.3.1](https://github.com/microsoft/testfx/compare/v1.2.1...v1.3.1)

### Added

* Make NopFilter public and experimental by @Evangelink in [#3035](https://github.com/microsoft/testfx/pull/3035)
* Return the pid during the handshake inside the InitializeResponseArgs by @MarcoRossignoli in [#3212](https://github.com/microsoft/testfx/pull/3212)
* Open-source platform extensions and tooling by @Evangelink in [#3133](https://github.com/microsoft/testfx/pull/3133)
* Make tree node filter public and experimental by @Evangelink in [#3052](https://github.com/microsoft/testfx/pull/3052)
* Send the full module name to dotnet test by @mariam-abdulla in [#3085](https://github.com/microsoft/testfx/pull/3085)
* Support dotnet test Help Option Through Pipes by @mariam-abdulla in [#2923](https://github.com/microsoft/testfx/pull/2923)

### Artifacts

* Microsoft.Testing.Extensions.CrashDump: [1.3.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.CrashDump/1.3.1)
* Microsoft.Testing.Extensions.HangDump: [1.3.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HangDump/1.3.1)
* Microsoft.Testing.Extensions.HotReload: [1.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.HotReload/1.3.0)
* Microsoft.Testing.Extensions.Retry: [1.3.0](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Retry/1.3.0)
* Microsoft.Testing.Extensions.Telemetry: [1.3.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.Telemetry/1.3.1)
* Microsoft.Testing.Extensions.TrxReport: [1.3.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport/1.3.1)
* Microsoft.Testing.Extensions.TrxReport.Abstractions: [1.3.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.TrxReport.Abstractions/1.3.1)
* Microsoft.Testing.Extensions.VSTestBridge: [1.3.1](https://www.nuget.org/packages/Microsoft.Testing.Extensions.VSTestBridge/1.3.1)
* Microsoft.Testing.Platform: [1.3.1](https://www.nuget.org/packages/Microsoft.Testing.Platform/1.3.1)
* Microsoft.Testing.Platform.MSBuild: [1.3.1](https://www.nuget.org/packages/Microsoft.Testing.Platform.MSBuild/1.3.1)
