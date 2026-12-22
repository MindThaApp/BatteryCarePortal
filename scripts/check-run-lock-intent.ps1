<#
.SYNOPSIS
    Makes the "locked" saved-state file for a check run: denies the current user read access to
    <DataRoot>\charge-intent.json, or removes that rule again with -Undo.

.DESCRIPTION
    Acts only on a check run's own data root. It refuses, without calling icacls, any path that
    - is relative, is not an existing folder, or is a drive root;
    - is %LOCALAPPDATA% or any folder above it;
    - contains "Packages\" or "\BatteryCarePortal\" (the installed app's real data);
    - is not inside %TEMP% or C:\ProgramData\StreamPortalTest;
    - is, or holds a charge-intent.json that is, a link to somewhere else.
    It only ever touches <DataRoot>\charge-intent.json. Remove the rule (-Undo) before deleting the data root.

.EXAMPLE
    .\scripts\check-run-lock-intent.ps1 -DataRoot "$env:TEMP\bcp-check-locked"
    .\scripts\check-run-lock-intent.ps1 -DataRoot "$env:TEMP\bcp-check-locked" -Undo
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$DataRoot,
    [switch]$Undo,
    # Prints the icacls command instead of running it.
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$ic = [StringComparison]::OrdinalIgnoreCase

function Stop-Refused([string]$Reason) {
    Write-Error -Message "Refused: $Reason Nothing was changed." -ErrorAction Continue
    exit 2
}

function Get-Normalized([string]$Path) {
    [IO.Path]::GetFullPath($Path).TrimEnd('\')
}

function Test-Inside([string]$Path, [string]$Parent) {
    $p = (Get-Normalized $Parent) + '\'
    $Path.StartsWith($p, $ic) -and $Path.Length -gt $p.Length
}

if ([string]::IsNullOrWhiteSpace($DataRoot)) { Stop-Refused 'No data root was given.' }
if ($DataRoot -notmatch '^[A-Za-z]:\\') { Stop-Refused "'$DataRoot' is not a full local path (like C:\...)." }
if ($DataRoot -match '(^|\\)\.\.(\\|$)') { Stop-Refused "'$DataRoot' contains '..'." }

$root = Get-Normalized $DataRoot
# Full paths expand short 8.3 names (like BATTER~1); one that is left could hide a folder name checked below.
if ($root.Contains('~')) { Stop-Refused "'$DataRoot' uses a short folder name that could not be expanded; give the long path." }
if ($root.Length -le 3 -or [IO.Path]::GetPathRoot($root).TrimEnd('\') -ieq $root) { Stop-Refused "'$DataRoot' is a drive root." }
if (-not [IO.Directory]::Exists($root)) { Stop-Refused "'$root' is not an existing folder." }

$localAppData = Get-Normalized ([Environment]::GetFolderPath('LocalApplicationData'))
if ($localAppData -ieq $root -or $localAppData.StartsWith($root + '\', $ic)) { Stop-Refused "'$root' is %LOCALAPPDATA% or a folder above it." }

$probe = $root + '\'
if ($probe.IndexOf('Packages\', $ic) -ge 0) { Stop-Refused "'$root' is inside a Packages folder." }
if ($probe.IndexOf('\BatteryCarePortal\', $ic) -ge 0) { Stop-Refused "'$root' is inside a BatteryCarePortal folder." }

$allowed = @([IO.Path]::GetTempPath(), $env:TEMP, 'C:\ProgramData\StreamPortalTest') | Where-Object { $_ }
if (-not ($allowed | Where-Object { Test-Inside $root $_ })) {
    Stop-Refused "'$root' is not inside %TEMP% or C:\ProgramData\StreamPortalTest."
}

if ((Get-Item -LiteralPath $root -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { Stop-Refused "'$root' is a link." }

$file = Join-Path $root 'charge-intent.json'
if (-not [IO.File]::Exists($file)) { Stop-Refused "'$file' does not exist. Put the check run's charge-intent.json there first." }
if ((Get-Item -LiteralPath $file -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { Stop-Refused "'$file' is a link." }

$account = $env:USERNAME
$arguments = if ($Undo) { @($file, '/remove:d', $account) } else { @($file, '/deny', "${account}:(RD)") }

if ($DryRun) {
    Write-Output ("icacls " + (($arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '))
    exit 0
}

& icacls.exe @arguments | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Error -Message "icacls failed with exit code $LASTEXITCODE." -ErrorAction Continue; exit $LASTEXITCODE }
Write-Output ($(if ($Undo) { "Read access restored: $file" } else { "Read access denied for ${account}: $file" }))
