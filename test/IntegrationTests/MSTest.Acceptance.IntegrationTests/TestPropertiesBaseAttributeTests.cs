// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Acceptance.IntegrationTests;
using Microsoft.Testing.Platform.Acceptance.IntegrationTests.Helpers;
using Microsoft.Testing.Platform.Helpers;

namespace MSTest.Acceptance.IntegrationTests;

[TestClass]
public sealed class TestPropertiesBaseAttributeTests : AcceptanceTestBase<TestPropertiesBaseAttributeTests.TestAssetFixture>
{
    private const string AssetName = "MultiPropertyAttributes";
    private const string SourceGenAssetName = "MultiPropertyAttributesSourceGen";

    private const string TestCode = """
#file UnitTest1.cs
using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

// Derived attributes declare their own usage: reflection only honors the concrete attribute type's AttributeUsage.
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class TestFeatureAttribute : TestPropertiesBaseAttribute
{
    public TestFeatureAttribute(string feature)
        : base(
            new KeyValuePair<string, string>("Component", "Payments"),
            new KeyValuePair<string, string>("Feature", feature),
            new KeyValuePair<string, string>("FeatureOwner", "payments-team"))
    {
    }
}

[TestClass]
public class CheckoutTests
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    [TestFeature("Checkout")]
    public void CheckoutTest() => AssertFeature(TestContext, "Checkout");

    [TestMethod]
    [TestFeature("Refund")]
    public void RefundTest() => AssertFeature(TestContext, "Refund");

    [TestMethod]
    public void UnannotatedTest()
    {
        Assert.IsFalse(TestContext.Properties.ContainsKey("Component"));
        Assert.IsFalse(TestContext.Properties.ContainsKey("Feature"));
        Assert.IsFalse(TestContext.Properties.ContainsKey("FeatureOwner"));
    }

    internal static void AssertFeature(TestContext testContext, string expectedFeature)
    {
        Assert.AreEqual("Payments", testContext.Properties["Component"]);
        Assert.AreEqual(expectedFeature, testContext.Properties["Feature"]);
        Assert.AreEqual("payments-team", testContext.Properties["FeatureOwner"]);
    }
}

[TestClass]
[TestFeature("Subscriptions")]
public class SubscriptionTests
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    public void RenewTest() => CheckoutTests.AssertFeature(TestContext, "Subscriptions");
}
""";

    private const string SourceGenProject = """
#file MultiPropertyAttributesSourceGen.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>$TargetFramework$</TargetFramework>
    <OutputType>Exe</OutputType>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <MSTestSourceGenMode>ReflectionFree</MSTestSourceGenMode>
    <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.Testing.Platform" Version="$MicrosoftTestingPlatformVersion$" />
    <PackageReference Include="MSTest.SourceGeneration" Version="$MSTestSourceGenerationVersion$" />
    <PackageReference Include="MSTest.TestAdapter" Version="$MSTestVersion$" />
    <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
  </ItemGroup>
</Project>

""";

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task RunAllTests_EveryEmittedPropertyReachesTestContext(string currentTfm)
    {
        var testHost = TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, currentTfm);

        TestHostResult testHostResult = await testHost.ExecuteAsync(cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);
        testHostResult.AssertOutputContainsSummary(failed: 0, passed: 4, skipped: 0);
    }

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task DiscoverWithFilter_OnEachEmittedProperty_SelectsAnnotatedTests(string currentTfm)
    {
        var testHost = TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, currentTfm);

        await AssertListedTestsAsync(testHost, "Component=Payments", "CheckoutTest", "RefundTest", "RenewTest");
        await AssertListedTestsAsync(testHost, "FeatureOwner=payments-team", "CheckoutTest", "RefundTest", "RenewTest");
        await AssertListedTestsAsync(testHost, "Feature=Checkout", "CheckoutTest");
        await AssertListedTestsAsync(testHost, "Feature=Subscriptions&Component=Payments", "RenewTest");
    }

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.NetForDynamicData), typeof(TargetFrameworks))]
    public async Task SourceGeneratedDiscovery_EmitsSamePropertiesAsReflection(string tfm)
    {
        using TestAsset generator = await TestAsset.GenerateAssetAsync(
            $"{SourceGenAssetName}_{tfm}",
            (SourceGenProject + TestCode)
            .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion)
            .PatchCodeWithReplace("$TargetFramework$", tfm)
            .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion)
            .PatchCodeWithReplace("$MSTestSourceGenerationVersion$", MSTestSourceGenerationVersion),
            addPublicFeeds: true);

        DotnetMuxerResult buildResult = await DotnetCli.RunAsync(
            $"build {generator.TargetAssetPath} -c {BuildConfiguration.Release} -f {tfm}",
            cancellationToken: TestContext.CancellationToken);
        buildResult.AssertExitCodeIs(0);

        // Without generated metadata the source-generated provider would fall back to reflection, so prove
        // the generator materialized the derived attribute on both the method and the class.
        string objGenerated = Path.Combine(generator.TargetAssetPath, "obj", "Release", tfm, "generated");
        string generatedCode = string.Concat(
            Directory.GetFiles(objGenerated, "*MSTestReflectionMetadata*.g.cs", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.Contains("new global::TestFeatureAttribute(\"Checkout\")", generatedCode);
        Assert.Contains("new global::TestFeatureAttribute(\"Subscriptions\")", generatedCode);
        var testHost = TestHost.LocateFrom(generator.TargetAssetPath, SourceGenAssetName, tfm, buildConfiguration: BuildConfiguration.Release);

        TestHostResult runResult = await testHost.ExecuteAsync(cancellationToken: TestContext.CancellationToken);
        runResult.AssertExitCodeIs(ExitCode.Success);
        runResult.AssertOutputContainsSummary(failed: 0, passed: 4, skipped: 0);

        await AssertListedTestsAsync(testHost, "Component=Payments", "CheckoutTest", "RefundTest", "RenewTest");
        await AssertListedTestsAsync(testHost, "Feature=Subscriptions", "RenewTest");
    }

    private async Task AssertListedTestsAsync(TestHost testHost, string filter, params string[] expectedTests)
    {
        TestHostResult testHostResult = await testHost.ExecuteAsync($"--list-tests --filter {filter}", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);
        testHostResult.AssertOutputMatchesRegex($@"Test discovery summary: found {expectedTests.Length} test\(s\)");
        foreach (string testName in new[] { "CheckoutTest", "RefundTest", "RenewTest", "UnannotatedTest" })
        {
            if (expectedTests.Contains(testName))
            {
                testHostResult.AssertOutputMatchesRegex($@"(?m)^  {testName}\r?$");
            }
            else
            {
                testHostResult.AssertOutputDoesNotContain(testName);
            }
        }
    }

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        public string TargetAssetPath => GetAssetPath(AssetName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (AssetName, AssetName,
            (ProjectCode + TestCode)
            .PatchTargetFrameworks(TargetFrameworks.All)
            .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion));

        private const string ProjectCode = """
#file MultiPropertyAttributes.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="MSTest.TestAdapter" Version="$MSTestVersion$" />
    <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
  </ItemGroup>
</Project>

""";
    }

    public TestContext TestContext { get; set; } = null!;
}
