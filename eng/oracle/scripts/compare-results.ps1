# Apache-2.0 modifications: original result comparison wrapper for the Go oracle.
[CmdletBinding()]
param(
    [string]$ReferenceDir = '',
    [Parameter(Mandatory = $true)][string]$CandidateDir,
    [string]$DiffExe = ''
)

. (Join-Path $PSScriptRoot 'common.ps1')

$oracleRoot = Get-OracleRoot
if (-not $ReferenceDir) { $ReferenceDir = Join-Path $oracleRoot 'artifacts/reference/go' }
if (-not $DiffExe) { $DiffExe = Join-Path $oracleRoot 'artifacts/bin/oracle-diff.exe' }

$referencePath = Resolve-UserPath $ReferenceDir
$candidatePath = Resolve-UserPath $CandidateDir
$diffPath = Resolve-UserPath $DiffExe
$manifestPath = Join-Path $referencePath 'manifest.json'

& $diffPath -reference $referencePath -candidate $candidatePath -manifest $manifestPath
exit $LASTEXITCODE
