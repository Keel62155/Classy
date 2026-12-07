<h1 align="center">Classy</h1>

<p align="center">
  A Windows launcher and Direct3D 12 runtime that runs <b>your own</b> Xbox Series game dump on a PC, with VIctoryTrainer built in.<br>
  Rust · D3D12 · FSR 4 / FSR 3 · DLSS · native Liquid Glass launcher
</p>

---

## What it is

Classy loads an Xbox Series title you dumped from your own console and runs it on Windows. Its runtime
(`victory.exe`) translates the console's GPU command streams and shaders to Direct3D 12, emulates the platform
services the title needs, and adds PC features on top: modern upscalers, frame generation, mouse & keyboard.
The launcher (`Classy.exe`) sets everything up; its Liquid Glass interface is drawn natively with WPF and
Direct3D 11.

**No game files are included, downloaded or modified on disk.** Classy only ever reads your own copy, and every
change it makes happens in memory while the game runs.

## Highlights

| Area | What you get |
|---|---|
| **Launcher** | Native Windows app: finds your game, detects your hardware, one-click presets, display mode, frame generation, a system check and a one-click bug report (logs only, never game files). |
| **Trainer** | **Play with VIctoryTrainer** starts the game with the bundled VIctoryTrainer; nothing is installed elsewhere. |
| **Presets** | *Fast* (Series S profile, 720p → 1080p), *Balanced* (Series X, 1080p → 1440p), *Quality* (Series X, 4K). |
| **Upscaling** | AMD FSR 4 on RDNA 4 (official signed AMD DLLs, fetched with one click) or NVIDIA DLSS via Streamline. |
| **Frame generation** | AMD FSR 3 (recommended on Radeon) or DLSS Frame Generation on RTX 40/50. |
| **Mouse & keyboard** | Hidden cursor, mouse look, remappable `bindings.ini`, and in-game button prompts that show your keys. |
| **Overlay** | FPS, frame-generation FPS and a live `SHADERS: N` counter while a scene is still compiling. |

## Use

1. Unzip `Classy-<version>-win-x64.zip` into a folder of its own.
2. (AMD) run `Get-AMD-FSR.cmd`, (NVIDIA) run `Get-NVIDIA-DLSS.cmd` to fetch the vendor's own files.
3. Start `Classy.exe`, click **Browse...** if the game is not found, pick a preset and press **Play**
   (or **Play with VIctoryTrainer**).

Settings are kept in `%LOCALAPPDATA%\Classy\settings.json`. On its first start Classy copies the settings of
the launcher it replaces (`%LOCALAPPDATA%\Ophanim\launcher.json`) there once and leaves the original alone.

Requirements: Windows 10/11 (64-bit), a Direct3D 12 GPU with up-to-date drivers, **32 GB RAM** recommended
(the title commits ~27 GB; 16 GB needs a large page file), and a dump of the game **from your own console**.
DLSS frame generation needs an NVIDIA RTX 40 series or newer GPU.

Advanced users can start a run directly:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\play-foxhound.ps1 `
  -Exe 'D:\Dumps\game_scarlett_master.exe' -SeriesS -Dlss off -FrameGen -FgType fsr -Display borderless
```

## Build

Run **`BUILD.cmd`**. It builds `victory.exe`, `Classy.exe` and VIctoryTrainer at low priority with 3 jobs,
stages them in `dist\Classy` and zips that folder to `dist\Classy-<version>-win-x64.zip` (every file at the ZIP's
root). Options are listed at the top of `scripts\build-classy.ps1` (for example `BUILD.cmd -Jobs 6 -TrainerTests`).

Needs:

- Rust (the toolchain pinned in `rust-toolchain.toml`; `rustup` installs it on first use)
- the .NET 10 SDK
- Visual Studio 2022 with "Desktop development with C++", and CMake 3.24 or newer

Nothing is downloaded during the build apart from Rust crates and NuGet packages (pinned by `Cargo.lock` and
`launcher\src\Classy\Classy.csproj`); the trainer's C/C++ dependencies are in `third_party\`.

## Layout

| Folder | What it holds |
|---|---|
| `apps\`, `crates\`, `xtask\`, `tests\` | the runtime (`victory.exe`), in Rust |
| `launcher\` | the launcher (`Classy.exe`): `src\Classy` (C#, WPF), `shaders\` (HLSL and the compiled `.cso`, with the original GLSL) |
| `trainer\VIctoryTrainer\` | VIctoryTrainer 2.1.5 (C++, CMake) |
| `third_party\` | the trainer's dependencies: Dear ImGui, MinHook, Zydis, Zycore |
| `scripts\` | the play script (`play-foxhound.ps1`), the vendor-file fetchers and the build script |
| `docs\` | design notes, settings reference and findings |

## Controls (default `bindings.ini`)

| Action (pad) | Key |
|---|---|
| Move (left stick) | W A S D |
| Look (right stick) | Mouse |
| RT / LT | Left / right mouse button |
| A | Shift, Enter |
| B | R, Backspace |
| X | Space |
| Y | F |
| LB / RB | Tab / Q |
| Left / right stick click | Ctrl / middle mouse button |
| Menu / View | Esc / V |
| D-pad | Arrow keys |

Edit `bindings.ini` to remap. **F3** opens the performance overlay.

## Status & known issues

- Rendering can still break in some places: textures may load late or not at all (blurry or white surfaces), and
  objects may glitch, flicker or pop in and out.
- Distant tree sets can swap in some open-world areas (the title's imposter streaming), with FPS drops.
- First-time scenes compile shaders; the overlay's `SHADERS` counter shows when a scene is ready.

Bug reports: use **Report problem** in the launcher and attach the zip (logs and system info only).

## Credits & license

Classy is free software under the **GNU General Public License v3.0 or later** ([LICENSE](LICENSE)). Its runtime
builds on the open-source VIctory project and its forks, and VIctoryTrainer on ScriptHook VI and Z-ROX: see
[CREDITS.md](CREDITS.md) and `trainer\VIctoryTrainer\victorytrainer\NOTICE.md`. The launcher's MIT-licensed
sources (Liquid Glass UI, Distortion Waves, Vortice.Windows, .NET) are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Copyright notices of the original authors are kept in the
source. AMD FidelityFX and NVIDIA Streamline/DLSS are loaded at run time from files you fetch and remain under
their own licences.

This project is not affiliated with or endorsed by any game publisher or platform holder.
