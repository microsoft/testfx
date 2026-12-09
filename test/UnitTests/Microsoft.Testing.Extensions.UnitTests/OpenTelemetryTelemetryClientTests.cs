// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;

using Microsoft.Testing.Extensions.OpenTelemetry;
using Microsoft.Testing.Extensions.Telemetry;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.Services;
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
            new Dictionary<string, string> { ["prop"] = "value" },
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
        Assert.AreEqual(
            "CategoryName=Microsoft.Testing.Platform;metric=1.5;prop=value",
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
    public async Task JsonRpcCollector_FlushesExitEventAfterApplicationCancellation()
    {
        using var sdk = new EnabledOpenTelemetrySdkScope();
        using var capture = new IngestionCapture();
        using CancellationTokenSource cancellation = new();
        Mock<ITestApplicationCancellationTokenSource> appLifetime = new();
        appLifetime.SetupGet(s => s.CancellationToken).Returns(cancellation.Token);
        Mock<IEnvironment> environment = new();
        environment.SetupGet(e => e.OsVersion).Returns("test-os");
        environment.Setup(e => e.GetEnvironmentVariable(AppInsightsProvider.ConnectionStringEnvVar)).Returns(capture.ConnectionString);
        environment.Setup(e => e.GetEnvironmentVariable(AppInsightsProvider.TelemetryClientEnvVar)).Returns("otel");
        Mock<ICommandLineOptions> options = new();
        string[]? protocol = [PlatformCommandLineProvider.JsonRpcProtocolName];
        options.Setup(o => o.TryGetOptionArgumentList(PlatformCommandLineProvider.ServerOptionKey, out protocol)).Returns(true);
        options.Setup(o => o.IsOptionSet(PlatformCommandLineProvider.NoBannerOptionKey)).Returns(true);
        Mock<ILoggerFactory> loggerFactory = new();
        loggerFactory.Setup(f => f.CreateLogger(It.IsAny<string>())).Returns(new Mock<ILogger>().Object);
        ServiceProvider services = new();
        services.AddServices([appLifetime.Object, environment.Object, options.Object, loggerFactory.Object, new SystemTask(), new SystemClock(), new Mock<IConfiguration>().Object]);

        TestApplicationOptions applicationOptions = new() { EnableTelemetry = true };
        var builder = new TestApplicationBuilder(
            new ApplicationLoggingState(LogLevel.None, new CommandLineParseResult(null, [], [])),
            DateTimeOffset.UtcNow,
            applicationOptions,
            new Mock<IUnhandledExceptionsHandler>().Object,
            []);
        builder.AddAppInsightsTelemetryProvider();

        cancellation.Cancel();
        const string AbortedExitCode = "3";
        {
#if NETCOREAPP
            await using AppInsightsProvider collector =
#else
            using AppInsightsProvider collector =
#endif
                Assert.IsInstanceOfType<AppInsightsProvider>(
                    await ((TelemetryManager)builder.Telemetry).BuildTelemetryAsync(services, loggerFactory.Object, applicationOptions));
            await collector.LogEventAsync(
                TelemetryEvents.ServerTestHostExitEventName,
                new Dictionary<string, object> { [TelemetryProperties.HostProperties.ExitCodePropertyName] = AbortedExitCode },
                CancellationToken.None);
        }

        JsonElement payload = Assert.ContainsSingle(capture.Envelopes).GetProperty("data").GetProperty("baseData");
        Assert.AreEqual(TelemetryEvents.ServerTestHostExitEventName, payload.GetProperty("name").GetString());
        Assert.AreEqual(AbortedExitCode, payload.GetProperty("properties").GetProperty(TelemetryProperties.HostProperties.ExitCodePropertyName).GetString());
    }

    [TestMethod]
    [DataRow(null, typeof(OpenTelemetryTelemetryClientFactory))]
    [DataRow("otel", typeof(OpenTelemetryTelemetryClientFactory))]
    [DataRow("AppInsights", typeof(AppInsightTelemetryClientFactory))]
    public void CreateTelemetryClientFactory_SelectsClientFromEnvironment(string? clientSelection, Type expectedFactoryType)
    {
        Mock<IEnvironment> environment = new();
        environment.Setup(e => e.GetEnvironmentVariable(AppInsightsProvider.TelemetryClientEnvVar)).Returns(clientSelection);

        ITelemetryClientFactory factory = AppInsightsTelemetryProviderExtensions.CreateTelemetryClientFactory(environment.Object);

        Assert.AreEqual(expectedFactoryType, factory.GetType());
    }

    private sealed class EnabledOpenTelemetrySdkScope : IDisposable
    {
        private readonly string? _previousValue = Environment.GetEnvironmentVariable(OpenTelemetryEnvironmentVariables.SdkDisabled);

        public EnabledOpenTelemetrySdkScope()
            => Environment.SetEnvironmentVariable(OpenTelemetryEnvironmentVariables.SdkDisabled, "false");

        public void Dispose()
            => Environment.SetEnvironmentVariable(OpenTelemetryEnvironmentVariables.SdkDisabled, _previousValue);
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
