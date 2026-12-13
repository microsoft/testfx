// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace FlakyRepro;

internal sealed class PrototypeOptions
{
    internal string? ReproPath { get; private set; }

    internal string? TargetUid { get; private set; }

    internal string? ObservationPath { get; private set; }

    internal string OutputDirectory { get; private set; } = "TestResults";

    internal string[] Uids { get; private set; } = [];

    internal bool FindPolluter { get; private set; }

    internal bool Help { get; private set; }

    internal int MaxRuns { get; private set; } = 32;

    internal int BudgetSeconds { get; private set; } = 120;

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
                if (++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new ArgumentException($"Missing value for {option}");
                }

                return args[i];
            }

            switch (option)
            {
                case "--help": options.Help = true; break;
                case "--repro": options.ReproPath = Value(); break;
                case "--repro-test": options.TargetUid = Value(); break;
                case "--output": options.OutputDirectory = Value(); break;
                case "--prototype-observation": options.ObservationPath = Value(); break;
                case "--find-polluter": options.FindPolluter = true; break;
                case "--max-runs":
                    if (!int.TryParse(Value(), out int maxRuns))
                    {
                        throw new ArgumentException("Run budget must be an integer.");
                    }

                    options.MaxRuns = maxRuns;
                    break;
                case "--budget-seconds":
                    if (!int.TryParse(Value(), out int budgetSeconds))
                    {
                        throw new ArgumentException("Time budget must be an integer.");
                    }

                    options.BudgetSeconds = budgetSeconds;
                    break;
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

        if (options.MaxRuns is < 1 or > 128 || options.BudgetSeconds is < 1 or > 600
            || (options.ReproPath is null && (options.FindPolluter || options.TargetUid is not null))
            || (options.ReproPath is not null && (options.Uids.Length > 0 || options.ObservationPath is not null)))
        {
            throw new ArgumentException("Invalid budgets or incompatible replay options.");
        }

        return options;
    }
}
