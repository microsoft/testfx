# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT license. See LICENSE file in the project root for full license information.

# Externally visible [Obsolete] APIs in src/ must specify DiagnosticId so consumers can suppress the
# diagnostic individually and, with UrlFormat, follow a link to migration guidance (#10577).
# Sources are evaluated with the preprocessor symbols of the .NET builds (Debug and Release), combined with the
# project-specific symbols (such as WIN_UI) that a file tests in #if/#elif. Down-level branches
# (netstandard2.0/net462/classic UWP) are intentionally ignored: ObsoleteAttribute has no DiagnosticId there.

#Requires -Version 7.4
[CmdletBinding()]
param([switch]$SelfTest)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

Add-Type -Path @(
    (Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll')
    (Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll')
)

$syntaxKind = [Microsoft.CodeAnalysis.CSharp.SyntaxKind]
$baseParseOptions = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion(
    [Microsoft.CodeAnalysis.CSharp.LanguageVersion]::Preview)

# Keep in sync with SupportedNetFrameworks in Directory.Build.props.
$buildConfigurations = foreach ($major in 10, 11) {
    $frameworkSymbols = @('NET', 'NETCOREAPP', "NET$($major)_0", 'NETCOREAPP3_1_OR_GREATER') +
        (5..$major | ForEach-Object { "NET$($_)_0_OR_GREATER" })
    foreach ($configuration in 'Debug', 'Release') {
        [pscustomobject]@{
            Name = "net$major.0 $configuration"
            Symbols = [string[]]($frameworkSymbols + 'TRACE' + $configuration.ToUpperInvariant())
        }
    }
}

# Target framework, configuration, and classic UWP (uap10.0) symbols are never added as project symbols.
$nonProjectSymbolPattern = '^(NET(STANDARD|FRAMEWORK|COREAPP)?[0-9_]*(OR_GREATER)?|NETFX_CORE|CLASSIC_UWP|DEBUG|RELEASE|TRACE)$'

function Get-ParseConfiguration {
    param([string]$Source)

    $projectSymbols = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($Source, $baseParseOptions)
    foreach ($trivia in $tree.GetRoot().DescendantTrivia()) {
        $directive = $trivia.GetStructure()
        if ($directive -is [Microsoft.CodeAnalysis.CSharp.Syntax.ConditionalDirectiveTriviaSyntax]) {
            foreach ($identifier in $directive.Condition.DescendantNodesAndSelf()) {
                if ($identifier -is [Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax] -and
                    $identifier.Identifier.ValueText -cnotmatch $nonProjectSymbolPattern) {
                    $null = $projectSymbols.Add($identifier.Identifier.ValueText)
                }
            }
        }
    }

    # Projects can define several symbols together (e.g. IS_CORE_MTP and IS_MTP_SERVER_MODE_CLIENT), so
    # conjunctions must be covered too. Enumerate every combination for a few symbols; otherwise parse each
    # symbol alone (keeping exclusive #if/#elif branches reachable) and all of them together.
    $symbols = [string[]]@($projectSymbols)
    $symbolSets = [Collections.Generic.List[string[]]]::new()
    if ($symbols.Length -le 4) {
        for ($mask = 0; $mask -lt (1 -shl $symbols.Length); $mask++) {
            $symbolSets.Add([string[]]@(for ($i = 0; $i -lt $symbols.Length; $i++) {
                if ($mask -band (1 -shl $i)) { $symbols[$i] }
            }))
        }
    }
    else {
        $symbolSets.Add([string[]]@())
        foreach ($symbol in $symbols) {
            $symbolSets.Add([string[]]@($symbol))
        }

        $symbolSets.Add($symbols)
    }

    foreach ($symbolSet in $symbolSets) {
        foreach ($build in $buildConfigurations) {
            [pscustomobject]@{
                Name = $symbolSet.Length -eq 0 ? $build.Name : "$($build.Name) + $($symbolSet -join ' + ')"
                ParseOptions = $baseParseOptions.WithPreprocessorSymbols([string[]]($build.Symbols + $symbolSet))
            }
        }
    }
}

function Test-HasModifier {
    param($Modifiers, [Microsoft.CodeAnalysis.CSharp.SyntaxKind]$Kind)

    foreach ($modifier in $Modifiers) {
        if ($modifier.RawKind -eq [int]$Kind) {
            return $true
        }
    }

    return $false
}

function Test-ExternallyVisible {
    param([Microsoft.CodeAnalysis.SyntaxNode]$Owner)

    $node = $Owner
    if ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.AccessorDeclarationSyntax]) {
        if ((Test-HasModifier $node.Modifiers $syntaxKind::PrivateKeyword) -or
            ((Test-HasModifier $node.Modifiers $syntaxKind::InternalKeyword) -and
             -not (Test-HasModifier $node.Modifiers $syntaxKind::ProtectedKeyword))) {
            return $false
        }

        $node = $node.Parent.Parent
    }

    if ($node -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.MemberDeclarationSyntax]) {
        # Local functions, lambdas, parameters, and type parameters are not API surface.
        return $false
    }

    while ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.MemberDeclarationSyntax] -and
           $node -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.BaseNamespaceDeclarationSyntax]) {
        if ($node -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.EnumMemberDeclarationSyntax]) {
            if ($null -ne $node.PSObject.Properties['ExplicitInterfaceSpecifier'] -and $null -ne $node.ExplicitInterfaceSpecifier) {
                return $false
            }

            $modifiers = $node.Modifiers
            $isPublic = Test-HasModifier $modifiers $syntaxKind::PublicKeyword
            $isProtected = (Test-HasModifier $modifiers $syntaxKind::ProtectedKeyword) -and
                -not (Test-HasModifier $modifiers $syntaxKind::PrivateKeyword)
            $hasAccessModifier = $isPublic -or
                (Test-HasModifier $modifiers $syntaxKind::ProtectedKeyword) -or
                (Test-HasModifier $modifiers $syntaxKind::InternalKeyword) -or
                (Test-HasModifier $modifiers $syntaxKind::PrivateKeyword) -or
                (Test-HasModifier $modifiers $syntaxKind::FileKeyword)

            # Interface members default to public. A partial type part may omit its accessibility,
            # which another part declares, so treat it as visible rather than silently skipping it.
            $isDefaultVisible = -not $hasAccessModifier -and (
                $node.Parent -is [Microsoft.CodeAnalysis.CSharp.Syntax.InterfaceDeclarationSyntax] -or
                ($node -is [Microsoft.CodeAnalysis.CSharp.Syntax.BaseTypeDeclarationSyntax] -and
                 (Test-HasModifier $modifiers $syntaxKind::PartialKeyword)))

            if (-not ($isPublic -or $isProtected -or $isDefaultVisible)) {
                return $false
            }
        }

        $node = $node.Parent
    }

    return $true
}

function Get-ObsoleteViolation {
    param([string]$Source)

    $violations = [ordered]@{}
    foreach ($build in (Get-ParseConfiguration $Source)) {
        $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($Source, $build.ParseOptions)
        $lines = $tree.GetText([Threading.CancellationToken]::None).Lines
        foreach ($attribute in $tree.GetRoot().DescendantNodes()) {
            if ($attribute -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.AttributeSyntax]) {
                continue
            }

            $name = $attribute.Name
            if ($name -is [Microsoft.CodeAnalysis.CSharp.Syntax.QualifiedNameSyntax]) {
                $name = $name.Right
            }
            elseif ($name -is [Microsoft.CodeAnalysis.CSharp.Syntax.AliasQualifiedNameSyntax]) {
                $name = $name.Name
            }

            if ($name.Identifier.ValueText -cnotin 'Obsolete', 'ObsoleteAttribute') {
                continue
            }

            $hasDiagnosticId = $false
            foreach ($argument in @($attribute.ArgumentList?.Arguments)) {
                if ($argument.NameEquals?.Name.Identifier.ValueText -ceq 'DiagnosticId') {
                    # null, default, and empty or blank literals provide no usable suppression identifier.
                    $expression = $argument.Expression
                    while ($expression -is [Microsoft.CodeAnalysis.CSharp.Syntax.ParenthesizedExpressionSyntax]) {
                        $expression = $expression.Expression
                    }

                    $hasDiagnosticId = -not (
                        $expression.RawKind -in [int]$syntaxKind::NullLiteralExpression,
                            [int]$syntaxKind::DefaultLiteralExpression, [int]$syntaxKind::DefaultExpression -or
                        ($expression.RawKind -eq [int]$syntaxKind::StringLiteralExpression -and
                         [string]::IsNullOrWhiteSpace($expression.Token.ValueText)))
                }
            }

            $list = $attribute.Parent
            $target = $list.Target?.Identifier.ValueText
            $owner = $list.Parent
            if ($target -ceq 'property' -and $owner -is [Microsoft.CodeAnalysis.CSharp.Syntax.ParameterSyntax] -and
                $owner.Parent.Parent -is [Microsoft.CodeAnalysis.CSharp.Syntax.RecordDeclarationSyntax]) {
                # A positional record parameter's property-targeted attribute applies to its public property.
                $owner = $owner.Parent.Parent
            }

            if ($hasDiagnosticId -or
                $target -in 'assembly', 'module', 'return', 'param', 'typevar' -or
                # On a property or field-like event, field: targets the compiler-generated private backing field.
                ($target -ceq 'field' -and $owner -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax]) -or
                -not (Test-ExternallyVisible $owner)) {
                continue
            }

            $line = $lines.GetLineFromPosition($attribute.SpanStart).LineNumber + 1
            if (-not $violations.Contains("$line")) {
                $violations["$line"] = $build.Name
            }
        }
    }

    foreach ($entry in $violations.GetEnumerator() | Sort-Object { [int]$_.Key }) {
        [pscustomobject]@{ Line = [int]$entry.Key; Build = $entry.Value }
    }
}

if ($SelfTest) {
    $source = @'
public class Visible : System.IDisposable
{
    [Obsolete("Missing.")] public void Missing() { }
    [Obsolete("Has id.", DiagnosticId = "TEST0001")] public void WithId() { }
    [System.Obsolete("Missing.")] protected void ProtectedMissing() { }
    [global::System.ObsoleteAttribute("Missing.")] protected internal int Field;
    [Obsolete("Hidden.")] internal void InternalMember() { }
    [Obsolete("Hidden.")] private protected void PrivateProtectedMember() { }
    [Obsolete("Hidden.")] void ImplicitlyPrivate() { }
    [Obsolete("Hidden.")] void System.IDisposable.Dispose() { }
    public int Property { [Obsolete("Missing.")] get; [Obsolete("Hidden.")] private set; }
#if NET5_0_OR_GREATER
    [Obsolete("Has id.", DiagnosticId = "TEST0002")]
#else
    [Obsolete("Down-level ObsoleteAttribute has no DiagnosticId.")]
#endif
    public void DownLevelOnlyMissing() { }
#if DEBUG
    [Obsolete("Missing in Debug.")]
#endif
    public void DebugOnlyMissing() { }
    public string Text = "[Obsolete(\"Not an attribute.\")] public void InString() { }";
    public void LocalFunctionOwner() { [Obsolete("Hidden.")] void Local() { } }
    public enum Kind { [Obsolete("Missing.")] Member }
    private class Nested { [Obsolete("Hidden.")] public void Missing() { } }
}

internal class Hidden
{
    [Obsolete("Hidden.")] public void Missing() { }
}

public interface IVisible
{
    [Obsolete("Missing.")] void Member();
}

partial class PartialPart
{
    [Obsolete("Missing.")] public void Missing() { }
}

[Obsolete("Missing.")]
public delegate void VisibleDelegate();

public record VisibleRecord([property: Obsolete("Missing.")] int Value, [Obsolete("Hidden.")] int Plain);
internal record HiddenRecord([property: Obsolete("Hidden.")] int Value);
public class PrimaryConstructor([property: Obsolete("Hidden.")] int value);
public record struct VisibleRecordStruct([property: Obsolete("Missing.")] int Value);
public class Outer { private record NestedRecord([property: Obsolete("Hidden.")] int Value); }

public class Fields
{
    [field: Obsolete("Hidden.")] public int AutoProperty { get; set; }
    [field: Obsolete("Hidden.")] public event System.Action FieldLikeEvent;
    [field: Obsolete("Missing.")] public int ExplicitField;
    [Obsolete("Missing.")] public event System.Action VisibleEvent;
}

#if WINDOWS_UWP
public class UwpOnly { [Obsolete("Missing.")] public void Missing() { } }
#elif WIN_UI
public class WinUIOnly { [Obsolete("Missing.")] public void Missing() { } }
#endif
#if CLASSIC_UWP || NETFRAMEWORK
public class DownLevelOnly { [Obsolete("Down-level.")] public void Missing() { } }
#endif
#if FEATURE_A && FEATURE_B
public class Conjunction { [Obsolete("Missing.")] public void Missing() { } }
#endif

public class DiagnosticIdValues
{
    [Obsolete("Null.", DiagnosticId = null)] public void NullId() { }
    [Obsolete("Empty.", DiagnosticId = "")] public void EmptyId() { }
    [Obsolete("Blank.", DiagnosticId = " ")] public void BlankId() { }
    [Obsolete("Default.", DiagnosticId = default)] public void DefaultId() { }
    [Obsolete("Constant.", DiagnosticId = Ids.X)] public void ConstantId() { }
    [Obsolete("Interpolated.", DiagnosticId = $"{Ids.Prefix}0001")] public void InterpolatedId() { }
}
'@

    $expected = '3,5,6,11,19,24,35,40,43,46,49,56,57,61,63,69,74,75,76,77'
    foreach ($newline in @("`n", "`r`n")) {
        $actual = (Get-ObsoleteViolation ($source -replace '\r?\n', $newline)).Line -join ','
        if ($actual -cne $expected) {
            throw "Expected violations on lines $expected, found $actual."
        }
    }

    Write-Host 'Obsolete DiagnosticId self-test passed for LF and CRLF.'
    exit 0
}

$repository = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$paths = (git -C $repository grep -I -l -z -F -e Obsolete -- ':(glob)src/**/*.cs') -join "`n"
if ($LASTEXITCODE -notin 0, 1) {
    throw "git grep failed with exit code $LASTEXITCODE."
}

$violationCount = 0
foreach ($path in $paths.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)) {
    $source = [IO.File]::ReadAllText((Join-Path $repository $path))
    foreach ($violation in (Get-ObsoleteViolation $source)) {
        Write-Host "${path}:$($violation.Line): Externally visible [Obsolete] must specify DiagnosticId (and UrlFormat) in the $($violation.Build) build."
        $violationCount++
    }
}

if ($violationCount -gt 0) {
    Write-Host "Found $violationCount [Obsolete] attribute(s) without DiagnosticId."
    exit 1
}

Write-Host 'All externally visible [Obsolete] attributes specify DiagnosticId.'
exit 0
