param([string]$ClassyDir='', [string]$Profile='', [string]$LarpDir='')
$ErrorActionPreference='Stop'
function Get-PayloadHash([string]$Path) {
    $stream=[IO.File]::OpenRead($Path)
    $sha=[Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
    finally { $sha.Dispose(); $stream.Dispose() }
}
if (!$ClassyDir -and !$Profile -and !$LarpDir) {
    $ClassyDir=$env:CLASSY_DIR
    if (!$ClassyDir) { $ClassyDir=Read-Host 'Enter your Classy installation folder' }
}
if ($LarpDir) {
    $LarpDir=[IO.Path]::GetFullPath($LarpDir)
    if (!(Test-Path -LiteralPath (Join-Path $LarpDir 'bin\larp.exe'))) { throw 'Select the LarpCity root containing bin\larp.exe' }
    if (!$Profile) { $Profile=Join-Path $LarpDir 'VIctoryTrainer' }
}
if ($ClassyDir) {
    $ClassyDir=[IO.Path]::GetFullPath($ClassyDir)
    if (!(Test-Path -LiteralPath (Join-Path $ClassyDir 'Classy.exe'))) { throw 'Classy.exe not found; nothing installed' }
    $Profile=Join-Path $ClassyDir 'VIctoryTrainer'
}
if (!$Profile) { throw 'An isolated ScriptHook profile or Classy folder is required' }
$Profile=[IO.Path]::GetFullPath($Profile)
$manifest=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'trainer-install.json') -Raw | ConvertFrom-Json
$plan=@()
foreach ($entry in $manifest.Files) {
    if ([IO.Path]::GetFileName($entry.File) -ne $entry.File) { throw 'Invalid payload name' }
    $source=Join-Path $PSScriptRoot $entry.File
    if ((Get-PayloadHash $source) -ne $entry.SHA256) { throw "Damaged payload: $($entry.File)" }
    if ($entry.Scope -eq 'ClassyInput') {
        # An input adapter is updated only where already installed, and only
        # when it exposes this host's ABI. Never add a competing stand-in loader.
        if (!$ClassyDir) { continue }
        $dest=Join-Path $ClassyDir 'truekeys.dll'
        if (!(Test-Path -LiteralPath $dest)) { continue }
        $old=[Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($dest))
        if (!$old.Contains('truekeys_classy_start') -or !$old.Contains('truekeys_classy_frame')) { throw 'Existing TrueKeys uses another ABI; preserve it and update Classy first' }
        $relative='ClassyInput\truekeys.dll'
    } elseif ($entry.Scope -eq 'LarpLauncher') {
        if (!$LarpDir) { continue }
        $dest=[IO.Path]::GetFullPath((Join-Path $LarpDir $entry.Target))
        if (!$dest.StartsWith($LarpDir.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid LarpCity launcher path' }
        $relative='LarpLauncher\'+$entry.Target
    } else {
        $dest=[IO.Path]::GetFullPath((Join-Path $Profile $entry.Target))
        if (!$dest.StartsWith($Profile.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid destination path' }
        $relative=$entry.Target
    }
    $plan+=@{Source=$source;Dest=$dest;Relative=$relative;Hash=$entry.SHA256}
}
if (Get-Process victory,larp -ErrorAction SilentlyContinue) { throw 'Close the game before updating the trainer' }
if ($LarpDir) {
    $mods=Join-Path $LarpDir 'bin\mods'
    foreach ($folder in @((Join-Path $LarpDir 'mods'),$mods,(Join-Path $env:LOCALAPPDATA 'larp\mods'))) {
        foreach ($item in @(Get-ChildItem -LiteralPath $folder -File -ErrorAction SilentlyContinue)) {
            if ($item.Name -eq 'ViceHook.dll' -or ($item.Name -eq 'shvi_core.dll' -and $folder -ne $mods)) { throw 'Conflicting ScriptHook loader exists; use an isolated runtime' }
        }
    }
    $core=$manifest.Files | Where-Object File -eq 'shvi_core.dll'
    $plan+=@{Source=(Join-Path $PSScriptRoot 'shvi_core.dll');Dest=(Join-Path $mods 'shvi_core.dll');Relative='LarpMods\shvi_core.dll';Hash=$core.SHA256}
}
New-Item -ItemType Directory -Force $Profile | Out-Null
$lock=[IO.File]::Open((Join-Path $Profile '.trainer-install.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
$backup=Join-Path $Profile ('trainer-backups\2.2.0-'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
$done=@()
try {
    foreach ($file in $plan) {
        $existed=Test-Path -LiteralPath $file.Dest
        if ($existed -and (Get-PayloadHash $file.Dest) -eq $file.Hash) { continue }
        New-Item -ItemType Directory -Force (Split-Path $file.Dest -Parent) | Out-Null
        $temp=Join-Path (Split-Path $file.Dest -Parent) ('.trainer-'+[Guid]::NewGuid().ToString('N')+'.tmp')
        $saved=Join-Path $backup $file.Relative
        try {
            [IO.File]::Copy($file.Source,$temp)
            if ($existed) {
                New-Item -ItemType Directory -Force (Split-Path $saved -Parent) | Out-Null
                [IO.File]::Replace($temp,$file.Dest,$saved)
            } else { [IO.File]::Move($temp,$file.Dest) }
            $done+=@{Dest=$file.Dest;Saved=$saved;Existed=$existed}
        } finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force } }
    }
} catch {
    for ($i=$done.Count-1;$i -ge 0;$i--) {
        $file=$done[$i]
        if ($file.Existed) { [IO.File]::Copy($file.Saved,$file.Dest,$true) }
        else { [IO.File]::Delete($file.Dest) }
    }
    throw
} finally { $lock.Dispose() }
Write-Host "VIctoryTrainer 2.2.0 installed: $Profile"
if (Test-Path -LiteralPath $backup) { Write-Host "Previous files: $backup" }
Write-Host 'Settings, unrelated plugins, game files, saves and caches were preserved.'
