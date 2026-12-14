// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if NET
using Microsoft.Testing.Platform.Browser;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class BrowserWorkerProcessContainmentTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task WindowsJob_CloseKillsWorkerAndSpawnedChild()
    {
        string gateName = $"Local\\mtp-browser-containment-{Guid.NewGuid():N}";
        using var startupGate = new EventWaitHandle(false, EventResetMode.ManualReset, gateName);
        string script = $$"""
            $ErrorActionPreference = 'Stop'
            [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
            $gate = [System.Threading.EventWaitHandle]::OpenExisting('{{gateName}}')
            try {
                $null = $gate.WaitOne()
            }
            finally {
                $gate.Dispose()
            }
            $childStartInfo = [System.Diagnostics.ProcessStartInfo]::new()
            $childStartInfo.FileName = (Get-Process -Id $PID).Path
            $childStartInfo.Arguments = '-NoLogo -NoProfile -NonInteractive -Command "Start-Sleep -Seconds 300"'
            $childStartInfo.UseShellExecute = $false
            $childStartInfo.CreateNoWindow = $true
            $child = [System.Diagnostics.Process]::Start($childStartInfo)
            [Console]::Out.WriteLine("$PID")
            [Console]::Out.WriteLine("$($child.Id)")
            [Console]::Out.Flush()
            Start-Sleep -Seconds 300
            """;

        using var containment = WorkerProcessContainment.Create();
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-EncodedCommand");
        startInfo.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));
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
            // Allow both PowerShell processes to cold-start on loaded CI agents; startup speed is not under test.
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
