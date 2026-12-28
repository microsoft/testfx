// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Runtime.Serialization;

using AwesomeAssertions;

using Microsoft.Testing.Extensions.TrxReport.Abstractions;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.OutputDevice;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.Telemetry;
using Microsoft.Testing.Platform.TestHost;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Resources;
#if NETCOREAPP && !WIN_UI
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.TestingPlatformAdapter;
#endif
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using TestFramework.ForTestingMSTest;

using NativeConfiguration = Microsoft.Testing.Platform.Configurations.IConfiguration;
using NativeServiceProvider = Microsoft.Testing.Platform.Services.ServiceProvider;
using TestSessionContext = Microsoft.Testing.Platform.TestHost.TestSessionContext;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests;

public sealed class MSTestTestFrameworkContinuationTests : TestContainer
{
    public async Task NativeDiscoveryUnfoldsRowsThatCannotBeSerialized()
    {
        using var harness = new NativeHarness();
        await harness.OpenAsync();
        await harness.DiscoverAsync(nameof(NativeCoverageFixture.InProcessRow));
        await harness.CloseAsync();

        TestNodeUpdateMessage row = harness.Messages.OfType<TestNodeUpdateMessage>().Should().ContainSingle().Which;
        row.TestNode.DisplayName.Should().Be("in-process row");
        row.TestNode.Properties.Any<DiscoveredTestNodeStateProperty>().Should().BeTrue();
    }

    public async Task DiscoveryEmitsTrxCategoriesOnlyWhenTheHostSupportsTrx()
    {
        foreach (bool supportsTrx in new[] { false, true })
        {
            var trx = new Mock<ITrxReportCapability>();
            trx.SetupGet(value => value.IsSupported).Returns(supportsTrx);
            using var harness = new NativeHarness(trx: trx.Object);
            await harness.OpenAsync();
            await harness.DiscoverAsync(nameof(NativeCoverageFixture.Succeeds));

            TestNode node = harness.Messages.OfType<TestNodeUpdateMessage>().Single().TestNode;
            node.DisplayName.Should().Be(nameof(NativeCoverageFixture.Succeeds));
            if (supportsTrx)
            {
                TrxCategoriesProperty categories = node.Properties.Single<TrxCategoriesProperty>();
                categories.Categories.Should().Equal("native");
            }
            else
            {
                node.Properties.SingleOrDefault<TrxCategoriesProperty>().Should().BeNull();
            }

            await harness.CloseAsync();
        }
    }

    public async Task DiscoveryWithoutCommandLineSettingsDoesNotWarnAboutRunSettingsMigration()
    {
        using var harness = new NativeHarness();
        harness.ClearRunSettingsOption();
        await harness.OpenAsync();
        await harness.DiscoverAsync(nameof(NativeCoverageFixture.Succeeds));

        harness.Messages.OfType<TestNodeUpdateMessage>().Should().ContainSingle()
            .Which.TestNode.DisplayName.Should().Be(nameof(NativeCoverageFixture.Succeeds));
        Mock.Get(harness.Services.GetOutputDevice()).Verify(
            output => output.DisplayAsync(
                It.IsAny<IOutputDeviceDataProducer>(),
                It.Is<WarningMessageOutputDeviceData>(data => data.Message == PlatformAdapterResources.RunSettingsMigrationWarning),
                It.IsAny<CancellationToken>()),
            Times.Never);
        await harness.CloseAsync();
    }

    public async Task DiscoveryAndRunWarnAboutRunSettingsMigrationOnlyOnFirstRequest()
    {
        using var harness = new NativeHarness();
        await harness.OpenAsync();
        await harness.DiscoverAsync(nameof(NativeCoverageFixture.Succeeds));
        VerifyMigrationWarningWasReportedOnce();

        await harness.RunAsync(harness.Filter(nameof(NativeCoverageFixture.Succeeds)));
        VerifyMigrationWarningWasReportedOnce();
        await harness.CloseAsync();

        void VerifyMigrationWarningWasReportedOnce()
            => Mock.Get(harness.Services.GetOutputDevice()).Verify(
                output => output.DisplayAsync(
                    It.IsAny<IOutputDeviceDataProducer>(),
                    It.Is<WarningMessageOutputDeviceData>(data => data.Message == PlatformAdapterResources.RunSettingsMigrationWarning),
                    It.IsAny<CancellationToken>()),
                Times.Once);
    }

    public async Task DisposingAFrameworkReleasesItsPendingStop()
    {
        var stopCapability = MSTestGracefulStopTestExecutionCapability.Create();
        stopCapability.NotifyTestExecutionCompleted();
        using var harness = new NativeHarness(stopCapability: stopCapability);
        var nextRun = MSTestGracefulStopTestExecutionCapability.Create();
        try
        {
            (await harness.StopCapability.TryStopTestExecutionAsync(CancellationToken.None)).Should().BeTrue();
            PlatformServiceProvider.Instance.IsGracefulStopRequested.Should().BeTrue();

            harness.Framework.Dispose();

            (await harness.StopCapability.TryStopTestExecutionAsync(CancellationToken.None)).Should().BeFalse();
            Func<Task> execute = () => harness.DiscoverAsync(nameof(NativeCoverageFixture.Succeeds));
            await execute.Should().ThrowExactlyAsync<ObjectDisposedException>();
            harness.Messages.Should().BeEmpty();
            nextRun.NotifyTestExecutionPending();
            nextRun.NotifyTestExecutionStarting();
            PlatformServiceProvider.Instance.IsGracefulStopRequested.Should().BeFalse();
        }
        finally
        {
            harness.StopCapability.NotifyTestExecutionCompleted();
            nextRun.NotifyTestExecutionCompleted();
        }
    }

    public async Task SessionLifecycleRejectsDuplicatesAndAlwaysCompletesRequests()
    {
        using var harness = new NativeHarness();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Action createCanceled = () => _ = harness.Framework.CreateTestSessionAsync(new(harness.Session, canceled.Token));
        createCanceled.Should().ThrowExactly<OperationCanceledException>().Which.CancellationToken.Should().Be(canceled.Token);
        (await harness.Framework.CreateTestSessionAsync(new(harness.Session, CancellationToken.None))).IsSuccess.Should().BeTrue();
        (await harness.Framework.IsEnabledAsync()).Should().BeTrue();

        Action duplicate = () => _ = harness.Framework.CreateTestSessionAsync(new(new SessionUid("duplicate"), CancellationToken.None));
        duplicate.Should().ThrowExactly<InvalidOperationException>().WithMessage(
            string.Format(CultureInfo.CurrentCulture, PlatformAdapterResources.VSTestBridgedTestFrameworkSessionAlreadyCreatedErrorMessage, harness.Session.Value));

        var notifier = new Mock<IExecuteRequestCompletionNotifier>();
        var unsupported = new UnsupportedRequest();
        Func<Task> execute = () => harness.Framework.ExecuteRequestAsync(new(unsupported, harness.Bus.Object, notifier.Object, CancellationToken.None));
        (await execute.Should().ThrowExactlyAsync<NotSupportedException>()).WithMessage(
            $"The native MSTest framework does not support requests of type '{typeof(UnsupportedRequest)}'.");
        notifier.Verify(value => value.Complete(), Times.Once);
        harness.Messages.Should().BeEmpty();
        (await harness.Framework.CloseTestSessionAsync(new(harness.Session, CancellationToken.None))).IsSuccess.Should().BeTrue();
    }

#pragma warning disable TPEXP // Exercise the native framework's experimental progress producer.
    public async Task DiscoveryAndRunPublishExactSelectedNodes()
    {
        using var harness = new NativeHarness();
        await harness.OpenAsync();
        await harness.DiscoverAsync(nameof(NativeCoverageFixture.Succeeds));
        TestNodeUpdateMessage discovered = harness.Messages.OfType<TestNodeUpdateMessage>().Single();
        discovered.TestNode.DisplayName.Should().Be("Succeeds");
        discovered.TestNode.Properties.Any<DiscoveredTestNodeStateProperty>().Should().BeTrue();
        discovered.SessionUid.Should().Be(harness.Session);
        harness.Messages.Clear();

        PlatformServiceProvider.Instance.IsGracefulStopRequested = true;
        await harness.RunAsync(new TestNodeUidListFilter([discovered.TestNode.Uid]));

        PlatformServiceProvider.Instance.IsGracefulStopRequested.Should().BeFalse();
        TestNodeUpdateMessage[] nodes = harness.Messages.OfType<TestNodeUpdateMessage>().ToArray();
        nodes.Should().HaveCount(2);
        nodes[0].TestNode.Uid.Should().Be(discovered.TestNode.Uid);
        nodes[0].TestNode.Properties.Any<InProgressTestNodeStateProperty>().Should().BeTrue();
        nodes[1].TestNode.Uid.Should().Be(discovered.TestNode.Uid);
        nodes[1].TestNode.Properties.Any<PassedTestNodeStateProperty>().Should().BeTrue();
        nodes[1].TestNode.DisplayName.Should().Be("Succeeds");
        harness.Notifier.Verify(value => value.Complete(), Times.Exactly(2));
        (await harness.StopCapability.TryStopTestExecutionAsync(CancellationToken.None)).Should().BeFalse();
        harness.Framework.DataTypesProduced.Should().Equal(typeof(TestNodeUpdateMessage), typeof(TestProgressMessage), typeof(SessionFileArtifact));
        Mock.Get(harness.Services.GetOutputDevice()).Verify(
            output => output.DisplayAsync(
                It.IsAny<IOutputDeviceDataProducer>(),
                It.Is<WarningMessageOutputDeviceData>(data => data.Message == "MSTest on Microsoft.Testing.Platform recommends testconfig.json instead of .runsettings. Existing .runsettings files remain supported. See https://learn.microsoft.com/dotnet/core/testing/unit-testing-mstest-configure."),
                It.IsAny<CancellationToken>()),
            Times.Once);
        await harness.CloseAsync();
    }

#if NETCOREAPP && !WIN_UI
    public async Task NativeRunsInspectCacheMetadataOnlyForSupportedRequests()
    {
        string? previousEnable = Environment.GetEnvironmentVariable(MSTestDiscoveryCache.EnableEnvironmentVariable);
        string? previousDisable = Environment.GetEnvironmentVariable(MSTestDiscoveryCache.DisableEnvironmentVariable);
        try
        {
            (string? EnableCacheValue, string? DisableCacheValue, string[]? ServerArguments, bool IncludeLegacyUid, bool ExpectCache)[] cases =
            [
                (null, null, ["jsonrpc"], false, false),
                ("1", null, ["jsonrpc"], false, true),
                ("true", null, ["jsonrpc"], false, true),
                ("1", "1", ["jsonrpc"], false, false),
                ("1", "true", ["jsonrpc"], false, false),
                ("1", "false", ["jsonrpc"], false, true),
                ("1", null, ["dotnettestcli"], false, false),
                ("1", null, null, false, true),
                ("1", null, [], false, true),
                ("1", null, ["jsonrpc"], true, false),
            ];
            foreach ((string? enableCacheValue, string? disableCacheValue, string[]? serverArguments, bool includeLegacyUid, bool expectCache) in cases)
            {
                Environment.SetEnvironmentVariable(MSTestDiscoveryCache.EnableEnvironmentVariable, enableCacheValue);
                Environment.SetEnvironmentVariable(MSTestDiscoveryCache.DisableEnvironmentVariable, disableCacheValue);
                var assembly = new Mock<Assembly>();
                assembly.SetupGet(value => value.Location).Returns(typeof(NativeCoverageFixture).Assembly.Location);
                assembly.Setup(value => value.GetCustomAttributesData()).Returns(Array.Empty<CustomAttributeData>());
                using var cache = new MSTestDiscoveryCache();
                using var harness = new NativeHarness(assemblies: () => [assembly.Object]);
                harness.SetServerArguments(serverArguments);
                harness.Framework.DiscoveryCache = cache;
                await harness.OpenAsync();
                await harness.DiscoverAsync(nameof(NativeCoverageFixture.Succeeds));
                TestNodeUid discoveredUid = harness.Messages.OfType<TestNodeUpdateMessage>().Single().TestNode.Uid;
                Guid.TryParse(discoveredUid.Value, out _).Should().BeTrue();
                harness.Messages.Clear();

                TestNodeUid[] selected = includeLegacyUid ? [discoveredUid, new("legacy.uid")] : [discoveredUid];
                await harness.RunAsync(new TestNodeUidListFilter(selected));

                TestNode passed = harness.Messages.OfType<TestNodeUpdateMessage>()
                    .Single(message => message.TestNode.Properties.Any<PassedTestNodeStateProperty>()).TestNode;
                passed.Uid.Should().Be(discoveredUid);
                assembly.Verify(value => value.GetCustomAttributesData(), expectCache ? Times.Once() : Times.Never());
                await harness.CloseAsync();
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(MSTestDiscoveryCache.EnableEnvironmentVariable, previousEnable);
            Environment.SetEnvironmentVariable(MSTestDiscoveryCache.DisableEnvironmentVariable, previousDisable);
        }
    }
#endif

    public async Task RunPublishesSealedProgressForSelectedTests()
    {
        using var harness = new NativeHarness();
        await harness.OpenAsync();

        await harness.RunAsync(harness.Filter(nameof(NativeCoverageFixture.Succeeds), nameof(NativeCoverageFixture.Fails)));

        harness.Messages.OfType<TestProgressMessage>()
            .Select(progress => (progress.SessionUid, progress.CompletedUnits, progress.TotalUnits, progress.IsPlanSealed))
            .Should().Equal((harness.Session, 0L, 2L, true), (harness.Session, 1L, 2L, true), (harness.Session, 2L, 2L, true));
        TestNodeUpdateMessage[] completed = harness.Messages.OfType<TestNodeUpdateMessage>()
            .Where(message => !message.TestNode.Properties.Any<InProgressTestNodeStateProperty>()).ToArray();
        completed.Should().HaveCount(2);
        completed.Single(message => message.TestNode.DisplayName == nameof(NativeCoverageFixture.Succeeds))
            .TestNode.Properties.Any<PassedTestNodeStateProperty>().Should().BeTrue();
        completed.Single(message => message.TestNode.DisplayName == nameof(NativeCoverageFixture.Fails))
            .TestNode.Properties.Any<FailedTestNodeStateProperty>().Should().BeTrue();
        await harness.CloseAsync();
    }

    public async Task RunPublishesOneProgressIncrementForFoldedResults()
    {
        using var harness = new NativeHarness();
        await harness.OpenAsync();

        await harness.RunAsync(harness.Filter(nameof(NativeCoverageFixture.FoldedRows), nameof(NativeCoverageFixture.Succeeds)));

        TestProgressMessage[] progress = harness.Messages.OfType<TestProgressMessage>().ToArray();
        progress.Select(message => (message.SessionUid, message.CompletedUnits, message.TotalUnits, message.IsPlanSealed))
            .Should().Equal(
                (harness.Session, 0L, 2L, true),
                (harness.Session, 1L, 2L, true),
                (harness.Session, 2L, 2L, true));

        TestNodeUpdateMessage[] results = harness.Messages.OfType<TestNodeUpdateMessage>()
            .Where(message =>
                message.TestNode.Properties.Any<PassedTestNodeStateProperty>()
                || message.TestNode.Properties.Any<FailedTestNodeStateProperty>())
            .ToArray();
        results.Should().HaveCount(3);
        results.Single(message => message.TestNode.DisplayName == nameof(NativeCoverageFixture.Succeeds))
            .TestNode.Properties.Any<PassedTestNodeStateProperty>().Should().BeTrue();

        TestNodeUpdateMessage[] foldedResults = results
            .Where(message => message.TestNode.DisplayName.StartsWith(nameof(NativeCoverageFixture.FoldedRows), StringComparison.Ordinal))
            .ToArray();
        foldedResults.Should().HaveCount(2);
        foldedResults.Select(message => message.TestNode.DisplayName).Distinct().Should().HaveCount(2);
        foldedResults.Should().OnlyContain(message => message.TestNode.Properties.Any<PassedTestNodeStateProperty>());

        int foldedBatchLastResultIndex = foldedResults.Max(message => harness.Messages.IndexOf(message));
        int foldedBatchProgressIndex = harness.Messages.FindIndex(message =>
            message is TestProgressMessage progressMessage && progressMessage.CompletedUnits == 2);
        foldedBatchProgressIndex.Should().BeGreaterThan(foldedBatchLastResultIndex);
        await harness.CloseAsync();
    }

    public async Task RunWithNoSelectedTestsPublishesSealedEmptyPlan()
    {
        using var harness = new NativeHarness();
        await harness.OpenAsync();

        await harness.RunAsync(harness.Filter("NoSuchMethod"));

        harness.Messages.OfType<TestProgressMessage>()
            .Select(progress => (progress.SessionUid, progress.CompletedUnits, progress.TotalUnits, progress.IsPlanSealed))
            .Should().Equal((harness.Session, 0L, 0L, true));
        harness.Messages.OfType<TestNodeUpdateMessage>().Should().BeEmpty();
        harness.Notifier.Verify(value => value.Complete(), Times.Once);
        await harness.CloseAsync();
    }
#pragma warning restore TPEXP

    public async Task PublishedResultFilesSurviveFrameworkAndServiceDisposal()
    {
        foreach (bool missingFirst in new[] { false, true })
        {
            using var harness = new NativeHarness();
            string source = Path.Combine(harness.Directory, "original.bin");
            string missing = Path.Combine(harness.Directory, "missing.bin");
            byte[] bytes = [0, 17, 128, 255, 42];
            File.WriteAllBytes(source, bytes);
            harness.SetRunSettings(new XDocument(
                new XElement(
                    "RunSettings",
                    new XElement("MSTest", new XElement("DeploymentEnabled", false)),
                    new XElement("RunConfiguration", new XElement("DisableAppDomain", true)),
                    new XElement(
                        "TestRunParameters",
                        new XElement("Parameter", new XAttribute("name", "attachment"), new XAttribute("value", missingFirst ? missing : source)),
                        new XElement("Parameter", new XAttribute("name", "missing"), new XAttribute("value", missingFirst ? source : missing))))).ToString());
            await harness.OpenAsync();

            await harness.RunAsync(harness.Filter(nameof(NativeCoverageFixture.AttachesFiles)));

            TestNodeUpdateMessage result = harness.Messages.OfType<TestNodeUpdateMessage>()
                .Single(message => !message.TestNode.Properties.Any<InProgressTestNodeStateProperty>());
            result.TestNode.Properties.Any<PassedTestNodeStateProperty>().Should().BeTrue();
            FileArtifactProperty[] artifacts = result.TestNode.Properties.OfType<FileArtifactProperty>().ToArray();
            artifacts.Should().HaveCount(2);
            string staged = artifacts.Single(artifact => artifact.FileInfo.Name == "original.bin").FileInfo.FullName;
            staged.Should().NotBe(source);
            Path.GetFileName(staged).Should().Be("original.bin");
            File.ReadAllBytes(staged).Should().Equal(bytes);
            FileArtifactProperty missingArtifact = artifacts.Single(artifact => artifact.FileInfo.Name == "missing.bin");
            missingArtifact.FileInfo.FullName.Should().Be(missing);
            missingArtifact.FileInfo.Exists.Should().BeFalse();

            await harness.CloseAsync();
            harness.Framework.Dispose();
            harness.Framework.Dispose();
            File.Exists(staged).Should().BeTrue("published result files outlive framework disposal");
            File.ReadAllBytes(source).Should().Equal(bytes);
            foreach (IDisposable cleanup in harness.Services.Services.OfType<IDisposable>())
            {
                cleanup.Dispose();
                cleanup.Dispose();
            }

            File.Exists(staged).Should().BeTrue("published result files outlive service disposal");
            File.ReadAllBytes(staged).Should().Equal(bytes);
            string resultDirectory = Directory.GetDirectories(harness.Directory, "MSTest-*").Single();
            Path.GetFileName(resultDirectory).Should().MatchRegex(@"^MSTest-[0-9a-f]{20}$");
        }
    }

    public async Task NativeRunDoesNotCaptureTheCallerSynchronizationContext()
    {
        var publicationTimeout = TimeSpan.FromSeconds(15);
        var requestCleanupTimeout = TimeSpan.FromSeconds(30);
        using var harness = new NativeHarness();
        await harness.OpenAsync();
        var published = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Bus.Setup(value => value.PublishAsync(It.IsAny<IDataProducer>(), It.IsAny<IData>()))
            .Returns<IDataProducer, IData>((_, message) =>
            {
                if (message is TestNodeUpdateMessage)
                {
                    published.TrySetResult(true);
                    return release.Task;
                }

                return Task.CompletedTask;
            });

        var context = new RecordingSynchronizationContext();
        SynchronizationContext? previousContext = SynchronizationContext.Current;
        Task request;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            request = harness.RunAsync(harness.Filter(nameof(NativeCoverageFixture.Succeeds)));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        try
        {
            Task completed = await Task.WhenAny(published.Task, request).WaitAsync(publicationTimeout);
            completed.Should().BeSameAs(published.Task);
            request.IsCompleted.Should().BeFalse("result publication has not been released");
        }
        finally
        {
            release.TrySetResult(true);
            await request.WaitAsync(requestCleanupTimeout);
        }

        harness.Notifier.Verify(value => value.Complete(), Times.Once);
        context.PostCount.Should().Be(0);
    }

    public async Task ClosingSessionWaitsForTheOutstandingRequest()
    {
        var publicationTimeout = TimeSpan.FromSeconds(15);
        var requestCleanupTimeout = TimeSpan.FromSeconds(30);
        using var harness = new NativeHarness();
        await harness.OpenAsync();
        var published = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Bus.Setup(value => value.PublishAsync(It.IsAny<IDataProducer>(), It.IsAny<IData>()))
            .Callback(() => published.TrySetResult(null))
            .Returns(release.Task);

        var context = new RecordingSynchronizationContext();
        SynchronizationContext? previousContext = SynchronizationContext.Current;
        Task request;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            request = harness.DiscoverAsync(nameof(NativeCoverageFixture.Succeeds));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        Task<CloseTestSessionResult>? close = null;
        using var closeCancellation = new CancellationTokenSource();
        bool closeWaited = false;
        try
        {
            if (await Task.WhenAny(published.Task, request).WaitAsync(publicationTimeout) == published.Task)
            {
                closeCancellation.CancelAfter(requestCleanupTimeout);
                previousContext = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(context);
                try
                {
                    close = harness.Framework.CloseTestSessionAsync(new(harness.Session, closeCancellation.Token));
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(previousContext);
                }

                closeWaited = !close.IsCompleted;
            }
        }
        finally
        {
            release.TrySetResult(null);
            await request.WaitAsync(requestCleanupTimeout);
        }

        close.Should().NotBeNull("discovery must reach the publication gate before it completes");
        if (close is null)
        {
            throw new InvalidOperationException("Discovery did not reach the publication gate before it completed.");
        }

        (await close).IsSuccess.Should().BeTrue();
        closeWaited.Should().BeTrue("closing the session must wait for outstanding publication");
        harness.Notifier.Verify(value => value.Complete(), Times.Once);
        context.PostCount.Should().Be(0);
    }

    public async Task EmbeddedAssemblyIdentityUsesTheDocumentedFallback()
    {
        using var harness = new NativeHarness(() => [new EmbeddedAssembly("Embedded.Coverage")]);
        await harness.OpenAsync();
        Func<Task> loadMissing = () => harness.DiscoverAsync(nameof(NativeCoverageFixture.Succeeds));
        FileNotFoundException missing = (await loadMissing.Should().ThrowExactlyAsync<FileNotFoundException>()).Which;
#if NETFRAMEWORK || WIN_UI
        missing.Message.Should().Contain("Embedded.Coverage.dll");
#else
        missing.FileName.Should().StartWith("Embedded.Coverage");
#endif
        harness.Messages.Should().BeEmpty();
        harness.Notifier.Verify(value => value.Complete(), Times.Once);

        using var unnamed = new NativeHarness(() => [new EmbeddedAssembly(null)]);
        await unnamed.OpenAsync();
        Func<Task> discover = () => unnamed.DiscoverAsync(nameof(NativeCoverageFixture.Succeeds));
        (await discover.Should().ThrowExactlyAsync<InvalidOperationException>()).WithMessage("Cannot determine the name of assembly 'embedded'.");
        unnamed.Notifier.Verify(value => value.Complete(), Times.Once);
    }

    public async Task DisposalPreservesOpenPublishedAttachmentsWithoutWarnings()
    {
        using var harness = new NativeHarness();
        string source = Path.Combine(harness.Directory, "locked-source.bin");
        string missing = Path.Combine(harness.Directory, "missing.bin");
        File.WriteAllBytes(source, [17, 23, 42]);
        harness.SetRunSettings(new XDocument(
            new XElement(
                "RunSettings",
                new XElement("MSTest", new XElement("DeploymentEnabled", false)),
                new XElement("RunConfiguration", new XElement("DisableAppDomain", true)),
                new XElement(
                    "TestRunParameters",
                    new XElement("Parameter", new XAttribute("name", "attachment"), new XAttribute("value", source)),
                    new XElement("Parameter", new XAttribute("name", "missing"), new XAttribute("value", missing))))).ToString());
        var logger = Mock.Get(harness.Services.Services.OfType<ILoggerFactory>().Single().CreateLogger("mstest-trace"));
        List<string> warnings = [];
        logger.Setup(value => value.Log(
            LogLevel.Warning, It.IsAny<string>(), It.IsAny<Exception?>(), It.IsAny<Func<string, Exception?, string>>()))
            .Callback<LogLevel, string, Exception?, Func<string, Exception?, string>>(
                (_, state, exception, formatter) => warnings.Add(formatter(state, exception)));
        await harness.OpenAsync();
        await harness.RunAsync(harness.Filter(nameof(NativeCoverageFixture.AttachesFiles)));
        string staged = harness.Messages.OfType<TestNodeUpdateMessage>()
            .SelectMany(message => message.TestNode.Properties.OfType<FileArtifactProperty>())
            .Single(artifact => artifact.FileInfo.Name == "locked-source.bin").FileInfo.FullName;
        await harness.CloseAsync();

        using (var held = new FileStream(staged, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            harness.Framework.Dispose();
            File.Exists(staged).Should().BeTrue();
            warnings.Should().BeEmpty();

            foreach (IDisposable cleanup in harness.Services.Services.OfType<IDisposable>())
            {
                cleanup.Dispose();
                cleanup.Dispose();
            }

            File.Exists(staged).Should().BeTrue();
            warnings.Should().BeEmpty();
        }

        File.ReadAllBytes(staged).Should().Equal(17, 23, 42);
        File.ReadAllBytes(source).Should().Equal(17, 23, 42);
    }

    public async Task FailedResultFileCopiesRemainEligibleForCleanup()
    {
        using var harness = new NativeHarness();
        string missing = Path.Combine(harness.Directory, "missing.bin");
        harness.SetRunSettings(new XDocument(
            new XElement(
                "RunSettings",
                new XElement("MSTest", new XElement("DeploymentEnabled", false)),
                new XElement("RunConfiguration", new XElement("DisableAppDomain", true)),
                new XElement(
                    "TestRunParameters",
                    new XElement("Parameter", new XAttribute("name", "attachment"), new XAttribute("value", missing)),
                    new XElement("Parameter", new XAttribute("name", "missing"), new XAttribute("value", missing))))).ToString());
        var logger = Mock.Get(harness.Services.Services.OfType<ILoggerFactory>().Single().CreateLogger("mstest-trace"));
        List<string> warnings = [];
        logger.Setup(value => value.Log(
            LogLevel.Warning, It.IsAny<string>(), It.IsAny<Exception?>(), It.IsAny<Func<string, Exception?, string>>()))
            .Callback<LogLevel, string, Exception?, Func<string, Exception?, string>>(
                (_, state, exception, formatter) => warnings.Add(formatter(state, exception)));
        await harness.OpenAsync();
        await harness.RunAsync(harness.Filter(nameof(NativeCoverageFixture.AttachesFiles)));
        await harness.CloseAsync();
        FileArtifactProperty[] artifacts = harness.Messages.OfType<TestNodeUpdateMessage>()
            .SelectMany(message => message.TestNode.Properties.OfType<FileArtifactProperty>())
            .ToArray();
        artifacts.Should().HaveCount(2);
        artifacts.Should().OnlyContain(artifact => artifact.FileInfo.FullName == missing && !artifact.FileInfo.Exists);
        string resultDirectory = Directory.GetDirectories(harness.Directory, "MSTest-*").Single();
        string heldPath = Path.Combine(resultDirectory, "cleanup-lock.bin");
        File.WriteAllBytes(heldPath, [17, 23, 42]);

#if NETCOREAPP
        if (OperatingSystem.IsLinux())
        {
            UnixFileMode originalMode = File.GetUnixFileMode(resultDirectory);
            File.SetUnixFileMode(resultDirectory, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            try
            {
                harness.Framework.Dispose();
                harness.Framework.Dispose();

                if (File.Exists(heldPath))
                {
                    warnings.Should().ContainSingle()
                        .Which.Should().StartWith($"Failed to delete result-file staging directory '{resultDirectory}': ");
                }
                else
                {
                    // A privileged host can delete the contents despite the directory mode.
                    warnings.Should().BeEmpty();
                }
            }
            finally
            {
                if (Directory.Exists(resultDirectory))
                {
                    File.SetUnixFileMode(resultDirectory, originalMode);
                }
            }

            foreach (IDisposable cleanup in harness.Services.Services.OfType<IDisposable>())
            {
                cleanup.Dispose();
            }

            Directory.GetDirectories(harness.Directory, "MSTest-*").Should().BeEmpty();
            return;
        }
#endif

        using (var held = new FileStream(heldPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            foreach (IDisposable cleanup in harness.Services.Services.OfType<IDisposable>())
            {
                cleanup.Dispose();
                cleanup.Dispose();
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                File.Exists(heldPath).Should().BeTrue();
                warnings.Should().ContainSingle();
                warnings[0].Should().StartWith("Failed to delete result-file staging directory '").And.Contain("IOException");
            }
            else
            {
                File.Exists(heldPath).Should().BeFalse();
                warnings.Should().BeEmpty();
            }
        }

        harness.Framework.Dispose();
        harness.Framework.Dispose();
        Directory.GetDirectories(harness.Directory, "MSTest-*").Should().BeEmpty();
        File.Exists(missing).Should().BeFalse();
    }

    public async Task NativeRunUsesTheRegisteredClassInstanceFactory()
    {
        using var harness = new NativeHarness();
        var factory = new Mock<ITestClassInstanceFactory>(MockBehavior.Strict);
        var lease = new Mock<ITestClassInstanceLease>();
        lease.SetupGet(value => value.Instance).Returns(new ServiceActivatedCoverageFixture("from factory"));
        lease.SetupGet(value => value.RequiresCleanup).Returns(true);
        lease.Setup(value => value.DisposeAsync()).Returns(Task.CompletedTask);
        factory.Setup(value => value.CreateInstance(typeof(ServiceActivatedCoverageFixture), It.IsAny<TestContext>())).Returns(lease.Object);
        harness.Framework.TestClassInstanceFactory = factory.Object;
        var discoveryFilter = new TestNodeUidListFilter(
            [new TestNodeUid(typeof(ServiceActivatedCoverageFixture).FullName + "." + nameof(ServiceActivatedCoverageFixture.UsesInjectedService))]);

        await harness.OpenAsync();
        await harness.DiscoverAsync(discoveryFilter);
        TestNodeUpdateMessage discovery = harness.Messages.OfType<TestNodeUpdateMessage>().Should().ContainSingle().Which;
        discovery.TestNode.DisplayName.Should().Be("factory available during discovery");
        discovery.TestNode.Properties.Any<DiscoveredTestNodeStateProperty>().Should().BeTrue();
        factory.VerifyNoOtherCalls();
        harness.Messages.Clear();

        await harness.RunAsync(new TestNodeUidListFilter([discovery.TestNode.Uid]));

        TestNodeUpdateMessage[] nodes = harness.Messages.OfType<TestNodeUpdateMessage>().ToArray();
        nodes.Select(message => message.TestNode.Uid).Should().Equal(discovery.TestNode.Uid, discovery.TestNode.Uid);
        nodes[0].TestNode.Properties.Any<InProgressTestNodeStateProperty>().Should().BeTrue();
        nodes[1].TestNode.Properties.Any<PassedTestNodeStateProperty>().Should().BeTrue();
        factory.Verify(value => value.CreateInstance(typeof(ServiceActivatedCoverageFixture), It.IsAny<TestContext>()), Times.Once);
        lease.Verify(value => value.DisposeAsync(), Times.Once);
    }

    public void AdapterTraceUsesTheMSTestLogCategory()
    {
        var logger = new Mock<ILogger>();
        var loggerFactory = new Mock<ILoggerFactory>();
        loggerFactory.Setup(value => value.CreateLogger(It.IsAny<string>())).Returns(logger.Object);

        using var harness = new NativeHarness(loggerFactory: loggerFactory.Object);
        PlatformServiceProvider.Instance.AdapterTraceLogger.Info("adapter trace");

        loggerFactory.Verify(value => value.CreateLogger("mstest-trace"), Times.Once);
        logger.Invocations.Should().ContainSingle(invocation => invocation.Method.Name == nameof(ILogger.Log));
    }

    public void FrameworkRegistersMSTestActivityWithPlatformTelemetry()
    {
        var telemetry = new Mock<IPlatformOpenTelemetryService>();
        var activity = new Mock<IPlatformActivity>();
        telemetry.Setup(value => value.StartNonAmbientActivity("adapter-fixture", null, null)).Returns(activity.Object);

        using (var harness = new NativeHarness(telemetry: telemetry.Object))
        using (IMSTestActivity? scope = MSTestInstrumentation.StartActivity("adapter-fixture"))
        {
            scope.Should().NotBeNull();
        }

        activity.Verify(value => value.Dispose(), Times.Once);
    }

    internal static NativeServiceProvider CreateServices(string resultsDirectory, ICommandLineOptions options, IFileSystem fileSystem, ILoggerFactory? loggerFactory = null)
    {
        var configuration = new Mock<NativeConfiguration>();
        configuration.Setup(value => value[PlatformConfigurationConstants.PlatformResultDirectory]).Returns(resultsDirectory);
        configuration.Setup(value => value[PlatformConfigurationConstants.PlatformCurrentWorkingDirectory]).Returns(resultsDirectory);
        if (loggerFactory is null)
        {
            var fallbackLoggerFactory = new Mock<ILoggerFactory>();
            fallbackLoggerFactory.Setup(value => value.CreateLogger(It.IsAny<string>())).Returns(Mock.Of<ILogger>());
            loggerFactory = fallbackLoggerFactory.Object;
        }

        var services = new NativeServiceProvider();
        services.AddServices([
            configuration.Object, options, fileSystem, loggerFactory,
            Mock.Of<IOutputDevice>(), new ClientInfoService("unit-client", "1.0", new ClientCapabilitiesService(false)),
            Mock.Of<ITelemetryInformation>(), Mock.Of<IPlatformInformation>(),
        ]);
        return services;
    }

    private sealed class NativeHarness : IDisposable
    {
        private readonly IPlatformServiceProvider _previous;
        private readonly Mock<IFileSystem> _files = new();
        private readonly Mock<ICommandLineOptions> _options = new();

        internal NativeHarness(
            Func<IEnumerable<Assembly>>? assemblies = null,
            ITrxReportCapability? trx = null,
            MSTestGracefulStopTestExecutionCapability? stopCapability = null,
            ILoggerFactory? loggerFactory = null,
            IPlatformOpenTelemetryService? telemetry = null)
        {
            Directory = Path.Combine(Path.GetTempPath(), "native-adapter-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(Directory);
            _previous = PlatformServiceProvider.Instance;
            PlatformServiceProvider.Instance = null!;
            string[]? noArguments = null;
            _options.Setup(value => value.TryGetOptionArgumentList(It.IsAny<string>(), out noArguments)).Returns(false);
            Services = CreateServices(Directory, _options.Object, _files.Object, loggerFactory);
            if (telemetry is not null)
            {
                Services.AddServices([telemetry]);
            }

            StopCapability = stopCapability ?? MSTestGracefulStopTestExecutionCapability.Create();
            Framework = new(new MSTestExtension(), assemblies ?? (() => [typeof(NativeCoverageFixture).Assembly]), Services,
                trx is null ? new TestFrameworkCapabilities(StopCapability) : new TestFrameworkCapabilities(StopCapability, trx));
            Bus.Setup(value => value.PublishAsync(It.IsAny<IDataProducer>(), It.IsAny<IData>()))
                .Callback<IDataProducer, IData>((_, message) => Messages.Add(message)).Returns(Task.CompletedTask);
            SetRunSettings("<RunSettings><MSTest><DeploymentEnabled>false</DeploymentEnabled></MSTest><RunConfiguration><DisableAppDomain>true</DisableAppDomain></RunConfiguration></RunSettings>");
        }

        internal string Directory { get; }

        internal NativeServiceProvider Services { get; }

        internal MSTestTestFramework Framework { get; }

        internal MSTestGracefulStopTestExecutionCapability StopCapability { get; }

        internal SessionUid Session { get; } = new("native-coverage-session");

        internal Mock<IMessageBus> Bus { get; } = new();

        internal Mock<IExecuteRequestCompletionNotifier> Notifier { get; } = new();

        internal List<IData> Messages { get; } = [];

#if NETCOREAPP && !WIN_UI
        internal void SetServerArguments(string[]? arguments)
            => _options.Setup(value => value.TryGetOptionArgumentList("server", out arguments)).Returns(true);
#endif

        internal void SetRunSettings(string xml)
        {
            string[]? arguments = ["native.runsettings"];
            _options.Setup(value => value.TryGetOptionArgumentList("settings", out arguments)).Returns(true);
            _files.Setup(value => value.ExistFile("native.runsettings")).Returns(true);
            _files.Setup(value => value.ReadAllText("native.runsettings")).Returns(xml);
        }

        internal void ClearRunSettingsOption()
        {
            string[]? noArguments = null;
            _options.Setup(value => value.TryGetOptionArgumentList("settings", out noArguments)).Returns(false);
        }

        internal async Task OpenAsync()
            => (await Framework.CreateTestSessionAsync(new(Session, CancellationToken.None))).IsSuccess.Should().BeTrue();

        internal async Task CloseAsync()
            => (await Framework.CloseTestSessionAsync(new(Session, CancellationToken.None))).IsSuccess.Should().BeTrue();

        internal TestNodeUidListFilter Filter(params string[] methods)
            => new([.. methods.Select(method => new TestNodeUid(typeof(NativeCoverageFixture).FullName + "." + method))]);

        internal Task DiscoverAsync(string method)
            => DiscoverAsync(Filter(method));

        internal Task DiscoverAsync(ITestExecutionFilter filter)
            => Framework.ExecuteRequestAsync(new(
                new DiscoverTestExecutionRequest(new TestSessionContext(Session), filter),
                Bus.Object, Notifier.Object, CancellationToken.None));

        internal Task RunAsync(ITestExecutionFilter filter)
            => Framework.ExecuteRequestAsync(new(
                new RunTestExecutionRequest(new TestSessionContext(Session), filter),
                Bus.Object, Notifier.Object, CancellationToken.None));

        public void Dispose()
        {
            Framework.Dispose();
            MSTestInstrumentation.SetActivityFactory(null);
            MSTestSettings.Reset();
            PlatformServiceProvider.Instance = _previous;
            if (System.IO.Directory.Exists(Directory))
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
        }
    }

    private sealed class RecordingSynchronizationContext : SynchronizationContext
    {
        private int _postCount;

        internal int PostCount => Volatile.Read(ref _postCount);

        public override void Post(SendOrPostCallback callback, object? state)
        {
            Interlocked.Increment(ref _postCount);
            ThreadPool.QueueUserWorkItem(_ => callback(state));
        }
    }

    private sealed class UnsupportedRequest : IRequest
    {
        public TestSessionContext Session { get; } = new(new SessionUid("unsupported-session"));
    }

    private sealed class EmbeddedAssembly(string? name) : Assembly
    {
        public override string Location => string.Empty;

        public override AssemblyName GetName() => name is null ? new AssemblyName() : new AssemblyName(name);

        public override string ToString() => "embedded";
    }

    [TestClass]
    public sealed class ServiceActivatedCoverageFixture(string value)
    {
        public ServiceActivatedCoverageFixture()
            : this("default constructor")
        {
        }

        public static IEnumerable<TestDataRow<string>> ActivationRows()
        {
            string displayName = TestClassInstanceFactoryProvider.Current is null
                ? "factory unavailable during discovery"
                : "factory available during discovery";
            return [new("from factory") { DisplayName = displayName }];
        }

        [TestMethod(UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Unfold)]
        [DynamicData(nameof(ActivationRows))]
        public void UsesInjectedService(string expected) => value.Should().Be(expected);
    }

    [TestClass]
    public sealed class NativeCoverageFixture
    {
        public TestContext TestContext { get; set; } = null!;

        [TestMethod]
        [TestCategory("native")]
        public void Succeeds() => TestContext.WriteLine("native fixture completed");

        [TestMethod]
        public void Fails() => throw new InvalidOperationException("Expected progress fixture failure.");

        [TestMethod(UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Fold)]
        [DataRow("first")]
        [DataRow("second")]
        public void FoldedRows(string row) => TestContext.WriteLine(row);

        public static IEnumerable<TestDataRow<InProcessOnlyData>> InProcessRows()
            => [new(new InProcessOnlyData()) { DisplayName = "in-process row" }];

        [TestMethod(UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Unfold)]
        [DynamicData(nameof(InProcessRows))]
        public void InProcessRow(InProcessOnlyData row) => row.Reference.Should().BeSameAs(row);

        [TestMethod]
        public void AttachesFiles()
        {
            TestContext.AddResultFile((string)TestContext.Properties["attachment"]!);
            TestContext.AddResultFile((string)TestContext.Properties["missing"]!);
        }

        [DataContract]
        public sealed class InProcessOnlyData
        {
            public InProcessOnlyData() => Reference = this;

            [DataMember]
            public InProcessOnlyData Reference { get; set; }
        }
    }
}
