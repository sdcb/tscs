# Apache-2.0 modifications of microsoft/TypeScript v7.1.2
# (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
# Builds and runs the C# Program/Checker progress probe in Release against the
# locked Vue and Hono graph inputs. It does not rerun the Go semantic baseline.
[CmdletBinding()]
param(
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [string]$ReportDir = '',
    [string]$SummaryOut = '',
    [switch]$SkipManifestCheck,
    [switch]$SkipBuild,
    [switch]$BuildOnly
)

$ErrorActionPreference = 'Stop'
$checkCorpusRoot = $PSScriptRoot
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $checkCorpusRoot '..'))
. (Join-Path $oracleRoot 'scripts/common.ps1')

if ($BuildOnly -and $SkipBuild) {
    throw '-BuildOnly cannot be combined with -SkipBuild.'
}

function Resolve-CorpusRoot {
    param(
        [Parameter(Mandatory = $true)][string]$Label,
        [string]$Explicit,
        [Parameter(Mandatory = $true)][string]$EnvironmentName,
        [Parameter(Mandatory = $true)][string]$GraphEnvironmentName
    )
    if (-not [string]::IsNullOrWhiteSpace($Explicit)) {
        return Resolve-UserPath $Explicit
    }
    $environmentValue = [System.Environment]::GetEnvironmentVariable($EnvironmentName)
    if ([string]::IsNullOrWhiteSpace($environmentValue)) {
        $environmentValue = [System.Environment]::GetEnvironmentVariable($GraphEnvironmentName)
    }
    if ([string]::IsNullOrWhiteSpace($environmentValue)) {
        throw "Root for '$Label' is not configured. Pass -VueRoot/-HonoRoot, set $EnvironmentName, or set $GraphEnvironmentName."
    }
    return Resolve-UserPath $environmentValue
}

$vuePath = Resolve-CorpusRoot -Label 'vue' -Explicit $VueRoot -EnvironmentName 'TSCS_CHECK_CORPUS_VUE_ROOT' -GraphEnvironmentName 'TSCS_GRAPH_CORPUS_VUE_ROOT'
$honoPath = Resolve-CorpusRoot -Label 'hono' -Explicit $HonoRoot -EnvironmentName 'TSCS_CHECK_CORPUS_HONO_ROOT' -GraphEnvironmentName 'TSCS_GRAPH_CORPUS_HONO_ROOT'

if (-not $SkipManifestCheck) {
    & (Join-Path $oracleRoot 'graph-corpus/verify-locked-corpus.ps1') -Corpus all -VueRoot $vuePath -HonoRoot $honoPath -Quiet
    if ($LASTEXITCODE -ne 0) {
        throw 'Graph corpus lock validation failed for the C# progress inputs.'
    }
}

$projectPath = Join-Path $checkCorpusRoot 'CheckCorpusProgramProbe/CheckCorpusProgramProbe.csproj'
if (-not $SkipBuild) {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
    & dotnet build $projectPath -c Release -m:1 -nr:false --nologo --disable-build-servers
    if ($LASTEXITCODE -ne 0) {
        throw "CheckCorpusProgramProbe build failed with exit code $LASTEXITCODE"
    }
    Write-Output 'CHECK_CORPUS_CSHARP_PROBE_BUILT assembly=CheckCorpusProgramProbe'
}

if ($BuildOnly) {
    exit 0
}

$outputDirectory = Join-Path $checkCorpusRoot 'CheckCorpusProgramProbe/bin/Release/net11.0'
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$appHost = Join-Path $outputDirectory ('CheckCorpusProgramProbe' + $exeSuffix)
$probeDll = Join-Path $outputDirectory 'CheckCorpusProgramProbe.dll'
if (-not (Test-Path -LiteralPath $appHost -PathType Leaf) -and
    -not (Test-Path -LiteralPath $probeDll -PathType Leaf)) {
    throw 'CheckCorpusProgramProbe output not found. Run without -SkipBuild.'
}

$reportRoot = if ($ReportDir) {
    Resolve-UserPath $ReportDir
}
else {
    Join-Path $checkCorpusRoot 'artifacts/reports'
}
[System.IO.Directory]::CreateDirectory($reportRoot) | Out-Null
$reportPath = Join-Path $reportRoot 'csharp-progress-report.json'
if ($SummaryOut) {
    $summaryPath = Resolve-UserPath $SummaryOut
    Assert-PathUnder -Path $summaryPath -Root $checkCorpusRoot
    $summaryDirectory = Split-Path -Parent $summaryPath
    [System.IO.Directory]::CreateDirectory($summaryDirectory) | Out-Null
}
else {
    $summaryPath = Join-Path $reportRoot 'csharp-progress-summary.json'
}

$probeArguments = @(
    '--vue-root', $vuePath,
    '--hono-root', $honoPath,
    '--summary', $summaryPath
)
if (Test-Path -LiteralPath $appHost -PathType Leaf) {
    $runPath = $appHost
    $runArguments = $probeArguments
}
else {
    $runPath = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    $runArguments = @($probeDll) + $probeArguments
}

$probeResult = Invoke-CapturedProcess -Path $runPath -ArgumentList $runArguments -WorkingDirectory $checkCorpusRoot -TimeoutSeconds 300
if ($probeResult.StdoutBytes.Count -gt 0) {
    [System.IO.File]::WriteAllBytes($reportPath, [byte[]]$probeResult.StdoutBytes)
}
if ($probeResult.ExitCode -ne 0) {
    $detail = if (-not [string]::IsNullOrWhiteSpace($probeResult.Stderr)) {
        $probeResult.Stderr.Trim()
    }
    else {
        $probeResult.Stdout.Trim()
    }
    throw "CheckCorpusProgramProbe failed with exit code $($probeResult.ExitCode): $detail"
}
if (-not (Test-Path -LiteralPath $summaryPath -PathType Leaf)) {
    throw 'CheckCorpusProgramProbe succeeded without writing the requested summary.'
}

$summary = Get-Content -LiteralPath $summaryPath -Raw | ConvertFrom-Json
if ([int]$summary.schemaVersion -ne 1 -or $summary.kind -cne 'tscs-check-corpus-csharp-progress') {
    throw 'C# progress summary has an unexpected schema or kind.'
}
if (@($summary.corpora).Count -ne 2 -or $summary.corpora[0].label -cne 'vue' -or $summary.corpora[1].label -cne 'hono') {
    throw 'C# progress summary did not contain the fixed vue and hono order.'
}
foreach ($corpus in $summary.corpora) {
    $failureText = if ($null -ne $corpus.failure) {
        "$($corpus.failure.stage):$($corpus.failure.classification):$($corpus.failure.method)"
    }
    else {
        'none'
    }
    $sweep = $corpus.sourceCheckSweep
    Write-Output "CSHARP_PROGRESS label=$($corpus.label) outcome=$($corpus.outcome) bound=$($corpus.fileBinding.boundAfter)/$($corpus.graphLoad.fileCount) sourceChecked=$($sweep.checkedFiles) sourceUnsupported=$($sweep.unsupportedFiles) sourceUnexpected=$($sweep.unexpectedFailureFiles) failure=$failureText"
    foreach ($branch in @($sweep.firstUnsupportedBranches | Select-Object -First 5)) {
        Write-Output "  BRANCH count=$($branch.count) method=$($branch.method) line=$($branch.line) branch=$($branch.branch)"
    }
}
Write-Output 'CHECK_CORPUS_CSHARP_PROGRESS_MEASURED corpora=2 goBaselineRepeated=false'
