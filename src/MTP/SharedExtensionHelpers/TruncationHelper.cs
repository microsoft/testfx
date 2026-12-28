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
    {
        if (value is null || value.Length <= maxLength)
        {
            return value;
        }

        // Don't split a surrogate pair when truncating: drop the high surrogate too.
        int cut = maxLength;
        if (cut > 0 && cut < value.Length && char.IsHighSurrogate(value[cut - 1]))
        {
            cut--;
        }

        return value.Substring(0, cut) + FormatMarker(value.Length);
    }

    /// <summary>
    /// Appends the truncation marker for a value whose untruncated length was <paramref name="originalLength"/>.
    /// </summary>
    internal static StringBuilder AppendMarker(StringBuilder builder, int originalLength)
        => builder.Append(FormatMarker(originalLength));

    private static string FormatMarker(int originalLength)
        => $"\n…[truncated, original length: {originalLength.ToString(CultureInfo.InvariantCulture)}]";
}

#pragma warning restore RS0051
