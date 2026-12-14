// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.AzureDevOpsReport.Resources;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.OutputDevice;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Extensions.AzureDevOpsReport;

#pragma warning disable TPEXP // Test execution filter providers are experimental.

/// <summary>
/// Restricts the run to the automated tests associated with the requested Azure Test Plan.
/// </summary>
/// <remarks>
/// Tests are selected by their canonical name, which is the value Azure DevOps stores in the test case's
/// <c>AutomatedTestName</c> field. The selection fails closed: when the plan cannot be resolved the run
/// fails instead of silently executing every test.
/// </remarks>
internal sealed class AzureDevOpsTestPlanFilterProvider : ITestExecutionFilterProvider, IOutputDeviceDataProducer
{
    private readonly AzureDevOpsTestPlanSelection _selection;
    private readonly IOutputDevice _outputDevice;
    private readonly ITestApplicationProcessExitCode _testApplicationProcessExitCode;

    public AzureDevOpsTestPlanFilterProvider(AzureDevOpsTestPlanSelection selection, IOutputDevice outputDevice, ITestApplicationProcessExitCode testApplicationProcessExitCode)
    {
        _selection = selection;
        _outputDevice = outputDevice;
        _testApplicationProcessExitCode = testApplicationProcessExitCode;
    }

    public string Uid => nameof(AzureDevOpsTestPlanFilterProvider);

    public string Version => ExtensionVersion.DefaultSemVer;

    public string DisplayName => AzureDevOpsResources.DisplayName;

    public string Description => AzureDevOpsResources.Description;

    public Task<bool> IsEnabledAsync()
        => Task.FromResult(_selection.Options is not null);

    public async Task<ITestExecutionFilter?> GetFilterAsync(TestExecutionFilterContext context, CancellationToken cancellationToken)
    {
        if (_selection.Options is not { } options)
        {
            return null;
        }

        // Server-mode clients (IDEs) send their own selection, which the plan must not silently override.
        if (context.Origin == TestExecutionRequestOrigin.Server)
        {
            throw new InvalidOperationException(AzureDevOpsResources.AzureDevOpsTestPlanServerModeNotSupported);
        }

        AzureDevOpsResolvedTestPlan plan;
        try
        {
            plan = await _selection.ResolveAsync(context.RequestKind, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException or FormatException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            await _testApplicationProcessExitCode.SetTestAdapterTestSessionFailureAsync(
                string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanSelectionFailed, options.PlanId, ex.Message),
                cancellationToken).ConfigureAwait(false);
            return new TestNodeUidListFilter([]);
        }

        await _outputDevice.DisplayAsync(
            this,
            new SessionMessageOutputDeviceData(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsTestPlanSelected, plan.PlanId, plan.TestNames.Count, plan.Points.Count)),
            cancellationToken).ConfigureAwait(false);

        return new TestNodeUidListFilter([.. plan.TestNames.Select(static name => new TestNodeUid(name))]);
    }
}
