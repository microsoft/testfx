// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestTools.UnitTesting.Internal;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests;

public class StringEscapeHelperTests : TestContainer
{
    public void IsEscapedString_EmptyValueAndEmptyQuotes_ReturnsTrue()
        => StringEscapeHelper.IsEscapedString(string.Empty, "\"\"").Should().BeTrue();

    public void IsEscapedString_SingleQuoteCharacterRendering_ReturnsFalse()
        => StringEscapeHelper.IsEscapedString(string.Empty, "\"").Should().BeFalse();

    public void IsEscapedString_MissingLeadingQuote_ReturnsFalse()
        => StringEscapeHelper.IsEscapedString("a", "xa\"").Should().BeFalse();

    public void IsEscapedString_MissingTrailingQuote_ReturnsFalse()
        => StringEscapeHelper.IsEscapedString("a", "\"ax").Should().BeFalse();

    public void IsEscapedString_PlainCharacterMismatch_ReturnsFalse()
        => StringEscapeHelper.IsEscapedString("a", "\"b\"").Should().BeFalse();

    public void IsEscapedString_RenderingShorterThanValue_ReturnsFalse()
        => StringEscapeHelper.IsEscapedString("ab", "\"a\"").Should().BeFalse();

    public void IsEscapedString_RenderingLongerThanValue_ReturnsFalse()
        => StringEscapeHelper.IsEscapedString("a", "\"ab\"").Should().BeFalse();

    public void IsEscapedString_ShortEscapes_ReturnsTrue()
        => StringEscapeHelper.IsEscapedString("\"\\\0\n\r\t", "\"\\\"\\\\\\0\\n\\r\\t\"").Should().BeTrue();

    public void IsEscapedString_ShortEscapeWithWrongLetter_ReturnsFalse()
        => StringEscapeHelper.IsEscapedString("\n", "\"\\r\"").Should().BeFalse();

    public void IsEscapedString_ShortEscapeWithoutBackslash_ReturnsFalse()
        => StringEscapeHelper.IsEscapedString("\n", "\"an\"").Should().BeFalse();

    public void IsEscapedString_UnescapedNewline_ReturnsFalse()
        => StringEscapeHelper.IsEscapedString("\n", "\"\n\"").Should().BeFalse();

    public void IsEscapedString_UnicodeEscapes_ReturnsTrue()
        => StringEscapeHelper.IsEscapedString("\u0001\u001A\u001F\u0085\u009F", "\"\\u0001\\u001A\\u001F\\u0085\\u009F\"").Should().BeTrue();

    public void IsEscapedString_UnicodeEscapeWithLowercaseHexDigit_ReturnsFalse()
        => StringEscapeHelper.IsEscapedString("\u001A", "\"\\u001a\"").Should().BeFalse();

    public void IsEscapedString_UnicodeEscapeWithAnyWrongCharacter_ReturnsFalse()
    {
        string[] renderings =
        [
            "\"xu0085\"",
            "\"\\x0085\"",
            "\"\\u1085\"",
            "\"\\u0185\"",
            "\"\\u0095\"",
            "\"\\u0086\"",
        ];

        foreach (string rendering in renderings)
        {
            StringEscapeHelper.IsEscapedString("\u0085", rendering).Should().BeFalse(rendering);
        }
    }

    public void IsEscapedString_TruncatedUnicodeEscape_ReturnsFalse()
        => StringEscapeHelper.IsEscapedString("\u0001", "\"\\u000\"").Should().BeFalse();

    public void IsEscapedString_EscapedCharacterAgainstEmptyQuotes_ReturnsFalse()
    {
        StringEscapeHelper.IsEscapedString("\n", "\"\"").Should().BeFalse();
        StringEscapeHelper.IsEscapedString("\u0001", "\"\"").Should().BeFalse();
    }

    // A rendered quote escape can consume the closing quote; any following character must then be rejected without
    // reading past the end of the rendering.
    public void IsEscapedString_EscapeAfterClosingQuoteWasConsumed_ReturnsFalse()
    {
        StringEscapeHelper.IsEscapedString("\"\"", "\"\\\"").Should().BeFalse();
        StringEscapeHelper.IsEscapedString("\"\u0001", "\"\\\"").Should().BeFalse();
    }

    public void GetEscapedCharacterLength_UsesStandardEscapesOnly()
    {
        StringEscapeHelper.GetEscapedCharacterLength("a", 0).Should().Be(1);
        StringEscapeHelper.GetEscapedCharacterLength("\n", 0).Should().Be(2);
        StringEscapeHelper.GetEscapedCharacterLength("\"", 0).Should().Be(2);
        StringEscapeHelper.GetEscapedCharacterLength("\a", 0).Should().Be(6);
        StringEscapeHelper.GetEscapedCharacterLength("\u2028", 0).Should().Be(1);
    }

    public void GetEscapedCharacterLength_SurrogatePairAndUnpairedSurrogate()
    {
        StringEscapeHelper.GetEscapedCharacterLength("\uD83D\uDE00", 0).Should().Be(2);
        StringEscapeHelper.GetEscapedCharacterLength("\uD83Dx", 0).Should().Be(6);
        StringEscapeHelper.GetEscapedCharacterLength("x\uDE00", 1).Should().Be(6);
    }
}
