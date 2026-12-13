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

    [TestMethod]
    public async Task Index_HeaderAndFailureRowsExposeContractFields()
    {
        using var files = new TrxToolWorkspace();
        XDocument report = TrxToolWorkspace.Report("test-one", "failing test", failed: true);
        TrxToolWorkspace.Result(report).Add(new XElement(
            Ns + "Output",
            new XElement(Ns + "ErrorInfo", new XElement(Ns + "Message", "boom"))));
        string input = files.Save("report.trx", report);
        string output = files.FilePath("index.jsonl");

        Assert.AreEqual(0, await CreateTool(input, output, []).RunAsync(CancellationToken.None));

        string[] lines = File.ReadAllLines(output);
        Assert.HasCount(3, lines);
        using var header = JsonDocument.Parse(lines[0]);
        Assert.AreEqual("header", header.RootElement.GetProperty("kind").GetString());
        Assert.AreEqual(1, header.RootElement.GetProperty("version").GetInt32());
        Assert.AreEqual(Path.GetFullPath(input), header.RootElement.GetProperty("source").GetString());
        Assert.AreEqual("Failed", header.RootElement.GetProperty("reportOutcome").GetString());
        Assert.AreEqual(512, header.RootElement.GetProperty("excerptByteLimit").GetInt32());
        Assert.AreEqual(1024, header.RootElement.GetProperty("detailChunkByteLimit").GetInt32());

        using var row = JsonDocument.Parse(lines[1]);
        Assert.AreEqual("failure", row.RootElement.GetProperty("kind").GetString());
        Assert.AreEqual("test-one", row.RootElement.GetProperty("testId").GetString());
        Assert.AreEqual("execution-test-one", row.RootElement.GetProperty("executionId").GetString());
        Assert.AreEqual("failing test", row.RootElement.GetProperty("name").GetString());
        Assert.AreEqual("boom", row.RootElement.GetProperty("excerpt").GetString());
    }

    [TestMethod]
    [DataRow("Failed", true)]
    [DataRow("Error", true)]
    [DataRow("Timeout", true)]
    [DataRow("Aborted", true)]
    [DataRow("NotRunnable", true)]
    [DataRow("Disconnected", true)]
    [DataRow("Passed", false)]
    [DataRow("NotExecuted", false)]
    [DataRow("Inconclusive", false)]
    [DataRow("Pending", false)]
    [DataRow("Completed", false)]
    [DataRow("Warning", false)]
    [DataRow("InProgress", false)]
    [DataRow("PassedButRunAborted", false)]
    public async Task Index_IndexesOnlyFailingOutcomes(string outcome, bool isFailure)
    {
        using var files = new TrxToolWorkspace();
        XDocument report = TrxToolWorkspace.Report("one", "test");
        TrxToolWorkspace.Result(report).SetAttributeValue("outcome", outcome);
        string input = files.Save("report.trx", report);
        string output = files.FilePath("index.jsonl");

        Assert.AreEqual(0, await CreateTool(input, output, []).RunAsync(CancellationToken.None));

        string[] lines = File.ReadAllLines(output);
        using var header = JsonDocument.Parse(lines[0]);
        Assert.AreEqual(1, header.RootElement.GetProperty("resultCount").GetInt32());
        Assert.AreEqual(isFailure ? 1 : 0, header.RootElement.GetProperty("failureCount").GetInt32());
        Assert.HasCount(isFailure ? 3 : 1, lines);
        if (isFailure)
        {
            using var row = JsonDocument.Parse(lines[1]);
            Assert.AreEqual(outcome, row.RootElement.GetProperty("outcome").GetString());
        }
    }

    [TestMethod]
    [DataRow("wrong-root", "The input is not a TRX test run.")]
    [DataRow("wrong-namespace", "The input is not a TRX test run.")]
    [DataRow("multiple-results", "The TRX report contains multiple results sections.")]
    [DataRow("missing-results", "The TRX report does not contain results.")]
    [DataRow("missing-summary", "The TRX report does not contain a result summary.")]
    [DataRow("missing-summary-outcome", "TRX element 'ResultSummary' is missing 'outcome'.")]
    [DataRow("empty-summary-outcome", "TRX element 'ResultSummary' is missing 'outcome'.")]
    [DataRow("missing-execution-id", "TRX element 'UnitTestResult' is missing 'executionId'.")]
    [DataRow("empty-test-id", "TRX element 'UnitTestResult' is missing 'testId'.")]
    [DataRow("missing-test-name", "TRX element 'UnitTestResult' is missing 'testName'.")]
    [DataRow("missing-outcome", "TRX element 'UnitTestResult' is missing 'outcome'.")]
    [DataRow("unsupported-outcome", "Unsupported TRX outcome 'not-a-known-outcome'.")]
    [DataRow("duplicate-execution-case", "Duplicate TRX execution ID 'EXECUTION-ONE'.")]
    [DataRow("nested-results", "Nested TRX results are not supported.")]
    [DataRow("unsupported-result", "Unsupported TRX result element '{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}TestResultAggregation'.")]
    public async Task Index_InvalidInputReportsSpecificReason(string kind, string reason)
    {
        using var files = new TrxToolWorkspace();
        XDocument report = TrxToolWorkspace.Report("one", "failure", failed: true);
        XElement result = TrxToolWorkspace.Result(report);
        XElement summary = TrxToolWorkspace.Summary(report);
        string? text = null;
        switch (kind)
        {
            case "wrong-root":
                text = $"<Other xmlns=\"{Ns.NamespaceName}\" />";
                break;
            case "wrong-namespace":
                text = "<TestRun />";
                break;
            case "multiple-results":
                result.Parent!.AddAfterSelf(new XElement(Ns + "Results"));
                break;
            case "missing-results":
                result.Parent!.Remove();
                break;
            case "missing-summary":
                summary.Remove();
                break;
            case "missing-summary-outcome":
                summary.Attribute("outcome")!.Remove();
                break;
            case "empty-summary-outcome":
                summary.SetAttributeValue("outcome", string.Empty);
                break;
            case "missing-execution-id":
                result.Attribute("executionId")!.Remove();
                break;
            case "empty-test-id":
                result.SetAttributeValue("testId", string.Empty);
                break;
            case "missing-test-name":
                result.Attribute("testName")!.Remove();
                break;
            case "missing-outcome":
                result.Attribute("outcome")!.Remove();
                break;
            case "unsupported-outcome":
                result.SetAttributeValue("outcome", "not-a-known-outcome");
                break;
            case "duplicate-execution-case":
                var duplicate = new XElement(result);
                duplicate.SetAttributeValue("executionId", "EXECUTION-ONE");
                result.AddAfterSelf(duplicate);
                break;
            case "nested-results":
                result.Add(new XElement(Ns + "InnerResults", new XElement(result)));
                break;
            case "unsupported-result":
                result.AddAfterSelf(new XElement(Ns + "TestResultAggregation"));
                break;
        }

        string input = text is null ? files.Save("input.trx", report) : files.Write("input.trx", text);
        string output = files.FilePath("index.jsonl");
        List<IOutputDeviceData> errors = [];

        Assert.AreEqual(1, await CreateTool(input, output, errors).RunAsync(CancellationToken.None));

        ErrorMessageOutputDeviceData error = Assert.IsInstanceOfType<ErrorMessageOutputDeviceData>(Assert.ContainsSingle(errors));
        Assert.AreEqual(
            string.Format(CultureInfo.CurrentCulture, TrxReport.Resources.ExtensionResources.AgentTrxToolProjectionFailed, reason),
            error.Message);
        Assert.IsFalse(File.Exists(output));
        Assert.IsEmpty(Directory.GetFiles(files.Root, "*.tmp"));
    }

    [TestMethod]
    public async Task Index_ExcerptUsesAvailableDiagnosticPartsAndOutputlessFailuresHaveNullDetail()
    {
        using var files = new TrxToolWorkspace();
        XDocument report = TrxToolWorkspace.Report("stack-only", "stack only", failed: true);
        XElement stackOnly = TrxToolWorkspace.Result(report);
        stackOnly.Add(new XElement(
            Ns + "Output",
            new XElement(Ns + "ErrorInfo", new XElement(Ns + "StackTrace", "at Suite.Test()"))));
        stackOnly.AddAfterSelf(new XElement(
            Ns + "UnitTestResult",
            new XAttribute("testId", "no-output"),
            new XAttribute("executionId", "execution-no-output"),
            new XAttribute("testName", "no output"),
            new XAttribute("outcome", "Timeout")));
        string input = files.Save("report.trx", report);
        string output = files.FilePath("index.jsonl");

        Assert.AreEqual(0, await CreateTool(input, output, []).RunAsync(CancellationToken.None));

        byte[] bytes = File.ReadAllBytes(output);
        string[] lines = File.ReadAllLines(output);
        Assert.HasCount(5, lines);
        using var stackRow = JsonDocument.Parse(lines[1]);
        Assert.AreEqual("at Suite.Test()", stackRow.RootElement.GetProperty("excerpt").GetString());
        Assert.AreEqual(0, stackRow.RootElement.GetProperty("omittedBytes").GetInt32());
        (_, _, XElement stackOutput) = ReadDetail(bytes, stackRow.RootElement);
        Assert.AreEqual("at Suite.Test()", stackOutput.Element(Ns + "ErrorInfo")!.Element(Ns + "StackTrace")!.Value);

        using var noOutputRow = JsonDocument.Parse(lines[2]);
        Assert.AreEqual("Timeout", noOutputRow.RootElement.GetProperty("outcome").GetString());
        Assert.AreEqual(string.Empty, noOutputRow.RootElement.GetProperty("excerpt").GetString());
        Assert.AreEqual(0, noOutputRow.RootElement.GetProperty("omittedBytes").GetInt32());
        long offset = long.Parse(noOutputRow.RootElement.GetProperty("offset").GetString()!, CultureInfo.InvariantCulture);
        int length = noOutputRow.RootElement.GetProperty("length").GetInt32();
        Assert.AreEqual(bytes.Length, offset + length);
        using var detail = JsonDocument.Parse(Encoding.UTF8.GetString(bytes, checked((int)offset), length));
        Assert.AreEqual("detail", detail.RootElement.GetProperty("kind").GetString());
        Assert.AreEqual("execution-no-output", detail.RootElement.GetProperty("executionId").GetString());
        Assert.AreEqual(0, detail.RootElement.GetProperty("part").GetInt32());
        Assert.IsTrue(detail.RootElement.GetProperty("last").GetBoolean());
        Assert.AreEqual(JsonValueKind.Null, detail.RootElement.GetProperty("trxOutputXml").ValueKind);
    }

    [TestMethod]
    [DataRow("source.trx", true)]
    [DataRow("SOURCE.TRX", true)]
    [DataRow("source.xml", false)]
    public async Task CommandLine_InputRequiresExistingTrxFile(string fileName, bool valid)
    {
        using var files = new TrxToolWorkspace();
        string input = files.Write(fileName, "not parsed by validation");
        AgentTrxToolCommandLine command = new AgentTrxToolFactory().CreateCommandLine();
        CommandLineOption inputOption = command.GetCommandLineOptions().Single(option => option.Name == AgentTrxToolCommandLine.InputOptionName);

        ValidationResult result = await command.ValidateOptionArgumentsAsync(inputOption, [input]);

        Assert.AreEqual(valid, result.IsValid);
        Assert.AreEqual(valid ? null : TrxReport.Resources.ExtensionResources.AgentTrxToolInvalidInput, result.ErrorMessage);
    }

    [TestMethod]
    [DataRow("index.jsonl", null, true)]
    [DataRow("INDEX.JSONL", null, true)]
    [DataRow("index.json", null, false)]
    [DataRow("index.jsonl", "file", false)]
    [DataRow("index.jsonl", "directory", false)]
    public async Task CommandLine_OutputRequiresNewJsonlPath(string fileName, string? existing, bool valid)
    {
        using var files = new TrxToolWorkspace();
        string output = files.FilePath(fileName);
        if (existing == "file")
        {
            files.Write(fileName, "previous");
        }
        else if (existing == "directory")
        {
            Directory.CreateDirectory(output);
        }

        AgentTrxToolCommandLine command = new AgentTrxToolFactory().CreateCommandLine();
        CommandLineOption outputOption = command.GetCommandLineOptions().Single(option => option.Name == AgentTrxToolCommandLine.OutputOptionName);

        ValidationResult result = await command.ValidateOptionArgumentsAsync(outputOption, [output]);

        Assert.AreEqual(valid, result.IsValid);
        Assert.AreEqual(valid ? null : TrxReport.Resources.ExtensionResources.AgentTrxToolInvalidOutput, result.ErrorMessage);
    }

    [TestMethod]
    public async Task CommandLine_RejectsMultipleArgumentsAndIgnoresUnknownOptions()
    {
        using var files = new TrxToolWorkspace();
        string input = files.Write("source.trx", "not parsed by validation");
        AgentTrxToolCommandLine command = new AgentTrxToolFactory().CreateCommandLine();
        CommandLineOption inputOption = command.GetCommandLineOptions().Single(option => option.Name == AgentTrxToolCommandLine.InputOptionName);
        CommandLineOption outputOption = command.GetCommandLineOptions().Single(option => option.Name == AgentTrxToolCommandLine.OutputOptionName);

        Assert.IsFalse((await command.ValidateOptionArgumentsAsync(inputOption, [input, input])).IsValid);
        Assert.IsFalse((await command.ValidateOptionArgumentsAsync(outputOption, [files.FilePath("a.jsonl"), files.FilePath("b.jsonl")])).IsValid);
        Assert.IsTrue((await command.ValidateOptionArgumentsAsync(new CommandLineOption("other", "Other option.", ArgumentArity.ExactlyOne, false), ["value.txt"])).IsValid);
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
            string chunk = detail.RootElement.GetProperty("trxOutputXml").GetString()!;
            Assert.IsLessThanOrEqualTo(1024, Encoding.UTF8.GetByteCount(chunk));
            xml.Append(chunk);
        }

        return (offset, length, XElement.Parse(xml.ToString()));
    }
}
