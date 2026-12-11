# SPDX-License-Identifier: GPL-3.0-or-later
param(
    [Parameter(Mandatory)][string]$ClassyInstall,
    [Parameter(Mandatory)][string]$LarpInstall,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference='Stop'
$dest=[IO.Path]::GetFullPath($Destination)
$classy=[IO.Path]::GetFullPath($ClassyInstall)
$larp=[IO.Path]::GetFullPath($LarpInstall)
if(Test-Path -LiteralPath $dest){throw 'Use a new folder; existing installations are preserved.'}
if(!(Test-Path -LiteralPath (Join-Path $classy 'victory.exe')) -or !(Test-Path -LiteralPath (Join-Path $larp 'bin\larp.exe'))){throw 'Both reference runtimes are required.'}
if((Get-Content -LiteralPath (Join-Path $larp 'BUILD.txt') -Raw) -notmatch 'f2d29fea48a920b608c2e750d25ebfe06e0288c2'){throw 'This integration targets LarpCity 1.3.0 f2d29fea only.'}
New-Item -ItemType Directory -Force $dest | Out-Null
function Copy-Tree([string]$from,[string]$to){
    if(!(Test-Path -LiteralPath $from)){return}
    & robocopy $from $to /E /XJ /R:1 /W:1 /MT:4 /NFL /NDL /NJH /NJS /NP /XF '*.log' '*.tmp' | Out-Null
    if($LASTEXITCODE -ge 8){throw "Copy failed: $from"}
}
foreach($name in 'Classy.exe','victory.exe','play-foxhound.ps1','get-amd-fsr.ps1','get-mfg-unlocker.ps1','get-nvidia-sdks.ps1','truekeys.dll','truekeys.ini','input_icons_truekeys.gfx','LICENSE','CREDITS.md','THIRD-PARTY-NOTICES.md','TrueKeys-LICENSE.txt','Kenney-Input-LICENSE.txt'){
    $path=Join-Path $classy $name
    if(Test-Path -LiteralPath $path){Copy-Item -LiteralPath $path -Destination (Join-Path $dest $name)}
}
foreach($name in 'shaders','licenses','nvidia-sdk','VIctoryTrainer','profile','scripts'){Copy-Tree (Join-Path $classy $name) (Join-Path $dest $name)}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'start-dual-runtime.ps1') -Destination (Join-Path $dest 'scripts\start-dual-runtime.ps1')
$target=Join-Path $dest 'runtimes\larpcity'
foreach($name in 'bin','data','cache'){Copy-Tree (Join-Path $larp $name) (Join-Path $target $name)}
foreach($name in 'options.ini','launcher.ini','controls.ini','controls.example.ini','game-dir.txt','BUILD.txt','LICENSE.txt','installed-mods.json'){
    $path=Join-Path $larp $name
    if(Test-Path -LiteralPath $path){Copy-Item -LiteralPath $path -Destination (Join-Path $target $name)}
}
if(Test-Path -LiteralPath (Join-Path $larp 'mods')){Copy-Tree (Join-Path $larp 'mods') (Join-Path $target 'mods')}
$referenceHash=(Get-FileHash -LiteralPath (Join-Path $larp 'bin\larp.exe')).Hash
if((Get-FileHash -LiteralPath (Join-Path $target 'bin\larp.exe')).Hash -ne $referenceHash){throw 'The working LarpCity executable was changed during copying.'}
$record=@{SourceRevision='f2d29fea48a920b608c2e750d25ebfe06e0288c2';WorkingExecutableSHA256=$referenceHash;PublishedBuildSHA256='486050EC3B81A4688138F298DB549116249FFE67E558EEB55B51638903C4115C';Note='Installed Ignition can alter executable branding. Working executable copied unchanged; no private data belongs in public packages.'}
$record | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $target 'reference-runtime.json')
$cfg=Get-Content -LiteralPath (Join-Path $classy 'profiles\settings-Control.json') -Raw | ConvertFrom-Json
$cfg | Add-Member -NotePropertyName Runtime -NotePropertyValue larpcity -Force
$cfg | Add-Member -NotePropertyName LarpRoot -NotePropertyValue $target -Force
$cfg.TrainerDir=Join-Path $dest 'VIctoryTrainer'
$cfg.EnvOverrides=$cfg.EnvOverrides -replace '(?im)^VICTORY_STREAMLINE_DIR=.*$',('VICTORY_STREAMLINE_DIR='+(Join-Path $dest 'nvidia-sdk\Streamline\bin\x64'))
[IO.File]::WriteAllText((Join-Path $dest 'classy-dual.json'),($cfg | ConvertTo-Json -Depth 20),[Text.UTF8Encoding]::new($false))
Set-Content -LiteralPath (Join-Path $dest 'PLAY.cmd') -Value '@echo off','powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start-dual-runtime.ps1"'
Write-Host "Staged independent dual-runtime test: $dest"
