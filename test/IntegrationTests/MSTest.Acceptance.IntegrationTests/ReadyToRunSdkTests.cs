// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection.Metadata;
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
    <AssemblyName Condition="'$(TestAssemblyName)' != ''">$(TestAssemblyName)</AssemblyName>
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

    // Its assembly has the exact name that a composite publish would use for this test app's composite image.
    private const string ScopeTransitiveDependencyPackageId = PackageSwitchAssetName + ".r2r";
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

        // An unchanged build reuses the package image even though its name matches the app's composite image.
        string transitiveDependencyImage = Directory.GetFiles(Path.Join(testAsset.TargetAssetPath, "obj"), Path.GetFileName(transitiveDependencyOutput), SearchOption.AllDirectories)
            .Single(path => Path.GetFileName(Path.GetDirectoryName(path)) == "R2R");
        DateTime allCompilation = File.GetLastWriteTimeUtc(transitiveDependencyImage);
        await BuildReadyToRunAsync(testAsset, $"{DependencyVersionArgument} -p:MSTestReadyToRunScope=All");
        Assert.AreEqual(allCompilation, File.GetLastWriteTimeUtc(transitiveDependencyImage), "An unchanged build should not recompile ReadyToRun images.");
        Assert.IsTrue(IsReadyToRun(transitiveDependencyOutput));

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
    [DataRow(false)]
    [DataRow(true)]
    public async Task EnableMSTestReadyToRun_CompilesOneImagePerAssemblyWhenCompositeIsRequested(bool renameAssembly)
    {
        using TestAsset testAsset = await GenerateDefaultAssetAsync();
        string output = Path.Join(testAsset.TargetAssetPath, "bin", "Release", TargetFrameworks.NetCurrent, RuntimeInformation.RuntimeIdentifier);
        const string CompositeArguments = "-p:SelfContained=true -p:PublishReadyToRunComposite=true";

        // In composite mode the SDK ignores the scope's exclusions (and fails with the Core ones), so the build turns it off.
        await BuildReadyToRunAsync(testAsset, CompositeArguments);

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

        // A composite publish writes component stubs, which only work next to its composite image, to the same intermediate folder.
        // The .NET 10 SDK only compares timestamps there; restoring the build's compiler-arguments cache, which newer SDKs
        // use to detect the switch, reproduces that on the repository SDK.
        string argumentsCache = Directory.GetFiles(Path.Join(testAsset.TargetAssetPath, "obj"), $"{AssetName}.ReadyToRunCompilerArguments.cache", SearchOption.AllDirectories).Single();
        byte[] buildArguments = File.ReadAllBytes(argumentsCache);
        DateTime buildArgumentsTime = File.GetLastWriteTimeUtc(argumentsCache);

        DotnetMuxerResult publish = await DotnetCli.RunAsync(
            $"publish -c Release {testAsset.TargetAssetPath} --no-build -p:EnableMSTestReadyToRun=true {CompositeArguments}",
            cancellationToken: TestContext.CancellationToken);
        publish.AssertExitCodeIs(0);
        Assert.IsTrue(IsCompositeComponent(Path.Join(output, "publish", "Microsoft.Testing.Platform.dll")), "The publish should compile a composite image.");

        string intermediateImages = Path.Join(Path.GetDirectoryName(argumentsCache), "R2R");
        Assert.IsTrue(IsCompositeComponent(Path.Join(intermediateImages, "Microsoft.Testing.Platform.dll")), "The publish should leave a component in the build cache.");

        // The stubs that matter are in the intermediate folder; removing the publish output leaves one test host to locate.
        Directory.Delete(Path.Join(output, "publish"), recursive: true);
        File.WriteAllBytes(argumentsCache, buildArguments);
        File.SetLastWriteTimeUtc(argumentsCache, buildArgumentsTime);
        string buildAssemblyName = renameAssembly ? "RenamedReadyToRunTests" : AssetName;

        await BuildReadyToRunAsync(testAsset, $"{CompositeArguments} -p:TestAssemblyName={buildAssemblyName}");

        // Checking the intermediate images proves that they were recompiled, not only that the output was not overwritten.
        foreach (string assembly in CoreAssemblies)
        {
            foreach (string image in new[] { Path.Join(intermediateImages, assembly), Path.Join(output, assembly) })
            {
                Assert.IsTrue(IsReadyToRun(image), $"The build after a composite publish should produce a ReadyToRun '{image}'.");
                Assert.IsFalse(IsCompositeComponent(image), $"The build after a composite publish should recompile '{image}' instead of reusing its composite component.");
            }
        }

        Assert.IsFalse(File.Exists(Path.Join(intermediateImages, $"{AssetName}.r2r.dll")), "The build after a composite publish should discard the composite image.");

        var testHost = TestHost.LocateFrom(testAsset.TargetAssetPath, buildAssemblyName, TargetFrameworks.NetCurrent, rid: RuntimeInformation.RuntimeIdentifier);
        TestHostResult testHostResult = await testHost.ExecuteAsync(cancellationToken: TestContext.CancellationToken);
        testHostResult.AssertExitCodeIs(0);
        testHostResult.AssertOutputContainsSummary(failed: 0, passed: 1, skipped: 0);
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

    // READYTORUN_HEADER: Signature, MajorVersion, MinorVersion, Flags; READYTORUN_FLAG_COMPONENT (0x20) marks a stub whose code is in a composite image.
    private static bool IsCompositeComponent(string assemblyPath)
    {
        const uint ReadyToRunSignature = 0x00525452;
        const uint ReadyToRunFlagComponent = 0x20;

        using FileStream stream = File.OpenRead(assemblyPath);
        using var peReader = new PEReader(stream);
        if (peReader.PEHeaders.CorHeader is not { ManagedNativeHeaderDirectory: { Size: > 0 } header })
        {
            return false;
        }

        BlobReader reader = peReader.GetSectionData(header.RelativeVirtualAddress).GetReader();
        Assert.AreEqual(ReadyToRunSignature, reader.ReadUInt32(), $"'{assemblyPath}' should have a ReadyToRun header.");
        reader.Offset += 2 * sizeof(ushort);
        return (reader.ReadUInt32() & ReadyToRunFlagComponent) != 0;
    }
}
