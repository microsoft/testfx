// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests.Attributes;

/// <summary>
/// A synchronization context that records posted work but never runs it, so a continuation that captured it stays pending.
/// </summary>
internal sealed class PostRecordingSynchronizationContext : SynchronizationContext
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

    /// <summary>
    /// Starts <paramref name="start"/> under a non-pumping context, completes its pending operation from a thread without
    /// that context, and asserts that the returned task completes without posting any continuation to the context.
    /// </summary>
    public static TResult CompleteWithoutPumping<TResult>(Func<Task<TResult>> start, Action completePendingOperation)
    {
        SynchronizationContext? originalContext = Current;
        var context = new PostRecordingSynchronizationContext();
        SetSynchronizationContext(context);
        try
        {
            Task<TResult> result = start();

            result.IsCompleted.Should().BeFalse();
            // Complete from a thread without the context so a captured context cannot be satisfied by inlining.
            var completingThread = new Thread(() => completePendingOperation());
            completingThread.Start();
            completingThread.Join();

            // A continuation that captured the context is posted to it and never runs, so wait for whichever happens first.
            int completedIndex = Task.WaitAny([result, context.FirstPost], TimeSpan.FromSeconds(30));

            completedIndex.Should().Be(0);
            context.PostCount.Should().Be(0);
            return result.Result;
        }
        finally
        {
            SetSynchronizationContext(originalContext);
        }
    }
}
