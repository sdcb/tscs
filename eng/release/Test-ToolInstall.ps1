[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $PackageDirectory,
    [Parameter(Mandatory)]
    [string] $Version
)

$ErrorActionPreference = 'Stop'
$feed = (Resolve-Path -LiteralPath $PackageDirectory).Path
$testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("tscs-tool-smoke-" + [Guid]::NewGuid().ToString('N'))
$toolDirectory = Join-Path $testRoot 'tool'
$packagesDirectory = Join-Path $testRoot 'packages'
$configPath = Join-Path $testRoot 'NuGet.config'
$previousPackages = $env:NUGET_PACKAGES

New-Item -ItemType Directory -Force -Path $testRoot | Out-Null
try {
    $escapedFeed = [System.Security.SecurityElement]::Escape($feed)
    $escapedPackages = [System.Security.SecurityElement]::Escape($packagesDirectory)
    $config = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="local-release" value="$escapedFeed" />
  </packageSources>
  <config>
    <add key="globalPackagesFolder" value="$escapedPackages" />
  </config>
</configuration>
"@
    [System.IO.File]::WriteAllText($configPath, $config, [System.Text.UTF8Encoding]::new($false))
    $env:NUGET_PACKAGES = $packagesDirectory
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $installOutput = & dotnet tool install 'Sdcb.TypeScriptCS.Cli' `
            --tool-path $toolDirectory `
            --configfile $configPath `
            --version $Version 2>&1
        $installExitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousErrorAction
    }
    $installOutput | ForEach-Object { Write-Host $_ }
    if ($installExitCode -ne 0) {
        throw "Local .NET tool installation failed with exit code $installExitCode."
    }

    $toolName = if ($IsWindows) { 'tscs.exe' } else { 'tscs' }
    $toolPath = Join-Path $toolDirectory $toolName
    & (Join-Path $PSScriptRoot 'Test-Cli.ps1') -Executable $toolPath -Version $Version
}
finally {
    if ($null -eq $previousPackages) {
        Remove-Item Env:NUGET_PACKAGES -ErrorAction SilentlyContinue
    }
    else {
        $env:NUGET_PACKAGES = $previousPackages
    }
    if (Test-Path -LiteralPath $testRoot) {
        Remove-Item -LiteralPath $testRoot -Recurse -Force
    }
}

Write-Host "Installed Sdcb.TypeScriptCS.Cli $Version from a local-only NuGet feed and verified the tscs tool."
