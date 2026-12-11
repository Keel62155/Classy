> Historical development evidence from the listed commits. These results do not certify the Classy 2.0.0 trainer compatibility preview.

# Classy / LarpCity 1.3.0 architecture audit

## Baseline and scope

Classy 2.0.0 TrueKeys source is preserved from ce7b2ef plus its existing integration changes; an independent local baseline snapshot is d760b04. Development is on codex/larpcity-1.3.0-performance in a separate Git worktree. Original checkouts, active installs and settings are unchanged. The trainer 2.2.0 preview is preserved separately and must be copied into the eventual test install, never replaced by the old bundled trainer.

Donor is the exact public larpcity/larp revision f2d29fea48a920b608c2e750d25ebfe06e0288c2 (LarpCity 1.3.0), not the earlier gamingwithhomie/larp 84f8870 reference. Both projects declare GPL-3.0-or-later. Reused implementation fragments carry file/commit attribution; preserve existing third-party notices. No proprietary game assets or LarpCity runtime DLLs are being copied into Classy's source. No new third-party dependency for the first ports.

## What the tested statistics mean

LarpCity host.rs Meter::frame is called once after dlssfg::present returns or after its normal/Streamline present. Generated presents are not separately counted here: the gameplay headline is title-frame cadence while FG is active. Actual displayed/generated cadence must be measured separately; do not double FPS and call that measured output.

The preparing figure is accumulated compatibility-layer submission preparation divided by counted title frames. It is not complete game CPU frame time. The line labelled ms on the GPU reads SUBMISSION_US[1], CPU time spent waiting for submissions; it is NOT a GPU timestamp measuring rendering. Near-zero values indicate overlap/little blocking there, not zero GPU rendering cost. Copy/back figures cover their particular instrumentation paths; deferred heap feed and all driver overhead must be audited before claiming no transfers.

shadow::log_memory prints host::private_resident: on this Windows version, private working-set bytes, not private committed bytes. Classy's caption uses private commit. Thus 9021 MB vs a Classy 20 GB caption is not a like-for-like RAM comparison. Collect both commit and private working set in the same capture.

The tested log confirms output 1280x720, actual DLSS render 640x368, preset K, and one generated frame per real frame. It records two mip levels dropped and many low lighting/shadow/reflection/water/streaming options. The supplied video also shows these launcher selections. Classy's current user profile uses a different output size. None of these lower quality settings is imported into the new performance port. Keep all graphics, resolution, save, route, cache warmth and FG conditions matched before attributing gains.

## Implementation comparison

| Topic | Classy baseline | LarpCity 1.3.0 / action |
|---|---|---|
| Heap event hooks and binding | Existing earlier LARP port: title announcements, runtime heap location, shadow and bind modes, default off | Preserve; newer donor changes also require its title-hook and submission architecture. Do not enable bind globally from a setting name alone. |
| CPU-written vs shader-written heap bytes | Own-range exclusion and title layout contract already present | Donor documentation mentions heaps 4/5, but actual f2d29fea hook contract still has cards=[4]. Do not blindly exclude all heap 5: CPU instance-list writes are explicitly announced there. |
| Heap announcement range splitting | Allocating vector on each announcement | Port donor stack-first OutsidePieces with Classy's address/length convention, overflow clipping, spill fallback and equivalence tests. |
| Staging allocation lock | Feed allocation/copy queue work can occur while FEED is held | Donor Staging::cut/Want::make allocates outside the lock, then revalidates under it. Still to adapt; Classy's scatter path also cuts upload tables under this lock, so a superficial mutex removal is unsafe. |
| Indirect ordering | Bound feed already has batch-clamp path; VICTORY_HEAP_FEED_ORDER opts into old per-execution ordering | Existing source documents about 1400–1560 executions / ~7 ms from that old path. Preserve batching; do not blindly restore the old experimental default. Compare newer donor synchronization barriers before broad heap binding. |
| GPU_UPLOAD | Capability-gated GPU-upload paths exist in host/shadow/ownership | Already implemented; not duplicated. Heap-feed upload staging remains a separate path. |
| Fast heap tables | Per-list first-use guard happens after descriptor/host heap resolution | Port donor early recording+heaps cache for buffer tables; add recording identity and explicit rebinding/reset invalidation. Opt-in VICTORY_FAST_HEAP_TABLES=1 pending gameplay A/B. |
| Command list/allocator reuse | Pools, fresh-open lists, lazy preludes and allocator trimming already exist | Donor has a newer release/open/dirty lifecycle. Do not transplant recycle alone without that lifecycle. |
| Untouched-list skipping | HostList::untouched exists | Donor additionally distinguishes title lists, deferred steps, release status, internal GPU commands and PIX. Missing complete guard/lifecycle; not safe to skip based solely on untouched(). |
| Upload coalescing | Heap feed adjacent-copy merge and copy queue already exist | Donor copy planner/CopyRef differs; not a missing one-line switch. |
| COM reclamation | Existing retirement fence/lag gate; all drops on completion path | Add opt-in bounded worker for completed ID3D12Resource buffers only. Preserve lag/fence gate, synchronously run arbitrary completion actions, inline fallback on pressure. Textures remain inline until accurate allocation accounting is available. |
| Descriptor mirrors | Existing mirror cache and batched write synchronization | Donor opt_view_mirror needs comparison of lifetime/generation rules, not another duplicate cache. |
| Eight recording workers | Not found as an equivalent title-hook integration in Classy | Donor apps/larp/subrender changes thread creation and many setters for the known build. Requires validated complete hook contract; compiler/shader workers remain six. |
| P-core placement | Inspect existing HLE scheduling before replacement | Donor separates title/frame workers from compiler/storage/background workers. No Windows settings or global affinity changes made. |
| Individual PSO blobs | Already ported from 84f8870; opt-in, checksum/size validation, bounded 64 MiB writer | Do not duplicate. Native per-adapter/driver/PIX disk scoping must be strengthened before broadly enabling this older port. Existing files are preserved. |
| Pipeline reclamation | Existing opt-in VICTORY_PIPELINE_RECLAIM | Preserve until correctness/residency A/B; do not drop required lighting producers to reduce RAM. |
| Warm manifest | No equivalent donor manifest found in Classy | Missing: donor skips shader translation and host description before learning blob names. Must key executable, translator/settings, replacements, driver/runtime and static sampler layout, and verify blob presence. |
| Drawn-pipeline residency | Existing eager/early pipeline creation book is not donor's resident drawn set | Missing full donor selective retention/prewarm policy. Tested 1500 is a retained set, not the number of title PSO descriptions allocated. |

## Initial ports and verification

Heap splitting, fast-table cache and completed-buffer release worker are implemented. Initial GPU test suite: 754 passed, 52 ignored, zero failures. Ignored tests requiring special hardware/runtime switches are not counted as verified. Reaper bounds: 64 MiB accounted buffer bytes, eight queued batches, up to 64 objects per batch; queue/worker failure falls back inline. Only objects already past the original retirement gate may enter it. Textures and arbitrary completion actions are not moved to a background thread. Both runtime optimizations are opt-in and off by default. Heap splitting changes storage only and does not enable heap feed.

A release synthetic heap-announcement benchmark is running. It is not gameplay FPS evidence. No gameplay benchmark or visual-correctness claim yet. Existing memory-related stop conditions remain; do not launch gameplay without sufficient headroom and matched conditions. Keep exactly six shader warm-up workers and no more than six compile jobs. Original Liquid Glass UI, TrueKeys, renderer quality defaults, native FG/MFG and trainer behavior remain unchanged.

## Next work

1. Finish release build, Clippy/format/policy checks and isolated A/B test launchers.
2. Adapt native Windows pipeline blob scoping from donor before enabling persistent blobs; preserve legacy caches on disk.
3. Port complete identity-checked warm manifest and selective drawn-pipeline residency with fake-driver/cache-corruption tests.
4. Adapt two-phase heap staging and matching title events/submission ordering, including scatter integration. Validate shader-written coherency first.
5. Complete list reuse/skipping, descriptor mirrors and eight-thread contract only after dependencies are verified.
6. Matched FG-off and FG-on manual/hardware tests: same render/output resolution, quality, save, route and cache state. Capture real/display cadence, average and P99, preparation, CPU waits, commit/private resident RAM, dedicated/shared VRAM, transfer bytes and dropped work. Never claim FPS/RAM improvements from microbenchmarks or unmatched logs.

## Additional pipeline milestone

Native Windows blob directories now use the donor's persistent adapter-instance/driver/PIX identity. Legacy unscoped files remain untouched; an unknown native identity disables disk reuse. The existing Wine path is unchanged and not newly validated. The only dependency adjustment enables Devices::Display on the already-used windows crate.

Added an opt-in VICTORY_WARM_MANIFEST=1 path (also requires VICTORY_PIPELINE_BLOBS=1 and VICTORY_PIPELINE_RECLAIM=1). It records title-key to blob-name mappings through the existing writer, checks blob presence before skipping warm-only work, and leaves first use and initialization producers on the normal path, including the existing first-use race handling. Identity conservatively includes executable hash, all relevant VICTORY environment values, runtime DLL metadata, native cache scope and static sampler list. A sampler-generation change or failed sampler persistence disables manifest use for the run. The manifest is capped at 200,000 records, reads are bounded, torn records are ignored and writes are atomic and off the rendering path. An uncached sampler can require an additional warm run before the manifest settles. This does not claim LarpCity's exact startup counts or its full selective-residency policy.

Four codec/decision/atomic-write tests passed. The parallel broad GPU suite exposed an unrelated existing watch-test race; the failed watch case passed in isolation. Full workspace tests subsequently passed with test threads serialized, including the asset-policy test. Workspace all-target/all-feature Clippy passed with warnings denied. A pre-existing process-global TrueKeys fixture was isolated into a child test process; production input behavior is unchanged.

Single release microbenchmark: two million range announcements, old allocating implementation 80.406 ms, stack-first implementation 36.991 ms (2.17x for that helper only). No measured gameplay FPS, frame-time or memory savings are claimed.

The separate test installation has cloned settings, saves/data and compatible Classy cache files, the unchanged Classy 2.0.0 desktop UI, current TrueKeys adapter and trainer 2.2.0 preview2. It does not reuse LarpCity shader caches or graphics defaults. Use the A/B script's Original, Control, HeapTables, Reaper, CpuCombined and PipelineManifest modes. FG defaults off for comparison; DLSS2x can be selected separately. Output/internal resolution and quality remain the user's Classy settings. Each mode has its own editable config; keep them identical for fair comparisons.

Still pending: full two-phase heap staging/announcements/coherency port, current donor command-list lifecycle/skipping, descriptor mirroring differences, eight title recording threads and complete selective pipeline retention. These require their dependencies and hardware validation; none is silently enabled or claimed finished.
