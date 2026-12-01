// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;

using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Extensions.UnitTests.Helpers;
using Microsoft.Testing.Platform.Extensions.CommandLine;
using Microsoft.Testing.Platform.Extensions.OutputDevice;
using Microsoft.Testing.Platform.OutputDevice;

using Moq;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class AgentTrxToolTests
{
    private static readonly XNamespace Ns = TrxToolWorkspace.Ns;

    [TestMethod]
    public async Task Index_PreservesDistinctRowsAndByteRangesWithUnicode()
    {
        using var files = new TrxToolWorkspace();
        XDocument report = TrxToolWorkspace.Report("shared", "row one", failed: true);
        XElement first = TrxToolWorkspace.Result(report);
        string firstMessage = new string('a', 511) + "😀" + new string('é', 8000) + " inner cause | quoted \"value\"";
        first.Add(new XElement(
            Ns + "Output",
            new XElement(
                Ns + "ErrorInfo",
                new XElement(Ns + "Message", firstMessage),
                new XElement(Ns + "StackTrace", "first stack")),
            new XElement(Ns + "StdOut", "first output")));
        first.AddAfterSelf(new XElement(
            Ns + "UnitTestResult",
            new XAttribute("testId", "shared"),
            new XAttribute("executionId", "execution-second"),
            new XAttribute("testName", "row two"),
            new XAttribute("outcome", "Failed"),
            new XElement(
                Ns + "Output",
                new XElement(Ns + "ErrorInfo", new XElement(Ns + "Message", "second cause")),
                new XElement(Ns + "StdErr", "second output"))));
        string input = files.Save("report.trx", report);
        string output = files.FilePath("index.jsonl");

        int exitCode = await CreateTool(input, output, []).RunAsync(CancellationToken.None);

        Assert.AreEqual(0, exitCode);
        byte[] bytes = File.ReadAllBytes(output);
        string[] lines = Encoding.UTF8.GetString(bytes).Split(['\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.IsGreaterThan(5, lines.Length);
        using var header = JsonDocument.Parse(lines[0]);
        Assert.AreEqual("unknown", header.RootElement.GetProperty("completeness").GetString());
        Assert.AreEqual("unknown", header.RootElement.GetProperty("diagnosticRetention").GetString());
        Assert.AreEqual("trx-testId-and-executionId", header.RootElement.GetProperty("identityKind").GetString());
        Assert.AreEqual(2, header.RootElement.GetProperty("resultCount").GetInt32());
        Assert.AreEqual(2, header.RootElement.GetProperty("failureCount").GetInt32());
        long detailStart = long.Parse(header.RootElement.GetProperty("detailsOffset").GetString()!, CultureInfo.InvariantCulture);

        using var firstRow = JsonDocument.Parse(lines[1]);
        using var secondRow = JsonDocument.Parse(lines[2]);
        Assert.AreEqual("shared", firstRow.RootElement.GetProperty("testId").GetString());
        Assert.AreEqual("shared", secondRow.RootElement.GetProperty("testId").GetString());
        Assert.AreEqual("row one", firstRow.RootElement.GetProperty("name").GetString());
        Assert.AreEqual("row two", secondRow.RootElement.GetProperty("name").GetString());
        Assert.AreEqual("Failed", firstRow.RootElement.GetProperty("outcome").GetString());
        Assert.AreEqual("Failed", secondRow.RootElement.GetProperty("outcome").GetString());
        Assert.AreEqual(new string('a', 511), firstRow.RootElement.GetProperty("excerpt").GetString());
        Assert.AreEqual(
            Encoding.UTF8.GetByteCount(firstMessage + "\nfirst stack") - 511,
            firstRow.RootElement.GetProperty("omittedBytes").GetInt32());
        Assert.AreEqual("second cause", secondRow.RootElement.GetProperty("excerpt").GetString());
        Assert.AreEqual(0, secondRow.RootElement.GetProperty("omittedBytes").GetInt32());

        (long firstOffset, int firstLength, XElement firstOutput) = ReadDetail(bytes, firstRow.RootElement);
        (long secondOffset, int secondLength, XElement secondOutput) = ReadDetail(bytes, secondRow.RootElement);
        Assert.AreEqual(detailStart, firstOffset);
        Assert.AreEqual(firstOffset + firstLength, secondOffset);
        Assert.AreEqual(bytes.Length, secondOffset + secondLength);
        Assert.AreEqual(firstMessage, firstOutput.Element(Ns + "ErrorInfo")!.Element(Ns + "Message")!.Value);
        Assert.AreEqual("first stack", firstOutput.Element(Ns + "ErrorInfo")!.Element(Ns + "StackTrace")!.Value);
        Assert.AreEqual("first output", firstOutput.Element(Ns + "StdOut")!.Value);
        Assert.AreEqual("second cause", secondOutput.Element(Ns + "ErrorInfo")!.Element(Ns + "Message")!.Value);
        Assert.AreEqual("second output", secondOutput.Element(Ns + "StdErr")!.Value);
        Assert.IsEmpty(Directory.GetFiles(files.Root, "*.tmp"));
    }

    [TestMethod]
    public async Task Index_EmptyTestNamePreservesOtherFailures()
    {
        using var files = new TrxToolWorkspace();
        XDocument report = TrxToolWorkspace.Report("one", string.Empty, failed: true);
        TrxToolWorkspace.Result(report).AddAfterSelf(new XElement(
            Ns + "UnitTestResult",
            new XAttribute("testId", "two"),
            new XAttribute("executionId", "execution-two"),
            new XAttribute("testName", "named"),
            new XAttribute("outcome", "Failed")));
        string input = files.Save("report.trx", report);
        string output = files.FilePath("index.jsonl");

        Assert.AreEqual(0, await CreateTool(input, output, []).RunAsync(CancellationToken.None));

        string[] lines = File.ReadAllLines(output);
        using var first = JsonDocument.Parse(lines[1]);
        using var second = JsonDocument.Parse(lines[2]);
        Assert.AreEqual(string.Empty, first.RootElement.GetProperty("name").GetString());
        Assert.AreEqual("named", second.RootElement.GetProperty("name").GetString());
    }

    [TestMethod]
    public async Task Index_ZeroFailuresDoesNotClaimCompleteExecution()
    {
        using var files = new TrxToolWorkspace();
        string input = files.Save("passed.trx", TrxToolWorkspace.Report("one", "passed"));
        string output = files.FilePath("index.jsonl");

        int exitCode = await CreateTool(input, output, []).RunAsync(CancellationToken.None);

        Assert.AreEqual(0, exitCode);
        byte[] bytes = File.ReadAllBytes(output);
        string[] lines = Encoding.UTF8.GetString(bytes).Split(['\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.HasCount(1, lines);
        using var header = JsonDocument.Parse(lines[0]);
        Assert.AreEqual(1, header.RootElement.GetProperty("resultCount").GetInt32());
        Assert.AreEqual(0, header.RootElement.GetProperty("failureCount").GetInt32());
        Assert.AreEqual("unknown", header.RootElement.GetProperty("completeness").GetString());
        Assert.AreEqual(bytes.Length, long.Parse(header.RootElement.GetProperty("detailsOffset").GetString()!, CultureInfo.InvariantCulture));
    }

    [TestMethod]
    [DataRow("malformed")]
    [DataRow("missing")]
    [DataRow("unsupported-outcome")]
    [DataRow("duplicate-execution")]
    [DataRow("unsupported-result")]
    [DataRow("nested-results")]
    public async Task Index_InvalidInputDoesNotPublishOrLeaveTemporaryFiles(string kind)
    {
        using var files = new TrxToolWorkspace();
        XDocument report = TrxToolWorkspace.Report("one", "failure", failed: true);
        XElement result = TrxToolWorkspace.Result(report);
        if (kind == "unsupported-outcome")
        {
            result.SetAttributeValue("outcome", "not-a-known-outcome");
        }
        else if (kind == "duplicate-execution")
        {
            result.AddAfterSelf(new XElement(result));
        }
        else if (kind == "unsupported-result")
        {
            result.AddAfterSelf(new XElement(Ns + "TestResultAggregation"));
        }
        else if (kind == "nested-results")
        {
            result.Add(new XElement(Ns + "InnerResults", new XElement(result)));
        }

        string input = kind == "malformed"
            ? files.Write("input.trx", "<TestRun")
            : kind == "missing" ? files.FilePath("input.trx") : files.Save("input.trx", report);
        string output = files.FilePath("index.jsonl");
        List<IOutputDeviceData> errors = [];
        AgentTrxTool tool = CreateTool(input, output, errors);

        Assert.AreEqual(1, await tool.RunAsync(CancellationToken.None));
        ErrorMessageOutputDeviceData error = Assert.IsInstanceOfType<ErrorMessageOutputDeviceData>(Assert.ContainsSingle(errors));
        Assert.Contains("Could not create the TRX agent index:", error.Message);

        Assert.IsFalse(File.Exists(output));
        Assert.IsEmpty(Directory.GetFiles(files.Root, "*.tmp"));
    }

    [TestMethod]
    public async Task Index_ExistingOutputAndCanceledRunDoNotReplaceFiles()
    {
        using var files = new TrxToolWorkspace();
        string input = files.Save("input.trx", TrxToolWorkspace.Report("one", "failure", failed: true));
        string output = files.Write("index.jsonl", "previous index");
        byte[] original = File.ReadAllBytes(input);
        List<IOutputDeviceData> errors = [];
        AgentTrxTool tool = CreateTool(input, output, errors);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => tool.RunAsync(cancellation.Token));
        Assert.AreEqual(1, await tool.RunAsync(CancellationToken.None));

        Assert.IsInstanceOfType<ErrorMessageOutputDeviceData>(Assert.ContainsSingle(errors));
        Assert.AreEqual("previous index", File.ReadAllText(output));
        Assert.AreSequenceEqual(original, File.ReadAllBytes(input));
        Assert.IsEmpty(Directory.GetFiles(files.Root, "*.tmp"));
    }

    [TestMethod]
    public async Task CommandLine_ValidatesInputAndOutputWithoutCreatingFiles()
    {
        using var files = new TrxToolWorkspace();
        string input = files.Write("source.trx", "not parsed by validation");
        string output = files.FilePath("index.jsonl");
        AgentTrxToolCommandLine command = new AgentTrxToolFactory().CreateCommandLine();
        CommandLineOption inputOption = command.GetCommandLineOptions().Single(option => option.Name == AgentTrxToolCommandLine.InputOptionName);
        CommandLineOption outputOption = command.GetCommandLineOptions().Single(option => option.Name == AgentTrxToolCommandLine.OutputOptionName);

        Assert.IsTrue((await command.ValidateOptionArgumentsAsync(inputOption, [input])).IsValid);
        Assert.IsFalse((await command.ValidateOptionArgumentsAsync(inputOption, [files.FilePath("missing.trx")])).IsValid);
        Assert.IsTrue((await command.ValidateOptionArgumentsAsync(outputOption, [output])).IsValid);
        Assert.IsFalse((await command.ValidateOptionArgumentsAsync(outputOption, [input])).IsValid);
        Assert.IsFalse(File.Exists(output));
    }

    private static TestCommandLineOptions Options(string input, string output)
        => new(new Dictionary<string, string[]>
        {
            [AgentTrxToolCommandLine.InputOptionName] = [input],
            [AgentTrxToolCommandLine.OutputOptionName] = [output],
        });

    private static AgentTrxTool CreateTool(string input, string output, List<IOutputDeviceData> errors)
    {
        var device = new Mock<IOutputDevice>();
        device.Setup(value => value.DisplayAsync(It.IsAny<IOutputDeviceDataProducer>(), It.IsAny<IOutputDeviceData>(), It.IsAny<CancellationToken>()))
            .Callback<IOutputDeviceDataProducer, IOutputDeviceData, CancellationToken>((_, data, _) => errors.Add(data))
            .Returns(Task.CompletedTask);
        return new AgentTrxToolFactory().CreateTool(Options(input, output), device.Object);
    }

    private static (long Offset, int Length, XElement Output) ReadDetail(byte[] bytes, JsonElement row)
    {
        long offset = long.Parse(row.GetProperty("offset").GetString()!, CultureInfo.InvariantCulture);
        int length = row.GetProperty("length").GetInt32();
        string[] chunks = Encoding.UTF8.GetString(bytes, checked((int)offset), length).Split(['\n'], StringSplitOptions.RemoveEmptyEntries);
        var xml = new StringBuilder();
        for (int i = 0; i < chunks.Length; i++)
        {
            using var detail = JsonDocument.Parse(chunks[i]);
            Assert.AreEqual("detail", detail.RootElement.GetProperty("kind").GetString());
            Assert.AreEqual(row.GetProperty("executionId").GetString(), detail.RootElement.GetProperty("executionId").GetString());
            Assert.AreEqual(i, detail.RootElement.GetProperty("part").GetInt32());
            Assert.AreEqual(i == chunks.Length - 1, detail.RootElement.GetProperty("last").GetBoolean());
            Assert.IsLessThan(12000, Encoding.UTF8.GetByteCount(chunks[i]));
            xml.Append(detail.RootElement.GetProperty("trxOutputXml").GetString());
        }

        return (offset, length, XElement.Parse(xml.ToString()));
    }
}
