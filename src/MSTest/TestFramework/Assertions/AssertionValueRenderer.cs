// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestTools.UnitTesting.Internal;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Renders values for display in structured assertion messages following the RFC 012 value rendering rules.
/// </summary>
[StackTraceHidden]
internal static class AssertionValueRenderer
{
    // Cache the built-in renderer as a delegate so passing it to the formatter registry doesn't allocate
    // on every RenderValue call.
    private static readonly Func<object?, string> BuiltInRenderer = RenderBuiltIn;
    private static readonly Func<object?, string> NonEnumeratingBuiltInRenderer = RenderBuiltInWithoutEnumeratingCollections;

    /// <summary>
    /// Renders a value as a string suitable for display in the evidence block.
    /// </summary>
    /// <remarks>
    /// User-registered formatters (see <see cref="Assert.AddValueFormatter{T}(Func{T, string?})"/>) are consulted
    /// first for non-<see langword="null"/> values. <see langword="null"/> is always rendered as <c>"null"</c>
    /// and is not exposed to user formatters, to avoid surprising <see cref="NullReferenceException"/>s
    /// inside user code.
    /// </remarks>
    internal static string RenderValue(object? value)
        => value is null
            ? "null"
            : AssertionValueFormatterRegistry.HasFormatters
                ? AssertionValueFormatterRegistry.Render(value, BuiltInRenderer)
                : RenderBuiltIn(value);

    /// <summary>
    /// Renders a preview item or captured counterexample without enumerating collection contents in the built-in fallback.
    /// Explicit user formatters retain their normal guarded behavior.
    /// </summary>
    internal static string RenderValueWithoutEnumeratingCollections(object? value)
        => value is null
            ? "null"
            : AssertionValueFormatterRegistry.HasFormatters
                ? AssertionValueFormatterRegistry.Render(value, NonEnumeratingBuiltInRenderer)
                : RenderBuiltInWithoutEnumeratingCollections(value);

    /// <summary>
    /// Determines whether a rendered string is exactly the representation produced by the built-in renderer.
    /// </summary>
    internal static bool IsBuiltInStringRendering(string value, string rendered)
        => StringEscapeHelper.IsEscapedString(value, rendered);

    private static string RenderBuiltIn(object? value)
        => value switch
        {
            null => "null",
            string s => RenderString(s),
            bool b => b ? "true" : "false",
            char c => RenderChar(c),
            DateTime dt => dt.ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset dto => dto.ToString("O", CultureInfo.InvariantCulture),
            // Stryker disable once String : the invariant "c" format is the format TimeSpan.ToString uses for an empty format string.
            TimeSpan ts => ts.ToString("c", CultureInfo.InvariantCulture),
#if NET6_0_OR_GREATER
            DateOnly d => d.ToString("O", CultureInfo.InvariantCulture),
            TimeOnly t => t.ToString("O", CultureInfo.InvariantCulture),
#endif
            // Stryker disable once String : "R" is equivalent to the default on .NET Core but preserves round-trip formatting on .NET Framework.
            float f => f.ToString("R", CultureInfo.InvariantCulture),
            // Stryker disable once String : "R" is equivalent to the default on .NET Core but preserves round-trip formatting on .NET Framework.
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            decimal m => m.ToString(CultureInfo.InvariantCulture),
            IEnumerable enumerable => RenderCollection(enumerable),
            _ => RenderObject(value),
        };

    internal static string RenderBuiltInWithoutEnumeratingCollections(object? value)
        => value is IEnumerable and not string
            ? string.Format(CultureInfo.CurrentCulture, FrameworkMessages.CollectionContentsNotEnumerated, value.GetType().FullName ?? value.GetType().Name)
            : RenderBuiltIn(value);

    private static string RenderObject(object value)
    {
        // Guard against user types whose ToString() throws so the original assertion failure is preserved.
        try
        {
            return value.ToString() ?? value.GetType().FullName ?? value.GetType().Name;
        }
        catch (Exception ex)
        {
            return $"{value.GetType().FullName ?? value.GetType().Name} (ToString threw {ex.GetType().Name})";
        }
    }

    /// <summary>
    /// Renders a string value with double quotes and escape sequences for control characters.
    /// </summary>
    private static string RenderString(string value)
    {
        StringBuilder sb = new(value.Length + 2);
        sb.Append('"');
        StringEscapeHelper.AppendEscapedString(sb, value, 0, value.Length, escapeUnpairedSurrogates: false, useExtendedEscapes: false);
        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>
    /// Renders a char value with single quotes and escape sequences.
    /// </summary>
    private static string RenderChar(char value)
    {
        StringBuilder sb = new(8);
        sb.Append('\'');
        StringEscapeHelper.AppendEscapedChar(sb, value, useExtendedEscapes: false);
        sb.Append('\'');
        return sb.ToString();
    }

    /// <summary>
    /// Renders a collection in JSON-style array notation.
    /// </summary>
    private static string RenderCollection(IEnumerable enumerable)
    {
        StringBuilder sb = new();
        sb.Append('[');
        bool first = true;
        foreach (object? item in enumerable)
        {
            if (!first)
            {
                sb.Append(", ");
            }

            sb.Append(RenderValue(item));
            first = false;
        }

        sb.Append(']');
        return sb.ToString();
    }
}
