// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Globalization;

using AwesomeAssertions;

using TestFramework.ForTestingMSTest;

namespace UnitTestFramework.Tests;

/// <summary>
/// Tests for class ExecutableConditionAttribute.
/// </summary>
/// <remarks>
/// This suite runs on the internal <see cref="TestContainer"/> engine (used to unit-test MSTest itself), which has no
/// parallel scheduler, so nothing here races today. Two methods mutate the process-wide <c>PATH</c> environment
/// variable (<see cref="IsConditionMet_WhenExecutableOnPath_ReturnsTrue"/>, <see cref="IsConditionMet_IsCachedPerExecutable"/>),
/// each restoring the original value in a <see langword="finally"/> block. The tests that evaluate
/// <see cref="ExecutableConditionAttribute.IsConditionMet"/> with a bare executable name depend on <c>PATH</c>, either
/// through <c>ExecutableExistsOnPath</c> or process executable resolution; the full-path test bypasses it. The class-level
/// <see cref="ResourceLockAttribute"/> on <see cref="WellKnownResources.EnvironmentVariables"/> below documents that
/// contended resource so a later MSTest opt-in for this project starts from a correct declaration instead of an
/// undeclared race.
/// </remarks>
[ResourceLock(WellKnownResources.EnvironmentVariables)]
public class ExecutableConditionAttributeTests : TestContainer
{
    public void ConstructorNullInputPartitionsPreserveExactParameterNames()
    {
        Action missingExecutable = () => _ = new ExecutableConditionAttribute(ConditionMode.Exclude, null!, []);
        Action missingArguments = () => _ = new ExecutableConditionAttribute(ConditionMode.Include, "tool", null!);
        missingExecutable.Should().ThrowExactly<ArgumentNullException>().Which.ParamName.Should().Be("executable");
        missingArguments.Should().ThrowExactly<ArgumentNullException>().Which.ParamName.Should().Be("arguments");
    }

#if NETFRAMEWORK
    public void FrameworkArgumentQuotingPreservesWhitespaceQuotesAndBackslashRuns()
    {
        MethodInfo method = typeof(ExecutableConditionAttribute).GetMethod("PasteArguments", BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach ((string[] arguments, string expected) in new (string[], string)[]
        {
            ([], string.Empty),
            ([string.Empty], "\"\""),
            (["word", @"p\q"], @"word p\q"),
            (["with space"], "\"with space\""),
            (["\""], "\"\\\"\""),
            (["a\\\"b"], "\"a\\\\\\\"b\""),
            (["a\\\\\"b"], "\"a\\\\\\\\\\\"b\""),
            (["tail \\"], "\"tail \\\\\""),
            (["tail \\\\"], "\"tail \\\\\\\\\""),
            (["with \\\\ space"], "\"with \\\\ space\""),
            (["\t", "\n", "\v", "\r"], "\"\t\" \"\n\" \"\v\" \r"),
        })
        {
            string actual = (string)method.Invoke(null, [arguments])!;
            actual.Should().Be(expected);
        }
    }
#endif

    public void Constructor_SetsCorrectMode()
    {
        var includeAttribute = new ExecutableConditionAttribute(ConditionMode.Include, "docker");
        var excludeAttribute = new ExecutableConditionAttribute(ConditionMode.Exclude, "docker");

        includeAttribute.Mode.Should().Be(ConditionMode.Include);
        excludeAttribute.Mode.Should().Be(ConditionMode.Exclude);
    }

    public void Constructor_SingleArgument_DefaultsToIncludeMode()
    {
        var attribute = new ExecutableConditionAttribute("docker");

        attribute.Mode.Should().Be(ConditionMode.Include);
    }

    public void Constructor_NullExecutable_Throws()
    {
        Action act = () => _ = new ExecutableConditionAttribute(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    public void Executable_ReturnsProvidedValue()
        => new ExecutableConditionAttribute("docker").Executable.Should().Be("docker");

    public void GroupName_IncludesExecutable()
        => new ExecutableConditionAttribute("docker").GroupName.Should().Be("ExecutableCondition:presence\0docker\0Include");

    public void GroupName_IncludesArguments()
        => new ExecutableConditionAttribute("docker", "version").GroupName
            .Should().Be("ExecutableCondition:run\0docker\0version\0Include");

    // A presence check for an executable literally named "foo bar" must not collide with running "foo" with the
    // argument "bar"; the null-character separator keeps the two distinct.
    public void GroupName_PresenceAndRunDoNotCollide()
        => new ExecutableConditionAttribute("foo bar").GroupName
            .Should().NotBe(new ExecutableConditionAttribute("foo", "bar").GroupName);

    // Include and Exclude for the same command must NOT share a GroupName, otherwise the two would land in the same
    // OR group and silently cancel each other out instead of being AND-ed.
    public void GroupName_DiffersByMode()
        => new ExecutableConditionAttribute(ConditionMode.Include, "docker").GroupName
            .Should().NotBe(new ExecutableConditionAttribute(ConditionMode.Exclude, "docker").GroupName);

    // The attribute must be immutable: mutating the array the caller passed must not change Arguments.
    public void Arguments_AreCopiedFromConstructorArray()
    {
        string[] args = ["version", "--format"];
        var attribute = new ExecutableConditionAttribute("docker", args);
        args[0] = "mutated";

        attribute.Arguments.Should().Equal("version", "--format");
    }

    public void Arguments_DefaultsToEmpty()
        => new ExecutableConditionAttribute("docker").Arguments.Should().BeEmpty();

    public void Arguments_ReturnsProvidedValues()
        => new ExecutableConditionAttribute("docker", "version", "--format", "json").Arguments
            .Should().Equal("version", "--format", "json");

    public void TimeoutSeconds_DefaultsTo30()
        => new ExecutableConditionAttribute("docker", "version").TimeoutSeconds.Should().Be(30);

    // A different GroupName per executable is what makes MSTest combine the conditions with a logical AND,
    // so requiring two different tools requires both of them to be available.
    public void GroupName_DiffersBetweenExecutables()
        => new ExecutableConditionAttribute("docker").GroupName
            .Should().NotBe(new ExecutableConditionAttribute("git").GroupName);

    public void IgnoreMessage_IncludeMode_ReturnsCorrectMessage()
        => new ExecutableConditionAttribute(ConditionMode.Include, "docker").IgnoreMessage
            .Should().Be("Test is only supported when executable 'docker' is available on PATH");

    public void IgnoreMessage_ExcludeMode_ReturnsCorrectMessage()
        => new ExecutableConditionAttribute(ConditionMode.Exclude, "docker").IgnoreMessage
            .Should().Be("Test is not supported when executable 'docker' is available on PATH");

    public void IgnoreMessage_WithArguments_MentionsCommandSucceeds()
        => new ExecutableConditionAttribute(ConditionMode.Include, "docker", "version").IgnoreMessage
            .Should().Be("Test is only supported when command 'docker version' succeeds");

    public void IsConditionMet_WhenExecutableMissing_ReturnsFalse()
    {
        // A randomized name that cannot exist on PATH (and is not cached from another test).
        var attribute = new ExecutableConditionAttribute($"definitely-not-a-real-tool-{Guid.NewGuid():N}");

        attribute.IsConditionMet.Should().BeFalse();
    }

    public void IsConditionMet_WhenExecutableOnPath_ReturnsTrue()
    {
        string directory = CreateTemporaryDirectory();
        bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        // Use an extension that resolves on each platform: PATHEXT on Windows, a bare file elsewhere.
        string commandName = $"fake-tool-{Guid.NewGuid():N}";
        string fileName = isWindows ? $"{commandName}.cmd" : commandName;
        File.WriteAllText(Path.Combine(directory, fileName), string.Empty);

        string originalPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        try
        {
            Environment.SetEnvironmentVariable("PATH", directory + Path.PathSeparator + originalPath);

            new ExecutableConditionAttribute(commandName).IsConditionMet.Should().BeTrue();
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }
    }

    public void IsConditionMet_WhenFullPathProvided_ReturnsTrue()
    {
        string directory = CreateTemporaryDirectory();
        string fullPath = Path.Combine(directory, $"fake-tool-{Guid.NewGuid():N}");
        File.WriteAllText(fullPath, string.Empty);

        new ExecutableConditionAttribute(fullPath).IsConditionMet.Should().BeTrue();
    }

    public void IsConditionMet_IsCachedPerExecutable()
    {
        string directory = CreateTemporaryDirectory();
        string commandName = $"cached-tool-{Guid.NewGuid():N}";
        bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        string fileName = isWindows ? $"{commandName}.cmd" : commandName;
        string filePath = Path.Combine(directory, fileName);
        File.WriteAllText(filePath, string.Empty);

        string originalPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        try
        {
            Environment.SetEnvironmentVariable("PATH", directory + Path.PathSeparator + originalPath);

            var attribute = new ExecutableConditionAttribute(commandName);
            attribute.IsConditionMet.Should().BeTrue();

            // Deleting the file should not change the result because the first probe is cached.
            File.Delete(filePath);
            attribute.IsConditionMet.Should().BeTrue();
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }
    }

    public void IsConditionMet_WhenCommandExitsZero_ReturnsTrue()
    {
        (string executable, string[] arguments) = ExitCommand(0);

        new ExecutableConditionAttribute(executable, arguments).IsConditionMet.Should().BeTrue();
    }

    public void IsConditionMet_WhenCommandExitsNonZero_ReturnsFalse()
    {
        (string executable, string[] arguments) = ExitCommand(1);

        new ExecutableConditionAttribute(executable, arguments).IsConditionMet.Should().BeFalse();
    }

    public void IsConditionMet_WhenExecutableMissingButArgumentsProvided_ReturnsFalse()
    {
        var attribute = new ExecutableConditionAttribute($"definitely-not-a-real-tool-{Guid.NewGuid():N}", "version");

        attribute.IsConditionMet.Should().BeFalse();
    }

    public void IsConditionMet_WhenCommandExceedsTimeout_ReturnsFalse()
    {
        bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        // Invoke ping/sleep directly (no shell wrapper) so killing the root process reliably stops the long-running
        // command even on TFMs where only the root process can be killed (no entire-process-tree kill).
        // Results are cached for the lifetime of the process, so each run uses a distinct command line: a random
        // per-reply wait (irrelevant for loopback replies) on Windows, and an ignored $0 for 'sh -c exec'.
        ExecutableConditionAttribute attribute = isWindows
            ? new ExecutableConditionAttribute("ping", "-n", "30", "-w", new Random().Next(1000, int.MaxValue).ToString(CultureInfo.InvariantCulture), "127.0.0.1") { TimeoutSeconds = 1 }
            : new ExecutableConditionAttribute("sh", "-c", "exec sleep 30", Guid.NewGuid().ToString("N")) { TimeoutSeconds = 1 };

        attribute.IsConditionMet.Should().BeFalse();
    }

#if NET
    public void IsConditionMet_WhenCommandExceedsTimeout_KillsTheWholeProcessTree()
    {
        // The probe starts a shell whose child shell writes a 'started' marker, waits ~5 seconds, then writes a 'done'
        // marker. Once the 3-second probe times out, killing only the root shell would leave the child to write the
        // 'done' marker. The same command with a long timeout is a positive control showing it can write both markers;
        // because it starts after the killed probe returns, a surviving child from the killed tree (which began its
        // identical wait earlier) would have written its own 'done' marker before the control writes its marker. The
        // killed tree's marker is therefore checked after the control rather than after an absolute delay.
        // On Windows, '^' keeps the outer cmd from interpreting the operators meant for the inner one.
        string directory = CreateTemporaryDirectory();
        try
        {
            (string killedStarted, string killedDone) = (JoinPath(directory, "killed-started.txt"), JoinPath(directory, "killed-done.txt"));
            CreateTreeCommand(killedStarted, killedDone, timeoutSeconds: 3).IsConditionMet.Should().BeFalse();
            File.Exists(killedStarted).Should().BeTrue("the child shell started before the probe timed out");

            (string controlStarted, string controlDone) = (JoinPath(directory, "control-started.txt"), JoinPath(directory, "control-done.txt"));
            CreateTreeCommand(controlStarted, controlDone, timeoutSeconds: 60).IsConditionMet.Should().BeTrue();
            File.Exists(controlStarted).Should().BeTrue();
            File.Exists(controlDone).Should().BeTrue();

            File.Exists(killedDone).Should().BeFalse("the child shell was killed with its parent");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        static ExecutableConditionAttribute CreateTreeCommand(string started, string done, int timeoutSeconds)
            => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? new ExecutableConditionAttribute("cmd", "/c", "cmd", "/c", "type", "nul", "^>", started, "^&", "ping", "-n", "6", "127.0.0.1", "^>nul", "^&", "type", "nul", "^>", done) { TimeoutSeconds = timeoutSeconds }
                : new ExecutableConditionAttribute("sh", "-c", $"sh -c 'touch \"{started}\"; sleep 5; touch \"{done}\"'; true") { TimeoutSeconds = timeoutSeconds };
    }
#endif

    public void IgnoreMessage_WithSeveralArguments_SeparatesArgumentsWithSpaces()
        => new ExecutableConditionAttribute(ConditionMode.Exclude, "docker", "version", "--format").IgnoreMessage
            .Should().Be("Test is not supported when command 'docker version --format' succeeds");

    public void GroupName_SeparatesEachArgument()
    {
        var attribute = new ExecutableConditionAttribute("tool", "ab", "c");

        attribute.GroupName.Should().Be("ExecutableCondition:run\0tool\0ab\0c\0Include");
        attribute.GroupName.Should().NotBe(new ExecutableConditionAttribute("tool", "a", "bc").GroupName);
    }

    public void IsConditionMet_PresenceAndRunResultsAreCachedSeparately()
    {
        (string executable, string[] arguments) = ExitCommand(1);

        new ExecutableConditionAttribute(executable).IsConditionMet.Should().BeTrue();
        new ExecutableConditionAttribute(executable, arguments).IsConditionMet.Should().BeFalse();
    }

    // Both argument lists concatenate to the same text, so the cached results only stay distinct when every
    // argument boundary is part of the cache key.
    public void IsConditionMet_RunResultsAreCachedPerArgumentBoundary()
    {
        string tag = Guid.NewGuid().ToString("N");
        (string executable, string[] succeeding, string[] failing) = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? ("cmd", new[] { "/c", "exit", "0", tag }, new[] { "/c", "exi", "t0", tag })
            : ("sh", new[] { "-c", "exit 0", tag }, new[] { "-c", "exit 0" + tag });

        new ExecutableConditionAttribute(executable, succeeding).IsConditionMet.Should().BeTrue();
        new ExecutableConditionAttribute(executable, failing).IsConditionMet.Should().BeFalse();
    }

    public void IsConditionMet_WithNonPositiveTimeout_WaitsForCommandToExit()
    {
        (string executable, string[] arguments) = ExitCommand(0);

        new ExecutableConditionAttribute(executable, arguments) { TimeoutSeconds = 0 }.IsConditionMet.Should().BeTrue();
        new ExecutableConditionAttribute(executable, arguments) { TimeoutSeconds = -1 }.IsConditionMet.Should().BeTrue();
    }

    public void IsConditionMet_WithPositiveTimeout_WaitsInSecondsForCommandToExit()
    {
        // The successful child takes about three seconds. A 15-second timeout comfortably allows it, while a
        // unit-conversion regression such as 100 ms per second would only allow 1.5 seconds and time out.
        string tag = Guid.NewGuid().ToString("N");
        (string executable, string[] arguments) = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? ("cmd", new[] { "/c", $"set \"TIMEOUT_TEST_{tag}=1\" & ping -n 4 127.0.0.1 >nul" })
            : ("sh", new[] { "-c", "sleep 3; exit 0", tag });

        new ExecutableConditionAttribute(executable, arguments) { TimeoutSeconds = 15 }.IsConditionMet.Should().BeTrue();

        (executable, arguments) = ExitCommand(0);
        new ExecutableConditionAttribute(executable, arguments) { TimeoutSeconds = int.MaxValue }.IsConditionMet.Should().BeTrue();
    }

    // Windows resolves a bare name through every PATHEXT entry; other platforms only accept an exact file name.
    public void IsConditionMet_ResolvesBareNameThroughCustomPathExtOnlyOnWindows()
        => WithToolDirectory(".FOO", (directory, commandName) =>
        {
            File.WriteAllText(JoinPath(directory, Path.GetFileName(commandName) + ".foo"), string.Empty);

            new ExecutableConditionAttribute(commandName).IsConditionMet
                .Should().Be(RuntimeInformation.IsOSPlatform(OSPlatform.Windows));
        });

    public void IsConditionMet_CustomPathExtReplacesDefaultExtensions()
        => WithToolDirectory(".FOO", (directory, commandName) =>
        {
            File.WriteAllText(JoinPath(directory, Path.GetFileName(commandName) + ".cmd"), string.Empty);

            new ExecutableConditionAttribute(commandName).IsConditionMet.Should().BeFalse();
        });

    public void IsConditionMet_EmptyPathExtFallsBackToDefaultExtensionsOnWindows()
        => WithToolDirectory(string.Empty, (directory, commandName) =>
        {
            File.WriteAllText(JoinPath(directory, Path.GetFileName(commandName) + ".bat"), string.Empty);

            new ExecutableConditionAttribute(commandName).IsConditionMet
                .Should().Be(RuntimeInformation.IsOSPlatform(OSPlatform.Windows));
        });

    public void IsConditionMet_NameWithExtensionRequiresExactFile()
        => WithToolDirectory(".FOO", (directory, commandName) =>
        {
            File.WriteAllText(JoinPath(directory, Path.GetFileName(commandName) + ".cmd"), string.Empty);

            new ExecutableConditionAttribute(commandName + ".cmd").IsConditionMet.Should().BeTrue();
            new ExecutableConditionAttribute(commandName + ".bat").IsConditionMet.Should().BeFalse();
        });

    // A name that already has an extension is never combined with PATHEXT entries, on any platform.
    public void IsConditionMet_NameWithExtensionIgnoresPathExt()
        => WithToolDirectory(".FOO", (directory, commandName) =>
        {
            File.WriteAllText(JoinPath(directory, Path.GetFileName(commandName) + ".v2.foo"), string.Empty);

            new ExecutableConditionAttribute(commandName + ".v2").IsConditionMet.Should().BeFalse();
        });

    // Without PATHEXT, Windows probes the exact name and every default executable extension.
    public void IsConditionMet_EmptyPathExtProbesEachDefaultExtensionOnWindows()
    {
        bool isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        foreach (string extension in new[] { string.Empty, ".exe", ".cmd", ".com" })
        {
            WithToolDirectory(string.Empty, (directory, commandName) =>
            {
                File.WriteAllText(JoinPath(directory, Path.GetFileName(commandName) + extension), string.Empty);

                new ExecutableConditionAttribute(commandName).IsConditionMet
                    .Should().Be(isWindows || extension.Length == 0, $"a tool with extension '{extension}' exists");
            });
        }
    }

    // A presence probe doesn't run anything, so its cached result is shared across timeouts.
    public void IsConditionMet_PresenceResultIsCachedIndependentlyOfTimeout()
    {
        string directory = CreateTemporaryDirectory();
        try
        {
            string toolPath = JoinPath(directory, "tool.cmd");
            File.WriteAllText(toolPath, string.Empty);
            new ExecutableConditionAttribute(toolPath) { TimeoutSeconds = 30 }.IsConditionMet.Should().BeTrue();

            File.Delete(toolPath);

            new ExecutableConditionAttribute(toolPath) { TimeoutSeconds = 5 }.IsConditionMet.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // Both redirected streams must be drained: otherwise a process writing more than the pipe buffer blocks forever
    // and the probe times out instead of observing the zero exit code.
    public void IsConditionMet_DrainsLargeStandardOutputAndError()
    {
        string directory = CreateTemporaryDirectory();
        try
        {
            string payloadPath = JoinPath(directory, "payload.txt");
            File.WriteAllText(payloadPath, new string('x', 1024 * 1024));

            foreach (bool toStandardError in new[] { false, true })
            {
                (string executable, string[] arguments) = CopyFileCommand(payloadPath, toStandardError);

                new ExecutableConditionAttribute(executable, arguments) { TimeoutSeconds = 30 }.IsConditionMet
                    .Should().BeTrue(toStandardError ? "stderr is drained" : "stdout is drained");
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void WithToolDirectory(string pathExt, Action<string, string> assert)
    {
        string directory = CreateTemporaryDirectory();
        string commandName = $"pathext-tool-{Guid.NewGuid():N}";
        string? originalPath = Environment.GetEnvironmentVariable("PATH");
        string? originalPathExt = Environment.GetEnvironmentVariable("PATHEXT");
        try
        {
            Environment.SetEnvironmentVariable("PATH", directory + Path.PathSeparator + originalPath);
            Environment.SetEnvironmentVariable("PATHEXT", pathExt);

            assert(directory, commandName);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
            Environment.SetEnvironmentVariable("PATHEXT", originalPathExt);
            Directory.Delete(directory, recursive: true);
        }
    }

    // Produces a per-OS command guaranteed to be on PATH that exits with the given code. Results are cached for the
    // lifetime of the process, so a unique trailing argument (ignored by both shells) forces a fresh evaluation.
    private static (string Executable, string[] Arguments) ExitCommand(int exitCode)
    {
        string tag = Guid.NewGuid().ToString("N");
        return RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? ("cmd", ["/c", "exit", exitCode.ToString(CultureInfo.InvariantCulture), tag])
            : ("sh", ["-c", $"exit {exitCode}", tag]);
    }

    // Produces a per-OS command that copies the given file to stdout (or stderr) and exits with code zero.
    private static (string Executable, string[] Arguments) CopyFileCommand(string path, bool toStandardError)
        => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? ("cmd", toStandardError ? ["/c", "type", path, "1>&2"] : ["/c", "type", path])
            : ("sh", ["-c", toStandardError ? "cat \"$1\" 1>&2" : "cat \"$1\"", "sh", path]);

    // Path.Combine silently discards earlier segments when a later one is rooted; the segments here are always
    // relative file names, so join them explicitly.
    private static string JoinPath(string directory, string fileName)
#if NETFRAMEWORK
        => string.Concat(directory, Path.DirectorySeparatorChar.ToString(), fileName);
#else
        => Path.Join(directory, fileName);
#endif

    private static string CreateTemporaryDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        return directory;
    }
}
