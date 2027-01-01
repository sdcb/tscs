#requires -Version 7.0
<#
.SYNOPSIS
Runs the repository's offline verification programs with one repeatable command.

.DESCRIPTION
Builds and runs each selected verifier from its real project in Release mode.
Only programs that need upstream TypeScript inputs resolve -UpstreamRoot; only
programs that need Go require a Go executable. Use -Aot to also publish and run
AOT-capable verifiers with NativeAOT. Build logs are shown only when a step fails.

Apache-2.0 modifications: coordinates the repository's real verification programs
without changing their implementations or the read-only upstream tree.
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [Alias('Project', 'Projects')]
    [string[]]$Name = @(),

    [Alias('Upstream')]
    [string]$UpstreamRoot = '',

    [switch]$Aot,
    [switch]$List,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$callerDirectory = (Get-Location).ProviderPath

$projectDefinitions = @(
    [pscustomobject]@{
        Name = 'core'
        ProjectPath = 'eng/verify/core/Core.Verify.csproj'
        AssemblyName = 'Core.Verify'
        NeedsUpstream = $false
        NeedsGo = $false
        UpstreamSubdirectory = $null
        SupportsAot = $false
    }
    [pscustomobject]@{
        Name = 'diagnostics'
        ProjectPath = 'eng/verify/diagnostics/TypeScriptCS.Diagnostics.Verify.csproj'
        AssemblyName = 'TypeScriptCS.Diagnostics.Verify'
        NeedsUpstream = $false
        NeedsGo = $false
        UpstreamSubdirectory = $null
        SupportsAot = $true
    }
    [pscustomobject]@{
        Name = 'sourcemap'
        ProjectPath = 'eng/verify/sourcemap/SourceMapVerify.csproj'
        AssemblyName = 'SourceMapVerify'
        NeedsUpstream = $false
        NeedsGo = $false
        UpstreamSubdirectory = $null
        SupportsAot = $true
    }
    [pscustomobject]@{
        Name = 'astkinds'
        ProjectPath = 'eng/verify/astkinds/AstKindVerifier.csproj'
        AssemblyName = 'AstKindVerifier'
        NeedsUpstream = $true
        NeedsGo = $true
        UpstreamSubdirectory = 'ast'
        SupportsAot = $true
    }
    [pscustomobject]@{
        Name = 'bundled'
        ProjectPath = 'eng/verify/bundled/BundledVerifier.csproj'
        AssemblyName = 'BundledVerifier'
        NeedsUpstream = $true
        NeedsGo = $false
        UpstreamSubdirectory = 'bundled'
        SupportsAot = $true
    }
)

function Get-RequirementText {
    param([Parameter(Mandatory)] [object]$Project)

    $requirements = [Collections.Generic.List[string]]::new()
    $requirements.Add('dotnet')
    if ($Project.NeedsUpstream) {
        $requirements.Add('upstream')
    }
    if ($Project.NeedsGo) {
        $requirements.Add('go')
    }
    return $requirements -join ', '
}

function Write-ProjectList {
    Write-Host ("{0,-12} {1,-24} {2,-3} {3}" -f 'NAME', 'REQUIREMENTS', 'AOT', 'PROJECT')
    foreach ($project in $projectDefinitions) {
        $aotText = if ($project.SupportsAot) { 'yes' } else { 'no' }
        $row = "{0,-12} {1,-24} {2,-3} {3}" -f $project.Name,
            (Get-RequirementText -Project $project), $aotText, $project.ProjectPath
        Write-Host $row
    }
}

function Resolve-Selection {
    param([string[]]$Requested)

    $tokens = [Collections.Generic.List[string]]::new()
    foreach ($item in $Requested) {
        if ($null -eq $item) {
            continue
        }
        foreach ($part in ($item -split '[,;]')) {
            $trimmed = $part.Trim()
            if ($trimmed.Length -gt 0) {
                $tokens.Add($trimmed)
            }
        }
    }

    if ($tokens.Count -eq 0 -or @($tokens | Where-Object { $_ -ieq 'all' }).Count -gt 0) {
        return @($projectDefinitions)
    }

    $knownNames = @($projectDefinitions | ForEach-Object { $_.Name })
    $unknownNames = @($tokens |
            Where-Object { $candidate = $_; $knownNames -notcontains $candidate } |
            Select-Object -Unique)
    if ($unknownNames.Count -gt 0) {
        throw "Unknown verifier name(s): $($unknownNames -join ', '). Use -List to see available names."
    }

    return @($projectDefinitions | Where-Object {
            $project = $_
            @($tokens | Where-Object { $_ -ieq $project.Name }).Count -gt 0
        })
}

function Get-RequiredCommand {
    param(
        [Parameter(Mandatory)] [string]$CommandName,
        [Parameter(Mandatory)] [string]$Reason
    )

    $command = Get-Command $CommandName -CommandType Application -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $command) {
        throw "$Reason requires '$CommandName' on PATH."
    }
    return $command.Source
}

function Test-UpstreamCandidate {
    param(
        [Parameter(Mandatory)] [string]$CandidateRoot,
        [bool]$NeedsAst,
        [bool]$NeedsBundled
    )

    if (-not [IO.Directory]::Exists($CandidateRoot)) {
        return $false
    }

    if ($NeedsAst) {
        $astDirectory = Join-Path $CandidateRoot 'ast'
        foreach ($fileName in @('ast_generated.go', 'flow.go', 'kind_generated.go', 'utilities.go')) {
            if (-not [IO.File]::Exists((Join-Path $astDirectory $fileName))) {
                return $false
            }
        }
    }

    if ($NeedsBundled) {
        $bundledDirectory = Join-Path $CandidateRoot 'bundled'
        if (-not [IO.Directory]::Exists((Join-Path $bundledDirectory 'libs')) -or
            -not [IO.File]::Exists((Join-Path $bundledDirectory 'CopyrightNotice.txt'))) {
            return $false
        }
    }

    return $true
}

function Resolve-UpstreamInternal {
    param(
        [string]$RequestedRoot,
        [bool]$NeedsAst,
        [bool]$NeedsBundled
    )

    $usingDefault = [string]::IsNullOrWhiteSpace($RequestedRoot)
    if ($usingDefault) {
        $candidateBase = Join-Path $repoRoot '.reference/TypeScript'
    }
    elseif ([IO.Path]::IsPathRooted($RequestedRoot)) {
        $candidateBase = $RequestedRoot
    }
    else {
        $candidateBase = Join-Path $callerDirectory $RequestedRoot
    }
    $candidateBase = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($candidateBase))

    $candidates = [Collections.Generic.List[string]]::new()
    $leaf = Split-Path -Leaf $candidateBase
    if ($leaf -ieq 'ast' -or $leaf -ieq 'bundled') {
        $candidates.Add((Split-Path -Parent $candidateBase))
    }
    foreach ($path in @(
            $candidateBase,
            (Join-Path $candidateBase 'tsc/internal'),
            (Join-Path $candidateBase 'internal'))) {
        $normalized = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($path))
        if (-not $candidates.Contains($normalized)) {
            $candidates.Add($normalized)
        }
    }

    foreach ($candidate in $candidates) {
        if (Test-UpstreamCandidate -CandidateRoot $candidate -NeedsAst $NeedsAst -NeedsBundled $NeedsBundled) {
            return $candidate
        }
    }

    $requiredParts = [Collections.Generic.List[string]]::new()
    if ($NeedsAst) {
        $requiredParts.Add('ast/{ast_generated.go,flow.go,kind_generated.go,utilities.go}')
    }
    if ($NeedsBundled) {
        $requiredParts.Add('bundled/libs and bundled/CopyrightNotice.txt')
    }
    $defaultHint = if ($usingDefault) {
        'The default upstream root is .reference/TypeScript relative to the repository.'
    }
    else {
        'Pass -UpstreamRoot with a TypeScript root, tsc/internal, or the required internal directory.'
    }
    throw "Unable to find required upstream inputs under '$candidateBase'. Required: $($requiredParts -join '; '). $defaultHint"
}

function Write-CapturedFailure {
    param(
        [string]$StandardOutput,
        [string]$StandardError
    )

    if (-not [string]::IsNullOrEmpty($StandardOutput)) {
        [Console]::Error.WriteLine('--- stdout ---')
        [Console]::Error.Write($StandardOutput)
        if (-not $StandardOutput.EndsWith("`n")) {
            [Console]::Error.WriteLine()
        }
    }
    if (-not [string]::IsNullOrEmpty($StandardError)) {
        [Console]::Error.WriteLine('--- stderr ---')
        [Console]::Error.Write($StandardError)
        if (-not $StandardError.EndsWith("`n")) {
            [Console]::Error.WriteLine()
        }
    }
}

function Invoke-CheckedProcess {
    param(
        [Parameter(Mandatory)] [string]$FilePath,
        [string[]]$Arguments = @(),
        [Parameter(Mandatory)] [string]$Label,
        [switch]$RejectWarnings
    )

    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $FilePath
    $startInfo.WorkingDirectory = $repoRoot
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in $Arguments) {
        $startInfo.ArgumentList.Add([string]$argument)
    }

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    try {
        if (-not $process.Start()) {
            throw "$Label could not start '$FilePath'."
        }
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $standardOutput = $stdoutTask.GetAwaiter().GetResult()
        $standardError = $stderrTask.GetAwaiter().GetResult()
        $exitCode = $process.ExitCode
    }
    finally {
        $process.Dispose()
    }

    if ($exitCode -ne 0) {
        Write-CapturedFailure -StandardOutput $standardOutput -StandardError $standardError
        throw "$Label failed with exit code $exitCode."
    }

    if ($RejectWarnings) {
        $combinedOutput = "$standardOutput`n$standardError"
        $hasWarning = [regex]::IsMatch(
            $combinedOutput,
            '(?im)(?:^|\s)warning\s+(?:[A-Z]+)?\d+\s*:') -or
            [regex]::IsMatch($combinedOutput, '(?im)\b(?:IL|AOT)\d{4}\b')
        if ($hasWarning) {
            Write-CapturedFailure -StandardOutput $standardOutput -StandardError $standardError
            throw "$Label emitted warning diagnostics."
        }
    }

    return [pscustomobject]@{
        StandardOutput = $standardOutput
        StandardError = $standardError
        ExitCode = $exitCode
    }
}

function Get-VerifierArguments {
    param(
        [Parameter(Mandatory)] [object]$Project,
        [AllowNull()] [string]$UpstreamInternal
    )

    if ([string]::IsNullOrEmpty($Project.UpstreamSubdirectory)) {
        return @()
    }
    return @('--upstream', (Join-Path $UpstreamInternal $Project.UpstreamSubdirectory))
}

function Get-ResultLine {
    param([string]$Output)

    $lines = @($Output -split '\r?\n' |
            ForEach-Object { $_.Trim() } |
            Where-Object { $_.Length -gt 0 })
    if ($lines.Count -eq 0) {
        return ''
    }
    return $lines[-1]
}

function Write-PassResult {
    param(
        [Parameter(Mandatory)] [string]$ProjectName,
        [Parameter(Mandatory)] [string]$Mode,
        [Parameter(Mandatory)] [object]$Result
    )

    $resultLine = Get-ResultLine -Output $Result.StandardOutput
    if ([string]::IsNullOrEmpty($resultLine)) {
        Write-Host "PASS $ProjectName [$Mode]"
    }
    else {
        Write-Host "PASS $ProjectName [$Mode]: $resultLine"
    }
}

function Get-RuntimeIdentifier {
    if ([Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
            [Runtime.InteropServices.OSPlatform]::Windows)) {
        $os = 'win'
    }
    elseif ([Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
            [Runtime.InteropServices.OSPlatform]::Linux)) {
        $os = 'linux'
    }
    elseif ([Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
            [Runtime.InteropServices.OSPlatform]::OSX)) {
        $os = 'osx'
    }
    else {
        throw 'NativeAOT publishing is supported only on Windows, Linux, and macOS.'
    }

    $architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture
    if ($architecture -eq [Runtime.InteropServices.Architecture]::X64) {
        $arch = 'x64'
    }
    elseif ($architecture -eq [Runtime.InteropServices.Architecture]::Arm64) {
        $arch = 'arm64'
    }
    else {
        throw "NativeAOT is not supported for architecture '$architecture'."
    }
    return "$os-$arch"
}

function Set-WindowsAotPath {
    param([string]$DotnetPath, [string]$GoPath)

    $isWindowsOs = [Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
        [Runtime.InteropServices.OSPlatform]::Windows)
    if (-not $isWindowsOs) {
        return
    }

    # NativeAOT's vcvarsall calls cmd's `where`; keep the lookup deterministic.
    $pathEntries = @(
        (Join-Path $env:SystemRoot 'System32'),
        $env:SystemRoot,
        (Split-Path -Parent $DotnetPath)
    )
    if (-not [string]::IsNullOrWhiteSpace($GoPath)) {
        $pathEntries += (Split-Path -Parent $GoPath)
    }
    $pathEntries += Join-Path $env:ProgramFiles 'Git/cmd'
    $pathEntries += $PSHOME

    $env:PATH = (@($pathEntries |
                Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path -LiteralPath $_) } |
                Select-Object -Unique) -join [IO.Path]::PathSeparator)
}

try {
    if ($List) {
        Write-ProjectList
        exit 0
    }

    $selectedProjects = @(Resolve-Selection -Requested $Name)
    $needsUpstream = @($selectedProjects | Where-Object { $_.NeedsUpstream }).Count -gt 0
    $needsGo = @($selectedProjects | Where-Object { $_.NeedsGo }).Count -gt 0
    $needsAstUpstream = @($selectedProjects |
            Where-Object { $_.UpstreamSubdirectory -eq 'ast' }).Count -gt 0
    $needsBundledUpstream = @($selectedProjects |
            Where-Object { $_.UpstreamSubdirectory -eq 'bundled' }).Count -gt 0

    $dotnet = Get-RequiredCommand -CommandName 'dotnet' -Reason 'Verification'
    $go = $null
    if ($needsGo) {
        $goVerifierNames = @($selectedProjects |
                Where-Object { $_.NeedsGo } | ForEach-Object { $_.Name }) -join ', '
        $go = Get-RequiredCommand -CommandName 'go' -Reason "Verifier '$goVerifierNames'"
    }

    $env:DOTNET_CLI_UI_LANGUAGE = 'en'
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:NUGET_CERT_REVOCATION_MODE = 'offline'

    if ($needsGo) {
        $env:GOPROXY = 'off'
        $env:GOSUMDB = 'off'
        $env:GOWORK = 'off'
        $env:GOTOOLCHAIN = 'local'
    }

    $planText = @($selectedProjects | ForEach-Object {
            "$($_.Name) [$(Get-RequirementText -Project $_)]"
        }) -join '; '
    Write-Host "Plan: $planText"

    $upstreamInternal = $null
    if ($needsUpstream) {
        $upstreamInternal = Resolve-UpstreamInternal -RequestedRoot $UpstreamRoot `
            -NeedsAst $needsAstUpstream -NeedsBundled $needsBundledUpstream
        Write-Host "Upstream: $upstreamInternal"
    }

    $aotCapableProjects = @($selectedProjects | Where-Object { $_.SupportsAot })
    if ($Aot) {
        $aotNames = if ($aotCapableProjects.Count -gt 0) {
            @($aotCapableProjects | ForEach-Object { $_.Name }) -join ', '
        }
        else {
            'none'
        }
        Write-Host "NativeAOT: enabled for $aotNames"
    }

    $frameworkRuns = 0
    foreach ($project in $selectedProjects) {
        $projectFile = Join-Path $repoRoot $project.ProjectPath
        if (-not (Test-Path -LiteralPath $projectFile -PathType Leaf)) {
            throw "Verifier project not found: $($project.ProjectPath)"
        }

        $buildArguments = @(
            'build', $projectFile, '-c', $Configuration,
            '-m:1', '-nr:false', '--disable-build-servers',
            '--nologo', '-v:minimal', '-p:NuGetAudit=false'
        )
        [void](Invoke-CheckedProcess -FilePath $dotnet -Arguments $buildArguments `
                -Label "$($project.Name) build" -RejectWarnings)

        $assemblyPath = Join-Path $repoRoot `
            "eng/verify/$($project.Name)/bin/$Configuration/net11.0/$($project.AssemblyName).dll"
        if (-not (Test-Path -LiteralPath $assemblyPath -PathType Leaf)) {
            throw "$($project.Name) build did not produce the expected assembly."
        }

        $verifierArguments = @(Get-VerifierArguments -Project $project -UpstreamInternal $upstreamInternal)
        $runArguments = @($assemblyPath) + $verifierArguments
        $runResult = Invoke-CheckedProcess -FilePath $dotnet -Arguments $runArguments `
            -Label "$($project.Name) verification"
        Write-PassResult -ProjectName $project.Name -Mode 'framework' -Result $runResult
        $frameworkRuns++
    }

    if ($Aot) {
        if ($aotCapableProjects.Count -gt 0) {
            Set-WindowsAotPath -DotnetPath $dotnet -GoPath $go
        }

        $runtimeIdentifier = if ($aotCapableProjects.Count -gt 0) { Get-RuntimeIdentifier } else { $null }
        $aotRuns = 0
        $aotSkipped = 0
        foreach ($project in $selectedProjects) {
            if (-not $project.SupportsAot) {
                Write-Host "SKIP $($project.Name) [aot]: framework-only verifier"
                $aotSkipped++
                continue
            }

            $projectFile = Join-Path $repoRoot $project.ProjectPath
            $aotDirectory = Join-Path $repoRoot "artifacts/verify/aot/$($project.Name)"
            $publishArguments = @(
                'publish', $projectFile, '-c', $Configuration,
                '-r', $runtimeIdentifier, '-p:PublishAot=true', '--self-contained', 'true',
                '-o', $aotDirectory, '-m:1', '-nr:false', '--disable-build-servers',
                '--nologo', '-v:minimal', '-p:NuGetAudit=false'
            )
            [void](Invoke-CheckedProcess -FilePath $dotnet -Arguments $publishArguments `
                    -Label "$($project.Name) NativeAOT publish" -RejectWarnings)

            $executableName = if ($runtimeIdentifier.StartsWith('win-')) {
                "$($project.AssemblyName).exe"
            }
            else {
                $project.AssemblyName
            }
            $executablePath = Join-Path $aotDirectory $executableName
            if (-not (Test-Path -LiteralPath $executablePath -PathType Leaf)) {
                throw "$($project.Name) NativeAOT publish did not produce the expected executable."
            }

            $verifierArguments = @(Get-VerifierArguments -Project $project -UpstreamInternal $upstreamInternal)
            $runResult = Invoke-CheckedProcess -FilePath $executablePath -Arguments $verifierArguments `
                -Label "$($project.Name) NativeAOT verification"
            Write-PassResult -ProjectName $project.Name -Mode 'aot' -Result $runResult
            $aotRuns++
        }

        Write-Host "Completed $frameworkRuns framework-dependent and $aotRuns NativeAOT verifier run(s); $aotSkipped AOT skipped."
    }
    else {
        Write-Host "Completed $frameworkRuns verifier run(s)."
    }
    exit 0
}
catch {
    [Console]::Error.WriteLine("ERROR: $($_.Exception.Message)")
    exit 1
}
