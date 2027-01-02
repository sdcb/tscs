#requires -Version 7.0
<#
.SYNOPSIS
Runs the strict single-file SourceChecker smoke comparison against the real Go Program.

.DESCRIPTION
Builds an isolated Go probe over the explicit read-only TypeScript Go source tree,
builds the CheckSmoke project against the real Core project, runs every fixture through
public SourceChecker.CheckSourceFile and the Go probe, and reports passed, unsupported,
wrongResult (including falseSuccesses), and goDifference counts.

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
#>
[CmdletBinding()]
param(
    [string]$Upstream = '',
    [string]$Go = '',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [ValidateSet('full', 'baseline', 'expanded')]
    [string]$Suite = 'full',
    [switch]$SkipBuild,
    [string]$ReportPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$smokeRoot = [System.IO.Path]::GetFullPath($PSScriptRoot)
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $smokeRoot '..'))
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $smokeRoot '../../..'))
. (Join-Path $oracleRoot 'scripts/common.ps1')

function Test-UpstreamInternal {
    param([Parameter(Mandatory = $true)][string]$Path)
    return (Test-Path -LiteralPath (Join-Path $Path 'compiler/program.go') -PathType Leaf)
}

$selected = ''
if (-not [string]::IsNullOrWhiteSpace($Upstream)) {
    $selected = Resolve-UserPath $Upstream
}
else {
    $defaults = @(
        [System.IO.Path]::GetFullPath((Join-Path $repoRoot '../upstream/tsc/internal')),
        [System.IO.Path]::GetFullPath((Join-Path $repoRoot '.reference/TypeScript/tsc/internal'))
    )
    foreach ($candidate in $defaults) {
        if (Test-UpstreamInternal $candidate) {
            $selected = $candidate
            break
        }
    }
    if (-not $selected) {
        throw 'Upstream Go source was not found. Pass -Upstream <tsc/internal>; expected .reference/TypeScript/tsc/internal or a sibling upstream/tsc/internal.'
    }
}

$upstreamInternal = ''
$upstreamRoot = ''
if (Test-UpstreamInternal $selected) {
    $upstreamInternal = [System.IO.Path]::GetFullPath($selected)
    $upstreamRoot = [System.IO.Path]::GetFullPath((Join-Path $upstreamInternal '..'))
}
else {
    $upstreamRoot = [System.IO.Path]::GetFullPath($selected)
    $upstreamInternal = [System.IO.Path]::GetFullPath((Join-Path $upstreamRoot 'internal'))
}

if (-not (Test-UpstreamInternal $upstreamInternal)) {
    throw "Upstream internal/compiler/program.go was not found under '$selected'."
}
$requiredUpstreamFiles = @(
    (Join-Path $upstreamRoot 'go.sum'),
    (Join-Path $upstreamInternal 'checker/checker.go'),
    (Join-Path $upstreamInternal 'vfs/vfstest/vfstest.go')
)
foreach ($requiredFile in $requiredUpstreamFiles) {
    if (-not (Test-Path -LiteralPath $requiredFile -PathType Leaf)) {
        throw "Required upstream file was not found: $requiredFile"
    }
}

$goInfo = Get-Go127 -Explicit $Go
$goExe = [string]$goInfo.Path
$goVersion = [string]$goInfo.Version
Write-Output "check-smoke: using $goVersion from the verified Go 1.27+ toolchain."

$binRoot = Join-Path $smokeRoot 'bin'
$scratchRoot = Join-Path $smokeRoot '.scratch/go-probe'
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$goProbe = Join-Path $binRoot ('check-smoke-go-probe' + $exeSuffix)
$projectPath = Join-Path $smokeRoot 'CheckSmoke/CheckSmoke.csproj'
$checkSmokeDll = Join-Path $smokeRoot ("CheckSmoke/bin/$Configuration/net11.0/CheckSmoke.dll")

if (-not $SkipBuild) {
    [System.IO.Directory]::CreateDirectory($binRoot) | Out-Null
    [System.IO.Directory]::CreateDirectory($scratchRoot) | Out-Null

    Copy-Item -LiteralPath (Join-Path $smokeRoot 'go-probe/main.go') -Destination (Join-Path $scratchRoot 'main.go') -Force
    Copy-Item -LiteralPath (Join-Path $upstreamRoot 'go.sum') -Destination (Join-Path $scratchRoot 'go.sum') -Force

    $replaceTarget = $upstreamRoot.Replace('\', '/')
    $modLines = @(
        'module github.com/microsoft/TypeScript/tsc/checksmoke',
        '',
        'go 1.27',
        '',
        'require (',
        '    github.com/microsoft/TypeScript/tsc v0.0.0',
        '    github.com/Microsoft/go-winio v0.6.4 // indirect',
        '    github.com/klauspost/cpuid/v2 v2.2.10 // indirect',
        '    github.com/zeebo/xxh3 v1.1.0 // indirect',
        '    golang.org/x/sync v0.25.0 // indirect',
        '    golang.org/x/sys v0.50.0 // indirect',
        '    golang.org/x/text v0.44.0 // indirect',
        ')',
        '',
        ('replace github.com/microsoft/TypeScript/tsc => ' + $replaceTarget)
    )
    $lf = [string][char]10
    $goModText = ($modLines -join $lf) + $lf
    [System.IO.File]::WriteAllText(
        (Join-Path $scratchRoot 'go.mod'),
        $goModText,
        [System.Text.UTF8Encoding]::new($false))

    $environmentNames = @('GOWORK', 'GOPROXY', 'GOSUMDB', 'GOTOOLCHAIN')
    $previousEnvironment = @{}
    foreach ($name in $environmentNames) {
        $previousEnvironment[$name] = [System.Environment]::GetEnvironmentVariable($name, 'Process')
    }

    try {
        $env:GOWORK = 'off'
        $env:GOPROXY = 'off'
        $env:GOSUMDB = 'off'
        $env:GOTOOLCHAIN = 'local'

        Push-Location -LiteralPath $scratchRoot
        try {
            $compilerOutput = & $goExe list -mod=readonly -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc/internal/compiler
            $listExitCode = $LASTEXITCODE
            if ($listExitCode -ne 0 -or $null -eq $compilerOutput) {
                throw "Go module resolution failed for internal/compiler with exit code $listExitCode."
            }

            $resolvedCompiler = [System.IO.Path]::GetFullPath(
                ([string]($compilerOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
            $expectedCompiler = [System.IO.Path]::GetFullPath(
                (Join-Path $upstreamInternal 'compiler')).TrimEnd('\', '/')
            $comparison = if ($env:OS -eq 'Windows_NT') {
                [System.StringComparison]::OrdinalIgnoreCase
            }
            else {
                [System.StringComparison]::Ordinal
            }
            if (-not $resolvedCompiler.Equals($expectedCompiler, $comparison)) {
                throw "Go resolved internal/compiler to '$resolvedCompiler' instead of '$expectedCompiler'."
            }

            & $goExe build -mod=readonly -trimpath -buildvcs=false -o $goProbe .
            if ($LASTEXITCODE -ne 0) {
                throw "Go probe build failed with exit code $LASTEXITCODE."
            }
        }
        finally {
            Pop-Location
        }
    }
    finally {
        foreach ($name in $environmentNames) {
            [System.Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process')
        }
    }

    & dotnet build $projectPath -c $Configuration -m:1 -nr:false --nologo -v:minimal
    if ($LASTEXITCODE -ne 0) {
        throw "CheckSmoke build failed with exit code $LASTEXITCODE."
    }
}

if (-not (Test-Path -LiteralPath $goProbe -PathType Leaf)) {
    throw "Go probe executable was not found: $goProbe. Run without -SkipBuild."
}
if (-not (Test-Path -LiteralPath $checkSmokeDll -PathType Leaf)) {
    throw "CheckSmoke assembly was not found: $checkSmokeDll. Run without -SkipBuild."
}

$runnerArguments = @($checkSmokeDll, '--go-probe', $goProbe, '--suite', $Suite)
if (-not [string]::IsNullOrWhiteSpace($ReportPath)) {
    $runnerArguments += @('--report', (Resolve-UserPath $ReportPath))
}

& dotnet @runnerArguments
$runnerExitCode = $LASTEXITCODE
exit $runnerExitCode
