[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Scratch,
    [Parameter(Mandatory)][string] $Shipping,
    [string] $DependencyCache = (Join-Path $Scratch 'producer-cache'),
    [string] $Dotnet = (Join-Path (Resolve-Path "$PSScriptRoot\..\..") '.dotnet\dotnet.exe')
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Scratch | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Package-Version([string] $Id) {
    $file = Get-ChildItem $Shipping -Filter "$Id.*.nupkg" | Where-Object Name -NotLike '*.symbols.nupkg' |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if (!$file) { throw "Missing locally packed shipping package $Id" }
    $zip = [IO.Compression.ZipFile]::OpenRead($file.FullName)
    try {
        $entry = $zip.Entries | Where-Object FullName -Like '*.nuspec' | Select-Object -First 1
        $reader = [IO.StreamReader]::new($entry.Open())
        try { [xml]$spec = $reader.ReadToEnd() } finally { $reader.Dispose() }
        return [string]$spec.package.metadata.version
    } finally { $zip.Dispose() }
}
$mstest = Package-Version 'MSTest.TestAdapter'
$mtp = Package-Version 'Microsoft.Testing.Platform'
$fixture = Join-Path $Scratch 'fixture'
New-Item -ItemType Directory -Force $fixture | Out-Null
Copy-Item "$PSScriptRoot\Fixture.cs" "$fixture\Fixture.cs"
$project = (Get-Content "$PSScriptRoot\Fixture.csproj.template" -Raw).
    Replace('@MSTestVersion@', $mstest).Replace('@MTPVersion@', $mtp)
Set-Content "$fixture\Fixture.csproj" $project -Encoding utf8
Set-Content "$fixture\NuGet.config" @"
<configuration><packageSources><clear />
<add key="task-owned-shipping" value="$([Security.SecurityElement]::Escape($Shipping))" />
<add key="task-owned-dependency-cache" value="$([Security.SecurityElement]::Escape($DependencyCache))" />
<add key="dotnet-public" value="https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json" />
</packageSources></configuration>
"@ -Encoding utf8
$env:NUGET_PACKAGES = Join-Path $Scratch 'consumer-cache'
& $Dotnet build "$fixture\Fixture.csproj" --configfile "$fixture\NuGet.config" "-bl:$Scratch\fixture.binlog" *> "$Scratch\fixture-build.log"
$buildExit = $LASTEXITCODE
if ($buildExit -ne 0) { throw "Fixture infrastructure build failed ($buildExit): $Scratch\fixture-build.log" }
$assets = Get-Content "$fixture\obj\project.assets.json" -Raw | ConvertFrom-Json
$resolved = @($assets.libraries.PSObject.Properties |
    Where-Object Name -Match '^(MSTest\.|Microsoft\.Testing\.)' |
    ForEach-Object { @{ identity = $_.Name; path = $_.Value.path; sha512 = $_.Value.sha512 } })
$expected = @('MSTest.TestAdapter', 'MSTest.TestFramework',
    'Microsoft.Testing.Platform', 'Microsoft.Testing.Extensions.TrxReport',
    'Microsoft.Testing.Extensions.CtrfReport', 'Microsoft.Testing.Extensions.Retry')
foreach ($id in $expected) {
    $version = if ($id.StartsWith('MSTest.')) { $mstest } else { $mtp }
    if (!($resolved | Where-Object identity -EQ "$id/$version")) { throw "Unaligned resolved package $id" }
    $localVersion = Package-Version $id
    if ($localVersion -ne $version) { throw "Shipping package version mismatch $id" }
    $packageFile = Join-Path $Shipping "$id.$version.nupkg"
    $hash = [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData([IO.File]::ReadAllBytes($packageFile)))
    $entry = $resolved | Where-Object identity -EQ "$id/$version"
    if ($entry.sha512 -ne $hash) { throw "Resolved archive hash does not match local shipping package: $id" }
}
$exe = "$fixture\bin\Debug\net10.0\AgentOutputBenchmarkFixture.dll"
$env:DOTNET_ROOT = Split-Path $Dotnet
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:CI = 'true'
$env:TF_BUILD = 'true'
$env:AI_AGENT = 'github_copilot_app_agent'
$env:TESTINGPLATFORM_UI_LANGUAGE = 'en-US'
$runs = @()
foreach ($case in @('rows', 'wrapper', 'retry')) {
    $dir = Join-Path $Scratch $case
    New-Item -ItemType Directory -Force $dir | Out-Null
    $env:BENCH_CASE = $case
    $env:BENCH_STATE_DIRECTORY = $dir
    if (Test-Path "$dir\retry.marker") { throw "Use fresh capture output: retry marker already exists at $dir" }
    $env:TESTINGPLATFORM_LOGICAL_RUN_ID = [Guid]::NewGuid().ToString()
    $options = @($exe, '--report-ctrf', '--report-ctrf-filename', 'report.ctrf.json',
        '--report-trx', '--report-trx-filename', 'report.trx', '--results-directory', $dir)
    if ($case -eq 'retry') { $options += @('--retry-failed-tests', '1') }
    Push-Location $dir
    try {
        $clock = [Diagnostics.Stopwatch]::StartNew()
        & $Dotnet @options *> "$dir\terminal.txt"
        $exit = $LASTEXITCODE
        $clock.Stop()
        if ($exit -ne 2) { throw "Expected real test-failure exit 2; got infrastructure/unexpected exit $exit ($dir)" }
        $loaded = Get-Content "$dir\loaded-binaries.json" -Raw | ConvertFrom-Json
        foreach ($binary in $loaded) {
            if (!$binary.StartsWith((Split-Path $exe), [StringComparison]::OrdinalIgnoreCase)) {
                throw "Loaded tested binary is outside the task fixture output: $binary"
            }
        }
        $hashes = @($loaded | ForEach-Object { @{ path = $_; sha256 = (Get-FileHash $_).Hash } })
        $minimalDir = Join-Path $dir 'minimal-run'
        New-Item -ItemType Directory -Force $minimalDir | Out-Null
        $minimalOptions = @($exe, '--output', 'minimal', '--show-test-results', 'failed',
            '--show-stdout', 'failed', '--show-stderr', 'failed',
            '--report-ctrf', '--report-ctrf-filename', 'report.ctrf.json',
            '--results-directory', $minimalDir)
        if ($case -eq 'retry') { $minimalOptions += @('--retry-failed-tests', '1') }
        Push-Location $minimalDir
        try {
            $env:BENCH_STATE_DIRECTORY = $minimalDir
            $minimalClock = [Diagnostics.Stopwatch]::StartNew()
            & $Dotnet @minimalOptions *> "$dir\minimal.txt"
            $minimalExit = $LASTEXITCODE
            $minimalClock.Stop()
            if ($minimalExit -ne 2) { throw "Minimal capture unexpected exit $minimalExit" }
        } finally { Pop-Location }
        $runs += @{
            case = $case; status = 'complete'; exitCode = $exit; elapsedMs = $clock.Elapsed.TotalMilliseconds
            bytes = (Get-Item "$dir\terminal.txt").Length; command = @($Dotnet) + $options
            loadedBinaries = $hashes
            minimalCommand = @($Dotnet) + $minimalOptions; minimalExit = $minimalExit
            minimalElapsedMs = $minimalClock.Elapsed.TotalMilliseconds
        }
    } finally { Pop-Location }
}
@{
    sourceSha = (& git -C "$PSScriptRoot\..\.." rev-parse HEAD)
    sdk = (& $Dotnet --version); mstest = $mstest; mtp = $mtp
    shipping = $Shipping; cache = $env:NUGET_PACKAGES; resolvedPackages = $resolved
    fixture = $exe; runs = $runs; buildExit = $buildExit
    nativeSdkTerminalValidated = $false; agentEnvironment = 'AI_AGENT=github_copilot_app_agent'
} | ConvertTo-Json -Depth 12 | Set-Content "$Scratch\provenance.json" -Encoding utf8
Write-Output "Captured three real packaged MTP/MSTest cases in $Scratch"
