# Apache-2.0 modifications: build and run wrapper for the real Go/C# Binder
# corpus differential over the shared parse-corpus manifests.
[CmdletBinding()]
param(
    [string[]]$File = @(),
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [switch]$SkipManifestCheck,
    [string]$Upstream = '',
    [string]$Go = '',
    [switch]$SkipBuild,
    [long]$MaxFiles = 0,
    [int]$MaxFailures = 20,
    [int]$MaxFieldDiffs = 20,
    [long]$ProgressEvery = 50,
    [string]$Report = '',
    [string]$JsonSummary = '',
    [string]$DumpDir = '',
    [int]$TimeoutSeconds = 30,
    [switch]$ShowPasses,
    [switch]$FailFast
)

$ErrorActionPreference = 'Stop'
$scriptRoot = $PSScriptRoot
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $scriptRoot '..'))
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $scriptRoot '../../..'))
$parseCorpusRoot = Join-Path $oracleRoot 'parse-corpus'
. (Join-Path $oracleRoot 'scripts/common.ps1')

if ($TimeoutSeconds -le 0) { throw 'TimeoutSeconds must be positive.' }
if ($MaxFiles -lt 0) { throw 'MaxFiles must be zero or positive.' }
if ($MaxFailures -lt -1) { throw 'MaxFailures must be -1 or non-negative.' }
if ($MaxFieldDiffs -lt -1) { throw 'MaxFieldDiffs must be -1 or non-negative.' }

$expandedFiles = [System.Collections.Generic.List[string]]::new()
foreach ($value in $File) {
    if ($null -eq $value) { continue }
    foreach ($part in ($value -split ',')) {
        $trimmed = $part.Trim()
        if ($trimmed) { [void]$expandedFiles.Add($trimmed) }
    }
}

$explicitRoots = -not [string]::IsNullOrWhiteSpace($VueRoot) -or -not [string]::IsNullOrWhiteSpace($HonoRoot)
$manifestRoots = [System.Collections.Generic.List[object]]::new()
if ($expandedFiles.Count -eq 0 -or $explicitRoots) {
    $vueEnvironmentRoot = [System.Environment]::GetEnvironmentVariable('TSCS_PARSE_CORPUS_VUE_ROOT')
    $honoEnvironmentRoot = [System.Environment]::GetEnvironmentVariable('TSCS_PARSE_CORPUS_HONO_ROOT')
    $vueConfigured = if (-not [string]::IsNullOrWhiteSpace($VueRoot)) { $VueRoot } else { $vueEnvironmentRoot }
    $honoConfigured = if (-not [string]::IsNullOrWhiteSpace($HonoRoot)) { $HonoRoot } else { $honoEnvironmentRoot }
    $missing = [System.Collections.Generic.List[string]]::new()
    if ([string]::IsNullOrWhiteSpace($vueConfigured)) { [void]$missing.Add('vue') }
    if ([string]::IsNullOrWhiteSpace($honoConfigured)) { [void]$missing.Add('hono') }
    if ($missing.Count -gt 0) {
        throw "No locked corpus roots configured for: $($missing -join ', '). Pass -VueRoot and -HonoRoot, set TSCS_PARSE_CORPUS_VUE_ROOT and TSCS_PARSE_CORPUS_HONO_ROOT, or pass -File."
    }
    [void]$manifestRoots.Add([pscustomobject]@{ Label = 'vue'; Path = (Resolve-UserPath $vueConfigured) })
    [void]$manifestRoots.Add([pscustomobject]@{ Label = 'hono'; Path = (Resolve-UserPath $honoConfigured) })
}

if ($expandedFiles.Count -eq 0 -and $manifestRoots.Count -eq 0) {
    throw 'At least one -File, -VueRoot, or -HonoRoot input is required.'
}

if ($manifestRoots.Count -gt 0 -and -not $SkipManifestCheck) {
    $verifier = Join-Path $parseCorpusRoot 'verify-locked-corpus.ps1'
    foreach ($entry in $manifestRoots) {
        if ($entry.Label -eq 'vue') {
            & $verifier -Corpus 'vue' -Quiet -VueRoot $entry.Path
        }
        else {
            & $verifier -Corpus 'hono' -Quiet -HonoRoot $entry.Path
        }
        if ($LASTEXITCODE -ne 0) {
            throw "Locked corpus SHA256 manifest validation failed for '$($entry.Label)'."
        }
    }
}

$binRoot = Join-Path $scriptRoot 'bin'
$scratchRoot = Join-Path $scriptRoot '.scratch'
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$goProbe = Join-Path $binRoot ('bind-corpus-go-probe' + $exeSuffix)
$coordinator = Join-Path $binRoot ('diff-binder' + $exeSuffix)
$csProbeDir = Join-Path $scriptRoot 'BindCorpusProbe/bin/Release/net11.0'
$csAppHost = Join-Path $csProbeDir ('BindCorpusProbe' + $exeSuffix)
$csDll = Join-Path $csProbeDir 'BindCorpusProbe.dll'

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
    if ($upstreamLeaf -ieq 'internal' -and (Test-Path -LiteralPath (Join-Path $resolvedUpstream 'binder/binder.go') -PathType Leaf)) {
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
    $modFilePath = Join-Path $scratchRoot 'bind-corpus.mod'
    $sumFilePath = Join-Path $scratchRoot 'bind-corpus.sum'
    [System.IO.File]::WriteAllText($modFilePath, $modText, [System.Text.UTF8Encoding]::new($false))
    Copy-Item -LiteralPath (Join-Path $oracleRoot 'go.sum') -Destination $sumFilePath -Force

    $env:GOWORK = 'off'
    $env:GOPROXY = 'off'
    $env:GOSUMDB = 'off'
    $env:GOTOOLCHAIN = 'local'
    Push-Location $oracleRoot
    try {
        $expectedModule = [System.IO.Path]::GetFullPath($upstreamPath).TrimEnd('\', '/').Replace('\', '/')
        $moduleOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -m -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc
        if ($LASTEXITCODE -ne 0 -or -not $moduleOutput) {
            throw "Failed to resolve github.com/microsoft/TypeScript/tsc through $modFilePath"
        }
        $resolvedModule = [System.IO.Path]::GetFullPath(([string]($moduleOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/').Replace('\', '/')
        if ($resolvedModule -ine $expectedModule) {
            throw "Go module resolved to '$resolvedModule', expected explicit upstream '$expectedModule'"
        }
        $binderOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc/internal/binder
        if ($LASTEXITCODE -ne 0 -or -not $binderOutput) {
            throw "Failed to resolve internal/binder through $modFilePath"
        }
        $resolvedBinder = [System.IO.Path]::GetFullPath(([string]($binderOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/').Replace('\', '/')
        $expectedBinder = [System.IO.Path]::GetFullPath((Join-Path $upstreamPath 'internal/binder')).TrimEnd('\', '/').Replace('\', '/')
        if ($resolvedBinder -ine $expectedBinder) {
            throw "Go binder resolved to '$resolvedBinder', expected '$expectedBinder'"
        }
        Write-Output "Verified Go binder input: $resolvedBinder"

        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $goProbe ./bind-corpus/go-probe
        if ($LASTEXITCODE -ne 0) { throw "bind-corpus-go-probe build failed with exit code $LASTEXITCODE" }
        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $coordinator ./bind-corpus/diff-binder
        if ($LASTEXITCODE -ne 0) { throw "diff-binder build failed with exit code $LASTEXITCODE" }
    }
    finally {
        Pop-Location
    }

    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
    $csProject = Join-Path $scriptRoot 'BindCorpusProbe/BindCorpusProbe.csproj'
    & dotnet build $csProject -c Release -m:1 -nr:false --nologo --disable-build-servers
    if ($LASTEXITCODE -ne 0) { throw "BindCorpusProbe build failed with exit code $LASTEXITCODE" }
    Write-Output "Built bind-corpus tools under $binRoot"
}

if (-not (Test-Path -LiteralPath $goProbe -PathType Leaf)) { throw "Go binder probe not found: $goProbe" }
if (-not (Test-Path -LiteralPath $coordinator -PathType Leaf)) { throw "Binder coordinator not found: $coordinator" }
if (-not (Test-Path -LiteralPath $csAppHost -PathType Leaf) -and -not (Test-Path -LiteralPath $csDll -PathType Leaf)) {
    throw "C# binder probe output not found under $csProbeDir"
}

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
foreach ($filePath in $expandedFiles) {
    [void]$runArguments.Add('--file')
    [void]$runArguments.Add((Resolve-UserPath $filePath))
}
foreach ($entry in $manifestRoots) {
    $manifestPath = Join-Path $parseCorpusRoot "locked-corpus/$($entry.Label).sha256"
    [void]$runArguments.Add('--manifest')
    [void]$runArguments.Add("$($entry.Label)=$manifestPath")
    [void]$runArguments.Add('--root')
    [void]$runArguments.Add("$($entry.Label)=$($entry.Path)")
}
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
if ($ShowPasses) { [void]$runArguments.Add('--verbose') }
if ($FailFast) { [void]$runArguments.Add('--fail-fast') }

[string[]]$nativeArguments = $runArguments.ToArray()
& $coordinator @nativeArguments
exit $LASTEXITCODE
