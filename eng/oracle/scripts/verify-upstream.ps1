# Apache-2.0 modifications: original lock verification script for the Go oracle.
[CmdletBinding()]
param(
    [string]$Upstream = '',
    [string]$LockFile = '',
    [switch]$Quiet
)

. (Join-Path $PSScriptRoot 'common.ps1')

$oracleRoot = Get-OracleRoot
if (-not $Upstream) { $Upstream = Get-DefaultUpstream }
if (-not $LockFile) { $LockFile = Join-Path $oracleRoot 'lock/upstream-lock.json' }

$upstreamPath = Resolve-UserPath $Upstream
$lockPath = Resolve-UserPath $LockFile
if (-not (Test-Path -LiteralPath $upstreamPath -PathType Container)) {
    throw "Locked upstream directory not found: $upstreamPath"
}
$lock = Get-Content -LiteralPath $lockPath -Raw | ConvertFrom-Json
if ($lock.schemaVersion -ne 1) {
    throw "Unsupported lock schema: $($lock.schemaVersion)"
}

$files = [System.IO.Directory]::GetFiles($upstreamPath, '*', [System.IO.SearchOption]::AllDirectories)
$relativePaths = [string[]]::new($files.Length)
for ($i = 0; $i -lt $files.Length; $i++) {
    $relativePaths[$i] = [System.IO.Path]::GetRelativePath($upstreamPath, $files[$i]).Replace('\', '/')
}
[System.Array]::Sort($relativePaths, [System.StringComparer]::Ordinal)

$sha = [System.Security.Cryptography.SHA256]::Create()
$manifest = [System.Text.StringBuilder]::new()
$hashes = @{}
$byteLength = [long]0
try {
    foreach ($relative in $relativePaths) {
        $full = Join-Path $upstreamPath $relative
        $bytes = [System.IO.File]::ReadAllBytes($full)
        $byteLength += $bytes.Length
        $fileHash = [System.Convert]::ToHexString($sha.ComputeHash($bytes)).ToLowerInvariant()
        $hashes[$relative] = $fileHash
        [void]$manifest.Append($fileHash).Append('  ').Append($relative).Append("`n")
    }
    $treeHash = [System.Convert]::ToHexString(
        $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($manifest.ToString()))
    ).ToLowerInvariant()
} finally {
    $sha.Dispose()
}

if ($relativePaths.Length -ne [int]$lock.tree.fileCount) {
    throw "Upstream file count mismatch: expected $($lock.tree.fileCount), got $($relativePaths.Length)"
}
if ($byteLength -ne [long]$lock.tree.byteLength) {
    throw "Upstream byte length mismatch: expected $($lock.tree.byteLength), got $byteLength"
}
if ($treeHash -ne [string]$lock.tree.sha256) {
    throw "Upstream tree digest mismatch: expected $($lock.tree.sha256), got $treeHash"
}
foreach ($property in $lock.criticalFiles.PSObject.Properties) {
    $relative = $property.Name
    $expected = [string]$property.Value
    if (-not $hashes.ContainsKey($relative)) {
        throw "Locked critical file is missing: $relative"
    }
    if ($hashes[$relative] -ne $expected) {
        throw "Critical file digest mismatch for $relative"
    }
}

if (-not $Quiet) {
    Write-Output "Verified $($lock.source.repository) $($lock.source.tag) @ $($lock.source.commit)"
    Write-Output "  files=$($relativePaths.Length) bytes=$byteLength tree=$treeHash"
}
