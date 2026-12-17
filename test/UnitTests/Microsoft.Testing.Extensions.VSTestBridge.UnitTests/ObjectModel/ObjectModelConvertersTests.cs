// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Extensions.VSTestBridge.ObjectModel;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.ServerMode;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.TestHost;
using Microsoft.VisualStudio.TestPlatform.ObjectModel;

using TestResult = Microsoft.VisualStudio.TestPlatform.ObjectModel.TestResult;

namespace Microsoft.Testing.Extensions.VSTestBridge.UnitTests.ObjectModel;

[TestClass]
public sealed class ObjectModelConvertersTests
{
    private static readonly IClientInfo ClientInfo = new ClientInfoService(WellKnownClients.VisualStudio, "1.0.0", new ClientCapabilitiesService(DeclaredIsStateful: false));
    private static readonly TestProperty OriginalExecutorUriProperty = TestProperty.Register(
        VSTestTestNodeProperties.OriginalExecutorUriPropertyName,
        VSTestTestNodeProperties.OriginalExecutorUriPropertyName,
        typeof(Uri),
        typeof(TestCase));

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ToTestNode_WhenTestCaseHasDisplayName_TestNodeDisplayNameUsesIt(bool useFullyQualifiedNameAsUid)
    {
        TestCase testCase = new("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs")
        {
            DisplayName = "MyDisplayName",
        };
        var testNode = testCase.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        Assert.AreEqual("MyDisplayName", testNode.DisplayName);
        Assert.AreEqual(useFullyQualifiedNameAsUid ? "SomeFqn" : testCase.Id.ToString(), testNode.Uid.Value);
    }

    [TestMethod]
    public void ToTestNode_WhenTestCaseHasNoDisplayName_TestNodeDisplayNameUsesIt()
    {
        TestCase testCase = new("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs");
        var testNode = testCase.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        Assert.AreEqual("SomeFqn", testNode.DisplayName);
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultHasDisplayName_TestNodeDisplayNameUsesResultValue()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs")
        {
            DisplayName = "DiscoveryDisplayName",
        })
        {
            DisplayName = "ExecutionDisplayName",
        };

        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        Assert.AreEqual("ExecutionDisplayName", testNode.DisplayName);
    }

    [TestMethod]
    public void ToTestNode_InvokesAdditionalPropertiesCallbackWithConvertedObjects()
    {
        var testCase = new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs");
        TestNode? capturedTestNode = null;
        TestCase? capturedTestCase = null;

        var testNode = testCase.ToTestNode(
            isTrxEnabled: false,
            useFullyQualifiedNameAsUid: false,
            (node, source) => (capturedTestNode, capturedTestCase) = (node, source),
            null,
            new ConsoleCommandLineOptions(),
            ClientInfo);

        Assert.AreSame(testNode, capturedTestNode);
        Assert.AreSame(testCase, capturedTestCase);
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultHasCodeFilePath_SetsTestFileLocationProperty()
    {
        TestResult testResult = new(new("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs")
        {
            CodeFilePath = "FilePath",
            LineNumber = 42,
        });
        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);
        TestFileLocationProperty location = testNode.Properties.Single<TestFileLocationProperty>();
        Assert.AreEqual("FilePath", location.FilePath);
        Assert.AreEqual(new LinePosition(42, -1), location.LineSpan.Start);
        Assert.AreEqual(new LinePosition(42, -1), location.LineSpan.End);
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultOutcomeIsFailed_TestNodePropertiesContainFailedTestNodeStateProperty()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            Outcome = TestOutcome.Failed,
            ErrorMessage = "SomeErrorMessage",
            ErrorStackTrace = "SomeStackTrace",
        };
        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        FailedTestNodeStateProperty[] failedTestNodeStateProperties = [.. testNode.Properties.OfType<FailedTestNodeStateProperty>()];
        Assert.HasCount(1, failedTestNodeStateProperties);
        Assert.IsInstanceOfType<VSTestException>(failedTestNodeStateProperties[0].Exception);
        Assert.AreEqual(testResult.ErrorStackTrace, failedTestNodeStateProperties[0].Exception!.StackTrace);
        Assert.AreEqual(testResult.ErrorMessage, failedTestNodeStateProperties[0].Exception!.Message);
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultHasMSTestDiscovererTestCategoryTestProperty_TestNodePropertiesContainTheCategoryInTraits()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"));
#pragma warning disable CS0618 // Type or member is obsolete
        var testCategoryProperty = TestProperty.Register("MSTestDiscoverer.TestCategory", "Label", typeof(string[]), TestPropertyAttributes.Trait, typeof(TestCase));
#pragma warning restore CS0618 // Type or member is obsolete
        testResult.SetPropertyValue<string[]>(testCategoryProperty, ["category1"]);

        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, new NamedFeatureCapabilityWithVSTestProvider(), new ServerModeCommandLineOptions(), ClientInfo);

        TestMetadataProperty[] testMetadatas = [.. testNode.Properties.OfType<TestMetadataProperty>()];
        Assert.HasCount(1, testMetadatas);
        Assert.AreEqual("category1", testMetadatas[0].Key);
        Assert.AreEqual(string.Empty, testMetadatas[0].Value);
    }

    [TestMethod]
    public void ToTestNode_WhenTestCaseHasCategory_CopiesCategoryFromDiscoveryObject()
    {
        var testCase = new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs");
#pragma warning disable CS0618 // Type or member is obsolete
        var testCategoryProperty = TestProperty.Register("Discovery.Category", "Label", typeof(string[]), TestPropertyAttributes.Trait, typeof(TestCase));
#pragma warning restore CS0618 // Type or member is obsolete
        testCase.SetPropertyValue<string[]>(testCategoryProperty, ["discovery-category"]);

        var testNode = testCase.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        TestMetadataProperty metadata = testNode.Properties.Single<TestMetadataProperty>();
        Assert.AreEqual("discovery-category", metadata.Key);
        Assert.AreEqual(string.Empty, metadata.Value);
    }

    [TestMethod]
    public void ToTestNode_WhenStringArrayPropertyIsNotATrait_DoesNotCopyItAsMetadata()
    {
        var testCase = new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs");
        var nonTraitProperty = TestProperty.Register("NonTrait.StringArray", "Label", typeof(string[]), typeof(TestCase));
        testCase.SetPropertyValue<string[]>(nonTraitProperty, ["not-a-category"]);

        var testNode = testCase.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        Assert.IsEmpty(testNode.Properties.OfType<TestMetadataProperty>());
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultHasMSTestDiscovererTestCategoryTestPropertyWithTrxEnabled_TestNodePropertiesContainTrxCategoriesProperty()
    {
        TestResult testResult = new(new TestCase("assembly.class.SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"));
#pragma warning disable CS0618 // Type or member is obsolete
        var testCategoryProperty = TestProperty.Register("MSTestDiscoverer.TestCategory", "Label", typeof(string[]), TestPropertyAttributes.Trait, typeof(TestCase));
#pragma warning restore CS0618 // Type or member is obsolete
        testResult.SetPropertyValue<string[]>(testCategoryProperty, ["category1"]);

        var testNode = testResult.ToTestNode(isTrxEnabled: true, useFullyQualifiedNameAsUid: false, static (_, _) => { }, new NamedFeatureCapabilityWithVSTestProvider(), new ServerModeCommandLineOptions(), ClientInfo);

        TrxCategoriesProperty[] trxCategoriesProperty = [.. testNode.Properties.OfType<TrxCategoriesProperty>()];
        Assert.HasCount(1, trxCategoriesProperty);
        Assert.HasCount(1, trxCategoriesProperty[0].Categories);
        Assert.AreEqual("category1", trxCategoriesProperty[0].Categories[0]);
    }

    [TestMethod]
    public void ToTestNode_WhenTestCaseHasMSTestDependencies_CopiesThemAsSerializableProperties()
    {
        var testCase = new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs");
#pragma warning disable CS0618 // Type or member is obsolete
        var dependenciesProperty = TestProperty.Register(
            "MSTestDiscoverer.Dependencies",
            "Dependencies",
            typeof(string[]),
            TestPropertyAttributes.Hidden,
            typeof(TestCase));
#pragma warning restore CS0618 // Type or member is obsolete
        testCase.SetPropertyValue<string[]>(dependenciesProperty, ["SMy.Namespace.Setup\nInitialize", "P\nWarmup"]);

        var testNode = testCase.ToTestNode(
            isTrxEnabled: false,
            useFullyQualifiedNameAsUid: false,
            static (_, _) => { },
            null,
            new ConsoleCommandLineOptions(),
            ClientInfo);

        SerializableKeyValuePairStringProperty[] dependencies =
        [
            .. testNode.Properties
                .OfType<SerializableKeyValuePairStringProperty>()
                .Where(static property => property.Key == "mstest.TestCase.Dependency"),
        ];
        Assert.HasCount(2, dependencies);
        string[] dependencyValues =
        [
            .. dependencies
                .Select(static property => property.Value)
                .OrderBy(static value => value, StringComparer.Ordinal),
        ];
        Assert.AreSequenceEqual(["P\nWarmup", "SMy.Namespace.Setup\nInitialize"], dependencyValues);
    }

    [TestMethod]
    public void ToTestNode_WhenMSTestDependenciesExceedBounds_CapsTransportedMetadata()
    {
        var testCase = new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs");
#pragma warning disable CS0618 // Type or member is obsolete
        var dependenciesProperty = TestProperty.Register(
            "MSTestDiscoverer.Dependencies",
            "Dependencies",
            typeof(string[]),
            TestPropertyAttributes.Hidden,
            typeof(TestCase));
#pragma warning restore CS0618 // Type or member is obsolete
        string oversizedDependency = "S" + new string('x', 1024);
        testCase.SetPropertyValue<string[]>(
            dependenciesProperty,
            [oversizedDependency, .. Enumerable.Range(0, 40).Select(static index => $"SNamespace.Type\nMethod{index}")]);

        var testNode = testCase.ToTestNode(
            isTrxEnabled: false,
            useFullyQualifiedNameAsUid: false,
            static (_, _) => { },
            null,
            new ConsoleCommandLineOptions(),
            ClientInfo);

        string[] dependencyValues =
        [
            .. testNode.Properties
                .OfType<SerializableKeyValuePairStringProperty>()
                .Where(static property => property.Key == "mstest.TestCase.Dependency")
                .Select(static property => property.Value),
        ];
        Assert.HasCount(32, dependencyValues);
        Assert.DoesNotContain(oversizedDependency, dependencyValues);
        Assert.Contains("SNamespace.Type\nMethod31", dependencyValues);
    }

    [TestMethod]
    public void ToTestNode_WhenMSTestDependencyIsExactlyMaximumLength_CopiesIt()
    {
        var testCase = new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs");
#pragma warning disable CS0618 // Type or member is obsolete
        var dependenciesProperty = TestProperty.Register(
            "MSTestDiscoverer.Dependencies",
            "Dependencies",
            typeof(string[]),
            TestPropertyAttributes.Hidden,
            typeof(TestCase));
#pragma warning restore CS0618 // Type or member is obsolete
        string maximumLengthDependency = new('x', 1024);
        testCase.SetPropertyValue<string[]>(dependenciesProperty, [maximumLengthDependency]);

        var testNode = testCase.ToTestNode(
            isTrxEnabled: false,
            useFullyQualifiedNameAsUid: false,
            static (_, _) => { },
            null,
            new ConsoleCommandLineOptions(),
            ClientInfo);

        SerializableKeyValuePairStringProperty dependency = Assert.ContainsSingle(
            testNode.Properties.OfType<SerializableKeyValuePairStringProperty>());
        Assert.AreEqual(maximumLengthDependency, dependency.Value);
    }

    [TestMethod]
    public void ToTestNode_WhenTestCaseHasOriginalExecutorUriProperty_TestNodePropertiesContainItInSerializableKeyValuePairStringProperty()
    {
        var testCase = new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs");
        var originalExecutorUriProperty = TestProperty.Register(
        VSTestTestNodeProperties.OriginalExecutorUriPropertyName, VSTestTestNodeProperties.OriginalExecutorUriPropertyName, typeof(Uri), typeof(TestCase));

        testCase.SetPropertyValue<Uri>(originalExecutorUriProperty, new Uri("https://vs.com/"));

        var testNode = testCase.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, new NamedFeatureCapabilityWithVSTestProvider(), new ServerModeCommandLineOptions(), ClientInfo);

        SerializableKeyValuePairStringProperty[] serializableKeyValuePairStringProperty = [.. testNode.Properties.OfType<SerializableKeyValuePairStringProperty>()];
        Assert.HasCount(3, serializableKeyValuePairStringProperty);
        Assert.AreEqual(VSTestTestNodeProperties.OriginalExecutorUriPropertyName, serializableKeyValuePairStringProperty[0].Key);
        Assert.AreEqual("https://vs.com/", serializableKeyValuePairStringProperty[0].Value);
    }

    [TestMethod]
    public void ToTestNode_WhenVisualStudioClientPredatesLocationSupport_AddsLegacyLocationProperties()
    {
        var testCase = new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs")
        {
            CodeFilePath = "TestFile.cs",
            LineNumber = 42,
        };
        var clientInfo = new ClientInfoService(WellKnownClients.VisualStudio, "1.0.0", new ClientCapabilitiesService(DeclaredIsStateful: false));

        var testNode = testCase.ToTestNode(
            isTrxEnabled: false,
            useFullyQualifiedNameAsUid: false,
            static (_, _) => { },
            new NamedFeatureCapabilityWithVSTestProvider(),
            new ServerModeCommandLineOptions(),
            clientInfo);

        SerializableKeyValuePairStringProperty[] properties = [.. testNode.Properties.OfType<SerializableKeyValuePairStringProperty>()];
        Assert.Contains(property => property.Key == "vstest.TestCase.CodeFilePath" && property.Value == "TestFile.cs", properties);
        Assert.Contains(property => property.Key == "vstest.TestCase.LineNumber" && property.Value == "42", properties);
    }

    [TestMethod]
    public void ToTestNode_WhenVisualStudioClientSupportsLocation_DoesNotAddLegacyLocationProperties()
    {
        var testCase = new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs")
        {
            CodeFilePath = "TestFile.cs",
            LineNumber = 42,
        };
        var clientInfo = new ClientInfoService(WellKnownClients.VisualStudio, "1.0.1", new ClientCapabilitiesService(DeclaredIsStateful: false));

        var testNode = testCase.ToTestNode(
            isTrxEnabled: false,
            useFullyQualifiedNameAsUid: false,
            static (_, _) => { },
            new NamedFeatureCapabilityWithVSTestProvider(),
            new ServerModeCommandLineOptions(),
            clientInfo);

        SerializableKeyValuePairStringProperty[] properties = [.. testNode.Properties.OfType<SerializableKeyValuePairStringProperty>()];
        Assert.DoesNotContain(property => property.Key is "vstest.TestCase.CodeFilePath" or "vstest.TestCase.LineNumber", properties);
    }

    [TestMethod]
    public void ToTestNode_WhenNonVisualStudioClientPredatesLocationSupport_DoesNotAddLegacyLocationProperties()
    {
        var testCase = new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs")
        {
            CodeFilePath = "TestFile.cs",
            LineNumber = 42,
        };
        var clientInfo = new ClientInfoService("custom-client", "1.0.0", new ClientCapabilitiesService(DeclaredIsStateful: false));

        var testNode = testCase.ToTestNode(
            isTrxEnabled: false,
            useFullyQualifiedNameAsUid: false,
            static (_, _) => { },
            new NamedFeatureCapabilityWithVSTestProvider(),
            new ServerModeCommandLineOptions(),
            clientInfo);

        SerializableKeyValuePairStringProperty[] properties = [.. testNode.Properties.OfType<SerializableKeyValuePairStringProperty>()];
        Assert.DoesNotContain(property => property.Key is "vstest.TestCase.CodeFilePath" or "vstest.TestCase.LineNumber", properties);
    }

    [TestMethod]
    public void ToTestNode_WhenVSTestProviderCapabilityIsSupportedWithoutServerMode_DoesNotAddVSTestProviderProperties()
    {
        var testCase = new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs");

        var testNode = testCase.ToTestNode(
            isTrxEnabled: false,
            useFullyQualifiedNameAsUid: false,
            static (_, _) => { },
            new NamedFeatureCapabilityWithVSTestProvider(),
            new ConsoleCommandLineOptions(),
            ClientInfo);

        Assert.IsEmpty(testNode.Properties.OfType<SerializableKeyValuePairStringProperty>());
    }

    [TestMethod]
    public void ToTestNode_WhenDotNetTestPipeOptionIsSet_DoesNotAddVSTestProviderProperties()
    {
        var testCase = new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs");

        var testNode = testCase.ToTestNode(
            isTrxEnabled: false,
            useFullyQualifiedNameAsUid: false,
            static (_, _) => { },
            new NamedFeatureCapabilityWithVSTestProvider(),
            new ServerAndDotNetTestPipeCommandLineOptions(),
            ClientInfo);

        Assert.IsEmpty(testNode.Properties.OfType<SerializableKeyValuePairStringProperty>());
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultHasFullyQualifiedTypeAndTrxEnabled_TestNodeHasFullyQualifiedTypeName()
    {
        TestResult testResult = new(new TestCase("assembly.class.test", new("executor://uri", UriKind.Absolute), "source.cs"));

        var testNode = testResult.ToTestNode(isTrxEnabled: true, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        Assert.AreEqual(0, testNode.Properties.OfType<TrxExceptionProperty>()?.Length);
        Assert.AreEqual("assembly.class", testNode.Properties.Single<TrxFullyQualifiedTypeNameProperty>().FullyQualifiedTypeName);
    }

    [TestMethod]
    [DataRow("", "Container+Tests")]
    [DataRow("Actual.Namespace", "Actual.Namespace.Container+Tests")]
    public void ToTestNode_WhenTrxEnabled_UsesMethodIdentifierInsteadOfTestCaseName(string testNamespace, string expectedTypeName)
    {
        TestResult testResult = new(new TestCase("Fallback.Type.Test", new("executor://uri", UriKind.Absolute), "source.cs"));

        var testNode = testResult.ToTestNode(
            isTrxEnabled: true,
            useFullyQualifiedNameAsUid: false,
            (node, _) => node.Properties.Add(new TestMethodIdentifierProperty("TestAssembly", testNamespace, "Container+Tests", "Test", 0, [], "System.Void")),
            null,
            new ConsoleCommandLineOptions(),
            ClientInfo);

        TrxFullyQualifiedTypeNameProperty typeName = Assert.ContainsSingle(testNode.Properties.OfType<TrxFullyQualifiedTypeNameProperty>());
        Assert.AreEqual(expectedTypeName, typeName.FullyQualifiedTypeName);
    }

    [TestMethod]
    public void ToTestNode_WhenTrxEnabledAndOnlyErrorMessageIsSet_AddsTrxException()
    {
        TestResult testResult = new(new TestCase("assembly.class.test", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            ErrorMessage = "error message",
        };

        var testNode = testResult.ToTestNode(isTrxEnabled: true, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        TrxExceptionProperty exception = testNode.Properties.Single<TrxExceptionProperty>();
        Assert.AreEqual("error message", exception.Message);
        Assert.IsNull(exception.StackTrace);
    }

    [TestMethod]
    public void ToTestNode_WhenTrxEnabled_UsesTestCaseDisplayNameForDefinition()
    {
        TestResult testResult = new(new TestCase("assembly.class.test", new("executor://uri", UriKind.Absolute), "source.cs")
        {
            DisplayName = "Test case display name",
        })
        {
            DisplayName = "Result display name",
        };

        var testNode = testResult.ToTestNode(isTrxEnabled: true, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        Assert.AreEqual("Test case display name", testNode.Properties.Single<TrxTestDefinitionName>().TestDefinitionName);
    }

    [TestMethod]
    public void ToTestNode_WhenTrxEnabledWithoutMessages_AddsEmptyTrxMessages()
    {
        TestResult testResult = new(new TestCase("assembly.class.test", new("executor://uri", UriKind.Absolute), "source.cs"));

        var testNode = testResult.ToTestNode(isTrxEnabled: true, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        Assert.IsEmpty(testNode.Properties.Single<TrxMessagesProperty>().Messages);
    }

    [TestMethod]
    public void ToTestNode_WhenTrxEnabledWithMessages_PreservesMessageTypesTextAndOrder()
    {
        TestResult testResult = new(new TestCase("assembly.class.test", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            Messages =
            {
                new TestResultMessage(TestResultMessage.StandardOutCategory, "output"),
                new TestResultMessage(TestResultMessage.DebugTraceCategory, "trace"),
                new TestResultMessage(TestResultMessage.StandardErrorCategory, "error"),
            },
        };

        var testNode = testResult.ToTestNode(isTrxEnabled: true, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        TrxMessage[] messages = testNode.Properties.Single<TrxMessagesProperty>().Messages;
        Assert.AreSequenceEqual(
            [(typeof(StandardOutputTrxMessage), "output"), (typeof(DebugOrTraceTrxMessage), "trace"), (typeof(StandardErrorTrxMessage), "error")],
            messages.Select(static message => (message.GetType(), message.Message)));
    }

    [TestMethod]
    public void ToTestNode_WhenTrxDisabled_IgnoresUnknownMessageCategory()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            Messages = { new TestResultMessage("custom-category", "message") },
        };

        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        Assert.IsEmpty(testNode.Properties.OfType<TrxMessagesProperty>());
    }

    [TestMethod]
    public void ToTestNode_WhenArgumentsContainDots_ParsesTypeBeforeOpeningParenthesis()
    {
        TestResult testResult = new(new TestCase(
            "Namespace.Class.TestMethod(.argument.with.dots)",
            new("executor://uri", UriKind.Absolute),
            "source.cs"));

        var testNode = testResult.ToTestNode(isTrxEnabled: true, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        Assert.AreEqual("Namespace.Class", testNode.Properties.Single<TrxFullyQualifiedTypeNameProperty>().FullyQualifiedTypeName);
    }

    [TestMethod]
    public void ToTestNode_WhenFullyQualifiedNameStartsWithParenthesis_UsesLastDot()
    {
        TestResult testResult = new(new TestCase(
            "(argument).Namespace.Class.TestMethod",
            new("executor://uri", UriKind.Absolute),
            "source.cs"));

        var testNode = testResult.ToTestNode(isTrxEnabled: true, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        Assert.AreEqual("(argument).Namespace.Class", testNode.Properties.Single<TrxFullyQualifiedTypeNameProperty>().FullyQualifiedTypeName);
    }

    [TestMethod]
    public void ToTestNode_WhenFullyQualifiedNameStartsWithDot_Throws()
    {
        TestResult testResult = new(new TestCase(".TestMethod", new("executor://uri", UriKind.Absolute), "source.cs"));

        Assert.ThrowsExactly<InvalidOperationException>(
            () => testResult.ToTestNode(isTrxEnabled: true, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo));
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultHasNoFullyQualifiedTypeAndTrxEnabled_Throws()
    {
        TestResult testResult = new(new TestCase("test", new("executor://uri", UriKind.Absolute), "source.cs"));

        string errorMessage = Assert.ThrowsExactly<InvalidOperationException>(() => testResult.ToTestNode(isTrxEnabled: true, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo)).Message;

        Assert.Contains("Unable to parse fully qualified type name from test case: ", errorMessage);
    }

    [TestMethod]
    public void ToTestNode_FromTestResult_TestNodePropertiesContainCorrectTimingProperty()
    {
        var startTime = new DateTime(1996, 8, 22, 20, 30, 5);
        var endTime = new DateTime(1996, 8, 22, 20, 31, 5);
        var duration = new TimeSpan(0, 1, 0);

        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            StartTime = startTime,
            EndTime = endTime,
            Duration = duration,
        };
        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);
        var testResultTimingProperty = new TimingProperty(new(startTime, endTime, duration), []);

        Assert.AreEqual<TimingProperty>(testNode.Properties.OfType<TimingProperty>()[0], testResultTimingProperty);
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultOutcomeIsNotFoundWithoutSetErrorMessage_TestNodePropertiesContainErrorTestNodeStatePropertyWithDefaultErrorMessage()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            Outcome = TestOutcome.NotFound,
            ErrorStackTrace = "SomeStackTrace",
        };
        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        ErrorTestNodeStateProperty[] errorTestNodeStateProperties = [.. testNode.Properties.OfType<ErrorTestNodeStateProperty>()];
        Assert.HasCount(1, errorTestNodeStateProperties);
        Assert.IsInstanceOfType<VSTestException>(errorTestNodeStateProperties[0].Exception);
        Assert.AreEqual(testResult.ErrorStackTrace, errorTestNodeStateProperties[0].Exception!.StackTrace);
        Assert.Contains("Not found", errorTestNodeStateProperties[0].Exception!.Message);
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultOutcomeIsNotFoundWithErrorMessage_UsesProvidedMessage()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            Outcome = TestOutcome.NotFound,
            ErrorMessage = "Adapter-specific not found message",
        };

        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        ErrorTestNodeStateProperty property = testNode.Properties.Single<ErrorTestNodeStateProperty>();
        Assert.AreEqual("Adapter-specific not found message", property.Exception!.Message);
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultOutcomeIsSkipped_TestNodePropertiesContainSkippedTestNodeStateProperty()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            Outcome = TestOutcome.Skipped,
        };
        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        SkippedTestNodeStateProperty[] skipTestNodeStateProperties = [.. testNode.Properties.OfType<SkippedTestNodeStateProperty>()];
        Assert.HasCount(1, skipTestNodeStateProperties);
        Assert.AreSame(SkippedTestNodeStateProperty.CachedInstance, skipTestNodeStateProperties[0]);
        Assert.IsNull(skipTestNodeStateProperties[0].Explanation);
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultOutcomeIsSkippedWithErrorMessage_UsesMessageAsExplanation()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            Outcome = TestOutcome.Skipped,
            ErrorMessage = "Skip reason",
        };

        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        SkippedTestNodeStateProperty property = testNode.Properties.Single<SkippedTestNodeStateProperty>();
        Assert.AreNotSame(SkippedTestNodeStateProperty.CachedInstance, property);
        Assert.AreEqual("Skip reason", property.Explanation);
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultOutcomeIsNone_TestNodePropertiesContainSkippedTestNodeStateProperty()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            Outcome = TestOutcome.None,
        };
        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        SkippedTestNodeStateProperty[] skipTestNodeStateProperties = [.. testNode.Properties.OfType<SkippedTestNodeStateProperty>()];
        Assert.HasCount(1, skipTestNodeStateProperties);
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultOutcomeIsPassed_TestNodePropertiesContainPassedTestNodeStateProperty()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            Outcome = TestOutcome.Passed,
        };
        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        PassedTestNodeStateProperty[] passedTestNodeStateProperties = [.. testNode.Properties.OfType<PassedTestNodeStateProperty>()];
        Assert.HasCount(1, passedTestNodeStateProperties);
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultOutcomeIsUnsupported_ReportsTheRejectedValue()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            Outcome = (TestOutcome)99,
        };

        NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
            () => testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo));

        Assert.AreEqual("Unsupported test outcome value '99'", exception.Message);
    }

    [TestMethod]
    public void ToTestNode_WhenTestCaseHasUidAndDisplayNameWithWellKnownClient_TestNodePropertiesContainSerializableKeyValuePairStringPropertyTwice()
    {
        var testCase = new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs");

        var testNode = testCase.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, new NamedFeatureCapabilityWithVSTestProvider(), new ServerModeCommandLineOptions(), ClientInfo);

        SerializableKeyValuePairStringProperty[] errorTestNodeStateProperties = [.. testNode.Properties.OfType<SerializableKeyValuePairStringProperty>()];
        Assert.HasCount(2, errorTestNodeStateProperties);
        Assert.AreEqual("vstest.TestCase.FullyQualifiedName", errorTestNodeStateProperties[0].Key);
        Assert.AreEqual("SomeFqn", errorTestNodeStateProperties[0].Value);
        Assert.AreEqual("vstest.TestCase.Id", errorTestNodeStateProperties[1].Key);
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultHasTraits_TestNodePropertiesContainIt()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            DisplayName = "TestName",
            Traits = { new Trait("key", "value") },
        };

        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, new NamedFeatureCapabilityWithVSTestProvider(), new ServerModeCommandLineOptions(), ClientInfo);

        TestMetadataProperty[] testMetadatas = [.. testNode.Properties.OfType<TestMetadataProperty>()];
        Assert.HasCount(1, testMetadatas);
        Assert.AreEqual("key", testMetadatas[0].Key);
        Assert.AreEqual("value", testMetadatas[0].Value);
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultHasMultipleStandardOutputMessages_JoinsThemIncludingAnEmptyLineForNull()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            DisplayName = "TestName",
            Messages =
            {
                new TestResultMessage(TestResultMessage.StandardOutCategory, "message1"),
                new TestResultMessage(TestResultMessage.StandardOutCategory, null),
                new TestResultMessage(TestResultMessage.StandardOutCategory, "message2"),
            },
        };

        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, new NamedFeatureCapabilityWithVSTestProvider(), new ServerModeCommandLineOptions(), ClientInfo);

        Assert.AreEqual(
            NormalizeLineEndings("""
            message1

            message2
            """),
            NormalizeLineEndings(testNode.Properties.Single<StandardOutputProperty>().StandardOutput));
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultHasMultipleStandardErrorMessages_JoinsThemIncludingAnEmptyLineForNull()
    {
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            DisplayName = "TestName",
            Messages =
            {
                new TestResultMessage(TestResultMessage.StandardErrorCategory, "message1"),
                new TestResultMessage(TestResultMessage.StandardErrorCategory, null),
                new TestResultMessage(TestResultMessage.StandardErrorCategory, "message2"),
            },
        };

        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, new NamedFeatureCapabilityWithVSTestProvider(), new ServerModeCommandLineOptions(), ClientInfo);

        Assert.AreEqual(
            NormalizeLineEndings("""
            message1

            message2
            """),
            NormalizeLineEndings(testNode.Properties.Single<StandardErrorProperty>().StandardError));
    }

    [TestMethod]
    public void ToTestNode_WhenTestResultHasAttachments_PreservesArtifactPathNameAndDescription()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "test output.txt");
        var attachments = new AttachmentSet(new Uri("datacollector://collector"), "Test output");
        attachments.Attachments.Add(new UriDataAttachment(new Uri(path), "Output from the test"));
        TestResult testResult = new(new TestCase("SomeFqn", new("executor://uri", UriKind.Absolute), "source.cs"))
        {
            Attachments = { attachments },
        };

        var testNode = testResult.ToTestNode(isTrxEnabled: false, useFullyQualifiedNameAsUid: false, static (_, _) => { }, null, new ConsoleCommandLineOptions(), ClientInfo);

        FileArtifactProperty artifact = Assert.ContainsSingle(testNode.Properties.OfType<FileArtifactProperty>());
        Assert.AreEqual((path, "Test output", "Output from the test"), (artifact.FileInfo.FullName, artifact.DisplayName, artifact.Description));
    }

    [TestMethod]
    public void FixUpTestCase_WhenOriginalExecutorUriPropertyExists_DoesNotOverwriteIt()
    {
        var originalExecutorUri = new Uri("executor://original");
        var testCase = new TestCase("SomeFqn", new("executor://current"), "source.cs");
        testCase.SetPropertyValue(OriginalExecutorUriProperty, originalExecutorUri);

        testCase.FixUpTestCase();

        Assert.AreEqual(originalExecutorUri, testCase.GetPropertyValue(OriginalExecutorUriProperty));
    }

    [TestMethod]
    public void FixUpTestCase_WhenOriginalExecutorUriPropertyIsMissing_CapturesItExactlyOnce()
    {
        var originalExecutorUri = new Uri("executor://original");
        var testCase = new TestCase("SomeFqn", originalExecutorUri, "source.cs");

        testCase.FixUpTestCase();
        testCase.FixUpTestCase();

        KeyValuePair<TestProperty, object?>[] originalExecutorUriProperties =
            [.. testCase.GetProperties().Where(static property => property.Key.Id == VSTestTestNodeProperties.OriginalExecutorUriPropertyName)];
        Assert.HasCount(1, originalExecutorUriProperties);
        Assert.AreEqual(originalExecutorUri, originalExecutorUriProperties[0].Value);
    }

    [TestMethod]
    public void FixUpTestCase_ReplacesExecutorUriWithVSTestBridgeExecutorUri()
    {
        var testCase = new TestCase("SomeFqn", new("executor://original"), "source.cs");

        testCase.FixUpTestCase();

        Assert.AreEqual(new Uri(Constants.ExecutorUri), testCase.ExecutorUri);
    }

    [TestMethod]
    public void FixUpTestCase_WhenOriginalExecutorUriPropertyHasNullValue_StillTreatsItAsExisting()
    {
        var testCase = new TestCase("SomeFqn", new("executor://original"), "source.cs");
        object? nullValue = null;
        testCase.SetPropertyValue(OriginalExecutorUriProperty, nullValue);

        testCase.FixUpTestCase();

        KeyValuePair<TestProperty, object?>[] originalExecutorUriProperties =
            [.. testCase.GetProperties().Where(static property => property.Key.Id == VSTestTestNodeProperties.OriginalExecutorUriPropertyName)];
        Assert.HasCount(1, originalExecutorUriProperties);
        Assert.IsNull(originalExecutorUriProperties[0].Value);
    }

    private static string NormalizeLineEndings(string value) => value.Replace("\r\n", "\n");

    private sealed class NamedFeatureCapabilityWithVSTestProvider : INamedFeatureCapability
    {
        public bool IsSupported(string featureName) => featureName is JsonRpcStrings.VSTestProviderSupport;
    }

    private sealed class ServerModeCommandLineOptions : ICommandLineOptions
    {
        public bool IsOptionSet(string optionName) => optionName is PlatformCommandLineProvider.ServerOptionKey;

        public bool TryGetOptionArgumentList(string optionName, [NotNullWhen(true)] out string[]? arguments) => throw new NotImplementedException();
    }

    private sealed class ServerAndDotNetTestPipeCommandLineOptions : ICommandLineOptions
    {
        public bool IsOptionSet(string optionName)
            => optionName is PlatformCommandLineProvider.ServerOptionKey or PlatformCommandLineProvider.DotNetTestPipeOptionKey;

        public bool TryGetOptionArgumentList(string optionName, [NotNullWhen(true)] out string[]? arguments) => throw new NotImplementedException();
    }

    private sealed class ConsoleCommandLineOptions : ICommandLineOptions
    {
        public bool IsOptionSet(string optionName) => false;

        public bool TryGetOptionArgumentList(string optionName, [NotNullWhen(true)] out string[]? arguments) => throw new NotImplementedException();
    }
}
