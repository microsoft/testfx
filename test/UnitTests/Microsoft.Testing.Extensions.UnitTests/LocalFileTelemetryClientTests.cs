// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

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

            string line = lines[0];
            Assert.Contains("\"eventName\":\"dotnet/testingplatform/host/consoletesthostexit\"", line);
            Assert.Contains("\"sessionId\":\"session-42\"", line);
            Assert.Contains("\"osVersion\":\"Windows 11\"", line);
            Assert.Contains("\"is ci\":\"true\"", line);
            Assert.Contains("\"run start\":1234.5", line);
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

            string content = File.ReadAllText(filePath);
            Assert.Contains("quote\\\"backslash\\\\", content);
            Assert.Contains("line\\nbreak", content);

            // The raw newline must be escaped so the record stays on a single line.
            Assert.HasCount(1, File.ReadAllLines(filePath));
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
            var client = new LocalFileTelemetryClient(filePath, "s", "os");
            Task trackTask;
            using (new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                trackTask = Task.Run(() => client.TrackEvent("evt", [], []), TestContext.CancellationToken);
                await Task.Delay(100, TestContext.CancellationToken);
                Assert.IsFalse(trackTask.IsCompleted);
            }

            await trackTask;

            string[] lines = File.ReadAllLines(filePath);
            Assert.HasCount(1, lines);
            Assert.Contains("\"eventName\":\"evt\"", lines[0]);
        }
        finally
        {
            File.Delete(filePath);
        }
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
