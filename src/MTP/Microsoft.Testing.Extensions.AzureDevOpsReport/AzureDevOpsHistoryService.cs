// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.AzureDevOpsReport.Resources;
using Microsoft.Testing.Extensions.Reporting;
using Microsoft.Testing.Platform;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions.OutputDevice;
using Microsoft.Testing.Platform.Extensions.TestHost;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Extensions.AzureDevOpsReport;

internal sealed class AzureDevOpsHistoryService : ITestSessionLifetimeHandler, IOutputDeviceDataProducer, IAzureDevOpsHistoryService
{
    // NOTE: Inspect one extra run so the reporter can log when Azure DevOps history exceeds the inspection cap.
    private const int MaxRunsToInspect = 500;

    // NOTE: Request the largest practical result page to minimize Azure DevOps round-trips during session start.
    private const int ResultsPageSize = 1000;

    // NOTE: Bound per-run paging so a single large run cannot keep session startup busy indefinitely.
    private const int MaxResultPagesPerRun = 50;

    // NOTE: Bound the number of duration samples retained per test so the slow-test history feature
    // cannot grow memory without limit on a heavily-run test; p95/p99 are stable well below this cap.
    private const int MaxDurationSamplesPerTest = 1000;

    private static readonly TimeSpan HistoryLoadBudget = TimeSpan.FromSeconds(30);
    private static readonly IReadOnlyDictionary<string, FlakyStats> EmptyStatsByTest = new Dictionary<string, FlakyStats>(StringComparer.OrdinalIgnoreCase);
    private static readonly IReadOnlyDictionary<string, DurationHistoryStats> EmptyDurationStatsByTest = new Dictionary<string, DurationHistoryStats>(StringComparer.OrdinalIgnoreCase);

    private readonly ICommandLineOptions _commandLineOptions;
    private readonly IEnvironment _environment;
    private readonly IClock _clock;
    private readonly IAzureDevOpsHistoryClient _historyClient;
    private readonly ITask _task;
    private readonly IOutputDevice _outputDevice;
    private readonly ILogger _logger;
    private readonly string? _analyticsAssemblyName;
    private int _historyWindowInDays;
    private bool _collectDurations;
    private IReadOnlyDictionary<string, FlakyStats> _statsByTest = EmptyStatsByTest;
    private IReadOnlyDictionary<string, DurationHistoryStats> _durationStatsByTest = EmptyDurationStatsByTest;

    public AzureDevOpsHistoryService(
        ICommandLineOptions commandLineOptions,
        IEnvironment environment,
        IClock clock,
        IAzureDevOpsHistoryClient historyClient,
        ITask task,
        IOutputDevice outputDevice,
        ILoggerFactory loggerFactory)
        : this(commandLineOptions, environment, clock, historyClient, task, outputDevice, loggerFactory, analyticsAssemblyName: null)
    {
    }

    internal AzureDevOpsHistoryService(
        ICommandLineOptions commandLineOptions,
        IEnvironment environment,
        IClock clock,
        IAzureDevOpsHistoryClient historyClient,
        ITask task,
        IOutputDevice outputDevice,
        ILoggerFactory loggerFactory,
        string? analyticsAssemblyName)
    {
        _commandLineOptions = commandLineOptions;
        _environment = environment;
        _clock = clock;
        _historyClient = historyClient;
        _task = task;
        _outputDevice = outputDevice;
        _logger = loggerFactory.CreateLogger<AzureDevOpsHistoryService>();
        _analyticsAssemblyName = analyticsAssemblyName;
    }

    public string Uid => nameof(AzureDevOpsHistoryService);

    public string Version => ExtensionVersion.DefaultSemVer;

    public string DisplayName => AzureDevOpsResources.DisplayName;

    public string Description => AzureDevOpsResources.Description;

    public int HistoryWindowInDays => Volatile.Read(ref _historyWindowInDays);

    public Task<bool> IsEnabledAsync()
        => Task.FromResult(_commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsOptionName)
            && (_commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsFlakyHistory)
                || _commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsSlowTestHistory)));

    public async Task OnTestSessionStartingAsync(ITestSessionContext testSessionContext)
    {
        if (!_commandLineOptions.IsOptionSet(AzureDevOpsCommandLineOptions.AzureDevOpsOptionName)
            || !TryGetHistoryConfiguration(out int historyWindowInDays, out bool collectDurations))
        {
            return;
        }

        _collectDurations = collectDurations;

        if (!AzureDevOpsConstants.IsRunningInAzureDevOps(_environment))
        {
            return;
        }

        if (!TryCreateQuery(historyWindowInDays, out AzureDevOpsHistoryQuery? query, out string? missingVariables))
        {
            await WarnAsync(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.FlakyHistoryMissingEnvironmentWarning, missingVariables), testSessionContext.CancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            CancellationTokenSource? budgetCancellationTokenSource = null;

            try
            {
                using var loadCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(testSessionContext.CancellationToken);
                budgetCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(testSessionContext.CancellationToken);
                Task loadTask = LoadHistoryAsync(query, historyWindowInDays, loadCancellationTokenSource.Token);
                Task budgetTask = _task.Delay(HistoryLoadBudget, budgetCancellationTokenSource.Token);

                if (await Task.WhenAny(loadTask, budgetTask).ConfigureAwait(false) != loadTask)
                {
                    testSessionContext.CancellationToken.ThrowIfCancellationRequested();
#pragma warning disable VSTHRD103 // CancelAsync is unavailable on all target frameworks.
                    loadCancellationTokenSource.Cancel();
#pragma warning restore VSTHRD103
                    ResetHistoryState();
                    await _logger.LogInformationAsync(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.FlakyHistoryLoadTimedOutInfo, (int)HistoryLoadBudget.TotalSeconds)).ConfigureAwait(false);

                    try
                    {
                        await loadTask.ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!testSessionContext.CancellationToken.IsCancellationRequested)
                    {
                    }

                    return;
                }

#pragma warning disable VSTHRD103 // CancelAsync is unavailable on all target frameworks.
                budgetCancellationTokenSource.Cancel();
#pragma warning restore VSTHRD103
                await loadTask.ConfigureAwait(false);
            }
            finally
            {
                budgetCancellationTokenSource?.Dispose();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ResetHistoryState();
            await WarnAsync(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.FlakyHistoryLoadFailedWarning, ex.Message), testSessionContext.CancellationToken).ConfigureAwait(false);
        }
    }

    public Task OnTestSessionFinishingAsync(ITestSessionContext testSessionContext)
        => Task.CompletedTask;

    public bool TryGetStats(string testName, out FlakyStats stats)
    {
        if (RoslynString.IsNullOrWhiteSpace(testName))
        {
            stats = default;
            return false;
        }

        // NOTE: Callers must only query stats after test-session start completes; the published snapshot is empty until then.
        IReadOnlyDictionary<string, FlakyStats> statsByTest = Volatile.Read(ref _statsByTest);
        return statsByTest.TryGetValue(testName, out stats);
    }

    public bool IsLikelyFlaky(string testName, double threshold)
        => TryGetStats(testName, out FlakyStats stats)
            && stats.TotalCount > 0
            && stats.FailureRate >= threshold;

    public bool TryGetDurationStats(string testName, out DurationHistoryStats stats)
    {
        if (RoslynString.IsNullOrWhiteSpace(testName))
        {
            stats = default;
            return false;
        }

        // NOTE: Callers must only query stats after test-session start completes; the published snapshot is empty until then.
        IReadOnlyDictionary<string, DurationHistoryStats> statsByTest = Volatile.Read(ref _durationStatsByTest);
        return statsByTest.TryGetValue(testName, out stats);
    }

    private static string GetCanonicalTestName(AzureDevOpsTestResult result)
    {
        string name = result.AutomatedTestName;
        return result.Comment switch
        {
            string comment when comment.StartsWith(AzureDevOpsLivePublishingConstants.CanonicalTestNameMetadataFamily, StringComparison.Ordinal)
                => !comment.StartsWith(AzureDevOpsLivePublishingConstants.CanonicalTestNameMetadataPrefix, StringComparison.Ordinal)
                    ? throw new NotSupportedException()
                    : int.TryParse(
                comment.Substring(AzureDevOpsLivePublishingConstants.CanonicalTestNameMetadataPrefix.Length),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int length)
            && length > 0
            && length <= name.Length
            && (length == name.Length || name.Substring(length).StartsWith(" (", StringComparison.Ordinal))
                    ? name.Substring(0, length)
                    : throw new FormatException(),
            _ => name,
        };
    }

    private async Task LoadHistoryAsync(AzureDevOpsHistoryQuery query, int historyWindowInDays, CancellationToken cancellationToken)
    {
        if (_analyticsAssemblyName is not null && _historyClient is AzureDevOpsHistoryClient analyticsClient)
        {
            (Dictionary<string, FlakyStats> flaky, Dictionary<string, DurationHistoryStats> durationsByTest) =
                await analyticsClient.GetAnalyticsHistoryAsync(query, _analyticsAssemblyName, _collectDurations, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            Volatile.Write(ref _statsByTest, flaky);
            Volatile.Write(ref _durationStatsByTest, durationsByTest);
            Volatile.Write(ref _historyWindowInDays, historyWindowInDays);
            await _logger.LogInformationAsync(FormattableString.Invariant(
                $"Loaded Azure DevOps Analytics history for {_analyticsAssemblyName}: {flaky.Count} tests with outcomes, {durationsByTest.Count} with durations.")).ConfigureAwait(false);
            return;
        }

        IReadOnlyList<AzureDevOpsTestRun> runs = await _historyClient.GetRunsAsync(query, MaxRunsToInspect + 1, cancellationToken).ConfigureAwait(false);
        if (runs.Count > MaxRunsToInspect)
        {
            await _logger.LogInformationAsync(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.FlakyHistoryRunsCappedInfo, runs.Count, MaxRunsToInspect)).ConfigureAwait(false);
            runs = [.. runs.Take(MaxRunsToInspect)];
        }

        var counts = new Dictionary<string, (int PassCount, int FailCount)>(StringComparer.OrdinalIgnoreCase);
#pragma warning disable IDE0028 // Collection initialization can be simplified - the comparer cannot be passed via a collection expression.
        Dictionary<string, List<double>>? durations = _collectDurations
            ? new Dictionary<string, List<double>>(StringComparer.OrdinalIgnoreCase)
            : null;
#pragma warning restore IDE0028
        foreach (AzureDevOpsTestRun run in runs)
        {
            await AggregateRunResultsAsync(query, run, counts, durations, cancellationToken).ConfigureAwait(false);
        }

        PublishHistoryStats(historyWindowInDays, counts, durations);
    }

    private async Task AggregateRunResultsAsync(
        AzureDevOpsHistoryQuery query,
        AzureDevOpsTestRun run,
        Dictionary<string, (int PassCount, int FailCount)> counts,
        Dictionary<string, List<double>>? durations,
        CancellationToken cancellationToken)
    {
        string? continuationToken = null;
        string? previousContinuationToken = null;
        bool hasSeenContinuationToken = false;
        int skip = 0;

        for (int pageNumber = 0; pageNumber < MaxResultPagesPerRun; pageNumber++)
        {
            AzureDevOpsTestResultsPage page = await _historyClient.GetResultsAsync(query, run.Url, skip, ResultsPageSize, continuationToken, cancellationToken).ConfigureAwait(false);
            foreach (AzureDevOpsTestResult result in page.Results)
            {
                string testName = GetCanonicalTestName(result);
                if (!counts.TryGetValue(testName, out (int PassCount, int FailCount) currentCount))
                {
                    currentCount = default;
                }

                counts[testName] = result.Outcome switch
                {
                    "Passed" => (currentCount.PassCount + 1, currentCount.FailCount),
                    "Failed" => (currentCount.PassCount, currentCount.FailCount + 1),
                    _ => currentCount,
                };

                if (durations is not null && result.DurationMilliseconds is double durationMs && durationMs > 0)
                {
                    if (!durations.TryGetValue(testName, out List<double>? samples))
                    {
                        samples = [];
                        durations[testName] = samples;
                    }

                    if (samples.Count < MaxDurationSamplesPerTest)
                    {
                        samples.Add(durationMs);
                    }
                }
            }

            if (page.Results.Count == 0)
            {
                return;
            }

            if (page.ContinuationToken is null)
            {
                if (hasSeenContinuationToken || page.Results.Count < ResultsPageSize)
                {
                    return;
                }

                skip += page.Results.Count;
                continue;
            }

            if (page.ContinuationToken == previousContinuationToken)
            {
                await _logger.LogWarningAsync(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.FlakyHistoryResultsPagingStoppedWarning, run.Url, MaxResultPagesPerRun)).ConfigureAwait(false);
                return;
            }

            hasSeenContinuationToken = true;
            previousContinuationToken = page.ContinuationToken;
            continuationToken = page.ContinuationToken;
        }

        await _logger.LogWarningAsync(string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.FlakyHistoryResultsPagingStoppedWarning, run.Url, MaxResultPagesPerRun)).ConfigureAwait(false);
    }

    private void PublishHistoryStats(int historyWindowInDays, Dictionary<string, (int PassCount, int FailCount)> counts, Dictionary<string, List<double>>? durations)
    {
        Volatile.Write(ref _historyWindowInDays, historyWindowInDays);
        IReadOnlyDictionary<string, FlakyStats> publishedStats = counts.ToDictionary(
            static keyValuePair => keyValuePair.Key,
            static keyValuePair => new FlakyStats(keyValuePair.Value.PassCount, keyValuePair.Value.FailCount),
            StringComparer.OrdinalIgnoreCase);

        // NOTE: Volatile.Write on a reference atomically publishes the fully materialized dictionary to concurrent readers.
        Volatile.Write(ref _statsByTest, publishedStats);

        if (durations is null)
        {
            Volatile.Write(ref _durationStatsByTest, EmptyDurationStatsByTest);
            return;
        }

        var publishedDurationStats = new Dictionary<string, DurationHistoryStats>(durations.Count, StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, List<double>> entry in durations)
        {
            if (DurationHistoryStats.TryCreate(entry.Value, out DurationHistoryStats stats))
            {
                publishedDurationStats[entry.Key] = stats;
            }
        }

        Volatile.Write(ref _durationStatsByTest, publishedDurationStats);
    }

    private void ResetHistoryState()
    {
        Volatile.Write(ref _historyWindowInDays, 0);

        // NOTE: Volatile.Write on a reference atomically publishes the empty snapshot when history loading is skipped or fails.
        Volatile.Write(ref _statsByTest, EmptyStatsByTest);
        Volatile.Write(ref _durationStatsByTest, EmptyDurationStatsByTest);
    }

    private bool TryGetHistoryConfiguration(out int historyWindowInDays, out bool collectDurations)
    {
        historyWindowInDays = 0;
        collectDurations = false;
        bool anyEnabled = false;

        // Flaky-history and slow-test-history share a single Azure DevOps query to avoid paying for the fetch
        // twice. When both are enabled with different windows we deliberately query the *maximum* of the two
        // windows so neither feature is starved of data; the narrower feature simply ignores the extra days.
        // This means the flaky "in last {N}d" annotation reflects the effective (maximum) window, not necessarily
        // the value passed to --report-azdo-flaky-history when the slow-test window is larger.
        if (TryGetWindowInDays(AzureDevOpsCommandLineOptions.AzureDevOpsFlakyHistory, out int flakyWindow))
        {
            anyEnabled = true;
            historyWindowInDays = Math.Max(historyWindowInDays, flakyWindow);
        }

        if (TryGetWindowInDays(AzureDevOpsCommandLineOptions.AzureDevOpsSlowTestHistory, out int slowWindow))
        {
            anyEnabled = true;
            collectDurations = true;
            historyWindowInDays = Math.Max(historyWindowInDays, slowWindow);
        }

        return anyEnabled;
    }

    private bool TryGetWindowInDays(string optionName, out int windowInDays)
    {
        windowInDays = 0;
        return _commandLineOptions.TryGetOptionArgumentList(optionName, out string[]? arguments)
            && arguments is [string value]
            && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out windowInDays);
    }

    private bool TryCreateQuery(int historyWindowInDays, [NotNullWhen(true)] out AzureDevOpsHistoryQuery? query, [NotNullWhen(false)] out string? missingVariables)
    {
        List<string> missing = [];
        string? collectionUri = GetRequiredEnvironmentVariable("SYSTEM_COLLECTIONURI", missing);
        string? teamProject = GetRequiredEnvironmentVariable("SYSTEM_TEAMPROJECT", missing);
        string? accessToken = GetRequiredEnvironmentVariable("SYSTEM_ACCESSTOKEN", missing);

        // NOTE: Azure Pipelines predefines System.DefinitionId (SYSTEM_DEFINITIONID) but no Build.DefinitionId. The
        // BUILD_DEFINITIONID fallback keeps working for pipelines that defined it explicitly for earlier versions.
        string? buildDefinitionId = _environment.GetEnvironmentVariable("SYSTEM_DEFINITIONID");
        if (RoslynString.IsNullOrWhiteSpace(buildDefinitionId))
        {
            buildDefinitionId = _environment.GetEnvironmentVariable("BUILD_DEFINITIONID");
        }

        if (RoslynString.IsNullOrWhiteSpace(buildDefinitionId))
        {
            missing.Add("SYSTEM_DEFINITIONID");
        }

        if (missing.Count > 0)
        {
            query = null;
            missingVariables = string.Join(", ", missing);
            return false;
        }

        DateTimeOffset now = _clock.UtcNow;
        query = new AzureDevOpsHistoryQuery(collectionUri!, teamProject!, accessToken!, buildDefinitionId!, now.AddDays(-historyWindowInDays), now);
        missingVariables = null;
        return true;
    }

    private string? GetRequiredEnvironmentVariable(string variableName, List<string> missingVariables)
    {
        string? value = _environment.GetEnvironmentVariable(variableName);
        if (RoslynString.IsNullOrWhiteSpace(value))
        {
            missingVariables.Add(variableName);
        }

        return value;
    }

    /// <summary>
    /// Reports a history problem both to the diagnostic log and to the output device, so that users can see why
    /// failures are not annotated without having to enable diagnostic logging.
    /// </summary>
    private async Task WarnAsync(string message, CancellationToken cancellationToken)
    {
        await _logger.LogWarningAsync(message).ConfigureAwait(false);
        try
        {
            await _outputDevice.DisplayAsync(this, new WarningMessageOutputDeviceData(message), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // History is best-effort: losing the console copy of a warning that is already in the diagnostic log is
            // preferable to failing the test session.
            await _logger.LogWarningAsync(ex.ToString()).ConfigureAwait(false);
        }
    }
}
