# VIctoryTrainer, built into Classy

`BUILD.cmd` (or `scripts\build-classy.ps1`) builds VIctoryTrainer along with `victory.exe` and
`Classy.exe`. It puts the trainer in `VIctoryTrainer\` next to `Classy.exe`. **Play with
VIctoryTrainer** uses that folder, so the launcher never asks for `trainer.asi`.

The source is `trainer\VIctoryTrainer\` (VIctoryTrainer 2.1.5). Its C/C++ dependencies come from
`third_party\` at the commits its `CMakeLists.txt` pins; `-TrainerDeps download` lets CMake fetch them
instead, and `-TrainerSource <folder>` builds another trainer tree (2.1.2 or newer, which has the
`victory_density` plugin the launcher's world density and draw distance rows need).

## What the build produces

| File in `dist\Classy\VIctoryTrainer\` | Built from |
| --- | --- |
| `shvi\shvi_core.dll` | the trainer's `shvi_core` target |
| `shvi\plugins\trainer.asi` | the `trainer` target |
| `shvi\plugins\victory_density.asi` | the `victory_density` target (`victorytrainer\plugins\victory_density.c`) |
| `shvi\natives\1794606036.json` | `nativedb\db\1794606036\native_table_full.json` |
| `shvi\trainer_vehicle_catalog.txt` | `victorytrainer\trainer_vehicle_catalog.txt` |
| `LICENSE`, `NOTICE.md`, `licenses\` | the trainer's GPL notice, NativeDB CC BY 4.0, MinHook, Dear ImGui, Zydis, Zycore |

`dist\Classy\BUILD-INFO.txt` records the source commit, the trainer version and a SHA-256 for every
file.

VIctoryTrainer is GPL-3.0-or-later, a fork of ScriptHook VI. Its own `NOTICE.md` lists its sources and
credits, including Z-ROX for the waypoint teleport. It is single-player only. Never copy it into the game
folder: Classy starts it from this folder.
