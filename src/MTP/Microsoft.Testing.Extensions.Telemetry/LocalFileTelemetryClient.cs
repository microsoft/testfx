// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform;

namespace Microsoft.Testing.Extensions.Telemetry;

/// <summary>
/// A local, network-free <see cref="ITelemetryClient"/> that appends every telemetry event to a
/// file as a single JSON line (JSON Lines / NDJSON). It is the "local exporter" equivalent used to
/// verify what telemetry would be collected — without shipping anything to Application Insights.
/// It is selected instead of <see cref="AppInsightTelemetryClient"/> when the
/// <see cref="AppInsightsProvider.LocalExportPathEnvVar"/> environment variable points at a file.
/// </summary>
internal sealed class LocalFileTelemetryClient : ITelemetryClient
{
    // Parallel test hosts inherit the same export path, so appends from several processes can
    // contend for the file. Bound the wait so a genuinely locked file surfaces as an error to the
    // provider's best-effort logging instead of hanging the telemetry loop.
    private const int DefaultMaxAppendAttempts = 50;
    private static readonly TimeSpan DefaultAppendRetryDelay = TimeSpan.FromMilliseconds(20);

    private readonly int _maxAppendAttempts;
    private readonly TimeSpan _appendRetryDelay;
    private readonly Action? _onAppendContention;
    private readonly string _filePath;
    private readonly string? _sessionId;
    private readonly string _osVersion;

    public LocalFileTelemetryClient(string filePath, string? currentSessionId, string osVersion)
        : this(filePath, currentSessionId, osVersion, DefaultMaxAppendAttempts, DefaultAppendRetryDelay, onAppendContention: null)
    {
    }

    // onAppendContention is invoked each time acquiring the append handle fails because another writer holds the file.
    internal LocalFileTelemetryClient(string filePath, string? currentSessionId, string osVersion, int maxAppendAttempts, TimeSpan appendRetryDelay, Action? onAppendContention)
    {
        _maxAppendAttempts = maxAppendAttempts;
        _appendRetryDelay = appendRetryDelay;
        _onAppendContention = onAppendContention;
        // Resolve once so a later change of the process's current directory cannot redirect events.
        _filePath = Path.GetFullPath(filePath);
        _sessionId = currentSessionId;
        _osVersion = osVersion;

        string? directory = Path.GetDirectoryName(_filePath);
        if (!RoslynString.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    public void TrackEvent(string eventName, Dictionary<string, string> properties, Dictionary<string, double> metrics)
    {
        var builder = new StringBuilder();
        builder.Append('{');
        AppendJsonString(builder, "eventName", eventName);
        builder.Append(',');
        AppendJsonString(builder, "sessionId", _sessionId ?? string.Empty);
        builder.Append(',');
        AppendJsonString(builder, "osVersion", _osVersion);

        builder.Append(",\"properties\":{");
        bool first = true;
        foreach (KeyValuePair<string, string> property in properties)
        {
            if (!first)
            {
                builder.Append(',');
            }

            AppendJsonString(builder, property.Key, property.Value);
            first = false;
        }

        builder.Append("},\"metrics\":{");
        first = true;
        foreach (KeyValuePair<string, double> metric in metrics)
        {
            if (!first)
            {
                builder.Append(',');
            }

            AppendJsonKey(builder, metric.Key);
            builder.Append(metric.Value.ToString("R", CultureInfo.InvariantCulture));
            first = false;
        }

        builder.Append("}}");

        builder.Append(Environment.NewLine);

        // TrackEvent is only ever invoked from the provider's single-consumer ingest loop, so no
        // in-process synchronization is needed; cross-process contention is handled by AppendLine.
        AppendLine(builder.ToString());
    }

    // No-op: writes are flushed to disk synchronously as each event is tracked.
    public void Flush()
    {
    }

    private void AppendLine(string line)
    {
        byte[] bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(line);
        for (int attempt = 1; ; attempt++)
        {
            FileStream stream;
            try
            {
                // FileShare.None makes each record be appended whole by one process at a time instead of
                // interleaving with records written by sibling test hosts. It is required (rather than
                // FileShare.Read) because on Unix .NET only takes an exclusive flock for FileShare.None.
                stream = new FileStream(_filePath, FileMode.Append, FileAccess.Write, FileShare.None);
            }
            catch (IOException) when (attempt < _maxAppendAttempts)
            {
                _onAppendContention?.Invoke();
                Thread.Sleep(_appendRetryDelay);
                continue;
            }

            // Only acquiring the handle is retried: a failure mid-write may have appended a partial
            // record, and re-appending the whole record would corrupt the export.
            using (stream)
            {
                stream.Write(bytes, 0, bytes.Length);
            }

            return;
        }
    }

    private static void AppendJsonString(StringBuilder builder, string key, string value)
    {
        AppendJsonKey(builder, key);
        AppendEscaped(builder, value);
    }

    private static void AppendJsonKey(StringBuilder builder, string key)
    {
        AppendEscaped(builder, key);
        builder.Append(':');
    }

    private static void AppendEscaped(StringBuilder builder, string value)
    {
        builder.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (c < ' ')
                    {
                        builder.Append("\\u");
                        builder.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        builder.Append('"');
    }
}
