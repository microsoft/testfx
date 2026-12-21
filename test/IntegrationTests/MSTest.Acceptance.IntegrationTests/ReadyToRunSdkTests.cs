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
    private const string ScopeDependencyPackageId = "MSTestReadyToRun.ScopeDependency";
    private const string ScopeTransitiveDependencyPackageId = "MSTestReadyToRun.ScopeTransitiveDependency";
    private const string PublishDependencyPackageId = "MSTestReadyToRun.PublishDependency";

    private const string DependencySourceCode = """
#file $DependencyPackageId$.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>$TargetFramework$</TargetFramework>
    <IsPackable>true</IsPackable>
  </PropertyGroup>
$DependencyItems$
</Project>

#file DependencyType.cs
namespace $DependencyPackageId$;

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
    <PackageReference Include="$DependencyPackageId$" Version="$(DependencyVersion)" />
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
        Assert.AreEqual(1, global::$DependencyPackageId$.DependencyType.Value);
    }
}
""";

    // Assemblies of the packages that the default 'Core' scope precompiles; MSTestAdapter.PlatformServices ships inside MSTest.TestAdapter.
    private static readonly string[] CoreAssemblies =
    [
        .. new[] { "Microsoft.Testing.Platform.dll", "MSTest.TestFramework.dll", "MSTest.TestAdapter.dll", "MSTestAdapter.PlatformServices.dll" }
            .OrderBy(name => name, StringComparer.Ordinal),
    ];

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task EnableMSTestReadyToRun_PrecompilesPackageAssembliesOnBuildAndInvalidatesOnToolchainChange()
    {
        using TestAsset testAsset = await GenerateDefaultAssetAsync();

        string ilOutput = Path.Join(testAsset.TargetAssetPath, "bin", "Release", TargetFrameworks.NetCurrent);
        string r2rOutput = Path.Join(ilOutput, RuntimeInformation.RuntimeIdentifier);

        // Default: no ReadyToRun work and IL-only outputs.
        DotnetMuxerResult defaultBuild = await DotnetCli.RunAsync($"build -c Release {testAsset.TargetAssetPath}", cancellationToken: TestContext.CancellationToken);
        defaultBuild.AssertExitCodeIs(0);
        Assert.IsFalse(IsReadyToRun(Path.Join(ilOutput, "Microsoft.Testing.Platform.dll")), "Default build should not precompile Microsoft.Testing.Platform.");
        Assert.IsFalse(IsReadyToRun(Path.Join(ilOutput, "MSTest.TestFramework.dll")), "Default build should not precompile MSTest.TestFramework.");
        Assert.IsFalse(Directory.Exists(r2rOutput), $"Default build should not produce runtime-specific output '{r2rOutput}'.");

        // Opt-in: package assemblies are precompiled in the regular build output; the test assembly is not.
        await BuildReadyToRunAsync(testAsset);
        AssertOnlyMSTestAssembliesArePrecompiled(r2rOutput);

        Assert.IsFalse(IsReadyToRun(Path.Join(r2rOutput, $"{AssetName}.dll")), "The test assembly should stay IL-only.");
        Assert.IsFalse(IsReadyToRun(Path.Join(r2rOutput, "MSTestReadyToRunLibrary.dll")), "Project references should stay IL-only.");

        string intermediateImage = Directory.GetFiles(Path.Join(testAsset.TargetAssetPath, "obj"), "Microsoft.Testing.Platform.dll", SearchOption.AllDirectories)
            .Single(path => Path.GetFileName(Path.GetDirectoryName(path)) == "R2R");
        string stampFile = Directory.GetFiles(Path.Join(testAsset.TargetAssetPath, "obj"), $"{AssetName}.mstest.r2r.stamp", SearchOption.AllDirectories).Single();
        DateTime firstCompilation = File.GetLastWriteTimeUtc(intermediateImage);

        // An unchanged rebuild reuses the existing images and still leaves them in the output.
        await BuildReadyToRunAsync(testAsset);
        Assert.AreEqual(firstCompilation, File.GetLastWriteTimeUtc(intermediateImage), "An unchanged build should not recompile ReadyToRun images.");
        Assert.IsTrue(IsReadyToRun(Path.Join(r2rOutput, "Microsoft.Testing.Platform.dll")));

        // A different toolchain identity (for example after an SDK update) discards and recompiles the images.
        File.WriteAllText(stampFile, "previous-toolchain");
        await BuildReadyToRunAsync(testAsset);
        Assert.IsGreaterThan(firstCompilation, File.GetLastWriteTimeUtc(intermediateImage), "A toolchain change should recompile ReadyToRun images.");
        Assert.AreNotEqual("previous-toolchain", File.ReadAllText(stampFile).Trim());
        Assert.IsTrue(IsReadyToRun(Path.Join(r2rOutput, "Microsoft.Testing.Platform.dll")));

        var testHost = TestHost.LocateFrom(testAsset.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent, rid: RuntimeInformation.RuntimeIdentifier);
        TestHostResult testHostResult = await testHost.ExecuteAsync(cancellationToken: TestContext.CancellationToken);
        testHostResult.AssertExitCodeIs(0);
        testHostResult.AssertOutputContainsSummary(failed: 0, passed: 1, skipped: 0);
    }

    [TestMethod]
    public async Task EnableMSTestReadyToRun_PrecompilesOnlyMSTestAndPlatformAssembliesUnlessScopeIsAll()
    {
        await PackDependencyAsync(ScopeTransitiveDependencyPackageId, ["1.0.0"]);
        await PackDependencyAsync(ScopeDependencyPackageId, ["1.0.0"], ScopeTransitiveDependencyPackageId);
        using TestAsset testAsset = await GeneratePackageSwitchAssetAsync(ScopeDependencyPackageId);
        string output = Path.Join(testAsset.TargetAssetPath, "bin", "Release", TargetFrameworks.NetCurrent, RuntimeInformation.RuntimeIdentifier);
        string dependencyOutput = Path.Join(output, $"{ScopeDependencyPackageId}.dll");
        string transitiveDependencyOutput = Path.Join(output, $"{ScopeTransitiveDependencyPackageId}.dll");
        const string DependencyVersionArgument = "-p:DependencyVersion=1.0.0";

        // Default (Core): only MSTest and Microsoft.Testing.Platform are precompiled.
        await BuildReadyToRunAsync(testAsset, DependencyVersionArgument);
        AssertOnlyMSTestAssembliesArePrecompiled(output);
        Assert.IsFalse(IsReadyToRun(dependencyOutput), "The default scope should leave other package assemblies IL-only.");
        Assert.IsFalse(IsReadyToRun(transitiveDependencyOutput), "The default scope should leave transitive package assemblies IL-only.");
        string coreStamp = ReadStamp(testAsset);

        // All: every package assembly, including transitive ones, is precompiled, and the compiled set is recorded in the stamp.
        await BuildReadyToRunAsync(testAsset, $"{DependencyVersionArgument} -p:MSTestReadyToRunScope=All");
        string[] precompiled = GetPrecompiledAssemblies(output);
        foreach (string assembly in CoreAssemblies.Append(Path.GetFileName(dependencyOutput)).Append(Path.GetFileName(transitiveDependencyOutput)))
        {
            Assert.Contains(assembly, precompiled, $"The 'All' scope should precompile '{assembly}'.");
        }

        Assert.AreNotEqual(coreStamp, ReadStamp(testAsset), "Changing the scope changes the compiled set, so it should change the stamp.");

        var testHost = TestHost.LocateFrom(testAsset.TargetAssetPath, PackageSwitchAssetName, TargetFrameworks.NetCurrent, rid: RuntimeInformation.RuntimeIdentifier);
        TestHostResult testHostResult = await testHost.ExecuteAsync(cancellationToken: TestContext.CancellationToken);
        testHostResult.AssertExitCodeIs(0);
        testHostResult.AssertOutputContainsSummary(failed: 0, passed: 1, skipped: 0);

        // Going back to Core restores the IL assemblies and keeps the MSTest images.
        await BuildReadyToRunAsync(testAsset, DependencyVersionArgument);
        AssertOnlyMSTestAssembliesArePrecompiled(output);
        Assert.IsFalse(IsReadyToRun(dependencyOutput), "Switching back to the default scope should leave other package assemblies IL-only.");
        Assert.IsFalse(IsReadyToRun(transitiveDependencyOutput), "Switching back to the default scope should leave transitive package assemblies IL-only.");
        Assert.AreEqual(coreStamp, ReadStamp(testAsset), "The same scope and packages should produce the same stamp.");
    }

    [TestMethod]
    public async Task EnableMSTestReadyToRun_PublishIgnoresTheScopeAndPrecompilesEveryAssembly()
    {
        await PackDependencyAsync(PublishDependencyPackageId, ["1.0.0"]);
        using TestAsset testAsset = await GeneratePackageSwitchAssetAsync(PublishDependencyPackageId);
        string publishOutput = Path.Join(testAsset.TargetAssetPath, "bin", "Release", TargetFrameworks.NetCurrent, RuntimeInformation.RuntimeIdentifier, "publish");

        // 'dotnet publish' uses the SDK's own ReadyToRun step, so the build-time scope, even an invalid one, does not apply.
        DotnetMuxerResult publish = await DotnetCli.RunAsync(
            $"publish -c Release {testAsset.TargetAssetPath} -p:EnableMSTestReadyToRun=true -p:MSTestReadyToRunScope=Everything -p:DependencyVersion=1.0.0",
            failIfReturnValueIsNotZero: false,
            cancellationToken: TestContext.CancellationToken);
        publish.AssertExitCodeIs(0);

        foreach (string assembly in CoreAssemblies.Append($"{PublishDependencyPackageId}.dll").Append($"{PackageSwitchAssetName}.dll"))
        {
            Assert.IsTrue(IsReadyToRun(Path.Join(publishOutput, assembly)), $"'dotnet publish' should precompile '{assembly}'.");
        }
    }

    [TestMethod]
    public async Task EnableMSTestReadyToRun_FailsTheBuildWhenScopeIsNotCoreOrAll()
    {
        using TestAsset testAsset = await GenerateDefaultAssetAsync();

        DotnetMuxerResult invalidScope = await DotnetCli.RunAsync(
            $"build -c Release {testAsset.TargetAssetPath} -p:EnableMSTestReadyToRun=true -p:MSTestReadyToRunScope=Everything",
            failIfReturnValueIsNotZero: false,
            cancellationToken: TestContext.CancellationToken);
        invalidScope.AssertExitCodeIs(1);
        invalidScope.AssertOutputContains("MSTestReadyToRunScope must be 'Core' or 'All', but is 'Everything'.");
    }

    [TestMethod]
    public async Task EnableMSTestReadyToRun_CompilesOneImagePerAssemblyWhenCompositeIsRequested()
    {
        using TestAsset testAsset = await GenerateDefaultAssetAsync();
        string output = Path.Join(testAsset.TargetAssetPath, "bin", "Release", TargetFrameworks.NetCurrent, RuntimeInformation.RuntimeIdentifier);

        // In composite mode the SDK ignores the scope's exclusions (and fails with the Core ones), so the build turns it off.
        await BuildReadyToRunAsync(testAsset, "-p:SelfContained=true -p:PublishReadyToRunComposite=true");

        // A self-contained output also contains framework assemblies that are ReadyToRun already, so compare the compiled images instead.
        string[] compiledImages = Directory.GetFiles(Path.Join(testAsset.TargetAssetPath, "obj"), "*.dll", SearchOption.AllDirectories)
            .Where(path => Path.GetFileName(Path.GetDirectoryName(path)) == "R2R")
            .Select(path => Path.GetFileName(path))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.AreEqual(string.Join(", ", CoreAssemblies), string.Join(", ", compiledImages), "The build should compile one image per MSTest and Microsoft.Testing.Platform assembly.");
        Assert.IsEmpty(Directory.GetFiles(output, "*.r2r.dll"), "The build should not produce a composite image.");
        Assert.IsTrue(IsReadyToRun(Path.Join(output, "Microsoft.Testing.Platform.dll")));
        Assert.IsFalse(IsReadyToRun(Path.Join(output, $"{AssetName}.dll")), "The test assembly should stay IL-only.");
    }

    [TestMethod]
    public async Task EnableMSTestReadyToRun_RecompilesWhenSwitchingBetweenCachedPackageVersions()
    {
        await PackDependencyAsync(DependencyPackageId, ["1.0.0", "2.0.0"]);
        using TestAsset testAsset = await GeneratePackageSwitchAssetAsync(DependencyPackageId);
        string dependencyOutput = Path.Join(testAsset.TargetAssetPath, "bin", "Release", TargetFrameworks.NetCurrent, RuntimeInformation.RuntimeIdentifier, $"{DependencyPackageId}.dll");

        // Extract both versions into the package cache before any image exists, so the version 2.0.0
        // assembly is older than the version 1.0.0 image and a timestamp-only check would reuse it.
        DotnetMuxerResult restore = await DotnetCli.RunAsync(
            $"restore {testAsset.TargetAssetPath} -p:EnableMSTestReadyToRun=true -p:DependencyVersion=2.0.0",
            cancellationToken: TestContext.CancellationToken);
        restore.AssertExitCodeIs(0);

        // The dependency is only precompiled with the 'All' scope.
        await BuildReadyToRunAsync(testAsset, "-p:DependencyVersion=1.0.0 -p:MSTestReadyToRunScope=All");
        Assert.AreEqual(new Version(1, 0, 0, 0), AssemblyName.GetAssemblyName(dependencyOutput).Version);
        Assert.IsTrue(IsReadyToRun(dependencyOutput));

        await BuildReadyToRunAsync(testAsset, "-p:DependencyVersion=2.0.0 -p:MSTestReadyToRunScope=All");
        Assert.AreEqual(new Version(2, 0, 0, 0), AssemblyName.GetAssemblyName(dependencyOutput).Version, "Switching the package version should not reuse the previous version's ReadyToRun image.");
        Assert.IsTrue(IsReadyToRun(dependencyOutput));
    }

    private async Task PackDependencyAsync(string packageId, string[] versions, string? dependsOnPackageId = null)
    {
        string dependencyItems = dependsOnPackageId is null
            ? string.Empty
            : $"""
              <ItemGroup>
                <PackageReference Include="{dependsOnPackageId}" Version="1.0.0" />
              </ItemGroup>
            """;
        using TestAsset dependency = await TestAsset.GenerateAssetAsync(
            packageId,
            DependencySourceCode
            .PatchCodeWithReplace("$DependencyPackageId$", packageId)
            .PatchCodeWithReplace("$DependencyItems$", dependencyItems)
            .PatchCodeWithReplace("$TargetFramework$", TargetFrameworks.NetCurrent));
        foreach (string version in versions)
        {
            DotnetMuxerResult pack = await DotnetCli.RunAsync(
                $"pack -c Release {dependency.TargetAssetPath} -p:Version={version} -o {Constants.ArtifactsTmpPackages}",
                cancellationToken: TestContext.CancellationToken);
            pack.AssertExitCodeIs(0);
        }
    }

    private static Task<TestAsset> GenerateDefaultAssetAsync()
        => TestAsset.GenerateAssetAsync(
            AssetName,
            SourceCode
            .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion)
            .PatchCodeWithReplace("$TargetFramework$", TargetFrameworks.NetCurrent));

    private static Task<TestAsset> GeneratePackageSwitchAssetAsync(string dependencyPackageId)
        => TestAsset.GenerateAssetAsync(
            PackageSwitchAssetName,
            PackageSwitchSourceCode
            .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion)
            .PatchCodeWithReplace("$DependencyPackageId$", dependencyPackageId)
            .PatchCodeWithReplace("$TargetFramework$", TargetFrameworks.NetCurrent));

    private static string ReadStamp(TestAsset testAsset)
        => File.ReadAllText(Directory.GetFiles(Path.Join(testAsset.TargetAssetPath, "obj"), $"{PackageSwitchAssetName}.mstest.r2r.stamp", SearchOption.AllDirectories).Single()).Trim();

    private static string[] GetPrecompiledAssemblies(string output)
        => Directory.GetFiles(output, "*.dll", SearchOption.TopDirectoryOnly)
            .Where(IsReadyToRun)
            .Select(path => Path.GetFileName(path))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

    // Comparing the whole set catches a scope that compiles more than the MSTest and Microsoft.Testing.Platform packages.
    private static void AssertOnlyMSTestAssembliesArePrecompiled(string output)
        => Assert.AreEqual(
            string.Join(", ", CoreAssemblies),
            string.Join(", ", GetPrecompiledAssemblies(output)),
            "Only the MSTest and Microsoft.Testing.Platform package assemblies should be precompiled.");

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
