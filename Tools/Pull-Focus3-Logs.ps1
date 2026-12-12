# Retrieve TrafficControlVR logs from a connected VIVE Focus 3: the game's CSV and diagnostics files plus logcat.
# Usage:  Tools\Pull-Focus3-Logs.cmd   or   powershell -NoProfile -ExecutionPolicy Bypass -File Tools\Pull-Focus3-Logs.ps1 [-Serial id]
param([string]$Serial = "")
$ErrorActionPreference = "Stop"
$Package = "com.xrlabs.trafficcontrolvr"
$Root = Split-Path -Parent $PSScriptRoot

function Find-Adb {
    $candidates = @()
    if ($env:ANDROID_HOME) { $candidates += Join-Path $env:ANDROID_HOME "platform-tools\adb.exe" }
    $candidates += Get-ChildItem "C:\Program Files\Unity\Hub\Editor\*\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe" -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName }
    $candidates += Join-Path $env:LOCALAPPDATA "Android\Sdk\platform-tools\adb.exe"
    $onPath = Get-Command adb.exe -ErrorAction SilentlyContinue
    if ($onPath) { $candidates += $onPath.Source }
    foreach ($c in $candidates) { if ($c -and (Test-Path $c)) { return $c } }
    throw "adb.exe not found."
}

$adb = Find-Adb
& $adb start-server | Out-Null
$lines = (& $adb devices) | Select-Object -Skip 1 | Where-Object { $_ -match "\tdevice$" }
if (-not $lines) { Write-Host "No authorized device connected (check the cable and the USB debugging prompt in the headset)." -ForegroundColor Red; exit 1 }
if ($Serial -eq "") { $Serial = ($lines | Select-Object -First 1).Split("`t")[0] }
$s = @("-s", $Serial)
$out = Join-Path $Root ("Logs\Headset\pull-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
New-Item -ItemType Directory -Force $out | Out-Null
& $adb @s pull "/sdcard/Android/data/$Package/files/TrafficDemoLogs" $out
& $adb @s logcat -d -v time -s Unity:V | Set-Content -Encoding utf8 (Join-Path $out "logcat_unity.txt")
& $adb @s logcat -d -v time | Select-String -Pattern "OpenXR|VIVE|XrTracker|HandTracking|Unity|AndroidRuntime|FATAL" | ForEach-Object { $_.ToString() } | Set-Content -Encoding utf8 (Join-Path $out "logcat_xr.txt")
"firmware=$((& $adb @s shell getprop ro.build.display.id).Trim())" | Set-Content -Encoding utf8 (Join-Path $out "device.txt")
Write-Host "Saved to $out" -ForegroundColor Green
Get-ChildItem -Recurse $out | Select-Object FullName, Length | Format-Table -AutoSize
