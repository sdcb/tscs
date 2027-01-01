#requires -Version 7.0
<#
.SYNOPSIS
Runs the reproducible Go v7.1.2 and C# parser microbenchmark over the locked 282 inputs.

.DESCRIPTION
The workflow always validates both locked manifests, runs the real Go and C# parsers,
compares complete AST-node and diagnostic streams, and only then measures inputs that
matched exactly. Build and file I/O occur before timing; GC remains enabled.
#>
[CmdletBinding()]
param(
    [string]$Upstream = '',
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [string]$Go = '',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [ValidateRange(0, 10000)]
    [int]$Warmup = 2,
    [ValidateRange(1, 10000)]
    [int]$Batches = 5,
    [ValidateRange(1, 10000)]
    [int]$Iterations = 1,
    [ValidateRange(0, 10000)]
    [int]$MaxMismatchSamples = 20,
    [ValidateRange(1, 10000)]
    [int]$MaxFieldDiffs = 5,
    [switch]$SkipBuild,
    [switch]$VerifyOnly,
    [switch]$RequireFullCoverage
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$benchRoot = [System.IO.Path]::GetFullPath($PSScriptRoot)
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $benchRoot '../../..'))
. (Join-Path $repoRoot 'eng/oracle/scripts/common.ps1')

$savedEnvironment = @{}
$environmentNames = @(
    'GOTOOLCHAIN',
    'GOWORK',
    'GOPROXY',
    'GOSUMDB',
    'DOTNET_CLI_TELEMETRY_OPTOUT',
    'DOTNET_NOLOGO',
    'MSBUILDDISABLENODEREUSE',
    'DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER'
)
foreach ($name in $environmentNames) {
    $savedEnvironment[$name] = [System.Environment]::GetEnvironmentVariable($name)
}

function Resolve-CorpusRoot {
    param(
        [Parameter(Mandatory = $true)][string]$Label,
        [string]$Value,
        [Parameter(Mandatory = $true)][string]$EnvironmentVariable
    )
    if ([string]::IsNullOrWhiteSpace($Value)) {
        $Value = [System.Environment]::GetEnvironmentVariable($EnvironmentVariable)
    }
    if ([string]::IsNullOrWhiteSpace($Value)) {
        throw "$Label root is required. Pass -${Label}Root or set $EnvironmentVariable."
    }
    $resolved = Resolve-UserPath $Value
    if (-not (Test-Path -LiteralPath $resolved -PathType Container)) {
        throw "$Label root not found: $resolved"
    }
    return $resolved
}

function Invoke-External {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$Label
    )
    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Label failed with exit code $LASTEXITCODE."
    }
}

function Format-Fixed {
    param(
        [AllowNull()][object]$Value,
        [string]$Format = 'N2'
    )
    if ($null -eq $Value) {
        return 'n/a'
    }
    return ([double]$Value).ToString($Format, [System.Globalization.CultureInfo]::InvariantCulture)
}

$exitCode = 0
try {
    $vuePath = Resolve-CorpusRoot -Label 'Vue' -Value $VueRoot -EnvironmentVariable 'TSCS_PARSE_CORPUS_VUE_ROOT'
    $honoPath = Resolve-CorpusRoot -Label 'Hono' -Value $HonoRoot -EnvironmentVariable 'TSCS_PARSE_CORPUS_HONO_ROOT'

    if ([string]::IsNullOrWhiteSpace($Upstream)) {
        $siblingUpstream = [System.IO.Path]::GetFullPath((Join-Path $repoRoot '../upstream/tsc'))
        if (Test-Path -LiteralPath $siblingUpstream -PathType Container) {
            $Upstream = $siblingUpstream
        }
        else {
            $Upstream = Join-Path $repoRoot '.reference/TypeScript/tsc'
        }
    }
    $upstreamPath = Resolve-UserPath $Upstream
    $upstreamLeaf = [System.IO.Path]::GetFileName($upstreamPath.TrimEnd('\', '/'))
    if ($upstreamLeaf -ieq 'internal' -and (Test-Path -LiteralPath (Join-Path $upstreamPath 'parser/parser.go') -PathType Leaf)) {
        $upstreamPath = [System.IO.Path]::GetFullPath((Join-Path $upstreamPath '..'))
    }
    if (-not (Test-Path -LiteralPath (Join-Path $upstreamPath 'internal/parser/parser.go') -PathType Leaf)) {
        throw "Locked upstream parser was not found under: $upstreamPath"
    }

    & (Join-Path $repoRoot 'eng/oracle/scripts/verify-upstream.ps1') -Upstream $upstreamPath -Quiet

    $goInfo = Get-Go127 -Explicit $Go
    if ($goInfo.Version -ne 'go1.27.4') {
        throw "Go 1.27.4 is required for this reproducible benchmark; found $($goInfo.Version) at $($goInfo.Path). Pass -Go to select a local Go 1.27.4 executable."
    }
    $goExe = $goInfo.Path

    $dotnetCommand = Get-Command dotnet -CommandType Application | Select-Object -First 1
    if ($null -eq $dotnetCommand) {
        throw 'dotnet was not found on PATH.'
    }
    $dotnetExe = $dotnetCommand.Source

    [System.Environment]::SetEnvironmentVariable('GOTOOLCHAIN', 'local')
    [System.Environment]::SetEnvironmentVariable('GOWORK', 'off')
    [System.Environment]::SetEnvironmentVariable('GOPROXY', 'off')
    [System.Environment]::SetEnvironmentVariable('GOSUMDB', 'off')
    [System.Environment]::SetEnvironmentVariable('DOTNET_CLI_TELEMETRY_OPTOUT', '1')
    [System.Environment]::SetEnvironmentVariable('DOTNET_NOLOGO', '1')
    [System.Environment]::SetEnvironmentVariable('MSBUILDDISABLENODEREUSE', '1')
    [System.Environment]::SetEnvironmentVariable('DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER', '1')

    $manifestDirectory = Join-Path $repoRoot 'eng/oracle/parse-corpus/locked-corpus'
    $scratchRoot = Join-Path $benchRoot '.scratch/parser-benchmark'
    $binRoot = Join-Path $scratchRoot 'bin'
    [System.IO.Directory]::CreateDirectory($scratchRoot) | Out-Null
    [System.IO.Directory]::CreateDirectory($binRoot) | Out-Null
    $exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
    $goProbe = Join-Path $binRoot ('parser-benchmark-go' + $exeSuffix)
    $csDll = Join-Path $benchRoot "bin/$Configuration/net11.0/ParserBenchmark.dll"

    if (-not $SkipBuild) {
        $modFilePath = Join-Path $scratchRoot 'parser-bench.mod'
        $sumFilePath = Join-Path $scratchRoot 'parser-bench.sum'
        $modText = Get-Content -LiteralPath (Join-Path $benchRoot 'go.mod') -Raw
        $replaceTarget = $upstreamPath.Replace('\', '/')
        $modLines = $modText -split "`n"
        for ($index = 0; $index -lt $modLines.Length; $index++) {
            if ($modLines[$index].StartsWith('replace github.com/microsoft/TypeScript/tsc =>', [System.StringComparison]::Ordinal)) {
                $modLines[$index] = 'replace github.com/microsoft/TypeScript/tsc => ' + $replaceTarget
            }
        }
        [System.IO.File]::WriteAllText($modFilePath, ($modLines -join "`n"), [System.Text.UTF8Encoding]::new($false))
        Copy-Item -LiteralPath (Join-Path $repoRoot 'eng/oracle/go.sum') -Destination $sumFilePath -Force

        Push-Location $benchRoot
        try {
            $expectedModule = $upstreamPath.TrimEnd('\', '/')
            $moduleOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -m -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc
            if ($LASTEXITCODE -ne 0 -or -not $moduleOutput) {
                throw "Failed to resolve github.com/microsoft/TypeScript/tsc through $modFilePath."
            }
            $resolvedModule = [System.IO.Path]::GetFullPath(([string]($moduleOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
            $pathComparison = if ($env:OS -eq 'Windows_NT') {
                [System.StringComparison]::OrdinalIgnoreCase
            }
            else {
                [System.StringComparison]::Ordinal
            }
            if (-not $resolvedModule.Equals($expectedModule, $pathComparison)) {
                throw "Go module resolved to '$resolvedModule', expected locked upstream '$expectedModule'."
            }

            $parserOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc/internal/parser
            if ($LASTEXITCODE -ne 0 -or -not $parserOutput) {
                throw "Failed to resolve internal/parser through $modFilePath."
            }
            $resolvedParser = [System.IO.Path]::GetFullPath(([string]($parserOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
            $expectedParser = [System.IO.Path]::GetFullPath((Join-Path $upstreamPath 'internal/parser')).TrimEnd('\', '/')
            if (-not $resolvedParser.Equals($expectedParser, $pathComparison)) {
                throw "Go parser resolved to '$resolvedParser', expected '$expectedParser'."
            }

            Invoke-External -FilePath $goExe -Label 'Go benchmark build' -Arguments @(
                'build',
                '-mod=readonly',
                "-modfile=$modFilePath",
                '-trimpath',
                '-buildvcs=false',
                '-o',
                $goProbe,
                './go-benchmark'
            )
        }
        finally {
            Pop-Location
        }

        Invoke-External -FilePath $dotnetExe -Label 'C# benchmark build' -Arguments @(
            'build',
            (Join-Path $benchRoot 'ParserBenchmark.csproj'),
            '-c',
            $Configuration,
            '-m:1',
            '-nr:false',
            '--nologo',
            '--disable-build-servers',
            '-v:minimal'
        )
    }

    if (-not (Test-Path -LiteralPath $goProbe -PathType Leaf)) {
        throw "Go benchmark executable not found: $goProbe"
    }
    if (-not (Test-Path -LiteralPath $csDll -PathType Leaf)) {
        throw "C# benchmark assembly not found: $csDll"
    }

    $goVerifyPath = Join-Path $scratchRoot 'go-verify.jsonl'
    $csharpVerifyPath = Join-Path $scratchRoot 'csharp-verify.jsonl'
    $eligiblePath = Join-Path $scratchRoot 'eligible.jsonl'
    $coveragePath = Join-Path $scratchRoot 'coverage.json'
    $goMeasurePath = Join-Path $scratchRoot 'go-measure.json'
    $csharpMeasurePath = Join-Path $scratchRoot 'csharp-measure.json'
    $reportPath = Join-Path $scratchRoot 'report.json'

    Invoke-External -FilePath $goProbe -Label 'Go parser verification' -Arguments @(
        'verify',
        '--manifest-dir', $manifestDirectory,
        '--vue-root', $vuePath,
        '--hono-root', $honoPath,
        '--output', $goVerifyPath
    )

    Invoke-External -FilePath $dotnetExe -Label 'C# parser verification' -Arguments @(
        $csDll,
        'verify',
        '--manifest-dir', $manifestDirectory,
        '--vue-root', $vuePath,
        '--hono-root', $honoPath,
        '--output', $csharpVerifyPath
    )

    Invoke-External -FilePath $dotnetExe -Label 'AST comparison' -Arguments @(
        $csDll,
        'compare',
        '--go', $goVerifyPath,
        '--csharp', $csharpVerifyPath,
        '--eligible', $eligiblePath,
        '--coverage', $coveragePath,
        '--max-samples', [string]$MaxMismatchSamples,
        '--max-field-diffs', [string]$MaxFieldDiffs
    )

    $coverage = Get-Content -LiteralPath $coveragePath -Raw | ConvertFrom-Json
    Write-Output "Locked inputs: $($coverage.manifestInputs) (vue=$($coverage.corpora.vue.inputs), hono=$($coverage.corpora.hono.inputs))"
    Write-Output "Tree verification: $($coverage.matchedInputs)/$($coverage.manifestInputs) matched; $($coverage.excludedInputs) excluded; scope=$($coverage.measurementScope)"
    Write-Output "Matched by corpus: vue=$($coverage.corpora.vue.matched)/$($coverage.corpora.vue.inputs), hono=$($coverage.corpora.hono.matched)/$($coverage.corpora.hono.inputs)"

    if (-not $coverage.fullCoverage) {
        Write-Output 'Coverage is a matched subset because one or more real syntax trees or diagnostics did not match.'
    }

    if (-not $VerifyOnly) {
        Invoke-External -FilePath $goProbe -Label 'Go parser measurement' -Arguments @(
            'measure',
            '--vue-root', $vuePath,
            '--hono-root', $honoPath,
            '--eligible', $eligiblePath,
            '--coverage', $coveragePath,
            '--warmup', [string]$Warmup,
            '--batches', [string]$Batches,
            '--iterations', [string]$Iterations,
            '--output', $goMeasurePath
        )

        Invoke-External -FilePath $dotnetExe -Label 'C# parser measurement' -Arguments @(
            $csDll,
            'measure',
            '--vue-root', $vuePath,
            '--hono-root', $honoPath,
            '--eligible', $eligiblePath,
            '--coverage', $coveragePath,
            '--warmup', [string]$Warmup,
            '--batches', [string]$Batches,
            '--iterations', [string]$Iterations,
            '--output', $csharpMeasurePath
        )

        $goMeasurement = Get-Content -LiteralPath $goMeasurePath -Raw | ConvertFrom-Json
        $csharpMeasurement = Get-Content -LiteralPath $csharpMeasurePath -Raw | ConvertFrom-Json
        $samples = if ($null -eq $coverage.mismatchSamples) { @() } else { @($coverage.mismatchSamples) }
        $report = [ordered]@{
            schemaVersion   = 1
            upstream        = [ordered]@{
                repository = 'microsoft/TypeScript'
                tag        = 'v7.1.2'
                commit     = '715a8bf8d11b6ffac48be74167ea8caefa09e7a7'
            }
            verification    = [ordered]@{
                manifestInputs       = $coverage.manifestInputs
                comparedInputs       = $coverage.comparedInputs
                matchedInputs        = $coverage.matchedInputs
                mismatchedInputs     = $coverage.mismatchedInputs
                excludedInputs       = $coverage.excludedInputs
                coverageNumerator    = $coverage.coverageNumerator
                coverageDenominator  = $coverage.coverageDenominator
                coverage             = $coverage.coverage
                fullCoverage         = $coverage.fullCoverage
                measurementScope     = $coverage.measurementScope
                corpora              = $coverage.corpora
                failureClassCounts   = $coverage.failureClassCounts
                mismatchSamples      = $samples
            }
            measurementOrder = @('go', 'csharp')
            go               = $goMeasurement
            csharp           = $csharpMeasurement
        }
        $json = ($report | ConvertTo-Json -Depth 32).Replace("`r`n", "`n").Replace("`r", "`n")
        [System.IO.File]::WriteAllText($reportPath, $json + "`n", [System.Text.UTF8Encoding]::new($false))

        $goMedian = $goMeasurement.medians
        $csMedian = $csharpMeasurement.medians
        if ($null -ne $goMedian) {
            Write-Output ("Go median: {0} ns/batch, {1} ns/input, {2} bytes/batch, {3} bytes/input, GC={4}" -f (Format-Fixed $goMedian.elapsedNs), (Format-Fixed $goMedian.nsPerInput), (Format-Fixed $goMedian.allocatedBytes), (Format-Fixed $goMedian.allocatedBytesPerInput), (Format-Fixed $goMedian.gcCollections))
        }
        if ($null -ne $csMedian) {
            Write-Output ("C# median: {0} ns/batch, {1} ns/input, {2} bytes/batch, {3} bytes/input, GC(gen0/1/2)={4}/{5}/{6}" -f (Format-Fixed $csMedian.elapsedNs), (Format-Fixed $csMedian.nsPerInput), (Format-Fixed $csMedian.allocatedBytes), (Format-Fixed $csMedian.allocatedBytesPerInput), (Format-Fixed $csMedian.gcCollections.gen0), (Format-Fixed $csMedian.gcCollections.gen1), (Format-Fixed $csMedian.gcCollections.gen2))
        }
        Write-Output "Report: $reportPath"
    }

    if ($RequireFullCoverage -and -not $coverage.fullCoverage) {
        $exitCode = 1
    }
}
catch {
    $exitCode = 2
    [Console]::Error.WriteLine('parser-benchmark-runner: ' + $_.Exception.Message)
}
finally {
    foreach ($name in $environmentNames) {
        [System.Environment]::SetEnvironmentVariable($name, $savedEnvironment[$name])
    }
}

exit $exitCode
