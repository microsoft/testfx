[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Scratch,
    [Parameter(Mandatory)][string] $Defaults,
    [Parameter(Mandatory)][string] $Comparison,
    [string] $Dotnet = (Join-Path (Resolve-Path "$PSScriptRoot\..\..") '.dotnet\dotnet.exe')
)

$ErrorActionPreference = 'Stop'
if (Test-Path $Scratch) { throw "Use a fresh comparison directory: $Scratch" }
$Defaults = (Resolve-Path $Defaults).Path
$Comparison = (Resolve-Path $Comparison).Path
$Dotnet = (Resolve-Path $Dotnet).Path
$priorDefault = Get-Content "$Defaults\provenance.json" -Raw | ConvertFrom-Json
$priorComparison = Get-Content "$Comparison\provenance.json" -Raw | ConvertFrom-Json
if ($priorDefault.sourceSha -ne $priorComparison.sourceSha -or $priorDefault.sdk -ne $priorComparison.sdk) {
    throw 'The previously built default and report captures do not have matching source/SDK provenance.'
}
$defaultProject = Join-Path $Defaults 'mtp-direct'
$reportProject = Join-Path $Comparison 'mtp'
$matchingFiles = @(
    'Fixture.cs'
    'bin\Debug\net10.0\MSTest.TestFramework.dll'
    'bin\Debug\net10.0\MSTest.TestAdapter.dll'
    'bin\Debug\net10.0\Microsoft.Testing.Platform.dll'
)
$hashes = @{}
foreach ($file in $matchingFiles) {
    $a = (Get-FileHash (Join-Path $defaultProject $file)).Hash
    $b = (Get-FileHash (Join-Path $reportProject $file)).Hash
    if ($a -ne $b) { throw "Mismatched fixture or binary: $file" }
    $hashes[$file] = $a
}
New-Item -ItemType Directory -Path $Scratch | Out-Null
$Scratch = (Resolve-Path $Scratch).Path
$env:DOTNET_ROOT = Split-Path $Dotnet
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:CI = 'true'
$env:TF_BUILD = 'true'
$env:AI_AGENT = 'github_copilot_app_agent'
$env:TESTINGPLATFORM_UI_LANGUAGE = 'en-US'
$env:TEMP = Join-Path $Scratch 'runtime'
$env:TMP = $env:TEMP
New-Item -ItemType Directory -Path $env:TEMP | Out-Null

$runs = @()
for ($repeat = 1; $repeat -le 2; $repeat++) {
    $scenarios = if ($repeat -eq 1) { @('mixed', 'short') } else { @('short', 'mixed') }
    $arms = if ($repeat -eq 1) { @('default', 'report') } else { @('report', 'default') }
    foreach ($scenario in $scenarios) {
        foreach ($arm in $arms) {
            $runDir = Join-Path $Scratch "captures\$repeat\$scenario\$arm"
            New-Item -ItemType Directory -Force $runDir | Out-Null
            $project = if ($arm -eq 'default') { $defaultProject } else { $reportProject }
            $dll = Join-Path $project 'bin\Debug\net10.0\AgentOutputBenchmarkFixture.dll'
            $commandArgs = @($dll)
            if ($scenario -eq 'short') {
                $commandArgs += @('--filter', 'FullyQualifiedName=AgentOutputBenchmark.DiagnosticsFixture.RetryThenPass')
            }
            if ($arm -eq 'report') {
                $commandArgs += @('--report-trx', '--report-trx-filename', 'report.trx', '--results-directory', $runDir)
            }
            $env:BENCH_CASE = 'retry'
            $env:BENCH_STATE_DIRECTORY = $runDir
            $env:TESTINGPLATFORM_LOGICAL_RUN_ID = [Guid]::NewGuid().ToString()
            Push-Location $project
            try {
                $measurement = & node "$PSScriptRoot\default-capture-process.mjs" "$runDir\stdout.txt" "$runDir\stderr.txt" $Dotnet @commandArgs | ConvertFrom-Json
                if ($LASTEXITCODE -ne 0) { throw "Process capture failed: $runDir" }
            } finally { Pop-Location }
            $loadedPath = Join-Path $runDir 'loaded-binaries.json'
            $loaded = if (Test-Path $loadedPath) { Get-Content $loadedPath -Raw | ConvertFrom-Json } else { @() }
            $loadedHashes = @($loaded | ForEach-Object { @{ path = $_; sha256 = (Get-FileHash $_).Hash } })
            $runs += @{
                repeat = $repeat; scenario = $scenario; arm = $arm; directory = $runDir
                command = @($Dotnet) + $commandArgs; cwd = $project; exitCode = $measurement.exitCode
                elapsedMs = $measurement.elapsedMs; stdoutBytes = (Get-Item "$runDir\stdout.txt").Length
                stderrBytes = (Get-Item "$runDir\stderr.txt").Length; loadedBinaries = $loadedHashes
                logicalRunId = $env:TESTINGPLATFORM_LOGICAL_RUN_ID
            }
            if ($measurement.exitCode -ne 2 -or $loadedHashes.Count -eq 0) {
                throw "Unexpected execution result for $repeat/$scenario/$arm; inspect $runDir."
            }
            if ($arm -eq 'report' -and !(Test-Path "$runDir\report.trx")) {
                throw "Missing report: $runDir"
            }
            Write-Output "Captured $repeat/$scenario/$arm (exit $($measurement.exitCode))."
        }
    }
}
@{
    sourceSha = $priorDefault.sourceSha; sdk = $priorDefault.sdk; framework = 'net10.0'
    mstest = $priorDefault.mstest; mtp = $priorDefault.mtp; matchingFileHashes = $hashes
    defaults = $Defaults; comparison = $Comparison; runs = $runs
    environment = @{ CI = $env:CI; TF_BUILD = $env:TF_BUILD; AI_AGENT = $env:AI_AGENT
        TESTINGPLATFORM_UI_LANGUAGE = $env:TESTINGPLATFORM_UI_LANGUAGE; BENCH_CASE = 'retry' }
    note = 'The named test is deliberately failed on its first attempt; no retry extension is enabled.'
} | ConvertTo-Json -Depth 20 | Set-Content "$Scratch\extra-captures.json" -Encoding utf8
