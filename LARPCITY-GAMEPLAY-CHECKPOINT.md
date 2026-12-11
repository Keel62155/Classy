# Native launcher / input verification

The account-picker automation blocker is resolved for test runs using LarpCity's
existing `LARP_INPUT_SCRIPT` facility and 600 ms A-button presses. Its script
runs inside the input poller and does not depend on a short OS key injection
landing between polls. No input or renderer binary was patched. The successful
test visibly reached the indoor gameplay save. This is not proof that physical
keyboard/controller combinations have all been tested.

Use scripts/larp-account-picker-test.txt only in an opt-in benchmark profile.
Do not enable it for normal players: it exposes a connected virtual pad and
sends actual confirm presses. The temporary extra-env.txt was removed from the
playable profile after testing. Original installations and downloaded saves
were never changed; copied test saves and their replacements were backed up.

Classy now supplies LARP_LOG=info by default, with explicit overrides still
applied last. Previously the development shell's RUST_LOG=warn silently hid
the runtime's normal frame reports. This restores the native diagnostic level,
not verbose per-draw tracing.

## Measured evidence, not a completed A/B benchmark

Runtime: original installed LarpCity 1.3.0 f2d29fea48a9. Series S, 1280x720
output, DLSS Performance model K, actual 640x368 DLSS input, native DLSS 2x
feature created (generated_each=1). Reference low graphics and 12 Larp warm
workers were preserved. Classy shader workers remain exactly six; compilation
was at most six jobs. No quality or shader translations changed.

The first gameplay-only periodic capture averaged 29.07 title FPS over 42
samples / 60.6 seconds. Its 12–38 FPS sample range is not a 1% low or frame-event
percentile. Those samples are a preliminary observation, not a controlled A/B.

The next run's normal runtime log, classy-larp-20261211-082821.log, has seven
gameplay report windows from 13:29:27.300887Z to 13:30:03.177106Z. They cover
972 title-frame intervals over approximately 35.88 seconds (~27.1 title FPS),
including initial world streaming. The final four windows cover 609 intervals
over 20.50 seconds (~29.7 title FPS). These are application/title frames,
not generated or displayed frames. The per-window FPS values were
22.3, 23.8, 24.7, 32.4, 27.7, 27.6 and 31.2.

Per-window P99 application-present intervals were 97.6, 117.2, 240.2, 48.8,
107.3, 109.9 and 76.5 ms. These are separate ~5-second windows; they cannot
be combined into a true capture-wide P99 without raw intervals. All seven
reports had zero missing-pipeline draws and zero dropped indirect executions.
CPU preparation was 5.2–11.7 ms/frame, reported copybacks 0.1 ms/frame. The
reported card-busy estimate was 69–90%; submission waiting is not a GPU-pass
timestamp. Generated/displayed FPS and FG-off retention were not measured.

The memory guard stopped this run below 1.5 GiB available physical RAM. Further
gameplay was paused, not silently rerun under pressure. The standalone matched
run, long-route pacing and higher-quality sweep are unfinished. Do not claim
Classy/Ignition parity, an optimization gain, or sustained outdoor performance.
PresentMon in the installed FrameView SDK did not produce a valid capture;
native application-present logs were used instead. No privileges or system
settings were changed to work around the capture failure.

## Launcher verification

The shared setting row now has keyboard-accessible info controls, descriptions
on hover and click, Escape dismissal, and explicit screen-reader labels.
All 103 Larp fields have contextual help; unverified settings and known no-op
keys retain honest upstream caveats. Both hover and click use the same rounded
dark translucent surface, gradient edge and Classy typography. Inline technical
details were moved into help. Advanced picture/input/file editors collapse by
default. DLSS/FSR/NVIDIA/HDR and related acronyms are formatted only for display;
serialized enum tokens and exact presets remain unchanged.

Release launcher build passed; 335 config/help checks and the original Classy
selftests passed. Click-popup display and Escape dismissal were inspected in
the actual launcher. Asset policy passed after the changes. Existing three
unrelated compiler warnings remain. No new claim of an engine build or a
completed gameplay benchmark is made.
