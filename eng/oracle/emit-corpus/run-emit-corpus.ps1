#requires -Version 7.0
# Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
# .reference/TypeScript/tsc/internal/compiler/program.go and emitter.go.
# Apache-2.0 modifications: reproducible builder and strict runner for the
# locked 282-file SourceEmitter versus Go Program.Emit corpus comparison.
[CmdletBinding()]
param(
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [string]$Upstream = '',
    [string]$Go = '',
    [string]$ReportDir = '',
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$emitCorpusRoot = $PSScriptRoot
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $emitCorpusRoot '..'))
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $emitCorpusRoot '../../..'))
. (Join-Path $oracleRoot 'scripts/common.ps1')

function Resolve-CorpusRootArgument {
    param(
        [Parameter(Mandatory = $true)][string]$Label,
        [string]$Explicit,
        [Parameter(Mandatory = $true)][string[]]$EnvironmentNames
    )
    if (-not [string]::IsNullOrWhiteSpace($Explicit)) {
        return Resolve-UserPath $Explicit
    }
    foreach ($environmentName in $EnvironmentNames) {
        $value = [System.Environment]::GetEnvironmentVariable($environmentName)
        if (-not [string]::IsNullOrWhiteSpace($value)) {
            return Resolve-UserPath $value
        }
    }
    throw "Root for '$Label' is not configured. Pass -VueRoot/-HonoRoot or set $($EnvironmentNames -join ' / ')."
}

$vuePath = Resolve-CorpusRootArgument -Label 'vue' -Explicit $VueRoot -EnvironmentNames @(
    'TSCS_EMIT_CORPUS_VUE_ROOT',
    'TSCS_PARSE_CORPUS_VUE_ROOT',
    'TSCS_PROJECT_CORPUS_VUE_ROOT'
)
$honoPath = Resolve-CorpusRootArgument -Label 'hono' -Explicit $HonoRoot -EnvironmentNames @(
    'TSCS_EMIT_CORPUS_HONO_ROOT',
    'TSCS_PARSE_CORPUS_HONO_ROOT',
    'TSCS_PROJECT_CORPUS_HONO_ROOT'
)

& (Join-Path $oracleRoot 'parse-corpus/verify-locked-corpus.ps1') `
    -Corpus all -VueRoot $vuePath -HonoRoot $honoPath -Quiet
if ($LASTEXITCODE -ne 0) {
    throw 'Locked Vue/Hono corpus validation failed.'
}

$binRoot = Join-Path $emitCorpusRoot 'bin'
$scratchRoot = Join-Path $emitCorpusRoot '.scratch'
$reportRoot = if ($ReportDir) {
    Resolve-UserPath $ReportDir
}
else {
    Join-Path $scratchRoot 'reports'
}
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$goProbe = Join-Path $binRoot ('emit-corpus-go-probe' + $exeSuffix)
$csProject = Join-Path $emitCorpusRoot 'EmitCorpusRunner/EmitCorpusRunner.csproj'
$csDll = Join-Path $emitCorpusRoot 'EmitCorpusRunner/bin/Release/net11.0/EmitCorpusRunner.dll'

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
        (Test-Path -LiteralPath (Join-Path $resolvedUpstream 'compiler/program.go') -PathType Leaf)) {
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
    # Compiler host IPC and native-path support bring these indirect modules.
    $modText = $modText.TrimEnd() + "`n`nrequire (`n`tgithub.com/Microsoft/go-winio v0.6.4 // indirect`n`tgolang.org/x/sys v0.50.0 // indirect`n)`n"
    $modFilePath = Join-Path $scratchRoot 'emit-corpus.mod'
    $sumFilePath = Join-Path $scratchRoot 'emit-corpus.sum'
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
            throw "Failed to resolve github.com/microsoft/TypeScript/tsc through $modFilePath"
        }
        $resolvedModule = [System.IO.Path]::GetFullPath(([string]($moduleOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
        if (-not $resolvedModule.Equals($expectedModule, $comparison)) {
            throw "Go module resolved to '$resolvedModule', expected explicit upstream '$expectedModule'"
        }

        $compilerOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc/internal/compiler
        if ($LASTEXITCODE -ne 0 -or -not $compilerOutput) {
            throw 'Failed to resolve internal/compiler through the generated modfile.'
        }
        $resolvedCompiler = [System.IO.Path]::GetFullPath(([string]($compilerOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
        $expectedCompiler = [System.IO.Path]::GetFullPath((Join-Path $upstreamPath 'internal/compiler')).TrimEnd('\', '/')
        if (-not $resolvedCompiler.Equals($expectedCompiler, $comparison)) {
            throw "Go internal/compiler resolved to '$resolvedCompiler', expected '$expectedCompiler'"
        }

        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $goProbe ./emit-corpus/go-probe
        if ($LASTEXITCODE -ne 0) {
            throw "emit-corpus-go-probe build failed with exit code $LASTEXITCODE"
        }
    }
    finally {
        Pop-Location
    }

    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
    & dotnet build $csProject -c Release -m:1 -nr:false --nologo --disable-build-servers -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) {
        throw "EmitCorpusRunner build failed with exit code $LASTEXITCODE"
    }

    Write-Output "Built emit-corpus Go ($($goInfo.Version)) probe and C# runner."
}

if (-not (Test-Path -LiteralPath $goProbe -PathType Leaf)) {
    throw "Go emit probe not found: $goProbe"
}
if (-not (Test-Path -LiteralPath $csDll -PathType Leaf)) {
    throw "C# emit corpus runner not found: $csDll"
}

[System.IO.Directory]::CreateDirectory($reportRoot) | Out-Null
$dotnetExe = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$runnerArguments = @(
    $csDll,
    '--vue-root', $vuePath,
    '--hono-root', $honoPath,
    '--go-probe', $goProbe,
    '--report-dir', $reportRoot
)
& $dotnetExe @runnerArguments
exit $LASTEXITCODE
