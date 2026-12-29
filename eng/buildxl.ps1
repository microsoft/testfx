# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT license. See LICENSE file in the project root for full license information.

#Requires -Version 7.0

[CmdletBinding(PositionalBinding = $false)]
param(
    [string] $Project = 'TestFx.slnx',
    [ValidateSet('Debug', 'Release')]
    [Alias('c')]
    [string] $Configuration = 'Debug',
    [ValidateSet('', 'net10.0', 'net11.0', 'netstandard2.0')]
    [string] $TargetFramework = '',
    [ValidateSet('BuildXL', 'MSBuild')]
    [string] $Engine = 'BuildXL',
    [ValidateSet('DotNetCore', 'FullFramework')]
    [string] $MSBuildRuntime = 'DotNetCore',
    [ValidatePattern('^$|^[a-z0-9][a-z0-9-]{0,80}$')]
    [string] $OutputId = '',
    [ValidateRange(1, 64)]
    [int] $Jobs = [Math]::Min(64, [Environment]::ProcessorCount),
    [string] $AdditionalTargets = '',
    [switch] $Pack,
    # Write bin, obj and packages to the default Arcade artifacts layout that the PR test and acceptance consumers read.
    [switch] $ConventionalLayout,
    # Matches the PR build's /p:FastAcceptanceTest=true, which compiles the acceptance tests for the latest framework only.
    [switch] $FastAcceptanceTest,
    # Matches Arcade's -ci (/p:ContinuousIntegrationBuild=true): '-ci' package versions, deterministic source paths.
    # eng\common\tools.ps1 redefines $ci as [bool], so read it with [bool] rather than .IsPresent.
    [switch] $CI,
    [switch] $PrepareOnly,
    [switch] $SkipRestore,
    [switch] $NoJournal,
    # Where the verified BuildXL package is downloaded and extracted. CI on Linux points this outside the checkout so the
    # eBPF runner can receive capabilities without trusting files that the build itself can rewrite.
    [string] $ToolsDirectory = ''
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
Set-StrictMode -Version 2.0

function Get-BuildXLFileSystemMode([string[]] $Paths, [switch] $NoJournal) {
    if (-not $IsWindows) {
        # BuildXL tracks inputs by content on Linux; there is no change journal to probe.
        Write-Host 'BuildXL filesystem mode: Linux content tracking.'
        return 'Linux'
    }

    if ($NoJournal) {
        Write-Host 'BuildXL filesystem mode: full input hashing without hardlinks (-NoJournal).'
        return 'FullHashing'
    }

    $volumes = @($Paths | Where-Object { $_ } | ForEach-Object { [IO.Path]::GetPathRoot($_) } | Sort-Object -Unique)
    foreach ($volume in $volumes) {
        $diagnostics = & fsutil.exe usn queryjournal $volume 2>&1
        $code = $LASTEXITCODE
        if ($code -ne 0) {
            Write-Host "BuildXL filesystem mode: full input hashing without hardlinks; journal unavailable on $volume (exit $code): $($diagnostics -join ' ')"
            return 'FullHashing'
        }
    }

    Write-Host 'BuildXL filesystem mode: journal-backed input tracking and hardlinks.'
    return 'Journal'
}

function Initialize-VisualStudioTelemetryMacCache([string] $KeyName = 'Software\Microsoft\VisualStudio\Telemetry\PersistentPropertyBag') {
    # Windows SDK MSIX tasks start Visual Studio telemetry, which launches getmac.exe without waiting when this
    # per-user hash is missing. Native BuildXL fails a pip whose child outlives MSBuild by more than 500 ms.
    # Cache the value Visual Studio telemetry would persist so no tool needs to run getmac inside the sandbox.
    $valueName = 'mac.address'
    try {
        $cached = [Microsoft.Win32.Registry]::GetValue("HKEY_CURRENT_USER\$KeyName", $valueName, $null)
        if ($cached -is [string]) {
            # Mirror Visual Studio telemetry: parseable "d:" values are numbers; other strings need a lowercase hash.
            $number = 0.0
            $isNumber = $cached.StartsWith('d:', [StringComparison]::Ordinal) -and [double]::TryParse($cached.Substring(2), [ref] $number)
            if (-not $isNumber -and $cached -cmatch '[a-f0-9]{64}') {
                return
            }
        }

        $output = @(& getmac.exe) -join "`n"
        $code = $LASTEXITCODE
        $mac = $null
        if ($code -eq 0) {
            $mac = [regex]::Matches($output, '(?:[a-z0-9]{2}[:\-]){5}[a-z0-9]{2}', 'IgnoreCase') |
                Where-Object { $_.Value -notmatch '(?:00[:\-]){5}00' } |
                Select-Object -First 1
        }

        if ($null -eq $mac) {
            Write-Host "Visual Studio telemetry MAC hash not cached: getmac exited $code without a usable address."
            return
        }

        $sha256 = [Security.Cryptography.SHA256]::Create()
        try {
            $digest = $sha256.ComputeHash([Text.Encoding]::UTF8.GetBytes($mac.Value))
        }
        finally {
            $sha256.Dispose()
        }

        $hash = [BitConverter]::ToString($digest).Replace('-', '').ToLowerInvariant()
        $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($KeyName)
        try {
            $key.SetValue($valueName, "s:$hash", [Microsoft.Win32.RegistryValueKind]::String)
        }
        finally {
            $key.Dispose()
        }

        Write-Host 'Cached the Visual Studio telemetry MAC hash before starting BuildXL.'
    }
    catch {
        Write-Host "Visual Studio telemetry MAC hash not cached: $($_.Exception.Message)"
    }
}

function Get-SolutionProjects([string] $Repo, [string] $ProjectPath) {
    $directory = Split-Path $ProjectPath -Parent
    # Solution files always use '\'; normalize so the same entry project can be generated on Linux.
    $resolve = { param([string] $Base, [string] $Relative) [IO.Path]::GetFullPath((Join-Path $Base ($Relative -replace '[\\/]', [IO.Path]::DirectorySeparatorChar))) }
    switch ([IO.Path]::GetExtension($ProjectPath)) {
        '.slnx' {
            $xml = [xml](Get-Content -LiteralPath $ProjectPath -Raw)
            # Build="false" entries (eng\Dependabot.Dependencies) are not part of the solution build.
            return @($xml.SelectNodes('//Project') |
                Where-Object { $_.GetAttribute('Build') -ne 'false' } |
                ForEach-Object { & $resolve $directory $_.GetAttribute('Path') })
        }
        '.slnf' {
            $filter = Get-Content -LiteralPath $ProjectPath -Raw | ConvertFrom-Json
            $solutionDirectory = Split-Path (& $resolve $directory $filter.solution.path) -Parent
            return @($filter.solution.projects | ForEach-Object { & $resolve $solutionDirectory $_ })
        }
        { $_ -in '.csproj', '.fsproj' } {
            return @($ProjectPath)
        }
        default {
            throw 'Pack with BuildXL supports .slnx, .slnf and project entry points.'
        }
    }
}

function Get-BuildXLProjectItems([string[]] $Projects) {
    return ($Projects | ForEach-Object {
        "    <ProjectReference Include=`"$([Security.SecurityElement]::Escape($_))`" />"
    }) -join [Environment]::NewLine
}

function New-BuildXLPackEntryProject([string] $Repo, [string] $ProjectPath, [string] $Output) {
    # A project cannot pack in its own graph node: TestFramework packs companions that reference it, the
    # PackagedApp integration package builds its controller for every RID, and MSTest.Analyzers runs a generator.
    # Pack therefore runs in generated shard projects. Each shard references the projects whose outputs its packs may
    # read, so BuildXL schedules it after those builds; Pack-only work then runs inline in the shard's process. Shards
    # are separate pips, so they pack in parallel, and Microsoft.Testing.Platform shards start before MSTest finishes.
    $projects = @(Get-SolutionProjects -Repo $Repo -ProjectPath $ProjectPath | Sort-Object -Unique)
    if ($projects.Count -eq 0) {
        throw "No projects found in $ProjectPath."
    }

    $separator = [IO.Path]::DirectorySeparatorChar
    $srcRoot = Join-Path $Repo "src$separator"
    $mtpRoot = Join-Path $Repo "src${separator}MTP$separator"
    $testRoot = Join-Path $Repo "test$separator"
    $isUnder = { param([string] $Path, [string] $Root) $Path.StartsWith($Root, [StringComparison]::OrdinalIgnoreCase) }
    $mtpProjects = @($projects | Where-Object { & $isUnder $_ $mtpRoot })
    $srcProjects = @($projects | Where-Object { & $isUnder $_ $srcRoot })

    # Shards that dominate the pack tail get their own pip: PackagedApp.MSBuild builds the controller for every RID,
    # TestFramework packs the UWP and WinUI companions, and MSTest.Analyzers.Package runs the generator.
    $dedicated = @('Microsoft.Testing.Extensions.PackagedApp.MSBuild', 'TestFramework', 'MSTest.Analyzers.Package')
    # The remaining projects are dealt round-robin into shards of at most this many, so no shard packs serially for long.
    $maxProjectsPerShard = 7
    $groupSizes = @{
        MTP = @($mtpProjects | Where-Object { [IO.Path]::GetFileNameWithoutExtension($_) -notin $dedicated }).Count
        MSTest = @($srcProjects | Where-Object { -not (& $isUnder $_ $mtpRoot) -and [IO.Path]::GetFileNameWithoutExtension($_) -notin $dedicated }).Count
    }
    $groupCounters = @{ MTP = 0; MSTest = 0 }
    $shards = [ordered]@{}
    foreach ($project in $projects) {
        $name = [IO.Path]::GetFileNameWithoutExtension($project)
        # test\Directory.Build.props makes every test project non-packable.
        if (& $isUnder $project $testRoot) {
            continue
        }

        # Microsoft.Testing.Platform never references MSTest, so its shards only wait for src\MTP.
        if (& $isUnder $project $mtpRoot) {
            $shard = if ($name -in $dedicated) { $name } else { 'MTP' }
            $references = $mtpProjects
        }
        elseif (& $isUnder $project $srcRoot) {
            $shard = if ($name -in $dedicated) { $name } else { 'MSTest' }
            $references = $srcProjects
        }
        else {
            $shard = 'Other'
            $references = @($project)
        }

        if ($groupSizes.ContainsKey($shard)) {
            $shardCount = [Math]::Max(1, [Math]::Ceiling($groupSizes[$shard] / $maxProjectsPerShard))
            $index = $groupCounters[$shard]++ % $shardCount
            $shard = "$shard$index"
        }

        if (-not $shards.Contains($shard)) {
            $shards[$shard] = @{ References = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase); Packs = [Collections.Generic.List[string]]::new() }
        }

        $references | ForEach-Object { [void] $shards[$shard].References.Add($_) }
        $shards[$shard].Packs.Add($project)
    }

    $source = [Security.SecurityElement]::Escape([IO.Path]::GetRelativePath($Repo, $ProjectPath))
    $shardPaths = foreach ($shard in $shards.Keys) {
        $packs = (Get-BuildXLProjectItems $shards[$shard].Packs) -replace 'ProjectReference', '_TestFxPackProject'
        $content = @"
<Project>
  <!-- Generated by eng\buildxl.ps1 -Pack from $source. -->
  <ItemGroup>
$(Get-BuildXLProjectItems ($shards[$shard].References | Sort-Object))
  </ItemGroup>
  <ItemGroup>
$packs
  </ItemGroup>
  <ItemGroup>
    <ProjectReferenceTargets Include="Build" Targets="Build" />
    <GraphIsolationExemptReference Include="@(ProjectReference->'%(FullPath)')" />
  </ItemGroup>
  <Target Name="Build">
    <!-- NoBuild gives Pack its own configuration. Reusing the graph's cached Build configuration would skip
         PrepareResourceNames and similar targets without restoring their items, silently dropping satellites. -->
    <MSBuild Projects="@(_TestFxPackProject)" Targets="Pack" Properties="NoBuild=true" />
  </Target>
</Project>
"@
        $path = Join-Path $Output "TestFx.BuildXL.Pack.$shard.proj"
        Set-Content -LiteralPath $path -Value $content -Encoding utf8
        $path
    }

    # The entry references every solution project, so the graph still builds tests and samples, and every shard.
    $content = @"
<Project>
  <!-- Generated by eng\buildxl.ps1 -Pack from $source. -->
  <ItemGroup>
$(Get-BuildXLProjectItems (@($projects) + @($shardPaths)))
  </ItemGroup>
  <ItemGroup>
    <ProjectReferenceTargets Include="Build" Targets="Build" />
  </ItemGroup>
  <Target Name="Build" />
</Project>
"@
    $path = Join-Path $Output 'TestFx.BuildXL.Pack.proj'
    Set-Content -LiteralPath $path -Value $content -Encoding utf8
    return $path
}

$architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture
if (-not (($IsWindows -or $IsLinux) -and $architecture -eq [Runtime.InteropServices.Architecture]::X64)) {
    throw 'The experimental BuildXL build requires Windows or Linux x64 and PowerShell 7.'
}

if (-not $IsWindows -and $MSBuildRuntime -eq 'FullFramework') {
    throw 'FullFramework requires Windows desktop MSBuild.'
}

$repo = Split-Path $PSScriptRoot -Parent
$projectPath = [IO.Path]::GetFullPath((Join-Path $repo $Project))
$relativeProject = [IO.Path]::GetRelativePath($repo, $projectPath)
if ($relativeProject.StartsWith('..', [StringComparison]::Ordinal) -or
    [IO.Path]::GetExtension($projectPath) -notin @('.csproj', '.fsproj', '.sln', '.slnx', '.slnf') -or
    -not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
    throw 'Project must name an existing MSBuild project or solution inside this checkout.'
}

if ($AdditionalTargets) {
    $AdditionalTargets = [IO.Path]::GetFullPath($AdditionalTargets, $repo)
    if (-not $AdditionalTargets.StartsWith($repo + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
        [IO.Path]::GetExtension($AdditionalTargets) -ne '.targets' -or
        -not (Test-Path -LiteralPath $AdditionalTargets -PathType Leaf)) {
        throw 'AdditionalTargets must name an existing .targets file inside this checkout.'
    }
}

# This version applies to win-x64 and linux-x64. Keep it and the linux-x64 SHA-256
# in sync with eng/pipelines/steps/build-linux-buildxl-pilot.yml.
# See the 2026-12-22 entry in docs/decisions/buildxl-build.md for the pin rationale.
$version = '0.1.0-20261211.9.2'
$rid = if ($IsWindows) { 'win-x64' } else { 'linux-x64' }
$packageHash = @{
    'win-x64' = '8D36CA5A42E0875F98137B34BFA1F12842A1F8FC40BF92E2085C1C775F1466C5'
    'linux-x64' = 'ACF632E4595D02B02CE3E99993C2B80C7A3D85FDB8F69E339C4B8D1CCD8850CC'
}[$rid]
$bxlName = if ($IsWindows) { 'bxl.exe' } else { 'bxl' }
$toolsRoot = if ($ToolsDirectory) { [IO.Path]::GetFullPath($ToolsDirectory) } else { Join-Path $repo 'artifacts' 'buildxl-tools' }
$tools = Join-Path $toolsRoot $version
$package = Join-Path $tools "microsoft.buildxl.$rid.$version.nupkg"
$deployment = Join-Path $tools 'deployment'
$bxl = Join-Path $deployment $bxlName
New-Item -ItemType Directory -Path $tools -Force | Out-Null

if (-not (Test-Path -LiteralPath $package -PathType Leaf)) {
    $download = "$package.$([Guid]::NewGuid().ToString('N')).download"
    try {
        $feed = Invoke-RestMethod 'https://pkgs.dev.azure.com/artifacts-public/PublicTools/_packaging/BuildXL.External/nuget/v3/index.json'
        $base = @($feed.resources | Where-Object { $_.'@type' -eq 'PackageBaseAddress/3.0.0' })
        if ($base.Count -ne 1) {
            throw 'The BuildXL feed must expose exactly one NuGet package base address.'
        }

        $uri = "$($base[0].'@id')microsoft.buildxl.$rid/$version/microsoft.buildxl.$rid.$version.nupkg"
        Write-Host "Downloading BuildXL $version."
        Invoke-WebRequest $uri -OutFile $download
        if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $packageHash) {
            throw 'Downloaded BuildXL package failed SHA-256 verification.'
        }

        Move-Item -LiteralPath $download -Destination $package
    }
    finally {
        if (Test-Path -LiteralPath $download) {
            Remove-Item -LiteralPath $download
        }
    }
}

if ((Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash -ne $packageHash) {
    throw "BuildXL package failed SHA-256 verification: $package"
}

if (-not (Test-Path -LiteralPath $bxl -PathType Leaf)) {
    $staging = Join-Path $tools "deployment-$([Guid]::NewGuid().ToString('N'))"
    try {
        [IO.Compression.ZipFile]::ExtractToDirectory($package, $staging)
        if (-not (Test-Path -LiteralPath (Join-Path $staging $bxlName) -PathType Leaf)) {
            throw "The BuildXL package does not contain $bxlName."
        }

        if (-not $IsWindows) {
            # NuGet packages carry no Unix modes. Mark only BuildXL's own entry points and sandbox helpers executable.
            $executableNames = @('bxl', 'bxl-env', 'bxl-ebpf-runner', 'ptracerunner', 'SandboxedProcessExecutor', 'AdoBuildRunner')
            Get-ChildItem -LiteralPath $staging -Recurse -File |
                Where-Object { $_.Name -in $executableNames } |
                ForEach-Object { [IO.File]::SetUnixFileMode($_.FullName, [IO.File]::GetUnixFileMode($_.FullName) -bor [IO.UnixFileMode]'UserExecute, GroupExecute, OtherExecute') }
        }

        [IO.Directory]::Move($staging, $deployment)
    }
    finally {
        if (Test-Path -LiteralPath $staging) {
            Remove-Item -LiteralPath $staging -Recurse -Force
        }
    }
}

$environmentNames = @(
    'PATH', 'DOTNET_INSTALL_DIR', 'DOTNET_NOLOGO', 'NUGET_PACKAGES', 'MSBUILDDEBUGPATH', 'MSBUILDENABLEMULTITHREADED',
    'DOTNET_ROOT', 'DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR', 'DOTNET_MULTILEVEL_LOOKUP', 'DOTNET_CLI_TELEMETRY_OPTOUT',
    'TESTFX_BUILDXL_ROOT', 'TESTFX_BUILDXL_PROJECT', 'TESTFX_BUILDXL_CONFIGURATION', 'TESTFX_BUILDXL_TFM',
    'TESTFX_BUILDXL_MSBUILD', 'TESTFX_BUILDXL_BIN', 'TESTFX_BUILDXL_OBJ', 'TESTFX_BUILDXL_ADDITIONAL_TARGETS',
    'TESTFX_BUILDXL_PACK', 'TESTFX_BUILDXL_PACKAGES', 'TESTFX_BUILDXL_RUNTIME', 'TESTFX_BUILDXL_SKIP_UAP',
    'TESTFX_BUILDXL_FAST_ACCEPTANCE', 'TESTFX_BUILDXL_CI', 'TESTFX_BUILDXL_OS', 'TESTFX_BUILDXL_HOME',
    'TESTFX_BUILDXL_SHARED_COMPILATION'
)
$originalEnvironment = @{}
foreach ($name in $environmentNames) {
    $originalEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
}

$cachedSdk = Get-Variable -Name _DotNetInstallDir -Scope Global -ErrorAction SilentlyContinue
$cachedSdkValue = if ($null -ne $cachedSdk) { $cachedSdk.Value } else { $null }
$buildHomeLock = $null
try {
    Remove-Variable -Name _DotNetInstallDir -Scope Global -ErrorAction SilentlyContinue
    . (Join-Path $PSScriptRoot 'common' 'tools.ps1')
    $sdk = InitializeDotNetCli -install:$true -createSdkLocationFile:$false
    # Arcade's bootstrap prepends PATH using the Windows separator on every platform.
    $env:PATH = if ($originalEnvironment['PATH']) {
        "$sdk$([IO.Path]::PathSeparator)$($originalEnvironment['PATH'])"
    } else {
        $sdk
    }
    $dotnet = Join-Path $sdk $(if ($IsWindows) { 'dotnet.exe' } else { 'dotnet' })
    $sdkVersion = & $dotnet --version
    if ($LASTEXITCODE -ne 0 -or $sdkVersion -ne $GlobalJson.tools.dotnet) {
        throw 'BuildXL must use the exact SDK pinned by global.json.'
    }

    $msbuildDirectory = Join-Path $sdk 'sdk' $sdkVersion
    $msbuildExecutable = $dotnet
    $msbuildArguments = @('msbuild')
    $msbuildPath = Join-Path $msbuildDirectory 'MSBuild.dll'
    $skipUap = $MSBuildRuntime -ne 'FullFramework'
    if ($MSBuildRuntime -eq 'FullFramework') {
        $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
        if (-not (Test-Path -LiteralPath $vswhere -PathType Leaf)) {
            throw 'FullFramework requires Visual Studio desktop MSBuild; vswhere.exe was not found.'
        }

        $candidates = @(& $vswhere -latest -prerelease -products '*' -requires Microsoft.Component.MSBuild `
                -find 'MSBuild\Current\Bin\MSBuild.exe')
        if ($LASTEXITCODE -ne 0 -or $candidates.Count -ne 1 -or
            -not (Test-Path -LiteralPath $candidates[0] -PathType Leaf)) {
            throw 'FullFramework requires one Visual Studio installation with desktop MSBuild.'
        }

        $msbuildPath = $candidates[0]
        $msbuildDirectory = Split-Path $msbuildPath -Parent
        $msbuildExecutable = $msbuildPath
        $msbuildArguments = @()
        $env:MSBUILDENABLEMULTITHREADED = $null
    }

    $separator = [IO.Path]::DirectorySeparatorChar
    $output = if ($OutputId) { Join-Path $repo 'artifacts' 'buildxl-runs' $OutputId } else { Join-Path $repo 'artifacts' 'buildxl' }
    $env:TESTFX_BUILDXL_HOME = $null
    if (-not $IsWindows -and $Engine -eq 'BuildXL') {
        # Keep the HOME path stable for cache hits, but isolate checkouts with the same OutputId.
        $outputPathHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData(
                [Text.Encoding]::UTF8.GetBytes([IO.Path]::GetFullPath($output))))
        $homeRoot = Join-Path $HOME '.testfx-buildxl-home'
        $privateMode = [IO.UnixFileMode]'UserRead, UserWrite, UserExecute'
        $homeDirectory = [IO.Directory]::CreateDirectory($homeRoot, $privateMode)
        if (($homeDirectory.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            [IO.File]::GetUnixFileMode($homeRoot) -ne $privateMode) {
            throw "BuildXL requires a private Linux home directory at '$homeRoot' (mode 0700, not a symlink)."
        }
        $buildHome = Join-Path $homeRoot $outputPathHash
        # Lock outside HOME so a concurrent run cannot clear its contents, even for the same output path.
        try {
            $buildHomeLock = [IO.File]::Open("$buildHome.lock", 'OpenOrCreate', 'ReadWrite', 'None')
        }
        catch [IO.IOException] {
            throw [IO.IOException]::new("Cannot lock the Linux BuildXL home for output '$output'. Use a distinct -OutputId for concurrent builds.", $_.Exception)
        }
        if (Test-Path -LiteralPath $buildHome) {
            Remove-Item -LiteralPath $buildHome -Recurse -Force
        }

        [IO.Directory]::CreateDirectory($buildHome) | Out-Null
        $env:TESTFX_BUILDXL_HOME = $buildHome
    }

    if ($ConventionalLayout) {
        $bin = (Join-Path $repo 'artifacts' 'bin') + $separator
        $obj = (Join-Path $repo 'artifacts' 'obj') + $separator
        $packages = (Join-Path $repo 'artifacts' 'packages' $Configuration) + $separator
    }
    else {
        $bin = (Join-Path $output 'bin') + $separator
        $obj = ($(if ($OutputId) { Join-Path $repo 'artifacts' 'obj' 'buildxl-runs' $OutputId } else { Join-Path $repo 'artifacts' 'obj' 'buildxl' })) + $separator
        $packages = (Join-Path $output 'packages' $Configuration) + $separator
    }

    $logs = Join-Path $output 'logs'
    New-Item -ItemType Directory -Path $logs -Force | Out-Null
    $graphEntryProject = $relativeProject
    if ($Pack -and $Engine -eq 'BuildXL') {
        $graphEntryProject = [IO.Path]::GetRelativePath($repo, (New-BuildXLPackEntryProject -Repo $repo -ProjectPath $projectPath -Output $output))
    }

    $msbuildTargets = Join-Path $PSScriptRoot 'buildxl' 'msbuild.targets'
    $properties = @(
        "/p:Configuration=$Configuration",
        "/p:ArtifactsBinDir=$bin",
        "/p:ArtifactsObjDir=$obj",
        "/p:CustomBeforeDirectoryBuildTargets=$msbuildTargets",
        "/p:SkipUapTargetFramework=$($skipUap.ToString().ToLowerInvariant())",
        '/p:ShouldUnsetParentConfigurationAndPlatform=false',
        '/p:EnableProjectDataOnBuild=false',
        '/p:UseSharedCompilation=true',
        # Bazel reads the checked-in XLF files; do not rewrite them from the resx files during the build.
        '/p:UpdateXlfOnBuild=false'
    )
    if ($TargetFramework) {
        $properties += "/p:TargetFrameworks=$TargetFramework"
    }

    if ($FastAcceptanceTest) {
        $properties += '/p:FastAcceptanceTest=true'
    }

    if ($CI) {
        $properties += '/p:ContinuousIntegrationBuild=true'
    }

    if ($AdditionalTargets) {
        $properties += "/p:CustomAfterMicrosoftCommonTargets=$AdditionalTargets"
    }

    if ($Pack) {
        $properties += @(
            '/p:TestFxBuildXLPack=true',
            "/p:ArtifactsPackagesDir=$packages",
            "/p:CustomAfterMicrosoftCommonCrossTargetingTargets=$msbuildTargets"
        )
    }

    $env:DOTNET_ROOT = $sdk
    $env:DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR = $sdk
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:TESTFX_BUILDXL_ROOT = $repo
    $env:TESTFX_BUILDXL_PROJECT = $graphEntryProject
    $env:TESTFX_BUILDXL_CONFIGURATION = $Configuration
    $env:TESTFX_BUILDXL_TFM = if ($TargetFramework) { $TargetFramework } else { '*' }
    $env:TESTFX_BUILDXL_MSBUILD = $msbuildDirectory
    $env:TESTFX_BUILDXL_RUNTIME = $MSBuildRuntime
    $env:TESTFX_BUILDXL_SKIP_UAP = $skipUap.ToString().ToLowerInvariant()
    $env:TESTFX_BUILDXL_BIN = $bin
    $env:TESTFX_BUILDXL_OBJ = $obj
    $env:TESTFX_BUILDXL_ADDITIONAL_TARGETS = if ($AdditionalTargets) { $AdditionalTargets } else { '*' }
    $env:TESTFX_BUILDXL_PACK = if ($Pack) { 'true' } else { 'false' }
    $env:TESTFX_BUILDXL_PACKAGES = $packages
    $env:TESTFX_BUILDXL_FAST_ACCEPTANCE = $FastAcceptanceTest.IsPresent.ToString().ToLowerInvariant()
    $env:TESTFX_BUILDXL_CI = ([bool] $CI).ToString().ToLowerInvariant()
    $env:TESTFX_BUILDXL_OS = if ($IsWindows) { 'Windows' } else { 'Linux' }
    # The Linux compiler server outlives the BuildXL pip that started it, which BuildXL reports as DX0041.
    $useSharedCompilation = $IsWindows -or $Engine -eq 'MSBuild'
    $env:TESTFX_BUILDXL_SHARED_COMPILATION = $useSharedCompilation.ToString().ToLowerInvariant()

    $revision = & git -C $repo rev-parse HEAD
    if ($LASTEXITCODE -ne 0) {
        throw 'Cannot identify the BuildXL source revision.'
    }

    $fileSystemMode = Get-BuildXLFileSystemMode -Paths @($repo, $sdk, $env:NUGET_PACKAGES, $output) -NoJournal:$NoJournal
    [ordered]@{
        SourceRevision = $revision.Trim()
        Sdk = $sdkVersion
        BuildXL = $version
        BuildXLPackageSha256 = $packageHash
        Engine = $Engine
        DotNetRoot = $sdk
        Project = $relativeProject
        Configuration = $Configuration
        TargetFramework = if ($TargetFramework) { $TargetFramework } else { 'Project defaults' }
        Targets = if ($Pack) { 'Build;Pack' } else { 'Build' }
        SkipUapTargetFramework = $skipUap
        ConventionalLayout = $ConventionalLayout.IsPresent
        FastAcceptanceTest = $FastAcceptanceTest.IsPresent
        ContinuousIntegrationBuild = [bool] $CI
        GraphEntryProject = $graphEntryProject
        Jobs = $Jobs
        ProcessorCount = [Environment]::ProcessorCount
        UseSharedCompilation = $useSharedCompilation
        MSBuildRuntime = $MSBuildRuntime
        MSBuildPath = $msbuildPath
        CompilerDirectory = Join-Path $sdk 'sdk' $sdkVersion 'Roslyn' $(if ($MSBuildRuntime -eq 'FullFramework') { 'binfx' } else { 'bincore' })
        FileSystemMode = $fileSystemMode
        NoJournal = $fileSystemMode -eq 'FullHashing'
        NoJournalRequested = $NoJournal.IsPresent
        CacheMissAnalysis = 'LocalFingerprintStore'
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output 'toolchain.json') -Encoding utf8

    # Wall-clock phase timings so restore and build can be compared with other build systems; unit tests are timed by
    # eng\buildxl\run-unit-tests.ps1. The file is rewritten in the finally block because every path below calls exit.
    $phaseTimingsPath = Join-Path $logs 'phase-timings.json'
    Remove-Item -LiteralPath $phaseTimingsPath -Force -ErrorAction SilentlyContinue
    $phases = [ordered]@{
        SchemaVersion = 1
        Engine = $Engine
        Configuration = $Configuration
        Targets = if ($Pack) { 'Build;Pack' } else { 'Build' }
        RestoreSeconds = $null
        RestoreExitCode = $null
        BuildSeconds = $null
        BuildExitCode = $null
    }

    Push-Location $repo
    try {
        if (-not $SkipRestore) {
            $phaseWatch = [Diagnostics.Stopwatch]::StartNew()
            & $msbuildExecutable @msbuildArguments $projectPath /t:Restore @properties "/m:$Jobs" /nr:false /nologo /v:minimal "/bl:$(Join-Path $logs 'restore.binlog')"
            $phases.RestoreExitCode = $LASTEXITCODE
            $phases.RestoreSeconds = [math]::Round($phaseWatch.Elapsed.TotalSeconds, 3)
            if ($LASTEXITCODE -ne 0) {
                exit $LASTEXITCODE
            }
        }

        if ($PrepareOnly) {
            exit 0
        }

        if ($Engine -eq 'MSBuild') {
            $phaseWatch = [Diagnostics.Stopwatch]::StartNew()
            & $msbuildExecutable @msbuildArguments $projectPath "/t:$(if ($Pack) { 'Build;Pack' } else { 'Build' })" @properties "/m:$Jobs" /nr:false /nologo /v:minimal "/bl:$(Join-Path $logs 'build.binlog')"
            $phases.BuildExitCode = $LASTEXITCODE
            $phases.BuildSeconds = [math]::Round($phaseWatch.Elapsed.TotalSeconds, 3)
            exit $LASTEXITCODE
        }

        $config = Join-Path $output 'config.dsc'
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'buildxl' 'config.dsc') -Destination $config -Force
        $journalArguments = @()
        if ($fileSystemMode -eq 'FullHashing') {
            # Rehash inputs instead of relying on journal-backed file identities.
            $journalArguments = @('/verifyJournalForEngineVolumes-', '/scanChangeJournal-', '/useFileContentTable-', '/useHardlinks-')
        }
        elseif ($Pack -and $fileSystemMode -eq 'Journal') {
            # Hardlinked outputs take the cache's timestamps, so the NoBuild Pack sees inputs as newer than the graph's
            # outputs (BuildInfo.cs, assets caches, XLF resources), reruns those targets, and its rewrites are blocked.
            # Keep journal-backed input tracking but copy outputs, as the validated pilot runs without a journal did.
            $journalArguments = @('/useHardlinks-')
            Write-Host 'BuildXL pack mode: outputs are copied from the cache instead of hardlinked.'
        }

        # BuildXL creates the Azure summary with CreateNew, including when a task retries.
        $summary = Join-Path $logs 'BuildXL.Summary.md'
        if (Test-Path -LiteralPath $summary -PathType Leaf) {
            $history = Join-Path $logs 'summary-history'
            New-Item -ItemType Directory -Path $history -Force | Out-Null
            Move-Item -LiteralPath $summary -Destination (Join-Path $history "BuildXL.Summary.$([Guid]::NewGuid().ToString('N')).md")
        }

        if ($IsWindows) {
            Initialize-VisualStudioTelemetryMacCache
        }
        $frameworkDescription = if ($TargetFramework) { $TargetFramework } elseif ($skipUap) { 'project target frameworks; classic UAP excluded' } else { 'project target frameworks; classic UAP included' }
        Write-Host "BuildXL: $relativeProject ($Configuration, $frameworkDescription). Outputs: $output"
        $phaseWatch = [Diagnostics.Stopwatch]::StartNew()
        # /cacheMiss+ explains each process miss in logs\BuildXL.CacheMiss.log by diffing against the FingerprintStore
        # under cache\EngineCache, which CI restores from the latest compatible snapshot together with the action cache.
        & $bxl "/config:$config" "/objectDirectory:$(Join-Path $output 'engine')" `
            "/cacheDirectory:$(Join-Path $output 'cache')" "/logsDirectory:$logs" "/maxProc:$Jobs" /server- /remoteTelemetry- /trackBuildsInUserFolder- `
            /cacheMiss+ @journalArguments
        $phases.BuildExitCode = $LASTEXITCODE
        $phases.BuildSeconds = [math]::Round($phaseWatch.Elapsed.TotalSeconds, 3)
        exit $LASTEXITCODE
    }
    finally {
        Pop-Location
        $phases | ConvertTo-Json | Set-Content -LiteralPath $phaseTimingsPath -Encoding utf8
    }
}
finally {
    if ($null -ne $buildHomeLock) {
        $buildHomeLock.Dispose()
    }

    foreach ($name in $environmentNames) {
        # An untyped null is converted to an empty string by PowerShell's method binder.
        $value = if ($null -eq $originalEnvironment[$name]) { [NullString]::Value } else { $originalEnvironment[$name] }
        [Environment]::SetEnvironmentVariable($name, $value)
    }

    if ($cachedSdk) {
        Set-Variable -Name _DotNetInstallDir -Scope Global -Value $cachedSdkValue
    }
    else {
        Remove-Variable -Name _DotNetInstallDir -Scope Global -ErrorAction SilentlyContinue
    }
}
