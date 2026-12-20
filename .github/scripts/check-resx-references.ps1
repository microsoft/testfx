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

$csharpTokenPattern = [regex]::new(
    '(?s)(?<lineComment>//[^\r\n]*)|(?<blockComment>/\*.*?\*/)|(?<rawInterpolated>\$+""".*?""")|(?<verbatimInterpolated>\$(?:@)"(?:""|[^"])*"|@\$"(?:""|[^"])*")|(?<interpolated>\$"(?:\\[^\r\n]|[^"\\\r\n])*")|(?<raw>""".*?""")|(?<verbatim>@""(?:""|[^"])*"")|(?<string>"(?:\\[^\r\n]|[^"\\\r\n])*")|(?<character>''(?:\\[^\r\n]|[^''\\\r\n])*'')')

function Get-CSharpSourceParts {
    param([string]$Source)

    $commentFreeSource = [regex]::Replace(
        $Source,
        $csharpTokenPattern,
        [Text.RegularExpressions.MatchEvaluator] {
            param($match)

            if ($match.Groups['lineComment'].Success -or $match.Groups['blockComment'].Success) {
                return [regex]::Replace($match.Value, '[^\r\n]', ' ')
            }

            return $match.Value
        })

    $code = [regex]::Replace(
        $commentFreeSource,
        $csharpTokenPattern,
        [Text.RegularExpressions.MatchEvaluator] {
            param($match)

            if ($match.Groups['rawInterpolated'].Success -or $match.Groups['verbatimInterpolated'].Success -or $match.Groups['interpolated'].Success) {
                $literal = $match.Value
                $dollarCount = [regex]::Match($literal, '^\$+').Length
                $openBrace = '{' * $dollarCount
                $closeBrace = '}' * $dollarCount
                $expressionPattern = [regex]::Escape($openBrace) + '(?<expression>[^{}]+)' + [regex]::Escape($closeBrace)
                $expressions = [regex]::Matches($literal, $expressionPattern)
                return (($expressions | ForEach-Object { $_.Groups['expression'].Value }) -join ' ')
            }

            return [regex]::Replace($match.Value, '[^\r\n]', ' ')
        })

    return [pscustomobject]@{
        CommentFreeSource = $commentFreeSource
        Code = $code
    }
}

function Get-ResourceReferences {
    param(
        [string]$Source,
        [string[]]$ResourceClassNames
    )

    $references = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    if ($ResourceClassNames.Count -eq 0) {
        return ,$references
    }

    $sourceParts = Get-CSharpSourceParts -Source $Source
    $commentFreeSource = $sourceParts.CommentFreeSource
    $code = $sourceParts.Code

    $resourceAliases = @{}
    $aliasPattern = [regex]::new(
        '(?m)^\s*(?:global\s+)?using\s+(?<alias>[\p{L}_][\p{L}\p{N}_]*)\s*=\s*(?:global::)?(?<target>[\p{L}_][\p{L}\p{N}_.]*)\s*;')
    foreach ($match in $aliasPattern.Matches($code)) {
        $targetClass = $match.Groups['target'].Value.Split('.')[-1]
        if ($ResourceClassNames -ccontains $targetClass) {
            $resourceAliases[$match.Groups['alias'].Value] = $targetClass
        }
    }

    $classNames = @($ResourceClassNames) + @($resourceAliases.Keys)
    $classPattern = ($classNames | Sort-Object -Unique | ForEach-Object { [regex]::Escape($_) }) -join '|'
    $propertyPattern = [regex]::new(
        '\b(?<class>' + $classPattern + ')\s*\.\s*(?<key>[\p{L}_][\p{L}\p{N}_]*)\b')
    foreach ($match in $propertyPattern.Matches($code)) {
        $className = $match.Groups['class'].Value
        if ($resourceAliases.ContainsKey($className)) {
            $className = $resourceAliases[$className]
        }

        [void]$references.Add("$className.$($match.Groups['key'].Value)")
    }

    $lookupPattern = [regex]::new(
        '\b(?<class>' + $classPattern + ')\s*\.\s*(?:ResourceManager\s*\.\s*GetString|GetResourceString)\s*\(\s*["''](?<key>[\p{L}_][\p{L}\p{N}_]*)["'']')
    foreach ($match in $lookupPattern.Matches($commentFreeSource)) {
        $className = $match.Groups['class'].Value
        if ($resourceAliases.ContainsKey($className)) {
            $className = $resourceAliases[$className]
        }

        [void]$references.Add("$className.$($match.Groups['key'].Value)")
    }

    $classDeclarationPattern = [regex]::new('\b(?:class|struct)\s+(?<class>' + $classPattern + ')\b')
    $declaredResourceClasses = @(
        foreach ($match in $classDeclarationPattern.Matches($code)) {
            $match.Groups['class'].Value
        })
    if ($declaredResourceClasses.Count -gt 0) {
        $localLookupPattern = [regex]::new(
            '(?<![\p{L}\p{N}_.])GetResourceString\s*\(\s*["''](?<key>[\p{L}_][\p{L}\p{N}_]*)["'']')
        foreach ($match in $localLookupPattern.Matches($commentFreeSource)) {
            foreach ($className in $declaredResourceClasses) {
                [void]$references.Add("$className.$($match.Groups['key'].Value)")
            }
        }
    }

    return ,$references
}

function Get-UnreferencedResourceKeys {
    param(
        [string[]]$ResourceKeys,
        [Collections.Generic.HashSet[string]]$References,
        [string]$ResourceClassName
    )

    foreach ($key in $ResourceKeys) {
        if ($designerNames.Contains($key) -or $key.StartsWith('ExitCodeReason', [StringComparison]::Ordinal)) {
            continue
        }

        if (-not $References.Contains("$ResourceClassName.$key")) {
            $key
        }
    }
}

function Get-ProjectDirectory {
    param(
        [string]$Path,
        [string[]]$ProjectDirectories
    )

    $normalizedPath = $Path.Replace('\', '/')
    foreach ($projectDirectory in $ProjectDirectories) {
        if ($normalizedPath.StartsWith("$projectDirectory/", [StringComparison]::Ordinal)) {
            return $projectDirectory
        }
    }

    return $null
}

function Get-ProjectMetadata {
    param(
        [string]$Path,
        [string]$ProjectDirectory
    )

    $document = [Xml.XmlDocument]::new()
    $settings = [Xml.XmlReaderSettings]::new()
    $settings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
    $settings.XmlResolver = $null
    $reader = [Xml.XmlReader]::Create($Path, $settings)
    try {
        $document.Load($reader)
    }
    finally {
        $reader.Dispose()
    }

    $rootNamespaceNode = $document.SelectSingleNode('//*[local-name()="RootNamespace"]')
    $rootNamespace = if ($rootNamespaceNode -and $rootNamespaceNode.InnerText) {
        $rootNamespaceNode.InnerText
    }
    else {
        [IO.Path]::GetFileNameWithoutExtension($Path)
    }

    $globalUsings = @(
        foreach ($usingNode in $document.SelectNodes('//*[local-name()="Using"]')) {
            $include = $usingNode.GetAttribute('Include')
            if ($include) {
                $include = $include.Replace('$(RootNamespace)', $rootNamespace)
                if (-not $include.Contains('$(')) {
                    $include
                }
            }
        })

    return [pscustomobject]@{
        RootNamespace = $rootNamespace
        GlobalUsings = $globalUsings
    }
}

function Get-CSharpNamespaces {
    param([string]$Source)

    $code = (Get-CSharpSourceParts -Source $Source).Code

    $namespaces = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($match in [regex]::Matches($code, '(?m)^\s*namespace\s+(?<name>[\p{L}_][\p{L}\p{N}_.]*)\s*(?:;|\{)')) {
        [void]$namespaces.Add($match.Groups['name'].Value)
    }

    foreach ($match in [regex]::Matches($code, '(?m)^\s*(?:global\s+)?using\s+(?:static\s+)?(?<name>[\p{L}_][\p{L}\p{N}_.]*)\s*;')) {
        [void]$namespaces.Add($match.Groups['name'].Value)
    }

    foreach ($match in [regex]::Matches($code, '(?m)^\s*(?:global\s+)?using\s+[\p{L}_][\p{L}\p{N}_]*\s*=\s*(?:global::)?(?<type>[\p{L}_][\p{L}\p{N}_.]*)\s*;')) {
        $typeParts = $match.Groups['type'].Value.Split('.')
        if ($typeParts.Length -gt 1) {
            [void]$namespaces.Add(($typeParts[0..($typeParts.Length - 2)] -join '.'))
        }
    }

    return ,$namespaces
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
    $references = Get-ResourceReferences -Source @'
// FrameworkMessages.CommentOnly
/*
FrameworkMessages.BlockComment
*/
var unrelated = ThrowsFailureKind.NoExceptionThrown;
var direct = FrameworkMessages.Direct;
var liveVariant = FrameworkMessages.Live_WithVariant;
var stringMention = "FrameworkMessages.StringMention";
var interpolated = $"{FrameworkMessages.Interpolated}";
var lookup = FrameworkMessages.ResourceManager.GetString("Lookup");
using ResourceAlias = Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Resources.Resource;
var otherCatalog = ResourceAlias.UTF_FailedToGetExceptionMessage;
internal static class PlatformResources
{
    internal static string AccessorLookup => GetResourceString("AccessorLookup");
}
'@ -ResourceClassNames @('FrameworkMessages', 'Resource', 'PlatformResources')

    $sourceNamespaces = Get-CSharpNamespaces @'
using ResourceAlias = Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Resources.Resource;
'@
    if (-not $sourceNamespaces.Contains('Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Resources')) {
        throw 'Expected an aliased resource type to contribute its namespace.'
    }

    $frameworkKeys = @(
        'Direct',
        'Live',
        'Live_WithVariant',
        'Unused',
        'NoExceptionThrown',
        'UTF_FailedToGetExceptionMessage',
        'CommentOnly',
        'BlockComment',
        'StringMention',
        'Interpolated',
        'Lookup',
        'ExitCodeReasonSuccess',
        'Name1',
        'Color1',
        'Bitmap1',
        'Icon1')
    $actual = @(Get-UnreferencedResourceKeys `
        -ResourceKeys $frameworkKeys `
        -References $references `
        -ResourceClassName 'FrameworkMessages')
    $expected = @('Live', 'Unused', 'NoExceptionThrown', 'UTF_FailedToGetExceptionMessage', 'CommentOnly', 'BlockComment', 'StringMention')
    if ($actual.Count -ne $expected.Count -or (Compare-Object $actual $expected -SyncWindow 0)) {
        throw "Expected only '$($expected -join "', '")' to be unreferenced, found: $($actual -join ', ')."
    }

    $adapterActual = @(Get-UnreferencedResourceKeys `
        -ResourceKeys @('UTF_FailedToGetExceptionMessage') `
        -References $references `
        -ResourceClassName 'Resource')
    if ($adapterActual.Count -ne 0) {
        throw "Expected Resource.UTF_FailedToGetExceptionMessage to be referenced, found: $($adapterActual -join ', ')."
    }

    $platformActual = @(Get-UnreferencedResourceKeys `
        -ResourceKeys @('AccessorLookup') `
        -References $references `
        -ResourceClassName 'PlatformResources')
    if ($platformActual.Count -ne 0) {
        throw "Expected PlatformResources.AccessorLookup to be referenced, found: $($platformActual -join ', ')."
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

$resourcePaths = $resourcePaths.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)
if ($resourcePaths.Count -eq 0) {
    throw 'No RESX files were found under src/.'
}

$projectPaths = (git -C $repository ls-files -z --cached --others --exclude-standard -- ':(glob)src/**/*.csproj') -join "`n"
if ($LASTEXITCODE -ne 0) {
    throw "git ls-files failed while listing project files with exit code $LASTEXITCODE."
}

$projectDirectories = @(
    $projectPaths.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries) |
        ForEach-Object { (Split-Path $_ -Parent).Replace('\', '/') } |
        Sort-Object { $_.Length } -Descending)
$projectMetadata = @{}
foreach ($projectPath in ($projectPaths.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries))) {
    $projectDirectory = (Split-Path $projectPath -Parent).Replace('\', '/')
    $projectMetadata[$projectDirectory] = Get-ProjectMetadata `
        -Path (Join-Path $repository $projectPath) `
        -ProjectDirectory (Split-Path $projectPath -Parent)
}
$resources = @(
    foreach ($path in $resourcePaths) {
        $projectDirectory = Get-ProjectDirectory -Path $path -ProjectDirectories $projectDirectories
        if (-not $projectDirectory) {
            throw "Could not find an owning project for RESX file '$path'."
        }

        $relativeDirectory = (Split-Path $path -Parent).Replace('\', '/').Substring($projectDirectory.Length).Trim('/')
        $namespaceParts = @($projectMetadata[$projectDirectory].RootNamespace)
        if ($relativeDirectory) {
            $namespaceParts += $relativeDirectory.Split('/')
        }

        [pscustomobject]@{
            Path = $path
            ProjectDirectory = $projectDirectory
            ClassName = [IO.Path]::GetFileNameWithoutExtension($path)
            Namespace = $namespaceParts -join '.'
        }
    })

$duplicateCatalogs = $resources | Group-Object ProjectDirectory, ClassName | Where-Object Count -gt 1
if ($duplicateCatalogs) {
    $duplicates = $duplicateCatalogs | ForEach-Object { $_.Group.Path -join ', ' }
    throw "Multiple RESX files in one project use the same resource class name: $($duplicates -join '; ')."
}

$referencesByCatalog = @{}
foreach ($resource in $resources) {
    $referencesByCatalog[$resource.Path] = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
}

$sourcePaths = $sourcePaths.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)
foreach ($path in $sourcePaths) {
    $projectDirectory = Get-ProjectDirectory -Path $path -ProjectDirectories $projectDirectories
    $source = [IO.File]::ReadAllText((Join-Path $repository $path))
    $sourceNamespaces = Get-CSharpNamespaces $source
    if ($projectDirectory) {
        foreach ($namespace in $projectMetadata[$projectDirectory].GlobalUsings) {
            [void]$sourceNamespaces.Add($namespace)
        }
    }

    $catalogs = @(
        $resources | Where-Object {
            $_.ProjectDirectory -eq $projectDirectory -or $sourceNamespaces.Contains($_.Namespace)
        })
    $classNames = @($catalogs.ClassName | Sort-Object -Unique)
    foreach ($reference in (Get-ResourceReferences -Source $source -ResourceClassNames $classNames)) {
        $className = $reference.Substring(0, $reference.IndexOf('.'))
        $matchingCatalogs = @($catalogs | Where-Object ClassName -ceq $className)
        if ($matchingCatalogs.Count -ne 1) {
            throw "Could not uniquely associate resource reference '$reference' in '$path' with a RESX catalog."
        }

        [void]$referencesByCatalog[$matchingCatalogs[0].Path].Add($reference)
    }
}

$violations = 0
foreach ($resource in $resources) {
    $resourcePath = Join-Path $repository $resource.Path
    foreach ($key in (Get-UnreferencedResourceKeys `
        -ResourceKeys (Get-ResourceKeys $resourcePath) `
        -References $referencesByCatalog[$resource.Path] `
        -ResourceClassName $resource.ClassName)) {
        Write-Host "$($resource.Path): Unreferenced RESX key '$key'."
        $violations++
    }
}

if ($violations -gt 0) {
    Write-Host "Found $violations unreferenced RESX key(s)."
    exit 1
}

Write-Host 'No unreferenced RESX keys.'
exit 0
