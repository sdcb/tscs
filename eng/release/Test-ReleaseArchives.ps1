[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $AssetDirectory,
    [Parameter(Mandatory)]
    [string] $Version,
    [string] $RepositoryRoot
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

if ([string]::IsNullOrWhiteSpace($RepositoryRoot)) {
    $RepositoryRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
}

$assetRoot = (Resolve-Path -LiteralPath $AssetDirectory).Path
$repoRoot = (Resolve-Path -LiteralPath $RepositoryRoot).Path
$rids = @(
    'win-x64',
    'win-x86',
    'win-arm64',
    'linux-x64',
    'linux-arm64',
    'osx-x64',
    'osx-arm64'
)

function Get-ArchiveEntry {
    param(
        [System.IO.Compression.ZipArchive] $Archive,
        [string] $EntryPath,
        [string] $Label
    )

    $entry = $Archive.Entries | Where-Object { $_.FullName -eq $EntryPath } | Select-Object -First 1
    if ($null -eq $entry) {
        throw "$Label is missing entry '$EntryPath'."
    }
    $entry
}

function Assert-ArchiveEntryMatchesFile {
    param(
        [System.IO.Compression.ZipArchive] $Archive,
        [string] $EntryPath,
        [string] $FilePath,
        [string] $Label
    )

    $entry = Get-ArchiveEntry -Archive $Archive -EntryPath $EntryPath -Label $Label
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = $entry.Open()
    try {
        $actual = [Convert]::ToHexString($sha.ComputeHash($stream)).ToLowerInvariant()
    }
    finally {
        $stream.Dispose()
        $sha.Dispose()
    }
    $expected = (Get-FileHash -LiteralPath $FilePath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $expected) {
        throw "$Label entry '$EntryPath' does not match $FilePath."
    }
}

foreach ($rid in $rids) {
    $name = "tscs-$Version-$rid"
    $archivePath = Join-Path $assetRoot "$name.zip"
    if (-not (Test-Path -LiteralPath $archivePath -PathType Leaf)) {
        throw "Required platform archive was not produced: $archivePath"
    }

    $archive = [System.IO.Compression.ZipFile]::OpenRead($archivePath)
    try {
        $prefix = "$name/"
        $binaryName = if ($rid.StartsWith('win-')) { 'tscs.exe' } else { 'tscs' }
        foreach ($file in @($binaryName, 'README.txt', 'LICENSE', 'NOTICE.txt', 'THIRD_PARTY_NOTICES.md')) {
            [void] (Get-ArchiveEntry -Archive $archive -EntryPath "$prefix$file" -Label $name)
        }
        Assert-ArchiveEntryMatchesFile -Archive $archive -EntryPath "${prefix}LICENSE" -FilePath (Join-Path $repoRoot 'LICENSE') -Label $name
        Assert-ArchiveEntryMatchesFile -Archive $archive -EntryPath "${prefix}NOTICE.txt" -FilePath (Join-Path $repoRoot 'NOTICE.txt') -Label $name
        Assert-ArchiveEntryMatchesFile -Archive $archive -EntryPath "${prefix}THIRD_PARTY_NOTICES.md" -FilePath (Join-Path $repoRoot 'THIRD_PARTY_NOTICES.md') -Label $name

        $readmeEntry = Get-ArchiveEntry -Archive $archive -EntryPath "${prefix}README.txt" -Label $name
        $reader = [System.IO.StreamReader]::new($readmeEntry.Open())
        try {
            $readme = $reader.ReadToEnd()
        }
        finally {
            $reader.Dispose()
        }
        if ($readme -notmatch [regex]::Escape($Version) -or
            $readme -notmatch 'does not implement compilation' -or
            $readme -notmatch 'Preview') {
            throw "$name README.txt does not describe the preview skeleton."
        }
    }
    finally {
        $archive.Dispose()
    }
}

Write-Host "Verified seven Native AOT release archives for version $Version."
