// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if NET
using Microsoft.Testing.Platform.Browser;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class BrowserWorkerProcessContainmentTests
{
    internal const string ProcessFixtureArgument = "--browser-containment-fixture";

    public TestContext TestContext { get; set; } = null!;

    internal static int RunProcessFixture(string[] args)
    {
        Console.Error.WriteLine($"Containment fixture started: {Environment.ProcessId}.");
        if (OperatingSystem.IsWindows() && args is [ProcessFixtureArgument, "worker", var gateName])
        {
            using var gate = EventWaitHandle.OpenExisting(gateName);
            if (!gate.WaitOne(TimeSpan.FromSeconds(60)))
            {
                throw new TimeoutException("The containment worker was not released after job attachment.");
            }

            using Process child = Process.Start(CreateProcessFixtureStartInfo("child"))
                ?? throw new InvalidOperationException("The containment child did not start.");
            Console.Out.WriteLine(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            Console.Out.WriteLine(child.Id.ToString(CultureInfo.InvariantCulture));
            Console.Out.Flush();
            Thread.Sleep(Timeout.Infinite);
            return 0;
        }

        if (args is [ProcessFixtureArgument, "child"])
        {
            Thread.Sleep(Timeout.Infinite);
            return 0;
        }

        throw new ArgumentException("Unexpected containment fixture arguments.", nameof(args));
    }

    private static ProcessStartInfo CreateProcessFixtureStartInfo(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        // The Bazel runner uses 'dotnet <dll>'; local builds may use the apphost.
        if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            // MSTest changes the working directory; preserve the host's resolved Bazel dependency probes.
            if (AppContext.GetData("PROBING_DIRECTORIES") is string probingDirectories
                && probingDirectories.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } probes)
            {
                startInfo.ArgumentList.Add("exec");
                foreach (string probe in probes)
                {
                    startInfo.ArgumentList.Add("--additionalprobingpath");
                    startInfo.ArgumentList.Add(probe);
                }
            }

            startInfo.ArgumentList.Add(typeof(BrowserWorkerProcessContainmentTests).Assembly.Location);
        }

        startInfo.ArgumentList.Add(ProcessFixtureArgument);
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task WindowsJob_CloseKillsWorkerAndSpawnedChild()
    {
        string gateName = $"Local\\mtp-browser-containment-{Guid.NewGuid():N}";
        using var startupGate = new EventWaitHandle(false, EventResetMode.ManualReset, gateName);
        using var containment = WorkerProcessContainment.Create();
        ProcessStartInfo startInfo = CreateProcessFixtureStartInfo("worker", gateName);
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.StandardOutputEncoding = Encoding.UTF8;
        startInfo.StandardErrorEncoding = Encoding.UTF8;
        using Process worker = Process.Start(startInfo)
            ?? throw new AssertFailedException("The containment worker did not start.");
        using var cleanupCancellation = new CancellationTokenSource();
        Task<string> error = worker.StandardError.ReadToEndAsync(cleanupCancellation.Token);

        Process? child = null;
        Exception? testFailure = null;
        try
        {
            containment.Attach(worker);
            startupGate.Set();

            using var startupCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                TestContext.CancellationToken);
            // Startup speed is not under test; the fixture bypasses test-platform initialization and scripting hosts.
            var startupTimeout = TimeSpan.FromSeconds(60);
            startupCancellation.CancelAfter(startupTimeout);
            string? workerId = await worker.StandardOutput.ReadLineAsync(startupCancellation.Token);
            TestContext.WriteLine($"Containment startup worker report: {workerId ?? "<end of stream>"}");
            string? childId = await worker.StandardOutput.ReadLineAsync(startupCancellation.Token);
            Assert.IsNotNull(workerId, "The containment worker exited before reporting its process ID.");
            Assert.IsNotNull(childId, "The containment worker exited before reporting its child process ID.");
            Assert.AreEqual(worker.Id, int.Parse(workerId, CultureInfo.InvariantCulture));
            child = Process.GetProcessById(int.Parse(childId, CultureInfo.InvariantCulture));
            _ = child.SafeHandle;

            Assert.IsFalse(worker.HasExited);
            Assert.IsFalse(child.HasExited);

            containment.Dispose();

            await worker.WaitForExitAsync(TestContext.CancellationToken).WaitAsync(TimeSpan.FromSeconds(15), TestContext.CancellationToken);
            await child.WaitForExitAsync(TestContext.CancellationToken).WaitAsync(TimeSpan.FromSeconds(15), TestContext.CancellationToken);
        }
        catch (Exception ex)
        {
            testFailure = ex;
            throw;
        }
        finally
        {
            try
            {
                containment.Dispose();
                TryKill(worker);
                TryKill(child);
                cleanupCancellation.CancelAfter(TimeSpan.FromSeconds(15));
                await worker.WaitForExitAsync(cleanupCancellation.Token);
                if (child is not null)
                {
                    await child.WaitForExitAsync(cleanupCancellation.Token);
                }

                TestContext.WriteLine(await error.WaitAsync(cleanupCancellation.Token));
            }
            catch (Exception cleanupFailure) when (testFailure is not null)
            {
                ReportCleanupFailure(testFailure, cleanupFailure);
            }
            finally
            {
                child?.Dispose();
            }
        }
    }

    private static void ReportCleanupFailure(Exception testFailure, Exception cleanupFailure)
        => throw new AggregateException("Containment verification and cleanup both failed.", testFailure, cleanupFailure);

    private static void TryKill(Process? process)
    {
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
        }
    }
}
#endif
