// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Testing.Platform;

namespace Microsoft.Testing.Extensions.Reproduction;

/// <summary>
/// Version 1 of the reproduction recipe: the ordered execution timeline of one test host process.
/// The same shape carries the observations a replay child reports back to the orchestrator.
/// </summary>
internal sealed class ReproductionRecipe
{
    public const string RecipeKind = "microsoft.testing.reproduction.recipe";
    public const string ObservationKind = "microsoft.testing.reproduction.observation";
    public const int CurrentSchemaVersion = 1;
    public const int MaxTests = 100_000;
    public const long MaxBytes = 64L * 1024 * 1024;

    public string? Kind { get; set; }

    public int SchemaVersion { get; set; }

    public string? ModuleName { get; set; }

    public string? ModuleSha256 { get; set; }

    public int ProcessId { get; set; }

    public string? FrameworkUid { get; set; }

    public string? FrameworkVersion { get; set; }

    // Nullable so that a recipe missing the field is rejected instead of silently treated as serial.
    public bool? Concurrent { get; set; }

    public List<ReproductionTest>? Tests { get; set; }

    public List<string>? FailedUids { get; set; }

    // The failure that --repro replays by default; the first failure when absent. A minimal polluter recipe sets it
    // to the victim, because the polluter can fail too and comes first.
    public string? TargetUid { get; set; }

    public static bool IsFailure(string? outcome)
        => outcome is ReproductionOutcomes.Failed or ReproductionOutcomes.Error or ReproductionOutcomes.Timeout;

    public static (ReproductionRecipe? Recipe, string? Error) Read(string path, string expectedKind)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                return (null, "the file does not exist.");
            }

            if (file.Length > MaxBytes)
            {
                return (null, $"the file is larger than {MaxBytes} bytes.");
            }

            using FileStream stream = file.OpenRead();
            ReproductionRecipe? recipe = JsonSerializer.Deserialize(stream, ReproductionRecipeJsonContext.Default.ReproductionRecipe);
            if (recipe is null)
            {
                return (null, "the file does not contain a recipe.");
            }

            string? error = recipe.Validate(expectedKind);
            return error is null ? (recipe, null) : (null, error);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return (null, ex.Message);
        }
    }

    public string? Validate(string expectedKind)
    {
        if (Kind != expectedKind)
        {
            return $"expected kind '{expectedKind}' but found '{Kind}'.";
        }

        if (SchemaVersion != CurrentSchemaVersion)
        {
            return $"schema version {SchemaVersion} is not supported; expected {CurrentSchemaVersion}.";
        }

        if (RoslynString.IsNullOrWhiteSpace(ModuleName) || Concurrent is null || Tests is null || FailedUids is null)
        {
            return "a required field is missing.";
        }

        if (Tests.Count is 0 or > MaxTests)
        {
            return $"the recipe must contain between 1 and {MaxTests} tests.";
        }

        var uids = new HashSet<string>(StringComparer.Ordinal);
        foreach (ReproductionTest? test in Tests)
        {
            if (test is null || !IsValidUid(test.Uid) || test.DisplayName is null
                || test.Outcome is not (ReproductionOutcomes.Passed or ReproductionOutcomes.Failed or ReproductionOutcomes.Error
                    or ReproductionOutcomes.Timeout or ReproductionOutcomes.Skipped or ReproductionOutcomes.Cancelled)
                || double.IsNaN(test.StartMilliseconds) || double.IsInfinity(test.StartMilliseconds)
                || double.IsNaN(test.EndMilliseconds) || double.IsInfinity(test.EndMilliseconds)
                || test.StartMilliseconds < 0 || test.EndMilliseconds < test.StartMilliseconds)
            {
                return "a test entry is incomplete or invalid.";
            }

            if (!uids.Add(test.Uid!))
            {
                return $"test UID '{test.Uid}' appears more than once.";
            }
        }

        return !FailedUids.SequenceEqual(Tests.Where(test => IsFailure(test!.Outcome)).Select(test => test!.Uid!), StringComparer.Ordinal)
            ? "the failed UIDs do not match the failed test entries."
            : expectedKind == RecipeKind && FailedUids.Count == 0
                ? "the recipe does not record any failure."
                : TargetUid is not null && !FailedUids.Contains(TargetUid, StringComparer.Ordinal)
                    ? "the target UID is not a recorded failure."
                : null;
    }

    public void Write(string path)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(this, ReproductionRecipeJsonContext.Default.ReproductionRecipe);
        if (bytes.Length > MaxBytes)
        {
            throw new IOException($"The reproduction recipe is larger than {MaxBytes} bytes.");
        }

        // Write to a temporary file first so a reader never observes a partially written recipe.
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
            }

            File.Move(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    // UIDs are passed to child processes through a quoted, line-oriented response file and must not look like options.
    internal static bool IsValidUid(string? uid)
        => !RoslynString.IsNullOrWhiteSpace(uid)
            && uid.IndexOfAny(['"', '\r', '\n']) < 0
            && uid[0] is not ('-' or '@');
}

internal sealed class ReproductionTest
{
    public string? Uid { get; set; }

    public string? DisplayName { get; set; }

    public string? Outcome { get; set; }

    public double StartMilliseconds { get; set; }

    public double EndMilliseconds { get; set; }
}

internal static class ReproductionOutcomes
{
    public const string Passed = "passed";
    public const string Failed = "failed";
    public const string Error = "error";
    public const string Timeout = "timeout";
    public const string Skipped = "skipped";
    public const string Cancelled = "cancelled";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ReproductionRecipe))]
internal sealed partial class ReproductionRecipeJsonContext : JsonSerializerContext;
