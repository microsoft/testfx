// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.AzureDevOpsReport.Resources;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Extensions.AzureDevOpsReport;

/// <summary>
/// Resolves, once per test host, the automated test points of the requested Azure Test Plan that belong to
/// the current test module. The filter provider and the plan publisher share this instance so that the
/// tests that run and the points that receive results come from the same snapshot of the plan.
/// </summary>
internal sealed class AzureDevOpsTestPlanSelection
{
    private const string AutomatedStatus = "Automated";

    private readonly ICommandLineOptions _commandLineOptions;
    private readonly IConfiguration _configuration;
    private readonly IEnvironment _environment;
    private readonly ITestApplicationModuleInfo _testApplicationModuleInfo;
    private readonly IAzureDevOpsTestPlanClient _client;
    private readonly Lazy<AzureDevOpsTestPlanSelectionOptions?> _options;
#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif

    private Task<AzureDevOpsResolvedTestPlan>? _resolution;

    public AzureDevOpsTestPlanSelection(
        ICommandLineOptions commandLineOptions,
        IConfiguration configuration,
        IEnvironment environment,
        ITestApplicationModuleInfo testApplicationModuleInfo,
        IAzureDevOpsTestPlanClient client)
    {
        _commandLineOptions = commandLineOptions;
        _configuration = configuration;
        _environment = environment;
        _testApplicationModuleInfo = testApplicationModuleInfo;
        _client = client;
        _options = new(() => AzureDevOpsTestPlanSelectionOptions.FromCommandLine(commandLineOptions));
    }

    public AzureDevOpsTestPlanSelectionOptions? Options => _options.Value;

    /// <summary>
    /// Gets the kind of the request the selection was resolved for, or <see langword="null"/> when no request
    /// asked for it.
    /// </summary>
    public TestExecutionRequestKind? RequestKind { get; private set; }

    /// <summary>
    /// Resolves the plan for <paramref name="requestKind"/>. Subsequent calls return the same resolution.
    /// </summary>
    public Task<AzureDevOpsResolvedTestPlan> ResolveAsync(TestExecutionRequestKind requestKind, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            RequestKind ??= requestKind;
            return _resolution ??= ResolveCoreAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Returns the resolved plan when a request resolved it successfully; otherwise <see langword="null"/>.
    /// </summary>
    public AzureDevOpsResolvedTestPlan? TryGetResolved()
    {
        lock (_lock)
        {
#if NETCOREAPP
            return _resolution is { IsCompletedSuccessfully: true } resolution ? resolution.Result : null;
#else
            return _resolution is { Status: TaskStatus.RanToCompletion } resolution ? resolution.Result : null;
#endif
        }
    }

    private async Task<AzureDevOpsResolvedTestPlan> ResolveCoreAsync(CancellationToken cancellationToken)
    {
        AzureDevOpsTestPlanSelectionOptions options = Options
            ?? throw new InvalidOperationException(AzureDevOpsResources.PublishAzdoTestPlanSubOptionsRequireTestPlan);

        if (!AzureDevOpsPublishConfigurationFactory.TryCreate(_commandLineOptions, _configuration, _environment, _testApplicationModuleInfo, out AzureDevOpsPublishConfiguration? publishConfiguration, out string? warning))
        {
            throw new InvalidOperationException(warning);
        }

        IReadOnlyList<int> planSuiteIds = await _client.GetTestSuiteIdsAsync(publishConfiguration, options.PlanId, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<int> suiteIds = options.SuiteIds ?? planSuiteIds;
        foreach (int suiteId in suiteIds)
        {
            if (!planSuiteIds.Contains(suiteId))
            {
                throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanUnknownSuite, suiteId, options.PlanId));
            }
        }

        List<AzureDevOpsSelectedTestPoint> points = [];
        HashSet<int> pointIds = [];
        foreach (int suiteId in suiteIds)
        {
            IReadOnlyList<AzureDevOpsPlanTestCase> testCases = await _client.GetSuiteTestCasesAsync(publishConfiguration, options.PlanId, suiteId, cancellationToken).ConfigureAwait(false);
            foreach (AzureDevOpsPlanTestCase testCase in testCases)
            {
                foreach (AzureDevOpsSelectedTestPoint point in SelectPoints(testCase, suiteId, options.ConfigurationId, publishConfiguration.AutomatedTestStorage))
                {
                    if (pointIds.Add(point.PointId))
                    {
                        points.Add(point);
                    }
                }
            }
        }

        // Running every test would publish nothing to the plan while appearing to succeed. Refuse instead.
        return points.Count == 0
            ? throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanNoMatchingPoints, publishConfiguration.AutomatedTestStorage))
            : new AzureDevOpsResolvedTestPlan(publishConfiguration, options.PlanId, suiteIds, points);
    }

    internal static IEnumerable<AzureDevOpsSelectedTestPoint> SelectPoints(AzureDevOpsPlanTestCase testCase, int suiteId, int? configurationId, string automatedTestStorage)
    {
        if (!string.Equals(testCase.AutomationStatus, AutomatedStatus, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(testCase.AutomatedTestStorage, automatedTestStorage, StringComparison.OrdinalIgnoreCase)
            || testCase.AutomatedTestName is not { } automatedTestName
            || automatedTestName.Trim().Length == 0)
        {
            return [];
        }

        if (testCase.AutomatedTestId is not { } automatedTestId || !Guid.TryParse(automatedTestId, out _))
        {
            throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanInvalidAutomatedTestId, testCase.TestCaseId));
        }

        IEnumerable<AzureDevOpsPlanPointAssignment> assignments = testCase.PointAssignments;
        if (configurationId is { } requestedConfigurationId)
        {
            assignments = assignments.Where(assignment => assignment.ConfigurationId == requestedConfigurationId);
        }
        else if (testCase.PointAssignments.Select(static assignment => assignment.ConfigurationId).Distinct().Count() > 1)
        {
            // Without a configuration, one execution would be reported for several environments.
            throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanMultipleConfigurations, testCase.TestCaseId));
        }

        return [.. assignments.Select(assignment => new AzureDevOpsSelectedTestPoint(suiteId, testCase.TestCaseId, assignment.PointId, automatedTestName, testCase.AutomatedTestStorage!, automatedTestId))];
    }
}

internal sealed record AzureDevOpsSelectedTestPoint(int SuiteId, int TestCaseId, int PointId, string AutomatedTestName, string AutomatedTestStorage, string AutomatedTestId);

internal sealed record AzureDevOpsResolvedTestPlan(
    AzureDevOpsPublishConfiguration Configuration,
    int PlanId,
    IReadOnlyList<int> SuiteIds,
    IReadOnlyList<AzureDevOpsSelectedTestPoint> Points)
{
    public IReadOnlyList<string> TestNames { get; } = [.. Points.Select(static point => point.AutomatedTestName).Distinct(StringComparer.Ordinal)];
}
