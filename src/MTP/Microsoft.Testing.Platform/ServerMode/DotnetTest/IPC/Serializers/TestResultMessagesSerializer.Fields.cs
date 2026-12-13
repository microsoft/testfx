// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.IPC.Models;

namespace Microsoft.Testing.Platform.IPC.Serializers;

/*
  |---FieldCount---| 2 bytes

  |---ExecutionId Id---| (2 bytes)
  |---ExecutionId Size---| (4 bytes)
  |---ExecutionId Value---| (n bytes)

  |---InstanceId Id---| (2 bytes)
  |---InstanceId Size---| (4 bytes)
  |---InstanceId Value---| (n bytes)

  |---SuccessfulTestMessageList Id---| (2 bytes)
  |---SuccessfulTestMessageList Size---| (4 bytes)
  |---SuccessfulTestMessageList Value---| (n bytes)
      |---SuccessfulTestMessageList Length---| (4 bytes)

      |---SuccessfulTestMessageList[0] FieldCount---| 2 bytes

      |---SuccessfulTestMessageList[0].Uid Id---| (2 bytes)
      |---SuccessfulTestMessageList[0].Uid Size---| (4 bytes)
      |---SuccessfulTestMessageList[0].Uid Value---| (n bytes)

      |---SuccessfulTestMessageList[0].DisplayName Id---| (2 bytes)
      |---SuccessfulTestMessageList[0].DisplayName Size---| (4 bytes)
      |---SuccessfulTestMessageList[0].DisplayName Value---| (n bytes)

      |---SuccessfulTestMessageList[0].State Id---| (2 bytes)
      |---SuccessfulTestMessageList[0].State Size---| (1 byte)
      |---SuccessfulTestMessageList[0].State Value---| (n bytes)

      |---SuccessfulTestMessageList[0].Duration Id---| (2 bytes)
      |---SuccessfulTestMessageList[0].Duration Size---| (8 bytes)
      |---SuccessfulTestMessageList[0].Duration Value---| (n bytes)

      |---SuccessfulTestMessageList[0].Reason Id---| (2 bytes)
      |---SuccessfulTestMessageList[0].Reason Size---| (4 bytes)
      |---SuccessfulTestMessageList[0].Reason Value---| (n bytes)

      |---SuccessfulTestMessageList[0].StandardOutput Id---| (2 bytes)
      |---SuccessfulTestMessageList[0].StandardOutput Size---| (4 bytes)
      |---SuccessfulTestMessageList[0].StandardOutput Value---| (n bytes)

      |---SuccessfulTestMessageList[0].StandardError Id---| (2 bytes)
      |---SuccessfulTestMessageList[0].StandardError Size---| (4 bytes)
      |---SuccessfulTestMessageList[0].StandardError Value---| (n bytes)

      |---SuccessfulTestMessageList[0].SessionUid Id---| (2 bytes)
      |---SuccessfulTestMessageList[0].SessionUid Size---| (4 bytes)
      |---SuccessfulTestMessageList[0].SessionUid Value---| (n bytes)

      |---SuccessfulTestMessageList[0].RetryAttemptNumber Id---| (2 bytes)
      |---SuccessfulTestMessageList[0].RetryAttemptNumber Size---| (4 bytes)
      |---SuccessfulTestMessageList[0].RetryAttemptNumber Value---| (n bytes)

      |---SuccessfulTestMessageList[0].IsSuperseded Id---| (2 bytes)
      |---SuccessfulTestMessageList[0].IsSuperseded Size---| (1 byte)
      |---SuccessfulTestMessageList[0].IsSuperseded Value---| (n bytes)

  |---FailedTestMessageList Id---| (2 bytes)
  |---FailedTestMessageList Size---| (4 bytes)
  |---FailedTestMessageList Value---| (n bytes)
      |---FailedTestMessageList Length---| (4 bytes)

      |---FailedTestMessageList[0] FieldCount---| 2 bytes

      |---FailedTestMessageList[0].Uid Id---| (2 bytes)
      |---FailedTestMessageList[0].Uid Size---| (4 bytes)
      |---FailedTestMessageList[0].Uid Value---| (n bytes)

      |---FailedTestMessageList[0].DisplayName Id---| (2 bytes)
      |---FailedTestMessageList[0].DisplayName Size---| (4 bytes)
      |---FailedTestMessageList[0].DisplayName Value---| (n bytes)

      |---FailedTestMessageList[0].State Id---| (2 bytes)
      |---FailedTestMessageList[0].State Size---| (1 byte)
      |---FailedTestMessageList[0].State Value---| (n bytes)

      |---SuccessfulTestMessageList[0].Duration Id---| (2 bytes)
      |---SuccessfulTestMessageList[0].Duration Size---| (8 bytes)
      |---SuccessfulTestMessageList[0].Duration Value---| (n bytes)

      |---FailedTestMessageList[0].Reason Id---| (2 bytes)
      |---FailedTestMessageList[0].Reason Size---| (4 bytes)
      |---FailedTestMessageList[0].Reason Value---| (n bytes)

      |---FailedTestMessageList[0].ErrorMessage Id---| (2 bytes)
      |---FailedTestMessageList[0].ErrorMessage Size---| (4 bytes)
      |---FailedTestMessageList[0].ErrorMessage Value---| (n bytes)

      |---FailedTestMessageList[0].ErrorStackTrace Id---| (2 bytes)
      |---FailedTestMessageList[0].ErrorStackTrace Size---| (4 bytes)
      |---FailedTestMessageList[0].ErrorStackTrace Value---| (n bytes)

      |---SuccessfulTestMessageList[0].StandardOutput Id---| (2 bytes)
      |---SuccessfulTestMessageList[0].StandardOutput Size---| (4 bytes)
      |---SuccessfulTestMessageList[0].StandardOutput Value---| (n bytes)

      |---SuccessfulTestMessageList[0].StandardError Id---| (2 bytes)
      |---SuccessfulTestMessageList[0].StandardError Size---| (4 bytes)
      |---SuccessfulTestMessageList[0].StandardError Value---| (n bytes)

      |---FailedTestMessageList[0].SessionUid Id---| (2 bytes)
      |---FailedTestMessageList[0].SessionUid Size---| (4 bytes)
      |---FailedTestMessageList[0].SessionUid Value---| (n bytes)

      |---FailedTestMessageList[0].Expected Id---| (2 bytes)
      |---FailedTestMessageList[0].Expected Size---| (4 bytes)
      |---FailedTestMessageList[0].Expected Value---| (n bytes)

      |---FailedTestMessageList[0].Actual Id---| (2 bytes)
      |---FailedTestMessageList[0].Actual Size---| (4 bytes)
      |---FailedTestMessageList[0].Actual Value---| (n bytes)

      |---FailedTestMessageList[0].RetryAttemptNumber Id---| (2 bytes)
      |---FailedTestMessageList[0].RetryAttemptNumber Size---| (4 bytes)
      |---FailedTestMessageList[0].RetryAttemptNumber Value---| (n bytes)

      |---FailedTestMessageList[0].IsSuperseded Id---| (2 bytes)
      |---FailedTestMessageList[0].IsSuperseded Size---| (1 byte)
      |---FailedTestMessageList[0].IsSuperseded Value---| (n bytes)
  */

internal sealed partial class TestResultMessagesSerializer
{
    // Mutable holder for the fields shared by successful and failed test result messages, used while reading so
    // the common field-parsing logic can be shared across both message types.
    private struct CommonTestResultFields
    {
        public string? Uid { get; set; }

        public string? DisplayName { get; set; }

        public byte? State { get; set; }

        public long? Duration { get; set; }

        public string? Reason { get; set; }

        public string? StandardOutput { get; set; }

        public string? ErrorOutput { get; set; }

        public string? SessionUid { get; set; }

        public int? RetryAttemptNumber { get; set; }

        public bool? IsSuperseded { get; set; }
    }

    private struct FailedTestResultFields
    {
        public CommonTestResultFields Common;

        public ExceptionMessage[] ExceptionMessages { get; set; }

        public string? Expected { get; set; }

        public string? Actual { get; set; }
    }

    private struct TestResultMessagesFields
    {
        public string? ExecutionId;

        public string? InstanceId;

        public SuccessfulTestResultMessage[] SuccessfulTestResultMessages { get; set; }

        public FailedTestResultMessage[] FailedTestResultMessages { get; set; }
    }

    private struct ExceptionFields
    {
        public string? ErrorMessage { get; set; }

        public string? ErrorType { get; set; }

        public string? StackTrace { get; set; }
    }
}
