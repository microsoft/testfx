// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Hosts;
using Microsoft.Testing.Platform.ServerMode;
using Microsoft.Testing.Platform.Telemetry;

using Moq;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
public sealed class ServerTelemetryTests : IDisposable
{
    private readonly ServerTelemetry _serverTelemetry;
    private readonly Mock<IServerTestHost> _serverTestHost = new();

    public ServerTelemetryTests()
        => _serverTelemetry = new(_serverTestHost.Object);

    public void Dispose()
        => _serverTelemetry.Dispose();

    [TestMethod]
    public async Task LogEvent_ForDiscovery()
    {
        Dictionary<string, object> metadata = new()
        {
            [TelemetryProperties.RequestProperties.TotalDiscoveredTestsPropertyName] = 1L,
            [TelemetryProperties.RequestProperties.IsFilterEnabledPropertyName] = TelemetryProperties.False,
        };

        await _serverTelemetry.LogEventAsync(TelemetryEvents.TestsDiscoveryEventName, metadata, CancellationToken.None);
        _serverTestHost.Verify(s => s.SendTelemetryEventUpdateAsync(new TelemetryEventArgs(TelemetryEvents.TestsDiscoveryEventName, metadata), CancellationToken.None));
    }

    [TestMethod]
    public async Task LogEvent_ForRun()
    {
        Dictionary<string, object> metadata = new()
        {
            [TelemetryProperties.RequestProperties.TotalRanTestsPropertyName] = 2L,
            [TelemetryProperties.RequestProperties.TotalFailedTestsPropertyName] = 1L,
            [TelemetryProperties.RequestProperties.IsFilterEnabledPropertyName] = TelemetryProperties.True,
        };

        await _serverTelemetry.LogEventAsync(TelemetryEvents.TestsRunEventName, metadata, CancellationToken.None);
        _serverTestHost.Verify(s => s.SendTelemetryEventUpdateAsync(new TelemetryEventArgs(TelemetryEvents.TestsRunEventName, metadata), CancellationToken.None));
    }

    [TestMethod]
    public async Task LogEvent_WithProductCollectorAndVisualStudioClient_TeesEventWithClientIdentity()
    {
        RecordingTelemetryCollector productCollector = new();
        ServerTelemetry serverTelemetry = new(_serverTestHost.Object, productCollector, () => new TestHost.ClientInfo(TestHost.WellKnownClients.VisualStudio, "17.14.0"));
        Dictionary<string, object> metadata = new() { [TelemetryProperties.RequestProperties.TotalRanTestsPropertyName] = 2L };

        await serverTelemetry.LogEventAsync(TelemetryEvents.TestsRunEventName, metadata, CancellationToken.None);

        (string eventName, IDictionary<string, object> productParams) = productCollector.Events.Single();
        Assert.AreEqual(TelemetryEvents.TestsRunEventName, eventName);
        Assert.HasCount(3, productParams);
        Assert.AreEqual(2L, productParams[TelemetryProperties.RequestProperties.TotalRanTestsPropertyName]);
        Assert.AreEqual(TestHost.WellKnownClients.VisualStudio, productParams[TelemetryProperties.HostProperties.ClientNamePropertyName]);
        Assert.AreEqual("17.14.0", productParams[TelemetryProperties.HostProperties.ClientVersionPropertyName]);

        // The client receives the original, unmodified payload.
        Assert.HasCount(1, metadata);
        _serverTestHost.Verify(s => s.SendTelemetryEventUpdateAsync(new TelemetryEventArgs(TelemetryEvents.TestsRunEventName, metadata), CancellationToken.None), Times.Once);
    }

    [TestMethod]
    public async Task LogEvent_WithUnknownClient_ReportsOtherWithoutVersion()
    {
        RecordingTelemetryCollector productCollector = new();
        ServerTelemetry serverTelemetry = new(_serverTestHost.Object, productCollector, () => new TestHost.ClientInfo("some-custom-client", "1.2.3"));

        await serverTelemetry.LogEventAsync(TelemetryEvents.TestsRunEventName, new Dictionary<string, object>(), CancellationToken.None);

        IDictionary<string, object> productParams = productCollector.Events.Single().Params;
        Assert.HasCount(1, productParams);
        Assert.AreEqual(ServerTelemetry.OtherClientName, productParams[TelemetryProperties.HostProperties.ClientNamePropertyName]);
    }

    [TestMethod]
    public async Task LogEvent_BeforeClientIsKnown_TeesEventWithoutClientIdentity()
    {
        RecordingTelemetryCollector productCollector = new();
        ServerTelemetry serverTelemetry = new(_serverTestHost.Object, productCollector, () => null);

        await serverTelemetry.LogEventAsync(TelemetryEvents.TestHostBuiltEventName, new Dictionary<string, object> { ["a"] = "b" }, CancellationToken.None);

        IDictionary<string, object> productParams = productCollector.Events.Single().Params;
        Assert.HasCount(1, productParams);
        Assert.AreEqual("b", productParams["a"]);
    }

    [TestMethod]
    public async Task LogProductEvent_DoesNotForwardToClient()
    {
        RecordingTelemetryCollector productCollector = new();
        ServerTelemetry serverTelemetry = new(_serverTestHost.Object, productCollector, getClient: null);

        await serverTelemetry.LogProductEventAsync(TelemetryEvents.ServerTestHostExitEventName, new Dictionary<string, object>(), CancellationToken.None);

        Assert.AreEqual(TelemetryEvents.ServerTestHostExitEventName, productCollector.Events.Single().EventName);
        _serverTestHost.Verify(s => s.SendTelemetryEventUpdateAsync(It.IsAny<TelemetryEventArgs>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public void Dispose_DisposesProductCollector()
    {
        RecordingTelemetryCollector productCollector = new();
        ServerTelemetry serverTelemetry = new(_serverTestHost.Object, productCollector, getClient: null);

        serverTelemetry.Dispose();

        Assert.IsTrue(productCollector.IsDisposed);
    }

    private sealed class RecordingTelemetryCollector : ITelemetryCollector, IDisposable
    {
        public List<(string EventName, IDictionary<string, object> Params)> Events { get; } = [];

        public bool IsDisposed { get; private set; }

        public Task LogEventAsync(string eventName, IDictionary<string, object> paramsMap, CancellationToken cancellationToken)
        {
            Events.Add((eventName, paramsMap));
            return Task.CompletedTask;
        }

        public void Dispose() => IsDisposed = true;
    }
}
