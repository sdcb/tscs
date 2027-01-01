[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $PackageDirectory,
    [Parameter(Mandatory)]
    [string] $Version,
    [string] $RepositoryRoot
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

if ([string]::IsNullOrWhiteSpace($RepositoryRoot)) {
    $RepositoryRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
}

$packageRoot = (Resolve-Path -LiteralPath $PackageDirectory).Path
$repoRoot = (Resolve-Path -LiteralPath $RepositoryRoot).Path

function Open-Package {
    param([string] $Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Required package was not produced: $Path"
    }
    [System.IO.Compression.ZipFile]::OpenRead($Path)
}

function Assert-Entry {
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

function Get-EntrySha256 {
    param([System.IO.Compression.ZipArchiveEntry] $Entry)

    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = $Entry.Open()
    try {
        [Convert]::ToHexString($sha.ComputeHash($stream)).ToLowerInvariant()
    }
    finally {
        $stream.Dispose()
        $sha.Dispose()
    }
}

function Assert-EntryMatchesFile {
    param(
        [System.IO.Compression.ZipArchive] $Archive,
        [string] $EntryPath,
        [string] $FilePath,
        [string] $Label
    )

    $entry = Assert-Entry -Archive $Archive -EntryPath $EntryPath -Label $Label
    $expected = (Get-FileHash -LiteralPath $FilePath -Algorithm SHA256).Hash.ToLowerInvariant()
    $actual = Get-EntrySha256 -Entry $entry
    if ($actual -ne $expected) {
        throw "$Label entry '$EntryPath' does not match $FilePath."
    }
}

function Read-EntryText {
    param([System.IO.Compression.ZipArchiveEntry] $Entry)

    $reader = [System.IO.StreamReader]::new($Entry.Open())
    try {
        $reader.ReadToEnd()
    }
    finally {
        $reader.Dispose()
    }
}

function Assert-PackageMetadata {
    param(
        [System.IO.Compression.ZipArchive] $Archive,
        [string] $PackageId,
        [bool] $IsTool
    )

    $nuspecEntry = Assert-Entry -Archive $Archive -EntryPath "$PackageId.nuspec" -Label $PackageId
    $nuspec = [xml](Read-EntryText -Entry $nuspecEntry)
    $metadata = $nuspec.SelectSingleNode("//*[local-name()='metadata']")
    if ($null -eq $metadata) { throw "$PackageId nuspec has no metadata element." }
    if ($metadata.SelectSingleNode("*[local-name()='id']").InnerText -ne $PackageId) {
        throw "$PackageId nuspec has an unexpected id."
    }
    if ($metadata.SelectSingleNode("*[local-name()='version']").InnerText -ne $Version) {
        throw "$PackageId nuspec version does not match $Version."
    }
    $license = $metadata.SelectSingleNode("*[local-name()='license']")
    if ($null -eq $license -or $license.InnerText -ne 'Apache-2.0' -or $license.GetAttribute('type') -ne 'expression') {
        throw "$PackageId nuspec must declare the Apache-2.0 license expression."
    }
    if ($metadata.SelectSingleNode("*[local-name()='icon']").InnerText -ne 'icon.png' -or
        $metadata.SelectSingleNode("*[local-name()='readme']").InnerText -ne 'README.md') {
        throw "$PackageId nuspec does not reference icon.png and README.md."
    }

    if ($IsTool) {
        $toolType = $metadata.SelectSingleNode("*[local-name()='packageTypes']/*[local-name()='packageType']")
        if ($null -eq $toolType -or $toolType.GetAttribute('name') -ne 'DotnetTool') {
            throw "$PackageId is not marked as a DotnetTool package."
        }
    }
}

function Assert-CommonPayload {
    param(
        [System.IO.Compression.ZipArchive] $Archive,
        [string] $Label
    )

    foreach ($entryPath in @('icon.png', 'README.md', 'LICENSE', 'NOTICE.txt', 'THIRD_PARTY_NOTICES.md')) {
        [void] (Assert-Entry -Archive $Archive -EntryPath $entryPath -Label $Label)
    }
    Assert-EntryMatchesFile -Archive $Archive -EntryPath 'icon.png' -FilePath (Join-Path $repoRoot 'assets/icon.png') -Label $Label
    Assert-EntryMatchesFile -Archive $Archive -EntryPath 'LICENSE' -FilePath (Join-Path $repoRoot 'LICENSE') -Label $Label
    Assert-EntryMatchesFile -Archive $Archive -EntryPath 'NOTICE.txt' -FilePath (Join-Path $repoRoot 'NOTICE.txt') -Label $Label
    Assert-EntryMatchesFile -Archive $Archive -EntryPath 'THIRD_PARTY_NOTICES.md' -FilePath (Join-Path $repoRoot 'THIRD_PARTY_NOTICES.md') -Label $Label
}

$coreId = 'Sdcb.TypeScriptCS.Core'
$cliId = 'Sdcb.TypeScriptCS.Cli'
$coreNupkgPath = Join-Path $packageRoot "$coreId.$Version.nupkg"
$coreSnupkgPath = Join-Path $packageRoot "$coreId.$Version.snupkg"
$cliNupkgPath = Join-Path $packageRoot "$cliId.$Version.nupkg"
$cliSnupkgPath = Join-Path $packageRoot "$cliId.$Version.snupkg"

$coreArchive = Open-Package -Path $coreNupkgPath
try {
    Assert-PackageMetadata -Archive $coreArchive -PackageId $coreId -IsTool $false
    Assert-CommonPayload -Archive $coreArchive -Label $coreId
    [void] (Assert-Entry -Archive $coreArchive -EntryPath 'lib/net11.0/TypeScriptCS.Core.dll' -Label $coreId)
}
finally { $coreArchive.Dispose() }

$coreSymbols = Open-Package -Path $coreSnupkgPath
try {
    [void] (Assert-Entry -Archive $coreSymbols -EntryPath 'lib/net11.0/TypeScriptCS.Core.pdb' -Label "$coreId symbols")
    [void] (Assert-Entry -Archive $coreSymbols -EntryPath "$coreId.nuspec" -Label "$coreId symbols")
}
finally { $coreSymbols.Dispose() }

$cliArchive = Open-Package -Path $cliNupkgPath
try {
    Assert-PackageMetadata -Archive $cliArchive -PackageId $cliId -IsTool $true
    Assert-CommonPayload -Archive $cliArchive -Label $cliId
    foreach ($entryPath in @(
        'tools/net11.0/any/DotnetToolSettings.xml',
        'tools/net11.0/any/tscs.dll',
        'tools/net11.0/any/tscs.deps.json',
        'tools/net11.0/any/tscs.runtimeconfig.json',
        'tools/net11.0/any/TypeScriptCS.Core.dll')) {
        [void] (Assert-Entry -Archive $cliArchive -EntryPath $entryPath -Label $cliId)
    }
    $toolSettingsEntry = Assert-Entry -Archive $cliArchive -EntryPath 'tools/net11.0/any/DotnetToolSettings.xml' -Label $cliId
    $toolSettings = [xml](Read-EntryText -Entry $toolSettingsEntry)
    $command = $toolSettings.SelectSingleNode("//*[local-name()='Command']")
    if ($null -eq $command -or $command.GetAttribute('Name') -ne 'tscs' -or
        $command.GetAttribute('EntryPoint') -ne 'tscs.dll' -or $command.GetAttribute('Runner') -ne 'dotnet') {
        throw "$cliId DotnetToolSettings.xml does not declare the tscs command."
    }
}
finally { $cliArchive.Dispose() }

$cliSymbols = Open-Package -Path $cliSnupkgPath
try {
    foreach ($entryPath in @(
        'tools/net11.0/any/tscs.pdb',
        'tools/net11.0/any/TypeScriptCS.Core.pdb',
        "$cliId.nuspec")) {
        [void] (Assert-Entry -Archive $cliSymbols -EntryPath $entryPath -Label "$cliId symbols")
    }
}
finally { $cliSymbols.Dispose() }

Write-Host "Verified Core/CLI NuGet packages and symbol packages for version $Version."
