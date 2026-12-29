// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public sealed class TestFailedExceptionTests : TestContainer
{
    public void StackTraceReportsTheCapturedTestFailureFrames()
    {
        const string testStackTrace = "   at ExampleTests.FailingTest()";
        var failure = new TestFailedException(UnitTestOutcome.Failed, "Test failure", new StackTraceInformation(testStackTrace));

        failure.StackTrace.Should().Be(testStackTrace);
    }
}
