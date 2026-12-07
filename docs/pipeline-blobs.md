# Disk-backed driver pipelines

Adapted from gamingwithhomie/larp commit
`84f8870567ffd35786fa5c2be8229faf91a6f771`, GPL-3.0-or-later.
See CREDITS.md and the source file header. No new dependency.

`VICTORY_PIPELINE_BLOBS=1` selects individual `GetCachedBlob` entries under
the pipeline cache's `blobs/xx/hash` tree. Unset or 0 preserves the existing
D3D12 pipeline library. Its old file is retained and not loaded in blob mode.
Translated shaders and their cache fingerprint are unchanged. Driver/adapter
mismatches and damaged files cause a clean creation followed by replacement.
The first blob run may compile PSOs again from the already translated shaders.

`VICTORY_PIPELINE_RECLAIM=1` additionally allows prewarmed graphics PSOs with
no draw request to be released after their blob is available. A later draw
recreates the PSO from the blob. Compute, scene inputs and requested PSOs stay
resident. This is not runtime eviction of a PSO used by in-flight commands.
It requires blob mode and stays disabled by default until measured.

One below-normal-priority writer handles atomic per-entry writes. Pending
blobs are bounded to 64 MiB/256 jobs and immediately reusable; when full,
caching is skipped and the graphics PSO is retained. File reads are bounded.
Queue locks do not cover disk I/O. Metadata keeps the runtime's existing early,
slow and refused lists and creation book. A timed flush runs on normal exit.
A forced exit can lose queued entries, causing recompilation, not lost saves.

The log records created/reloaded/released PSOs, queue bytes, disk read/write
times, driver creation times, bad files and driver refusals. Those counters
do not substitute for whole-run RAM, frame pacing and gameplay measurements.

Testing order: same binary and settings, six workers, FG off; (A) both off,
(B) blobs only, (C) blobs plus reclamation. Populate the new blob cache first.
Match save, camera/route, DLSS SR, output/internal sizes and effect settings.
Do not present cold compilation time as steady-state FPS. Report process
private commit and working set, VRAM, average real FPS, P99 and startup time.
Stop game runs if physical free RAM or commit headroom reaches the guard.

Windows/D3D12 is the first validation target. LARP's Proton-specific host
partitioning and VKD3D cache configuration have not been ported or validated.
No driver or operating-system settings are changed by these switches.
