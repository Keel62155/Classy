<#
.SYNOPSIS
Builds Classy: the launcher, the runtime and VIctoryTrainer, staged as one ready-to-run folder and a ZIP.

.DESCRIPTION
Builds victory.exe (cargo), Classy.exe (dotnet publish of launcher\src\Classy) and VIctoryTrainer (CMake:
shvi_core.dll, trainer.asi and the victory_density.asi world-density plugin), then stages them as:

  <Out>\Classy.exe, shaders\, victory.exe, play-foxhound.ps1, get-*.ps1, Get-*.cmd, truekeys.dll, truekeys.ini, input_icons_truekeys.gfx
  <Out>\LICENSE, CREDITS.md, THIRD-PARTY-NOTICES.md, licenses\dotnet\
  <Out>\VIctoryTrainer\shvi\shvi_core.dll
                           plugins\trainer.asi, plugins\victory_density.asi
                           natives\1794606036.json, trainer_vehicle_catalog.txt
  <Out>\VIctoryTrainer\LICENSE, NOTICE.md, licenses\
  <Out>\BUILD-INFO.txt

Creates a flat ZIP beside Out. INSTALL.cmd restores shader/trainer subdirectories.
Required license and attribution notices are included; development reports are excluded.

"Play with VIctoryTrainer" uses the VIctoryTrainer folder next to Classy.exe, so nothing is installed
anywhere else.

Needs Rust (rust-toolchain.toml), the .NET 10 SDK, Visual Studio 2022 with "Desktop development with C++"
and CMake 3.24 or newer. The trainer's C/C++ dependencies come from third_party\ (no download).

.EXAMPLE
.\BUILD.cmd
.EXAMPLE
.\scripts\build-classy.ps1 -Out D:\Games\Classy -Jobs 2 -TrainerTests
#>
param(
    # Where the finished folder goes (default dist\Classy). Existing owned output
    # retains profiles and user bindings.
    [string]$Out = '',
    # Compiler jobs for cargo, dotnet and MSBuild.
    [ValidateRange(1, 6)][int]$Jobs = 6,
    # Priority for this script and every compiler it starts (they inherit it).
    [ValidateSet('Idle', 'BelowNormal', 'Normal')][string]$Priority = 'Idle',
    # The VIctoryTrainer source tree (default trainer\VIctoryTrainer).
    [string]$TrainerSource = '',
    # A folder holding imgui, minhook, zycore and zydis at the commits pinned in the trainer's
    # CMakeLists.txt (default third_party). Pass 'download' to let CMake fetch them from GitHub instead.
    [string]$TrainerDeps = '',
    # Also build and run the trainer's unit tests (trainer_logic).
    [switch]$TrainerTests,
    # Use the victory.exe already built in the cargo target folder.
    [switch]$SkipVictory,
    # Do not make the ZIP.
    [switch]$NoZip,
    # Keep local paths (your user folder, this checkout) in victory.exe. By default they are remapped,
    # as in release builds, so the exe does not carry your user name.
    [switch]$KeepPaths
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $Out) { $Out = Join-Path $root 'dist\Classy' }
$Out = [IO.Path]::GetFullPath($Out)
if (-not $TrainerSource) {
    $updatedTrainer = Join-Path $root 'trainer\VIctoryTrainer-2.2.0'
    $TrainerSource = if (Test-Path -LiteralPath (Join-Path $updatedTrainer 'CMakeLists.txt')) { $updatedTrainer } else { Join-Path $root 'trainer\VIctoryTrainer' }
}
$TrainerSource = [IO.Path]::GetFullPath($TrainerSource)
if (-not $TrainerDeps) {
    $trainerVendoredDeps = Join-Path $TrainerSource 'third_party'
    $TrainerDeps = if (Test-Path -LiteralPath (Join-Path $trainerVendoredDeps 'imgui\imgui.cpp')) { $trainerVendoredDeps } else { Join-Path $root 'third_party' }
}
$work = Join-Path $root 'target\classy-build'  # target\ is git-ignored
$project = Join-Path $root 'launcher\src\Classy\Classy.csproj'
(Get-Process -Id $PID).PriorityClass = $Priority

function Clear-BuildDirectory([string]$path) {
    $resolved = [IO.Path]::GetFullPath($path)
    $boundary = [IO.Path]::GetFullPath($work).TrimEnd('\') + '\'
    if (!$resolved.StartsWith($boundary, [StringComparison]::OrdinalIgnoreCase)) { throw "Refusing cleanup outside build directory" }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
function Step([string]$m) { Write-Host "== $m" -ForegroundColor Cyan }
function Invoke-Tool([string]$exe, [string[]]$arguments) {
    # Compilers write progress to stderr; under Windows PowerShell's Stop that would end the script.
    $eap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $exe @arguments } finally { $ErrorActionPreference = $eap }
    if ($LASTEXITCODE -ne 0) { throw "$exe $($arguments -join ' ') failed with exit code $LASTEXITCODE" }
}
function Get-GitLine([string[]]$arguments) {
    $eap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $r = & git -C $root @arguments 2>$null } catch { $r = $null } finally { $ErrorActionPreference = $eap }
    return $r
}
function Copy-Into([string]$from, [string]$to) {
    if (-not (Test-Path -LiteralPath $from -PathType Leaf)) { throw "missing build output: $from" }
    New-Item -ItemType Directory -Force (Split-Path $to -Parent) | Out-Null
    if ([IO.Path]::GetFileName($to) -eq 'truekeys.ini' -and (Test-Path -LiteralPath $to)) {
        if ((Get-FileHash -LiteralPath $from).Hash -ne (Get-FileHash -LiteralPath $to).Hash) {
            Copy-Item -LiteralPath $from -Destination ($to + '.new-defaults') -Force
        }
        return
    }
    Copy-Item -LiteralPath $from -Destination $to -Force
}

foreach ($tool in 'cargo', 'cmake', 'dotnet') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool is not on PATH (see the requirements at the top of this script)." }
}
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "no <Version> in $project" }

# ------------------------------------------------------------------ trainer source
if (-not (Test-Path -LiteralPath (Join-Path $TrainerSource 'CMakeLists.txt'))) { throw "VIctoryTrainer source not found at $TrainerSource." }
$trainerVersion = 'unknown'
$versionLine = Select-String -LiteralPath (Join-Path $TrainerSource 'samples\trainer\trainer.hpp') -Pattern 'kVictoryTrainerVersion = "([^"]+)"' | Select-Object -First 1
if ($versionLine) { $trainerVersion = $versionLine.Matches[0].Groups[1].Value }
Write-Host "Classy $version, VIctoryTrainer $trainerVersion"

# ------------------------------------------------------------------ victory.exe
$cargoTarget = if ($env:CARGO_TARGET_DIR) { $env:CARGO_TARGET_DIR } else { Join-Path $root 'target' }
if (-not $KeepPaths) {
    # rustc uses the last matching prefix, so the checkout (which may sit inside the user folder) goes last.
    $flags = @()
    if ($env:RUSTFLAGS) { $flags += $env:RUSTFLAGS -split '\s+' | Where-Object { $_ } }
    if ($env:USERPROFILE) { $flags += "--remap-path-prefix=$($env:USERPROFILE)=~" }
    if ($env:CARGO_HOME) { $flags += "--remap-path-prefix=$($env:CARGO_HOME)=cargo-home" }
    $flags += "--remap-path-prefix=$root=classy", '-C', 'link-arg=/PDBALTPATH:%_PDB%'
    $env:CARGO_ENCODED_RUSTFLAGS = $flags -join [char]0x1f
    # Different flags rebuild everything: keep this build apart from a plain "cargo build".
    if (-not $env:CARGO_TARGET_DIR) { $cargoTarget = Join-Path $work 'cargo' }
    $env:CARGO_TARGET_DIR = $cargoTarget
}
$victory = Join-Path $cargoTarget 'release\victory.exe'
if (-not $SkipVictory) {
    Step "victory.exe (cargo, $Jobs jobs, $Priority priority)"
    Push-Location $root
    try { Invoke-Tool 'cargo' @('build', '--release', '--locked', '-p', 'victory', '--jobs', "$Jobs") }
    finally { Pop-Location }
}
if (-not (Test-Path -LiteralPath $victory)) { throw "victory.exe not found at $victory (build it, or drop -SkipVictory)." }

# ------------------------------------------------------------------ TrueKeys 0.2.1 (original MIT source + host adapter)
Step 'TrueKeys 0.2.1 runtime and contextual icon library'
$adapterRoot = if (Test-Path -LiteralPath (Join-Path $TrainerSource 'compat\classy\scripts\prepare-truekeys.py')) { Join-Path $TrainerSource 'compat\classy' } else { $root }
Invoke-Tool 'python' @((Join-Path $adapterRoot 'scripts\prepare-truekeys.py'))
$truekeysRoot = Join-Path $adapterRoot 'third_party\truekeys'
$truekeysTarget = Join-Path $work 'truekeys'
if (-not $KeepPaths -and $adapterRoot -ne $root) {
    $env:CARGO_ENCODED_RUSTFLAGS += [char]0x1f + "--remap-path-prefix=$TrainerSource=VIctoryTrainer"
}
Invoke-Tool 'cargo' @('build', '--release', '--locked', '--manifest-path', (Join-Path $truekeysRoot 'Cargo.toml'),
    '--target-dir', $truekeysTarget, '-p', 'truekeys-runtime', '--jobs', "$Jobs")

# ------------------------------------------------------------------ Classy.exe
Step "Classy.exe (dotnet publish, $Jobs jobs)"
$publish = Join-Path $work 'classy-publish'
if (Test-Path -LiteralPath $publish) { Clear-BuildDirectory $publish }
Invoke-Tool 'dotnet' @('publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:DebugType=none',
    "-m:$Jobs", '-nologo', '-v:m', '-o', $publish)
$dotnetRoot = Split-Path (Get-Command dotnet).Source -Parent

# ------------------------------------------------------------------ VIctoryTrainer
$tb = Join-Path $work 'victorytrainer'
Step "VIctoryTrainer $trainerVersion (CMake, $Jobs jobs)"
$configure = @('-S', $TrainerSource, '-B', $tb, '-G', 'Visual Studio 17 2022', '-A', 'x64', '-DSHVI_PLATFORM=win64')
if ($TrainerTests) { $configure += '-DSHVI_BUILD_SIM=ON' }
if ($TrainerDeps -eq 'download') {
    $deps = @{ imgui = Join-Path $tb '_deps\imgui-src'; minhook = Join-Path $tb '_deps\minhook-src'
               zycore = Join-Path $tb '_deps\zycore-src'; zydis = Join-Path $tb '_deps\zydis-src' }
} else {
    $d = (Resolve-Path -LiteralPath $TrainerDeps).Path
    $deps = @{ imgui = Join-Path $d 'imgui'; minhook = Join-Path $d 'minhook'; zycore = Join-Path $d 'zycore'; zydis = Join-Path $d 'zydis' }
    $configure += '-DFETCHCONTENT_FULLY_DISCONNECTED=ON'
    foreach ($k in 'imgui', 'minhook', 'zycore', 'zydis') {
        $configure += "-DFETCHCONTENT_SOURCE_DIR_$($k.ToUpperInvariant())=$($deps[$k] -replace '\\', '/')"
    }
}
Invoke-Tool 'cmake' $configure
$targets = @('shvi_core', 'trainer', 'victory_density')
if ($TrainerTests) { $targets += @('shvi_trainer_tests', 'shvi_world_editor_tests', 'shvi_tests', 'shvi_title_finder_tests') }
Invoke-Tool 'cmake' (@('--build', $tb, '--config', 'Release', '--target') + $targets + @('--', "/m:$Jobs", '/p:CL_MPCount=1', '/nologo', '/v:minimal'))
if ($TrainerTests) {
    Step 'trainer unit tests'
    Invoke-Tool 'ctest' @('--test-dir', $tb, '-C', 'Release', '-R', '^(trainer_logic|world_editor|shvi_tests|title_finder_compat)$', '--output-on-failure')
}

# ------------------------------------------------------------------ stage
Step "staging $Out"
$info = Join-Path $Out 'BUILD-INFO.txt'
if (Test-Path -LiteralPath $Out) {
    if (-not ((Test-Path -LiteralPath $info) -and (Select-String -LiteralPath $info -Pattern 'scripts\\build-classy.ps1' -Quiet))) {
        throw "$Out already exists and was not made by this script. Choose another -Out."
    }
    # Preserve profiles, saves and custom bindings when rebuilding an owned staging folder.
}
New-Item -ItemType Directory -Force $Out | Out-Null

$files = [ordered]@{
    'Classy.exe'             = Join-Path $publish 'Classy.exe'
    'victory.exe'            = $victory
    'play-foxhound.ps1'      = Join-Path $root 'scripts\play-foxhound.ps1'
    'get-amd-fsr.ps1'        = Join-Path $root 'scripts\get-amd-fsr.ps1'
    'get-mfg-unlocker.ps1'   = Join-Path $root 'scripts\get-mfg-unlocker.ps1'
    'get-nvidia-sdks.ps1'    = Join-Path $root 'scripts\get-nvidia-sdks.ps1'
    'Get-AMD-FSR.cmd'        = Join-Path $root 'Get-AMD-FSR.cmd'
    'Get-NVIDIA-DLSS.cmd'    = Join-Path $root 'Get-NVIDIA-DLSS.cmd'
    'truekeys.dll'           = Join-Path $truekeysTarget 'release\truekeys_runtime.dll'
    'truekeys.ini'           = Join-Path $truekeysRoot 'config\truekeys.ini'
    'input_icons_truekeys.gfx' = Join-Path $truekeysRoot 'out\input_icons_truekeys.gfx'
    'TrueKeys-LICENSE.txt'   = Join-Path $truekeysRoot 'LICENSE'
    'Kenney-Input-LICENSE.txt' = Join-Path $truekeysRoot 'assets\kenney\License.txt'
    'LICENSE'                = Join-Path $root 'LICENSE'
    'CREDITS.md'             = Join-Path $root 'CREDITS.md'
    'THIRD-PARTY-NOTICES.md' = Join-Path $root 'THIRD-PARTY-NOTICES.md'
    'licenses\dotnet\LICENSE.txt'           = Join-Path $dotnetRoot 'LICENSE.txt'
    'licenses\dotnet\ThirdPartyNotices.txt' = Join-Path $dotnetRoot 'ThirdPartyNotices.txt'
    'VIctoryTrainer\shvi\shvi_core.dll'                = Join-Path $tb 'Release\shvi_core.dll'
    'VIctoryTrainer\shvi\plugins\trainer.asi'          = Join-Path $tb 'shvi\plugins\trainer.asi'
    'VIctoryTrainer\shvi\plugins\victory_density.asi'  = Join-Path $tb 'shvi\plugins\victory_density.asi'
    'VIctoryTrainer\shvi\natives\1794606036.json'      = Join-Path $TrainerSource 'nativedb\db\1794606036\native_table_full.json'
    'VIctoryTrainer\shvi\trainer_vehicle_catalog.txt'  = Join-Path $TrainerSource 'victorytrainer\trainer_vehicle_catalog.txt'
    'VIctoryTrainer\LICENSE'                           = Join-Path $TrainerSource 'LICENSE'
    'VIctoryTrainer\NOTICE.md'                         = Join-Path $TrainerSource 'victorytrainer\NOTICE.md'
    'VIctoryTrainer\licenses\NativeDB-CC-BY-4.0.txt'   = Join-Path $TrainerSource 'nativedb\db\LICENSE'
    'VIctoryTrainer\licenses\VISE-LICENSE.txt'         = Join-Path $TrainerSource 'samples\trainer\vise\LICENSE'
    'VIctoryTrainer\licenses\Kerosene-LICENSE.txt'     = Join-Path $TrainerSource 'samples\trainer\vise\LICENSE-Kerosene.txt'
    'VIctoryTrainer\licenses\MinHook-LICENSE.txt'      = Join-Path $deps.minhook 'LICENSE.txt'
    'VIctoryTrainer\licenses\DearImGui-LICENSE.txt'    = Join-Path $deps.imgui 'LICENSE.txt'
    'VIctoryTrainer\licenses\Zydis-LICENSE.txt'        = Join-Path $deps.zydis 'LICENSE'
    'VIctoryTrainer\licenses\Zycore-LICENSE.txt'       = Join-Path $deps.zycore 'LICENSE'
}
foreach ($name in $files.Keys) { Copy-Into $files[$name] (Join-Path $Out $name) }
Invoke-Tool 'python' @((Join-Path $root 'scripts\set-release-version.py'), (Join-Path $Out 'victory.exe'), '--version', $version)
Get-ChildItem -LiteralPath (Join-Path $publish 'shaders') -Recurse -File | ForEach-Object {
    Copy-Into $_.FullName (Join-Path $Out ('shaders\' + $_.FullName.Substring((Join-Path $publish 'shaders').Length + 1)))
}

# ------------------------------------------------------------------ check
Step 'checking the result'
foreach ($need in 'VIctoryTrainer\shvi\shvi_core.dll', 'VIctoryTrainer\shvi\plugins\trainer.asi') {
    if (-not (Test-Path -LiteralPath (Join-Path $Out $need))) { throw "the trainer is not built in: $need is missing" }
}
$report = Join-Path $work 'selftest.txt'
if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report -Force }
$p = Start-Process -FilePath (Join-Path $Out 'Classy.exe') -ArgumentList '--selftest', "`"$report`"" -PassThru -Wait
$selftest = if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report -Raw } else { '' }
if ($p.ExitCode -ne 0 -or $selftest -notmatch 'ALL PASS') { Write-Host $selftest; throw 'Classy.exe --selftest failed' }
Write-Host 'Classy.exe --selftest: ALL PASS'

$commit = 'unknown'
if ((Test-Path (Join-Path $root '.git')) -and (Get-Command git -ErrorAction SilentlyContinue)) {
    $c = Get-GitLine @('rev-parse', '--short', 'HEAD')
    if ($c) {
        $commit = "$c"
        if (Get-GitLine @('status', '--porcelain')) { $commit += ' (uncommitted changes)' }
    }
}
$lines = @(
    "Classy $version with VIctoryTrainer built in. Built by BUILD.cmd (scripts\build-classy.ps1).",
    "Built:          $((Get-Date).ToString('yyyy-MM-dd HH:mm'))",
    "Source:         $commit",
    "VIctoryTrainer: $trainerVersion",
    '',
    'Start Classy.exe from this folder.',
    '',
    'SHA-256:'
)
foreach ($f in Get-ChildItem -LiteralPath $Out -Recurse -File | Sort-Object FullName) {
    $rel = $f.FullName.Substring($Out.Length + 1)
    $lines += "$((Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $rel"
}
Set-Content -LiteralPath $info -Value $lines -Encoding ASCII

# ------------------------------------------------------------------ zip
if (-not $NoZip) {
    # Flat payload, including all legally required notices. INSTALL.cmd restores
    # the runtime's directory layout locally; no existing profile is replaced.
    $zip = Join-Path (Split-Path $Out -Parent) "Classy-$version.zip"
    $flat = Join-Path $work 'flat-package'
    if (Test-Path -LiteralPath $flat) { Clear-BuildDirectory $flat }
    New-Item -ItemType Directory -Force $flat | Out-Null
    $layout = @()
    $releaseFiles = @($files.Keys | ForEach-Object { [pscustomobject]@{ FullName = $files[$_]; Relative = $_ } })
    $releaseFiles += @(Get-ChildItem -LiteralPath (Join-Path $publish 'shaders') -Recurse -File | ForEach-Object {
        [pscustomobject]@{ FullName = $_.FullName; Relative = 'shaders\' + $_.FullName.Substring((Join-Path $publish 'shaders').Length + 1) }
    })
    # Runtime notices are required even when source is supplied separately.
    # Keep one complete legal bundle instead of many top-level notice files.
    $notices = @($releaseFiles | Where-Object { $_.Relative -match '(?i)(license|notice|credits)' })
    $legalText = "Classy - combined licenses and attribution`r`nOriginal notice paths identify the sections below.`r`n"
    foreach ($notice in $notices) {
        $legalText += "`r`n========== $($notice.Relative) ==========`r`n"
        $legalText += [IO.File]::ReadAllText($notice.FullName) + "`r`n"
    }
    $bundle = Join-Path $work 'LICENSES.txt'
    [IO.File]::WriteAllText($bundle, $legalText, [Text.UTF8Encoding]::new($false))
    $releaseFiles = @($releaseFiles | Where-Object {
        $_.Relative -notmatch '(?i)(license|notice|credits)' -and
        $_.Relative -notin @('Get-AMD-FSR.cmd', 'Get-NVIDIA-DLSS.cmd')
    })
    $releaseFiles += [pscustomobject]@{ FullName = $bundle; Relative = 'LICENSES.txt' }
    foreach ($file in $releaseFiles) {
        $rel = $file.Relative
        if ($rel -eq 'BUILD-INFO.txt') { continue }
        $payload = $rel.Replace('\', '__')
        if (Test-Path -LiteralPath (Join-Path $flat $payload)) { throw "Flat payload collision: $payload" }
        Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $flat $payload) -Force
        $layout += [pscustomobject]@{ Payload = $payload; Target = $rel; SHA256 = (Get-FileHash -LiteralPath $file.FullName).Hash }
    }
    $layout | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $flat 'install-layout.json') -Encoding UTF8
    Copy-Into (Join-Path $root 'scripts\install-classy.ps1') (Join-Path $flat 'install-classy.ps1')
    Copy-Into (Join-Path $root 'INSTALL.cmd') (Join-Path $flat 'INSTALL.cmd')
    Step "zipping $zip"
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    Compress-Archive -Path (Join-Path $flat '*') -DestinationPath $zip -CompressionLevel Optimal

}
Write-Host "Done: $Out (Classy $version, source $commit, VIctoryTrainer $trainerVersion). Start Classy.exe." -ForegroundColor Green
