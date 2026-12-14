// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.Extensibility;

namespace Microsoft.Testing.Extensions.Telemetry;

internal sealed class AppInsightTelemetryClient : ITelemetryClient, IDisposable
{
    // Stamped on every event so dashboards can tell where numeric measurements live. Extensions built
    // on Microsoft.ApplicationInsights 2.x never emit it and report measurements in customMeasurements;
    // the platform's "telemetry version" cannot carry this because a newer platform may run with an
    // older telemetry extension.
    internal const string MeasurementsInDimensionsPropertyName = "measurements in dimensions";

    internal const string OtelSdkDisabledEnvVar = "OTEL_SDK_DISABLED";

    // Note: The InstrumentationKey should match the one of dotnet cli.
    private const string InstrumentationKey = "74cc1c9e-3e6e-4d05-b3fc-dde9101d0254";
    private const string TelemetryServiceEndpoint = "https://dc.services.visualstudio.com/";

    private readonly TelemetryConfiguration _telemetryConfiguration;
    private readonly TelemetryClient _telemetryClient;

    public AppInsightTelemetryClient(string? currentSessionId, string osVersion)
    {
        // Microsoft.ApplicationInsights 3.x writes the process-wide OTEL_SDK_DISABLED variable while
        // building its OpenTelemetry SDK, which would turn a caller's "true" into "false" for every
        // OpenTelemetry provider and child process created afterwards. Honor an explicit opt-out
        // before building (so the value is never flipped), then restore the caller's original value.
        string? originalOtelSdkDisabled = Environment.GetEnvironmentVariable(OtelSdkDisabledEnvVar);

        // CreateDefault shares a configuration that becomes immutable after the first client is created.
        _telemetryConfiguration = new()
        {
            ConnectionString = $"InstrumentationKey={InstrumentationKey};IngestionEndpoint={TelemetryServiceEndpoint}",
        };

        try
        {
            if (bool.TryParse(originalOtelSdkDisabled?.Trim(), out bool isOtelSdkDisabled) && isOtelSdkDisabled)
            {
                _telemetryConfiguration.DisableTelemetry = true;
            }

            _telemetryClient = new TelemetryClient(_telemetryConfiguration);
        }
        catch
        {
            _telemetryConfiguration.Dispose();
            throw;
        }
        finally
        {
            Environment.SetEnvironmentVariable(OtelSdkDisabledEnvVar, originalOtelSdkDisabled);
        }

        _telemetryClient.Context.Session.Id = currentSessionId;
        _telemetryClient.Context.Device.OperatingSystem = osVersion;
    }

    public void TrackEvent(string eventName, Dictionary<string, string> properties, Dictionary<string, double> metrics)
        => _telemetryClient.TrackEvent(eventName, CreateEventProperties(properties, metrics));

    // Microsoft.ApplicationInsights 3.x (an OpenTelemetry shim) removed the metrics parameter
    // from TrackEvent. Tracking metrics separately via TrackMetric() would emit uncorrelated
    // metric instruments that are neither enriched with this client's context (session/OS) nor
    // tied back to the event, and would additionally require every metric key to satisfy the
    // OpenTelemetry instrument-name syntax (no spaces, must start with a letter).
    //
    // Instead we fold the numeric measurements into the event's properties as invariant-culture
    // strings. This keeps a single correlated, context-enriched customEvent and imposes no naming
    // restrictions on the keys. Consumers read these values back with todouble(customDimensions[...]).
    internal static Dictionary<string, string> CreateEventProperties(Dictionary<string, string> properties, Dictionary<string, double> metrics)
    {
        var combinedProperties = new Dictionary<string, string>(properties)
        {
            [MeasurementsInDimensionsPropertyName] = "true",
        };
        foreach (KeyValuePair<string, double> metric in metrics)
        {
            combinedProperties[metric.Key] = metric.Value.ToString("R", CultureInfo.InvariantCulture);
        }

        return combinedProperties;
    }

    public void Flush()
        => _telemetryClient.Flush();

    public void Dispose()
        => _telemetryConfiguration.Dispose();
}
