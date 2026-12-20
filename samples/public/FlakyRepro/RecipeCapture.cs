// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Diagnostics;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestHost;
using Microsoft.Testing.Platform.Services;

namespace FlakyRepro;

internal sealed class RecipeCapture(string outputDirectory) : IDataConsumer, ITestSessionLifetimeHandler
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _gate = new();
    private readonly List<TimelineEntry> _timeline = [];
    private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);

    public string Uid => nameof(RecipeCapture);

    public string Version => "0.1.0";

    public string DisplayName => "Reproduction recipe prototype";

    public string Description => "Records a single failure recipe per host invocation.";

    public Type[] DataTypesConsumed => [typeof(TestNodeUpdateMessage)];

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public Task ConsumeAsync(IDataProducer dataProducer, IData value, CancellationToken cancellationToken)
    {
        TestNodeUpdateMessage update = (TestNodeUpdateMessage)value;
        TestNodeStateProperty? state = update.TestNode.Properties.SingleOrDefault<TestNodeStateProperty>();
        string? outcome = state switch
        {
            InProgressTestNodeStateProperty => "running",
            PassedTestNodeStateProperty => "passed",
            FailedTestNodeStateProperty => "failed",
            ErrorTestNodeStateProperty => "error",
            TimeoutTestNodeStateProperty => "timeout",
            SkippedTestNodeStateProperty => "skipped",
            _ => null,
        };
        if (outcome is null)
        {
            return Task.CompletedTask;
        }

        lock (_gate)
        {
            double now = _clock.Elapsed.TotalMilliseconds;
            string uid = update.TestNode.Uid.Value;
            if (!_indices.TryGetValue(uid, out int index))
            {
                if (_timeline.Count >= 10000)
                {
                    throw new InvalidOperationException("Prototype timeline exceeds 10000 entries; capture is incomplete.");
                }

                _indices.Add(uid, _timeline.Count);
                _timeline.Add(new(uid, update.TestNode.DisplayName, now, outcome == "running" ? null : now, outcome, outcome == "running"));
            }
            else if (outcome != "running")
            {
                if (_timeline[index].EndMilliseconds is not null)
                {
                    throw new InvalidOperationException("Repeated terminal test UID/attempt is unsupported by this prototype.");
                }

                _timeline[index] = _timeline[index] with { EndMilliseconds = now, Outcome = outcome };
            }
            else
            {
                throw new InvalidOperationException("Repeated test UID/attempt is unsupported by this prototype.");
            }
        }

        return Task.CompletedTask;
    }

    public Task OnTestSessionStartingAsync(ITestSessionContext testSessionContext) => Task.CompletedTask;

    public Task OnTestSessionFinishingAsync(ITestSessionContext testSessionContext) => Task.CompletedTask;

    internal Recipe Snapshot()
    {
        lock (_gate)
        {
            return new(1, Recipe.CurrentModuleHash, Environment.ProcessId, "mstest-single-class-by-name",
                false, null, null, null, _timeline.ToArray(),
                _timeline.Where(entry => entry.Outcome is "failed" or "error" or "timeout").Select(entry => entry.Uid).ToArray());
        }
    }

    internal void Finish(string? observationPath)
    {
        bool anyFailure;
        lock (_gate)
        {
            anyFailure = _timeline.Any(entry => entry.Outcome is "failed" or "error" or "timeout");
        }

        // Successful ordinary runs do no hashing or I/O.
        if (!anyFailure && observationPath is null)
        {
            return;
        }

        Recipe snapshot = Snapshot();
        if (observationPath is not null)
        {
            snapshot.Write(observationPath);
        }

        if (!anyFailure)
        {
            return;
        }

        // Never advertise a recipe that --repro would reject.
        snapshot.Validate(requireFailures: true);
        Directory.CreateDirectory(outputDirectory);
        string path = Path.GetFullPath(Path.Combine(outputDirectory, $"repro-{Environment.ProcessId}-{Guid.NewGuid():N}.json"));
        snapshot.Write(path);
        Console.WriteLine($"Repro: {Recipe.HostCommand} --repro {Recipe.Quote(path)}");
        Console.WriteLine($"{snapshot.FailedUids.Length} failures recorded; use --repro-test <uid> to target another.");
    }
}