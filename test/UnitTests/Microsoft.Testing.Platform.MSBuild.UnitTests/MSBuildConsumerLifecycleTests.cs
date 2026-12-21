// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.MSBuild;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Services;

using Moq;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class MSBuildConsumerLifecycleTests
{
    [TestMethod]
    public async Task OnTestSessionFinishingAsync_WithoutStartingSession_RejectsInvalidLifecycle()
    {
        MSBuildConsumer consumer = new(Mock.Of<IServiceProvider>(), Mock.Of<ICommandLineOptions>());

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => consumer.OnTestSessionFinishingAsync(Mock.Of<ITestSessionContext>()));
    }
}
