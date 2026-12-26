// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if NETFRAMEWORK
using System.Runtime.Remoting.Messaging;
#endif

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Extensions;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Execution;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

#pragma warning disable CA1852 // Seal internal types - This class is inherited in tests.
internal partial class TestMethodInfo
{
    private static IMSTestActivity? StartFixtureMethodActivity(string activityName, string fixtureKind, MethodInfo methodInfo)
    {
        // IDE0046 is suppressed on purpose: a conditional expression would also emit a forced-true mutant that is
        // equivalent, so the guard stays an 'if' whose negation (dropping activities while tracing) is measured.
#pragma warning disable IDE0046 // Convert to conditional expression
        // Stryker disable once Block: StartFixtureActivity also returns null without an activity factory; this early return only avoids evaluating its arguments.
        if (!MSTestInstrumentation.IsEnabled)
        {
            return null;
        }
#pragma warning restore IDE0046 // Convert to conditional expression

        return MSTestInstrumentation.StartFixtureActivity(
            activityName,
            fixtureKind,
            methodInfo.DeclaringType?.FullName,
            methodInfo.DeclaringType?.Assembly.GetName().Name);
    }

    private async SynchronizationContextPreservingTask<TestFailedException?> InvokeCleanupMethodAsync(MethodInfo methodInfo, object? classInstance, CancellationTokenSource? timeoutTokenSource)
    {
        TimeoutInfo? timeout = null;
        if (Parent.TestCleanupMethodTimeoutMilliseconds.TryGetValue(methodInfo, out TimeoutInfo localTimeout))
        {
            timeout = localTimeout;
        }

        using IMSTestActivity? activity = StartFixtureMethodActivity(MSTestInstrumentation.ActivityNames.TestCleanup, "test_cleanup", methodInfo);

        TestFailedException? result = await InvokeFixtureMethodAsync(
            methodInfo,
            classInstance,
            arguments: null,
            timeout,
            timeoutTokenSource,
            Resource.TestCleanupWasCancelled,
            Resource.TestCleanupTimedOut).ConfigureAwait(false);

        if (result is not null)
        {
            activity?.RecordException(result);
        }

        return result;
    }

    private async SynchronizationContextPreservingTask<TestFailedException?> InvokeGlobalCleanupMethodAsync(MethodInfo methodInfo, TimeoutInfo? timeoutInfo, CancellationTokenSource? timeoutTokenSource)
        => await InvokeFixtureMethodAsync(
            methodInfo,
            classInstance: null,
            arguments: [TestContext],
            timeoutInfo,
            timeoutTokenSource,
            Resource.GlobalTestCleanupWasCancelled,
            Resource.GlobalTestCleanupTimedOut).ConfigureAwait(false);

    private async SynchronizationContextPreservingTask<TestFailedException?> InvokeFixtureMethodAsync(
        MethodInfo methodInfo,
        object? classInstance,
        object?[]? arguments,
        TimeoutInfo? timeout,
        CancellationTokenSource? timeoutTokenSource,
        string cancelledMessage,
        string timedOutMessage)
    {
        TestFailedException? result = await FixtureMethodRunner.RunWithTimeoutAndCancellationAsync(
            async () =>
            {
#if NETFRAMEWORK
                CallContext.HostContext = _hostContext;
#endif

                Task? task = methodInfo.GetInvokeResultAsync(classInstance, arguments);
                if (task is not null)
                {
                    await task.ConfigureAwait(false);
                }

                CaptureExecutionContextAfterFixtureIfNeeded(timeout);

#if NETFRAMEWORK
                _hostContext = CallContext.HostContext;
#endif
            },
            TestContext.Context.CancellationTokenSource,
            timeout,
            methodInfo,
            _executionContext,
            cancelledMessage,
            timedOutMessage,
            timeoutTokenSource is null
                ? null
                : (timeoutTokenSource, TimeoutInfo.Timeout)).ConfigureAwait(false);

        return result;
    }

    private void CaptureExecutionContextAfterFixtureIfNeeded(TimeoutInfo? timeoutInfo)
    {
        // After we execute a global test initialize, test initialize, test cleanup, or global test cleanup, we
        // might need to capture the execution context.
        // Generally, we do so only if the method has a timeout and that timeout is non-cooperative.
        // For all other cases, we already use a custom task that preserves synchronization and execution contexts.
        // NOTE: it seems that in .NET Framework, the synchronization context is part of the execution context.
        // However, this doesn't appear to be the case in .NET (Core) where the synchronization context is strictly tied to current thread.
        // In addition, if execution context was captured before (due to use of non-cooperative timeout in a previously run fixture), we still capture here again.
        if (timeoutInfo?.CooperativeCancellation == false || _executionContext is not null)
        {
            _executionContext = ExecutionContext.Capture() ?? _executionContext;
        }
    }
}
