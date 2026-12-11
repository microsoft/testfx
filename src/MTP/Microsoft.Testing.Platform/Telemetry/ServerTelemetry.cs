// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if NETCOREAPP
using Microsoft.Testing.Platform.Helpers;
#endif
using Microsoft.Testing.Platform.Hosts;
using Microsoft.Testing.Platform.ServerMode;

namespace Microsoft.Testing.Platform.Telemetry;

/// <summary>
/// Telemetry collector used in server (JSON-RPC) mode. Events are forwarded to the connected client
/// (protocol concern, e.g. VS telemetry) and, when product telemetry is enabled, also to the product
/// telemetry collector so that every host mode reports to the same backend.
/// </summary>
internal sealed class ServerTelemetry :
    ITelemetryCollector,
#if NETCOREAPP
    IAsyncDisposable,
#endif
    IDisposable
{
    internal const string OtherClientName = "other";

    private readonly IServerTestHost _serverTestHost;
    private readonly ITelemetryCollector? _productCollector;
    private readonly Func<TestHost.ClientInfo?>? _getClient;

    public ServerTelemetry(IServerTestHost serverTestHost)
        : this(serverTestHost, productCollector: null, getClient: null)
    {
    }

    public ServerTelemetry(IServerTestHost serverTestHost, ITelemetryCollector? productCollector, Func<TestHost.ClientInfo?>? getClient)
    {
        _serverTestHost = serverTestHost;
        _productCollector = productCollector;
        _getClient = getClient;
    }

    public async Task LogEventAsync(string eventName, IDictionary<string, object> paramsMap, CancellationToken cancellationToken)
    {
        // Product first: forwarding to the client can fail (e.g. connection closing) and must not lose the event.
        await LogProductEventAsync(eventName, paramsMap, cancellationToken).ConfigureAwait(false);

        TelemetryEventArgs logMessage = new(eventName, paramsMap);
        await _serverTestHost.SendTelemetryEventUpdateAsync(logMessage, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Logs an event only to the product telemetry collector (not forwarded to the client).
    /// </summary>
    public Task LogProductEventAsync(string eventName, IDictionary<string, object> paramsMap, CancellationToken cancellationToken)
    {
        if (_productCollector is null)
        {
            return Task.CompletedTask;
        }

#pragma warning disable IDE0028 // Collection expressions cannot copy a dictionary on netstandard2.0.
        Dictionary<string, object> productParams = new(paramsMap);
#pragma warning restore IDE0028
        if (_getClient?.Invoke() is { } client)
        {
            bool isKnownClient = IsKnownClient(client.Id);
            productParams[TelemetryProperties.HostProperties.ClientNamePropertyName] = isKnownClient ? client.Id : OtherClientName;
            // Even known clients supply their own version string. Only report its numeric components.
            if (isKnownClient && Version.TryParse(client.Version, out Version? version))
            {
                productParams[TelemetryProperties.HostProperties.ClientVersionPropertyName] = version.ToString();
            }
        }

        return _productCollector.LogEventAsync(eventName, productParams, cancellationToken);
    }

    // Client names are free-form strings sent by the client, only report the ones we know to avoid collecting arbitrary data.
    internal static bool IsKnownClient(string clientName)
        => clientName == TestHost.WellKnownClients.VisualStudio
        || clientName == TestHost.WellKnownClients.TestingPlatformConsole;

    // The product collector is replaced by this instance in the service provider, so we own its lifetime:
    // disposing it flushes pending events (short-lived server hosts would otherwise lose them).
    public void Dispose()
        => (_productCollector as IDisposable)?.Dispose();

#if NETCOREAPP
    public async ValueTask DisposeAsync()
    {
        if (_productCollector is not null)
        {
            await DisposeHelper.DisposeAsync(_productCollector).ConfigureAwait(false);
        }
    }
#endif
}
