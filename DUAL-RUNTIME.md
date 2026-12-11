# Classy 2.0.0 dual-runtime checkpoint

The native Liquid Glass launcher can select the existing Classy engine or the
unchanged LarpCity 1.3.0 engine. No Ignition window, artwork, updater, mod browser,
save manager or ReShade manager is embedded.

LarpCity uses its own options.ini, launcher.ini, controls.ini, data and cache.
The graphics page exposes Ignition's 101 settings plus the runtime's language
and title frame-rate fields. Default/Low/Medium/High/Ultra use Ignition's exact
quality/texture preset rules; unrelated fields are preserved. Custom reflects
individual edits. Performance's launch frame-rate field overrides the title cap,
as in Ignition. LARP_* overrides apply last, separately from VICTORY_* overrides.
Unknown INI values, comments and sections survive normal field edits.

DLSS, FSR, frame-generation selections and capability checks use the original
runtime interfaces. Selecting an option is not proof of hardware support or
successful frame generation. RTX 4060 native DLSS FG is 2x; higher multipliers
require a separately supported runtime path. No unlocker is silently bundled.
Native LarpCity input is used for that runtime. TrueKeys and VIctoryTrainer
remain available with Classy; their LarpCity ABI compatibility is unverified,
so the launcher does not blindly inject them into LarpCity.

## Verification and remaining blocker

Release launcher compilation passed, original launcher selftest passed, and
228 LarpCity configuration/argument/preset/INI checks passed. The existing
Classy engine compilation, workspace tests and Clippy results are recorded in
HANDOFF.md; its renderer was not changed for this launcher integration.

Both Classy and standalone Ignition started the same isolated LarpCity binary
and imported graphics configuration, but automated inputs did not get past the
account picker in either route. A temporary input test was restored afterward.
There is no valid matched gameplay FPS/P99, FG retention or visual-quality
result for this integration. Menu FPS must never be presented as gameplay FPS.
Next test: use physical input to enter the world, then compare the same save,
route, camera, warm cache, graphics and frame-generation state in both launchers.
Only afterward increase quality one group at a time.

Live logs are bounded in the UI; full logs remain in the private installation.
Private commit, working set, dedicated and shared GPU memory are labelled
separately. A guard stops only the child runtime below 1536 MiB available
physical RAM or 2048 MiB available commit. No system settings are changed.

## Build and distribution

BUILD.cmd builds Classy, TrueKeys integration and the public-catalog trainer.
The complete pinned LarpCity source is in corresponding-source/LarpCity-1.3.0
in the source export. Build it with the toolchain pinned there:

    cargo build --manifest-path corresponding-source/LarpCity-1.3.0/Cargo.toml --release --locked -p larp -j 6

Run this from that source folder's own directory instead if Rustup needs to
select its rust-toolchain.toml. Use build-path remapping for distributable
binaries. The supplied LarpCity binary is reused from the published 1.3.0
archive, not rebuilt or altered by this integration. Its code/data sections
match the privately installed Ignition-branded reference; only PE resources
differ. Both hashes are recorded in the local verification report.

The flat archive has INSTALL.cmd, verified payloads and an installation map.
Extract everything and run INSTALL.cmd; PLAY.cmd in the resulting installation
opens the launcher. Browse to your own game installation. No game, personal
settings, saves, caches, logs, Git metadata or optional private mods are shipped.
Repeat installation preserves configuration and backs up changed binaries.

Classy/LarpCity are GPL-3.0-or-later. Ignition nonvisual settings/helpers are
MIT at 67b24eca7c5c661798c8427d475b1f6f19f7a753. Separate NVIDIA, AMD, Microsoft
and .NET terms accompany their unmodified runtime components. See LICENSES.txt
in the compiled package and the individual notices in source.
