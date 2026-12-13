// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection;

using Microsoft.Testing.Extensions.VideoRecorder;
using Microsoft.Testing.Extensions.VideoRecorder.Resources;
using Microsoft.Testing.Platform.Helpers;

using Moq;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class FfmpegVideoRecorderBehaviorTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(VideoRecorderFormat.Mp4H264, -2, null, 1, "mp4")]
    [DataRow(VideoRecorderFormat.Mp4H264, 0, "   ", 1, "mp4")]
    [DataRow(VideoRecorderFormat.Mp4H264, 4, "  -an  ", 4, "mp4")]
    [DataRow(VideoRecorderFormat.WebMVp9, 7, " -b:v 2M ", 7, "webm")]
    public void BuildSegmentArguments_InputOverride_UsesEncoderKeyframesAndTrimmedOutputOptions(
        VideoRecorderFormat format, int segmentSeconds, string? extra, int expectedSeconds, string extension)
    {
        string directory = TestContext.TestTempDirectory!;
        string listPath = Path.Combine(directory, "segments.csv");
        var options = new VideoRecorderOptions
        {
            Format = format,
            InputArgumentsOverride = "-f lavfi -i testsrc=size=320x240",
            SegmentLengthSeconds = segmentSeconds,
            ExtraRecorderArguments = extra,
        };
        FfmpegVideoRecorder recorder = CreateRecorder(options, directory);
        typeof(FfmpegVideoRecorder).GetProperty(nameof(FfmpegVideoRecorder.SegmentExtension))!.SetValue(recorder, extension);

        string arguments = InvokeArguments(recorder, directory, listPath);

        string encoder = format == VideoRecorderFormat.WebMVp9
            ? "-c:v libvpx-vp9 -b:v 0 -crf 32 -deadline realtime -cpu-used 5"
            : "-c:v libx264 -preset veryfast -crf 28";
        string expectedExtra = string.IsNullOrWhiteSpace(extra) ? string.Empty : extra!.Trim() + " ";
        string expected = $"-y -f lavfi -i testsrc=size=320x240 {encoder} -pix_fmt yuv420p -force_key_frames \"expr:gte(t,n_forced*{expectedSeconds})\" "
            + $"-f segment -segment_time {expectedSeconds} -segment_format {extension} -reset_timestamps 1 "
            + $"-segment_list \"{listPath}\" -segment_list_type csv {expectedExtra}\"{Path.Combine(directory, $"seg_%05d.{extension}")}\"";
        Assert.AreEqual(expected, arguments);
    }

    [TestMethod]
    public void BuildSegmentArguments_DefaultScreenInput_IncludesEvenPixelCrop()
    {
        // Screen-source argument construction never queries desktop windows or launches ffmpeg.
        string directory = TestContext.TestTempDirectory!;
        var options = new VideoRecorderOptions { FrameRate = 23, Source = VideoCaptureSource.Screen };
        FfmpegVideoRecorder recorder = CreateRecorder(options, directory);
        string input = (string)typeof(FfmpegVideoRecorder)
            .GetMethod("BuildDefaultInput", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(recorder, null)!;

        string arguments = InvokeArguments(recorder, directory, Path.Combine(directory, "segments.csv"));

        Assert.StartsWith($"-y {input} -vf \"crop=trunc(iw/2)*2:trunc(ih/2)*2\" -c:v libx264", arguments);
        Assert.Contains("-framerate 23", input);
    }

    [TestMethod]
    public async Task Start_MissingExecutable_WarnsWithoutCreatingRecordingState()
    {
        string directory = TestContext.TestTempDirectory!;
        var warnings = new List<string>();
        FfmpegVideoRecorder recorder = CreateRecorder(new VideoRecorderOptions(), directory, warnings.Add);

        recorder.Start();
        await recorder.StopAsync(TestContext.CancellationToken);

        Assert.AreSequenceEqual(new[] { VideoRecorderResources.FfmpegNotFound }, warnings);
        Assert.IsNull(recorder.RecordingStartUtc);
        Assert.IsNull(recorder.SegmentDirectory);
        Assert.IsEmpty(Directory.GetFileSystemEntries(directory));
    }

    [TestMethod]
    public async Task Start_OutputDirectoryIsAFile_FailsBeforeProcessLaunchAndResetsState()
    {
        string directory = TestContext.TestTempDirectory!;
        string executable = Path.Combine(directory, "configured-ffmpeg");
        string blockedOutput = Path.Combine(directory, "not-a-directory");
        File.WriteAllText(executable, "not executed");
        File.WriteAllText(blockedOutput, "keep");
        var warnings = new List<string>();
        var logs = new List<string>();
        var options = new VideoRecorderOptions { FfmpegPath = executable, Format = VideoRecorderFormat.WebMVp9 };
        var recorder = new FfmpegVideoRecorder(options, blockedOutput, Mock.Of<IClock>(), logs.Add, warnings.Add);

        recorder.Start();
        recorder.Start();
        await recorder.StopAsync(TestContext.CancellationToken);

        Assert.HasCount(2, warnings);
        Assert.ContainsOnly(message => message.Length > 0, warnings);
        Assert.IsEmpty(logs, "Directory creation must fail before process launch is logged.");
        Assert.AreEqual("keep", File.ReadAllText(blockedOutput));
        Assert.AreEqual("webm", recorder.SegmentExtension);
        Assert.IsNull(recorder.RecordingStartUtc);
        Assert.IsNull(recorder.SegmentDirectory);
        Assert.IsEmpty(recorder.ReadSegments());
    }

    [TestMethod]
    [DataRow(true, true, true)]
    [DataRow(false, false, true)]
    [DataRow(false, true, false)]
    public async Task ConcatAsync_MissingPrerequisite_ReturnsNullWithoutWritingFiles(bool missingExecutable, bool hasSegments, bool hasDirectory)
    {
        string directory = TestContext.TestTempDirectory!;
        string executable = Path.Combine(directory, "configured-ffmpeg");
        if (!missingExecutable)
        {
            File.WriteAllText(executable, "not executed");
        }

        FfmpegVideoRecorder recorder = CreateRecorder(new VideoRecorderOptions { FfmpegPath = executable }, directory);
        if (hasDirectory)
        {
            typeof(FfmpegVideoRecorder).GetProperty(nameof(FfmpegVideoRecorder.SegmentDirectory))!.SetValue(recorder, directory);
        }

        IReadOnlyList<VideoSegment> segments = hasSegments ? [new VideoSegment("segment.mp4", 0, 1)] : [];
        string[] before = Directory.GetFileSystemEntries(directory);

        string? result = await recorder.ConcatAsync(segments, "result.mp4", null, CancellationToken.None);

        Assert.IsNull(result);
        Assert.AreSequenceEqual(before, Directory.GetFileSystemEntries(directory));
    }

    [TestMethod]
    public async Task ConcatAsync_ListDirectoryIsAFile_LogsFailureAndLeavesExistingFilesIntact()
    {
        string directory = TestContext.TestTempDirectory!;
        string executable = Path.Combine(directory, "configured-ffmpeg");
        string blockedListDirectory = Path.Combine(directory, "not-a-directory");
        File.WriteAllText(executable, "not executed");
        File.WriteAllText(blockedListDirectory, "keep");
        var logs = new List<string>();
        var recorder = new FfmpegVideoRecorder(
            new VideoRecorderOptions { FfmpegPath = executable }, directory, Mock.Of<IClock>(), logs.Add, null);
        typeof(FfmpegVideoRecorder).GetProperty(nameof(FfmpegVideoRecorder.SegmentDirectory))!.SetValue(recorder, blockedListDirectory);

        string? result = await recorder.ConcatAsync([new VideoSegment("segment.mp4", 0, 1)], "result.mp4", null, CancellationToken.None);

        Assert.IsNull(result);
        Assert.StartsWith("Failed to concatenate segments into 'result.mp4':", Assert.ContainsSingle(logs));
        Assert.AreEqual("keep", File.ReadAllText(blockedListDirectory));
        Assert.IsFalse(File.Exists(Path.Combine(directory, "result.mp4")));
    }

    [TestMethod]
    public void OutputDiagnostics_FilterErrorsTrimHistoryAndIgnoreEndOfStream()
    {
        string directory = TestContext.TestTempDirectory!;
        var logs = new List<string>();
        var recorder = new FfmpegVideoRecorder(
            new VideoRecorderOptions { FfmpegPath = Path.Combine(directory, "missing-ffmpeg") },
            directory, Mock.Of<IClock>(), logs.Add, null);
        Assert.AreEqual("No ffmpeg output was captured.", recorder.DescribeLastFfmpegError());

        FeedOutput(recorder, "old ERROR");
        for (int i = 1; i <= 8; i++)
        {
            FeedOutput(recorder, $"frame {i}");
        }

        Assert.AreEqual("frame 8", recorder.DescribeLastFfmpegError(), "The oldest error must be evicted from the eight-line history.");
        FeedOutput(recorder, "Permission DENIED");
        FeedOutput(recorder, "Could not open input");
        FeedOutput(recorder, "Failed to encode");
        FeedOutput(recorder, "ERROR while closing");
        FeedOutput(recorder, null);
        Assert.AreEqual("Permission DENIED | Could not open input | Failed to encode | ERROR while closing", recorder.DescribeLastFfmpegError());
        Assert.HasCount(13, logs);
        Assert.AreEqual("[ffmpeg] ERROR while closing", logs[logs.Count - 1]);

        typeof(FfmpegVideoRecorder).GetMethod("ClearRecentFfmpegOutput", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(recorder, null);
        Assert.AreEqual("No ffmpeg output was captured.", recorder.DescribeLastFfmpegError());
    }

    [TestMethod]
    public void PruneSegments_DeletesOnlyNamedFilesAndToleratesMissingEntries()
    {
        string directory = TestContext.TestTempDirectory!;
        string removed = Path.Combine(directory, "old.mp4");
        string retained = Path.Combine(directory, "current.mp4");
        File.WriteAllText(removed, "old");
        File.WriteAllText(retained, "current");

        FfmpegVideoRecorder.PruneSegments(
            [new VideoSegment(removed, 0, 1), new VideoSegment(removed, 0, 1), new VideoSegment(Path.Combine(directory, "missing.mp4"), 1, 2)]);

        Assert.IsFalse(File.Exists(removed));
        Assert.AreEqual("current", File.ReadAllText(retained));
    }

    [TestMethod]
    [DataRow(false, DisplayName = "Concat without chapters")]
    [DataRow(true, DisplayName = "Concat with chapter metadata")]
    public async Task ConcatAsync_InvocationFailure_BuildsEscapedListAndArgumentsThenRemovesOnlyScratchList(bool includeChapters)
    {
        string tempRoot = TestContext.TestTempDirectory!;
        string apostropheDirectoryName = "O'Brien";
        Assert.IsFalse(Path.IsPathRooted(apostropheDirectoryName));
        string directory = $"{tempRoot}{Path.DirectorySeparatorChar}{apostropheDirectoryName}";
        Directory.CreateDirectory(directory);
        Assert.IsTrue(directory.Contains("'", StringComparison.Ordinal));
        string executableFileName = "not-an-executable.invalid";
        Assert.IsFalse(Path.IsPathRooted(executableFileName));
        string executable = Path.Combine(directory, executableFileName);
        string firstFileName = "first clip.mp4";
        Assert.IsFalse(Path.IsPathRooted(firstFileName));
        string first = Path.Combine(directory, firstFileName);
        string secondFileName = "second's clip.mp4";
        Assert.IsFalse(Path.IsPathRooted(secondFileName));
        string second = Path.Combine(directory, secondFileName);
        string metadataFileName = "chapter info.txt";
        Assert.IsFalse(Path.IsPathRooted(metadataFileName));
        string? metadata = includeChapters ? Path.Combine(directory, metadataFileName) : null;
        File.WriteAllText(executable, "not executable");
        File.WriteAllText(first, "first video");
        File.WriteAllText(second, "second video");
        string? capturedList = null;
        string? capturedArguments = null;
        string? listPath = null;
        var logs = new List<string>();
        var recorder = new FfmpegVideoRecorder(
            new VideoRecorderOptions { FfmpegPath = executable }, directory, Mock.Of<IClock>(),
            message =>
            {
                logs.Add(message);
                if (message.StartsWith("Running ffmpeg:", StringComparison.Ordinal))
                {
                    // The existing diagnostic callback lets us inspect the invocation boundary
                    // and inject a failure before any external process is started.
                    listPath = Assert.ContainsSingle(Directory.GetFiles(directory, "concat_*.txt"));
                    capturedList = File.ReadAllText(listPath);
                    capturedArguments = message;
                    throw new InvalidOperationException("injected invocation failure");
                }
            },
            null);
        typeof(FfmpegVideoRecorder).GetProperty(nameof(FfmpegVideoRecorder.SegmentDirectory))!.SetValue(recorder, directory);

        string? result = await recorder.ConcatAsync(
            [new VideoSegment(first, 0, 4), new VideoSegment(second, 4, 8)],
            "result video.mp4", metadata, TestContext.CancellationToken);

        string escapedDirectory = directory.Replace("'", "'\\''");
        string expectedList = $"""
            file '{escapedDirectory}{Path.DirectorySeparatorChar}first clip.mp4'
            file '{escapedDirectory}{Path.DirectorySeparatorChar}second'\''s clip.mp4'

            """;
        string expectedMetadata = includeChapters ? $" -i \"{metadata}\" -map 0 -map_chapters 1" : string.Empty;
        Assert.AreEqual(expectedList.Replace("\r\n", "\n"), capturedList?.Replace("\r\n", "\n"));
        Assert.AreEqual(
            $"Running ffmpeg: \"{executable}\" -y -f concat -safe 0 -i \"{listPath}\"{expectedMetadata} -c copy \"{directory}{Path.DirectorySeparatorChar}result video.mp4\"",
            capturedArguments);
        Assert.IsNull(result);
        Assert.AreEqual("Failed to concatenate segments into 'result video.mp4': injected invocation failure", logs[logs.Count - 1]);
        Assert.IsEmpty(Directory.GetFiles(directory, "concat_*.txt"));
        Assert.IsFalse(File.Exists($"{directory}{Path.DirectorySeparatorChar}result video.mp4"));
        Assert.AreEqual("first video", File.ReadAllText(first));
        Assert.AreEqual("second video", File.ReadAllText(second));
    }

    [TestMethod]
    public void BuildSegmentArguments_DefaultScreenInput_UsesExactPlatformCaptureAndConfiguredFrameRate()
    {
        string directory = TestContext.TestTempDirectory!;
        string listFileName = "segments.csv";
        Assert.IsFalse(Path.IsPathRooted(listFileName));
        string listPath = Path.Combine(directory, listFileName);
        var options = new VideoRecorderOptions
        {
            FrameRate = 23,
            Source = VideoCaptureSource.Screen,
            X11CaptureSize = "801x603",
        };
        FfmpegVideoRecorder recorder = CreateRecorder(options, directory);
        string expectedPlatformInput = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "-f gdigrab -framerate 23 -i desktop"
            : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? "-f avfoundation -capture_cursor 1 -framerate 23 -i \"Capture screen 0\""
                : "-f x11grab -framerate 23 -video_size 801x603 -i ";

        string arguments = InvokeArguments(recorder, directory, listPath);
        int inputEnd = arguments.IndexOf(" -vf ", StringComparison.Ordinal);
        Assert.IsPositive(inputEnd);
        string actualInput = arguments[..inputEnd];
        string expectedInputPrefix = $"-y {expectedPlatformInput}";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            Assert.AreEqual(expectedInputPrefix, actualInput);
        }
        else
        {
            Assert.StartsWith(expectedInputPrefix, actualInput);
            Assert.IsFalse(string.IsNullOrWhiteSpace(actualInput[expectedInputPrefix.Length..]));
        }

        string expectedOutputArguments =
            " -vf \"crop=trunc(iw/2)*2:trunc(ih/2)*2\" -c:v libx264 -preset veryfast -crf 28 "
            + "-pix_fmt yuv420p -force_key_frames \"expr:gte(t,n_forced*4)\" -f segment -segment_time 4 -segment_format mp4 "
            + $"-reset_timestamps 1 -segment_list \"{listPath}\" -segment_list_type csv \"{directory}{Path.DirectorySeparatorChar}seg_%05d.mp4\"";
        Assert.AreEqual(expectedOutputArguments, arguments[inputEnd..]);
    }

    [TestMethod]
    [DataRow("DeNiEd opening capture", DisplayName = "Denied at first character")]
    [DataRow("capture DeNiEd", DisplayName = "Denied inside line")]
    [DataRow("ErRoR opening capture", DisplayName = "Error at first character")]
    [DataRow("capture ErRoR", DisplayName = "Error inside line")]
    [DataRow("CoUlD nOt open capture", DisplayName = "Could not at first character")]
    [DataRow("capture CoUlD nOt open", DisplayName = "Could not inside line")]
    [DataRow("FaIlEd opening capture", DisplayName = "Failed at first character")]
    [DataRow("capture FaIlEd", DisplayName = "Failed inside line")]
    public void OutputDiagnostics_ErrorKeywordBeforeProgress_PreservesDiagnostic(string diagnostic)
    {
        FfmpegVideoRecorder recorder = CreateRecorder(new VideoRecorderOptions(), TestContext.TestTempDirectory!);
        FeedOutput(recorder, diagnostic);
        FeedOutput(recorder, "frame 42");

        Assert.AreEqual(diagnostic, recorder.DescribeLastFfmpegError());
    }

    [TestMethod]
    public void OutputDiagnostics_ExactlyEightLinesRetainOldestError_NinthEvictsIt()
    {
        FfmpegVideoRecorder recorder = CreateRecorder(new VideoRecorderOptions(), TestContext.TestTempDirectory!);
        FeedOutput(recorder, "denied at capacity boundary");
        for (int i = 1; i < 8; i++)
        {
            FeedOutput(recorder, $"frame {i}");
        }

        Assert.AreEqual("denied at capacity boundary", recorder.DescribeLastFfmpegError());

        FeedOutput(recorder, "frame 8");

        Assert.AreEqual("frame 8", recorder.DescribeLastFfmpegError());
    }

    private static FfmpegVideoRecorder CreateRecorder(VideoRecorderOptions options, string directory, Action<string>? warn = null)
    {
        options.FfmpegPath ??= Path.Combine(directory, "missing-ffmpeg");
        return new FfmpegVideoRecorder(options, directory, Mock.Of<IClock>(), null, warn);
    }

    private static string InvokeArguments(FfmpegVideoRecorder recorder, string directory, string listPath)
        => (string)typeof(FfmpegVideoRecorder).GetMethod("BuildSegmentArguments", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(recorder, [directory, listPath])!;

    private static void FeedOutput(FfmpegVideoRecorder recorder, string? line)
    {
        var args = (DataReceivedEventArgs)typeof(DataReceivedEventArgs)
            .GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(string)], null)!.Invoke([line]);
        typeof(FfmpegVideoRecorder).GetMethod("OnFfmpegOutput", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(recorder, [recorder, args]);
    }
}
