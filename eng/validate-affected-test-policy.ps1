[CmdletBinding()]
param(
    [string]$TestModuleDirectory,
    [string]$Repository = (Split-Path $PSScriptRoot -Parent)
)

$ErrorActionPreference = "Stop"
$flags = [System.Reflection.BindingFlags]"Public,NonPublic,Static,Instance"

function Get-TestModuleAssemblyPaths {
    param(
        [string]$ModuleDirectory,
        [string]$PackageRepositoryRoot
    )

    if (-not [string]::IsNullOrWhiteSpace($ModuleDirectory)) {
        $directory = [System.IO.Path]::GetFullPath($ModuleDirectory)
        return [pscustomobject]@{
            Provider = Join-Path $directory "Microsoft.Testing.Extensions.AffectedTests.dll"
            Globbing = Join-Path $directory "Microsoft.Extensions.FileSystemGlobbing.dll"
        }
    }

    $versionsPropsPath = Join-Path $PackageRepositoryRoot "eng/Versions.props"
    if (-not (Test-Path -LiteralPath $versionsPropsPath -PathType Leaf)) {
        throw "Cannot resolve the default affected-tests package: '$versionsPropsPath' was not found. Pass -TestModuleDirectory to override."
    }

    $versionMatch = [regex]::Match(
        (Get-Content -LiteralPath $versionsPropsPath -Raw),
        '<MicrosoftTestingExtensionsAffectedTestsVersion>(?<version>[^<]+)</MicrosoftTestingExtensionsAffectedTestsVersion>')
    if (-not $versionMatch.Success) {
        throw "Cannot resolve MicrosoftTestingExtensionsAffectedTestsVersion from '$versionsPropsPath'. Pass -TestModuleDirectory to override."
    }

    $packagesRoot = if (-not [string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) {
        $env:NUGET_PACKAGES
    } else {
        $userProfile = if (-not [string]::IsNullOrWhiteSpace($env:USERPROFILE)) {
            $env:USERPROFILE
        } else {
            $HOME
        }
        Join-Path $userProfile ".nuget/packages"
    }
    $packageDirectory = Join-Path $packagesRoot "microsoft.testing.extensions.affectedtests\$($versionMatch.Groups['version'].Value)"
    $providerDirectory = Join-Path $packageDirectory "lib/netstandard2.0"
    $nuspecPath = Join-Path $packageDirectory "microsoft.testing.extensions.affectedtests.nuspec"
    if (-not (Test-Path -LiteralPath $nuspecPath -PathType Leaf)) {
        throw "The pinned affected-tests package was not found at '$packageDirectory'. Restore the repository packages or pass -TestModuleDirectory to override."
    }

    [xml]$nuspec = Get-Content -LiteralPath $nuspecPath -Raw
    $globbingDependencies = @($nuspec.SelectNodes("//*[local-name()='dependency' and @id='Microsoft.Extensions.FileSystemGlobbing']"))
    $globbingVersions = @($globbingDependencies | ForEach-Object { $_.GetAttribute("version") } | Select-Object -Unique)
    if ($globbingVersions.Count -ne 1 -or [string]::IsNullOrWhiteSpace($globbingVersions[0])) {
        throw "Could not resolve a single Microsoft.Extensions.FileSystemGlobbing dependency from '$nuspecPath'. Pass -TestModuleDirectory to override."
    }

    $globbingDirectory = Join-Path $packagesRoot "microsoft.extensions.filesystemglobbing\$($globbingVersions[0])\lib/netstandard2.0"
    return [pscustomobject]@{
        Provider = Join-Path $providerDirectory "Microsoft.Testing.Extensions.AffectedTests.dll"
        Globbing = Join-Path $globbingDirectory "Microsoft.Extensions.FileSystemGlobbing.dll"
    }
}

$repositoryRoot = [System.IO.Path]::GetFullPath($Repository)
$packageRepositoryRoot = [System.IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$assemblyPaths = Get-TestModuleAssemblyPaths -ModuleDirectory $TestModuleDirectory -PackageRepositoryRoot $packageRepositoryRoot
foreach ($assemblyPath in @($assemblyPaths.Provider, $assemblyPaths.Globbing)) {
    if (-not (Test-Path -LiteralPath $assemblyPath -PathType Leaf)) {
        throw "Required affected-test policy assembly was not found at '$assemblyPath'. Restore the pinned NuGet packages or pass -TestModuleDirectory containing both assemblies."
    }
}

[void][System.Reflection.Assembly]::LoadFrom($assemblyPaths.Globbing)
$assembly = [System.Reflection.Assembly]::LoadFrom($assemblyPaths.Provider)
$configurationTypeName = "Microsoft.Testing.Extensions.AffectedTests.Mapping.AffectedTestsConfiguration"
$configurationType = $assembly.GetType($configurationTypeName, $false)
if ($null -eq $configurationType) {
    throw "Provider '$($assembly.Location)' does not contain expected type '$configurationTypeName'; its internal API may have changed."
}

function Get-ProviderMethod {
    param(
        [Type]$Type,
        [string]$Name
    )

    $methods = @($Type.GetMethods($flags) | Where-Object Name -eq $Name)
    if ($methods.Count -ne 1) {
        throw "Provider type '$($Type.FullName)' in '$($Type.Assembly.Location)' must expose exactly one '$Name' method; found $($methods.Count). Its internal API may have changed."
    }

    return $methods[0]
}

$loadMethod = Get-ProviderMethod -Type $configurationType -Name "Load"
$ignoreMethod = Get-ProviderMethod -Type $configurationType -Name "TryGetChangesIgnoreRule"
$forceAllMethod = Get-ProviderMethod -Type $configurationType -Name "TryGetChangesForceAllTestsRule"
$configuration = $loadMethod.Invoke($null, @($repositoryRoot))
if ($null -eq $configuration) {
    throw "Provider method '$($configurationType.FullName).Load' returned no configuration for '$repositoryRoot'."
}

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
    ); Expected = @("ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll") },
    @{ Name = "ApiBaselineAndProductSource"; Paths = @(
        "src/MSTest/TestFramework/PublicAPI/PublicAPI.Unshipped.txt",
        "src/MSTest/TestFramework/Assertions/Assert.cs"
    ); Expected = @("ForceAll", "Relevant") },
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
        "eng/collection-windows-process.job.cs",
        "eng/collection-windows-process.interop.cs",
        "eng/seed-affected-tests-cache.ps1",
        "eng/pipelines/steps/test-affected-tests.yml"
    ); Expected = @("ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll", "ForceAll") },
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
