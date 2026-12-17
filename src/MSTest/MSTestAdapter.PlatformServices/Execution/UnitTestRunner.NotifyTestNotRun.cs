// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

internal sealed partial class UnitTestRunner
{
    // Task cannot cross app domains.
    // For now, TestExecutionManager will call this sync method which is hacky.
    internal TestResult[] NotifyTestNotRun(
        UnitTestElement unitTestElement,
        IDictionary<string, object?> testContextProperties,
        IDictionary<string, object?> lifecycleContextProperties,
        IAdapterMessageLogger messageLogger)
        => NotifyTestNotRunAsync(unitTestElement, testContextProperties, lifecycleContextProperties, messageLogger).GetAwaiter().GetResult();

    /// <summary>
    /// Tells the runner that a selected test is not going to execute, because the scheduler decided its
    /// outcome without running it - its prerequisite did not pass, or it is part of a dependency cycle.
    /// </summary>
    /// <remarks>
    /// The class-cleanup countdown is built from every <em>selected</em> test, so a test that never reaches
    /// <see cref="RunSingleTestAsync(UnitTestElement, IDictionary{string, object?}, IDictionary{string, object?}, IAdapterMessageLogger)"/>
    /// still owes its decrement. This performs exactly the bookkeeping a filtered-out test does, which is
    /// the same situation: selected, counted, never run.
    /// </remarks>
    /// <param name="unitTestElement">The test that will not run.</param>
    /// <param name="testContextProperties">Properties scoped to this test.</param>
    /// <param name="lifecycleContextProperties">Properties scoped to assembly and class lifecycle methods.</param>
    /// <param name="messageLogger">The message logger.</param>
    /// <returns>
    /// Any results produced by cleanup that this call triggered - empty unless a <c>[ClassCleanup]</c> or
    /// <c>[AssemblyCleanup]</c> ran and failed. The test's own "skipped" or "failed" result is reported by
    /// the caller, which is what decided the outcome.
    /// </returns>
    internal async Task<TestResult[]> NotifyTestNotRunAsync(
        UnitTestElement unitTestElement,
        IDictionary<string, object?> testContextProperties,
        IDictionary<string, object?> lifecycleContextProperties,
        IAdapterMessageLogger messageLogger)
    {
        if (unitTestElement is null)
        {
            throw new ArgumentNullException(nameof(unitTestElement));
        }

        QuiescentPointGate? quiescentGate = Volatile.Read(ref _quiescentPointGate);
        bool quiescentGateEntered = false;
        ITestContext? testContextForTestExecution = null;
        try
        {
            if (quiescentGate is not null)
            {
                await quiescentGate.EnterAsync().ConfigureAwait(false);
                quiescentGateEntered = true;
            }

            testContextForTestExecution = PlatformServiceProvider.Instance.GetTestContext(unitTestElement.TestMethod, null, testContextProperties, messageLogger, UnitTestOutcome.InProgress);
            return await FinishTestThatDidNotRunAsync(
                unitTestElement.TestMethod,
                lifecycleContextProperties,
                messageLogger,
                [],
                testContextForTestExecution).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                (testContextForTestExecution as IDisposable)?.Dispose();
            }
            finally
            {
                if (quiescentGateEntered)
                {
                    await quiescentGate!.ExitAsync(messageLogger, testCompleted: false).ConfigureAwait(false);
                }
            }
        }
    }
}
