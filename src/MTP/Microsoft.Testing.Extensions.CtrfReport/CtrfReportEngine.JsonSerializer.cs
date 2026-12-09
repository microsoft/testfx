// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

using Microsoft.Testing.Platform;
using Microsoft.Testing.Platform.Helpers;

namespace Microsoft.Testing.Extensions.CtrfReport;

internal sealed partial class CtrfReportEngine
{
    private byte[] BuildCtrfJson(CapturedTestResult[] results, DateTimeOffset finishTime)
    {
        List<ReportTestResult> preparedResults = PrepareResults(results);
        // Reuse the existing per-orchestration scope, also forwarded to activated packaged hosts.
        // Only retry children may use it: a standalone host can inherit an unrelated TRX run ID.
        string? retryExecutionId = _commandLineOptions.IsOptionSet("internal-retry-pipename")
            ? _environment.GetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_TRX_TESTRUN_ID)
            : null;
        var testIdCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!RoslynString.IsNullOrEmpty(retryExecutionId))
        {
            foreach (ReportTestResult result in preparedResults)
            {
                string testId = GetTestId(result.Final);
                testIdCounts.TryGetValue(testId, out int count);
                testIdCounts[testId] = count + 1;
            }
        }

        int passed = 0;
        int failed = 0;
        int skipped = 0;
        int pending = 0;
        int other = 0;
        int flaky = 0;
        foreach (ReportTestResult result in preparedResults)
        {
            switch (result.Final.Status)
            {
                case "passed": passed++; break;
                case "failed": failed++; break;
                case "skipped": skipped++; break;
                case "pending": pending++; break;
                default: other++; break;
            }

            if (result.IsFlaky)
            {
                flaky++;
            }
        }

        long startMs = _testStartTime.ToUnixTimeMilliseconds();
        long stopMs = finishTime.ToUnixTimeMilliseconds();
        long durationMs = Math.Max(0, stopMs - startMs);

        using var ms = new MemoryStream(capacity: 8 * 1024);
        // We deliberately use the default Default encoder rather than
        // UnsafeRelaxedJsonEscaping: CTRF documents routinely flow into web
        // dashboards that embed JSON into HTML/JS, and test names/messages are
        // attacker-controllable. The default safe encoder keeps `<`, `>`, `&`
        // escaped so a test display name like `<script>alert(1)</script>` can't
        // become an XSS vector in downstream consumers.
        var writerOptions = new JsonWriterOptions
        {
            Indented = true,
        };

        using (var writer = new Utf8JsonWriter(ms, writerOptions))
        {
            writer.WriteStartObject();

            writer.WriteString("reportFormat", CtrfReportFormat);
            writer.WriteString("specVersion", CtrfSpecVersion);
            writer.WriteString("reportId", Guid.NewGuid().ToString("D"));
            // CTRF 5.4 (`runId`): identifies the logical run this document belongs to. A logical run can span
            // several documents — most notably the successive processes of `--retry-failed-tests`, where each
            // attempt writes its own document. ctrf-io/ctrf#58 confirmed that those per-execution documents (and
            // any document merged from them) SHOULD share a `runId` while each keeps its own `reportId`.
            if (ResolveRunId() is { } runId)
            {
                writer.WriteString("runId", runId);
            }

            writer.WriteString("timestamp", finishTime.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteString(
                "generatedBy",
                $"Microsoft.Testing.Extensions.CtrfReport@{ExtensionVersion.DefaultSemVer}");

            writer.WritePropertyName("extra");
            writer.WriteStartObject();
            writer.WritePropertyName("microsoft.testingplatform");
            writer.WriteStartObject();
            writer.WriteString("documentRole", "execution");
            writer.WriteEndObject();
            writer.WriteEndObject();

            writer.WritePropertyName("results");
            writer.WriteStartObject();

            // results.tool
            writer.WritePropertyName("tool");
            writer.WriteStartObject();
            // CTRF spec requires `tool.name` to be a non-empty string. Fall back to
            // a sentinel rather than emitting an empty string (which would fail
            // strict schema validation by downstream CTRF consumers).
            string toolName = RoslynString.IsNullOrEmpty(_testFramework.DisplayName)
                ? "unknown"
                : _testFramework.DisplayName;
            writer.WriteString("name", toolName);
            if (!RoslynString.IsNullOrEmpty(_testFramework.Version))
            {
                writer.WriteString("version", _testFramework.Version);
            }

            writer.WritePropertyName("extra");
            writer.WriteStartObject();
            writer.WriteString("uid", _testFramework.Uid);
            writer.WriteEndObject();
            writer.WriteEndObject();

            // results.summary
            writer.WritePropertyName("summary");
            writer.WriteStartObject();
            writer.WriteNumber("tests", preparedResults.Count);
            writer.WriteNumber("passed", passed);
            writer.WriteNumber("failed", failed);
            writer.WriteNumber("skipped", skipped);
            writer.WriteNumber("pending", pending);
            writer.WriteNumber("other", other);
            writer.WriteNumber("flaky", flaky);
            writer.WriteNumber("start", startMs);
            writer.WriteNumber("stop", stopMs);
            writer.WriteNumber("duration", durationMs);
            writer.WriteEndObject();

            // results.environment
            writer.WritePropertyName("environment");
            writer.WriteStartObject();
            string user = _environment.GetEnvironmentVariable("UserName")
                ?? _environment.GetEnvironmentVariable("USER")
                ?? string.Empty;
            // CTRF `osPlatform` expects a short identifier such as "win32", "linux" or
            // "darwin"; the full descriptive string belongs in `osVersion`.
            writer.WriteString("osPlatform", GetCtrfOsPlatform());
            writer.WriteString("osVersion", RuntimeInformation.OSDescription);
            // CTRF `extra` MUST be an object (schema enforces additionalProperties: false
            // on environment, with `extra` typed as object). We surface the test module
            // path and process exit code here rather than as top-level environment fields
            // because there is no first-class CTRF slot for them.
            writer.WritePropertyName("extra");
            writer.WriteStartObject();
            writer.WriteString("user", user);
            writer.WriteString("machine", _environment.MachineName);
            writer.WriteNumber("exitCode", _exitCode);
            writer.WriteString("testApplication", _testApplicationModuleInfo.GetCurrentTestApplicationFullPath());
            if (_isIncomplete)
            {
                writer.WriteBoolean("incomplete", true);
                writer.WriteString("runStatus", "aborted");
            }

            writer.WriteEndObject();
            writer.WriteEndObject();

            // results.tests
            writer.WritePropertyName("tests");
            writer.WriteStartArray();

            foreach (ReportTestResult result in preparedResults)
            {
                string testId = GetTestId(result.Final);
                // Only an unambiguous case in a coordinated retry workflow can share a lifecycle across processes.
                // A runId may span independent executions/modules, and duplicate UIDs cannot establish correlation.
                string executionId = !RoslynString.IsNullOrEmpty(retryExecutionId) && testIdCounts[testId] == 1
                    ? CtrfReportMerger.CreateDeterministicId([retryExecutionId!, _testFramework.Uid, testId]).ToString("D")
                    : Guid.NewGuid().ToString("D");
                WriteTest(writer, result, executionId);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();

            writer.WriteEndObject();
        }

        return ms.ToArray();
    }

    /// <summary>
    /// Resolves the CTRF <c>runId</c>: the id of the logical run this document belongs to.
    /// </summary>
    /// <remarks>
    /// The outer launcher can set <c>TESTINGPLATFORM_LOGICAL_RUN_ID</c> once per coordinated invocation,
    /// including its modules and retry processes. Without that context, a <c>dotnet test</c> module's
    /// execution id cannot identify the invocation's logical run, so the optional <c>runId</c> is omitted.
    /// A standalone execution is its own logical run; the retry orchestrator establishes its shared id
    /// before launching attempts, and an unretried standalone execution receives a fresh id here.
    /// </remarks>
    private string? ResolveRunId()
    {
        string? runId = _environment.GetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_LOGICAL_RUN_ID);
        if (!RoslynString.IsNullOrEmpty(runId))
        {
            return runId;
        }

        string? executionId = _environment.GetEnvironmentVariable(EnvironmentVariableConstants.TESTINGPLATFORM_DOTNETTEST_EXECUTIONID);
        return RoslynString.IsNullOrEmpty(executionId) ? Guid.NewGuid().ToString("D") : null;
    }
}
