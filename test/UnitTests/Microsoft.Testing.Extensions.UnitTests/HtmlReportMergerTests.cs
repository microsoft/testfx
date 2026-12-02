// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json.Nodes;

using Microsoft.Testing.Extensions.HtmlReport;
using Microsoft.Testing.Extensions.HtmlReport.Resources;
using Microsoft.Testing.Platform.Extensions.ArtifactPostProcessing;

namespace Microsoft.Testing.Extensions.UnitTests;

#pragma warning disable TPEXP // Artifact post-processing is experimental.

[TestClass]
public sealed class HtmlReportMergerTests
{
    [TestMethod]
    public void Merge_CollapseRetryAttempts_FoldsEarlierAttemptsInOrderAndCleansAnnotations()
    {
        JsonObject first = Test("failed", durationMs: 10);
        first["errorMessage"] = "first failure";
        JsonObject second = Test("timedOut", durationMs: 20);
        second["errorMessage"] = "second failure";
        JsonObject final = Test("passed", durationMs: 30);
        final["attemptIndex"] = 3;
        final["attemptOf"] = 3;

        JsonObject report = Merge([Report(first), Report(second), Report(final)]);

        var tests = (JsonArray)report["tests"]!;
        Assert.HasCount(1, tests);
        JsonNode test = tests[0]!;
        Assert.AreEqual("passed", (string?)test["outcome"]);
        Assert.AreEqual(30d, (double)test["durationMs"]!);
        Assert.AreEqual(2, (int)test["retries"]!);
        Assert.IsNull(test["attemptIndex"]);
        Assert.IsNull(test["attemptOf"]);
        Assert.IsTrue((bool)test["flaky"]!);

        var retryAttempts = (JsonArray)test["retryAttempts"]!;
        Assert.HasCount(2, retryAttempts);
        Assert.AreEqual(1, (int)retryAttempts[0]!["attempt"]!);
        Assert.AreEqual("failed", (string?)retryAttempts[0]!["outcome"]);
        Assert.AreEqual(10d, (double)retryAttempts[0]!["durationMs"]!);
        Assert.AreEqual("first failure", (string?)retryAttempts[0]!["errorMessage"]);
        Assert.AreEqual(2, (int)retryAttempts[1]!["attempt"]!);
        Assert.AreEqual("timedOut", (string?)retryAttempts[1]!["outcome"]);
        Assert.AreEqual(20d, (double)retryAttempts[1]!["durationMs"]!);
        Assert.AreEqual("second failure", (string?)retryAttempts[1]!["errorMessage"]);

        JsonNode summary = report["summary"]!;
        Assert.AreEqual(1, (int)summary["total"]!);
        Assert.AreEqual(1, (int)summary["passed"]!);
        Assert.AreEqual(0, (int)summary["failed"]!);
        Assert.AreEqual(0, (int)summary["timedOut"]!);
        Assert.AreEqual(1, (int)summary["flaky"]!);
    }

    [TestMethod]
    public void Merge_CollapseRetryAttempts_DoesNotMarkAllPassingAttemptsFlaky()
    {
        JsonObject final = Test("passed");
        final["flaky"] = true;

        JsonObject report = Merge([Report(Test("passed")), Report(final)]);

        var tests = (JsonArray)report["tests"]!;
        Assert.HasCount(1, tests);
        JsonNode test = tests[0]!;
        Assert.IsNull(test["flaky"]);
        Assert.AreEqual(0, (int)report["summary"]!["flaky"]!);
    }

    [TestMethod]
    public void Merge_CollapseRetryAttempts_RemovesStaleFlakyFlagWithoutRetries()
    {
        JsonObject test = Test("passed");
        test["flaky"] = true;

        JsonObject report = Merge([Report(test)]);

        var tests = (JsonArray)report["tests"]!;
        Assert.HasCount(1, tests);
        Assert.IsNull(tests[0]!["flaky"]);
        Assert.AreEqual(0, (int)report["summary"]!["flaky"]!);
    }

    [TestMethod]
    public void Merge_CollapseRetryAttempts_DoesNotMarkFinalFailureFlaky()
    {
        JsonObject final = Test("failed");
        final["flaky"] = true;

        JsonObject report = Merge([Report(Test("failed")), Report(final)]);

        var tests = (JsonArray)report["tests"]!;
        Assert.HasCount(1, tests);
        JsonNode test = tests[0]!;
        Assert.AreEqual("failed", (string?)test["outcome"]);
        Assert.IsNull(test["flaky"]);
        Assert.AreEqual(0, (int)report["summary"]!["flaky"]!);
    }

    [TestMethod]
    public void Merge_CollapseRetryAttempts_DoesNotFuseAmbiguousRowsFromOneReport()
    {
        JsonObject first = Test("failed");
        first["retryAttemptNumber"] = 1;
        JsonObject second = Test("passed");
        second["retryAttemptNumber"] = 1;

        JsonObject report = Merge([Report(first, second)]);

        var tests = (JsonArray)report["tests"]!;
        Assert.HasCount(2, tests);
        Assert.AreEqual("failed", (string?)tests[0]!["outcome"]);
        Assert.AreEqual("passed", (string?)tests[1]!["outcome"]);
        Assert.IsNull(tests[0]!["retryAttempts"]);
        Assert.IsNull(tests[1]!["retryAttempts"]);
    }

    [TestMethod]
    public void Merge_CollapseRetryAttempts_ProjectsOnlyPresentRetryDetailFields()
    {
        JsonObject first = Test("failed", durationMs: 10);
        first["errorMessage"] = "message";
        first["exceptionType"] = "Exception";
        first["stackTrace"] = "trace";
        first["standardOutput"] = "stdout";
        first["standardError"] = "stderr";
        first["retryAttemptNumber"] = 1;
        first["isSupersededRetryAttempt"] = true;
        first["unexpected"] = "not copied";

        JsonObject second = Test("failed", durationMs: 20);
        second["errorMessage"] = "second message";

        JsonObject report = Merge([Report(first), Report(second), Report(Test("passed"))]);

        var retryAttempts = (JsonArray)((JsonArray)report["tests"]!)[0]!["retryAttempts"]!;
        JsonObject projected = retryAttempts[0]!.AsObject();
        Assert.AreSequenceEqual(
            new[]
            {
                "attempt",
                "outcome",
                "durationMs",
                "errorMessage",
                "exceptionType",
                "stackTrace",
                "standardOutput",
                "standardError",
                "retryAttemptNumber",
                "isSupersededRetryAttempt",
            },
            projected.Select(property => property.Key).ToArray());
        Assert.AreEqual("failed", (string?)projected["outcome"]);
        Assert.AreEqual(10d, (double)projected["durationMs"]!);
        Assert.AreEqual("message", (string?)projected["errorMessage"]);
        Assert.AreEqual("Exception", (string?)projected["exceptionType"]);
        Assert.AreEqual("trace", (string?)projected["stackTrace"]);
        Assert.AreEqual("stdout", (string?)projected["standardOutput"]);
        Assert.AreEqual("stderr", (string?)projected["standardError"]);
        Assert.AreEqual(1, (int)projected["retryAttemptNumber"]!);
        Assert.IsTrue((bool)projected["isSupersededRetryAttempt"]!);
        Assert.IsNull(projected["unexpected"]);

        JsonObject sparseProjection = retryAttempts[1]!.AsObject();
        Assert.AreSequenceEqual(
            new[] { "attempt", "outcome", "durationMs", "errorMessage" },
            sparseProjection.Select(property => property.Key).ToArray());
        Assert.IsNull(sparseProjection["exceptionType"]);
        Assert.IsNull(sparseProjection["standardOutput"]);
    }

    [TestMethod]
    public void Merge_CollapseRetryAttempts_DoesNotFuseTestsWhoseIdentityPartsContainTheSeparator()
    {
        JsonObject first = Test("failed", uid: "uid", displayName: "B\0C");
        first["architecture"] = "A";
        JsonObject second = Test("passed", uid: "uid", displayName: "C");
        second["architecture"] = "A\0B";

        JsonObject report = Merge([Report(first), Report(second)]);

        var tests = (JsonArray)report["tests"]!;
        Assert.HasCount(2, tests, "Two distinct tests must not collapse because identity fields contain the separator.");
        Assert.AreEqual("B\0C", (string?)tests[0]!["displayName"]);
        Assert.AreEqual("C", (string?)tests[1]!["displayName"]);
        Assert.IsNull(tests[0]!["retryAttempts"]);
        Assert.IsNull(tests[1]!["retryAttempts"]);
    }

    [TestMethod]
    public void Merge_Concatenate_DoesNotAnnotateDistinctTestsWhoseIdentityPartsContainTheSeparator()
    {
        JsonObject first = Test("failed", uid: "A");
        first["testApplication"] = "B\0C";
        JsonObject second = Test("passed", uid: "A\0B");
        second["testApplication"] = "C";

        JsonObject report = Merge([Report(first, second)], HtmlMergeMode.Concatenate);

        var tests = (JsonArray)report["tests"]!;
        Assert.HasCount(2, tests);
        Assert.IsNull(tests[0]!["attemptIndex"]);
        Assert.IsNull(tests[0]!["attemptOf"]);
        Assert.IsNull(tests[1]!["attemptIndex"]);
        Assert.IsNull(tests[1]!["attemptOf"]);
    }

    [TestMethod]
    public void Merge_CollapseRetryAttempts_DoesNotFuseSameNamedRowsWithDifferentUids()
    {
        JsonObject parameterized = Test("failed", uid: "parameter-value-1", displayName: "same name");
        parameterized["parameters"] = new JsonObject { ["value"] = 1 };
        JsonObject differentFile = Test("passed", uid: "file-b", displayName: "same name");
        differentFile["filePath"] = "b.cs";

        JsonObject report = Merge([Report(parameterized), Report(differentFile)]);

        var tests = (JsonArray)report["tests"]!;
        Assert.HasCount(2, tests, "HTML rows use uid to distinguish parameterized cases and same-named tests from different files.");
        Assert.AreEqual("parameter-value-1", (string?)tests[0]!["uid"]);
        Assert.AreEqual(1, (int)tests[0]!["parameters"]!["value"]!);
        Assert.AreEqual("file-b", (string?)tests[1]!["uid"]);
        Assert.AreEqual("b.cs", (string?)tests[1]!["filePath"]);
    }

    [TestMethod]
    public void Merge_RejectsNullOrEmptyInputs()
    {
        ArgumentNullException nullError = Assert.ThrowsExactly<ArgumentNullException>(() => HtmlReportMerger.Merge(null!, HtmlMergeMode.Concatenate));
        Assert.AreEqual("inputReports", nullError.ParamName);

        ArgumentException emptyError = Assert.ThrowsExactly<ArgumentException>(() => HtmlReportMerger.Merge([], HtmlMergeMode.Concatenate));
        Assert.AreEqual("inputs", emptyError.ParamName);
        Assert.StartsWith(ExtensionResources.HtmlReportsRequired, emptyError.Message);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Merge_SpansEarliestStartToLatestEndRegardlessOfInputOrder(bool collapseRetryAttempts)
    {
        HtmlMergeMode mode = collapseRetryAttempts ? HtmlMergeMode.CollapseRetryAttempts : HtmlMergeMode.Concatenate;
        string middle = ReportWith(
            report => SetTimes(report, "2026-09-12T08:00:10.0000000+00:00", "2026-09-12T08:00:20.0000000+00:00"),
            Test("passed", uid: "middle"));
        string earliestStart = ReportWith(
            report => SetTimes(report, "2026-09-12T08:00:05.0000000+00:00", "2026-09-12T08:00:15.0000000+00:00"),
            Test("passed", uid: "early"));
        string latestEnd = ReportWith(
            report => SetTimes(report, "2026-09-12T08:00:12.0000000+00:00", "2026-09-12T08:00:30.0000000+00:00"),
            Test("passed", uid: "late"));

        JsonObject merged = Merge([middle, earliestStart, latestEnd], mode);

        Assert.AreEqual("2026-09-12T08:00:05.0000000+00:00", (string?)merged["startTime"]);
        Assert.AreEqual("2026-09-12T08:00:30.0000000+00:00", (string?)merged["endTime"]);
        Assert.AreEqual(25_000d, (double)merged["summary"]!["totalDurationMs"]!);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Merge_WhenReportMetadataMatches_PreservesCommonMetadataAndCountsEveryOutcome(bool collapseRetryAttempts)
    {
        HtmlMergeMode mode = collapseRetryAttempts ? HtmlMergeMode.CollapseRetryAttempts : HtmlMergeMode.Concatenate;
        string first = Report(Test("passed", uid: "p"), Test("failed", uid: "f"), Test("skipped", uid: "s"));
        string second = Report(Test("timedOut", uid: "t"), Test("errored", uid: "e"), Test("errored", uid: "e2"));

        string html = HtmlReportMerger.Merge([first, second], mode);
        string json = HtmlReportEngine.ExtractReportJson(html);
        JsonObject merged = JsonNode.Parse(json)!.AsObject();

        Assert.DoesNotContain("\n", json, "The embedded merged report must be serialized without indentation.");
        Assert.AreEqual("1", (string?)merged["schemaVersion"]);
        Assert.AreEqual("Microsoft.Testing.Extensions.HtmlReport", (string?)merged["generator"]);
        string? generatorVersion = (string?)merged["generatorVersion"];
        Assert.IsFalse(string.IsNullOrEmpty(generatorVersion));
        Assert.Contains($"\"generatorVersion\":\"{generatorVersion}\"", json);
        Assert.AreEqual("app", (string?)merged["testApplication"]);
        Assert.AreEqual("machine", (string?)merged["machineName"]);
        Assert.AreEqual("user", (string?)merged["userName"]);
        Assert.AreEqual("framework", (string?)merged["framework"]);
        Assert.AreEqual("framework-uid", (string?)merged["frameworkUid"]);
        Assert.AreEqual("1.0.0", (string?)merged["frameworkVersion"]);
        Assert.IsNull(merged["incomplete"]);
        Assert.IsNull(merged["runStatus"]);

        JsonObject summary = merged["summary"]!.AsObject();
        Assert.AreEqual(6, (int)summary["total"]!);
        Assert.AreEqual(1, (int)summary["passed"]!);
        Assert.AreEqual(1, (int)summary["failed"]!);
        Assert.AreEqual(1, (int)summary["skipped"]!);
        Assert.AreEqual(1, (int)summary["timedOut"]!);
        Assert.AreEqual(2, (int)summary["errored"]!);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Merge_WhenReportMetadataDiffers_UsesNeutralFallbacks(bool collapseRetryAttempts)
    {
        HtmlMergeMode mode = collapseRetryAttempts ? HtmlMergeMode.CollapseRetryAttempts : HtmlMergeMode.Concatenate;
        string first = Report(Test("passed", uid: "a"));
        string second = ReportWith(
            report =>
            {
                report["testApplication"] = "other-app";
                report["machineName"] = "other-machine";
                report["userName"] = "other-user";
            },
            Test("passed", uid: "b"));

        JsonObject merged = Merge([first, second], mode);

        Assert.AreEqual(ExtensionResources.HtmlMergedReportName, (string?)merged["testApplication"]);
        Assert.AreEqual(string.Empty, (string?)merged["machineName"]);
        Assert.AreEqual(string.Empty, (string?)merged["userName"]);
        Assert.AreEqual("framework", (string?)merged["framework"]);
    }

    [TestMethod]
    [DataRow("framework", "other")]
    [DataRow("frameworkUid", "other")]
    [DataRow("frameworkVersion", "other")]
    [DataRow("framework", null)]
    [DataRow("frameworkUid", null)]
    [DataRow("frameworkVersion", null)]
    [DataRow("framework", "")]
    [DataRow("frameworkUid", "")]
    [DataRow("frameworkVersion", "")]
    public void Merge_WhenAnyFrameworkFieldIsNotCommonAndNonEmpty_ClearsAllFrameworkFields(string propertyName, string? secondValue)
    {
        // An empty value is applied to every input so it is "common", which still must not be reported as a framework.
        bool applyToAll = secondValue is { Length: 0 };
        string first = ReportWith(report => SetOrRemove(report, propertyName, applyToAll ? secondValue : "framework-value"), Test("passed", uid: "a"));
        string second = ReportWith(report => SetOrRemove(report, propertyName, secondValue), Test("passed", uid: "b"));

        JsonObject merged = Merge([first, second], HtmlMergeMode.Concatenate);

        Assert.AreEqual(string.Empty, (string?)merged["framework"]);
        Assert.AreEqual(string.Empty, (string?)merged["frameworkUid"]);
        Assert.AreEqual(string.Empty, (string?)merged["frameworkVersion"]);
    }

    [TestMethod]
    public void Merge_CollapseRetryAttempts_UsesExitCodeOfLastAttempt()
    {
        string failedAttempt = ReportWith(report => report["exitCode"] = 2, Test("failed"));
        string passedAttempt = ReportWith(report => report["exitCode"] = 0, Test("passed"));
        string attemptWithoutExitCode = Report(Test("passed"));

        Assert.AreEqual(0, (int)Merge([failedAttempt, passedAttempt])["exitCode"]!);
        Assert.AreEqual(2, (int)Merge([passedAttempt, failedAttempt])["exitCode"]!);
        Assert.IsFalse(Merge([failedAttempt, attemptWithoutExitCode]).ContainsKey("exitCode"));
    }

    [TestMethod]
    [DataRow(3, 3, 3)]
    [DataRow(3, 0, null)]
    [DataRow(null, 3, null)]
    [DataRow(3, null, null)]
    public void Merge_Concatenate_EmitsExitCodeOnlyWhenAllReportsAgree(int? firstExitCode, int? secondExitCode, int? expected)
    {
        string first = ReportWith(report => SetOrRemove(report, "exitCode", firstExitCode), Test("passed", uid: "a"));
        string second = ReportWith(report => SetOrRemove(report, "exitCode", secondExitCode), Test("passed", uid: "b"));

        JsonObject merged = Merge([first, second], HtmlMergeMode.Concatenate);

        Assert.AreEqual(expected, (int?)merged["exitCode"]);
        Assert.AreEqual(expected is not null, merged.ContainsKey("exitCode"));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Merge_WithUnknownOutcome_Throws(bool collapseRetryAttempts)
    {
        HtmlMergeMode mode = collapseRetryAttempts ? HtmlMergeMode.CollapseRetryAttempts : HtmlMergeMode.Concatenate;
        string report = Report(Test("inconclusive"));

        ArgumentException error = Assert.ThrowsExactly<ArgumentException>(() => HtmlReportMerger.Merge([report], mode));

        Assert.StartsWith(ExtensionResources.HtmlReportInputIsNotValid, error.Message);
    }

    [TestMethod]
    public void Merge_WhenAnyInputIsIncomplete_MarksMergedReportAborted()
    {
        string complete = Report(Test("passed", uid: "a"));
        string incomplete = ReportWith(report => report["incomplete"] = true, Test("passed", uid: "b"));

        JsonObject merged = Merge([complete, incomplete], HtmlMergeMode.Concatenate);

        Assert.IsTrue((bool)merged["incomplete"]!);
        Assert.AreEqual("aborted", (string?)merged["runStatus"]);
    }

    [TestMethod]
    public void Merge_Concatenate_OrdersByReportStartTimeAndAnnotatesOnlyDuplicatedIdentities()
    {
        JsonObject staleUnique = Test("passed", uid: "unique");
        staleUnique["attemptIndex"] = 7;
        staleUnique["attemptOf"] = 9;
        JsonObject staleDuplicate = Test("passed", uid: "shared");
        staleDuplicate["attemptIndex"] = 5;
        staleDuplicate["attemptOf"] = 5;
        string later = ReportWith(
            report => SetTimes(report, "2026-09-12T09:00:00.0000000+00:00", "2026-09-12T09:00:01.0000000+00:00"),
            Test("failed", uid: "shared"));
        string earlier = ReportWith(
            report => SetTimes(report, "2026-09-12T08:00:00.0000000+00:00", "2026-09-12T08:00:01.0000000+00:00"),
            staleUnique,
            staleDuplicate);

        JsonObject merged = Merge([later, earlier], HtmlMergeMode.Concatenate);

        JsonArray tests = merged["tests"]!.AsArray();
        Assert.AreSequenceEqual(["unique", "shared", "shared"], tests.Select(test => (string?)test!["uid"]));
        Assert.AreSequenceEqual(["passed", "passed", "failed"], tests.Select(test => (string?)test!["outcome"]));
        Assert.AreSequenceEqual([0, 1, 2], tests.Select(test => (int)test!["rowKey"]!));
        Assert.AreSequenceEqual(
            ["2026-09-12T08:00:00.0000000+00:00", "2026-09-12T08:00:00.0000000+00:00", "2026-09-12T09:00:00.0000000+00:00"],
            tests.Select(test => (string?)test!["sourceReportStartTime"]));
        Assert.AreSequenceEqual(["app", "app", "app"], tests.Select(test => (string?)test!["testApplication"]));
        Assert.IsFalse(tests[0]!.AsObject().ContainsKey("attemptIndex"));
        Assert.IsFalse(tests[0]!.AsObject().ContainsKey("attemptOf"));
        Assert.AreEqual(1, (int)tests[1]!["attemptIndex"]!);
        Assert.AreEqual(2, (int)tests[1]!["attemptOf"]!);
        Assert.AreEqual(2, (int)tests[2]!["attemptIndex"]!);
        Assert.AreEqual(2, (int)tests[2]!["attemptOf"]!);
        Assert.IsNull(merged["summary"]!["flaky"]);
    }

    [TestMethod]
    public void Merge_CollapseRetryAttempts_StampsRowKeysAndReportProvenance()
    {
        string first = ReportWith(
            report => SetTimes(report, "2026-09-12T09:00:00.0000000+00:00", "2026-09-12T09:00:01.0000000+00:00"),
            Test("failed", uid: "retried"));
        string second = ReportWith(
            report => SetTimes(report, "2026-09-12T08:00:00.0000000+00:00", "2026-09-12T08:00:01.0000000+00:00"),
            Test("passed", uid: "stable"),
            Test("passed", uid: "retried"));

        JsonArray tests = Merge([first, second])["tests"]!.AsArray();

        Assert.AreSequenceEqual(["retried", "stable"], tests.Select(test => (string?)test!["uid"]));
        Assert.AreSequenceEqual([0, 1], tests.Select(test => (int)test!["rowKey"]!));
        Assert.AreSequenceEqual(["app", "app"], tests.Select(test => (string?)test!["testApplication"]));
        Assert.AreSequenceEqual(
            ["2026-09-12T08:00:00.0000000+00:00", "2026-09-12T08:00:00.0000000+00:00"],
            tests.Select(test => (string?)test!["sourceReportStartTime"]));
        Assert.AreEqual(1, (int)tests[0]!["retries"]!);
        Assert.IsFalse(tests[1]!.AsObject().ContainsKey("retries"));
    }

    [TestMethod]
    public void Merge_CollapseRetryAttempts_TreatsMissingAndEmptyIdentityPartsAsEqual()
    {
        JsonObject first = Test("failed");
        first["targetFramework"] = string.Empty;
        first["architecture"] = string.Empty;
        string firstReport = ReportWith(report => report.Remove("testApplication"), first);
        JsonObject second = Test("passed");
        second["testApplication"] = string.Empty;
        string secondReport = ReportWith(report => report.Remove("testApplication"), second);

        JsonArray tests = Merge([firstReport, secondReport])["tests"]!.AsArray();

        JsonNode test = Assert.ContainsSingle(tests)!;
        Assert.AreEqual("passed", (string?)test["outcome"]);
        Assert.AreEqual(1, (int)test["retries"]!);
    }

    [TestMethod]
    public async Task MergeToFileAsync_RejectsInvalidArguments()
    {
        InputArtifact[] inputs = [new("input.html", "html", null, null, null, null)];

        ArgumentNullException nullInputs = await Assert.ThrowsExactlyAsync<ArgumentNullException>(
            () => HtmlReportMerger.MergeToFileAsync(null!, "out.html", HtmlMergeMode.Concatenate, CancellationToken.None));
        Assert.AreEqual("inputs", nullInputs.ParamName);

        ArgumentNullException nullOutput = await Assert.ThrowsExactlyAsync<ArgumentNullException>(
            () => HtmlReportMerger.MergeToFileAsync(inputs, null!, HtmlMergeMode.Concatenate, CancellationToken.None));
        Assert.AreEqual("outputPath", nullOutput.ParamName);

        ArgumentException emptyInputs = await Assert.ThrowsExactlyAsync<ArgumentException>(
            () => HtmlReportMerger.MergeToFileAsync([], "out.html", HtmlMergeMode.Concatenate, CancellationToken.None));
        Assert.AreEqual("inputs", emptyInputs.ParamName);
        Assert.StartsWith(ExtensionResources.HtmlReportsRequired, emptyInputs.Message);
    }

    [TestMethod]
    public async Task MergeToFileAsync_RejectsOutputAliasingAnInputAndHonorsCancellation()
    {
        string directory = CreateTempDirectory();
        try
        {
            string input = Path.Combine(directory, "input.html");
            string originalContent = Report(Test("passed"));
            File.WriteAllText(input, originalContent);
            InputArtifact[] inputs = [new(input, "html", null, null, null, null)];

            ArgumentException aliasError = await Assert.ThrowsExactlyAsync<ArgumentException>(
                () => HtmlReportMerger.MergeToFileAsync(inputs, input, HtmlMergeMode.Concatenate, CancellationToken.None));
            Assert.AreEqual("outputPath", aliasError.ParamName);
            Assert.AreEqual(originalContent, File.ReadAllText(input));

            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            string output = Path.Combine(directory, "merged.html");
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => HtmlReportMerger.MergeToFileAsync(inputs, output, HtmlMergeMode.Concatenate, cancellation.Token));
            Assert.IsFalse(File.Exists(output));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task MergeToFileAsync_CreatesOutputDirectoryAndStampsInputArtifactProvenance(bool collapseRetryAttempts)
    {
        HtmlMergeMode mode = collapseRetryAttempts ? HtmlMergeMode.CollapseRetryAttempts : HtmlMergeMode.Concatenate;
        string directory = CreateTempDirectory();
        try
        {
            string first = Path.Combine(directory, "first.html");
            string second = Path.Combine(directory, "second.html");
            File.WriteAllText(first, Report(Test("failed", uid: "a")));
            File.WriteAllText(second, Report(Test("passed", uid: "b")));
            InputArtifact[] inputs =
            [
                new(first, "html", "module-a", "net8.0", "x64", "execution-a"),
                new(second, "html", "module-b", "net9.0", "arm64", "execution-b"),
            ];
            string output = Path.Combine(directory, "nested", "deeper", "merged.html");

            await HtmlReportMerger.MergeToFileAsync(inputs, output, mode, CancellationToken.None);

            JsonObject merged = JsonNode.Parse(HtmlReportEngine.ExtractReportJson(File.ReadAllText(output)))!.AsObject();
            JsonArray tests = merged["tests"]!.AsArray();
            Assert.AreSequenceEqual(["a", "b"], tests.Select(test => (string?)test!["uid"]));
            Assert.AreSequenceEqual(["module-a", "module-b"], tests.Select(test => (string?)test!["testApplication"]));
            Assert.AreSequenceEqual(["net8.0", "net9.0"], tests.Select(test => (string?)test!["targetFramework"]));
            Assert.AreSequenceEqual(["x64", "arm64"], tests.Select(test => (string?)test!["architecture"]));
            Assert.AreSequenceEqual(["execution-a", "execution-b"], tests.Select(test => (string?)test!["executionId"]));
            Assert.AreEqual("app", (string?)merged["testApplication"]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTempDirectory()
    {
        string randomDirectoryName = Path.GetFileName(Path.GetRandomFileName());
        string directory = Path.Combine(Path.GetTempPath(), "HtmlReportMergerTests", randomDirectoryName);
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void SetTimes(JsonObject report, string startTime, string endTime)
    {
        report["startTime"] = startTime;
        report["endTime"] = endTime;
    }

    private static void SetOrRemove(JsonObject report, string propertyName, string? value)
    {
        if (value is null)
        {
            _ = report.Remove(propertyName);
        }
        else
        {
            report[propertyName] = value;
        }
    }

    private static void SetOrRemove(JsonObject report, string propertyName, int? value)
    {
        if (value is null)
        {
            _ = report.Remove(propertyName);
        }
        else
        {
            report[propertyName] = value.Value;
        }
    }

    private static JsonObject Merge(
        IReadOnlyList<string> reports,
        HtmlMergeMode mode = HtmlMergeMode.CollapseRetryAttempts)
        => JsonNode.Parse(HtmlReportEngine.ExtractReportJson(
            HtmlReportMerger.Merge(reports, mode)))!.AsObject();

    private static string Report(params JsonObject[] tests)
        => ReportWith(static _ => { }, tests);

    private static string ReportWith(Action<JsonObject> configure, params JsonObject[] tests)
    {
        var report = new JsonObject
        {
            ["schemaVersion"] = "1",
            ["generator"] = "Microsoft.Testing.Extensions.HtmlReport",
            ["generatorVersion"] = "1.0.0",
            ["testApplication"] = "app",
            ["machineName"] = "machine",
            ["userName"] = "user",
            ["framework"] = "framework",
            ["frameworkUid"] = "framework-uid",
            ["frameworkVersion"] = "1.0.0",
            ["startTime"] = "2026-09-12T08:00:00.0000000+00:00",
            ["endTime"] = "2026-09-12T08:00:01.0000000+00:00",
            ["tests"] = new JsonArray(tests),
            ["summary"] = new JsonObject(),
        };
        configure(report);

        return HtmlReportEngine.RenderReport(report.ToJsonString());
    }

    private static JsonObject Test(string outcome, double durationMs = 1, string uid = "uid", string displayName = "test")
        => new()
        {
            ["uid"] = uid,
            ["displayName"] = displayName,
            ["outcome"] = outcome,
            ["durationMs"] = durationMs,
        };
}
