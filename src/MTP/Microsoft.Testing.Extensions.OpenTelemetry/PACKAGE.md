# Microsoft.Testing.Extensions.OpenTelemetry

Microsoft.Testing.Extensions.OpenTelemetry is an extension for [Microsoft.Testing.Platform](https://www.nuget.org/packages/Microsoft.Testing.Platform) that instruments test execution with [OpenTelemetry](https://opentelemetry.io/)-compatible traces and metrics.

Microsoft.Testing.Platform is open source. You can find `Microsoft.Testing.Extensions.OpenTelemetry` code in the [microsoft/testfx](https://github.com/microsoft/testfx) GitHub repository.

## Install the package

```dotnetcli
dotnet add package Microsoft.Testing.Extensions.OpenTelemetry
```

## About

This package extends Microsoft.Testing.Platform with:

- **OpenTelemetry integration**: exposes the Microsoft Testing Platform activity source and meter (both named `Microsoft.Testing.Platform`) so test execution can be observed via the OpenTelemetry .NET SDK.
- **Application-owned diagnostics**: `AddTestingPlatformDiagnostics()` activates the source and meter without constructing or owning an OpenTelemetry SDK provider, so test applications can use the provider configured by Aspire ServiceDefaults or any other host-level observability setup.
- **Semantic conventions**: where an OpenTelemetry convention exists it is used verbatim — `test.case.name`, `test.case.result.status` (upstream `pass`/`fail`), `test.suite.name`, `code.function.name`, `code.file.path`, `code.line.number`, `code.stacktrace`, `error.type`, plus an `exception` span event and an `Error` span status on failures. MTP 3 emits only canonical names; see the [name, value, and unit migration map](../../../docs/decisions/canonical-telemetry.md#migration-map) before upgrading dashboards.
- **Platform extensions**: OpenTelemetry does not define any `test.*` **metrics** or test-case **span** conventions (as of semantic conventions 1.43.0), and `test.case.result.status` upstream only defines `pass` and `fail`. The instruments listed below, the additional result statuses (`skipped`, `error`, `timeout`, `cancelled`, `unknown`), `cicd.provider.name`, and the `test.case.*` attributes not listed above are therefore Microsoft.Testing.Platform extensions, deliberately placed in the namespace where an upstream definition would land.
- **Composable resource attributes**: `AddTestingPlatformTestResource()` adds test-specific identity and `AddTestingPlatformCIResource()` adds CI/source-control provenance without changing application-owned service, host, OS or process identity. `AddTestingPlatformResource()` remains the standalone aggregate convenience path for test assembly, service, host, OS, runtime, CI provider, pipeline run, branch and commit.
- **Turnkey configuration**: `AddOpenTelemetryProviderFromEnvironment()` wires instrumentation, resource and an OTLP exporter purely from the standard `OTEL_*` environment variables, so a run can be exported without writing configuration code.
- **Trace context propagation**: when the process that started the test run publishes a `TRACEPARENT` environment variable (CI runners, `dotnet test`, IDEs), the whole run nests under that trace instead of starting an orphan one. An activity that is already current in the test process, such as an application-owned root span started before building the test application, takes precedence over the environment.
- **Lifecycle management**: ties the lifetime of a `TracerProvider` and `MeterProvider` to the test application, so they are disposed alongside the test host.
- **Observability**: lets you route test execution data, via your own OpenTelemetry exporter configuration, into observability backends (e.g. Jaeger, Prometheus, Grafana).
- **Standards-based**: leverages the OpenTelemetry .NET SDK so that data is sent only to the telemetry exporters and endpoints that you configure.

> Note: `AddOpenTelemetryProvider` does **not** register any instrumentation or exporter by default. To actually collect MTP telemetry you must, from the `withTracing` / `withMetrics` delegates:
>
> - call `AddTestingPlatformInstrumentation()` on both the `TracerProviderBuilder` and the `MeterProviderBuilder` to subscribe to the Microsoft Testing Platform source/meter, and
> - register at least one exporter (for example `AddOtlpExporter`, `AddConsoleExporter`, or a vendor-specific exporter).
>
> Without instrumentation, no MTP activities or metrics are collected; without an exporter, collected telemetry is not emitted anywhere.
>
> Use `AddOpenTelemetryProviderFromEnvironment()` instead if you want all of that configured for you from the standard `OTEL_*` variables. It only installs the instrumentation when an exporter is actually configured (via `OTEL_TRACES_EXPORTER` / `OTEL_METRICS_EXPORTER` / `OTEL_EXPORTER_OTLP_ENDPOINT`) or when you pass a configuration delegate, so leaving it in `Program.cs` unconditionally costs nothing on machines that do not opt in.

### Use an application-owned OpenTelemetry provider

When the test application already configures OpenTelemetry through Aspire ServiceDefaults, `OpenTelemetry.Extensions.Hosting`, or another application-level composition root, use `Microsoft.Testing.Extensions.Hosting` to preserve that ownership while MTP runs:

```dotnetcli
dotnet add package Microsoft.Testing.Extensions.Hosting
dotnet add package Microsoft.Extensions.Hosting
```

```csharp
HostApplicationBuilder hostBuilder = Host.CreateApplicationBuilder(args);

hostBuilder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource
        .AddService("MyTestApplication")
        .AddTestingPlatformTestResource()
        .AddTestingPlatformCIResource())
    .WithTracing(tracing => tracing.AddTestingPlatformInstrumentation())
    .WithMetrics(metrics => metrics.AddTestingPlatformInstrumentation());

using IHost host = hostBuilder.Build();
return await host.RunTestingPlatformAsync(args, testBuilder =>
{
    // Register the test framework here.
    testBuilder.AddTestingPlatformDiagnostics();
});
```

`AddTestingPlatformDiagnostics()` does not build, configure, flush, or dispose a `TracerProvider` or `MeterProvider`. The application keeps full ownership of those providers and their exporters. The older `AddOpenTelemetryProvider()` and `AddOpenTelemetryProviderFromEnvironment()` helpers remain available as standalone convenience paths when the test application wants MTP to own the provider lifetime.

For an MSBuild-generated hosted entry point, set:

```xml
<PropertyGroup>
  <TestingPlatformHostFactory>Contoso.Tests.TestHost.CreateHost</TestingPlatformHostFactory>
  <TestingPlatformOpenTelemetryMode>HostOwned</TestingPlatformOpenTelemetryMode>
</PropertyGroup>
```

`HostOwned` contributes one generated builder hook that calls only `AddTestingPlatformDiagnostics()`. It does not create providers or exporters and does not replace the host's `service.name`, host, OS, or process resource identity.

The focused resource helpers are recommended when Aspire ServiceDefaults, `HostApplicationBuilder`, or another application-level composition root already owns `service.*`, `host.*`, `os.*`, and `process.*`. Use `AddTestingPlatformResource()` only when the test application wants the extension to configure that complete standalone resource identity.

See the complete [`HostApplicationBuilder` sample](../../../samples/public/MTPOTel).
Native MSTest uses one MTP-owned activity for each test execution. MSTest makes that activity current only while the
test's constructor, test initialization, test method, cleanup, and custom `TestMethodAttribute` code execute, so
automatic `HttpClient`, SQL, Entity Framework, WCF, and custom activities become children of the test activity. MTP
then adds the reported result attributes, status, output, artifacts, and timing to that same activity and stops it
with the execution-end timestamp recorded by MSTest. The asynchronous result queue therefore does not inflate the
test duration, and no duplicate `MSTest.TestMethod` plus MTP result spans are emitted.

MSTest also emits a non-ambient `MSTest.TestAttempt` child span for each invocation, including individual data rows
and in-process retries. These spans do not change the parent of automatic or custom activities. They have no
`test.case.id` and do not count as additional test results. A skip that never invokes the test has no attempt span.

| Attempt span attribute | Meaning |
| --- | --- |
| `test.case.attempt.id` | The invocation's `TestContext.TestAttemptId` GUID, formatted as a string. |
| `test.case.name` | The invocation's display name, or the method name if no display name is set. |
| `test.case.retry.attempt` | One-based MSTest in-process attempt number. It does not count MTP retry-extension host restarts. |
| `test.case.attempt.outcome` | Raw MSTest outcome (for example, `Failed`, `Passed`, or `Timeout`), when the invocation returns a result. The canonical span still represents the reported outcome. |

Use the exported span timestamps to find attempts that overlapped without writing a separate timeline file.
Overlap does not prove interference. These spans describe execution from the adapter's perspective: a timeout span
can end while user code is still running, and a crash or hang can prevent a span from completing or being exported.

Frameworks that do not participate in this internal execution-lease integration keep the existing compatibility
behavior demonstrated by the sample: the framework's execution activity and MTP's test-result activity remain
siblings under `TestFramework`, and the result activity carries an `ActivityLink` to the activity that was current
when the framework published the in-progress update. MTP never reparents an asynchronously consumed result to
whatever activity happens to be current on the message-bus thread.

## Emitted metrics

| Instrument | Type | Unit | Description |
| --- | --- | --- | --- |
| `test.case.duration` | Histogram | `s` | Duration of a single test case, dimensioned by `test.case.result.status` and `test.suite.name`. |
| `test.case.result.count` | Counter | `{test}` | Number of test cases, dimensioned by `test.case.result.status` and `test.suite.name`. |
| `test.case.active` | UpDownCounter | `{test}` | Test cases currently running. |
| `test.run.duration` | Histogram | `s` | Duration of the whole run, dimensioned by `test.run.result.status` and `test.run.exit_code`. |
| `test.case.retry.count` | Counter | `{test}` | Test cases scheduled for a retry attempt (requires `Microsoft.Testing.Extensions.Retry`). |

Metric dimensions are deliberately kept low-cardinality. Unbounded values such as the per-run test counts are set on
the root span (`test.run.total`, `test.run.failed`, `test.run.skipped`) rather than used as metric dimensions.
Span durations are reported in milliseconds under `test.case.duration_ms`, distinct from the seconds-valued
`test.case.duration` metric.

### Opt-in test host resource metrics

Set `TESTINGPLATFORM_OTEL_PROCESS_METRICS=1` before the test application activates MTP diagnostics to register
the following instruments on the same meter. A metrics listener or an OpenTelemetry metrics provider subscribed
to `Microsoft.Testing.Platform` is required; configure an exporter to persist or send the measurements. This
setting alone does not configure an exporter or change test scheduling.

| Instrument | Type | Unit | Description |
| --- | --- | --- | --- |
| `test.host.process.cpu.time` | Observable counter | `s` | Cumulative CPU time consumed by the test host. |
| `test.host.process.cpu.logical_count` | Observable gauge | `{cpu}` | Logical processor count available to the process as reported by `Environment.ProcessorCount`. |
| `test.host.process.memory.working_set` | Observable gauge | `By` | Current process working set. |
| `test.host.process.memory.private` | Observable gauge | `By` | Current process private memory size. |

These are measurements of **this test-host process only**: child processes, other test modules, and machine-wide
CPU or memory pressure are not included. Derive average CPU usage over a time interval from the difference
between successive CPU-time readings divided by elapsed time; dividing again by the logical count gives a
capacity-relative estimate. The logical count is .NET's process-available count, not a measurement of machine
load or necessarily an exact representation of fractional CPU quotas. Memory readings are instantaneous, not
peaks; sampling frequency and missed peaks depend on the metrics reader. Process memory semantics vary by OS.
Short runs may produce only a final reading, which is not sufficient to calculate a CPU rate.
Every point carries `process.pid` and `test.host.process.instance_id` dimensions. The instance ID distinguishes
separately initialized hosts even when their other resource attributes match or an OS process ID is reused.

MTP 3 no longer emits the legacy `tests.*` instruments, old test-attribute aliases,
`Extension.*`, `SessionUid`, or `RequestType` tags. In particular, migrate
`tests.duration` millisecond samples to `test.case.duration` seconds by dividing
by 1000, and migrate `test.result=passed` / `failed` to
`test.case.result.status=pass` / `fail`. Discovery counts, cumulative start counts,
unknown-state notification counts, source end lines, and extension descriptions
have no exact canonical replacement. See the [complete migration map](../../../docs/decisions/canonical-telemetry.md#migration-map)
for the remaining names and aggregation differences.

## Configuration

| Environment variable | Default | Meaning |
| --- | --- | --- |
| `TRACEPARENT` / `TRACESTATE` | unset | W3C trace context to nest the run under when no activity is already current in the test process. |
| `TESTINGPLATFORM_OTEL_CAPTURE_TEST_OUTPUT` | `1` | Attach captured stdout/stderr to test spans. Set to `0` when the output can contain secrets. |
| `TESTINGPLATFORM_OTEL_ATTRIBUTE_VALUE_LENGTH_LIMIT` | `8192` | Maximum characters kept for a single captured output, explanation, or exception string attribute. |
| `TESTINGPLATFORM_OTEL_PROCESS_METRICS` | unset | Set to `1` to register current test-host process resource instruments. |
| `OTEL_SDK_DISABLED`, `OTEL_SERVICE_NAME`, `OTEL_EXPORTER_OTLP_ENDPOINT`, `OTEL_TRACES_EXPORTER`, `OTEL_METRICS_EXPORTER` | unset | Standard OpenTelemetry variables honored by `AddOpenTelemetryProviderFromEnvironment`. |

`TESTINGPLATFORM_OTEL_EMIT_LEGACY_ATTRIBUTES` is retired and ignored in MTP 3;
setting it to `1` does not restore legacy output.

## Data exported and controlling sensitive values

Telemetry is only ever sent to the exporters and endpoints **you** configure — nothing leaves the process unless you register an exporter (directly, or via `AddOpenTelemetryProviderFromEnvironment` and the `OTEL_*` variables). Once an exporter is configured, the following attributes can carry environment-specific or sensitive values, so review them against your exporter's destination:

| Attribute | Carries | Control |
| --- | --- | --- |
| `test.case.name` | The test's framework-provided display name, which for parameterized or data-driven tests can embed argument values or other user data. Exported verbatim (not truncated). | Emitted for every test. |
| `test.case.id` / `test.case.parent.id` | The framework-provided test UID(s), which can embed parameter values. Exported verbatim (not truncated). | `test.case.id` is emitted for every test; `test.case.parent.id` is emitted when the test has a parent. |
| `test.step.<id>.description` | Per-step descriptions supplied by the framework. Exported verbatim (not truncated). | Emitted whenever a test reports step timings. |
| `code.file.path`, `code.line.number` | Absolute source file path of the test — reveals machine and repository layout. Exported verbatim (not truncated). | On by default whenever a test reports a file location. |
| `test.artifact.file[N].path` | Absolute path of each file artifact a test attaches (dumps, logs, screenshots). Exported verbatim (not truncated). | Emitted whenever a test produces file artifacts. |
| `test.output.stdout` / `test.output.stderr` | Captured standard output and error of the test, which routinely contains secrets or environment data. | Off when `TESTINGPLATFORM_OTEL_CAPTURE_TEST_OUTPUT=0`; truncated to `TESTINGPLATFORM_OTEL_ATTRIBUTE_VALUE_LENGTH_LIMIT`. |
| `code.stacktrace`, `test.case.result.explanation`, the `exception` span event (`exception.type` / `exception.message` / `exception.stacktrace`), and the span status description | Exception message and stack-trace text. | Truncated to `TESTINGPLATFORM_OTEL_ATTRIBUTE_VALUE_LENGTH_LIMIT`. |
| `test.metadata.*` | Framework-supplied trait/metadata values, exported verbatim (not truncated). | Emitted whenever a test carries metadata. |
| Resource `vcs.repository.url.full`, plus the other resource attributes (`host.name`, `os.description`, and in CI the `cicd.*` / `vcs.*` pipeline, branch and commit — see *Composable resource attributes* above) | The machine, OS and CI provenance attached to every span and metric point. | User-info credentials in the repository URL (`https://user:token@host/...`) are stripped before export. |

Only the captured output, the result explanation and the exception message and stack trace are truncated to `TESTINGPLATFORM_OTEL_ATTRIBUTE_VALUE_LENGTH_LIMIT` (8192 characters by default); all other listed values are exported verbatim unless the Control column notes otherwise, so truncation is a size guard rather than redaction. Set `TESTINGPLATFORM_OTEL_CAPTURE_TEST_OUTPUT=0` on any job whose test output can contain secrets, and prefer sending telemetry to a backend you control.

## Documentation

For this extension, see <https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-open-telemetry>.

For comprehensive documentation, see <https://aka.ms/testingplatform>.

## Feedback & contributing

Microsoft.Testing.Platform is an open source project. Provide feedback or report issues in the [microsoft/testfx](https://github.com/microsoft/testfx/issues) GitHub repository.
