# Apache-2.0 modifications: original differential case runner for the Go oracle.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$ScannerExe,
    [Parameter(Mandatory = $true)][string]$ParserExe,
    [Parameter(Mandatory = $true)][string]$TscExe,
    [Parameter(Mandatory = $true)][string]$ResultsDir,
    [string]$Artifacts = '',
    [int]$TimeoutSeconds = 60,
    [switch]$NoGenerate
)

. (Join-Path $PSScriptRoot 'common.ps1')

$oracleRoot = Get-OracleRoot
if (-not $Artifacts) { $Artifacts = Join-Path $oracleRoot 'artifacts' }
$artifactsPath = Resolve-UserPath $Artifacts
$scannerPath = Resolve-UserPath $ScannerExe
$parserPath = Resolve-UserPath $ParserExe
$tscPath = Resolve-UserPath $TscExe
$resultsPath = Resolve-UserPath $ResultsDir
$inputsRoot = Join-Path $artifactsPath 'inputs'
$workRoot = Join-Path $artifactsPath 'work'

if (-not (Test-Path -LiteralPath $scannerPath -PathType Leaf)) { throw "Scanner executable not found: $scannerPath" }
if (-not (Test-Path -LiteralPath $parserPath -PathType Leaf)) { throw "Parser executable not found: $parserPath" }
if (-not (Test-Path -LiteralPath $tscPath -PathType Leaf)) { throw "tsc executable not found: $tscPath" }
if (-not $NoGenerate) {
    & (Join-Path $PSScriptRoot 'generate-inputs.ps1') -Artifacts $artifactsPath
}

$scannerResults = Join-Path $resultsPath 'scanner'
$parserResults = Join-Path $resultsPath 'parser'
$cliResults = Join-Path $resultsPath 'cli'
[System.IO.Directory]::CreateDirectory($scannerResults) | Out-Null
[System.IO.Directory]::CreateDirectory($parserResults) | Out-Null
[System.IO.Directory]::CreateDirectory($cliResults) | Out-Null
[System.IO.Directory]::CreateDirectory($workRoot) | Out-Null

$scannerCases = Get-Content -LiteralPath (Join-Path $oracleRoot 'cases/scanner-cases.json') -Raw | ConvertFrom-Json
$parserCases = Get-Content -LiteralPath (Join-Path $oracleRoot 'cases/parser-cases.json') -Raw | ConvertFrom-Json
$cliCases = Get-Content -LiteralPath (Join-Path $oracleRoot 'cases/cli-cases.json') -Raw | ConvertFrom-Json
$scannerNames = [System.Collections.Generic.List[string]]::new()
$parserNames = [System.Collections.Generic.List[string]]::new()
$cliNames = [System.Collections.Generic.List[string]]::new()

foreach ($case in $scannerCases.cases) {
    $inputFile = Join-Path (Join-Path $inputsRoot 'scanner') $case.file
    if (-not (Test-Path -LiteralPath $inputFile -PathType Leaf)) { throw "Missing generated scanner input: $inputFile" }
    $outputFile = Join-Path $scannerResults ($case.name + '.json')
    if (Test-Path -LiteralPath $outputFile) { Remove-Item -LiteralPath $outputFile -Force }
    $arguments = [System.Collections.Generic.List[string]]::new()
    $arguments.Add('--input')
    $arguments.Add($inputFile)
    $arguments.Add('--output')
    $arguments.Add($outputFile)
    $arguments.Add('--variant')
    $arguments.Add([string]$case.variant)
    $arguments.Add('--target')
    $arguments.Add([string]$case.target)
    if ([bool]$case.includeTrivia) { $arguments.Add('--include-trivia') }
    $result = Invoke-CapturedProcess -Path $scannerPath -ArgumentList $arguments.ToArray() -WorkingDirectory $oracleRoot -TimeoutSeconds $TimeoutSeconds
    if ($result.ExitCode -ne 0) {
        throw "Scanner oracle failed for $($case.name) (exit $($result.ExitCode)): $($result.Stderr)"
    }
    if (-not (Test-Path -LiteralPath $outputFile -PathType Leaf)) {
        throw "Scanner oracle did not create $outputFile"
    }
    $scannerNames.Add([string]$case.name)
    Write-Output "OK scanner $($case.name)"
}

foreach ($case in $parserCases.cases) {
    $inputFile = Join-Path (Join-Path $inputsRoot 'parser') $case.file
    if (-not (Test-Path -LiteralPath $inputFile -PathType Leaf)) { throw "Missing generated parser input: $inputFile" }
    $outputFile = Join-Path $parserResults ($case.name + '.json')
    if (Test-Path -LiteralPath $outputFile) { Remove-Item -LiteralPath $outputFile -Force }
    $arguments = [System.Collections.Generic.List[string]]::new()
    $arguments.Add('--input')
    $arguments.Add($inputFile)
    $arguments.Add('--output')
    $arguments.Add($outputFile)
    $arguments.Add('--script-kind')
    $arguments.Add([string]$case.scriptKind)
    $result = Invoke-CapturedProcess -Path $parserPath -ArgumentList $arguments.ToArray() -WorkingDirectory $oracleRoot -TimeoutSeconds $TimeoutSeconds
    if ($result.ExitCode -ne 0) {
        throw "Parser oracle failed for $($case.name) (exit $($result.ExitCode)): $($result.Stderr)"
    }
    if (-not (Test-Path -LiteralPath $outputFile -PathType Leaf)) {
        throw "Parser oracle did not create $outputFile"
    }
    $parserNames.Add([string]$case.name)
    Write-Output "OK parser $($case.name)"
}

$runWorkRoot = Join-Path $workRoot ("run-" + $PID)
try {
    foreach ($case in $cliCases.cases) {
        $inputRoot = Join-Path (Join-Path $inputsRoot 'cli') $case.name
        if (-not (Test-Path -LiteralPath $inputRoot -PathType Container)) { throw "Missing generated CLI input directory: $inputRoot" }
        $caseWork = Reset-ScopedDirectory -Path (Join-Path $runWorkRoot $case.name) -AllowedRoot $workRoot

        $inputPaths = [System.Collections.Generic.List[string]]::new()
        foreach ($source in [System.IO.Directory]::GetFiles($inputRoot, '*', [System.IO.SearchOption]::AllDirectories)) {
            $relative = [System.IO.Path]::GetRelativePath($inputRoot, $source).Replace('\', '/')
            $destination = Join-Path $caseWork $relative
            [System.IO.Directory]::CreateDirectory((Split-Path -Parent $destination)) | Out-Null
            Copy-Item -LiteralPath $source -Destination $destination -Force
            $inputPaths.Add($relative)
        }
        $inputPaths.Sort([System.StringComparer]::Ordinal)
        $inputs = [System.Collections.Generic.List[object]]::new()
        foreach ($relative in $inputPaths) {
            $bytes = [System.IO.File]::ReadAllBytes((Join-Path $caseWork $relative))
            $inputs.Add([ordered]@{
                path   = $relative
                size   = $bytes.Length
                sha256 = Get-BytesSha256 $bytes
            })
        }

        $tscArgs = [string[]]@($case.args | ForEach-Object { [string]$_ })
        $result = Invoke-CapturedProcess -Path $tscPath -ArgumentList $tscArgs -WorkingDirectory $caseWork -TimeoutSeconds $TimeoutSeconds

        $inputSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
        foreach ($relative in $inputPaths) { [void]$inputSet.Add($relative) }
        $emittedPaths = [System.Collections.Generic.List[string]]::new()
        foreach ($output in [System.IO.Directory]::GetFiles($caseWork, '*', [System.IO.SearchOption]::AllDirectories)) {
            $relative = [System.IO.Path]::GetRelativePath($caseWork, $output).Replace('\', '/')
            if (-not $inputSet.Contains($relative)) { $emittedPaths.Add($relative) }
        }
        $emittedPaths.Sort([System.StringComparer]::Ordinal)
        $emitted = [System.Collections.Generic.List[object]]::new()
        foreach ($relative in $emittedPaths) {
            $bytes = [System.IO.File]::ReadAllBytes((Join-Path $caseWork $relative))
            $emitted.Add([ordered]@{
                path        = $relative
                size        = $bytes.Length
                sha256      = Get-BytesSha256 $bytes
                text        = Decode-Utf8Lossy $bytes
                bytesBase64 = [System.Convert]::ToBase64String($bytes)
            })
        }

        $document = [ordered]@{
            schemaVersion = 1
            case          = [string]$case.name
            args          = $tscArgs
            inputs        = $inputs.ToArray()
            exitCode      = $result.ExitCode
            stdout        = $result.Stdout
            stdoutSha256  = Get-BytesSha256 $result.StdoutBytes
            stderr        = $result.Stderr
            stderrSha256  = Get-BytesSha256 $result.StderrBytes
            emitted       = $emitted.ToArray()
        }
        Write-JsonFile $document (Join-Path $cliResults ($case.name + '.json'))
        $cliNames.Add([string]$case.name)
        Write-Output "OK cli $($case.name) (exit $($result.ExitCode))"
    }
} finally {
    if (Test-Path -LiteralPath $runWorkRoot) {
        Remove-ScopedDirectory -Path $runWorkRoot -AllowedRoot $workRoot
    }
}

$manifest = [ordered]@{
    schemaVersion = 1
    scannerCases  = $scannerNames.ToArray()
    parserCases   = $parserNames.ToArray()
    cliCases      = $cliNames.ToArray()
}
Write-JsonFile $manifest (Join-Path $resultsPath 'manifest.json')
Write-Output "Wrote results to $resultsPath"
