//! Translated shaders kept on disk (decision 0003): under the configured
//! cache folder, keyed by the container's content and by the translator
//! (the BLAKE3 of its sources) and its settings, so a changed translator
//! never serves an old translation. Entries go through
//! `victory-pipeline`'s content-addressed cache, which writes them
//! atomically; an entry that does not read back is translated again.
//!
//! The entry is our own encoding of [`HostShader`]: a field added to it
//! must be added to `encode` and `decode` too (entries of older builds
//! are ignored anyway).

use std::path::PathBuf;
use std::sync::OnceLock;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};

use victory_pipeline::{Cache, Converter};
use victory_shader::emit::{HostShader, StaticSampler, UserData};
use victory_shader::resource::RootIndexedView;
use victory_shader::{HwStage, RootType};

static CACHE: OnceLock<Cache> = OnceLock::new();
static HITS: AtomicU64 = AtomicU64::new(0);
static MISSES: AtomicU64 = AtomicU64::new(0);

/// Keeps translated shaders in `dir` from now on.
pub fn use_shader_cache(dir: PathBuf) {
    #[cfg(windows)]
    crate::pipeline::samplers::use_folder(dir.with_file_name("pipelines"));
    match Cache::open(dir) {
        Ok(cache) => {
            let _ = CACHE.set(cache);
        }
        Err(e) => tracing::warn!(error = %e, "no shader cache"),
    }
}

/// Shaders found in the cache and translated since the start.
pub(crate) fn counts() -> (u64, u64) {
    (HITS.load(Ordering::Relaxed), MISSES.load(Ordering::Relaxed))
}

/// What identifies a translation beside its container: the translator
/// (the BLAKE3 of its sources, `build.rs`), the settings it runs with, and
/// what it was told of the host. Not our executable: a rebuild of anything
/// else used to translate every shader again.
fn build() -> [u8; 32] {
    static FIXED: OnceLock<Vec<u8>> = OnceLock::new();
    let fixed = FIXED.get_or_init(|| {
        let limit = victory_shader::emit::loop_limit();
        if limit != victory_shader::emit::DEFAULT_LOOP_LIMIT {
            tracing::warn!(
                limit,
                "VICTORY_SHADER_LOOP_LIMIT: translated loops stop sooner"
            );
        }
        let mut bytes = env!("VICTORY_TRANSLATOR").as_bytes().to_vec();
        bytes.extend_from_slice(&limit.to_le_bytes());
        // Which group barriers wait is part of the translation too.
        bytes.push(victory_shader::emit::group_sync());
        // So are the switches that pick the form of a wave64 program:
        // without them here a run with `VICTORY_WAVE_WIDE=0` was
        // served the translations an earlier run of the same
        // executable had cached with the switch unset.
        for name in [
            "VICTORY_WAVE_WIDE",
            "VICTORY_WAVE_WIDE_ONLY",
            "VICTORY_WATER_VOLUME_PORTALS",
            "VICTORY_WAVE_DEEP_SKIPS",
            "VICTORY_WAVE_OWN_BITS",
            "VICTORY_WAVE_LOCAL",
            "VICTORY_LANE_SPLIT",
            "VICTORY_LDS_WRITE_ONLY_OK",
            "VICTORY_F16_NEAREST",
            "VICTORY_FILTER_3D",
            "VICTORY_HELPER_OWN",
            "VICTORY_FIRSTLANE_OWN",
            "VICTORY_FIRST_HALF",
            "VICTORY_STRICT_JOINS",
            "VICTORY_MESH_OUTPUT_STRICT",
            "VICTORY_BVH_FENCES",
            "VICTORY_BVH_BOUNDS",
            "VICTORY_BVH_MISS",
            "VICTORY_NAN_SCRUB",
            "VICTORY_THREAD_TICKET",
            "VICTORY_LDS_LOOP_ATOMICS",
            "VICTORY_LDS_BOUNDS",
            // (Neptune 13af2d45) The NaN guard on colour exports and typed stores.
            "VICTORY_NAN_GUARD",
            "VICTORY_LDS_BOUNDS_EXEMPT",
            // The paired Wave64 form (see CREDITS.md).
            "VICTORY_WAVE64_PAIRED",
            "VICTORY_PAIRED_EXCLUDE",
        ] {
            bytes.extend_from_slice(name.as_bytes());
            bytes.push(b'=');
            // The paired form's settings are keyed per program instead ([`host_shader`],
            // `paired_key`): here as if unset, so the caches made with them unset stay valid.
            let per_program = matches!(name, "VICTORY_WAVE64_PAIRED" | "VICTORY_PAIRED_EXCLUDE");
            if let Some(value) = std::env::var_os(name)
                && !per_program
            {
                bytes.extend_from_slice(value.as_encoded_bytes());
            }
            bytes.push(0);
        }
        // So is whether pixel programs keep the console's early depth test
        // (`VICTORY_EARLY_DEPTH=1`): only while it is on, so that the
        // translations cached without it are still served without it.
        if victory_shader::emit::early_depth() {
            tracing::info!(
                "VICTORY_EARLY_DEPTH=1: pixel programs whose console code tests depth before them get the host's early depth-stencil test"
            );
            bytes.extend_from_slice(b"VICTORY_EARLY_DEPTH=1");
            bytes.push(0);
        }
        // The defrag translation and LDS flag-region lowering are both
        // enabled unless their switch is exactly "0".
        for name in ["VICTORY_DEFRAG", "VICTORY_LDS_FLAGS"] {
            bytes.push(u8::from(std::env::var_os(name).is_none_or(|v| v != "0")));
        }
        // And the sampled marks (`VICTORY_SAMPLED_MARKS=1`), only while they are on: texture
        // reads mark their slot in those translations. Without this a cache made without them
        // served unmarked shaders, no slot was ever marked, and `VICTORY_SAMPLED_EVICT=1` took
        // textures still on screen for unread.
        if victory_shader::emit::sampled_marks_on() {
            bytes.extend_from_slice(b"VICTORY_SAMPLED_MARKS=1");
            bytes.push(0);
        }
        // And the NaN scrub (`VICTORY_NAN_SCRUB=1`), only while it is on, as above.
        if std::env::var_os("VICTORY_NAN_SCRUB").is_some_and(|v| v == "1") {
            bytes.extend_from_slice(b"VICTORY_NAN_SCRUB=1");
            bytes.push(0);
        }
        // And which clean-up passes ran over the translated code.
        bytes.extend_from_slice(&victory_shader::emit::shader_opt().to_le_bytes());
        // Renderer port 5 (`VICTORY_PORT_CBV=1`): constant buffers read as raw
        // bytes. Only when on, so the translations cached without it keep
        // their key.
        if victory_shader::emit::constants_raw() {
            bytes.extend_from_slice(b"VICTORY_PORT_CBV=1");
        }
        // Ray-tracing node tests answering no hit (`VICTORY_BVH_NO_HIT=1`,
        // opt-in; off by default and never active with `VICTORY_BVH_BUILDER=1`).
        // Keyed only when active so default full-traversal caches stay valid.
        if victory_shader::emit::bvh_no_hit() {
            bytes.extend_from_slice(b"VICTORY_BVH_NO_HIT=1\0");
        }
        bytes
    });
    let mut hash = blake3::Hasher::new();
    hash.update(fixed);
    for value in victory_shader::emit::host_settings() {
        hash.update(&value.to_le_bytes());
    }
    *hash.finalize().as_bytes()
}

/// The fingerprint for this host and the current translator.
pub(crate) fn translation() -> [u8; 32] {
    // The view heap's null slot differs by host GPU. Probe it before
    // reading the host settings, so a cached shader has the right clamp.
    crate::descriptor::host::probe_view_limit();
    build()
}

/// Puts the translation of `container` into the cache before any title asks
/// for it (`victory shaders`): whether it was there already, or why it does
/// not translate. The host is opened first, as a run does: what the card
/// can do decides the form of some programs.
pub fn precompile(container: &[u8]) -> Result<bool, String> {
    let _ = crate::host::host();
    let misses = MISSES.load(Ordering::Relaxed);
    host_shader(container)?;
    // (Counts other threads' misses too: the caller only adds them up.)
    Ok(MISSES.load(Ordering::Relaxed) == misses)
}

/// The translation of a console shader container, from the cache when
/// there is one.
pub(crate) fn host_shader(container: &[u8]) -> Result<HostShader, String> {
    // (The container's name as run logs give it: for the settings that name
    // programs, and the wave policy and `VICTORY_WAVE_WHY` lines.)
    let translate = |c: &[u8]| {
        let hash = blake3::hash(c).to_hex();
        victory_shader::emit::with_shader(&hash[..16], || {
            victory_shader::emit::with_program(&hash[..16], || victory_shader::emit::translate(c))
        })
        .map_err(|e| e.to_string())
    };
    // A program the paired form's settings decide otherwise than by default has that in its key.
    let build = match paired_key(container) {
        None => translation(),
        Some(paired) => {
            let mut hash = blake3::Hasher::new();
            hash.update(&translation());
            hash.update(b"VICTORY_WAVE64_PAIRED per program");
            hash.update(&[paired]);
            *hash.finalize().as_bytes()
        }
    };
    let shader = match CACHE.get() {
        Some(cache) => cached(cache, &build, container, translate),
        None => translate(container),
    }?;
    // Its static samplers into the list every process makes them from.
    #[cfg(windows)]
    crate::pipeline::samplers::know(&shader.static_samplers);
    Ok(shader)
}

/// The paired Wave64 form's default programs: the water's surface. The same list as
/// `victory_shader::emit`'s `PAIRED_DEFAULT` (kept here so that this key's code is outside
/// the translator's sources, whose every change re-translates the whole cache).
// Keep the original cache baseline. The water SSR prepass must use the
// same alternate key that f062174 used, even now that it is a built-in default.
const PAIRED_CACHE_BASELINE: [&str; 3] = ["WaterPatch", "CullWaterPatches", "Classification_Water"];

/// For the cache's key: the paired-form settings' decision for `container` where it differs
/// from the historical cache baseline, `None` where it matches. Only wave64 compute programs on a host of 32-lane waves can take the form, so a
/// change of `VICTORY_WAVE64_PAIRED` or `VICTORY_PAIRED_EXCLUDE` translates again only the
/// programs it changes; the settings were in the key whole, so that every change of them (the
/// F1 menu's water row included) translated all 25,000 shaders again. As the translator reads
/// them (`emit::paired_wanted`, `paired_excluded`, `program_name`).
fn paired_key(container: &[u8]) -> Option<u8> {
    use victory_shader::{Container, FourCC, HwStage};
    if victory_shader::emit::host_settings()[0] != 32 {
        return None;
    }
    let c = Container::parse(container).ok()?;
    let dxil = c.part(FourCC::DXIL).or(c.part(FourCC::ACCC))?;
    let native = victory_shader::native_programs(dxil.data)
        .ok()?
        .into_iter()
        .find(|p| matches!(p.stage, HwStage::Vs | HwStage::Ps | HwStage::Cs | HwStage::Ms))?;
    if native.stage != HwStage::Cs || !native.wave64 {
        return None;
    }
    let parts: Vec<&[u8]> = c.parts.iter().map(|p| &p.data[..]).collect();
    paired_decision(&parts, std::env::var("VICTORY_WAVE64_PAIRED").ok().as_deref(), std::env::var("VICTORY_PAIRED_EXCLUDE").ok().as_deref())
}

/// [`paired_key`] from the container's parts and the two settings' values.
fn paired_decision(parts: &[&[u8]], paired: Option<&str>, exclude: Option<&str>) -> Option<u8> {
    let named = |b: u8| b.is_ascii_alphanumeric() || b == b'_';
    let name = parts.iter().find_map(|d| {
        let at = [&b"CS_"[..], b"PS_", b"VS_", b"MS_"].iter().filter_map(|p| d.windows(3).position(|w| w == *p)).min()?;
        let end = d[at..].iter().position(|&b| !named(b)).map_or(d.len(), |i| at + i);
        std::str::from_utf8(&d[at..end]).ok()
    });
    let baseline = name.is_some_and(|n| PAIRED_CACHE_BASELINE.iter().any(|p| n.contains(p)));
    let enabled = paired.is_none_or(|v| v != "0");
    let wanted = match paired.map(str::trim) {
        Some("all") | Some("1") => true,
        Some(list) if !list.is_empty() && list != "0" => {
            name.is_some_and(|n| list.split(',').map(str::trim).filter(|p| !p.is_empty()).any(|p| n.contains(p)))
        }
        _ => name.is_some_and(victory_shader::emit::uses_default_paired_wave64),
    };
    let excluded = exclude.is_some_and(|names| {
        names.split(',').map(str::trim).filter(|n| !n.is_empty()).any(|n| parts.iter().any(|d| d.windows(n.len()).any(|w| w == n.as_bytes())))
    });
    let now = enabled && wanted && !excluded;
    (now != baseline).then_some(u8::from(now))
}

/// The cache entry's converter: the build and the container in, the
/// encoded translation out. `ran` tells a miss from a hit.
struct Translate<F> {
    translate: F,
    ran: AtomicBool,
}

impl<F: Fn(&[u8]) -> Result<HostShader, String> + Send + Sync> Converter for Translate<F> {
    fn id(&self) -> &'static str {
        "shader.dxil"
    }
    fn version(&self) -> u32 {
        // The build fingerprint in the input does the versioning.
        1
    }
    fn convert(&self, input: &[u8]) -> anyhow::Result<Vec<u8>> {
        self.ran.store(true, Ordering::Relaxed);
        let shader = (self.translate)(&input[32..]).map_err(anyhow::Error::msg)?;
        Ok(encode(&shader))
    }
}

fn cached(
    cache: &Cache,
    build: &[u8; 32],
    container: &[u8],
    translate: impl Fn(&[u8]) -> Result<HostShader, String> + Send + Sync,
) -> Result<HostShader, String> {
    let input = [&build[..], container].concat();
    let converter = Translate {
        translate,
        ran: AtomicBool::new(false),
    };
    for _ in 0..2 {
        let path = cache
            .get_or_convert(&converter, &input)
            .map_err(|e| format!("{e:#}"))?;
        if let Some(shader) = std::fs::read(&path).ok().and_then(|b| decode(&b)) {
            let (counter, what) = if converter.ran.load(Ordering::Relaxed) {
                (&MISSES, "translated and cached")
            } else {
                (&HITS, "from the cache")
            };
            counter.fetch_add(1, Ordering::Relaxed);
            tracing::debug!(path = %path.display(), "shader {what}");
            return Ok(shader);
        }
        tracing::debug!(path = %path.display(), "unreadable shader cache entry; translating again");
        let _ = std::fs::remove_file(&path);
    }
    MISSES.fetch_add(1, Ordering::Relaxed);
    (converter.translate)(container)
}

const MAGIC: &[u8; 4] = b"VSH1";
const STAGES: [HwStage; 8] = [
    HwStage::Ls,
    HwStage::Hs,
    HwStage::Es,
    HwStage::Gs,
    HwStage::Vs,
    HwStage::Ps,
    HwStage::Ms,
    HwStage::Cs,
];

fn root_code(r: RootType) -> u32 {
    match r {
        RootType::Constants => 0,
        RootType::Descriptor => 1,
        RootType::Table => 2,
        RootType::ImmediateSampler => 3,
        RootType::ResourceHeap => 4,
        RootType::SamplerHeap => 5,
        RootType::Other(x) => 6 + x,
    }
}

fn root_type(code: u32) -> RootType {
    match code {
        0 => RootType::Constants,
        1 => RootType::Descriptor,
        2 => RootType::Table,
        3 => RootType::ImmediateSampler,
        4 => RootType::ResourceHeap,
        5 => RootType::SamplerHeap,
        x => RootType::Other(x - 6),
    }
}

/// Little-endian words and length-prefixed lists.
fn encode(s: &HostShader) -> Vec<u8> {
    let mut out = MAGIC.to_vec();
    let word = |out: &mut Vec<u8>, v: u32| out.extend(v.to_le_bytes());
    let stage = STAGES.iter().position(|&x| x == s.stage).unwrap_or(0) as u32;
    word(&mut out, stage);
    word(&mut out, s.dxil.len() as u32);
    out.extend(&s.dxil);
    word(&mut out, s.user_data.len() as u32);
    for u in &s.user_data {
        for v in [u.index, u32::from(u.slot), root_code(u.root), u.dword] {
            word(&mut out, v);
        }
    }
    word(&mut out, s.samplers.len() as u32);
    for sampler in &s.samplers {
        for &v in sampler {
            word(&mut out, v);
        }
    }
    word(&mut out, s.static_samplers.len() as u32);
    for t in &s.static_samplers {
        let [u, v, w] = t.address;
        let words = [
            t.filter,
            u,
            v,
            w,
            t.mip_lod_bias.to_bits(),
            t.max_anisotropy,
            t.comparison,
            t.border,
            t.min_lod.to_bits(),
            t.max_lod.to_bits(),
        ];
        for v in words {
            word(&mut out, v);
        }
    }
    for slots in [&s.root_cbvs, &s.root_srvs, &s.root_uavs] {
        word(&mut out, slots.len() as u32);
        out.extend(slots);
    }
    word(&mut out, s.root_indexed_views.len() as u32);
    for view in &s.root_indexed_views {
        for value in [
            u32::from(view.table_slot),
            u32::from(view.constant_slot),
            view.constant_dword,
            view.byte_offset,
            u32::from(view.shift),
        ] {
            word(&mut out, value);
        }
    }
    out
}

fn decode(bytes: &[u8]) -> Option<HostShader> {
    struct Reader<'a>(&'a [u8]);
    impl<'a> Reader<'a> {
        fn take(&mut self, n: usize) -> Option<&'a [u8]> {
            let (head, rest) = self.0.split_at_checked(n)?;
            self.0 = rest;
            Some(head)
        }
        fn word(&mut self) -> Option<u32> {
            Some(u32::from_le_bytes(self.take(4)?.try_into().ok()?))
        }
        fn list(&mut self) -> Option<Vec<u8>> {
            let n = self.word()? as usize;
            Some(self.take(n)?.to_vec())
        }
    }
    let mut r = Reader(bytes);
    if r.take(4)? != MAGIC {
        return None;
    }
    let stage = *STAGES.get(r.word()? as usize)?;
    let dxil = r.list()?;
    let n = r.word()? as usize;
    let mut user_data = Vec::with_capacity(n.min(256));
    for _ in 0..n {
        user_data.push(UserData {
            index: r.word()?,
            slot: u8::try_from(r.word()?).ok()?,
            root: root_type(r.word()?),
            dword: r.word()?,
        });
    }
    let n = r.word()? as usize;
    let mut samplers = Vec::with_capacity(n.min(256));
    for _ in 0..n {
        samplers.push([r.word()?, r.word()?, r.word()?, r.word()?]);
    }
    let n = r.word()? as usize;
    let mut static_samplers = Vec::with_capacity(n.min(256));
    for _ in 0..n {
        static_samplers.push(StaticSampler {
            filter: r.word()?,
            address: [r.word()?, r.word()?, r.word()?],
            mip_lod_bias: f32::from_bits(r.word()?),
            max_anisotropy: r.word()?,
            comparison: r.word()?,
            border: r.word()?,
            min_lod: f32::from_bits(r.word()?),
            max_lod: f32::from_bits(r.word()?),
        });
    }
    let root_cbvs = r.list()?;
    let root_srvs = r.list()?;
    let root_uavs = r.list()?;
    let n = r.word()? as usize;
    let mut root_indexed_views = Vec::with_capacity(n.min(256));
    for _ in 0..n {
        root_indexed_views.push(RootIndexedView {
            table_slot: u8::try_from(r.word()?).ok()?,
            constant_slot: u8::try_from(r.word()?).ok()?,
            constant_dword: r.word()?,
            byte_offset: r.word()?,
            shift: u8::try_from(r.word()?).ok().filter(|&s| s < 32)?,
        });
    }
    r.0.is_empty().then_some(HostShader {
        stage,
        dxil,
        user_data,
        samplers,
        static_samplers,
        root_cbvs,
        root_srvs,
        root_uavs,
        root_indexed_views,
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    fn shader() -> HostShader {
        HostShader {
            stage: HwStage::Ps,
            dxil: b"DXBC and the rest".to_vec(),
            user_data: vec![UserData {
                index: 8,
                slot: 1,
                root: RootType::Table,
                dword: 0,
            }],
            samplers: vec![[0x400, 0xc0_0000, 0x18f0_0000, 0]],
            static_samplers: vec![StaticSampler::from_words([
                0x400,
                0xc0_0000,
                0x18f0_0000,
                0,
            ])],
            root_cbvs: vec![2],
            root_srvs: vec![0, 3],
            root_uavs: vec![1],
            root_indexed_views: vec![RootIndexedView {
                table_slot: 1,
                constant_slot: 2,
                constant_dword: 3,
                byte_offset: 32,
                shift: 5,
            }],
        }
    }

    #[test]
    fn defrag_and_lds_modes_have_distinct_keys() {
        const RESULT: &str = "VICTORY_TEST_SHADER_FINGERPRINT_FILE";
        if let Some(path) = std::env::var_os(RESULT) {
            // Every child starts with the same unprobed host settings.
            std::fs::write(path, build()).unwrap();
            return;
        }

        // Settings are cached for the lifetime of the process.
        let key = |defrag: Option<&str>, lds: Option<&str>| -> [u8; 32] {
            let path = tempfile::NamedTempFile::new().unwrap().into_temp_path();
            let mut child = std::process::Command::new(std::env::current_exe().unwrap());
            child.args([
                "--exact",
                "shader_cache::tests::defrag_and_lds_modes_have_distinct_keys",
            ]);
            child.env(RESULT, path.as_os_str());
            for (name, value) in [("VICTORY_DEFRAG", defrag), ("VICTORY_LDS_FLAGS", lds)] {
                match value {
                    Some(v) => child.env(name, v),
                    None => child.env_remove(name),
                };
            }
            assert!(child.status().unwrap().success());
            std::fs::read(path).unwrap().try_into().unwrap()
        };

        let on = key(None, None);
        let modes = [
            on,
            key(Some("0"), None),
            key(None, Some("0")),
            key(Some("0"), Some("0")),
        ];
        assert_eq!(std::collections::HashSet::from(modes).len(), 4);
        assert_eq!(key(Some("1"), Some("1")), on);
        assert_eq!(key(Some(""), Some("00")), on);
    }

    #[test]
    fn translations_come_back_from_the_cache() {
        let dir = tempfile::tempdir().unwrap();
        let cache = Cache::open(dir.path()).unwrap();
        let build = [7u8; 32];
        let container = b"a console container".as_slice();
        let runs = AtomicU64::new(0);
        let translate = |_: &[u8]| {
            runs.fetch_add(1, Ordering::Relaxed);
            Ok(shader())
        };
        assert_eq!(cached(&cache, &build, container, translate), Ok(shader()));
        assert_eq!(cached(&cache, &build, container, translate), Ok(shader()));
        assert_eq!(runs.load(Ordering::Relaxed), 1, "the second came from disk");

        // Another build translates again.
        assert_eq!(cached(&cache, &[8; 32], container, translate), Ok(shader()));
        assert_eq!(runs.load(Ordering::Relaxed), 2);

        // A damaged entry is a miss, translated and stored again.
        for e in walk(dir.path()) {
            std::fs::write(e, b"VSH1 broken").unwrap();
        }
        assert_eq!(cached(&cache, &build, container, translate), Ok(shader()));
        assert_eq!(runs.load(Ordering::Relaxed), 3);
        assert_eq!(cached(&cache, &build, container, translate), Ok(shader()));
        assert_eq!(runs.load(Ordering::Relaxed), 3);

        // Failures are not stored.
        let fail = |_: &[u8]| Err::<HostShader, _>("unsupported".to_owned());
        assert!(cached(&cache, &build, b"other", fail).is_err());
    }

    fn walk(dir: &std::path::Path) -> Vec<PathBuf> {
        let mut files = Vec::new();
        for e in std::fs::read_dir(dir).unwrap().flatten() {
            if e.path().is_dir() {
                files.extend(walk(&e.path()));
            } else {
                files.push(e.path());
            }
        }
        files
    }

    #[test]
    fn entries_round_trip_and_reject_damage() {
        let bytes = encode(&shader());
        assert_eq!(decode(&bytes), Some(shader()));
        assert_eq!(decode(&bytes[..bytes.len() - 1]), None);
        assert_eq!(decode(&[bytes.as_slice(), &[0]].concat()), None);
        assert_eq!(decode(b"VSH0"), None);
    }

    /// Toggling `VICTORY_BVH_NO_HIT` or `VICTORY_BVH_BUILDER` separates the
    /// shader cache key so no-hit translations never collide with full BVH
    /// traversal translations.
    #[test]
    fn bvh_no_hit_changes_the_shader_cache_key() {
        const CHILD: &str = "VICTORY_CACHE_BVH_NO_HIT_KEY_CHILD";
        if std::env::var_os(CHILD).is_some() {
            println!("\nbvh-cache-key={}", blake3::Hash::from_bytes(build()));
            return;
        }
        let key = |no_hit: Option<&str>, builder: Option<&str>| {
            let mut cmd = std::process::Command::new(std::env::current_exe().unwrap());
            cmd.args([
                "bvh_no_hit_changes_the_shader_cache_key",
                "--nocapture",
                "--test-threads=1",
            ])
            .env(CHILD, "1")
            .env_remove("VICTORY_BVH_NO_HIT")
            .env_remove("VICTORY_BVH_BUILDER");
            if let Some(v) = no_hit {
                cmd.env("VICTORY_BVH_NO_HIT", v);
            }
            if let Some(v) = builder {
                cmd.env("VICTORY_BVH_BUILDER", v);
            }
            let output = cmd.output().unwrap();
            assert!(output.status.success(), "{output:?}");
            String::from_utf8(output.stdout)
                .unwrap()
                .lines()
                .find_map(|line| line.split_once("bvh-cache-key=").map(|(_, k)| k.to_owned()))
                .expect("child printed its cache key")
        };
        let default_key = key(None, None);
        let disabled = key(Some("0"), None);
        let builder_on = key(None, Some("1"));
        let builder_overrides_no_hit = key(Some("1"), Some("1"));
        let opt_in_on = key(Some("1"), None);
        let opt_in_builder_off = key(Some("1"), Some("0"));
        assert_eq!(default_key, disabled, "default is off and matches VICTORY_BVH_NO_HIT=0");
        assert_eq!(default_key, builder_on, "default shares key with VICTORY_BVH_BUILDER=1");
        assert_eq!(
            default_key, builder_overrides_no_hit,
            "VICTORY_BVH_BUILDER=1 disables VICTORY_BVH_NO_HIT=1"
        );
        assert_eq!(opt_in_on, opt_in_builder_off, "opt-in no-hit shares one key");
        assert_ne!(default_key, opt_in_on, "VICTORY_BVH_NO_HIT=1 must use a distinct key");
    }
}

#[cfg(test)]
mod paired_key_tests {
    use super::paired_decision;

    /// Unset or set to the default, nothing differs; a setting that takes a program, or
    /// leaves out a water one, is keyed for that program only.
    #[test]
    fn only_programs_the_setting_changes_are_keyed() {
        let water: &[u8] = b"..CS_GenerateWaterPatches_abc..";
        let shade: &[u8] = b"..CS_IrradianceCache_Shade_823aad37..";
        for d in [water, shade] {
            assert_eq!(paired_decision(&[d], None, None), None);
            assert_eq!(paired_decision(&[d], Some(""), Some("")), None);
        }
        let reflection: &[u8] = b"..CS_RayPrePass_Water_SSR_5f27049d..";
        assert_eq!(paired_decision(&[reflection], None, None), Some(1));
        assert_eq!(paired_decision(&[reflection], Some(""), None), Some(1));
        assert_eq!(paired_decision(&[reflection], Some("RayPrePass_Water_SSR"), None), Some(1));
        assert_eq!(paired_decision(&[reflection], Some("0"), None), None);
        assert_eq!(paired_decision(&[shade], Some("all"), None), Some(1));
        assert_eq!(paired_decision(&[water], Some("all"), None), None);
        assert_eq!(paired_decision(&[shade], Some("WaterPatch,IrradianceCache"), None), Some(1));
        assert_eq!(paired_decision(&[water], Some("IrradianceCache"), None), Some(0));
        assert_eq!(paired_decision(&[water], Some("0"), None), Some(0));
        assert_eq!(paired_decision(&[water], None, Some("WaterPatches")), Some(0));
        assert_eq!(paired_decision(&[b"no name here"], Some("all"), None), Some(1));
    }
}
