// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json;

namespace FlakyRepro;

internal sealed class ReplaySearch(PrototypeOptions options)
{
    private static readonly TimeSpan ChildCap = TimeSpan.FromSeconds(30);
    private int _runs;
    private string _targetName = string.Empty;

    internal async Task<int> RunAsync()
    {
        // The deadline covers recipe loading and hashing as well as every child.
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(options.BudgetSeconds));
        ConsoleCancelEventHandler cancel = (_, args) =>
        {
            args.Cancel = true;
            try
            {
                deadline.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The search already finished.
            }
        };
        Console.CancelKeyPress += cancel;
        string directory = Path.Combine(Path.GetTempPath(), $"flaky-repro-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            return await RunCoreAsync(directory, deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            throw new BudgetExhaustedException($"Search deadline of {options.BudgetSeconds} seconds reached or cancellation requested; no verdict.");
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Warning: could not delete probe directory '{directory}': {exception.Message}");
            }
        }
    }

    private async Task<int> RunCoreAsync(string directory, CancellationToken cancellationToken)
    {
        // Recipe loading and hashing are synchronous; awaiting them on the pool lets the deadline
        // and Ctrl+C abandon a stalled read (for example on a network share).
        Recipe recipe = await Task.Run(() => Recipe.Read(options.ReproPath!), cancellationToken).WaitAsync(cancellationToken);
        string target = options.TargetUid ?? recipe.FailedUids[0];
        if (!recipe.FailedUids.Contains(target, StringComparer.Ordinal))
        {
            throw new ArgumentException("Selected UID is not a recorded failure.");
        }

        TimelineEntry recordedTarget = recipe.Timeline.Single(entry => entry.Uid == target);
        _targetName = recordedTarget.Name;
        if (recordedTarget.Outcome != "failed")
        {
            throw new ArgumentException("Only failed-test targets are replayable by this prototype; error/timeout needs a separate oracle.");
        }

        TimelineEntry[] prefix = recipe.Timeline.TakeWhile(entry => entry.Uid != target).ToArray();
        if (!options.FindPolluter)
        {
            Probe replay = await ProbeAsync(prefix, target, directory, cancellationToken);
            string[] diverged = prefix.Zip(replay.Prefix)
                .Where(pair => pair.First.Outcome != pair.Second.Outcome)
                .Select(pair => $"{pair.First.Name} ({pair.First.Outcome} -> {pair.Second.Outcome})")
                .ToArray();
            cancellationToken.ThrowIfCancellationRequested();
            if (!replay.TargetFailed)
            {
                Console.WriteLine("Replay did not reproduce: the target passed after the recorded prefix. Timing, concurrency, or external state may differ.");
                return PrototypeExitCodes.Inconclusive;
            }

            if (diverged.Length > 0)
            {
                Console.WriteLine($"Replay diverged: the target failed again, but prefix outcomes differ from the recording: {string.Join(", ", diverged)}.");
                return PrototypeExitCodes.Inconclusive;
            }

            Console.WriteLine("Replay: the target failed again after the recorded prefix, with identical prefix outcomes. Failure equivalence (same assertion) is not checked.");
            return 2;
        }

        if ((await ProbeAsync([], target, directory, cancellationToken)).TargetFailed)
        {
            Console.WriteLine("Inconclusive: target fails alone; order dependence is not established.");
            return PrototypeExitCodes.Inconclusive;
        }

        // Skipped tests never execute their body, so they are never candidates.
        TimelineEntry[] candidates = prefix.Where(entry => entry.Outcome != "skipped").ToArray();
        if (!(await ProbeAsync(candidates, target, directory, cancellationToken)).TargetFailed)
        {
            Console.WriteLine("Inconclusive: the executed prefix did not reproduce. Timing/concurrency is only a hypothesis.");
            return PrototypeExitCodes.Inconclusive;
        }

        while (candidates.Length > 1)
        {
            int middle = candidates.Length / 2;
            TimelineEntry[] left = candidates[..middle];
            TimelineEntry[] right = candidates[middle..];
            if ((await ProbeAsync(left, target, directory, cancellationToken)).TargetFailed)
            {
                candidates = left;
            }
            else if ((await ProbeAsync(right, target, directory, cancellationToken)).TargetFailed)
            {
                candidates = right;
            }
            else
            {
                Console.WriteLine("Inconclusive: neither half reproduces; joint dependency or nondeterminism. No single polluter observed.");
                return PrototypeExitCodes.Inconclusive;
            }
        }

        if (candidates.Length == 0)
        {
            Console.WriteLine("Inconclusive: no executed predecessor can explain the failure.");
            return PrototypeExitCodes.Inconclusive;
        }

        // Interleaved controls: pair, standalone, pair. One flaky observation cannot produce a verdict.
        // The candidate must also behave as recorded, so the pair reflects the original mechanism.
        TimelineEntry candidate = candidates[0];
        bool pairFailed = await PairFailsAsync(candidate, target, directory, cancellationToken);
        bool alonePassed = pairFailed && !(await ProbeAsync([], target, directory, cancellationToken)).TargetFailed;
        bool pairFailedAgain = alonePassed && await PairFailsAsync(candidate, target, directory, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!pairFailedAgain)
        {
            Console.WriteLine("Inconclusive: interleaved pair/standalone controls disagreed; likely nondeterminism.");
            return PrototypeExitCodes.Inconclusive;
        }

        Console.WriteLine($"Observed failing pair: {target} fails after {candidate.Uid} ({candidate.Name}); 2/2 pair runs failed, 2/2 standalone runs passed.");
        Console.WriteLine($"Two-test repro: {Recipe.HostCommand} --filter-uid {candidate.Uid} {target}");
        Console.WriteLine($"Search used {_runs} fresh host processes. The pair was consistent in 2/2 interleaved samples; this is not proof of unique causality.");
        return 0;
    }

    private async Task<bool> PairFailsAsync(TimelineEntry candidate, string target, string directory, CancellationToken cancellationToken)
    {
        Probe pair = await ProbeAsync([candidate], target, directory, cancellationToken);
        return pair.Prefix[0].Outcome == candidate.Outcome
            ? pair.TargetFailed
            : throw new InconclusiveException($"candidate {candidate.Name} was recorded as {candidate.Outcome} but {pair.Prefix[0].Outcome} in the pair; a different mechanism may be involved.");
    }

    private async Task<Probe> ProbeAsync(TimelineEntry[] prefix, string target, string directory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (++_runs > options.MaxRuns)
        {
            throw new BudgetExhaustedException($"Run budget of {options.MaxRuns} exhausted; no polluter verdict.");
        }

        string observation = Path.Combine(directory, $"observation-{_runs}.json");
        string selection = Path.Combine(directory, $"selection-{_runs}.txt");
        string[] selected = [.. prefix.Select(entry => entry.Uid), target];

        // A file carries the selection so large prefixes do not hit the OS command-line limit.
        Recipe.WriteSelection(selection, selected);
        ProcessStartInfo start = new(Environment.ProcessPath ?? throw new InvalidOperationException("Process path unavailable."))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        if (string.Equals(Path.GetFileNameWithoutExtension(start.FileName), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add(typeof(Recipe).Assembly.Location);
        }

        foreach (string argument in new[] { "--output", directory, "--prototype-observation", observation, "--prototype-selection", selection })
        {
            start.ArgumentList.Add(argument);
        }

        if (options.ChildDelaySeconds > 0)
        {
            start.ArgumentList.Add("--prototype-delay-seconds");
            start.ArgumentList.Add(options.ChildDelaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        using CancellationTokenSource childDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        childDeadline.CancelAfter(ChildCap);
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not launch child host.");
        Console.WriteLine($"Probe {_runs} launched (pid {process.Id}).");
        using StreamReader stdoutReader = process.StandardOutput;
        using StreamReader stderrReader = process.StandardError;
        Task stdout = stdoutReader.BaseStream.CopyToAsync(Stream.Null, childDeadline.Token);
        // Child output can contain test data; it is drained, never echoed.
        Task stderr = stderrReader.BaseStream.CopyToAsync(Stream.Null, childDeadline.Token);
        try
        {
            await process.WaitForExitAsync(childDeadline.Token);
            await stdout;
            await stderr;
        }
        catch (Exception exception)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            using CancellationTokenSource cleanupDeadline = new(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(cleanupDeadline.Token);
            await Task.WhenAll(stdout, stderr).ContinueWith(_ => { }, TaskScheduler.Default);
            if (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                throw new BudgetExhaustedException($"Probe {_runs} exceeded the {ChildCap.TotalSeconds}-second per-child cap and was killed.");
            }

            throw;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(observation))
        {
            throw new InvalidOperationException($"Child produced no observations (exit {process.ExitCode}); no target verdict.");
        }

        Recipe observed;
        try
        {
            observed = JsonSerializer.Deserialize<Recipe>(File.ReadAllText(observation), Recipe.JsonOptions)
                ?? throw new InvalidDataException("Child observation is null.");
            observed.Validate(requireFailures: false);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException or ArgumentException)
        {
            // The input recipe was already validated; a bad child observation is an infrastructure failure.
            throw new InvalidOperationException($"Child observation invalid (exit {process.ExitCode}): {exception.Message} No target verdict.", exception);
        }

        TimelineEntry[] observedPrefix = observed.Timeline.Take(prefix.Length).ToArray();
        TimelineEntry observedTarget = observed.Timeline[^1];
        if (!observed.Timeline.Select(entry => entry.Uid).SequenceEqual(selected)
            || !observed.Timeline.Select(entry => entry.Name).SequenceEqual([.. prefix.Select(entry => entry.Name), _targetName])
            || process.ExitCode != (observed.FailedUids.Length > 0 ? 2 : 0))
        {
            throw new InvalidOperationException($"Child execution/order/outcome mismatch (exit {process.ExitCode}); no target verdict.");
        }

        // Executed the right tests in the right order, but they behaved differently: an order or
        // state effect, so inconclusive rather than an infrastructure failure.
        if (!observedPrefix.Select(entry => entry.Outcome == "skipped").SequenceEqual(prefix.Select(entry => entry.Outcome == "skipped")))
        {
            throw new InconclusiveException($"probe {_runs} skipped/executed status differs from the recording; no target verdict.");
        }

        if (observedTarget.Outcome is not ("passed" or "failed"))
        {
            throw new InconclusiveException($"probe {_runs} target ended as {observedTarget.Outcome}, not passed/failed; no target verdict.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        bool failed = observedTarget.Outcome == "failed";
        int executed = observed.Timeline.Count(entry => entry.Outcome != "skipped");
        Console.WriteLine($"Probe {_runs}: {selected.Length} selected, {executed} executed; target {(failed ? "failed" : "passed")}; exit {process.ExitCode}.");
        return new(failed, observedPrefix);
    }

    private sealed record Probe(bool TargetFailed, TimelineEntry[] Prefix);
}
