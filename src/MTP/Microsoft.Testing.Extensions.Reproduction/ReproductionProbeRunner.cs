// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.Reproduction.Resources;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions.OutputDevice;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Extensions.Reproduction;

/// <summary>
/// Launches the current test application as a replay test host that runs an explicit, ordered list of tests.
/// </summary>
[UnsupportedOSPlatform("browser")]
[UnsupportedOSPlatform("wasi")]
[UnsupportedOSPlatform("ios")]
[UnsupportedOSPlatform("tvos")]
internal sealed class ReproductionProbeRunner(IServiceProvider serviceProvider, IOutputDeviceDataProducer producer, string rootDirectory)
{
    private static readonly string[] OwnedOptionsWithValue =
    [
        ReproductionCommandLineOptionsProvider.ReproOptionName,
        ReproductionCommandLineOptionsProvider.ReproTestOptionName,
        ReproductionCommandLineOptionsProvider.ReproMaxRunsOptionName,
        ReproductionCommandLineOptionsProvider.ReproTimeoutOptionName,
        ReproductionCommandLineOptionsProvider.ObservationOptionName,
        PlatformCommandLineProvider.ResultDirectoryOptionKey,
    ];

    private static readonly string[] OwnedOptionsWithoutValue =
    [
        ReproductionCommandLineOptionsProvider.FindPolluterOptionName,
    ];

    public async Task<ReproductionProbeObservation> RunAsync(
        int run, IReadOnlyList<ReproductionTest> selection, bool forwardOutput, CancellationToken cancellationToken)
    {
        string directory = Path.Combine(rootDirectory, $"run-{run.ToString(CultureInfo.InvariantCulture)}");
        Directory.CreateDirectory(directory);
        string observationPath = Path.Combine(directory, "observation.json");
        string responseFile = Path.Combine(directory, "selection.rsp");

        // A response file carries the selection so that long prefixes do not exceed the OS command-line limit.
        List<string> lines =
        [
            "--" + ReproductionCommandLineOptionsProvider.ObservationOptionName, observationPath,
            "--" + PlatformCommandLineProvider.ResultDirectoryOptionKey, directory,
            "--" + PlatformCommandLineProvider.FilterUidOptionKey,
            .. selection.Select(test => test.Uid!),
        ];
        if (lines.Any(line => line.IndexOfAny(['"', '\r', '\n']) >= 0))
        {
            throw new ReproductionInfrastructureException(string.Format(CultureInfo.CurrentCulture, ExtensionResources.ProbeUnsupportedPath, directory));
        }

        using (var writer = new StreamWriter(responseFile))
        {
            foreach (string line in lines)
            {
                await writer.WriteLineAsync($"\"{line}\"").ConfigureAwait(false);
            }
        }

        ExecutableInfo executable = serviceProvider.GetTestApplicationModuleInfo().GetCurrentExecutableInfo();
        var arguments = new StringBuilder();
        foreach (string argument in RemoveOwnedArguments([.. executable.ExpandedArguments]))
        {
            PasteArguments.AppendArgument(arguments, argument);
        }

        PasteArguments.AppendArgument(arguments, "@" + responseFile);
        int exitCode = await RunProcessAsync(executable.FilePath, arguments.ToString(), forwardOutput, cancellationToken).ConfigureAwait(false);
        if (!File.Exists(observationPath))
        {
            throw new ReproductionInfrastructureException(string.Format(CultureInfo.CurrentCulture, ExtensionResources.ProbeNoObservation, run, exitCode));
        }

        (ReproductionRecipe? observed, string? error) = ReproductionRecipe.Read(observationPath, ReproductionRecipe.ObservationKind);
        return observed is null
            ? throw new ReproductionInfrastructureException(string.Format(CultureInfo.CurrentCulture, ExtensionResources.ProbeInvalidObservation, run, error))
            : new ReproductionProbeObservation(exitCode, observed.Tests!);
    }

    internal static string[] RemoveOwnedArguments(string[] arguments)
    {
        List<string> forwarded = [];
        for (int i = 0; i < arguments.Length; i++)
        {
            string argument = arguments[i];
            if (argument.StartsWith("-", StringComparison.Ordinal) && !argument.StartsWith("---", StringComparison.Ordinal))
            {
                string option = argument.TrimStart('-');
                int separator = option.IndexOfAny(['=', ':']);
                string name = separator < 0 ? option : option.Substring(0, separator);
                if (OwnedOptionsWithValue.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    if (separator < 0)
                    {
                        i++;
                    }

                    continue;
                }

                if (OwnedOptionsWithoutValue.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            forwarded.Add(argument);
        }

        return [.. forwarded];
    }

    private async Task<int> RunProcessAsync(string fileName, string arguments, bool forwardOutput, CancellationToken cancellationToken)
    {
        using Process process = new()
        {
            StartInfo = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
        };

        cancellationToken.ThrowIfCancellationRequested();
        if (!process.Start())
        {
            throw new ReproductionInfrastructureException(string.Format(CultureInfo.CurrentCulture, ExtensionResources.ProbeNoObservation, 0, -1));
        }

        using SystemProcess child = new(process);
        bool stopForwarding = false;
        using var pumpCancellation = new CancellationTokenSource();
        Task stdout = PumpAsync(process.StandardOutput);
        Task stderr = PumpAsync(process.StandardError);
        try
        {
            await child.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (!child.HasExited)
            {
                try
                {
                    child.Kill();
                }
                catch (InvalidOperationException) when (child.HasExited)
                {
                    // The child exited while being terminated.
                }

                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                try
                {
                    await child.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                {
                    // Keep the original exception (deadline or cancellation) rather than this secondary timeout.
                }
            }

            // A descendant process can inherit the output pipes and keep them open after the child exits,
            // so the drain must not outlive the deadline.
            Task pumps = serviceProvider.GetTask().WhenAll(stdout, stderr);
            using var drainCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task deadline = serviceProvider.GetTask().Delay(Timeout.InfiniteTimeSpan, drainCancellation.Token);
            if (await Task.WhenAny(pumps, deadline).ConfigureAwait(false) == pumps)
            {
#if NET8_0_OR_GREATER
                await drainCancellation.CancelAsync().ConfigureAwait(false);
#else
                drainCancellation.Cancel();
#endif
                await pumps.ConfigureAwait(false);
            }
            else
            {
                // Stop forwarding, cancel the reads where the runtime supports it, and release the readers. A read that
                // cannot be cancelled keeps a pool thread until the descendant closes the pipe; its fault is observed here.
                stopForwarding = true;
#if NET8_0_OR_GREATER
                await pumpCancellation.CancelAsync().ConfigureAwait(false);
#else
                pumpCancellation.Cancel();
#endif
                _ = pumps.ContinueWith(static task => _ = task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                DisposeQuietly(process.StandardOutput);
                DisposeQuietly(process.StandardError);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return child.ExitCode;

        static void DisposeQuietly(StreamReader reader)
        {
            try
            {
                reader.Dispose();
            }
            catch (IOException)
            {
                // The pipe is already broken.
            }
        }

        // Search probes drain the child output: it can contain test data and would bury the verdict.
        // A plain replay forwards it so that the user sees the failure details.
        async Task PumpAsync(StreamReader reader)
        {
#if NET8_0_OR_GREATER
            while (await reader.ReadLineAsync(pumpCancellation.Token).ConfigureAwait(false) is { } line)
#else
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
#endif
            {
                if (forwardOutput && !Volatile.Read(ref stopForwarding))
                {
                    await serviceProvider.GetOutputDevice().DisplayAsync(producer, new TextOutputDeviceData(line), CancellationToken.None).ConfigureAwait(false);
                }
            }
        }
    }
}
