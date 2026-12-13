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
foreach ($kind in @('vstest', 'mtp-direct', 'mtp-sdk')) {
    $dir = Join-Path $Scratch $kind
    New-Item -ItemType Directory -Force $dir | Out-Null
    Copy-Item "$PSScriptRoot\Fixture.cs" "$dir\Fixture.cs"
    $globalJson = if ($kind -eq 'mtp-sdk') {
        '{"sdk":{"version":"' + $sdk + '","rollForward":"disable"},"test":{"runner":"Microsoft.Testing.Platform"}}'
    } else {
        '{"sdk":{"version":"' + $sdk + '","rollForward":"disable"}}'
    }
    $globalJson | Set-Content "$dir\global.json" -Encoding utf8
    @"
<configuration><packageSources><clear />
<add key="shipping" value="$([Security.SecurityElement]::Escape($Shipping))" />
<add key="dependencies" value="$([Security.SecurityElement]::Escape($DependencyCache))" />
<add key="dotnet-public" value="https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json" />
</packageSources></configuration>
"@ | Set-Content "$dir\NuGet.config" -Encoding utf8
    $specific = if ($kind -eq 'vstest') { '<PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />' } else { '' }
    $properties = if ($kind -ne 'vstest') { '<OutputType>Exe</OutputType><EnableMSTestRunner>true</EnableMSTestRunner>' } else { '' }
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
        if ($LASTEXITCODE -ne 0) { throw "Build/restore failed ($LASTEXITCODE): $dir\build.log" }
    } finally { Pop-Location }
    $projects[$kind] = $dir
}
$runs = @()
for ($repeat = 1; $repeat -le 2; $repeat++) {
    $arms = if ($repeat -eq 1) { @('vstest', 'mtp-direct', 'mtp-sdk') } else { @('mtp-sdk', 'mtp-direct', 'vstest') }
    $cases = if ($repeat -eq 1) { @('rows', 'wrapper') } else { @('wrapper', 'rows') }
    foreach ($case in $cases) {
        foreach ($arm in $arms) {
            $runDir = Join-Path $Scratch "captures\$repeat\$case\$arm"
            New-Item -ItemType Directory -Force $runDir | Out-Null
            $env:BENCH_CASE = $case
            $env:BENCH_STATE_DIRECTORY = $runDir
            $env:TESTINGPLATFORM_LOGICAL_RUN_ID = [Guid]::NewGuid().ToString()
            $projectDir = $projects[$arm]
            $commandArgs = @(if ($arm -eq 'mtp-direct') {
                (Join-Path $projectDir 'bin\Debug\net10.0\AgentOutputBenchmarkFixture.dll')
            } else {
                @('test', (Join-Path $projectDir 'Fixture.csproj'), '--no-build')
            })
            Push-Location $projectDir
            try {
                $measurement = & node "$PSScriptRoot\default-capture-process.mjs" "$runDir\stdout.txt" "$runDir\stderr.txt" $Dotnet @commandArgs | ConvertFrom-Json
                if ($LASTEXITCODE -ne 0) { throw "Process capture failed: $runDir" }
            } finally { Pop-Location }
            $loadedPath = "$runDir\loaded-binaries.json"
            $loaded = if (Test-Path $loadedPath) { Get-Content $loadedPath -Raw | ConvertFrom-Json } else { @() }
            $hashes = @($loaded | ForEach-Object { @{ path = $_; sha256 = (Get-FileHash $_).Hash } })
            $runs += @{ repeat = $repeat; case = $case; arm = $arm; exitCode = $measurement.exitCode
                elapsedMs = $measurement.elapsedMs; command = @($Dotnet) + $commandArgs
                environment = @{ BENCH_CASE = $env:BENCH_CASE; BENCH_STATE_DIRECTORY = $env:BENCH_STATE_DIRECTORY
                    TESTINGPLATFORM_LOGICAL_RUN_ID = $env:TESTINGPLATFORM_LOGICAL_RUN_ID }
                cwd = $projectDir; stdoutBytes = (Get-Item "$runDir\stdout.txt").Length
                stderrBytes = (Get-Item "$runDir\stderr.txt").Length
                loadedBinaries = $hashes; directory = $runDir }
        }
    }
}
$resolved = @{}
foreach ($kind in $projects.Keys) {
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
    shipping = $Shipping; dependencyCache = $DependencyCache
    environment = @{ CI = $env:CI; TF_BUILD = $env:TF_BUILD; AI_AGENT = $env:AI_AGENT
        NUGET_PACKAGES = $env:NUGET_PACKAGES; DOTNET_ROOT = $env:DOTNET_ROOT
        TESTINGPLATFORM_UI_LANGUAGE = $env:TESTINGPLATFORM_UI_LANGUAGE
        VSTEST_ARTIFACTS_DIRECTORY = $env:VSTEST_ARTIFACTS_DIRECTORY; TEMP = $env:TEMP; TMP = $env:TMP }
    resolved = $resolved; runs = $runs } | ConvertTo-Json -Depth 20 |
    Set-Content "$Scratch\provenance.json" -Encoding utf8
Write-Output "Captured $($runs.Count) independent default test runs in $Scratch"
