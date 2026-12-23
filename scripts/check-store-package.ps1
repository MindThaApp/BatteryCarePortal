<#
.SYNOPSIS
  Checks that every app package in a finished Store upload holds a crash-report address.
.DESCRIPTION
  Reads a .msixupload, .msixbundle or .msix without unpacking it to disk and looks in BatteryCarePortal.App.dll of each
  architecture. Fails when one has no address, or when an upload or bundle does not hold both x64 and arm64.
  The address itself is never printed. Run it on the finished file before it is submitted.
.PARAMETER Path
  The .msixupload, .msixbundle or .msix to check.
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$appDll = 'BatteryCarePortal.App.dll'
$found = @{}

function Read-Entry($entry) {
    $buffer = New-Object IO.MemoryStream
    $stream = $entry.Open()
    try { $stream.CopyTo($buffer) } finally { $stream.Dispose() }
    $buffer.Position = 0
    return , $buffer
}

function Test-Archive($zip, [string]$name) {
    foreach ($entry in @($zip.Entries | Where-Object { $_.FullName -match '\.(msix|msixbundle)$' })) {
        $inner = New-Object IO.Compression.ZipArchive((Read-Entry $entry), [IO.Compression.ZipArchiveMode]::Read)
        try { Test-Archive $inner $entry.Name } finally { $inner.Dispose() }
    }
    if ($name -notlike '*.msix') { return }
    $dll = $zip.Entries | Where-Object { $_.FullName -eq $appDll } | Select-Object -First 1
    if (-not $dll) { throw "${name}: $appDll is missing." }
    # The address is a text constant (UTF-16). Without the zero bytes it reads as plain text, whatever its alignment.
    $text = [Text.Encoding]::GetEncoding(28591).GetString((Read-Entry $dll).ToArray()).Replace("`0", '')
    $script:found[$name] = $text -match 'https://[0-9a-f]{16,}(:[0-9a-f]+)?@[A-Za-z0-9.-]+/[0-9]+'
}

$full = (Resolve-Path -LiteralPath $Path).Path
$zip = [IO.Compression.ZipFile]::OpenRead($full)
try { Test-Archive $zip ([IO.Path]::GetFileName($full)) } finally { $zip.Dispose() }

if ($found.Count -eq 0) { throw 'No app package found in this file.' }
foreach ($name in ($found.Keys | Sort-Object)) {
    Write-Host ("{0}: crash-report address {1}" -f $name, $(if ($found[$name]) { 'PRESENT' } else { 'MISSING' }))
}
if ($full -notlike '*.msix') {
    foreach ($arch in 'x64', 'arm64') {
        if (-not ($found.Keys | Where-Object { $_ -like "*_$arch.msix" })) { throw "No $arch package in this file." }
    }
}
if ($found.Values -contains $false) { throw 'A package has no crash-report address: do not submit it.' }
