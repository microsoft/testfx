# Keep the Windows --test-modules launchers aligned with test/Directory.Build.targets.
if ($env:TF_BUILD -eq 'true' -and
    $env:TESTINGPLATFORM_AZDO_HISTORY_SOURCE -eq 'analytics' -and
    $env:SYSTEM_PULLREQUEST_ISFORK -ne 'true' -and
    ![string]::IsNullOrWhiteSpace($env:SYSTEM_ACCESSTOKEN) -and
    !$env:SYSTEM_ACCESSTOKEN.StartsWith('$')) {
    '--report-azdo-flaky-history', '1',
    '--report-azdo-slow-test-history', '1',
    '--report-azdo-slow-test-history-min-sample', '10',
    '--report-azdo-slow-test-history-multiplier', '3.0'
}
