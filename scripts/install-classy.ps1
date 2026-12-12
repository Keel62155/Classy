param([string]$Destination = '', [switch]$NoLaunch)
$ErrorActionPreference = 'Stop'
function Get-ReleaseHash([string]$Path) {
    $stream=[IO.File]::OpenRead($Path)
    $sha=[Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
    finally { $sha.Dispose(); $stream.Dispose() }
}
if (!$Destination) { $Destination = Join-Path $PSScriptRoot 'Classy-2.0.1' }
$Destination = [IO.Path]::GetFullPath($Destination)
$layout = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'install-layout.json') -Raw | ConvertFrom-Json
# Validate the entire archive before replacing any installed file.
foreach ($entry in $layout) {
    if ([IO.Path]::GetFileName($entry.Payload) -ne $entry.Payload) { throw 'Invalid payload name' }
    $target = [IO.Path]::GetFullPath((Join-Path $Destination $entry.Target))
    if (!$target.StartsWith($Destination.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid installation path' }
    $source = Join-Path $PSScriptRoot $entry.Payload
    if ((Get-ReleaseHash $source) -ne $entry.SHA256) { throw "Damaged payload: $($entry.Payload)" }
}
$running=Get-Process Classy,larp,victory -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Destination.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase) }
if ($running) { throw 'Close the launcher and game in this destination before updating it.' }
foreach ($entry in $layout) {
    $target = [IO.Path]::GetFullPath((Join-Path $Destination $entry.Target))
    $source = Join-Path $PSScriptRoot $entry.Payload
    New-Item -ItemType Directory -Force (Split-Path $target -Parent) | Out-Null
    if (Test-Path -LiteralPath $target) {
        if ((Get-ReleaseHash $target) -eq $entry.SHA256) { continue }
        # Keep personal bindings and install updated defaults beside them.
        if ($entry.Target -eq 'truekeys.ini' -or $entry.Target -eq 'classy-dual.json' -or $entry.Target -like 'runtimes\larpcity\*.ini') { Copy-Item -LiteralPath $source -Destination ($target + '.new-defaults') -Force; continue }
        $backup = Join-Path $Destination ('update-backups\' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '\' + $entry.Target)
        New-Item -ItemType Directory -Force (Split-Path $backup -Parent) | Out-Null
        Copy-Item -LiteralPath $target -Destination $backup
    }
    Copy-Item -LiteralPath $source -Destination $target -Force
}
Write-Host "Installed Classy 2.0.1: $Destination"
if (!$NoLaunch) { & (Join-Path $Destination 'scripts\start-dual-runtime.ps1') -InstallRoot $Destination }
