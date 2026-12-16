# MTP product telemetry export

## Contract and decision

Core MTP and participating frameworks produce product events. The test host exports them through `Microsoft.Testing.Extensions.Telemetry` for direct runs and `dotnet test`; the SDK does not export MTP events. The product OpenTelemetry pipeline is independent of the customer-configurable OpenTelemetry extension. Application Insights remains the default; `TESTINGPLATFORM_TELEMETRY_CLIENT=otel` selects OpenTelemetry.

JSON-RPC server mode leaves export to the client. Capture `testhostbuilt` at build completion but forward it once via `telemetry/update` after a successful `initialize` response. Preserve the existing MTP opt-out for this event and existing runtime notification routing. If initialization never succeeds, do not export the pending event directly. The resulting server startup counts represent initialized sessions, not all attempted launches.

## Research and alternatives

- The original split routed runtime server events to the client but sent `testhostbuilt` directly before the transport existed. Keeping that split would leave a server-mode dependency on the product exporter.
- The draft tried a server-side tee. Direct export from within the IDE risks double-counting and introduces a second consent path. Removing the tee preserves client ownership. A unified dashboard should normalize the existing host streams downstream rather than adding a second sender.
- The Azure Monitor OpenTelemetry log exporter maps numeric measurements to string properties, not Application Insights numeric measures. Keep the existing default until consumers can read both. Do not silently change the dashboard contract.

## Validation and rollout

Validate packages built from the PR against `main` before any downstream enablement. Exercise a packed `net10.0` MTP/MSTest host directly, through the real repository-pinned .NET SDK, and over JSON-RPC. Use separate session IDs for Kusto correlation and verify event names, counts and measurement representation in `DotNetCli.RawEventsNetCli`. For JSON-RPC, check response/notification order, original timings, opt-out and no initialization. The IDE client's ingestion and dashboard mapping are separate checks; a protocol client does not stand in for the Visual Studio or VS Code exporter. No servicing/backport or default switch is proposed.
