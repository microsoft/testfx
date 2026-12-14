// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Testing.Extensions.CtrfReport;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Services;

using Moq;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public class CtrfReportEngineTests
{
    private static readonly Type CaptureHelperType = typeof(CtrfReportEngine).Assembly
        .GetType("Microsoft.Testing.Extensions.TestResultCaptureHelper", throwOnError: true)!;

    // Bound to the production constant (resolved via reflection from the CtrfReport assembly, since the
    // linked TestResultCaptureHelper type is ambiguous across extension assemblies) so the test stays
    // aligned with the shared truncation behavior.
    private static readonly int MaxStandardStreamLength =
        (int)CaptureHelperType.GetField(nameof(MaxStandardStreamLength), BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;

    private static readonly int MaxIdentityFieldLength =
        (int)CaptureHelperType.GetField(nameof(MaxIdentityFieldLength), BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;

    private static readonly int MaxMessageLength =
        (int)CaptureHelperType.GetField(nameof(MaxMessageLength), BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;

    private readonly Mock<IEnvironment> _environmentMock = new();
    private readonly Mock<ICommandLineOptions> _commandLineOptionsMock = new();
    private readonly Mock<IConfiguration> _configurationMock = new();
    private readonly Mock<IClock> _clockMock = new();
    private readonly Mock<ITestFramework> _testFrameworkMock = new();
    private readonly Mock<ITestApplicationModuleInfo> _testApplicationModuleInfoMock = new();
    private readonly Mock<IFileSystem> _fileSystem = new();

    [TestMethod]
    public async Task GenerateReportAsync_WritesValidCtrfJson_WithRequiredTopLevelFields()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            Captured("p1", "Passing test", "passed"),
            Captured("f1", "Failing test", "failed", errorMessage: "expected 1, got 2"),
            Captured("s1", "Skipped test", "skipped", errorMessage: "not relevant"),
        ];

        (string fileName, string? warning) = await engine.GenerateReportAsync(tests);

        Assert.IsNotNull(fileName);
        Assert.IsNull(warning);

        // Parse the produced JSON to validate the CTRF document structure (this is the
        // schema contract for the consumers at https://github.com/ctrf-io/ctrf).
        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement root = document.RootElement;

        Assert.AreEqual("CTRF", root.GetProperty("reportFormat").GetString());
        Assert.AreEqual("0.3.0", root.GetProperty("specVersion").GetString());
        Assert.IsGreaterThan(0, root.GetProperty("reportId").GetString()!.Length);
        Assert.IsGreaterThan(0, root.GetProperty("timestamp").GetString()!.Length);
        Assert.IsTrue(root.GetProperty("generatedBy").GetString()!.StartsWith("Microsoft.Testing.Extensions.CtrfReport", StringComparison.Ordinal));
        Assert.AreEqual("execution", root.GetProperty("extra").GetProperty("microsoft.testingplatform").GetProperty("documentRole").GetString());

        JsonElement results = root.GetProperty("results");

        JsonElement tool = results.GetProperty("tool");
        Assert.IsNotNull(tool.GetProperty("name").GetString());
        Assert.IsNotNull(tool.GetProperty("version").GetString());

        JsonElement summary = results.GetProperty("summary");
        Assert.AreEqual(3, summary.GetProperty("tests").GetInt32());
        Assert.AreEqual(1, summary.GetProperty("passed").GetInt32());
        Assert.AreEqual(1, summary.GetProperty("failed").GetInt32());
        Assert.AreEqual(1, summary.GetProperty("skipped").GetInt32());

        JsonElement testArray = results.GetProperty("tests");
        Assert.AreEqual(3, testArray.GetArrayLength());
        Assert.AreSequenceEqual(
            ["p1", "f1", "s1"],
            testArray.EnumerateArray().Select(test => test.GetProperty("testId").GetString()!).ToArray());
        Assert.IsTrue(testArray.EnumerateArray().All(test => Guid.TryParse(test.GetProperty("executionId").GetString(), out _)));
        Assert.HasCount(3, testArray.EnumerateArray().Select(test => test.GetProperty("executionId").GetString()).Distinct());
    }

    [TestMethod]
    public async Task GenerateReportAsync_WhenRecoveredAfterCrash_MarksEnvironmentIncomplete()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream, isIncomplete: true);

        await engine.GenerateReportAsync([Captured("p1", "Recovered test", "passed")]);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement results = document.RootElement.GetProperty("results");
        JsonElement extra = results.GetProperty("environment").GetProperty("extra");
        Assert.IsTrue(extra.GetProperty("incomplete").GetBoolean());
        Assert.AreEqual("aborted", extra.GetProperty("runStatus").GetString());
        JsonElement test = Assert.ContainsSingle(results.GetProperty("tests").EnumerateArray());
        Assert.AreEqual("Recovered test", test.GetProperty("name").GetString());
    }

    [TestMethod]
    [DataRow("passed", typeof(PassedTestNodeStateProperty))]
    [DataRow("skipped", typeof(SkippedTestNodeStateProperty))]
    [DataRow("failed", typeof(FailedTestNodeStateProperty))]
    public void TestResultCapture_ClassifiesTerminalOutcomes_ToCtrfStatus(string expectedStatus, Type stateType)
    {
        TestNodeStateProperty state = stateType switch
        {
            Type t when t == typeof(PassedTestNodeStateProperty) => PassedTestNodeStateProperty.CachedInstance,
            Type t when t == typeof(SkippedTestNodeStateProperty) => SkippedTestNodeStateProperty.CachedInstance,
            Type t when t == typeof(FailedTestNodeStateProperty) => new FailedTestNodeStateProperty("x"),
            _ => throw new InvalidOperationException(),
        };

        TestNode node = new() { Uid = "id", DisplayName = "T", Properties = new(state) };

        CapturedTestResult result = TestResultCapture.TryCapture(node)!;

        Assert.AreEqual(expectedStatus, result.Status);
        Assert.IsNull(result.RawStatus, "Pure CTRF outcomes should not carry rawStatus.");
    }

    [TestMethod]
    [DataRow("left", "right", DisplayName = "ExplicitComparison_BothSides")]
    [DataRow("left", null, DisplayName = "ExplicitComparison_ExpectedOnly")]
    [DataRow(null, "right", DisplayName = "ExplicitComparison_ActualOnly")]
    [DataRow("", "right", DisplayName = "ExplicitComparison_EmptyExpected")]
    [DataRow("left", "", DisplayName = "ExplicitComparison_EmptyActual")]
    [DataRow("", "", DisplayName = "ExplicitComparison_BothEmpty")]
    public async Task TestResultCapture_ExplicitComparison_RoundTripsOnlyKnownSides(string? expected, string? actual)
    {
        TestNode node = new()
        {
            Uid = "comparison",
            DisplayName = "Comparison failure",
            Properties = new(
                new FailedTestNodeStateProperty("Overall failure explanation"),
                new AssertionFailureProperty(expected, actual)),
        };
        using var stream = new MemoryFileStream();

        await CreateEngine(stream).GenerateReportAsync([TestResultCapture.TryCapture(node)!]);

        using var document = JsonDocument.Parse(stream.GetUtf8Content());
        JsonElement test = Assert.ContainsSingle(document.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray());
        Assert.AreEqual("comparison", test.GetProperty("testId").GetString());
        Assert.AreEqual("Comparison failure", test.GetProperty("name").GetString());
        Assert.AreEqual("failed", test.GetProperty("status").GetString());
        Assert.AreEqual("Overall failure explanation", test.GetProperty("message").GetString());
        Assert.IsFalse(test.TryGetProperty("trace", out _));
        AssertComparison(test, expected, actual);
    }

    [TestMethod]
    [DataRow("explicit expected", "explicit actual", DisplayName = "ComparisonPrecedence_BothSides")]
    [DataRow(null, "", DisplayName = "ComparisonPrecedence_MissingExpectedEmptyActual")]
    [DataRow("", null, DisplayName = "ComparisonPrecedence_EmptyExpectedMissingActual")]
    public async Task TestResultCapture_ExplicitComparison_TakesPrecedenceOverLegacyData(string? expected, string? actual)
    {
        var exception = new InvalidOperationException("Outer diagnostic", new ArgumentException("Inner diagnostic"));
        exception.Data["assert.expected"] = "legacy expected";
        exception.Data["assert.actual"] = "legacy actual";
        TestNode node = new()
        {
            Uid = "precedence",
            DisplayName = "Explicit comparison",
            Properties = new(
                new FailedTestNodeStateProperty(exception, "Overall diagnostics"),
                new AssertionFailureProperty(expected, actual)),
        };
        using var stream = new MemoryFileStream();

        await CreateEngine(stream).GenerateReportAsync([TestResultCapture.TryCapture(node)!]);

        using var document = JsonDocument.Parse(stream.GetUtf8Content());
        JsonElement test = Assert.ContainsSingle(document.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray());
        Assert.AreEqual("Overall diagnostics", test.GetProperty("message").GetString());
        Assert.AreEqual(exception.ToString(), test.GetProperty("trace").GetString());
        AssertComparison(test, expected, actual);
    }

    [TestMethod]
    [DataRow("legacy expected", "legacy actual", "legacy expected", "legacy actual", DisplayName = "LegacyComparison_StringPair")]
    [DataRow(null, null, null, null, DisplayName = "LegacyComparison_NoDataDoesNotParseMessage")]
    [DataRow("", 12, "", null, DisplayName = "LegacyComparison_EmptyExpectedNonStringActual")]
    [DataRow(12, "", null, "", DisplayName = "LegacyComparison_NonStringExpectedEmptyActual")]
    [DataRow(1, 2, null, null, DisplayName = "LegacyComparison_NonStringPair")]
    public async Task TestResultCapture_LegacyComparison_UsesOnlyStringValues(
        object? expectedData, object? actualData, string? expected, string? actual)
    {
        var exception = new InvalidOperationException("Expected 1 but got 2");
        if (expectedData is not null)
        {
            exception.Data["assert.expected"] = expectedData;
        }

        if (actualData is not null)
        {
            exception.Data["assert.actual"] = actualData;
        }

        TestNode node = new()
        {
            Uid = "legacy",
            DisplayName = "Legacy comparison",
            Properties = new(new FailedTestNodeStateProperty(exception)),
        };
        using var stream = new MemoryFileStream();

        await CreateEngine(stream).GenerateReportAsync([TestResultCapture.TryCapture(node)!]);

        using var document = JsonDocument.Parse(stream.GetUtf8Content());
        JsonElement test = Assert.ContainsSingle(document.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray());
        Assert.AreEqual("Expected 1 but got 2", test.GetProperty("message").GetString());
        AssertComparison(test, expected, actual);
    }

    [TestMethod]
    [DataRow("passed")]
    [DataRow("skipped")]
    [DataRow("errored")]
    [DataRow("timedOut")]
    public async Task TestResultCapture_NonFailedStates_OmitComparisonMetadata(string stateName)
    {
        var exception = new InvalidOperationException("Not a comparison failure");
        exception.Data["assert.expected"] = "legacy expected";
        exception.Data["assert.actual"] = "legacy actual";
        TestNodeStateProperty state = stateName switch
        {
            "passed" => PassedTestNodeStateProperty.CachedInstance,
            "skipped" => SkippedTestNodeStateProperty.CachedInstance,
            "errored" => new ErrorTestNodeStateProperty(exception),
            "timedOut" => new TimeoutTestNodeStateProperty(exception),
            _ => throw new InvalidOperationException(),
        };
        TestNode node = new()
        {
            Uid = "non-comparison",
            DisplayName = stateName,
            Properties = new(state, new AssertionFailureProperty("explicit expected", "explicit actual")),
        };
        using var stream = new MemoryFileStream();

        await CreateEngine(stream).GenerateReportAsync([TestResultCapture.TryCapture(node)!]);

        using var document = JsonDocument.Parse(stream.GetUtf8Content());
        JsonElement test = Assert.ContainsSingle(document.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray());
        Assert.AreEqual(stateName is "errored" or "timedOut" ? "failed" : stateName, test.GetProperty("status").GetString());
        AssertComparison(test, null, null);
    }

    [TestMethod]
    public async Task TestResultCapture_ComparisonText_PreservesEscapedMultilineValues()
    {
        const string expected = """
            first "quoted" line
            C:\expected\path <tag> café
            last line
            """;
        const string actual = """
            actual "quoted" line
            C:\actual\path </tag> 🙂
            different last line
            """;
        TestNode node = new()
        {
            Uid = "escaped",
            DisplayName = "Escaped comparison",
            Properties = new(
                new FailedTestNodeStateProperty("Multiline comparison"),
                new AssertionFailureProperty(expected + "\t\0", actual + "\t\0")),
        };
        using var stream = new MemoryFileStream();

        await CreateEngine(stream).GenerateReportAsync([TestResultCapture.TryCapture(node)!]);

        using var document = JsonDocument.Parse(stream.GetUtf8Content());
        JsonElement test = Assert.ContainsSingle(document.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray());
        AssertComparison(test, expected + "\t\0", actual + "\t\0");
    }

    [TestMethod]
    [DataRow(-1, false, false, DisplayName = "ComparisonLimit_Explicit_ExpectedBelowActualAbove")]
    [DataRow(0, false, false, DisplayName = "ComparisonLimit_Explicit_At")]
    [DataRow(1, false, false, DisplayName = "ComparisonLimit_Explicit_ExpectedAboveActualBelow")]
    [DataRow(1, true, false, DisplayName = "ComparisonLimit_Explicit_SurrogateBoundary")]
    [DataRow(-1, false, true, DisplayName = "ComparisonLimit_Legacy_ExpectedBelowActualAbove")]
    [DataRow(0, false, true, DisplayName = "ComparisonLimit_Legacy_At")]
    [DataRow(1, false, true, DisplayName = "ComparisonLimit_Legacy_ExpectedAboveActualBelow")]
    [DataRow(1, true, true, DisplayName = "ComparisonLimit_Legacy_SurrogateBoundary")]
    public async Task TestResultCapture_ComparisonLimits_PreserveBoundaryAndSurrogates(int boundaryOffset, bool crossesSurrogatePair, bool useLegacy)
    {
        int expectedPrefixLength = crossesSurrogatePair ? MaxMessageLength - 1 : MaxMessageLength + boundaryOffset;
        int actualPrefixLength = crossesSurrogatePair ? MaxMessageLength - 1 : MaxMessageLength - boundaryOffset;
        string expected = new string('e', expectedPrefixLength) + (crossesSurrogatePair ? "\U0001F642e" : string.Empty);
        string actual = new string('a', actualPrefixLength) + (crossesSurrogatePair ? "\U0001F642a" : string.Empty);
        var exception = new InvalidOperationException("Bounded comparison");
        exception.Data["assert.expected"] = expected;
        exception.Data["assert.actual"] = actual;
        var properties = new PropertyBag(new FailedTestNodeStateProperty(exception));
        if (!useLegacy)
        {
            properties.Add(new AssertionFailureProperty(expected, actual));
        }

        TestNode node = new() { Uid = "bounded", DisplayName = "Bounded comparison", Properties = properties };
        using var stream = new MemoryFileStream();

        await CreateEngine(stream).GenerateReportAsync([TestResultCapture.TryCapture(node)!]);

        using var document = JsonDocument.Parse(stream.GetUtf8Content());
        JsonElement test = Assert.ContainsSingle(document.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray());
        int expectedRetainedLength = crossesSurrogatePair ? MaxMessageLength - 1 : Math.Min(expectedPrefixLength, MaxMessageLength);
        int actualRetainedLength = crossesSurrogatePair ? MaxMessageLength - 1 : Math.Min(actualPrefixLength, MaxMessageLength);
        string expectedSuffix = expected.Length > MaxMessageLength
            ? $"\n…[truncated, original length: {expected.Length.ToString(CultureInfo.InvariantCulture)}]"
            : string.Empty;
        string actualSuffix = actual.Length > MaxMessageLength
            ? $"\n…[truncated, original length: {actual.Length.ToString(CultureInfo.InvariantCulture)}]"
            : string.Empty;
        AssertComparison(test, new string('e', expectedRetainedLength) + expectedSuffix, new string('a', actualRetainedLength) + actualSuffix);
    }

    [TestMethod]
    [DataRow(false, DisplayName = "ComparisonRetries_FinalFailure")]
    [DataRow(true, DisplayName = "ComparisonRetries_FinalPass")]
    public async Task TestResultCapture_InProcessRetries_KeepComparisonsWithOwningAttempt(bool finalPass)
    {
        CapturedTestResult[] attempts =
        [
            CaptureAttempt(1, true, new FailedTestNodeStateProperty("first diagnostic"), "first expected", "first actual"),
            CaptureAttempt(2, true, new FailedTestNodeStateProperty("second diagnostic"), null, string.Empty),
            CaptureAttempt(
                3, false,
                finalPass ? PassedTestNodeStateProperty.CachedInstance : new FailedTestNodeStateProperty("final diagnostic"),
                "final expected", "final actual"),
        ];
        using var stream = new MemoryFileStream();

        await CreateEngine(stream).GenerateReportAsync(attempts);

        using var document = JsonDocument.Parse(stream.GetUtf8Content());
        JsonElement results = document.RootElement.GetProperty("results");
        Assert.AreEqual(1, results.GetProperty("summary").GetProperty("tests").GetInt32());
        Assert.AreEqual(finalPass ? 1 : 0, results.GetProperty("summary").GetProperty("passed").GetInt32());
        Assert.AreEqual(finalPass ? 0 : 1, results.GetProperty("summary").GetProperty("failed").GetInt32());
        JsonElement final = Assert.ContainsSingle(results.GetProperty("tests").EnumerateArray());
        Assert.AreEqual("retry", final.GetProperty("testId").GetString());
        Assert.AreEqual(finalPass ? "passed" : "failed", final.GetProperty("status").GetString());
        Assert.AreEqual(2, final.GetProperty("retries").GetInt32());
        AssertComparison(final, finalPass ? null : "final expected", finalPass ? null : "final actual");
        JsonElement[] previous = [.. final.GetProperty("retryAttempts").EnumerateArray()];
        Assert.HasCount(2, previous);
        Assert.AreSequenceEqual([1, 2], previous.Select(attempt => attempt.GetProperty("attempt").GetInt32()).ToArray());
        Assert.AreSequenceEqual(["first diagnostic", "second diagnostic"], previous.Select(attempt => attempt.GetProperty("message").GetString()!).ToArray());
        AssertComparison(previous[0], "first expected", "first actual");
        AssertComparison(previous[1], null, string.Empty);
        if (!finalPass)
        {
            Assert.AreEqual("final diagnostic", final.GetProperty("message").GetString());
        }

        static CapturedTestResult CaptureAttempt(int number, bool isSuperseded, TestNodeStateProperty state, string? expected, string? actual)
            => TestResultCapture.TryCapture(new TestNode
            {
                Uid = "retry",
                DisplayName = "Comparison retry",
                Properties = new(state, new RetryAttemptProperty(number, isSuperseded), new AssertionFailureProperty(expected, actual)),
            })!;
    }

    private static void AssertComparison(JsonElement test, string? expected, string? expectedActual)
    {
        if (expected is null && expectedActual is null)
        {
            Assert.IsFalse(test.TryGetProperty("assertionFailures", out _));
            return;
        }

        Assert.IsTrue(test.TryGetProperty("assertionFailures", out JsonElement failures), "The failed comparison must retain assertionFailures.");
        JsonElement failure = Assert.ContainsSingle(failures.EnumerateArray());
        string[] fields = expected is null ? ["actual"] : expectedActual is null ? ["expected"] : ["expected", "actual"];
        Assert.AreSequenceEqual(fields, failure.EnumerateObject().Select(property => property.Name).ToArray());
        if (expected is not null)
        {
            Assert.AreEqual(expected, failure.GetProperty("expected").GetString());
        }

        if (expectedActual is not null)
        {
            Assert.AreEqual(expectedActual, failure.GetProperty("actual").GetString());
        }
    }

    [TestMethod]
    public void TestResultCapture_ErrorState_MapsToFailed_With_RawStatus_Errored()
    {
        TestNode node = new() { Uid = "id", DisplayName = "T", Properties = new(new ErrorTestNodeStateProperty("boom")) };

        CapturedTestResult result = TestResultCapture.TryCapture(node)!;

        Assert.AreEqual("failed", result.Status);
        Assert.AreEqual("errored", result.RawStatus);
    }

    [TestMethod]
    public void TestResultCapture_TimeoutState_MapsToFailed_With_RawStatus_TimedOut()
    {
        TestNode node = new() { Uid = "id", DisplayName = "T", Properties = new(new TimeoutTestNodeStateProperty("slow")) };

        CapturedTestResult result = TestResultCapture.TryCapture(node)!;

        Assert.AreEqual("failed", result.Status);
        Assert.AreEqual("timedOut", result.RawStatus);
    }

    [TestMethod]
    public void TestResultCapture_CapturesRetryAttemptMetadata()
    {
        var bag = new PropertyBag(
            PassedTestNodeStateProperty.CachedInstance,
            new RetryAttemptProperty(2, isSuperseded: false));
        TestNode node = new() { Uid = "id", DisplayName = "T", Properties = bag };

        CapturedTestResult result = TestResultCapture.TryCapture(node)!;

        Assert.AreEqual(2, result.RetryAttemptNumber);
        Assert.IsFalse(result.IsSupersededRetryAttempt);
    }

    [TestMethod]
    public async Task TestResultCapture_LongUidsRemainDistinctThroughRetryCollapsing()
    {
        string sharedPrefix = new('u', MaxIdentityFieldLength);
        string firstUid = sharedPrefix + "\uD800";
        string secondUid = sharedPrefix + "\uD801";
        string hashShapedUid = ComputeTestId(firstUid);
        string escapePrefixedUid = "uid:" + hashShapedUid;
        TestNode firstNode = new()
        {
            Uid = firstUid,
            DisplayName = "First",
            Properties = new(PassedTestNodeStateProperty.CachedInstance),
        };
        TestNode secondNode = new()
        {
            Uid = secondUid,
            DisplayName = "Second",
            Properties = new(PassedTestNodeStateProperty.CachedInstance),
        };
        TestNode hashShapedNode = new()
        {
            Uid = hashShapedUid,
            DisplayName = "Hash-shaped",
            Properties = new(PassedTestNodeStateProperty.CachedInstance),
        };
        TestNode escapePrefixedNode = new()
        {
            Uid = escapePrefixedUid,
            DisplayName = "Escape-prefixed",
            Properties = new(PassedTestNodeStateProperty.CachedInstance),
        };

        CapturedTestResult first = TestResultCapture.TryCapture(firstNode)!;
        CapturedTestResult second = TestResultCapture.TryCapture(secondNode)!;
        CapturedTestResult hashShaped = TestResultCapture.TryCapture(hashShapedNode)!;
        CapturedTestResult escapePrefixed = TestResultCapture.TryCapture(escapePrefixedNode)!;

        Assert.AreEqual(first.Uid, second.Uid, "The capped compatibility UIDs intentionally collide in this scenario.");
        Assert.AreNotEqual(first.TestId, second.TestId);
        Assert.StartsWith("sha256:", first.TestId);
        Assert.StartsWith("sha256:", second.TestId);
        Assert.AreEqual(ComputeTestId(firstUid), first.TestId);
        Assert.AreEqual(first.TestId, TestResultCapture.TryCapture(firstNode)!.TestId, "The derived testId must be deterministic.");
        Assert.AreEqual("uid:" + hashShapedUid, hashShaped.TestId);
        Assert.AreEqual("uid:" + escapePrefixedUid, escapePrefixed.TestId);

        using var memoryStream = new MemoryFileStream();
        await CreateEngine(memoryStream).GenerateReportAsync([first, second, hashShaped, escapePrefixed]);

        string report = memoryStream.GetUtf8Content();
        using var document = JsonDocument.Parse(report);
        JsonElement[] tests = [.. document.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray()];
        Assert.HasCount(4, tests.Select(test => test.GetProperty("testId").GetString()).Distinct());
        Assert.AreEqual(
            tests[0].GetProperty("extra").GetProperty("uid").GetString(),
            tests[1].GetProperty("extra").GetProperty("uid").GetString());

        using var merged = JsonDocument.Parse(CtrfReportMerger.Merge([report], CtrfMergeMode.CollapseRetryAttempts));
        Assert.AreEqual(4, merged.RootElement.GetProperty("results").GetProperty("tests").GetArrayLength());
    }

    [TestMethod]
    public async Task GenerateReportAsync_CollapsesInterleavedLongUidRetrySequences()
    {
        string sharedPrefix = new('u', MaxIdentityFieldLength);
        string firstUid = sharedPrefix + "A";
        string secondUid = sharedPrefix + "B";

        CapturedTestResult[] tests =
        [
            CaptureRetry(firstUid, "First", PassedTestNodeStateProperty.CachedInstance, attemptNumber: 1, isSuperseded: true),
            CaptureRetry(secondUid, "Second", PassedTestNodeStateProperty.CachedInstance, attemptNumber: 1, isSuperseded: true),
            CaptureRetry(secondUid, "Second", PassedTestNodeStateProperty.CachedInstance, attemptNumber: 2, isSuperseded: false),
            CaptureRetry(firstUid, "First", PassedTestNodeStateProperty.CachedInstance, attemptNumber: 2, isSuperseded: false),
        ];

        using var memoryStream = new MemoryFileStream();
        await CreateEngine(memoryStream).GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement[] reportedTests = [.. document.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray()];
        Assert.HasCount(2, reportedTests);
        Assert.AreSequenceEqual(["First", "Second"], reportedTests.Select(test => test.GetProperty("name").GetString()).ToArray());
        Assert.ContainsOnly(test => test.GetProperty("retries").GetInt32() == 1, reportedTests);
        Assert.AreNotEqual(reportedTests[0].GetProperty("testId").GetString(), reportedTests[1].GetProperty("testId").GetString());
    }

    private static CapturedTestResult CaptureRetry(
        string uid,
        string name,
        TestNodeStateProperty state,
        int attemptNumber,
        bool isSuperseded)
        => TestResultCapture.TryCapture(new TestNode
        {
            Uid = uid,
            DisplayName = name,
            Properties = new(state, new RetryAttemptProperty(attemptNumber, isSuperseded)),
        })!;

    private static string ComputeTestId(string uid)
    {
        using var sha256 = SHA256.Create();
        byte[] bytes = new byte[uid.Length * sizeof(char)];
        for (int i = 0; i < uid.Length; i++)
        {
            char value = uid[i];
            bytes[i * 2] = (byte)value;
            bytes[(i * 2) + 1] = (byte)(value >> 8);
        }

        return "sha256:" + string.Concat(
            sha256.ComputeHash(bytes)
                .Select(value => value.ToString("x2", CultureInfo.InvariantCulture)));
    }

    [TestMethod]
    public void TestResultCapture_Truncates_OverLength_StandardOutput_AtBoundary()
    {
        string huge = new('a', MaxStandardStreamLength + 7);

        var bag = new PropertyBag(PassedTestNodeStateProperty.CachedInstance);
        bag.Add(new StandardOutputProperty(huge));
        TestNode node = new() { Uid = "id", DisplayName = "T", Properties = bag };

        CapturedTestResult result = TestResultCapture.TryCapture(node)!;

        Assert.IsNotNull(result);
        Assert.IsNotNull(result.StandardOutput);
        Assert.StartsWith(new string('a', MaxStandardStreamLength), result.StandardOutput!);
        Assert.Contains("[truncated, original length:", result.StandardOutput);
        Assert.Contains((MaxStandardStreamLength + 7).ToString(CultureInfo.InvariantCulture), result.StandardOutput);
    }

    [TestMethod]
    public async Task TestResultCapture_CapturesAndSerializesFileArtifacts()
    {
        string screenshotPath = Path.Combine(Path.GetTempPath(), "screenshot.png");
        string diagnosticsPath = Path.Combine(Path.GetTempPath(), "diagnostics.unknown");
        var bag = new PropertyBag(PassedTestNodeStateProperty.CachedInstance);
        bag.Add(new FileArtifactProperty(new FileInfo(screenshotPath), "Screenshot", "Browser failure"));
        bag.Add(new FileArtifactProperty(new FileInfo(diagnosticsPath), string.Empty));
        TestNode node = new() { Uid = "id", DisplayName = "T", Properties = bag };

        CapturedTestResult result = TestResultCapture.TryCapture(node)!;

        Assert.IsNotNull(result.Attachments);
        Assert.HasCount(2, result.Attachments);
        CapturedAttachment screenshot = result.Attachments.Single(a => a.Name == "Screenshot");
        CapturedAttachment diagnostics = result.Attachments.Single(a => a.Name == "diagnostics.unknown");
        Assert.AreEqual("image/png", screenshot.ContentType);
        Assert.AreEqual(new FileInfo(screenshotPath).FullName, screenshot.Path);
        Assert.AreEqual("Browser failure", screenshot.Description);
        Assert.AreEqual("application/octet-stream", diagnostics.ContentType);

        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        await engine.GenerateReportAsync([result]);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement attachments = document.RootElement.GetProperty("results").GetProperty("tests")[0].GetProperty("attachments");
        Assert.AreEqual(2, attachments.GetArrayLength());
        JsonElement screenshotJson = attachments.EnumerateArray().Single(a => a.GetProperty("name").GetString() == "Screenshot");
        JsonElement diagnosticsJson = attachments.EnumerateArray().Single(a => a.GetProperty("name").GetString() == "diagnostics.unknown");
        Assert.AreEqual("image/png", screenshotJson.GetProperty("contentType").GetString());
        Assert.AreEqual(new FileInfo(screenshotPath).FullName, screenshotJson.GetProperty("path").GetString());
        Assert.AreEqual("Browser failure", screenshotJson.GetProperty("extra").GetProperty("description").GetString());
        Assert.AreEqual("application/octet-stream", diagnosticsJson.GetProperty("contentType").GetString());
        Assert.IsFalse(diagnosticsJson.TryGetProperty("extra", out _));
    }

    [TestMethod]
    public void TestResultCapture_InvalidAttachmentPath_IsSkippedWithoutLosingValidAttachments()
    {
        var bag = new PropertyBag(PassedTestNodeStateProperty.CachedInstance);
        bag.Add(new FileArtifactProperty(new FileInfo("valid.log"), "Valid"));
        bag.Add(new FileArtifactProperty(new FileInfo("invalid.log"), "Invalid"));
        Func<FileInfo, string> resolveFullPath = fileInfo
            => fileInfo.Name == "invalid.log"
                ? throw new IOException("Invalid path")
                : fileInfo.FullName;

        IReadOnlyList<CapturedAttachment>? attachments = CaptureAttachmentsForTest(bag, resolveFullPath);

        Assert.IsNotNull(attachments);
        Assert.HasCount(1, attachments);
        Assert.AreEqual("Valid", attachments[0].Name);
        Assert.EndsWith("valid.log", attachments[0].Path, StringComparison.OrdinalIgnoreCase);
    }

    [TestMethod]
    public void TestResultCapture_TruncatesAttachmentMetadataWithoutSplittingSurrogatePairs()
    {
        string name = new string('n', MaxIdentityFieldLength - 1) + "\U0001F642-name";
        string path = new string('p', MaxIdentityFieldLength - 1) + "\U0001F642-path.json";
        string description = new string('d', MaxMessageLength - 1) + "\U0001F642-description";
        var bag = new PropertyBag(
            PassedTestNodeStateProperty.CachedInstance,
            new FileArtifactProperty(new FileInfo("artifact.json"), name, description));

        IReadOnlyList<CapturedAttachment>? attachments = CaptureAttachmentsForTest(bag, _ => path);

        Assert.IsNotNull(attachments);
        Assert.HasCount(1, attachments);
        AssertTruncated(attachments[0].Name, MaxIdentityFieldLength - 1);
        Assert.AreEqual(path, attachments[0].Path);
        Assert.IsNotNull(attachments[0].Description);
        AssertTruncated(attachments[0].Description!, MaxMessageLength - 1);

        static void AssertTruncated(string value, int expectedPrefixLength)
        {
            Assert.AreEqual(expectedPrefixLength, value.IndexOf('\n'));
            Assert.DoesNotContain(char.IsSurrogate, value);
            Assert.DoesNotContain("\uFFFD", value);
            Assert.Contains("[truncated, original length:", value);
        }
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(0)]
    [DataRow(1)]
    public async Task TestResultCapture_PreservesAttachmentPathInFinalAndRetryReports(int lengthOffset)
    {
        string path = new string('p', MaxIdentityFieldLength + lengthOffset - ".json".Length) + ".json";
        var properties = new PropertyBag(new FileArtifactProperty(new FileInfo("artifact.json"), "Evidence"));
        IReadOnlyList<CapturedAttachment>? attachments = CaptureAttachmentsForTest(properties, _ => path);

        Assert.IsNotNull(attachments);
        Assert.AreEqual(path, Assert.ContainsSingle(attachments).Path);

        using var memoryStream = new MemoryFileStream();
        await CreateEngine(memoryStream).GenerateReportAsync(
        [
            Captured("retry", "Retrying", "failed", retryAttemptNumber: 1, isSupersededRetryAttempt: true, attachments: attachments),
            Captured("retry", "Retrying", "passed", retryAttemptNumber: 2, attachments: attachments),
        ]);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement test = Assert.ContainsSingle(document.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray());
        Assert.AreEqual("passed", test.GetProperty("status").GetString());
        Assert.AreEqual(1, test.GetProperty("retries").GetInt32());
        JsonElement finalAttachment = Assert.ContainsSingle(test.GetProperty("attachments").EnumerateArray());
        Assert.AreEqual(path, finalAttachment.GetProperty("path").GetString());
        JsonElement priorAttempt = Assert.ContainsSingle(test.GetProperty("retryAttempts").EnumerateArray());
        Assert.AreEqual("failed", priorAttempt.GetProperty("status").GetString());
        JsonElement priorAttachment = Assert.ContainsSingle(priorAttempt.GetProperty("attachments").EnumerateArray());
        Assert.AreEqual(path, priorAttachment.GetProperty("path").GetString());
    }

    [DataRow("artifact.BMP", "image/bmp")]
    [DataRow("artifact.csv", "text/csv")]
    [DataRow("artifact.gif", "image/gif")]
    [DataRow("artifact.htm", "text/html")]
    [DataRow("artifact.HTML", "text/html")]
    [DataRow("artifact.jpeg", "image/jpeg")]
    [DataRow("artifact.jpg", "image/jpeg")]
    [DataRow("artifact.json", "application/json")]
    [DataRow("artifact.log", "text/plain")]
    [DataRow("artifact.txt", "text/plain")]
    [DataRow("artifact.pdf", "application/pdf")]
    [DataRow("artifact.png", "image/png")]
    [DataRow("artifact.svg", "image/svg+xml")]
    [DataRow("artifact.tif", "image/tiff")]
    [DataRow("artifact.tiff", "image/tiff")]
    [DataRow("artifact.webp", "image/webp")]
    [DataRow("artifact.xml", "application/xml")]
    [DataRow("artifact.zip", "application/zip")]
    [DataRow("artifact.unknown", "application/octet-stream")]
    [TestMethod]
    public void TestResultCapture_MapsAttachmentExtensionToContentType(string fileName, string expectedContentType)
    {
        var bag = new PropertyBag(
            PassedTestNodeStateProperty.CachedInstance,
            new FileArtifactProperty(new FileInfo(fileName), "Artifact"));
        TestNode node = new() { Uid = "id", DisplayName = "T", Properties = bag };

        CapturedTestResult result = TestResultCapture.TryCapture(node)!;

        Assert.IsNotNull(result.Attachments);
        Assert.HasCount(1, result.Attachments);
        Assert.AreEqual(expectedContentType, result.Attachments[0].ContentType);
    }

    [TestMethod]
    public void TestResultCapture_Returns_Null_For_NonTerminalStates()
    {
        TestNode discovered = new() { Uid = "a", DisplayName = "x", Properties = new(DiscoveredTestNodeStateProperty.CachedInstance) };
        TestNode inProgress = new() { Uid = "b", DisplayName = "y", Properties = new(InProgressTestNodeStateProperty.CachedInstance) };

        Assert.IsNull(TestResultCapture.TryCapture(discovered));
        Assert.IsNull(TestResultCapture.TryCapture(inProgress));
    }

    [TestMethod]
    public async Task GenerateReportAsync_CountsAllOutcomeKindsSeparately()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            Captured("p1", "Passed", "passed"),
            Captured("f1", "Failed", "failed"),
            Captured("s1", "Skipped", "skipped"),
            CapturedRaw("e1", "Errored", "failed", "errored"),
            CapturedRaw("t1", "Timed out", "failed", "timedOut"),
            Captured("n1", "Pending", "pending"),
            Captured("n2", "Pending too", "pending"),
            Captured("o1", "Other", "other"),
            Captured("o2", "Other 2", "other"),
            Captured("o3", "Other 3", "other"),
            Captured("o4", "Other 4", "other"),
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement summary = document.RootElement.GetProperty("results").GetProperty("summary");
        Assert.AreEqual(11, summary.GetProperty("tests").GetInt32());
        Assert.AreEqual(1, summary.GetProperty("passed").GetInt32());
        Assert.AreEqual(3, summary.GetProperty("failed").GetInt32(), "errored + timedOut + failed all map to CTRF 'failed'.");
        Assert.AreEqual(1, summary.GetProperty("skipped").GetInt32());
        Assert.AreEqual(2, summary.GetProperty("pending").GetInt32());
        Assert.AreEqual(4, summary.GetProperty("other").GetInt32());
        Assert.AreEqual(0, summary.GetProperty("flaky").GetInt32());
    }

    [TestMethod]
    public async Task GenerateReportAsync_SummaryTiming_UsesStartTimeAndClock()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream, startTime: start);
        _ = _clockMock.SetupGet(_ => _.UtcNow).Returns(start.AddMilliseconds(1500));

        await engine.GenerateReportAsync([Captured("p1", "Passed", "passed")]);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement summary = document.RootElement.GetProperty("results").GetProperty("summary");
        Assert.AreEqual(start.ToUnixTimeMilliseconds(), summary.GetProperty("start").GetInt64());
        Assert.AreEqual(start.ToUnixTimeMilliseconds() + 1500, summary.GetProperty("stop").GetInt64());
        Assert.AreEqual(1500, summary.GetProperty("duration").GetInt64());
        Assert.AreEqual("2026-01-01T00:00:01.5000000+00:00", document.RootElement.GetProperty("timestamp").GetString());
    }

    [TestMethod]
    public async Task GenerateReportAsync_SummaryDuration_IsZeroWhenClockPrecedesStart()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream, startTime: start);
        _ = _clockMock.SetupGet(_ => _.UtcNow).Returns(start.AddMilliseconds(-250));

        await engine.GenerateReportAsync([Captured("p1", "Passed", "passed")]);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement summary = document.RootElement.GetProperty("results").GetProperty("summary");
        Assert.AreEqual(start.ToUnixTimeMilliseconds(), summary.GetProperty("start").GetInt64());
        Assert.AreEqual(start.ToUnixTimeMilliseconds() - 250, summary.GetProperty("stop").GetInt64());
        Assert.AreEqual(0, summary.GetProperty("duration").GetInt64());
    }

    [TestMethod]
    [DataRow(null, null, """{ "name": "unknown", "extra": { "uid": "fake-uid" } }""")]
    [DataRow("", "", """{ "name": "unknown", "extra": { "uid": "fake-uid" } }""")]
    [DataRow("Fake", null, """{ "name": "Fake", "extra": { "uid": "fake-uid" } }""")]
    [DataRow(null, "1.2.3", """{ "name": "unknown", "version": "1.2.3", "extra": { "uid": "fake-uid" } }""")]
    [DataRow("", "1.2.3", """{ "name": "unknown", "version": "1.2.3", "extra": { "uid": "fake-uid" } }""")]
    [DataRow("Fake", "", """{ "name": "Fake", "extra": { "uid": "fake-uid" } }""")]
    public async Task GenerateReportAsync_Tool_AppliesNameAndVersionFallbacksIndependently(string? displayName, string? version, string expectedToolJson)
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        _ = _testFrameworkMock.SetupGet(_ => _.DisplayName).Returns(displayName!);
        _ = _testFrameworkMock.SetupGet(_ => _.Version).Returns(version!);

        await engine.GenerateReportAsync([Captured("p1", "Passed", "passed")]);

        JsonNode? tool = JsonNode.Parse(memoryStream.GetUtf8Content())!["results"]!["tool"];
        Assert.IsTrue(
            JsonNode.DeepEquals(JsonNode.Parse(expectedToolJson), tool),
            $"Unexpected tool: {tool?.ToJsonString()}");
    }

    [TestMethod]
    [DataRow("windows-user", "posix-user", "windows-user")]
    [DataRow(null, "posix-user", "posix-user")]
    [DataRow(null, null, "")]
    public async Task GenerateReportAsync_EnvironmentUser_FallsBackFromUserNameToUser(string? userName, string? user, string expected)
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("UserName")).Returns(userName);
        _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("USER")).Returns(user);

        await engine.GenerateReportAsync([Captured("p1", "Passed", "passed")]);

        JsonNode extra = JsonNode.Parse(memoryStream.GetUtf8Content())!["results"]!["environment"]!["extra"]!;
        Assert.AreEqual(expected, (string?)extra["user"]);
        Assert.AreEqual("MachineName", (string?)extra["machine"]);
    }

    [TestMethod]
    public async Task GenerateReportAsync_PreservesDuplicateUidsAsDistinctResults()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        _ = _commandLineOptionsMock.Setup(x => x.IsOptionSet("internal-retry-pipename")).Returns(true);
        _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("TESTINGPLATFORM_TRX_TESTRUN_ID")).Returns("coordinated-retry");
        CapturedTestResult[] tests =
        [
            Captured("dup", "Row A", "failed", errorMessage: "first failure"),
            Captured("dup", "Row B", "failed", errorMessage: "second failure"),
            Captured("dup", "Row C", "passed"),
            Captured("unique", "Solo", "passed"),
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement results = document.RootElement.GetProperty("results");
        JsonElement testArray = results.GetProperty("tests");

        Assert.AreEqual(4, testArray.GetArrayLength(), "MTP permits distinct executions to share a UID.");

        JsonElement summary = results.GetProperty("summary");
        Assert.AreEqual(4, summary.GetProperty("tests").GetInt32());
        Assert.AreEqual(2, summary.GetProperty("passed").GetInt32());
        Assert.AreEqual(2, summary.GetProperty("failed").GetInt32());
        Assert.AreEqual(0, summary.GetProperty("flaky").GetInt32());
        Assert.AreSequenceEqual(
            ["Row A", "Row B", "Row C", "Solo"],
            testArray.EnumerateArray().Select(t => t.GetProperty("name").GetString()!).ToArray());
        Assert.AreSequenceEqual(
            ["dup", "dup", "dup", "unique"],
            testArray.EnumerateArray().Select(t => t.GetProperty("testId").GetString()!).ToArray());
        Assert.HasCount(
            4,
            testArray.EnumerateArray().Select(t => t.GetProperty("executionId").GetString()).Distinct());
        Assert.IsTrue(testArray.EnumerateArray().All(t => !t.TryGetProperty("retries", out _)));
        Assert.IsTrue(testArray.EnumerateArray().All(t => !t.TryGetProperty("retryAttempts", out _)));
        Assert.IsTrue(testArray.EnumerateArray().All(t => !t.TryGetProperty("flaky", out _)));
    }

    [TestMethod]
    public async Task GenerateReportAsync_RetryMerge_PreservesAmbiguousDuplicateUids()
    {
        async Task<string> GenerateAsync(CapturedTestResult[] tests)
        {
            using var memoryStream = new MemoryFileStream();
            CtrfReportEngine engine = CreateEngine(memoryStream);
            _ = _commandLineOptionsMock.Setup(x => x.IsOptionSet("internal-retry-pipename")).Returns(true);
            _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("TESTINGPLATFORM_TRX_TESTRUN_ID")).Returns("retry-workflow");
            await engine.GenerateReportAsync(tests);
            return memoryStream.GetUtf8Content();
        }

        string firstReport = await GenerateAsync(
            [Captured("same", "First", "failed"), Captured("same", "Second", "passed")]);
        string retryReport = await GenerateAsync([Captured("same", "First", "passed")]);
        using var merged = JsonDocument.Parse(CtrfReportMerger.Merge([firstReport, retryReport], CtrfMergeMode.CollapseRetryAttempts));
        JsonElement results = merged.RootElement.GetProperty("results");
        JsonElement[] tests = [.. results.GetProperty("tests").EnumerateArray()];

        Assert.HasCount(3, tests);
        Assert.AreEqual(3, results.GetProperty("summary").GetProperty("tests").GetInt32());
        Assert.AreSequenceEqual(["First", "Second", "First"], tests.Select(test => test.GetProperty("name").GetString()!).ToArray());
        Assert.AreSequenceEqual(["failed", "passed", "passed"], tests.Select(test => test.GetProperty("status").GetString()!).ToArray());
        Assert.HasCount(3, tests.Select(test => test.GetProperty("executionId").GetString()).Distinct(StringComparer.Ordinal));
        Assert.ContainsOnly(test => !test.TryGetProperty("retryAttempts", out _), tests);
    }

    [TestMethod]
    public async Task GenerateReportAsync_CollapsesExplicitRetryAttemptsAndFlagsFlaky()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedAttachment priorAttachment = new()
        {
            Name = "first.log",
            ContentType = "text/plain",
            Path = "artifacts/first.log",
            Description = "First attempt diagnostics",
        };
        CapturedTestResult[] tests =
        [
            Captured(
                "retry",
                "Retrying",
                "failed",
                errorMessage: "first failure",
                retryAttemptNumber: 1,
                isSupersededRetryAttempt: true,
                attachments: [priorAttachment]),
            Captured(
                "retry",
                "Retrying",
                "failed",
                errorMessage: "second failure",
                retryAttemptNumber: 2,
                isSupersededRetryAttempt: true),
            Captured("retry", "Retrying", "passed", retryAttemptNumber: 3),
            Captured("unique", "Solo", "passed"),
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement results = document.RootElement.GetProperty("results");
        JsonElement summary = results.GetProperty("summary");
        Assert.AreEqual(2, summary.GetProperty("tests").GetInt32());
        Assert.AreEqual(2, summary.GetProperty("passed").GetInt32());
        Assert.AreEqual(0, summary.GetProperty("failed").GetInt32());
        Assert.AreEqual(1, summary.GetProperty("flaky").GetInt32());

        JsonElement retry = results.GetProperty("tests")[0];
        Assert.AreEqual("retry", retry.GetProperty("testId").GetString());
        string executionId = retry.GetProperty("executionId").GetString()!;
        Assert.IsTrue(Guid.TryParse(executionId, out _));
        Assert.AreEqual("passed", retry.GetProperty("status").GetString());
        Assert.AreEqual(2, retry.GetProperty("retries").GetInt32());
        Assert.IsTrue(retry.GetProperty("flaky").GetBoolean());
        JsonElement[] priorAttempts = [.. retry.GetProperty("retryAttempts").EnumerateArray()];
        Assert.HasCount(2, priorAttempts);
        Assert.AreSequenceEqual(
            [1, 2],
            priorAttempts.Select(attempt => attempt.GetProperty("attempt").GetInt32()).ToArray());
        Assert.AreSequenceEqual(
            ["first failure", "second failure"],
            priorAttempts.Select(attempt => attempt.GetProperty("message").GetString()!).ToArray());
        Assert.IsTrue(retry.TryGetProperty("attemptId", out JsonElement finalAttemptId), "The final attempt must have a native CTRF identity.");
        string[] attemptIds = [finalAttemptId.GetString()!, .. priorAttempts.Select(attempt => attempt.GetProperty("attemptId").GetString()!)];
        Assert.ContainsOnly(attemptId => Guid.TryParse(attemptId, out _), attemptIds);
        Assert.HasCount(3, attemptIds.Distinct());
        Assert.DoesNotContain(executionId, attemptIds);

        JsonElement attachment = Assert.ContainsSingle(priorAttempts[0].GetProperty("attachments").EnumerateArray());
        Assert.AreEqual("first.log", attachment.GetProperty("name").GetString());
        Assert.AreEqual("text/plain", attachment.GetProperty("contentType").GetString());
        Assert.AreEqual("artifacts/first.log", attachment.GetProperty("path").GetString());
        Assert.AreEqual("First attempt diagnostics", attachment.GetProperty("extra").GetProperty("description").GetString());
    }

    [TestMethod]
    public async Task GenerateReportAsync_PreservesIncompleteExplicitRetrySequence()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            Captured("retry", "Retrying", "failed", retryAttemptNumber: 1, isSupersededRetryAttempt: true),
            Captured("retry", "Retrying", "failed", retryAttemptNumber: 2, isSupersededRetryAttempt: true),
            Captured("unique", "Solo", "passed"),
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement results = document.RootElement.GetProperty("results");
        Assert.AreEqual(3, results.GetProperty("summary").GetProperty("tests").GetInt32());
        Assert.AreEqual(3, results.GetProperty("tests").GetArrayLength());
        Assert.DoesNotContain(
            test => test.TryGetProperty("retryAttempts", out _),
            results.GetProperty("tests").EnumerateArray());
    }

    [TestMethod]
    public async Task GenerateReportAsync_CollapsesAlwaysFailingRetryWithoutFlaggingFlaky()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            Captured("retry", "Retrying", "failed", retryAttemptNumber: 1, isSupersededRetryAttempt: true),
            Captured("retry", "Retrying", "failed", retryAttemptNumber: 2),
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement results = document.RootElement.GetProperty("results");
        JsonElement summary = results.GetProperty("summary");
        Assert.AreEqual(1, summary.GetProperty("tests").GetInt32());
        Assert.AreEqual(1, summary.GetProperty("failed").GetInt32());
        Assert.AreEqual(0, summary.GetProperty("flaky").GetInt32());

        JsonElement retry = Assert.ContainsSingle(results.GetProperty("tests").EnumerateArray());
        Assert.AreEqual("failed", retry.GetProperty("status").GetString());
        Assert.AreEqual(1, retry.GetProperty("retries").GetInt32());
        Assert.IsFalse(retry.TryGetProperty("flaky", out _));
        Assert.HasCount(1, retry.GetProperty("retryAttempts").EnumerateArray());
    }

    [TestMethod]
    public async Task GenerateReportAsync_PreservesAmbiguousOverlappingRetrySequences()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            Captured("same", "A", "failed", retryAttemptNumber: 1, isSupersededRetryAttempt: true),
            Captured("same", "B", "failed", retryAttemptNumber: 1, isSupersededRetryAttempt: true),
            Captured("same", "B", "passed", retryAttemptNumber: 2),
            Captured("same", "A", "passed", retryAttemptNumber: 2),
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement results = document.RootElement.GetProperty("results");
        JsonElement testArray = results.GetProperty("tests");
        Assert.AreEqual(4, results.GetProperty("summary").GetProperty("tests").GetInt32());
        Assert.AreSequenceEqual(
            ["A", "B", "B", "A"],
            testArray.EnumerateArray().Select(test => test.GetProperty("name").GetString()!).ToArray());
        Assert.DoesNotContain(test => test.TryGetProperty("retryAttempts", out _), testArray.EnumerateArray());
    }

    [TestMethod]
    public async Task GenerateReportAsync_PerTest_ContainsRequiredFields()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            new CapturedTestResult
            {
                Uid = "id-1",
                DisplayName = "MyTest",
                Status = "passed",
                Duration = TimeSpan.FromMilliseconds(42),
                Namespace = "MyNs",
                ClassName = "MyClass",
                MethodName = "MyMethod",
            },
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement test = document.RootElement.GetProperty("results").GetProperty("tests")[0];

        Assert.AreEqual("id-1", test.GetProperty("testId").GetString());
        Assert.IsTrue(Guid.TryParse(test.GetProperty("executionId").GetString(), out _));

        // CTRF spec required fields per test: name, status, duration.
        Assert.AreEqual("MyTest", test.GetProperty("name").GetString());
        Assert.AreEqual("passed", test.GetProperty("status").GetString());
        Assert.AreEqual(42, test.GetProperty("duration").GetInt64());

        // CTRF `suite` (array of strings) when class/namespace are known.
        JsonElement suite = test.GetProperty("suite");
        Assert.AreEqual(2, suite.GetArrayLength());
        Assert.AreEqual("MyNs", suite[0].GetString());
        Assert.AreEqual("MyClass", suite[1].GetString());

        // UID must be surfaced under `extra` for cross-tool correlation.
        Assert.AreEqual("id-1", test.GetProperty("extra").GetProperty("uid").GetString());
    }

    [TestMethod]
    public async Task GenerateReportAsync_OmitsSuite_WhenNoClassOrNamespace()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests = [Captured("u", "T", "passed")];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement test = document.RootElement.GetProperty("results").GetProperty("tests")[0];
        Assert.IsFalse(test.TryGetProperty("suite", out _), "suite must be omitted when className/namespace are unknown (CTRF requires minItems:1).");
    }

    [TestMethod]
    public async Task GenerateReportAsync_RoundTripsErrorMessageAndStackTrace()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            new CapturedTestResult
            {
                Uid = "u",
                DisplayName = "T",
                Status = "failed",
                Duration = TimeSpan.Zero,
                ErrorMessage = "expected 1 got 2",
                StackTrace = "at MyAssembly.MyType.MyMethod()",
            },
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement test = document.RootElement.GetProperty("results").GetProperty("tests")[0];
        Assert.AreEqual("expected 1 got 2", test.GetProperty("message").GetString());
        Assert.AreEqual("at MyAssembly.MyType.MyMethod()", test.GetProperty("trace").GetString());
        AssertComparison(test, null, null);
    }

    [TestMethod]
    public async Task GenerateReportAsync_PromotesTraitsToLabelsAndTestCategoryToTags()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            new CapturedTestResult
            {
                Uid = "id",
                DisplayName = "T",
                Status = "passed",
                Duration = TimeSpan.Zero,
                Traits =
                [
                    // Multiple [TestCategory] attributes on the same MSTest method produce
                    // repeated trait entries with the same key. Per ctrf-io/ctrf#53 the
                    // CTRF maintainer confirmed array values for top-level `labels`
                    // (spec 9.15), so multi-valued keys serialize as JSON arrays and
                    // single-valued keys serialize as scalar strings.
                    new KeyValuePair<string, string>("TestCategory", "Fast"),
                    new KeyValuePair<string, string>("TestCategory", "Smoke"),
                    new KeyValuePair<string, string>("Owner", "alice"),
                ],
            },
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement test = document.RootElement.GetProperty("results").GetProperty("tests")[0];

        // TestCategory values are promoted to the CTRF top-level `tags` array (spec 9.14)
        // so consumers can filter/group by category without walking the labels object.
        // The values are preserved in declaration order.
        JsonElement tags = test.GetProperty("tags");
        Assert.AreEqual(JsonValueKind.Array, tags.ValueKind);
        Assert.AreEqual(2, tags.GetArrayLength());
        Assert.AreEqual("Fast", tags[0].GetString());
        Assert.AreEqual("Smoke", tags[1].GetString());

        // All traits — including TestCategory — round-trip under the CTRF top-level
        // `labels` object (spec 9.15). Single-valued keys are emitted as scalar
        // strings; multi-valued keys are emitted as arrays of strings.
        JsonElement labels = test.GetProperty("labels");
        Assert.AreEqual(JsonValueKind.Object, labels.ValueKind);

        JsonElement testCategory = labels.GetProperty("TestCategory");
        Assert.AreEqual(JsonValueKind.Array, testCategory.ValueKind);
        Assert.AreEqual(2, testCategory.GetArrayLength());
        Assert.AreEqual("Fast", testCategory[0].GetString());
        Assert.AreEqual("Smoke", testCategory[1].GetString());

        JsonElement owner = labels.GetProperty("Owner");
        Assert.AreEqual(JsonValueKind.String, owner.ValueKind);
        Assert.AreEqual("alice", owner.GetString());

        // `extra.traits` was the previous home for these values; it is no longer
        // emitted now that the spec-defined `labels` field is populated.
        Assert.IsFalse(
            test.GetProperty("extra").TryGetProperty("traits", out _),
            "Traits are now emitted under top-level labels, not extra.traits.");
    }

    [TestMethod]
    public async Task GenerateReportAsync_PromotesEmptyValuedMetadataToTagsAndPreservesLabels()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            new CapturedTestResult
            {
                Uid = "id",
                DisplayName = "T",
                Status = "passed",
                Duration = TimeSpan.Zero,
                Traits =
                [
                    new KeyValuePair<string, string>("Fast", string.Empty),
                    new KeyValuePair<string, string>("Smoke", string.Empty),
                    new KeyValuePair<string, string>("TestCategory", string.Empty),
                    new KeyValuePair<string, string>("Owner", "alice"),
                ],
            },
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement test = document.RootElement.GetProperty("results").GetProperty("tests")[0];
        Assert.AreSequenceEqual(
            ["Fast", "Smoke", "TestCategory"],
            test.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()!).ToArray());

        JsonElement labels = test.GetProperty("labels");
        Assert.AreEqual(string.Empty, labels.GetProperty("Fast").GetString());
        Assert.AreEqual(string.Empty, labels.GetProperty("Smoke").GetString());
        Assert.AreEqual(string.Empty, labels.GetProperty("TestCategory").GetString());
        Assert.AreEqual("alice", labels.GetProperty("Owner").GetString());
    }

    [TestMethod]
    public async Task GenerateReportAsync_DefaultFileName_IncludesModuleNameAndTargetFramework()
    {
        string? pathSeen = null;
        _ = _fileSystem.Setup(x => x.ExistFile(It.IsAny<string>())).Returns(false);
        _ = _fileSystem.Setup(x => x.NewFileStream(It.IsAny<string>(), FileMode.Create))
            .Returns<string, FileMode>((path, _) =>
            {
                pathSeen = path;
                return new MemoryFileStream();
            });

        _ = _configurationMock.SetupGet(_ => _[It.IsAny<string>()]).Returns("out");
        _ = _environmentMock.SetupGet(_ => _.MachineName).Returns("M");
        _ = _environmentMock.Setup(_ => _.GetEnvironmentVariable(It.IsAny<string>())).Returns("u");
        _ = _testApplicationModuleInfoMock.Setup(_ => _.GetCurrentTestApplicationFullPath()).Returns(Path.Combine("tmp", "My.Test.Module.dll"));
        _ = _testFrameworkMock.SetupGet(_ => _.Uid).Returns("uid");
        _ = _testFrameworkMock.SetupGet(_ => _.Version).Returns("0.0");
        _ = _testFrameworkMock.SetupGet(_ => _.DisplayName).Returns("F");
        _ = _clockMock.SetupGet(_ => _.UtcNow).Returns(new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero));

        var engine = new CtrfReportEngine(new(
            _fileSystem.Object,
            _testApplicationModuleInfoMock.Object,
            _environmentMock.Object,
            _commandLineOptionsMock.Object,
            _configurationMock.Object,
            _clockMock.Object,
            _testFrameworkMock.Object,
            DateTimeOffset.UtcNow,
            0,
            CancellationToken.None));

        (string finalPath, _) = await engine.GenerateReportAsync([Captured("a", "A", "passed")]);

        const string ExpectedFileNamePattern = "^u_M_My\\.Test\\.Module_net[0-9]+(\\.[0-9]+)?_2026-02-03_04_05_06\\.ctrf\\.json$";
        Assert.AreEqual(pathSeen, finalPath);
        Assert.IsTrue(Regex.IsMatch(Path.GetFileName(finalPath), ExpectedFileNamePattern));
    }

    [TestMethod]
    public async Task GenerateReportAsync_ExplicitRelativePath_IsResolvedUnderResultsDirectory()
    {
        string[]? jsonFileName = [Path.Combine("nested", "custom.json")];
        _ = _commandLineOptionsMock.Setup(_ => _.TryGetOptionArgumentList(CtrfReportGeneratorCommandLine.CtrfReportFileNameOptionName, out jsonFileName)).Returns(true);

        string? pathSeen = null;
        var directories = new List<string>();
        _ = _fileSystem.Setup(x => x.ExistFile(It.IsAny<string>())).Returns(false);
        _ = _fileSystem.Setup(x => x.CreateDirectory(It.IsAny<string>()))
            .Callback<string>(directories.Add)
            .Returns<string>(path => path);
        _ = _fileSystem.Setup(x => x.NewFileStream(It.IsAny<string>(), FileMode.Create))
            .Returns<string, FileMode>((path, _) =>
            {
                pathSeen = path;
                return new MemoryFileStream();
            });

        CtrfReportEngine engine = CreateEngine();
        _ = _configurationMock.SetupGet(_ => _[It.IsAny<string>()]).Returns("out");

        (string finalPath, _) = await engine.GenerateReportAsync([Captured("a", "A", "passed")]);

        string expectedPath = Path.Combine("out", "nested", "custom.json");
        Assert.AreEqual(expectedPath, finalPath);
        Assert.AreEqual(expectedPath, pathSeen);
        Assert.Contains(Path.Combine("out", "nested"), directories);
    }

    [TestMethod]
    public async Task GenerateReportAsync_ExplicitAbsolutePath_OverridesResultsDirectory()
    {
        string absolutePath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".json");
        string[]? jsonFileName = [absolutePath];
        _ = _commandLineOptionsMock.Setup(_ => _.TryGetOptionArgumentList(CtrfReportGeneratorCommandLine.CtrfReportFileNameOptionName, out jsonFileName)).Returns(true);

        string? pathSeen = null;
        _ = _fileSystem.Setup(x => x.ExistFile(It.IsAny<string>())).Returns(false);
        _ = _fileSystem.Setup(x => x.CreateDirectory(It.IsAny<string>())).Returns<string>(path => path);
        _ = _fileSystem.Setup(x => x.NewFileStream(It.IsAny<string>(), FileMode.Create))
            .Returns<string, FileMode>((path, _) =>
            {
                pathSeen = path;
                return new MemoryFileStream();
            });

        CtrfReportEngine engine = CreateEngine();
        _ = _configurationMock.SetupGet(_ => _[It.IsAny<string>()]).Returns("out");

        (string finalPath, _) = await engine.GenerateReportAsync([Captured("a", "A", "passed")]);

        Assert.AreEqual(absolutePath, finalPath);
        Assert.AreEqual(absolutePath, pathSeen);
    }

    [TestMethod]
    public async Task GenerateReportAsync_OverwritesAndWarns_When_DefaultFileExists()
    {
        // Default-name path uses the same overwrite-and-warn semantics as the explicit-name
        // path: a single, predictable rule. When the file already exists, the engine
        // overwrites it (FileMode.Create) and surfaces the CtrfReportFileExistsAndWillBeOverwritten
        // warning.
        string? pathSeen = null;
        _ = _fileSystem.Setup(x => x.NewFileStream(It.IsAny<string>(), FileMode.Create))
            .Returns<string, FileMode>((path, _) =>
            {
                pathSeen = path;
                return new MemoryFileStream();
            });
        _ = _fileSystem.Setup(x => x.ExistFile(It.IsAny<string>())).Returns(true);

        _ = _configurationMock.SetupGet(_ => _[It.IsAny<string>()]).Returns(string.Empty);
        _ = _environmentMock.SetupGet(_ => _.MachineName).Returns("M");
        _ = _environmentMock.Setup(_ => _.GetEnvironmentVariable(It.IsAny<string>())).Returns("u");
        _ = _testApplicationModuleInfoMock.Setup(_ => _.GetCurrentTestApplicationFullPath()).Returns("app");
        _ = _testFrameworkMock.SetupGet(_ => _.Uid).Returns("uid");
        _ = _testFrameworkMock.SetupGet(_ => _.Version).Returns("0.0");
        _ = _testFrameworkMock.SetupGet(_ => _.DisplayName).Returns("F");
        _ = _clockMock.SetupGet(_ => _.UtcNow).Returns(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var engine = new CtrfReportEngine(new(
            _fileSystem.Object,
            _testApplicationModuleInfoMock.Object,
            _environmentMock.Object,
            _commandLineOptionsMock.Object,
            _configurationMock.Object,
            _clockMock.Object,
            _testFrameworkMock.Object,
            DateTimeOffset.UtcNow,
            0,
            CancellationToken.None));

        (string finalPath, string? warning) = await engine.GenerateReportAsync([Captured("a", "A", "passed")]);

        Assert.AreEqual(pathSeen, finalPath);
        Assert.DoesNotContain("_1.ctrf.json", finalPath);
        Assert.IsNotNull(warning);
        Assert.Contains(finalPath, warning!);
    }

    [TestMethod]
    public async Task GenerateReportAsync_PropagatesIOException_When_WriteFails()
    {
        // An IOException during the write (e.g. disk full, permission denied, path too
        // long) must propagate to the caller — there is no longer any disambiguation
        // loop that could mask such failures behind a retry budget.
        int callCount = 0;
        _ = _fileSystem.Setup(x => x.NewFileStream(It.IsAny<string>(), FileMode.Create))
            .Returns<string, FileMode>((path, _) =>
            {
                callCount++;
                throw new IOException("disk full");
            });

        _ = _fileSystem.Setup(x => x.ExistFile(It.IsAny<string>())).Returns(false);

        _ = _configurationMock.SetupGet(_ => _[It.IsAny<string>()]).Returns(string.Empty);
        _ = _environmentMock.SetupGet(_ => _.MachineName).Returns("M");
        _ = _environmentMock.Setup(_ => _.GetEnvironmentVariable(It.IsAny<string>())).Returns("u");
        _ = _testApplicationModuleInfoMock.Setup(_ => _.GetCurrentTestApplicationFullPath()).Returns("app");
        _ = _testFrameworkMock.SetupGet(_ => _.Uid).Returns("uid");
        _ = _testFrameworkMock.SetupGet(_ => _.Version).Returns("0.0");
        _ = _testFrameworkMock.SetupGet(_ => _.DisplayName).Returns("F");
        _ = _clockMock.SetupGet(_ => _.UtcNow).Returns(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var engine = new CtrfReportEngine(new(
            _fileSystem.Object,
            _testApplicationModuleInfoMock.Object,
            _environmentMock.Object,
            _commandLineOptionsMock.Object,
            _configurationMock.Object,
            _clockMock.Object,
            _testFrameworkMock.Object,
            DateTimeOffset.UtcNow,
            0,
            CancellationToken.None));

        await Assert.ThrowsExactlyAsync<IOException>(() => engine.GenerateReportAsync([Captured("a", "A", "passed")]));
        Assert.AreEqual(1, callCount);
    }

    private static CapturedTestResult Captured(
        string uid,
        string name,
        string status,
        TimeSpan? duration = null,
        string? errorMessage = null,
        int? retryAttemptNumber = null,
        bool isSupersededRetryAttempt = false,
        IReadOnlyList<CapturedAttachment>? attachments = null)
        => new()
        {
            Uid = uid,
            DisplayName = name,
            Status = status,
            Duration = duration ?? TimeSpan.Zero,
            ErrorMessage = errorMessage,
            RetryAttemptNumber = retryAttemptNumber,
            IsSupersededRetryAttempt = isSupersededRetryAttempt,
            Attachments = attachments,
        };

    private static CapturedTestResult CapturedRaw(string uid, string name, string status, string rawStatus)
        => new()
        {
            Uid = uid,
            DisplayName = name,
            Status = status,
            RawStatus = rawStatus,
            Duration = TimeSpan.Zero,
        };

    private static IReadOnlyList<CapturedAttachment>? CaptureAttachmentsForTest(
        PropertyBag properties,
        Func<FileInfo, string>? resolveFullPath = null)
    {
        MethodInfo captureAttachments = typeof(TestResultCapture).GetMethod(
            "CaptureAttachments",
            BindingFlags.NonPublic | BindingFlags.Static)!;
        resolveFullPath ??= static fileInfo => fileInfo.FullName;
        return (IReadOnlyList<CapturedAttachment>?)captureAttachments.Invoke(null, [properties, resolveFullPath]);
    }

    [TestMethod]
    public async Task GenerateReportAsync_Environment_HasSchemaCompliantShape()
    {
        // CTRF schema (additionalProperties: false on environment):
        //   * `extra` MUST be an object — emitting a string here breaks strict validators.
        //   * `osPlatform` is the short identifier (win32/linux/darwin/...); the full
        //     descriptive string belongs in `osVersion`.
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests = [Captured("u", "T", "passed")];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement env = document.RootElement.GetProperty("results").GetProperty("environment");

        // `extra` must be an object (the most common spec violation).
        JsonElement extra = env.GetProperty("extra");
        Assert.AreEqual(JsonValueKind.Object, extra.ValueKind, "environment.extra MUST be a JSON object per CTRF schema.");
        Assert.AreEqual("user", extra.GetProperty("user").GetString());
        Assert.AreEqual("MachineName", extra.GetProperty("machine").GetString());
        Assert.AreEqual(0, extra.GetProperty("exitCode").GetInt32());
        Assert.AreEqual("TestAppPath", extra.GetProperty("testApplication").GetString());

        // `osPlatform` is one of the short identifiers, not the descriptive name.
        string osPlatform = env.GetProperty("osPlatform").GetString()!;
        Assert.Contains(osPlatform, ["win32", "linux", "darwin", "freebsd", "unknown"]);

        // Descriptive OS string goes into `osVersion`.
        Assert.IsGreaterThan(0, env.GetProperty("osVersion").GetString()!.Length);
    }

    [TestMethod]
    public async Task GenerateReportAsync_TestExtra_CarriesMethodNameAndExceptionType()
    {
        // method, exceptionType, and uid all live under `extra` so the per-test object
        // surfaces framework-defined metadata next to the CTRF-defined `labels`
        // (spec 9.15) and `tags` (spec 9.14) fields. A test with no traits should
        // emit none of those optional fields.
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            new CapturedTestResult
            {
                Uid = "u-1",
                DisplayName = "T",
                Status = "failed",
                Duration = TimeSpan.Zero,
                MethodName = "MyMethod",
                ExceptionType = "System.InvalidOperationException",
            },
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement test = document.RootElement.GetProperty("results").GetProperty("tests")[0];

        JsonElement extra = test.GetProperty("extra");
        Assert.AreEqual("u-1", extra.GetProperty("uid").GetString());
        Assert.AreEqual("MyMethod", extra.GetProperty("method").GetString());
        Assert.AreEqual("System.InvalidOperationException", extra.GetProperty("exceptionType").GetString());

        // No `labels` is emitted when there are no traits at all (spec 9.15).
        Assert.IsFalse(test.TryGetProperty("labels", out _), "labels is only emitted when traits exist.");

        // No `tags` is emitted when there are no tag-producing traits, and no `traits`
        // is emitted under `extra` (we no longer write `extra.traits` — see labels above).
        Assert.IsFalse(test.TryGetProperty("tags", out _), "tags is only emitted when tag-producing traits exist.");
        Assert.IsFalse(extra.TryGetProperty("traits", out _), "extra.traits is no longer emitted; traits go to top-level labels.");
    }

    [TestMethod]
    public async Task GenerateReportAsync_ToolName_FallsBackToUnknown_WhenFrameworkDisplayNameEmpty()
    {
        // CTRF spec: results.tool.name MUST be a non-empty string.
        using var memoryStream = new MemoryFileStream();
        _ = _testFrameworkMock.SetupGet(_ => _.DisplayName).Returns(string.Empty);
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests = [Captured("u", "T", "passed")];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement tool = document.RootElement.GetProperty("results").GetProperty("tool");
        string name = tool.GetProperty("name").GetString()!;
        Assert.IsGreaterThan(0, name.Length, "CTRF requires tool.name to be a non-empty string.");
    }

    [TestMethod]
    public async Task GenerateReportAsync_EmptyResults_ProducesValidDocument()
    {
        // The summary block must still be present with zeroed counts when no tests
        // ran (the schema requires summary fields to exist, and `tests[]` should be
        // an empty array rather than absent).
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);

        await engine.GenerateReportAsync([]);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement results = document.RootElement.GetProperty("results");
        JsonElement summary = results.GetProperty("summary");
        Assert.AreEqual(0, summary.GetProperty("tests").GetInt32());
        Assert.AreEqual(0, summary.GetProperty("passed").GetInt32());
        Assert.AreEqual(0, summary.GetProperty("failed").GetInt32());
        Assert.AreEqual(0, summary.GetProperty("skipped").GetInt32());
        Assert.AreEqual(0, summary.GetProperty("pending").GetInt32());
        Assert.AreEqual(0, summary.GetProperty("other").GetInt32());
        Assert.AreEqual(0, summary.GetProperty("flaky").GetInt32());

        JsonElement testsArray = results.GetProperty("tests");
        Assert.AreEqual(JsonValueKind.Array, testsArray.ValueKind);
        Assert.AreEqual(0, testsArray.GetArrayLength());
    }

    [TestMethod]
    public async Task GenerateReportAsync_TestName_IsNeverEmpty()
    {
        // CTRF schema: tests[i].name has minLength: 1. We must surface a non-empty
        // value even if the test framework forwarded an empty DisplayName.
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            new CapturedTestResult
            {
                Uid = "uid-with-no-display-name",
                DisplayName = string.Empty,
                Status = "passed",
                Duration = TimeSpan.Zero,
            },
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement test = document.RootElement.GetProperty("results").GetProperty("tests")[0];
        string name = test.GetProperty("name").GetString()!;
        Assert.IsGreaterThan(0, name.Length, "CTRF requires tests[].name to be non-empty (minLength: 1).");
        Assert.AreEqual("uid-with-no-display-name", name, "Empty DisplayName must fall back to UID.");
    }

    [TestMethod]
    public async Task GenerateReportAsync_SpecialCharactersInName_AreSafelyEscaped()
    {
        // Test that names with HTML/JS metacharacters are escaped (no
        // UnsafeRelaxedJsonEscaping). The bytes must contain a unicode-escaped
        // form rather than the raw `<script>` payload so downstream CTRF
        // consumers embedding into HTML/JS contexts can't be XSS'd.
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            Captured("u-xss", "<script>alert('x')</script>", "passed"),
        ];

        await engine.GenerateReportAsync(tests);

        byte[] raw = System.Text.Encoding.UTF8.GetBytes(memoryStream.GetUtf8Content());
        string rawString = System.Text.Encoding.UTF8.GetString(raw);

        // The raw `<` must not appear in the encoded JSON — it must be \u003C.
        Assert.IsFalse(rawString.Contains("<script>", StringComparison.Ordinal), "JSON output must escape `<` for HTML/JS-safe consumption.");

        // The string round-trips correctly through JsonDocument so we still
        // emit a structurally valid value.
        using var document = JsonDocument.Parse(raw);
        JsonElement test = document.RootElement.GetProperty("results").GetProperty("tests")[0];
        Assert.AreEqual("<script>alert('x')</script>", test.GetProperty("name").GetString());
    }

    [TestMethod]
    public async Task GenerateReportAsync_SplitsStandardOutputAndError_OnNewlines()
    {
        // CTRF schema types stdout/stderr as an array of "lines of output";
        // we must split on LF (handling CRLF) and not include a trailing empty
        // entry for inputs that end with a newline.
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            new CapturedTestResult
            {
                Uid = "id-multiline",
                DisplayName = "MultiLine",
                Status = "passed",
                Duration = TimeSpan.Zero,
                StandardOutput = "line1\nline2\r\nline3\n",
                StandardError = "errA\nerrB",
            },
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement test = document.RootElement.GetProperty("results").GetProperty("tests")[0];

        JsonElement stdout = test.GetProperty("stdout");
        Assert.AreEqual(JsonValueKind.Array, stdout.ValueKind);
        Assert.AreEqual(3, stdout.GetArrayLength(), "Trailing newline must not produce an extra empty entry.");
        Assert.AreEqual("line1", stdout[0].GetString());
        Assert.AreEqual("line2", stdout[1].GetString(), "CR before LF must be stripped (CRLF normalization).");
        Assert.AreEqual("line3", stdout[2].GetString());

        JsonElement stderr = test.GetProperty("stderr");
        Assert.AreEqual(2, stderr.GetArrayLength());
        Assert.AreEqual("errA", stderr[0].GetString());
        Assert.AreEqual("errB", stderr[1].GetString(), "Final segment without trailing newline must still be emitted.");
    }

    [TestMethod]
    public async Task GenerateReportAsync_SingleLineOutput_EmitsOneArrayEntry()
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            new CapturedTestResult
            {
                Uid = "id-single",
                DisplayName = "SingleLine",
                Status = "passed",
                Duration = TimeSpan.Zero,
                StandardOutput = "only-line",
            },
        ];

        await engine.GenerateReportAsync(tests);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        JsonElement test = document.RootElement.GetProperty("results").GetProperty("tests")[0];

        JsonElement stdout = test.GetProperty("stdout");
        Assert.AreEqual(1, stdout.GetArrayLength());
        Assert.AreEqual("only-line", stdout[0].GetString());
    }

    [TestMethod]
    public async Task GenerateReportAsync_RunId_UsesTheSharedLogicalRunId()
    {
        // ctrf-io/ctrf#58: every process of one logical run — notably the successive attempts of
        // --retry-failed-tests — must stamp the same runId so consumers can tie those documents back
        // together. The retry orchestrator publishes that id through this environment variable.
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("TESTINGPLATFORM_LOGICAL_RUN_ID")).Returns("run-42");
        _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("TESTINGPLATFORM_DOTNETTEST_EXECUTIONID")).Returns("execution-7");

        await engine.GenerateReportAsync([Captured("p1", "Passing test", "passed")]);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        Assert.AreEqual("run-42", document.RootElement.GetProperty("runId").GetString());

        // The run and the document are different things: a correlated run must not leak into the artifact id.
        Assert.AreNotEqual("run-42", document.RootElement.GetProperty("reportId").GetString());
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    public async Task GenerateReportAsync_RunId_IsOmitted_WhenOnlyTheModuleExecutionIdIsKnown(string? logicalRunId)
    {
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("TESTINGPLATFORM_LOGICAL_RUN_ID")).Returns(logicalRunId);
        _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("TESTINGPLATFORM_DOTNETTEST_EXECUTIONID")).Returns("execution-7");

        await engine.GenerateReportAsync([Captured("p1", "Passing test", "passed")]);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        Assert.IsFalse(document.RootElement.TryGetProperty("runId", out _));
        Assert.AreNotEqual("execution-7", document.RootElement.GetProperty("reportId").GetString());
        Assert.AreEqual("execution-7", _environmentMock.Object.GetEnvironmentVariable("TESTINGPLATFORM_DOTNETTEST_EXECUTIONID"));
    }

    [TestMethod]
    public async Task GenerateReportAsync_RunId_IsGenerated_WhenNothingCorrelatedTheProcess()
    {
        // A standalone run is its own logical run, and CTRF requires runId to be a non-empty string when present.
        using var memoryStream = new MemoryFileStream();
        CtrfReportEngine engine = CreateEngine(memoryStream);
        _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("TESTINGPLATFORM_LOGICAL_RUN_ID")).Returns((string?)null);
        _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("TESTINGPLATFORM_DOTNETTEST_EXECUTIONID")).Returns((string?)null);

        await engine.GenerateReportAsync([Captured("p1", "Passing test", "passed")]);

        using var document = JsonDocument.Parse(memoryStream.GetUtf8Content());
        string runId = document.RootElement.GetProperty("runId").GetString()!;
        Assert.IsTrue(Guid.TryParse(runId, out _), $"Expected a generated id, got '{runId}'.");
        Assert.AreNotEqual(document.RootElement.GetProperty("reportId").GetString(), runId);
    }

    [TestMethod]
    [DataRow(null, true)]
    [DataRow("", true)]
    [DataRow("retry-workflow", true)]
    [DataRow("inherited-trx-run", false)]
    public async Task GenerateReportAsync_ExecutionIdentity_UsesOnlyCoordinatedRetryScope(string? retryScope, bool isRetryChild)
    {
        async Task<string> GenerateAsync(string status)
        {
            using var memoryStream = new MemoryFileStream();
            CtrfReportEngine engine = CreateEngine(memoryStream);
            _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("TESTINGPLATFORM_LOGICAL_RUN_ID")).Returns("shared-ci-run");
            _ = _commandLineOptionsMock.Setup(x => x.IsOptionSet("internal-retry-pipename")).Returns(isRetryChild);
            _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("TESTINGPLATFORM_TRX_TESTRUN_ID")).Returns(retryScope);
            await engine.GenerateReportAsync([Captured("case-1", "First", status), Captured("case-2", "Second", "passed")]);
            return memoryStream.GetUtf8Content();
        }

        string firstReport = await GenerateAsync("failed");
        string secondReport = await GenerateAsync("passed");
        using var first = JsonDocument.Parse(firstReport);
        using var second = JsonDocument.Parse(secondReport);
        JsonElement firstCase = first.RootElement.GetProperty("results").GetProperty("tests")[0];
        JsonElement secondCase = second.RootElement.GetProperty("results").GetProperty("tests")[0];
        Assert.IsTrue(firstCase.TryGetProperty("attemptId", out JsonElement firstAttempt), "CTRF 0.2.0 must expose the final attempt identity.");
        Assert.IsTrue(secondCase.TryGetProperty("attemptId", out JsonElement secondAttempt), "CTRF 0.2.0 must expose the final attempt identity.");
        string firstExecutionId = firstCase.GetProperty("executionId").GetString()!;
        string secondExecutionId = secondCase.GetProperty("executionId").GetString()!;
        string firstAttemptId = firstAttempt.GetString()!;
        string secondAttemptId = secondAttempt.GetString()!;

        Assert.IsTrue(Guid.TryParse(firstExecutionId, out _));
        Assert.IsTrue(Guid.TryParse(firstAttemptId, out _));
        Assert.IsTrue(Guid.TryParse(secondAttemptId, out _));
        Assert.AreNotEqual(firstAttemptId, secondAttemptId);
        Assert.AreNotEqual(firstExecutionId, firstAttemptId);
        Assert.IsFalse(firstCase.GetProperty("extra").TryGetProperty("mtpAttemptId", out _));
        Assert.AreNotEqual(first.RootElement.GetProperty("reportId").GetString(), second.RootElement.GetProperty("reportId").GetString());
        Assert.AreNotEqual(firstExecutionId, first.RootElement.GetProperty("results").GetProperty("tests")[1].GetProperty("executionId").GetString());
        if (!isRetryChild || string.IsNullOrEmpty(retryScope))
        {
            Assert.AreNotEqual(firstExecutionId, secondExecutionId, "A shared CI runId does not establish a retry relationship.");
        }
        else
        {
            Assert.AreEqual(firstExecutionId, secondExecutionId);
            using var merged = JsonDocument.Parse(CtrfReportMerger.Merge([firstReport, secondReport], CtrfMergeMode.CollapseRetryAttempts));
            JsonElement mergedCase = merged.RootElement.GetProperty("results").GetProperty("tests")[0];
            Assert.AreEqual(firstExecutionId, mergedCase.GetProperty("executionId").GetString());
            Assert.AreEqual(secondAttemptId, mergedCase.GetProperty("attemptId").GetString());
            Assert.AreEqual(firstAttemptId, mergedCase.GetProperty("retryAttempts")[0].GetProperty("attemptId").GetString());
        }
    }

    [TestMethod]
    public async Task GenerateReportAsync_ExecutionIdentity_DistinguishesRetryWorkflowsWithinOneRun()
    {
        var executionIds = new List<string>();
        foreach (string scope in new[] { "module-workflow-1", "module-workflow-2" })
        {
            using var memoryStream = new MemoryFileStream();
            CtrfReportEngine engine = CreateEngine(memoryStream);
            _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("TESTINGPLATFORM_LOGICAL_RUN_ID")).Returns("shared-ci-run");
            _ = _commandLineOptionsMock.Setup(x => x.IsOptionSet("internal-retry-pipename")).Returns(true);
            _ = _environmentMock.Setup(x => x.GetEnvironmentVariable("TESTINGPLATFORM_TRX_TESTRUN_ID")).Returns(scope);
            await engine.GenerateReportAsync([Captured("case-1", "Same case UID", "passed")]);
            using var report = JsonDocument.Parse(memoryStream.GetUtf8Content());
            executionIds.Add(report.RootElement.GetProperty("results").GetProperty("tests")[0].GetProperty("executionId").GetString()!);
        }

        Assert.HasCount(2, executionIds.Distinct(StringComparer.Ordinal));
    }

    private CtrfReportEngine CreateEngine(MemoryFileStream stream, bool isIncomplete = false, DateTimeOffset? startTime = null)
    {
        _ = _fileSystem.Setup(x => x.ExistFile(It.IsAny<string>())).Returns(false);
        _ = _fileSystem.Setup(x => x.NewFileStream(It.IsAny<string>(), It.IsAny<FileMode>())).Returns(stream);

        return CreateEngine(isIncomplete, startTime);
    }

    private CtrfReportEngine CreateEngine(bool isIncomplete = false, DateTimeOffset? startTime = null)
    {
        _ = _configurationMock.SetupGet(_ => _[It.IsAny<string>()]).Returns(string.Empty);
        _ = _environmentMock.SetupGet(_ => _.MachineName).Returns("MachineName");
        _ = _environmentMock.Setup(_ => _.GetEnvironmentVariable(It.IsAny<string>())).Returns("user");
        _ = _testApplicationModuleInfoMock.Setup(_ => _.GetCurrentTestApplicationFullPath()).Returns("TestAppPath");
        _ = _testFrameworkMock.SetupGet(_ => _.Uid).Returns("fake-uid");
        _ = _testFrameworkMock.SetupGet(_ => _.Version).Returns("0.0.0");
        _ = _testFrameworkMock.SetupGet(_ => _.DisplayName).Returns("Fake");

        return new CtrfReportEngine(new(
            _fileSystem.Object,
            _testApplicationModuleInfoMock.Object,
            _environmentMock.Object,
            _commandLineOptionsMock.Object,
            _configurationMock.Object,
            _clockMock.Object,
            _testFrameworkMock.Object,
            startTime ?? DateTimeOffset.UtcNow,
            0,
            CancellationToken.None,
            IsIncomplete: isIncomplete));
    }

    internal sealed class MemoryFileStream : IFileStream
    {
        public MemoryFileStream() => Stream = new MemoryStream();

        public MemoryStream Stream { get; }

        Stream IFileStream.Stream => Stream;

        string IFileStream.Name => string.Empty;

        public string GetUtf8Content() => Encoding.UTF8.GetString(Stream.ToArray());

        void IDisposable.Dispose() => Stream.Dispose();

#if NETCOREAPP
        ValueTask IAsyncDisposable.DisposeAsync() => Stream.DisposeAsync();
#endif
    }
}
