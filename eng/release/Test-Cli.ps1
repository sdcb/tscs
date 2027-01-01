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
    param([string[]] $Arguments)

    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $executablePath
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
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

$versionResult = Invoke-Cli -Arguments @('--version')
$versionText = $versionResult.StdOut.TrimEnd([char[]] "`r`n")
if ($versionResult.ExitCode -ne 0 -or $versionText -ne "Version $Version") {
    throw "Unexpected --version result (exit $($versionResult.ExitCode)): '$versionText'"
}

$helpResult = Invoke-Cli -Arguments @('--help')
if ($helpResult.ExitCode -ne 0 -or
    $helpResult.StdOut -notmatch 'The TypeScript compiler is not implemented in this preview build\.' -or
    $helpResult.StdOut -notmatch '--version' -or
    $helpResult.StdOut -notmatch '--help') {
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

Write-Host "CLI contract verified for version ${Version}: --version and --help exit 0; unsupported invocations exit 2."
