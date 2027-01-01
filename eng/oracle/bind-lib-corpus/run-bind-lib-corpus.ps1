# Apache-2.0 modifications: strict offline acceptance wrapper that drives the
# existing bind-corpus Go/C# differential over the locked 116 bundled libs.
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
$bindCorpusRoot = Join-Path $repoRoot 'eng/oracle/bind-corpus'
$bindRunner = Join-Path $bindCorpusRoot 'run-bind-corpus.ps1'
$libCorpusRoot = Join-Path $repoRoot 'eng/oracle/lib-corpus'
$bundledLockVerifier = Join-Path $libCorpusRoot 'verify-locked-corpus.ps1'
$manifestPath = Join-Path $libCorpusRoot 'locked-corpus/bundled-libs.sha256'
$upstreamLockVerifier = Join-Path $repoRoot 'eng/oracle/scripts/verify-upstream.ps1'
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

function Get-JsonObjectPropertyCount {
    param(
        [AllowNull()][object]$Object,
        [Parameter(Mandatory = $true)][string]$Name
    )
    $value = Get-JsonField -Object $Object -Name $Name
    if ($null -eq $value) {
        return 0
    }
    return @($value.PSObject.Properties).Count
}

function Get-LockedManifestPaths {
    param([Parameter(Mandatory = $true)][string]$Path)

    $names = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $lines = [System.IO.File]::ReadAllLines($Path, [System.Text.UTF8Encoding]::new($false))
    for ($index = 0; $index -lt $lines.Length; $index++) {
        $line = $lines[$index]
        if ($line -cnotmatch '^[0-9a-f]{64}  ([^/\\:]+)$') {
            throw "Invalid bundled-libs manifest entry at line $($index + 1) in $Path"
        }
        $relativePath = $Matches[1]
        if (-not $relativePath.EndsWith('.d.ts', [System.StringComparison]::Ordinal)) {
            throw "Manifest entry is not a .d.ts file at line $($index + 1) in $Path"
        }
        if (-not $names.Add($relativePath)) {
            throw "Duplicate bundled-libs manifest entry '$relativePath'"
        }
    }
    if ($names.Count -ne $expectedFileCount) {
        throw "Bundled-libs manifest contains $($names.Count) entries; expected $expectedFileCount"
    }

    [string[]]$sortedPaths = @($names)
    [System.Array]::Sort($sortedPaths, [System.StringComparer]::Ordinal)
    return [pscustomobject]@{
        Paths = $sortedPaths
        Lookup = $names
    }
}

function Format-CompactJsonValue {
    param([AllowNull()][object]$Value)
    if ($null -eq $Value) {
        return 'null'
    }
    return ConvertTo-Json -InputObject $Value -Compress -Depth 8
}

function Add-IssueCount {
    param(
        [Parameter(Mandatory = $true)][System.Collections.Generic.Dictionary[string, int]]$Counts,
        [Parameter(Mandatory = $true)][string]$Name
    )
    if ($Counts.ContainsKey($Name)) {
        $Counts[$Name]++
    }
    else {
        $Counts.Add($Name, 1)
    }
}

function Validate-BindLibCorpusReport {
    param(
        [Parameter(Mandatory = $true)][string]$ReportPath,
        [Parameter(Mandatory = $true)][string]$SummaryPath,
        [Parameter(Mandatory = $true)][object]$ExpectedPaths,
        [Parameter(Mandatory = $true)][int]$ProbeTimeoutSeconds
    )

    $problems = [System.Collections.Generic.List[string]]::new()
    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $seenIds = [System.Collections.Generic.HashSet[long]]::new()
    $issueCounts = [System.Collections.Generic.Dictionary[string, int]]::new([System.StringComparer]::Ordinal)
    $issueSamples = [System.Collections.Generic.Dictionary[string, object]]::new([System.StringComparer]::Ordinal)
    $unsupportedCounts = [System.Collections.Generic.Dictionary[string, int]]::new([System.StringComparer]::Ordinal)
    $passedCount = 0
    $mismatchCount = 0
    $probeFailureCount = 0
    $goSuccessCount = 0
    $csharpSuccessCount = 0
    [long]$sourceSymbolCount = 0
    [long]$nodeCount = 0
    [long]$tableCount = 0
    [long]$symbolRecordCount = 0
    [long]$diagnosticCount = 0
    $timeoutCount = 0
    $crashCount = 0
    $protocolFailureCount = 0
    $probeErrorCount = 0
    $unsupportedCount = 0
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
            if ($null -eq $row) {
                [void]$problems.Add("REPORT_NULL_RECORD line=$($lineIndex + 1)")
                continue
            }

            $recordCount++
            if ((Get-JsonField $row 'schemaVersion') -ne 1) {
                [void]$problems.Add("REPORT_SCHEMA line=$($lineIndex + 1)")
            }

            [long]$parsedId = 0
            $rawId = Get-JsonField $row 'id'
            if ($null -eq $rawId -or
                -not [long]::TryParse(
                    [string]$rawId,
                    [System.Globalization.NumberStyles]::Integer,
                    [System.Globalization.CultureInfo]::InvariantCulture,
                    [ref]$parsedId) -or
                $parsedId -le 0) {
                [void]$problems.Add("REPORT_INVALID_ID line=$($lineIndex + 1)")
            }
            elseif (-not $seenIds.Add($parsedId)) {
                [void]$problems.Add("REPORT_DUPLICATE_ID id=$parsedId")
            }

            $path = Get-JsonField $row 'path'
            if ($path -isnot [string] -or [string]::IsNullOrEmpty($path)) {
                [void]$problems.Add("REPORT_INVALID_PATH line=$($lineIndex + 1)")
            }
            else {
                if (-not $ExpectedPaths.Lookup.Contains($path)) {
                    [void]$problems.Add("REPORT_EXTRA_FILE $path")
                }
                if (-not $seen.Add($path)) {
                    [void]$problems.Add("REPORT_DUPLICATE_FILE $path")
                }
            }
            $group = Get-JsonField $row 'group'
            if ($group -isnot [string] -or $group -cne 'file') {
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

            if ($null -eq $go) {
                [void]$problems.Add("REPORT_MISSING_GO_SUMMARY file=$path")
            }
            if ($goStatus -ceq 'ok') {
                $goSuccessCount++
                $sourceSymbolCount += [long](Get-JsonField $go 'sourceSymbolCount')
                $nodeCount += [long](Get-JsonField $go 'nodeCount')
                $tableCount += [long](Get-JsonField $go 'tableCount')
                $symbolRecordCount += [long](Get-JsonField $go 'symbolRecordCount')
                $diagnosticCount += [long](Get-JsonField $go 'diagnosticCount')
            }
            if ($csharpStatus -ceq 'ok') {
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
                    if ($failureClassCount -ne 0 -or
                        $differenceCount -ne 0 -or
                        $null -ne $firstDifference -or
                        $differencesTruncated -eq $true) {
                        [void]$problems.Add("REPORT_PASS_HAS_DIFFERENCES file=$path")
                    }
                    foreach ($field in @(
                        'scriptKind',
                        'sourceSymbolCount',
                        'nodeCount',
                        'tableCount',
                        'symbolRecordCount',
                        'diagnosticCount')) {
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
                    if ($differenceCount -gt 1 -or $differencesTruncated -eq $true) {
                        [void]$problems.Add("REPORT_MISMATCH_DIFF_LIMIT file=$path")
                    }
                    $primaryClass = Get-JsonField $firstDifference 'class'
                    if ($primaryClass -isnot [string] -or [string]::IsNullOrEmpty($primaryClass)) {
                        $classes = Get-JsonField $row 'failureClasses'
                        if ($failureClassCount -gt 0) {
                            $primaryClass = [string](@($classes)[0])
                        }
                    }
                    if ($primaryClass -isnot [string] -or [string]::IsNullOrEmpty($primaryClass)) {
                        $primaryClass = 'mismatch_unclassified'
                    }
                    Add-IssueCount -Counts $issueCounts -Name $primaryClass
                    if (-not $issueSamples.ContainsKey($primaryClass)) {
                        $issueSamples.Add($primaryClass, [pscustomobject]@{
                            Kind = 'mismatch'
                            File = [string]$path
                            Field = [string](Get-JsonField $firstDifference 'field')
                            FieldPath = [string](Get-JsonField $firstDifference 'path')
                            Go = [string](Get-JsonField $firstDifference 'go')
                            CSharp = [string](Get-JsonField $firstDifference 'csharp')
                        })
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
                    $classes = @(Get-JsonField $row 'failureClasses')
                    $primaryClass = if ($failureClassCount -gt 0) {
                        [string]$classes[0]
                    }
                    else {
                        'probe_failure_unclassified'
                    }
                    Add-IssueCount -Counts $issueCounts -Name $primaryClass

                    $statuses = [System.Collections.Generic.List[string]]::new()
                    if ($goStatus) { [void]$statuses.Add([string]$goStatus) }
                    if ($csharpStatus) { [void]$statuses.Add([string]$csharpStatus) }
                    if ($statuses.Contains('timeout')) {
                        $timeoutCount++
                    }
                    elseif ($statuses.Contains('crash')) {
                        $crashCount++
                    }
                    elseif ($statuses.Contains('protocol') -or $statuses.Contains('start_failed')) {
                        $protocolFailureCount++
                    }
                    elseif ($statuses.Contains('error')) {
                        $probeErrorCount++
                    }

                    $csharpErrorClass = [string](Get-JsonField $csharp 'errorClass')
                    if ($csharpStatus -cne 'ok' -and
                        $csharpErrorClass.StartsWith('csharp_not_supported', [System.StringComparison]::Ordinal)) {
                        $unsupportedCount++
                        Add-IssueCount -Counts $unsupportedCounts -Name $csharpErrorClass
                    }

                    if (-not $issueSamples.ContainsKey($primaryClass)) {
                        $errorSummary = $csharp
                        if ($null -eq $errorSummary -or (Get-JsonField $errorSummary 'status') -ceq 'ok') {
                            $errorSummary = $go
                        }
                        $issueSamples.Add($primaryClass, [pscustomobject]@{
                            Kind = 'probe_failure'
                            File = [string]$path
                            ErrorClass = [string](Get-JsonField $errorSummary 'errorClass')
                            ErrorStage = [string](Get-JsonField $errorSummary 'errorStage')
                            ErrorType = [string](Get-JsonField $errorSummary 'errorType')
                            Message = [string](Get-JsonField $errorSummary 'message')
                        })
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

    foreach ($expectedPath in $ExpectedPaths.Paths) {
        if (-not $seen.Contains($expectedPath)) {
            [void]$problems.Add("REPORT_MISSING_FILE $expectedPath")
        }
    }
    if ($recordCount -ne $expectedFileCount) {
        [void]$problems.Add("REPORT_FILE_COUNT_MISMATCH expected=$expectedFileCount actual=$recordCount")
    }

    $failedCount = $mismatchCount + $probeFailureCount
    $summary = $null
    if (-not (Test-Path -LiteralPath $SummaryPath -PathType Leaf)) {
        [void]$problems.Add("SUMMARY_MISSING $SummaryPath")
    }
    else {
        try {
            $summary = [System.IO.File]::ReadAllText(
                $SummaryPath,
                [System.Text.UTF8Encoding]::new($false)) | ConvertFrom-Json -Depth 32
        }
        catch {
            [void]$problems.Add('SUMMARY_INVALID_JSON')
        }
    }

    if ($null -ne $summary) {
        $expectedSummary = [ordered]@{
            schemaVersion = 1
            mode = 'compare'
            timeoutMilliseconds = [long]$ProbeTimeoutSeconds * 1000
            files = $expectedFileCount
            passed = $passedCount
            mismatched = $mismatchCount
            probeFailures = $probeFailureCount
            failed = $failedCount
            timeouts = $timeoutCount
            crashes = $crashCount
            protocolFailures = $protocolFailureCount
            probeErrors = $probeErrorCount
            goSucceeded = $goSuccessCount
            csharpSucceeded = $csharpSuccessCount
            sourceSymbols = $sourceSymbolCount
            nodes = $nodeCount
            tables = $tableCount
            symbolRecords = $symbolRecordCount
            diagnostics = $diagnosticCount
            detailsPrinted = $failedCount
            stopped = $false
        }
        foreach ($entry in $expectedSummary.GetEnumerator()) {
            $actual = Get-JsonField $summary $entry.Key
            if ($entry.Key -cin @('mode') -and $actual -is [string]) {
                if ($actual -cne $entry.Value) {
                    [void]$problems.Add(
                        "SUMMARY_FIELD_MISMATCH field=$($entry.Key) expected=$($entry.Value) actual=$actual")
                }
            }
            elseif ($actual -ne $entry.Value) {
                [void]$problems.Add(
                    "SUMMARY_FIELD_MISMATCH field=$($entry.Key) expected=$($entry.Value) actual=$actual")
            }
        }

        $mismatchFieldProperties = Get-JsonObjectPropertyCount $summary 'mismatchFields'
        $failureClassProperties = Get-JsonObjectPropertyCount $summary 'failureClasses'
        if ($failedCount -eq 0) {
            if ($mismatchFieldProperties -ne 0) {
                [void]$problems.Add('SUMMARY_UNEXPECTED_MISMATCH_FIELDS')
            }
            if ($failureClassProperties -ne 0) {
                [void]$problems.Add('SUMMARY_UNEXPECTED_FAILURE_CLASSES')
            }
        }
        else {
            if ($mismatchCount -gt 0 -and $mismatchFieldProperties -eq 0) {
                [void]$problems.Add('SUMMARY_MISSING_MISMATCH_FIELDS')
            }
            if ($failureClassProperties -eq 0) {
                [void]$problems.Add('SUMMARY_MISSING_FAILURE_CLASSES')
            }
        }

        $groupsProperty = Get-JsonField $summary 'groups'
        $groups = if ($null -eq $groupsProperty) { @() } else { @($groupsProperty) }
        if ($groups.Count -ne 1) {
            [void]$problems.Add("SUMMARY_GROUP_COUNT expected=1 actual=$($groups.Count)")
        }
        else {
            $groupSummary = $groups[0]
            if ((Get-JsonField $groupSummary 'label') -cne 'file' -or
                (Get-JsonField $groupSummary 'kind') -cne 'file') {
                [void]$problems.Add('SUMMARY_GROUP_IDENTITY')
            }
            $expectedGroup = [ordered]@{
                files = $expectedFileCount
                passed = $passedCount
                mismatched = $mismatchCount
                probeFailures = $probeFailureCount
                failed = $failedCount
                timeouts = $timeoutCount
                crashes = $crashCount
                protocolFailures = $protocolFailureCount
                probeErrors = $probeErrorCount
                goSucceeded = $goSuccessCount
                csharpSucceeded = $csharpSuccessCount
                sourceSymbols = $sourceSymbolCount
                nodes = $nodeCount
                tables = $tableCount
                symbolRecords = $symbolRecordCount
                diagnostics = $diagnosticCount
            }
            foreach ($entry in $expectedGroup.GetEnumerator()) {
                if ((Get-JsonField $groupSummary $entry.Key) -ne $entry.Value) {
                    [void]$problems.Add("SUMMARY_GROUP_FIELD_MISMATCH field=$($entry.Key)")
                }
            }
        }
    }

    return [pscustomobject]@{
        Problems = $problems
        ExpectedFiles = $ExpectedPaths.Paths.Count
        ProcessedFiles = $recordCount
        Passed = $passedCount
        Mismatched = $mismatchCount
        ProbeFailures = $probeFailureCount
        Failed = $failedCount
        GoSucceeded = $goSuccessCount
        CSharpSucceeded = $csharpSuccessCount
        SourceSymbols = $sourceSymbolCount
        Nodes = $nodeCount
        Tables = $tableCount
        SymbolRecords = $symbolRecordCount
        Diagnostics = $diagnosticCount
        Unsupported = $unsupportedCount
        UnsupportedCounts = $unsupportedCounts
        IssueCounts = $issueCounts
        IssueSamples = $issueSamples
    }
}

try {
    if ($TimeoutSeconds -le 0) {
        throw 'TimeoutSeconds must be positive.'
    }
    if ($ProgressEvery -lt 0) {
        throw 'ProgressEvery must be zero or positive.'
    }
    foreach ($requiredPath in @($bindRunner, $bundledLockVerifier, $manifestPath, $upstreamLockVerifier)) {
        if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
            throw "Required existing harness or lock file not found: $requiredPath"
        }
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

    $lockedPaths = Get-LockedManifestPaths -Path $manifestPath
    [string[]]$filePaths = @($lockedPaths.Paths | ForEach-Object {
        Join-Path $libsRoot $_
    })

    $scratchRoot = Join-Path $scriptRoot '.scratch'
    $reportPath = if ($Report) {
        Resolve-LocalPath $Report
    }
    else {
        Join-Path $scratchRoot 'reports/bundled-libs-binder.jsonl'
    }
    $summaryPath = if ($JsonSummary) {
        Resolve-LocalPath $JsonSummary
    }
    else {
        Join-Path $scratchRoot 'reports/bundled-libs-binder-summary.json'
    }
    $dumpPath = if ($DumpDir) { Resolve-LocalPath $DumpDir } else { '' }

    $bindParameters = @{
        Upstream = $internalRoot
        File = $filePaths
        MaxFiles = [long]0
        MaxFailures = -1
        MaxFieldDiffs = 1
        ProgressEvery = $ProgressEvery
        TimeoutSeconds = $TimeoutSeconds
        Report = $reportPath
        JsonSummary = $summaryPath
    }
    if ($Go) {
        $bindParameters['Go'] = $Go
    }
    if ($SkipBuild) {
        $bindParameters['SkipBuild'] = $true
    }
    if ($ShowPasses) {
        $bindParameters['ShowPasses'] = $true
    }
    if ($dumpPath) {
        $bindParameters['DumpDir'] = $dumpPath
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

    $bindExitCode = 2
    try {
        foreach ($entry in $environmentSettings.GetEnumerator()) {
            [System.Environment]::SetEnvironmentVariable([string]$entry.Key, [string]$entry.Value)
        }
        & $bindRunner @bindParameters
        $bindExitCode = $LASTEXITCODE
    }
    finally {
        foreach ($entry in $savedEnvironment.GetEnumerator()) {
            [System.Environment]::SetEnvironmentVariable([string]$entry.Key, $entry.Value)
        }
    }

    if ($bindExitCode -ne 0 -and $bindExitCode -ne 1) {
        [System.Console]::Error.WriteLine("run-bind-lib-corpus: bind-corpus exited with code $bindExitCode")
        exit 2
    }

    $result = Validate-BindLibCorpusReport `
        -ReportPath $reportPath `
        -SummaryPath $summaryPath `
        -ExpectedPaths $lockedPaths `
        -ProbeTimeoutSeconds $TimeoutSeconds

    $issueNames = [string[]]@($result.IssueCounts.Keys)
    [System.Array]::Sort($issueNames, [System.StringComparer]::Ordinal)
    $issueParts = [System.Collections.Generic.List[string]]::new()
    foreach ($issueName in $issueNames) {
        [void]$issueParts.Add("$issueName=$($result.IssueCounts[$issueName])")
    }
    $issueText = if ($issueParts.Count -gt 0) { $issueParts -join ',' } else { 'none' }

    $unsupportedNames = [string[]]@($result.UnsupportedCounts.Keys)
    [System.Array]::Sort($unsupportedNames, [System.StringComparer]::Ordinal)
    $unsupportedParts = [System.Collections.Generic.List[string]]::new()
    foreach ($unsupportedName in $unsupportedNames) {
        [void]$unsupportedParts.Add("$unsupportedName=$($result.UnsupportedCounts[$unsupportedName])")
    }
    $unsupportedText = if ($unsupportedParts.Count -gt 0) { $unsupportedParts -join ',' } else { 'none' }

    Write-Output "BINDLIBCORPUS_FILE_STATS expected=$($result.ExpectedFiles) processed=$($result.ProcessedFiles) passed=$($result.Passed) mismatched=$($result.Mismatched) probeFailures=$($result.ProbeFailures) failed=$($result.Failed) missing=$(@($result.Problems | Where-Object { $_ -like 'REPORT_MISSING_FILE *' }).Count) extra=$(@($result.Problems | Where-Object { $_ -like 'REPORT_EXTRA_FILE *' }).Count)"
    Write-Output "BINDLIBCORPUS_GO_DIFF goOk=$($result.GoSucceeded) csharpOk=$($result.CSharpSucceeded) nodes=$($result.Nodes) tables=$($result.Tables) symbols=$($result.SymbolRecords) diagnostics=$($result.Diagnostics) firstDifferences=$($result.Mismatched)"
    Write-Output "BINDLIBCORPUS_ISSUE_CLASSES $issueText"
    Write-Output "BINDLIBCORPUS_UNSUPPORTED count=$($result.Unsupported) classes=$unsupportedText"

    foreach ($issueName in $issueNames) {
        $sample = $result.IssueSamples[$issueName]
        if ($sample.Kind -ceq 'mismatch') {
            Write-Output ("BINDLIBCORPUS_MINIMAL_REPRO class=$issueName file=$($sample.File) status=mismatch field=$($sample.Field) path=$($sample.FieldPath) go=$(Format-CompactJsonValue $sample.Go) csharp=$(Format-CompactJsonValue $sample.CSharp)")
        }
        else {
            Write-Output ("BINDLIBCORPUS_MINIMAL_REPRO class=$issueName file=$($sample.File) status=probe_failure errorClass=$($sample.ErrorClass) stage=$($sample.ErrorStage) type=$($sample.ErrorType) message=$(Format-CompactJsonValue $sample.Message)")
        }
    }

    if ($result.Problems.Count -gt 0) {
        foreach ($problem in $result.Problems) {
            Write-Output "BINDLIBCORPUS_REPORT_PROBLEM $problem"
        }
    }

    $strictPass = $bindExitCode -eq 0 -and
        $result.Problems.Count -eq 0 -and
        $result.ExpectedFiles -eq $expectedFileCount -and
        $result.ProcessedFiles -eq $expectedFileCount -and
        $result.Passed -eq $expectedFileCount -and
        $result.Mismatched -eq 0 -and
        $result.ProbeFailures -eq 0 -and
        $result.Failed -eq 0 -and
        $result.GoSucceeded -eq $expectedFileCount -and
        $result.CSharpSucceeded -eq $expectedFileCount -and
        $result.Unsupported -eq 0

    if (-not $strictPass) {
        Write-Output "BINDLIBCORPUS_FAIL files=116 passed=$($result.Passed) mismatched=$($result.Mismatched) probeFailures=$($result.ProbeFailures) failed=$($result.Failed) unsupported=$($result.Unsupported) reportProblems=$($result.Problems.Count)"
        exit 1
    }

    Write-Output "BINDLIBCORPUS_OK files=116 passed=116 mismatched=0 failed=0 firstDifferences=0 unsupported=0 nodes=$($result.Nodes) tables=$($result.Tables) symbols=$($result.SymbolRecords) diagnostics=$($result.Diagnostics)"
    exit 0
}
catch {
    [System.Console]::Error.WriteLine('run-bind-lib-corpus: ' + $_.Exception.Message)
    exit 2
}
