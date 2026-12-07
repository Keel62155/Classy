# Settings and environment variables (experimental branch)

The desktop launcher applies its display and graphics controls on the next launch. First-run migration loads the legacy choices. The runtime settings apply in this order, from lowest to highest precedence: play-profile defaults, legacy file, launcher controls, explicit environment overrides. Apply saves environment edits. An empty value clears a switch. The graphics tab lists raw overrides that affect its controls.

The standalone play script accepts `-Output` and `-Internal` separately from `-Dlss` and `-FrameGen`. Add `-PrintPlan` to inspect the effective configuration without running the title. Explicit display settings supersede the old raw scalar/picker overrides. Series S supports output up to 1920x1080. Both profiles offer 1920x1080, 1600x900, 1280x720, 960x540 and 640x360 internally when the chosen size fits the output. F3 shows the observed title render size and the present size.

The legacy F1 editor remains available for direct CLI sessions, including its existing save tools. Its variables are listed below. In desktop launcher sessions, the FPS line and F3 remain available.

## Performance overlay

Use **Performance > Overlay Size** to choose Extra Small (50%), Small (75%, the default), Normal (100%), or Large (125%). The panel scales with the output's fitted 16:9 dimensions relative to 1920x1080. The percentage and mode are saved in the launcher profile and applied at the next start.

**Overlay Mode** offers Compact, Detailed (the default), and Disabled. Compact shows real FPS, FPS with frame generation, frame time, estimated GPU utilization, RAM usage and local VRAM usage versus budget. Detailed keeps the existing graphs and diagnostics. F3 toggles Compact and Detailed. Disabled skips both drawing and F3 polling. The separate **Show overlay at startup** setting controls initial visibility for the first two modes.

CLI equivalents are VICTORY_PANEL_SIZE=50/75/100/125 and VICTORY_PANEL_MODE=compact/detailed/disabled. VICTORY_PANEL=1 displays an enabled panel at startup.

## The F1 menu's rows

### Graphics

| Variable | Row | Values | What it does |
|---|---|---|---|
| `VICTORY_MENU_DLSS` | DLSS Super Resolution | `quality` Quality, `balanced` Balanced, `performance` Performance, `dlaa` DLAA (native), `off` Off | NVIDIA DLSS upscaling: renders below the output resolution and reconstructs it. DLAA renders at native resolution with DLSS anti-aliasing. Needs an RTX card and NVIDIA's files. |
| `VICTORY_DLSS_PRESET` | DLSS model preset | `(unset)` Chosen by DLSS, `k` K, `j` J, `m` M, `l` L | Which DLSS model preset is used. Default lets the installed DLSS version choose. |
| `VICTORY_MENU_RES` | Resolution | `1440` 2560 x 1440, `1080to1440` 1920 x 1080 upscaled to 1440p, `4k` 3840 x 2160 | 3840 x 2160 is the console's own; 2560 x 1440 is native 1440p; 1080p upscaled uses the game's own upscaler. |
| `VICTORY_MENU_S_RES` | Render resolution | `1080` 1920 x 1080 (DLAA), `720` 1280 x 720 (console default), `626` 1113 x 626, `540` 960 x 540 (fastest) | The resolution the game renders at on Series S; the output is 1920 x 1080. Other than 720 needs DLSS, and sets its mode: 1080 DLAA, 720 Quality, 626 Balanced, 540 Performance. |
| `VICTORY_MENU_CONSOLE` | Console profile | `series-x` Series X (full detail), `series-s` Series S (lower detail, faster) | Which console the game runs as. It sets the game's own detail and resolution targets. |
| `VICTORY_FULLSCREEN` | Borderless fullscreen | `(unset)` Off, `1` On | A borderless window that covers the display. |

### Frame rate

| Variable | Row | Values | What it does |
|---|---|---|---|
| `VICTORY_MENU_FRAMEGEN` | Frame generation | `0` Off, `2` 2x, `3` 3x, `4` 4x, `5` 5x, `6` 6x | Inserts generated frames between rendered ones: 2x doubles the displayed frame rate, up to 6x. The game still simulates at the rendered rate, and input latency rises. Above 2x needs multi frame generation. |
| `VICTORY_MENU_FG_TYPE` | Frame generation type | `auto` Auto, `dlss` DLSS, `fsr` FSR 3 | DLSS Frame Generation (RTX 40 and 50) or AMD FSR 3 frame generation (other cards). Auto uses DLSS where it runs. |
| `VICTORY_MFG_UNLOCKER` | MFG Unlocker | `(unset)` Off, `1` On | The desktop launcher's experimental DLSS (MFG) backend uses the verified v1.7.2 DLL on RTX 40, with a selectable multiplier from 2× to 6×. |
| `VICTORY_MENU_FPS` | FPS limit | `1000` Unlimited, `120` 120, `60` 60, `30` 30 (console default) | Caps the rendered frame rate. 30 is the console's own cap. |

### Lighting and water

| Variable | Row | Values | What it does |
|---|---|---|---|
| `VICTORY_RT_RESOLVE` | Real bounce light (best picture, slower) | `(unset)` Off, `1` On | The game's own bounced light: lit walls and floors in shade. Costs about a quarter of the frame rate today. |
| `VICTORY_AMBIENT` | Ambient light fallback | `0.8` On (0.8), `1` Brighter (1.0), `0.5` Dimmer (0.5), `(unset)` Off | An approximate ambient term. The number is its intensity. |
| `VICTORY_AMBIENT_SPECULAR` | Reflection fallback | ON_UNSET | Approximate specular reflections. |
| `VICTORY_AMBIENT_AIR` | Fog brightness clamp | `1.5` 1.5, `1` 1, `2` 2, `(unset)` None | Clamps how bright volumetric fog gets with the ambient fallback. |
| `VICTORY_BVH_BUILDER` | Ray tracing: full BVH (experimental) | `(unset)` Off, `1` On | Builds the game's full ray-tracing acceleration structure (BVH). A few frames a second for now. |
| `VICTORY_WATER_LIGHT` | Water lighting quality | `(unset)` Full, `0` Reduced | Reduced omits two tiled water-volume lighting passes on 32-lane GPUs. Geometry and reflection shaders are unaffected. Every preset defaults to Full. |
| `VICTORY_PROBE_NEUTRAL` | Neutral probe light | `0.3` On, `(unset)` Off | A neutral light for the screen probes where the game's own has none. |
| `VICTORY_LEAVE_OUT` | Heat haze and decal defrag | `02384a60fda6f2d0,731a39171b568298` Skip both, `731a39171b568298` Skip heat haze only (play script default), `02384a60fda6f2d0` Skip decal defrag only, `(unset)` Run both | Two compute passes that are expensive for now. `02384a60fda6f2d0` is `CS_DefragHeap_ComputeRelocations` (decal heap defrag). |

### Effects (faster, lower detail)

| Variable | Row | Values | What it does |
|---|---|---|---|
| `VICTORY_SKIP_SHADOWS` | Skip shadows | `(unset)` Off, `1` On | Leaves the sun's and lights' shadow maps out: the scene is not drawn again for them. No shadows. |
| `VICTORY_SKIP_VEGETATION` | Skip foliage and trees | `(unset)` Off, `1` On | Leaves foliage, bush and tree draws out. |
| `VICTORY_SKIP_DISTANT` | Skip distant detail | `(unset)` Off, `1` On | Leaves distant super-LOD, impostor and LOD-light draws out. |
| `VICTORY_SKIP_REFLECTIONS` | Skip planar reflections | `(unset)` Off, `1` On | Leaves mirror draw passes out. Water reflections use a separate path. |
| `VICTORY_SKIP_PARTICLES` | Skip particles | `(unset)` Off, `1` On | Leaves GPU and weather particles out. |
| `VICTORY_SKIP_DECALS` | Skip decals | `(unset)` Off, `1` On | Leaves decal draws out. |
| `VICTORY_SKIP_VOLUMETRICS` | Skip volumetric light and fog | `(unset)` Off, `1` On | Leaves atmospheric fog passes out. Water transmission remains active. |

### Overlay

| Variable | Row | Values | What it does |
|---|---|---|---|
| `VICTORY_FPS_LINE` | FPS counter | `1` On, `0` Off | The FPS counter in the top-left corner. |
| `VICTORY_PANEL` | Performance overlay (F3) | `0` Off, `1` On | Frame time, CPU and GPU timings and draw calls, for troubleshooting. |

### Input

| Variable | Row | Values | What it does |
|---|---|---|---|
| `VICTORY_MOUSE_CAPTURE` | Lock cursor to window | `(unset)` Off, `1` On | Confines the mouse cursor to the game window. |
| `VICTORY_MNK` | Mouse and keyboard | `(unset)` Off, `1` On | Plays with mouse and keyboard; a controller still works. |
| `VICTORY_IME_ENGLISH` | Force English keyboard layout | `(unset)` Off, `1` On | Types with the English layout whatever the Windows input language is. |

### Advanced

| Variable | Row | Values | What it does |
|---|---|---|---|
| `VICTORY_EARLY_DEPTH` | Early depth test (early-Z) | ON_UNSET | Lets the GPU reject hidden pixels before shading them. Faster. |
| `VICTORY_WC_NO_BACK` | Skip large GPU readbacks | ON_UNSET | Keeps large buffers on the GPU instead of copying them back to system memory. Faster. |
| `VICTORY_SOFT_VIEWS` | Soft views (no hitch at cuts) | `copies` On, `(unset)` Off | Avoids a short hitch when a cutscene changes scene. |
| `VICTORY_TEXTURE_NO_WAIT` | Async texture uploads | ON_UNSET | The game carries on while a texture uploads; it may pop in a moment late. |
| `VICTORY_TEXTURE_STAGE_MS` | Texture streaming time | `16` 16 ms, 8 a frame, `auto` Adaptive, `8` 8 ms, `32` 32 ms, `64` 64 ms, `250` 250 ms (legacy) | How long each pass that uploads streamed textures may run. Less: steadier frames, textures a little later. Adaptive follows the frame rate (textures arrive soonest, frames less even). 250 ms: textures arrive late. |
| `VICTORY_RELAY` | Command relay | STAGES | How draw commands are handed to the GPU. 2 is fastest. Off turns frame generation off: it needs the relay. |
| `VICTORY_CARD_STEPS` | GPU-side copies | STAGES | Moves small memory copies from the CPU to the GPU. 2 is fastest. |
| `VICTORY_INDIRECT_BATCH` | Draw call batching | STAGES | Sends small pieces of drawing together. 2 is fastest. |
| `VICTORY_CARD_BUFFERS_MIN_KB` | Compare on the card from | `64` 64 KB, `1024` 1024 KB | Blocks this size or larger are compared on the card. |

### Advanced: command submission

| Variable | Row | Values | What it does |
|---|---|---|---|
| `VICTORY_THIN` | Thin command lists | ON_UNSET | The game's command-list calls only write down their arguments; VIctory's threads translate them. If characters' heads are missing, turn it off, with async submission on: both off turns frame generation off. |
| `VICTORY_JOIN_PARTS` | Join submission parts | `8` 8, `(unset)` 1 (Off) | Prepares up to this many parts of the game's submissions together. 1 prepares each on its own. |
| `VICTORY_ASYNC_SUBMIT` | Async submission | `(unset)` Off, `1` On | Submissions are prepared on a thread of VIctory's own. Thin command lists turn it on themselves; with them off, frame generation needs it: turning both off turns frame generation off. |

### Advanced: memory

| Variable | Row | Values | What it does |
|---|---|---|---|
| `VICTORY_PLACED_FILLS` | Constants after placed copies | `(unset)` Off, `1` On | Fills constant buffers after the placed copies that feed them. |
| `VICTORY_PORT_CONSTANTS` | Constants heap in place | `(unset)` Off, `1` On | Keeps the game's constants heap where it is. |

## Not in the menu

### Memory and residency

| Variable | Default (test profile) | What it does |
|---|---|---|
| `VICTORY_SLOT_EVICT` | `1` | Texture slots no draw used lately are given back once the card is over its budget (memory stack). |
| `VICTORY_SLOT_EVICT_PERCENT` | `85` (50 to 97) | Eviction starts above this percent of the DXGI budget. |
| `VICTORY_SLOT_EVICT_LOW_PERCENT` | the high one less 10 | ...and stops under this one. |
| `VICTORY_SLOT_EVICT_MB` | `256` (16 to 2048) | The most a pass lets go of. |
| `VICTORY_SAMPLED_MARKS` | off | Bindless usage feedback: shaders mark the texture slots they sample; the log says how many textures eviction could take. Part of the shader cache's key (a new warm-up). |
| `VICTORY_SAMPLED_EVICT` | off, **keep off** | Lets eviction take textures shaders pick by index that no shader marked. See "Known limitations". |
| `VICTORY_PC_MEMORY`, `_BAR_FIRST`, `_BAR_COPIED`, `_BAR_MB` | `1`, `1`, `1`, `512` | PC-native memory steps 2a to 2c (Codex). |
| `VICTORY_BUDGET_PACK`, `VICTORY_POOL_SMALL`, `VICTORY_POOL_FENCED`, `VICTORY_POOL_STATS` | | Memory stack switches (pools of small buffers, budget packing, statistics in the log). |
| `VICTORY_STAGE_POOL_MB` | | Optional cap on idle system-memory texture staging. Rounded down to 64 MiB blocks. `64` keeps at most one spare block, `0` keeps none. Live and fence-retired staging retain their normal lifetimes. |
| `VICTORY_TEXTURE_DROP_LEVELS` | `2` | Leaves out the largest mip levels of big textures. |
| `VICTORY_TEXTURE_STAGE_MS` | `16` (play script) | How long each pass that stages streamed textures may run: `8`, `16`, `32`, `64`, `250` (the code's own default, "legacy"), or `auto`: the frame's passes share a budget of 4 to 32 ms that yields to slow frames (30 % off a frame 1.5x the average, then 45 frames before it grows), grows 0.5 ms a frame with a backlog of 256 slots or more, and keeps 8 ms while slots starve. Also the menu's "Texture streaming time". The play script pairs the default 16 with `VICTORY_TEXSPK_PASS_MS=8` and `VICTORY_TEXTURE_CATCHUP=1`; any other value runs alone. |
| `VICTORY_TEXSPK_PASS_MS` | `8` with the default 16 ms passes | A fixed budget for the frame's texture passes together (Whiplash's launcher: 8); three times that while a backlog of 1,024 slots drains (`VICTORY_TEXTURE_CATCHUP=1`). Takes precedence over `auto`. |
| `VICTORY_TEXTURE_ROOM_PERCENT` | `90` (50 to 97) | The share of the budget up to which host copies of textures picked by index are made. |

### GPU maker profile and lazy compares (AIO optimization port, 2026-12-05)

Launcher: **Performance > GPU profile and memory compares**. A maker profile fills in only switches nobody set; a launcher row or an environment-editor value always wins. The profile is applied in `apps/victory/src/vendor_profile.rs`, outside the shader translator, so the shader cache key is unchanged.

| Variable | Default | What it does |
|---|---|---|
| `VICTORY_VENDOR` | auto (the card the game runs on) | `nvidia`, `amd`, `intel` or `auto`: whose profile applies. |
| `VICTORY_VENDOR_PROFILE` | `1` | `0`: no maker defaults are filled in. |
| `VICTORY_LAZY_COMPARE_MB` | `64` on NVIDIA, off elsewhere | Copies at least this many MiB (the 174 MB constants heap) are compared only where written lately, before a CPU send, and in a sweep. `0`: off. |
| `VICTORY_LAZY_NARROW` | `1` on NVIDIA, off elsewhere | Submission steps wait only for those copies' pieces written lately. Needs lazy compares; warns and does nothing without them. |
| `VICTORY_LAZY_GUARD` | `1` | Pieces both sent by the CPU and found written by shaders are always compared (AIO addition). `0`: upstream behaviour. |
| `VICTORY_LAZY_HOT`, `VICTORY_LAZY_SWEEP` | `64`, `128` | Compares a found piece stays "written lately"; pending pieces swept per submission. |

### Level of detail (engine patches, retail 1.0.2.1 only)

Launcher: **Graphics > Level of detail**. Patched only when the executable's BLAKE3 is the known retail build and every asked place has the expected bytes (all or none).

| Variable | Range | What it does |
|---|---|---|
| `VICTORY_LOD_SCALE` | 0.05 to 1 (the game's 1.0 = 1,000 m) | Distance detailed world models are drawn: `scale * 950 + 50` m. |
| `VICTORY_SMALL_CULL` | 0.25 to 16 (the game's 1.0) | Small objects are culled sooner the higher it is. |
| `VICTORY_VEHICLE_LOD_BIAS` | -2 to 4 (the game's 0) | Lower vehicle models the higher it is. |

### Shaders

| Variable | Default | What it does |
|---|---|---|
| `VICTORY_WAVE64_PAIRED` | water only | The paired Wave64 form for programs a 32-lane GPU refuses: unset = water programs, `all`, a list of name pieces, or `0`. |
| `VICTORY_PAIRED_EXCLUDE` | | Name pieces kept out of the paired form. |
| `VICTORY_PAIRED_LIST` | off | `1` names every program that took the paired form, in the log. |
| `VICTORY_SKIP_SHADOWS`, `_VEGETATION`, `_DISTANT`, `_REFLECTIONS`, `_VOLUMETRICS`, `_PARTICLES`, `_DECALS` | six on in the test profile (not volumetrics) | Leaves out pipelines of that effect, by shader name (faster, lower detail). Also the menu's Effects group. |
| `VICTORY_LEAVE_OUT` | `731a39171b568298` | Pipelines left out by hash. |

### Testing and diagnosis

| Variable | What it does |
|---|---|
| `VICTORY_HANG_WATCH_S=<s>` | When no frame begins, or the card gets no submission, for that long, every thread's stack goes to the log (and once more at twice that). |
| `VICTORY_HANG_WATCH_FILE=<path>` | The hang watch's own file: a line every 5 s (frames and submissions so far) and its stack dumps, written before stderr. Default: the temporary folder. |
| `VICTORY_LOG_FILE=<path>` | The game appends every log line to this file itself (the play script sets it to the run's log). Lines to stderr are queued and dropped, counted, if the reader stops reading. |
| `VICTORY_CAPTION_STATS` | On unless `0`: the window caption adds GPU and CPU share, private RAM, VRAM of budget, uptime, and the card (from Whiplash). |
| `VICTORY_KEYS=<s>:<key>,...` | Keys pressed at those seconds (reaches the pad and the mouse-and-keyboard bindings). |
| `VICTORY_KEYS_FILE=<path>` | The same, from a file read as it grows: lines `<key> [<hold s> [<after s>]]`. |
| `VICTORY_PANEL=1` | The on-screen numbers panel (F3). |
| `VICTORY_WIDE_CHUNK` | Buffer refresh checks per worker claim. Default `1`. The Performance tab offers the experimental `8` setting. Supported environment values are integers from `1` to `256`. |
| `VICTORY_GPU_PASS_TIMING=1` | The GPU-pass profiler (Codex). |

Shader warm-up (`victory warm`, and the menu's "Precompile shaders") runs six workers.


## Local output descriptor experiment

VICTORY_LOCAL_OUTPUT_VIEWS defaults to 0. Set it to 1 to use a thread-local CPU heap when
recording ordinary render-target and depth binds. The experiment keeps the resource ownership
and binding-cache rules.

### Rendering diagnostics

`VICTORY_FRAME_TIMES_RAW=1` logs chronological real-frame intervals under
`victory_gpu::frame_times`. Use these samples for whole-run percentiles
and the slowest 1% of real frames. This is additional logging and is off
by default.

The water geometry and reflection prepass receive paired Wave64
translation automatically on 32-lane hosts when the normal translation
cannot handle them. `VICTORY_WAVE64_PAIRED` remains available as a
translator diagnostic outside the settings menus.
