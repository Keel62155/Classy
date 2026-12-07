# Texture staging time: measured on an RTX 4060

The pass that uploads textures the title picks by index runs on the thread that records the
frame. `VICTORY_TEXTURE_STAGE_MS` bounds each run of it, and `VICTORY_TEXSPK_PASS_MS` bounds a
frame's runs together. The play script used 32 ms a run with no frame budget and catch-up
off. Whiplash's launcher uses 16 ms a run, 8 ms a frame and catch-up on (three times both while
1,024 slots or more wait).

## Method

- **Setup:** RTX 4060 8 GB (DXGI budget about 6.0 GB), Series S profile, DLSS Performance, frame
  generation off, the six effect switches on, the same save every run, shader cache warm.
- **Route:** each run starts the game, enters the world (about 60 s), stands for 30 s, then
  walks a fixed loop four times (W, D, W, A, S, W, D, S), 330 s in all. Figures count from
  20 s after the world appears.
- **Order:** rounds 1 and 2 ran every case, the second round in reverse order. Round 3 repeated
  the three leading cases.
- **Scene load:** it varied from 2,200 to 6,000 draws a frame between runs (the world isn't the
  same at every start), so average FPS follows the scene more than the setting.
- **Load-free measures:** each second's p99 against its own median, and the share of seconds
  with a frame over 2.5 times their median.

## Results (means of the runs)

| Case | Runs | FPS | 1% low (s) | p99 ms | Frames > 100 ms | p99 / median | Spiky seconds | Draws | Textures late (frames, mean / max) |
|---|---|---|---|---|---|---|---|---|---|
| 8 ms a run | 2 | 19.9 | 15.5 | 96.5 | 126 | 1.92 | 8.8 % | 4,104 | 1.20 / 458 |
| 16 ms a run | 2 | 17.0 | 12.0 | 106.8 | 170 | 1.85 | 7.9 % | 4,954 | 2.17 / 526 |
| 32 ms a run (old default) | 3 | 19.7 | 14.3 | 102.0 | 155 | 2.01 | 9.9 % | 2,877 | 1.74 / 443 |
| 64 ms a run | 2 | 18.5 | 10.5 | 102.4 | 161 | 1.87 | 6.9 % | 4,461 | 1.12 / 302 |
| 250 ms a run (legacy) | 2 | 16.3 | 13.0 | 109.4 | 195 | 1.78 | 4.2 % | 5,380 | **4.88 / 725** |
| Adaptive (`auto`) | 3 | 17.6 | 10.7 | 108.8 | 188 | 1.93 | 10.3 % | 4,428 | **1.08 / 218** |
| **16 ms, 8 a frame, catch-up (Whiplash)** | 3 | **20.6** | 14.3 | **88.4** | **89** | 1.86 | 6.4 % | 3,978 | 1.70 / 611 |

## Reading

- **Whiplash's combination is the new default.** It had the lowest p99, the fewest frames over
  100 ms and the most frames a second, at a heavier average scene than the old default (3,978
  draws against 2,877).
- **250 ms delays textures.** One long run per pass leaves the queue behind: textures came up
  to 987 frames after they were due, which shows as late or missing textures.
- **Adaptive brings textures soonest but paces worst.** It spent most of its time at its 8 ms
  floor, and its longest frames (763 and 937 ms) were the worst of all. It stays in the menu as
  an option.
- **Stability:** no crash or stall in any of the 21 runs. The VRAM median stayed between 6,055
  and 6,190 MB against about a 6,000 MB budget in every case.
- **Caveat:** the differences are of a size the scene's own variance can produce. The ranking is
  from three runs of the leading cases, not a controlled scene.

## The switches now

The play script sets `VICTORY_TEXTURE_STAGE_MS=16`, `VICTORY_TEXSPK_PASS_MS=8` and
`VICTORY_TEXTURE_CATCHUP=1`. The F1 menu's "Texture streaming time" offers:
- 16 ms, 8 a frame (the default)
- Adaptive
- 8, 32 and 64 ms
- 250 ms (legacy)

Any value but 16 runs without the frame budget, so it does what it says.
