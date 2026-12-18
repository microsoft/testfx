// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.Telemetry;
using Microsoft.Testing.Extensions.Telemetry.Resources;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.Telemetry;

namespace Microsoft.Testing.Extensions;

/// <summary>
/// Extensions for adding the MTP product telemetry provider.
/// </summary>
public static class AppInsightsTelemetryProviderExtensions
{
    /// <summary>
    /// Adds the MTP product telemetry provider to the test application. The provider exports through OpenTelemetry.
    /// </summary>
    /// <param name="builder">The test application builder.</param>
    public static void AddAppInsightsTelemetryProvider(this ITestApplicationBuilder builder)
    {
#if NETCOREAPP
        // Keep the existing registration behavior on platforms without dynamic code generation.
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

            return new AppInsightsProvider(
                services.GetRequiredService<IEnvironment>(),
                services.GetTestApplicationCancellationTokenSource(),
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

    internal static ITelemetryClientFactory CreateTelemetryClientFactory(IEnvironment environment)
        => new OpenTelemetryTelemetryClientFactory(environment.GetEnvironmentVariable(AppInsightsProvider.ConnectionStringEnvVar));
}
