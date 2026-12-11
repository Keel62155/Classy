//! Host pipelines are made by workers, not by the title thread that first
//! records a draw with them. Translating a shader and the host driver's
//! compile take from milliseconds to seconds each (structurisation of the
//! biggest compute programs ~0.4 s, some driver compiles 3.4 s), and
//! the title's first world frame wants over 1,200 new pipelines: made
//! on its recording threads, that frame took more than 30 s and the
//! title's GPU watchdog ended the run (decision 0007, "Pipelines made off
//! the title's threads").
//!
//! A first use queues the pipeline and waits for it within a budget per
//! frame, so the cheap ones (menus, one-off passes such as a colour-grading
//! bake) are there at once as before; past the budget a draw or dispatch
//! whose pipeline is not ready is dropped, as an untranslated one is.
//!
//! The default budget is half a second per title frame. A pass the title
//! runs only once and whose pipeline takes longer is lost. Passes over the
//! screen (no vertex input, no depth) have workers and a longer budget of
//! their own ([`screen_budget`]): the title fills its lighting tables with
//! such draws once, at the world's first frame, and behind a world's worth of
//! pipelines they were dropped; that run had no lamps and no diffuse light to
//! its end (run textures-d2, the first after a new translation; Belobug
//! 18e57db8 found the same).
//! Persistent initialization producers are started at creation and finished
//! before their first dispatch, outside that frame budget: a missed head
//! blendshape mapping leaves subsequent head skinning without its inputs.

use std::collections::VecDeque;
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::sync::atomic::{AtomicBool, AtomicU8, AtomicU64, Ordering};
use std::sync::{Arc, Condvar, Mutex, OnceLock};
use std::time::{Duration, Instant};

use super::Shader;
use super::host::{GraphicsState, HostPipeline};

/// What a host pipeline is made from, and the host pipeline once made.
pub(crate) struct Pending {
    shaders: Vec<Arc<Shader>>,
    pub(crate) graphics: Option<Box<GraphicsState>>,
    queue_state: AtomicU8,
    /// Taken by a worker from [`Queue::slow`].
    was_slow: AtomicBool,
    made: OnceLock<Option<HostPipeline>>,
    /// A thread is making it ([`Pending::make_with`]); others wait for `made`
    /// or `failed` instead of making it too.
    building: AtomicBool,
    /// Its making ended the thread making it twice ([`reap`], [`rescue`]):
    /// `made` is then never set, and no one waits for it.
    failed: AtomicBool,
    /// Made again on a thread with [`RESCUE_STACK`] after its worker ended ([`rescue`]).
    rescued: AtomicBool,
    /// When its making began ([`Pending::make`]), for [`wait`].
    began: OnceLock<Instant>,
    /// What identifies it across runs (shader containers and state), and
    /// whether a draw or dispatch has requested it yet.
    key: String,
    used: AtomicBool,
    warmed: AtomicBool,
    /// Report the first request that outlived its frame's compile budget.
    reported_pending: AtomicBool,
    /// Distinguishes work created during loading from first-use creation.
    created_at: Instant,
    /// A pass over the screen ([`GraphicsState::screen_pass`]) or a confirmed
    /// opening-scene / bake producer that must never sit behind cold RT shaders.
    screen: bool,
    /// Confirmed first-scene / bake producer prepared early even on a cold cache.
    scene_input: bool,
    /// One-time data initialization must finish before its first dispatch.
    required_initialization: bool,
    /// Why this pipeline is intentionally skipped (e.g. RT resolve without BVH).
    left_out: Option<&'static str>,
    /// When a draw or dispatch first asked for it ([`stamp`]; 0: none has),
    /// and when it was put on [`Queue::requested`] (0: it was not). Both for
    /// [`skip_wait`].
    asked_ms: AtomicU64,
    queued_ms: AtomicU64,
    /// The frame a draw first waited for it, plus one; 0: never waited
    /// ([`wait_again_budget`]).
    first_wait: AtomicU64,
    /// The last title frame a draw asked for it and found it not made
    /// ([`newest`]).
    asked_frame: AtomicU64,
}

fn named(shaders: &[Arc<Shader>], name: &[u8]) -> bool {
    shaders
        .iter()
        .any(|s| s.stage == "compute" && s.container.windows(name.len()).any(|w| w == name))
}

/// This producer writes head mappings retained for the run. Losing its first
/// dispatch leaves later skinning reading uninitialized data even after the
/// compiler queue has drained.
fn required_initialization(shaders: &[Arc<Shader>]) -> bool {
    named(shaders, b"CS_ComputeBlendshapeMappings")
}

/// Compute shader classes that only feed or walk ray-tracing structures and
/// produce unused work when the structure builder is off and every ray misses.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum DeadRtKind {
    /// `CSComputeSkinning*`: poses animated meshes solely for BVH input.
    /// Non-RT skinning (`CS_PedStandardSkinning*`, `CS_PosOnlyLodSkinning*`,
    /// `computeclothSkinning`) uses different names and never matches.
    Skin,
    /// `CSGenerateHairVB`: generates hair geometry for BVH input.
    Hair,
    /// `CS_ScreenProbes_TraceRays*_BVH*`: traces screen probes against BVH
    /// (voxel and fallback forms do not walk BVH and must keep running).
    ProbeTraceBvh,
    /// `CS_RaytraceVBuffer*` (non-Voxels, non-Fallback): traces reflections
    /// against BVH.
    RaytraceVBuffer,
    /// `CS_Primary_GatherCopy`: primary probe gather/copy (opt-in skip via
    /// `VICTORY_RT_SKIP_GATHER_COPY=1`).
    PrimaryGatherCopy,
}

fn dead_rt_kind(container: &[u8]) -> Option<DeadRtKind> {
    let has = |needle: &[u8]| container.windows(needle.len()).any(|w| w == needle);
    if has(b"CSComputeSkinning") {
        Some(DeadRtKind::Skin)
    } else if has(b"CSGenerateHairVB") {
        Some(DeadRtKind::Hair)
    } else if has(b"CS_ScreenProbes_TraceRays")
        && has(b"_BVH")
        && !has(b"Voxels")
        && !has(b"Fallback")
    {
        Some(DeadRtKind::ProbeTraceBvh)
    } else if has(b"CS_RaytraceVBuffer") && !has(b"Voxels") && !has(b"Fallback") {
        Some(DeadRtKind::RaytraceVBuffer)
    } else if has(b"CS_Primary_GatherCopy") {
        Some(DeadRtKind::PrimaryGatherCopy)
    } else {
        None
    }
}

/// Configuration for opt-in skipping of ray-tracing compute passes while the
/// structure builder is off. Independently selectable from `VICTORY_BVH_NO_HIT`
/// so miss-only shaders and skipped producers can be A/B compared separately
/// against the same baseline; always off when `VICTORY_BVH_BUILDER=1`.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
struct DeadRtPolicy {
    skip_dead: bool,
    skip_gather_copy: bool,
}

impl DeadRtPolicy {
    fn from_env(
        builder_env: Option<&std::ffi::OsStr>,
        skip_dead_env: Option<&std::ffi::OsStr>,
        skip_gather_copy_env: Option<&std::ffi::OsStr>,
    ) -> Self {
        let builder_on = builder_env.is_some_and(|v| v == "1");
        let skip_dead = !builder_on && skip_dead_env.is_some_and(|v| v == "1");
        let skip_gather_copy = !builder_on && skip_gather_copy_env.is_some_and(|v| v == "1");
        Self {
            skip_dead,
            skip_gather_copy,
        }
    }

    fn current() -> Self {
        static POLICY: OnceLock<DeadRtPolicy> = OnceLock::new();
        *POLICY.get_or_init(|| {
            let policy = Self::from_env(
                std::env::var_os("VICTORY_BVH_BUILDER").as_deref(),
                std::env::var_os("VICTORY_RT_SKIP_DEAD").as_deref(),
                std::env::var_os("VICTORY_RT_SKIP_GATHER_COPY").as_deref(),
            );
            if policy.skip_dead || policy.skip_gather_copy {
                tracing::info!(
                    skip_dead = policy.skip_dead,
                    skip_gather_copy = policy.skip_gather_copy,
                    "opt-in ray-tracing compute pass skipping enabled while BVH builder is off"
                );
            }
            policy
        })
    }
}

fn dead_rt_left_out(shaders: &[Arc<Shader>], policy: DeadRtPolicy) -> Option<&'static str> {
    if !policy.skip_dead && !policy.skip_gather_copy {
        return None;
    }
    for shader in shaders {
        if shader.stage != "compute" {
            continue;
        }
        match dead_rt_kind(&shader.container) {
            Some(DeadRtKind::Skin) if policy.skip_dead => {
                return Some("ray-tracing skinning pass without BVH, left out");
            }
            Some(DeadRtKind::Hair) if policy.skip_dead => {
                return Some("ray-tracing hair geometry pass without BVH, left out");
            }
            Some(DeadRtKind::ProbeTraceBvh) if policy.skip_dead => {
                return Some("screen-probe BVH trace pass without BVH, left out");
            }
            Some(DeadRtKind::RaytraceVBuffer) if policy.skip_dead => {
                return Some("ray-tracing vbuffer pass without BVH, left out");
            }
            Some(DeadRtKind::PrimaryGatherCopy) if policy.skip_gather_copy => {
                return Some("primary probe gather-copy pass without BVH, left out");
            }
            _ => {}
        }
    }
    None
}

/// Shader hashes whose pipelines are left out in every build
/// (`VICTORY_LEAVE_OUT=<16 hex digits>[,..]`; `VICTORY_SKIP_PIPELINES` does
/// the same in diagnostics builds only). The decal heap's
/// `CS_DefragHeap_ComputeRelocations` (02384a60fda6f2d0), translatable for
/// 32-lane hosts through host waves that meet by spinning, took 11.85 ms of
/// the card a frame in the first gameplay area (timing run, 2026-11-26).
fn leave_out() -> &'static [String] {
    static HASHES: OnceLock<Vec<String>> = OnceLock::new();
    HASHES.get_or_init(|| {
        std::env::var("VICTORY_LEAVE_OUT")
            .unwrap_or_default()
            .split(',')
            .map(|h| h.trim().to_ascii_lowercase())
            .filter(|h| h.len() == 16 && h.bytes().all(|b| b.is_ascii_hexdigit()))
            .collect()
    })
}

/// The light in the water's volume, in tiles (`water_shading:CS_TransmissionVolumetrics_Tiled`
/// and `_Tiled_LocalLights`, GTA VI 1.0.2.1): programs of one 64-lane wave a group, which a
/// host of 32-lane waves gets in the wave-wide form only (`victory_shader::emit`, 4 and 7
/// branches taken wave-wide). In that form they leave whole tiles of open water dark, around
/// boats, along shores and under bridges, and take about 15 ms of the card a frame (RTX 5070,
/// runs r_water1 and r_water3 of 2026-11-26: 25 fps with them, 30 without, the blocks gone;
/// fxceless/victory-fork's README of 2026-11-27 names the same two programs and form). Left
/// out there, the water has no light of its own depth (darker, bluer) and no blocks.
/// foxhound 0.2.0-pre.3 fixed the blocks (64-lane programs on 32-lane waves:
/// `VICTORY_LOOPS_WAVE`, `VICTORY_LDS_FIRST_INIT`), so they run now unless
/// `VICTORY_WATER_LIGHT=0` (an empty value, an earlier version's saved OFF, runs them too).
const WATER_LIGHT: [&str; 2] = ["5dc3b25986622949", "6f225b641c5b0708"];

fn water_light_left_out(shaders: &[Arc<Shader>]) -> bool {
    static ASKED: OnceLock<bool> = OnceLock::new();
    *ASKED.get_or_init(|| std::env::var_os("VICTORY_WATER_LIGHT").is_some_and(|v| v == "0"))
        && victory_shader::emit::host_settings()[0] == 32
        && shaders
            .iter()
            .any(|s| WATER_LIGHT.contains(&s.hash.as_str()))
}

/// An effect the launcher can leave out for speed (`VICTORY_SKIP_<GROUP>=1`): its
/// switch, what it is, whether only drawing stages are matched (compute passes
/// that keep the effect's data are left running), and pieces of the names of
/// its shaders (`super::container_name`; the game's shader names, e.g.
/// `MS_VS_CascadeShadows_draw`). A pipeline with a matching shader is not made,
/// and its draws and dispatches are dropped before any of their translation,
/// descriptor or memory work (`crate::draw`, `host_pipeline`). Names from the
/// game's `shaders.rpf` (3,534 distinct, build 1794606036). Ported from a GPL-3.0
/// VIctory fork (CREDITS.md).
pub(crate) struct Skippable {
    pub switch: &'static str,
    pub what: &'static str,
    pub draws_only: bool,
    pub names: &'static [&'static str],
}

pub(crate) const SKIPPABLE: &[Skippable] = &[
    // The sun's cascades and local lights draw the scene again into shadow maps;
    // the screen passes that read them (`PS_ShadowRender_*`) stay, so the maps
    // read as empty: no shadows.
    Skippable {
        switch: "VICTORY_SKIP_SHADOWS",
        what: "shadow casters (sun cascades, cables, impostors)",
        draws_only: true,
        names: &[
            "CascadeShadows_",
            "ImposterShadow",
            "CableShadow",
            "Cable_LocalShadow",
        ],
    },
    Skippable {
        switch: "VICTORY_SKIP_VEGETATION",
        what: "foliage, bush and tree draws",
        draws_only: true,
        names: &["PropFoliage", "TreeEntityMask"],
    },
    // Super-LOD and impostors: what the world shows past the detailed objects.
    Skippable {
        switch: "VICTORY_SKIP_DISTANT",
        what: "distant super-LOD, impostor and LOD-light draws",
        draws_only: true,
        names: &[
            "OctaSLOD",
            "PS_Imposter",
            "ImposterViewVec",
            "DistantQuadLodLights",
        ],
    },
    Skippable {
        switch: "VICTORY_SKIP_REFLECTIONS",
        what: "planar reflection draws (mirrors, water)",
        draws_only: true,
        names: &["MirrorReflection"],
    },
    // Atmospheric producers, resolve and composite are skipped together. Water transmission
    // has its own tile list, lighting and temporal output, consumed by the water surface.
    Skippable {
        switch: "VICTORY_SKIP_VOLUMETRICS",
        what: "atmospheric volumetric light and fog",
        draws_only: false,
        names: &[
            "ResolveVolumetrics",
            "FogComposite",
            "FogVolumeProxy",
            "FogVolumeMixer",
        ],
    },
    Skippable {
        switch: "VICTORY_SKIP_PARTICLES",
        what: "GPU particles and weather particles",
        draws_only: false,
        names: &["UpdateParticles", "GenerateParticles", "Weather_Particle"],
    },
    Skippable {
        switch: "VICTORY_SKIP_DECALS",
        what: "decal draws",
        draws_only: true,
        names: &["Decal"],
    },
];

/// Pipelines left out by a [`SKIPPABLE`] switch since the start.
pub(crate) static SKIPPED_PIPELINES: AtomicU64 = AtomicU64::new(0);

/// The group of [`SKIPPABLE`] whose switch `on` says is on and that one of these
/// shaders (stage, name) belongs to.
pub(crate) fn skipped_group(
    shaders: &[(&str, &str)],
    on: impl Fn(&str) -> bool,
) -> Option<&'static Skippable> {
    SKIPPABLE.iter().find(|g| {
        on(g.switch)
            && shaders.iter().any(|(stage, name)| {
                (!g.draws_only || *stage != "compute")
                    && g.names.iter().any(|piece| name.contains(piece))
            })
    })
}

/// Whether the switch `name` is on (`1`), read once each.
fn skip_on(name: &str) -> bool {
    static ON: OnceLock<Vec<&'static str>> = OnceLock::new();
    ON.get_or_init(|| {
        let on: Vec<&'static str> = SKIPPABLE
            .iter()
            .filter(|g| std::env::var(g.switch).is_ok_and(|v| v.trim() == "1"))
            .map(|g| g.switch)
            .collect();
        for g in SKIPPABLE.iter().filter(|g| on.contains(&g.switch)) {
            tracing::warn!(switch = g.switch, "left out for speed: {}", g.what);
        }
        on
    })
    .contains(&name)
}

fn left_out(shaders: &[Arc<Shader>], dead_rt: DeadRtPolicy) -> Option<&'static str> {
    // Effects left out for speed (`VICTORY_SKIP_<GROUP>=1`, [`SKIPPABLE`]).
    let names: Vec<(&str, &str)> = shaders
        .iter()
        .filter_map(|s| super::container_name(&s.container).map(|n| (s.stage, n)))
        .collect();
    if let Some(group) = skipped_group(&names, skip_on) {
        SKIPPED_PIPELINES.fetch_add(1, Ordering::Relaxed);
        return Some(group.switch);
    }
    if !leave_out().is_empty() && shaders.iter().any(|s| leave_out().contains(&s.hash)) {
        return Some("named in VICTORY_LEAVE_OUT, left out");
    }
    if water_light_left_out(shaders) {
        return Some(
            "the water's tiled light on a host of 32-lane waves, left out (VICTORY_WATER_LIGHT=0)",
        );
    }
    static SKIP_RT_RESOLVE: OnceLock<bool> = OnceLock::new();
    let skip_rt = *SKIP_RT_RESOLVE.get_or_init(|| {
        let builder = std::env::var_os("VICTORY_BVH_BUILDER").is_some_and(|v| v == "1");
        if builder {
            return false;
        }
        // Without BVH, ~1,000 CS_RaytracingResolve shaders shade no hits while
        // clogging the cold compiler queue; skip unless VICTORY_RT_RESOLVE=1.
        std::env::var_os("VICTORY_RT_RESOLVE").is_none_or(|v| v == "0")
    });
    if skip_rt && named(shaders, b"CS_RaytracingResolve") {
        return Some("shades ray-tracing hits without BVH, left out");
    }
    // The screen probes' ray activation runs without the structure builder
    // too: left out, the probes kept stale values and surfaces lit mostly by
    // them took a magenta or violet cast (papers on a wall, irises), at no
    // frame-rate gain (bisected and measured by a tester, issue #2 of the
    // public repository, 2026-11-27). `VICTORY_ACTIVATE_RAYS=0`: left out,
    // as before.
    static SKIP_ACTIVATE_RAYS: OnceLock<bool> = OnceLock::new();
    let skip_activate = *SKIP_ACTIVATE_RAYS
        .get_or_init(|| std::env::var_os("VICTORY_ACTIVATE_RAYS").is_some_and(|v| v == "0"));
    if skip_activate && named(shaders, b"CS_ScreenProbes_ActivateRays") {
        return Some("ray activation shader without BVH, left out");
    }
    if let Some(reason) = dead_rt_left_out(shaders, dead_rt) {
        return Some(reason);
    }
    None
}

/// Confirmed first-scene producers. Prepare these at creation even on a cold
/// launch so cutscene lighting, tiling, and bakes never miss their first frame.
///
/// `61e54e90adccaf6a` is the compute program that builds the heads' blend-shape
/// map, which the title dispatches once: a dispatch dropped while its pipeline
/// was still being made left the faces without their skin, eyes and teeth
/// floating (the pipeline was made 29.8 s after its first bind on an RTX 4090,
/// TaynanGT/Vice-Tay#372; avatarmanz/VIctory-7900XTX#166). Made at creation it
/// was ready 48 s before that bind there.
fn scene_input(shaders: &[Arc<Shader>]) -> bool {
    shaders.iter().any(|s| {
        matches!(
            s.hash.as_str(),
            "970c4fbb3b017c0e"
                | "068c90badc86f1fd"
                | "e4a7e088c7780ce8"
                | "ebe4e53f031f5249"
                | "2cc4c197ee29e291"
                | "369cbe906ea72764"
                | HEAD_BLEND_SHAPE_MAP
        ) || crate::draw::BAKE_PIXEL_SHADERS.contains(&s.hash.as_str())
    })
}

/// The compute program that builds the heads' blend-shape map ([`scene_input`]).
const HEAD_BLEND_SHAPE_MAP: &str = "61e54e90adccaf6a";

// SAFETY: D3D12 objects are free-threaded; the graphics state (whose input
// elements point into its own names) is only read after creation.
unsafe impl Send for Pending {}
// SAFETY: as above.
unsafe impl Sync for Pending {}

impl Pending {
    pub(crate) fn new(shaders: Vec<Arc<Shader>>, graphics: Option<Box<GraphicsState>>) -> Pending {
        Self::new_with(shaders, graphics, DeadRtPolicy::current())
    }

    fn new_with(
        shaders: Vec<Arc<Shader>>,
        graphics: Option<Box<GraphicsState>>,
        dead_rt: DeadRtPolicy,
    ) -> Pending {
        let mut key = blake3::Hasher::new();
        for s in &shaders {
            key.update(s.stage.as_bytes());
            key.update(s.hash.as_bytes());
        }
        key.update(
            graphics
                .as_ref()
                .map(|g| g.describe())
                .unwrap_or_default()
                .as_bytes(),
        );
        let required_initialization = required_initialization(&shaders);
        let scene_input = required_initialization || scene_input(&shaders);
        let screen = (graphics.as_ref().is_some_and(|g| g.screen_pass())
            && shaders.iter().all(|s| s.stage != "mesh"))
            || scene_input;
        let key = key.finalize().to_hex()[..32].to_owned();
        let refused = left_out(&shaders, dead_rt).is_none() && super::library::refused(&key);
        let left_out = left_out(&shaders, dead_rt)
            .or(refused.then_some("its making ended a thread in an earlier run, left out"));
        let pending = Pending {
            screen,
            scene_input,
            required_initialization,
            left_out,
            shaders,
            graphics,
            queue_state: AtomicU8::new(NOT_QUEUED),
            was_slow: AtomicBool::new(false),
            asked_frame: AtomicU64::new(0),
            made: OnceLock::new(),
            building: AtomicBool::new(false),
            failed: AtomicBool::new(false),
            rescued: AtomicBool::new(false),
            began: OnceLock::new(),
            key,
            used: AtomicBool::new(false),
            warmed: AtomicBool::new(false),
            asked_ms: AtomicU64::new(0),
            queued_ms: AtomicU64::new(0),
            reported_pending: AtomicBool::new(false),
            created_at: Instant::now(),
            first_wait: AtomicU64::new(0),
        };
        if refused {
            static SAID: Mutex<Option<std::collections::HashSet<String>>> = Mutex::new(None);
            if SAID
                .lock()
                .unwrap_or_else(|e| e.into_inner())
                .get_or_insert_default()
                .insert(pending.key.clone())
            {
                pending.say_refused();
            }
        }
        pending
    }

    /// Says, once a pipeline, that it is left out for having ended a thread.
    fn say_refused(&self) {
        tracing::info!(
            pipeline = %hashes(self),
            names = ?names(self),
            key = %self.key,
            "a pipeline left out: making it ended a thread in an earlier run (VICTORY_REFUSED_RETRY=1: tried again)"
        );
    }

    pub(super) fn key(&self) -> &str {
        &self.key
    }

    fn make(&self) {
        let _ = self.began.set(Instant::now());
        self.make_with(|| {
            let began = Instant::now();
            let made = catch_unwind(AssertUnwindSafe(|| {
                HostPipeline::new(&self.shaders, self.graphics.as_deref())
            }))
            .unwrap_or(None);
            super::library::note_time(&self.key, began.elapsed().as_millis() as u64);
            made
        });
    }

    /// Makes it with `build` unless made, or waits for the thread making it until it is made
    /// or given up ([`reap`]). Not inside `made`'s initialisation: a thread that ends while
    /// making a pipeline (a stack overflow in vkd3d-proton under Wine ends it without
    /// unwinding) would hold that for good, and every later caller (a dispatch waiting for
    /// its compute pipeline, on the title's own thread) would wait for ever.
    fn make_with(&self, build: impl FnOnce() -> Option<HostPipeline>) {
        if self.made.get().is_none() {
            if self.building.swap(true, Ordering::AcqRel) {
                let (lock, done) = &DONE;
                let mut asked = Instant::now();
                while self.made.get().is_none()
                    && !self.failed.load(Ordering::Acquire)
                    && self.building.load(Ordering::Acquire)
                {
                    {
                        let held = lock.lock().unwrap_or_else(|e| e.into_inner());
                        if self.made.get().is_some() || self.failed.load(Ordering::Acquire) {
                            break;
                        }
                        // (timed: a notification may come between the test and the wait)
                        let _ = done.wait_timeout(held, Duration::from_millis(50));
                    }
                    // Whether the thread making it ended is asked here too: with no frame
                    // budget (`VICTORY_PIPELINE_WAIT_MS=0`) `wait` never asks, and a dispatch
                    // waiting for its compute pipeline would wait for ever. Outside `DONE`,
                    // which `give_up` takes.
                    if asked.elapsed() >= Duration::from_secs(1) {
                        reap();
                        asked = Instant::now();
                    }
                }
                if self.made.get().is_none() && !self.failed.load(Ordering::Acquire) {
                    self.make_with(build);
                }
                return;
            }
            // A failed translation must complete this queue entry and wake its waiters.
            let warming = super::blobs::reclaim()
                && self.graphics.is_some()
                && !self.used.load(Ordering::Acquire)
                && !self.scene_input;
            let manifest = if warming {super::manifest::expected(&self.key)} else {None};
            let skip = super::manifest::can_skip(warming,manifest.is_some(),manifest.as_ref().is_some_and(|name|super::blobs::on_disk(name)));
            let (mut made, passed, mut cached, described) = if skip {
                super::manifest::skipped();
                (None,true,true,None)
            } else {match catch_unwind(AssertUnwindSafe(|| {
                super::blobs::unless_on_disk(warming, build)
            })) {
                Ok(result) => result,
                Err(_) => {
                    tracing::warn!(shaders = ?self.shaders, "host pipeline build panicked");
                    (None, false, false, None)
                }
            }};
            if (made.is_some() || passed) && let Some(name)=described {
                super::manifest::note(&self.key,&name);
            }
            // Decide under the same lock as start(). A first draw can race a
            // disk-only warm; never publish its intentional E_ABORT as failure.
            let mut passed = passed;
            let release = loop {
                let queue = QUEUE.lock().unwrap_or_else(|e| e.into_inner());
                if passed && self.used.load(Ordering::Acquire) {
                    drop(queue);
                    made = catch_unwind(AssertUnwindSafe(|| {
                        HostPipeline::new(&self.shaders, self.graphics.as_deref())
                    }))
                    .unwrap_or(None);
                    cached = false;
                    passed = false;
                    continue;
                }
                let release = warming && cached && !self.used.load(Ordering::Acquire);
                if release {
                    self.warmed.store(true, Ordering::Release);
                    self.building.store(false, Ordering::Release);
                    self.queue_state.store(NOT_QUEUED, Ordering::Release);
                } else {
                    let _ = self.made.set(made.take());
                }
                break release;
            };
            if release {
                super::blobs::RELEASED.fetch_add(1, Ordering::Relaxed);
                drop(made);
            }
        }
        let (lock, done) = &DONE;
        let _held = lock.lock().unwrap_or_else(|e| e.into_inner());
        done.notify_all();
    }
}

/// Explain a missing host pipeline, including passes skipped before queueing.
/// A completed host pipeline has no missing reason.
#[cfg(feature = "diagnostics")]
pub(crate) fn missing(p: &Pending) -> Option<String> {
    if let Some(why) = p.left_out {
        return Some(format!("left out on purpose: {why}"));
    }
    match p.made.get() {
        Some(Some(_)) => None,
        None => Some(p.left_out.unwrap_or("being made").to_owned()),
        Some(None) => {
            let failed: Vec<String> = p
                .shaders
                .iter()
                .filter(|s| matches!(s.translated.get(), Some(None)))
                .map(|s| format!("{} {}", s.stage, s.hash))
                .collect();
            Some(if failed.is_empty() {
                format!("refused {:?}", p.shaders)
            } else {
                failed.join(" + ")
            })
        }
    }
}

/// The hashes of the shaders `p` is made of.
pub(crate) fn hashes(p: &Pending) -> String {
    let hashes: Vec<&str> = p.shaders.iter().map(|s| s.hash.as_str()).collect();
    hashes.join("+")
}

/// Signalled whenever a worker has made a pipeline.
static DONE: (Mutex<()>, Condvar) = (Mutex::new(()), Condvar::new());

/// Waiting allowed per title frame, over all threads.
fn wait_budget() -> Duration {
    static BUDGET: OnceLock<Duration> = OnceLock::new();
    *BUDGET.get_or_init(|| {
        let millis = std::env::var("VICTORY_PIPELINE_WAIT_MS")
            .ok()
            .and_then(|value| value.trim().parse::<u64>().ok())
            .unwrap_or(500);
        tracing::info!(millis, "host pipeline wait budget per frame");
        Duration::from_millis(millis)
    })
}

/// As [`wait_budget`], for passes over the screen (`VICTORY_SCREEN_WAIT_MS`,
/// 10 s; 0: like the others). Below the title's 30 s watchdog.
fn screen_budget() -> Duration {
    static BUDGET: OnceLock<Duration> = OnceLock::new();
    *BUDGET.get_or_init(|| {
        let millis = std::env::var("VICTORY_SCREEN_WAIT_MS")
            .ok()
            .and_then(|v| v.trim().parse().ok())
            .unwrap_or(10_000);
        Duration::from_millis(millis)
    })
}

/// What a pipeline still being made may take of a frame's budget after the
/// first frame that waited for it (`VICTORY_PIPELINE_WAIT_AGAIN_MS`; unset:
/// [`wait_budget`] every frame, as before). The budget is a frame's, so one
/// 3.4 s compile cost about seven frames of half a second each; with this a
/// draw whose pipeline is not made by then is dropped sooner (it pops in
/// later) instead of holding up each frame. Not for passes over the screen.
fn wait_again_budget() -> Option<Duration> {
    static BUDGET: OnceLock<Option<Duration>> = OnceLock::new();
    *BUDGET.get_or_init(|| {
        let millis = std::env::var("VICTORY_PIPELINE_WAIT_AGAIN_MS")
            .ok()?
            .trim()
            .parse::<u64>()
            .ok()?;
        tracing::info!(millis, "host pipeline wait budget after its first frame");
        Some(Duration::from_millis(millis))
    })
}

/// The most a pipeline may wait in frame `frame`: `full` in the first frame
/// that waited for it (`first_wait` is that frame plus one, 0 if none),
/// `again` in later ones.
fn budget_for(first_wait: u64, frame: u64, full: Duration, again: Option<Duration>) -> Duration {
    if first_wait == 0 || first_wait == frame.wrapping_add(1) {
        full
    } else {
        again.unwrap_or(full)
    }
}

/// Whether passes over the screen go before the others.
fn screens_first() -> bool {
    !screen_budget().is_zero()
}

/// Pipelines queued and not made yet.
static WAITING: AtomicU64 = AtomicU64::new(0);

/// Draws and dispatches (direct and indirect) asked of a pipeline left out on
/// purpose ([`left_out`]), since the last [`take_left_out`].
static LEFT_OUT: AtomicU64 = AtomicU64::new(0);

/// See [`LEFT_OUT`] (for the frame line).
pub(crate) fn take_left_out() -> u64 {
    LEFT_OUT.swap(0, Ordering::Relaxed)
}

/// Pipelines queued and not made yet (for the frame line).
pub(crate) fn waiting() -> u64 {
    WAITING.load(Ordering::Relaxed)
}

/// The host pipeline if it is made (or is made within the frame's budget);
/// queues it on first use.
pub(crate) fn ready(p: &Arc<Pending>) -> Option<&HostPipeline> {
    if p.left_out.is_some() || p.failed.load(Ordering::Relaxed) {
        if p.left_out.is_some() {
            LEFT_OUT.fetch_add(1, Ordering::Relaxed);
        }
        return None;
    }
    // A still-pending pipeline was requested by the title too. Prewarm it
    // on the next launch, even if this run never got to use it.
    let first_use = !p.used.load(Ordering::Relaxed) && !p.used.swap(true, Ordering::AcqRel);
    if first_use {
        super::library::note_used(&p.key);
    }
    let age_at_request = p
        .made
        .get()
        .is_none()
        .then(|| p.created_at.elapsed().as_millis() as u64);
    if age_at_request.is_some() {
        p.asked_frame
            .store(crate::frame::current(), Ordering::Relaxed);
        start(p, REQUESTED);
        if p.required_initialization || (p.graphics.is_none() && compute_waits()) {
            // OnceLock waits for a worker already compiling this pipeline,
            // or compiles it here if workers have not taken it yet. The
            // ordinary shared frame budget cannot discard a one-time write
            // or a compute dispatch.
            p.make();
        } else {
            // (Noted on every call until it is: beside `used` above, a second
            // thread could find `used` set and the time not yet.)
            let first = p.asked_ms.load(Ordering::Relaxed) == 0
                && p.asked_ms
                    .compare_exchange(0, stamp(), Ordering::Relaxed, Ordering::Relaxed)
                    .is_ok();
            wait(p, crate::frame::current(), first);
        }
    }
    if p.made.get().is_none() && !p.reported_pending.swap(true, Ordering::Relaxed) {
        tracing::info!(
            frame = crate::frame::current(),
            pipeline = %p.key,
            shaders = ?p.shaders,
            screen = p.screen,
            scene_input = p.scene_input,
            age_at_request_ms = age_at_request.unwrap_or(0),
            queued = WAITING.load(Ordering::Relaxed),
            "requested pipeline still compiling after its wait budget; its draw or dispatch cannot run"
        );
    }
    if first_use && p.required_initialization {
        tracing::info!(frame = crate::frame::current(), shaders = ?p.shaders,
            ready = p.made.get().is_some_and(|made| made.is_some()),
            "persistent initialization pipeline resolved before its first dispatch");
    }
    p.made.get()?.as_ref()
}

/// Whether a dispatch waits for its compute pipeline until it is made,
/// whatever the frame's budget ([`wait_budget`]); a draw still waits within
/// the budget and is dropped while its pipeline is not there.
///
/// A dropped draw is drawn again in the next frame. A dropped dispatch may
/// not be: the title runs some compute passes once, when a scene changes
/// (a buffer reset or cleared), and what they leave is read for as long as
/// the scene lasts. In the prison corridor a compute program met for the
/// first time took 4.4 s to make on a 16 GB machine; its one dispatch was
/// dropped after the half second of budget, and the windows of the room
/// before stayed blended over the whole picture for minutes (run 195).
/// A wait of seconds once (the pipeline library has it on the next run)
/// against a picture wrong until the scene ends.
/// On by default; `VICTORY_PIPELINE_COMPUTE_WAIT=0`: within the budget, as
/// before.
fn compute_waits() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var_os("VICTORY_PIPELINE_COMPUTE_WAIT").is_none_or(|v| v != "0"))
}

/// Makes `p` on this thread if it is not made yet (waiting for a worker
/// that is making it); whether it has a host pipeline.
pub(crate) fn now(p: &Arc<Pending>) -> bool {
    p.used.store(true, Ordering::Release);
    if p.left_out.is_some() || p.failed.load(Ordering::Relaxed) {
        return false;
    }
    p.make();
    p.made.get().is_some_and(|made| made.is_some())
}

/// At the title's creation of a pipeline: starts it at once if an earlier
/// run drew with it (during loading, so the world's first frames find it),
/// or if it is a confirmed opening-scene / bake producer.
pub(crate) fn early(p: &Arc<Pending>) {
    if p.left_out.is_some() {
        return;
    }
    if !p.shaders.is_empty() && (p.scene_input || super::library::wanted_early(&p.key)) {
        super::library::EARLY.fetch_add(1, Ordering::Relaxed);
        start(p, if p.scene_input { REQUESTED } else { EARLY });
    }
}

/// Whether the frame's budget is one for all threads together: a thread
/// that waits takes what is left of it and gives back what it did not
/// use. Counted only when a wait had ended, the budget was one per thread:
/// each of the title's five recording threads began its first wait of a
/// frame with nothing counted yet and waited the whole half second, 2.5 s
/// of waiting in every frame in which pipelines were being made (runs
/// 34-49: "2504 ms waiting for pipelines" in each such frame).
/// On by default; `VICTORY_PIPELINE_WAIT_SHARED=0` counts as before.
fn shared_budget() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var_os("VICTORY_PIPELINE_WAIT_SHARED").is_none_or(|v| v != "0"))
}

/// `VICTORY_PIPELINE_WAIT_BACKLOG=n` (read once, unset by default): past
/// `n` pipelines queued, a draw's pipeline is not waited for at all and the
/// draw is dropped at once, as it is when the budget runs out. Unset, every
/// draw waits as before.
fn backlog() -> Option<u64> {
    static MOST: OnceLock<Option<u64>> = OnceLock::new();
    *MOST.get_or_init(|| {
        let most = std::env::var("VICTORY_PIPELINE_WAIT_BACKLOG")
            .ok()
            .and_then(|v| v.trim().parse::<u64>().ok());
        if let Some(most) = most {
            tracing::info!(
                most,
                "host pipelines are not waited for while more than this many are queued"
            );
        }
        most
    })
}

/// [`crate::host::now_ms`], never 0 (its first call returns 0): 0 stands for
/// "never" where these are kept.
fn stamp() -> u64 {
    crate::host::now_ms().max(1)
}

/// How long ago `then` ([`stamp`]) was; `None` for 0.
fn since(then: u64, now: u64) -> Option<Duration> {
    (then != 0).then(|| Duration::from_millis(now.saturating_sub(then)))
}

/// Why [`wait`] does not wait ([`skip_wait`]).
#[derive(Debug, PartialEq, Eq, Clone, Copy)]
enum Skip {
    /// It was first asked for longer ago than a frame's budget.
    Old,
    /// No worker has it, and the oldest requested pipeline no worker has
    /// taken has stood for longer than a frame's budget.
    Behind,
}

/// Whether a wait for a pipeline can be given up before it begins, because it
/// cannot end within `budget`: `in_hand` is whether a worker is making it,
/// `front` how long the oldest entry of [`Queue::requested`] has stood there
/// (`None`: the list is empty), `asked` how long ago it was first asked for
/// (`None`: just now).
///
/// A pipeline that was asked for a whole budget ago was waited for then (or
/// was skipped for the reason below) and is still not made: a wait in every
/// later frame only holds the list. And while the front of the line has stood
/// a whole budget with no worker free for it, one behind it that no worker has
/// begun cannot be made in a budget either. A burst of new pipelines on a warm
/// cache has a young front, so its first uses keep their waits.
fn skip_wait(
    in_hand: bool,
    front: Option<Duration>,
    asked: Option<Duration>,
    budget: Duration,
) -> Option<Skip> {
    if asked.is_some_and(|asked| asked > budget) {
        Some(Skip::Old)
    } else if !in_hand && front.is_some_and(|front| front > budget) {
        Some(Skip::Behind)
    } else {
        None
    }
}

/// When the oldest entry of [`Queue::requested`] was put there ([`stamp`]; 0:
/// the list is empty). Written under [`QUEUE`]'s lock, read by [`wait`]
/// without it.
static FRONT_MS: AtomicU64 = AtomicU64::new(0);

/// Whether [`wait`] counts what it does and says so every few seconds:
/// `VICTORY_PIPELINE_WAIT_ONCE=1` or `=count` (the latter changes nothing
/// else, for the run to compare with).
fn waits_counted() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| {
        std::env::var_os("VICTORY_PIPELINE_WAIT_ONCE").is_some_and(|v| v == "1" || v == "count")
    })
}

/// Since the last line of [`waits_said`]: waits begun, microseconds waited,
/// waits that ended with the budget and no pipeline, waits not begun for
/// [`Skip::Old`], for [`Skip::Behind`], and those of the latter that were the
/// pipeline's first use.
static WAITS: [AtomicU64; 6] = [const { AtomicU64::new(0) }; 6];

/// One line of [`WAITS`] at most every five seconds, from the thread that
/// ends a wait then (a list thread of ours, or a recording thread).
fn waits_said() {
    static SAID_MS: AtomicU64 = AtomicU64::new(0);
    let (now, last) = (stamp(), SAID_MS.load(Ordering::Relaxed));
    if now.saturating_sub(last) < 5_000
        || SAID_MS
            .compare_exchange(last, now, Ordering::Relaxed, Ordering::Relaxed)
            .is_err()
    {
        return;
    }
    let n: Vec<u64> = WAITS.iter().map(|n| n.swap(0, Ordering::Relaxed)).collect();
    tracing::info!(
        "waits for host pipelines by draws and dispatches in the last {:.1} s: {} begun, {} ms waited in all, {} ended with \
         the budget and no pipeline; not waited for: {} first asked for longer ago than the budget, {} behind a line that \
         stood longer than the budget ({} of them a first use); {} being made (VICTORY_PIPELINE_WAIT_ONCE=1 leaves those \
         waits out, =count only counts)",
        now.saturating_sub(last) as f64 / 1e3,
        n[0],
        n[1] / 1000,
        n[2],
        n[3],
        n[4],
        n[5],
        waiting(),
    );
}

/// Waits for `p` while frame `frame` has budget left; `first` is whether this
/// is the first time a draw or dispatch asks for it.
fn wait(p: &Pending, frame: u64, first: bool) {
    let screen = p.screen && screens_first();
    let budget = if screen {
        screen_budget()
    } else {
        wait_budget()
    };
    if budget.is_zero() {
        return;
    }
    // With more queued than the workers can make within the budget, the
    // pipeline asked for here will not arrive in time, and waiting only
    // costs the frame (Kemerd's run 5: the whole 500 ms in every frame for
    // two minutes while 470 were queued; run 10: 3 fps with 600 queued).
    // Passes over the screen keep their own budget and workers.
    if !screen && backlog().is_some_and(|most| WAITING.load(Ordering::Relaxed) > most) {
        return;
    }
    // `VICTORY_PIPELINE_WAIT_ONCE=1` (off by default): a wait that cannot end
    // within the budget is not begun ([`skip_wait`]). Without it a thread
    // takes what is left of the frame's budget in every frame in which a
    // pipeline it draws with is unmade, whether or not a worker has it (Kemerd's
    // run of 2026-11-26: up to about 215 ms a frame). A cold pipeline first
    // asked for while the workers keep up still costs one wait, as before.
    // Passes over the screen keep their own budget.
    let counted = !screen && waits_counted();
    if !screen && p.made.get().is_none() && crate::asked_for!("VICTORY_PIPELINE_WAIT_ONCE") {
        let now = stamp();
        let skip = skip_wait(
            p.queue_state.load(Ordering::Relaxed) == MAKING,
            since(FRONT_MS.load(Ordering::Relaxed), now),
            since(p.asked_ms.load(Ordering::Relaxed), now),
            budget,
        );
        if let Some(skip) = skip {
            if counted {
                WAITS[if skip == Skip::Old { 3 } else { 4 }].fetch_add(1, Ordering::Relaxed);
                if skip == Skip::Behind && first {
                    WAITS[5].fetch_add(1, Ordering::Relaxed);
                }
                waits_said();
            }
            return;
        }
    }
    // Not for one being made longer than that already: what takes seconds
    // ends in some later frame whatever this one waits, and every frame
    // that drew with it waited the whole budget for nothing (run merged1:
    // one pipeline 91 s in the making, 500 ms of each 684 ms frame).
    // Passes over the screen keep their budget. `VICTORY_PIPELINE_WAIT_LONG=1`:
    // waited for, as before. Asked before the budget is taken, so none of
    // it is held for nothing.
    if !screen && making_long(p) {
        return;
    }
    // The frame the budget belongs to, and what was waited of it (or is
    // taken by a thread waiting now); of the passes over the screen too.
    static SPENT: [Mutex<(u64, Duration)>; 2] =
        [const { Mutex::new((u64::MAX, Duration::ZERO)) }; 2];
    let spent_of = &SPENT[usize::from(screen)];
    let again = if screen { None } else { wait_again_budget() };
    let shared = shared_budget();
    let left = {
        let mut spent = spent_of.lock().unwrap_or_else(|e| e.into_inner());
        if spent.0 != frame {
            *spent = (frame, Duration::ZERO);
        }
        let mut left = budget.saturating_sub(spent.1);
        // Marked only when it may wait, so one dropped without waiting has
        // its full budget the next frame. Up to five recording threads may
        // wait for it at once. Only what is taken here is given back below.
        if let Some(again) = again.filter(|_| !left.is_zero()) {
            let mine = frame.wrapping_add(1);
            let first =
                match p
                    .first_wait
                    .compare_exchange(0, mine, Ordering::Relaxed, Ordering::Relaxed)
                {
                    Ok(_) => mine,
                    Err(first) => first,
                };
            left = left.min(budget_for(first, frame, budget, Some(again)));
        }
        if shared {
            spent.1 += left;
        }
        left
    };
    if left.is_zero() {
        return;
    }
    let started = Instant::now();
    let (lock, done) = &DONE;
    let mut held = lock.lock().unwrap_or_else(|e| e.into_inner());
    while p.made.get().is_none() && !p.failed.load(Ordering::Relaxed) {
        let rest = left.saturating_sub(started.elapsed());
        if rest.is_zero() {
            break;
        }
        held = done
            .wait_timeout(held, rest)
            .unwrap_or_else(|e| e.into_inner())
            .0;
    }
    drop(held);
    let waited = started.elapsed().min(left);
    super::WAITED_US.fetch_add(waited.as_micros() as u64, Ordering::Relaxed);
    if counted {
        WAITS[0].fetch_add(1, Ordering::Relaxed);
        WAITS[1].fetch_add(waited.as_micros() as u64, Ordering::Relaxed);
        if p.made.get().is_none() {
            WAITS[2].fetch_add(1, Ordering::Relaxed);
        }
        waits_said();
    }
    if p.made.get().is_none() && waited >= left {
        reap();
        stalled(p, waited);
    }
    if screen && waited > Duration::from_millis(500) {
        tracing::info!(
            ms = waited.as_millis() as u64,
            made = p.made.get().is_some(),
            shaders = ?p.shaders,
            "a pass over the screen was waited for (VICTORY_SCREEN_WAIT_MS=0: dropped past half a second a frame)"
        );
    }
    {
        let mut spent = spent_of.lock().unwrap_or_else(|e| e.into_inner());
        // A frame that began meanwhile has its own budget.
        if spent.0 == frame {
            if shared {
                spent.1 = spent.1.saturating_sub(left - waited);
            } else {
                spent.1 += waited;
            }
        }
    }
    #[cfg(feature = "diagnostics")]
    crate::copystat::add(
        crate::copystat::C::PipelineWaitUs,
        started.elapsed().as_micros() as u64,
    );
}

/// Whether `p` has been in the making for longer than a second.
fn making_long(p: &Pending) -> bool {
    static WAIT_LONG: OnceLock<bool> = OnceLock::new();
    !*WAIT_LONG
        .get_or_init(|| std::env::var_os("VICTORY_PIPELINE_WAIT_LONG").is_some_and(|v| v == "1"))
        && p.began
            .get()
            .is_some_and(|t| t.elapsed() > Duration::from_secs(1))
}

const NOT_QUEUED: u8 = 0;
const EARLY: u8 = 1;
const REQUESTED: u8 = 2;
const MAKING: u8 = 3;

/// How many workers may make pipelines at once that are known to take long
/// and that no draw has asked for: a quarter of them. On a fresh cache (a
/// change of the translator or the driver) the early list begins with
/// programs that take tens of seconds each: all 16 workers were in them
/// through the whole of the title's loading, 97 pipelines made in 20 s, and
/// the first minute and a half of the world ran at 0.5 to 1.6 s a frame,
/// dropping up to 2,900 draws a frame (run shaders-1).
/// `VICTORY_PIPELINE_SLOW=0`: in the order the title creates them, as before.
fn slow_limit() -> usize {
    static LIMIT: OnceLock<usize> = OnceLock::new();
    *LIMIT.get_or_init(|| {
        if std::env::var_os("VICTORY_PIPELINE_SLOW").is_some_and(|v| v == "0") {
            usize::MAX
        } else {
            (worker_count(
                None,
                std::thread::available_parallelism().map_or(2, |n| n.get()),
            ) / 4)
                .max(1)
        }
    })
}

struct Queue {
    /// Requested passes over the screen: before all others, and the only ones
    /// [`SCREEN_WORKERS`] take.
    screen: VecDeque<Arc<Pending>>,
    early: VecDeque<Arc<Pending>>,
    /// Those of the early ones known to take long, and how many of them are
    /// being made ([`slow_limit`]).
    slow: VecDeque<Arc<Pending>>,
    slow_now: usize,
    requested: VecDeque<Arc<Pending>>,
}

impl Queue {
    const fn new() -> Self {
        Self {
            screen: VecDeque::new(),
            early: VecDeque::new(),
            slow: VecDeque::new(),
            slow_now: 0,
            requested: VecDeque::new(),
        }
    }

    /// Queues an unrequested pipeline or promotes one queued at creation.
    /// Returns whether it is new to the queue, or `None` if nothing changed.
    fn push(&mut self, p: &Arc<Pending>, priority: u8) -> Option<bool> {
        self.push_as(
            p,
            priority,
            slow_limit() != usize::MAX && super::library::slow(&p.key),
        )
    }

    fn push_as(&mut self, p: &Arc<Pending>, priority: u8, slow: bool) -> Option<bool> {
        let prev = p.queue_state.load(Ordering::Relaxed);
        if prev >= priority {
            return None;
        }
        p.queue_state.store(priority, Ordering::Relaxed);
        if priority == REQUESTED && p.screen && screens_first() {
            self.screen.push_back(p.clone());
        } else if priority == REQUESTED {
            p.queued_ms.store(stamp(), Ordering::Relaxed);
            self.requested.push_back(p.clone());
        } else if slow {
            self.slow.push_back(p.clone());
        } else {
            self.early.push_back(p.clone());
        }
        Some(prev == NOT_QUEUED)
    }

    fn pop(&mut self, screens_only: bool, slow_limit: usize) -> Option<Arc<Pending>> {
        // An early entry can have been promoted and claimed already.
        let unclaimed = |list: &mut VecDeque<Arc<Pending>>| {
            std::iter::from_fn(|| list.pop_front())
                .find(|p| p.queue_state.load(Ordering::Relaxed) == EARLY)
        };
        let mut p = self.screen.pop_front();
        if p.is_none() && !screens_only {
            p = newest(&mut self.requested).or_else(|| unclaimed(&mut self.early));
            if p.is_none() && self.slow_now < slow_limit {
                p = unclaimed(&mut self.slow);
                if let Some(p) = &p {
                    p.was_slow.store(true, Ordering::Relaxed);
                    self.slow_now += 1;
                }
            }
        }
        let p = p?;
        p.queue_state.store(MAKING, Ordering::Relaxed);
        Some(p)
    }

    /// When the oldest requested pipeline no worker has taken was queued
    /// ([`FRONT_MS`]).
    fn front_ms(&self) -> u64 {
        self.requested
            .front()
            .map_or(0, |p| p.queued_ms.load(Ordering::Relaxed))
    }
}

/// `VICTORY_PIPELINE_NOW_FIRST=1`: of the requested pipelines, the first
/// one a draw of this frame or the one before asked for, else the oldest.
/// In the order asked alone, a cold library had the world's requests waiting
/// 10 to 175 s behind requests of scenes the title had already left, and the
/// frame on screen got none of its own until those were made. Off: in the
/// order asked, as before.
fn now_first() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var_os("VICTORY_PIPELINE_NOW_FIRST").is_some_and(|v| v == "1"))
}

fn newest(list: &mut VecDeque<Arc<Pending>>) -> Option<Arc<Pending>> {
    if !now_first() {
        return list.pop_front();
    }
    let since = crate::frame::current().saturating_sub(1);
    let at = list
        .iter()
        .position(|p| p.asked_frame.load(Ordering::Relaxed) >= since);
    match at {
        Some(at) => list.remove(at),
        None => list.pop_front(),
    }
}

static QUEUE: Mutex<Queue> = Mutex::new(Queue::new());
static AVAILABLE: Condvar = Condvar::new();

/// Start or promote work for a draw without waiting behind the entire early
/// list. Queue changes and worker claims happen under the same lock.
fn start(p: &Arc<Pending>, priority: u8) {
    if p.queue_state.load(Ordering::Relaxed) >= priority {
        return;
    }
    if !workers() {
        if p.queue_state.swap(MAKING, Ordering::Relaxed) == NOT_QUEUED {
            p.make();
        }
        return;
    }
    let mut queue = QUEUE.lock().unwrap_or_else(|e| e.into_inner());
    if let Some(new) = queue.push(p, priority) {
        if new {
            PEAK.fetch_max(
                WAITING.fetch_add(1, Ordering::Relaxed) + 1,
                Ordering::Relaxed,
            );
        }
        // (One woken could be a worker that takes passes over the screen
        // alone: it would leave the pipeline to nobody.)
        AVAILABLE.notify_all();
        FRONT_MS.store(queue.front_ms(), Ordering::Relaxed);
    }
}

/// Workers that make passes over the screen alone, besides the others.
const SCREEN_WORKERS: usize = 2;

fn next(screens_only: bool) -> Arc<Pending> {
    let mut queue = QUEUE.lock().unwrap_or_else(|e| e.into_inner());
    loop {
        if let Some(p) = queue.pop(screens_only, slow_limit()) {
            FRONT_MS.store(queue.front_ms(), Ordering::Relaxed);
            return p;
        }
        queue = AVAILABLE.wait(queue).unwrap_or_else(|e| e.into_inner());
    }
}

/// How many workers make pipelines: `asked` (`VICTORY_PIPELINE_WORKERS`, 1 to
/// 64), else two thirds of the logical processors, 2 to 16. They run below the
/// title's own threads, and a cold cache queues hundreds at once.
fn worker_count(asked: Option<usize>, processors: usize) -> usize {
    worker_count_for(asked, processors, false)
}

fn worker_count_for(asked: Option<usize>, processors: usize, limited_ram: bool) -> usize {
    match asked {
        Some(n) => n.clamp(1, 64),
        None if limited_ram => (processors * 3 / 4).clamp(2, 8),
        None => (processors * 2 / 3).clamp(2, 16),
    }
}

/// Starts the workers ([`worker_count`]) on first use.
fn workers() -> bool {
    static RUNNING: OnceLock<bool> = OnceLock::new();
    *RUNNING.get_or_init(|| {
        let mut running = false;
        let workers = worker_count_for(
            std::env::var("VICTORY_PIPELINE_WORKERS")
                .ok()
                .and_then(|v| v.trim().parse().ok()),
            std::thread::available_parallelism().map_or(2, |n| n.get()),
            crate::residency::limited_host_ram(),
        );
        let screens = if screens_first() {
            SCREEN_WORKERS.min(workers.saturating_sub(1))
        } else {
            0
        };
        tracing::info!(
            workers,
            screens,
            "pipeline workers (total including screen workers)"
        );
        WORKERS.store(workers - screens, Ordering::Relaxed);
        for i in 0..workers {
            running |= spawn_worker(i);
        }
        running
    })
}

/// Workers that take any pipeline (the rest, up to [`SCREEN_WORKERS`] more,
/// take passes over the screen alone).
static WORKERS: std::sync::atomic::AtomicUsize = std::sync::atomic::AtomicUsize::new(0);

/// Starts worker `i` (its slot in [`NOW_MAKING`]); whether it started.
fn spawn_worker(i: usize) -> bool {
    {
        {
            let screens_only = i >= WORKERS.load(Ordering::Relaxed);
            let spawned = std::thread::Builder::new()
                .name(format!("victory-pipelines-{i}"))
                .stack_size(victory_shader::emit::PIPELINE_STACK)
                .spawn(move || {
                    // Below the title's own threads (loading, recording),
                    // and the streaming one, which is below normal itself
                    // (`VICTORY_PIPELINE_LOWEST=0`: level with it, as before).
                    let lowest = !screens_only
                        && std::env::var_os("VICTORY_PIPELINE_LOWEST").is_none_or(|v| v != "0");
                    if !screens_only {
                        crate::cores::keep_off_the_frames_cores("victory-pipelines");
                    }
                    // SAFETY: a plain call on our own thread.
                    unsafe {
                        use windows::Win32::System::Threading::*;
                        let priority = if lowest {
                            THREAD_PRIORITY_LOWEST
                        } else {
                            THREAD_PRIORITY_BELOW_NORMAL
                        };
                        let _ = SetThreadPriority(GetCurrentThread(), priority);
                    }
                    loop {
                        let p = next(screens_only);
                        // SAFETY: a plain query of this thread.
                        let tid =
                            unsafe { windows::Win32::System::Threading::GetCurrentThreadId() };
                        *NOW_MAKING[i.min(NOW_MAKING.len() - 1)]
                            .lock()
                            .unwrap_or_else(|e| e.into_inner()) = Some(Making {
                            pipeline: p.clone(),
                            thread: tid,
                            since: Instant::now(),
                        });
                        let was_slow = p.was_slow.swap(false, Ordering::Relaxed);
                        p.make();
                        *NOW_MAKING[i.min(NOW_MAKING.len() - 1)]
                            .lock()
                            .unwrap_or_else(|e| e.into_inner()) = None;
                        if was_slow {
                            let mut queue = QUEUE.lock().unwrap_or_else(|e| e.into_inner());
                            queue.slow_now -= 1;
                            AVAILABLE.notify_all();
                        }
                        if WAITING.fetch_sub(1, Ordering::Relaxed) == 1 {
                            drained();
                        } else {
                            super::library::save_while_busy();
                        }
                    }
                });
            match spawned {
                Err(e) => {
                    tracing::warn!(error = %e, "no pipeline worker");
                    false
                }
                Ok(_) => true,
            }
        }
    }
}

/// What a worker is making, on which thread, since when.
struct Making {
    pipeline: Arc<Pending>,
    thread: u32,
    since: Instant,
}

/// What each worker is making ([`stalled`], [`reap`]).
static NOW_MAKING: [Mutex<Option<Making>>; 80] = [const { Mutex::new(None) }; 80];

/// Whether the thread with id `tid` has ended (or is no more).
fn ended(tid: u32) -> bool {
    use windows::Win32::Foundation::{CloseHandle, STILL_ACTIVE};
    use windows::Win32::System::Threading::{
        GetExitCodeThread, OpenThread, THREAD_QUERY_LIMITED_INFORMATION,
    };
    // SAFETY: plain queries of a thread of this process, its handle closed.
    unsafe {
        let Ok(thread) = OpenThread(THREAD_QUERY_LIMITED_INFORMATION, false, tid) else {
            return true;
        };
        let mut code = 0u32;
        let ok = GetExitCodeThread(thread, &mut code).is_ok();
        let _ = CloseHandle(thread);
        ok && code != STILL_ACTIVE.0 as u32
    }
}

/// The names the title's shader containers carry (`CS_..._1234abcd`), for
/// the log: printable runs of a stage prefix, an underscore and more.
fn names(p: &Pending) -> Vec<String> {
    let mut found: Vec<String> = Vec::new();
    for shader in &p.shaders {
        for name in super::container_names(&shader.container) {
            if !found.contains(&name) {
                found.push(name);
            }
        }
    }
    found
}

/// Pipelines whose worker ended while making them (a stack overflow in the
/// host's compiler ends a thread under Wine without an exception anyone can
/// catch): made once more on a thread with [`RESCUE_STACK`] ([`rescue`]), and the
/// worker started again. A pipeline whose second making ends its thread too is
/// failed, so draws go without it at once and no frame waits for it, and noted,
/// so no later run makes it. Before this, the pipeline stayed "being made" for
/// good, and every frame that drew with it waited the whole half second (run 6:
/// 500 ms of each 525 ms frame); then it was failed at the first death, and its
/// dispatch dropped (#39: `CS_Prop_BatchNoCull` under Proton, right before the
/// title's write to 0 at +0x23cf683).
fn reap() {
    for (i, slot) in NOW_MAKING.iter().enumerate() {
        let dead = {
            let mut slot = slot.lock().unwrap_or_else(|e| e.into_inner());
            match slot.as_ref() {
                Some(m) if m.since.elapsed() > Duration::from_secs(2) && ended(m.thread) => {
                    slot.take()
                }
                _ => None,
            }
        };
        let Some(m) = dead else { continue };
        let p = &m.pipeline;
        if p.was_slow.load(Ordering::Relaxed) {
            let mut queue = QUEUE.lock().unwrap_or_else(|e| e.into_inner());
            queue.slow_now = queue.slow_now.saturating_sub(1);
        }
        let _ = WAITING.fetch_update(Ordering::Relaxed, Ordering::Relaxed, |w| {
            Some(w.saturating_sub(1))
        });
        let again = rescues() && !p.rescued.swap(true, Ordering::AcqRel) && rescue(p.clone());
        tracing::warn!(
            pipeline = %hashes(p),
            names = ?names(p),
            key = %p.key,
            thread = m.thread,
            after_ms = m.since.elapsed().as_millis() as u64,
            again,
            "a pipeline worker ended while making a pipeline (a stack overflow in the host's compiler?): \
             made again on a thread with a larger stack if `again` (VICTORY_PIPELINE_RESCUE=0: not), \
             and the worker is started again"
        );
        if !again {
            give_up(p);
        }
        spawn_worker(i);
    }
    let gone: Vec<Making> = {
        let mut rescuing = RESCUING.lock().unwrap_or_else(|e| e.into_inner());
        let (gone, alive) = std::mem::take(&mut *rescuing)
            .into_iter()
            .partition(|m| m.pipeline.made.get().is_some() || ended(m.thread));
        *rescuing = alive;
        gone
    };
    for m in gone {
        if m.pipeline.made.get().is_none() {
            tracing::warn!(
                pipeline = %hashes(&m.pipeline),
                names = ?names(&m.pipeline),
                key = %m.pipeline.key,
                after_ms = m.since.elapsed().as_millis() as u64,
                "making a pipeline ended its thread again, with a stack of 4 GiB: \
                 its draws and dispatches go without it, later runs leave it out (VICTORY_REFUSED_RETRY=1: tried again)"
            );
            give_up(&m.pipeline);
        }
    }
}

/// The stack of the thread that makes a pipeline again after its worker ended ([`rescue`]):
/// reserved only, its pages committed as they are used. vkd3d-proton converts DXIL
/// recursively over its control flow, and one compute program used all 256 MiB of
/// a worker's ([`victory_shader::emit::PIPELINE_STACK`]).
const RESCUE_STACK: usize = 4 << 30;

/// Pipelines being made again on a thread of their own ([`rescue`]), for [`reap`].
static RESCUING: Mutex<Vec<Making>> = Mutex::new(Vec::new());

/// Whether a pipeline whose worker ended is made again ([`rescue`]); `VICTORY_PIPELINE_RESCUE=0`: not.
fn rescues() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var_os("VICTORY_PIPELINE_RESCUE").is_none_or(|v| v != "0"))
}

/// Makes `p` again on a thread with [`RESCUE_STACK`]; whether that thread started.
fn rescue(p: Arc<Pending>) -> bool {
    rescue_with(p, |p| HostPipeline::new(&p.shaders, p.graphics.as_deref()))
}

fn rescue_with(
    p: Arc<Pending>,
    build: impl FnOnce(&Pending) -> Option<HostPipeline> + Send + 'static,
) -> bool {
    let (tell, told) = std::sync::mpsc::channel();
    let pipeline = p.clone();
    let started = std::thread::Builder::new()
        .name("victory-pipeline-rescue".to_owned())
        .stack_size(RESCUE_STACK)
        .spawn(move || {
            // SAFETY: a plain query of this thread.
            let _ = tell.send(unsafe { windows::Win32::System::Threading::GetCurrentThreadId() });
            let made = catch_unwind(AssertUnwindSafe(|| build(&pipeline))).unwrap_or(None);
            let _ = pipeline.made.set(made);
            let (lock, done) = &DONE;
            let _held = lock.lock().unwrap_or_else(|e| e.into_inner());
            done.notify_all();
        });
    if started.is_err() {
        return false;
    }
    let Ok(thread) = told.recv() else {
        return false;
    };
    RESCUING
        .lock()
        .unwrap_or_else(|e| e.into_inner())
        .push(Making {
            pipeline: p,
            thread,
            since: Instant::now(),
        });
    true
}

/// `p` is not made: its draws and dispatches go without it, no one waits for it, and no
/// later run makes it.
fn give_up(p: &Pending) {
    p.failed.store(true, Ordering::Release);
    super::library::note_refused(&p.key, &hashes(p));
    let (lock, done) = &DONE;
    let _held = lock.lock().unwrap_or_else(|e| e.into_inner());
    done.notify_all();
}

/// A wait used up what was left of the frame's budget and `p` is still not
/// made: said, at most every 2 s, with what the workers are making, so a
/// pipeline that nobody makes (or whose making does not end) is named.
fn stalled(p: &Pending, waited: Duration) {
    static LAST: Mutex<Option<Instant>> = Mutex::new(None);
    {
        let mut last = LAST.lock().unwrap_or_else(|e| e.into_inner());
        if last.is_some_and(|t| t.elapsed() < Duration::from_secs(2)) {
            return;
        }
        *last = Some(Instant::now());
    }
    let workers: Vec<String> = NOW_MAKING
        .iter()
        .enumerate()
        .filter_map(|(i, w)| {
            let w = w.lock().unwrap_or_else(|e| e.into_inner());
            w.as_ref().map(|m| {
                format!(
                    "{i}: {} on thread {} for {} ms",
                    hashes(&m.pipeline),
                    m.thread,
                    m.since.elapsed().as_millis()
                )
            })
        })
        .collect();
    let queued = {
        let q = QUEUE.lock().unwrap_or_else(|e| e.into_inner());
        format!(
            "screen {}, requested {}, early {}, slow {} ({} of them being made)",
            q.screen.len(),
            q.requested.len(),
            q.early.len(),
            q.slow.len(),
            q.slow_now
        )
    };
    tracing::warn!(
        pipeline = %hashes(p),
        key = %p.key,
        screen = p.screen,
        queue_state = p.queue_state.load(Ordering::Relaxed),
        waited_ms = waited.as_millis() as u64,
        waiting = WAITING.load(Ordering::Relaxed),
        %queued,
        making = ?workers,
        "a pipeline waited for the whole of the frame's budget and is not made"
    );
}

/// The most pipelines waiting at once since the workers last ran out.
static PEAK: AtomicU64 = AtomicU64::new(0);

/// The workers ran out of work: logged after a batch of 10 or more, and
/// the cache saved (at most every 20 s).
fn drained() {
    use super::blobs;
    use super::library::EARLY;
    let (made, loaded) = if blobs::enabled() {
        (
            blobs::MADE.load(Ordering::Relaxed),
            blobs::LOADED.load(Ordering::Relaxed),
        )
    } else {
        (
            super::library::MADE.load(Ordering::Relaxed),
            super::library::LOADED.load(Ordering::Relaxed),
        )
    };
    if PEAK.swap(0, Ordering::Relaxed) >= 10 {
        tracing::info!(
            made,
            loaded,
            released_unasked = blobs::RELEASED.load(Ordering::Relaxed),
            started_early = EARLY.load(Ordering::Relaxed),
            "host pipelines all made"
        );
    }
    super::library::save(false);
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Real names of this build's shaders: each group takes its own, and leaves
    /// the passes that read or keep the effect's data.
    #[test]
    fn effect_groups_take_their_shaders_by_name() {
        let all = |_: &str| true;
        let group = |stage, name| skipped_group(&[(stage, name)], all).map(|g| g.switch);
        assert_eq!(
            group("mesh", "MS_VS_CascadeShadows_draw_1a2b3c4d"),
            Some("VICTORY_SKIP_SHADOWS")
        );
        assert_eq!(
            group("pixel", "PS_CascadeShadows_texture_alpha"),
            Some("VICTORY_SKIP_SHADOWS")
        );
        // The screen pass that reads the shadow maps stays (the maps read as empty).
        assert_eq!(group("pixel", "PS_ShadowRender_CSM_ST_SOFT16"), None);
        assert_eq!(
            group("pixel", "PS_PropFoliageDeferred_ColorPass"),
            Some("VICTORY_SKIP_VEGETATION")
        );
        assert_eq!(
            group("mesh", "MS_VS_OctaSLODWind"),
            Some("VICTORY_SKIP_DISTANT")
        );
        assert_eq!(
            group("pixel", "PS_ImposterDeferredLodNC"),
            Some("VICTORY_SKIP_DISTANT")
        );
        assert_eq!(
            group("pixel", "PS_MirrorReflectionDeferredTextured"),
            Some("VICTORY_SKIP_REFLECTIONS")
        );
        for name in [
            "water_shading:CS_TransmissionVolumetrics_ClearTiles_3020842c_Wrapped",
            "water_shading:CS_TransmissionVolumetrics_GenerateTiles_e21fc394_Wrapped",
            "water_shading:CS_TransmissionVolumetrics_Tiled_ff333313_Wrapped",
            "water_shading:CS_TransmissionVolumetrics_Tiled_LocalLights_ff333313_Wrapped",
            "water_shading:CS_TransmissionVolumetricsTemporal_Tiled_60c4612a_Wrapped",
            "water_shading:CS_TransmissionVolumetricsSubmerged_bbfb2953_Wrapped",
            "CS_TransmissionVolumetrics_Tiled_ff333313_Wrapped",
        ] {
            assert_eq!(group("compute", name), None, "{name}");
        }
        assert_eq!(
            group("compute", "CS_ResolveVolumetrics"),
            Some("VICTORY_SKIP_VOLUMETRICS")
        );
        assert_eq!(
            group("pixel", "PS_FogCompositeTemporal"),
            Some("VICTORY_SKIP_VOLUMETRICS")
        );
        assert_eq!(
            group("compute", "CS_UpdateParticles"),
            Some("VICTORY_SKIP_PARTICLES")
        );
        assert_eq!(
            group("pixel", "PS_MirrorReflectionDeferredDecalTextured"),
            Some("VICTORY_SKIP_REFLECTIONS")
        );
        assert_eq!(
            group("pixel", "PS_DeferredDecalTextured"),
            Some("VICTORY_SKIP_DECALS")
        );
        // Draw-only groups leave the compute passes that keep the effect's data.
        assert_eq!(group("compute", "CS_UpdateDecals"), None);
        assert_eq!(group("compute", "CS_Grass_BatchCull"), None);
        // Everything else, and every group whose switch is off, is made as before.
        assert_eq!(group("pixel", "PS_ApplyFog"), None);
        assert!(
            skipped_group(&[("mesh", "MS_VS_CascadeShadows_draw")], |s| s
                == "VICTORY_SKIP_DECALS")
            .is_none()
        );
    }

    #[test]
    fn initialization_producers_are_started_early_without_classifying_recurring_skinning() {
        let pending = |stage: &'static str, text: &[u8]| {
            // Real containers identify their stage. Keep the synthetic
            // containers distinct too: the shader factory deduplicates bytes.
            let data = [stage.as_bytes(), b":", text].concat();
            Pending::new(vec![super::super::shader(stage, &data)], None)
        };
        let name = b"CS_ComputeBlendshapeMappings";
        let p = pending("compute", name);
        assert!(p.required_initialization && p.scene_input && p.screen);
        assert!(!pending("pixel", name).required_initialization);
        assert!(!pending("compute", b"CS_PedStandardSkinning_0").required_initialization);
    }

    #[cfg(feature = "diagnostics")]
    #[test]
    fn an_intentionally_skipped_pipeline_reports_its_reason() {
        let mut pending = Pending::new(Vec::new(), None);
        assert_eq!(missing(&pending).as_deref(), Some("being made"));
        pending.left_out = Some("sample pass disabled");
        let pending = Arc::new(pending);
        assert!(ready(&pending).is_none());
        assert_eq!(pending.queue_state.load(Ordering::Relaxed), NOT_QUEUED);
        assert_eq!(missing(&pending).as_deref(), pending.left_out);
    }

    #[test]
    fn first_initialization_dispatch_waits_for_the_compiler_past_the_frame_budget() {
        let mut p = Pending::new(Vec::new(), None);
        p.required_initialization = true;
        // A worker has already claimed this pipeline, but its driver compile
        // has not finished. No real GPU or proprietary shader is needed.
        p.queue_state.store(MAKING, Ordering::Relaxed);
        let p = Arc::new(p);
        let entered = std::sync::Barrier::new(2);
        let (release, gate) = std::sync::mpsc::channel();
        let (returned, result) = std::sync::mpsc::channel();
        std::thread::scope(|scope| {
            let worker = p.clone();
            let worker_entered = &entered;
            scope.spawn(move || {
                worker.make_with(|| {
                    worker_entered.wait();
                    gate.recv().unwrap();
                    None
                });
            });
            entered.wait();
            scope.spawn(|| returned.send(ready(&p).is_some()).unwrap());
            // The default frame budget is 500 ms. The dispatch must still
            // be waiting after that budget, rather than returning pending.
            let early = result.recv_timeout(Duration::from_millis(650));
            release.send(()).unwrap();
            assert!(matches!(
                early,
                Err(std::sync::mpsc::RecvTimeoutError::Timeout)
            ));
            assert!(!result.recv_timeout(Duration::from_secs(10)).unwrap());
        });
        assert!(p.made.get().is_some());
        assert!(!p.reported_pending.load(Ordering::Relaxed));
    }

    #[test]
    fn worker_count_follows_the_processors_and_the_switch() {
        assert_eq!(worker_count(None, 1), 2);
        assert_eq!(worker_count(None, 24), 16);
        assert_eq!(worker_count(None, 64), 16);
        assert_eq!(worker_count(Some(0), 24), 1);
        assert_eq!(worker_count(Some(20), 24), 20);
        assert_eq!(worker_count_for(None, 8, true), 6);
        assert_eq!(worker_count_for(None, 16, true), 8);
        assert_eq!(worker_count_for(None, 24, true), 8);
        assert_eq!(worker_count_for(Some(12), 8, true), 12);
    }

    /// A thread that ends while making a pipeline without unwinding (ExitThread: what a
    /// stack overflow in vkd3d-proton does under Wine) leaves it "being made". A second
    /// caller waits instead of making it too or waiting for ever; [`rescue_with`] makes it
    /// and wakes it, and a rescue that ends its thread too has [`reap`] give it up.
    #[test]
    fn a_pipeline_whose_maker_ended_is_made_again_or_given_up() {
        fn ends_its_thread(p: Arc<Pending>) {
            std::thread::spawn(move || {
                p.make_with(|| {
                    // SAFETY: ends this test thread, which holds nothing but `p`'s claim.
                    unsafe { windows::Win32::System::Threading::ExitThread(0) }
                })
            });
        }
        let waits_for = |p: &Arc<Pending>| {
            let (tell, told) = std::sync::mpsc::channel();
            let q = p.clone();
            std::thread::spawn(move || {
                q.make_with(|| panic!("the second caller must not make it too"));
                let _ = tell.send(q.made.get().is_some());
            });
            told
        };
        for rescue_ends_too in [false, true] {
            let mut p = Pending::new(Vec::new(), None);
            p.key = format!("rescue-test-{rescue_ends_too}");
            let p = Arc::new(p);
            ends_its_thread(p.clone());
            let started = Instant::now();
            while !p.building.load(Ordering::Acquire) && started.elapsed() < Duration::from_secs(10)
            {
                std::thread::yield_now();
            }
            let told = waits_for(&p);
            assert!(
                told.recv_timeout(Duration::from_millis(300)).is_err(),
                "the second caller waits"
            );
            assert!(rescue_with(p.clone(), move |_| {
                if rescue_ends_too {
                    // SAFETY: as above, the rescue thread.
                    unsafe { windows::Win32::System::Threading::ExitThread(0) }
                }
                None
            }));
            if rescue_ends_too {
                let started = Instant::now();
                while !p.failed.load(Ordering::Acquire)
                    && started.elapsed() < Duration::from_secs(10)
                {
                    reap();
                    std::thread::sleep(Duration::from_millis(20));
                }
                assert!(
                    p.failed.load(Ordering::Acquire),
                    "given up once the rescue ended too"
                );
                assert_eq!(told.recv_timeout(Duration::from_secs(10)), Ok(false));
            } else {
                assert_eq!(
                    told.recv_timeout(Duration::from_secs(10)),
                    Ok(true),
                    "made by the rescue"
                );
                assert!(!p.failed.load(Ordering::Acquire));
            }
        }
    }

    /// A first use queues the pipeline and, within the budget, gets the
    /// worker's answer (here: no host pipeline for no shaders).
    #[test]
    fn first_use_is_made_by_a_worker() {
        let p = Arc::new(Pending::new(Vec::new(), None));
        assert!(ready(&p).is_none());
        assert_ne!(p.queue_state.load(Ordering::Relaxed), NOT_QUEUED);
        let started = Instant::now();
        while p.made.get().is_none() && started.elapsed() < Duration::from_secs(10) {
            std::thread::yield_now();
        }
        assert!(matches!(p.made.get(), Some(None)));
    }

    /// A panic inside a build must not take the worker thread with it, nor
    /// leave the queue entry open for ever.
    #[test]
    fn a_panicking_pipeline_is_refused_and_the_worker_continues() {
        let bad = Arc::new(Pending::new(Vec::new(), None));
        let good = Arc::new(Pending::new(Vec::new(), None));
        let failed = bad.clone();
        let next = good.clone();
        let worker = std::thread::spawn(move || {
            failed.make_with(|| panic!("synthetic pipeline build panic"));
            next.make_with(|| None);
        });

        worker.join().expect("the pipeline worker should survive");
        assert!(matches!(bad.made.get(), Some(None)));
        assert!(matches!(good.made.get(), Some(None)));

        bad.make_with(|| panic!("the refused pipeline should stay complete"));
        assert!(matches!(bad.made.get(), Some(None)));
    }

    /// A pipeline left out on purpose (a ray-tracing resolve without the structure builder)
    /// is never queued, so never made: it is counted as left out, and named so, not as
    /// "being made" (some 630 indirect dispatches a frame were, in every gameplay frame).
    #[test]
    fn pipelines_left_out_are_counted_and_never_queued() {
        let mut p = Pending::new(Vec::new(), None);
        p.left_out = Some("shades ray-tracing hits without BVH, left out");
        let p = Arc::new(p);
        let before = LEFT_OUT.load(Ordering::Relaxed);
        assert!(ready(&p).is_none());
        assert!(ready(&p).is_none());
        assert!(!now(&p));
        assert_eq!(p.queue_state.load(Ordering::Relaxed), NOT_QUEUED);
        assert!(p.made.get().is_none());
        assert!(LEFT_OUT.load(Ordering::Relaxed) >= before + 2);
        #[cfg(feature = "diagnostics")]
        assert_eq!(
            missing(&p).as_deref(),
            Some("left out on purpose: shades ray-tracing hits without BVH, left out")
        );
    }

    /// The heads' blend-shape map is a first-scene producer: started when the
    /// title creates its pipeline, first in the workers' queue, and its dispatch
    /// waits with the passes over the screen's budget, not the ordinary one.
    #[test]
    fn the_head_blend_shape_map_is_made_at_creation() {
        let shader = |hash: &str| {
            Arc::new(Shader {
                stage: "compute",
                hash: hash.to_owned(),
                container: Vec::new(),
                hair: false,
                video_draw: false,
                #[cfg(windows)]
                ambient: None,
                #[cfg(windows)]
                translated: OnceLock::new(),
            })
        };
        let head = Pending::new(vec![shader(HEAD_BLEND_SHAPE_MAP)], None);
        assert!(
            head.scene_input && head.screen,
            "made at creation, with the screen passes' budget"
        );
        let other = Pending::new(vec![shader("0123456789abcdef")], None);
        assert!(!other.scene_input && !other.screen);
    }

    #[test]
    fn pending_pipeline_is_recorded_for_the_next_launch() {
        let mut p = Pending::new(Vec::new(), None);
        p.key = "pending-pipeline-test".to_owned();
        // Simulate a worker that has taken the job but cannot finish it yet.
        p.queue_state.store(MAKING, Ordering::Relaxed);
        let p = Arc::new(p);

        assert!(!super::super::library::wanted_early(&p.key));
        // A compute pipeline is made at once on the asking thread when
        // dispatches wait for theirs (#1312/#243, `VICTORY_PIPELINE_COMPUTE_WAIT`,
        // the default; it has no shaders here, so nothing comes of it).
        assert!(ready(&p).is_none());
        if compute_waits() {
            assert!(p.made.get().is_some());
            return;
        }
        assert!(p.made.get().is_none());
        assert!(super::super::library::wanted_early(&p.key));
    }

    #[test]
    fn draws_promote_early_pipelines_without_claiming_them_twice() {
        let earlier = Arc::new(Pending::new(Vec::new(), None));
        let promoted = Arc::new(Pending::new(Vec::new(), None));
        let requested = Arc::new(Pending::new(Vec::new(), None));
        let mut queue = Queue::new();

        assert_eq!(queue.push(&earlier, EARLY), Some(true));
        assert_eq!(queue.push(&promoted, EARLY), Some(true));
        assert_eq!(queue.push(&requested, REQUESTED), Some(true));
        assert_eq!(queue.push(&promoted, REQUESTED), Some(false));
        assert_eq!(queue.push(&promoted, REQUESTED), None);

        assert!(Arc::ptr_eq(&queue.pop(false, 1).unwrap(), &requested));
        assert!(Arc::ptr_eq(&queue.pop(false, 1).unwrap(), &promoted));
        assert_eq!(queue.push(&promoted, REQUESTED), None);
        assert!(Arc::ptr_eq(&queue.pop(false, 1).unwrap(), &earlier));
        assert!(queue.pop(false, 1).is_none());
    }

    /// A wait is given up before it begins only when it cannot end within
    /// the budget: the pipeline was first asked for longer ago than that, or
    /// no worker has it and the front of the line has stood that long.
    #[test]
    fn a_wait_that_cannot_end_in_the_budget_is_not_begun() {
        let budget = Duration::from_millis(500);
        let (young, old) = (
            Some(Duration::from_millis(20)),
            Some(Duration::from_millis(501)),
        );
        // A first use on a warm cache: the front is young, the wait is kept.
        assert_eq!(skip_wait(false, young, Some(Duration::ZERO), budget), None);
        assert_eq!(skip_wait(false, None, None, budget), None);
        // In a worker's hands and asked for within the budget: kept, whatever the line.
        assert_eq!(skip_wait(true, old, young, budget), None);
        assert_eq!(skip_wait(true, old, Some(budget), budget), None);
        // Asked for longer ago than the budget: not begun, in hand or not.
        assert_eq!(skip_wait(true, young, old, budget), Some(Skip::Old));
        assert_eq!(skip_wait(false, None, old, budget), Some(Skip::Old));
        // No worker has it and the front has stood a budget: not begun, a first use too.
        assert_eq!(
            skip_wait(false, old, Some(Duration::ZERO), budget),
            Some(Skip::Behind)
        );
        assert_eq!(skip_wait(false, old, None, budget), Some(Skip::Behind));
        // A time never noted is "just now", not "long ago".
        assert_eq!(since(0, 10_000), None);
        assert_eq!(since(1, 601), Some(Duration::from_millis(600)));
        assert_eq!(since(700, 601), Some(Duration::ZERO));
        assert_eq!(skip_wait(true, None, since(0, 10_000), budget), None);
    }

    /// The front of the requested line is the oldest entry no worker took.
    #[test]
    fn the_front_of_the_line_is_the_oldest_requested_one() {
        let new = || Arc::new(Pending::new(Vec::new(), None));
        let (early, first, second) = (new(), new(), new());
        let mut queue = Queue::new();
        assert_eq!(queue.front_ms(), 0);
        assert_eq!(queue.push_as(&early, EARLY, false), Some(true));
        assert_eq!(queue.front_ms(), 0);
        assert_eq!(queue.push_as(&first, REQUESTED, false), Some(true));
        first.queued_ms.store(7, Ordering::Relaxed);
        assert_eq!(queue.push_as(&second, REQUESTED, false), Some(true));
        second.queued_ms.store(9, Ordering::Relaxed);
        assert_eq!(queue.front_ms(), 7);
        assert!(Arc::ptr_eq(&queue.pop(false, 1).unwrap(), &first));
        assert_eq!(queue.front_ms(), 9);
        assert!(Arc::ptr_eq(&queue.pop(false, 1).unwrap(), &second));
        assert_eq!(queue.front_ms(), 0);
        assert_eq!(early.queued_ms.load(Ordering::Relaxed), 0);
    }

    #[test]
    fn pipelines_known_to_take_long_leave_workers_for_the_others() {
        let new = || Arc::new(Pending::new(Vec::new(), None));
        let (long, longer, asked, quick) = (new(), new(), new(), new());
        let mut queue = Queue::new();
        for p in [&long, &longer, &asked] {
            assert_eq!(queue.push_as(p, EARLY, true), Some(true));
        }
        assert_eq!(queue.push_as(&quick, EARLY, false), Some(true));
        // The quick one first, then one long one at a time; one a draw asks
        // for waits for nobody.
        assert!(Arc::ptr_eq(&queue.pop(false, 1).unwrap(), &quick));
        assert!(Arc::ptr_eq(&queue.pop(false, 1).unwrap(), &long));
        assert!(queue.pop(false, 1).is_none());
        assert_eq!(queue.push_as(&asked, REQUESTED, true), Some(false));
        assert!(Arc::ptr_eq(&queue.pop(false, 1).unwrap(), &asked));
        assert!(!asked.was_slow.load(Ordering::Relaxed));
        assert!(queue.pop(false, 1).is_none());
        queue.slow_now -= 1;
        assert!(Arc::ptr_eq(&queue.pop(false, 1).unwrap(), &longer));
        assert!(queue.pop(false, 1).is_none());
    }

    /// A pipeline still being made waits the full budget in the first frame
    /// that waits for it, and `VICTORY_PIPELINE_WAIT_AGAIN_MS` in later ones.
    #[test]
    fn later_frames_wait_the_again_budget() {
        let full = Duration::from_millis(500);
        let again = Some(Duration::from_millis(8));
        assert_eq!(budget_for(0, 7, full, again), full);
        assert_eq!(budget_for(8, 7, full, again), full);
        assert_eq!(budget_for(8, 9, full, again), Duration::from_millis(8));
        assert_eq!(budget_for(8, 9, full, None), full);
    }

    /// Passes over the screen go before all others, and workers of their own
    /// take nothing else.
    #[test]
    fn passes_over_the_screen_go_first() {
        let of = |screen| {
            let mut p = Pending::new(Vec::new(), None);
            p.screen = screen;
            Arc::new(p)
        };
        let (world, screen) = (of(false), of(true));
        let mut queue = Queue::new();
        assert_eq!(queue.push(&world, REQUESTED), Some(true));
        assert_eq!(queue.push(&screen, REQUESTED), Some(true));
        assert!(Arc::ptr_eq(&queue.pop(true, 1).unwrap(), &screen));
        assert!(queue.pop(true, 1).is_none());
        assert!(Arc::ptr_eq(&queue.pop(false, 1).unwrap(), &world));
    }

    #[test]
    fn dead_rt_container_matcher_skips_only_rt_passes_and_never_non_rt_skinning() {
        assert_eq!(
            dead_rt_kind(b"..\0CSComputeSkinningRigidVelocity_1c34db0a_Wrapped\0.."),
            Some(DeadRtKind::Skin)
        );
        assert_eq!(
            dead_rt_kind(b"..\0CSComputeSkinningTreeAnimVelocity_a1b2c3d4_Wrapped\0.."),
            Some(DeadRtKind::Skin)
        );
        assert_eq!(
            dead_rt_kind(b"..\0CSComputeSkinningPedSecMotionVelocity_deadbeef_Wrapped\0.."),
            Some(DeadRtKind::Skin)
        );
        assert_eq!(
            dead_rt_kind(b"..\0CSGenerateHairVB_c88a8f19_Wrapped\0.."),
            Some(DeadRtKind::Hair)
        );

        // Non-RT raster/cloth skinning passes must NEVER match.
        assert_eq!(
            dead_rt_kind(b"..\0CS_PedStandardSkinning_3_00aa11bb_Wrapped\0.."),
            None
        );
        assert_eq!(
            dead_rt_kind(b"..\0CS_PosOnlyLodSkinning_01234567_Wrapped\0.."),
            None
        );
        assert_eq!(dead_rt_kind(b"..\0computeclothSkinning\0.."), None);
        assert_eq!(dead_rt_kind(b"..\0PS_PedSkin_0001\0.."), None);

        // BVH trace passes match, while Voxels / Fallback / TemporalResolve NEVER match.
        assert_eq!(
            dead_rt_kind(b"..\0CS_ScreenProbes_TraceRays_RayBinning_BVH_Mixed\0.."),
            Some(DeadRtKind::ProbeTraceBvh)
        );
        assert_eq!(
            dead_rt_kind(b"..\0CS_ScreenProbes_TraceRays_Voxels\0.."),
            None
        );
        assert_eq!(
            dead_rt_kind(b"..\0CS_ScreenProbes_TraceRays_Fallback\0.."),
            None
        );
        assert_eq!(
            dead_rt_kind(b"..\0CS_ScreenProbes_TemporalResolve_a911b49c_Wrapped\0.."),
            None
        );
        assert_eq!(
            dead_rt_kind(b"..\0CS_RaytraceVBuffer_ShaderBinning_WithFar\0.."),
            Some(DeadRtKind::RaytraceVBuffer)
        );
        assert_eq!(
            dead_rt_kind(b"..\0CS_RaytraceVBuffer_Voxels_RayBinning\0.."),
            None
        );
        assert_eq!(dead_rt_kind(b"..\0CS_RaytraceVBuffer_Fallback\0.."), None);

        // Primary gather-copy is classified separately (opt-in only).
        assert_eq!(
            dead_rt_kind(b"..\0CS_Primary_GatherCopy_00112233_Wrapped\0.."),
            Some(DeadRtKind::PrimaryGatherCopy)
        );
    }

    #[test]
    fn dead_rt_policy_is_opt_in_independent_and_blocked_when_builder_is_on() {
        use std::ffi::OsStr;
        let s = OsStr::new;

        assert_eq!(
            DeadRtPolicy::from_env(None, None, None),
            DeadRtPolicy {
                skip_dead: false,
                skip_gather_copy: false,
            }
        );
        assert_eq!(
            DeadRtPolicy::from_env(Some(s("0")), Some(s("0")), Some(s("0"))),
            DeadRtPolicy {
                skip_dead: false,
                skip_gather_copy: false,
            }
        );
        assert_eq!(
            DeadRtPolicy::from_env(None, Some(s("1")), None),
            DeadRtPolicy {
                skip_dead: true,
                skip_gather_copy: false,
            }
        );
        assert_eq!(
            DeadRtPolicy::from_env(None, None, Some(s("1"))),
            DeadRtPolicy {
                skip_dead: false,
                skip_gather_copy: true,
            }
        );
        assert_eq!(
            DeadRtPolicy::from_env(Some(s("0")), Some(s("1")), Some(s("1"))),
            DeadRtPolicy {
                skip_dead: true,
                skip_gather_copy: true,
            }
        );
        assert_eq!(
            DeadRtPolicy::from_env(Some(s("1")), Some(s("1")), Some(s("1"))),
            DeadRtPolicy {
                skip_dead: false,
                skip_gather_copy: false,
            }
        );
    }

    #[test]
    fn dead_rt_policy_gates_pending_pipelines_by_stage_and_opt_in() {
        let shader = |stage: &'static str, name: &[u8]| {
            Arc::new(Shader {
                stage,
                hash: "1122334455667788".to_owned(),
                container: name.to_vec(),
                hair: false,
                video_draw: false,
                ambient: None,
                translated: OnceLock::from(None),
            })
        };
        let skip_dead_only = DeadRtPolicy {
            skip_dead: true,
            skip_gather_copy: false,
        };
        let gather_only = DeadRtPolicy {
            skip_dead: false,
            skip_gather_copy: true,
        };
        let default_off = DeadRtPolicy {
            skip_dead: false,
            skip_gather_copy: false,
        };

        let rt_skin = Pending::new_with(
            vec![shader("compute", b"CSComputeSkinningRigidVelocity_1")],
            None,
            skip_dead_only,
        );
        assert!(rt_skin.left_out.is_some());

        let non_compute = Pending::new_with(
            vec![shader("vertex", b"CSComputeSkinningRigidVelocity_1")],
            None,
            skip_dead_only,
        );
        assert_eq!(non_compute.left_out, None);

        let ped_skin = Pending::new_with(
            vec![shader("compute", b"CS_PedStandardSkinning_3")],
            None,
            skip_dead_only,
        );
        assert_eq!(ped_skin.left_out, None);

        let gather_without_opt_in = Pending::new_with(
            vec![shader("compute", b"CS_Primary_GatherCopy_1")],
            None,
            skip_dead_only,
        );
        assert_eq!(gather_without_opt_in.left_out, None);

        let gather_independent = Pending::new_with(
            vec![shader("compute", b"CS_Primary_GatherCopy_1")],
            None,
            gather_only,
        );
        assert!(gather_independent.left_out.is_some());

        let rt_skin_under_gather_only = Pending::new_with(
            vec![shader("compute", b"CSComputeSkinningRigidVelocity_1")],
            None,
            gather_only,
        );
        assert_eq!(rt_skin_under_gather_only.left_out, None);

        let rt_skin_default = Pending::new_with(
            vec![shader("compute", b"CSComputeSkinningRigidVelocity_1")],
            None,
            default_off,
        );
        assert_eq!(rt_skin_default.left_out, None);
    }
}
