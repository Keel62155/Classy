# Porting from Whiplash (VIctory-ALFRED)

Whiplash ("VIctory-ALFRED, built on VIctory-NVIDIA and foxhound") is GPL-3.0-or-later, by the
Whiplash team and contributors, like Classy and the projects it builds on. What was taken from
it is credited in `CREDITS.md` and named in each commit.

## The F1 settings menu (ported)

Whiplash's menu replaces Classy's flat list (`crates/victory-gpu/src/host/menu.rs`, with
`host/menu/` (panel, status, chip, art), the blended overlay `host/picture*`, `host/qoi.rs`, and
`Host::output_views`).

- **Groups:** Graphics, Frame rate, Lighting and water, Effects, Overlay, Input, Advanced,
  Advanced: command submission, Advanced: memory.
- **Help line** for each row. When a row isn't set, it shows what this start actually does,
  marked "(default)".
- **Rows that apply at once** are marked. Overlay rows apply live; the rest take effect at the
  next start.
- **Tied rows:** bounce light with the ambient fallbacks; the Series S render resolution with
  DLSS's mode (1080: DLAA, 720: Quality, 626: Balanced, 540: Performance).
- **Actions:** apply and restart, save (next launch), precompile shaders (restarts; six workers),
  reset to defaults, export and import the game's save, close.
- **Keys:** Up/Down pick, Left/Right change, Enter runs the picked action, F1 or Esc closes.
- **Persistence:** the menu writes `victory-settings.txt` beside the launcher's scripts
  (`VICTORY_MENU_FILE`). The play script applies it at every start, so the launcher and the menu
  share one configuration.
- **Classy's own rows**, kept in the new layout:
  - **Effects group:** the effect switches `VICTORY_SKIP_*`.
  - **Lighting and water:** the water surface on 32-lane GPUs (`VICTORY_WAVE64_PAIRED`) and the
    neutral probe light.
  - **Input:** mouse and keyboard.
  - **Advanced: memory:** the two constants switches.
- **Unavailable here, and marked so:** the MFG unlocker mod ("not in this build"). Native
  multi-frame generation above 2x needs an RTX 50. On an RTX 40 the frame-generation row offers
  the multiples, and the runtime gives no more than the driver allows.
- **Ported later:** the window caption's figures (`host/caption.rs`, `VICTORY_CAPTION_STATS`:
  GPU and CPU share, private RAM, VRAM of budget, uptime, the card) and the shader status words
  in the caption ("PREPARING SHADERS (n left)", "SHADERS READY").
- **Not ported:** the warm-up notice, which needs Whiplash's newer stats panel. The menu's art
  panel needs QOI files that aren't in Whiplash's repository either; without them the menu draws
  in the built-in dot letters, as Whiplash's own build does.

The frame-generation reasons (`streamline/why.rs`, `FgOff`) came with the menu. Classy reads
them more simply than Whiplash: frame generation was asked for and isn't running, or DLSS is off.

## Whiplash's launcher defaults, measured on an RTX 4060

Two walking runs each against the play script's defaults (`evidence/whiplash-defaults-table.txt`):

| Case | FPS | p99 ms | Longest ms | Frames > 100 ms | Spiky seconds | VRAM MB | Private RAM MB (peak) |
|---|---|---|---|---|---|---|---|
| Defaults | 22.8 | 81.9 | 357 | 74 | 10.4 % | 6,078 | 19,600 |
| `VICTORY_PASSES_HOT=1`, `VICTORY_HELPER_PRIORITY=1` | 21.9 | 88.0 | **168** | 85 | **6.9 %** | 6,087 | 19,800 to 20,600 |
| `VICTORY_LEVELS_ON_DEMAND=1` | 15.6 | 121.5 | 194 | 205 | 2.6 % | **7,100** | **21,200** |

- **Adopted:** `VICTORY_PASSES_HOT=1` and `VICTORY_HELPER_PRIORITY=1`, for their shorter longest
  frames and fewer spiky seconds. Average FPS and p99 differed within the scenes' own variance.
- **Left off:** `VICTORY_LEVELS_ON_DEMAND`. On this card it used a gigabyte more VRAM, doubled
  the texture backlog and cost a quarter of the frame rate.
- **Adopted, see `docs/texture-staging.md`:** `VICTORY_TEXTURE_STAGE_MS=16`,
  `VICTORY_TEXSPK_PASS_MS=8` and `VICTORY_TEXTURE_CATCHUP=1`.

## Compared, not ported (yet)

- **Whiplash-only launcher defaults** (code Classy doesn't have): `VICTORY_GPU_RESIDENT`,
  `VICTORY_SPARES_BY_HEADROOM`, `VICTORY_TEXTURE_RETRY`, `VICTORY_SPLIT_DISPATCH`,
  `VICTORY_CUT_TABLES`, `VICTORY_SWEEP_WRAP`, `VICTORY_ASYNC_PSO_SAVE`, `VICTORY_LIST_ALIAS_EXACT`,
  and the ambient fallback's `VICTORY_AMBIENT_CAMERA` / `VICTORY_AMBIENT_NORMALS`.
- **The ambient fallback.** Whiplash's is about 4,900 lines with the title's camera and normals,
  against Classy's 2,000 (marching, neutral light). The two hook into the draw path at different
  places, so a port replaces hooks across the renderer.
- **Memory.** Whiplash has no bindless usage feedback. Classy has its own: sampled marks
  (`VICTORY_SAMPLED_MARKS`, `VICTORY_SAMPLED_EVICT`, `sampled.rs`).
