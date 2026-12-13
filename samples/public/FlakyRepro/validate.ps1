[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Executable,
    [Parameter(Mandatory)][string] $EvidenceDirectory
)

$ErrorActionPreference = 'Stop'
$Executable = (Resolve-Path $Executable).Path
if (Test-Path $EvidenceDirectory) {
    throw 'EvidenceDirectory must be a new task-owned directory.'
}
$EvidenceDirectory = [IO.Path]::GetFullPath($EvidenceDirectory)
$null = New-Item -ItemType Directory -Path $EvidenceDirectory
$script:checks = 0

function Assert-Condition([bool] $Condition, [string] $Message) {
    if (-not $Condition) { throw "ASSERTION FAILED: $Message" }
    $script:checks++
}

function Invoke-Case([string] $Name, [string[]] $Arguments, [int] $ExpectedExit) {
    $lines = & $Executable @Arguments 2>&1
    $code = $LASTEXITCODE
    $lines | Out-File (Join-Path $EvidenceDirectory "$Name.log") -Encoding utf8
    Assert-Condition ($code -eq $ExpectedExit) "$Name exit: expected $ExpectedExit, got $code"
    Write-Host "$Name exit=$code"
    return ($lines -join "`n")
}

$normalDirectory = Join-Path $EvidenceDirectory 'normal'
$normal = Invoke-Case 'normal' @('--output', $normalDirectory) 2
$files = @(if (Test-Path $normalDirectory) { Get-ChildItem $normalDirectory -Filter '*.json' })
Assert-Condition ($files.Count -eq 1) 'Four failures must share exactly one recipe.'
$recipePath = $files[0].FullName
$recipe = Get-Content $recipePath -Raw | ConvertFrom-Json
Assert-Condition ($recipe.Timeline.Count -eq 9) 'Normal timeline must contain every selected test.'
Assert-Condition (($recipe.Timeline.Name -join ',') -eq 'A_Innocent,A_Skipped,B_FirstIngredient,C_Polluter,D_SecondIngredient,E_Victim,F_AnotherVictim,G_JointVictim,H_FailsAlone') 'Timeline must preserve the actual full order.'
Assert-Condition (($recipe.Timeline.Outcome -join ',') -eq 'passed,skipped,passed,passed,passed,failed,failed,failed,failed') 'Outcomes must belong to the correct identities.'
Assert-Condition ($recipe.FailedUids.Count -eq 4) 'All failures must be recorded.'
Assert-Condition (($recipe.FailedUids -join ',') -eq (($recipe.Timeline | Where-Object Outcome -eq 'failed').Uid -join ',')) 'Failed UIDs must identify exactly the failed records.'
Assert-Condition ([regex]::Matches($normal, '(?m)^Repro:').Count -eq 1) 'Only one repro line may be printed.'
Assert-Condition ($recipe.Timeline.Where({ -not $_.StartObserved -or $null -eq $_.EndMilliseconds }).Count -eq 0) 'Real host must deliver complete start/end observations.'
$innocent = ($recipe.Timeline | Where-Object Name -eq 'A_Innocent').Uid
$polluter = ($recipe.Timeline | Where-Object Name -eq 'C_Polluter').Uid
$victim = ($recipe.Timeline | Where-Object Name -eq 'E_Victim').Uid
$another = ($recipe.Timeline | Where-Object Name -eq 'F_AnotherVictim').Uid
$joint = ($recipe.Timeline | Where-Object Name -eq 'G_JointVictim').Uid
$always = ($recipe.Timeline | Where-Object Name -eq 'H_FailsAlone').Uid
$successDirectory = Join-Path $EvidenceDirectory 'success'
$null = Invoke-Case 'success' @('--output', $successDirectory, '--filter-uid', $innocent) 0
Assert-Condition (-not (Test-Path $successDirectory)) 'A successful run must not create a recipe directory.'
$replay = Invoke-Case 'replay' @('--repro', $recipePath) 2
Assert-Condition ($replay.Contains('Replay reproduced the target failure.')) 'Replay must reproduce the recorded target.'
$search = Invoke-Case 'search' @('--repro', $recipePath, '--find-polluter') 0
Assert-Condition ($search.Contains("Confirmed pair: $victim fails after $polluter (C_Polluter).")) 'Search must identify the actual polluter and victim pair.'
Assert-Condition ([regex]::IsMatch($search, "(?m)^Two-test repro: & '.+' --filter-uid $polluter $victim$")) 'Pair command must select exactly polluter and victim.'
Assert-Condition ($search.Contains($Executable)) 'Pair command must name the actual current host binary.'
$pair = Invoke-Case 'confirmed-pair' @('--output', (Join-Path $EvidenceDirectory 'pair'), '--filter-uid', $polluter, $victim) 2
$pairRecipe = Get-Content (Get-ChildItem (Join-Path $EvidenceDirectory 'pair') -Filter '*.json').FullName -Raw | ConvertFrom-Json
Assert-Condition (($pairRecipe.Timeline.Name -join ',') -eq 'C_Polluter,E_Victim') 'The advertised two-test selection must execute exactly the confirmed pair.'
Assert-Condition ([regex]::Matches($search, '(?m)^Probe \d+:').Count -le 32) 'Search must obey its run budget.'
$second = Invoke-Case 'another-victim' @('--repro', $recipePath, '--repro-test', $another, '--find-polluter') 0
Assert-Condition ($second.Contains("Confirmed pair: $another fails after $polluter (C_Polluter).")) 'Other failures must be selectable by UID.'
$interaction = Invoke-Case 'joint-dependency' @('--repro', $recipePath, '--repro-test', $joint, '--find-polluter') 3
Assert-Condition ($interaction.Contains('neither half reproduces')) 'Joint dependency must be inconclusive, not a false polluter.'
$failsAlone = Invoke-Case 'fails-alone' @('--repro', $recipePath, '--repro-test', $always, '--find-polluter') 3
Assert-Condition ($failsAlone.Contains('target fails alone')) 'An always-failing target must not be blamed on a polluter.'
$budget = Invoke-Case 'run-budget' @('--repro', $recipePath, '--find-polluter', '--max-runs', '1') 3
Assert-Condition ($budget.Contains('Run budget exhausted')) 'Exhausted budget must be explicit.'
$null = Invoke-Case 'time-budget' @('--repro', $recipePath, '--find-polluter', '--budget-seconds', '1') 3
Assert-Condition (@(Get-Process | Where-Object { $_.Path -eq $Executable }).Count -eq 0) 'Deadline must not leave the prototype child process running.'
$null = Invoke-Case 'bad-budget' @('--max-runs', 'abc') 3
$null = Invoke-Case 'overflow-budget' @('--budget-seconds', '999999999999999999999') 3
$null = Invoke-Case 'unknown-target' @('--repro', $recipePath, '--repro-test', 'unknown') 3
$null = Invoke-Case 'zero-selection' @('--output', (Join-Path $EvidenceDirectory 'zero'), '--filter-uid', 'unknown') 8

$badPath = Join-Path $EvidenceDirectory 'bad.json'
'{' | Set-Content $badPath -Encoding utf8
$null = Invoke-Case 'malformed-json' @('--repro', $badPath) 3
$recipe.SchemaVersion = 2
$recipe | ConvertTo-Json -Depth 10 | Set-Content $badPath -Encoding utf8
$null = Invoke-Case 'unsupported-schema' @('--repro', $badPath) 3
$recipe.SchemaVersion = 1
$recipe.ModuleHash = 'wrong'
$recipe | ConvertTo-Json -Depth 10 | Set-Content $badPath -Encoding utf8
$null = Invoke-Case 'wrong-layout' @('--repro', $badPath) 3
$recipe = Get-Content $recipePath -Raw | ConvertFrom-Json
$recipe.Parallel = $true
$recipe | ConvertTo-Json -Depth 10 | Set-Content $badPath -Encoding utf8
$null = Invoke-Case 'parallel-recipe' @('--repro', $badPath) 3
$recipe = Get-Content $recipePath -Raw | ConvertFrom-Json
$recipe.Timeline[0].StartObserved = $false
$recipe | ConvertTo-Json -Depth 10 | Set-Content $badPath -Encoding utf8
$null = Invoke-Case 'incomplete-timeline' @('--repro', $badPath) 3
$recipe = Get-Content $recipePath -Raw | ConvertFrom-Json
($recipe.Timeline | Where-Object Uid -eq $victim).Outcome = 'error'
$recipe | ConvertTo-Json -Depth 10 | Set-Content $badPath -Encoding utf8
$null = Invoke-Case 'error-target' @('--repro', $badPath, '--find-polluter') 3
$recipe = Get-Content $recipePath -Raw | ConvertFrom-Json
$recipe.Timeline = @($recipe.Timeline | Where-Object { $_.Uid -ne $polluter })
$recipe | ConvertTo-Json -Depth 10 | Set-Content $badPath -Encoding utf8
$notReproduced = Invoke-Case 'not-reproduced' @('--repro', $badPath, '--find-polluter') 3
Assert-Condition ($notReproduced.Contains('recorded prefix did not reproduce')) 'A passing prefix must be reported as non-reproduction.'
$recipe = Get-Content $recipePath -Raw | ConvertFrom-Json
$recipe.Timeline = @($recipe.Timeline | Where-Object { $_.Uid -eq $innocent })
$recipe.Timeline[0].Outcome = 'failed'
$recipe.FailedUids = @($innocent)
$recipe | ConvertTo-Json -Depth 10 | Set-Content $badPath -Encoding utf8
$alone = Invoke-Case 'passes-with-prefix' @('--repro', $badPath, '--find-polluter') 3
Assert-Condition ($alone.Contains('recorded prefix did not reproduce')) 'Fabricated failure must not create a polluter verdict.'

$blocked = Join-Path $EvidenceDirectory 'blocked-output'
'existing file' | Set-Content $blocked
$warning = Invoke-Case 'write-failure' @('--output', $blocked) 2
Assert-Condition ($warning.Contains('Recipe was not saved; preserving test-host exit code:')) 'Recipe I/O failure must warn without masking test failure.'
Assert-Condition (-not ((Get-Content $recipePath -Raw).Contains('Polluter changed shared state.'))) 'Recipe must not serialize assertion messages.'
$oldRunsettings = [Environment]::GetEnvironmentVariable('TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS')
try {
    $env:TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS = '<RunSettings><RunConfiguration><EnvironmentVariables><PRIVATE>do-not-capture</PRIVATE></EnvironmentVariables></RunConfiguration></RunSettings>'
    $ambient = Invoke-Case 'ambient-runsettings' @('--output', (Join-Path $EvidenceDirectory 'ambient')) 3
    Assert-Condition (-not $ambient.Contains('do-not-capture')) 'Ambient runsettings must be rejected without exposing values.'
}
finally {
    [Environment]::SetEnvironmentVariable('TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS', $oldRunsettings)
}
Write-Host "PASS: $script:checks assertions; real host capture, replay, search and invalid/inconclusive paths."
