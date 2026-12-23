// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

/// <summary>
/// Connects an <see cref="AdaptiveParallelismController"/> to a running parallel phase: it periodically samples the
/// completed-test count and the process CPU time, and applies the controller's decisions to the gate the workers
/// acquire before running each chunk.
/// </summary>
internal sealed class AdaptiveParallelismSession : IDisposable
{
    // Above the processor count the extra concurrency only serves tests that wait, so the ceiling stays a small
    // multiple of it to bound the number of tests (and thread-pool threads) in flight at once.
    internal const int MaxConcurrencyPerProcessor = 4;

    private static readonly TimeSpan SamplingInterval = TimeSpan.FromMilliseconds(50);

    private readonly AdaptiveParallelismController _controller;
    private readonly Func<long> _completedTests;
    private readonly string _source;
    private readonly Stopwatch _stopwatch = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly long _initialCompletedTests;
    private Process? _process;
    private Task? _sampling;

    public AdaptiveParallelismSession(int processorCount, int chunkCount, Func<long> completedTests, string source)
    {
        processorCount = Math.Max(1, processorCount);
        MaxConcurrency = Math.Max(1, Math.Min(chunkCount, processorCount * MaxConcurrencyPerProcessor));
        _controller = new AdaptiveParallelismController(processorCount, MaxConcurrency);
        Limiter = new AdaptiveConcurrencyLimiter(_controller.Limit);
        _completedTests = completedTests;
        _initialCompletedTests = completedTests();
        _source = source;
    }

    public int MaxConcurrency { get; }

    public AdaptiveConcurrencyLimiter Limiter { get; }

    public void StartSampling()
    {
        // Single-threaded runtimes run every worker inline, so there is nothing to adapt (and no thread to sample on).
        if (!RuntimeContext.IsMultiThreaded || MaxConcurrency == 1)
        {
            return;
        }

        _stopwatch.Start();
        _sampling = Task.Run(SampleAsync);
    }

    public async Task StopAsync()
    {
#pragma warning disable VSTHRD103 // Cancel synchronously blocks - CancelAsync is not available on all target frameworks of this project.
        _stop.Cancel();
#pragma warning restore VSTHRD103
        if (_sampling is not null)
        {
            await _sampling.ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        _process?.Dispose();
        _stop.Dispose();
    }

    private async Task SampleAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                if (_controller.Observe(_stopwatch.Elapsed, _completedTests() - _initialCompletedTests, GetCpuTime()))
                {
                    Limiter.SetLimit(_controller.Limit);
                    if (PlatformServiceProvider.Instance.AdapterTraceLogger.IsInfoEnabled)
                    {
                        PlatformServiceProvider.Instance.AdapterTraceLogger.Info(
                            "Adaptive parallelism for source {0}: limit changed to {1} after {2}.",
                            _source,
                            _controller.Limit,
                            _stopwatch.Elapsed);
                    }
                }

                await Task.Delay(SamplingInterval, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
    }

    private TimeSpan? GetCpuTime()
    {
        try
        {
            _process ??= Process.GetCurrentProcess();
            return _process.TotalProcessorTime;
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or NotSupportedException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
