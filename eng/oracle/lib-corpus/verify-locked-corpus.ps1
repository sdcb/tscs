# Apache-2.0 modifications: standalone SHA256 validator for the complete
# 116-file upstream bundled declaration corpus.
[CmdletBinding()]
param(
    [string]$Root = '',
    [string]$Manifest = '',
    [switch]$Quiet
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptRoot = $PSScriptRoot
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $scriptRoot '../../..'))
$expectedFileCount = 116
$expectedByteLength = [long]3870211
$expectedTreeSha256 = 'eb3cac25a861d4eb10c345efd556e60c341832eb006636db42b0b73c8618c96b'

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

function Get-BytesSha256Hex {
    param([Parameter(Mandatory = $true)][byte[]]$Bytes)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        return [System.Convert]::ToHexString($sha.ComputeHash($Bytes)).ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }
}

function Read-LockedManifest {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Locked bundled-libs manifest not found: $Path"
    }

    $entries = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::Ordinal)
    $lines = [System.IO.File]::ReadAllLines($Path, [System.Text.UTF8Encoding]::new($false))
    for ($index = 0; $index -lt $lines.Length; $index++) {
        $line = $lines[$index]
        if ($line -cnotmatch '^([0-9a-f]{64})  ([^/\\:]+)$') {
            throw "Invalid manifest entry at line $($index + 1) in $Path"
        }
        $hash = $Matches[1]
        $relativePath = $Matches[2]
        if (-not $relativePath.EndsWith('.d.ts', [System.StringComparison]::Ordinal)) {
            throw "Manifest entry is not a .d.ts file at line $($index + 1) in $Path"
        }
        if ($entries.ContainsKey($relativePath)) {
            throw "Duplicate manifest path '$relativePath' in $Path"
        }
        $entries.Add($relativePath, $hash)
    }

    if ($entries.Count -ne $expectedFileCount) {
        throw "Manifest $Path contains $($entries.Count) entries; expected $expectedFileCount"
    }

    [string[]]$sortedPaths = @($entries.Keys)
    [System.Array]::Sort($sortedPaths, [System.StringComparer]::Ordinal)
    $canonical = [System.Text.StringBuilder]::new()
    foreach ($relativePath in $sortedPaths) {
        [void]$canonical.Append($entries[$relativePath]).Append('  ').Append($relativePath).Append([char]10)
    }

    $treeSha256 = Get-BytesSha256Hex -Bytes ([System.Text.UTF8Encoding]::new($false).GetBytes($canonical.ToString()))
    if ($treeSha256 -cne $expectedTreeSha256) {
        throw "Locked manifest has canonical treeSha256=$treeSha256; expected $expectedTreeSha256"
    }

    return [pscustomobject]@{
        Entries = $entries
        SortedPaths = $sortedPaths
        TreeSha256 = $treeSha256
    }
}

function Test-LockedRoot {
    param(
        [Parameter(Mandatory = $true)][string]$CorpusRoot,
        [Parameter(Mandatory = $true)][object]$LockedManifest
    )

    $actualHashes = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::Ordinal)
    $actualLengths = [System.Collections.Generic.Dictionary[string, long]]::new([System.StringComparer]::Ordinal)
    $problems = [System.Collections.Generic.List[string]]::new()
    $stack = [System.Collections.Generic.Stack[string]]::new()
    $stack.Push($CorpusRoot)

    while ($stack.Count -gt 0) {
        $directory = $stack.Pop()
        foreach ($file in [System.IO.Directory]::EnumerateFiles($directory)) {
            $relativePath = [System.IO.Path]::GetRelativePath($CorpusRoot, $file).Replace('\', '/')
            $attributes = [System.IO.File]::GetAttributes($file)
            if (($attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                [void]$problems.Add("REPARSE_POINT $relativePath")
                continue
            }
            $actualHashes.Add($relativePath, (Get-FileSha256Hex -Path $file))
            $actualLengths.Add($relativePath, [System.IO.FileInfo]::new($file).Length)
        }

        foreach ($child in [System.IO.Directory]::EnumerateDirectories($directory)) {
            $relativePath = [System.IO.Path]::GetRelativePath($CorpusRoot, $child).Replace('\', '/')
            $attributes = [System.IO.File]::GetAttributes($child)
            if (($attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                [void]$problems.Add("REPARSE_POINT_DIR $relativePath")
                continue
            }
            $stack.Push($child)
        }
    }

    foreach ($relativePath in $LockedManifest.SortedPaths) {
        if (-not $actualHashes.ContainsKey($relativePath)) {
            [void]$problems.Add("MISSING $relativePath")
            continue
        }
        $actualHash = $actualHashes[$relativePath]
        $expectedHash = $LockedManifest.Entries[$relativePath]
        if ($actualHash -cne $expectedHash) {
            [void]$problems.Add("HASH_MISMATCH $relativePath expected=$expectedHash actual=$actualHash")
        }
    }

    [string[]]$actualPaths = @($actualHashes.Keys)
    [System.Array]::Sort($actualPaths, [System.StringComparer]::Ordinal)
    foreach ($relativePath in $actualPaths) {
        if (-not $LockedManifest.Entries.ContainsKey($relativePath)) {
            [void]$problems.Add("EXTRA $relativePath")
        }
    }

    $actualByteLength = [long]0
    foreach ($length in $actualLengths.Values) {
        $actualByteLength += $length
    }
    if ($actualHashes.Count -ne $expectedFileCount) {
        [void]$problems.Add("FILE_COUNT_MISMATCH expected=$expectedFileCount actual=$($actualHashes.Count)")
    }
    if ($actualByteLength -ne $expectedByteLength) {
        [void]$problems.Add("BYTE_LENGTH_MISMATCH expected=$expectedByteLength actual=$actualByteLength")
    }

    return [pscustomobject]@{
        ExpectedFiles = $LockedManifest.Entries.Count
        ActualFiles = $actualHashes.Count
        ByteLength = $actualByteLength
        TreeSha256 = $LockedManifest.TreeSha256
        Problems = $problems
    }
}

$exitCode = 0
try {
    $manifestPath = if ($Manifest) {
        [System.IO.Path]::GetFullPath($Manifest)
    }
    else {
        Join-Path $scriptRoot 'locked-corpus/bundled-libs.sha256'
    }

    $corpusRoot = if ($Root) {
        [System.IO.Path]::GetFullPath($Root)
    }
    else {
        $siblingRoot = [System.IO.Path]::GetFullPath((Join-Path $repoRoot '../upstream/tsc/internal/bundled/libs'))
        $referenceRoot = [System.IO.Path]::GetFullPath((Join-Path $repoRoot '.reference/TypeScript/tsc/internal/bundled/libs'))
        if (Test-Path -LiteralPath $siblingRoot -PathType Container) {
            $siblingRoot
        }
        else {
            $referenceRoot
        }
    }

    if (-not (Test-Path -LiteralPath $corpusRoot -PathType Container)) {
        throw "Locked bundled-libs directory not found: $corpusRoot"
    }

    $lockedManifest = Read-LockedManifest -Path $manifestPath
    $result = Test-LockedRoot -CorpusRoot $corpusRoot -LockedManifest $lockedManifest
    if ($result.Problems.Count -gt 0) {
        foreach ($problem in $result.Problems) {
            Write-Output $problem
        }
        $exitCode = 1
    }
    elseif (-not $Quiet) {
        Write-Output "LOCKED_LIBCORPUS_OK files=$($result.ExpectedFiles) bytes=$($result.ByteLength) treeSha256=$($result.TreeSha256)"
    }
}
catch {
    [System.Console]::Error.WriteLine('verify-lib-corpus: ' + $_.Exception.Message)
    $exitCode = 2
}

exit $exitCode
