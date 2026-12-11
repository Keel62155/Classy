# SPDX-License-Identifier: GPL-3.0-or-later
param([string]$InstallRoot=(Join-Path $PSScriptRoot '..'))
$root=[IO.Path]::GetFullPath($InstallRoot)
$start=[Diagnostics.ProcessStartInfo]::new((Join-Path $root 'Classy.exe'))
$start.WorkingDirectory=$root
$start.UseShellExecute=$false
$start.Arguments='--config "'+(Join-Path $root 'classy-dual.json')+'"'
$start.EnvironmentVariables['LOCALAPPDATA']=Join-Path $root 'profile'
$start.EnvironmentVariables['VICTORY_DATA_DIR']=Join-Path $root 'profile\victory\data'
$start.EnvironmentVariables['VICTORY_CACHE_DIR']=Join-Path $root 'profile\victory\cache'
$start.EnvironmentVariables['CLASSY_SETTINGS_FILE']=Join-Path $root 'profile\victory-settings.txt'
$start.EnvironmentVariables['VICTORY_PIPELINE_WORKERS']='6'
$start.EnvironmentVariables['VICTORY_BUILD_NAME']='Classy-2.0.0'
[Diagnostics.Process]::Start($start) | Out-Null
