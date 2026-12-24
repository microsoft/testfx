// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public sealed class TestMethodRunnerAggregateOutcomeMutationTests : TestContainer
{
    private static readonly MethodInfo GetAggregateOutcomeNameMethod = typeof(TestMethodRunner)
        .GetMethod("GetAggregateOutcomeName", BindingFlags.NonPublic | BindingFlags.Static)!;

    public void AggregateOutcomeIsSkippedWhenEveryResultIsIgnored()
    {
        string actual = (string)GetAggregateOutcomeNameMethod.Invoke(
            null,
            [new TestResult[] { new() { Outcome = UnitTestOutcome.Ignored }, new() { Outcome = UnitTestOutcome.Ignored } }])!;

        actual.Should().Be("skipped");
    }

    public void AggregateOutcomeIsPassedWhenAResultIsPassed()
    {
        string actual = (string)GetAggregateOutcomeNameMethod.Invoke(
            null,
            [new TestResult[] { new() { Outcome = UnitTestOutcome.Passed }, new() { Outcome = UnitTestOutcome.Ignored } }])!;

        actual.Should().Be("pass");
    }
}
