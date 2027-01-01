# Apache-2.0 modifications: standalone verifier for the locked project-corpus inputs.
[CmdletBinding()]
param(
    [ValidateSet('all', 'vue', 'hono')]
    [string]$Corpus = 'all',
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [string]$LockFile = '',
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$projectCorpusRoot = $PSScriptRoot
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $projectCorpusRoot '..'))
. (Join-Path $oracleRoot 'scripts/common.ps1')

$expected = @{
    vue = @{
        ProjectFile = 'tsconfig.json'
        ProjectFileSha256 = 'c5a7fc52ed207d85555e614d6799ed62abf1d9a677fd2106bb6f72fd0c8c25b4'
        SourceManifest = '../parse-corpus/locked-corpus/vue.sha256'
        SourceFileCount = 125
        SourceTreeSha256 = 'ac5197f7ec0860ef4fd810a1106aea12c2acc1f6d6915a7e6c0bd8eb0977431e'
    }
    hono = @{
        ProjectFile = 'tsconfig.json'
        ProjectFileSha256 = '763e640bba81e83d1f3e4fd413e472f66d16f7e49e014f9c5691f76f24066bb5'
        SourceManifest = '../parse-corpus/locked-corpus/hono.sha256'
        SourceFileCount = 157
        SourceTreeSha256 = '377720eb9180b29f062f0c828c5ab118bce4bbb32bace3005b0a2b7c6b8dfc3c'
    }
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

function Resolve-CorpusRoot {
    param(
        [Parameter(Mandatory = $true)][string]$Label,
        [string]$Explicit,
        [Parameter(Mandatory = $true)][string]$EnvironmentName
    )
    if (-not [string]::IsNullOrWhiteSpace($Explicit)) {
        return Resolve-UserPath $Explicit
    }
    $environmentValue = [System.Environment]::GetEnvironmentVariable($EnvironmentName)
    if (-not [string]::IsNullOrWhiteSpace($environmentValue)) {
        return Resolve-UserPath $environmentValue
    }
    throw "Root for '$Label' is not configured. Pass -VueRoot/-HonoRoot or set $EnvironmentName."
}

$exitCode = 0
try {
    $lockPath = if ($LockFile) { Resolve-UserPath $LockFile } else { Join-Path $projectCorpusRoot 'locked-corpus/project-lock.json' }
    if (-not (Test-Path -LiteralPath $lockPath -PathType Leaf)) {
        throw "Project lock file not found: $lockPath"
    }
    $lock = Get-Content -LiteralPath $lockPath -Raw | ConvertFrom-Json
    if ([int]$lock.schemaVersion -ne 1 -or
        $lock.upstream.version -cne '7.1.2' -or
        $lock.upstream.commit -cne '715a8bf8d11b6ffac48be74167ea8caefa09e7a7') {
        throw 'Project lock upstream identity or schema is not the pinned TypeScript v7.1.2 revision.'
    }

    $selected = if ($Corpus -eq 'all') { @('vue', 'hono') } else { @($Corpus) }
    foreach ($label in $selected) {
        $locked = $lock.corpora.$label
        $wanted = $expected[$label]
        if ($null -eq $locked -or
            $locked.projectFile -cne $wanted.ProjectFile -or
            $locked.projectFileSha256 -cne $wanted.ProjectFileSha256 -or
            $locked.sourceManifest -cne $wanted.SourceManifest -or
            [int]$locked.sourceFileCount -ne $wanted.SourceFileCount -or
            $locked.sourceTreeSha256 -cne $wanted.SourceTreeSha256) {
            throw "Project lock entry for '$label' does not match the pinned v7.1.2 corpus values."
        }
        $sourceManifestPath = Join-Path $projectCorpusRoot $locked.sourceManifest
        if (-not (Test-Path -LiteralPath $sourceManifestPath -PathType Leaf)) {
            throw "Pinned source manifest not found for '$label': $sourceManifestPath"
        }

        if ($label -eq 'vue') {
            $root = Resolve-CorpusRoot -Label 'vue' -Explicit $VueRoot -EnvironmentName 'TSCS_PROJECT_CORPUS_VUE_ROOT'
            & (Join-Path $oracleRoot 'parse-corpus/verify-locked-corpus.ps1') -Corpus vue -VueRoot $root -Quiet
        }
        else {
            $root = Resolve-CorpusRoot -Label 'hono' -Explicit $HonoRoot -EnvironmentName 'TSCS_PROJECT_CORPUS_HONO_ROOT'
            & (Join-Path $oracleRoot 'parse-corpus/verify-locked-corpus.ps1') -Corpus hono -HonoRoot $root -Quiet
        }
        if ($LASTEXITCODE -ne 0) {
            throw "Source manifest validation failed for '$label'."
        }

        $projectPath = Join-Path $root $locked.projectFile
        if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
            throw "Project config not found for '$label': $projectPath"
        }
        $projectSha = Get-FileSha256Hex -Path $projectPath
        if ($projectSha -cne $locked.projectFileSha256) {
            throw "Project config hash mismatch for '$label'. Expected $($locked.projectFileSha256), got $projectSha."
        }

        if (-not $Quiet) {
            Write-Output "PROJECT_CORPUS_LOCKED_OK label=$label sources=$($locked.sourceFileCount) treeSha256=$($locked.sourceTreeSha256) tsconfigSha256=$projectSha"
        }
    }
}
catch {
    [System.Console]::Error.WriteLine('verify-project-locked-corpus: ' + $_.Exception.Message)
    $exitCode = 2
}

exit $exitCode
