// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Build.Framework;
using Microsoft.Testing.Platform.Logging;

using Task = System.Threading.Tasks.Task;

namespace Microsoft.Testing.Platform.MSBuild;

public partial class InvokeTestingPlatformTask
{
    /// <inheritdoc />
    protected override MessageImportance StandardOutputLoggingImportance
        => MessageImportance.Low;

    /// <inheritdoc />
    protected override MessageImportance StandardErrorLoggingImportance
        => MessageImportance.Low;

    /// <inheritdoc />
    protected override void LogEventsFromTextOutput(string singleLine, MessageImportance messageImportance)
    {
        if (!_captureOutput)
        {
            // Azure DevOps logging commands (##[group], ##[endgroup], ##vso[...]) emitted by the
            // Microsoft.Testing.Extensions.AzureDevOpsReport extension are only honored by the Azure Pipelines
            // agent when they start at column 0. Routing them through Log.LogMessage lets the MSBuild console
            // logger indent them (by at least two spaces), so the agent stops recognizing them: the log group no
            // longer collapses and the raw '##[group]...' marker is rendered as garbled text. Write those command
            // lines straight to stdout to preserve column 0; everything else keeps flowing through MSBuild logging.
            if (IsAzureDevOpsLoggingCommand(singleLine))
            {
                Console.Out.WriteLine(singleLine);
            }
            else
            {
                Log.LogMessage(MessageImportance.High, singleLine);
            }
        }

        // Collect the output to be written to the file.
        _output.AppendLine(singleLine);
    }

    /// <summary>
    /// Returns whether <paramref name="singleLine"/> is an Azure DevOps logging command that must reach the
    /// pipeline log at column 0 to be processed by the agent (a format command such as <c>##[group]</c> /
    /// <c>##[endgroup]</c>, or a <c>##vso[...]</c> command).
    /// </summary>
    internal static bool IsAzureDevOpsLoggingCommand(string singleLine)
        => singleLine.StartsWith("##[", StringComparison.Ordinal)
        || singleLine.StartsWith("##vso[", StringComparison.Ordinal);

    /// <summary>
    /// Records a failure of the task's own infrastructure (IPC or output log) and marks the task as failed.
    /// </summary>
    /// <remarks>
    /// The error is logged later, on the task thread, by <see cref="LogPendingInfrastructureErrors"/>. When errors are
    /// logged while the test application runs, <c>ToolTask</c> turns its successful exit code into -1, which would
    /// make a real -1 exit of the test application indistinguishable from that rewrite.
    /// </remarks>
    private void ReportInfrastructureError(Exception exception, bool includeStackTrace)
    {
        _hasInfrastructureError = true;
        _pendingInfrastructureErrors.Enqueue((exception, includeStackTrace));
    }

    private void LogPendingInfrastructureErrors()
    {
        while (_pendingInfrastructureErrors.TryDequeue(out (Exception Exception, bool IncludeStackTrace) error))
        {
            if (error.IncludeStackTrace)
            {
                Log.LogError(error.Exception.ToString());
            }
            else
            {
                Log.LogErrorFromException(error.Exception, showStackTrace: false);
            }
        }
    }

    private sealed class MSBuildLogger : Logging.ILogger
    {
        // Stryker disable once Boolean: Both logging methods discard messages, regardless of the enabled flag.
        public bool IsEnabled(LogLevel logLevel) => false;

        public void Log<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
        }

        public Task LogAsync<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Task.CompletedTask;
    }
}
