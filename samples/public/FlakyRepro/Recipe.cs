// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text.Json;

namespace FlakyRepro;

internal sealed record TimelineEntry(string Uid, string Name, double StartMilliseconds, double? EndMilliseconds, string Outcome, bool StartObserved);

internal sealed record Recipe(
    int SchemaVersion,
    string ModuleHash,
    int ProcessId,
    string Order,
    bool Parallel,
    int? Seed,
    string? Partition,
    string? Shard,
    TimelineEntry[] Timeline,
    string[] FailedUids)
{
    internal static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    internal static string HostCommand
    {
        get
        {
            string processPath = Environment.ProcessPath ?? throw new InvalidOperationException("Process path unavailable.");
            string command = $"& '{processPath.Replace("'", "''", StringComparison.Ordinal)}'";
            if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                command += $" '{typeof(Recipe).Assembly.Location.Replace("'", "''", StringComparison.Ordinal)}'";
            }

            return command;
        }
    }

    internal static string CurrentModuleHash
    {
        get
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(Environment.Version.ToString()));
            foreach (string file in Directory.EnumerateFiles(AppContext.BaseDirectory)
                .Where(file => file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".testconfig.json", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(file) == "testconfig.json")
                .OrderBy(Path.GetFileName, StringComparer.Ordinal))
            {
                hash.AppendData(System.Text.Encoding.UTF8.GetBytes(Path.GetFileName(file)));
                hash.AppendData(SHA256.HashData(File.ReadAllBytes(file)));
            }

            return Convert.ToHexString(hash.GetHashAndReset());
        }
    }

    internal static Recipe Read(string path)
    {
        if (new FileInfo(path).Length > 4 * 1024 * 1024)
        {
            throw new InvalidDataException("Recipe exceeds the prototype's 4 MiB input limit.");
        }

        Recipe recipe = JsonSerializer.Deserialize<Recipe>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Recipe is null.");
        recipe.Validate(requireFailures: true);
        return recipe;
    }

    internal void Validate(bool requireFailures)
    {
        Recipe recipe = this;
        if (recipe.SchemaVersion != 1 || recipe.ModuleHash != CurrentModuleHash
            || recipe.Order != "mstest-single-class-alphabetical" || recipe.Parallel
            || recipe.Seed is not null || recipe.Partition is not null || recipe.Shard is not null)
        {
            throw new InvalidDataException("Unsupported recipe or different module. This prototype supports only serial alphabetical replay.");
        }

        if (recipe.Timeline is null || recipe.FailedUids is null || recipe.Timeline.Length == 0
            || recipe.Timeline.Length > 10000 || (requireFailures && recipe.FailedUids.Length == 0)
            || recipe.Timeline.Any(entry => entry is null || string.IsNullOrWhiteSpace(entry.Uid)
                || entry.Uid.StartsWith('-') || string.IsNullOrWhiteSpace(entry.Name)
                || entry.EndMilliseconds is null || !double.IsFinite(entry.StartMilliseconds)
                || !double.IsFinite(entry.EndMilliseconds.Value) || entry.StartMilliseconds < 0
                || entry.EndMilliseconds < entry.StartMilliseconds
                || (!entry.StartObserved && entry.Outcome != "skipped")
                || entry.Outcome is not ("passed" or "failed" or "error" or "timeout" or "skipped"))
            || recipe.Timeline.Select(entry => entry.Uid).Distinct().Count() != recipe.Timeline.Length
            || !recipe.FailedUids.SequenceEqual(recipe.Timeline.Where(entry => entry.Outcome is "failed" or "error" or "timeout").Select(entry => entry.Uid)))
        {
            throw new InvalidDataException("Incomplete or inconsistent recipe timeline.");
        }

        for (int i = 1; i < recipe.Timeline.Length; i++)
        {
            if (recipe.Timeline[i].StartMilliseconds < recipe.Timeline[i - 1].EndMilliseconds
                || string.CompareOrdinal(recipe.Timeline[i - 1].Name, recipe.Timeline[i].Name) >= 0)
            {
                throw new InvalidDataException("Concurrent or non-alphabetical timeline cannot be replayed by this prototype.");
            }
        }
    }

    internal void Write(string path)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);
        if (bytes.Length > 4 * 1024 * 1024)
        {
            throw new InvalidDataException("Recipe exceeds the prototype's 4 MiB output limit.");
        }

        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
            }

            File.Move(temporary, path, overwrite: false);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
