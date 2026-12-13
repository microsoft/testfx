// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.IPC;
using Microsoft.Testing.Platform.IPC.Models;
using Microsoft.Testing.Platform.IPC.Serializers;

namespace Microsoft.Testing.Platform.DotnetTestProtocolContract.UnitTests;

/// <summary>
/// Round-trips the shared 'dotnet test' message serializers (ids 0-12) - models, serializers, the serializer
/// registry (<see cref="NamedPipeBase"/> + <see cref="RegisterSerializers"/>) and the decoupled
/// <see cref="BaseSerializer"/> - compiled into this independent assembly via <c>DotnetTestProtocolContract.props</c>.
/// </summary>
/// <remarks>
/// This project does NOT reference Microsoft.Testing.Platform; it compiles the same source files. The fact that this
/// assembly compiles at all proves the whole serializer stack is self-contained; the round-trips below prove the wire
/// bytes survive a serialize/deserialize cycle in a consumer with a single source of truth. This mirrors
/// <c>ProtocolTests</c> in Microsoft.Testing.Platform.UnitTests; keep both in sync.
/// </remarks>
[TestClass]
public sealed class DotnetTestProtocolSerializerTests
{
    private static T RoundTrip<T>(NamedPipeSerializer<T> serializer, T message)
        where T : notnull
    {
        using var stream = new MemoryStream();
        serializer.Serialize(message, stream);
        stream.Position = 0;
        return serializer.Deserialize(stream);
    }

    private sealed class LegacyCommandLineOptionMessagesSerializer : NamedPipeSerializer<CommandLineOptionMessages>, INamedPipeSerializer
    {
        public override int Id => CommandLineOptionMessagesFieldsId.MessagesSerializerId;

        protected override CommandLineOptionMessages DeserializeCore(Stream stream)
        {
            string? modulePath = null;
            CommandLineOptionMessage[] messages = [];

            ReadFields(stream, (fieldId, fieldSize) =>
            {
                switch (fieldId)
                {
                    case CommandLineOptionMessagesFieldsId.ModulePath:
                        modulePath = ReadStringValue(stream, fieldSize);
                        return true;

                    case CommandLineOptionMessagesFieldsId.CommandLineOptionMessageList:
                        messages = ReadMessages(stream);
                        return true;

                    default:
                        return false;
                }
            });

            return new(modulePath, messages);
        }

        protected override void SerializeCore(CommandLineOptionMessages objectToSerialize, Stream stream)
            => throw new NotSupportedException();

        private static CommandLineOptionMessage[] ReadMessages(Stream stream)
        {
            int length = ReadInt(stream);
            var messages = new CommandLineOptionMessage[length];

            for (int i = 0; i < length; i++)
            {
                string? name = null, description = null;
                bool? isHidden = null, isBuiltIn = null;

                ReadFields(stream, (fieldId, fieldSize) =>
                {
                    switch (fieldId)
                    {
                        case CommandLineOptionMessageFieldsId.Name:
                            name = ReadStringValue(stream, fieldSize);
                            return true;

                        case CommandLineOptionMessageFieldsId.Description:
                            description = ReadStringValue(stream, fieldSize);
                            return true;

                        case CommandLineOptionMessageFieldsId.IsHidden:
                            isHidden = ReadBool(stream);
                            return true;

                        case CommandLineOptionMessageFieldsId.IsBuiltIn:
                            isBuiltIn = ReadBool(stream);
                            return true;

                        default:
                            return false;
                    }
                });

                messages[i] = new CommandLineOptionMessage(name, description, isHidden, isBuiltIn);
            }

            return messages;
        }
    }

    // Exposes the protected registry lookup so the test can assert every id 0-12 is registered.
    // Exposes the protected registry lookups so the test can assert both the id-based mapping (every id 0-12 is
    // registered) and the type-based mapping (GetSerializer(Type), used by the runtime serialize path).
    private sealed class SerializerRegistry : NamedPipeBase
    {
        public INamedPipeSerializer Get(int id) => GetSerializer(id);

        public INamedPipeSerializer GetByType(Type type) => GetSerializer(type);
    }

    [TestMethod]
    public void RegisterAllSerializers_RegistersEveryWireId()
    {
        var registry = new SerializerRegistry();
        registry.RegisterAllSerializers();

        Assert.AreEqual(VoidResponseFieldsId.MessagesSerializerId, registry.Get(0).Id);
        Assert.AreEqual(TestHostCompletedRequestFieldsId.MessagesSerializerId, registry.Get(1).Id);
        Assert.AreEqual(TestHostProcessPIDRequestFieldsId.MessagesSerializerId, registry.Get(2).Id);
        Assert.AreEqual(CommandLineOptionMessagesFieldsId.MessagesSerializerId, registry.Get(3).Id);
        Assert.AreEqual(DiscoveredTestMessagesFieldsId.MessagesSerializerId, registry.Get(5).Id);
        Assert.AreEqual(TestResultMessagesFieldsId.MessagesSerializerId, registry.Get(6).Id);
        Assert.AreEqual(FileArtifactMessagesFieldsId.MessagesSerializerId, registry.Get(7).Id);
        Assert.AreEqual(TestSessionEventFieldsId.MessagesSerializerId, registry.Get(8).Id);
        Assert.AreEqual(HandshakeMessageFieldsId.MessagesSerializerId, registry.Get(9).Id);
        Assert.AreEqual(TestInProgressMessagesFieldsId.MessagesSerializerId, registry.Get(10).Id);
        // The two ids that used to be dropped at the SDK because they were never registered.
        Assert.AreEqual(AzureDevOpsLogMessageFieldsId.MessagesSerializerId, registry.Get(11).Id);
        Assert.AreEqual(DisplayMessageFieldsId.MessagesSerializerId, registry.Get(12).Id);

        // Reserved id 4 (formerly ModuleSerializer) must remain unregistered.
        Assert.ThrowsExactly<KeyNotFoundException>(() => registry.Get(4));

        // Pin the concrete serializer TYPE (not just a matching Id value) for the two ids that were being
        // dropped, so an accidental id/type misregistration is caught here too - both via id lookup and via the
        // type-based lookup (GetSerializer(Type)) that the runtime serialize path actually uses.
        Assert.IsInstanceOfType<AzureDevOpsLogMessageSerializer>(registry.Get(11));
        Assert.IsInstanceOfType<DisplayMessageSerializer>(registry.Get(12));
        Assert.IsInstanceOfType<AzureDevOpsLogMessageSerializer>(registry.GetByType(typeof(AzureDevOpsLogMessage)));
        Assert.IsInstanceOfType<DisplayMessageSerializer>(registry.GetByType(typeof(DisplayMessage)));
    }

    [TestMethod]
    public void AzureDevOpsLogMessage_RoundTrips()
    {
        var message = new AzureDevOpsLogMessage("MyExecId", "MyInstId", "##[group]Tests: MyAssembly (net9.0)");

        AzureDevOpsLogMessage actual = RoundTrip(new AzureDevOpsLogMessageSerializer(), message);

        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
        Assert.AreEqual(message.InstanceId, actual.InstanceId);
        Assert.AreEqual(message.LogText, actual.LogText);
    }

    [TestMethod]
    public void DisplayMessage_RoundTrips()
    {
        var message = new DisplayMessage("MyExecId", "MyInstId", 2, "A warning from the host");

        DisplayMessage actual = RoundTrip(new DisplayMessageSerializer(), message);

        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
        Assert.AreEqual(message.InstanceId, actual.InstanceId);
        Assert.AreEqual(message.Level, actual.Level);
        Assert.AreEqual(message.Text, actual.Text);
    }

    [TestMethod]
    [DataRow(false, DisplayName = "LegacyHandshakeWithoutTarget")]
    [DataRow(true, DisplayName = "TargetAndRuntimeAreSeparate")]
    public void HandshakeMessage_RoundTrips(bool includeTargetFramework)
    {
        var message = new HandshakeMessage(new Dictionary<byte, string>
        {
            [HandshakeMessagePropertyNames.PID] = "1234",
            [HandshakeMessagePropertyNames.SupportedProtocolVersions] = ProtocolConstants.SupportedVersions,
            [HandshakeMessagePropertyNames.Framework] = ".NET Framework 4.8.1",
        });
        if (includeTargetFramework)
        {
            message.Properties!.Add(HandshakeMessagePropertyNames.TargetFramework, "net472");
        }

        HandshakeMessage actual = RoundTrip(new HandshakeMessageSerializer(), message);

        Assert.IsNotNull(actual.Properties);
        Assert.AreEqual("1234", actual.Properties[HandshakeMessagePropertyNames.PID]);
        Assert.AreEqual(ProtocolConstants.SupportedVersions, actual.Properties[HandshakeMessagePropertyNames.SupportedProtocolVersions]);
        Assert.AreEqual(".NET Framework 4.8.1", actual.Properties[HandshakeMessagePropertyNames.Framework]);
        Assert.AreEqual(includeTargetFramework, actual.Properties.TryGetValue(21, out string? targetFramework));
        Assert.AreEqual(includeTargetFramework ? "net472" : null, targetFramework);
    }

    [TestMethod]
    public void TestResultMessages_RoundTrips()
    {
        var success = new SuccessfulTestResultMessage("uid", "displayName", TestStates.Passed, 100, "reason", "standardOutput", "errorOutput", "sessionUid");
        var fail = new FailedTestResultMessage("uid2", "displayName2", TestStates.Failed, 200, "reason", [new ExceptionMessage("errorMessage", "errorType", "stackTrace")], "standardOutput", "errorOutput", "sessionUid", "expectedValue", "actualValue");
        var message = new TestResultMessages("executionId", "instanceId", [success], [fail]);

        TestResultMessages actual = RoundTrip(new TestResultMessagesSerializer(), message);

        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
        Assert.AreEqual(message.InstanceId, actual.InstanceId);
        Assert.AreEqual("uid", actual.SuccessfulTestMessages[0].Uid);
        Assert.AreEqual("errorMessage", actual.FailedTestMessages[0].Exceptions?[0].ErrorMessage);
        Assert.AreEqual("expectedValue", actual.FailedTestMessages[0].Expected);
        Assert.AreEqual("actualValue", actual.FailedTestMessages[0].Actual);

        // RetryAttemptNumber/IsSuperseded were not supplied above (they default to null); confirm they round-trip
        // as absent rather than as some default sentinel value.
        Assert.IsNull(actual.SuccessfulTestMessages[0].RetryAttemptNumber);
        Assert.IsNull(actual.SuccessfulTestMessages[0].IsSuperseded);
        Assert.IsNull(actual.FailedTestMessages[0].RetryAttemptNumber);
        Assert.IsNull(actual.FailedTestMessages[0].IsSuperseded);
    }

    [TestMethod]
    public void TestResultMessages_RoundTripsWithRetryAttemptMetadata()
    {
        // A superseded (non-final) retry attempt that failed, followed by the final attempt that passed - the
        // typical shape produced by MSTest's [Retry] attribute for a flaky test that eventually succeeds.
        var supersededFail = new FailedTestResultMessage("uid", "displayName", TestStates.Failed, 100, "reason", null, "standardOutput", "errorOutput", "sessionUid", null, null, RetryAttemptNumber: 1, IsSuperseded: true);
        var finalSuccess = new SuccessfulTestResultMessage("uid", "displayName", TestStates.Passed, 120, "reason", "standardOutput", "errorOutput", "sessionUid", RetryAttemptNumber: 2, IsSuperseded: false);
        var message = new TestResultMessages("executionId", "instanceId", [finalSuccess], [supersededFail]);

        TestResultMessages actual = RoundTrip(new TestResultMessagesSerializer(), message);

        Assert.AreEqual(2, actual.SuccessfulTestMessages[0].RetryAttemptNumber);
        Assert.IsFalse(actual.SuccessfulTestMessages[0].IsSuperseded);
        Assert.AreEqual(1, actual.FailedTestMessages[0].RetryAttemptNumber);
        Assert.IsTrue(actual.FailedTestMessages[0].IsSuperseded);
    }

    [TestMethod]
    public void FailedTestResultMessageFieldIds_Expected_And_Actual_AreStable()
    {
        // These are externally shared wire ids: the SDK decodes them with its own vendored copy of the same
        // numbers, so renumbering either one would silently break cross-process decoding without failing the
        // round-trip tests (which use the same constant on both writer and reader). Pin the literals here.
        // The declared values are read via reflection (a runtime read, not a compile-time constant) so that
        // renumbering the constant is actually caught rather than folded away by the compiler.
        Assert.AreEqual((ushort)10, GetConstantValue(nameof(FailedTestResultMessageFieldsId.Expected)));
        Assert.AreEqual((ushort)11, GetConstantValue(nameof(FailedTestResultMessageFieldsId.Actual)));

        static ushort GetConstantValue(string fieldName)
            => (ushort)typeof(FailedTestResultMessageFieldsId).GetField(fieldName)!.GetRawConstantValue()!;
    }

    [TestMethod]
    public void TestResultMessageFieldIds_RetryAttempt_AreStable()
    {
        // Externally shared wire ids for the retry-attempt metadata added on top of Expected/Actual; renumbering
        // any of these would silently break cross-process decoding without failing the round-trip tests (which
        // use the same constant on both writer and reader). Pin the literals here, read via reflection (a runtime
        // read, not a compile-time constant) so that renumbering is actually caught rather than folded away.
        Assert.AreEqual((ushort)9, GetConstantValue(typeof(SuccessfulTestResultMessageFieldsId), nameof(SuccessfulTestResultMessageFieldsId.RetryAttemptNumber)));
        Assert.AreEqual((ushort)10, GetConstantValue(typeof(SuccessfulTestResultMessageFieldsId), nameof(SuccessfulTestResultMessageFieldsId.IsSuperseded)));
        Assert.AreEqual((ushort)12, GetConstantValue(typeof(FailedTestResultMessageFieldsId), nameof(FailedTestResultMessageFieldsId.RetryAttemptNumber)));
        Assert.AreEqual((ushort)13, GetConstantValue(typeof(FailedTestResultMessageFieldsId), nameof(FailedTestResultMessageFieldsId.IsSuperseded)));

        static ushort GetConstantValue(Type declaringType, string fieldName)
            => (ushort)declaringType.GetField(fieldName)!.GetRawConstantValue()!;
    }

    [TestMethod]
    public void FileArtifactMessageFieldIds_AreStable()
    {
        // These are externally shared wire ids (the SDK decodes them with its own vendored copy of the same
        // numbers), so renumbering them would silently break cross-process decoding without failing the
        // round-trip tests (which use the same constant on both writer and reader). Pin the literal here.
        // The declared value is read via reflection (a runtime read, not a compile-time constant) so that
        // renumbering the constant is actually caught rather than folded away by the compiler.
        Assert.AreEqual((ushort)6, GetConstantValue(nameof(FileArtifactMessageFieldsId.SessionUid)));
        Assert.AreEqual((ushort)7, GetConstantValue(nameof(FileArtifactMessageFieldsId.Kind)));
        Assert.AreEqual((ushort)8, GetConstantValue(nameof(FileArtifactMessageFieldsId.InputArtifactPaths)));

        static ushort GetConstantValue(string fieldName)
            => (ushort)typeof(FileArtifactMessageFieldsId).GetField(fieldName)!.GetRawConstantValue()!;
    }

    [TestMethod]
    public void FileArtifactTransferFieldIds_AreStable()
    {
        Assert.AreEqual((ushort)1, GetConstantValue(typeof(FileArtifactTransferRequestFieldsId), nameof(FileArtifactTransferRequestFieldsId.ExecutionId)));
        Assert.AreEqual((ushort)2, GetConstantValue(typeof(FileArtifactTransferRequestFieldsId), nameof(FileArtifactTransferRequestFieldsId.InstanceId)));
        Assert.AreEqual((ushort)3, GetConstantValue(typeof(FileArtifactTransferRequestFieldsId), nameof(FileArtifactTransferRequestFieldsId.TransferId)));
        Assert.AreEqual((ushort)4, GetConstantValue(typeof(FileArtifactTransferRequestFieldsId), nameof(FileArtifactTransferRequestFieldsId.FileName)));
        Assert.AreEqual((ushort)5, GetConstantValue(typeof(FileArtifactTransferRequestFieldsId), nameof(FileArtifactTransferRequestFieldsId.TotalLength)));
        Assert.AreEqual((ushort)6, GetConstantValue(typeof(FileArtifactTransferRequestFieldsId), nameof(FileArtifactTransferRequestFieldsId.Offset)));
        Assert.AreEqual((ushort)7, GetConstantValue(typeof(FileArtifactTransferRequestFieldsId), nameof(FileArtifactTransferRequestFieldsId.Data)));
        Assert.AreEqual((ushort)8, GetConstantValue(typeof(FileArtifactTransferRequestFieldsId), nameof(FileArtifactTransferRequestFieldsId.IsFinal)));
        Assert.AreEqual((ushort)1, GetConstantValue(typeof(FileArtifactTransferResponseFieldsId), nameof(FileArtifactTransferResponseFieldsId.NextOffset)));
        Assert.AreEqual((ushort)2, GetConstantValue(typeof(FileArtifactTransferResponseFieldsId), nameof(FileArtifactTransferResponseFieldsId.FullPath)));
        Assert.AreEqual((ushort)3, GetConstantValue(typeof(FileArtifactTransferResponseFieldsId), nameof(FileArtifactTransferResponseFieldsId.Error)));

        static ushort GetConstantValue(Type declaringType, string fieldName)
            => (ushort)declaringType.GetField(fieldName)!.GetRawConstantValue()!;
    }

    [TestMethod]
    public void DiscoveredTestMessages_RoundTripsWithTraitsAndParameters()
    {
        var message = new DiscoveredTestMessages(
            "executionId",
            "instanceId",
            [
                new DiscoveredTestMessage("Uid1", "Display1", "file1.cs", 19, "NS1", "Type1", "TM1", ["p1", "p2"], [new TraitMessage("Key1", "Value1"), new TraitMessage("Key2", string.Empty)]),
                new DiscoveredTestMessage("Uid2", "Display2", null, null, "NS2", "Type2", "TM2", [], []),
            ]);

        DiscoveredTestMessages actual = RoundTrip(new DiscoveredTestMessagesSerializer(), message);

        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
        Assert.HasCount(2, actual.DiscoveredMessages);

        DiscoveredTestMessage first = actual.DiscoveredMessages[0];
        Assert.AreEqual("Uid1", first.Uid);
        Assert.HasCount(2, first.ParameterTypeFullNames!);
        Assert.HasCount(2, first.Traits);
        Assert.AreEqual("Key1", first.Traits[0].Key);
        Assert.AreEqual("Value1", first.Traits[0].Value);
        Assert.AreEqual("Key2", first.Traits[1].Key);
        Assert.AreEqual(string.Empty, first.Traits[1].Value);

        DiscoveredTestMessage second = actual.DiscoveredMessages[1];
        Assert.AreEqual("Uid2", second.Uid);
        Assert.IsEmpty(second.Traits);
    }

    [TestMethod]
    public void VoidResponse_RoundTrips()
    {
        VoidResponse actual = RoundTrip(new VoidResponseSerializer(), VoidResponse.CachedInstance);

        Assert.IsNotNull(actual);
    }

    [TestMethod]
    public void TestHostCompletedRequest_RoundTrips()
    {
        TestHostCompletedRequest actual = RoundTrip(new TestHostCompletedRequestSerializer(), new TestHostCompletedRequest(42));

        Assert.AreEqual(42, actual.ExitCode);
    }

    [TestMethod]
    public void TestHostProcessPIDRequest_RoundTrips()
    {
        TestHostProcessPIDRequest actual = RoundTrip(new TestHostProcessPIDRequestSerializer(), new TestHostProcessPIDRequest(1234));

        Assert.AreEqual(1234, actual.PID);
    }

    [TestMethod]
    public void CommandLineOptionMessages_RoundTrips()
    {
        var message = new CommandLineOptionMessages(
            "path/to/module.dll",
            [
                new CommandLineOptionMessage("--filter", "Filter tests", false, true, "FilterProvider", 1, int.MaxValue),
                new CommandLineOptionMessage("--hidden", null, true, false),
            ]);

        CommandLineOptionMessages actual = RoundTrip(new CommandLineOptionMessagesSerializer(), message);

        Assert.AreEqual(message.ModulePath, actual.ModulePath);
        Assert.HasCount(2, actual.CommandLineOptionMessageList!);
        Assert.AreEqual("--filter", actual.CommandLineOptionMessageList![0].Name);
        Assert.AreEqual("Filter tests", actual.CommandLineOptionMessageList[0].Description);
        Assert.IsFalse(actual.CommandLineOptionMessageList[0].IsHidden);
        Assert.IsTrue(actual.CommandLineOptionMessageList[0].IsBuiltIn);
        Assert.AreEqual("FilterProvider", actual.CommandLineOptionMessageList[0].ProviderUid);
        Assert.AreEqual(1, actual.CommandLineOptionMessageList[0].MinimumArity);
        Assert.AreEqual(int.MaxValue, actual.CommandLineOptionMessageList[0].MaximumArity);
        Assert.IsNull(actual.CommandLineOptionMessageList[1].Description);
        Assert.IsTrue(actual.CommandLineOptionMessageList[1].IsHidden);
    }

    [TestMethod]
    public void CommandLineOptionMessageFieldIds_ProviderAndArity_AreStable()
    {
        Assert.AreEqual((ushort)6, GetConstantValue(nameof(CommandLineOptionMessageFieldsId.ProviderUid)));
        Assert.AreEqual((ushort)7, GetConstantValue(nameof(CommandLineOptionMessageFieldsId.MinimumArity)));
        Assert.AreEqual((ushort)8, GetConstantValue(nameof(CommandLineOptionMessageFieldsId.MaximumArity)));

        static ushort GetConstantValue(string fieldName)
            => (ushort)typeof(CommandLineOptionMessageFieldsId).GetField(fieldName)!.GetRawConstantValue()!;
    }

    [TestMethod]
    public void CommandLineOptionMessages_LegacyReaderSkipsProviderAndArityMetadata()
    {
        var message = new CommandLineOptionMessages(
            "path/to/module.dll",
            [new CommandLineOptionMessage("--filter", "Filter tests", false, true, "FilterProvider", 1, int.MaxValue)]);
        using var stream = new MemoryStream();
        new CommandLineOptionMessagesSerializer().Serialize(message, stream);
        stream.Position = 0;

        CommandLineOptionMessages actual = new LegacyCommandLineOptionMessagesSerializer().Deserialize(stream);

        Assert.AreEqual(message.ModulePath, actual.ModulePath);
        Assert.HasCount(1, actual.CommandLineOptionMessageList!);
        Assert.AreEqual("--filter", actual.CommandLineOptionMessageList![0].Name);
        Assert.AreEqual("Filter tests", actual.CommandLineOptionMessageList[0].Description);
        Assert.IsFalse(actual.CommandLineOptionMessageList[0].IsHidden);
        Assert.IsTrue(actual.CommandLineOptionMessageList[0].IsBuiltIn);
        Assert.IsNull(actual.CommandLineOptionMessageList[0].ProviderUid);
        Assert.IsNull(actual.CommandLineOptionMessageList[0].MinimumArity);
        Assert.IsNull(actual.CommandLineOptionMessageList[0].MaximumArity);
    }

    [TestMethod]
    public void FileArtifactMessages_RoundTrips()
    {
        var message = new FileArtifactMessages(
            "executionId",
            "instanceId",
            [
                new FileArtifactMessage(
                    "full/path.txt",
                    "artifact",
                    "desc",
                    "testUid",
                    "testDisplay",
                    "sessionUid",
                    "microsoft.testing.trx",
                    ["input/first.txt", "input/second.txt"]),
                new FileArtifactMessage(
                    "other.txt",
                    "other",
                    null,
                    null,
                    null,
                    null,
                    "microsoft.testing.coverage",
                    ["input/coverage.txt"]),
            ]);

        FileArtifactMessages actual = RoundTrip(new FileArtifactMessagesSerializer(), message);

        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
        Assert.HasCount(2, actual.FileArtifacts);
        Assert.AreEqual("full/path.txt", actual.FileArtifacts[0].FullPath);
        Assert.AreEqual("sessionUid", actual.FileArtifacts[0].SessionUid);
        Assert.AreEqual("microsoft.testing.trx", actual.FileArtifacts[0].Kind);
        Assert.AreSequenceEqual(
            ["input/first.txt", "input/second.txt"],
            actual.FileArtifacts[0].InputArtifactPaths);
        Assert.AreEqual("other.txt", actual.FileArtifacts[1].FullPath);
        Assert.IsNull(actual.FileArtifacts[1].Description);
        Assert.AreEqual("microsoft.testing.coverage", actual.FileArtifacts[1].Kind);
        Assert.AreSequenceEqual(["input/coverage.txt"], actual.FileArtifacts[1].InputArtifactPaths);
    }

    [TestMethod]
    public void FileArtifactTransferRequest_RoundTrips()
    {
        var message = new FileArtifactTransferRequest(
            "executionId",
            "instanceId",
            "transferId",
            "results.trx",
            1234567890123,
            1048576,
            [0, 1, 2, 255],
            true);

        FileArtifactTransferRequest actual = RoundTrip(new FileArtifactTransferRequestSerializer(), message);

        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
        Assert.AreEqual(message.InstanceId, actual.InstanceId);
        Assert.AreEqual(message.TransferId, actual.TransferId);
        Assert.AreEqual(message.FileName, actual.FileName);
        Assert.AreEqual(message.TotalLength, actual.TotalLength);
        Assert.AreEqual(message.Offset, actual.Offset);
        Assert.AreSequenceEqual(message.Data, actual.Data);
        Assert.AreEqual(message.IsFinal, actual.IsFinal);
    }

    [TestMethod]
    public void FileArtifactTransferResponse_RoundTrips()
    {
        var message = new FileArtifactTransferResponse(
            1234567890123,
            @"C:\results\results.trx",
            null);

        FileArtifactTransferResponse actual = RoundTrip(new FileArtifactTransferResponseSerializer(), message);

        Assert.AreEqual(message.NextOffset, actual.NextOffset);
        Assert.AreEqual(message.FullPath, actual.FullPath);
        Assert.IsNull(actual.Error);
    }

    [TestMethod]
    public void FileArtifactTransferRequest_RejectsOversizedChunkBeforeAllocation()
    {
        const int OversizedChunkLength = 1_048_577;
        var serializer = new FileArtifactTransferRequestSerializer();
        var message = new FileArtifactTransferRequest(
            "executionId",
            "instanceId",
            "transferId",
            "results.trx",
            OversizedChunkLength,
            0,
            new byte[OversizedChunkLength],
            true);
        using var stream = new MemoryStream();
        serializer.Serialize(message, stream);
        stream.Position = 0;

        Assert.ThrowsExactly<InvalidDataException>(() => serializer.Deserialize(stream));
    }

    [TestMethod]
    public void FileArtifactTransferRequest_RejectsMissingRequiredFields()
    {
        using var stream = new MemoryStream(BitConverter.GetBytes((ushort)0));

        Assert.ThrowsExactly<InvalidDataException>(
            () => new FileArtifactTransferRequestSerializer().Deserialize(stream));
    }

    [TestMethod]
    public void FileArtifactTransferResponse_RejectsMissingNextOffset()
    {
        using var stream = new MemoryStream(BitConverter.GetBytes((ushort)0));

        Assert.ThrowsExactly<InvalidDataException>(
            () => new FileArtifactTransferResponseSerializer().Deserialize(stream));
    }

    [TestMethod]
    public void TestSessionEvent_RoundTrips()
    {
        var message = new TestSessionEvent(SessionEventTypes.TestSessionStart, "sessionUid", "executionId");

        TestSessionEvent actual = RoundTrip(new TestSessionEventSerializer(), message);

        Assert.AreEqual(SessionEventTypes.TestSessionStart, actual.SessionType);
        Assert.AreEqual("sessionUid", actual.SessionUid);
        Assert.AreEqual("executionId", actual.ExecutionId);
    }

    [TestMethod]
    public void TestInProgressMessages_RoundTrips()
    {
        var message = new TestInProgressMessages(
            "executionId",
            "instanceId",
            [new TestInProgressMessage("uid1", "display1"), new TestInProgressMessage("uid2", "display2")]);

        TestInProgressMessages actual = RoundTrip(new TestInProgressMessagesSerializer(), message);

        Assert.AreEqual(message.ExecutionId, actual.ExecutionId);
        Assert.HasCount(2, actual.InProgressMessages);
        Assert.AreEqual("uid1", actual.InProgressMessages[0].Uid);
        Assert.AreEqual("display2", actual.InProgressMessages[1].DisplayName);
    }

    [TestMethod]
    public void TestProgressSnapshot_EncodesPinnedWireLayoutAndRoundTrips()
    {
        var message = new TestProgressSnapshot("exec", "inst", "session", 3_000_000_000L, long.MaxValue, true);

        using var actualBytes = new MemoryStream();
        new TestProgressSnapshotSerializer().Serialize(message, actualBytes);

        // Independent encoder of the agreed SDK contract: ushort field count, then [ushort id][int size][payload] in
        // id order with little-endian primitives and UTF-8 strings.
        using var expectedBytes = new MemoryStream();
        using (var writer = new BinaryWriter(expectedBytes, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ushort)6);
            WriteStringField(writer, 1, "exec");
            WriteStringField(writer, 2, "inst");
            WriteStringField(writer, 3, "session");
            writer.Write((ushort)4);
            writer.Write(sizeof(long));
            writer.Write(3_000_000_000L);
            writer.Write((ushort)5);
            writer.Write(sizeof(long));
            writer.Write(long.MaxValue);
            writer.Write((ushort)6);
            writer.Write(sizeof(bool));
            writer.Write(true);
        }

        Assert.AreEqual(20, new TestProgressSnapshotSerializer().Id);
        Assert.AreSequenceEqual(expectedBytes.ToArray(), actualBytes.ToArray());
        Assert.AreEqual(message, RoundTrip(new TestProgressSnapshotSerializer(), message));
    }

    [TestMethod]
    public void TestProgressSnapshot_MissingFieldsStayDistinguishableFromDefaults()
    {
        Assert.AreEqual(
            new TestProgressSnapshot(null, null, null, null, null, null),
            RoundTrip(new TestProgressSnapshotSerializer(), new TestProgressSnapshot(null, null, null, null, null, null)));
        Assert.AreEqual(
            new TestProgressSnapshot(null, null, "session", 0, 0, false),
            RoundTrip(new TestProgressSnapshotSerializer(), new TestProgressSnapshot(null, null, "session", 0, 0, false)));
    }

    [TestMethod]
    public void TestProgressSnapshot_UnknownFieldsAreSkipped()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ushort)4);
            writer.Write((ushort)99);
            writer.Write(3);
            writer.Write(new byte[] { 1, 2, 3 });
            writer.Write((ushort)4);
            writer.Write(sizeof(long));
            writer.Write(2L);
            WriteStringField(writer, 77, "future");
            writer.Write((ushort)6);
            writer.Write(sizeof(bool));
            writer.Write(true);
        }

        stream.Position = 0;

        Assert.AreEqual(new TestProgressSnapshot(null, null, null, 2, null, true), new TestProgressSnapshotSerializer().Deserialize(stream));
    }

    [TestMethod]
    public void RegisterAllSerializers_RegistersTestProgressSnapshot()
    {
        var registry = new SerializerRegistry();
        registry.RegisterAllSerializers();

        Assert.IsInstanceOfType<TestProgressSnapshotSerializer>(registry.Get(20));
        Assert.IsInstanceOfType<TestProgressSnapshotSerializer>(registry.GetByType(typeof(TestProgressSnapshot)));
        Assert.ThrowsExactly<KeyNotFoundException>(() => registry.Get(19));
    }

    private static void WriteStringField(BinaryWriter writer, ushort id, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        writer.Write(id);
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    [TestMethod]
    public void AzureDevOpsLogMessage_RoundTripsWithNullOptionalFields()
    {
        var message = new AzureDevOpsLogMessage(null, null, "##[endgroup]");

        AzureDevOpsLogMessage actual = RoundTrip(new AzureDevOpsLogMessageSerializer(), message);

        Assert.IsNull(actual.ExecutionId);
        Assert.IsNull(actual.InstanceId);
        Assert.AreEqual("##[endgroup]", actual.LogText);
    }

    [TestMethod]
    public void DisplayMessage_RoundTripsWithNullOptionalFields()
    {
        var message = new DisplayMessage(null, null, 0, null);

        DisplayMessage actual = RoundTrip(new DisplayMessageSerializer(), message);

        Assert.IsNull(actual.ExecutionId);
        Assert.IsNull(actual.InstanceId);
        Assert.AreEqual(0, actual.Level);
        Assert.IsNull(actual.Text);
    }
}
