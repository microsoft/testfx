// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions.CommandLine;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Resources;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
public sealed class CommandLineTests
{
    // The test method ParserTests is parameterized and one of the parameter needs to be CommandLineParseResult.
    // The test method has to be public to be run, but CommandLineParseResult is internal.
    // So, we introduce this wrapper to be used instead so that the test method can be made public.
    public sealed class CommandLineParseResultWrapper
    {
        internal CommandLineParseResultWrapper(string? toolName, IReadOnlyList<CommandLineParseOption> options, IReadOnlyList<string> errors)
            => Result = new CommandLineParseResult(toolName, options, errors);

        internal CommandLineParseResult Result { get; }
    }

    [TestMethod]
    [DynamicData(nameof(ParserTestsData), DynamicDataDisplayName = nameof(ParserTestDataFormat))]
    public void ParserTests(int testNum, string[] args, (string RspFileName, string RspFileContent)[]? rspFiles, CommandLineParseResultWrapper parseResultWrapper)
    {
        string directory = CreateResponseFileDirectory();
        try
        {
            Dictionary<string, string> responseFilePaths = [];
            foreach ((string rspFileName, _) in rspFiles ?? [])
            {
                responseFilePaths[rspFileName] = Path.Combine(directory, rspFileName);
            }

            foreach ((string rspFileName, string rspFileContent) in rspFiles ?? [])
            {
                IEnumerable<string> lines = rspFileContent
                    .Split(["\r\n", "\n"], StringSplitOptions.None)
                    .Select(line => ResolveResponseFileReference(line, responseFilePaths, quote: true));
                File.WriteAllText(responseFilePaths[rspFileName], string.Join(Environment.NewLine, lines));
            }

            string[] resolvedArgs = [.. args.Select(arg => ResolveResponseFileReference(arg, responseFilePaths, quote: false))];
            CommandLineParseResult result = CommandLineParser.Parse(resolvedArgs, new SystemEnvironment());
            Assert.AreEqual(parseResultWrapper.Result, result, $"Test num '{testNum}' failed");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void Parser_NestedResponseFiles_ProvidesExpandedArgumentsForProcessRelaunch()
    {
        string directory = CreateResponseFileDirectory();
        string outerResponseFile = Path.Combine(directory, "outer.rsp");
        string nestedResponseFile = Path.Combine(directory, "nested.rsp");

        try
        {
            File.WriteAllText(outerResponseFile, $"--inside b{Environment.NewLine}\"@{nestedResponseFile}\"");
            File.WriteAllText(nestedResponseFile, "--nested c");

            CommandLineParseResult result = CommandLineParser.Parse(
                ["--before", "a", $"@{outerResponseFile}", "--after", "d"],
                new SystemEnvironment());

            Assert.AreSequenceEqual(
                ["--before", "a", "--inside", "b", "--nested", "c", "--after", "d"],
                result.ExpandedArguments);
            Assert.Contains($"@{outerResponseFile}", result.CommandLine);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void Parser_RecursiveResponseFile_ReturnsError()
    {
        string directory = CreateResponseFileDirectory();
        string responseFile = Path.Combine(directory, "recursive.rsp");

        try
        {
            File.WriteAllText(responseFile, $"\"@{responseFile}\"");

            CommandLineParseResult result = CommandLineParser.Parse([$"@{responseFile}"], new SystemEnvironment());

            Assert.IsTrue(result.HasError);
            Assert.Contains(PlatformResources.CommandLineParserRecursiveResponseFile, result.Errors[0]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    [DataRow("-")]
    [DataRow("--")]
    public void Parser_DashOnlyArgumentAfterOption_IsAnArgumentNotAnOption(string argument)
    {
        CommandLineParseResult result = CommandLineParser.Parse(["--option1", argument], new SystemEnvironment());

        Assert.AreEqual(new CommandLineParseResult(null, [new CommandLineParseOption("option1", [argument])], []), result);
    }

    [TestMethod]
    [DataRow("'abc", "'abc")]
    [DataRow("abc'", "abc'")]
    [DataRow("'abc'", "abc")]
    [DataRow("\"abc", "\"abc")]
    [DataRow("abc\"", "abc\"")]
    [DataRow("\"abc\"", "abc")]
    [DataRow("\"a\\`b\"", "a`b")]
    [DataRow("\"a\\\\$b\"", @"a\$b")]
    [DataRow("\"\\\\`\"", @"\`")]
    [DataRow("\"\\\\\\\\$\"", @"\\$")]
    [DataRow("\"\\q\\$\"", @"\q$")]
    [DataRow("'", "'")]
    [DataRow("\"", "\"")]
    [DataRow("''", "")]
    [DataRow("\"\"", "")]
    public void Parser_QuotesAreOnlyStrippedWhenBothEndsAreQuoted(string argument, string expected)
    {
        CommandLineParseResult result = CommandLineParser.Parse(["--option1", argument], new SystemEnvironment());

        Assert.AreEqual(new CommandLineParseResult(null, [new CommandLineParseOption("option1", [expected])], []), result);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Parser_EmptyResponseFilePath_ReturnsError(bool nested)
    {
        string? path = nested ? Path.GetTempFileName() : null;
        try
        {
            if (path is not null)
            {
                File.WriteAllText(path, "@");
            }

            CommandLineParseResult result = CommandLineParser.Parse([$"@{path}"], new SystemEnvironment());

            Assert.AreEqual("The response file '' was not found", Assert.ContainsSingle(result.Errors));
        }
        finally
        {
            if (path is not null)
            {
                File.Delete(path);
            }
        }
    }

    [TestMethod]
    public void Parser_MissingResponseFileAfterSensitiveOption_DoesNotLeakItsPath()
    {
        string missing = $"{Guid.NewGuid():N}-missing.rsp";

        CommandLineParseResult result = CommandLineParser.Parse(
            [$"--{PlatformCommandLineProvider.DotNetTestHttpTokenOptionKey}", $"@{missing}"],
            new SystemEnvironment());

        Assert.IsTrue(result.HasError);
        Assert.Contains("***REDACTED***", result.Errors[0]);
        Assert.DoesNotContain(missing, result.Errors[0]);
    }

    [TestMethod]
    public void Parser_MissingResponseFile_ReportsItsPathWithoutAtSign()
    {
        string missing = $"{Guid.NewGuid():N}-missing.rsp";

        CommandLineParseResult result = CommandLineParser.Parse(["--option1", $"@{missing}"], new SystemEnvironment());

        Assert.IsTrue(result.HasError);
        Assert.Contains(missing, result.Errors[0]);
        Assert.DoesNotContain($"@{missing}", result.Errors[0]);
    }

    // MSTest uses the test application directory as the working directory, which can be read-only
    // (for example, in a Bazel sandbox), so response files live in a unique temporary directory.
    private static string CreateResponseFileDirectory()
        => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;

    private static string ResolveResponseFileReference(string argument, Dictionary<string, string> responseFilePaths, bool quote)
        => argument.StartsWith("@", StringComparison.Ordinal) && responseFilePaths.TryGetValue(argument[1..], out string? path)
            ? quote ? $"\"@{path}\"" : $"@{path}"
            : argument;

    public static string ParserTestDataFormat(MethodInfo methodInfo, object?[]? data)
    {
        (int testNum, string[] args, (string RspFileName, string RspFileContent)[]? rspFiles, CommandLineParseResultWrapper parseResult) = ((int)data![0]!, (string[])data[1]!, ((string, string)[])data[2]!, (CommandLineParseResultWrapper)data[3]!);

        return testNum == 13
            ? $"\"--option1\", $@\" \"\" \\{{Environment.NewLine}} \"\" \" {testNum}"
            : $"{args.Aggregate((a, b) => $"{a} {b}")} {testNum}";
    }

    internal static IEnumerable<(int TestNum, string[] Args, (string RspFileName, string RspFileContent)[]? RspFiles, CommandLineParseResultWrapper ParseResult)> ParserTestsData()
    {
        yield return (1, ["--option1", "a"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a"]) }.ToArray(), []));
        yield return (2, ["--option1", "a", "b"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a", "b"]) }.ToArray(), []));
        yield return (3, ["-option1", "a"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a"]) }.ToArray(), []));
        yield return (4, ["--option1", "a", "-option2", "c"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption>
        {
            new("option1", ["a"]),
            new("option2", ["c"]),
        }.ToArray(), []));
        yield return (5, ["---option1", "a"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption>().ToArray(), ["Unexpected argument ---option1", "Unexpected argument a"]));
        yield return (6, ["--option1", "'a'"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a"]) }.ToArray(), []));
        yield return (7, ["--option1", "'a'", "--option2", "'hello'"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption>
        {
            new("option1", ["a"]),
            new("option2", ["hello"]),
        }.ToArray(), []));
        yield return (8, ["--option1", "'a'b'"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", []) }.ToArray(), ["Unexpected single quote in argument: 'a'b' for option '--option1'"]));
        yield return (9, ["option1", "--option1"], null, new CommandLineParseResultWrapper("option1", new List<CommandLineParseOption> { new("option1", []) }.ToArray(), []));
        yield return (10, ["--option1", @"""\\"""], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["\\"]) }.ToArray(), []));
        yield return (11, ["--option1", @" "" \"" "" "], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", [" \" "]) }.ToArray(), []));
        yield return (12, ["--option1", @" "" \$ "" "], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", [" $ "]) }.ToArray(), []));
        yield return (13, ["--option1", $@" "" \{Environment.NewLine} "" "], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", [$" {Environment.NewLine} "]) }.ToArray(), []));
        yield return (14, ["--option1", "a"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a"]) }.ToArray(), []));
        yield return (15, ["--option1:a"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a"]) }.ToArray(), []));
        yield return (16, ["--option1=a"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a"]) }.ToArray(), []));
        yield return (17, ["--option1=a", "--option1=b"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a"]), new("option1", ["b"]) }.ToArray(), []));
        yield return (18, ["--option1=a", "--option1", "b"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a"]), new("option1", ["b"]) }.ToArray(), []));
        yield return (19, ["--option1=a=a"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a=a"]) }.ToArray(), []));
        yield return (20, ["--option1=a:a"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a:a"]) }.ToArray(), []));
        yield return (21, ["--option1:a=a"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a=a"]) }.ToArray(), []));
        yield return (22, ["--option1:a:a"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a:a"]) }.ToArray(), []));
        yield return (23, ["--option1:a:a", "--option1:a=a"], null, new CommandLineParseResultWrapper(null, new List<CommandLineParseOption> { new("option1", ["a:a"]), new("option1", ["a=a"]) }.ToArray(), []));
        yield return (24, ["--option1", "a", "@test.rsp", "--option5", "e"], [
            ("test.rsp",
            """
            --option2 b
            --option3 c
            --option4 d
            """),
        ], new CommandLineParseResultWrapper(null, new List<CommandLineParseOption>
        {
            new("option1", ["a"]),
            new("option2", ["b"]),
            new("option3", ["c"]),
            new("option4", ["d"]),
            new("option5", ["e"]),
        }.ToArray(), []));
        yield return (25, ["--option1", "a", "@25_test1.rsp", "--option6", "f"], [
            ("25_test1.rsp",
            """
            --option2 b
            @25_test2.rsp
            --option5 e
            """),
            ("25_test2.rsp",
            """
            --option3 c
            --option4 d
            """),
        ], new CommandLineParseResultWrapper(null, new List<CommandLineParseOption>
        {
            new("option1", ["a"]),
            new("option2", ["b"]),
            new("option3", ["c"]),
            new("option4", ["d"]),
            new("option5", ["e"]),
            new("option6", ["f"]),
        }.ToArray(), []));
        yield return (26, ["@26_test.rsp", "--option3", "c", "--option4", "d"], [
            ("26_test.rsp",
            """
            --option1 a
            --option2 b
            """),
        ], new CommandLineParseResultWrapper(null, new List<CommandLineParseOption>
        {
            new("option1", ["a"]),
            new("option2", ["b"]),
            new("option3", ["c"]),
            new("option4", ["d"]),
        }.ToArray(), []));
        yield return (27, ["--option1", "a", "--option2", "b", "@27_test.rsp"], [
            ("27_test.rsp",
            """
            --option3 c
            --option4 d
            """),
        ], new CommandLineParseResultWrapper(null, new List<CommandLineParseOption>
        {
            new("option1", ["a"]),
            new("option2", ["b"]),
            new("option3", ["c"]),
            new("option4", ["d"]),
        }.ToArray(), []));
        yield return (28, ["@28_test.rsp"], [
            ("28_test.rsp",
            """
            --option1 a
            --option2 b
            --option3 c
            --option4 d
            """),
        ], new CommandLineParseResultWrapper(null, new List<CommandLineParseOption>
        {
            new("option1", ["a"]),
            new("option2", ["b"]),
            new("option3", ["c"]),
            new("option4", ["d"]),
        }.ToArray(), []));
        yield return (29, ["@29_test1.rsp", "@29_test2.rsp"], [
            ("29_test1.rsp",
            """
            --option1 a
            --option2 b
            """),
            ("29_test2.rsp",
            """
            --option3 c
            --option4 d
            """),
        ], new CommandLineParseResultWrapper(null, new List<CommandLineParseOption>
        {
            new("option1", ["a"]),
            new("option2", ["b"]),
            new("option3", ["c"]),
            new("option4", ["d"]),
        }.ToArray(), []));
        yield return (30, ["@30_test1.rsp"], [
            ("30_test1.rsp",
            """
            --option1 a
            --option2 b
            @30_test2.rsp
            """),
            ("30_test2.rsp",
            """
            --option3 c
            --option4 d
            """),
        ], new CommandLineParseResultWrapper(null, new List<CommandLineParseOption>
        {
            new("option1", ["a"]),
            new("option2", ["b"]),
            new("option3", ["c"]),
            new("option4", ["d"]),
        }.ToArray(), []));
        yield return (31, ["@31_test.rsp"], [
            ("31_test.rsp",
            """
            mytool --option1 a
            """),
        ], new CommandLineParseResultWrapper("mytool", new List<CommandLineParseOption>
        {
            new("option1", ["a"]),
        }.ToArray(), []));
    }

    [TestMethod]
    public void CommandLineOptionWithNumber_IsSupported()
    {
        _ = new CommandLineOption("123", "sample", ArgumentArity.ZeroOrOne, false);
        _ = new CommandLineOption("1aa1", "sample", ArgumentArity.ZeroOrOne, false);
    }
}
