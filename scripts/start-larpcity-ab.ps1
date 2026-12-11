# SPDX-License-Identifier: GPL-3.0-or-later
param(
    [ValidateSet('Original','Control','HeapTables','Reaper','CpuCombined','PipelineManifest')]
    [string]$Mode='Control',
    [ValidateSet('Off','DLSS2x','Current')][string]$FrameGeneration='Off',
    [string]$InstallRoot=(Join-Path $PSScriptRoot '..'),
    [switch]$PrepareOnly
)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath($InstallRoot)
$exe=Join-Path $root 'Classy.exe'
$profile=Join-Path $root 'profile'
if (!(Test-Path -LiteralPath $exe)) { throw 'Pass the separate test installation as -InstallRoot.' }
if (Get-Process victory -ErrorAction SilentlyContinue) { throw 'Close the current game before switching an A/B runtime.' }
if (Get-Process Classy -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) {
    throw 'Close this test launcher before switching its runtime or settings.'
}
$runtime=if ($Mode -eq 'Original') {'original'} else {'candidate'}
$source=Join-Path $root "runtimes\$runtime\victory.exe"
if (!(Test-Path -LiteralPath $source)) { throw "The $runtime runtime has not been built/staged." }
[IO.File]::Copy($source,(Join-Path $root 'victory.exe'),$true)
$profiles=Join-Path $root 'profiles'
$config=Join-Path $profiles ("settings-$Mode.json")
if (!(Test-Path -LiteralPath $config)) {
    [IO.File]::Copy((Join-Path $profiles 'settings-template.json'),$config)
}
$cfg=Get-Content -LiteralPath $config -Raw | ConvertFrom-Json
$cfg.TrainerDir=Join-Path $root 'VIctoryTrainer'
$cfg.Display='window'
$flags=[ordered]@{
    VICTORY_PIPELINE_WORKERS='6'
    VICTORY_FAST_HEAP_TABLES=if ($Mode -in @('HeapTables','CpuCombined')) {'1'} else {'0'}
    VICTORY_RESOURCE_REAPER=if ($Mode -in @('Reaper','CpuCombined')) {'1'} else {'0'}
}
if ($Mode -eq 'PipelineManifest') {
    $flags.VICTORY_PIPELINE_BLOBS='1'
    $flags.VICTORY_PIPELINE_RECLAIM='1'
    $flags.VICTORY_WARM_MANIFEST='1'
} else {
    $flags.VICTORY_PIPELINE_BLOBS='0'
    $flags.VICTORY_PIPELINE_RECLAIM='0'
    $flags.VICTORY_WARM_MANIFEST='0'
}
$remove=@($flags.Keys)+@('VICTORY_SCRIPTHOOK_DIR','VICTORY_HOME','VICTORY_CONFIG','VICTORY_GAME_DIR','VICTORY_DATA_DIR','VICTORY_CACHE_DIR','VICTORY_STREAMLINE_DIR')
if ($FrameGeneration -ne 'Current') {
    $remove+=@('VICTORY_FRAMEGEN','VICTORY_FSR_FRAMEGEN','VICTORY_FRAMEGEN_X','VICTORY_MENU_FRAMEGEN','VICTORY_MENU_FG_TYPE')
    $cfg.FrameGen=if ($FrameGeneration -eq 'DLSS2x') {'dlss'} else {'off'}
    $cfg.FgMultiplier=2
    $cfg.MfgMultiplier=2
    $cfg.MfgMenu=$false
}
$kept=@($cfg.EnvOverrides -split '\r?\n' | Where-Object {
    $key=($_ -split '=',2)[0].Trim()
    $key -and $key -notin $remove -and $key -notlike 'VICTORY_MENU_*'
})
$cfg.EnvOverrides=(@($kept)+@($flags.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" })+@('VICTORY_STREAMLINE_DIR='+(Join-Path $root 'nvidia-sdk\Streamline\bin\x64'))) -join [Environment]::NewLine
$json=$cfg | ConvertTo-Json -Depth 20
[IO.File]::WriteAllText($config,$json,[Text.UTF8Encoding]::new($false))

if ($PrepareOnly) { Write-Host "Prepared $Mode config without opening the launcher: $config"; return }

# Only the launcher's child environment is changed; no system/user settings.
$profile=Join-Path $root 'profile'
$start=[Diagnostics.ProcessStartInfo]::new($exe)
$start.WorkingDirectory=$root
$start.UseShellExecute=$false
$start.Arguments='--config "'+$config+'"'
$start.EnvironmentVariables['LOCALAPPDATA']=$profile
$start.EnvironmentVariables['VICTORY_DATA_DIR']=Join-Path $profile 'victory\data'
$start.EnvironmentVariables['VICTORY_CACHE_DIR']=Join-Path $profile 'victory\cache'
$start.EnvironmentVariables['CLASSY_SETTINGS_FILE']=Join-Path $profile 'victory-settings.txt'
$start.EnvironmentVariables['VICTORY_PIPELINE_WORKERS']='6'
$launched=[Diagnostics.Process]::Start($start)
Write-Host "Opened Classy A/B launcher: $Mode; requested FG=$FrameGeneration; PID $($launched.Id)"
Write-Host 'The game has not been started. Keep quality, resolution, save and route identical for comparisons.'
