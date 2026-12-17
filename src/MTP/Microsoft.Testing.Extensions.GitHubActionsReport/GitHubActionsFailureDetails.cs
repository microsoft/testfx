// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.GitHubActionsReport.Resources;
using Microsoft.Testing.Platform;

namespace Microsoft.Testing.Extensions.GitHubActionsReport;

/// <summary>
/// Renders the job summary's <c>Failures</c> section, expanding each failure into a collapsible
/// <c>&lt;details&gt;</c> block that carries its message, exception type, source location and stack trace.
/// </summary>
/// <remarks>
/// A GitHub job summary is capped at 1 MiB per step and is shared by every test host appending to
/// <c>GITHUB_STEP_SUMMARY</c>, so diagnostics are bounded on four axes, and every reduction is stated in
/// the rendered output so a reader never mistakes truncated diagnostics for complete ones:
/// <list type="bullet">
/// <item>each value is clipped by length (<see cref="MaxMessageLength"/> / <see cref="MaxStackTraceLength"/>);</item>
/// <item>each value is clipped by line count (<see cref="MaxMessageRows"/> / <see cref="MaxStackTraceRows"/>),
/// because a 200-line trace of one-word frames is under the character cap yet unreadable;</item>
/// <item>the failure list itself is capped by the caller;</item>
/// <item>expansion stops once the caller's remaining byte budget is exhausted.</item>
/// </list>
/// The budget is supplied by the caller rather than being a per-section constant, because the 1 MiB cap
/// applies to the whole file — which several test projects share — not to one project's section. It is
/// denominated in UTF-8 bytes, because that is what GitHub counts: a character budget would under-bill
/// non-ASCII diagnostics by up to threefold.
/// </remarks>
internal static partial class GitHubActionsFailureDetails
{
    /// <summary>
    /// Appends the whole <c>Failures</c> section: the heading, one entry per failure (collapsible when the
    /// failure carries diagnostics and the budget allows) and an explicit note whenever the failure list or
    /// the failure details were truncated.
    /// </summary>
    /// <param name="builder">The summary being built.</param>
    /// <param name="heading">The markdown heading prefix (e.g. <c>###</c>) for the section.</param>
    /// <param name="entries">The failures to render, already capped to the reporter's maximum.</param>
    /// <param name="totalFailedCount">The total number of failing tests, which may exceed <paramref name="entries"/>.</param>
    /// <param name="includeDetails">Whether expanded diagnostics are enabled.</param>
    /// <param name="budget">
    /// The shared budget this section draws expanded diagnostics from. Passed rather than a raw count so a
    /// caller rendering several project sections into one file shares one allowance across them — the 1 MiB cap
    /// applies to the whole file, not to any one section.
    /// </param>
    /// <returns>
    /// The number of listed failures that were rendered without their diagnostics because the budget ran out, so
    /// a caller rendering many sections can also report the shortfall at the file level.
    /// </returns>
    internal static int AppendFailuresSection(
        StringBuilder builder,
        string heading,
        IReadOnlyList<GitHubActionsFailureEntry> entries,
        long totalFailedCount,
        bool includeDetails,
        SummaryBudget budget)
    {
        if (entries.Count == 0)
        {
            return 0;
        }

        builder.Append(heading).Append(" ❌ Failures (").Append(totalFailedCount.ToString(CultureInfo.InvariantCulture)).Append(")\n\n");

        int omittedDetails = 0;

        foreach (GitHubActionsFailureEntry entry in entries)
        {
            if (!includeDetails || !entry.HasDetails)
            {
                AppendCompactEntry(builder, entry);
                continue;
            }

            var detailsBuilder = new StringBuilder();
            AppendDetailedEntry(detailsBuilder, entry);

            // Reserved in UTF-8 bytes, because that is what the budget is denominated in and what GitHub counts.
            // Charging UTF-16 chars would under-bill a failure carrying Japanese text or emoji by up to
            // threefold, so a project would overshoot its share and force the whole rendering to be refused —
            // trading a section that degrades gracefully for one that is dropped.
            if (!budget.TryReserveDetails(Encoding.UTF8.GetByteCount(detailsBuilder.ToString())))
            {
                // The remaining budget cannot fit this failure's diagnostics. Degrade to the compact line rather
                // than emitting a half-written <details> block, and account for it in the truncation note below.
                omittedDetails++;
                AppendCompactEntry(builder, entry);
                continue;
            }

            builder.Append(detailsBuilder);
        }

        builder.Append('\n');

        if (totalFailedCount > entries.Count)
        {
            builder.Append("> [!NOTE]\n> ")
                .Append(string.Format(
                    CultureInfo.InvariantCulture,
                    GitHubActionsResources.FailureListTruncated,
                    entries.Count.ToString(CultureInfo.InvariantCulture),
                    totalFailedCount.ToString(CultureInfo.InvariantCulture)))
                .Append("\n\n");
        }

        // Say which failures lost their diagnostics, so a reader who sees a bare list knows the difference between
        // "this failure had nothing more to show" and "the summary ran out of room for it".
        if (omittedDetails > 0)
        {
            builder.Append("> [!NOTE]\n> ")
                .Append(string.Format(
                    CultureInfo.InvariantCulture,
                    GitHubActionsResources.FailureDetailsOmitted,
                    omittedDetails.ToString(CultureInfo.InvariantCulture)))
                .Append("\n\n");
        }

        return omittedDetails;
    }

    private static void AppendCompactEntry(StringBuilder builder, GitHubActionsFailureEntry entry)
        => builder.Append("- `").Append(EscapeInlineCode(entry.FullyQualifiedName)).Append("` — ")
            .Append(FormatDuration(entry.Duration)).Append('\n');

    private static void AppendDetailedEntry(StringBuilder builder, GitHubActionsFailureEntry entry)
    {
        // The name and duration are HTML-encoded: <summary> is raw HTML, so a generic test name such as
        // `Map<string,int>` would otherwise be parsed as a tag and swallow the rest of the line.
        builder.Append("<details>\n<summary><code>")
            .Append(HtmlEncode(entry.FullyQualifiedName))
            .Append("</code> — ")
            .Append(HtmlEncode(FormatDuration(entry.Duration)))
            .Append("</summary>\n\n");

        if (!RoslynString.IsNullOrWhiteSpace(entry.ExceptionType))
        {
            builder.Append("**").Append(GitHubActionsResources.FailureDetailExceptionLabel).Append(":** `")
                .Append(EscapeInlineCode(entry.ExceptionType!)).Append("`\n\n");
        }

        if (!RoslynString.IsNullOrWhiteSpace(entry.FilePath))
        {
            builder.Append("**").Append(GitHubActionsResources.FailureDetailLocationLabel).Append(":** `")
                .Append(EscapeInlineCode(entry.FilePath!));
            if (entry.LineNumber > 0)
            {
                builder.Append(':').Append(entry.LineNumber.ToString(CultureInfo.InvariantCulture));
            }

            builder.Append("`\n\n");
        }

        string body = BuildBody(entry);
        if (body.Length > 0)
        {
            AppendCodeBlock(builder, body);
        }

        AppendCapturedOutput(builder, GitHubActionsResources.FailureDetailStandardOutputLabel, entry.StandardOutput);
        AppendCapturedOutput(builder, GitHubActionsResources.FailureDetailStandardErrorLabel, entry.StandardError);

        if (entry.Attachments is { Length: > 0 })
        {
            AppendAttachments(builder, entry.Attachments);
        }

        builder.Append("\n</details>\n\n");
    }

    private static void AppendAttachments(StringBuilder builder, CiRunSummaryAttachment[] attachments)
    {
        builder.Append("\n**").Append(GitHubActionsResources.AttachmentPathsLabel).Append("**\n\n");
        foreach (CiRunSummaryAttachment attachment in attachments)
        {
            builder.Append("- `").Append(EscapeInlineCode(attachment.RelativePath ?? attachment.FileName)).Append('`');
            if (attachment.RelativePath is not null)
            {
                builder.Append(" (")
                    .AppendFormat(
                        CultureInfo.InvariantCulture,
                        GitHubActionsResources.AttachmentSizeText,
                        attachment.SizeBytes)
                    .Append(')');
            }
            else
            {
                builder.Append(" — ").Append(GitHubActionsResources.AttachmentUnavailableLabel);
            }

            builder.Append('\n');
        }
    }

    private static void AppendCapturedOutput(StringBuilder builder, string label, string? output)
    {
        if (!RoslynString.IsNullOrWhiteSpace(output))
        {
            builder.Append("\n**").Append(label).Append(":**\n\n");
            AppendCodeBlock(builder, output!);
        }
    }

    private static void AppendCodeBlock(StringBuilder builder, string body)
    {
        string fence = GetCodeFence(body);
        builder.Append(fence).Append("text\n").Append(body).Append('\n').Append(fence).Append('\n');
    }

    private static string BuildBody(GitHubActionsFailureEntry entry)
    {
        bool hasMessage = !RoslynString.IsNullOrWhiteSpace(entry.Message);
        bool hasStackTrace = !RoslynString.IsNullOrWhiteSpace(entry.StackTrace);

        return (hasMessage, hasStackTrace) switch
        {
            (true, true) => entry.Message + "\n\n" + entry.StackTrace,
            (true, false) => entry.Message!,
            (false, true) => entry.StackTrace!,
            _ => string.Empty,
        };
    }

    /// <summary>
    /// Picks a fence longer than the longest backtick run inside <paramref name="body"/> so a failure message that
    /// itself contains a fenced code block cannot terminate ours and leak raw markdown into the summary.
    /// </summary>
    private static string GetCodeFence(string body)
    {
        int longestRun = 0;
        int currentRun = 0;
        foreach (char c in body)
        {
            if (c == '`')
            {
                currentRun++;
                longestRun = Math.Max(longestRun, currentRun);
            }
            else
            {
                currentRun = 0;
            }
        }

        return new string('`', Math.Max(3, longestRun + 1));
    }

    /// <summary>
    /// Formats a duration the way this reporter renders them, so the failure list and the slowest-test list
    /// agree.
    /// </summary>
    internal static string FormatDuration(TimeSpan duration)
        => SummaryReporterHelpers.FormatDuration(duration, "{0}m {1:00}s", "{0}h {1:00}m {2:00}s");

    /// <summary>
    /// Makes <paramref name="value"/> safe to place inside a single-backtick markdown span: a backtick would
    /// close the span early, and a newline would end it entirely.
    /// </summary>
    internal static string EscapeInlineCode(string value)
        => RoslynString.IsNullOrEmpty(value) ? value : value.Replace("`", "'").Replace("\r", string.Empty).Replace("\n", " ");

    /// <summary>
    /// Encodes <paramref name="value"/> for a context where markdown allows raw HTML — notably
    /// <c>&lt;summary&gt;</c>, where a generic test name like <c>T.Map&lt;string,int&gt;</c> would otherwise
    /// parse as a tag and swallow the rest of the line.
    /// </summary>
    internal static string HtmlEncode(string value)
        => System.Net.WebUtility.HtmlEncode(value);
}
