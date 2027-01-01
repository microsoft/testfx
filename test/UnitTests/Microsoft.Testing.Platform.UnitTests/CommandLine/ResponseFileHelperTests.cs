// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Resources;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
public sealed class ResponseFileHelperTests
{
    // TryReadResponseFile tests
    [TestMethod]
    public void TryReadResponseFile_FileNotFound_ReturnsFalseAndAddsError()
    {
        // Guarantee the path does not exist (avoid collisions / leftover temp files).
        string path = Path.GetTempFileName();
        File.Delete(path);
        Assert.FileDoesNotExist(path);

        var errors = new List<string>();

        bool result = ResponseFileHelper.TryReadResponseFile(path, errors, out string[]? args);

        Assert.IsFalse(result);
        Assert.IsNull(args);
        Assert.HasCount(1, errors);
        Assert.Contains(path, errors[0]);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void TryReadResponseFile_FileLocked_ReturnsFalseAndAddsError()
    {
        // File locking semantics differ across platforms; FileShare.None is only honored on Windows
        // in a way that reliably triggers IOException during File.ReadAllLines.
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "--verbose");

            // Hold the file open exclusively so the read inside TryReadResponseFile fails with IOException.
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var errors = new List<string>();

                bool result = ResponseFileHelper.TryReadResponseFile(path, errors, out string[]? args);

                Assert.IsFalse(result);
                Assert.IsNull(args);
                Assert.HasCount(1, errors);
                Assert.Contains(path, errors[0]);

                // The error must retain the full exception detail (type name, message, and stack trace via
                // ToString()), not just the exception Message, so the failure stays diagnosable.
                Assert.Contains(nameof(IOException), errors[0]);
                Assert.Contains(nameof(ResponseFileHelper.TryReadResponseFile), errors[0]);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void TryReadResponseFile_ValidFile_ReturnsTrueWithArguments()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["--verbose", "--filter TestClass1"]);
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(path, errors, out string[]? args);

            Assert.IsTrue(result);
            Assert.IsEmpty(errors);
            Assert.IsNotNull(args);
            Assert.HasCount(3, args);
            Assert.AreEqual("--verbose", args[0]);
            Assert.AreEqual("--filter", args[1]);
            Assert.AreEqual("TestClass1", args[2]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void TryReadResponseFile_FileWithComments_CommentsAreSkipped()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["# this is a comment", "--verbose", "# another comment"]);
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(path, errors, out string[]? args);

            Assert.IsTrue(result);
            Assert.IsEmpty(errors);
            Assert.IsNotNull(args);
            Assert.HasCount(1, args);
            Assert.AreEqual("--verbose", args[0]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void TryReadResponseFile_FileWithBlankLines_BlankLinesAreSkipped()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, [string.Empty, "--opt", "   ", "--flag"]);
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(path, errors, out string[]? args);

            Assert.IsTrue(result);
            Assert.IsEmpty(errors);
            Assert.IsNotNull(args);
            Assert.HasCount(2, args);
            Assert.AreEqual("--opt", args[0]);
            Assert.AreEqual("--flag", args[1]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void TryReadResponseFile_FileWithQuotedArguments_QuotesAreStripped()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["--filter \"FullyQualifiedName~My.Namespace\""]);
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(path, errors, out string[]? args);

            Assert.IsTrue(result);
            Assert.IsEmpty(errors);
            Assert.IsNotNull(args);
            Assert.HasCount(2, args);
            Assert.AreEqual("--filter", args[0]);
            Assert.AreEqual("FullyQualifiedName~My.Namespace", args[1]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void TryReadResponseFile_FileWithUnclosedQuote_ReturnsFalseAndAddsError()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["--verbose", "--filter \"FullyQualifiedName~My.Namespace"]);
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(path, errors, out string[]? args);

            Assert.IsFalse(result);
            Assert.IsNull(args);
            Assert.HasCount(1, errors);
            Assert.Contains(path, errors[0]);
            // The unclosed-quote diagnostic is interpolated with the offending line number,
            // so the message — whatever its localized wording — must contain "2".
            Assert.Contains("2", errors[0]);

            // The error must retain the full exception detail (type name and stack trace via ToString()), not
            // just the exception Message, consistent with the IOException branch.
            Assert.Contains(nameof(FormatException), errors[0]);
            Assert.Contains(nameof(ResponseFileHelper.TryReadResponseFile), errors[0]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void TryReadResponseFile_EmptyFile_ReturnsTrueWithEmptyArray()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, string.Empty);
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(path, errors, out string[]? args);

            Assert.IsTrue(result);
            Assert.IsEmpty(errors);
            Assert.IsNotNull(args);
            Assert.IsEmpty(args);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void TryReadResponseFile_MissingNestedFile_ReportsRedactedNestedPath()
    {
        string outerPath = Path.GetTempFileName();
        string sensitiveNestedPath = $"{Guid.NewGuid():N}-sensitive-missing.rsp";
        try
        {
            File.WriteAllText(
                outerPath,
                $"--{PlatformCommandLineProvider.DotNetTestHttpTokenOptionKey}{Environment.NewLine}@{sensitiveNestedPath}");
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(outerPath, errors, out string[]? args);

            Assert.IsFalse(result);
            Assert.IsNull(args);
            Assert.HasCount(1, errors);
            Assert.Contains("***REDACTED***", errors[0]);
            Assert.DoesNotContain(sensitiveNestedPath, errors[0]);
            Assert.DoesNotContain(outerPath, errors[0]);
        }
        finally
        {
            File.Delete(outerPath);
        }
    }

    [TestMethod]
    public void TryReadResponseFile_MissingNestedFile_ReportsNestedPath()
    {
        string outerPath = Path.GetTempFileName();
        string nestedPath = $"{Guid.NewGuid():N}-missing.rsp";
        try
        {
            File.WriteAllText(outerPath, $"@{nestedPath}");
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(outerPath, errors, out string[]? args);

            Assert.IsFalse(result);
            Assert.IsNull(args);
            Assert.HasCount(1, errors);
            Assert.Contains(nestedPath, errors[0]);
            Assert.DoesNotContain(outerPath, errors[0]);
        }
        finally
        {
            File.Delete(outerPath);
        }
    }

    [TestMethod]
    public void TryReadResponseFile_MissingNestedFileBelowRedactedFile_InheritsRedaction()
    {
        string outerPath = Path.GetTempFileName();
        string middlePath = Path.GetTempFileName();
        string sensitiveNestedPath = $"{Guid.NewGuid():N}-sensitive-missing.rsp";
        try
        {
            File.WriteAllText(middlePath, $"@{sensitiveNestedPath}");
            File.WriteAllText(
                outerPath,
                $"--{PlatformCommandLineProvider.DotNetTestHttpTokenOptionKey}{Environment.NewLine}@{middlePath}");
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(outerPath, errors, out string[]? args);

            Assert.IsFalse(result);
            Assert.IsNull(args);
            Assert.HasCount(1, errors);
            Assert.Contains("***REDACTED***", errors[0]);
            Assert.DoesNotContain(sensitiveNestedPath, errors[0]);
            Assert.DoesNotContain(middlePath, errors[0]);
            Assert.DoesNotContain(outerPath, errors[0]);
        }
        finally
        {
            File.Delete(middlePath);
            File.Delete(outerPath);
        }
    }

    [TestMethod]
    public void TryReadResponseFile_MalformedNestedFile_ReportsRedactedNestedPathWithoutDetails()
    {
        string outerPath = Path.GetTempFileName();
        string sensitiveNestedPath = Path.GetTempFileName();
        try
        {
            File.WriteAllText(sensitiveNestedPath, "--filter \"unclosed");
            File.WriteAllText(
                outerPath,
                $"--{PlatformCommandLineProvider.DotNetTestHttpTokenOptionKey}{Environment.NewLine}@{sensitiveNestedPath}");
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(outerPath, errors, out string[]? args);

            Assert.IsFalse(result);
            Assert.IsNull(args);
            Assert.HasCount(1, errors);
            Assert.Contains("***REDACTED***", errors[0]);
            Assert.Contains(nameof(FormatException), errors[0]);
            Assert.DoesNotContain(sensitiveNestedPath, errors[0]);
            Assert.DoesNotContain(outerPath, errors[0]);
            Assert.DoesNotContain(nameof(ResponseFileHelper.TryReadResponseFile), errors[0]);
        }
        finally
        {
            File.Delete(sensitiveNestedPath);
            File.Delete(outerPath);
        }
    }

    [TestMethod]
    public void TryReadResponseFile_MalformedNestedFile_ReportsNestedPathWithDetails()
    {
        string outerPath = Path.GetTempFileName();
        string nestedPath = Path.GetTempFileName();
        try
        {
            File.WriteAllText(nestedPath, "--filter \"unclosed");
            File.WriteAllText(outerPath, $"@{nestedPath}");
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(outerPath, errors, out string[]? args);

            Assert.IsFalse(result);
            Assert.IsNull(args);
            Assert.HasCount(1, errors);
            Assert.Contains(nestedPath, errors[0]);
            Assert.DoesNotContain(outerPath, errors[0]);
            Assert.Contains(nameof(FormatException), errors[0]);
            Assert.Contains(nameof(ResponseFileHelper.TryReadResponseFile), errors[0]);
        }
        finally
        {
            File.Delete(nestedPath);
            File.Delete(outerPath);
        }
    }

    [TestMethod]
    public void SplitCommandLine_EmptyString_ReturnsEmpty()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine(string.Empty)];

        Assert.IsEmpty(result);
    }

    [TestMethod]
    public void SplitCommandLine_WhitespaceOnly_ReturnsEmpty()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("   \t  ")];

        Assert.IsEmpty(result);
    }

    [TestMethod]
    public void SplitCommandLine_NullInput_ThrowsNullReferenceException()
        => Assert.Throws<NullReferenceException>(() => ResponseFileHelper.SplitCommandLine(null!).ToArray());

    [TestMethod]
    public void SplitCommandLine_SingleToken_ReturnsSingleElement()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("hello")];

        Assert.HasCount(1, result);
        Assert.AreEqual("hello", result[0]);
    }

    [TestMethod]
    public void SplitCommandLine_MultipleTokens_ReturnsAllElements()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("one two three")];

        Assert.HasCount(3, result);
        Assert.AreEqual("one", result[0]);
        Assert.AreEqual("two", result[1]);
        Assert.AreEqual("three", result[2]);
    }

    [TestMethod]
    public void SplitCommandLine_LeadingAndTrailingWhitespace_IsIgnored()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("  hello world  ")];

        Assert.HasCount(2, result);
        Assert.AreEqual("hello", result[0]);
        Assert.AreEqual("world", result[1]);
    }

    [TestMethod]
    public void SplitCommandLine_MultipleSpacesBetweenTokens_TokensSplitCorrectly()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("a   b")];

        Assert.HasCount(2, result);
        Assert.AreEqual("a", result[0]);
        Assert.AreEqual("b", result[1]);
    }

    [TestMethod]
    public void SplitCommandLine_QuotedStringWithSpace_ReturnsSingleToken()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("\"hello world\"")];

        Assert.HasCount(1, result);
        Assert.AreEqual("hello world", result[0]);
    }

    [TestMethod]
    public void SplitCommandLine_QuotedAndUnquotedTokens_SplitsCorrectly()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("--opt \"some value\" other")];

        Assert.HasCount(3, result);
        Assert.AreEqual("--opt", result[0]);
        Assert.AreEqual("some value", result[1]);
        Assert.AreEqual("other", result[2]);
    }

    [TestMethod]
    public void SplitCommandLine_MultipleQuotedTokens_EachUnquotedSeparately()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("\"foo bar\" \"baz qux\"")];

        Assert.HasCount(2, result);
        Assert.AreEqual("foo bar", result[0]);
        Assert.AreEqual("baz qux", result[1]);
    }

    [TestMethod]
    public void SplitCommandLine_OptionWithArgument_ReturnsSeparateTokens()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("--filter TestClass1")];

        Assert.HasCount(2, result);
        Assert.AreEqual("--filter", result[0]);
        Assert.AreEqual("TestClass1", result[1]);
    }

    [TestMethod]
    public void SplitCommandLine_DashPrefixedOptions_PreserveDashes()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("--timeout 30 -v")];

        Assert.HasCount(3, result);
        Assert.AreEqual("--timeout", result[0]);
        Assert.AreEqual("30", result[1]);
        Assert.AreEqual("-v", result[2]);
    }

    [TestMethod]
    public void SplitCommandLine_QuotedStringContainingMultipleSpaces_PreservesInternalSpaces()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("\"a  b  c\"")];

        Assert.HasCount(1, result);
        Assert.AreEqual("a  b  c", result[0]);
    }

    [TestMethod]
    public void SplitCommandLine_UnclosedQuote_ThrowsFormatException()
        => Assert.Throws<FormatException>(() => ResponseFileHelper.SplitCommandLine("\"hello world").ToArray());

    [TestMethod]
    public void SplitCommandLine_TabSeparatedTokens_SplitsOnTab()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("one\ttwo")];

        Assert.HasCount(2, result);
        Assert.AreEqual("one", result[0]);
        Assert.AreEqual("two", result[1]);
    }

    [TestMethod]
    [DataRow("\"a\"b", "ab")]
    [DataRow("\"C:\\Program Files\"\\foo.dll", @"C:\Program Files\foo.dll")]
    [DataRow("\"a\"\"b\"", "ab")]
    [DataRow("\"\"a", "a")]
    [DataRow("\"\"", "")]
    public void SplitCommandLine_QuotedPrefix_ContinuesUntilWhitespace(string token, string expected)
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine($"{token} next")];

        Assert.AreSequenceEqual([expected, "next"], result);
    }

    [TestMethod]
    public void SplitCommandLine_QuoteInsideWord_KeepsWhitespaceInsideQuotedSection()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("ab\"c d\"e f")];

        Assert.AreSequenceEqual(["abc de", "f"], result);
    }

    [TestMethod]
    public void TryReadResponseFile_UnclosedQuote_ReportsExactLineNumber()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["--verbose", "--other", "--filter \"unclosed"]);
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(path, errors, out string[]? args);

            Assert.IsFalse(result);
            Assert.IsNull(args);
            Assert.HasCount(1, errors);
            Assert.Contains(string.Format(CultureInfo.InvariantCulture, PlatformResources.GetResourceString("CommandLineParserUnclosedQuoteInResponseFile"), 3), errors[0]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void TryReadResponseFile_FileIncludingItself_ReportsRecursion()
    {
        string path = Path.Combine(Path.GetTempPath(), $"self {Guid.NewGuid():N}.rsp");
        try
        {
            File.WriteAllText(path, $"\"@{path}\"");
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(path, errors, out string[]? args);

            Assert.IsFalse(result);
            Assert.IsNull(args);
            Assert.HasCount(1, errors);
            Assert.Contains(PlatformResources.CommandLineParserRecursiveResponseFile, errors[0]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void TryReadResponseFile_SameNestedFileIncludedTwice_IsNotRecursionAndIsExpandedTwice()
    {
        string outerPath = Path.GetTempFileName();
        string nestedPath = Path.Combine(Path.GetTempPath(), $"nested {Guid.NewGuid():N}.rsp");
        try
        {
            File.WriteAllText(nestedPath, "--nested c");
            string include = $"\"@{nestedPath}\"";
            File.WriteAllLines(outerPath, [include, "--between", include]);
            var errors = new List<string>();

            bool result = ResponseFileHelper.TryReadResponseFile(outerPath, errors, out string[]? args);

            Assert.IsTrue(result);
            Assert.IsEmpty(errors);
            Assert.IsNotNull(args);
            Assert.AreSequenceEqual(["--nested", "c", "--between", "--nested", "c"], args);
        }
        finally
        {
            File.Delete(nestedPath);
            File.Delete(outerPath);
        }
    }

    [TestMethod]
    public void SplitCommandLine_RealWorldResponseFileLine_ParsesCorrectly()
    {
        string[] result = [.. ResponseFileHelper.SplitCommandLine("--filter \"FullyQualifiedName~MyNamespace.MyClass\" --timeout 60")];

        Assert.HasCount(4, result);
        Assert.AreEqual("--filter", result[0]);
        Assert.AreEqual("FullyQualifiedName~MyNamespace.MyClass", result[1]);
        Assert.AreEqual("--timeout", result[2]);
        Assert.AreEqual("60", result[3]);
    }
}
