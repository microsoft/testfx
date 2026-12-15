// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

config({
    disableDefaultSourceResolver: true,
    disableInBoxSdkSourceResolver: true,
    mounts: [
        {
            name: a`TestFx`,
            path: Environment.getPathValue("TESTFX_BUILDXL_ROOT"),
            isReadable: true,
            // The native resolver declares the checkout as a catch-all shared output.
            isWritable: true,
            isScrubbable: false,
            trackSourceFileChanges: true
        },
        {
            name: a`DotNet`,
            path: Environment.getPathValue("DOTNET_ROOT"),
            isReadable: true,
            isWritable: false,
            isScrubbable: false,
            trackSourceFileChanges: true
        },
        {
            name: a`NuGetPackages`,
            path: Environment.getPathValue("NUGET_PACKAGES"),
            isReadable: true,
            isWritable: false,
            isScrubbable: false,
            trackSourceFileChanges: true
        }
    ],
    resolvers: [{
        kind: "MsBuild",
        moduleName: "TestFx",
        root: Environment.getDirectoryValue("TESTFX_BUILDXL_ROOT"),
        fileNameEntryPoints: [
            RelativePath.create(Environment.getStringValue("TESTFX_BUILDXL_PROJECT"))
        ],
        msBuildRuntime: Environment.getStringValue("TESTFX_BUILDXL_RUNTIME") === "FullFramework" ? "FullFramework" : "DotNetCore",
        msBuildSearchLocations: [Environment.getDirectoryValue("TESTFX_BUILDXL_MSBUILD")],
        dotNetSearchLocations: [Environment.getDirectoryValue("DOTNET_ROOT")],
        // Pack mode enters through the generated TestFx.BuildXL.Pack.proj, whose Build target packs after the graph.
        initialTargets: ["Build"],
        // The pack entry rebuilds the per-RID packaged-app controller and its references inline; those rewrite
        // graph outputs with identical bytes. Different content still fails the build.
        doubleWritePolicy: "allowSameContentDoubleWrites",
        environment: Map.empty<string, string>().addRange(
            ["PATH", Environment.getStringValue("PATH")],
            ["SystemRoot", Environment.getStringValue("SystemRoot")],
            ["SystemDrive", Environment.getStringValue("SystemDrive")],
            ["ComSpec", Environment.getStringValue("ComSpec")],
            ...addIf<[string, string]>(Environment.getStringValue("TESTFX_BUILDXL_OS") === "Windows",
                ["OS", "Windows_NT"]),
            ["TEMP", Environment.getStringValue("TEMP")],
            ["TMP", Environment.getStringValue("TMP")],
            // NuGet writes lock and scratch files under HOME on Linux. eng\buildxl.ps1 points it at a per-run directory
            // outside the checkout (untracked below); inside the shared-opaque checkout pips race on those files.
            ...addIf<[string, string]>(Environment.getStringValue("TESTFX_BUILDXL_OS") === "Linux",
                ["HOME", Environment.getStringValue("TESTFX_BUILDXL_HOME")]),
            ["USERPROFILE", Environment.getStringValue("USERPROFILE")],
            ["APPDATA", Environment.getStringValue("APPDATA")],
            ["LOCALAPPDATA", Environment.getStringValue("LOCALAPPDATA")],
            ["ProgramFiles", Environment.getStringValue("ProgramFiles")],
            ["ProgramFiles(x86)", Environment.getStringValue("ProgramFiles(x86)")],
            ["DOTNET_ROOT", Environment.getStringValue("DOTNET_ROOT")],
            ["DOTNET_HOST_PATH", Environment.getStringValue("DOTNET_ROOT") + (Environment.getStringValue("TESTFX_BUILDXL_OS") === "Windows" ? "/dotnet.exe" : "/dotnet")],
            ["DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR", Environment.getStringValue("DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR")],
            ["DOTNET_MULTILEVEL_LOOKUP", "0"],
            ["DOTNET_NOLOGO", "1"],
            ["DOTNET_CLI_TELEMETRY_OPTOUT", "1"],
            ["TESTFX_BUILDXL_BUILD", "1"],
            ["NUGET_PACKAGES", Environment.getStringValue("NUGET_PACKAGES")],
            // Roslyn's .NET Framework Csc task disables tiered JIT for the compiler server unless this is set. That
            // favors Visual Studio startup but roughly doubles analyzer-heavy compiles on 4-core CI agents.
            ...addIf<[string, string]>(Environment.getStringValue("TESTFX_BUILDXL_RUNTIME") === "FullFramework",
                ["DOTNET_TieredCompilation", "1"])
        ),
        globalProperties: Map.empty<string, string>().addRange(
            ["Configuration", Environment.getStringValue("TESTFX_BUILDXL_CONFIGURATION")],
            ["ArtifactsBinDir", Environment.getStringValue("TESTFX_BUILDXL_BIN")],
            ["ArtifactsObjDir", Environment.getStringValue("TESTFX_BUILDXL_OBJ")],
            ["CustomBeforeDirectoryBuildTargets", Environment.getStringValue("TESTFX_BUILDXL_ROOT") + "/eng/buildxl/msbuild.targets"],
            ["SkipUapTargetFramework", Environment.getStringValue("TESTFX_BUILDXL_SKIP_UAP")],
            // BuildXL omits CurrentSolutionConfigurationContents from project command lines.
            ["ShouldUnsetParentConfigurationAndPlatform", "false"],
            ["EnableProjectDataOnBuild", "false"],
            // The Linux compiler server outlives the pip that started it, which BuildXL reports as DX0041.
            ["UseSharedCompilation", Environment.getStringValue("TESTFX_BUILDXL_OS") === "Windows" ? "true" : "false"],
            // Bazel reads the checked-in XLF files; do not rewrite them from the resx files during the build.
            ["UpdateXlfOnBuild", "false"],
            ...addIf<[string, string]>(Environment.getStringValue("TESTFX_BUILDXL_PACK") === "true",
                ["TestFxBuildXLPack", "true"],
                ["ArtifactsPackagesDir", Environment.getStringValue("TESTFX_BUILDXL_PACKAGES")],
                // Outer builds of multi-targeting projects do not import CustomBeforeDirectoryBuildTargets.
                ["CustomAfterMicrosoftCommonCrossTargetingTargets", Environment.getStringValue("TESTFX_BUILDXL_ROOT") + "/eng/buildxl/msbuild.targets"]),
            ...addIf<[string, string]>(Environment.getStringValue("TESTFX_BUILDXL_FAST_ACCEPTANCE") === "true",
                ["FastAcceptanceTest", "true"]),
            ...addIf<[string, string]>(Environment.getStringValue("TESTFX_BUILDXL_CI") === "true",
                ["ContinuousIntegrationBuild", "true"]),
            ...addIf<[string, string]>(Environment.getStringValue("TESTFX_BUILDXL_ADDITIONAL_TARGETS") !== "*",
                ["CustomAfterMicrosoftCommonTargets", Environment.getStringValue("TESTFX_BUILDXL_ADDITIONAL_TARGETS")]),
            ...addIf<[string, string]>(Environment.getStringValue("TESTFX_BUILDXL_TFM") !== "*",
                ["TargetFrameworks", Environment.getStringValue("TESTFX_BUILDXL_TFM")])
        ),
        logVerbosity: "minimal",
        enableBinLogTracing: true,
        keepProjectGraphFile: true,
        useManagedSharedCompilation: Environment.getStringValue("TESTFX_BUILDXL_OS") === "Windows",
        untrackedDirectoryScopes: Environment.getStringValue("TESTFX_BUILDXL_OS") === "Linux"
            ? [Environment.getDirectoryValue("TESTFX_BUILDXL_HOME")]
            : []
    }]
});
