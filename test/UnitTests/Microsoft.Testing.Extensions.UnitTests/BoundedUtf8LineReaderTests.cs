// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class BoundedUtf8LineReaderTests
{
    private const string LineResultName = "Line";
    private const string EndResultName = "End";
    private const string LimitExceededResultName = "LimitExceeded";

    // Each engine compiles its own copy of this internal type; test each copy against
    // the same independent expectations rather than exercising only one assembly.
    public static IEnumerable<object[]> ReportEngines()
    {
        yield return [typeof(CtrfReportExtensions)];
        yield return [typeof(JUnitReportExtensions)];
        yield return [typeof(HtmlReportExtensions)];
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_EmptyStream_ReturnsEnd(Type reportEngine)
    {
        using var stream = new MemoryStream();
        object reader = CreateReader(reportEngine, stream, maxBytes: 1024, maxLineBytes: 1024, maxLineChars: 1024);

        (string result, string? line) = ReadLine(reader);

        Assert.AreEqual(EndResultName, result);
        Assert.IsNull(line);
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_EmptyLine_ReturnsLineThenEnd(Type reportEngine)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("\n"));
        object reader = CreateReader(reportEngine, stream, maxBytes: 1024, maxLineBytes: 1024, maxLineChars: 1024);

        (string firstResult, string? firstLine) = ReadLine(reader);
        (string secondResult, string? secondLine) = ReadLine(reader);

        Assert.AreEqual(LineResultName, firstResult);
        Assert.AreEqual(string.Empty, firstLine);
        Assert.AreEqual(EndResultName, secondResult);
        Assert.IsNull(secondLine);
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_SingleLineWithoutTrailingNewline_ReturnsLineAtEndOfStream(Type reportEngine)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("hello world"));
        object reader = CreateReader(reportEngine, stream, maxBytes: 1024, maxLineBytes: 1024, maxLineChars: 1024);

        (string result, string? line) = ReadLine(reader);

        Assert.AreEqual(LineResultName, result);
        Assert.AreEqual("hello world", line);

        (string secondResult, string? secondLine) = ReadLine(reader);
        Assert.AreEqual(EndResultName, secondResult);
        Assert.IsNull(secondLine);
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_LineFeedTerminator_SplitsLinesCorrectly(Type reportEngine)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("first\nsecond\n"));
        object reader = CreateReader(reportEngine, stream, maxBytes: 1024, maxLineBytes: 1024, maxLineChars: 1024);

        (string firstResult, string? firstLine) = ReadLine(reader);
        (string secondResult, string? secondLine) = ReadLine(reader);
        (string thirdResult, string? thirdLine) = ReadLine(reader);

        Assert.AreEqual(LineResultName, firstResult);
        Assert.AreEqual("first", firstLine);
        Assert.AreEqual(LineResultName, secondResult);
        Assert.AreEqual("second", secondLine);
        Assert.AreEqual(EndResultName, thirdResult);
        Assert.IsNull(thirdLine);
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_CarriageReturnLineFeedTerminator_StripsCarriageReturn(Type reportEngine)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("first\r\nsecond\r\n"));
        object reader = CreateReader(reportEngine, stream, maxBytes: 1024, maxLineBytes: 1024, maxLineChars: 1024);

        (string firstResult, string? firstLine) = ReadLine(reader);
        (string secondResult, string? secondLine) = ReadLine(reader);

        Assert.AreEqual(LineResultName, firstResult);
        Assert.AreEqual("first", firstLine);
        Assert.AreEqual(LineResultName, secondResult);
        Assert.AreEqual("second", secondLine);
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_CarriageReturnLineFeedAtExactCharBudget_ReturnsLine(Type reportEngine)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("abcd\r\n"));
        object reader = CreateReader(reportEngine, stream, maxBytes: 6, maxLineBytes: 5, maxLineChars: 4);

        (string result, string? line) = ReadLine(reader);

        Assert.AreEqual(LineResultName, result);
        Assert.AreEqual("abcd", line);
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_LoneCarriageReturnNotFollowedByLineFeed_IsKeptAsPartOfLine(Type reportEngine)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("abc\rdef"));
        object reader = CreateReader(reportEngine, stream, maxBytes: 1024, maxLineBytes: 1024, maxLineChars: 1024);

        (string result, string? line) = ReadLine(reader);

        Assert.AreEqual(LineResultName, result);
        Assert.AreEqual("abc\rdef", line);
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_MultiByteUtf8Characters_DecodesCorrectly(Type reportEngine)
    {
        // "café" (accented 'é' is 2 UTF-8 bytes) followed by a surrogate-pair emoji (4 UTF-8 bytes).
        string expected = "café\U0001F600";
        int encodedByteCount = Encoding.UTF8.GetByteCount(expected);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(expected + "\n"));
        object reader = CreateReader(
            reportEngine,
            stream,
            maxBytes: encodedByteCount + 1,
            maxLineBytes: encodedByteCount,
            maxLineChars: expected.Length);

        (string result, string? line) = ReadLine(reader);

        Assert.AreEqual(LineResultName, result);
        Assert.AreEqual(expected, line);
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_TotalBytesBudgetExceeded_ReturnsLimitExceeded(Type reportEngine)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("first\nsecond\n"));
        object reader = CreateReader(reportEngine, stream, maxBytes: 8, maxLineBytes: 1024, maxLineChars: 1024);

        (string firstResult, string? firstLine) = ReadLine(reader);
        (string secondResult, string? secondLine) = ReadLine(reader);

        Assert.AreEqual(LineResultName, firstResult);
        Assert.AreEqual("first", firstLine);
        Assert.AreEqual(LimitExceededResultName, secondResult);
        Assert.IsNull(secondLine);
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_TotalBytesAtExactBudget_ReturnsLine(Type reportEngine)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("first\n"));
        object reader = CreateReader(reportEngine, stream, maxBytes: 6, maxLineBytes: 1024, maxLineChars: 1024);

        (string result, string? line) = ReadLine(reader);

        Assert.AreEqual(LineResultName, result);
        Assert.AreEqual("first", line);
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_PerLineBytesBudgetExceeded_ReturnsLimitExceeded(Type reportEngine)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("abcde\n"));
        object reader = CreateReader(reportEngine, stream, maxBytes: 1024, maxLineBytes: 4, maxLineChars: 1024);

        (string result, string? line) = ReadLine(reader);

        Assert.AreEqual(LimitExceededResultName, result);
        Assert.IsNull(line);
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_DecodedCharBudgetExceeded_ReturnsLimitExceeded(Type reportEngine)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("abcde\n"));
        object reader = CreateReader(reportEngine, stream, maxBytes: 1024, maxLineBytes: 1024, maxLineChars: 4);

        (string result, string? line) = ReadLine(reader);

        Assert.AreEqual(LimitExceededResultName, result);
        Assert.IsNull(line);
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_MultipleLinesAcrossInternalReadBufferBoundary_ReadsAllLinesCorrectly(Type reportEngine)
    {
        // The internal read buffer is 8192 bytes; build enough lines to cross that boundary
        // more than once, then verify every line round-trips correctly and in order.
        var expectedLines = new List<string>();
        var builder = new StringBuilder();
        for (int i = 0; i < 2000; i++)
        {
            string currentLine = $"line-{i:D4}";
            expectedLines.Add(currentLine);
            builder.Append(currentLine).Append('\n');
        }

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(builder.ToString()));
        object reader = CreateReader(reportEngine, stream, maxBytes: long.MaxValue, maxLineBytes: 1024, maxLineChars: 1024);

        foreach (string expectedLine in expectedLines)
        {
            (string result, string? line) = ReadLine(reader);
            Assert.AreEqual(LineResultName, result);
            Assert.AreEqual(expectedLine, line);
        }

        (string finalResult, string? finalLine) = ReadLine(reader);
        Assert.AreEqual(EndResultName, finalResult);
        Assert.IsNull(finalLine);
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_UnterminatedLineAtExactBudgets_ReturnsLineThenEnd(Type reportEngine)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("abcd"));
        object reader = CreateReader(reportEngine, stream, maxBytes: 4, maxLineBytes: 4, maxLineChars: 4);

        Assert.AreEqual((LineResultName, "abcd"), ReadLine(reader));
        Assert.AreEqual((EndResultName, null), ReadLine(reader));
    }

    [TestMethod]
    [DynamicData(nameof(ReportEngines))]
    public void ReadLine_ShortReadsAcrossUtf8AndCrLfBoundaries_PreservesCompleteLines(Type reportEngine)
    {
        string expected = new string('a', 8192) + "\u00e9\U0001F600";
        using var stream = new ShortReadStream(Encoding.UTF8.GetBytes(expected + "\r\nnext\n"));
        object reader = CreateReader(reportEngine, stream, maxBytes: long.MaxValue, maxLineBytes: 16384, maxLineChars: 16384);

        Assert.AreEqual((LineResultName, expected), ReadLine(reader));
        Assert.AreEqual((LineResultName, "next"), ReadLine(reader));
        Assert.AreEqual((EndResultName, null), ReadLine(reader));
    }

    private static object CreateReader(Type reportEngine, Stream stream, long maxBytes, int maxLineBytes, int maxLineChars)
    {
        Type readerType = reportEngine.Assembly.GetType("Microsoft.Testing.Extensions.BoundedUtf8LineReader")
            ?? throw new InvalidOperationException($"Could not find BoundedUtf8LineReader in {reportEngine.Assembly.FullName}.");
        ConstructorInfo constructor = readerType.GetConstructor([typeof(Stream), typeof(long), typeof(int), typeof(int)])
            ?? throw new InvalidOperationException("Could not resolve BoundedUtf8LineReader constructor.");

        return constructor.Invoke([stream, maxBytes, maxLineBytes, maxLineChars]);
    }

    private static (string Result, string? Line) ReadLine(object reader)
    {
        object?[] parameters = [null];
        MethodInfo readLineMethod = reader.GetType().GetMethod("ReadLine")
            ?? throw new InvalidOperationException("Could not resolve BoundedUtf8LineReader.ReadLine.");
        object result = readLineMethod.Invoke(reader, parameters)!;
        return (result.ToString()!, (string?)parameters[0]);
    }

    private sealed class ShortReadStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override int Read(byte[] buffer, int offset, int count)
            => base.Read(buffer, offset, Math.Min(count, 3));
    }
}
