// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Xml.Linq;

using Microsoft.Testing.Platform.Acceptance.IntegrationTests;
using Microsoft.Testing.Platform.Acceptance.IntegrationTests.Helpers;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.TestInfrastructure;

namespace MSTest.Acceptance.IntegrationTests;

[TestClass]
public sealed class PlanFilterFeasibilityTests : AcceptanceTestBase<PlanFilterFeasibilityTests.TestAssetFixture>
{
    private const string AssetName = "PlanFilterFeasibility";
    private const string PlanNameVariable = "TESTFX_FAKE_PLAN_TEST_NAME";
    private const string SelectedName = "PlanSample.PlanTests.Selected";
    private const string OtherName = "PlanSample.PlanTests.Other";

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task PlanNameFilter_SelectsMSTestAndConflictsWithItsGuidUid()
    {
        var host = TestHost.LocateFrom(AssetFixture.GetAssetPath(AssetName), AssetName, TargetFrameworks.NetCurrent);

        using var baselineDirectory = new TempDirectory("plan-filter-baseline");
        TestHostResult baseline = await RunAsync(host, baselineDirectory, null, null);
        baseline.AssertExitCodeIs(ExitCode.Success);
        baseline.AssertOutputContainsSummary(failed: 0, passed: 2, skipped: 0);
        ReportResult[] baselineResults = ReadResults(baselineDirectory.Path);
        Assert.AreSequenceEqual(
            [OtherName + "|Passed", SelectedName + "|Passed"],
            baselineResults.Select(result => result.Name + "|" + result.Outcome),
            SequenceOrder.InAnyOrder);
        string selectedUid = baselineResults.Single(result => result.Name == SelectedName).Uid;
        Assert.IsTrue(Guid.TryParse(selectedUid, out _));

        using var planDirectory = new TempDirectory("plan-filter-selected");
        TestHostResult plan = await RunAsync(host, planDirectory, SelectedName, null);
        plan.AssertExitCodeIs(ExitCode.Success);
        plan.AssertOutputContainsSummary(failed: 0, passed: 1, skipped: 0);
        ReportResult selected = Assert.ContainsSingle(ReadResults(planDirectory.Path));
        Assert.AreEqual(SelectedName, selected.Name);
        Assert.AreEqual("Passed", selected.Outcome);
        Assert.AreEqual(selectedUid, selected.Uid);

        using var uidDirectory = new TempDirectory("plan-filter-uid-control");
        TestHostResult uidOnly = await RunAsync(host, uidDirectory, null, $"--filter-uid {selectedUid}");
        uidOnly.AssertExitCodeIs(ExitCode.Success);
        uidOnly.AssertOutputContainsSummary(failed: 0, passed: 1, skipped: 0);
        ReportResult uidSelected = Assert.ContainsSingle(ReadResults(uidDirectory.Path));
        Assert.AreEqual(selected, uidSelected);

        using var combinedDirectory = new TempDirectory("plan-filter-uid-intersection");
        TestHostResult combined = await RunAsync(host, combinedDirectory, SelectedName, $"--filter-uid {selectedUid}");
        combined.AssertExitCodeIs(ExitCode.ZeroTests);
        combined.AssertOutputContains("Zero tests ran");

        using var matchingNameDirectory = new TempDirectory("plan-filter-name-intersection");
        TestHostResult matchingName = await RunAsync(host, matchingNameDirectory, SelectedName, $"--filter-uid {SelectedName}");
        matchingName.AssertExitCodeIs(ExitCode.Success);
        matchingName.AssertOutputContainsSummary(failed: 0, passed: 1, skipped: 0);
        Assert.AreEqual(selected, Assert.ContainsSingle(ReadResults(matchingNameDirectory.Path)));
    }

    private async Task<TestHostResult> RunAsync(TestHost host, TempDirectory directory, string? planName, string? filter)
        => await host.ExecuteAsync(
            $"--report-trx --results-directory \"{directory.Path}\" {filter}",
            environmentVariables: new Dictionary<string, string?> { [PlanNameVariable] = planName },
            cancellationToken: TestContext.CancellationToken);

    private static ReportResult[] ReadResults(string directory)
    {
        string report = Assert.ContainsSingle(Directory.GetFiles(directory, "*.trx", SearchOption.AllDirectories));
        var document = XDocument.Load(report);
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        Assert.AreEqual(ns + "TestRun", document.Root!.Name);
        var definitions = document.Descendants(ns + "UnitTest")
            .ToDictionary(test => test.Attribute("id")!.Value, test => test.Element(ns + "TestMethod")!);
        return
        [
            .. document.Root.Element(ns + "Results")!.Elements(ns + "UnitTestResult").Select(result =>
            {
                string uid = result.Attribute("testId")!.Value;
                XElement method = definitions[uid];
                return new ReportResult(
                    method.Attribute("className")!.Value + "." + method.Attribute("name")!.Value,
                    result.Attribute("outcome")!.Value,
                    uid);
            }),
        ];
    }

    private sealed record ReportResult(string Name, string Outcome, string Uid);

    public sealed class TestAssetFixture : TestAssetFixtureBase
    {
        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (AssetName, AssetName,
            Sources
                .PatchCodeWithReplace("$TargetFramework$", TargetFrameworks.NetCurrent)
                .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion)
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion));

        private const string Sources = """
#file PlanFilterFeasibility.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$TargetFramework$</TargetFramework>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <GenerateTestingPlatformEntryPoint>false</GenerateTestingPlatformEntryPoint>
    <LangVersion>preview</LangVersion>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="MSTest.TestAdapter" Version="$MSTestVersion$" />
    <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
    <PackageReference Include="Microsoft.Testing.Platform" Version="$MicrosoftTestingPlatformVersion$" />
    <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="$MicrosoftTestingPlatformVersion$" />
  </ItemGroup>
</Project>

#file Program.cs
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Testing.Extensions;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Requests;
using Microsoft.VisualStudio.TestTools.UnitTesting;

#pragma warning disable TPEXP

ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
builder.AddMSTest(() => new[] { typeof(Program).Assembly });
builder.AddTrxReportProvider();
builder.AddTestExecutionFilterProvider(_ => new PlanNameFilterProvider());
using ITestApplication app = await builder.BuildAsync();
return await app.RunAsync();

public sealed class PlanNameFilterProvider : ITestExecutionFilterProvider
{
    public string Uid => "fake-plan-filter";
    public string Version => "1.0.0";
    public string DisplayName => "Fake plan filter";
    public string Description => "Uses a supplied plan test name.";
    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public Task<ITestExecutionFilter?> GetFilterAsync(TestExecutionFilterContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? name = Environment.GetEnvironmentVariable("TESTFX_FAKE_PLAN_TEST_NAME");
        ITestExecutionFilter? filter = name is null || context.Origin == TestExecutionRequestOrigin.Server
            ? null
            : new TestNodeUidListFilter(new[] { new TestNodeUid(name) });
        return Task.FromResult(filter);
    }
}

#file PlanTests.cs
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PlanSample;

[TestClass]
public sealed class PlanTests
{
    [TestMethod]
    public void Selected() { }

    [TestMethod]
    public void Other() { }
}
""";
    }
}
