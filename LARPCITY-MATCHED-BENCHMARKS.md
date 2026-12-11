> Historical development evidence from the listed commits. These results do not certify the Classy 2.0.0 trainer compatibility preview.

# Classy / Ignition matched gameplay — December 11, 2026

This compares Classy's native launcher running LarpCity with standalone Ignition
running the same LarpCity executable. It does **not** compare the original
Classy renderer with LarpCity, or demonstrate higher-quality/outdoor parity.

| Launcher state | Application FPS | CPU preparation ms/frame | Median report-window P99 ms | Worst report-window P99 ms |
|---|---:|---:|---:|---:|
| Classy visible behind the game (A2) | 27.1 | 6.47 | 74.6 | 120.9 |
| Standalone Ignition (B2) | 34.1 | 5.43 | 47.9 | 55.4 |
| Classy minimized during gameplay (A3) | 33.3 | 5.29 | 49.3 | 57.0 |

The visible-Classy run was 20.6% below Ignition. The minimized diagnostic was
2.3% below Ignition, and 23.0% above the preceding visible-Classy run. This
associates launcher/window activity with the penalty; it does not independently
isolate compositor work, window focus, thermal state and run order. There was
no repeated reverse-order cohort or statistical significance calculation.

The new launcher minimizes after the native game window appears, keeping its
Liquid Glass/compositor surfaces out of gameplay, and restores its previous
window state when the game exits. Renderer code, graphics settings and FG
multipliers are unchanged. The recovery numbers above came from manual
minimization of the preceding launcher build. The new automatic behavior was
separately verified in a live lifecycle check: window minimized, game closed
normally with exit 0, launcher restored without an activation/restore command.
Do not represent that smoke check as another full performance capture.

## Conditions and counter semantics

- i7-14700F, RTX 4060 8 GB, 32 GB RAM, Windows.
- LarpCity 1.3.0 f2d29fea48a920b608c2e750d25ebfe06e0288c2. Installed
  executable SHA256 B062B686D7D050BA6AC6AA9E18E66EA327A14CC7D04946E887CDE2DF8E061D14.
- Same restored copied indoor save, Series S, imported Low preset, 1280x720
  output, DLSS Performance K; runtime confirms 640x368 DLSS input.
- Native DLSS 2x feature creation confirmed (`generated_each=1`). Generated
  and displayed FPS were **not measured**, and were never multiplied into FPS.
  No FG-off retention result exists for this comparison.
- Same options/settings/controls/core hashes and normalized launch header.
  Ignition changed none of the executable/DLL/ASI files checked before launch.
- Same compatible runtime cache folder, existing warm cache, no compilation
  during captures. The specifically requested Larp reference configuration
  retained 12 warm workers and eight command-recording threads. Original Classy
  remains at six shader workers; release compilation used at most six jobs.
- Identical native scripted controller route, including small balanced camera
  sweeps, prevents uncontrolled idle-camera changes. This is benchmark-only;
  normal keyboard/mouse configuration was restored afterward. No original
  installations, original/downloaded saves or game files were edited.
- Captures cover process age approximately 110–160 seconds, after world load.
  Complete native report windows inside that interval provide approximately
  45.7–45.8 seconds per case, nine windows each. FPS is total application frames
  divided by their durations, reconstructed from the rounded native reports.
  Windows with fewer than 500 draws are rejected, and the world was visually
  verified. Startup, account picker and intro-video FPS are excluded.
- P99 values belong to individual approximately five-second native application-
  present windows. Their median/worst are reported above. They are **not**
  capture-wide P99, 1% lows or display-present latency.
- Earlier A1/B1 probes had mismatched input/idle-camera behavior and were
  excluded from this controlled comparison. Their raw evidence remains local.

## Memory and limits

Mean game-process working sets over the matched intervals were approximately
10,604 MiB (visible Classy), 9,743 MiB (Ignition) and 9,854 MiB (minimized
Classy). These are working sets, not private commit or total system RAM.
Minimized Classy was about 112 MiB above Ignition in this pair. The lower working
set relative to A2 is observed; it is not proof of an allocation/leak fix.

Reported dedicated GPU usage averaged about 5073, 5125 and 5123 MB respectively.
All controlled captures retained more than 6 GiB available physical RAM. Guards
eventually ended bounded test runs for duration; there were no critical-memory
stops after the user freed applications. No unrelated applications were closed.
An active screen-sharing overlay/background activity was observed and left
untouched, and is a potential source of timing variation.

The scene is indoors, at the reference's low graphics settings. This does not
establish sustained outdoor driving FPS, improved graphical quality, AMD
performance, physical-controller compatibility, or an exact no-overhead guarantee.
The installed FrameView PresentMon had not produced a valid capture; native
application-present reports were used without changing privileges or settings.

Full sanitized metrics and individual windows:
`docs/classy-ignition-matched-20261211.json`.
Analysis: `scripts/analyze-native-larp.py`; periodic memory/title samples:
`scripts/measure-larp-session.ps1`; native route:
`scripts/larp-matched-indoor.txt`. The analyzer checks menu rejection and
partial-window exclusion, and never fabricates generated FPS or a global P99.

Verification: release launcher compilation, 335 config/help checks, original
Classy selftests, analyzer selftests and repository asset policy passed. Existing
three unrelated C# warnings remain. No engine rebuild was needed. No push,
publication, PR changes, system-setting changes or original-install modification.
