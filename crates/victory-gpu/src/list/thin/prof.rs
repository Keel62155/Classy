//! `VICTORY_LIST_PROFILE=1` (off by default): where the translating threads'
//! time goes, by kind of call and, inside draws and dispatches, by part of
//! `crate::draw`'s preparation ([`mark`]); and how much of it repeats the
//! frame before: a call whose words (with the copies of what it points at)
//! were translated in the previous frame, a segment (the calls up to and with
//! a draw, dispatch, clear or copy) likewise, and a whole list. What a call
//! names (descriptor tables' contents, memory behind addresses) is not hashed.

use super::{Plain, held};
use super::{BARRIER, BARRIER_GROUPS, BLEND_FACTOR, CLEAR_DSV, CLEAR_RTV, COMPUTE_CONSTANTS, COPY_TEXTURE};
use super::{EXTERNAL, GRAPHICS_CONSTANTS, HEAPS, INDEX_BUFFER, SCISSORS, TARGETS, UPLOAD};
use super::{VERTEX_BUFFERS, VIEWPORTS};
use std::cell::{Cell, RefCell};
use std::sync::atomic::{AtomicU64, Ordering::Relaxed};
use std::sync::{Mutex, OnceLock};
use std::time::Instant;

pub(crate) fn on() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var("VICTORY_LIST_PROFILE").is_ok_and(|v| v == "1"))
}

const CLASSES: [&str; 10] = [
    "draw",
    "dispatch",
    "tables+heaps",
    "root consts/views",
    "pipeline+topology",
    "fixed state+ib/vb",
    "targets+clears",
    "barriers/sync/writes",
    "copies/resolves",
    "reset/close/upload/ours",
];
const SUBS: [&str; 6] = ["early textures", "heaps/rootsig/pso", "tables+samplers", "root data/views", "vb/ib", "target states"];

/// The kind of a call, and whether it ends a segment.
fn class(op: u64) -> (usize, bool) {
    use Plain as P;
    let is = |p: P| op == p as u64;
    if is(P::DRAW) || is(P::DRAW_INDEXED) || is(P::DISPATCH_MESH) || is(P::DISPATCH_MESH_X) || is(P::EXECUTE_INDIRECT) {
        (0, true)
    } else if is(P::DISPATCH) || is(P::DISPATCH_X) {
        (1, true)
    } else if is(P::COMPUTE_TABLE) || is(P::GRAPHICS_TABLE) || op == HEAPS {
        (2, false)
    } else if is(P::COMPUTE_CONSTANT)
        || is(P::GRAPHICS_CONSTANT)
        || is(P::COMPUTE_VIEW)
        || is(P::GRAPHICS_VIEW)
        || op == COMPUTE_CONSTANTS
        || op == GRAPHICS_CONSTANTS
    {
        (3, false)
    } else if is(P::SET_PIPELINE) || is(P::TOPOLOGY) {
        (4, false)
    } else if is(P::STENCIL_REF)
        || is(P::DEPTH_BOUNDS)
        || [VIEWPORTS, SCISSORS, BLEND_FACTOR, INDEX_BUFFER, VERTEX_BUFFERS].contains(&op)
    {
        (5, false)
    } else if op == TARGETS {
        (6, false)
    } else if op == CLEAR_RTV || op == CLEAR_DSV {
        (6, true)
    } else if op == BARRIER
        || op == BARRIER_GROUPS
        || is(P::WRITE32)
        || is(P::WRITE64)
        || is(P::WAIT_VALUE)
        || is(P::WAIT_VALUE64)
        || is(P::SYNC)
        || is(P::RESOLVE_QUERIES)
    {
        (7, false)
    } else if is(P::COPY_BUFFER)
        || is(P::COPY_RESOURCE)
        || is(P::COPY_RESOURCE_X)
        || is(P::COPY_MEMORY)
        || is(P::RESOLVE)
        || op == COPY_TEXTURE
    {
        (8, true)
    } else {
        (9, false)
    }
}

#[inline]
pub(crate) fn mix(h: u64, w: u64) -> u64 {
    (h ^ w).wrapping_mul(0x9e37_79b9_7f4a_7c15).rotate_left(27)
}

/// Hashes seen per frame, two frames' worth: a slot holds the hash with the
/// frame in its low 16 bits.
/// shortcut: a slot taken by another hash forgets the first (a few % of
/// ~100,000 a frame in 2^21 slots): repeats are a little undercounted.
const SLOTS: usize = 1 << 21;
fn seen(h: u64, frame: u64) -> bool {
    static T: OnceLock<Box<[AtomicU64]>> = OnceLock::new();
    let t = T.get_or_init(|| (0..2 * SLOTS).map(|_| AtomicU64::new(0)).collect());
    let i = (h >> 16) as usize & (SLOTS - 1);
    let tag = |f: u64| (h & !0xffff) | (f & 0xffff);
    let last = frame.wrapping_sub(1);
    let was = t[(last & 1) as usize * SLOTS + i].load(Relaxed) == tag(last);
    t[(frame & 1) as usize * SLOTS + i].store(tag(frame), Relaxed);
    was
}

/// Since the last line: per kind ns, calls, calls seen the frame before and
/// their ns; segments likewise, [0] as written, [1] with the descriptor
/// tables' handles and the root views' addresses left out (what a replay
/// would patch); per kind, how often it was the first call not seen of a
/// segment not seen (as [0] and [1]); lists; parts of the preparation.
static CLASS: [[AtomicU64; 4]; 10] = [const { [const { AtomicU64::new(0) }; 4] }; 10];
static SEG: [[AtomicU64; 4]; 2] = [const { [const { AtomicU64::new(0) }; 4] }; 2];
static BREAK: [[AtomicU64; 10]; 2] = [const { [const { AtomicU64::new(0) }; 10] }; 2];
static LISTS: Mutex<[u64; 4]> = Mutex::new([0; 4]);
static SUB: [AtomicU64; 6] = [const { AtomicU64::new(0) }; 6];

/// Inner parts of a stage's table preparation, timed with [`inner`]
/// (inclusive ones hold `readable` and `mirror` of theirs).
const INNERS: [&str; 7] = [
    "readable (states/uploads/refreshes, per use)",
    "host slots from records (mirror)",
    "entries read in place, incl.",
    "fresh tables' key hash",
    "fresh tables made before in the list, incl.",
    "fresh tables made anew, incl.",
    "samplers",
];
const N: usize = INNERS.len();

/// Stages' table preparations (tables and samplers): count, ns; of them whose
/// content ([`table_prep`]) was seen the frame before, count and ns; likewise
/// with constant buffers' addresses left out of the content; ns of each inner
/// part, of all and of the repeated ones (first hash).
static TAB: [AtomicU64; 8 + 2 * N] = [const { AtomicU64::new(0) }; 8 + 2 * N];

thread_local! {
    static LAST: Cell<Option<Instant>> = const { Cell::new(None) };
    static SUB_LOCAL: RefCell<[u64; 6]> = const { RefCell::new([0; 6]) };
    static FRAME: Cell<u64> = const { Cell::new(0) };
    /// ns of each inner part so far on this thread.
    static INNER: Cell<[u64; N]> = const { Cell::new([0; N]) };
    static TAB_LOCAL: Cell<[u64; 8 + 2 * N]> = const { Cell::new([0; 8 + 2 * N]) };
}

/// The time since the last [`mark`] is no part's (the profile's own work).
#[inline]
pub(crate) fn skip() {
    if on() {
        LAST.with(|l| {
            if l.get().is_some() {
                l.set(Some(Instant::now()));
            }
        });
    }
}

/// `f` timed into inner part `k` ([`INNERS`]).
#[inline]
pub(crate) fn inner<T>(k: usize, f: impl FnOnce() -> T) -> T {
    if !on() {
        return f();
    }
    let t = Instant::now();
    let r = f();
    let mut v = INNER.get();
    v[k] += t.elapsed().as_nanos() as u64;
    INNER.set(v);
    r
}

/// For [`since`]: now, if the profile is on.
#[inline]
pub(crate) fn now() -> Option<Instant> {
    on().then(Instant::now)
}

/// The time from `t` ([`now`]) to now into inner part `k`.
#[inline]
pub(crate) fn since(k: usize, t: Option<Instant>) {
    if let Some(t) = t {
        let mut v = INNER.get();
        v[k] += t.elapsed().as_nanos() as u64;
        INNER.set(v);
    }
}

/// Where a stage's table preparation begins: the time and the inner parts.
pub(crate) fn table_begin() -> (Instant, [u64; N]) {
    (Instant::now(), INNER.get())
}

/// A stage's table preparation ends: `content`, the hashes of what it read
/// (the shader's plan, the descriptors' bytes in the ranges it reads, not
/// where they are; the second without constant buffers' addresses; the
/// third that of only the entries the shader names).
pub(crate) fn table_prep((content, no_cbv, named): (u64, u64, u64), (t, inner): (Instant, [u64; N])) {
    let ns = t.elapsed().as_nanos() as u64;
    let now = INNER.get();
    let frame = FRAME.get();
    let rep = seen(mix(content, 0x7ab1e), frame);
    let rep2 = seen(mix(no_cbv, 0x7ab2e), frame);
    let rep3 = seen(mix(named, 0x7ab3e), frame);
    let mut v = TAB_LOCAL.get();
    let at = |r: bool| if r { ns } else { 0 };
    for (a, b) in v.iter_mut().zip([1, ns, u64::from(rep), at(rep), u64::from(rep2), at(rep2), u64::from(rep3), at(rep3)]) {
        *a += b;
    }
    for k in 0..N {
        let d = now[k] - inner[k];
        v[8 + k] += d;
        v[8 + N + k] += if rep { d } else { 0 };
    }
    TAB_LOCAL.set(v);
}

/// Part `k` of a draw's or dispatch's preparation ends here.
#[inline]
pub(crate) fn mark(k: usize) {
    if !on() {
        return;
    }
    LAST.with(|l| {
        if let Some(t) = l.get() {
            let now = Instant::now();
            SUB_LOCAL.with_borrow_mut(|s| s[k] += (now - t).as_nanos() as u64);
            l.set(Some(now));
        }
    });
}

/// A list was translated to its end: the hash of all of it and the time.
pub(super) fn list_done(h: u64, ns: u64, frame: u64) {
    let rep = seen(mix(h, 0x11), frame);
    let mut l = held(&LISTS);
    l[0] += 1;
    l[1] += ns;
    l[2] += u64::from(rep);
    l[3] += if rep { ns } else { 0 };
}

/// A call: kind, hash, hash with what a replay would patch left out, and
/// whether it ends a segment.
type Call = (usize, u64, u64, bool);

/// One translation of a stream.
pub(super) struct Prof {
    frame: u64,
    last: Instant,
    prev: Option<Call>,
    class: [[u64; 4]; 10],
    seg: [[u64; 4]; 2],
    seg_h: [u64; 2],
    seg_ns: u64,
    seg_miss: [Option<usize>; 2],
    breaks: [[u64; 10]; 2],
    h: u64,
    ns: u64,
}

impl Prof {
    pub(super) fn new(frame: u64) -> Self {
        FRAME.set(frame);
        Prof {
            frame,
            last: Instant::now(),
            prev: None,
            class: [[0; 4]; 10],
            seg: [[0; 4]; 2],
            seg_h: [0; 2],
            seg_ns: 0,
            seg_miss: [None; 2],
            breaks: [[0; 10]; 2],
            h: 0,
            ns: 0,
        }
    }

    /// The call before ends now.
    fn close(&mut self) -> Instant {
        let now = Instant::now();
        let dt = (now - self.last).as_nanos() as u64;
        self.last = now;
        if let Some((c, h, patched, action)) = self.prev.take() {
            let rep = seen(h, self.frame);
            let k = &mut self.class[c];
            k[0] += dt;
            k[1] += 1;
            k[2] += u64::from(rep);
            k[3] += if rep { dt } else { 0 };
            for (v, (h, rep)) in [(h, rep), (patched, rep || patched != h)].into_iter().enumerate() {
                if !rep && self.seg_miss[v].is_none() {
                    self.seg_miss[v] = Some(c);
                }
                self.seg_h[v] = mix(self.seg_h[v], h);
            }
            self.seg_ns += dt;
            self.h = mix(self.h, h);
            self.ns += dt;
            if action {
                self.segment();
            }
        }
        now
    }

    fn segment(&mut self) {
        if self.seg_h[0] == 0 {
            return;
        }
        for v in 0..2 {
            let rep = seen(mix(self.seg_h[v], 0x5e9 + v as u64), self.frame);
            let s = &mut self.seg[v];
            s[0] += 1;
            s[1] += self.seg_ns;
            s[2] += u64::from(rep);
            s[3] += if rep { self.seg_ns } else { 0 };
            if !rep && let Some(c) = self.seg_miss[v] {
                self.breaks[v][c] += 1;
            }
        }
        (self.seg_h, self.seg_ns, self.seg_miss) = ([0; 2], 0, [None; 2]);
    }

    /// A call begins.
    pub(super) fn op(&mut self, op: u64, w: &[u64]) {
        use Plain as P;
        let now = self.close();
        let (c, action) = class(op);
        // (Our boxes: a new address each time, nothing of the title's.)
        let h = if op == UPLOAD || op == EXTERNAL { mix(1, op) } else { w.iter().fold(mix(1, op), |h, &x| mix(h, x)) };
        let patched = if [P::COMPUTE_TABLE, P::GRAPHICS_TABLE, P::COMPUTE_VIEW, P::GRAPHICS_VIEW]
            .into_iter()
            .any(|p| op == p as u64)
        {
            mix(mix(2, op), w.first().copied().unwrap_or(0))
        } else {
            h
        };
        self.prev = Some((c, h, patched, action));
        LAST.set(Some(now));
    }

    /// The stream is done: its totals counted; its hash and time.
    pub(super) fn end(&mut self) -> (u64, u64) {
        self.close();
        self.segment();
        LAST.set(None);
        let add = |to: &[AtomicU64], from: &[u64]| {
            for (a, &b) in to.iter().zip(from) {
                a.fetch_add(b, Relaxed);
            }
        };
        for (k, v) in CLASS.iter().zip(&self.class) {
            add(k, v);
        }
        for v in 0..2 {
            add(&SEG[v], &self.seg[v]);
            add(&BREAK[v], &self.breaks[v]);
        }
        SUB_LOCAL.with_borrow_mut(|s| {
            add(&SUB, s);
            *s = [0; 6];
        });
        add(&TAB, &TAB_LOCAL.take());
        (self.h, self.ns)
    }
}

/// For the frame-rate line.
pub(super) fn line(frames: f64) {
    if !on() {
        return;
    }
    let f = frames.max(1.0);
    let ms = |ns: u64| ns as f64 / 1e6 / f;
    let pct = |a: u64, b: u64| 100.0 * a as f64 / b.max(1) as f64;
    let c: Vec<[u64; 4]> = CLASS.iter().map(|k| std::array::from_fn(|i| k[i].swap(0, Relaxed))).collect();
    let all: [u64; 4] = std::array::from_fn(|i| c.iter().map(|k| k[i]).sum());
    let classes: Vec<String> = c
        .iter()
        .zip(CLASSES)
        .filter(|(k, _)| k[1] > 0)
        .map(|(k, n)| {
            format!(
                "{n} {:.2} ms ({:.0} %) {:.0} calls rep {:.0}/{:.0} %",
                ms(k[0]),
                pct(k[0], all[0]),
                k[1] as f64 / f,
                pct(k[2], k[1]),
                pct(k[3], k[0])
            )
        })
        .collect();
    let subs: Vec<String> = SUB.iter().zip(SUBS).map(|(s, n)| format!("{n} {:.2}", ms(s.swap(0, Relaxed)))).collect();
    let segs: Vec<String> = (0..2)
        .map(|v| {
            let s: [u64; 4] = std::array::from_fn(|i| SEG[v][i].swap(0, Relaxed));
            let b: Vec<u64> = BREAK[v].iter().map(|x| x.swap(0, Relaxed)).collect();
            let b_all = b.iter().sum();
            let breaks: Vec<String> =
                b.iter().zip(CLASSES).filter(|(x, _)| **x > 0).map(|(x, n)| format!("{n} {:.0} %", pct(*x, b_all))).collect();
            format!(
                "{} {:.0}, rep {:.1} % (by time {:.1} %), kind of the first new call of a new one: {}",
                ["segments as written", "segments with table handles and root view addresses left out"][v],
                s[0] as f64 / f,
                pct(s[2], s[0]),
                pct(s[3], s[1]),
                breaks.join(", ")
            )
        })
        .collect();
    let t: [u64; 8 + 2 * N] = std::array::from_fn(|i| TAB[i].swap(0, Relaxed));
    let inners: Vec<String> =
        INNERS.iter().enumerate().map(|(k, n)| format!("{n} {:.2} (in repeats {:.2})", ms(t[8 + k]), ms(t[8 + N + k]))).collect();
    tracing::info!(
        "table content (VICTORY_LIST_PROFILE) per frame: stages' table preparations {:.0}, {:.2} ms; content seen the frame before {:.1} % (by time {:.1} %, {:.2} ms); \
         without constant buffers' addresses {:.1} % (by time {:.1} %); only the entries the shader names, without those addresses {:.1} % (by time {:.1} %); inside, ms: {}",
        t[0] as f64 / f,
        ms(t[1]),
        pct(t[2], t[0]),
        pct(t[3], t[1]),
        ms(t[3]),
        pct(t[4], t[0]),
        pct(t[5], t[1]),
        pct(t[6], t[0]),
        pct(t[7], t[1]),
        inners.join(", "),
    );
    let l = std::mem::take(&mut *held(&LISTS));
    tracing::info!(
        "list profile (VICTORY_LIST_PROFILE) per frame: translating {:.2} ms (all threads), {:.0} calls, repeated from the frame before {:.1} % (by time {:.1} %); \
         by kind (rep by count/by time): {}; inside draws/dispatches, ms: {}; {}; lists {:.1}, rep {:.1} % (by time {:.1} %)",
        ms(all[0]),
        all[1] as f64 / f,
        pct(all[2], all[1]),
        pct(all[3], all[0]),
        classes.join(", "),
        subs.join(", "),
        segs.join("; "),
        l[0] as f64 / f,
        pct(l[2], l[0]),
        pct(l[3], l[1]),
    );
}

#[cfg(test)]
mod tests {
    #[test]
    fn a_hash_counts_as_seen_only_the_frame_after() {
        let h = 0x1234_5678_9abc_def0;
        assert!(!super::seen(h, 10));
        assert!(super::seen(h, 11));
        assert!(!super::seen(h, 13));
    }
}
