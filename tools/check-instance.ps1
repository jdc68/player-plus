param(
    [Parameter(Mandatory)] [string[]] $Files,
    [string] $Bin = "$PSScriptRoot\..\src\PlayerPlus.App\bin\Release\net10.0-windows10.0.22621.0",
    [int] $Runs = 10
)
$ErrorActionPreference = 'Stop'
$client = Join-Path (Resolve-Path $Bin) 'PlayerPlus.exe'
$app = Join-Path (Resolve-Path $Bin) 'PlayerPlus.App.exe'
$log = Join-Path $env:TEMP "playerplus-check-$PID.log"
$env:PLAYERPLUS_PROFILE = "check$PID"
$env:PLAYERPLUS_PERF_LOG = $log
. "$PSScriptRoot\test-screen.ps1"
$results = [System.Collections.Generic.List[string]]::new()
$dash = [char]0x2014
Add-Type -Namespace Check -Name User32 -MemberDefinition '[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();'

function Get-App {
    @(Get-Process PlayerPlus.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $app -and $_.StartTime -gt $script:since })
}

function Wait-For([scriptblock] $condition, [int] $seconds = 10) {
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) {
        if (& $condition) { return $true }
        Start-Sleep -Milliseconds 50
    }
    return $false
}

function Test-Title($name) {
    foreach ($p in Get-App) { $p.Refresh(); if ($p.MainWindowTitle -eq "$name $dash Player+") { return $true } }
    return $false
}

function Test-Hidden {
    $a = Get-App
    if ($a.Count -ne 1) { return $false }
    $a[0].Refresh()
    return $a[0].MainWindowHandle -eq 0
}

function Wait-Title($name) { Wait-For { Test-Title $name } }

function Open($file, $dir) {
    $a = @{ FilePath = $client; ArgumentList = "`"$file`""; Wait = $true }
    if ($dir) { $a.WorkingDirectory = $dir }
    Start-Process @a
}

function Close-Window { foreach ($p in Get-App) { $p.CloseMainWindow() | Out-Null } }

function Stop-App {
    Start-Process $client -ArgumentList '--exit' -Wait
    return (Wait-For { (Get-App).Count -eq 0 } 5)
}

function Check($name, $ok) { $results.Add(("{0}  {1}" -f ($(if ($ok) { 'PASS' } else { 'FAIL' })), $name)) }

function Get-LogLength { if (Test-Path $log) { @(Get-Content $log).Count } else { 0 } }

function Get-Ms($kind, $skip) {
    @(Get-Content $log | Select-Object -Skip $skip | ForEach-Object { if ($_ -match "^$kind\t\w+=([\d.]+)") { [double]$Matches[1] } })
}

function Add-Stats($label, [double[]] $ms) {
    if (-not $ms.Count) { $results.Add("$label`: no data"); return }
    $s = @($ms | Sort-Object)
    $results.Add(("{0}: median {1} ms, max {2} ms over {3}" -f $label, $s[[int]($s.Count / 2)], $s[-1], $s.Count))
}

$script:since = Get-Date
try {
    $first = Split-Path $Files[0] -Leaf
    $last = Split-Path $Files[-1] -Leaf

    Start-Process $client -ArgumentList "`"$($Files[0])`""
    Check "first run starts the app and opens $first" (Wait-Title $first)

    $mark = Get-LogLength
    $ok = $true
    for ($i = 0; $i -lt $Runs; $i++) {
        $f = $Files[($i + 1) % $Files.Count]
        Open $f
        $ok = $ok -and (Wait-Title (Split-Path $f -Leaf))
    }
    Check "$Runs repeat opens reach the running window" ($ok -and (Get-App).Count -eq 1)
    Add-Stats 'PlayerPlus.exe -> running app' (Get-Ms 'received' $mark)

    Open (Split-Path $Files[0] -Leaf) (Split-Path $Files[0] -Parent)
    Check 'relative path resolves against the caller folder' (Wait-Title $first)

    Start-Process $app -ArgumentList "`"$($Files[-1])`"" -Wait
    Check 'second PlayerPlus.App.exe hands off and exits' ((Wait-Title $last) -and (Get-App).Count -eq 1)

    Close-Window
    Check 'closing the window keeps the process, hidden' (Wait-For { Test-Hidden } 3)

    $mark = Get-LogLength
    $ok = $true
    for ($i = 0; $i -lt $Runs; $i++) {
        $f = $Files[$i % $Files.Count]
        Open $f
        $ok = $ok -and (Wait-Title (Split-Path $f -Leaf))
        Start-Sleep -Milliseconds 300
        Close-Window
        $ok = $ok -and (Wait-For { Test-Hidden } 3)
    }
    Check "$Runs opens after closing show the window again" $ok
    Add-Stats 'open after close, client -> window on screen' (Get-Ms 'shown' $mark)

    Check '--exit stops the running app' (Stop-App)

    $script:since = Get-Date
    Start-Process $client -ArgumentList '--exit' -Wait
    Start-Sleep -Seconds 1
    Check '--exit with nothing running starts nothing' ((Get-App).Count -eq 0)

    $focus = [Check.User32]::GetForegroundWindow()
    Start-Process $client -ArgumentList '--background'
    Start-Sleep -Seconds 2
    Check '--background starts the app without a window' (Test-Hidden)
    Check '--background gives focus back after the prewarm' ([Check.User32]::GetForegroundWindow() -eq $focus)
    $mark = Get-LogLength
    Open $Files[0]
    Check 'first open after --background shows the window' (Wait-Title $first)
    Add-Stats 'first open after --background, client -> window on screen' (Get-Ms 'shown' $mark)

    Close-Window
    Wait-For { Test-Hidden } 3 | Out-Null
    $focus = [Check.User32]::GetForegroundWindow()
    Start-Process $client -ArgumentList '--background' -Wait
    Start-Sleep -Seconds 1
    Check '--background to a closed window keeps it hidden' ((Test-Hidden) -and [Check.User32]::GetForegroundWindow() -eq $focus)
    Open $Files[-1]
    Check 'open after that shows the window' (Wait-Title $last)
    Stop-App | Out-Null

    $script:since = Get-Date
    Start-Process $client -ArgumentList "`"$($Files[0])`""
    Start-Process $client -ArgumentList "`"$($Files[-1])`""
    Start-Sleep -Seconds 3
    Check 'two clients at once start one app' ((Get-App).Count -eq 1)
}
finally {
    Stop-App | Out-Null
    foreach ($p in Get-App) { $p.Kill() }
    Remove-Item $log -ErrorAction SilentlyContinue
}
$results
