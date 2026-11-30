// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;

using FrameworkTestResult = Microsoft.VisualStudio.TestTools.UnitTesting.TestResult;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Builds Microsoft.Testing.Platform <see cref="TestNode"/>s directly from MSTest's neutral execution model
/// (<see cref="UnitTestElement"/> and the framework <see cref="FrameworkTestResult"/>), without going through the
/// VSTest object model (<c>TestCase</c>/<c>TestResult</c>) or the VSTest bridge.
/// </summary>
/// <remarks>
/// This mirrors, field-for-field, the mapping that the VSTest bridge performed in
/// <c>ObjectModelConverters.ToTestNode</c> (combined with <c>UnitTestElementExtensions.ToTestCase</c>,
/// <c>TestResultExtensions.ToTestResult</c> and the bridge's <c>AddAdditionalProperties</c>), so
/// switching MSTest to a native Microsoft.Testing.Platform integration produces identical <see cref="TestNode"/>s.
/// MSTest does not use the <c>vstestProvider</c> named-feature capability, so the VSTest provider properties the
/// bridge conditionally emits are intentionally not reproduced here.
/// </remarks>
[SuppressMessage("ApiDesign", "RS0030:Do not use banned APIs", Justification = "We can use MTP from this folder")]
internal static partial class MSTestTestNodeConverter
{
    /// <summary>
    /// Builds a discovered-state <see cref="TestNode"/> for a discovered test.
    /// </summary>
    public static TestNode ToDiscoveredTestNode(UnitTestElement element, bool isTrxEnabled)
    {
        TestNode testNode = CreateBaseTestNode(element, isTrxEnabled, displayNameOverride: null, out _);
        testNode.Properties.Add(DiscoveredTestNodeStateProperty.CachedInstance);
        return testNode;
    }

    public static TestNodeUid GetAssemblyTestNodeUid(UnitTestElement element)
    {
        string assemblyName = element.TestMethod.AssemblyName;
        return new TestNodeUid($"mstest-assembly:{assemblyName.Length}:{assemblyName}");
    }

    public static TestNodeUid GetClassTestNodeUid(UnitTestElement element)
    {
        TestMethod testMethod = element.TestMethod;
        string assemblyName = testMethod.AssemblyName;
        string className = testMethod.FullClassName;
        return new TestNodeUid($"mstest-class:{assemblyName.Length}:{assemblyName}:{className.Length}:{className}");
    }

    public static TestNode ToAssemblyTestNode(UnitTestElement element)
    {
        string assemblyName = element.TestMethod.AssemblyName;
        return CreateGroupNode(
            GetAssemblyTestNodeUid(element),
            System.IO.Path.GetFileNameWithoutExtension(assemblyName));
    }

    public static TestNode ToClassTestNode(UnitTestElement element)
        => CreateGroupNode(GetClassTestNodeUid(element), element.TestMethod.FullClassName);

    public static TestNode ToFixtureCleanupTestNode(UnitTestElement element, FrameworkTestResult result, bool isTrxEnabled, MSTestSettings settings)
    {
        TestNodeUid uid = result.CleanupKind switch
        {
            TestResultCleanupKind.ClassCleanup => GetClassTestNodeUid(element),
            TestResultCleanupKind.AssemblyCleanup => GetAssemblyTestNodeUid(element),
            _ => throw new ArgumentOutOfRangeException(nameof(result), result.CleanupKind, "The result is not a fixture cleanup failure."),
        };
        string displayName = result.DisplayName
            ?? (result.CleanupKind == TestResultCleanupKind.ClassCleanup
                ? $"{element.TestMethod.FullClassName} ClassCleanup"
                : $"{System.IO.Path.GetFileNameWithoutExtension(element.TestMethod.AssemblyName)} AssemblyCleanup");
        var testNode = new TestNode { Uid = uid, DisplayName = displayName };
        testNode.Properties.Add(new SerializableKeyValuePairStringProperty("node-type", "group"));

        string? errorMessage = result.ExceptionMessage ?? result.IgnoreReason;
        string? errorStackTrace = result.ExceptionStackTrace;
        AddOutcome(testNode, UnitTestOutcomeHelper.ToTestOutcome(result.Outcome, settings), errorMessage, errorStackTrace);

        if (result.ExceptionExpectedText is not null || result.ExceptionActualText is not null)
        {
            testNode.Properties.Add(new AssertionFailureProperty(result.ExceptionExpectedText, result.ExceptionActualText));
        }

        if (isTrxEnabled)
        {
            if (!StringEx.IsNullOrEmpty(errorMessage) || !StringEx.IsNullOrEmpty(errorStackTrace))
            {
                testNode.Properties.Add(new TrxExceptionProperty(errorMessage, errorStackTrace));
            }

            testNode.Properties.Add(new TrxTestDefinitionName(displayName));
            testNode.Properties.Add(new TrxFullyQualifiedTypeNameProperty(element.TestMethod.FullClassName));
        }

        AddMessagesAndOutput(testNode, result, isTrxEnabled);
        AddAttachments(testNode, result);
        return testNode;
    }

    /// <summary>
    /// Builds an in-progress-state <see cref="TestNode"/> reported when a test starts executing.
    /// </summary>
    public static TestNode ToInProgressTestNode(UnitTestElement element, bool isTrxEnabled)
    {
        TestNode testNode = CreateBaseTestNode(element, isTrxEnabled, displayNameOverride: null, out _);
        testNode.Properties.Add(InProgressTestNodeStateProperty.CachedInstance);
        return testNode;
    }

    /// <summary>
    /// Builds a state-neutral node update that signals execution completed without producing a result.
    /// </summary>
    public static TestNode ToEmptyResultTestNode(UnitTestElement element, bool isTrxEnabled)
    {
        TestNode testNode = CreateBaseTestNode(element, isTrxEnabled, displayNameOverride: null, out _);
        testNode.Properties.Add(TestNodeExecutionCompletedProperty.CachedInstance);
        return testNode;
    }

    /// <summary>
    /// Builds a completed <see cref="TestNode"/> carrying the outcome, timing, output and (optionally) TRX
    /// properties for a single executed test result.
    /// </summary>
    public static TestNode ToResultTestNode(UnitTestElement element, FrameworkTestResult result, DateTimeOffset startTime, DateTimeOffset endTime, bool isTrxEnabled, MSTestSettings settings)
    {
        TestNode testNode = CreateBaseTestNode(element, isTrxEnabled, result.DisplayName, out BaseTestNodeData baseData);

        // Mirror TestResultExtensions.ToTestResult: the reported error message prefers the exception message and
        // falls back to the ignore reason; the stack trace comes straight from the framework result.
        string? errorMessage = result.ExceptionMessage ?? result.IgnoreReason;
        string? errorStackTrace = result.ExceptionStackTrace;
        var outcome = UnitTestOutcomeHelper.ToTestOutcome(result.Outcome, settings);

        AddOutcome(testNode, outcome, errorMessage, errorStackTrace);

        // Surface the structured assertion values so consumers can render an expected-vs-actual diff. They
        // cannot be read back from the reported exception: AddOutcome reports a synthetic
        // MSTestTestNodeException built from the message and stack trace strings, not the original
        // AssertFailedException.
        if (result.ExceptionExpectedText is not null || result.ExceptionActualText is not null)
        {
            testNode.Properties.Add(new AssertionFailureProperty(result.ExceptionExpectedText, result.ExceptionActualText));
        }

        if (isTrxEnabled)
        {
            AddTrxResultProperties(testNode, baseData, errorMessage, errorStackTrace);
        }

        AddMessagesAndOutput(testNode, result, isTrxEnabled);

        testNode.Properties.Add(new TimingProperty(new(startTime, endTime, result.Duration), []));

        // Surface an in-process retry (MSTest's [Retry]) so the platform can tell the attempts of one test apart
        // instead of seeing repeated results for the same uid. Only added when a retry actually happened, so a
        // regular test node is byte-identical to before.
        if (result.RetryAttemptNumber > 1 || result.IsSupersededRetryAttempt)
        {
            testNode.Properties.Add(new RetryAttemptProperty(result.RetryAttemptNumber, result.IsSupersededRetryAttempt));
        }

        AddAttachments(testNode, result);

        return testNode;
    }

    private static TestNode CreateBaseTestNode(UnitTestElement element, bool isTrxEnabled, string? displayNameOverride, out BaseTestNodeData baseData)
    {
        baseData = BaseTestNodeDataCache.GetValue(element, BaseTestNodeData.Create);

        TestNode testNode = new()
        {
            Uid = baseData.Uid,
            DisplayName = displayNameOverride ?? baseData.DisplayName,
        };

        baseData.AddProperties(testNode.Properties, isTrxEnabled);

        return testNode;
    }

    private static TestNode CreateGroupNode(TestNodeUid uid, string displayName)
    {
        var testNode = new TestNode { Uid = uid, DisplayName = displayName };
        testNode.Properties.Add(new SerializableKeyValuePairStringProperty("node-type", "group"));
        return testNode;
    }
}
