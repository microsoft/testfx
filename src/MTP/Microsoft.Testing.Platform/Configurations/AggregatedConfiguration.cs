// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions.CommandLine;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Platform.Configurations;

internal sealed class AggregatedConfiguration(
    IConfigurationProvider[] configurationProviders,
    ITestApplicationModuleInfo testApplicationModuleInfo,
    IFileSystem fileSystem,
    IEnvironment environment,
    CommandLineParseResult commandLineParseResult) : IConfigurationRoot
{
    private static readonly string[] ComputedConfigurationKeys =
    [
        PlatformConfigurationConstants.PlatformCurrentWorkingDirectory,
        PlatformConfigurationConstants.PlatformResultDirectory,
        PlatformConfigurationConstants.PlatformTestHostWorkingDirectory,
    ];

    public const string DefaultTestResultFolderName = "TestResults";
    private readonly IConfigurationProvider[] _configurationProviders = configurationProviders;
    private readonly ITestApplicationModuleInfo _testApplicationModuleInfo = testApplicationModuleInfo;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IEnvironment _environment = environment;
    private readonly CommandLineParseResult _commandLineParseResult = commandLineParseResult;
    private string? _resultsDirectory;
    private string? _currentWorkingDirectory;

    public string? this[string key]
    {
        get
        {
            if (key == PlatformConfigurationConstants.PlatformResultDirectory)
            {
                _resultsDirectory = GetResultsDirectoryCore(_commandLineParseResult);
                return _resultsDirectory;
            }

            if (key is PlatformConfigurationConstants.PlatformCurrentWorkingDirectory or PlatformConfigurationConstants.PlatformTestHostWorkingDirectory)
            {
                _currentWorkingDirectory = GetCurrentWorkingDirectoryCore();
                return _currentWorkingDirectory;
            }

            // Fallback to calculating from configuration providers.
            return CalculateFromConfigurationProviders(key);
        }
    }

    public IConfigurationSection GetSection(string key)
    {
        _ = key ?? throw new ArgumentNullException(nameof(key));
        return new ConfigurationSection(this, key);
    }

    public IEnumerable<IConfigurationSection> GetChildren() => GetChildren(parentPath: null);

    internal IEnumerable<IConfigurationSection> GetChildren(string? parentPath)
    {
        List<string> childKeys = [];
        HashSet<string> seenChildKeys = [with(StringComparer.OrdinalIgnoreCase)];

        AddChildKeys(ConfigurationProviderHelpers.GetChildKeys(ComputedConfigurationKeys, parentPath));

        foreach (IHierarchicalConfigurationProvider hierarchicalProvider in _configurationProviders.OfType<IHierarchicalConfigurationProvider>())
        {
            AddChildKeys(hierarchicalProvider.GetChildKeys(parentPath));
        }

        childKeys.Sort(ConfigurationKeyComparer.Instance);

        var children = new IConfigurationSection[childKeys.Count];
        for (int i = 0; i < childKeys.Count; i++)
        {
            string path = parentPath is null
                ? childKeys[i]
                : parentPath + PlatformConfigurationConstants.KeyDelimiter + childKeys[i];
            children[i] = new ConfigurationSection(this, path);
        }

        return children;

        void AddChildKeys(IEnumerable<string> keys)
        {
            foreach (string childKey in keys)
            {
                if (seenChildKeys.Add(childKey))
                {
                    childKeys.Add(childKey);
                }
            }
        }
    }

    internal bool TryGetSectionValue(string key, out string? value)
    {
        string? computedKey = ComputedConfigurationKeys.FirstOrDefault(
            computedKey => string.Equals(computedKey, key, StringComparison.OrdinalIgnoreCase));
        if (computedKey is not null)
        {
            value = this[computedKey];
            return true;
        }

        foreach (IConfigurationProvider provider in _configurationProviders)
        {
            if (provider is IHierarchicalConfigurationProvider hierarchicalProvider)
            {
                if (hierarchicalProvider.TryGetScalar(key, out value))
                {
                    return true;
                }
            }
            else if (provider.TryGet(key, out value))
            {
                return true;
            }
        }

        value = null;
        return false;
    }

    private string? CalculateFromConfigurationProviders(string key)
    {
        foreach (IConfigurationProvider source in _configurationProviders)
        {
            if (source.TryGet(key, out string? value))
            {
                return value;
            }
        }

        return null;
    }

    public /* for testing */ void SetCurrentWorkingDirectory(string workingDirectory) =>
        _currentWorkingDirectory = workingDirectory;

    /// <summary>
    /// Resolves the value of a command-line option across all registered providers at the
    /// <em>option</em> granularity (not per-key), so that CLI provider entries fully shadow
    /// JSON entries for the same option even when the storage shapes don't overlap (e.g.,
    /// CLI <c>--list-tests</c> with no args vs. JSON <c>"list-tests": ["json"]</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Providers are walked in registration order; the first one that has any data for
    /// <paramref name="optionName"/> wins and its values are returned exclusively. A bare
    /// boolean <c>"false"</c> at a winning provider is treated as an explicit disable and
    /// short-circuits the search.
    /// </para>
    /// <para>
    /// Provider contract assumptions for the <c>commandLineOptions:*</c> section
    /// (issue #6349):
    /// <list type="bullet">
    ///   <item><description><c>TryGet</c> returning <c>true</c> with a <c>null</c> value is
    ///   treated as if the key were absent at this provider — a custom provider that wants
    ///   to explicitly shadow lower providers must return either the boolean string
    ///   <c>"False"</c> (disable) or a non-null argument value.</description></item>
    ///   <item><description>Indexed argument entries are required to be contiguous starting
    ///   at <c>:0</c>. A gap stops collection — sparse arrays will silently truncate. The
    ///   JSON provider always emits contiguous indices for arrays.</description></item>
    /// </list>
    /// </para>
    /// </remarks>
    /// <param name="optionName">Option name with or without leading <c>--</c>.</param>
    /// <param name="isSet">Set to <c>true</c> if any provider reports the option as set.</param>
    /// <param name="arguments">Empty for zero-arity / disabled, otherwise the argument list
    /// from the winning provider.</param>
    /// <returns><c>true</c> if any provider had any data for the option (even an explicit
    /// disable); <c>false</c> if no provider mentioned the option.</returns>
    internal bool TryGetCommandLineOptionFromProviders(string optionName, out bool isSet, out string[] arguments)
    {
        string baseKey = PlatformConfigurationConstants.CommandLineOptionsSectionName
            + PlatformConfigurationConstants.KeyDelimiter
            + optionName.Trim(CommandLineParseResult.OptionPrefix);

        foreach (IConfigurationProvider provider in _configurationProviders)
        {
            // Try indexed entries first (multi/single value options).
            List<string>? collected = null;
            int index = 0;
            while (provider.TryGet(baseKey + PlatformConfigurationConstants.KeyDelimiter + index.ToString(CultureInfo.InvariantCulture), out string? indexed)
                && indexed is not null)
            {
                collected ??= [];
                collected.Add(indexed);
                index++;
            }

            if (collected is { Count: > 0 })
            {
                isSet = true;
                arguments = [.. collected];
                return true;
            }

            // Bare key (zero-arity presence marker, or a scalar JSON value).
            if (provider.TryGet(baseKey, out string? bare) && bare is not null)
            {
                if (bool.TryParse(bare, out bool boolValue))
                {
                    isSet = boolValue;
                    arguments = [];
                    return true;
                }

                isSet = true;
                arguments = [bare];
                return true;
            }
        }

        isSet = false;
        arguments = [];
        return false;
    }

    /// <summary>
    /// Resolves a passive command-line option default without changing the option's active state.
    /// </summary>
    internal bool TryGetCommandLineOptionDefaultFromProviders(string optionName, out string[] arguments)
    {
        string baseKey = PlatformConfigurationConstants.CommandLineOptionDefaultsSectionName
            + PlatformConfigurationConstants.KeyDelimiter
            + optionName.Trim(CommandLineParseResult.OptionPrefix);

        foreach (IConfigurationProvider provider in _configurationProviders)
        {
            List<string>? collected = null;
            int index = 0;
            while (provider.TryGet(baseKey + PlatformConfigurationConstants.KeyDelimiter + index.ToString(CultureInfo.InvariantCulture), out string? indexed)
                && indexed is not null)
            {
                collected ??= [];
                collected.Add(indexed);
                index++;
            }

            if (collected is { Count: > 0 })
            {
                arguments = [.. collected];
                return true;
            }

            if (provider.TryGet(baseKey, out string? scalar) && scalar is not null)
            {
                arguments = [scalar];
                return true;
            }
        }

        arguments = [];
        return false;
    }

    /// <summary>
    /// Returns the immediate (one-level) string entries declared under <paramref name="sectionName"/>
    /// in the loaded testconfig.json file. Returns an empty list if no JSON configuration source is
    /// active or the section is absent. JSON <c>null</c> and empty string entries are rejected when
    /// <paramref name="rejectNullOrEmptyValues"/> is <see langword="true"/>.
    /// </summary>
    internal IReadOnlyList<KeyValuePair<string, string?>> GetTestConfigJsonSection(string sectionName, bool rejectNullOrEmptyValues = false)
    {
        JsonConfigurationSource.JsonConfigurationProvider? jsonProvider = _configurationProviders
            .OfType<JsonConfigurationSource.JsonConfigurationProvider>()
            .FirstOrDefault();

        return jsonProvider?.GetSection(sectionName, rejectNullOrEmptyValues) ?? [];
    }

    /// <summary>
    /// Returns the typed command-line option entries declared in the loaded testconfig.json file.
    /// Returns an empty list if no JSON configuration source is active or the section is absent.
    /// Throws <see cref="FormatException"/> if the section contains an unsupported shape (see
    /// <see cref="JsonConfigurationSource.JsonConfigurationProvider.EnumerateCommandLineOptions"/>).
    /// </summary>
    internal IReadOnlyList<JsonCommandLineOptionEntry> EnumerateJsonCommandLineOptions()
    {
        JsonConfigurationSource.JsonConfigurationProvider? jsonProvider = _configurationProviders
            .OfType<JsonConfigurationSource.JsonConfigurationProvider>()
            .FirstOrDefault();

        return jsonProvider?.EnumerateCommandLineOptions() ?? [];
    }

    /// <summary>
    /// Returns the typed passive command-line option defaults declared in the loaded testconfig.json file.
    /// </summary>
    internal IReadOnlyList<JsonCommandLineOptionEntry> EnumerateJsonCommandLineOptionDefaults()
    {
        JsonConfigurationSource.JsonConfigurationProvider? jsonProvider = _configurationProviders
            .OfType<JsonConfigurationSource.JsonConfigurationProvider>()
            .FirstOrDefault();

        return jsonProvider?.EnumerateCommandLineOptionDefaults() ?? [];
    }

    /// <summary>
    /// Normalizes JSON-sourced scalar command-line option entries to the indexed shape for any
    /// option in <paramref name="optionByName"/> with <see cref="ArgumentArity.Min"/> &gt;= 1,
    /// so that subsequent <see cref="TryGetCommandLineOptionFromProviders"/> and validator passes
    /// see a uniform representation. See
    /// <see cref="JsonConfigurationSource.JsonConfigurationProvider.NormalizeCommandLineOptionScalars"/>
    /// for the full rationale.
    /// </summary>
    /// <remarks>
    /// A no-op when no JSON configuration source is registered. Safe to call at most once after
    /// the option registry is fully assembled and before any consumer reads command-line option
    /// values from <see cref="IConfiguration"/>.
    /// </remarks>
    internal void NormalizeJsonCommandLineOptionScalars(IReadOnlyDictionary<string, CommandLineOption> optionByName)
    {
        JsonConfigurationSource.JsonConfigurationProvider? jsonProvider = _configurationProviders
            .OfType<JsonConfigurationSource.JsonConfigurationProvider>()
            .FirstOrDefault();

        jsonProvider?.NormalizeCommandLineOptionScalars(optionByName);
    }

    public async Task CheckTestResultsDirectoryOverrideAndCreateItAsync(IFileLoggerProvider? fileLoggerProvider)
    {
        string resultsDirectory = this[PlatformConfigurationConstants.PlatformResultDirectory]!;
        if (_commandLineParseResult.IsOptionSet(PlatformCommandLineProvider.TestHostControllerPIDOptionKey))
        {
            // The controller owns the user-selected results directory. A sandboxed or remote test host
            // may not be able to access that path, and controller-side report/lifetime extensions publish
            // the final artifacts there. Anchor relative paths before tests can change the working
            // directory, without touching the filesystem from the child process.
            _resultsDirectory = Path.GetFullPath(resultsDirectory);
            return;
        }

        _resultsDirectory = _fileSystem.CreateDirectory(resultsDirectory);

        // In case of the result directory is overridden by the config file we move logs to it.
        // This can happen in case of VSTest mode where the result directory is set to a different location.
        // This behavior is non documented and we reserve the right to change it in the future.
        if (fileLoggerProvider is not null)
        {
            await fileLoggerProvider.CheckLogFolderAndMoveToTheNewIfNeededAsync(_resultsDirectory).ConfigureAwait(false);
        }
    }

    private string GetResultsDirectoryCore(CommandLineParseResult commandLineParseResult)
    {
        // We already calculated it before, or was set by unit tests via SetCurrentWorkingDirectory.
        if (_resultsDirectory is not null)
        {
            return _resultsDirectory;
        }

        // NOTE: It's important to consider the `--results-directory` option before the configurations.
        // It makes more sense to respect it first, and is also relevant for Retry extension.
        // Consider user is setting ResultsDirectory in configuration file.
        // When tests are retried, we re-run the executable again, but we pass --results-directory containing the folder where the current retry attempt
        // results should be stored. But we will also still pass configuration file (e.g, runsettings via --settings) that the user originally specified.
        // In that case, we will want to respect --results-directory.
        //
        // When the CLI configuration source is registered (the default host path), consult the
        // unified command-line view first so a value supplied either via CLI or via
        // testconfig.json's "commandLineOptions:results-directory" (issue #6349) is honored with
        // the same priority. CLI still wins over JSON because the CLI provider is Order=0.
        //
        // When the CLI source is NOT registered (test-only callers that build AggregatedConfiguration
        // by hand), fall back to the legacy parseResult-first behavior so we don't silently demote
        // CLI precedence behind any other provider that happens to expose the same key.
        bool cliSourceRegistered = false;
        foreach (IConfigurationProvider provider in _configurationProviders)
        {
            if (provider is CommandLineConfigurationProvider)
            {
                cliSourceRegistered = true;
                break;
            }
        }

        if (cliSourceRegistered
            && TryGetCommandLineOptionFromProviders(PlatformCommandLineProvider.ResultDirectoryOptionKey, out bool resultDirIsSet, out string[] resultDirArgs)
            && resultDirIsSet
            && resultDirArgs.Length > 0)
        {
            return resultDirArgs[0];
        }

        // Fallback for legacy callers without the CLI source registered: read directly from the
        // original parse result so explicit CLI wins over any custom provider for this option.
        if (commandLineParseResult.TryGetOptionArgumentList(PlatformCommandLineProvider.ResultDirectoryOptionKey, out string[]? resultDirectoryArg))
        {
            return resultDirectoryArg[0];
        }

        // If not specified by command line, then use the configuration providers.
        // And finally fallback to DefaultTestResultFolderName relative to the current working directory.
        // Note: PlatformCurrentWorkingDirectory already incorporates DOTNET_CLI_TEST_COMMAND_WORKING_DIRECTORY
        // (via GetCurrentWorkingDirectoryCore), so we don't need to check that env var separately here.
        return CalculateFromConfigurationProviders(PlatformConfigurationConstants.PlatformResultDirectory)
            ?? Path.Combine(this[PlatformConfigurationConstants.PlatformCurrentWorkingDirectory]!, DefaultTestResultFolderName);
    }

    private string GetCurrentWorkingDirectoryCore()
    {
        // If the value is already set, use that.
        if (_currentWorkingDirectory is not null)
        {
            return _currentWorkingDirectory;
        }

        // If first time calculating it, prefer the value from configuration,
        string? fromConfig = CalculateFromConfigurationProviders(PlatformConfigurationConstants.PlatformCurrentWorkingDirectory);
        if (fromConfig is not null)
        {
            return fromConfig;
        }

        // then check if dotnet test working directory is set (to keep PlatformCurrentWorkingDirectory and
        // PlatformResultDirectory consistent when running under 'dotnet test'),
        string? dotnetTestCwd = _environment.GetEnvironmentVariable(EnvironmentVariableConstants.DOTNET_CLI_TEST_COMMAND_WORKING_DIRECTORY);
        if (!RoslynString.IsNullOrWhiteSpace(dotnetTestCwd))
        {
            return dotnetTestCwd;
        }

        // then fallback to the actual working directory.
        return _testApplicationModuleInfo.GetCurrentTestApplicationDirectory();
    }

    private sealed class ConfigurationKeyComparer : IComparer<string>
    {
        public static readonly ConfigurationKeyComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            if (y is null)
            {
                return 1;
            }

            bool xIsInteger = int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out int xInteger);
            bool yIsInteger = int.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out int yInteger);

            if (xIsInteger && yIsInteger)
            {
                int integerComparison = xInteger.CompareTo(yInteger);
                return integerComparison != 0
                    ? integerComparison
                    : StringComparer.OrdinalIgnoreCase.Compare(x, y);
            }

            return xIsInteger
                ? -1
                : yIsInteger
                    ? 1
                    : StringComparer.OrdinalIgnoreCase.Compare(x, y);
        }
    }
}
