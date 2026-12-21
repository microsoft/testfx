// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Builder;

namespace Microsoft.Testing.Extensions.Reproduction;

/// <summary>
/// This class is used by Microsoft.Testing.Platform.MSBuild to hook into the Testing Platform Builder to add reproduction support.
/// </summary>
public static class TestingPlatformBuilderHook
{
    /// <summary>
    /// Adds reproduction support to the Testing Platform Builder.
    /// </summary>
    /// <param name="testApplicationBuilder">The test application builder.</param>
    /// <param name="_">The command line arguments.</param>
    [UnsupportedOSPlatform("browser")]
    [UnsupportedOSPlatform("wasi")]
    [UnsupportedOSPlatform("ios")]
    [UnsupportedOSPlatform("tvos")]
    public static void AddExtensions(ITestApplicationBuilder testApplicationBuilder, string[] _)
#pragma warning disable TPEXP // Package references opt in through the MSBuild hook; the generated entry point must not require suppressing TPEXP.
        => testApplicationBuilder.AddReproduction();
#pragma warning restore TPEXP
}
