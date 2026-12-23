// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Extensions;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;

using TestFramework.ForTestingMSTest;

using FrameworkTestResult = Microsoft.VisualStudio.TestTools.UnitTesting.TestResult;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests;

public sealed class VSTestTestCaseProjectionTests : TestContainer
{
    public void DiscoveryProjectionPreservesNonParallelExecutionAndRowIgnoreReason()
    {
        var method = new TestMethod("TestRow", "Example.TestClass", "Tests.dll", "Test row")
        {
            DataType = DynamicDataType.ITestDataSource,
            SerializedData = [],
            TestCaseIndex = 2,
            TestDataSourceIgnoreMessage = "Unavailable on this host",
        };
        var discovered = new UnitTestElement(method) { DoNotParallelize = true };

        var hostCase = discovered.ToTestCase();
        hostCase.LocalExtensionData = null;
        UnitTestElement received = hostCase.ToUnitTestElementWithUpdatedSource("Tests.dll");

        received.DoNotParallelize.Should().BeTrue();
        received.TestMethod.DataType.Should().Be(DynamicDataType.ITestDataSource);
        received.TestMethod.TestCaseIndex.Should().Be(2);
        received.TestMethod.TestDataSourceIgnoreMessage.Should().Be("Unavailable on this host");
    }

    public void ResultProjectionUsesAssociatedRowRatherThanInvokingTestCase()
    {
        var invokingTest = new UnitTestElement(new TestMethod("TestRows", "Example.TestClass", "Tests.dll", "Test rows"));
        var associatedRow = new UnitTestElement(new TestMethod("TestRow", "Example.TestClass", "Tests.dll", "Test row"));
        var result = new FrameworkTestResult { AssociatedUnitTestElement = associatedRow };

        var projected = result.ToTestResult(invokingTest.ToTestCase(), default, default, "test-host", new MSTestSettings());

        projected.TestCase.FullyQualifiedName.Should().Be("Example.TestClass.TestRow");
        projected.TestCase.DisplayName.Should().Be("Test row");
    }
}
