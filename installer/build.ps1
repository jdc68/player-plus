<#
.SYNOPSIS
  Builds the Player+ MSI and the winget manifests for it, and optionally installs it.

.DESCRIPTION
  0. Picks the version. Without -Version it takes one patch above both Directory.Build.props and the installed copy,
     and writes it back to Directory.Build.props, so every build is a new, higher version that upgrades the installed one.
     With -Release, a version in Directory.Build.props that has no v<version> tag yet is released as it is.
  1. Publishes the app (framework-dependent, ReadyToRun) to artifacts\publish\<arch>, with the native PlayerPlus.exe and
     libmpv next to it, and checks with tools\check-licenses.ps1 that About lists every file that isn't ours.
  2. Builds installer\PlayerPlus.Installer.wixproj into artifacts\installer\PlayerPlus-<version>-<arch>.msi.
  3. Writes winget manifests to artifacts\winget\<version>\, with the MSI's SHA256 filled in. Pass -InstallerUrl with
     the public download URL of the MSI (a GitHub release asset, for example) before submitting them to winget-pkgs.
  4. With -Install: installs the MSI for the current user, then checks that exactly one Player+ is installed, that it
     is the version just built, and that its PlayerPlus.App.dll is the file just published. -NoStart skips starting
     Player+ in the background afterwards (use it from a sandboxed shell such as the Claude desktop app, whose child
     processes see a private copy of HKCU).
  5. With -Release: publishes the build as a public GitHub release. Before anything changes it checks that the working
     tree is clean and gh is signed in, shows the version and the notes, and asks (-Yes answers for you). After the
     build it commits the version bump, pushes the branch, tags the commit v<version>, pushes the tag and runs
     gh release create with the MSI attached. The winget manifests get the release asset's URL. Notes are the commit
     subjects since the last v* tag, after -Notes if given. Every committed version gets a release: after committing
     and pushing a change, run it with -Release -Yes.

.EXAMPLE
  powershell -File installer\build.ps1
  powershell -File installer\build.ps1 -Install
  powershell -File installer\build.ps1 -Release -Yes
  powershell -File installer\build.ps1 -Version 0.4.0 -InstallerUrl https://example.com/PlayerPlus-0.4.0-x64.msi
#>
param(
    [string]$Version,
    [ValidateSet("x64", "arm64")] [string]$Arch = "x64",
    [string]$InstallerUrl = "https://REPLACE-ME/PlayerPlus-{version}-{arch}.msi",
    [switch]$Install,
    [switch]$NoStart,
    [switch]$Release,
    [string]$Notes,
    [switch]$Yes
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$upgradeCode = "{E1637CBF-F5CC-4FC1-956B-B09706B0D2C1}" # must match UpgradeCode in Package.wxs

# Player+ products installed for this user (normally one), as Code + Version.
function Get-InstalledProducts {
    $installer = New-Object -ComObject WindowsInstaller.Installer
    foreach ($code in $installer.RelatedProducts($upgradeCode)) {
        [pscustomobject]@{ Code = $code; Version = [version]$installer.ProductInfo($code, "VersionString") }
    }
}

# stderr is left on the console: redirected, Windows PowerShell turns it into errors that stop the script
function Invoke-Git {
    $output = & git -C $root @args
    if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') failed (exit $LASTEXITCODE)" }
    $output
}

if ($Release) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw "-Release needs the GitHub CLI (gh)" }
    & gh auth status > $null
    if ($LASTEXITCODE -ne 0) { throw "gh is not signed in (run gh auth login)" }
    if (Invoke-Git status --porcelain) { throw "-Release needs a clean working tree, so the release matches a commit. Commit or stash first." }
    $branch = Invoke-Git rev-parse --abbrev-ref HEAD
    if ($branch -eq "HEAD") { throw "-Release needs a branch, not a detached HEAD" }
    $repo = & gh repo view --json nameWithOwner -q .nameWithOwner
    if ($LASTEXITCODE -ne 0 -or -not $repo) { throw "gh can't tell which GitHub repository this is" }
}

$propsPath = Join-Path $root "Directory.Build.props"
$bumped = $false
if (-not $Version) {
    $propsText = [IO.File]::ReadAllText($propsPath)
    if ($propsText -notmatch '<Version>(\d+\.\d+\.\d+)</Version>') { throw "No <Version>1.2.3</Version> in Directory.Build.props" }
    $current = [version]$Matches[1]
    if ($Release -and -not (Invoke-Git tag --list "v$current")) {
        # committed with the change it was built for, not released yet
        $Version = "$current"
    }
    else {
        $installed = Get-InstalledProducts | Sort-Object Version -Descending | Select-Object -First 1
        if ($installed -and $installed.Version -gt $current) { $current = $installed.Version }
        $Version = "{0}.{1}.{2}" -f $current.Major, $current.Minor, ($current.Build + 1)
        $bumped = $true
    }
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3 (MSI versions are numeric): $Version" }

if ($Release) {
    $tag = "v$Version"
    if (Invoke-Git tag --list $tag) { throw "Tag $tag already exists" }
    # Commit subjects since the last release, newest first
    $lastTag = Invoke-Git tag --list "v*" --merged HEAD --sort=-v:refname | Select-Object -First 1
    $range = if ($lastTag) { "$lastTag..HEAD" } else { "HEAD" }
    $changes = @(Invoke-Git log $range --no-merges --pretty=format:"- %s") | Where-Object { $_ -and $_ -notmatch '^- Release \d' }
    $body = @()
    if ($Notes) { $body += $Notes, "" }
    if ($changes) { $body += "Changes:", "" ; $body += $changes; $body += "" }
    $body += "Install: download PlayerPlus-$Version-$Arch.msi below and run it. It installs for the current user, without admin rights, and needs the .NET 10 Desktop Runtime. Or: winget install DenisCernat.PlayerPlus (once the manifest is merged)."
    $releaseNotes = $body -join "`n"
    if ($InstallerUrl -like "*REPLACE-ME*") { $InstallerUrl = "https://github.com/$repo/releases/download/$tag/PlayerPlus-{version}-{arch}.msi" }

    Write-Host "Release $tag of $repo from $branch, notes:"
    Write-Host ""
    Write-Host $releaseNotes
    Write-Host ""
    if (-not $Yes) {
        $answer = $null
        try { $answer = Read-Host "Publish $tag as a public GitHub release? (y/N)" } catch { }
        if ($answer -notmatch '^(y|yes)$') { Write-Host "Not released; nothing was changed."; exit 1 }
    }
}

# a release commits the version it was built with, even one given with -Version
if ($bumped -or $Release) {
    $propsText = [IO.File]::ReadAllText($propsPath)
    [IO.File]::WriteAllText($propsPath, ($propsText -replace '<Version>\d+\.\d+\.\d+</Version>', "<Version>$Version</Version>"))
    Write-Host "Version $Version (written to Directory.Build.props)"
}

$publish = Join-Path $root "artifacts\publish\$Arch"
$out = Join-Path $root "artifacts\installer"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

Write-Host "Publishing Player+ $Version ($Arch)..."
# own obj and bin folders, so other builds and restores can't swap the restore under it
$publishArgs = @((Join-Path $root "src\PlayerPlus.App\PlayerPlus.App.csproj"), "-c", "Release", "-r", "win-$Arch",
    "--self-contained", "false", "-p:PublishReadyToRun=true", "-p:Version=$Version", "-p:DebugType=none",
    "--artifacts-path", (Join-Path $root "artifacts\build"), "-o", $publish)
dotnet publish @publishArgs
if ($LASTEXITCODE -ne 0) {
    Write-Host "dotnet publish failed; trying once more..."
    dotnet publish @publishArgs
}
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
# shortcuts and file types start the native client; it needs MSVC to build (README)
foreach ($file in "PlayerPlus.exe", "PlayerPlus.App.exe", "libmpv-2.dll", "Icons\app.ico", "Icons\photo.ico", "Icons\video.ico", "Icons\audio.ico", "Licenses\Player+-GPLv3.txt") {
    if (-not (Test-Path (Join-Path $publish $file))) { throw "$file is missing from the publish folder" }
}
& (Join-Path $root "tools\check-licenses.ps1") -Folder $publish

Write-Host "Building the MSI..."
dotnet build (Join-Path $PSScriptRoot "PlayerPlus.Installer.wixproj") -c Release -p:Platform=$Arch `
    -p:ProductVersion=$Version -p:PublishDir=$publish -o $out
if ($LASTEXITCODE -ne 0) { throw "MSI build failed" }

$msi = Join-Path $out "PlayerPlus-$Version-$Arch.msi"
$sha = (Get-FileHash $msi -Algorithm SHA256).Hash
$url = $InstallerUrl.Replace("{version}", $Version).Replace("{arch}", $Arch)

# what the app registers in Open with (MediaFormats.cs, without subtitles), as winget lists it
$formats = [IO.File]::ReadAllText((Join-Path $root "src\PlayerPlus.Core\Formats\MediaFormats.cs"))
$extensions = [regex]::Matches($formats, 'MediaKind\.(Video|Audio|Photo), \[(.*?)\]', "Singleline") |
    ForEach-Object { [regex]::Matches($_.Groups[2].Value, '"\.(\w+)"') | ForEach-Object { $_.Groups[1].Value } } | Sort-Object -Unique
if ($extensions.Count -lt 40) { throw "Read only $($extensions.Count) extensions from MediaFormats.cs" }
$installerDb = (New-Object -ComObject WindowsInstaller.Installer).OpenDatabase($msi, 0)
$view = $installerDb.OpenView("SELECT Value FROM Property WHERE Property='ProductCode'")
$view.Execute()
$productCode = $view.Fetch().StringData(1)
$view.Close()
[Runtime.InteropServices.Marshal]::ReleaseComObject($installerDb) | Out-Null

$manifests = Join-Path $root "artifacts\winget\$Version"
New-Item -ItemType Directory -Force $manifests | Out-Null
foreach ($template in Get-ChildItem (Join-Path $PSScriptRoot "winget") -Filter *.yaml) {
    $text = (Get-Content $template.FullName -Raw).Replace("{version}", $Version).Replace("{arch}", $Arch).Replace("{url}", $url).Replace("{sha256}", $sha).Replace("{productcode}", $productCode).Replace("{extensions}", (($extensions | ForEach-Object { "  - $_" }) -join "`n"))
    # winget-pkgs wants UTF-8 without a BOM.
    [IO.File]::WriteAllText((Join-Path $manifests $template.Name), $text, (New-Object Text.UTF8Encoding $false))
}

Write-Host ""
Write-Host "MSI:       $msi"
Write-Host "SHA256:    $sha"
Write-Host "Manifests: $manifests"
if ($url -like "*REPLACE-ME*") { Write-Host "Before submitting to winget, run again with -InstallerUrl set to where the MSI is published." }

if ($Release) {
    Write-Host ""
    Write-Host "Publishing release $tag..."
    if (Invoke-Git status --porcelain) {
        Invoke-Git add -- Directory.Build.props | Out-Null
        Invoke-Git commit -m "Release $Version" | Out-Null
    }
    Invoke-Git push origin $branch | Out-Null
    Invoke-Git tag -a $tag -m "Player+ $Version" | Out-Null
    Invoke-Git push origin $tag | Out-Null
    $notesFile = Join-Path ([IO.Path]::GetTempPath()) "playerplus-release-$Version.md"
    [IO.File]::WriteAllText($notesFile, $releaseNotes, (New-Object Text.UTF8Encoding $false))
    & gh release create $tag $msi --repo $repo --title "Player+ $Version" --notes-file $notesFile --verify-tag
    if ($LASTEXITCODE -ne 0) { throw "gh release create failed; tag $tag is pushed, retry with: gh release create $tag `"$msi`" --notes-file `"$notesFile`"" }
    Remove-Item $notesFile -ErrorAction SilentlyContinue
    Write-Host "Released:  https://github.com/$repo/releases/tag/$tag"
}

if ($Install) {
    $logs = Join-Path $root "logs"
    New-Item -ItemType Directory -Force $logs | Out-Null
    $log = Join-Path $logs "install-$Version.log"
    $msiArgs = @("/i", "`"$msi`"", "/qn", "/l*v", "`"$log`"")
    if ($NoStart) { $msiArgs += "NOSTART=1" }
    Write-Host ""
    Write-Host "Installing $Version..."
    $p = Start-Process msiexec.exe -ArgumentList $msiArgs -Wait -PassThru
    if ($p.ExitCode -notin 0, 3010) { throw "msiexec failed with exit code $($p.ExitCode), see $log" }

    # The installed copy must be exactly what was just built, with no older copy left next to it.
    $products = @(Get-InstalledProducts)
    if ($products.Count -ne 1) { throw "Expected one installed Player+, found $($products.Count): $($products.Version -join ', ')" }
    if ($products[0].Version -ne [version]$Version) { throw "Installed version is $($products[0].Version), expected $Version" }
    $dll = Join-Path $env:LOCALAPPDATA "Programs\Player+\PlayerPlus.App.dll"
    $fileVersion = (Get-Item $dll).VersionInfo.FileVersion
    if ($fileVersion -ne "$Version.0") { throw "$dll is $fileVersion, expected $Version.0" }
    if ((Get-FileHash $dll).Hash -ne (Get-FileHash (Join-Path $publish "PlayerPlus.App.dll")).Hash) { throw "$dll differs from the build in $publish" }
    $note = if ($p.ExitCode -eq 3010) { " (a restart finishes replacing files that were in use)" } else { "" }
    Write-Host "Installed: Player+ $Version, files match the build$note"
}
