// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Extensions;

#pragma warning disable RS0051 // Shared implementation details are compiled into multiple extension assemblies.

/// <summary>
/// Truncation shared by the report extensions so the <c>…[truncated, original length: N]</c> marker and the
/// surrogate-safe cut stay consistent across reports.
/// </summary>
internal static class TruncationHelper
{
    /// <summary>
    /// Truncates <paramref name="value"/> to at most <paramref name="maxLength"/> characters (never splitting a
    /// surrogate pair) and appends the truncation marker.
    /// </summary>
    internal static string? Truncate(string? value, int maxLength)
        => value is null || value.Length <= maxLength
            ? value
            : value.Substring(0, GetSafeCutLength(value, maxLength)) + FormatMarker(value.Length);

    /// <summary>
    /// Returns the number of leading characters of <paramref name="value"/> to keep when cutting it to
    /// <paramref name="maxLength"/>: one less when the last kept character would be a high surrogate, so the cut
    /// never leaves an unpaired surrogate behind.
    /// </summary>
    internal static int GetSafeCutLength(string value, int maxLength)
        => maxLength > 0 && maxLength < value.Length && char.IsHighSurrogate(value[maxLength - 1])
            ? maxLength - 1
            : maxLength;

    /// <inheritdoc cref="GetSafeCutLength(string, int)"/>
    internal static int GetSafeCutLength(StringBuilder value, int maxLength)
        => maxLength > 0 && maxLength < value.Length && char.IsHighSurrogate(value[maxLength - 1])
            ? maxLength - 1
            : maxLength;

    /// <summary>
    /// Returns the number of leading characters of <paramref name="value"/> to keep when cutting it at
    /// <paramref name="cut"/>: one less only when the cut would split an actual surrogate pair (a high surrogate
    /// at <c>cut - 1</c> followed by a low surrogate at <c>cut</c>). Unlike
    /// <see cref="GetSafeCutLength(string, int)"/>, a lone high surrogate before the cut is kept.
    /// </summary>
    internal static int GetPairSafeCutLength(string value, int cut)
        => IsSurrogatePairAt(value, cut - 1) ? cut - 1 : cut;

    /// <summary>
    /// Returns the start index of a suffix of <paramref name="value"/> that would begin at
    /// <paramref name="start"/>: one more only when starting there would split an actual surrogate pair, so the
    /// suffix never begins with an orphaned low surrogate.
    /// </summary>
    internal static int GetPairSafeSuffixStart(string value, int start)
        => IsSurrogatePairAt(value, start - 1) ? start + 1 : start;

    /// <summary>
    /// Appends the truncation marker for a value whose untruncated length was <paramref name="originalLength"/>.
    /// </summary>
    internal static StringBuilder AppendMarker(StringBuilder builder, int originalLength)
        => builder.Append(FormatMarker(originalLength));

    private static string FormatMarker(int originalLength)
        => $"\n…[truncated, original length: {originalLength.ToString(CultureInfo.InvariantCulture)}]";

    private static bool IsSurrogatePairAt(string value, int index)
        => index >= 0 && index + 1 < value.Length && char.IsHighSurrogate(value[index]) && char.IsLowSurrogate(value[index + 1]);
}

#pragma warning restore RS0051
