// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.Diagnostics;
using Microsoft.Testing.Extensions.Diagnostics.Resources;
using Microsoft.Testing.Extensions.UnitTests.Helpers;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.OutputDevice;
using Microsoft.Testing.Platform.TestHostControllers;

using Moq;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class HangDumpWritingBehaviorTests
{
    [TestMethod]
    public async Task TakeDump_RunningTestsPublishesClosedSidecarWithOrderedNamesAndDurations()
    {
        using var fixture = new DumpBehaviorFixture();
        using HangDumpProcessLifetimeHandler handler = fixture.CreateHangHandler();
        string relativeLogPath = Path.Combine("nested", "testhost_4321.log");
        string logPath = fixture.RootDirectory + Path.DirectorySeparatorChar + relativeLogPath;
        string? publishedContents = null;
        fixture.MessageBus
            .Setup(x => x.PublishAsync(handler, It.IsAny<FileArtifact>()))
            .Callback<IDataProducer, IData>((producer, data) =>
            {
                fixture.Publications.Add((producer, data));
                // Consumers must be able to open the completed sidecar as soon as it is published.
                publishedContents = File.ReadAllText(((FileArtifact)data).FileInfo.FullName);
            })
            .Returns(Task.CompletedTask);

        await TakeDumpAsync(handler, [("Suite.First <case>", 73), ("Suite.Second \"case\"", 5)]);
        await handler.OnTestHostProcessExitedAsync(new TestHostProcessInformation(4321, 0, true), CancellationToken.None);

        (IDataProducer producer, IData data) = Assert.ContainsSingle(fixture.Publications);
        Assert.AreSame(handler, producer);
        FileArtifact artifact = Assert.IsInstanceOfType<FileArtifact>(data);
        Assert.AreEqual(logPath, artifact.FileInfo.FullName);
        Assert.AreEqual(ExtensionResources.HangTestListArtifactDisplayName, artifact.DisplayName);
        Assert.AreEqual(ExtensionResources.HangTestListArtifactDescription, artifact.Description);
        Assert.IsNotNull(publishedContents);
        Assert.AreEqual(
            """
            [00:01:13] Suite.First <case>
            [00:00:05] Suite.Second "case"

            """.Replace("\r\n", "\n"),
            publishedContents.Replace("\r\n", "\n"));
        Assert.AreSequenceEqual([logPath], Directory.GetFiles(fixture.RootDirectory, "*", SearchOption.AllDirectories));
    }

    [TestMethod]
    public async Task TakeDump_EmptySnapshotCreatesDestinationWithoutPublishingEmptySidecarOrDump()
    {
        using var fixture = new DumpBehaviorFixture();
        using HangDumpProcessLifetimeHandler handler = fixture.CreateHangHandler();

        await TakeDumpAsync(handler, []);
        await handler.OnTestHostProcessExitedAsync(new TestHostProcessInformation(4321, 0, true), CancellationToken.None);

        string nestedDirectory = fixture.RootDirectory + Path.DirectorySeparatorChar + "nested";
        string dumpPath = nestedDirectory + Path.DirectorySeparatorChar + "testhost_4321.dmp";
        Assert.IsTrue(Directory.Exists(nestedDirectory));
        Assert.IsEmpty(Directory.GetFiles(fixture.RootDirectory, "*", SearchOption.AllDirectories));
        Assert.IsEmpty(fixture.Publications);
        Assert.AreSequenceEqual(
            [string.Format(CultureInfo.InvariantCulture, ExtensionResources.CreatingDumpFile, dumpPath)],
            fixture.Displays.Select(display => Assert.IsInstanceOfType<ErrorMessageOutputDeviceData>(display.Data).Message));
    }

    [TestMethod]
    public async Task TakeDump_UnwritableSidecarReportsFailureAndContinuesDumpProcessing()
    {
        using var fixture = new DumpBehaviorFixture();
        using HangDumpProcessLifetimeHandler handler = fixture.CreateHangHandler();
        string relativeLogPath = Path.Combine("nested", "testhost_4321.log");
        string logPath = fixture.RootDirectory + Path.DirectorySeparatorChar + relativeLogPath;
        string relativeDumpPath = Path.Combine("nested", "testhost_4321.dmp");
        string dumpPath = fixture.RootDirectory + Path.DirectorySeparatorChar + relativeDumpPath;
        Directory.CreateDirectory(logPath);

        await TakeDumpAsync(handler, [("Suite.Running", 9)]);
        await handler.OnTestHostProcessExitedAsync(new TestHostProcessInformation(4321, 0, true), CancellationToken.None);

        (LogLevel _, string message, Exception? _) = Assert.ContainsSingle(fixture.Logs.Where(log => log.Level == LogLevel.Debug));
        Assert.StartsWith("Could not write the in-progress tests next to the dump of process 4321. Continuing with the dump.", message);
        Assert.AreSequenceEqual(
            [string.Format(CultureInfo.InvariantCulture, ExtensionResources.CreatingDumpFile, dumpPath)],
            fixture.Displays.Select(display => Assert.IsInstanceOfType<ErrorMessageOutputDeviceData>(display.Data).Message));
        Assert.IsEmpty(fixture.Publications);
        Assert.IsEmpty(fixture.Logs.Where(log => log.Level == LogLevel.Error));
        Assert.IsEmpty(Directory.GetFiles(fixture.RootDirectory, "*", SearchOption.AllDirectories));
    }

    private static Task TakeDumpAsync(HangDumpProcessLifetimeHandler handler, (string, int)[] snapshot)
    {
        // Avoid IPC, timers, real process termination, and native dump generation: exercise only
        // the writing operation with its already-configured state and the supported None dump type.
        SetField("_testHostProcessInformation", new TestHostProcessInformation(4321, 0, true));
        SetField("_dumpFileNamePattern", "nested/{pname}_{pid}.dmp");
        SetField("_dumpType", "None");
        var process = new Mock<IProcess>(MockBehavior.Strict);
        process.SetupGet(x => x.Id).Returns(4321);
        process.SetupGet(x => x.Name).Returns("testhost");

        return (Task)typeof(HangDumpProcessLifetimeHandler)
            .GetMethod("TakeDumpAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(handler, [process.Object, snapshot, CancellationToken.None])!;

        void SetField(string name, object value)
            => typeof(HangDumpProcessLifetimeHandler)
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(handler, value);
    }
}
