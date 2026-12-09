<#
.SYNOPSIS
Writes a solution filter containing every TestFx.slnx project except the acceptance integration tests.

.DESCRIPTION
The Windows Release CI leg runs the slow acceptance integration tests on separate sharded jobs. The build job
still runs every other test project through `dotnet test --solution`, using this generated filter so that new
projects added to TestFx.slnx are picked up automatically.
#>
[CmdletBinding()]
param(
    [string]$Solution = (Join-Path $PSScriptRoot '..' 'TestFx.slnx'),
    [string]$OutputPath = (Join-Path $PSScriptRoot '..' 'NonAcceptanceTests.slnf')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

[xml]$slnx = Get-Content -LiteralPath $Solution -Raw
$allProjects = @($slnx.SelectNodes('//Project') | ForEach-Object { $_.GetAttribute('Path') })
$projects = @($allProjects | Where-Object { $_ -notmatch '\.Acceptance\.IntegrationTests\.csproj$' } | ForEach-Object { $_ -replace '/', '\' })

$excluded = $allProjects.Count - $projects.Count
if ($excluded -lt 1) {
    throw "No acceptance integration test project was found in '$Solution'."
}

$filter = [ordered]@{
    solution = [ordered]@{
        path     = Split-Path -Leaf $Solution
        projects = $projects
    }
}

$filter | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $OutputPath -Encoding utf8
Write-Host "Wrote '$OutputPath' with $($projects.Count) projects ($excluded acceptance projects excluded)."
