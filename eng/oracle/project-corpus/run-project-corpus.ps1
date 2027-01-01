# Apache-2.0 modifications: reproducible builder and runner for the locked project corpus diff.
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
    [int]$TimeoutSeconds = 120,
    [switch]$SkipManifestCheck,
    [switch]$SkipControlled,
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$projectCorpusRoot = $PSScriptRoot
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $projectCorpusRoot '..'))
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $projectCorpusRoot '../../..'))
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
    $roots['vue'] = Resolve-SelectedRoot -Label 'vue' -Explicit $VueRoot -EnvironmentName 'TSCS_PROJECT_CORPUS_VUE_ROOT'
}
if ($selectedLabels -contains 'hono') {
    $roots['hono'] = Resolve-SelectedRoot -Label 'hono' -Explicit $HonoRoot -EnvironmentName 'TSCS_PROJECT_CORPUS_HONO_ROOT'
}

if (-not $SkipManifestCheck) {
    $verifierArgs = @{ Corpus = $Corpus; Quiet = $true }
    if ($roots.ContainsKey('vue')) { $verifierArgs.VueRoot = $roots['vue'] }
    if ($roots.ContainsKey('hono')) { $verifierArgs.HonoRoot = $roots['hono'] }
    & (Join-Path $projectCorpusRoot 'verify-locked-corpus.ps1') @verifierArgs
    if ($LASTEXITCODE -ne 0) {
        throw 'Project corpus lock validation failed.'
    }
}

$binRoot = Join-Path $projectCorpusRoot 'bin'
$scratchRoot = Join-Path $projectCorpusRoot '.scratch'
$reportRoot = if ($ReportDir) { Resolve-UserPath $ReportDir } else { Join-Path $projectCorpusRoot 'artifacts/reports' }
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$goProbe = Join-Path $binRoot ('project-corpus-go-probe' + $exeSuffix)
$coordinator = Join-Path $binRoot ('diff-project' + $exeSuffix)
$csProbeDir = Join-Path $projectCorpusRoot 'ProjectCorpusProbe/bin/Release/net11.0'
$csAppHost = Join-Path $csProbeDir ('ProjectCorpusProbe' + $exeSuffix)
$csDll = Join-Path $csProbeDir 'ProjectCorpusProbe.dll'

if (-not $SkipBuild) {
    if (-not $Upstream) {
        $siblingUpstream = Join-Path $repoRoot '../upstream/tsc'
        $Upstream = if (Test-Path -LiteralPath $siblingUpstream -PathType Container) {
            $siblingUpstream
        }
        else {
            Get-DefaultUpstream
        }
    }
    $resolvedUpstream = Resolve-UserPath $Upstream
    $upstreamLeaf = [System.IO.Path]::GetFileName($resolvedUpstream.TrimEnd('\', '/'))
    $upstreamPath = if ($upstreamLeaf -ieq 'internal' -and
        (Test-Path -LiteralPath (Join-Path $resolvedUpstream 'tsoptions/tsconfigparsing.go') -PathType Leaf)) {
        [System.IO.Path]::GetFullPath((Join-Path $resolvedUpstream '..'))
    }
    else {
        $resolvedUpstream
    }
    & (Join-Path $oracleRoot 'scripts/verify-upstream.ps1') -Upstream $upstreamPath -Quiet

    $goInfo = Get-Go127 -Explicit $Go
    $goExe = $goInfo.Path
    [System.IO.Directory]::CreateDirectory($binRoot) | Out-Null
    [System.IO.Directory]::CreateDirectory($scratchRoot) | Out-Null

    $modText = Get-Content -LiteralPath (Join-Path $oracleRoot 'go.mod') -Raw
    $replaceTarget = $upstreamPath.Replace('\', '/')
    $modText = $modText -replace '(?m)^replace github\.com/microsoft/TypeScript/tsc => .+$', "replace github.com/microsoft/TypeScript/tsc => $replaceTarget"
    # The project entry reaches osvfs/nativepath dependencies absent from the parser-only oracle template.
    $modText = $modText.TrimEnd() + "`n`nrequire (`n`tgithub.com/Microsoft/go-winio v0.6.4 // indirect`n`tgolang.org/x/sys v0.50.0 // indirect`n)`n"
    $modFilePath = Join-Path $scratchRoot 'project-corpus.mod'
    $sumFilePath = Join-Path $scratchRoot 'project-corpus.sum'
    [System.IO.File]::WriteAllText($modFilePath, $modText, [System.Text.UTF8Encoding]::new($false))
    $upstreamSum = Join-Path $upstreamPath 'go.sum'
    $sumSource = if (Test-Path -LiteralPath $upstreamSum -PathType Leaf) { $upstreamSum } else { Join-Path $oracleRoot 'go.sum' }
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
            throw "Failed to resolve github.com/microsoft/TypeScript/tsc through $modFilePath"
        }
        $resolvedModule = [System.IO.Path]::GetFullPath(([string]($moduleOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
        if (-not $resolvedModule.Equals($expectedModule, $comparison)) {
            throw "Go module resolved to '$resolvedModule', expected explicit upstream '$expectedModule'"
        }

        $packageOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc/internal/tsoptions
        if ($LASTEXITCODE -ne 0 -or -not $packageOutput) {
            throw 'Failed to resolve internal/tsoptions through the generated modfile.'
        }
        $resolvedPackage = [System.IO.Path]::GetFullPath(([string]($packageOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
        $expectedPackage = [System.IO.Path]::GetFullPath((Join-Path $upstreamPath 'internal/tsoptions')).TrimEnd('\', '/')
        if (-not $resolvedPackage.Equals($expectedPackage, $comparison)) {
            throw "Go tsoptions resolved to '$resolvedPackage', expected '$expectedPackage'"
        }

        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $goProbe ./project-corpus/go-probe
        if ($LASTEXITCODE -ne 0) { throw "project-corpus-go-probe build failed with exit code $LASTEXITCODE" }
        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $coordinator ./project-corpus/diff-project
        if ($LASTEXITCODE -ne 0) { throw "diff-project build failed with exit code $LASTEXITCODE" }
    }
    finally {
        Pop-Location
    }

    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
    $csProject = Join-Path $projectCorpusRoot 'ProjectCorpusProbe/ProjectCorpusProbe.csproj'
    & dotnet build $csProject -c Release -m:1 -nr:false --nologo --disable-build-servers
    if ($LASTEXITCODE -ne 0) {
        throw "ProjectCorpusProbe build failed with exit code $LASTEXITCODE"
    }
    Write-Output 'Built project-corpus Go and C# probes.'
}

if (-not (Test-Path -LiteralPath $goProbe -PathType Leaf)) { throw "Go project probe not found: $goProbe" }
if (-not (Test-Path -LiteralPath $coordinator -PathType Leaf)) { throw "Project coordinator not found: $coordinator" }
if (-not (Test-Path -LiteralPath $csAppHost -PathType Leaf) -and -not (Test-Path -LiteralPath $csDll -PathType Leaf)) {
    throw "C# project probe output not found under $csProbeDir"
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
if ($Corpus -eq 'all' -and -not $SkipControlled) {
    [void]$runArguments.Add('--case-manifest')
    [void]$runArguments.Add((Join-Path $projectCorpusRoot 'controlled-cases.json'))
}
[void]$runArguments.Add('--report-dir')
[void]$runArguments.Add($reportRoot)
[void]$runArguments.Add('--max-diffs')
[void]$runArguments.Add([string]$MaxDiffs)
[void]$runArguments.Add('--timeout-seconds')
[void]$runArguments.Add([string]$TimeoutSeconds)

[string[]]$nativeArguments = $runArguments.ToArray()
& $coordinator @nativeArguments
exit $LASTEXITCODE
