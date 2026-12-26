// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Extensions;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

#pragma warning disable CA1852 // Seal internal types - This class is inherited in tests.
internal partial class TestMethodInfo
{
    /// <summary>
    /// Runs TestCleanup methods of parent TestClass and base classes.
    /// </summary>
    /// <param name="result">Instance of TestResult.</param>
    /// <param name="timeoutTokenSource">The timeout token source.</param>
    /// <param name="invocationState">The activation and cleanup state for this invocation.</param>
    /// <returns>Whether this caller claimed and completed cleanup.</returns>
    [SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes", Justification = "Requirement is to handle all kinds of user exceptions and message appropriately.")]
    private async SynchronizationContextPreservingTask<bool> RunTestCleanupMethodAsync(
        TestResult result,
        CancellationTokenSource? timeoutTokenSource,
        TestInvocationState invocationState)
    {
        _ = result ?? throw new ArgumentNullException(nameof(result));

        if (!invocationState.TryGetCleanupSnapshot(out TestInvocationCleanupSnapshot snapshot))
        {
            return false;
        }

        bool hasCleanupsToInvoke = HasCleanupsToInvoke(snapshot.ClassInstanceLease);
        bool shouldResetCancellationTokenSource = snapshot.IsTestContextSet
            && TestContext.Context.CancellationTokenSource.IsCancellationRequested;
        if ((!hasCleanupsToInvoke && !shouldResetCancellationTokenSource)
            || !invocationState.TryBeginCleanup())
        {
            return false;
        }

        CancellationToken? cleanupRunCancellationToken = PlatformServiceProvider.Instance.TestRunCancellationToken?.CancellationToken;
        if (cleanupRunCancellationToken is { IsCancellationRequested: true })
        {
            cleanupRunCancellationToken = null;
        }

        if (shouldResetCancellationTokenSource)
        {
            TestContext.Context.CancellationTokenSource = new CancellationTokenSource();
        }

        if (!hasCleanupsToInvoke)
        {
            return true;
        }

        if (!snapshot.IsTestContextSet)
        {
            try
            {
                if (snapshot.ClassInstanceLease is { RequiresCleanup: true } classInstanceLease)
                {
                    await classInstanceLease.DisposeAsync().ConfigureAwait(false);
                }
            }
            catch (Exception exception)
            {
                result.Outcome = result.Outcome.GetMoreImportantOutcome(UnitTestOutcome.Failed);
                result.TestFailureException = exception;
            }

            return true;
        }

        MethodInfo? testCleanupMethod = Parent.TestCleanupMethod;
        Exception? testCleanupException = null;
        Exception? globalTestCleanupException = null;
        MethodInfo? globalTestCleanupFailingMethod = null;
        MethodInfo? currentGlobalTestCleanupMethod = null;
        // Retain only deadlines still active when cleanup starts; an already-expired test gets fresh teardown.
        CancellationToken? cleanupTimeoutToken = timeoutTokenSource is { IsCancellationRequested: false }
            ? timeoutTokenSource.Token
            : null;
        // The per-test context already forwards run cancellation to its current source, but cleanup registers too so a
        // context not wired to the run token (or one whose source was just renewed) still observes run cancellation.
        using CancellationTokenRegistration? cleanupRunRegistration =
            cleanupRunCancellationToken?.Register(TestContext.Context.CancellationTokenSource.Cancel);
        using CancellationTokenRegistration? cleanupTimeoutRegistration =
            cleanupTimeoutToken?.Register(TestContext.Context.CancellationTokenSource.Cancel);
        try
        {
            try
            {
                // Test cleanups are called in the order of discovery
                // Current TestClass -> Parent -> Grandparent
                // Resuming on the test's synchronization context keeps the remaining cleanup steps on it
                // even when a cleanup method completes on another thread (#12561).
                testCleanupException = testCleanupMethod is not null
                    ? await InvokeCleanupMethodAsync(testCleanupMethod, snapshot.ClassInstance, timeoutTokenSource).ConfigureAwait(invocationState.IsRunningOnTestSynchronizationContext())
                    : null;
                if (testCleanupException is null)
                {
                    foreach (MethodInfo baseCleanupMethod in Parent.BaseTestCleanupMethodsQueue)
                    {
                        testCleanupMethod = baseCleanupMethod;
                        testCleanupException = await InvokeCleanupMethodAsync(baseCleanupMethod, snapshot.ClassInstance, timeoutTokenSource).ConfigureAwait(invocationState.IsRunningOnTestSynchronizationContext());
                        if (testCleanupException is not null)
                        {
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                testCleanupException = ex;
            }
            finally
            {
                if (snapshot.ClassInstanceLease is { RequiresCleanup: true } classInstanceLease)
                {
                    // Keep global test cleanups on the test's synchronization context even when disposal completes on another thread (#12561).
                    await classInstanceLease.DisposeAsync().ConfigureAwait(invocationState.IsRunningOnTestSynchronizationContext());
                }

                CancellationTokenSource? globalCleanupSource = null;
                if (Parent.Parent.GlobalTestCleanups.Count > 0
                    && TestContext.Context.CancellationTokenSource.IsCancellationRequested
                    && cleanupTimeoutToken?.IsCancellationRequested != true
                    && cleanupRunCancellationToken?.IsCancellationRequested != true)
                {
                    if (testCleanupException is null)
                    {
                        MethodInfo canceledMethod = testCleanupMethod ?? Parent.Parent.GlobalTestCleanups[0].Method;
                        string canceledMessage = testCleanupMethod is null
                            ? Resource.GlobalTestCleanupWasCancelled
                            : Resource.TestCleanupWasCancelled;
                        testCleanupMethod = canceledMethod;
                        testCleanupException = new TestFailedException(
                            UnitTestOutcome.Timeout,
                            string.Format(CultureInfo.InvariantCulture, canceledMessage, canceledMethod.DeclaringType!.FullName, canceledMethod.Name));
                    }

                    // A local fixture timeout must not cancel independent global teardown or restart an active test/run deadline.
                    // Keep the context-owned source usable after cleanup; only its deadline/run registrations are scoped.
                    TestContext.Context.CancellationTokenSource = globalCleanupSource = new CancellationTokenSource();
                }

                using CancellationTokenRegistration? globalTimeoutRegistration = globalCleanupSource is null
                    ? null
                    : cleanupTimeoutToken?.Register(globalCleanupSource.Cancel);
                using CancellationTokenRegistration? globalRunRegistration = globalCleanupSource is null
                    ? null
                    : cleanupRunCancellationToken?.Register(globalCleanupSource.Cancel);
                foreach ((MethodInfo method, TimeoutInfo? timeoutInfo) in Parent.Parent.GlobalTestCleanups)
                {
                    currentGlobalTestCleanupMethod = method;
                    try
                    {
                        // Keep the next global test cleanup on the test's synchronization context (#12561).
                        globalTestCleanupException = await InvokeGlobalCleanupMethodAsync(method, timeoutInfo, timeoutTokenSource).ConfigureAwait(invocationState.IsRunningOnTestSynchronizationContext());
                    }
                    catch (Exception ex)
                    {
                        globalTestCleanupException = ex;
                    }

                    if (globalTestCleanupException is not null)
                    {
                        // Stop on first global cleanup failure, mirroring the local test cleanup loop above.
                        globalTestCleanupFailingMethod = method;
                        break;
                    }

                    currentGlobalTestCleanupMethod = null;
                }
            }
        }
        catch (Exception ex)
        {
            testCleanupException = ex;

            // Stryker disable once all: defensive; failing global cleanups are caught inside the loop, so this outer catch only sees lease-disposal or enumeration errors raised while no global cleanup is current.
            if (globalTestCleanupFailingMethod is null && currentGlobalTestCleanupMethod is not null)
            {
                globalTestCleanupFailingMethod = currentGlobalTestCleanupMethod;
            }

            // Stryker disable once all: defensive; a failing global cleanup breaks out of the loop before anything else can throw, so no failing method is recorded here.
            if (globalTestCleanupFailingMethod is not null)
            {
                testCleanupMethod = globalTestCleanupFailingMethod;
            }
        }

        // If no earlier cleanup failure was recorded but a global test cleanup failed, surface it
        // so the wrapping logic below produces a TestFailedException with the per-method message.
        if (testCleanupException is null && globalTestCleanupException is not null)
        {
            testCleanupException = globalTestCleanupException;
            testCleanupMethod = globalTestCleanupFailingMethod;
        }

        // If testCleanup was successful, then don't do anything
        if (testCleanupException is null)
        {
            return true;
        }

        TestFailedException cleanupFailure = CreateCleanupFailureException(testCleanupException, testCleanupMethod);
#if !WINDOWS_UWP
        MSTestTelemetryDataCollector.Current?.TrackFixtureFailure(MSTestTelemetryDataCollector.TestCleanupFixture, cleanupFailure.Outcome);
#endif
        result.Outcome = result.Outcome.GetMoreImportantOutcome(cleanupFailure.Outcome);
        result.TestFailureException = cleanupFailure;
        if (globalTestCleanupException is not null && testCleanupException != globalTestCleanupException)
        {
            TestFailedException globalFailure = CreateCleanupFailureException(globalTestCleanupException, globalTestCleanupFailingMethod);
#if !WINDOWS_UWP
            MSTestTelemetryDataCollector.Current?.TrackFixtureFailure(MSTestTelemetryDataCollector.TestCleanupFixture, globalFailure.Outcome);
#endif
            // Preserve the local timeout classification, but do not hide an independent global cleanup failure.
            if (cleanupFailure.Outcome != UnitTestOutcome.Timeout)
            {
                result.Outcome = result.Outcome.GetMoreImportantOutcome(globalFailure.Outcome);
            }

            result.TestFailureException = globalFailure;
        }

        return true;

        TestFailedException CreateCleanupFailureException(Exception exception, MethodInfo? method)
        {
            Exception realException = exception.GetRealException();
            UnitTestOutcome outcome = realException is TestFailedException testFailedException
                ? testFailedException.Outcome
                : realException.GetFixtureFailureOutcome();
            string cleanupClassName = method is not null && method == globalTestCleanupFailingMethod
                ? method.DeclaringType!.FullName!
                : TestClassName;

            return method is not null
                ? new TestFailedException(
                    outcome,
                    string.Format(CultureInfo.CurrentCulture, Resource.UTA_CleanupMethodThrows, cleanupClassName, method.Name, realException.GetFormattedExceptionMessage()),
                    realException.TryGetStackTraceInformation(),
                    realException)
                : new TestFailedException(
                    outcome,
                    string.Format(CultureInfo.CurrentCulture, Resource.UTA_CleanupMethodThrowsGeneralError, TestClassName, realException.GetFormattedExceptionMessage()),
                    realException.TryGetStackTraceInformation(),
                    realException);
        }
    }

    private bool HasCleanupsToInvoke(ITestClassInstanceLease? classInstanceLease) =>
        Parent.TestCleanupMethod is not null ||
        Parent.BaseTestCleanupMethodsQueue is { Count: > 0 } ||
        classInstanceLease is { RequiresCleanup: true } ||
        Parent.Parent.GlobalTestCleanups is { Count: > 0 };

    private readonly record struct TestInvocationCleanupSnapshot(
        object? ClassInstance,
        ITestClassInstanceLease? ClassInstanceLease,
        bool IsTestContextSet);
}
