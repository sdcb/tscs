# Apache-2.0 modifications: reproducible JavaScript-family Binder oracle
# driver reusing the locked parse-js extractor and strict bind-corpus probes.
# Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
# .reference/TypeScript/tsc/internal/binder/binder.go.
[CmdletBinding()]
param(
    [string]$Upstream = '',
    [string]$Go = '',
    [switch]$SkipBuild,
    [long]$MaxFiles = 0,
    [int]$MaxFailures = 20,
    [int]$MaxFieldDiffs = 20,
    [long]$ProgressEvery = 50,
    [string]$Report = '',
    [string]$JsonSummary = '',
    [string]$GapSummary = '',
    [string]$FailuresReport = '',
    [string]$DumpDir = '',
    [int]$TimeoutSeconds = 30,
    [switch]$ShowPasses,
    [switch]$FailFast
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$bindJsRoot = $PSScriptRoot
$oracleRoot = [System.IO.Path]::GetFullPath((Join-Path $bindJsRoot '..'))
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $bindJsRoot '../../..'))
. (Join-Path $oracleRoot 'scripts/common.ps1')

$exitCode = 2
try {
    if ($TimeoutSeconds -le 0) { throw 'TimeoutSeconds must be positive.' }
    if ($MaxFiles -lt 0) { throw 'MaxFiles must be zero or positive.' }
    if ($MaxFailures -lt -1) { throw 'MaxFailures must be -1 or non-negative.' }
    if ($MaxFieldDiffs -lt -1) { throw 'MaxFieldDiffs must be -1 or non-negative.' }
    if ($ProgressEvery -lt 0) { throw 'ProgressEvery must be non-negative.' }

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
        $internalPath = $resolvedUpstream
        $tscRoot = [System.IO.Path]::GetFullPath((Join-Path $resolvedUpstream '..'))
    }
    else {
        $tscRoot = $resolvedUpstream
        $internalPath = Join-Path $resolvedUpstream 'internal'
    }
    $requiredUpstreamFiles = @(
        'parser/parser.go',
        'binder/binder.go',
        'fourslash/tests'
    )
    foreach ($relative in $requiredUpstreamFiles) {
        if (-not (Test-Path -LiteralPath (Join-Path $internalPath $relative))) {
            throw "Required upstream path is missing: $relative under $internalPath"
        }
    }
    $internalPath = [System.IO.Path]::GetFullPath($internalPath)
    $tscRoot = [System.IO.Path]::GetFullPath($tscRoot)

    & (Join-Path $oracleRoot 'scripts/verify-upstream.ps1') -Upstream $tscRoot -Quiet

    $goInfo = Get-Go127 -Explicit $Go
    $goExe = $goInfo.Path

    $binRoot = Join-Path $bindJsRoot 'bin'
    $scratchRoot = Join-Path $bindJsRoot '.scratch'
    $artifactsRoot = Join-Path $scratchRoot 'dotnet'
    $samplesPath = Join-Path $scratchRoot 'samples'
    $sampleManifestPath = Join-Path $scratchRoot 'samples-manifest.tsv'
    $coordinatorManifestPath = Join-Path $scratchRoot 'samples-lock.sha256'
    $lockPath = Join-Path $bindJsRoot 'parse-js-lock.json'
    $compareReport = if ($Report) { Resolve-UserPath $Report } else { Join-Path $scratchRoot 'reports/bind-js.jsonl' }
    $compareSummary = if ($JsonSummary) { Resolve-UserPath $JsonSummary } else { Join-Path $scratchRoot 'reports/bind-js-summary.json' }
    $gapSummary = if ($GapSummary) { Resolve-UserPath $GapSummary } else { Join-Path $scratchRoot 'reports/bind-js-gaps.json' }
    $failuresReport = if ($FailuresReport) { Resolve-UserPath $FailuresReport } else { Join-Path $scratchRoot 'reports/bind-js-failures.jsonl' }
    $dumpPath = if ($DumpDir) { Resolve-UserPath $DumpDir } else { '' }

    $outputDirectories = @(
        $binRoot,
        $scratchRoot,
        [System.IO.Path]::GetDirectoryName($compareReport),
        [System.IO.Path]::GetDirectoryName($compareSummary),
        [System.IO.Path]::GetDirectoryName($gapSummary),
        [System.IO.Path]::GetDirectoryName($failuresReport)
    )
    if ($dumpPath) { $outputDirectories += $dumpPath }
    foreach ($directory in $outputDirectories) {
        if ($directory) { [System.IO.Directory]::CreateDirectory($directory) | Out-Null }
    }

    $lock = Get-Content -LiteralPath $lockPath -Raw | ConvertFrom-Json
    if ($lock.schemaVersion -ne 1) { throw "Unsupported parse-js lock schema: $($lock.schemaVersion)" }
    if ([string]$lock.source.commit -cne '715a8bf8d11b6ffac48be74167ea8caefa09e7a7') {
        throw 'parse-js lock commit does not match the required v7.1.2 upstream revision.'
    }
    if ([int64]$lock.sampleCount -le 0 -or [int64]$lock.totalBytes -le 0) {
        throw 'parse-js lock is missing sample counts.'
    }

    $env:GOWORK = 'off'
    $env:GOPROXY = 'off'
    $env:GOSUMDB = 'off'
    $env:GOTOOLCHAIN = 'local'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:MSBUILDDISABLENODEREUSE = '1'
    $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'

    $exeSuffix = if ([System.OperatingSystem]::IsWindows()) { '.exe' } else { '' }
    $extractExe = Join-Path $binRoot ('bind-js-extract' + $exeSuffix)
    $summaryExe = Join-Path $binRoot ('bind-js-summary' + $exeSuffix)
    $goProbe = Join-Path $binRoot ('bind-corpus-go-probe' + $exeSuffix)
    $coordinator = Join-Path $binRoot ('diff-binder' + $exeSuffix)

    if (-not $SkipBuild) {
        $extractProjectDir = Join-Path $oracleRoot 'parse-js/extract'
        Push-Location $extractProjectDir
        try {
            $buildOutput = & $goExe build -trimpath -buildvcs=false -o $extractExe . 2>&1
            if ($LASTEXITCODE -ne 0) {
                foreach ($line in $buildOutput) { [Console]::Error.WriteLine([string]$line) }
                throw "parse-js extractor build failed with exit code $LASTEXITCODE"
            }
        }
        finally {
            Pop-Location
        }

        $summaryProjectDir = Join-Path $bindJsRoot 'summary'
        Push-Location $summaryProjectDir
        try {
            $buildOutput = & $goExe build -trimpath -buildvcs=false -o $summaryExe . 2>&1
            if ($LASTEXITCODE -ne 0) {
                foreach ($line in $buildOutput) { [Console]::Error.WriteLine([string]$line) }
                throw "bind-js summary build failed with exit code $LASTEXITCODE"
            }
        }
        finally {
            Pop-Location
        }

        $modText = Get-Content -LiteralPath (Join-Path $oracleRoot 'go.mod') -Raw
        $upstreamForMod = $tscRoot.Replace('\', '/')
        $modText = $modText -replace '(?m)^replace github\.com/microsoft/TypeScript/tsc => .+$', ("replace github.com/microsoft/TypeScript/tsc => " + $upstreamForMod)
        $modFile = Join-Path $scratchRoot 'bind-js.mod'
        $sumFile = Join-Path $scratchRoot 'bind-js.sum'
        [System.IO.File]::WriteAllText($modFile, $modText, [System.Text.UTF8Encoding]::new($false))
        Copy-Item -LiteralPath (Join-Path $oracleRoot 'go.sum') -Destination $sumFile -Force

        Push-Location $oracleRoot
        try {
            $moduleOutput = & $goExe list -mod=readonly "-modfile=$modFile" -m -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc 2>&1
            if ($LASTEXITCODE -ne 0 -or -not $moduleOutput) {
                foreach ($line in $moduleOutput) { [Console]::Error.WriteLine([string]$line) }
                throw "Failed to resolve the upstream Go module through $modFile"
            }
            $comparison = if ([System.OperatingSystem]::IsWindows()) { [System.StringComparison]::OrdinalIgnoreCase } else { [System.StringComparison]::Ordinal }
            $resolvedModule = [System.IO.Path]::GetFullPath(([string]($moduleOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
            if (-not $resolvedModule.Equals($tscRoot.TrimEnd('\', '/'), $comparison)) {
                throw "Go module resolved to '$resolvedModule', expected explicit upstream '$tscRoot'"
            }
            $binderOutput = & $goExe list -mod=readonly "-modfile=$modFile" -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc/internal/binder 2>&1
            if ($LASTEXITCODE -ne 0 -or -not $binderOutput) {
                foreach ($line in $binderOutput) { [Console]::Error.WriteLine([string]$line) }
                throw "Failed to resolve internal/binder through $modFile"
            }
            $resolvedBinder = [System.IO.Path]::GetFullPath(([string]($binderOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
            $expectedBinder = [System.IO.Path]::GetFullPath((Join-Path $tscRoot 'internal/binder')).TrimEnd('\', '/')
            if (-not $resolvedBinder.Equals($expectedBinder, $comparison)) {
                throw "Go binder resolved to '$resolvedBinder', expected '$expectedBinder'"
            }
            Write-Output "Verified Go binder input: $resolvedBinder"

            $buildOutput = & $goExe build -mod=readonly "-modfile=$modFile" -trimpath -buildvcs=false -o $goProbe ./bind-corpus/go-probe 2>&1
            if ($LASTEXITCODE -ne 0) {
                foreach ($line in $buildOutput) { [Console]::Error.WriteLine([string]$line) }
                throw "bind-corpus-go-probe build failed with exit code $LASTEXITCODE"
            }
            $buildOutput = & $goExe build -mod=readonly "-modfile=$modFile" -trimpath -buildvcs=false -o $coordinator ./bind-corpus/diff-binder 2>&1
            if ($LASTEXITCODE -ne 0) {
                foreach ($line in $buildOutput) { [Console]::Error.WriteLine([string]$line) }
                throw "diff-binder build failed with exit code $LASTEXITCODE"
            }
        }
        finally {
            Pop-Location
        }

        $csProject = Join-Path $oracleRoot 'bind-corpus/BindCorpusProbe/BindCorpusProbe.csproj'
        $buildOutput = & dotnet build $csProject -c Release -m:1 -nr:false --nologo --disable-build-servers --artifacts-path $artifactsRoot 2>&1
        if ($LASTEXITCODE -ne 0) {
            foreach ($line in $buildOutput) { [Console]::Error.WriteLine([string]$line) }
            throw "BindCorpusProbe Release build failed with exit code $LASTEXITCODE"
        }
        Write-Output 'Built Binder JS/JSX/CommonJS/JSDoc oracle tools.'
    }

    foreach ($requiredTool in @($extractExe, $summaryExe, $goProbe, $coordinator)) {
        if (-not (Test-Path -LiteralPath $requiredTool -PathType Leaf)) {
            throw "Required oracle tool not found: $requiredTool"
        }
    }

    $csOutputDir = Join-Path $artifactsRoot 'bin/BindCorpusProbe/release'
    $csAppHost = Join-Path $csOutputDir ('BindCorpusProbe' + $exeSuffix)
    $csDll = Join-Path $csOutputDir 'BindCorpusProbe.dll'
    if (-not (Test-Path -LiteralPath $csAppHost -PathType Leaf) -and -not (Test-Path -LiteralPath $csDll -PathType Leaf)) {
        throw "BindCorpusProbe output not found under $csOutputDir"
    }

    $extractOutput = & $extractExe -upstream $internalPath -out $samplesPath -manifest $sampleManifestPath -clean 2>&1
    if ($LASTEXITCODE -ne 0) {
        foreach ($line in $extractOutput) { [Console]::Error.WriteLine([string]$line) }
        throw "parse-js sample extraction failed with exit code $LASTEXITCODE"
    }

    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $manifestLines = [System.IO.File]::ReadAllLines($sampleManifestPath, $utf8NoBom)
    $tab = [char]9
    $lf = [char]10
    $expectedHeader = [string]::Join([string]$tab, @('file', 'category', 'scriptKind', 'source', 'originalName', 'bytes', 'sha256'))
    if ($manifestLines.Count -lt 2 -or $manifestLines[0] -cne $expectedHeader) {
        throw 'Generated parse-js sample manifest has an unexpected header.'
    }

    $seenSamples = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $categoryCounts = [System.Collections.Generic.Dictionary[string, int]]::new([System.StringComparer]::Ordinal)
    $scriptKindCounts = [System.Collections.Generic.Dictionary[string, int]]::new([System.StringComparer]::Ordinal)
    $dataLines = [System.Collections.Generic.List[string]]::new()
    [int64]$totalBytes = 0
    for ($lineIndex = 1; $lineIndex -lt $manifestLines.Count; $lineIndex++) {
        $line = $manifestLines[$lineIndex]
        if ($line.Length -eq 0) { throw "Generated sample manifest has a blank row at line $($lineIndex + 1)." }
        $columns = $line.Split($tab)
        if ($columns.Count -ne 7) {
            throw "Generated sample manifest row $($lineIndex + 1) has $($columns.Count) fields; expected 7."
        }
        $fileName = $columns[0]
        if (-not $fileName -or $fileName -cne [System.IO.Path]::GetFileName($fileName) -or $fileName.Contains('/') -or $fileName.Contains('\')) {
            throw "Generated sample manifest row $($lineIndex + 1) has an unsafe file name."
        }
        if (-not $seenSamples.Add($fileName)) {
            throw "Generated sample manifest duplicates $fileName."
        }
        [int64]$declaredBytes = 0
        if (-not [int64]::TryParse($columns[5], [ref]$declaredBytes) -or $declaredBytes -lt 0) {
            throw "Generated sample manifest row $($lineIndex + 1) has an invalid byte count."
        }
        $sampleFile = Join-Path $samplesPath $fileName
        if (-not (Test-Path -LiteralPath $sampleFile -PathType Leaf)) {
            throw "Generated sample file is missing: $fileName"
        }
        $bytes = [System.IO.File]::ReadAllBytes($sampleFile)
        if ($bytes.LongLength -ne $declaredBytes) {
            throw "Generated sample byte count mismatch for $fileName."
        }
        $actualHash = Get-BytesSha256 $bytes
        if ($actualHash -cne $columns[6]) {
            throw "Generated sample SHA-256 mismatch for $fileName."
        }
        $totalBytes += $bytes.LongLength
        $dataLines.Add($line)
        $category = $columns[1]
        $scriptKind = $columns[2]
        if (-not $categoryCounts.ContainsKey($category)) { $categoryCounts[$category] = 0 }
        $categoryCounts[$category]++
        if (-not $scriptKindCounts.ContainsKey($scriptKind)) { $scriptKindCounts[$scriptKind] = 0 }
        $scriptKindCounts[$scriptKind]++
    }

    $actualSampleFiles = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($entry in [System.IO.Directory]::GetFiles($samplesPath)) {
        [void]$actualSampleFiles.Add([System.IO.Path]::GetFileName($entry))
    }
    if ([System.IO.Directory]::GetDirectories($samplesPath).Length -ne 0 -or $actualSampleFiles.Count -ne $seenSamples.Count) {
        throw 'Generated sample directory does not contain exactly the manifest file set.'
    }
    foreach ($name in $actualSampleFiles) {
        if (-not $seenSamples.Contains($name)) {
            throw "Generated sample directory contains an extra file: $name"
        }
    }

    function Assert-LockCountMap {
        param(
            [System.Collections.Generic.Dictionary[string, int]]$Actual,
            [object]$Expected,
            [string]$Label
        )
        $properties = @($Expected.PSObject.Properties)
        if ($Actual.Count -ne $properties.Count) {
            throw "parse-js lock $Label count has $($properties.Count) entries, extracted $($Actual.Count)."
        }
        foreach ($property in $properties) {
            $key = [string]$property.Name
            $want = [int]$property.Value
            if (-not $Actual.ContainsKey($key) -or $Actual[$key] -ne $want) {
                $got = if ($Actual.ContainsKey($key)) { $Actual[$key] } else { -1 }
                throw "parse-js lock $Label count mismatch for '$key': expected $want, got $got."
            }
        }
    }

    if ($seenSamples.Count -ne [int]$lock.sampleCount) {
        throw "Extracted sample count $($seenSamples.Count) does not match parse-js lock $($lock.sampleCount)."
    }
    if ($totalBytes -ne [int64]$lock.totalBytes) {
        throw "Extracted sample bytes $totalBytes do not match parse-js lock $($lock.totalBytes)."
    }
    Assert-LockCountMap -Actual $categoryCounts -Expected $lock.categoryCounts -Label 'category'
    Assert-LockCountMap -Actual $scriptKindCounts -Expected $lock.scriptKindCounts -Label 'scriptKind'

    [string[]]$sortedLines = $dataLines.ToArray()
    [System.Array]::Sort($sortedLines, [System.StringComparer]::Ordinal)
    $canonicalManifest = [string]::Join([string]$lf, $sortedLines) + $lf
    $canonicalHash = Get-BytesSha256 ($utf8NoBom.GetBytes($canonicalManifest))
    if ($canonicalHash -cne [string]$lock.canonicalManifestSha256) {
        throw "Extracted canonical manifest SHA-256 $canonicalHash does not match parse-js lock $($lock.canonicalManifestSha256)."
    }

    $coordinatorManifest = [System.Text.StringBuilder]::new()
    foreach ($line in $sortedLines) {
        $columns = $line.Split($tab)
        [void]$coordinatorManifest.Append($columns[6]).Append('  ').Append($columns[0]).Append($lf)
    }
    [System.IO.File]::WriteAllText($coordinatorManifestPath, $coordinatorManifest.ToString(), $utf8NoBom)

    $categorySummary = (($categoryCounts.GetEnumerator() | Sort-Object Key | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ',')
    $kindSummary = (($scriptKindCounts.GetEnumerator() | Sort-Object Key | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ',')
    Write-Output "Verified parse-js lock: samples=$($seenSamples.Count) bytes=$totalBytes scriptKinds[$kindSummary] categories[$categorySummary] manifestSha256=$canonicalHash"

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
    [void]$runArguments.Add('--manifest')
    [void]$runArguments.Add("parse-js=$coordinatorManifestPath")
    [void]$runArguments.Add('--root')
    [void]$runArguments.Add("parse-js=$samplesPath")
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
    [void]$runArguments.Add('--report')
    [void]$runArguments.Add($compareReport)
    [void]$runArguments.Add('--json-summary')
    [void]$runArguments.Add($compareSummary)
    if ($dumpPath) {
        [void]$runArguments.Add('--dump-dir')
        [void]$runArguments.Add($dumpPath)
    }
    if ($ShowPasses) { [void]$runArguments.Add('--verbose') }
    if ($FailFast) { [void]$runArguments.Add('--fail-fast') }

    [string[]]$nativeArguments = $runArguments.ToArray()
    & $coordinator @nativeArguments
    $coordinatorExit = $LASTEXITCODE
    if ($coordinatorExit -notin @(0, 1)) {
        throw "Binder coordinator failed with exit code $coordinatorExit."
    }
    if (-not (Test-Path -LiteralPath $compareReport -PathType Leaf) -or -not (Test-Path -LiteralPath $compareSummary -PathType Leaf)) {
        throw 'Binder coordinator did not produce its report and summary.'
    }

    $summaryArguments = [System.Collections.Generic.List[string]]::new()
    [void]$summaryArguments.Add('--manifest')
    [void]$summaryArguments.Add($sampleManifestPath)
    [void]$summaryArguments.Add('--report')
    [void]$summaryArguments.Add($compareReport)
    [void]$summaryArguments.Add('--coordinator-summary')
    [void]$summaryArguments.Add($compareSummary)
    [void]$summaryArguments.Add('--lock')
    [void]$summaryArguments.Add($lockPath)
    [void]$summaryArguments.Add('--samples')
    [void]$summaryArguments.Add($samplesPath)
    [void]$summaryArguments.Add('--output')
    [void]$summaryArguments.Add($gapSummary)
    [void]$summaryArguments.Add('--failures')
    [void]$summaryArguments.Add($failuresReport)
    [void]$summaryArguments.Add('--expected-count')
    [void]$summaryArguments.Add([string]$lock.sampleCount)
    if ($MaxFiles -gt 0 -or $FailFast) {
        [void]$summaryArguments.Add('--allow-partial')
    }
    [string[]]$summaryArgs = $summaryArguments.ToArray()
    & $summaryExe @summaryArgs
    if ($LASTEXITCODE -ne 0) {
        throw "bind-js summary failed with exit code $LASTEXITCODE"
    }

    Write-Output "Gap summary: $gapSummary"
    Write-Output "Failure detail: $failuresReport"
    $exitCode = $coordinatorExit
}
catch {
    [Console]::Error.WriteLine('run-bind-js: ' + $_.Exception.Message)
    $exitCode = 2
}

exit $exitCode
