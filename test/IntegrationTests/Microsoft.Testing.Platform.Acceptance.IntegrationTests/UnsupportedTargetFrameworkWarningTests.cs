// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

[TestClass]
public sealed class UnsupportedTargetFrameworkWarningTests : AcceptanceTestBase<NopAssetFixture>
{
    private const string AssetName = "UnsupportedTargetFrameworkWarning";
    private const string WarningPrefix = "Microsoft.Testing.Platform does not support the target framework";

    private const string Sources = """
        #file ClassLib/ClassLib.csproj
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>$TargetFramework$</TargetFramework>
            <OutputType>Library</OutputType>
            <CheckEolTargetFramework>false</CheckEolTargetFramework>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.Testing.Platform" Version="$MicrosoftTestingPlatformVersion$" />
          </ItemGroup>
        </Project>

        #file ClassLib/Class1.cs
        public static class Class1
        {
            public static string M() => typeof(Microsoft.Testing.Platform.Builder.TestApplication).FullName;
        }
        """;

    [TestMethod]
    [DataRow("net8.0")]
    [DataRow("net9.0")]
    public async Task Build_WhenTargetFrameworkIsBelowNet10_Warns(string targetFramework)
    {
        DotnetMuxerResult result = await BuildAsync(targetFramework, extraArgs: string.Empty);

        result.AssertExitCodeIs(0);
        result.AssertOutputContains("ClassLib -> ");
        result.AssertOutputContains($"warning : {WarningPrefix} '{targetFramework}' and has not been tested with it.");
        result.AssertOutputContains("<SuppressTfmSupportBuildWarnings>true</SuppressTfmSupportBuildWarnings>");

        // The console logger repeats warnings in its summary; the summary count proves it is raised only once.
        result.AssertOutputMatchesRegex(@"\b1 Warning\(s\)");
    }

    [TestMethod]
    public async Task Build_WhenTargetFrameworkIsBelowNet10AndWarningIsSuppressed_DoesNotWarn()
    {
        DotnetMuxerResult result = await BuildAsync("net8.0", extraArgs: "-p:SuppressTfmSupportBuildWarnings=true");

        AssertBuiltWithoutWarning(result);
    }

    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows, IgnoreMessage = ".NET Framework requires Windows.")]
    public async Task Build_WhenTargetFrameworkIsNetFramework_DoesNotWarn()
        => await AssertNoWarningAsync(TargetFrameworks.NetFramework[0]);

    [TestMethod]
    public async Task Build_WhenTargetFrameworkIsNetCurrent_DoesNotWarn()
        => await AssertNoWarningAsync(TargetFrameworks.NetCurrent);

    public TestContext TestContext { get; set; } = null!;

    private static void AssertBuiltWithoutWarning(DotnetMuxerResult result)
    {
        result.AssertExitCodeIs(0);
        result.AssertOutputContains("ClassLib -> ");
        result.AssertOutputDoesNotContain(WarningPrefix);
        result.AssertOutputMatchesRegex(@"\b0 Warning\(s\)");
    }

    private async Task AssertNoWarningAsync(string targetFramework)
        => AssertBuiltWithoutWarning(await BuildAsync(targetFramework, extraArgs: string.Empty));

    private async Task<DotnetMuxerResult> BuildAsync(string targetFramework, string extraArgs)
    {
        string patchedSources = Sources
            .PatchCodeWithReplace("$TargetFramework$", targetFramework)
            .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion);

        using TestAsset testAsset = await TestAsset.GenerateAssetAsync($"{AssetName}-{targetFramework}-{extraArgs.Length}", patchedSources);

        // Warnings must stay warnings so the test can observe them in the build output.
        return await DotnetCli.RunAsync(
            $"build \"{Path.Combine(testAsset.TargetAssetPath, "ClassLib")}\" -c {Constants.BuildConfiguration} {extraArgs}",
            warnAsError: false,
            cancellationToken: TestContext.CancellationToken);
    }
}
