# Apache-2.0 modifications of microsoft/TypeScript v7.1.2
# (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
# Builds and runs the real Go/C# per-node module-check differential on the
# locked Vue and Hono Programs. Unsupported and mismatched nodes are recorded,
# never skipped or reported as a completed program check.
[CmdletBinding()]
param(
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [string]$Upstream = '',
    [string]$Go = '',
    [string]$ReportDir = '',
    [string]$SummaryOut = '',
    [int]$TimeoutSeconds = 600,
    [switch]$SkipManifestCheck,
    [switch]$SkipBuild,
    [switch]$BuildOnly
)

$ErrorActionPreference = 'Stop'
$moduleCheckRoot = $PSScriptRoot
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $moduleCheckRoot '..'))
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $moduleCheckRoot '../../..'))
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
        throw 'Graph corpus lock validation failed for the module-check inputs.'
    }
}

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
$upstreamPath = if ($upstreamLeaf -ieq 'internal' -and
    (Test-Path -LiteralPath (Join-Path $resolvedUpstream 'compiler/program.go') -PathType Leaf)) {
    [System.IO.Path]::GetFullPath((Join-Path $resolvedUpstream '..'))
}
else {
    $resolvedUpstream
}

$binRoot = Join-Path $moduleCheckRoot 'bin'
$scratchRoot = Join-Path $moduleCheckRoot '.scratch'
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$goProbe = Join-Path $binRoot ('module-check-go-probe' + $exeSuffix)
$coordinator = Join-Path $binRoot ('diff-module-check' + $exeSuffix)
$csProbeDir = Join-Path $moduleCheckRoot 'ModuleCheckCorpusProbe/bin/Release/net11.0'
$csAppHost = Join-Path $csProbeDir ('ModuleCheckCorpusProbe' + $exeSuffix)
$csDll = Join-Path $csProbeDir 'ModuleCheckCorpusProbe.dll'

if (-not $SkipBuild) {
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
    $modFilePath = Join-Path $scratchRoot 'module-check.mod'
    $sumFilePath = Join-Path $scratchRoot 'module-check.sum'
    [System.IO.File]::WriteAllText($modFilePath, $modText, [System.Text.UTF8Encoding]::new($false))
    $upstreamSum = Join-Path $upstreamPath 'go.sum'
    $sumSource = if (Test-Path -LiteralPath $upstreamSum -PathType Leaf) {
        $upstreamSum
    }
    else {
        Join-Path $oracleRoot 'go.sum'
    }
    Copy-Item -LiteralPath $sumSource -Destination $sumFilePath -Force

    $virtualHook = (Join-Path (Join-Path $upstreamPath 'internal/checker') 'zz_tscs_module_check_oracle.go').Replace('\', '/')
    $backingHook = (Join-Path $moduleCheckRoot 'oracle_hook.go').Replace('\', '/')
    $overlayPath = Join-Path $scratchRoot 'module-check-overlay.json'
    $overlayJson = @{ Replace = @{ $virtualHook = $backingHook } } | ConvertTo-Json -Depth 4 -Compress
    [System.IO.File]::WriteAllText($overlayPath, $overlayJson, [System.Text.UTF8Encoding]::new($false))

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
            throw 'Failed to resolve github.com/microsoft/TypeScript/tsc through the module-check modfile.'
        }
        $resolvedModule = [System.IO.Path]::GetFullPath(([string]($moduleOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
        if (-not $resolvedModule.Equals($expectedModule, $comparison)) {
            throw 'Go module resolved to an unexpected upstream directory.'
        }

        foreach ($packageName in @('compiler', 'checker')) {
            $packageOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -f '{{.Dir}}' "github.com/microsoft/TypeScript/tsc/internal/$packageName"
            if ($LASTEXITCODE -ne 0 -or -not $packageOutput) {
                throw "Failed to resolve internal/$packageName through the generated module-check modfile."
            }
            $resolvedPackage = [System.IO.Path]::GetFullPath(([string]($packageOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
            $expectedPackage = [System.IO.Path]::GetFullPath((Join-Path $upstreamPath "internal/$packageName")).TrimEnd('\', '/')
            if (-not $resolvedPackage.Equals($expectedPackage, $comparison)) {
                throw "Go internal/$packageName resolved outside the explicit upstream directory."
            }
        }

        & $goExe build -mod=readonly "-modfile=$modFilePath" "-overlay=$overlayPath" -trimpath -buildvcs=false -o $goProbe ./module-check/go-probe
        if ($LASTEXITCODE -ne 0) {
            throw "module-check-go-probe build failed with exit code $LASTEXITCODE"
        }
        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $coordinator ./module-check/diff-module-check
        if ($LASTEXITCODE -ne 0) {
            throw "diff-module-check build failed with exit code $LASTEXITCODE"
        }
    }
    finally {
        Pop-Location
    }

    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
    $csProject = Join-Path $moduleCheckRoot 'ModuleCheckCorpusProbe/ModuleCheckCorpusProbe.csproj'
    & dotnet build $csProject -c Release -m:1 -nr:false --nologo --disable-build-servers
    if ($LASTEXITCODE -ne 0) {
        throw "ModuleCheckCorpusProbe build failed with exit code $LASTEXITCODE"
    }
    Write-Output "MODULE_CHECK_TOOLS_BUILT go=$($goInfo.Version) assembly=ModuleCheckCorpusProbe"
}

if ($BuildOnly) {
    exit 0
}

if (-not (Test-Path -LiteralPath $goProbe -PathType Leaf)) {
    throw 'module-check-go-probe not found. Run without -SkipBuild.'
}
if (-not (Test-Path -LiteralPath $coordinator -PathType Leaf)) {
    throw 'diff-module-check not found. Run without -SkipBuild.'
}
if (-not (Test-Path -LiteralPath $csAppHost -PathType Leaf) -and
    -not (Test-Path -LiteralPath $csDll -PathType Leaf)) {
    throw 'ModuleCheckCorpusProbe output not found. Run without -SkipBuild.'
}

$reportRoot = if ($ReportDir) {
    Resolve-UserPath $ReportDir
}
else {
    Join-Path $moduleCheckRoot 'artifacts/reports'
}
[System.IO.Directory]::CreateDirectory($reportRoot) | Out-Null
$goReportPath = Join-Path $reportRoot 'module-check-go-report.json'
$csharpReportPath = Join-Path $reportRoot 'module-check-csharp-report.json'
$comparisonReportPath = Join-Path $reportRoot 'module-check-comparison-report.json'
if ($SummaryOut) {
    $summaryPath = Resolve-UserPath $SummaryOut
    Assert-PathUnder -Path $summaryPath -Root $moduleCheckRoot
    $summaryDirectory = Split-Path -Parent $summaryPath
    [System.IO.Directory]::CreateDirectory($summaryDirectory) | Out-Null
}
else {
    $summaryPath = Join-Path $reportRoot 'module-check-summary.json'
}

$probeTimeout = $TimeoutSeconds + 60
$goResult = Invoke-CapturedProcess -Path $goProbe -ArgumentList @(
    '--vue-root', $vuePath,
    '--hono-root', $honoPath,
    '--output', $goReportPath
) -WorkingDirectory $oracleRoot -TimeoutSeconds $probeTimeout
if ($goResult.ExitCode -ne 0) {
    throw "module-check-go-probe failed with exit code $($goResult.ExitCode): $($goResult.Stderr.Trim())"
}
Write-Output $goResult.Stdout.Trim()

if (Test-Path -LiteralPath $csAppHost -PathType Leaf) {
    $csPath = $csAppHost
    $csArguments = @('--vue-root', $vuePath, '--hono-root', $honoPath, '--output', $csharpReportPath)
}
else {
    $dotnetExe = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    $csPath = $dotnetExe
    $csArguments = @($csDll, '--vue-root', $vuePath, '--hono-root', $honoPath, '--output', $csharpReportPath)
}
$csharpResult = Invoke-CapturedProcess -Path $csPath -ArgumentList $csArguments -WorkingDirectory $moduleCheckRoot -TimeoutSeconds $probeTimeout
if ($csharpResult.ExitCode -ne 0) {
    throw "ModuleCheckCorpusProbe failed with exit code $($csharpResult.ExitCode): $($csharpResult.Stderr.Trim())"
}
Write-Output $csharpResult.Stdout.Trim()

$compareResult = Invoke-CapturedProcess -Path $coordinator -ArgumentList @(
    '--go-report', $goReportPath,
    '--csharp-report', $csharpReportPath,
    '--report', $comparisonReportPath,
    '--summary', $summaryPath
) -WorkingDirectory $moduleCheckRoot -TimeoutSeconds 120
if ($compareResult.ExitCode -ne 0) {
    throw "diff-module-check failed with exit code $($compareResult.ExitCode): $($compareResult.Stderr.Trim())"
}
if (-not (Test-Path -LiteralPath $summaryPath -PathType Leaf)) {
    throw 'diff-module-check succeeded without writing the requested summary.'
}

$summary = Get-Content -LiteralPath $summaryPath -Raw | ConvertFrom-Json
if ([int]$summary.schemaVersion -ne 1 -or $summary.kind -cne 'tscs-module-check-comparison') {
    throw 'Module-check summary has an unexpected schema or kind.'
}
if ($null -eq $summary.measurement -or
    [bool]$summary.measurement.programComplete -or
    -not [bool]$summary.measurement.perNodeIsolatedDiagnostics -or
    -not [bool]$summary.measurement.comparisonPerformed) {
    throw 'Module-check summary does not retain its declaration-only scope limits.'
}
if (@($summary.corpora).Count -ne 2 -or $summary.corpora[0].label -cne 'vue' -or $summary.corpora[1].label -cne 'hono') {
    throw 'Module-check summary did not contain the fixed vue and hono order.'
}
foreach ($corpus in $summary.corpora) {
    $outcomes = $corpus.outcomes
    $sum = [int]$outcomes.matched + [int]$outcomes.mismatch + [int]$outcomes.unsupported + [int]$outcomes.unexpectedError
    if ($sum -ne [int]$corpus.nodeCount -or [int]$outcomes.total -ne [int]$corpus.nodeCount) {
        throw "Outcome accounting mismatch for '$($corpus.label)'."
    }
}

Write-Output $compareResult.Stdout.Trim()
Write-Output 'MODULE_CHECK_MEASURED corpora=2 scope=module-declaration-nodes-only programComplete=false'
