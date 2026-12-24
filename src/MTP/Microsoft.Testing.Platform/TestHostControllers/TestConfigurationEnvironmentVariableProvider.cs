// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.TestHostControllers;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Resources;

namespace Microsoft.Testing.Platform.TestHostControllers;

/// <summary>
/// Built-in <see cref="ITestHostEnvironmentVariableProvider"/> that reads the
/// <c>environmentVariables</c> and <c>environmentVariableDefaults</c> sections from the loaded
/// <c>testconfig.json</c> file and applies the entries to the test host child process.
/// </summary>
/// <remarks>
/// <para>
/// When either section is present and non-empty, this provider opts in to the test host controller
/// process model: the current process becomes the controller and spawns the actual test host as a
/// child process with the configured environment variables set on <c>ProcessStartInfo</c>. Activation
/// does not depend on which variables are inherited, so the process topology is the same in every
/// environment.
/// </para>
/// <para>
/// <c>environmentVariables</c> entries always override the inherited environment.
/// <c>environmentVariableDefaults</c> entries are applied only when the variable was not inherited or
/// was inherited with an empty value, and must themselves have a non-empty value.
/// </para>
/// </remarks>
[UnsupportedOSPlatform("browser")]
internal sealed class TestConfigurationEnvironmentVariableProvider : ITestHostEnvironmentVariableProvider
{
    internal const string EnvironmentVariablesSectionName = "environmentVariables";
    internal const string EnvironmentVariableDefaultsSectionName = "environmentVariableDefaults";

    // The controller always reserves these names and locks them, so a default could never apply.
    private static readonly string[] ReservedVariableNames =
    [
        EnvironmentVariableConstants.TESTINGPLATFORM_DEADLINE,
        EnvironmentVariableConstants.TESTINGPLATFORM_DEADLINE_STOP_MARGIN,
        EnvironmentVariableConstants.TESTINGPLATFORM_DEADLINE_DUMP_MARGIN,
    ];

    private readonly AggregatedConfiguration _configuration;
    private IReadOnlyList<KeyValuePair<string, string?>>? _entries;
    private IReadOnlyList<KeyValuePair<string, string?>>? _defaults;

    public TestConfigurationEnvironmentVariableProvider(IConfiguration configuration)
        => _configuration = (AggregatedConfiguration)configuration;

    public string Uid => nameof(TestConfigurationEnvironmentVariableProvider);

    public string Version => PlatformVersion.Version;

    public string DisplayName => PlatformResources.TestConfigurationEnvironmentVariableProviderDisplayName;

    public string Description => PlatformResources.TestConfigurationEnvironmentVariableProviderDescription;

    public Task<bool> IsEnabledAsync()
    {
        // Clear any cached entries from a previous call so we never apply stale state if the
        // method is invoked more than once on the same instance.
        _entries = null;
        _defaults = null;

        IReadOnlyList<KeyValuePair<string, string?>> entries = _configuration.GetTestConfigJsonSection(EnvironmentVariablesSectionName);
        IReadOnlyList<KeyValuePair<string, string?>> defaults = _configuration.GetTestConfigJsonSection(EnvironmentVariableDefaultsSectionName, rejectNullValues: true);
        if (entries.Count == 0 && defaults.Count == 0)
        {
            return Task.FromResult(false);
        }

        // Validate names upfront to surface configuration errors before the test host process is
        // launched. ProcessStartInfo.EnvironmentVariables would otherwise throw later with a
        // less actionable error.
        StringComparer comparer = GetEnvironmentVariableComparer();

        // JSON keys are already case-insensitive within a section on every OS, so overlap between the
        // two sections is checked the same way to keep a committed file valid on all platforms.
        var forcedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, string?> entry in entries)
        {
            ValidateName(entry.Key);
            forcedNames.Add(entry.Key);
        }

        var reservedNames = new HashSet<string>(ReservedVariableNames, comparer);
        foreach (KeyValuePair<string, string?> entry in defaults)
        {
            ValidateDefaultName(entry.Key);
            if (reservedNames.Contains(entry.Key))
            {
                throw new FormatException(string.Format(
                    CultureInfo.InvariantCulture,
                    PlatformResources.TestConfigurationEnvironmentVariableDefaultReservedErrorMessage,
                    entry.Key));
            }

            if (forcedNames.Contains(entry.Key))
            {
                throw new FormatException(string.Format(
                    CultureInfo.InvariantCulture,
                    PlatformResources.TestConfigurationEnvironmentVariableDefaultAlsoForcedErrorMessage,
                    entry.Key));
            }

            // An empty default could never be told apart from an inherited empty value, which the
            // default replaces, so it is a configuration error rather than a silent no-op.
            if (RoslynString.IsNullOrEmpty(entry.Value))
            {
                throw new FormatException(string.Format(
                    CultureInfo.InvariantCulture,
                    PlatformResources.TestConfigurationEnvironmentVariableDefaultEmptyValueErrorMessage,
                    entry.Key));
            }
        }

        _entries = entries;
        _defaults = defaults;
        return Task.FromResult(true);
    }

    public Task UpdateAsync(IEnvironmentVariables environmentVariables)
    {
        if (_entries is null || _defaults is null)
        {
            return Task.CompletedTask;
        }

        foreach (KeyValuePair<string, string?> entry in _entries)
        {
            // We deliberately leave the variable unlocked so other providers (e.g. runsettings
            // via the VSTest bridge, or user-registered providers) can still override the value
            // by registering after us in the test application builder.
            environmentVariables.SetVariable(new EnvironmentVariable(
                entry.Key,
                entry.Value ?? string.Empty,
                isSecret: false,
                isLocked: false));
        }

        // This provider runs first among configured providers, so at this point the bag holds only
        // the inherited environment and the reserved names rejected above. Forced names are rejected
        // too, so an entry here was inherited. Like ${VAR:-default}, an inherited empty value is
        // treated as missing: it usually comes from an unset CI secret rather than a deliberate choice.
        foreach (KeyValuePair<string, string?> entry in _defaults)
        {
            if (!environmentVariables.TryGetVariable(entry.Key, out OwnedEnvironmentVariable? inherited)
                || RoslynString.IsNullOrEmpty(inherited.Value))
            {
                environmentVariables.SetVariable(new EnvironmentVariable(
                    entry.Key,
                    entry.Value ?? string.Empty,
                    isSecret: false,
                    isLocked: false));
            }
        }

        return Task.CompletedTask;
    }

    public Task<ValidationResult> ValidateTestHostEnvironmentVariablesAsync(IReadOnlyEnvironmentVariables environmentVariables)
        => ValidationResult.ValidTask;

    private static StringComparer GetEnvironmentVariableComparer()
        => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    private static void ValidateName(string name)
    {
        if (RoslynString.IsNullOrEmpty(name))
        {
            throw new FormatException(PlatformResources.TestConfigurationEnvironmentVariableNameCannotBeEmptyErrorMessage);
        }

        if (ContainsInvalidNameCharacter(name))
        {
            throw new FormatException(string.Format(
                CultureInfo.InvariantCulture,
                PlatformResources.TestConfigurationEnvironmentVariableInvalidNameErrorMessage,
                name));
        }
    }

    private static void ValidateDefaultName(string name)
    {
        if (RoslynString.IsNullOrEmpty(name))
        {
            throw new FormatException(PlatformResources.TestConfigurationEnvironmentVariableDefaultNameCannotBeEmptyErrorMessage);
        }

        if (ContainsInvalidNameCharacter(name))
        {
            throw new FormatException(string.Format(
                CultureInfo.InvariantCulture,
                PlatformResources.TestConfigurationEnvironmentVariableDefaultInvalidNameErrorMessage,
                name));
        }
    }

    private static bool ContainsInvalidNameCharacter(string name)
    {
        for (int i = 0; i < name.Length; i++)
        {
            if (name[i] is '=' or '\0')
            {
                return true;
            }
        }

        return false;
    }
}
