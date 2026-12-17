// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Azure.Monitor.OpenTelemetry.Exporter;

using Microsoft.Extensions.Logging;
using Microsoft.Testing.Platform.Telemetry;

using OpenTelemetry.Resources;

namespace Microsoft.Testing.Extensions.Telemetry;

/// <summary>
/// Sends the product telemetry through a private OpenTelemetry logging pipeline exported to Azure Monitor.
/// </summary>
/// <remarks>
/// The pipeline is private to this client: it uses its own logger factory and never registers an
/// <see cref="System.Diagnostics.ActivitySource"/> or <see cref="System.Diagnostics.Metrics.Meter"/>,
/// so user-configured OpenTelemetry pipelines cannot observe these events.
/// </remarks>
internal sealed class OpenTelemetryTelemetryClient : ITelemetryClient
{
    // Attribute names understood by the Azure Monitor exporter (see its LogsHelper).
    internal const string CustomEventNameAttribute = "microsoft.custom_event.name";
    internal const string SessionIdAttribute = "microsoft.session.id";
    internal const string DeviceOsVersionAttribute = "ai.device.osVersion";

    private const string ServiceName = "Microsoft.Testing.Platform";
    private const string EnableStatsbeatPropertyName = "EnableStatsbeat";

    private static readonly string ProductConnectionStringPrefix = $"MtpProductTelemetry={Guid.NewGuid():N};";

    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly string? _currentSessionId;
    private readonly string _osVersion;

    public OpenTelemetryTelemetryClient(string connectionString, string? currentSessionId, string osVersion)
    {
        _currentSessionId = currentSessionId;
        _osVersion = osVersion;
        _loggerFactory = LoggerFactory.Create(builder => builder.AddOpenTelemetry(options =>
        {
            // Without an explicit instance id, the exporter reports the machine host name as the role instance.
            options.SetResourceBuilder(ResourceBuilder.CreateEmpty().AddService(ServiceName, autoGenerateServiceInstanceId: true));
            options.AddAzureMonitorLogExporter(exporterOptions =>
            {
                // Azure Monitor caches transmitters by the raw string but ignores unknown fields when parsing
                // the destination. Keep the product options private even when the customer uses that destination.
                exporterOptions.ConnectionString = ProductConnectionStringPrefix + connectionString;
                exporterOptions.DisableOfflineStorage = true;
                exporterOptions.EnableLiveMetrics = false;
                exporterOptions.EnableStandardMetrics = false;
                exporterOptions.EnablePerformanceCounters = false;
                exporterOptions.EnableTraceBasedLogsSampler = false;
                DisableStatsbeat(exporterOptions);
            });
        }));
        _logger = _loggerFactory.CreateLogger(ServiceName);
    }

    public void TrackEvent(string eventName, Dictionary<string, string> properties, Dictionary<string, double> metrics)
    {
        var attributes = new List<KeyValuePair<string, object?>>(properties.Count + metrics.Count + 3)
        {
            new(CustomEventNameAttribute, eventName),
            new(DeviceOsVersionAttribute, _osVersion),
        };

        if (_currentSessionId is not null)
        {
            attributes.Add(new(SessionIdAttribute, _currentSessionId));
        }

        foreach (KeyValuePair<string, string> property in properties)
        {
            // Let readers tell this exporter's schema apart from Application Insights events.
            attributes.Add(property.Key == TelemetryProperties.VersionPropertyName
                ? new(property.Key, TelemetryProperties.OpenTelemetryVersionValue)
                : new(property.Key, property.Value));
        }

        // The exporter does not populate customMeasurements for log-based events, so metrics are sent as properties.
        foreach (KeyValuePair<string, double> metric in metrics)
        {
            attributes.Add(new(metric.Key, metric.Value.ToString("R", CultureInfo.InvariantCulture)));
        }

        // Log records capture the ambient trace context. Clear it so product telemetry is never correlated
        // with spans created by the user's code or by the user-facing OpenTelemetry extension.
        Activity? ambientActivity = Activity.Current;
        Activity.Current = null;
        try
        {
            _logger.Log(LogLevel.Information, default, attributes, null, static (_, _) => string.Empty);
        }
        finally
        {
            Activity.Current = ambientActivity;
        }
    }

    // Flush is called once when the telemetry provider shuts down; disposing the factory drains and
    // shuts down the OpenTelemetry pipeline.
    public void Flush()
        => _loggerFactory.Dispose();

    // Statsbeat is a separate exporter-health metrics pipeline with its own destination. The exporter
    // exposes only a process-wide opt-out, which would also affect customer exporters, so disable it on
    // this product exporter's options. Fail closed if a newer exporter no longer has this option.
    private static void DisableStatsbeat(AzureMonitorExporterOptions options)
    {
        PropertyInfo? property = typeof(AzureMonitorExporterOptions).GetProperty(EnableStatsbeatPropertyName, BindingFlags.Instance | BindingFlags.NonPublic);
        if (property is null || property.PropertyType != typeof(bool) || !property.CanWrite)
        {
            throw new InvalidOperationException($"Cannot disable Azure Monitor Statsbeat: '{nameof(AzureMonitorExporterOptions)}.{EnableStatsbeatPropertyName}' is unavailable.");
        }

        property.SetValue(options, false);
    }
}
