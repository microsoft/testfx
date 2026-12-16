// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Extensions.Telemetry;

internal sealed class OpenTelemetryTelemetryClientFactory : ITelemetryClientFactory
{
    // Keep the .NET CLI instrumentation key. The regional endpoint avoids a cross-domain redirect
    // from the legacy global endpoint that the Azure Monitor exporter does not follow.
    internal const string DefaultConnectionString = "InstrumentationKey=74cc1c9e-3e6e-4d05-b3fc-dde9101d0254;IngestionEndpoint=https://southcentralus.in.applicationinsights.azure.com/";

    private readonly string _connectionString;

    public OpenTelemetryTelemetryClientFactory(string? connectionString = null)
        => _connectionString = connectionString ?? DefaultConnectionString;

    public ITelemetryClient Create(string? currentSessionId, string osVersion)
        => new OpenTelemetryTelemetryClient(_connectionString, currentSessionId, osVersion);
}
