# Apache-2.0 modifications of microsoft/TypeScript v7.1.2
# (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
# Standalone offline runner for the real Vue and Hono full-project Go
# diagnostics and the C# progress probe's per-file diagnostics. It reports
# checkedMatched, checkedDifferent, unsupported, and unexpected groups with
# full diagnostic records and never treats an unsupported file as complete.
[CmdletBinding()]
param(
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [string]$Upstream = '',
    [string]$Go = '',
    [string]$ReportDir = '',
    [string]$ReportOut = '',
    [string]$SummaryOut = '',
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
if ($TimeoutSeconds -le 0) {
    throw '-TimeoutSeconds must be positive.'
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
        throw 'Graph corpus lock validation failed for the C# diagnostic comparison inputs.'
    }
}

$binRoot = Join-Path $checkCorpusRoot 'bin'
$scratchRoot = Join-Path $checkCorpusRoot '.scratch'
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$goProbe = Join-Path $binRoot ('check-corpus-go-probe' + $exeSuffix)
$verifier = Join-Path $binRoot ('verify-check-baseline' + $exeSuffix)
$comparator = Join-Path $binRoot ('compare-csharp-diagnostics' + $exeSuffix)
$csharpProject = Join-Path $checkCorpusRoot 'CheckCorpusProgramProbe/CheckCorpusProgramProbe.csproj'
$csharpOutputDirectory = Join-Path $checkCorpusRoot 'CheckCorpusProgramProbe/bin/Release/net11.0'
$csharpAppHost = Join-Path $csharpOutputDirectory ('CheckCorpusProgramProbe' + $exeSuffix)
$csharpProbeDll = Join-Path $csharpOutputDirectory 'CheckCorpusProgramProbe.dll'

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
            throw 'Failed to resolve github.com/microsoft/TypeScript/tsc through the comparison modfile.'
        }
        $resolvedModule = [System.IO.Path]::GetFullPath(([string]($moduleOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
        if (-not $resolvedModule.Equals($expectedModule, $comparison)) {
            throw 'Go module resolved to an unexpected upstream directory.'
        }
        $compilerOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc/internal/compiler
        if ($LASTEXITCODE -ne 0 -or -not $compilerOutput) {
            throw 'Failed to resolve internal/compiler through the comparison modfile.'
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
        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $comparator ./check-corpus/compare-csharp-diagnostics
        if ($LASTEXITCODE -ne 0) {
            throw "compare-csharp-diagnostics build failed with exit code $LASTEXITCODE"
        }
    }
    finally {
        Pop-Location
    }

    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
    & dotnet build $csharpProject -c Release -m:1 -nr:false --nologo --disable-build-servers
    if ($LASTEXITCODE -ne 0) {
        throw "CheckCorpusProgramProbe build failed with exit code $LASTEXITCODE"
    }
    Write-Output 'CHECK_CORPUS_CSHARP_DIAGNOSTIC_TOOLS_BUILT assembly=CheckCorpusProgramProbe'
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
if (-not (Test-Path -LiteralPath $comparator -PathType Leaf)) {
    throw 'C# diagnostic comparator not found. Run without -SkipBuild.'
}
if (-not (Test-Path -LiteralPath $csharpAppHost -PathType Leaf) -and
    -not (Test-Path -LiteralPath $csharpProbeDll -PathType Leaf)) {
    throw 'CheckCorpusProgramProbe output not found. Run without -SkipBuild.'
}

$reportRoot = if ($ReportDir) {
    Resolve-UserPath $ReportDir
}
else {
    Join-Path $checkCorpusRoot 'artifacts/reports'
}
[System.IO.Directory]::CreateDirectory($reportRoot) | Out-Null
$goReportPath = Join-Path $reportRoot 'check-corpus-go-report.json'
$goSummaryPath = Join-Path $reportRoot 'check-corpus-go-summary.json'
$csharpReportPath = Join-Path $reportRoot 'csharp-progress-report.json'
$csharpSummaryPath = Join-Path $reportRoot 'csharp-progress-summary.json'

if ($ReportOut) {
    $comparisonReportPath = Resolve-UserPath $ReportOut
    Assert-PathUnder -Path $comparisonReportPath -Root $checkCorpusRoot
}
else {
    $comparisonReportPath = Join-Path $reportRoot 'csharp-diagnostic-compare-report.json'
}
if ($SummaryOut) {
    $comparisonSummaryPath = Resolve-UserPath $SummaryOut
    Assert-PathUnder -Path $comparisonSummaryPath -Root $checkCorpusRoot
}
else {
    $comparisonSummaryPath = Join-Path $reportRoot 'csharp-diagnostic-compare-summary.json'
}
foreach ($outputPath in @($comparisonReportPath, $comparisonSummaryPath)) {
    [System.IO.Directory]::CreateDirectory((Split-Path -Parent $outputPath)) | Out-Null
}

$goArguments = @(
    '--vue-root', $vuePath,
    '--hono-root', $honoPath,
    '--summary', $goSummaryPath,
    '--timeout-seconds', [string]$TimeoutSeconds
)
$goResult = Invoke-CapturedProcess -Path $goProbe -ArgumentList $goArguments -WorkingDirectory $oracleRoot -TimeoutSeconds (($TimeoutSeconds * 2) + 60)
if ($goResult.StdoutBytes.Count -gt 0) {
    [System.IO.File]::WriteAllBytes($goReportPath, [byte[]]$goResult.StdoutBytes)
}
if (-not (Test-Path -LiteralPath $goReportPath -PathType Leaf)) {
    throw "check-corpus-go-probe produced no report (exit $($goResult.ExitCode)): $($goResult.Stderr.Trim())"
}
try {
    $goReport = Get-Content -LiteralPath $goReportPath -Raw | ConvertFrom-Json
}
catch {
    throw "check-corpus-go-probe report is not valid JSON: $($_.Exception.Message)"
}
if ([int]$goReport.schemaVersion -ne 1 -or $goReport.kind -cne 'tscs-check-corpus-go-report' -or @($goReport.corpora).Count -ne 2) {
    throw 'check-corpus-go-probe produced an invalid report header.'
}
if ($goResult.ExitCode -ne 0 -and @($goReport.corpora | Where-Object { $_.ok -ne $true }).Count -eq 0) {
    throw "check-corpus-go-probe failed with exit code $($goResult.ExitCode): $($goResult.Stderr.Trim())"
}
if ($goResult.ExitCode -eq 0) {
    if (-not (Test-Path -LiteralPath $goSummaryPath -PathType Leaf)) {
        throw 'Go probe succeeded without writing its summary.'
    }
    $verifyResult = Invoke-CapturedProcess -Path $verifier -ArgumentList @('--report', $goReportPath, '--baseline', $goSummaryPath) -WorkingDirectory $checkCorpusRoot -TimeoutSeconds 60
    if ($verifyResult.ExitCode -ne 0) {
        throw "Baseline verification failed with exit code $($verifyResult.ExitCode): $($verifyResult.Stderr.Trim())"
    }
}

if (Test-Path -LiteralPath $csharpAppHost -PathType Leaf) {
    $csharpRunPath = $csharpAppHost
    $csharpLeadingArguments = @()
}
else {
    $csharpRunPath = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    $csharpLeadingArguments = @($csharpProbeDll)
}
$csharpArguments = @($csharpLeadingArguments) + @(
    '--vue-root', $vuePath,
    '--hono-root', $honoPath,
    '--summary', $csharpSummaryPath
)
$csharpResult = Invoke-CapturedProcess -Path $csharpRunPath -ArgumentList $csharpArguments -WorkingDirectory $checkCorpusRoot -TimeoutSeconds 300
if ($csharpResult.StdoutBytes.Count -gt 0) {
    [System.IO.File]::WriteAllBytes($csharpReportPath, [byte[]]$csharpResult.StdoutBytes)
}
if ($csharpResult.ExitCode -notin @(0, 1) -or -not (Test-Path -LiteralPath $csharpReportPath -PathType Leaf)) {
    throw "CheckCorpusProgramProbe failed with exit code $($csharpResult.ExitCode): $($csharpResult.Stderr.Trim())"
}
try {
    $csharpReport = Get-Content -LiteralPath $csharpReportPath -Raw | ConvertFrom-Json
}
catch {
    throw "CheckCorpusProgramProbe report is not valid JSON: $($_.Exception.Message)"
}
if ([int]$csharpReport.schemaVersion -ne 1 -or $csharpReport.kind -cne 'tscs-check-corpus-csharp-progress' -or @($csharpReport.corpora).Count -ne 2) {
    throw 'CheckCorpusProgramProbe produced an invalid report header.'
}

$compareArguments = @(
    '--go-report', $goReportPath,
    '--csharp-report', $csharpReportPath,
    '--report', $comparisonReportPath,
    '--summary', $comparisonSummaryPath
)
$compareResult = Invoke-CapturedProcess -Path $comparator -ArgumentList $compareArguments -WorkingDirectory $checkCorpusRoot -TimeoutSeconds 120
if ($compareResult.ExitCode -ne 0) {
    throw "compare-csharp-diagnostics failed with exit code $($compareResult.ExitCode): $($compareResult.Stderr.Trim())"
}
if (-not (Test-Path -LiteralPath $comparisonReportPath -PathType Leaf) -or
    -not (Test-Path -LiteralPath $comparisonSummaryPath -PathType Leaf)) {
    throw 'compare-csharp-diagnostics succeeded without writing its report and summary.'
}

$comparison = Get-Content -LiteralPath $comparisonReportPath -Raw | ConvertFrom-Json
$summary = Get-Content -LiteralPath $comparisonSummaryPath -Raw | ConvertFrom-Json
if ([int]$comparison.schemaVersion -ne 1 -or
    $comparison.kind -cne 'tscs-check-corpus-csharp-diagnostic-comparison' -or
    [int]$summary.schemaVersion -ne 1 -or
    $summary.kind -cne 'tscs-check-corpus-csharp-diagnostic-comparison-summary') {
    throw 'C# diagnostic comparison report has an unexpected schema or kind.'
}
if (@($comparison.corpora).Count -ne 2 -or
    @($comparison.corpora)[0].label -cne 'vue' -or
    @($comparison.corpora)[1].label -cne 'hono') {
    throw 'C# diagnostic comparison report did not contain the fixed vue and hono order.'
}

$totalMatched = 0
$totalDifferent = 0
$totalUnsupported = 0
$totalUnexpected = 0
foreach ($corpus in @($comparison.corpora)) {
    $counts = $corpus.counts
    $matched = [int]$counts.checkedMatched
    $different = [int]$counts.checkedDifferent
    $unsupported = [int]$counts.unsupported
    $unexpected = [int]$counts.unexpected
    if ($matched -ne @($corpus.checkedMatched).Count -or
        $different -ne @($corpus.checkedDifferent).Count -or
        $unsupported -ne @($corpus.unsupported).Count -or
        $unexpected -ne @($corpus.unexpected).Count) {
        throw "Outcome accounting mismatch for '$($corpus.label)'."
    }
    if ([bool]$corpus.observationComplete -and ($unsupported -ne 0 -or $unexpected -ne 0)) {
        throw "Incomplete corpus '$($corpus.label)' was reported observationComplete=true."
    }
    if ([bool]$corpus.matched -and (-not [bool]$corpus.observationComplete -or $different -ne 0 -or $unsupported -ne 0 -or $unexpected -ne 0)) {
        throw "Mismatched corpus '$($corpus.label)' was reported matched=true."
    }
    $totalMatched += $matched
    $totalDifferent += $different
    $totalUnsupported += $unsupported
    $totalUnexpected += $unexpected

    Write-Output "CSHARP_DIAGNOSTIC_COMPARE label=$($corpus.label) outcome=$($corpus.outcome) observationComplete=$($corpus.observationComplete.ToString().ToLowerInvariant()) matched=$($corpus.matched.ToString().ToLowerInvariant()) checkedMatched=$matched checkedDifferent=$different unsupported=$unsupported unexpected=$unexpected"
    foreach ($entry in @($corpus.checkedMatched)) {
        Write-Output "  CHECKED_MATCHED file=$($entry.file) goDiagnostics=$($entry.goDiagnosticCount) csharpDiagnostics=$($entry.csharpDiagnosticCount)"
    }
    foreach ($entry in @($corpus.checkedDifferent)) {
        $differences = @($entry.differences)
        $shown = @($differences | Select-Object -First 8 | ForEach-Object {
            if ([int]$_.diagnosticIndex -ge 0) {
                "[$($_.diagnosticIndex)].$($_.field)"
            }
            else {
                [string]$_.field
            }
        }) -join ','
        if ($differences.Count -gt 8) {
            $shown += "+$($differences.Count - 8)"
        }
        Write-Output "  CHECKED_DIFFERENT file=$($entry.file) goDiagnostics=$($entry.goDiagnosticCount) csharpDiagnostics=$($entry.csharpDiagnosticCount) fields=$shown"
    }
    foreach ($entry in @($corpus.unsupported)) {
        $reason = ([string]$entry.reason).Replace("`r", ' ').Replace("`n", ' ')
        Write-Output "  UNSUPPORTED file=$($entry.file) goDiagnostics=$($entry.goDiagnosticCount) csharpStatus=$($entry.csharpStatus) reason=$reason"
    }
    foreach ($entry in @($corpus.unexpected)) {
        $reason = ([string]$entry.reason).Replace("`r", ' ').Replace("`n", ' ')
        Write-Output "  UNEXPECTED file=$($entry.file) goDiagnostics=$($entry.goDiagnosticCount) csharpStatus=$($entry.csharpStatus) reason=$reason"
    }
}

if ([int]$comparison.totals.checkedMatched -ne $totalMatched -or
    [int]$comparison.totals.checkedDifferent -ne $totalDifferent -or
    [int]$comparison.totals.unsupported -ne $totalUnsupported -or
    [int]$comparison.totals.unexpected -ne $totalUnexpected) {
    throw 'Comparison totals do not match the fixed corpora.'
}
if ([bool]$comparison.matched -and (-not [bool]$comparison.observationComplete -or $totalDifferent -ne 0 -or $totalUnsupported -ne 0 -or $totalUnexpected -ne 0)) {
    throw 'Overall comparison reported matched=true for an incomplete or differing result.'
}

Write-Output "CHECK_CORPUS_CSHARP_DIAGNOSTICS_MEASURED corpora=2 goRunsPerProject=1 csharpRunsPerProject=1 outcome=$($comparison.outcome) observationComplete=$($comparison.observationComplete.ToString().ToLowerInvariant()) matched=$($comparison.matched.ToString().ToLowerInvariant()) checkedMatched=$totalMatched checkedDifferent=$totalDifferent unsupported=$totalUnsupported unexpected=$totalUnexpected report=$([System.IO.Path]::GetFileName($comparisonReportPath))"
