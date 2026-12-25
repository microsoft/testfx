// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests.Attributes;

public class DescriptionAttributeTests : TestContainer
{
    public void DescriptionIsExposedAsDescriptionTestProperty()
    {
        var attribute = new DescriptionAttribute("checks the thing");

        attribute.Name.Should().Be("Description");
        attribute.Value.Should().Be("checks the thing");
        attribute.Description.Should().Be("checks the thing");
    }

    public void NullDescriptionBecomesEmptyString()
    {
        var attribute = new DescriptionAttribute(null);

        attribute.Value.Should().BeEmpty();
        attribute.Description.Should().BeEmpty();
    }
}
