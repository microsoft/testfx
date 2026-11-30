// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

using Microsoft.Testing.Platform.Acceptance.IntegrationTests;
using Microsoft.Testing.Platform.Acceptance.IntegrationTests.Helpers;
using Microsoft.Testing.Platform.Helpers;

namespace MSTest.Acceptance.IntegrationTests;

[TestClass]
public sealed class AgentTrxProjectionAcceptanceTests : AcceptanceTestBase<AgentTrxProjectionAcceptanceTests.TestAssetFixture>
{
    private const int RetrievalWindowBytes = 12_000;
    private static readonly XNamespace TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    [TestMethod]
    public async Task AgentTrx_FailingRowsPreserveIdentityExcerptsAndSeekableDetails()
    {
        using TempDirectory results = new();
        TestHost host = GetHost();
        string trxPath = Path.Combine(results.Path, "run.trx");
        string jsonlPath = Path.Combine(results.Path, "projection.jsonl");

        TestHostResult run = await host.ExecuteAsync(
            $"--report-trx --trx-mode out-of-process --report-trx-filename run.trx --results-directory \"{results.Path}\"",
            new() { ["TESTINGPLATFORM_UI_LANGUAGE"] = "en-US" },
            cancellationToken: TestContext.CancellationToken);
        run.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        run.AssertOutputContainsSummary(failed: 2, passed: 1, skipped: 0);
        Assert.IsTrue(File.Exists(trxPath));
        Assert.IsEmpty(Directory.GetFiles(results.Path, "*.jsonl", SearchOption.AllDirectories));

        byte[] sourceBefore = File.ReadAllBytes(trxPath);
        var trx = XDocument.Load(trxPath, LoadOptions.PreserveWhitespace);
        XElement[] trxResults = [.. trx.Root!.Element(TrxNamespace + "Results")!.Elements(TrxNamespace + "UnitTestResult")];
        Assert.AreSequenceEqual(
            [("row-alpha", "Failed"), ("row-beta", "Failed"), ("PassingCase", "Passed")],
            trxResults.Select(result => (result.Attribute("testName")!.Value, result.Attribute("outcome")!.Value)),
            SequenceOrder.InAnyOrder);

        TestHostResult projection = await ProjectAsync(host, trxPath, jsonlPath);
        projection.AssertExitCodeIs(ExitCode.Success);
        Assert.AreSequenceEqual(sourceBefore, File.ReadAllBytes(trxPath));

        (JsonElement[] lines, long indexLength) = ReadIndexLines(jsonlPath);
        Assert.AreSequenceEqual(
            ["header", "failure", "failure"],
            lines.Select(line => line.GetProperty("kind").GetString()!));
        JsonElement header = lines[0];
        Assert.AreEqual("header", header.GetProperty("kind").GetString());
        Assert.AreEqual(1, header.GetProperty("version").GetInt32());
        Assert.AreEqual(Path.GetFullPath(trxPath), header.GetProperty("source").GetString());
        Assert.AreEqual("Failed", header.GetProperty("reportOutcome").GetString());
        Assert.AreEqual("unknown", header.GetProperty("completeness").GetString());
        Assert.AreEqual("unknown", header.GetProperty("diagnosticRetention").GetString());
        Assert.AreEqual("trx-testId-and-executionId", header.GetProperty("identityKind").GetString());
        Assert.AreEqual(3, header.GetProperty("resultCount").GetInt32());
        Assert.AreEqual(2, header.GetProperty("failureCount").GetInt32());
        Assert.AreEqual(512, header.GetProperty("excerptByteLimit").GetInt32());

        JsonElement[] failures = [.. lines.Where(line => line.GetProperty("kind").GetString() == "failure")];
        Assert.HasCount(2, failures);
        Assert.AreSequenceEqual(
            ["row-alpha", "row-beta"],
            failures.Select(failure => failure.GetProperty("name").GetString()!),
            SequenceOrder.InAnyOrder);
        Assert.HasCount(2, failures.Select(failure => failure.GetProperty("executionId").GetString()).Distinct(StringComparer.Ordinal));

        using FileStream stream = File.OpenRead(jsonlPath);
        long detailStart = ParseOffset(header, "detailsOffset");
        Assert.AreEqual(indexLength, detailStart);
        (long Offset, int Length)[] ranges = new (long, int)[2];
        for (int i = 0; i < failures.Length; i++)
        {
            JsonElement failure = failures[i];
            string name = failure.GetProperty("name").GetString()!;
            string marker = name == "row-alpha" ? "alpha" : "beta";
            XElement result = trxResults.Single(item => item.Attribute("testName")!.Value == name);
            Assert.AreEqual("Failed", failure.GetProperty("outcome").GetString());
            Assert.AreEqual(result.Attribute("testId")!.Value, failure.GetProperty("testId").GetString());
            Assert.AreEqual(result.Attribute("executionId")!.Value, failure.GetProperty("executionId").GetString());

            XElement output = result.Element(TrxNamespace + "Output")!;
            XElement error = output.Element(TrxNamespace + "ErrorInfo")!;
            string message = error.Element(TrxNamespace + "Message")!.Value;
            string stack = error.Element(TrxNamespace + "StackTrace")!.Value;
            string diagnostic = $"{message}\n{stack}";
            Assert.Contains($"failure-{marker}:", message);
            Assert.Contains($"tail-{marker}-é", message);
            if (marker == "alpha")
            {
                Assert.IsGreaterThan(RetrievalWindowBytes, Encoding.UTF8.GetByteCount(message));
                Assert.Contains("é🧪\"\\", message);
            }

            string excerpt = failure.GetProperty("excerpt").GetString()!;
            string expectedExcerpt = GetUtf8Prefix(diagnostic, 512);
            int excerptBytes = Encoding.UTF8.GetByteCount(expectedExcerpt);
            Assert.IsLessThanOrEqualTo(512, excerptBytes);
            Assert.Contains($"failure-{marker}:", excerpt);
            Assert.AreEqual(expectedExcerpt, excerpt);
            Assert.AreEqual(Encoding.UTF8.GetByteCount(diagnostic) - excerptBytes, failure.GetProperty("omittedBytes").GetInt32());
            Assert.IsGreaterThan(0, failure.GetProperty("omittedBytes").GetInt32());

            long offset = ParseOffset(failure, "offset");
            int length = failure.GetProperty("length").GetInt32();
            Assert.IsGreaterThan(0, length);
            ranges[i] = (offset, length);
        }

        // Seek in reverse order. Each JSONL record must fit in an independent
        // 12 KB read; the entire failure range can be larger than that window.
        foreach (JsonElement failure in failures.Reverse())
        {
            long offset = ParseOffset(failure, "offset");
            int length = failure.GetProperty("length").GetInt32();
            long end = offset + length;
            long position = offset;
            int part = 0;
            StringBuilder output = new();
            while (position < end)
            {
                int readLength = (int)Math.Min(RetrievalWindowBytes, end - position);
                byte[] window = new byte[readLength];
                stream.Seek(position, SeekOrigin.Begin);
                stream.ReadExactly(window);
                int newline = Array.IndexOf(window, (byte)'\n');
                Assert.IsGreaterThanOrEqualTo(0, newline, "Every detail record, including its newline, must fit in a 12 KB retrieval window.");

                using var detail = JsonDocument.Parse(new ReadOnlyMemory<byte>(window, 0, newline));
                JsonElement record = detail.RootElement;
                position += newline + 1;
                Assert.AreEqual("detail", record.GetProperty("kind").GetString());
                Assert.AreEqual(failure.GetProperty("executionId").GetString(), record.GetProperty("executionId").GetString());
                Assert.AreEqual(part, record.GetProperty("part").GetInt32());
                Assert.AreEqual(position == end, record.GetProperty("last").GetBoolean());
                output.Append(record.GetProperty("trxOutputXml").GetString());
                part++;
            }

            if (failure.GetProperty("name").GetString() == "row-alpha")
            {
                Assert.IsGreaterThan(1, part, "The long Unicode and escaped diagnostic must span multiple detail records.");
            }

            XElement expectedOutput = trxResults.Single(item => item.Attribute("testName")!.Value == failure.GetProperty("name").GetString())
                .Element(TrxNamespace + "Output")!;
            Assert.AreEqual(expectedOutput.ToString(SaveOptions.DisableFormatting), output.ToString(), "The range must retain the matching row's complete TRX output.");
        }

        (long Offset, int Length)[] sortedRanges = [.. ranges.OrderBy(range => range.Offset)];
        Assert.AreEqual(detailStart, sortedRanges[0].Offset);
        Assert.AreEqual(sortedRanges[0].Offset + sortedRanges[0].Length, sortedRanges[1].Offset);
        Assert.AreEqual(stream.Length, sortedRanges[1].Offset + sortedRanges[1].Length);
    }

    [TestMethod]
    public async Task AgentTrx_PassingReportProducesHeaderWithoutFailures()
    {
        using TempDirectory results = new();
        TestHost host = GetHost();
        string trxPath = await RunPassingReportAsync(host, results.Path);
        string jsonlPath = Path.Combine(results.Path, "passing.jsonl");
        Assert.IsEmpty(Directory.GetFiles(results.Path, "*.jsonl", SearchOption.AllDirectories));

        TestHostResult projection = await ProjectAsync(host, trxPath, jsonlPath);
        projection.AssertExitCodeIs(ExitCode.Success);
        JsonElement header = Assert.ContainsSingle(ReadJsonLines(jsonlPath));
        Assert.AreEqual("header", header.GetProperty("kind").GetString());
        Assert.AreEqual("Completed", header.GetProperty("reportOutcome").GetString());
        Assert.AreEqual(1, header.GetProperty("resultCount").GetInt32());
        Assert.AreEqual(0, header.GetProperty("failureCount").GetInt32());
        Assert.AreEqual("unknown", header.GetProperty("completeness").GetString());
        Assert.AreEqual(new FileInfo(jsonlPath).Length, ParseOffset(header, "detailsOffset"));
    }

    [TestMethod]
    public async Task AgentTrx_InvalidPathsDoNotCreateOrOverwriteOutput()
    {
        using TempDirectory results = new();
        TestHost host = GetHost();
        string trxPath = await RunPassingReportAsync(host, results.Path);
        string missingTrx = Path.Combine(results.Path, "missing.trx");
        string newOutput = Path.Combine(results.Path, "new.jsonl");
        string existingOutput = Path.Combine(results.Path, "existing.jsonl");
        File.WriteAllText(existingOutput, "existing content");
        byte[] sourceBefore = File.ReadAllBytes(trxPath);

        TestHostResult missing = await ProjectAsync(host, missingTrx, newOutput);
        missing.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        Assert.IsFalse(File.Exists(newOutput));

        TestHostResult existing = await ProjectAsync(host, trxPath, existingOutput);
        existing.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        Assert.AreEqual("existing content", File.ReadAllText(existingOutput));
        Assert.AreSequenceEqual(sourceBefore, File.ReadAllBytes(trxPath));
    }

    public TestContext TestContext { get; set; } = null!;

    private static TestHost GetHost()
        => TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.ProjectName, TargetFrameworks.NetCurrent);

    private async Task<string> RunPassingReportAsync(TestHost host, string resultsDirectory)
    {
        TestHostResult run = await host.ExecuteAsync(
            $"--filter \"FullyQualifiedName~PassingCase\" --report-trx --report-trx-filename passing.trx --results-directory \"{resultsDirectory}\"",
            new() { ["TESTINGPLATFORM_UI_LANGUAGE"] = "en-US" },
            cancellationToken: TestContext.CancellationToken);
        run.AssertExitCodeIs(ExitCode.Success);
        run.AssertOutputContainsSummary(failed: 0, passed: 1, skipped: 0);
        string trxPath = Path.Combine(resultsDirectory, "passing.trx");
        XElement result = Assert.ContainsSingle(XDocument.Load(trxPath).Descendants(TrxNamespace + "UnitTestResult"));
        Assert.AreEqual("PassingCase", result.Attribute("testName")!.Value);
        Assert.AreEqual("Passed", result.Attribute("outcome")!.Value);
        return trxPath;
    }

    private async Task<TestHostResult> ProjectAsync(TestHost host, string input, string output)
        => await host.ExecuteAsync(
            $"--input-trx \"{input}\" --output-jsonl \"{output}\"",
            cancellationToken: TestContext.CancellationToken,
            toolName: "agent-trx");

    private static JsonElement[] ReadJsonLines(string path)
    {
        var result = new List<JsonElement>();
        foreach (string line in File.ReadAllLines(path))
        {
            using var document = JsonDocument.Parse(line);
            result.Add(document.RootElement.Clone());
        }

        return [.. result];
    }

    private static (JsonElement[] Lines, long ByteLength) ReadIndexLines(string path)
    {
        using var reader = new StreamReader(path, Encoding.UTF8);
        var lines = new JsonElement[3];
        long length = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = reader.ReadLine() ?? throw new InvalidDataException("The projection index is incomplete.");
            length += Encoding.UTF8.GetByteCount(line) + 1;
            using var document = JsonDocument.Parse(line);
            lines[i] = document.RootElement.Clone();
        }

        return (lines, length);
    }

    private static long ParseOffset(JsonElement element, string property)
        => long.Parse(element.GetProperty(property).GetString()!, CultureInfo.InvariantCulture);

    private static string GetUtf8Prefix(string value, int byteLimit)
    {
        StringBuilder prefix = new();
        int byteCount = 0;
        foreach (Rune rune in value.EnumerateRunes())
        {
            if (byteCount + rune.Utf8SequenceLength > byteLimit)
            {
                break;
            }

            prefix.Append(rune.ToString());
            byteCount += rune.Utf8SequenceLength;
        }

        return prefix.ToString();
    }

    public sealed class TestAssetFixture : TestAssetFixtureBase
    {
        public const string ProjectName = "AgentTrxConsumer";

        public string TargetAssetPath => GetAssetPath(ProjectName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (ProjectName, ProjectName,
            SourceCode
                .PatchTargetFrameworks(TargetFrameworks.NetCurrent)
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion)
                .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion));

        private const string SourceCode = """
#file AgentTrxConsumer.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <TargetFramework>$TargetFrameworks$</TargetFramework>
    <LangVersion>latest</LangVersion>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.Testing.Platform" Version="$MicrosoftTestingPlatformVersion$" />
    <PackageReference Include="MSTest" Version="$MSTestVersion$" />
  </ItemGroup>
</Project>

#file ConsumerTests.cs
using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AgentTrxConsumer;

[TestClass]
public sealed class ConsumerTests
{
    [TestMethod]
    [DataRow("alpha", DisplayName = "row-alpha")]
    [DataRow("beta", DisplayName = "row-beta")]
    public void FailingRows(string marker)
    {
        string payload = marker == "alpha"
            ? string.Concat(Enumerable.Repeat("é🧪\"\\\n<&", 1600))
            : new string('x', 650);
        throw new InvalidOperationException($"failure-{marker}:" + payload + $"tail-{marker}-é");
    }

    [TestMethod]
    public void PassingCase()
    {
    }
}
""";
    }
}
