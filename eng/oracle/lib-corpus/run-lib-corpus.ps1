# Apache-2.0 modifications: strict offline acceptance wrapper that drives the
# existing parse-corpus Go/C# whole-file differential over all 116 bundled libs.
[CmdletBinding()]
param(
    [string]$Upstream = '',
    [string]$Go = '',
    [switch]$SkipBuild,
    [string]$Report = '',
    [string]$JsonSummary = '',
    [string]$DumpDir = '',
    [int]$TimeoutSeconds = 30,
    [long]$ProgressEvery = 25,
    [switch]$ShowPasses
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$scriptRoot = $PSScriptRoot
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $scriptRoot '../../..'))
$parseCorpusRoot = Join-Path $repoRoot 'eng/oracle/parse-corpus'
$parseRunner = Join-Path $parseCorpusRoot 'run-parse-corpus.ps1'
$upstreamLockVerifier = Join-Path $repoRoot 'eng/oracle/scripts/verify-upstream.ps1'
$bundledLockVerifier = Join-Path $scriptRoot 'verify-locked-corpus.ps1'
$manifestPath = Join-Path $scriptRoot 'locked-corpus/bundled-libs.sha256'
$expectedFileCount = 116

function Resolve-LocalPath {
    param([Parameter(Mandatory = $true)][string]$Value)
    if ([System.IO.Path]::IsPathRooted($Value)) {
        return [System.IO.Path]::GetFullPath($Value)
    }
    $location = (Get-Location).ProviderPath
    return [System.IO.Path]::GetFullPath((Join-Path $location $Value))
}

function Get-JsonField {
    param(
        [AllowNull()][object]$Object,
        [Parameter(Mandatory = $true)][string]$Name
    )
    if ($null -eq $Object) {
        return $null
    }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) {
        return $null
    }
    return $property.Value
}

function Get-JsonArrayCount {
    param(
        [AllowNull()][object]$Object,
        [Parameter(Mandatory = $true)][string]$Name
    )
    $value = Get-JsonField -Object $Object -Name $Name
    if ($null -eq $value) {
        return 0
    }
    return @($value).Count
}

function Get-ManifestPaths {
    param([Parameter(Mandatory = $true)][string]$Path)
    $names = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $lines = [System.IO.File]::ReadAllLines($Path, [System.Text.UTF8Encoding]::new($false))
    foreach ($line in $lines) {
        if ($line -cnotmatch '^[0-9a-f]{64}  ([^/\\:]+)$') {
            throw "Invalid bundled-libs manifest entry in $Path"
        }
        if (-not $names.Add($Matches[1])) {
            throw "Duplicate bundled-libs manifest entry '$($Matches[1])'"
        }
    }
    if ($names.Count -ne $expectedFileCount) {
        throw "Bundled-libs manifest contains $($names.Count) entries; expected $expectedFileCount"
    }
    return $names
}

function Validate-LibCorpusReport {
    param(
        [Parameter(Mandatory = $true)][string]$ReportPath,
        [Parameter(Mandatory = $true)][string]$SummaryPath,
        [Parameter(Mandatory = $true)][object]$ExpectedPaths
    )

    $problems = [System.Collections.Generic.List[string]]::new()
    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $issueCounts = [System.Collections.Generic.Dictionary[string, int]]::new([System.StringComparer]::Ordinal)
    $passedCount = 0
    $mismatchCount = 0
    $probeFailureCount = 0
    $goSuccessCount = 0
    $csharpSuccessCount = 0
    [long]$nodeCount = 0
    [long]$diagnosticCount = 0
    $recordCount = 0

    if (-not (Test-Path -LiteralPath $ReportPath -PathType Leaf)) {
        [void]$problems.Add("REPORT_MISSING $ReportPath")
    }
    else {
        $lines = [System.IO.File]::ReadAllLines($ReportPath, [System.Text.UTF8Encoding]::new($false))
        for ($lineIndex = 0; $lineIndex -lt $lines.Length; $lineIndex++) {
            $line = $lines[$lineIndex]
            if ([string]::IsNullOrWhiteSpace($line)) {
                [void]$problems.Add("REPORT_BLANK_LINE line=$($lineIndex + 1)")
                continue
            }
            try {
                $row = $line | ConvertFrom-Json -Depth 32
            }
            catch {
                [void]$problems.Add("REPORT_INVALID_JSON line=$($lineIndex + 1)")
                continue
            }
            $recordCount++
            if ((Get-JsonField $row 'schemaVersion') -ne 1) {
                [void]$problems.Add("REPORT_SCHEMA line=$($lineIndex + 1)")
            }
            $path = Get-JsonField $row 'path'
            if ($path -isnot [string] -or [string]::IsNullOrEmpty($path)) {
                [void]$problems.Add("REPORT_INVALID_PATH line=$($lineIndex + 1)")
            }
            else {
                if (-not $ExpectedPaths.Contains($path)) {
                    [void]$problems.Add("REPORT_EXTRA_FILE $path")
                }
                if (-not $seen.Add($path)) {
                    [void]$problems.Add("REPORT_DUPLICATE_FILE $path")
                }
            }
            $group = Get-JsonField $row 'group'
            if ($group -isnot [string] -or $group -cne 'libs') {
                [void]$problems.Add("REPORT_UNEXPECTED_GROUP file=$path group=$group")
            }

            $status = Get-JsonField $row 'status'
            $passed = Get-JsonField $row 'passed'
            $failureClassCount = Get-JsonArrayCount $row 'failureClasses'
            $differenceCount = Get-JsonArrayCount $row 'differences'
            $firstDifference = Get-JsonField $row 'firstDifference'
            $differencesTruncated = Get-JsonField $row 'differencesTruncated'
            $go = Get-JsonField $row 'go'
            $csharp = Get-JsonField $row 'csharp'
            $goStatus = Get-JsonField $go 'status'
            $csharpStatus = Get-JsonField $csharp 'status'

            if ($goStatus -eq 'ok') {
                $goSuccessCount++
                $nodeCount += [long](Get-JsonField $go 'nodeCount')
                $diagnosticCount += [long](Get-JsonField $go 'diagnosticCount')
            }
            if ($csharpStatus -eq 'ok') {
                $csharpSuccessCount++
            }

            switch -CaseSensitive ($status) {
                'pass' {
                    $passedCount++
                    if ($passed -ne $true) {
                        [void]$problems.Add("REPORT_PASS_FLAG file=$path")
                    }
                    if ($goStatus -cne 'ok' -or $csharpStatus -cne 'ok') {
                        [void]$problems.Add("REPORT_PASS_PROBE_STATUS file=$path")
                    }
                    if ($failureClassCount -ne 0 -or $differenceCount -ne 0 -or $null -ne $firstDifference -or $differencesTruncated -eq $true) {
                        [void]$problems.Add("REPORT_PASS_HAS_DIFFERENCES file=$path")
                    }
                    foreach ($field in @('scriptKind', 'nodeCount', 'diagnosticCount', 'jsDiagnosticCount', 'jsdocDiagnosticCount')) {
                        if ((Get-JsonField $go $field) -ne (Get-JsonField $csharp $field)) {
                            [void]$problems.Add("REPORT_PASS_FIELD_MISMATCH file=$path field=$field")
                        }
                    }
                }
                'mismatch' {
                    $mismatchCount++
                    if ($passed -ne $false) {
                        [void]$problems.Add("REPORT_MISMATCH_FLAG file=$path")
                    }
                    if ($failureClassCount -eq 0) {
                        [void]$problems.Add("REPORT_MISMATCH_WITHOUT_CLASS file=$path")
                    }
                    if ($differenceCount -ne 1 -or $null -eq $firstDifference) {
                        [void]$problems.Add("REPORT_MISMATCH_WITHOUT_FIRST_DIFFERENCE file=$path")
                    }
                    $primaryClass = Get-JsonField $firstDifference 'class'
                    if ($primaryClass -isnot [string] -or [string]::IsNullOrEmpty($primaryClass)) {
                        $classes = Get-JsonField $row 'failureClasses'
                        if ($failureClassCount -gt 0) {
                            $primaryClass = @($classes)[0]
                        }
                    }
                    if ($primaryClass -isnot [string] -or [string]::IsNullOrEmpty($primaryClass)) {
                        $primaryClass = 'mismatch_unclassified'
                    }
                    if ($issueCounts.ContainsKey($primaryClass)) {
                        $issueCounts[$primaryClass]++
                    }
                    else {
                        $issueCounts.Add($primaryClass, 1)
                    }
                }
                'probe_failure' {
                    $probeFailureCount++
                    if ($passed -ne $false) {
                        [void]$problems.Add("REPORT_PROBE_FAILURE_FLAG file=$path")
                    }
                    if ($failureClassCount -eq 0) {
                        [void]$problems.Add("REPORT_PROBE_FAILURE_WITHOUT_CLASS file=$path")
                    }
                    $classes = Get-JsonField $row 'failureClasses'
                    $primaryClass = if ($failureClassCount -gt 0) { @($classes)[0] } else { 'probe_failure_unclassified' }
                    if ($issueCounts.ContainsKey($primaryClass)) {
                        $issueCounts[$primaryClass]++
                    }
                    else {
                        $issueCounts.Add($primaryClass, 1)
                    }
                }
                'go_failure' {
                    $probeFailureCount++
                    [void]$problems.Add("REPORT_UNEXPECTED_GO_ONLY_RESULT file=$path")
                }
                default {
                    [void]$problems.Add("REPORT_UNKNOWN_STATUS file=$path status=$status")
                }
            }
        }
    }

    foreach ($expectedPath in $ExpectedPaths) {
        if (-not $seen.Contains($expectedPath)) {
            [void]$problems.Add("REPORT_MISSING_FILE $expectedPath")
        }
    }
    if ($recordCount -ne $expectedFileCount) {
        [void]$problems.Add("REPORT_FILE_COUNT_MISMATCH expected=$expectedFileCount actual=$recordCount")
    }

    $summary = $null
    if (-not (Test-Path -LiteralPath $SummaryPath -PathType Leaf)) {
        [void]$problems.Add("SUMMARY_MISSING $SummaryPath")
    }
    else {
        try {
            $summary = [System.IO.File]::ReadAllText($SummaryPath, [System.Text.UTF8Encoding]::new($false)) | ConvertFrom-Json -Depth 32
        }
        catch {
            [void]$problems.Add('SUMMARY_INVALID_JSON')
        }
    }

    if ($null -ne $summary) {
        $expectedSummary = [ordered]@{
            schemaVersion = 1
            mode = 'compare'
            files = $expectedFileCount
            passed = $passedCount
            mismatched = $mismatchCount
            probeFailures = $probeFailureCount
            failed = $mismatchCount + $probeFailureCount
            goSucceeded = $goSuccessCount
            csharpSucceeded = $csharpSuccessCount
            nodes = $nodeCount
            diagnostics = $diagnosticCount
            stopped = $false
        }
        foreach ($entry in $expectedSummary.GetEnumerator()) {
            if ((Get-JsonField $summary $entry.Key) -ne $entry.Value) {
                [void]$problems.Add("SUMMARY_FIELD_MISMATCH field=$($entry.Key) expected=$($entry.Value) actual=$(Get-JsonField $summary $entry.Key)")
            }
        }
        $failedCount = $mismatchCount + $probeFailureCount
        if ((Get-JsonField $summary 'detailsPrinted') -ne $failedCount) {
            [void]$problems.Add("SUMMARY_DETAILS_NOT_ALL_PRINTED expected=$failedCount actual=$(Get-JsonField $summary 'detailsPrinted')")
        }
        $groups = @(Get-JsonField $summary 'groups')
        if ($groups.Count -ne 1) {
            [void]$problems.Add("SUMMARY_GROUP_COUNT expected=1 actual=$($groups.Count)")
        }
        else {
            $groupSummary = $groups[0]
            if ((Get-JsonField $groupSummary 'label') -cne 'libs' -or (Get-JsonField $groupSummary 'kind') -cne 'root') {
                [void]$problems.Add('SUMMARY_GROUP_IDENTITY')
            }
            if ((Get-JsonField $groupSummary 'files') -ne $expectedFileCount -or
                (Get-JsonField $groupSummary 'passed') -ne $passedCount -or
                (Get-JsonField $groupSummary 'mismatched') -ne $mismatchCount -or
                (Get-JsonField $groupSummary 'probeFailures') -ne $probeFailureCount -or
                (Get-JsonField $groupSummary 'failed') -ne $failedCount -or
                (Get-JsonField $groupSummary 'goSucceeded') -ne $goSuccessCount -or
                (Get-JsonField $groupSummary 'csharpSucceeded') -ne $csharpSuccessCount -or
                (Get-JsonField $groupSummary 'nodes') -ne $nodeCount -or
                (Get-JsonField $groupSummary 'diagnostics') -ne $diagnosticCount) {
                [void]$problems.Add('SUMMARY_GROUP_COUNTS')
            }
        }
    }

    return [pscustomobject]@{
        Problems = $problems
        ExpectedFiles = $ExpectedPaths.Count
        ProcessedFiles = $recordCount
        Passed = $passedCount
        Mismatched = $mismatchCount
        ProbeFailures = $probeFailureCount
        Failed = $mismatchCount + $probeFailureCount
        GoSucceeded = $goSuccessCount
        CSharpSucceeded = $csharpSuccessCount
        Nodes = $nodeCount
        Diagnostics = $diagnosticCount
        IssueCounts = $issueCounts
    }
}

try {
    if (-not (Test-Path -LiteralPath $parseRunner -PathType Leaf)) {
        throw "Existing parse-corpus runner not found: $parseRunner"
    }
    if (-not (Test-Path -LiteralPath $upstreamLockVerifier -PathType Leaf)) {
        throw "Existing upstream lock verifier not found: $upstreamLockVerifier"
    }

    $resolvedUpstreamArgument = if ($Upstream) {
        Resolve-LocalPath $Upstream
    }
    else {
        $siblingUpstream = [System.IO.Path]::GetFullPath((Join-Path $repoRoot '../upstream/tsc'))
        $referenceUpstream = [System.IO.Path]::GetFullPath((Join-Path $repoRoot '.reference/TypeScript/tsc'))
        if (Test-Path -LiteralPath $siblingUpstream -PathType Container) {
            $siblingUpstream
        }
        else {
            $referenceUpstream
        }
    }
    $resolvedUpstreamArgument = [System.IO.Path]::TrimEndingDirectorySeparator($resolvedUpstreamArgument)
    if ((Test-Path -LiteralPath (Join-Path $resolvedUpstreamArgument 'parser/parser.go') -PathType Leaf) -and
        (Test-Path -LiteralPath (Join-Path $resolvedUpstreamArgument 'bundled/libs') -PathType Container)) {
        $internalRoot = $resolvedUpstreamArgument
        $tscRoot = Split-Path -Parent $internalRoot
    }
    elseif ((Test-Path -LiteralPath (Join-Path $resolvedUpstreamArgument 'internal/parser/parser.go') -PathType Leaf) -and
            (Test-Path -LiteralPath (Join-Path $resolvedUpstreamArgument 'internal/bundled/libs') -PathType Container)) {
        $tscRoot = $resolvedUpstreamArgument
        $internalRoot = Join-Path $tscRoot 'internal'
    }
    else {
        throw "Unable to resolve tsc/internal from upstream path: $resolvedUpstreamArgument"
    }
    $libsRoot = Join-Path $internalRoot 'bundled/libs'

    & $upstreamLockVerifier -Upstream $tscRoot -Quiet
    & $bundledLockVerifier -Root $libsRoot
    $lockExitCode = $LASTEXITCODE
    if ($lockExitCode -ne 0) {
        exit $lockExitCode
    }

    $expectedPaths = Get-ManifestPaths -Path $manifestPath
    $scratchRoot = Join-Path $scriptRoot '.scratch'
    $reportPath = if ($Report) {
        Resolve-LocalPath $Report
    }
    else {
        Join-Path $scratchRoot 'reports/bundled-libs.jsonl'
    }
    $summaryPath = if ($JsonSummary) {
        Resolve-LocalPath $JsonSummary
    }
    else {
        Join-Path $scratchRoot 'reports/bundled-libs-summary.json'
    }
    $dumpPath = if ($DumpDir) { Resolve-LocalPath $DumpDir } else { '' }

    $parseParameters = @{
        Upstream = $internalRoot
        Root = $libsRoot
        Extensions = 'ts'
        MaxFiles = [long]0
        MaxFailures = -1
        MaxFieldDiffs = 1
        ProgressEvery = $ProgressEvery
        TimeoutSeconds = $TimeoutSeconds
        Report = $reportPath
        JsonSummary = $summaryPath
    }
    if ($Go) {
        $parseParameters['Go'] = $Go
    }
    if ($SkipBuild) {
        $parseParameters['SkipBuild'] = $true
    }
    if ($ShowPasses) {
        $parseParameters['ShowPasses'] = $true
    }
    if ($dumpPath) {
        $parseParameters['DumpDir'] = $dumpPath
    }

    $savedEnvironment = @{}
    $environmentSettings = [ordered]@{
        GOWORK = 'off'
        GOPROXY = 'off'
        GOSUMDB = 'off'
        GOTOOLCHAIN = 'go1.27.4'
        NUGET_CERT_REVOCATION_MODE = 'offline'
        DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        DOTNET_NOLOGO = '1'
        MSBUILDDISABLENODEREUSE = '1'
        DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
    }
    foreach ($name in $environmentSettings.Keys) {
        $savedEnvironment[$name] = [System.Environment]::GetEnvironmentVariable($name)
    }

    $parseExitCode = 2
    try {
        foreach ($entry in $environmentSettings.GetEnumerator()) {
            [System.Environment]::SetEnvironmentVariable([string]$entry.Key, [string]$entry.Value)
        }
        & $parseRunner @parseParameters
        $parseExitCode = $LASTEXITCODE
    }
    finally {
        foreach ($entry in $savedEnvironment.GetEnumerator()) {
            [System.Environment]::SetEnvironmentVariable($entry.Key, $entry.Value)
        }
    }

    if ($parseExitCode -ne 0 -and $parseExitCode -ne 1) {
        [System.Console]::Error.WriteLine("run-lib-corpus: parse-corpus exited with code $parseExitCode")
        exit 2
    }

    $result = Validate-LibCorpusReport -ReportPath $reportPath -SummaryPath $summaryPath -ExpectedPaths $expectedPaths
    $issueNames = [string[]]@($result.IssueCounts.Keys)
    [System.Array]::Sort($issueNames, [System.StringComparer]::Ordinal)
    $issueParts = [System.Collections.Generic.List[string]]::new()
    foreach ($issueName in $issueNames) {
        [void]$issueParts.Add("$issueName=$($result.IssueCounts[$issueName])")
    }
    $issueText = if ($issueParts.Count -gt 0) { $issueParts -join ',' } else { 'none' }

    Write-Output "LIBCORPUS_FILE_STATS expected=$($result.ExpectedFiles) processed=$($result.ProcessedFiles) passed=$($result.Passed) mismatched=$($result.Mismatched) probeFailures=$($result.ProbeFailures) failed=$($result.Failed) missing=$(@($result.Problems | Where-Object { $_ -like 'REPORT_MISSING_FILE *' }).Count) extra=$(@($result.Problems | Where-Object { $_ -like 'REPORT_EXTRA_FILE *' }).Count)"
    Write-Output "LIBCORPUS_GO_DIFF goOk=$($result.GoSucceeded) csharpOk=$($result.CSharpSucceeded) nodes=$($result.Nodes) diagnostics=$($result.Diagnostics) firstDifferences=$($result.Mismatched)"
    Write-Output "LIBCORPUS_ISSUE_CLASSES $issueText"

    if ($result.Problems.Count -gt 0) {
        foreach ($problem in $result.Problems) {
            Write-Output "LIBCORPUS_REPORT_PROBLEM $problem"
        }
    }

    $strictPass = $parseExitCode -eq 0 -and
        $result.Problems.Count -eq 0 -and
        $result.ExpectedFiles -eq $expectedFileCount -and
        $result.ProcessedFiles -eq $expectedFileCount -and
        $result.Passed -eq $expectedFileCount -and
        $result.Mismatched -eq 0 -and
        $result.ProbeFailures -eq 0 -and
        $result.Failed -eq 0 -and
        $result.GoSucceeded -eq $expectedFileCount -and
        $result.CSharpSucceeded -eq $expectedFileCount

    if (-not $strictPass) {
        Write-Output "LIBCORPUS_FAIL files=116 passed=$($result.Passed) mismatched=$($result.Mismatched) failed=$($result.Failed) reportProblems=$($result.Problems.Count)"
        exit 1
    }

    Write-Output "LIBCORPUS_OK files=116 passed=116 mismatched=0 failed=0 firstDifferences=0 nodes=$($result.Nodes) diagnostics=$($result.Diagnostics)"
    exit 0
}
catch {
    [System.Console]::Error.WriteLine('run-lib-corpus: ' + $_.Exception.Message)
    exit 2
}
