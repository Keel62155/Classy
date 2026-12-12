# Starts your own copy of the title on foxhound with the settings tested on an RTX 4070 SUPER (Series X profile,
# 2560x1440 output, DLSS Quality when NVIDIA Streamline is set up).
#
#   .\scripts\play-foxhound.ps1 -Exe 'D:\MyDump\game_scarlett_master.exe'
#   .\scripts\play-foxhound.ps1 -Exe ... -Dlss off            the title's own upscaling, no DLSS
#   .\scripts\play-foxhound.ps1 -Exe ... -Dlss balanced -FrameGen
#   .\scripts\play-foxhound.ps1 -Exe ... -SeriesS             Series S profile (1280x720 inside, faster, softer)
#   .\scripts\play-foxhound.ps1 -Exe ... -Build diag          diagnostics build (slower; captures, timelines)
#   .\scripts\play-foxhound.ps1 -Exe ... -More @{VICTORY_AMBIENT_SPECULAR='0'}   add or override switches
#
# In the game, F1 opens a settings menu (arrow keys pick and change, Enter does it). What it saves goes to
# victory-settings.txt in the repository's folder and is applied here at every start, over the options above;
# delete that file to go back to them.
#
# Build first (README). Run from a normal window, not as administrator. Each run writes a log to
# %LOCALAPPDATA%\victory\logs. Every VICTORY_... switch is described in a comment where the code reads it.
param(
    [Parameter(Mandatory)][string]$Exe,
    [ValidateSet('diag', 'release')][string]$Build = 'release',
    [switch]$SeriesS,
    # 1440: output and scene 2560x1440 (Series X, the image is patched); 1080to1440: scene 1920x1080 upscaled by
    # the title; 4k: the stock Series X output (3840x2160).
    [ValidateSet('1440', '1080to1440', '4k')][string]$Res = '1440',
    [ValidateSet('1280x720', '1664x936', '1920x1080', '2560x1440', '3840x2160')][string]$Output,
    [ValidateSet('1920x1080', '1600x900', '1280x720', '960x540', '640x360')][string]$Internal,
    # Show the effective configuration without building, warming, or launching.
    [switch]$PrintPlan,
    # DLSS Super Resolution in place of the title's upscaling; needs NVIDIA Streamline (README).
    [ValidateSet('off', 'dlaa', 'quality', 'balanced', 'performance', 'ultraperformance')][string]$Dlss = 'quality',
    # DLSS Frame Generation (RTX 40 or later, hardware-accelerated GPU scheduling on); needs DLSS.
    [switch]$FrameGen,
    # Frames shown for each one rendered with -FrameGen: 2 to 6 (more than 2 needs an RTX 50; the layer asks the
    # driver how many this card does and gives no more).
    [ValidateRange(2, 6)][int]$FrameGenX = 2,
    # Fixed multiplier (-FrameGenX) through a user-installed copy of MFG Unlocker v1.7.2.
    [switch]$ExperimentalMfg,
    # Open the MFG Unlocker menu when the game first comes to the foreground.
    [switch]$MfgMenu,
    # Frame generation is made ready at every start with Streamline, on or off, so that the F1 menu switches it
    # and changes its amount while playing. Only with -FrameGenReady now: ready but off, Streamline's swap chain
    # held this PC's frames at 14 a second (20 without), so frame generation off is off unless asked.
    [switch]$FrameGenReady,
    # (The default now; still taken.)
    [switch]$NoFrameGenReady,
    # Which frame generation: auto (DLSS Frame Generation where it runs, else AMD's FSR 3), dlss, or fsr (FSR 3
    # even on an RTX 40/50; 2X only). FSR 3 needs AMD's FidelityFX DLLs (VICTORY_FIDELITYFX_DIR, else
    # amd-sdk\FidelityFX\bin here, where Get-AMD-FSR.cmd puts them) and, on Series X, DLSS for the upscaling (the title's own takes Series S sizes).
    [ValidateSet('auto', 'dlss', 'fsr')][string]$FgType = 'auto',
    # Frames begin every 1/Fps s whatever the title asks (it asks 1/30). 1000, the default: no cap, a frame
    # begins as soon as the last is done. 30: the title's own rate.
    [ValidateRange(1, 1000)][int]$Fps = 1000,
    # The game's own frame-rate limit: 30 (the console's, default), 60, or 0 for none. Patched in memory only.
    [ValidateSet(30, 60, 0)][int]$GameFps = 30,
    # -Fps also gives the title its own frame rate (VICTORY_FRAME_INTERVAL_MS), so that its simulation steps by the
    # time that passed: with only our clock faster, each frame still moved game time 1/30 s and above 30 fps the game
    # ran fast. -FixedStep: our clock alone (VICTORY_FRAME_INTERVAL_US), as before.
    [switch]$FixedStep,
    # Every shader and the loading pipelines made first (`victory preload`), then the game; the F1 menu's
    # PRELOAD SHADERS starts this again with it.
    [switch]$Preload,
    # Button prompts: auto (keyboard keys or pad buttons, by the device last used when the game loads its
    # prompt icons), kbm (keyboard and mouse keys), pad (the game's own controller buttons). VICTORY_PROMPTS.
    [ValidateSet('auto', 'kbm', 'pad')][string]$Prompts = 'auto',
    # Display mode: window, borderless (VICTORY_FULLSCREEN=1) or stretch (VICTORY_FULLSCREEN=stretch, fills the screen).
    [ValidateSet('window', 'borderless', 'stretch')][string]$Display = 'borderless',
    # Main's intro-movie switch: menu loops and in-engine cutscenes remain.
    [switch]$SkipIntro,
    [hashtable]$More = @{}
)
$localRuntime = Join-Path $PSScriptRoot 'victory.exe'
$flatRelease = Test-Path -LiteralPath $localRuntime -PathType Leaf
$repo = if ($flatRelease) { $PSScriptRoot } else { Split-Path $PSScriptRoot -Parent }
# The F1 menu's "PRELOAD SHADERS" restarts this with -Preload (and VICTORY_PRELOAD=1, read here before the
# switches below are cleared).
$preload = $Preload -or $env:VICTORY_PRELOAD -eq '1'
# What the F1 menu saved: its own choices (VICTORY_MENU_...) stand in for this script's options, and its
# switches go over the settings below. An empty value unsets a switch.
$menuFile = if ($env:CLASSY_SETTINGS_FILE) {
    [IO.Path]::GetFullPath($env:CLASSY_SETTINGS_FILE)
} else {
    Join-Path $repo 'victory-settings.txt'
}
$menu = [ordered]@{}
if (Test-Path -LiteralPath $menuFile) {
    foreach ($line in Get-Content -LiteralPath $menuFile) {
        if ($line -match '^\s*(VICTORY_[A-Z0-9_]+)\s*=(.*)$') { $menu[$Matches[1]] = $Matches[2].Trim() }
    }
}
$fromLauncher = $env:CLASSY_LAUNCHER_ACTIVE -eq '1'
$fpsWanted = $Fps
$timesWanted = $FrameGenX
if (-not $fromLauncher) {
    if ($menu.Contains('VICTORY_MENU_CONSOLE')) { $SeriesS = $menu['VICTORY_MENU_CONSOLE'] -eq 'series-s' }
    if ($menu['VICTORY_MENU_RES'] -in '1440', '1080to1440', '4k') { $Res = $menu['VICTORY_MENU_RES'] }
    if ($menu['VICTORY_MENU_DLSS'] -in 'off', 'dlaa', 'quality', 'balanced', 'performance', 'ultraperformance') { $Dlss = $menu['VICTORY_MENU_DLSS'] }
    if ($menu.Contains('VICTORY_MENU_FRAMEGEN')) {
        # 0: off; 2 to 6: that many frames shown for each one rendered (1, from an older file: 2).
        $FrameGen = $menu['VICTORY_MENU_FRAMEGEN'] -match '^[1-6]$'
        if ($menu['VICTORY_MENU_FRAMEGEN'] -match '^[2-6]$') { $timesWanted = [int]$menu['VICTORY_MENU_FRAMEGEN'] }
    }
    if ($menu['VICTORY_MENU_FG_TYPE'] -in 'auto', 'dlss', 'fsr') { $FgType = $menu['VICTORY_MENU_FG_TYPE'] }
    if ($menu['VICTORY_MENU_FPS'] -match '^\d+$' -and [int]$menu['VICTORY_MENU_FPS'] -ge 1 -and [int]$menu['VICTORY_MENU_FPS'] -le 1000) { $fpsWanted = [int]$menu['VICTORY_MENU_FPS'] }
}
if ($Internal -and -not $Output) {
    $Output = if ($SeriesS) { '1920x1080' } elseif ($Res -eq '4k') { '3840x2160' } else { '2560x1440' }
}
if ($Output) {
    $outWidth = [int]($Output.Split('x')[0])
    if ($SeriesS -and $outWidth -gt 1920) { throw 'Series S output currently supports 1920x1080 and smaller.' }
    if ($Internal -and [int]($Internal.Split('x')[0]) -gt $outWidth) { throw 'Internal resolution exceeds the output resolution.' }
}
$settings = @{
    # Submission and copy machinery
    VICTORY_THIN = '1'; VICTORY_JOIN_PARTS = '8'; VICTORY_RELAY = '2'; VICTORY_RELAY_COPY = '1'; VICTORY_WIDE_BACK = '1'
    VICTORY_CARD_REHASH_RUNS = '1'; VICTORY_JOIN_COPIES = '1'; VICTORY_CARD_STEPS = '2'; VICTORY_CARD_AWAKE = '1'
    VICTORY_CARD_BUFFERS_MIN_KB = '64'; VICTORY_INDIRECT_WINDOW = '1'; VICTORY_INDIRECT_BATCH = '2'
    VICTORY_UPLOAD_AHEAD = '1'; VICTORY_SHOW_AFTER = '1'; VICTORY_MAP_THREADS = '1'
    # Immediate samplers as a sampler table, so those pipelines are kept in the pipeline library
    # instead of being made again by the driver every run (about half of all pipelines, ~1.4 s each)
    VICTORY_PIPELINE_SAMPLER_TABLE = '1'
    # Shader writes into big write-combined copies stay on the card (-5 ms a frame)
    VICTORY_WC_NO_BACK = '1'; VICTORY_WC_NO_BACK_MIN_KB = '1024'
    # The title's page-mapping copies kept without Windows views (no cutscene freezes at scene cuts)
    VICTORY_SOFT_VIEWS = 'copies'
    # Textures: pool with no blocks made ahead; 16 ms a pass, 8 ms a frame, catch-up (docs/texture-staging.md); levels not on demand (on: 7.1 GB of VRAM against 6.1, more RAM and a slower frame on an RTX 4060)
    VICTORY_TEXTURE_POOL = '1'; VICTORY_RIPE_BLOCKS = '0'; VICTORY_TEXTURE_NO_WAIT = '1'; VICTORY_TEXTURE_CATCHUP = '1'
    VICTORY_TEXTURE_STAGE_MS = '16'; VICTORY_TEXSPK_PASS_MS = '8'; VICTORY_LEVELS_ON_DEMAND = '0'
    # The helpers awake at each submission's start, above normal priority (Whiplash's and foxhound's launchers;
    # on an RTX 4060 the longest frame walking 168 ms against 357 over two runs each, 2026-11-30).
    VICTORY_PASSES_HOT = '1'; VICTORY_HELPER_PRIORITY = '1'
    VICTORY_PRELUDE_UPLOADS = '1'; VICTORY_SHOW_NEW_LATER = '1'; VICTORY_POOL_SMALL = '0'; VICTORY_TABLED_REREAD = '1'
    VICTORY_QUEUE_HOST_TEXTURES = '0'
    # Descriptor heaps' records
    VICTORY_HEAP_SYNC_FIRST = '1'; VICTORY_SYNC_IN_PLACE = '1'; VICTORY_SPANS_QUICK = '1'; VICTORY_SYNC_FINE = '1'
    VICTORY_HEAP_SYNC_AT_SUBMIT = '1'
    # Light without the title's ray tracing: an estimate of indirect light and of reflections
    VICTORY_AMBIENT = '0.8'; VICTORY_AMBIENT_AIR = '1.5'; VICTORY_AMBIENT_SPECULAR = '1'
    # Pixel programs keep the console's early depth test
    VICTORY_EARLY_DEPTH = '1'
    # Left out: the heat-haze pass only (02384a60fda6f2d0 is the decal heap defrag, not a face pass)
    # Decal heap defrag (02384a60fda6f2d0) runs: free on 64-lane hosts (RX 9060 XT: 25.6 vs 26.0 fps, 2026-11-29); the
    # heat-haze/in-scattering pass stays out until checked in motion with frame generation.
    VICTORY_LEAVE_OUT = '731a39171b568298'
    # Pipelines the title makes are written down, so `victory warm` can make them ahead
    VICTORY_PIPELINE_BOOK = '1'
    # Pipelines the library cannot hold are made again every start: 12 makers at normal priority and no slow limit
    # finish them before the world (38-46 s, not 170 s). Intro cutscene 18.5 -> 26-27 FPS, no half-second stalls.
    # The wait stays at 500 ms: at 50 ms a pass a face needs is dropped.
    VICTORY_PIPELINE_LOWEST = '0'; VICTORY_PIPELINE_WORKERS = '6'; VICTORY_PIPELINE_SLOW = '0'
    VICTORY_BUILD_NAME = 'Classy-2.0.1'
    # Memory stack (skornuta): unused texture slots given back, old allocators taken anew, small buffers packed
    VICTORY_SLOT_EVICT = '1'
    VICTORY_ALLOCATOR_TRIM = '1'
    VICTORY_BUDGET_PACK = '1'
}
if (-not $SeriesS -and -not $Output) {
    if ($Res -eq '1440') { $settings.VICTORY_NATIVE_1440P = '1' }
    elseif ($Res -eq '1080to1440') { $settings.VICTORY_RENDER_1080P = '1' }
}
if ($Output) { $settings.VICTORY_OUTPUT = $Output }
$fgRequested = $FrameGen -or ($FrameGenReady -and -not $NoFrameGenReady)
if ($Dlss -ne 'off' -or ($fgRequested -and $FgType -ne 'fsr')) {
    # NVIDIA's files: where VICTORY_STREAMLINE_DIR says, else where Get-NVIDIA-DLSS.cmd puts them.
    $launcherSl = $null
    foreach ($line in ($env:CLASSY_LAUNCH_OVERRIDES -split '\r\n|\n|\r')) {
        if ($line -match '^\s*VICTORY_STREAMLINE_DIR\s*=(.*)$') { $launcherSl = $Matches[1].Trim() }
    }
    $sl = if ($launcherSl) { $launcherSl } elseif ($env:VICTORY_STREAMLINE_DIR) { $env:VICTORY_STREAMLINE_DIR } else { Join-Path $repo 'nvidia-sdk\Streamline\bin\x64' }
    if (Test-Path -LiteralPath (Join-Path $sl 'sl.interposer.dll')) {
        # Absolute: the title is started from the repository's folder, where a relative path is not found.
        $sl = (Resolve-Path -LiteralPath $sl).ProviderPath
        $settings.VICTORY_STREAMLINE_DIR = $sl
        if ($Dlss -ne 'off') { $settings.VICTORY_DLSS = '1'; $settings.VICTORY_DLSS_MODE = $Dlss }
        if ($fgRequested -and $FgType -ne 'fsr') {
            $settings.VICTORY_FRAMEGEN = '1'
            $settings.VICTORY_FRAMEGEN_X = if ($FrameGen) { [string]$timesWanted } else { '0' }
        }
        # Frame generation takes 1.5 to 2 GB of the card's memory, which the layer otherwise fills with textures up
        # to nine tenths of its budget (on a 12 GB card it then ran out: no generated frames). On from the start, it
        # is left a fifth of the budget; ready but off, a little less is held back.
        if ($settings.VICTORY_FRAMEGEN -eq '1') {
            $settings.VICTORY_TEXTURE_ROOM_PERCENT = if ($FrameGen -and $timesWanted -gt 2) { '74' } elseif ($FrameGen) { '80' } else { '86' }
        }
    } else {
        Write-Host "No NVIDIA files in ${sl}: running without DLSS and frame generation. Get-NVIDIA-DLSS.cmd in the"
        Write-Host "repository folder fetches them from NVIDIA once (about 70 MB); VICTORY_STREAMLINE_DIR names another folder."
    }
}
# AMD FSR 3 frame generation: made ready as DLSS Frame Generation is (on, or ready and off for the F1 menu).
# auto: the layer uses it only where DLSS Frame Generation does not run; fsr: DLSS Frame Generation is not asked.
# AMD's PC upscaler in place of the title's console FidelityFX when it is here (Get-AMD-FSR.cmd): FSR 4 on RDNA 4,
# measured 19.8 -> 26.2 fps on an RX 9060 XT (Series S). DLSS, when on, still takes the upscaling first.
$fsrDll = Join-Path $repo 'amd-sdk\FidelityFX\bin\amd_fidelityfx_upscaler_dx12.dll'
if (-not $settings.VICTORY_FSR_DLL -and (Test-Path -LiteralPath $fsrDll)) { $settings.VICTORY_FSR_DLL = $fsrDll }
if ($FgType -ne 'dlss' -and ($FrameGen -or ($FrameGenReady -and -not $NoFrameGenReady))) {
    $fx = if ($env:VICTORY_FIDELITYFX_DIR) { $env:VICTORY_FIDELITYFX_DIR } else { Join-Path $repo 'amd-sdk\FidelityFX\bin' }
    if (Test-Path -LiteralPath $fx) { $fx = (Resolve-Path -LiteralPath $fx).ProviderPath }
    # Asked whatever is here: the layer checks the files and the card, and the start's notice (on the picture for
    # its first 30 s, and in this window) says what runs and why not. On Series X without DLSS it stays off: the
    # title's own upscaling, which it needs, takes the Series S sizes only.
    $settings.VICTORY_FSR_FRAMEGEN = '1'; $settings.VICTORY_FIDELITYFX_DIR = $fx
    if (-not (Test-Path -LiteralPath (Join-Path $fx 'amd_fidelityfx_framegeneration_dx12.dll'))) {
        Write-Host "No AMD FSR 3 files in ${fx}: Get-AMD-FSR.cmd in the repository's folder fetches them from AMD (about"
        Write-Host '30 MB, once). Needed only on cards without DLSS frame generation, or with FSR 3 chosen in F1.'
    }
    if ($FgType -eq 'fsr') { $settings.Remove('VICTORY_FRAMEGEN') }
    if (-not $settings.VICTORY_FRAMEGEN_X) { $settings.VICTORY_FRAMEGEN_X = if ($FrameGen) { [string]$timesWanted } else { '0' } }
    if (-not $settings.VICTORY_TEXTURE_ROOM_PERCENT) { $settings.VICTORY_TEXTURE_ROOM_PERCENT = if ($FrameGen) { '80' } else { '86' } }
}
if ($FixedStep) { $settings.VICTORY_FRAME_INTERVAL_US = [string][int][math]::Round(1000000 / $fpsWanted) }
elseif ($fpsWanted -ge 1000) {
    # No wait of ours, and the title told 59 (not its "no limit", which halves a per-frame scale of its own):
    # real speed from 15 to 59 rendered frames a second, measured 0.985x at 30-36.
    $settings.VICTORY_FRAME_INTERVAL_MS = '0'; $settings.VICTORY_TITLE_FPS = '59'
}
else { $settings.VICTORY_FRAME_INTERVAL_MS = ([math]::Round(1000 / $fpsWanted, 3)).ToString([Globalization.CultureInfo]::InvariantCulture) }
# -GameFps 60 or 0 (no limit) asked for: the title's own frame rate, changed in memory at load (never on disk),
# over what -Fps gave it. 30 (the default) leaves -Fps's choice.
if ($GameFps -eq 60) { $settings.VICTORY_FRAME_INTERVAL_MS = '16.667' } elseif ($GameFps -eq 0) { $settings.VICTORY_FRAME_INTERVAL_MS = '0' }
# Table entries already made in the same list with nothing changed are not made again (WizardAlpha's memo;
# verify run 2026-11-29: all mismatch counters 0, ~71 % of entries skipped, 25.3 -> 26.0 fps on an RX 9060 XT).
if (-not $settings.VICTORY_TABLE_MEMO) { $settings.VICTORY_TABLE_MEMO = '1' }
# The title's physical memory in sections of 256 MB (VIctory-AMD-UM 0074263a: five runs none over 100 ms a frame, six without: six, longest 230 ms;
# a Windows large-page worker walked all 100,000 views of one 6.1 GiB section per page it moved). 256 or more: port 1's 185 MB heap must fit in one.
# Not yet A/B-ed here. To go back: VICTORY_SECTION_MB=0 in victory-settings.txt.
if (-not $settings.VICTORY_SECTION_MB) { $settings.VICTORY_SECTION_MB = '256' }
$settings.VICTORY_PROMPTS = $Prompts
# Mouse and keyboard: the repo's bindings.ini (hidden cursor, mouse look, real keys in prompts); without it only
# the stand-in pad's keys work (IJKL camera, visible cursor).
$bindings = Join-Path $repo 'bindings.ini'
if (-not $settings.VICTORY_MNK_BINDINGS -and (Test-Path -LiteralPath $bindings)) { $settings.VICTORY_MNK_BINDINGS = $bindings }
if ($Display -eq 'borderless') { $settings.VICTORY_FULLSCREEN = '1' } elseif ($Display -eq 'stretch') { $settings.VICTORY_FULLSCREEN = 'stretch' } else { $settings.Remove('VICTORY_FULLSCREEN') }
if ($SkipIntro) { $settings.VICTORY_SKIP_BINK = '1' }
foreach ($k in $menu.Keys) {
    if ($k -like 'VICTORY_MENU_*' -or ($fromLauncher -and $k -eq 'VICTORY_FULLSCREEN')) { continue }
    if ($menu[$k]) { $settings[$k] = $menu[$k] } else { $settings.Remove($k) }
}
if ($fromLauncher) {
    foreach ($line in ($env:CLASSY_LAUNCH_SETTINGS -split '\r\n|\n|\r')) {
        if (!$line) { continue }
        if ($line -notmatch '^(VICTORY_[A-Z0-9_]+)=(.*)$') { throw 'Invalid launcher setting.' }
        $key = $Matches[1]
        if ($key -like 'VICTORY_MENU_*' -or $key -in 'VICTORY_HOME', 'VICTORY_CONFIG', 'VICTORY_GAME_DIR', 'VICTORY_CACHE_DIR', 'VICTORY_DATA_DIR') {
            throw 'Reserved launcher setting.'
        }
        if ($Matches[2]) { $settings[$key] = $Matches[2] } else { $settings.Remove($key) }
    }
}
foreach ($k in $More.Keys) { $settings[$k] = $More[$k] }
# The launcher sends literal KEY=VALUE rows; no part becomes script text.
$overrideLine = 0
foreach ($line in ($env:CLASSY_LAUNCH_OVERRIDES -split '\r\n|\n|\r')) {
    $overrideLine++
    $entry = $line.Trim()
    if (!$entry -or $entry.StartsWith('#') -or $entry.StartsWith(';')) { continue }
    if ($entry -notmatch '^(VICTORY_[A-Z0-9_]+)\s*=(.*)$') { throw "Invalid environment override at line $overrideLine." }
    $key = $Matches[1].ToUpperInvariant()
    $value = $Matches[2].Trim()
    if ($key -like 'VICTORY_MENU_*' -or $key -in 'VICTORY_HOME', 'VICTORY_CONFIG', 'VICTORY_GAME_DIR', 'VICTORY_CACHE_DIR', 'VICTORY_DATA_DIR') {
        throw "Reserved environment override at line $overrideLine."
    }
    if ($value.Length -gt 0) { $settings[$key] = $value } else { $settings.Remove($key) }
}
if ($ExperimentalMfg) {
    if (-not $FrameGen -or $FgType -ne 'dlss' -or $settings.VICTORY_FRAMEGEN -ne '1' -or
        $settings.VICTORY_FSR_FRAMEGEN -eq '1') {
        throw 'DLSS (MFG) requires DLSS Frame Generation and an installed Streamline runtime.'
    }
    $mfgDll = Join-Path $env:LOCALAPPDATA 'victory\mfg-unlocker\MFGUnlocker.dll'
    if (-not (Test-Path -LiteralPath $mfgDll -PathType Leaf) -or
        (Get-FileHash -LiteralPath $mfgDll -Algorithm SHA256).Hash -ne 'A9B1C01727FA72763BEF8F604E44EC165CE1C98272DE00719572B766A11CF28F') {
        throw 'DLSS (MFG) requires the verified MFG Unlocker v1.7.2 DLL. Run scripts\get-mfg-unlocker.ps1 from the Classy folder to install it.'
    }
    $settings.VICTORY_FRAMEGEN_X = [string]$FrameGenX
    $settings.VICTORY_MFG_UNLOCKER = '1'
    $settings.VICTORY_MFG_UNLOCKER_DLL = $mfgDll
} elseif ($fromLauncher) {
    # The launcher backend owns this choice, including profiles with older menu overrides.
    $settings.VICTORY_MFG_UNLOCKER = '0'
    $settings.Remove('VICTORY_MFG_UNLOCKER_DLL')
}

# Texture streaming: 16 ms a pass, the frame's passes 8 ms together, three times that while a
# backlog drains (Whiplash's launcher; on an RTX 4060 the steadiest of 8/16/32/64/250/auto over three
# walking runs each, 2026-11-30). Another time a pass, from the F1 menu or the launcher, is that
# alone: the frame's budget goes with the default only.
if ($settings['VICTORY_TEXTURE_STAGE_MS'] -ne '16') { $settings.Remove('VICTORY_TEXSPK_PASS_MS') }
$console = if ($SeriesS) { 'series-s' } else { 'series-x' }
# For the menu: what it shows as the current choices, where it saves, and how it starts the game again
# (-More is not carried over a restart from the menu).
$settings.VICTORY_MENU_CONSOLE = $console
$settings.VICTORY_MENU_RES = $Res
$settings.VICTORY_MENU_DLSS = if ($settings.VICTORY_DLSS -eq '1') { $Dlss } else { 'off' }
$settings.VICTORY_MENU_FRAMEGEN = if ($settings.VICTORY_FRAMEGEN -eq '1' -or $settings.VICTORY_FSR_FRAMEGEN -eq '1') { [string]$settings.VICTORY_FRAMEGEN_X } else { '0' }
$settings.VICTORY_MENU_FG_TYPE = $FgType
$settings.VICTORY_MENU_FPS = [string]$fpsWanted
$settings.VICTORY_MENU_FILE = $menuFile
$settings.VICTORY_MENU_PLAY = $MyInvocation.MyCommand.Path
if ($PrintPlan) {
    [pscustomobject]@{ Console = $console; Output = $settings.VICTORY_OUTPUT; Internal = $Internal; Settings = $settings } | ConvertTo-Json -Depth 4
    return
}
if (-not (Test-Path -LiteralPath $Exe)) { Write-Host "No $Exe."; exit 1 }
# Absolute before the folder changes below: the title is started from the repository's folder, where a
# relative path would not be found (the check above looks from the folder the launcher was started in).
$Exe = (Resolve-Path -LiteralPath $Exe).ProviderPath
$settings.VICTORY_MENU_ARGS = "-Exe '$($Exe -replace "'", "''")' -Build $Build -Prompts $Prompts -Display $Display$(if ($FrameGenReady -and -not $NoFrameGenReady) { ' -FrameGenReady' })$(if ($FixedStep) { ' -FixedStep' })$(if ($SkipIntro) { ' -SkipIntro' })"
if ($ExperimentalMfg) {
    $settings.VICTORY_MENU_ARGS += " -FrameGen -FgType dlss -FrameGenX $FrameGenX -ExperimentalMfg"
    if ($MfgMenu) { $settings.VICTORY_MENU_ARGS += ' -MfgMenu' }
}

if ($flatRelease -and $Build -ne 'release') { throw 'This package contains the release runtime. Build the diagnostics runtime from source.' }
$victory = if ($flatRelease) { $localRuntime } else { Join-Path $repo "target\$Build\victory.exe" }
if (-not (Test-Path -LiteralPath $victory)) {
    # Not built yet: built here, once.
    if (-not (Get-Command cargo -ErrorAction SilentlyContinue)) { Write-Host "No $victory, and no cargo to build it with: install Rust (README), then start this again."; exit 1 }
    Write-Host 'Building the layer (a few minutes the first time) ...'
    Push-Location $repo
    try {
        if ($Build -eq 'diag') { cargo build --locked --profile diag --jobs 6 -p victory --features diagnostics }
        else { cargo build --release --locked --jobs 6 -p victory }
    } finally { Pop-Location }
    if (-not (Test-Path -LiteralPath $victory)) { Write-Host "The build did not make $victory."; exit 1 }
}
if ($ExperimentalMfg) {
    $runtimeDir = Split-Path -Parent (Resolve-Path -LiteralPath $victory).ProviderPath
    if ($runtimeDir -eq (Split-Path -Parent $Exe)) { throw 'Keep the Classy runtime separate from the game directory for DLSS (MFG).' }
    $mfgConfig = Join-Path (Split-Path -Parent $mfgDll) 'RTXMFG-Universal.json'
    $mfgSettings = [ordered]@{}
    if (Test-Path -LiteralPath $mfgConfig) {
        $saved = Get-Content -LiteralPath $mfgConfig -Raw | ConvertFrom-Json -ErrorAction Stop
        if ($saved -isnot [pscustomobject]) { throw 'MFG Unlocker settings must be a JSON object.' }
        foreach ($property in $saved.PSObject.Properties) { $mfgSettings[$property.Name] = $property.Value }
    }
    $mfgSettings.followGame = $false
    $mfgSettings.mode = 'fixed'
    $mfgSettings.multiplier = $FrameGenX
    $mfgSettings.xemfgStandalone = 0
    $pending = "$mfgConfig.$([guid]::NewGuid()).tmp"
    try {
        [IO.File]::WriteAllText($pending, (ConvertTo-Json -InputObject $mfgSettings -Depth 32))
        if (Test-Path -LiteralPath $mfgConfig) { [IO.File]::Replace($pending, $mfgConfig, [NullString]::Value) }
        else { [IO.File]::Move($pending, $mfgConfig) }
    } finally {
        if (Test-Path -LiteralPath $pending) { Remove-Item -LiteralPath $pending }
    }
    $env:RTX_MFG_CONFIG_PATH = $mfgConfig
    # v1.7.2 stores this flag beside the host executable. Updating only the
    # flag preserves the menu hotkey, language and other Unlocker preferences.
    if (-not ('ClassyMfgOverlayPreferences' -as [type])) {
        Add-Type @'
using System.Runtime.InteropServices;
public static class ClassyMfgOverlayPreferences {
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool WritePrivateProfileString(string section, string key, string value, string path);
}
'@
    }
    $uiIni = Join-Path $runtimeDir 'RTX40MFG-UI.ini'
    $firstLaunchShown = if ($MfgMenu) { '0' } else { '1' }
    if (-not [ClassyMfgOverlayPreferences]::WritePrivateProfileString('Overlay', 'FirstLaunchMenuShown', $firstLaunchShown, $uiIni)) {
        throw "Could not update the MFG menu preference at $uiIni."
    }
}
# Play with VIctoryTrainer: the launcher names the trainer profile (<profile>\shvi\shvi_core.dll and
# shvi\plugins\trainer.asi). For this start it wins over a VICTORY_SCRIPTHOOK(_DIR) setting or override.
$trainerProfile = $env:CLASSY_VICTORYTRAINER_DIR
$env:CLASSY_VICTORYTRAINER_DIR = $null
if ($trainerProfile) {
    $trainerProfile = (Resolve-Path -LiteralPath $trainerProfile -ErrorAction Stop).ProviderPath
    if (-not (Test-Path -LiteralPath (Join-Path $trainerProfile 'shvi\shvi_core.dll') -PathType Leaf) -or
        -not (Test-Path -LiteralPath (Join-Path $trainerProfile 'shvi\plugins\trainer.asi') -PathType Leaf)) {
        throw 'The VIctoryTrainer profile needs shvi\shvi_core.dll and shvi\plugins\trainer.asi (run Install Trainer.cmd).'
    }
    $settings.VICTORY_SCRIPTHOOK = '1'
    $settings.VICTORY_SCRIPTHOOK_DIR = $trainerProfile
    $env:SHVI_EXPERIMENTAL_VEHICLE = '1'
    Write-Host "VIctoryTrainer profile: $trainerProfile (F4 opens the menu in Story Mode)"
}
# Switches left over in this window are cleared; path settings stay (victory.toml gives them otherwise).
if ($env:CLASSY_VISE_ENABLED -eq '1') {
    # Per-launch selection only; never rewrite the user's stored overrides.
    $settings.VICTORY_SCRIPTHOOK = '0'
    $settings.VICTORY_LOAD_DLLS = ''
    $env:SHVI_NO_MODS_START = '1'
    $env:SHVI_RUNNER_START = $null
}
$paths = 'VICTORY_CONFIG', 'VICTORY_GAME_DIR', 'VICTORY_CACHE_DIR', 'VICTORY_DATA_DIR', 'VICTORY_STREAMLINE_DIR', 'VICTORY_FIDELITYFX_DIR'
Get-ChildItem Env:VICTORY_* -ErrorAction SilentlyContinue | Where-Object { $_.Name -notin $paths } | ForEach-Object { Remove-Item "Env:$($_.Name)" }
foreach ($k in $settings.Keys) { Set-Item "Env:$k" $settings[$k] }
$env:CLASSY_EXPLICIT_DISPLAY = if ($fromLauncher -and $settings.VICTORY_OUTPUT -or $Output) { '1' } else { $null }
$env:CLASSY_INTERNAL_RESOLUTION = if ($Internal) { $Internal } else { $null }
$trainerExe = $env:CLASSY_ZROX_EXE
$env:CLASSY_ZROX_EXE = $null
$env:CLASSY_ZROX_PROFILE = $null
$env:CLASSY_ZROX_GAME_DIR = $null
if ($trainerExe) {
    if (Get-Process -Name 'victory*' -ErrorAction SilentlyContinue) { throw 'Close the running Classy or VIctory session before using Play with Z-ROX.' }
    $trainerExe = (Resolve-Path -LiteralPath $trainerExe -ErrorAction Stop).ProviderPath
    $env:CLASSY_ZROX_GAME_DIR = [IO.Path]::GetDirectoryName($Exe)
    if ($trainerExe -eq $Exe -or $trainerExe -eq $victory -or -not (Test-Path -LiteralPath $trainerExe -PathType Leaf)) {
        throw 'Choose the Z-ROX trainer executable.'
    }
    $env:CLASSY_ZROX_EXE = $trainerExe
    $env:CLASSY_ZROX_PROFILE = Join-Path $env:LOCALAPPDATA 'Classy\Z-ROX'
    New-Item -ItemType Directory -Force $env:CLASSY_ZROX_PROFILE | Out-Null
}

$logs = Join-Path $env:LOCALAPPDATA 'victory\logs'; New-Item -ItemType Directory -Force $logs | Out-Null
$log = Join-Path $logs ('victory-nvidia-{0:yyyyMMdd-HHmmss}.log' -f (Get-Date))
$writer = [IO.StreamWriter]::new($log, $false, [Text.UTF8Encoding]::new($false)); $writer.AutoFlush = $true
$writer.WriteLine("# console=$console build=$Build preload=$preload switches: " + (($settings.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ' '))
Write-Host "Log: $log"
Push-Location $repo   # victory.toml is read from here
try {
    if ($preload) {
    # With this start's switches (the translations depend on them); its lines go to the log too.
        Write-Host 'Preloading shaders before the game starts. This takes a while (see the lines below).'
        $began = Get-Date
        # (Split-Path -LiteralPath with -Parent: no such parameter set in Windows PowerShell 5.1.)
        & $victory preload ([IO.Path]::GetDirectoryName($Exe)) 2>&1 | ForEach-Object { $line = "$_"; $writer.WriteLine("# preload: $line"); $line }
        $how = if ($LASTEXITCODE -eq 0) { 'done' } else { "ended with code $LASTEXITCODE" }
        $said = 'Preload {0} after {1:N1} min. Starting the game.' -f $how, ((Get-Date) - $began).TotalMinutes
        $writer.WriteLine("# $said"); Write-Host $said
    }
}
finally { Pop-Location }
# The game writes the log itself (VICTORY_LOG_FILE, appended after the lines above), and its output
# goes to this window as it is. Through a `2>&1` pipeline Windows PowerShell holds a program's stderr
# lines back until its stdout gives one: in the world, where nothing goes to stdout, the log stood
# still for minutes while the game ran on (and the lines piled up in this window's memory).
$writer.Dispose()
$env:VICTORY_LOG_FILE = $log
Push-Location $repo
$trainer = $null
try {
    if ($trainerExe) {
        $trainer = Start-Process -FilePath $trainerExe -WorkingDirectory $env:CLASSY_ZROX_PROFILE -WindowStyle Hidden -PassThru `
            -RedirectStandardOutput (Join-Path $env:CLASSY_ZROX_PROFILE 'attach.log') `
            -RedirectStandardError (Join-Path $env:CLASSY_ZROX_PROFILE 'attach-error.log')
    }
    & $victory run $Exe --console $console --execute
}
finally {
    if ($trainer) {
        if (!$trainer.HasExited) {
            try { $trainer.Kill() }
            catch [InvalidOperationException] { if (!$trainer.HasExited) { throw } }
        }
        $trainer.Dispose()
    }
    Pop-Location
}
# What `victory run` returned: a title that failed is a failed start for whoever called this script.
exit $LASTEXITCODE
