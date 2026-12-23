// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public class AdaptiveConcurrencyLimiterTests : TestContainer
{
    public async Task AdmitsUpToTheLimitAndQueuesTheRestInOrder()
    {
        var limiter = new AdaptiveConcurrencyLimiter(2);

        Task first = limiter.WaitAsync(CancellationToken.None);
        Task second = limiter.WaitAsync(CancellationToken.None);
        Task third = limiter.WaitAsync(CancellationToken.None);
        Task fourth = limiter.WaitAsync(CancellationToken.None);

        first.IsCompleted.Should().BeTrue();
        second.IsCompleted.Should().BeTrue();
        third.IsCompleted.Should().BeFalse();
        fourth.IsCompleted.Should().BeFalse();
        limiter.InUse.Should().Be(2);

        limiter.Release();
        await third;
        fourth.IsCompleted.Should().BeFalse("only one slot was released");
        limiter.InUse.Should().Be(2);
    }

    public async Task LoweringTheLimitNeverInterruptsWorkThatAlreadyHoldsASlot()
    {
        var limiter = new AdaptiveConcurrencyLimiter(3);
        await limiter.WaitAsync(CancellationToken.None);
        await limiter.WaitAsync(CancellationToken.None);
        await limiter.WaitAsync(CancellationToken.None);

        limiter.SetLimit(1);

        // The three holders keep their slots; nothing new is admitted until they drop below the new limit.
        limiter.InUse.Should().Be(3);
        Task waiter = limiter.WaitAsync(CancellationToken.None);
        limiter.Release();
        limiter.Release();
        waiter.IsCompleted.Should().BeFalse("one holder is still running, which already fills the lowered limit");

        limiter.Release();
        await waiter;
        limiter.InUse.Should().Be(1);
    }

    public async Task RaisingTheLimitAdmitsQueuedWaitersImmediately()
    {
        var limiter = new AdaptiveConcurrencyLimiter(1);
        await limiter.WaitAsync(CancellationToken.None);
        Task second = limiter.WaitAsync(CancellationToken.None);
        Task third = limiter.WaitAsync(CancellationToken.None);

        limiter.SetLimit(3);

        await second;
        await third;
        limiter.InUse.Should().Be(3);
        limiter.Limit.Should().Be(3);
    }

    public async Task CanceledWaiterDoesNotLeakASlot()
    {
        var limiter = new AdaptiveConcurrencyLimiter(1);
        await limiter.WaitAsync(CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        Task canceled = limiter.WaitAsync(cancellation.Token);
        Task next = limiter.WaitAsync(CancellationToken.None);

        cancellation.Cancel();
        Func<Task> act = () => canceled;
        await act.Should().ThrowAsync<OperationCanceledException>();

        limiter.Release();
        await next;
        limiter.InUse.Should().Be(1, "the canceled waiter must not have consumed the released slot");
    }

    public async Task CancellationRacingWithReleaseNeverLeaksASlot()
    {
        for (int iteration = 0; iteration < 5_000; iteration++)
        {
            var limiter = new AdaptiveConcurrencyLimiter(1);
            await limiter.WaitAsync(CancellationToken.None);
            using var cancellation = new CancellationTokenSource();
            Task waiter = limiter.WaitAsync(cancellation.Token);

            using var start = new Barrier(2);
            var release = Task.Run(() =>
            {
                start.SignalAndWait();
                limiter.Release();
            });
            var cancel = Task.Run(() =>
            {
                start.SignalAndWait();
                cancellation.Cancel();
            });
            await Task.WhenAll(release, cancel);

            try
            {
                await waiter;

                // The waiter won the race and owns the slot.
                limiter.Release();
            }
            catch (OperationCanceledException)
            {
                // The cancellation won the race; the waiter must not own a slot.
            }

            limiter.InUse.Should().Be(0, $"every slot was released (iteration {iteration})");
            Task fresh = limiter.WaitAsync(CancellationToken.None);
            fresh.IsCompleted.Should().BeTrue($"no holder remains, so a new waiter must be admitted immediately (iteration {iteration})");
        }
    }

    public void LimitIsAtLeastOne()
    {
        new AdaptiveConcurrencyLimiter(0).Limit.Should().Be(1);

        var limiter = new AdaptiveConcurrencyLimiter(4);
        limiter.SetLimit(-3);
        limiter.Limit.Should().Be(1);
    }
}
