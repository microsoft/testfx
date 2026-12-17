// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Builder;

using Moq;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class AppInsightsTelemetryProviderExtensionsTests
{
    [TestMethod]
    public void AddAppInsightsTelemetryProvider_WithNonTestApplicationBuilder_ThrowsArgumentException()
    {
        ITestApplicationBuilder builder = new Mock<ITestApplicationBuilder>().Object;

        Assert.ThrowsExactly<ArgumentException>(builder.AddAppInsightsTelemetryProvider);
    }

    [TestMethod]
    public void AddAppInsightsTelemetryProvider_WithNullBuilder_IsRejectedAsInvalidBuilder()
    {
        ITestApplicationBuilder builder = null!;

        // Null does not match TestApplicationBuilder, so it follows the invalid-builder path.
        Assert.ThrowsExactly<ArgumentException>(builder.AddAppInsightsTelemetryProvider);
    }
}
