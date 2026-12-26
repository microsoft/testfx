// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestTools.UnitTesting.Internal;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests;

public sealed class TestDataSourceUtilitiesTests : TestContainer
{
    private static readonly MethodInfo DataMethod = typeof(TestDataSourceUtilitiesTests).GetMethod(nameof(DataTestMethod), BindingFlags.NonPublic | BindingFlags.Static)!;

    public void ComputeDefaultDisplayName_ConsecutiveRowsOnSameThread_DoNotShareArguments()
    {
        string? first = TestDataSourceUtilities.ComputeDefaultDisplayName(DataMethod, ["first", 1]);
        string? second = TestDataSourceUtilities.ComputeDefaultDisplayName(DataMethod, ["second", 2]);

        first.Should().Be(TestDataSourceUtilities.ComputeDisplayName(DataMethod, "\"first\",1"));
        second.Should().Be(TestDataSourceUtilities.ComputeDisplayName(DataMethod, "\"second\",2"));
    }

    public void ComputeDefaultDisplayName_ArgumentToStringComputesNestedDisplayName_KeepsOuterArguments()
    {
        // Warm the per-thread builder cache so the outer computation reuses it.
        _ = TestDataSourceUtilities.ComputeDefaultDisplayName(DataMethod, ["warm", 0]);

        string? name = TestDataSourceUtilities.ComputeDefaultDisplayName(DataMethod, ["outer", new NestedDisplayNameArgument()]);

        string nestedName = TestDataSourceUtilities.ComputeDisplayName(DataMethod, "\"inner\",2");
        name.Should().Be(TestDataSourceUtilities.ComputeDisplayName(DataMethod, $"\"outer\",{nestedName}"));
    }

    private static void DataTestMethod(string text, object value)
    {
    }

    private sealed class NestedDisplayNameArgument
    {
        public override string ToString()
            => TestDataSourceUtilities.ComputeDefaultDisplayName(DataMethod, ["inner", 2])!;
    }
}
