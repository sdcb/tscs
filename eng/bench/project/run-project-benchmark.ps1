#requires -Version 7.0
<#
.SYNOPSIS
Runs the reproducible Go and C# real project-graph load plus full-graph bind benchmark.

.DESCRIPTION
Reuses the graph-corpus locked Vue and Hono inputs, validates workload equivalence
before timing, prewarms the same physical I/O set, launches an isolated process for
each runtime and sample under a two-core affinity cap, and reports time, allocation,
and file counts for loading, binding, and their total. It does not measure type
checking, semantic analysis, emit, or incremental updates.
#>
[CmdletBinding()]
param(
    [ValidateSet('all', 'vue', 'hono')]
    [string]$Corpus = 'all',
    [string]$VueRoot = '',
    [string]$HonoRoot = '',
    [string]$Upstream = '',
    [string]$Go = '',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [ValidateRange(1, 10000)]
    [int]$Warmup = 1,
    [ValidateRange(1, 1000)]
    [int]$Batches = 5,
    [ValidateRange(1, 3600)]
    [int]$TimeoutSeconds = 300,
    [string]$Report = '',
    [switch]$SkipBuild,
    [switch]$VerifyOnly
)

# Apache-2.0 modifications: original reproducible benchmark runner for the
# locked microsoft/TypeScript v7.1.2 Go migration and TypeScriptCS mainline.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$LASTEXITCODE = 0

$benchRoot = [System.IO.Path]::GetFullPath($PSScriptRoot)
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $benchRoot '../../..'))
. (Join-Path $repoRoot 'eng/oracle/scripts/common.ps1')

$savedEnvironment = @{}
$environmentNames = @(
    'GOTOOLCHAIN',
    'GOWORK',
    'GOPROXY',
    'GOSUMDB',
    'GOMAXPROCS',
    'DOTNET_PROCESSOR_COUNT',
    'TSCS_BENCH_EFFECTIVE_CORES',
    'DOTNET_CLI_TELEMETRY_OPTOUT',
    'DOTNET_NOLOGO',
    'MSBUILDDISABLENODEREUSE',
    'DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER'
)
foreach ($name in $environmentNames) {
    $savedEnvironment[$name] = [System.Environment]::GetEnvironmentVariable($name)
}

function Resolve-CorpusRoot {
    param(
        [Parameter(Mandatory = $true)][string]$Label,
        [string]$Explicit,
        [Parameter(Mandatory = $true)][string]$EnvironmentName
    )
    $value = if (-not [string]::IsNullOrWhiteSpace($Explicit)) {
        $Explicit
    }
    else {
        [System.Environment]::GetEnvironmentVariable($EnvironmentName)
    }
    if ([string]::IsNullOrWhiteSpace($value)) {
        throw "$Label root is required. Pass -${Label}Root or set $EnvironmentName."
    }

    $resolved = Resolve-UserPath $value
    if (-not (Test-Path -LiteralPath $resolved -PathType Container)) {
        throw "$Label root not found: $resolved"
    }
    return $resolved
}

function Invoke-External {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$Label
    )
    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Label failed with exit code $LASTEXITCODE."
    }
}

function Get-BenchmarkAffinity {
    param([int]$MaxCores = 2)
    if (-not ([System.OperatingSystem]::IsWindows() -or [System.OperatingSystem]::IsLinux())) {
        throw 'The two-core benchmark requires Windows or Linux process affinity support.'
    }

    $current = [System.Diagnostics.Process]::GetCurrentProcess()
    $rawMask = $current.ProcessorAffinity.ToInt64()
    $available = [System.Numerics.BigInteger]::new($rawMask)
    $one = [System.Numerics.BigInteger]::One
    $zero = [System.Numerics.BigInteger]::Zero
    $selected = $zero
    $count = 0
    for ($bit = 0; $bit -lt 64 -and $count -lt $MaxCores; $bit++) {
        $value = $one -shl $bit
        if (($available -band $value) -ne $zero) {
            $selected = $selected -bor $value
            $count++
        }
    }
    if ($count -eq 0) {
        throw 'No usable processor affinity bits are available.'
    }

    return [pscustomobject]@{
        Mask = [System.IntPtr]::new([long]$selected)
        Count = $count
    }
}

function Invoke-BenchmarkProcess {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [AllowEmptyCollection()][string[]]$Arguments = @(),
        [Parameter(Mandatory = $true)][string]$WorkingDirectory,
        [Parameter(Mandatory = $true)][int]$EffectiveCores,
        [Parameter(Mandatory = $true)][System.IntPtr]$AffinityMask,
        [Parameter(Mandatory = $true)][string]$Label
    )
    $info = [System.Diagnostics.ProcessStartInfo]::new()
    $info.FileName = $FilePath
    $info.WorkingDirectory = $WorkingDirectory
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($argument in $Arguments) {
        [void]$info.ArgumentList.Add([string]$argument)
    }
    $info.Environment['TSCS_BENCH_EFFECTIVE_CORES'] = [string]$EffectiveCores
    $info.Environment['GOMAXPROCS'] = [string]$EffectiveCores
    $info.Environment['DOTNET_PROCESSOR_COUNT'] = [string]$EffectiveCores
    [void]$info.Environment.Remove('FORCE_COLOR')
    $info.Environment['NO_COLOR'] = '1'

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $info
    $stdout = [System.IO.MemoryStream]::new()
    $stderr = [System.IO.MemoryStream]::new()
    try {
        if (-not $process.Start()) {
            throw "Failed to start $Label."
        }
        try {
            $process.ProcessorAffinity = $AffinityMask
        }
        catch {
            try { $process.Kill($true) } catch { try { $process.Kill() } catch { } }
            throw "Failed to enforce the two-core affinity cap for ${Label}: $($_.Exception.Message)"
        }

        $stdoutTask = $process.StandardOutput.BaseStream.CopyToAsync($stdout)
        $stderrTask = $process.StandardError.BaseStream.CopyToAsync($stderr)
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            try { $process.Kill($true) } catch { try { $process.Kill() } catch { } }
            throw "$Label timed out after $TimeoutSeconds seconds."
        }
        $process.WaitForExit()
        $null = $stdoutTask.GetAwaiter().GetResult()
        $null = $stderrTask.GetAwaiter().GetResult()
        $stdoutBytes = $stdout.ToArray()
        $stderrBytes = $stderr.ToArray()
        return [pscustomobject]@{
            ExitCode = $process.ExitCode
            Stdout = Decode-Utf8Lossy $stdoutBytes
            Stderr = Decode-Utf8Lossy $stderrBytes
        }
    }
    finally {
        $stdout.Dispose()
        $stderr.Dispose()
        $process.Dispose()
    }
}

function Read-JsonFile {
    param([Parameter(Mandatory = $true)][string]$Path)
    return (Get-Content -LiteralPath $Path -Raw -Encoding utf8 | ConvertFrom-Json -Depth 32)
}

function Assert-WorkloadMatches {
    param(
        [Parameter(Mandatory = $true)]$GoReport,
        [Parameter(Mandatory = $true)]$CsharpReport,
        [Parameter(Mandatory = $true)][string]$Label,
        [Parameter(Mandatory = $true)][int]$MinimumSourceFiles
    )
    if (-not [bool]$GoReport.ok -or -not [bool]$CsharpReport.ok) {
        throw "Verification report for $Label is not successful."
    }
    if ([string]$GoReport.corpus -cne $Label -or [string]$CsharpReport.corpus -cne $Label) {
        throw "Verification report corpus label mismatch for $Label."
    }

    $fields = @(
        'schemaVersion', 'corpus', 'files', 'physicalFiles', 'bundledFiles', 'libFiles',
        'moduleResolutions', 'typeResolutions', 'configDiagnostics', 'parseDiagnostics',
        'nodeCount', 'textCount', 'identifierCount', 'inputTextBytes', 'graphDigest',
        'boundFiles', 'symbolCount', 'bindDiagnostics', 'bindDigest', 'workloadDigest'
    )
    foreach ($field in $fields) {
        $goValue = $GoReport.workload.$field
        $csValue = $CsharpReport.workload.$field
        if ($goValue -is [string] -or $csValue -is [string]) {
            if ([string]$goValue -cne [string]$csValue) {
                throw "Go/C# workload mismatch for $Label at '$field': Go='$goValue', C#='$csValue'."
            }
        }
        elseif ([double]$goValue -ne [double]$csValue) {
            throw "Go/C# workload mismatch for $Label at '$field': Go='$goValue', C#='$csValue'."
        }
    }

    $goFiles = @($GoReport.physicalFiles)
    $csFiles = @($CsharpReport.physicalFiles)
    if ($goFiles.Count -ne $csFiles.Count) {
        throw "Go/C# physical input count mismatch for ${Label}: Go=$($goFiles.Count), C#=$($csFiles.Count)."
    }
    for ($index = 0; $index -lt $goFiles.Count; $index++) {
        if ([string]$goFiles[$index] -cne [string]$csFiles[$index]) {
            throw "Go/C# physical input order mismatch for $Label at index $index."
        }
        if (-not ([string]$goFiles[$index]).StartsWith('<ROOT>/', [System.StringComparison]::Ordinal)) {
            throw "Physical input $index for $Label is not normalized under <ROOT>/."
        }
    }
    if ([int]$GoReport.workload.schemaVersion -ne 1 -or
        [int]$GoReport.workload.files -lt $MinimumSourceFiles -or
        [int]$GoReport.workload.physicalFiles -ne $goFiles.Count -or
        [int]$GoReport.workload.boundFiles -ne [int]$GoReport.workload.files -or
        [int64]$GoReport.workload.nodeCount -le 0 -or
        [int64]$GoReport.workload.symbolCount -le 0) {
        throw "Locked workload bounds failed for $Label."
    }
    foreach ($digestField in @('graphDigest', 'bindDigest', 'workloadDigest')) {
        $digest = [string]$GoReport.workload.$digestField
        if ($digest -cnotmatch '^[0-9a-f]{64}$') {
            throw "Workload field '$digestField' is not a lowercase SHA-256 digest for $Label."
        }
    }
}

function Get-PrewarmFiles {
    param(
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][AllowEmptyCollection()][string[]]$PortableFiles
    )
    $rootFull = [System.IO.Path]::GetFullPath($Root)
    $comparison = if ([System.OperatingSystem]::IsWindows()) {
        [System.StringComparer]::OrdinalIgnoreCase
    }
    else {
        [System.StringComparer]::Ordinal
    }
    $seen = [System.Collections.Generic.HashSet[string]]::new($comparison)
    $result = [System.Collections.Generic.List[string]]::new()
    $prefix = '<ROOT>/'
    $separator = [System.IO.Path]::DirectorySeparatorChar
    foreach ($portable in $PortableFiles) {
        if (-not $portable.StartsWith($prefix, [System.StringComparison]::Ordinal)) {
            throw "Verified physical file is outside <ROOT>/ for $Root."
        }
        $relative = $portable.Substring($prefix.Length).Replace('/', $separator)
        $full = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($rootFull, $relative))
        Assert-PathUnder -Path $full -Root $rootFull
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
            throw "Verified physical input is missing: $portable"
        }
        if ($seen.Add($full)) {
            [void]$result.Add($full)
        }
    }
    foreach ($fixedName in @('tsconfig.json', 'package.json')) {
        $fixedPath = Join-Path $rootFull $fixedName
        if (Test-Path -LiteralPath $fixedPath -PathType Leaf) {
            $full = [System.IO.Path]::GetFullPath($fixedPath)
            if ($seen.Add($full)) {
                [void]$result.Add($full)
            }
        }
    }

    $enumeration = [System.IO.EnumerationOptions]::new()
    $enumeration.RecurseSubdirectories = $true
    $enumeration.IgnoreInaccessible = $true
    $enumeration.AttributesToSkip = [System.IO.FileAttributes]::ReparsePoint
    foreach ($packagePath in [System.IO.Directory]::EnumerateFiles($rootFull, 'package.json', $enumeration)) {
        $full = [System.IO.Path]::GetFullPath($packagePath)
        if ($seen.Add($full)) {
            [void]$result.Add($full)
        }
    }
    return [string[]]$result.ToArray()
}

function Assert-LockedSourcesLoaded {
    param(
        [Parameter(Mandatory = $true)][string]$Label,
        [Parameter(Mandatory = $true)][string]$ManifestPath,
        [Parameter(Mandatory = $true)][int]$ExpectedCount,
        [Parameter(Mandatory = $true)][AllowEmptyCollection()][string[]]$PhysicalFiles
    )
    $loaded = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($file in $PhysicalFiles) {
        [void]$loaded.Add([string]$file)
    }
    $lines = [System.IO.File]::ReadAllLines($ManifestPath, [System.Text.UTF8Encoding]::new($false))
    if ($lines.Length -ne $ExpectedCount) {
        throw "Locked source manifest for $Label has $($lines.Length) entries; expected $ExpectedCount."
    }
    foreach ($line in $lines) {
        if ($line.Length -lt 67 -or $line[64] -ne ' ' -or $line[65] -ne ' ') {
            throw "Locked source manifest line for $Label is malformed."
        }
        $portable = '<ROOT>/' + $line.Substring(66)
        if (-not $loaded.Contains($portable)) {
            throw "Locked source input was not loaded into the real project graph for ${Label}: $portable"
        }
    }
}

function Warm-FileSystemCache {
    param([Parameter(Mandatory = $true)][AllowEmptyCollection()][string[]]$Files)
    $buffer = [byte[]]::new(128 * 1024)
    [int64]$totalBytes = 0
    $opened = 0
    foreach ($file in $Files) {
        $stream = [System.IO.File]::Open(
            $file,
            [System.IO.FileMode]::Open,
            [System.IO.FileAccess]::Read,
            [System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete)
        try {
            while (($read = $stream.Read($buffer, 0, $buffer.Length)) -gt 0) {
                $totalBytes += $read
            }
        }
        finally {
            $stream.Dispose()
        }
        $opened++
    }
    return [pscustomobject]@{ Files = $opened; Bytes = $totalBytes }
}

function Assert-MeasurementReport {
    param(
        [Parameter(Mandatory = $true)]$Sample,
        [Parameter(Mandatory = $true)][string]$Runtime,
        [Parameter(Mandatory = $true)][string]$Label,
        [Parameter(Mandatory = $true)][string]$ExpectedWorkloadDigest,
        [Parameter(Mandatory = $true)][int]$ExpectedFiles,
        [Parameter(Mandatory = $true)][int]$ExpectedBoundFiles
    )
    if ([string]$Sample.runtime -cne $Runtime -or [string]$Sample.corpus -cne $Label) {
        throw "Measurement identity mismatch for $Label/$Runtime."
    }
    if (-not [bool]$Sample.expectedWorkloadVerified -or
        [string]$Sample.workload.workloadDigest -cne $ExpectedWorkloadDigest) {
        throw "Measured workload digest mismatch for $Label/$Runtime."
    }
    if ([int]$Sample.load.fileCount -ne $ExpectedFiles -or
        [int]$Sample.bind.fileCount -ne $ExpectedFiles -or
        [int]$Sample.bind.boundFileCount -ne $ExpectedBoundFiles -or
        [int]$Sample.total.fileCount -ne $ExpectedFiles -or
        [int]$Sample.total.boundFileCount -ne $ExpectedBoundFiles) {
        throw "Measured file counts mismatch for $Label/$Runtime."
    }
    foreach ($phaseName in @('load', 'bind', 'total')) {
        $phase = $Sample.$phaseName
        if ([int64]$phase.elapsedNs -lt 0 -or [int64]$phase.allocatedBytes -lt 0) {
            throw "Negative measurement in $phaseName for $Label/$Runtime."
        }
    }
    if (-not [bool]$Sample.resourceLimits.enforced -or
        [int]$Sample.resourceLimits.maxCores -ne 2 -or
        [int]$Sample.resourceLimits.effectiveProcessors -lt 1 -or
        [int]$Sample.resourceLimits.effectiveProcessors -gt 2) {
        throw "Measurement process did not report the enforced two-core cap for $Label/$Runtime."
    }
}

function Get-Median {
    param([Parameter(Mandatory = $true)][double[]]$Values)
    if ($Values.Count -eq 0) {
        throw 'Median requires at least one sample.'
    }
    $sorted = @($Values | Sort-Object)
    $middle = [int][Math]::Floor($sorted.Count / 2)
    if (($sorted.Count % 2) -eq 1) {
        return [double]$sorted[$middle]
    }
    return ([double]$sorted[$middle - 1] + [double]$sorted[$middle]) / 2.0
}

function Get-Medians {
    param(
        [Parameter(Mandatory = $true)][AllowEmptyCollection()][object[]]$Samples,
        [Parameter(Mandatory = $true)][int]$ExpectedFiles,
        [Parameter(Mandatory = $true)][int]$ExpectedBoundFiles
    )
    $result = [ordered]@{}
    foreach ($phaseName in @('load', 'bind', 'total')) {
        [double[]]$elapsed = @($Samples | ForEach-Object { [double]$_.$phaseName.elapsedNs })
        [double[]]$allocated = @($Samples | ForEach-Object { [double]$_.$phaseName.allocatedBytes })
        $fileCounts = @($Samples | ForEach-Object { [int]$_.$phaseName.fileCount } | Select-Object -Unique)
        if ($fileCounts.Count -ne 1 -or $fileCounts[0] -ne $ExpectedFiles) {
            throw "Inconsistent file counts across samples for phase $phaseName."
        }
        $phase = [ordered]@{
            elapsedNs = Get-Median -Values $elapsed
            allocatedBytes = Get-Median -Values $allocated
            fileCount = $ExpectedFiles
        }
        if ($phaseName -ne 'load') {
            $boundCounts = @($Samples | ForEach-Object { [int]$_.$phaseName.boundFileCount } | Select-Object -Unique)
            if ($boundCounts.Count -ne 1 -or $boundCounts[0] -ne $ExpectedBoundFiles) {
                throw "Inconsistent bound file counts across samples for phase $phaseName."
            }
            $phase.boundFileCount = $ExpectedBoundFiles
        }
        $result[$phaseName] = $phase
    }
    return $result
}

$exitCode = 0
try {
    $selectedLabels = if ($Corpus -eq 'all') { @('vue', 'hono') } else { @($Corpus) }
    $roots = @{}
    if ($selectedLabels -contains 'vue') {
        $roots['vue'] = Resolve-CorpusRoot -Label 'Vue' -Explicit $VueRoot -EnvironmentName 'TSCS_GRAPH_CORPUS_VUE_ROOT'
    }
    if ($selectedLabels -contains 'hono') {
        $roots['hono'] = Resolve-CorpusRoot -Label 'Hono' -Explicit $HonoRoot -EnvironmentName 'TSCS_GRAPH_CORPUS_HONO_ROOT'
    }

    if ([string]::IsNullOrWhiteSpace($Upstream)) {
        $siblingUpstream = [System.IO.Path]::GetFullPath((Join-Path $repoRoot '../upstream/tsc'))
        if (Test-Path -LiteralPath $siblingUpstream -PathType Container) {
            $Upstream = $siblingUpstream
        }
        else {
            $Upstream = Join-Path $repoRoot '.reference/TypeScript/tsc'
        }
    }
    $upstreamResolved = Resolve-UserPath $Upstream
    $upstreamLeaf = [System.IO.Path]::GetFileName($upstreamResolved.TrimEnd('\', '/'))
    $upstreamPath = if ($upstreamLeaf -ieq 'internal' -and
        (Test-Path -LiteralPath (Join-Path $upstreamResolved 'compiler/fileloader.go') -PathType Leaf)) {
        [System.IO.Path]::GetFullPath((Join-Path $upstreamResolved '..'))
    }
    else {
        $upstreamResolved
    }
    if (-not (Test-Path -LiteralPath (Join-Path $upstreamPath 'internal/compiler/program.go') -PathType Leaf) -or
        -not (Test-Path -LiteralPath (Join-Path $upstreamPath 'internal/binder/binder.go') -PathType Leaf)) {
        throw "Locked upstream compiler and binder were not found under: $upstreamPath"
    }
    & (Join-Path $repoRoot 'eng/oracle/scripts/verify-upstream.ps1') -Upstream $upstreamPath -Quiet
    if ($LASTEXITCODE -ne 0) {
        throw 'Locked upstream verification failed.'
    }

    $lockArguments = @{ Corpus = $Corpus; Quiet = $true }
    if ($roots.ContainsKey('vue')) { $lockArguments.VueRoot = $roots['vue'] }
    if ($roots.ContainsKey('hono')) { $lockArguments.HonoRoot = $roots['hono'] }
    & (Join-Path $repoRoot 'eng/oracle/graph-corpus/verify-locked-corpus.ps1') @lockArguments
    if ($LASTEXITCODE -ne 0) {
        throw 'Graph-corpus locked Vue/Hono input validation failed.'
    }

    $goInfo = Get-Go127 -Explicit $Go
    if ($goInfo.Version -ne 'go1.27.4') {
        throw "Go 1.27.4 is required for this reproducible benchmark; found $($goInfo.Version) at $($goInfo.Path)."
    }
    $goExe = $goInfo.Path
    $dotnetCommand = Get-Command dotnet -CommandType Application | Select-Object -First 1
    if ($null -eq $dotnetCommand) {
        throw 'dotnet was not found on PATH.'
    }
    $dotnetExe = $dotnetCommand.Source

    $affinity = Get-BenchmarkAffinity -MaxCores 2
    $effectiveCores = $affinity.Count
    [System.Environment]::SetEnvironmentVariable('GOTOOLCHAIN', 'local')
    [System.Environment]::SetEnvironmentVariable('GOWORK', 'off')
    [System.Environment]::SetEnvironmentVariable('GOPROXY', 'off')
    [System.Environment]::SetEnvironmentVariable('GOSUMDB', 'off')
    [System.Environment]::SetEnvironmentVariable('GOMAXPROCS', [string]$effectiveCores)
    [System.Environment]::SetEnvironmentVariable('DOTNET_PROCESSOR_COUNT', [string]$effectiveCores)
    [System.Environment]::SetEnvironmentVariable('TSCS_BENCH_EFFECTIVE_CORES', [string]$effectiveCores)
    [System.Environment]::SetEnvironmentVariable('DOTNET_CLI_TELEMETRY_OPTOUT', '1')
    [System.Environment]::SetEnvironmentVariable('DOTNET_NOLOGO', '1')
    [System.Environment]::SetEnvironmentVariable('MSBUILDDISABLENODEREUSE', '1')
    [System.Environment]::SetEnvironmentVariable('DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER', '1')

    $scratchRoot = Join-Path $benchRoot '.scratch/project-benchmark'
    $binRoot = Join-Path $scratchRoot 'bin'
    [System.IO.Directory]::CreateDirectory($scratchRoot) | Out-Null
    [System.IO.Directory]::CreateDirectory($binRoot) | Out-Null
    $exeSuffix = if ([System.OperatingSystem]::IsWindows()) { '.exe' } else { '' }
    $goProbe = Join-Path $binRoot ('project-benchmark-go' + $exeSuffix)
    $csDll = Join-Path $benchRoot "bin/$Configuration/net11.0/ProjectBenchmark.dll"
    $reportPath = if ([string]::IsNullOrWhiteSpace($Report)) {
        Join-Path $scratchRoot 'report.json'
    }
    else {
        Resolve-UserPath $Report
    }

    if (-not $SkipBuild) {
        $modFilePath = Join-Path $scratchRoot 'project-benchmark.mod'
        $sumFilePath = Join-Path $scratchRoot 'project-benchmark.sum'
        $modText = Get-Content -LiteralPath (Join-Path $benchRoot 'go.mod') -Raw
        $replaceTarget = $upstreamPath.Replace('\', '/')
        $modText = $modText -replace '(?m)^replace github\.com/microsoft/TypeScript/tsc => .+$', "replace github.com/microsoft/TypeScript/tsc => $replaceTarget"
        [System.IO.File]::WriteAllText($modFilePath, $modText.TrimEnd() + "`n", [System.Text.UTF8Encoding]::new($false))
        $upstreamSum = Join-Path $upstreamPath 'go.sum'
        $sumSource = if (Test-Path -LiteralPath $upstreamSum -PathType Leaf) {
            $upstreamSum
        }
        else {
            Join-Path $repoRoot 'eng/oracle/go.sum'
        }
        Copy-Item -LiteralPath $sumSource -Destination $sumFilePath -Force

        Push-Location $benchRoot
        try {
            $pathComparison = if ([System.OperatingSystem]::IsWindows()) {
                [System.StringComparison]::OrdinalIgnoreCase
            }
            else {
                [System.StringComparison]::Ordinal
            }
            $expectedModule = [System.IO.Path]::GetFullPath($upstreamPath).TrimEnd('\', '/')
            $moduleOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -m -f '{{.Dir}}' github.com/microsoft/TypeScript/tsc
            if ($LASTEXITCODE -ne 0 -or -not $moduleOutput) {
                throw "Failed to resolve github.com/microsoft/TypeScript/tsc through $modFilePath."
            }
            $resolvedModule = [System.IO.Path]::GetFullPath(([string]($moduleOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
            if (-not $resolvedModule.Equals($expectedModule, $pathComparison)) {
                throw "Go module resolved to '$resolvedModule', expected locked upstream '$expectedModule'."
            }

            foreach ($packagePath in @('internal/compiler', 'internal/binder')) {
                $packageOutput = & $goExe list -mod=readonly "-modfile=$modFilePath" -f '{{.Dir}}' "github.com/microsoft/TypeScript/tsc/$packagePath"
                if ($LASTEXITCODE -ne 0 -or -not $packageOutput) {
                    throw "Failed to resolve $packagePath through $modFilePath."
                }
                $resolvedPackage = [System.IO.Path]::GetFullPath(([string]($packageOutput | Select-Object -First 1)).Trim()).TrimEnd('\', '/')
                $expectedPackage = [System.IO.Path]::GetFullPath((Join-Path $upstreamPath $packagePath)).TrimEnd('\', '/')
                if (-not $resolvedPackage.Equals($expectedPackage, $pathComparison)) {
                    throw "Go package $packagePath resolved to '$resolvedPackage', expected '$expectedPackage'."
                }
            }

            Invoke-External -FilePath $goExe -Label 'Go project benchmark build' -Arguments @(
                'build',
                '-mod=readonly',
                "-modfile=$modFilePath",
                '-trimpath',
                '-buildvcs=false',
                '-o',
                $goProbe,
                './go-benchmark'
            )
        }
        finally {
            Pop-Location
        }

        Invoke-External -FilePath $dotnetExe -Label 'C# project benchmark build' -Arguments @(
            'build',
            (Join-Path $benchRoot 'ProjectBenchmark.csproj'),
            '-c',
            $Configuration,
            '-m:1',
            '-nr:false',
            '--nologo',
            '--disable-build-servers',
            '-v:minimal'
        )
    }

    if (-not (Test-Path -LiteralPath $goProbe -PathType Leaf)) {
        throw "Go project benchmark executable not found: $goProbe"
    }
    if (-not (Test-Path -LiteralPath $csDll -PathType Leaf)) {
        throw "C# project benchmark assembly not found: $csDll"
    }

    $runtimeBinary = @{
        go = $goProbe
        csharp = $dotnetExe
    }
    function Invoke-BenchmarkRuntime {
        param(
            [Parameter(Mandatory = $true)][ValidateSet('go', 'csharp')][string]$Runtime,
            [Parameter(Mandatory = $true)][string[]]$RuntimeArguments,
            [Parameter(Mandatory = $true)][string]$Label
        )
        $nativeArguments = if ($Runtime -eq 'go') {
            $RuntimeArguments
        }
        else {
            @($csDll) + $RuntimeArguments
        }
        $result = Invoke-BenchmarkProcess `
            -FilePath $runtimeBinary[$Runtime] `
            -Arguments $nativeArguments `
            -WorkingDirectory $benchRoot `
            -EffectiveCores $effectiveCores `
            -AffinityMask $affinity.Mask `
            -Label $Label
        if ($result.ExitCode -ne 0) {
            $detail = $result.Stderr.Trim()
            throw "$Label failed with exit code $($result.ExitCode): $detail"
        }
        return $result
    }

    $expectedSourceCounts = @{ vue = 125; hono = 157 }
    $verified = @{}
    foreach ($label in $selectedLabels) {
        $goVerifyPath = Join-Path $scratchRoot "verify-$label-go.json"
        $csharpVerifyPath = Join-Path $scratchRoot "verify-$label-csharp.json"
        $expectedPath = Join-Path $scratchRoot "workload-$label.json"
        [void](Invoke-BenchmarkRuntime -Runtime 'go' -Label "Go verification ($label)" -RuntimeArguments @(
            'verify',
            '--corpus', $label,
            '--root', $roots[$label],
            '--output', $goVerifyPath
        ))
        [void](Invoke-BenchmarkRuntime -Runtime 'csharp' -Label "C# verification ($label)" -RuntimeArguments @(
            'verify',
            '--corpus', $label,
            '--root', $roots[$label],
            '--output', $csharpVerifyPath
        ))
        $goVerify = Read-JsonFile -Path $goVerifyPath
        $csharpVerify = Read-JsonFile -Path $csharpVerifyPath
        Assert-WorkloadMatches `
            -GoReport $goVerify `
            -CsharpReport $csharpVerify `
            -Label $label `
            -MinimumSourceFiles $expectedSourceCounts[$label]
        Assert-LockedSourcesLoaded `
            -Label $label `
            -ManifestPath (Join-Path $repoRoot "eng/oracle/parse-corpus/locked-corpus/$label.sha256") `
            -ExpectedCount $expectedSourceCounts[$label] `
            -PhysicalFiles @($goVerify.physicalFiles)
        Write-JsonFile -Value $goVerify.workload -Path $expectedPath
        $prewarmFiles = Get-PrewarmFiles -Root $roots[$label] -PortableFiles @($goVerify.physicalFiles)
        $verified[$label] = [pscustomobject]@{
            Workload = $goVerify.workload
            PhysicalFiles = @($goVerify.physicalFiles)
            ExpectedPath = $expectedPath
            PrewarmFiles = $prewarmFiles
        }
        Write-Output "PROJECT_BENCHMARK_EQUIVALENT corpus=$label files=$($goVerify.workload.files) physical=$($goVerify.workload.physicalFiles) bundled=$($goVerify.workload.bundledFiles) workloadDigest=$($goVerify.workload.workloadDigest)"
    }

    $runtimeReports = @{}
    if (-not $VerifyOnly) {
        foreach ($label in $selectedLabels) {
            $expected = $verified[$label].Workload
            $sampleLists = @{
                go = [System.Collections.Generic.List[object]]::new()
                csharp = [System.Collections.Generic.List[object]]::new()
            }
            for ($sampleIndex = 1; $sampleIndex -le $Batches; $sampleIndex++) {
                $order = if (($sampleIndex % 2) -eq 1) { @('go', 'csharp') } else { @('csharp', 'go') }
                $launchOrder = 0
                foreach ($runtime in $order) {
                    $launchOrder++
                    $warmStats = Warm-FileSystemCache -Files $verified[$label].PrewarmFiles
                    if ($warmStats.Files -le 0 -or $warmStats.Bytes -lt 0) {
                        throw "Common I/O prewarm produced no readable inputs for $label."
                    }
                    $samplePath = Join-Path $scratchRoot "sample-$label-$runtime-$sampleIndex.json"
                    [void](Invoke-BenchmarkRuntime -Runtime $runtime -Label "$runtime measurement ($label sample $sampleIndex)" -RuntimeArguments @(
                        'measure',
                        '--corpus', $label,
                        '--root', $roots[$label],
                        '--expected', $verified[$label].ExpectedPath,
                        '--warmup', [string]$Warmup,
                        '--output', $samplePath
                    ))
                    $sample = Read-JsonFile -Path $samplePath
                    Assert-MeasurementReport `
                        -Sample $sample `
                        -Runtime $runtime `
                        -Label $label `
                        -ExpectedWorkloadDigest ([string]$expected.workloadDigest) `
                        -ExpectedFiles ([int]$expected.files) `
                        -ExpectedBoundFiles ([int]$expected.boundFiles)
                    [void]$sampleLists[$runtime].Add([pscustomobject][ordered]@{
                        sample = $sampleIndex
                        launchOrder = $launchOrder
                        runtimeVersion = $sample.runtimeVersion
                        architecture = $sample.architecture
                        resourceLimits = $sample.resourceLimits
                        expectedWorkloadVerified = $sample.expectedWorkloadVerified
                        warmup = $sample.warmup
                        load = $sample.load
                        bind = $sample.bind
                        total = $sample.total
                        workloadDigest = $sample.workload.workloadDigest
                        parserFactoryNodeCount = $sample.parserFactoryNodeCount
                    })
                    Write-Output "PROJECT_BENCHMARK_SAMPLE corpus=$label runtime=$runtime sample=$sampleIndex totalMs=$([math]::Round(([double]$sample.total.elapsedNs / 1000000.0), 3).ToString('F3', [System.Globalization.CultureInfo]::InvariantCulture)) files=$($sample.total.fileCount)"
                }
            }

            $runtimeReports[$label] = [ordered]@{}
            foreach ($runtime in @('go', 'csharp')) {
                $samples = @($sampleLists[$runtime].ToArray())
                $medians = Get-Medians `
                    -Samples $samples `
                    -ExpectedFiles ([int]$expected.files) `
                    -ExpectedBoundFiles ([int]$expected.boundFiles)
                $first = $samples[0]
                $runtimeReports[$label][$runtime] = [ordered]@{
                    runtimeVersion = $first.runtimeVersion
                    architecture = $first.architecture
                    resourceLimits = $first.resourceLimits
                    samples = $samples
                    medians = $medians
                }
            }
        }
    }

    $corpusReports = [System.Collections.Generic.List[object]]::new()
    foreach ($label in $selectedLabels) {
        $workload = $verified[$label].Workload
        $entry = [ordered]@{
            corpus = $label
            lockedSourceFileCount = $expectedSourceCounts[$label]
            workloadEquivalence = [ordered]@{
                verifiedBeforeTiming = $true
                goCsharpEqual = $true
                graphDigest = $workload.graphDigest
                bindDigest = $workload.bindDigest
                workloadDigest = $workload.workloadDigest
                physicalFiles = @($verified[$label].PhysicalFiles)
            }
            workload = $workload
        }
        if (-not $VerifyOnly) {
            $entry.go = $runtimeReports[$label].go
            $entry.csharp = $runtimeReports[$label].csharp
        }
        [void]$corpusReports.Add($entry)
    }

    $combined = [ordered]@{
        schemaVersion = 1
        upstream = [ordered]@{
            repository = 'microsoft/TypeScript'
            version = 'v7.1.2'
            commit = '715a8bf8d11b6ffac48be74167ea8caefa09e7a7'
        }
        scope = [ordered]@{
            included = 'Project-graph loading and full-graph binding over the locked Vue and Hono inputs'
            goLoad = 'tsoptions.GetParsedCommandLineOfConfigFile followed by compiler.NewProgram with SingleThreaded=true'
            goBind = 'Program.BindSourceFiles in processed-file order'
            csharpLoad = 'ProgramGraphLoader.LoadFromConfigFile over OsVfs.FS()'
            csharpBind = 'Checker.Program.BindSourceFiles in processed-file order'
            excluded = 'No type checking, semantic diagnostics, emit, incremental updates, or full-compilation claim'
        }
        config = [ordered]@{
            preflightPassesPerSample = 1
            warmupPassesPerSample = $Warmup
            isolatedSamplesPerRuntime = $Batches
            measuredPassesPerSample = 1
            isolatedProcessPerSample = $true
            alternatingRuntimeOrder = $true
            resourceLimitCores = 2
            effectiveProcessors = $effectiveCores
            processAffinityMask = ('0x{0:x}' -f $affinity.Mask.ToInt64())
            ioCachePolicy = 'Read the same verified physical input set before every isolated process; an untimed full load-and-bind preflight must match the expected workload before any warmup or measured timing, followed by untimed in-process warmup passes'
            gcPolicy = 'GC remains enabled with normal runtime configuration; no forced collection'
            timingScope = 'Timed intervals cover only one graph load and one full-graph bind pass; process startup, manifest verification, I/O prewarm, warmup, workload fingerprinting, and report I/O are excluded'
            allocationCounters = 'Go runtime.MemStats.TotalAlloc bytes; C# GC.GetTotalAllocatedBytes(precise:true) managed bytes; counters have different runtime semantics'
            timingSource = 'Go time.Now/time.Since; C# Stopwatch.GetTimestamp'
        }
        measurementsIncluded = (-not $VerifyOnly)
        corpora = $corpusReports.ToArray()
    }
    $reportDirectory = [System.IO.Path]::GetDirectoryName($reportPath)
    if (-not [string]::IsNullOrWhiteSpace($reportDirectory)) {
        [System.IO.Directory]::CreateDirectory($reportDirectory) | Out-Null
    }
    Write-JsonFile -Value $combined -Path $reportPath

    if ($VerifyOnly) {
        Write-Output "PROJECT_BENCHMARK_VERIFY_OK corpora=$($selectedLabels -join ',') report=$reportPath"
    }
    else {
        foreach ($label in $selectedLabels) {
            foreach ($runtime in @('go', 'csharp')) {
                $medians = $runtimeReports[$label][$runtime].medians
                $invariant = [System.Globalization.CultureInfo]::InvariantCulture
                $loadMs = ([double]$medians.load.elapsedNs / 1000000.0).ToString('F3', $invariant)
                $bindMs = ([double]$medians.bind.elapsedNs / 1000000.0).ToString('F3', $invariant)
                $totalMs = ([double]$medians.total.elapsedNs / 1000000.0).ToString('F3', $invariant)
                $loadAlloc = ([double]$medians.load.allocatedBytes).ToString('F0', $invariant)
                $bindAlloc = ([double]$medians.bind.allocatedBytes).ToString('F0', $invariant)
                $totalAlloc = ([double]$medians.total.allocatedBytes).ToString('F0', $invariant)
                Write-Output "PROJECT_BENCHMARK_MEDIAN corpus=$label runtime=$runtime loadMs=$loadMs bindMs=$bindMs totalMs=$totalMs loadAllocatedBytes=$loadAlloc bindAllocatedBytes=$bindAlloc totalAllocatedBytes=$totalAlloc files=$($medians.total.fileCount) boundFiles=$($medians.total.boundFileCount)"
            }
        }
        Write-Output "PROJECT_BENCHMARK_OK corpora=$($selectedLabels -join ',') batches=$Batches warmup=$Warmup cores=$effectiveCores report=$reportPath"
    }
}
catch {
    [System.Console]::Error.WriteLine('run-project-benchmark: ' + $_.Exception.Message)
    $exitCode = 2
}
finally {
    foreach ($name in $environmentNames) {
        $value = $savedEnvironment[$name]
        if ($null -eq $value) {
            [System.Environment]::SetEnvironmentVariable($name, $null)
        }
        else {
            [System.Environment]::SetEnvironmentVariable($name, [string]$value)
        }
    }
}

exit $exitCode
