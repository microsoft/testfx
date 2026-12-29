// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using MSTestAdapter.PlatformServices.UnitTests.Helpers;

using TestFramework.ForTestingMSTest;

using FrameworkTestResult = Microsoft.VisualStudio.TestTools.UnitTesting.TestResult;

namespace MSTestAdapter.PlatformServices.UnitTests.Execution;

public sealed class TestExecutionManagerProgressReporterMutationTests : TestContainer
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public Task SendTestResultsAsync_WithNoResults_DoesNotCaptureTheSynchronizationContextWhileReportingProgress()
        => VerifyProgressReportingAsync([]);

    public Task SendTestResultsAsync_WithAResult_DoesNotCaptureTheSynchronizationContextWhileReportingProgress()
        => VerifyProgressReportingAsync([new FrameworkTestResult { Outcome = UnitTestOutcome.Passed }]);

    private static async Task VerifyProgressReportingAsync(FrameworkTestResult[] results)
    {
        var manager = new TestExecutionManager();
        typeof(TestExecutionManager).GetField("_progressTotalUnits", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(manager, 1L);
        var progressGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var progressReports = new List<(long Completed, long Total, bool IsSealed)>();
        manager.ProgressReporter = (completed, total, isSealed) =>
        {
            progressReports.Add((completed, total, isSealed));
            return progressGate.Task;
        };

        var probe = new ContinuationProbe();
        var test = new UnitTestElement(new TestMethod("M", "C", "A", displayName: null));
        var recorder = new ImmediateRecorder();
        Task send = probe.Run(() => manager.SendTestResultsAsync(test, results, DateTimeOffset.MinValue, DateTimeOffset.MinValue, recorder));

        try
        {
            send.IsCompleted.Should().BeFalse("the progress callback must be pending");
            progressReports.Should().Equal((1L, 1L, true));

            progressGate.SetResult(true);
            await WaitFor(send);

            probe.PostCount.Should().Be(0, "reporting progress must not capture the caller's synchronization context");
        }
        finally
        {
            progressGate.TrySetResult(true);
            await WaitFor(send);
        }
    }

    private static async Task WaitFor(Task task)
    {
        Task completed = await Task.WhenAny(task, Task.Delay(Timeout));
        completed.Should().BeSameAs(task, "the result-reporting operation did not complete");
        await task;
    }

    private sealed class ImmediateRecorder : ITestResultRecorder
    {
        public void PrepareResults(UnitTestElement testElement, FrameworkTestResult[] results)
        {
        }

        public Task RecordStartAsync(UnitTestElement testElement) => Task.CompletedTask;

        public Task RecordEmptyResultAsync(UnitTestElement testElement) => Task.CompletedTask;

        public Task<bool> RecordResultAsync(UnitTestElement testElement, FrameworkTestResult result, DateTimeOffset startTime, DateTimeOffset endTime)
            => Task.FromResult(false);
    }
}
