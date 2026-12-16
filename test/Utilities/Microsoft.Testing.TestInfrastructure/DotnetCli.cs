// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Polly;
using Polly.Retry;

namespace Microsoft.Testing.TestInfrastructure;

public static class DotnetCli
{
    private static readonly string[] DotNetTestOptionsWithValues =
    [
        "--arch",
        "--artifacts-path",
        "--blame-crash-dump-type",
        "--blame-hang-dump-type",
        "--blame-hang-timeout",
        "--collect",
        "--config-file",
        "--configuration",
        "--device",
        "--diag",
        "--diagnostic-output-directory",
        "--environment",
        "--filter",
        "--framework",
        "--logger",
        "--max-parallel-test-modules",
        "--maximum-failed-tests",
        "--minimum-expected-tests",
        "--os",
        "--output",
        "--results-directory",
        "--results-directory-layout",
        "--root-directory",
        "--runtime",
        "--settings",
        "--solution",
        "--test-adapter-path",
        "--timeout",
        "--verbosity",
        "-a",
        "-c",
        "-e",
        "-f",
        "-l",
        "-r",
        "-s",
        "-v",
        "-verbosity",
    ];

    private static readonly string[] CodeCoverageEnvironmentVariables =
    [
        "MicrosoftInstrumentationEngine_ConfigPath32_VanguardInstrumentationProfiler",
        "MicrosoftInstrumentationEngine_ConfigPath64_VanguardInstrumentationProfiler",
        "CORECLR_PROFILER_PATH_32",
        "CORECLR_PROFILER_PATH_64",
        "CORECLR_ENABLE_PROFILING",
        "CORECLR_PROFILER",
        "COR_PROFILER_PATH_32",
        "COR_PROFILER_PATH_64",
        "COR_ENABLE_PROFILING",
        "COR_PROFILER",
        "CODE_COVERAGE_SESSION_NAME",
        "CODE_COVERAGE_PIPE_PATH",
        "MicrosoftInstrumentationEngine_LogLevel",
        "MicrosoftInstrumentationEngine_DisableCodeSignatureValidation",
        "MicrosoftInstrumentationEngine_FileLogPath",
    ];

    // The repository build enables multithreaded MSBuild through these variables. Generated assets model consumer
    // builds, so they opt in only through UseMultithreadedMSBuild or explicit test settings: some SDK tasks (for
    // example the browser-wasm JsonToItemsTaskFactory) cannot run in the out-of-process TaskHost that -mt requires.
    private static readonly string[] MultithreadedMSBuildEnvironmentVariables =
    [
        "MSBUILDENABLEMULTITHREADED",
        "MSBUILDFORCEMULTITHREADED",
    ];

    [SuppressMessage("Style", "IDE0032:Use auto property", Justification = "It's causing some runtime bug")]
    private static int s_maxOutstandingCommand = Environment.ProcessorCount;
    private static SemaphoreSlim s_maxOutstandingCommands_semaphore = new(s_maxOutstandingCommand, s_maxOutstandingCommand);

    public static int MaxOutstandingCommands
    {
        get => s_maxOutstandingCommand;

        set
        {
            s_maxOutstandingCommand = value;
            s_maxOutstandingCommands_semaphore.Dispose();
            s_maxOutstandingCommands_semaphore = new SemaphoreSlim(s_maxOutstandingCommand, s_maxOutstandingCommand);
        }
    }

    public static bool UseMultithreadedMSBuild { get; set; }

    public static async Task<DotnetMuxerResult> RunAsync(
        string args,
        string? workingDirectory = null,
        Dictionary<string, string?>? environmentVariables = null,
        bool failIfReturnValueIsNotZero = true,
        bool disableTelemetry = true,
        bool disableCodeCoverage = true,
        bool warnAsError = true,
        bool suppressPreviewDotNetMessage = true,
        bool useMultithreadedMSBuild = true,
        string? dotnetPath = null,
        [CallerMemberName] string callerMemberName = "",
        CancellationToken cancellationToken = default)
    {
        await s_maxOutstandingCommands_semaphore.WaitAsync(cancellationToken);
        try
        {
            environmentVariables ??= [];
            // Generated assets need isolated builds, not a shared long-lived MSBuild server. On Unix,
            // opening its named mutex can block before restore even starts. Explicit test settings win.
            environmentVariables.TryAdd("MSBUILDUSESERVER", "0");
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                // Skip all unwanted environment variables.
                string? key = entry.Key.ToString();
                if (WellKnownEnvironmentVariables.ToSkipEnvironmentVariables.Contains(key, StringComparer.OrdinalIgnoreCase)
                    || MultithreadedMSBuildEnvironmentVariables.Contains(key, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (disableCodeCoverage)
                {
                    // Disable the code coverage during the build.
                    if (CodeCoverageEnvironmentVariables.Contains(key, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }

                // We use TryAdd to let tests "overwrite" existing environment variables.
                // Consider that the given dictionary has "TESTINGPLATFORM_UI_LANGUAGE" as a key.
                // And also Environment.GetEnvironmentVariables() is returning TESTINGPLATFORM_UI_LANGUAGE.
                // In that case, we do a "TryAdd" which effectively means the value from the original dictionary wins.
                environmentVariables.TryAdd(key!, entry.Value!.ToString()!);
            }

            if (disableTelemetry)
            {
                environmentVariables.Add("DOTNET_CLI_TELEMETRY_OPTOUT", "1");
            }

            if (!useMultithreadedMSBuild)
            {
                RemoveEnvironmentVariable(environmentVariables, "MSBUILDENABLEMULTITHREADED");
                RemoveEnvironmentVariable(environmentVariables, "MSBUILDFORCEMULTITHREADED");
            }

            bool shouldUseMultithreadedMSBuild = UseMultithreadedMSBuild
                && useMultithreadedMSBuild
                && IsMSBuildBackedBuildOrTest(args);
            if (shouldUseMultithreadedMSBuild && IsCommand(args, "test"))
            {
                // The Microsoft.Testing.Platform mode of 'dotnet test' does not accept MSBuild's -mt switch.
                environmentVariables["MSBUILDENABLEMULTITHREADED"] = "1";
            }

            string extraArgs = shouldUseMultithreadedMSBuild && IsCommand(args, "build") ? " -mt" : string.Empty;
            extraArgs += warnAsError ? " -p:MSBuildTreatWarningsAsErrors=true -p:TreatWarningsAsErrors=true" : string.Empty;
            extraArgs += suppressPreviewDotNetMessage ? " -p:SuppressNETCoreSdkPreviewMessage=true" : string.Empty;
            if (args.IndexOf("-- ", StringComparison.Ordinal) is int platformArgsIndex && platformArgsIndex > 0)
            {
                args = args.Insert(platformArgsIndex, extraArgs + " ");
            }
            else
            {
                args += extraArgs;
            }

            return await CallTheMuxerAsync(args, environmentVariables, workingDirectory, failIfReturnValueIsNotZero, dotnetPath, callerMemberName, cancellationToken);
        }
        finally
        {
            s_maxOutstandingCommands_semaphore.Release();
        }
    }

    private static bool IsMSBuildBackedBuildOrTest(string args)
        => IsCommand(args, "build")
            || (IsCommand(args, "test") && !IsDirectDotNetTestInvocation(args));

    private static bool IsCommand(string args, string command)
        => args.StartsWith(command, StringComparison.OrdinalIgnoreCase)
            && (args.Length == command.Length || char.IsWhiteSpace(args[command.Length]));

    private static bool IsDirectDotNetTestInvocation(string args)
    {
        string[] tokens = TokenizeArguments(args);
        if (tokens.Length == 0 || !string.Equals(tokens[0], "test", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        for (int i = 1; i < tokens.Length; i++)
        {
            string token = tokens[i];
            if (token == "--")
            {
                break;
            }

            string optionName = token.Split(['=', ':'], 2)[0];
            if (string.Equals(optionName, "--test-modules", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(optionName, "--project", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (string.Equals(optionName, "--list-tests", StringComparison.OrdinalIgnoreCase))
            {
                if (token.Length == optionName.Length
                    && i + 1 < tokens.Length
                    && (string.Equals(tokens[i + 1], "text", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(tokens[i + 1], "json", StringComparison.OrdinalIgnoreCase)))
                {
                    i++;
                }

                continue;
            }

            if (token.StartsWith('-'))
            {
                if (token.Length == optionName.Length && DotNetTestOptionsWithValues.Contains(optionName, StringComparer.OrdinalIgnoreCase))
                {
                    i++;
                }

                continue;
            }

            string extension = Path.GetExtension(token);
            return string.Equals(extension, ".dll", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extension, ".exe", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static string[] TokenizeArguments(string args)
    {
        List<string> tokens = [];
        StringBuilder currentToken = new();
        bool inQuotes = false;
        foreach (char character in args)
        {
            if (character == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(character) && !inQuotes)
            {
                if (currentToken.Length > 0)
                {
                    tokens.Add(currentToken.ToString());
                    currentToken.Clear();
                }
            }
            else
            {
                currentToken.Append(character);
            }
        }

        if (currentToken.Length > 0)
        {
            tokens.Add(currentToken.ToString());
        }

        return [.. tokens];
    }

    private static void RemoveEnvironmentVariable(Dictionary<string, string?> environmentVariables, string variableName)
    {
        foreach (string key in environmentVariables.Keys.Where(key => string.Equals(key, variableName, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            environmentVariables.Remove(key);
        }
    }

    private static async Task<DotnetMuxerResult> CallTheMuxerAsync(string args, Dictionary<string, string?> environmentVariables, string? workingDirectory, bool failIfReturnValueIsNotZero, string? dotnetPath, string binlogBaseFileName, CancellationToken cancellationToken)
        => await new ResiliencePipelineBuilder<DotnetMuxerResult>()
            .AddRetry(new RetryStrategyOptions<DotnetMuxerResult>
            {
                ShouldHandle = new PredicateBuilder<DotnetMuxerResult>()
                    .Handle<InvalidOperationException>(ex => IsRetriableBuildFailure(ex)
                        || (IsCommand(args, "build") && IsCopyTaskInitializationFailure(ex.Message)))
                    .HandleResult(result => IsCommand(args, "build")
                        && result.ExitCode != 0
                        && (IsCopyTaskInitializationFailure(result.StandardOutput)
                            || IsCopyTaskInitializationFailure(result.StandardError))),
                MaxRetryAttempts = 3,
                Delay = TimeSpan.FromSeconds(2),
                BackoffType = DelayBackoffType.Constant,
                UseJitter = false,
            })
            .Build()
            .ExecuteAsync(async ct => await CallTheMuxerCoreAsync(args, environmentVariables, workingDirectory, failIfReturnValueIsNotZero, dotnetPath, binlogBaseFileName, ct), cancellationToken);

    // Some build failures are transient tooling/environment issues rather than real product failures, so retrying
    // the whole muxer invocation (which regenerates the binlog file name, see CallTheMuxerCoreAsync) is safe:
    // - MSB4236: NuGet SDK-resolver flakiness (https://github.com/NuGet/Home/issues/14064).
    // - MSB4166 "... exited prematurely. Shutting down.": an MSBuild worker node crashes mid-build (e.g. an
    //   intermittent BinaryLogger ObjectDisposedException on the logging thread), which cancels the whole build.
    // Both surface as an InvalidOperationException whose message embeds the captured build output.
    private static bool IsRetriableBuildFailure(InvalidOperationException ex)
        => ex.Message.Contains("MSB4236")
            || ex.Message.Contains("exited prematurely. Shutting down.");

    // Copy's unsynchronized static message cache can be partially initialized under -mt. Retry the
    // build in a fresh process, including when its caller requests a nonzero result instead of an exception.
    private static bool IsCopyTaskInitializationFailure(string output)
        => output.Contains("error MSB4018: The \"Copy\" task failed unexpectedly.", StringComparison.Ordinal)
            && output.Contains("System.ArgumentNullException: Value cannot be null. (Parameter 'message')", StringComparison.Ordinal)
            && output.Contains("Microsoft.Build.Tasks.Copy.CopyFileWithLogging(", StringComparison.Ordinal);

    private static async Task<DotnetMuxerResult> CallTheMuxerCoreAsync(string args, Dictionary<string, string?> environmentVariables, string? workingDirectory, bool failIfReturnValueIsNotZero, string? dotnetPath, string binlogBaseFileName, CancellationToken cancellationToken)
    {
        if (args.StartsWith("dotnet ", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Command should not start with 'dotnet'");
        }

        string? binlogFullPath = null;
        if (!args.Contains("-bl:") && !IsCommand(args, "exec") && !IsDirectDotNetTestInvocation(args))
        {
            // Collection batches run in separate processes sharing this directory; retries need unique names too.
            binlogFullPath = Path.Combine(TempDirectory.TestSuiteDirectory, $"{binlogBaseFileName}-{Guid.NewGuid():N}.binlog");
            string binlogArg = $" -bl:\"{binlogFullPath}\"";
            if (args.IndexOf("-- ", StringComparison.Ordinal) is int platformArgsIndex && platformArgsIndex > 0)
            {
                args = args.Insert(platformArgsIndex, binlogArg + " ");
            }
            else
            {
                args += binlogArg;
            }
        }

        using DotnetMuxer dotnet = dotnetPath is null
            ? new(environmentVariables)
            : new(dotnetPath, environmentVariables);
        int exitCode = await dotnet.ExecuteAsync(args, workingDirectory, cancellationToken);

        if (dotnet.StandardError.Contains("Invalid runtimeconfig.json"))
        {
            // Invalid runtimeconfig.json [D:\a\_work\1\s\artifacts\tmp\Release\testsuite\gqRdj\MSTestSdk\bin\Debug\net9.0\MSTestSdk.runtimeconfig.json]
            Match match = Regex.Match(dotnet.StandardError, @"Invalid runtimeconfig\.json \[(?<path>.+?)\]");
            string fileContent;
            if (!match.Success)
            {
                fileContent = "CANNOT MATCH PATH IN REGEX";
            }
            else
            {
                string filePath = match.Groups["path"].Value;
                fileContent = !File.Exists(filePath)
                    ? $"FILE DOES NOT EXIST: {filePath}"
                    : await File.ReadAllTextAsync(filePath, cancellationToken);
            }

            throw new InvalidOperationException($"Invalid runtimeconfig.json:{fileContent}\n\nStandardOutput:\n{dotnet.StandardOutput}\nStandardError:\n{dotnet.StandardError}");
        }

        if (exitCode != 0 && failIfReturnValueIsNotZero)
        {
            throw new InvalidOperationException($"Command 'dotnet {args}' failed.\n\nStandardOutput:\n{dotnet.StandardOutput}\nStandardError:\n{dotnet.StandardError}");
        }

        if (dotnet.StandardOutput.Contains("error MSB4166: Child node")
            && dotnet.StandardOutput.Contains("exited prematurely. Shutting down."))
        {
            throw new InvalidOperationException($"Command 'dotnet {args}' failed.\n\nStandardOutput:\n{dotnet.StandardOutput}\nStandardError:\n{dotnet.StandardError}");
        }

        // Return a result object and let caller decide what to do with it.
        return new DotnetMuxerResult(args, exitCode, dotnet.StandardOutput, dotnet.StandardOutputLines, dotnet.StandardError, dotnet.StandardErrorLines, binlogFullPath);
    }
}
