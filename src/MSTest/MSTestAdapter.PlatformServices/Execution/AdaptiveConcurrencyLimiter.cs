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
        lock (_lock)
        {
            _inUse--;
            GrantWaitersLocked();
        }
    }

    public void SetLimit(int limit)
    {
        lock (_lock)
        {
            _limit = Math.Max(1, limit);
            GrantWaitersLocked();
        }
    }

    private static async Task AwaitAndUnregisterAsync(TaskCompletionSource<bool> waiter, CancellationTokenRegistration registration)
    {
        try
        {
            await waiter.Task.ConfigureAwait(false);
        }
        finally
        {
#pragma warning disable VSTHRD103 // Dispose synchronously blocks - DisposeAsync is not available on all target frameworks of this project.
            registration.Dispose();
#pragma warning restore VSTHRD103
        }
    }

    private void GrantWaitersLocked()
    {
        while (_inUse < _limit && _waiters.Count > 0)
        {
            // Completing the waiter under the lock makes the grant atomic with the slot reservation: if a racing
            // cancellation already completed it, TrySetResult fails and no slot is consumed. Continuations run
            // asynchronously, so no user code executes while the lock is held.
            if (_waiters.Dequeue().TrySetResult(true))
            {
                _inUse++;
            }
        }
    }
}
