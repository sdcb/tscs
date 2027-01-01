# Apache-2.0 modifications: original fixture generator for the Go oracle.
[CmdletBinding()]
param([string]$Artifacts = '')

. (Join-Path $PSScriptRoot 'common.ps1')

$oracleRoot = Get-OracleRoot
if (-not $Artifacts) { $Artifacts = Join-Path $oracleRoot 'artifacts' }
$artifactsPath = Resolve-UserPath $Artifacts
$inputsRoot = Join-Path $artifactsPath 'inputs'
$utf8 = [System.Text.UTF8Encoding]::new($false)

function Get-CaseBytes {
    param($Entry)
    if ($Entry.PSObject.Properties.Name -contains 'bytesBase64') {
        return [System.Convert]::FromBase64String([string]$Entry.bytesBase64)
    }
    if ($Entry.PSObject.Properties.Name -contains 'text') {
        return $utf8.GetBytes([string]$Entry.text)
    }
    throw "Case entry has neither text nor bytesBase64"
}

$scannerCases = Get-Content -LiteralPath (Join-Path $oracleRoot 'cases/scanner-cases.json') -Raw | ConvertFrom-Json
if ($scannerCases.schemaVersion -ne 1) { throw 'Unsupported scanner manifest schema' }
$scannerInputRoot = Join-Path $inputsRoot 'scanner'
[System.IO.Directory]::CreateDirectory($scannerInputRoot) | Out-Null
foreach ($case in $scannerCases.cases) {
    if ($case.name -notmatch '^[a-z0-9][a-z0-9-]*$') { throw "Invalid scanner case name: $($case.name)" }
    if ([System.IO.Path]::GetFileName([string]$case.file) -ne [string]$case.file) {
        throw "Scanner input file must be a basename: $($case.file)"
    }
    $bytes = Get-CaseBytes $case
    [System.IO.File]::WriteAllBytes((Join-Path $scannerInputRoot $case.file), $bytes)
}

$parserCases = Get-Content -LiteralPath (Join-Path $oracleRoot 'cases/parser-cases.json') -Raw | ConvertFrom-Json
if ($parserCases.schemaVersion -ne 1) { throw 'Unsupported parser manifest schema' }
$parserInputRoot = Join-Path $inputsRoot 'parser'
[System.IO.Directory]::CreateDirectory($parserInputRoot) | Out-Null
foreach ($case in $parserCases.cases) {
    if ($case.name -notmatch '^[a-z0-9][a-z0-9-]*$') { throw "Invalid parser case name: $($case.name)" }
    if ([System.IO.Path]::GetFileName([string]$case.file) -ne [string]$case.file) {
        throw "Parser input file must be a basename: $($case.file)"
    }
    $bytes = Get-CaseBytes $case
    [System.IO.File]::WriteAllBytes((Join-Path $parserInputRoot $case.file), $bytes)
}

$cliCases = Get-Content -LiteralPath (Join-Path $oracleRoot 'cases/cli-cases.json') -Raw | ConvertFrom-Json
if ($cliCases.schemaVersion -ne 1) { throw 'Unsupported CLI manifest schema' }
$cliInputRoot = Join-Path $inputsRoot 'cli'
[System.IO.Directory]::CreateDirectory($cliInputRoot) | Out-Null
foreach ($case in $cliCases.cases) {
    if ($case.name -notmatch '^[a-z0-9][a-z0-9-]*$') { throw "Invalid CLI case name: $($case.name)" }
    $caseRoot = Reset-ScopedDirectory -Path (Join-Path $cliInputRoot $case.name) -AllowedRoot $cliInputRoot
    foreach ($entry in $case.files) {
        $relative = ([string]$entry.path).Replace('\', '/')
        if ([System.IO.Path]::IsPathRooted($relative) -or $relative -match '(^|/)\.\.(/|$)') {
            throw "Unsafe CLI input path: $relative"
        }
        $destination = [System.IO.Path]::GetFullPath((Join-Path $caseRoot $relative))
        Assert-PathUnder -Path $destination -Root $caseRoot
        [System.IO.Directory]::CreateDirectory((Split-Path -Parent $destination)) | Out-Null
        [System.IO.File]::WriteAllBytes($destination, (Get-CaseBytes $entry))
    }
}

Write-Output "Generated $($scannerCases.cases.Count) scanner, $($parserCases.cases.Count) parser, and $($cliCases.cases.Count) CLI inputs under $inputsRoot"
