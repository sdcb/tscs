# Apache-2.0 modifications of microsoft/TypeScript v7.1.2
# (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
# Optional full-program per-file binding differential. Reuses the existing
# bind-corpus Go/C# probes and coordinator without copying their snapshot code.
[CmdletBinding()]
param(
    [ValidateSet('all', 'vue', 'hono')]
    [string]$Corpus = 'all',
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [Parameter(Mandatory = $true)][string]$Upstream,
    [string]$Go = '',
    [Parameter(Mandatory = $true)][string]$ReportDir,
    [int]$TimeoutSeconds = 30,
    [int]$MaxFieldDiffs = 20,
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$graphCorpusRoot = $PSScriptRoot
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $graphCorpusRoot '..'))
. (Join-Path $oracleRoot 'scripts/common.ps1')

function Resolve-BindRoot {
    param(
        [Parameter(Mandatory = $true)][string]$Label,
        [string]$Explicit
    )
    if ([string]::IsNullOrWhiteSpace($Explicit)) {
        throw "-Bind requires a configured root for '$Label'; invoke through run-graph-corpus.ps1 -Bind."
    }
    return Resolve-UserPath $Explicit
}

function Get-Sha256Lower {
    param([Parameter(Mandatory = $true)][string]$Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Write-BindManifest {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][object[]]$Entries
    )
    $lines = [System.Collections.Generic.List[string]]::new()
    foreach ($entry in $Entries) {
        $hash = Get-Sha256Lower -Path $entry.FullPath
        [void]$lines.Add("$hash  $($entry.Relative)")
    }
    $newline = [string][char]10
    $text = ($lines.ToArray() -join $newline) + $newline
    [System.IO.File]::WriteAllText($Path, $text, [System.Text.UTF8Encoding]::new($false))
}

$selectedLabels = if ($Corpus -eq 'all') { @('vue', 'hono') } else { @($Corpus) }
$roots = @{}
if ($selectedLabels -contains 'vue') {
    $roots['vue'] = Resolve-BindRoot -Label 'vue' -Explicit $VueRoot
}
if ($selectedLabels -contains 'hono') {
    $roots['hono'] = Resolve-BindRoot -Label 'hono' -Explicit $HonoRoot
}

$resolvedUpstream = Resolve-UserPath $Upstream
$upstreamLeaf = [System.IO.Path]::GetFileName($resolvedUpstream.TrimEnd('\', '/'))
$upstreamPath = if ($upstreamLeaf -ieq 'internal' -and
    (Test-Path -LiteralPath (Join-Path $resolvedUpstream 'binder/binder.go') -PathType Leaf)) {
    [System.IO.Path]::GetFullPath((Join-Path $resolvedUpstream '..'))
}
else {
    $resolvedUpstream
}
$bundledRoot = Join-Path $upstreamPath 'internal/bundled/libs'
if (-not (Test-Path -LiteralPath $bundledRoot -PathType Container)) {
    throw "Bundled library root not found under the explicit upstream checkout: $bundledRoot"
}

$binRoot = Join-Path $graphCorpusRoot 'bin'
$scratchRoot = Join-Path $graphCorpusRoot '.scratch'
$exeSuffix = if ($env:OS -eq 'Windows_NT') { '.exe' } else { '' }
$bindGoProbe = Join-Path $binRoot ('bind-corpus-go-probe' + $exeSuffix)
$bindCoordinator = Join-Path $binRoot ('bind-corpus-diff-binder' + $exeSuffix)
$bindArtifacts = Join-Path $scratchRoot 'bind-corpus-csharp'
$bindAppHost = Join-Path $bindArtifacts ('bin/BindCorpusProbe/release/BindCorpusProbe' + $exeSuffix)
$bindDll = Join-Path $bindArtifacts 'bin/BindCorpusProbe/release/BindCorpusProbe.dll'

if (-not $SkipBuild) {
    $goInfo = Get-Go127 -Explicit $Go
    $goExe = $goInfo.Path
    $modFilePath = Join-Path $scratchRoot 'graph-corpus.mod'
    $sumFilePath = Join-Path $scratchRoot 'graph-corpus.sum'
    if (-not (Test-Path -LiteralPath $modFilePath -PathType Leaf)) {
        throw "Generated graph-corpus modfile is missing. Run without -SkipBuild first."
    }
    if (-not (Test-Path -LiteralPath $sumFilePath -PathType Leaf)) {
        throw "Generated graph-corpus sumfile is missing. Run without -SkipBuild first."
    }
    [System.IO.Directory]::CreateDirectory($binRoot) | Out-Null
    [System.IO.Directory]::CreateDirectory($scratchRoot) | Out-Null

    $env:GOWORK = 'off'
    $env:GOPROXY = 'off'
    $env:GOSUMDB = 'off'
    $env:GOTOOLCHAIN = 'local'
    Push-Location $oracleRoot
    try {
        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $bindGoProbe ./bind-corpus/go-probe
        if ($LASTEXITCODE -ne 0) { throw "bind-corpus-go-probe build failed with exit code $LASTEXITCODE" }
        & $goExe build -mod=readonly "-modfile=$modFilePath" -trimpath -buildvcs=false -o $bindCoordinator ./bind-corpus/diff-binder
        if ($LASTEXITCODE -ne 0) { throw "bind-corpus diff-binder build failed with exit code $LASTEXITCODE" }
    }
    finally {
        Pop-Location
    }

    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
    $bindProject = Join-Path $oracleRoot 'bind-corpus/BindCorpusProbe/BindCorpusProbe.csproj'
    & dotnet build $bindProject -c Release -m:1 -nr:false --nologo --disable-build-servers --artifacts-path $bindArtifacts
    if ($LASTEXITCODE -ne 0) { throw "BindCorpusProbe build failed with exit code $LASTEXITCODE" }
}

if (-not (Test-Path -LiteralPath $bindGoProbe -PathType Leaf)) { throw "Go binder probe not found: $bindGoProbe" }
if (-not (Test-Path -LiteralPath $bindCoordinator -PathType Leaf)) { throw "Binder coordinator not found: $bindCoordinator" }
if (-not (Test-Path -LiteralPath $bindDll -PathType Leaf)) {
    $foundDll = Get-ChildItem -LiteralPath $bindArtifacts -Recurse -Filter 'BindCorpusProbe.dll' -File -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $foundDll) { throw "C# binder probe output not found under $bindArtifacts" }
    $bindDll = $foundDll.FullName
    $candidateHost = Join-Path $foundDll.DirectoryName ('BindCorpusProbe' + $exeSuffix)
    if (Test-Path -LiteralPath $candidateHost -PathType Leaf) {
        $bindAppHost = $candidateHost
    }
}

$utf8 = [System.Text.UTF8Encoding]::new($false)
$runId = [Guid]::NewGuid().ToString('N')
$bindScratch = Join-Path $scratchRoot ("bind-run-" + $runId)
[System.IO.Directory]::CreateDirectory($bindScratch) | Out-Null
[System.IO.Directory]::CreateDirectory($ReportDir) | Out-Null
$corpusSummaries = [System.Collections.Generic.List[object]]::new()

foreach ($label in $selectedLabels) {
    $projectRoot = $roots[$label]
    $goSnapshotPath = Join-Path $ReportDir "$label.go.json"
    $csSnapshotPath = Join-Path $ReportDir "$label.csharp.json"
    if (-not (Test-Path -LiteralPath $goSnapshotPath -PathType Leaf) -or
        -not (Test-Path -LiteralPath $csSnapshotPath -PathType Leaf)) {
        throw "Graph snapshots are missing for '$label'; run the graph differential first."
    }
    $goSnapshot = Get-Content -LiteralPath $goSnapshotPath -Raw | ConvertFrom-Json
    $csSnapshot = Get-Content -LiteralPath $csSnapshotPath -Raw | ConvertFrom-Json
    if (-not $goSnapshot.ok -or -not $csSnapshot.ok) {
        throw "Graph snapshot for '$label' is not successful."
    }
    $goFiles = @($goSnapshot.files)
    $csFiles = @($csSnapshot.files)
    $expectedFiles = [int]$goSnapshot.fileCount
    if ($goFiles.Count -ne $expectedFiles -or $csFiles.Count -ne $expectedFiles) {
        throw "Graph snapshot file counts disagree for '$label'."
    }

    $projectEntries = [System.Collections.Generic.List[object]]::new()
    $bundledEntries = [System.Collections.Generic.List[object]]::new()
    $seenProject = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $seenBundled = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $separator = [IO.Path]::DirectorySeparatorChar
    $rootPrefix = '<ROOT>/'
    $bundledPrefix = 'bundled:///libs/'

    for ($index = 0; $index -lt $expectedFiles; $index++) {
        if ([string]$goFiles[$index].fileName -cne [string]$csFiles[$index].fileName) {
            throw "Graph file order disagrees for '$label' at index $index."
        }
        $portable = [string]$goFiles[$index].fileName
        if ($portable.StartsWith($rootPrefix, [System.StringComparison]::Ordinal)) {
            $relative = $portable.Substring($rootPrefix.Length)
            if (-not $seenProject.Add($relative)) {
                throw "Duplicate project file in graph snapshot for '$label': $relative"
            }
            $fullPath = [IO.Path]::GetFullPath((Join-Path $projectRoot ($relative.Replace('/', $separator))))
            if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
                throw "Project file from graph snapshot is missing on disk: $relative"
            }
            [void]$projectEntries.Add([pscustomobject]@{ Relative = $relative; FullPath = $fullPath })
        }
        elseif ($portable.StartsWith($bundledPrefix, [System.StringComparison]::Ordinal)) {
            $relative = $portable.Substring($bundledPrefix.Length)
            if (-not $seenBundled.Add($relative)) {
                throw "Duplicate bundled file in graph snapshot for '$label': $relative"
            }
            $fullPath = [IO.Path]::GetFullPath((Join-Path $bundledRoot ($relative.Replace('/', $separator))))
            if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
                throw "Bundled file from graph snapshot is missing in the upstream checkout: $relative"
            }
            [void]$bundledEntries.Add([pscustomobject]@{ Relative = $relative; FullPath = $fullPath })
        }
        else {
            throw "Graph snapshot contains a path outside the locked project and bundled roots: $portable"
        }
    }

    if ($projectEntries.Count + $bundledEntries.Count -ne $expectedFiles) {
        throw "Project and bundled file mapping lost files for '$label'."
    }

    $projectManifest = Join-Path $bindScratch "$label.project.sha256"
    Write-BindManifest -Path $projectManifest -Entries $projectEntries.ToArray()
    $bundledManifest = Join-Path $bindScratch "$label.bundled.sha256"
    $hasBundled = $bundledEntries.Count -gt 0
    if ($hasBundled) {
        Write-BindManifest -Path $bundledManifest -Entries $bundledEntries.ToArray()
    }

    $bindReport = Join-Path $ReportDir "$label.bind.jsonl"
    $bindCoordinatorSummary = Join-Path $ReportDir "$label.bind-coordinator-summary.json"
    $bindArguments = [System.Collections.Generic.List[string]]::new()
    [void]$bindArguments.Add('--go-probe')
    [void]$bindArguments.Add($bindGoProbe)
    if (Test-Path -LiteralPath $bindAppHost -PathType Leaf) {
        [void]$bindArguments.Add('--csharp-probe')
        [void]$bindArguments.Add($bindAppHost)
    }
    else {
        $dotnetExe = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
        [void]$bindArguments.Add('--csharp-probe')
        [void]$bindArguments.Add($dotnetExe)
        [void]$bindArguments.Add('--csharp-probe-arg')
        [void]$bindArguments.Add($bindDll)
    }
    [void]$bindArguments.Add('--manifest')
    [void]$bindArguments.Add("$label-project=$projectManifest")
    [void]$bindArguments.Add('--root')
    [void]$bindArguments.Add("$label-project=$projectRoot")
    if ($hasBundled) {
        [void]$bindArguments.Add('--manifest')
        [void]$bindArguments.Add("$label-bundled=$bundledManifest")
        [void]$bindArguments.Add('--root')
        [void]$bindArguments.Add("$label-bundled=$bundledRoot")
    }
    [void]$bindArguments.Add('--report')
    [void]$bindArguments.Add($bindReport)
    [void]$bindArguments.Add('--json-summary')
    [void]$bindArguments.Add($bindCoordinatorSummary)
    [void]$bindArguments.Add('--max-failures')
    [void]$bindArguments.Add('0')
    [void]$bindArguments.Add('--max-field-diffs')
    [void]$bindArguments.Add([string]$MaxFieldDiffs)
    [void]$bindArguments.Add('--progress-every')
    [void]$bindArguments.Add('0')
    [void]$bindArguments.Add('--timeout')
    [void]$bindArguments.Add("$($TimeoutSeconds)s")

    [string[]]$nativeBindArguments = $bindArguments.ToArray()
    & $bindCoordinator @nativeBindArguments
    $coordinatorExit = $LASTEXITCODE
    if ($coordinatorExit -ne 0 -and $coordinatorExit -ne 1) {
        throw "Bind coordinator failed for '$label' with exit code $coordinatorExit"
    }

    $records = [System.Collections.Generic.List[object]]::new()
    foreach ($line in [System.IO.File]::ReadAllLines($bindReport, $utf8)) {
        if (-not [string]::IsNullOrWhiteSpace($line)) {
            [void]$records.Add(($line | ConvertFrom-Json -Depth 20))
        }
    }
    if ($records.Count -ne $expectedFiles) {
        throw "Bind report for '$label' contains $($records.Count) files; expected $expectedFiles"
    }

    $goOk = 0
    $csharpOk = 0
    $passed = 0
    $explicitGaps = 0
    $unexpected = 0
    $totalNodes = [int64]0
    $totalTables = [int64]0
    $totalSymbolRecords = [int64]0
    $totalDiagnostics = [int64]0
    $seenOutcomes = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $gapCounts = @{}
    $unexpectedRows = [System.Collections.Generic.List[object]]::new()

    foreach ($record in $records) {
        $group = [string]$record.group
        $path = [string]$record.path
        if (-not $seenOutcomes.Add("$group|$path")) {
            throw "Bind report contains a duplicate file outcome for '$group/$path'."
        }
        if ([string]$record.go.status -eq 'ok') {
            $goOk++
            $totalNodes += [int64]$record.go.nodeCount
            $totalTables += [int64]$record.go.tableCount
            $totalSymbolRecords += [int64]$record.go.symbolRecordCount
            $totalDiagnostics += [int64]$record.go.diagnosticCount
        }
        $cs = $record.csharp
        if ($null -ne $cs -and [string]$cs.status -eq 'ok') {
            $csharpOk++
        }
        if ([string]$record.status -eq 'pass') {
            $passed++
            continue
        }

        $isExplicitGap = [string]$record.status -eq 'probe_failure' -and
            [string]$record.go.status -eq 'ok' -and
            $null -ne $cs -and
            [string]$cs.errorClass -eq 'csharp_not_supported' -and
            [string]$cs.errorStage -eq 'bind'
        if ($isExplicitGap) {
            $explicitGaps++
            $gapKey = [string]$cs.errorClass + '|' + [string]$cs.errorStage + '|' + [string]$cs.errorType + '|' + [string]$cs.message
            if ($gapCounts.ContainsKey($gapKey)) {
                $gapCounts[$gapKey]++
            }
            else {
                $gapCounts[$gapKey] = 1
            }
            continue
        }

        $unexpected++
        $csStatus = if ($null -ne $cs) { [string]$cs.status } else { '' }
        $csClass = if ($null -ne $cs) { [string]$cs.errorClass } else { '' }
        $csStage = if ($null -ne $cs) { [string]$cs.errorStage } else { '' }
        $csMessage = if ($null -ne $cs) { [string]$cs.message } else { '' }
        [void]$unexpectedRows.Add([ordered]@{
            group = $group
            path = $path
            status = [string]$record.status
            failureClasses = @($record.failureClasses)
            goStatus = [string]$record.go.status
            csharpStatus = $csStatus
            csharpClass = $csClass
            csharpStage = $csStage
            csharpMessage = $csMessage
        })
    }

    $gapRows = [System.Collections.Generic.List[object]]::new()
    foreach ($entry in ($gapCounts.GetEnumerator() | Sort-Object Value -Descending)) {
        $parts = [string]$entry.Key -split '\|', 4
        [void]$gapRows.Add([ordered]@{
            class = $parts[0]
            stage = $parts[1]
            errorType = $parts[2]
            message = $parts[3]
            count = [int64]$entry.Value
        })
    }

    $status = if ($unexpected -ne 0 -or $goOk -ne $expectedFiles) {
        'unexpected_failure'
    }
    elseif ($explicitGaps -ne 0) {
        'explicit_gaps'
    }
    else {
        'pass'
    }

    $corpusSummary = [ordered]@{
        schemaVersion = 1
        label = $label
        status = $status
        files = $expectedFiles
        projectFiles = $projectEntries.Count
        bundledFiles = $bundledEntries.Count
        goSucceeded = $goOk
        csharpSucceeded = $csharpOk
        passed = $passed
        explicitGaps = $explicitGaps
        unexpectedFailures = $unexpected
        nodes = $totalNodes
        tables = $totalTables
        symbols = $totalSymbolRecords
        bindDiagnostics = $totalDiagnostics
        coordinatorExitCode = $coordinatorExit
        report = "$label.bind.jsonl"
        coordinatorSummary = "$label.bind-coordinator-summary.json"
        gaps = $gapRows.ToArray()
        unexpected = $unexpectedRows.ToArray()
    }
    [void]$corpusSummaries.Add($corpusSummary)
    $summaryPath = Join-Path $ReportDir "$label.bind-summary.json"
    $carriageReturnLineFeed = [string][char]13 + [char]10
    $lineFeed = [string][char]10
    $carriageReturn = [string][char]13
    $summaryJson = ($corpusSummary | ConvertTo-Json -Depth 12).Replace($carriageReturnLineFeed, $lineFeed).Replace($carriageReturn, $lineFeed)
    [System.IO.File]::WriteAllText($summaryPath, $summaryJson + [char]10, $utf8)

    Write-Output ("BIND_CORPUS_RESULT label={0} status={1} files={2} projectFiles={3} bundledFiles={4} goOk={5} csharpOk={6} passed={7} explicitGaps={8} unexpected={9} nodes={10} tables={11} symbols={12} diagnostics={13}" -f
        $label, $status, $expectedFiles, $projectEntries.Count, $bundledEntries.Count, $goOk, $csharpOk, $passed, $explicitGaps, $unexpected,
        $totalNodes, $totalTables, $totalSymbolRecords, $totalDiagnostics)
    foreach ($gap in $gapRows) {
        Write-Output ("BIND_GAP label={0} class={1} stage={2} type={3} count={4} message={5}" -f
            $label, $gap.class, $gap.stage, $gap.errorType, $gap.count, $gap.message)
    }
}

$allPassed = $true
foreach ($summary in $corpusSummaries) {
    if ([string]$summary.status -eq 'unexpected_failure') {
        $allPassed = $false
    }
}
$combined = [ordered]@{
    schemaVersion = 1
    pass = $allPassed
    explicitGapMode = $true
    corpora = $corpusSummaries.ToArray()
}
$combinedJson = ($combined | ConvertTo-Json -Depth 12).Replace($carriageReturnLineFeed, $lineFeed).Replace($carriageReturn, $lineFeed)
[System.IO.File]::WriteAllText((Join-Path $ReportDir 'bind-summary.json'), $combinedJson + [char]10, $utf8)
Write-Output ("BIND_RESULT pass={0} corpora={1}" -f $allPassed.ToString().ToLowerInvariant(), $corpusSummaries.Count)
if ($allPassed) { exit 0 }
exit 1
