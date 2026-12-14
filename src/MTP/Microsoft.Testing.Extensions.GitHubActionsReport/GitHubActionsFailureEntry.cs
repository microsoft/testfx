// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform;

namespace Microsoft.Testing.Extensions.GitHubActionsReport;

/// <summary>
/// A single failing test as rendered in the job summary's <c>Failures</c> section. Unifies the two shapes the
/// summary reporter renders from: the in-process <see cref="TestRecord"/> of a single-module run and the
/// <see cref="CiRunSummaryTest"/> deserialized from a fragment during multi-module aggregation.
/// </summary>
internal readonly struct GitHubActionsFailureEntry
{
    public GitHubActionsFailureEntry(
        string fullyQualifiedName,
        TimeSpan duration,
        string? message = null,
        string? exceptionType = null,
        string? stackTrace = null,
        string? filePath = null,
        int lineNumber = 0,
        CiRunSummaryAttachment[]? attachments = null)
    {
        FullyQualifiedName = fullyQualifiedName;
        Duration = duration;
        Message = message;
        ExceptionType = exceptionType;
        StackTrace = stackTrace;
        FilePath = filePath;
        LineNumber = lineNumber;
        Attachments = attachments;
    }

    public string FullyQualifiedName { get; }

    public TimeSpan Duration { get; }

    public string? Message { get; }

    public string? ExceptionType { get; }

    public string? StackTrace { get; }

    public string? FilePath { get; }

    public int LineNumber { get; }

    public CiRunSummaryAttachment[]? Attachments { get; }

    public string? StandardOutput { get; init; }

    public string? StandardError { get; init; }

    public bool HasDetails
        => !RoslynString.IsNullOrWhiteSpace(Message)
            || !RoslynString.IsNullOrWhiteSpace(ExceptionType)
            || !RoslynString.IsNullOrWhiteSpace(StackTrace)
            || !RoslynString.IsNullOrWhiteSpace(FilePath)
            || !RoslynString.IsNullOrWhiteSpace(StandardOutput)
            || !RoslynString.IsNullOrWhiteSpace(StandardError)
            || Attachments is { Length: > 0 };
}
