# Apache-2.0 modifications: standalone SHA256 validator for the portable locked corpus manifests.
[CmdletBinding()]
param(
    [ValidateSet('all', 'vue', 'hono')]
    [string]$Corpus = 'all',
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [string]$ManifestDir = '',
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$scriptRoot = $PSScriptRoot
$manifestDirectory = if ($ManifestDir) {
    [System.IO.Path]::GetFullPath($ManifestDir)
}
else {
    Join-Path $scriptRoot 'locked-corpus'
}

$expectedCounts = @{
    vue = 125
    hono = 157
}

$expectedTreeDigests = @{
    vue = 'ac5197f7ec0860ef4fd810a1106aea12c2acc1f6d6915a7e6c0bd8eb0977431e'
    hono = '377720eb9180b29f062f0c828c5ab118bce4bbb32bace3005b0a2b7c6b8dfc3c'
}

function Resolve-CorpusRoot {
    param(
        [Parameter(Mandatory = $true)][string]$Label,
        [string]$Explicit,
        [Parameter(Mandatory = $true)][string]$EnvironmentName
    )
    if (-not [string]::IsNullOrWhiteSpace($Explicit)) {
        return [System.IO.Path]::GetFullPath($Explicit)
    }
    $environmentValue = [System.Environment]::GetEnvironmentVariable($EnvironmentName)
    if (-not [string]::IsNullOrWhiteSpace($environmentValue)) {
        return [System.IO.Path]::GetFullPath($environmentValue)
    }
    throw "Root for '$Label' is not configured. Pass -VueRoot/-HonoRoot or set $EnvironmentName."
}

function Get-FileSha256Hex {
    param([Parameter(Mandatory = $true)][string]$Path)
    $stream = [System.IO.File]::OpenRead($Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        return [System.Convert]::ToHexString($sha.ComputeHash($stream)).ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
        $stream.Dispose()
    }
}

function Get-TextSha256Hex {
    param([Parameter(Mandatory = $true)][string]$Text)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [System.Text.UTF8Encoding]::new($false).GetBytes($Text)
        return [System.Convert]::ToHexString($sha.ComputeHash($bytes)).ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }
}

function Read-LockedManifest {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][int]$ExpectedCount
    )
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Locked corpus manifest not found: $Path"
    }

    $entries = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::Ordinal)
    $lines = [System.IO.File]::ReadAllLines($Path, [System.Text.UTF8Encoding]::new($false))
    for ($index = 0; $index -lt $lines.Length; $index++) {
        $line = $lines[$index]
        if ($line -cnotmatch '^([0-9a-f]{64})  (.+)$') {
            throw "Invalid manifest entry at line $($index + 1) in $Path"
        }
        $hash = $Matches[1]
        $relativePath = $Matches[2]
        if ($relativePath.Contains('\') -or
            $relativePath.StartsWith('/') -or
            $relativePath.EndsWith('/') -or
            $relativePath.Contains(':') -or
            $relativePath.Contains('//') -or
            $relativePath -match '(^|/)(\.|\.\.)(/|$)') {
            throw "Invalid relative path at line $($index + 1) in $Path"
        }
        if ($entries.ContainsKey($relativePath)) {
            throw "Duplicate relative path '$relativePath' in $Path"
        }
        $entries.Add($relativePath, $hash)
    }

    if ($entries.Count -ne $ExpectedCount) {
        throw "Manifest $Path contains $($entries.Count) entries; expected $ExpectedCount"
    }

    [string[]]$sortedPaths = $entries.Keys
    [System.Array]::Sort($sortedPaths, [System.StringComparer]::Ordinal)
    $canonical = [System.Text.StringBuilder]::new()
    foreach ($relativePath in $sortedPaths) {
        [void]$canonical.Append($entries[$relativePath]).Append('  ').Append($relativePath).Append("`n")
    }

    return [pscustomobject]@{
        Entries = $entries
        SortedPaths = $sortedPaths
        TreeSha256 = Get-TextSha256Hex -Text $canonical.ToString()
    }
}

function Test-LockedRoot {
    param(
        [Parameter(Mandatory = $true)][string]$Label,
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][int]$ExpectedCount
    )
    if (-not (Test-Path -LiteralPath $Root -PathType Container)) {
        throw "Locked corpus root for '$Label' is not a directory: $Root"
    }

    $manifestPath = Join-Path $manifestDirectory "$Label.sha256"
    $manifest = Read-LockedManifest -Path $manifestPath -ExpectedCount $ExpectedCount
    if ($manifest.TreeSha256 -cne $expectedTreeDigests[$Label]) {
        throw "Locked manifest '$Label' has canonical treeSha256=$($manifest.TreeSha256); expected $($expectedTreeDigests[$Label])"
    }
    $actual = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::Ordinal)
    $stack = [System.Collections.Generic.Stack[string]]::new()
    $stack.Push([System.IO.Path]::GetFullPath($Root))

    while ($stack.Count -gt 0) {
        $directory = $stack.Pop()
        foreach ($file in [System.IO.Directory]::EnumerateFiles($directory)) {
            $extension = [System.IO.Path]::GetExtension($file).ToLowerInvariant()
            if ($extension -notin '.ts', '.tsx', '.mts', '.cts') {
                continue
            }
            $relativePath = [System.IO.Path]::GetRelativePath($Root, $file).Replace('\', '/')
            $actual.Add($relativePath, (Get-FileSha256Hex -Path $file))
        }

        foreach ($child in [System.IO.Directory]::EnumerateDirectories($directory)) {
            $name = [System.IO.Path]::GetFileName($child)
            if ($name.Equals('node_modules', [System.StringComparison]::OrdinalIgnoreCase) -or
                $name.Equals('.git', [System.StringComparison]::OrdinalIgnoreCase)) {
                continue
            }
            $attributes = [System.IO.File]::GetAttributes($child)
            if (($attributes -band [System.IO.FileAttributes]::ReparsePoint) -eq 0) {
                $stack.Push($child)
            }
        }
    }

    $problems = [System.Collections.Generic.List[string]]::new()
    foreach ($relativePath in $manifest.SortedPaths) {
        if (-not $actual.ContainsKey($relativePath)) {
            [void]$problems.Add("MISSING $Label $relativePath")
            continue
        }
        $actualHash = $actual[$relativePath]
        if ($actualHash -cne $manifest.Entries[$relativePath]) {
            [void]$problems.Add("HASH_MISMATCH $Label $relativePath expected=$($manifest.Entries[$relativePath]) actual=$actualHash")
        }
    }

    [string[]]$actualPaths = $actual.Keys
    [System.Array]::Sort($actualPaths, [System.StringComparer]::Ordinal)
    foreach ($relativePath in $actualPaths) {
        if (-not $manifest.Entries.ContainsKey($relativePath)) {
            [void]$problems.Add("EXTRA $Label $relativePath")
        }
    }

    return [pscustomobject]@{
        Label = $Label
        Root = $Root
        ExpectedFiles = $manifest.Entries.Count
        ActualFiles = $actual.Count
        TreeSha256 = $manifest.TreeSha256
        Problems = $problems
    }
}

$exitCode = 0
try {
    if (-not (Test-Path -LiteralPath $manifestDirectory -PathType Container)) {
        throw "Locked corpus manifest directory not found: $manifestDirectory"
    }

    $selected = if ($Corpus -eq 'all') { @('vue', 'hono') } else { @($Corpus) }
    $results = [System.Collections.Generic.List[object]]::new()
    foreach ($label in $selected) {
        if ($label -eq 'vue') {
            $root = Resolve-CorpusRoot -Label 'vue' -Explicit $VueRoot -EnvironmentName 'TSCS_PARSE_CORPUS_VUE_ROOT'
        }
        else {
            $root = Resolve-CorpusRoot -Label 'hono' -Explicit $HonoRoot -EnvironmentName 'TSCS_PARSE_CORPUS_HONO_ROOT'
        }
        [void]$results.Add((Test-LockedRoot -Label $label -Root $root -ExpectedCount $expectedCounts[$label]))
    }

    $failed = $false
    foreach ($result in $results) {
        if ($result.Problems.Count -gt 0) {
            $failed = $true
            foreach ($problem in $result.Problems) {
                Write-Output $problem
            }
        }
        elseif (-not $Quiet) {
            Write-Output "LOCKED_CORPUS_OK label=$($result.Label) files=$($result.ExpectedFiles) treeSha256=$($result.TreeSha256)"
        }
    }
    if ($failed) {
        $exitCode = 1
    }
}
catch {
    [System.Console]::Error.WriteLine('verify-locked-corpus: ' + $_.Exception.Message)
    $exitCode = 2
}

exit $exitCode
