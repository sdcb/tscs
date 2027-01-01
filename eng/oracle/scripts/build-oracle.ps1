# Apache-2.0 modifications: original build script for the locked Go oracle.
[CmdletBinding()]
param(
    [string]$Upstream = '',
    [string]$Go = '',
    [string]$OutDir = ''
)

. (Join-Path $PSScriptRoot 'common.ps1')

$oracleRoot = Get-OracleRoot
if (-not $Upstream) { $Upstream = Get-DefaultUpstream }
if (-not $OutDir) { $OutDir = Join-Path $oracleRoot 'artifacts/bin' }

$upstreamPath = Resolve-UserPath $Upstream
$outPath = Resolve-UserPath $OutDir
$scratchRoot = Join-Path $oracleRoot '.scratch'
[System.IO.Directory]::CreateDirectory($scratchRoot) | Out-Null
[System.IO.Directory]::CreateDirectory($outPath) | Out-Null

& (Join-Path $PSScriptRoot 'verify-upstream.ps1') -Upstream $upstreamPath -Quiet

$goInfo = Get-Go127 -Explicit $Go
$goExe = $goInfo.Path
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$scannerPath = Join-Path $outPath ('scanner-oracle' + $exeSuffix)
$parserPath = Join-Path $outPath ('parser-oracle' + $exeSuffix)
$diffPath = Join-Path $outPath ('oracle-diff' + $exeSuffix)
$tscPath = Join-Path $outPath ('tsc' + $exeSuffix)

# Generate a staging modfile so -Upstream can be redirected without editing go.mod.
$modText = Get-Content -LiteralPath (Join-Path $oracleRoot 'go.mod') -Raw
$replaceTarget = $upstreamPath.Replace('\', '/')
$modText = $modText -replace '(?m)^replace github\.com/microsoft/TypeScript/tsc => .+$', "replace github.com/microsoft/TypeScript/tsc => $replaceTarget"
$modFilePath = Join-Path $scratchRoot 'oracle.mod'
$sumFilePath = Join-Path $scratchRoot 'oracle.sum'
[System.IO.File]::WriteAllText($modFilePath, $modText, [System.Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $oracleRoot 'go.sum') -Destination $sumFilePath -Force

$env:GOWORK = 'off'
$env:GOPROXY = 'off'
$env:GOSUMDB = 'off'
$env:GOTOOLCHAIN = 'local'

Push-Location $oracleRoot
try {
    & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $scannerPath ./cmd/scanner-oracle
    if ($LASTEXITCODE -ne 0) { throw "scanner-oracle build failed with exit code $LASTEXITCODE" }
    & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $parserPath ./cmd/parser-oracle
    if ($LASTEXITCODE -ne 0) { throw "parser-oracle build failed with exit code $LASTEXITCODE" }
    & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $diffPath ./cmd/oracle-diff
    if ($LASTEXITCODE -ne 0) { throw "oracle-diff build failed with exit code $LASTEXITCODE" }
} finally {
    Pop-Location
}

Push-Location $upstreamPath
try {
    & $goExe build -mod=readonly -trimpath -buildvcs=false -o $tscPath ./cmd/tsc
    if ($LASTEXITCODE -ne 0) { throw "tsc reference build failed with exit code $LASTEXITCODE" }
} finally {
    Pop-Location
}

$buildInfo = [ordered]@{
    schemaVersion = 1
    sourceCommit  = '715a8bf8d11b6ffac48be74167ea8caefa09e7a7'
    sourceTag     = 'v7.1.2'
    goVersion     = $goInfo.Version
    goExecutable  = $goExe
    binaries      = [ordered]@{
        scannerOracle = [System.IO.Path]::GetFileName($scannerPath)
        parserOracle  = [System.IO.Path]::GetFileName($parserPath)
        oracleDiff    = [System.IO.Path]::GetFileName($diffPath)
        tsc           = [System.IO.Path]::GetFileName($tscPath)
    }
}
Write-JsonFile $buildInfo (Join-Path $outPath 'build-info.json')

Write-Output "Go toolchain: $($goInfo.Version) ($goExe)"
Write-Output "Built scanner oracle: $scannerPath"
Write-Output "Built parser oracle: $parserPath"
Write-Output "Built diff tool: $diffPath"
Write-Output "Built tsc reference: $tscPath"
