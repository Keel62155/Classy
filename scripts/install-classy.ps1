param([string]$Destination = '', [switch]$NoLaunch)
$ErrorActionPreference = 'Stop'
if (!$Destination) { $Destination = Join-Path $PSScriptRoot 'Classy-1.0.1' }
$Destination = [IO.Path]::GetFullPath($Destination)
$layout = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'install-layout.json') -Raw | ConvertFrom-Json
foreach ($entry in $layout) {
    if ([IO.Path]::GetFileName($entry.Payload) -ne $entry.Payload) { throw 'Invalid payload name' }
    $target = [IO.Path]::GetFullPath((Join-Path $Destination $entry.Target))
    if (!$target.StartsWith($Destination.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid installation path' }
    $source = Join-Path $PSScriptRoot $entry.Payload
    if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $entry.SHA256) { throw "Damaged payload: $($entry.Payload)" }
    New-Item -ItemType Directory -Force (Split-Path $target -Parent) | Out-Null
    if (Test-Path -LiteralPath $target) {
        if ((Get-FileHash -LiteralPath $target).Hash -eq $entry.SHA256) { continue }
        # Keep personal bindings and install updated defaults beside them.
        if ($entry.Target -eq 'truekeys.ini') { Copy-Item -LiteralPath $source -Destination ($target + '.new-defaults') -Force; continue }
        $backup = Join-Path $Destination ('update-backups\' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '\' + $entry.Target)
        New-Item -ItemType Directory -Force (Split-Path $backup -Parent) | Out-Null
        Copy-Item -LiteralPath $target -Destination $backup
    }
    Copy-Item -LiteralPath $source -Destination $target -Force
}
Write-Host "Installed Classy 1.0.1: $Destination"
if (!$NoLaunch) { Start-Process -FilePath (Join-Path $Destination 'Classy.exe') -WorkingDirectory $Destination }
