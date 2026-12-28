// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Extensions;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using TestFramework.ForTestingMSTest;

using FrameworkTestResult = Microsoft.VisualStudio.TestTools.UnitTesting.TestResult;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests;

public sealed class VSTestTestCaseProjectionTests : TestContainer
{
    public void VSTestMetadataPreservesAdapterPropertyIdsAndCategoryTraits()
    {
        AdapterTestProperties.ParameterTypesProperty.Id.Should().Be("MSTest.ParameterTypes");
        AdapterTestProperties.ParameterTypesProperty.Label.Should().Be("ParameterTypes");
        AdapterTestProperties.TestCaseIndexProperty.Id.Should().Be("MSTest.TestCaseIndex");
        AdapterTestProperties.TestCaseIndexProperty.Label.Should().Be("TestCaseIndex");
        AdapterTestProperties.TestDynamicDataTypeProperty.Id.Should().Be("MSTest.DynamicDataType");
        AdapterTestProperties.TestDynamicDataTypeProperty.Label.Should().Be("DynamicDataType");
#pragma warning disable CS0618 // The VSTest trait flag is part of the legacy test-category registration.
        AdapterTestProperties.TestCategoryProperty.Attributes.Should().Be(TestPropertyAttributes.Hidden | TestPropertyAttributes.Trait);
#pragma warning restore CS0618
    }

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

    public void DiscoveryProjectionRoundTripsOverloadAndDataRowMetadata()
    {
        string[] hierarchy = ["namespace", "container", "group", "case"];
        var method = new TestMethod("TestRow(System.Int32)", hierarchy, "TestRow", "Example.TestClass", "Tests.dll", "Test row", "System.Int32")
        {
            DataType = DynamicDataType.ITestDataSource,
            SerializedData = ["serialized row"],
            TestCaseIndex = 2,
        };
        var discovered = new UnitTestElement(method)
        {
            DeclaringFilePath = "TestClass.cs",
            DeclaringLineNumber = 42,
            UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Fold,
        };

        var hostCase = discovered.ToTestCase();
        hostCase.LocalExtensionData = null;
        UnitTestElement received = hostCase.ToUnitTestElementWithUpdatedSource("Tests.dll");

        hostCase.CodeFilePath.Should().Be("TestClass.cs");
        hostCase.LineNumber.Should().Be(42);
        received.TestMethod.ParameterTypes.Should().Be("System.Int32");
        received.TestMethod.Hierarchy.Should().Equal(hierarchy);
        received.TestMethod.SerializedData.Should().Equal("serialized row");
        received.UnfoldingStrategy.Should().Be(TestDataSourceUnfoldingStrategy.Fold);
    }

    public void DiscoveryProjectionOmitsEmptyHierarchyAndUsesUnknownLineNumber()
    {
        var element = new UnitTestElement(new TestMethod(null, [], "Test", "Example.TestClass", "Tests.dll", null, null));

        var hostCase = element.ToTestCase();

        hostCase.GetHierarchy().Should().BeNull();
        hostCase.LineNumber.Should().Be(-1);
    }

    public void ExecutionProjectionPrefersManagedTypeWhenNeitherClassMatchesTheFullyQualifiedName()
    {
        const string fullyQualifiedName = "Reported.Type.Test";
        const string managedTypeName = "Managed.Type";
        var hostCase = new TestCase(fullyQualifiedName, EngineConstants.ExecutorUri, "Tests.dll");
        hostCase.SetPropertyValue(TestCaseExtensions.ManagedTypeProperty, managedTypeName);
        hostCase.SetPropertyValue(AdapterTestProperties.TestClassNameProperty, "Legacy.Type");

        UnitTestElement received = hostCase.ToUnitTestElementWithUpdatedSource("Tests.dll");

        received.TestMethod.FullClassName.Should().Be(managedTypeName);
        received.TestMethod.Name.Should().Be(fullyQualifiedName);
    }

    public void ExecutionProjectionPrefersMatchingClassNamesOverUnmatchedMetadata()
    {
        const string fullyQualifiedName = "Reported.Type.Test";
        foreach ((string managedName, string legacyName) in new[]
        {
            ("Reported.Type", "Reported"),
            ("Unmatched.Type", "Reported.Type"),
            ("Reported.Type", "Unmatched.Type"),
        })
        {
            var hostCase = new TestCase(fullyQualifiedName, EngineConstants.ExecutorUri, "Tests.dll");
            hostCase.SetPropertyValue(TestCaseExtensions.ManagedTypeProperty, managedName);
            hostCase.SetPropertyValue(AdapterTestProperties.TestClassNameProperty, legacyName);
            UnitTestElement received = hostCase.ToUnitTestElementWithUpdatedSource(hostCase.Source);
            received.TestMethod.FullClassName.Should().Be("Reported.Type");
            received.TestMethod.Name.Should().Be("Test");
        }
    }

    public void ExecutionProjectionOnlyClonesCachedElementsWhenTheSourceChanges()
    {
        var element = new UnitTestElement(new TestMethod("Test", "Example.TestClass", "Tests.dll", "Test"));
        var hostCase = element.ToTestCase();

        hostCase.ToUnitTestElementWithUpdatedSource(hostCase.Source).Should().BeSameAs(element);
        UnitTestElement relocated = hostCase.ToUnitTestElementWithUpdatedSource("deployed.dll");
        relocated.Should().NotBeSameAs(element);
        relocated.TestMethod.AssemblyName.Should().Be("deployed.dll");
        element.TestMethod.AssemblyName.Should().Be("Tests.dll");
    }

    public void ExecutionProjectionOmitsEmptyOptionalMetadata()
    {
        var hostCase = new TestCase("Example.TestClass.Test", EngineConstants.ExecutorUri, "Tests.dll");
        hostCase.SetPropertyValue(AdapterTestProperties.TestClassNameProperty, "Example.TestClass");
        hostCase.SetPropertyValue(AdapterTestProperties.WorkItemIdsProperty, Array.Empty<string>());
        hostCase.SetPropertyValue(AdapterTestProperties.DeploymentItemsProperty, Array.Empty<KeyValuePair<string, string>>());
        hostCase.SetPropertyValue(AdapterTestProperties.ResourceLocksProperty, Array.Empty<string>());
        hostCase.SetPropertyValue(AdapterTestProperties.DependenciesProperty, Array.Empty<string>());

        UnitTestElement received = hostCase.ToUnitTestElementWithUpdatedSource(hostCase.Source);
        received.WorkItemIds.Should().BeNull();
        received.DeploymentItems.Should().BeNull();
        received.ResourceLocks.Should().BeNull();
        received.Dependencies.Should().BeNull();
        received.DoNotParallelize.Should().BeFalse();
    }

    public void OverloadedDataRowsKeepTheirStableIdsAcrossSourceRelocation()
    {
        AssertStableId("System.Int32", "17a9d5e7-f8bd-84c1-8ed2-818823598d7a");
        AssertStableId("System.String", "1c8e2f17-3836-8bf8-a301-73cba9fce98e");

        static void AssertStableId(string parameterTypes, string expectedId)
        {
            foreach (string source in new[] { "Tests.dll", Path.Combine("deployment", "Tests.dll") })
            {
                var method = new TestMethod(null, null, "TestRow", "Example.TestClass", source, null, parameterTypes)
                {
                    DataType = DynamicDataType.ITestDataSource,
                    SerializedData = [],
                    TestCaseIndex = 2,
                };
                var element = new UnitTestElement(method);

                element.ToTestCase().Id.Should().Be(Guid.Parse(expectedId));
                element.GetTestId().Should().Be(Guid.Parse(expectedId));
            }
        }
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

    public void ResultProjectionPrefersTheExceptionAndFallsBackToTheIgnoreReason()
    {
        var element = new UnitTestElement(new TestMethod("Test", "Example.TestClass", "Tests.dll", "Test"));
        var hostCase = element.ToTestCase();
        var settings = new MSTestSettings();
        var failed = new FrameworkTestResult
        {
            Outcome = UnitTestOutcome.Failed,
            ExceptionMessage = "Test threw",
            IgnoreReason = "Fallback reason",
        };
        var ignored = new FrameworkTestResult
        {
            Outcome = UnitTestOutcome.Ignored,
            IgnoreReason = "Unavailable on this host",
            ResultFiles = [],
        };

        var failedResult = failed.ToTestResult(hostCase, default, default, "test-host", settings);
        var ignoredResult = ignored.ToTestResult(hostCase, default, default, "test-host", settings);

        failedResult.ErrorMessage.Should().Be("Test threw");
        ignoredResult.ErrorMessage.Should().Be("Unavailable on this host");
        ignoredResult.Attachments.Should().BeEmpty();
    }
}
