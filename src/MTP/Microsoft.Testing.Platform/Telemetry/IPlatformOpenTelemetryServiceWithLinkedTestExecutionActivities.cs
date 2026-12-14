// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.Telemetry;

/// <summary>
/// Optional capability for starting a test execution activity that also links to another activity context.
/// Kept separate from <see cref="IPlatformOpenTelemetryServiceWithTestExecutionActivities"/> so that previously
/// compiled OpenTelemetry services still load against a newer platform; callers must check for this capability
/// and omit linked activities when it is absent.
/// </summary>
internal interface IPlatformOpenTelemetryServiceWithLinkedTestExecutionActivities : IPlatformOpenTelemetryServiceWithTestExecutionActivities
{
    IPlatformTestExecutionActivity? StartTestExecutionActivity(
        string name,
        IEnumerable<KeyValuePair<string, object?>>? tags,
        string? parentId,
        DateTimeOffset startTime,
        PlatformActivityContext linkContext);
}
