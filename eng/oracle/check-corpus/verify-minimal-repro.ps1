# Apache-2.0 modifications of microsoft/TypeScript v7.1.2
# (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
# Verifies that the committed single-file fixture reproduces the exact C#
# checker diagnostic-entry unsupported branch recorded by the progress probe.
[CmdletBinding()]
param(
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$checkCorpusRoot = $PSScriptRoot
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $checkCorpusRoot '..'))
. (Join-Path $oracleRoot 'scripts/common.ps1')

$projectPath = Join-Path $checkCorpusRoot 'CheckCorpusProgramProbe/CheckCorpusProgramProbe.csproj'
if (-not $SkipBuild) {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
    & dotnet build $projectPath -c Release -m:1 -nr:false --nologo --disable-build-servers
    if ($LASTEXITCODE -ne 0) {
        throw "CheckCorpusProgramProbe build failed with exit code $LASTEXITCODE"
    }
}

$outputDirectory = Join-Path $checkCorpusRoot 'CheckCorpusProgramProbe/bin/Release/net11.0'
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$appHost = Join-Path $outputDirectory ('CheckCorpusProgramProbe' + $exeSuffix)
$probeDll = Join-Path $outputDirectory 'CheckCorpusProgramProbe.dll'
if (Test-Path -LiteralPath $appHost -PathType Leaf) {
    $runPath = $appHost
    $leadingArguments = @()
}
elseif (Test-Path -LiteralPath $probeDll -PathType Leaf) {
    $runPath = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    $leadingArguments = @($probeDll)
}
else {
    throw 'CheckCorpusProgramProbe output not found.'
}

$fixtureRoot = Resolve-UserPath (Join-Path $checkCorpusRoot 'minimal-repro/source-diagnostic-entry')
$reportRoot = Join-Path $checkCorpusRoot 'artifacts/reports'
[System.IO.Directory]::CreateDirectory($reportRoot) | Out-Null
$reportPath = Join-Path $reportRoot 'csharp-minimal-repro.json'
$probeArguments = @($leadingArguments) + @('--label', 'minimal-repro', '--root', $fixtureRoot)
$result = Invoke-CapturedProcess -Path $runPath -ArgumentList $probeArguments -WorkingDirectory $checkCorpusRoot -TimeoutSeconds 60
if ($result.StdoutBytes.Count -gt 0) {
    [System.IO.File]::WriteAllBytes($reportPath, [byte[]]$result.StdoutBytes)
}
if ($result.ExitCode -ne 0) {
    throw "Minimal reproduction probe failed with exit code $($result.ExitCode): $($result.Stderr.Trim())"
}

$report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
$corpus = @($report.corpora)[0]
if ([int]$report.schemaVersion -ne 1 -or
    $report.kind -cne 'tscs-check-corpus-csharp-progress' -or
    $report.measurement.mode -cne 'single-project' -or
    $corpus.label -cne 'minimal-repro' -or
    $corpus.outcome -cne 'unsupported' -or
    $corpus.semanticComplete -ne $false -or
    [int]$corpus.graphLoad.fileCount -ne 1 -or
    $corpus.checker.created -ne $true -or
    $corpus.checker.cacheReused -ne $true -or
    $corpus.globalDiagnostics.succeeded -ne $true -or
    [int]$corpus.globalDiagnostics.count -ne 0 -or
    $corpus.sourceDiagnosticEntry.attempted -ne $true -or
    $corpus.sourceDiagnosticEntry.succeeded -ne $false -or
    $corpus.sourceDiagnosticEntry.sourceFile -cne '<ROOT>/src/index.ts' -or
    [int]$corpus.sourceCheckSweep.totalNonDeclarationFiles -ne 1 -or
    [int]$corpus.sourceCheckSweep.checkedFiles -ne 0 -or
    [int]$corpus.sourceCheckSweep.unsupportedFiles -ne 1 -or
    [int]$corpus.sourceCheckSweep.unexpectedFailureFiles -ne 0 -or
    $corpus.sourceCheckSweep.completed -ne $false -or
    $corpus.failure.stage -cne 'sourceDiagnosticEntry' -or
    $corpus.failure.classification -cne 'unsupported_source_check' -or
    $corpus.failure.method -cne 'TypeScriptCS.Checker.Checker.CheckGrammarModifiersForSlice' -or
    [int]$corpus.failure.line -ne 398 -or
    $corpus.failure.branch -cne 'checkGrammarModifiers for variable statements is outside the Checker/SourceChecking slice.') {
    throw 'Minimal reproduction did not produce the expected classified failure.'
}

$stages = @{}
foreach ($stage in @($corpus.stages)) {
    $stages[[string]$stage.name] = [string]$stage.status
}
if ($stages['checkerCreate'] -cne 'passed' -or
    $stages['globalMergeAndAugmentation'] -cne 'passed' -or
    $stages['globalDiagnostics'] -cne 'passed' -or
    $stages['sourceDiagnosticEntry'] -cne 'unsupported' -or
    $stages['sourceCheckSweep'] -cne 'unsupported') {
    throw 'Minimal reproduction stages did not reach the expected diagnostic boundary.'
}

Write-Output 'CHECK_CORPUS_CSHARP_MINIMAL_REPRO_OK label=minimal-repro files=1 checkerCreated=true stage=sourceDiagnosticEntry classification=unsupported_source_check method=TypeScriptCS.Checker.Checker.CheckGrammarModifiersForSlice'
