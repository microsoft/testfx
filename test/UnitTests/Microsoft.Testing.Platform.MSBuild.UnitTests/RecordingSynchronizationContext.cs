// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

internal sealed class RecordingSynchronizationContext : SynchronizationContext
{
    private int _postCount;

    public int PostCount => Volatile.Read(ref _postCount);

    public Task Start(Func<Task> operation)
    {
        SynchronizationContext? previous = Current;
        try
        {
            SetSynchronizationContext(this);
            return operation();
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        Interlocked.Increment(ref _postCount);
        ThreadPool.QueueUserWorkItem(d.Invoke, state, preferLocal: false);
    }
}
