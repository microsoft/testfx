[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Scratch,
    [Parameter(Mandatory)][string] $Shipping,
    [Parameter(Mandatory)][string] $DependencyCache,
    [string] $Dotnet = (Join-Path (Resolve-Path "$PSScriptRoot\..\..") '.dotnet\dotnet.exe')
)
$ErrorActionPreference = 'Stop'
if (Test-Path $Scratch) { throw "Use a fresh comparison directory: $Scratch" }
New-Item -ItemType Directory -Force $Scratch | Out-Null
$Scratch = (Resolve-Path $Scratch).Path
$Shipping = (Resolve-Path $Shipping).Path
$DependencyCache = (Resolve-Path $DependencyCache).Path
$env:DOTNET_ROOT = Split-Path $Dotnet
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
$env:NUGET_PACKAGES = Join-Path $Scratch 'packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:CI = 'true'
$env:TF_BUILD = 'true'
$env:AI_AGENT = 'github_copilot_app_agent'
$env:TESTINGPLATFORM_UI_LANGUAGE = 'en-US'
$env:VSTEST_ARTIFACTS_DIRECTORY = Join-Path $Scratch 'vstest-artifacts'
$env:TEMP = Join-Path $Scratch 'runtime'
$env:TMP = $env:TEMP
New-Item -ItemType Directory -Force $env:VSTEST_ARTIFACTS_DIRECTORY, $env:TEMP | Out-Null
$sdk = (& $Dotnet --version).Trim()
$projects = @{}
foreach ($kind in @('vstest', 'mtp')) {
    $dir = Join-Path $Scratch $kind
    New-Item -ItemType Directory -Force $dir | Out-Null
    Copy-Item "$PSScriptRoot\Fixture.cs" "$dir\Fixture.cs"
    '{"sdk":{"version":"' + $sdk + '","rollForward":"disable"}}' |
        Set-Content "$dir\global.json" -Encoding utf8
    @"
<configuration><packageSources><clear />
<add key="shipping" value="$([Security.SecurityElement]::Escape($Shipping))" />
<add key="dependencies" value="$([Security.SecurityElement]::Escape($DependencyCache))" />
<add key="dotnet-public" value="https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json" />
</packageSources></configuration>
"@ | Set-Content "$dir\NuGet.config" -Encoding utf8
    $specific = if ($kind -eq 'vstest') {
        '<PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />'
    } else {
        '<PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="3.0.0-dev" />'
    }
    $properties = if ($kind -eq 'mtp') { '<OutputType>Exe</OutputType><EnableMSTestRunner>true</EnableMSTestRunner>' } else { '' }
    @"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>
<AssemblyName>AgentOutputBenchmarkFixture</AssemblyName>$properties</PropertyGroup>
<ItemGroup>
<PackageReference Include="MSTest.TestFramework" Version="5.0.0-dev" />
<PackageReference Include="MSTest.TestAdapter" Version="5.0.0-dev" />
$specific
</ItemGroup></Project>
"@ | Set-Content "$dir\Fixture.csproj" -Encoding utf8
    Push-Location $dir
    try {
        & $Dotnet build Fixture.csproj --configfile NuGet.config *> "$dir\build.log"
        $exit = $LASTEXITCODE
        if ($exit -ne 0) { throw "Build/restore failed ($exit): $dir\build.log" }
    } finally { Pop-Location }
    $projects[$kind] = $dir
}
$runs = @()
# Reversed order in the second round reduces fixed producer-order bias.
for ($repeat = 1; $repeat -le 2; $repeat++) {
    $arms = if ($repeat -eq 1) { @('vstest', 'offsets', 'excerpts', 'combined') } else { @('combined', 'excerpts', 'offsets', 'vstest') }
    foreach ($case in @('rows', 'wrapper')) {
        foreach ($arm in $arms) {
            $runDir = Join-Path $Scratch "captures\$repeat\$case\$arm"
            New-Item -ItemType Directory -Force $runDir | Out-Null
            $env:BENCH_CASE = $case
            $env:BENCH_STATE_DIRECTORY = $runDir
            $env:TESTINGPLATFORM_LOGICAL_RUN_ID = [Guid]::NewGuid().ToString()
            $projectDir = if ($arm -eq 'vstest') { $projects.vstest } else { $projects.mtp }
            $args = if ($arm -eq 'vstest') {
                @('test', (Join-Path $projectDir 'Fixture.csproj'), '--no-build')
            } else {
                @((Join-Path $projectDir 'bin\Debug\net10.0\AgentOutputBenchmarkFixture.dll'),
                    '--report-trx', '--report-trx-filename', 'report.trx', '--results-directory', $runDir)
            }
            Push-Location $projectDir
            try {
                $measurement = & node "$PSScriptRoot\capture-process.mjs" "$runDir\terminal.txt" $Dotnet @args |
                    ConvertFrom-Json
                if ($LASTEXITCODE -ne 0) { throw "Process capture failed: $runDir" }
                $exit = $measurement.exitCode
            } finally { Pop-Location }
            $expected = if ($arm -eq 'vstest') { 1 } else { 2 }
            if ($exit -ne $expected) { throw "Unexpected $arm $case exit $exit, expected $expected; inspect $runDir\terminal.txt" }
            if (!(Test-Path "$runDir\loaded-binaries.json")) { throw "No loaded assemblies recorded in $runDir" }
            $loaded = Get-Content "$runDir\loaded-binaries.json" -Raw | ConvertFrom-Json
            $hashes = @($loaded | ForEach-Object { @{ path = $_; sha256 = (Get-FileHash $_).Hash } })
            $runs += @{ repeat = $repeat; case = $case; arm = $arm; exitCode = $exit
                elapsedMs = $measurement.elapsedMs; command = @($Dotnet) + $args
                cwd = $projectDir; bytes = (Get-Item "$runDir\terminal.txt").Length
                loadedBinaries = $hashes; directory = $runDir }
        }
    }
}
$resolved = @{}
foreach ($kind in @('vstest', 'mtp')) {
    $assetsPath = Join-Path $projects[$kind] 'obj\project.assets.json'
    $assets = Get-Content $assetsPath -Raw | ConvertFrom-Json
    $resolved[$kind] = @{ assets = $assetsPath; packageFolders = $assets.packageFolders
        packages = @($assets.libraries.PSObject.Properties | ForEach-Object {
            @{ identity = $_.Name; path = $_.Value.path; sha512 = $_.Value.sha512 }
        }) }
}
@{ sdk = $sdk; sourceSha = (& git -C "$PSScriptRoot\..\.." rev-parse HEAD)
    architecture = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
    os = [Runtime.InteropServices.RuntimeInformation]::OSDescription
    framework = 'net10.0'; mstest = '5.0.0-dev'; mtp = '3.0.0-dev'; testSdk = '17.14.1'
    environment = @{ CI = $env:CI; TF_BUILD = $env:TF_BUILD; AI_AGENT = $env:AI_AGENT
        NUGET_PACKAGES = $env:NUGET_PACKAGES; DOTNET_ROOT = $env:DOTNET_ROOT
        TESTINGPLATFORM_UI_LANGUAGE = $env:TESTINGPLATFORM_UI_LANGUAGE
        VSTEST_ARTIFACTS_DIRECTORY = $env:VSTEST_ARTIFACTS_DIRECTORY; TEMP = $env:TEMP; TMP = $env:TMP }
    resolved = $resolved; runs = $runs } | ConvertTo-Json -Depth 20 |
    Set-Content "$Scratch\provenance.json" -Encoding utf8
Write-Output "Captured $($runs.Count) independent real test runs in $Scratch"
