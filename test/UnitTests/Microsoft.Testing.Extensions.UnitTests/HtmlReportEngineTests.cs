// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection;
using System.Text.Json.Nodes;

using Microsoft.Testing.Extensions.HtmlReport;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Services;

using Moq;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public class HtmlReportEngineTests
{
    private static readonly Type CaptureHelperType = typeof(HtmlReportEngine).Assembly
        .GetType("Microsoft.Testing.Extensions.TestResultCaptureHelper", throwOnError: true)!;

    // Bound to the production constants (resolved via reflection from the HtmlReport assembly, since the
    // linked TestResultCaptureHelper type is ambiguous across extension assemblies) so the tests stay
    // aligned if the shared truncation limits change.
    private static readonly int MaxStandardStreamLength = GetCaptureHelperConstant(nameof(MaxStandardStreamLength));
    private static readonly int MaxIdentityFieldLength = GetCaptureHelperConstant(nameof(MaxIdentityFieldLength));
    private static readonly int MaxTraitFieldLength = GetCaptureHelperConstant(nameof(MaxTraitFieldLength));

    private static int GetCaptureHelperConstant(string name)
        => (int)CaptureHelperType.GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;

    private readonly Mock<IEnvironment> _environmentMock = new();
    private readonly Mock<ICommandLineOptions> _commandLineOptionsMock = new();
    private readonly Mock<IConfiguration> _configurationMock = new();
    private readonly Mock<IClock> _clockMock = new();
    private readonly Mock<ITestFramework> _testFrameworkMock = new();
    private readonly Mock<ITestApplicationModuleInfo> _testApplicationModuleInfoMock = new();
    private readonly Mock<IFileSystem> _fileSystem = new();

    [TestMethod]
    public async Task GenerateReportAsync_ProjectsOptionalDiagnosticsTimingTraitsAndHtmlSafeControlText()
    {
        using var stream = new MemoryFileStream();
        DateTimeOffset start = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        HtmlReportEngine engine = CreateEngine(stream, testStartTime: start);
        _clockMock.SetupGet(value => value.UtcNow).Returns(start.AddSeconds(3));
        const string diagnostics = "quote\" slash\\ back\b form\f newline\n return\r tab\t control\u0001 <>&'\u2028\u2029";
        CapturedTestResult result = new()
        {
            Uid = "diagnostic",
            DisplayName = "diagnostic test",
            Outcome = "errored",
            Duration = TimeSpan.FromTicks(123_456),
            StartTime = start,
            EndTime = start.AddSeconds(2),
            ClassName = "Fixture.Class",
            MethodName = "Method",
            ErrorMessage = diagnostics,
            ExceptionType = "Fixture.Exception",
            StackTrace = "frame\\one\nframe two",
            StandardOutput = "out\r\ntext",
            StandardError = "err\ttext",
            Traits = [new("first", "one"), new("second", "two")],
        };

        await engine.GenerateReportAsync([result]);

        string json = HtmlReportEngine.ExtractReportJson(stream.GetUtf8Content());
        JsonObject report = JsonNode.Parse(json)!.AsObject();
        JsonObject actual = Assert.ContainsSingle(report["tests"]!.AsArray())!.AsObject();
        Assert.AreEqual(0, (int)actual["rowKey"]!);
        Assert.AreEqual(12.346d, (double)actual["durationMs"]!);
        Assert.AreEqual(start.ToString("O", CultureInfo.InvariantCulture), (string?)actual["startTime"]);
        Assert.AreEqual(start.AddSeconds(2).ToString("O", CultureInfo.InvariantCulture), (string?)actual["endTime"]);
        Assert.AreEqual("Fixture.Class", (string?)actual["className"]);
        Assert.AreEqual("Method", (string?)actual["methodName"]);
        Assert.AreEqual("Fixture.Exception", (string?)actual["exceptionType"]);
        Assert.AreEqual(diagnostics, (string?)actual["errorMessage"]);
        Assert.AreEqual("frame\\one\nframe two", (string?)actual["stackTrace"]);
        Assert.AreEqual("out\r\ntext", (string?)actual["standardOutput"]);
        Assert.AreEqual("err\ttext", (string?)actual["standardError"]);
        Assert.AreSequenceEqual(["first", "second"], actual["traits"]!.AsArray().Select(value => (string?)value!["key"]));
        Assert.AreSequenceEqual(["one", "two"], actual["traits"]!.AsArray().Select(value => (string?)value!["value"]));
        Assert.Contains("back\\b form\\f newline\\n return\\r tab\\t control\\u0001 \\u003C\\u003E\\u0026\\u0027\\u2028\\u2029", json);
        Assert.AreEqual(1, (int)report["summary"]!["errored"]!);
        Assert.AreEqual(1, (int)report["summary"]!["total"]!);
    }

    [TestMethod]
    public async Task GenerateReportAsync_PreservesEveryOutcomeAttemptAndActualWallClockDifference()
    {
        using var stream = new MemoryFileStream();
        DateTimeOffset future = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        HtmlReportEngine engine = CreateEngine(stream, testStartTime: future);
        _clockMock.SetupGet(value => value.UtcNow).Returns(future.AddSeconds(-5));
        CapturedTestResult[] results =
        [
            Captured("same", "pass", "passed"),
            Captured("same", "fail", "failed"),
            Captured("skip", "skip", "skipped"),
            Captured("timeout", "timeout", "timedOut"),
            Captured("error", "error", "errored"),
        ];

        await engine.GenerateReportAsync(results);

        JsonObject report = JsonNode.Parse(HtmlReportEngine.ExtractReportJson(stream.GetUtf8Content()))!.AsObject();
        JsonArray rows = report["tests"]!.AsArray();
        Assert.HasCount(5, rows);
        Assert.AreSequenceEqual([0, 1, 2, 3, 4], rows.Select(value => (int)value!["rowKey"]!));
        Assert.AreSequenceEqual(["passed", "failed", "skipped", "timedOut", "errored"], rows.Select(value => (string?)value!["outcome"]));
        Assert.AreEqual(1, (int)rows[0]!["attemptIndex"]!);
        Assert.AreEqual(2, (int)rows[1]!["attemptIndex"]!);
        Assert.AreEqual(2, (int)rows[0]!["attemptOf"]!);
        Assert.AreEqual(2, (int)rows[1]!["attemptOf"]!);
        Assert.IsFalse(rows[2]!.AsObject().ContainsKey("attemptIndex"));
        Assert.IsFalse(rows[2]!.AsObject().ContainsKey("attemptOf"));
        Assert.IsFalse(rows[0]!.AsObject().ContainsKey("startTime"));
        Assert.IsFalse(rows[0]!.AsObject().ContainsKey("traits"));
        JsonObject summary = report["summary"]!.AsObject();
        Assert.AreEqual(5, (int)summary["total"]!);
        foreach (string outcome in new[] { "passed", "failed", "skipped", "timedOut", "errored" })
        {
            Assert.AreEqual(1, (int)summary[outcome]!);
        }

        Assert.AreEqual(-5_000d, (double)summary["totalDurationMs"]!);
    }

    [TestMethod]
    [DataRow("<html>no data</html>")]
    [DataRow("<script id=\"mtp-data\" type=\"application/json\">{}")]
    public void ExtractReportJson_RejectsMissingOpeningOrClosingDataMarker(string html)
    {
        ArgumentException error = Assert.ThrowsExactly<ArgumentException>(() => HtmlReportEngine.ExtractReportJson(html));
        Assert.AreEqual(nameof(html), error.ParamName);
        Assert.Contains("valid", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [TestMethod]
    public async Task GenerateReportAsync_WritesValidHtml_WithEmbeddedJson()
    {
        using var memoryStream = new MemoryFileStream();
        HtmlReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            Captured("p1", "Passing test", "passed"),
            Captured("f1", "Failing test", "failed", errorMessage: "expected 1, got 2"),
            Captured("s1", "Skipped test", "skipped", errorMessage: "not relevant"),
        ];

        (string fileName, string? warning) = await engine.GenerateReportAsync(tests);

        Assert.IsNotNull(fileName);
        Assert.IsNull(warning);
        string html = memoryStream.GetUtf8Content();
        Assert.Contains("<!DOCTYPE html>", html);
        Assert.Contains("id=\"mtp-data\"", html);
        JsonObject report = JsonNode.Parse(HtmlReportEngine.ExtractReportJson(html))!.AsObject();
        JsonArray rows = report["tests"]!.AsArray();
        Assert.HasCount(3, rows);
        Assert.AreSequenceEqual(
            [("p1", "Passing test", "passed"), ("f1", "Failing test", "failed"), ("s1", "Skipped test", "skipped")],
            rows.Select(row => ((string?)row!["uid"], (string?)row["displayName"], (string?)row["outcome"])));
        Assert.AreEqual("expected 1, got 2", (string?)rows[1]!["errorMessage"]);
        Assert.AreEqual("not relevant", (string?)rows[2]!["errorMessage"]);
        JsonNode summary = report["summary"]!;
        Assert.AreEqual(3, (int)summary["total"]!);
        Assert.AreEqual(1, (int)summary["passed"]!);
        Assert.AreEqual(1, (int)summary["failed"]!);
        Assert.AreEqual(1, (int)summary["skipped"]!);
    }

    [TestMethod]
    public async Task GenerateReportAsync_UsesWallClockDurationForSummary()
    {
        DateTimeOffset startTime = new(2026, 8, 31, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset endTime = startTime.AddSeconds(5);
        _ = _clockMock.SetupGet(clock => clock.UtcNow).Returns(endTime);
        using var memoryStream = new MemoryFileStream();
        HtmlReportEngine engine = CreateEngine(memoryStream, testStartTime: startTime);
        CapturedTestResult[] tests =
        [
            Captured("a", "A", "passed", TimeSpan.FromSeconds(4)),
            Captured("b", "B", "passed", TimeSpan.FromSeconds(4)),
        ];

        await engine.GenerateReportAsync(tests);

        JsonObject report = JsonNode.Parse(HtmlReportEngine.ExtractReportJson(memoryStream.GetUtf8Content()))!.AsObject();
        Assert.AreEqual(5_000d, (double)report["summary"]!["totalDurationMs"]!);
    }

    [TestMethod]
    public async Task GenerateReportAsync_WhenRecoveredAfterCrash_MarksReportIncomplete()
    {
        using var memoryStream = new MemoryFileStream();
        HtmlReportEngine engine = CreateEngine(memoryStream, isIncomplete: true);

        await engine.GenerateReportAsync([Captured("p1", "Recovered test", "passed")]);

        string html = memoryStream.GetUtf8Content();
        JsonObject report = JsonNode.Parse(HtmlReportEngine.ExtractReportJson(html))!.AsObject();
        Assert.IsTrue((bool)report["incomplete"]!);
        Assert.AreEqual("aborted", (string?)report["runStatus"]);
        JsonNode row = Assert.ContainsSingle(report["tests"]!.AsArray())!;
        Assert.AreEqual("p1", (string?)row["uid"]);
        Assert.AreEqual("Recovered test", (string?)row["displayName"]);
        Assert.AreEqual("passed", (string?)row["outcome"]);
        Assert.AreEqual(1, (int)report["summary"]!["total"]!);
        Assert.AreEqual(1, (int)report["summary"]!["passed"]!);
        Assert.Contains("Tests absent from this report did not necessarily pass.", html);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Merge_WhenAnyInputIsIncomplete_PropagatesRecoveryMetadata(bool collapseRetryAttempts)
    {
        string complete = BuildMergeInput("complete", incomplete: false);
        string incomplete = BuildMergeInput("incomplete", incomplete: true);

        string merged = HtmlReportMerger.Merge(
            [incomplete, complete],
            collapseRetryAttempts ? HtmlMergeMode.CollapseRetryAttempts : HtmlMergeMode.Concatenate);
        JsonObject report = JsonNode.Parse(HtmlReportEngine.ExtractReportJson(merged))!.AsObject();

        Assert.IsTrue((bool)report["incomplete"]!);
        Assert.AreEqual("aborted", (string?)report["runStatus"]);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Merge_UsesOverallWallClockDurationForSummary(bool collapseRetryAttempts)
    {
        DateTimeOffset startTime = new(2026, 8, 31, 12, 0, 0, TimeSpan.Zero);
        string first = BuildMergeInput(
            "shared",
            incomplete: false,
            startTime,
            startTime.AddSeconds(5),
            TimeSpan.FromSeconds(30));
        string second = BuildMergeInput(
            "shared",
            incomplete: false,
            startTime.AddSeconds(2),
            startTime.AddSeconds(9),
            TimeSpan.FromSeconds(40));

        string merged = HtmlReportMerger.Merge(
            [first, second],
            collapseRetryAttempts ? HtmlMergeMode.CollapseRetryAttempts : HtmlMergeMode.Concatenate);
        JsonObject report = JsonNode.Parse(HtmlReportEngine.ExtractReportJson(merged))!.AsObject();

        Assert.AreEqual(9_000d, (double)report["summary"]!["totalDurationMs"]!);
    }

    [TestMethod]
    public async Task GenerateReportAsync_EscapesScriptInjection_InDisplayName()
    {
        using var memoryStream = new MemoryFileStream();
        HtmlReportEngine engine = CreateEngine(memoryStream);
        const string Hostile = "evil</script><img src=x onerror=alert(1)>";
        CapturedTestResult[] tests =
        [
            Captured("hostile", Hostile, "failed", errorMessage: Hostile),
        ];

        (string fileName, _) = await engine.GenerateReportAsync(tests);

        Assert.IsNotNull(fileName);
        string html = memoryStream.GetUtf8Content();

        // The literal hostile sequence MUST NOT appear in the HTML — it must be escaped to
        // \u003C / \u003E / \u0026 etc. so the browser parser cannot escape the JSON island.
        Assert.DoesNotContain("</script><img", html, "Unescaped hostile content found in the report HTML, which would allow XSS.");

        // The hostile content MUST be present in escaped form.
        Assert.Contains("evil\\u003C/script\\u003E", html);
    }

    [TestMethod]
    [DataRow('<', "\\u003C")]
    [DataRow('>', "\\u003E")]
    [DataRow('&', "\\u0026")]
    [DataRow('\'', "\\u0027")]
    public async Task GenerateReportAsync_EscapesHtmlUnsafeCharacters_AsUnicode(char raw, string expected)
    {
        using var memoryStream = new MemoryFileStream();
        HtmlReportEngine engine = CreateEngine(memoryStream);
        string display = "x" + raw + "y";
        CapturedTestResult[] tests = [Captured("u", display, "passed")];

        await engine.GenerateReportAsync(tests);

        string html = memoryStream.GetUtf8Content();
        Assert.Contains("x" + expected + "y", html);
        Assert.DoesNotContain("\"x" + raw + "y\"", html);
    }

    [TestMethod]
    public async Task GenerateReportAsync_EscapesLineSeparators_U2028_AndU2029()
    {
        using var memoryStream = new MemoryFileStream();
        HtmlReportEngine engine = CreateEngine(memoryStream);
        string display = "line1\u2028line2\u2029line3";
        CapturedTestResult[] tests = [Captured("ls", display, "passed")];

        await engine.GenerateReportAsync(tests);

        string html = memoryStream.GetUtf8Content();
        Assert.Contains("line1\\u2028line2\\u2029line3", html);
        Assert.DoesNotContain("\u2028", html);
        Assert.DoesNotContain("\u2029", html);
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
    public void TestResultCapture_Does_Not_Truncate_When_Exactly_At_MaxLength()
    {
        string atMax = new('a', MaxStandardStreamLength);

        var bag = new PropertyBag(PassedTestNodeStateProperty.CachedInstance);
        bag.Add(new StandardOutputProperty(atMax));
        TestNode node = new() { Uid = "id", DisplayName = "T", Properties = bag };

        CapturedTestResult result = TestResultCapture.TryCapture(node)!;

        Assert.AreEqual(atMax, result.StandardOutput);
    }

    [TestMethod]
    public void TestResultCapture_CapturesRetryMetadata()
    {
        var bag = new PropertyBag(
            PassedTestNodeStateProperty.CachedInstance,
            new RetryAttemptProperty(attemptNumber: 2, isSuperseded: false));
        TestNode node = new() { Uid = "id", DisplayName = "T", Properties = bag };

        CapturedTestResult result = TestResultCapture.TryCapture(node)!;

        Assert.AreEqual(2, result.RetryAttemptNumber);
        Assert.IsFalse(result.IsSupersededRetryAttempt);
    }

    [TestMethod]
    public async Task GenerateReportAsync_EmitsRetryMetadata()
    {
        using var memoryStream = new MemoryFileStream();
        HtmlReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            new()
            {
                Uid = "shared",
                DisplayName = "Shared title",
                Outcome = "failed",
                RetryAttemptNumber = 1,
                IsSupersededRetryAttempt = true,
            },
            new()
            {
                Uid = "shared",
                DisplayName = "Shared title",
                Outcome = "passed",
                RetryAttemptNumber = 2,
                IsSupersededRetryAttempt = false,
            },
        ];

        await engine.GenerateReportAsync(tests);

        string html = memoryStream.GetUtf8Content();
        Assert.Contains(@"""retryAttemptNumber"":1", html);
        Assert.Contains(@"""isSupersededRetryAttempt"":true", html);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(null)]
    public async Task GenerateReportAsync_EmitsFalseSupersededFlagForNonSupersededRetryAttempt(bool? isSuperseded)
    {
        using var memoryStream = new MemoryFileStream();
        HtmlReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            new()
            {
                Uid = "retried",
                DisplayName = "Retried",
                Outcome = "passed",
                RetryAttemptNumber = 3,
                IsSupersededRetryAttempt = isSuperseded,
            },
            new()
            {
                Uid = "plain",
                DisplayName = "Plain",
                Outcome = "passed",
                Traits = [],
            },
        ];

        await engine.GenerateReportAsync(tests);

        JsonArray emitted = JsonNode.Parse(HtmlReportEngine.ExtractReportJson(memoryStream.GetUtf8Content()))!["tests"]!.AsArray();
        Assert.HasCount(2, emitted);
        JsonObject retried = emitted[0]!.AsObject();
        Assert.AreEqual(3, (int)retried["retryAttemptNumber"]!);
        Assert.IsFalse((bool)retried["isSupersededRetryAttempt"]!);
        JsonObject plain = emitted[1]!.AsObject();
        Assert.AreSequenceEqual(
            ["rowKey", "uid", "displayName", "outcome", "durationMs"],
            plain.Select(property => property.Key));
    }

    [TestMethod]
    [DataRow("windows-user", "unix-user", "windows-user")]
    [DataRow(null, "unix-user", "unix-user")]
    [DataRow(null, null, "")]
    public async Task GenerateReportAsync_ResolvesUserNameFromEnvironment(string? windowsUser, string? unixUser, string expected)
    {
        using var memoryStream = new MemoryFileStream();
        HtmlReportEngine engine = CreateEngine(memoryStream);
        _ = _environmentMock.Setup(_ => _.GetEnvironmentVariable("UserName")).Returns(windowsUser);
        _ = _environmentMock.Setup(_ => _.GetEnvironmentVariable("USER")).Returns(unixUser);

        await engine.GenerateReportAsync([Captured("a", "A", "passed")]);

        JsonNode report = JsonNode.Parse(HtmlReportEngine.ExtractReportJson(memoryStream.GetUtf8Content()))!;
        Assert.AreEqual(expected, (string?)report["userName"]);
    }

    [TestMethod]
    public void TestResultCapture_DoesNotSplitSurrogatePair_AtTruncationBoundary()
    {
        // Build a string whose (maxLength-1)-th char is the high surrogate of a pair.
        // After truncation the high surrogate must be dropped so the result is valid UTF-16.
        string prefix = new('a', MaxStandardStreamLength - 1);
        const string surrogatePair = "\uD83D\uDE00"; // 😀 — high surrogate at index maxLength-1
        string input = prefix + surrogatePair + new string('z', 10);

        var bag = new PropertyBag(PassedTestNodeStateProperty.CachedInstance);
        bag.Add(new StandardOutputProperty(input));
        TestNode node = new() { Uid = "id", DisplayName = "T", Properties = bag };

        CapturedTestResult result = TestResultCapture.TryCapture(node)!;

        Assert.IsNotNull(result.StandardOutput);

        // Verify truncation happened (also establishes that '\n' is present in the output).
        Assert.Contains("[truncated, original length:", result.StandardOutput);

        // Now safely index back from the truncation marker '\n'.
        int newlineIdx = result.StandardOutput!.IndexOf('\n');
        Assert.IsGreaterThan(0, newlineIdx, "Newline marker must not be at position 0 or absent.");

        // The truncated prefix must not end with a lone high surrogate.
        Assert.IsFalse(
            char.IsHighSurrogate(result.StandardOutput[newlineIdx - 1]),
            "Truncate must not leave a lone high surrogate at the cut boundary.");

        // Confirm we backed off exactly one char over the high surrogate.
        Assert.AreEqual(
            MaxStandardStreamLength - 1,
            newlineIdx,
            "Prefix should be maxLength-1 chars (backed off over the high surrogate).");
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
    [DataRow("passed", typeof(PassedTestNodeStateProperty))]
    [DataRow("skipped", typeof(SkippedTestNodeStateProperty))]
    [DataRow("failed", typeof(FailedTestNodeStateProperty))]
    [DataRow("errored", typeof(ErrorTestNodeStateProperty))]
    [DataRow("timedOut", typeof(TimeoutTestNodeStateProperty))]
    public void TestResultCapture_ClassifiesEveryWellKnownTerminalOutcome(string expected, Type stateType)
    {
        TestNodeStateProperty state = stateType switch
        {
            Type t when t == typeof(PassedTestNodeStateProperty) => PassedTestNodeStateProperty.CachedInstance,
            Type t when t == typeof(SkippedTestNodeStateProperty) => SkippedTestNodeStateProperty.CachedInstance,
            Type t when t == typeof(FailedTestNodeStateProperty) => new FailedTestNodeStateProperty("x"),
            Type t when t == typeof(ErrorTestNodeStateProperty) => new ErrorTestNodeStateProperty("x"),
            Type t when t == typeof(TimeoutTestNodeStateProperty) => new TimeoutTestNodeStateProperty("x"),
            _ => throw new InvalidOperationException(),
        };

        TestNode node = new() { Uid = "id", DisplayName = "T", Properties = new(state) };

        CapturedTestResult result = TestResultCapture.TryCapture(node)!;

        Assert.AreEqual(expected, result.Outcome);
    }

    [TestMethod]
    public async Task GenerateReportAsync_CountsAllOutcomeKindsSeparately()
    {
        using var memoryStream = new MemoryFileStream();
        HtmlReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            Captured("p1", "Passed", "passed"),
            Captured("f1", "Failed", "failed"),
            Captured("s1", "Skipped", "skipped"),
            Captured("e1", "Errored", "errored"),
            Captured("t1", "Timed out", "timedOut"),
        ];

        await engine.GenerateReportAsync(tests);

        string html = memoryStream.GetUtf8Content();
        Assert.Contains("\"total\":5", html);
        Assert.Contains("\"passed\":1", html);
        Assert.Contains("\"failed\":1", html);
        Assert.Contains("\"skipped\":1", html);
        Assert.Contains("\"errored\":1", html);
        Assert.Contains("\"timedOut\":1", html);
    }

    [TestMethod]
    public async Task GenerateReportAsync_PreservesAllResultsForDuplicateUids_AndAnnotatesAttemptOf()
    {
        using var memoryStream = new MemoryFileStream();
        HtmlReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            Captured("dup", "Row A", "failed", errorMessage: "first failure"),
            Captured("dup", "Row B", "failed", errorMessage: "second failure"),
            Captured("dup", "Row C", "passed"),
            Captured("unique", "Solo", "passed"),
        ];

        await engine.GenerateReportAsync(tests);

        string html = memoryStream.GetUtf8Content();

        // All three rows for the same UID must appear in the report.
        Assert.Contains("\"displayName\":\"Row A\"", html);
        Assert.Contains("\"displayName\":\"Row B\"", html);
        Assert.Contains("\"displayName\":\"Row C\"", html);

        // Each duplicate row carries attemptIndex/attemptOf annotation.
        Assert.Contains("\"attemptIndex\":1,\"attemptOf\":3", html);
        Assert.Contains("\"attemptIndex\":2,\"attemptOf\":3", html);
        Assert.Contains("\"attemptIndex\":3,\"attemptOf\":3", html);

        // Counts reflect every observation, not just unique UIDs.
        Assert.Contains("\"total\":4", html);
        Assert.Contains("\"failed\":2", html);
        Assert.Contains("\"passed\":2", html);

        // The unique UID row does not get an attempts annotation.
        int soloIdx = html.IndexOf("\"displayName\":\"Solo\"", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, soloIdx);
        string soloFragment = html.Substring(soloIdx, Math.Min(400, html.Length - soloIdx));
        Assert.DoesNotContain("\"attemptOf\"", soloFragment, "Unique UIDs should not carry attemptOf annotation.");
    }

    [TestMethod]
    public async Task GenerateReportAsync_EmitsStableRowKey_Per_Result()
    {
        using var memoryStream = new MemoryFileStream();
        HtmlReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            Captured("a", "A", "passed"),
            Captured("a", "A2", "passed"),
            Captured("b", "B", "passed"),
        ];

        await engine.GenerateReportAsync(tests);

        string html = memoryStream.GetUtf8Content();
        // The engine must emit a unique row key per result (used by the UI for expand
        // state), independent of UID, so multiple rows sharing the same UID never
        // collide and a UID like "a#1" can never collide with a derived key.
        Assert.Contains("\"rowKey\":0", html);
        Assert.Contains("\"rowKey\":1", html);
        Assert.Contains("\"rowKey\":2", html);
    }

    [TestMethod]
    public async Task GenerateReportAsync_IncludesTraits()
    {
        using var memoryStream = new MemoryFileStream();
        HtmlReportEngine engine = CreateEngine(memoryStream);
        CapturedTestResult[] tests =
        [
            new CapturedTestResult
            {
                Uid = "id",
                DisplayName = "T",
                Outcome = "passed",
                Duration = TimeSpan.Zero,
                Traits =
                [
                    new KeyValuePair<string, string>("Category", "FastTest"),
                    new KeyValuePair<string, string>("Owner", "alice"),
                ],
            },
        ];

        await engine.GenerateReportAsync(tests);

        string html = memoryStream.GetUtf8Content();
        Assert.Contains("\"traits\":[", html);
        Assert.Contains("\"key\":\"Category\"", html);
        Assert.Contains("\"value\":\"FastTest\"", html);
        Assert.Contains("\"key\":\"Owner\"", html);
        Assert.Contains("\"value\":\"alice\"", html);
    }

    [TestMethod]
    public async Task GenerateReportAsync_DefaultFileName_IsAsmTfmArchShape()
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

        var engine = new HtmlReportEngine(new(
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

        // <asm>_<tfm>_<arch>.html — deterministic, discoverable across reruns and matrices.
        // The arch token is derived from RuntimeInformation.ProcessArchitecture so the regex stays in
        // sync with new Architecture enum values without manual maintenance.
        string archToken = Regex.Escape(RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant());
        string expectedFileNamePattern = $"^My\\.Test\\.Module_net[0-9]+(\\.[0-9]+)?_{archToken}\\.html$";
        Assert.AreEqual(pathSeen, finalPath);
        Assert.IsTrue(
            Regex.IsMatch(Path.GetFileName(finalPath), expectedFileNamePattern),
            $"File name '{Path.GetFileName(finalPath)}' does not match expected default pattern '{expectedFileNamePattern}'.");
    }

    [TestMethod]
    public async Task GenerateReportAsync_ExplicitRelativePath_IsResolvedUnderResultsDirectory()
    {
        string[]? htmlFileName = [Path.Combine("nested", "custom.html")];
        _ = _commandLineOptionsMock.Setup(_ => _.TryGetOptionArgumentList(HtmlReportGeneratorCommandLine.HtmlReportFileNameOptionName, out htmlFileName)).Returns(true);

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

        HtmlReportEngine engine = CreateEngine();
        _ = _configurationMock.SetupGet(_ => _[It.IsAny<string>()]).Returns("out");

        (string finalPath, _) = await engine.GenerateReportAsync([Captured("a", "A", "passed")]);

        string expectedPath = Path.Combine("out", "nested", "custom.html");
        Assert.AreEqual(expectedPath, finalPath);
        Assert.AreEqual(expectedPath, pathSeen);
        Assert.Contains(Path.Combine("out", "nested"), directories);
    }

    [TestMethod]
    public async Task GenerateReportAsync_ExplicitAbsolutePath_OverridesResultsDirectory()
    {
        string absolutePath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".html");
        string[]? htmlFileName = [absolutePath];
        _ = _commandLineOptionsMock.Setup(_ => _.TryGetOptionArgumentList(HtmlReportGeneratorCommandLine.HtmlReportFileNameOptionName, out htmlFileName)).Returns(true);

        string? pathSeen = null;
        _ = _fileSystem.Setup(x => x.ExistFile(It.IsAny<string>())).Returns(false);
        _ = _fileSystem.Setup(x => x.CreateDirectory(It.IsAny<string>())).Returns<string>(path => path);
        _ = _fileSystem.Setup(x => x.NewFileStream(It.IsAny<string>(), FileMode.Create))
            .Returns<string, FileMode>((path, _) =>
            {
                pathSeen = path;
                return new MemoryFileStream();
            });

        HtmlReportEngine engine = CreateEngine();
        _ = _configurationMock.SetupGet(_ => _[It.IsAny<string>()]).Returns("out");

        (string finalPath, _) = await engine.GenerateReportAsync([Captured("a", "A", "passed")]);

        Assert.AreEqual(absolutePath, finalPath);
        Assert.AreEqual(absolutePath, pathSeen);
    }

    [TestMethod]
    public async Task GenerateReportAsync_ExplicitFileName_ResolvesPlaceholdersAndSanitizesLeafName()
    {
        string[]? htmlFileName = [Path.Combine("nested", "report*_{pid}_{tfm}.html")];
        _ = _commandLineOptionsMock.Setup(_ => _.TryGetOptionArgumentList(HtmlReportGeneratorCommandLine.HtmlReportFileNameOptionName, out htmlFileName)).Returns(true);

        string? pathSeen = null;
        _ = _fileSystem.Setup(x => x.ExistFile(It.IsAny<string>())).Returns(false);
        _ = _fileSystem.Setup(x => x.CreateDirectory(It.IsAny<string>())).Returns<string>(path => path);
        _ = _fileSystem.Setup(x => x.NewFileStream(It.IsAny<string>(), FileMode.Create))
            .Returns<string, FileMode>((path, _) =>
            {
                pathSeen = path;
                return new MemoryFileStream();
            });

        HtmlReportEngine engine = CreateEngine();
        _ = _configurationMock.SetupGet(_ => _[It.IsAny<string>()]).Returns("out");
        _ = _environmentMock.SetupGet(_ => _.ProcessId).Returns(1234);

        (string finalPath, _) = await engine.GenerateReportAsync([Captured("a", "A", "passed")]);

        Assert.AreEqual(pathSeen, finalPath);
        string finalFileName = Path.GetFileName(finalPath);
        Assert.StartsWith("report__", finalFileName);
        Assert.Contains("1234", finalFileName);
        Assert.Contains("_net", finalFileName);
        Assert.EndsWith(".html", finalPath);
    }

    [TestMethod]
    public async Task GenerateReportAsync_ExplicitReservedFileName_SanitizesLeafName()
    {
        string[]? htmlFileName = [Path.Combine("nested", "CON.html")];
        _ = _commandLineOptionsMock.Setup(_ => _.TryGetOptionArgumentList(HtmlReportGeneratorCommandLine.HtmlReportFileNameOptionName, out htmlFileName)).Returns(true);

        string? pathSeen = null;
        _ = _fileSystem.Setup(x => x.ExistFile(It.IsAny<string>())).Returns(false);
        _ = _fileSystem.Setup(x => x.CreateDirectory(It.IsAny<string>())).Returns<string>(path => path);
        _ = _fileSystem.Setup(x => x.NewFileStream(It.IsAny<string>(), FileMode.Create))
            .Returns<string, FileMode>((path, _) =>
            {
                pathSeen = path;
                return new MemoryFileStream();
            });

        HtmlReportEngine engine = CreateEngine();
        _ = _configurationMock.SetupGet(_ => _[It.IsAny<string>()]).Returns("out");

        (string finalPath, _) = await engine.GenerateReportAsync([Captured("a", "A", "passed")]);

        Assert.AreEqual(pathSeen, finalPath);
        Assert.AreEqual("_CON.html", Path.GetFileName(finalPath));
    }

    [TestMethod]
    public async Task GenerateReportAsync_OverwritesAndWarns_When_DefaultFileExists()
    {
        // Default-name path uses the same overwrite-and-warn semantics as the explicit-name
        // path: a single, predictable rule. When the file already exists, the engine
        // overwrites it (FileMode.Create) and surfaces the HtmlReportFileExistsAndWillBeOverwritten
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

        var engine = new HtmlReportEngine(new(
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
        Assert.DoesNotContain("_1.html", finalPath);
        Assert.IsNotNull(warning);
        Assert.Contains(finalPath, warning!);
    }

    [TestMethod]
    public async Task GenerateReportAsync_PropagatesIOException_When_WriteFails()
    {
        // An IOException during the write (e.g. disk full, permission denied, path too
        // long) must propagate to the caller — there is no longer any disambiguation
        // loop that could mask such failures behind a 5-second retry budget.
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

        var engine = new HtmlReportEngine(new(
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

    [TestMethod]
    public void TestResultCapture_TruncatesIdentityFields_AtBoundary()
    {
        string huge = new('a', MaxIdentityFieldLength + 7);

        var bag = new PropertyBag(PassedTestNodeStateProperty.CachedInstance);
        bag.Add(new TestMethodIdentifierProperty("asm", "n", "t", huge, 0, [], "void"));
        TestNode node = new() { Uid = huge, DisplayName = huge, Properties = bag };

        CapturedTestResult result = TestResultCapture.TryCapture(node)!;

        Assert.IsNotNull(result);
        Assert.Contains("[truncated, original length:", result.Uid);
        Assert.Contains("[truncated, original length:", result.DisplayName);
        Assert.IsNotNull(result.MethodName);
        Assert.Contains("[truncated, original length:", result.MethodName!);
    }

    [TestMethod]
    public void TestResultCapture_TruncatesTraitKeysAndValues_AtBoundary()
    {
        string hugeKey = new('k', MaxTraitFieldLength + 3);
        string hugeValue = new('v', MaxTraitFieldLength + 5);

        var bag = new PropertyBag(PassedTestNodeStateProperty.CachedInstance);
        bag.Add(new TestMetadataProperty(hugeKey, hugeValue));
        TestNode node = new() { Uid = "id", DisplayName = "T", Properties = bag };

        CapturedTestResult result = TestResultCapture.TryCapture(node)!;

        Assert.IsNotNull(result);
        Assert.IsNotNull(result.Traits);
        Assert.HasCount(1, result.Traits!);
        Assert.Contains("[truncated, original length:", result.Traits![0].Key);
        Assert.Contains("[truncated, original length:", result.Traits![0].Value);
    }

    private static CapturedTestResult Captured(string uid, string name, string outcome,
        TimeSpan? duration = null, string? errorMessage = null)
        => new()
        {
            Uid = uid,
            DisplayName = name,
            Outcome = outcome,
            Duration = duration ?? TimeSpan.Zero,
            ErrorMessage = errorMessage,
        };

    private static string BuildMergeInput(
        string uid,
        bool incomplete,
        DateTimeOffset? startTime = null,
        DateTimeOffset? endTime = null,
        TimeSpan? testDuration = null)
    {
        startTime ??= new DateTimeOffset(2026, 8, 31, 12, 0, 0, TimeSpan.Zero);
        endTime ??= startTime.Value.AddSeconds(1);
        var report = new JsonObject
        {
            ["schemaVersion"] = "1",
            ["generator"] = "Microsoft.Testing.Extensions.HtmlReport",
            ["generatorVersion"] = "1.0.0",
            ["testApplication"] = "app",
            ["machineName"] = "machine",
            ["userName"] = "user",
            ["framework"] = "framework",
            ["frameworkUid"] = "framework",
            ["frameworkVersion"] = "1.0.0",
            ["startTime"] = startTime.Value.ToString("O", CultureInfo.InvariantCulture),
            ["endTime"] = endTime.Value.ToString("O", CultureInfo.InvariantCulture),
            ["exitCode"] = incomplete ? 1 : 0,
            ["tests"] = new JsonArray(new JsonObject
            {
                ["uid"] = uid,
                ["displayName"] = uid,
                ["outcome"] = "passed",
                ["durationMs"] = (testDuration ?? TimeSpan.FromMilliseconds(1)).TotalMilliseconds,
            }),
            ["summary"] = new JsonObject(),
        };
        if (incomplete)
        {
            report["incomplete"] = true;
            report["runStatus"] = "aborted";
        }

        return HtmlReportEngine.RenderReport(report.ToJsonString());
    }

    private HtmlReportEngine CreateEngine(
        MemoryFileStream stream,
        bool isIncomplete = false,
        DateTimeOffset? testStartTime = null)
    {
        _ = _fileSystem.Setup(x => x.ExistFile(It.IsAny<string>())).Returns(false);
        _ = _fileSystem.Setup(x => x.NewFileStream(It.IsAny<string>(), It.IsAny<FileMode>())).Returns(stream);

        return CreateEngine(isIncomplete, testStartTime);
    }

    private HtmlReportEngine CreateEngine(bool isIncomplete = false, DateTimeOffset? testStartTime = null)
    {
        _ = _configurationMock.SetupGet(_ => _[It.IsAny<string>()]).Returns(string.Empty);
        _ = _environmentMock.SetupGet(_ => _.MachineName).Returns("MachineName");
        _ = _environmentMock.Setup(_ => _.GetEnvironmentVariable(It.IsAny<string>())).Returns("user");
        _ = _testApplicationModuleInfoMock.Setup(_ => _.GetCurrentTestApplicationFullPath()).Returns("TestAppPath");
        _ = _testFrameworkMock.SetupGet(_ => _.Uid).Returns("fake-uid");
        _ = _testFrameworkMock.SetupGet(_ => _.Version).Returns("0.0.0");
        _ = _testFrameworkMock.SetupGet(_ => _.DisplayName).Returns("Fake");

        return new HtmlReportEngine(new(
            _fileSystem.Object,
            _testApplicationModuleInfoMock.Object,
            _environmentMock.Object,
            _commandLineOptionsMock.Object,
            _configurationMock.Object,
            _clockMock.Object,
            _testFrameworkMock.Object,
            testStartTime ?? DateTimeOffset.UtcNow,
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
