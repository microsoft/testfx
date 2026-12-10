// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.TestHost;

namespace Microsoft.Testing.Platform.Extensions.Messages;

/// <summary>
/// A message representing a test node update.
/// </summary>
/// <param name="sessionUid">The session UID.</param>
/// <param name="testNode">The test node.</param>
/// <param name="parentTestNodeUid">The test node parent UID.</param>
public sealed class TestNodeUpdateMessage(SessionUid sessionUid, TestNode testNode, TestNodeUid? parentTestNodeUid = null)
    : DataWithSessionUid("TestNode update", "This data is used to report a TestNode state change.", sessionUid)
{
    /// <summary>
    /// Gets the test node.
    /// </summary>
    public TestNode TestNode { get; } = testNode;

    /// <summary>
    /// Gets the parent test node UID.
    /// </summary>
    public TestNodeUid? ParentTestNodeUid { get; } = parentTestNodeUid;

    /// <inheritdoc/>
    public override string ToString()
    {
        StringBuilder builder = new StringBuilder("TestNodeUpdateMessage { DisplayName = ")
            .Append(DisplayName)
            .Append(", Description = ")
            .Append(Description)
            .Append(", Properties = [");

        bool hasAnyProperty = false;
        foreach (IProperty property in Properties)
        {
            if (!hasAnyProperty)
            {
                hasAnyProperty = true;
            }
            else
            {
                builder.Append(',');
            }

            builder.Append(' ').Append(property);
        }

        if (hasAnyProperty)
        {
            builder.Append(' ');
        }

        builder.Append("], ParentTestNodeUid = ")
            .Append(ParentTestNodeUid?.ToString() ?? "<null>")
            .Append(", TestNode = ")
            .Append(TestNode)
            .Append(" }");

        return builder.ToString();
    }
}

internal sealed class TestNodeExecutionCompletedProperty : IProperty
{
    private TestNodeExecutionCompletedProperty()
    {
    }

    internal static TestNodeExecutionCompletedProperty CachedInstance { get; } = new();
}

/// <summary>
/// Represents a cumulative snapshot of determinate test execution progress.
/// </summary>
/// <remarks>
/// This API is experimental. It may change, break, or be removed at any time without notice.
/// </remarks>
/// <param name="sessionUid">The test session UID.</param>
/// <param name="completedUnits">The number of completed execution units.</param>
/// <param name="totalUnits">The total number of execution units in the plan.</param>
/// <param name="isPlanSealed"><see langword="true"/> if the plan will not add more execution units.</param>
[Experimental("TPEXP", UrlFormat = "https://aka.ms/testingplatform/diagnostics#{0}")]
public sealed class TestProgressMessage(SessionUid sessionUid, long completedUnits, long totalUnits, bool isPlanSealed)
    : DataWithSessionUid("Test progress", "This data reports a cumulative test execution progress snapshot.", sessionUid)
{
    /// <summary>
    /// Gets the number of completed execution units.
    /// </summary>
    public long CompletedUnits { get; } = ValidateUnits(completedUnits, totalUnits);

    /// <summary>
    /// Gets the total number of execution units in the plan.
    /// </summary>
    public long TotalUnits { get; } = totalUnits;

    /// <summary>
    /// Gets a value indicating whether the plan will not add more execution units.
    /// </summary>
    public bool IsPlanSealed { get; } = isPlanSealed;

    private static long ValidateUnits(long completedUnits, long totalUnits)
    {
        ValidateNonNegative(completedUnits, nameof(completedUnits));
        ValidateNonNegative(totalUnits, nameof(totalUnits));

        return completedUnits <= totalUnits
            ? completedUnits
            : throw new ArgumentOutOfRangeException(nameof(completedUnits), "Completed units cannot exceed total units.");
    }

    private static void ValidateNonNegative(long value, string parameterName)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(parameterName);
        }
    }
}
