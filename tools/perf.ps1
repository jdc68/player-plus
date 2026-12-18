<#
.SYNOPSIS
  Measures every line of the performance budget (PLAN.md 4.7) on this machine and writes a table.

.DESCRIPTION
  Uses the ReadyToRun build that installer\build.ps1 publishes (artifacts\publish\<arch>), publishing it first when it
  is missing or without -SkipPublish. Makes its own test files in artifacts\perf\data: six 24 MP JPEGs, two H.264 1080p
  videos (needs ffmpeg in PATH, or pass -Video), and a folder of 10,000 files. Runs Player+ in its own profile
  (PLAYERPLUS_PROFILE=perf) with PLAYERPLUS_PERF_LOG set; the app writes its own timings there. Windows open on the
  smallest screen (tools\test-screen.ps1). Leave the mouse and keyboard alone while it runs, about two minutes.

  Cold starts count from the start of PlayerPlus.App.exe, which the native client launches (the client adds ~40 ms,
  PLAN.md 4.5). Background and next-file timings count from the client's start.

  Writes artifacts\perf\perf-<date>.md and prints the table.

.EXAMPLE
  powershell -File tools\perf.ps1
  powershell -File tools\perf.ps1 -SkipPublish -Runs 3
#>
param(
    [ValidateSet("x64", "arm64")] [string]$Arch = "x64",
    [int]$Runs = 5,
    [string[]]$Video,
    [switch]$SkipPublish
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$perf = Join-Path $root "artifacts\perf"
$data = Join-Path $perf "data"
$build = Join-Path $root "artifacts\publish\$Arch"
$client = Join-Path $build "PlayerPlus.exe"
$appExe = Join-Path $build "PlayerPlus.App.exe"
$log = Join-Path $perf "perf.log"
New-Item -ItemType Directory -Force $data | Out-Null

if (-not $SkipPublish -or -not (Test-Path $client)) {
    Write-Host "Publishing a ReadyToRun build..."
    $output = dotnet publish (Join-Path $root "src\PlayerPlus.App\PlayerPlus.App.csproj") -c Release -r "win-$Arch" --self-contained false `
        -p:PublishReadyToRun=true -p:DebugType=none --artifacts-path (Join-Path $root "artifacts\build") -o $build
    if ($LASTEXITCODE -ne 0) { $output | Write-Host; throw "dotnet publish failed" }
    if (-not (Test-Path $client)) { throw "PlayerPlus.exe is missing: the native client needs MSVC (README)" }
}

# 24 MP, with shapes and soft edges so it compresses and decodes like a photo
function New-Photo([string]$path) {
    Add-Type -AssemblyName PresentationCore, WindowsBase
    $w = 6000; $h = 4000
    $rng = New-Object Random 24
    $visual = New-Object Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $sky = New-Object Windows.Media.LinearGradientBrush ([Windows.Media.Color]::FromRgb(40, 90, 160)), ([Windows.Media.Color]::FromRgb(230, 200, 150)), 90
    $dc.DrawRectangle($sky, $null, (New-Object Windows.Rect 0, 0, $w, $h))
    for ($i = 0; $i -lt 3000; $i++) {
        $color = [Windows.Media.Color]::FromArgb($rng.Next(40, 200), $rng.Next(256), $rng.Next(256), $rng.Next(256))
        $r = $rng.Next(4, 220)
        $dc.DrawEllipse((New-Object Windows.Media.SolidColorBrush $color), $null, (New-Object Windows.Point $rng.Next($w), $rng.Next($h)), $r, $r * ($rng.NextDouble() + 0.3))
    }
    $dc.Close()
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $w, $h, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $photo = ConvertTo-Jpeg $bitmap 92
    $small = New-Object Windows.Media.Imaging.TransformedBitmap $bitmap, (New-Object Windows.Media.ScaleTransform (160 / $w), (160 / $w))
    $thumb = ConvertTo-Jpeg $small 80

    # an EXIF block with only the thumbnail (IFD1), as cameras write one; the player shows it first
    $exif = New-Object IO.MemoryStream
    $b = New-Object IO.BinaryWriter $exif
    $b.Write([byte[]][char[]]"Exif"); $b.Write([uint16]0)
    $b.Write([byte[]][char[]]"II"); $b.Write([uint16]42); $b.Write([uint32]8)
    $b.Write([uint16]0); $b.Write([uint32]14)
    $b.Write([uint16]3)
    $b.Write([uint16]0x0103); $b.Write([uint16]3); $b.Write([uint32]1); $b.Write([uint32]6)
    $b.Write([uint16]0x0201); $b.Write([uint16]4); $b.Write([uint32]1); $b.Write([uint32]56)
    $b.Write([uint16]0x0202); $b.Write([uint16]4); $b.Write([uint32]1); $b.Write([uint32]$thumb.Length)
    $b.Write([uint32]0)
    $b.Write($thumb)
    $b.Flush()
    $app1 = $exif.ToArray()
    $length = $app1.Length + 2

    $file = [IO.File]::Create($path)
    try {
        $file.Write($photo, 0, 2)
        $file.Write([byte[]](0xFF, 0xE1, ($length -shr 8), ($length -band 0xFF)), 0, 4)
        $file.Write($app1, 0, $app1.Length)
        $file.Write($photo, 2, $photo.Length - 2)
    }
    finally { $file.Close() }
}

function ConvertTo-Jpeg($source, [int]$quality) {
    $encoder = New-Object Windows.Media.Imaging.JpegBitmapEncoder
    $encoder.QualityLevel = $quality
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($source))
    $stream = New-Object IO.MemoryStream
    $encoder.Save($stream)
    , $stream.ToArray()
}

$photos = Join-Path $data "photos"
New-Item -ItemType Directory -Force $photos | Out-Null
$photoFiles = 1..6 | ForEach-Object { Join-Path $photos ("IMG_{0:D4}.jpg" -f $_) }
if (-not (Test-Path $photoFiles[0])) { Write-Host "Making a 24 MP JPEG..."; New-Photo $photoFiles[0] }
foreach ($f in $photoFiles | Select-Object -Skip 1) { if (-not (Test-Path $f)) { Copy-Item $photoFiles[0] $f } }

$big = Join-Path $data "10k"
$bigPhoto = Join-Path $big "IMG_00000.jpg"
if (@(Get-ChildItem $big -File -ErrorAction SilentlyContinue).Count -ne 10000) {
    Write-Host "Making a folder of 10,000 files..."
    if (Test-Path $big) { Remove-Item $big -Recurse -Force }
    New-Item -ItemType Directory $big | Out-Null
    Copy-Item $photoFiles[0] $bigPhoto
    for ($i = 1; $i -lt 10000; $i++) { [IO.File]::WriteAllBytes((Join-Path $big ("IMG_{0:D5}.jpg" -f $i)), [byte[]]@()) }
}

if (-not $Video) {
    $videos = Join-Path $data "videos"
    $Video = 1..2 | ForEach-Object { Join-Path $videos "clip$_.mp4" }
    if (-not (Test-Path $Video[1])) {
        if (Get-Command ffmpeg -ErrorAction SilentlyContinue) {
            Write-Host "Making two H.264 1080p clips..."
            New-Item -ItemType Directory -Force $videos | Out-Null
            $i = 0
            foreach ($v in $Video) {
                $i++
                & ffmpeg -v error -y -f lavfi -i "testsrc2=size=1920x1080:rate=30:duration=20" -f lavfi -i "sine=frequency=$(300 * $i):duration=20" `
                    -c:v libx264 -preset fast -pix_fmt yuv420p -c:a aac -shortest $v
                if ($LASTEXITCODE -ne 0) { throw "ffmpeg failed" }
            }
        }
        else { $Video = @() }
    }
}

$env:PLAYERPLUS_PROFILE = "perf"
$env:PLAYERPLUS_PERF_LOG = $log
. (Join-Path $PSScriptRoot "test-screen.ps1")

function Get-App { @(Get-Process PlayerPlus.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $appExe }) }

function Stop-App {
    (Start-Process $appExe -ArgumentList "--exit" -PassThru).WaitForExit()
    foreach ($p in Get-App) { if (-not $p.WaitForExit(10000)) { $p.Kill() } }
}

function Get-LogLength { if (Test-Path $log) { @(Get-Content $log).Count } else { 0 } }

# the first value of the field in a line of that kind written after the mark
function Wait-Log([string]$kind, [string]$field, [int]$mark, [int]$seconds = 20) {
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) {
        if (Test-Path $log) {
            foreach ($line in Get-Content $log | Select-Object -Skip $mark) {
                if ($line -match "^$kind\t" -and $line -match "\b$field=([\d.]+)") { return [double]$Matches[1] }
            }
        }
        Start-Sleep -Milliseconds 50
    }
    throw "no $kind line in $seconds s"
}

# not Start-Process -Wait: Windows PowerShell waits for the whole tree, and the client starts the app
function Start-Client([string]$arguments) { (Start-Process $client -ArgumentList $arguments -PassThru).WaitForExit() }

function Open([string]$file) { Start-Client "`"$file`"" }

function Get-Median([double[]]$values) {
    if (-not $values) { return $null }
    $sorted = @($values | Sort-Object)
    $sorted[[int][Math]::Floor($sorted.Count / 2)]
}

function Format-Ms([double[]]$values) {
    if (-not $values) { return "no data" }
    $s = @($values | Sort-Object)
    "median {0:N0} ms ({1:N0}-{2:N0}, {3} runs)" -f (Get-Median $s), $s[0], $s[-1], $s.Count
}

$profileDir = Join-Path $env:APPDATA "PlayerPlus\profiles\perf"
Stop-App
if (Test-Path $profileDir) { Remove-Item $profileDir -Recurse -Force }
if (Test-Path $log) { Remove-Item $log }

try {
    Write-Host "Warm-up (disk cache)..."
    Open $photoFiles[0]
    Wait-Log "photo_frame" "client_to_visible_ms" 0 | Out-Null
    Stop-App

    $coldPhoto = @(); $memPrivate = @(); $memWorking = @()
    for ($i = 1; $i -le $Runs; $i++) {
        Write-Host "Cold start to photo $i of $Runs..."
        $mark = Get-LogLength
        Open $photoFiles[0]
        $coldPhoto += Wait-Log "photo_frame" "client_to_visible_ms" $mark
        Start-Sleep -Seconds 5
        $p = (Get-App)[0]; $p.Refresh()
        $memPrivate += $p.PrivateMemorySize64 / 1MB
        $memWorking += $p.WorkingSet64 / 1MB
        Stop-App
    }

    $bgPreview = @(); $bgFrame = @()
    for ($i = 1; $i -le $Runs; $i++) {
        Write-Host "Background mode $i of $Runs..."
        Start-Client "--background"
        Start-Sleep -Seconds 4
        $mark = Get-LogLength
        Open $photoFiles[$i % $photoFiles.Count]
        $bgFrame += Wait-Log "photo_frame" "client_to_visible_ms" $mark
        # a preview comes before the frame, or not at all when the frame was quicker
        try { $bgPreview += Wait-Log "photo_preview" "client_to_visible_ms" $mark 1 } catch { }
        Stop-App
    }

    $coldVideo = @(); $nextVideo = @()
    if ($Video) {
        for ($i = 1; $i -le $Runs; $i++) {
            Write-Host "Cold start to video $i of $Runs..."
            $mark = Get-LogLength
            Open $Video[0]
            $coldVideo += Wait-Log "media_playing" "client_to_playing_ms" $mark
            Stop-App
        }
        Write-Host "Next video..."
        Open $Video[0]
        Wait-Log "media_playing" "load_ms" 0 | Out-Null
        for ($i = 1; $i -le $Runs; $i++) {
            Start-Sleep -Seconds 1
            $mark = Get-LogLength
            Open $Video[$i % 2]
            $nextVideo += Wait-Log "media_playing" "client_to_playing_ms" $mark
        }
        Stop-App
    }

    Write-Host "Next photo..."
    $nextPhoto = @()
    $mark = Get-LogLength
    Open $photoFiles[0]
    Wait-Log "photo_frame" "client_to_visible_ms" $mark 30 | Out-Null
    foreach ($f in $photoFiles | Select-Object -Skip 1) {
        # time for the neighbours to be prefetched, as when looking at a photo
        Start-Sleep -Milliseconds 1500
        $mark = Get-LogLength
        Open $f
        $nextPhoto += Wait-Log "photo_switch" "ms" $mark
    }

    Write-Host "Folder of 10,000 files..."
    $folderRows = @(); $folderAll = @()
    for ($i = 1; $i -le $Runs; $i++) {
        Open $photoFiles[0]
        Start-Sleep -Milliseconds 800
        $mark = Get-LogLength
        Open $bigPhoto
        $folderRows += Wait-Log "folder_rows" "first_rows_ms" $mark
        $folderAll += Wait-Log "folder_loaded" "ms" $mark
        Start-Sleep -Milliseconds 500
    }
    Stop-App
}
finally {
    Stop-App
}

$publishMb = (Get-ChildItem $build -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
$msi = Get-ChildItem (Join-Path $root "artifacts\installer") -Filter "PlayerPlus-*-$Arch.msi" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
$msiText = if ($msi) { "{0:N0} MB download ({1})" -f ($msi.Length / 1MB), $msi.Name } else { "no MSI yet (installer\build.ps1)" }

function Verdict([double]$value, [double]$limit) { if ($null -eq $value) { "-" } elseif ($value -le $limit) { "yes" } else { "no" } }

$rows = @(
    @("Cold start to photo on screen (JPEG 24 MP)", "<= 600 ms", (Format-Ms $coldPhoto), (Verdict (Get-Median $coldPhoto) 600)),
    @("Same in background mode, preview", "<= 100 ms", $(if ($bgPreview) { Format-Ms $bgPreview } else { "no preview: the frame came first" }), (Verdict (Get-Median $bgPreview) 100)),
    @("Same in background mode, full frame", "<= 150 ms", (Format-Ms $bgFrame), (Verdict (Get-Median $bgFrame) 150)),
    @("Cold start to first video frame (H.264 1080p)", "<= 500 ms", $(if ($Video) { Format-Ms $coldVideo } else { "skipped: no ffmpeg, pass -Video" }), (Verdict (Get-Median $coldVideo) 500)),
    @("Next photo (prefetched)", "<= 30 ms", (Format-Ms $nextPhoto), (Verdict (Get-Median $nextPhoto) 30)),
    @("Next video", "<= 200 ms", $(if ($Video) { Format-Ms $nextVideo } else { "skipped" }), (Verdict (Get-Median $nextVideo) 200)),
    @("Folder of 10,000 files to first rows", "<= 100 ms", "$(Format-Ms $folderRows); whole list $(Format-Ms $folderAll)", (Verdict (Get-Median $folderRows) 100)),
    @("Memory idle, photo open", "<= 120 MB", ("private {0:N0} MB, working set {1:N0} MB (medians)" -f (Get-Median $memPrivate), (Get-Median $memWorking)), (Verdict (Get-Median $memPrivate) 120)),
    @("Install size", "~45-60 MB download, ~130 MB on disk", ("{0}; {1:N0} MB installed" -f $msiText, $publishMb), $(if ($msi -and $msi.Length / 1MB -le 60 -and $publishMb -le 150) { "yes" } elseif ($msi) { "no" } else { "-" }))
)

$cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1).Name.Trim()
$commit = (& git -C $root rev-parse --short HEAD 2>$null)
$lines = @(
    "# Player+ performance, $(Get-Date -Format 'yyyy-MM-dd HH:mm')",
    "",
    "Build $commit ($Arch, ReadyToRun), $cpu. Cold starts count from PlayerPlus.App.exe; background and next file from the client.",
    "",
    "| Scenario | Budget | Measured | In budget |",
    "|---|---|---|---|"
)
$lines += $rows | ForEach-Object { "| $($_[0]) | $($_[1]) | $($_[2]) | $($_[3]) |" }
$report = Join-Path $perf ("perf-{0}.md" -f (Get-Date -Format "yyyyMMdd-HHmm"))
[IO.File]::WriteAllLines($report, $lines, (New-Object Text.UTF8Encoding $false))
$lines | Write-Host
Write-Host ""
Write-Host "Saved: $report"
