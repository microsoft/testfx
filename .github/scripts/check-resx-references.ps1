# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT license. See LICENSE file in the project root for full license information.

#Requires -Version 7.4
[CmdletBinding()]
param([switch]$SelfTest)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

$designerNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($name in @('Name1', 'Color1', 'Bitmap1', 'Icon1')) {
    [void]$designerNames.Add($name)
}

$resourceReferencePattern = [regex]::new(
    '(?<![\p{L}\p{N}_])(?<key>[\p{L}_][\p{L}\p{N}_]*)(?![\p{L}\p{N}_])')

function Get-ResourceReferences {
    param([string]$Source)

    $references = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($match in $resourceReferencePattern.Matches($Source)) {
        [void]$references.Add($match.Groups['key'].Value)
    }

    return ,$references
}

function Get-UnreferencedResourceKeys {
    param(
        [string[]]$ResourceKeys,
        [Collections.Generic.HashSet[string]]$References
    )

    foreach ($key in $ResourceKeys) {
        if ($designerNames.Contains($key) -or $key.StartsWith('ExitCodeReason', [StringComparison]::Ordinal)) {
            continue
        }

        if (-not $References.Contains($key)) {
            $key
        }
    }
}

function Get-ResourceKeys {
    param([string]$Path)

    $settings = [Xml.XmlReaderSettings]::new()
    $settings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
    $settings.XmlResolver = $null
    $reader = [Xml.XmlReader]::Create($Path, $settings)
    try {
        while ($reader.Read()) {
            if ($reader.NodeType -eq [Xml.XmlNodeType]::Element -and $reader.LocalName -ceq 'data') {
                $name = $reader.GetAttribute('name')
                if ($name) {
                    $name
                }
            }
        }
    }
    finally {
        $reader.Dispose()
    }
}

if ($SelfTest) {
    $references = Get-ResourceReferences @'
var direct = Resources.Direct;
var liveVariant = Resources.Live_WithVariant;
'@
    $actual = @(Get-UnreferencedResourceKeys `
        -ResourceKeys @('Direct', 'Live', 'Live_WithVariant', 'Unused', 'ExitCodeReasonSuccess', 'Name1', 'Color1', 'Bitmap1', 'Icon1') `
        -References $references)
    if ($actual.Count -ne 2 -or $actual[0] -cne 'Live' -or $actual[1] -cne 'Unused') {
        throw "Expected only 'Live' and 'Unused' to be unreferenced, found: $($actual -join ', ')."
    }

    $temporaryFile = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllText($temporaryFile, '<root><data name="Message"><value>Hello</value></data></root>')
        $resourceKeys = @(Get-ResourceKeys $temporaryFile)
        if ($resourceKeys.Count -ne 1 -or $resourceKeys[0] -cne 'Message') {
            throw "Expected the RESX reader to return 'Message', found: $($resourceKeys -join ', ')."
        }
    }
    finally {
        Remove-Item $temporaryFile
    }

    Write-Host 'RESX reference checker self-test passed.'
    exit 0
}

$repository = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$sourcePaths = (git -C $repository ls-files -z --cached --others --exclude-standard -- ':(glob)src/**/*.cs' ':(glob)src/**/*.vb') -join "`n"
if ($LASTEXITCODE -ne 0) {
    throw "git ls-files failed while listing source files with exit code $LASTEXITCODE."
}

$references = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($path in $sourcePaths.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)) {
    $source = [IO.File]::ReadAllText((Join-Path $repository $path))
    foreach ($reference in (Get-ResourceReferences $source)) {
        [void]$references.Add($reference)
    }
}

$resourcePaths = (git -C $repository ls-files -z --cached --others --exclude-standard -- ':(glob)src/**/*.resx') -join "`n"
if ($LASTEXITCODE -ne 0) {
    throw "git ls-files failed while listing RESX files with exit code $LASTEXITCODE."
}

$resources = $resourcePaths.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)
if ($resources.Count -eq 0) {
    throw 'No RESX files were found under src/.'
}

$violations = 0
foreach ($path in $resources) {
    $resourcePath = Join-Path $repository $path
    foreach ($key in (Get-UnreferencedResourceKeys (Get-ResourceKeys $resourcePath) $references)) {
        Write-Host "${path}: Unreferenced RESX key '$key'."
        $violations++
    }
}

if ($violations -gt 0) {
    Write-Host "Found $violations unreferenced RESX key(s)."
    exit 1
}

Write-Host 'No unreferenced RESX keys.'
exit 0
