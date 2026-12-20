// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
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
    internal const int MaxEntries = 10000;
    private const int MaxBytes = 4 * 1024 * 1024;

    // Every constructor parameter must be present: a missing "Parallel" must not default to serial.
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    internal static string HostCommand
    {
        get
        {
            string processPath = Environment.ProcessPath ?? throw new InvalidOperationException("Process path unavailable.");
            string command = $"& {Quote(processPath)}";
            if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                command += $" {Quote(typeof(Recipe).Assembly.Location)}";
            }

            return command;
        }
    }

    internal static string CurrentModuleHash
    {
        get
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(Encoding.UTF8.GetBytes(Environment.Version.ToString()));
            foreach (string file in Directory.EnumerateFiles(AppContext.BaseDirectory)
                .Where(file => file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".testconfig.json", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(file) == "testconfig.json")
                .OrderBy(Path.GetFileName, StringComparer.Ordinal))
            {
                hash.AppendData(Encoding.UTF8.GetBytes(Path.GetFileName(file)));
                hash.AppendData(SHA256.HashData(File.ReadAllBytes(file)));
            }

            return Convert.ToHexString(hash.GetHashAndReset());
        }
    }

    // PowerShell treats the ASCII apostrophe and the typographic single quotes as delimiters;
    // doubling any of them escapes it inside a single-quoted string.
    internal static string Quote(string value)
    {
        StringBuilder builder = new("'");
        foreach (char c in value)
        {
            builder.Append(c);
            if (c is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B')
            {
                builder.Append(c);
            }
        }

        return builder.Append('\'').ToString();
    }

    internal static Recipe Read(string path)
    {
        if (!File.Exists(path))
        {
            throw new ArgumentException($"Recipe file not found: {path}");
        }

        if (new FileInfo(path).Length > MaxBytes)
        {
            throw new InvalidDataException("Recipe exceeds the prototype's 4 MiB input limit.");
        }

        Recipe recipe = JsonSerializer.Deserialize<Recipe>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Recipe is null.");
        recipe.Validate(requireFailures: true);
        return recipe;
    }

    internal static void WriteSelection(string path, IEnumerable<string> uids)
        => File.WriteAllLines(path, uids, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    internal static string[] ReadSelection(string path)
    {
        string[] uids = File.ReadAllLines(path);
        return uids.Length is 0 or > MaxEntries || uids.Any(string.IsNullOrWhiteSpace)
            ? throw new InvalidDataException("Selection file is empty, too large, or contains blank UIDs.")
            : uids;
    }

    internal void Validate(bool requireFailures)
    {
        if (SchemaVersion != 1)
        {
            throw new InvalidDataException($"Unsupported recipe schema version {SchemaVersion}.");
        }

        if (ModuleHash != CurrentModuleHash)
        {
            throw new InvalidDataException("Recipe was recorded against a different module layout.");
        }

        if (Order != "mstest-single-class-by-name" || Parallel || Seed is not null || Partition is not null || Shard is not null)
        {
            throw new InvalidDataException("Unsupported scheduling: this prototype replays only serial, single-class, name-ordered runs.");
        }

        if (Timeline.Length == 0 || Timeline.Length > MaxEntries || (requireFailures && FailedUids.Length == 0))
        {
            throw new InvalidDataException("Timeline is empty, too large, or has no failures.");
        }

        if (Timeline.Any(entry => entry is null || string.IsNullOrWhiteSpace(entry.Uid) || entry.Uid.StartsWith('-')
            || string.IsNullOrWhiteSpace(entry.Name) || entry.EndMilliseconds is null
            || !double.IsFinite(entry.StartMilliseconds) || !double.IsFinite(entry.EndMilliseconds.Value)
            || entry.StartMilliseconds < 0 || entry.EndMilliseconds < entry.StartMilliseconds
            || (!entry.StartObserved && entry.Outcome != "skipped")
            || entry.Outcome is not ("passed" or "failed" or "error" or "timeout" or "skipped")))
        {
            throw new InvalidDataException("Incomplete timeline entry.");
        }

        if (Timeline.Select(entry => entry.Uid).Distinct(StringComparer.Ordinal).Count() != Timeline.Length)
        {
            throw new InvalidDataException("Duplicate test UID in timeline.");
        }

        if (!FailedUids.SequenceEqual(Timeline.Where(entry => entry.Outcome is "failed" or "error" or "timeout").Select(entry => entry.Uid)))
        {
            throw new InvalidDataException("Failed UIDs do not match the failed timeline entries.");
        }

        // Ordering itself is MSTest's (culture-sensitive method-name order); every replay probe
        // verifies the observed order instead of re-deriving it here. Only serial execution is checked.
        for (int i = 1; i < Timeline.Length; i++)
        {
            if (Timeline[i].StartMilliseconds < Timeline[i - 1].EndMilliseconds)
            {
                throw new InvalidDataException("Overlapping timeline entries: concurrent runs cannot be replayed by this prototype.");
            }
        }
    }

    internal void Write(string path)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);
        if (bytes.Length > MaxBytes)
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
