# Apache-2.0 modifications: build and run wrapper for the real Go/C# parser corpus diff.
[CmdletBinding()]
param(
    [string[]]$File = @(),
    [string[]]$Root = @(),
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [switch]$SkipManifestCheck,
    [switch]$GoOnly,
    [string]$Upstream = '',
    [string]$Go = '',
    [switch]$SkipBuild,
    [long]$MaxFiles = 0,
    [int]$MaxFailures = 20,
    [int]$MaxFieldDiffs = 20,
    [long]$ProgressEvery = 100,
    [string]$Extensions = 'ts,tsx,mts,cts',
    [string]$Report = '',
    [string]$JsonSummary = '',
    [string]$DumpDir = '',
    [int]$TimeoutSeconds = 30,
    [string[]]$ExcludeDir = @(),
    [switch]$ShowPasses,
    [switch]$FailFast
)

$ErrorActionPreference = 'Stop'
$parseCorpusRoot = $PSScriptRoot
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $parseCorpusRoot '..'))
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $parseCorpusRoot '../../..'))
. (Join-Path $oracleRoot 'scripts/common.ps1')

function Expand-PathArguments {
    param([string[]]$Values)
    $result = [System.Collections.Generic.List[string]]::new()
    foreach ($value in $Values) {
        if ($null -eq $value) { continue }
        foreach ($part in ($value -split ',')) {
            $trimmed = $part.Trim()
            if ($trimmed) { [void]$result.Add($trimmed) }
        }
    }
    return $result.ToArray()
}

$expandedFiles = @(Expand-PathArguments -Values $File)
$expandedRoots = @(Expand-PathArguments -Values $Root)
$hasExplicitRoots = $expandedRoots.Count -gt 0 -or -not [string]::IsNullOrWhiteSpace($VueRoot) -or -not [string]::IsNullOrWhiteSpace($HonoRoot)
$rootArguments = [System.Collections.Generic.List[string]]::new()
$manifestRoots = [System.Collections.Generic.List[object]]::new()

if (-not ($expandedFiles.Count -gt 0 -and -not $hasExplicitRoots)) {
    if (-not $hasExplicitRoots) {
        $vueEnvironmentRoot = [System.Environment]::GetEnvironmentVariable('TSCS_PARSE_CORPUS_VUE_ROOT')
        $honoEnvironmentRoot = [System.Environment]::GetEnvironmentVariable('TSCS_PARSE_CORPUS_HONO_ROOT')
        $missingVariables = [System.Collections.Generic.List[string]]::new()
        if ([string]::IsNullOrWhiteSpace($vueEnvironmentRoot)) { [void]$missingVariables.Add('TSCS_PARSE_CORPUS_VUE_ROOT') }
        if ([string]::IsNullOrWhiteSpace($honoEnvironmentRoot)) { [void]$missingVariables.Add('TSCS_PARSE_CORPUS_HONO_ROOT') }
        if ($missingVariables.Count -gt 0) {
            throw "No locked corpus roots configured. Pass -VueRoot and -HonoRoot, set $($missingVariables -join ' and '), or pass -Root/-File."
        }
        $vuePath = Resolve-UserPath $vueEnvironmentRoot
        $honoPath = Resolve-UserPath $honoEnvironmentRoot
        [void]$rootArguments.Add("vue=$vuePath")
        [void]$rootArguments.Add("hono=$honoPath")
        [void]$manifestRoots.Add([pscustomobject]@{ Label = 'vue'; Path = $vuePath })
        [void]$manifestRoots.Add([pscustomobject]@{ Label = 'hono'; Path = $honoPath })
    }
    else {
        if (-not [string]::IsNullOrWhiteSpace($VueRoot)) {
            $vuePath = Resolve-UserPath $VueRoot
            [void]$rootArguments.Add("vue=$vuePath")
            [void]$manifestRoots.Add([pscustomobject]@{ Label = 'vue'; Path = $vuePath })
        }
        if (-not [string]::IsNullOrWhiteSpace($HonoRoot)) {
            $honoPath = Resolve-UserPath $HonoRoot
            [void]$rootArguments.Add("hono=$honoPath")
            [void]$manifestRoots.Add([pscustomobject]@{ Label = 'hono'; Path = $honoPath })
        }
        foreach ($rootPath in $expandedRoots) {
            [void]$rootArguments.Add((Resolve-UserPath $rootPath))
        }
    }
}

if ($expandedFiles.Count -eq 0 -and $rootArguments.Count -eq 0) {
    throw 'At least one -File, -Root, -VueRoot, or -HonoRoot input is required.'
}

if ($manifestRoots.Count -gt 0 -and -not $SkipManifestCheck) {
    $verifier = Join-Path $parseCorpusRoot 'verify-locked-corpus.ps1'
    foreach ($entry in $manifestRoots) {
        $entryLabel = [string]$entry.Label
        $entryPath = [string]$entry.Path
        if ($entryLabel -eq 'vue') {
            & $verifier -Corpus 'vue' -Quiet -VueRoot $entryPath
        }
        else {
            & $verifier -Corpus 'hono' -Quiet -HonoRoot $entryPath
        }
        if ($LASTEXITCODE -ne 0) {
            throw "Locked corpus SHA256 manifest validation failed for '$entryLabel'. Run verify-locked-corpus.ps1 for details."
        }
    }
}

$binRoot = Join-Path $parseCorpusRoot 'bin'
$scratchRoot = Join-Path $parseCorpusRoot '.scratch'
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$goProbe = Join-Path $binRoot ('parse-corpus-go-probe' + $exeSuffix)
$coordinator = Join-Path $binRoot ('diff-parser' + $exeSuffix)
$csProbeDir = Join-Path $parseCorpusRoot 'ParseCorpusProbe/bin/Release/net11.0'
$csAppHost = Join-Path $csProbeDir ('ParseCorpusProbe' + $exeSuffix)
$csDll = Join-Path $csProbeDir 'ParseCorpusProbe.dll'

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
    if ($upstreamLeaf -ieq 'internal' -and (Test-Path -LiteralPath (Join-Path $resolvedUpstream 'parser/parser.go') -PathType Leaf)) {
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
    $modFilePath = Join-Path $scratchRoot 'parse-corpus.mod'
    $sumFilePath = Join-Path $scratchRoot 'parse-corpus.sum'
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
        $parserOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc/internal/parser
        if ($LASTEXITCODE -ne 0 -or -not $parserOutput) {
            throw "Failed to resolve internal/parser through $modFilePath"
        }
        $resolvedParser = [System.IO.Path]::GetFullPath(([string]($parserOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
        $expectedParser = [System.IO.Path]::GetFullPath((Join-Path $upstreamPath 'internal/parser')).TrimEnd('\', '/')
        if (-not $resolvedParser.Equals($expectedParser, $comparison)) {
            throw "Go parser resolved to '$resolvedParser', expected '$expectedParser'"
        }
        Write-Output "Verified Go parser input: $resolvedParser"

        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $goProbe ./parse-corpus/go-probe
        if ($LASTEXITCODE -ne 0) { throw "parse-corpus-go-probe build failed with exit code $LASTEXITCODE" }
        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $coordinator ./parse-corpus/diff-parser
        if ($LASTEXITCODE -ne 0) { throw "diff-parser build failed with exit code $LASTEXITCODE" }
    }
    finally {
        Pop-Location
    }

    if (-not $GoOnly) {
        $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        $env:DOTNET_NOLOGO = '1'
        $env:MSBUILDDISABLENODEREUSE = '1'
        $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
        $csProject = Join-Path $parseCorpusRoot 'ParseCorpusProbe/ParseCorpusProbe.csproj'
        & dotnet build $csProject -c Release -m:1 -nr:false --nologo --disable-build-servers
        if ($LASTEXITCODE -ne 0) { throw "ParseCorpusProbe build failed with exit code $LASTEXITCODE" }
    }

    Write-Output "Built parse-corpus tools under $binRoot"
}

if (-not (Test-Path -LiteralPath $goProbe -PathType Leaf)) { throw "Go parser probe not found: $goProbe" }
if (-not (Test-Path -LiteralPath $coordinator -PathType Leaf)) { throw "Parser coordinator not found: $coordinator" }

$runArguments = [System.Collections.Generic.List[string]]::new()
[void]$runArguments.Add('--go-probe')
[void]$runArguments.Add($goProbe)
if (-not $GoOnly) {
    if (Test-Path -LiteralPath $csAppHost -PathType Leaf) {
        [void]$runArguments.Add('--csharp-probe')
        [void]$runArguments.Add($csAppHost)
    }
    elseif (Test-Path -LiteralPath $csDll -PathType Leaf) {
        $dotnetExe = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
        [void]$runArguments.Add('--csharp-probe')
        [void]$runArguments.Add($dotnetExe)
        [void]$runArguments.Add('--csharp-probe-arg')
        [void]$runArguments.Add($csDll)
    }
    else {
        throw "C# parser probe output not found under $csProbeDir"
    }
}
foreach ($filePath in $expandedFiles) {
    [void]$runArguments.Add('--file')
    [void]$runArguments.Add((Resolve-UserPath $filePath))
}
foreach ($rootArgument in $rootArguments) {
    [void]$runArguments.Add('--root')
    [void]$runArguments.Add($rootArgument)
}
[void]$runArguments.Add('--extensions')
[void]$runArguments.Add($Extensions)
[void]$runArguments.Add('--max-files')
[void]$runArguments.Add([string]$MaxFiles)
[void]$runArguments.Add('--max-failures')
[void]$runArguments.Add([string]$MaxFailures)
[void]$runArguments.Add('--max-field-diffs')
[void]$runArguments.Add([string]$MaxFieldDiffs)
[void]$runArguments.Add('--progress-every')
[void]$runArguments.Add([string]$ProgressEvery)
[void]$runArguments.Add('--timeout')
[void]$runArguments.Add("${TimeoutSeconds}s")
if ($Report) {
    [void]$runArguments.Add('--report')
    [void]$runArguments.Add((Resolve-UserPath $Report))
}
if ($JsonSummary) {
    [void]$runArguments.Add('--json-summary')
    [void]$runArguments.Add((Resolve-UserPath $JsonSummary))
}
if ($DumpDir) {
    [void]$runArguments.Add('--dump-dir')
    [void]$runArguments.Add((Resolve-UserPath $DumpDir))
}
foreach ($directoryName in $ExcludeDir) {
    [void]$runArguments.Add('--exclude-dir')
    [void]$runArguments.Add([string]$directoryName)
}
if ($ShowPasses) { [void]$runArguments.Add('--verbose') }
if ($FailFast) { [void]$runArguments.Add('--fail-fast') }

[string[]]$nativeArguments = $runArguments.ToArray()
& $coordinator @nativeArguments
exit $LASTEXITCODE
