// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests;

internal static class LoggerHandlerChildProbe
{
    internal const string ModeVariable = "TESTFX_ADAPTER_LOGGER_HANDLER_CHILD";
    internal const string OutputPrefix = "LOGGER_HANDLER_OUTPUT=";
    private const string NullOutput = "<null>";

    // Starting a process on a loaded agent is the only time-dependent part of the probe, the child itself completes immediately.
    private static readonly TimeSpan ChildCompletionTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ChildCleanupTimeout = TimeSpan.FromSeconds(30);

    // Runs in the child: the child reports what it observed and leaves the verdict to the parent, so that it never crashes.
    internal static int Run()
    {
        DebugAssertionChildProbe.ConfigureCrashReporting();
        using var fixture = new UnitTestRunnerMutationTests();
        string? output = UnitTestRunnerMutationTests.LogProbeAfterCreatingRunnersWithoutOutputCapture();
        Console.WriteLine(OutputPrefix + (output ?? NullOutput));
        return 0;
    }

    internal static async Task<(int ExitCode, string StandardOutput, string StandardError)> RunInFreshProcessAsync()
    {
#if NETCOREAPP
        string host = Environment.ProcessPath
            ?? throw new InvalidOperationException("The path of the current host process is unavailable, the test assembly cannot be started in a fresh process.");
        var startInfo = new ProcessStartInfo(host);

        // The muxer must be told which assembly to run, an apphost is the assembly.
        if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add(typeof(LoggerHandlerChildProbe).Assembly.Location);
        }
#else
        var startInfo = new ProcessStartInfo(typeof(LoggerHandlerChildProbe).Assembly.Location);
#endif
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.EnvironmentVariables[ModeVariable] = "1";
        using Process child = Process.Start(startInfo)
            ?? throw new InvalidOperationException("The fresh process of the logger handler probe did not start.");
        Task<string> standardOutput = child.StandardOutput.ReadToEndAsync();
        Task<string> standardError = child.StandardError.ReadToEndAsync();
        var completion = Task.Run(child.WaitForExit);
        try
        {
            await WaitForCompletionAsync(completion, ChildCompletionTimeout);
            return (child.ExitCode, await standardOutput, await standardError);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
                await WaitForCompletionAsync(completion, ChildCleanupTimeout);
            }
        }
    }

    private static async Task WaitForCompletionAsync(Task task, TimeSpan timeout)
    {
        using var timeoutSource = new CancellationTokenSource();
        Task completed = await Task.WhenAny(task, Task.Delay(timeout, timeoutSource.Token));
        timeoutSource.Cancel();
        if (completed != task)
        {
            throw new TimeoutException($"Timed out waiting for the fresh process of the logger handler probe after {timeout}.");
        }

        await task;
    }
}
