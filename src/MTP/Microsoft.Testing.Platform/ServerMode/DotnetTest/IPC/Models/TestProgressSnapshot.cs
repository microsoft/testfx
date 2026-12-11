// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.IPC.Models;

// A cumulative determinate progress snapshot for one test session of one test-host instance. Sent only when the SDK
// advertised HandshakeMessagePropertyNames.TestProgressSupported. Every field is nullable so a reader can tell a
// missing field from a default value; the host always sends all six. Counts are cumulative per
// ExecutionId/InstanceId/SessionUid: 0 <= CompletedUnits <= TotalUnits, CompletedUnits never decreases, and once
// IsPlanSealed is true the total never changes and the plan never unseals. A sealed 0/0 snapshot explicitly reports an
// empty selected plan.
internal sealed record TestProgressSnapshot(
    string? ExecutionId,
    string? InstanceId,
    string? SessionUid,
    long? CompletedUnits,
    long? TotalUnits,
    bool? IsPlanSealed) : IRequest;
