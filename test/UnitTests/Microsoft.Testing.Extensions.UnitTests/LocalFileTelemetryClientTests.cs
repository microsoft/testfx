// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;

using Microsoft.Testing.Extensions.Telemetry;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class LocalFileTelemetryClientTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void TrackEvent_WritesJsonLine_WithEventPropertiesAndMetrics()
    {
        string filePath = Path.Combine(Path.GetTempPath(), $"mtp-telemetry-{Guid.NewGuid():N}.jsonl");
        try
        {
            var client = new LocalFileTelemetryClient(filePath, "session-42", "Windows 11");
            client.TrackEvent(
                "dotnet/testingplatform/host/consoletesthostexit",
                new Dictionary<string, string> { ["is ci"] = "true" },
                new Dictionary<string, double> { ["run start"] = 1234.5 });

            string[] lines = File.ReadAllLines(filePath);
            Assert.HasCount(1, lines);

            using JsonDocument document = JsonDocument.Parse(lines[0]);
            JsonElement root = document.RootElement;
            Assert.AreSequenceEqual(
                new[] { "eventName", "sessionId", "osVersion", "properties", "metrics" },
                root.EnumerateObject().Select(p => p.Name));
            Assert.AreEqual("dotnet/testingplatform/host/consoletesthostexit", root.GetProperty("eventName").GetString());
            Assert.AreEqual("session-42", root.GetProperty("sessionId").GetString());
            Assert.AreEqual("Windows 11", root.GetProperty("osVersion").GetString());

            JsonProperty property = root.GetProperty("properties").EnumerateObject().Single();
            Assert.AreEqual("is ci", property.Name);
            Assert.AreEqual("true", property.Value.GetString());

            JsonProperty metric = root.GetProperty("metrics").EnumerateObject().Single();
            Assert.AreEqual("run start", metric.Name);
            Assert.AreEqual(JsonValueKind.Number, metric.Value.ValueKind);
            Assert.AreEqual(1234.5, metric.Value.GetDouble());
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [TestMethod]
    public void TrackEvent_AppendsOneLinePerEvent()
    {
        string filePath = Path.Combine(Path.GetTempPath(), $"mtp-telemetry-{Guid.NewGuid():N}.jsonl");
        try
        {
            var client = new LocalFileTelemetryClient(filePath, "s", "os");
            client.TrackEvent("first", [], []);
            client.TrackEvent("second", [], []);

            string[] lines = File.ReadAllLines(filePath);
            Assert.HasCount(2, lines);
            Assert.Contains("\"eventName\":\"first\"", lines[0]);
            Assert.Contains("\"eventName\":\"second\"", lines[1]);
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [TestMethod]
    public void TrackEvent_EscapesSpecialCharacters()
    {
        string filePath = Path.Combine(Path.GetTempPath(), $"mtp-telemetry-{Guid.NewGuid():N}.jsonl");
        try
        {
            var client = new LocalFileTelemetryClient(filePath, null, "os");
            client.TrackEvent(
                "evt",
                new Dictionary<string, string> { ["quote\"backslash\\"] = "line\nbreak" },
                []);

            // The raw newline must be escaped so the record stays on a single line.
            string[] lines = File.ReadAllLines(filePath);
            Assert.HasCount(1, lines);

            using JsonDocument document = JsonDocument.Parse(lines[0]);
            JsonProperty property = document.RootElement.GetProperty("properties").EnumerateObject().Single();
            Assert.AreEqual("quote\"backslash\\", property.Name);
            Assert.AreEqual("line\nbreak", property.Value.GetString());
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [TestMethod]
    public void Factory_WithLocalExportPath_CreatesLocalFileClient()
    {
        string filePath = Path.Combine(Path.GetTempPath(), $"mtp-telemetry-{Guid.NewGuid():N}.jsonl");
        var factory = new AppInsightTelemetryClientFactory(filePath);

        ITelemetryClient client = factory.Create("session", "os");

        Assert.IsInstanceOfType<LocalFileTelemetryClient>(client);
    }

    [TestMethod]
    [DoNotParallelize]
    public void TrackEvent_WithRelativePath_KeepsWritingToOriginalLocationAfterCurrentDirectoryChanges()
    {
        string originalDirectory = Environment.CurrentDirectory;
        string rootDirectory = Path.Combine(Path.GetTempPath(), $"mtp-telemetry-{Guid.NewGuid():N}");
        string otherDirectory = Path.Combine(rootDirectory, "other");
        Directory.CreateDirectory(otherDirectory);
        try
        {
            Environment.CurrentDirectory = rootDirectory;
            var client = new LocalFileTelemetryClient(Path.Combine("logs", "telemetry.jsonl"), "s", "os");

            Environment.CurrentDirectory = otherDirectory;
            client.TrackEvent("evt", [], []);

            Assert.HasCount(1, File.ReadAllLines(Path.Combine(rootDirectory, "logs", "telemetry.jsonl")));
            Assert.IsFalse(Directory.Exists(Path.Combine(otherDirectory, "logs")));
        }
        finally
        {
            Environment.CurrentDirectory = originalDirectory;
            Directory.Delete(rootDirectory, recursive: true);
        }
    }

    [TestMethod]
    public async Task TrackEvent_WhenAnotherWriterHoldsTheFile_WaitsAndAppendsTheEvent()
    {
        string filePath = Path.Combine(Path.GetTempPath(), $"mtp-telemetry-{Guid.NewGuid():N}.jsonl");
        try
        {
            var contended = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            // The retry budget is effectively unbounded so a slow-starting worker cannot exhaust it before
            // the holder is released; the handle is only released after contention has been observed.
            var client = new LocalFileTelemetryClient(
                filePath,
                "s",
                "os",
                maxAppendAttempts: int.MaxValue,
                appendRetryDelay: TimeSpan.FromMilliseconds(10),
                onAppendContention: () => contended.TrySetResult(true));

            Task trackTask = Task.CompletedTask;
            var holder = new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.Read);
            try
            {
                trackTask = Task.Run(() => client.TrackEvent("evt", [], []), TestContext.CancellationToken);

                Task completed = await Task.WhenAny(contended.Task, trackTask, Task.Delay(TimeSpan.FromMinutes(1), TestContext.CancellationToken));
                Assert.AreSame(contended.Task, completed, "The append should have retried while another writer held the file.");
            }
            finally
            {
                holder.Dispose();
                await Task.WhenAny(trackTask);
            }

            await trackTask;

            string[] lines = File.ReadAllLines(filePath);
            Assert.HasCount(1, lines);
            using JsonDocument document = JsonDocument.Parse(lines[0]);
            Assert.AreEqual("evt", document.RootElement.GetProperty("eventName").GetString());
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [TestMethod]
    public void AppInsightTelemetryClient_CreateEventProperties_FoldsMetricsAsInvariantStringsWithFormatMarker()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            // A comma-decimal culture proves the measurements are formatted with the invariant culture.
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var properties = new Dictionary<string, string> { ["is ci"] = "true" };

            Dictionary<string, string> result = AppInsightTelemetryClient.CreateEventProperties(
                properties,
                new Dictionary<string, double> { ["run start"] = 1234.5, ["count"] = 3 });

            Assert.AreSequenceEqual(
                new[] { "count=3", "is ci=true", "measurements in dimensions=true", "run start=1234.5" },
                result.Select(kvp => $"{kvp.Key}={kvp.Value}").OrderBy(x => x, StringComparer.Ordinal));
            Assert.HasCount(1, properties);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [TestMethod]
    public void AppInsightTelemetryClient_CreateEventProperties_WithoutMetrics_StillStampsFormatMarker()
    {
        Dictionary<string, string> result = AppInsightTelemetryClient.CreateEventProperties(
            new Dictionary<string, string> { ["is ci"] = "false" },
            []);

        Assert.AreSequenceEqual(
            new[] { "is ci=false", "measurements in dimensions=true" },
            result.Select(kvp => $"{kvp.Key}={kvp.Value}").OrderBy(x => x, StringComparer.Ordinal));
    }

    [TestMethod]
    [DoNotParallelize]
    [DataRow("true")]
    [DataRow(null)]
    public void AppInsightTelemetryClient_Construction_PreservesOtelSdkDisabled(string? value)
    {
        string? original = Environment.GetEnvironmentVariable(AppInsightTelemetryClient.OtelSdkDisabledEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(AppInsightTelemetryClient.OtelSdkDisabledEnvVar, value);

            using (new AppInsightTelemetryClient("session", "os"))
            {
                Assert.AreEqual(value, Environment.GetEnvironmentVariable(AppInsightTelemetryClient.OtelSdkDisabledEnvVar));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(AppInsightTelemetryClient.OtelSdkDisabledEnvVar, original);
        }
    }
}
