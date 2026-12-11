# Classy 2.0.0 — Compatibility Preview

Bundled versions: Classy 2.0.0; VIctoryTrainer 2.2.0; LarpCity 1.3.0
(f2d29fea48a920b608c2e750d25ebfe06e0288c2).

Includes the Liquid Glass dual-runtime launcher, all 101 Ignition graphics
settings and exact presets, contextual help, technical labels, separate runtime
configuration/overrides, native DLSS/FSR/FG controls, auto minimize/restore,
monitoring, memory guards and existing original-runtime TrueKeys support.

VIctoryTrainer retains its feature implementation: F4 menu, search/favorites,
vehicle/NPC/object creation, weapons/money, Z-ROX powers, resource bridge,
freecam, world editing/group transforms/undo-redo/creation files, outfits,
companions and protagonist-switching paths. Existing feature-specific
experimental limitations still apply; listing a retained feature is not a new
in-game certification. Universal core startup now supports both runtime routes.

## Verified

MSVC release and all 42 trainer CTests; native launcher release and 343 launcher
selftests plus original launcher checks; installer scratch tests including
hash/tamper/traversal rejection and preservation; mapped-title native-handler
binding and pre-interpreter bridge installation during a real LarpCity launch.
Version metadata, archive integrity, clean installation, dependencies and
privacy are checked in the final release verification artifacts.

## Gameplay limitations

LarpCity trainer visual opening, actual spawning, freecam, object editing and
closed-menu FPS overhead remain unverified. The guarded run stopped on physical
memory pressure at the first 3D transition; it was not a proven trainer crash.
No new gameplay FPS, generated/displayed FPS or FG-retention figure is claimed.
The latest matched no-trainer indoor measurements are historical development
results, not an A/B for this trainer release.

## Distribution changes

Complete compiled replacement shaders and binding sidecars are included (243
files), with GPL HLSL/build sources. Both runtime dependency sets are app-local.
The distributed LarpCity executable is the original official 1.3.0 binary,
unchanged. The private working copy remains untouched; its Ignition-added game
logo/version resources are not redistributed. Executable code sections match.

No saves, caches, logs, credentials, personal paths/configurations, game files,
private dependencies or unconfirmed optional catalogs are included. Required
licenses/credits remain. No automatic upload, GitHub release or push occurred.
