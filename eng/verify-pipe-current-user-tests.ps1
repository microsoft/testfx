# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT license. See LICENSE file in the project root for full license information.

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $TrxPath
)

$ErrorActionPreference = 'Stop'
[xml]$report = Get-Content -LiteralPath $TrxPath -Raw
$results = @($report.SelectNodes('//*[local-name()="UnitTestResult"]'))
$required = @(
    'NamedPipeServer_WithoutAuthorizedIdentities_GrantsOnlyTheCurrentUser',
    'NamedPipeClient_RefusesAPipeOwnedByAnotherIdentity',
    'EnsurePipeIsOwnedBy_AcceptsTheOwnerAndRejectsAnyOtherIdentity',
    'NetStandardAssembly_EnforcesCurrentUserOnlyOnServerAndClient'
)
if ($results.Count -ne $required.Count) {
    throw "Expected exactly $($required.Count) current-user pipe results in $TrxPath, found $($results.Count)."
}
foreach ($name in $required) {
    $result = @($results | Where-Object testName -CEQ $name)
    if ($result.Count -ne 1 -or $result[0].outcome -cne 'Passed') {
        throw "Required pipe test '$name' must execute and pass, not skip. See $TrxPath."
    }
    $definition = $report.SelectSingleNode("//*[local-name()='UnitTest'][@id='$($result[0].testId)']/*[local-name()='TestMethod']")
    if (-not $definition -or $definition.className -cne 'Microsoft.Testing.Platform.UnitTests.NamedPipeServerSecurityTests') {
        throw "Unexpected test identity for '$name' in $TrxPath."
    }
}
$counters = $report.SelectSingleNode('//*[local-name()="Counters"]')
if (-not $counters -or [int]$counters.total -ne $required.Count -or [int]$counters.passed -ne $required.Count) {
    throw "Incomplete current-user pipe test counters in $TrxPath."
}
Write-Host "MTP current-user pipe checks: $($required.Count) passed, 0 skipped. Report: $TrxPath"
