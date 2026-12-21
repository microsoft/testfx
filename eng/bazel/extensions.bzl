"""The remaining portable MTP extensions, using their existing source and assets."""

load(":defs.bzl", "DESKTOP_FRAMEWORKS", "PORTABLE_FRAMEWORKS", "STANDARD_FRAMEWORKS", "testfx_compatibility_select", "testfx_library", "testfx_nuget")
load(":platform.bzl", "ipc_sources", "runtime_helpers")

_PLATFORM = "src/MTP/Microsoft.Testing.Platform"
_SHARED = "src/MTP/SharedExtensionHelpers"

def _extension(name, product, root_namespace = None, build_info = True, target_frameworks = STANDARD_FRAMEWORKS, linked_srcs = [], **kwargs):
    project = "src/MTP/" + product
    resources = {
        path: (root_namespace or product) + ".Resources." + path.rsplit("/", 1)[-1][:-5]
        for path in native.glob([project + "/Resources/*.resx"], allow_empty = True)
    }
    testfx_library(
        name = name,
        project = project,
        target_frameworks = target_frameworks,
        linked_srcs = linked_srcs + testfx_compatibility_select(["//eng/bazel:CompatibilityFrameworkMetadata.cs"]),
        resources = resources,
        build_info = _SHARED + "/BuildInfo.cs.template" if build_info else None,
        **kwargs
    )

def _report_sources():
    return [
        _PLATFORM + "/Helpers/RoslynString.cs",
        _PLATFORM + "/Helpers/ApplicationStateGuard.cs",
        _PLATFORM + "/Helpers/ExitCodes.cs",
        _PLATFORM + "/Services/ArtifactNamingHelper.cs",
        _PLATFORM + "/OutputDevice/TargetFrameworkParser.cs",
        _PLATFORM + "/Resources/PlatformResources.cs",
    ] + [
        _SHARED + "/" + name + ".cs"
        for name in [
            "ReportFileNameHelper",
            "ReportFileNameSanitizer",
            "CapturedTestResultBase",
            "TestResultCaptureHelper",
            "TargetFrameworkMonikerHelper",
            "ReportFileNameValidator",
            "MergeOutputFileHelper",
            "ArtifactPostProcessingHelper",
            "ReportEngineBase",
            "ReportGeneratorBase",
            "ReportGeneratorBase.Journal",
            "ReportProviderRegistration",
            "BoundedUtf8LineReader",
            "ReportJournalConfiguration",
            "ReportJournalRecord",
            "ReportProcessLifetimeHandler",
            "RetryArtifactManifest",
            "ReportProcessLifetimeHandler.Journal",
            "ReportGeneratorCommandLineBase",
        ]
    ]

def _ci_report_sources():
    return [
        _PLATFORM + "/Helpers/ExitCodes.cs",
        _PLATFORM + "/Helpers/EnvironmentVariableConstants.cs",
        _PLATFORM + "/Helpers/RoslynString.cs",
        _PLATFORM + "/Helpers/RuntimeFeatureHelper.cs",
        _PLATFORM + "/OutputDevice/TargetFrameworkParser.cs",
        "test/Utilities/Microsoft.Testing.TestInfrastructure/RootFinder.cs",
    ] + [
        _SHARED + "/" + name + ".cs"
        for name in [
            "TargetFrameworkMonikerHelper",
            "SlowTestReporterBase",
            "ReporterLoggingExtensions",
            "TestNodeIdentity",
            "SummaryReporterHelpers",
            "CiRunSummaryExitCode",
            "CiCoverageSummary",
            "CiCoverageSummaryControllerHandler",
            "CiCoverageSummaryControllerHandlerRegistration",
            "CiRunSummaryAggregateReader",
            "CiRunSummaryAggregation",
            "CiRunSummaryFragmentIo",
            "CiRunSummaryModels",
            "StackTraceSourceLocationResolver",
        ]
    ]

def extension_libraries():
    for name, product, dependencies in [
        ("configuration", "Configuration", testfx_nuget(["microsoft.extensions.configuration.abstractions"], compatibility_group = "compatibility_hosting")),
        ("logging", "Logging", testfx_nuget(["microsoft.extensions.logging"], compatibility_group = "compatibility_hosting")),
        ("hosting", "Hosting", [":configuration", ":logging"] + testfx_nuget(["microsoft.extensions.hosting.abstractions"], compatibility_group = "compatibility_hosting")),
        ("opentelemetry", "OpenTelemetry", testfx_nuget(["opentelemetry", "opentelemetry.exporter.opentelemetryprotocol"], compatibility_group = "compatibility_extensions")),
    ]:
        _extension(
            name = name,
            product = "Microsoft.Testing.Extensions." + product,
            deps = [":platform"] + dependencies,
            internals_visible_to = ["Microsoft.Testing.Extensions.UnitTests"] + (["DynamicProxyGenAssembly2"] if name in ["logging", "opentelemetry"] else []),
        )

    _extension(
        name = "crashdump",
        product = "Microsoft.Testing.Extensions.CrashDump",
        root_namespace = "Microsoft.Testing.Extensions.Diagnostics",
        linked_srcs = [
            _PLATFORM + "/Helpers/ApplicationStateGuard.cs",
            _PLATFORM + "/Helpers/RoslynString.cs",
            _PLATFORM + "/Resources/PlatformResources.cs",
            _PLATFORM + "/Services/ArtifactNamingHelper.cs",
            _PLATFORM + "/OutputDevice/TargetFrameworkParser.cs",
        ],
        internals_visible_to = ["Microsoft.Testing.Extensions.VSTestBridge", "Microsoft.Testing.Extensions.UnitTests"],
        deps = [":platform", ":trx_abstractions"],
    )
    _extension(
        name = "hangdump",
        product = "Microsoft.Testing.Extensions.HangDump",
        root_namespace = "Microsoft.Testing.Extensions.Diagnostics",
        linked_srcs = ipc_sources() + runtime_helpers() + [
            _SHARED + "/NamedPipeServerFactory.cs",
            _SHARED + "/PipeNameEnvironmentVariableProviderBase.cs",
            _PLATFORM + "/Helpers/DeadlineHelper.cs",
            _PLATFORM + "/Services/ArtifactNamingHelper.cs",
            _PLATFORM + "/OutputDevice/TargetFrameworkParser.cs",
        ],
        internals_visible_to = ["Microsoft.Testing.Extensions.UnitTests"],
        deps = [":platform"] + testfx_nuget(["microsoft.diagnostics.netcore.client"], compatibility_group = "compatibility_extensions"),
    )
    _extension(
        name = "hotreload",
        product = "Microsoft.Testing.Extensions.HotReload",
        root_namespace = "Microsoft.Testing.Extensions.Hosting",
        build_info = False,
        linked_srcs = [_PLATFORM + "/Helpers/EnvironmentVariableConstants.cs"],
        internals_visible_to = ["Microsoft.Testing.Extensions.UnitTests"],
        deps = [":platform"],
    )
    _extension(
        name = "video",
        product = "Microsoft.Testing.Extensions.VideoRecorder",
        version_override = "1.0.0",
        linked_srcs = [
            _PLATFORM + "/Helpers/ApplicationStateGuard.cs",
            _PLATFORM + "/Helpers/RoslynString.cs",
            _PLATFORM + "/Resources/PlatformResources.cs",
            _PLATFORM + "/Services/ArtifactNamingHelper.cs",
            _PLATFORM + "/OutputDevice/TargetFrameworkParser.cs",
        ],
        internals_visible_to = ["Microsoft.Testing.Extensions.UnitTests", "DynamicProxyGenAssembly2"],
        deps = [":platform"],
    )
    _extension(
        name = "vstest_bridge",
        product = "Microsoft.Testing.Extensions.VSTestBridge",
        linked_srcs = [
            _PLATFORM + "/Helpers/RoslynString.cs",
            _PLATFORM + "/Helpers/RoslynDebug.cs",
            "@paket.source//microsoft.testplatform.filter.source:content_files",
        ] + [
            _SHARED + "/" + name + ".cs"
            for name in [
                "RunSettingsProviderHelper",
                "RunSettingsCommandLineOptionsProviderBase",
                "RunSettingsConfigurationProviderBase",
                "RunSettingsEnvironmentVariableProviderBase",
                "TestRunParametersCommandLineOptionsProviderBase",
                "TestCaseFilterCommandLineOptionsProviderBase",
            ]
        ],
        internals_visible_to = [
            "MSTest.TestAdapter",
            "Microsoft.Testing.Extensions.VSTestBridge.UnitTests",
            "MSTest.Performance.Benchmarks",
        ],
        deps = [":platform", ":trx_abstractions", ":telemetry"] + testfx_nuget(["microsoft.testplatform.objectmodel"], compatibility_group = "compatibility_mstest"),
    )
    for name, product in [("html", "HtmlReport"), ("junit", "JUnitReport"), ("ctrf", "CtrfReport")]:
        _extension(
            name = name,
            product = "Microsoft.Testing.Extensions." + product,
            version_override = "1.0.0" if name == "junit" else "",
            linked_srcs = _report_sources() + ([_PLATFORM + "/Helpers/EnvironmentVariableConstants.cs"] if name == "ctrf" else []),
            embedded_resources = {
                "src/MTP/Microsoft.Testing.Extensions.HtmlReport/Templates/report-template.html": "Microsoft.Testing.Extensions.HtmlReport.Templates.report-template.html",
            } if name == "html" else {},
            internals_visible_to = ["Microsoft.Testing.Extensions.UnitTests", "DynamicProxyGenAssembly2"],
            deps = [":platform"] + testfx_nuget(["system.text.json"], compatibility_group = "compatibility_extensions"),
        )
    _extension(
        name = "azdo_report",
        product = "Microsoft.Testing.Extensions.AzureDevOpsReport",
        linked_srcs = _ci_report_sources() + [_SHARED + "/ReportFileNameSanitizer.cs"],
        internals_visible_to = ["Microsoft.Testing.Extensions.UnitTests", "DynamicProxyGenAssembly2"],
        deps = [":platform"] + testfx_nuget(["system.text.json", "microsoft.extensions.filesystemglobbing"], compatibility_group = "compatibility_extensions"),
    )
    _extension(
        name = "github_report",
        product = "Microsoft.Testing.Extensions.GitHubActionsReport",
        linked_srcs = _ci_report_sources() + [_PLATFORM + "/Helpers/TimeSpanParser.cs"],
        internals_visible_to = ["Microsoft.Testing.Extensions.UnitTests", "DynamicProxyGenAssembly2"],
        deps = [":platform"] + testfx_nuget(["system.text.json"], compatibility_group = "compatibility_extensions"),
    )
    _extension(
        name = "reproduction",
        product = "Microsoft.Testing.Extensions.Reproduction",
        linked_srcs = [
            _PLATFORM + "/Helpers/RoslynString.cs",
            _PLATFORM + "/Helpers/ApplicationStateGuard.cs",
            _PLATFORM + "/Helpers/ExitCodes.cs",
            _PLATFORM + "/Helpers/PasteArguments.cs",
            _PLATFORM + "/Helpers/TimeSpanParser.cs",
        ],
        internals_visible_to = ["Microsoft.Testing.Extensions.UnitTests", "DynamicProxyGenAssembly2"],
        deps = [":platform"] + testfx_nuget(["system.text.json"], compatibility_group = "compatibility_extensions"),
    )
    _extension(
        name = "packaged_app",
        product = "Microsoft.Testing.Extensions.PackagedApp",
        target_frameworks = PORTABLE_FRAMEWORKS,
        linked_srcs = [
            _PLATFORM + "/Helpers/PasteArguments.cs",
            _SHARED + "/RetryArtifactManifest.cs",
            _SHARED + "/TestCaseFilterCommandLineOptionsProviderBase.cs",
        ],
        internals_visible_to = ["Microsoft.Testing.Extensions.UnitTests", "mstest-appmodel-controller"],
        deps = [":platform"],
    )
    # The MSBuild integration assembly has no compiled sources of its own; its bootstrap source is a
    # consumer-side buildTransitive asset. Its pack-only controller layout is not modeled here.
    _extension(
        name = "packaged_app_msbuild",
        product = "Microsoft.Testing.Extensions.PackagedApp.MSBuild",
        build_info = False,
        target_frameworks = ["netstandard2.0", "net10.0"],
        exclude = ["src/MTP/Microsoft.Testing.Extensions.PackagedApp.MSBuild/buildTransitive/**"],
        allow_empty_sources = True,
        deps = [":platform_msbuild"] + testfx_compatibility_select([], [":packaged_app"]),
    )
    _extension(
        name = "ai",
        product = "Microsoft.Testing.Platform.AI",
        build_info = False,
        version_override = "1.0.0",
        deps = [":platform"] + testfx_nuget(["microsoft.extensions.ai"], compatibility_group = "compatibility_extensions"),
    )
    _extension(
        name = "azure_foundry",
        product = "Microsoft.Testing.Extensions.AzureFoundry",
        build_info = False,
        version_override = "1.0.0",
        linked_srcs = [_PLATFORM + "/Helpers/RoslynString.cs"],
        internals_visible_to = ["Microsoft.Testing.Extensions.UnitTests"],
        deps = [":ai"] + testfx_nuget([
            "azure.ai.openai",
            "azure.core",
            "microsoft.extensions.ai.openai",
        ], compatibility_group = "compatibility_extensions"),
    )
    testfx_library(
        name = "mstest_hosting",
        project = "src/MSTest/MSTest.Extensions.Hosting",
        target_frameworks = DESKTOP_FRAMEWORKS,
        linked_srcs = testfx_compatibility_select(["//eng/bazel:CompatibilityFrameworkMetadata.cs"]),
        resources = {
            "src/MSTest/MSTest.Extensions.Hosting/Resources/HostingResources.resx": "Microsoft.VisualStudio.TestTools.UnitTesting.Hosting.Resources.HostingResources",
        },
        internals_visible_to = ["Microsoft.Testing.Extensions.UnitTests", "Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests"],
        deps = [":adapter", ":hosting", ":framework"] + testfx_nuget(["microsoft.extensions.dependencyinjection.abstractions"], compatibility_group = "compatibility_hosting") + select({
            "//eng/bazel/compatibility:net462": [":netframework_netstandard_facade", ":netframework_runtime_information"],
            "//conditions:default": [],
        }),
    )
