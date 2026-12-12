# Classy 2.0.1: Compatibility Preview

Contains Classy 2.0.1, VIctoryTrainer 2.2.0, TrueKeys 0.2.1 and LarpCity 1.3.0.

## New since 2.0.0

- **Launch with VISE**: an optional Liquid Glass checkbox beside the Play
  buttons. Choose your VISE 0.4.0 runner bundle folder in System > VISE. The
  choice is remembered and works with either runtime. VISE itself is not bundled.
- **Play with ViceMenu**: starts the game with VISE's own menu. Available when
  Launch with VISE is on.
- VISE and VIctoryTrainer use competing game hooks, so the launcher never loads
  both. Your existing VISE configuration is restored when the game closes.

## Fixed

- The installer no longer depends on optional PowerShell modules to check files.
- The VISE and Kerosene licence texts for code used by VIctoryTrainer are now
  included, and an author's name in the Liquid Glass notice is corrected.
- A LarpCity source file skipped by .gitignore in 2.0.0 is now kept.

## Unchanged

Both game runtimes, VIctoryTrainer's features, TrueKeys and all graphics
settings are the same as in 2.0.0. There is no performance change in this release.

## Install or update

Extract the whole ZIP to a writable folder and run INSTALL.cmd, then PLAY.cmd in
the installed folder. To update, close Classy and the game, then run in PowerShell:

    .\install-classy.ps1 -Destination "your existing Classy folder"

Settings, key bindings, saves and caches are kept, and replaced program files are
backed up. Supply your own legally obtained game; no game files are included.

## Known limits

- VISE, ViceMenu and VIctoryTrainer's in-game features (menu, spawning, freecam,
  world editor) have not been confirmed in LarpCity gameplay.
- VISE and ViceMenu have not been confirmed in gameplay on the Classy runtime.
- The game uses a lot of memory. The launcher stops it if free memory runs
  critically low, so close other large programs first.
