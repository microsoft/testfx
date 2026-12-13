// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.JUnitReport;
using Microsoft.Testing.Extensions.UnitTests.Helpers;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class JUnitXmlWriterBehaviorTests
{
    [TestMethod]
    public async Task WriteXmlAsync_CanceledBeforeEmptySuite_ThrowsWithTokenAndDisposesStream()
    {
        var fixture = new ReportBehaviorFixture();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        SuiteSet suites = CreateSuiteSet([CreateSuite("Suite", [])]);

        OperationCanceledException exception = await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => new JUnitXmlWriter(fixture.FileSystem.Object, fixture.Environment.Object, fixture.Framework.Object, 0, cancellation.Token)
                .WriteXmlAsync("report.xml", suites));

        Assert.AreEqual(cancellation.Token, exception.CancellationToken);
        Assert.IsTrue(fixture.WrittenFiles["report.xml"].IsDisposed);
    }

    [TestMethod]
    public async Task WriteXmlAsync_CanceledAfterSuiteStarts_ThrowsBeforeTestCaseAndDisposesStream()
    {
        var fixture = new ReportBehaviorFixture();
        using var cancellation = new CancellationTokenSource();
        fixture.Environment.SetupGet(environment => environment.MachineName).Returns(() =>
        {
            cancellation.Cancel();
            return "agent";
        });
        SuiteSet suites = CreateSuiteSet([CreateSuite("Suite", [CreateCase("case", new CapturedTestResult { RawUid = "raw", Outcome = "passed" })])]);

        OperationCanceledException exception = await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => new JUnitXmlWriter(fixture.FileSystem.Object, fixture.Environment.Object, fixture.Framework.Object, 0, cancellation.Token)
                .WriteXmlAsync("report.xml", suites));

        Assert.AreEqual(cancellation.Token, exception.CancellationToken);
        Assert.IsTrue(fixture.WrittenFiles["report.xml"].IsDisposed);
        Assert.IsEmpty(XDocument.Parse(fixture.WrittenFiles["report.xml"].Text).Descendants("testcase"));
    }

    [TestMethod]
    public async Task WriteXmlAsync_EmptyCompletedRun_EmitsModuleMetadataWithoutSuites()
    {
        var fixture = new ReportBehaviorFixture();
        SuiteSet suites = CreateSuiteSet([]);

        await new JUnitXmlWriter(fixture.FileSystem.Object, fixture.Environment.Object, fixture.Framework.Object, 23, CancellationToken.None)
            .WriteXmlAsync("report.xml", suites);

        XElement root = XDocument.Parse(fixture.WrittenFiles["report.xml"].Text).Root!;
        Assert.AreEqual("testsuites", root.Name.LocalName);
        Assert.AreEqual("Module", root.Attribute("name")!.Value);
        Assert.AreEqual("0", root.Attribute("tests")!.Value);
        Assert.AreEqual("0", root.Attribute("failures")!.Value);
        Assert.AreEqual("0", root.Attribute("errors")!.Value);
        Assert.AreEqual("0", root.Attribute("skipped")!.Value);
        Assert.AreEqual("0.000", root.Attribute("time")!.Value);
        Assert.AreEqual("2026-08-31T12:00:00.000", root.Attribute("timestamp")!.Value);
        Assert.IsEmpty(root.Elements());
    }

    [TestMethod]
    public async Task WriteXmlAsync_EmptyIncompleteRun_EmitsMetadataOnlySuite()
    {
        var fixture = new ReportBehaviorFixture();
        SuiteSet suites = CreateSuiteSet([]);

        await new JUnitXmlWriter(fixture.FileSystem.Object, fixture.Environment.Object, fixture.Framework.Object, 23, CancellationToken.None, isIncomplete: true)
            .WriteXmlAsync("report.xml", suites);

        XElement root = XDocument.Parse(fixture.WrittenFiles["report.xml"].Text).Root!;
        Assert.AreEqual("testsuites", root.Name.LocalName);
        Assert.AreEqual("Module", root.Attribute("name")!.Value);
        Assert.AreEqual("0", root.Attribute("tests")!.Value);
        Assert.AreEqual("0", root.Attribute("failures")!.Value);
        Assert.AreEqual("0", root.Attribute("errors")!.Value);
        Assert.AreEqual("0", root.Attribute("skipped")!.Value);
        Assert.AreEqual("0.000", root.Attribute("time")!.Value);
        Assert.AreEqual("2026-08-31T12:00:00.000", root.Attribute("timestamp")!.Value);

        XElement suite = Assert.ContainsSingle(root.Elements());
        const string expected = """
            <testsuite name="Module" tests="0" failures="0" errors="0" skipped="0" time="0.000" timestamp="2026-08-31T12:00:00.000" hostname="agent" id="0">
              <properties>
                <property name="test-framework" value="Test Framework" />
                <property name="test-framework-version" value="1.2.3" />
                <property name="test-framework-uid" value="fw" />
                <property name="exit-code" value="23" />
                <property name="run-status" value="aborted" />
                <property name="incomplete" value="true" />
              </properties>
            </testsuite>
            """;
        Assert.AreEqual(XElement.Parse(expected).ToString(), suite.ToString());
    }

    [TestMethod]
    [DataRow(false, 4, null, null, DisplayName = "Completed run")]
    [DataRow(true, 6, "aborted", "true", DisplayName = "Incomplete run")]
    public async Task WriteXmlAsync_MultipleSuites_UsesConsecutiveIdsWithoutMetadataOnlySuite(
        bool isIncomplete,
        int expectedPropertyCount,
        string? expectedRunStatus,
        string? expectedIncompleteValue)
    {
        var fixture = new ReportBehaviorFixture();
        Suite[] suites = [CreateSuite("First", []), CreateSuite("Second", []), CreateSuite("Third", [])];

        await new JUnitXmlWriter(fixture.FileSystem.Object, fixture.Environment.Object, fixture.Framework.Object, 0, CancellationToken.None, isIncomplete)
            .WriteXmlAsync("report.xml", CreateSuiteSet(suites));

        XElement[] elements = XDocument.Parse(fixture.WrittenFiles["report.xml"].Text).Root!.Elements().ToArray();
        Assert.HasCount(3, elements);
        Assert.AreEqual("First", elements[0].Attribute("name")!.Value);
        Assert.AreEqual("Second", elements[1].Attribute("name")!.Value);
        Assert.AreEqual("Third", elements[2].Attribute("name")!.Value);
        for (int i = 0; i < elements.Length; i++)
        {
            Assert.AreEqual("testsuite", elements[i].Name.LocalName);
            Assert.AreEqual(i.ToString(CultureInfo.InvariantCulture), elements[i].Attribute("id")!.Value);
            XElement properties = Assert.ContainsSingle(elements[i].Elements());
            Assert.AreEqual("properties", properties.Name.LocalName);
            Assert.HasCount(expectedPropertyCount, properties.Elements());
            Assert.AreEqual(expectedRunStatus, properties.Elements().SingleOrDefault(p => p.Attribute("name")!.Value == "run-status")?.Attribute("value")?.Value);
            Assert.AreEqual(expectedIncompleteValue, properties.Elements().SingleOrDefault(p => p.Attribute("name")!.Value == "incomplete")?.Attribute("value")?.Value);
        }
    }

    [TestMethod]
    public async Task WriteXmlAsync_IndependentCaseProperties_AreNotSuppressed()
    {
        var fixture = new ReportBehaviorFixture();
        TestCase[] cases =
        [
            CreateCase("uid only", new CapturedTestResult { RawUid = "raw1", Uid = "case-id", Outcome = "passed" }),
            CreateCase("path only", new CapturedTestResult { RawUid = "raw2", Outcome = "passed" }, testPath: "Root/leaf"),
            CreateCase("trait only", new CapturedTestResult { RawUid = "raw3", Outcome = "passed", Traits = [new("uid", "trait-value")] }),
            CreateCase("duplicate only", new CapturedTestResult { RawUid = "raw4", Outcome = "passed" }, duplicateIndex: 1),
            CreateCase("plain", new CapturedTestResult { RawUid = "raw5", Outcome = "passed", Traits = [] }),
        ];

        await new JUnitXmlWriter(fixture.FileSystem.Object, fixture.Environment.Object, fixture.Framework.Object, 0, CancellationToken.None)
            .WriteXmlAsync("report.xml", CreateSuiteSet([CreateSuite("Suite", cases)]));

        XElement[] actual = XDocument.Parse(fixture.WrittenFiles["report.xml"].Text).Descendants("testcase").ToArray();
        const string expected = """
            <cases>
              <testcase name="uid only" classname="Suite" time="0.000">
                <properties><property name="uid" value="case-id" /></properties>
              </testcase>
              <testcase name="path only" classname="Suite" time="0.000">
                <properties><property name="testpath" value="Root/leaf" /></properties>
              </testcase>
              <testcase name="trait only" classname="Suite" time="0.000">
                <properties><property name="trait.uid" value="trait-value" /></properties>
              </testcase>
              <testcase name="duplicate only" classname="Suite" time="0.000">
                <properties>
                  <property name="original-name" value="original" />
                  <property name="attempt-index" value="1" />
                  <property name="attempt-of" value="3" />
                </properties>
              </testcase>
              <testcase name="plain" classname="Suite" time="0.000" />
            </cases>
            """;
        Assert.AreEqual(XElement.Parse(expected).ToString(), new XElement("cases", actual).ToString());
    }

    [TestMethod]
    public async Task WriteXmlAsync_MissingOptionalFrameworkMetadata_OmitsOnlyOptionalProperties()
    {
        var fixture = new ReportBehaviorFixture();
        fixture.Framework.SetupGet(framework => framework.Version).Returns(string.Empty);
        fixture.Framework.SetupGet(framework => framework.Uid).Returns(string.Empty);

        await new JUnitXmlWriter(fixture.FileSystem.Object, fixture.Environment.Object, fixture.Framework.Object, 17, CancellationToken.None)
            .WriteXmlAsync("report.xml", CreateSuiteSet([CreateSuite("Suite", [])]));

        XElement properties = XDocument.Parse(fixture.WrittenFiles["report.xml"].Text).Descendants("properties").Single();
        const string expected = """
            <properties>
              <property name="test-framework" value="Test Framework" />
              <property name="exit-code" value="17" />
            </properties>
            """;
        Assert.AreEqual(XElement.Parse(expected).ToString(), properties.ToString());
    }

    [TestMethod]
    public void XmlSafeText_UnicodeBoundaries_PreservesLegalEndpoints()
    {
        // Build surrogate pairs at runtime so test metadata never contains invalid UTF-16.
        string input = new(['\uD7FF', '\uE000', '\uFFFD', '\uD800', '\uDC00', '\uDBFF', '\uDFFF']);
        Assert.AreEqual("\uD7FF\uE000\uFFFD\U00010000\U0010FFFF", JUnitXmlWriter.XmlSafeText(input));

        // Exercise the StringBuilder path as well as the unchanged-string path above.
        Assert.AreEqual("\uFFFD\uD7FF\uE000\uFFFD\U00010000\U0010FFFF", JUnitXmlWriter.XmlSafeText("\0" + input));
    }

    [TestMethod]
    public void XmlSafeText_TrailingHighSurrogate_ReplacesWithoutReadingPastEnd()
    {
        string input = new(['x', '\uD800']);
        Assert.AreEqual("x\uFFFD", JUnitXmlWriter.XmlSafeText(input));
        Assert.AreEqual("\uFFFDx\uFFFD", JUnitXmlWriter.XmlSafeText("\0" + input));
    }

    [TestMethod]
    public async Task WriteXmlAsync_EmitsCompleteOrderedCaseAndMetadata()
    {
        var fixture = new ReportBehaviorFixture();
        DateTimeOffset epoch = new(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var skipped = new TestCase
        {
            ClassName = "Suite",
            Name = "row [attempt 2]",
            OriginalName = "row",
            TestPath = "Root/row",
            DuplicateIndex = 2,
            DuplicateOf = 3,
            Result = new CapturedTestResult
            {
                RawUid = "raw",
                Uid = "uid",
                Outcome = "skipped",
                ErrorMessage = "not applicable",
                Duration = TimeSpan.FromMilliseconds(1250),
                StandardOutput = "line one\nline two",
                StandardError = "diagnostic",
                Traits = [new("Category", "a&b")],
            },
        };
        var plain = new TestCase
        {
            ClassName = "Suite",
            Name = "plain",
            OriginalName = "plain",
            TestPath = string.Empty,
            DuplicateIndex = 0,
            DuplicateOf = 0,
            Result = new CapturedTestResult { RawUid = "raw2", Outcome = "passed" },
        };
        var suites = new SuiteSet
        {
            Name = "Module",
            TotalTests = 2,
            TotalFailures = 0,
            TotalErrors = 0,
            TotalSkipped = 1,
            TotalDuration = TimeSpan.FromMilliseconds(1250),
            Timestamp = epoch,
            Suites =
            [
                new Suite
                {
                    Name = "Suite",
                    Tests = [skipped, plain],
                    Failures = 0,
                    Errors = 0,
                    Skipped = 1,
                    TotalDuration = TimeSpan.FromMilliseconds(1250),
                    Timestamp = epoch,
                },
            ],
        };

        await new JUnitXmlWriter(fixture.FileSystem.Object, fixture.Environment.Object, fixture.Framework.Object, 2, CancellationToken.None)
            .WriteXmlAsync("report.xml", suites);

        const string expected = """
            <testsuites name="Module" tests="2" failures="0" errors="0" skipped="1" time="1.250" timestamp="1970-01-01T00:00:00.000">
              <testsuite name="Suite" tests="2" failures="0" errors="0" skipped="1" time="1.250" timestamp="1970-01-01T00:00:00.000" hostname="agent" id="0">
                <properties>
                  <property name="test-framework" value="Test Framework" />
                  <property name="test-framework-version" value="1.2.3" />
                  <property name="test-framework-uid" value="fw" />
                  <property name="exit-code" value="2" />
                </properties>
                <testcase name="row [attempt 2]" classname="Suite" time="1.250">
                  <properties>
                    <property name="uid" value="uid" />
                    <property name="testpath" value="Root/row" />
                    <property name="original-name" value="row" />
                    <property name="attempt-index" value="2" />
                    <property name="attempt-of" value="3" />
                    <property name="trait.Category" value="a&amp;b" />
                  </properties>
                  <skipped message="not applicable" />
                  <system-out>line one
            line two</system-out>
                  <system-err>diagnostic</system-err>
                </testcase>
                <testcase name="plain" classname="Suite" time="0.000" />
              </testsuite>
            </testsuites>
            """;
        string actual = fixture.WrittenFiles["report.xml"].Text;
        Assert.AreEqual(XDocument.Parse(expected).ToString(), XDocument.Parse(actual).ToString());
        Assert.IsTrue(fixture.WrittenFiles["report.xml"].IsDisposed);
    }

    [TestMethod]
    [DataRow(null, "", DisplayName = "Null text")]
    [DataRow("", "", DisplayName = "Empty text")]
    [DataRow("a\uD83D\uDE00z", "a\uD83D\uDE00z", DisplayName = "Valid supplementary scalar")]
    [DataRow("a\u0001\uD83D\uDE00z", "a\uFFFD\uD83D\uDE00z", DisplayName = "Replacement before supplementary scalar")]
    [DataRow("LoneSurrogates", "\uFFFDz\uFFFD", DisplayName = "Lone surrogate code units")]
    [DataRow("\t\n\r\uFFFE\uFFFF", "\t\n\r\uFFFD\uFFFD", DisplayName = "XML whitespace and noncharacters")]
    public void XmlSafeText_PreservesLegalScalarsAndReplacesIllegalCodeUnits(string? input, string expected)
    {
        // Invalid UTF-16 cannot be transported faithfully through custom-attribute UTF-8 metadata.
        // Build it at runtime while keeping the result/report identity safe.
        if (input == "LoneSurrogates")
        {
            input = new string(['\uD800', 'z', '\uDC00']);
        }

        Assert.AreEqual(expected, JUnitXmlWriter.XmlSafeText(input));
    }

    private static SuiteSet CreateSuiteSet(IReadOnlyList<Suite> suites) => new()
    {
        Name = "Module",
        Suites = suites,
        TotalTests = suites.Sum(suite => suite.Tests.Count),
        TotalFailures = 0,
        TotalErrors = 0,
        TotalSkipped = 0,
        TotalDuration = TimeSpan.Zero,
        Timestamp = ReportBehaviorFixture.Start,
    };

    private static Suite CreateSuite(string name, IReadOnlyList<TestCase> tests) => new()
    {
        Name = name,
        Tests = tests,
        Failures = 0,
        Errors = 0,
        Skipped = 0,
        TotalDuration = TimeSpan.Zero,
        Timestamp = ReportBehaviorFixture.Start,
    };

    private static TestCase CreateCase(string name, CapturedTestResult result, string testPath = "", int duplicateIndex = 0) => new()
    {
        ClassName = "Suite",
        Name = name,
        OriginalName = "original",
        TestPath = testPath,
        DuplicateIndex = duplicateIndex,
        DuplicateOf = 3,
        Result = result,
    };
}
