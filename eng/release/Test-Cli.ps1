# Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
# .reference/TypeScript/tsc/internal/execute/tsc.go and
# .reference/TypeScript/tsc/internal/execute/tsc/emit.go.
# Apache-2.0 modifications: release smoke contract for the preview CLI,
# including guarded UTF-8 ESNext emit, stdout/stderr isolation, and no disk writes.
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
    $startInfo.RedirectStandardInput = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.StandardOutputEncoding = [System.Text.UTF8Encoding]::new($false)
    $startInfo.StandardErrorEncoding = [System.Text.UTF8Encoding]::new($false)
    if (-not [string]::IsNullOrEmpty($WorkingDirectory)) {
        $startInfo.WorkingDirectory = $WorkingDirectory
    }
    foreach ($argument in $Arguments) {
        [void] $startInfo.ArgumentList.Add($argument)
    }

    $process = [System.Diagnostics.Process]::Start($startInfo)
    try {
        $process.StandardInput.Close()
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
    $helpResult.StdOut -notmatch 'The TypeScript compiler is not yet complete in this preview build\.' -or
    $helpResult.StdOut -notmatch '--version' -or
    $helpResult.StdOut -notmatch '--help' -or
    $helpResult.StdOut -notmatch '--scan' -or
    $helpResult.StdOut -notmatch '--parse' -or
    $helpResult.StdOut -notmatch [regex]::Escape('--emit <file.ts>') -or
    $helpResult.StdOut -notmatch [regex]::Escape('--emit <file.mts>') -or
    $helpResult.StdOut -notmatch [regex]::Escape('--emit --verbatimModuleSyntax <file.ts|file.mts>') -or
    $helpResult.StdOut -notmatch [regex]::Escape('--check <file.ts>') -or
    $helpResult.StdOut -notmatch [regex]::Escape('  tscs --lsp') -or
    $helpResult.StdOut -notmatch 'Language Server Protocol:' -or
    $helpResult.StdOut -notmatch 'Content-Length framed JSON-RPC on stdin/stdout' -or
    $helpResult.StdOut -notmatch 'fixed to ESNext' -or
    $helpResult.StdOut -notmatch 'ESNext modules supported by SourceEmitter are emitted' -or
    $helpResult.StdOut -notmatch 'imports/exports require --verbatimModuleSyntax' -or
    $helpResult.StdOut -notmatch 'SourceEmitOptions.VerbatimModuleSyntax = true' -or
    $helpResult.StdOut -notmatch 'enables guarded runtime emit for enums, namespaces, and parameter properties' -or
    $helpResult.StdOut -notmatch 'Default --emit keeps the checker-independent behavior' -or
    $helpResult.StdOut -notmatch 'Strict semantic check preview:' -or
    $helpResult.StdOut -notmatch 'noLib, strict, target ES2022, module ESNext' -or
    $helpResult.StdOut -notmatch 'error TS2322: message' -or
    $helpResult.StdOut -notmatch 'not a complete compiler or type checker' -or
    $helpResult.StdOut -notmatch 'no files are written' -or
    $helpResult.StdOut -notmatch 'never fall back' -or
    $helpResult.StdOut -notmatch [regex]::Escape('--listFilesOnly -p <config-file>') -or
    $helpResult.StdOut -notmatch 'does not type-check or emit' -or
    $helpResult.StdOut -notmatch '--listFilesOnly source-loading feature is not supported' -or
    $helpResult.StdOut -notmatch [regex]::Escape('6  --emit input is outside the guarded ESNext emit slice') -or
    $helpResult.StdOut -notmatch [regex]::Escape('7  --check reported semantic diagnostics') -or
    $helpResult.StdOut -notmatch [regex]::Escape('8  --check reached an unsupported source or checker slice') -or
    $helpResult.StdOut -notmatch [regex]::Escape('130  --lsp was cancelled by the console interrupt')) {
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

$lspEofResult = Invoke-Cli -Arguments @('--lsp')
if ($lspEofResult.ExitCode -ne 0 -or
    $lspEofResult.StdOut.Length -ne 0 -or
    $lspEofResult.StdErr.Length -ne 0) {
    throw "--lsp stdin-EOF shutdown was unexpected (exit $($lspEofResult.ExitCode)): $($lspEofResult.StdErr)"
}

$malformedLsp = Invoke-Cli -Arguments @('--lsp', '--stdio')
if ($malformedLsp.ExitCode -ne 2 -or
    $malformedLsp.StdOut.Length -ne 0 -or
    $malformedLsp.StdErr -notmatch '--lsp accepts no additional arguments') {
    throw "Malformed --lsp invocation was unexpected (exit $($malformedLsp.ExitCode))."
}

$fixtureRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("tscs cli contract " + [Guid]::NewGuid().ToString('N'))
$projectDirectory = Join-Path $fixtureRoot 'project with spaces'
New-Item -ItemType Directory -Force -Path $projectDirectory | Out-Null
try {
    $scanPath = Join-Path $projectDirectory 'scan input.ts'
    $parsePath = Join-Path $projectDirectory 'parse input.ts'
    $parseErrorPath = Join-Path $projectDirectory 'parse error.ts'
    $unsupportedParsePath = Join-Path $projectDirectory 'unsupported parse.txt'
    $emitPath = Join-Path $projectDirectory 'emit input.ts'
    $emitBomPath = Join-Path $projectDirectory 'emit bom.ts'
    $emitSemanticPath = Join-Path $projectDirectory 'emit semantic.ts'
    $emitParseErrorPath = Join-Path $projectDirectory 'emit parse error.ts'
    $emitRefusePath = Join-Path $projectDirectory 'emit refuse.ts'
    $emitUnsupportedPath = Join-Path $projectDirectory 'emit unsupported.tsx'
    $emitInvalidUtf8Path = Join-Path $projectDirectory 'emit invalid utf8.ts'
    $emitMtsPath = Join-Path $projectDirectory 'emit module.mts'
    $emitModulePath = Join-Path $projectDirectory 'emit module.ts'
    $emitVerbatimEnumPath = Join-Path $projectDirectory 'emit verbatim enum.ts'
    $emitVerbatimNamespacePath = Join-Path $projectDirectory 'emit verbatim namespace.ts'
    $emitVerbatimParameterPath = Join-Path $projectDirectory 'emit verbatim parameter.ts'
    $emitVerbatimImportPath = Join-Path $projectDirectory 'emit verbatim import.ts'
    $checkSuccessPath = Join-Path $projectDirectory 'check success.ts'
    $checkBomPath = Join-Path $projectDirectory 'check bom.ts'
    $checkSemanticPath = Join-Path $projectDirectory 'check semantic.ts'
    $checkSyntaxPath = Join-Path $projectDirectory 'check syntax.ts'
    $checkPartialPath = Join-Path $projectDirectory 'check partial.ts'
    $checkUnsupportedBranchPath = Join-Path $projectDirectory 'check unsupported branch.ts'
    $checkUnsupportedPath = Join-Path $projectDirectory 'check unsupported.tsx'
    $checkInvalidUtf8Path = Join-Path $projectDirectory 'check invalid utf8.ts'
    $checkUndeclaredPath = Join-Path $projectDirectory 'check undeclared.ts'
    $checkDeclaredPath = Join-Path $projectDirectory 'check declared.ts'
    Write-FixtureFile -Path $scanPath -Content "const answer = 42;`n"
    Write-FixtureFile -Path $parsePath -Content "const answer = 42;`n"
    Write-FixtureFile -Path $parseErrorPath -Content "const value: = 1;`n"
    Write-FixtureFile -Path $unsupportedParsePath -Content "plain text`n"
    Write-FixtureFile -Path $emitPath -Content "type Greeting = string;`nconst 问候: Greeting = `"你好🌍`";`nconsole.log(问候);`n"
    $emitBomContent = [System.Text.Encoding]::UTF8.GetBytes("const bom: number = 7;`nconsole.log(bom);`n")
    [System.IO.File]::WriteAllBytes($emitBomPath, [byte[]] (@(0xEF, 0xBB, 0xBF) + $emitBomContent))
    Write-FixtureFile -Path $emitSemanticPath -Content "const bad: string = 123;`nconsole.log(bad);`n"
    Write-FixtureFile -Path $emitParseErrorPath -Content "const 名称: string = `"值`";`nconst broken: number = ;`nconsole.log(broken);`n"
    Write-FixtureFile -Path $emitRefusePath -Content "enum Color { Red, Blue }`nconst color: Color = Color.Red;`n"
    Write-FixtureFile -Path $emitUnsupportedPath -Content "const view = <div />;`n"
    Write-FixtureFile -Path $emitMtsPath -Content "const native: number = 1;`n"
    Write-FixtureFile -Path $emitModulePath -Content "import `"./side-effect`";`nimport type { Foo } from `"./types`";`nexport type { Foo } from `"./types`";`nexport * from `"./all`";`nexport * as grouped from `"./grouped`";`nexport const value: number = 1;`n"
    Write-FixtureFile -Path $emitVerbatimEnumPath -Content "enum Direction { Up, Down }`nconsole.log(Direction.Down);`n"
    Write-FixtureFile -Path $emitVerbatimNamespacePath -Content "namespace Runtime {`n  export const value: number = 1;`n  export function read(): number { return value; }`n}`nconsole.log(Runtime.read());`n"
    Write-FixtureFile -Path $emitVerbatimParameterPath -Content "class Box { constructor(public value: number) {} }`nnew Box(1);`n"
    Write-FixtureFile -Path $emitVerbatimImportPath -Content "import { value } from `"./other`";`nconst result: number = value;`n"
    Write-FixtureFile -Path $checkSuccessPath -Content "let good: string = `"ok`";`nconst count: number = 42;`n"
    $checkBomContent = [System.Text.Encoding]::UTF8.GetBytes("let ok: string = `"值`";`n")
    [System.IO.File]::WriteAllBytes($checkBomPath, [byte[]] (@(0xEF, 0xBB, 0xBF) + $checkBomContent))
    Write-FixtureFile -Path $checkSemanticPath -Content "let first: string = 42;`nlet second: number = `"wrong`";`n"
    Write-FixtureFile -Path $checkSyntaxPath -Content "let value: number = ;`n"
    Write-FixtureFile -Path $checkPartialPath -Content "let bad: number = `"x`";`nfunction f(): void {}`n"
    Write-FixtureFile -Path $checkUnsupportedBranchPath -Content "let bad: number = `"x`";`nlet uninitialized;`n"
    Write-FixtureFile -Path $checkUnsupportedPath -Content "const view = <div />;`n"
    Write-FixtureFile -Path $checkUndeclaredPath -Content "let value: number = missing;`n"
    Write-FixtureFile -Path $checkDeclaredPath -Content "let declared: number = 1;`nlet value: number = declared;`n"
    $invalidUtf8Content = [byte[]] (@([System.Text.Encoding]::UTF8.GetBytes('const value = "')) + @(0xFF) + [System.Text.Encoding]::UTF8.GetBytes('"' + [char]10))
    [System.IO.File]::WriteAllBytes($emitInvalidUtf8Path, $invalidUtf8Content)
    [System.IO.File]::WriteAllBytes($checkInvalidUtf8Path, $invalidUtf8Content)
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

    $projectFilesBeforeEmit = @(Get-ChildItem -LiteralPath $projectDirectory -File | Sort-Object Name | ForEach-Object Name)
    $emitResult = Invoke-Cli -Arguments @('--emit', $emitPath)
    $expectedEmit = '"use strict";' + "`n" + 'const 问候 = "你好🌍";' + "`n" + 'console.log(问候);' + "`n"
    if ($emitResult.ExitCode -ne 0 -or
        $emitResult.StdErr.Length -ne 0 -or
        $emitResult.StdOut -cne $expectedEmit) {
        throw "--emit UTF-8 ESNext result was unexpected (exit $($emitResult.ExitCode)): $($emitResult.StdErr)"
    }

    $emitBomResult = Invoke-Cli -Arguments @('--emit', $emitBomPath)
    $expectedBomEmit = '"use strict";' + "`n" + 'const bom = 7;' + "`n" + 'console.log(bom);' + "`n"
    if ($emitBomResult.ExitCode -ne 0 -or
        $emitBomResult.StdErr.Length -ne 0 -or
        $emitBomResult.StdOut -cne $expectedBomEmit) {
        throw "--emit UTF-8 BOM input was unexpected (exit $($emitBomResult.ExitCode)): $($emitBomResult.StdErr)"
    }

    $emitSemanticResult = Invoke-Cli -Arguments @('--emit', $emitSemanticPath)
    if ($emitSemanticResult.ExitCode -ne 0 -or
        $emitSemanticResult.StdErr.Length -ne 0 -or
        $emitSemanticResult.StdOut -notmatch 'const bad = 123;') {
        throw "--emit semantic type error was incorrectly checked (exit $($emitSemanticResult.ExitCode)): $($emitSemanticResult.StdErr)"
    }

    $emitParseErrorResult = Invoke-Cli -Arguments @('--emit', $emitParseErrorPath)
    if ($emitParseErrorResult.ExitCode -ne 3 -or
        $emitParseErrorResult.StdOut.Length -ne 0 -or
        $emitParseErrorResult.StdErr -notmatch 'TS1109 Error \[53\.\.54\): Expression expected\.' -or
        $emitParseErrorResult.StdErr -notmatch 'no JavaScript was written') {
        throw "--emit parse-error path was unexpected (exit $($emitParseErrorResult.ExitCode)): $($emitParseErrorResult.StdErr)"
    }

    $emitRefuseResult = Invoke-Cli -Arguments @('--emit', $emitRefusePath)
    if ($emitRefuseResult.ExitCode -ne 6 -or
        $emitRefuseResult.StdOut.Length -ne 0 -or
        $emitRefuseResult.StdErr -notmatch 'enum runtime transform' -or
        $emitRefuseResult.StdErr -notmatch 'fail closed' -or
        $emitRefuseResult.StdErr -notmatch 'no fallback was attempted') {
        throw "--emit unsupported-slice refusal was unexpected (exit $($emitRefuseResult.ExitCode)): $($emitRefuseResult.StdErr)"
    }

    $emitUnsupportedResult = Invoke-Cli -Arguments @('--emit', $emitUnsupportedPath)
    if ($emitUnsupportedResult.ExitCode -ne 2 -or
        $emitUnsupportedResult.StdOut.Length -ne 0 -or
        $emitUnsupportedResult.StdErr -notmatch 'unsupported input for --emit' -or
        $emitUnsupportedResult.StdErr -notmatch 'non-declaration \.ts') {
        throw "--emit unsupported-extension path was unexpected (exit $($emitUnsupportedResult.ExitCode))."
    }

    $emitInvalidUtf8Result = Invoke-Cli -Arguments @('--emit', $emitInvalidUtf8Path)
    if ($emitInvalidUtf8Result.ExitCode -ne 1 -or
        $emitInvalidUtf8Result.StdOut.Length -ne 0 -or
        $emitInvalidUtf8Result.StdErr -notmatch 'not valid UTF-8') {
        throw "--emit invalid-UTF-8 path was unexpected (exit $($emitInvalidUtf8Result.ExitCode))."
    }

    $emitMtsResult = Invoke-Cli -Arguments @('--emit', $emitMtsPath)
    $expectedMtsEmit = 'const native = 1;' + "`n" + 'export {};' + "`n"
    if ($emitMtsResult.ExitCode -ne 0 -or
        $emitMtsResult.StdErr.Length -ne 0 -or
        $emitMtsResult.StdOut -cne $expectedMtsEmit) {
        throw "--emit .mts result was unexpected (exit $($emitMtsResult.ExitCode)): $($emitMtsResult.StdErr)"
    }

    $emitModuleResult = Invoke-Cli -Arguments @('--emit', $emitModulePath)
    $expectedModuleEmit = ('import "./side-effect";' + "`n" +
        'export * from "./all";' + "`n" +
        'export * as grouped from "./grouped";' + "`n" +
        'export const value = 1;' + "`n")
    if ($emitModuleResult.ExitCode -ne 0 -or
        $emitModuleResult.StdErr.Length -ne 0 -or
        $emitModuleResult.StdOut -cne $expectedModuleEmit) {
        throw "--emit ESNext module result was unexpected (exit $($emitModuleResult.ExitCode)): $($emitModuleResult.StdErr)"
    }

    $emitVerbatimInvocations = @(
        @('--emit', '--verbatimModuleSyntax', $emitVerbatimEnumPath),
        @('--emit', $emitVerbatimEnumPath, '--verbatimModuleSyntax'),
        @('--verbatimModuleSyntax', '--emit', $emitVerbatimEnumPath),
        @('--verbatimModuleSyntax', $emitVerbatimEnumPath, '--emit'),
        @($emitVerbatimEnumPath, '--emit', '--verbatimModuleSyntax'),
        @($emitVerbatimEnumPath, '--verbatimModuleSyntax', '--emit')
    )
    $emitVerbatimEnumResult = $null
    foreach ($verbatimArguments in $emitVerbatimInvocations) {
        $verbatimResult = Invoke-Cli -Arguments $verbatimArguments
        if ($verbatimResult.ExitCode -ne 0 -or
            $verbatimResult.StdErr.Length -ne 0 -or
            $verbatimResult.StdOut -notmatch 'var Direction;' -or
            $verbatimResult.StdOut -notmatch 'Direction\[Direction\["Down"\] = 1\] = "Down";') {
            throw "--emit --verbatimModuleSyntax enum result was unexpected for '$($verbatimArguments -join ' ')' (exit $($verbatimResult.ExitCode)): $($verbatimResult.StdErr)"
        }
        if ($null -eq $emitVerbatimEnumResult) {
            $emitVerbatimEnumResult = $verbatimResult
        }
        elseif ($verbatimResult.StdOut -cne $emitVerbatimEnumResult.StdOut) {
            throw "--emit --verbatimModuleSyntax order variant '$($verbatimArguments -join ' ')' produced different output."
        }
    }

    $emitVerbatimNamespaceResult = Invoke-Cli -Arguments @('--emit', '--verbatimModuleSyntax', $emitVerbatimNamespacePath)
    if ($emitVerbatimNamespaceResult.ExitCode -ne 0 -or
        $emitVerbatimNamespaceResult.StdErr.Length -ne 0 -or
        $emitVerbatimNamespaceResult.StdOut -notmatch 'var Runtime;' -or
        $emitVerbatimNamespaceResult.StdOut -notmatch 'Runtime\.value = 1;' -or
        $emitVerbatimNamespaceResult.StdOut -notmatch 'Runtime\.read = read;') {
        throw "--emit --verbatimModuleSyntax namespace result was unexpected (exit $($emitVerbatimNamespaceResult.ExitCode)): $($emitVerbatimNamespaceResult.StdErr)"
    }

    $emitVerbatimParameterResult = Invoke-Cli -Arguments @('--emit', '--verbatimModuleSyntax', $emitVerbatimParameterPath)
    if ($emitVerbatimParameterResult.ExitCode -ne 0 -or
        $emitVerbatimParameterResult.StdErr.Length -ne 0 -or
        $emitVerbatimParameterResult.StdOut -notmatch 'this\.value = value;') {
        throw "--emit --verbatimModuleSyntax parameter-property result was unexpected (exit $($emitVerbatimParameterResult.ExitCode)): $($emitVerbatimParameterResult.StdErr)"
    }

    $emitVerbatimImportResult = Invoke-Cli -Arguments @('--emit', '--verbatimModuleSyntax', $emitVerbatimImportPath)
    $expectedVerbatimImport = 'import { value } from "./other";' + "`n" + 'const result = value;' + "`n"
    if ($emitVerbatimImportResult.ExitCode -ne 0 -or
        $emitVerbatimImportResult.StdErr.Length -ne 0 -or
        $emitVerbatimImportResult.StdOut -cne $expectedVerbatimImport) {
        throw "--emit --verbatimModuleSyntax value-import result was unexpected (exit $($emitVerbatimImportResult.ExitCode)): $($emitVerbatimImportResult.StdErr)"
    }

    $emitDefaultImportResult = Invoke-Cli -Arguments @('--emit', $emitVerbatimImportPath)
    if ($emitDefaultImportResult.ExitCode -ne 6 -or
        $emitDefaultImportResult.StdOut.Length -ne 0 -or
        $emitDefaultImportResult.StdErr -notmatch 'ImportElision') {
        throw "--emit default value-import refusal was unexpected (exit $($emitDefaultImportResult.ExitCode))."
    }

    $missingEmit = Invoke-Cli -Arguments @('--emit', (Join-Path $projectDirectory 'missing emit.ts'))
    if ($missingEmit.ExitCode -ne 1 -or
        $missingEmit.StdOut.Length -ne 0 -or
        $missingEmit.StdErr -notmatch 'failed to read') {
        throw "--emit missing-file error path was unexpected (exit $($missingEmit.ExitCode))."
    }

    foreach ($emitArguments in @(
        @('--emit'),
        @('--emit', $emitPath, 'extra.ts'),
        @('--emit', '--target', 'esnext', $emitPath),
        @('--emit', '--verbatimModuleSyntax'),
        @('--emit', '--verbatimModuleSyntax', '--verbatimModuleSyntax', $emitPath),
        @('--emit', '--verbatimModuleSyntax', $emitPath, 'extra.ts'),
        @('--emit', '--unknown', $emitPath)
    )) {
        $malformedEmit = Invoke-Cli -Arguments $emitArguments
        if ($malformedEmit.ExitCode -ne 2 -or
            $malformedEmit.StdOut.Length -ne 0 -or
            $malformedEmit.StdErr -notmatch '--emit expects exactly one input file') {
            throw "Malformed --emit invocation was unexpected: $($emitArguments -join ' ')"
        }
    }

    $checkSuccessResult = Invoke-Cli -Arguments @('--check', 'check success.ts') -WorkingDirectory $projectDirectory
    if ($checkSuccessResult.ExitCode -ne 0 -or
        $checkSuccessResult.StdOut.Length -ne 0 -or
        $checkSuccessResult.StdErr.Length -ne 0) {
        throw "--check strict success path was unexpected (exit $($checkSuccessResult.ExitCode)): $($checkSuccessResult.StdErr)"
    }

    $checkBomResult = Invoke-Cli -Arguments @('--check', 'check bom.ts') -WorkingDirectory $projectDirectory
    if ($checkBomResult.ExitCode -ne 0 -or
        $checkBomResult.StdOut.Length -ne 0 -or
        $checkBomResult.StdErr.Length -ne 0) {
        throw "--check UTF-8 BOM path was unexpected (exit $($checkBomResult.ExitCode)): $($checkBomResult.StdErr)"
    }

    $checkSemanticResult = Invoke-Cli -Arguments @('--check', 'check semantic.ts') -WorkingDirectory $projectDirectory
    $expectedCheckSemantic = ('check semantic.ts(1,5): error TS2322: Type ''number'' is not assignable to type ''string''.' + "`n" +
        'check semantic.ts(2,5): error TS2322: Type ''string'' is not assignable to type ''number''.' + "`n")
    if ($checkSemanticResult.ExitCode -ne 7 -or
        $checkSemanticResult.StdErr.Length -ne 0 -or
        $checkSemanticResult.StdOut -cne $expectedCheckSemantic) {
        throw "--check semantic diagnostics were unexpected (exit $($checkSemanticResult.ExitCode)): $($checkSemanticResult.StdOut) $($checkSemanticResult.StdErr)"
    }

    $checkSyntaxResult = Invoke-Cli -Arguments @('--check', 'check syntax.ts') -WorkingDirectory $projectDirectory
    if ($checkSyntaxResult.ExitCode -ne 3 -or
        $checkSyntaxResult.StdErr.Length -ne 0 -or
        $checkSyntaxResult.StdOut -notmatch 'check syntax\.ts\(1,21\): error TS1109: Expression expected\.') {
        throw "--check syntax diagnostic was unexpected (exit $($checkSyntaxResult.ExitCode)): $($checkSyntaxResult.StdOut) $($checkSyntaxResult.StdErr)"
    }

    $checkPartialResult = Invoke-Cli -Arguments @('--check', 'check partial.ts') -WorkingDirectory $projectDirectory
    $expectedCheckPartial = "check partial.ts(1,5): error TS2322: Type 'string' is not assignable to type 'number'.`n"
    if ($checkPartialResult.ExitCode -ne 7 -or
        $checkPartialResult.StdErr.Length -ne 0 -or
        $checkPartialResult.StdOut -cne $expectedCheckPartial) {
        throw "--check partial semantic path was unexpected (exit $($checkPartialResult.ExitCode)): $($checkPartialResult.StdOut) $($checkPartialResult.StdErr)"
    }

    $checkUnsupportedBranchResult = Invoke-Cli -Arguments @('--check', 'check unsupported branch.ts') -WorkingDirectory $projectDirectory
    $expectedCheckUnsupportedBranch = ('check unsupported branch.ts(1,5): error TS2322: Type ''string'' is not assignable to type ''number''.' + "`n" +
        'check unsupported branch.ts(1,1): unsupported: noImplicitAny AutoType control-flow inference is outside the Checker/Declarations slice.' + "`n")
    if ($checkUnsupportedBranchResult.ExitCode -ne 8 -or
        $checkUnsupportedBranchResult.StdErr.Length -ne 0 -or
        $checkUnsupportedBranchResult.StdOut -cne $expectedCheckUnsupportedBranch) {
        throw "--check unsupported branch was unexpected (exit $($checkUnsupportedBranchResult.ExitCode)): $($checkUnsupportedBranchResult.StdOut) $($checkUnsupportedBranchResult.StdErr)"
    }

    $checkUndeclaredResult = Invoke-Cli -Arguments @('--check', 'check undeclared.ts') -WorkingDirectory $projectDirectory
    $expectedCheckUndeclared = "check undeclared.ts(1,21): error TS2304: Cannot find name 'missing'.`n"
    if ($checkUndeclaredResult.ExitCode -ne 7 -or
        $checkUndeclaredResult.StdErr.Length -ne 0 -or
        $checkUndeclaredResult.StdOut -cne $expectedCheckUndeclared) {
        throw "--check TS2304 identifier diagnostic was unexpected (exit $($checkUndeclaredResult.ExitCode)): $($checkUndeclaredResult.StdOut) $($checkUndeclaredResult.StdErr)"
    }

    $checkDeclaredResult = Invoke-Cli -Arguments @('--check', 'check declared.ts') -WorkingDirectory $projectDirectory
    if ($checkDeclaredResult.ExitCode -ne 0 -or
        $checkDeclaredResult.StdOut.Length -ne 0 -or
        $checkDeclaredResult.StdErr.Length -ne 0) {
        throw "--check declared identifier negative assertion failed (exit $($checkDeclaredResult.ExitCode)): $($checkDeclaredResult.StdOut) $($checkDeclaredResult.StdErr)"
    }

    $checkUnsupportedExtResult = Invoke-Cli -Arguments @('--check', $checkUnsupportedPath)
    if ($checkUnsupportedExtResult.ExitCode -ne 2 -or
        $checkUnsupportedExtResult.StdOut.Length -ne 0 -or
        $checkUnsupportedExtResult.StdErr -notmatch 'unsupported input for --check' -or
        $checkUnsupportedExtResult.StdErr -notmatch 'non-declaration \.ts') {
        throw "--check unsupported-extension path was unexpected (exit $($checkUnsupportedExtResult.ExitCode))."
    }

    $checkInvalidUtf8Result = Invoke-Cli -Arguments @('--check', $checkInvalidUtf8Path)
    if ($checkInvalidUtf8Result.ExitCode -ne 1 -or
        $checkInvalidUtf8Result.StdOut.Length -ne 0 -or
        $checkInvalidUtf8Result.StdErr -notmatch 'not valid UTF-8') {
        throw "--check invalid-UTF-8 path was unexpected (exit $($checkInvalidUtf8Result.ExitCode))."
    }

    $missingCheck = Invoke-Cli -Arguments @('--check', (Join-Path $projectDirectory 'missing check.ts'))
    if ($missingCheck.ExitCode -ne 1 -or
        $missingCheck.StdOut.Length -ne 0 -or
        $missingCheck.StdErr -notmatch 'failed to read') {
        throw "--check missing-file error path was unexpected (exit $($missingCheck.ExitCode))."
    }

    foreach ($checkArguments in @(@('--check'), @('--check', 'check success.ts', 'extra.ts'), @('--check', '--strict', 'check success.ts'))) {
        $malformedCheck = Invoke-Cli -Arguments $checkArguments -WorkingDirectory $projectDirectory
        if ($malformedCheck.ExitCode -ne 2 -or
            $malformedCheck.StdOut.Length -ne 0 -or
            $malformedCheck.StdErr -notmatch '--check expects exactly one input file') {
            throw "Malformed --check invocation was unexpected: $($checkArguments -join ' ')"
        }
    }

    $projectFilesAfterEmit = @(Get-ChildItem -LiteralPath $projectDirectory -File | Sort-Object Name | ForEach-Object Name)
    if (($projectFilesBeforeEmit -join "`n") -cne ($projectFilesAfterEmit -join "`n") -or
        @(Get-ChildItem -LiteralPath $projectDirectory -Filter '*.js' -File).Count -ne 0) {
        throw '--emit or --check unexpectedly wrote files to disk.'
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

Write-Host "CLI contract verified for version ${Version}: version, help, scan, parse, emit, check, lsp, listFilesOnly, UTF-8, no-disk, diagnostics, and fail-closed error paths."
