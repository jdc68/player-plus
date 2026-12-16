<#
.SYNOPSIS
    Downloads the pinned libmpv build into deps/libmpv and checks its SHA256.
.PARAMETER Latest
    Pins the newest release of the same build instead (updates tools/libmpv.json).
.PARAMETER Force
    Downloads again even if the pinned version is already in place.
#>
[CmdletBinding()]
param(
    [switch]$Latest,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$root = Split-Path $PSScriptRoot -Parent
$pinFile = Join-Path $PSScriptRoot 'libmpv.json'
$dest = Join-Path $root 'deps\libmpv'
$stamp = Join-Path $dest 'version.txt'
$pin = Get-Content $pinFile -Raw | ConvertFrom-Json

if ($Latest) {
    $release = Invoke-RestMethod "https://api.github.com/repos/$($pin.repo)/releases/latest" -Headers @{ 'User-Agent' = 'player-plus-tools' }
    $asset = $release.assets | Where-Object { $_.name -match '^mpv-dev-x86_64-\d{8}-git-[0-9a-f]+\.7z$' } | Select-Object -First 1
    if (-not $asset) { throw "No mpv-dev-x86_64 asset in release $($release.tag_name)" }
    if ($asset.digest -notmatch '^sha256:([0-9a-f]{64})$') { throw "Release $($release.tag_name) has no SHA256 digest for $($asset.name)" }
    $pin.tag = $release.tag_name
    $pin.asset = $asset.name
    $pin.sha256 = $Matches[1]
    $pin | ConvertTo-Json | Set-Content $pinFile -Encoding ascii
    Write-Host "Pinned $($pin.asset)"
}

if (-not $Force -and (Test-Path $stamp) -and (Get-Content $stamp -Raw).Trim() -eq $pin.asset -and (Test-Path (Join-Path $dest 'libmpv-2.dll'))) {
    Write-Host "libmpv is up to date: $($pin.asset)"
    return
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("libmpv-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $tmp | Out-Null
try {
    $archive = Join-Path $tmp $pin.asset
    $url = "https://github.com/$($pin.repo)/releases/download/$($pin.tag)/$($pin.asset)"
    Write-Host "Downloading $url"
    try {
        Invoke-WebRequest $url -OutFile $archive -UseBasicParsing
    } catch {
        throw "Download failed ($($_.Exception.Message)). Old releases of $($pin.repo) get deleted; run with -Latest to pin a newer one."
    }

    $hash = (Get-FileHash $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($hash -ne $pin.sha256) { throw "SHA256 mismatch for $($pin.asset): expected $($pin.sha256), got $hash" }

    $out = Join-Path $tmp 'x'
    New-Item -ItemType Directory $out | Out-Null
    & (Join-Path $env:SystemRoot 'System32\tar.exe') -xf $archive -C $out
    if ($LASTEXITCODE -ne 0) { throw "tar could not unpack $($pin.asset)" }

    $dll = Get-ChildItem $out -Recurse -Filter 'libmpv-2.dll' | Select-Object -First 1
    $inc = Get-ChildItem $out -Recurse -Directory -Filter 'mpv' | Where-Object { Test-Path (Join-Path $_.FullName 'client.h') } | Select-Object -First 1
    if (-not $dll -or -not $inc) { throw "libmpv-2.dll or include/mpv not found in $($pin.asset)" }

    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    New-Item -ItemType Directory (Join-Path $dest 'include') -Force | Out-Null
    Copy-Item $dll.FullName $dest
    Copy-Item $inc.FullName (Join-Path $dest 'include') -Recurse
    Set-Content $stamp $pin.asset -Encoding ascii

    $size = [Math]::Round($dll.Length / 1MB, 1)
    Write-Host "libmpv ready: $dest (libmpv-2.dll, $size MB)"
} finally {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
