// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if !WINDOWS_UWP && !WIN_UI
using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.Services;

public sealed class TestContextAssertionFailureDiagnosticsResourceSnapshotMutationTests : TestContainer
{
    private const string ProcSelfIoPath = "/proc/self/io";

    private static readonly Type ResourceSnapshotType = typeof(TestContextImplementation).GetNestedType("ResourceSnapshot", BindingFlags.NonPublic)!;

    public void ParseCounterReadsTheIntegerAfterTheFirstSeparator()
    {
        (string Line, long? Expected)[] cases =
        [
            ("rchar: 123", 123),
            ("wchar:  5 ", 5),
            (":42", 42),
            ("rchar:0", 0),
            ("rchar: -7", -7),
            ("rchar: 9223372036854775807", long.MaxValue),
        ];

        foreach ((string line, long? expected) in cases)
        {
            ParseCounter(line).Should().Be(expected, because: $"'{line}' holds the integer after its first separator");
        }
    }

    public void ParseCounterRejectsLinesWithoutAnIntegerAfterTheFirstSeparator()
    {
        string[] lines =
        [
            "123",
            string.Empty,
            "rchar:",
            "rchar:   ",
            "a:b:7",
            "rchar: 1,234",
            "rchar: 1.5",
            "rchar: 12 34",
            "rchar: 9223372036854775808",
        ];

        foreach (string line in lines)
        {
            ParseCounter(line).Should().BeNull(because: $"'{line}' has no integer after its first separator");
        }
    }

    public void CaptureDoesNotForceAFullBlockingGarbageCollection()
    {
        MethodInfo capture = ResourceSnapshotType.GetMethod("Capture", BindingFlags.Public | BindingFlags.Static)!;
        const int Attempts = 10;
        int attemptsWithAGenerationTwoCollection = 0;

        // A collection triggered by something else can only hide the forced one occasionally, never on every attempt.
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            int collectionsBefore = GC.CollectionCount(2);
            capture.Invoke(null, null);
            if (GC.CollectionCount(2) != collectionsBefore)
            {
                attemptsWithAGenerationTwoCollection++;
            }
        }

        attemptsWithAGenerationTwoCollection.Should().BeLessThan(Attempts, because: "capturing a resource snapshot only reads the current managed heap size and must not run a full collection");
    }

    public void ProcessIoIsUnavailableWhenTheProcessHandleCannotBeObtainedOnWindows()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return;
        }

        using var process = new Process();

        (long? ReadBytes, long? WriteBytes) counters = TryCaptureProcessIo(process);

        counters.ReadBytes.Should().BeNull(because: "a process object without an associated process has no handle to query");
        counters.WriteBytes.Should().BeNull(because: "a process object without an associated process has no handle to query");
    }

    public void ProcessIoCountersAreReadFromProcSelfIoOnLinux()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux) || !TryReadProcSelfIo(out _))
        {
            return;
        }

        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            // Makes sure the write counter is not zero, so that it cannot be confused with an unrelated counter of the file.
            File.WriteAllText(path, "written bytes");
            using var process = Process.GetCurrentProcess();

            TryReadProcSelfIo(out (long ReadBytes, long WriteBytes) before).Should().BeTrue();
            (long? ReadBytes, long? WriteBytes) counters = TryCaptureProcessIo(process);
            TryReadProcSelfIo(out (long ReadBytes, long WriteBytes) after).Should().BeTrue();

            before.WriteBytes.Should().BePositive();
            counters.ReadBytes.Should().BeInRange(before.ReadBytes, after.ReadBytes, because: "rchar is the number of bytes read by the process and only grows");
            counters.WriteBytes.Should().BeInRange(before.WriteBytes, after.WriteBytes, because: "wchar is the number of bytes written by the process and only grows");
        }
        finally
        {
            File.Delete(path);
        }
    }

    public void ProcIoReadFailuresAreHandledForIoAndAccessExceptions()
    {
        IOException expectedIoException = new("The proc file could not be read.");

        TryCaptureProcIo(_ => throw expectedIoException).Should().Be((null, null));

        UnauthorizedAccessException expectedAccessException = new("The proc file is not accessible.");
        TryCaptureProcIo(_ => throw expectedAccessException).Should().Be((null, null));

        InvalidOperationException expectedOtherException = new("Unexpected reader failure.");
        TargetInvocationException observed = ((Action)(() => TryCaptureProcIo(_ => throw expectedOtherException)))
            .Should()
            .ThrowExactly<TargetInvocationException>()
            .Which;
        observed.InnerException.Should().BeSameAs(expectedOtherException);
    }

    public void ProcIoIsReadOnlyWhenTheProcFileExists()
    {
        string? checkedPath = null;
        int reads = 0;
        Func<string, IEnumerable<string>> readLines = path =>
        {
            reads++;
            path.Should().Be(ProcSelfIoPath);
            return ["rchar: 11", "wchar: 22"];
        };

        TryCaptureProcIoIfPresent(
            path =>
            {
                checkedPath = path;
                return false;
            },
            readLines).Should().Be((null, null), because: "a missing proc file means process I/O is unavailable");
        checkedPath.Should().Be(ProcSelfIoPath);
        reads.Should().Be(0, because: "the proc file must not be read when it does not exist");

        TryCaptureProcIoIfPresent(_ => true, readLines).Should().Be((11, 22));
        reads.Should().Be(1);
    }

    private static long? ParseCounter(string line)
        => (long?)ResourceSnapshotType.GetMethod("ParseCounter", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [line]);

    private static (long? ReadBytes, long? WriteBytes) TryCaptureProcessIo(Process process)
    {
        object result = ResourceSnapshotType.GetMethod("TryCaptureProcessIo", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [process])!;
        Type resultType = result.GetType();

        // On .NET Framework the adapter declares its own internal ValueTuple, which is not the type the tests were compiled against, so the fields are read by name instead of casting.
        return ((long?)resultType.GetField("Item1")!.GetValue(result), (long?)resultType.GetField("Item2")!.GetValue(result));
    }

    private static (long? ReadBytes, long? WriteBytes) TryCaptureProcIo(Func<string, IEnumerable<string>> readLines)
    {
        MethodInfo method = ResourceSnapshotType.GetMethod(
            "TryCaptureProcIo",
            BindingFlags.NonPublic | BindingFlags.Static,
            binder: null,
            types: [typeof(string), typeof(Func<string, IEnumerable<string>>)],
            modifiers: null)!;
        object result = method.Invoke(null, [ProcSelfIoPath, readLines])!;
        Type resultType = result.GetType();

        return ((long?)resultType.GetField("Item1")!.GetValue(result), (long?)resultType.GetField("Item2")!.GetValue(result));
    }

    private static (long? ReadBytes, long? WriteBytes) TryCaptureProcIoIfPresent(Func<string, bool> fileExists, Func<string, IEnumerable<string>> readLines)
    {
        MethodInfo method = ResourceSnapshotType.GetMethod("TryCaptureProcIoIfPresent", BindingFlags.NonPublic | BindingFlags.Static)!;
        object result = method.Invoke(null, [ProcSelfIoPath, fileExists, readLines])!;
        Type resultType = result.GetType();

        return ((long?)resultType.GetField("Item1")!.GetValue(result), (long?)resultType.GetField("Item2")!.GetValue(result));
    }

    private static bool TryReadProcSelfIo(out (long ReadBytes, long WriteBytes) counters)
    {
        counters = default;
        try
        {
            long? readBytes = null;
            long? writeBytes = null;
            foreach (string line in File.ReadAllLines(ProcSelfIoPath))
            {
                if (line.StartsWith("rchar:", StringComparison.Ordinal))
                {
                    readBytes = long.Parse(line.Substring(line.IndexOf(':') + 1).Trim(), CultureInfo.InvariantCulture);
                }
                else if (line.StartsWith("wchar:", StringComparison.Ordinal))
                {
                    writeBytes = long.Parse(line.Substring(line.IndexOf(':') + 1).Trim(), CultureInfo.InvariantCulture);
                }
            }

            if (readBytes is null || writeBytes is null)
            {
                return false;
            }

            counters = (readBytes.Value, writeBytes.Value);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
#endif
