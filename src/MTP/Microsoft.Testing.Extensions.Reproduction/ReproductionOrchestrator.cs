// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.Reproduction.Resources;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions.OutputDevice;
using Microsoft.Testing.Platform.Extensions.TestHostOrchestrator;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Extensions.Reproduction;

/// <summary>
/// Owns <c>--repro</c> and <c>--find-polluter</c>: instead of running tests in this process, it launches replay
/// test hosts that run recorded tests serially in their recorded order.
/// </summary>
[UnsupportedOSPlatform("browser")]
[UnsupportedOSPlatform("wasi")]
[UnsupportedOSPlatform("ios")]
[UnsupportedOSPlatform("tvos")]
internal sealed class ReproductionOrchestrator(IServiceProvider serviceProvider) : ITestHostExecutionOrchestrator, IOutputDeviceDataProducer
{
    public string Uid => nameof(ReproductionOrchestrator);

    public string Version => ExtensionVersion.DefaultSemVer;

    public string DisplayName => ExtensionResources.ExtensionDisplayName;

    public string Description => ExtensionResources.ExtensionDescription;

    public Task<bool> IsEnabledAsync()
        => Task.FromResult(ReproductionCommandLineOptionsProvider.IsReplayRequested(serviceProvider.GetCommandLineOptions()));

    public async Task<int> OrchestrateTestHostExecutionAsync(CancellationToken cancellationToken)
    {
        ICommandLineOptions options = serviceProvider.GetCommandLineOptions();
        if (serviceProvider.GetService<ITestFrameworkCapabilities>()?.GetCapability<IOrderedTestExecutionCapability>() is not { IsSupported: true })
        {
            await DisplayAsync(new ErrorMessageOutputDeviceData(ExtensionResources.OrderedExecutionUnsupported), cancellationToken).ConfigureAwait(false);
            return (int)ExitCode.InvalidPlatformSetup;
        }

        options.TryGetOptionArgumentList(ReproductionCommandLineOptionsProvider.ReproOptionName, out string[]? recipeArgument);
        string recipePath = Path.GetFullPath(recipeArgument![0]);
        (ReproductionRecipe? recipe, string? error) = ReproductionRecipe.Read(recipePath, ReproductionRecipe.RecipeKind);
        if (recipe is null)
        {
            return await InvalidAsync(string.Format(CultureInfo.CurrentCulture, ExtensionResources.InvalidRecipe, recipePath, error), cancellationToken).ConfigureAwait(false);
        }

        string modulePath = serviceProvider.GetTestApplicationModuleInfo().GetCurrentTestApplicationFullPath();
        string moduleName = Path.GetFileName(modulePath);
        if (!string.Equals(recipe.ModuleName, moduleName, StringComparison.OrdinalIgnoreCase))
        {
            return await InvalidAsync(string.Format(CultureInfo.CurrentCulture, ExtensionResources.RecipeModuleMismatch, recipe.ModuleName, moduleName), cancellationToken).ConfigureAwait(false);
        }

        string? targetUid = options.TryGetOptionArgumentList(ReproductionCommandLineOptionsProvider.ReproTestOptionName, out string[]? testArgument)
            ? testArgument[0]
            : recipe.TargetUid ?? recipe.FailedUids![0];
        ReproductionTest? target = recipe.Tests!.FirstOrDefault(test => test.Uid == targetUid);
        if (target is null || !ReproductionRecipe.IsFailure(target.Outcome))
        {
            return await InvalidAsync(string.Format(CultureInfo.CurrentCulture, ExtensionResources.TargetNotRecordedFailure, targetUid), cancellationToken).ConfigureAwait(false);
        }

        // A rebuilt module is expected when checking a fix, so a changed hash is only a notice.
        string? currentSha256 = ReproductionRecipeWriter.ComputeSha256(modulePath);
        if (recipe.ModuleSha256 is not null && currentSha256 is not null && !string.Equals(recipe.ModuleSha256, currentSha256, StringComparison.OrdinalIgnoreCase))
        {
            await DisplayAsync(new WarningMessageOutputDeviceData(ExtensionResources.RecipeModuleChanged), cancellationToken).ConfigureAwait(false);
        }

        if (recipe.Concurrent == true)
        {
            await DisplayAsync(new WarningMessageOutputDeviceData(ExtensionResources.ConcurrentRecordingWarning), cancellationToken).ConfigureAwait(false);
        }

        int maxRuns = options.TryGetOptionArgumentList(ReproductionCommandLineOptionsProvider.ReproMaxRunsOptionName, out string[]? maxRunsArgument)
            && ReproductionCommandLineOptionsProvider.TryParseMaxRuns(maxRunsArgument[0], out int parsedMaxRuns)
                ? parsedMaxRuns
                : ReproductionCommandLineOptionsProvider.DefaultMaxRuns;
        TimeSpan timeout = options.TryGetOptionArgumentList(ReproductionCommandLineOptionsProvider.ReproTimeoutOptionName, out string[]? timeoutArgument)
            && ReproductionCommandLineOptionsProvider.TryParseTimeout(timeoutArgument[0], out TimeSpan parsedTimeout)
                ? parsedTimeout
                : ReproductionCommandLineOptionsProvider.DefaultTimeout;
        bool findPolluter = options.IsOptionSet(ReproductionCommandLineOptionsProvider.FindPolluterOptionName);

        string rootDirectory = Path.Combine(serviceProvider.GetConfiguration().GetTestResultDirectory(), "Reproduction", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootDirectory);
        var runner = new ReproductionProbeRunner(serviceProvider, this, rootDirectory);
        var search = new ReproductionSearch(
            recipe,
            target,
            maxRuns,
            runner.RunAsync,
            message => DisplayAsync(new TextOutputDeviceData(message), cancellationToken));

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        ReproductionResult result;
        try
        {
            result = findPolluter
                ? await search.FindPolluterAsync(deadline.Token).ConfigureAwait(false)
                : await search.ReplayAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            result = new(
                ReproductionVerdict.BudgetExhausted,
                (int)ExitCode.TestExecutionStoppedAtDeadline,
                string.Format(CultureInfo.CurrentCulture, ExtensionResources.TimeBudgetExhausted, timeout));
        }

        foreach (string warning in result.Warnings)
        {
            await DisplayAsync(new WarningMessageOutputDeviceData(warning), cancellationToken).ConfigureAwait(false);
        }

        await DisplayAsync(
            result.Verdict is ReproductionVerdict.InfrastructureFailure or ReproductionVerdict.BudgetExhausted
                ? new ErrorMessageOutputDeviceData(result.Message)
                : new TextOutputDeviceData(result.Message),
            cancellationToken).ConfigureAwait(false);

        if (result.Polluter is { } polluter)
        {
            string minimalRecipePath = Path.Combine(rootDirectory, "minimal.repro.json");
            ReproductionTest[] pair = [polluter, target];
            new ReproductionRecipe
            {
                Kind = ReproductionRecipe.RecipeKind,
                SchemaVersion = ReproductionRecipe.CurrentSchemaVersion,
                ModuleName = recipe.ModuleName,
                ModuleSha256 = currentSha256,
                ProcessId = recipe.ProcessId,
                FrameworkUid = recipe.FrameworkUid,
                FrameworkVersion = recipe.FrameworkVersion,
                Concurrent = false,
                Tests = [.. pair],
                FailedUids = [.. pair.Where(test => ReproductionRecipe.IsFailure(test.Outcome)).Select(test => test.Uid!)],
                TargetUid = target.Uid,
            }.Write(minimalRecipePath);
            await DisplayAsync(new TextOutputDeviceData(string.Format(CultureInfo.CurrentCulture, ExtensionResources.SearchMinimalRecipe, minimalRecipePath)), cancellationToken).ConfigureAwait(false);
        }

        if (findPolluter)
        {
            await DisplayAsync(new TextOutputDeviceData(string.Format(CultureInfo.CurrentCulture, ExtensionResources.SearchRunCount, search.Runs)), cancellationToken).ConfigureAwait(false);
        }

        return result.ExitCode;
    }

    private async Task<int> InvalidAsync(string message, CancellationToken cancellationToken)
    {
        await DisplayAsync(new ErrorMessageOutputDeviceData(message), cancellationToken).ConfigureAwait(false);
        return (int)ExitCode.InvalidCommandLine;
    }

    private Task DisplayAsync(IOutputDeviceData data, CancellationToken cancellationToken)
        => serviceProvider.GetOutputDevice().DisplayAsync(this, data, cancellationToken);
}
