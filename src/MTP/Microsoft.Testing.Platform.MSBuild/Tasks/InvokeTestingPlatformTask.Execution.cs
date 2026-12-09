// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Build.Framework;
using Microsoft.Testing.Extensions.MSBuild.Serializers;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.IPC;
using Microsoft.Testing.Platform.IPC.Models;
using Microsoft.Testing.Platform.IPC.Serializers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.OutputDevice;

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

    /// <inheritdoc />
    protected override void ProcessStarted()
        => _connectionLoopTask = new SystemTask().Run(
            async () =>
            {
                try
                {
                    while (!_waitForConnections.IsCancellationRequested)
                    {
                        // Pass the connection loop's token (rather than CancellationToken.None) so connected servers stop
                        // their read loops when the task completes, and Dispose() on .NET Framework can close the pipe
                        // right away instead of waiting for the in-flight read.
                        NamedPipeServer pipeServer = new(_pipeNameDescription, HandleRequestAsync, new SystemEnvironment(), new MSBuildLogger(), new SystemTask(), maxNumberOfServerInstances: 100, _waitForConnections.Token);
                        try
                        {
                            pipeServer.RegisterSerializer(new ModuleInfoRequestSerializer(), typeof(ModuleInfoRequest));
                            pipeServer.RegisterSerializer(new VoidResponseSerializer(), typeof(VoidResponse));
                            pipeServer.RegisterSerializer(new FailedTestInfoRequestSerializer(), typeof(FailedTestInfoRequest));
                            pipeServer.RegisterSerializer(new RunSummaryInfoRequestSerializer(), typeof(RunSummaryInfoRequest));
                            await pipeServer.WaitConnectionAsync(_waitForConnections.Token).ConfigureAwait(false);
                            _connections.Add(pipeServer);
                            Log.LogMessage(MessageImportance.Low, $"Client connected to '{_pipeNameDescription.Name}'");
                        }
                        finally
                        {
                            // Connected servers are tracked in _connections and disposed by Dispose(). A server that
                            // never got a client (cancelled at the end of the run or failed while waiting) is not, so
                            // dispose it here instead of leaking its pipe instance until finalization.
                            if (!pipeServer.WasConnected)
                            {
#if NET
                                await pipeServer.DisposeAsync().ConfigureAwait(false);
#else
                                pipeServer.Dispose();
#endif
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (_waitForConnections.IsCancellationRequested)
                {
                    // Do nothing we're canceling
                }
                catch (Exception ex)
                {
                    // Losing the connection loop means module info, failure details and the run summary may never
                    // arrive; Execute() turns this into a failed task instead of trusting the child's exit code.
                    ReportInfrastructureError(ex, includeStackTrace: true);
                }
            },
            CancellationToken.None);

    /// <inheritdoc />
    public override bool Execute()
    {
        // These [Required] task items are set once by MSBuild before Execute() is called and never
        // change during the run. Parse them once here (before base.Execute() starts the process and
        // begins streaming output) instead of re-parsing on every output line / failed-test request.
        _captureOutput = bool.Parse(TestingPlatformCaptureOutput.ItemSpec);
        _showTestsFailure = bool.Parse(TestingPlatformShowTestsFailure.ItemSpec);
        AddAppHostDotnetRootEnvironmentVariable();

        bool returnValue;
        try
        {
            returnValue = base.Execute();
            if (_toolCommand is not null)
            {
                _output.AppendLine();
                _output.AppendLine("=== COMMAND LINE ===");
                _output.AppendLine(_toolCommand);
            }

            // Persist the output to the file.
            _outputFileStream?.WriteLine(_output);
        }
        finally
        {
            // Stop the connection loop and release the pipes and the log file even when base.Execute() throws;
            // otherwise the listener keeps accepting connections after the task has finished.
            try
            {
                Dispose();
            }
            catch (Exception ex)
            {
                // A teardown failure fails the task with an MSBuild error. It must not escape as an unhandled
                // exception, nor replace an exception that base.Execute() is already propagating.
                ReportInfrastructureError(ex, includeStackTrace: true);
            }
            finally
            {
                // Errors from the run that HandleTaskExecutionErrors() did not already report (the test application
                // exited successfully), and errors raised while the connection loop was stopping. Logged here so
                // they are not lost when this method throws.
                LogPendingInfrastructureErrors();
            }
        }

        if (returnValue && _hasInfrastructureError && _outputFileStream is null)
        {
            // Without a log file, keep the captured output available in detailed build logs.
            Log.LogMessage(MessageImportance.Low, "{0}", _output);
        }

        // The child process may have exited successfully while the task itself failed to receive its IPC messages
        // or to create its log. Those failures were reported as errors, so do not report success.
        returnValue &= !_hasInfrastructureError;

        if (returnValue)
        {
            if (TestingPlatformUseDirectExecutable)
            {
                Log.LogMessage(
                    MessageImportance.High,
                    Resources.MSBuildResources.TestsSucceeded,
                    TargetPath.ItemSpec.Trim(),
                    TargetFramework.ItemSpec,
                    TestArchitecture.ItemSpec);
                return true;
            }

            if (_moduleInfo is null)
            {
                Log.LogError(Resources.MSBuildResources.DidNotReceiveModuleInfo, TargetPath.ItemSpec.Trim());
                return false;
            }

            if (!_receivedRunSummaryInfoRequest)
            {
                Log.LogError(Resources.MSBuildResources.DidNotReceiveRunSummaryInfo, TargetPath.ItemSpec.Trim());
                return false;
            }

            Log.LogMessage(MessageImportance.High, Resources.MSBuildResources.TestsSucceeded, TargetPath.ItemSpec.Trim(), TargetFramework.ItemSpec, TestArchitecture.ItemSpec);
        }

        return returnValue;
    }

    /// <inheritdoc />
    protected override void LogToolCommand(string message)
    {
        _toolCommand = message;
        Log.LogMessage(MessageImportance.Low, $"Tool command: '{message}'");
        Log.LogMessage(MessageImportance.High, Resources.MSBuildResources.RunTests, TargetPath.ItemSpec.Trim(), TargetFramework.ItemSpec, TestArchitecture.ItemSpec);
    }

    /// <inheritdoc />
    protected override bool HandleTaskExecutionErrors()
    {
        LogPendingInfrastructureErrors();

        // This is an unexpected situation we simply print to the console the output and return false.
        if (RoslynString.IsNullOrEmpty(_outputFileName) && ExitCode != (int)Helpers.ExitCode.InvalidCommandLine)
        {
            Log.LogError(null, "run failed", null, TargetPath.ItemSpec.Trim(), 0, 0, 0, 0, Resources.MSBuildResources.TestFailedNoDetail, _output);
        }
        else
        {
            // If the output file name is null and the exit code is invalid command line we create a default one.
            if (_outputFileName is null && ExitCode == (int)Helpers.ExitCode.InvalidCommandLine)
            {
                if (!TryInitializeOutputFile(Path.Combine(Path.GetDirectoryName(TargetPath.ItemSpec.Trim())!, "TestResults")))
                {
                    // There is no log to point at, so show the captured output directly; it explains why the command
                    // line was rejected.
                    LogPendingInfrastructureErrors();
                    Log.LogError(null, "run failed", null, TargetPath.ItemSpec.Trim(), 0, 0, 0, 0, Resources.MSBuildResources.TestFailedNoDetail, _output);
                    return false;
                }
            }

            Log.LogError(null, "run failed", null, TargetPath.ItemSpec.Trim(), 0, 0, 0, 0, Resources.MSBuildResources.TestFailed, _outputFileName, TargetFramework.ItemSpec, TestArchitecture.ItemSpec);
        }

        return false;
    }

    private Task<IResponse> HandleRequestAsync(IRequest request)
    {
        // For the case, of orchestrator (e.g, Retry), we can get ModuleInfoRequest from the orchestrator itself.
        // If there is no orchestrator or the orchestrator didn't send ModuleInfoRequest, we will get it from the first test host.
        // For the case of retry, the request is different between the orchestrator and the test host.
        // More specifically, the results directory is different (orchestrator points to original, while test host points to the specific retry results directory).
        if (request is ModuleInfoRequest moduleInfo)
        {
            if (_moduleInfo is null)
            {
                lock (_initLock)
                {
                    if (_moduleInfo is null)
                    {
                        // Record the module only once its log exists. If creating the log failed (already reported),
                        // a later ModuleInfoRequest, e.g. from a retry test host, gets another chance to create it.
                        if (TryInitializeOutputFile(moduleInfo.TestResultFolder))
                        {
                            _moduleInfo = moduleInfo;
                        }
                    }
                }
            }

            return Task.FromResult<IResponse>(VoidResponse.CachedInstance);
        }

        if (request is FailedTestInfoRequest failedTestInfoRequest)
        {
            // TestingPlatformShowTestsFailure is not enabled, don't write errors to output.
            if (!_showTestsFailure)
            {
                return Task.FromResult<IResponse>(VoidResponse.CachedInstance);
            }

            failedTestInfoRequest.FromFailedTest(outputSupportsMultiline: MSBuildCompatibilityHelper.SupportsMultiLine(), TargetPath.ItemSpec.Trim(),
                out string errorCode, out string file, out int lineNumber, out string message, out string? lowPriorityMessage);
            Log.LogError(null, errorCode, null, file, lineNumber, 0, 0, 0, message, null);
            if (lowPriorityMessage is not null)
            {
                Log.LogMessage(MessageImportance.Low, lowPriorityMessage);
            }

            return Task.FromResult<IResponse>(VoidResponse.CachedInstance);
        }

        if (request is RunSummaryInfoRequest runSummaryInfoRequest)
        {
            // DESIGN: how an all-skipped (or zero-test) run is reported follows the `--zero-tests-policy` option
            // (#9385), resolved on the test-host side and carried here via `RunSummaryInfoRequest.AllowSkipped`:
            //   - `allow-skipped` (the default): only a run that discovered nothing at all (`Total == 0`) is reported
            //     as `Failed!`; an all-skipped run is reported as `Passed!`.
            //   - `strict`: an all-skipped (or zero-test) run (`TotalPassed == 0`) is reported as `Failed!`. This is
            //     the original behavior from #3216 / #3243 ("Skipped tests count as not run").
            //
            // Two sibling sites mirror this decision and must stay in lockstep:
            //   - TestApplicationResult.ConsumeAsync (excludes skipped from `_totalRanTests` -> exit code 8, honoring --zero-tests-policy)
            //   - TerminalTestReporter.Summary.cs / TestRunSummaryHelper (`allTestsWereSkipped` -> red "Zero tests ran", honoring --zero-tests-policy)
            // Do NOT change this verdict without revisiting those sites and the design discussion above.
            bool runFailed = runSummaryInfoRequest.TotalFailed > 0
                || (runSummaryInfoRequest.AllowSkipped
                    ? runSummaryInfoRequest.Total == 0
                    : runSummaryInfoRequest.TotalPassed == 0);
            string summary = string.Format(
                CultureInfo.CurrentCulture,
                Resources.MSBuildResources.Summary,
                runFailed
                    ? Resources.MSBuildResources.Failed
                    : Resources.MSBuildResources.Passed,
                runSummaryInfoRequest.TotalFailed,
                runSummaryInfoRequest.TotalPassed,
                runSummaryInfoRequest.TotalSkipped,
                runSummaryInfoRequest.Total,
                runSummaryInfoRequest.Duration);

            summary += $" - {Path.GetFileName(TargetPath.ItemSpec)} ({TargetFrameworkParser.GetShortTargetFramework(TargetFramework.ItemSpec)}|{TestArchitecture.ItemSpec})";

            if (MSBuildCompatibilityHelper.SupportsTerminalLoggerWithExtendedMessages())
            {
                var metadata = new Dictionary<string, string?>
                {
                    ["total"] = runSummaryInfoRequest.Total.ToString(CultureInfo.InvariantCulture),
                    ["passed"] = runSummaryInfoRequest.TotalPassed.ToString(CultureInfo.InvariantCulture),
                    ["skipped"] = runSummaryInfoRequest.TotalSkipped.ToString(CultureInfo.InvariantCulture),
                    ["failed"] = runSummaryInfoRequest.TotalFailed.ToString(CultureInfo.InvariantCulture),
                    ["duration"] = runSummaryInfoRequest.Duration,
                };

                // No need to check the return value, we checked explicitly that the api is supported in the if above.
                _ = MSBuildCompatibilityHelper.TryWriteExtendedMessage(BuildEngine, "TLTESTFINISH", summary, metadata);
            }
            else
            {
                Log.LogMessage(MessageImportance.High, summary);
            }

            _receivedRunSummaryInfoRequest = true;
            return Task.FromResult<IResponse>(VoidResponse.CachedInstance);
        }

        throw new NotImplementedException($"Request '{request.GetType()}' not supported.");
    }

    /// <summary>
    /// Creates the task's output log in <paramref name="resultsDirectory"/> without ever opening a path that
    /// already exists. The directory can be chosen by the test application (e.g. <c>--results-directory</c>),
    /// so the task must not overwrite, or write through, a file or link that it did not create.
    /// </summary>
    /// <returns>
    /// <see langword="false"/> when teardown has closed the log or creation failed and the task has been marked as failed.
    /// </returns>
    private bool TryInitializeOutputFile(string resultsDirectory)
    {
        if (_outputLogClosed)
        {
            return false;
        }

        try
        {
            _fileSystem.CreateDirectory(resultsDirectory);
            string baseName = $"{Path.GetFileNameWithoutExtension(TargetPath.ItemSpec.Trim())}_{TargetFramework.ItemSpec}_{TestArchitecture.ItemSpec}";
            string outputFileName = Path.Combine(resultsDirectory, $"{baseName}.log");
            Stream output;
            try
            {
                output = _fileSystem.CreateNew(outputFileName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A collision can be a directory link or disappear before an existence check. Try a unique name once
                // without inspecting the path again. Create-new still prevents overwriting or following links, and
                // failures unrelated to a collision propagate if this attempt also fails.
                outputFileName = Path.Combine(resultsDirectory, GetUniqueLogFileName(resultsDirectory, baseName));
                output = _fileSystem.CreateNew(outputFileName);
            }

            StreamWriter writer;
            try
            {
                writer = new StreamWriter(output, Encoding.Unicode)
                {
                    AutoFlush = true,
                };
            }
            catch
            {
                // The writer never took ownership of the stream, so nothing else would close the file handle.
                output.Dispose();
                throw;
            }

            bool published;
            lock (_outputLogLock)
            {
                published = !_outputLogClosed;
                if (published)
                {
                    _outputFileName = outputFileName;
                    _outputFileStream = writer;
                }
            }

            if (!published)
            {
                writer.Dispose();
                return false;
            }

            Log.LogMessage(MessageImportance.Low, $"Initializing output file '{outputFileName}'");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Expected file-system failures (read-only or inaccessible results directory, the unique fallback name
            // also existing, ...) become an MSBuild error instead of an unhandled exception on a pipe connection.
            ReportInfrastructureError(ex, includeStackTrace: false);
            return false;
        }
    }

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

    /// <summary>
    /// Gets a unique log file name for <paramref name="baseName"/>. The base name is shortened when needed, so that
    /// the suffix does not push a name that fits the file-name limit over it. On Windows, it is also shortened to keep
    /// the full path within MAX_PATH when the directory leaves room for it: tools that still use legacy path APIs,
    /// such as NuGet in .NET Framework MSBuild, fail on longer paths when they enumerate the directory.
    /// </summary>
    private static string GetUniqueLogFileName(string resultsDirectory, string baseName)
    {
        string suffix = $"_{Guid.NewGuid():N}.log";
        int maxFileNameLength = MaxFileNameLength;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            // MAX_PATH (260) includes the terminating null character. A separator is added before the file name unless
            // the directory already ends with one.
            string fullDirectory = Path.GetFullPath(resultsDirectory);
            char lastCharacter = fullDirectory[fullDirectory.Length - 1];
            int separatorLength = lastCharacter == Path.DirectorySeparatorChar || lastCharacter == Path.AltDirectorySeparatorChar ? 0 : 1;
            int pathBudget = MaxLegacyPathLength - fullDirectory.Length - separatorLength;
            if (pathBudget >= suffix.Length)
            {
                maxFileNameLength = Math.Min(maxFileNameLength, pathBudget);
            }
        }

        int length = baseName.Length;

        // UTF-8 bytes (the Linux and macOS limit) are never fewer than UTF-16 code units (the Windows limit).
        while (length > 0 && Encoding.UTF8.GetByteCount(baseName.Substring(0, length)) + suffix.Length > maxFileNameLength)
        {
            length--;
        }

        // Do not leave the first half of a surrogate pair at the end.
        if (length > 0 && char.IsHighSurrogate(baseName[length - 1]))
        {
            length--;
        }

        return baseName.Substring(0, length) + suffix;
    }

    private sealed class MSBuildLogger : Logging.ILogger
    {
        public bool IsEnabled(LogLevel logLevel) => false;

        public void Log<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
        }

        public Task LogAsync<TState>(LogLevel logLevel, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Task.CompletedTask;
    }
}
