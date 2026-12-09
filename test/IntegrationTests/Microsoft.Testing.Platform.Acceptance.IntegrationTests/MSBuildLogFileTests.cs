// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

[TestClass]
public sealed class MSBuildLogFileTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, true)]
    [DataRow(true, false)]
    public async Task InvokeTestingPlatform_RepeatedRunsPreserveLogsInResultsDirectory(bool customResultsDirectory, bool testSucceeded)
    {
        string version = AcceptanceTestBase.MicrosoftTestingPlatformVersion;
        using TestAsset testAsset = await TestAsset.GenerateAssetAsync(
            "MSBuildLogs",
            MSBuildTests_Test.SourceCode
                .PatchCodeWithReplace("$PlatformTarget$", "<PlatformTarget>x64</PlatformTarget>")
                .PatchCodeWithReplace("$TargetFrameworks$", $"<TargetFramework>{TargetFrameworks.NetCurrent}</TargetFramework>")
                .PatchCodeWithReplace("$AssertValue$", testSucceeded.ToString().ToLowerInvariant())
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", version));
        string resultsDirectory = customResultsDirectory
            ? Path.Combine(testAsset.TargetAssetPath, "custom results")
            : Path.Combine(testAsset.TargetAssetPath, "bin", "Release", TargetFrameworks.NetCurrent, "TestResults");
        string arguments = customResultsDirectory
            ? $"-p:TestingPlatformCommandLineArguments=\"--results-directory %22{resultsDirectory}%22\""
            : string.Empty;
        string previousLog = Path.Combine(resultsDirectory, $"MSBuild Tests_{TargetFrameworks.NetCurrent}_x64.log");

        DotnetMuxerResult first = await DotnetCli.RunAsync(
            $"build -t:Test -c Release {arguments} \"{testAsset.TargetAssetPath}\"",
            workingDirectory: testAsset.TargetAssetPath,
            failIfReturnValueIsNotZero: false,
            useMultithreadedMSBuild: false,
            cancellationToken: TestContext.CancellationToken);

        string summary = testSucceeded
            ? "Passed! - Failed: 0, Passed: 2, Skipped: 0, Total: 2"
            : "Failed! - Failed: 1, Passed: 1, Skipped: 0, Total: 2";
        Assert.AreEqual(testSucceeded ? 0 : 1, first.ExitCode, first.ToString());
        first.AssertOutputContains(summary);
        AssertRestoredTaskMatchesPackage(testAsset.TargetAssetPath, version);
        Assert.IsTrue(File.Exists(previousLog), previousLog);
        byte[] previousContents = File.ReadAllBytes(previousLog);
        Assert.IsNotEmpty(previousContents);

        DotnetMuxerResult second = await DotnetCli.RunAsync(
            $"build -t:Test --no-restore -c Release {arguments} \"{testAsset.TargetAssetPath}\"",
            workingDirectory: testAsset.TargetAssetPath,
            failIfReturnValueIsNotZero: false,
            useMultithreadedMSBuild: false,
            cancellationToken: TestContext.CancellationToken);

        Assert.AreEqual(testSucceeded ? 0 : 1, second.ExitCode, second.ToString());
        second.AssertOutputContains(summary);
        Assert.AreSequenceEqual(previousContents, File.ReadAllBytes(previousLog));
        string newLog = Assert.ContainsSingle(Directory.GetFiles(resultsDirectory, $"MSBuild Tests_{TargetFrameworks.NetCurrent}_x64_*.log"));
        Assert.Contains("[env] MTP_ENV_SIMPLE=", File.ReadAllText(newLog));
    }

    private void AssertRestoredTaskMatchesPackage(string assetPath, string version)
    {
        string assetsPath = Path.Combine(assetPath, "obj", "project.assets.json");
        using var assets = JsonDocument.Parse(File.ReadAllText(assetsPath));
        JsonElement package = assets.RootElement.GetProperty("libraries").GetProperty($"Microsoft.Testing.Platform.MSBuild/{version}");
        string packagePath = package.GetProperty("path").GetString()!.Replace('/', Path.DirectorySeparatorChar);
        string[] candidateTaskPaths = assets.RootElement.GetProperty("packageFolders").EnumerateObject()
            .Select(folder => Path.Combine(folder.Name, packagePath, "_MSBuildTasks", "netstandard2.0", "Microsoft.Testing.Platform.MSBuild.dll"))
            .ToArray();
        string? taskPath = candidateTaskPaths.FirstOrDefault(File.Exists);
        Assert.IsNotNull(taskPath, $"Restored MSBuild task not found in: {string.Join(", ", candidateTaskPaths)}");
        string packageFile = Path.Combine(Constants.ArtifactsPackagesShipping, $"Microsoft.Testing.Platform.MSBuild.{version}.nupkg");
        using ZipArchive archive = ZipFile.OpenRead(packageFile);
        ZipArchiveEntry? entry = archive.GetEntry("_MSBuildTasks/netstandard2.0/Microsoft.Testing.Platform.MSBuild.dll");
        Assert.IsNotNull(entry);
        using Stream packedTask = entry.Open();
        using FileStream restoredTask = File.OpenRead(taskPath);
        byte[] restoredHash = SHA256.HashData(restoredTask);

        Assert.AreSequenceEqual(SHA256.HashData(packedTask), restoredHash);
        TestContext.WriteLine($"Consumer assets: {assetsPath}");
        TestContext.WriteLine($"Restored netstandard task: {taskPath}");
        TestContext.WriteLine($"Task SHA256: {Convert.ToHexString(restoredHash)}");
        string retainedAssetsPath = Path.Combine(TestContext.TestTempDirectory!, "project.assets.json");
        File.Copy(assetsPath, retainedAssetsPath);
        TestContext.AddResultFile(retainedAssetsPath);
    }
}
