# Classy 1.0.1 — TrueKeys 0.2.1

This revision starts from the latest Classy main (`ce7b2ef`) and preserves its
native Liquid Glass renderer, restored Classy icon, runtime performance work,
DLSS/FG controls and VIctoryTrainer integration.

## Install this release

Extract **Classy 1.0.1.zip**, then run **INSTALL.cmd**. Every archive file is at
its root. The local installer verifies SHA256 payload hashes and restores the
shader/trainer directory layout into `Classy-1.0.1` beside the extracted files.
It preserves existing profiles and TrueKeys bindings, backs up changed program
files and leaves new TrueKeys defaults beside an existing custom configuration.
Choose your own compatible game executable in the launcher. Game files are not
modified. Do not run the upstream TrueKeys game-folder installer for this build.

Startup Space acceptance was verified in-game. Full world-control testing was
stopped by the physical-memory guard; see TRUEKEYS-VERIFICATION.md for limits.

## Controls

TrueKeys 0.2.1 replaces the legacy bindings.ini/synthetic-gamepad input path.
It sends native game actions and uses its original contextual prompt resolver,
including vehicle interaction prompts, instead of globally replacing A/B labels.
Open **Performance → Controls and start-up → Edit TrueKeys bindings**. The
configuration documents foot, vehicle, aircraft, menus and mouse controls and
reloads saved changes during play (native bindings require a restart).

Physical controllers remain provided by Classy's XInput/HID backend. TrueKeys
arbitrates based on the last active physical device and defers prompt conversions
and keyboard actions while the controller is active. An attached idle controller
does not require removing keyboard support. Legacy Classy prompt settings are
not used by the TrueKeys runtime. Do not load a second TrueKeys stand-in or patch.

TrueKeys currently supports the retail image with timestamp `6af783d4` and image
size `0b06d000`; Classy also requires its existing known-build validation before
calling the fixed-address hooks. Unsupported images fail explicitly.

## Build

Run **BUILD.cmd -Jobs 6**. Requires Rust, .NET 10 SDK, Visual Studio C++/CMake,
and Python 3 with Pillow (`python -m pip install Pillow`). BUILD.cmd compiles
Classy, the runtime, original vendored TrueKeys and VIctoryTrainer, generates
the original upstream icon movie, runs the launcher self-test and packages a
flat `Classy 1.0.1.zip`. Default and maximum compiler jobs are six. The runtime
shader-warming configuration remains six workers. Required notices are included.

The vendored glyph asset is stored losslessly compressed; prepare-truekeys.py
restores it for the upstream include_bytes! sites. No game assets, private SDKs,
saves or shader caches belong in the source or release.

See RELEASE-NOTES.md and TRUEKEYS-VERIFICATION.md for actual test coverage.


## License and attribution

Classy/VIctory is GPL-3.0-or-later; TrueKeys is MIT and its Kenney artwork is CC0. Required notices remain included; see CREDITS.md and THIRD-PARTY-NOTICES.md. Classy is independent of the game publisher.
