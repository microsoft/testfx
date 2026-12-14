// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.GitHubActionsReport.Resources;

namespace Microsoft.Testing.Extensions.GitHubActionsReport;

internal static partial class GitHubActionsFailureDetails
{
    /// <summary>
    /// Maximum characters kept from a single failure message. Long enough for a multi-line assertion diff,
    /// short enough that twenty of them cannot dominate the summary.
    /// </summary>
    internal const int MaxMessageLength = 2000;

    /// <summary>
    /// Maximum characters kept from a single stack trace, which comfortably covers the frames that matter
    /// while excluding pathologically deep recursion traces.
    /// </summary>
    internal const int MaxStackTraceLength = 4000;

    /// <summary>
    /// Maximum lines kept from a single failure message. A character cap alone does not bound readability:
    /// a message of many very short lines stays under it while being far too long to read.
    /// </summary>
    internal const int MaxMessageRows = 30;

    /// <summary>
    /// Maximum stack frames kept from a single stack trace, for the same reason as <see cref="MaxMessageRows"/>.
    /// Deep recursion produces hundreds of near-identical one-line frames that carry no extra information.
    /// </summary>
    internal const int MaxStackTraceRows = 30;

    /// <summary>
    /// GitHub's hard limit on a single job summary file. An oversized summary is discarded in full — the
    /// runner logs <c>$GITHUB_STEP_SUMMARY upload aborted</c> and nothing is rendered — rather than being
    /// truncated, so the reporters aim well below it.
    /// </summary>
    /// <remarks>
    /// Verified empirically: a step writing 1,148,551 bytes produced
    /// <c>##[error]$GITHUB_STEP_SUMMARY upload aborted, supports content up to a size of 1024k, got 1121k</c>
    /// and rendered no summary at all, confirming that exceeding the limit costs the whole file rather than
    /// its tail. The documented limit is 1 MiB, but the runner has been reported to reject just below it
    /// (<see href="https://github.com/actions/runner/issues/4337"/>), which is why
    /// <see cref="EffectiveStepSummaryLimit"/> rather than this constant is what the reporters compare against.
    /// </remarks>
    internal const int GitHubStepSummaryLimit = 1024 * 1024;

    /// <summary>
    /// The size the reporters treat as the point of no return: the documented limit less a small safety margin.
    /// </summary>
    /// <remarks>
    /// Measured behaviour on ubuntu-latest with byte-exact writes: a summary of exactly
    /// <see cref="GitHubStepSummaryLimit"/> bytes is accepted, and the limit is therefore inclusive. The margin
    /// exists because <see href="https://github.com/actions/runner/issues/4337"/> reports summaries being
    /// rejected just below the documented figure — that did not reproduce here, but the report is recent and the
    /// cost of the margin is two bytes out of a megabyte, against the cost of being wrong, which is the entire
    /// summary.
    /// </remarks>
    internal const int EffectiveStepSummaryLimit = GitHubStepSummaryLimit - 2;

    /// <summary>
    /// The three shares of <see cref="GitHubStepSummaryLimit"/> at which the report gives something up, named by
    /// what they cost the reader rather than by the mechanism that enforces them.
    /// </summary>
    /// <remarks>
    /// The gap between the last share and the cap is not spare capacity. This extension is not the only writer to
    /// <c>GITHUB_STEP_SUMMARY</c>: test frameworks (TUnit, for one) append their own per-assembly block after this
    /// reporter has run, measured at roughly 9 KB per test project in a failing run. This reporter can observe
    /// what earlier projects wrote but cannot prevent what is written after it, so the remaining share absorbs
    /// that co-writer output and keeps the file under the cap. Exceeding the cap costs the entire summary, not
    /// its tail.
    /// </remarks>
    internal const double DetailBudgetShare = 0.4;

    /// <inheritdoc cref="DetailBudgetShare"/>
    internal const double CondenseShare = 0.6;

    /// <inheritdoc cref="DetailBudgetShare"/>
    internal const double StopListingShare = 0.9;

    /// <summary>
    /// Below this many bytes a failure is rendered as a collapsible section carrying its message, exception type,
    /// source location and stack trace; at or above it every failure is still listed, but only as its name and
    /// duration. The listing is what tells a reader which tests failed, and it costs a line rather than a
    /// kilobyte, so it survives long after the diagnostics stop.
    /// </summary>
    internal const int DetailBudgetLength = (int)(GitHubStepSummaryLimit * DetailBudgetShare);

    /// <summary>
    /// At or above this many bytes a test project is reduced to a one-line verdict. Between it and
    /// <see cref="DetailBudgetLength"/> a project still gets its heading, totals table and the names of its
    /// failing tests; past it the file is close enough to the cap that even that costs too much.
    /// </summary>
    internal const int CondenseLength = (int)(GitHubStepSummaryLimit * CondenseShare);

    /// <summary>
    /// At or above this many bytes a combined summary stops listing test projects at all, replacing the remainder
    /// with a single line counting them.
    /// </summary>
    /// <remarks>
    /// This is the only threshold that bounds the report by project count alone. Condensing a project to a
    /// one-line verdict shrinks what each one costs, but it does not bound the total: a run with thousands of
    /// test projects still overruns the cap on those lines.
    /// </remarks>
    internal const int StopListingLength = (int)(GitHubStepSummaryLimit * StopListingShare);

    /// <summary>
    /// Bytes reserved for <em>one</em> test project's non-detail content — heading, totals table, failure and
    /// slowest-test lines, truncation notes — so the budget bounds the <em>file</em> rather than just the
    /// expanded diagnostics. Without this reserve a job with many projects lands well over
    /// <see cref="DetailBudgetLength"/>: each project writes several kilobytes even when it expands nothing.
    /// </summary>
    /// <remarks>
    /// The per-project path subtracts this once, for itself. The aggregate path multiplies it by the module count,
    /// because it renders every project into one file. <see cref="SummaryBudget"/> is what keeps those two uses
    /// apart, so the constant is a single project's overhead and never a total.
    /// </remarks>
    internal const int ProjectOverheadReserve = 8_000;

    /// <summary>
    /// Maximum UTF-8 bytes of expanded failure detail one test project may contribute.
    /// </summary>
    internal const int MaxTotalDetailsLength = DetailBudgetLength - ProjectOverheadReserve;

    /// <summary>
    /// Clips <paramref name="value"/> to <paramref name="maxLength"/> characters and <paramref name="maxRows"/>
    /// lines, appending a marker whenever either bound trims the value so the reader can tell it was cut.
    /// Returns <see langword="null"/> for null/whitespace input so callers can treat "nothing useful" uniformly.
    /// </summary>
    internal static string? Clip(string? value, int maxLength, int maxRows = int.MaxValue)
    {
        if (value is null)
        {
            return null;
        }

        int trimmedLength = value.Length;
        while (trimmedLength > 0 && char.IsWhiteSpace(value[trimmedLength - 1]))
        {
            trimmedLength--;
        }

        if (trimmedLength == 0)
        {
            return null;
        }

        // CRLF pairs shrink by at most half, so this prefix always contains the normalized length limit
        // plus the next character needed to detect truncation without copying the rest of the log.
        int prefixLength = (int)Math.Min(trimmedLength, (2L * maxLength) + 1);
        string prefix = prefixLength == value.Length ? value : value.Substring(0, prefixLength);

        // Normalize every line ending, not just CRLF. A lone carriage return still renders as a line break, so
        // leaving it unnormalized lets a \r-separated message defeat the row cap entirely: Split('\n') sees one
        // row where the reader sees hundreds.
        string normalized = prefix.Replace("\r\n", "\n").Replace('\r', '\n');
        bool truncated = false;

        if (normalized.Length > maxLength)
        {
            int clipLength = maxLength;
            if (clipLength > 0
                && char.IsHighSurrogate(normalized[clipLength - 1])
                && char.IsLowSurrogate(normalized[clipLength]))
            {
                clipLength--;
            }

            normalized = normalized.Substring(0, clipLength).TrimEnd();
            truncated = true;
        }

        if (maxRows < int.MaxValue)
        {
            string[] rows = normalized.Split('\n');
            if (rows.Length > maxRows)
            {
                normalized = string.Join("\n", rows.Take(maxRows)).TrimEnd();
                truncated = true;
            }
        }

        return truncated
            ? normalized + "\n" + GitHubActionsResources.FailureDetailTruncated
            : normalized;
    }
}
