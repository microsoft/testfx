// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.TestHost;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.TestingPlatformAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;
using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Adapter;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using TestFramework.ForTestingMSTest;

using FrameworkTestResult = Microsoft.VisualStudio.TestTools.UnitTesting.TestResult;
using VSTestTestResult = Microsoft.VisualStudio.TestPlatform.ObjectModel.TestResult;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests;

public sealed class TestResultRecorderExtensionsTests : TestContainer
{
#if NETCOREAPP
    private const string HotReloadChildVariable = "TESTFX_RECORDER_HOT_RELOAD_CHILD";
#endif

    private readonly TestablePlatformServiceProvider _platformServiceProvider = new();

    public TestResultRecorderExtensionsTests()
    {
        PlatformServiceProvider.Instance = _platformServiceProvider;
        _platformServiceProvider.MockFileOperations
            .Setup(fileOperations => fileOperations.GetFullFilePath(It.IsAny<string>()))
            .Returns((string path) => path);
    }

    public async Task VSTestRecorderShouldMergeSupersededRetryAttachmentsIntoFinalResult()
    {
        var hostRecorder = new Mock<ITestExecutionRecorder>();
        var reportedResults = new List<VSTestTestResult>();
        hostRecorder
            .Setup(recorder => recorder.RecordResult(It.IsAny<VSTestTestResult>()))
            .Callback((VSTestTestResult result) => reportedResults.Add(result));

        ITestResultRecorder recorder = hostRecorder.Object.ToTestResultRecorder(
            Environment.MachineName,
            new MSTestSettings());
        UnitTestElement element = CreateElement();
        string rowAFirstPath = Path.GetFullPath("row-a-first-attempt.json");
        string rowBFirstPath = Path.GetFullPath("row-b-first-attempt.json");
        string rowASecondPath = Path.GetFullPath("row-a-second-attempt.json");
        string rowAFinalPath = Path.GetFullPath("row-a-final-attempt.json");
        string rowBFinalPath = Path.GetFullPath("row-b-final-attempt.json");
        FrameworkTestResult[] results =
        [
            new()
            {
                DisplayName = "Custom name",
                Outcome = UnitTestOutcome.Failed,
                IsSupersededRetryAttempt = true,
                RetryAttemptNumber = 1,
                ResultFiles = [rowAFirstPath],
            },
            new()
            {
                DisplayName = "Custom name",
                Outcome = UnitTestOutcome.Failed,
                IsSupersededRetryAttempt = true,
                RetryAttemptNumber = 1,
                ResultFiles = [rowBFirstPath],
            },
            new()
            {
                DisplayName = "Custom name",
                Outcome = UnitTestOutcome.Failed,
                IsSupersededRetryAttempt = true,
                RetryAttemptNumber = 2,
                ResultFiles = [rowASecondPath],
            },
            new()
            {
                DisplayName = "Custom name",
                Outcome = UnitTestOutcome.Passed,
                IsSupersededRetryAttempt = true,
                RetryAttemptNumber = 2,
            },
            new()
            {
                DisplayName = "Custom name",
                Outcome = UnitTestOutcome.Passed,
                RetryAttemptNumber = 3,
                ResultFiles = [rowAFinalPath],
            },
            new()
            {
                DisplayName = "Custom name",
                Outcome = UnitTestOutcome.Passed,
                RetryAttemptNumber = 3,
                ResultFiles = [rowBFinalPath],
            },
        ];

        recorder.PrepareResults(element, results);
        foreach (FrameworkTestResult result in results)
        {
            (await recorder.RecordResultAsync(element, result, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow))
                .Should().BeFalse("superseded failures and final passes do not count as final failures");
        }

        reportedResults.Should().HaveCount(2);
        reportedResults[0].Attachments.Should().ContainSingle();
        reportedResults[0].Attachments[0].Attachments
            .Select(attachment => attachment.Uri.LocalPath)
            .Should().BeEquivalentTo(rowAFirstPath, rowASecondPath, rowAFinalPath);
        reportedResults[1].Attachments.Should().ContainSingle();
        reportedResults[1].Attachments[0].Attachments
            .Select(attachment => attachment.Uri.LocalPath)
            .Should().BeEquivalentTo(rowBFirstPath, rowBFinalPath);
        hostRecorder.Verify(recorder => recorder.RecordResult(It.IsAny<VSTestTestResult>()), Times.Exactly(2));
    }

    public void VSTestRecorderShouldMergeUnmatchedRetryAttachmentsIntoLastFinalResult()
    {
        var hostRecorder = new Mock<ITestExecutionRecorder>();
        ITestResultRecorder recorder = hostRecorder.Object.ToTestResultRecorder(
            Environment.MachineName,
            new MSTestSettings());
        UnitTestElement element = CreateElement();
        string removedRowPath = Path.GetFullPath("removed-row.json");
        var survivingResult = new FrameworkTestResult
        {
            DisplayName = "Row A",
            Outcome = UnitTestOutcome.Passed,
            RetryAttemptNumber = 2,
        };
        FrameworkTestResult[] results =
        [
            new()
            {
                DisplayName = "Row A",
                Outcome = UnitTestOutcome.Failed,
                IsSupersededRetryAttempt = true,
                RetryAttemptNumber = 1,
            },
            new()
            {
                DisplayName = "Row B",
                Outcome = UnitTestOutcome.Failed,
                IsSupersededRetryAttempt = true,
                RetryAttemptNumber = 1,
                ResultFiles = [removedRowPath],
            },
            survivingResult,
        ];

        recorder.PrepareResults(element, results);

        survivingResult.ResultFiles.Should().ContainSingle()
            .Which.Should().Be(removedRowPath);
    }

    public void VSTestRecorderDoesNotCreateAnAttachmentListForEmptySupersededAttempts()
    {
        ITestResultRecorder recorder = Mock.Of<ITestExecutionRecorder>().ToTestResultRecorder("test-host", new MSTestSettings());
        var final = new FrameworkTestResult { RetryAttemptNumber = 2 };
        var superseded = new FrameworkTestResult
        {
            RetryAttemptNumber = 1,
            IsSupersededRetryAttempt = true,
            ResultFiles = [],
        };

        recorder.PrepareResults(CreateElement(), [superseded, final]);

        final.ResultFiles.Should().BeNull();
    }

    public void VSTestRecorderMatchesRetryAttachmentsByResultDisplayNameWhenRowsReorder()
    {
        ITestResultRecorder recorder = Mock.Of<ITestExecutionRecorder>().ToTestResultRecorder("test-host", new MSTestSettings());
        var finalDefaultName = new FrameworkTestResult { RetryAttemptNumber = 2 };
        var finalCustomName = new FrameworkTestResult { DisplayName = "Custom row", RetryAttemptNumber = 2 };

        recorder.PrepareResults(
            CreateElement(),
            [
                new() { DisplayName = "Custom row", RetryAttemptNumber = 1, IsSupersededRetryAttempt = true, ResultFiles = ["custom.log"] },
                new() { RetryAttemptNumber = 1, IsSupersededRetryAttempt = true, ResultFiles = ["default.log"] },
                finalDefaultName,
                finalCustomName,
            ]);

        finalDefaultName.ResultFiles.Should().Equal("default.log");
        finalCustomName.ResultFiles.Should().Equal("custom.log");
    }

    public void VSTestRecorderHandlesSupersededAttachmentsWithoutAFinalAttempt()
    {
        ITestResultRecorder recorder = Mock.Of<ITestExecutionRecorder>().ToTestResultRecorder("test-host", new MSTestSettings());
        var superseded = new FrameworkTestResult
        {
            IsSupersededRetryAttempt = true,
            ResultFiles = ["attempt.log"],
        };

        recorder.PrepareResults(CreateElement(), [superseded]);

        superseded.ResultFiles.Should().Equal("attempt.log");
    }

    public void VSTestRecorderUsesProjectedDisplayNameAndLeavesUnmatchedFinalAttachmentsUnset()
    {
        ITestResultRecorder recorder = Mock.Of<ITestExecutionRecorder>().ToTestResultRecorder("test-host", new MSTestSettings());
        var element = new UnitTestElement(new TestMethod("TestMethod", "Tests.TestClass", "Tests.dll", "Default display name"));
        var matched = new FrameworkTestResult { DisplayName = "Default display name", RetryAttemptNumber = 2 };
        var unmatched = new FrameworkTestResult { DisplayName = "Other row", RetryAttemptNumber = 2 };

        recorder.PrepareResults(
            element,
            [
                new() { RetryAttemptNumber = 1, IsSupersededRetryAttempt = true, ResultFiles = ["attempt.log"] },
                matched,
                unmatched,
            ]);

        matched.ResultFiles.Should().Equal("attempt.log");
        unmatched.ResultFiles.Should().BeNull();
    }

    public void VSTestRecorderPreservesPlatformPathCaseSemanticsWhenMergingRetryAttachments()
    {
        ITestResultRecorder recorder = Mock.Of<ITestExecutionRecorder>().ToTestResultRecorder("test-host", new MSTestSettings());
        var final = new FrameworkTestResult { RetryAttemptNumber = 2, ResultFiles = ["summary.log"] };

        recorder.PrepareResults(
            CreateElement(),
            [
                new() { RetryAttemptNumber = 1, IsSupersededRetryAttempt = true, ResultFiles = ["Summary.log", "summary.log"] },
                final,
            ]);

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            final.ResultFiles.Should().Equal("summary.log");
        }
        else
        {
            final.ResultFiles.Should().BeEquivalentTo("summary.log", "Summary.log");
        }
    }

    public async Task VSTestRecorderTracesOnlyFailedResultsWhenInformationLoggingIsEnabled()
    {
        ITestResultRecorder recorder = Mock.Of<ITestExecutionRecorder>().ToTestResultRecorder("test-host", new MSTestSettings());
        var messages = new List<string>();
        _platformServiceProvider.MockTraceLogger
            .Setup(logger => logger.Info(It.IsAny<string>(), It.IsAny<object?[]>()))
            .Callback((string format, object?[] arguments) => messages.Add(string.Format(CultureInfo.InvariantCulture, format, arguments)));
        UnitTestElement element = CreateElement();
        var failure = new FrameworkTestResult
        {
            Outcome = UnitTestOutcome.Failed,
            ExceptionMessage = "Assertion failed",
            ExceptionStackTrace = "Test stack",
        };

        _platformServiceProvider.MockTraceLogger.SetupGet(logger => logger.IsInfoEnabled).Returns(false);
        (await recorder.RecordResultAsync(element, failure, default, default)).Should().BeTrue();

        _platformServiceProvider.MockTraceLogger.SetupGet(logger => logger.IsInfoEnabled).Returns(true);
        (await recorder.RecordResultAsync(element, new FrameworkTestResult { Outcome = UnitTestOutcome.Passed }, default, default)).Should().BeFalse();
        (await recorder.RecordResultAsync(element, failure, default, default)).Should().BeTrue();

        messages.Should().Equal("MSTestExecutor:Test Tests.TestClass.TestMethod failed. ErrorMessage:Assertion failed, ErrorStackTrace:Test stack.");
    }

    public async Task VSTestRecorderEndsMissingTestsAndOnlySuppressesTheirResultDuringHotReload()
    {
        var host = new Mock<ITestExecutionRecorder>();
        ITestResultRecorder recorder = host.Object.ToTestResultRecorder("test-host", new MSTestSettings());
        UnitTestElement element = CreateElement();

        (await recorder.RecordResultAsync(element, new FrameworkTestResult { Outcome = UnitTestOutcome.NotFound }, default, default)).Should().BeFalse();
        (await recorder.RecordResultAsync(element, new FrameworkTestResult { Outcome = UnitTestOutcome.Passed }, default, default)).Should().BeFalse();

        host.Verify(
            value => value.RecordEnd(It.IsAny<TestCase>(), TestOutcome.NotFound),
            Times.Once());
        host.Verify(
            value => value.RecordResult(It.Is<VSTestTestResult>(result => result.Outcome == TestOutcome.NotFound)),
            RuntimeContext.IsHotReloadEnabled ? Times.Never() : Times.Once());
        host.Verify(
            value => value.RecordResult(It.Is<VSTestTestResult>(result => result.Outcome == TestOutcome.Passed)),
            Times.Once());

        var messageBus = new Mock<IMessageBus>();
        List<TestNodeUpdateMessage> published = [];
        messageBus.Setup(bus => bus.PublishAsync(It.IsAny<IDataProducer>(), It.IsAny<TestNodeUpdateMessage>()))
            .Callback<IDataProducer, IData>((_, message) => published.Add((TestNodeUpdateMessage)message))
            .Returns(Task.CompletedTask);
        List<FrameworkTestResult> staged = [];
        var nativeRecorder = new MtpTestResultRecorder(
            messageBus.Object, Mock.Of<IDataProducer>(), new SessionUid("s"), isTrxEnabled: false, new MSTestSettings(), staged.Add);
        var missing = new FrameworkTestResult { Outcome = UnitTestOutcome.NotFound };
        var passed = new FrameworkTestResult { Outcome = UnitTestOutcome.Passed };

        (await nativeRecorder.RecordResultAsync(element, missing, default, default)).Should().BeFalse();
        (await nativeRecorder.RecordResultAsync(element, passed, default, default)).Should().BeFalse();

        staged.Should().Equal(RuntimeContext.IsHotReloadEnabled ? [passed] : [missing, passed]);
        published.Select(message => message.TestNode.Properties.Single<TestNodeStateProperty>().GetType())
            .Should().Equal(RuntimeContext.IsHotReloadEnabled
                ? [typeof(PassedTestNodeStateProperty)]
                : [typeof(ErrorTestNodeStateProperty), typeof(PassedTestNodeStateProperty)]);

#if NETCOREAPP
        if (Environment.GetEnvironmentVariable(HotReloadChildVariable) == "1")
        {
            RuntimeContext.IsHotReloadEnabled.Should().BeTrue("the isolated run must exercise hot-reload result suppression");
        }
        else if (!RuntimeContext.IsHotReloadEnabled)
        {
            await VerifyHotReloadInChildProcessAsync();
        }
#endif
    }

#if NETCOREAPP
    private static async Task VerifyHotReloadInChildProcessAsync()
    {
        string host = Environment.ProcessPath!;
        var startInfo = new ProcessStartInfo(host)
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add(typeof(TestResultRecorderExtensionsTests).Assembly.Location);
        }

        startInfo.ArgumentList.Add("--filter-uid");
        startInfo.ArgumentList.Add($"{typeof(TestResultRecorderExtensionsTests).FullName}.{nameof(VSTestRecorderEndsMissingTestsAndOnlySuppressesTheirResultDuringHotReload)}");
        startInfo.ArgumentList.Add("--minimum-expected-tests");
        startInfo.ArgumentList.Add("1");
        startInfo.Environment[HotReloadChildVariable] = "1";
        startInfo.Environment["TESTINGPLATFORM_HOTRELOAD_ENABLED"] = "1";
        startInfo.Environment.Remove("DOTNET_CLI_ENABLE_AFFECTED_TESTS");
        startInfo.Environment.Remove("DOTNET_CLI_TEST_AFFECTED_TESTS_MODE");
        startInfo.Environment.Remove("MTP_AFFECTED_TESTS_CHILD_PROCESS");
        startInfo.Environment.Remove("MTP_AFFECTED_TESTS_BATCH_FEEDBACK_ID");
        startInfo.Environment.Remove("MTP_AFFECTED_TESTS_BATCH_FEEDBACK_PATH");
        // Keep mutant activation inherited, but do not let the child write to the parent's coverage relay.
        startInfo.Environment.Remove("STRYKER_COVERAGE_EPOCH_FILE");
        startInfo.Environment.Remove("STRYKER_COVERAGE_FILE");

        using Process child = Process.Start(startInfo)!;
        using var exitTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Task<string> stdout = child.StandardOutput.ReadToEndAsync(exitTimeout.Token);
        Task<string> stderr = child.StandardError.ReadToEndAsync(exitTimeout.Token);
        try
        {
            await child.WaitForExitAsync(exitTimeout.Token);
            string output = await stdout;
            string error = await stderr;
            child.ExitCode.Should().Be(0, "the isolated hot-reload case must pass: {0}{1}", output, error);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await child.WaitForExitAsync(cleanupTimeout.Token);
            }
        }
    }
#endif

    protected override void Dispose(bool disposing)
    {
        if (!IsDisposed)
        {
            PlatformServiceProvider.Instance = null;
            base.Dispose(disposing);
        }
    }

    private static UnitTestElement CreateElement()
        => new(new TestMethod(
            "TestMethod",
            hierarchyValues: null,
            "TestMethod",
            "Tests.TestClass",
            "Tests.dll",
            displayName: null,
            parameterTypes: null));
}
