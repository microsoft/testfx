// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.AzureDevOpsReport.Resources;
using Microsoft.Testing.Extensions.Reporting;
using Microsoft.Testing.Platform.CommandLine;

namespace Microsoft.Testing.Extensions.AzureDevOpsReport;

/// <summary>
/// The Azure Test Plan and required configuration, with optional suites, requested on the command line.
/// </summary>
internal sealed record AzureDevOpsTestPlanSelectionOptions(int PlanId, IReadOnlyList<int>? SuiteIds, int ConfigurationId)
{
    public static bool TryParseIdentifier(string value, out int identifier)
        => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out identifier) && identifier > 0;

    /// <summary>
    /// Reads the options, or returns <see langword="null"/> when no plan was requested. Arguments were
    /// already validated by <see cref="AzureDevOpsCommandLineProvider"/>.
    /// </summary>
    public static AzureDevOpsTestPlanSelectionOptions? FromCommandLine(ICommandLineOptions commandLineOptions)
    {
        if (!commandLineOptions.TryGetOptionArgumentList(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestPlanOptionName, out string[]? planArguments)
            || planArguments is not [string planArgument]
            || !TryParseIdentifier(planArgument, out int planId))
        {
            return null;
        }

        int[]? suiteIds = commandLineOptions.TryGetOptionArgumentList(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestSuiteOptionName, out string[]? suiteArguments)
            ? [.. suiteArguments.Select(static argument => TryParseIdentifier(argument, out int suiteId) ? suiteId : throw new FormatException(argument))]
            : null;

        return commandLineOptions.TryGetOptionArgumentList(AzureDevOpsCommandLineOptions.PublishAzureDevOpsTestConfigurationOptionName, out string[]? configurationArguments)
            && configurationArguments is [string configurationArgument]
            && TryParseIdentifier(configurationArgument, out int configurationId)
                ? new AzureDevOpsTestPlanSelectionOptions(planId, suiteIds, configurationId)
                : throw new InvalidOperationException(AzureDevOpsResources.PublishAzdoTestPlanRequiresConfiguration);
    }
}
