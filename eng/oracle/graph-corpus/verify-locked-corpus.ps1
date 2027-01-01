# Apache-2.0 modifications of microsoft/TypeScript v7.1.2
# (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
# Validates the locked source and project manifests consumed by graph-corpus.
[CmdletBinding()]
param(
    [ValidateSet('all', 'vue', 'hono')]
    [string]$Corpus = 'all',
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$graphCorpusRoot = $PSScriptRoot
$projectVerifier = [System.IO.Path]::GetFullPath(
    (Join-Path $graphCorpusRoot '../project-corpus/verify-locked-corpus.ps1'))

$arguments = @{
    Corpus = $Corpus
    Quiet = $Quiet
}
if (-not [string]::IsNullOrWhiteSpace($VueRoot)) {
    $arguments.VueRoot = $VueRoot
}
if (-not [string]::IsNullOrWhiteSpace($HonoRoot)) {
    $arguments.HonoRoot = $HonoRoot
}

& $projectVerifier @arguments
exit $LASTEXITCODE
