// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Helpers;

namespace Microsoft.Testing.Platform.OutputDevice;

internal static class ProgressReportingConfiguration
{
#pragma warning disable SA1310 // Field names should not contain underscore
    internal const string MTP_PROGRESS_SILENCE_SECONDS = nameof(MTP_PROGRESS_SILENCE_SECONDS);
    internal const string MTP_PROGRESS_SLOW_TEST_SECONDS = nameof(MTP_PROGRESS_SLOW_TEST_SECONDS);

    // Experimental: pins the interactive progress to rows reserved at the bottom of the window using a terminal
    // scroll region, so it never moves the cursor over output written directly to the console by tests.
    internal const string MTP_PROGRESS_SCROLL_REGION = nameof(MTP_PROGRESS_SCROLL_REGION);
#pragma warning restore SA1310 // Field names should not contain underscore

    internal const int DefaultSlowTestThresholdSeconds = 60;

    internal static bool IsScrollRegionEnabled(IEnvironment environment)
    {
        string? raw = environment.GetEnvironmentVariable(MTP_PROGRESS_SCROLL_REGION);
        return !RoslynString.IsNullOrWhiteSpace(raw)
            && CommandLineOptionArgumentValidator.IsOnValue(raw.Trim());
    }

    internal static TimeSpan GetThreshold(IEnvironment environment, string variableName, int defaultSeconds)
        => TryParseSeconds(environment.GetEnvironmentVariable(variableName), out TimeSpan threshold)
            ? threshold
            : TimeSpan.FromSeconds(defaultSeconds);

    /// <summary>
    /// Resolves the slow-test threshold. The <see cref="MTP_PROGRESS_SLOW_TEST_SECONDS"/> environment variable
    /// takes precedence over the <see cref="PlatformConfigurationConstants.PlatformSlowTestThresholdSeconds"/>
    /// configuration entry (e.g. from testconfig.json), which takes precedence over the default. A value of 0 disables
    /// slow-test surfacing; invalid values are ignored.
    /// </summary>
    internal static TimeSpan GetSlowTestThreshold(IEnvironment environment, IConfiguration? configuration)
        => TryParseSeconds(environment.GetEnvironmentVariable(MTP_PROGRESS_SLOW_TEST_SECONDS), out TimeSpan threshold)
            || TryParseSeconds(configuration?[PlatformConfigurationConstants.PlatformSlowTestThresholdSeconds], out threshold)
                ? threshold
                : TimeSpan.FromSeconds(DefaultSlowTestThresholdSeconds);

    private static bool TryParseSeconds(string? raw, out TimeSpan threshold)
    {
        if (!RoslynString.IsNullOrWhiteSpace(raw)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds)
            && seconds >= 0)
        {
            threshold = TimeSpan.FromSeconds(seconds);
            return true;
        }

        threshold = default;
        return false;
    }
}
