// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

internal sealed partial class UnitTestRunner
{
    private sealed class RetryStoppedAfterUnresponsiveTestException : Exception
    {
    }

    /// <summary>
    /// Flattens an in-process retry sequence into the single result array the rest of the pipeline works with:
    /// <c>[...attempt 1, ...attempt 2, ..., ...attempt N]</c>, where every attempt but the last is marked as
    /// superseded.
    /// </summary>
    /// <remarks>
    /// Historically only the last attempt survived, which made an in-process retry invisible to every consumer -
    /// the terminal, the reports, and notably CTRF's <c>flaky</c> flag (see
    /// https://github.com/microsoft/testfx/issues/10292). The earlier attempts are kept here and tagged so each
    /// recorder can decide what to do with them: the Microsoft.Testing.Platform recorder reports them all (tagged
    /// with <c>RetryAttemptProperty</c>), while VSTest - which has no notion of attempts - drops the superseded
    /// ones and keeps its historical single-result-per-test behavior.
    /// <para>
    /// The final attempt stays last so callers that look at <c>results[^1]</c> (class and assembly cleanup) and
    /// consumers that collapse per test node uid keep observing the test's real outcome.
    /// </para>
    /// </remarks>
    internal static TestResult[] CombineRetryAttempts(TestResult[] firstAttempt, RetryResult retryResult)
    {
        IReadOnlyList<TestResult[]> retryAttempts = retryResult.AllResults;
        if (retryAttempts.Count == 0)
        {
            // A RetryBaseAttribute implementation is expected to add at least one attempt.
            throw ApplicationStateGuard.Unreachable();
        }

        // An attempt that produced no result at all is an execution error, which the pipeline signals by an empty
        // array (SendTestResultsAsync turns it into RecordEmptyResultAsync). Returning the earlier attempts here
        // would hide that: the array would be non-empty, so the empty-result path would be skipped, every entry
        // would then be filtered out as superseded, and AllPassed would vacuously return true - reporting a missing
        // result as a passing test and unblocking its dependents. Preserve the empty-result contract instead.
        if (retryAttempts[retryAttempts.Count - 1].Length == 0)
        {
            return [];
        }

        int totalCount = firstAttempt.Length;
        foreach (TestResult[] attempt in retryAttempts)
        {
            totalCount += attempt.Length;
        }

        var combined = new List<TestResult>(totalCount);
        AddAttempt(combined, firstAttempt, attemptNumber: 1, isSuperseded: true);
        for (int i = 0; i < retryAttempts.Count; i++)
        {
            AddAttempt(combined, retryAttempts[i], attemptNumber: i + 2, isSuperseded: i != retryAttempts.Count - 1);
        }

        return [.. combined];

        static void AddAttempt(List<TestResult> combined, TestResult[] attempt, int attemptNumber, bool isSuperseded)
        {
            foreach (TestResult result in attempt)
            {
                result.RetryAttemptNumber = attemptNumber;
                result.IsSupersededRetryAttempt = isSuperseded;
                combined.Add(result);
            }
        }
    }

    /// <summary>
    /// Stamps a result produced outside the retry sequence (a class or assembly cleanup failure appended after the
    /// test itself completed) with the attempt the test finished on.
    /// </summary>
    /// <remarks>
    /// Cleanup results are reported under the same test node uid as the test, so a cleanup result left at the
    /// default attempt 1 would look like an <em>earlier</em> attempt than a test that finished on attempt 2+. The
    /// terminal's attempt ordering treats that as out-of-order arrival and throws, so the attempt number is carried
    /// over here. The result is not marked superseded: it is part of the test's final outcome.
    /// </remarks>
    private static TestResult AlignAttemptNumber(TestResult result, TestResult[] precedingResults)
    {
        for (int i = precedingResults.Length - 1; i >= 0; i--)
        {
            if (!precedingResults[i].IsSupersededRetryAttempt)
            {
                result.RetryAttemptNumber = precedingResults[i].RetryAttemptNumber;
                break;
            }
        }

        return result;
    }
}
