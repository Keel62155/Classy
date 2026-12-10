# Classy 1.0.1 TrueKeys handoff

Work is isolated on codex/truekeys-0.2.1 from Classy ce7b2ef. No push.
See TRUEKEYS-VERIFICATION.md for evidence and manual testing limitations.
The original latest main icon, Liquid Glass UI and VIctoryTrainer are retained.

User is doing manual testing. Do not take over their PC or launch gameplay.
Retest startup Space after installing the neutral-input cadence correction.
If still blocked, collect truekeys-run logs and inspect the first pad-writer
frame step and keyboard table; labels alone do not demonstrate controls work.
Preserve the original TrueKeys implementations rather than adding a second
keyboard-to-pad mapping as a workaround.

Use BUILD.cmd -Jobs 6 for release and packaging. Requires Rust, .NET 10, VS C++,
CMake and Python/Pillow. Source includes compressed authored glyphs restored
by prepare-truekeys.py. No game binaries are necessary to compile.

No rendering changes were made. Keep exactly six shader-warming workers.

Final checks: corrected release built; launcher selftest ALL PASS; trainer 1/1;
Classy input 36 passed / 1 ignored; TrueKeys 49+23 passed; policy 1754 files OK.
Flat ZIP inspection, hashes and two installs with preservation passed. No
manual Space retest yet. Launcher opened with isolated test profile, game closed.
See SOURCE-PROVENANCE.json and TRUEKEYS-VERIFICATION.md.

## Follow-up startup control handoff
The user confirmed the first cadence-only fix did NOT work. Do not call it fixed.
Replaced reliance on the dormant game pad-writer step with an explicit GameInput
handoff and host keyboard snapshot. Both latest/history reads are covered;
callbacks run outside the HLE reading lock, on the calling title thread.
New DLL export truekeys_classy_frame is required. The first live step logs
"FRAME Classy input handoff running (keyboard snapshot received)".
Tests: 36 Classy input passed /1 ignored; 73 TrueKeys tests passed, including
host Space press/release and reading-callback coverage. User will test gameplay.
Preserve renderer, original installs and saves; do not control the user's PC.

## Successful Space test / memory blocker
Space acceptance verified in-game with Mouse1 acceptance temporarily disabled:
held Space -> original key:Enter alias -> FRONTEND_ACCEPT -> loading screen.
Corrected external diagnostic harness OPHANIM_* names to CLASSY_*. Shipping
launcher already used the correct names. The live-input test API accepts Space.
Mouse1 binding restored. World loads twice crossed the 1.5 GiB physical-RAM
threshold (last 945 MiB), so further gameplay testing STOPPED. Do not repeat
memory-exhausting launches without additional headroom or a separately justified
memory fix. Full world controls, physical pad and DLSS combinations unverified.
User requested release filename and metadata 1.0.1; original 1.0.2 files retained.

Final 1.0.1 packaging: launcher file version 1.0.1.0; selftest ALL PASS; trainer
CTest passed; policy 1754 files OK. Fresh extraction and two installs passed,
including preservation of edited bindings. No push or remote modifications.
