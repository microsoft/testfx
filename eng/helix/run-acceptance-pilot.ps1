param(
    [Parameter(Mandatory)]
    [ValidateSet('MSTest.Acceptance.IntegrationTests', 'Microsoft.Testing.Platform.Acceptance.IntegrationTests')]
    [string] $Project
)

$ErrorActionPreference = 'Stop'
$source = Join-Path $env:HELIX_CORRELATION_PAYLOAD 'acceptance'
$repo = Join-Path $env:HELIX_WORKITEM_ROOT 'repo'
if (-not (Test-Path -LiteralPath $source -PathType Container) -or (Test-Path -LiteralPath $repo)) {
    throw 'The acceptance correlation payload is missing or the worker directory is not fresh.'
}

robocopy $source $repo /E /NFL /NDL /NJH /NJS /NP /R:2 /W:2 | Out-Host
if ($LASTEXITCODE -ge 8) {
    throw "Preparing the acceptance worker failed with robocopy exit code $LASTEXITCODE."
}

if (-not (Test-Path -LiteralPath "$repo\.git\HEAD" -PathType Leaf)) {
    throw 'The acceptance payload is missing the staged Git metadata.'
}

# Helix archives files, not empty directories. Source Link needs both directories.
New-Item -ItemType Directory -Force -Path "$repo\.git\objects", "$repo\.git\refs" | Out-Null

$env:DOTNET_ROOT = Join-Path $repo '.dotnet'
$env:DOTNET_ROOT_X64 = $env:DOTNET_ROOT
$env:DOTNET_CLI_HOME = Join-Path $repo '.dotnet-home'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_CONTEXT_VERBOSE = '1'
$dotnet = Join-Path $env:DOTNET_ROOT 'dotnet.exe'

$cases = @{
    'MSTest.Acceptance.IntegrationTests' = 'AnalyzersTests.AnalyzersShouldBeEnabledWhenUsingTestFrameworkPackage'
    'Microsoft.Testing.Platform.Acceptance.IntegrationTests' = 'AnsiOptionTests.ProgramStatus_HelpDoesNotStartATestRunRecord'
}
$case = $cases[$Project]
$expectedName = $case.Split('.')[-1]
$configs = @(Get-ChildItem -LiteralPath "$repo\artifacts\bin\$Project\Release" -Recurse -File -Filter "$Project.runtimeconfig.json")
if ($configs.Count -ne 1) {
    throw "Expected exactly one runtime config for '$Project', found $($configs.Count)."
}
$assembly = Join-Path $configs[0].DirectoryName "$Project.dll"
$trxName = "$Project.trx"
$trxPath = Join-Path $env:HELIX_WORKITEM_UPLOAD_ROOT $trxName

Set-Location -LiteralPath $repo
& $dotnet exec $assembly --filter "FullyQualifiedName=$Project.$case" --minimum-expected-tests 1 `
    --report-trx --report-trx-filename $trxName --results-directory $env:HELIX_WORKITEM_UPLOAD_ROOT
$runnerExit = $LASTEXITCODE
if ($runnerExit -ne 0) {
    exit $runnerExit
}

[xml] $trx = Get-Content -LiteralPath $trxPath -Raw
$results = @($trx.TestRun.Results.UnitTestResult)
if ($results.Count -ne 1 -or $results[0].testName -ne $expectedName -or $results[0].outcome -ne 'Passed') {
    throw "Expected one passed '$expectedName' in '$trxName'."
}
exit 0
