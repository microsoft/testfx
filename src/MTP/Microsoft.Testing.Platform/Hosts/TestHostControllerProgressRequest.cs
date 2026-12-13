// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.Testing.Platform.IPC;
using Microsoft.Testing.Platform.TestHost;

namespace Microsoft.Testing.Platform.Hosts;

[Embedded]
internal sealed class TestHostControllerProgressRequest(
    SessionUid sessionUid,
    long completedUnits,
    long totalUnits,
    bool isPlanSealed) : IRequest
{
    public SessionUid SessionUid { get; } = sessionUid;

    public long CompletedUnits { get; } = completedUnits;

    public long TotalUnits { get; } = totalUnits;

    public bool IsPlanSealed { get; } = isPlanSealed;
}
