// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

#pragma warning disable CA1852 // Seal internal types - This class is inherited in tests.
internal partial class TestMethodInfo
{
    /// <summary>
    /// Runs TestInitialize methods of parent TestClass and the base classes.
    /// </summary>
    /// <param name="classInstance">Instance of TestClass.</param>
    /// <param name="result">Instance of TestResult.</param>
    /// <param name="timeoutTokenSource">The timeout token source.</param>
    /// <param name="invocationState">The activation and cleanup state for this invocation.</param>
    /// <returns>True if the TestInitialize method(s) did not throw an exception.</returns>
    [SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Justification = "Requirement is to handle all kinds of user exceptions and message appropriately.")]
    private async SynchronizationContextPreservingTask<bool> RunTestInitializeMethodAsync(
        object? classInstance,
        TestResult result,
        CancellationTokenSource? timeoutTokenSource,
        TestInvocationState invocationState)
    {
        DebugEx.Assert(classInstance is not null || Parent.IsFSharpModule, "classInstance is null for a non-module test");
        DebugEx.Assert(result is not null, "result != null");

        MethodInfo? testInitializeMethod = null;
        Exception? testInitializeException = null;

        try
        {
            // TestInitialize methods for base classes are called in reverse order of discovery
            // Grandparent -> Parent -> Child TestClass
            List<MethodInfo> baseTestInitializeList = Parent.BaseTestInitializeMethodsQueue;
            for (int i = baseTestInitializeList.Count - 1; i >= 0; i--)
            {
                testInitializeMethod = baseTestInitializeList[i];

                // Keep derived test initializations on the test's synchronization context
                // even when a base initialization completes on another thread (#12561).
                testInitializeException = testInitializeMethod is not null
                    ? await InvokeInitializeMethodAsync(testInitializeMethod, classInstance, timeoutTokenSource).ConfigureAwait(invocationState.IsRunningOnTestSynchronizationContext())
                    : null;
                if (testInitializeException is not null)
                {
                    break;
                }
            }

            if (testInitializeException is null)
            {
                testInitializeMethod = Parent.TestInitializeMethod;
                testInitializeException = testInitializeMethod is not null
                    ? await InvokeInitializeMethodAsync(testInitializeMethod, classInstance, timeoutTokenSource).ConfigureAwait(false)
                    : null;
            }
        }
        catch (Exception ex)
        {
            testInitializeException = ex;
        }

        // If testInitialization was successful, then don't do anything
        if (testInitializeException is null)
        {
            return true;
        }

#if !WINDOWS_UWP
        MSTestTelemetryDataCollector.Current?.TrackFixtureFailure(
            MSTestTelemetryDataCollector.TestInitializeFixture,
            testInitializeException is TestFailedException { Outcome: var testInitOutcome } ? testInitOutcome : UnitTestOutcome.Failed);
#endif

        // If the exception is already a `TestFailedException` we throw it as-is
        if (testInitializeException is TestFailedException tfe)
        {
            result.Outcome = tfe.Outcome;
            result.TestFailureException = testInitializeException;
            return false;
        }

        Exception realException = testInitializeException.GetRealException();

        // Prefix the exception message with the exception type name as prefix when exception is not assert exception.
        string exceptionMessage = realException is UnitTestAssertException
            ? realException.TryGetMessage()
            : realException.GetFormattedExceptionMessage();
        string errorMessage = string.Format(
            CultureInfo.CurrentCulture,
            Resource.UTA_InitMethodThrows,
            TestClassName,
            testInitializeMethod?.Name,
            exceptionMessage);
        StackTraceInformation? stackTrace = realException.GetStackTraceInformation();

        result.Outcome = realException is AssertInconclusiveException
            ? UnitTestOutcome.Inconclusive
            : UnitTestOutcome.Failed;
        result.TestFailureException = new TestFailedException(
            result.Outcome,
            errorMessage,
            stackTrace,
            realException);

        return false;
    }

    private async SynchronizationContextPreservingTask<TestFailedException?> InvokeInitializeMethodAsync(MethodInfo methodInfo, object? classInstance, CancellationTokenSource? timeoutTokenSource)
    {
        TimeoutInfo? timeout = null;
        if (Parent.TestInitializeMethodTimeoutMilliseconds.TryGetValue(methodInfo, out TimeoutInfo localTimeout))
        {
            timeout = localTimeout;
        }

        using IMSTestActivity? activity = MSTestInstrumentation.IsEnabled
            ? MSTestInstrumentation.StartFixtureActivity(
                MSTestInstrumentation.ActivityNames.TestInitialize,
                "test_initialize",
                methodInfo.DeclaringType?.FullName,
                methodInfo.DeclaringType?.Assembly.GetName().Name)
            : null;

        TestFailedException? result = await InvokeFixtureMethodAsync(
            methodInfo,
            classInstance,
            arguments: null,
            timeout,
            timeoutTokenSource,
            Resource.TestInitializeWasCancelled,
            Resource.TestInitializeTimedOut).ConfigureAwait(false);

        if (result is not null)
        {
            activity?.RecordException(result);
        }

        return result;
    }

    private async SynchronizationContextPreservingTask<TestFailedException?> InvokeGlobalInitializeMethodAsync(MethodInfo methodInfo, TimeoutInfo? timeoutInfo, CancellationTokenSource? timeoutTokenSource)
    {
        try
        {
            TestFailedException? result = await InvokeFixtureMethodAsync(
                methodInfo,
                classInstance: null,
                arguments: [TestContext],
                timeoutInfo,
                timeoutTokenSource,
                Resource.GlobalTestInitializeWasCancelled,
                Resource.GlobalTestInitializeTimedOut).ConfigureAwait(false);

            if (result is not null)
            {
#if !WINDOWS_UWP
                MSTestTelemetryDataCollector.Current?.TrackFixtureFailure(
                    MSTestTelemetryDataCollector.TestInitializeFixture,
                    result.Outcome);
#endif
            }

            return result;
        }
#if WINDOWS_UWP
        catch (Exception)
#else
        catch (Exception ex)
#endif
        {
#if !WINDOWS_UWP
            MSTestTelemetryDataCollector.Current?.TrackFixtureFailure(
                MSTestTelemetryDataCollector.TestInitializeFixture,
                ex is TestFailedException { Outcome: var outcome } ? outcome : UnitTestOutcome.Failed);
#endif
            throw;
        }
    }
}
