// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.OutputDevice.Terminal;
using Microsoft.Testing.Platform.Resources;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.TestHost;

using Moq;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
[UnsupportedOSPlatform("browser")]
public sealed class TerminalTestReporterTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void WriteModuleMessage_WhenContextualOutputIsDisabled_PreservesStandaloneOutput()
    {
        bool displayNameWasSelected = false;
        var console = new StringBuilderConsole();
        TerminalTestReporterOptions options = new()
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = () => false,
            ModuleDisplayName = (_, _) =>
            {
                displayNameWasSelected = true;
                return "renamed module";
            },
        };
        using var reporter = new TerminalTestReporter(console, options);

        Assert.IsFalse(options.ContextualModuleOutput);
        reporter.WriteModuleMessage("module.dll", "net9.0", "x64", "standalone output");

        Assert.AreEqual($"standalone output{Environment.NewLine}", console.Output);
        Assert.IsFalse(displayNameWasSelected);
    }

    [TestMethod]
    [DataRow(ConsoleColor.Red, "\u001B[91m", DisplayName = "ErrorSeverity")]
    [DataRow(ConsoleColor.Yellow, "\u001B[93m", DisplayName = "WarningSeverity")]
    public void WriteModuleMessage_ContextualOutput_PrefixesOrdinaryLinesAndPreservesCommands(
        ConsoleColor severityColor,
        string ansiColor)
    {
        const string assembly = "module.dll";
        const string identity = "\u001B[35m[Module net9.0|x64]\u001B[m ";
        const string azureDevOpsCommand = "##vso[task.logissue type=error;]azure failure";
        const string githubCommand = "::error title=workflow::github failure";
        const string indentedGithubCommand = "  ::warning::github warning";
        const string legacyGithubCommand = "prefix ##[warning]legacy";
        const string azureDevOpsGroupCommand = "##[group]build output";
        string text = $"ordinary before global::Example.Type\r\n{azureDevOpsCommand}\n{githubCommand}\r\n{indentedGithubCommand}\n{legacyGithubCommand}\n{azureDevOpsGroupCommand}\nordinary after";
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ContextualModuleOutput = true,
            ShowProgress = () => false,
            ModuleDisplayName = (_, _) => "Module",
        });

        reporter.WriteModuleMessage(
            assembly,
            "net9.0",
            "x64",
            text,
            new Microsoft.Testing.Platform.OutputDevice.SystemConsoleColor { ConsoleColor = severityColor });

        string expected =
            $"{identity}{ansiColor}ordinary before global::Example.Type\u001B[m\r\n\u001B[m{Environment.NewLine}"
            + $"{azureDevOpsCommand}\n"
            + $"{githubCommand}\r\n"
            + $"{indentedGithubCommand}\n"
            + $"{legacyGithubCommand}\n"
            + $"{azureDevOpsGroupCommand}\n"
            + $"{identity}{ansiColor}ordinary after\u001B[m{Environment.NewLine}";
        Assert.AreEqual(expected, console.Output);
        string[] outputLines = Regex.Split(console.Output, "\r\n|\n");
        Assert.Contains(azureDevOpsCommand, outputLines);
        Assert.Contains(githubCommand, outputLines);
        Assert.Contains(indentedGithubCommand, outputLines);
        Assert.Contains(legacyGithubCommand, outputLines);
        Assert.Contains(azureDevOpsGroupCommand, outputLines);
    }

    [TestMethod]
    public void TestCompleted_ContextualOutput_UsesSelectorToDisambiguateDuplicateModuleNames()
    {
        const string firstAssembly = "first/Shared.Tests.dll";
        const string secondAssembly = "second/Shared.Tests.dll";
        List<(string Assembly, string? TargetFramework)> selectedModules = [];
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ContextualModuleOutput = true,
            ShowProgress = () => false,
            ModuleDisplayName = (assembly, targetFramework) =>
            {
                selectedModules.Add((assembly, targetFramework));
                return targetFramework == "net8.0" ? "Shared net8" : "Shared net9";
            },
        });
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 2, isDiscovery: false, isHelp: false, isRetry: false);
        reporter.AssemblyRunStarted(firstAssembly, "net8.0", "x64", "execution-net8", "instance-net8");
        reporter.AssemblyRunStarted(secondAssembly, "net9.0", "x64", "execution-net9", "instance-net9");

        reporter.TestCompleted(
            firstAssembly, "net8.0", "x64", "execution-net8", "instance-net8",
            testNodeUid: "failure-net8", displayName: "first failure", informativeMessage: null, outcome: TestOutcome.Fail,
            duration: TimeSpan.Zero, exceptions: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        reporter.TestCompleted(
            secondAssembly, "net9.0", "x64", "execution-net9", "instance-net9",
            testNodeUid: "failure-net9", displayName: "second failure", informativeMessage: null, outcome: TestOutcome.Fail,
            duration: TimeSpan.Zero, exceptions: null, expected: null, actual: null, standardOutput: null, errorOutput: null);

        Assert.AreEqual(2, reporter.TotalTests);
        Assert.AreSequenceEqual(
            [(firstAssembly, (string?)"net8.0"), (secondAssembly, (string?)"net9.0")],
            selectedModules);
        string[] outputLines = NormalizeTerminalOutput(console.Output).Split('\n');
        Assert.Contains("[Shared net8 net8.0|x64] failed first failure (0ms)", outputLines);
        Assert.Contains("[Shared net9 net9.0|x64] failed second failure (0ms)", outputLines);
        Assert.IsTrue(Regex.IsMatch(console.Output, @"\x1b\[(35|36|95|96)m\[Shared net8 net8\.0\|x64\]\x1b\[m \x1b\[31mfailed"));
        Assert.IsTrue(Regex.IsMatch(console.Output, @"\x1b\[(35|36|95|96)m\[Shared net9 net9\.0\|x64\]\x1b\[m \x1b\[31mfailed"));
    }

    [TestMethod]
    public void AssemblyRunNotSelected_ContextualOutput_PreservesKnownAndUnknownFrameworkIdentity()
    {
        const string knownAssembly = "known/Shared.Tests.dll";
        const string unknownAssembly = "unknown/Shared.Tests.dll";
        List<(string Assembly, string? TargetFramework)> selectedModules = [];
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ContextualModuleOutput = true,
            ShowAssembly = true,
            ShowProgress = () => false,
            ModuleDisplayName = (assembly, targetFramework) =>
            {
                selectedModules.Add((assembly, targetFramework));
                return assembly == knownAssembly ? "Shared net8" : "Shared unknown";
            },
        });
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        reporter.AssemblyRunNotSelected(knownAssembly, "net8.0", "x64");
        reporter.AssemblyRunNotSelected(unknownAssembly, targetFramework: null, architecture: "arm64");

        Assert.AreEqual(
            $"[Shared net8 net8.0|x64] skipped (No affected tests selected){Environment.NewLine}"
                + $"[Shared unknown arm64] skipped (No affected tests selected){Environment.NewLine}",
            NormalizeTerminalOutput(console.Output).Replace("\n", Environment.NewLine));
        Assert.AreSequenceEqual(
            [(knownAssembly, (string?)"net8.0"), (unknownAssembly, null)],
            selectedModules);
    }

    [TestMethod]
    public void TestExecutionCompleted_ContextualSummary_OrdersExitDescriptionAndSeparatesSelectionSkips()
    {
        const int exitCode = 1;
        const string failedAssembly = "failed.dll";
        const string passedAssembly = "passed.dll";
        const string unselectedAssembly = "unselected.dll";
        const string artifactPath = "summary-artifact.txt";
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ContextualModuleOutput = true,
            ShowAssembly = true,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.None,
        })
        {
            CreateStopwatch = () => new StubStopwatch(),
        };
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 2, isDiscovery: false, isHelp: false, isRetry: false);

        reporter.AssemblyRunStarted(failedAssembly, "net9.0", "x64", "failed", "failed");
        ReportOrchestratorTest(reporter, failedAssembly, "failed", "failed", "failed-test", TestOutcome.Fail);
        ReportOrchestratorTest(reporter, failedAssembly, "failed", "failed", "failed-module-skip", TestOutcome.Skipped);
        reporter.AssemblyRunCompleted("failed", exitCode, outputData: null, errorData: null);

        reporter.AssemblyRunStarted(passedAssembly, "net9.0", "x64", "passed", "passed");
        ReportOrchestratorTest(reporter, passedAssembly, "passed", "passed", "passed-test", TestOutcome.Passed);
        ReportOrchestratorTest(reporter, passedAssembly, "passed", "passed", "passed-module-skip", TestOutcome.Skipped);
        reporter.AssemblyRunCompleted("passed", exitCode: 0, outputData: null, errorData: null);

        reporter.AssemblyRunNotSelected(unselectedAssembly, "net8.0", "arm64");
        reporter.ArtifactAdded(
            outOfProcess: false,
            assembly: passedAssembly,
            targetFramework: "net9.0",
            architecture: "x64",
            executionId: "passed",
            testName: null,
            artifactPath);
        reporter.ArtifactAdded(
            outOfProcess: true,
            assembly: failedAssembly,
            targetFramework: "net9.0",
            architecture: "x64",
            executionId: "failed",
            testName: "failed-test",
            "failure-artifact.txt");
        Assert.AreEqual(4, reporter.TotalTests);

        reporter.TestExecutionCompleted(DateTimeOffset.MinValue, exitCode);

        string output = NormalizeTerminalOutput(console.Output);
        string exitCodeDescription = string.Format(
            CultureInfo.CurrentCulture,
            TerminalResources.TestRunExitCode,
            exitCode,
            TerminalTestReporter.GetExitCodeDescription(exitCode));
        int exitDescriptionIndex = output.IndexOf(exitCodeDescription, StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, exitDescriptionIndex);

        int groupStart = output.IndexOf("##[group]Test run summary:", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, groupStart);

        int groupEnd = output.IndexOf("##[endgroup]", groupStart, StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(groupStart, groupEnd);

        int artifactGroupStart = output.IndexOf("##[group]Artifacts: 2", groupEnd, StringComparison.Ordinal);
        Assert.IsGreaterThan(groupEnd, artifactGroupStart);

        int artifactGroupEnd = output.IndexOf("##[endgroup]", artifactGroupStart, StringComparison.Ordinal);
        Assert.IsGreaterThan(artifactGroupStart, artifactGroupEnd);

        int totalCountIndex = output.IndexOf("  total: 4", artifactGroupEnd, StringComparison.Ordinal);
        int failedCountIndex = output.IndexOf("  failed: 1", groupEnd, StringComparison.Ordinal);
        int passedCountIndex = output.IndexOf("  succeeded: 1", groupEnd, StringComparison.Ordinal);
        int skippedCountIndex = output.IndexOf("  skipped: 2", groupEnd, StringComparison.Ordinal);
        int durationIndex = output.IndexOf("  duration: 0ms", groupEnd, StringComparison.Ordinal);
        int verdictIndex = output.IndexOf("Test run summary: Failed!", groupEnd, StringComparison.Ordinal);

        Assert.IsGreaterThan(exitDescriptionIndex, groupStart);
        Assert.IsGreaterThan(groupStart, groupEnd);
        Assert.IsGreaterThanOrEqualTo(groupEnd, totalCountIndex);
        Assert.IsGreaterThan(totalCountIndex, failedCountIndex);
        Assert.IsGreaterThan(failedCountIndex, passedCountIndex);
        Assert.IsGreaterThan(passedCountIndex, skippedCountIndex);
        Assert.IsGreaterThan(skippedCountIndex, durationIndex);
        Assert.IsGreaterThan(groupEnd, verdictIndex);
        Assert.IsGreaterThan(durationIndex, verdictIndex);
        Assert.AreEqual("Test run summary: Failed!", output.TrimEnd().Split('\n')[^1]);

        string[] groupLines = output.Substring(groupStart, groupEnd - groupStart).Split(['\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.AreEqual(
            "##[group]Test run summary: 1 passed, 1 failed, 1 skipped (No affected tests selected)",
            groupLines[0]);
        int failedModuleIndex = Array.FindIndex(groupLines, static line => line.StartsWith("  [failed.dll net9.0|x64]", StringComparison.Ordinal));
        int unselectedModuleIndex = Array.FindIndex(groupLines, static line => line.StartsWith("  [unselected.dll net8.0|arm64]", StringComparison.Ordinal));
        int passedModuleIndex = Array.FindIndex(groupLines, static line => line.StartsWith("  [passed.dll net9.0|x64]", StringComparison.Ordinal));
        Assert.IsGreaterThanOrEqualTo(0, failedModuleIndex);
        Assert.IsGreaterThan(failedModuleIndex, unselectedModuleIndex);
        Assert.IsGreaterThan(unselectedModuleIndex, passedModuleIndex);
        Assert.Contains("0 passed, 1 failed, 1 skipped", groupLines[failedModuleIndex]);
        Assert.Contains("1 passed, 0 failed, 1 skipped", groupLines[passedModuleIndex]);
        Assert.DoesNotContain("summary-artifact.txt", output.Substring(groupStart, groupEnd - groupStart));
        string artifacts = output.Substring(artifactGroupStart, artifactGroupEnd - artifactGroupStart);
        Assert.Contains("summary-artifact.txt", artifacts);
        Assert.Contains("failure-artifact.txt", artifacts);
        Assert.IsGreaterThan(artifactGroupEnd, verdictIndex);
    }

    [TestMethod]
    public void TestExecutionCompleted_ContextualSummaryWithoutArtifacts_OmitsArtifactGroup()
    {
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ContextualModuleOutput = true,
            ShowAssembly = true,
            ShowProgress = () => false,
        });
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);
        reporter.AssemblyRunStarted("module.dll", "net9.0", "x64", "execution", "instance");
        ReportOrchestratorTest(reporter, "module.dll", "execution", "instance", "test", TestOutcome.Passed);
        reporter.AssemblyRunCompleted("execution", exitCode: 0, outputData: null, errorData: null);

        reporter.TestExecutionCompleted(DateTimeOffset.MinValue, exitCode: 0);

        Assert.DoesNotContain("##[group]Artifacts:", console.Output);
        Assert.Contains("##[group]Test run summary: 1 passed, 0 failed", console.Output);
        Assert.DoesNotContain("No affected tests selected", console.Output);
    }

    [TestMethod]
    [DataRow(false, false, DisplayName = "RejectedHost")]
    [DataRow(true, false, DisplayName = "RejectedRetry")]
    [DataRow(true, true, DisplayName = "RejectedRetryWithUnselectedModule")]
    public void TestExecutionCompleted_ContextualSummaryOmitsAmbiguousModuleTotals(bool hasRegisteredModule, bool hasUnselectedModule)
    {
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ContextualModuleOutput = true,
            ShowAssembly = true,
            ShowProgress = () => false,
        });
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 2, isDiscovery: false, isHelp: false, isRetry: false);
        if (hasRegisteredModule)
        {
            reporter.AssemblyRunStarted("module.dll", "net9.0", "x64", "execution", "instance");
            ReportOrchestratorTest(reporter, "module.dll", "execution", "instance", "test", TestOutcome.Passed);
            reporter.AssemblyRunCompleted("execution", exitCode: 0, outputData: null, errorData: null);
        }

        if (hasUnselectedModule)
        {
            reporter.AssemblyRunNotSelected("unselected.dll", "net9.0", "x64");
        }

        reporter.HandshakeFailure("module.dll", "net9.0", 1, string.Empty, "rejected host");
        reporter.TestExecutionCompleted(DateTimeOffset.MinValue, exitCode: 1);

        string output = NormalizeTerminalOutput(console.Output);
        string groupLine = output.Split('\n').Single(static line => line.StartsWith("##[group]Test run summary:", StringComparison.Ordinal));
        Assert.AreEqual(
            hasUnselectedModule
                ? "##[group]Test run summary: 1 skipped (No affected tests selected)"
                : "##[group]Test run summary:",
            groupLine);
        Assert.Contains(TerminalResources.HandshakeFailuresHeader, output);
        Assert.Contains("rejected host", output);
        Assert.Contains("Test run summary: Failed!", output);
    }

    [TestMethod]
    public void TestExecutionCompleted_ContextualRetrySuppressesSubsetSummaryButRetainsArtifacts()
    {
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ContextualModuleOutput = true,
            ShowAssembly = true,
            ShowRunSummary = false,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.None,
        });
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);
        reporter.AssemblyRunStarted("retry.dll", "net9.0", "x64", "retry", "retry");
        ReportOrchestratorTest(reporter, "retry.dll", "retry", "retry", "retried-test", TestOutcome.Passed);
        reporter.AssemblyRunCompleted("retry", exitCode: 0, outputData: null, errorData: null);
        reporter.ArtifactAdded(false, "retry.dll", "net9.0", "x64", "retry", null, "retry-artifact.txt");

        reporter.TestExecutionCompleted(DateTimeOffset.MinValue, exitCode: 0);

        Assert.DoesNotContain("Test run summary", console.Output);
        Assert.DoesNotContain("##[group]", console.Output);
        Assert.Contains("retry-artifact.txt", console.Output);
    }

    [TestMethod]
    [DataRow(null, null, "")]
    [DataRow("net8.0", null, " (net8.0)")]
    [DataRow(null, "x64", " (x64)")]
    [DataRow("net8.0", "x64", " (net8.0|x64)")]
    public void ActualSimpleTerminalProgressPinsCountsIdentityAndActiveDetail(string? framework, string? architecture, string identity)
    {
        var fixture = new SimpleTerminalFixture();
        var state = new TestProgressState(1, "execution.dll", framework, architecture, new StubStopwatch(), isDiscovery: false);
        state.NotifyHandshake("instance", attemptNumber: 1);
        state.ReportPassingTest("pass", "Passed", "instance");
        state.ReportFailedTest("fail", "Failed", "instance");
        state.ReportSkippedTest("skip", "Skipped", "instance");
        state.GetOrCreateTestNodeResultsState(() => new(1))
            .AddRunningTestNode(1, "active", "Active detail", new StubStopwatch());

        fixture.Terminal.RenderProgress([null, state, null], []);

        Assert.AreEqual($"[+1/x1/?1] execution.dll{identity} - Active detail (0s){Environment.NewLine}{Environment.NewLine}", fixture.Text.ToString());
        Assert.AreSequenceEqual(
            [ConsoleColor.DarkGreen, ConsoleColor.DarkCyan, ConsoleColor.DarkRed, ConsoleColor.DarkCyan, ConsoleColor.DarkYellow, ConsoleColor.DarkCyan],
            fixture.Colors);
    }

    [TestMethod]
    public void ActualSimpleTerminalDiscoveryAndEmptyRowsPreserveBlankLinePolicy()
    {
        var fixture = new SimpleTerminalFixture();
        var discovery = new TestProgressState(2, "discovery.dll", null, null, new StubStopwatch(), isDiscovery: true)
        {
            DiscoveredTests = 7,
        };
        fixture.Terminal.RenderProgress([], []);
        fixture.Terminal.RenderProgress([null, null], []);
        Assert.AreEqual(string.Empty, fixture.Text.ToString());
        fixture.Terminal.RenderProgress([null, discovery], []);
        Assert.AreEqual($"[+7] discovery.dll(0s){Environment.NewLine}{Environment.NewLine}", fixture.Text.ToString());
        Assert.AreSequenceEqual([ConsoleColor.DarkMagenta, ConsoleColor.DarkCyan], fixture.Colors);
    }

    [TestMethod]
    public void ActualSimpleTerminalProgress_PreservesTargetAndSeparateRuntime()
    {
        var fixture = new SimpleTerminalFixture();
        var state = new TestProgressState(1, "execution.dll", "net472", "x64", new StubStopwatch(), isDiscovery: false, runtimeFramework: "net481");

        fixture.Terminal.RenderProgress([state], []);

        const string expected = """
            [+0/x0/?0] execution.dll (net472|x64, runtime: net481)(0s)


            """;
        Assert.AreEqual(expected.Replace("\r\n", "\n"), fixture.Text.ToString().Replace("\r\n", "\n"));
    }

    [TestMethod]
    [DataRow(null, "net472|x64", DisplayName = "StandaloneCompatibleOverload")]
    [DataRow("net472", "net472|x64", DisplayName = "MatchingRuntime")]
    [DataRow("net481", "net472|x64, runtime: net481", DisplayName = "DifferentRuntime")]
    public void AssemblyRunStarted_RuntimeIdentityPersistsThroughStartCompletionAndSummary(string? runtimeFramework, string identity)
    {
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.None,
        })
        {
            CreateStopwatch = () => new StubStopwatch(),
        };
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);
        if (runtimeFramework is null)
        {
            reporter.AssemblyRunStarted("execution.dll", "net472", "x64", "execution", "execution");
        }
        else
        {
            reporter.AssemblyRunStarted("execution.dll", "net472", "x64", "execution", "execution", attemptNumber: 1, runtimeFramework);
        }

        reporter.TestCompleted("execution", "test", "Passing test", TestOutcome.Passed, TimeSpan.Zero,
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        reporter.AssemblyRunCompleted("execution", 0, outputData: null, errorData: null);

        string expected = $"""
            Running tests from execution.dll ({identity})
            execution.dll ({identity}) passed [+1/x0/?0] (0ms)

            """;
        Assert.AreEqual(expected.Replace("\r\n", "\n"), console.Output.Replace("\r\n", "\n"));

        reporter.TestExecutionCompleted(DateTimeOffset.MinValue, 0);
        string summary = $"""
            Test run summary: Passed! - execution.dll ({identity})
              total: 1
              failed: 0
              succeeded: 1
              skipped: 0
              duration: 0ms

            """;
        Assert.AreEqual((expected + Environment.NewLine + summary).Replace("\r\n", "\n"), console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AssemblyRunCompleted_ProcessFailureRecapKeepsRuntimeWithItsTarget()
    {
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.None,
        })
        {
            CreateStopwatch = () => new StubStopwatch(),
        };
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);
        reporter.AssemblyRunStarted("crash.dll", "net472", "x64", "execution", "execution", attemptNumber: null, runtimeFramework: "net481");
        reporter.TestCompleted("execution", "test", "Passing test", TestOutcome.Passed, TimeSpan.Zero,
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        reporter.AssemblyRunCompleted("execution", 42, outputData: "crash output", errorData: null);
        reporter.TestExecutionCompleted(DateTimeOffset.MinValue, 42);

        string[] identityLines = console.Output.Replace("\r\n", "\n").Split('\n')
            .Where(line => line.StartsWith("Running tests from", StringComparison.Ordinal)
                || line.StartsWith("crash.dll", StringComparison.Ordinal)
                || line.StartsWith("  crash.dll", StringComparison.Ordinal))
            .ToArray();
        Assert.AreSequenceEqual(
            [
                "Running tests from crash.dll (net472|x64, runtime: net481)",
                "crash.dll (net472|x64, runtime: net481) failed [+1/x0/?0] (0ms)",
                "  crash.dll (net472|x64, runtime: net481)",
            ],
            identityLines);
    }

    [TestMethod]
    public void AssemblyRunStarted_DefaultLiteralStillSelectsExistingAttemptOverload()
    {
        using var reporter = new TerminalTestReporter(new StringBuilderConsole(), new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
        });
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);

        ArgumentOutOfRangeException exception = Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => reporter.AssemblyRunStarted("application.dll", "net472", "x64", "execution", "instance", default));

        Assert.AreEqual("attemptNumber", exception.ParamName);
    }

    [TestMethod]
    public void ActualSimpleTerminalAppendLinkDimensionsAndColorsUseOnlySuppliedConsole()
    {
        var fixture = new SimpleTerminalFixture();
        fixture.Console.SetupGet(value => value.WindowWidth).Returns(83);
        fixture.Console.SetupGet(value => value.WindowHeight).Returns(27);
        Assert.AreEqual(83, fixture.Terminal.Width);
        Assert.AreEqual(27, fixture.Terminal.Height);
        fixture.Console.SetupGet(value => value.IsOutputRedirected).Returns(true);
        Assert.AreEqual(int.MaxValue, fixture.Terminal.Width);
        Assert.AreEqual(int.MaxValue, fixture.Terminal.Height);
        fixture.Terminal.Append('a');
        fixture.Terminal.Append("b");
        fixture.Terminal.AppendLine();
        fixture.Terminal.AppendLine("line");
        fixture.Terminal.AppendLink("path", null);
        fixture.Terminal.AppendLink("source", 17);
        Assert.AreEqual($"ab{Environment.NewLine}line{Environment.NewLine}pathsource:17", fixture.Text.ToString());
        foreach ((TerminalColor input, ConsoleColor expected) in new[]
        {
            (TerminalColor.Black, ConsoleColor.Black), (TerminalColor.DarkRed, ConsoleColor.DarkRed),
            (TerminalColor.DarkGreen, ConsoleColor.DarkGreen), (TerminalColor.DarkYellow, ConsoleColor.DarkYellow),
            (TerminalColor.DarkBlue, ConsoleColor.DarkBlue), (TerminalColor.DarkMagenta, ConsoleColor.DarkMagenta),
            (TerminalColor.DarkCyan, ConsoleColor.DarkCyan), (TerminalColor.Gray, ConsoleColor.White),
            (TerminalColor.Default, ConsoleColor.DarkCyan), (TerminalColor.DarkGray, ConsoleColor.Gray),
            (TerminalColor.Red, ConsoleColor.Red), (TerminalColor.Green, ConsoleColor.Green),
            (TerminalColor.Yellow, ConsoleColor.Yellow), (TerminalColor.Blue, ConsoleColor.Blue),
            (TerminalColor.Magenta, ConsoleColor.Magenta), (TerminalColor.Cyan, ConsoleColor.Cyan),
            (TerminalColor.White, ConsoleColor.White), ((TerminalColor)999, ConsoleColor.DarkCyan),
        })
        {
            fixture.Terminal.SetColor(input);
            Assert.AreEqual(expected, fixture.Colors[fixture.Colors.Count - 1]);
        }

        fixture.Terminal.ResetColor();
        Assert.AreEqual(ConsoleColor.DarkCyan, fixture.Colors[fixture.Colors.Count - 1]);
    }

    private sealed class SimpleTerminalFixture
    {
        public SimpleTerminalFixture()
        {
            Console.Setup(value => value.GetForegroundColor()).Returns(ConsoleColor.DarkCyan);
            Console.Setup(value => value.SetForegroundColor(It.IsAny<ConsoleColor>())).Callback<ConsoleColor>(Colors.Add);
            Console.Setup(value => value.Write(It.IsAny<char>())).Callback<char>(value => Text.Append(value));
            Console.Setup(value => value.Write(It.IsAny<string>())).Callback<string>(value => Text.Append(value));
            Console.Setup(value => value.WriteLine()).Callback(() => Text.AppendLine());
            Console.Setup(value => value.WriteLine(It.IsAny<string>())).Callback<string>(value => Text.AppendLine(value));
            Terminal = new(Console.Object);
        }

        public Mock<IConsole> Console { get; } = new();

        public StringBuilder Text { get; } = new();

        public List<ConsoleColor> Colors { get; } = [];

        public NonAnsiTerminal Terminal { get; }
    }

    // When BOTH retry mechanisms are active the attempt pair advances on either component, so the number of
    // executions cannot be derived from the final pair alone: (host 1, retry 1) -> (host 1, retry 2) ->
    // (host 2, retry 1) is three executions, but the final pair is (2, 1) and its maximum is 2. The count is
    // therefore tracked per uid as transitions arrive. Exercised directly on TestProgressState because the
    // reporter's orchestrator overload cannot vary the in-process attempt.
    [TestMethod]
    public void GetFlakyTests_WhenBothRetryMechanismsAdvance_CountsEveryExecution()
    {
        var state = new TestProgressState(1, "assembly.dll", "net9.0", "x64", new StubStopwatch(), isDiscovery: false);
        state.NotifyHandshake("inst-1", attemptNumber: 1);
        state.NotifyHandshake("inst-2", attemptNumber: 2);

        // Host attempt 1: the test fails, then an in-process [Retry] runs it again and it still fails.
        state.ReportFailedTest("flaky-uid", "FlakyTest", "inst-1", retryAttemptNumber: 1);
        state.ReportFailedTest("flaky-uid", "FlakyTest", "inst-1", retryAttemptNumber: 2);

        // Host attempt 2: the orchestrator relaunches the host and the test passes on its first in-process try.
        state.ReportPassingTest("flaky-uid", "FlakyTest", "inst-2", retryAttemptNumber: 1);

        IReadOnlyList<(string DisplayName, int Attempts)> flaky = state.GetFlakyTests();

        Assert.ContainsSingle(flaky);
        Assert.AreEqual("FlakyTest", flaky[0].DisplayName);
        Assert.AreEqual(3, flaky[0].Attempts, "the test ran three times, so it must not be reported as two attempts");
    }

    private sealed class StubStopwatch : IStopwatch
    {
        public TimeSpan Elapsed => TimeSpan.Zero;

        public void Start()
        {
        }

        public void Stop()
        {
        }
    }

    [TestMethod]
    public void ExceptionFlattener_WhenNestedInnerExceptions_ShouldKeepAllMessagesInOrder()
    {
        var exception = new Exception("outer", new InvalidOperationException("inner-1", new ArgumentException("inner-2")));

        FlatException[] flattenedExceptions = ExceptionFlattener.Flatten(null, exception);

        Assert.HasCount(3, flattenedExceptions);
        Assert.AreEqual("outer", flattenedExceptions[0].ErrorMessage);
        Assert.AreEqual("inner-1", flattenedExceptions[1].ErrorMessage);
        Assert.AreEqual("inner-2", flattenedExceptions[2].ErrorMessage);
    }

    [TestMethod]
    public void ExceptionFlattener_WhenAggregateException_ShouldKeepTopLevelThenFlattenedInnerExceptions()
    {
        var exception = new AggregateException(
            "top",
            new InvalidOperationException("inner-1"),
            new ArgumentException("inner-2"));

        FlatException[] flattenedExceptions = ExceptionFlattener.Flatten(null, exception);

        Assert.HasCount(3, flattenedExceptions);
        Assert.AreEqual(typeof(AggregateException).FullName, flattenedExceptions[0].ErrorType);
        Assert.AreEqual("inner-1", flattenedExceptions[1].ErrorMessage);
        Assert.AreEqual("inner-2", flattenedExceptions[2].ErrorMessage);
    }

    [TestMethod]
    public void AppendStackFrameFormatsStackTraceLineCorrectly()
    {
        var terminal = new StringBuilderTerminal();
        Exception err;
        try
        {
            throw new Exception();
        }
        catch (Exception ex)
        {
            err = ex;
        }

        string firstStackTraceLine = err.StackTrace!.Replace("\r", string.Empty).Split('\n')[0];
        TerminalTestReporter.AppendStackFrame(terminal, firstStackTraceLine);

#if NETCOREAPP
        Assert.Contains("    at Microsoft.Testing.Platform.UnitTests.TerminalTestReporterTests.AppendStackFrameFormatsStackTraceLineCorrectly() in ", terminal.Output);
#else
        // This is caused by us using portable symbols, and .NET Framework 4.6.2, once we update to .NET Framework 4.7.2 the path to file will be included in the stacktrace and this won't be necessary.
        // See first point here: https://learn.microsoft.com/en-us/dotnet/core/diagnostics/symbols#support-for-portable-pdbs
        Assert.Contains("    at Microsoft.Testing.Platform.UnitTests.TerminalTestReporterTests.AppendStackFrameFormatsStackTraceLineCorrectly()", terminal.Output);
#endif
        // Line number without the respective file
        Assert.DoesNotContain(" :0", terminal.Output);
    }

    // Code with line when we have symbols
    [DataRow(
        "   at MicrosoftTestingPlatformEntryPoint.Main(String[]) in /_/TUnit.TestProject/obj/Release/net8.0/osx-x64/MicrosoftTestingPlatformEntryPoint.cs:line 16",
        "    at MicrosoftTestingPlatformEntryPoint.Main(String[]) in /_/TUnit.TestProject/obj/Release/net8.0/osx-x64/MicrosoftTestingPlatformEntryPoint.cs:16")]
    // code without line when we don't have symbols
    [DataRow(
        "   at TestingPlatformEntryPoint.<Main>(String[])",
        "    at TestingPlatformEntryPoint.<Main>(String[])")]
    // stack trace when published as NativeAOT
    [DataRow(
        "   at BenchmarkTest.ExceptionThrower.<Nested1>d__2.MoveNext() + 0x9d",
        "    at BenchmarkTest.ExceptionThrower.<Nested1>d__2.MoveNext() + 0x9d")]
    // spanners that we want to keep, to not lose information
    [DataRow(
        "--- End of stack trace from previous location ---",
        "    --- End of stack trace from previous location ---")]
    [TestMethod]
    public void StackTraceRegexCapturesLines(string stackTraceLine, string expected)
    {
        var terminal = new StringBuilderTerminal();
        TerminalTestReporter.AppendStackFrame(terminal, stackTraceLine);

        // We add newline after every, but it is hard to put it in the attribute.
        expected += Environment.NewLine;

        Assert.AreEqual(expected, terminal.Output);
    }

    [TestMethod]
    public void NonAnsiTerminal_OutputFormattingIsCorrect()
    {
        string targetFramework = "net8.0";
        string architecture = "x64";
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";

        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            ShowStdout = OutputShowMode.All,
            ShowStderr = OutputShowMode.All,

            // Like --ansi off in commandline, should disable ANSI altogether.
            AnsiMode = AnsiMode.NoAnsi,

            ShowProgress = () => false,
        });

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        DateTimeOffset endTime = DateTimeOffset.MaxValue;
        terminalReporter.TestExecutionStarted(startTime, 1, isDiscovery: false, isHelp: false, isRetry: false);

        string folder = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\" : "/mnt/work/";

        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");
        string standardOutput = "Hello!";
        string errorOutput = "Oh no!";

        terminalReporter.TestCompleted("0", testNodeUid: "PassedTest1", "PassedTest1", TestOutcome.Passed, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);
        terminalReporter.TestCompleted("0", testNodeUid: "SkippedTest1", "SkippedTest1", TestOutcome.Skipped, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);
        // timed out + canceled + failed should all report as failed in summary
        terminalReporter.TestCompleted("0", testNodeUid: "TimedoutTest1", "TimedoutTest1", TestOutcome.Timeout, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);
        terminalReporter.TestCompleted("0", testNodeUid: "CanceledTest1", "CanceledTest1", TestOutcome.Canceled, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);
        terminalReporter.TestCompleted("0", testNodeUid: "FailedTest1", "FailedTest1", TestOutcome.Fail, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: "Tests failed", exception: new StackTraceException(@$"   at FailingTest() in {folder}codefile.cs:line 10"), expected: "ABC", actual: "DEF", standardOutput, errorOutput);
        terminalReporter.ArtifactAdded(outOfProcess: true, assembly: assembly, targetFramework: targetFramework, architecture: architecture, executionId: "0", testName: null, @$"{folder}artifact1.txt");
        terminalReporter.ArtifactAdded(outOfProcess: false, assembly: assembly, targetFramework: targetFramework, architecture: architecture, executionId: "0", testName: null, @$"{folder}artifact2.txt");
        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(endTime, exitCode: null);

        string output = stringBuilderConsole.Output;

        string expected = $"""
            passed PassedTest1 (10s 000ms)
              Standard output
                Hello!
              Error output
                Oh no!
            skipped SkippedTest1 (10s 000ms)
              Standard output
                Hello!
              Error output
                Oh no!
            failed (canceled) TimedoutTest1 (10s 000ms)
              Standard output
                Hello!
              Error output
                Oh no!
            failed (canceled) CanceledTest1 (10s 000ms)
              Standard output
                Hello!
              Error output
                Oh no!
            failed FailedTest1 (10s 000ms)
              Tests failed
              Expected
                ABC
              Actual
                DEF
                at FailingTest() in {folder}codefile.cs:10
              Standard output
                Hello!
              Error output
                Oh no!

            Test run summary: Failed! - {assembly} (net8.0|x64)
              total: 5
              failed: 3
              succeeded: 1
              skipped: 1
              duration: 3652058d 23h 59m 59s 999ms

              Out of process file artifacts produced: 1
                - {folder}artifact1.txt
              In process file artifacts produced: 1
                - {folder}artifact2.txt

            """;

        Assert.AreEqual(expected, ShowEscape(output));
    }

    [TestMethod]
    public void InProcessRetry_AnnotatesAttemptsAndCountsTestOnce()
    {
        string targetFramework = "net8.0";
        string architecture = "x64";
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";

        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
        });

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        DateTimeOffset endTime = DateTimeOffset.MaxValue;

        // isRetry is false: this is a plain in-process run, the retry comes from the test framework ([Retry]).
        terminalReporter.TestExecutionStarted(startTime, 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");

        terminalReporter.TestCompleted("0", testNodeUid: "FlakyTest", "FlakyTest", TestOutcome.Fail, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: "Tests failed", exception: null, expected: null, actual: null,
            standardOutput: null, errorOutput: null, retryAttempt: new RetryAttemptProperty(1, isSuperseded: true));
        terminalReporter.TestCompleted("0", testNodeUid: "FlakyTest", "FlakyTest", TestOutcome.Passed, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null,
            standardOutput: null, errorOutput: null, retryAttempt: new RetryAttemptProperty(2, isSuperseded: false));

        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(endTime, exitCode: null);

        // The test is counted once (the final attempt), the earlier failure is reconciled into the retry summary,
        // and the test is listed by name as flaky - the reporting added in #10329 now lights up for in-process
        // [Retry] as well, which is the point of #10292.
        string expected = $"""
            failed (try 1) FlakyTest (10s 000ms)
              Tests failed
            passed (try 2) FlakyTest (10s 000ms)

            Test run summary: Passed! - {assembly} (net8.0|x64)
              total: 1
              failed: 0
              succeeded: 1
              skipped: 0
              flaky: 1 (passed after retry)
              retried: 1 test(s), 1 extra run(s)
              duration: 3652058d 23h 59m 59s 999ms

            Flaky tests:
              FlakyTest failed -> passed (2 attempts)

            """;

        Assert.AreEqual(expected, ShowEscape(stringBuilderConsole.Output));
    }

    [TestMethod]
    public void SimpleAnsiTerminal_OutputFormattingIsCorrect()
    {
        string targetFramework = "net8.0";
        string architecture = "x64";
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";

        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            ShowStdout = OutputShowMode.All,
            ShowStderr = OutputShowMode.All,

            // Like if we autodetect that we are in CI (e.g. by looking at TF_BUILD, and we don't disable ANSI.
            AnsiMode = AnsiMode.SimpleAnsi,

            ShowProgress = () => false,
        });

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        DateTimeOffset endTime = DateTimeOffset.MaxValue;
        terminalReporter.TestExecutionStarted(startTime, 1, isDiscovery: false, isHelp: false, isRetry: false);

        string folder = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\" : "/mnt/work/";

        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");
        string standardOutput = "Hello!";
        string errorOutput = "Oh no!";

        terminalReporter.TestCompleted("0", testNodeUid: "PassedTest1", "PassedTest1", TestOutcome.Passed, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);
        terminalReporter.TestCompleted("0", testNodeUid: "SkippedTest1", "SkippedTest1", TestOutcome.Skipped, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);
        // timed out + canceled + failed should all report as failed in summary
        terminalReporter.TestCompleted("0", testNodeUid: "TimedoutTest1", "TimedoutTest1", TestOutcome.Timeout, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);
        terminalReporter.TestCompleted("0", testNodeUid: "CanceledTest1", "CanceledTest1", TestOutcome.Canceled, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);
        terminalReporter.TestCompleted("0", testNodeUid: "FailedTest1", "FailedTest1", TestOutcome.Fail, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: "Tests failed", exception: new StackTraceException(@$"   at FailingTest() in {folder}codefile.cs:line 10"), expected: "ABC", actual: "DEF", standardOutput, errorOutput);
        terminalReporter.ArtifactAdded(outOfProcess: true, assembly: assembly, targetFramework: targetFramework, architecture: architecture, executionId: "0", testName: null, @$"{folder}artifact1.txt");
        terminalReporter.ArtifactAdded(outOfProcess: false, assembly: assembly, targetFramework: targetFramework, architecture: architecture, executionId: "0", testName: null, @$"{folder}artifact2.txt");
        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(endTime, exitCode: null);

        string output = stringBuilderConsole.Output;

        string expected = $"""
            ␛[32mpassed␛[m PassedTest1 ␛[90m(10s 000ms)␛[m
            ␛[90m  Standard output
            ␛[90m    Hello!
            ␛[90m  Error output
            ␛[90m    Oh no!
            ␛[m␛[33mskipped␛[m SkippedTest1 ␛[90m(10s 000ms)␛[m
            ␛[90m  Standard output
            ␛[90m    Hello!
            ␛[90m  Error output
            ␛[90m    Oh no!
            ␛[m␛[31mfailed (canceled)␛[m TimedoutTest1 ␛[90m(10s 000ms)␛[m
            ␛[90m  Standard output
            ␛[90m    Hello!
            ␛[90m  Error output
            ␛[90m    Oh no!
            ␛[m␛[31mfailed (canceled)␛[m CanceledTest1 ␛[90m(10s 000ms)␛[m
            ␛[90m  Standard output
            ␛[90m    Hello!
            ␛[90m  Error output
            ␛[90m    Oh no!
            ␛[m␛[31mfailed␛[m FailedTest1 ␛[90m(10s 000ms)␛[m
            ␛[31m  Tests failed
            ␛[m␛[31m  Expected
            ␛[31m    ABC
            ␛[31m  Actual
            ␛[31m    DEF
            ␛[m␛[90m    at FailingTest() in {folder}codefile.cs:10␛[90m
            ␛[m␛[90m  Standard output
            ␛[90m    Hello!
            ␛[90m  Error output
            ␛[90m    Oh no!
            ␛[m
            ␛[31mTest run summary: Failed!␛[90m - ␛[m{folder}assembly.dll (net8.0|x64)
            ␛[m  total: 5
            ␛[31m  failed: 3
            ␛[m  succeeded: 1
            ␛[33m  skipped: 1
            ␛[m  duration: 3652058d 23h 59m 59s 999ms

              Out of process file artifacts produced: 1
                - {folder}artifact1.txt
              In process file artifacts produced: 1
                - {folder}artifact2.txt

            """;

        Assert.AreEqual(expected, ShowEscape(output));
    }

    [TestMethod]
    public void AnsiTerminal_OutputFormattingIsCorrect()
    {
        string targetFramework = "net8.0";
        string architecture = "x64";
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";

        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            ShowStdout = OutputShowMode.All,
            ShowStderr = OutputShowMode.All,

            // Like if we autodetect that we are in ANSI capable terminal.
            AnsiMode = AnsiMode.ForceAnsi,

            ShowProgress = () => false,
        });

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        DateTimeOffset endTime = DateTimeOffset.MaxValue;
        terminalReporter.TestExecutionStarted(startTime, 1, isDiscovery: false, isHelp: false, isRetry: false);

        string folder = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\" : "/mnt/work/";
        string folderLink = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:/work/" : "mnt/work/";
        string folderLinkNoSlash = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:/work" : "mnt/work";

        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");
        string standardOutput = "Hello!";
        string errorOutput = "Oh no!";

        terminalReporter.TestCompleted("0", testNodeUid: "PassedTest1", "PassedTest1", TestOutcome.Passed, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);
        terminalReporter.TestCompleted("0", testNodeUid: "SkippedTest1", "SkippedTest1", TestOutcome.Skipped, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);
        // timed out + canceled + failed should all report as failed in summary
        terminalReporter.TestCompleted("0", testNodeUid: "TimedoutTest1", "TimedoutTest1", TestOutcome.Timeout, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);
        terminalReporter.TestCompleted("0", testNodeUid: "CanceledTest1", "CanceledTest1", TestOutcome.Canceled, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);
        terminalReporter.TestCompleted("0", testNodeUid: "FailedTest1", "FailedTest1", TestOutcome.Fail, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: "Tests failed", exception: new StackTraceException(@$"   at FailingTest() in {folder}codefile.cs:line 10"), expected: "ABC", actual: "DEF", standardOutput, errorOutput);
        terminalReporter.ArtifactAdded(outOfProcess: true, assembly: assembly, targetFramework: targetFramework, architecture: architecture, executionId: "0", testName: null, @$"{folder}artifact1.txt");
        terminalReporter.ArtifactAdded(outOfProcess: false, assembly: assembly, targetFramework: targetFramework, architecture: architecture, executionId: "0", testName: null, @$"{folder}artifact2.txt");
        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(endTime, exitCode: null);

        string output = stringBuilderConsole.Output;

        string expected = $"""
            ␛[32mpassed␛[m PassedTest1 ␛[90m(10s 000ms)␛[m
            ␛[90m  Standard output
                Hello!
              Error output
                Oh no!
            ␛[m␛[33mskipped␛[m SkippedTest1 ␛[90m(10s 000ms)␛[m
            ␛[90m  Standard output
                Hello!
              Error output
                Oh no!
            ␛[m␛[31mfailed (canceled)␛[m TimedoutTest1 ␛[90m(10s 000ms)␛[m
            ␛[90m  Standard output
                Hello!
              Error output
                Oh no!
            ␛[m␛[31mfailed (canceled)␛[m CanceledTest1 ␛[90m(10s 000ms)␛[m
            ␛[90m  Standard output
                Hello!
              Error output
                Oh no!
            ␛[m␛[31mfailed␛[m FailedTest1 ␛[90m(10s 000ms)␛[m
            ␛[31m  Tests failed
            ␛[m␛[31m  Expected
                ABC
              Actual
                DEF
            ␛[m␛[90m    at FailingTest() in ␛[90m␛]8;;file:///{folderLink}codefile.cs␛\{folder}codefile.cs:10␛]8;;␛\␛[m␛[90m
            ␛[m␛[90m  Standard output
                Hello!
              Error output
                Oh no!
            ␛[m
              Out of process file artifacts produced: 1
                - ␛[90m␛]8;;file:///{folderLink}artifact1.txt␛\{folder}artifact1.txt␛]8;;␛\␛[m
              In process file artifacts produced: 1
                - ␛[90m␛]8;;file:///{folderLink}artifact2.txt␛\{folder}artifact2.txt␛]8;;␛\␛[m

            ␛[31mTest run summary: Failed!␛[90m - ␛[m␛[90m␛]8;;file:///{folderLinkNoSlash}␛\{folder}assembly.dll␛]8;;␛\␛[m (net8.0|x64)
            ␛[m  total: 5
            ␛[31m  failed: 3
            ␛[m  succeeded: 1
            ␛[33m  skipped: 1
            ␛[m  duration: 3652058d 23h 59m 59s 999ms

            """;

        Assert.AreEqual(expected, ShowEscape(output));
    }

    [TestMethod]
    public void AnsiTerminal_PassingRunWithSkippedTests_ColorsSkippedSummaryYellow()
    {
        const string Assembly = "assembly.dll";
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            AnsiMode = AnsiMode.ForceAnsi,
            ShowProgress = () => false,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted(Assembly, "net8.0", "x64", "0", "0");
        terminalReporter.TestCompleted("0", testNodeUid: "PassedTest", "PassedTest", TestOutcome.Passed, TimeSpan.Zero,
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.TestCompleted("0", testNodeUid: "SkippedTest", "SkippedTest", TestOutcome.Skipped, TimeSpan.Zero,
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: null);

        string escapedOutput = ShowEscape(stringBuilderConsole.Output)!;
        const string expectedSummaryLines =
            """
            ␛[32m  succeeded: 1
            ␛[m␛[33m  skipped: 1
            ␛[m  duration:
            """;
        Assert.Contains(expectedSummaryLines.Replace("\r\n", "\n"), escapedOutput.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AnsiTerminal_OutputProgressFrameIsCorrect()
    {
        string targetFramework = "net8.0";
        string architecture = "x64";
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";

        var stringBuilderConsole = new StringBuilderConsole();
        var stopwatchFactory = new StopwatchFactory();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            ShowStdout = OutputShowMode.All,
            ShowStderr = OutputShowMode.All,

            // Like if we autodetect that we are in ANSI capable terminal.
            AnsiMode = AnsiMode.ForceAnsi,

            ShowActiveTests = true,
            ShowProgress = () => true,
        })
        {
            CreateStopwatch = stopwatchFactory.CreateStopwatch,
        };

        var startHandle = new AutoResetEvent(initialState: false);
        var stopHandle = new AutoResetEvent(initialState: false);

        // Note: Ensure that we disable the timer updates, so that we can have deterministic output.
        terminalReporter.OnProgressStartUpdate += (sender, args) => startHandle.WaitOne();
        terminalReporter.OnProgressStopUpdate += (sender, args) => stopHandle.Set();

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        DateTimeOffset endTime = DateTimeOffset.MaxValue;
        terminalReporter.TestExecutionStarted(startTime, 1, isDiscovery: false, isHelp: false, isRetry: false);

        string folder = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\" : "/mnt/work/";

        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");
        string standardOutput = "Hello!";
        string errorOutput = "Oh no!";

        // Note: Add 1ms to make the order of the progress frame deterministic.
        // Otherwise all tests that run for 1m31s could show in any order.
        terminalReporter.TestInProgress(executionId: "0", testNodeUid: "PassedTest1", displayName: "PassedTest1");
        stopwatchFactory.AddTime(TimeSpan.FromMilliseconds(1));
        terminalReporter.TestInProgress(executionId: "0", testNodeUid: "SkippedTest1", displayName: "SkippedTest1");
        stopwatchFactory.AddTime(TimeSpan.FromMilliseconds(1));
        terminalReporter.TestInProgress(executionId: "0", testNodeUid: "InProgressTest1", displayName: "InProgressTest1");
        stopwatchFactory.AddTime(TimeSpan.FromMinutes(1));
        terminalReporter.TestInProgress(executionId: "0", testNodeUid: "InProgressTest2", displayName: "InProgressTest2");
        stopwatchFactory.AddTime(TimeSpan.FromSeconds(30));
        terminalReporter.TestInProgress(executionId: "0", testNodeUid: "InProgressTest3", displayName: "InProgressTest3");
        stopwatchFactory.AddTime(TimeSpan.FromSeconds(1));

        terminalReporter.TestCompleted("0", testNodeUid: "PassedTest1", "PassedTest1", TestOutcome.Passed, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);
        terminalReporter.TestCompleted("0", testNodeUid: "SkippedTest1", "SkippedTest1", TestOutcome.Skipped, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput, errorOutput);

        string output = stringBuilderConsole.Output;
        startHandle.Set();
        stopHandle.WaitOne();

        // Note: On MacOS the busy indicator is not rendered.
        bool useBusyIndicator = !RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
        string busyIndicatorString = useBusyIndicator ? "␛]9;4;3;␛\\" : string.Empty;

        // Note: The progress is drawn after each completed event.
        string expected = $"""
            {busyIndicatorString}␛[?25l␛[32mpassed␛[m PassedTest1 ␛[90m(10s 000ms)␛[m
            ␛[90m  Standard output
                Hello!
              Error output
                Oh no!
            ␛[m
            [␛[32m✓1␛[m/␛[31mx0␛[m/␛[33m↓0␛[m] assembly.dll (net8.0|x64)␛[242G(1m 31s)
              SkippedTest1␛[242G(1m 31s)
              InProgressTest1␛[242G(1m 31s)
              InProgressTest2␛[245G(31s)
              InProgressTest3␛[246G(1s)
            ␛[7F
            ␛[J␛[33mskipped␛[m SkippedTest1 ␛[90m(10s 000ms)␛[m
            ␛[90m  Standard output
                Hello!
              Error output
                Oh no!
            ␛[m
            [␛[32m✓1␛[m/␛[31mx0␛[m/␛[33m↓1␛[m] assembly.dll (net8.0|x64)␛[242G(1m 31s)
              InProgressTest1␛[242G(1m 31s)
              InProgressTest2␛[245G(31s)
              InProgressTest3␛[246G(1s)

            """;

        Assert.AreEqual(expected, ShowEscape(output));
    }

    [TestMethod]
    public void TestProgressStateAwareTerminal_WriteToTerminal_ShouldEraseProgressThenRenderProgress()
    {
        var terminal = new RecordingTerminal();
        using var progressAwareTerminal = new TestProgressStateAwareTerminal(terminal, () => true, new CursorProgressRenderer());

        var stopwatchFactory = new StopwatchFactory();
        var progressState = new TestProgressState(1, "assembly.dll", "net8.0", "x64", stopwatchFactory.CreateStopwatch(), isDiscovery: false);

        progressAwareTerminal.StartShowingProgress(workerCount: 1);
        int slotIndex = progressAwareTerminal.AddWorker(progressState);
        progressAwareTerminal.UpdateWorker(slotIndex);

        progressAwareTerminal.WriteToTerminal(t => t.AppendLine("Slowest 10 tests"));
        progressAwareTerminal.StopShowingProgress();

        int writeStartIndex = terminal.Events.FindIndex(e => e == "StartUpdate");
        Assert.IsGreaterThanOrEqualTo(0, writeStartIndex, "StartUpdate should be called before writing to terminal.");

        int eraseIndex = terminal.Events.FindIndex(writeStartIndex + 1, e => e == "EraseProgress");
        Assert.IsGreaterThan(writeStartIndex, eraseIndex, "EraseProgress should be called after StartUpdate.");

        int writeIndex = terminal.Events.FindIndex(eraseIndex + 1, e => e == "AppendLine:Slowest 10 tests");
        Assert.IsGreaterThan(eraseIndex, writeIndex, "User output should be written after erasing progress.");

        int renderIndex = terminal.Events.FindIndex(writeIndex + 1, e => e == "RenderProgress");
        Assert.IsGreaterThan(writeIndex, renderIndex, "Progress should be rendered after user output.");

        int stopUpdateIndex = terminal.Events.FindIndex(renderIndex + 1, e => e == "StopUpdate");
        Assert.IsGreaterThan(renderIndex, stopUpdateIndex, "StopUpdate should be called after rendering progress.");
    }

    [TestMethod]
    public void TestProgressStateAwareTerminal_ProgressMessages_AreReplacedRemovedAndLimited()
    {
        var terminal = new RecordingTerminal();
        var renderer = new RecordingProgressRenderer();
        using var progressAwareTerminal = new TestProgressStateAwareTerminal(terminal, () => true, renderer);

        for (int i = 0; i < TestProgressStateAwareTerminal.MaximumVisibleProgressMessages + 1; i++)
        {
            progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", $"message-{i}", $"Text {i}");
        }

        progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", "message-1", "Updated");
        progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", "message-5", null);
        progressAwareTerminal.WriteToTerminal(static _ => { });

        Assert.HasCount(TestProgressStateAwareTerminal.MaximumVisibleProgressMessages, renderer.Messages);
        Assert.Contains("Updated", renderer.Messages.Select(static message => message.Text));
        Assert.DoesNotContain("Text 5", renderer.Messages.Select(static message => message.Text));
        Assert.HasCount(1, renderer.Messages.Where(static message => message.Text == "Updated"));
    }

    [TestMethod]
    public void TestProgressStateAwareTerminal_ProgressMessageIdentityComponentsRemainIndependent()
    {
        var terminal = new RecordingTerminal();
        var renderer = new RecordingProgressRenderer();
        using var progressAwareTerminal = new TestProgressStateAwareTerminal(terminal, () => true, renderer);

        progressAwareTerminal.UpdateProgressMessage("execution-1", "instance-1", "producer-1", "shared", "base");
        progressAwareTerminal.UpdateProgressMessage("execution-1", "instance-1", "producer-2", "shared", "other producer");
        progressAwareTerminal.UpdateProgressMessage("execution-2", "instance-1", "producer-1", "shared", "other execution");
        progressAwareTerminal.UpdateProgressMessage("execution-1", "instance-2", "producer-1", "shared", "other instance");
        progressAwareTerminal.UpdateProgressMessage("execution-1", "instance-1", "producer-2", "shared", null);
        progressAwareTerminal.UpdateProgressMessage("execution-2", "instance-1", "producer-1", "shared", "updated execution");
        progressAwareTerminal.WriteToTerminal(static _ => { });

        Assert.AreSequenceEqual(
            ["base", "other instance", "updated execution"],
            renderer.Messages.Select(static message => message.Text).OrderBy(static message => message));
    }

    [TestMethod]
    public void TestProgressStateAwareTerminal_AfterTerminalShrinks_TrimsMessagesAndReservesWorkerRows()
    {
        var terminal = new RecordingTerminal { Height = 10 };
        var renderer = new RecordingProgressRenderer();
        using var progressAwareTerminal = new TestProgressStateAwareTerminal(terminal, () => true, renderer);
        var stopwatchFactory = new StopwatchFactory();

        progressAwareTerminal.StartShowingProgress(workerCount: 2);
        progressAwareTerminal.AddWorker(new TestProgressState(1, "a.dll", "net8.0", "x64", stopwatchFactory.CreateStopwatch(), isDiscovery: false));
        progressAwareTerminal.AddWorker(new TestProgressState(2, "b.dll", "net8.0", "x64", stopwatchFactory.CreateStopwatch(), isDiscovery: false));
        for (int i = 0; i < TestProgressStateAwareTerminal.MaximumVisibleProgressMessages; i++)
        {
            progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", $"message-{i}", $"Text {i}");
        }

        terminal.Height = 4;
        progressAwareTerminal.WriteToTerminal(static _ => { });
        progressAwareTerminal.StopShowingProgress();

        Assert.IsEmpty(renderer.Messages);
    }

    [TestMethod]
    public void TestProgressStateAwareTerminal_WhenProgressIsDisabled_WritesChangedMessagesDurably()
    {
        var terminal = new RecordingTerminal();
        using var progressAwareTerminal = new TestProgressStateAwareTerminal(terminal, () => false, new CursorProgressRenderer());

        progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", "message", "Restoring");
        progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", "message", "Restoring");
        progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", "message", "Restored");
        progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", "message", null);

        Assert.HasCount(1, terminal.Events.Where(static e => e == "AppendLine:Restoring"));
        Assert.HasCount(1, terminal.Events.Where(static e => e == "AppendLine:Restored"));
    }

    [TestMethod]
    public void TestProgressStateAwareTerminal_WhenProgressIsDisabled_DeduplicationResetsBetweenSessions()
    {
        var terminal = new RecordingTerminal();
        using var progressAwareTerminal = new TestProgressStateAwareTerminal(terminal, () => false, new CursorProgressRenderer());

        progressAwareTerminal.StartShowingProgress(workerCount: 1);
        progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", "message", "Restoring");
        progressAwareTerminal.StopShowingProgress();

        progressAwareTerminal.StartShowingProgress(workerCount: 1);
        progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", "message", "Restoring");
        progressAwareTerminal.StopShowingProgress();

        Assert.HasCount(2, terminal.Events.Where(static e => e == "AppendLine:Restoring"));
    }

    [TestMethod]
    public void TestProgressStateAwareTerminal_ClearProgressMessages_ResetsFallbackDeduplication()
    {
        var terminal = new RecordingTerminal();
        using var progressAwareTerminal = new TestProgressStateAwareTerminal(terminal, () => false, new CursorProgressRenderer());

        progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", "message", "Restoring");
        progressAwareTerminal.ClearProgressMessages();
        progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", "message", "Restoring");

        Assert.HasCount(2, terminal.Events.Where(static e => e == "AppendLine:Restoring"));
    }

    [TestMethod]
    public void AnsiTerminal_RenderProgress_RendersTransientMessageInProgressFrame()
    {
        var console = new StringBuilderConsole();
        var terminal = new AnsiTerminal(console);

        terminal.RenderProgress([], [new TerminalProgressMessageState(1, 1, "Restoring test assets")]);
        int replacementStart = console.Output.Length;
        terminal.RenderProgress([], [new TerminalProgressMessageState(1, 2, "Test assets restored")]);

        Assert.Contains("Restoring test assets", console.Output);
        string replacementRender = console.Output[replacementStart..];
        int eraseIndex = replacementRender.IndexOf($"{AnsiCodes.CSI}{AnsiCodes.EraseInLine}", StringComparison.Ordinal);
        int replacementIndex = replacementRender.IndexOf("Test assets restored", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, eraseIndex);
        Assert.IsGreaterThan(eraseIndex, replacementIndex, "Replacement text should be emitted after erasing the previous line.");
        Assert.DoesNotContain("Restoring test assets", replacementRender);
    }

    [TestMethod]
    public void AnsiTerminal_RenderProgress_ProgressMessageReservesFinalColumn()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 10, windowWidth: 10);
        var terminal = new AnsiTerminal(console);

        terminal.RenderProgress([], [new TerminalProgressMessageState(1, 1, "0123456789ABCDEF")]);

        string renderedMessage = console.Output
            .Split([Environment.NewLine], StringSplitOptions.RemoveEmptyEntries)
            .Single();
        Assert.HasCount(9, renderedMessage);
    }

    [TestMethod]
    public void AnsiTerminal_RenderProgress_ExactWidthProgressMessageIsNotTruncated()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 10, windowWidth: 10);
        var terminal = new AnsiTerminal(console);

        terminal.RenderProgress([], [new TerminalProgressMessageState(1, 1, "012345678")]);

        string renderedMessage = console.Output
            .Split([Environment.NewLine], StringSplitOptions.RemoveEmptyEntries)
            .Single();
        Assert.AreEqual("012345678", renderedMessage);
    }

    [TestMethod]
    public void AnsiTerminal_RenderProgress_WideProgressMessageUsesTerminalCellWidth()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 10, windowWidth: 10);
        var terminal = new AnsiTerminal(console);

        terminal.RenderProgress([], [new TerminalProgressMessageState(1, 1, "界界界界界界界界界")]);

        string renderedMessage = console.Output
            .Split([Environment.NewLine], StringSplitOptions.RemoveEmptyEntries)
            .Single();
        Assert.AreEqual("...界界界", renderedMessage);
    }

    [TestMethod]
    public void AnsiTerminal_RenderProgress_NarrowProgressMessageDoesNotSplitSurrogatePair()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 2, windowWidth: 2);
        var terminal = new AnsiTerminal(console);

        terminal.RenderProgress([], [new TerminalProgressMessageState(1, 1, "😀")]);

        Assert.AreEqual(string.Empty, console.Output.Replace(Environment.NewLine, string.Empty));
    }

    [TestMethod]
    public void AnsiTerminal_RenderProgress_FlagSequenceUsesGraphemeCellWidth()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 6, windowWidth: 6);
        var terminal = new AnsiTerminal(console);

        terminal.RenderProgress([], [new TerminalProgressMessageState(1, 1, "🇩🇪🇪🇸🇫🇷")]);

        string renderedMessage = console.Output
            .Split([Environment.NewLine], StringSplitOptions.RemoveEmptyEntries)
            .Single();
        Assert.AreEqual("...🇫🇷", renderedMessage);
    }

    [TestMethod]
    public void AnsiTerminal_RenderProgress_OneCellBudgetDoesNotRenderFlag()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 2, windowWidth: 2);
        var terminal = new AnsiTerminal(console);

        terminal.RenderProgress([], [new TerminalProgressMessageState(1, 1, "🇺🇸")]);

        Assert.AreEqual(string.Empty, console.Output.Replace(Environment.NewLine, string.Empty));
    }

    [TestMethod]
    public void AnsiTerminal_RenderProgress_MalformedSurrogateUsesReplacementCharacter()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 10, windowWidth: 10);
        var terminal = new AnsiTerminal(console);

        terminal.RenderProgress([], [new TerminalProgressMessageState(1, 1, "\uD83D")]);

        string renderedMessage = console.Output
            .Split([Environment.NewLine], StringSplitOptions.RemoveEmptyEntries)
            .Single();
        Assert.AreEqual("\uFFFD", renderedMessage);
    }

    [TestMethod]
    [DataRow(1, 0)]
    [DataRow(2, 1)]
    [DataRow(3, 2)]
    public void AnsiTerminal_RenderProgress_NarrowTerminalDoesNotWriteReservedColumn(int width, int expectedMessageLength)
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: width, windowWidth: width);
        var terminal = new AnsiTerminal(console);

        terminal.RenderProgress([], [new TerminalProgressMessageState(1, 1, "0123456789")]);

        string renderedMessage = console.Output.Replace(Environment.NewLine, string.Empty);
        Assert.HasCount(expectedMessageLength, renderedMessage);
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_ReservesRowsBelowOutputAndPinsProgressThere()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);

        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));

        // Reserve 2 rows (separator + message) by scrolling the output up, limit scrolling to rows 1-18, then draw
        // rows 19-20 between a cursor save and restore. The cursor never moves up through the output, and nothing
        // below the cursor is erased.
        Assert.AreEqual(
            "␛7␛[r␛8␛D␛D␛[2A␛7␛[1;18r␛8"
            + "␛7␛[?6l␛[19;1H␛[2K␛[20;1H␛[2KRestoring␛8",
            ShowEscape(console.Output));
        Assert.AreEqual(1, console.AtomicWriteCount);
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_SubsequentFramesOnlyRedrawPinnedRows()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));

        int secondFrameStart = console.Output.Length;
        RenderFrame(terminal, new TerminalProgressMessageState(1, 2, "Restored"));
        int thirdFrameStart = console.Output.Length;
        RenderFrame(terminal);

        Assert.AreEqual("␛7␛[?6l␛[19;1H␛[2K␛[20;1H␛[2KRestored␛8", ShowEscape(console.Output[secondFrameStart..thirdFrameStart]));

        // The reserved rows never shrink during the run, shrinking would leave a gap in the output.
        Assert.AreEqual("␛7␛[?6l␛[19;1H␛[2K␛[20;1H␛[2K␛8", ShowEscape(console.Output[thirdFrameStart..]));
        Assert.AreEqual(3, console.AtomicWriteCount);
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_MoreLinesReserveMoreRows()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "A"));

        int secondFrameStart = console.Output.Length;
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "A"), new TerminalProgressMessageState(2, 1, "B"));

        // The previous region is removed before reserving the larger region. The rows that were pinned before scroll
        // into the new pinned rows, which are all redrawn.
        Assert.AreEqual(
            "␛7␛[r␛8␛D␛D␛D␛[3A␛7␛[1;17r␛8"
            + "␛7␛[?6l␛[18;1H␛[2K␛[19;1H␛[2KA␛[20;1H␛[2KB␛8",
            ShowEscape(console.Output[secondFrameStart..]));
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_LinesBeyondAThirdOfTheWindowAreNotShown()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 9);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);

        RenderFrame(
            terminal,
            new TerminalProgressMessageState(1, 1, "A"),
            new TerminalProgressMessageState(2, 1, "B"),
            new TerminalProgressMessageState(3, 1, "C"));

        Assert.AreEqual(
            "␛7␛[r␛8␛D␛D␛D␛[3A␛7␛[1;6r␛8"
            + "␛7␛[?6l␛[7;1H␛[2K␛[8;1H␛[2KA␛[9;1H␛[2KB␛8",
            ShowEscape(console.Output));
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_EraseProgressRestoresFullWindowScrollingOnce()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));

        int eraseStart = console.Output.Length;
        terminal.EraseProgress();
        terminal.EraseProgress();

        // Only the pinned rows are cleared, output below the cursor is kept.
        Assert.AreEqual("␛7␛[?6l␛[r␛[19;1H␛[J␛8", ShowEscape(console.Output[eraseStart..]));
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_EraseProgressAfterResizeKeepsOutputAroundCursor()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));

        // The cursor is in the middle of output, so erasing from it would remove "cdef".
        console.Write("abcdef\rXY");
        console.WindowHeight = 10;
        int eraseStart = console.Output.Length;
        terminal.EraseProgress();

        // The position of the pinned rows is unknown after the resize, so only the scroll region is reset.
        Assert.AreEqual("␛7␛[r␛8", ShowEscape(console.Output[eraseStart..]));
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_EraseProgressAfterWidthOnlyResizeDoesNotClearRows()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));

        // A terminal can reset the scroll region on any resize, after which output can scroll into the pinned rows.
        console.WindowWidth = 30;
        int eraseStart = console.Output.Length;
        terminal.EraseProgress();

        Assert.AreEqual("␛7␛[r␛8", ShowEscape(console.Output[eraseStart..]));
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_ProcessExitAfterWidthOnlyResizeDoesNotClearRows()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));

        console.WindowWidth = 30;
        int exitStart = console.Output.Length;
        terminal.ReleasePinnedRowsOnProcessExit();

        Assert.AreEqual("␛7␛[r␛8", ShowEscape(console.Output[exitStart..]));
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_ProcessExitReleasesPinnedRowsAtomically()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));

        int exitStart = console.Output.Length;
        terminal.ReleasePinnedRowsOnProcessExit();
        int afterExit = console.Output.Length;
        Assert.AreEqual(2, console.AtomicWriteCount);
        RenderFrame(terminal, new TerminalProgressMessageState(1, 2, "Restored"));
        terminal.EraseProgress();

        Assert.AreEqual("␛7␛[?6l␛[r␛[19;1H␛[J␛8", ShowEscape(console.Output[exitStart..afterExit]));

        // Once the process is exiting, progress is not pinned again, so the scroll region stays released.
        Assert.AreEqual(string.Empty, ShowEscape(console.Output[afterExit..]));
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_ProcessExitAfterEraseProgressWritesNothing()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));
        terminal.EraseProgress();

        int exitStart = console.Output.Length;
        terminal.ReleasePinnedRowsOnProcessExit();

        Assert.AreEqual(string.Empty, console.Output[exitStart..]);
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_FrameThatReservesRowsWhileProcessExitsReleasesThemAgain()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);

        // The exit handler runs while a frame that reserves rows is being built, on the thread that builds it, so it
        // cannot wait for the frame, and no rows are pinned yet when it runs.
        terminal.StartUpdate();
        terminal.RenderProgress([], [new TerminalProgressMessageState(1, 1, "Restoring")]);
        terminal.ReleasePinnedRowsOnProcessExit();
        terminal.StopUpdate();

        // The frame sets the scroll region after the handler ran, so it is released once the frame is written.
        Assert.AreEqual(
            "␛7␛[r␛8␛D␛D␛[2A␛7␛[1;18r␛8"
            + "␛7␛[?6l␛[19;1H␛[2K␛[20;1H␛[2KRestoring␛8"
            + "␛7␛[?6l␛[r␛[19;1H␛[J␛8",
            ShowEscape(console.Output));
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_ProcessExitReleasesRowsWhoseReleaseIsNotWritten()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true, processExitBatchWaitTimeout: TimeSpan.Zero);
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));

        // The progress is erased in a batch that is not written yet when the exit handler stops waiting for it, for
        // example because the thread that builds it is blocked. The rows are still pinned on the terminal.
        terminal.StartUpdate();
        terminal.EraseProgress();
        int exitStart = console.Output.Length;
        var exitThread = new Thread(terminal.ReleasePinnedRowsOnProcessExit);
        exitThread.Start();
        exitThread.Join();

        Assert.AreEqual("␛7␛[?6l␛[r␛[19;1H␛[J␛8", ShowEscape(console.Output[exitStart..]));
        terminal.StopUpdate();
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_ProcessExitWaitsForBatchOfAnotherThread()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true, processExitBatchWaitTimeout: TimeSpan.FromSeconds(30));
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));

        terminal.StartUpdate();
        terminal.EraseProgress();
        int exitStart = console.Output.Length;
        var exitThread = new Thread(terminal.ReleasePinnedRowsOnProcessExit);
        exitThread.Start();

        // The handler writes nothing while the batch is built, because the batch may change the pinned rows.
        Assert.IsFalse(exitThread.Join(TimeSpan.FromMilliseconds(100)));
        Assert.AreEqual(string.Empty, console.Output[exitStart..]);

        terminal.StopUpdate();
        Assert.IsTrue(exitThread.Join(TimeSpan.FromSeconds(30)));

        // The batch released the rows, so the handler does not release them again.
        Assert.AreEqual("␛7␛[?6l␛[r␛[19;1H␛[J␛8", ShowEscape(console.Output[exitStart..]));
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_ProcessExitDoesNotWaitForBlockedConsole()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));

        // The console blocks, for example because another thread holds the lock of Console.Out while the process exits.
        using var writeStarted = new ManualResetEventSlim();
        using var unblock = new ManualResetEventSlim();
        console.BeforeAtomicWrite = () =>
        {
            writeStarted.Set();
            unblock.Wait(TestContext.CancellationToken);
        };

        int exitStart = console.Output.Length;
        var exitThread = new Thread(terminal.ReleasePinnedRowsOnProcessExit) { IsBackground = true };
        exitThread.Start();

        try
        {
            Assert.IsTrue(writeStarted.Wait(TimeSpan.FromSeconds(30), TestContext.CancellationToken));
            Assert.IsTrue(exitThread.Join(TimeSpan.FromSeconds(30)), "The exit handler must not wait for a blocked console.");
            Assert.AreEqual(string.Empty, console.Output[exitStart..]);
        }
        finally
        {
            unblock.Set();
        }
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_ProcessExitWaitsForReleaseClaimedByEndingBatch()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true, processExitBatchWaitTimeout: TimeSpan.FromSeconds(30));

        // Block only the release sequence, which is written on the cleanup thread.
        using var releaseStarted = new ManualResetEventSlim();
        using var unblock = new ManualResetEventSlim();
        console.BeforeAtomicWrite = () =>
        {
            if (Thread.CurrentThread.Name == "MTP terminal exit cleanup")
            {
                releaseStarted.Set();
                unblock.Wait(TestContext.CancellationToken);
            }
        };

        // The process starts exiting while the batch thread builds a frame that reserves rows, so the batch claims
        // and releases those rows itself once the frame is written, see FrameThatReservesRowsWhileProcessExits.
        var batchThread = new Thread(() =>
        {
            terminal.StartUpdate();
            terminal.RenderProgress([], [new TerminalProgressMessageState(1, 1, "Restoring")]);
            terminal.ReleasePinnedRowsOnProcessExit();
            terminal.StopUpdate();
        })
        { IsBackground = true };
        batchThread.Start();
        var exitThread = new Thread(terminal.ReleasePinnedRowsOnProcessExit) { IsBackground = true };

        try
        {
            Assert.IsTrue(releaseStarted.Wait(TimeSpan.FromSeconds(30), TestContext.CancellationToken));

            // The rows are already claimed by the batch, whose release is not written yet. The exit handler must not
            // return before it is, because the process would then stop the thread that writes it.
            exitThread.Start();
            Assert.IsFalse(exitThread.Join(TimeSpan.FromMilliseconds(200)), "The exit handler must wait for the release in progress.");
        }
        finally
        {
            unblock.Set();
        }

        Assert.IsTrue(exitThread.Join(TimeSpan.FromSeconds(30)));
        Assert.IsTrue(batchThread.Join(TimeSpan.FromSeconds(30)));
        Assert.AreEqual(
            "␛7␛[r␛8␛D␛D␛[2A␛7␛[1;18r␛8"
            + "␛7␛[?6l␛[19;1H␛[2K␛[20;1H␛[2KRestoring␛8"
            + "␛7␛[?6l␛[r␛[19;1H␛[J␛8",
            ShowEscape(console.Output));
    }

    [TestMethod]
    public void AnsiTerminal_ScrollRegion_WindowResizeReservesRowsForNewSize()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));

        console.WindowHeight = 10;
        int resizedFrameStart = console.Output.Length;
        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));

        // Nothing is erased, because the position of the previous pinned rows is unknown after the resize.
        Assert.AreEqual(
            "␛7␛[r␛8"
            + "␛7␛[r␛8␛D␛D␛[2A␛7␛[1;8r␛8"
            + "␛7␛[?6l␛[9;1H␛[2K␛[10;1H␛[2KRestoring␛8",
            ShowEscape(console.Output[resizedFrameStart..]));
    }

    [TestMethod]
    [DataRow(int.MaxValue)]
    [DataRow(4)]
    public void AnsiTerminal_ScrollRegion_WithoutRoomForProgressRendersNothing(int windowHeight)
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: windowHeight);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);

        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));
        terminal.EraseProgress();

        Assert.AreEqual(string.Empty, console.Output);
    }

    [TestMethod]
    public void AnsiTerminal_WithoutScrollRegion_DoesNotWriteFramesAtomically()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console);

        RenderFrame(terminal, new TerminalProgressMessageState(1, 1, "Restoring"));

        Assert.AreEqual(0, console.AtomicWriteCount);
        Assert.DoesNotContain(AnsiCodes.SaveCursor, console.Output);
    }

    [TestMethod]
    [DataRow(false, "StartUpdate,EraseProgress,AppendLine:user output,RenderProgress,StopUpdate")]
    [DataRow(true, "StartUpdate,AppendLine:user output,RenderProgress,StopUpdate")]
    public void CursorProgressRenderer_OnWrite_ErasesProgressOnlyWithoutScrollRegion(bool useScrollRegion, string expectedEvents)
    {
        var terminal = new RecordingTerminal();
        var renderer = new CursorProgressRenderer(useScrollRegion);

        terminal.StartUpdate();
        renderer.OnWrite(terminal, [], static t => t.AppendLine("user output"));
        terminal.StopUpdate();

        Assert.AreEqual(expectedEvents, string.Join(",", terminal.Events));
    }

    [TestMethod]
    public void TestProgressStateAwareTerminal_ScrollRegion_UserOutputIsWrittenAtCursorWithoutMovingUp()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);
        using var progressAwareTerminal = new TestProgressStateAwareTerminal(terminal, () => true, new CursorProgressRenderer(useScrollRegion: true));
        progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", "message", "Restoring");

        progressAwareTerminal.WriteToTerminal(static t => t.Append("user output"));

        Assert.AreEqual(
            "user output"
            + "␛7␛[r␛8␛D␛D␛[2A␛7␛[1;18r␛8"
            + "␛7␛[?6l␛[19;1H␛[2K␛[20;1H␛[2KRestoring␛8",
            ShowEscape(console.Output));
    }

    [TestMethod]
    public void TestProgressStateAwareTerminal_ScrollRegion_WritesAfterProgressStoppedDoNotPinProgressAgain()
    {
        var console = new StringBuilderConsoleWithCustomWidths(bufferWidth: 20, windowWidth: 20, windowHeight: 20);
        var terminal = new AnsiTerminal(console, useScrollRegion: true);
        using var progressAwareTerminal = new TestProgressStateAwareTerminal(terminal, () => true, new CursorProgressRenderer(useScrollRegion: true));
        progressAwareTerminal.StartShowingProgress(workerCount: 1);
        progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", "message", "Restoring");
        progressAwareTerminal.WriteToTerminal(static t => t.Append("user output"));

        progressAwareTerminal.StopShowingProgress();
        int afterStop = console.Output.Length;
        progressAwareTerminal.UpdateProgressMessage("execution", "instance", "producer", "message", "Restored");
        progressAwareTerminal.WriteToTerminal(static t => t.Append("summary"));

        // The summary is written after the rows were released, without reserving them again.
        Assert.AreEqual("summary", ShowEscape(console.Output[afterStop..]));
    }

    [TestMethod]
    public void TestProgressStateAwareTerminal_CanStopProgressAcrossMultipleSessions()
    {
        var terminal = new RecordingTerminal();
        using var progressAwareTerminal = new TestProgressStateAwareTerminal(terminal, () => true, new CursorProgressRenderer());

        progressAwareTerminal.StartShowingProgress(workerCount: 1);
        progressAwareTerminal.StopShowingProgress();

        progressAwareTerminal.StartShowingProgress(workerCount: 1);
        progressAwareTerminal.StopShowingProgress();

        Assert.HasCount(2, terminal.Events.Where(e => e == "StartBusyIndicator"));
        Assert.HasCount(2, terminal.Events.Where(e => e == "EraseProgress"));
        Assert.HasCount(2, terminal.Events.Where(e => e == "StopBusyIndicator"));
    }

    [TestMethod]
    public async Task TestProgressStateAwareTerminal_RenderFailure_LogsAndSuppressesLoggerFailure()
    {
        var terminal = new RecordingTerminal();
        var renderer = new ThrowingProgressRenderer();
        var logAttempted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock<ILogger> logger = new();
        logger
            .Setup(x => x.Log(LogLevel.Debug, It.IsAny<string>(), null, LoggingExtensions.Formatter))
            .Callback<LogLevel, string, Exception?, Func<string, Exception?, string>>(
                (_, message, _, _) =>
                {
                    Assert.Contains(nameof(InvalidOperationException), message);
                    logAttempted.TrySetResult(true);
                })
            .Throws(new IOException("Logging failed."));
        using var progressAwareTerminal = new TestProgressStateAwareTerminal(terminal, () => true, renderer, logger.Object);

        progressAwareTerminal.StartShowingProgress(workerCount: 1);

        Task completedTask = await Task.WhenAny(logAttempted.Task, Task.Delay(TimeSpan.FromSeconds(5), TestContext.CancellationToken));
        Assert.AreSame(logAttempted.Task, completedTask, "Expected the render failure to be logged.");
        progressAwareTerminal.StopShowingProgress();
        Assert.Contains("EraseProgress", terminal.Events);
    }

    [TestMethod]
    public void TerminalTestReporterOptions_Default_ShowsOutputOnlyForFailedTests()
    {
        var options = new TerminalTestReporterOptions();

        Assert.AreEqual(OutputShowMode.Failed, options.ShowStdout);
        Assert.AreEqual(OutputShowMode.Failed, options.ShowStderr);
    }

    [TestMethod]
    public void NonAnsiTerminal_ShowOutputNone_DoesNotShowOutput()
    {
        string targetFramework = "net8.0";
        string architecture = "x64";
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";

        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowStdout = OutputShowMode.None,
            ShowStderr = OutputShowMode.None,
        });

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        DateTimeOffset endTime = DateTimeOffset.MaxValue;
        terminalReporter.TestExecutionStarted(startTime, 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");

        terminalReporter.TestCompleted("0", testNodeUid: "PassedTest1", "PassedTest1", TestOutcome.Passed, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: "Hello!", errorOutput: "Oh no!");
        terminalReporter.TestCompleted("0", testNodeUid: "FailedTest1", "FailedTest1", TestOutcome.Fail, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: "Tests failed", exception: null, expected: null, actual: null, standardOutput: "Hello!", errorOutput: "Oh no!");

        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(endTime, exitCode: null);

        string output = stringBuilderConsole.Output;

        Assert.DoesNotContain("Standard output", output);
        Assert.DoesNotContain("Error output", output);
        Assert.DoesNotContain("Hello!", output);
        Assert.DoesNotContain("Oh no!", output);
    }

    [TestMethod]
    public void NonAnsiTerminal_ShowOutputFailed_ShowsOutputOnlyForFailedTests()
    {
        string targetFramework = "net8.0";
        string architecture = "x64";
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";

        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowStdout = OutputShowMode.Failed,
            ShowStderr = OutputShowMode.Failed,
        });

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        DateTimeOffset endTime = DateTimeOffset.MaxValue;
        terminalReporter.TestExecutionStarted(startTime, 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");

        terminalReporter.TestCompleted("0", testNodeUid: "PassedTest1", "PassedTest1", TestOutcome.Passed, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: "passed-stdout", errorOutput: "passed-stderr");
        terminalReporter.TestCompleted("0", testNodeUid: "FailedTest1", "FailedTest1", TestOutcome.Fail, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: "Tests failed", exception: null, expected: null, actual: null, standardOutput: "failed-stdout", errorOutput: "failed-stderr");

        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(endTime, exitCode: null);

        string output = stringBuilderConsole.Output;

        // stdout/stderr for passed tests should NOT appear
        Assert.DoesNotContain("passed-stdout", output);
        Assert.DoesNotContain("passed-stderr", output);

        // stdout/stderr for failed tests SHOULD appear
        Assert.Contains("failed-stdout", output);
        Assert.Contains("failed-stderr", output);
    }

    // --show-test-results defaults (no explicit --output/--show-test-results): failed + skipped are rendered,
    // passed is not. This mirrors the resolution TerminalOutputDevice.GetShowTestResultsVisibility falls back to
    // when neither option is present.
    [TestMethod]
    public void TerminalTestReporter_ShowTestResultsFailedAndSkipped_HidesPassedResultBlockAndItsAttachedOutput()
    {
        string assembly = "assembly.dll";
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.Failed | TestResultVisibility.Skipped,
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,

            // All/All so that a leaking passed-test stream can only be explained by a rendering bug, not by
            // --show-stdout/--show-stderr filtering.
            ShowStdout = OutputShowMode.All,
            ShowStderr = OutputShowMode.All,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted(assembly, "net8.0", "x64", "0", "0");

        terminalReporter.TestCompleted("0", testNodeUid: "PassedTest1", "PassedTest1", TestOutcome.Passed, TimeSpan.FromSeconds(1),
            informativeMessage: "passed-info", errorMessage: null, exception: null, expected: null, actual: null, standardOutput: "passed-stdout", errorOutput: "passed-stderr");
        terminalReporter.TestCompleted("0", testNodeUid: "FailedTest1", "FailedTest1", TestOutcome.Fail, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: "boom", exception: null, expected: null, actual: null, standardOutput: "failed-stdout", errorOutput: "failed-stderr");
        terminalReporter.TestCompleted("0", testNodeUid: "SkippedTest1", "SkippedTest1", TestOutcome.Skipped, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: "skipped-stdout", errorOutput: "skipped-stderr");

        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: null);

        string output = stringBuilderConsole.Output;

        // The whole passed-test block is suppressed, including its informative message and attached streams: a
        // hidden outcome must not leave an orphan "Standard output"/"Error output" section behind.
        Assert.DoesNotContain("PassedTest1", output);
        Assert.DoesNotContain("passed-info", output);
        Assert.DoesNotContain("passed-stdout", output);
        Assert.DoesNotContain("passed-stderr", output);

        // Failed and skipped results, and their attached output, are rendered in full.
        Assert.Contains("FailedTest1", output);
        Assert.Contains("failed-stdout", output);
        Assert.Contains("failed-stderr", output);
        Assert.Contains("SkippedTest1", output);
        Assert.Contains("skipped-stdout", output);
        Assert.Contains("skipped-stderr", output);

        // Summary counts are unaffected by the hidden outcome: bookkeeping runs before the visibility check.
        Assert.Contains("  total: 3", output);
        Assert.Contains("  failed: 1", output);
        Assert.Contains("  succeeded: 1", output);
        Assert.Contains("  skipped: 1", output);
    }

    // --show-test-results failed groups TestOutcome.Fail, Error, Timeout, and Canceled together: all four
    // "failure-like" outcomes render, or are suppressed, as one unit. The parameter is typed object (rather than
    // the internal TestOutcome) because a public/internal-parameter mismatch (CS0051) is not allowed even within
    // the same assembly, and MSTest's own [TestMethod] discovery requires a public method.
    [TestMethod]
    [DataRow(TestOutcome.Fail)]
    [DataRow(TestOutcome.Error)]
    [DataRow(TestOutcome.Timeout)]
    [DataRow(TestOutcome.Canceled)]
    public void TerminalTestReporter_ShowTestResultsFailedOnly_RendersEveryFailureLikeOutcome(object outcomeArg)
    {
        var outcome = (TestOutcome)outcomeArg;
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.Failed,
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted("assembly.dll", "net8.0", "x64", "0", "0");

        terminalReporter.TestCompleted("0", testNodeUid: "PassedTest1", "PassedTest1", TestOutcome.Passed, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.TestCompleted("0", testNodeUid: "SkippedTest1", "SkippedTest1", TestOutcome.Skipped, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.TestCompleted("0", testNodeUid: "FailureLikeTest1", "FailureLikeTest1", outcome, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: "boom", exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);

        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: null);

        string output = stringBuilderConsole.Output;

        Assert.DoesNotContain("PassedTest1", output);
        Assert.DoesNotContain("SkippedTest1", output);
        Assert.Contains("FailureLikeTest1", output);
        Assert.Contains("  total: 3", output);
        Assert.Contains("  failed: 1", output);
        Assert.Contains("  succeeded: 1", output);
        Assert.Contains("  skipped: 1", output);
    }

    // 'none' (modeled here as TestResultVisibility.None, the flags union the parser resolves 'none' to) suppresses
    // every per-test result block while leaving the run summary — verdict and total/failed/succeeded/skipped
    // counts — untouched.
    [TestMethod]
    public void TerminalTestReporter_ShowTestResultsNone_SuppressesEveryResultBlockButKeepsSummary()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.None,
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted("assembly.dll", "net8.0", "x64", "0", "0");

        terminalReporter.TestCompleted("0", testNodeUid: "PassedTest1", "PassedTest1", TestOutcome.Passed, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.TestCompleted("0", testNodeUid: "FailedTest1", "FailedTest1", TestOutcome.Fail, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: "boom", exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.TestCompleted("0", testNodeUid: "SkippedTest1", "SkippedTest1", TestOutcome.Skipped, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);

        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: null);

        string output = stringBuilderConsole.Output;

        Assert.DoesNotContain("PassedTest1", output);
        Assert.DoesNotContain("FailedTest1", output);
        Assert.DoesNotContain("SkippedTest1", output);

        Assert.Contains("  total: 3", output);
        Assert.Contains("  failed: 1", output);
        Assert.Contains("  succeeded: 1", output);
        Assert.Contains("  skipped: 1", output);
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenNoEntries_WritesNothing()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);

        reporter.AppendCoverageSummary([], []);

        Assert.AreEqual(string.Empty, console.Output);
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenThresholdPasses_RendersPassedComparison()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        TestCoverageThresholdMessage threshold = CreateThreshold(
            CoverageScope.Overall, CoverageMetric.Line, CoverageAggregation.Minimum,
            actual: 85.5, required: 80, aggregatedOver: CoverageScopeLevel.Module);

        reporter.AppendCoverageSummary([], [threshold]);

        Assert.AreEqual(
            """

              Coverage Threshold Results:
                Total - Line (Minimum over Module): 85.5% >= 80.0% threshold

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenThresholdFails_RendersFailedComparison()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        TestCoverageThresholdMessage threshold = CreateThreshold(
            CoverageScope.Overall, CoverageMetric.Branch, CoverageAggregation.Total,
            actual: 75, required: 80, aggregatedOver: CoverageScopeLevel.Module);

        reporter.AppendCoverageSummary([], [threshold]);

        Assert.AreEqual(
            """

              Coverage Threshold Results:
                Total - Branch (Total over Module): 75.0% < 80.0% threshold

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenRoundedValuesWouldLookEqual_UsesEnoughPrecision()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        TestCoverageThresholdMessage threshold = CreateThreshold(
            CoverageScope.Overall, CoverageMetric.Line, CoverageAggregation.None,
            actual: 79.96, required: 80);

        reporter.AppendCoverageSummary([], [threshold]);

        string actual = 79.96d.ToString("G17", CultureInfo.InvariantCulture);
        string required = 80d.ToString("G17", CultureInfo.InvariantCulture);
        Assert.AreEqual(
            $"""

              Coverage Threshold Results:
                Total - Line: {actual}% < {required}% threshold

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenExactFailureCannotBeRepresentedAsDouble_ExplainsRounding()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        TestCoverageThresholdMessage threshold = new(
            new SessionUid("session"), CoverageMetric.Line, 49.92m, 49.920000000000000000000000001m,
            hasCoverableData: true, producerId: "platform", passed: false);

        reporter.AppendCoverageSummary([], [threshold]);

        Assert.AreEqual(
            """

              Coverage Threshold Results:
                Total - Line: Coverage is below the required threshold (the percentages round to the same value).

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    [DataRow(true, false, "No coverable data (failed by policy)")]
    [DataRow(false, true, "No coverable data (passed by policy)")]
    public void AppendCoverageSummary_WhenThresholdHasNoData_RendersPolicyResult(
        bool treatNoDataAsFailure,
        bool expectedPassed,
        string expectedText)
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        var threshold = new TestCoverageThresholdMessage(
            new SessionUid("session"),
            CoverageScope.Overall,
            CoverageMetric.Line,
            CoverageAggregation.None,
            actualPercentage: double.NaN,
            requiredPercentage: 80,
            hasCoverableData: false,
            producerId: "producer",
            treatNoDataAsFailure: treatNoDataAsFailure);

        reporter.AppendCoverageSummary([], [threshold]);

        Assert.AreEqual(expectedPassed, threshold.Passed);
        Assert.AreEqual(
            $"""

              Coverage Threshold Results:
                Total - Line: {expectedText}

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenCoverageMetricHasNoData_RendersNAWithoutPercent()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        var summary = new CoverageScopeSummary(
            new SessionUid("session"),
            CoverageScope.Overall,
            [new CoverageMetricResult(CoverageMetric.Line, coveredCount: 0, coverableCount: 0, producerId: "producer")]);

        reporter.AppendCoverageSummary([summary], []);

        Assert.AreEqual(
            """

              Code Coverage Summary:
                Total - Line: N/A

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenThresholdOnly_DoesNotEmitDoubleBlankLineBeforeHeading()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        TestCoverageThresholdMessage threshold = CreateThreshold(
            CoverageScope.Overall, CoverageMetric.Branch, CoverageAggregation.Total,
            actual: 75, required: 80, aggregatedOver: CoverageScopeLevel.Module);

        reporter.AppendCoverageSummary([], [threshold]);

        Assert.AreEqual(
            """

              Coverage Threshold Results:
                Total - Branch (Total over Module): 75.0% < 80.0% threshold

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenMixedThresholds_RendersBothPassAndFail()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        TestCoverageThresholdMessage passing = CreateThreshold(
            CoverageScope.Overall, CoverageMetric.Line, CoverageAggregation.Minimum,
            actual: 90, required: 80, aggregatedOver: CoverageScopeLevel.Module);
        TestCoverageThresholdMessage failing = CreateThreshold(
            CoverageScope.Overall, CoverageMetric.Method, CoverageAggregation.Average,
            actual: 70, required: 80, aggregatedOver: CoverageScopeLevel.Type);

        reporter.AppendCoverageSummary([], [passing, failing]);

        Assert.AreEqual(
            """

              Coverage Threshold Results:
                Total - Line (Minimum over Module): 90.0% >= 80.0% threshold
                Total - Method (Average over Type): 70.0% < 80.0% threshold

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_WithForceAnsi_ColorsPassedGreenAndFailedRed()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console, AnsiMode.ForceAnsi);
        TestCoverageThresholdMessage passing = CreateThreshold(
            CoverageScope.Overall, CoverageMetric.Line, CoverageAggregation.None, actual: 90, required: 80);
        TestCoverageThresholdMessage failing = CreateThreshold(
            CoverageScope.Overall, CoverageMetric.Branch, CoverageAggregation.None, actual: 70, required: 80);

        reporter.AppendCoverageSummary([], [passing, failing]);

        string escaped = ShowEscape(console.Output)!;
        Assert.AreEqual(
            """

              Coverage Threshold Results:
            ␛[32m    Total - Line: 90.0% >= 80.0% threshold
            ␛[m␛[31m    Total - Branch: 70.0% < 80.0% threshold
            ␛[m
            """.Replace("\r\n", "\n"),
            escaped.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenScopesPresent_RendersPercentagesFromCounts()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        var overall = new CoverageScopeSummary(
            new SessionUid("session"),
            CoverageScope.Overall,
            [new CoverageMetricResult(CoverageMetric.Line, coveredCount: 855, coverableCount: 1000, producerId: "producer")]);
        var module = new CoverageScopeSummary(
            new SessionUid("session"),
            new CoverageScope(CoverageScopeLevel.Module, "MyModule.dll"),
            [new CoverageMetricResult(CoverageMetric.Branch, coveredCount: 3, coverableCount: 4, producerId: "producer")]);

        reporter.AppendCoverageSummary([overall, module], []);

        Assert.AreEqual(
            """

              Code Coverage Summary:
                Total - Line: 85.5%
                MyModule.dll - Branch: 75.0%

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    [DataRow((int)AnsiMode.NoAnsi)]
    [DataRow((int)AnsiMode.ForceAnsi)]
    public void AppendCoverageSummary_WhenScopeHasMultipleMetrics_RendersOneLinePerScope(int ansiMode)
    {
        var console = new StringBuilderConsole();
        using TerminalTestReporter reporter = CreateCoverageReporter(console, (AnsiMode)ansiMode);
        var overall = new CoverageScopeSummary(
            new SessionUid("session"),
            CoverageScope.Overall,
            [
                new CoverageMetricResult(CoverageMetric.Line, coveredCount: 508, coverableCount: 1000, producerId: "producer"),
                new CoverageMetricResult(CoverageMetric.Block, coveredCount: 516, coverableCount: 1000, producerId: "producer"),
            ]);
        var module = new CoverageScopeSummary(
            new SessionUid("session"),
            new CoverageScope(CoverageScopeLevel.Module, "MyModule.dll"),
            [
                new CoverageMetricResult(CoverageMetric.Line, coveredCount: 3, coverableCount: 4, producerId: "producer"),
                new CoverageMetricResult(CoverageMetric.Block, coveredCount: 0, coverableCount: 0, producerId: "producer"),
            ]);

        reporter.AppendCoverageSummary([overall, module], []);

        Assert.AreEqual(
            """

              Code Coverage Summary:
                Total - Line: 50.8%, Block: 51.6%
                MyModule.dll - Line: 75.0%, Block: N/A

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenScopeHasNoMetrics_DoesNotRenderAnEmptyEntry()
    {
        var console = new StringBuilderConsole();
        using TerminalTestReporter reporter = CreateCoverageReporter(console);
        var empty = new CoverageScopeSummary(new SessionUid("session"), CoverageScope.Overall, []);
        var module = new CoverageScopeSummary(
            new SessionUid("session"),
            new CoverageScope(CoverageScopeLevel.Module, "MyModule.dll"),
            [new CoverageMetricResult(CoverageMetric.Line, coveredCount: 3, coverableCount: 4, producerId: "producer")]);

        reporter.AppendCoverageSummary([empty, module], []);

        Assert.AreEqual(
            """

              Code Coverage Summary:
                MyModule.dll - Line: 75.0%

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenOnlyDetailedScopes_WritesNothing()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        var summary = new CoverageScopeSummary(
            new SessionUid("session"),
            new CoverageScope(CoverageScopeLevel.Type, "MyNamespace.MyType"),
            [new CoverageMetricResult(CoverageMetric.Line, coveredCount: 8, coverableCount: 10, producerId: "producer")]);

        reporter.AppendCoverageSummary([summary], []);

        Assert.AreEqual(string.Empty, console.Output);
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenThresholdHasNamedScopeAndPopulation_RendersBothLabels()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        TestCoverageThresholdMessage threshold = CreateThreshold(
            new CoverageScope(CoverageScopeLevel.Module, "MyModule.dll"),
            CoverageMetric.Line,
            CoverageAggregation.Minimum,
            actual: 81,
            required: 80,
            aggregatedOver: CoverageScopeLevel.File);

        reporter.AppendCoverageSummary([], [threshold]);

        Assert.AreEqual(
            """

              Coverage Threshold Results:
                MyModule.dll - Line (Minimum over File): 81.0% >= 80.0% threshold

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenScopeAndCustomMetricContainControls_NormalizesLabels()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        var summary = new CoverageScopeSummary(
            new SessionUid("session"),
            new CoverageScope(CoverageScopeLevel.Module, "Module\nName"),
            [
                new CoverageMetricResult(
                CoverageMetric.Custom,
                coveredCount: 1,
                coverableCount: 2,
                producerId: "producer",
                customMetricName: "MC/DC\tMetric"),
            ]);

        reporter.AppendCoverageSummary([summary], []);

        Assert.AreEqual(
            """

              Code Coverage Summary:
                Module␊Name - MC/DC␉Metric: 50.0%

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenMetricLabelIsDuplicated_IncludesNormalizedProducerIds()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        var summary = new CoverageScopeSummary(
            new SessionUid("session"),
            CoverageScope.Overall,
            [
                new CoverageMetricResult(CoverageMetric.Line, coveredCount: 8, coverableCount: 10, producerId: "producer-a"),
                new CoverageMetricResult(CoverageMetric.Line, coveredCount: 7, coverableCount: 10, producerId: "producer\nb"),
                new CoverageMetricResult(CoverageMetric.Branch, coveredCount: 6, coverableCount: 10, producerId: "producer-a"),
            ]);

        reporter.AppendCoverageSummary([summary], []);

        Assert.AreEqual(
            """

              Code Coverage Summary:
                Total - Line [producer-a]: 80.0%, Line [producer␊b]: 70.0%, Branch: 60.0%

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_WhenThresholdLabelIsDuplicated_IncludesNormalizedProducerIds()
    {
        var console = new StringBuilderConsole();
        TerminalTestReporter reporter = CreateCoverageReporter(console);
        TestCoverageThresholdMessage first = new(
            new SessionUid("session"),
            CoverageScope.Overall,
            CoverageMetric.Line,
            CoverageAggregation.Total,
            actualPercentage: 90,
            requiredPercentage: 80,
            hasCoverableData: true,
            producerId: "producer-a",
            aggregatedOver: CoverageScopeLevel.Module);
        TestCoverageThresholdMessage second = new(
            new SessionUid("session"),
            CoverageScope.Overall,
            CoverageMetric.Line,
            CoverageAggregation.Total,
            actualPercentage: 85,
            requiredPercentage: 80,
            hasCoverableData: true,
            producerId: "producer\nb",
            aggregatedOver: CoverageScopeLevel.Module);
        TestCoverageThresholdMessage unique = CreateThreshold(
            CoverageScope.Overall,
            CoverageMetric.Branch,
            CoverageAggregation.None,
            actual: 90,
            required: 80);

        reporter.AppendCoverageSummary([], [first, second, unique]);

        Assert.AreEqual(
            """

              Coverage Threshold Results:
                Total - Line (Total over Module) [producer-a]: 90.0% >= 80.0% threshold
                Total - Line (Total over Module) [producer␊b]: 85.0% >= 80.0% threshold
                Total - Branch: 90.0% >= 80.0% threshold

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void AppendCoverageSummary_NonInvariantCurrentCulture_UsesInvariantCoverageNumbers()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var console = new StringBuilderConsole();
            TerminalTestReporter reporter = CreateCoverageReporter(console);
            var summary = new CoverageScopeSummary(
                new SessionUid("session"),
                CoverageScope.Overall,
                [new CoverageMetricResult(CoverageMetric.Line, coveredCount: 1, coverableCount: 2, producerId: "producer")]);
            TestCoverageThresholdMessage threshold = CreateThreshold(
                CoverageScope.Overall,
                CoverageMetric.Line,
                CoverageAggregation.None,
                actual: 79.5,
                required: 80);

            reporter.AppendCoverageSummary([summary], [threshold]);

            Assert.AreEqual(
                """

                  Code Coverage Summary:
                    Total - Line: 50.0%

                  Coverage Threshold Results:
                    Total - Line: 79.5% < 80.0% threshold

                """.Replace("\r\n", "\n"),
                console.Output.Replace("\r\n", "\n"));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    private static TestCoverageThresholdMessage CreateThreshold(
        CoverageScope scope,
        CoverageMetric metric,
        CoverageAggregation aggregation,
        double actual,
        double required,
        CoverageScopeLevel? aggregatedOver = null)
        => new(
            new SessionUid("session"),
            scope,
            metric,
            aggregation,
            actual,
            required,
            hasCoverableData: true,
            producerId: "producer",
            aggregatedOver: aggregatedOver);

    private static TerminalTestReporter CreateCoverageReporter(StringBuilderConsole console, AnsiMode ansiMode = AnsiMode.NoAnsi)
        => new(console, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            AnsiMode = ansiMode,
            ShowProgress = () => false,
        });

    private static string? ShowEscape(string? text)
    {
        string visibleEsc = "\x241b";
        return text?.Replace(AnsiCodes.Esc, visibleEsc);
    }

    private static void RenderFrame(AnsiTerminal terminal, params TerminalProgressMessageState[] messages)
    {
        terminal.StartUpdate();
        terminal.RenderProgress([], messages);
        terminal.StopUpdate();
    }

    internal sealed class StopwatchFactory
    {
        private TimeSpan _currentTime = TimeSpan.Zero;

        public void AddTime(TimeSpan time) => _currentTime += time;

        public IStopwatch CreateStopwatch() => new MockStopwatch(this, _currentTime);

        internal sealed class MockStopwatch : IStopwatch
        {
            private readonly StopwatchFactory _factory;

            public MockStopwatch(StopwatchFactory factory, TimeSpan startTime)
            {
                _factory = factory;
                StartTime = startTime;
            }

            private TimeSpan StartTime { get; }

            public TimeSpan Elapsed => _factory._currentTime - StartTime;

            public void Start()
            {
            }

            public void Stop()
            {
            }
        }
    }

    internal class StringBuilderConsole : IConsole
    {
        private readonly StringBuilder _output = new();

        public int BufferHeight => int.MaxValue;

        public int BufferWidth => int.MaxValue;

        public int WindowHeight => int.MaxValue;

        public int WindowWidth => int.MaxValue;

        public bool IsOutputRedirected => false;

        public string Output => _output.ToString();

        public event ConsoleCancelEventHandler? CancelKeyPress = (sender, e) => { };

        public void Clear() => throw new NotImplementedException();

        public ConsoleColor GetForegroundColor() => ConsoleColor.White;

        public void SetForegroundColor(ConsoleColor color)
        {
            // do nothing
        }

        public void Write(string? value) => _output.Append(value);

        public void Write(StringBuilder value) => _output.Append(value.ToString());

        public void WriteAtomically(StringBuilder value) => _output.Append(value);

        public void Write(char value) => _output.Append(value);

        public void WriteLine() => _output.AppendLine();

        public void WriteLine(string? value) => _output.AppendLine(value);
    }

    internal class StringBuilderTerminal : ITerminal
    {
        private readonly StringBuilder _stringBuilder;

        public StringBuilderTerminal()
            => _stringBuilder = new();

        public string Output => _stringBuilder.ToString();

        public int Width => throw new NotImplementedException();

        public int Height => throw new NotImplementedException();

        public void Append(char value) => _stringBuilder.Append(value);

        public void Append(string value) => _stringBuilder.Append(value);

        public void AppendLine() => _stringBuilder.AppendLine();

        public void AppendLine(string value) => _stringBuilder.AppendLine(value);

        public void AppendLink(string path, int? lineNumber)
        {
            _stringBuilder.Append(path);
            _stringBuilder.Append(':');
            _stringBuilder.Append(lineNumber);
        }

        public void EraseProgress() => throw new NotImplementedException();

        public void HideCursor() => throw new NotImplementedException();

        public void RenderProgress(TestProgressState?[] progress, TerminalProgressMessageState[] messages) => throw new NotImplementedException();

        public void ResetColor()
        {
            // do nothing
        }

        public void SetColor(TerminalColor color)
        {
            // do nothing
        }

        public void ShowCursor() => throw new NotImplementedException();

        public void StartBusyIndicator() => throw new NotImplementedException();

        public void StartUpdate() => throw new NotImplementedException();

        public void StopBusyIndicator() => throw new NotImplementedException();

        public void StopUpdate() => throw new NotImplementedException();
    }

    private sealed class RecordingTerminal : ITerminal
    {
        public List<string> Events { get; } = [];

        public int Width => int.MaxValue;

        public int Height { get; set; } = int.MaxValue;

        public void Append(char value) => Events.Add($"Append:{value}");

        public void Append(string value) => Events.Add($"Append:{value}");

        public void AppendLine() => Events.Add("AppendLine");

        public void AppendLine(string value) => Events.Add($"AppendLine:{value}");

        public void AppendLink(string path, int? lineNumber) => Events.Add("AppendLink");

        public void EraseProgress() => Events.Add("EraseProgress");

        public void HideCursor() => Events.Add("HideCursor");

        public void MoveCursorUp(int lineCount) => Events.Add($"MoveCursorUp:{lineCount}");

        public void RenderProgress(TestProgressState?[] progress, TerminalProgressMessageState[] messages) => Events.Add("RenderProgress");

        public void ResetColor() => Events.Add("ResetColor");

        public void SetColor(TerminalColor color) => Events.Add($"SetColor:{color}");

        public void SetCursorHorizontal(int position) => Events.Add($"SetCursorHorizontal:{position}");

        public void ShowCursor() => Events.Add("ShowCursor");

        public void StartBusyIndicator() => Events.Add("StartBusyIndicator");

        public void StartUpdate() => Events.Add("StartUpdate");

        public void StopBusyIndicator() => Events.Add("StopBusyIndicator");

        public void StopUpdate() => Events.Add("StopUpdate");
    }

    private sealed class RecordingProgressRenderer : IProgressRenderer
    {
        public TimeSpan TickInterval => TimeSpan.FromDays(1);

        public TerminalProgressMessageState[] Messages { get; private set; } = [];

        public void OnStart()
        {
        }

        public void OnTick(ITerminal terminal, TestProgressState?[] progressItems, TerminalProgressMessageState[]? messages = null)
            => Messages = messages ?? [];

        public void OnWrite(
            ITerminal terminal,
            TestProgressState?[] progressItems,
            Action<ITerminal> write,
            TerminalProgressMessageState[]? messages = null)
        {
            Messages = messages ?? [];
            write(terminal);
        }

        public void OnTestCompleted()
        {
        }
    }

    private sealed class ThrowingProgressRenderer : IProgressRenderer
    {
        public TimeSpan TickInterval => TimeSpan.FromMilliseconds(1);

        public void OnStart()
        {
        }

        public void OnTick(ITerminal terminal, TestProgressState?[] progressItems, TerminalProgressMessageState[]? messages = null)
            => throw new InvalidOperationException("Rendering failed.");

        public void OnWrite(
            ITerminal terminal,
            TestProgressState?[] progressItems,
            Action<ITerminal> write,
            TerminalProgressMessageState[]? messages = null)
            => write(terminal);

        public void OnTestCompleted()
        {
        }
    }

    private class StackTraceException : Exception
    {
        public StackTraceException(string stackTrace) => StackTrace = stackTrace;

        public override string? StackTrace { get; }
    }

    // Test data for all C0 control characters (U+0000-U+001F) that are normalized
    [DataRow('\x0000', '\x2400', "NULL")]
    [DataRow('\x0001', '\x2401', "START OF HEADING")]
    [DataRow('\x0002', '\x2402', "START OF TEXT")]
    [DataRow('\x0003', '\x2403', "END OF TEXT")]
    [DataRow('\x0004', '\x2404', "END OF TRANSMISSION")]
    [DataRow('\x0005', '\x2405', "ENQUIRY")]
    [DataRow('\x0006', '\x2406', "ACKNOWLEDGE")]
    [DataRow('\x0007', '\x2407', "BELL")]
    [DataRow('\x0008', '\x2408', "BACKSPACE")]
    [DataRow('\t', '\x2409', "TAB")]
    [DataRow('\n', '\x240A', "LINE FEED")]
    [DataRow('\x000B', '\x240B', "VERTICAL TAB")]
    [DataRow('\x000C', '\x240C', "FORM FEED")]
    [DataRow('\r', '\x240D', "CARRIAGE RETURN")]
    [DataRow('\x000E', '\x240E', "SHIFT OUT")]
    [DataRow('\x000F', '\x240F', "SHIFT IN")]
    [DataRow('\x0010', '\x2410', "DATA LINK ESCAPE")]
    [DataRow('\x0011', '\x2411', "DEVICE CONTROL ONE")]
    [DataRow('\x0012', '\x2412', "DEVICE CONTROL TWO")]
    [DataRow('\x0013', '\x2413', "DEVICE CONTROL THREE")]
    [DataRow('\x0014', '\x2414', "DEVICE CONTROL FOUR")]
    [DataRow('\x0015', '\x2415', "NEGATIVE ACKNOWLEDGE")]
    [DataRow('\x0016', '\x2416', "SYNCHRONOUS IDLE")]
    [DataRow('\x0017', '\x2417', "END OF TRANSMISSION BLOCK")]
    [DataRow('\x0018', '\x2418', "CANCEL")]
    [DataRow('\x0019', '\x2419', "END OF MEDIUM")]
    [DataRow('\x001A', '\x241A', "SUBSTITUTE")]
    [DataRow('\x001B', '\x241B', "ESCAPE")]
    [DataRow('\x001C', '\x241C', "FILE SEPARATOR")]
    [DataRow('\x001D', '\x241D', "GROUP SEPARATOR")]
    [DataRow('\x001E', '\x241E', "RECORD SEPARATOR")]
    [DataRow('\x001F', '\x241F', "UNIT SEPARATOR")]
    [TestMethod]
    public void TestDisplayNames_WithControlCharacters_AreNormalized(char controlChar, char expectedChar, string charName)
    {
        string targetFramework = "net8.0";
        string architecture = "x64";
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";

        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
        });

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        DateTimeOffset endTime = DateTimeOffset.MaxValue;
        terminalReporter.TestExecutionStarted(startTime, 1, isDiscovery: false, isHelp: false, isRetry: false);

        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");

        // Test display name with the specific control character
        string testDisplayName = $"Test{controlChar}Name";
        terminalReporter.TestCompleted("0", testNodeUid: "Test1", testDisplayName, TestOutcome.Passed, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);

        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(endTime, exitCode: null);

        string output = stringBuilderConsole.Output;

        // Verify that the control character is replaced with its Unicode control picture
        string normalizedDisplayName = $"Test{expectedChar}Name";
        Assert.Contains(normalizedDisplayName, output, $"{charName} should be replaced with {expectedChar}");

        // Verify that the literal control character is not present in the test display name
        // Note: We skip this assertion for whitespace characters (\t, \n, \r) because these
        // characters naturally appear in console output formatting (e.g., line breaks between tests)
        // and asserting their complete absence would cause false positives
        string literalDisplayName = $"Test{controlChar}Name";
        bool isWhitespaceChar = controlChar is '\t' or '\n' or '\r';
        if (!isWhitespaceChar)
        {
            Assert.DoesNotContain(literalDisplayName, output, $"Literal {charName} should not be present in test display name");
        }
    }

    // Test data for all C0 control characters (U+0000-U+001F) that are normalized
    [DataRow('\x0000', '\x2400', "NULL")]
    [DataRow('\x0001', '\x2401', "START OF HEADING")]
    [DataRow('\x0002', '\x2402', "START OF TEXT")]
    [DataRow('\x0003', '\x2403', "END OF TEXT")]
    [DataRow('\x0004', '\x2404', "END OF TRANSMISSION")]
    [DataRow('\x0005', '\x2405', "ENQUIRY")]
    [DataRow('\x0006', '\x2406', "ACKNOWLEDGE")]
    [DataRow('\x0007', '\x2407', "BELL")]
    [DataRow('\x0008', '\x2408', "BACKSPACE")]
    [DataRow('\t', '\x2409', "TAB")]
    [DataRow('\n', '\x240A', "LINE FEED")]
    [DataRow('\x000B', '\x240B', "VERTICAL TAB")]
    [DataRow('\x000C', '\x240C', "FORM FEED")]
    [DataRow('\r', '\x240D', "CARRIAGE RETURN")]
    [DataRow('\x000E', '\x240E', "SHIFT OUT")]
    [DataRow('\x000F', '\x240F', "SHIFT IN")]
    [DataRow('\x0010', '\x2410', "DATA LINK ESCAPE")]
    [DataRow('\x0011', '\x2411', "DEVICE CONTROL ONE")]
    [DataRow('\x0012', '\x2412', "DEVICE CONTROL TWO")]
    [DataRow('\x0013', '\x2413', "DEVICE CONTROL THREE")]
    [DataRow('\x0014', '\x2414', "DEVICE CONTROL FOUR")]
    [DataRow('\x0015', '\x2415', "NEGATIVE ACKNOWLEDGE")]
    [DataRow('\x0016', '\x2416', "SYNCHRONOUS IDLE")]
    [DataRow('\x0017', '\x2417', "END OF TRANSMISSION BLOCK")]
    [DataRow('\x0018', '\x2418', "CANCEL")]
    [DataRow('\x0019', '\x2419', "END OF MEDIUM")]
    [DataRow('\x001A', '\x241A', "SUBSTITUTE")]
    [DataRow('\x001B', '\x241B', "ESCAPE")]
    [DataRow('\x001C', '\x241C', "FILE SEPARATOR")]
    [DataRow('\x001D', '\x241D', "GROUP SEPARATOR")]
    [DataRow('\x001E', '\x241E', "RECORD SEPARATOR")]
    [DataRow('\x001F', '\x241F', "UNIT SEPARATOR")]
    [TestMethod]
    public void TestDiscovery_WithControlCharacters_AreNormalized(char controlChar, char expectedChar, string charName)
    {
        string targetFramework = "net8.0";
        string architecture = "x64";
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";

        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
        });

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        DateTimeOffset endTime = DateTimeOffset.MaxValue;
        terminalReporter.TestExecutionStarted(startTime, 1, isDiscovery: true, isHelp: false, isRetry: false);

        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");

        // Test discovery with the specific control character
        string testDisplayName = $"Test{controlChar}Name";
        terminalReporter.TestDiscovered("0", testDisplayName);

        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(endTime, exitCode: null);

        string output = stringBuilderConsole.Output;

        // Verify that the control character is replaced with its Unicode control picture
        string normalizedDisplayName = $"Test{expectedChar}Name";
        Assert.Contains(normalizedDisplayName, output, $"{charName} should be replaced with {expectedChar} in discovery");

        // Verify that the literal control character is not present in the test display name
        // Note: We skip this assertion for whitespace characters (\t, \n, \r) because these
        // characters naturally appear in console output formatting (e.g., line breaks between tests)
        // and asserting their complete absence would cause false positives
        string literalDisplayName = $"Test{controlChar}Name";
        bool isWhitespaceChar = controlChar is '\t' or '\n' or '\r';
        if (!isWhitespaceChar)
        {
            Assert.DoesNotContain(literalDisplayName, output, $"Literal {charName} should not be present in test display name");
        }
    }

    [TestMethod]
    public void TestProgressState_WhenCreatedWithDiscoveryTrue_ShouldHaveIsDiscoveryTrue()
    {
        // Arrange
        var stopwatch = new StopwatchFactory.MockStopwatch(new StopwatchFactory(), TimeSpan.Zero);

        // Act
        var progressState = new TestProgressState(1, "test.dll", "net8.0", "x64", stopwatch, isDiscovery: true);

        // Assert
        Assert.IsTrue(progressState.IsDiscovery);
        Assert.AreEqual(0, progressState.DiscoveredTests);
    }

    [TestMethod]
    public void TestProgressState_WhenCreatedWithFalseIsDiscoveryParameter_ShouldHaveIsDiscoveryFalse()
    {
        // Arrange
        var stopwatch = new StopwatchFactory.MockStopwatch(new StopwatchFactory(), TimeSpan.Zero);

        // Act
        var progressState = new TestProgressState(1, "test.dll", "net8.0", "x64", stopwatch, isDiscovery: false);

        // Assert
        Assert.IsFalse(progressState.IsDiscovery);
        Assert.AreEqual(0, progressState.DiscoveredTests);
    }

    [TestMethod]
    public void TestNodeResultsState_GetSingleActiveOrSummaryTask_WhenEmpty_ReturnsNull()
    {
        var state = new TestNodeResultsState(1);

        Assert.IsNull(state.GetSingleActiveOrSummaryTask());
    }

    [TestMethod]
    public void TestNodeResultsState_GetSingleActiveOrSummaryTask_WhenSingleTask_ReturnsThatTask()
    {
        var stopwatchFactory = new StopwatchFactory();
        var state = new TestNodeResultsState(1);
        state.AddRunningTestNode(id: 10, uid: "uid-1", name: "MyTest", stopwatchFactory.CreateStopwatch());

        TestDetailState? active = state.GetSingleActiveOrSummaryTask();

        Assert.IsNotNull(active);
        Assert.AreEqual("MyTest", active.Text);
    }

    [TestMethod]
    public void TestNodeResultsState_RemoveRunningTestNode_RemovesWithoutRecordingOutcome()
    {
        var stopwatchFactory = new StopwatchFactory();
        var state = new TestNodeResultsState(1);
        state.AddRunningTestNode(id: 10, uid: "uid-1", name: "DroppedTest", stopwatchFactory.CreateStopwatch());

        state.RemoveRunningTestNode("uid-1");

        Assert.AreEqual(0, state.Count);
        Assert.IsNull(state.GetSingleActiveOrSummaryTask());
    }

    [TestMethod]
    public void TerminalTestReporter_TestCompletedWithoutResult_DoesNotRecordOutcome()
    {
        using var terminalReporter = new TerminalTestReporter(
            new StringBuilderConsole(),
            new TerminalTestReporterOptions
            {
                ShowActiveTests = true,
                ShowProgress = () => false,
            });
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted("test.dll", "net8.0", "x64", executionId: "0", instanceId: "0");
        terminalReporter.TestInProgress(executionId: "0", testNodeUid: "uid-1", displayName: "DroppedTest");

        terminalReporter.TestCompletedWithoutResult(executionId: "0", testNodeUid: "uid-1");

        Assert.AreEqual(0, terminalReporter.TotalTests);
    }

    [TestMethod]
    public void TestNodeResultsState_GetSingleActiveOrSummaryTask_WhenMultipleTasks_ReturnsFormattedSummary()
    {
        var stopwatchFactory = new StopwatchFactory();
        var state = new TestNodeResultsState(1);
        state.AddRunningTestNode(id: 10, uid: "uid-1", name: "FastTest", stopwatchFactory.CreateStopwatch());
        stopwatchFactory.AddTime(TimeSpan.FromSeconds(1));
        state.AddRunningTestNode(id: 11, uid: "uid-2", name: "SlowTest", stopwatchFactory.CreateStopwatch());
        state.AddRunningTestNode(id: 12, uid: "uid-3", name: "OtherTest", stopwatchFactory.CreateStopwatch());

        TestDetailState? active = state.GetSingleActiveOrSummaryTask();

        Assert.IsNotNull(active);
        // The summary text should report the total count (3), not any individual test name.
        string expectedSummary = string.Format(CultureInfo.CurrentCulture, PlatformResources.ActiveTestsRunning_FullTestsCount, 3);
        Assert.AreEqual(expectedSummary, active.Text);
        Assert.DoesNotContain("FastTest", active.Text);
        Assert.DoesNotContain("SlowTest", active.Text);
        Assert.DoesNotContain("OtherTest", active.Text);
    }

    [TestMethod]
    public void TestNodeResultsState_GetRunningTasks_WhenEmpty_ReturnsEmptyList()
    {
        var state = new TestNodeResultsState(1);

        List<TestDetailState> tasks = state.GetRunningTasks(maxCount: 5);

        Assert.IsEmpty(tasks);
    }

    [TestMethod]
    public void TestNodeResultsState_GetRunningTasks_WhenFewerThanMax_ReturnsAllSortedByElapsedDescending()
    {
        var stopwatchFactory = new StopwatchFactory();
        var state = new TestNodeResultsState(1);
        // Create the stopwatches in age order so we know what "elapsed descending" should look like:
        // "OldTest" runs the longest, "MiddleTest" next, "YoungTest" shortest.
        state.AddRunningTestNode(id: 10, uid: "uid-old", name: "OldTest", stopwatchFactory.CreateStopwatch());
        stopwatchFactory.AddTime(TimeSpan.FromSeconds(2));
        state.AddRunningTestNode(id: 11, uid: "uid-middle", name: "MiddleTest", stopwatchFactory.CreateStopwatch());
        stopwatchFactory.AddTime(TimeSpan.FromSeconds(2));
        state.AddRunningTestNode(id: 12, uid: "uid-young", name: "YoungTest", stopwatchFactory.CreateStopwatch());

        List<TestDetailState> tasks = state.GetRunningTasks(maxCount: 5);

        Assert.HasCount(3, tasks);
        Assert.AreEqual("OldTest", tasks[0].Text);
        Assert.AreEqual("MiddleTest", tasks[1].Text);
        Assert.AreEqual("YoungTest", tasks[2].Text);
    }

    [TestMethod]
    public void TestNodeResultsState_GetRunningTasks_WhenMoreThanMax_TruncatesAndAppendsSummary()
    {
        var stopwatchFactory = new StopwatchFactory();
        var state = new TestNodeResultsState(1);
        // 5 running tasks, ages decreasing so "Test0" is oldest, "Test4" is youngest.
        for (int i = 0; i < 5; i++)
        {
            state.AddRunningTestNode(id: 10 + i, uid: $"uid-{i}", name: $"Test{i}", stopwatchFactory.CreateStopwatch());
            stopwatchFactory.AddTime(TimeSpan.FromSeconds(1));
        }

        List<TestDetailState> tasks = state.GetRunningTasks(maxCount: 3);

        // Expect exactly maxCount entries: (maxCount - 1) oldest tasks + 1 summary line.
        Assert.HasCount(3, tasks);
        Assert.AreEqual("Test0", tasks[0].Text);
        Assert.AreEqual("Test1", tasks[1].Text);
        // The trailing summary mentions how many tasks are NOT shown (5 - 2 = 3).
        // Assert exact text (matching the maxCount=1 test's pattern) so this can't accidentally
        // pass for unrelated reasons (any '3' anywhere in a localized/format-changed string).
        string expectedSummary = $"... {string.Format(CultureInfo.CurrentCulture, PlatformResources.ActiveTestsRunning_MoreTestsCount, 3)}";
        Assert.AreEqual(expectedSummary, tasks[2].Text);
    }

    [TestMethod]
    public void TestNodeResultsState_GetRunningTasks_WhenMaxCountIsOneAndMultipleRunning_ReturnsOnlySummary()
    {
        var stopwatchFactory = new StopwatchFactory();
        var state = new TestNodeResultsState(1);
        state.AddRunningTestNode(id: 10, uid: "uid-1", name: "FirstTest", stopwatchFactory.CreateStopwatch());
        state.AddRunningTestNode(id: 11, uid: "uid-2", name: "SecondTest", stopwatchFactory.CreateStopwatch());

        List<TestDetailState> tasks = state.GetRunningTasks(maxCount: 1);

        Assert.HasCount(1, tasks);
        // When maxCount is 1 and we're over budget, no individual test fits — we only show the summary.
        string expectedSummary = string.Format(CultureInfo.CurrentCulture, PlatformResources.ActiveTestsRunning_FullTestsCount, 2);
        Assert.AreEqual(expectedSummary, tasks[0].Text);
        Assert.DoesNotContain("FirstTest", tasks[0].Text);
        Assert.DoesNotContain("SecondTest", tasks[0].Text);
    }

    [TestMethod]
    public void TestNodeResultsState_GetRunningTasks_ReturnsCachedBufferReusedAcrossCalls()
    {
        var stopwatchFactory = new StopwatchFactory();
        var state = new TestNodeResultsState(1);
        state.AddRunningTestNode(id: 10, uid: "uid-1", name: "T1", stopwatchFactory.CreateStopwatch());

        List<TestDetailState> first = state.GetRunningTasks(maxCount: 5);
        List<TestDetailState> second = state.GetRunningTasks(maxCount: 5);

        // The buffer is intentionally reused (documented contract) — same reference across calls.
        Assert.AreSame(first, second);
    }

    [TestMethod]
    public void TestNodeResultsState_GetSingleActiveOrSummaryTask_WhenCountUnchanged_ReusesFormattedSummaryString()
    {
        var stopwatchFactory = new StopwatchFactory();
        var state = new TestNodeResultsState(1);
        for (int i = 0; i < 5; i++)
        {
            state.AddRunningTestNode(id: 10 + i, uid: $"uid-{i}", name: $"Test{i}", stopwatchFactory.CreateStopwatch());
            stopwatchFactory.AddTime(TimeSpan.FromSeconds(1));
        }

        string first = state.GetSingleActiveOrSummaryTask()!.Text;

        // Do NOT remove this interleaved call. TestDetailState.Text's setter ignores writes that are
        // ordinally equal to the current value, so two back-to-back calls would return the very first
        // instance even without the cache, making the AreSame assertion below vacuous. Flipping the
        // shared summary detail to the other message shape forces the setter to assign on the next call,
        // so only the count-keyed cache can hand back the same instance.
        string interleaved = state.GetRunningTasks(maxCount: 3)[2].Text;
        Assert.AreNotEqual(first, interleaved);

        string second = state.GetSingleActiveOrSummaryTask()!.Text;

        Assert.AreEqual(string.Format(CultureInfo.CurrentCulture, PlatformResources.ActiveTestsRunning_FullTestsCount, 5), first);
        Assert.AreSame(first, second);
    }

    // No [ResourceLock]/[DoNotParallelize] needed for the CultureInfo.CurrentCulture/CurrentUICulture
    // mutations below: they are restored in finally. MSTest executes tests sequentially within each worker
    // task, but tests on parallel workers can overlap and use separate ExecutionContexts, so this mutation cannot
    // affect a sibling test's culture; `state` is also a private local instance.
    [TestMethod]
    public void TestNodeResultsState_GetSingleActiveOrSummaryTask_WhenCultureChanges_ReformatsSummary()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        CultureInfo originalUICulture = CultureInfo.CurrentUICulture;

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");

            var stopwatchFactory = new StopwatchFactory();
            var state = new TestNodeResultsState(1);
            for (int i = 0; i < 5; i++)
            {
                state.AddRunningTestNode(id: 10 + i, uid: $"uid-{i}", name: $"Test{i}", stopwatchFactory.CreateStopwatch());
                stopwatchFactory.AddTime(TimeSpan.FromSeconds(1));
            }

            // Each culture is changed on its own so that both halves of the key are covered
            // independently: changing them together would let either comparison be dropped without
            // failing this test. The count stays at 5 throughout.
            string enUS = state.GetSingleActiveOrSummaryTask()!.Text;

            // Do NOT remove these interleaved calls. TestDetailState.Text's setter ignores writes that are
            // ordinally equal to the current value, so two back-to-back calls could return the previous
            // instance even without the cache. Flipping the shared summary detail to the other message
            // shape forces the setter to assign on the next call, which is what makes the reference
            // assertions below meaningful.
            FlipToMoreRunningShape(state);

            // CurrentCulture alone governs how the count is formatted.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            string frenchNumbers = state.GetSingleActiveOrSummaryTask()!.Text;
            Assert.AreNotSame(enUS, frenchNumbers);

            FlipToMoreRunningShape(state);

            // CurrentUICulture alone governs which localized resource is loaded.
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
            string frFR = state.GetSingleActiveOrSummaryTask()!.Text;
            Assert.AreNotSame(frenchNumbers, frFR);

            FlipToMoreRunningShape(state);

            // ...and the cache must re-arm for the new culture rather than formatting on every call.
            Assert.AreSame(frFR, state.GetSingleActiveOrSummaryTask()!.Text);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUICulture;
        }
    }

    // Same rationale as TestNodeResultsState_GetSingleActiveOrSummaryTask_WhenCultureChanges_ReformatsSummary
    // above: CultureInfo.CurrentCulture/CurrentUICulture flow via ExecutionContext and cannot leak across
    // the Task.Run-scheduled sibling tests that make up MSTest's method-level parallelization, and `state`
    // is a private local instance, so no [ResourceLock]/[DoNotParallelize] is required here either.
    [TestMethod]
    public void TestNodeResultsState_GetRunningTasks_WhenCultureChanges_ReformatsSummary()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        CultureInfo originalUICulture = CultureInfo.CurrentUICulture;

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");

            var stopwatchFactory = new StopwatchFactory();
            var state = new TestNodeResultsState(1);
            for (int i = 0; i < 5; i++)
            {
                state.AddRunningTestNode(id: 10 + i, uid: $"uid-{i}", name: $"Test{i}", stopwatchFactory.CreateStopwatch());
                stopwatchFactory.AddTime(TimeSpan.FromSeconds(1));
            }

            // The "... N more running" cache is independent of the "N tests running" one, so it needs its
            // own coverage for each half of the key. The interleaved calls flip the shared summary detail
            // to the other shape for the same reason as in the GetSingleActiveOrSummaryTask counterpart.
            string enUS = GetMoreRunningText(state);

            FlipToTestsRunningShape(state);

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            string frenchNumbers = GetMoreRunningText(state);
            Assert.AreNotSame(enUS, frenchNumbers);

            FlipToTestsRunningShape(state);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
            string frFR = GetMoreRunningText(state);
            Assert.AreNotSame(frenchNumbers, frFR);

            FlipToTestsRunningShape(state);

            Assert.AreSame(frFR, GetMoreRunningText(state));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUICulture;
        }
    }

    /// <summary>
    /// Returns the trailing "... N more running" summary, which <see cref="TestNodeResultsState.GetRunningTasks"/>
    /// appends when there are more running tests than <c>maxCount</c> allows it to list.
    /// </summary>
    private static string GetMoreRunningText(TestNodeResultsState state) => state.GetRunningTasks(maxCount: 3)[2].Text;

    /// <summary>
    /// Rewrites the shared summary detail to the "... N more running" shape so that the next write of the
    /// "N tests running" shape is not swallowed by <c>TestDetailState.Text</c>'s ordinal-equality guard.
    /// </summary>
    private static void FlipToMoreRunningShape(TestNodeResultsState state) => state.GetRunningTasks(maxCount: 3);

    /// <summary>
    /// Rewrites the shared summary detail to the "N tests running" shape, the mirror of
    /// <see cref="FlipToMoreRunningShape"/>.
    /// </summary>
    private static void FlipToTestsRunningShape(TestNodeResultsState state) => state.GetSingleActiveOrSummaryTask();

    [TestMethod]
    public void TestNodeResultsState_GetSingleActiveOrSummaryTask_WhenCountChanges_ReformatsSummary()
    {
        var stopwatchFactory = new StopwatchFactory();
        var state = new TestNodeResultsState(1);
        state.AddRunningTestNode(id: 10, uid: "uid-1", name: "T1", stopwatchFactory.CreateStopwatch());
        state.AddRunningTestNode(id: 11, uid: "uid-2", name: "T2", stopwatchFactory.CreateStopwatch());

        string? twoRunning = state.GetSingleActiveOrSummaryTask()?.Text;
        state.AddRunningTestNode(id: 12, uid: "uid-3", name: "T3", stopwatchFactory.CreateStopwatch());
        string? threeRunning = state.GetSingleActiveOrSummaryTask()?.Text;

        Assert.AreEqual(string.Format(CultureInfo.CurrentCulture, PlatformResources.ActiveTestsRunning_FullTestsCount, 2), twoRunning);
        Assert.AreEqual(string.Format(CultureInfo.CurrentCulture, PlatformResources.ActiveTestsRunning_FullTestsCount, 3), threeRunning);
    }

    [TestMethod]
    public void TestNodeResultsState_GetRunningTasks_WhenCountUnchanged_ReusesFormattedSummaryString()
    {
        var stopwatchFactory = new StopwatchFactory();
        var state = new TestNodeResultsState(1);
        for (int i = 0; i < 5; i++)
        {
            state.AddRunningTestNode(id: 10 + i, uid: $"uid-{i}", name: $"Test{i}", stopwatchFactory.CreateStopwatch());
            stopwatchFactory.AddTime(TimeSpan.FromSeconds(1));
        }

        // maxCount 3 truncates, so the trailing entry is the "... N more running" summary.
        string first = state.GetRunningTasks(maxCount: 3)[2].Text;

        // See the note in the GetSingleActiveOrSummaryTask counterpart: this interleaved call flips the
        // shared summary detail to the other message shape so the AreSame assertion below is meaningful.
        string interleaved = state.GetSingleActiveOrSummaryTask()!.Text;
        Assert.AreNotEqual(first, interleaved);

        string second = state.GetRunningTasks(maxCount: 3)[2].Text;

        Assert.AreEqual($"... {string.Format(CultureInfo.CurrentCulture, PlatformResources.ActiveTestsRunning_MoreTestsCount, 3)}", first);
        Assert.AreSame(first, second);
    }

    [TestMethod]
    public void TestNodeResultsState_GetRunningTasks_WhenCountChanges_ReformatsSummary()
    {
        var stopwatchFactory = new StopwatchFactory();
        var state = new TestNodeResultsState(1);
        for (int i = 0; i < 5; i++)
        {
            state.AddRunningTestNode(id: 10 + i, uid: $"uid-{i}", name: $"Test{i}", stopwatchFactory.CreateStopwatch());
            stopwatchFactory.AddTime(TimeSpan.FromSeconds(1));
        }

        // 5 running, maxCount 3 => 2 shown + "... 3 more running".
        string fiveRunning = state.GetRunningTasks(maxCount: 3)[2].Text;

        // 4 running, maxCount 3 => 2 shown + "... 2 more running".
        state.RemoveRunningTestNode("uid-0");
        string fourRunning = state.GetRunningTasks(maxCount: 3)[2].Text;

        Assert.AreEqual($"... {string.Format(CultureInfo.CurrentCulture, PlatformResources.ActiveTestsRunning_MoreTestsCount, 3)}", fiveRunning);
        Assert.AreEqual($"... {string.Format(CultureInfo.CurrentCulture, PlatformResources.ActiveTestsRunning_MoreTestsCount, 2)}", fourRunning);
    }

    [TestMethod]
    public void TestNodeResultsState_FullCountSummary_IsSharedBetweenGetRunningTasksAndGetSingleActiveOrSummaryTask()
    {
        var stopwatchFactory = new StopwatchFactory();
        var state = new TestNodeResultsState(1);
        for (int i = 0; i < 3; i++)
        {
            state.AddRunningTestNode(id: 10 + i, uid: $"uid-{i}", name: $"Test{i}", stopwatchFactory.CreateStopwatch());
            stopwatchFactory.AddTime(TimeSpan.FromSeconds(1));
        }

        // maxCount 1 leaves no room for individual tests, so GetRunningTasks emits the same
        // "N tests running" message that GetSingleActiveOrSummaryTask produces.
        string fromGetRunningTasks = state.GetRunningTasks(maxCount: 1)[0].Text;

        // Flip to the "... N more running" shape so the Text setter is forced to assign again below.
        string interleaved = state.GetRunningTasks(maxCount: 2)[1].Text;
        Assert.AreNotEqual(fromGetRunningTasks, interleaved);

        string fromGetSingleActive = state.GetSingleActiveOrSummaryTask()!.Text;

        Assert.AreEqual(string.Format(CultureInfo.CurrentCulture, PlatformResources.ActiveTestsRunning_FullTestsCount, 3), fromGetRunningTasks);
        Assert.AreSame(fromGetRunningTasks, fromGetSingleActive);
    }

    [TestMethod]
    public void TestNodeResultsState_SummaryCaches_DoNotLeakBetweenTheTwoMessageShapes()
    {
        var stopwatchFactory = new StopwatchFactory();
        var state = new TestNodeResultsState(1);
        for (int i = 0; i < 5; i++)
        {
            state.AddRunningTestNode(id: 10 + i, uid: $"uid-{i}", name: $"Test{i}", stopwatchFactory.CreateStopwatch());
            stopwatchFactory.AddTime(TimeSpan.FromSeconds(1));
        }

        // 5 running, maxCount 3 => 2 shown + "... 3 more running". This caches the "more" message for the number 3.
        Assert.AreEqual(
            $"... {string.Format(CultureInfo.CurrentCulture, PlatformResources.ActiveTestsRunning_MoreTestsCount, 3)}",
            state.GetRunningTasks(maxCount: 3)[2].Text);

        // Drop to 3 running. The count now collides with the number cached above, so a cache keyed only
        // on the count would wrongly serve the "... 3 more running" text as the "3 tests running" summary.
        state.RemoveRunningTestNode("uid-0");
        state.RemoveRunningTestNode("uid-1");

        Assert.AreEqual(
            string.Format(CultureInfo.CurrentCulture, PlatformResources.ActiveTestsRunning_FullTestsCount, 3),
            state.GetSingleActiveOrSummaryTask()?.Text);
    }

    [TestMethod]
    public void TerminalTestReporter_WhenInDiscoveryMode_ShouldIncrementDiscoveredTests()
    {
        // Arrange
        string assembly = "test.dll";
        string targetFramework = "net8.0";
        string architecture = "x64";
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.Failed | TestResultVisibility.Skipped,
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
        });

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        DateTimeOffset endTime = DateTimeOffset.MaxValue;

        // Act
        terminalReporter.TestExecutionStarted(startTime, 1, isDiscovery: true, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");
        terminalReporter.TestDiscovered("0", "TestMethod1");
        terminalReporter.TestDiscovered("0", "TestMethod2");
        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(endTime, exitCode: null);

        string output = stringBuilderConsole.Output;

        // Assert - should contain information about 2 tests discovered
        Assert.IsTrue(output.Contains('2') || output.Contains("TestMethod1"), "Output should contain information about discovered tests");
    }

    [TestMethod]
    public void TerminalTestReporter_WhenOrchestratorDiscoveryDisplayNameIsNull_CountsTestAndFallsBackToUid()
    {
        // Arrange
        string assembly = "test.dll";
        string targetFramework = "net8.0";
        string architecture = "x64";
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.Failed | TestResultVisibility.Skipped,
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
        });

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        DateTimeOffset endTime = DateTimeOffset.MaxValue;

        // Act
        terminalReporter.TestExecutionStarted(startTime, 1, isDiscovery: true, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");

        // No display name and no uid: counted, but must not add a blank indented entry.
        terminalReporter.TestDiscovered("0", displayName: null, uid: null, filePath: null, lineNumber: null);
        // No display name but a uid: the uid is used as the listed name.
        terminalReporter.TestDiscovered("0", displayName: null, uid: "uid-fallback", filePath: null, lineNumber: null);
        // Normal display name.
        terminalReporter.TestDiscovered("0", "TestMethod1", uid: "uid-1", filePath: null, lineNumber: null);

        // Assert - every discovered test is counted (even the unnamed one). TotalTests is computed from
        // DiscoveredTests in discovery mode and is cleared by TestExecutionCompleted, so assert it before that.
        Assert.AreEqual(3, terminalReporter.TotalTests);

        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(endTime, exitCode: null);

        string[] outputLines = stringBuilderConsole.Output.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        // Assert - no blank indented entry for the unnamed test, but the uid fallback and display name are listed.
        Assert.DoesNotContain(TerminalTestReporter.SingleIndentation, outputLines);
        Assert.Contains($"{TerminalTestReporter.SingleIndentation}uid-fallback", outputLines);
        Assert.Contains($"{TerminalTestReporter.SingleIndentation}TestMethod1", outputLines);
    }

    [TestMethod]
    public void TerminalTestReporter_OrchestratorTestInProgress_TracksActiveTestLikeCoreOverload()
    {
        // The orchestrator (dotnet test) TestInProgress overload carries extra assembly/target-framework/architecture
        // and per-attempt instance metadata for call-site parity, but must track the active test exactly like the core
        // (executionId, uid, displayName) overload. Verify the orchestrator-driven test surfaces in the active-test
        // progress frame: its display name only appears in the output if it was registered as a running test.
        string targetFramework = "net8.0";
        string architecture = "x64";
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";

        var stringBuilderConsole = new StringBuilderConsole();
        var stopwatchFactory = new StopwatchFactory();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            AnsiMode = AnsiMode.ForceAnsi,
            ShowActiveTests = true,
            ShowProgress = () => true,
        })
        {
            CreateStopwatch = stopwatchFactory.CreateStopwatch,
        };

        var startHandle = new AutoResetEvent(initialState: false);
        var stopHandle = new AutoResetEvent(initialState: false);

        // Disable the timer updates so the captured output is deterministic.
        terminalReporter.OnProgressStartUpdate += (sender, args) => startHandle.WaitOne();
        terminalReporter.OnProgressStopUpdate += (sender, args) => stopHandle.Set();

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        terminalReporter.TestExecutionStarted(startTime, 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");

        // A core-overload active test we will complete to trigger a progress redraw.
        terminalReporter.TestInProgress(executionId: "0", testNodeUid: "Trigger", displayName: "Trigger");
        stopwatchFactory.AddTime(TimeSpan.FromMilliseconds(1));

        // The orchestrator overload (extra assembly/targetFramework/architecture/instanceId args). This test is never
        // completed, so its name can only appear in the output via the active-test progress frame.
        terminalReporter.TestInProgress(assembly, targetFramework, architecture, executionId: "0", instanceId: "0", testNodeUid: "OrchestratorActive1", displayName: "OrchestratorActive1");
        stopwatchFactory.AddTime(TimeSpan.FromSeconds(1));

        // Completing the trigger test redraws the progress frame, which lists the still-active orchestrator test.
        terminalReporter.TestCompleted("0", testNodeUid: "Trigger", "Trigger", TestOutcome.Passed, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);

        string output = stringBuilderConsole.Output;
        startHandle.Set();
        stopHandle.WaitOne();

        // The orchestrator-driven test is registered as active and therefore rendered in the progress frame.
        Assert.Contains("OrchestratorActive1", output);
    }

    [TestMethod]
    public void TerminalTestReporter_WhenMultipleAssemblies_AggregatesCountsAndOmitsAssemblyLinkOnVerdict()
    {
        // Arrange — two assemblies (the dotnet test orchestrator case), each registered under its own
        // execution id. The reporter must aggregate the per-assembly counts into a single run summary and,
        // unlike the single-assembly (in-process) case, must NOT append a per-assembly link to the verdict
        // line because the per-assembly identity is rendered in the progress area instead.
        string firstAssembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\first.dll" : "/mnt/work/first.dll";
        string secondAssembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\second.dll" : "/mnt/work/second.dll";

        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.Failed | TestResultVisibility.Skipped,
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
        });

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        DateTimeOffset endTime = DateTimeOffset.MaxValue;

        // Act
        terminalReporter.TestExecutionStarted(startTime, workerCount: 2, isDiscovery: false, isHelp: false, isRetry: false);

        terminalReporter.AssemblyRunStarted(firstAssembly, "net8.0", "x64", "exec-1", "exec-1");
        terminalReporter.AssemblyRunStarted(secondAssembly, "net9.0", "arm64", "exec-2", "exec-2");

        terminalReporter.TestCompleted("exec-1", testNodeUid: "A1", "A1", TestOutcome.Passed, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.TestCompleted("exec-1", testNodeUid: "A2", "A2", TestOutcome.Fail, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: "boom", exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.TestCompleted("exec-2", testNodeUid: "B1", "B1", TestOutcome.Passed, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.TestCompleted("exec-2", testNodeUid: "B2", "B2", TestOutcome.Skipped, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);

        terminalReporter.AssemblyRunCompleted("exec-1");
        terminalReporter.AssemblyRunCompleted("exec-2");

        // TotalTests aggregates across both assemblies (captured before TestExecutionCompleted clears state).
        Assert.AreEqual(4, terminalReporter.TotalTests);

        terminalReporter.TestExecutionCompleted(endTime, exitCode: null);

        string output = stringBuilderConsole.Output;

        // Assert — counts are aggregated across both assemblies.
        Assert.Contains("  total: 4", output);
        Assert.Contains("  failed: 1", output);
        Assert.Contains("  succeeded: 2", output);
        Assert.Contains("  skipped: 1", output);

        // The verdict line must be link-free for multiple assemblies: unlike the single-assembly case the
        // assembly path is never appended to the "Test run summary:" line.
        Assert.DoesNotContain(firstAssembly, output);
        Assert.DoesNotContain(secondAssembly, output);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NonCursorSummary_FailuresPrecedeArtifactsAndSuccessfulRecapsAreNotRepeated(bool simpleAnsi)
    {
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = simpleAnsi ? AnsiMode.SimpleAnsi : AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.None,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        })
        {
            CreateStopwatch = () => new StubStopwatch(),
        };
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, 3, isDiscovery: false, isHelp: false, isRetry: false);
        foreach (string module in new[] { "passing", "failing", "crashed" })
        {
            reporter.AssemblyRunStarted($"{module}.dll", "net9.0", "x64", module, module);
            ReportOrchestratorTest(reporter, $"{module}.dll", module, module, module, module == "failing" ? TestOutcome.Fail : TestOutcome.Passed);
            reporter.ArtifactAdded(false, $"{module}.dll", "net9.0", "x64", module, testName: null, $"{module}.trx");
        }

        reporter.AssemblyRunCompleted("passing", 0, outputData: null, errorData: null);
        reporter.AssemblyRunCompleted("failing", 2, outputData: null, errorData: null);
        reporter.AssemblyRunCompleted("crashed", 42, "crash stdout", "crash stderr");
        reporter.HandshakeFailure("missing.dll", "net9.0", 1, "handshake stdout", "handshake stderr");
        int summaryStart = console.Output.Length;

        reporter.TestExecutionCompleted(DateTimeOffset.MinValue, exitCode: null);

        string output = NormalizeTerminalOutput(console.Output);
        TestContext.WriteLine(output);
        const string expected = """

            Test run summary: Failed!
              error: 2

              total: 3
              failed: 1
              succeeded: 2
              skipped: 0
              duration: 0ms

              failing.dll (net9.0|x64) failed with 1 error(s) [+0/x1/?0] (0ms)
              crashed.dll (net9.0|x64) failed [+1/x0/?0] (0ms)


            Handshake failures:
              missing.dll (net9.0)
            Exit code: 1
              Standard output: handshake stdout
              Error output: handshake stderr

            Errored assemblies:
              crashed.dll (net9.0|x64)
            Exit code: 42
              Standard output: crash stdout
              Error output: crash stderr

              In process file artifacts produced: 3
                - passing.trx
                - failing.trx
                - crashed.trx

            """;
        Assert.AreEqual(NormalizeTerminalOutput(expected), NormalizeTerminalOutput(console.Output.Substring(summaryStart)));
        Assert.AreEqual(1, output.Split(["passing.dll (net9.0|x64) passed"], StringSplitOptions.None).Length - 1);
    }

    [TestMethod]
    public void NonCursorSummary_AllPassingModules_KeepOnlyAggregateAfterCompletion()
    {
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.None,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        })
        {
            CreateStopwatch = () => new StubStopwatch(),
        };
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);
        foreach (string module in new[] { "first", "second" })
        {
            reporter.AssemblyRunStarted($"{module}.dll", "net9.0", "x64", module, module);
            ReportOrchestratorTest(reporter, $"{module}.dll", module, module, module, TestOutcome.Passed);
            reporter.AssemblyRunCompleted(module, 0, outputData: null, errorData: null);
        }

        int summaryStart = console.Output.Length;
        reporter.TestExecutionCompleted(DateTimeOffset.MinValue, 0);

        const string expected = """

            Test run summary: Passed!
              total: 2
              failed: 0
              succeeded: 2
              skipped: 0
              duration: 0ms

            """;
        Assert.AreEqual(NormalizeTerminalOutput(expected), NormalizeTerminalOutput(console.Output.Substring(summaryStart)));
    }

    [TestMethod]
    public void NonCursorSummary_SuppressedVerdict_KeepsFailureRecapsAndArtifacts()
    {
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = () => false,
            ShowAssembly = true,
            ShowRunSummary = false,
        });
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: true);
        reporter.HandshakeFailure("missing.dll", "net9.0", 1, string.Empty, "host error");
        reporter.ArtifactAdded(true, "missing.dll", "net9.0", "x64", "missing", testName: null, "retry.log");
        int summaryStart = console.Output.Length;
        reporter.TestExecutionCompleted(DateTimeOffset.MinValue, exitCode: null);

        const string expected = """


            Handshake failures:
              missing.dll (net9.0)
            Exit code: 1
              Error output: host error

              Out of process file artifacts produced: 1
                - retry.log

            """;
        Assert.AreEqual(NormalizeTerminalOutput(expected), NormalizeTerminalOutput(console.Output.Substring(summaryStart)));
    }

    [TestMethod]
    public void NonCursorProgress_CompletedWorkerSlot_IsIncludedInRunTotals()
    {
        long elapsedTicks = 0;
        var stopwatch = new Mock<IStopwatch>();
        stopwatch.SetupGet(value => value.Elapsed).Returns(() => TimeSpan.FromTicks(Interlocked.Read(ref elapsedTicks)));
        var console = new StringBuilderConsole();
        using var rendered = new ManualResetEventSlim();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowTestResults = TestResultVisibility.None,
            ShowActiveTests = true,
            SlowTestThreshold = TimeSpan.Zero,
        })
        {
            CreateStopwatch = () => stopwatch.Object,
        };
        reporter.OnProgressStopUpdate += (_, _) =>
        {
            if (console.Output.Length > 0)
            {
                rendered.Set();
            }
        };
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);
        reporter.AssemblyRunStarted("finished.dll", "net9.0", "x64", "finished", "finished");
        ReportOrchestratorTest(reporter, "finished.dll", "finished", "finished", "first", TestOutcome.Passed);
        ReportOrchestratorTest(reporter, "finished.dll", "finished", "finished", "second", TestOutcome.Passed);
        reporter.AssemblyRunCompleted("finished");
        reporter.AssemblyRunStarted("active.dll", "net9.0", "x64", "active", "active");
        ReportOrchestratorTest(reporter, "active.dll", "active", "active", "third", TestOutcome.Passed);
        reporter.TestInProgress("active", "running", "InFlight");
        Interlocked.Exchange(ref elapsedTicks, TimeSpan.FromSeconds(60).Ticks);

        Assert.IsTrue(rendered.Wait(TimeSpan.FromSeconds(30), TestContext.CancellationToken), "The progress refresher did not render.");
        reporter.Dispose();

        const string expected = """
            running... 3 completed, 0 failed, active modules: 1 | last completion: 1m 00s ago | active: InFlight

            """;
        Assert.AreEqual(NormalizeTerminalOutput(expected), NormalizeTerminalOutput(console.Output));
    }

    private static string NormalizeTerminalOutput(string output)
        => Regex.Replace(output, @"\x1B\[[0-9;]*m", string.Empty).Replace("\r\n", "\n");

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AssemblyRunNotSelected_ReportsStatusWithoutInventingResults(bool showAssembly)
    {
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowAssembly = showAssembly,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.None,
        });
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);

        reporter.AssemblyRunNotSelected("unaffected.dll", "net8.0", "x64");

        string identity = showAssembly ? "unaffected.dll (net8.0|x64) " : string.Empty;
        Assert.AreEqual($"{identity}skipped (No affected tests selected){Environment.NewLine}", console.Output);
        Assert.AreEqual(0, reporter.TotalTests);
        Assert.IsFalse(reporter.HasHandshakeFailure);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AssemblyRunNotSelected_UsesSkipColorWithDistinctReason(bool simpleAnsi)
    {
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = simpleAnsi ? AnsiMode.SimpleAnsi : AnsiMode.ForceAnsi,
            ShowProgress = () => false,
        });
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);

        reporter.AssemblyRunNotSelected("unaffected.dll", "net8.0", "x64");

        Assert.AreEqual($"\u001B[39m\u001B[33mskipped\u001B[90m (No affected tests selected){Environment.NewLine}\u001B[m", console.Output);
    }

    [TestMethod]
    [DataRow(true, false, false)]
    [DataRow(false, true, false)]
    [DataRow(false, false, true)]
    public void AssemblyRunNotSelected_InformationalOrCancelledRun_StaysSilent(bool discovery, bool help, bool cancelled)
    {
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, () => cancelled, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowAssembly = true,
            ShowProgress = () => false,
        });
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, discovery, help, isRetry: false);

        reporter.AssemblyRunNotSelected("unaffected.dll", "net8.0", "x64");

        Assert.AreEqual(string.Empty, console.Output);
        Assert.AreEqual(0, reporter.TotalTests);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void AssemblyRunNotSelected_MixedRun_PreservesActualTestCountsAndVerdict(bool failed, bool frameworkSkip)
    {
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowAssembly = true,
            ShowProgress = () => false,
        });
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);
        reporter.AssemblyRunNotSelected("unaffected.dll", "net8.0", "x64");
        reporter.AssemblyRunStarted("selected.dll", "net8.0", "x64", "selected", "selected");
        reporter.TestCompleted("selected", "test", "selected test", failed ? TestOutcome.Fail : TestOutcome.Passed, TimeSpan.Zero,
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        if (frameworkSkip)
        {
            reporter.TestCompleted("selected", "ignored", "ignored test", TestOutcome.Skipped, TimeSpan.Zero,
                informativeMessage: "Ignored by the framework", errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        }

        reporter.AssemblyRunCompleted("selected", failed ? 2 : 0, outputData: null, errorData: null);
        Assert.AreEqual(frameworkSkip ? 2 : 1, reporter.TotalTests);

        reporter.TestExecutionCompleted(DateTimeOffset.MinValue, failed ? 2 : 0);

        string output = console.Output;
        Assert.Contains(failed ? "\u001B[31mTest run summary: Failed!" : "\u001B[32mTest run summary: Passed!", output);
        string plainOutput = Regex.Replace(output, @"\x1B\[[0-9;]*m", string.Empty).Replace("\r\n", "\n");
        string counts = $"""
              total: {(frameworkSkip ? 2 : 1)}
              failed: {(failed ? 1 : 0)}
              succeeded: {(failed ? 0 : 1)}
              skipped: {(frameworkSkip ? 1 : 0)}
              duration: 0ms
            """;
        Assert.Contains(counts.Replace("\r\n", "\n"), plainOutput);
        const string notSelected = """
            unaffected.dll (net8.0|x64) skipped (No affected tests selected)

            """;
        Assert.StartsWith(NormalizeTerminalOutput(notSelected), plainOutput);
        Assert.AreEqual(1, plainOutput.Split(["No affected tests selected"], StringSplitOptions.None).Length - 1);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ExpectedZeroTests_HandshakeAndProcessFailures_StayRed(bool handshakeFailure)
    {
        var console = new StringBuilderConsole();
        using var reporter = new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowAssembly = true,
            ShowProgress = () => false,
            AllowZeroTests = true,
        });
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);
        if (!handshakeFailure)
        {
            reporter.AssemblyRunStarted("failed.dll", "net8.0", "x64", "failed", "failed");
        }

        reporter.AssemblyRunCompleted("failed", 1, outputData: null, errorData: null);
        reporter.TestExecutionCompleted(DateTimeOffset.MinValue, 1);

        string verdict = handshakeFailure ? "Failed!" : "Zero tests ran";
        Assert.Contains($"\u001B[31mTest run summary: {verdict}", console.Output);
    }

    // Ported from the dotnet/sdk TerminalTestReporterTests (regression for dotnet/sdk#51608) to validate the
    // orchestrator handshake-failure surface of the shared reporter: if a child test host process exits before a
    // session was ever started (so the execution id is never registered), the orchestrator overload of
    // AssemblyRunCompleted must not throw — it must surface the exit as a handshake failure and render the
    // actionable context (exit code + captured stdout/stderr) instead.
    [TestMethod]
    public void AssemblyRunCompleted_WhenExecutionIdUnknown_DoesNotThrowAndReportsHandshakeFailure()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.SimpleAnsi,
            ShowProgress = () => false,
        });

        // Must not throw even though "never-registered" was never passed to AssemblyRunStarted.
        terminalReporter.AssemblyRunCompleted(executionId: "never-registered", exitCode: 1, outputData: "stdout", errorData: "stderr");

        Assert.IsTrue(terminalReporter.HasHandshakeFailure);

        // Validate the rendered UI state: the immediate failure context is printed.
        string output = stringBuilderConsole.Output;
        Assert.Contains(TerminalResources.ZeroTestsRan, output);
        Assert.Contains($"{TerminalResources.ExitCode}: 1", output);
        Assert.Contains("stdout", output);
        Assert.Contains("stderr", output);
    }

    // Companion to the test above covering the full lifecycle: after a handshake failure, TestExecutionCompleted must
    // re-print the failure recap in the summary and (via runFailed |= HasHandshakeFailure) mark the run as failed even
    // though no test ever ran.
    [TestMethod]
    public void AssemblyRunCompleted_WhenExecutionIdUnknown_SummaryReprintsRecapAndReportsFailure()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunCompleted("never-registered", exitCode: 1, outputData: "the out", errorData: "the err");

        // The flag is observable before the run completes (the orchestrator reads it to force a non-zero exit).
        Assert.IsTrue(terminalReporter.HasHandshakeFailure);

        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: null);

        string output = stringBuilderConsole.Output;

        // The end-of-run recap header is re-printed in the summary with the captured failure context.
        Assert.Contains(TerminalResources.HandshakeFailuresHeader, output);
        Assert.Contains($"{TerminalResources.ExitCode}: 1", output);
        Assert.Contains("the err", output);

        // The summary verdict escalates to "Failed!" rather than the benign "Zero tests ran": a handshake failure
        // must not be masked as an empty run (dotnet/sdk#51608). The per-assembly immediate-failure context above
        // still legitimately says "Zero tests ran" (the assembly really did register zero tests).
        Assert.Contains($"{TerminalResources.TestRunSummary} {TerminalResources.Failed}!", output);

        // Per-run state is reset after completion so a subsequent session starts fresh.
        Assert.IsFalse(terminalReporter.HasHandshakeFailure);
    }

    // Ported from the dotnet/sdk TerminalTestReporterTests (dotnet/sdk#52128) to validate the orchestrator per-assembly
    // summary of the shared reporter: when an assembly completes with ShowAssembly + ShowAssemblyStartAndComplete, the
    // mid-stream summary line must include the per-assembly counts in the compact bracketed form. NoAnsi is used so the
    // assertion is on plain text; it uses the same ASCII glyph set ([+P/xF/?S]) the SDK asserts via SimpleTerminal.
    [TestMethod]
    public void AssemblyRunCompleted_WithShowAssemblyStartAndComplete_PrintsPerAssemblyCounts()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\MyTests.dll" : "/repo/MyTests.dll";
        const string executionId = "exec-1";
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1", attemptNumber: 1);

        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-1", testUid: "t-pass-1", TestOutcome.Passed);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-1", testUid: "t-pass-2", TestOutcome.Passed);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-1", testUid: "t-pass-3", TestOutcome.Passed);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-1", testUid: "t-skip-1", TestOutcome.Skipped);

        terminalReporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);

        string assemblyLine = GetAssemblySummaryLine(stringBuilderConsole.Output, assembly);
        Assert.Contains(ExpectedCounts(3, 0, 1), assemblyLine);
    }

    // Covers the three red branches of AppendAssemblyResult for the per-assembly summary line, which the happy-path
    // oracle test above does not reach: (failed > 0) -> "failed with N error(s)", (no tests) -> "Zero tests ran",
    // and (process failed but every test passed) -> "failed".
    [TestMethod]
    public void AssemblyRunCompleted_WhenAssemblyHasFailedTests_PrintsFailedWithErrors()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Failing.dll" : "/repo/Failing.dll";
        const string executionId = "exec-failed";
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");

        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-1", testUid: "t-pass-1", TestOutcome.Passed);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-1", testUid: "t-fail-1", TestOutcome.Fail);

        terminalReporter.AssemblyRunCompleted(executionId, exitCode: 1, outputData: null, errorData: null);

        string assemblyLine = GetAssemblySummaryLine(stringBuilderConsole.Output, assembly);
        Assert.Contains(string.Format(CultureInfo.CurrentCulture, TerminalResources.FailedWithErrors, 1), assemblyLine);
        Assert.Contains(ExpectedCounts(1, 1, 0), assemblyLine);
    }

    [TestMethod]
    public void AssemblyRunCompleted_WhenNoTestsRanAndProcessFailed_PrintsZeroTestsRan()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Empty.dll" : "/repo/Empty.dll";
        const string executionId = "exec-empty";
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");

        // No tests reported; the process exits non-zero.
        terminalReporter.AssemblyRunCompleted(executionId, exitCode: 1, outputData: null, errorData: null);

        string assemblyLine = GetAssemblySummaryLine(stringBuilderConsole.Output, assembly);
        Assert.Contains(TerminalResources.ZeroTestsRan, assemblyLine);
        Assert.Contains(ExpectedCounts(0, 0, 0), assemblyLine);
    }

    [TestMethod]
    public void AssemblyRunCompleted_WhenProcessFailedButAllTestsPassed_PrintsFailed()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\CrashedAfterPass.dll" : "/repo/CrashedAfterPass.dll";
        const string executionId = "exec-crash";
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");

        // All tests passed but the process exits non-zero (e.g. a crash after the run), so the assembly is not a success
        // even though FailedTests == 0 and TotalTests > 0.
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-1", testUid: "t-pass-1", TestOutcome.Passed);

        terminalReporter.AssemblyRunCompleted(executionId, exitCode: 1, outputData: null, errorData: null);

        string assemblyLine = GetAssemblySummaryLine(stringBuilderConsole.Output, assembly);
        Assert.Contains(TerminalResources.FailedLowercase, assemblyLine);
        Assert.Contains(ExpectedCounts(1, 0, 0), assemblyLine);
    }

    // Ported from the dotnet/sdk TerminalTestReporterTests (dotnet/sdk#52128): in the final test-run summary, when
    // more than one assembly ran with ShowAssembly, each assembly entry must include its own per-assembly counts in
    // the compact bracketed form. NoAnsi is used so the assertion is on plain text (same ASCII glyph set).
    [TestMethod]
    public void TestExecutionCompleted_WithMultipleAssemblies_PrintsPerAssemblyCountsInSummary()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowAssembly = true,

            // Suppress mid-stream per-assembly lines so we assert against the final summary only.
            ShowAssemblyStartAndComplete = false,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 2, isDiscovery: false, isHelp: false, isRetry: false);

        string assemblyA = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\A.Tests.dll" : "/repo/A.Tests.dll";
        string assemblyB = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\B.Tests.dll" : "/repo/B.Tests.dll";

        terminalReporter.AssemblyRunStarted(assemblyA, "net9.0", "x64", executionId: "exec-A", instanceId: "inst-A");
        terminalReporter.AssemblyRunStarted(assemblyB, "net9.0", "x64", executionId: "exec-B", instanceId: "inst-B");

        // Assembly A: 2 passed, 1 failed, 0 skipped.
        ReportOrchestratorTest(terminalReporter, assemblyA, "exec-A", "inst-A", "a-1", TestOutcome.Passed);
        ReportOrchestratorTest(terminalReporter, assemblyA, "exec-A", "inst-A", "a-2", TestOutcome.Passed);
        ReportOrchestratorTest(terminalReporter, assemblyA, "exec-A", "inst-A", "a-3", TestOutcome.Fail);

        // Assembly B: 5 passed, 0 failed, 2 skipped.
        ReportOrchestratorTest(terminalReporter, assemblyB, "exec-B", "inst-B", "b-1", TestOutcome.Passed);
        ReportOrchestratorTest(terminalReporter, assemblyB, "exec-B", "inst-B", "b-2", TestOutcome.Passed);
        ReportOrchestratorTest(terminalReporter, assemblyB, "exec-B", "inst-B", "b-3", TestOutcome.Passed);
        ReportOrchestratorTest(terminalReporter, assemblyB, "exec-B", "inst-B", "b-4", TestOutcome.Passed);
        ReportOrchestratorTest(terminalReporter, assemblyB, "exec-B", "inst-B", "b-5", TestOutcome.Passed);
        ReportOrchestratorTest(terminalReporter, assemblyB, "exec-B", "inst-B", "b-6", TestOutcome.Skipped);
        ReportOrchestratorTest(terminalReporter, assemblyB, "exec-B", "inst-B", "b-7", TestOutcome.Skipped);

        terminalReporter.AssemblyRunCompleted(executionId: "exec-A", exitCode: 1, outputData: null, errorData: null);
        terminalReporter.AssemblyRunCompleted(executionId: "exec-B", exitCode: 0, outputData: null, errorData: null);

        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 1);

        string output = stringBuilderConsole.Output;
        Assert.Contains(ExpectedCounts(2, 1, 0), GetAssemblySummaryLine(output, assemblyA));
        Assert.Contains(ExpectedCounts(5, 0, 2), GetAssemblySummaryLine(output, assemblyB));
    }

    // Ported from the dotnet/sdk TerminalTestReporterTests: when an assembly's tests were retried, the per-assembly
    // summary appends a "/r{N}" segment so the user can tell the final counts came from retries. Attempt 1 fails the
    // test; attempt 2 passes it, so the final tally is 1 passed with 1 retried.
    [TestMethod]
    public void AssemblyRunCompleted_WhenTestsWereRetried_ShowsRetriedCount()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Flaky.Tests.dll" : "/repo/Flaky.Tests.dll";
        const string executionId = "exec-flaky";

        // Attempt 1: register the first instance and report a failure.
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1", attemptNumber: 1);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-1", testUid: "flaky-1", TestOutcome.Fail);

        // Attempt 2: the explicit attempt number identifies the retry; the failing test now passes.
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-2", attemptNumber: 2);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-2", testUid: "flaky-1", TestOutcome.Passed);

        terminalReporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);

        string assemblyLine = GetAssemblySummaryLine(stringBuilderConsole.Output, assembly);
        Assert.Contains(ExpectedCounts(1, 0, 0, retried: 1), assemblyLine);
    }

    // Companion to the test above driving the FULL lifecycle to validate the two retry-specific renderings the
    // dotnet/sdk orchestrator acceptance test RunTestProjectWithWithRetryFeature_ShouldSucceed asserts:
    //   1) each per-test result line is annotated with "(try N)" so retried attempts are distinguishable, and
    //   2) the run summary carries the dedicated "retried:" (and, for a recovered test, "flaky:") lines.
    // The in-process host never retries (isRetry stays false, TryCount stays 1), so neither rendering appears there.
    [TestMethod]
    public void TestExecutionCompleted_WhenTestsWereRetried_AnnotatesTryNumberAndSummaryRetriedCount()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.All,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Flaky.Tests.dll" : "/repo/Flaky.Tests.dll";
        const string executionId = "exec-flaky";

        // Attempt 1 fails the test...
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1", attemptNumber: 1);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-1", testUid: "flaky-1", TestOutcome.Fail);

        // ...attempt 2 retries and passes it.
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-2", attemptNumber: 2);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-2", testUid: "flaky-1", TestOutcome.Passed);

        terminalReporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 0);

        string output = stringBuilderConsole.Output;

        // 1) Per-test "(try N)" annotation: the failing first attempt is "(try 1)", the passing retry is "(try 2)".
        string tryOne = string.Format(CultureInfo.CurrentCulture, TerminalResources.Try, 1);
        string tryTwo = string.Format(CultureInfo.CurrentCulture, TerminalResources.Try, 2);
        Assert.Contains($"({tryOne})", output);
        Assert.Contains($"({tryTwo})", output);
        Assert.DoesNotContain($"({string.Format(CultureInfo.CurrentCulture, TerminalResources.Try, 3)})", output);

        // 2) The total line is a plain count again; the retry accounting moved to its own line, which distinguishes
        // the single retried test from the single extra run it cost.
        Assert.Contains($"{TerminalResources.TotalLowercase}: 1", output);
        Assert.DoesNotContain($"(+1 {TerminalResources.Retried})", output);
        Assert.Contains($"{TerminalResources.Retried}: {string.Format(CultureInfo.CurrentCulture, TerminalResources.RetriedTestsAndRuns, 1, 1)}", output);

        // The test failed once and then passed, so it is flaky and is both counted and named.
        Assert.Contains(string.Format(CultureInfo.CurrentCulture, TerminalResources.FlakyLowercase, 1), output);
        Assert.Contains(TerminalResources.FlakyTests, output);

        // The retry also surfaces in the per-assembly "(try N) Running tests from" banner.
        Assert.Contains($"({tryTwo}) {TerminalResources.RunningTestsFrom}", output);
    }

    // A test that is retried but keeps failing is retried-but-not-flaky: it must be counted under "retried:" and
    // must NOT appear in the flaky count or the "Flaky tests" section, whose whole point is "this one silently
    // recovered". Its failure is already reported in full by the normal failed-test rendering.
    [TestMethod]
    public void TestExecutionCompleted_WhenRetriedTestKeepsFailing_CountsRetriedButNotFlaky()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.All,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Broken.Tests.dll" : "/repo/Broken.Tests.dll";
        const string executionId = "exec-broken";

        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1", attemptNumber: 1);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-1", testUid: "broken-1", TestOutcome.Fail);

        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-2", attemptNumber: 2);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-2", testUid: "broken-1", TestOutcome.Fail);

        terminalReporter.AssemblyRunCompleted(executionId, exitCode: 2, outputData: null, errorData: null);
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 2);

        string output = stringBuilderConsole.Output;

        Assert.Contains($"{TerminalResources.Retried}: {string.Format(CultureInfo.CurrentCulture, TerminalResources.RetriedTestsAndRuns, 1, 1)}", output);
        Assert.DoesNotContain("flaky:", output);
        Assert.DoesNotContain(TerminalResources.FlakyTests, output);
    }

    // A folded data-driven test can report several final-attempt rows under the same uid. If any row is skipped,
    // the uid was retried but did not fully recover, so it must not be counted as flaky.
    [TestMethod]
    public void TestExecutionCompleted_WhenRetriedFoldedTestPassesAndSkips_CountsRetriedButNotFlaky()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.All,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Folded.Tests.dll" : "/repo/Folded.Tests.dll";
        const string executionId = "exec-folded";
        const string testUid = "folded-1";

        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1", attemptNumber: 1);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-1", testUid: testUid, TestOutcome.Fail);

        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-2", attemptNumber: 2);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-2", testUid: testUid, TestOutcome.Passed);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-2", testUid: testUid, TestOutcome.Skipped);

        terminalReporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 0);

        string output = stringBuilderConsole.Output;

        // The retry produced two results under the one uid, so it cost two extra runs even though only one test
        // was retried. Counting the first row alone would disagree with the retry extension, which counts results.
        Assert.Contains(ExpectedCounts(1, 0, 1, retried: 1), GetAssemblySummaryLine(output, assembly));
        Assert.Contains($"{TerminalResources.Retried}: {string.Format(CultureInfo.CurrentCulture, TerminalResources.RetriedTestsAndRuns, 1, 2)}", output);
        Assert.DoesNotContain("flaky:", output);
        Assert.DoesNotContain(TerminalResources.FlakyTests, output);
    }

    // --show-flaky-tests off suppresses both the "flaky:" count line and the "Flaky tests" section, while leaving
    // the "retried:" accounting (which is not part of the flaky feature) in place.
    [TestMethod]
    public void TestExecutionCompleted_WhenShowFlakyTestsIsOff_OmitsFlakyCountAndSection()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.All,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = true,
            ShowFlakyTests = false,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Flaky.Tests.dll" : "/repo/Flaky.Tests.dll";
        const string executionId = "exec-flaky-off";

        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1", attemptNumber: 1);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-1", testUid: "flaky-1", TestOutcome.Fail);

        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-2", attemptNumber: 2);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-2", testUid: "flaky-1", TestOutcome.Passed);

        terminalReporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 0);

        string output = stringBuilderConsole.Output;

        Assert.DoesNotContain("flaky:", output);
        Assert.DoesNotContain(TerminalResources.FlakyTests, output);
        Assert.Contains($"{TerminalResources.Retried}: {string.Format(CultureInfo.CurrentCulture, TerminalResources.RetriedTestsAndRuns, 1, 1)}", output);
    }

    // A run where nothing was retried must keep its historical summary exactly: no "flaky:" line and no "retried:"
    // line, so the common case is not made noisier by the feature.
    [TestMethod]
    public void TestExecutionCompleted_WhenNothingWasRetried_OmitsRetryLinesEntirely()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        TerminalTestReporter terminalReporter = CreateOrchestratorReporter(stringBuilderConsole);
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Stable.Tests.dll" : "/repo/Stable.Tests.dll";
        const string executionId = "exec-stable";

        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1", attemptNumber: 1);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, instanceId: "inst-1", testUid: "stable-1", TestOutcome.Passed);

        terminalReporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 0);

        string output = stringBuilderConsole.Output;

        Assert.DoesNotContain("flaky:", output);
        Assert.DoesNotContain($"{TerminalResources.Retried}: ", output);
    }

    // ShowRunSummary off is what a retry attempt (the second or a later one) of --retry-failed-tests runs with:
    // those re-run only the previously-failed tests, so their verdict and counts would describe a filtered subset
    // rather than the run. The orchestrator reconciles the attempts into one retry summary instead. The sections
    // the orchestrator does NOT restate — produced artifacts and the slowest-tests ranking — must survive.
    [TestMethod]
    public void TestExecutionCompleted_WhenRunSummaryIsSuppressed_KeepsArtifactsAndSlowestTests()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.All,
            SlowestTestsCount = 5,
            ShowRunSummary = false,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Attempt.Tests.dll" : "/repo/Attempt.Tests.dll";
        string artifact = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\attempt.trx" : "/repo/attempt.trx";
        const string executionId = "exec-attempt";

        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");
        terminalReporter.ArtifactAdded(outOfProcess: false, assembly: assembly, targetFramework: "net9.0", architecture: "x64", executionId: executionId, testName: null, artifact);
        terminalReporter.TestCompleted(
            assembly,
            targetFramework: "net9.0",
            architecture: "x64",
            executionId,
            instanceId: "inst-1",
            testNodeUid: "slow-1",
            displayName: "SlowTest",
            informativeMessage: null,
            TestOutcome.Passed,
            duration: TimeSpan.FromSeconds(3),
            exceptions: null,
            expected: null,
            actual: null,
            standardOutput: null,
            errorOutput: null);
        terminalReporter.AssemblyRunCompleted(executionId);
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 0);

        string output = stringBuilderConsole.Output;

        // The verdict and its counts belong to the orchestrator's retry summary now.
        Assert.DoesNotContain(TerminalResources.TestRunSummary, output);
        Assert.DoesNotContain($"{TerminalResources.TotalLowercase}: ", output);
        Assert.DoesNotContain($"{TerminalResources.FailedLowercase}: ", output);
        Assert.DoesNotContain($"{TerminalResources.SucceededLowercase}: ", output);

        // ...but nothing else is lost: the orchestrator never restates these.
        Assert.Contains(TerminalResources.InProcessArtifactsProduced, output);
        Assert.Contains("attempt.trx", output);
        Assert.Contains(TerminalResources.SlowestTests, output);
        Assert.Contains("SlowTest", output);
    }

    // The default (ShowRunSummary on) must be completely unaffected: a normal run — and the first attempt of a
    // retried one, which executes the whole suite — still prints its verdict and counts.
    [TestMethod]
    public void TestExecutionCompleted_ByDefault_StillPrintsRunSummary()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.All,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Normal.Tests.dll" : "/repo/Normal.Tests.dll";
        const string executionId = "exec-normal";

        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");
        terminalReporter.TestCompleted(
            assembly,
            targetFramework: "net9.0",
            architecture: "x64",
            executionId,
            instanceId: "inst-1",
            testNodeUid: "t-1",
            displayName: "SomeTest",
            informativeMessage: null,
            TestOutcome.Passed,
            duration: TimeSpan.FromMilliseconds(5),
            exceptions: null,
            expected: null,
            actual: null,
            standardOutput: null,
            errorOutput: null);
        terminalReporter.AssemblyRunCompleted(executionId);
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 0);

        string output = stringBuilderConsole.Output;

        Assert.Contains(TerminalResources.TestRunSummary, output);
        Assert.Contains($"{TerminalResources.TotalLowercase}: 1", output);
        Assert.Contains($"{TerminalResources.SucceededLowercase}: 1", output);
    }

    // Orchestrator discovery (dotnet test --list-tests across N assemblies): each assembly gets a
    // "Discovered N tests in assembly - <link>" header with its test names listed, and the run ends with a
    // "Discovered M tests in K assemblies." total. The in-process host (ShowAssembly off) keeps its own
    // "Test discovery summary: found N test(s)" format, covered by the existing discovery tests.
    [TestMethod]
    public void AppendTestDiscoverySummary_ForOrchestrator_PrintsPerAssemblyDiscoveredCountsAndTotal()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        TerminalTestReporter terminalReporter = CreateOrchestratorReporter(stringBuilderConsole);
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 2, isDiscovery: true, isHelp: false, isRetry: false);

        string assemblyA = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\A.Tests.dll" : "/repo/A.Tests.dll";
        string assemblyB = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\B.Tests.dll" : "/repo/B.Tests.dll";

        terminalReporter.AssemblyRunStarted(assemblyA, "net9.0", "x64", executionId: "exec-A", instanceId: "inst-A");
        terminalReporter.AssemblyRunStarted(assemblyB, "net9.0", "x64", executionId: "exec-B", instanceId: "inst-B");

        terminalReporter.TestDiscovered("exec-A", "A.Test1");
        terminalReporter.TestDiscovered("exec-A", "A.Test2");
        terminalReporter.TestDiscovered("exec-B", "B.Test1");

        terminalReporter.AssemblyRunCompleted("exec-A");
        terminalReporter.AssemblyRunCompleted("exec-B");
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 0);

        string output = stringBuilderConsole.Output;

        // Per-assembly discovered-count headers and the listed test names.
        Assert.Contains(string.Format(CultureInfo.CurrentCulture, TerminalResources.DiscoveredTestsInAssembly, 2), output);
        Assert.Contains(string.Format(CultureInfo.CurrentCulture, TerminalResources.DiscoveredTestsInAssembly, 1), output);
        Assert.Contains("A.Test1", output);
        Assert.Contains("B.Test1", output);

        // Run-level total across both assemblies.
        Assert.Contains(string.Format(CultureInfo.CurrentCulture, TerminalResources.DiscoveredTestsSummary, 3, 2), output);

        // The in-process-only "Test discovery summary: found N test(s)" wording must NOT appear for the orchestrator.
        Assert.DoesNotContain(string.Format(CultureInfo.CurrentCulture, TerminalResources.TestDiscoverySummarySingular, 3), output);
    }

    [TestMethod]
    public void AssemblyRunCompleted_WhenKnownAssemblyFails_PrintsExecutableSummary()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        TerminalTestReporter terminalReporter = CreateOrchestratorReporter(stringBuilderConsole);
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Failing.dll" : "/repo/Failing.dll";
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", "exec-1", "inst-1");
        ReportOrchestratorTest(terminalReporter, assembly, "exec-1", "inst-1", "t-1", TestOutcome.Fail);

        terminalReporter.AssemblyRunCompleted("exec-1", exitCode: 3, outputData: "the stdout", errorData: "the stderr");

        string output = stringBuilderConsole.Output;
        Assert.Contains($"{TerminalResources.ExitCode}: 3", output);
        Assert.Contains("the stdout", output);
        Assert.Contains("the stderr", output);
        Assert.IsFalse(terminalReporter.HasHandshakeFailure);
    }

    [TestMethod]
    public void AssemblyRunCompleted_WhenKnownAssemblySucceeds_DoesNotPrintExecutableSummary()
    {
        var stringBuilderConsole = new StringBuilderConsole();

        // Keep the default ShowAssemblyStartAndComplete: true so the reporter DOES print the per-assembly summary
        // line. Otherwise a zero-exit run writes nothing at all and the DoesNotContain assertion below passes
        // vacuously instead of verifying that the executable-summary block is specifically suppressed on success.
        TerminalTestReporter terminalReporter = CreateOrchestratorReporter(stringBuilderConsole);
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Passing.dll" : "/repo/Passing.dll";
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", "exec-1", "inst-1");
        ReportOrchestratorTest(terminalReporter, assembly, "exec-1", "inst-1", "t-1", TestOutcome.Passed);

        terminalReporter.AssemblyRunCompleted("exec-1", exitCode: 0, outputData: "ignored", errorData: "ignored");

        // The per-assembly summary line is printed (proving the run produced output)...
        string assemblyLine = GetAssemblySummaryLine(stringBuilderConsole.Output, assembly);
        Assert.Contains(ExpectedCounts(1, 0, 0), assemblyLine);

        // ...but on success the executable summary (exit code + captured output) must not be printed.
        Assert.DoesNotContain($"{TerminalResources.ExitCode}:", stringBuilderConsole.Output);
    }

    // Drives the dotnet/sdk acceptance scenario RunMTPProjectThatCrashesWithExitCodeNonZero_ShouldFail_WithSameExitCode:
    // an assembly whose tests all pass but whose process exits non-zero (a crash / explicit non-zero exit) is a run
    // failure. The run-summary verdict must escalate to "Failed!" even though failed-test count is zero — but only
    // AFTER the zero-tests branch, so a legitimately empty project is unaffected (covered separately).
    [TestMethod]
    public void TestExecutionCompleted_WhenAssemblyExitsNonZeroButTestsPassed_ReportsFailedVerdict()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        TerminalTestReporter terminalReporter = CreateOrchestratorReporter(stringBuilderConsole);
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Crashy.dll" : "/repo/Crashy.dll";
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", "exec-1", "inst-1");
        ReportOrchestratorTest(terminalReporter, assembly, "exec-1", "inst-1", "t-1", TestOutcome.Passed);

        // The process exits 47 even though the single test passed -> Success is false.
        terminalReporter.AssemblyRunCompleted("exec-1", exitCode: 47, outputData: null, errorData: null);
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 47);

        string output = stringBuilderConsole.Output;

        // The run verdict escalates to "Failed!" (not "Passed!") because the assembly process failed.
        Assert.Contains($"{TerminalResources.TestRunSummary} {TerminalResources.Failed}!", output);
        Assert.DoesNotContain($"{TerminalResources.TestRunSummary} {TerminalResources.Passed}!", output);

        // The summary surfaces the failed-process count on a dedicated "error: 1" line.
        Assert.Contains($"{TerminalResources.Error}: 1", output);
    }

    [TestMethod]
    public void TestExecutionCompleted_WithInvalidCommandLineExitCode_PrintsDescriptionAndDocumentationLink()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        TerminalTestReporter terminalReporter = CreateOrchestratorReporter(stringBuilderConsole);
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: (int)ExitCode.InvalidCommandLine);

        string expected = string.Format(
            CultureInfo.CurrentCulture,
            TerminalResources.TestRunExitCode,
            (int)ExitCode.InvalidCommandLine,
            TerminalResources.ExitCodeInvalidCommandLineDescription);
        Assert.Contains(expected, stringBuilderConsole.Output);
    }

    [TestMethod]
    public void TestExecutionCompleted_InDiscoveryModeWithInvalidCommandLineExitCode_PrintsDiscoveryDescription()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        TerminalTestReporter terminalReporter = CreateOrchestratorReporter(stringBuilderConsole);
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: true, isHelp: false, isRetry: false);

        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: (int)ExitCode.InvalidCommandLine);

        string expected = string.Format(
            CultureInfo.CurrentCulture,
            TerminalResources.TestDiscoveryExitCode,
            (int)ExitCode.InvalidCommandLine,
            TerminalResources.ExitCodeInvalidCommandLineDescription);
        Assert.Contains(expected, stringBuilderConsole.Output);
    }

    [TestMethod]
    public void GetExitCodeDescription_MapsEveryKnownFailureExitCode()
    {
        foreach (ExitCode exitCode in (ExitCode[])Enum.GetValues(typeof(ExitCode)))
        {
            if (exitCode == ExitCode.Success)
            {
                continue;
            }

            Assert.AreNotEqual(
                TerminalResources.ExitCodeUnknownDescription,
                TerminalTestReporter.GetExitCodeDescription((int)exitCode),
                $"Exit code '{exitCode}' should have a description.");
        }

        Assert.AreEqual(TerminalResources.ExitCodeUnknownDescription, TerminalTestReporter.GetExitCodeDescription(42));
    }

    [TestMethod]
    public void TestExecutionCompleted_WhenHandshakeFailures_PrintsRecapAndFailsRun()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        TerminalTestReporter terminalReporter = CreateOrchestratorReporter(stringBuilderConsole, showAssemblyStartAndComplete: false);
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 2, isDiscovery: false, isHelp: false, isRetry: false);

        // Two assemblies fail to handshake (their execution ids were never registered). The assembly paths are not
        // observable here: an unregistered completion is recorded with assemblyPath: string.Empty.
        terminalReporter.AssemblyRunCompleted("never-A", exitCode: 1, outputData: null, errorData: "A failed");
        terminalReporter.AssemblyRunCompleted("never-B", exitCode: 2, outputData: null, errorData: "B failed");

        Assert.IsTrue(terminalReporter.HasHandshakeFailure);

        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 1);

        string output = stringBuilderConsole.Output;

        // The end-of-run recap header is printed and the captured failure output is surfaced.
        Assert.Contains(TerminalResources.HandshakeFailuresHeader, output);
        Assert.Contains("A failed", output);
        Assert.Contains("B failed", output);

        // With every assembly failing to handshake and zero tests, the summary verdict is "Failed!", not the
        // benign "Zero tests ran" (dotnet/sdk#51608).
        Assert.Contains($"{TerminalResources.TestRunSummary} {TerminalResources.Failed}!", output);
    }

    // dotnet/sdk#51952: an assembly that DOES handshake but then exits non-zero without any failed test (a crash,
    // Environment.FailFast, a hang-dump kill, an option rejected after the handshake, ...) has its process output
    // printed inline when it completes, which is easily lost in the middle of a large multi-assembly run. The
    // end-of-run summary must re-print an "Errored assemblies:" recap with the captured output so it is discoverable.
    [TestMethod]
    public void TestExecutionCompleted_WhenAssemblyErroredWithoutFailedTests_ReprintsErroredAssemblyRecap()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        TerminalTestReporter terminalReporter = CreateOrchestratorReporter(stringBuilderConsole, showAssemblyStartAndComplete: false);
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Crashy.dll" : "/repo/Crashy.dll";
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", "exec-1", "inst-1");
        ReportOrchestratorTest(terminalReporter, assembly, "exec-1", "inst-1", "t-1", TestOutcome.Passed);

        // The single test passed but the process exits non-zero -> error category (FailedTests == 0).
        terminalReporter.AssemblyRunCompleted("exec-1", exitCode: 42, outputData: "boom stdout", errorData: "boom stderr");

        // It is NOT a handshake failure (the assembly was registered).
        Assert.IsFalse(terminalReporter.HasHandshakeFailure);

        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 42);

        string output = stringBuilderConsole.Output;

        // The end-of-run recap header is printed and identifies the errored assembly with its captured output.
        Assert.Contains(TerminalResources.ErroredAssembliesHeader, output);
        string recap = output[output.IndexOf(TerminalResources.ErroredAssembliesHeader, StringComparison.Ordinal)..];
        Assert.Contains("Crashy.dll", recap);
        Assert.Contains($"{TerminalResources.ExitCode}: 42", recap);
        Assert.Contains("boom stdout", recap);
        Assert.Contains("boom stderr", recap);
    }

    // Guard for the recap's scope: an assembly that exits non-zero BECAUSE a test failed must not be added to the
    // "Errored assemblies:" recap - those failures are already reported per-test, and re-dumping every failing
    // assembly's process output at the end would be noise. The recap is reserved for unexplained process errors.
    [TestMethod]
    public void TestExecutionCompleted_WhenAssemblyExitedNonZeroWithFailedTests_DoesNotReprintErroredAssemblyRecap()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        TerminalTestReporter terminalReporter = CreateOrchestratorReporter(stringBuilderConsole, showAssemblyStartAndComplete: false);
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Failing.dll" : "/repo/Failing.dll";
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", "exec-1", "inst-1");
        ReportOrchestratorTest(terminalReporter, assembly, "exec-1", "inst-1", "t-1", TestOutcome.Fail);

        terminalReporter.AssemblyRunCompleted("exec-1", exitCode: 1, outputData: null, errorData: null);
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 1);

        // No "Errored assemblies:" recap: the failure is already reported through the failed test.
        Assert.DoesNotContain(TerminalResources.ErroredAssembliesHeader, stringBuilderConsole.Output);
    }

    [TestMethod]
    public void AssemblyRunStarted_AfterRetry_RendersLatestAttemptCounts()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        TerminalTestReporter terminalReporter = CreateOrchestratorReporter(stringBuilderConsole);
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Flaky.dll" : "/repo/Flaky.dll";

        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", "exec-1", "inst-1");
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", "exec-1", "inst-2");

        // Re-registering the same instance id is a no-op (not a new attempt).
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", "exec-1", "inst-2");

        ReportOrchestratorTest(terminalReporter, assembly, "exec-1", "inst-2", "t-1", TestOutcome.Passed);
        terminalReporter.AssemblyRunCompleted("exec-1", exitCode: 0, outputData: null, errorData: null);

        // The per-assembly counts block reflects the latest attempt's single pass. (The "/r" segment tracks
        // RetriedFailedTests - tests that failed then passed on retry - which is 0 here, not the attempt count.)
        string assemblyLine = GetAssemblySummaryLine(stringBuilderConsole.Output, assembly);
        Assert.Contains(ExpectedCounts(1, 0, 0), assemblyLine);
    }

    [TestMethod]
    public void AssemblyRunStarted_WithMultipleInstancesInOneAttempt_DoesNotTreatShardsAsRetries()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        TerminalTestReporter terminalReporter = CreateOrchestratorReporter(stringBuilderConsole);
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\ShardedFlaky.dll" : "/repo/ShardedFlaky.dll";
        const string executionId = "exec-sharded";

        Parallel.Invoke(
            () =>
            {
                terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, "attempt-1-shard-1", attemptNumber: 1);
                ReportOrchestratorTest(terminalReporter, assembly, executionId, "attempt-1-shard-1", "flaky", TestOutcome.Fail);
            },
            () =>
            {
                terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, "attempt-1-shard-2", attemptNumber: 1);
                ReportOrchestratorTest(terminalReporter, assembly, executionId, "attempt-1-shard-2", "passing", TestOutcome.Passed);
            });

        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, "attempt-2-shard-1", attemptNumber: 2);
        ReportOrchestratorTest(terminalReporter, assembly, executionId, "attempt-2-shard-1", "flaky", TestOutcome.Passed);
        terminalReporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);

        string output = stringBuilderConsole.Output;
        Assert.Contains(ExpectedCounts(2, 0, 0, retried: 1), GetAssemblySummaryLine(output, assembly));
        Assert.Contains($"({string.Format(CultureInfo.CurrentCulture, TerminalResources.Try, 2)})", output);
        Assert.DoesNotContain($"({string.Format(CultureInfo.CurrentCulture, TerminalResources.Try, 3)})", output);
    }

    [TestMethod]
    public void TestExecutionCompleted_WhenShowSlowestTestsSet_PrintsFlatSlowestSectionRankedByDuration()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            SlowestTestsCount = 2,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", "0", "0");

        // A failed slowest test and a passed medium test should surface (all outcomes are eligible); the fast skipped
        // test falls outside the requested top-2.
        terminalReporter.TestCompleted("0", testNodeUid: "SlowFailedTest", "SlowFailedTest", TestOutcome.Fail, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: "boom", exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.TestCompleted("0", testNodeUid: "MediumPassedTest", "MediumPassedTest", TestOutcome.Passed, TimeSpan.FromSeconds(5),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.TestCompleted("0", testNodeUid: "FastSkippedTest", "FastSkippedTest", TestOutcome.Skipped, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);

        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: null);

        string output = stringBuilderConsole.Output;
        int headerIndex = output.IndexOf(TerminalResources.SlowestTests, StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, headerIndex, $"Expected a slowest-tests section. Output:{Environment.NewLine}{output}");

        string slowestSection = output.Substring(headerIndex);
        int slowIndex = slowestSection.IndexOf("SlowFailedTest", StringComparison.Ordinal);
        int mediumIndex = slowestSection.IndexOf("MediumPassedTest", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, slowIndex, "Slowest test should be listed.");
        Assert.IsGreaterThanOrEqualTo(0, mediumIndex, "Second-slowest test should be listed.");
        Assert.IsLessThan(mediumIndex, slowIndex, "Tests should be listed from slowest to fastest.");
        Assert.IsFalse(slowestSection.Contains("FastSkippedTest", StringComparison.Ordinal), "The fastest test should not appear in the top-2 slowest section.");
    }

    [TestMethod]
    public void TestExecutionCompleted_WhenShowSlowestTestsNotSet_DoesNotPrintSlowestSection()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", "0", "0");
        terminalReporter.TestCompleted("0", testNodeUid: "SomeTest", "SomeTest", TestOutcome.Passed, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: null);

        Assert.IsFalse(stringBuilderConsole.Output.Contains(TerminalResources.SlowestTests, StringComparison.Ordinal));
    }

    // Verifies the reporter's multi-assembly rendering path: when SlowestTestsCount is set and more than one
    // assembly is registered (as the dotnet test orchestrator does), each assembly gets its own slowest-tests
    // sub-list. This exercises the shared reporter directly; note that wiring `dotnet test --show-slowest-tests`
    // to set SlowestTestsCount is owned by the dotnet/sdk CLI (TerminalReporterContract.props excludes the MTP
    // options provider) and is out of scope for this repo.
    [TestMethod]
    public void TestExecutionCompleted_WithMultipleAssemblies_WhenShowSlowestTestsSet_PrintsPerAssemblySlowest()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = false,
            SlowestTestsCount = 1,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 2, isDiscovery: false, isHelp: false, isRetry: false);

        string assemblyA = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\A.Tests.dll" : "/repo/A.Tests.dll";
        string assemblyB = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\B.Tests.dll" : "/repo/B.Tests.dll";
        terminalReporter.AssemblyRunStarted(assemblyA, "net9.0", "x64", executionId: "exec-A", instanceId: "inst-A");
        terminalReporter.AssemblyRunStarted(assemblyB, "net9.0", "x64", executionId: "exec-B", instanceId: "inst-B");

        ReportOrchestratorTestWithDuration(terminalReporter, assemblyA, "exec-A", "inst-A", "a-slow", TestOutcome.Passed, TimeSpan.FromSeconds(9));
        ReportOrchestratorTestWithDuration(terminalReporter, assemblyA, "exec-A", "inst-A", "a-fast", TestOutcome.Passed, TimeSpan.FromSeconds(7));
        ReportOrchestratorTestWithDuration(terminalReporter, assemblyB, "exec-B", "inst-B", "b-slow", TestOutcome.Passed, TimeSpan.FromSeconds(6));
        ReportOrchestratorTestWithDuration(terminalReporter, assemblyB, "exec-B", "inst-B", "b-fast", TestOutcome.Passed, TimeSpan.FromSeconds(2));

        terminalReporter.AssemblyRunCompleted(executionId: "exec-A", exitCode: 0, outputData: null, errorData: null);
        terminalReporter.AssemblyRunCompleted(executionId: "exec-B", exitCode: 0, outputData: null, errorData: null);
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 0);

        string output = stringBuilderConsole.Output;
        int headerIndex = output.IndexOf(TerminalResources.SlowestTests, StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, headerIndex, $"Expected a slowest-tests section. Output:{Environment.NewLine}{output}");

        string slowestSection = output.Substring(headerIndex);
        // Durations are chosen so a-fast (7s) is globally slower than b-slow (6s): a merged global ranking would
        // surface both A tests and drop b-slow, so asserting b-slow is present and a-fast is absent proves the
        // ranking is scoped per assembly (each assembly contributes only its own top-1).
        Assert.Contains("a-slow", slowestSection);
        Assert.Contains("b-slow", slowestSection);
        Assert.IsFalse(slowestSection.Contains("a-fast", StringComparison.Ordinal), "Faster test of assembly A should not appear in its top-1 slowest.");
        Assert.IsFalse(slowestSection.Contains("b-fast", StringComparison.Ordinal), "Faster test of assembly B should not appear in its top-1 slowest.");
    }

    // Regression test for the retry case: a timed first attempt followed by a retry that reports no timing must
    // drop the stale first-attempt duration instead of keeping it ranked in the slowest section.
    [TestMethod]
    public void TestExecutionCompleted_WhenTimedTestRetriedWithoutTiming_DropsStaleDurationFromSlowest()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = false,
            SlowestTestsCount = 5,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Flaky.Tests.dll" : "/repo/Flaky.Tests.dll";
        const string executionId = "exec-flaky";

        // Attempt 1: the flaky test fails with a large (10s) reported duration, and a stable test passes quickly.
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");
        ReportOrchestratorTestWithDuration(terminalReporter, assembly, executionId, "inst-1", "flaky", TestOutcome.Fail, TimeSpan.FromSeconds(10));
        ReportOrchestratorTestWithDuration(terminalReporter, assembly, executionId, "inst-1", "stable", TestOutcome.Passed, TimeSpan.FromSeconds(1));

        // Attempt 2 (new instance id): the retry passes but reports no timing.
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-2");
        ReportOrchestratorTestWithDuration(terminalReporter, assembly, executionId, "inst-2", "flaky", TestOutcome.Passed, duration: null);

        terminalReporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 0);

        string output = stringBuilderConsole.Output;
        int headerIndex = output.IndexOf(TerminalResources.SlowestTests, StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, headerIndex, $"Expected a slowest-tests section. Output:{Environment.NewLine}{output}");

        string slowestSection = output.Substring(headerIndex);
        Assert.Contains("stable", slowestSection);
        Assert.IsFalse(slowestSection.Contains("flaky", StringComparison.Ordinal), "The retried test's stale first-attempt duration should have been dropped once the retry reported no timing.");
    }

    // Regression test for the retry-replacement behavior: when the same uid is reported across two attempts with
    // different durations, only the latest attempt's duration must be ranked (not the earlier attempt's).
    [TestMethod]
    public void TestExecutionCompleted_WhenTestRetriedWithDifferentDuration_RanksOnlyLatestAttempt()
    {
        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = false,
            SlowestTestsCount = 5,
        });

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: true);

        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\repo\Flaky.Tests.dll" : "/repo/Flaky.Tests.dll";
        const string executionId = "exec-flaky";

        // Attempt 1: the flaky test fails taking 10s; another test passes taking 5s.
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-1");
        ReportOrchestratorTestWithDuration(terminalReporter, assembly, executionId, "inst-1", "flaky", TestOutcome.Fail, TimeSpan.FromSeconds(10));
        ReportOrchestratorTestWithDuration(terminalReporter, assembly, executionId, "inst-1", "other", TestOutcome.Passed, TimeSpan.FromSeconds(5));

        // Attempt 2 (new instance id): the retry passes quickly (2s).
        terminalReporter.AssemblyRunStarted(assembly, "net9.0", "x64", executionId, instanceId: "inst-2");
        ReportOrchestratorTestWithDuration(terminalReporter, assembly, executionId, "inst-2", "flaky", TestOutcome.Passed, TimeSpan.FromSeconds(2));

        terminalReporter.AssemblyRunCompleted(executionId, exitCode: 0, outputData: null, errorData: null);
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: 0);

        string output = stringBuilderConsole.Output;
        int headerIndex = output.IndexOf(TerminalResources.SlowestTests, StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, headerIndex, $"Expected a slowest-tests section. Output:{Environment.NewLine}{output}");

        string slowestSection = output.Substring(headerIndex);
        // The stale 10s first attempt must not be ranked; the latest attempt's 2s wins, so 'other' (5s) ranks above
        // 'flaky' (2s). If the first attempt leaked, 'flaky' would rank first and the 10s duration would appear.
        Assert.IsFalse(slowestSection.Contains("10s", StringComparison.Ordinal), "The first attempt's 10s duration must not be ranked after the retry replaced it.");
        int otherIndex = slowestSection.IndexOf("other", StringComparison.Ordinal);
        int flakyIndex = slowestSection.IndexOf("flaky", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, otherIndex, "Expected 'other' to be listed.");
        Assert.IsGreaterThanOrEqualTo(0, flakyIndex, "Expected 'flaky' to be listed.");
        Assert.IsLessThan(flakyIndex, otherIndex, "'other' (5s) should rank above the retried 'flaky' (2s), proving only the latest attempt's duration is used.");
    }

    private static TerminalTestReporter CreateOrchestratorReporter(StringBuilderConsole console, bool showAssemblyStartAndComplete = true)
        => new(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = showAssemblyStartAndComplete,
        });

    private static void ReportOrchestratorTest(TerminalTestReporter reporter, string assembly, string executionId, string instanceId, string testUid, TestOutcome outcome)
        => reporter.TestCompleted(
            assembly,
            targetFramework: "net9.0",
            architecture: "x64",
            executionId,
            instanceId,
            testNodeUid: testUid,
            displayName: testUid,
            informativeMessage: null,
            outcome,
            duration: TimeSpan.FromMilliseconds(1),
            exceptions: null,
            expected: null,
            actual: null,
            standardOutput: null,
            errorOutput: null);

    private static void ReportOrchestratorTestWithDuration(TerminalTestReporter reporter, string assembly, string executionId, string instanceId, string testUid, TestOutcome outcome, TimeSpan? duration)
        => reporter.TestCompleted(
            assembly,
            targetFramework: "net9.0",
            architecture: "x64",
            executionId,
            instanceId,
            testNodeUid: testUid,
            displayName: testUid,
            informativeMessage: null,
            outcome,
            duration,
            exceptions: null,
            expected: null,
            actual: null,
            standardOutput: null,
            errorOutput: null);

    private static string GetAssemblySummaryLine(string output, string assemblyPath)
        => Array.Find(
               output.Split('\n'),
               line => line.Contains(assemblyPath, StringComparison.Ordinal) && line.Contains("[+", StringComparison.Ordinal))
           ?? throw new InvalidOperationException(
               $"Expected output to contain a per-assembly summary line for '{assemblyPath}', but it did not. Full output:{Environment.NewLine}{output}");

    // The reporter renders the per-assembly counts with CultureInfo.CurrentCulture, so build the expected bracket the
    // same way; this keeps the assertion correct under cultures that use non-Latin digit shapes.
    private static string ExpectedCounts(int passed, int failed, int skipped)
        => $"[+{passed.ToString(CultureInfo.CurrentCulture)}/x{failed.ToString(CultureInfo.CurrentCulture)}/?{skipped.ToString(CultureInfo.CurrentCulture)}]";

    private static string ExpectedCounts(int passed, int failed, int skipped, int retried)
        => $"[+{passed.ToString(CultureInfo.CurrentCulture)}/x{failed.ToString(CultureInfo.CurrentCulture)}/?{skipped.ToString(CultureInfo.CurrentCulture)}/r{retried.ToString(CultureInfo.CurrentCulture)}]";

    [TestMethod]
    public void TerminalTestReporter_WhenReusedAcrossSessions_DoesNotLeakArtifactsOrCancelledState()
    {
        // Reproduces the HotReload reuse case: the same reporter instance runs multiple sessions. After a session
        // completes, the per-run state (artifacts, cancellation) must be reset so a later session neither re-prints
        // the previous session's artifacts nor stays stuck in the aborted state.
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";
        string folder = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\" : "/mnt/work/";
        string firstSessionArtifact = $"{folder}first-session-artifact.txt";

        var stringBuilderConsole = new StringBuilderConsole();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.Failed | TestResultVisibility.Skipped,
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
        });

        // First session: produces an artifact and is cancelled.
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted(assembly, "net8.0", "x64", "0", "0");
        terminalReporter.TestCompleted("0", testNodeUid: "T1", "T1", TestOutcome.Passed, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.ArtifactAdded(outOfProcess: false, assembly: assembly, targetFramework: "net8.0", architecture: "x64", executionId: "0", testName: null, firstSessionArtifact);
        terminalReporter.StartCancelling();
        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: null);

        // Second session on the SAME reporter: no artifacts, not cancelled.
        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, workerCount: 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted(assembly, "net8.0", "x64", "0", "0");
        int outputLengthBeforeSecondSummary = stringBuilderConsole.Output.Length;
        terminalReporter.TestCompleted("0", testNodeUid: "T2", "T2", TestOutcome.Passed, TimeSpan.FromSeconds(1),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);
        terminalReporter.AssemblyRunCompleted("0");
        terminalReporter.TestExecutionCompleted(DateTimeOffset.MaxValue, exitCode: null);

        string secondSessionOutput = stringBuilderConsole.Output.Substring(outputLengthBeforeSecondSummary);

        // The first session's artifact must not be re-printed in the second session's summary.
        Assert.DoesNotContain(firstSessionArtifact, secondSessionOutput);

        // The second session is a clean pass, so its summary must not be marked as failed/aborted.
        Assert.DoesNotContain(TerminalResources.Aborted, secondSessionOutput);
        Assert.Contains("  failed: 0", secondSessionOutput);
    }

    [TestMethod]
    public void SimpleTerminal_UsesWindowWidthNotBufferWidth()
    {
        // Arrange - Create a console where BufferWidth and WindowWidth are different
        var console = new TestConsoleWithDifferentBufferAndWindowWidth
        {
            BufferWidth = 4096,
            WindowWidth = 120,
        };

        var terminal = new NonAnsiTerminal(console);

        // Assert - Width should use WindowWidth, not BufferWidth
        Assert.AreEqual(120, terminal.Width);
    }

    [TestMethod]
    public void AnsiTerminal_UsesWindowWidthNotBufferWidth()
    {
        // Arrange - Create a console where BufferWidth and WindowWidth are different
        var console = new TestConsoleWithDifferentBufferAndWindowWidth
        {
            BufferWidth = 4096,
            WindowWidth = 120,
        };

        var terminal = new AnsiTerminal(console);

        // Assert - Width should use WindowWidth, not BufferWidth
        Assert.AreEqual(120, terminal.Width);
    }

    /// <summary>
    /// Locks in the PR #8348 fix for issue #6753: when the progress state has not changed between
    /// two refresh ticks (same <c>ProgressId</c> + <c>ProgressVersion</c>), the renderer must only
    /// rewrite the duration cell instead of erasing and re-emitting the whole progress line.
    ///
    /// Before the fix the optimization was guarded by a <c>&amp;&amp; false</c> leftover, which made every
    /// 500 ms tick fall through to the full re-render branch (<c>CSI K</c> + counters + assembly name).
    /// This test fails if that branch is ever disabled again.
    /// </summary>
    [TestMethod]
    public void AnsiTerminal_ProgressFrame_OnlyUpdatesDuration_WhenProgressVersionUnchanged()
    {
        string targetFramework = "net8.0";
        string architecture = "x64";
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";

        var stringBuilderConsole = new StringBuilderConsole();
        var stopwatchFactory = new StopwatchFactory();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            AnsiMode = AnsiMode.ForceAnsi,

            // Intentionally do NOT enable ShowActiveTests: the optimization is per-line and we keep
            // the rendered frame to a single line (the assembly progress) to make assertions simple.
            ShowActiveTests = false,
            ShowProgress = () => true,
        })
        {
            CreateStopwatch = stopwatchFactory.CreateStopwatch,
        };

        // Gate the refresher thread so renders happen one at a time, on our cue, with deterministic
        // duration values. Without this, the 500 ms timer would race with our assertions.
        var renderGate = new AutoResetEvent(initialState: false);
        var renderDone = new AutoResetEvent(initialState: false);
        terminalReporter.OnProgressStartUpdate += (sender, args) => renderGate.WaitOne();
        terminalReporter.OnProgressStopUpdate += (sender, args) => renderDone.Set();

        terminalReporter.TestExecutionStarted(DateTimeOffset.MinValue, 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");

        // Pick a starting elapsed value whose rendered form ("1s") has the same length as the value
        // we will use for the second tick ("2s"). The duration-only path only fires when the rendered
        // duration string has the same length as the one rendered in the previous frame.
        stopwatchFactory.AddTime(TimeSpan.FromSeconds(1));

        // First tick: nothing was rendered yet, so this is the full frame.
        int beforeFirstRender = stringBuilderConsole.Output.Length;
        renderGate.Set();
        renderDone.WaitOne();
        string firstRender = stringBuilderConsole.Output[beforeFirstRender..];

        // Sanity: the first render is the full frame (counters + assembly name + duration).
        Assert.Contains("assembly.dll", firstRender);
        Assert.Contains("(1s)", firstRender);

        // Advance the clock by 1 second without touching any progress state. The worker version is
        // unchanged, so the next render should take the "same Id + Version → duration-only" path.
        stopwatchFactory.AddTime(TimeSpan.FromSeconds(1));

        int beforeSecondRender = stringBuilderConsole.Output.Length;
        renderGate.Set();
        renderDone.WaitOne();
        string secondRender = stringBuilderConsole.Output[beforeSecondRender..];

        // The duration-only path writes only the new duration with cursor positioning; it must not
        // re-emit the counters, the assembly name, or a CSI K erase-in-line.
        Assert.Contains("(2s)", secondRender);
        Assert.DoesNotContain("assembly.dll", secondRender);
        Assert.DoesNotContain("(1s)", secondRender);
        Assert.DoesNotContain($"{AnsiCodes.CSI}{AnsiCodes.EraseInLine}", secondRender);
        Assert.DoesNotContain("✓", secondRender);
        Assert.Contains(AnsiCodes.SetCursorHorizontal(250), secondRender);

        // Note: we deliberately do not stop the reporter here. The refresher thread is a background
        // thread that is currently blocked in OnProgressStartUpdate; calling StopShowingProgress
        // (which Joins the thread) would deadlock. The existing tests in this file follow the same
        // pattern - the thread dies with the test process.
    }

    /// <summary>
    /// Reproduces the bug from issue #7240: when Console.BufferWidth > Console.WindowWidth,
    /// the ANSI cursor positioning places timings off-screen because it was using BufferWidth
    /// (capped to 250) instead of WindowWidth.
    ///
    /// Before fix: cursor goes to column 242 (= MaxColumn 250 - 8), off-screen for 120-col window.
    /// After fix:  cursor goes to column 112 (= WindowWidth 120 - 8), visible in window.
    /// </summary>
    [TestMethod]
    public void AnsiTerminal_ProgressFrame_UseWindowWidthForCursorPositioning_WhenBufferWidthIsLarger()
    {
        string targetFramework = "net8.0";
        string architecture = "x64";
        string assembly = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? @"C:\work\assembly.dll" : "/mnt/work/assembly.dll";

        // Console with BufferWidth=4096 but WindowWidth=120, mimicking the bug scenario.
        var stringBuilderConsole = new StringBuilderConsoleWithCustomWidths(bufferWidth: 4096, windowWidth: 120);
        var stopwatchFactory = new StopwatchFactory();
        var terminalReporter = new TerminalTestReporter(stringBuilderConsole, static () => false, new TerminalTestReporterOptions
        {
            ShowTestResults = TestResultVisibility.All,
            AnsiMode = AnsiMode.ForceAnsi,
            ShowActiveTests = true,
            ShowProgress = () => true,
        })
        {
            CreateStopwatch = stopwatchFactory.CreateStopwatch,
        };

        var startHandle = new AutoResetEvent(initialState: false);
        var stopHandle = new AutoResetEvent(initialState: false);

        terminalReporter.OnProgressStartUpdate += (sender, args) => startHandle.WaitOne();
        terminalReporter.OnProgressStopUpdate += (sender, args) => stopHandle.Set();

        DateTimeOffset startTime = DateTimeOffset.MinValue;
        terminalReporter.TestExecutionStarted(startTime, 1, isDiscovery: false, isHelp: false, isRetry: false);
        terminalReporter.AssemblyRunStarted(assembly, targetFramework, architecture, "0", "0");

        terminalReporter.TestInProgress(executionId: "0", testNodeUid: "Test1", displayName: "Test1");
        stopwatchFactory.AddTime(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(31));

        terminalReporter.TestCompleted("0", testNodeUid: "Test1", "Test1", TestOutcome.Passed, TimeSpan.FromSeconds(10),
            informativeMessage: null, errorMessage: null, exception: null, expected: null, actual: null, standardOutput: null, errorOutput: null);

        string output = stringBuilderConsole.Output;
        startHandle.Set();
        stopHandle.WaitOne();

        string escapedOutput = ShowEscape(output)!;

        // With WindowWidth=120, cursor for "(1m 31s)" (8 chars) should be at column 120-8=112.
        // Before the fix, BufferWidth=4096 was capped to MaxColumn=250, giving column 250-8=242.
        Assert.Contains("␛[112G(1m 31s)", escapedOutput,
            "Cursor should be positioned at column 112 (WindowWidth=120 minus duration length), not at 242 (MaxColumn=250 minus duration length)");
        Assert.DoesNotContain("␛[242G", escapedOutput,
            "Cursor must NOT be positioned at column 242 which would happen if BufferWidth (4096, capped to 250) was used instead of WindowWidth");
    }

    internal class TestConsoleWithDifferentBufferAndWindowWidth : IConsole
    {
        public int BufferHeight { get; set; } = 300;

        public int BufferWidth { get; set; } = 4096;

        public int WindowHeight { get; set; } = 30;

        public int WindowWidth { get; set; } = 120;

        public bool IsOutputRedirected => false;

        public event ConsoleCancelEventHandler? CancelKeyPress = (sender, e) => { };

        public void Clear() => throw new NotImplementedException();

        public ConsoleColor GetForegroundColor() => ConsoleColor.White;

        public void SetForegroundColor(ConsoleColor color)
        {
        }

        public void Write(string? value)
        {
        }

        public void Write(StringBuilder value)
        {
        }

        public void WriteAtomically(StringBuilder value)
        {
        }

        public void Write(char value)
        {
        }

        public void WriteLine()
        {
        }

        public void WriteLine(string? value)
        {
        }
    }

    /// <summary>
    /// A StringBuilderConsole variant that captures output and allows custom Buffer/Window dimensions.
    /// </summary>
    internal sealed class StringBuilderConsoleWithCustomWidths : IConsole
    {
        private readonly StringBuilder _output = new();

        public StringBuilderConsoleWithCustomWidths(int bufferWidth, int windowWidth, int windowHeight = int.MaxValue)
        {
            BufferWidth = bufferWidth;
            WindowWidth = windowWidth;
            WindowHeight = windowHeight;
        }

        public int BufferHeight => int.MaxValue;

        public int BufferWidth { get; }

        public int WindowHeight { get; set; }

        public int WindowWidth { get; set; }

        public bool IsOutputRedirected => false;

        public string Output => _output.ToString();

        public int AtomicWriteCount { get; private set; }

        public Action? BeforeAtomicWrite { get; set; }

        public event ConsoleCancelEventHandler? CancelKeyPress = (sender, e) => { };

        public void Clear() => throw new NotImplementedException();

        public ConsoleColor GetForegroundColor() => ConsoleColor.White;

        public void SetForegroundColor(ConsoleColor color)
        {
        }

        public void Write(string? value) => _output.Append(value);

        public void Write(StringBuilder value) => _output.Append(value.ToString());

        public void WriteAtomically(StringBuilder value)
        {
            BeforeAtomicWrite?.Invoke();
            AtomicWriteCount++;
            _output.Append(value);
        }

        public void Write(char value) => _output.Append(value);

        public void WriteLine() => _output.AppendLine();

        public void WriteLine(string? value) => _output.AppendLine(value);
    }

    [TestMethod]
    [DataRow((int)CoverageMetric.Statement, "Statement")]
    [DataRow((int)CoverageMetric.Function, "Function")]
    [DataRow((int)CoverageMetric.Block, "Block")]
    [DataRow((int)CoverageMetric.Instruction, "Instruction")]
    [DataRow((int)CoverageMetric.Region, "Region")]
    [DataRow((int)CoverageMetric.Class, "Class")]
    [DataRow((int)CoverageMetric.Condition, "Condition")]
    [DataRow((int)CoverageMetric.Complexity, "Complexity")]
    public void CoverageSummary_EachMetricRendersOwnLabelAndLiteralRate(int metric, string label)
    {
        StringBuilderConsole console = new();
        using TerminalTestReporter reporter = CreateCoverageReporter(console);
        CoverageScopeSummary summary = new(
            new("labels"), CoverageScope.Overall,
            [new CoverageMetricResult((CoverageMetric)metric, 3, 8, "collector")]);

        reporter.AppendCoverageSummary([summary], []);

        Assert.AreEqual(
            $$"""

              Code Coverage Summary:
                Total - {{label}}: 37.5%

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    [DataRow((int)CoverageScopeLevel.Assembly, "Assembly")]
    [DataRow((int)CoverageScopeLevel.Namespace, "Namespace")]
    public void CoverageThreshold_MaximumAndPopulationLabelsRemainDistinct(int population, string label)
    {
        StringBuilderConsole console = new();
        using TerminalTestReporter reporter = CreateCoverageReporter(console);
        TestCoverageThresholdMessage threshold = CreateThreshold(
            CoverageScope.Overall, CoverageMetric.Line, CoverageAggregation.Maximum, 81, 80, (CoverageScopeLevel)population);

        reporter.AppendCoverageSummary([], [threshold]);

        Assert.AreEqual(
            $$"""

              Coverage Threshold Results:
                Total - Line (Maximum over {{label}}): 81.0% >= 80.0% threshold

            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void PrintOutOfProcessArtifacts_EmptyThenCollectedArtifactsUseIndentedLinks()
    {
        StringBuilderConsole console = new();
        using TerminalTestReporter reporter = CreateCoverageReporter(console);
        reporter.PrintOutOfProcessArtifacts();
        Assert.AreEqual(string.Empty, console.Output);
        reporter.ArtifactAdded(true, null, null, null, null, null, "first.log");
        reporter.ArtifactAdded(false, "assembly.dll", "net8.0", "x64", "execution", "test", "second.log");

        reporter.PrintOutOfProcessArtifacts();

        Assert.AreEqual(
            """
              Out of process file artifacts produced: 2
                - first.log
                - second.log


            """.Replace("\r\n", "\n"),
            console.Output.Replace("\r\n", "\n"));
    }

    [TestMethod]
    public void FlakyTests_MultipleAssembliesGroupOnlyRecoveredTestsUnderOneHeader()
    {
        StringBuilderConsole console = new();
        using TerminalTestReporter reporter = new(console, new TerminalTestReporterOptions
        {
            AnsiMode = AnsiMode.NoAnsi,
            ShowProgress = () => false,
            ShowTestResults = TestResultVisibility.None,
            ShowAssembly = true,
            ShowAssemblyStartAndComplete = false,
        })
        {
            CreateStopwatch = () => new StubStopwatch(),
        };
        reporter.TestExecutionStarted(DateTimeOffset.MinValue, 3, false, false, true);
        foreach (string name in new[] { "Recovered.One", "Recovered.Two" })
        {
            reporter.AssemblyRunStarted(name + ".dll", "net8.0", "x64", name, name + "-first", 1);
            ReportOrchestratorTest(reporter, name + ".dll", name, name + "-first", name + ".Case", TestOutcome.Fail);
            reporter.AssemblyRunStarted(name + ".dll", "net8.0", "x64", name, name + "-second", 2);
            ReportOrchestratorTest(reporter, name + ".dll", name, name + "-second", name + ".Case", TestOutcome.Passed);
            reporter.AssemblyRunCompleted(name, 0, null, null);
        }

        reporter.AssemblyRunStarted("Clean.dll", "net8.0", "x64", "clean", "clean-first", 1);
        ReportOrchestratorTest(reporter, "Clean.dll", "clean", "clean-first", "ordinary", TestOutcome.Passed);
        reporter.AssemblyRunCompleted("clean", 0, null, null);
        int summaryStart = console.Output.Length;
        reporter.TestExecutionCompleted(DateTimeOffset.MinValue, 0);

        string output = NormalizeTerminalOutput(console.Output[summaryStart..]);
        int verdict = output.IndexOf("Test run summary: Passed!\n", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, verdict);
        int countsStart = output.IndexOf('\n', verdict) + 1;
        int countsEnd = output.IndexOf("\n  duration: ", countsStart, StringComparison.Ordinal);
        Assert.IsGreaterThan(countsStart, countsEnd);
        Assert.AreEqual(
            NormalizeTerminalOutput("""
              total: 3
              failed: 0
              succeeded: 3
              skipped: 0
              flaky: 2 (passed after retry)
              retried: 2 test(s), 2 extra run(s)
            """),
            output[countsStart..countsEnd]);

        int section = output.IndexOf("Flaky tests:", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, section);
        Assert.AreEqual(
            """
            Flaky tests:
              Recovered.One.dll (net8.0|x64)
                Recovered.One.Case failed -> passed (2 attempts)
              Recovered.Two.dll (net8.0|x64)
                Recovered.Two.Case failed -> passed (2 attempts)

            """.Replace("\r\n", "\n"),
            output[section..]);
        Assert.AreEqual(0, reporter.TotalTests, "Completion resets per-run state after rendering.");
    }

    [TestMethod]
    [DataRow(ConsoleColor.Black, 30)]
    [DataRow(ConsoleColor.DarkBlue, 34)]
    [DataRow(ConsoleColor.DarkGreen, 32)]
    [DataRow(ConsoleColor.DarkCyan, 36)]
    [DataRow(ConsoleColor.DarkRed, 31)]
    [DataRow(ConsoleColor.DarkMagenta, 35)]
    [DataRow(ConsoleColor.DarkYellow, 33)]
    [DataRow(ConsoleColor.Gray, 37)]
    [DataRow(ConsoleColor.DarkGray, 90)]
    [DataRow(ConsoleColor.Blue, 94)]
    [DataRow(ConsoleColor.Green, 92)]
    [DataRow(ConsoleColor.Cyan, 96)]
    [DataRow(ConsoleColor.Red, 91)]
    [DataRow(ConsoleColor.Magenta, 95)]
    [DataRow(ConsoleColor.Yellow, 93)]
    [DataRow(ConsoleColor.White, 97)]
    [DataRow((ConsoleColor)999, 39)]
    public void WriteMessage_ConsoleColorsMapToExactAnsiSequences(ConsoleColor color, int code)
    {
        StringBuilderConsole console = new();
        using TerminalTestReporter reporter = CreateCoverageReporter(console, AnsiMode.ForceAnsi);

        reporter.WriteMessage("accent", new Microsoft.Testing.Platform.OutputDevice.SystemConsoleColor { ConsoleColor = color });

        Assert.AreEqual("\u001b[" + code.ToString(CultureInfo.InvariantCulture) + "maccent" + Environment.NewLine + "\u001b[m", console.Output);
    }

    [TestMethod]
    public void Reporter_InvalidModesAndUnknownExecutionFailBeforeWriting()
    {
        StringBuilderConsole console = new();
        Assert.ThrowsExactly<UnreachableException>(() => new TerminalTestReporter(console, new TerminalTestReporterOptions
        {
            AnsiMode = (AnsiMode)999,
            ShowProgress = () => false,
        }));
        using TerminalTestReporter reporter = CreateCoverageReporter(console);
        Assert.ThrowsExactly<UnreachableException>(() => reporter.TestInProgress("missing-execution", "uid", "display"));
        Assert.AreEqual(string.Empty, console.Output);
    }
}
