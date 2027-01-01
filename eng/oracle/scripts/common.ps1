# Apache-2.0 modifications: original oracle helper code for the locked Go source.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-OracleRoot {
    return [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
}

function Get-DefaultUpstream {
    return [System.IO.Path]::GetFullPath((Join-Path (Get-OracleRoot) '../../.reference/TypeScript/tsc'))
}

function Resolve-UserPath {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [string]$BasePath = ''
    )
    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }
    if ($BasePath) {
        return [System.IO.Path]::GetFullPath((Join-Path $BasePath $Path))
    }
    $providerPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    return [System.IO.Path]::GetFullPath($providerPath)
}

function Assert-PathUnder {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Root,
        [switch]$AllowRoot
    )
    $fullPath = [System.IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
    $fullRoot = [System.IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $comparison = if ($env:OS -eq 'Windows_NT') {
        [System.StringComparison]::OrdinalIgnoreCase
    } else {
        [System.StringComparison]::Ordinal
    }
    if ($fullPath.Equals($fullRoot, $comparison)) {
        if (-not $AllowRoot) {
            throw "Refusing to target scoped root itself: $fullPath"
        }
        return
    }
    $prefix = $fullRoot + [System.IO.Path]::DirectorySeparatorChar
    if (-not $fullPath.StartsWith($prefix, $comparison)) {
        throw "Path '$fullPath' is outside allowed root '$fullRoot'"
    }
}

function Reset-ScopedDirectory {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$AllowedRoot
    )
    $root = [System.IO.Path]::GetFullPath($AllowedRoot)
    [System.IO.Directory]::CreateDirectory($root) | Out-Null
    $full = [System.IO.Path]::GetFullPath($Path)
    Assert-PathUnder -Path $full -Root $root
    if (Test-Path -LiteralPath $full) {
        $item = Get-Item -LiteralPath $full -Force
        if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Refusing to recurse through reparse point: $full"
        }
        Remove-Item -LiteralPath $full -Recurse -Force
    }
    [System.IO.Directory]::CreateDirectory($full) | Out-Null
    return $full
}

function Remove-ScopedDirectory {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$AllowedRoot
    )
    $root = [System.IO.Path]::GetFullPath($AllowedRoot)
    $full = [System.IO.Path]::GetFullPath($Path)
    Assert-PathUnder -Path $full -Root $root
    if (Test-Path -LiteralPath $full) {
        $item = Get-Item -LiteralPath $full -Force
        if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Refusing to recurse through reparse point: $full"
        }
        Remove-Item -LiteralPath $full -Recurse -Force
    }
}

function Get-BytesSha256 {
    param([AllowNull()][AllowEmptyCollection()][byte[]]$Bytes)
    if ($null -eq $Bytes) {
        $Bytes = [byte[]]::new(0)
    }
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $hash = $sha.ComputeHash($Bytes)
        return [System.Convert]::ToHexString($hash).ToLowerInvariant()
    } finally {
        $sha.Dispose()
    }
}

function Decode-Utf8Lossy {
    param([AllowNull()][AllowEmptyCollection()][byte[]]$Bytes)
    if ($null -eq $Bytes) {
        $Bytes = [byte[]]::new(0)
    }
    $encoding = [System.Text.UTF8Encoding]::new($false, $false)
    return $encoding.GetString($Bytes)
}

function Write-JsonFile {
    param(
        [Parameter(Mandatory = $true)]$Value,
        [Parameter(Mandatory = $true)][string]$Path
    )
    $json = (ConvertTo-Json -InputObject $Value -Depth 32).Replace("`r`n", "`n").Replace("`r", "`n")
    [System.IO.File]::WriteAllText($Path, $json + "`n", [System.Text.UTF8Encoding]::new($false))
}

function Get-GoCandidateVersion {
    param([Parameter(Mandatory = $true)][string]$Path)
    $oldToolchain = $env:GOTOOLCHAIN
    $oldProxy = $env:GOPROXY
    try {
        $env:GOTOOLCHAIN = 'local'
        $env:GOPROXY = 'off'
        return (& $Path env GOVERSION 2>$null | Select-Object -First 1)
    } finally {
        $env:GOTOOLCHAIN = $oldToolchain
        $env:GOPROXY = $oldProxy
    }
}

function Test-Go127Version {
    param([string]$Version)
    if ($Version -match '^go(\d+)\.(\d+)') {
        $major = [int]$Matches[1]
        $minor = [int]$Matches[2]
        return $major -gt 1 -or ($major -eq 1 -and $minor -ge 27)
    }
    return $false
}

function Get-Go127 {
    param([string]$Explicit = '')

    $requested = if ($Explicit) { $Explicit } else { $env:ORACLE_GO }
    if ($requested) {
        $resolved = Resolve-UserPath $requested
        if (-not (Test-Path -LiteralPath $resolved -PathType Leaf)) {
            throw "Requested Go executable not found: $resolved"
        }
        $version = Get-GoCandidateVersion $resolved
        if (-not (Test-Go127Version $version)) {
            throw "Requested Go toolchain $resolved reports '$version'; Go 1.27+ is required"
        }
        return [pscustomobject]@{ Path = $resolved; Version = $version }
    }

    $candidates = [System.Collections.Generic.List[string]]::new()

    $pathGo = Get-Command go -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($pathGo) {
        [void]$candidates.Add($pathGo.Source)
    }

    $gopath = if ($env:GOPATH) { $env:GOPATH } else { Join-Path $env:USERPROFILE 'go' }
    $goBinary = if ($env:OS -eq 'Windows_NT') { 'go.exe' } else { 'go' }
    $toolchainRoot = Join-Path $gopath 'pkg/mod/golang.org'
    if (Test-Path -LiteralPath $toolchainRoot) {
        $toolchains = Get-ChildItem -LiteralPath $toolchainRoot -Directory |
            Where-Object { $_.Name -like 'toolchain@v0.0.1-go1.*' } |
            Sort-Object -Property Name -Descending
        foreach ($toolchain in $toolchains) {
            $candidate = Join-Path $toolchain.FullName (Join-Path 'bin' $goBinary)
            if (Test-Path -LiteralPath $candidate) {
                [void]$candidates.Add($candidate)
            }
        }
    }

    $rejected = [System.Collections.Generic.List[string]]::new()
    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($candidate in $candidates) {
        $full = [System.IO.Path]::GetFullPath($candidate)
        if (-not $seen.Add($full)) {
            continue
        }
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
            [void]$rejected.Add("$full (missing)")
            continue
        }
        $version = Get-GoCandidateVersion $full
        if (Test-Go127Version $version) {
            return [pscustomobject]@{ Path = $full; Version = $version }
        }
        [void]$rejected.Add("$full ($version)")
    }

    $detail = if ($rejected.Count -gt 0) { $rejected -join '; ' } else { 'no candidates found' }
    throw "Go 1.27+ is required; refusing to use an older reference toolchain. Candidates: $detail. Set ORACLE_GO or pass -Go."
}

function Invoke-CapturedProcess {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [AllowEmptyCollection()][string[]]$ArgumentList = @(),
        [Parameter(Mandatory = $true)][string]$WorkingDirectory,
        [int]$TimeoutSeconds = 60
    )
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Executable not found: $Path"
    }
    if (-not (Test-Path -LiteralPath $WorkingDirectory -PathType Container)) {
        throw "Working directory not found: $WorkingDirectory"
    }

    $info = [System.Diagnostics.ProcessStartInfo]::new()
    $info.FileName = $Path
    $info.WorkingDirectory = $WorkingDirectory
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($argument in $ArgumentList) {
        [void]$info.ArgumentList.Add([string]$argument)
    }
    [void]$info.Environment.Remove('FORCE_COLOR')
    $info.Environment['NO_COLOR'] = '1'

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $info
    $stdout = [System.IO.MemoryStream]::new()
    $stderr = [System.IO.MemoryStream]::new()
    try {
        if (-not $process.Start()) {
            throw "Failed to start $Path"
        }
        $stdoutTask = $process.StandardOutput.BaseStream.CopyToAsync($stdout)
        $stderrTask = $process.StandardError.BaseStream.CopyToAsync($stderr)
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            try {
                $process.Kill($true)
            } catch {
                try { $process.Kill() } catch { }
            }
            throw "Process timed out after $TimeoutSeconds seconds: $Path"
        }
        $process.WaitForExit()
        $null = $stdoutTask.GetAwaiter().GetResult()
        $null = $stderrTask.GetAwaiter().GetResult()
        $stdoutBytes = $stdout.ToArray()
        $stderrBytes = $stderr.ToArray()
        return [pscustomobject]@{
            ExitCode    = $process.ExitCode
            StdoutBytes = $stdoutBytes
            StderrBytes = $stderrBytes
            Stdout      = Decode-Utf8Lossy $stdoutBytes
            Stderr      = Decode-Utf8Lossy $stderrBytes
        }
    } finally {
        $stdout.Dispose()
        $stderr.Dispose()
        $process.Dispose()
    }
}
