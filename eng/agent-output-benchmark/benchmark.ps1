[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Scratch,
    [Parameter(Mandatory)][string] $InstalledVally,
    [Parameter(Mandatory)][string] $NativeCli,
    [ValidateSet('real', 'synthetic')][string] $Mode = 'real',
    [ValidateRange(1, 10)][int] $Runs = 2
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Scratch | Out-Null
$ownedTemp = Join-Path $Scratch 'vally-owned-runtime'
New-Item -ItemType Directory -Force $ownedTemp | Out-Null
$env:TEMP = $ownedTemp
$env:TMP = $ownedTemp
$env:COPILOT_CLI_PATH = $NativeCli
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
node "$PSScriptRoot\self-test.mjs" *> "$Scratch\self-test.log"
if ($LASTEXITCODE -ne 0) { throw 'Projection self-tests failed' }
node "$PSScriptRoot\grader-self-test.mjs" "$Scratch\grader-checks" *> "$Scratch\grader-self-test.log"
if ($LASTEXITCODE -ne 0) { throw 'Exact grader self-tests failed' }
node "$PSScriptRoot\prepare.mjs" $Scratch $Mode $Runs
if ($LASTEXITCODE -ne 0) { throw 'Corpus validation failed' }
$marker = Join-Path $Scratch "result-$([Guid]::NewGuid().ToString('N')).txt"
$command = "node `"$PSScriptRoot\run-local.mjs`" `"$Scratch`" $Mode `"$InstalledVally`" --result-marker `"$marker`""
Set-Content "$Scratch\execution-command.txt" $command
node "$PSScriptRoot\run-local.mjs" $Scratch $Mode $InstalledVally --result-marker $marker *> "$Scratch\benchmark.log"
$trialExit = $LASTEXITCODE
if (!(Test-Path $marker)) { throw 'No result marker produced for this executor invocation' }
$result = (Get-Content $marker -Raw).Trim()
if (!(Test-Path $result -PathType Container)) { throw 'Executor result directory is missing' }
node "$PSScriptRoot\summarize.mjs" $Scratch $Mode $result
if ($LASTEXITCODE -ne 0) { throw 'Result aggregation failed' }
Set-Content "$Scratch\latest-result.txt" $result
exit $trialExit
