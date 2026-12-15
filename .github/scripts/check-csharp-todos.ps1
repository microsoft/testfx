# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT license. See LICENSE file in the project root for full license information.

#Requires -Version 7.4
[CmdletBinding()]
param([switch]$SelfTest)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

Add-Type -Path @(
    (Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll')
    (Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll')
)
$parseOptions = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion(
    [Microsoft.CodeAnalysis.CSharp.LanguageVersion]::Preview)

function Get-LineCommentAt {
    param([Microsoft.CodeAnalysis.SyntaxNode]$Root, [int]$Position)

    $trivia = $Root.FindTrivia($Position, $true)
    while ($trivia.RawKind -eq [Microsoft.CodeAnalysis.CSharp.SyntaxKind]::DisabledTextTrivia) {
        # Reparse inactive branches without requiring the project's preprocessor symbols.
        $Position -= $trivia.SpanStart
        $root = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($trivia.ToString(), $parseOptions).GetRoot()
        $trivia = $root.FindTrivia($Position, $true)
    }

    if ($trivia.RawKind -eq [Microsoft.CodeAnalysis.CSharp.SyntaxKind]::SingleLineCommentTrivia -and $trivia.SpanStart -eq $Position) {
        return $trivia.ToString()
    }
}

function Get-UntrackedTodoLine {
    param([string]$Source)

    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($Source, $parseOptions)
    $root = $tree.GetRoot()
    $lines = $tree.GetText([Threading.CancellationToken]::None).Lines
    foreach ($match in [regex]::Matches($Source, '//[ \t]*TODO\b')) {
        $comment = Get-LineCommentAt $root $match.Index
        if ($comment -and $comment -cnotmatch '^// TODO\(#[1-9][0-9]*\):[ \t]+\S') {
            $lines.GetLineFromPosition($match.Index).LineNumber + 1
        }
    }
}

if ($SelfTest) {
    $source = @'
// TODO(#42): Tracked work.
// TODO: Missing issue.
//TODO(#42): Missing space.
// TODO(#0): Invalid issue number.
// TODO(#42):
var inline = true; // TODO(https://github.com/microsoft/testfx/issues/42): Old link syntax.
var ordinary = "// TODO: This is a string.";
var raw = """
    // TODO: This is fixture text.
    """;
/* // TODO: Not a line comment. */
#if CHECK_DISABLED_BRANCH
// TODO: Still a source comment.
var disabled = "// TODO: Still a string.";
#endif
// Rationale including an example: // TODO: Not a marker at the start of the comment.
// TODOING: Not the marker.
var mixed = "// TODO: This is a string."; // TODO: This is a comment.
'@

    $expected = '2,3,4,5,6,13,18'
    foreach ($newline in @("`n", "`r`n")) {
        $actual = (Get-UntrackedTodoLine ($source -replace '\r?\n', $newline)) -join ','
        if ($actual -cne $expected) {
            throw "Expected violations on lines $expected, found $actual."
        }
    }

    Write-Host 'C# TODO self-test passed for LF and CRLF.'
    exit 0
}

$repository = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$paths = (git -C $repository grep -I -l -z -F -e TODO -- ':(glob)src/**/*.cs' ':(glob)test/**/*.cs') -join "`n"
if ($LASTEXITCODE -notin 0, 1) {
    throw "git grep failed with exit code $LASTEXITCODE."
}

$violations = 0
foreach ($path in $paths.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)) {
    $source = [IO.File]::ReadAllText((Join-Path $repository $path))
    foreach ($line in (Get-UntrackedTodoLine $source)) {
        Write-Host "${path}:${line}: Use // TODO(#1234): description for tracked work."
        $violations++
    }
}

if ($violations -gt 0) {
    Write-Host "Found $violations C# TODO format violation(s)."
    exit 1
}

Write-Host 'No C# TODO format violations.'
exit 0
