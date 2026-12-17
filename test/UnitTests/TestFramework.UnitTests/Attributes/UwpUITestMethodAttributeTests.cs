// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if MUTATION_TESTING_UWP
extern alias MutationTestingTarget;

using System.Reflection;

using AwesomeAssertions;

using Moq;

using TestFramework.ForTestingMSTest;

using UwpUITestMethodAttribute = MutationTestingTarget::Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer.UITestMethodAttribute;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests.Attributes;

public sealed class UwpUITestMethodAttributeTests : TestContainer
{
    private static readonly TimeSpan CompletionTimeout = TimeSpan.FromSeconds(5);

    public void Constructor_DefaultUsesTheUwpDispatcher()
    {
        var attribute = new UwpUITestMethodAttribute();
        FieldInfo dispatcherField = typeof(UwpUITestMethodAttribute).GetField("_runOnUiThread", BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo expectedDispatcher = typeof(UwpUITestMethodAttribute).GetMethod("DispatchOnUiThreadAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        var dispatcher = (Func<Func<Task>, Task>)dispatcherField.GetValue(attribute)!;

        dispatcher.Method.Should().BeSameAs(expectedDispatcher);
    }

    public async Task ExecuteAsync_DispatchesInvocationAndReturnsItsResult()
    {
        var result = new TestResult { Outcome = UnitTestOutcome.Passed, DisplayName = "UWP UI result" };
        var method = new Mock<ITestMethod>();
        method.Setup(test => test.InvokeAsync(null)).ReturnsAsync(result);

        var dispatchedCallback = new TaskCompletionSource<Func<Task>>(TaskCreationOptions.RunContinuationsAsynchronously);
        int dispatchCount = 0;
        var attribute = new UwpUITestMethodAttribute(callback =>
        {
            dispatchCount++;
            dispatchedCallback.SetResult(callback);
            return Task.CompletedTask;
        });

        Task<TestResult[]> execution = attribute.ExecuteAsync(method.Object);
        execution.IsCompleted.Should().BeFalse();
        await (await dispatchedCallback.Task.WaitAsync(CompletionTimeout))().WaitAsync(CompletionTimeout);

        TestResult[] actual = await execution.WaitAsync(CompletionTimeout);
        actual.Should().ContainSingle().Which.Should().BeSameAs(result);
        dispatchCount.Should().Be(1);
        attribute.DeclaringFilePath.Should().BeEmpty();
        attribute.DeclaringLineNumber.Should().BeNull();
        method.Verify(test => test.InvokeAsync(null), Times.Once);
        method.VerifyNoOtherCalls();
    }

    public async Task ExecuteAsync_PreservesDispatcherContextAndAvoidsCapturingResultContext()
    {
        var result = new TestResult { Outcome = UnitTestOutcome.Passed, DisplayName = "UWP UI result" };
        var invocationResult = new TaskCompletionSource<TestResult>();
        var method = new Mock<ITestMethod>();
        method.Setup(test => test.InvokeAsync(null)).Returns(invocationResult.Task);

        var dispatchedCallback = new TaskCompletionSource<Func<Task>>();
        var dispatcherCompletion = new TaskCompletionSource();
        var attribute = new UwpUITestMethodAttribute(callback =>
        {
            dispatchedCallback.SetResult(callback);
            return dispatcherCompletion.Task;
        });
        var synchronizationContext = new RecordingSynchronizationContext();
        SynchronizationContext? previousContext = SynchronizationContext.Current;
        Task<TestResult[]> execution;

        try
        {
            SynchronizationContext.SetSynchronizationContext(synchronizationContext);
            execution = attribute.ExecuteAsync(method.Object);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        Func<Task> callback = await dispatchedCallback.Task.WaitAsync(CompletionTimeout);
        dispatcherCompletion.SetResult();
        synchronizationContext.PostCount.Should().Be(1);
        execution.IsCompleted.Should().BeFalse();

        Task callbackExecution;
        try
        {
            SynchronizationContext.SetSynchronizationContext(synchronizationContext);
            callbackExecution = callback();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        callbackExecution.IsCompleted.Should().BeFalse();
        invocationResult.SetResult(result);
        await callbackExecution.WaitAsync(CompletionTimeout);
        synchronizationContext.PostCount.Should().Be(1);

        TestResult[] actual = await execution.WaitAsync(CompletionTimeout);
        actual.Should().ContainSingle().Which.Should().BeSameAs(result);
        method.Verify(test => test.InvokeAsync(null), Times.Once);
        method.VerifyNoOtherCalls();
    }

    public async Task ExecuteAsync_PropagatesInvocationFailureAfterDispatchCompletes()
    {
        var expected = new InvalidOperationException("UWP UI invocation failed");
        var method = new Mock<ITestMethod>();
        method.Setup(test => test.InvokeAsync(null)).Returns(Task.FromException<TestResult>(expected));

        var dispatchedCallback = new TaskCompletionSource<Func<Task>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attribute = new UwpUITestMethodAttribute(callback =>
        {
            dispatchedCallback.SetResult(callback);
            return Task.CompletedTask;
        });

        Task<TestResult[]> execution = attribute.ExecuteAsync(method.Object);
        await (await dispatchedCallback.Task.WaitAsync(CompletionTimeout))().WaitAsync(CompletionTimeout);

        Func<Task<TestResult[]>> completion = () => execution.WaitAsync(CompletionTimeout);
        (await completion.Should().ThrowExactlyAsync<InvalidOperationException>()).Which.Should().BeSameAs(expected);
        method.Verify(test => test.InvokeAsync(null), Times.Once);
        method.VerifyNoOtherCalls();
    }

    private sealed class RecordingSynchronizationContext : SynchronizationContext
    {
        public int PostCount { get; private set; }

        public override void Post(SendOrPostCallback callback, object? state)
        {
            PostCount++;
            SynchronizationContext? previousContext = Current;
            SetSynchronizationContext(this);

            try
            {
                callback(state);
            }
            finally
            {
                SetSynchronizationContext(previousContext);
            }
        }
    }
}
#endif
