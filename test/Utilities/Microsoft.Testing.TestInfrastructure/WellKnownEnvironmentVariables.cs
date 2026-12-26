// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.TestInfrastructure;

public static class WellKnownEnvironmentVariables
{
    /// <summary>
    /// Environment variables that the Microsoft.Testing.Platform LLM detector inspects.
    /// Keep in sync with <c>LLMEnvironmentDetector</c>.
    /// </summary>
    public static readonly IReadOnlyList<string> LLMEnvironmentVariables =
    [
        "CLAUDE_CODE_IS_COWORK",
        "CLAUDECODE",
        "CLAUDE_CODE",
        "CLAUDE_CODE_ENTRYPOINT",
        "CURSOR_EDITOR",
        "CURSOR_AI",
        "CURSOR_TRACE_ID",
        "CURSOR_AGENT",
        "GEMINI_CLI",
        "GITHUB_COPILOT_CLI_MODE",
        "GH_COPILOT_WORKING_DIRECTORY",
        "COPILOT_CLI",
        "COPILOT_MODEL",
        "COPILOT_ALLOW_ALL",
        "COPILOT_GITHUB_TOKEN",
        "AI_AGENT",
        "COPILOT_AGENT",
        "CODEX_CLI",
        "CODEX_SANDBOX",
        "CODEX_CI",
        "CODEX_THREAD_ID",
        "OR_APP_NAME",
        "AMP_HOME",
        "QWEN_CODE",
        "DROID_CLI",
        "OPENCODE",
        "ZED_ENVIRONMENT",
        "ZED_TERM",
        "KIMI_CLI",
        "GOOSE_TERMINAL",
        "GOOSE_PROVIDER",
        "CLINE_TASK_ID",
        "ROO_CODE_TASK_ID",
        "WINDSURF_SESSION",
        "REPL_ID",
        "AUGMENT_AGENT",
        "ANTIGRAVITY_AGENT",
        "AGENT_CLI",
    ];

    public static readonly string[] ToSkipEnvironmentVariables =
    [
        // Skip dotnet root, we redefine it below.
        "DOTNET_ROOT",

        // Skip all environment variables related to minidump functionality.
        // https://github.com/dotnet/runtime/blob/main/docs/design/coreclr/botr/xplat-minidump-generation.md
        "DOTNET_DbgEnableMiniDump",
        "DOTNET_DbgMiniDumpName",
        "DOTNET_CreateDumpDiagnostics",
        "DOTNET_CreateDumpVerboseDiagnostics",
        "DOTNET_CreateDumpLogToFile",
        "DOTNET_EnableCrashReport",
        "DOTNET_EnableCrashReportOnly",

        // Old syntax for the minidump functionality.
        "COMPlus_DbgEnableMiniDump",
        "COMPlus_DbgEnableElfDumpOnMacOS",
        "COMPlus_DbgMiniDumpName",
        "COMPlus_DbgMiniDumpType",
        "COMPlus_CreateDumpDiagnostics",
        "COMPlus_CreateDumpVerboseDiagnostics",
        "COMPlus_CreateDumpLogToFile",
        "COMPlus_EnableCrashReport",
        "COMPlus_EnableCrashReportOnly",

        // Hot reload mode
        "TESTINGPLATFORM_HOTRELOAD_ENABLED",

        // Telemetry
        // By default arcade set this environment variable
        "DOTNET_CLI_TELEMETRY_OPTOUT",
        "TESTINGPLATFORM_TELEMETRY_OPTOUT",
        "DOTNET_NOLOGO",
        "TESTINGPLATFORM_NOBANNER",
        "COPILOT_AGENT_SESSION_ID",

        // Azure DevOps output device opt-out. Tests inject this explicitly when needed, so we
        // keep the parent process value from bleeding into child test hosts.
        "TESTINGPLATFORM_AZDO_OUTPUT",
        "TESTINGPLATFORM_AZDO_HISTORY_SOURCE",

        // Diagnostics
        "TESTINGPLATFORM_DIAGNOSTIC",

        // dotnet test
        "TESTINGPLATFORM_DOTNETTEST_EXECUTIONID",
        // The retry attempt belongs to the outer test host, not independently launched test applications.
        "TESTINGPLATFORM_DOTNETTEST_ATTEMPTNUMBER",
        "DOTNET_CLI_TEST_COMMAND_WORKING_DIRECTORY",

        // dotnet test renders its own Azure DevOps groups and sets this for the outer test host; nested test
        // applications must keep their own grouping behavior. Tests that exercise the opt-out inject it explicitly.
        "TESTINGPLATFORM_DOTNETTEST_DISABLE_AZDO_HOST_GROUPS",

        // Per-attempt state injected by the retry orchestrator of the outer repository test run
        // (--retry-failed-tests). Nested test applications must not observe the outer attempt.
        "TESTINGPLATFORM_DOTNETTEST_ATTEMPTNUMBER",
        "TESTINGPLATFORM_RETRY_RECOVERED_ARTIFACT_MANIFEST",

        // Affected-test selection and its per-module exit-code normalization are scoped to the outer repository
        // test invocation. Acceptance tests launch nested test applications that must run the selected scenarios
        // with their own filtering and exit-code policies.
        "DOTNET_CLI_ENABLE_AFFECTED_TESTS",
        "DOTNET_CLI_TEST_AFFECTED_TESTS_MODE",
        "TESTINGPLATFORM_EXITCODE_IGNORE",
        "TESTFX_COLLECTION_NUGET_CACHE",

        // Logical run correlation. A CI job may set this to tie several modules or machines into one
        // logical run, so it must not bleed into child test hosts and make a test observe an id it did
        // not choose. Tests that exercise run correlation inject it explicitly.
        "TESTINGPLATFORM_LOGICAL_RUN_ID",

        // Isolate from the skip banner in case of parent, children tests
        "TESTINGPLATFORM_CONSOLEOUTPUTDEVICE_SKIP_BANNER",

        // The de-facto cross-tool NO_COLOR convention (https://no-color.org). MTP honors any non-empty
        // value as "disable ANSI". We filter it out so acceptance tests that rely on ANSI output are not
        // affected when contributors / CI happen to have NO_COLOR set in their shell. Tests that need
        // to exercise NO_COLOR behavior must set the variable explicitly.
        "NO_COLOR",

        // LLM / AI agent CLI environment variables - keep in sync with
        // src/MTP/Microsoft.Testing.Platform/Helpers/LLMEnvironmentDetector.cs.
        // We filter these out so acceptance tests are not affected by the ambient
        // shell the developer (or CI) happens to be running them from. Tests that
        // need to exercise LLM-aware behavior must set the relevant variable explicitly.
        .. LLMEnvironmentVariables,
    ];
}
