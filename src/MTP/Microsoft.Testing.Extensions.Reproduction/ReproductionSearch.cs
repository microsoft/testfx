// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.Reproduction.Resources;
using Microsoft.Testing.Platform.Helpers;

namespace Microsoft.Testing.Extensions.Reproduction;

/// <summary>
/// Runs the given tests serially, in order, in a fresh test host and reports what it observed.
/// </summary>
internal delegate Task<ReproductionProbeObservation> ReproductionProbe(
    int run, IReadOnlyList<ReproductionTest> selection, bool forwardOutput, CancellationToken cancellationToken);

internal enum ReproductionVerdict
{
    Reproduced,
    NotReproduced,
    PolluterFound,
    Inconclusive,
    InfrastructureFailure,
    BudgetExhausted,
}

internal sealed class ReproductionProbeObservation(int exitCode, IReadOnlyList<ReproductionTest> tests)
{
    public int ExitCode { get; } = exitCode;

    public IReadOnlyList<ReproductionTest> Tests { get; } = tests;
}

internal sealed class ReproductionResult(ReproductionVerdict verdict, int exitCode, string message, ReproductionTest? polluter = null)
{
    public ReproductionVerdict Verdict { get; } = verdict;

    public int ExitCode { get; } = exitCode;

    public string Message { get; } = message;

    public ReproductionTest? Polluter { get; } = polluter;

    public List<string> Warnings { get; } = [];
}

internal sealed class ReproductionInfrastructureException(string message) : Exception(message);

/// <summary>
/// Replay and polluter-search algorithms. Every verdict is backed by fresh test host runs whose executed
/// tests, order and names are verified against the request, so a misbehaving host cannot produce a verdict.
/// </summary>
internal sealed class ReproductionSearch
{
    private readonly ReproductionTest _target;
    private readonly ReproductionTest[] _prefix;
    private readonly int _maxRuns;
    private readonly ReproductionProbe _probe;
    private readonly Func<string, Task> _progress;

    public ReproductionSearch(ReproductionRecipe recipe, ReproductionTest target, int maxRuns, ReproductionProbe probe, Func<string, Task> progress)
    {
        _target = target;
        _prefix = [.. recipe.Tests!.TakeWhile(test => !ReferenceEquals(test, target))];
        _maxRuns = maxRuns;
        _probe = probe;
        _progress = progress;
    }

    public int Runs { get; private set; }

    public async Task<ReproductionResult> ReplayAsync(CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<ReproductionTest> observed = await ProbeAsync(_prefix, forwardOutput: true, cancellationToken).ConfigureAwait(false);
            string targetName = _target.DisplayName!;
            ReproductionResult result = ReproductionRecipe.IsFailure(observed[observed.Count - 1].Outcome)
                ? new(ReproductionVerdict.Reproduced, (int)ExitCode.AtLeastOneTestFailed, Format(ExtensionResources.ReplayReproduced, targetName, _prefix.Length))
                : new(ReproductionVerdict.NotReproduced, (int)ExitCode.Success, Format(ExtensionResources.ReplayNotReproduced, targetName, _prefix.Length));
            string[] diverged =
            [
                .. _prefix.Zip(observed, (recorded, actual) => (Recorded: recorded, Actual: actual))
                    .Where(pair => pair.Recorded.Outcome != pair.Actual.Outcome)
                    .Select(pair => $"'{pair.Recorded.DisplayName}' ({pair.Recorded.Outcome} -> {pair.Actual.Outcome})"),
            ];
            if (diverged.Length > 0)
            {
                result.Warnings.Add(Format(ExtensionResources.ReplayDiverged, string.Join(", ", diverged)));
            }

            return result;
        }
        catch (SearchStoppedException stopped)
        {
            return stopped.Result;
        }
    }

    public async Task<ReproductionResult> FindPolluterAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await FindPolluterCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SearchStoppedException stopped)
        {
            return stopped.Result;
        }
    }

    private async Task<ReproductionResult> FindPolluterCoreAsync(CancellationToken cancellationToken)
    {
        string targetName = _target.DisplayName!;
        if (await TargetFailsAfterAsync([], cancellationToken).ConfigureAwait(false))
        {
            return Inconclusive(Format(ExtensionResources.SearchFailsAlone, targetName));
        }

        // Skipped tests stay candidates: a skipped outcome can be reported after code ran (for example
        // MSTest maps Assert.Inconclusive to skipped), so it does not prove the test left shared state untouched.
        ReproductionTest[] candidates = [.. _prefix];
        if (candidates.Length == 0)
        {
            return Inconclusive(ExtensionResources.SearchNoCandidate);
        }

        if (!await TargetFailsAfterAsync(candidates, cancellationToken).ConfigureAwait(false))
        {
            return Inconclusive(Format(ExtensionResources.SearchPrefixPassed, targetName));
        }

        while (candidates.Length > 1)
        {
            int middle = candidates.Length / 2;
            ReproductionTest[] left = [.. candidates.Take(middle)];
            ReproductionTest[] right = [.. candidates.Skip(middle)];
            if (await TargetFailsAfterAsync(left, cancellationToken).ConfigureAwait(false))
            {
                candidates = left;
            }
            else if (await TargetFailsAfterAsync(right, cancellationToken).ConfigureAwait(false))
            {
                candidates = right;
            }
            else
            {
                return Inconclusive(Format(ExtensionResources.SearchNoSingleCandidate, candidates.Length));
            }
        }

        // Interleaved controls (pair, alone, pair): a single flaky observation cannot produce a verdict.
        ReproductionTest candidate = candidates[0];
        bool confirmed = await PairFailsAsync(candidate, cancellationToken).ConfigureAwait(false)
            && !await TargetFailsAfterAsync([], cancellationToken).ConfigureAwait(false)
            && await PairFailsAsync(candidate, cancellationToken).ConfigureAwait(false);
        return confirmed
            ? new(ReproductionVerdict.PolluterFound, (int)ExitCode.Success, Format(ExtensionResources.SearchFound, targetName, candidate.DisplayName!), candidate)
            : Inconclusive(ExtensionResources.SearchControlsDisagreed);
    }

    private async Task<bool> PairFailsAsync(ReproductionTest candidate, CancellationToken cancellationToken)
    {
        IReadOnlyList<ReproductionTest> observed = await ProbeAsync([candidate], forwardOutput: false, cancellationToken).ConfigureAwait(false);

        // The candidate must behave as recorded, otherwise the pair does not reflect the original mechanism.
        return observed[0].Outcome == candidate.Outcome
            ? ReproductionRecipe.IsFailure(observed[1].Outcome)
            : throw new SearchStoppedException(Inconclusive(Format(ExtensionResources.SearchCandidateOutcomeChanged, candidate.DisplayName!, candidate.Outcome!, observed[0].Outcome!)));
    }

    private async Task<bool> TargetFailsAfterAsync(IReadOnlyList<ReproductionTest> prefix, CancellationToken cancellationToken)
    {
        IReadOnlyList<ReproductionTest> observed = await ProbeAsync(prefix, forwardOutput: false, cancellationToken).ConfigureAwait(false);
        return ReproductionRecipe.IsFailure(observed[observed.Count - 1].Outcome);
    }

    private async Task<IReadOnlyList<ReproductionTest>> ProbeAsync(
        IReadOnlyList<ReproductionTest> prefix, bool forwardOutput, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Runs >= _maxRuns)
        {
            throw new SearchStoppedException(new(ReproductionVerdict.BudgetExhausted, (int)ExitCode.TestExecutionStoppedAtDeadline, Format(ExtensionResources.RunBudgetExhausted, _maxRuns)));
        }

        int run = ++Runs;
        ReproductionTest[] selection = [.. prefix, _target];
        await _progress(Format(ExtensionResources.ProbeStarted, run, selection.Length)).ConfigureAwait(false);
        ReproductionProbeObservation observation;
        try
        {
            observation = await _probe(run, selection, forwardOutput, cancellationToken).ConfigureAwait(false);
        }
        catch (ReproductionInfrastructureException ex)
        {
            throw new SearchStoppedException(new(ReproductionVerdict.InfrastructureFailure, (int)ExitCode.GenericFailure, ex.Message));
        }

        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<ReproductionTest> observed = observation.Tests;
        if (!observed.Select(test => test.Uid).SequenceEqual(selection.Select(test => test.Uid), StringComparer.Ordinal)
            || !observed.Select(test => test.DisplayName).SequenceEqual(selection.Select(test => test.DisplayName), StringComparer.Ordinal))
        {
            throw new SearchStoppedException(new(ReproductionVerdict.InfrastructureFailure, (int)ExitCode.GenericFailure, Format(ExtensionResources.ProbeSelectionMismatch, run, observation.ExitCode)));
        }

        string targetOutcome = observed[observed.Count - 1].Outcome!;
        if (targetOutcome != ReproductionOutcomes.Passed && !ReproductionRecipe.IsFailure(targetOutcome))
        {
            throw new SearchStoppedException(Inconclusive(Format(ExtensionResources.ProbeTargetOutcome, run, targetOutcome)));
        }

        int expectedExitCode = observed.Any(test => ReproductionRecipe.IsFailure(test.Outcome)) ? (int)ExitCode.AtLeastOneTestFailed : (int)ExitCode.Success;
        if (observation.ExitCode != expectedExitCode)
        {
            throw new SearchStoppedException(new(ReproductionVerdict.InfrastructureFailure, (int)ExitCode.GenericFailure, Format(ExtensionResources.ProbeExitCodeMismatch, run, observation.ExitCode)));
        }

        // The capability promises serial execution; overlapping tests mean the host did not honor it
        // (for example because another filter provider replaced the ordered UID list).
        if (ReproductionTimeline.HasOverlap(observed))
        {
            throw new SearchStoppedException(new(ReproductionVerdict.InfrastructureFailure, (int)ExitCode.GenericFailure, Format(ExtensionResources.ProbeConcurrent, run)));
        }

        // Right tests, right order, but a test was skipped in one run and executed in the other (for example
        // because ordered execution does not apply test dependencies): an order or state effect, not a host failure.
        if (!observed.Take(prefix.Count).Select(IsSkipped).SequenceEqual(prefix.Select(IsSkipped)))
        {
            throw new SearchStoppedException(Inconclusive(Format(ExtensionResources.ProbeSkipMismatch, run)));
        }

        await _progress(Format(ExtensionResources.ProbeCompleted, run, targetOutcome)).ConfigureAwait(false);
        return observed;
    }

    private static bool IsSkipped(ReproductionTest test) => test.Outcome == ReproductionOutcomes.Skipped;

    private static ReproductionResult Inconclusive(string message)
        => new(ReproductionVerdict.Inconclusive, (int)ExitCode.GenericFailure, message);

    private static string Format(string format, params object[] arguments)
        => string.Format(CultureInfo.CurrentCulture, format, arguments);

    private sealed class SearchStoppedException(ReproductionResult result) : Exception(result.Message)
    {
        public ReproductionResult Result { get; } = result;
    }
}
