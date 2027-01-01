#requires -Version 7.0
<#
.SYNOPSIS
Discovers and runs the repository's offline verification programs.

.DESCRIPTION
Every *.csproj under eng/verify is discovered automatically. Current verifier
directories use convention profiles; future directories are inferred from their
project and source files, or can provide a verify.json manifest. Unknown projects
are attempted rather than rejected. Use -Aot to also publish and run capable
verifiers with NativeAOT. Build logs are shown only when a step fails.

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
$verifyRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot 'eng/verify'))
$isWindowsOs = [Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
    [Runtime.InteropServices.OSPlatform]::Windows)
$pathComparer = if ($isWindowsOs) {
    [StringComparer]::OrdinalIgnoreCase
}
else {
    [StringComparer]::Ordinal
}

# Convention registrations for the verifier directories currently in mainline.
# New directories do not need an entry here: discovery infers their requirements
# and runs them by default. A directory can also override any field with verify.json.
$projectProfiles = @{
    accessors = @{
        SupportsAot = $true
    }
    astdiagnostics = @{
        NeedsUpstream = $true
        UpstreamMode = 'internal'
        UpstreamFiles = @(
            '../go.mod',
            '../go.sum',
            'ast/diagnostic.go',
            'ast/diagnostic_test.go',
            'diagnostics/diagnostics.go'
        )
        NeedsGo = $true
        SupportsAot = $false
    }
    astkinds = @{
        NeedsUpstream = $true
        UpstreamMode = 'ast'
        UpstreamFiles = @('ast/ast_generated.go', 'ast/flow.go', 'ast/kind_generated.go', 'ast/utilities.go')
        NeedsGo = $true
        SupportsAot = $true
    }
    astnodes = @{
        NeedsUpstream = $true
        UpstreamMode = 'ast'
        UpstreamFiles = @('ast/ast.go', 'ast/ast_generated.go')
        SupportsAot = $true
    }
    binary = @{
        NeedsUpstream = $true
        UpstreamMode = 'internal'
        UpstreamFiles = @(
            '../go.mod',
            'ast/kind_generated.go',
            'core/scriptkind.go',
            'parser/parser.go',
            'parser/utilities.go'
        )
        NeedsGo = $true
        SupportsAot = $false
    }
    bindings = @{
        NeedsUpstream = $true
        UpstreamMode = 'internal'
        UpstreamFiles = @('../go.mod', 'parser/parser.go')
        NeedsGo = $true
        SupportsAot = $false
    }
    bundled = @{
        NeedsUpstream = $true
        UpstreamMode = 'bundled'
        UpstreamFiles = @('bundled/CopyrightNotice.txt')
        UpstreamDirectories = @('bundled/libs')
        SupportsAot = $true
    }
    clioptions = @{
        SupportsAot = $true
    }
    collections = @{
        SupportsAot = $true
    }
    comments = @{
        NeedsUpstream = $true
        UpstreamMode = 'internal'
        UpstreamFiles = @(
            'ast/ast.go',
            'ast/kind_stringer_generated.go',
            'core/text.go',
            'scanner/scanner.go',
            'stringutil/util.go'
        )
        NeedsGo = $true
        SupportsAot = $false
    }
    core = @{
        SupportsAot = $false
    }
    diagnostics = @{
        SupportsAot = $true
    }
    exprast = @{
        NeedsUpstream = $true
        UpstreamMode = 'internal'
        UpstreamFiles = @(
            '../go.mod',
            'ast/ast.go',
            'ast/kind_generated.go',
            'ast/precedence.go',
            'ast/utilities.go'
        )
        NeedsGo = $true
        SupportsAot = $true
    }
    flow = @{
        NeedsUpstream = $true
        UpstreamMode = 'ast'
        UpstreamFiles = @('ast/ast.go', 'ast/flow.go', 'ast/kind_generated.go')
        NeedsGo = $true
        SupportsAot = $true
    }
    jsnum = @{
        NeedsGo = $true
        NeedsNode = $true
        SupportsAot = $false
    }
    modifiers = @{
        NeedsUpstream = $true
        UpstreamMode = 'internal'
        UpstreamFiles = @(
            'ast/ast_generated.go',
            'ast/kind_generated.go',
            'ast/modifierflags.go',
            'ast/utilities.go',
            'core/text.go',
            'parser/parser.go',
            'parser/utilities.go'
        )
        NeedsGo = $true
        SupportsAot = $true
    }
    options = @{
        NeedsUpstream = $true
        UpstreamMode = 'internal'
        UpstreamFiles = @('diagnostics/diagnostics_generated.go', 'tsoptions/declarations_generated.go')
        NeedsRepo = $true
        SupportsAot = $true
    }
    osvfs = @{
        SupportsAot = $true
    }
    parser = @{
        NeedsUpstream = $true
        UpstreamMode = 'internal'
        UpstreamFiles = @(
            'ast/ast_generated.go',
            'ast/kind_generated.go',
            'ast/nodeflags.go',
            'core/languagevariant.go',
            'core/scriptkind.go',
            'parser/parser.go',
            'parser/utilities.go'
        )
        NeedsGo = $true
        SupportsAot = $true
    }
    paths = @{
        NeedsUpstream = $true
        UpstreamMode = 'tsc'
        UpstreamFiles = @('../go.mod')
        UpstreamDirectories = @('tspath', 'stringutil')
        NeedsGo = $true
        SupportsAot = $false
    }
    positionmap = @{
        NeedsUpstream = $true
        UpstreamMode = 'internal'
        UpstreamFiles = @('ast/positionmap.go', 'ast/positionmap_test.go', 'stringutil/util.go')
        NeedsGo = $true
        SupportsAot = $true
    }
    precedence = @{
        NeedsUpstream = $true
        UpstreamMode = 'ast'
        UpstreamFiles = @('ast/kind_generated.go', 'ast/precedence.go', 'parser/parser.go')
        NeedsGo = $true
        SupportsAot = $true
    }
    regexp = @{
        NeedsUpstream = $true
        UpstreamMode = 'scanner'
        UpstreamFiles = @(
            'ast/kind_generated.go',
            'ast/tokenflags.go',
            'collections/set.go',
            'core/options_generated.go',
            'core/scripttarget_stringer_generated.go',
            'diagnostics/diagnostics_generated.go',
            'scanner/regexp.go',
            'scanner/scanner.go',
            'scanner/unicodeproperties.go',
            'stringutil/identifier.go',
            'stringutil/identifier_parts_generated.go',
            'stringutil/util.go'
        )
        NeedsGo = $true
        SupportsAot = $true
    }
    rescan = @{
        NeedsUpstream = $true
        UpstreamMode = 'internal'
        UpstreamFiles = @('../go.mod', 'ast/ast.go', 'core/core.go', 'scanner/regexp.go', 'scanner/scanner.go')
        NeedsRepo = $true
        NeedsGo = $true
        SupportsAot = $false
    }
    scanner = @{
        SupportsAot = $true
    }
    sourcefile = @{
        NeedsUpstream = $true
        UpstreamMode = 'internal'
        UpstreamFiles = @('ast/parseoptions.go')
        NeedsGo = $true
        SupportsAot = $true
    }
    sourcemap = @{
        SupportsAot = $true
    }
    spanmap = @{
        SupportsAot = $true
    }
    stringutil = @{
        NeedsUpstream = $true
        UpstreamMode = 'tsc'
        UpstreamFiles = @(
            'stringutil/compare.go',
            'stringutil/generate.go',
            'stringutil/identifier.go',
            'stringutil/identifier_parts_generated.go',
            'stringutil/js_case.go',
            'stringutil/js_case_generated.go',
            'stringutil/util.go'
        )
        NeedsGo = $true
        SupportsAot = $true
    }
    symbol = @{
        SupportsAot = $true
    }
    tokenutils = @{
        NeedsUpstream = $true
        UpstreamMode = 'ast'
        UpstreamFiles = @('ast/kind_generated.go', 'ast/modifierflags.go', 'ast/utilities.go')
        NeedsGo = $true
        SupportsAot = $true
    }
    variables = @{
        NeedsUpstream = $true
        UpstreamMode = 'internal'
        UpstreamFiles = @(
            '../go.mod',
            'ast/ast_generated.go',
            'ast/kind_generated.go',
            'core/scriptkind.go',
            'parser/parser.go'
        )
        NeedsGo = $true
        SupportsAot = $false
    }
    vfs = @{
        SupportsAot = $true
    }
}

function Get-RequirementText {
    param([Parameter(Mandatory)] [object]$Project)

    $requirements = [Collections.Generic.List[string]]::new()
    $requirements.Add('dotnet')
    if ($Project.NeedsUpstream) {
        $requirements.Add("upstream($($Project.UpstreamMode))")
    }
    if ($Project.NeedsGo) {
        $requirements.Add('go')
    }
    if ($Project.NeedsNode) {
        $requirements.Add('node')
    }
    foreach ($commandName in $Project.Commands) {
        if ($requirements -notcontains $commandName) {
            $requirements.Add($commandName)
        }
    }
    return $requirements -join ', '
}

function Apply-ProjectOverrides {
    param(
        [Parameter(Mandatory)] [object]$Project,
        [Parameter(Mandatory)] [hashtable]$Overrides
    )

    foreach ($key in $Overrides.Keys) {
        $property = $Project.PSObject.Properties[[string]$key]
        if ($null -eq $property) {
            throw "Internal error: project '$($Project.Name)' has no property '$key'."
        }
        $property.Value = $Overrides[$key]
    }
}

function Get-JsonSetting {
    param(
        [Parameter(Mandatory)] [string]$JsonText,
        [Parameter(Mandatory)] [string]$Pattern
    )

    $match = [regex]::Match($JsonText, $Pattern, [Text.RegularExpressions.RegexOptions]::IgnoreCase)
    if (-not $match.Success) {
        return $null
    }
    return $match.Groups[1].Value.Trim()
}

function Get-InferredProjectOverrides {
    param(
        [Parameter(Mandatory)] [string]$ProjectDirectory,
        [Parameter(Mandatory)] [string]$ProjectFile
    )

    $projectText = [IO.File]::ReadAllText($ProjectFile)
    $sourceBuilder = [Text.StringBuilder]::new()
    foreach ($sourceFile in [IO.Directory]::EnumerateFiles(
            $ProjectDirectory,
            '*.cs',
            [IO.SearchOption]::AllDirectories)) {
        $relative = [IO.Path]::GetRelativePath($ProjectDirectory, $sourceFile)
        if ($relative -match '(^|[\\/])(bin|obj|\.scratch)([\\/]|$)') {
            continue
        }
        [void]$sourceBuilder.AppendLine([IO.File]::ReadAllText($sourceFile))
    }
    $sourceText = $sourceBuilder.ToString()

    $needsGo = [regex]::IsMatch(
        $sourceText,
        '(?im)(?:FileName\s*=\s*|ProcessStartInfo\s*\(\s*|(?:RunProcess(?:Async)?|ProcessRunner\.RunAsync)\s*\(\s*|\$fileName\s*=\s*)"go"')
    $needsNode = [regex]::IsMatch(
        $sourceText,
        '(?im)(?:FileName\s*=\s*|ProcessStartInfo\s*\(\s*|(?:RunProcess(?:Async)?|ProcessRunner\.RunAsync)\s*\(\s*|\$fileName\s*=\s*)"node"')
    $needsUpstream = [regex]::IsMatch($sourceText, '(?i)--upstream|UPSTREAM_TSC_ROOT')
    $needsRepo = [regex]::IsMatch($sourceText, '(?i)--repo\b')

    $upstreamMode = $null
    if ($needsUpstream) {
        if ([regex]::IsMatch($sourceText, '(?i)--upstream\s*<[^>]*scanner')) {
            $upstreamMode = 'scanner'
        }
        elseif ([regex]::IsMatch($sourceText, '(?i)--upstream\s*<[^>]*ast')) {
            $upstreamMode = 'ast'
        }
        elseif ([regex]::IsMatch($sourceText, '(?i)--upstream\s*<[^>]*bundled')) {
            $upstreamMode = 'bundled'
        }
        elseif ([regex]::IsMatch($sourceText, '(?i)UPSTREAM_TSC_ROOT|--upstream\s*<\s*tsc(?:-root)?\s*>')) {
            $upstreamMode = 'tsc'
        }
        else {
            $upstreamMode = 'internal'
        }
    }

    $assemblyName = Get-JsonSetting -JsonText $projectText `
        -Pattern '<AssemblyName>\s*([^<]+?)\s*</AssemblyName>'
    if ([string]::IsNullOrWhiteSpace($assemblyName)) {
        $assemblyName = [IO.Path]::GetFileNameWithoutExtension($ProjectFile)
    }
    $aotMarked = [regex]::IsMatch(
        $projectText,
        '<(?:IsAotCompatible|PublishAot)>\s*true\s*</(?:IsAotCompatible|PublishAot)>',
        [Text.RegularExpressions.RegexOptions]::IgnoreCase)

    return @{
        AssemblyName = $assemblyName
        NeedsUpstream = $needsUpstream
        UpstreamMode = $upstreamMode
        NeedsRepo = $needsRepo
        NeedsGo = $needsGo
        NeedsNode = $needsNode
        AddUpstreamArgument = $needsUpstream
        AddRepoArgument = $needsRepo
        SupportsAot = if ($aotMarked) { $true } else { $null }
    }
}

function ConvertTo-ManifestStringList {
    param(
        [AllowNull()] [object]$Value,
        [Parameter(Mandatory)] [string]$FieldName,
        [Parameter(Mandatory)] [string]$ManifestPath
    )

    if ($null -eq $Value) {
        return @()
    }
    if ($Value -is [string] -or $Value -isnot [Collections.IList]) {
        throw "Manifest field '$FieldName' must be an array of strings: $ManifestPath"
    }
    $items = [Collections.Generic.List[string]]::new()
    foreach ($item in $Value) {
        if ($item -isnot [string] -or [string]::IsNullOrWhiteSpace($item)) {
            throw "Manifest field '$FieldName' contains a non-string or empty value: $ManifestPath"
        }
        $items.Add($item)
    }
    return @($items.ToArray())
}

function Get-ProjectManifestPath {
    param([Parameter(Mandatory)] [string]$ProjectDirectory)

    $paths = @(
        (Join-Path $ProjectDirectory 'verify.json'),
        (Join-Path $ProjectDirectory '.verify.json')
    ) | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf }
    $pathArray = @($paths)
    if ($pathArray.Count -gt 1) {
        throw "Multiple verifier manifests found in '$ProjectDirectory'; keep only verify.json or .verify.json."
    }
    if ($pathArray.Count -eq 1) {
        return $pathArray[0]
    }
    return $null
}

function Read-ProjectManifest {
    param(
        [Parameter(Mandatory)] [object]$Project,
        [Parameter(Mandatory)] [string]$ManifestPath
    )

    try {
        $manifest = [IO.File]::ReadAllText($ManifestPath) | ConvertFrom-Json -Depth 10
    }
    catch {
        throw "Invalid verifier manifest JSON '$ManifestPath': $($_.Exception.Message)"
    }
    if ($null -eq $manifest -or $manifest -isnot [pscustomobject]) {
        throw "Verifier manifest must contain a JSON object: $ManifestPath"
    }

    $allowedFields = @(
        'assemblyName', 'needsUpstream', 'upstreamMode', 'upstreamFiles', 'upstreamDirectories',
        'needsRepo', 'needsGo', 'needsNode', 'commands', 'arguments',
        'addUpstreamArgument', 'addRepoArgument', 'supportsAot'
    )
    foreach ($property in $manifest.PSObject.Properties) {
        if ($allowedFields -notcontains $property.Name) {
            throw "Unknown verifier manifest field '$($property.Name)': $ManifestPath"
        }
    }

    $booleanFields = @(
        'needsUpstream', 'needsRepo', 'needsGo', 'needsNode',
        'addUpstreamArgument', 'addRepoArgument', 'supportsAot'
    )
    foreach ($fieldName in $booleanFields) {
        $property = $manifest.PSObject.Properties[$fieldName]
        if ($null -eq $property) {
            continue
        }
        if ($property.Value -isnot [bool]) {
            throw "Manifest field '$fieldName' must be a boolean: $ManifestPath"
        }
        $propertyName = (Get-Culture).TextInfo.ToTitleCase($fieldName.Substring(0, 1)) + $fieldName.Substring(1)
        $Project.$propertyName = $property.Value
    }

    $assemblyProperty = $manifest.PSObject.Properties['assemblyName']
    if ($null -ne $assemblyProperty) {
        if ($assemblyProperty.Value -isnot [string] -or [string]::IsNullOrWhiteSpace($assemblyProperty.Value)) {
            throw "Manifest field 'assemblyName' must be a non-empty string: $ManifestPath"
        }
        $Project.AssemblyName = $assemblyProperty.Value
    }

    $modeProperty = $manifest.PSObject.Properties['upstreamMode']
    $modeSpecified = $null -ne $modeProperty
    $needsUpstreamSpecified = $null -ne $manifest.PSObject.Properties['needsUpstream']
    if ($modeSpecified) {
        if ($modeProperty.Value -isnot [string]) {
            throw "Manifest field 'upstreamMode' must be a string: $ManifestPath"
        }
        $mode = $modeProperty.Value.Trim().ToLowerInvariant()
        if ($mode -in @('', 'none')) {
            $Project.NeedsUpstream = $false
            $Project.UpstreamMode = $null
        }
        elseif ($mode -in @('internal', 'ast', 'scanner', 'bundled', 'tsc')) {
            $Project.NeedsUpstream = $true
            $Project.UpstreamMode = $mode
        }
        else {
            throw "Manifest field 'upstreamMode' must be internal, ast, scanner, bundled, tsc, or none: $ManifestPath"
        }
    }
    if ($needsUpstreamSpecified -and $modeSpecified) {
        $modeIsNone = $null -eq $Project.UpstreamMode
        if (($Project.NeedsUpstream -and $modeIsNone) -or (-not $Project.NeedsUpstream -and -not $modeIsNone)) {
            throw "Manifest fields 'needsUpstream' and 'upstreamMode' disagree: $ManifestPath"
        }
    }
    if ($Project.NeedsUpstream -and [string]::IsNullOrEmpty($Project.UpstreamMode)) {
        $Project.UpstreamMode = 'internal'
    }
    if (-not $Project.NeedsUpstream) {
        $Project.UpstreamMode = $null
    }

    foreach ($arrayField in @('upstreamFiles', 'upstreamDirectories', 'commands', 'arguments')) {
        $property = $manifest.PSObject.Properties[$arrayField]
        if ($null -eq $property) {
            continue
        }
        $values = @(ConvertTo-ManifestStringList -Value $property.Value `
                -FieldName $arrayField -ManifestPath $ManifestPath)
        $projectProperty = (Get-Culture).TextInfo.ToTitleCase($arrayField.Substring(0, 1)) + $arrayField.Substring(1)
        $Project.$projectProperty = $values
    }

    $Project.SourceKind = 'manifest'
    $Project.ManifestPath = $ManifestPath
}

function New-DiscoveredProject {
    param(
        [Parameter(Mandatory)] [string]$Name,
        [Parameter(Mandatory)] [string]$ProjectPath,
        [Parameter(Mandatory)] [string]$ProjectFile
    )

    $projectDirectory = [IO.Path]::GetDirectoryName($ProjectFile)
    $projectText = [IO.File]::ReadAllText($ProjectFile)
    $assemblyName = Get-JsonSetting -JsonText $projectText `
        -Pattern '<AssemblyName>\s*([^<]+?)\s*</AssemblyName>'
    if ([string]::IsNullOrWhiteSpace($assemblyName)) {
        $assemblyName = [IO.Path]::GetFileNameWithoutExtension($ProjectFile)
    }
    $project = [pscustomobject]@{
        Name = $Name
        ProjectPath = $ProjectPath
        ProjectFile = $ProjectFile
        ProjectDirectory = $projectDirectory
        AssemblyName = $assemblyName
        SourceKind = 'auto'
        ManifestPath = $null
        NeedsUpstream = $false
        UpstreamMode = $null
        UpstreamFiles = @()
        UpstreamDirectories = @()
        NeedsRepo = $false
        NeedsGo = $false
        NeedsNode = $false
        Commands = @()
        Arguments = @()
        AddUpstreamArgument = $true
        AddRepoArgument = $true
        SupportsAot = $null
        PreflightError = $null
    }

    if ($projectProfiles.ContainsKey($Name)) {
        Apply-ProjectOverrides -Project $project -Overrides $projectProfiles[$Name]
        $project.SourceKind = 'profile'
    }
    else {
        $inferred = Get-InferredProjectOverrides -ProjectDirectory $projectDirectory -ProjectFile $ProjectFile
        Apply-ProjectOverrides -Project $project -Overrides $inferred
    }

    $manifestPath = Get-ProjectManifestPath -ProjectDirectory $projectDirectory
    if ($null -ne $manifestPath) {
        Read-ProjectManifest -Project $project -ManifestPath $manifestPath
    }

    if ([string]::IsNullOrWhiteSpace($project.AssemblyName)) {
        $project.AssemblyName = [IO.Path]::GetFileNameWithoutExtension($ProjectFile)
    }
    if ($project.NeedsUpstream -and [string]::IsNullOrEmpty($project.UpstreamMode)) {
        $project.UpstreamMode = 'internal'
    }
    return $project
}

function Get-DiscoveredProjects {
    param([Parameter(Mandatory)] [string]$SearchRoot)

    $files = [Collections.Generic.List[string]]::new()
    foreach ($filePath in [IO.Directory]::EnumerateFiles(
            $SearchRoot,
            '*.csproj',
            [IO.SearchOption]::AllDirectories)) {
        if ([IO.Path]::GetExtension($filePath) -ine '.csproj') {
            continue
        }
        $relative = [IO.Path]::GetRelativePath($SearchRoot, $filePath)
        if ($relative -match '(^|[\\/])(bin|obj|\.scratch)([\\/]|$)') {
            continue
        }
        $files.Add([IO.Path]::GetFullPath($filePath))
    }

    $directoryCounts = [Collections.Generic.Dictionary[string, int]]::new($pathComparer)
    foreach ($filePath in $files) {
        $directory = [IO.Path]::GetDirectoryName($filePath)
        if ($directoryCounts.ContainsKey($directory)) {
            $directoryCounts[$directory]++
        }
        else {
            $directoryCounts[$directory] = 1
        }
    }

    $projects = [Collections.Generic.List[object]]::new()
    $names = [Collections.Generic.HashSet[string]]::new($pathComparer)
    foreach ($filePath in ($files | Sort-Object)) {
        $relativeFile = [IO.Path]::GetRelativePath($SearchRoot, $filePath).Replace('\', '/')
        $segments = @($relativeFile -split '/')
        $directory = [IO.Path]::GetDirectoryName($filePath)
        if ($segments.Length -le 1) {
            $name = [IO.Path]::GetFileNameWithoutExtension($filePath)
        }
        elseif ($directoryCounts[$directory] -gt 1) {
            $name = ($relativeFile -replace '\.csproj$', '')
        }
        else {
            $name = ($segments[0..($segments.Length - 2)] -join '/')
        }
        if (-not $names.Add($name)) {
            throw "Duplicate verifier name '$name' discovered under '$SearchRoot'."
        }
        $projects.Add((New-DiscoveredProject -Name $name `
                    -ProjectPath "eng/verify/$relativeFile" -ProjectFile $filePath))
    }
    $assemblyOwners = [Collections.Generic.Dictionary[string, string]]::new(
        [StringComparer]::OrdinalIgnoreCase)
    foreach ($project in $projects) {
        if ($assemblyOwners.ContainsKey($project.AssemblyName)) {
            $owner = $assemblyOwners[$project.AssemblyName]
            throw "Duplicate verifier AssemblyName '$($project.AssemblyName)' is used by both '$owner' and '$($project.Name)'. Each verifier must declare a unique AssemblyName matching its directory."
        }
        $assemblyOwners[$project.AssemblyName] = $project.Name
    }
    return @($projects | Sort-Object Name)
}

function Write-ProjectList {
    param([Parameter(Mandatory)] [object[]]$Projects)

    Write-Host ("{0,-14} {1,-42} {2,-4} {3,-8} {4}" -f 'NAME', 'REQUIREMENTS', 'AOT', 'SOURCE', 'PROJECT')
    foreach ($project in $Projects) {
        $aotText = if ($null -eq $project.SupportsAot) {
            'auto'
        }
        elseif ($project.SupportsAot) {
            'yes'
        }
        else {
            'no'
        }
        $row = "{0,-14} {1,-42} {2,-4} {3,-8} {4}" -f $project.Name,
            (Get-RequirementText -Project $project), $aotText, $project.SourceKind, $project.ProjectPath
        Write-Host $row
    }
    Write-Host "Discovered $($Projects.Count) verifier project(s)."
}

function Get-SelectionTokens {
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
    return @($tokens.ToArray())
}

function Resolve-Selection {
    param(
        [string[]]$Requested,
        [Parameter(Mandatory)] [object[]]$Projects
    )

    $tokens = @(Get-SelectionTokens -Requested $Requested)
    if ($tokens.Count -eq 0 -or @($tokens | Where-Object { $_ -ieq 'all' }).Count -gt 0) {
        return @($Projects)
    }

    $knownNames = @($Projects | ForEach-Object { $_.Name })
    $unknownNames = @($tokens |
            Where-Object { $candidate = $_; $knownNames -notcontains $candidate } |
            Select-Object -Unique)
    if ($unknownNames.Count -gt 0) {
        throw "Unknown verifier name(s): $($unknownNames -join ', '). Use -List to see discovered names."
    }
    return @($Projects | Where-Object {
            $project = $_
            @($tokens | Where-Object { $_ -ieq $project.Name }).Count -gt 0
        })
}

function Find-ApplicationCommand {
    param([Parameter(Mandatory)] [string]$CommandName)

    $command = Get-Command $CommandName -CommandType Application -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $command) {
        return $null
    }
    return $command.Source
}

function Get-RequiredCommand {
    param(
        [Parameter(Mandatory)] [string]$CommandName,
        [Parameter(Mandatory)] [string]$Reason
    )

    $source = Find-ApplicationCommand -CommandName $CommandName
    if ($null -eq $source) {
        throw "$Reason requires '$CommandName' on PATH."
    }
    return $source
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

function Invoke-CapturedProcess {
    param(
        [Parameter(Mandatory)] [string]$FilePath,
        [string[]]$Arguments = @(),
        [Parameter(Mandatory)] [string]$Label,
        [hashtable]$Environment = @{}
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
    foreach ($key in $Environment.Keys) {
        $startInfo.Environment[[string]$key] = [string]$Environment[$key]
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
    return [pscustomobject]@{
        StandardOutput = $standardOutput
        StandardError = $standardError
        ExitCode = $exitCode
    }
}

function Invoke-CheckedProcess {
    param(
        [Parameter(Mandatory)] [string]$FilePath,
        [string[]]$Arguments = @(),
        [Parameter(Mandatory)] [string]$Label,
        [switch]$RejectWarnings
    )

    $result = Invoke-CapturedProcess -FilePath $FilePath -Arguments $Arguments -Label $Label
    if ($result.ExitCode -ne 0) {
        Write-CapturedFailure -StandardOutput $result.StandardOutput -StandardError $result.StandardError
        throw "$Label failed with exit code $($result.ExitCode)."
    }
    if ($RejectWarnings) {
        $combinedOutput = "$($result.StandardOutput)`n$($result.StandardError)"
        $hasWarning = [regex]::IsMatch(
            $combinedOutput,
            '(?im)(?:^|\s)warning\s+(?:[A-Z]+)?\d+\s*:') -or
            [regex]::IsMatch($combinedOutput, '(?im)\b(?:IL|AOT)\d{4}\b')
        if ($hasWarning) {
            Write-CapturedFailure -StandardOutput $result.StandardOutput -StandardError $result.StandardError
            throw "$Label emitted warning diagnostics."
        }
    }
    return $result
}

function Get-GoPlatformName {
    if ($isWindowsOs) {
        $os = 'windows'
    }
    elseif ([Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
            [Runtime.InteropServices.OSPlatform]::Linux)) {
        $os = 'linux'
    }
    elseif ([Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
            [Runtime.InteropServices.OSPlatform]::OSX)) {
        $os = 'darwin'
    }
    else {
        throw 'Unsupported operating system for Go toolchain lookup.'
    }
    $architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture
    if ($architecture -eq [Runtime.InteropServices.Architecture]::X64) {
        $arch = 'amd64'
    }
    elseif ($architecture -eq [Runtime.InteropServices.Architecture]::Arm64) {
        $arch = 'arm64'
    }
    else {
        throw "Unsupported architecture for Go toolchain lookup: '$architecture'."
    }
    return "$os-$arch"
}

function Get-OfflineGoRuntime {
    param([AllowNull()] [string]$CommandPath)

    if ([string]::IsNullOrWhiteSpace($CommandPath)) {
        return [pscustomobject]@{ Path = $null; Error = "Verifier requires 'go' on PATH." }
    }
    $platform = Get-GoPlatformName
    $moduleCache = $null
    try {
        $cacheResult = Invoke-CapturedProcess -FilePath $CommandPath `
            -Arguments @('env', 'GOMODCACHE') -Label 'Go module cache lookup' `
            -Environment @{ GOTOOLCHAIN = 'local' }
        if ($cacheResult.ExitCode -eq 0) {
            $cacheLines = @($cacheResult.StandardOutput -split '\r?\n' |
                    ForEach-Object { $_.Trim() } |
                    Where-Object { $_.Length -gt 0 })
            if ($cacheLines.Count -gt 0) {
                $moduleCache = $cacheLines[-1]
            }
        }
    }
    catch {
        $moduleCache = $null
    }
    if ([string]::IsNullOrWhiteSpace($moduleCache) -and
        -not [string]::IsNullOrWhiteSpace($env:GOPATH)) {
        $moduleCache = Join-Path $env:GOPATH 'pkg/mod'
    }
    if (-not [string]::IsNullOrWhiteSpace($moduleCache)) {
        $executableName = if ($isWindowsOs) { 'go.exe' } else { 'go' }
        $cachedGo = Join-Path $moduleCache `
            "golang.org/toolchain@v0.0.1-go1.27.4.$platform/bin/$executableName"
        if (Test-Path -LiteralPath $cachedGo -PathType Leaf) {
            return [pscustomobject]@{ Path = $cachedGo; Error = $null }
        }
    }
    try {
        $versionResult = Invoke-CapturedProcess -FilePath $CommandPath `
            -Arguments @('version') -Label 'Go version lookup' `
            -Environment @{ GOTOOLCHAIN = 'local' }
        if ($versionResult.ExitCode -eq 0 -and
            $versionResult.StandardOutput -match '(?i)\bgo1\.27\.4\b') {
            return [pscustomobject]@{ Path = $CommandPath; Error = $null }
        }
    }
    catch {
        # Report the missing offline toolchain below.
    }
    return [pscustomobject]@{
        Path = $null
        Error = "Go 1.27.4 is required offline. Expected cached toolchain golang.org/toolchain@v0.0.1-go1.27.4.$platform under GOMODCACHE."
    }
}

function Test-UpstreamInternalCandidate {
    param([Parameter(Mandatory)] [string]$CandidateRoot)

    if (-not [IO.Directory]::Exists($CandidateRoot)) {
        return $false
    }
    foreach ($marker in @('ast', 'scanner', 'core', 'bundled')) {
        if ([IO.Directory]::Exists((Join-Path $CandidateRoot $marker))) {
            return $true
        }
    }
    return $false
}

function Find-UpstreamInternal {
    param([string]$RequestedRoot)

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
    if ($leaf -in @('ast', 'bundled', 'scanner', 'core', 'parser', 'stringutil')) {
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
        if (Test-UpstreamInternalCandidate -CandidateRoot $candidate) {
            return $candidate
        }
    }
    $defaultHint = if ($usingDefault) {
        'The default upstream root is .reference/TypeScript relative to the repository.'
    }
    else {
        'Pass -UpstreamRoot with a TypeScript root, tsc root, tsc/internal, or an internal subdirectory.'
    }
    throw "Unable to locate the upstream internal directory from '$candidateBase'. $defaultHint"
}

function Get-UpstreamArgumentPath {
    param(
        [Parameter(Mandatory)] [object]$Project,
        [Parameter(Mandatory)] [string]$UpstreamInternal
    )

    if ($Project.UpstreamMode -eq 'tsc') {
        return (Split-Path -Parent $UpstreamInternal)
    }
    if ($Project.UpstreamMode -eq 'internal' -or [string]::IsNullOrEmpty($Project.UpstreamMode)) {
        return $UpstreamInternal
    }
    return (Join-Path $UpstreamInternal $Project.UpstreamMode)
}

function Get-UpstreamValidationError {
    param(
        [Parameter(Mandatory)] [object]$Project,
        [Parameter(Mandatory)] [string]$UpstreamInternal
    )

    if (-not $Project.NeedsUpstream) {
        return $null
    }
    $missing = [Collections.Generic.List[string]]::new()
    foreach ($relativePath in $Project.UpstreamFiles) {
        if (-not [IO.File]::Exists((Join-Path $UpstreamInternal $relativePath))) {
            $missing.Add($relativePath)
        }
    }
    foreach ($relativePath in $Project.UpstreamDirectories) {
        if (-not [IO.Directory]::Exists((Join-Path $UpstreamInternal $relativePath))) {
            $missing.Add("$relativePath/")
        }
    }
    if ($Project.UpstreamMode -eq 'tsc') {
        $tscRoot = Split-Path -Parent $UpstreamInternal
        if (-not [IO.File]::Exists((Join-Path $tscRoot 'go.mod'))) {
            $missing.Add('tsc/go.mod')
        }
    }
    if ($missing.Count -eq 0) {
        return $null
    }
    return "missing upstream input(s) under '$UpstreamInternal': $($missing -join ', ')"
}

function Expand-VerifierArgument {
    param(
        [Parameter(Mandatory)] [string]$Value,
        [Parameter(Mandatory)] [object]$Project,
        [AllowNull()] [string]$UpstreamInternal
    )

    $upstreamArgument = if ($Project.NeedsUpstream -and $null -ne $UpstreamInternal) {
        Get-UpstreamArgumentPath -Project $Project -UpstreamInternal $UpstreamInternal
    }
    else {
        ''
    }
    $tscRoot = if ($Project.NeedsUpstream -and $null -ne $UpstreamInternal -and
        $Project.UpstreamMode -eq 'tsc') {
        Split-Path -Parent $UpstreamInternal
    }
    else {
        ''
    }
    $expanded = $Value
    $expanded = $expanded.Replace('{repo}', $repoRoot)
    $expanded = $expanded.Replace('{project}', $Project.ProjectDirectory)
    $expanded = $expanded.Replace('{projectFile}', $Project.ProjectFile)
    if ($null -ne $UpstreamInternal) {
        $expanded = $expanded.Replace('{internal}', $UpstreamInternal)
    }
    $expanded = $expanded.Replace('{upstream}', $upstreamArgument)
    $expanded = $expanded.Replace('{tsc}', $tscRoot)
    return $expanded
}

function Get-VerifierArguments {
    param(
        [Parameter(Mandatory)] [object]$Project,
        [AllowNull()] [string]$UpstreamInternal
    )

    $verifierArguments = [Collections.Generic.List[string]]::new()
    if ($Project.NeedsUpstream -and $Project.AddUpstreamArgument) {
        $verifierArguments.Add('--upstream')
        $verifierArguments.Add((Get-UpstreamArgumentPath -Project $Project `
                    -UpstreamInternal $UpstreamInternal))
    }
    if ($Project.NeedsRepo -and $Project.AddRepoArgument) {
        $verifierArguments.Add('--repo')
        $verifierArguments.Add($repoRoot)
    }
    foreach ($argument in $Project.Arguments) {
        $verifierArguments.Add((Expand-VerifierArgument -Value $argument `
                    -Project $Project -UpstreamInternal $UpstreamInternal))
    }
    return $verifierArguments.ToArray()
}

function Get-ResultLine {
    param([string]$Output)

    $lines = @($Output -split '\r?\n' |
            ForEach-Object { $_.Trim() } |
            Where-Object { $_.Length -gt 0 })
    if ($lines.Count -eq 0) {
        return ''
    }
    $summaryLines = @($lines |
            Where-Object { $_ -match '(?i)^ALL PASSED\b|\bverification passed\b' })
    if ($summaryLines.Count -gt 0) {
        return $summaryLines[-1]
    }
    $passLines = @($lines | Where-Object { $_ -match '(?i)^PASS(?:\s|:)' })
    if ($passLines.Count -gt 0) {
        return $passLines[-1]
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
    if ($isWindowsOs) {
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
    param(
        [Parameter(Mandatory)] [string]$DotnetPath,
        [string[]]$ToolPaths = @()
    )

    if (-not $isWindowsOs) {
        return
    }

    # NativeAOT's vcvarsall calls cmd's `where`; keep the lookup deterministic.
    $pathEntries = @(
        (Join-Path $env:SystemRoot 'System32'),
        $env:SystemRoot,
        (Split-Path -Parent $DotnetPath)
    )
    foreach ($toolPath in $ToolPaths) {
        if (-not [string]::IsNullOrWhiteSpace($toolPath)) {
            $pathEntries += (Split-Path -Parent $toolPath)
        }
    }
    $pathEntries += Join-Path $env:ProgramFiles 'Git/cmd'
    $pathEntries += $PSHOME

    $env:PATH = (@($pathEntries |
                Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path -LiteralPath $_) } |
                Select-Object -Unique) -join [IO.Path]::PathSeparator)
}

try {
    $discoveredProjects = @(Get-DiscoveredProjects -SearchRoot $verifyRoot)
    if ($List) {
        Write-ProjectList -Projects $discoveredProjects
        exit 0
    }

    $selectedProjects = @(Resolve-Selection -Requested $Name -Projects $discoveredProjects)
    $dotnet = Get-RequiredCommand -CommandName 'dotnet' -Reason 'Verification'

    $env:DOTNET_CLI_UI_LANGUAGE = 'en'
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:NUGET_CERT_REVOCATION_MODE = 'offline'

    $runtimeToolPaths = [Collections.Generic.List[string]]::new()
    $needsGo = @($selectedProjects | Where-Object { $_.NeedsGo }).Count -gt 0
    $goRuntimeError = $null
    if ($needsGo) {
        $env:GOPROXY = 'off'
        $env:GOSUMDB = 'off'
        $env:GOWORK = 'off'
        $env:GOTOOLCHAIN = 'go1.27.4'
        $goCommand = Find-ApplicationCommand -CommandName 'go'
        $goRuntime = Get-OfflineGoRuntime -CommandPath $goCommand
        if ($null -ne $goRuntime.Path) {
            $goBinDirectory = Split-Path -Parent $goRuntime.Path
            $env:PATH = "$goBinDirectory$([IO.Path]::PathSeparator)$env:PATH"
            $env:TSCS_GO1274 = $goRuntime.Path
            $runtimeToolPaths.Add($goRuntime.Path)
        }
        else {
            $goRuntimeError = $goRuntime.Error
        }
    }

    $needsNode = @($selectedProjects | Where-Object { $_.NeedsNode }).Count -gt 0
    $nodePath = $null
    if ($needsNode) {
        $nodePath = Find-ApplicationCommand -CommandName 'node'
        if ($null -ne $nodePath) {
            $runtimeToolPaths.Add($nodePath)
        }
    }

    $planText = @($selectedProjects | ForEach-Object {
            "$($_.Name) [$(Get-RequirementText -Project $_)]"
        }) -join '; '
    Write-Host "Plan ($($selectedProjects.Count)): $planText"

    $upstreamInternal = $null
    $upstreamError = $null
    $needsUpstream = @($selectedProjects | Where-Object { $_.NeedsUpstream }).Count -gt 0
    if ($needsUpstream) {
        try {
            $upstreamInternal = Find-UpstreamInternal -RequestedRoot $UpstreamRoot
            Write-Host "Upstream: $upstreamInternal"
        }
        catch {
            $upstreamError = $_.Exception.Message
        }
    }

    foreach ($project in $selectedProjects) {
        $preflightErrors = [Collections.Generic.List[string]]::new()
        if ($project.NeedsUpstream) {
            if ($null -ne $upstreamError) {
                $preflightErrors.Add($upstreamError)
            }
            else {
                $validationError = Get-UpstreamValidationError -Project $project `
                    -UpstreamInternal $upstreamInternal
                if ($null -ne $validationError) {
                    $preflightErrors.Add($validationError)
                }
            }
        }
        if ($project.NeedsGo -and $null -ne $goRuntimeError) {
            $preflightErrors.Add($goRuntimeError)
        }
        if ($project.NeedsNode -and $null -eq $nodePath) {
            $preflightErrors.Add("Verifier '$($project.Name)' requires 'node' on PATH.")
        }
        foreach ($commandName in $project.Commands) {
            if ($commandName -ieq 'go' -or $commandName -ieq 'node') {
                continue
            }
            $commandPath = Find-ApplicationCommand -CommandName $commandName
            if ($null -eq $commandPath) {
                $preflightErrors.Add("Verifier '$($project.Name)' requires '$commandName' on PATH.")
            }
            else {
                $runtimeToolPaths.Add($commandPath)
            }
        }
        if ($preflightErrors.Count -gt 0) {
            $project.PreflightError = $preflightErrors -join '; '
        }
    }

    $aotAttemptProjects = @($selectedProjects | Where-Object { $_.SupportsAot -ne $false })
    $runtimeIdentifier = $null
    if ($Aot) {
        $aotNames = if ($aotAttemptProjects.Count -gt 0) {
            @($aotAttemptProjects | ForEach-Object {
                    if ($null -eq $_.SupportsAot) { "$($_.Name)(auto)" } else { $_.Name }
                }) -join ', '
        }
        else {
            'none'
        }
        Write-Host "NativeAOT: enabled for $aotNames"
        if ($aotAttemptProjects.Count -gt 0) {
            $runtimeIdentifier = Get-RuntimeIdentifier
        }
    }

    $failures = [Collections.Generic.List[string]]::new()
    $frameworkPassed = 0
    $frameworkFailed = 0
    foreach ($project in $selectedProjects) {
        try {
            if ($null -ne $project.PreflightError) {
                throw $project.PreflightError
            }
            $projectFile = $project.ProjectFile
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

            $assemblyPath = Join-Path $project.ProjectDirectory `
                "bin/$Configuration/net11.0/$($project.AssemblyName).dll"
            if (-not (Test-Path -LiteralPath $assemblyPath -PathType Leaf)) {
                throw "$($project.Name) build did not produce the expected assembly."
            }

            $verifierArguments = @(Get-VerifierArguments -Project $project `
                    -UpstreamInternal $upstreamInternal)
            $runArguments = @($assemblyPath) + $verifierArguments
            $runResult = Invoke-CheckedProcess -FilePath $dotnet -Arguments $runArguments `
                -Label "$($project.Name) verification"
            Write-PassResult -ProjectName $project.Name -Mode 'framework' -Result $runResult
            $frameworkPassed++
        }
        catch {
            $failureMessage = $_.Exception.Message
            Write-Host "FAIL $($project.Name) [framework]: $failureMessage"
            $failures.Add("$($project.Name) [framework]: $failureMessage")
            $frameworkFailed++
        }
    }

    $aotPassed = 0
    $aotFailed = 0
    $aotSkipped = 0
    if ($Aot) {
        if ($aotAttemptProjects.Count -gt 0) {
            Set-WindowsAotPath -DotnetPath $dotnet -ToolPaths $runtimeToolPaths.ToArray()
        }

        foreach ($project in $selectedProjects) {
            if ($project.SupportsAot -eq $false) {
                Write-Host "SKIP $($project.Name) [aot]: framework-only verifier"
                $aotSkipped++
                continue
            }
            if ($null -ne $project.PreflightError) {
                Write-Host "SKIP $($project.Name) [aot]: framework preflight failed"
                $aotSkipped++
                continue
            }

            try {
                $projectFile = $project.ProjectFile
                $safeName = $project.Name.Replace('/', '__')
                $aotDirectory = Join-Path $repoRoot "artifacts/verify/aot/$safeName"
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

                $verifierArguments = @(Get-VerifierArguments -Project $project `
                        -UpstreamInternal $upstreamInternal)
                $runResult = Invoke-CheckedProcess -FilePath $executablePath `
                    -Arguments $verifierArguments -Label "$($project.Name) NativeAOT verification"
                Write-PassResult -ProjectName $project.Name -Mode 'aot' -Result $runResult
                $aotPassed++
            }
            catch {
                $failureMessage = $_.Exception.Message
                Write-Host "FAIL $($project.Name) [aot]: $failureMessage"
                $failures.Add("$($project.Name) [aot]: $failureMessage")
                $aotFailed++
            }
        }

        Write-Host "Completed: framework $frameworkPassed/$($selectedProjects.Count) passed ($frameworkFailed failed); NativeAOT $aotPassed passed, $aotFailed failed, $aotSkipped skipped."
    }
    else {
        Write-Host "Completed: $frameworkPassed/$($selectedProjects.Count) verifier run(s) passed, $frameworkFailed failed."
    }

    if ($failures.Count -gt 0) {
        exit 1
    }
    exit 0
}
catch {
    [Console]::Error.WriteLine("ERROR: $($_.Exception.Message)")
    exit 1
}
