// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.Reproduction;
using Microsoft.Testing.Platform.Builder;

namespace Microsoft.Testing.Extensions;

/// <summary>
/// Extension methods for adding failure reproduction support to the test application.
/// </summary>
/// <remarks>
/// This API is experimental. It may change, break, or be removed at any time without notice.
/// </remarks>
[Experimental("TPEXP", UrlFormat = "https://aka.ms/testingplatform/diagnostics#{0}")]
public static class ReproductionExtensions
{
    /// <summary>
    /// Adds failure reproduction support: a reproduction recipe is written when tests fail, and the
    /// <c>--repro</c> and <c>--find-polluter</c> options replay a recorded failure.
    /// </summary>
    /// <param name="builder">The test application builder.</param>
    /// <remarks>
    /// This API is experimental. It may change, break, or be removed at any time without notice.
    /// </remarks>
    [UnsupportedOSPlatform("browser")]
    [UnsupportedOSPlatform("wasi")]
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    public static void AddReproduction(this ITestApplicationBuilder builder)
    {
        builder.CommandLine.AddProvider(() => new ReproductionCommandLineOptionsProvider());

        // The recorder and the writer share the timeline of this process. They are separate extensions so that
        // the writer stays producer-only and runs before reporters finish (see ReproductionRecipeWriter).
        var timeline = new ReproductionTimeline();
        builder.TestHost.AddDataConsumer(serviceProvider => new ReproductionRecorder(serviceProvider, timeline));
        builder.TestHost.AddTestSessionLifetimeHandler(serviceProvider => new ReproductionRecipeWriter(serviceProvider, timeline));
        builder.TestHostOrchestrator.AddTestHostOrchestrator(serviceProvider => new ReproductionOrchestrator(serviceProvider));
    }
}
