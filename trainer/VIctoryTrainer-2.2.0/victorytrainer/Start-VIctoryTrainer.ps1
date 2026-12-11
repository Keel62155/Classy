# SPDX-License-Identifier: GPL-3.0-or-later
param([switch]$SeriesS, [switch]$Intro, [string]$Profile=(Join-Path $PSScriptRoot 'VIctoryTrainer'))
$ErrorActionPreference='Stop'
$core=Join-Path $Profile 'shvi\shvi_core.dll'
$mod=Join-Path $PSScriptRoot 'bin\mods\shvi_core.dll'
if (!(Test-Path -LiteralPath $core) -or !(Test-Path -LiteralPath $mod)) { throw 'Install the LarpCity-compatible trainer first' }
if ((Get-FileHash -LiteralPath $core).Hash -ne (Get-FileHash -LiteralPath $mod).Hash) { throw 'Trainer core copies differ; rerun the installer' }
if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'bin\launch.ps1'))) { throw 'This launcher belongs in the LarpCity root containing bin\launch.ps1' }
foreach ($key in 'SHVI_LOAD_DLLS','LARP_LOAD_DLLS','DARNER_LOAD_DLLS','VICTORY_LOAD_DLLS','SHVI_NO_MODS_START') { Remove-Item "Env:$key" -ErrorAction SilentlyContinue }
$env:SHVI_RUNNER_START='1'
$env:SHVI_PROFILE_DIR=[IO.Path]::GetFullPath((Join-Path $Profile 'shvi'))
$env:SHVI_EXPERIMENTAL_VEHICLE='1'
$env:VISE_XINPUT_NO_BOOTSTRAP='1'
# Launch the unchanged executable directly. Never rewrite options.ini.
$opt=@{frame_rate='60';stream_budget='default';pipeline_priority='normal'}
foreach($line in @(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'options.ini') -ErrorAction SilentlyContinue)) {
    if(($line -replace '[;#].*$','') -match '^\s*(\w+)\s*=\s*(.*?)\s*$' -and $opt.ContainsKey($Matches[1])) { $opt[$Matches[1]]=$Matches[2] }
}
if($opt.frame_rate -notin '30','40','60') { throw 'Invalid native frame_rate option' }
if($opt.stream_budget -ne 'default' -and $opt.stream_budget -notmatch '^\d{1,7}$') { throw 'Invalid stream budget option' }
foreach($key in @(Get-ChildItem Env:LARP_*)) { Remove-Item "Env:$($key.Name)" }
$env:LARP_CACHE_DIR=Join-Path $PSScriptRoot 'cache'
$env:LARP_DATA_DIR=Join-Path $PSScriptRoot 'data'
$env:LARP_DLSS_PATH=Join-Path $PSScriptRoot 'bin\dlss'
$env:LARP_FSR_PATH=Join-Path $PSScriptRoot 'bin\fsr'
$env:LARP_FRAME_RATE=$opt.frame_rate
$env:LARP_PRELOAD_THREADS='6'
$env:LARP_PIPELINE_HOLD_PRIORITY=$opt.pipeline_priority
$env:LARP_TRAINER='1'
$env:LARP_LOG='info'
$gameDir=(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'game-dir.txt') -TotalCount 1).Trim()
$title=Join-Path $gameDir 'game_scarlett_master.exe'
if(!(Test-Path -LiteralPath $title)) { throw 'game-dir.txt does not point to the game installation' }
$nativeArgs=@('run',('"'+$title+'"'),'--execute')
if($SeriesS){$nativeArgs+=@('--console','series-s')}
if($opt.stream_budget -ne 'default'){$nativeArgs+=@('--stream-budget',$opt.stream_budget)}
$nativeArgs+='--'
if(!$Intro){$nativeArgs+='-skipToIIS'}
$logs=Join-Path $PSScriptRoot 'logs'
New-Item -ItemType Directory -Force $logs | Out-Null
$stamp=Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$child=Start-Process -FilePath (Join-Path $PSScriptRoot 'bin\larp.exe') -ArgumentList $nativeArgs -WorkingDirectory $PSScriptRoot -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $logs "trainer-$stamp.log") -RedirectStandardError (Join-Path $logs "trainer-$stamp.err.log")
$child.WaitForExit()
exit $child.ExitCode
