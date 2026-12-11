// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection;

using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.IPC;
using Microsoft.Testing.Platform.IPC.Models;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.TestHost;

using Moq;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
[UnsupportedOSPlatform("browser")]
public sealed class DotnetTestDataConsumerTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(CoverageScopeLevel.Overall, null, DisplayName = "OverallCoverageIdentity")]
    [DataRow(CoverageScopeLevel.Module, "module with space.dll", DisplayName = "ModuleCoverageIdentity")]
    public async Task ConsumeAsync_CoverageSummaryPreservesIdentityAndInt64Counts(CoverageScopeLevel level, string? scopeName)
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        Assert.IsTrue(await DotnetTestConnectionTests.NegotiateCoverageSummaryAsync(fixture, TestContext.CancellationToken));
        List<CoverageSummaryMessages> sent = [];
        fixture.Client.RespondVoid<CoverageSummaryMessages>(TestContext.CancellationToken, sent.Add);
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);
        var message = new TestCoverageMessage(
            new SessionUid("coverage-session"), new CoverageScope(level, scopeName), CoverageMetric.Custom,
            3_000_000_000L, long.MaxValue, "collector-id", "MC/DC");

        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), message, TestContext.CancellationToken);

        CoverageSummaryMessages batch = Assert.ContainsSingle(sent);
        Assert.AreEqual("execution", batch.ExecutionId);
        Assert.AreEqual(DotnetTestConnection.InstanceId, batch.InstanceId);
        Assert.AreEqual(
            new CoverageSummaryMessage("coverage-session", "collector-id", (int)level, scopeName, 255, "MC/DC", 3_000_000_000L, long.MaxValue),
            Assert.ContainsSingle(batch.Summaries));
    }

    [TestMethod]
    public async Task ConsumeAsync_CoverageUpdatesRemainReplacementsWithDistinctIdentities()
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        Assert.IsTrue(await DotnetTestConnectionTests.NegotiateCoverageSummaryAsync(fixture, TestContext.CancellationToken));
        List<CoverageSummaryMessages> sent = [];
        fixture.Client.RespondVoid<CoverageSummaryMessages>(TestContext.CancellationToken, sent.Add);
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);
        TestCoverageMessage[] updates =
        [
            new(new SessionUid("s1"), CoverageScope.Overall, CoverageMetric.Line, 10, 20, "p1"),
            new(new SessionUid("s1"), CoverageScope.Overall, CoverageMetric.Line, 7, 12, "p1"),
            new(new SessionUid("s2"), CoverageScope.Overall, CoverageMetric.Line, 3, 9, "p1"),
            new(new SessionUid("s1"), CoverageScope.Overall, CoverageMetric.Line, 4, 11, "p2"),
            new(new SessionUid("s1"), CoverageScope.Overall, CoverageMetric.Branch, 2, 8, "p1"),
            new(new SessionUid("s1"), CoverageScope.Overall, CoverageMetric.Custom, 1, 6, "p1", "mcdc"),
            new(new SessionUid("s1"), CoverageScope.Overall, CoverageMetric.Custom, 0, 0, "p1", "paths"),
        ];

        foreach (TestCoverageMessage update in updates)
        {
            await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), update, TestContext.CancellationToken);
        }

        Assert.HasCount(7, sent);
        Assert.AreSequenceEqual(
            [
                new CoverageSummaryMessage("s1", "p1", 0, null, 0, null, 10, 20),
                new CoverageSummaryMessage("s1", "p1", 0, null, 0, null, 7, 12),
                new CoverageSummaryMessage("s2", "p1", 0, null, 0, null, 3, 9),
                new CoverageSummaryMessage("s1", "p2", 0, null, 0, null, 4, 11),
                new CoverageSummaryMessage("s1", "p1", 0, null, 2, null, 2, 8),
                new CoverageSummaryMessage("s1", "p1", 0, null, 255, "mcdc", 1, 6),
                new CoverageSummaryMessage("s1", "p1", 0, null, 255, "paths", 0, 0),
            ],
            sent.Select(batch => Assert.ContainsSingle(batch.Summaries)));
        Assert.ContainsOnly(batch => batch.ExecutionId == "execution" && batch.InstanceId == DotnetTestConnection.InstanceId, sent);
    }

    [TestMethod]
    [DataRow(CoverageScopeLevel.Assembly, DisplayName = "AssemblyCoverageNotForwarded")]
    [DataRow(CoverageScopeLevel.Namespace, DisplayName = "NamespaceCoverageNotForwarded")]
    [DataRow(CoverageScopeLevel.Type, DisplayName = "TypeCoverageNotForwarded")]
    [DataRow(CoverageScopeLevel.File, DisplayName = "FileCoverageNotForwarded")]
    public async Task ConsumeAsync_NarrowCoverageScopesAreIgnored(CoverageScopeLevel level)
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        Assert.IsTrue(await DotnetTestConnectionTests.NegotiateCoverageSummaryAsync(fixture, TestContext.CancellationToken));
        fixture.Client.Mock.Invocations.Clear();
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);

        await consumer.ConsumeAsync(
            Mock.Of<IDataProducer>(),
            new TestCoverageMessage(new SessionUid("session"), new CoverageScope(level, "identity"), CoverageMetric.Line, 1, 2, "producer"),
            TestContext.CancellationToken);

        Assert.IsEmpty(fixture.Client.Mock.Invocations);
    }

    [TestMethod]
    [DataRow("1.0.0", null, DisplayName = "ConsumerOldPeer")]
    [DataRow("1.3.0", "false", DisplayName = "ConsumerOptOut")]
    [DataRow("1.3.0", "2", DisplayName = "ConsumerUnknownCoverage")]
    [DataRow("2.0.0", "1", DisplayName = "ConsumerIncompatibleBase")]
    public async Task ConsumeAsync_UnnegotiatedCoverageDoesNotSuppressArtifactsOrTestResults(string baseVersion, string? coverageVersion)
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        Assert.AreEqual(
            baseVersion != "2.0.0",
            await DotnetTestConnectionTests.NegotiateCoverageSummaryAsync(fixture, TestContext.CancellationToken, baseVersion, coverageVersion));
        List<object> sent = [];
        fixture.Client.RespondVoid<CoverageSummaryMessages>(TestContext.CancellationToken, value => sent.Add(value));
        fixture.Client.RespondVoid<FileArtifactMessages>(TestContext.CancellationToken, value => sent.Add(value));
        fixture.Client.RespondVoid<TestResultMessages>(TestContext.CancellationToken, value => sent.Add(value));
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);
        var file = new FileInfo(Path.Combine(Path.GetTempPath(), $"coverage-consumer-{Guid.NewGuid():N}.fixture"));

        await consumer.ConsumeAsync(
            Mock.Of<IDataProducer>(), new TestCoverageMessage(new SessionUid("session"), CoverageScope.Overall, CoverageMetric.Line, 1, 2, "producer"),
            TestContext.CancellationToken);
        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), new FileArtifact(file, "original"), TestContext.CancellationToken);
        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), CreateUpdate(PassedTestNodeStateProperty.CachedInstance), TestContext.CancellationToken);

        Assert.HasCount(2, sent);
        FileArtifactMessage artifact = Assert.ContainsSingle(Assert.IsInstanceOfType<FileArtifactMessages>(sent[0]).FileArtifacts);
        Assert.AreEqual(file.FullName, artifact.FullPath);
        Assert.AreEqual("original", artifact.DisplayName);
        Assert.IsNull(artifact.CoverageSummary);
        SuccessfulTestResultMessage result = Assert.ContainsSingle(Assert.IsInstanceOfType<TestResultMessages>(sent[1]).SuccessfulTestMessages);
        Assert.AreEqual("uid", result.Uid);
        Assert.AreEqual(TestStates.Passed, result.State);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ConsumeAsync_DiscoveryNegotiationControlsFullMetadataAndOrderedTraits(bool ide)
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        fixture.Client.Respond(
            new HandshakeMessage(new()
            {
                [HandshakeMessagePropertyNames.SupportedProtocolVersions] = "1.3.0",
                [HandshakeMessagePropertyNames.IsIDE] = ide.ToString(),
            }), TestContext.CancellationToken);
        Assert.IsTrue(await fixture.Connection.IsCompatibleProtocolAsync(HandshakeMessageHostTypes.TestHost));
        List<DiscoveredTestMessages> sent = [];
        fixture.Client.RespondVoid<DiscoveredTestMessages>(TestContext.CancellationToken, sent.Add);
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);
        TestNodeUpdateMessage message = CreateUpdate(
            DiscoveredTestNodeStateProperty.CachedInstance,
            new TestFileLocationProperty("source.cs", new LinePositionSpan(new(12, 3), new(14, 5))),
            new TestMethodIdentifierProperty("assembly", "Sample.Namespace", "SampleType", "SampleMethod", 0, ["System.Int32"], "System.Void"),
            new TestMetadataProperty("category", "first"),
            new TestMetadataProperty("category", "second"));

        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), message, TestContext.CancellationToken);

        DiscoveredTestMessages batch = Assert.ContainsSingle(sent);
        Assert.AreEqual("execution", batch.ExecutionId);
        Assert.AreEqual(DotnetTestConnection.InstanceId, batch.InstanceId);
        DiscoveredTestMessage discovered = Assert.ContainsSingle(batch.DiscoveredMessages);
        Assert.AreEqual("uid", discovered.Uid);
        Assert.AreEqual("DisplayName", discovered.DisplayName);
        Assert.AreEqual(ide ? "source.cs" : null, discovered.FilePath);
        Assert.AreEqual(ide ? 12 : null, discovered.LineNumber);
        Assert.AreEqual(ide ? "Sample.Namespace" : null, discovered.Namespace);
        Assert.AreEqual(ide ? "SampleType" : null, discovered.TypeName);
        Assert.AreEqual(ide ? "SampleMethod" : null, discovered.MethodName);
        if (ide)
        {
            Assert.AreSequenceEqual(["System.Int32"], discovered.ParameterTypeFullNames);
            // PropertyBag prepends constructor inputs; preserve its traversal order on the wire.
            Assert.AreSequenceEqual([new TraitMessage("category", "second"), new TraitMessage("category", "first")], discovered.Traits);
        }
        else
        {
            Assert.IsNull(discovered.ParameterTypeFullNames);
            Assert.IsEmpty(discovered.Traits);
        }
    }

    [TestMethod]
    [DataRow("1.0.0", "true", true, DisplayName = "ProgressSupported")]
    [DataRow("1.0.0", null, false, DisplayName = "LegacyPeer")]
    [DataRow("1.0.0", "false", false, DisplayName = "ProgressDisabled")]
    [DataRow("1.0.0", "invalid", false, DisplayName = "InvalidCapability")]
    [DataRow("2.0.0", "true", false, DisplayName = "IncompatiblePeer")]
    public async Task ConsumeAsync_InProgressForNonIdeRequiresCapability(string version, string? capability, bool supported)
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        Dictionary<byte, string> reply = new()
        {
            [HandshakeMessagePropertyNames.SupportedProtocolVersions] = version,
            [HandshakeMessagePropertyNames.IsIDE] = "false",
        };
        if (capability is not null)
        {
            reply[22] = capability;
        }

        fixture.Client.Respond(new HandshakeMessage(reply), TestContext.CancellationToken);
        Assert.AreEqual(version == "1.0.0", await fixture.Connection.IsCompatibleProtocolAsync(HandshakeMessageHostTypes.TestHost));
        List<TestInProgressMessages> sent = [];
        fixture.Client.RespondVoid<TestInProgressMessages>(TestContext.CancellationToken, sent.Add);
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);

        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), CreateUpdate(InProgressTestNodeStateProperty.CachedInstance), TestContext.CancellationToken);

        if (!supported)
        {
            Assert.IsEmpty(sent);
            return;
        }

        TestInProgressMessages batch = Assert.ContainsSingle(sent);
        Assert.AreEqual("execution", batch.ExecutionId);
        Assert.AreEqual(DotnetTestConnection.InstanceId, batch.InstanceId);
        TestInProgressMessage runningTest = Assert.ContainsSingle(batch.InProgressMessages);
        Assert.AreEqual("uid", runningTest.Uid);
        Assert.AreEqual("DisplayName", runningTest.DisplayName);
    }

    [TestMethod]
    [DataRow("passed", TestStates.Passed, true)]
    [DataRow("skipped", TestStates.Skipped, false)]
    [DataRow("progress", TestStates.InProgress, false)]
    public async Task ConsumeAsync_SuccessfulStatesPreserveOutputsRetryAndStateSpecificDuration(string outcome, byte expectedState, bool hasDuration)
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        fixture.Client.Respond(
            new HandshakeMessage(new()
            {
                [HandshakeMessagePropertyNames.SupportedProtocolVersions] = "1.3.0",
                [HandshakeMessagePropertyNames.IsIDE] = "true",
            }), TestContext.CancellationToken);
        Assert.IsTrue(await fixture.Connection.IsCompatibleProtocolAsync(HandshakeMessageHostTypes.TestHost));
        List<TestResultMessages> sent = [];
        fixture.Client.RespondVoid<TestResultMessages>(TestContext.CancellationToken, sent.Add);
        TestNodeStateProperty state = outcome switch
        {
            "passed" => new PassedTestNodeStateProperty("passed reason"),
            "skipped" => new SkippedTestNodeStateProperty("skipped reason"),
            _ => new InProgressTestNodeStateProperty("progress reason"),
        };
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);
        TestNodeUpdateMessage message = CreateUpdate(
            state, FixedTiming(), new StandardOutputProperty("stdout"), new StandardErrorProperty("stderr"), new RetryAttemptProperty(3, true));

        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), message, TestContext.CancellationToken);

        TestResultMessages batch = Assert.ContainsSingle(sent);
        Assert.AreEqual("execution", batch.ExecutionId);
        Assert.IsEmpty(batch.FailedTestMessages);
        SuccessfulTestResultMessage result = Assert.ContainsSingle(batch.SuccessfulTestMessages);
        Assert.AreEqual("uid", result.Uid);
        Assert.AreEqual("DisplayName", result.DisplayName);
        Assert.AreEqual("session", result.SessionUid);
        Assert.AreEqual(expectedState, result.State);
        Assert.AreEqual(hasDuration ? 123L : null, result.Duration);
        Assert.AreEqual(outcome == "progress" ? string.Empty : outcome + " reason", result.Reason);
        Assert.AreEqual("stdout", result.StandardOutput);
        Assert.AreEqual("stderr", result.ErrorOutput);
        Assert.AreEqual(3, result.RetryAttemptNumber);
        Assert.IsTrue(result.IsSuperseded);
    }

    [TestMethod]
    [DataRow("failed", TestStates.Failed)]
    [DataRow("error", TestStates.Error)]
    [DataRow("timeout", TestStates.Timeout)]
    public async Task ConsumeAsync_UnsuccessfulStatesForwardExceptionChainAndOnlyFailuresCarryDiff(string outcome, byte expectedState)
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        List<TestResultMessages> sent = [];
        fixture.Client.RespondVoid<TestResultMessages>(TestContext.CancellationToken, sent.Add);
        var exception = new InvalidOperationException("outer", new ArgumentException("inner"));
        TestNodeStateProperty state = outcome switch
        {
            "failed" => new FailedTestNodeStateProperty(exception, "reason"),
            "error" => new ErrorTestNodeStateProperty(exception, "reason"),
            "timeout" => new TimeoutTestNodeStateProperty(exception, "reason"),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
        };
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);

        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), CreateUpdate(
            state, FixedTiming(), new StandardOutputProperty("out"), new StandardErrorProperty("err"),
            new AssertionFailureProperty("expected", "actual"), new RetryAttemptProperty(2, false)), TestContext.CancellationToken);

        TestResultMessages batch = Assert.ContainsSingle(sent);
        Assert.IsEmpty(batch.SuccessfulTestMessages);
        FailedTestResultMessage result = Assert.ContainsSingle(batch.FailedTestMessages);
        Assert.AreEqual(expectedState, result.State);
        Assert.AreEqual(123L, result.Duration);
        Assert.AreEqual("reason", result.Reason);
        Assert.AreEqual("uid", result.Uid);
        Assert.AreEqual("DisplayName", result.DisplayName);
        Assert.AreEqual("session", result.SessionUid);
        Assert.AreEqual("out", result.StandardOutput);
        Assert.AreEqual("err", result.ErrorOutput);
        Assert.AreEqual(2, result.RetryAttemptNumber);
        Assert.IsFalse(result.IsSuperseded);
        string? expectedDiff = outcome == "failed" ? "expected" : null;
        string? expectedActualText = outcome == "failed" ? "actual" : null;
        Assert.AreEqual(expectedDiff, result.Expected);
        Assert.AreEqual(expectedActualText, result.Actual);
        Assert.IsNotNull(result.Exceptions);
        Assert.AreSequenceEqual(["reason", "inner"], result.Exceptions.Select(value => value.ErrorMessage));
        Assert.AreSequenceEqual(["System.InvalidOperationException", "System.ArgumentException"], result.Exceptions.Select(value => value.ErrorType));
    }

    [TestMethod]
    public async Task ConsumeAsync_CompletionOverridesFailureAndArtifactsFollowDiscoveryInOrder()
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        List<object> sent = [];
        fixture.Client.RespondVoid<DiscoveredTestMessages>(TestContext.CancellationToken, value => sent.Add(value));
        fixture.Client.RespondVoid<FileArtifactMessages>(TestContext.CancellationToken, value => sent.Add(value));
        var first = new FileInfo(Path.Combine(Path.GetTempPath(), "first-consumer-artifact.txt"));
        var second = new FileInfo(Path.Combine(Path.GetTempPath(), "second-consumer-artifact.txt"));
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);

        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), CreateUpdate(
            new FailedTestNodeStateProperty("failure"), TestNodeExecutionCompletedProperty.CachedInstance,
            new FileArtifactProperty(first, "first"), new FileArtifactProperty(second, "second", "detail")),
            TestContext.CancellationToken);

        Assert.HasCount(3, sent);
        DiscoveredTestMessages discovery = Assert.IsInstanceOfType<DiscoveredTestMessages>(sent[0]);
        Assert.AreEqual("uid", Assert.ContainsSingle(discovery.DiscoveredMessages).Uid);
        FileArtifactMessage secondArtifact = Assert.ContainsSingle(Assert.IsInstanceOfType<FileArtifactMessages>(sent[1]).FileArtifacts);
        FileArtifactMessage firstArtifact = Assert.ContainsSingle(Assert.IsInstanceOfType<FileArtifactMessages>(sent[2]).FileArtifacts);
        Assert.AreEqual(first.FullName, firstArtifact.FullPath);
        Assert.AreEqual("first", firstArtifact.DisplayName);
        Assert.AreEqual(string.Empty, firstArtifact.Description);
        Assert.AreEqual(second.FullName, secondArtifact.FullPath);
        Assert.AreEqual("detail", secondArtifact.Description);
        foreach (FileArtifactMessage artifact in new[] { firstArtifact, secondArtifact })
        {
            Assert.AreEqual("uid", artifact.TestUid);
            Assert.AreEqual("DisplayName", artifact.TestDisplayName);
            Assert.AreEqual("session", artifact.SessionUid);
            Assert.IsNull(artifact.Kind);
        }
    }

    [TestMethod]
    public async Task ConsumeAsync_SessionAndUnscopedArtifactsPreserveWireIdentityWithoutAccessingFiles()
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        List<FileArtifactMessages> sent = [];
        fixture.Client.RespondVoid<FileArtifactMessages>(TestContext.CancellationToken, sent.Add);
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);
        var file = new FileInfo(Path.Combine(Path.GetTempPath(), "consumer-report.trx"));

        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), new SessionFileArtifact(new SessionUid("session"), file, "report", "description", "microsoft.testing.trx"), TestContext.CancellationToken);
        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), new FileArtifact(file, "unscoped"), TestContext.CancellationToken);

        Assert.HasCount(2, sent);
        Assert.AreEqual("execution", sent[0].ExecutionId);
        Assert.AreEqual(DotnetTestConnection.InstanceId, sent[0].InstanceId);
        FileArtifactMessage scoped = Assert.ContainsSingle(sent[0].FileArtifacts);
        FileArtifactMessage unscoped = Assert.ContainsSingle(sent[1].FileArtifacts);
        Assert.AreEqual(file.FullName, scoped.FullPath);
        Assert.AreEqual("report", scoped.DisplayName);
        Assert.AreEqual("description", scoped.Description);
        Assert.AreEqual("session", scoped.SessionUid);
        Assert.AreEqual("microsoft.testing.trx", scoped.Kind);
        Assert.AreEqual(string.Empty, scoped.TestUid);
        Assert.AreEqual(string.Empty, scoped.TestDisplayName);
        Assert.AreEqual(file.FullName, unscoped.FullPath);
        Assert.AreEqual("unscoped", unscoped.DisplayName);
        Assert.AreEqual(string.Empty, unscoped.SessionUid);
        Assert.AreEqual(string.Empty, unscoped.Description);
        Assert.IsNull(unscoped.Kind);
    }

    [TestMethod]
    [DataRow("report.trx", true, true, DisplayName = "RetryArtifactManifest_Trx")]
    [DataRow("report.TRX", true, true, DisplayName = "RetryArtifactManifest_UppercaseTrx")]
    [DataRow("nested/report.trx", true, true, DisplayName = "RetryArtifactManifest_NestedTrx")]
    [DataRow("report.txt", true, false, DisplayName = "RetryArtifactManifest_OtherArtifact")]
    [DataRow("../attempt-sibling/report.trx", true, false, DisplayName = "RetryArtifactManifest_SiblingDirectory")]
    [DataRow("report.trx", false, false, DisplayName = "RetryArtifactManifest_NoOptIn")]
    public void TryDeferTrxArtifacts_OnlyDefersOwnedTrxAndPreservesWireIdentity(string relativePath, bool enabled, bool expectedDeferred)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"deferred-trx-{Guid.NewGuid():N}");
        string attempt = Path.Combine(directory, "attempt");
        string manifests = Path.Combine(directory, "manifests");
        Directory.CreateDirectory(attempt);
        try
        {
            string path = Path.GetFullPath(Path.Combine(attempt, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            var artifact = new FileArtifactMessage(path, "quoted \"report\"", "description", "test-uid", "test-name", "session", "microsoft.testing.trx");
            var message = new FileArtifactMessages("execution", "instance", [artifact]);

            bool deferred = DotnetTestDataConsumer.TryDeferTrxArtifacts(message, enabled ? attempt : null, manifests);

            Assert.AreEqual(expectedDeferred, deferred);
            if (!expectedDeferred)
            {
                Assert.IsFalse(Directory.Exists(manifests));
                return;
            }

            string manifest = Assert.ContainsSingle(Directory.GetFiles(manifests, "*.bin"));
            Assert.IsEmpty(Directory.GetFiles(manifests, "*.tmp"));
            FileArtifactMessages restored = DotnetTestDataConsumer.ReadDeferredTrxArtifacts(manifest);
            Assert.AreEqual("execution", restored.ExecutionId);
            Assert.AreEqual("instance", restored.InstanceId);
            Assert.AreEqual(artifact, Assert.ContainsSingle(restored.FileArtifacts));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(false, DisplayName = "RetryArtifactManifest_ControllerArtifact")]
    [DataRow(true, DisplayName = "RetryArtifactManifest_SessionArtifact")]
    public async Task ConsumeAsync_DeferredTrxIsRecordedInsteadOfSent(bool sessionScoped)
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        string directory = Path.Combine(Path.GetTempPath(), $"deferred-trx-{Guid.NewGuid():N}");
        string attempt = Path.Combine(directory, "attempt");
        string manifests = Path.Combine(directory, "manifests");
        Directory.CreateDirectory(attempt);
        try
        {
            fixture.Environment.Setup(value => value.GetEnvironmentVariable(DotnetTestDataConsumer.DeferredTrxRootEnvironmentVariable)).Returns(attempt);
            fixture.Environment.Setup(value => value.GetEnvironmentVariable(DotnetTestDataConsumer.DeferredTrxDirectoryEnvironmentVariable)).Returns(manifests);
            List<FileArtifactMessages> sent = [];
            fixture.Client.RespondVoid<FileArtifactMessages>(TestContext.CancellationToken, sent.Add);
            var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);
            var file = new FileInfo(Path.Combine(attempt, "report.trx"));
            IData artifact = sessionScoped
                ? new SessionFileArtifact(new SessionUid("session"), file, "report", "description", "microsoft.testing.trx")
                : new FileArtifact(file, "report", "description", "microsoft.testing.trx");

            await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), artifact, TestContext.CancellationToken);

            Assert.IsEmpty(sent);
            FileArtifactMessages recorded = DotnetTestDataConsumer.ReadDeferredTrxArtifacts(Assert.ContainsSingle(Directory.GetFiles(manifests, "*.bin")));
            Assert.AreEqual("execution", recorded.ExecutionId);
            Assert.AreEqual(DotnetTestConnection.InstanceId, recorded.InstanceId);
            FileArtifactMessage result = Assert.ContainsSingle(recorded.FileArtifacts);
            Assert.AreEqual(file.FullName, result.FullPath);
            Assert.AreEqual(sessionScoped ? "session" : string.Empty, result.SessionUid);
            Assert.AreEqual("report", result.DisplayName);
            Assert.AreEqual("description", result.Description);
            Assert.AreEqual("microsoft.testing.trx", result.Kind);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task ConsumeAsync_DeferredTestAttachmentStillStreamsTheTestResult()
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        string directory = Path.Combine(Path.GetTempPath(), $"deferred-trx-{Guid.NewGuid():N}");
        string attempt = Path.Combine(directory, "attempt");
        string manifests = Path.Combine(directory, "manifests");
        Directory.CreateDirectory(attempt);
        try
        {
            fixture.Environment.Setup(value => value.GetEnvironmentVariable(DotnetTestDataConsumer.DeferredTrxRootEnvironmentVariable)).Returns(attempt);
            fixture.Environment.Setup(value => value.GetEnvironmentVariable(DotnetTestDataConsumer.DeferredTrxDirectoryEnvironmentVariable)).Returns(manifests);
            List<TestResultMessages> results = [];
            List<FileArtifactMessages> artifacts = [];
            fixture.Client.RespondVoid<TestResultMessages>(TestContext.CancellationToken, results.Add);
            fixture.Client.RespondVoid<FileArtifactMessages>(TestContext.CancellationToken, artifacts.Add);
            var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);
            var file = new FileInfo(Path.Combine(attempt, "attachment.trx"));

            await consumer.ConsumeAsync(
                Mock.Of<IDataProducer>(),
                CreateUpdate(PassedTestNodeStateProperty.CachedInstance, new FileArtifactProperty(file, "attachment")),
                TestContext.CancellationToken);

            Assert.AreEqual("uid", Assert.ContainsSingle(Assert.ContainsSingle(results).SuccessfulTestMessages).Uid);
            Assert.IsEmpty(artifacts);
            FileArtifactMessage recorded = Assert.ContainsSingle(DotnetTestDataConsumer.ReadDeferredTrxArtifacts(
                Assert.ContainsSingle(Directory.GetFiles(manifests, "*.bin"))).FileArtifacts);
            Assert.AreEqual(file.FullName, recorded.FullPath);
            Assert.AreEqual("uid", recorded.TestUid);
            Assert.AreEqual("DisplayName", recorded.TestDisplayName);
            Assert.AreEqual("session", recorded.SessionUid);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void TryDeferTrxArtifacts_WriteFailureIsNotReportedAsSuccess()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"deferred-trx-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            string blocked = Path.Combine(directory, "blocked");
            File.WriteAllText(blocked, "not a directory");
            var message = new FileArtifactMessages("execution", "instance",
                [new FileArtifactMessage(Path.Combine(directory, "report.trx"), "report", null, null, null, null, null)]);

            Assert.ThrowsExactly<IOException>(() => DotnetTestDataConsumer.TryDeferTrxArtifacts(message, directory, blocked));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task SessionCallbacks_SendStartAndEndWithOriginalApplicationToken()
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        List<TestSessionEvent> sent = [];
        fixture.Client.RespondVoid<TestSessionEvent>(TestContext.CancellationToken, sent.Add);
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);
        var context = new Mock<ITestSessionContext>();
        context.SetupGet(value => value.SessionUid).Returns(new SessionUid("actual-session"));

        await consumer.OnTestSessionStartingAsync(context.Object);
        await consumer.OnTestSessionFinishingAsync(context.Object);

        Assert.AreSequenceEqual(
            [new TestSessionEvent(SessionEventTypes.TestSessionStart, "actual-session", "execution"), new TestSessionEvent(SessionEventTypes.TestSessionEnd, "actual-session", "execution")],
            sent);
        Assert.IsTrue(await consumer.IsEnabledAsync());
#pragma warning disable TPEXP // The consumer forwards the experimental progress snapshot.
        Assert.AreSequenceEqual([typeof(TestNodeUpdateMessage), typeof(SessionFileArtifact), typeof(FileArtifact), typeof(TestCoverageMessage), typeof(TestProgressMessage)], consumer.DataTypesConsumed);
#pragma warning restore TPEXP
    }

#pragma warning disable TPEXP // The consumer forwards the experimental progress snapshot.
    [TestMethod]
    [DataRow(null, DisplayName = "ProgressCapabilityAbsent")]
    [DataRow("false", DisplayName = "ProgressCapabilityFalse")]
    public async Task ConsumeAsync_ProgressIsNotForwardedWithoutCapability(string? capability)
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        Dictionary<byte, string> reply = new() { [HandshakeMessagePropertyNames.SupportedProtocolVersions] = "1.5.0" };
        if (capability is not null)
        {
            reply[25] = capability;
        }

        fixture.Client.Respond(new HandshakeMessage(reply), TestContext.CancellationToken);
        Assert.IsTrue(await fixture.Connection.IsCompatibleProtocolAsync(HandshakeMessageHostTypes.TestHost));
        fixture.Client.Mock.Invocations.Clear();
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);

        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), new TestProgressMessage(new SessionUid("session"), 0, 0, isPlanSealed: true), TestContext.CancellationToken);

        Assert.IsEmpty(fixture.Client.Mock.Invocations);
    }

    [TestMethod]
    public async Task SessionWithProgress_SendsSnapshotsBetweenSessionEventsInBusOrder()
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        fixture.Client.Respond(
            new HandshakeMessage(new() { [HandshakeMessagePropertyNames.SupportedProtocolVersions] = "1.5.0", [25] = "true" }),
            TestContext.CancellationToken);
        Assert.IsTrue(await fixture.Connection.IsCompatibleProtocolAsync(HandshakeMessageHostTypes.TestHost));
        List<object> sent = [];
        fixture.Client.RespondVoid<TestSessionEvent>(TestContext.CancellationToken, sent.Add);
        fixture.Client.RespondVoid<TestResultMessages>(TestContext.CancellationToken, sent.Add);
        fixture.Client.RespondVoid<TestProgressSnapshot>(TestContext.CancellationToken, sent.Add, anyToken: true);
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);
        var context = new Mock<ITestSessionContext>();
        context.SetupGet(value => value.SessionUid).Returns(new SessionUid("session"));

        await consumer.OnTestSessionStartingAsync(context.Object);
        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), new TestProgressMessage(new SessionUid("session"), 0, 1, isPlanSealed: true), TestContext.CancellationToken);
        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), CreateUpdate(PassedTestNodeStateProperty.CachedInstance), TestContext.CancellationToken);
        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), new TestProgressMessage(new SessionUid("session"), 1, 1, isPlanSealed: true), TestContext.CancellationToken);
        await consumer.OnTestSessionFinishingAsync(context.Object);

        Assert.HasCount(5, sent);
        Assert.AreEqual(new TestSessionEvent(SessionEventTypes.TestSessionStart, "session", "execution"), sent[0]);
        Assert.AreEqual(new TestProgressSnapshot("execution", DotnetTestConnection.InstanceId, "session", 0, 1, true), sent[1]);
        Assert.AreEqual("uid", Assert.ContainsSingle(((TestResultMessages)sent[2]).SuccessfulTestMessages).Uid);
        Assert.AreEqual(new TestProgressSnapshot("execution", DotnetTestConnection.InstanceId, "session", 1, 1, true), sent[3]);
        Assert.AreEqual(new TestSessionEvent(SessionEventTypes.TestSessionEnd, "session", "execution"), sent[4]);
    }

    [TestMethod]
    public async Task ProgressConsumedBeforeSessionStart_IsHeldAndFlushedAfterTestSessionStart()
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        fixture.Client.Respond(
            new HandshakeMessage(new() { [HandshakeMessagePropertyNames.SupportedProtocolVersions] = "1.5.0", [25] = "true" }),
            TestContext.CancellationToken);
        Assert.IsTrue(await fixture.Connection.IsCompatibleProtocolAsync(HandshakeMessageHostTypes.TestHost));
        List<object> sent = [];
        fixture.Client.RespondVoid<TestSessionEvent>(TestContext.CancellationToken, sent.Add);
        fixture.Client.RespondVoid<TestProgressSnapshot>(TestContext.CancellationToken, sent.Add, anyToken: true);
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);
        var context = new Mock<ITestSessionContext>();
        context.SetupGet(value => value.SessionUid).Returns(new SessionUid("session"));

        // Extension handlers run OnTestSessionStartingAsync before this consumer, and the bus pumps what they publish
        // meanwhile, so progress can be consumed before the consumer has sent TestSessionStart.
        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), new TestProgressMessage(new SessionUid("session"), 0, 0, isPlanSealed: false), TestContext.CancellationToken);
        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), new TestProgressMessage(new SessionUid("session"), 0, 0, isPlanSealed: true), TestContext.CancellationToken);
        Assert.IsEmpty(sent);

        await consumer.OnTestSessionStartingAsync(context.Object);
        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), new TestProgressMessage(new SessionUid("session"), 0, 0, isPlanSealed: true), TestContext.CancellationToken);
        await consumer.OnTestSessionFinishingAsync(context.Object);

        Assert.AreSequenceEqual(
            [
                new TestSessionEvent(SessionEventTypes.TestSessionStart, "session", "execution"),
                new TestProgressSnapshot("execution", DotnetTestConnection.InstanceId, "session", 0, 0, true),
                new TestProgressSnapshot("execution", DotnetTestConnection.InstanceId, "session", 0, 0, true),
                new TestSessionEvent(SessionEventTypes.TestSessionEnd, "session", "execution"),
            ],
            sent);
    }

    [TestMethod]
    public async Task StartupProgressFlushWithWithheldReply_DoesNotBlockSessionStartAfterCancellation()
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        fixture.Client.Respond(
            new HandshakeMessage(new() { [HandshakeMessagePropertyNames.SupportedProtocolVersions] = "1.5.0", [25] = "true" }),
            TestContext.CancellationToken);
        Assert.IsTrue(await fixture.Connection.IsCompatibleProtocolAsync(HandshakeMessageHostTypes.TestHost));
        List<object> sent = [];
        fixture.Client.RespondVoid<TestSessionEvent>(TestContext.CancellationToken, sent.Add);
        TaskCompletionSource<bool> flushEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> releaseFlush = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Client.StallRequest<TestProgressSnapshot>(flushEntered, releaseFlush);
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);
        using CancellationTokenSource sessionCancellation = new();
        var context = new Mock<ITestSessionContext>();
        context.SetupGet(value => value.SessionUid).Returns(new SessionUid("session"));
        context.SetupGet(value => value.CancellationToken).Returns(sessionCancellation.Token);

        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), new TestProgressMessage(new SessionUid("session"), 0, 0, isPlanSealed: true), TestContext.CancellationToken);
        Task startTask = consumer.OnTestSessionStartingAsync(context.Object);
        await flushEntered.Task.TimeoutAfterAsync(TimeoutHelper.DefaultHangTimeSpanTimeout);
        Assert.IsFalse(startTask.IsCompleted);

        sessionCancellation.Cancel();

        // The lifecycle stops waiting, while the started exchange itself is left uncanceled so the pipe stays usable.
        await Assert.ThrowsAsync<OperationCanceledException>(() => startTask.TimeoutAfterAsync(TimeoutHelper.DefaultHangTimeSpanTimeout));
        Assert.AreSequenceEqual([new TestSessionEvent(SessionEventTypes.TestSessionStart, "session", "execution")], sent);

        releaseFlush.SetResult(true);
    }
#pragma warning restore TPEXP

    [TestMethod]
    public async Task ConsumeAsync_OutcomeLessUpdateAndUnrelatedDataDoNotSendRequests()
    {
        using DotnetTestConnectionTests.ConnectionFixture fixture = DotnetTestConnectionTests.CreateConnection(TestContext.CancellationToken);
        var consumer = new DotnetTestDataConsumer(fixture.Connection, fixture.Environment.Object);

        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), CreateUpdate(new TestMetadataProperty("category", "value")), TestContext.CancellationToken);
        await consumer.ConsumeAsync(Mock.Of<IDataProducer>(), Mock.Of<IData>(), TestContext.CancellationToken);

        Assert.IsEmpty(fixture.Client.Mock.Invocations);
    }

    private static TestNodeUpdateMessage CreateUpdate(params IProperty[] properties)
        => new(new SessionUid("session"), new TestNode
        {
            Uid = new TestNodeUid("uid"),
            DisplayName = "DisplayName",
            Properties = new PropertyBag(properties),
        });

    private static TimingProperty FixedTiming()
    {
        DateTimeOffset start = new(2024, 1, 2, 3, 4, 5, TimeSpan.Zero);
        return new TimingProperty(new TimingInfo(start, start.AddTicks(123), TimeSpan.FromTicks(123)));
    }

    [TestMethod]
    [DynamicData(nameof(DuplicateSingleOrDefaultProperties))]
    public void GetTestNodeDetails_WithDuplicateSingleOrDefaultProperty_ThrowsInvalidOperationException(Type propertyType, IProperty firstProperty, IProperty secondProperty)
    {
        TestNodeUpdateMessage testNodeUpdateMessage = new(new SessionUid("session"), new TestNode
        {
            Uid = new TestNodeUid("uid"),
            DisplayName = "DisplayName",
            Properties = new PropertyBag(PassedTestNodeStateProperty.CachedInstance, firstProperty, secondProperty),
        });

        MethodInfo getTestNodeDetails = typeof(DotnetTestDataConsumer).GetMethod("GetTestNodeDetails", BindingFlags.Static | BindingFlags.NonPublic)!;
        TargetInvocationException exception = Assert.ThrowsExactly<TargetInvocationException>(() => getTestNodeDetails.Invoke(null, [testNodeUpdateMessage]));

        InvalidOperationException invalidOperationException = Assert.IsInstanceOfType<InvalidOperationException>(exception.InnerException);
        Assert.AreEqual($"Found multiple properties of type '{propertyType}'.", invalidOperationException.Message);
    }

    public static IEnumerable<object[]> DuplicateSingleOrDefaultProperties()
    {
        yield return [typeof(TimingProperty), CreateTimingProperty(), CreateTimingProperty()];
        yield return [typeof(StandardOutputProperty), new StandardOutputProperty("first"), new StandardOutputProperty("second")];
        yield return [typeof(StandardErrorProperty), new StandardErrorProperty("first"), new StandardErrorProperty("second")];
        yield return [typeof(AssertionFailureProperty), new AssertionFailureProperty("first", null), new AssertionFailureProperty("second", null)];
        yield return [typeof(RetryAttemptProperty), new RetryAttemptProperty(1, true), new RetryAttemptProperty(2, false)];
    }

    [TestMethod]
    public void GetTestNodeDetails_WhenFailedWithAssertionFailureProperty_PopulatesExpectedAndActual()
    {
        // The supported channel: no exception is required for the diff to reach the SDK.
        DotnetTestDataConsumer.TestNodeDetails details = InvokeGetTestNodeDetails(
            [new FailedTestNodeStateProperty("Assert.AreEqual failed."), new AssertionFailureProperty("5", "2")]);

        Assert.AreEqual(TestStates.Failed, details.State);
        Assert.AreEqual("5", details.Expected);
        Assert.AreEqual("2", details.Actual);
    }

    [TestMethod]
    public void GetTestNodeDetails_WhenFailedWithAssertionFailureProperty_PrefersPropertyOverExceptionData()
    {
        var exception = new InvalidOperationException("boom");
        exception.Data["assert.expected"] = "legacy expected";
        exception.Data["assert.actual"] = "legacy actual";

        DotnetTestDataConsumer.TestNodeDetails details = InvokeGetTestNodeDetails(
            [new FailedTestNodeStateProperty(exception), new AssertionFailureProperty("5", "2")]);

        Assert.AreEqual("5", details.Expected);
        Assert.AreEqual("2", details.Actual);
    }

    [TestMethod]
    public void GetTestNodeDetails_WhenAssertionFailurePropertyIsOneSided_DoesNotSpliceInExceptionData()
    {
        // The property is authoritative as a whole: a half taken from the property and the other half from a
        // stale Exception.Data entry would render a diff that never existed.
        var exception = new InvalidOperationException("boom");
        exception.Data["assert.expected"] = "legacy expected";
        exception.Data["assert.actual"] = "legacy actual";

        DotnetTestDataConsumer.TestNodeDetails details = InvokeGetTestNodeDetails(
            [new FailedTestNodeStateProperty(exception), new AssertionFailureProperty("5", null)]);

        Assert.AreEqual("5", details.Expected);
        Assert.IsNull(details.Actual);
    }

    [TestMethod]
    public void GetTestNodeDetails_WhenFailedWithAssertData_PopulatesExpectedAndActual()
    {
        // Exercises the production extraction path (Exception.Data["assert.expected"/"assert.actual"]) that the
        // serializer round-trip tests bypass by constructing FailedTestResultMessage directly. Without this a
        // regression in the producer would leave every forwarded pipe payload null while those tests still pass.
        var exception = new InvalidOperationException("boom");
        exception.Data["assert.expected"] = "the expected";
        exception.Data["assert.actual"] = "the actual";

        DotnetTestDataConsumer.TestNodeDetails details = InvokeGetTestNodeDetails(new FailedTestNodeStateProperty(exception));

        Assert.AreEqual(TestStates.Failed, details.State);
        Assert.AreEqual("the expected", details.Expected);
        Assert.AreEqual("the actual", details.Actual);
    }

    [TestMethod]
    public void GetTestNodeDetails_WhenPassed_DoesNotPopulateExpectedOrActual()
    {
        DotnetTestDataConsumer.TestNodeDetails details = InvokeGetTestNodeDetails(PassedTestNodeStateProperty.CachedInstance);

        Assert.AreEqual(TestStates.Passed, details.State);
        Assert.IsNull(details.Expected);
        Assert.IsNull(details.Actual);
    }

    [TestMethod]
    public void GetTestNodeDetails_WhenExecutionCompleted_ReturnsDiscoveredWithoutOutcome()
    {
        DotnetTestDataConsumer.TestNodeDetails details = InvokeGetTestNodeDetails(TestNodeExecutionCompletedProperty.CachedInstance);

        Assert.AreEqual(TestStates.Discovered, details.State);
        Assert.IsNull(details.Duration);
        Assert.IsNull(details.Exceptions);
        Assert.IsNull(details.Expected);
        Assert.IsNull(details.Actual);
    }

    [TestMethod]
    public void GetTestNodeDetails_WhenErroredWithAssertData_DoesNotPopulateExpectedOrActual()
    {
        // Only failed tests carry the assertion diff, mirroring TerminalOutputDevice's single-assembly behavior;
        // error/timeout/cancelled states must not surface expected/actual even when their exception carries the data.
        var exception = new InvalidOperationException("boom");
        exception.Data["assert.expected"] = "the expected";
        exception.Data["assert.actual"] = "the actual";

        DotnetTestDataConsumer.TestNodeDetails details = InvokeGetTestNodeDetails(new ErrorTestNodeStateProperty(exception));

        Assert.AreEqual(TestStates.Error, details.State);
        Assert.IsNull(details.Expected);
        Assert.IsNull(details.Actual);
    }

    [TestMethod]
    public void GetTestNodeDetails_WhenSupersededRetryAttemptFailed_PopulatesRetryAttemptNumberAndIsSuperseded()
    {
        DotnetTestDataConsumer.TestNodeDetails details = InvokeGetTestNodeDetails(
            [new FailedTestNodeStateProperty("boom"), new RetryAttemptProperty(1, isSuperseded: true)]);

        Assert.AreEqual(TestStates.Failed, details.State);
        Assert.AreEqual(1, details.RetryAttemptNumber);
        Assert.IsTrue(details.IsSuperseded);
    }

    [TestMethod]
    public void GetTestNodeDetails_WhenFinalRetryAttemptPassed_PopulatesRetryAttemptNumberAndIsSupersededFalse()
    {
        DotnetTestDataConsumer.TestNodeDetails details = InvokeGetTestNodeDetails(
            [PassedTestNodeStateProperty.CachedInstance, new RetryAttemptProperty(2, isSuperseded: false)]);

        Assert.AreEqual(TestStates.Passed, details.State);
        Assert.AreEqual(2, details.RetryAttemptNumber);
        Assert.IsFalse(details.IsSuperseded);
    }

    [TestMethod]
    public void GetTestNodeDetails_WhenNoRetryAttemptProperty_DoesNotPopulateRetryAttemptNumberOrIsSuperseded()
    {
        DotnetTestDataConsumer.TestNodeDetails details = InvokeGetTestNodeDetails(PassedTestNodeStateProperty.CachedInstance);

        Assert.IsNull(details.RetryAttemptNumber);
        Assert.IsNull(details.IsSuperseded);
    }

    [TestMethod]
    public void CreateFileArtifactMessages_FromSessionFileArtifact_PreservesKind()
    {
        // Exercises the producer-to-wire mapping the serializer round-trip tests bypass (they start from
        // an already-populated FileArtifactMessage). Without this a regression that dropped the Kind here
        // would break post-processing grouping while every serializer test stayed green.
        var artifact = new SessionFileArtifact(new SessionUid("session"), new FileInfo("/path/a.trx"), "a.trx", "desc", "microsoft.testing.trx");

        FileArtifactMessages messages = DotnetTestDataConsumer.CreateFileArtifactMessages("exec-1", artifact);

        Assert.AreEqual("exec-1", messages.ExecutionId);
        Assert.HasCount(1, messages.FileArtifacts);
        Assert.AreEqual("microsoft.testing.trx", messages.FileArtifacts[0].Kind);
        Assert.AreEqual("session", messages.FileArtifacts[0].SessionUid);
    }

    [TestMethod]
    public void CreateFileArtifactMessages_FromSessionFileArtifactWithoutKind_SendsNullKind()
    {
        var artifact = new SessionFileArtifact(new SessionUid("session"), new FileInfo("/path/a.txt"), "a.txt");

        FileArtifactMessages messages = DotnetTestDataConsumer.CreateFileArtifactMessages("exec-1", artifact);

        Assert.IsNull(messages.FileArtifacts[0].Kind);
    }

    [TestMethod]
    public void CreateFileArtifactMessages_FromFileArtifact_PreservesKind()
    {
        var artifact = new FileArtifact(new FileInfo("/path/a.trx"), "a.trx", "desc", "microsoft.testing.trx");

        FileArtifactMessages messages = DotnetTestDataConsumer.CreateFileArtifactMessages("exec-1", artifact);

        Assert.HasCount(1, messages.FileArtifacts);
        Assert.AreEqual("microsoft.testing.trx", messages.FileArtifacts[0].Kind);
    }

    [TestMethod]
    public void CreateFileArtifactMessages_FromFileArtifactWithoutKind_SendsNullKind()
    {
        var artifact = new FileArtifact(new FileInfo("/path/a.txt"), "a.txt");

        FileArtifactMessages messages = DotnetTestDataConsumer.CreateFileArtifactMessages("exec-1", artifact);

        Assert.IsNull(messages.FileArtifacts[0].Kind);
    }

    private static DotnetTestDataConsumer.TestNodeDetails InvokeGetTestNodeDetails(IProperty stateProperty)
        => InvokeGetTestNodeDetails([stateProperty]);

    private static DotnetTestDataConsumer.TestNodeDetails InvokeGetTestNodeDetails(IProperty[] properties)
    {
        TestNodeUpdateMessage testNodeUpdateMessage = new(new SessionUid("session"), new TestNode
        {
            Uid = new TestNodeUid("uid"),
            DisplayName = "DisplayName",
            Properties = new PropertyBag(properties),
        });

        MethodInfo getTestNodeDetails = typeof(DotnetTestDataConsumer).GetMethod("GetTestNodeDetails", BindingFlags.Static | BindingFlags.NonPublic)!;
        return Assert.IsInstanceOfType<DotnetTestDataConsumer.TestNodeDetails>(getTestNodeDetails.Invoke(null, [testNodeUpdateMessage]));
    }

    private static TimingProperty CreateTimingProperty()
        => new(new TimingInfo(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, TimeSpan.FromSeconds(1)));
}
