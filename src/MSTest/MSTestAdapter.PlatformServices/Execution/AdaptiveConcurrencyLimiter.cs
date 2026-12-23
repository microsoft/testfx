// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

/// <summary>
/// An asynchronous counting gate whose capacity can change while it is in use. Lowering the limit never interrupts
/// work that already holds a slot; it only delays new admissions until enough holders have released.
/// </summary>
internal sealed class AdaptiveConcurrencyLimiter
{
#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif
    private readonly Queue<TaskCompletionSource<bool>> _waiters = new();
    private int _limit;
    private int _inUse;

    public AdaptiveConcurrencyLimiter(int limit)
        => _limit = Math.Max(1, limit);

    public int Limit
    {
        get
        {
            lock (_lock)
            {
                return _limit;
            }
        }
    }

    public int InUse
    {
        get
        {
            lock (_lock)
            {
                return _inUse;
            }
        }
    }

    public Task WaitAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource<bool> waiter;
        lock (_lock)
        {
            if (_inUse < _limit && _waiters.Count == 0)
            {
                _inUse++;
                return Task.CompletedTask;
            }

            waiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiters.Enqueue(waiter);
        }

        if (!cancellationToken.CanBeCanceled)
        {
            return waiter.Task;
        }

        CancellationTokenRegistration registration = cancellationToken.Register(
            static state => ((TaskCompletionSource<bool>)state!).TrySetCanceled(),
            waiter);
        return AwaitAndUnregisterAsync(waiter, registration);
    }

    public void Release()
    {
        List<TaskCompletionSource<bool>>? toGrant;
        lock (_lock)
        {
            _inUse--;
            toGrant = DequeueGrantsLocked();
        }

        Grant(toGrant);
    }

    public void SetLimit(int limit)
    {
        List<TaskCompletionSource<bool>>? toGrant;
        lock (_lock)
        {
            _limit = Math.Max(1, limit);
            toGrant = DequeueGrantsLocked();
        }

        Grant(toGrant);
    }

    private static void Grant(List<TaskCompletionSource<bool>>? toGrant)
    {
        if (toGrant is null)
        {
            return;
        }

        foreach (TaskCompletionSource<bool> waiter in toGrant)
        {
            waiter.TrySetResult(true);
        }
    }

    private async Task AwaitAndUnregisterAsync(TaskCompletionSource<bool> waiter, CancellationTokenRegistration registration)
    {
        try
        {
            await waiter.Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            lock (_lock)
            {
                // A waiter canceled after it was granted a slot still owns that slot: give it back.
                if (!waiter.Task.IsCanceled)
                {
                    _inUse--;
                }
            }

            throw;
        }
        finally
        {
#pragma warning disable VSTHRD103 // Dispose synchronously blocks - DisposeAsync is not available on all target frameworks of this project.
            registration.Dispose();
#pragma warning restore VSTHRD103
        }
    }

    private List<TaskCompletionSource<bool>>? DequeueGrantsLocked()
    {
        List<TaskCompletionSource<bool>>? toGrant = null;
        while (_inUse < _limit && _waiters.Count > 0)
        {
            TaskCompletionSource<bool> waiter = _waiters.Dequeue();
            if (waiter.Task.IsCompleted)
            {
                // Canceled while queued.
                continue;
            }

            _inUse++;
            (toGrant ??= []).Add(waiter);
        }

        return toGrant;
    }
}
