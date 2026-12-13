// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json;

namespace FlakyRepro;

internal sealed class ReplaySearch(PrototypeOptions options)
{
    private int _runs;

    internal async Task<int> RunAsync()
    {
        Recipe recipe = Recipe.Read(options.ReproPath!);
        string target = options.TargetUid ?? recipe.FailedUids[0];
        if (!recipe.FailedUids.Contains(target, StringComparer.Ordinal))
        {
            throw new ArgumentException("Selected UID is not a recorded failure.");
        }

        if (recipe.Timeline.Single(entry => entry.Uid == target).Outcome != "failed")
        {
            throw new ArgumentException("Only failed-test targets are replayable by this prototype; error/timeout needs a separate oracle.");
        }

        TimelineEntry[] prefix = recipe.Timeline.TakeWhile(entry => entry.Uid != target).ToArray();
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(options.BudgetSeconds));
        ConsoleCancelEventHandler cancel = (_, args) =>
        {
            args.Cancel = true;
            deadline.Cancel();
        };
        Console.CancelKeyPress += cancel;
        string directory = Path.Combine(Path.GetTempPath(), $"flaky-repro-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            if (!options.FindPolluter)
            {
                bool failed = await ProbeAsync(prefix, target, directory, deadline.Token);
                Console.WriteLine(failed ? "Replay reproduced the target failure." : "Replay did not reproduce; timing, concurrency, or other state may differ.");
                return failed ? 2 : 3;
            }

            if (await ProbeAsync([], target, directory, deadline.Token))
            {
                Console.WriteLine("Inconclusive: target fails alone; order dependence is not established.");
                return 3;
            }

            if (!await ProbeAsync(prefix, target, directory, deadline.Token))
            {
                Console.WriteLine("Inconclusive: recorded prefix did not reproduce. Timing/concurrency is only a hypothesis.");
                return 3;
            }

            TimelineEntry[] candidates = prefix;
            while (candidates.Length > 1)
            {
                int middle = candidates.Length / 2;
                TimelineEntry[] left = candidates[..middle];
                TimelineEntry[] right = candidates[middle..];
                if (await ProbeAsync(left, target, directory, deadline.Token))
                {
                    candidates = left;
                }
                else if (await ProbeAsync(right, target, directory, deadline.Token))
                {
                    candidates = right;
                }
                else
                {
                    Console.WriteLine("Inconclusive: neither half reproduces; joint dependency or nondeterminism. No single polluter proven.");
                    return 3;
                }
            }

            if (candidates.Length == 0 || !await ProbeAsync(candidates, target, directory, deadline.Token))
            {
                Console.WriteLine("Inconclusive: final pair did not reproduce.");
                return 3;
            }

            Console.WriteLine($"Confirmed pair: {target} fails after {candidates[0].Uid} ({candidates[0].Name}).");
            Console.WriteLine($"Two-test repro: {Recipe.HostCommand} --filter-uid {candidates[0].Uid} {target}");
            Console.WriteLine($"Search used {_runs} fresh host processes. This is evidence of a pair, not unique causality.");
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
            Directory.Delete(directory, recursive: true);
        }
    }

    private async Task<bool> ProbeAsync(TimelineEntry[] prefix, string target, string directory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (++_runs > options.MaxRuns)
        {
            throw new InvalidOperationException("Run budget exhausted; no polluter verdict.");
        }

        string observation = Path.Combine(directory, $"observation-{_runs}.json");
        string[] selected = [.. prefix.Select(entry => entry.Uid), target];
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

        foreach (string argument in new[] { "--output", directory, "--prototype-observation", observation, "--filter-uid" }.Concat(selected))
        {
            start.ArgumentList.Add(argument);
        }

        using CancellationTokenSource childDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        childDeadline.CancelAfter(TimeSpan.FromSeconds(30));
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not launch child host.");
        Task stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, childDeadline.Token);
        Task stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, childDeadline.Token);
        try
        {
            await process.WaitForExitAsync(childDeadline.Token);
            await Task.WhenAll(stdout, stderr);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            using CancellationTokenSource cleanupDeadline = new(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(cleanupDeadline.Token);
            try
            {
                await Task.WhenAll(stdout, stderr);
            }
            catch (OperationCanceledException)
            {
                // Both drains are canceled by the child deadline; the process has been joined.
            }

            throw;
        }

        if (!File.Exists(observation))
        {
            throw new InvalidOperationException($"Child produced no observations (exit {process.ExitCode}); no target verdict.");
        }

        Recipe observed = JsonSerializer.Deserialize<Recipe>(File.ReadAllText(observation), Recipe.JsonOptions)
            ?? throw new InvalidDataException("Child observation is null.");
        observed.Validate(requireFailures: false);
        if (!observed.Timeline.Select(entry => entry.Uid).SequenceEqual(selected)
            || !observed.Timeline.Take(prefix.Length).Select(entry => entry.Name).SequenceEqual(prefix.Select(entry => entry.Name))
            || observed.Timeline.Single(entry => entry.Uid == target).Outcome is not ("passed" or "failed")
            || process.ExitCode != (observed.FailedUids.Length > 0 ? 2 : 0))
        {
            throw new InvalidOperationException($"Child execution/order/outcome mismatch (exit {process.ExitCode}); no target verdict.");
        }

        bool failed = observed.Timeline.Single(entry => entry.Uid == target).Outcome == "failed";
        int executed = observed.Timeline.Count(entry => entry.Outcome != "skipped");
        Console.WriteLine($"Probe {_runs}: {selected.Length} selected, {executed} executed; target {(failed ? "failed" : "passed")}; exit {process.ExitCode}.");
        return failed;
    }
}
