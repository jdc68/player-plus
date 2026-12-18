<#
.SYNOPSIS
  Draws the app and file type icons into src\PlayerPlus.App\Assets\Icons (app, photo, video, audio .ico).

.DESCRIPTION
  Windows PowerShell 5.1 (it has WPF). Each icon is a dark rounded tile with a white sign, at 16 to 256 px, stored
  as PNG frames. The app icon has the amber plus. Run again after changing the drawing; the .ico files are in git.
#>
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName PresentationCore, WindowsBase
$out = Join-Path (Split-Path $PSScriptRoot -Parent) "src\PlayerPlus.App\Assets\Icons"
New-Item -ItemType Directory -Force $out | Out-Null

# 24 x 24 signs, as in Themes\Theme.xaml
$signs = @{
    app   = "M7.5,5.2 V18.8 C7.5,19.4 8.1,19.7 8.6,19.4 L19,12.6 C19.5,12.3 19.5,11.7 19,11.4 L8.6,4.6 C8.1,4.3 7.5,4.6 7.5,5.2 Z"
    video = "M7.5,5.2 V18.8 C7.5,19.4 8.1,19.7 8.6,19.4 L19,12.6 C19.5,12.3 19.5,11.7 19,11.4 L8.6,4.6 C8.1,4.3 7.5,4.6 7.5,5.2 Z"
    audio = "F1 M3,18 A3,3 0 1 1 9,18 A3,3 0 1 1 3,18 Z M14,16 A3,3 0 1 1 20,16 A3,3 0 1 1 14,16 Z M7.6,18 V6.6 H9 V18 Z M18.6,16 V4.4 H20 V16 Z M7.6,5.9 L20,3.4 V6.4 L7.6,8.9 Z"
    photo = "F1 M2,19 L8.5,10.5 L13,16 L16,12.5 L22,19 Z M15,6.5 A2.5,2.5 0 1 1 20,6.5 A2.5,2.5 0 1 1 15,6.5 Z"
}
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256

function New-Frame([string]$name, [int]$px) {
    $visual = New-Object Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $s = [double]$px
    $tile = New-Object Windows.Media.LinearGradientBrush ([Windows.Media.Color]::FromRgb(0x2A, 0x2A, 0x2A)), ([Windows.Media.Color]::FromRgb(0x0D, 0x0D, 0x0D)), 90
    $edge = New-Object Windows.Media.Pen ((New-Object Windows.Media.SolidColorBrush ([Windows.Media.Color]::FromArgb(0x30, 0xFF, 0xFF, 0xFF)))), ([Math]::Max(1, $s / 64))
    # small sizes fill more of the square, or the sign gets lost
    $inset = if ($px -le 24) { 0 } else { $s * 0.04 }
    $r = ($s - 2 * $inset) * 0.22
    $rect = New-Object Windows.Rect $inset, $inset, ($s - 2 * $inset), ($s - 2 * $inset)
    $dc.DrawRoundedRectangle($tile, $edge, $rect, $r, $r)

    $geometry = [Windows.Media.Geometry]::Parse($signs[$name])
    $box = $rect.Width * $(if ($px -le 24) { 0.7 } else { 0.56 })
    $scale = $box / 24
    $group = New-Object Windows.Media.TransformGroup
    $group.Children.Add((New-Object Windows.Media.ScaleTransform $scale, $scale))
    $group.Children.Add((New-Object Windows.Media.TranslateTransform ($inset + ($rect.Width - $box) / 2), ($inset + ($rect.Height - $box) / 2)))
    $dc.PushTransform($group)
    $dc.DrawGeometry([Windows.Media.Brushes]::White, $null, $geometry)
    $dc.Pop()

    if ($name -eq "app" -and $px -ge 32) {
        $amber = New-Object Windows.Media.SolidColorBrush ([Windows.Media.Color]::FromRgb(0xD3, 0x9A, 0x45))
        $c = $inset + $rect.Width * 0.79
        $arm = $rect.Width * 0.1
        $w = [Math]::Max(2, $rect.Width * 0.065)
        $dc.DrawRectangle($amber, $null, (New-Object Windows.Rect ($c - $arm), ($inset + $rect.Width * 0.21 - $w / 2), (2 * $arm), $w))
        $dc.DrawRectangle($amber, $null, (New-Object Windows.Rect ($c - $w / 2), ($inset + $rect.Width * 0.21 - $arm), $w, (2 * $arm)))
    }
    $dc.Close()

    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $px, $px, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object IO.MemoryStream
    $encoder.Save($stream)
    , $stream.ToArray()
}

foreach ($name in $signs.Keys) {
    $frames = @($sizes | ForEach-Object { , (New-Frame $name $_) })
    $file = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter $file
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $px = $sizes[$i]
        $dim = if ($px -ge 256) { 0 } else { $px }
        $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([uint16]1); $w.Write([uint16]32)
        $w.Write([uint32]$frames[$i].Length); $w.Write([uint32]$offset)
        $offset += $frames[$i].Length
    }
    foreach ($f in $frames) { $w.Write([byte[]]$f) }
    $w.Flush()
    [IO.File]::WriteAllBytes((Join-Path $out "$name.ico"), $file.ToArray())
    Write-Host "$name.ico"
}
