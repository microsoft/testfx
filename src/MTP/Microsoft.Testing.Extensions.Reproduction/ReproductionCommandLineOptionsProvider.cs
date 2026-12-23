// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.Reproduction.Resources;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.CommandLine;
using Microsoft.Testing.Platform.Helpers;

namespace Microsoft.Testing.Extensions.Reproduction;

internal sealed class ReproductionCommandLineOptionsProvider : CommandLineOptionsProviderBase
{
    public const string ReproOptionName = "repro";
    public const string ReproTestOptionName = "repro-test";
    public const string FindPolluterOptionName = "find-polluter";
    public const string ReproMaxRunsOptionName = "repro-max-runs";
    public const string ReproTimeoutOptionName = "repro-timeout";
    public const string ObservationOptionName = "internal-reproduction-observation";

    public const int DefaultMaxRuns = 64;

    // Options that change which tests run, how they are distributed, or which host drives the session.
    // Replay owns test selection and process launching, so it cannot honor them.
    internal static readonly string[] IncompatibleOptionNames =
    [
        "filter-uid",
        "treenode-filter",
        "list-tests",
        "server",
        "retry-failed-tests",
        "shard-count",
        "partition",
        "ignore-exit-code",
        "minimum-expected-tests",

        // MSTest's test case filter would intersect with the replayed selection.
        "filter",
    ];

    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(30);

    public ReproductionCommandLineOptionsProvider()
        : base(
            // Stable extension UID. Do not change: it feeds telemetry, --info output, and artifact metadata.
            "ReproductionCommandLineOptionsProvider",
            ExtensionVersion.DefaultSemVer,
            ExtensionResources.ExtensionDisplayName,
            ExtensionResources.ExtensionDescription,
            [
                new(ReproOptionName, ExtensionResources.ReproOptionDescription, ArgumentArity.ExactlyOne, isHidden: false),
                new(ReproTestOptionName, ExtensionResources.ReproTestOptionDescription, ArgumentArity.ExactlyOne, isHidden: false),
                new(FindPolluterOptionName, ExtensionResources.FindPolluterOptionDescription, ArgumentArity.Zero, isHidden: false),
                new(ReproMaxRunsOptionName, ExtensionResources.ReproMaxRunsOptionDescription, ArgumentArity.ExactlyOne, isHidden: false),
                new(ReproTimeoutOptionName, ExtensionResources.ReproTimeoutOptionDescription, ArgumentArity.ExactlyOne, isHidden: false),
                new(ObservationOptionName, "Path where a replay test host writes the tests it ran.", ArgumentArity.ExactlyOne, isHidden: true, isBuiltIn: true),
            ])
    {
    }

    public override Task<ValidationResult> ValidateOptionArgumentsAsync(CommandLineOption commandOption, string[] arguments)
        => commandOption.Name switch
        {
            ReproMaxRunsOptionName when !TryParseMaxRuns(arguments[0], out _)
                => ValidationResult.InvalidTask(string.Format(CultureInfo.CurrentCulture, ExtensionResources.PositiveIntegerExpected, ReproMaxRunsOptionName)),
            ReproTimeoutOptionName when !TryParseTimeout(arguments[0], out _)
                => ValidationResult.InvalidTask(string.Format(CultureInfo.CurrentCulture, ExtensionResources.PositiveDurationExpected, ReproTimeoutOptionName)),
            _ => ValidationResult.ValidTask,
        };

    public override Task<ValidationResult> ValidateCommandLineOptionsAsync(ICommandLineOptions commandLineOptions)
    {
        // A replay child does not receive --repro on its command line, but it can still inherit replay settings
        // such as repro-timeout from configuration; those only matter to the orchestrating process.
        bool isObservationHost = commandLineOptions.IsOptionSet(ObservationOptionName);
        foreach (string subOption in isObservationHost ? [] : new[] { ReproTestOptionName, FindPolluterOptionName, ReproMaxRunsOptionName, ReproTimeoutOptionName })
        {
            Task<ValidationResult>? missingMain = RequiresMainOption(
                commandLineOptions,
                [subOption],
                ReproOptionName,
                () => string.Format(CultureInfo.CurrentCulture, ExtensionResources.OptionRequiresMainOption, subOption, ReproOptionName));
            if (missingMain is not null)
            {
                return missingMain;
            }
        }

        if (commandLineOptions.IsOptionSet(ReproOptionName) || commandLineOptions.IsOptionSet(ObservationOptionName))
        {
            // A replay child can still see --repro when it comes from configuration rather than the command line;
            // the observation option then takes precedence.
            string owner = IsReplayRequested(commandLineOptions) ? ReproOptionName : ObservationOptionName;
            foreach (string incompatible in IncompatibleOptionNames)
            {
                // A replay child receives its own UID filter, so only the user-facing option rejects it.
                if (owner == ObservationOptionName && incompatible == "filter-uid")
                {
                    continue;
                }

                if (commandLineOptions.IsOptionSet(incompatible))
                {
                    return ValidationResult.InvalidTask(string.Format(CultureInfo.CurrentCulture, ExtensionResources.OptionsCannotBeCombined, owner, incompatible));
                }
            }
        }

        return ValidationResult.ValidTask;
    }

    internal static bool TryParseMaxRuns(string value, out int maxRuns)
        => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out maxRuns) && maxRuns > 0;

    internal static bool TryParseTimeout(string value, out TimeSpan timeout)
        => TimeSpanParser.TryParse(value, out timeout) && timeout > TimeSpan.Zero && timeout.TotalMilliseconds <= int.MaxValue;

    // A replay test host never orchestrates another replay, even if --repro is inherited from configuration.
    internal static bool IsReplayRequested(ICommandLineOptions commandLineOptions)
        => commandLineOptions.IsOptionSet(ReproOptionName) && !commandLineOptions.IsOptionSet(ObservationOptionName);

    // Recording is skipped for IDE server sessions; the dotnet test protocol still records.
    internal static bool IsRecordingEnabled(ICommandLineOptions commandLineOptions)
        => !commandLineOptions.TryGetOptionArgumentList(PlatformCommandLineProvider.ServerOptionKey, out string[]? protocol)
            || (protocol.Length == 1 && string.Equals(protocol[0], PlatformCommandLineProvider.DotnetTestCliProtocolName, StringComparison.OrdinalIgnoreCase));
}
