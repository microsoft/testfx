// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Security.Cryptography;

using Microsoft.Testing.Extensions.Reproduction.Resources;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.OutputDevice;
using Microsoft.Testing.Platform.Extensions.TestHost;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Extensions.Reproduction;

/// <summary>
/// Writes the reproduction recipe when the session finishes. This handler deliberately does not consume data:
/// the platform runs producer-only finishing handlers before draining the bus and finishing consumers, so
/// reporters such as TRX still receive the recipe artifact.
/// </summary>
internal sealed class ReproductionRecipeWriter : ITestSessionLifetimeHandler, IDataProducer, IOutputDeviceDataProducer
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ReproductionTimeline _timeline;
    private readonly ICommandLineOptions _commandLineOptions;
    private readonly string? _observationPath;

    public ReproductionRecipeWriter(IServiceProvider serviceProvider, ReproductionTimeline timeline)
    {
        _serviceProvider = serviceProvider;
        _timeline = timeline;
        _commandLineOptions = serviceProvider.GetCommandLineOptions();
        _observationPath = _commandLineOptions.TryGetOptionArgumentList(ReproductionCommandLineOptionsProvider.ObservationOptionName, out string[]? observation)
            ? observation[0]
            : null;
    }

    public Type[] DataTypesProduced => [typeof(SessionFileArtifact)];

    public string Uid => nameof(ReproductionRecipeWriter);

    public string Version => ExtensionVersion.DefaultSemVer;

    public string DisplayName => ExtensionResources.ExtensionDisplayName;

    public string Description => ExtensionResources.ExtensionDescription;

    public Task<bool> IsEnabledAsync() => Task.FromResult(ReproductionCommandLineOptionsProvider.IsRecordingEnabled(_commandLineOptions));

    public Task OnTestSessionStartingAsync(ITestSessionContext testSessionContext)
    {
        if (_observationPath is not null)
        {
            // The orchestrator checked support before launching this replay host.
            IOrderedTestExecutionCapability? capability = _serviceProvider.GetTestFrameworkCapabilities().GetCapability<IOrderedTestExecutionCapability>();
            if (capability is { IsSupported: true })
            {
                capability.Enable();
            }
        }

        return Task.CompletedTask;
    }

    public async Task OnTestSessionFinishingAsync(ITestSessionContext testSessionContext)
    {
        CancellationToken cancellationToken = testSessionContext.CancellationToken;
        ITestApplicationModuleInfo moduleInfo = _serviceProvider.GetTestApplicationModuleInfo();
        string modulePath = moduleInfo.GetCurrentTestApplicationFullPath();
        int processId = _serviceProvider.GetEnvironment().ProcessId;
        if (_observationPath is not null)
        {
            // A replay host always reports what it ran, including when every test passed.
            _timeline.CreateRecipe(ReproductionRecipe.ObservationKind, Path.GetFileName(modulePath), moduleSha256: null, processId).Write(_observationPath);
            return;
        }

        if (_timeline.Overflowed)
        {
            await _serviceProvider.GetOutputDevice().DisplayAsync(
                this,
                new WarningMessageOutputDeviceData(string.Format(CultureInfo.CurrentCulture, ExtensionResources.RecipeTooLarge, ReproductionRecipe.MaxTests)),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        ReproductionRecipe recipe = _timeline.CreateRecipe(ReproductionRecipe.RecipeKind, Path.GetFileName(modulePath), ComputeSha256(modulePath), processId);
        if (recipe.FailedUids!.Count == 0)
        {
            return;
        }

        string directory = _serviceProvider.GetConfiguration().GetTestResultDirectory();
        string path = Path.Combine(
            directory,
            string.Format(
                CultureInfo.InvariantCulture,
                "{0}_{1:yyyyMMddHHmmssfff}_{2}.repro.json",
                SanitizeFileName(Path.GetFileNameWithoutExtension(modulePath)),
                _serviceProvider.GetClock().UtcNow,
                processId));
        try
        {
            Directory.CreateDirectory(directory);
            recipe.Write(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The recipe is a diagnostic aid: failing to write it must not change the outcome of the test run.
            await _serviceProvider.GetOutputDevice().DisplayAsync(
                this,
                new WarningMessageOutputDeviceData(string.Format(CultureInfo.CurrentCulture, ExtensionResources.RecipeWriteFailed, path, ex.Message)),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await _serviceProvider.GetMessageBus().PublishAsync(
            this,
            new SessionFileArtifact(
                testSessionContext.SessionUid,
                new FileInfo(path),
                ExtensionResources.RecipeArtifactDisplayName,
                ExtensionResources.RecipeArtifactDescription)).ConfigureAwait(false);
        await _serviceProvider.GetOutputDevice().DisplayAsync(
            this,
            new TextOutputDeviceData(string.Format(CultureInfo.CurrentCulture, ExtensionResources.RecipeWritten, recipe.FailedUids.Count, path)),
            cancellationToken).ConfigureAwait(false);
    }

    internal static string? ComputeSha256(string path)
    {
        try
        {
            using var algorithm = SHA256.Create();
            using FileStream stream = File.OpenRead(path);
            return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string SanitizeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        return new string([.. name.Select(c => invalid.Contains(c) ? '_' : c)]);
    }
}
