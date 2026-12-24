// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

extern alias PlatformMSBuild;

using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;

using Microsoft.Testing.Extensions.MSBuild;

using StackTraceRegexHelper = PlatformMSBuild::Microsoft.Testing.Platform.Helpers.StackTraceRegexHelper;
using SystemTask = PlatformMSBuild::Microsoft.Testing.Platform.Helpers.SystemTask;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class LinkedPlatformHelpersTests(TestContext testContext)
{
    [TestMethod]
    [DataRow("2ms", 2d)]
    [DataRow("2MIL", 2d)]
    [DataRow("2 seconds", 2_000d)]
    [DataRow("2 min", 120_000d)]
    [DataRow("1.5h", 5_400_000d)]
    [DataRow("2 days", 172_800_000d)]
    public void ParseRequireSuffix_RecognizedUnit_ReturnsDuration(string input, double milliseconds)
    {
        foreach (Type parser in GetLinkedTypes("Helpers.TimeSpanParser"))
        {
            var parse = (Func<string?, TimeSpan>)parser.GetMethod("ParseRequireSuffix")!.CreateDelegate(typeof(Func<string?, TimeSpan>));
            Assert.AreEqual(TimeSpan.FromMilliseconds(milliseconds), parse(input), parser.Assembly.GetName().Name);
        }
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("2")]
    [DataRow("2 fortnights")]
    [DataRow("\u0662s")]
    [DataRow("999999999999999d")]
    public void TryParseRequireSuffix_InvalidInput_ReturnsFalseAndClearsResult(string? input)
    {
        foreach (Type parser in GetLinkedTypes("Helpers.TimeSpanParser"))
        {
            var tryParse = (TryParseDuration)parser.GetMethod("TryParseRequireSuffix")!.CreateDelegate(typeof(TryParseDuration));
            Assert.IsFalse(tryParse(input, out TimeSpan result), parser.Assembly.GetName().Name);
            Assert.AreEqual(TimeSpan.Zero, result);
        }
    }

    [TestMethod]
    public void Parse_InvalidInput_ExplainsWhetherSuffixIsRequired()
    {
        foreach (Type parser in GetLinkedTypes("Helpers.TimeSpanParser"))
        {
            var parse = (Func<string?, TimeSpan>)parser.GetMethod("Parse", [typeof(string)])!.CreateDelegate(typeof(Func<string?, TimeSpan>));
            var parseRequireSuffix = (Func<string?, TimeSpan>)parser.GetMethod("ParseRequireSuffix")!.CreateDelegate(typeof(Func<string?, TimeSpan>));

            FormatException defaultError = Assert.ThrowsExactly<FormatException>(() => parse("bogus"));
            Assert.StartsWith("The value 'bogus' is not a valid time string.", defaultError.Message);
            Assert.EndsWith("A bare number defaults to milliseconds.", defaultError.Message);

            FormatException suffixError = Assert.ThrowsExactly<FormatException>(() => parseRequireSuffix("2"));
            Assert.StartsWith("The value '2' is not a valid time string.", suffixError.Message);
            Assert.EndsWith("A unit suffix is required.", suffixError.Message);
        }
    }

    [TestMethod]
    public void TryParse_UnknownDefaultUnit_RejectsBareNumberButHonorsExplicitUnit()
    {
        foreach (Type parser in GetLinkedTypes("Helpers.TimeSpanParser"))
        {
            Type unit = parser.Assembly.GetType("Microsoft.Testing.Platform.Helpers.TimeSpanDefaultUnit", throwOnError: true)!;
            MethodInfo tryParse = parser.GetMethod("TryParse", [typeof(string), unit, typeof(TimeSpan).MakeByRefType()])!;
            object unknown = Enum.ToObject(unit, -1);
            object?[] arguments = ["2", unknown, TimeSpan.FromDays(1)];

            Assert.IsFalse((bool)tryParse.Invoke(null, arguments)!, parser.Assembly.GetName().Name);
            Assert.AreEqual(TimeSpan.Zero, (TimeSpan)arguments[2]!);

            arguments[0] = "2s";
            Assert.IsTrue((bool)tryParse.Invoke(null, arguments)!, parser.Assembly.GetName().Name);
            Assert.AreEqual(TimeSpan.FromSeconds(2), (TimeSpan)arguments[2]!);
        }
    }

    [TestMethod]
    public void Ensure_FalseCondition_ReportsProvidedDiagnostic()
    {
        foreach (Type guard in GetLinkedTypes("Helpers.ApplicationStateGuard"))
        {
            var ensure = (Action<bool, string>)guard.GetMethod("Ensure", [typeof(bool), typeof(string)])!.CreateDelegate(typeof(Action<bool, string>));
            ensure(true, "Handler was registered");
            InvalidOperationException error = Assert.ThrowsExactly<InvalidOperationException>(() => ensure(false, "Handler was not registered"));
            Assert.AreEqual("Handler was not registered", error.Message);

            var ensureWithLocation = (Action<bool, string?, int>)guard.GetMethod("Ensure", [typeof(bool), typeof(string), typeof(int)])!
                .CreateDelegate(typeof(Action<bool, string?, int>));
            ensureWithLocation(true, "Handler.cs", 27);
            error = Assert.ThrowsExactly<InvalidOperationException>(() => ensureWithLocation(false, "Handler.cs", 27));
            Assert.AreEqual("Unexpected state in file 'Handler.cs' at line '27'", error.Message);
        }
    }

    [TestMethod]
    public void LinkedPipeShutdownMessage_UsesTheSameCoreResourceManagerForRepeatedLookups()
    {
        foreach (Type resources in GetLinkedTypes("Resources.PlatformResources"))
        {
            const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
            PropertyInfo resourceManager = resources.GetProperty("ResourceManager", Flags)!;
            ResourceManager manager = Assert.IsInstanceOfType<ResourceManager>(resourceManager.GetValue(null));
            Assert.AreEqual("Microsoft.Testing.Platform.Resources.PlatformResources", manager.BaseName);
            Assert.AreSame(manager, resourceManager.GetValue(null));
            Assert.AreEqual(
                "Method '{0}' did not exit successfully",
                manager.GetString("InternalLoopAsyncDidNotExitSuccessfullyErrorMessage", CultureInfo.InvariantCulture));

            CultureInfo savedCulture = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
                Assert.AreEqual(
                    "Method '{0}' did not exit successfully",
                    resources.GetProperty("InternalLoopAsyncDidNotExitSuccessfullyErrorMessage", Flags)!.GetValue(null));
            }
            finally
            {
                CultureInfo.CurrentUICulture = savedCulture;
            }
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void CreateFrameRegexPattern_PreservesCodeAndOptionalSourceLocation(bool matchFramesWithoutLocation)
    {
        CultureInfo savedCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            string pattern = StackTraceRegexHelper.CreateFrameRegexPattern(matchFramesWithoutLocation);
            Regex regex = new(pattern, RegexOptions.CultureInvariant, StackTraceRegexHelper.MatchTimeout);

            Match locatedFrame = regex.Match("   at Test.Run() in /work/my source.cs:line 42");
            Assert.IsTrue(locatedFrame.Success);
            Assert.AreEqual(
                ("Test.Run()", "/work/my source.cs", "42"),
                (locatedFrame.Groups["code"].Value, locatedFrame.Groups["file"].Value, locatedFrame.Groups["line"].Value));

            Match locationlessFrame = regex.Match("   at Test.Run()");
            Assert.AreEqual(matchFramesWithoutLocation, locationlessFrame.Success);
            if (matchFramesWithoutLocation)
            {
                Assert.AreEqual("Test.Run()", locationlessFrame.Groups["code1"].Value);
                Assert.IsFalse(locationlessFrame.Groups["file"].Success);
            }

            Assert.DoesNotMatchRegex(regex, "note:    at Test.Run() in /work/my source.cs:line 42");
        }
        finally
        {
            CultureInfo.CurrentUICulture = savedCulture;
        }
    }

    [TestMethod]
    public async Task RunLongRunning_AlreadyCanceled_DoesNotInvokeCallbackAsync()
    {
        int calls = 0;
        await new SystemTask().RunLongRunning(
            () =>
            {
                Interlocked.Increment(ref calls);
                return Task.CompletedTask;
            },
            "Canceled MSBuild worker",
            new CancellationToken(canceled: true)).WaitAsync(TimeSpan.FromSeconds(10), testContext.CancellationToken);

        Assert.AreEqual(0, calls);
    }

    [TestMethod]
    public async Task RunLongRunning_ActiveRequest_CompletesOnNamedBackgroundThreadAsync()
    {
        const string ThreadName = "MSBuild worker";
        (string? Name, bool IsBackground) worker = default;
        await new SystemTask().RunLongRunning(
            () =>
            {
                worker = (Thread.CurrentThread.Name, Thread.CurrentThread.IsBackground);
                return Task.CompletedTask;
            },
            ThreadName,
            testContext.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), testContext.CancellationToken);

        Assert.AreEqual((ThreadName, true), worker);
    }

    // Bazel-built hosts resolve dependencies through runtimeconfig probing paths relative to Bazel's test
    // directory, but MSTest moves this process to the module directory. Start child hosts from the directory
    // those probes expect.
    internal static string GetChildProcessWorkingDirectory()
        => Environment.GetEnvironmentVariable("TEST_SRCDIR") is { Length: > 0 } runfiles
            && Environment.GetEnvironmentVariable("TEST_WORKSPACE") is { Length: > 0 } workspace
                ? Path.Combine(runfiles, workspace)
                : AppContext.BaseDirectory;

    internal static IEnumerable<Type> GetLinkedTypes(string name)
    {
        string fullName = $"Microsoft.Testing.Platform.{name}";
        yield return typeof(ConfigurationFileTask).Assembly.GetType(fullName, throwOnError: true)!;
        yield return typeof(MSBuildCommandLineProvider).Assembly.GetType(fullName, throwOnError: true)!;
    }

    private delegate bool TryParseDuration(string? input, out TimeSpan result);
}
