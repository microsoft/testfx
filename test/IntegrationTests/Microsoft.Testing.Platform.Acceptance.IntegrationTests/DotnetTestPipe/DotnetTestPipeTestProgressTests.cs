// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests.DotnetTestPipe;

/// <summary>
/// Drives a real MSTest application over the <c>--server dotnettestcli</c> pipe and decodes the framework-owned
/// determinate progress (<c>TestProgressSnapshot</c>, serializer id 20) with an independent wire reader. The SDK opts in
/// with the reply-only handshake property <c>TestProgressSupported</c> (25).
/// </summary>
[TestClass]
public sealed class DotnetTestPipeTestProgressTests : AcceptanceTestBase<DotnetTestPipeTestProgressTests.TestAssetFixture>
{
    private const string AssetName = "DotnetTestPipeTestProgress";

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task NegotiatedProgress_IsCumulativeSealedAndOrderedWithinTheSession()
    {
        FakeDotnetTestSdkResult result = await RunAsync(testProgressSupport: "true");

        Assert.AreEqual((int)ExitCode.AtLeastOneTestFailed, result.TestHostResult.ExitCode, result.TestHostResult.ToString());
        (int startIndex, int endIndex, string sessionUid) = GetSessionBounds(result);
        Assert.IsNotNull(result.ReceivedHandshake);
        string executionId = result.ReceivedHandshake[DotnetTestPipeProtocol.HandshakeProperties.ExecutionId];
        string instanceId = result.ReceivedHandshake[DotnetTestPipeProtocol.HandshakeProperties.InstanceId];
        Assert.IsFalse(result.ReceivedHandshake.ContainsKey(DotnetTestPipeProtocol.HandshakeProperties.TestProgressSupported));

        // FoldedRows produces two results but is one execution unit, so the plan has three units and four results.
        int[] resultIndices = IndicesOf(result, DotnetTestPipeProtocol.SerializerIds.TestResultMessages);
        Assert.HasCount(4, resultIndices);
        AssertExpectedResults(result, resultIndices, sessionUid);
        int[] progressIndices = IndicesOf(result, DotnetTestPipeProtocol.SerializerIds.TestProgressSnapshot);
        Assert.AreSequenceEqual(
            [
                new DotnetTestPipeProtocol.ProgressSnapshot(executionId, instanceId, sessionUid, 0, 3, true),
                new DotnetTestPipeProtocol.ProgressSnapshot(executionId, instanceId, sessionUid, 1, 3, true),
                new DotnetTestPipeProtocol.ProgressSnapshot(executionId, instanceId, sessionUid, 2, 3, true),
                new DotnetTestPipeProtocol.ProgressSnapshot(executionId, instanceId, sessionUid, 3, 3, true),
            ],
            progressIndices.Select(index => DotnetTestPipeProtocol.DecodeTestProgressSnapshotBody(result.ReceivedMessages[index].Body)).ToArray());
        Assert.IsGreaterThan(startIndex, progressIndices[0]);
        Assert.IsLessThan(resultIndices[0], progressIndices[0]);
        Assert.IsGreaterThan(resultIndices[^1], progressIndices[^1]);
        Assert.IsLessThan(endIndex, progressIndices[^1]);
    }

    [TestMethod]
    [DataRow(null, DisplayName = "CapabilityAbsent")]
    [DataRow("false", DisplayName = "CapabilityFalse")]
    [DataRow("1", DisplayName = "CapabilityMalformed")]
    public async Task UnnegotiatedProgress_IsNeverSentAndResultsAreUnchanged(string? testProgressSupport)
    {
        FakeDotnetTestSdkResult result = await RunAsync(testProgressSupport);

        Assert.AreEqual((int)ExitCode.AtLeastOneTestFailed, result.TestHostResult.ExitCode, result.TestHostResult.ToString());
        (_, _, string sessionUid) = GetSessionBounds(result);
        Assert.IsEmpty(IndicesOf(result, DotnetTestPipeProtocol.SerializerIds.TestProgressSnapshot));
        AssertExpectedResults(result, IndicesOf(result, DotnetTestPipeProtocol.SerializerIds.TestResultMessages), sessionUid);
    }

    [TestMethod]
    public async Task EmptySelectedPlan_IsReportedAsExplicitSealedZeroSnapshot()
    {
        FakeDotnetTestSdkResult result = await RunAsync("true", "--filter FullyQualifiedName~DoesNotExist");

        Assert.AreEqual((int)ExitCode.ZeroTests, result.TestHostResult.ExitCode, result.TestHostResult.ToString());
        (int startIndex, int endIndex, string sessionUid) = GetSessionBounds(result);
        Assert.IsEmpty(IndicesOf(result, DotnetTestPipeProtocol.SerializerIds.TestResultMessages));
        int progressIndex = Assert.ContainsSingle(IndicesOf(result, DotnetTestPipeProtocol.SerializerIds.TestProgressSnapshot));
        DotnetTestPipeProtocol.ProgressSnapshot snapshot = DotnetTestPipeProtocol.DecodeTestProgressSnapshotBody(result.ReceivedMessages[progressIndex].Body);
        Assert.AreEqual(sessionUid, snapshot.SessionUid);
        Assert.AreEqual(0L, snapshot.CompletedUnits);
        Assert.AreEqual(0L, snapshot.TotalUnits);
        Assert.IsTrue(snapshot.IsPlanSealed);
        Assert.IsGreaterThan(startIndex, progressIndex);
        Assert.IsLessThan(endIndex, progressIndex);
    }

    private async Task<FakeDotnetTestSdkResult> RunAsync(string? testProgressSupport, string? extraArguments = null)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        return await FakeDotnetTestSdk.RunAsync(
            testHost,
            extraArguments,
            supportedProtocolVersions: "1.0.0;1.1.0;1.2.0;1.3.0;1.4.0;1.5.0",
            testProgressSupport: testProgressSupport,
            cancellationToken: TestContext.CancellationToken);
    }

    private static (int StartIndex, int EndIndex, string SessionUid) GetSessionBounds(FakeDotnetTestSdkResult result)
    {
        int[] sessionIndices = IndicesOf(result, DotnetTestPipeProtocol.SerializerIds.TestSessionEvent);
        Assert.HasCount(2, sessionIndices);
        (byte? startType, string? startUid, _) = DotnetTestPipeProtocol.DecodeTestSessionEventBody(result.ReceivedMessages[sessionIndices[0]].Body);
        (byte? endType, string? endUid, _) = DotnetTestPipeProtocol.DecodeTestSessionEventBody(result.ReceivedMessages[sessionIndices[1]].Body);
        Assert.AreEqual(DotnetTestPipeProtocol.SessionEventTypes.TestSessionStart, startType);
        Assert.AreEqual(DotnetTestPipeProtocol.SessionEventTypes.TestSessionEnd, endType);
        Assert.IsNotNull(startUid);
        Assert.AreEqual(startUid, endUid);
        return (sessionIndices[0], sessionIndices[1], startUid);
    }

    private static void AssertExpectedResults(FakeDotnetTestSdkResult result, int[] resultIndices, string sessionUid)
    {
        DotnetTestPipeProtocol.TestResult[] results =
        [
            .. resultIndices
                .SelectMany(index => DotnetTestPipeProtocol.DecodeTestResults(result.ReceivedMessages[index].Body))
                .OrderBy(testResult => testResult.DisplayName, StringComparer.Ordinal),
        ];
        (string? DisplayName, byte? State, string? SessionUid, bool IsFailedList)[] expected =
        [
            ("Fails", DotnetTestPipeProtocol.TestStates.Failed, sessionUid, true),
            ("FoldedRows (\"first\")", DotnetTestPipeProtocol.TestStates.Passed, sessionUid, false),
            ("FoldedRows (\"second\")", DotnetTestPipeProtocol.TestStates.Passed, sessionUid, false),
            ("Passes", DotnetTestPipeProtocol.TestStates.Passed, sessionUid, false),
        ];
        Assert.AreSequenceEqual(
            expected,
            results.Select(testResult => (testResult.DisplayName, testResult.State, testResult.SessionUid, testResult.IsFailedList)).ToArray());

        // Both folded rows report against the single FoldedRows test node; each other method has its own node.
        string?[] uids = [.. results.Select(testResult => testResult.Uid)];
        Assert.DoesNotContain((string?)null, uids);
        Assert.AreEqual(uids[1], uids[2]);
        Assert.HasCount(3, uids.Distinct());
    }

    private static int[] IndicesOf(FakeDotnetTestSdkResult result, int serializerId)
        => [.. Enumerable.Range(0, result.ReceivedMessages.Count).Where(index => result.ReceivedMessages[index].SerializerId == serializerId)];

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        private const string AssetCode = """
#file DotnetTestPipeTestProgress.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
    <OutputType>Exe</OutputType>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="MSTest.TestAdapter" Version="$MSTestVersion$" />
    <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
  </ItemGroup>
</Project>

#file ProgressTests.cs
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DoNotParallelize]

namespace DotnetTestPipeTestProgress;

[TestClass]
public class ProgressTests
{
    [TestMethod]
    public void Passes()
    {
    }

    [TestMethod]
    public void Fails() => Assert.Fail("Deliberate failure.");

    [TestMethod(UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Fold)]
    [DataRow("first")]
    [DataRow("second")]
    public void FoldedRows(string row) => Assert.IsNotNull(row);
}
""";

        public string TargetAssetPath => GetAssetPath(AssetName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (AssetName, AssetName,
            AssetCode
                .PatchTargetFrameworks(TargetFrameworks.NetCurrent)
                .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion));
    }
}
