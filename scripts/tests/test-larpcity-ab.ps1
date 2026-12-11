# SPDX-License-Identifier: GPL-3.0-or-later
$ErrorActionPreference='Stop'
$fixture=Join-Path ([IO.Path]::GetTempPath()) ('classy-ab-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force (Join-Path $fixture 'profiles'),(Join-Path $fixture 'runtimes\original'),(Join-Path $fixture 'runtimes\candidate') | Out-Null
Set-Content -LiteralPath (Join-Path $fixture 'Classy.exe') -Value 'not executed'
foreach($runtime in 'original','candidate') { Set-Content -LiteralPath (Join-Path $fixture "runtimes\$runtime\victory.exe") -Value $runtime }
$template=@{TrainerDir=''; Display=''; FrameGen='off'; FgMultiplier=2; MfgMultiplier=2; MfgMenu=$false; Output='1664x936'; Dlss='performance'; EnvOverrides="VICTORY_DATA_DIR=old`nVICTORY_CACHE_DIR=old`nVICTORY_MENU_PLAY=1`nVICTORY_OUTPUT=1664x936`nVICTORY_TEXTURE_DROP_LEVELS=2"}
$template | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $fixture 'profiles\settings-template.json')
$script=Join-Path (Split-Path $PSScriptRoot -Parent) 'start-larpcity-ab.ps1'
foreach($mode in 'Original','Control','HeapTables','Reaper','CpuCombined','PipelineManifest') {
    & $script -InstallRoot $fixture -Mode $mode -FrameGeneration Off -PrepareOnly
    $cfg=Get-Content (Join-Path $fixture "profiles\settings-$mode.json") -Raw | ConvertFrom-Json
    if($cfg.EnvOverrides -match '(?im)^VICTORY_(?:HOME|CONFIG|GAME_DIR|DATA_DIR|CACHE_DIR|MENU_\w+)\s*='){throw "Reserved override in $mode"}
    if($cfg.EnvOverrides -notmatch '(?m)^VICTORY_PIPELINE_WORKERS=6\r?$'){throw 'Wrong shader-worker count'}
    if($cfg.Output -ne '1664x936' -or $cfg.Dlss -ne 'performance' -or $cfg.EnvOverrides -notmatch 'VICTORY_TEXTURE_DROP_LEVELS=2'){throw 'Graphics changed'}
    if($cfg.FrameGen -ne 'off'){throw 'FG benchmark control changed'}
    & $script -InstallRoot $fixture -Mode $mode -FrameGeneration Current -PrepareOnly
    $again=Get-Content (Join-Path $fixture "profiles\settings-$mode.json") -Raw | ConvertFrom-Json
    if($cfg.EnvOverrides -ne $again.EnvOverrides){throw 'Repeated preparation duplicated or changed overrides'}
}
Write-Host 'PASS: six modes, reserved-path rejection, graphics preservation, six workers and repeated preparation. No executable launched.'
# Delete only the newly generated fixture, after checking its resolved boundary.
$resolved=[IO.Path]::GetFullPath($fixture)
if(!$resolved.StartsWith([IO.Path]::GetFullPath([IO.Path]::GetTempPath()),[StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($resolved) -notlike 'classy-ab-*'){throw 'Unsafe fixture path'}
Remove-Item -LiteralPath $resolved -Recurse -Force
