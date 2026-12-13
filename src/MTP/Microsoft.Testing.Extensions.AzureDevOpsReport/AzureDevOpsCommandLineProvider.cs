// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Extensions.FileSystemGlobbing;
using Microsoft.Testing.Extensions.AzureDevOpsReport;
using Microsoft.Testing.Extensions.AzureDevOpsReport.Resources;
using Microsoft.Testing.Platform;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.CommandLine;

namespace Microsoft.Testing.Extensions.Reporting;

internal sealed class AzureDevOpsCommandLineProvider : CommandLineOptionsProviderBase
{
    private static readonly string[] ArtifactUploadModes =
    [
        AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeOff,
        AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeTagsOnly,
        AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeFiles,
        AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeAll,
    ];

    private static readonly string[] SeverityOptions = ["error", "warning"];

    private static readonly string[] OnOffOptions =
    [
        AzureDevOpsCommandLineOptions.OptionOn,
        AzureDevOpsCommandLineOptions.OptionOff,
    ];

    internal const int MaxStackFrameFilterPatterns = 16;
    internal const int StackFrameFilterMatchTimeoutMs = 500;

    private static readonly string DemoteKnownFlakyOptionDescriptionFormatted = string.Format(
        CultureInfo.InvariantCulture,
        AzureDevOpsResources.DemoteKnownFlakyOptionDescription,
        AzureDevOpsReporter.KnownFlakyFailureRateThreshold * 100);

    private static readonly string StackFrameFilterOptionDescriptionFormatted = string.Format(
        CultureInfo.InvariantCulture,
        AzureDevOpsResources.StackFrameFilterOptionDescription,
        MaxStackFrameFilterPatterns,
        StackFrameFilterMatchTimeoutMs);

    private static readonly string SlowTestHistoryMinSampleOptionDescriptionFormatted = string.Format(
        CultureInfo.InvariantCulture,
        AzureDevOpsResources.SlowTestHistoryMinSampleOptionDescription,
        AzureDevOpsCommandLineOptions.SlowTestHistoryDefaultMinSample);

    private static readonly string SlowTestHistoryMultiplierOptionDescriptionFormatted = string.Format(
        CultureInfo.InvariantCulture,
        AzureDevOpsResources.SlowTestHistoryMultiplierOptionDescription,
        AzureDevOpsCommandLineOptions.SlowTestHistoryDefaultMultiplier);

    public AzureDevOpsCommandLineProvider()
        : base(
            // Stable extension UID. Do not change: it feeds telemetry, --info output, and artifact metadata.
            "AzureDevOpsCommandLineProvider",
            ExtensionVersion.DefaultSemVer,
            AzureDevOpsResources.DisplayName,
            AzureDevOpsResources.Description,
            [
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsOptionName, AzureDevOpsResources.OptionDescription, ArgumentArity.Zero, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsAnnotations, AzureDevOpsResources.AnnotationsOptionDescription, ArgumentArity.ExactlyOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsDemoteKnownFlaky, DemoteKnownFlakyOptionDescriptionFormatted, ArgumentArity.Zero, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsFlakyHistory, AzureDevOpsResources.FlakyHistoryOptionDescription, ArgumentArity.ExactlyOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsGroups, AzureDevOpsResources.GroupsOptionDescription, ArgumentArity.ExactlyOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsQuarantineFile, AzureDevOpsResources.QuarantineFileOptionDescription, ArgumentArity.ExactlyOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsReportSeverity, AzureDevOpsResources.SeverityOptionDescription, ArgumentArity.ExactlyOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsSlowTestHistory, AzureDevOpsResources.SlowTestHistoryOptionDescription, ArgumentArity.ExactlyOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsSlowTestHistoryMinSample, SlowTestHistoryMinSampleOptionDescriptionFormatted, ArgumentArity.ExactlyOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsSlowTestHistoryMultiplier, SlowTestHistoryMultiplierOptionDescriptionFormatted, ArgumentArity.ExactlyOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsStackFrameFilter, StackFrameFilterOptionDescriptionFormatted, ArgumentArity.OneOrMore, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsSummary, AzureDevOpsResources.SummaryOptionDescription, ArgumentArity.ZeroOrOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactExclude, AzureDevOpsResources.UploadArtifactExcludeOptionDescription, ArgumentArity.ZeroOrMore, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactInclude, AzureDevOpsResources.UploadArtifactIncludeOptionDescription, ArgumentArity.ZeroOrMore, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName, AzureDevOpsResources.UploadArtifactNameOptionDescription, ArgumentArity.ExactlyOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts, AzureDevOpsResources.UploadArtifactsOptionDescription, ArgumentArity.ExactlyOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.PublishAzureDevOpsRunNameOptionName, AzureDevOpsResources.PublishAzdoRunNameOptionDescription, ArgumentArity.ExactlyOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestConfigurationOptionName, AzureDevOpsResources.PublishAzdoTestConfigurationOptionDescription, ArgumentArity.ExactlyOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestPlanOptionName, AzureDevOpsResources.PublishAzdoTestPlanOptionDescription, ArgumentArity.ExactlyOne, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestResultsOptionName, AzureDevOpsResources.PublishAzdoTestResultsOptionDescription, ArgumentArity.Zero, false),
                new CommandLineOption(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestSuiteOptionName, AzureDevOpsResources.PublishAzdoTestSuiteOptionDescription, ArgumentArity.OneOrMore, false),
            ])
    {
    }

    public override Task<ValidationResult> ValidateOptionArgumentsAsync(CommandLineOption commandOption, string[] arguments)
        => commandOption.Name switch
        {
            AzureDevOpsCommandLineOptions.AzureDevOpsAnnotations or AzureDevOpsCommandLineOptions.AzureDevOpsGroups
                when !OnOffOptions.Contains(arguments[0], StringComparer.OrdinalIgnoreCase)
                => ValidationResult.InvalidTask(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidOnOffValue, arguments[0])),
            AzureDevOpsCommandLineOptions.AzureDevOpsFlakyHistory => ValidateFlakyHistoryArgumentsAsync(arguments),
            AzureDevOpsCommandLineOptions.AzureDevOpsSlowTestHistory => ValidateSlowTestHistoryArgumentsAsync(arguments),
            AzureDevOpsCommandLineOptions.AzureDevOpsSlowTestHistoryMinSample => ValidateSlowTestHistoryMinSampleArgumentsAsync(arguments),
            AzureDevOpsCommandLineOptions.AzureDevOpsSlowTestHistoryMultiplier => ValidateSlowTestHistoryMultiplierArgumentsAsync(arguments),
            AzureDevOpsCommandLineOptions.AzureDevOpsReportSeverity when !SeverityOptions.Contains(arguments[0], StringComparer.OrdinalIgnoreCase)
                => ValidationResult.InvalidTask(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidSeverity, arguments[0])),
            AzureDevOpsCommandLineOptions.AzureDevOpsStackFrameFilter => ValidateStackFrameFilterArgumentsAsync(arguments),
            AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts when !ArtifactUploadModes.Contains(arguments[0], StringComparer.OrdinalIgnoreCase)
                => ValidationResult.InvalidTask(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidArtifactUploadMode, arguments[0])),
            AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactInclude or AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactExclude
                => ValidateGlobPatternsAsync(arguments),
            AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestPlanOptionName
                or AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestSuiteOptionName
                or AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestConfigurationOptionName
                => ValidatePositiveIdentifiersAsync(commandOption.Name, arguments),
            _ => ValidationResult.ValidTask,
        };

    public override Task<ValidationResult> ValidateCommandLineOptionsAsync(ICommandLineOptions commandLineOptions)
    {
        string? errorMessage = null;
        if (!commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsOptionName))
        {
            if (commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsAnnotations))
            {
                errorMessage = AzureDevOpsResources.AzureDevOpsAnnotationsRequiresAzureDevOps;
            }
            else if (commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsGroups))
            {
                errorMessage = AzureDevOpsResources.AzureDevOpsGroupsRequiresAzureDevOps;
            }
            else if (commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsDemoteKnownFlaky))
            {
                errorMessage = AzureDevOpsResources.AzureDevOpsDemoteKnownFlakyRequiresAzureDevOps;
            }
            else if (commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsFlakyHistory))
            {
                errorMessage = AzureDevOpsResources.AzureDevOpsFlakyHistoryRequiresAzureDevOps;
            }
            else if (commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsQuarantineFile))
            {
                errorMessage = AzureDevOpsResources.AzureDevOpsQuarantineFileRequiresAzureDevOps;
            }
            else if (commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsReportSeverity))
            {
                errorMessage = AzureDevOpsResources.AzureDevOpsReportSeverityRequiresAzureDevOps;
            }
            else if (commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsSlowTestHistory))
            {
                errorMessage = AzureDevOpsResources.AzureDevOpsSlowTestHistoryRequiresAzureDevOps;
            }
            else if (commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsStackFrameFilter))
            {
                errorMessage = AzureDevOpsResources.AzureDevOpsStackFrameFilterRequiresAzureDevOps;
            }
            else if (commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsSummary))
            {
                errorMessage = AzureDevOpsResources.AzureDevOpsSummaryRequiresAzureDevOps;
            }
        }
        else if (commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsDemoteKnownFlaky)
            && !commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsFlakyHistory))
        {
            errorMessage = AzureDevOpsResources.AzureDevOpsDemoteKnownFlakyRequiresFlakyHistory;
        }

        // The slow-test-history sub-options depend on '--report-azdo-slow-test-history' regardless of whether
        // '--report-azdo' itself is set, so these checks live outside the '--report-azdo' branch above.
        if (errorMessage is null
            && commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsSlowTestHistoryMinSample)
            && !commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsSlowTestHistory))
        {
            errorMessage = AzureDevOpsResources.AzureDevOpsSlowTestHistoryMinSampleRequiresSlowTestHistory;
        }

        if (errorMessage is null
            && commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsSlowTestHistoryMultiplier)
            && !commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsSlowTestHistory))
        {
            errorMessage = AzureDevOpsResources.AzureDevOpsSlowTestHistoryMultiplierRequiresSlowTestHistory;
        }

        if (errorMessage is null && HasArtifactUploadConfiguration(commandLineOptions) && IsArtifactUploadDisabled(commandLineOptions))
        {
            errorMessage = AzureDevOpsResources.ArtifactUploadOptionsRequireUploadArtifacts;
        }

        if (errorMessage is null
            && commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.PublishAzureDevOpsRunNameOptionName)
            && !commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestResultsOptionName))
        {
            errorMessage = AzureDevOpsResources.PublishAzdoRunNameRequiresPublishAzdoTestResults;
        }

        errorMessage ??= ValidateTestPlanOptions(commandLineOptions);

        return errorMessage is null
            ? ValidationResult.ValidTask
            : ValidationResult.InvalidTask(errorMessage);
    }

    private static string? ValidateTestPlanOptions(ICommandLineOptions commandLineOptions)
    {
        bool isPlanSet = commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestPlanOptionName);
        if (!isPlanSet)
        {
            return commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestSuiteOptionName)
                || commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestConfigurationOptionName)
                ? AzureDevOpsResources.PublishAzdoTestPlanSubOptionsRequireTestPlan
                : null;
        }

        if (!commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestResultsOptionName))
        {
            return AzureDevOpsResources.PublishAzdoTestPlanRequiresPublishAzdoTestResults;
        }

        if (!commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestConfigurationOptionName))
        {
            return AzureDevOpsResources.PublishAzdoTestPlanRequiresConfiguration;
        }

        // The Retry extension is not referenced by this assembly, so its option is matched by name.
        return commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.RetryFailedTestsOptionName)
            ? AzureDevOpsResources.PublishAzdoTestPlanConflictsWithRetry
            : null;
    }

    private static Task<ValidationResult> ValidatePositiveIdentifiersAsync(string optionName, string[] arguments)
    {
        HashSet<int> identifiers = [];
        foreach (string argument in arguments)
        {
            if (!AzureDevOpsTestPlanSelectionOptions.TryParseIdentifier(argument, out int identifier) || !identifiers.Add(identifier))
            {
                return ValidationResult.InvalidTask(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidAzureDevOpsIdentifier, argument, optionName));
            }
        }

        return ValidationResult.ValidTask;
    }

    private static bool HasArtifactUploadConfiguration(ICommandLineOptions commandLineOptions)
        => commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactInclude)
            || commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactExclude)
            || commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName);

    private static bool IsAbsolutePattern(string pattern)
        => pattern.Length > 0
            && (pattern[0] is '/' or '\\'
                || (pattern.Length >= 2 && pattern[1] == ':'));

    private static bool IsArtifactUploadDisabled(ICommandLineOptions commandLineOptions)
        => !commandLineOptions.TryGetOptionArgumentList(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts, out string[]? arguments)
            || (arguments is [string argument]
                && AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeOff.Equals(argument, StringComparison.OrdinalIgnoreCase));

    private static Task<ValidationResult> ValidateGlobPatternsAsync(string[] arguments)
    {
        foreach (string argument in arguments)
        {
            if (RoslynString.IsNullOrWhiteSpace(argument) || IsAbsolutePattern(argument))
            {
                return ValidationResult.InvalidTask(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidArtifactUploadGlob, argument));
            }

            try
            {
                var matcher = new Matcher(PathComparison.Comparison);
                matcher.AddInclude(NormalizePattern(argument));
            }
            catch (ArgumentException)
            {
                return ValidationResult.InvalidTask(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidArtifactUploadGlob, argument));
            }
        }

        return ValidationResult.ValidTask;
    }

    private static string NormalizePattern(string pattern)
        => pattern.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');

    private static Task<ValidationResult> ValidateFlakyHistoryArgumentsAsync(string[] arguments)
        => int.TryParse(arguments[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int days)
            && days is >= 1 and <= 90
                ? ValidationResult.ValidTask
                : ValidationResult.InvalidTask(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidFlakyHistoryDays, arguments[0]));

    private static Task<ValidationResult> ValidateSlowTestHistoryArgumentsAsync(string[] arguments)
        => int.TryParse(arguments[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int days)
            && days is >= 1 and <= 90
                ? ValidationResult.ValidTask
                : ValidationResult.InvalidTask(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidSlowTestHistoryDays, arguments[0]));

    private static Task<ValidationResult> ValidateSlowTestHistoryMinSampleArgumentsAsync(string[] arguments)
        => int.TryParse(arguments[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int minimum)
            && minimum >= 1
                ? ValidationResult.ValidTask
                : ValidationResult.InvalidTask(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidSlowTestHistoryMinSample, arguments[0]));

    private static Task<ValidationResult> ValidateSlowTestHistoryMultiplierArgumentsAsync(string[] arguments)
        => double.TryParse(arguments[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double multiplier)
            && multiplier is > 0 and <= 10_000
                ? ValidationResult.ValidTask
                : ValidationResult.InvalidTask(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidSlowTestHistoryMultiplier, arguments[0]));

    private static Task<ValidationResult> ValidateStackFrameFilterArgumentsAsync(string[] arguments)
    {
        if (arguments.Length > MaxStackFrameFilterPatterns)
        {
            return ValidationResult.InvalidTask(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.StackFrameFilterTooManyRegexes, MaxStackFrameFilterPatterns));
        }

        foreach (string pattern in arguments)
        {
            if (RoslynString.IsNullOrEmpty(pattern))
            {
                return ValidationResult.InvalidTask(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidStackFrameFilterRegex, pattern, "pattern is empty"));
            }

            try
            {
                _ = new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(StackFrameFilterMatchTimeoutMs));
            }
            catch (ArgumentException ex)
            {
                return ValidationResult.InvalidTask(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.InvalidStackFrameFilterRegex, pattern, ex.Message));
            }
        }

        return ValidationResult.ValidTask;
    }
}
