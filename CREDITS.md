# Credits

Classy is free software under the GNU General Public License v3.0 or later. It is made of three parts:
the runtime (`victory.exe`), the launcher (`Classy.exe`) and VIctoryTrainer.

## The runtime

Classy's runtime is a fork of **Ophanim** (GPL-3.0-or-later) by its author and contributors, the
runtime and launcher Classy succeeds. It builds on these GPL-3.0-or-later projects, whose copyright
notices are kept in the source:

- [VIctory](https://github.com/Marvisak/VIctory) by Marvisak and contributors: loader, runtime
  services, Direct3D 12 back end and shader recompiler.
- [VIctory-NVIDIA](https://github.com/trustno1-coder/VIctory-NVIDIA) and
  [foxhound](https://github.com/readmet3xt-lab/foxhound), with the work they credit
  ([fxceless/victory-fork](https://github.com/fxceless/victory-fork),
  [avatarmanz/VIctory-7900XTX](https://github.com/avatarmanz/VIctory-7900XTX) and others).
- [cool_fox](https://github.com/DoubleGhosty/cool_fox),
  [DexNom/VIctory](https://github.com/DexNom/VIctory),
  [Belobug/VIctory-Belobug-AMD](https://github.com/Belobug/VIctory-Belobug-AMD),
  [Kemerd/VIctory-NVIDIA-RT](https://github.com/Kemerd/VIctory-NVIDIA-RT) and Project Neptune VI.
- Whiplash (VIctory-ALFRED, built on VIctory-NVIDIA and foxhound) by the Whiplash team and
  contributors (GPL-3.0-or-later): the F1 settings menu (`host/menu.rs`, `host/menu/`, the
  output-merger descriptor heaps and blended overlay `host/picture*`, `host/qoi.rs`), the window
  caption and F3 panel (`host/caption.rs`, `host/panel.rs`) and the frame-generation reasons
  (`streamline/why.rs`). See `docs/whiplash-port.md`.
- VIctoryUnified (GPL-3.0): the effect switches (`VICTORY_SKIP_*`, `pipeline/make.rs`), the
  ScriptHook VI host adapter (`apps/victory/src/scripthook_host.rs`) and the paired Wave64
  translation (`emit/bitcode/paired.rs`, `emit/lower.rs` `with_paired`, its use in `emit/mod.rs` and
  `shader_cache.rs`), which VIctoryUnified took from
  [stellarr-studio/kelvaroq](https://github.com/stellarr-studio/kelvaroq) (GPL-3.0).
- [LARP](https://github.com/gamingwithhomie/larp), commit
  `84f8870567ffd35786fa5c2be8229faf91a6f771` (GPL-3.0-or-later): per-pipeline
  cached blobs, checksummed disk format, asynchronous writer and unrequested
  graphics-pipeline reclamation, adapted to the runtime's existing creation book,
  metadata and scheduler. Original notices retained in `pipeline/blobs.rs`.
- [victory-memory-stack](https://github.com/skornuta/victory-memory-stack) by skornuta (GPL-3.0):
  the optional idle texture-staging cap, adapted to the runtime's fenced upload pool.

Third-party components loaded at run time from folders you supply: AMD FidelityFX (AMD's licence,
saved beside the files), NVIDIA Streamline / DLSS / Reflex (NVIDIA's).

## The launcher

`Classy.exe` keeps the launcher logic of Ophanim's launcher (`launcher/src/Classy/Launcher/Logic.cs`,
GPL-3.0-or-later) and ports Liquid Glass UI and Distortion Waves (MIT). Those and the libraries it is
built with are listed, with their licence text, in `THIRD-PARTY-NOTICES.md`.

## VIctoryTrainer

VIctoryTrainer 2.1.5 (`trainer/VIctoryTrainer`) is a modified version of ScriptHook VI
(GPL-3.0-or-later) with code ported from Z-ROX 0.2.7 (GPL-3.0-or-later), and uses GTA VI NativeDB
(CC BY 4.0). See `trainer/VIctoryTrainer/victorytrainer/NOTICE.md`; in a built copy,
`VIctoryTrainer\NOTICE.md` and `VIctoryTrainer\licenses\`. Its C/C++ dependencies (Dear ImGui,
MinHook, Zydis, Zycore) are in `third_party/` with their licences.

## TrueKeys 0.2.1

Keyboard/mouse actions, native mouse camera, menus and contextual keycaps use
[FiveNine/truekeys](https://github.com/FiveNine/truekeys) at tag v0.2.1,
commit `0ef7fcc46ce3454fa9e2535e34c59faba00e7260` (MIT). Original implementation
is included under third_party/truekeys, with a documented Classy host adapter.
Kenney Input Prompts artwork is CC0; both upstream notices accompany releases.
The original Windows installer DLL is not substituted for a game DLL.

## LarpCity 1.3.0 performance integration (local test candidate)

Reused GPL-3.0-or-later implementations from larpcity/larp commit f2d29fea48a920b608c2e750d25ebfe06e0288c2: stack-first heap range storage; early heap-table lookup caching; bounded release-only reclamation; native per-adapter/driver/PIX cache identity; warm-manifest codec, atomic file writing and runtime-module identity. Classy adapts these to its own recording lifetimes, retirement gate, cache metadata and conservative sampler generation checks. Existing GPL and third-party attribution remains applicable. No private Whiplash implementation or game binary/data was imported.

## Separate LarpCity runtime and Ignition configuration logic

LarpCity 1.3.0 is a separate GPL-3.0-or-later runtime, revision `f2d29fea48a920b608c2e750d25ebfe06e0288c2`, from https://github.com/larpcity/larp. Corresponding source is supplied separately with dual-runtime exports. The runtime's authors retain their credits; Classy does not claim their engine work.

Ignition 1.14.2, copyright (c) 2026 zro, revision `67b24eca7c5c661798c8427d475b1f6f19f7a753`, https://github.com/zro-zro-zro-zro/Ignition (MIT): reused its nonvisual `LarpSettings` option/preset definitions, read-only hardware checks, non-executing fork launch-script reader, and input environment mappings. Adapted INI/launch logic is identified in source. Full MIT notice: licenses/Ignition-MIT.txt. Ignition's visual design, artwork and application are not embedded or redistributed by Classy.
