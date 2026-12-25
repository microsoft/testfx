// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests;

public partial class AssertTests
{
    public void Scope_MultipleFailures_ChildExceptionsCarryCapturedStackTraces()
    {
        Action action = () =>
        {
            using (Assert.Scope())
            {
                Assert.ReportAssertFailed("Assert.Custom", "first failure");
                Assert.AreEqual(1, 2);
            }
        };

        AggregateException innerException = action.Should().Throw<AssertFailedException>()
            .WithInnerException<AggregateException>()
            .Which;

        innerException.InnerExceptions.Should().HaveCount(2);
        innerException.InnerExceptions[0].Message.Should().Be("Assert.Custom failed. first failure");
        innerException.InnerExceptions[0].StackTrace.Should().NotBeNull();
        innerException.InnerExceptions[1].Message.Should().Be(AreEqual1And2StructuredMessage);
        innerException.InnerExceptions[1].StackTrace.Should().NotBeNull();
    }

    public void ThrowsAsync_PendingActionStartedUnderSynchronizationContext_DoesNotPostContinuations()
    {
        AssertThrowsAsyncDoesNotPostContinuations(action => Assert.ThrowsAsync<InvalidOperationException>(action, "message"));
        AssertThrowsAsyncDoesNotPostContinuations(action => Assert.ThrowsAsync<InvalidOperationException>(action, _ => "message"));
        AssertThrowsAsyncDoesNotPostContinuations(action => Assert.ThrowsExactlyAsync<InvalidOperationException>(action, "message"));
        AssertThrowsAsyncDoesNotPostContinuations(action => Assert.ThrowsExactlyAsync<InvalidOperationException>(action, _ => "message"));
    }

    public void Throws_WhenExpectedTypeIsNestedInGenericType_RendersFriendlyTypeName()
    {
        static void Action() => Assert.Throws<ThrowsTestGenericOuter<int>.NestedException>(() => throw new InvalidOperationException("oops"));
        Action action = Action;

        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().StartWith(
                "Assertion failed. Expected exception of type NestedException<Int32> (or derived) but caught InvalidOperationException.");
    }

    public void ContainsSingle_InterpolatedMessageWithEnumerableEmptiedAfterCounting_ThrowsInsteadOfReturningDefault()
    {
        int enumerations = 0;
        IEnumerable<string> collection = YieldOnFirstEnumerationOnly();
        int hole = 1;

        Action action = () => Assert.ContainsSingle(collection, $"message {hole}");

        action.Should().Throw<InvalidOperationException>();
        enumerations.Should().Be(2);

        IEnumerable<string> YieldOnFirstEnumerationOnly()
        {
            if (enumerations++ == 0)
            {
                yield return "item";
            }
        }
    }

    private static void AssertThrowsAsyncDoesNotPostContinuations(Func<Func<Task>, Task<InvalidOperationException>> throwsAsync)
    {
        SynchronizationContext? originalContext = SynchronizationContext.Current;
        var context = new PostCountingSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            var completion = new TaskCompletionSource<object?>();
            var expected = new InvalidOperationException();
            Task<InvalidOperationException> result = throwsAsync(() => completion.Task);

            result.IsCompleted.Should().BeFalse();
            // Complete from a thread without the context so a captured context cannot be satisfied by inlining.
            var completingThread = new Thread(() => completion.SetException(expected));
            completingThread.Start();
            completingThread.Join();

            // A continuation that captured the context is posted to it and never runs, so wait for whichever happens first.
            int completedIndex = Task.WaitAny([result, context.FirstPost], TimeSpan.FromSeconds(30));

            completedIndex.Should().Be(0);
            context.PostCount.Should().Be(0);
            result.Result.Should().BeSameAs(expected);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(originalContext);
        }
    }

    private sealed class PostCountingSynchronizationContext : SynchronizationContext
    {
        private readonly TaskCompletionSource<object?> _firstPost = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _postCount;

        public int PostCount => Volatile.Read(ref _postCount);

        public Task FirstPost => _firstPost.Task;

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _postCount);
            _firstPost.TrySetResult(null);
        }
    }
}

internal static class ThrowsTestGenericOuter<T>
{
    internal sealed class NestedException : Exception
    {
    }
}
