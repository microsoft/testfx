// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

[TestClass]
public sealed class AnsiOptionTests : AcceptanceTestBase<AnsiOptionTests.TestAssetFixture>
{
    private const string AssetName = "AnsiOptionTest";

    // ANSI escape character (ESC, 0x1b). Its presence in captured stdout proves the test host emitted
    // raw ANSI escape sequences even though stdout was redirected by the test runner.
    private const string EscapeCharacter = "\u001b";

    [TestMethod]
    [DataRow("", 0, "done")]
    [DataRow("--minimum-expected-tests 2", 9, "error")]
    [DataRow("--minimum-expected-tests 2 --ignore-exit-code 9", 0, "done")]
    public async Task ProgramStatus_ReportsTheEffectiveExitAfterTheTestRun(string arguments, int exitCode, string finalState)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            $"--ansi on --show-test-results all {arguments}",
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false,
            useDefaultProgressOption: false);

        result.AssertExitCodeIs((ExitCode)exitCode);
        result.AssertOutputContains("Test1");
        string[] records = GetProgramStatusRecords(result.StandardOutput);
        Assert.AreEqual(
            $"\u001b]7501;state=working:app=mtp\u001b\\\u001b]7501;state={finalState}:app=mtp\u001b\\",
            string.Concat(records));
        int testIndex = result.StandardOutput.IndexOf("Test1", StringComparison.Ordinal);
        Assert.IsLessThan(testIndex, result.StandardOutput.IndexOf(records[0], StringComparison.Ordinal));
        Assert.IsLessThan(result.StandardOutput.IndexOf(records[1], StringComparison.Ordinal), testIndex);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("--ansi off")]
    [DataRow("--ansi on --progress off")]
    public async Task ProgramStatus_RedirectionAndExplicitDisablementSuppressTheRecord(string arguments)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            $"{arguments} --show-test-results all",
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false,
            useDefaultProgressOption: false);

        result.AssertExitCodeIs(ExitCode.Success);
        result.AssertOutputContains("Test1");
        Assert.DoesNotContain("\u001b]7501;", result.StandardOutput);
    }

    [TestMethod]
    public async Task ProgramStatus_JsonDiscoveryRemainsAStandaloneJsonDocument()
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            "--ansi on --list-tests json",
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false,
            useDefaultProgressOption: false);

        result.AssertExitCodeIs(ExitCode.Success);
        using var document = System.Text.Json.JsonDocument.Parse(result.StandardOutput);
        Assert.AreEqual(System.Text.Json.JsonValueKind.Object, document.RootElement.ValueKind);
        Assert.DoesNotContain("\u001b]7501;", result.StandardOutput);
    }

    [TestMethod]
    public async Task ProgramStatus_NestedOrchestratorDoesNotReplaceItsOwnersRecord()
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            "--ansi on --show-test-results all",
            environmentVariables: new Dictionary<string, string?>
            {
                ["TESTINGPLATFORM_TESTHOSTORCHESTRATORCHAIN"] = "b3V0ZXI=",
            },
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false,
            useDefaultProgressOption: false);

        result.AssertExitCodeIs(ExitCode.Success);
        result.AssertOutputContains("Test1");
        Assert.DoesNotContain("\u001b]7501;", result.StandardOutput);
    }

    [TestMethod]
    public async Task ProgramStatus_HelpDoesNotStartATestRunRecord()
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            "--ansi on --help",
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false,
            useDefaultProgressOption: false);

        result.AssertExitCodeIs(ExitCode.Success);
        result.AssertOutputContains("--ansi");
        Assert.DoesNotContain("\u001b]7501;", result.StandardOutput);
    }

    private static string[] GetProgramStatusRecords(string output)
    {
        string[] records = System.Text.RegularExpressions.Regex.Matches(output, """\x1b\]7501;[^\x1b]*\x1b\\""")
            .Cast<System.Text.RegularExpressions.Match>()
            .Select(match => match.Value)
            .ToArray();
        Assert.AreEqual(records.Length, (output.Length - output.Replace("\u001b]7501;", string.Empty).Length) / "\u001b]7501;".Length);
        return records;
    }

    [TestMethod]
    [DataRow("on")]
    [DataRow("true")]
    [DataRow("enable")]
    [DataRow("1")]
    public async Task AnsiOption_OnAliases_ForceAnsiOutputEvenWhenRedirected(string value)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            $"--ansi {value}",
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false);

        result.AssertExitCodeIs(ExitCode.Success);

        // Explicit on-aliases must emit ANSI escape codes even though stdout is redirected to a pipe.
        Assert.IsTrue(
            result.StandardOutput.Contains(EscapeCharacter, StringComparison.Ordinal),
            $"Expected output to contain ANSI escape characters when '--ansi {value}' is specified, but got:\n{result.StandardOutput}");
    }

    [TestMethod]
    [DataRow("off")]
    [DataRow("false")]
    [DataRow("disable")]
    [DataRow("0")]
    public async Task AnsiOption_OffAliases_DisableAnsiOutput(string value)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            $"--ansi {value}",
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false);

        result.AssertExitCodeIs(ExitCode.Success);
        Assert.IsFalse(
            result.StandardOutput.Contains(EscapeCharacter, StringComparison.Ordinal),
            $"Expected output to NOT contain ANSI escape characters when '--ansi {value}' is specified, but got:\n{result.StandardOutput}");
    }

    [TestMethod]
    public async Task AnsiOption_Auto_FollowsEnvironmentDetectionInCI()
    {
        // A CI environment makes auto select SimpleAnsi even with redirected stdout.
        // Clear known LLM variables so inherited agent detection cannot suppress ANSI.
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            "--ansi auto",
            environmentVariables: InCIEnvironmentVariablesWithLLMCleared,
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false);

        result.AssertExitCodeIs(ExitCode.Success);
        Assert.IsTrue(
            result.StandardOutput.Contains(EscapeCharacter, StringComparison.Ordinal),
            $"Expected output to contain ANSI escape characters for '--ansi auto' in CI (SimpleAnsi mode), but got:\n{result.StandardOutput}");
    }

    [TestMethod]
    public async Task NoAnsiOption_IsRejectedAsUnknownOption()
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            "--no-ansi",
            cancellationToken: TestContext.CancellationToken);

        result.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        result.AssertOutputContains("Unknown option '--no-ansi'");
    }

    [TestMethod]
    public async Task NoProgressOption_IsRejectedAsUnknownOption()
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            "--no-progress",
            cancellationToken: TestContext.CancellationToken);

        result.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        result.AssertOutputContains("Unknown option '--no-progress'");
    }

    [TestMethod]
    public async Task AnsiOption_InvalidArgument_FailsCommandLineValidation()
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            "--ansi invalid",
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false);

        result.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        result.AssertOutputContains("--ansi expects a single parameter");
    }

    [TestMethod]
    public async Task AnsiOption_MissingArgument_FailsCommandLineValidation()
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            "--ansi",
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false);

        result.AssertExitCodeIs(ExitCode.InvalidCommandLine);

        // When `--ansi` is supplied without a value, the platform's arity check
        // (ArgumentArity.ExactlyOne) rejects it before the per-occurrence validator runs, so the
        // user sees the generic "expects at least N arguments" message rather than the custom
        // TerminalAnsiOptionInvalidArgument text used for invalid values.
        result.AssertOutputContains("Option '--ansi' from provider 'Terminal test reporter' (UID: TerminalTestReporterCommandLineOptionsProvider) expects at least 1 arguments");
    }

    [TestMethod]
    public async Task NoColorEnvVar_NonEmpty_DisablesAnsiOutput()
    {
        // The de-facto NO_COLOR convention (https://no-color.org): when present with any non-empty
        // value, color (and in our implementation, all ANSI escape codes) must be suppressed.
        // Use `--ansi auto` without the helper's default `--ansi off`, together with the CI env
        // (which would otherwise produce SimpleAnsi ESC) to prove NO_COLOR alone forces NoAnsi.
        // With NO_COLOR set the output must contain no ESC even though `--ansi auto` is opted in.
        Dictionary<string, string?> environmentVariables = new(InCIEnvironmentVariablesWithLLMCleared)
        {
            ["NO_COLOR"] = "1",
        };

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            "--ansi auto",
            environmentVariables: environmentVariables,
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false);

        result.AssertExitCodeIs(ExitCode.Success);
        Assert.IsFalse(
            result.StandardOutput.Contains(EscapeCharacter, StringComparison.Ordinal),
            $"Expected output to NOT contain ANSI escape characters when NO_COLOR is set, but got:\n{result.StandardOutput}");
    }

    [TestMethod]
    public async Task NoColorEnvVar_Empty_IsIgnored()
    {
        // Per the NO_COLOR spec, ONLY a non-empty value disables color. An empty NO_COLOR must be a no-op.
        // With `--ansi auto` in a CI environment (and LLM detection cleared), MTP picks SimpleAnsi which
        // does emit color ESC sequences. Asserting ESC presence proves empty NO_COLOR did not force NoAnsi.
        Dictionary<string, string?> environmentVariables = new(InCIEnvironmentVariablesWithLLMCleared)
        {
            ["NO_COLOR"] = string.Empty,
        };

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            "--ansi auto",
            environmentVariables: environmentVariables,
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false);

        result.AssertExitCodeIs(ExitCode.Success);
        Assert.IsTrue(
            result.StandardOutput.Contains(EscapeCharacter, StringComparison.Ordinal),
            $"Expected output to contain ANSI escape characters when NO_COLOR is empty (spec: only non-empty disables color), but got:\n{result.StandardOutput}");
    }

    [TestMethod]
    public async Task NoColorEnvVar_OverriddenByExplicitAnsiOn()
    {
        // Precedence rule documented in TerminalOutputDevice: `--ansi on` short-circuits CI / LLM /
        // NO_COLOR detection. NO_COLOR is honored "unless the user explicitly opted in via --ansi on".
        Dictionary<string, string?> environmentVariables = new(InCIEnvironmentVariablesWithLLMCleared)
        {
            ["NO_COLOR"] = "1",
        };

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, TargetFrameworks.NetCurrent);
        TestHostResult result = await testHost.ExecuteAsync(
            "--ansi on",
            environmentVariables: environmentVariables,
            cancellationToken: TestContext.CancellationToken,
            useDefaultAnsiOption: false);

        result.AssertExitCodeIs(ExitCode.Success);
        Assert.IsTrue(
            result.StandardOutput.Contains(EscapeCharacter, StringComparison.Ordinal),
            $"Expected output to contain ANSI escape characters because `--ansi on` overrides NO_COLOR, but got:\n{result.StandardOutput}");
    }

    public TestContext TestContext { get; set; } = null!;

    // Env vars that force the platform to consider it to be in CI while clearing the known LLM env
    // vars (which would otherwise force NoAnsi mode and break tests relying on SimpleAnsi). Only
    // GITHUB_ACTIONS is set to "true" because that is sufficient for CIEnvironmentDetector.
    private static Dictionary<string, string?> InCIEnvironmentVariablesWithLLMCleared => new()
    {
        ["GITHUB_ACTIONS"] = "true",
        ["NO_COLOR"] = string.Empty,
        ["CLAUDECODE"] = string.Empty,
        ["CLAUDE_CODE_ENTRYPOINT"] = string.Empty,
        ["CURSOR_EDITOR"] = string.Empty,
        ["CURSOR_AI"] = string.Empty,
        ["GEMINI_CLI"] = string.Empty,
        ["GITHUB_COPILOT_CLI_MODE"] = string.Empty,
        ["GH_COPILOT_WORKING_DIRECTORY"] = string.Empty,
        ["COPILOT_CLI"] = string.Empty,
        ["CODEX_CLI"] = string.Empty,
        ["CODEX_SANDBOX"] = string.Empty,
        ["OR_APP_NAME"] = string.Empty,
        ["AMP_HOME"] = string.Empty,
        ["QWEN_CODE"] = string.Empty,
        ["DROID_CLI"] = string.Empty,
        ["OPENCODE"] = string.Empty,
        ["ZED_ENVIRONMENT"] = string.Empty,
        ["ZED_TERM"] = string.Empty,
        ["KIMI_CLI"] = string.Empty,
        ["GOOSE_TERMINAL"] = string.Empty,
        ["CLINE_TASK_ID"] = string.Empty,
        ["ROO_CODE_TASK_ID"] = string.Empty,
        ["WINDSURF_SESSION"] = string.Empty,
        ["AGENT_CLI"] = string.Empty,
    };

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        private const string TestCode = """
#file AnsiOptionTest.csproj
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
        <ImplicitUsings>enable</ImplicitUsings>
        <Nullable>enable</Nullable>
        <OutputType>Exe</OutputType>
        <UseAppHost>true</UseAppHost>
        <LangVersion>preview</LangVersion>
    </PropertyGroup>
    <ItemGroup>
        <PackageReference Include="Microsoft.Testing.Platform" Version="$MicrosoftTestingPlatformVersion$" />
    </ItemGroup>
</Project>

#file Program.cs
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestFramework;

public class Program
{
    public static async Task<int> Main(string[] args)
    {
        ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
        builder.RegisterTestFramework(
            sp => new TestFrameworkCapabilities(),
            (_, __) => new DummyTestFramework());
        using ITestApplication app = await builder.BuildAsync();
        return await app.RunAsync();
    }
}

public class DummyTestFramework : ITestFramework, IDataProducer
{
    public string Uid => nameof(DummyTestFramework);
    public string Version => "1.0.0";
    public string DisplayName => nameof(DummyTestFramework);
    public string Description => nameof(DummyTestFramework);
    public Task<bool> IsEnabledAsync() => Task.FromResult(true);
    public Type[] DataTypesProduced => [typeof(TestNodeUpdateMessage)];

    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context)
        => Task.FromResult(new CreateTestSessionResult() { IsSuccess = true });
    public Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context)
        => Task.FromResult(new CloseTestSessionResult() { IsSuccess = true });

    public async Task ExecuteRequestAsync(ExecuteRequestContext context)
    {
        // Emit one passing test so the summary line is rendered with color (DarkGreen "Passed!").
        // The presence of a color-bearing line is what gives us a reliable signal for ANSI vs non-ANSI output.
        await context.MessageBus.PublishAsync(this, new TestNodeUpdateMessage(context.Request.Session.SessionUid,
            new TestNode() { Uid = "0", DisplayName = "Test1", Properties = new(PassedTestNodeStateProperty.CachedInstance) }));

        context.Complete();
    }
}
""";

        public string TargetAssetPath => GetAssetPath(AssetName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (AssetName, AssetName,
                TestCode
                .PatchTargetFrameworks([TargetFrameworks.NetCurrent])
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion));
    }
}
