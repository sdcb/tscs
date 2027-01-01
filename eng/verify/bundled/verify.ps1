#requires -Version 7.0
<#
.SYNOPSIS
Reproducibly verifies bundled resources, build, NuGet packing, and win-x64 NativeAOT publish.

.DESCRIPTION
Uses the real TypeScriptCS.Core project and checks the embedded resources against
the read-only upstream bundled directory. Build outputs stay under artifacts/verify/bundled.
#>
[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$Upstream = "",
    [string]$Artifacts = ""
)

$ErrorActionPreference = "Stop"
$env:DOTNET_CLI_UI_LANGUAGE = "en"
$env:DOTNET_NOLOGO = "1"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot "../../.."))
if ([string]::IsNullOrWhiteSpace($Upstream)) {
    $Upstream = Join-Path (Split-Path $repoRoot -Parent) "upstream/tsc/internal/bundled"
}
$Upstream = [IO.Path]::GetFullPath($Upstream)

if ([string]::IsNullOrWhiteSpace($Artifacts)) {
    $Artifacts = Join-Path $repoRoot "artifacts/verify/bundled"
}
$Artifacts = [IO.Path]::GetFullPath($Artifacts)
New-Item -ItemType Directory -Path $Artifacts -Force | Out-Null

$dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
if ($null -eq $dotnetCommand) {
    throw "dotnet was not found on PATH."
}
$dotnet = $dotnetCommand.Source

if ($IsWindows) {
    # ILCompiler invokes cmd's `where` from vcvarsall. Narrowing PATH inside
    # this process keeps that lookup reliable in densely populated shells.
    $minimalPath = @(
        (Join-Path $env:SystemRoot "System32"),
        $env:SystemRoot,
        (Split-Path $dotnet -Parent),
        (Join-Path $env:ProgramFiles "Git/cmd"),
        $PSHOME
    ) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -Unique
    $env:PATH = $minimalPath -join [IO.Path]::PathSeparator
}

function Invoke-DotnetStep {
    param(
        [Parameter(Mandatory)] [string]$Label,
        [Parameter(Mandatory)] [string[]]$Arguments,
        [switch]$ShowOutput
    )

    $captured = [Collections.Generic.List[string]]::new()
    & $dotnet @Arguments 2>&1 | ForEach-Object { $captured.Add($_.ToString()) }
    $exitCode = $LASTEXITCODE

    $warnings = @($captured | Where-Object {
        $_ -match '(?i)\bwarning\s+(?:[A-Z]+)?\d+:' -or $_ -match '\b(?:IL|AOT)\d{4}\b'
    })
    if ($exitCode -ne 0) {
        foreach ($line in $captured) { [Console]::Error.WriteLine($line) }
        throw "$Label failed with exit code $exitCode."
    }

    if ($warnings.Count -ne 0) {
        foreach ($line in $captured) { [Console]::Error.WriteLine($line) }
        throw "$Label emitted $($warnings.Count) warning(s)."
    }

    if ($ShowOutput) {
        foreach ($line in $captured) { Write-Host $line }
    }

    Write-Host "PASS $Label"
}

Push-Location $repoRoot
try {
    Invoke-DotnetStep -Label "ordinary solution build" -Arguments @(
        "build", "TypeScriptCS.slnx", "-c", $Configuration,
        "-m:1", "-nr:false", "--nologo", "-v:minimal", "-p:NuGetAudit=false"
    )

    $packagesDirectory = Join-Path $Artifacts "packages"
    Invoke-DotnetStep -Label "TypeScriptCS.Core dotnet pack" -Arguments @(
        "pack", "src/TypeScriptCS.Core/TypeScriptCS.Core.csproj", "-c", $Configuration,
        "-o", $packagesDirectory, "-m:1", "-nr:false", "--nologo", "-v:minimal",
        "-p:NuGetAudit=false"
    )
    $packages = @(Get-ChildItem -LiteralPath $packagesDirectory -Filter "Sdcb.TypeScriptCS.Core.*.nupkg" -File)
    if ($packages.Count -ne 1 -or $packages[0].Length -le 0) {
        throw "Expected one non-empty Core NuGet package under $packagesDirectory."
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $packageArchive = [IO.Compression.ZipFile]::OpenRead($packages[0].FullName)
    try {
        $coreAssemblyEntry = $packageArchive.GetEntry("lib/net11.0/TypeScriptCS.Core.dll")
        if ($null -eq $coreAssemblyEntry -or $coreAssemblyEntry.Length -le 0) {
            throw "Core package does not contain lib/net11.0/TypeScriptCS.Core.dll."
        }
    }
    finally {
        $packageArchive.Dispose()
    }
    Write-Host "PASS Core package: $($packages[0].FullName)"

    Invoke-DotnetStep -Label "bundled verifier build" -Arguments @(
        "build", "eng/verify/bundled/BundledVerifier.csproj", "-c", $Configuration,
        "-m:1", "-nr:false", "--nologo", "-v:minimal", "-p:NuGetAudit=false"
    )

    $verifierDll = Join-Path $repoRoot "eng/verify/bundled/bin/$Configuration/net11.0/BundledVerifier.dll"
    Invoke-DotnetStep -Label "embedded resource SHA-256 verification" -ShowOutput -Arguments @(
        $verifierDll, "--upstream", $Upstream
    )

    $cliAotDirectory = Join-Path $Artifacts "aot-cli"
    Invoke-DotnetStep -Label "win-x64 NativeAOT CLI publish" -Arguments @(
        "publish", "src/TypeScriptCS.Cli/TypeScriptCS.Cli.csproj", "-c", $Configuration,
        "-r", "win-x64", "-p:PublishAot=true", "--self-contained", "true",
        "-o", $cliAotDirectory, "-m:1", "-nr:false", "--nologo", "-v:minimal",
        "-p:NuGetAudit=false"
    )
    $cliExecutable = Join-Path $cliAotDirectory "tscs.exe"
    if (-not (Test-Path -LiteralPath $cliExecutable -PathType Leaf)) {
        throw "NativeAOT CLI executable was not produced: $cliExecutable"
    }
    $cliVersionOutput = & $cliExecutable --version 2>&1 | ForEach-Object { $_.ToString() }
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace(($cliVersionOutput -join ""))) {
        throw "NativeAOT CLI --version failed with exit code $LASTEXITCODE."
    }
    Write-Host "PASS NativeAOT CLI execution: $($cliVersionOutput -join ' ')"

    $verifierAotDirectory = Join-Path $Artifacts "aot-verifier"
    Invoke-DotnetStep -Label "win-x64 NativeAOT bundled verifier publish" -Arguments @(
        "publish", "eng/verify/bundled/BundledVerifier.csproj", "-c", $Configuration,
        "-r", "win-x64", "-p:PublishAot=true", "--self-contained", "true",
        "-o", $verifierAotDirectory, "-m:1", "-nr:false", "--nologo", "-v:minimal",
        "-p:NuGetAudit=false"
    )
    $verifierExecutable = Join-Path $verifierAotDirectory "BundledVerifier.exe"
    if (-not (Test-Path -LiteralPath $verifierExecutable -PathType Leaf)) {
        throw "NativeAOT bundled verifier executable was not produced: $verifierExecutable"
    }
    $aotVerificationOutput = & $verifierExecutable --upstream $Upstream 2>&1 | ForEach-Object { $_.ToString() }
    if ($LASTEXITCODE -ne 0) {
        foreach ($line in $aotVerificationOutput) { [Console]::Error.WriteLine($line) }
        throw "NativeAOT bundled verifier failed with exit code $LASTEXITCODE."
    }
    foreach ($line in $aotVerificationOutput) { Write-Host $line }
    Write-Host "PASS NativeAOT embedded resource reads"
}
finally {
    Pop-Location
}
