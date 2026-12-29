// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Deployment;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Utilities;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.Utilities;

public sealed class DeploymentItemUtilityNullClassItemsMutationTests : TestContainer
{
    public void GetDeploymentItems_WithNullClassItems_ReturnsMethodItemsInOrder()
    {
        KeyValuePair<string, string>[] expected =
        [
            new("first.txt", "method-output"),
            new("second.txt", "method-output"),
        ];
        MethodInfo method = typeof(DeploymentItemUtilityNullClassItemsMutationTests).GetMethod(nameof(GetDeploymentItems_WithNullClassItems_ReturnsMethodItemsInOrder))!;
        var reflectionOperations = new Mock<IReflectionOperations>();
        reflectionOperations
            .Setup(operations => operations.GetAttributes<DeploymentItemAttribute>(method))
            .Returns(expected.Select(static item => new DeploymentItemAttribute(item.Key, item.Value)));
        var utility = new DeploymentItemUtility(reflectionOperations.Object);

        KeyValuePair<string, string>[]? actual = utility.GetDeploymentItems(method, null!, []);

        actual.Should().Equal(expected);
    }
}
