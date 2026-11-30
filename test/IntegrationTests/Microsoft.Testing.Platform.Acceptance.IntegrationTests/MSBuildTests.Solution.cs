// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

// InvokeTestingPlatformTask does not yet preserve its terminal summary and artifacts in -mt's
// out-of-process TaskHost, so tests that exercise the MSBuild Test target must opt out.
[TestClass]
public class MSBuildTests_Solution : AcceptanceTestBase<NopAssetFixture>
{
    private const string AssetName = "MSTestProject";

    [TestMethod]
    public async Task DotnetCli_BinlogsHaveGloballyUniqueNames()
    {
        using TestAsset testAsset = await TestAsset.GenerateAssetAsync(
            nameof(DotnetCli_BinlogsHaveGloballyUniqueNames),
            """
            #file Binlog.proj
            <Project>
              <Target Name="Build" />
            </Project>
            """);
        const string BinlogBaseName = "SharedAcrossProcesses";
        string command = $"msbuild \"{Path.Combine(testAsset.TargetAssetPath, "Binlog.proj")}\"";
        DotnetMuxerResult[] results = await Task.WhenAll(
            DotnetCli.RunAsync(command, callerMemberName: BinlogBaseName, cancellationToken: TestContext.CancellationToken),
            DotnetCli.RunAsync(command, callerMemberName: BinlogBaseName, cancellationToken: TestContext.CancellationToken));

        foreach (DotnetMuxerResult result in results)
        {
            result.AssertExitCodeIs(0);
            Assert.IsNotNull(result.BinlogPath);
            Assert.IsTrue(File.Exists(result.BinlogPath));
            string fileName = Path.GetFileNameWithoutExtension(result.BinlogPath);
            Assert.StartsWith(BinlogBaseName + "-", fileName);
            Assert.IsTrue(
                Guid.TryParseExact(fileName[(BinlogBaseName.Length + 1)..], "N", out _),
                "A process-local counter cannot distinguish concurrent collection batches.");
        }

        Assert.AreNotEqual(results[0].BinlogPath, results[1].BinlogPath);
    }

    [TestMethod]
    [DataRow(null, "0")]
    [DataRow("false", "false")]
    public async Task DotnetCli_MSBuildServer_DefaultsToDisabledAndPreservesExplicitSettings(string? serverSetting, string expectedSetting)
    {
        using TestAsset testAsset = await TestAsset.GenerateAssetAsync(
            nameof(DotnetCli_MSBuildServer_DefaultsToDisabledAndPreservesExplicitSettings),
            """
            #file MSBuildServer.proj
            <Project>
              <Target Name="CheckServerSetting">
                <Error Condition="'$(MSBUILDUSESERVER)' != '$(ExpectedServerSetting)'" Text="Unexpected MSBuild server setting: '$(MSBUILDUSESERVER)'." />
                <Message Importance="high" Text="MSBuild server setting: $(MSBUILDUSESERVER)" />
              </Target>
            </Project>
            """);
        Dictionary<string, string?> environmentVariables = [];
        if (serverSetting is not null)
        {
            environmentVariables["MSBUILDUSESERVER"] = serverSetting;
        }

        DotnetMuxerResult result = await DotnetCli.RunAsync(
            $"msbuild \"{Path.Combine(testAsset.TargetAssetPath, "MSBuildServer.proj")}\" -t:CheckServerSetting -p:ExpectedServerSetting={expectedSetting}",
            environmentVariables: environmentVariables,
            cancellationToken: TestContext.CancellationToken);

        result.AssertExitCodeIs(0);
        result.AssertOutputContains($"MSBuild server setting: {expectedSetting}");
    }

    [DynamicData(nameof(GetBuildMatrixSingleAndMultiTfmBuildConfiguration))]
    [TestMethod]
    public async Task MSBuildTests_UseMSBuildTestInfrastructure_Should_Run_Solution_Tests(string singleTfmOrMultiTfm, BuildConfiguration _, bool isMultiTfm)
    {
        using TestAsset generator = await TestAsset.GenerateAssetAsync(
            AssetName,
            SourceCode
            .PatchCodeWithReplace("$TargetFrameworks$", isMultiTfm ? $"<TargetFrameworks>{singleTfmOrMultiTfm}</TargetFrameworks>" : $"<TargetFramework>{singleTfmOrMultiTfm}</TargetFramework>")
            .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion));

        string projectContent = File.ReadAllText(Directory.GetFiles(generator.TargetAssetPath, "MSBuildTests.csproj", SearchOption.AllDirectories).Single());
        string programSourceContent = File.ReadAllText(Directory.GetFiles(generator.TargetAssetPath, "Program.cs", SearchOption.AllDirectories).Single());
        string nugetConfigContent = File.ReadAllText(Directory.GetFiles(generator.TargetAssetPath, "NuGet.config", SearchOption.AllDirectories).Single());

        // Create a solution with 3 projects
        using TempDirectory tempDirectory = new();
        string solutionFolder = Path.Combine(tempDirectory.Path, "Solution");
        VSSolution solution = new(solutionFolder, "MSTestSolution");
        string nugetFile = solution.AddOrUpdateFileContent("Nuget.config", nugetConfigContent);
        solution.AddOrUpdateFileContent("global.json", """
            {
              "test": {
                "runner": "VSTest"
              }
            }
            """);
        for (int i = 0; i < 3; i++)
        {
            CSharpProject project = solution.CreateCSharpProject($"TestProject{i}", isMultiTfm ? singleTfmOrMultiTfm.Split(';') : [singleTfmOrMultiTfm]);
            File.WriteAllText(project.ProjectFile, projectContent);
            project.AddOrUpdateFileContent("Program.cs", programSourceContent.PatchCodeWithReplace("$ProjectName$", $"TestProject{i}"));

            CSharpProject project2 = solution.CreateCSharpProject($"Project{i}", isMultiTfm ? singleTfmOrMultiTfm.Split(';') : [singleTfmOrMultiTfm]);
            project.AddProjectReference(project2.ProjectFile);
        }

        // Build the solution
        DotnetMuxerResult restoreResult = await DotnetCli.RunAsync($"restore {solution.SolutionFile} --configfile {nugetFile}", cancellationToken: TestContext.CancellationToken);
        restoreResult.AssertOutputDoesNotContain("An approximate best match of");
        DotnetMuxerResult testResult = await DotnetCli.RunAsync($"build --no-restore -t:Test -p:UseMSBuildTestInfrastructure=true {solution.SolutionFile}", workingDirectory: solution.FolderPath, useMultithreadedMSBuild: false, cancellationToken: TestContext.CancellationToken);

        if (isMultiTfm)
        {
            foreach (string tfm in singleTfmOrMultiTfm.Split(';'))
            {
                testResult.AssertOutputMatchesRegex($@"Tests succeeded: '.*TestProject0\..*' \[{tfm}\|x64\]");
                testResult.AssertOutputMatchesRegex($@"Tests succeeded: '.*TestProject1\..*' \[{tfm}\|x64\]");
                testResult.AssertOutputMatchesRegex($@"Tests succeeded: '.*TestProject2\..*' \[{tfm}\|x64\]");
            }
        }
        else
        {
            testResult.AssertOutputMatchesRegex($@"Tests succeeded: '.*TestProject0\..*' \[{singleTfmOrMultiTfm}\|x64\]");
            testResult.AssertOutputMatchesRegex($@"Tests succeeded: '.*TestProject1\..*' \[{singleTfmOrMultiTfm}\|x64\]");
            testResult.AssertOutputMatchesRegex($@"Tests succeeded: '.*TestProject2\..*' \[{singleTfmOrMultiTfm}\|x64\]");
        }
    }

    private const string SourceCode = """
#file MSBuildTests.csproj
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        $TargetFrameworks$
        <ImplicitUsings>enable</ImplicitUsings>
        <Nullable>enable</Nullable>
        <OutputType>Exe</OutputType>
        <UseAppHost>true</UseAppHost>
        <LangVersion>preview</LangVersion>
        <PlatformTarget>x64</PlatformTarget>
        <GenerateTestingPlatformEntryPoint>false</GenerateTestingPlatformEntryPoint>
        <IsTestingPlatformApplication>true</IsTestingPlatformApplication>
    </PropertyGroup>
    <ItemGroup>
        <PackageReference Include="Microsoft.Testing.Platform.MSBuild" Version="$MicrosoftTestingPlatformVersion$" />
        <PackageReference Include="Microsoft.Testing.Platform" Version="$MicrosoftTestingPlatformVersion$" />
    </ItemGroup>
</Project>

#file Program.cs
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.MSBuild;
using Microsoft.Testing.Platform.Services;

public class Program
{
    public static async Task<int> Main(string[] args)
    {
        ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
        builder.RegisterTestFramework(
            sp => new TestFrameworkCapabilities(),
            (_,__) => new DummyTestFramework());
        builder.AddMSBuild();
        using ITestApplication app = await builder.BuildAsync();
        return await app.RunAsync();
    }
}

public class DummyTestFramework : ITestFramework, IDataProducer
{
    public string Uid => nameof(DummyTestFramework);

    public string Version => "2.0.0";

    public string DisplayName => nameof(DummyTestFramework);

    public string Description => nameof(DummyTestFramework);

    public Type[] DataTypesProduced => [typeof(TestNodeUpdateMessage)];

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context)
        => Task.FromResult(new CreateTestSessionResult() { IsSuccess = true });

    public Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context)
        => Task.FromResult(new CloseTestSessionResult() { IsSuccess = true });

    public async Task ExecuteRequestAsync(ExecuteRequestContext context)
    {
        await context.MessageBus.PublishAsync(this, new TestNodeUpdateMessage(context.Request.Session.SessionUid,
    new TestNode() { Uid = "1", DisplayName = "Test1", Properties = new(DiscoveredTestNodeStateProperty.CachedInstance) }));
        await context.MessageBus.PublishAsync(this, new TestNodeUpdateMessage(context.Request.Session.SessionUid,
    new TestNode() { Uid = "1", DisplayName = "Test1", Properties = new(PassedTestNodeStateProperty.CachedInstance) }));

        context.Complete();
    }
}
""";

    public TestContext TestContext { get; set; }
}
