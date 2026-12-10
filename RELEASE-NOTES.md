# Classy 1.0.1 — TrueKeys rebuild

- Integrates TrueKeys **0.2.1** from its original MIT-licensed source, including
  native keyboard actions, raw mouse camera, menus and contextual keycaps.
- Fixes startup input by running the original TrueKeys control step from Classy's
  title-facing input reads and passing its actual keyboard snapshot. Space was
  verified in-game with mouse acceptance isolated.
- Suppresses Classy's former keyboard-to-pad mapping and prompt replacement
  while TrueKeys is active, keeping real controller devices available.
- Adds an Edit TrueKeys bindings button using the existing native Glass style.
- Preserves latest main's native Liquid Glass UI, Classy icon, renderer settings,
  performance optimizations and VIctoryTrainer compatibility.
- Builds TrueKeys automatically with BUILD.cmd and includes its configuration,
  generated icons and upstream licenses.
- Packages every runtime payload at the ZIP root; INSTALL.cmd verifies payload
  hashes and restores required subdirectories, preserving profiles and bindings.

TrueKeys startup is limited to its supported retail build. A separately installed
TrueKeys game-DLL stand-in must be removed before using this integrated runtime.
Only the local integration's verification report establishes what was tested;
no performance or full gameplay compatibility claim is implied by compilation.

# Classy 1.0.1

## New

- **Get NVIDIA DLSS files**, beside **Get AMD FSR files**: fetches NVIDIA Streamline, DLSS and DLSS frame
  generation (about 70 MB) from NVIDIA's GitHub, and shows when they are in place.

## Fixed

- **Apply environment overrides** no longer closes the launcher.

# Classy 1.0.0

The first release of Classy: the launcher rebuilt as a native Windows app with a Liquid Glass interface,
bundled with the VIctory runtime and VIctoryTrainer 2.1.5.

## New

- Liquid Glass interface drawn with Direct3D 11: glass buttons, tabs, menus, switches and sliders with their
  springs, light and press effects. It draws only while something moves, and rests when minimised or while
  the game runs.
- Play buttons: pressed, a droplet buds off the button and merges into it with a spinner; the page leans in
  towards the button while the game starts. When the game's window is up, a check draws itself in, the
  button turns green and a green ring with particles opens from it across the window. If the start fails,
  the button returns and says why.
- Settings live in `%LOCALAPPDATA%\Classy\settings.json`; an earlier launcher's settings are copied once.
- The runtime's window caption, in-game menu and play-script messages say Classy.

## Fixed

- Tabs and segmented choices select on a plain click (before, only a drag chose).
- Group headers say "1 setting" rather than "1 settings" (Polish plurals too).

## Contents

`Classy.exe` (self-contained), `victory.exe`, `play-foxhound.ps1` and its helpers, `VIctoryTrainer\`
(2.1.5), licences and notices. SHA-256 sums are in `BUILD-INFO.txt`.
