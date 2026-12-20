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

function Get-MaskedSource {
    param([string]$Text)

    return [regex]::Replace($Text, '[^\r\n]', ' ')
}

function Get-CSharpLiteralEnd {
    param(
        [string]$Source,
        [int]$QuoteIndex,
        [bool]$Verbatim,
        [int]$RawQuoteCount
    )

    $index = $QuoteIndex + [Math]::Max(1, $RawQuoteCount)
    while ($index -lt $Source.Length) {
        if ($RawQuoteCount -gt 0) {
            if ($Source[$index] -eq '"') {
                $quoteRun = 0
                while ($index + $quoteRun -lt $Source.Length -and $Source[$index + $quoteRun] -eq '"') {
                    $quoteRun++
                }

                if ($quoteRun -ge $RawQuoteCount) {
                    return $index + $RawQuoteCount
                }

                $index += $quoteRun
                continue
            }
        }
        elseif (-not $Verbatim -and $Source[$index] -eq '\') {
            $index += 2
            continue
        }
        elseif ($Source[$index] -eq '"') {
            if ($Verbatim -and $index + 1 -lt $Source.Length -and $Source[$index + 1] -eq '"') {
                $index += 2
                continue
            }

            return $index + 1
        }

        $index++
    }

    return $Source.Length
}

function Find-CSharpInterpolationEnd {
    param(
        [string]$Source,
        [int]$StartIndex,
        [int]$ClosingBraceCount
    )

    $braceDepth = 0
    $index = $StartIndex
    while ($index -lt $Source.Length) {
        if ($index + 1 -lt $Source.Length -and $Source.Substring($index, 2) -eq '//') {
            $newline = $Source.IndexOfAny([char[]]@("`r", "`n"), $index + 2)
            $index = if ($newline -lt 0) { $Source.Length } else { $newline + 1 }
            continue
        }

        if ($index + 1 -lt $Source.Length -and $Source.Substring($index, 2) -eq '/*') {
            $commentEnd = $Source.IndexOf('*/', $index + 2, [StringComparison]::Ordinal)
            $index = if ($commentEnd -lt 0) { $Source.Length } else { $commentEnd + 2 }
            continue
        }

        if ($Source[$index] -eq '"' -or $Source[$index] -eq "'") {
            $quote = $Source[$index]
            $quoteIndex = $index
            $verbatim = $quote -eq '"' -and $index -gt 0 -and $Source[$index - 1] -eq '@'
            $rawQuoteCount = 0
            if ($quote -eq '"') {
                while ($quoteIndex + $rawQuoteCount -lt $Source.Length -and $Source[$quoteIndex + $rawQuoteCount] -eq '"') {
                    $rawQuoteCount++
                }

                if ($rawQuoteCount -lt 3) {
                    $rawQuoteCount = 0
                }
            }

            if ($quote -eq "'") {
                $index++
                while ($index -lt $Source.Length) {
                    if ($Source[$index] -eq '\') {
                        $index += 2
                        continue
                    }

                    if ($Source[$index] -eq "'") {
                        $index++
                        break
                    }

                    $index++
                }
            }
            else {
                $index = Get-CSharpLiteralEnd -Source $Source -QuoteIndex $quoteIndex -Verbatim $verbatim -RawQuoteCount $rawQuoteCount
            }

            continue
        }

        if ($Source[$index] -eq '{') {
            $braceDepth++
            $index++
            continue
        }

        if ($Source[$index] -eq '}') {
            if ($braceDepth -gt 0) {
                $braceDepth--
                $index++
                continue
            }

            $closingRun = 0
            while ($index + $closingRun -lt $Source.Length -and $Source[$index + $closingRun] -eq '}') {
                $closingRun++
            }

            if ($closingRun -ge $ClosingBraceCount) {
                return $index
            }

            $index += $closingRun
            continue
        }

        $index++
    }

    return $Source.Length
}

function Get-CSharpInterpolatedString {
    param(
        [string]$Source,
        [int]$StartIndex,
        [int]$QuoteIndex,
        [int]$DollarCount,
        [bool]$Verbatim,
        [int]$RawQuoteCount
    )

    $expressions = [Collections.Generic.List[string]]::new()
    $openingBrace = '{' * $DollarCount
    $closingBrace = '}' * $DollarCount
    $index = $QuoteIndex + [Math]::Max(1, $RawQuoteCount)
    while ($index -lt $Source.Length) {
        if ($RawQuoteCount -gt 0) {
            if ($Source[$index] -eq '"') {
                $quoteRun = 0
                while ($index + $quoteRun -lt $Source.Length -and $Source[$index + $quoteRun] -eq '"') {
                    $quoteRun++
                }

                if ($quoteRun -ge $RawQuoteCount) {
                    return [pscustomobject]@{
                        EndIndex = $index + $RawQuoteCount
                        Expressions = $expressions
                    }
                }

                $index += $quoteRun
                continue
            }
        }
        elseif (-not $Verbatim -and $Source[$index] -eq '\') {
            $index += 2
            continue
        }
        elseif ($Source[$index] -eq '"') {
            if ($Verbatim -and $index + 1 -lt $Source.Length -and $Source[$index + 1] -eq '"') {
                $index += 2
                continue
            }

            return [pscustomobject]@{
                EndIndex = $index + 1
                Expressions = $expressions
            }
        }

        if ($index + $openingBrace.Length -le $Source.Length -and $Source.Substring($index, $openingBrace.Length) -ceq $openingBrace) {
            if ($RawQuoteCount -eq 0 -and $DollarCount -eq 1 -and $index + 1 -lt $Source.Length -and $Source[$index + 1] -eq '{') {
                $index += 2
                continue
            }

            $expressionStart = $index + $openingBrace.Length
            $expressionEnd = Find-CSharpInterpolationEnd -Source $Source -StartIndex $expressionStart -ClosingBraceCount $closingBrace.Length
            if ($expressionEnd -ge $Source.Length) {
                return [pscustomobject]@{
                    EndIndex = $Source.Length
                    Expressions = $expressions
                }
            }

            $expressions.Add($Source.Substring($expressionStart, $expressionEnd - $expressionStart))
            $index = $expressionEnd + $closingBrace.Length
            continue
        }

        if ($RawQuoteCount -eq 0 -and $DollarCount -eq 1 -and $Source[$index] -eq '}' -and $index + 1 -lt $Source.Length -and $Source[$index + 1] -eq '}') {
            $index += 2
            continue
        }

        $index++
    }

    return [pscustomobject]@{
        EndIndex = $Source.Length
        Expressions = $expressions
    }
}

function Get-CSharpSourceParts {
    param([string]$Source)

    $commentFreeSource = [Text.StringBuilder]::new($Source.Length)
    $code = [Text.StringBuilder]::new($Source.Length)
    $tokens = [regex]::new(
        '(?s)(?<lineComment>//[^\r\n]*)|(?<blockComment>/\*.*?\*/)|(?<interpolatedStart>\$+@?"|@\$+")|(?<verbatim>@"(?:""|[^"])*")|(?<raw>(?<rawDelimiter>"{3,}).*?\k<rawDelimiter>)|(?<string>"(?:\\[^\r\n]|[^"\\\r\n])*")|(?<character>''(?:\\.|[^''\\])*'')')
    $sourceIndex = 0
    $match = $tokens.Match($Source)
    while ($match.Success) {
        $plainText = $Source.Substring($sourceIndex, $match.Index - $sourceIndex)
        [void]$commentFreeSource.Append($plainText)
        [void]$code.Append($plainText)

        if ($match.Groups['lineComment'].Success -or $match.Groups['blockComment'].Success) {
            $comment = Get-MaskedSource $match.Value
            [void]$commentFreeSource.Append($comment)
            [void]$code.Append($comment)
            $sourceIndex = $match.Index + $match.Length
        }
        elseif ($match.Groups['interpolatedStart'].Success) {
            $startIndex = $match.Index
            $quoteIndex = $match.Index + $match.Length - 1
            $prefix = $match.Value
            $dollarCount = ([regex]::Match($prefix, '\$+')).Length
            $verbatim = $prefix.StartsWith('@', [StringComparison]::Ordinal) -or $prefix.Contains('@')
            $rawQuoteCount = 0
            while ($quoteIndex + $rawQuoteCount -lt $Source.Length -and $Source[$quoteIndex + $rawQuoteCount] -eq '"') {
                $rawQuoteCount++
            }
            if ($rawQuoteCount -lt 3) { $rawQuoteCount = 0 }

            $literal = Get-CSharpInterpolatedString `
                -Source $Source `
                -StartIndex $startIndex `
                -QuoteIndex $quoteIndex `
                -DollarCount $dollarCount `
                -Verbatim $verbatim `
                -RawQuoteCount $rawQuoteCount
            $literalText = $Source.Substring($startIndex, $literal.EndIndex - $startIndex)
            [void]$commentFreeSource.Append($literalText)
            [void]$code.Append(' ')
            foreach ($expression in $literal.Expressions) {
                [void]$code.Append((Get-CSharpSourceParts -Source $expression).Code)
                [void]$code.Append(' ')
            }

            $sourceIndex = $literal.EndIndex
        }
        else {
            [void]$commentFreeSource.Append($match.Value)
            [void]$code.Append((Get-MaskedSource $match.Value))
            $sourceIndex = $match.Index + $match.Length
        }

        $match = $tokens.Match($Source, $sourceIndex)
    }

    $remainder = $Source.Substring($sourceIndex)
    [void]$commentFreeSource.Append($remainder)
    [void]$code.Append($remainder)

    return [pscustomobject]@{
        CommentFreeSource = $commentFreeSource.ToString()
        Code = $code.ToString()
    }
}

function Get-ResourceReferences {
    param(
        [string]$Source,
        [string[]]$ResourceClassNames,
        [ValidateSet('CSharp', 'VisualBasic')]
        [string]$Language = 'CSharp',
        [Collections.IDictionary]$ResourceKeysByClass = @{}
    )

    $references = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    if ($ResourceClassNames.Count -eq 0) {
        return ,$references
    }

    if ($Language -eq 'VisualBasic') {
        $sourceParts = Get-VisualBasicSourceParts -Source $Source
        $classPattern = ($ResourceClassNames | Sort-Object -Unique | ForEach-Object { [regex]::Escape($_) }) -join '|'
        $propertyPattern = [regex]::new(
            '\b(?<class>' + $classPattern + ')\s*\.\s*(?<key>[\p{L}_][\p{L}\p{N}_]*)\b',
            [Text.RegularExpressions.RegexOptions]::IgnoreCase)
        foreach ($match in $propertyPattern.Matches($sourceParts.Code)) {
            $className = $ResourceClassNames | Where-Object { $_ -ieq $match.Groups['class'].Value } | Select-Object -First 1
            $keyName = $match.Groups['key'].Value
            if ($ResourceKeysByClass.Contains($className)) {
                $canonicalKey = $ResourceKeysByClass[$className] | Where-Object { $_ -ieq $keyName } | Select-Object -First 1
                if ($canonicalKey) {
                    $keyName = $canonicalKey
                }
            }

            [void]$references.Add("$className.$keyName")
        }

        $lookupPattern = [regex]::new(
            '\b(?<class>' + $classPattern + ')\s*\.\s*(?:ResourceManager\s*\.\s*GetString|GetResourceString)\s*\(\s*["''](?<key>[\p{L}_][\p{L}\p{N}_]*)["'']',
            [Text.RegularExpressions.RegexOptions]::IgnoreCase)
        foreach ($match in $lookupPattern.Matches($sourceParts.CommentFreeSource)) {
            $className = $ResourceClassNames | Where-Object { $_ -ieq $match.Groups['class'].Value } | Select-Object -First 1
            [void]$references.Add("$className.$($match.Groups['key'].Value)")
        }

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

function Find-VisualBasicInterpolationEnd {
    param(
        [string]$Source,
        [int]$StartIndex
    )

    $braceDepth = 0
    $index = $StartIndex
    while ($index -lt $Source.Length) {
        if ($Source[$index] -eq '"') {
            $index++
            while ($index -lt $Source.Length) {
                if ($Source[$index] -eq '"') {
                    if ($index + 1 -lt $Source.Length -and $Source[$index + 1] -eq '"') {
                        $index += 2
                        continue
                    }

                    $index++
                    break
                }

                $index++
            }

            continue
        }

        if ($Source[$index] -eq '{') {
            $braceDepth++
            $index++
            continue
        }

        if ($Source[$index] -eq '}') {
            if ($braceDepth -gt 0) {
                $braceDepth--
                $index++
                continue
            }

            return $index
        }

        $index++
    }

    return $Source.Length
}

function Get-VisualBasicInterpolatedString {
    param(
        [string]$Source,
        [int]$QuoteIndex
    )

    $expressions = [Collections.Generic.List[string]]::new()
    $index = $QuoteIndex + 1
    while ($index -lt $Source.Length) {
        if ($Source[$index] -eq '"') {
            if ($index + 1 -lt $Source.Length -and $Source[$index + 1] -eq '"') {
                $index += 2
                continue
            }

            return [pscustomobject]@{
                EndIndex = $index + 1
                Expressions = $expressions
            }
        }

        if ($Source[$index] -eq '{') {
            if ($index + 1 -lt $Source.Length -and $Source[$index + 1] -eq '{') {
                $index += 2
                continue
            }

            $expressionStart = $index + 1
            $expressionEnd = Find-VisualBasicInterpolationEnd -Source $Source -StartIndex $expressionStart
            if ($expressionEnd -ge $Source.Length) {
                return [pscustomobject]@{
                    EndIndex = $Source.Length
                    Expressions = $expressions
                }
            }

            $expressions.Add($Source.Substring($expressionStart, $expressionEnd - $expressionStart))
            $index = $expressionEnd + 1
            continue
        }

        if ($Source[$index] -eq '}' -and $index + 1 -lt $Source.Length -and $Source[$index + 1] -eq '}') {
            $index += 2
            continue
        }

        $index++
    }

    return [pscustomobject]@{
        EndIndex = $Source.Length
        Expressions = $expressions
    }
}

function Get-VisualBasicSourceParts {
    param([string]$Source)

    $commentFreeSource = [Text.StringBuilder]::new($Source.Length)
    $code = [Text.StringBuilder]::new($Source.Length)
    $index = 0
    while ($index -lt $Source.Length) {
        if ($Source[$index] -eq '$' -and $index + 1 -lt $Source.Length -and $Source[$index + 1] -eq '"') {
            $startIndex = $index
            $literal = Get-VisualBasicInterpolatedString -Source $Source -QuoteIndex ($index + 1)
            $literalText = $Source.Substring($startIndex, $literal.EndIndex - $startIndex)
            [void]$commentFreeSource.Append($literalText)
            [void]$code.Append(' ')
            foreach ($expression in $literal.Expressions) {
                [void]$code.Append((Get-VisualBasicSourceParts -Source $expression).Code)
                [void]$code.Append(' ')
            }

            $index = $literal.EndIndex
            continue
        }

        if ($Source[$index] -eq '"') {
            $start = $index
            $index++
            while ($index -lt $Source.Length) {
                if ($Source[$index] -eq '"' -and $index + 1 -lt $Source.Length -and $Source[$index + 1] -eq '"') {
                    $index += 2
                    continue
                }

                if ($Source[$index] -eq '"') {
                    $index++
                    break
                }

                $index++
            }

            $literal = $Source.Substring($start, $index - $start)
            [void]$commentFreeSource.Append($literal)
            [void]$code.Append((Get-MaskedSource $literal))
            continue
        }

        if ($Source[$index] -eq "'") {
            $end = $Source.IndexOfAny([char[]]@("`r", "`n"), $index)
            if ($end -lt 0) { $end = $Source.Length }
            $comment = $Source.Substring($index, $end - $index)
            [void]$commentFreeSource.Append((Get-MaskedSource $comment))
            [void]$code.Append((Get-MaskedSource $comment))
            $index = $end
            continue
        }

        [void]$commentFreeSource.Append($Source[$index])
        [void]$code.Append($Source[$index])
        $index++
    }

    return [pscustomobject]@{
        CommentFreeSource = $commentFreeSource.ToString()
        Code = $code.ToString()
    }
}

function Get-VisualBasicNamespaces {
    param([string]$Source)

    $code = (Get-VisualBasicSourceParts -Source $Source).Code
    $namespaces = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($match in [regex]::Matches($code, '(?im)^\s*Namespace\s+(?<name>[\p{L}_][\p{L}\p{N}_.]*)')) {
        [void]$namespaces.Add($match.Groups['name'].Value)
    }

    foreach ($match in [regex]::Matches($code, '(?im)^\s*Imports\s+(?:[\p{L}_][\p{L}\p{N}_]*\s*=\s*)?(?<name>[\p{L}_][\p{L}\p{N}_.]*)')) {
        $name = $match.Groups['name'].Value
        if ($match.Value -match '^\s*Imports\s+[\p{L}_][\p{L}\p{N}_]*\s*=') {
            $parts = $name.Split('.')
            if ($parts.Length -gt 1) {
                $name = $parts[0..($parts.Length - 2)] -join '.'
            }
        }

        [void]$namespaces.Add($name)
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
var verbatimStringMention = @"FrameworkMessages.StringMention";
var rawString = """
FrameworkMessages.RawOnly
""";
var interpolated = $"{FrameworkMessages.Interpolated}";
var quotedInterpolation = $"{(flag ? "," : string.Empty)} {FrameworkMessages.QuotedInterpolation}";
var verbatimPath = @$"C:\"; var liveAfterVerbatim = FrameworkMessages.VerbatimInterpolated;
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
        'RawOnly',
        'Unused',
        'NoExceptionThrown',
        'UTF_FailedToGetExceptionMessage',
        'CommentOnly',
        'BlockComment',
        'StringMention',
        'Interpolated',
        'QuotedInterpolation',
        'VerbatimInterpolated',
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
    $expected = @('Live', 'RawOnly', 'Unused', 'NoExceptionThrown', 'UTF_FailedToGetExceptionMessage', 'CommentOnly', 'BlockComment', 'StringMention')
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

    $visualBasicReferences = Get-ResourceReferences `
        -Source @'
Class Example
    Sub Run()
        Dim live = frameworkmessages.Live
        Dim interpolated = $"{FrameworkMessages.VisualBasicInterpolated}"
        Dim lookup = FrameworkMessages.ResourceManager.GetString("lookup")
        ' FrameworkMessages.CommentOnly
        Dim text = "FrameworkMessages.StringMention"
    End Sub
End Class
'@ `
        -ResourceClassNames @('FrameworkMessages') `
        -Language VisualBasic `
        -ResourceKeysByClass @{ FrameworkMessages = @('Live', 'VisualBasicInterpolated', 'Lookup', 'CommentOnly', 'StringMention', 'Unused') }
    $visualBasicActual = @(Get-UnreferencedResourceKeys `
        -ResourceKeys @('Live', 'VisualBasicInterpolated', 'Lookup', 'CommentOnly', 'StringMention', 'Unused') `
        -References $visualBasicReferences `
        -ResourceClassName 'FrameworkMessages')
    $visualBasicExpected = @('Lookup', 'CommentOnly', 'StringMention', 'Unused')
    if ($visualBasicActual.Count -ne $visualBasicExpected.Count -or (Compare-Object $visualBasicActual $visualBasicExpected -SyncWindow 0)) {
        throw "Expected VB property access to ignore identifier casing while keeping literal lookup keys case-sensitive; found: $($visualBasicActual -join ', ')."
    }

    $visualBasicNamespaces = Get-VisualBasicNamespaces @'
Imports Example.Resources
Namespace Example
' FrameworkMessages.CommentOnly
End Namespace
'@
    if (-not $visualBasicNamespaces.Contains('Example.Resources') -or -not $visualBasicNamespaces.Contains('Example')) {
        throw 'Expected VB namespace declarations and imports to be recognized outside comments.'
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
            Keys = @(Get-ResourceKeys (Join-Path $repository $path))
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
    $isVisualBasic = [IO.Path]::GetExtension($path) -ieq '.vb'
    $sourceNamespaces = if ($isVisualBasic) {
        Get-VisualBasicNamespaces $source
    }
    else {
        Get-CSharpNamespaces $source
    }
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
    $resourceKeysByClass = @{}
    foreach ($catalog in $catalogs) {
        $resourceKeysByClass[$catalog.ClassName] = $catalog.Keys
    }

    $language = if ($isVisualBasic) { 'VisualBasic' } else { 'CSharp' }
    foreach ($reference in (Get-ResourceReferences `
        -Source $source `
        -ResourceClassNames $classNames `
        -Language $language `
        -ResourceKeysByClass $resourceKeysByClass)) {
        $className = $reference.Substring(0, $reference.IndexOf('.'))
        $matchingCatalogs = if ($isVisualBasic) {
            @($catalogs | Where-Object { $_.ClassName -ieq $className })
        }
        else {
            @($catalogs | Where-Object ClassName -ceq $className)
        }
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
