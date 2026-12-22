// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestTools.UnitTesting.Internal;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

public sealed partial class Assert
{
    private static int GetRenderedStringLengthUpToBudget(string value)
    {
        int length = 2;
        for (int i = 0; i < value.Length && length <= StringDifferencePreviewBudget; i++)
        {
            char c = value[i];
            length += StringEscapeHelper.GetEscapedCharacterLength(value, i);
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                i++;
            }
        }

        return length;
    }

    private static int GetShortPrefixLength(StringTokenWindow window)
    {
        int length = 1;
        foreach (StringToken token in window.Before)
        {
            length += token.RenderedLength;
        }

        return length;
    }

    private static string RenderMismatchFragment(StringTokenWindow window)
        => $"[[{RenderMismatch(window, makeWhitespaceVisible: true)}]]";

    private static StringPreview CreatePreview(StringTokenWindow window, bool useInlineMarker)
    {
        string mismatch = RenderMismatch(window, makeWhitespaceVisible: useInlineMarker);
        if (useInlineMarker)
        {
            mismatch = $"[[{mismatch}]]";
        }

        int beforeStart = window.Before.Length;
        int afterCount = 0;
        bool tryBefore = true;
        bool beforeBlocked = false;
        bool afterBlocked = false;

        while (!beforeBlocked || !afterBlocked)
        {
            if (tryBefore && !beforeBlocked)
            {
                if (beforeStart == 0)
                {
                    beforeBlocked = true;
                }
                else if (GetPreviewLength(window, beforeStart - 1, afterCount, mismatch.Length) <= StringDifferencePreviewBudget)
                {
                    beforeStart--;
                }
                else
                {
                    beforeBlocked = true;
                }
            }
            else if (!afterBlocked)
            {
                if (afterCount == window.After.Length)
                {
                    afterBlocked = true;
                }
                else if (GetPreviewLength(window, beforeStart, afterCount + 1, mismatch.Length) <= StringDifferencePreviewBudget)
                {
                    afterCount++;
                }
                else
                {
                    afterBlocked = true;
                }
            }

            // The loop exits once both sides are blocked, so only the side that can still grow needs to be forced.
            tryBefore = !tryBefore;
            if (beforeBlocked)
            {
                tryBefore = false;
            }
            else if (afterBlocked)
            {
                tryBefore = true;
            }
        }

        bool omittedBefore = IsBeforeContextOmitted(window, beforeStart);
        bool omittedAfter = IsAfterContextOmitted(window, afterCount);
        StringBuilder builder = new(GetPreviewLength(window, beforeStart, afterCount, mismatch.Length));
        builder.Append('"');
        if (omittedBefore)
        {
            builder.Append("...");
        }

        bool isPrefixSafe = true;
        for (int i = beforeStart; i < window.Before.Length; i++)
        {
            StringToken token = window.Before[i];
            StringEscapeHelper.AppendEscapedString(builder, window.Value, token.Start, token.End, escapeUnpairedSurrogates: true, useExtendedEscapes: false);
            isPrefixSafe &= token.IsSafePrefix;
        }

        int mismatchColumn = builder.Length;
        builder.Append(mismatch);

        for (int i = 0; i < afterCount; i++)
        {
            StringToken token = window.After[i];
            StringEscapeHelper.AppendEscapedString(builder, window.Value, token.Start, token.End, escapeUnpairedSurrogates: true, useExtendedEscapes: false);
        }

        if (omittedAfter)
        {
            builder.Append("...");
        }

        builder.Append('"');
        return new StringPreview(builder.ToString(), mismatchColumn, isPrefixSafe);
    }

    private static int GetPreviewLength(StringTokenWindow window, int beforeStart, int afterCount, int mismatchLength)
    {
        int length = 2 + mismatchLength;
        if (IsBeforeContextOmitted(window, beforeStart))
        {
            length += 3;
        }

        for (int i = beforeStart; i < window.Before.Length; i++)
        {
            length += window.Before[i].RenderedLength;
        }

        for (int i = 0; i < afterCount; i++)
        {
            length += window.After[i].RenderedLength;
        }

        if (IsAfterContextOmitted(window, afterCount))
        {
            length += 3;
        }

        return length;
    }

    private static bool IsBeforeContextOmitted(StringTokenWindow window, int beforeStart)
    {
        int firstIncludedIndex = beforeStart < window.Before.Length
            ? window.Before[beforeStart].Start
            : window.Mismatch?.Start ?? window.Value.Length;
        return firstIncludedIndex > 0;
    }

    private static bool IsAfterContextOmitted(StringTokenWindow window, int afterCount)
    {
        int lastIncludedIndex = afterCount > 0
            ? window.After[afterCount - 1].End
            : window.Mismatch?.End ?? window.Value.Length;
        return lastIncludedIndex < window.Value.Length;
    }

    private static string RenderMismatch(StringTokenWindow window, bool makeWhitespaceVisible = false)
    {
        if (window.Mismatch is not StringToken mismatch)
        {
            return "<end>";
        }

        if (window.MismatchRequiresPlaceholder)
        {
            return "<text element>";
        }

        if (makeWhitespaceVisible && IsWhitespaceOnly(window.Value, mismatch))
        {
            return RenderWhitespaceMismatch(window.Value, mismatch);
        }

        StringBuilder builder = new(mismatch.RenderedLength);
        StringEscapeHelper.AppendEscapedString(builder, window.Value, mismatch.Start, mismatch.End, escapeUnpairedSurrogates: true, useExtendedEscapes: false);
        return builder.ToString();
    }

    private static bool IsWhitespaceOnly(string value, StringToken token)
    {
        for (int i = token.Start; i < token.End;)
        {
            ScalarInfo scalar = GetScalar(value, i);
            // Stryker disable once Equality : U+FFFF is a noncharacter rather than whitespace, so including it in the BMP cast is unobservable.
            if (scalar.Value > char.MaxValue || !char.IsWhiteSpace((char)scalar.Value))
            {
                return false;
            }

            i += scalar.Length;
        }

        return true;
    }

    private static bool IsMismatchSuitableForCaret(StringTokenWindow window)
    {
        if (window.Mismatch is not StringToken mismatch || !IsWhitespaceOnly(window.Value, mismatch))
        {
            return true;
        }

        for (int i = mismatch.Start; i < mismatch.End;)
        {
            ScalarInfo scalar = GetScalar(window.Value, i);
            if (scalar.Value is not ('\t' or '\n' or '\r'))
            {
                return false;
            }

            i += scalar.Length;
        }

        return true;
    }

    private static string RenderWhitespaceMismatch(string value, StringToken token)
    {
        int spaceCount = 0;
        StringBuilder builder = new();
        for (int i = token.Start; i < token.End;)
        {
            ScalarInfo scalar = GetScalar(value, i);
            if (scalar.Value == ' ')
            {
                spaceCount++;
            }
            else
            {
                switch (scalar.Value)
                {
                    case '\t':
                        builder.Append("\\t");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    default:
                        builder.Append("\\u");
                        builder.Append(scalar.Value.ToString("X4", CultureInfo.InvariantCulture));
                        break;
                }
            }

            i += scalar.Length;
        }

        // Stryker disable once all : Tokens only merge non-whitespace extenders (and CR LF), so a whitespace-only mismatch holds at most one space and never mixes spaces with other whitespace; the multi-space forms are defensive.
        if (spaceCount > 0)
        {
            if (builder.Length > 0)
            {
                builder.Insert(0, $"{spaceCount} space(s) ");
            }
            else
            {
                return spaceCount == 1
                    ? "<space>"
                    : $"<{spaceCount} spaces>";
            }
        }

        return builder.ToString();
    }

    private static StringTokenWindow CreateTokenWindow(string value, int mismatchIndex)
    {
        Queue<StringToken> before = new();
        List<StringToken> after = [];
        int beforeLength = 0;
        int afterLength = 0;
        StringToken? mismatch = null;

        foreach (StringToken token in EnumerateStringTokens(value))
        {
            if (mismatch is null && mismatchIndex >= token.End)
            {
                before.Enqueue(token);

                // Stryker disable once all : Undercounting only retains more context; previews use at most StringDifferencePreviewBudget rendered characters and compute omission markers from token positions.
                beforeLength += token.RenderedLength;

                // Only trimming too early is observable. Trimming at exactly the budget, or never trimming, only changes
                // how much context beyond the preview budget is retained.
                while (beforeLength > StringDifferenceContextBudget
                    // Stryker disable once Equality : At least one token stays retained either way, and a single token beyond the context budget never fits in a preview.
                    && before.Count > 1)
                {
                    beforeLength -= before.Dequeue().RenderedLength;
                }

                continue;
            }

            if (mismatch is null)
            {
                mismatch = token;
                continue;
            }

            after.Add(token);

            // Stryker disable once all : Undercounting only retains more context; previews use at most StringDifferencePreviewBudget rendered characters and compute omission markers from token positions.
            afterLength += token.RenderedLength;

            if (afterLength > StringDifferenceContextBudget)
            {
                // Stryker disable once Statement : Not stopping only retains more context than any preview can use.
                break;
            }
        }

        return new StringTokenWindow(value, before.ToArray(), mismatch, after.ToArray());
    }

    private sealed class StringTokenWindow
    {
        internal StringTokenWindow(string value, StringToken[] before, StringToken? mismatch, StringToken[] after)
        {
            Value = value;
            Before = before;
            Mismatch = mismatch;
            After = after;
        }

        internal string Value { get; }

        internal StringToken[] Before { get; }

        internal StringToken? Mismatch { get; }

        internal StringToken[] After { get; }

        internal bool IsRetainedPrefixSafe
            => (Before.Length == 0 || Before[0].Start == 0)
                && Before.All(token => token.IsSafePrefix);

        internal bool MismatchRequiresPlaceholder
            => Mismatch is StringToken token && token.RenderedLength > StringDifferencePreviewBudget / 2;
    }

    private readonly struct StringPreview
    {
        internal StringPreview(string text, int mismatchColumn, bool isPrefixSafe)
        {
            Text = text;
            MismatchColumn = mismatchColumn;
            IsPrefixSafe = isPrefixSafe;
        }

        internal string Text { get; }

        internal int MismatchColumn { get; }

        internal bool IsPrefixSafe { get; }
    }
}
