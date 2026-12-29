// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using TestFramework.ForTestingMSTest;

#pragma warning disable MSTESTEXP // Programmatic test-filter API is experimental; exercised here under test.

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests.Filtering;

public sealed class TestFilterContextTests : TestContainer
{
    public void NewContext_UsesEmptyStringsForNonNullableIdentityProperties()
    {
        var context = new TestFilterContext();

        context.FullyQualifiedName.Should().BeEmpty();
        context.DisplayName.Should().BeEmpty();
        context.MethodName.Should().BeEmpty();
        context.Source.Should().BeEmpty();
    }
}
