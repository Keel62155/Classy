<#
.SYNOPSIS
Builds Classy: the launcher, the runtime and VIctoryTrainer, staged as one ready-to-run folder and a ZIP.

.DESCRIPTION
Builds victory.exe (cargo), Classy.exe (dotnet publish of launcher\src\Classy) and VIctoryTrainer (CMake:
shvi_core.dll, trainer.asi and the victory_density.asi world-density plugin), then stages them as:

  <Out>\Classy.exe, shaders\, victory.exe, play-foxhound.ps1, get-*.ps1, Get-*.cmd, bindings.ini
  <Out>\LICENSE, CREDITS.md, THIRD-PARTY-NOTICES.md, licenses\dotnet\
  <Out>\VIctoryTrainer\shvi\shvi_core.dll
                           plugins\trainer.asi, plugins\victory_density.asi
                           natives\1794606036.json, trainer_vehicle_catalog.txt
  <Out>\VIctoryTrainer\LICENSE, NOTICE.md, licenses\
  <Out>\BUILD-INFO.txt

and zips it to "dist\Classy <version>.zip", every file at the ZIP's root (without BUILD-INFO.txt, LICENSE,
CREDITS.md and THIRD-PARTY-NOTICES.md, which stay in the folder and the source).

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
    # Where the finished folder goes (default dist\Classy). An existing folder is replaced only if this
    # script made it (it has BUILD-INFO.txt from here).
    [string]$Out = '',
    # Compiler jobs for cargo, dotnet and MSBuild.
    [ValidateRange(1, 64)][int]$Jobs = 3,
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
if (-not $TrainerSource) { $TrainerSource = Join-Path $root 'trainer\VIctoryTrainer' }
$TrainerSource = [IO.Path]::GetFullPath($TrainerSource)
if (-not $TrainerDeps) { $TrainerDeps = Join-Path $root 'third_party' }
$work = Join-Path $root 'target\classy-build'  # target\ is git-ignored
$project = Join-Path $root 'launcher\src\Classy\Classy.csproj'
(Get-Process -Id $PID).PriorityClass = $Priority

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

# ------------------------------------------------------------------ Classy.exe
Step "Classy.exe (dotnet publish, $Jobs jobs)"
$publish = Join-Path $work 'classy-publish'
if (Test-Path -LiteralPath $publish) { Remove-Item -LiteralPath $publish -Recurse -Force }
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
if ($TrainerTests) { $targets += 'shvi_trainer_tests' }
Invoke-Tool 'cmake' (@('--build', $tb, '--config', 'Release', '--target') + $targets + @('--', "/m:$Jobs", '/p:CL_MPCount=1', '/nologo', '/v:minimal'))
if ($TrainerTests) {
    Step 'trainer unit tests'
    Invoke-Tool 'ctest' @('--test-dir', $tb, '-C', 'Release', '-R', '^trainer_logic$', '--output-on-failure')
}

# ------------------------------------------------------------------ stage
Step "staging $Out"
$info = Join-Path $Out 'BUILD-INFO.txt'
if (Test-Path -LiteralPath $Out) {
    if (-not ((Test-Path -LiteralPath $info) -and (Select-String -LiteralPath $info -Pattern 'scripts\\build-classy.ps1' -Quiet))) {
        throw "$Out already exists and was not made by this script. Choose another -Out."
    }
    Remove-Item -LiteralPath $Out -Recurse -Force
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
    'bindings.ini'           = Join-Path $root 'bindings.ini'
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
    'VIctoryTrainer\licenses\MinHook-LICENSE.txt'      = Join-Path $deps.minhook 'LICENSE.txt'
    'VIctoryTrainer\licenses\DearImGui-LICENSE.txt'    = Join-Path $deps.imgui 'LICENSE.txt'
    'VIctoryTrainer\licenses\Zydis-LICENSE.txt'        = Join-Path $deps.zydis 'LICENSE'
    'VIctoryTrainer\licenses\Zycore-LICENSE.txt'       = Join-Path $deps.zycore 'LICENSE'
}
foreach ($name in $files.Keys) { Copy-Into $files[$name] (Join-Path $Out $name) }
Copy-Item -Recurse -LiteralPath (Join-Path $publish 'shaders') -Destination (Join-Path $Out 'shaders')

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
    # The release: the program and the trainer, without the build's own notes and the repository's top-level
    # licence files (those stay in the staged folder and the source).
    $zip = Join-Path (Split-Path $Out -Parent) "Classy $version.zip"
    Step "zipping $zip"
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    $leave = 'BUILD-INFO.txt', 'LICENSE', 'CREDITS.md', 'THIRD-PARTY-NOTICES.md'
    $items = Get-ChildItem -LiteralPath $Out | Where-Object { $leave -notcontains $_.Name } | ForEach-Object { $_.FullName }
    Compress-Archive -LiteralPath $items -DestinationPath $zip -CompressionLevel Optimal
}
Write-Host "Done: $Out (Classy $version, source $commit, VIctoryTrainer $trainerVersion). Start Classy.exe." -ForegroundColor Green
