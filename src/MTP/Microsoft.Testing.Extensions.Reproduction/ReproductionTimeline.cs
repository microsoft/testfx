// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Extensions.Messages;

namespace Microsoft.Testing.Extensions.Reproduction;

/// <summary>
/// In-memory execution timeline shared by the recorder and the recipe writer of one test host process.
/// </summary>
internal sealed class ReproductionTimeline
{
#if NET9_0_OR_GREATER
    private readonly Lock _gate = new();
#else
    private readonly object _gate = new();
#endif
    private readonly Dictionary<string, Entry> _entries = [with(StringComparer.Ordinal)];
    private readonly List<Entry> _order = [];
    private DateTimeOffset _origin;
    private bool _started;

    public bool Overflowed { get; private set; }

    public string? FrameworkUid { get; private set; }

    public string? FrameworkVersion { get; private set; }

    public void Start(DateTimeOffset origin)
    {
        lock (_gate)
        {
            if (!_started)
            {
                _origin = origin;
                _started = true;
            }
        }
    }

    /// <summary>
    /// Records a state update. A <see langword="null"/> outcome marks the test as started.
    /// </summary>
    public void Record(IDataProducer producer, string uid, string displayName, string? outcome, DateTimeOffset now, TimingInfo? timing)
    {
        lock (_gate)
        {
            FrameworkUid ??= producer.Uid;
            FrameworkVersion ??= producer.Version;
            double receivedAt = ToMilliseconds(now);
            if (!_entries.TryGetValue(uid, out Entry? entry))
            {
                if (_order.Count >= ReproductionRecipe.MaxTests)
                {
                    Overflowed = true;
                    return;
                }

                entry = new Entry(uid, displayName, receivedAt);
                _entries.Add(uid, entry);
                _order.Add(entry);
            }

            if (outcome is null)
            {
                return;
            }

            // A framework can report several results for one UID (for example folded data rows). The worst
            // outcome wins so that a later passing row does not hide an earlier failure. The display name of the
            // first result stays the identity of the test, because later rows have different names.
            if (entry.Outcome is null || !ReproductionRecipe.IsFailure(entry.Outcome))
            {
                entry.Outcome = outcome;
            }

            if (entry.ResultCount == 0)
            {
                entry.DisplayName = displayName;
            }

            if (timing is { } globalTiming)
            {
                // Framework-reported timing is more precise than the time the message reached this consumer, which
                // can be after the next test started because the message bus is asynchronous.
                double start = ToMilliseconds(globalTiming.StartTime);
                double end = ToMilliseconds(globalTiming.EndTime);
                entry.Start = entry.HasFrameworkTiming ? Math.Min(entry.Start, start) : start;
                entry.End = entry.HasFrameworkTiming ? Math.Max(entry.End!.Value, end) : Math.Max(start, end);
                entry.HasFrameworkTiming = true;
            }
            else if (!entry.HasFrameworkTiming)
            {
                entry.End = Math.Max(entry.End ?? receivedAt, receivedAt);
            }

            entry.ResultCount++;
        }
    }

    public ReproductionRecipe CreateRecipe(string kind, string moduleName, string? moduleSha256, int processId)
    {
        lock (_gate)
        {
            // A test that started but never reported a result was interrupted.
            List<ReproductionTest> tests =
            [
                .. _order.Select(entry => new ReproductionTest
                {
                    Uid = entry.Uid,
                    DisplayName = entry.DisplayName,
                    Outcome = entry.Outcome ?? ReproductionOutcomes.Cancelled,
                    StartMilliseconds = entry.Start,
                    EndMilliseconds = Math.Max(entry.Start, entry.End ?? entry.Start),
                }),
            ];

            return new ReproductionRecipe
            {
                Kind = kind,
                SchemaVersion = ReproductionRecipe.CurrentSchemaVersion,
                ModuleName = moduleName,
                ModuleSha256 = moduleSha256,
                ProcessId = processId,
                FrameworkUid = FrameworkUid,
                FrameworkVersion = FrameworkVersion,
                Concurrent = HasOverlap(tests),
                Tests = tests,
                FailedUids = [.. tests.Where(test => ReproductionRecipe.IsFailure(test.Outcome)).Select(test => test.Uid!)],
            };
        }
    }

    internal static bool HasOverlap(IEnumerable<ReproductionTest> tests)
    {
        double latestEnd = double.NegativeInfinity;
        foreach (ReproductionTest test in tests.OrderBy(test => test.StartMilliseconds))
        {
            if (test.StartMilliseconds < latestEnd)
            {
                return true;
            }

            latestEnd = Math.Max(latestEnd, test.EndMilliseconds);
        }

        return false;
    }

    private double ToMilliseconds(DateTimeOffset value)
        => Math.Max(0, (value - _origin).TotalMilliseconds);

    private sealed class Entry(string uid, string displayName, double start)
    {
        public string Uid { get; } = uid;

        public string DisplayName { get; set; } = displayName;

        public string? Outcome { get; set; }

        public double Start { get; set; } = start;

        public double? End { get; set; }

        public int ResultCount { get; set; }

        public bool HasFrameworkTiming { get; set; }
    }
}
