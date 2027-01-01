[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Executable,
    [Parameter(Mandatory)]
    [string] $Version
)

$ErrorActionPreference = 'Stop'
$executablePath = (Resolve-Path -LiteralPath $Executable).Path

function Invoke-Cli {
    param(
        [string[]] $Arguments,
        [string] $WorkingDirectory = ''
    )

    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $executablePath
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    if (-not [string]::IsNullOrEmpty($WorkingDirectory)) {
        $startInfo.WorkingDirectory = $WorkingDirectory
    }
    foreach ($argument in $Arguments) {
        [void] $startInfo.ArgumentList.Add($argument)
    }

    $process = [System.Diagnostics.Process]::Start($startInfo)
    try {
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(30000)) {
            $process.Kill($true)
            throw "CLI invocation timed out: $executablePath $($Arguments -join ' ')"
        }

        [pscustomobject] @{
            ExitCode = $process.ExitCode
            StdOut = $stdoutTask.GetAwaiter().GetResult()
            StdErr = $stderrTask.GetAwaiter().GetResult()
        }
    }
    finally {
        $process.Dispose()
    }
}

function ConvertFrom-CliNdjson {
    param(
        [string] $Text,
        [string] $Label
    )

    if ([string]::IsNullOrEmpty($Text)) {
        throw "$Label wrote no NDJSON to standard output."
    }
    if (-not $Text.EndsWith("`n")) {
        throw "$Label did not terminate its NDJSON with LF."
    }

    $lines = @($Text.Substring(0, $Text.Length - 1) -split "`n")
    $records = [System.Collections.Generic.List[object]]::new()
    foreach ($line in $lines) {
        if ($line.Length -eq 0) {
            throw "$Label wrote an empty NDJSON line."
        }
        try {
            $records.Add(($line | ConvertFrom-Json -ErrorAction Stop))
        }
        catch {
            throw "$Label wrote invalid NDJSON: $($_.Exception.Message)"
        }
    }
    return $records.ToArray()
}

function Write-FixtureFile {
    param(
        [string] $Path,
        [string] $Content
    )

    [System.IO.File]::WriteAllText($Path, $Content, [System.Text.UTF8Encoding]::new($false))
}

$versionResult = Invoke-Cli -Arguments @('--version')
$versionText = $versionResult.StdOut.TrimEnd([char[]] "`r`n")
if ($versionResult.ExitCode -ne 0 -or $versionText -ne "Version $Version") {
    throw "Unexpected --version result (exit $($versionResult.ExitCode)): '$versionText'"
}

$helpResult = Invoke-Cli -Arguments @('--help')
if ($helpResult.ExitCode -ne 0 -or
    $helpResult.StdOut -notmatch 'The TypeScript compiler is not implemented in this preview build\.' -or
    $helpResult.StdOut -notmatch '--version' -or
    $helpResult.StdOut -notmatch '--help' -or
    $helpResult.StdOut -notmatch '--scan' -or
    $helpResult.StdOut -notmatch '--parse' -or
    $helpResult.StdOut -notmatch [regex]::Escape('--listFilesOnly -p <config-file>') -or
    $helpResult.StdOut -notmatch 'does not type-check or emit' -or
    $helpResult.StdOut -notmatch '--listFilesOnly source-loading feature is not supported') {
    throw "Unexpected --help result (exit $($helpResult.ExitCode))."
}

foreach ($arguments in @(@(), @('sample.ts'), @('--version', '--help'))) {
    $result = Invoke-Cli -Arguments $arguments
    if ($result.ExitCode -ne 2) {
        throw "Expected exit code 2 for arguments '$($arguments -join ' ')', got $($result.ExitCode)."
    }
    if ($result.StdOut.Trim().Length -ne 0) {
        throw "Fail-closed invocation '$($arguments -join ' ')' wrote to standard output."
    }
    if ($result.StdErr -notmatch 'does not implement compiling TypeScript' -or
        $result.StdErr -notmatch 'fail closed') {
        throw "Fail-closed invocation '$($arguments -join ' ')' did not emit the expected diagnostic."
    }
}

$fixtureRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("tscs cli contract " + [Guid]::NewGuid().ToString('N'))
$projectDirectory = Join-Path $fixtureRoot 'project with spaces'
New-Item -ItemType Directory -Force -Path $projectDirectory | Out-Null
try {
    $scanPath = Join-Path $projectDirectory 'scan input.ts'
    $parsePath = Join-Path $projectDirectory 'parse input.ts'
    $parseErrorPath = Join-Path $projectDirectory 'parse error.ts'
    $unsupportedParsePath = Join-Path $projectDirectory 'unsupported parse.txt'
    Write-FixtureFile -Path $scanPath -Content "const answer = 42;`n"
    Write-FixtureFile -Path $parsePath -Content "const answer = 42;`n"
    Write-FixtureFile -Path $parseErrorPath -Content "const value: = 1;`n"
    Write-FixtureFile -Path $unsupportedParsePath -Content "plain text`n"

    $scanResult = Invoke-Cli -Arguments @('--scan', $scanPath)
    if ($scanResult.ExitCode -ne 0 -or $scanResult.StdErr.Length -ne 0) {
        throw "--scan with a spaced path failed (exit $($scanResult.ExitCode)): $($scanResult.StdErr)"
    }
    $scanRecords = @(ConvertFrom-CliNdjson -Text $scanResult.StdOut -Label '--scan')
    $scanKinds = @($scanRecords | ForEach-Object { $_.kind }) -join ','
    if ($scanKinds -cne 'ConstKeyword,Identifier,EqualsToken,NumericLiteral,SemicolonToken,EndOfFile' -or
        $scanRecords[0].text -cne 'const' -or
        $scanRecords[0].start -ne 0 -or
        $scanRecords[0].end -ne 5 -or
        $scanRecords[0].diagnostics.Count -ne 0 -or
        -not $scanRecords[-1].eof -or
        $scanRecords[-1].start -ne 19 -or
        $scanRecords[-1].end -ne 19) {
        throw '--scan did not emit the expected token NDJSON for the spaced fixture.'
    }

    $missingScan = Invoke-Cli -Arguments @('--scan', (Join-Path $projectDirectory 'missing scan.ts'))
    if ($missingScan.ExitCode -ne 1 -or
        $missingScan.StdOut.Length -ne 0 -or
        $missingScan.StdErr -notmatch 'failed to read') {
        throw "--scan missing-file error path was unexpected (exit $($missingScan.ExitCode))."
    }

    $parseResult = Invoke-Cli -Arguments @('--parse', $parsePath)
    if ($parseResult.ExitCode -ne 0 -or $parseResult.StdErr.Length -ne 0) {
        throw "--parse with a spaced path failed (exit $($parseResult.ExitCode)): $($parseResult.StdErr)"
    }
    $parseRecords = @(ConvertFrom-CliNdjson -Text $parseResult.StdOut -Label '--parse')
    if ($parseRecords.Count -lt 2 -or
        $parseRecords[0].record -cne 'node' -or
        $parseRecords[0].depth -ne 0 -or
        $parseRecords[0].kind -cne 'SourceFile' -or
        $parseRecords[0].scriptKind -cne 'TS' -or
        $parseRecords[0].pos -ne 0 -or
        $parseRecords[0].end -ne 19 -or
        $parseRecords[-1].record -cne 'node' -or
        $parseRecords[-1].kind -cne 'EndOfFile' -or
        @($parseRecords | Where-Object { $_.record -eq 'diagnostic' }).Count -ne 0) {
        throw '--parse did not emit the expected syntax-tree NDJSON for the spaced fixture.'
    }

    $parseErrorResult = Invoke-Cli -Arguments @('--parse', $parseErrorPath)
    if ($parseErrorResult.ExitCode -ne 3 -or
        $parseErrorResult.StdErr -notmatch 'parsing completed with 1 error diagnostic') {
        throw "--parse error path was unexpected (exit $($parseErrorResult.ExitCode)): $($parseErrorResult.StdErr)"
    }
    $parseErrorRecords = @(ConvertFrom-CliNdjson -Text $parseErrorResult.StdOut -Label '--parse error')
    $parseDiagnostics = @($parseErrorRecords | Where-Object { $_.record -eq 'diagnostic' })
    if ($parseDiagnostics.Count -ne 1 -or
        $parseDiagnostics[0].code -ne 1110 -or
        $parseDiagnostics[0].category -cne 'Error') {
        throw '--parse error path did not emit the expected diagnostic record.'
    }

    $unsupportedParse = Invoke-Cli -Arguments @('--parse', $unsupportedParsePath)
    if ($unsupportedParse.ExitCode -ne 2 -or
        $unsupportedParse.StdOut.Length -ne 0 -or
        $unsupportedParse.StdErr -notmatch 'unsupported input extension') {
        throw "--parse unsupported-extension error path was unexpected (exit $($unsupportedParse.ExitCode))."
    }

    $missingParse = Invoke-Cli -Arguments @('--parse', (Join-Path $projectDirectory 'missing parse.ts'))
    if ($missingParse.ExitCode -ne 1 -or
        $missingParse.StdOut.Length -ne 0 -or
        $missingParse.StdErr -notmatch 'failed to read') {
        throw "--parse missing-file error path was unexpected (exit $($missingParse.ExitCode))."
    }

    $dependencyPath = Join-Path $projectDirectory 'dep.ts'
    $mainPath = Join-Path $projectDirectory 'main file.ts'
    $configPath = Join-Path $projectDirectory 'tsconfig with spaces.json'
    Write-FixtureFile -Path $dependencyPath -Content "export const dependency = 1;`n"
    Write-FixtureFile -Path $mainPath -Content "import { dependency } from `"./dep.js`";`nexport const result = dependency;`n"
    Write-FixtureFile -Path $configPath -Content @'
{
  "compilerOptions": { "target": "es2022", "module": "nodenext" },
  "files": ["main file.ts"]
}
'@

    $listResult = Invoke-Cli `
        -Arguments @('--listFilesOnly', '-p', 'tsconfig with spaces.json') `
        -WorkingDirectory $projectDirectory
    if ($listResult.ExitCode -ne 0 -or $listResult.StdErr.Length -ne 0) {
        throw "--listFilesOnly failed (exit $($listResult.ExitCode)): $($listResult.StdErr)"
    }
    if ($listResult.StdOut.Contains("`r")) {
        throw '--listFilesOnly output must use LF line endings.'
    }
    $listLines = @([string[]] ($listResult.StdOut -split "`n") | Where-Object { $_.Length -ne 0 })
    $depIndex = -1
    $mainIndex = -1
    for ($index = 0; $index -lt $listLines.Count; $index++) {
        $line = $listLines[$index]
        if ($line.EndsWith('/project with spaces/dep.ts', [StringComparison]::Ordinal)) {
            $depIndex = $index
        }
        if ($line.EndsWith('/project with spaces/main file.ts', [StringComparison]::Ordinal)) {
            $mainIndex = $index
        }
    }
    if ($listLines -notcontains 'bundled:///libs/lib.es2022.full.d.ts' -or
        $depIndex -lt 0 -or
        $mainIndex -le $depIndex -or
        $listResult.StdOut -match '(?m)^.*\b(error|warning) TS\d+:') {
        throw '--listFilesOnly did not emit default libraries followed by dependency-first source files.'
    }

    $reverseListResult = Invoke-Cli `
        -Arguments @('-p', 'tsconfig with spaces.json', '--listFilesOnly') `
        -WorkingDirectory $projectDirectory
    if ($reverseListResult.ExitCode -ne 0 -or
        $reverseListResult.StdErr.Length -ne 0 -or
        $reverseListResult.StdOut -cne $listResult.StdOut) {
        throw '--listFilesOnly reversed option order did not match the canonical invocation.'
    }

    Write-FixtureFile -Path (Join-Path $projectDirectory 'invalid options config.json') -Content @'
{
  "compilerOptions": { "noLib": true, "target": "not-a-target" },
  "files": ["main file.ts"]
}
'@
    $listDiagnosticResult = Invoke-Cli `
        -Arguments @('--listFilesOnly', '-p', 'invalid options config.json') `
        -WorkingDirectory $projectDirectory
    if ($listDiagnosticResult.ExitCode -ne 1 -or
        $listDiagnosticResult.StdErr.Length -ne 0 -or
        $listDiagnosticResult.StdOut -notmatch 'error TS6046:' -or
        $listDiagnosticResult.StdOut -notmatch 'main file\.ts') {
        throw "--listFilesOnly diagnostic path was unexpected (exit $($listDiagnosticResult.ExitCode))."
    }

    $missingConfigResult = Invoke-Cli `
        -Arguments @('--listFilesOnly', '-p', 'missing config.json') `
        -WorkingDirectory $projectDirectory
    if ($missingConfigResult.ExitCode -ne 1 -or
        $missingConfigResult.StdErr.Length -ne 0 -or
        $missingConfigResult.StdOut -notmatch 'error TS5058:' -or
        $missingConfigResult.StdOut -match 'main file\.ts') {
        throw "--listFilesOnly missing-config path was unexpected (exit $($missingConfigResult.ExitCode))."
    }

    Write-FixtureFile -Path (Join-Path $projectDirectory 'project references config.json') -Content @'
{
  "files": ["main file.ts"],
  "references": [{ "path": "./child" }]
}
'@
    $listUnsupportedResult = Invoke-Cli `
        -Arguments @('--listFilesOnly', '-p', 'project references config.json') `
        -WorkingDirectory $projectDirectory
    if ($listUnsupportedResult.ExitCode -ne 5 -or
        $listUnsupportedResult.StdOut.Length -ne 0 -or
        $listUnsupportedResult.StdErr -notmatch 'Project reference loading is not implemented in ProgramGraph' -or
        $listUnsupportedResult.StdErr -notmatch 'fail closed') {
        throw "--listFilesOnly unsupported-stage path was unexpected (exit $($listUnsupportedResult.ExitCode))."
    }

    $malformedList = Invoke-Cli -Arguments @('--listFilesOnly', '-p')
    if ($malformedList.ExitCode -ne 2 -or
        $malformedList.StdOut.Length -ne 0 -or
        $malformedList.StdErr -notmatch 'requires exactly one project configuration') {
        throw "Malformed --listFilesOnly invocation was unexpected (exit $($malformedList.ExitCode))."
    }
}
finally {
    if (Test-Path -LiteralPath $fixtureRoot) {
        Remove-Item -LiteralPath $fixtureRoot -Recurse -Force
    }
}

Write-Host "CLI contract verified for version ${Version}: version, help, scan, parse, listFilesOnly, diagnostics, and fail-closed error paths."
