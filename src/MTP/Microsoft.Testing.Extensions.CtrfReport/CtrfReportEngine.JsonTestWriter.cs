// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

using Microsoft.Testing.Platform;

namespace Microsoft.Testing.Extensions.CtrfReport;

internal sealed partial class CtrfReportEngine
{
    private static void WriteTest(Utf8JsonWriter writer, ReportTestResult result, string executionId)
    {
        CapturedTestResult r = result.Final;
        writer.WriteStartObject();

        // testId is derived from the producer's full MTP TestNode UID, while r.Uid
        // remains the capped compatibility value. executionId spans coordinated retries.
        writer.WriteString("testId", GetTestId(r));
        writer.WriteString("executionId", executionId);
        writer.WriteString("attemptId", Guid.NewGuid().ToString("D"));

        // CTRF spec: tests[i].name MUST be a non-empty string. Fall back to UID
        // (also non-empty) when the framework didn't supply a display name.
        string name = RoslynString.IsNullOrEmpty(r.DisplayName) ? r.Uid : r.DisplayName;
        writer.WriteString("name", name);
        writer.WriteString("status", r.Status);
        writer.WriteNumber("duration", (long)Math.Max(0, r.Duration.TotalMilliseconds));

        if (r.StartTime is { } start)
        {
            writer.WriteNumber("start", start.ToUnixTimeMilliseconds());
        }

        if (r.EndTime is { } end)
        {
            writer.WriteNumber("stop", end.ToUnixTimeMilliseconds());
        }

        if (r.RawStatus is not null)
        {
            writer.WriteString("rawStatus", r.RawStatus);
        }

        // CTRF `suite` is an array of strings (minItems: 1) representing the test
        // hierarchy (e.g. ["MyNamespace", "MyClass"]).
        if (r.Namespace is not null || r.ClassName is not null)
        {
            writer.WritePropertyName("suite");
            writer.WriteStartArray();
            if (r.Namespace is not null)
            {
                writer.WriteStringValue(r.Namespace);
            }

            if (r.ClassName is not null)
            {
                writer.WriteStringValue(r.ClassName);
            }

            writer.WriteEndArray();
        }

        if (r.ErrorMessage is not null)
        {
            writer.WriteString("message", r.ErrorMessage);
        }

        if (r.StackTrace is not null)
        {
            writer.WriteString("trace", r.StackTrace);
        }

        WriteAssertionFailure(writer, r);

        if (r.FilePath is not null)
        {
            writer.WriteString("filePath", r.FilePath);
        }

        if (r.Line is { } lineNumber)
        {
            writer.WriteNumber("line", lineNumber);
        }

        if (result.PriorAttempts.Count > 0)
        {
            writer.WriteNumber("retries", result.PriorAttempts.Count);
            writer.WritePropertyName("retryAttempts");
            writer.WriteStartArray();
            for (int index = 0; index < result.PriorAttempts.Count; index++)
            {
                WriteRetryAttempt(writer, result.PriorAttempts[index], attemptNumber: index + 1);
            }

            writer.WriteEndArray();
        }

        if (result.IsFlaky)
        {
            writer.WriteBoolean("flaky", true);
        }

        WriteOutputLines(writer, "stdout", r.StandardOutput);
        WriteOutputLines(writer, "stderr", r.StandardError);
        WriteAttachments(writer, r.Attachments);

        // CTRF spec 9.14 (`tags`): top-level string array on the Test object used
        // for keyless classification. MSTest and VSTest bridge producers encode
        // categories as empty-valued metadata whose keys are the category names;
        // other producers may use a `TestCategory` key with the category as its
        // value. Empty-valued key/value properties are indistinguishable from
        // categories, so they are also promoted. The full set of traits is
        // preserved under `labels` below.
        if (r.Traits is { Count: > 0 })
        {
            bool tagsArrayStarted = false;
            foreach (KeyValuePair<string, string> trait in r.Traits)
            {
                bool isTestCategory = string.Equals(trait.Key, "TestCategory", StringComparison.Ordinal);
                bool isKeyOnlyCategory = trait.Value.Length == 0 && trait.Key.Length > 0;
                if (isTestCategory || isKeyOnlyCategory)
                {
                    if (!tagsArrayStarted)
                    {
                        writer.WritePropertyName("tags");
                        writer.WriteStartArray();
                        tagsArrayStarted = true;
                    }

                    writer.WriteStringValue(isKeyOnlyCategory ? trait.Key : trait.Value);
                }
            }

            if (tagsArrayStarted)
            {
                writer.WriteEndArray();
            }
        }

        // CTRF spec 9.15 (`labels`): top-level object on the Test object for
        // structured key/value test metadata. Per ctrf-io/ctrf#53, this is the
        // intended home for arbitrary framework-defined traits (Option A confirmed
        // by the spec maintainer), and array values are an accepted extension for
        // multi-valued keys (e.g. multiple `[TestCategory]` attributes on the same
        // MSTest method). We emit a scalar string for single-valued keys and an
        // array of strings when the same key appears more than once. Keys appear
        // in first-seen order; values keep their original declaration order.
        if (r.Traits is { Count: > 0 })
        {
            writer.WritePropertyName("labels");
            writer.WriteStartObject();
            for (int i = 0; i < r.Traits.Count; i++)
            {
                string key = r.Traits[i].Key;
                if (HasSameKeyEarlier(r.Traits, i))
                {
                    continue;
                }

                writer.WritePropertyName(key);

                int duplicateCount = 0;
                for (int j = i + 1; j < r.Traits.Count; j++)
                {
                    if (string.Equals(r.Traits[j].Key, key, StringComparison.Ordinal))
                    {
                        duplicateCount++;
                    }
                }

                if (duplicateCount == 0)
                {
                    writer.WriteStringValue(r.Traits[i].Value);
                }
                else
                {
                    writer.WriteStartArray();
                    writer.WriteStringValue(r.Traits[i].Value);
                    for (int j = i + 1; j < r.Traits.Count; j++)
                    {
                        if (string.Equals(r.Traits[j].Key, key, StringComparison.Ordinal))
                        {
                            writer.WriteStringValue(r.Traits[j].Value);
                        }
                    }

                    writer.WriteEndArray();
                }
            }

            writer.WriteEndObject();
        }

        // Preserve the MTP UID under `extra` for compatibility with reports
        // produced before CTRF added the first-class `testId` field.
        writer.WritePropertyName("extra");
        writer.WriteStartObject();
        writer.WriteString("uid", r.Uid);
        if (r.MethodName is not null)
        {
            writer.WriteString("method", r.MethodName);
        }

        if (r.ExceptionType is not null)
        {
            writer.WriteString("exceptionType", r.ExceptionType);
        }

        writer.WriteEndObject();

        writer.WriteEndObject();
    }

    private static void WriteRetryAttempt(Utf8JsonWriter writer, CapturedTestResult attempt, int attemptNumber)
    {
        writer.WriteStartObject();
        writer.WriteString("attemptId", Guid.NewGuid().ToString("D"));
        writer.WriteNumber("attempt", attemptNumber);
        writer.WriteString("status", attempt.Status);
        writer.WriteNumber("duration", (long)Math.Max(0, attempt.Duration.TotalMilliseconds));
        if (attempt.StartTime is { } start)
        {
            writer.WriteNumber("start", start.ToUnixTimeMilliseconds());
        }

        if (attempt.EndTime is { } end)
        {
            writer.WriteNumber("stop", end.ToUnixTimeMilliseconds());
        }

        if (attempt.ErrorMessage is not null)
        {
            writer.WriteString("message", attempt.ErrorMessage);
        }

        if (attempt.StackTrace is not null)
        {
            writer.WriteString("trace", attempt.StackTrace);
        }

        WriteAssertionFailure(writer, attempt);

        if (attempt.Line is { } line)
        {
            writer.WriteNumber("line", line);
        }

        WriteOutputLines(writer, "stdout", attempt.StandardOutput);
        WriteOutputLines(writer, "stderr", attempt.StandardError);
        WriteAttachments(writer, attempt.Attachments);

        if (attempt.RawStatus is not null || attempt.ExceptionType is not null)
        {
            writer.WritePropertyName("extra");
            writer.WriteStartObject();
            if (attempt.RawStatus is not null)
            {
                writer.WriteString("rawStatus", attempt.RawStatus);
            }

            if (attempt.ExceptionType is not null)
            {
                writer.WriteString("exceptionType", attempt.ExceptionType);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static void WriteAssertionFailure(Utf8JsonWriter writer, CapturedTestResult result)
    {
        if (result.Status != "failed" || (result.Expected is null && result.Actual is null))
        {
            return;
        }

        writer.WritePropertyName("assertionFailures");
        writer.WriteStartArray();
        writer.WriteStartObject();
        if (result.Expected is not null)
        {
            writer.WriteString("expected", result.Expected);
        }

        if (result.Actual is not null)
        {
            writer.WriteString("actual", result.Actual);
        }

        writer.WriteEndObject();
        writer.WriteEndArray();
    }

    private static bool HasSameKeyEarlier(IReadOnlyList<KeyValuePair<string, string>> traits, int index)
    {
        string key = traits[index].Key;
        for (int k = 0; k < index; k++)
        {
            if (string.Equals(traits[k].Key, key, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void WriteAttachments(Utf8JsonWriter writer, IReadOnlyList<CapturedAttachment>? attachments)
    {
        if (attachments is not { Count: > 0 })
        {
            return;
        }

        writer.WritePropertyName("attachments");
        writer.WriteStartArray();
        foreach (CapturedAttachment attachment in attachments)
        {
            writer.WriteStartObject();
            writer.WriteString("name", attachment.Name);
            writer.WriteString("contentType", attachment.ContentType);
            // CTRF treats path as an opaque URL-or-file-path value. Preserve the
            // absolute local path supplied by MTP without URI rewriting.
            writer.WriteString("path", attachment.Path);
            if (attachment.Description is not null)
            {
                writer.WritePropertyName("extra");
                writer.WriteStartObject();
                writer.WriteString("description", attachment.Description);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    // CTRF `stdout`/`stderr` are typed as an array of lines (each item is one line
    // of captured output). Splitting on LF (handling optional CR) preserves the
    // original line structure for consumers that present output per-line.
    private static void WriteOutputLines(Utf8JsonWriter writer, string propertyName, string? output)
    {
        if (output is null)
        {
            return;
        }

        writer.WritePropertyName(propertyName);
        writer.WriteStartArray();
        int start = 0;
        for (int i = 0; i < output.Length; i++)
        {
            if (output[i] == '\n')
            {
                int end = i;
                if (end > start && output[end - 1] == '\r')
                {
                    end--;
                }

                writer.WriteStringValue(output.AsSpan(start, end - start));
                start = i + 1;
            }
        }

        if (start < output.Length)
        {
            // Emit the trailing segment after the last LF (no trailing entry when
            // the input ends with LF — a trailing newline isn't an additional line).
            int end = output.Length;
            if (end > start && output[end - 1] == '\r')
            {
                end--;
            }

            writer.WriteStringValue(output.AsSpan(start, end - start));
        }

        writer.WriteEndArray();
    }
}
