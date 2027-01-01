# Apache-2.0 modifications: reproducible JavaScript, JSX, and JSDoc sample
# differential driver for the locked Go TypeScript v7.1.2 parser and the
# TypeScriptCS mainline Parser.ParseSourceFile entry.
[CmdletBinding()]
param(
    [string]$Upstream = '',
    [string]$Go = '',
    [switch]$SkipBuild,
    [string]$SamplesDir = '',
    [long]$MaxFiles = 0,
    [int]$MaxFailures = 20,
    [int]$MaxFieldDiffs = 20,
    [long]$ProgressEvery = 0,
    [string]$Report = '',
    [string]$JsonSummary = '',
    [string]$DumpDir = '',
    [int]$TimeoutSeconds = 30,
    [switch]$ShowPasses,
    [switch]$FailFast
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$parseJsRoot = $PSScriptRoot
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $parseJsRoot '..'))
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $parseJsRoot '../../..'))
. (Join-Path $oracleRoot 'scripts/common.ps1')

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
if ($upstreamLeaf -ieq 'internal' -and (Test-Path -LiteralPath (Join-Path $resolvedUpstream 'parser/parser.go') -PathType Leaf)) {
    $internalPath = $resolvedUpstream
    $tscRoot = [System.IO.Path]::GetFullPath((Join-Path $resolvedUpstream '..'))
}
else {
    $tscRoot = $resolvedUpstream
    $internalPath = Join-Path $resolvedUpstream 'internal'
}
if (-not (Test-Path -LiteralPath (Join-Path $internalPath 'parser/parser.go') -PathType Leaf)) {
    throw "Upstream internal/parser/parser.go was not found under '$internalPath'."
}
if (-not (Test-Path -LiteralPath (Join-Path $internalPath 'fourslash/tests') -PathType Container)) {
    throw "Upstream internal/fourslash/tests was not found under '$internalPath'."
}
$internalPath = [System.IO.Path]::GetFullPath($internalPath)
$tscRoot = [System.IO.Path]::GetFullPath($tscRoot)

$scratchRoot = Join-Path $parseJsRoot '.scratch'
$binRoot = Join-Path $parseJsRoot 'bin'
$samplesAreDefault = [string]::IsNullOrWhiteSpace($SamplesDir)
$samplePath = if ($samplesAreDefault) { Join-Path $scratchRoot 'samples' } else { Resolve-UserPath $SamplesDir }
$manifestPath = if ($samplesAreDefault) { Join-Path $scratchRoot 'samples-manifest.tsv' } else { Join-Path ([System.IO.Path]::GetDirectoryName($samplePath)) 'samples-manifest.tsv' }
$goReport = Join-Path $scratchRoot 'reports/go.jsonl'
$goSummary = Join-Path $scratchRoot 'reports/go-summary.json'
$compareReport = if ($Report) { Resolve-UserPath $Report } else { Join-Path $scratchRoot 'reports/compare.jsonl' }
$compareSummary = if ($JsonSummary) { Resolve-UserPath $JsonSummary } else { Join-Path $scratchRoot 'reports/compare-summary.json' }
$dumpPath = if ($DumpDir) { Resolve-UserPath $DumpDir } else { '' }
foreach ($directory in @($binRoot, $scratchRoot, [System.IO.Path]::GetDirectoryName($goReport), [System.IO.Path]::GetDirectoryName($compareReport))) {
    if ($directory) { [System.IO.Directory]::CreateDirectory($directory) | Out-Null }
}
if ($dumpPath) { [System.IO.Directory]::CreateDirectory($dumpPath) | Out-Null }

$goInfo = Get-Go127 -Explicit $Go
$goExe = $goInfo.Path
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$extractExe = Join-Path $binRoot ('parse-js-extract' + $exeSuffix)
$extractProjectDir = Join-Path $parseJsRoot 'extract'

$env:GOWORK = 'off'
$env:GOPROXY = 'off'
$env:GOSUMDB = 'off'
$env:GOTOOLCHAIN = 'local'

if (-not $SkipBuild) {
    Push-Location $extractProjectDir
    try {
        & $goExe build -trimpath -buildvcs=false -o $extractExe .
        if ($LASTEXITCODE -ne 0) {
            throw "parse-js-extract build failed with exit code $LASTEXITCODE"
        }
    }
    finally {
        Pop-Location
    }
}
if (-not (Test-Path -LiteralPath $extractExe -PathType Leaf)) {
    throw "parse-js-extract executable not found: $extractExe"
}

$extractArguments = @('-upstream', $internalPath, '-out', $samplePath, '-manifest', $manifestPath)
if ($samplesAreDefault) { $extractArguments += '-clean' }
& $extractExe @extractArguments
if ($LASTEXITCODE -ne 0) {
    throw "parse-js sample extraction failed with exit code $LASTEXITCODE"
}

$parseCorpusRoot = Join-Path $oracleRoot 'parse-corpus'
$runParseCorpus = Join-Path $parseCorpusRoot 'run-parse-corpus.ps1'
$goRunArguments = @(
    '-NoProfile', '-File', $runParseCorpus,
    '-Upstream', $internalPath,
    '-GoOnly',
    '-Root', $samplePath,
    '-Extensions', 'js,jsx,mjs,cjs',
    '-Report', $goReport,
    '-JsonSummary', $goSummary,
    '-MaxFiles', [string]$MaxFiles,
    '-ProgressEvery', [string]$ProgressEvery,
    '-TimeoutSeconds', [string]$TimeoutSeconds
)
if ($Go) { $goRunArguments += @('-Go', $Go) }
if ($SkipBuild) { $goRunArguments += '-SkipBuild' }
& pwsh @goRunArguments
if ($LASTEXITCODE -ne 0) {
    throw "parse-corpus Go baseline failed with exit code $LASTEXITCODE"
}

$probeProject = Join-Path $parseJsRoot 'ParseJsCorpusProbe/ParseJsCorpusProbe.csproj'
$probeOutputDir = Join-Path $parseJsRoot 'ParseJsCorpusProbe/bin/Release/net11.0'
$probeAppHost = Join-Path $probeOutputDir ('ParseJsCorpusProbe' + $exeSuffix)
$probeDll = Join-Path $probeOutputDir 'ParseJsCorpusProbe.dll'
if (-not $SkipBuild) {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
    & dotnet build $probeProject -c Release -m:1 -nr:false --nologo --disable-build-servers
    if ($LASTEXITCODE -ne 0) {
        throw "ParseJsCorpusProbe build failed with exit code $LASTEXITCODE"
    }
}

$goProbeExe = Join-Path $parseCorpusRoot ('bin/parse-corpus-go-probe' + $exeSuffix)
$coordinator = Join-Path $parseCorpusRoot ('bin/diff-parser' + $exeSuffix)
if (-not (Test-Path -LiteralPath $goProbeExe -PathType Leaf)) { throw "Go parser probe not found: $goProbeExe" }
if (-not (Test-Path -LiteralPath $coordinator -PathType Leaf)) { throw "Parser coordinator not found: $coordinator" }

$diffArguments = [System.Collections.Generic.List[string]]::new()
[void]$diffArguments.Add('--go-probe')
[void]$diffArguments.Add($goProbeExe)
if (Test-Path -LiteralPath $probeAppHost -PathType Leaf) {
    [void]$diffArguments.Add('--csharp-probe')
    [void]$diffArguments.Add($probeAppHost)
}
elseif (Test-Path -LiteralPath $probeDll -PathType Leaf) {
    $dotnetExe = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    [void]$diffArguments.Add('--csharp-probe')
    [void]$diffArguments.Add($dotnetExe)
    [void]$diffArguments.Add('--csharp-probe-arg')
    [void]$diffArguments.Add($probeDll)
}
else {
    throw "ParseJsCorpusProbe output not found under $probeOutputDir"
}
[void]$diffArguments.Add('--root')
[void]$diffArguments.Add('parse-js=' + $samplePath)
[void]$diffArguments.Add('--extensions')
[void]$diffArguments.Add('js,jsx,mjs,cjs')
[void]$diffArguments.Add('--max-files')
[void]$diffArguments.Add([string]$MaxFiles)
[void]$diffArguments.Add('--max-failures')
[void]$diffArguments.Add([string]$MaxFailures)
[void]$diffArguments.Add('--max-field-diffs')
[void]$diffArguments.Add([string]$MaxFieldDiffs)
[void]$diffArguments.Add('--progress-every')
[void]$diffArguments.Add([string]$ProgressEvery)
[void]$diffArguments.Add('--timeout')
[void]$diffArguments.Add("${TimeoutSeconds}s")
[void]$diffArguments.Add('--report')
[void]$diffArguments.Add($compareReport)
[void]$diffArguments.Add('--json-summary')
[void]$diffArguments.Add($compareSummary)
if ($dumpPath) {
    [void]$diffArguments.Add('--dump-dir')
    [void]$diffArguments.Add($dumpPath)
}
if ($ShowPasses) { [void]$diffArguments.Add('--verbose') }
if ($FailFast) { [void]$diffArguments.Add('--fail-fast') }

[string[]]$nativeArguments = $diffArguments.ToArray()
& $coordinator @nativeArguments
exit $LASTEXITCODE
