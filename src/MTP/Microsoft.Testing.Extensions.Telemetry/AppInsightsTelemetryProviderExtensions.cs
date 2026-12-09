// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.Telemetry;
using Microsoft.Testing.Extensions.Telemetry.Resources;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.Telemetry;

namespace Microsoft.Testing.Extensions;

/// <summary>
/// Extensions for adding AppInsights telemetry provider.
/// </summary>
public static class AppInsightsTelemetryProviderExtensions
{
    /// <summary>
    /// Adds the AppInsights telemetry provider to the test application.
    /// </summary>
    /// <param name="builder">The test application builder.</param>
    public static void AddAppInsightsTelemetryProvider(this ITestApplicationBuilder builder)
    {
#if NETCOREAPP
        // AppInsights is not supported on platforms that do not support dynamic code generation.
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return;
        }
#endif
#pragma warning disable IDE0022 // Use expression body for method

        if (builder is not TestApplicationBuilder testApplicationBuilder)
        {
            throw new ArgumentException(ExtensionResources.AddAppInsightsTelemetryProviderInvalidBuilder);
        }

        testApplicationBuilder.Telemetry.AddTelemetryCollectorProvider(services =>
        {
            IEnvironment environment = services.GetRequiredService<IEnvironment>();

            // Session ID that is inherited across processes.
            string sessionId = environment.GetEnvironmentVariable(AppInsightsProvider.SessionIdEnvVar) ?? Guid.NewGuid().ToString();

            // We want to flow down the processes the same session id for correlation purposes.
            environment.SetEnvironmentVariable(AppInsightsProvider.SessionIdEnvVar, sessionId);

            // JSON-RPC hosts enqueue their final event after application cancellation. Disposal owns the bounded drain.
            CancellationToken stopToken = PlatformCommandLineProvider.IsJsonRpcServer(services.GetCommandLineOptions())
                ? CancellationToken.None
                : services.GetTestApplicationCancellationTokenSource().CancellationToken;
            return new AppInsightsProvider(
                services.GetRequiredService<IEnvironment>(),
                stopToken,
                services.GetTask(),
                services.GetLoggerFactory(),
                services.GetClock(),
                services.GetConfiguration(),
                services.GetRequiredService<ITelemetryInformation>(),
                CreateTelemetryClientFactory(environment),
                sessionId);
        });
#pragma warning restore IDE0022 // Use expression body for method
    }

    // Experimental switch: OpenTelemetry is the default client and the Application Insights SDK client
    // remains available for side-by-side comparison.
    internal static ITelemetryClientFactory CreateTelemetryClientFactory(IEnvironment environment)
        => string.Equals(environment.GetEnvironmentVariable(AppInsightsProvider.TelemetryClientEnvVar), "appinsights", StringComparison.OrdinalIgnoreCase)
            ? new AppInsightTelemetryClientFactory(environment.GetEnvironmentVariable(AppInsightsProvider.ConnectionStringEnvVar))
            : new OpenTelemetryTelemetryClientFactory(environment.GetEnvironmentVariable(AppInsightsProvider.ConnectionStringEnvVar));
}
