// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

[TestClass]
public sealed class BrowserWorkerContainmentAcceptanceTests : AcceptanceTestBase<NopAssetFixture>
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    [DataRow("forced-cleanup")]
    [DataRow("parent-loss")]
    [DataRow("prior-driver-loss")]
    [DataRow("normal-completion")]
    [DataRow("worker-loss")]
    public async Task BrowserPackage_LinuxWorkerContainmentTerminatesOwnedChromium(string scenario)
    {
        string browser = BrowserPackageExecutionTests.RequireBrowser();
        string root = RootFinder.Find();
        var startInfo = new ProcessStartInfo("/usr/bin/python3")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add(Path.Combine(
            root, "test", "IntegrationTests", "Microsoft.Testing.Platform.Acceptance.IntegrationTests",
            "Helpers", "BrowserContainment.py"));
        startInfo.ArgumentList.Add("--package");
        startInfo.ArgumentList.Add(BrowserPackageExecutionTests.GetBrowserPackagePath());
        startInfo.ArgumentList.Add("--dotnet");
        startInfo.ArgumentList.Add(Path.Combine(root, ".dotnet", "dotnet"));
        startInfo.ArgumentList.Add("--browser");
        startInfo.ArgumentList.Add(browser);
        startInfo.ArgumentList.Add("--scenario");
        startInfo.ArgumentList.Add(scenario);
        startInfo.ArgumentList.Add("--monitor-parent");
        using Process probe = Process.Start(startInfo)
            ?? throw new AssertFailedException("The browser containment fixture did not start.");
        Task<string> stdout = probe.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task<string> stderr = probe.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await probe.StandardInput.WriteLineAsync("start".AsMemory(), CancellationToken.None);
            await probe.StandardInput.FlushAsync(CancellationToken.None);
            await probe.WaitForExitAsync(TestContext.CancellationToken)
                .WaitAsync(TimeSpan.FromMinutes(3), TestContext.CancellationToken);
            string output = await stdout;
            string error = await stderr;
            TestContext.WriteLine(output);
            Assert.AreEqual(0, probe.ExitCode, output + error);
        }
        finally
        {
            if (!probe.HasExited)
            {
                probe.StandardInput.Close();
            }

            await probe.WaitForExitAsync(CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(45), CancellationToken.None);
            await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None);
        }
    }
}
