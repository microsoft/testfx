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
  <ItemGroup>
    <Compile Remove="Library/**" />
    <ProjectReference Include="Library/MSTestReadyToRunLibrary.csproj" />
  </ItemGroup>
</Project>

#file Library/MSTestReadyToRunLibrary.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>$TargetFramework$</TargetFramework>
  </PropertyGroup>
</Project>

#file Library/LibraryType.cs
public static class LibraryType
{
    public static int Value => 42;
}

#file UnitTest1.cs
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public class UnitTest1
{
    [TestMethod]
    public void ReadyToRunTest()
    {
        Assert.AreEqual(42, LibraryType.Value);
    }
}
""";

    private const string PackageSwitchAssetName = "MSTestReadyToRunPackageSwitch";
    private const string DependencyPackageId = "MSTestReadyToRun.Dependency";

    private const string DependencySourceCode = """
#file MSTestReadyToRun.Dependency.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>$TargetFramework$</TargetFramework>
    <IsPackable>true</IsPackable>
  </PropertyGroup>
</Project>

#file DependencyType.cs
public static class DependencyType
{
    public static int Value => 1;
}
""";

    private const string PackageSwitchSourceCode = """
#file MSTestReadyToRunPackageSwitch.csproj
<Project Sdk="MSTest.Sdk/$MSTestVersion$">
  <PropertyGroup>
    <TargetFramework>$TargetFramework$</TargetFramework>
    <TestingExtensionsProfile>None</TestingExtensionsProfile>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="MSTestReadyToRun.Dependency" Version="$(DependencyVersion)" />
  </ItemGroup>
</Project>

#file UnitTest1.cs
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public class UnitTest1
{
    [TestMethod]
    public void ReadyToRunTest()
    {
        Assert.AreEqual(1, DependencyType.Value);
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
        Assert.IsFalse(IsReadyToRun(Path.Combine(r2rOutput, "MSTestReadyToRunLibrary.dll")), "Project references should stay IL-only.");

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

    [TestMethod]
    public async Task EnableMSTestReadyToRun_RecompilesWhenSwitchingBetweenCachedPackageVersions()
    {
        using TestAsset dependency = await TestAsset.GenerateAssetAsync(
            DependencyPackageId,
            DependencySourceCode.PatchCodeWithReplace("$TargetFramework$", TargetFrameworks.NetCurrent));
        foreach (string version in new[] { "1.0.0", "2.0.0" })
        {
            DotnetMuxerResult pack = await DotnetCli.RunAsync(
                $"pack -c Release {dependency.TargetAssetPath} -p:Version={version} -o {Constants.ArtifactsTmpPackages}",
                cancellationToken: TestContext.CancellationToken);
            pack.AssertExitCodeIs(0);
        }

        using TestAsset testAsset = await TestAsset.GenerateAssetAsync(
            PackageSwitchAssetName,
            PackageSwitchSourceCode
            .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion)
            .PatchCodeWithReplace("$TargetFramework$", TargetFrameworks.NetCurrent));
        string dependencyOutput = Path.Combine(testAsset.TargetAssetPath, "bin", "Release", TargetFrameworks.NetCurrent, RuntimeInformation.RuntimeIdentifier, $"{DependencyPackageId}.dll");

        // Extract both versions into the package cache before any image exists, so the version 2.0.0
        // assembly is older than the version 1.0.0 image and a timestamp-only check would reuse it.
        DotnetMuxerResult restore = await DotnetCli.RunAsync(
            $"restore {testAsset.TargetAssetPath} -p:EnableMSTestReadyToRun=true -p:DependencyVersion=2.0.0",
            cancellationToken: TestContext.CancellationToken);
        restore.AssertExitCodeIs(0);

        await BuildReadyToRunAsync(testAsset, "-p:DependencyVersion=1.0.0");
        Assert.AreEqual(new Version(1, 0, 0, 0), AssemblyName.GetAssemblyName(dependencyOutput).Version);
        Assert.IsTrue(IsReadyToRun(dependencyOutput));

        await BuildReadyToRunAsync(testAsset, "-p:DependencyVersion=2.0.0");
        Assert.AreEqual(new Version(2, 0, 0, 0), AssemblyName.GetAssemblyName(dependencyOutput).Version, "Switching the package version should not reuse the previous version's ReadyToRun image.");
        Assert.IsTrue(IsReadyToRun(dependencyOutput));
    }

    private async Task BuildReadyToRunAsync(TestAsset testAsset, string additionalArguments = "")
    {
        DotnetMuxerResult result = await DotnetCli.RunAsync(
            $"build -c Release {testAsset.TargetAssetPath} -p:EnableMSTestReadyToRun=true {additionalArguments}",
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
