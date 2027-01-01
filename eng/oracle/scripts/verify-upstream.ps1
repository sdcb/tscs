# Apache-2.0 modifications: original lock verification script for the Go oracle.
[CmdletBinding()]
param(
    [string]$Upstream = '',
    [string]$LockFile = '',
    [switch]$Quiet
)

. (Join-Path $PSScriptRoot 'common.ps1')

$oracleRoot = Get-OracleRoot
if (-not $Upstream) { $Upstream = Get-DefaultUpstream }
if (-not $LockFile) { $LockFile = Join-Path $oracleRoot 'lock/upstream-lock.json' }

$upstreamPath = Resolve-UserPath $Upstream
$lockPath = Resolve-UserPath $LockFile
if (-not (Test-Path -LiteralPath $upstreamPath -PathType Container)) {
    throw "Locked upstream directory not found: $upstreamPath"
}
$lock = Get-Content -LiteralPath $lockPath -Raw | ConvertFrom-Json
if ($lock.schemaVersion -ne 1) {
    throw "Unsupported lock schema: $($lock.schemaVersion)"
}

$scope = $lock.scope
if ($null -eq $scope) {
    throw 'Lock is missing the required scope definition'
}
$includeRootFiles = [string[]]@($scope.includeRootFiles)
$includeDirectories = [string[]]@($scope.includeDirectories)
$excludeDirectoryNames = [string[]]@($scope.excludeDirectoryNames)
$excludeFileNames = [string[]]@($scope.excludeFileNames)
$excludeFileExtensions = [string[]]@($scope.excludeFileExtensions)
if ($includeRootFiles.Count -eq 0 -or $includeDirectories.Count -eq 0) {
    throw 'Lock scope must define root files and include directories'
}
if ($excludeDirectoryNames.Count -eq 0 -or $excludeFileNames.Count -eq 0 -or $excludeFileExtensions.Count -eq 0) {
    throw 'Lock scope must define directory, file-name, and extension exclusions'
}

function New-ScopeNameSet {
    param([string[]]$Names, [string]$Label)
    $set = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($name in $Names) {
        if ([string]::IsNullOrWhiteSpace($name) -or $name.Contains('/') -or $name.Contains('\')) {
            throw "Invalid $Label entry in lock scope: '$name'"
        }
        if (-not $set.Add($name)) {
            throw "Duplicate $Label entry in lock scope: '$name'"
        }
    }
    return $set
}

$rootFileSet = New-ScopeNameSet -Names $includeRootFiles -Label 'root file'
$includeDirectorySet = New-ScopeNameSet -Names $includeDirectories -Label 'include directory'
$excludeDirectorySet = New-ScopeNameSet -Names $excludeDirectoryNames -Label 'exclude directory'
$excludeFileNameSet = New-ScopeNameSet -Names $excludeFileNames -Label 'exclude file name'
foreach ($extension in $excludeFileExtensions) {
    if ([string]::IsNullOrWhiteSpace($extension) -or -not $extension.StartsWith('.')) {
        throw "Invalid exclude extension in lock scope: '$extension'"
    }
}

foreach ($rootFile in $includeRootFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $upstreamPath $rootFile) -PathType Leaf)) {
        throw "Required locked root file is missing: $rootFile"
    }
}

$files = [System.IO.Directory]::GetFiles($upstreamPath, '*', [System.IO.SearchOption]::AllDirectories)
$selectedPaths = [System.Collections.Generic.List[string]]::new()
foreach ($file in $files) {
    $relative = [System.IO.Path]::GetRelativePath($upstreamPath, $file).Replace('\', '/')
    $segments = $relative.Split('/')
    $fileName = $segments[$segments.Length - 1]

    if ($segments.Length -eq 1) {
        if (-not $rootFileSet.Contains($fileName)) {
            continue
        }
    } else {
        if (-not $includeDirectorySet.Contains($segments[0])) {
            continue
        }
        $excludedDirectory = $false
        for ($index = 0; $index -lt ($segments.Length - 1); $index++) {
            if ($excludeDirectorySet.Contains($segments[$index])) {
                $excludedDirectory = $true
                break
            }
        }
        if ($excludedDirectory) {
            continue
        }
    }

    if ($excludeFileNameSet.Contains($fileName)) {
        continue
    }
    $excludedExtension = $false
    foreach ($extension in $excludeFileExtensions) {
        if ($fileName.EndsWith($extension, [System.StringComparison]::OrdinalIgnoreCase)) {
            $excludedExtension = $true
            break
        }
    }
    if ($excludedExtension) {
        continue
    }
    $selectedPaths.Add($relative)
}

$relativePaths = $selectedPaths.ToArray()
[System.Array]::Sort($relativePaths, [System.StringComparer]::Ordinal)

$sha = [System.Security.Cryptography.SHA256]::Create()
$manifest = [System.Text.StringBuilder]::new()
$hashes = @{}
$byteLength = [long]0
try {
    foreach ($relative in $relativePaths) {
        $full = Join-Path $upstreamPath $relative
        $bytes = [System.IO.File]::ReadAllBytes($full)
        $byteLength += $bytes.Length
        $fileHash = [System.Convert]::ToHexString($sha.ComputeHash($bytes)).ToLowerInvariant()
        $hashes[$relative] = $fileHash
        [void]$manifest.Append($fileHash).Append('  ').Append($relative).Append("`n")
    }
    $treeHash = [System.Convert]::ToHexString(
        $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($manifest.ToString()))
    ).ToLowerInvariant()
} finally {
    $sha.Dispose()
}

if ($relativePaths.Length -ne [int]$lock.tree.fileCount) {
    throw "Upstream file count mismatch: expected $($lock.tree.fileCount), got $($relativePaths.Length)"
}
if ($byteLength -ne [long]$lock.tree.byteLength) {
    throw "Upstream byte length mismatch: expected $($lock.tree.byteLength), got $byteLength"
}
if ($treeHash -ne [string]$lock.tree.sha256) {
    throw "Upstream tree digest mismatch: expected $($lock.tree.sha256), got $treeHash"
}
foreach ($property in $lock.criticalFiles.PSObject.Properties) {
    $relative = $property.Name
    $expected = [string]$property.Value
    if (-not $hashes.ContainsKey($relative)) {
        throw "Locked critical file is missing: $relative"
    }
    if ($hashes[$relative] -ne $expected) {
        throw "Critical file digest mismatch for $relative"
    }
}

if (-not $Quiet) {
    Write-Output "Verified $($lock.source.repository) $($lock.source.tag) @ $($lock.source.commit)"
    Write-Output "  scopedFiles=$($relativePaths.Length) bytes=$byteLength tree=$treeHash"
    Write-Output "  checkoutFiles=$($files.Length) excludedOrOutsideScope=$($files.Length - $relativePaths.Length)"
}
