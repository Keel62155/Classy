# VIctoryTrainer 2.2.0 LarpCity compatibility preview

This is a startup-verified compatibility candidate, not a completed gameplay
certification. Graphics optimization is paused for this task.

## Implementation

- Reuses Chiev VI's GPL-3.0-or-later mapped-title finder, pinned at
  ca5e0c60e2a2ee3368190346849e3eda0518d105. It validates title PE identity,
  image layout and bound imports rather than treating larp.exe as the game.
- Larp's existing mods loader loads shvi_core.dll. An explicitly armed worker
  waits outside the loader lock and enters the existing hosted-start path.
- Native tables, plugins, settings and logs use an independent trainer profile.
  No original game-folder installation is needed. The original Classy hosted
  startup ABI and trainer plugin ABI remain unchanged.
- The pre-interpreter resource callback, live resource owner checks, native
  quarantine and offline guards are retained. Trainer feature code is unchanged.
- Process-wide startup ownership blocks duplicate core copies. The launcher
  refuses competing ScriptHook loaders and rejects the older hosted-only core.
- Trainer mode suppresses VISE's xinput bootstrap for that child process, avoiding
  a competing interpreter detour/menu. This uses the trainer's existing
  VISE-derived bridge; it does not load arbitrary VISE Luau plugins through SHVI.
- Ordinary Play does not arm the trainer and preserves the native VISE setup.
  LarpCity's settings key is F10; VIctoryTrainer keeps F4.
- LarpCity executable is byte-for-byte unchanged. Launcher starts the runtime
  directly and retains auto-minimization, settings, presets and native input.
  Six shader-warming workers are now explicitly enforced for Classy launches.

## Validation on December 11, 2026

- MSVC Release build, at most six compile jobs: PASS.
- All 42 CTest tests: PASS, including title identity, unbound imports, invalid
  image layout and unreadable import-page checks; trainer/editor/resource tests
  and existing WARP overlay tests remain passing.
- Native launcher Release publish and 343 configuration/selftests: PASS.
- TrueKeys adapter Release rebuild with path remapping: PASS (existing warnings).
- Installer scratch tests: flat extraction, hashes, backup, idempotence,
  unrelated-data preservation, tamper/traversal rejection, separate Larp profile,
  untouched runtime/options/game sentinel, duplicate loader rejection: PASS.
- Actual LarpCity startup through Play with VIctoryTrainer: core and both trainer
  plugins loaded; 6,827 native handlers bound, zero ID mismatches/outside-image
  handlers; resource callback available; same pre-interpreter hook bound.
  Trainer reached its ready tick and reported 279 features, 273 available.
- First live smoke launch inherited the reference's 12 warming workers despite
  editing options.ini, because the fork-script interpreter supplied a literal
  value. Corrected by explicitly setting six in the final child launch plan.
  No graphics settings changed. The final correction is build/selftest verified;
  another gameplay run was not attempted under the same memory pressure.
- The guard stopped the run while entering the 3D scene: available physical RAM
  1,492.3 MiB, below the 1,536 MiB floor; private commit 14,904.4 MiB, working set
  10,405.6 MiB. Commit headroom remained 17,872.9 MiB. This was a deliberate safety
  termination, not evidence of a trainer crash or a proven memory leak.

## Not yet verified

F4 visual opening, actual vehicle/NPC/object spawning, freecam, world-object
transforms, and closed-menu FPS overhead on LarpCity still require gameplay
testing with adequate physical-memory headroom. No gameplay FPS, FG retention,
or negligible-overhead claim is made. Previous no-trainer benchmark results are
not a matched A/B for this run. Do not count loading-screen FPS as gameplay FPS.

The personal installation retains its full existing trainer/catalogs. The
redistributable preview/source omits the two optional catalogs whose rights
were previously unconfirmed. Required ScriptHook, Chiev, VISE, Z-ROX, TrueKeys
and dependency notices/licenses remain included. No private code is imported.

## Manual checks remaining

With sufficient free RAM, use the existing Classy Play with VIctoryTrainer
button, enter the copied offline save, press F4, spawn one vehicle and one
object, test selection/movement/undo, then freecam on/off. Test protagonist
switching only in appropriate free roam. Stop on failed native/quarantine or
critical memory pressure; do not save over original saves during experiments.
Then compare ordinary Play and trainer-closed runs with identical settings,
save/camera route and native application-present timings.
