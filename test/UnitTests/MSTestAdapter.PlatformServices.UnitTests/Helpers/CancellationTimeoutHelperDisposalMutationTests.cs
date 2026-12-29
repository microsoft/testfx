// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Execution;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Helpers;

public sealed class CancellationTimeoutHelperDisposalMutationTests : TestContainer
{
    public async Task TimeoutSourceHandedToTheActionIsDisposedAfterACompletedRun()
    {
        using CancellationTokenSource outerCancellationTokenSource = new();
        CancellationTokenSource? capturedTimeoutSource = null;

        string result = await CancellationTimeoutHelper.RunWithCooperativeCancellationAsync(
            timeoutSource =>
            {
                capturedTimeoutSource = timeoutSource;
                return Completed("passed");
            },
            outerCancellationTokenSource,
            timeout: 30_000,
            _ => "failure");

        result.Should().Be("passed");
        Action readToken = () => _ = capturedTimeoutSource!.Token;
        readToken.Should().Throw<ObjectDisposedException>();
        outerCancellationTokenSource.IsCancellationRequested.Should().BeFalse();
    }

    private static async SynchronizationContextPreservingTask<string> Completed(string value)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        return value;
    }
}
