<#
.SYNOPSIS
Writes a solution filter containing every project of a solution or solution filter except the acceptance integration tests.

.DESCRIPTION
CI runs the slow acceptance integration tests as distributed Helix work items (eng/helix). The Azure Pipelines legs
still run every other test project through `dotnet test --solution`, using this generated filter so that new
projects added to TestFx.slnx or NonWindowsTests.slnf are picked up automatically.
#>
[CmdletBinding()]
param(
    [string]$Solution = (Join-Path $PSScriptRoot '..' 'TestFx.slnx'),
    [string]$OutputPath = (Join-Path $PSScriptRoot '..' 'NonAcceptanceTests.slnf')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$Solution = [IO.Path]::GetFullPath($Solution)

if ([IO.Path]::GetExtension($Solution) -eq '.slnf') {
    $source = Get-Content -LiteralPath $Solution -Raw | ConvertFrom-Json
    $solutionPath = Join-Path (Split-Path -Parent $Solution) $source.solution.path
    $allProjects = @($source.solution.projects)
}
else {
    [xml]$slnx = Get-Content -LiteralPath $Solution -Raw
    $solutionPath = $Solution
    $allProjects = @($slnx.SelectNodes('//Project') | ForEach-Object { $_.GetAttribute('Path') })
}

$projects = @($allProjects | Where-Object { $_ -notmatch '\.Acceptance\.IntegrationTests\.csproj$' } | ForEach-Object { $_ -replace '/', '\' })

$excluded = $allProjects.Count - $projects.Count
if ($excluded -lt 1) {
    throw "No acceptance integration test project was found in '$Solution'."
}

$outputDirectory = Split-Path -Parent ([IO.Path]::GetFullPath($OutputPath))
$filter = [ordered]@{
    solution = [ordered]@{
        path     = [IO.Path]::GetRelativePath($outputDirectory, [IO.Path]::GetFullPath($solutionPath))
        projects = $projects
    }
}

$filter | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $OutputPath -Encoding utf8
Write-Host "Wrote '$OutputPath' with $($projects.Count) projects ($excluded acceptance projects excluded)."