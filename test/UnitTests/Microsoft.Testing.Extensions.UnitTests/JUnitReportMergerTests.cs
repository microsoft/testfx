// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.JUnitReport;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class JUnitReportMergerTests
{
    [TestMethod]
    public void Merge_WithNullReports_ThrowsArgumentNullException()
        => Assert.ThrowsExactly<ArgumentNullException>(() => JUnitReportMerger.Merge(null!, "run"));

    [TestMethod]
    public void Merge_WithNoReports_ThrowsArgumentException()
        => Assert.ThrowsExactly<ArgumentException>(() => JUnitReportMerger.Merge([], "run"));

    [TestMethod]
    public async Task MergeToFileAsync_WithNoInputs_ThrowsWithoutCreatingOutputDirectory()
    {
        string tempDirectory = Path.Combine(Path.GetTempPath(), $"junit-merge-{Guid.NewGuid():N}");
        try
        {
            string output = Path.Combine(tempDirectory, "out", "merged.xml");
            await Assert.ThrowsExactlyAsync<ArgumentException>(
                () => JUnitReportMerger.MergeToFileAsync([], output, "run", CancellationToken.None));

            Assert.IsFalse(Directory.Exists(tempDirectory));
        }
        finally
        {
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }

    [TestMethod]
    public void Merge_SumsRootCounters()
    {
        XDocument a = BuildReport(tests: 3, failures: 1, errors: 0, skipped: 1, time: 1.5);
        XDocument b = BuildReport(tests: 4, failures: 0, errors: 2, skipped: 0, time: 2.25);

        XElement root = JUnitReportMerger.Merge([a, b], "run").Root!;

        Assert.AreEqual("7", root.Attribute("tests")!.Value);
        Assert.AreEqual("1", root.Attribute("failures")!.Value);
        Assert.AreEqual("2", root.Attribute("errors")!.Value);
        Assert.AreEqual("1", root.Attribute("skipped")!.Value);
        Assert.AreEqual("3.750", root.Attribute("time")!.Value);
    }

    [TestMethod]
    public void Merge_UnionsSuitesAndReassignsSequentialIds()
    {
        XDocument a = BuildReport(suites: [Suite("SuiteA"), Suite("SuiteB")]);
        XDocument b = BuildReport(suites: [Suite("SuiteC")]);

        XElement root = JUnitReportMerger.Merge([a, b], "run").Root!;

        List<XElement> suites = [.. root.Elements().Where(e => e.Name.LocalName == "testsuite")];
        Assert.HasCount(3, suites);
        List<string> ids = [.. suites.Select(s => s.Attribute("id")!.Value)];
        Assert.AreSequenceEqual(["0", "1", "2"], ids);
        List<string> names = [.. suites.Select(s => s.Attribute("name")!.Value)];
        Assert.Contains("SuiteA", names);
        Assert.Contains("SuiteC", names);
    }

    [TestMethod]
    public void Merge_SetsProvidedReportName()
    {
        XElement root = JUnitReportMerger.Merge([BuildReport(), BuildReport()], "my-merged-run").Root!;

        Assert.AreEqual("testsuites", root.Name.LocalName);
        Assert.AreEqual("my-merged-run", root.Attribute("name")!.Value);
    }

    [TestMethod]
    public void Merge_TimestampIsEarliestAcrossInputs()
    {
        XDocument a = BuildReport(timestamp: new DateTimeOffset(2020, 1, 1, 12, 0, 0, TimeSpan.Zero));
        XDocument b = BuildReport(timestamp: new DateTimeOffset(2020, 1, 1, 9, 0, 0, TimeSpan.Zero));

        XElement root = JUnitReportMerger.Merge([a, b], "run").Root!;

        Assert.AreEqual("2020-01-01T09:00:00.000", root.Attribute("timestamp")!.Value);
    }

    [TestMethod]
    public void Merge_SupportsBareTestSuiteRootedInput()
    {
        // A document rooted at a bare <testsuite> (rather than <testsuites>) is a valid JUnit shape
        // and must not be silently dropped.
        var bareSuite = new XDocument(Suite("BareSuite", tests: 2, failures: 1));
        XDocument normal = BuildReport(tests: 3);

        XElement root = JUnitReportMerger.Merge([bareSuite, normal], "run").Root!;

        Assert.HasCount(2, root.Elements().Where(e => e.Name.LocalName == "testsuite"));
        Assert.AreEqual("5", root.Attribute("tests")!.Value);
        Assert.AreEqual("1", root.Attribute("failures")!.Value);
    }

    [TestMethod]
    public void Merge_DerivesCountersFromSuitesWhenRootAggregatesMissing()
    {
        // Root carries no aggregate attributes; totals must still come from the child suites.
        var rootWithoutAggregates = new XDocument(new XElement("testsuites", new XAttribute("name", "asm"), Suite("S1", tests: 4, skipped: 2)));
        XDocument normal = BuildReport(tests: 1);

        XElement root = JUnitReportMerger.Merge([rootWithoutAggregates, normal], "run").Root!;

        Assert.AreEqual("5", root.Attribute("tests")!.Value);
        Assert.AreEqual("2", root.Attribute("skipped")!.Value);
    }

    [TestMethod]
    public void MergeRetryAttempts_KeepsOneFinalOutcomePerLogicalTest()
    {
        XDocument firstAttempt = BuildReport(suites:
        [
            Suite(
                "Suite",
                tests: 2,
                failures: 1,
                time: 0.3,
                testCases:
                [
                    TestCase("AlwaysPasses", time: 0.1),
                    TestCase("Flaky", time: 0.2, outcomeElement: new XElement("failure")),
                ]),
        ]);
        XDocument secondAttempt = BuildReport(suites:
        [
            Suite(
                "Suite",
                tests: 1,
                time: 0.05,
                testCases: [TestCase("Flaky", time: 0.05)]),
        ]);

        XElement root = JUnitReportMerger.Merge(
            [firstAttempt, secondAttempt],
            "run",
            JUnitMergeMode.CollapseRetryAttempts).Root!;

        Assert.AreEqual("2", root.Attribute("tests")!.Value);
        Assert.AreEqual("0", root.Attribute("failures")!.Value);
        Assert.AreEqual("0.150", root.Attribute("time")!.Value);
        XElement suite = root.Element("testsuite")!;
        Assert.AreEqual("2", suite.Attribute("tests")!.Value);
        Assert.AreEqual("0", suite.Attribute("failures")!.Value);
        Assert.AreSequenceEqual(
            ["AlwaysPasses", "Flaky"],
            suite.Elements("testcase").Select(testCase => testCase.Attribute("name")!.Value));
        Assert.IsEmpty(suite.Elements("testcase").Single(testCase => testCase.Attribute("name")!.Value == "Flaky").Elements("failure"));
    }

    [TestMethod]
    public void MergeRetryAttempts_RecomputesFinalOutcomeCountersAcrossSuites()
    {
        XDocument firstAttempt = BuildReport(suites:
        [
            Suite(
                "First",
                tests: 99,
                failures: 91,
                errors: 92,
                skipped: 93,
                time: 99,
                testCases:
                [
                    TestCase("Failure"),
                    TestCase("Error"),
                    TestCase("Skipped", time: 0.3, outcomeElement: new XElement("skipped")),
                    TestCase("Recovered", outcomeElement: new XElement("failure")),
                ]),
            Suite(
                "Second",
                tests: 88,
                failures: 81,
                errors: 82,
                skipped: 83,
                time: 88,
                testCases:
                [
                    TestCase("Failure", time: 0.5, outcomeElement: new XElement("failure")),
                    TestCase("Error", time: 0.6, outcomeElement: new XElement("error")),
                    TestCase("Skipped", time: 0.7, outcomeElement: new XElement("skipped")),
                    TestCase("Passed", time: 0.8),
                ]),
        ]);
        XElement finalFailure = TestCase("Failure", time: 0.1, outcomeElement: new XElement("failure"));
        // The duplicate failure element checks that a testcase with several failure entries still counts once.
        finalFailure.Add(new XElement("failure"), new XElement("system-out", "failure details"));
        XElement finalError = TestCase("Error", time: 0.2, outcomeElement: new XElement("error"));
        finalError.Add(new XElement("error"), new XElement("system-err", "error details"));
        XDocument secondAttempt = BuildReport(suites:
        [
            Suite("First", testCases: [finalFailure, finalError, TestCase("Recovered", time: 0.4)]),
        ]);

        XElement root = JUnitReportMerger.Merge(
            [firstAttempt, secondAttempt],
            "retry-run",
            JUnitMergeMode.CollapseRetryAttempts).Root!;

        Assert.AreEqual("retry-run", (string?)root.Attribute("name"));
        Assert.AreEqual("8", (string?)root.Attribute("tests"));
        Assert.AreEqual("2", (string?)root.Attribute("failures"));
        Assert.AreEqual("2", (string?)root.Attribute("errors"));
        Assert.AreEqual("2", (string?)root.Attribute("skipped"));
        Assert.AreEqual("3.600", (string?)root.Attribute("time"));
        Assert.AreSequenceEqual(
            [("First", "0", "4", "1", "1", "1", "1.000"), ("Second", "1", "4", "1", "1", "1", "2.600")],
            root.Elements("testsuite").Select(suite => (
                (string?)suite.Attribute("name"),
                (string?)suite.Attribute("id"),
                (string?)suite.Attribute("tests"),
                (string?)suite.Attribute("failures"),
                (string?)suite.Attribute("errors"),
                (string?)suite.Attribute("skipped"),
                (string?)suite.Attribute("time"))));
        Assert.AreSequenceEqual(
            [
                ("First", "Failure", "0.100", "failure,failure,system-out"),
                ("First", "Error", "0.200", "error,error,system-err"),
                ("First", "Skipped", "0.300", "skipped"),
                ("First", "Recovered", "0.400", string.Empty),
                ("Second", "Failure", "0.500", "failure"),
                ("Second", "Error", "0.600", "error"),
                ("Second", "Skipped", "0.700", "skipped"),
                ("Second", "Passed", "0.800", string.Empty),
            ],
            root.Elements("testsuite").SelectMany(suite => suite.Elements("testcase").Select(testCase => (
                (string?)suite.Attribute("name"),
                (string?)testCase.Attribute("name"),
                (string?)testCase.Attribute("time"),
                string.Join(",", testCase.Elements().Select(element => element.Name.LocalName))))));
    }

    [TestMethod]
    public void MergeRetryAttempts_UsesEarliestValidTimestampInUtc()
    {
        var firstAttempt = XDocument.Parse(
            """
            <testsuites timestamp="1990-01-01T00:00:00Z">
              <testsuite name="Suite" timestamp="2025-02-03T10:00:00+02:00">
                <testcase name="Test" />
              </testsuite>
            </testsuites>
            """);
        var secondAttempt = XDocument.Parse(
            """
            <testsuites>
              <testsuite name="Suite" timestamp="2025-02-03T08:30:00+01:00">
                <testcase name="Test" />
              </testsuite>
              <testsuite name="Later" timestamp="2025-02-03T07:45:00Z" />
              <testsuite name="Invalid" timestamp="not-a-timestamp" />
              <testsuite name="Missing" />
            </testsuites>
            """);

        XElement root = JUnitReportMerger.Merge(
            [firstAttempt, secondAttempt],
            "run",
            JUnitMergeMode.CollapseRetryAttempts).Root!;

        Assert.AreEqual("2025-02-03T07:30:00.000", (string?)root.Attribute("timestamp"));
        Assert.AreSequenceEqual(
            ["Suite", "Later", "Invalid", "Missing"],
            root.Elements("testsuite").Select(suite => (string?)suite.Attribute("name")));
        Assert.AreEqual("1", (string?)root.Attribute("tests"));
    }

    [TestMethod]
    public void MergeRetryAttempts_WithoutValidTimestamps_OmitsRootTimestamp()
    {
        var report = XDocument.Parse(
            """
            <testsuites timestamp="2025-02-03T00:00:00Z">
              <testsuite name="Missing">
                <testcase name="Test" />
              </testsuite>
              <testsuite name="Empty" timestamp="" />
              <testsuite name="Invalid" timestamp="not-a-timestamp" />
            </testsuites>
            """);

        XElement root = JUnitReportMerger.Merge([report], "run", JUnitMergeMode.CollapseRetryAttempts).Root!;

        Assert.IsNull(root.Attribute("timestamp"));
        Assert.AreSequenceEqual(
            ["Missing", "Empty", "Invalid"],
            root.Elements("testsuite").Select(suite => (string?)suite.Attribute("name")));
        Assert.AreEqual("1", (string?)root.Attribute("tests"));
        Assert.AreEqual("Test", (string?)root.Element("testsuite")!.Element("testcase")!.Attribute("name"));
    }

    [TestMethod]
    public void MergeRetryAttempts_UsesStableIdentityWhenDuplicateSuffixDisappears()
    {
        XDocument firstAttempt = BuildReport(suites:
        [
            Suite(
                "Suite",
                tests: 2,
                failures: 1,
                testCases:
                [
                    RetryTestCase("Parameterized [attempt 1]", "case-1", "Parameterized"),
                    RetryTestCase(
                        "Parameterized [attempt 2]",
                        "case-2",
                        "Parameterized",
                        new XElement("failure")),
                ]),
        ]);
        XDocument secondAttempt = BuildReport(suites:
        [
            Suite(
                "Suite",
                tests: 1,
                testCases: [RetryTestCase("Parameterized", "case-2")]),
        ]);

        XElement suite = JUnitReportMerger.Merge(
            [firstAttempt, secondAttempt],
            "run",
            JUnitMergeMode.CollapseRetryAttempts).Root!.Element("testsuite")!;

        Assert.AreEqual("2", suite.Attribute("tests")!.Value);
        Assert.AreEqual("0", suite.Attribute("failures")!.Value);
        Assert.AreSequenceEqual(
            ["Parameterized [attempt 1]", "Parameterized"],
            suite.Elements("testcase").Select(testCase => testCase.Attribute("name")!.Value));
    }

    [TestMethod]
    public void MergeRetryAttempts_UsesFinalAttemptSuiteProperties()
    {
        XDocument firstAttempt = BuildReport(suites:
        [
            SuiteWithExitCode(
                "Suite",
                exitCode: 2,
                tests: 2,
                failures: 1,
                testCases:
                [
                    TestCase("AlwaysPasses"),
                    TestCase("Flaky", outcomeElement: new XElement("failure")),
                ]),
        ]);
        XDocument secondAttempt = BuildReport(suites:
        [
            SuiteWithExitCode(
                "Suite",
                exitCode: 0,
                testCases: [TestCase("Flaky")]),
        ]);

        XElement suite = JUnitReportMerger.Merge(
            [firstAttempt, secondAttempt],
            "run",
            JUnitMergeMode.CollapseRetryAttempts).Root!.Element("testsuite")!;

        Assert.AreEqual("0", suite.Element("properties")!
            .Elements("property")
            .Single(property => property.Attribute("name")!.Value == "exit-code")
            .Attribute("value")!
            .Value);
        Assert.AreEqual("0", suite.Attribute("failures")!.Value);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Merge_WhenAnyInputIsIncomplete_PropagatesRecoveryProperties(bool collapseRetryAttempts)
    {
        XElement incompleteSuite = SuiteWithExitCode("Suite", exitCode: 137);
        incompleteSuite.Element("properties")!.Add(
            new XElement("property", new XAttribute("name", "run-status"), new XAttribute("value", "aborted")),
            new XElement("property", new XAttribute("name", "incomplete"), new XAttribute("value", "true")));

        XElement suite = JUnitReportMerger.Merge(
            [BuildReport(suites: [incompleteSuite]), BuildReport(suites: [SuiteWithExitCode("Suite", exitCode: 0)])],
            "run",
            collapseRetryAttempts ? JUnitMergeMode.CollapseRetryAttempts : JUnitMergeMode.Concatenate)
            .Root!
            .Elements("testsuite")
            .Last();

        Assert.AreEqual("0", ReadSuiteProperty(suite, "exit-code"));
        Assert.AreEqual("aborted", ReadSuiteProperty(suite, "run-status"));
        Assert.AreEqual("true", ReadSuiteProperty(suite, "incomplete"));
    }

    [TestMethod]
    public void MergeRetryAttempts_PreservesSameIdentityOccurrencesWithinAnAttempt()
    {
        XDocument firstAttempt = BuildReport(suites:
        [
            Suite(
                "Suite",
                tests: 2,
                failures: 1,
                testCases:
                [
                    RetryTestCase("Repeated [attempt 1]", "same-path", "Repeated"),
                    RetryTestCase("Repeated [attempt 2]", "same-path", "Repeated", new XElement("failure")),
                ]),
        ]);
        XDocument secondAttempt = BuildReport(suites:
        [
            Suite(
                "Suite",
                tests: 2,
                testCases:
                [
                    RetryTestCase("Repeated [attempt 1]", "same-path", "Repeated"),
                    RetryTestCase("Repeated [attempt 2]", "same-path", "Repeated"),
                ]),
        ]);

        XElement suite = JUnitReportMerger.Merge(
            [firstAttempt, secondAttempt],
            "run",
            JUnitMergeMode.CollapseRetryAttempts).Root!.Element("testsuite")!;

        Assert.AreEqual("2", suite.Attribute("tests")!.Value);
        Assert.AreEqual("0", suite.Attribute("failures")!.Value);
        Assert.HasCount(2, suite.Elements("testcase"));
    }

    [TestMethod]
    public async Task MergeToFileAsync_WritesMergedFileToDisk()
    {
        string tempDirectory = Path.Combine(Path.GetTempPath(), $"junit-merge-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string first = Path.Combine(tempDirectory, "a.xml");
            string second = Path.Combine(tempDirectory, "b.xml");
            string output = Path.Combine(tempDirectory, "nested", "merged.xml");
            BuildReport(tests: 2).Save(first);
            BuildReport(tests: 3).Save(second);

            await JUnitReportMerger.MergeToFileAsync([first, second], output, "run", CancellationToken.None);

            Assert.IsTrue(File.Exists(output));
            var merged = XDocument.Load(output);
            Assert.AreEqual("5", merged.Root!.Attribute("tests")!.Value);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [TestMethod]
    public async Task MergeToFileAsync_WhenOutputAliasesAnInput_ThrowsArgumentException()
    {
        string tempDirectory = Path.Combine(Path.GetTempPath(), $"junit-merge-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string input = Path.Combine(tempDirectory, "a.xml");
            BuildReport(tests: 2).Save(input);

            // Overwriting an input would destroy a read-only source; it must be rejected.
            await Assert.ThrowsExactlyAsync<ArgumentException>(
                () => JUnitReportMerger.MergeToFileAsync([input], input, "run", CancellationToken.None));

            Assert.IsTrue(File.Exists(input));
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

#if NETCOREAPP
    [TestMethod]
    public async Task MergeToFileAsync_WhenOutputAliasesInputViaSymlinkedParent_ThrowsAndPreservesInput()
    {
        string tempDirectory = Path.Combine(Path.GetTempPath(), $"junit-merge-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string realDir = Path.Combine(tempDirectory, "real");
            Directory.CreateDirectory(realDir);
            string input = Path.Combine(realDir, "a.xml");
            BuildReport(tests: 2).Save(input);

            string linkDir = Path.Combine(tempDirectory, "link");
            if (!TryCreateDirectorySymlink(linkDir, realDir))
            {
                return;
            }

            // Output goes through the symlinked parent, so it is the SAME physical file as the input.
            string aliasedOutput = Path.Combine(linkDir, "a.xml");
            await Assert.ThrowsExactlyAsync<ArgumentException>(
                () => JUnitReportMerger.MergeToFileAsync([input], aliasedOutput, "run", CancellationToken.None));

            Assert.IsTrue(File.Exists(input));
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static bool TryCreateDirectorySymlink(string linkPath, string targetPath)
    {
        try
        {
            Directory.CreateSymbolicLink(linkPath, targetPath);
            return Directory.Exists(linkPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }
#endif

    private static XElement Suite(
        string name,
        long tests = 1,
        long failures = 0,
        long errors = 0,
        long skipped = 0,
        double time = 0,
        DateTimeOffset? timestamp = null,
        IEnumerable<XElement>? testCases = null)
        => new(
            "testsuite",
            new XAttribute("name", name),
            new XAttribute("tests", tests),
            new XAttribute("failures", failures),
            new XAttribute("errors", errors),
            new XAttribute("skipped", skipped),
            new XAttribute("time", time.ToString("0.000", CultureInfo.InvariantCulture)),
            new XAttribute("timestamp", (timestamp ?? new DateTimeOffset(2020, 1, 1, 10, 0, 0, TimeSpan.Zero)).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture)),
            testCases ?? [TestCase($"{name}.Test1")]);

    private static XElement TestCase(string name, double time = 0, XElement? outcomeElement = null)
        => new(
            "testcase",
            new XAttribute("name", name),
            new XAttribute("classname", "Suite"),
            new XAttribute("time", time.ToString("0.000", CultureInfo.InvariantCulture)),
            outcomeElement);

    private static XElement SuiteWithExitCode(
        string name,
        int exitCode,
        long tests = 1,
        long failures = 0,
        IEnumerable<XElement>? testCases = null)
    {
        XElement suite = Suite(name, tests, failures, testCases: testCases);
        suite.AddFirst(
            new XElement(
                "properties",
                new XElement(
                    "property",
                    new XAttribute("name", "exit-code"),
                    new XAttribute("value", exitCode))));
        return suite;
    }

    private static XElement RetryTestCase(
        string name,
        string testPath,
        string? originalName = null,
        XElement? outcomeElement = null)
        => new(
            "testcase",
            new XAttribute("name", name),
            new XAttribute("classname", "Suite"),
            new XAttribute("time", "0.000"),
            new XElement(
                "properties",
                new XElement("property", new XAttribute("name", "uid"), new XAttribute("value", "shared-uid")),
                new XElement("property", new XAttribute("name", "testpath"), new XAttribute("value", testPath)),
                originalName is null
                    ? null
                    : new XElement("property", new XAttribute("name", "original-name"), new XAttribute("value", originalName))),
            outcomeElement);

    private static string? ReadSuiteProperty(XElement suite, string name)
        => suite.Element("properties")?
            .Elements("property")
            .SingleOrDefault(property => property.Attribute("name")?.Value == name)?
            .Attribute("value")?
            .Value;

    private static XDocument BuildReport(
        long tests = 1,
        long failures = 0,
        long errors = 0,
        long skipped = 0,
        double time = 0,
        DateTimeOffset? timestamp = null,
        IEnumerable<XElement>? suites = null)
    {
        // The merged aggregates are derived from the per-suite counters, so the default suite carries
        // the report's counters/timestamp (the root aggregates are illustrative only).
        var root = new XElement(
            "testsuites",
            new XAttribute("name", "assembly"),
            new XAttribute("tests", tests),
            new XAttribute("failures", failures),
            new XAttribute("errors", errors),
            new XAttribute("skipped", skipped),
            new XAttribute("time", time.ToString("0.000", CultureInfo.InvariantCulture)),
            new XAttribute("timestamp", (timestamp ?? new DateTimeOffset(2020, 1, 1, 10, 0, 0, TimeSpan.Zero)).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture)),
            suites ?? [Suite("DefaultSuite", tests, failures, errors, skipped, time, timestamp)]);

        return new XDocument(root);
    }
}
