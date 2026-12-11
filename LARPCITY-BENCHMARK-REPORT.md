> Historical development evidence from the listed commits. These results do not certify the Classy 2.0.0 trainer compatibility preview.

# Classy 2.0.0 LarpCity integration checkpoint

## Results and limits

No matched gameplay FPS or memory improvement has been established. Autonomous testing was attempted, but the Windows desktop was locked before pressing Play. No game was launched, no unrelated application was closed and no system settings were changed. The test launcher was already open. Do not report the supplied LarpCity 21.5–26.4 FPS as a Classy gain: graphics and resolution differ.

The announcement helper's release microbenchmark improved from 80.406 to 36.991 ms over two million announcements (2.17x). This measures range splitting only, with no claim of real FPS or RAM reduction. New fast heap tables, completed-buffer release worker and warm manifest remain disabled by default. No new optimized quality preset is claimed validated.

Release compilation passed with six jobs. Workspace serialized tests passed (GPU 761 passed / 52 ignored; HLE 218 passed / 5 ignored). Workspace all-target/all-feature Clippy passed with warnings denied. The final manifest dirty-save change separately passed four manifest tests and GPU Clippy. A pre-existing parallel watch fixture failed once and passed alone; serialized success does not establish that parallel-test flakiness is fixed. Hardware-dependent ignored tests remain untested.

## Matched capture protocol

1. Use the separate installation and its own copied profile. Close only its game/launcher before switching modes. Original retains the unchanged runtime; Control uses the candidate with new switches off. HeapTables, Reaper and CpuCombined isolate the opt-in CPU changes. PipelineManifest additionally requires blobs and reclamation and is a startup/cache experiment.
2. Keep output/internal resolution, all effects, DLSS SR, console profile, save, route, camera, trainer state and cache warmth identical. Do not copy LarpCity's low settings. Warm shaders with exactly six workers. Collect an ABBA order with a warm-up excluded and at least 60 seconds per gameplay capture; extend only with safe memory headroom.
3. Run `scripts/guard-classy-runtime.ps1` before starting the exact test runtime. It stops only that runtime below 1536 MiB physical or 2048 MiB commit headroom, or after the bounded duration. A pressure-truncated run is invalid for performance claims. `sample-classy-runtime.ps1` records health/commit/private working set and title-caption samples; its one-second readings do not establish P99 or 1% lows.
4. Capture per-frame application/title intervals separately from generated/displayed intervals using an available profiler. Do not trust a generic PresentMon present column to mean real FPS with FG enabled. Confirm stream/process/frame-type semantics first. The existing legacy bench.ps1 labels the reciprocal P99 as a low statistic; use the new analyzer for the explicitly defined slowest-1% mean.
5. `python scripts/analyze-classy-benchmark.py capture.csv --column ApplicationFrameTime --cadence title --fg off --label Control --out control.json` requires an actual matching column. Use `--filter COLUMN=VALUE` to isolate application rows where the capture supports this. Do not label displayed intervals title intervals. The script computes average cadence, mean-slowest-1% low, P95 and P99 and reports excluded invalid values.
6. Compare FG off and native DLSS2x separately. Real-FPS retention is matched FG-on title FPS / FG-off title FPS. Measure generated/display cadence independently; do not infer it from a selected multiplier. No retention result exists for this checkpoint.

## Remaining work

The main sustained-performance heap staging/submission, eight-recording-thread hook contract, descriptor lifecycle and selective pipeline residency ports remain incomplete. DirectStorage and further FG changes have not been implemented. See LARPCITY-1.3.0-AUDIT.md. These are distinct from completed cache/helper ports and must not be advertised as shipped architectural gains. Gameplay/visual checks are blocked until an unlocked desktop is available.

Public checkpoint packages use the public-catalog trainer preview2. The separate personal installation retains the user's full trainer and private profile. Optional catalogs with unconfirmed redistribution rights, saves, settings, logs, cache blobs and game files are excluded from exports. GPL, TrueKeys, trainer and third-party notices are retained.
