param([Parameter(Mandatory)][string] $Report, [switch] $Full)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
[xml]$xml = Get-Content $Report -Raw
$selector = if ($Full) { "//*[local-name()='UnitTestResult']" } else { "//*[local-name()='UnitTestResult' and @outcome='Failed']" }
$results = @($xml.SelectNodes($selector) | ForEach-Object {
    $diagnostic = $_.SelectSingleNode("*[local-name()='Output']/*[local-name()='ErrorInfo']")
    $text = if ($diagnostic) { [string]$diagnostic.InnerText } else { '' }
    $tail = if ($text.Length -gt 2000) { $text.Substring($text.Length - 2000) } else { $text }
    @{
        testId = [string]$_.testId; displayName = [string]$_.testName; outcome = [string]$_.outcome
        executionId = [string]$_.executionId; diagnosticTail = $tail
        omittedPrefixCharacters = [Math]::Max(0, $text.Length - 2000)
        fullDiagnostic = if ($Full) { $text } else { $null }
    }
})
@{
    source = 'TRX parsed with System.Xml'; failures = $results
    identityCaveat = 'TRX testId is not the framework UID; consult records for full module/TFM/UID/row.'
    completenessCaveat = 'A single TRX report does not prove all modules completed or reconcile every retry; consult records.'
} | ConvertTo-Json -Depth 8 -Compress
