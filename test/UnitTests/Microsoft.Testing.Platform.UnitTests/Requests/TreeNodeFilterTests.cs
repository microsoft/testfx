// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Requests;
#pragma warning disable CS0618 // Type or member is obsolete

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
public sealed class TreeNodeFilterTests
{
    [TestMethod]
    public void MatchAllFilter_MatchesAnyPath()
    {
        TreeNodeFilter filter = new("/**");
        Assert.IsTrue(filter.MatchesFilter("/Any/Path", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/Path/Of/The/Test", new PropertyBag()));
    }

    [TestMethod]
    public void MatchAllFilter_MatchesSubpaths()
    {
        TreeNodeFilter filter = new("/Path/**");
        Assert.IsTrue(filter.MatchesFilter("/Path/Of/The/Test", new PropertyBag()));
    }

    [TestMethod]
    public void MatchAllFilter_Invalid() => Assert.ThrowsExactly<InvalidOperationException>(() => _ = new TreeNodeFilter("/A(&B)"));

    [TestMethod]
    public void EmptyFilter_DoesNotMatchAnyPath_AndDoesNotThrow()
    {
        TreeNodeFilter filter = new(string.Empty);
        Assert.IsFalse(filter.MatchesFilter("/Any/Path", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/A", new PropertyBag()));
    }

    [TestMethod]
    public void MatchAllFilter_DoNotAllowInMiddleOfFilter() => Assert.ThrowsExactly<ArgumentException>(() => _ = new TreeNodeFilter("/**/Path"));

    [TestMethod]
    public void MatchWildcard_MatchesSubstrings()
    {
        TreeNodeFilter filter = new("/*.UnitTests");
        Assert.IsTrue(filter.MatchesFilter("/ProjectA.UnitTests", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/ProjectB.FunctionalTests", new PropertyBag()));
    }

    [TestMethod]
    public void LiteralSegment_IsCaseInsensitive()
    {
        TreeNodeFilter filter = new("/MyAssembly/*/MyClass");
        Assert.IsTrue(filter.MatchesFilter("/MyAssembly/MyNamespace/MyClass", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/MYASSEMBLY/MyNamespace/myclass", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/MyAssembly/MyNamespace/MyClass2", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/MyAssembly/MyNamespace/MyKlass", new PropertyBag()));
    }

    [TestMethod]
    public void LiteralSegment_WithEscapedCharacters_MatchesExactly()
    {
        TreeNodeFilter filter = new("/My.Assembly/Method\\(1, 2\\)");
        Assert.IsTrue(filter.MatchesFilter("/My.Assembly/Method(1, 2)", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/my.assembly/method(1, 2)", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/MyXAssembly/Method(1, 2)", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/My.Assembly/Method(1, 3)", new PropertyBag()));
    }

    [TestMethod]
    public void LiteralSegment_NonAsciiCaseEquivalence_MatchesLikeRegex()
    {
        // The Kelvin sign (U+212A) is case-insensitively equal to 'K' and 'k' in a regex, but not in an ordinal comparison.
        TreeNodeFilter filter = new("/Kelvin");
        Assert.IsTrue(filter.MatchesFilter("/\u212Aelvin", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/\u212Belvin", new PropertyBag()));

        TreeNodeFilter nonAsciiFilter = new("/\u00C9t\u00E9");
        Assert.IsTrue(nonAsciiFilter.MatchesFilter("/\u00E9T\u00C9", new PropertyBag()));
        Assert.IsFalse(nonAsciiFilter.MatchesFilter("/Ete", new PropertyBag()));
    }

    [TestMethod]
    public void Segment_WithNewLine_MatchesLikeRegex()
    {
        // '$' matches before a final new line, and '.' doesn't match a new line.
        Assert.IsTrue(new TreeNodeFilter("/A").MatchesFilter("/A\n", new PropertyBag()));
        Assert.IsFalse(new TreeNodeFilter("/A").MatchesFilter("/A\nB", new PropertyBag()));
        Assert.IsTrue(new TreeNodeFilter("/*").MatchesFilter("/A\n", new PropertyBag()));
        Assert.IsFalse(new TreeNodeFilter("/*").MatchesFilter("/A\nB", new PropertyBag()));
    }

    // '**' must match the segment right below the node like the regex '.*.*' does, whether or not the path continues
    // below that segment.
    [TestMethod]
    [DataRow("/A/**", "/A/B\nC", false)]
    [DataRow("/A/**", "/A/B\nC/D", false)]
    [DataRow("/A/**", "/A/B\n/D", true)]
    [DataRow("/A/(B|**)", "/A/B\nC/D", false)]
    public void MatchAllNodesBelow_WithNewLineInSegment_MatchesLikeRegex(string filter, string path, bool expected)
        => Assert.AreEqual(expected, new TreeNodeFilter(filter).MatchesFilter(path, new PropertyBag()));

    [TestMethod]
    public void LiteralSegment_TurkishCulture_MatchesLikeRegex()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            TreeNodeFilter filter = new("/file");
            bool regexMatches = new Regex("^file$", RegexOptions.IgnoreCase).IsMatch("FILE");

            Assert.AreEqual(regexMatches, filter.MatchesFilter("/FILE", new PropertyBag()));
            Assert.IsTrue(filter.MatchesFilter("/file", new PropertyBag()));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [TestMethod]
    public void LiteralSegment_CultureChangedToTurkishAfterConstruction_MatchesLikeRegex()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            TreeNodeFilter filter = new("/file");
            Regex regex = new("^file$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

            // On .NET Framework, the regex uses the current culture when matching, so 'I' no longer matches 'i'.
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            Assert.AreEqual(regex.IsMatch("FILE"), filter.MatchesFilter("/FILE", new PropertyBag()));
            Assert.IsTrue(filter.MatchesFilter("/file", new PropertyBag()));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [TestMethod]
    public void WildcardSegment_CultureChangedToTurkishBeforeFirstMatch_MatchesLikeRegex()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            TreeNodeFilter filter = new("/FILE*");
            Regex regex = new("^FILE.*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

            // The filter's regex is created on first use, but must still use the culture the filter was created under.
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            Assert.MatchesRegex(regex, "file1");
            Assert.IsTrue(filter.MatchesFilter("/file1", new PropertyBag()));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [TestMethod]
    public void EscapeSequences_SupportsWildcard()
    {
        TreeNodeFilter filter = new("/*.\\*UnitTests");
        Assert.IsTrue(filter.MatchesFilter("/ProjectA.*UnitTests", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.*UnitTests", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/ProjectB.AUnitTests", new PropertyBag()));
    }

    [TestMethod]
    public void EscapeSequences_SupportsParentheses()
    {
        TreeNodeFilter filter = new("/*.\\(UnitTests\\)");
        Assert.IsTrue(filter.MatchesFilter("/ProjectA.(UnitTests)", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.(UnitTests)", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/ProjectB.(UnitTests", new PropertyBag()));
    }

    [TestMethod]
    public void EscapeSequences_ThrowsIfLastCharIsAnEscapeChar() => Assert.ThrowsExactly<InvalidOperationException>(() => _ = new TreeNodeFilter("/*.\\(UnitTests\\)\\"));

    [TestMethod]
    public void OrExpression_WorksForLiteralStrings()
    {
        TreeNodeFilter filter = new("/A|B");
        Assert.IsTrue(filter.MatchesFilter("/A", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/B", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/C", new PropertyBag()));
    }

    [TestMethod]
    public void OrExpression_WorksForSinglePathSegmentInsideParentheses()
    {
        TreeNodeFilter filter = new("/*/*/*/(MyTest1|MyTest2)");

        Assert.IsTrue(filter.MatchesFilter("/A/B/C/MyTest1", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/A/B/C/MyTest2", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/A/B/C/MyTest3", new PropertyBag()));
    }

    [TestMethod]
    public void FullPathOrInsideParenthesizedExpressions_IsNotSupported_ThrowsActionableMessage()
    {
        const string Filter = "(/*/*/*/MyTest1)|(/*/*/*/MyTest2)";
        InvalidOperationException exception = Assert.ThrowsExactly<InvalidOperationException>(
            () => _ = new TreeNodeFilter(Filter));

        // Verify the diagnostic includes the original filter string (so the test fails if the
        // filter is no longer threaded through to the exception message).
        Assert.IsTrue(
            exception.Message.Contains(Filter, StringComparison.Ordinal),
            $"Expected exception message to contain the original filter '{Filter}', but was: {exception.Message}");

        // Verify the diagnostic also surfaces the suggested supported syntax.
        Assert.IsTrue(
            exception.Message.Contains("/A/B/C/(X|Y)", StringComparison.Ordinal),
            $"Expected exception message to contain the suggested syntax '/A/B/C/(X|Y)', but was: {exception.Message}");
    }

    [TestMethod]
    public void AndExpression()
    {
        TreeNodeFilter filter = new("/(*.UnitTests)&(*ProjectB*)");
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/Hello.ProjectB.UnitTests", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/ProjectC.UnitTests", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/ProjectC.UnitTests.SomeExtension", new PropertyBag()));
    }

    [TestMethod]
    public void NotExpression_DisallowSuffix()
    {
        TreeNodeFilter filter = new("/(!*UnitTests)");
        Assert.IsFalse(filter.MatchesFilter("/A.UnitTests", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/UnitTests", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/A", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/UnitTests.A", new PropertyBag()));
    }

    [TestMethod]
    public void NotExpression_DisallowPrefix()
    {
        TreeNodeFilter filter = new("/(!UnitTests*)");
        Assert.IsFalse(filter.MatchesFilter("/UnitTests.A", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/UnitTests", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/A", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/A.UnitTests", new PropertyBag()));
    }

    [TestMethod]
    public void NotExpression_DisallowContains()
    {
        TreeNodeFilter filter = new("/(!*UnitTests*)");
        Assert.IsFalse(filter.MatchesFilter("/UnitTests.A", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/A.UnitTests", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/UnitTests", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/A", new PropertyBag()));
    }

    [TestMethod]
    public void NotExpression_CombinedWithAND_Parenthesized()
    {
        // Matches anything except A*Z
        TreeNodeFilter filter = new("/(!(A*&*Z))");
        Assert.IsFalse(filter.MatchesFilter("/AZ", new PropertyBag())); // !(true && true)  ==> false
        Assert.IsFalse(filter.MatchesFilter("/ABCZ", new PropertyBag())); // !(true && true)  ==> false
        Assert.IsTrue(filter.MatchesFilter("/C", new PropertyBag())); // !(false && false) ==> true
        Assert.IsTrue(filter.MatchesFilter("/A", new PropertyBag())); // !(true && false)  ==> true
        Assert.IsTrue(filter.MatchesFilter("/ABC", new PropertyBag())); // !(true && false)  ==> true
        Assert.IsTrue(filter.MatchesFilter("/Z", new PropertyBag())); // !(false && true)  ==> true
        Assert.IsTrue(filter.MatchesFilter("/XYZ", new PropertyBag())); // !(false && true) ==> true
    }

    [TestMethod]
    public void NotExpression_CombinedWithOR_Parenthesized()
    {
        // Doesn't match A*, and also doesn't match *Z
        TreeNodeFilter filter = new("/(!(A*|*Z))");
        Assert.IsFalse(filter.MatchesFilter("/AZ", new PropertyBag())); // !(true || true) ==> false
        Assert.IsFalse(filter.MatchesFilter("/AB", new PropertyBag())); // !(true || false) ==> false
        Assert.IsFalse(filter.MatchesFilter("/A", new PropertyBag())); // !(true || true) ==> false
        Assert.IsFalse(filter.MatchesFilter("/ABZ", new PropertyBag())); // !(true || true) ==> false
        Assert.IsFalse(filter.MatchesFilter("/YZ", new PropertyBag())); // !(false || true) ==> false
        Assert.IsFalse(filter.MatchesFilter("/Z", new PropertyBag())); // !(false || true) ==> false

        Assert.IsTrue(filter.MatchesFilter("/C", new PropertyBag())); // !(false || false) ==> true
        Assert.IsTrue(filter.MatchesFilter("/CA", new PropertyBag())); // !(false || false) ==> true
        Assert.IsTrue(filter.MatchesFilter("/ZS", new PropertyBag())); // !(false || false) ==> true
        Assert.IsTrue(filter.MatchesFilter("/ZA", new PropertyBag())); // !(false || false) ==> true
        Assert.IsTrue(filter.MatchesFilter("/ZYYA", new PropertyBag())); // !(false || false) ==> true
    }

    [TestMethod]
    public void NotExpression_CombinedWithAND_NotParenthesized()
    {
        // Matches anything that doesn't start with A, but should end with Z
        TreeNodeFilter filter = new("/(!A*&*Z)");

        // Cases not ending with Z, filter doesn't match.
        Assert.IsFalse(filter.MatchesFilter("/A", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/ZA", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/AZA", new PropertyBag()));

        // Cases ending with Z but starts with A. Filter shouldn't match.
        Assert.IsFalse(filter.MatchesFilter("/AZ", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/ABZ", new PropertyBag()));

        // Cases ending with Z and don't start with A. Filter should match.
        Assert.IsTrue(filter.MatchesFilter("/BAZ", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/BZ", new PropertyBag()));
    }

    [TestMethod]
    public void NotExpression_CombinedWithOR_NotParenthesized()
    {
        // Matches anything that either doesn't start with A, or ends with Z
        TreeNodeFilter filter = new("/(!A*|*Z)");

        // Cases not starting with A
        Assert.IsTrue(filter.MatchesFilter("/Y", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/Z", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/ZA", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/ZAZ", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/YAZ", new PropertyBag()));

        // Cases starting with A, and ending with Z
        Assert.IsTrue(filter.MatchesFilter("/AZ", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/ABZ", new PropertyBag()));

        // Cases starting with A, and not ending with Z
        Assert.IsFalse(filter.MatchesFilter("/A", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/AB", new PropertyBag()));
        Assert.IsFalse(filter.MatchesFilter("/AZB", new PropertyBag()));
    }

    [TestMethod]
    public void Parentheses_EnsuresOrdering()
    {
        TreeNodeFilter filter = new("/((*.UnitTests)&(*ProjectB*))|C");
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/Hello.ProjectB.UnitTests", new PropertyBag()));
        Assert.IsTrue(filter.MatchesFilter("/C", new PropertyBag()));

        // Would be `true` if the expr would be interpreted as `*.UnitTests & (*.ProjectB* | C)`
        Assert.IsFalse(filter.MatchesFilter("/C.UnitTests", new PropertyBag()));
    }

    [TestMethod]
    public void Parenthesis_DisallowSeparatorInside()
        => Assert.ThrowsExactly<InvalidOperationException>(() => new TreeNodeFilter("/(A/B)"));

    [TestMethod]
    public void Parameters_PropertyCheck()
    {
        TreeNodeFilter filter = new("/*.UnitTests[Tag=Fast]");
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag(new TestMetadataProperty("Tag", "Fast"))));
        Assert.IsFalse(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag(new TestMetadataProperty("Tag", "Slow"))));
        Assert.IsFalse(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag()));
    }

    [TestMethod]
    public void Parameters_NegatedPropertyCheck()
    {
        TreeNodeFilter filter = new("/*.UnitTests[Tag!=Fast]");
        Assert.IsFalse(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag(new TestMetadataProperty("Tag", "Fast"))));
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag(new TestMetadataProperty("Tag", "Slow"))));
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag()));
    }

    [TestMethod]
    public void Parameters_NegatedPropertyCheckWithMatchAllFilter()
    {
        TreeNodeFilter filter = new("/**[Tag!=Fast]");
        Assert.IsFalse(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag(new TestMetadataProperty("Tag", "Fast"))));
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag(new TestMetadataProperty("Tag", "Slow"))));
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag()));
    }

    [TestMethod]
    public void Parameters_NegatedPropertyCheckCombinedWithAnd()
    {
        TreeNodeFilter filter = new("/*.UnitTests[(Tag!=Fast)&(Tag!=Slow)]");
        Assert.IsFalse(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag(new TestMetadataProperty("Tag", "Fast"))));
        Assert.IsFalse(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag(new TestMetadataProperty("Tag", "Slow"))));
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag()));
    }

    [TestMethod]
    public void Parameters_NegatedPropertyCheckCombinedWithOr()
    {
        TreeNodeFilter filter = new("/*.UnitTests[(Tag!=Fast)|(Tag!=Slow)]");
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag(new TestMetadataProperty("Tag", "Fast"))));
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag(new TestMetadataProperty("Tag", "Slow"))));
        Assert.IsTrue(filter.MatchesFilter("/ProjectB.UnitTests", new PropertyBag()));
    }

    [TestMethod]
    public void Parameters_DisallowAtStart()
        => Assert.ThrowsExactly<InvalidOperationException>(() => _ = new TreeNodeFilter("/[Tag=Fast]"));

    [TestMethod]
    public void Parameters_DisallowEmpty()
        => Assert.ThrowsExactly<InvalidOperationException>(() => _ = new TreeNodeFilter("/Path[]"));

    [TestMethod]
    public void Parameters_DisallowMultiple()
        => Assert.ThrowsExactly<InvalidOperationException>(() => _ = new TreeNodeFilter("/Path[Prop=2][Prop=B]"));

    [TestMethod]
    public void Parameters_DisallowNested()
        => Assert.ThrowsExactly<InvalidOperationException>(() => _ = new TreeNodeFilter("/Path[X=[Y=1]]"));

    [DataRow("/A/B", "/A/B", true)]
    [DataRow("/A/B", "/A%2FB", false)]
    [DataRow("/A%2FB", "/A/B", false)]
    [DataRow("/A%2FB", "/A%2FB", true)]
    [TestMethod]
    public void TestNodeFilterNeedsUrlEncodingOfSlashes(string filter, string nodePath, bool isMatched)
    {
        TreeNodeFilter filterInstance = new(filter);
        PropertyBag nodeProperties = new();

        if (isMatched)
        {
            Assert.IsTrue(filterInstance.MatchesFilter(nodePath, nodeProperties));
        }
        else
        {
            Assert.IsFalse(filterInstance.MatchesFilter(nodePath, nodeProperties));
        }
    }

    [DataRow("/A/B[ValueWithSlash=Some/thing]", "/A/B", true)]
    [DataRow("/A/B[ValueWithSlash=Some%2Fthing]", "/A/B", false)]
    [DataRow("/A/B[Other/thing=KeyWithSlash]", "/A/B", true)]
    [DataRow("/A/B[Other%2Fthing=KeyWithSlash]", "/A/B", false)]
    [DataRow("/A%2FB[ValueWithSlash=Some/thing]", "/A%2FB", true)]
    [DataRow("/A%2FB[ValueWithSlash=Some%2Fthing]", "/A%2FB", false)]
    [DataRow("/A%2FB[Other/thing=KeyWithSlash]", "/A%2FB", true)]
    [DataRow("/A%2FB[Other%2Fthing=KeyWithSlash]", "/A%2FB", false)]
    [TestMethod]
    public void PropertiesDoNotNeedUrlEncodingOfSlashes(string filter, string nodePath, bool isMatched)
    {
        TreeNodeFilter filterInstance = new(filter);
        PropertyBag nodeProperties = new(
            new TestMetadataProperty("Tag", "Fast"),
            new TestMetadataProperty("ValueWithSlash", "Some/thing"),
            new TestMetadataProperty("Other/thing", "KeyWithSlash"));

        if (isMatched)
        {
            Assert.IsTrue(filterInstance.MatchesFilter(nodePath, nodeProperties));
        }
        else
        {
            Assert.IsFalse(filterInstance.MatchesFilter(nodePath, nodeProperties));
        }
    }

    [TestMethod]
    public void MatchAllFilterWithPropertyExpression()
    {
        TreeNodeFilter filter = new("/**[A=B]");
        Assert.IsTrue(filter.MatchesFilter("/A/B/C/D", new PropertyBag(new TestMetadataProperty("A", "B"))));
        Assert.IsFalse(filter.MatchesFilter("/A/B/C/D", new PropertyBag(new TestMetadataProperty("A", "C"))));
    }

    [TestMethod]
    public void MatchAllFilterSubpathWithPropertyExpression()
    {
        TreeNodeFilter filter = new("/A/**[A=B]");
        Assert.IsTrue(filter.MatchesFilter("/A/B/C/D", new PropertyBag(new TestMetadataProperty("A", "B"))));
        Assert.IsFalse(filter.MatchesFilter("/B/A/C/D", new PropertyBag(new TestMetadataProperty("A", "B"))));
    }

    [TestMethod]
    public void MatchAllFilterWithPropertyExpression_DoNotAllowInMiddleOfFilter() => Assert.ThrowsExactly<ArgumentException>(() => _ = new TreeNodeFilter("/**/Path[A=B]"));

    [DataRow("/**", false)]
    [DataRow("/A/B", false)]
    [DataRow("/(A|B)", false)]
    [DataRow("/(A&B)", false)]
    [DataRow("/*.UnitTests[Tag=Fast]", true)]
    [DataRow("/**[A=B]", true)]
    [DataRow("/(A[Tag=Fast]&B)", true)]
    [TestMethod]
    public void ContainsPropertyFilters_ReturnsExpectedValue(string filterExpression, bool expected)
    {
        TreeNodeFilter filter = new(filterExpression);
        Assert.AreEqual(expected, filter.ContainsPropertyFilters);
    }
}
