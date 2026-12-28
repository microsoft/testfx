// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.Telemetry;
using Microsoft.Testing.Platform.TestHost;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Extensions;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using TestFramework.ForTestingMSTest;

using FrameworkTestResult = Microsoft.VisualStudio.TestTools.UnitTesting.TestResult;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests;

/// <summary>
/// Unit tests for <see cref="MSTestTestNodeConverter"/> and the Microsoft.Testing.Platform-native
/// discovery/result seams (<see cref="MtpUnitTestElementSink"/>, <see cref="MtpTestResultRecorder"/>).
/// </summary>
public sealed class MSTestTestNodeConverterTests : TestContainer
{
    private static UnitTestElement CreateElement(string? managedMethodName = "MyMethod", string fullClassName = "MyNamespace.MyClass", string name = "MyMethod")
    {
        var testMethod = new TestMethod(managedMethodName, hierarchyValues: null, name, fullClassName, "MyAssembly.dll", displayName: null, parameterTypes: null);
        return new UnitTestElement(testMethod);
    }

    // --- Discovery node ---------------------------------------------------------------------------------------
    public void ToDiscoveredTestNode_SetsUidDisplayNameAndDiscoveredState()
    {
        UnitTestElement element = CreateElement();

        TestNode node = MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: false);

        node.Uid.Value.Should().Be(element.GetTestId().ToString());
        node.DisplayName.Should().Be("MyMethod");
        node.Properties.Any<DiscoveredTestNodeStateProperty>().Should().BeTrue();
        node.Properties.Any<InProgressTestNodeStateProperty>().Should().BeFalse();
    }

    public void ToDiscoveredTestNode_UsesExplicitDisplayName_WhenProvided()
    {
        var testMethod = new TestMethod("MyMethod", hierarchyValues: null, "MyMethod", "MyNamespace.MyClass", "MyAssembly.dll", displayName: "Friendly name", parameterTypes: null);
        var element = new UnitTestElement(testMethod);

        TestNode node = MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: false);

        node.DisplayName.Should().Be("Friendly name");
    }

    public void ToInProgressTestNode_AddsInProgressState()
    {
        TestNode node = MSTestTestNodeConverter.ToInProgressTestNode(CreateElement(), isTrxEnabled: false);

        node.Properties.Any<InProgressTestNodeStateProperty>().Should().BeTrue();
    }

    public void ToInProgressTestNode_AddsTestMethodIdentifier_FromManagedNames()
    {
        // In-progress nodes must carry TestMethodIdentifierProperty: it is consumed by
        // OpenTelemetryResultHandler.NotifyInProgress (test.method/class/namespace/assembly tags) and by the
        // slow-test reporters via TestNodeIdentity, which otherwise fall back to the display name.
        TestNode node = MSTestTestNodeConverter.ToInProgressTestNode(CreateElement(), isTrxEnabled: false);

        node.Properties.Any<TestMethodIdentifierProperty>().Should().BeTrue();
    }

    public void ToDiscoveredTestNode_AddsTestMethodIdentifier_FromManagedNames()
    {
        TestNode node = MSTestTestNodeConverter.ToDiscoveredTestNode(CreateElement(), isTrxEnabled: false);

        TestMethodIdentifierProperty? identifier = node.Properties.SingleOrDefault<TestMethodIdentifierProperty>();
        identifier.Should().NotBeNull();
        identifier!.Namespace.Should().Be("MyNamespace");
        identifier.TypeName.Should().Be("MyClass");
        identifier.MethodName.Should().Be("MyMethod");
        identifier.AssemblyFullName.Should().BeEmpty();
        identifier.ReturnTypeFullName.Should().BeEmpty();
    }

    public void ToDiscoveredTestNode_DoesNotAddTestMethodIdentifier_WhenNoManagedMethodName()
    {
        UnitTestElement element = CreateElement(managedMethodName: null);

        TestNode node = MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: false);

        node.Properties.Any<TestMethodIdentifierProperty>().Should().BeFalse();
    }

    public void ToDiscoveredTestNode_PreservesTypeNameInGlobalNamespace()
    {
        TestNode node = MSTestTestNodeConverter.ToDiscoveredTestNode(CreateElement(fullClassName: "GlobalTests"), isTrxEnabled: false);

        TestMethodIdentifierProperty? identifier = node.Properties.SingleOrDefault<TestMethodIdentifierProperty>();
        identifier.Should().NotBeNull();
        identifier!.Namespace.Should().BeEmpty();
        identifier.TypeName.Should().Be("GlobalTests");
        identifier.MethodName.Should().Be("MyMethod");
    }

    public void ToDiscoveredTestNode_SeparatesASingleCharacterNamespaceFromTheTypeName()
    {
        TestNode node = MSTestTestNodeConverter.ToDiscoveredTestNode(
            CreateElement(fullClassName: "N.GlobalTests"), isTrxEnabled: false);

        TestMethodIdentifierProperty identifier = node.Properties.Single<TestMethodIdentifierProperty>();
        identifier.Namespace.Should().Be("N");
        identifier.TypeName.Should().Be("GlobalTests");
    }

    public void ToDiscoveredTestNode_DoesNotAddTestMethodIdentifier_WhenManagedTypeNameIsEmpty()
    {
        // ManagedTypeName is derived from FullClassName, so an empty class name leaves no usable type identity.
        UnitTestElement element = CreateElement(fullClassName: string.Empty);

        TestNode node = MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: false);

        node.Properties.Any<TestMethodIdentifierProperty>().Should().BeFalse();
    }

    public void ToDiscoveredTestNode_RejectsMalformedManagedNameOnEveryConversion()
    {
        UnitTestElement element = CreateElement(managedMethodName: "MyMethod(System.Int32");

        Action convert = () => MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: false);

        convert.Should().Throw<InvalidManagedNameException>();
        convert.Should().Throw<InvalidManagedNameException>();
    }

    public void ToDiscoveredTestNode_AddsFileLocation_WhenDeclaringFileKnown()
    {
        UnitTestElement element = CreateElement();
        element.DeclaringFilePath = "C:\\src\\MyClass.cs";
        element.DeclaringLineNumber = 42;

        TestNode node = MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: false);

        TestFileLocationProperty? location = node.Properties.SingleOrDefault<TestFileLocationProperty>();
        location.Should().NotBeNull();
        location!.FilePath.Should().Be("C:\\src\\MyClass.cs");
        location.LineSpan.Start.Line.Should().Be(42);
        location.LineSpan.Start.Column.Should().Be(-1);
        location.LineSpan.End.Should().Be(location.LineSpan.Start);
    }

    public void ToDiscoveredTestNode_UsesUnknownCoordinatesWhenOnlyFilePathIsKnown()
    {
        UnitTestElement element = CreateElement();
        element.DeclaringFilePath = "MyClass.cs";

        TestNode node = MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: false);

        TestFileLocationProperty location = node.Properties.Single<TestFileLocationProperty>();
        location.FilePath.Should().Be("MyClass.cs");
        location.LineSpan.Start.Line.Should().Be(-1);
        location.LineSpan.Start.Column.Should().Be(-1);
        location.LineSpan.End.Should().Be(location.LineSpan.Start);
    }

    public void ToDiscoveredTestNode_DoesNotAddFileLocation_WhenDeclaringFileUnknown()
    {
        TestNode node = MSTestTestNodeConverter.ToDiscoveredTestNode(CreateElement(), isTrxEnabled: false);

        node.Properties.Any<TestFileLocationProperty>().Should().BeFalse();
    }

    public void ToDiscoveredTestNode_AddsCategoriesAndTraitsAsMetadata()
    {
        UnitTestElement element = CreateElement();
        element.TestCategory = ["CategoryA", "CategoryB"];
        element.Traits = [new TestTrait("Owner", "Alice")];

        TestNode node = MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: false);

        TestMetadataProperty[] metadata = node.Properties.OfType<TestMetadataProperty>();
        metadata.Should().Contain(p => p.Key == "CategoryA" && p.Value == string.Empty);
        metadata.Should().Contain(p => p.Key == "CategoryB" && p.Value == string.Empty);
        metadata.Should().Contain(p => p.Key == "Owner" && p.Value == "Alice");
    }

    public void ToDiscoveredTestNode_PreservesDuplicateMetadataAndPropertyOrder()
    {
        UnitTestElement element = CreateElement();
        element.TestCategory = ["A", "B", "A"];
        element.Traits = [new TestTrait("Owner", "first"), new TestTrait("Owner", "second")];

        TestNode node = MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: true);

        node.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxCategoriesProperty>()
            .Categories.Should().Equal("A", "B", "A");
        node.Properties.OfType<TestMetadataProperty>()
            .Select(property => (property.Key, property.Value))
            .Should().Equal(("Owner", "second"), ("Owner", "first"), ("A", string.Empty), ("B", string.Empty), ("A", string.Empty));
    }

    public void ToDiscoveredTestNode_AddsTrxCategories_OnlyWhenTrxEnabled()
    {
        UnitTestElement element = CreateElement();
        element.TestCategory = ["CategoryA"];

        MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: false)
            .Properties.Any<Testing.Extensions.TrxReport.Abstractions.TrxCategoriesProperty>().Should().BeFalse();

        MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: true)
            .Properties.Any<Testing.Extensions.TrxReport.Abstractions.TrxCategoriesProperty>().Should().BeTrue();
    }

    public void ToDiscoveredTestNode_AddsTrxWorkItems_OnlyWhenTrxEnabled()
    {
        UnitTestElement element = CreateElement();
        element.WorkItemIds = ["123", "456"];

        MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: false)
            .Properties.Any<Testing.Extensions.TrxReport.Abstractions.TrxWorkItemsProperty>().Should().BeFalse();

        Testing.Extensions.TrxReport.Abstractions.TrxWorkItemsProperty property = MSTestTestNodeConverter
            .ToDiscoveredTestNode(element, isTrxEnabled: true)
            .Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxWorkItemsProperty>();
        property.WorkItemIds.Should().Equal("123", "456");
        property.WorkItemIds.Should().NotBeSameAs(element.WorkItemIds);
    }

    public void RepeatedConversions_ReuseImmutableBaseProperties_WithoutSharingNodesOrPropertyBags()
    {
        UnitTestElement element = CreateElement();
        element.DeclaringFilePath = "C:\\src\\MyClass.cs";
        element.DeclaringLineNumber = 42;
        element.TestCategory = ["CategoryA"];
        element.Traits = [new TestTrait("Owner", "Alice")];

        TestNode discovered = MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: false);
        TestNode inProgress = MSTestTestNodeConverter.ToInProgressTestNode(element, isTrxEnabled: false);
        TestNode result = MSTestTestNodeConverter.ToResultTestNode(
            element,
            new FrameworkTestResult { Outcome = UnitTestOutcome.Passed },
            DateTimeOffset.Now,
            DateTimeOffset.Now,
            isTrxEnabled: false,
            new MSTestSettings());

        discovered.Should().NotBeSameAs(inProgress);
        inProgress.Should().NotBeSameAs(result);
        discovered.Properties.Should().NotBeSameAs(inProgress.Properties);
        inProgress.Properties.Should().NotBeSameAs(result.Properties);

        inProgress.Uid.Should().BeSameAs(discovered.Uid);
        result.Uid.Should().BeSameAs(discovered.Uid);
        inProgress.Properties.Single<TestFileLocationProperty>().Should().BeSameAs(discovered.Properties.Single<TestFileLocationProperty>());
        result.Properties.Single<TestFileLocationProperty>().Should().BeSameAs(discovered.Properties.Single<TestFileLocationProperty>());
        TestMetadataProperty[] discoveredMetadata = discovered.Properties.OfType<TestMetadataProperty>();
        TestMetadataProperty[] inProgressMetadata = inProgress.Properties.OfType<TestMetadataProperty>();
        TestMetadataProperty[] resultMetadata = result.Properties.OfType<TestMetadataProperty>();
        inProgressMetadata.Should().BeEquivalentTo(discoveredMetadata);
        resultMetadata.Should().BeEquivalentTo(discoveredMetadata);
        foreach (TestMetadataProperty metadata in discoveredMetadata)
        {
            inProgressMetadata.Single(candidate => candidate.Equals(metadata)).Should().BeSameAs(metadata);
            resultMetadata.Single(candidate => candidate.Equals(metadata)).Should().BeSameAs(metadata);
        }

        inProgress.Properties.Single<TestMethodIdentifierProperty>().Should().BeSameAs(discovered.Properties.Single<TestMethodIdentifierProperty>());
        result.Properties.Single<TestMethodIdentifierProperty>().Should().BeSameAs(discovered.Properties.Single<TestMethodIdentifierProperty>());

        discovered.Properties.Add(new TestMetadataProperty("MessageOnly", "discovered"));
        inProgress.Properties.Any<TestMetadataProperty>().Should().BeTrue();
        inProgress.Properties.OfType<TestMetadataProperty>().Should().NotContain(p => p.Key == "MessageOnly");
    }

    public void TrxCategories_AreCopiedPerNode_AndCannotCrossMutate()
    {
        UnitTestElement element = CreateElement();
        element.TestCategory = ["CategoryA", "CategoryB"];
        element.Traits = [new TestTrait("Owner", "Alice")];

        TestNode first = MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: true);
        TestNode second = MSTestTestNodeConverter.ToInProgressTestNode(element, isTrxEnabled: true);

        Testing.Extensions.TrxReport.Abstractions.TrxCategoriesProperty firstCategories =
            first.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxCategoriesProperty>();
        Testing.Extensions.TrxReport.Abstractions.TrxCategoriesProperty secondCategories =
            second.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxCategoriesProperty>();

        firstCategories.Should().NotBeSameAs(secondCategories);
        firstCategories.Categories.Should().NotBeSameAs(secondCategories.Categories);
        firstCategories.Categories[0] = "Mutated";
        secondCategories.Categories.Should().Equal("CategoryA", "CategoryB");

        TestMetadataProperty[] firstMetadata = first.Properties.OfType<TestMetadataProperty>();
        TestMetadataProperty[] secondMetadata = second.Properties.OfType<TestMetadataProperty>();
        secondMetadata.Should().BeEquivalentTo(firstMetadata);
        foreach (TestMetadataProperty metadata in firstMetadata)
        {
            secondMetadata.Single(candidate => candidate.Equals(metadata)).Should().BeSameAs(metadata);
        }
    }

    public void TrxWorkItems_AreCopiedPerNode_AndCannotCrossMutate()
    {
        UnitTestElement element = CreateElement();
        element.WorkItemIds = ["123", "456"];

        TestNode first = MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: true);
        TestNode second = MSTestTestNodeConverter.ToInProgressTestNode(element, isTrxEnabled: true);

        Testing.Extensions.TrxReport.Abstractions.TrxWorkItemsProperty firstWorkItems =
            first.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxWorkItemsProperty>();
        Testing.Extensions.TrxReport.Abstractions.TrxWorkItemsProperty secondWorkItems =
            second.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxWorkItemsProperty>();

        firstWorkItems.Should().NotBeSameAs(secondWorkItems);
        firstWorkItems.WorkItemIds.Should().NotBeSameAs(secondWorkItems.WorkItemIds);
        firstWorkItems.WorkItemIds[0] = "Mutated";
        secondWorkItems.WorkItemIds.Should().Equal("123", "456");
    }

    public void ResultDisplayNameOverride_RemainsPerResult_WhileTrxDefinitionUsesTestDefinitionName()
    {
        UnitTestElement element = CreateElement();
        element.TestMethod.DisplayName = "Test definition";

        TestNode first = MSTestTestNodeConverter.ToResultTestNode(
            element,
            new FrameworkTestResult { Outcome = UnitTestOutcome.Passed, DisplayName = "Data row 1" },
            DateTimeOffset.Now,
            DateTimeOffset.Now,
            isTrxEnabled: true,
            new MSTestSettings());
        TestNode second = MSTestTestNodeConverter.ToResultTestNode(
            element,
            new FrameworkTestResult { Outcome = UnitTestOutcome.Passed, DisplayName = "Data row 2" },
            DateTimeOffset.Now,
            DateTimeOffset.Now,
            isTrxEnabled: true,
            new MSTestSettings());

        first.DisplayName.Should().Be("Data row 1");
        second.DisplayName.Should().Be("Data row 2");
        first.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxTestDefinitionName>().TestDefinitionName.Should().Be("Test definition");
        second.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxTestDefinitionName>().TestDefinitionName.Should().Be("Test definition");
    }

    public void CloneSpecializedAsDataRow_DoesNotReuseParentCachedIdentityOrMetadata()
    {
        UnitTestElement element = CreateElement();
        element.TestCategory = ["Parent"];
        Guid parentId = element.GetTestId();
        MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: false);

        UnitTestElement dataRow = element.Clone();
        dataRow.TestMethod.DisplayName = "Data row";
        dataRow.TestMethod.DataType = DynamicDataType.ITestDataSource;
        dataRow.TestMethod.TestCaseIndex = 1;
        dataRow.TestCategory = ["Row"];

        TestNode dataRowNode = MSTestTestNodeConverter.ToDiscoveredTestNode(dataRow, isTrxEnabled: false);

        dataRowNode.Uid.Value.Should().NotBe(parentId.ToString());
        dataRowNode.DisplayName.Should().Be("Data row");
        dataRowNode.Properties.OfType<TestMetadataProperty>().Should().ContainSingle(p => p.Key == "Row");
        dataRowNode.Properties.OfType<TestMetadataProperty>().Should().NotContain(p => p.Key == "Parent");
    }

    public void SourceUpdatedClone_DoesNotReuseOriginalCachedBaseData()
    {
        UnitTestElement element = CreateElement();
        TestNode original = MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: false);

        UnitTestElement relocated = element.CloneWithSource("OtherAssembly.dll");
        relocated.DeclaringFilePath = "C:\\deployed\\MyClass.cs";
        TestNode updated = MSTestTestNodeConverter.ToDiscoveredTestNode(relocated, isTrxEnabled: false);

        updated.Uid.Value.Should().NotBe(original.Uid.Value);
        updated.Properties.Single<TestFileLocationProperty>().FilePath.Should().Be("C:\\deployed\\MyClass.cs");
    }

    public void ConcurrentConversions_AreSafeAndPreserveIndependentMutableProperties()
    {
        UnitTestElement element = CreateElement(managedMethodName: "MyMethod(System.String)");
        element.TestCategory = ["CategoryA"];
        var nodes = new TestNode[128];

        Parallel.For(0, nodes.Length, i => nodes[i] = MSTestTestNodeConverter.ToInProgressTestNode(element, isTrxEnabled: true));

        nodes.Select(node => node.Uid.Value).Should().OnlyContain(uid => uid == nodes[0].Uid.Value);
        nodes.Select(node => node.Properties).Distinct().Should().HaveCount(nodes.Length);

        string[][] parameterTypes = [.. nodes.Select(node => node.Properties.Single<TestMethodIdentifierProperty>().ParameterTypeFullNames)];
        parameterTypes.Distinct().Should().HaveCount(nodes.Length);

        string[][] categories = [.. nodes.Select(node => node.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxCategoriesProperty>().Categories)];
        categories.Distinct().Should().HaveCount(nodes.Length);
    }

    public void BaseDataCache_DoesNotKeepElementAlive()
    {
        WeakReference elementReference = CreateWeakReferenceToConvertedElement();

        for (int i = 0; elementReference.IsAlive && i < 10; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }

        elementReference.IsAlive.Should().BeFalse();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference CreateWeakReferenceToConvertedElement()
    {
        UnitTestElement element = CreateElement();
        MSTestTestNodeConverter.ToDiscoveredTestNode(element, isTrxEnabled: true);
        return new WeakReference(element);
    }

    // --- Result node: outcomes --------------------------------------------------------------------------------
    public void ToResultTestNode_MapsPassedOutcome()
    {
        TestNode node = ResultNode(UnitTestOutcome.Passed);

        node.Properties.Any<PassedTestNodeStateProperty>().Should().BeTrue();
    }

    public void ToResultTestNode_MapsFailedOutcome_WithMessageAndStackTrace()
    {
        var result = new FrameworkTestResult { Outcome = UnitTestOutcome.Failed, ExceptionMessage = "boom", ExceptionStackTrace = "at Some.Method()" };

        TestNode node = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), result, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings());

        FailedTestNodeStateProperty? failed = node.Properties.SingleOrDefault<FailedTestNodeStateProperty>();
        failed.Should().NotBeNull();
        failed!.Exception!.Message.Should().Be("boom");
        failed.Exception.StackTrace.Should().Be("at Some.Method()");
    }

    public void ToResultTestNode_AddsAssertionFailureProperty_WhenResultCarriesAssertionTexts()
    {
        var result = new FrameworkTestResult
        {
            Outcome = UnitTestOutcome.Failed,
            ExceptionMessage = "Assert.AreEqual failed.",
            ExceptionExpectedText = "5",
            ExceptionActualText = "2",
        };

        TestNode node = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), result, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings());

        AssertionFailureProperty? assertionFailure = node.Properties.SingleOrDefault<AssertionFailureProperty>();
        assertionFailure.Should().NotBeNull();
        assertionFailure!.Expected.Should().Be("5");
        assertionFailure.Actual.Should().Be("2");
    }

    public void ToResultTestNode_AddsAssertionFailureProperty_WhenOnlyExpectedTextIsKnown()
    {
        // Some assertions (e.g. CollectionAssert.Contains) only have a natural expected value.
        var result = new FrameworkTestResult
        {
            Outcome = UnitTestOutcome.Failed,
            ExceptionMessage = "CollectionAssert.Contains failed.",
            ExceptionExpectedText = "\"c\"",
        };

        TestNode node = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), result, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings());

        AssertionFailureProperty? assertionFailure = node.Properties.SingleOrDefault<AssertionFailureProperty>();
        assertionFailure.Should().NotBeNull();
        assertionFailure!.Expected.Should().Be("\"c\"");
        assertionFailure.Actual.Should().BeNull();
    }

    public void ToResultTestNode_DoesNotAddAssertionFailureProperty_WhenFailureIsNotAnAssertion()
    {
        var result = new FrameworkTestResult { Outcome = UnitTestOutcome.Failed, ExceptionMessage = "boom" };

        TestNode node = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), result, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings());

        node.Properties.Any<AssertionFailureProperty>().Should().BeFalse();
    }

    public void ToResultTestNode_MapsIgnoredOutcomeToSkipped()
    {
        TestNode node = ResultNode(UnitTestOutcome.Ignored);

        node.Properties.Any<SkippedTestNodeStateProperty>().Should().BeTrue();
    }

    public void ToResultTestNode_MapsNotFoundOutcomeToError()
    {
        TestNode node = ResultNode(UnitTestOutcome.NotFound);

        node.Properties.Any<ErrorTestNodeStateProperty>().Should().BeTrue();
    }

    public void ToResultTestNode_MapsInconclusiveToSkipped_ByDefault()
    {
        // Default MSTestSettings has MapInconclusiveToFailed = false.
        TestNode node = ResultNode(UnitTestOutcome.Inconclusive);

        node.Properties.Any<SkippedTestNodeStateProperty>().Should().BeTrue();
    }

    public void ToResultTestNode_SkippedResultCarriesIgnoreReasonOnlyWhenOneIsKnown()
    {
        var ignoredWithReason = new FrameworkTestResult { Outcome = UnitTestOutcome.Ignored, IgnoreReason = "Disabled on this platform" };

        TestNode withReason = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), ignoredWithReason, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings());
        TestNode withoutReason = ResultNode(UnitTestOutcome.Ignored);

        withReason.Properties.Single<SkippedTestNodeStateProperty>().Explanation.Should().Be("Disabled on this platform");
        SkippedTestNodeStateProperty withoutReasonState = withoutReason.Properties.Single<SkippedTestNodeStateProperty>();
        withoutReasonState.Should().BeSameAs(SkippedTestNodeStateProperty.CachedInstance);
        withoutReasonState.Explanation.Should().BeNull();
    }

    public void ToResultTestNode_NotFoundErrorUsesExceptionMessageOrNotFoundFallback()
    {
        var notFoundWithMessage = new FrameworkTestResult
        {
            Outcome = UnitTestOutcome.NotFound,
            ExceptionMessage = "Method was removed",
            ExceptionStackTrace = "at Discovery()",
            IgnoreReason = "Fallback reason",
        };

        TestNode withMessage = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), notFoundWithMessage, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings());
        TestNode withoutMessage = ResultNode(UnitTestOutcome.NotFound);

        Exception withMessageException = withMessage.Properties.Single<ErrorTestNodeStateProperty>().Exception!;
        withMessageException.Message.Should().Be("Method was removed");
        withMessageException.StackTrace.Should().Be("at Discovery()");
        withoutMessage.Properties.Single<ErrorTestNodeStateProperty>().Exception!.Message.Should().Be("Not found");
    }

    public void ToResultTestNode_ReportsGlobalNamespaceIdentityInTestNodeAndTrx()
    {
        UnitTestElement element = CreateElement("MyMethod(System.Int32)", fullClassName: "GlobalTestClass");

        TestNode node = MSTestTestNodeConverter.ToResultTestNode(
            element,
            new FrameworkTestResult { Outcome = UnitTestOutcome.Passed },
            default,
            default,
            isTrxEnabled: true,
            new MSTestSettings());

        TestMethodIdentifierProperty identifier = node.Properties.Single<TestMethodIdentifierProperty>();
        identifier.Namespace.Should().BeEmpty();
        identifier.TypeName.Should().Be("GlobalTestClass");
        identifier.MethodName.Should().Be("MyMethod");
        identifier.ParameterTypeFullNames.Should().Equal("System.Int32");
        identifier.AssemblyFullName.Should().BeEmpty();
        identifier.ReturnTypeFullName.Should().BeEmpty();
        node.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxFullyQualifiedTypeNameProperty>()
            .FullyQualifiedTypeName.Should().Be("GlobalTestClass");
    }

    public void ToResultTestNode_ReportsRetryAttemptOnlyForRetriedOrSupersededResults()
    {
        static RetryAttemptProperty? GetRetryAttempt(int attemptNumber, bool isSuperseded)
            => MSTestTestNodeConverter.ToResultTestNode(
                CreateElement(),
                new FrameworkTestResult { Outcome = UnitTestOutcome.Passed, RetryAttemptNumber = attemptNumber, IsSupersededRetryAttempt = isSuperseded },
                DateTimeOffset.Now,
                DateTimeOffset.Now,
                isTrxEnabled: false,
                new MSTestSettings()).Properties.SingleOrDefault<RetryAttemptProperty>();

        GetRetryAttempt(1, isSuperseded: false).Should().BeNull();

        RetryAttemptProperty supersededFirstAttempt = GetRetryAttempt(1, isSuperseded: true)!;
        supersededFirstAttempt.Should().NotBeNull();
        supersededFirstAttempt.AttemptNumber.Should().Be(1);
        supersededFirstAttempt.IsSuperseded.Should().BeTrue();

        RetryAttemptProperty finalSecondAttempt = GetRetryAttempt(2, isSuperseded: false)!;
        finalSecondAttempt.Should().NotBeNull();
        finalSecondAttempt.AttemptNumber.Should().Be(2);
        finalSecondAttempt.IsSuperseded.Should().BeFalse();
    }

    // --- Result node: timing, output, attachments -------------------------------------------------------------
    public void ToResultTestNode_AddsTimingProperty()
    {
        var start = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        DateTimeOffset end = start.AddSeconds(2);
        var result = new FrameworkTestResult { Outcome = UnitTestOutcome.Passed, Duration = TimeSpan.FromSeconds(2) };

        TestNode node = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), result, start, end, isTrxEnabled: false, new MSTestSettings());

        TimingProperty? timing = node.Properties.SingleOrDefault<TimingProperty>();
        timing.Should().NotBeNull();
        timing!.GlobalTiming.Duration.Should().Be(TimeSpan.FromSeconds(2));
    }

    public void ToResultTestNode_MapsLogOutputAndLogErrorToStandardStreams()
    {
        var result = new FrameworkTestResult
        {
            Outcome = UnitTestOutcome.Passed,
            LogOutput = "hello out",
            LogError = "hello err",
        };

        TestNode node = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), result, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings());

        node.Properties.SingleOrDefault<StandardOutputProperty>()!.StandardOutput.Should().Contain("hello out");
        node.Properties.SingleOrDefault<StandardErrorProperty>()!.StandardError.Should().Contain("hello err");
    }

    public void ToResultTestNode_IncludesDebugTraceAndTestContextBannersInStandardOutput()
    {
        var result = new FrameworkTestResult
        {
            Outcome = UnitTestOutcome.Passed,
            DebugTrace = "some trace",
            TestContextMessages = "some context",
        };

        TestNode node = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), result, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings());

        string standardOutput = node.Properties.SingleOrDefault<StandardOutputProperty>()!.StandardOutput;
        standardOutput.Should().Contain("Debug Trace:").And.Contain("some trace");
        standardOutput.Should().Contain("TestContext Messages:").And.Contain("some context");
    }

    // --- Result node: TRX properties --------------------------------------------------------------------------
    public void ToResultTestNode_AddsTrxProperties_WhenTrxEnabled()
    {
        var result = new FrameworkTestResult { Outcome = UnitTestOutcome.Failed, ExceptionMessage = "boom", ExceptionStackTrace = "at X()" };

        TestNode node = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), result, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: true, new MSTestSettings());

        node.Properties.Any<Testing.Extensions.TrxReport.Abstractions.TrxExceptionProperty>().Should().BeTrue();
        node.Properties.Any<Testing.Extensions.TrxReport.Abstractions.TrxMessagesProperty>().Should().BeTrue();
        Testing.Extensions.TrxReport.Abstractions.TrxFullyQualifiedTypeNameProperty? typeName =
            node.Properties.SingleOrDefault<Testing.Extensions.TrxReport.Abstractions.TrxFullyQualifiedTypeNameProperty>();
        typeName.Should().NotBeNull();
        typeName!.FullyQualifiedTypeName.Should().Be("MyNamespace.MyClass");
    }

    public void ToResultTestNode_AddsTestMethodIdentifier_FromManagedNames()
    {
        TestNode node = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), new FrameworkTestResult { Outcome = UnitTestOutcome.Passed }, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings());

        TestMethodIdentifierProperty? identifier = node.Properties.SingleOrDefault<TestMethodIdentifierProperty>();
        identifier.Should().NotBeNull();
        identifier!.Namespace.Should().Be("MyNamespace");
        identifier.TypeName.Should().Be("MyClass");
        identifier.MethodName.Should().Be("MyMethod");
    }

    public void ToResultTestNode_UsesFullClassNameForTrxTypeName_WhenNoManagedMethodName()
    {
        // Without a managed method name, no TestMethodIdentifierProperty is added, so the TRX fully-qualified type
        // name falls back to TestMethod.FullClassName directly (the behavior that replaced TryParseFullyQualifiedType).
        UnitTestElement element = CreateElement(managedMethodName: null);
        var result = new FrameworkTestResult { Outcome = UnitTestOutcome.Failed, ExceptionMessage = "boom", ExceptionStackTrace = "at X()" };

        TestNode node = MSTestTestNodeConverter.ToResultTestNode(element, result, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: true, new MSTestSettings());

        node.Properties.Any<TestMethodIdentifierProperty>().Should().BeFalse();
        Testing.Extensions.TrxReport.Abstractions.TrxFullyQualifiedTypeNameProperty? typeName =
            node.Properties.SingleOrDefault<Testing.Extensions.TrxReport.Abstractions.TrxFullyQualifiedTypeNameProperty>();
        typeName.Should().NotBeNull();
        typeName!.FullyQualifiedTypeName.Should().Be("MyNamespace.MyClass");
    }

    public void ToResultTestNode_UsesManagedGenericDefinitionNameInTrx()
    {
        UnitTestElement element = CreateElement(fullClassName: "MyNamespace.MyClass`1[System.Int32]");
        var result = new FrameworkTestResult { Outcome = UnitTestOutcome.Passed };

        TestNode node = MSTestTestNodeConverter.ToResultTestNode(element, result, default, default, isTrxEnabled: true, new MSTestSettings());

        node.Properties.Single<TestMethodIdentifierProperty>().TypeName.Should().Be("MyClass`1");
        node.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxFullyQualifiedTypeNameProperty>()
            .FullyQualifiedTypeName.Should().Be("MyNamespace.MyClass`1");
    }

    public void ToResultTestNode_RejectsMissingTrxClassNameAndIdentifiesTheTest()
    {
        UnitTestElement element = CreateElement(managedMethodName: null, fullClassName: string.Empty, name: "MissingClassTest");
        var result = new FrameworkTestResult { Outcome = UnitTestOutcome.Passed };

        Action convert = () => MSTestTestNodeConverter.ToResultTestNode(element, result, default, default, isTrxEnabled: true, new MSTestSettings());

        convert.Should().ThrowExactly<InvalidOperationException>().Which.Message
            .Should().Be("The test method 'MissingClassTest' does not have a fully qualified class name.");
    }

    public void ToResultTestNode_DoesNotAddTrxProperties_WhenTrxDisabled()
    {
        TestNode node = ResultNode(UnitTestOutcome.Passed);

        node.Properties.Any<Testing.Extensions.TrxReport.Abstractions.TrxExceptionProperty>().Should().BeFalse();
        node.Properties.Any<Testing.Extensions.TrxReport.Abstractions.TrxMessagesProperty>().Should().BeFalse();
    }

    public void ToResultTestNode_TrxExceptionRequiresMessageOrStackTrace()
    {
        var messageOnly = new FrameworkTestResult { Outcome = UnitTestOutcome.Failed, ExceptionMessage = "Only message" };
        var stackTraceOnly = new FrameworkTestResult { Outcome = UnitTestOutcome.Failed, ExceptionStackTrace = "at Only.StackTrace()" };
        var neither = new FrameworkTestResult
        {
            Outcome = UnitTestOutcome.Failed,
            LogOutput = string.Empty,
            LogError = string.Empty,
            ResultFiles = [],
        };

        TestNode messageOnlyNode = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), messageOnly, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: true, new MSTestSettings());
        TestNode stackTraceOnlyNode = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), stackTraceOnly, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: true, new MSTestSettings());
        TestNode neitherNode = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), neither, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: true, new MSTestSettings());

        Testing.Extensions.TrxReport.Abstractions.TrxExceptionProperty messageOnlyTrxException =
            messageOnlyNode.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxExceptionProperty>();
        messageOnlyTrxException.Message.Should().Be("Only message");
        messageOnlyTrxException.StackTrace.Should().BeNull();
        Testing.Extensions.TrxReport.Abstractions.TrxExceptionProperty trxException =
            stackTraceOnlyNode.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxExceptionProperty>();
        trxException.Message.Should().BeNull();
        trxException.StackTrace.Should().Be("at Only.StackTrace()");
        neitherNode.Properties.Any<Testing.Extensions.TrxReport.Abstractions.TrxExceptionProperty>().Should().BeFalse();
        neitherNode.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxMessagesProperty>().Messages.Should().BeEmpty();
        neitherNode.Properties.Any<StandardOutputProperty>().Should().BeFalse();
        neitherNode.Properties.Any<StandardErrorProperty>().Should().BeFalse();
        neitherNode.Properties.Any<FileArtifactProperty>().Should().BeFalse();
    }

    public void ToResultTestNode_PreservesStandardStreamAndTrxMessageOrder()
    {
        var result = new FrameworkTestResult
        {
            Outcome = UnitTestOutcome.Passed,
            LogOutput = "log out",
            LogError = "log err",
            DebugTrace = "trace line",
            TestContextMessages = "context line",
        };

        TestNode node = MSTestTestNodeConverter.ToResultTestNode(CreateElement(), result, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: true, new MSTestSettings());

        string debugTraceBlock = """


            Debug Trace:
            trace line
            """;
        string testContextBlock = """


            TestContext Messages:
            context line
            """;
        string expectedStandardOutput = """
            log out


            Debug Trace:
            trace line


            TestContext Messages:
            context line
            """;
        NormalizeNewLines(node.Properties.Single<StandardOutputProperty>().StandardOutput).Should().Be(NormalizeNewLines(expectedStandardOutput));
        node.Properties.Single<StandardErrorProperty>().StandardError.Should().Be("log err");

        Testing.Extensions.TrxReport.Abstractions.TrxMessage[] trxMessages =
            node.Properties.Single<Testing.Extensions.TrxReport.Abstractions.TrxMessagesProperty>().Messages;
        trxMessages.Select(message => message.GetType()).Should().Equal(
            typeof(Testing.Extensions.TrxReport.Abstractions.StandardOutputTrxMessage),
            typeof(Testing.Extensions.TrxReport.Abstractions.StandardErrorTrxMessage),
            typeof(Testing.Extensions.TrxReport.Abstractions.StandardOutputTrxMessage),
            typeof(Testing.Extensions.TrxReport.Abstractions.StandardOutputTrxMessage));
        trxMessages.Select(message => NormalizeNewLines(message.Message!)).Should().Equal(
            "log out",
            "log err",
            NormalizeNewLines(debugTraceBlock),
            NormalizeNewLines(testContextBlock));
    }

    private static string NormalizeNewLines(string value)
        => value.Replace("\r\n", "\n");

    // --- Base-property caching ---------------------------------------------------------------------------------
    public void ToResultTestNode_ReusesCachedManagedNameParse_FromInProgressNode()
    {
        // The managed-name parse is retained by the element's base descriptor, so the in-progress node and every
        // result node must still agree on every field of the identifier.
        UnitTestElement element = CreateElement();

        TestMethodIdentifierProperty inProgress = MSTestTestNodeConverter.ToInProgressTestNode(element, isTrxEnabled: false)
            .Properties.Single<TestMethodIdentifierProperty>();
        TestMethodIdentifierProperty result = MSTestTestNodeConverter.ToResultTestNode(element, new FrameworkTestResult { Outcome = UnitTestOutcome.Passed }, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings())
            .Properties.Single<TestMethodIdentifierProperty>();

        result.Should().Be(inProgress);

        // Namespace and TypeName are partial Substring results of ManagedTypeName, so re-running the parse would
        // hand back fresh string instances. Reference equality is therefore what proves the cached parse was
        // reused rather than redone - without the cache these assertions fail while the value equality above
        // still passes.
        result.Namespace.Should().BeSameAs(inProgress.Namespace);
        result.TypeName.Should().BeSameAs(inProgress.TypeName);
    }

    public void ToResultTestNode_ReusesTestMethodIdentifierInstance_ForParameterlessTestMethod()
    {
        // A parameterless identifier is fully immutable (readonly strings plus an empty parameter array, which
        // cannot be mutated), so the cached descriptor hands back the very same property instance instead of
        // allocating a new one for every node built from the same test method.
        UnitTestElement element = CreateElement();

        TestMethodIdentifierProperty inProgress = MSTestTestNodeConverter.ToInProgressTestNode(element, isTrxEnabled: false)
            .Properties.Single<TestMethodIdentifierProperty>();
        TestMethodIdentifierProperty result = MSTestTestNodeConverter.ToResultTestNode(element, new FrameworkTestResult { Outcome = UnitTestOutcome.Passed }, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings())
            .Properties.Single<TestMethodIdentifierProperty>();

        result.Should().BeSameAs(inProgress);
    }

    public void ToResultTestNode_DoesNotReuseTestMethodIdentifierInstance_ForParameterizedTestMethod()
    {
        // Parameterized identifiers expose a mutable array, so each node must keep getting its own property.
        UnitTestElement element = CreateElement(managedMethodName: "MyMethod(System.String)");

        TestMethodIdentifierProperty inProgress = MSTestTestNodeConverter.ToInProgressTestNode(element, isTrxEnabled: false)
            .Properties.Single<TestMethodIdentifierProperty>();
        TestMethodIdentifierProperty result = MSTestTestNodeConverter.ToResultTestNode(element, new FrameworkTestResult { Outcome = UnitTestOutcome.Passed }, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings())
            .Properties.Single<TestMethodIdentifierProperty>();

        result.Should().NotBeSameAs(inProgress);
    }

    public void ToResultTestNode_DoesNotShareParameterTypeArray_WithInProgressNode()
    {
        // TestMethodIdentifierProperty exposes ParameterTypeFullNames publicly, so nodes must never alias one
        // array: a consumer that writes to it would otherwise corrupt every other node of the same test method.
        UnitTestElement element = CreateElement(managedMethodName: "MyMethod(System.String)");

        TestMethodIdentifierProperty inProgress = MSTestTestNodeConverter.ToInProgressTestNode(element, isTrxEnabled: false)
            .Properties.Single<TestMethodIdentifierProperty>();
        TestMethodIdentifierProperty result = MSTestTestNodeConverter.ToResultTestNode(element, new FrameworkTestResult { Outcome = UnitTestOutcome.Passed }, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings())
            .Properties.Single<TestMethodIdentifierProperty>();

        inProgress.ParameterTypeFullNames.Should().Equal("System.String");
        result.ParameterTypeFullNames.Should().Equal("System.String");
        result.ParameterTypeFullNames.Should().NotBeSameAs(inProgress.ParameterTypeFullNames);
    }

    public void ToDiscoveredTestNode_DoesNotShareTestMethodIdentifier_AcrossDistinctTestMethods()
    {
        // The cache is keyed on the TestMethod instance, so two different test methods must never be conflated.
        TestMethodIdentifierProperty? first = MSTestTestNodeConverter.ToDiscoveredTestNode(CreateElement(managedMethodName: "MethodA", name: "MethodA"), isTrxEnabled: false)
            .Properties.SingleOrDefault<TestMethodIdentifierProperty>();
        TestMethodIdentifierProperty? second = MSTestTestNodeConverter.ToDiscoveredTestNode(CreateElement(managedMethodName: "MethodB", name: "MethodB"), isTrxEnabled: false)
            .Properties.SingleOrDefault<TestMethodIdentifierProperty>();

        first.Should().NotBeNull();
        second.Should().NotBeNull();
        second.Should().NotBeSameAs(first);
        first!.MethodName.Should().Be("MethodA");
        second!.MethodName.Should().Be("MethodB");
    }

    // --- GetTestId caching ------------------------------------------------------------------------------------
    public void GetTestId_CachesComputedId_AndReturnsSameValueOnSubsequentCalls()
    {
        UnitTestElement element = CreateElement();

        element.CachedTestNodeUid.Should().BeNull();

        Guid first = element.GetTestId();

        element.CachedTestNodeUid.Should().Be(first);

        Guid second = element.GetTestId();

        second.Should().Be(first);
    }

    public void CloneWithSource_InvalidatesCachedTestId()
    {
        UnitTestElement element = CreateElement();
        Guid original = element.GetTestId();
        element.CachedTestNodeUid.Should().Be(original);

        UnitTestElement clone = element.CloneWithSource("OtherAssembly.dll");

        // The clone must start with a cleared cache and recompute a distinct id for the new source.
        clone.CachedTestNodeUid.Should().BeNull();
        clone.GetTestId().Should().NotBe(original);
        // The original element keeps its cached id untouched.
        element.CachedTestNodeUid.Should().Be(original);
    }

    public void WithUpdatedSource_InvalidatesCachedTestId_WhenSourceChanges()
    {
        UnitTestElement element = CreateElement();
        Guid original = element.GetTestId();

        UnitTestElement result = element.WithUpdatedSource("OtherAssembly.dll");

        result.Should().NotBeSameAs(element);
        result.CachedTestNodeUid.Should().BeNull();
        result.GetTestId().Should().NotBe(original);
    }

    public void CloneWithUpdatedSource_InvalidatesCachedTestId()
    {
        UnitTestElement element = CreateElement();
        element.GetTestId();
        element.CachedTestNodeUid.Should().NotBeNull();

        UnitTestElement clone = element.CloneWithUpdatedSource("OtherAssembly.dll");

        clone.CachedTestNodeUid.Should().BeNull();
    }

    public void Clone_InvalidatesCachedTestId_SoTheCloneCanBeSpecializedAsADataRow()
    {
        UnitTestElement element = CreateElement();
        Guid original = element.GetTestId();

        UnitTestElement clone = element.Clone();

        clone.CachedTestNodeUid.Should().BeNull();
        element.CachedTestNodeUid.Should().Be(original);
    }

    // --- Seams ------------------------------------------------------------------------------------------------
    public async Task MtpUnitTestElementSink_PublishesDiscoveredTestNode()
    {
        var messageBus = new CapturingMessageBus();
        var sessionUid = new SessionUid("session-1");
        var sink = new MtpUnitTestElementSink(messageBus, new StubDataProducer(), sessionUid, isTrxEnabled: false);

        await sink.SendTestElementAsync(CreateElement());

        messageBus.Published.Should().ContainSingle();
        var message = (TestNodeUpdateMessage)messageBus.Published[0];
        message.SessionUid.Value.Should().Be("session-1");
        message.TestNode.Properties.Any<DiscoveredTestNodeStateProperty>().Should().BeTrue();
    }

    public async Task MtpTestResultRecorder_RecordStart_PublishesInProgressNode()
    {
        var messageBus = new CapturingMessageBus();
        var recorder = new MtpTestResultRecorder(messageBus, new StubDataProducer(), new SessionUid("s"), isTrxEnabled: false, new MSTestSettings());

        await recorder.RecordStartAsync(CreateElement());

        var message = (TestNodeUpdateMessage)messageBus.Published.Single();
        message.TestNode.Properties.Any<InProgressTestNodeStateProperty>().Should().BeTrue();
    }

    public async Task MtpTestResultRecorder_RecordEmptyResult_PublishesExecutionCompletedNode()
    {
        var messageBus = new CapturingMessageBus();
        var recorder = new MtpTestResultRecorder(messageBus, new StubDataProducer(), new SessionUid("s"), isTrxEnabled: false, new MSTestSettings());

        await recorder.RecordEmptyResultAsync(CreateElement());

        var message = (TestNodeUpdateMessage)messageBus.Published.Single();
        message.TestNode.Properties.Any<TestNodeExecutionCompletedProperty>().Should().BeTrue();
        message.TestNode.Properties.Any<TestNodeStateProperty>().Should().BeFalse();
    }

    public async Task MtpTestResultRecorder_RecordEmptyResult_CompletesPublicExecution()
    {
        Mock<IPlatformOpenTelemetryServiceWithTestExecutionActivities> service = new();
        Mock<IPlatformTestExecutionActivity> activity = new();
        service.Setup(s => s.StartTestExecutionActivity(
            It.IsAny<string>(),
            It.IsAny<IEnumerable<KeyValuePair<string, object?>>?>(),
            It.IsAny<string?>(),
            It.IsAny<DateTimeOffset>())).Returns(activity.Object);
        using var broker = new TestExecutionActivityBroker(service.Object);
        var messageBus = new CapturingMessageBus();
        var recorder = new MtpTestResultRecorder(
            CreateExecuteRequestContext(messageBus, broker),
            new StubDataProducer(),
            new SessionUid("s"),
            isTrxEnabled: false,
            new MSTestSettings());
        UnitTestElement element = CreateElement();

        await recorder.RecordStartAsync(element);
        await recorder.RecordEmptyResultAsync(element);

        TestNodeUpdateMessage[] messages = messageBus.Published.Cast<TestNodeUpdateMessage>().ToArray();
        messages.Should().HaveCount(2);
        TestExecutionActivityProperty startProperty = messages[0].TestNode.Properties.Single<TestExecutionActivityProperty>();
        TestExecutionActivityProperty completionProperty = messages[1].TestNode.Properties.Single<TestExecutionActivityProperty>();
        completionProperty.Reservation.Should().BeSameAs(startProperty.Reservation);
        completionProperty.IsFinalResult.Should().BeTrue();
        messages[1].TestNode.Properties.Any<TestNodeExecutionCompletedProperty>().Should().BeTrue();
        element.ExecutionActivityLease.Should().BeNull();
    }

    public async Task MtpTestResultRecorder_RecordResult_PublishesResultNodeAndReturnsFailedFlag()
    {
        var messageBus = new CapturingMessageBus();
        var recorder = new MtpTestResultRecorder(messageBus, new StubDataProducer(), new SessionUid("s"), isTrxEnabled: false, new MSTestSettings());
        var result = new FrameworkTestResult { Outcome = UnitTestOutcome.Failed, ExceptionMessage = "nope" };

        bool isFailed = await recorder.RecordResultAsync(CreateElement(), result, DateTimeOffset.Now, DateTimeOffset.Now);

        isFailed.Should().BeTrue();
        var message = (TestNodeUpdateMessage)messageBus.Published.Single();
        message.TestNode.Properties.Any<FailedTestNodeStateProperty>().Should().BeTrue();
    }

    public async Task MtpTestResultRecorder_RecordResult_ReturnsFalse_ForPassedTest()
    {
        var messageBus = new CapturingMessageBus();
        var recorder = new MtpTestResultRecorder(messageBus, new StubDataProducer(), new SessionUid("s"), isTrxEnabled: false, new MSTestSettings());

        bool isFailed = await recorder.RecordResultAsync(CreateElement(), new FrameworkTestResult { Outcome = UnitTestOutcome.Passed }, DateTimeOffset.Now, DateTimeOffset.Now);

        isFailed.Should().BeFalse();
    }

    public async Task MtpTestResultRecorder_PublishesNotFoundWithItsIdentityDuringANormalRun()
    {
        var messageBus = new CapturingMessageBus();
        List<FrameworkTestResult> staged = [];
        var recorder = new MtpTestResultRecorder(
            messageBus, new StubDataProducer(), new SessionUid("s"), isTrxEnabled: false, new MSTestSettings(), staged.Add);
        UnitTestElement element = CreateElement();
        var result = new FrameworkTestResult { Outcome = UnitTestOutcome.NotFound, ExceptionMessage = "Test was removed" };

        (await recorder.RecordResultAsync(element, result, default, default)).Should().BeFalse();

        staged.Should().Equal(result);
        var message = (TestNodeUpdateMessage)messageBus.Published.Single();
        message.TestNode.Uid.Value.Should().Be(element.GetTestId().ToString());
        message.TestNode.Properties.Any<ErrorTestNodeStateProperty>().Should().BeTrue();
    }

    public async Task MtpTestResultRecorder_RetriesARejectedStartAndCreatesANewLeaseAfterCompletion()
    {
        var rejection = new InvalidOperationException("The first start was rejected");
        int published = 0;
        var messageBus = new CapturingMessageBus(() => ++published == 1 ? Task.FromException(rejection) : Task.CompletedTask);
        var recorder = new MtpTestResultRecorder(
            new ExecuteRequestContext(Mock.Of<IRequest>(), messageBus, Mock.Of<IExecuteRequestCompletionNotifier>(), CancellationToken.None, testExecutionActivityBroker: null),
            new StubDataProducer(), new SessionUid("s"), isTrxEnabled: false, new MSTestSettings());
        UnitTestElement element = CreateElement();

        Func<Task> rejectedStart = () => recorder.RecordStartAsync(element);
        (await rejectedStart.Should().ThrowExactlyAsync<InvalidOperationException>()).Which.Should().BeSameAs(rejection);
        element.ExecutionActivityLease.Should().BeNull();

        await recorder.RecordStartAsync(element);
        ITestExecutionActivityLease? lease = element.ExecutionActivityLease;
        lease.Should().NotBeNull();
        await recorder.RecordStartAsync(element);
        element.ExecutionActivityLease.Should().BeSameAs(lease);
        await recorder.RecordEmptyResultAsync(element);
        element.ExecutionActivityLease.Should().BeNull();

        await recorder.RecordStartAsync(element);
        element.ExecutionActivityLease.Should().NotBeNull().And.NotBeSameAs(lease);
        await recorder.RecordEmptyResultAsync(element);

        TestNodeUpdateMessage[] messages = [.. messageBus.Published.Cast<TestNodeUpdateMessage>()];
        messages.Should().HaveCount(5).And.OnlyContain(message => message.TestNode.Uid.Value == element.GetTestId().ToString());
        messages.Select(message => message.TestNode.Properties.Any<InProgressTestNodeStateProperty>())
            .Should().Equal(true, true, false, true, false);
        messages.Select(message => message.TestNode.Properties.Any<TestNodeExecutionCompletedProperty>())
            .Should().Equal(false, false, true, false, true);
    }

    public async Task MtpTestResultRecorder_CleanupFailuresUseTheTestIdentity()
    {
        Mock<IPlatformOpenTelemetryServiceWithTestExecutionActivities> service = new();
        Mock<IPlatformTestExecutionActivity> activity = new();
        service.Setup(s => s.StartTestExecutionActivity(
            It.IsAny<string>(),
            It.IsAny<IEnumerable<KeyValuePair<string, object?>>?>(),
            It.IsAny<string?>(),
            It.IsAny<DateTimeOffset>())).Returns(activity.Object);
        using var broker = new TestExecutionActivityBroker(service.Object);
        var messageBus = new CapturingMessageBus();
        var recorder = new MtpTestResultRecorder(
            CreateExecuteRequestContext(messageBus, broker),
            new StubDataProducer(),
            new SessionUid("s"),
            isTrxEnabled: false,
            new MSTestSettings());
        UnitTestElement element = CreateElement();
        FrameworkTestResult[] results =
        [
            new() { Outcome = UnitTestOutcome.Passed },
            new() { Outcome = UnitTestOutcome.Failed, DisplayName = "[ClassCleanup]", ExceptionMessage = "class cleanup failed" },
            new() { Outcome = UnitTestOutcome.Failed, DisplayName = "[AssemblyCleanup]", ExceptionMessage = "assembly cleanup failed" },
        ];

        await recorder.RecordStartAsync(element);
        ((Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface.ITestResultRecorder)recorder)
            .PrepareResults(element, results);
        foreach (FrameworkTestResult result in results)
        {
            await recorder.RecordResultAsync(element, result, DateTimeOffset.Now, DateTimeOffset.Now);
        }

        TestNodeUpdateMessage[] updates = messageBus.Published.Cast<TestNodeUpdateMessage>().ToArray();
        updates.Should().HaveCount(4);
        updates.Should().OnlyContain(update => update.TestNode.Uid.Value == element.GetTestId().ToString());
        foreach (TestNodeUpdateMessage update in updates)
        {
            update.ParentTestNodeUid.Should().BeNull();
        }

        TestNodeUpdateMessage passed = updates.Single(update => update.TestNode.Properties.Any<PassedTestNodeStateProperty>());
        passed.TestNode.DisplayName.Should().Be("MyMethod");
        TestNodeUpdateMessage[] failures = updates.Where(update => update.TestNode.Properties.Any<FailedTestNodeStateProperty>()).ToArray();
        failures.Select(update => update.TestNode.DisplayName).Should().Equal("[ClassCleanup]", "[AssemblyCleanup]");
        failures.Select(update => update.TestNode.Properties.Single<FailedTestNodeStateProperty>().Exception!.Message)
            .Should().Equal("class cleanup failed", "assembly cleanup failed");
        element.ExecutionActivityLease.Should().BeNull();
    }

    public async Task MtpTestResultRecorder_CarriesOneOpaqueOccurrenceAcrossMultipleResults()
    {
        Mock<IPlatformOpenTelemetryServiceWithTestExecutionActivities> service = new();
        Mock<IPlatformTestExecutionActivity> activity = new();
        service.Setup(s => s.StartTestExecutionActivity(
            It.IsAny<string>(),
            It.IsAny<IEnumerable<KeyValuePair<string, object?>>?>(),
            It.IsAny<string?>(),
            It.IsAny<DateTimeOffset>())).Returns(activity.Object);
        using var broker = new TestExecutionActivityBroker(service.Object);
        var messageBus = new CapturingMessageBus();
        var recorder = new MtpTestResultRecorder(
            CreateExecuteRequestContext(messageBus, broker),
            new StubDataProducer(),
            new SessionUid("s"),
            isTrxEnabled: false,
            new MSTestSettings());
        UnitTestElement element = CreateElement();
        FrameworkTestResult[] results =
        [
            new() { Outcome = UnitTestOutcome.Passed },
            new() { Outcome = UnitTestOutcome.Passed },
        ];

        await recorder.RecordStartAsync(element);
        ((Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface.ITestResultRecorder)recorder)
            .PrepareResults(element, results);
        await recorder.RecordResultAsync(element, results[0], DateTimeOffset.Now, DateTimeOffset.Now);
        messageBus.Published.Should().ContainSingle();
        await recorder.RecordResultAsync(element, results[1], DateTimeOffset.Now, DateTimeOffset.Now);

        TestNodeUpdateMessage[] messages = messageBus.Published.Cast<TestNodeUpdateMessage>().ToArray();
        TestExecutionActivityProperty startProperty = messages[0].TestNode.Properties.Single<TestExecutionActivityProperty>();
        TestExecutionActivityProperty firstResultProperty = messages[1].TestNode.Properties.Single<TestExecutionActivityProperty>();
        TestExecutionActivityProperty finalResultProperty = messages[2].TestNode.Properties.Single<TestExecutionActivityProperty>();
        startProperty.Reservation.Should().BeSameAs(firstResultProperty.Reservation);
        startProperty.Reservation.Should().BeSameAs(finalResultProperty.Reservation);
        startProperty.IsFinalResult.Should().BeFalse();
        firstResultProperty.IsFinalResult.Should().BeFalse();
        finalResultProperty.IsFinalResult.Should().BeTrue();
        element.ExecutionActivityLease.Should().BeNull();
    }

    public async Task MtpTestResultRecorder_RecordStart_ActivatesAfterPublishingInProgressNode()
    {
        var publishStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowPublishToComplete = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool publishCompleted = false;
        var messageBus = new CapturingMessageBus(async () =>
        {
            publishStarted.SetResult(true);
            await allowPublishToComplete.Task;
            publishCompleted = true;
        });
        Mock<IPlatformOpenTelemetryServiceWithTestExecutionActivities> service = new();
        Mock<IPlatformTestExecutionActivity> activity = new();
        service.Setup(s => s.StartTestExecutionActivity(
            It.IsAny<string>(),
            It.IsAny<IEnumerable<KeyValuePair<string, object?>>?>(),
            It.IsAny<string?>(),
            It.IsAny<DateTimeOffset>()))
            .Returns(() =>
            {
                publishCompleted.Should().BeTrue();
                return activity.Object;
            });
        using var broker = new TestExecutionActivityBroker(service.Object);
        var recorder = new MtpTestResultRecorder(
            CreateExecuteRequestContext(messageBus, broker),
            new StubDataProducer(),
            new SessionUid("s"),
            isTrxEnabled: false,
            new MSTestSettings());

        Task recordStartTask = recorder.RecordStartAsync(CreateElement());
        await publishStarted.Task;
        service.Verify(
            s => s.StartTestExecutionActivity(
                It.IsAny<string>(),
                It.IsAny<IEnumerable<KeyValuePair<string, object?>>?>(),
                It.IsAny<string?>(),
                It.IsAny<DateTimeOffset>()),
            Times.Never);

        allowPublishToComplete.SetResult(true);
        await recordStartTask;

        service.Verify(
            s => s.StartTestExecutionActivity(
                It.IsAny<string>(),
                It.IsAny<IEnumerable<KeyValuePair<string, object?>>?>(),
                It.IsAny<string?>(),
                It.IsAny<DateTimeOffset>()),
            Times.Once);
    }

    public async Task MtpTestResultRecorder_RecordStart_DoesNotReserveWhenExecutionLeaseIsUnsupported()
    {
        Mock<IPlatformOpenTelemetryServiceWithTestExecutionActivities> service = new();
        using var broker = new TestExecutionActivityBroker(service.Object);
        var messageBus = new CapturingMessageBus();
        var recorder = new MtpTestResultRecorder(
            CreateExecuteRequestContext(messageBus, broker),
            new StubDataProducer(),
            new SessionUid("s"),
            isTrxEnabled: false,
            new MSTestSettings());
        UnitTestElement element = CreateElement();
        element.SupportsExecutionActivityLease = false;

        await recorder.RecordStartAsync(element);

        TestNodeUpdateMessage message = messageBus.Published.Cast<TestNodeUpdateMessage>().Single();
        message.TestNode.Properties.Any<TestExecutionActivityProperty>().Should().BeFalse();
        element.ExecutionActivityLease.Should().BeNull();
        service.Verify(
            s => s.StartTestExecutionActivity(
                It.IsAny<string>(),
                It.IsAny<IEnumerable<KeyValuePair<string, object?>>?>(),
                It.IsAny<string?>(),
                It.IsAny<DateTimeOffset>()),
            Times.Never);
    }

    public async Task MtpTestResultRecorder_AwaitsDirectMessagePublicationWithoutCapturingContext()
    {
        TaskCompletionSource<bool> releasePublication = NewPublicationGate();
        var messageBus = new CapturingMessageBus(() => releasePublication.Task);
        var recorder = new MtpTestResultRecorder(messageBus, new StubDataProducer(), new SessionUid("s"), isTrxEnabled: false, new MSTestSettings());
        UnitTestElement element = CreateElement();

        await CompletePublicationWithoutPostingAsync(() => recorder.RecordStartAsync(element), releasePublication);
        releasePublication = NewPublicationGate();
        await CompletePublicationWithoutPostingAsync(() => recorder.RecordEmptyResultAsync(element), releasePublication);
        releasePublication = NewPublicationGate();
        var result = new FrameworkTestResult { Outcome = UnitTestOutcome.Passed };
        await CompletePublicationWithoutPostingAsync(() => recorder.RecordResultAsync(element, result, default, default), releasePublication);

        TestNodeUpdateMessage[] messages = [.. messageBus.Published.Cast<TestNodeUpdateMessage>()];
        messages.Select(message => message.TestNode.Uid.Value).Should().Equal(Enumerable.Repeat(element.GetTestId().ToString(), 3));
        messages[0].TestNode.Properties.Any<InProgressTestNodeStateProperty>().Should().BeTrue();
        messages[1].TestNode.Properties.Any<TestNodeExecutionCompletedProperty>().Should().BeTrue();
        messages[2].TestNode.Properties.Any<PassedTestNodeStateProperty>().Should().BeTrue();
    }

    public async Task MtpTestResultRecorder_AwaitsLeasedPublicationWithoutCapturingContext()
    {
        foreach (bool empty in new[] { false, true })
        {
            TaskCompletionSource<bool> releasePublication = NewPublicationGate();
            var messageBus = new CapturingMessageBus(() => releasePublication.Task);
            var recorder = new MtpTestResultRecorder(
                new ExecuteRequestContext(Mock.Of<IRequest>(), messageBus, Mock.Of<IExecuteRequestCompletionNotifier>(), CancellationToken.None, testExecutionActivityBroker: null),
                new StubDataProducer(), new SessionUid("s"), isTrxEnabled: false, new MSTestSettings());
            UnitTestElement element = CreateElement();

            await CompletePublicationWithoutPostingAsync(() => recorder.RecordStartAsync(element), releasePublication);
            element.ExecutionActivityLease.Should().NotBeNull();

            releasePublication = NewPublicationGate();
            Func<Task> complete = empty
                ? () => recorder.RecordEmptyResultAsync(element)
                : () => recorder.RecordResultAsync(element, new FrameworkTestResult { Outcome = UnitTestOutcome.Passed }, default, default);
            await CompletePublicationWithoutPostingAsync(complete, releasePublication);

            messageBus.Published.Should().HaveCount(2);
            var resultMessage = (TestNodeUpdateMessage)messageBus.Published[1];
            resultMessage.TestNode.Uid.Value.Should().Be(element.GetTestId().ToString());
            resultMessage.TestNode.Properties.Any<TestNodeExecutionCompletedProperty>().Should().Be(empty);
            resultMessage.TestNode.Properties.Any<PassedTestNodeStateProperty>().Should().Be(!empty);
            element.ExecutionActivityLease.Should().BeNull();
        }
    }

    private static TaskCompletionSource<bool> NewPublicationGate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task CompletePublicationWithoutPostingAsync(Func<Task> publish, TaskCompletionSource<bool> releasePublication)
    {
        var context = new Mock<SynchronizationContext> { CallBase = true };
        SynchronizationContext? previousContext = SynchronizationContext.Current;
        Task operation;
        bool wasPending;
        SynchronizationContext.SetSynchronizationContext(context.Object);
        try
        {
            operation = publish();
            wasPending = !operation.IsCompleted;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
            releasePublication.SetResult(true);
        }

        await operation;
        wasPending.Should().BeTrue("the recorder must await message publication");
        context.Invocations.Select(invocation => invocation.Method.Name).Should().NotContain(nameof(SynchronizationContext.Post));
    }

    private static TestNode ResultNode(UnitTestOutcome outcome)
        => MSTestTestNodeConverter.ToResultTestNode(CreateElement(), new FrameworkTestResult { Outcome = outcome }, DateTimeOffset.Now, DateTimeOffset.Now, isTrxEnabled: false, new MSTestSettings());

    private static ExecuteRequestContext CreateExecuteRequestContext(
        IMessageBus messageBus,
        TestExecutionActivityBroker broker)
        => new(
            Mock.Of<IRequest>(),
            messageBus,
            Mock.Of<IExecuteRequestCompletionNotifier>(),
            CancellationToken.None,
            broker);

    private sealed class CapturingMessageBus(Func<Task>? onPublish = null) : IMessageBus
    {
        public List<IData> Published { get; } = [];

        public async Task PublishAsync(IDataProducer dataProducer, IData data)
        {
            Published.Add(data);
            if (onPublish is not null)
            {
                await onPublish().ConfigureAwait(false);
            }
        }
    }

    private sealed class StubDataProducer : IDataProducer
    {
        public Type[] DataTypesProduced { get; } = [typeof(TestNodeUpdateMessage)];

        public string Uid => "stub";

        public string Version => "1.0.0";

        public string DisplayName => "Stub";

        public string Description => "Stub data producer for tests.";

        public Task<bool> IsEnabledAsync() => Task.FromResult(true);
    }
}
