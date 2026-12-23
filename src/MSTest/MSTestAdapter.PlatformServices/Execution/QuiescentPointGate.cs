// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Extensions;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

/// <summary>
/// Coordinates <see cref="QuiescentPointAttribute"/> callbacks: after every N completed tests the gate stops
/// admitting new tests, waits for the tests already running to finish, runs the due callbacks while no test
/// of the assembly is executing, and then resumes scheduling.
/// </summary>
/// <remarks>
/// The callbacks are invoked by the last test to leave the gate, so a pause can never deadlock even when every
/// scheduler worker is blocked waiting to enter.
/// </remarks>
internal sealed class QuiescentPointGate
{
    private readonly (MethodInfo Method, int TestInterval)[] _points;
    private readonly Func<TestContext> _contextFactory;
#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif
    private readonly List<MethodInfo> _dueCallbacks = [];
    private TaskCompletionSource<object?>? _resumeSignal;
    private int _inFlight;
    private long _completed;
    private bool _isRunningCallbacks;
    private string? _unresponsiveTestName;

    internal QuiescentPointGate(IEnumerable<(MethodInfo Method, int TestInterval)> points, Func<TestContext> contextFactory)
    {
        _points = [.. points];
        _contextFactory = contextFactory;
    }

    internal static QuiescentPointGate? Create(TestAssemblyInfo assemblyInfo, IDictionary<string, object?> lifecycleContextProperties, IAdapterMessageLogger messageLogger)
        => assemblyInfo.QuiescentPoints.Count == 0
            ? null
            : new QuiescentPointGate(
                assemblyInfo.QuiescentPoints,
                () => PlatformServiceProvider.Instance.GetTestContext(testMethod: null, null, lifecycleContextProperties, messageLogger, UnitTestOutcome.InProgress).Context);

    internal long CompletedTests
    {
        get
        {
            lock (_lock)
            {
                return _completed;
            }
        }
    }

    internal async Task EnterAsync()
    {
        while (true)
        {
            Task waitTask;
            lock (_lock)
            {
                if (_resumeSignal is null)
                {
                    _inFlight++;
                    return;
                }

                waitTask = _resumeSignal.Task;
            }

            await waitTask.ConfigureAwait(false);
        }
    }

    internal async Task<string?> TryEnterTestAsync()
    {
        while (true)
        {
            Task waitTask;
            lock (_lock)
            {
                if (_unresponsiveTestName is not null)
                {
                    return _unresponsiveTestName;
                }

                if (_resumeSignal is null)
                {
                    _inFlight++;
                    return null;
                }

                waitTask = _resumeSignal.Task;
            }

            await waitTask.ConfigureAwait(false);
        }
    }

    internal void RequestStop(string unresponsiveTestName)
    {
        lock (_lock)
        {
            _unresponsiveTestName ??= unresponsiveTestName;
        }
    }

    internal Task ExitAsync(IAdapterMessageLogger messageLogger)
        => ExitAsync(messageLogger, testCompleted: true);

    internal async Task ExitAsync(IAdapterMessageLogger messageLogger, bool testCompleted)
    {
        MethodInfo[] callbacks;
        TaskCompletionSource<object?> resumeSignal;
        lock (_lock)
        {
            _inFlight--;
            if (testCompleted)
            {
                _completed++;
                foreach ((MethodInfo method, int interval) in _points)
                {
                    // A callback that becomes due again while the gate drains still runs once per quiescent point.
                    if (_completed % interval == 0 && !_dueCallbacks.Contains(method))
                    {
                        _dueCallbacks.Add(method);
                    }
                }
            }

            if (_dueCallbacks.Count > 0)
            {
                _resumeSignal ??= new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            if (_resumeSignal is null || _inFlight > 0 || _isRunningCallbacks)
            {
                return;
            }

            // Stryker disable once Boolean: The last paired exit starts the drain, and the resume signal blocks new entries until it finishes.
            _isRunningCallbacks = true;
            callbacks = [.. _dueCallbacks];
            _dueCallbacks.Clear();
            resumeSignal = _resumeSignal;
        }

        try
        {
            foreach (MethodInfo callback in callbacks)
            {
                await InvokeCallbackAsync(callback, messageLogger).ConfigureAwait(false);
            }
        }
        finally
        {
            lock (_lock)
            {
                _isRunningCallbacks = false;
                _resumeSignal = null;
            }

            resumeSignal.TrySetResult(null);
        }
    }

    private async Task InvokeCallbackAsync(MethodInfo callback, IAdapterMessageLogger messageLogger)
    {
        TestContext context;
        try
        {
            context = _contextFactory();
        }
        catch (Exception ex)
        {
            LogCallbackWarning(callback, ex, messageLogger);
            return;
        }

        var disposableContext = context as IDisposable;
        using (disposableContext)
        {
            // Reflection wraps synchronous callback failures, but source-generated invokers call directly.
            bool usesSourceGeneratedInvoker =
                PlatformServiceProvider.Instance.ReflectionOperations.GetTestMethodInvoker(callback) is not null;
            Task? task;
            try
            {
                task = callback.GetInvokeResultAsync(null, context);
            }
            catch (Exception ex) when (ex is TargetInvocationException || usesSourceGeneratedInvoker)
            {
                LogCallbackWarning(callback, ex, messageLogger);
                return;
            }

            if (task is not null)
            {
                try
                {
                    await task.ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    LogCallbackWarning(callback, ex, messageLogger);
                }
            }
        }
    }

    private static void LogCallbackWarning(MethodInfo callback, Exception exception, IAdapterMessageLogger messageLogger)
    {
        Exception realException = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
        messageLogger.SendMessage(
            MessageLevel.Warning,
            string.Format(CultureInfo.CurrentCulture, Resource.Execution_QuiescentPointFailed, $"{callback.DeclaringType?.FullName}.{callback.Name}", realException));
    }
}
