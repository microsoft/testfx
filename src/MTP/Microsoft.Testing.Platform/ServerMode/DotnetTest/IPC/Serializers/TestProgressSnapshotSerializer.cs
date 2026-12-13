// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.IPC.Models;

namespace Microsoft.Testing.Platform.IPC.Serializers;

/*
    TestProgressSnapshot (20):
    |---FieldCount---| 2 bytes
    ExecutionId (1, string), InstanceId (2, string), SessionUid (3, string), CompletedUnits (4, long),
    TotalUnits (5, long), IsPlanSealed (6, bool). Null fields are omitted; unknown fields are skipped.
*/
internal sealed class TestProgressSnapshotSerializer : NamedPipeSerializer<TestProgressSnapshot>, INamedPipeSerializer
{
    public override int Id => TestProgressSnapshotFieldsId.MessagesSerializerId;

    protected override TestProgressSnapshot DeserializeCore(Stream stream)
    {
        string? executionId = null;
        string? instanceId = null;
        string? sessionUid = null;
        long? completedUnits = null;
        long? totalUnits = null;
        bool? isPlanSealed = null;

        ReadFields(stream, (fieldId, fieldSize) =>
        {
            if (TryReadExecutionScopedField(stream, fieldId, fieldSize, ref executionId, ref instanceId))
            {
                return true;
            }

            switch (fieldId)
            {
                case TestProgressSnapshotFieldsId.SessionUid:
                    sessionUid = ReadStringValue(stream, fieldSize);
                    return true;

                case TestProgressSnapshotFieldsId.CompletedUnits:
                    completedUnits = ReadFieldPayload(stream, fieldSize, ReadLong);
                    return true;

                case TestProgressSnapshotFieldsId.TotalUnits:
                    totalUnits = ReadFieldPayload(stream, fieldSize, ReadLong);
                    return true;

                case TestProgressSnapshotFieldsId.IsPlanSealed:
                    isPlanSealed = ReadFieldPayload(stream, fieldSize, ReadBool);
                    return true;

                default:
                    return false;
            }
        });

        return new(executionId, instanceId, sessionUid, completedUnits, totalUnits, isPlanSealed);
    }

    protected override void SerializeCore(TestProgressSnapshot objectToSerialize, Stream stream)
    {
        WriteExecutionScopedHeader(stream, objectToSerialize.ExecutionId, objectToSerialize.InstanceId, (ushort)(
            (objectToSerialize.SessionUid is null ? 0 : 1)
            + (objectToSerialize.CompletedUnits is null ? 0 : 1)
            + (objectToSerialize.TotalUnits is null ? 0 : 1)
            + (objectToSerialize.IsPlanSealed is null ? 0 : 1)));
        WriteField(stream, TestProgressSnapshotFieldsId.SessionUid, objectToSerialize.SessionUid);
        WriteField(stream, TestProgressSnapshotFieldsId.CompletedUnits, objectToSerialize.CompletedUnits);
        WriteField(stream, TestProgressSnapshotFieldsId.TotalUnits, objectToSerialize.TotalUnits);
        WriteField(stream, TestProgressSnapshotFieldsId.IsPlanSealed, objectToSerialize.IsPlanSealed);
    }
}
