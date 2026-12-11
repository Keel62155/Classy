# SPDX-License-Identifier: GPL-3.0-or-later
param(
    [Parameter(Mandatory=$true)][string]$LarpArchive,
    [string]$NvidiaSdk='',
    [string]$Destination='',
    [ValidateRange(1,6)][int]$Jobs=6
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
if(!$Destination){$Destination=Join-Path $root ('dist\Classy-2.0.0-'+(Get-Date -Format 'yyyyMMdd-HHmmss'))}
if(!$NvidiaSdk){$NvidiaSdk=Join-Path $root 'nvidia-sdk\Streamline'}
$trainer=Join-Path $root 'trainer\VIctoryTrainer-2.2.0'
$larp=Join-Path $root 'corresponding-source\LarpCity-1.3.0'
if(!(Test-Path -LiteralPath $LarpArchive)){throw 'Supply the official LarpCity 1.3.0 FULL archive; no game files are needed to build.'}
if(!(Test-Path -LiteralPath (Join-Path $NvidiaSdk 'bin\x64\sl.interposer.dll'))){throw 'Supply the official Streamline runtime directory (Get-NVIDIA-DLSS.cmd can obtain it).'}
New-Item -ItemType Directory -Force $Destination | Out-Null
$stage=Join-Path $root 'target\classy-build\release-stage'
& (Join-Path $PSScriptRoot 'build-classy.ps1') -Out $stage -TrainerSource $trainer -Jobs $Jobs -TrainerTests -NoZip
if($LASTEXITCODE){throw 'Classy component build failed'}
& python (Join-Path $trainer 'victorytrainer\tools\package_standalone.py') $trainer (Join-Path $root 'target\classy-build\victorytrainer') (Join-Path $root 'target\classy-build\trainer-package') --input-dll (Join-Path $stage 'truekeys.dll')
if($LASTEXITCODE){throw 'Standalone trainer packaging failed'}
Copy-Item (Join-Path $root 'target\classy-build\trainer-package\VIctoryTrainer 2.2.0.zip') (Join-Path $Destination 'VIctoryTrainer-2.2.0.zip')
$trainerSource=Join-Path $Destination 'VIctoryTrainer-2.2.0-Source'
& python (Join-Path $trainer 'victorytrainer\tools\export_source.py') $trainer $trainerSource --no-zip
if($LASTEXITCODE){throw 'Trainer source export failed'}
& python (Join-Path $PSScriptRoot 'export-larpcity-checkpoint.py') --trainer-source $trainerSource --stage $stage --source-out (Join-Path $Destination 'Classy-2.0.0-Source') --zip-out (Join-Path $Destination 'Classy-2.0.0.zip') --nvidia-sdk $NvidiaSdk --larp-archive $LarpArchive --larp-source $larp
if($LASTEXITCODE){throw 'Dual-runtime packaging failed'}
Copy-Item (Join-Path $root 'RELEASE-NOTES.md'),(Join-Path $root 'HANDOFF.md') $Destination
$sums=Get-ChildItem $Destination -File | Where-Object Extension -eq '.zip' | ForEach-Object { ((Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()+'  '+$_.Name) }
[IO.File]::WriteAllLines((Join-Path $Destination 'SHA256SUMS.txt'),$sums,[Text.UTF8Encoding]::new($false))
Write-Host "Classy 2.0.0 compatibility preview: $Destination"
