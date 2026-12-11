# SPDX-License-Identifier: GPL-3.0-or-later
param([string]$InstallRoot=(Join-Path $PSScriptRoot '..'))
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath($InstallRoot)
$exe=Join-Path $root 'Classy.exe'
if (!(Test-Path -LiteralPath $exe)) { throw 'Classy.exe is missing; install the flat payload first.' }
$profile=Join-Path $root 'profile'
$configs=Join-Path $root 'profiles'
New-Item -ItemType Directory -Force $profile,$configs | Out-Null
$start=[Diagnostics.ProcessStartInfo]::new($exe)
$start.WorkingDirectory=$root
$start.UseShellExecute=$false
$start.Arguments='--config "'+(Join-Path $configs 'settings.json')+'"'
$start.EnvironmentVariables['LOCALAPPDATA']=$profile
$start.EnvironmentVariables['VICTORY_DATA_DIR']=Join-Path $profile 'victory\data'
$start.EnvironmentVariables['VICTORY_CACHE_DIR']=Join-Path $profile 'victory\cache'
$start.EnvironmentVariables['CLASSY_SETTINGS_FILE']=Join-Path $profile 'victory-settings.txt'
$start.EnvironmentVariables['VICTORY_PIPELINE_WORKERS']='6'
$start.EnvironmentVariables['VICTORY_BUILD_NAME']='Classy-2.0.0'
[Diagnostics.Process]::Start($start) | Out-Null
