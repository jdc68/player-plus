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
$results = [System.Collections.Generic.List[string]]::new()

function Get-App { @(Get-Process PlayerPlus.App -ErrorAction SilentlyContinue | Where-Object { $_.StartTime -gt $script:since }) }

function Wait-Title($name) {
    $until = (Get-Date).AddSeconds(10)
    while ((Get-Date) -lt $until) {
        foreach ($p in Get-App) { $p.Refresh(); if ($p.MainWindowTitle -eq "$name $([char]0x2014) Player+") { return $true } }
        Start-Sleep -Milliseconds 50
    }
    return $false
}

function Check($name, $ok) {
    $results.Add(("{0}  {1}" -f ($(if ($ok) { 'PASS' } else { 'FAIL' })), $name))
}

$script:since = Get-Date
try {
    $first = Split-Path $Files[0] -Leaf
    Start-Process $client -ArgumentList "`"$($Files[0])`""
    Check "first run starts the app and opens $first" (Wait-Title $first)

    for ($i = 0; $i -lt $Runs; $i++) {
        $f = $Files[($i + 1) % $Files.Count]
        Start-Process $client -ArgumentList "`"$f`"" -Wait
        if (-not (Wait-Title (Split-Path $f -Leaf))) { Check "repeat open $i" $false }
    }
    Check "$Runs repeat opens reach the running window" ((Get-App).Count -eq 1)

    $dir = Split-Path $Files[0] -Parent
    Start-Process $client -ArgumentList "`"$(Split-Path $Files[0] -Leaf)`"" -WorkingDirectory $dir -Wait
    Check 'relative path resolves against the caller folder' (Wait-Title $first)

    $last = Split-Path $Files[-1] -Leaf
    Start-Process $app -ArgumentList "`"$($Files[-1])`"" -Wait
    Check 'second PlayerPlus.App.exe hands off and exits' ((Wait-Title $last) -and (Get-App).Count -eq 1)

    foreach ($p in Get-App) { $p.CloseMainWindow() | Out-Null; $p.WaitForExit(5000) | Out-Null }
    $script:since = Get-Date
    Start-Process $client -ArgumentList "`"$($Files[0])`""
    Start-Process $client -ArgumentList "`"$($Files[-1])`""
    Start-Sleep -Seconds 3
    Check 'two clients at once start one app' ((Get-App).Count -eq 1)

    $all = @(Get-Content $log | ForEach-Object { if ($_ -match 'client_to_server_ms=([\d.]+)') { [double]$Matches[1] } })
    $ms = @($all | Select-Object -First ($Runs + 1) | Sort-Object)
    $results.Add(("PlayerPlus.exe -> running app: median {0} ms, max {1} ms over {2} opens" -f $ms[[int]($ms.Count / 2)], $ms[-1], $ms.Count))
    $results.Add(("PlayerPlus.App.exe -> running app: {0} ms" -f $all[$Runs + 1]))
}
finally {
    foreach ($p in Get-App) { $p.CloseMainWindow() | Out-Null; if (-not $p.WaitForExit(5000)) { $p.Kill() } }
    Remove-Item $log -ErrorAction SilentlyContinue
}
$results
