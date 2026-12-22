<#
"Never answers, reads hang" walk: the simulated laptop does not answer a limit write and its reads hang until the hang ends
(HangEndsAfterSeconds). Two check runs, each on a hidden desktop of its own (hidden-desktop.ps1), driven by UI Automation:
  1. welcome: Turn on in the welcome is the first write; a second welcome click and the Charging switch follow during the hang.
  2. startup: the same data root with the app's limit saved but the laptop reporting it off and a re-apply pending, so the
     start-up re-apply is the first write; the Charging switch follows during the hang.
After each run the check-run log must show exactly one simulated limit write. The tray icon and its menu do not exist in a
check run, so the tray paths are covered by the unit tests only.

Use:  powershell -NoProfile -File run-hang-walk.ps1 -Exe <own copy>\BatteryCarePortal.App.exe [-HangSeconds 75]
It stops only the processes it started and removes only the data folder it made.
#>
param(
  [Parameter(Mandatory = $true)][string]$Exe,
  [int]$HangSeconds = 75
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "hidden-desktop.ps1")
$exePath = (Resolve-Path $Exe).Path
$driver = Join-Path $PSScriptRoot "hang-walk-driver.ps1"
$ps = Join-Path $env:SystemRoot "System32\WindowsPowerShell\v1.0\powershell.exe"
$root = Join-Path $env:TEMP ("bcp-hangwalk-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory $root | Out-Null
$bad = $false

function Start-File([string]$extra) {
  '{"Version":1,"WriteAnswer":"never-reads-hang","HangEndsAfterSeconds":' + $HangSeconds + $extra + '}' |
    Set-Content (Join-Path $root "check-run-start.json") -Encoding ASCII
}

function Write-Count {
  $logFile = Join-Path $root "logs\check-run.log"
  if (-not (Test-Path $logFile)) { return -1 }
  @(Get-Content $logFile -Encoding UTF8 | Where-Object { $_ -match 'simulated limit write \d+ started' }).Count
}

function Run-Scenario([string]$scenario) {
  $out = Join-Path $root "walk-$scenario.txt"
  $before = Write-Count; if ($before -lt 0) { $before = 0 }
  $driverArgs = "-NoProfile -ExecutionPolicy Bypass -File `"$driver`" -Exe `"$exePath`" -Root `"$root`" -Scenario $scenario -Out `"$out`" -HangSeconds $HangSeconds"
  $code = Invoke-OnHiddenDesktop -Exe $ps -Arguments $driverArgs -TimeoutSeconds ($HangSeconds + 180)
  $writes = (Write-Count) - $before
  if (Test-Path $out) { Get-Content $out -Encoding UTF8 | ForEach-Object { "  $_" } }
  "$scenario : simulated limit writes in this run = $writes (driver exit $code)"
  if ($writes -ne 1) { $script:bad = $true }
}

try {
  Start-File ""
  Run-Scenario "welcome"

  # The app's limit stays saved; the laptop reports it off and a re-apply is pending: the next start puts it back.
  $intentFile = Join-Path $root "charge-intent.json"
  if (Test-Path $intentFile) {
    $intent = Get-Content $intentFile -Raw | ConvertFrom-Json
    "intent after run 1: managed=$($intent.Managed) on=$($intent.LimitOn) limit=$($intent.Limit)"
    $intent.NeedsReapply = $true
    $intent | ConvertTo-Json -Depth 5 | Set-Content $intentFile -Encoding UTF8
  } else { "no intent after run 1"; $bad = $true }
  Start-File ',"Limit":100'
  Run-Scenario "startup"
} finally {
  if ($root -like "*\bcp-hangwalk-*") { Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($bad) { "HANG-WALK FAILED"; exit 1 }
"HANG-WALK OK"
exit 0
