// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace FlakyRepro;

internal sealed class PrototypeOptions
{
    internal string? ReproPath { get; private set; }

    internal string? TargetUid { get; private set; }

    internal string? ObservationPath { get; private set; }

    internal string? SelectionPath { get; private set; }

    internal string OutputDirectory { get; private set; } = "TestResults";

    internal string[] Uids { get; private set; } = [];

    internal bool FindPolluter { get; private set; }

    internal bool Help { get; private set; }

    internal int MaxRuns { get; private set; } = 32;

    internal int BudgetSeconds { get; private set; } = 120;

    internal int ChildDelaySeconds { get; private set; }

    internal int DelaySeconds { get; private set; }

    internal static PrototypeOptions Parse(string[] args)
    {
        PrototypeOptions options = new();
        HashSet<string> seen = [];
        for (int i = 0; i < args.Length; i++)
        {
            string option = args[i];
            if (!seen.Add(option))
            {
                throw new ArgumentException($"Duplicate option: {option}");
            }

            string Value()
            {
                if (++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(args[i]))
                {
                    throw new ArgumentException($"Missing value for {option}");
                }

                return args[i];
            }

            int Integer(int min, int max)
            {
                return int.TryParse(Value(), out int value) && value >= min && value <= max
                    ? value
                    : throw new ArgumentException($"{option} must be an integer from {min} to {max}.");
            }

            string FullPath()
            {
                string value = Value();
                try
                {
                    return value.IndexOfAny(Path.GetInvalidPathChars()) >= 0
                        ? throw new ArgumentException($"Invalid characters in path for {option}.")
                        : Path.GetFullPath(value);
                }
                catch (Exception exception) when (exception is PathTooLongException or NotSupportedException or IOException)
                {
                    throw new ArgumentException($"Invalid path for {option}: {exception.Message}", exception);
                }
            }

            switch (option)
            {
                case "--help": options.Help = true; break;
                case "--repro": options.ReproPath = FullPath(); break;
                case "--repro-test": options.TargetUid = Value(); break;
                case "--output": options.OutputDirectory = FullPath(); break;
                case "--prototype-observation": options.ObservationPath = FullPath(); break;
                case "--prototype-selection": options.SelectionPath = FullPath(); break;
                case "--find-polluter": options.FindPolluter = true; break;
                case "--max-runs": options.MaxRuns = Integer(1, 128); break;
                case "--budget-seconds": options.BudgetSeconds = Integer(1, 600); break;
                case "--prototype-child-delay-seconds": options.ChildDelaySeconds = Integer(1, 600); break;
                case "--prototype-delay-seconds": options.DelaySeconds = Integer(1, 600); break;
                case "--filter-uid":
                    List<string> uids = [Value()];
                    while (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        uids.Add(args[++i]);
                    }

                    options.Uids = uids.ToArray();
                    break;
                default: throw new ArgumentException($"Unsupported prototype option: {option}");
            }
        }

        bool replay = options.ReproPath is not null;
        string[] replayOnly = ["--repro-test", "--find-polluter", "--max-runs", "--budget-seconds", "--prototype-child-delay-seconds"];
        string[] hostOnly = ["--filter-uid", "--prototype-observation", "--prototype-selection", "--prototype-delay-seconds", "--output"];
        if ((!replay && replayOnly.Any(seen.Contains)) || (replay && hostOnly.Any(seen.Contains))
            || (options.SelectionPath is not null && options.Uids.Length > 0))
        {
            throw new ArgumentException("Incompatible replay and host options.");
        }

        return options;
    }
}
