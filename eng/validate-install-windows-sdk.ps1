# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT license. See LICENSE file in the project root for full license information.

$ErrorActionPreference = 'Stop'
$WarningPreference = 'SilentlyContinue'

function Test-Path {
    param([string]$Path)
    return $global:SdkInstallerTest.AlreadyInstalled
}

function Invoke-WebRequest {
    [CmdletBinding()]
    param([string]$Method, [string]$Uri, [string]$OutFile, [switch]$UseBasicParsing)

    $global:SdkInstallerTest.Downloads++
    if ($global:SdkInstallerTest.FailureKind -eq 'argument') {
        throw [System.ArgumentException]::new('Invalid download request')
    }
    if ($global:SdkInstallerTest.Downloads -le $global:SdkInstallerTest.DownloadFailures) {
        if ($global:SdkInstallerTest.FailureKind -eq 'web') {
            throw [System.Net.WebException]::new('Simulated connection failure')
        }
        throw [System.IO.IOException]::new('Simulated unexpected EOF')
    }
}

function Start-Process {
    param([Parameter(Position = 0)][string]$FilePath, [switch]$Wait, [string[]]$ArgumentList, [switch]$PassThru)
    $global:SdkInstallerTest.Installs++
    return [pscustomobject]@{ ExitCode = $global:SdkInstallerTest.InstallerExitCode }
}

function Remove-Item {
    param([string]$Path, [switch]$Force)
    $global:SdkInstallerTest.Removals++
}

function Start-Sleep {
    param([int]$Seconds)
    $global:SdkInstallerTest.Sleeps++
}

function Invoke-Installer {
    param([int]$DownloadFailures = 0, [string]$FailureKind = 'io', [bool]$AlreadyInstalled = $false, [int]$InstallerExitCode = 0)
    $global:SdkInstallerTest = @{
        Downloads = 0
        Installs = 0
        Removals = 0
        Sleeps = 0
        DownloadFailures = $DownloadFailures
        FailureKind = $FailureKind
        AlreadyInstalled = $AlreadyInstalled
        InstallerExitCode = $InstallerExitCode
        InstallerError = $null
    }
    try {
        & (Join-Path $PSScriptRoot 'install-windows-sdk.ps1')
    }
    catch {
        $global:SdkInstallerTest.InstallerError = $_.Exception
    }
}

function Assert-Equal {
    param($Expected, $Actual, [string]$Message)
    if ($Expected -ne $Actual) {
        throw "$Message Expected '$Expected', got '$Actual'."
    }
}

function Test-TransientDownloadFailuresAreRetried {
    Invoke-Installer -DownloadFailures 2
    Assert-Equal $null $global:SdkInstallerTest.InstallerError 'A successful retry must not fail.'
    Assert-Equal 3 $global:SdkInstallerTest.Downloads 'The download must be retried.'
    Assert-Equal 2 $global:SdkInstallerTest.Sleeps 'Each retry must be delayed.'
    Assert-Equal 1 $global:SdkInstallerTest.Installs 'The installer must run exactly once.'
    Assert-Equal 1 $global:SdkInstallerTest.Removals 'The downloaded installer must be removed after success.'
}

function Test-ExhaustedDownloadsSurfaceTheError {
    Invoke-Installer -DownloadFailures 3
    Assert-Equal 3 $global:SdkInstallerTest.Downloads 'Downloads must stop after the bounded retry limit.'
    Assert-Equal 0 $global:SdkInstallerTest.Installs 'A failed download must never launch the installer.'
    Assert-Equal 'Simulated unexpected EOF' $global:SdkInstallerTest.InstallerError.Message 'The transport error must remain visible.'
}

function Test-WebRequestFailuresAreRetried {
    Invoke-Installer -DownloadFailures 1 -FailureKind 'web'
    Assert-Equal $null $global:SdkInstallerTest.InstallerError 'A successful retry must not fail.'
    Assert-Equal 2 $global:SdkInstallerTest.Downloads 'A WebException must trigger a retry.'
    Assert-Equal 1 $global:SdkInstallerTest.Installs 'The installer must run exactly once.'
}

function Test-InvalidDownloadIsNotRetried {
    Invoke-Installer -FailureKind 'argument'
    Assert-Equal 1 $global:SdkInstallerTest.Downloads 'A non-transport error must not be retried.'
    Assert-Equal 0 $global:SdkInstallerTest.Installs 'An invalid download must never launch the installer.'
    Assert-Equal 'Invalid download request' $global:SdkInstallerTest.InstallerError.Message 'The original error must remain visible.'
}

function Test-InstalledSdkSkipsTheDownload {
    Invoke-Installer -AlreadyInstalled $true
    Assert-Equal $null $global:SdkInstallerTest.InstallerError 'An installed SDK must not fail.'
    Assert-Equal 0 $global:SdkInstallerTest.Downloads 'An installed SDK must not be downloaded.'
    Assert-Equal 0 $global:SdkInstallerTest.Installs 'An installed SDK must not be installed again.'
}

function Test-InstallerFailuresAreNotRetried {
    Invoke-Installer -InstallerExitCode 7
    Assert-Equal 1 $global:SdkInstallerTest.Downloads 'An installer failure must not trigger another download.'
    Assert-Equal 1 $global:SdkInstallerTest.Installs 'An installer failure must not trigger another installation.'
    Assert-Equal 'Failed to install Windows SDK (Exit code: 7)' $global:SdkInstallerTest.InstallerError.Message 'The installer exit code must remain visible.'
}

$tests = @(
    'Test-TransientDownloadFailuresAreRetried',
    'Test-ExhaustedDownloadsSurfaceTheError',
    'Test-WebRequestFailuresAreRetried',
    'Test-InvalidDownloadIsNotRetried',
    'Test-InstalledSdkSkipsTheDownload',
    'Test-InstallerFailuresAreNotRetried'
)
$failures = 0
foreach ($test in $tests) {
    try {
        & $test
        Write-Host "PASS $test"
    }
    catch {
        $failures++
        Write-Host "FAIL ${test}: $($_.Exception.Message)"
    }
}
if ($failures -ne 0) {
    throw "$failures of $($tests.Count) Windows SDK installer checks failed."
}
Write-Host "$($tests.Count) Windows SDK installer checks passed."
