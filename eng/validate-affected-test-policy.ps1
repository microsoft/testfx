[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$TestModuleDirectory,
    [string]$Repository = (Split-Path $PSScriptRoot -Parent)
)

$ErrorActionPreference = "Stop"
$flags = [System.Reflection.BindingFlags]"Public,NonPublic,Static,Instance"
[void][System.Reflection.Assembly]::LoadFrom((Join-Path $TestModuleDirectory "Microsoft.Extensions.FileSystemGlobbing.dll"))
$assembly = [System.Reflection.Assembly]::LoadFrom((Join-Path $TestModuleDirectory "Microsoft.Testing.Extensions.AffectedTests.dll"))
$configurationType = $assembly.GetType("Microsoft.Testing.Extensions.AffectedTests.Mapping.AffectedTestsConfiguration", $true)
$configuration = $configurationType.GetMethod("Load", $flags).Invoke($null, @([System.IO.Path]::GetFullPath($Repository)))
$ignoreMethod = $configurationType.GetMethod("TryGetChangesIgnoreRule", $flags)
$forceAllMethod = $configurationType.GetMethod("TryGetChangesForceAllTestsRule", $flags)

# Use the provider's matcher rather than approximating its root/recursive glob semantics in PowerShell.
function Get-ChangePolicy {
    param([string]$Path)

    $arguments = [object[]]@($Path, $null)
    if ($forceAllMethod.Invoke($configuration, $arguments)) {
        return "ForceAll"
    }

    $arguments = [object[]]@($Path, $null)
    if ($ignoreMethod.Invoke($configuration, $arguments)) {
        return "Ignored"
    }

    return "Relevant"
}

$cases = @(
    @{ Name = "ApiBaselineOnly"; Paths = @(
        "src/MSTest/TestFramework/PublicAPI/PublicAPI.Shipped.txt",
        "src/MSTest/TestFramework/PublicAPI/PublicAPI.Unshipped.txt",
        "src/MSTest/TestFramework/PublicAPI/net/PublicAPI.Shipped.txt",
        "src/MSTest/TestFramework/PublicAPI/net/PublicAPI.Unshipped.txt",
        "src/MSTest/TestFramework/PublicAPI/net10.0/PublicAPI.Shipped.txt",
        "src/MSTest/TestFramework/PublicAPI/net10.0/PublicAPI.Unshipped.txt"
    ); Expected = @("Ignored", "Ignored", "Ignored", "Ignored", "Ignored", "Ignored") },
    @{ Name = "ApiBaselineAndProductSource"; Paths = @(
        "src/MSTest/TestFramework/PublicAPI/PublicAPI.Unshipped.txt",
        "src/MSTest/TestFramework/Assertions/Assert.cs"
    ); Expected = @("Ignored", "Relevant") },
    @{ Name = "NestedBuildPolicy"; Paths = @(
        "Directory.Build.props",
        "src/Directory.Build.props",
        "src/MTP/Directory.Build.props",
        "test/Directory.Build.targets",
        "test/UnitTests/Directory.Build.props",
        "samples/public/Directory.Build.props"
    ); Expected = @("ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll") },
    @{ Name = "TranslationsAndPublicSamples"; Paths = @(
        "src/MTP/Microsoft.Testing.Extensions.TrxReport/Resources/xlf/ExtensionResources.zh-Hant.xlf",
        "samples/public/mstest-runner/CustomReportExtension/CustomReportExtension/TestResultConsoleReporter.cs",
        "src/MTP/Microsoft.Testing.Extensions.TrxReport/TrxReportGenerator.cs"
    ); Expected = @("Ignored", "Ignored", "Relevant") },
    @{ Name = "EngineeringMetadata"; Paths = @(
        "eng/Version.Details.xml",
        "eng/cgmanifest.json",
        "eng/Versions.props",
        "eng/Build.props"
    ); Expected = @("Ignored", "Ignored", "ForceAll", "ForceAll") },
    @{ Name = "IndependentComparisonAndLocalization"; Paths = @(
        "eng/collect-cts-comparison.ps1",
        "eng/pipelines/steps/test-cts-comparison.yml",
        "eng/common/core-templates/job/onelocbuild.yml",
        "eng/common/core-templates/job/source-build.yml",
        "eng/pipelines/steps/test-windows-configuration-tests.yml"
    ); Expected = @("Ignored", "Ignored", "Ignored", "Relevant", "Relevant") },
    @{ Name = "AffectedTestInfrastructure"; Paths = @(
        "eng/collect-affected-test-maps.ps1",
        "eng/collection-module-pool.ps1",
        "eng/collection-test-modules.ps1",
        "eng/collection-windows-process.cs",
        "eng/seed-affected-tests-cache.ps1",
        "eng/pipelines/steps/test-affected-tests.yml"
    ); Expected = @("ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll") },
    @{ Name = "BuildAndDependencyInputs"; Paths = @(
        "global.json",
        "Directory.Packages.props",
        "NuGet.config",
        "eng/build.ps1",
        "eng/configure-toolset.ps1",
        "eng/restore-toolset.sh",
        "eng/CodeCoverage.config.template",
        "eng/WinUI.Incremental.targets"
    ); Expected = @("ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll") },
    @{ Name = "UnknownAndUnsafeNeighbors"; Paths = @(
        "eng/unknown/new-input.json",
        "eng/collect-cts-comparison.ps1.extra",
        "eng/pipelines/steps/test-cts-comparison.yml.extra",
        "eng/common/core-templates/job/onelocbuild.yml.extra",
        "src/MTP/Microsoft.Testing.Platform/buildMultiTargeting/Microsoft.Testing.Platform.props",
        "src/MTP/Microsoft.Testing.Platform/Resources/PlatformResources.resx",
        "samples/Playground/Program.cs",
        "test/Assets/Example.cs"
    ); Expected = @("Relevant", "Relevant", "Relevant", "Relevant", "Relevant", "Relevant", "Relevant", "Relevant") }
)

$failures = @()
foreach ($case in $cases) {
    $actual = @($case.Paths | ForEach-Object { Get-ChangePolicy $_ })
    if (($actual -join ",") -cne ($case.Expected -join ",")) {
        $failures += "ChangePolicy $($case.Name): expected '$($case.Expected -join ",")' but got '$($actual -join ",")' for '$($case.Paths -join ",")'."
        Write-Output "FAIL ChangePolicy$($case.Name)"
    } else {
        Write-Output "PASS ChangePolicy$($case.Name)"
    }
}

if ($failures.Count -gt 0) {
    throw "$($failures.Count) of $($cases.Count) affected-test policy cases failed:`n$($failures -join "`n")"
}

Write-Output "Affected-test change policy: $($cases.Count) cases passed using '$($assembly.Location)'."
