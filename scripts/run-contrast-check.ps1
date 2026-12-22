<#
Contrast check: starts the app as a check run (simulated battery, its own data root under %TEMP%, every window off-screen and
never activated) and reads the real pixels of every visible text and icon on every page and every welcome step.
Matrix: app Dark and Light, each on a Dark and on a Light Windows (the process only acts as if Windows used that theme), with
the Windows accent and with custom accents. Each run then switches accent and theme live and goes through every accent preset
in both themes. Text needs 4.5:1, icons and large text 3:1; a grey surface of the other theme fails too. Disabled controls are
listed, not failed. It also counts the visible items of every page, so a page that opens empty fails.
The Windows theme and accent of the PC are never changed. Every start runs on a hidden desktop of its own (hidden-desktop.ps1),
never on the desktop in use, also with --offscreen.

Use:  powershell -NoProfile -File run-contrast-check.ps1 -Exe <own copy>\BatteryCarePortal.App.exe [-Out <report folder>] [-Only <part of a case name>]
It stops only the processes it started and removes only the data folders it made.
#>
param(
  [Parameter(Mandatory = $true)][string]$Exe,
  [string]$Out = "",
  [string]$Only = "",
  [int]$TimeoutSeconds = 900
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "hidden-desktop.ps1")
$bad = $false
# Theme: 1 Light, 2 Dark. Accent: 0 Windows, 2 Teal, 3 Green, 4 Purple, 5 Orange. Material 2 Solid, Motion 2 Off.
$cases = @(
  @{ Theme = "Dark"; T = 2; Windows = "light"; Accent = "Windows"; A = 0 },
  @{ Theme = "Dark"; T = 2; Windows = "light"; Accent = "Purple"; A = 4 },
  @{ Theme = "Light"; T = 1; Windows = "dark"; Accent = "Windows"; A = 0 },
  @{ Theme = "Light"; T = 1; Windows = "dark"; Accent = "Orange"; A = 5 },
  @{ Theme = "Dark"; T = 2; Windows = "dark"; Accent = "Teal"; A = 2 },
  @{ Theme = "Light"; T = 1; Windows = "light"; Accent = "Green"; A = 3 })
$summary = New-Object System.Collections.Generic.List[string]
$itemLines = New-Object System.Collections.Generic.List[string]
$pages = "Overview", "Charging", "HeatProtection", "PowerFlow", "History", "Settings", "welcome-1", "welcome-2", "welcome-3", "window"
$table = @{}
foreach ($case in $cases) {
  $name = "app-$($case.Theme)-windows-$($case.Windows)-accent-$($case.Accent)".ToLowerInvariant()
  if ($Only -and $name -notlike "*$Only*") { continue }
  $root = Join-Path $env:TEMP ("bcp-contrast-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
  New-Item -ItemType Directory $root | Out-Null
  '{"Version":1,"Appearance":{"Theme":' + $case.T + ',"Accent":' + $case.A + ',"Material":2,"Motion":2}}' | Set-Content (Join-Path $root "battery-settings.json")
  $report = Join-Path $root "contrast.txt"
  # Always on a hidden desktop of its own: the window can never appear on, or take the keyboard from, the desktop in use.
  $code = Invoke-OnHiddenDesktop -Exe $Exe -Arguments "--check-run --offscreen `"--data-root=$root`" --windows-theme=$($case.Windows) --contrast-check" -TimeoutSeconds $TimeoutSeconds
  $exit = if ($code -eq -3) { "timeout, ended" } else { $code }
  if (Test-Path $report) {
    $lines = Get-Content $report -Encoding UTF8
    $fails = @($lines | Where-Object { $_ -like "FAIL *" -or $_ -like "CHECK STOPPED*" })
    $row = @{}
    foreach ($page in $pages) { $row[$page] = "pass" }
    foreach ($f in $fails) {
      if ($f -match '^FAIL (?<stage>.+?/\w+/\w+) (?<page>\S+)') { $row[$Matches.page.TrimEnd(':')] = "FAIL" }
    }
    $table[$name] = $row
    $itemLines.Add("| $name | " + (($lines | Where-Object { $_ -like "items *" }) -replace '^items ', '') + " |")
    $worst = ($lines | Where-Object { $_ -like "worst=*" }) -replace '^worst=', ''
    $summary.Add("| $name | $($lines[-1]) | $($lines[-2]) | exit $exit | $worst |")
    if ($lines[-1] -ne "CONTRAST PASS") { $bad = $true }
    if ($Out) {
      New-Item -ItemType Directory -Force $Out | Out-Null
      Set-Content (Join-Path $Out "$name-failures.txt") -Value $fails -Encoding UTF8
      $pictures = Get-ChildItem (Join-Path $root "contrast-pictures") -Filter *.png -ErrorAction SilentlyContinue
      if ($pictures) { $dir = New-Item -ItemType Directory -Force (Join-Path $Out $name); $pictures | Copy-Item -Destination $dir }
    }
    "$name : $($lines[-2]) $($lines[-1]) exit $exit"
  } else { "$name : NO REPORT exit $exit"; $summary.Add("| $name | NO REPORT | | exit $exit | |"); $bad = $true }
  if ($root -like "*\bcp-contrast-*") { Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($Out) {
  $md = New-Object System.Collections.Generic.List[string]
  $md.Add("# Contrast check"); $md.Add("")
  $md.Add("| Case | Result | Counts | Exit | Lowest ratio against its minimum |"); $md.Add("|---|---|---|---|---|")
  $summary | ForEach-Object { $md.Add($_) }
  $md.Add(""); $md.Add("## Pages per case"); $md.Add("")
  $md.Add("| Case | " + ($pages -join " | ") + " |"); $md.Add("|---|" + (($pages | ForEach-Object { "---" }) -join "|") + "|")
  foreach ($k in $table.Keys | Sort-Object) { $md.Add("| $k | " + (($pages | ForEach-Object { $table[$k][$_] }) -join " | ") + " |") }
  $md.Add(""); $md.Add("## Items per page (visible texts, icons and controls at the start; a main page under a quarter of the median, or a welcome step under 3, fails)"); $md.Add("")
  $md.Add("| Case | Items |"); $md.Add("|---|---|"); $itemLines | ForEach-Object { $md.Add($_) }
  $md.Add(""); $md.Add("Failing pixels per case: the matching *-failures.txt file (empty when the case passed).")
  $md | Set-Content (Join-Path $Out "SUMMARY.md") -Encoding UTF8
}
if ($bad) { "CONTRAST-CHECK FAILED"; exit 1 }
"CONTRAST-CHECK OK"
exit 0
