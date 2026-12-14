// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

extern alias ghactions;

using Microsoft.Testing.Extensions.AzureDevOpsReport;
using Microsoft.Testing.Extensions.Reporting;
using Microsoft.Testing.Extensions.UnitTests.Helpers;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.OutputDevice;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.TestHost;

using Moq;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class AzureDevOpsArtifactUploaderTests
{
    private const string ArtifactUploadOptionsRequireUploadArtifactsMessage = "'--report-azdo-upload-artifact-include', '--report-azdo-upload-artifact-exclude', and '--report-azdo-upload-artifact-name' require '--report-azdo-upload-artifacts' to be set to a value other than 'off'.";
    private static readonly string ResultsDirectory = Path.Combine(Path.GetTempPath(), "azdo-artifact-uploader-tests");
    private static readonly string OutsideResultsDirectory = Path.Combine(Path.GetTempPath(), "azdo-artifact-uploader-tests-outside");

    private readonly Mock<IConfiguration> _configurationMock = new();
    private readonly Mock<IEnvironment> _environmentMock = new();
    private readonly Mock<IFileSystem> _fileSystemMock = new();
    private readonly Mock<IOutputDevice> _outputDeviceMock = new();
    private readonly Mock<ITestApplicationModuleInfo> _testApplicationModuleInfoMock = new();
    private readonly Mock<ILoggerFactory> _loggerFactoryMock = new();
    private readonly List<IOutputDeviceData> _outputData = [];

    public AzureDevOpsArtifactUploaderTests()
    {
        _ = _configurationMock.SetupGet(configuration => configuration[PlatformConfigurationConstants.PlatformResultDirectory]).Returns(ResultsDirectory);
        _ = _testApplicationModuleInfoMock.Setup(testApplicationModuleInfo => testApplicationModuleInfo.TryGetAssemblyName()).Returns("MyAssembly");
        _ = _loggerFactoryMock.Setup(loggerFactory => loggerFactory.CreateLogger(It.IsAny<string>())).Returns(Mock.Of<ILogger>());
        _ = _outputDeviceMock
            .Setup(outputDevice => outputDevice.DisplayAsync(It.IsAny<IOutputDeviceDataProducer>(), It.IsAny<IOutputDeviceData>(), It.IsAny<CancellationToken>()))
            .Callback<IOutputDeviceDataProducer, IOutputDeviceData, CancellationToken>((_, data, _) => _outputData.Add(data))
            .Returns(Task.CompletedTask);
    }

    [TestMethod]
    [DataRow("start", false)]
    [DataRow("start", true)]
    [DataRow("consume", false)]
    [DataRow("consume", true)]
    [DataRow("finish", false)]
    [DataRow("finish", true)]
    [DataRow("enumerate", false)]
    [DataRow("enumerate", true)]
    public async Task LifecycleFailuresDistinguishBestEffortWarningsFromOriginalCancellation(string phase, bool canceled)
    {
        using CancellationTokenSource cancellation = new();
        Exception cause = canceled
            ? new OperationCanceledException("uploader canceled", cancellation.Token)
            : new IOException("uploader failed");
        var logger = new Mock<ILogger>();
        logger.Setup(value => value.IsEnabled(LogLevel.Warning)).Returns(true);
        _loggerFactoryMock.Setup(value => value.CreateLogger(It.IsAny<string>())).Returns(logger.Object);
        _environmentMock.Setup(value => value.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        AzureDevOpsArtifactUploader uploader = CreateUploader(new()
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeAll],
        });
        TestSessionContext session = new(cancellation.Token);
        string callback;
        Func<Task> operation;
        if (phase == "start")
        {
            _configurationMock.SetupGet(value => value[PlatformConfigurationConstants.PlatformResultDirectory]).Throws(cause);
            callback = nameof(uploader.OnTestSessionStartingAsync);
            operation = () => uploader.OnTestSessionStartingAsync(session);
        }
        else
        {
            await uploader.OnTestSessionStartingAsync(session);
            if (phase == "consume")
            {
                var producer = new Mock<IDataProducer>();
                producer.SetupGet(value => value.Uid).Throws(cause);
                callback = nameof(uploader.ConsumeAsync);
                operation = () => uploader.ConsumeAsync(producer.Object, CreateFileArtifact(InResults("dump.dmp")), cancellation.Token);
            }
            else if (phase == "finish")
            {
                await uploader.ConsumeAsync(CreateProducer("CrashDumpProcessLifetimeHandler"), CreateFileArtifact(InResults("dump.dmp")), cancellation.Token);
                _outputDeviceMock.Setup(value => value.DisplayAsync(It.IsAny<IOutputDeviceDataProducer>(), It.IsAny<IOutputDeviceData>(), cancellation.Token))
                    .ThrowsAsync(cause);
                callback = nameof(uploader.OnTestSessionFinishingAsync);
                operation = () => uploader.OnTestSessionFinishingAsync(session);
            }
            else
            {
                _fileSystemMock.Setup(value => value.ExistDirectory(ResultsDirectory)).Returns(true);
                _fileSystemMock.Setup(value => value.GetFiles(ResultsDirectory, "*", SearchOption.AllDirectories)).Throws(cause);
                callback = "EmitArtifactUploadCommandsAsync";
                operation = () => uploader.OnTestSessionFinishingAsync(session);
            }
        }

        if (canceled)
        {
            Assert.AreSame(cause, await Assert.ThrowsExactlyAsync<OperationCanceledException>(operation));
            logger.Verify(value => value.Log(It.IsAny<LogLevel>(), It.IsAny<string>(), It.IsAny<Exception>(), It.IsAny<Func<string, Exception?, string>>()), Times.Never);
        }
        else
        {
            await operation();
            logger.Verify(value => value.Log(LogLevel.Warning, $"Unexpected exception in {callback}: {cause}", null, It.IsAny<Func<string, Exception?, string>>()), Times.Once);
        }

        Assert.IsEmpty(GetCommandLines());
        Assert.IsEmpty(GetWarnings());
        Assert.IsFalse(cancellation.IsCancellationRequested);
    }

    [TestMethod]
    public async Task OffMode_IsDisabledAndNoOps()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader([]);

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.ExistDirectory(ResultsDirectory)).Returns(true);
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.GetFiles(ResultsDirectory, "*", SearchOption.AllDirectories))
            .Returns([InResults("test.trx")]);

        Assert.IsFalse(await uploader.IsEnabledAsync().ConfigureAwait(false));

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer("CrashDumpProcessLifetimeHandler", "Crash dump"), CreateFileArtifact(InResults("dump.dmp")), CancellationToken.None).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer(), CreateFailedTestNodeUpdateMessage(), CancellationToken.None).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.IsEmpty(GetCommandLines());
        Assert.IsEmpty(GetWarnings());
    }

    [TestMethod]
    public async Task TagsOnlyMode_EmitsOnlyBuildTags()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeTagsOnly],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer("CrashDumpProcessLifetimeHandler", "Crash dump"), CreateFileArtifact(InResults("crashdump.dmp")), CancellationToken.None).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer("HangDumpProcessLifetimeHandler", "Hang dump"), CreateFileArtifact(InResults("hang", "hangdump.dmp")), CancellationToken.None).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer(), CreateFailedTestNodeUpdateMessage(), CancellationToken.None).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.AreSequenceEqual(
            [
                "##vso[build.addbuildtag]has-crashdump",
                "##vso[build.addbuildtag]has-hangdump",
                "##vso[build.addbuildtag]has-test-failures",
            ],
            GetCommandLines(),
            SequenceOrder.InAnyOrder);
        Assert.DoesNotContain(line => line.Contains("artifact.upload", StringComparison.Ordinal), GetCommandLines());
        Assert.IsEmpty(GetWarnings());
    }

    [TestMethod]
    public async Task FilesMode_EmitsOnlyArtifactLines()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName] = ["Artifacts"],
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeFiles],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.ExistDirectory(ResultsDirectory)).Returns(true);
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.GetFiles(ResultsDirectory, "*", SearchOption.AllDirectories))
            .Returns([InResults("a.trx"), InResults("b.dmp")]);

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer(), CreateFailedTestNodeUpdateMessage(), CancellationToken.None).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        string[] lines = GetCommandLines();
        Assert.HasCount(2, lines);
        Assert.ContainsOnly(line => line.StartsWith("##vso[artifact.upload containerfolder=Artifacts;artifactname=Artifacts]", StringComparison.Ordinal), lines);
        Assert.DoesNotContain(line => line.Contains("build.addbuildtag", StringComparison.Ordinal), lines);
    }

    [TestMethod]
    public async Task FilesMode_SkipsArtifactsOutsideResultsDirectory()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName] = ["Artifacts"],
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeFiles],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.ExistDirectory(ResultsDirectory)).Returns(true);
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.GetFiles(ResultsDirectory, "*", SearchOption.AllDirectories))
            .Returns([InResults("inside.trx"), OutsideResults("outside.trx")]);

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.AreSequenceEqual(
            [$"##vso[artifact.upload containerfolder=Artifacts;artifactname=Artifacts]{InResults("inside.trx")}"],
            GetCommandLines());
    }

    [TestMethod]
    public async Task AllMode_EmitsBuildTagsAndArtifactLines()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName] = ["Artifacts"],
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeAll],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.ExistDirectory(ResultsDirectory)).Returns(true);
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.GetFiles(ResultsDirectory, "*", SearchOption.AllDirectories))
            .Returns([InResults("test.trx")]);

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer("CrashDumpProcessLifetimeHandler", "Crash dump"), CreateFileArtifact(InResults("dump.dmp")), CancellationToken.None).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer(), CreateFailedTestNodeUpdateMessage(), CancellationToken.None).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.AreSequenceEqual(
            [
                "##vso[build.addbuildtag]has-crashdump",
                "##vso[build.addbuildtag]has-test-failures",
                $"##vso[artifact.upload containerfolder=Artifacts;artifactname=Artifacts]{InResults("test.trx")}",
            ],
            GetCommandLines());
    }

    [TestMethod]
    public async Task IncludeAndExcludeGlobs_AreAppliedToArtifactUploads()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactExclude] = ["skip/**"],
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactInclude] = ["**/*.trx"],
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName] = ["Artifacts"],
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeFiles],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.ExistDirectory(ResultsDirectory)).Returns(true);
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.GetFiles(ResultsDirectory, "*", SearchOption.AllDirectories))
            .Returns([InResults("keep.trx"), InResults("keep.coverage"), InResults("skip", "ignored.trx")]);

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.AreSequenceEqual(
            [$"##vso[artifact.upload containerfolder=Artifacts;artifactname=Artifacts]{InResults("keep.trx")}"],
            GetCommandLines());
    }

    [TestMethod]
    public async Task ExplicitMatchAllIncludeStillAppliesExcludes()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactExclude] = ["skip/**"],
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactInclude] = ["**/*"],
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName] = ["Artifacts"],
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeFiles],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.ExistDirectory(ResultsDirectory)).Returns(true);
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.GetFiles(ResultsDirectory, "*", SearchOption.AllDirectories))
            .Returns([InResults("keep.coverage"), InResults("skip", "ignored.trx")]);

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.AreSequenceEqual(
            [$"##vso[artifact.upload containerfolder=Artifacts;artifactname=Artifacts]{InResults("keep.coverage")}"],
            GetCommandLines());
    }

    [TestMethod]
    public async Task ArtifactUploads_AreOrderedByPath()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName] = ["Artifacts"],
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeFiles],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.ExistDirectory(ResultsDirectory)).Returns(true);
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.GetFiles(ResultsDirectory, "*", SearchOption.AllDirectories))
            .Returns([InResults("c.trx"), InResults("a.trx"), InResults("b.trx")]);

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.AreSequenceEqual(
            [
                $"##vso[artifact.upload containerfolder=Artifacts;artifactname=Artifacts]{InResults("a.trx")}",
                $"##vso[artifact.upload containerfolder=Artifacts;artifactname=Artifacts]{InResults("b.trx")}",
                $"##vso[artifact.upload containerfolder=Artifacts;artifactname=Artifacts]{InResults("c.trx")}",
            ],
            GetCommandLines());
    }

    [TestMethod]
    [DataRow("MyAssembly", DisplayName = "Known assembly name")]
    [DataRow(null, DisplayName = "Unknown assembly name")]
    public async Task DefaultArtifactName_UsesAssemblyNameAndTargetFramework(string? assemblyName)
    {
        _ = _testApplicationModuleInfoMock.Setup(testApplicationModuleInfo => testApplicationModuleInfo.TryGetAssemblyName()).Returns(assemblyName);
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName] = [" "],
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeFiles],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.ExistDirectory(ResultsDirectory)).Returns(true);
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.GetFiles(ResultsDirectory, "*", SearchOption.AllDirectories))
            .Returns([InResults("a.trx")]);

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        string tfm = ghactions::Microsoft.Testing.Extensions.TargetFrameworkMonikerHelper.GetTargetFrameworkMonikerIncludingPlatform();
        string name = $"TestResults_{assemblyName ?? "unknown"}_{tfm}";
        Assert.AreSequenceEqual(
            [$"##vso[artifact.upload containerfolder={name};artifactname={name}]{InResults("a.trx")}"],
            GetCommandLines());
    }

    [TestMethod]
    public async Task MissingTestResultsDirectory_DoesNotEnumerateFiles()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName] = ["Artifacts"],
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeFiles],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.ExistDirectory(ResultsDirectory)).Returns(false);

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.IsEmpty(GetCommandLines());
        _fileSystemMock.Verify(fileSystem => fileSystem.GetFiles(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SearchOption>()), Times.Never);
    }

    [TestMethod]
    public async Task ConsumedArtifacts_DetectCrashAndHangDumps()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeTagsOnly],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer("CrashDumpProcessLifetimeHandler", "Crash dump"), CreateFileArtifact(InResults("dump.dmp")), CancellationToken.None).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer("HangDumpProcessLifetimeHandler", "Hang dump"), CreateFileArtifact(InResults("hang", "dump.log")), CancellationToken.None).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.AreSequenceEqual(
            [
                "##vso[build.addbuildtag]has-crashdump",
                "##vso[build.addbuildtag]has-hangdump",
            ],
            GetCommandLines(),
            SequenceOrder.InAnyOrder);
    }

    [TestMethod]
    public async Task NonDumpProducer_DoesNotEmitDumpTags()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeTagsOnly],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer("GenericProducer", "Generic"), CreateFileArtifact(InResults("hang", "dump.dmp")), CancellationToken.None).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.IsEmpty(GetCommandLines());
    }

    [TestMethod]
    public async Task HasTestFailuresTag_IsNotEmittedWithoutFailures()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeTagsOnly],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer(), CreatePassedTestNodeUpdateMessage(), CancellationToken.None).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.DoesNotContain("##vso[build.addbuildtag]has-test-failures", GetCommandLines());
    }

    [TestMethod]
    public async Task MissingTfBuild_EmitsWarningAndSkipsOutput()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeAll],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns((string?)null);
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.ExistDirectory(ResultsDirectory)).Returns(true);
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.GetFiles(ResultsDirectory, "*", SearchOption.AllDirectories))
            .Returns([InResults("test.trx")]);

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer("CrashDumpProcessLifetimeHandler", "Crash dump"), CreateFileArtifact(InResults("dump.dmp")), CancellationToken.None).ConfigureAwait(false);
        await uploader.ConsumeAsync(CreateProducer(), CreateFailedTestNodeUpdateMessage(), CancellationToken.None).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.AreSequenceEqual(
            ["Azure DevOps artifact upload was requested, but TF_BUILD is not set to 'true'; skipping Azure DevOps artifact upload and build tags."],
            GetWarnings());
        Assert.IsEmpty(GetCommandLines());
    }

    [TestMethod]
    public async Task EmptyTestResultsDirectory_DoesNotEmitArtifactLines()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeFiles],
        });

        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.ExistDirectory(ResultsDirectory)).Returns(true);
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.GetFiles(ResultsDirectory, "*", SearchOption.AllDirectories)).Returns([]);

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.IsEmpty(GetCommandLines());
        Assert.IsEmpty(GetWarnings());
    }

    [TestMethod]
    public async Task WhitespaceTestResultsDirectory_DoesNotEmitArtifactLines()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeFiles],
        });

        _ = _configurationMock.SetupGet(configuration => configuration[PlatformConfigurationConstants.PlatformResultDirectory]).Returns("   ");
        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.IsEmpty(GetCommandLines());
        Assert.IsEmpty(GetWarnings());
    }

    [TestMethod]
    public async Task ArtifactUploadPaths_AreEscaped()
    {
        AzureDevOpsArtifactUploader uploader = CreateUploader(new Dictionary<string, string[]>
        {
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName] = ["Artifacts"],
            [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeFiles],
        });

        string specialPath = $"{ResultsDirectory}{Path.DirectorySeparatorChar}semi;line\r\nname.trx";
        string escapedSpecialPath = specialPath.Replace(";", "%3B").Replace("\r", "%0D").Replace("\n", "%0A");
        _ = _environmentMock.Setup(environment => environment.GetEnvironmentVariable("TF_BUILD")).Returns("true");
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.ExistDirectory(ResultsDirectory)).Returns(true);
        _ = _fileSystemMock.Setup(fileSystem => fileSystem.GetFiles(ResultsDirectory, "*", SearchOption.AllDirectories)).Returns([specialPath]);

        await uploader.OnTestSessionStartingAsync(new TestSessionContext()).ConfigureAwait(false);
        await uploader.OnTestSessionFinishingAsync(new TestSessionContext()).ConfigureAwait(false);

        Assert.AreSequenceEqual(
            [$"##vso[artifact.upload containerfolder=Artifacts;artifactname=Artifacts]{escapedSpecialPath}"],
            GetCommandLines());
    }

    [DataRow(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactInclude, @"C:\absolute\*.trx")]
    [DataRow(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactInclude, "/absolute/*.trx")]
    [DataRow(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactExclude, @"\absolute\*.trx")]
    [TestMethod]
    public async Task ValidateOptionArgumentsAsync_RejectsAbsoluteGlobPatterns(string optionName, string pattern)
    {
        var provider = new AzureDevOpsCommandLineProvider();
        Microsoft.Testing.Platform.Extensions.CommandLine.CommandLineOption option = provider.GetCommandLineOptions().Single(commandLineOption => commandLineOption.Name == optionName);

        ValidationResult result = await provider.ValidateOptionArgumentsAsync(option, [pattern]).ConfigureAwait(false);

        Assert.IsFalse(result.IsValid);
        Assert.AreEqual($"Invalid glob pattern {pattern}.", result.ErrorMessage);
    }

    [DataRow(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactInclude, false)]
    [DataRow(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactExclude, false)]
    [DataRow(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName, false)]
    [DataRow(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactInclude, true)]
    [DataRow(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactExclude, true)]
    [DataRow(AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName, true)]
    [TestMethod]
    public async Task ValidateCommandLineOptionsAsync_RejectsArtifactSettingsWhenUploadsAreDisabled(string optionName, bool setOffMode)
    {
        var provider = new AzureDevOpsCommandLineProvider();
        var options = new Dictionary<string, string[]>
        {
            [optionName] = optionName == AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactName ? ["Artifacts"] : ["**/*.trx"],
        };

        if (setOffMode)
        {
            options[AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts] = [AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifactsModeOff];
        }

        ValidationResult result = await provider.ValidateCommandLineOptionsAsync(new TestCommandLineOptions(options)).ConfigureAwait(false);

        Assert.IsFalse(result.IsValid);
        Assert.AreEqual(ArtifactUploadOptionsRequireUploadArtifactsMessage, result.ErrorMessage);
    }

    [TestMethod]
    public async Task ValidateOptionArgumentsAsync_RejectsUnknownUploadMode()
    {
        var provider = new AzureDevOpsCommandLineProvider();
        Microsoft.Testing.Platform.Extensions.CommandLine.CommandLineOption option = provider.GetCommandLineOptions().Single(commandLineOption => commandLineOption.Name == AzureDevOpsCommandLineOptions.AzureDevOpsUploadArtifacts);

        ValidationResult result = await provider.ValidateOptionArgumentsAsync(option, ["unexpected"]).ConfigureAwait(false);

        Assert.IsFalse(result.IsValid);
        Assert.AreEqual("Invalid artifact upload mode unexpected.", result.ErrorMessage);
    }

    private AzureDevOpsArtifactUploader CreateUploader(Dictionary<string, string[]> options)
        => new(
            new TestCommandLineOptions(options),
            _configurationMock.Object,
            _environmentMock.Object,
            _fileSystemMock.Object,
            _outputDeviceMock.Object,
            _testApplicationModuleInfoMock.Object,
            _loggerFactoryMock.Object);

    private static FileArtifact CreateFileArtifact(string path)
        => new(new FileInfo(path), "Artifact");

    private static TestNodeUpdateMessage CreateFailedTestNodeUpdateMessage()
        => CreateTestNodeUpdateMessage(new FailedTestNodeStateProperty());

    private static TestNodeUpdateMessage CreatePassedTestNodeUpdateMessage()
        => CreateTestNodeUpdateMessage(new PassedTestNodeStateProperty());

    private static TestNodeUpdateMessage CreateTestNodeUpdateMessage(TestNodeStateProperty state)
        => new(
            new SessionUid("session"),
            new TestNode
            {
                Uid = "test",
                DisplayName = "TestDisplayName",
                Properties = new PropertyBag(state),
            });

    private static IDataProducer CreateProducer(string uid = "Producer", string displayName = "Producer")
        => new TestProducer(uid, displayName);

    private static string InResults(params string[] segments)
        => segments.Aggregate(ResultsDirectory, Path.Combine);

    private static string OutsideResults(params string[] segments)
        => segments.Aggregate(OutsideResultsDirectory, Path.Combine);

    private string[] GetCommandLines()
        => [.. _outputData.OfType<AzureDevOpsCommandOutputDeviceData>().Select(data => data.Text)];

    private string[] GetWarnings()
        => [.. _outputData.OfType<WarningMessageOutputDeviceData>().Select(output => output.Message)];

    private sealed class TestProducer(string uid, string displayName) : IDataProducer
    {
        public Type[] DataTypesProduced { get; } = [typeof(FileArtifact)];

        public string Uid { get; } = uid;

        public string Version { get; } = "1.0.0";

        public string DisplayName { get; } = displayName;

        public string Description { get; } = displayName;

        public Task<bool> IsEnabledAsync() => Task.FromResult(true);
    }

    private sealed class TestSessionContext(CancellationToken token = default) : ITestSessionContext
    {
        public SessionUid SessionUid { get; } = new("session");

        public CancellationToken CancellationToken { get; } = token;
    }
}
