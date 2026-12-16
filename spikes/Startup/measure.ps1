param(
    [Parameter(Mandatory)] [string] $Photo,
    [int] $Runs = 10,
    [string] $Out = "$PSScriptRoot\..\..\artifacts\startup"
)
$ErrorActionPreference = 'Stop'
$proj = "$PSScriptRoot\Startup.csproj"

foreach ($v in @(@{ Name = 'jit'; R2R = 'false' }, @{ Name = 'r2r'; R2R = 'true' })) {
    dotnet publish $proj -c Release -r win-x64 --no-self-contained "-p:PublishReadyToRun=$($v.R2R)" -o "$Out\$($v.Name)" | Out-Null
    if ($LASTEXITCODE) { throw "publish $($v.Name) failed" }
}
$native = "$Out\client.exe"
if (Get-Command gcc -ErrorAction SilentlyContinue) {
    gcc -O2 -municode -mwindows -o $native "$PSScriptRoot\native\client.c"
    if ($LASTEXITCODE) { throw 'gcc failed' }
}

function Get-Lines($log) { if (Test-Path $log) { Get-Content $log } else { @() } }

function Add-Memory($log, $label, $id) {
    $p = Get-Process -Id $id
    Add-Content $log "$label`tprivate_mb=$([int]($p.PrivateMemorySize64 / 1MB))`tws_mb=$([int]($p.WorkingSet64 / 1MB))"
}

function Measure-Cold($exe, $log, [string[]] $extra) {
    Remove-Item $log -ErrorAction SilentlyContinue
    for ($i = 0; $i -le $Runs; $i++) {
        Start-Process $exe -ArgumentList (@('--exit', '--log', "`"$log`"") + $extra + "`"$Photo`"") -Wait
        Start-Sleep -Milliseconds 300
    }
}

function Measure-Warm($exe, $client, $log) {
    Remove-Item $log -ErrorAction SilentlyContinue
    $server = Start-Process $exe -ArgumentList '--background', '--log', "`"$log`"" -PassThru
    while (-not (Get-Lines $log | Where-Object { $_ -like 'ready*' })) { Start-Sleep -Milliseconds 100 }
    Start-Sleep -Seconds 2
    Add-Memory $log 'idle_before' $server.Id
    for ($i = 0; $i -le $Runs; $i++) {
        Start-Process $client -ArgumentList '--log', "`"$log`"", "`"$Photo`"" -Wait
        Start-Sleep -Milliseconds 1200
    }
    Start-Sleep -Seconds 5
    Add-Memory $log 'idle_after' $server.Id
    Start-Process $exe -ArgumentList '--quit' -Wait
    $server.WaitForExit(5000) | Out-Null
}

foreach ($v in 'jit', 'r2r') {
    $exe = "$Out\$v\StartupSpike.exe"
    Measure-Cold $exe "$Out\$v.cold.log" @()
    Measure-Warm $exe $exe "$Out\$v.warm.log"
}
Measure-Cold "$Out\r2r\StartupSpike.exe" "$Out\r2r.cold-wpfdecode.log" @('--wpf-decode')
if (Test-Path $native) { Measure-Warm "$Out\r2r\StartupSpike.exe" $native "$Out\r2r.warm-native.log" }

Get-ChildItem "$Out\*.log" | ForEach-Object { "== $($_.Name)"; Get-Content $_ }
