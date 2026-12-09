// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.TrxReport.Resources;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.CommandLine;
using Microsoft.Testing.Platform.Extensions.OutputDevice;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Tools;

namespace Microsoft.Testing.Extensions.TrxReport.Abstractions;

internal sealed class AgentTrxToolFactory : IExtension
{
    public string Uid => "Microsoft.Testing.Extensions.TrxReport.AgentTool";

    public string Version => ExtensionVersion.DefaultSemVer;

    public string DisplayName => ExtensionResources.AgentTrxToolDisplayName;

    public string Description => ExtensionResources.AgentTrxToolDescription;

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public AgentTrxToolCommandLine CreateCommandLine() => new(this);

    public AgentTrxTool CreateTool(ICommandLineOptions options, IOutputDevice outputDevice) => new(options, this, outputDevice);
}

internal sealed class AgentTrxToolCommandLine(IExtension extension) : IToolCommandLineOptionsProvider
{
    public const string InputOptionName = "input-trx";
    public const string OutputOptionName = "output-jsonl";

    public string Uid => extension.Uid;

    public string Version => extension.Version;

    public string DisplayName => extension.DisplayName;

    public string Description => extension.Description;

    public string ToolName => AgentTrxTool.ToolName;

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public IReadOnlyCollection<CommandLineOption> GetCommandLineOptions() =>
    [
        new(InputOptionName, ExtensionResources.AgentTrxToolInputDescription, ArgumentArity.ExactlyOne, false),
        new(OutputOptionName, ExtensionResources.AgentTrxToolOutputDescription, ArgumentArity.ExactlyOne, false),
    ];

    public Task<ValidationResult> ValidateOptionArgumentsAsync(CommandLineOption commandOption, string[] arguments)
        => commandOption.Name == InputOptionName
            && (arguments.Length != 1 || !arguments[0].EndsWith(".trx", StringComparison.OrdinalIgnoreCase) || !File.Exists(arguments[0]))
                ? ValidationResult.InvalidTask(ExtensionResources.AgentTrxToolInvalidInput)
                : commandOption.Name == OutputOptionName
            && (arguments.Length != 1 || !arguments[0].EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) || File.Exists(arguments[0]) || Directory.Exists(arguments[0]))
                ? ValidationResult.InvalidTask(ExtensionResources.AgentTrxToolInvalidOutput)
                : ValidationResult.ValidTask;

    public Task<ValidationResult> ValidateCommandLineOptionsAsync(ICommandLineOptions commandLineOptions)
        => ValidationResult.ValidTask;
}

internal sealed class AgentTrxTool(ICommandLineOptions options, IExtension extension, IOutputDevice outputDevice) : ITool, IOutputDeviceDataProducer
{
    public const string ToolName = "agent-trx";

    public string Name => ToolName;

    public string Uid => extension.Uid;

    public string Version => extension.Version;

    public string DisplayName => extension.DisplayName;

    public string Description => extension.Description;

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        ApplicationStateGuard.Ensure(options.TryGetOptionArgumentList(AgentTrxToolCommandLine.InputOptionName, out string[]? inputs));
        ApplicationStateGuard.Ensure(inputs.Length == 1);
        ApplicationStateGuard.Ensure(options.TryGetOptionArgumentList(AgentTrxToolCommandLine.OutputOptionName, out string[]? outputs));
        ApplicationStateGuard.Ensure(outputs.Length == 1);

        try
        {
            AgentTrxProjection.Write(inputs[0], outputs[0], cancellationToken);
            return (int)ExitCode.Success;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or InvalidDataException or ArgumentException)
        {
            string message = string.Format(CultureInfo.CurrentCulture, ExtensionResources.AgentTrxToolProjectionFailed, ex.Message);
            await outputDevice.DisplayAsync(this, new ErrorMessageOutputDeviceData(message), cancellationToken).ConfigureAwait(false);
            return (int)ExitCode.GenericFailure;
        }
    }
}

internal static class AgentTrxProjection
{
    private const int ExcerptByteLimit = 512;
    private const int DetailChunkByteLimit = 1024;
    private static readonly XNamespace TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    public static void Write(string inputPath, string outputPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string source = Path.GetFullPath(inputPath);
        string destination = Path.GetFullPath(outputPath);
        string directory = Path.GetDirectoryName(destination)!;
        string token = Guid.NewGuid().ToString("N");
        string detailPath = Path.Combine(directory, $".agent-trx-{token}.details.tmp");
        string outputTempPath = Path.Combine(directory, $".agent-trx-{token}.output.tmp");
        bool ownsDetails = false;
        bool ownsOutput = false;
        try
        {
            var failures = new List<Failure>();
            using (var details = new FileStream(detailPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                ownsDetails = true;
                (string reportOutcome, int resultCount) = ReadReport(source, details, failures, cancellationToken);

                byte[] provisional = BuildIndex(source, reportOutcome, resultCount, failures, 0, cancellationToken);
                byte[] index = BuildIndex(source, reportOutcome, resultCount, failures, provisional.Length, cancellationToken);
                if (index.Length != provisional.Length)
                {
                    throw new InvalidOperationException("The index length changed while computing byte offsets.");
                }

                cancellationToken.ThrowIfCancellationRequested();
                using var output = new FileStream(outputTempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                ownsOutput = true;
                output.Write(index, 0, index.Length);
                details.Position = 0;
                byte[] buffer = new byte[81920];
                int count;
                while ((count = details.Read(buffer, 0, buffer.Length)) != 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, count);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(outputTempPath, destination);
            ownsOutput = false;
        }
        finally
        {
            if (ownsDetails)
            {
                File.Delete(detailPath);
            }

            if (ownsOutput)
            {
                File.Delete(outputTempPath);
            }
        }
    }

    private static (string Outcome, int ResultCount) ReadReport(string source, Stream details, List<Failure> failures, CancellationToken cancellationToken)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var input = new CancellationAwareFileStream(source, cancellationToken);
        using var reader = XmlReader.Create(input, settings);
        if (reader.MoveToContent() != XmlNodeType.Element
            || reader.LocalName != "TestRun"
            || reader.NamespaceURI != TrxNamespace.NamespaceName)
        {
            throw new InvalidDataException("The input is not a TRX test run.");
        }

        int? resultCount = null;
        string? reportOutcome = null;
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.NodeType != XmlNodeType.Element || reader.Depth != 1 || reader.NamespaceURI != TrxNamespace.NamespaceName)
            {
                continue;
            }

            if (reader.LocalName == "Results")
            {
                if (resultCount is not null)
                {
                    throw new InvalidDataException("The TRX report contains multiple results sections.");
                }

                resultCount = ReadResults(reader, details, failures, cancellationToken);
            }
            else if (reader.LocalName == "ResultSummary")
            {
                reportOutcome = reader.GetAttribute("outcome");
                if (reportOutcome is null or { Length: 0 })
                {
                    throw new InvalidDataException("TRX element 'ResultSummary' is missing 'outcome'.");
                }
            }
        }

        return (reportOutcome ?? throw new InvalidDataException("The TRX report does not contain a result summary."),
            resultCount ?? throw new InvalidDataException("The TRX report does not contain results."));
    }

    private static int ReadResults(XmlReader parent, Stream details, List<Failure> failures, CancellationToken cancellationToken)
    {
        var executionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int resultCount = 0;
        using XmlReader reader = parent.ReadSubtree();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.NodeType != XmlNodeType.Element || reader.Depth != 1)
            {
                continue;
            }

            using XmlReader subtree = reader.ReadSubtree();
            var result = XElement.Load(subtree);
            if (result.Name != TrxNamespace + "UnitTestResult")
            {
                throw new InvalidDataException($"Unsupported TRX result element '{result.Name}'.");
            }

            if (result.Element(TrxNamespace + "InnerResults") is not null)
            {
                throw new InvalidDataException("Nested TRX results are not supported.");
            }

            string executionId = RequiredAttribute(result, "executionId");
            if (!executionIds.Add(executionId))
            {
                throw new InvalidDataException($"Duplicate TRX execution ID '{executionId}'.");
            }

            string testId = RequiredAttribute(result, "testId");
            string name = result.Attribute("testName")?.Value
                ?? throw new InvalidDataException("TRX element 'UnitTestResult' is missing 'testName'.");
            string outcome = RequiredAttribute(result, "outcome");
            resultCount++;
            if (!IsFailure(outcome))
            {
                continue;
            }

            XElement? output = result.Element(TrxNamespace + "Output");
            XElement? error = output?.Element(TrxNamespace + "ErrorInfo");
            string message = error?.Element(TrxNamespace + "Message")?.Value ?? string.Empty;
            string stack = error?.Element(TrxNamespace + "StackTrace")?.Value ?? string.Empty;
            string diagnostic = message.Length == 0 ? stack : stack.Length == 0 ? message : $"{message}\n{stack}";
            (string excerpt, int omittedBytes) = GetExcerpt(diagnostic);
            long relativeOffset = details.Position;
            WriteDetails(details, executionId, output, cancellationToken);
            failures.Add(new Failure(testId, executionId, name, outcome, excerpt, omittedBytes, relativeOffset, details.Position - relativeOffset));
        }

        return resultCount;
    }

    private static string RequiredAttribute(XElement element, string name)
        => element.Attribute(name)?.Value is { Length: > 0 } value
            ? value : throw new InvalidDataException($"TRX element '{element.Name.LocalName}' is missing '{name}'.");

    private static bool IsFailure(string outcome)
        => outcome switch
        {
            "Failed" or "Error" or "Timeout" or "Aborted" or "NotRunnable" or "Disconnected" => true,
            "Passed" or "NotExecuted" or "Inconclusive" or "Pending" or "Completed" or "Warning" or "InProgress" or "PassedButRunAborted" => false,
            _ => throw new InvalidDataException($"Unsupported TRX outcome '{outcome}'."),
        };

    private static (string Excerpt, int OmittedBytes) GetExcerpt(string diagnostic)
    {
        byte[] bytes = Utf8.GetBytes(diagnostic);
        int length = Math.Min(bytes.Length, ExcerptByteLimit);
        if (length < bytes.Length)
        {
            while (length > 0 && (bytes[length] & 0xC0) == 0x80)
            {
                length--;
            }
        }

        return (Utf8.GetString(bytes, 0, length), bytes.Length - length);
    }

    private static void WriteDetails(Stream stream, string executionId, XElement? output, CancellationToken cancellationToken)
    {
        byte[]? bytes = output is null ? null : Utf8.GetBytes(output.ToString(SaveOptions.DisableFormatting));
        int position = 0;
        int part = 0;
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            int length = bytes is null ? 0 : Math.Min(DetailChunkByteLimit, bytes.Length - position);
            if (bytes is not null && position + length < bytes.Length)
            {
                while ((bytes[position + length] & 0xC0) == 0x80)
                {
                    length--;
                }
            }

            string? chunk = bytes is null ? null : Utf8.GetString(bytes, position, length);
            position += length;
            bool last = bytes is null || position == bytes.Length;
            WriteLine(stream, writer =>
            {
                writer.WriteString("kind", "detail");
                writer.WriteString("executionId", executionId);
                writer.WriteNumber("part", part);
                writer.WriteBoolean("last", last);
                writer.WriteString("trxOutputXml", chunk);
            });
            part++;
        }
        while (bytes is not null && position < bytes.Length);
    }

    private static byte[] BuildIndex(string source, string reportOutcome, int resultCount, List<Failure> failures, long detailsOffset, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        WriteLine(buffer, writer =>
        {
            writer.WriteString("kind", "header");
            writer.WriteNumber("version", 1);
            writer.WriteString("source", source);
            writer.WriteString("reportOutcome", reportOutcome);
            writer.WriteString("completeness", "unknown");
            writer.WriteString("diagnosticRetention", "unknown");
            writer.WriteString("identityKind", "trx-testId-and-executionId");
            writer.WriteNumber("resultCount", resultCount);
            writer.WriteNumber("failureCount", failures.Count);
            writer.WriteNumber("excerptByteLimit", ExcerptByteLimit);
            writer.WriteNumber("detailChunkByteLimit", DetailChunkByteLimit);
            writer.WriteString("detailsOffset", FormatOffset(detailsOffset));
        });

        foreach (Failure failure in failures)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WriteLine(buffer, writer =>
            {
                writer.WriteString("kind", "failure");
                writer.WriteString("testId", failure.TestId);
                writer.WriteString("executionId", failure.ExecutionId);
                writer.WriteString("name", failure.Name);
                writer.WriteString("outcome", failure.Outcome);
                writer.WriteString("excerpt", failure.Excerpt);
                writer.WriteNumber("omittedBytes", failure.OmittedBytes);
                writer.WriteString("offset", FormatOffset(detailsOffset + failure.RelativeOffset));
                writer.WriteNumber("length", failure.Length);
            });
        }

        return buffer.ToArray();
    }

    private static void WriteLine(Stream stream, Action<JsonStringWriter> writeFields)
    {
        var writer = new JsonStringWriter();
        writer.WriteStartObject();
        writeFields(writer);
        writer.WriteEndObject();
        byte[] bytes = Utf8.GetBytes(writer.ToString().Replace("\n", string.Empty));
        stream.Write(bytes, 0, bytes.Length);

        stream.WriteByte((byte)'\n');
    }

    private static string FormatOffset(long value) => value.ToString("D20", CultureInfo.InvariantCulture);

    private sealed class CancellationAwareFileStream(string path, CancellationToken cancellationToken)
        : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return base.Read(buffer, offset, count);
        }

#if NETCOREAPP
        public override int Read(Span<byte> buffer)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return base.Read(buffer);
        }
#endif
    }

    private sealed record Failure(
        string TestId,
        string ExecutionId,
        string Name,
        string Outcome,
        string Excerpt,
        int OmittedBytes,
        long RelativeOffset,
        long Length);
}
