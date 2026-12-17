// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;

using Azure.Monitor.OpenTelemetry.Exporter;

using Microsoft.Testing.Extensions.OpenTelemetry;
using Microsoft.Testing.Extensions.Telemetry;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Telemetry;

using Moq;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class OpenTelemetryTelemetryClientTests
{
    private const string InstrumentationKey = "00000000-0000-0000-0000-000000000001";

    [TestMethod]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    public void TrackEvent_ThenFlush_SendsCustomEventEnvelopeWithoutAmbientTraceContext()
    {
        using var sdk = new EnabledOpenTelemetrySdkScope();
        using var capture = new IngestionCapture();
        var client = new OpenTelemetryTelemetryClient(capture.ConnectionString, "session-1", "os-1");

        using var ambient = new Activity("user-activity");
        ambient.Start();
        client.TrackEvent(
            "dotnet/testingplatform/myevent",
            new Dictionary<string, string> { ["prop"] = "value", [TelemetryProperties.VersionPropertyName] = TelemetryProperties.VersionValue },
            new Dictionary<string, double> { ["metric"] = 1.5 });
        Assert.AreSame(ambient, Activity.Current);
        ambient.Stop();

        client.Flush();

        JsonElement envelope = Assert.ContainsSingle(capture.Envelopes);
        Assert.AreEqual("Event", envelope.GetProperty("name").GetString());
        Assert.AreEqual(InstrumentationKey, envelope.GetProperty("iKey").GetString());

        JsonElement tags = envelope.GetProperty("tags");
        Assert.AreEqual("session-1", tags.GetProperty("ai.session.id").GetString());
        Assert.AreEqual("os-1", tags.GetProperty("ai.device.osVersion").GetString());
        Assert.AreEqual("Microsoft.Testing.Platform", tags.GetProperty("ai.cloud.role").GetString());
        Assert.AreNotEqual(Dns.GetHostName(), tags.GetProperty("ai.cloud.roleInstance").GetString());
        Assert.IsFalse(tags.TryGetProperty("ai.operation.id", out _), "Product telemetry must not be correlated with the ambient activity.");

        JsonElement baseData = envelope.GetProperty("data").GetProperty("baseData");
        Assert.AreEqual("dotnet/testingplatform/myevent", baseData.GetProperty("name").GetString());
        var properties = baseData.GetProperty("properties").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());
        // The exporter always adds the logger category; metrics are sent as invariant strings because log-based events have no measurements.
        // The schema version identifies those string metrics.
        Assert.AreEqual(
            "CategoryName=Microsoft.Testing.Platform;metric=1.5;prop=value;telemetry version=21",
            string.Join(";", properties.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}")));
        Assert.IsFalse(baseData.TryGetProperty("measurements", out JsonElement measurements) && measurements.EnumerateObject().Any());
    }

    [TestMethod]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    public void TrackEvent_WithNullSessionId_DoesNotSendSessionTag()
    {
        using var sdk = new EnabledOpenTelemetrySdkScope();
        using var capture = new IngestionCapture();
        var client = new OpenTelemetryTelemetryClient(capture.ConnectionString, null, "os-1");

        client.TrackEvent("evt", [], []);
        client.Flush();

        JsonElement envelope = Assert.ContainsSingle(capture.Envelopes);
        Assert.IsFalse(envelope.GetProperty("tags").TryGetProperty("ai.session.id", out _));
    }

    [TestMethod]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    public void Flush_DoesNotSendAzureMonitorStatsbeat()
    {
        using var capture = new IngestionCapture();
        using var statsbeat = new IngestionCapture();

        // Route Statsbeat to a local receiver and export it every second. Give a regression time to deliver
        // under load: Statsbeat's shutdown export runs in the background, so Flush alone does not wait for it.
        using (new EnvironmentVariableScope(
            (OpenTelemetryEnvironmentVariables.SdkDisabled, "false"),
            ("APPLICATIONINSIGHTS_STATSBEAT_DISABLED", null),
            ("APPLICATIONINSIGHTS_SDKSTATS_DISABLED_ALL", null),
            ("APPLICATIONINSIGHTS_STATS_CONNECTION_STRING", statsbeat.ConnectionString),
            ("APPLICATIONINSIGHTS_STATS_SHORT_EXPORT_INTERVAL", "1"),
            ("APPLICATIONINSIGHTS_STATS_LONG_EXPORT_INTERVAL", "1")))
        {
            var client = new OpenTelemetryTelemetryClient(capture.ConnectionString, "session-1", "os-1");

            // Statsbeat throttles a static meter shared by every exporter in the process, so earlier tests can
            // suppress its HTTP output. Also check the exporter's shared transmitter, which owns any Statsbeat instance.
            Assert.IsNull(Assert.ContainsSingle(GetTransmitterStats(capture.ConnectionString)).Statsbeat);
            client.TrackEvent("evt", [], []);
            SpinWait.SpinUntil(
                () =>
                {
                    lock (statsbeat.Envelopes)
                    {
                        return statsbeat.Envelopes.Count > 0;
                    }
                },
                TimeSpan.FromSeconds(5));
            client.Flush();
        }

        Assert.AreEqual("evt", Assert.ContainsSingle(capture.Envelopes).GetProperty("data").GetProperty("baseData").GetProperty("name").GetString());
        Assert.IsEmpty(statsbeat.Envelopes);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    public void ProductExporter_DoesNotShareCustomerTransmitter(bool customerFirst)
    {
        using var capture = new IngestionCapture();
        using var statsbeat = new IngestionCapture();
        using var sdk = new EnvironmentVariableScope(
            (OpenTelemetryEnvironmentVariables.SdkDisabled, "false"),
            ("APPLICATIONINSIGHTS_STATSBEAT_DISABLED", null),
            ("APPLICATIONINSIGHTS_SDKSTATS_DISABLED_ALL", null),
            ("APPLICATIONINSIGHTS_STATS_CONNECTION_STRING", statsbeat.ConnectionString));

        var customerOptions = new AzureMonitorExporterOptions
        {
            ConnectionString = capture.ConnectionString,
            DisableOfflineStorage = true,
        };
        using AzureMonitorLogExporter? firstExporter = customerFirst ? new AzureMonitorLogExporter(customerOptions) : null;
        var product = new OpenTelemetryTelemetryClient(capture.ConnectionString, "product", "os");
        try
        {
            using AzureMonitorLogExporter? secondExporter = customerFirst ? null : new AzureMonitorLogExporter(customerOptions);
            (bool Customer, object? Statsbeat)[] transmitters = GetTransmitterStats(capture.ConnectionString);
            Assert.HasCount(2, transmitters, "Product and customer exporters must not share a transmitter.");
            _ = Assert.ContainsSingle(transmitters.Where(t => t.Customer));
            Assert.IsNull(Assert.ContainsSingle(transmitters.Where(t => !t.Customer)).Statsbeat);
            product.TrackEvent("product-event", [], []);
        }
        finally
        {
            product.Flush();
        }

        JsonElement envelope = Assert.ContainsSingle(capture.Envelopes);
        Assert.AreEqual(InstrumentationKey, envelope.GetProperty("iKey").GetString());
        Assert.AreEqual("product-event", envelope.GetProperty("data").GetProperty("baseData").GetProperty("name").GetString());
    }

    private static (bool Customer, object? Statsbeat)[] GetTransmitterStats(string connectionString)
    {
        const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        Type factoryType = typeof(AzureMonitorExporterOptions).Assembly.GetType("Azure.Monitor.OpenTelemetry.Exporter.Internals.TransmitterFactory", throwOnError: true)!;
        object factory = factoryType.GetField("Instance", BindingFlags.Static | BindingFlags.Public)!.GetValue(null)!;
        var transmitters = (IDictionary)factoryType.GetField("_transmitters", NonPublicInstance)!.GetValue(factory)!;
        lock (factoryType.GetField("_lockObj", NonPublicInstance)!.GetValue(factory)!)
        {
            List<(bool Customer, object? Statsbeat)> result = [];
            foreach (string key in transmitters.Keys)
            {
                if (key.EndsWith(connectionString, StringComparison.Ordinal))
                {
                    object transmitter = transmitters[key]!;
                    result.Add((key == connectionString, transmitter.GetType().GetField("_statsbeat", NonPublicInstance)!.GetValue(transmitter)));
                }
            }

            return [.. result];
        }
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("AppInsights")]
    public void CreateTelemetryClientFactory_UsesOpenTelemetryWithoutAnOptIn(string? clientSelection)
    {
        Mock<IEnvironment> environment = new();
        environment.Setup(e => e.GetEnvironmentVariable("TESTINGPLATFORM_TELEMETRY_CLIENT")).Returns(clientSelection);

        ITelemetryClientFactory factory = AppInsightsTelemetryProviderExtensions.CreateTelemetryClientFactory(environment.Object);

        Assert.IsInstanceOfType<OpenTelemetryTelemetryClientFactory>(factory);
    }

    private sealed class EnabledOpenTelemetrySdkScope : IDisposable
    {
        // A Statsbeat destination stops Statsbeat construction from failing on the unrecognized local region, which
        // would leave process-wide exporter state that hides a Statsbeat regression from later tests in this process.
        private readonly EnvironmentVariableScope _scope = new(
            (OpenTelemetryEnvironmentVariables.SdkDisabled, "false"),
            ("APPLICATIONINSIGHTS_STATS_CONNECTION_STRING", $"InstrumentationKey={InstrumentationKey};IngestionEndpoint=http://localhost:9/"));

        public void Dispose()
            => _scope.Dispose();
    }

    private sealed class EnvironmentVariableScope : IDisposable
    {
        private readonly (string Name, string? Value)[] _previousValues;

        public EnvironmentVariableScope(params (string Name, string? Value)[] values)
        {
            _previousValues = [.. values.Select(v => (v.Name, Environment.GetEnvironmentVariable(v.Name)))];
            foreach ((string name, string? value) in values)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }

        public void Dispose()
        {
            foreach ((string name, string? value) in _previousValues)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    private sealed class IngestionCapture : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly Task _loop;

        public IngestionCapture()
        {
            (_listener, string endpoint) = StartListener();
            ConnectionString = $"InstrumentationKey={InstrumentationKey};IngestionEndpoint={endpoint}";
            _loop = Task.Run(ListenAsync);
        }

        public string ConnectionString { get; }

        public List<JsonElement> Envelopes { get; } = [];

        public void Dispose()
        {
            _listener.Close();
            if (!_loop.Wait(TimeSpan.FromSeconds(5)))
            {
                throw new TimeoutException("The telemetry capture listener did not stop.");
            }
        }

        private static (HttpListener Listener, string Endpoint) StartListener()
        {
            const int MaxAttempts = 5;
            const int ErrorSharingViolation = 32;
            for (int attempt = 1; ; attempt++)
            {
                string endpoint = $"http://localhost:{GetFreePort()}/";
                var listener = new HttpListener();
                try
                {
                    listener.Prefixes.Add(endpoint);
                    listener.Start();
                    return (listener, endpoint);
                }
                catch (HttpListenerException ex) when (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && ex.NativeErrorCode == ErrorSharingViolation && attempt < MaxAttempts)
                {
                    // HTTP.sys can acquire a port between the TCP probe and prefix registration.
                }
                finally
                {
                    if (!listener.IsListening)
                    {
                        listener.Close();
                    }
                }
            }
        }

        private static int GetFreePort()
        {
            var tcpListener = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                tcpListener.Start();
                return ((IPEndPoint)tcpListener.LocalEndpoint).Port;
            }
            finally
            {
                tcpListener.Stop();
            }
        }

        private async Task ListenAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }

                Stream body = context.Request.InputStream;
                if (string.Equals(context.Request.Headers["Content-Encoding"], "gzip", StringComparison.OrdinalIgnoreCase))
                {
                    body = new GZipStream(body, CompressionMode.Decompress);
                }

                string payload;
                using (var reader = new StreamReader(body))
                {
                    payload = await reader.ReadToEndAsync().ConfigureAwait(false);
                }

                string[] lines = payload.Split(['\n'], StringSplitOptions.RemoveEmptyEntries);
                lock (Envelopes)
                {
                    foreach (string line in lines)
                    {
                        Envelopes.Add(JsonDocument.Parse(line).RootElement.Clone());
                    }
                }

                byte[] response = Encoding.UTF8.GetBytes($$"""{"itemsReceived":{{lines.Length}},"itemsAccepted":{{lines.Length}},"errors":[]}""");
                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/json";
                await context.Response.OutputStream.WriteAsync(response, 0, response.Length).ConfigureAwait(false);
                context.Response.Close();
            }
        }
    }
}
