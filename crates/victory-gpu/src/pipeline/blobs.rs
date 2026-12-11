// Adapted from gamingwithhomie/larp, commit 84f8870567ffd35786fa5c2be8229faf91a6f771.
// Copyright LARP/VIctory contributors. SPDX-License-Identifier: GPL-3.0-or-later
// Classy adaptation: bounded writer, preserved metadata, independent opt-ins.
//! Compiled host pipelines kept on disk, one cached blob each.
//!
//! Each host pipeline's own cache, `GetCachedBlob`, is kept in a file of
//! its own, named by a hash of all that its host description holds
//! (`super::library::name`: kind, root signature, the translated shaders' code, which
//! changes when a translation does, and the graphics state), and handed
//! back at creation as `D3D12_CACHED_PIPELINE_STATE`. A pipeline is
//! written once, when it is made, and nothing written is written again.
//!
//! The host's pipeline library, which this replaced, is written whole at
//! every save: 5.35 GB with the pipelines of earlier translations in it,
//! over 79 s under Proton, and a run that ended before a save did lost all
//! it had compiled (two runs compiled the same 2,500 one after
//! the other).
//!
//! - An entry is `blobs/<first two hex digits>/<the rest>` beside the
//!   library's file: a header of ours (a tag, the blob's length and a hash
//!   of it), then the host's blob. A file that is short, of another tag or
//!   whose hash does not match is counted as damaged and taken as absent.
//! - Entries are written once, by one writer thread below normal priority
//!   fed by a channel, to a temporary name and renamed when complete: a
//!   file under an entry's name is always whole. The one lock shared with
//!   creation is the map of blobs still queued, held for a lookup, an
//!   insert or a removal and never over a disk call. What the queue holds
//!   when the process is killed is lost and compiled again by the next run.
//! - The host refuses a blob of another adapter, driver or vkd3d-proton
//!   build (`D3D12_ERROR_ADAPTER_NOT_FOUND`, `D3D12_ERROR_DRIVER_VERSION_MISMATCH`,
//!   also for a blob it finds damaged) or of another description
//!   (`E_INVALIDARG`): vkd3d-proton's `d3d12_cached_pipeline_state_validate`.
//!   The pipeline is then created without it, the code counted, and the
//!   entry replaced.
//!
//! The Classy adaptation retains the existing creation book and early/slow/refused
//! lists instead of replacing them with LARP's `created.rs`. Writer RAM is capped
//! at 64 MiB. Wine-specific cache setup is not ported or validated in this stage.

use std::collections::{BTreeMap, HashMap};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering::Relaxed};
use std::sync::mpsc::{Sender, channel};
use std::sync::{Arc, Mutex, OnceLock};
use std::time::{Duration, Instant};

use windows::Win32::Graphics::Direct3D12::*;

/// The cache's folder for pipelines: the entries in `blobs/` under it, the
/// early/slow metadata beside them.
static DIR: OnceLock<PathBuf> = OnceLock::new();

/// Keeps compiled pipelines and the lists of the title's creations in
/// `dir` from now on.
pub fn use_pipeline_cache(dir: PathBuf) {
    let _ = DIR.set(dir);
}

/// The folder they are kept in, if any.
pub(crate) fn dir() -> Option<&'static PathBuf> {
    DIR.get()
}

static WINDOWS_IDENTITY: OnceLock<Option<super::blob_scope::WindowsIdentity>> = OnceLock::new();

pub(crate) fn set_windows_identity(identity: Option<super::blob_scope::WindowsIdentity>) {
    if identity.is_none() {
        tracing::warn!(
            "pipeline blobs: native adapter/driver identity unavailable; persistent blobs disabled"
        );
    }
    let _ = WINDOWS_IDENTITY.set(identity);
}

/// Native Windows never reads an unscoped legacy blob. Unknown identity disables
/// disk reuse; the existing shader cache and source pipeline metadata are retained.
pub(super) fn entries_dir() -> Option<PathBuf> {
    let root = DIR.get()?;
    if crate::host::under_wine() {
        return Some(root.join("blobs"));
    }
    super::blob_scope::entries(root, WINDOWS_IDENTITY.get().copied().flatten())
}

/// Opt-in until matched gameplay measurements validate this port.
pub(crate) fn enabled() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var_os("VICTORY_PIPELINE_BLOBS").is_some_and(|v| v == "1"))
}

pub(crate) fn reclaim() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    enabled()
        && *ON
            .get_or_init(|| std::env::var_os("VICTORY_PIPELINE_RECLAIM").is_some_and(|v| v == "1"))
}

/// Reclamation counts are cumulative; queued bytes are live private RAM.
pub(crate) static RELEASED: AtomicU64 = AtomicU64::new(0);
static QUEUED_BYTES: AtomicU64 = AtomicU64::new(0);
const MAX_QUEUED_BYTES: u64 = 64 * 1024 * 1024;

/// Host pipelines made, and created from their blobs, since the start.
pub(crate) static MADE: AtomicU64 = AtomicU64::new(0);
pub(crate) static LOADED: AtomicU64 = AtomicU64::new(0);

/// The pipeline creations running now: thread, what (load, make), the
/// pipeline, and since when (`crate::host::now_us`).
static CALLS: Mutex<Vec<(u32, &'static str, String, u64)>> = Mutex::new(Vec::new());

thread_local! {
    /// The pipeline this thread is making (its shaders), for [`CALLS`].
    static LABEL: std::cell::RefCell<String> = const { std::cell::RefCell::new(String::new()) };
}

/// Names the pipeline this thread makes next: its shaders.
pub(crate) fn label(text: String) {
    LABEL.with(|l| *l.borrow_mut() = text);
}

/// The pipeline this thread is making ([`label`]).
fn label_now() -> String {
    LABEL.with(|l| l.borrow().clone())
}

/// A creation of this thread, listed in [`CALLS`] until dropped.
struct Call(u32, u64);

fn call(what: &'static str, name: &str) -> Call {
    let (thread, since) = (crate::host::thread_id(), crate::host::now_us());
    let label = LABEL.with(|l| l.borrow().clone());
    CALLS.lock().unwrap_or_else(|e| e.into_inner()).push((
        thread,
        what,
        format!("{name} {label}"),
        since,
    ));
    Call(thread, since)
}

impl Drop for Call {
    fn drop(&mut self) {
        CALLS
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .retain(|c| (c.0, c.3) != (self.0, self.1));
    }
}

/// For the report when the host device is removed: the pipeline creations
/// running at that moment.
pub(crate) fn removal_note() -> String {
    use std::fmt::Write;
    let now = crate::host::now_us();
    let mut text = String::from("pipelines: ");
    let calls = CALLS.lock().unwrap_or_else(|e| e.into_inner());
    if calls.is_empty() {
        text.push_str("no creation running");
    }
    for (i, (thread, what, name, since)) in calls.iter().enumerate() {
        let _ = write!(
            text,
            "{}{what} of {name} running for {:.1} ms on thread {thread}",
            if i == 0 { "" } else { ", " },
            now.saturating_sub(*since) as f64 / 1000.0
        );
    }
    text
}

/// The entry's file for the pipeline named `name` ([`name`], 32 hex
/// digits).
fn path_of(dir: &Path, name: &str) -> PathBuf {
    let split = name.len().min(2);
    dir.join(&name[..split]).join(&name[split..])
}

/// An entry's header: [`TAG`], the blob's length (u64, little-endian) and
/// the first 16 bytes of its blake3 hash; the blob follows.
const TAG: &[u8; 8] = b"VICBLOB1";
const HEADER: usize = 8 + 8 + 16;

fn header(blob: &[u8]) -> [u8; HEADER] {
    let mut header = [0u8; HEADER];
    header[..8].copy_from_slice(TAG);
    header[8..16].copy_from_slice(&(blob.len() as u64).to_le_bytes());
    header[16..].copy_from_slice(&blake3::hash(blob).as_bytes()[..16]);
    header
}

thread_local! {
    static CACHE_READY: std::cell::Cell<bool> = const { std::cell::Cell::new(false) };
    /// This thread makes a pipeline only for its blob ([`unless_on_disk`]),
    /// and whether [`pipeline`] passed one over because it had one.
    static LAST_GRAPHICS_NAME: std::cell::Cell<Option<String>> = const { std::cell::Cell::new(None) };
    static WARMING: std::cell::Cell<(bool, bool)> = const { std::cell::Cell::new((false, false)) };
}

/// `make`'s result and whether it was passed over: with `warming`, a
/// graphics or mesh pipeline [`pipeline`] is asked for on this thread
/// meanwhile is not created if its entry is on disk or queued for the
/// writer ([`on_disk`]); `make` then sees the creation fail, and says
/// nothing of it ([`passed_over`]). For a pipeline made at the menu for
/// its blob alone (`super::make`): at a start after the first, every one.
pub(crate) fn unless_on_disk<T>(warming: bool, make: impl FnOnce() -> T) -> (T, bool, bool, Option<String>) {
    struct Reset;
    impl Drop for Reset {
        fn drop(&mut self) {
            WARMING.set((false, false));
            CACHE_READY.set(false);
        }
    }
    WARMING.set((warming, false));
    CACHE_READY.set(false);
    let _reset = Reset;
    LAST_GRAPHICS_NAME.set(None);
    let made = make();
    (made, WARMING.get().1, CACHE_READY.get(), LAST_GRAPHICS_NAME.take())
}

/// Whether [`pipeline`] passed over the creation it was last asked for on
/// this thread ([`unless_on_disk`]): not a failure, and not to be tried
/// another way.
pub(crate) fn passed_over() -> bool {
    WARMING.get().1
}

/// Whether the entry named `name` is queued for the writer or on disk at
/// its full header's length (a damaged one is found when it is read).
pub(crate) fn on_disk(name: &str) -> bool {
    if QUEUED
        .lock()
        .unwrap_or_else(|e| e.into_inner())
        .as_ref()
        .is_some_and(|q| q.contains_key(name))
    {
        return true;
    }
    entries_dir().is_some_and(|dir| {
        std::fs::metadata(path_of(&dir, name)).is_ok_and(|m| m.len() > HEADER as u64)
    })
}

/// What [`read`] found for a pipeline.
enum Found {
    /// The host's blob.
    Blob(Arc<[u8]>),
    /// No entry.
    Absent,
    /// An entry that is short, of another tag or whose hash does not match.
    Damaged,
}

/// The entry named `name`: still in the writer's queue, or on disk.
fn read(name: &str) -> Found {
    if let Some(blob) = QUEUED
        .lock()
        .unwrap_or_else(|e| e.into_inner())
        .as_ref()
        .and_then(|q| q.get(name))
    {
        return Found::Blob(blob.clone());
    }
    let Some(dir) = entries_dir() else {
        return Found::Absent;
    };
    let began = Instant::now();
    let path = path_of(&dir, name);
    let bytes = std::fs::File::open(&path).and_then(|f| {
        use std::io::Read;
        let mut bytes = Vec::new();
        f.take(MAX_QUEUED_BYTES + HEADER as u64 + 1)
            .read_to_end(&mut bytes)?;
        Ok(bytes)
    });
    let found = match bytes {
        Err(e) if e.kind() == std::io::ErrorKind::NotFound => Found::Absent,
        Err(_) => Found::Damaged,
        Ok(bytes) => decode(bytes),
    };
    COUNTS.read.add(began.elapsed());
    found
}

fn decode(bytes: Vec<u8>) -> Found {
    let whole = bytes.len() <= MAX_QUEUED_BYTES as usize + HEADER
        && bytes.len() > HEADER
        && &bytes[..8] == TAG
        && u64::from_le_bytes(bytes[8..16].try_into().unwrap_or_default())
            == (bytes.len() - HEADER) as u64
        && bytes[16..HEADER] == blake3::hash(&bytes[HEADER..]).as_bytes()[..16];
    if whole {
        Found::Blob(Arc::from(&bytes[HEADER..]))
    } else {
        Found::Damaged
    }
}

/// A time measured many times: how many, the total and the longest, in
/// microseconds.
struct Timed([AtomicU64; 3]);

impl Timed {
    const fn new() -> Timed {
        Timed([const { AtomicU64::new(0) }; 3])
    }

    fn add(&self, took: Duration) {
        let us = took.as_micros() as u64;
        self.0[0].fetch_add(1, Relaxed);
        self.0[1].fetch_add(us, Relaxed);
        self.0[2].fetch_max(us, Relaxed);
    }

    fn n(&self) -> u64 {
        self.0[0].load(Relaxed)
    }

    /// "<n> in <total> ms, longest <longest> ms".
    fn text(&self) -> String {
        let ms = |i: usize| self.0[i].load(Relaxed) as f64 / 1e3;
        format!("{} in {:.1} ms, longest {:.1} ms", self.n(), ms(1), ms(2))
    }
}

/// The kinds of pipeline [`pipeline`] is given.
const KINDS: [&str; 3] = ["compute", "graphics", "mesh"];

struct Counts {
    /// Pipelines whose entry was not on disk, was damaged, or was refused
    /// by the host (and created without it).
    absent: AtomicU64,
    damaged: AtomicU64,
    /// Entries written, and their bytes (header included); writes that
    /// failed; `GetCachedBlob` calls that failed.
    written: AtomicU64,
    written_bytes: AtomicU64,
    write_failed: AtomicU64,
    blob_failed: AtomicU64,
    /// Entries in the writer's queue now, and the most at once.
    queue: AtomicU64,
    queue_peak: AtomicU64,
    write: Timed,
    get_blob: Timed,
    read: Timed,
    /// Creation by kind ([`KINDS`]): with a blob (accepted), and without.
    with_blob: [Timed; 3],
    without: [Timed; 3],
    /// The bytes of the blobs pipelines were created with, by kind: what a
    /// pipeline kept alive holds on the host's side is about its blob.
    blob_bytes: [AtomicU64; 3],
}

static COUNTS: Counts = Counts {
    absent: AtomicU64::new(0),
    damaged: AtomicU64::new(0),
    written: AtomicU64::new(0),
    written_bytes: AtomicU64::new(0),
    write_failed: AtomicU64::new(0),
    blob_failed: AtomicU64::new(0),
    queue: AtomicU64::new(0),
    queue_peak: AtomicU64::new(0),
    write: Timed::new(),
    get_blob: Timed::new(),
    read: Timed::new(),
    with_blob: [const { Timed::new() }; 3],
    without: [const { Timed::new() }; 3],
    blob_bytes: [const { AtomicU64::new(0) }; 3],
};

/// Blobs the host refused at creation, by result code.
static REFUSED: Mutex<BTreeMap<i32, u64>> = Mutex::new(BTreeMap::new());

/// Pipelines not created because their entry was there ([`unless_on_disk`]).
pub(crate) static PASSED_OVER: AtomicU64 = AtomicU64::new(0);

/// Blobs handed to the writer and not on disk yet, by name: a second
/// pipeline of the same name meanwhile is given this one.
static QUEUED: Mutex<Option<HashMap<String, Arc<[u8]>>>> = Mutex::new(None);

/// The pipeline named `name`, of `kind`: by `create` with its cached blob
/// if there is one, else (or if the host refuses it) by `create(None)`,
/// its blob then queued for the writer. Returned at once in every case.
pub(crate) fn pipeline(
    name: &str,
    kind: &str,
    create: impl Fn(Option<&[u8]>) -> windows::core::Result<ID3D12PipelineState>,
) -> windows::core::Result<ID3D12PipelineState> {
    if kind != "compute" && super::manifest::enabled() {LAST_GRAPHICS_NAME.set(Some(name.to_owned()));}
    if WARMING.get().0 && kind != "compute" && on_disk(name) {
        WARMING.set((true, true));
        CACHE_READY.set(true);
        PASSED_OVER.fetch_add(1, Relaxed);
        return Err(windows::core::Error::from(
            windows::Win32::Foundation::E_ABORT,
        ));
    }
    let kind = KINDS
        .iter()
        .position(|&k| k == kind)
        .unwrap_or(KINDS.len() - 1);
    let began = Instant::now();
    let (found, replace) = match read(name) {
        Found::Blob(blob) => {
            let created = Instant::now();
            let made = {
                let _call = call("load", name);
                create(Some(&blob))
            };
            match made {
                Ok(pso) => {
                    COUNTS.with_blob[kind].add(created.elapsed());
                    COUNTS.blob_bytes[kind].fetch_add(blob.len() as u64, Relaxed);
                    LOADED.fetch_add(1, Relaxed);
                    CACHE_READY.set(true);
                    crate::host::trail(|| {
                        format!(
                            "pipeline blobs: created {} from its blob in {:.1} ms",
                            label_now(),
                            began.elapsed().as_secs_f64() * 1e3
                        )
                    });
                    return Ok(pso);
                }
                Err(e) => {
                    let first = {
                        let mut refused = REFUSED.lock().unwrap_or_else(|e| e.into_inner());
                        let first = refused.is_empty();
                        *refused.entry(e.code().0).or_default() += 1;
                        first
                    };
                    if first {
                        tracing::debug!(
                            error = %e,
                            "pipeline blobs: the host refused a cached blob (another driver, adapter or vkd3d-proton \
                             build, or a damaged blob), the pipeline is made without it and its entry replaced; the \
                             counts line has them by code"
                        );
                    }
                    (format!("its blob refused: {e}"), true)
                }
            }
        }
        Found::Absent => {
            COUNTS.absent.fetch_add(1, Relaxed);
            ("no blob".to_owned(), false)
        }
        Found::Damaged => {
            COUNTS.damaged.fetch_add(1, Relaxed);
            ("its blob damaged".to_owned(), true)
        }
    };
    let created = Instant::now();
    let pso = {
        let _call = call("make", name);
        create(None)?
    };
    COUNTS.without[kind].add(created.elapsed());
    MADE.fetch_add(1, Relaxed);
    crate::host::trail(|| {
        format!(
            "pipeline blobs: made {} in {:.1} ms ({found})",
            label_now(),
            began.elapsed().as_secs_f64() * 1e3
        )
    });
    if DIR.get().is_none() {
        return Ok(pso);
    }
    let asked = Instant::now();
    // SAFETY: a live pipeline; the blob is copied out before it is let go.
    let blob = unsafe { pso.GetCachedBlob() }.map(|blob| {
        // SAFETY: the blob's own bytes, alive until it is released.
        let bytes = unsafe {
            std::slice::from_raw_parts(blob.GetBufferPointer().cast::<u8>(), blob.GetBufferSize())
        };
        Arc::<[u8]>::from(bytes)
    });
    COUNTS.get_blob.add(asked.elapsed());
    match blob {
        Ok(blob) if !blob.is_empty() => {
            CACHE_READY.set(queue(name, blob, replace));
        }
        Ok(_) => {
            COUNTS.blob_failed.fetch_add(1, Relaxed);
        }
        Err(e) => {
            if COUNTS.blob_failed.fetch_add(1, Relaxed) == 0 {
                tracing::warn!(error = %e, "pipeline blobs: the host gave none for a pipeline, it is compiled again by the next run");
            }
        }
    }
    Ok(pso)
}

/// What the writer is given.
enum Job {
    /// An entry: written unless one is there already, or over it
    /// (`replace`: the one there was refused or damaged).
    Entry {
        name: String,
        blob: Arc<[u8]>,
        replace: bool,
    },
    /// The list of the title's creations, and the counts' line after it.
    Created,
    Flush(Sender<()>),
}

/// Hands `blob` to the writer.
fn queue(name: &str, blob: Arc<[u8]>, replace: bool) -> bool {
    {
        let mut queued = QUEUED.lock().unwrap_or_else(|e| e.into_inner());
        let queued = queued.get_or_insert_with(HashMap::new);
        if queued.contains_key(name) {
            return true;
        }
        let bytes = blob.len() as u64;
        if queued.len() >= 256
            || QUEUED_BYTES.load(Relaxed).saturating_add(bytes) > MAX_QUEUED_BYTES
        {
            COUNTS.blob_failed.fetch_add(1, Relaxed);
            return false; // retain the PSO; never block a game thread for disk space
        }
        QUEUED_BYTES.fetch_add(bytes, Relaxed);
        queued.insert(name.to_owned(), blob.clone());
        COUNTS
            .queue_peak
            .fetch_max(COUNTS.queue.fetch_add(1, Relaxed) + 1, Relaxed);
    }
    if !send(Job::Entry {
        name: name.to_owned(),
        blob,
        replace,
    }) {
        forget(name);
        return false;
    }
    true
}

fn forget(name: &str) {
    let mut queued = QUEUED.lock().unwrap_or_else(|e| e.into_inner());
    if let Some(blob) = queued.as_mut().and_then(|q| q.remove(name)) {
        QUEUED_BYTES.fetch_sub(blob.len() as u64, Relaxed);
        COUNTS.queue.fetch_sub(1, Relaxed);
    }
}

/// Sends `job` to the writer, started on first use; whether it went.
fn send(job: Job) -> bool {
    static WRITER: OnceLock<Option<Mutex<Sender<Job>>>> = OnceLock::new();
    let writer = WRITER.get_or_init(|| {
        let (sender, jobs) = channel::<Job>();
        let spawned = std::thread::Builder::new().name("victory-pipeline-blobs".into()).spawn(move || {
            // Below the title's threads and ours that it waits for.
            // SAFETY: a plain call on our own thread.
            unsafe {
                use windows::Win32::System::Threading::*;
                let _ = SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_BELOW_NORMAL);
            }
            for job in jobs {
                match job {
                    Job::Entry { name, blob, replace } => {
                        write(&name, &blob, replace);
                        forget(&name);
                    }
                    Job::Created => {
                        super::library::save_blob_metadata();
                        super::manifest::flush();
                        say("a save of the list");
                    }
                    Job::Flush(done) => { super::manifest::flush();let _ = done.send(()); }
                }
            }
        });
        match spawned {
            Ok(_) => Some(Mutex::new(sender)),
            Err(e) => {
                tracing::warn!(error = %e, "pipeline blobs: no thread to write them, pipelines are not kept");
                None
            }
        }
    });
    writer.as_ref().is_some_and(|sender| {
        sender
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .send(job)
            .is_ok()
    })
}

/// Writes the entry named `name` (the writer's thread): to a temporary
/// name beside it, renamed over it when whole.
fn write(name: &str, blob: &[u8], replace: bool) {
    let Some(dir) = entries_dir() else { return };
    let path = path_of(&dir, name);
    if !replace && path.is_file() {
        return;
    }
    let began = Instant::now();
    let tmp = path.with_extension(format!("tmp-{}", std::process::id()));
    let written = path
        .parent()
        .map_or(Ok(()), std::fs::create_dir_all)
        .and_then(|()| {
            use std::io::Write;
            let mut file = std::fs::File::create(&tmp)?;
            file.write_all(&header(blob))?;
            file.write_all(blob)
        })
        .and_then(|()| std::fs::rename(&tmp, &path));
    COUNTS.write.add(began.elapsed());
    match written {
        Ok(()) => {
            COUNTS.written.fetch_add(1, Relaxed);
            COUNTS
                .written_bytes
                .fetch_add((HEADER + blob.len()) as u64, Relaxed);
        }
        Err(e) => {
            let _ = std::fs::remove_file(&tmp);
            if COUNTS.write_failed.fetch_add(1, Relaxed) == 0 {
                tracing::warn!(error = %e, path = %path.display(), "pipeline blobs: an entry was not written");
            }
        }
    }
}

/// Called once a second by the host's sweep: at most
/// every 20 s, when the title created pipelines the list lacks or
/// entries were written since the last time, the writer appends to the
/// list and says the counts.
pub(crate) fn save_soon() {
    static LAST: AtomicU64 = AtomicU64::new(0);
    static WRITTEN: AtomicU64 = AtomicU64::new(0);
    let now = crate::host::now_ms();
    if now < LAST.load(Relaxed) + 20_000 {
        return;
    }
    let written = COUNTS.written.load(Relaxed);
    if !super::library::metadata_waiting() && WRITTEN.load(Relaxed) == written && !super::manifest::dirty() {
        return;
    }
    LAST.store(now, Relaxed);
    WRITTEN.store(written, Relaxed);
    send(Job::Created);
}

/// At the end (`end_title`): waits up to 2 s for the
/// writer's queue to be written, then says the counts.
pub(crate) fn end() {
    let (done, wait) = channel();
    if send(Job::Flush(done)) {
        let _ = wait.recv_timeout(Duration::from_secs(2));
    }
    say("the end");
}

/// The counts' line, said `at` a save of the list, the end, or the
/// diagnostics report.
fn say(at: &str) {
    let refused = {
        let refused = REFUSED.lock().unwrap_or_else(|e| e.into_inner());
        let n: u64 = refused.values().sum();
        let codes: Vec<String> = refused
            .iter()
            .map(|(code, n)| format!("{n} with {:#x}", *code as u32))
            .collect();
        if codes.is_empty() {
            "0".to_owned()
        } else {
            format!("{n} ({})", codes.join(", "))
        }
    };
    let by_kind = |timed: &[Timed; 3]| {
        KINDS
            .iter()
            .zip(timed)
            .map(|(kind, t)| format!("{kind} {}", t.text()))
            .collect::<Vec<_>>()
            .join("; ")
    };
    let blob_mb = KINDS
        .iter()
        .zip(&COUNTS.blob_bytes)
        .map(|(kind, b)| format!("{kind} {:.0}", b.load(Relaxed) as f64 / 1e6))
        .collect::<Vec<_>>()
        .join("; ");
    let loaded: u64 = COUNTS.with_blob.iter().map(Timed::n).sum();
    let made: u64 = COUNTS.without.iter().map(Timed::n).sum();
    tracing::info!(
        at,
        released_unasked = RELEASED.load(Relaxed),
        queued_bytes = QUEUED_BYTES.load(Relaxed),
        loaded_with_blob = loaded,
        made_without = made,
        no_entry = COUNTS.absent.load(Relaxed),
        damaged = COUNTS.damaged.load(Relaxed),
        refused = %refused,
        written = COUNTS.written.load(Relaxed),
        written_mb = format_args!("{:.1}", COUNTS.written_bytes.load(Relaxed) as f64 / 1e6),
        write_failed = COUNTS.write_failed.load(Relaxed),
        no_blob_from_host = COUNTS.blob_failed.load(Relaxed),
        queue_now = COUNTS.queue.load(Relaxed),
        queue_peak = COUNTS.queue_peak.load(Relaxed),
        writes = %COUNTS.write.text(),
        get_cached_blob = %COUNTS.get_blob.text(),
        reads = %COUNTS.read.text(),
        create_with_blob = %by_kind(&COUNTS.with_blob),
        create_without = %by_kind(&COUNTS.without),
        blob_mb = %blob_mb,
        "pipeline blobs since the start: pipelines created with their blob and made without one (no entry \
         on disk, a damaged entry, or a blob the host refused, by result code), entries written by the writer \
         thread and their MB, its queue now and at most, and the times: writes, GetCachedBlob, reads, creation \
         with a blob and without by kind, and the MB of the blobs created with by kind"
    );
}

/// The diagnostics report's line (`copystat`).
#[cfg(feature = "diagnostics")]
pub(crate) fn report() {
    say("the diagnostics report");
}

#[cfg(test)]
mod tests {
    use super::*;

    fn entry(payload: &[u8]) -> Vec<u8> {
        [header(payload).as_slice(), payload].concat()
    }

    #[test]
    fn checksum_and_length_round_trip() {
        let payload = b"pipeline driver bytes\0\xff";
        let file = entry(payload);
        assert_eq!(&file[..8], b"VICBLOB1");
        assert_eq!(
            u64::from_le_bytes(file[8..16].try_into().unwrap()),
            payload.len() as u64
        );
        match decode(file) {
            Found::Blob(got) => assert_eq!(&*got, payload),
            _ => panic!("valid blob refused"),
        }
    }

    #[test]
    fn truncated_modified_wrong_tag_and_length_are_damaged() {
        let valid = entry(b"opaque host pipeline");
        for end in 0..valid.len() {
            assert!(matches!(decode(valid[..end].to_vec()), Found::Damaged));
        }
        for at in [0, 7, 8, 15, 16, 31, 32, valid.len() - 1] {
            let mut bad = valid.clone();
            bad[at] ^= 1;
            assert!(matches!(decode(bad), Found::Damaged), "offset {at}");
        }
        let mut extra = valid;
        extra.push(0);
        assert!(matches!(decode(extra), Found::Damaged));
        assert!(matches!(decode(entry(b"")), Found::Damaged));
    }

    #[test]
    fn names_are_sharded_and_hashes_are_unambiguous() {
        let name = super::super::library::name("graphics", b"root", &[b"shader"], "state");
        assert_eq!(name.len(), 32);
        assert!(name.bytes().all(|b| b.is_ascii_hexdigit()));
        assert_eq!(
            path_of(Path::new("blobs"), &name),
            Path::new("blobs").join(&name[..2]).join(&name[2..])
        );
        assert_ne!(
            super::super::library::name("ab", b"c", &[], ""),
            super::super::library::name("a", b"bc", &[], "")
        );
    }

    #[test]
    fn warm_context_resets_after_panic() {
        let result = std::panic::catch_unwind(|| {
            unless_on_disk(true, || {
                assert!(WARMING.get().0);
                CACHE_READY.set(true);
                panic!("synthetic warm failure");
            })
        });
        assert!(result.is_err());
        assert_eq!(WARMING.get(), (false, false));
        assert!(!CACHE_READY.get());
    }
}
