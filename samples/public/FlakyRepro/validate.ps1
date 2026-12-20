#requires -Version 7
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT license. See LICENSE file in the project root for full license information.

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
$tempBefore = @(Get-ChildItem ([IO.Path]::GetTempPath()) -Directory -Filter 'flaky-repro-*' -ErrorAction SilentlyContinue).Name

function Assert-Condition([bool] $Condition, [string] $Message) {
    if (-not $Condition) { throw "ASSERTION FAILED: $Message" }
    $script:checks++
}

function Complete-Case([string] $Name, [object[]] $Lines, [int] $Code, [int] $ExpectedExit, [string] $ExpectedText) {
    $Lines | Out-File (Join-Path $EvidenceDirectory "$Name.log") -Encoding utf8
    $text = ($Lines | ForEach-Object { "$_" }) -join "`n"
    Assert-Condition ($Code -eq $ExpectedExit) "$Name exit: expected $ExpectedExit, got $Code"
    if ($ExpectedText) {
        Assert-Condition ($text.Contains($ExpectedText)) "$Name output must contain: $ExpectedText"
    }
    Write-Host "$Name exit=$Code"
    return $text
}

function Invoke-Case([string] $Name, [string[]] $Arguments, [int] $ExpectedExit, [string] $ExpectedText) {
    $lines = & $Executable @Arguments 2>&1
    return Complete-Case $Name $lines $LASTEXITCODE $ExpectedExit $ExpectedText
}

# Runs a command line exactly as printed by the prototype, proving it parses and works.
function Invoke-Printed([string] $Name, [string] $Command, [int] $ExpectedExit, [string] $ExpectedText) {
    $lines = Invoke-Expression "$Command 2>&1"
    return Complete-Case $Name $lines $LASTEXITCODE $ExpectedExit $ExpectedText
}

function Get-Recipe([string] $Directory) {
    $files = @(if (Test-Path $Directory) { Get-ChildItem $Directory -Filter '*.json' })
    Assert-Condition ($files.Count -eq 1) "Exactly one recipe expected in $Directory, found $($files.Count)."
    return $files[0].FullName
}

function Test-CorruptRecipe([string] $Name, [scriptblock] $Mutate, [int] $ExpectedExit, [string] $ExpectedText, [string[]] $Extra = @()) {
    $json = Get-Content $recipePath -Raw | ConvertFrom-Json
    & $Mutate $json
    $path = Join-Path $EvidenceDirectory "$Name.json"
    $json | ConvertTo-Json -Depth 10 | Set-Content $path -Encoding utf8
    $null = Invoke-Case $Name (@('--repro', $path) + $Extra) $ExpectedExit $ExpectedText
}

# --- Capture: one recipe for many failures, none on success ---
$normalDirectory = Join-Path $EvidenceDirectory 'normal'
$normal = Invoke-Case 'normal' @('--output', $normalDirectory) 2 '4 failures recorded'
$recipePath = Get-Recipe $normalDirectory
$recipe = Get-Content $recipePath -Raw | ConvertFrom-Json
Assert-Condition (($recipe.Timeline.Name -join ',') -eq 'A_Innocent,A_Skipped,B_FirstIngredient,C_Polluter,D_SecondIngredient,E_Victim,F_AnotherVictim,G_JointVictim,H_FailsAlone,I_Scripted') 'Timeline must preserve the actual full order.'
Assert-Condition (($recipe.Timeline.Outcome -join ',') -eq 'passed,skipped,passed,passed,passed,failed,failed,failed,failed,passed') 'Outcomes must belong to the correct identities.'
Assert-Condition (($recipe.FailedUids -join ',') -eq (($recipe.Timeline | Where-Object Outcome -eq 'failed').Uid -join ',')) 'Failed UIDs must identify exactly the failed records.'
Assert-Condition ([regex]::Matches($normal, '(?m)^Repro:').Count -eq 1) 'Only one repro line may be printed.'
Assert-Condition ($recipe.Timeline.Where({ -not $_.StartObserved -or $null -eq $_.EndMilliseconds }).Count -eq 0) 'Real host must deliver complete start/end observations.'
Assert-Condition (-not ((Get-Content $recipePath -Raw).Contains('Polluter changed shared state.'))) 'Recipe must not serialize assertion messages.'
$uid = @{}
$recipe.Timeline | ForEach-Object { $uid[$_.Name] = $_.Uid }
$polluter = $uid['C_Polluter']; $victim = $uid['E_Victim']

$successDirectory = Join-Path $EvidenceDirectory 'success'
$null = Invoke-Case 'success' @('--output', $successDirectory, '--filter-uid', $uid['A_Innocent']) 0 'Test run summary: Passed!'
Assert-Condition (-not (Test-Path $successDirectory)) 'A successful run must not create a recipe directory.'

# --filter-uid argument order is a selection, not a schedule: MSTest still runs by name.
$reverseDirectory = Join-Path $EvidenceDirectory 'reverse'
$null = Invoke-Case 'reverse-order-selection' @('--output', $reverseDirectory, '--filter-uid', $victim, $polluter) 2
$reverse = Get-Content (Get-Recipe $reverseDirectory) -Raw | ConvertFrom-Json
Assert-Condition (($reverse.Timeline.Name -join ',') -eq 'C_Polluter,E_Victim') 'Reversed UID arguments must still execute in name order.'

# --- Replay: run the advertised command verbatim ---
$reproLine = ([regex]::Match($normal, '(?m)^Repro: (.+)$')).Groups[1].Value
$null = Invoke-Printed 'replay-printed-command' $reproLine 2 'Replay: the target failed again after the recorded prefix, with identical prefix outcomes.'

# --- Search ---
$search = Invoke-Case 'search' @('--repro', $recipePath, '--find-polluter') 0 "Observed failing pair: $victim fails after $polluter (C_Polluter); 2/2 pair runs failed, 2/2 standalone runs passed."
Assert-Condition ($search.Contains('Search used 8 fresh host processes.')) 'Bisection over 4 executed candidates must use exactly 8 probes.'
Assert-Condition ([regex]::Matches($search, '(?m)^Probe \d+ launched').Count -eq 8) 'Every probe must be a fresh launched process.'
Assert-Condition (-not $search.Contains($uid['A_Skipped'])) 'A skipped test must never be selected as a candidate.'
$pairLine = ([regex]::Match($search, '(?m)^Two-test repro: (.+)$')).Groups[1].Value
$pairDirectory = Join-Path $EvidenceDirectory 'pair-cwd'
$null = New-Item -ItemType Directory $pairDirectory
Push-Location $pairDirectory
try { $null = Invoke-Printed 'pair-printed-command' $pairLine 2 '1 failures recorded' }
finally { Pop-Location }
$pairRecipe = Get-Content (Get-Recipe (Join-Path $pairDirectory 'TestResults')) -Raw | ConvertFrom-Json
Assert-Condition (($pairRecipe.Timeline.Name -join ',') -eq 'C_Polluter,E_Victim') 'The printed two-test command must execute exactly the observed pair.'
Assert-Condition (($pairRecipe.Timeline.Outcome -join ',') -eq 'passed,failed') 'The printed pair must reproduce the victim failure.'

$another = Invoke-Case 'another-victim' @('--repro', $recipePath, '--repro-test', $uid['F_AnotherVictim'], '--find-polluter') 0 "Observed failing pair: $($uid['F_AnotherVictim']) fails after $polluter (C_Polluter)"
Assert-Condition ($another.Contains('Search used 8 fresh host processes.')) 'Second victim search must use exactly 8 probes.'
$null = Invoke-Case 'joint-dependency' @('--repro', $recipePath, '--repro-test', $uid['G_JointVictim'], '--find-polluter') 40 'neither half reproduces'
$null = Invoke-Case 'fails-alone' @('--repro', $recipePath, '--repro-test', $uid['H_FailsAlone'], '--find-polluter') 40 'target fails alone'

# --- Budgets and deadlines ---
$null = Invoke-Case 'run-budget' @('--repro', $recipePath, '--find-polluter', '--max-runs', '1') 42 'Run budget of 1 exhausted'
$watch = [Diagnostics.Stopwatch]::StartNew()
$deadline = Invoke-Case 'deadline-kills-child' @('--repro', $recipePath, '--find-polluter', '--budget-seconds', '10', '--prototype-child-delay-seconds', '60') 42 'Search deadline of 10 seconds reached'
$watch.Stop()
# The independent 30-second per-child cap must not be what stopped the search.
Assert-Condition (-not $deadline.Contains('per-child cap')) 'The overall deadline, not the per-child cap, must stop the search.'
$childPid = [int]([regex]::Match($deadline, 'Probe 1 launched \(pid (\d+)\)').Groups[1].Value)
Assert-Condition ($childPid -gt 0) 'The deadline case must have launched a child before the deadline.'
Assert-Condition ($null -eq (Get-Process -Id $childPid -ErrorAction SilentlyContinue)) 'The deadline must kill the running child process.'
Assert-Condition ($watch.Elapsed.TotalSeconds -lt 45) 'The deadline must stop the search long before the 60-second child delay (generous for slow CI).'

# --- Invalid input ---
$null = Invoke-Case 'bad-budget' @('--repro', $recipePath, '--max-runs', 'abc') 41 '--max-runs must be an integer'
$null = Invoke-Case 'overflow-budget' @('--repro', $recipePath, '--budget-seconds', '999999999999999999999') 41 '--budget-seconds must be an integer'
$null = Invoke-Case 'budget-without-repro' @('--budget-seconds', '5') 41 'Incompatible replay and host options.'
$null = Invoke-Case 'empty-output' @('--output', '') 41 'Missing value for --output'
$null = Invoke-Case 'unknown-target' @('--repro', $recipePath, '--repro-test', 'unknown') 41 'not a recorded failure'
$null = Invoke-Case 'zero-selection' @('--output', (Join-Path $EvidenceDirectory 'zero'), '--filter-uid', 'unknown') 8 'Test run summary: Zero tests ran'
$badPath = Join-Path $EvidenceDirectory 'malformed.json'
'{' | Set-Content $badPath -Encoding utf8
$null = Invoke-Case 'malformed-json' @('--repro', $badPath) 41 'Invalid or unsupported input'
$null = Invoke-Case 'invalid-path' @('--repro', 'bad|name.json') 41 'Invalid characters in path for --repro.'
$null = Invoke-Case 'missing-recipe' @('--repro', (Join-Path $EvidenceDirectory 'missing.json')) 41 'Recipe file not found'

Test-CorruptRecipe 'unsupported-schema' { param($r) $r.SchemaVersion = 2 } 41 'Unsupported recipe schema version 2.'
Test-CorruptRecipe 'wrong-layout' { param($r) $r.ModuleHash = 'wrong' } 41 'different module layout'
Test-CorruptRecipe 'parallel-recipe' { param($r) $r.Parallel = $true } 41 'Unsupported scheduling'
Test-CorruptRecipe 'seeded-recipe' { param($r) $r.Seed = 7 } 41 'Unsupported scheduling'
Test-CorruptRecipe 'random-order' { param($r) $r.Order = 'random' } 41 'Unsupported scheduling'
Test-CorruptRecipe 'missing-parallel' { param($r) $r.PSObject.Properties.Remove('Parallel') } 41 'Parallel'
Test-CorruptRecipe 'incomplete-timeline' { param($r) $r.Timeline[0].StartObserved = $false } 41 'Incomplete timeline entry.'
Test-CorruptRecipe 'dash-uid' { param($r) $r.Timeline[0].Uid = '--output' } 41 'Incomplete timeline entry.'
Test-CorruptRecipe 'negative-start' { param($r) $r.Timeline[0].StartMilliseconds = -1 } 41 'Incomplete timeline entry.'
Test-CorruptRecipe 'end-before-start' { param($r) $r.Timeline[1].EndMilliseconds = $r.Timeline[1].StartMilliseconds - 0.001 } 41 'Incomplete timeline entry.'
Test-CorruptRecipe 'invalid-outcome' { param($r) $r.Timeline[0].Outcome = 'flaky' } 41 'Incomplete timeline entry.'
Test-CorruptRecipe 'empty-timeline' { param($r) $r.Timeline = @(); $r.FailedUids = @() } 41 'Timeline is empty'
Test-CorruptRecipe 'duplicate-uid' { param($r) $r.Timeline[2].Uid = $r.Timeline[0].Uid } 41 'Duplicate test UID'
Test-CorruptRecipe 'failed-uids-mismatch' { param($r) $r.FailedUids = @($r.FailedUids[0]) } 41 'Failed UIDs do not match'
Test-CorruptRecipe 'overlapping-timeline' { param($r) $r.Timeline[1].StartMilliseconds = 0; $r.Timeline[0].EndMilliseconds = $r.Timeline[1].EndMilliseconds } 41 'Overlapping timeline entries'
Test-CorruptRecipe 'error-target' { param($r) ($r.Timeline | Where-Object Uid -eq $victim).Outcome = 'error' } 41 'Only failed-test targets' @('--find-polluter')

# --- Oracle divergence ---
# A recorded-skipped test that actually executes is an order/state divergence: inconclusive, never a verdict.
Test-CorruptRecipe 'skipped-polluter' { param($r) ($r.Timeline | Where-Object Uid -eq $polluter).Outcome = 'skipped'; ($r.Timeline | Where-Object Uid -eq $polluter).StartObserved = $false } 40 'skipped/executed status differs from the recording'
# The child must execute exactly the selection in the selected order; otherwise no verdict.
Test-CorruptRecipe 'swapped-prefix' { param($r) $b = $r.Timeline[2]; $c = $r.Timeline[3]; $u = $b.Uid; $n = $b.Name; $b.Uid = $c.Uid; $b.Name = $c.Name; $c.Uid = $u; $c.Name = $n } 43 'Child execution/order/outcome mismatch'
Test-CorruptRecipe 'unknown-prefix-uid' { param($r) $r.Timeline[0].Uid = [guid]::NewGuid().ToString() } 43 'Child execution/order/outcome mismatch'
# A target UID that now names a different test (same order, also failing) must not count as a replay.
Test-CorruptRecipe 'swapped-target-uid' { param($r) $e = $r.Timeline | Where-Object Uid -eq $uid['E_Victim']; $f = $r.Timeline | Where-Object Uid -eq $uid['F_AnotherVictim']; $e.Uid = $uid['F_AnotherVictim']; $f.Uid = $uid['E_Victim']; $r.FailedUids = @($r.Timeline | Where-Object Outcome -eq 'failed' | ForEach-Object Uid) } 43 'Child execution/order/outcome mismatch' @('--repro-test', $uid['F_AnotherVictim'])
# An unknown target selects zero tests in the standalone probe: the empty child observation is infrastructure, not input.
$unknownTarget = '00000000-0000-0000-0000-0000000000e0'
Test-CorruptRecipe 'unknown-target-uid' { param($r) $old = $uid['E_Victim']; ($r.Timeline | Where-Object Uid -eq $old).Uid = $unknownTarget; $r.FailedUids = @($r.FailedUids | ForEach-Object { if ($_ -eq $old) { $unknownTarget } else { $_ } }) } 43 'Child observation invalid' @('--find-polluter', '--repro-test', $unknownTarget)
# The target fails again but a prefix test behaves differently: report divergence, not reproduction.
Test-CorruptRecipe 'prefix-divergence' { param($r) ($r.Timeline | Where-Object Uid -eq $uid['A_Innocent']).Outcome = 'failed'; $r.FailedUids = @($uid['A_Innocent']) + @($r.FailedUids) } 40 'Replay diverged' @('--repro-test', $victim)
Test-CorruptRecipe 'not-reproduced-replay' { param($r) $r.Timeline = @($r.Timeline | Where-Object { $_.Uid -ne $polluter }) } 40 'Replay did not reproduce'
Test-CorruptRecipe 'not-reproduced-search' { param($r) $r.Timeline = @($r.Timeline | Where-Object { $_.Uid -ne $polluter }) } 40 'executed prefix did not reproduce' @('--find-polluter')

# --- Interleaved controls: deterministic outcome scripts for the I_Scripted test ---
# Each character is consumed by one execution: recording, standalone, executed prefix,
# three bisection probes, then pair / standalone / pair controls.
function Test-ScriptedSearch([string] $Name, [string] $Script, [int] $ExpectedExit, [string] $ExpectedText, [string] $ExpectedRemaining) {
    $scriptPath = Join-Path $EvidenceDirectory "$Name.script"
    Set-Content $scriptPath $Script -NoNewline
    $env:FLAKYREPRO_SCRIPT = $scriptPath
    try {
        $directory = Join-Path $EvidenceDirectory "$Name-recording"
        $null = Invoke-Case "$Name-record" @('--output', $directory) 2 '5 failures recorded'
        $path = Get-Recipe $directory
        $null = Invoke-Case $Name @('--repro', $path, '--repro-test', $uid['I_Scripted'], '--find-polluter') $ExpectedExit $ExpectedText
        Assert-Condition ([IO.File]::ReadAllText($scriptPath) -ceq $ExpectedRemaining) "$Name must consume exactly the expected executions."
    }
    finally {
        Remove-Item Env:FLAKYREPRO_SCRIPT -ErrorAction SilentlyContinue
    }
}

Test-ScriptedSearch 'controls-standalone-fails' 'FPFFFFFF' 40 'interleaved pair/standalone controls disagreed' ''
Test-ScriptedSearch 'controls-first-pair-passes' 'FPFFFFPPF' 40 'interleaved pair/standalone controls disagreed' 'PF'
Test-ScriptedSearch 'controls-second-pair-passes' 'FPFFFFFPP' 40 'interleaved pair/standalone controls disagreed' ''
# Residual risk, demonstrated: a target whose outcomes happen to line up yields a pair verdict
# against an innocent test. 2/2 interleaved samples are evidence, not proof.
Test-ScriptedSearch 'controls-consistent-false-pair' 'FPFFFFFPF' 0 "fails after $($uid['A_Innocent']) (A_Innocent); 2/2 pair runs failed, 2/2 standalone runs passed." ''

# --- Artifact I/O and privacy ---
$blocked = Join-Path $EvidenceDirectory 'blocked-output'
'existing file' | Set-Content $blocked
$null = Invoke-Case 'write-failure' @('--output', $blocked) 2 'Recipe was not saved; preserving test-host exit code:'
foreach ($variable in 'TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS', 'testingplatform_experimental_vstest_runsettings') {
    # PowerShell forwards variables cleared via [Environment] to native children as empty entries; use Env: items.
    Assert-Condition (-not (Test-Path "Env:$variable")) 'Validation must start without ambient runsettings.'
    try {
        Set-Item -Path "Env:$variable" -Value '<RunSettings><RunConfiguration><EnvironmentVariables><PRIVATE>do-not-capture</PRIVATE></EnvironmentVariables></RunConfiguration></RunSettings>'
        $ambient = Invoke-Case "ambient-runsettings-$(if ($variable -ceq $variable.ToUpperInvariant()) { 'upper' } else { 'lower' })" @('--output', (Join-Path $EvidenceDirectory 'ambient')) 41 'Ambient MSTest configuration/runsettings are unsupported'
        Assert-Condition (-not $ambient.Contains('do-not-capture')) 'Ambient runsettings must be rejected without exposing values.'
    }
    finally {
        Remove-Item -Path "Env:$variable" -ErrorAction SilentlyContinue
    }
}

# --- Quoting: printed command works from a path with ASCII and typographic apostrophes ---
$quotedBin = Join-Path $EvidenceDirectory "O$([char]0x2019)Neil 'bin'"
Copy-Item (Split-Path $Executable) $quotedBin -Recurse
$quotedExe = Join-Path $quotedBin (Split-Path $Executable -Leaf)
$quotedNormal = & $quotedExe --output (Join-Path $EvidenceDirectory "O$([char]0x2019)Neil 'out'") 2>&1
$quotedNormal = Complete-Case 'quoted-normal' $quotedNormal $LASTEXITCODE 2 '4 failures recorded'
$quotedLine = ([regex]::Match($quotedNormal, '(?m)^Repro: (.+)$')).Groups[1].Value
$null = Invoke-Printed 'quoted-printed-command' $quotedLine 2 'Replay: the target failed again'

# --- Cleanup ---
$tempAfter = @(Get-ChildItem ([IO.Path]::GetTempPath()) -Directory -Filter 'flaky-repro-*' -ErrorAction SilentlyContinue).Name
Assert-Condition (@($tempAfter | Where-Object { $_ -notin $tempBefore }).Count -eq 0) 'Replay/search must delete every probe directory it created.'
Assert-Condition (@(Get-Process | Where-Object { $_.Path -in $Executable, $quotedExe }).Count -eq 0) 'No prototype process may outlive validation.'
Write-Host "PASS: $script:checks assertions; real host capture, printed-command replay, search, deadline kill and invalid/inconclusive paths."
