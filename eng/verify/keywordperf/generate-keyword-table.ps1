#requires -Version 7.0
<#
.SYNOPSIS
Generates or checks the reproducible keyword perfect-hash inventory.

.DESCRIPTION
Reads the keyword map and hash constants from the read-only upstream Go scanner
and emits a canonical TypeScriptCS inventory. With -Check, verifies that the
checked-in C# keyword map and constants match upstream and hash collision-free.
#>
[CmdletBinding()]
param(
    [string]$Upstream = '.reference/TypeScript/tsc/internal',
    [string]$Source = '',
    [string]$OutputPath = '',
    [switch]$Check
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptRoot = [IO.Path]::GetFullPath($PSScriptRoot)
$repoRoot = [IO.Path]::GetFullPath((Join-Path $scriptRoot '../../..'))

function Resolve-KeywordPath {
    param(
        [Parameter(Mandatory)] [string]$Value,
        [Parameter(Mandatory)] [string]$BaseDirectory
    )

    if ([IO.Path]::IsPathRooted($Value)) {
        return [IO.Path]::GetFullPath($Value)
    }
    return [IO.Path]::GetFullPath((Join-Path $BaseDirectory $Value))
}

function Resolve-UpstreamScannerPath {
    param([Parameter(Mandatory)] [string]$Value)

    $candidates = [Collections.Generic.List[string]]::new()
    $resolved = Resolve-KeywordPath -Value $Value -BaseDirectory (Get-Location).ProviderPath
    $candidates.Add($resolved)
    if (-not [IO.Path]::IsPathRooted($Value)) {
        $repoRelative = Resolve-KeywordPath -Value $Value -BaseDirectory $repoRoot
        if (-not $candidates.Contains($repoRelative)) {
            $candidates.Add($repoRelative)
        }
    }

    foreach ($candidate in $candidates) {
        foreach ($directory in @(
                $candidate,
                (Join-Path $candidate 'internal'),
                (Join-Path $candidate 'tsc/internal'))) {
            $scannerPath = Join-Path $directory 'scanner/scanner.go'
            if (Test-Path -LiteralPath $scannerPath -PathType Leaf) {
                return $scannerPath
            }
        }
    }

    throw "Upstream scanner/scanner.go was not found from '$Value'."
}

function Get-KeywordHash {
    param(
        [Parameter(Mandatory)] [byte[]]$Bytes,
        [Parameter(Mandatory)] [uint64]$Multiplier
    )

    if ($Bytes.Length -lt 2) {
        throw 'KeywordHash requires at least two UTF-8 bytes.'
    }
    [uint64]$value = [uint64]$Bytes.Length -bor
        ([uint64]$Bytes[0] -shl 8) -bor
        ([uint64]$Bytes[1] -shl 16) -bor
        ([uint64]$Bytes[$Bytes.Length - 1] -shl 24)
    [uint64]$product = ($value * $Multiplier) -band 0xFFFFFFFFL
    return [int](($product -shr 24) -band 0xFFL)
}

$scannerPath = Resolve-UpstreamScannerPath -Value $Upstream
$goSource = [IO.File]::ReadAllText($scannerPath)

$mapMatch = [regex]::Match(
    $goSource,
    '(?s)var\s+textToKeyword\s*=\s*map\[string\]ast\.Kind\s*\{(?<body>.*?)\n\}')
if (-not $mapMatch.Success) {
    throw "The upstream textToKeyword map was not found in $scannerPath."
}

$entries = [Collections.Generic.List[object]]::new()
foreach ($match in [regex]::Matches($mapMatch.Groups['body'].Value, '"(?<text>[a-z]+)"\s*:\s*ast\.(?<kind>Kind[A-Za-z0-9_]+),')) {
    $entries.Add([pscustomobject]@{
        Text = $match.Groups['text'].Value
        GoKind = $match.Groups['kind'].Value
    })
}
if ($entries.Count -eq 0) {
    throw "No keyword entries were parsed from $scannerPath."
}

$minMatch = [regex]::Match($goSource, '(?m)^\s*minKeywordLength\s*=\s*(?<value>\d+)\s*$')
$maxMatch = [regex]::Match($goSource, '(?m)^\s*maxKeywordLength\s*=\s*(?<value>\d+)\s*$')
$multiplierMatch = [regex]::Match(
    $goSource,
    '(?m)^\s*(?:const\s+)?keywordHashMultiplier\s*=\s*0x(?<value>[0-9A-Fa-f]+)\s*$')
if (-not $minMatch.Success -or -not $maxMatch.Success -or -not $multiplierMatch.Success) {
    throw 'The upstream keyword bounds or hash multiplier were not found.'
}

$minimumLength = [int]$minMatch.Groups['value'].Value
$maximumLength = [int]$maxMatch.Groups['value'].Value
[uint64]$multiplier = [Convert]::ToUInt32($multiplierMatch.Groups['value'].Value, 16)
$encoding = [Text.UTF8Encoding]::new($false, $true)
$slots = [Collections.Generic.HashSet[int]]::new()
$rows = [Collections.Generic.List[object]]::new()
$entriesByText = [Collections.Generic.Dictionary[string, string]]::new([StringComparer]::Ordinal)
foreach ($entry in $entries) {
    if (-not $entriesByText.TryAdd($entry.Text, $entry.GoKind)) {
        throw "Duplicate upstream keyword entry '$($entry.Text)'."
    }
}
$sortedTexts = [string[]]::new($entriesByText.Count)
$entriesByText.Keys.CopyTo($sortedTexts, 0)
[Array]::Sort($sortedTexts, [StringComparer]::Ordinal)
foreach ($text in $sortedTexts) {
    $goKind = $entriesByText[$text]
    $bytes = $encoding.GetBytes($text)
    if ($bytes.Length -lt $minimumLength -or $bytes.Length -gt $maximumLength -or
        $bytes[0] -lt [byte][char]'a' -or $bytes[0] -gt [byte][char]'z') {
        throw "Keyword '$text' is outside the upstream hash bounds."
    }
    if ($text -match '[^a-z]') {
        throw "Keyword '$text' is not ASCII lowercase."
    }
    $slot = Get-KeywordHash -Bytes $bytes -Multiplier $multiplier
    if (-not $slots.Add($slot)) {
        throw "keywordHashMultiplier collides at slot 0x$($slot.ToString('x2'))."
    }
    $rows.Add([pscustomobject]@{
        Text = $text
        GoKind = $goKind
        CSharpKind = $goKind.Substring(4)
        Slot = $slot
    })
}

if ($Check) {
    $sourcePath = if ([string]::IsNullOrWhiteSpace($Source)) {
        Join-Path $repoRoot 'src/TypeScriptCS.Core/Scanner/ScannerKeywords.cs'
    }
    else {
        Resolve-KeywordPath -Value $Source -BaseDirectory (Get-Location).ProviderPath
    }
    if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) {
        throw "C# keyword source was not found: $sourcePath"
    }

    $csharpSource = [IO.File]::ReadAllText($sourcePath)
    $dictionaryMatch = [regex]::Match(
        $csharpSource,
        '(?s)TextToKeyword\s*=\s*new\(StringComparer\.Ordinal\)\s*\{(?<body>.*?)\};')
    if (-not $dictionaryMatch.Success) {
        throw "The C# TextToKeyword dictionary was not found in $sourcePath."
    }

    $actualEntries = [Collections.Generic.Dictionary[string, string]]::new([StringComparer]::Ordinal)
    foreach ($match in [regex]::Matches($dictionaryMatch.Groups['body'].Value, '\["(?<text>[a-z]+)"\]\s*=\s*Kind\.(?<kind>[A-Za-z0-9_]+),')) {
        $text = $match.Groups['text'].Value
        if (-not $actualEntries.TryAdd($text, 'Kind' + $match.Groups['kind'].Value)) {
            throw "Duplicate C# keyword entry '$text'."
        }
    }

    if ($actualEntries.Count -ne $rows.Count) {
        throw "C# keyword count $($actualEntries.Count) differs from upstream $($rows.Count)."
    }
    foreach ($row in $rows) {
        if (-not $actualEntries.ContainsKey($row.Text)) {
            throw "C# keyword map is missing '$($row.Text)'."
        }
        if ($actualEntries[$row.Text] -cne $row.GoKind) {
            throw "C# keyword '$($row.Text)' maps to $($actualEntries[$row.Text]), expected $($row.GoKind)."
        }
    }
    $expectedEntries = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($row in $rows) {
        [void]$expectedEntries.Add($row.Text)
    }
    foreach ($text in $actualEntries.Keys) {
        if (-not $expectedEntries.Contains($text)) {
            throw "C# keyword map contains extra entry '$text'."
        }
    }

    $csharpMin = [regex]::Match($csharpSource, 'MinKeywordLength\s*=\s*(?<value>\d+)\s*;')
    $csharpMax = [regex]::Match($csharpSource, 'MaxKeywordLength\s*=\s*(?<value>\d+)\s*;')
    $csharpMultiplier = [regex]::Match($csharpSource, 'KeywordHashMultiplier\s*=\s*0x(?<value>[0-9A-Fa-f]+)\s*;')
    if (-not $csharpMin.Success -or [int]$csharpMin.Groups['value'].Value -ne $minimumLength) {
        throw "C# MinKeywordLength does not match upstream $minimumLength."
    }
    if (-not $csharpMax.Success -or [int]$csharpMax.Groups['value'].Value -ne $maximumLength) {
        throw "C# MaxKeywordLength does not match upstream $maximumLength."
    }
    if (-not $csharpMultiplier.Success -or
        [Convert]::ToUInt32($csharpMultiplier.Groups['value'].Value, 16) -ne [uint32]$multiplier) {
        throw 'C# KeywordHashMultiplier does not match upstream.'
    }

    Write-Output ("PASS keyword table: {0} entries, {1} slots, multiplier 0x{2:x8}" -f
        $rows.Count, 256, [uint32]$multiplier)
    exit 0
}

$lines = [Collections.Generic.List[string]]::new()
$lines.Add('// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),')
$lines.Add('// tsc/internal/scanner/scanner.go.')
$lines.Add('// Apache-2.0 modifications for TypeScriptCS.')
$lines.Add(('// Generated by eng/verify/keywordperf/generate-keyword-table.ps1: min={0}, max={1}, multiplier=0x{2:x8}' -f
        $minimumLength, $maximumLength, [uint32]$multiplier))
$lines.Add('// Canonical TextToKeyword entries:')
foreach ($row in $rows) {
    $lines.Add(('        ["{0}"] = Kind.{1},' -f $row.Text, $row.CSharpKind))
}
$lines.Add('// Perfect-hash slots:')
foreach ($row in ($rows | Sort-Object -Property Slot)) {
    $lines.Add(('        table[0x{0:x2}] = new KeywordEntry("{1}", Kind.{2});' -f
            $row.Slot, $row.Text, $row.CSharpKind))
}

$output = ($lines -join "`n") + "`n"
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    [Console]::Out.Write($output)
}
else {
    $resolvedOutput = Resolve-KeywordPath -Value $OutputPath -BaseDirectory (Get-Location).ProviderPath
    [IO.File]::WriteAllText($resolvedOutput, $output, [Text.UTF8Encoding]::new($false))
}
