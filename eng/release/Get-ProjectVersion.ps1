[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $PropsPath
)

$ErrorActionPreference = 'Stop'
$resolvedPath = (Resolve-Path -LiteralPath $PropsPath).Path
$document = [xml](Get-Content -Raw -LiteralPath $resolvedPath)
$versionNode = $document.SelectSingleNode("/*[local-name()='Project']/*[local-name()='PropertyGroup']/*[local-name()='Version']")
if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
    throw "Could not read <Version> from $resolvedPath."
}

$version = $versionNode.InnerText.Trim()
$semverPattern = '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$'
if ($version -notmatch $semverPattern) {
    throw "Project version '$version' is not a valid SemVer version."
}

$version
