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

    public void LimitIsAtLeastOne()
    {
        new AdaptiveConcurrencyLimiter(0).Limit.Should().Be(1);

        var limiter = new AdaptiveConcurrencyLimiter(4);
        limiter.SetLimit(-3);
        limiter.Limit.Should().Be(1);
    }
}
