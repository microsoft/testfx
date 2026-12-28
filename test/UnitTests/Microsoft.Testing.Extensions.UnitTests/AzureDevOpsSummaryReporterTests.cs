// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.AzureDevOpsReport;
using Microsoft.Testing.Extensions.AzureDevOpsReport.Resources;
using Microsoft.Testing.Extensions.Reporting;
using Microsoft.Testing.Extensions.UnitTests.Helpers;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions.ArtifactPostProcessing;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.OutputDevice;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.TestHost;

using Moq;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class AzureDevOpsSummaryReporterTests
{
    private readonly string _resultsDirectory = Path.Combine(Path.GetTempPath(), $"azdo-summary-reporter-{Guid.NewGuid():N}");

    private readonly Mock<IConfiguration> _configurationMock = new();
    private readonly Mock<IEnvironment> _environmentMock = new();
    private readonly Mock<IFileSystem> _fileSystemMock = new();
    private readonly Mock<IMessageBus> _messageBusMock = new();
    private readonly Mock<IOutputDevice> _outputDeviceMock = new();
    private readonly Mock<ITestApplicationModuleInfo> _testApplicationModuleInfoMock = new();
    private readonly Mock<ILoggerFactory> _loggerFactoryMock = new();
    private readonly Mock<ITestApplicationProcessExitCode> _testApplicationProcessExitCodeMock = new();
    private readonly Mock<ITestCoverageResult> _testCoverageResultMock = new();
    private readonly List<IOutputDeviceData> _outputData = [];

    public AzureDevOpsSummaryReporterTests()
    {
        _ = _configurationMock.SetupGet(c => c[PlatformConfigurationConstants.PlatformResultDirectory]).Returns(_resultsDirectory);
        _ = _testApplicationModuleInfoMock.Setup(info => info.TryGetAssemblyName()).Returns("MyAssembly");
        _ = _loggerFactoryMock.Setup(loggerFactory => loggerFactory.CreateLogger(It.IsAny<string>())).Returns(Mock.Of<ILogger>());
        _ = _testCoverageResultMock.SetupGet(result => result.Scopes).Returns([]);
        _ = _testCoverageResultMock.SetupGet(result => result.Thresholds).Returns([]);
        _ = _outputDeviceMock
            .Setup(outputDevice => outputDevice.DisplayAsync(It.IsAny<IOutputDeviceDataProducer>(), It.IsAny<IOutputDeviceData>(), It.IsAny<CancellationToken>()))
            .Callback<IOutputDeviceDataProducer, IOutputDeviceData, CancellationToken>((_, data, _) => _outputData.Add(data))
            .Returns(Task.CompletedTask);
    }

    [TestMethod]
    public async Task IsEnabledAsync_ReturnsFalse_WhenSummaryOptionNotSetAsync()
    {
        AzureDevOpsSummaryReporter reporter = CreateReporter(options: []);
        Assert.IsFalse(await reporter.IsEnabledAsync().ConfigureAwait(false));
    }

    [TestMethod]
    public async Task SessionFinishing_DoesNothingAndEmitsWarning_WhenTfBuildNotSetAsync()
    {
        AzureDevOpsSummaryReporter reporter = CreateReporter(EnabledOptions());
        _ = _environmentMock.Setup(e => e.GetEnvironmentVariable("TF_BUILD")).Returns((string?)null);

        await reporter.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.Contains(AzureDevOpsResources.SummaryRequiresTfBuildWarning, GetWarnings());

        await reporter.ConsumeAsync(CreateProducer(), CreatePassed("t1"), CancellationToken.None).ConfigureAwait(false);
        await reporter.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.IsEmpty(GetCommandLines());
    }

    [TestMethod]
    public void BuildMarkdown_RendersTotalsAndTopFailingAndSlowest()
    {
        var records = new List<TestRecord>
        {
            new("Test1", "MyCo.Suite.ClassA.Test1", TerminalKind.Passed, TimeSpan.FromMilliseconds(100)),
            new("Test2", "MyCo.Suite.ClassA.Test2", TerminalKind.Failed, TimeSpan.FromMilliseconds(200)),
            new("Test3", "MyCo.Suite.ClassA.Test3", TerminalKind.Failed, TimeSpan.FromMilliseconds(50)),
            new("Slowpoke", "MyCo.Suite.ClassB.Slowpoke", TerminalKind.Passed, TimeSpan.FromSeconds(12)),
            new("Skipper", "MyCo.Suite.ClassC.Skipper", TerminalKind.Skipped, TimeSpan.Zero),
        };

        string md = AzureDevOpsSummaryReporter.BuildMarkdown(records, "MyAssembly", "net8.0");

        Assert.AreEqual(
            $"""
            ## ❌ MyAssembly (net8.0)

            **5 tests** · ✅ **2 passed** · ❌ **2 failed** · ⏭ **1 skipped** · ⏱ Test time: **12.35s**

            > Test time is the sum of reported test durations, not elapsed time; tests may run concurrently.

            ### Skipped tests by reason

            **Test module:** MyAssembly (net8.0, unknown) · **Platform:** {GetOperatingSystem()}

            - **1 skipped** — Reason not provided

            ### Top failing classes

            | Class | Failures |
            | --- | ---: |
            | MyCo.Suite.ClassA | 2 |

            ### Additional failing tests

            - `MyCo.Suite.ClassA.Test2`
            - `MyCo.Suite.ClassA.Test3`

            > Duration history unavailable for the observed tests; current timings are not a historical baseline.

            ### ⏱ Slowest tests

            - **12.00s** — `Slowpoke` — passed
            - **200ms** — `Test2` — failed
            - **100ms** — `Test1` — passed
            - **50ms** — `Test3` — failed


            """.Replace("\r\n", "\n"),
            md);
    }

    [TestMethod]
    public void BuildMarkdown_FormatsTotalDurationCorrectly_BeyondTwentyFourHours()
    {
        // 25 hours 7 minutes 8 seconds total: TimeSpan custom format `hh` wraps at 24h
        // (would render as 01:07:08), so the implementation must use TotalHours for >= 1h.
        var records = new List<TestRecord>
        {
            new("LongTest", "MyCo.X.LongTest", TerminalKind.Passed, new TimeSpan(25, 7, 8)),
        };

        string md = AzureDevOpsSummaryReporter.BuildMarkdown(records, "MyAssembly", "net8.0");

        Assert.AreEqual(
            """
            ## ✅ MyAssembly (net8.0)

            **1 test** · ✅ **1 passed** · ❌ **0 failed** · ⏭ **0 skipped** · ⏱ Test time: **25:07:08**

            > Test time is the sum of reported test durations, not elapsed time; tests may run concurrently.

            > Duration history unavailable for the observed tests; current timings are not a historical baseline.

            ### ⏱ Slowest tests

            - **25:07:08** — `LongTest` — passed


            """.Replace("\r\n", "\n"),
            md);
    }

    [TestMethod]
    public void BuildMarkdown_FormatsTotalDurationAsMinutesAndSeconds_WhenBelowOneHour()
    {
        var records = new List<TestRecord>
        {
            new("MidTest", "MyCo.X.MidTest", TerminalKind.Passed, new TimeSpan(0, 5, 30)),
        };

        string md = AzureDevOpsSummaryReporter.BuildMarkdown(records, "MyAssembly", "net8.0");

        Assert.AreEqual(
            """
            ## ✅ MyAssembly (net8.0)

            **1 test** · ✅ **1 passed** · ❌ **0 failed** · ⏭ **0 skipped** · ⏱ Test time: **05:30**

            > Test time is the sum of reported test durations, not elapsed time; tests may run concurrently.

            > Duration history unavailable for the observed tests; current timings are not a historical baseline.

            ### ⏱ Slowest tests

            - **05:30** — `MidTest` — passed


            """.Replace("\r\n", "\n"),
            md);
    }

    [TestMethod]
    public void BuildMarkdown_UsesCodeSpansAndFlattensNewlinesInTestNames()
    {
        var records = new List<TestRecord>
        {
            new("Has|Pipe", "MyCo.X.HasPipe", TerminalKind.Failed, TimeSpan.FromMilliseconds(1)),
            new("Has\nNewline", "MyCo.X.HasNewline", TerminalKind.Failed, TimeSpan.FromMilliseconds(1)),
            new("A&B <T>", "MyCo.X.SpecialCharacters", TerminalKind.Passed, TimeSpan.FromMilliseconds(1)),
            new("Has`Tick", "MyCo.X.Backtick", TerminalKind.Passed, TimeSpan.FromMilliseconds(1)),
            new("`Edge`", "MyCo.X.EdgeBackticks", TerminalKind.Passed, TimeSpan.FromMilliseconds(1)),
            new(" spaced ", "MyCo.X.Spaced", TerminalKind.Passed, TimeSpan.FromMilliseconds(1)),
        };

        string md = AzureDevOpsSummaryReporter.BuildMarkdown(records, "MyAssembly", "net8.0");

        Assert.AreEqual(
            """
            ## ❌ MyAssembly (net8.0)

            **6 tests** · ✅ **4 passed** · ❌ **2 failed** · ⏭ **0 skipped** · ⏱ Test time: **6ms**

            > Test time is the sum of reported test durations, not elapsed time; tests may run concurrently.

            ### Top failing classes

            | Class | Failures |
            | --- | ---: |
            | MyCo.X | 2 |

            ### Additional failing tests

            - `MyCo.X.HasNewline`
            - `MyCo.X.HasPipe`

            > Duration history unavailable for the observed tests; current timings are not a historical baseline.

            ### ⏱ Slowest tests

            - **1ms** — ``Has`Tick`` — passed
            - **1ms** — `` `Edge` `` — passed
            - **1ms** — `Has Newline` — failed
            - **1ms** — `Has|Pipe` — failed
            - **1ms** — `  spaced  ` — passed
            - **1ms** — `A&B <T>` — passed


            """.Replace("\r\n", "\n"),
            md);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_HtmlEncodesModuleSummaryLabel()
    {
        var module = new CiRunSummaryModule
        {
            AssemblyName = "<h1>A&B</h1>",
            ModulePath = "A.dll",
            TargetFramework = "net9.0<&>",
            Architecture = "x64&arm64",
            ExecutionId = "execution",
            SessionUid = "session",
            AttemptNumber = 1,
            Coverage = new CiCoverageSummaryData
            {
                Metrics =
                [
                    new CiCoverageMetric
                    {
                        ScopeLevel = CoverageScopeLevel.Overall,
                        Metric = CoverageMetric.Line,
                        ProducerId = "coverlet",
                        CoveredCount = 82,
                        CoverableCount = 100,
                    },
                ],
                Thresholds =
                [
                    new CiCoverageThreshold
                    {
                        ScopeLevel = CoverageScopeLevel.Overall,
                        Metric = CoverageMetric.Line,
                        ProducerId = "coverlet",
                        ActualPercentage = 82,
                        RequiredPercentage = 85,
                        HasCoverableData = true,
                        Passed = false,
                    },
                ],
                ReportingModuleCount = 1,
                TotalModuleCount = 1,
            },
        };
        var aggregate = new CiRunSummaryAggregate(
            [module],
            new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 0,
            passedTests: 0,
            failedTests: 0,
            skippedTests: 0,
            duration: null,
            exitCode: null,
            hasAuthoritativeRunSummary: false,
            isPartial: false);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        Assert.Contains("| ✅ | &lt;h1&gt;A&amp;B&lt;/h1&gt; (net9.0&lt;&amp;&gt;, x64&amp;arm64) |", markdown);
        Assert.DoesNotContain("<details>", markdown);
        Assert.DoesNotContain("<summary>", markdown);
        Assert.Contains("| Overall | Line | 82 | 100 | 82.0% |", markdown);
        Assert.Contains("| &lt;h1&gt;A&amp;B&lt;/h1&gt; (net9.0&lt;&amp;&gt;) — Overall | Line | 82.0% | 85.0% | ❌ Failed |", markdown);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_SameRenderedIdentityDifferentPaths_DisambiguatesSections()
    {
        var first = new CiRunSummaryModule
        {
            AssemblyName = "Tests",
            ModulePath = "first/Tests.dll",
            TargetFramework = "net9.0",
            Architecture = "x64",
            ExecutionId = "execution",
            SessionUid = "session-1",
            AttemptNumber = 1,
            Dependencies =
            [
                new CiRunSummaryDependency
                {
                    DependentFullyQualifiedName = "Tests.Dependent",
                    Prerequisite = "Tests.First",
                },
            ],
            SlowestTests =
            [
                new CiRunSummaryTest
                {
                    DisplayName = "Slow1",
                    FullyQualifiedName = "Tests.Slow1",
                    DurationTicks = TimeSpan.FromSeconds(2).Ticks,
                },
            ],
        };
        var second = new CiRunSummaryModule
        {
            AssemblyName = "Tests",
            ModulePath = "second/Tests.dll",
            TargetFramework = "net9.0",
            Architecture = "x64",
            ExecutionId = "execution",
            SessionUid = "session-2",
            AttemptNumber = 2,
            Dependencies =
            [
                new CiRunSummaryDependency
                {
                    DependentFullyQualifiedName = "Tests.Dependent",
                    Prerequisite = "Tests.Second",
                },
            ],
            SlowestTests =
            [
                new CiRunSummaryTest
                {
                    DisplayName = "Slow2",
                    FullyQualifiedName = "Tests.Slow2",
                    DurationTicks = TimeSpan.FromSeconds(1).Ticks,
                },
            ],
        };
        var aggregate = new CiRunSummaryAggregate(
            [first, second],
            new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 0,
            passedTests: 0,
            failedTests: 0,
            skippedTests: 0,
            duration: null,
            exitCode: null,
            hasAuthoritativeRunSummary: false,
            isPartial: false);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        Assert.Contains("attempt 1, session session-1", markdown);
        Assert.Contains("attempt 2, session session-2", markdown);
        Assert.Contains("Tests (net9.0, x64, attempt 1, session session-1): Tests.Dependent", markdown);
        Assert.Contains("Tests (net9.0, x64, attempt 2, session session-2): Tests.Dependent", markdown);
        Assert.Contains("- **2.00s** — `Slow1` — outcome unavailable — Tests (net9.0, x64) — attempt 1, session session-1", markdown);
        Assert.Contains("- **1.00s** — `Slow2` — outcome unavailable — Tests (net9.0, x64) — attempt 2, session session-2", markdown);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_ListsFailedModulesBeforeSuccessfulModules()
    {
        var passedModule = new CiRunSummaryModule
        {
            AssemblyName = "A.Passed",
            TargetFramework = "net9.0",
            Architecture = "x64",
            ExitCode = 0,
            TotalTests = 1,
            PassedTests = 1,
        };
        var failedModule = new CiRunSummaryModule
        {
            AssemblyName = "Z.Failed",
            TargetFramework = "net9.0",
            Architecture = "x64",
            ExitCode = 2,
            TotalTests = 1,
            FailedTests = 1,
        };
        var aggregate = new CiRunSummaryAggregate(
            [passedModule, failedModule],
            new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 2,
            passedTests: 1,
            failedTests: 1,
            skippedTests: 0,
            duration: TimeSpan.FromSeconds(1),
            exitCode: 2,
            hasAuthoritativeRunSummary: true,
            isPartial: false);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        int failedModuleIndex = markdown.IndexOf("Z.Failed", StringComparison.Ordinal);
        int passedModuleIndex = markdown.IndexOf("A.Passed", StringComparison.Ordinal);
        Assert.AreNotEqual(-1, failedModuleIndex);
        Assert.AreNotEqual(-1, passedModuleIndex);
        Assert.IsLessThan(passedModuleIndex, failedModuleIndex);
        Assert.DoesNotContain("| Exit code |", markdown);
        Assert.Contains("exit code **2**", markdown);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, true)]
    public void BuildAggregateMarkdown_UsesWarningStatus_WhenSuccessIsNotAuthoritative(
        bool isPartial,
        bool hasAuthoritativeRunSummary)
    {
        var aggregate = new CiRunSummaryAggregate(
            [
                new CiRunSummaryModule
                {
                    AssemblyName = "Tests",
                    TargetFramework = "net9.0",
                    Architecture = "x64",
                    ExitCode = 0,
                    TotalTests = 1,
                    PassedTests = 1,
                },
            ],
            new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 1,
            passedTests: 1,
            failedTests: 0,
            skippedTests: 0,
            duration: null,
            exitCode: null,
            hasAuthoritativeRunSummary,
            isPartial);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        Assert.StartsWith("## ⚠️ Overall test results", markdown);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_UsesFailureStatus_WhenFailedTestsHaveSuccessfulExitCode()
    {
        var aggregate = new CiRunSummaryAggregate(
            [
                new CiRunSummaryModule
                {
                    AssemblyName = "Tests",
                    TargetFramework = "net9.0",
                    Architecture = "x64",
                    ExitCode = 0,
                    TotalTests = 1,
                    FailedTests = 1,
                },
            ],
            new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 1,
            passedTests: 0,
            failedTests: 1,
            skippedTests: 0,
            duration: TimeSpan.FromSeconds(1),
            exitCode: 0,
            hasAuthoritativeRunSummary: true,
            isPartial: false);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        Assert.StartsWith("## ❌ Overall test results", markdown);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_ExplainsModuleAndRunExitCodes()
    {
        const int zeroTestsExitCode = 8;
        const string zeroTestsReason = "No tests were found to run. This often means a test filter matched nothing.";
        var module = new CiRunSummaryModule
        {
            AssemblyName = "Empty",
            TargetFramework = "net9.0",
            Architecture = "x64",
            ExitCode = zeroTestsExitCode,
        };
        var aggregate = new CiRunSummaryAggregate(
            [module],
            new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 0,
            passedTests: 0,
            failedTests: 0,
            skippedTests: 0,
            duration: null,
            exitCode: zeroTestsExitCode,
            hasAuthoritativeRunSummary: true,
            isPartial: false);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        Assert.Contains($"exit code **8** (ZeroTests — {zeroTestsReason})", markdown);
        Assert.Contains($"> Module exit code: `8` (ZeroTests — {zeroTestsReason})", markdown);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_RendersFailureFlakinessDurationAndDependencyInsights()
    {
        var module = new CiRunSummaryModule
        {
            AssemblyName = "Tests",
            ModulePath = "Tests.dll",
            TargetFramework = "net9.0",
            Architecture = "x64",
            ExecutionId = "execution",
            SessionUid = "session",
            AttemptNumber = 1,
            TotalTests = 3,
            PassedTests = 2,
            FailedTests = 1,
            TestDurationTicks = TimeSpan.FromSeconds(3).Ticks,
            Failures =
            [
                new CiRunSummaryTest
                {
                    DisplayName = "Fails",
                    FullyQualifiedName = "Tests.Suite.Fails",
                    DurationTicks = TimeSpan.FromSeconds(1).Ticks,
                    ErrorMessage = "Expected <safe>, got |unsafe|",
                    ErrorType = "System.InvalidOperationException",
                    StackTrace = "at Tests.Suite.Fails()",
                },
            ],
            FlakyTests =
            [
                new CiRunSummaryTest
                {
                    DisplayName = "Recovered",
                    FullyQualifiedName = "Tests.Suite.Recovered",
                },
            ],
            HistoryTests =
            [
                new CiRunSummaryHistoryTest
                {
                    TestId = "history",
                    DisplayName = "Unstable",
                    FullyQualifiedName = "Tests.Suite.Unstable",
                    Outcome = "passed",
                    DurationTicks = TimeSpan.FromSeconds(1).Ticks,
                    HistoricalPassCount = 7,
                    HistoricalFailCount = 3,
                    HistoryWindowInDays = 14,
                    DurationSampleCount = 10,
                    P95DurationMilliseconds = 500,
                    P99DurationMilliseconds = 750,
                },
            ],
            Dependencies =
            [
                new CiRunSummaryDependency
                {
                    DependentFullyQualifiedName = "Tests.Suite.Dependent",
                    Prerequisite = "Tests.Suite.Setup",
                    ProceedOnFailure = true,
                },
            ],
        };
        var aggregate = new CiRunSummaryAggregate(
            [module],
            new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 3,
            passedTests: 2,
            failedTests: 1,
            skippedTests: 0,
            duration: TimeSpan.FromSeconds(3),
            exitCode: 2,
            hasAuthoritativeRunSummary: true,
            isPartial: false);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        Assert.Contains("⚠ **1 flaky**", markdown);
        Assert.Contains("### Flakiness history", markdown);
        Assert.Contains("| Tests.Suite.Unstable | passed | 10 | 7 | 3 | 30.0% (14d) |", markdown);
        Assert.Contains("### Duration history", markdown);
        Assert.Contains("| Tests.Suite.Unstable | 1.00s | 500ms | 750ms | 10 | 2.00× |", markdown);
        Assert.Contains("### Test dependencies", markdown);
        Assert.Contains("| Tests.Suite.Dependent | Tests.Suite.Setup | Continue |", markdown);
        Assert.Contains("#### Failure details", markdown);
        Assert.Contains("System.InvalidOperationException", markdown);
        Assert.Contains("Expected &lt;safe&gt;, got \\|unsafe\\|", markdown);
        Assert.DoesNotContain("at Tests.Suite.Fails()", markdown);
        Assert.DoesNotContain("Stack trace", markdown);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_CapsExpandedFailureDetailsAcrossModules()
    {
        static CiRunSummaryModule CreateModule(string assemblyName, string prefix)
            => new()
            {
                AssemblyName = assemblyName,
                ModulePath = assemblyName + ".dll",
                TargetFramework = "net9.0",
                Architecture = "x64",
                ExecutionId = "execution",
                SessionUid = assemblyName,
                AttemptNumber = 1,
                TotalTests = 15,
                FailedTests = 15,
                Failures =
                [
                    .. Enumerable.Range(0, 15).Select(index => new CiRunSummaryTest
                    {
                        DisplayName = $"{prefix}{index}",
                        FullyQualifiedName = $"{prefix}.Test{index}",
                        ErrorMessage = $"message-{prefix}-{index}",
                        StackTrace = $"sensitive-stack-{prefix}-{index}",
                    }),
                ],
            };

        CiRunSummaryModule first = CreateModule("First", "A");
        CiRunSummaryModule second = CreateModule("Second", "B");
        var aggregate = new CiRunSummaryAggregate(
            [first, second],
            new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 30,
            passedTests: 0,
            failedTests: 30,
            skippedTests: 0,
            duration: TimeSpan.Zero,
            exitCode: 2,
            hasAuthoritativeRunSummary: true,
            isPartial: false);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        Assert.Contains("message-A-14", markdown);
        Assert.Contains("message-B-4", markdown);
        Assert.DoesNotContain("message-B-5", markdown);
        Assert.Contains("`B.Test5`", markdown);
        Assert.DoesNotContain("sensitive-stack", markdown);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_NameOnlyLegacyFailuresDoNotConsumeDetailBudget()
    {
        var legacyModule = new CiRunSummaryModule
        {
            AssemblyName = "Legacy",
            ModulePath = "Legacy.dll",
            TargetFramework = "net9.0",
            Architecture = "x64",
            ExecutionId = "execution",
            SessionUid = "legacy",
            AttemptNumber = 1,
            TotalTests = 20,
            FailedTests = 20,
            Failures =
            [
                .. Enumerable.Range(0, 20).Select(index => new CiRunSummaryTest
                {
                    DisplayName = $"Legacy{index}",
                    FullyQualifiedName = $"Legacy.Test{index}",
                }),
            ],
        };
        var currentModule = new CiRunSummaryModule
        {
            AssemblyName = "Current",
            ModulePath = "Current.dll",
            TargetFramework = "net9.0",
            Architecture = "x64",
            ExecutionId = "execution",
            SessionUid = "current",
            AttemptNumber = 1,
            TotalTests = 1,
            FailedTests = 1,
            Failures =
            [
                new CiRunSummaryTest
                {
                    DisplayName = "Current",
                    FullyQualifiedName = "Current.Test",
                    ErrorMessage = "current diagnostic",
                },
            ],
        };
        var aggregate = new CiRunSummaryAggregate(
            [legacyModule, currentModule],
            new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 21,
            passedTests: 0,
            failedTests: 21,
            skippedTests: 0,
            duration: TimeSpan.Zero,
            exitCode: 2,
            hasAuthoritativeRunSummary: true,
            isPartial: false);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        Assert.Contains("current diagnostic", markdown);
        Assert.Contains("`Legacy.Test0`", markdown);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_SafelyFormatsOutOfRangeHistoryDurations()
    {
        double hugeButFinite = TimeSpan.MaxValue.TotalMilliseconds * 2;
        var module = new CiRunSummaryModule
        {
            AssemblyName = "Tests",
            ModulePath = "Tests.dll",
            TargetFramework = "net9.0",
            Architecture = "x64",
            ExecutionId = "execution",
            SessionUid = "session",
            AttemptNumber = 1,
            HistoryTests =
            [
                new CiRunSummaryHistoryTest
                {
                    TestId = "huge",
                    DisplayName = "Huge",
                    FullyQualifiedName = "Tests.Huge",
                    Outcome = "passed",
                    DurationSampleCount = 10,
                    P95DurationMilliseconds = hugeButFinite,
                    P99DurationMilliseconds = hugeButFinite,
                },
            ],
        };
        var aggregate = new CiRunSummaryAggregate(
            [module],
            new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 0,
            passedTests: 0,
            failedTests: 0,
            skippedTests: 0,
            duration: TimeSpan.Zero,
            exitCode: 0,
            hasAuthoritativeRunSummary: true,
            isPartial: false);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        Assert.Contains(hugeButFinite.ToString("G3", CultureInfo.InvariantCulture) + "ms", markdown);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_HistoricalResultTotalDoesNotOverflow()
    {
        var module = new CiRunSummaryModule
        {
            AssemblyName = "Tests",
            ModulePath = "Tests.dll",
            TargetFramework = "net9.0",
            Architecture = "x64",
            ExecutionId = "execution",
            SessionUid = "session",
            AttemptNumber = 1,
            HistoryTests =
            [
                new CiRunSummaryHistoryTest
                {
                    TestId = "history",
                    DisplayName = "History",
                    FullyQualifiedName = "Tests.History",
                    Outcome = "passed",
                    HistoricalPassCount = int.MaxValue,
                    HistoricalFailCount = int.MaxValue,
                },
            ],
        };
        var aggregate = new CiRunSummaryAggregate(
            [module],
            new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 0,
            passedTests: 0,
            failedTests: 0,
            skippedTests: 0,
            duration: TimeSpan.Zero,
            exitCode: 0,
            hasAuthoritativeRunSummary: true,
            isPartial: false);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        Assert.Contains("4294967294", markdown);
        Assert.Contains("50.0%", markdown);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_ReplacesBackticksInsideInlineCode()
    {
        var module = new CiRunSummaryModule
        {
            AssemblyName = "Tests",
            ModulePath = "Tests.dll",
            TargetFramework = "net9.0",
            Architecture = "x64",
            ExecutionId = "execution",
            SessionUid = "session",
            AttemptNumber = 1,
            TotalTests = 2,
            FailedTests = 2,
            Failures =
            [
                new CiRunSummaryTest
                {
                    DisplayName = "Detailed",
                    FullyQualifiedName = "Tests.Detailed",
                    ErrorType = "Tests.GenericException`1",
                },
                new CiRunSummaryTest
                {
                    DisplayName = "NameOnly",
                    FullyQualifiedName = "Tests.Generic`1.Method",
                },
            ],
        };
        var aggregate = new CiRunSummaryAggregate(
            [module],
            new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 2,
            passedTests: 0,
            failedTests: 2,
            skippedTests: 0,
            duration: TimeSpan.Zero,
            exitCode: 2,
            hasAuthoritativeRunSummary: true,
            isPartial: false);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        Assert.Contains("``Tests.GenericException`1``", markdown);
        Assert.Contains("``Tests.Generic`1.Method``", markdown);
    }

    [TestMethod]
    public async Task SessionFinishing_WritesSummaryFileAndEmitsUploadSummaryCommandAsync()
    {
        AzureDevOpsSummaryReporter reporter = CreateReporter(EnabledOptions());
        _ = _environmentMock.Setup(e => e.GetEnvironmentVariable("TF_BUILD")).Returns("true");

        // Capture the StreamWriter output.
        using var memoryStream = new MemoryStream();
        IFileStream fakeStream = new FakeFileStream(memoryStream);
        _ = _fileSystemMock.Setup(fs => fs.ExistDirectory(It.IsAny<string>())).Returns(true);
        _ = _fileSystemMock.Setup(fs => fs.NewFileStream(It.IsAny<string>(), FileMode.Create, FileAccess.Write, FileShare.Read)).Returns(fakeStream);

        await reporter.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await reporter.ConsumeAsync(CreateProducer(), CreatePassed("t1"), CancellationToken.None).ConfigureAwait(false);
        await reporter.ConsumeAsync(CreateProducer(), CreateFailed("t2"), CancellationToken.None).ConfigureAwait(false);
        await reporter.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        string written = System.Text.Encoding.UTF8.GetString(memoryStream.ToArray());
        Assert.Contains("MyAssembly", written);

        string[] lines = GetCommandLines();
        Assert.HasCount(1, lines);
        Assert.StartsWith("##vso[task.addattachment type=Distributedtask.Core.Summary;name=Test results - MyAssembly (", lines[0]);
        Assert.Contains("attempt 1, session session", lines[0]);
        Assert.Contains("azdo-summary-", lines[0]);
        // The assembly name must be part of the default file name so concurrent test assemblies
        // sharing the same TFM and TestResults directory don't race to write the same file.
        Assert.Contains("MyAssembly", lines[0]);
        Assert.EndsWith(".md", lines[0]);
    }

    [TestMethod]
    public async Task SessionFinishing_RendersHistoryDependenciesAndFailureDetailsAsync()
    {
        const string CanonicalTestName = "Native.Namespace.NativeType.NativeMethod";
        AzureDevOpsSummaryReporter reporter = CreateReporter(EnabledOptions(), new StubHistoryService(CanonicalTestName));
        _ = _environmentMock.Setup(e => e.GetEnvironmentVariable("TF_BUILD")).Returns("true");

        using var memoryStream = new MemoryStream();
        IFileStream fakeStream = new FakeFileStream(memoryStream);
        _ = _fileSystemMock.Setup(fs => fs.ExistDirectory(It.IsAny<string>())).Returns(true);
        _ = _fileSystemMock.Setup(fs => fs.NewFileStream(It.IsAny<string>(), FileMode.Create, FileAccess.Write, FileShare.Read)).Returns(fakeStream);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        var properties = new PropertyBag(
            new FailedTestNodeStateProperty(new InvalidOperationException("boom"), "Expected <safe>, got |unsafe|"),
            new TimingProperty(new TimingInfo(now, now.AddSeconds(1), TimeSpan.FromSeconds(1))),
            new TestMethodIdentifierProperty("tests.dll", "Native.Namespace", "NativeType", "NativeMethod", 0, [], "System.Void"),
            new SerializableKeyValuePairStringProperty("vstest.TestCase.FullyQualifiedName", "VSTest.Fallback"),
            new SerializableKeyValuePairStringProperty("mstest.TestCase.Dependency", "SMyCo.Suite.Setup\nInitialize"));
        var update = new TestNodeUpdateMessage(
            new SessionUid("session"),
            new TestNode
            {
                Uid = "dependent",
                DisplayName = "Dependent",
                Properties = properties,
            });

        await reporter.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await reporter.ConsumeAsync(CreateProducer(), update, CancellationToken.None).ConfigureAwait(false);
        await reporter.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        string written = System.Text.Encoding.UTF8.GetString(memoryStream.ToArray());
        Assert.Contains("Flakiness history", written);
        Assert.Contains("20.0% (14d)", written);
        Assert.Contains("Duration history", written);
        Assert.Contains("2.00×", written);
        Assert.Contains("Test dependencies", written);
        Assert.Contains($"| {CanonicalTestName} | MyCo.Suite.Setup.Initialize | Skip |", written);
        Assert.Contains("Failure details", written);
        Assert.Contains("Expected &lt;safe&gt;, got \\|unsafe\\|", written);
        Assert.Contains("System.InvalidOperationException", written);
    }

    [TestMethod]
    public async Task ConsumeAsync_DuplicateTimingDropsUpdateBeforeQueryingHistoryAsync()
    {
        var historyService = new Mock<IAzureDevOpsHistoryService>();
        AzureDevOpsSummaryReporter reporter = CreateReporter(EnabledOptions(), historyService.Object);
        _environmentMock.Setup(e => e.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        using var stream = new MemoryStream();
        _fileSystemMock.Setup(fs => fs.ExistDirectory(It.IsAny<string>())).Returns(true);
        _fileSystemMock.Setup(fs => fs.NewFileStream(It.IsAny<string>(), FileMode.Create, FileAccess.Write, FileShare.Read))
            .Returns(new FakeFileStream(stream));
        DateTimeOffset now = DateTimeOffset.UtcNow;
        TestNodeUpdateMessage update = CreatePassed("duplicate");
        update.TestNode.Properties.Add(new TimingProperty(new TimingInfo(now, now.AddSeconds(1), TimeSpan.FromSeconds(1))));
        update.TestNode.Properties.Add(new TimingProperty(new TimingInfo(now, now.AddSeconds(2), TimeSpan.FromSeconds(2))));

        await reporter.OnTestSessionStartingAsync(new TestSessionContext());
        await reporter.ConsumeAsync(CreateProducer(), update, CancellationToken.None);
        await reporter.ConsumeAsync(CreateProducer(), CreatePassed("valid"), CancellationToken.None);
        await reporter.OnTestSessionFinishingAsync(new TestSessionContext());

        string markdown = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        Assert.Contains("**1 test** · ✅ **1 passed** · ❌ **0 failed** · ⏭ **0 skipped** · ⏱ Test time: **0ms**", markdown);
        historyService.Verify(h => h.TryGetStats("valid", out It.Ref<FlakyStats>.IsAny), Times.Once);
        historyService.Verify(h => h.TryGetDurationStats("valid", out It.Ref<DurationHistoryStats>.IsAny), Times.Once);
        historyService.VerifyNoOtherCalls();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ConsumeAsync_PreservesMalformedAndDuplicateDependencyHandlingAsync(bool includeValidDependencies)
    {
        AzureDevOpsSummaryReporter reporter = CreateReporter(EnabledOptions());
        _environmentMock.Setup(e => e.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        using var stream = new MemoryStream();
        _fileSystemMock.Setup(fs => fs.ExistDirectory(It.IsAny<string>())).Returns(true);
        _fileSystemMock.Setup(fs => fs.NewFileStream(It.IsAny<string>(), FileMode.Create, FileAccess.Write, FileShare.Read))
            .Returns(new FakeFileStream(stream));
        TestNodeUpdateMessage update = CreatePassed("dependent");
        update.TestNode.Properties.Add(new SerializableKeyValuePairStringProperty("vstest.TestCase.FullyQualifiedName", "Tests.Dependent"));
        foreach (string encoded in new[] { string.Empty, "S", "P ", new string('x', 1025) })
        {
            update.TestNode.Properties.Add(new SerializableKeyValuePairStringProperty("mstest.TestCase.Dependency", encoded));
        }

        if (includeValidDependencies)
        {
            foreach (string encoded in new[] { "SSetup\nInitialize", "PSetup\nInitialize", "SSetup\nInitialize", "Legacy", "SSetup\n", "P \n " })
            {
                update.TestNode.Properties.Add(new SerializableKeyValuePairStringProperty("mstest.TestCase.Dependency", encoded));
            }
        }

        await reporter.OnTestSessionStartingAsync(new TestSessionContext());
        await reporter.ConsumeAsync(CreateProducer(), update, CancellationToken.None);
        await reporter.OnTestSessionFinishingAsync(new TestSessionContext());

        string markdown = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        Assert.Contains("**1 test** · ✅ **1 passed** · ❌ **0 failed** · ⏭ **0 skipped**", markdown);
        if (includeValidDependencies)
        {
            Assert.AreEqual(
                """
                ### Test dependencies

                | Test | Prerequisite | If prerequisite fails |
                | --- | --- | --- |
                | Tests.Dependent |  .  | Continue |
                | Tests.Dependent | Legacy | Skip |
                | Tests.Dependent | Setup.* | Skip |
                | Tests.Dependent | Setup.Initialize | Skip |
                | Tests.Dependent | Setup.Initialize | Continue |


                """.Replace("\r\n", "\n"),
                GetSection(markdown, "### Test dependencies"));
        }
        else
        {
            Assert.DoesNotContain("### Test dependencies", markdown);
        }
    }

    [TestMethod]
    public async Task SessionFinishing_ReportsRecoveredRetryAsFlakyAsync()
    {
        AzureDevOpsSummaryReporter reporter = CreateReporter(EnabledOptions());
        _ = _environmentMock.Setup(e => e.GetEnvironmentVariable("TF_BUILD")).Returns("true");

        using var memoryStream = new MemoryStream();
        IFileStream fakeStream = new FakeFileStream(memoryStream);
        _ = _fileSystemMock.Setup(fs => fs.ExistDirectory(It.IsAny<string>())).Returns(true);
        _ = _fileSystemMock.Setup(fs => fs.NewFileStream(It.IsAny<string>(), FileMode.Create, FileAccess.Write, FileShare.Read)).Returns(fakeStream);

        await reporter.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateRetryUpdate(new FailedTestNodeStateProperty(new InvalidOperationException("Timed out\r\nwaiting for <host>")), attemptNumber: 1, isSuperseded: true),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateRetryUpdate(new FailedTestNodeStateProperty("second attempt failure"), attemptNumber: 2, isSuperseded: true),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateRetryUpdate(PassedTestNodeStateProperty.CachedInstance, attemptNumber: 3, isSuperseded: false),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        string written = System.Text.Encoding.UTF8.GetString(memoryStream.ToArray());
        Assert.Contains("⚠ **1 flaky**", written);
        Assert.AreEqual(
            """
            ### Flaky tests

            - `MyCo.Suite.Retry` — first failure: `System.InvalidOperationException`: Timed out waiting for &lt;host&gt;

            > Duration history unavailable for the observed tests; current timings are not a historical baseline.


            """.Replace("\r\n", "\n"),
            GetSection(written, "### Flaky tests"));
        Assert.DoesNotContain("second attempt failure", written);
    }

    [TestMethod]
    public async Task SessionFinishing_TruncatesRecoveredFailureWithoutSplittingSurrogatePairAsync()
    {
        AzureDevOpsSummaryReporter reporter = CreateReporter(EnabledOptions());
        _ = _environmentMock.Setup(e => e.GetEnvironmentVariable("TF_BUILD")).Returns("true");

        using var memoryStream = new MemoryStream();
        IFileStream fakeStream = new FakeFileStream(memoryStream);
        _ = _fileSystemMock.Setup(fs => fs.ExistDirectory(It.IsAny<string>())).Returns(true);
        _ = _fileSystemMock.Setup(fs => fs.NewFileStream(It.IsAny<string>(), FileMode.Create, FileAccess.Write, FileShare.Read)).Returns(fakeStream);

        // The surrogate pair straddles the truncation point, so cutting it in half would emit an invalid character.
        string prefix = new('a', 198);
        await reporter.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateRetryUpdate(new FailedTestNodeStateProperty(prefix + "\U0001F600 trailing text"), attemptNumber: 1, isSuperseded: true),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateRetryUpdate(PassedTestNodeStateProperty.CachedInstance, attemptNumber: 2, isSuperseded: false),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        string written = System.Text.Encoding.UTF8.GetString(memoryStream.ToArray());
        Assert.Contains($"- `MyCo.Suite.Retry` — first failure: {prefix}…\n", written);
    }

    [TestMethod]
    public async Task SessionFinishing_DoesNotReplaceDiagnosticlessFirstRecoveredFailureAsync()
    {
        AzureDevOpsSummaryReporter reporter = CreateReporter(EnabledOptions());
        _ = _environmentMock.Setup(e => e.GetEnvironmentVariable("TF_BUILD")).Returns("true");

        using var memoryStream = new MemoryStream();
        IFileStream fakeStream = new FakeFileStream(memoryStream);
        _ = _fileSystemMock.Setup(fs => fs.ExistDirectory(It.IsAny<string>())).Returns(true);
        _ = _fileSystemMock.Setup(fs => fs.NewFileStream(It.IsAny<string>(), FileMode.Create, FileAccess.Write, FileShare.Read)).Returns(fakeStream);

        await reporter.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateRetryUpdate(new FailedTestNodeStateProperty(), attemptNumber: 1, isSuperseded: true),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateRetryUpdate(new FailedTestNodeStateProperty("second attempt failure"), attemptNumber: 2, isSuperseded: true),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateRetryUpdate(PassedTestNodeStateProperty.CachedInstance, attemptNumber: 3, isSuperseded: false),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        string written = System.Text.Encoding.UTF8.GetString(memoryStream.ToArray());
        Assert.AreEqual(
            """
            ### Flaky tests

            - `MyCo.Suite.Retry`

            > Duration history unavailable for the observed tests; current timings are not a historical baseline.


            """.Replace("\r\n", "\n"),
            GetSection(written, "### Flaky tests"));
        Assert.DoesNotContain("second attempt failure", written);
    }

    [TestMethod]
    public async Task SessionFinishing_EscapesMarkdownInRecoveredFailureMessageAsync()
    {
        AzureDevOpsSummaryReporter reporter = CreateReporter(EnabledOptions());
        _ = _environmentMock.Setup(e => e.GetEnvironmentVariable("TF_BUILD")).Returns("true");

        using var memoryStream = new MemoryStream();
        IFileStream fakeStream = new FakeFileStream(memoryStream);
        _ = _fileSystemMock.Setup(fs => fs.ExistDirectory(It.IsAny<string>())).Returns(true);
        _ = _fileSystemMock.Setup(fs => fs.NewFileStream(It.IsAny<string>(), FileMode.Create, FileAccess.Write, FileShare.Read)).Returns(fakeStream);

        await reporter.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateRetryUpdate(new FailedTestNodeStateProperty(@"Expected *literal* __bold__ [link](x) ~~gone~~ C:\temp\*.txt | `code`"), attemptNumber: 1, isSuperseded: true),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateRetryUpdate(PassedTestNodeStateProperty.CachedInstance, attemptNumber: 2, isSuperseded: false),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        string written = System.Text.Encoding.UTF8.GetString(memoryStream.ToArray());
        Assert.AreEqual(
            """
            ### Flaky tests

            - `MyCo.Suite.Retry` — first failure: Expected \*literal\* \_\_bold\_\_ \[link\](x) \~\~gone\~\~ C:\\temp\\\*.txt \| \`code\`

            > Duration history unavailable for the observed tests; current timings are not a historical baseline.


            """.Replace("\r\n", "\n"),
            GetSection(written, "### Flaky tests"));
    }

    [TestMethod]
    public async Task SessionFinishing_PreservesFoldedRowsAndDoesNotReportMixedOutcomesAsFlakyAsync()
    {
        AzureDevOpsSummaryReporter reporter = CreateReporter(EnabledOptions());
        _ = _environmentMock.Setup(e => e.GetEnvironmentVariable("TF_BUILD")).Returns("true");

        using var memoryStream = new MemoryStream();
        IFileStream fakeStream = new FakeFileStream(memoryStream);
        _ = _fileSystemMock.Setup(fs => fs.ExistDirectory(It.IsAny<string>())).Returns(true);
        _ = _fileSystemMock.Setup(fs => fs.NewFileStream(It.IsAny<string>(), FileMode.Create, FileAccess.Write, FileShare.Read)).Returns(fakeStream);

        await reporter.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateUpdate("shared", "Row A", new FailedTestNodeStateProperty("retry"), new RetryAttemptProperty(1, isSuperseded: true)),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateUpdate("shared", "Row A", PassedTestNodeStateProperty.CachedInstance, new RetryAttemptProperty(2, isSuperseded: false)),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateUpdate("shared", "Row B", SkippedTestNodeStateProperty.CachedInstance, retryAttempt: null),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        string written = System.Text.Encoding.UTF8.GetString(memoryStream.ToArray());
        Assert.Contains("**2 tests** · ✅ **1 passed** · ❌ **0 failed** · ⏭ **1 skipped**", written);
        Assert.DoesNotContain("Flaky tests", written);
    }

    [TestMethod]
    public async Task SessionFinishing_UsesExceptionMessageWhenExplanationIsBlankAsync()
    {
        AzureDevOpsSummaryReporter reporter = CreateReporter(EnabledOptions());
        _ = _environmentMock.Setup(e => e.GetEnvironmentVariable("TF_BUILD")).Returns("true");

        using var memoryStream = new MemoryStream();
        IFileStream fakeStream = new FakeFileStream(memoryStream);
        _ = _fileSystemMock.Setup(fs => fs.ExistDirectory(It.IsAny<string>())).Returns(true);
        _ = _fileSystemMock.Setup(fs => fs.NewFileStream(It.IsAny<string>(), FileMode.Create, FileAccess.Write, FileShare.Read)).Returns(fakeStream);

        await reporter.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await reporter.ConsumeAsync(
            CreateProducer(),
            CreateUpdate(
                "failed",
                "Failed",
                new FailedTestNodeStateProperty(new InvalidOperationException("exception fallback"), "   "),
                retryAttempt: null),
            CancellationToken.None).ConfigureAwait(false);
        await reporter.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        string written = System.Text.Encoding.UTF8.GetString(memoryStream.ToArray());
        Assert.Contains("exception fallback", written);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_RendersOneGlobalTopTenWithOutcomesAndElapsedTime()
    {
        TestRecord[] alphaRecords = [
            .. Enumerable.Range(1, 6).Select(index =>
            new TestRecord($"Alpha{index}", $"Alpha.Test{index}", TerminalKind.Passed, TimeSpan.FromSeconds(index))),
        ];
        TestRecord[] betaRecords =
        [
            new("BetaTie", "Beta.Suite.Tie", TerminalKind.Passed, TimeSpan.FromSeconds(6)),
            new("Fifth", "Beta.Suite.Fifth", TerminalKind.Passed, TimeSpan.FromSeconds(10)),
            new("Fourth", "Beta.Suite.Fourth", TerminalKind.Passed, TimeSpan.FromSeconds(11)),
            new("Third", "Beta.Suite.Third", TerminalKind.Passed, TimeSpan.FromSeconds(12)),
            new("TimedSkip", "Beta.Suite.TimedSkip", TerminalKind.Skipped, TimeSpan.FromSeconds(13),
                isFlaky: false, failure: null, skipReason: "Tracked issue"),
            new("Second", "Beta.Suite.Second", TerminalKind.Passed, TimeSpan.FromSeconds(14)),
            new("Longest", "Beta.Suite.Longest", TerminalKind.Failed, TimeSpan.FromSeconds(15)),
        ];
        CiRunSummaryModule alpha = CiRunSummaryAggregation.CreateModule(
            alphaRecords, "Alpha", "Alpha.dll", "net9.0", "arm64", "execution", "alpha", 1, 0);
        CiRunSummaryModule beta = CiRunSummaryAggregation.CreateModule(
            betaRecords, "Beta", "Beta.dll", "net8.0", "x64", "execution", "beta", 1, 2);
        beta.OperatingSystem = "Linux";
        var aggregate = new CiRunSummaryAggregate(
            [alpha, beta],
            new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 13, passedTests: 11, failedTests: 1, skippedTests: 1,
            duration: TimeSpan.FromSeconds(20), exitCode: 2,
            hasAuthoritativeRunSummary: true, isPartial: false);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        Assert.AreEqual(
            """
            ## ❌ Overall test results

            **13 tests** · ✅ **11 passed** · ❌ **1 failed** · ⏭ **1 skipped** · ⏱ Elapsed: **20.00s**

            **Runner policy:** ❌ failed · exit code **2** (AtLeastOneTestFailed — At least one test failed.)

            > Duration history unavailable for the observed tests; current timings are not a historical baseline.

            ### Skipped tests by reason

            - **1 skipped** — Tracked issue

              **Test module:** Beta (net8.0, x64) · **Platform:** Linux

            ### Test modules

            | Result | Test module | Total | Passed | Failed | Skipped | Flaky | Test time |
            | :---: | --- | ---: | ---: | ---: | ---: | ---: | ---: |
            | ❌ | Beta (net8.0, x64) | 7 | 5 | 1 | 1 | 0 | 01:21 |
            | ✅ | Alpha (net9.0, arm64) | 6 | 6 | 0 | 0 | 0 | 21.00s |

            > Test time is the sum of reported test durations, not elapsed time; tests may run concurrently.

            ### ❌ Failures

            #### Beta (net8.0, x64)

            > Module exit code: `2` (AtLeastOneTestFailed — At least one test failed.)

            #### Top failing classes

            | Class | Failures |
            | --- | ---: |
            | Beta.Suite | 1 |

            #### Additional failing tests

            - `Beta.Suite.Longest`

            ### ⏱ Slowest tests

            - **15.00s** — `Longest` — failed — Beta (net8.0, x64)
            - **14.00s** — `Second` — passed — Beta (net8.0, x64)
            - **13.00s** — `TimedSkip` — skipped — Beta (net8.0, x64)
            - **12.00s** — `Third` — passed — Beta (net8.0, x64)
            - **11.00s** — `Fourth` — passed — Beta (net8.0, x64)
            - **10.00s** — `Fifth` — passed — Beta (net8.0, x64)
            - **6.00s** — `Alpha6` — passed — Alpha (net9.0, arm64)
            - **6.00s** — `BetaTie` — passed — Beta (net8.0, x64)
            - **5.00s** — `Alpha5` — passed — Alpha (net9.0, arm64)
            - **4.00s** — `Alpha4` — passed — Alpha (net9.0, arm64)


            """.Replace("\r\n", "\n"),
            markdown);
    }

    [TestMethod]
    [DataRow(false, DisplayName = "ObservedSummaryHasNoInventedElapsedTime")]
    [DataRow(true, DisplayName = "PartialSummaryHasNoInventedElapsedTime")]
    public void BuildAggregateMarkdown_WithoutSdkSummary_PreservesUnavailableElapsedAndPartialVerdict(bool isPartial)
    {
        var module = new CiRunSummaryModule
        {
            AssemblyName = "Tests",
            TargetFramework = "net8.0",
            Architecture = "x64",
            TotalTests = 1,
            PassedTests = 1,
            TestDurationTicks = TimeSpan.FromSeconds(5).Ticks,
        };
        var aggregate = new CiRunSummaryAggregate(
            [module], new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: 1, passedTests: 1, failedTests: 0, skippedTests: 0,
            duration: null, exitCode: null, hasAuthoritativeRunSummary: false, isPartial);
        string explanation = isPartial
            ? "> **Partial summary:** the test run was truncated."
            : "> Counts reflect the observed module fragments. The outer `dotnet test` duration and exit verdict were not supplied by the SDK.";

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        Assert.AreEqual(
            $"""
            ## ⚠️ Overall test results

            **1 test** · ✅ **1 passed** · ❌ **0 failed** · ⏭ **0 skipped** · ⏱ Elapsed: **Unavailable**

            {explanation}

            > Duration history unavailable for the observed tests; current timings are not a historical baseline.

            ### Test modules

            | Result | Test module | Total | Passed | Failed | Skipped | Flaky | Test time |
            | :---: | --- | ---: | ---: | ---: | ---: | ---: | ---: |
            | ✅ | Tests (net8.0, x64) | 1 | 1 | 0 | 0 | 0 | 5.00s |

            > Test time is the sum of reported test durations, not elapsed time; tests may run concurrently.


            """.Replace("\r\n", "\n"),
            markdown);
    }

    [TestMethod]
    [DataRow(0, false, false, DisplayName = "NoObservedTestsNeedNoHistoryNotice")]
    [DataRow(1, false, true, DisplayName = "ObservedTestsWithoutHistory")]
    [DataRow(1, true, true, DisplayName = "ZeroSamplesAreNotHistory")]
    public void BuildAggregateMarkdown_HistoryNoticeUsesObservedTestsAndPositiveSamples(
        int observedTests, bool includeZeroSampleHistory, bool expectNotice)
    {
        var module = new CiRunSummaryModule
        {
            AssemblyName = "Tests",
            TargetFramework = "net8.0",
            Architecture = "x64",
            TotalTests = observedTests,
            PassedTests = observedTests,
            HistoryTests = includeZeroSampleHistory
                ?
                [
                    new CiRunSummaryHistoryTest
                    {
                        TestId = "test", DisplayName = "Test", FullyQualifiedName = "Tests.Test",
                        Outcome = "passed", DurationTicks = TimeSpan.FromSeconds(2).Ticks,
                        P95DurationMilliseconds = 500, P99DurationMilliseconds = 750, DurationSampleCount = 0,
                    },
                ]
                : [],
        };
        // Deliberately different SDK totals ensure the notice is based on observed modules.
        var aggregate = new CiRunSummaryAggregate(
            [module], new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            totalTests: observedTests == 0 ? 10 : 0, passedTests: observedTests == 0 ? 10 : 0,
            failedTests: 0, skippedTests: 0, duration: null, exitCode: null,
            hasAuthoritativeRunSummary: true, isPartial: false);

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(aggregate);

        const string Notice = "> Duration history unavailable for the observed tests; current timings are not a historical baseline.";
        Assert.AreEqual(expectNotice, markdown.Contains(Notice, StringComparison.Ordinal));
        Assert.DoesNotContain("### Duration history", markdown);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_PositiveDurationHistorySuppressesUnavailableNotice()
    {
        var module = new CiRunSummaryModule
        {
            AssemblyName = "Tests",
            TargetFramework = "net8.0",
            Architecture = "x64",
            TotalTests = 1,
            PassedTests = 1,
            HistoryTests =
            [
                new CiRunSummaryHistoryTest
                {
                    TestId = "test", DisplayName = "Test", FullyQualifiedName = "Tests.Test",
                    Outcome = "passed", DurationTicks = TimeSpan.FromSeconds(2).Ticks,
                    P95DurationMilliseconds = 500, P99DurationMilliseconds = 750, DurationSampleCount = 1,
                },
            ],
        };

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(CreateObservedAggregate(module));

        Assert.DoesNotContain("Duration history unavailable", markdown);
        Assert.AreEqual(
            """
            ### Duration history

            | Test | Current | Historical p95 | Historical p99 | Samples | vs p95 |
            | --- | ---: | ---: | ---: | ---: | ---: |
            | Tests.Test | 2.00s | 500ms | 750ms | 1 | 4.00× |


            """.Replace("\r\n", "\n"),
            GetSection(markdown, "### Duration history"));
    }

    [TestMethod]
    public void BuildAggregateMarkdown_ListsRecoveredFirstFailureForPassingModules()
    {
        var recovered = new CiRunSummaryModule
        {
            AssemblyName = "Alpha",
            TargetFramework = "net8.0",
            Architecture = "x64",
            TotalTests = 2,
            PassedTests = 2,
            FlakyTests =
            [
                new CiRunSummaryTest
                {
                    DisplayName = "Retry",
                    FullyQualifiedName = "Alpha.Retry",
                    Outcome = "passed",
                    ErrorType = "System.TimeoutException",
                    ErrorMessage = "Timed out\nwaiting",
                },
            ],
        };
        var stable = new CiRunSummaryModule
        {
            AssemblyName = "Beta",
            TargetFramework = "net8.0",
            Architecture = "x64",
            TotalTests = 1,
            PassedTests = 1,
        };

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(CreateObservedAggregate(recovered, stable));

        Assert.DoesNotContain("### ❌ Failures", markdown);
        int start = markdown.IndexOf("### ⚠️ Flaky tests in passing modules\n", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, start, markdown);
        Assert.AreEqual(
            """
            ### ⚠️ Flaky tests in passing modules

            #### Alpha (net8.0, x64)

            - `Alpha.Retry` — first failure: `System.TimeoutException`: Timed out waiting


            """.Replace("\r\n", "\n"),
            markdown.Substring(start));
    }

    [TestMethod]
    public void BuildAggregateMarkdown_TruncatesFlakyTestsInPassingModulesWithOverflowFooter()
    {
        var module = new CiRunSummaryModule
        {
            AssemblyName = "Alpha",
            TargetFramework = "net8.0",
            Architecture = "x64",
            TotalTests = 21,
            PassedTests = 21,
            FlakyTests =
            [
                .. Enumerable.Range(0, 21).Select(static i => new CiRunSummaryTest
                {
                    DisplayName = $"T{i:D2}",
                    FullyQualifiedName = $"Alpha.T{i:D2}",
                    Outcome = "passed",
                }),
            ],
        };

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(CreateObservedAggregate(module));

        int start = markdown.IndexOf("### ⚠️ Flaky tests in passing modules\n", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, start, markdown);
        string listedTests = string.Concat(Enumerable.Range(0, 20).Select(static i => $"- `Alpha.T{i:D2}`\n"));
        Assert.AreEqual(
            "### ⚠️ Flaky tests in passing modules\n\n#### Alpha (net8.0, x64)\n\n" + listedTests + "- … and 1 more\n\n",
            markdown.Substring(start));
    }

    [TestMethod]
    public void BuildAggregateMarkdown_EscapesDependencyTableCells()
    {
        var module = new CiRunSummaryModule
        {
            AssemblyName = "Alpha",
            TargetFramework = "net8.0",
            Architecture = "x64",
            TotalTests = 1,
            PassedTests = 1,
            Dependencies =
            [
                new CiRunSummaryDependency
                {
                    DependentFullyQualifiedName = "Tests.Dependent",
                    Prerequisite = "Setup`<x>|a\r\nb",
                    ProceedOnFailure = true,
                },
            ],
        };

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(CreateObservedAggregate(module));

        string row = markdown.Split('\n').Single(static line => line.StartsWith("| Tests.Dependent |", StringComparison.Ordinal));
        Assert.AreEqual("| Tests.Dependent | Setup\\`&lt;x&gt;\\|a<br>b | Continue |", row);
    }

    [TestMethod]
    public void BuildMarkdown_RendersTimedSkippedOutcome()
    {
        TestRecord[] records =
        [
            new("TimedSkip", "Tests.TimedSkip", TerminalKind.Skipped, TimeSpan.FromSeconds(1),
                isFlaky: false, failure: null, skipReason: "Known issue"),
        ];

        string markdown = AzureDevOpsSummaryReporter.BuildMarkdown(records, "Tests", "net8.0");

        Assert.AreEqual(
            $"""
            ## ✅ Tests (net8.0)

            **1 test** · ✅ **0 passed** · ❌ **0 failed** · ⏭ **1 skipped** · ⏱ Test time: **1.00s**

            > Test time is the sum of reported test durations, not elapsed time; tests may run concurrently.

            ### Skipped tests by reason

            **Test module:** Tests (net8.0, unknown) · **Platform:** {GetOperatingSystem()}

            - **1 skipped** — Known issue

            > Duration history unavailable for the observed tests; current timings are not a historical baseline.

            ### ⏱ Slowest tests

            - **1.00s** — `TimedSkip` — skipped


            """.Replace("\r\n", "\n"),
            markdown);
    }

    [TestMethod]
    public void BuildAggregateMarkdown_SkipReasonsEscapeCellsAndPreserveLegacyMetadata()
    {
        var current = new CiRunSummaryModule
        {
            AssemblyName = "A|<&>",
            TargetFramework = "net8.0",
            Architecture = "x64",
            OperatingSystem = "Linux|<runner>",
            TotalTests = 2,
            SkippedTests = 2,
            SkipReasons =
            [
                new CiRunSummarySkipReason
                {
                    Reason = "https://example.test/issues/42 | `reason` <pending>&\nnext",
                    Count = 2,
                },
            ],
        };
        var legacy = new CiRunSummaryModule
        {
            AssemblyName = "Legacy",
            TargetFramework = "net8.0",
            Architecture = "arm64",
            TotalTests = 3,
            SkippedTests = 3,
        };

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(CreateObservedAggregate(current, legacy));

        Assert.AreEqual(
            """
            ### Skipped tests by reason

            - **3 skipped** — Skip reason unavailable (older fragment)

              **Test module:** Legacy (net8.0, arm64) · **Platform:** Unavailable

            - **2 skipped** — https://example.test/issues/42 \| \`reason\` &lt;pending&gt;&amp;<br>next

              **Test module:** A\|&lt;&amp;&gt; (net8.0, x64) · **Platform:** Linux\|&lt;runner&gt;


            """.Replace("\r\n", "\n"),
            GetSection(markdown, "### Skipped tests by reason"));
    }

    [TestMethod]
    public void BuildAggregateMarkdown_SingleModuleSkipReasonsShareContext()
    {
        var module = new CiRunSummaryModule
        {
            AssemblyName = "Microsoft.Testing.Extensions.UnitTests",
            TargetFramework = "net10.0",
            Architecture = "x64",
            OperatingSystem = "Linux",
            TotalTests = 3,
            SkippedTests = 3,
            SkipReasons =
            [
                new CiRunSummarySkipReason
                {
                    Reason = "Packaged Windows apps are a Windows-only scenario; the launcher is intentionally disabled elsewhere.",
                    Count = 2,
                },
                new CiRunSummarySkipReason
                {
                    Reason = "Awaiting <package> & \"native\" support | see https://example.test/issues/314",
                    Count = 1,
                },
            ],
        };

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(CreateObservedAggregate(module));

        Assert.AreEqual(
            """
            ### Skipped tests by reason

            **Test module:** Microsoft.Testing.Extensions.UnitTests (net10.0, x64) · **Platform:** Linux

            - **2 skipped** — Packaged Windows apps are a Windows-only scenario; the launcher is intentionally disabled elsewhere.
            - **1 skipped** — Awaiting &lt;package&gt; &amp; &quot;native&quot; support \| see https://example.test/issues/314


            """.Replace("\r\n", "\n"),
            GetSection(markdown, "### Skipped tests by reason"));
    }

    [TestMethod]
    public void BuildAggregateMarkdown_SkipReasonsCapsRowsAndAccountsForObservedOmissions()
    {
        var alpha = new CiRunSummaryModule
        {
            AssemblyName = "Alpha",
            TargetFramework = "net8.0",
            Architecture = "x64",
            OperatingSystem = "Windows",
            TotalTests = 25,
            SkippedTests = 25,
            SkipReasons = [
                .. Enumerable.Range(0, 10).Reverse().Select(index =>
                new CiRunSummarySkipReason { Reason = index == 9 ? "alpha" : $"Reason{index}", Count = 2 }),
            ],
        };
        var beta = new CiRunSummaryModule
        {
            AssemblyName = "Beta",
            TargetFramework = "net9.0",
            Architecture = "arm64",
            OperatingSystem = "macOS",
            TotalTests = 5,
            SkippedTests = 5,
            SkipReasons =
            [
                new CiRunSummarySkipReason { Reason = "Small A", Count = 1 },
                new CiRunSummarySkipReason { Reason = "Primary", Count = 3 },
                new CiRunSummarySkipReason { Reason = "Small B", Count = 1 },
            ],
        };

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(CreateObservedAggregate(alpha, beta));

        Assert.AreEqual(
            """
            ### Skipped tests by reason

            - **3 skipped** — Primary

              **Test module:** Beta (net9.0, arm64) · **Platform:** macOS

            - **2 skipped** — Reason0

              **Test module:** Alpha (net8.0, x64) · **Platform:** Windows

            - **2 skipped** — Reason1

              **Test module:** Alpha (net8.0, x64) · **Platform:** Windows

            - **2 skipped** — Reason2

              **Test module:** Alpha (net8.0, x64) · **Platform:** Windows

            - **2 skipped** — Reason3

              **Test module:** Alpha (net8.0, x64) · **Platform:** Windows

            - **2 skipped** — Reason4

              **Test module:** Alpha (net8.0, x64) · **Platform:** Windows

            - **2 skipped** — Reason5

              **Test module:** Alpha (net8.0, x64) · **Platform:** Windows

            - **2 skipped** — Reason6

              **Test module:** Alpha (net8.0, x64) · **Platform:** Windows

            - **2 skipped** — Reason7

              **Test module:** Alpha (net8.0, x64) · **Platform:** Windows

            - **2 skipped** — Reason8

              **Test module:** Alpha (net8.0, x64) · **Platform:** Windows

            > 9 additional skipped tests are not shown.


            """.Replace("\r\n", "\n"),
            GetSection(markdown, "### Skipped tests by reason"));
    }

    [TestMethod]
    public void BuildAggregateMarkdown_SkipReasonTiesUseModuleFrameworkAndAttemptIdentity()
    {
        static CiRunSummaryModule Module(string name, string tfm, int attempt) => new()
        {
            AssemblyName = name,
            TargetFramework = tfm,
            Architecture = "x64",
            SessionUid = $"session-{attempt}",
            AttemptNumber = attempt,
            OperatingSystem = "Windows",
            TotalTests = 1,
            SkippedTests = 1,
            SkipReasons = [new CiRunSummarySkipReason { Reason = "Same reason", Count = 1 }],
        };

        string markdown = AzureDevOpsSummaryReporter.BuildAggregateMarkdown(CreateObservedAggregate(
            Module("B", "net8.0", 1), Module("A", "net9.0", 1),
            Module("A", "net8.0", 2), Module("A", "net8.0", 1)));

        Assert.AreEqual(
            """
            ### Skipped tests by reason

            - **1 skipped** — Same reason

              **Test module:** A (net8.0, x64) — attempt 1, session session-1 · **Platform:** Windows

            - **1 skipped** — Same reason

              **Test module:** A (net8.0, x64) — attempt 2, session session-2 · **Platform:** Windows

            - **1 skipped** — Same reason

              **Test module:** A (net9.0, x64) · **Platform:** Windows

            - **1 skipped** — Same reason

              **Test module:** B (net8.0, x64) · **Platform:** Windows


            """.Replace("\r\n", "\n"),
            GetSection(markdown, "### Skipped tests by reason"));
    }

    [TestMethod]
    public async Task SessionFinishing_GroupsSkipExplanationsWithoutListingSkippedNamesAsync()
    {
        AzureDevOpsSummaryReporter reporter = CreateReporter(EnabledOptions());
        _environmentMock.Setup(e => e.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        using var stream = new MemoryStream();
        _fileSystemMock.Setup(fs => fs.ExistDirectory(It.IsAny<string>())).Returns(true);
        _fileSystemMock.Setup(fs => fs.NewFileStream(It.IsAny<string>(), FileMode.Create, FileAccess.Write, FileShare.Read))
            .Returns(new FakeFileStream(stream));

        await reporter.OnTestSessionStartingAsync(new TestSessionContext());
        await reporter.ConsumeAsync(CreateProducer(), Create("SecretSkippedNameA", new SkippedTestNodeStateProperty(" Known\nissue ")), CancellationToken.None);
        await reporter.ConsumeAsync(CreateProducer(), Create("SecretSkippedNameB", new SkippedTestNodeStateProperty("Known issue")), CancellationToken.None);
        await reporter.ConsumeAsync(CreateProducer(), Create("SecretSkippedNameC", SkippedTestNodeStateProperty.CachedInstance), CancellationToken.None);
        await reporter.OnTestSessionFinishingAsync(new TestSessionContext());

        string markdown = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        var framework = new System.Runtime.Versioning.FrameworkName(
            typeof(AzureDevOpsSummaryReporterTests).Assembly.GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>()!.FrameworkName);
        string targetFramework = framework.Identifier == ".NETFramework"
            ? $"net{framework.Version}".Replace(".", string.Empty)
            : $"net{framework.Version.Major}.{framework.Version.Minor}";
        Assert.AreEqual(
            $"""
            ## ✅ MyAssembly ({targetFramework})

            **3 tests** · ✅ **0 passed** · ❌ **0 failed** · ⏭ **3 skipped** · ⏱ Test time: **0ms**

            > Test time is the sum of reported test durations, not elapsed time; tests may run concurrently.

            ### Skipped tests by reason

            **Test module:** MyAssembly ({targetFramework}, {RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}) · **Platform:** {GetOperatingSystem()}

            - **2 skipped** — Known issue
            - **1 skipped** — Reason not provided

            > Duration history unavailable for the observed tests; current timings are not a historical baseline.


            """.Replace("\r\n", "\n"),
            markdown);
    }

    private static CiRunSummaryAggregate CreateObservedAggregate(params CiRunSummaryModule[] modules)
        => new(
            modules, new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None),
            modules.Sum(module => module.TotalTests), modules.Sum(module => module.PassedTests),
            modules.Sum(module => module.FailedTests), modules.Sum(module => module.SkippedTests),
            duration: null, exitCode: null, hasAuthoritativeRunSummary: false, isPartial: false);

    private static string GetSection(string markdown, string heading)
    {
        int start = markdown.IndexOf(heading + "\n", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, start, $"Missing section '{heading}'.");
        int end = markdown.IndexOf("### ", start + heading.Length, StringComparison.Ordinal);
        return end < 0 ? markdown.Substring(start) : markdown.Substring(start, end - start);
    }

    private static string GetOperatingSystem()
        => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "Windows"
            : RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
                ? "Linux"
                : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "macOS" : "Unknown";

    private static Dictionary<string, string[]> EnabledOptions()
        => new() { [AzureDevOpsCommandLineOptions.AzureDevOpsSummary] = [] };

    private AzureDevOpsSummaryReporter CreateReporter(
        Dictionary<string, string[]> options,
        IAzureDevOpsHistoryService? historyService = null)
        => new(
            new TestCommandLineOptions(options),
            _configurationMock.Object,
            _environmentMock.Object,
            _fileSystemMock.Object,
            _messageBusMock.Object,
            _outputDeviceMock.Object,
            _testApplicationModuleInfoMock.Object,
            _testApplicationProcessExitCodeMock.Object,
            _testCoverageResultMock.Object,
            _loggerFactoryMock.Object,
            static () => false,
            historyService);

    private static TestNodeUpdateMessage CreatePassed(string uid)
        => Create(uid, new PassedTestNodeStateProperty());

    private static TestNodeUpdateMessage CreateFailed(string uid)
        => Create(uid, new FailedTestNodeStateProperty());

    private static TestNodeUpdateMessage Create(string uid, TestNodeStateProperty state)
        => new(
            new SessionUid("session"),
            new TestNode
            {
                Uid = uid,
                DisplayName = uid,
                Properties = new PropertyBag(state),
            });

    private static TestNodeUpdateMessage CreateRetryUpdate(
        TestNodeStateProperty state,
        int attemptNumber,
        bool isSuperseded)
        => new(
            new SessionUid("session"),
            new TestNode
            {
                Uid = "retry",
                DisplayName = "Retry",
                Properties = new PropertyBag(
                    state,
                    new RetryAttemptProperty(attemptNumber, isSuperseded),
                    new SerializableKeyValuePairStringProperty("vstest.TestCase.FullyQualifiedName", "MyCo.Suite.Retry")),
            });

    private static TestNodeUpdateMessage CreateUpdate(
        string uid,
        string displayName,
        TestNodeStateProperty state,
        RetryAttemptProperty? retryAttempt)
    {
        var properties = new PropertyBag(
            state,
            new SerializableKeyValuePairStringProperty("vstest.TestCase.FullyQualifiedName", "MyCo.Suite.Folded"));
        if (retryAttempt is not null)
        {
            properties.Add(retryAttempt);
        }

        return new TestNodeUpdateMessage(
            new SessionUid("session"),
            new TestNode
            {
                Uid = uid,
                DisplayName = displayName,
                Properties = properties,
            });
    }

    private static IDataProducer CreateProducer() => new TestProducer();

    private string[] GetCommandLines()
        => [.. _outputData.OfType<AzureDevOpsCommandOutputDeviceData>().Select(data => data.Text)];

    private string[] GetWarnings()
        => [.. _outputData.OfType<WarningMessageOutputDeviceData>().Select(output => output.Message)];

    private sealed class TestProducer : IDataProducer
    {
        public Type[] DataTypesProduced { get; } = [typeof(TestNodeUpdateMessage)];

        public string Uid => "TestProducer";

        public string Version => "1.0.0";

        public string DisplayName => "TestProducer";

        public string Description => "TestProducer";

        public Task<bool> IsEnabledAsync() => Task.FromResult(true);
    }

    private sealed class StubHistoryService(string expectedTestName) : IAzureDevOpsHistoryService
    {
        public int HistoryWindowInDays => 14;

        public bool TryGetStats(string testName, out FlakyStats stats)
        {
            stats = new FlakyStats(passCount: 8, failCount: 2);
            return testName == expectedTestName;
        }

        public bool IsLikelyFlaky(string testName, double threshold) => true;

        public bool TryGetDurationStats(string testName, out DurationHistoryStats stats)
        {
            stats = new DurationHistoryStats(p95Milliseconds: 500, p99Milliseconds: 750, sampleCount: 10);
            return testName == expectedTestName;
        }
    }

    private sealed class TestSessionContext : ITestSessionContext
    {
        public SessionUid SessionUid { get; } = new("session");

        public CancellationToken CancellationToken { get; } = CancellationToken.None;
    }

    private sealed class FakeFileStream(Stream inner) : IFileStream
    {
        public Stream Stream { get; } = inner;

        public string Name { get; } = "azdo-summary.md";

        public void Dispose()
        {
            // The underlying MemoryStream is owned by the test.
        }

        public ValueTask DisposeAsync() => default;
    }
}
