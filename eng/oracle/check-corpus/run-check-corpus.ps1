# Apache-2.0 modifications of microsoft/TypeScript v7.1.2
# (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
# Offline builder and single-pass Go semantic diagnostic runner for the locked
# Vue and Hono projects. It does not build, run, or compare a C# probe.
[CmdletBinding()]
param(
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [string]$Upstream = '',
    [string]$Go = '',
    [string]$ReportDir = '',
    [string]$BaselineOut = '',
    [int]$TimeoutSeconds = 600,
    [switch]$SkipManifestCheck,
    [switch]$SkipBuild,
    [switch]$BuildOnly
)

$ErrorActionPreference = 'Stop'
$checkCorpusRoot = $PSScriptRoot
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $checkCorpusRoot '..'))
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $checkCorpusRoot '../../..'))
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
        throw 'Graph corpus lock validation failed for the check-corpus inputs.'
    }
}

$binRoot = Join-Path $checkCorpusRoot 'bin'
$scratchRoot = Join-Path $checkCorpusRoot '.scratch'
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$goProbe = Join-Path $binRoot ('check-corpus-go-probe' + $exeSuffix)
$verifier = Join-Path $binRoot ('verify-check-baseline' + $exeSuffix)

if (-not $SkipBuild) {
    if (-not $Upstream) {
        $siblingUpstream = Join-Path $repoRoot '../upstream/tsc'
        if (Test-Path -LiteralPath $siblingUpstream -PathType Container) {
            $Upstream = $siblingUpstream
        }
        else {
            $Upstream = Get-DefaultUpstream
        }
    }
    $resolvedUpstream = Resolve-UserPath $Upstream
    $upstreamLeaf = [System.IO.Path]::GetFileName($resolvedUpstream.TrimEnd('\', '/'))
    if ($upstreamLeaf -ieq 'internal' -and
        (Test-Path -LiteralPath (Join-Path $resolvedUpstream 'compiler/program.go') -PathType Leaf)) {
        $upstreamPath = [System.IO.Path]::GetFullPath((Join-Path $resolvedUpstream '..'))
    }
    else {
        $upstreamPath = $resolvedUpstream
    }
    & (Join-Path $oracleRoot 'scripts/verify-upstream.ps1') -Upstream $upstreamPath -Quiet

    $goInfo = Get-Go127 -Explicit $Go
    $goExe = $goInfo.Path
    [System.IO.Directory]::CreateDirectory($binRoot) | Out-Null
    [System.IO.Directory]::CreateDirectory($scratchRoot) | Out-Null

    $modText = Get-Content -LiteralPath (Join-Path $oracleRoot 'go.mod') -Raw
    $replaceTarget = $upstreamPath.Replace('\', '/')
    $modText = $modText -replace '(?m)^replace github\.com/microsoft/TypeScript/tsc => .+$', "replace github.com/microsoft/TypeScript/tsc => $replaceTarget"
    $newLine = [Environment]::NewLine
    $extraRequirements = 'require (' + $newLine +
        '    github.com/Microsoft/go-winio v0.6.4 // indirect' + $newLine +
        '    golang.org/x/sys v0.50.0 // indirect' + $newLine +
        ')' + $newLine
    $modText = $modText.TrimEnd() + $newLine + $newLine + $extraRequirements
    $modFilePath = Join-Path $scratchRoot 'check-corpus.mod'
    $sumFilePath = Join-Path $scratchRoot 'check-corpus.sum'
    [System.IO.File]::WriteAllText($modFilePath, $modText, [System.Text.UTF8Encoding]::new($false))
    $upstreamSum = Join-Path $upstreamPath 'go.sum'
    $sumSource = if (Test-Path -LiteralPath $upstreamSum -PathType Leaf) {
        $upstreamSum
    }
    else {
        Join-Path $oracleRoot 'go.sum'
    }
    Copy-Item -LiteralPath $sumSource -Destination $sumFilePath -Force

    $env:GOWORK = 'off'
    $env:GOPROXY = 'off'
    $env:GOSUMDB = 'off'
    $env:GOTOOLCHAIN = 'local'

    Push-Location $oracleRoot
    try {
        $comparison = if ($env:OS -eq 'Windows_NT') {
            [System.StringComparison]::OrdinalIgnoreCase
        }
        else {
            [System.StringComparison]::Ordinal
        }
        $expectedModule = [System.IO.Path]::GetFullPath($upstreamPath).TrimEnd('\', '/')
        $moduleOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -m -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc
        if ($LASTEXITCODE -ne 0 -or -not $moduleOutput) {
            throw 'Failed to resolve github.com/microsoft/TypeScript/tsc through the check-corpus modfile.'
        }
        $resolvedModule = [System.IO.Path]::GetFullPath(([string]($moduleOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
        if (-not $resolvedModule.Equals($expectedModule, $comparison)) {
            throw 'Go module resolved to an unexpected upstream directory.'
        }

        $compilerOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc/internal/compiler
        if ($LASTEXITCODE -ne 0 -or -not $compilerOutput) {
            throw 'Failed to resolve internal/compiler through the generated check-corpus modfile.'
        }
        $resolvedCompiler = [System.IO.Path]::GetFullPath(([string]($compilerOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
        $expectedCompiler = [System.IO.Path]::GetFullPath((Join-Path $upstreamPath 'internal/compiler')).TrimEnd('\', '/')
        if (-not $resolvedCompiler.Equals($expectedCompiler, $comparison)) {
            throw 'Go internal/compiler resolved outside the explicit upstream directory.'
        }

        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $goProbe ./check-corpus/go-probe
        if ($LASTEXITCODE -ne 0) {
            throw "check-corpus-go-probe build failed with exit code $LASTEXITCODE"
        }
        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $verifier ./check-corpus/verify-baseline
        if ($LASTEXITCODE -ne 0) {
            throw "verify-check-baseline build failed with exit code $LASTEXITCODE"
        }
    }
    finally {
        Pop-Location
    }
    Write-Output 'CHECK_CORPUS_TOOLS_BUILT'
}

if ($BuildOnly) {
    exit 0
}
if (-not (Test-Path -LiteralPath $goProbe -PathType Leaf)) {
    throw 'Go check probe not found. Run without -SkipBuild.'
}
if (-not (Test-Path -LiteralPath $verifier -PathType Leaf)) {
    throw 'Baseline verifier not found. Run without -SkipBuild.'
}
if ($TimeoutSeconds -le 0) {
    throw '-TimeoutSeconds must be positive.'
}

$reportRoot = if ($ReportDir) {
    Resolve-UserPath $ReportDir
}
else {
    Join-Path $checkCorpusRoot 'artifacts/reports'
}
[System.IO.Directory]::CreateDirectory($reportRoot) | Out-Null
$reportPath = Join-Path $reportRoot 'check-corpus-go-report.json'
if ($BaselineOut) {
    $summaryPath = Resolve-UserPath $BaselineOut
    Assert-PathUnder -Path $summaryPath -Root $checkCorpusRoot
    $summaryDirectory = Split-Path -Parent $summaryPath
    [System.IO.Directory]::CreateDirectory($summaryDirectory) | Out-Null
}
else {
    $summaryPath = Join-Path $reportRoot 'check-corpus-go-summary.json'
}

$probeArguments = @(
    '--vue-root', $vuePath,
    '--hono-root', $honoPath,
    '--summary', $summaryPath,
    '--timeout-seconds', [string]$TimeoutSeconds
)
$processTimeout = ($TimeoutSeconds * 2) + 60
$probeResult = Invoke-CapturedProcess -Path $goProbe -ArgumentList $probeArguments -WorkingDirectory $oracleRoot -TimeoutSeconds $processTimeout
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
    throw "check-corpus Go probe failed with exit code $($probeResult.ExitCode): $detail"
}
if (-not (Test-Path -LiteralPath $summaryPath -PathType Leaf)) {
    throw 'Go probe succeeded without writing the requested summary.'
}

$verifyArguments = @('--report', $reportPath, '--baseline', $summaryPath)
$verifyResult = Invoke-CapturedProcess -Path $verifier -ArgumentList $verifyArguments -WorkingDirectory $checkCorpusRoot -TimeoutSeconds 60
if ($verifyResult.ExitCode -ne 0) {
    throw "Baseline verification failed with exit code $($verifyResult.ExitCode): $($verifyResult.Stderr.Trim())"
}
Write-Output $verifyResult.Stdout.Trim()
Write-Output 'CHECK_CORPUS_GO_MEASURED_ONCE corpora=2 comparedWithCsharp=false'
