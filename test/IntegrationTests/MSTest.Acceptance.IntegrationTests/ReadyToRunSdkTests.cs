// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection.PortableExecutable;

using Microsoft.Testing.Platform.Acceptance.IntegrationTests;
using Microsoft.Testing.Platform.Acceptance.IntegrationTests.Helpers;

namespace MSTest.Acceptance.IntegrationTests;

[TestClass]
public sealed class ReadyToRunSdkTests : AcceptanceTestBase<NopAssetFixture>
{
    private const string AssetName = "MSTestReadyToRun";

    private const string SourceCode = """
#file MSTestReadyToRun.csproj
<Project Sdk="MSTest.Sdk/$MSTestVersion$">
  <PropertyGroup>
    <TargetFramework>$TargetFramework$</TargetFramework>
    <TestingExtensionsProfile>None</TestingExtensionsProfile>
  </PropertyGroup>
</Project>

#file UnitTest1.cs
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public class UnitTest1
{
    [TestMethod]
    public void ReadyToRunTest()
    {
    }
}
""";

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task EnableMSTestReadyToRun_PrecompilesPackageAssembliesOnBuildAndInvalidatesOnToolchainChange()
    {
        using TestAsset testAsset = await TestAsset.GenerateAssetAsync(
            AssetName,
            SourceCode
            .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion)
            .PatchCodeWithReplace("$TargetFramework$", TargetFrameworks.NetCurrent));

        string ilOutput = Path.Combine(testAsset.TargetAssetPath, "bin", "Release", TargetFrameworks.NetCurrent);
        string r2rOutput = Path.Combine(ilOutput, RuntimeInformation.RuntimeIdentifier);

        // Default: no ReadyToRun work and IL-only outputs.
        DotnetMuxerResult defaultBuild = await DotnetCli.RunAsync($"build -c Release {testAsset.TargetAssetPath}", cancellationToken: TestContext.CancellationToken);
        defaultBuild.AssertExitCodeIs(0);
        Assert.IsFalse(IsReadyToRun(Path.Combine(ilOutput, "Microsoft.Testing.Platform.dll")), "Default build should not precompile Microsoft.Testing.Platform.");
        Assert.IsFalse(IsReadyToRun(Path.Combine(ilOutput, "MSTest.TestFramework.dll")), "Default build should not precompile MSTest.TestFramework.");
        Assert.IsFalse(Directory.Exists(r2rOutput), $"Default build should not produce runtime-specific output '{r2rOutput}'.");

        // Opt-in: package assemblies are precompiled in the regular build output; the test assembly is not.
        await BuildReadyToRunAsync(testAsset);
        foreach (string packageAssembly in new[] { "Microsoft.Testing.Platform.dll", "MSTest.TestFramework.dll", "MSTest.TestAdapter.dll" })
        {
            Assert.IsTrue(IsReadyToRun(Path.Combine(r2rOutput, packageAssembly)), $"'{packageAssembly}' should be precompiled.");
        }

        Assert.IsFalse(IsReadyToRun(Path.Combine(r2rOutput, $"{AssetName}.dll")), "The test assembly should stay IL-only.");

        string intermediateImage = Directory.GetFiles(Path.Combine(testAsset.TargetAssetPath, "obj"), "Microsoft.Testing.Platform.dll", SearchOption.AllDirectories)
            .Single(path => Path.GetFileName(Path.GetDirectoryName(path)) == "R2R");
        string stampFile = Directory.GetFiles(Path.Combine(testAsset.TargetAssetPath, "obj"), $"{AssetName}.mstest.r2r.stamp", SearchOption.AllDirectories).Single();
        DateTime firstCompilation = File.GetLastWriteTimeUtc(intermediateImage);

        // An unchanged rebuild reuses the existing images and still leaves them in the output.
        await BuildReadyToRunAsync(testAsset);
        Assert.AreEqual(firstCompilation, File.GetLastWriteTimeUtc(intermediateImage), "An unchanged build should not recompile ReadyToRun images.");
        Assert.IsTrue(IsReadyToRun(Path.Combine(r2rOutput, "Microsoft.Testing.Platform.dll")));

        // A different toolchain identity (for example after an SDK update) discards and recompiles the images.
        File.WriteAllText(stampFile, "previous-toolchain");
        await BuildReadyToRunAsync(testAsset);
        Assert.IsGreaterThan(firstCompilation, File.GetLastWriteTimeUtc(intermediateImage), "A toolchain change should recompile ReadyToRun images.");
        Assert.AreNotEqual("previous-toolchain", File.ReadAllText(stampFile).Trim());
        Assert.IsTrue(IsReadyToRun(Path.Combine(r2rOutput, "Microsoft.Testing.Platform.dll")));

        var testHost = TestHost.LocateFrom(testAsset.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent, rid: RuntimeInformation.RuntimeIdentifier);
        TestHostResult testHostResult = await testHost.ExecuteAsync(cancellationToken: TestContext.CancellationToken);
        testHostResult.AssertExitCodeIs(0);
        testHostResult.AssertOutputContainsSummary(failed: 0, passed: 1, skipped: 0);
    }

    private async Task BuildReadyToRunAsync(TestAsset testAsset)
    {
        DotnetMuxerResult result = await DotnetCli.RunAsync(
            $"build -c Release {testAsset.TargetAssetPath} -p:EnableMSTestReadyToRun=true",
            cancellationToken: TestContext.CancellationToken);
        result.AssertExitCodeIs(0);
        result.AssertOutputDoesNotContain("EnableMSTestReadyToRun is set but ReadyToRun compilation was skipped");
    }

    private static bool IsReadyToRun(string assemblyPath)
    {
        using FileStream stream = File.OpenRead(assemblyPath);
        using var peReader = new PEReader(stream);
        return peReader.PEHeaders.CorHeader is { ManagedNativeHeaderDirectory.Size: > 0 };
    }
}
