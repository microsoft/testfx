// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.IPC.Models;

namespace Microsoft.Testing.Platform.IPC.Serializers;

internal sealed partial class TestResultMessagesSerializer : NamedPipeSerializer<TestResultMessages>, INamedPipeSerializer
{
    public override int Id => TestResultMessagesFieldsId.MessagesSerializerId;

    protected override TestResultMessages DeserializeCore(Stream stream)
    {
        TestResultMessagesFields fields = ReadFields(
            stream,
            new TestResultMessagesFields
            {
                SuccessfulTestResultMessages = [],
                FailedTestResultMessages = [],
            },
            static (stream, fieldId, fieldSize, fields) =>
            {
                if (TryReadExecutionScopedField(stream, fieldId, fieldSize, ref fields.ExecutionId, ref fields.InstanceId))
                {
                    return fields;
                }

                switch (fieldId)
                {
                    case TestResultMessagesFieldsId.SuccessfulTestMessageList:
                        fields.SuccessfulTestResultMessages = ReadFieldPayload(stream, fieldSize, ReadSuccessfulTestMessagesPayload);
                        return fields;

                    case TestResultMessagesFieldsId.FailedTestMessageList:
                        fields.FailedTestResultMessages = ReadFieldPayload(stream, fieldSize, ReadFailedTestMessagesPayload);
                        return fields;

                    default:
                        return null;
                }
            });

        return new(
            fields.ExecutionId,
            fields.InstanceId,
            fields.SuccessfulTestResultMessages,
            fields.FailedTestResultMessages);
    }

    private static SuccessfulTestResultMessage[] ReadSuccessfulTestMessagesPayload(Stream stream)
    {
        int length = ReadCollectionLength(stream, sizeof(ushort));
        var successfulTestResultMessages = new SuccessfulTestResultMessage[length];
        for (int i = 0; i < length; i++)
        {
            CommonTestResultFields fields = ReadFields(stream, default(CommonTestResultFields), static (stream, fieldId, fieldSize, fields) =>
                TryReadCommonTestResultField(
                    stream,
                    fieldId,
                    fieldSize,
                    ref fields,
                    SuccessfulTestResultMessageFieldsId.StandardOutput,
                    SuccessfulTestResultMessageFieldsId.ErrorOutput,
                    SuccessfulTestResultMessageFieldsId.SessionUid,
                    SuccessfulTestResultMessageFieldsId.RetryAttemptNumber,
                    SuccessfulTestResultMessageFieldsId.IsSuperseded)
                    ? fields
                    : null);

            successfulTestResultMessages[i] = new SuccessfulTestResultMessage(fields.Uid, fields.DisplayName, fields.State, fields.Duration, fields.Reason, fields.StandardOutput, fields.ErrorOutput, fields.SessionUid, fields.RetryAttemptNumber, fields.IsSuperseded);
        }

        return successfulTestResultMessages;
    }

    private static FailedTestResultMessage[] ReadFailedTestMessagesPayload(Stream stream)
    {
        int length = ReadCollectionLength(stream, sizeof(ushort));
        var failedTestResultMessages = new FailedTestResultMessage[length];
        for (int i = 0; i < length; i++)
        {
            FailedTestResultFields fields = ReadFields(
                stream,
                new FailedTestResultFields { ExceptionMessages = [] },
                static (stream, fieldId, fieldSize, fields) =>
                {
                    switch (fieldId)
                    {
                        case FailedTestResultMessageFieldsId.ExceptionMessageList:
                            fields.ExceptionMessages = ReadFieldPayload(stream, fieldSize, ReadExceptionMessagesPayload);
                            return fields;

                        case FailedTestResultMessageFieldsId.Expected:
                            fields.Expected = ReadStringValue(stream, fieldSize);
                            return fields;

                        case FailedTestResultMessageFieldsId.Actual:
                            fields.Actual = ReadStringValue(stream, fieldSize);
                            return fields;

                        default:
                            return TryReadCommonTestResultField(
                                stream,
                                fieldId,
                                fieldSize,
                                ref fields.Common,
                                FailedTestResultMessageFieldsId.StandardOutput,
                                FailedTestResultMessageFieldsId.ErrorOutput,
                                FailedTestResultMessageFieldsId.SessionUid,
                                FailedTestResultMessageFieldsId.RetryAttemptNumber,
                                FailedTestResultMessageFieldsId.IsSuperseded)
                                ? fields
                                : null;
                    }
                });

            failedTestResultMessages[i] = new FailedTestResultMessage(
                fields.Common.Uid,
                fields.Common.DisplayName,
                fields.Common.State,
                fields.Common.Duration,
                fields.Common.Reason,
                fields.ExceptionMessages,
                fields.Common.StandardOutput,
                fields.Common.ErrorOutput,
                fields.Common.SessionUid,
                fields.Expected,
                fields.Actual,
                fields.Common.RetryAttemptNumber,
                fields.Common.IsSuperseded);
        }

        return failedTestResultMessages;
    }

    // The Uid, DisplayName, State, Duration and Reason field ids are identical for successful and failed test
    // result messages, so they can be matched directly. The StandardOutput, ErrorOutput, SessionUid,
    // RetryAttemptNumber and IsSuperseded field ids differ between the two message types (a failed message
    // inserts ExceptionMessageList/Expected/Actual before them), so they are passed in by the caller.
    private static bool TryReadCommonTestResultField(Stream stream, ushort fieldId, int fieldSize, ref CommonTestResultFields fields, ushort standardOutputFieldId, ushort errorOutputFieldId, ushort sessionUidFieldId, ushort retryAttemptNumberFieldId, ushort isSupersededFieldId)
    {
        switch (fieldId)
        {
            case SuccessfulTestResultMessageFieldsId.Uid:
                fields.Uid = ReadStringValue(stream, fieldSize);
                return true;

            case SuccessfulTestResultMessageFieldsId.DisplayName:
                fields.DisplayName = ReadStringValue(stream, fieldSize);
                return true;

            case SuccessfulTestResultMessageFieldsId.State:
                fields.State = ReadByte(stream);
                return true;

            case SuccessfulTestResultMessageFieldsId.Duration:
                fields.Duration = ReadLong(stream);
                return true;

            case SuccessfulTestResultMessageFieldsId.Reason:
                fields.Reason = ReadStringValue(stream, fieldSize);
                return true;
        }

        if (fieldId == standardOutputFieldId)
        {
            fields.StandardOutput = ReadStringValue(stream, fieldSize);
            return true;
        }

        if (fieldId == errorOutputFieldId)
        {
            fields.ErrorOutput = ReadStringValue(stream, fieldSize);
            return true;
        }

        if (fieldId == sessionUidFieldId)
        {
            fields.SessionUid = ReadStringValue(stream, fieldSize);
            return true;
        }

        if (fieldId == retryAttemptNumberFieldId)
        {
            fields.RetryAttemptNumber = ReadInt(stream);
            return true;
        }

        if (fieldId == isSupersededFieldId)
        {
            fields.IsSuperseded = ReadBool(stream);
            return true;
        }

        return false;
    }

    private static ExceptionMessage[] ReadExceptionMessagesPayload(Stream stream)
    {
        int length = ReadCollectionLength(stream, sizeof(ushort));
        var exceptionMessages = new ExceptionMessage[length];

        for (int i = 0; i < length; i++)
        {
            ExceptionFields fields = ReadFields(stream, default(ExceptionFields), static (stream, fieldId, fieldSize, fields) =>
            {
                switch (fieldId)
                {
                    case ExceptionMessageFieldsId.ErrorMessage:
                        fields.ErrorMessage = ReadStringValue(stream, fieldSize);
                        return fields;

                    case ExceptionMessageFieldsId.ErrorType:
                        fields.ErrorType = ReadStringValue(stream, fieldSize);
                        return fields;

                    case ExceptionMessageFieldsId.StackTrace:
                        fields.StackTrace = ReadStringValue(stream, fieldSize);
                        return fields;

                    default:
                        return null;
                }
            });

            exceptionMessages[i] = new ExceptionMessage(fields.ErrorMessage, fields.ErrorType, fields.StackTrace);
        }

        return exceptionMessages;
    }

    protected override void SerializeCore(TestResultMessages objectToSerialize, Stream stream)
    {
        WriteExecutionScopedHeader(
            stream,
            objectToSerialize.ExecutionId,
            objectToSerialize.InstanceId,
            (ushort)((IsNullOrEmpty(objectToSerialize.SuccessfulTestMessages) ? 0 : 1) +
                (IsNullOrEmpty(objectToSerialize.FailedTestMessages) ? 0 : 1)));

        WriteSuccessfulTestMessagesPayload(stream, objectToSerialize.SuccessfulTestMessages);
        WriteFailedTestMessagesPayload(stream, objectToSerialize.FailedTestMessages);
    }
}
