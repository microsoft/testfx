// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.Testing.TestInfrastructure;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class GlobalConfigGeneratorContinuationTests
{
    // Bazel has no MSBuild artifacts layout: it supplies its published generator and runs it with its DOTNET_ROOT.
    private const string BazelToolPathVariable = "TESTFX_BAZEL_GLOBAL_CONFIGS_GENERATOR";

    [TestMethod]
    public async Task MissingOutputPathFailsBeforeProducingFiles()
    {
        using var directory = new OwnedDirectory();

        ToolResult result = await RunToolAsync(directory.Path, provideOutputPath: false);

        Assert.AreNotEqual(0, result.ExitCode, result.StandardOutput);
        Assert.Contains("System.InvalidOperationException: OUTPUT_PATH environment variable is not set.", result.StandardError);
        Assert.IsEmpty(Directory.GetFiles(directory.Path, "*", SearchOption.AllDirectories));
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows, IgnoreMessage = "Environment-driven crash dumps are supported on Unix.")]
    public async Task MissingOutputPathWithInheritedCrashDumpSettingsDoesNotProduceDump()
    {
        using var directory = new OwnedDirectory();
        string dumpPath = System.IO.Path.Combine(directory.Path, "unexpected_%p.dmp");

        // Keep any unexpected dump small while exercising the CI inheritance.
        ToolResult result = await RunToolAsync(
            directory.Path,
            provideOutputPath: false,
            environmentVariables: new Dictionary<string, string>
            {
                ["DOTNET_DbgEnableMiniDump"] = "1",
                ["COMPlus_DbgEnableMiniDump"] = "1",
                ["DOTNET_DbgMiniDumpName"] = dumpPath,
                ["COMPlus_DbgMiniDumpName"] = dumpPath,
                ["DOTNET_DbgMiniDumpType"] = "1",
                ["COMPlus_DbgMiniDumpType"] = "1",
            });

        Assert.AreNotEqual(0, result.ExitCode, result.StandardOutput);
        Assert.Contains("System.InvalidOperationException: OUTPUT_PATH environment variable is not set.", result.StandardError);
        Assert.IsEmpty(Directory.GetFiles(directory.Path, "*", SearchOption.AllDirectories), result.StandardOutput);
    }

    [TestMethod]
    public async Task ActualAnalyzerAssemblyProducesAllFourModeConfigurations()
    {
#if DEBUG
        const string expectedConfiguration = "Debug";
#else
        const string expectedConfiguration = "Release";
#endif
        if (GetBazelToolPath() is null)
        {
            Assert.AreEqual(expectedConfiguration, Directory.GetParent(System.IO.Path.GetDirectoryName(GetToolPath())!)!.Name);
        }

        using var directory = new OwnedDirectory();
        string analyzer = System.IO.Path.Combine(directory.Path, "MSTest.Analyzers.dll");
        File.Copy(typeof(UseParallelizeAttributeAnalyzer).Assembly.Location, analyzer);

        // Build outputs can be read-only (as under Bazel); the copy must remain deletable.
        File.SetAttributes(analyzer, FileAttributes.Normal);

        ToolResult result = await RunToolAsync(directory.Path);

        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        AssertModeFiles(directory.Path);
        foreach ((string mode, string severity) in new[]
        {
            ("none", "none"),
            ("default", "suggestion"),
            ("recommended", "warning"),
            ("all", "warning"),
        })
        {
            string text = ReadMode(directory.Path, mode);
            Assert.Contains($"dotnet_diagnostic.MSTEST0001.severity = {severity}{Environment.NewLine}", text);
            Assert.Contains($"dotnet_diagnostic.MSTEST0059.severity = {(mode == "none" ? "none" : "warning")}{Environment.NewLine}", text);
            string[] identifiers = text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.StartsWith("dotnet_diagnostic.", StringComparison.Ordinal))
                .Select(line => line.Substring("dotnet_diagnostic.".Length, "MSTEST0001".Length))
                .ToArray();
            Assert.AreSequenceEqual(identifiers.OrderBy(id => id, StringComparer.Ordinal).ToArray(), identifiers);
            Assert.AreEqual(identifiers.Length, identifiers.Distinct(StringComparer.Ordinal).Count());
        }
    }

    [TestMethod]
    public async Task FixtureRulesProduceOrderedModeSpecificSeverities()
    {
        using var directory = new OwnedDirectory();
        await EmitAnalyzerAsync(directory.Path, """
            new DiagnosticDescriptor("COV0008", "Hidden opt-in rule", "Message", "Contract", DiagnosticSeverity.Hidden, false, customTags: new[] { "DisableInAllMode" }),
            new DiagnosticDescriptor("COV0007", "Escalated rule", "Message", "Contract", DiagnosticSeverity.Warning, true, customTags: new[] { "EscalateToErrorInRecommended" }),
            new DiagnosticDescriptor("COV0006", "Opt-in rule", "Message", "Contract", DiagnosticSeverity.Info, false, customTags: new[] { "DisableInAllMode" }),
            new DiagnosticDescriptor("COV0005", "Hidden rule", "Message", "Contract", DiagnosticSeverity.Hidden, true),
            new DiagnosticDescriptor("COV0004", "Error rule", "Message", "Contract", DiagnosticSeverity.Error, true),
            new DiagnosticDescriptor("COV0003", "Disabled rule", "Message", "Contract", DiagnosticSeverity.Info, false),
            new DiagnosticDescriptor("COV0002", "Info rule", "Message", "Contract", DiagnosticSeverity.Info, true),
            new DiagnosticDescriptor("COV0002", "Info rule", "Message", "Contract", DiagnosticSeverity.Info, true),
            new DiagnosticDescriptor("COV0001", new CultureAwareTitle(), "Message", "Contract", DiagnosticSeverity.Warning, true)
            """,
            """
            internal sealed class CultureAwareTitle : LocalizableString
            {
                protected override string GetText(System.IFormatProvider? formatProvider)
                    => $"Warning rule ({System.Globalization.CultureInfo.CurrentCulture.Name}/{System.Globalization.CultureInfo.CurrentUICulture.Name})";

                protected override bool AreEqual(object? other) => other is CultureAwareTitle;
                protected override int GetHash() => 0;
            }
            """);

        // Set the starting cultures before the tool's entry point, without changing the test host.
        const string startupHookName = "CultureStartupHook";
        await EmitAssemblyAsync(directory.Path, """
            using System.Globalization;

            internal static class StartupHook
            {
                public static void Initialize()
                {
                    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
                }
            }
            """, startupHookName);
        ToolResult result = await RunToolAsync(directory.Path, environmentVariables: new Dictionary<string, string>
        {
            ["DOTNET_STARTUP_HOOKS"] = System.IO.Path.Combine(directory.Path, startupHookName + ".dll"),
        });

        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        AssertModeFiles(directory.Path);
        AssertMode(
            directory.Path, "None",
            ["none", "none", "none", "error", "none", "none", "none", "none"]);
        AssertMode(
            directory.Path, "Default",
            ["warning", "suggestion", "none", "error", "silent", "none", "warning", "none"]);
        AssertMode(
            directory.Path, "Recommended",
            ["warning", "warning", "none", "error", "suggestion", "none", "error", "none"]);
        AssertMode(
            directory.Path, "All",
            ["warning", "warning", "warning", "error", "warning", "none", "error", "none"]);
    }

    [TestMethod]
    [DataRow("DisabledWarning", "DiagnosticSeverity.Warning, false", "", "Rules with severity >= Warning are expected to be enabled by default.", DisplayName = "DisabledWarning")]
    [DataRow("EnabledOptIn", "DiagnosticSeverity.Info, true", "DisableInAllMode", "Rules with DisableInAllMode custom tag are expected to be disabled by default and have severity Info.", DisplayName = "EnabledOptIn")]
    [DataRow("InfoEscalation", "DiagnosticSeverity.Info, false", "EscalateToErrorInRecommended", "Is it intended that default severity is not warning when escalating to error in recommended mode?", DisplayName = "InfoEscalation")]
    [DataRow("InvalidSeverity", "(DiagnosticSeverity)23, true", "", "Unexpected severity '23'.", DisplayName = "InvalidSeverity")]
    public async Task InvalidRulePolicyFailsWithoutPartialConfigurations(
        string policy,
        string severityAndEnablement,
        string tag,
        string expectedMessage)
    {
        using var directory = new OwnedDirectory();
        await EmitAnalyzerAsync(directory.Path, $$"""
            new DiagnosticDescriptor("COV0001", "{{policy}}", "Message", "Contract", {{severityAndEnablement}}, customTags: new[] { "{{tag}}" })
            """);

        ToolResult result = await RunToolAsync(directory.Path);

        Assert.AreNotEqual(0, result.ExitCode, result.StandardOutput);
        Assert.Contains($"System.InvalidOperationException: {expectedMessage}", result.StandardError);
        Assert.IsFalse(Directory.Exists(System.IO.Path.Combine(directory.Path, "globalconfigs")));
    }

    [TestMethod]
    public async Task ConflictingDuplicateRuleFailsWithoutPartialConfigurations()
    {
        using var directory = new OwnedDirectory();
        await EmitAnalyzerAsync(directory.Path, """
            new DiagnosticDescriptor("COV0001", "First", "Message", "Contract", DiagnosticSeverity.Warning, true),
            new DiagnosticDescriptor("COV0001", "Conflicting", "Message", "Contract", DiagnosticSeverity.Info, true)
            """);

        ToolResult result = await RunToolAsync(directory.Path);

        Assert.AreNotEqual(0, result.ExitCode, result.StandardOutput);
        Assert.Contains("System.InvalidOperationException: Rule 'COV0001' has conflicting severities 'Warning' and 'Info'.", result.StandardError);
        Assert.IsFalse(Directory.Exists(System.IO.Path.Combine(directory.Path, "globalconfigs")));
    }

    [TestMethod]
    public async Task MissingAnalyzerAssemblyFailsWithoutPartialConfigurations()
    {
        using var directory = new OwnedDirectory();

        ToolResult result = await RunToolAsync(directory.Path);

        Assert.AreNotEqual(0, result.ExitCode, result.StandardOutput);
        Assert.Contains("System.IO.FileNotFoundException", result.StandardError);
        Assert.Contains("MSTest.Analyzers.dll", result.StandardError);
        Assert.IsEmpty(Directory.GetFiles(directory.Path, "*", SearchOption.AllDirectories));
    }

    [TestMethod]
    public async Task AnalyzerWithThrowingConstructorDoesNotProduceConfigurations()
    {
        using var directory = new OwnedDirectory();
        await EmitAssemblyAsync(directory.Path, """
            using System;
            using System.Collections.Immutable;
            using Microsoft.CodeAnalysis;
            using Microsoft.CodeAnalysis.Diagnostics;

            [DiagnosticAnalyzer(LanguageNames.CSharp)]
            public sealed class FailingAnalyzer : DiagnosticAnalyzer
            {
                public FailingAnalyzer() => throw new InvalidOperationException("Fixture analyzer construction failed.");
                public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray<DiagnosticDescriptor>.Empty;
                public override void Initialize(AnalysisContext context) { }
            }
            """);

        ToolResult result = await RunToolAsync(directory.Path);

        Assert.AreNotEqual(0, result.ExitCode, result.StandardOutput);
        Assert.Contains("System.InvalidOperationException: Fixture analyzer construction failed.", result.StandardError);
        Assert.IsFalse(Directory.Exists(System.IO.Path.Combine(directory.Path, "globalconfigs")));
    }

    [TestMethod]
    public async Task AssemblyWithoutAnalyzersProducesFourEmptyConfigurations()
    {
        using var directory = new OwnedDirectory();
        await EmitAssemblyAsync(directory.Path, "public sealed class NotAnAnalyzer { }");

        ToolResult result = await RunToolAsync(directory.Path);

        Assert.AreEqual(0, result.ExitCode, result.StandardError);
        AssertModeFiles(directory.Path);
        foreach (string mode in new[] { "None", "Default", "Recommended", "All" })
        {
            string expected = $"# A GlobalConfig file for the '{mode}' MSTest analysis mode.{Environment.NewLine}{Environment.NewLine}"
                + $"is_global = true{Environment.NewLine}global_level = -100{Environment.NewLine}{Environment.NewLine}";
            Assert.AreEqual(expected, ReadMode(directory.Path, mode.ToLowerInvariant()));
        }
    }

    private static void AssertModeFiles(string directory)
        => Assert.AreSequenceEqual(
            new[]
            {
                "mstest-none.globalconfig",
                "mstest-default.globalconfig",
                "mstest-recommended.globalconfig",
                "mstest-all.globalconfig",
            },
            Directory.GetFiles(System.IO.Path.Combine(directory, "globalconfigs"))
                .Select(System.IO.Path.GetFileName)
                .ToArray(),
            SequenceOrder.InAnyOrder);

    private static void AssertMode(string directory, string mode, string[] severities)
    {
        string[] titles = ["Warning rule (en-US/en-US)", "Info rule", "Disabled rule", "Error rule", "Hidden rule", "Opt-in rule", "Escalated rule", "Hidden opt-in rule"];
        var expected = new StringBuilder();
        expected.AppendLine("# A GlobalConfig file for the '" + mode + "' MSTest analysis mode.");
        expected.AppendLine();
        expected.AppendLine("is_global = true");
        expected.AppendLine("global_level = -100");
        expected.AppendLine();
        for (int index = 0; index < titles.Length; index++)
        {
            string id = "COV" + (index + 1).ToString("0000", CultureInfo.InvariantCulture);
            expected.AppendLine("# " + id + ": " + titles[index]);
            expected.AppendLine("dotnet_diagnostic." + id + ".severity = " + severities[index]);
            expected.AppendLine();
        }

        Assert.AreEqual(expected.ToString(), ReadMode(directory, mode.ToLowerInvariant()));
    }

    private static string ReadMode(string directory, string mode)
        => File.ReadAllText(System.IO.Path.Combine(directory, "globalconfigs", $"mstest-{mode}.globalconfig"));

    private static Task EmitAnalyzerAsync(string directory, string descriptors, string additionalTypes = "")
        => EmitAssemblyAsync(directory, $$"""
            #nullable enable
            using System.Collections.Immutable;
            using Microsoft.CodeAnalysis;
            using Microsoft.CodeAnalysis.Diagnostics;
            [DiagnosticAnalyzer(LanguageNames.CSharp)]
            public sealed class ContractAnalyzer : DiagnosticAnalyzer
            {
                public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; }
                    = ImmutableArray.Create<DiagnosticDescriptor>(new DiagnosticDescriptor[] { {{descriptors}} });
                public override void Initialize(AnalysisContext context) { }
            }
            {{additionalTypes}}
            """);

    private static async Task EmitAssemblyAsync(string directory, string source, string assemblyName = "MSTest.Analyzers")
    {
        // Fixtures run in the modern generator process, even when the test host targets .NET Framework.
        ImmutableArray<MetadataReference> references = await AnalyzerTestReferenceAssemblies.Net100OrLater.ResolveAsync(LanguageNames.CSharp, CancellationToken.None);
        references = references.Add(MetadataReference.CreateFromFile(
            System.IO.Path.Combine(System.IO.Path.GetDirectoryName(GetToolPath())!, "Microsoft.CodeAnalysis.dll")));
        if (!references.Any(reference => System.IO.Path.GetFileName(reference.Display) == "System.Collections.Immutable.dll"))
        {
            references = references.Add(MetadataReference.CreateFromFile(typeof(ImmutableArray<>).Assembly.Location));
        }

        var compilation = CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        EmitResult emitted = compilation.Emit(System.IO.Path.Combine(directory, assemblyName + ".dll"));
        Assert.IsTrue(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
    }

    private static async Task<ToolResult> RunToolAsync(
        string directory,
        bool provideOutputPath = true,
        IReadOnlyDictionary<string, string>? environmentVariables = null)
    {
        string tool = GetToolPath();
        Assert.IsTrue(File.Exists(tool), $"The unchanged tool output is required; this test must not build production references: {tool}");
#if MUTATION_TESTING
        using var toolDirectory = new OwnedDirectory();
        tool = StageToolForMutationTesting(tool, toolDirectory.Path);
#endif
        string dotnetRoot = GetBazelToolPath() is null
            ? System.IO.Path.Combine(RootFinder.Find(), ".dotnet")
            : Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? throw new InvalidOperationException($"DOTNET_ROOT must accompany {BazelToolPathVariable}.");
        string host = System.IO.Path.Combine(dotnetRoot, Environment.OSVersion.Platform == PlatformID.Win32NT ? "dotnet.exe" : "dotnet");
        var startInfo = new ProcessStartInfo(host, $"\"{tool}\"")
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (environmentVariables is not null)
        {
            foreach (KeyValuePair<string, string> variable in environmentVariables)
            {
                startInfo.EnvironmentVariables[variable.Key] = variable.Value;
            }
        }

        // Expected tool failures must not inherit the test host's full crash-dump settings.
        startInfo.EnvironmentVariables["DOTNET_DbgEnableMiniDump"] = "0";
        startInfo.EnvironmentVariables["COMPlus_DbgEnableMiniDump"] = "0";

        if (provideOutputPath)
        {
            startInfo.EnvironmentVariables["OUTPUT_PATH"] = directory;
        }
        else
        {
            startInfo.EnvironmentVariables.Remove("OUTPUT_PATH");
        }

        using var process = new Process { StartInfo = startInfo };
        Assert.IsTrue(process.Start());
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        try
        {
            await Task.Run(process.WaitForExit);
            return new ToolResult(process.ExitCode, await output, await error);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                process.WaitForExit();
            }
        }
    }

#if MUTATION_TESTING
    private static string StageToolForMutationTesting(string tool, string destination)
    {
        string source = System.IO.Path.GetDirectoryName(tool)!;
        string toolName = System.IO.Path.GetFileName(tool);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string stagedFile = System.IO.Path.Combine(destination, System.IO.Path.GetRelativePath(source, file));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(stagedFile)!);
            File.Copy(file == tool ? System.IO.Path.Combine(AppContext.BaseDirectory, toolName) : file, stagedFile);
        }

        return System.IO.Path.Combine(destination, toolName);
    }
#endif

    private sealed record ToolResult(int ExitCode, string StandardOutput, string StandardError);

    private static string? GetBazelToolPath()
        => Environment.GetEnvironmentVariable(BazelToolPathVariable) is { Length: > 0 } path ? path : null;

    private static string GetToolPath()
    {
        if (GetBazelToolPath() is { } bazelTool)
        {
            return bazelTool;
        }

        string configuration = typeof(GlobalConfigGeneratorContinuationTests).Assembly
            .GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        return System.IO.Path.Combine(RootFinder.Find(), "artifacts", "bin", "MSTest.GlobalConfigsGenerator", configuration, "net12.0", "MSTest.GlobalConfigsGenerator.dll");
    }

    private sealed class OwnedDirectory : IDisposable
    {
        internal OwnedDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gcc" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        internal string Path { get; }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
