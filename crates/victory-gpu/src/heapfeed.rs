//! The title's graphics heap fed to a buffer in the card's memory from the
//! title's own statements that a range of it is written: a port of LARP's
//! heap feed (github.com/gamingwithhomie/larp 84f8870,
//! `crates/larp-gpu/src/heapfeed.rs` and `staging.rs`, GPL-3.0-or-later).
//!
//! In LARP the fed buffer is the only copy of the heap that shaders bind, and
//! nothing comes back from the card. Here the host keeps its copies of title
//! buffers in step by compares and copies the card's writes back into title
//! memory, and the rest of the renderer is built on that. Two modes, both off
//! unless asked for, and both only with the title-side hooks in
//! (`VICTORY_HEAP_EVENTS`, `apps/victory` `heap_events`):
//!
//! - `VICTORY_HEAP_FEED=shadow`: the feed beside the existing path, which it
//!   leaves as it was. At the first host submission after the heap is found a
//!   buffer of the heap's size is made in the card's memory and filled from
//!   title memory ([`fill`]); after that each range the title announces
//!   ([`written`]) is read from title memory into upload memory at once, on
//!   the announcing thread, and its copy is queued; ahead of every host
//!   submission the queued copies go to the copy queue (`crate::host::copyq`)
//!   and the submission's queue goes behind them. Nothing binds the buffer:
//!   what is measured is the feed's cost.
//! - `VICTORY_HEAP_FEED=bind`: as LARP, the fed buffer is the copy of every
//!   title buffer in the heap (`crate::shadow`'s fed form, [`card_for`]):
//!   shaders read and write it there, nothing in it is compared, sent by the
//!   host's copies or copied back, and the ranges the card alone writes (the
//!   buffers of frame heap 4, [`cards_own`]) are never a copy's destination.
//!   Title buffers of the heap whose copies were made before the heap was found
//!   are let go (`crate::shadow::fed_from_now`) so the next ask finds the fed
//!   one.
//! - `VICTORY_HEAP_FEED_CHECK=1` with either: the feed keeps a model in the
//!   PC's memory of every byte it queued, and every [`CHECK_FLIPS`] flips of
//!   the title's frame heaps ([`flipped`]) compares title memory with it,
//!   piece by piece, but the card's own ranges and the transient pool: a
//!   piece that differs holds a write no announcement carried, which a bound
//!   feed shows stale.
//!
//! Where the heap is: LARP has the title's memory at its own addresses (the
//! heap at 0x10340000 there); this layer places it elsewhere (0x34e10000 in
//! the runs so far), so the heap is found at run time ([`locate`]): the title
//! buffer, of a heap's size, that holds the title's transient pool.
//!
//! The feed's lock covers reading a range and queuing its copy, so that a
//! later copy holds later bytes whichever threads announce them.

use std::sync::atomic::{AtomicBool, AtomicU64, AtomicUsize, Ordering};
use std::sync::{Mutex, OnceLock};

use windows::Win32::Graphics::Direct3D12::ID3D12Resource;

use crate::host::copyq::{CopyClass, CopyUp};

/// The graphics heap's length in this build (LARP: 0xae00000, 174 MB); a
/// title buffer this long that holds the transient pool is the heap.
pub const HEAP_LEN: usize = 0xae0_0000;
/// The check's piece.
const PIECE: usize = 64 << 10;
const PIECES: usize = HEAP_LEN.div_ceil(PIECE);
/// Flips between checks (about 10 s at 30 a second).
pub const CHECK_FLIPS: u64 = 300;
/// Bytes of an upload arena, and the most cut from one; more is a buffer of
/// its own (LARP `staging`).
const ARENA: u64 = 16 << 20;
const ARENA_PIECE_MOST: u64 = 4 << 20;
/// Bytes of one upload buffer of the first fill.
const FILL_CHUNK: usize = 16 << 20;

/// What the title's announcement was (for the counts; LARP's events).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
#[repr(usize)]
pub enum Event {
    /// A cache write-back of cached heap memory.
    WriteBack = 0,
    /// The frame heaps' flip: what was allocated after the write-back job.
    Flip = 1,
    /// A transient page released.
    TransientRelease = 2,
    /// A kept transient page at a kick, up to its cursor.
    TransientKick = 3,
    /// A transient page its context retired and still holds, at the enqueue
    /// of lists that read it.
    TransientRetired = 4,
    /// The material constants pool.
    Material = 5,
    /// The record pool.
    RecordPool = 6,
    /// The instance lists a view's finish job fills (frame heap 5).
    InstanceLists = 7,
    /// A write of the layer's own into title memory ([`layer_wrote`]).
    Layer = 8,
    /// The first fill.
    Fill = 9,
}
const EVENTS: usize = 10;
const EVENT_NAMES: [&str; EVENTS] =
    ["write-backs", "flips", "transient releases", "transient kicks", "retired transient pages", "materials", "record pool", "instance lists", "layer writes", "fill"];

/// A named part of the heap's title memory, `[from, to)`, for the check's
/// report ([`regions`]).
#[derive(Clone, Copy, Debug)]
pub struct Region {
    pub name: &'static str,
    pub from: usize,
    pub to: usize,
}

/// The mode asked for (`VICTORY_HEAP_FEED`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Mode {
    Off,
    Shadow,
    Bind,
}

fn mode_of(v: Option<&str>) -> Mode {
    match v.map(|v| v.trim().to_ascii_lowercase()).as_deref() {
        Some("shadow") => Mode::Shadow,
        Some("bind" | "bound" | "on" | "1") => Mode::Bind,
        _ => Mode::Off,
    }
}

fn mode() -> Mode {
    static MODE: OnceLock<Mode> = OnceLock::new();
    *MODE.get_or_init(|| mode_of(std::env::var("VICTORY_HEAP_FEED").ok().as_deref()))
}

fn check_asked() -> bool {
    static ASKED: OnceLock<bool> = OnceLock::new();
    *ASKED.get_or_init(|| std::env::var_os("VICTORY_HEAP_FEED_CHECK").is_some_and(|v| v == "1"))
}

/// The title-side hooks are in: announcements will come.
static HOOKED: AtomicBool = AtomicBool::new(false);
/// The feed stopped (something it needs could not be had); said once.
static STOPPED: AtomicBool = AtomicBool::new(false);
/// Copies are queued for the next submission.
static QUEUED: AtomicBool = AtomicBool::new(false);

/// The heap's title range `[start, end)`, once found (0, 0: not yet).
static RANGE: [AtomicUsize; 2] = [const { AtomicUsize::new(0) }; 2];
/// The image's global holding the transient pool's address (0: not known).
static POOL_GLOBAL: AtomicUsize = AtomicUsize::new(0);

/// Ranges the card alone writes ([`cards_own`]), the transient pool
/// ([`transient_pool`]) and the heap's named parts ([`regions`]), as the
/// last flip stated them.
static CARDS: Mutex<Vec<(usize, usize)>> = Mutex::new(Vec::new());
static TRANSIENT: Mutex<(usize, usize)> = Mutex::new((0, 0));
static REGIONS: Mutex<Vec<Region>> = Mutex::new(Vec::new());

/// The title-side hooks are in (`apps/victory` `heap_events`): the feed may
/// begin once the heap is found, if it was asked for. A line says so.
pub fn hooked() {
    let mode = mode();
    if mode == Mode::Off {
        return;
    }
    HOOKED.store(true, Ordering::Release);
    tracing::info!(
        "heap feed (VICTORY_HEAP_FEED={}): {}{}",
        if mode == Mode::Bind { "bind" } else { "shadow" },
        if mode == Mode::Bind {
            "the graphics heap is fed to a card buffer that its title buffers are bound to, as LARP does"
        } else {
            "the graphics heap is fed to a card buffer beside the host's copies, which nothing binds"
        },
        if check_asked() { "; its bytes are checked against title memory (VICTORY_HEAP_FEED_CHECK=1)" } else { "" }
    );
}

/// Whether the feed is on: asked for, hooked, not stopped (the heap may not
/// be found yet).
pub fn on() -> bool {
    HOOKED.load(Ordering::Acquire) && !STOPPED.load(Ordering::Acquire)
}

/// Whether the heap's title buffers are bound to the fed buffer
/// (`VICTORY_HEAP_FEED=bind`, on, the heap found).
pub fn binding() -> bool {
    mode() == Mode::Bind && on() && range().is_some()
}

/// Whether an indirect execution whose arguments (or count) lie in the bound
/// fed buffer goes renderer port 1's in-place way (`crate::draw`,
/// `VICTORY_PORT_CONSTANTS_ORDER`): clamped alone after a wait for every
/// earlier shader write. That order is for title memory the card reads where
/// it is. The fed buffer is a card buffer whose bytes the title's shaders
/// write on the card, as they write a host copy, so by default its arguments
/// are clamped as a copy's are (in batches, dropped at the title's next sync
/// after a shader that may write buffers), as with the feed off.
/// `VICTORY_HEAP_FEED_ORDER=1` keeps the in-place order. In bind mode on the
/// bench (2026-12-05) the order was 1,400-1,560 executions a frame and about
/// 7 ms of the title's GPU time.
pub fn fed_in_place_order() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var_os("VICTORY_HEAP_FEED_ORDER").is_some_and(|v| v == "1"))
}

fn stop(why: std::fmt::Arguments) {
    if !STOPPED.swap(true, Ordering::AcqRel) {
        tracing::warn!("heap feed stopped: {why}; nothing else changes");
    }
}

/// The heap's title range, once found.
pub fn range() -> Option<(usize, usize)> {
    let start = RANGE[0].load(Ordering::Acquire);
    (start != 0).then(|| (start, RANGE[1].load(Ordering::Acquire)))
}

/// The global of the title's image holding the transient pool's address, so
/// that the heap can be found before the first flip ([`locate_from`]).
pub fn pool_global(address: usize) {
    POOL_GLOBAL.store(address, Ordering::Release);
}

/// Finds the heap from the transient pool's global, if it is set and the
/// heap is not found yet. True when the heap is found.
pub fn locate_from() -> bool {
    if range().is_some() {
        return true;
    }
    let at = POOL_GLOBAL.load(Ordering::Acquire);
    if at == 0 || !on() {
        return false;
    }
    // SAFETY: an aligned global of the title's image (set by the hooks).
    let pool = unsafe { (at as *const usize).read_volatile() };
    pool != 0 && locate(pool)
}

/// Finds the heap: the title buffer of [`HEAP_LEN`] bytes that holds
/// `pool` (the transient pool's address). Once; later calls only compare,
/// and stop the feed if the pool moved out of it. True when found.
pub fn locate(pool: usize) -> bool {
    if !on() {
        return false;
    }
    if let Some((start, end)) = range() {
        if pool < start || pool >= end {
            stop(format_args!("the transient pool {pool:#x} is outside the heap found at {start:#x}..{end:#x}"));
            return false;
        }
        return true;
    }
    let Some((start, len)) = crate::shadow::buffer_holding(pool as u64, HEAP_LEN as u64) else {
        static SAID: AtomicBool = AtomicBool::new(false);
        if !SAID.swap(true, Ordering::Relaxed) {
            tracing::warn!("heap feed: no title buffer of {HEAP_LEN:#x} bytes holds the transient pool {pool:#x} yet");
        }
        return false;
    };
    let (start, end) = (start as usize, (start + len) as usize);
    if RANGE[0].compare_exchange(0, start, Ordering::AcqRel, Ordering::Acquire).is_ok() {
        RANGE[1].store(end, Ordering::Release);
        tracing::info!("heap feed: the title's graphics heap is {start:#x}+{len:#x} (it holds the transient pool {pool:#x})");
        if mode() == Mode::Bind {
            // Copies made before: let go, so the next ask finds the fed one.
            let gone = crate::shadow::fed_from_now(start as u64, end as u64);
            tracing::info!("heap feed: {gone} host copies of title buffers in the heap let go for the fed one");
        }
    }
    true
}

/// The card alone writes these ranges (the buffers of frame heap 4): never a
/// copy's destination, nor checked.
pub fn cards_own(ranges: &[(usize, usize)]) {
    if !on() {
        return;
    }
    let mut kept = CARDS.lock().unwrap_or_else(|e| e.into_inner());
    kept.clear();
    kept.extend(ranges.iter().filter(|r| r.0 < r.1));
    kept.sort_unstable();
}

/// The heap's parts by name, for the check's report.
pub fn regions(parts: &[Region]) {
    if !on() || !check_asked() {
        return;
    }
    let mut kept = REGIONS.lock().unwrap_or_else(|e| e.into_inner());
    kept.clear();
    kept.extend_from_slice(parts);
}

/// The transient pool `[from, to)`, which the check leaves out (pages of
/// contexts still recording differ rightly).
pub fn transient_pool(pool: (usize, usize)) {
    if on() {
        *TRANSIENT.lock().unwrap_or_else(|e| e.into_inner()) = pool;
    }
}

/// A write of the layer's own into title memory `[at, at + len)`: the fed
/// heap takes it as the title's.
pub fn layer_wrote(at: usize, len: usize) {
    written(at, len, Event::Layer);
}

/// Since the last frame line: constant buffers of the bound heap read on the
/// card where they are, and those copied as before (not on 256 bytes).
static CONSTANTS: [AtomicU64; 2] = [const { AtomicU64::new(0) }; 2];

/// A constant buffer of the bound heap was read where it is (`true`) or
/// copied as before (`false`), for the frame line.
pub(crate) fn constant(bound: bool) {
    CONSTANTS[usize::from(!bound)].fetch_add(1, Ordering::Relaxed);
}

/// Whether `[address, address + len)` lies in the heap while it is bound.
pub fn holds(address: u64, len: u64) -> bool {
    binding()
        && range().is_some_and(|(start, end)| address >= start as u64 && address.saturating_add(len.max(1)) <= end as u64)
}

/// One arena of upload memory.
struct Arena {
    buffer: ID3D12Resource,
    data: *mut u8,
    used: u64,
    /// Pieces cut and not yet taken by a submission.
    waiting: u32,
    /// The highest submission that took a piece of it.
    sent_in: u64,
}

/// A copy queued: the copy, and the arena its bytes are in (`None`: a buffer
/// of its own, retired once sent).
struct Queued {
    copy: CopyUp,
    arena: Option<usize>,
}

#[derive(Default)]
struct Feed {
    /// The heap's title range this feed is of.
    start: usize,
    end: usize,
    /// The card buffer, once made and its fill queued, and its GPU address.
    card: Option<ID3D12Resource>,
    gpu: u64,
    arenas: Vec<Arena>,
    current: Option<usize>,
    queued: Vec<Queued>,
    /// With the check: every byte queued, as queued.
    model: Option<Vec<u8>>,
}

// SAFETY: the arenas' mappings are written only under `FEED`; D3D12 objects
// are free-threaded.
unsafe impl Send for Feed {}

static FEED: Mutex<Option<Feed>> = Mutex::new(None);

/// Since the last frame line: per [`Event`], announcements and bytes queued;
/// then ranges that could not be read, bytes of the first fill, sends, bytes
/// kept off the card's own ranges.
static COUNTS: [AtomicU64; 2 * EVENTS + 5] = [const { AtomicU64::new(0) }; 2 * EVENTS + 5];
const UNREAD: usize = 2 * EVENTS;
const FILLED: usize = 2 * EVENTS + 1;
const SENDS: usize = 2 * EVENTS + 2;
const KEPT_OFF: usize = 2 * EVENTS + 3;
/// Announcements that went into the copy before them ([`merging`]).
const MERGED: usize = 2 * EVENTS + 4;

/// `VICTORY_HEAP_FEED_MERGE=0`: every announcement is a copy of its own, as
/// in LARP. Otherwise (the default) one that follows on from the copy queued
/// just before it, in the card buffer and in upload memory alike, lengthens
/// that copy: the same bytes to the same place in the same order, in fewer
/// copies. In play this joined about 63 of 5,000 announcements a frame
/// (2026-12-05): they seldom lie in a row. What took the time was the copy
/// queue, which `crate::heapscatter` takes them off.
fn merging() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var_os("VICTORY_HEAP_FEED_MERGE").is_none_or(|v| v != "0"))
}
/// Flips seen.
static FLIPS: AtomicU64 = AtomicU64::new(0);

/// The part of `[address, address + len)` inside `[start, end)`.
fn clip_to(address: usize, len: usize, start: usize, end: usize) -> Option<(usize, usize)> {
    let (lo, hi) = (address.max(start), address.saturating_add(len).min(end));
    (lo < hi).then(|| (lo, hi - lo))
}

// Reused from larpcity/larp f2d29fea48a920b608c2e750d25ebfe06e0288c2,
// heapfeed.rs OutsidePieces, GPL-3.0-or-later. Length API retained for Classy.
const OUTSIDE_INLINE: usize = 4;

/// Stack-first storage for the disjoint pieces returned by [`outside`].
/// Typical announcements fit four pieces without allocating under `FEED`.
/// Larger exclusion lists spill safely; callers define GPU-owned ranges.
struct OutsidePieces {
    inline: [(usize, usize); OUTSIDE_INLINE],
    inline_len: usize,
    spilled: Vec<(usize, usize)>,
}

impl OutsidePieces {
    #[inline]
    fn new() -> Self {
        Self {
            inline: [(0, 0); OUTSIDE_INLINE],
            inline_len: 0,
            spilled: Vec::new(),
        }
    }

    #[inline]
    fn push(&mut self, piece: (usize, usize)) {
        if self.inline_len < OUTSIDE_INLINE {
            self.inline[self.inline_len] = piece;
            self.inline_len += 1;
        } else {
            self.spilled.push(piece);
        }
    }

    fn iter(&self) -> impl Iterator<Item = &(usize, usize)> {
        self.inline[..self.inline_len]
            .iter()
            .chain(self.spilled.iter())
    }
}

struct OutsideIntoIter {
    inline: [(usize, usize); OUTSIDE_INLINE],
    inline_idx: usize,
    inline_len: usize,
    spilled: std::vec::IntoIter<(usize, usize)>,
}

impl Iterator for OutsideIntoIter {
    type Item = (usize, usize);

    #[inline]
    fn next(&mut self) -> Option<Self::Item> {
        if self.inline_idx < self.inline_len {
            let item = self.inline[self.inline_idx];
            self.inline_idx += 1;
            Some(item)
        } else {
            self.spilled.next()
        }
    }
}

impl IntoIterator for OutsidePieces {
    type Item = (usize, usize);
    type IntoIter = OutsideIntoIter;

    #[inline]
    fn into_iter(self) -> Self::IntoIter {
        OutsideIntoIter {
            inline: self.inline,
            inline_idx: 0,
            inline_len: self.inline_len,
            spilled: self.spilled.into_iter(),
        }
    }
}

/// `[from, to)` without the ranges in `skip` (sorted and apart), in order.
fn outside(from: usize, len: usize, skip: &[(usize, usize)]) -> OutsidePieces {
    let to = from.saturating_add(len);
    let mut out = OutsidePieces::new();
    if from >= to {
        return out;
    }
    if skip.is_empty() || to <= skip[0].0 || from >= skip[skip.len() - 1].1 {
        out.push((from, to - from));
        return out;
    }
    let mut at = from;
    for &(a, b) in skip {
        if b <= at {
            continue;
        }
        if a >= to {
            break;
        }
        if a > at {
            out.push((at, a - at));
        }
        at = at.max(b);
        if at >= to {
            break;
        }
    }
    if at < to {
        out.push((at, to - at));
    }
    out
}

impl Feed {
    /// Upload memory for `len` bytes: (buffer, offset, data, arena). An arena
    /// is used again once nothing waits in it and the highest submission
    /// that took a piece of it has finished.
    fn cut(&mut self, len: u64, align: u64) -> Option<(ID3D12Resource, u64, *mut u8, Option<usize>)> {
        let host = crate::host::host()?;
        if len > ARENA_PIECE_MOST {
            let (buffer, data) = host.upload_buffer_own(len)?;
            return Some((buffer, 0, data, None));
        }
        let piece = len.max(1);
        if self.current.is_none_or(|i| self.arenas[i].used.next_multiple_of(align) + piece > ARENA) {
            let finished = crate::host::submissions().1;
            let current = self.current;
            let free = self
                .arenas
                .iter()
                .position(|a| a.waiting == 0 && a.sent_in <= finished)
                .filter(|&i| Some(i) != current);
            let i = match free {
                Some(i) => i,
                None => {
                    let (buffer, data) = host.upload_buffer_own(ARENA)?;
                    crate::host::name(&buffer, || "heap feed: upload arena".into());
                    self.arenas.push(Arena { buffer, data, used: 0, waiting: 0, sent_in: 0 });
                    self.arenas.len() - 1
                }
            };
            self.arenas[i].used = 0;
            self.current = Some(i);
        }
        let i = self.current?;
        let a = &mut self.arenas[i];
        let at = a.used.next_multiple_of(align);
        a.used = at + piece;
        a.waiting += 1;
        // SAFETY: inside the arena's mapping (`ARENA` bytes).
        Some((a.buffer.clone(), at, unsafe { a.data.add(at as usize) }, Some(i)))
    }

    /// Reads `[address, address + len)` (inside the heap) from title memory
    /// and queues its copy to the card buffer. False if it could not be read
    /// or no upload memory could be had.
    fn queue(&mut self, address: usize, len: usize, event: Event) -> bool {
        let Some(card) = self.card.clone() else { return true };
        // Pieces 4-byte aligned (16 with VICTORY_HEAP_FEED_MERGE=0, as
        // before): announcements of whole words in a row lie in a row, and
        // are entries of the scatter's table (`crate::heapscatter`).
        let Some((from, offset, data, arena)) = self.cut(len as u64, if merging() { 4 } else { 16 }) else {
            stop(format_args!("no upload memory for {len} bytes"));
            return false;
        };
        // SAFETY: `data` is `len` bytes of upload memory of ours; the source is
        // title memory, which may fault: the copy then fails.
        if !unsafe { crate::safecopy::copy(data, address as *const u8, len) } {
            COUNTS[UNREAD].fetch_add(1, Ordering::Relaxed);
            if let Some(i) = arena {
                self.arenas[i].waiting -= 1;
            }
            return false;
        }
        let at = (address - self.start) as u64;
        if let Some(model) = &mut self.model {
            // SAFETY: just written, `len` bytes.
            model[at as usize..at as usize + len].copy_from_slice(unsafe { std::slice::from_raw_parts(data, len) });
        }
        COUNTS[2 * event as usize].fetch_add(1, Ordering::Relaxed);
        COUNTS[2 * event as usize + 1].fetch_add(len as u64, Ordering::Relaxed);
        QUEUED.store(true, Ordering::Release);
        if let Some(i) = arena
            && merging()
            && let Some(last) = self.queued.last_mut()
            && follows_on((last.arena, last.copy.at, last.copy.offset, last.copy.len), i, at, offset)
        {
            last.copy.len += len as u64;
            // The piece rides in the copy before it: one copy waits, not two.
            self.arenas[i].waiting -= 1;
            COUNTS[MERGED].fetch_add(1, Ordering::Relaxed);
            return true;
        }
        self.queued.push(Queued {
            copy: CopyUp { class: CopyClass::Heap, to: card, from, offset, at, len: len as u64 },
            arena,
        });
        true
    }
}

/// Whether a copy to `at` of the card buffer from `offset` of arena `arena`
/// begins where the copy before it, `(arena, at, offset, len)`, ends, in both.
fn follows_on(last: (Option<usize>, u64, u64, u64), arena: usize, at: u64, offset: u64) -> bool {
    let (last_arena, last_at, last_offset, len) = last;
    last_arena == Some(arena) && last_at + len == at && last_offset + len == offset
}

/// The title announced `[address, address + len)` written (its bytes final):
/// what of it lies in the heap, but the card's own ranges, goes up ahead of
/// the next host submission.
pub fn written(address: usize, len: usize, event: Event) {
    if !on() || len == 0 {
        return;
    }
    let Some((start, end)) = range() else { return };
    let Some((address, len)) = clip_to(address, len, start, end) else { return };
    let runs = {
        let cards = CARDS.lock().unwrap_or_else(|e| e.into_inner());
        outside(address, len, &cards)
    };
    let kept: usize = len - runs.iter().map(|r| r.1).sum::<usize>();
    if kept > 0 {
        COUNTS[KEPT_OFF].fetch_add(kept as u64, Ordering::Relaxed);
    }
    let mut feed = FEED.lock().unwrap_or_else(|e| e.into_inner());
    if let Some(feed) = feed.as_mut() {
        for (at, n) in runs {
            feed.queue(at, n, event);
        }
    }
}

/// The card buffer is made and the whole heap queued from title memory:
/// in chunks of their own upload memory, piece by piece where a chunk cannot
/// be read whole (what cannot be read is left zero, and counted).
fn fill(host: &crate::host::Host, start: usize, end: usize) -> Option<Feed> {
    let len = end - start;
    let card = host.uav_buffer(len as u64)?;
    crate::host::name(&card, || format!("heap feed: the title's graphics heap {start:#x}+{len:#x}"));
    // SAFETY: a live buffer.
    let gpu = unsafe { card.GetGPUVirtualAddress() };
    let mut feed = Feed { start, end, card: Some(card), gpu, ..Default::default() };
    if check_asked() {
        feed.model = Some(vec![0; len]);
    }
    let mut at = start;
    while at < end {
        let n = FILL_CHUNK.min(end - at);
        if !feed.queue(at, n, Event::Fill) {
            if STOPPED.load(Ordering::Acquire) {
                return None;
            }
            // Piece by piece: the readable ones.
            let mut p = at;
            while p < at + n {
                feed.queue(p, PIECE.min(at + n - p), Event::Fill);
                p += PIECE;
            }
        }
        at += n;
    }
    // The fill is counted apart from the announcements.
    COUNTS[2 * Event::Fill as usize].store(0, Ordering::Relaxed);
    COUNTS[2 * Event::Fill as usize + 1].store(0, Ordering::Relaxed);
    COUNTS[FILLED].fetch_add(len as u64, Ordering::Relaxed);
    Some(feed)
}

/// The feed, begun if it is not yet and the heap is found. `None` while the
/// heap is not found, or once the feed stopped.
fn begun<'a>(guard: &'a mut std::sync::MutexGuard<'static, Option<Feed>>, host: &crate::host::Host) -> Option<&'a mut Feed> {
    if guard.is_none() {
        let (start, end) = range()?;
        if !crate::safecopy::on() {
            stop(format_args!("it reads title memory with the safe copy, which is off (VICTORY_SAFE_COPY=0)"));
            return None;
        }
        match fill(host, start, end) {
            Some(feed) => {
                tracing::info!("heap feed: card buffer made, {} MB queued from title memory", (end - start) >> 20);
                **guard = Some(feed);
            }
            None => {
                stop(format_args!("its card buffer, or upload memory for its first fill, could not be made"));
                return None;
            }
        }
    }
    guard.as_mut()
}

/// Bound mode: the fed card buffer for the title buffer `[start, start +
/// len)` of the heap, made and its fill queued if it is not yet: (buffer,
/// offset of `start` in it, GPU address of `start`). `None` when the heap is
/// not bound or the buffer lies not wholly in it: the caller makes a copy as
/// before.
pub(crate) fn card_for(start: u64, len: u64) -> Option<(ID3D12Resource, u64, u64)> {
    // Asked under the shadow table's lock: the heap is found elsewhere (the
    // flip, a submission), never here, since finding it takes that lock.
    if mode() != Mode::Bind || !on() {
        return None;
    }
    if !holds(start, len) {
        return None;
    }
    let host = crate::host::host()?;
    let mut guard = FEED.lock().unwrap_or_else(|e| e.into_inner());
    let feed = begun(&mut guard, &host)?;
    let offset = start - feed.start as u64;
    Some((feed.card.clone()?, offset, feed.gpu + offset))
}

/// Ahead of host submission `number`'s lists: the feed is begun if it is not
/// yet, and every copy queued so far goes to the copy queue; the caller's
/// queue then goes behind them (`copyq::behind`).
pub(crate) fn send(host: &crate::host::Host, number: u64) {
    if !on() {
        return;
    }
    if range().is_none() {
        locate_from();
    }
    let mut guard = FEED.lock().unwrap_or_else(|e| e.into_inner());
    let Some(feed) = begun(&mut guard, host) else { return };
    if !QUEUED.swap(false, Ordering::AcqRel) {
        return;
    }
    let queued = std::mem::take(&mut feed.queued);
    let copies: Vec<CopyUp> = queued
        .iter()
        .map(|q| CopyUp {
            class: q.copy.class,
            to: q.copy.to.clone(),
            from: q.copy.from.clone(),
            offset: q.copy.offset,
            at: q.copy.at,
            len: q.copy.len,
        })
        .collect();
    // SAFETY: upload memory whose bytes are written, and the feed's card
    // buffer (a buffer of the host's, common between submissions); the arenas
    // are kept, and buffers of their own retired, until this submission has
    // finished, which runs behind the copies.
    // Bound: as one scatter on the host queue ahead of the submission
    // (`crate::heapscatter`), the copy queue if that cannot be had.
    let scattered = binding() && crate::heapscatter::on() && {
        let places: Vec<crate::heapscatter::Place> = queued
            .iter()
            .map(|q| crate::heapscatter::Place {
                source: windows::core::Interface::as_raw(&q.copy.from) as usize,
                at: q.copy.at,
                offset: q.copy.offset,
                len: q.copy.len,
                arena: q.arena.is_some(),
            })
            .collect();
        let mut table_arena: Option<Option<usize>> = None;
        // SAFETY: as for the copy queue below; the table's piece is an
        // arena's, kept like the copies' until this submission has finished.
        let sent = unsafe {
            crate::heapscatter::send(&host.device, host.direct_queue(), number, &copies, &places, |len| {
                let (buffer, offset, data, arena) = feed.cut(len, 16)?;
                if arena.is_none() {
                    // A buffer of its own: kept until this submission has finished.
                    crate::host::retire(buffer.clone());
                }
                table_arena = Some(arena);
                Some((buffer, offset, data))
            })
        };
        // Oversized tables use their own buffer, retired above.
        if let Some(Some(i)) = table_arena {
            let a = &mut feed.arenas[i];
            a.waiting = a.waiting.saturating_sub(1);
            if sent {
                a.sent_in = a.sent_in.max(number);
            }
        }
        sent
    };
    if !scattered && !unsafe { crate::host::copyq::send(host, &copies) } {
        // Bound, the card buffer would go stale: that is not "nothing else
        // changes", so say it louder.
        if mode() == Mode::Bind {
            tracing::error!("heap feed: the copy queue could not be had while the heap is bound; the picture may go stale");
        }
        stop(format_args!("the copy queue could not be had"));
        return;
    }
    COUNTS[SENDS].fetch_add(1, Ordering::Relaxed);
    for q in queued {
        match q.arena {
            Some(i) => {
                let a = &mut feed.arenas[i];
                a.waiting = a.waiting.saturating_sub(1);
                a.sent_in = a.sent_in.max(number);
            }
            None => crate::host::retire(q.copy.from),
        }
    }
}

/// The title's frame heaps flipped: with the check, every [`CHECK_FLIPS`]
/// flips title memory is compared with the bytes queued, but the card's own
/// ranges and the transient pool.
pub fn flipped() {
    if !on() || !check_asked() {
        return;
    }
    let flips = FLIPS.fetch_add(1, Ordering::Relaxed) + 1;
    if !flips.is_multiple_of(CHECK_FLIPS) {
        return;
    }
    let started = std::time::Instant::now();
    let mut skipped = CARDS.lock().unwrap_or_else(|e| e.into_inner()).clone();
    skipped.push(*TRANSIENT.lock().unwrap_or_else(|e| e.into_inner()));
    let regions = REGIONS.lock().unwrap_or_else(|e| e.into_inner()).clone();
    let feed = FEED.lock().unwrap_or_else(|e| e.into_inner());
    let Some((model, base, len)) = feed.as_ref().and_then(|f| Some((f.model.as_ref()?, f.start, f.end - f.start))) else {
        return;
    };
    let pieces = len.div_ceil(PIECE);
    let mut now = vec![0u8; PIECE];
    let (mut differ, mut unread, mut bytes, mut left_out) = (0usize, 0usize, 0usize, 0usize);
    let mut first: Vec<usize> = Vec::new();
    for p in 0..pieces {
        let at = p * PIECE;
        let n = PIECE.min(len - at);
        let (from, to) = (base + at, base + at + n);
        if skipped.iter().any(|&(a, b)| a < to && from < b) {
            left_out += 1;
            continue;
        }
        // SAFETY: our buffer of `PIECE` bytes; title memory may fault.
        if !unsafe { crate::safecopy::copy(now.as_mut_ptr(), from as *const u8, n) } {
            unread += 1;
            continue;
        }
        let was = &model[at..at + n];
        if was != &now[..n] {
            differ += 1;
            bytes += was.iter().zip(&now[..n]).filter(|(a, b)| a != b).count();
            if first.len() < 8 {
                first.push(from);
            }
        }
    }
    drop(feed);
    let first: Vec<String> = first
        .iter()
        .map(|&a| match regions.iter().find(|r| r.from <= a && a < r.to) {
            Some(r) => format!("{a:#x} ({})", r.name),
            None => format!("{a:#x}"),
        })
        .collect();
    tracing::info!(
        "heap feed check (VICTORY_HEAP_FEED_CHECK=1) at flip {flips}: {differ} of {pieces} pieces of 64 KiB differ from \
         the bytes the feed sent ({:.2} MB of bytes), {unread} could not be read, {left_out} left out (the card's own \
         frame heap buffers, the transient pool); first: [{}]; {:.1} ms",
        bytes as f64 / 1048576.0,
        first.join(", "),
        started.elapsed().as_secs_f64() * 1000.0,
    );
}

/// The frame line of the feed: announcements and megabytes queued by event,
/// ranges that could not be read, the fill, sends. Said only while it is on.
pub(crate) fn line(frames: f64) {
    if !on() {
        return;
    }
    let c: [u64; 2 * EVENTS + 5] = std::array::from_fn(|i| COUNTS[i].swap(0, Ordering::Relaxed));
    let n = |v: u64| v as f64 / frames;
    let mb = |v: u64| v as f64 / 1048576.0 / frames;
    let events: Vec<String> = (0..EVENTS - 1)
        .filter(|&e| c[2 * e] > 0)
        .map(|e| format!("{} {:.1} ({:.2} MB)", EVENT_NAMES[e], n(c[2 * e]), mb(c[2 * e + 1])))
        .collect();
    tracing::info!(
        "heap feed per frame ({}): {}; constant buffers read in the heap {:.0}, copied {:.0}; kept off the card's          own {:.2} MB, unreadable {:.1}, sends {:.1}, announcements joined to the copy before {:.1}; filled {:.0} MB",
        if binding() { "bound" } else { "beside the copies" },
        if events.is_empty() { "nothing announced".to_owned() } else { events.join(", ") },
        n(CONSTANTS[0].swap(0, Ordering::Relaxed)),
        n(CONSTANTS[1].swap(0, Ordering::Relaxed)),
        mb(c[KEPT_OFF]),
        n(c[UNREAD]),
        n(c[SENDS]),
        n(c[MERGED]),
        c[FILLED] as f64 / 1048576.0,
    );
    if let Some(part) = crate::heapscatter::line_part(frames) {
        tracing::info!("heap feed per frame, sent {part}");
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_copy_that_follows_on_in_both_joins() {
        // In a row in the card buffer and in upload memory, the same arena: one copy.
        assert!(follows_on((Some(2), 4096, 128, 512), 2, 4608, 640));
        // A gap in the card buffer, a gap in upload memory, another arena, an own buffer: not.
        assert!(!follows_on((Some(2), 4096, 128, 512), 2, 4610, 640));
        assert!(!follows_on((Some(2), 4096, 128, 512), 2, 4608, 656));
        assert!(!follows_on((Some(2), 4096, 128, 512), 3, 4608, 640));
        assert!(!follows_on((None, 4096, 128, 512), 2, 4608, 640));
        // Backwards (the next one ends where the last begins): not.
        assert!(!follows_on((Some(2), 4096, 128, 512), 2, 3584, 640));
    }

    #[test]
    fn clip_keeps_the_heap_part() {
        let (s, e) = (0x34e1_0000, 0x34e1_0000 + HEAP_LEN);
        assert_eq!(clip_to(0, 16, s, e), None);
        assert_eq!(clip_to(e, 16, s, e), None);
        assert_eq!(clip_to(s - 8, 16, s, e), Some((s, 8)));
        assert_eq!(clip_to(e - 4, 16, s, e), Some((e - 4, 4)));
        assert_eq!(clip_to(s + 100, 0, s, e), None);
        assert_eq!(PIECES, 2784);
    }

    #[test]
    fn the_cards_own_ranges_are_never_copied_to() {
        let cards = [(100, 200), (300, 400)];
        assert_eq!(outside(0, 50, &cards).into_iter().collect::<Vec<_>>(), vec![(0, 50)]);
        assert_eq!(outside(150, 10, &cards).into_iter().collect::<Vec<_>>(), vec![]);
        assert_eq!(outside(50, 100, &cards).into_iter().collect::<Vec<_>>(), vec![(50, 50)]);
        assert_eq!(outside(150, 200, &cards).into_iter().collect::<Vec<_>>(), vec![(200, 100)]);
        assert_eq!(outside(0, 500, &cards).into_iter().collect::<Vec<_>>(), vec![(0, 100), (200, 100), (400, 100)]);
        assert_eq!(outside(400, 10, &cards).into_iter().collect::<Vec<_>>(), vec![(400, 10)]);
        assert_eq!(outside(399, 2, &cards).into_iter().collect::<Vec<_>>(), vec![(400, 1)]);
    }

    fn allocating_outside(
        address: usize,
        len: usize,
        cards: &[(usize, usize)],
    ) -> Vec<(usize, usize)> {
        let end = address.saturating_add(len);
        let mut runs = Vec::new();
        let mut at = address;
        for &(a, b) in cards {
            if b <= at || a >= end {
                continue;
            }
            if a > at {
                runs.push((at, a - at));
            }
            at = at.max(b);
            if at >= end {
                break;
            }
        }
        if at < end {
            runs.push((at, end - at));
        }
        runs
    }

    #[test]
    fn stack_ranges_match_the_previous_feed_and_spill_without_losing_bytes() {
        for cards in [
            vec![],
            vec![(100, 200), (300, 400)],
            vec![
                (10, 20),
                (30, 40),
                (50, 60),
                (70, 80),
                (90, 100),
                (110, 120),
            ],
        ] {
            for address in (0..450).step_by(7) {
                for len in (0..550).step_by(11) {
                    let got = outside(address, len, &cards);
                    assert_eq!(
                        got.iter().copied().collect::<Vec<_>>(),
                        allocating_outside(address, len, &cards)
                    );
                    assert_eq!(
                        got.into_iter().collect::<Vec<_>>(),
                        allocating_outside(address, len, &cards)
                    );
                }
            }
        }
        assert!(
            outside(0, 500, &[(100, 200), (300, 400)])
                .spilled
                .is_empty()
        );
        assert!(
            !outside(
                0,
                150,
                &[
                    (10, 20),
                    (30, 40),
                    (50, 60),
                    (70, 80),
                    (90, 100),
                    (110, 120)
                ]
            )
            .spilled
            .is_empty()
        );
        assert_eq!(
            outside(usize::MAX - 4, 10, &[])
                .into_iter()
                .collect::<Vec<_>>(),
            vec![(usize::MAX - 4, 4)]
        );
    }

    #[test]
    #[ignore = "explicit synthetic CPU benchmark, not a gameplay FPS result"]
    fn bench_heap_announcement_ranges() {
        use std::{hint::black_box, time::Instant};
        let cards = [(100, 200), (300, 400)];
        let inputs = [(0, 80), (120, 40), (250, 100), (0, 500)];
        let n = 2_000_000;
        let mut sums = [0usize; 2];
        let before = Instant::now();
        for i in 0..n {
            let (at, len) = inputs[i % 4];
            for (_, len) in allocating_outside(black_box(at), black_box(len), black_box(&cards)) {
                sums[0] += black_box(len);
            }
        }
        let old = before.elapsed();
        let before = Instant::now();
        for i in 0..n {
            let (at, len) = inputs[i % 4];
            for (_, len) in outside(black_box(at), black_box(len), black_box(&cards)) {
                sums[1] += black_box(len);
            }
        }
        let new = before.elapsed();
        assert_eq!(sums[0], sums[1]);
        println!(
            "SYNTHETIC {n} heap announcements: allocating {:.3} ms; stack-first {:.3} ms; {:.2}x",
            old.as_secs_f64() * 1000.0,
            new.as_secs_f64() * 1000.0,
            old.as_secs_f64() / new.as_secs_f64()
        );
    }

    #[test]
    fn the_modes_are_read_as_asked() {
        assert_eq!(mode_of(None), Mode::Off);
        assert_eq!(mode_of(Some("")), Mode::Off);
        assert_eq!(mode_of(Some("0")), Mode::Off);
        assert_eq!(mode_of(Some(" Shadow ")), Mode::Shadow);
        assert_eq!(mode_of(Some("bind")), Mode::Bind);
        assert_eq!(mode_of(Some("1")), Mode::Bind);
    }

    #[test]
    fn the_fed_buffer_is_clamped_as_a_copy_unless_asked() {
        // Read once; a test process does not set it.
        if std::env::var_os("VICTORY_HEAP_FEED_ORDER").is_none() {
            assert!(!fed_in_place_order());
        }
    }

    #[test]
    fn off_unless_asked_and_hooked() {
        // The switch is read once; a test process does not set it.
        if mode() == Mode::Off {
            hooked();
            assert!(!on());
            assert!(!binding());
            written(0x34e1_0000, 64, Event::WriteBack);
            assert!(!QUEUED.load(Ordering::Relaxed));
            assert!(card_for(0x34e1_0000, 64).is_none());
            assert!(!holds(0x34e1_0000, 64));
        }
    }
}
