<#
.SYNOPSIS
  Fails when a published build holds a file that isn't Player+'s own and isn't listed in About.

.DESCRIPTION
  Our files are PlayerPlus.*, the Icons and Licenses folders and the .json files the SDK writes. Every other file must
  be named in a Files list of src\PlayerPlus.Core\ThirdParty.cs, which the About window shows. installer\build.ps1 runs
  this after publishing.
#>
param([Parameter(Mandatory)] [string]$Folder)
$ErrorActionPreference = "Stop"
$list = [IO.File]::ReadAllText((Join-Path (Split-Path $PSScriptRoot -Parent) "src\PlayerPlus.Core\ThirdParty.cs"))
$listed = [regex]::Matches($list, '"([^"\\/]+\.(dll|exe))"') | ForEach-Object { $_.Groups[1].Value }

$root = (Resolve-Path $Folder).Path.TrimEnd('\') + '\'
$unlisted = Get-ChildItem $root -Recurse -File | ForEach-Object { $_.FullName.Substring($root.Length) } | Where-Object {
    $_ -notlike "PlayerPlus.*" -and $_ -notlike "Icons\*" -and $_ -notlike "Licenses\*" -and $_ -notlike "*.json" -and $_ -notin $listed
}
if ($unlisted) { throw "Not listed in About (ThirdParty.cs): $($unlisted -join ', ')" }
$missing = $listed | Where-Object { -not (Test-Path (Join-Path $root $_)) }
if ($missing) { throw "Listed in About but not in the build: $($missing -join ', ')" }
Write-Host "Licenses: every file of the build is ours or listed in About ($($listed.Count) third-party files)"
