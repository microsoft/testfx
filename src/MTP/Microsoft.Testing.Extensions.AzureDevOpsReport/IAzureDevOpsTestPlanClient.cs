// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Extensions.AzureDevOpsReport;

/// <summary>
/// Azure Test Plans operations used to select and publish the automated tests of a plan.
/// </summary>
internal interface IAzureDevOpsTestPlanClient
{
    /// <summary>
    /// Returns the IDs of every suite of the plan, following continuation tokens.
    /// </summary>
    Task<IReadOnlyList<int>> GetTestSuiteIdsAsync(AzureDevOpsPublishConfiguration configuration, int planId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the test cases of a suite with their automation fields and point assignments, following continuation tokens.
    /// </summary>
    Task<IReadOnlyList<AzureDevOpsPlanTestCase>> GetSuiteTestCasesAsync(AzureDevOpsPublishConfiguration configuration, int planId, int suiteId, CancellationToken cancellationToken);

    /// <summary>
    /// Creates an automated, in-progress run for the plan whose results are pre-created for <paramref name="pointIds"/>.
    /// </summary>
    Task<int> CreateTestPlanRunAsync(AzureDevOpsPublishConfiguration configuration, int planId, IReadOnlyList<int> pointIds, DateTimeOffset startedDate, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the results of a run, including the point each result belongs to.
    /// </summary>
    Task<IReadOnlyList<AzureDevOpsPlanRunResult>> GetTestRunResultsAsync(AzureDevOpsPublishConfiguration configuration, int runId, CancellationToken cancellationToken);

    /// <summary>
    /// Completes pre-created point results. Replaying the update is idempotent.
    /// </summary>
    Task UpdateTestPlanResultsAsync(AzureDevOpsPublishConfiguration configuration, int runId, IReadOnlyList<AzureDevOpsPlanResultUpdate> results, CancellationToken cancellationToken);

    Task UpdateTestRunStateAsync(AzureDevOpsPublishConfiguration configuration, int runId, string state, CancellationToken cancellationToken);
}

internal sealed record AzureDevOpsPlanPointAssignment(int PointId, int ConfigurationId);

internal sealed record AzureDevOpsPlanTestCase(
    int TestCaseId,
    string? Title,
    string? AutomationStatus,
    string? AutomatedTestName,
    string? AutomatedTestStorage,
    string? AutomatedTestId,
    IReadOnlyList<AzureDevOpsPlanPointAssignment> PointAssignments);

internal sealed record AzureDevOpsPlanRunResult(int Id, int PointId, int TestCaseId, int TestCaseRevision, string? TestCaseTitle);

internal sealed record AzureDevOpsPlanResultUpdate(
    AzureDevOpsPlanRunResult Result,
    string Outcome,
    long DurationInMs,
    string? ErrorMessage,
    string? StackTrace,
    string AutomatedTestName,
    string AutomatedTestStorage,
    string AutomatedTestId);
