[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Directory
)

$ErrorActionPreference = 'Stop'
$directoryPath = (Resolve-Path -LiteralPath $Directory).Path
$manifestName = 'SHA256SUMS.txt'
$manifestPath = Join-Path $directoryPath $manifestName
$files = @(Get-ChildItem -LiteralPath $directoryPath -File |
    Where-Object { $_.Name -ne $manifestName } |
    Sort-Object Name)
if ($files.Count -eq 0) {
    throw "No release assets were found in $directoryPath."
}

$lines = foreach ($file in $files) {
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($file.Name)"
}
$manifestText = [string]::Join("`n", [string[]] $lines) + "`n"
[System.IO.File]::WriteAllText($manifestPath, $manifestText, [System.Text.UTF8Encoding]::new($false))

$manifestLines = @(Get-Content -LiteralPath $manifestPath)
if ($manifestLines.Count -ne $files.Count) {
    throw "Checksum manifest line count mismatch in $manifestPath."
}
for ($index = 0; $index -lt $files.Count; $index++) {
    $expected = $lines[$index]
    if ($manifestLines[$index] -ne $expected) {
        throw "Checksum manifest verification failed for $($files[$index].Name)."
    }
}

Write-Host "Wrote and verified $($files.Count) SHA-256 checksums in $manifestPath."
