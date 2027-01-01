# Apache-2.0 modifications: original build and run wrapper for the scanner corpus diff.
param(
    [Parameter(Mandatory = $true)][string[]]$Root,
    [string]$Upstream = '',
    [string]$Go = '',
    [switch]$SkipBuild,
    [long]$MaxFiles = 0,
    [int]$MaxFailures = 20,
    [int]$MaxFieldDiffs = 10,
    [long]$ProgressEvery = 100,
    [string]$Extensions = 'ts,tsx,mts,cts',
    [string]$Rescan = 'none',
    [string]$JsonSummary = '',
    [string[]]$ExcludeDir = @(),
    [switch]$ShowPasses,
    [switch]$FailFast
)

$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$commonPath = Join-Path $oracleRoot 'scripts/common.ps1'
. $commonPath

$corpusRoot = $PSScriptRoot
$binRoot = Join-Path $corpusRoot 'bin'
$scratchRoot = Join-Path $corpusRoot '.scratch'
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$goProbe = Join-Path $binRoot ('corpus-go-probe' + $exeSuffix)
$coordinator = Join-Path $binRoot ('diff-corpus' + $exeSuffix)
$csProbeDir = Join-Path $corpusRoot 'csharp-probe/bin/Release/net11.0'
$csAppHost = Join-Path $csProbeDir ('ScannerCorpusProbe' + $exeSuffix)
$csDll = Join-Path $csProbeDir 'ScannerCorpusProbe.dll'

if (-not $SkipBuild) {
    if (-not $Upstream) { $Upstream = Get-DefaultUpstream }
    $upstreamPath = Resolve-UserPath $Upstream
    & (Join-Path $oracleRoot 'scripts/verify-upstream.ps1') -Upstream $upstreamPath -Quiet

    $goInfo = Get-Go127 -Explicit $Go
    $goExe = $goInfo.Path
    [System.IO.Directory]::CreateDirectory($binRoot) | Out-Null
    [System.IO.Directory]::CreateDirectory($scratchRoot) | Out-Null

    $modText = Get-Content -LiteralPath (Join-Path $oracleRoot 'go.mod') -Raw
    $replaceTarget = $upstreamPath.Replace('\', '/')
    $modText = $modText -replace '(?m)^replace github\.com/microsoft/TypeScript/tsc => .+$', "replace github.com/microsoft/TypeScript/tsc => $replaceTarget"
    $modFilePath = Join-Path $scratchRoot 'scanner-corpus.mod'
    $sumFilePath = Join-Path $scratchRoot 'scanner-corpus.sum'
    [System.IO.File]::WriteAllText($modFilePath, $modText, [System.Text.UTF8Encoding]::new($false))
    Copy-Item -LiteralPath (Join-Path $oracleRoot 'go.sum') -Destination $sumFilePath -Force

    $env:GOWORK = 'off'
    $env:GOPROXY = 'off'
    $env:GOSUMDB = 'off'
    $env:GOTOOLCHAIN = 'local'

    Push-Location $oracleRoot
    try {
        $expectedModule = [System.IO.Path]::GetFullPath($upstreamPath).TrimEnd('\', '/')
        $moduleOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -m -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc
        if ($LASTEXITCODE -ne 0 -or -not $moduleOutput) {
            throw "Failed to resolve github.com/microsoft/TypeScript/tsc through $modFilePath"
        }
        $resolvedModule = [System.IO.Path]::GetFullPath(([string]($moduleOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
        $comparison = if ($env:OS -eq 'Windows_NT') { [System.StringComparison]::OrdinalIgnoreCase } else { [System.StringComparison]::Ordinal }
        if (-not $resolvedModule.Equals($expectedModule, $comparison)) {
            throw "Go module resolved to '$resolvedModule', expected explicit upstream '$expectedModule'"
        }
        $scannerOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc/internal/scanner
        if ($LASTEXITCODE -ne 0 -or -not $scannerOutput) {
            throw "Failed to resolve internal/scanner through $modFilePath"
        }
        $resolvedScanner = [System.IO.Path]::GetFullPath(([string]($scannerOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
        $expectedScanner = [System.IO.Path]::GetFullPath((Join-Path $upstreamPath 'internal/scanner')).TrimEnd('\', '/')
        if (-not $resolvedScanner.Equals($expectedScanner, $comparison)) {
            throw "Go scanner resolved to '$resolvedScanner', expected '$expectedScanner'"
        }
        Write-Output "Verified Go scanner input: $resolvedScanner"

        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $goProbe ./corpus/go-probe
        if ($LASTEXITCODE -ne 0) { throw "corpus-go-probe build failed with exit code $LASTEXITCODE" }
        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $coordinator ./corpus/diff-corpus
        if ($LASTEXITCODE -ne 0) { throw "diff-corpus build failed with exit code $LASTEXITCODE" }
    } finally {
        Pop-Location
    }

    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
    $csProject = Join-Path $corpusRoot 'csharp-probe/ScannerCorpusProbe.csproj'
    & dotnet build $csProject -c Release -m:1 -nr:false --nologo --disable-build-servers
    if ($LASTEXITCODE -ne 0) { throw "C# corpus probe build failed with exit code $LASTEXITCODE" }
    Write-Output "Built corpus probes and coordinator under $binRoot"
}

if (-not (Test-Path -LiteralPath $goProbe -PathType Leaf)) { throw "Go corpus probe not found: $goProbe" }
if (-not (Test-Path -LiteralPath $coordinator -PathType Leaf)) { throw "Corpus coordinator not found: $coordinator" }

$runArguments = [System.Collections.Generic.List[string]]::new()
$runArguments.Add('--go-probe')
$runArguments.Add($goProbe)
if (Test-Path -LiteralPath $csAppHost -PathType Leaf) {
    $runArguments.Add('--csharp-probe')
    $runArguments.Add($csAppHost)
} elseif (Test-Path -LiteralPath $csDll -PathType Leaf) {
    $runArguments.Add('--csharp-probe')
    $runArguments.Add((Get-Command dotnet -CommandType Application | Select-Object -First 1).Source)
    $runArguments.Add('--csharp-probe-arg')
    $runArguments.Add($csDll)
} else {
    throw "C# corpus probe output not found under $csProbeDir"
}
foreach ($rootPath in $Root) {
    $runArguments.Add('--root')
    $runArguments.Add((Resolve-UserPath $rootPath))
}
$runArguments.Add('--extensions')
$runArguments.Add($Extensions)
$runArguments.Add('--max-files')
$runArguments.Add([string]$MaxFiles)
$runArguments.Add('--max-failures')
$runArguments.Add([string]$MaxFailures)
$runArguments.Add('--max-field-diffs')
$runArguments.Add([string]$MaxFieldDiffs)
$runArguments.Add('--progress-every')
$runArguments.Add([string]$ProgressEvery)
$runArguments.Add('--rescan')
$runArguments.Add($Rescan)
if ($JsonSummary) {
    $runArguments.Add('--json-summary')
    $runArguments.Add((Resolve-UserPath $JsonSummary))
}
foreach ($directoryName in $ExcludeDir) {
    $runArguments.Add('--exclude-dir')
    $runArguments.Add($directoryName)
}
if ($ShowPasses) { $runArguments.Add('--verbose') }
if ($FailFast) { $runArguments.Add('--fail-fast') }

[string[]]$nativeArguments = $runArguments.ToArray()
& $coordinator @nativeArguments
exit $LASTEXITCODE
