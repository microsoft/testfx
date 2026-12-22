// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests;

public class AssertFailedExceptionTests : TestContainer
{
    public void ExpectedText_DefaultsToNull()
    {
        var exception = new AssertFailedException("test message");

        exception.ExpectedText.Should().BeNull();
    }

    public void ActualText_DefaultsToNull()
    {
        var exception = new AssertFailedException("test message");

        exception.ActualText.Should().BeNull();
    }

    public void ExpectedAndActualText_CanBeSet()
    {
        var exception = new AssertFailedException("test message")
        {
            ExpectedText = "42",
            ActualText = "37",
        };

        exception.ExpectedText.Should().Be("42");
        exception.ActualText.Should().Be("37");
    }

    public void ThrowAssertFailed_WithStructuredMessage_PopulatesExpectedAndActualTextAndDataEntries()
    {
        EvidenceBlock evidence = EvidenceBlock.Create()
            .AddLine("expected:", "42")
            .AddLine("actual:", "37");

        StructuredAssertionMessage message = new("Expected values to be equal.");
        message.WithEvidence(evidence);
        message.WithExpectedAndActual("42", "37");

        AssertFailedException? caught = null;
        try
        {
            Assert.ThrowAssertFailed(message);
        }
        catch (AssertFailedException ex)
        {
            caught = ex;
        }

        caught.Should().NotBeNull();
        caught!.ExpectedText.Should().Be("42");
        caught.ActualText.Should().Be("37");
        caught.Data["assert.expected"].Should().Be("42");
        caught.Data["assert.actual"].Should().Be("37");
    }

    public void ThrowAssertFailed_WithStructuredMessage_NullExpectedAndActual_DoesNotPopulateDataEntries()
    {
        StructuredAssertionMessage message = new("Condition failed.");

        AssertFailedException? caught = null;
        try
        {
            Assert.ThrowAssertFailed(message);
        }
        catch (AssertFailedException ex)
        {
            caught = ex;
        }

        caught.Should().NotBeNull();
        caught!.ExpectedText.Should().BeNull();
        caught.ActualText.Should().BeNull();
        caught.Data.Contains("assert.expected").Should().BeFalse();
        caught.Data.Contains("assert.actual").Should().BeFalse();
    }

    public void ThrowAssertFailed_StringMessage_RemainsHardWithinScope()
    {
        bool continued = false;
        Action action = () =>
        {
            using (Assert.Scope())
            {
                Assert.ThrowAssertFailed("Assert.Custom", "hard failure");
                continued = true;
            }
        };
        AssertFailedException failure = action.Should().ThrowExactly<AssertFailedException>().Which;
        failure.Message.Should().Be("Assert.Custom failed. hard failure");
        failure.ExpectedText.Should().BeNull();
        failure.ActualText.Should().BeNull();
        failure.Data.Contains("assert.expected").Should().BeFalse();
        failure.Data.Contains("assert.actual").Should().BeFalse();
        continued.Should().BeFalse();
    }

    public void AssertionFailureHelpers_TrackFailureAndCaptureDiagnosticsBeforeThrowing()
    {
        StructuredAssertionMessage structured = new StructuredAssertionMessage("Structured summary.")
            .WithExpectedAndActual("42", "37");
        (Action Report, string Message, string? Expected, string? Actual)[] cases =
        [
            (() => Assert.ThrowAssertFailed("Assert.Custom", "hard failure"), "Assert.Custom failed. hard failure", null, null),
            (() => Assert.ReportAssertFailed("Assert.Custom", "soft failure"), "Assert.Custom failed. soft failure", null, null),
            (() => Assert.ThrowAssertFailed(structured), structured.Format(), "42", "37"),
        ];
        Action<string, string?, string?>? previousCallback = AssertionFailureSettings.CaptureDiagnosticsOnFailure;
        try
        {
            foreach ((Action report, string expectedMessage, string? expectedText, string? actualText) in cases)
            {
                List<(string Message, string? Expected, string? Actual)> captured = [];
                AssertionFailureSettings.CaptureDiagnosticsOnFailure = (message, expected, actual) => captured.Add((message, expected, actual));
                _ = TelemetryCollector.DrainAssertionFailureCounts();
                TelemetryCollector.SetCurrentAssertion("Assert.Custom", isEnabled: true);

                report.Should().ThrowExactly<AssertFailedException>().WithMessage(expectedMessage);

                captured.Should().Equal((expectedMessage, expectedText, actualText));
                TelemetryCollector.DrainAssertionFailureCounts().Should().BeEquivalentTo(new Dictionary<string, long> { ["Assert.Custom"] = 1 });
            }
        }
        finally
        {
            AssertionFailureSettings.CaptureDiagnosticsOnFailure = previousCallback;
        }
    }

    public void CheckParameterNotNull_NullParameter_CapturesDiagnosticsBeforeThrowing()
    {
        List<(string Message, string? Expected, string? Actual)> captured = [];
        Action<string, string?, string?>? previousCallback = AssertionFailureSettings.CaptureDiagnosticsOnFailure;
        try
        {
            AssertionFailureSettings.CaptureDiagnosticsOnFailure = (message, expected, actual) => captured.Add((message, expected, actual));

            Action action = () => Assert.CheckParameterNotNull(null, "Assert.Custom", "value");

            string message = action.Should().ThrowExactly<AssertFailedException>().Which.Message;
            message.Should().Be("Assert.Custom failed. The parameter 'value' is invalid. The value cannot be null.");
            captured.Should().Equal((message, null, null));
        }
        finally
        {
            AssertionFailureSettings.CaptureDiagnosticsOnFailure = previousCallback;
        }
    }

    public void ReportAssertFailed_StringMessage_WithinScope_CollectsFailureAndContinues()
    {
        bool continued = false;
        Action action = () =>
        {
            using (Assert.Scope())
            {
                Assert.ReportAssertFailed("Assert.Custom", "soft failure");
                continued = true;
            }
        };

        AssertFailedException failure = action.Should().ThrowExactly<AssertFailedException>().Which;
        continued.Should().BeTrue();
        failure.Message.Should().Be("Assert.Custom failed. soft failure");
    }

    public void AssertScope_AddErrorAfterDispose_ThrowsObjectDisposedException()
    {
        var scope = (AssertScope)Assert.Scope();
        scope.Dispose();

        Action action = () => scope.AddError(new AssertFailedException("late failure"));

        action.Should().ThrowExactly<ObjectDisposedException>().Which.ObjectName.Should().Be(nameof(AssertScope));
    }

    public void ShouldLaunchDebugger_HonorsLaunchMode()
    {
        Assert.ShouldLaunchDebugger(DebuggerLaunchMode.Disabled).Should().BeFalse();
        Assert.ShouldLaunchDebugger(DebuggerLaunchMode.Enabled).Should().BeTrue();
    }

    // CIEnvironmentDetector.Instance reads the live process environment, so both CI and non-CI inputs are exercised
    // explicitly instead of depending on the host the tests happen to run on.
    [ResourceLock(WellKnownResources.EnvironmentVariables)]
    public void ShouldLaunchDebugger_EnabledExcludingCI_LaunchesOnlyOutsideCI()
    {
        string[] ciVariables =
        [
            "TF_BUILD", "GITHUB_ACTIONS", "APPVEYOR", "CI", "TRAVIS", "CIRCLECI", "CODEBUILD_BUILD_ID", "AWS_REGION",
            "BUILD_ID", "BUILD_URL", "PROJECT_ID", "TEAMCITY_VERSION", "JB_SPACE_API_URL",
        ];
        Dictionary<string, string?> original = ciVariables.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        try
        {
            foreach (string name in ciVariables)
            {
                Environment.SetEnvironmentVariable(name, null);
            }

            CIEnvironmentDetector.Instance.IsCIEnvironment().Should().BeFalse();
            Assert.ShouldLaunchDebugger(DebuggerLaunchMode.EnabledExcludingCI).Should().BeTrue();

            Environment.SetEnvironmentVariable("CI", "true");
            CIEnvironmentDetector.Instance.IsCIEnvironment().Should().BeTrue();
            Assert.ShouldLaunchDebugger(DebuggerLaunchMode.EnabledExcludingCI).Should().BeFalse();
        }
        finally
        {
            foreach (KeyValuePair<string, string?> variable in original)
            {
                Environment.SetEnvironmentVariable(variable.Key, variable.Value);
            }
        }
    }

    public void BuildUserMessage_NullFormat_ReturnsEmptyString()
    {
        Assert.BuildUserMessage(null).Should().BeEmpty();
        Assert.BuildUserMessage("user message").Should().Be("user message");
    }

    public void ReplaceNulls_ReturnsStringRepresentationOrEmpty()
    {
        Assert.ReplaceNulls(null).Should().BeEmpty();
        Assert.ReplaceNulls(42).Should().Be("42");
    }

    public void FrameworkExceptions_ConstructorsPreserveMessageCauseAndCategory()
    {
        var cause = new InvalidOperationException("inner contract");
        (Exception Error, string Message, Exception? Cause, bool IsAssertion)[] cases =
        [
            (new AssertFailedException(), "Exception of type 'Microsoft.VisualStudio.TestTools.UnitTesting.AssertFailedException' was thrown.", null, true),
            (new AssertInconclusiveException(), "Exception of type 'Microsoft.VisualStudio.TestTools.UnitTesting.AssertInconclusiveException' was thrown.", null, true),
            (new AssertInconclusiveException("inconclusive contract", cause), "inconclusive contract", cause, true),
            (new MSTestException(), "Exception of type 'Microsoft.VisualStudio.TestTools.UnitTesting.MSTestException' was thrown.", null, false),
            (new MSTestException("framework contract"), "framework contract", null, false),
            (new MSTestException("framework contract", cause), "framework contract", cause, false),
        ];
        foreach ((Exception error, string message, Exception? inner, bool isAssertion) in cases)
        {
            Action action = () => throw error;
            Exception caught = action.Should().Throw<Exception>().Which;
            caught.Should().BeSameAs(error);
            caught.Message.Should().Be(message);
            caught.InnerException.Should().BeSameAs(inner);
            (caught is UnitTestAssertException).Should().Be(isAssertion);
        }
    }

#pragma warning disable SYSLIB0050, SYSLIB0051 // Explicitly test legacy constructor payloads, without invoking any formatter or serializer.
    public void FrameworkExceptions_LegacySerializationConstructors_PreserveExplicitPayload()
    {
        var cause = new InvalidOperationException("serialized inner contract");
        Func<System.Runtime.Serialization.SerializationInfo, Exception>[] constructors =
        [
            info => new DeserializedAssertFailedException(info),
            info => new DeserializedAssertInconclusiveException(info),
            info => new MSTestException(info, default),
        ];
        foreach (Func<System.Runtime.Serialization.SerializationInfo, Exception> construct in constructors)
        {
            var info = new System.Runtime.Serialization.SerializationInfo(typeof(Exception), new System.Runtime.Serialization.FormatterConverter());
            info.AddValue("ClassName", "Explicit.Legacy.Exception");
            info.AddValue("Message", "serialized contract");
            info.AddValue("Data", new System.Collections.Hashtable { ["contract"] = 37 }, typeof(System.Collections.IDictionary));
            info.AddValue("InnerException", cause, typeof(Exception));
            info.AddValue("HelpURL", "urn:testfx:legacy-contract");
            info.AddValue("StackTraceString", "task-owned stack");
            info.AddValue("RemoteStackTraceString", null, typeof(string));
            info.AddValue("RemoteStackIndex", 0);
            info.AddValue("ExceptionMethod", null, typeof(string));
            info.AddValue("HResult", -2146233088);
            info.AddValue("Source", "legacy source");
            info.AddValue("WatsonBuckets", null, typeof(byte[]));

            Exception exception = construct(info);
            exception.Message.Should().Be("serialized contract");
            exception.InnerException.Should().BeSameAs(cause);
            exception.Data["contract"].Should().Be(37);
            exception.HelpLink.Should().Be("urn:testfx:legacy-contract");
            exception.HResult.Should().Be(-2146233088);
            exception.Source.Should().Be("legacy source");
            exception.StackTrace.Should().Be("task-owned stack");
        }
    }

    [Serializable]
    private sealed class DeserializedAssertFailedException(System.Runtime.Serialization.SerializationInfo info)
        : AssertFailedException(info, default);

    [Serializable]
    private sealed class DeserializedAssertInconclusiveException(System.Runtime.Serialization.SerializationInfo info)
        : AssertInconclusiveException(info, default);
#pragma warning restore SYSLIB0050, SYSLIB0051
}
