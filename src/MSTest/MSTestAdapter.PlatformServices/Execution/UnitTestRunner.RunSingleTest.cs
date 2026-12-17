// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

internal sealed partial class UnitTestRunner
{
    private QuiescentPointGate? _quiescentPointGate;

    private QuiescentPointGate? GetQuiescentPointGate(TestAssemblyInfo assemblyInfo, IDictionary<string, object?> lifecycleContextProperties, IAdapterMessageLogger messageLogger)
    {
        if (assemblyInfo.QuiescentPoints.Count == 0)
        {
            return null;
        }

        if (Volatile.Read(ref _quiescentPointGate) is null)
        {
            Interlocked.CompareExchange(ref _quiescentPointGate, QuiescentPointGate.Create(assemblyInfo, lifecycleContextProperties, messageLogger), null);
        }

        return Volatile.Read(ref _quiescentPointGate);
    }

    // Task cannot cross app domains.
    // For now, TestExecutionManager will call this sync method which is hacky.
    internal TestResult[] RunSingleTest(UnitTestElement unitTestElement, IDictionary<string, object?> testContextProperties, IAdapterMessageLogger messageLogger)
        => RunSingleTestAsync(unitTestElement, testContextProperties, messageLogger).GetAwaiter().GetResult();

    // Task cannot cross app domains.
    // For now, TestExecutionManager will call this sync method which is hacky.
    internal TestResult[] RunSingleTest(
        UnitTestElement unitTestElement,
        IDictionary<string, object?> testContextProperties,
        IDictionary<string, object?> lifecycleContextProperties,
        IAdapterMessageLogger messageLogger)
        => RunSingleTestAsync(unitTestElement, testContextProperties, lifecycleContextProperties, messageLogger).GetAwaiter().GetResult();

    /// <summary>
    /// Runs a single test.
    /// </summary>
    /// <param name="unitTestElement"> The test Method. </param>
    /// <param name="testContextProperties"> The test context properties. </param>
    /// <param name="messageLogger"> The message logger. </param>
    /// <returns> The <see cref="TestResult"/>. </returns>
    internal async Task<TestResult[]> RunSingleTestAsync(UnitTestElement unitTestElement, IDictionary<string, object?> testContextProperties, IAdapterMessageLogger messageLogger)
        => await RunSingleTestAsync(unitTestElement, testContextProperties, testContextProperties, messageLogger).ConfigureAwait(false);

    /// <summary>
    /// Runs a single test.
    /// </summary>
    /// <param name="unitTestElement">The test method.</param>
    /// <param name="testContextProperties">Properties scoped to this test.</param>
    /// <param name="lifecycleContextProperties">Properties scoped to assembly and class lifecycle methods.</param>
    /// <param name="messageLogger">The message logger.</param>
    /// <returns>The <see cref="TestResult"/>.</returns>
    internal async Task<TestResult[]> RunSingleTestAsync(
        UnitTestElement unitTestElement,
        IDictionary<string, object?> testContextProperties,
        IDictionary<string, object?> lifecycleContextProperties,
        IAdapterMessageLogger messageLogger)
    {
        if (unitTestElement is null)
        {
            throw new ArgumentNullException(nameof(unitTestElement));
        }

        if (testContextProperties is null)
        {
            throw new ArgumentNullException(nameof(testContextProperties));
        }

        if (lifecycleContextProperties is null)
        {
            throw new ArgumentNullException(nameof(lifecycleContextProperties));
        }

        TestMethod testMethod = unitTestElement.TestMethod;
        ITestContext? testContextForTestExecution = null;
        ITestContext? testContextForAssemblyInit = null;
        ITestContext? testContextForClassInit = null;
        ITestContext? testContextForClassCleanup = null;
        ITestContext? testContextForAssemblyCleanup = null;
        QuiescentPointGate? quiescentGate = Volatile.Read(ref _quiescentPointGate);
        bool quiescentGateEntered = false;
        bool testExecutionCompleted = false;

        async Task<TestResult[]?> EnterQuiescentGateOrSkipAsync(QuiescentPointGate gate)
        {
            string? unresponsiveTestName = await gate.TryEnterTestAsync().ConfigureAwait(false);
            if (unresponsiveTestName is null)
            {
                quiescentGateEntered = true;
                return null;
            }

            // A stopped test still participates in fixture bookkeeping, which must stay behind the gate.
            await gate.EnterAsync().ConfigureAwait(false);
            quiescentGateEntered = true;
            testContextForTestExecution ??= PlatformServiceProvider.Instance.GetTestContext(
                testMethod,
                null,
                testContextProperties,
                messageLogger,
                UnitTestOutcome.InProgress);
            TestResult[] skippedResults = await FinishTestThatDidNotRunAsync(
                testMethod,
                lifecycleContextProperties,
                messageLogger,
                [
                    new TestResult
                    {
                        Outcome = UnitTestOutcome.Ignored,
                        IgnoreReason = string.Format(
                            CultureInfo.CurrentCulture,
                            Resource.Execution_Test_NotRunAfterUnresponsive,
                            unresponsiveTestName),
                    },
                ],
                testContextForTestExecution).ConfigureAwait(false);
            quiescentGateEntered = false;
            await gate.ExitAsync(messageLogger, testCompleted: false).ConfigureAwait(false);
            return skippedResults;
        }

        try
        {
            if (quiescentGate is not null)
            {
                TestResult[]? stoppedResults = await EnterQuiescentGateOrSkipAsync(quiescentGate).ConfigureAwait(false);
                if (stoppedResults is not null)
                {
                    return stoppedResults;
                }
            }

            testContextForTestExecution = PlatformServiceProvider.Instance.GetTestContext(testMethod, null, testContextProperties, messageLogger, UnitTestOutcome.InProgress);

            // Apply user-supplied [TestFilterProvider] filter BEFORE loading the test type, BEFORE
            // running [AssemblyInitialize] and BEFORE [ClassInitialize]. This is the whole point of
            // the feature: a Drop or Skip here pays none of those costs. See
            // https://github.com/microsoft/testfx/issues/8894 for the design.
            TestResult[]? filterResult = ApplyTestFilter(unitTestElement);
            if (filterResult is not null)
            {
                TestResult[] filteredResults = await FinishTestThatDidNotRunAsync(
                    testMethod,
                    lifecycleContextProperties,
                    messageLogger,
                    filterResult,
                    testContextForTestExecution).ConfigureAwait(false);
                if (quiescentGateEntered)
                {
                    quiescentGateEntered = false;
                    await quiescentGate!.ExitAsync(messageLogger, testCompleted: false).ConfigureAwait(false);
                }

                return filteredResults;
            }

            // Get the testMethod
            TestMethodInfo? testMethodInfo = _typeCache.GetTestMethodInfo(testMethod);
            if (testMethodInfo is not null)
            {
                quiescentGate ??= GetQuiescentPointGate(testMethodInfo.Parent.Parent, lifecycleContextProperties, messageLogger);
                if (quiescentGate is not null && !quiescentGateEntered)
                {
                    TestResult[]? stoppedResults = await EnterQuiescentGateOrSkipAsync(quiescentGate).ConfigureAwait(false);
                    if (stoppedResults is not null)
                    {
                        return stoppedResults;
                    }
                }
            }

            TestResult[] result;
            if (!IsTestMethodRunnable(testMethod, testMethodInfo, out TestResult[]? notRunnableResult))
            {
                result = notRunnableResult;
            }
            else
            {
                DebugEx.Assert(testMethodInfo is not null, "testMethodInfo should not be null.");

                TestAssemblyInfo assemblyInfo = testMethodInfo.Parent.Parent;
                TestResult assemblyInitializeResult;
                if (assemblyInfo.IsAssemblyInitializeExecuted && assemblyInfo.AssemblyInitializationException is null)
                {
                    // Fast path: assembly init already ran and succeeded.
                    // Skip the TestContextImplementation allocation (dictionary copy + cancellation registration).
                    assemblyInitializeResult = AssemblyInitPassedResult;
                }
                else
                {
                    testContextForAssemblyInit = PlatformServiceProvider.Instance.GetTestContext(testMethod: null, null, lifecycleContextProperties, messageLogger, testContextForTestExecution.Context.CurrentTestOutcome);
                    assemblyInitializeResult = await RunAssemblyInitializeIfNeededAsync(testMethodInfo, testContextForAssemblyInit).ConfigureAwait(false);
                }

                // Remember that assembly initialize ran for this assembly so the end-of-assembly cleanup
                // guard still fires even when the last test of the assembly is filtered out (and therefore
                // has no testMethodInfo of its own). See FinishTestThatDidNotRunAsync.
                _assemblyInitializeWasExecuted |= assemblyInfo.IsAssemblyInitializeExecuted;

                if (assemblyInitializeResult.Outcome != UnitTestOutcome.Passed)
                {
                    result = [assemblyInitializeResult];
                }
                else
                {
                    if (testMethodInfo.Parent.HasExecutableCleanupMethod)
                    {
                        _lastRunnableTestByClass[testMethod.FullClassName] = unitTestElement;
                    }

                    _lastRunnableTestInWholeAssembly = unitTestElement;

                    // Fast path: class init already ran; skip the TestContextImplementation allocation
                    // (dictionary copy + cancellation registration). The cached result is a lightweight clone.
                    TestResult? cachedClassInit = testMethodInfo.Parent.TryGetClonedCachedClassInitializeResult();
                    TestResult classInitializeResult;
                    if (cachedClassInit is not null)
                    {
                        classInitializeResult = cachedClassInit;
                    }
                    else
                    {
                        testContextForClassInit = PlatformServiceProvider.Instance.GetTestContext(testMethod: null, testMethod.FullClassName, lifecycleContextProperties, messageLogger, UnitTestOutcome.InProgress);

                        // Flow properties set during AssemblyInitialize into the class-init context so the
                        // ClassInitialize method observes them.
                        ((TestContextImplementation)testContextForClassInit.Context).MergeProperties(assemblyInfo.PostAssemblyInitProperties);

                        classInitializeResult = await testMethodInfo.Parent.GetResultOrRunClassInitializeAsync(testContextForClassInit, assemblyInitializeResult.LogOutput, assemblyInitializeResult.LogError, assemblyInitializeResult.DebugTrace, assemblyInitializeResult.TestContextMessages).ConfigureAwait(false);
                    }

                    DebugEx.Assert(testMethodInfo.Parent.IsClassInitializeExecuted, "IsClassInitializeExecuted should be true after attempting to run it.");
                    if (classInitializeResult.Outcome != UnitTestOutcome.Passed)
                    {
                        result = [classInitializeResult];
                    }
                    else
                    {
                        // Run the test method
                        // When testContextForClassInit is null (class init fast path), its outcome
                        // would have been InProgress (unchanged), making SetOutcome a no-op; skip it.
                        if (testContextForClassInit is not null)
                        {
                            testContextForTestExecution.SetOutcome(testContextForClassInit.Context.CurrentTestOutcome);
                        }

                        // Flow properties set during AssemblyInitialize and ClassInitialize into the
                        // per-test execution context so the test class constructor, [TestInitialize],
                        // the test method itself and [TestCleanup] observe them.
                        // Note: when a test method has multiple data rows, the merge is applied once
                        // before all rows; data rows share the same execution context (and bag).
                        var testExecImpl = (TestContextImplementation)testContextForTestExecution.Context;
                        testExecImpl.MergeProperties(assemblyInfo.PostAssemblyInitProperties);
                        testExecImpl.MergeProperties(testMethodInfo.Parent.PostClassInitProperties);

                        RetryBaseAttribute? retryAttribute = testMethodInfo.RetryAttribute;
                        var testMethodRunner = new TestMethodRunner(
                            testMethodInfo,
                            testMethod,
                            testContextForTestExecution,
                            unitTestElement.ExecutionActivityLease);
                        testExecutionCompleted = true;
#if !WINDOWS_UWP
                        MSTestTelemetryDataCollector.Current?.TrackTestExecution();
#endif
                        result = await testMethodRunner.ExecuteAsync(classInitializeResult.LogOutput, classInitializeResult.LogError, classInitializeResult.DebugTrace, classInitializeResult.TestContextMessages).ConfigureAwait(false);
                        if (MSTestSettings.CurrentSettings.RecycleOnUnresponsiveTest && result.Any(static r => r.IsUnresponsive))
                        {
                            quiescentGate?.RequestStop(testMethod.Name);
                        }

                        if (retryAttribute is not null
                            && !(MSTestSettings.CurrentSettings.RecycleOnUnresponsiveTest && result.Any(static r => r.IsUnresponsive))
                            && !RetryBaseAttribute.IsAcceptableResultForRetry(result))
                        {
                            List<TestResult[]> retryAttempts = [];
                            bool retryStoppedAfterUnresponsive = false;
                            RetryResult retryResult;
                            try
                            {
                                retryResult = await retryAttribute.ExecuteAsync(
                                    new RetryContext(
                                        async () =>
                                        {
                                            if (retryStoppedAfterUnresponsive)
                                            {
                                                throw new RetryStoppedAfterUnresponsiveTestException();
                                            }

                                            TestResult[] retryAttempt = await testMethodRunner.ExecuteAsync(
                                                classInitializeResult.LogOutput,
                                                classInitializeResult.LogError,
                                                classInitializeResult.DebugTrace,
                                                classInitializeResult.TestContextMessages).ConfigureAwait(false);
                                            retryAttempts.Add(retryAttempt);
                                            if (MSTestSettings.CurrentSettings.RecycleOnUnresponsiveTest && retryAttempt.Any(static r => r.IsUnresponsive))
                                            {
                                                retryStoppedAfterUnresponsive = true;
                                                quiescentGate?.RequestStop(testMethod.Name);
                                            }

                                            return retryAttempt;
                                        },
                                        result)).ConfigureAwait(false);
                            }
                            catch (RetryStoppedAfterUnresponsiveTestException)
                            {
                                retryResult = new RetryResult();
                            }

                            if (retryStoppedAfterUnresponsive)
                            {
                                retryResult = new RetryResult();
                                foreach (TestResult[] retryAttempt in retryAttempts)
                                {
                                    retryResult.AddResult(retryAttempt);
                                }
                            }

                            result = CombineRetryAttempts(result, retryResult);
                        }

                        // Only the combined results identify which attempts cannot be superseded.
                        testMethodRunner.ReportExpectedDurationWarnings(result);
                    }
                }
            }

            _classCleanupManager.MarkTestComplete(testMethod, out bool isLastTestInClass);
            if (isLastTestInClass)
            {
                // Defer TestContextImplementation allocation to only the last test in each class,
                // saving one dict-copy + CancellationTokenRegistration per non-last test.
                testContextForClassCleanup = PlatformServiceProvider.Instance.GetTestContext(testMethod: null, testMethod.FullClassName, lifecycleContextProperties, messageLogger, testContextForTestExecution.Context.CurrentTestOutcome);

                if (testMethodInfo is not null)
                {
                    // Flow properties set during AssemblyInitialize and ClassInitialize so the
                    // ClassCleanup method observes them. Done here rather than on every test to
                    // avoid wasted dictionary copies for non-last tests.
                    var classCleanupImpl = (TestContextImplementation)testContextForClassCleanup.Context;
                    classCleanupImpl.MergeProperties(testMethodInfo.Parent.Parent.PostAssemblyInitProperties);
                    classCleanupImpl.MergeProperties(testMethodInfo.Parent.PostClassInitProperties);

                    TestResult? cleanupResult = await testMethodInfo.Parent.RunClassCleanupAsync(testContextForClassCleanup, result).ConfigureAwait(false);
                    if (cleanupResult is not null)
                    {
                        // Current test is ignored, and we have a class cleanup failure. We need to attach to the right test.
                        if (notRunnableResult is not null &&
                            _lastRunnableTestByClass.TryGetValue(testMethod.FullClassName, out UnitTestElement? lastRunnableUnitTest))
                        {
                            cleanupResult.AssociatedUnitTestElement = lastRunnableUnitTest;
                        }

                        result = [.. result, AlignAttemptNumber(cleanupResult, result)];
                    }
                }

                // Mark the class as complete when all class cleanups are complete. When all classes are complete we progress to running assembly cleanup.
                // Class is not complete until after all class cleanups are done, to prevent running assembly cleanup too early.
                // Do not mark the class as complete when the last test method in the class completed. That is too early, we need to run class cleanups before marking class as complete.
                _classCleanupManager.MarkClassComplete(testMethod.FullClassName);
            }

            if (testMethodInfo?.Parent.Parent.IsAssemblyInitializeExecuted == true &&
                _classCleanupManager.ShouldRunEndOfAssemblyCleanup &&
                testContextForClassCleanup is not null)
            {
                // testContextForClassCleanup is guaranteed non-null here: ShouldRunEndOfAssemblyCleanup
                // becomes true only after MarkClassComplete, which is called exclusively inside the
                // isLastTestInClass block above — where testContextForClassCleanup is allocated.
                testContextForAssemblyCleanup = PlatformServiceProvider.Instance.GetTestContext(testMethod: null, null, lifecycleContextProperties, messageLogger, testContextForClassCleanup.Context.CurrentTestOutcome);

                TestResult? assemblyCleanupResult = await RunAssemblyCleanupAsync(testContextForAssemblyCleanup, _typeCache, result).ConfigureAwait(false);
                if (assemblyCleanupResult is not null)
                {
                    if (notRunnableResult is not null)
                    {
                        // Current test is ignored, and we have an assembly cleanup failure. We need to attach to the right test.
                        assemblyCleanupResult.AssociatedUnitTestElement = _lastRunnableTestInWholeAssembly;
                    }

                    result = [.. result, AlignAttemptNumber(assemblyCleanupResult, result)];
                }
            }

            if (quiescentGateEntered)
            {
                quiescentGateEntered = false;
                await quiescentGate!.ExitAsync(messageLogger, testExecutionCompleted).ConfigureAwait(false);
            }

            return result;
        }
        catch (Exception ex)
        {
            if (quiescentGateEntered)
            {
                quiescentGateEntered = false;
                await quiescentGate!.ExitAsync(messageLogger, testExecutionCompleted).ConfigureAwait(false);
            }

            // Catch any exception thrown while inspecting the test method and return failure.
            return
            [
                new TestResult
                {
                    Outcome = UnitTestOutcome.Error,
                    IgnoreReason = ex.Message,
                },
            ];
        }
        finally
        {
            (testContextForTestExecution as IDisposable)?.Dispose();
            (testContextForAssemblyInit as IDisposable)?.Dispose();
            (testContextForClassInit as IDisposable)?.Dispose();
            (testContextForClassCleanup as IDisposable)?.Dispose();
            (testContextForAssemblyCleanup as IDisposable)?.Dispose();
        }
    }

    /// <summary>
    /// Whether the given testMethod is runnable.
    /// </summary>
    /// <param name="testMethod">The testMethod.</param>
    /// <param name="testMethodInfo">The testMethodInfo.</param>
    /// <param name="notRunnableResult">The results to return if the test method is not runnable.</param>
    /// <returns>whether the given testMethod is runnable.</returns>
    private static bool IsTestMethodRunnable(
        TestMethod testMethod,
        TestMethodInfo? testMethodInfo,
        [NotNullWhen(false)] out TestResult[]? notRunnableResult)
    {
        // If the specified TestMethod could not be found, return a NotFound result.
        if (testMethodInfo is null)
        {
            notRunnableResult =
            [
                new TestResult
                {
                    Outcome = UnitTestOutcome.NotFound,
                    IgnoreReason = string.Format(CultureInfo.CurrentCulture, Resource.TestNotFound, testMethod.Name),
                },
            ];
            return false;
        }

        if (testMethodInfo.Parent.Parent.Assembly.IsIgnored(out string? ignoreMessageOnAssembly))
        {
            notRunnableResult = [TestResult.CreateIgnoredResult(ignoreMessageOnAssembly)];
            return false;
        }

        bool shouldIgnoreClass = testMethodInfo.Parent.ClassType.IsIgnored(out string? ignoreMessageOnClass);
        bool shouldIgnoreMethod = testMethodInfo.MethodInfo.IsIgnored(out string? ignoreMessageOnMethod);

        if (shouldIgnoreClass || shouldIgnoreMethod)
        {
            string? ignoreMessage = shouldIgnoreMethod && StringEx.IsNullOrEmpty(ignoreMessageOnClass) ? ignoreMessageOnMethod : ignoreMessageOnClass;
            notRunnableResult =
                [TestResult.CreateIgnoredResult(ignoreMessage)];
            return false;
        }

        notRunnableResult = null;
        return true;
    }

    internal void ForceCleanup(IDictionary<string, object?> sourceLevelParameters, IAdapterMessageLogger logger) => ClassCleanupManager.ForceCleanup(_typeCache, sourceLevelParameters, logger);
}
