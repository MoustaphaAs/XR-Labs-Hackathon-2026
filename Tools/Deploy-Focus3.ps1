# Deploy TrafficControlVR to a VIVE Focus 3 over USB (ADB): check the device, install the APK, launch, collect logs.
# Usage:  Tools\Deploy-Focus3.cmd            (double-click)   or
#         powershell -NoProfile -ExecutionPolicy Bypass -File Tools\Deploy-Focus3.ps1 [-Apk path] [-Serial id] [-LogSeconds 30] [-NoLaunch]
param(
    [string]$Apk = "",
    [string]$Serial = "",
    [int]$LogSeconds = 30,
    [switch]$NoLaunch
)
$ErrorActionPreference = "Stop"
$Package = "com.xrlabs.trafficcontrolvr"
$Root = Split-Path -Parent $PSScriptRoot
if ($Apk -eq "") { $Apk = Join-Path $Root "Builds\Focus3\TrafficControlVR_Focus3.apk" }

function Find-Adb {
    $candidates = @()
    if ($env:ANDROID_HOME) { $candidates += Join-Path $env:ANDROID_HOME "platform-tools\adb.exe" }
    if ($env:ANDROID_SDK_ROOT) { $candidates += Join-Path $env:ANDROID_SDK_ROOT "platform-tools\adb.exe" }
    $candidates += Get-ChildItem "C:\Program Files\Unity\Hub\Editor\*\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe" -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName }
    $candidates += Join-Path $env:LOCALAPPDATA "Android\Sdk\platform-tools\adb.exe"
    $onPath = Get-Command adb.exe -ErrorAction SilentlyContinue
    if ($onPath) { $candidates += $onPath.Source }
    foreach ($c in $candidates) { if ($c -and (Test-Path $c)) { return $c } }
    throw "adb.exe not found. Install Unity's Android module (it ships adb) or the Android platform-tools."
}

function Step($text) { Write-Host ""; Write-Host "== $text" -ForegroundColor Cyan }
function Fail($text) { Write-Host ""; Write-Host "STOPPED: $text" -ForegroundColor Red; exit 1 }

$adb = Find-Adb
Step "ADB: $adb"
& $adb start-server | Out-Null

Step "Looking for the headset"
$lines = (& $adb devices -l) | Select-Object -Skip 1 | Where-Object { $_.Trim() -ne "" }
if (-not $lines) {
    Fail "No device. Connect the Focus 3 with a USB-C data cable, turn on Developer mode and USB debugging in the headset settings, then run this again."
}
$devices = foreach ($l in $lines) { $p = $l -split "\s+"; [pscustomobject]@{ Serial = $p[0]; State = $p[1]; Info = ($p | Select-Object -Skip 2) -join " " } }
$devices | ForEach-Object { Write-Host ("  {0}  {1}  {2}" -f $_.Serial, $_.State, $_.Info) }
if ($Serial -ne "") { $dev = $devices | Where-Object { $_.Serial -eq $Serial } | Select-Object -First 1 }
else { $dev = ($devices | Where-Object { $_.Info -match "Focus|VIVE|htc" } | Select-Object -First 1); if (-not $dev) { $dev = $devices | Select-Object -First 1 } }
if (-not $dev) { Fail "Device $Serial not found." }
if ($dev.State -eq "unauthorized") { Fail "The headset has not authorized this computer. Put the headset on, accept the 'Allow USB debugging' prompt (tick 'Always allow'), then run this again." }
if ($dev.State -ne "device") { Fail "Device state is '$($dev.State)'. Unplug and replug the cable, then run this again." }
$s = @("-s", $dev.Serial)

Step "Headset information"
$model = (& $adb @s shell getprop ro.product.model).Trim()
$fw = (& $adb @s shell getprop ro.build.display.id).Trim()
$android = (& $adb @s shell getprop ro.build.version.release).Trim()
$battery = ((& $adb @s shell dumpsys battery) | Select-String "level:" | Select-Object -First 1).ToString().Trim()
Write-Host "  model: $model   firmware: $fw   android: $android   battery $battery"
if ($model -notmatch "Focus") { Write-Host "  WARNING: this does not look like a VIVE Focus 3." -ForegroundColor Yellow }
Write-Host "  Hand tracking needs firmware 6.0.999.980 or later: compare with the firmware above." -ForegroundColor Yellow

$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$out = Join-Path $Root "Logs\Headset\$stamp"
New-Item -ItemType Directory -Force $out | Out-Null
"model=$model`nfirmware=$fw`nandroid=$android`n$battery`nserial=$($dev.Serial)`napk=$Apk" | Set-Content -Encoding utf8 (Join-Path $out "device.txt")

Step "Installing $Apk"
if (-not (Test-Path $Apk)) { Fail "APK not found: $Apk" }
$install = (& $adb @s install -r -g $Apk 2>&1) -join "`n"
Write-Host $install
$install | Set-Content -Encoding utf8 (Join-Path $out "install.txt")
if ($install -notmatch "Success") { Fail "Install failed (see above). If it says INSTALL_FAILED_UPDATE_INCOMPATIBLE, uninstall the old build first: adb uninstall $Package" }
$ver = (& $adb @s shell dumpsys package $Package) | Select-String "versionName|lastUpdateTime" | ForEach-Object { $_.ToString().Trim() }
$ver | ForEach-Object { Write-Host "  $_" }

if ($NoLaunch) { Step "Installed (not launched). Logs folder: $out"; exit 0 }

Step "Launching (put the headset on now)"
& $adb @s logcat -c
& $adb @s shell am force-stop $Package
& $adb @s shell monkey -p $Package -c android.intent.category.LAUNCHER 1 | Out-Null
Write-Host "  Collecting logs for $LogSeconds s. Follow the calibration prompts in the headset."
Start-Sleep -Seconds $LogSeconds

Step "Collecting logs"
& $adb @s logcat -d -v time -s Unity:V | Set-Content -Encoding utf8 (Join-Path $out "logcat_unity.txt")
& $adb @s logcat -d -v time | Select-String -Pattern "OpenXR|VIVE|XrTracker|HandTracking|Unity|AndroidRuntime|FATAL" | ForEach-Object { $_.ToString() } | Set-Content -Encoding utf8 (Join-Path $out "logcat_xr.txt")
& $adb @s pull "/sdcard/Android/data/$Package/files/TrafficDemoLogs" $out 2>&1 | Out-Null
$unity = Get-Content (Join-Path $out "logcat_unity.txt") -ErrorAction SilentlyContinue
$errors = $unity | Select-String -Pattern "Exception|Error" | Select-Object -First 10
$loader = $unity | Select-String -Pattern "Loader:|Tracker bindings resolved|Hands:" | Select-Object -Last 3
Write-Host "  saved to $out"
if ($loader) { Write-Host "  from the app's diagnostics:"; $loader | ForEach-Object { Write-Host "    $($_.Line.Trim())" } }
if ($errors) { Write-Host "  errors in the Unity log (first 10):" -ForegroundColor Yellow; $errors | ForEach-Object { Write-Host "    $($_.Line.Trim())" } }
else { Write-Host "  no exceptions in the Unity log." -ForegroundColor Green }
Step "Done. Pull more logs later with Tools\Pull-Focus3-Logs.cmd"
