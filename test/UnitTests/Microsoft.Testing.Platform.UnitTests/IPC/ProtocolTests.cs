// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.IPC;
using Microsoft.Testing.Platform.IPC.Models;
using Microsoft.Testing.Platform.IPC.Serializers;
using Microsoft.Testing.Platform.TestHost;

using static Microsoft.Testing.Platform.UnitTests.ProtocolSerializerTestHelper;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
public sealed class ProtocolTests
{
    [TestMethod]
    [DataRow(0)]
    [DataRow(1234)]
    [DataRow(-1)]
    [DataRow(int.MaxValue)]
    [DataRow(int.MinValue)]
    public void TestHostProcessPIDRequestSerializeDeserialize_RoundTripsPID(int pid)
    {
        var message = new TestHostProcessPIDRequest(pid);

        TestHostProcessPIDRequest actual = RoundTrip(new TestHostProcessPIDRequestSerializer(), message);

        Assert.AreEqual(pid, actual.PID);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public void TestHostProcessPIDRequestDeserialize_TruncatedPayloadThrows(int byteCount)
    {
        var stream = new MemoryStream(new byte[byteCount]);

        TargetInvocationException wrapper = Assert.ThrowsExactly<TargetInvocationException>(
            () => Deserialize(new TestHostProcessPIDRequestSerializer(), stream));
        Assert.IsInstanceOfType<EndOfStreamException>(wrapper.InnerException);
    }

    [TestMethod]
    public void TestHostCompletedRequestSerializeDeserialize_PreservesFilteredAndUnfilteredExitCodes()
    {
        var message = new TestHostCompletedRequest(returnCode: 0, unfilteredReturnCode: 2);

        TestHostCompletedRequest actual = RoundTrip(new TestHostCompletedRequestSerializer(), message);

        Assert.AreEqual(0, actual.ExitCode);
        Assert.AreEqual(2, actual.UnfilteredExitCode);
        Assert.IsEmpty(actual.SummaryArtifacts);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("summary description")]
    public void TestHostCompletedRequestSerializeDeserialize_PreservesSummaryArtifact(string? description)
    {
        SessionFileArtifact artifact = new(new SessionUid("session"), new FileInfo("summary.json"), "CI summary", description, "microsoft.testing.github-actions-summary-fragment");
        TestHostCompletedRequest message = new(0, 2, [artifact]);

        TestHostCompletedRequest actual = RoundTrip(new TestHostCompletedRequestSerializer(), message);

        Assert.AreEqual(0, actual.ExitCode);
        Assert.AreEqual(2, actual.UnfilteredExitCode);
        SessionFileArtifact restored = Assert.ContainsSingle(actual.SummaryArtifacts);
        Assert.AreEqual(artifact.SessionUid, restored.SessionUid);
        Assert.AreEqual(artifact.FileInfo.FullName, restored.FileInfo.FullName);
        Assert.AreEqual(artifact.DisplayName, restored.DisplayName);
        Assert.AreEqual(description, restored.Description);
        Assert.AreEqual(artifact.Kind, restored.Kind);
    }

    [TestMethod]
    public void TestHostCompletedRequestDeserialize_LegacyPayloadDefaultsUnfilteredExitCode()
    {
        var stream = new MemoryStream();
        byte[] legacyPayload = BitConverter.GetBytes((int)ExitCode.AtLeastOneTestFailed);
        stream.Write(legacyPayload, 0, legacyPayload.Length);
        stream.Position = 0;

        var actual = (TestHostCompletedRequest)Deserialize(new TestHostCompletedRequestSerializer(), stream);

        Assert.AreEqual((int)ExitCode.AtLeastOneTestFailed, actual.ExitCode);
        Assert.AreEqual(actual.ExitCode, actual.UnfilteredExitCode);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public void TestHostCompletedRequestDeserialize_TruncatedUnfilteredExitCodeThrows(int trailingByteCount)
    {
        var stream = new MemoryStream();
        byte[] exitCodeBytes = BitConverter.GetBytes((int)ExitCode.AtLeastOneTestFailed);
        stream.Write(exitCodeBytes, 0, exitCodeBytes.Length);
        stream.Write(new byte[trailingByteCount], 0, trailingByteCount);
        stream.Position = 0;

        TargetInvocationException wrapper = Assert.ThrowsExactly<TargetInvocationException>(
            () => Deserialize(new TestHostCompletedRequestSerializer(), stream));
        Assert.IsInstanceOfType<EndOfStreamException>(wrapper.InnerException);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1234)]
    [DataRow(-1)]
    [DataRow(int.MaxValue)]
    [DataRow(int.MinValue)]
    public void TestHostProcessPIDRequestSerializeDeserialize_PreservesPID(int pid)
    {
        var message = new TestHostProcessPIDRequest(pid);

        TestHostProcessPIDRequest actual = RoundTrip(new TestHostProcessPIDRequestSerializer(), message);

        Assert.AreEqual(pid, actual.PID);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public void TestHostProcessPIDRequestDeserialize_TruncatedPIDThrows(int byteCount)
    {
        var stream = new MemoryStream();
        byte[] pidBytes = BitConverter.GetBytes(1234);
        stream.Write(pidBytes, 0, byteCount);
        stream.Position = 0;

        TargetInvocationException wrapper = Assert.ThrowsExactly<TargetInvocationException>(
            () => Deserialize(new TestHostProcessPIDRequestSerializer(), stream));
        Assert.IsInstanceOfType<EndOfStreamException>(wrapper.InnerException);
    }

    [TestMethod]
    public void TestResultMessagesSerializeDeserialize()
    {
        object serializer = new TestResultMessagesSerializer();
        var success = new SuccessfulTestResultMessage("uid", "displayName", 1, 100, "reason", "standardOutput", "errorOutput", "sessionUid");
        var fail = new FailedTestResultMessage("uid", "displayName", 2, 200, "reason", [new ExceptionMessage("errorMessage", "errorType", "stackTrace")], "standardOutput", "errorOutput", "sessionUid", "expected", "actual");
        var message = new TestResultMessages("executionId", "instanceId", [success], [fail]);

        var stream = new MemoryStream();
        Serialize(serializer, message, stream);
        stream.Seek(0, SeekOrigin.Begin);
        var actual = (TestResultMessages)Deserialize(serializer, stream);
        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
#if NET8_0_OR_GREATER
        Assert.AreEqual(System.Text.Json.JsonSerializer.Serialize(message), System.Text.Json.JsonSerializer.Serialize(actual));
#endif
        Assert.AreEqual(message.FailedTestMessages?[0].Exceptions?[0].ErrorMessage, actual.FailedTestMessages?[0].Exceptions?[0].ErrorMessage);
    }

    [TestMethod]
    public void AzureDevOpsLogMessageSerializeDeserialize()
    {
        object serializer = new AzureDevOpsLogMessageSerializer();
        var message = new AzureDevOpsLogMessage("MyExecId", "MyInstId", "##[group]Tests: MyAssembly (net9.0)");

        AzureDevOpsLogMessage actual = RoundTrip(serializer, message);

        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
        Assert.AreEqual(message.InstanceId, actual.InstanceId);
        Assert.AreEqual(message.LogText, actual.LogText);
    }

    [TestMethod]
    public void AzureDevOpsLogMessageSerializeDeserialize_WithNullOptionalFields()
    {
        object serializer = new AzureDevOpsLogMessageSerializer();
        var message = new AzureDevOpsLogMessage(null, null, "##[endgroup]");

        AzureDevOpsLogMessage actual = RoundTrip(serializer, message);

        Assert.IsNull(actual.ExecutionId);
        Assert.IsNull(actual.InstanceId);
        Assert.AreEqual("##[endgroup]", actual.LogText);
    }

    [TestMethod]
    public void DisplayMessageSerializeDeserialize()
    {
        object serializer = new DisplayMessageSerializer();
        var message = new DisplayMessage("MyExecId", "MyInstId", DisplayMessageLevels.Error, "Something went wrong");

        DisplayMessage actual = RoundTrip(serializer, message);

        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
        Assert.AreEqual(message.InstanceId, actual.InstanceId);
        Assert.AreEqual(message.Level, actual.Level);
        Assert.AreEqual(message.Text, actual.Text);
    }

    [TestMethod]
    public void DisplayMessageSerializeDeserialize_WithNullOptionalFields()
    {
        object serializer = new DisplayMessageSerializer();
        var message = new DisplayMessage(null, null, DisplayMessageLevels.Warning, null);

        DisplayMessage actual = RoundTrip(serializer, message);

        Assert.IsNull(actual.ExecutionId);
        Assert.IsNull(actual.InstanceId);
        Assert.AreEqual(DisplayMessageLevels.Warning, actual.Level);
        Assert.IsNull(actual.Text);
    }

    [TestMethod]
    public void ServerControlMessageSerializeDeserialize()
    {
        object serializer = new ServerControlMessageSerializer();
        var message = new ServerControlMessage(ServerControlKinds.CancelSession);

        ServerControlMessage actual = RoundTrip(serializer, message);

        Assert.AreEqual(ServerControlKinds.CancelSession, actual.Kind);
    }

    [TestMethod]
    public void ServerControlMessageSerializeDeserialize_UnknownKindIsPreserved()
    {
        object serializer = new ServerControlMessageSerializer();
        // A forward-compat kind the current host does not recognize must still round-trip its byte value.
        var message = new ServerControlMessage(42);

        ServerControlMessage actual = RoundTrip(serializer, message);

        Assert.AreEqual((byte)42, actual.Kind);
    }

    [TestMethod]
    public void ServerControlMessageSerializeDeserialize_RunInvocationCleanupRoundTripsAggregateResult()
    {
        ServerControlMessage actual = RoundTrip(
            new ServerControlMessageSerializer(),
            new ServerControlMessage(ServerControlKinds.RunInvocationCleanup, aggregateExitCode: 2, isCanceled: true));

        Assert.AreEqual(ServerControlKinds.RunInvocationCleanup, actual.Kind);
        Assert.AreEqual(2, actual.AggregateExitCode);
        Assert.IsTrue(actual.IsCanceled);
    }

    [TestMethod]
    public void ServerControlMessageSerializeDeserialize_CancelSessionOmitsAggregateResult()
    {
        ServerControlMessage actual = RoundTrip(new ServerControlMessageSerializer(), new ServerControlMessage(ServerControlKinds.CancelSession));

        Assert.IsNull(actual.AggregateExitCode);
        Assert.IsNull(actual.IsCanceled);
    }

    [TestMethod]
    public void InvocationSetupCompletedSerializeDeserialize_PreservesOutputsAndRemovals()
    {
        InvocationSetupCompleted actual = RoundTrip(
            new InvocationSetupCompletedSerializer(),
            new InvocationSetupCompleted(
                "execution",
                "instance",
                Succeeded: true,
                ErrorMessage: null,
                [new InvocationLifetimeOutput("SET", true, "value"), new InvocationLifetimeOutput("EMPTY", true, string.Empty), new InvocationLifetimeOutput("REMOVED", false, null)]));

        Assert.AreEqual("execution", actual.ExecutionId);
        Assert.AreEqual("instance", actual.InstanceId);
        Assert.IsTrue(actual.Succeeded);
        Assert.IsNull(actual.ErrorMessage);
        Assert.AreSequenceEqual(
            [new InvocationLifetimeOutput("SET", true, "value"), new InvocationLifetimeOutput("EMPTY", true, string.Empty), new InvocationLifetimeOutput("REMOVED", false, null)],
            actual.Outputs);
    }

    [TestMethod]
    public void InvocationLifetimeMessages_UseTheAllocatedWireLayout()
    {
        var setup = new InvocationSetupCompletedSerializer();
        var module = new ModuleTestsCompletedSerializer();
        var cleanup = new InvocationCleanupCompletedSerializer();
        var control = new ServerControlMessageSerializer();
        Assert.AreEqual(16, setup.Id);
        Assert.AreEqual(17, module.Id);
        Assert.AreEqual(18, cleanup.Id);
        Assert.AreEqual(14, control.Id);

        AssertWireBytes(setup, new InvocationSetupCompleted("e", "i", true, null,
            [new InvocationLifetimeOutput("N", true, "V"), new InvocationLifetimeOutput("R", false, null)]),
            [
                4, 0,
                1, 0, 1, 0, 0, 0, (byte)'e',
                2, 0, 1, 0, 0, 0, (byte)'i',
                3, 0, 1, 0, 0, 0, 1,
                5, 0, 43, 0, 0, 0,
                2, 0, 0, 0,
                3, 0,
                1, 0, 1, 0, 0, 0, (byte)'N',
                2, 0, 1, 0, 0, 0, 1,
                3, 0, 1, 0, 0, 0, (byte)'V',
                2, 0,
                1, 0, 1, 0, 0, 0, (byte)'R',
                2, 0, 1, 0, 0, 0, 0,
            ]);
        AssertWireBytes(module, new ModuleTestsCompleted("e", "i", 2),
            [3, 0, 1, 0, 1, 0, 0, 0, (byte)'e', 2, 0, 1, 0, 0, 0, (byte)'i', 3, 0, 4, 0, 0, 0, 2, 0, 0, 0]);
        AssertWireBytes(cleanup, new InvocationCleanupCompleted("e", "i", false, "x"),
            [4, 0, 1, 0, 1, 0, 0, 0, (byte)'e', 2, 0, 1, 0, 0, 0, (byte)'i', 3, 0, 1, 0, 0, 0, 0, 4, 0, 1, 0, 0, 0, (byte)'x']);
        AssertWireBytes(control, new ServerControlMessage(3, 2, true),
            [3, 0, 1, 0, 1, 0, 0, 0, 3, 2, 0, 4, 0, 0, 0, 2, 0, 0, 0, 3, 0, 1, 0, 0, 0, 1]);

        static void AssertWireBytes<T>(object serializer, T message, byte[] expected)
        {
            using MemoryStream stream = new();
            Serialize(serializer, message, stream);
            Assert.AreSequenceEqual(expected, stream.ToArray());
        }
    }

    [TestMethod]
    public void InvocationSetupCompletedSerializeDeserialize_FailureWithoutOutputs()
    {
        InvocationSetupCompleted actual = RoundTrip(
            new InvocationSetupCompletedSerializer(),
            new InvocationSetupCompleted(null, null, Succeeded: false, "setup failed", []));

        Assert.IsNull(actual.ExecutionId);
        Assert.IsFalse(actual.Succeeded);
        Assert.AreEqual("setup failed", actual.ErrorMessage);
        Assert.IsEmpty(actual.Outputs);
    }

    [TestMethod]
    public void InvocationLifetimeOutput_ToStringDoesNotExposeValue()
        => Assert.DoesNotContain("secret", new InvocationLifetimeOutput("TOKEN", true, "secret").ToString());

    [TestMethod]
    public void ModuleTestsCompletedSerializeDeserialize()
    {
        ModuleTestsCompleted actual = RoundTrip(new ModuleTestsCompletedSerializer(), new ModuleTestsCompleted("execution", "instance", 2));

        Assert.AreEqual(new ModuleTestsCompleted("execution", "instance", 2), actual);
    }

    [TestMethod]
    public void InvocationCleanupCompletedSerializeDeserialize()
    {
        Assert.AreEqual(
            new InvocationCleanupCompleted("execution", "instance", false, "cleanup failed"),
            RoundTrip(new InvocationCleanupCompletedSerializer(), new InvocationCleanupCompleted("execution", "instance", false, "cleanup failed")));
        Assert.AreEqual(
            new InvocationCleanupCompleted(null, null, true, null),
            RoundTrip(new InvocationCleanupCompletedSerializer(), new InvocationCleanupCompleted(null, null, true, null)));
    }

    [TestMethod]
    public void WaitForServerControlRequestSerializeDeserialize()
    {
        object serializer = new WaitForServerControlRequestSerializer();

        WaitForServerControlRequest actual = RoundTrip(serializer, WaitForServerControlRequest.CachedInstance);

        Assert.IsNotNull(actual);
    }

    [TestMethod]
    public void DiscoveredTestMessagesSerializeDeserialize()
    {
        object serializer = new DiscoveredTestMessagesSerializer();
        var stream = new MemoryStream();

        var message = new DiscoveredTestMessages(
            "MyExecId",
            "MyInstId",
            [
                new DiscoveredTestMessage("MyFirstUid", "DispName1", "path/to/file1.cs", 19, "MyNamespace1", "FirstType", "TM1", [], []),
                new DiscoveredTestMessage("My2ndUid", "SecondDisplay", "file2.cs", 21, string.Empty, null, string.Empty, [], []),
                new DiscoveredTestMessage("My3rdUid", "3rdDisplay", null, null, "MyNamespace3", "TestClass3", "TM3", [], [new("Key1", "Value"), new("Key2", string.Empty)]),
                new DiscoveredTestMessage("My4thUid", "DispName1", "path/to/file1.cs", 19, "MyNamespace1", "FirstType", "TM1", ["paramtype1", "paramtype2"], []),
                new DiscoveredTestMessage("My5thUid", "SecondDisplay", "file2.cs", 21, string.Empty, null, string.Empty, ["paramtype1", "paramtype2", "paramtype3"], []),
                new DiscoveredTestMessage("My5thUid", "3rdDisplay", null, null, "MyNamespace3", "TestClass3", "TM3", ["paramtype1", "paramtype2", "paramtype3"], [new("Key1", "Value"), new("Key2", string.Empty)]),
            ]);

        Serialize(serializer, message, stream);
        stream.Seek(0, SeekOrigin.Begin);

        var deserialized = (DiscoveredTestMessages)Deserialize(serializer, stream);
        Assert.IsNotNull(deserialized);
        Assert.AreEqual(message.ExecutionId, deserialized.ExecutionId);
        Assert.AreEqual(message.InstanceId, deserialized.InstanceId);
        Assert.HasCount(message.DiscoveredMessages.Length, deserialized.DiscoveredMessages);
        for (int i = 0; i < message.DiscoveredMessages.Length; i++)
        {
            DiscoveredTestMessage expected = message.DiscoveredMessages[i];
            DiscoveredTestMessage actual = deserialized.DiscoveredMessages[i];
            Assert.AreEqual(expected.Uid, actual.Uid);
            Assert.AreEqual(expected.DisplayName, actual.DisplayName);
            Assert.AreEqual(expected.FilePath, actual.FilePath);
            Assert.AreEqual(expected.LineNumber, actual.LineNumber);
            Assert.AreEqual(expected.Namespace, actual.Namespace);
            Assert.AreEqual(expected.TypeName, actual.TypeName);
            Assert.AreEqual(expected.MethodName, actual.MethodName);

            Assert.IsNotNull(expected.ParameterTypeFullNames);
            Assert.IsNotNull(actual.ParameterTypeFullNames);
            Assert.HasCount(expected.ParameterTypeFullNames.Length, actual.ParameterTypeFullNames);
            for (int j = 0; j < expected.ParameterTypeFullNames.Length; j++)
            {
                Assert.AreEqual(expected.ParameterTypeFullNames[j], actual.ParameterTypeFullNames[j]);
            }

            Assert.HasCount(expected.Traits.Length, actual.Traits);
            for (int j = 0; j < expected.Traits.Length; j++)
            {
                Assert.AreEqual(expected.Traits[j].Key, actual.Traits[j].Key);
                Assert.AreEqual(expected.Traits[j].Value, actual.Traits[j].Value);
            }
        }
    }

    [TestMethod]
    public void CoverageSummaryFieldIds_AreStable()
    {
        ushort[] envelope = [CoverageSummaryMessagesFieldsId.ExecutionId, CoverageSummaryMessagesFieldsId.InstanceId, CoverageSummaryMessagesFieldsId.Summaries];
        ushort[] entry =
        [
            CoverageSummaryMessageFieldsId.SessionUid, CoverageSummaryMessageFieldsId.ProducerId,
            CoverageSummaryMessageFieldsId.ScopeLevel, CoverageSummaryMessageFieldsId.ScopeName,
            CoverageSummaryMessageFieldsId.Metric, CoverageSummaryMessageFieldsId.CustomMetricName,
            CoverageSummaryMessageFieldsId.CoveredCount, CoverageSummaryMessageFieldsId.CoverableCount,
        ];
        ushort[] artifact = [FileArtifactMessageFieldsId.InputArtifactPaths, FileArtifactMessageFieldsId.CoverageSummary];

        Assert.AreSequenceEqual<ushort>([1, 2, 3], envelope);
        Assert.AreSequenceEqual<ushort>([1, 2, 3, 4, 5, 6, 7, 8], entry);
        Assert.AreSequenceEqual<ushort>([8, 9], artifact);
        Assert.AreEqual(15, new CoverageSummaryMessagesSerializer().Id);
    }

    [TestMethod]
    public void CoverageSummaryMessagesSerializeDeserialize_PreservesNullableFieldsAndInt64Counts()
    {
        CoverageSummaryMessage[] summaries =
        [
            new("session", "producer", 0, null, 0, null, 0, 0),
            new("second-session", "second-producer", 1, "module with space.dll", 255, "MC/DC", 3_000_000_000L, long.MaxValue),
            new(null, null, null, null, null, null, null, null),
            new("partial", "future-producer", 99, string.Empty, 123, string.Empty, null, 37),
        ];
        var message = new CoverageSummaryMessages("execution", "instance", summaries);

        CoverageSummaryMessages actual = RoundTrip(new CoverageSummaryMessagesSerializer(), message);

        Assert.AreEqual("execution", actual.ExecutionId);
        Assert.AreEqual("instance", actual.InstanceId);
        Assert.AreSequenceEqual(summaries, actual.Summaries);
    }

    [TestMethod]
    public void FileArtifactMessagesSerializeDeserialize_CoveragePreservesInputProvenance()
    {
        CoverageSummaryMessage[] summaries =
        [
            new(null, "merged-producer", 0, null, 0, null, 3_000_000_000L, long.MaxValue),
            new(null, "other-producer", 0, null, 255, "empty-metric", 0, 0),
        ];
        var message = new FileArtifactMessages(
            "execution",
            "instance",
            [
                new("merged.fixture", "merged", "description", null, null, null, "fixture.kind",
                    ["first input.fixture", "second/input.fixture"], summaries),
                new("legacy.fixture", "legacy", null, null, null, "legacy-session", "legacy.kind", ["legacy-input.fixture"]),
            ]);

        FileArtifactMessages actual = RoundTrip(new FileArtifactMessagesSerializer(), message);

        Assert.AreEqual("execution", actual.ExecutionId);
        Assert.AreEqual("instance", actual.InstanceId);
        Assert.HasCount(2, actual.FileArtifacts);
        Assert.AreEqual("merged.fixture", actual.FileArtifacts[0].FullPath);
        Assert.AreEqual("description", actual.FileArtifacts[0].Description);
        Assert.AreEqual("fixture.kind", actual.FileArtifacts[0].Kind);
        Assert.AreSequenceEqual(["first input.fixture", "second/input.fixture"], actual.FileArtifacts[0].InputArtifactPaths);
        Assert.AreSequenceEqual(summaries, actual.FileArtifacts[0].CoverageSummary);
        Assert.AreEqual("legacy.fixture", actual.FileArtifacts[1].FullPath);
        Assert.AreEqual("legacy-session", actual.FileArtifacts[1].SessionUid);
        Assert.AreSequenceEqual(["legacy-input.fixture"], actual.FileArtifacts[1].InputArtifactPaths);
        Assert.IsNull(actual.FileArtifacts[1].CoverageSummary);
    }

    [TestMethod]
    public void HandshakeMessageWithProperties()
    {
        object serializer = new HandshakeMessageSerializer();
        var message = new HandshakeMessage(new Dictionary<byte, string>
        {
            { 10, "Ten" },
            { 35, "ThirtyFive" },
            { 48, "FortyEight" },
        });

        var stream = new MemoryStream();
        Serialize(serializer, message, stream);
        stream.Seek(0, SeekOrigin.Begin);
        var actual = (HandshakeMessage)Deserialize(serializer, stream);

        Assert.IsNotNull(actual.Properties);
        Assert.IsNotNull(message.Properties);

        Assert.HasCount(3, actual.Properties);
        Assert.HasCount(3, message.Properties);

        Assert.AreEqual("Ten", actual.Properties[10]);
        Assert.AreEqual("Ten", message.Properties[10]);

        Assert.AreEqual("ThirtyFive", actual.Properties[35]);
        Assert.AreEqual("ThirtyFive", message.Properties[35]);

        Assert.AreEqual("FortyEight", actual.Properties[48]);
        Assert.AreEqual("FortyEight", message.Properties[48]);
    }

    [TestMethod]
    public void HandshakeMessageWithEmptyProperties()
    {
        object serializer = new HandshakeMessageSerializer();
        var message = new HandshakeMessage([]);

        var stream = new MemoryStream();
        Serialize(serializer, message, stream);
        stream.Seek(0, SeekOrigin.Begin);
        var actual = (HandshakeMessage)Deserialize(serializer, stream);

        Assert.IsNotNull(actual.Properties);
        Assert.IsNotNull(message.Properties);

        Assert.IsEmpty(actual.Properties);
        Assert.IsEmpty(message.Properties);
    }

    [TestMethod]
    public void HandshakeMessageWithNullProperties()
    {
        object serializer = new HandshakeMessageSerializer();
        var message = new HandshakeMessage(null);

        var stream = new MemoryStream();
        Serialize(serializer, message, stream);
        stream.Seek(0, SeekOrigin.Begin);
        var actual = (HandshakeMessage)Deserialize(serializer, stream);

        Assert.IsNotNull(actual.Properties);
        Assert.IsNull(message.Properties);

        Assert.IsEmpty(actual.Properties);
    }

    // The HandshakeMessagePropertyNames values are part of the wire protocol
    // shared with dotnet test in the dotnet/sdk repository. Changing any
    // existing value is a binary-breaking change for older platform <-> SDK
    // pairings, so it is intentionally pinned by this test.
    [TestMethod]
    public void HandshakeMessagePropertyNames_ValuesAreStable()
    {
        // Indirect the comparisons through a dictionary lookup so the MSTest analyzer
        // does not flag compile-time constant comparisons as "always true / always failing".
        Dictionary<byte, string> properties = new()
        {
            { HandshakeMessagePropertyNames.PID, nameof(HandshakeMessagePropertyNames.PID) },
            { HandshakeMessagePropertyNames.Architecture, nameof(HandshakeMessagePropertyNames.Architecture) },
            { HandshakeMessagePropertyNames.Framework, nameof(HandshakeMessagePropertyNames.Framework) },
            { HandshakeMessagePropertyNames.OS, nameof(HandshakeMessagePropertyNames.OS) },
            { HandshakeMessagePropertyNames.SupportedProtocolVersions, nameof(HandshakeMessagePropertyNames.SupportedProtocolVersions) },
            { HandshakeMessagePropertyNames.HostType, nameof(HandshakeMessagePropertyNames.HostType) },
            { HandshakeMessagePropertyNames.ModulePath, nameof(HandshakeMessagePropertyNames.ModulePath) },
            { HandshakeMessagePropertyNames.ExecutionId, nameof(HandshakeMessagePropertyNames.ExecutionId) },
            { HandshakeMessagePropertyNames.InstanceId, nameof(HandshakeMessagePropertyNames.InstanceId) },
            { HandshakeMessagePropertyNames.IsIDE, nameof(HandshakeMessagePropertyNames.IsIDE) },
            { HandshakeMessagePropertyNames.ExecutionMode, nameof(HandshakeMessagePropertyNames.ExecutionMode) },
            { HandshakeMessagePropertyNames.OrchestratorFeature, nameof(HandshakeMessagePropertyNames.OrchestratorFeature) },
            { HandshakeMessagePropertyNames.ServerControlPipeName, nameof(HandshakeMessagePropertyNames.ServerControlPipeName) },
            { HandshakeMessagePropertyNames.AttemptNumber, nameof(HandshakeMessagePropertyNames.AttemptNumber) },
            { HandshakeMessagePropertyNames.SupportedPostProcessorKinds, nameof(HandshakeMessagePropertyNames.SupportedPostProcessorKinds) },
            { HandshakeMessagePropertyNames.SupportedPostProcessorExtensionsLegacy, nameof(HandshakeMessagePropertyNames.SupportedPostProcessorExtensionsLegacy) },
            { HandshakeMessagePropertyNames.SupportedTruncatedRunPostProcessorKinds, nameof(HandshakeMessagePropertyNames.SupportedTruncatedRunPostProcessorKinds) },
            { HandshakeMessagePropertyNames.SupportedTruncatedRunPostProcessorExtensionsLegacy, nameof(HandshakeMessagePropertyNames.SupportedTruncatedRunPostProcessorExtensionsLegacy) },
            { HandshakeMessagePropertyNames.RequiredPostProcessorKinds, nameof(HandshakeMessagePropertyNames.RequiredPostProcessorKinds) },
            { HandshakeMessagePropertyNames.RequiredPostProcessingSupported, nameof(HandshakeMessagePropertyNames.RequiredPostProcessingSupported) },
            { HandshakeMessagePropertyNames.CoverageSummaryVersion, nameof(HandshakeMessagePropertyNames.CoverageSummaryVersion) },
            { HandshakeMessagePropertyNames.ServerControlTransport, nameof(HandshakeMessagePropertyNames.ServerControlTransport) },
            { HandshakeMessagePropertyNames.FileArtifactTransfer, nameof(HandshakeMessagePropertyNames.FileArtifactTransfer) },
            { HandshakeMessagePropertyNames.FileArtifactTransferMaxChunkBytes, nameof(HandshakeMessagePropertyNames.FileArtifactTransferMaxChunkBytes) },
            { HandshakeMessagePropertyNames.FileArtifactTransferMaxFileBytes, nameof(HandshakeMessagePropertyNames.FileArtifactTransferMaxFileBytes) },
            { HandshakeMessagePropertyNames.FileArtifactTransferMaxModuleBytes, nameof(HandshakeMessagePropertyNames.FileArtifactTransferMaxModuleBytes) },
            { HandshakeMessagePropertyNames.FileArtifactTransferMaxFileCount, nameof(HandshakeMessagePropertyNames.FileArtifactTransferMaxFileCount) },
            { HandshakeMessagePropertyNames.InvocationLifetimeHandlers, nameof(HandshakeMessagePropertyNames.InvocationLifetimeHandlers) },
            { HandshakeMessagePropertyNames.InvocationLifetimeCoordinationAccepted, nameof(HandshakeMessagePropertyNames.InvocationLifetimeCoordinationAccepted) },
            { HandshakeMessagePropertyNames.TestProgressSupported, nameof(HandshakeMessagePropertyNames.TestProgressSupported) },
        };

        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.PID), properties[0]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.Architecture), properties[1]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.Framework), properties[2]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.OS), properties[3]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.SupportedProtocolVersions), properties[4]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.HostType), properties[5]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.ModulePath), properties[6]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.ExecutionId), properties[7]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.InstanceId), properties[8]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.IsIDE), properties[9]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.ExecutionMode), properties[10]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.OrchestratorFeature), properties[11]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.ServerControlPipeName), properties[12]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.AttemptNumber), properties[13]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.SupportedPostProcessorKinds), properties[14]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.SupportedPostProcessorExtensionsLegacy), properties[15]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.SupportedTruncatedRunPostProcessorKinds), properties[16]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.SupportedTruncatedRunPostProcessorExtensionsLegacy), properties[17]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.RequiredPostProcessorKinds), properties[18]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.RequiredPostProcessingSupported), properties[19]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.CoverageSummaryVersion), properties[20]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.ServerControlTransport), properties[26]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.FileArtifactTransfer), properties[27]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.FileArtifactTransferMaxChunkBytes), properties[28]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.FileArtifactTransferMaxFileBytes), properties[29]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.FileArtifactTransferMaxModuleBytes), properties[30]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.FileArtifactTransferMaxFileCount), properties[31]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.InvocationLifetimeHandlers), properties[23]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.InvocationLifetimeCoordinationAccepted), properties[24]);
        Assert.AreEqual(nameof(HandshakeMessagePropertyNames.TestProgressSupported), properties[25]);
    }

    // The HandshakeMessageExecutionModes string values flow over IPC to
    // dotnet test in the dotnet/sdk repository and are compared by value
    // there. Renaming any of them is a wire-protocol break.
    [TestMethod]
    public void HandshakeMessageExecutionModes_ValuesAreStable()
    {
        // Indirect the comparisons through a collection so the MSTest analyzer
        // does not flag string compile-time equalities as "always true".
        string[] modes = [HandshakeMessageExecutionModes.Run, HandshakeMessageExecutionModes.Help, HandshakeMessageExecutionModes.Discover, HandshakeMessageExecutionModes.Tool];

        Assert.AreEqual("run", modes[0]);
        Assert.AreEqual("help", modes[1]);
        Assert.AreEqual("discover", modes[2]);
        Assert.AreEqual("tool", modes[3]);
    }

    [TestMethod]
    public void TestInProgressMessagesSerializeDeserialize()
    {
        object serializer = new TestInProgressMessagesSerializer();

        var message = new TestInProgressMessages(
            "MyExecId",
            "MyInstId",
            [
                new TestInProgressMessage("uid-1", "Display 1"),
                new TestInProgressMessage("uid-2", null),
                new TestInProgressMessage(null, "Display 3"),
            ]);

        var stream = new MemoryStream();
        Serialize(serializer, message, stream);
        stream.Seek(0, SeekOrigin.Begin);
        var actual = (TestInProgressMessages)Deserialize(serializer, stream);

        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
        Assert.AreEqual(message.InstanceId, actual.InstanceId);
        Assert.HasCount(message.InProgressMessages.Length, actual.InProgressMessages);
        for (int i = 0; i < message.InProgressMessages.Length; i++)
        {
            Assert.AreEqual(message.InProgressMessages[i].Uid, actual.InProgressMessages[i].Uid);
            Assert.AreEqual(message.InProgressMessages[i].DisplayName, actual.InProgressMessages[i].DisplayName);
        }
    }

    [TestMethod]
    public void TestInProgressMessagesSerializeDeserialize_EmptyList()
    {
        object serializer = new TestInProgressMessagesSerializer();

        var message = new TestInProgressMessages("execId", "instId", []);

        var stream = new MemoryStream();
        Serialize(serializer, message, stream);
        stream.Seek(0, SeekOrigin.Begin);
        var actual = (TestInProgressMessages)Deserialize(serializer, stream);

        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
        Assert.AreEqual(message.InstanceId, actual.InstanceId);
        Assert.IsNotNull(actual.InProgressMessages);
        Assert.IsEmpty(actual.InProgressMessages);
    }

    [TestMethod]
    public void CommandLineOptionMessagesSerializeDeserialize()
    {
        object serializer = new CommandLineOptionMessagesSerializer();
        var message = new CommandLineOptionMessages(
            "path/to/module.dll",
            [
                new CommandLineOptionMessage("filter", "Filters the tests", false, true, "FilterProvider", 1, int.MaxValue),
                new CommandLineOptionMessage("hidden-option", null, true, false),
                new CommandLineOptionMessage(null, "no name", null, null),
            ]);

        var stream = new MemoryStream();
        Serialize(serializer, message, stream);
        stream.Seek(0, SeekOrigin.Begin);
        var actual = (CommandLineOptionMessages)Deserialize(serializer, stream);

        Assert.AreEqual(message.ModulePath, actual.ModulePath);
        Assert.IsNotNull(message.CommandLineOptionMessageList);
        Assert.IsNotNull(actual.CommandLineOptionMessageList);
        Assert.HasCount(message.CommandLineOptionMessageList.Length, actual.CommandLineOptionMessageList);
        for (int i = 0; i < message.CommandLineOptionMessageList.Length; i++)
        {
            CommandLineOptionMessage expected = message.CommandLineOptionMessageList[i];
            CommandLineOptionMessage actualOption = actual.CommandLineOptionMessageList[i];
            Assert.AreEqual(expected.Name, actualOption.Name);
            Assert.AreEqual(expected.Description, actualOption.Description);
            Assert.AreEqual(expected.IsHidden, actualOption.IsHidden);
            Assert.AreEqual(expected.IsBuiltIn, actualOption.IsBuiltIn);
            Assert.AreEqual(expected.ProviderUid, actualOption.ProviderUid);
            Assert.AreEqual(expected.MinimumArity, actualOption.MinimumArity);
            Assert.AreEqual(expected.MaximumArity, actualOption.MaximumArity);
        }
    }

    [TestMethod]
    public void FileArtifactMessagesSerializeDeserialize()
    {
        object serializer = new FileArtifactMessagesSerializer();
        var message = new FileArtifactMessages(
            "MyExecId",
            "MyInstId",
            [
                new FileArtifactMessage(
                    "/full/path/artifact1.txt",
                    "artifact1",
                    "description1",
                    "uid-1",
                    "Test 1",
                    "session-1",
                    "microsoft.testing.trx",
                    ["/full/path/input1.trx", "/full/path/input2.trx"]),
                new FileArtifactMessage(
                    "/full/path/artifact2.coverage",
                    "artifact2",
                    null,
                    null,
                    null,
                    null,
                    "microsoft.testing.coverage",
                    ["/full/path/input1.coverage", "/full/path/input2.coverage"]),
            ]);

        var stream = new MemoryStream();
        Serialize(serializer, message, stream);
        stream.Seek(0, SeekOrigin.Begin);
        var actual = (FileArtifactMessages)Deserialize(serializer, stream);

        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
        Assert.AreEqual(message.InstanceId, actual.InstanceId);
        Assert.HasCount(message.FileArtifacts.Length, actual.FileArtifacts);
        for (int i = 0; i < message.FileArtifacts.Length; i++)
        {
            FileArtifactMessage expected = message.FileArtifacts[i];
            FileArtifactMessage actualArtifact = actual.FileArtifacts[i];
            Assert.AreEqual(expected.FullPath, actualArtifact.FullPath);
            Assert.AreEqual(expected.DisplayName, actualArtifact.DisplayName);
            Assert.AreEqual(expected.Description, actualArtifact.Description);
            Assert.AreEqual(expected.TestUid, actualArtifact.TestUid);
            Assert.AreEqual(expected.TestDisplayName, actualArtifact.TestDisplayName);
            Assert.AreEqual(expected.SessionUid, actualArtifact.SessionUid);
            Assert.AreEqual(expected.Kind, actualArtifact.Kind);
            Assert.AreSequenceEqual(expected.InputArtifactPaths, actualArtifact.InputArtifactPaths);
        }
    }

    [TestMethod]
    public void TestSessionEventSerializeDeserialize()
    {
        object serializer = new TestSessionEventSerializer();
        var message = new TestSessionEvent(SessionEventTypes.TestSessionStart, "session-uid", "exec-id");

        var stream = new MemoryStream();
        Serialize(serializer, message, stream);
        stream.Seek(0, SeekOrigin.Begin);
        var actual = (TestSessionEvent)Deserialize(serializer, stream);

        Assert.AreEqual(message.SessionType, actual.SessionType);
        Assert.AreEqual(message.SessionUid, actual.SessionUid);
        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
    }

    // The serializer ids registered in RegisterSerializers flow over IPC to dotnet test in the
    // dotnet/sdk repository (see ObjectFieldIds.cs, which carries a "must be kept aligned" warning).
    // Changing any existing id is a wire-protocol break for older platform <-> SDK pairings, so the
    // full registry is intentionally pinned here. Note id 4 is permanently reserved (was ModuleSerializer).
    // This test is mirrored by DotnetTestProtocolContractTests.SerializerIds_AreStable in the standalone
    // Microsoft.Testing.Platform.DotnetTestProtocolContract.UnitTests project; keep both in sync.
    [TestMethod]
    public void SerializerIds_AreStable()
    {
        // Building the map through the constants (instead of asserting on the literals directly)
        // keeps the MSTest analyzer from flagging compile-time constant comparisons. Uniqueness of the
        // ids is not guaranteed by the indexer initializer (a duplicate id would silently overwrite the
        // earlier entry); the assertions below are what enforce that every id maps to its expected serializer.
        Dictionary<int, string> serializerIds = new()
        {
            [VoidResponseFieldsId.MessagesSerializerId] = nameof(VoidResponseFieldsId),
            [TestHostCompletedRequestFieldsId.MessagesSerializerId] = nameof(TestHostCompletedRequestFieldsId),
            [TestHostProcessPIDRequestFieldsId.MessagesSerializerId] = nameof(TestHostProcessPIDRequestFieldsId),
            [CommandLineOptionMessagesFieldsId.MessagesSerializerId] = nameof(CommandLineOptionMessagesFieldsId),
            [DiscoveredTestMessagesFieldsId.MessagesSerializerId] = nameof(DiscoveredTestMessagesFieldsId),
            [TestResultMessagesFieldsId.MessagesSerializerId] = nameof(TestResultMessagesFieldsId),
            [FileArtifactMessagesFieldsId.MessagesSerializerId] = nameof(FileArtifactMessagesFieldsId),
            [TestSessionEventFieldsId.MessagesSerializerId] = nameof(TestSessionEventFieldsId),
            [HandshakeMessageFieldsId.MessagesSerializerId] = nameof(HandshakeMessageFieldsId),
            [TestInProgressMessagesFieldsId.MessagesSerializerId] = nameof(TestInProgressMessagesFieldsId),
            [AzureDevOpsLogMessageFieldsId.MessagesSerializerId] = nameof(AzureDevOpsLogMessageFieldsId),
            [DisplayMessageFieldsId.MessagesSerializerId] = nameof(DisplayMessageFieldsId),
            [WaitForServerControlRequestFieldsId.MessagesSerializerId] = nameof(WaitForServerControlRequestFieldsId),
            [ServerControlMessageFieldsId.MessagesSerializerId] = nameof(ServerControlMessageFieldsId),
            [CoverageSummaryMessagesFieldsId.MessagesSerializerId] = nameof(CoverageSummaryMessagesFieldsId),
            [FileArtifactTransferRequestFieldsId.MessagesSerializerId] = nameof(FileArtifactTransferRequestFieldsId),
            [FileArtifactTransferResponseFieldsId.MessagesSerializerId] = nameof(FileArtifactTransferResponseFieldsId),
            [InvocationSetupCompletedFieldsId.MessagesSerializerId] = nameof(InvocationSetupCompletedFieldsId),
            [ModuleTestsCompletedFieldsId.MessagesSerializerId] = nameof(ModuleTestsCompletedFieldsId),
            [InvocationCleanupCompletedFieldsId.MessagesSerializerId] = nameof(InvocationCleanupCompletedFieldsId),
            [TestProgressSnapshotFieldsId.MessagesSerializerId] = nameof(TestProgressSnapshotFieldsId),
        };

        Assert.AreEqual(nameof(VoidResponseFieldsId), serializerIds[0]);
        Assert.AreEqual(nameof(TestHostCompletedRequestFieldsId), serializerIds[1]);
        Assert.AreEqual(nameof(TestHostProcessPIDRequestFieldsId), serializerIds[2]);
        Assert.AreEqual(nameof(CommandLineOptionMessagesFieldsId), serializerIds[3]);
        // Id 4 is reserved (formerly ModuleSerializer) and must never be reused.
        Assert.IsFalse(serializerIds.ContainsKey(4), "Serializer id 4 is reserved and must not be reassigned.");
        Assert.AreEqual(nameof(DiscoveredTestMessagesFieldsId), serializerIds[5]);
        Assert.AreEqual(nameof(TestResultMessagesFieldsId), serializerIds[6]);
        Assert.AreEqual(nameof(FileArtifactMessagesFieldsId), serializerIds[7]);
        Assert.AreEqual(nameof(TestSessionEventFieldsId), serializerIds[8]);
        Assert.AreEqual(nameof(HandshakeMessageFieldsId), serializerIds[9]);
        Assert.AreEqual(nameof(TestInProgressMessagesFieldsId), serializerIds[10]);
        Assert.AreEqual(nameof(AzureDevOpsLogMessageFieldsId), serializerIds[11]);
        Assert.AreEqual(nameof(DisplayMessageFieldsId), serializerIds[12]);
        Assert.AreEqual(nameof(WaitForServerControlRequestFieldsId), serializerIds[13]);
        Assert.AreEqual(nameof(ServerControlMessageFieldsId), serializerIds[14]);
        Assert.AreEqual(nameof(CoverageSummaryMessagesFieldsId), serializerIds[15]);
        Assert.AreEqual(nameof(FileArtifactTransferRequestFieldsId), serializerIds[21]);
        Assert.AreEqual(nameof(FileArtifactTransferResponseFieldsId), serializerIds[22]);
        Assert.AreEqual(nameof(InvocationSetupCompletedFieldsId), serializerIds[16]);
        Assert.AreEqual(nameof(ModuleTestsCompletedFieldsId), serializerIds[17]);
        Assert.AreEqual(nameof(InvocationCleanupCompletedFieldsId), serializerIds[18]);
        // Id 19 is used privately by the test-host controller progress relay and must not be reused on the SDK pipe.
        Assert.IsFalse(serializerIds.ContainsKey(19), "Serializer id 19 is reserved for the controller progress relay.");
        Assert.AreEqual(nameof(TestProgressSnapshotFieldsId), serializerIds[20]);
    }

    // The SessionEventTypes byte values flow over IPC to dotnet test in the dotnet/sdk repository.
    // Changing any existing value is a wire-protocol break, so it is intentionally pinned here.
    // Mirrored by DotnetTestProtocolContractTests.SessionEventTypes_AreStable.
    [TestMethod]
    public void SessionEventTypes_AreStable()
    {
        Dictionary<byte, string> sessionEventTypes = new()
        {
            [SessionEventTypes.TestSessionStart] = nameof(SessionEventTypes.TestSessionStart),
            [SessionEventTypes.TestSessionEnd] = nameof(SessionEventTypes.TestSessionEnd),
        };

        Assert.AreEqual(nameof(SessionEventTypes.TestSessionStart), sessionEventTypes[0]);
        Assert.AreEqual(nameof(SessionEventTypes.TestSessionEnd), sessionEventTypes[1]);
    }

    // The TestStates byte values flow over IPC to dotnet test in the dotnet/sdk repository.
    // Changing any existing value is a wire-protocol break, so it is intentionally pinned here.
    // Mirrored by DotnetTestProtocolContractTests.TestStates_AreStable.
    [TestMethod]
    public void TestStates_AreStable()
    {
        Dictionary<byte, string> testStates = new()
        {
            [TestStates.Discovered] = nameof(TestStates.Discovered),
            [TestStates.Passed] = nameof(TestStates.Passed),
            [TestStates.Skipped] = nameof(TestStates.Skipped),
            [TestStates.Failed] = nameof(TestStates.Failed),
            [TestStates.Error] = nameof(TestStates.Error),
            [TestStates.Timeout] = nameof(TestStates.Timeout),
            [TestStates.Cancelled] = nameof(TestStates.Cancelled),
            [TestStates.InProgress] = nameof(TestStates.InProgress),
        };

        Assert.AreEqual(nameof(TestStates.Discovered), testStates[0]);
        Assert.AreEqual(nameof(TestStates.Passed), testStates[1]);
        Assert.AreEqual(nameof(TestStates.Skipped), testStates[2]);
        Assert.AreEqual(nameof(TestStates.Failed), testStates[3]);
        Assert.AreEqual(nameof(TestStates.Error), testStates[4]);
        Assert.AreEqual(nameof(TestStates.Timeout), testStates[5]);
        Assert.AreEqual(nameof(TestStates.Cancelled), testStates[6]);
        Assert.AreEqual(nameof(TestStates.InProgress), testStates[7]);
    }

    // The protocol version string flows over IPC to dotnet test in the dotnet/sdk repository.
    // Changing it is a wire-protocol break, so it is intentionally pinned here.
    // Mirrored by DotnetTestProtocolContractTests.ProtocolVersion_IsStable.
    [TestMethod]
    public void ProtocolVersion_IsStable()
    {
        // Indirect through a collection so the MSTest analyzer does not flag the comparison of a compile-time
        // constant as "always true" (MSTEST0032).
        string[] versions = [ProtocolConstants.SupportedVersions, ProtocolConstants.CoverageSummaryVersion];
        Assert.AreEqual("1.0.0;1.1.0;1.2.0;1.3.0;1.4.0;1.5.0", versions[0]);
        Assert.AreEqual("1", versions[1]);
    }
}
