// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

[TestClass]
public sealed class AcceptancePackageVersionTests : AcceptanceTestBase
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task PackageVersions_MatchEvaluatedCentralPackageVersions()
    {
        DotnetMuxerResult result = await DotnetCli.RunAsync(
            "msbuild Directory.Packages.props -getItem:PackageVersion",
            workingDirectory: Constants.Root,
            environmentVariables: new() { ["DOTNET_CLI_CONTEXT_VERBOSE"] = "false" },
            cancellationToken: TestContext.CancellationToken);

        using var evaluation = JsonDocument.Parse(result.StandardOutput);
        var versions = evaluation.RootElement.GetProperty("Items").GetProperty("PackageVersion")
            .EnumerateArray()
            .ToDictionary(
                package => package.GetProperty("Identity").GetString()!,
                package => package.GetProperty("Version").GetString(),
                StringComparer.Ordinal);

        Assert.AreEqual(versions["Microsoft.Extensions.Hosting"], MicrosoftExtensionsHostingVersion);
        Assert.AreEqual(versions["OpenTelemetry"], OpenTelemetryVersion);
    }

    [TestMethod]
    [DataRow("", "", false, DisplayName = "MTP does not opt in an unspecified application")]
    [DataRow("true", "true", true, DisplayName = "Explicit MTP opt-in is preserved")]
    [DataRow("false", "false", false, DisplayName = "Explicit MTP opt-out is preserved")]
    public async Task PlatformPackage_DoesNotSetApplicationPropertyOrLeakItToReferencingProject(
        string configuredValue, string expectedValue, bool expectedCapability)
    {
        string property = configuredValue.Length == 0
            ? string.Empty
            : $"<IsTestingPlatformApplication>{configuredValue}</IsTestingPlatformApplication>";
        using TestAsset asset = await TestAsset.GenerateAssetAsync(
            nameof(PlatformPackage_DoesNotSetApplicationPropertyOrLeakItToReferencingProject),
            """
            #file TestApp/TestApp.csproj
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>$TargetFramework$</TargetFrameworks>
                <OutputType>Exe</OutputType>
                $ApplicationProperty$
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Microsoft.Testing.Platform" Version="$PlatformVersion$" />
              </ItemGroup>
            </Project>
            #file Helper/Helper.csproj
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>$TargetFramework$</TargetFrameworks>
                <OutputType>Exe</OutputType>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../TestApp/TestApp.csproj" />
              </ItemGroup>
            </Project>
            """
            .PatchCodeWithReplace("$TargetFramework$", TargetFrameworks.NetCurrent)
            .PatchCodeWithReplace("$PlatformVersion$", MicrosoftTestingPlatformVersion)
            .PatchCodeWithReplace("$ApplicationProperty$", property));

        string helperProject = Path.Combine(asset.TargetAssetPath, "Helper", "Helper.csproj");
        string testProject = Path.Combine(asset.TargetAssetPath, "TestApp", "TestApp.csproj");
        await DotnetCli.RunAsync(
            $"restore \"{helperProject}\"",
            workingDirectory: asset.TargetAssetPath,
            cancellationToken: TestContext.CancellationToken);

        foreach (bool innerBuild in new[] { false, true })
        {
            await AssertEvaluationAsync(testProject, expectedValue, expectedCapability, innerBuild);
            await AssertEvaluationAsync(helperProject, string.Empty, false, innerBuild);
        }
    }

    private async Task AssertEvaluationAsync(string project, string expectedValue, bool expectedCapability, bool innerBuild)
    {
        string targetFramework = innerBuild ? $" -p:TargetFramework={TargetFrameworks.NetCurrent}" : string.Empty;
        DotnetMuxerResult result = await DotnetCli.RunAsync(
            $"msbuild \"{project}\" -getProperty:IsTestingPlatformApplication -getItem:ProjectCapability,AssemblyMetadata{targetFramework}",
            workingDirectory: Path.GetDirectoryName(project),
            environmentVariables: new() { ["DOTNET_CLI_CONTEXT_VERBOSE"] = "false" },
            cancellationToken: TestContext.CancellationToken);
        using var evaluation = JsonDocument.Parse(result.StandardOutput);
        Assert.AreEqual(expectedValue, evaluation.RootElement.GetProperty("Properties").GetProperty("IsTestingPlatformApplication").GetString());
        JsonElement items = evaluation.RootElement.GetProperty("Items");
        bool hasCapability = items.GetProperty("ProjectCapability").EnumerateArray()
            .Any(item => item.GetProperty("Identity").GetString() == "TestingPlatformServer");
        bool hasMetadata = items.GetProperty("AssemblyMetadata").EnumerateArray()
            .Any(item => item.GetProperty("Identity").GetString() == "Microsoft.Testing.Platform.Application");
        Assert.AreEqual(expectedCapability, hasCapability, project);
        Assert.AreEqual(expectedCapability && innerBuild, hasMetadata, project);
    }
}
