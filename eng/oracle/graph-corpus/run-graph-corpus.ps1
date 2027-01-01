# Apache-2.0 modifications of microsoft/TypeScript v7.1.2
# (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
# Reproducible offline builder and runner for the locked graph-corpus diff.
[CmdletBinding()]
param(
    [ValidateSet('all', 'vue', 'hono')]
    [string]$Corpus = 'all',
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [string]$Upstream = '',
    [string]$Go = '',
    [string]$ReportDir = '',
    [int]$MaxDiffs = 20,
    [int]$TimeoutSeconds = 180,
    [switch]$Bind,
    [int]$BindTimeoutSeconds = 30,
    [int]$BindMaxFieldDiffs = 20,
    [switch]$SkipManifestCheck,
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$graphCorpusRoot = $PSScriptRoot
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $graphCorpusRoot '..'))
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $graphCorpusRoot '../../..'))
. (Join-Path $oracleRoot 'scripts/common.ps1')

function Resolve-SelectedRoot {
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

$selectedLabels = if ($Corpus -eq 'all') { @('vue', 'hono') } else { @($Corpus) }
$roots = @{}
if ($selectedLabels -contains 'vue') {
    $roots['vue'] = Resolve-SelectedRoot -Label 'vue' -Explicit $VueRoot -EnvironmentName 'TSCS_GRAPH_CORPUS_VUE_ROOT'
}
if ($selectedLabels -contains 'hono') {
    $roots['hono'] = Resolve-SelectedRoot -Label 'hono' -Explicit $HonoRoot -EnvironmentName 'TSCS_GRAPH_CORPUS_HONO_ROOT'
}

if (-not $SkipManifestCheck) {
    $verifierArgs = @{ Corpus = $Corpus; Quiet = $true }
    if ($roots.ContainsKey('vue')) { $verifierArgs.VueRoot = $roots['vue'] }
    if ($roots.ContainsKey('hono')) { $verifierArgs.HonoRoot = $roots['hono'] }
    & (Join-Path $graphCorpusRoot 'verify-locked-corpus.ps1') @verifierArgs
    if ($LASTEXITCODE -ne 0) {
        throw 'Graph corpus lock validation failed.'
    }
}

$binRoot = Join-Path $graphCorpusRoot 'bin'
$scratchRoot = Join-Path $graphCorpusRoot '.scratch'
$reportRoot = if ($ReportDir) {
    Resolve-UserPath $ReportDir
}
else {
    Join-Path $graphCorpusRoot 'artifacts/reports'
}
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$goProbe = Join-Path $binRoot ('graph-corpus-go-probe' + $exeSuffix)
$coordinator = Join-Path $binRoot ('diff-graph' + $exeSuffix)
$csProbeDir = Join-Path $graphCorpusRoot 'GraphCorpusProbe/bin/Release/net11.0'
$csAppHost = Join-Path $csProbeDir ('GraphCorpusProbe' + $exeSuffix)
$csDll = Join-Path $csProbeDir 'GraphCorpusProbe.dll'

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
    (Test-Path -LiteralPath (Join-Path $resolvedUpstream 'compiler/fileloader.go') -PathType Leaf)) {
    [System.IO.Path]::GetFullPath((Join-Path $resolvedUpstream '..'))
}
else {
    $resolvedUpstream
}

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
    $extraRequirements = "require (" + $newLine +
        "    github.com/Microsoft/go-winio v0.6.4 // indirect" + $newLine +
        "    golang.org/x/sys v0.50.0 // indirect" + $newLine +
        ")" + $newLine
    $modText = $modText.TrimEnd() + $newLine + $newLine + $extraRequirements
    $modFilePath = Join-Path $scratchRoot 'graph-corpus.mod'
    $sumFilePath = Join-Path $scratchRoot 'graph-corpus.sum'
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
            throw 'Failed to resolve github.com/microsoft/TypeScript/tsc through the graph modfile.'
        }
        $resolvedModule = [System.IO.Path]::GetFullPath(([string]($moduleOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
        if (-not $resolvedModule.Equals($expectedModule, $comparison)) {
            throw "Go module resolved to '$resolvedModule', expected explicit upstream '$expectedModule'."
        }

        $compilerOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc/internal/compiler
        if ($LASTEXITCODE -ne 0 -or -not $compilerOutput) {
            throw 'Failed to resolve internal/compiler through the generated graph modfile.'
        }
        $resolvedCompiler = [System.IO.Path]::GetFullPath(([string]($compilerOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
        $expectedCompiler = [System.IO.Path]::GetFullPath((Join-Path $upstreamPath 'internal/compiler')).TrimEnd('\', '/')
        if (-not $resolvedCompiler.Equals($expectedCompiler, $comparison)) {
            throw "Go compiler resolved to '$resolvedCompiler', expected '$expectedCompiler'."
        }

        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $goProbe ./graph-corpus/go-probe
        if ($LASTEXITCODE -ne 0) { throw "graph-corpus-go-probe build failed with exit code $LASTEXITCODE" }
        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $coordinator ./graph-corpus/diff-graph
        if ($LASTEXITCODE -ne 0) { throw "diff-graph build failed with exit code $LASTEXITCODE" }
    }
    finally {
        Pop-Location
    }

    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
    $csProject = Join-Path $graphCorpusRoot 'GraphCorpusProbe/GraphCorpusProbe.csproj'
    & dotnet build $csProject -c Release -m:1 -nr:false --nologo --disable-build-servers
    if ($LASTEXITCODE -ne 0) {
        throw "GraphCorpusProbe build failed with exit code $LASTEXITCODE"
    }
    Write-Output 'Built graph-corpus Go and C# probes.'
}

if (-not (Test-Path -LiteralPath $goProbe -PathType Leaf)) { throw "Go graph probe not found: $goProbe" }
if (-not (Test-Path -LiteralPath $coordinator -PathType Leaf)) { throw "Graph coordinator not found: $coordinator" }
if (-not (Test-Path -LiteralPath $csAppHost -PathType Leaf) -and
    -not (Test-Path -LiteralPath $csDll -PathType Leaf)) {
    throw "C# graph probe output not found under $csProbeDir"
}

[System.IO.Directory]::CreateDirectory($reportRoot) | Out-Null
$runArguments = [System.Collections.Generic.List[string]]::new()
[void]$runArguments.Add('--go-probe')
[void]$runArguments.Add($goProbe)
if (Test-Path -LiteralPath $csAppHost -PathType Leaf) {
    [void]$runArguments.Add('--csharp-probe')
    [void]$runArguments.Add($csAppHost)
}
else {
    $dotnetExe = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    [void]$runArguments.Add('--csharp-probe')
    [void]$runArguments.Add($dotnetExe)
    [void]$runArguments.Add('--csharp-probe-arg')
    [void]$runArguments.Add($csDll)
}
foreach ($label in $selectedLabels) {
    [void]$runArguments.Add('--corpus')
    [void]$runArguments.Add("$label=$($roots[$label])")
}
[void]$runArguments.Add('--report-dir')
[void]$runArguments.Add($reportRoot)
[void]$runArguments.Add('--max-diffs')
[void]$runArguments.Add([string]$MaxDiffs)
[void]$runArguments.Add('--timeout-seconds')
[void]$runArguments.Add([string]$TimeoutSeconds)

[string[]]$nativeArguments = $runArguments.ToArray()
& $coordinator @nativeArguments
$graphExitCode = $LASTEXITCODE
if ($graphExitCode -ne 0 -or -not $Bind) {
    exit $graphExitCode
}

$bindArguments = @{
    Corpus = $Corpus
    Upstream = $upstreamPath
    Go = $Go
    ReportDir = $reportRoot
    TimeoutSeconds = $BindTimeoutSeconds
    MaxFieldDiffs = $BindMaxFieldDiffs
    SkipBuild = [bool]$SkipBuild
}
if ($roots.ContainsKey('vue')) { $bindArguments.VueRoot = $roots['vue'] }
if ($roots.ContainsKey('hono')) { $bindArguments.HonoRoot = $roots['hono'] }
& (Join-Path $graphCorpusRoot 'run-graph-bind.ps1') @bindArguments
exit $LASTEXITCODE
