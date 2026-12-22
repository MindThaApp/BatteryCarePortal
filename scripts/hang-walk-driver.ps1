<#
Runs ON the hidden desktop (started there by run-hang-walk.ps1, never on the desktop in use). Starts its own check run of the
app (simulated battery, own data root), drives it through UI Automation only (no mouse or keyboard input), writes what it
sees to -Out, then closes the app's windows and ends only the process it started.
Only windows of class WinUIDesktopWin32WindowClass that belong to that process are touched; every window it closes is logged
with its class.
Scenario "welcome": Turn on in the welcome is the first write; then a second welcome click and the Charging page switch.
Scenario "startup": the start-up re-apply is the first write; then the Charging page switch.
#>
param(
  [Parameter(Mandatory = $true)][string]$Exe,
  [Parameter(Mandatory = $true)][string]$Root,
  [Parameter(Mandatory = $true)][ValidateSet("welcome", "startup")][string]$Scenario,
  [Parameter(Mandatory = $true)][string]$Out,
  [int]$HangSeconds = 75
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$PC = [System.Windows.Automation.PropertyCondition]
$WinClass = "WinUIDesktopWin32WindowClass"

function Say([string]$t) { Add-Content -Path $Out -Value ("{0:HH:mm:ss} {1}" -f (Get-Date), $t) -Encoding UTF8 }

$psi = New-Object System.Diagnostics.ProcessStartInfo $Exe, ("--check-run --offscreen `"--data-root=$Root`" --exit-after=" + ($HangSeconds + 90))
$psi.UseShellExecute = $false
$psi.WorkingDirectory = Split-Path -Parent $Exe
$app = [System.Diagnostics.Process]::Start($psi)
$started = Get-Date
Say "started app pid $($app.Id) scenario $Scenario"

function AppWindows {
  $cond = New-Object System.Windows.Automation.AndCondition (
    (New-Object $PC ($AE::ProcessIdProperty, $app.Id)),
    (New-Object $PC ($AE::ClassNameProperty, $WinClass)))
  @($AE::RootElement.FindAll($TS::Children, $cond))
}

function ById($root, [string]$id) { $root.FindFirst($TS::Descendants, (New-Object $PC ($AE::AutomationIdProperty, $id))) }

function WindowWith([string]$id, [int]$seconds) {
  $end = (Get-Date).AddSeconds($seconds)
  while ((Get-Date) -lt $end) {
    foreach ($w in AppWindows) { if (ById $w $id) { return $w } }
    Start-Sleep -Milliseconds 500
  }
  return $null
}

function Invoke-Element($e, [string]$what) {
  if ($null -eq $e) { Say "$what : not found"; return $false }
  if (-not $e.Current.IsEnabled) { Say "$what : disabled, not clicked (tooltip/help '$($e.Current.HelpText)')"; return $false }
  $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  Say "$what : clicked"
  return $true
}

function Report([string]$when) {
  $main = WindowWith "UnavailableText" 2
  if ($null -eq $main) { Say "$when : Charging page not found"; return }
  $status = ById $main "UnavailableText"
  $switch = ById $main "LimitSwitch"
  $primary = ById $main "PrimaryActionButton"
  $sw = if ($switch) { "switch enabled=$($switch.Current.IsEnabled)" } else { "switch hidden" }
  $pa = if ($primary) { "primary '$($primary.Current.Name)' enabled=$($primary.Current.IsEnabled)" } else { "no primary" }
  Say "$when : status '$($status.Current.Name)'; $sw; $pa"
}

function Toggle-Switch([string]$what) {
  $main = WindowWith "LimitSwitch" 2
  $switch = if ($main) { ById $main "LimitSwitch" } else { $null }
  if ($null -eq $switch) { Say "$what : switch not found"; return }
  if (-not $switch.Current.IsEnabled) { Say "$what : switch disabled, not toggled"; return }
  $switch.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
  Say "$what : switch toggled"
}

function Open-Charging {
  $main = WindowWith "Nav" 5
  if ($null -eq $main) {
    foreach ($w in AppWindows) { if ($w.FindFirst($TS::Descendants, (New-Object $PC ($AE::NameProperty, "Charging")))) { $main = $w; break } }
  }
  if ($null -eq $main) { Say "main window not found"; return }
  $item = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.AndCondition (
    (New-Object $PC ($AE::NameProperty, "Charging")),
    (New-Object $PC ($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))))
  if ($null -eq $item) { Say "Charging item not found"; return }
  try { $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
  catch { $item.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
  Say "Charging page opened"
}

$firstWrite = Get-Date
try {
  if ($Scenario -eq "welcome") {
    $welcome = WindowWith "NextButton" 40
    if ($null -eq $welcome) { Say "welcome not found" }
    else {
      for ($i = 0; $i -lt 4 -and -not (ById $welcome "ActionButton"); $i++) {
        Invoke-Element (ById $welcome "NextButton") "welcome Next" | Out-Null
        Start-Sleep -Milliseconds 800
      }
      Invoke-Element (ById $welcome "ActionButton") "welcome Turn on (first write)" | Out-Null
      $firstWrite = Get-Date
      Start-Sleep -Seconds 2
      Invoke-Element (ById $welcome "ActionButton") "welcome Turn on again during the hang" | Out-Null
    }
  } else {
    $firstWrite = $started.AddSeconds(3)
    Start-Sleep -Seconds 5
  }
  Open-Charging
  Start-Sleep -Seconds 3
  Report "during the hang"
  Toggle-Switch "Charging switch during the hang"
  $wait = 65 - ((Get-Date) - $firstWrite).TotalSeconds
  if ($wait -gt 0) { Start-Sleep -Seconds $wait }
  Report "after 60 s"
  Toggle-Switch "Charging switch after 60 s"
  $wait = $HangSeconds + 15 - ((Get-Date) - $firstWrite).TotalSeconds
  if ($wait -gt 0) { Start-Sleep -Seconds $wait }
  Report "after the hang ended"
} catch {
  Say "driver error: $($_.Exception.Message)"
} finally {
  foreach ($w in AppWindows) {
    $class = $w.Current.ClassName
    if ($class -ne $WinClass) { continue }
    try { $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); Say "closed window class $class '$($w.Current.Name)'" }
    catch { Say "could not close window class $class" }
  }
  if (-not $app.WaitForExit(15000)) { $app.Kill(); Say "ended own app pid $($app.Id)" } else { Say "app exited" }
}
