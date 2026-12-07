//! Fewer compares of big copies in the card's memory (`VICTORY_LAZY_COMPARE_MB=<MiB>`,
//! off by default).
//!
//! A copy whose shader writes are declared is compared on the card after
//! every submission, every declared piece. For the constants heap
//! (174 MB) that is 2.2 GB of the card's reads a frame to find about
//! 2.6 MB that shaders wrote. With this switch, of a copy at least that
//! large, a submission compares only:
//!
//! - the pieces found written lately ("hot", for `VICTORY_LAZY_HOT`
//!   compares, 64 by default, after the last time one was found written);
//! - the pieces about to be sent up that were left out of a compare since
//!   their last one ("forced": they are not hashed again when sent, so the
//!   compare still sees what shaders wrote there before);
//! - the next `VICTORY_LAZY_SWEEP` pieces (128 by default) of those left
//!   out, in turn, so a piece written for the first time is found within a
//!   sweep of the copy.
//!
//! The other declared pieces are left out and marked pending; their hashes
//! stay as they were, so what shaders wrote there is found when the sweep
//! or a send reaches them. These compares store the hashes they make
//! (mode 2), so a piece the CPU sent up and nothing wrote is not found
//! again. What is found is fetched and merged as before: a merge takes only
//! the bytes that differ from the CPU's side, so a piece found that nothing
//! wrote costs a fetch and nothing else. Left out: shader bytes in a 4 KiB
//! page that the CPU sends up before the piece's compare are lost.
//!
//! The send guard (`VICTORY_LAZY_GUARD`, on unless `0`), an addition of the
//! AIO build: a piece both sent up by the CPU and found written by shaders
//! (at any time) is compared every time it is declared, never left pending,
//! so that loss can happen at most on the first such mixed send of a piece,
//! not again. With `VICTORY_LAZY_NARROW` such pieces also count as written
//! lately. The log line's `risky` counts sends to pending pieces that shaders
//! had written before (where a loss is likely; a piece written for the first
//! time and sent before any compare found it is not counted), `guarded` the
//! pieces compared only for the guard, and `mixed_now` how many pieces the
//! guard holds.

use std::collections::HashMap;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Mutex, OnceLock};

use crate::shadow::{CardSpan, Shadow};

/// The smallest copy (bytes) taken this way, if on.
pub(super) fn min() -> Option<u64> {
    static MIN: OnceLock<Option<u64>> = OnceLock::new();
    *MIN.get_or_init(|| {
        let mb = std::env::var("VICTORY_LAZY_COMPARE_MB").ok()?.trim().parse::<u64>().ok().filter(|&mb| mb > 0)?;
        tracing::info!(
            mb,
            hot = hot_life(),
            sweep = sweep_len(),
            "copies in the card's memory this large are compared only where written lately, before a send, and in a sweep \
             (VICTORY_LAZY_COMPARE_MB)"
        );
        Some(mb << 20)
    })
}

fn hot_life() -> u8 {
    static N: OnceLock<u8> = OnceLock::new();
    *N.get_or_init(|| {
        std::env::var("VICTORY_LAZY_HOT")
            .ok()
            .and_then(|v| v.trim().parse().ok())
            .filter(|&n| n > 0)
            .unwrap_or(64)
    })
}

fn sweep_len() -> usize {
    static N: OnceLock<usize> = OnceLock::new();
    *N.get_or_init(|| {
        std::env::var("VICTORY_LAZY_SWEEP")
            .ok()
            .and_then(|v| v.trim().parse().ok())
            .unwrap_or(128)
    })
}

/// Whether what flights may write of such a copy counts, for the steps that
/// wait for flights or are done on the card in their order, as only its
/// pieces written lately (`VICTORY_LAZY_NARROW=1`, with
/// `VICTORY_LAZY_COMPARE_MB`). The skinning passes declare the whole
/// constants heap written; every constant read of it then waited or was
/// done on the card (5.5 ms a frame of planning on the submitting thread).
/// A piece written for the first time is read as the title has it until the
/// sweep finds it, as its write-back is late until then anyway.
pub(super) fn narrow() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| {
        let asked = std::env::var_os("VICTORY_LAZY_NARROW").is_some_and(|v| v == "1");
        let on = asked && min().is_some();
        if on {
            tracing::info!("flights' writes to big card copies count only where written lately (VICTORY_LAZY_NARROW)");
        } else if asked {
            tracing::warn!(
                "VICTORY_LAZY_NARROW=1 does nothing without VICTORY_LAZY_COMPARE_MB: what is written lately is known only \
                 from lazy compares"
            );
        }
        on
    })
}

/// Whether the send guard is on (`VICTORY_LAZY_GUARD`, on unless `0`).
fn guard() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| {
        let on = std::env::var_os("VICTORY_LAZY_GUARD").is_none_or(|v| v != "0");
        if min().is_some() {
            tracing::info!(on, "pieces both sent up and written by shaders are always compared (VICTORY_LAZY_GUARD)");
        }
        on
    })
}

/// Of the title range `[from, to)` of `shadow`: the parts in pieces written
/// lately, as title ranges.
pub(super) fn hot_within(shadow: &Shadow, from: usize, to: usize, out: &mut Vec<(usize, usize)>) {
    let start = shadow.span().0 as usize;
    let len = shadow.span().1 as usize;
    let (lo, hi) = (
        from.max(start) - start,
        to.min(start + len).saturating_sub(start),
    );
    if lo >= hi {
        return;
    }
    let (first, last) = (shadow.card_piece_of(lo), shadow.card_piece_of(hi - 1));
    let states = STATES.lock().unwrap_or_else(|e| e.into_inner());
    let Some(state) = states.as_ref().and_then(|s| s.get(&shadow.id())) else {
        return;
    };
    for piece in first..=last {
        if state.counts_written(piece as usize, guard()) {
            let (a, b) = piece_offsets(shadow, piece);
            let (a, b) = (a.max(lo) + start, b.min(hi) + start);
            match out.last_mut() {
                Some(last) if last.1 >= a => last.1 = last.1.max(b),
                _ => out.push((a, b)),
            }
        }
    }
}

/// Whether `shadow` is compared this way.
pub(super) fn on(shadow: &Shadow) -> bool {
    min().is_some_and(|min| shadow.span().1 >= min)
}

#[derive(Default)]
struct State {
    /// Per piece: compares left while it counts as written lately.
    hot: Vec<u8>,
    /// Per piece: left out of a compare since it was last compared.
    pending: Vec<bool>,
    /// Per piece: pending and sent up without being hashed again.
    forced: Vec<bool>,
    /// Per piece: ever sent up by the CPU (the send guard).
    sent_ever: Vec<bool>,
    /// Per piece: ever found written by shaders (the send guard).
    found_ever: Vec<bool>,
    cursor: usize,
}

/// What one piece's step did, for the stats.
#[derive(Debug, PartialEq, Eq)]
enum Pick {
    /// Compared now: written lately, or forced by a send.
    Now,
    /// Compared now only for the send guard.
    Guarded,
    /// Left out, pending.
    Left,
}

impl State {
    fn sized(&mut self, pieces: usize) {
        if self.hot.len() < pieces {
            self.hot.resize(pieces, 0);
            self.pending.resize(pieces, false);
            self.forced.resize(pieces, false);
            self.sent_ever.resize(pieces, false);
            self.found_ever.resize(pieces, false);
        }
    }

    /// Sent up by the CPU and found written by shaders: never left pending
    /// with the guard on.
    fn mixed(&self, p: usize) -> bool {
        self.sent_ever.get(p).copied().unwrap_or(false) && self.found_ever.get(p).copied().unwrap_or(false)
    }

    /// Counts as written lately (for [`narrow`]).
    fn counts_written(&self, p: usize, guard: bool) -> bool {
        self.hot.get(p).is_some_and(|&h| h > 0) || guard && self.mixed(p)
    }

    /// Piece `p` is sent up: whether it is hashed again now (`true`), or kept
    /// pending and forced into this submission's compare. The second value:
    /// the send may have lost shader bytes (pending, written before).
    fn sent(&mut self, p: usize, guard: bool) -> (bool, bool) {
        if p >= self.pending.len() {
            return (true, false);
        }
        if guard {
            self.sent_ever[p] = true;
        }
        if self.pending[p] {
            self.forced[p] = true;
            (false, self.found_ever[p])
        } else {
            (true, false)
        }
    }

    /// Piece `p` is declared written: compared now, or left pending.
    fn pick(&mut self, p: usize, guard: bool) -> Option<Pick> {
        let hot = *self.hot.get(p)?;
        let pick = if hot > 0 || self.forced[p] {
            Pick::Now
        } else if guard && self.mixed(p) {
            Pick::Guarded
        } else {
            self.pending[p] = true;
            return Some(Pick::Left);
        };
        self.pending[p] = false;
        self.forced[p] = false;
        Some(pick)
    }

    /// Piece `p` was compared, and found written or not.
    fn compared(&mut self, p: usize, flagged: bool, life: u8) -> bool {
        let Some(hot) = self.hot.get_mut(p) else {
            return false;
        };
        if flagged {
            *hot = life;
            self.found_ever[p] = true;
        } else {
            *hot = hot.saturating_sub(1);
        }
        flagged
    }
}

static STATES: Mutex<Option<HashMap<u64, State>>> = Mutex::new(None);
static STATES_USED: AtomicBool = AtomicBool::new(false);

/// Since the last line: pieces compared (hot, forced, swept), left out, found,
/// sends that may have lost shader bytes, compared only for the guard.
static STATS: [AtomicU64; 7] = [const { AtomicU64::new(0) }; 7];

fn with<R>(shadow: &Shadow, f: impl FnOnce(&mut State) -> R) -> R {
    let pieces = pieces_of(shadow);
    with_id(shadow.id(), pieces, f)
}

fn with_id<R>(id: u64, pieces: usize, f: impl FnOnce(&mut State) -> R) -> R {
    STATES_USED.store(true, Ordering::Release);
    let mut states = STATES.lock().unwrap_or_else(|e| e.into_inner());
    let state = states
        .get_or_insert_with(HashMap::new)
        .entry(id)
        .or_default();
    state.sized(pieces);
    f(state)
}

/// The last owning Arc is gone; flights cannot still use this history.
pub(super) fn shadow_released(shadow: &Shadow) {
    // The feature tracks only eligible large copies. Avoid serializing ordinary
    // small-buffer destruction on this map after the first large copy used it.
    if STATES_USED.load(Ordering::Acquire) && on(shadow) {
        released(shadow.id());
    }
}

/// Remove one eligible shadow's history, freeing its vectors outside the lock.
pub(super) fn released(id: u64) {
    if !STATES_USED.load(Ordering::Acquire) {
        return;
    }
    let removed = STATES
        .lock()
        .unwrap_or_else(|e| e.into_inner())
        .as_mut()
        .and_then(|states| states.remove(&id));
    // Free backing vectors outside the shared history mutex.
    drop(removed);
}

/// How many pieces the copy has (piece 0 holds offset 0).
fn pieces_of(shadow: &Shadow) -> usize {
    let len = shadow.span().1 as usize;
    if len == 0 {
        0
    } else {
        shadow.card_piece_of(len - 1) as usize + 1
    }
}

/// The offsets of the copy's piece `piece`.
fn piece_offsets(shadow: &Shadow, piece: u32) -> (usize, usize) {
    let full = shadow.card_run(0, usize::MAX);
    shadow.card_piece(&full, piece - full.first)
}

/// Contiguous runs of the sorted, unique `pieces`, as spans of the copy.
fn runs_of(shadow: &Shadow, pieces: &[u32]) -> Vec<CardSpan> {
    let mut out = Vec::new();
    let mut i = 0;
    while i < pieces.len() {
        let mut j = i + 1;
        while j < pieces.len() && pieces[j] == pieces[j - 1] + 1 {
            j += 1;
        }
        let lo = piece_offsets(shadow, pieces[i]).0;
        let hi = piece_offsets(shadow, pieces[j - 1]).1;
        if lo < hi {
            out.push(shadow.card_run(lo, hi));
        }
        i = j;
    }
    out
}

/// The hash passes after a send: of `runs`, the pending pieces are left
/// out (and forced into this submission's compare).
pub(super) fn hold_back(shadow: &Shadow, runs: Vec<CardSpan>) -> Vec<CardSpan> {
    let guard = guard();
    let mut risky = 0u64;
    let mut kept: Vec<u32> = with(shadow, |state| {
        let mut kept = Vec::new();
        for run in &runs {
            for piece in run.first..run.first + run.pieces {
                let (hash, lost) = state.sent(piece as usize, guard);
                if hash {
                    kept.push(piece);
                }
                risky += u64::from(lost);
            }
        }
        kept
    });
    STATS[5].fetch_add(risky, Ordering::Relaxed);
    kept.sort_unstable();
    kept.dedup();
    runs_of(shadow, &kept)
}

/// Of a declared `span` of the copy: the runs `[i0, i1)` of its pieces (by
/// index in the span) to compare now; the others are marked pending.
pub(super) fn select(shadow: &Shadow, span: &CardSpan) -> Vec<(u32, u32)> {
    let guard = guard();
    with(shadow, |state| {
        let mut out: Vec<(u32, u32)> = Vec::new();
        let (mut now, mut left, mut guarded) = (0u64, 0u64, 0u64);
        for i in 0..span.pieces {
            let p = (span.first + i) as usize;
            match state.pick(p, guard) {
                None => continue,
                Some(Pick::Left) => left += 1,
                Some(pick) => {
                    now += 1;
                    guarded += u64::from(pick == Pick::Guarded);
                    match out.last_mut() {
                        Some(last) if last.1 == i => last.1 = i + 1,
                        _ => out.push((i, i + 1)),
                    }
                }
            }
        }
        STATS[0].fetch_add(now, Ordering::Relaxed);
        STATS[3].fetch_add(left, Ordering::Relaxed);
        STATS[6].fetch_add(guarded, Ordering::Relaxed);
        out
    })
}

/// After the declared spans: the copy's forced pieces still pending, and the
/// next pending pieces of the sweep, as spans to compare now.
pub(super) fn sweep(shadow: &Shadow) -> Vec<CardSpan> {
    let pieces: Vec<u32> = with(shadow, |state| {
        let n = state.pending.len();
        let mut out = Vec::new();
        for p in 0..n {
            if state.forced[p] {
                state.forced[p] = false;
                state.pending[p] = false;
                out.push(p as u32);
            }
        }
        STATS[1].fetch_add(out.len() as u64, Ordering::Relaxed);
        let (mut taken, mut looked) = (0, 0);
        while taken < sweep_len() && looked < n {
            let p = state.cursor % n.max(1);
            state.cursor = (p + 1) % n.max(1);
            looked += 1;
            if state.pending[p] {
                state.pending[p] = false;
                out.push(p as u32);
                taken += 1;
            }
        }
        STATS[2].fetch_add(taken as u64, Ordering::Relaxed);
        out
    });
    let mut pieces = pieces;
    pieces.sort_unstable();
    pieces.dedup();
    runs_of(shadow, &pieces)
}

/// A compared piece of the copy was found written (`flagged`) or not.
pub(super) fn found(shadow: &Shadow, span: &CardSpan, flagged: impl Fn(u32) -> bool) {
    let life = hot_life();
    let mut hits = 0;
    with(shadow, |state| {
        for i in 0..span.pieces {
            hits += u64::from(state.compared((span.first + i) as usize, flagged(i), life));
        }
    });
    STATS[4].fetch_add(hits, Ordering::Relaxed);
    log();
}

fn log() {
    static LAST: Mutex<Option<std::time::Instant>> = Mutex::new(None);
    let mut last = LAST.lock().unwrap_or_else(|e| e.into_inner());
    let now = std::time::Instant::now();
    if last.is_some_and(|t| now.duration_since(t).as_secs() < 5) {
        return;
    }
    let first = last.is_none();
    *last = Some(now);
    if first {
        return;
    }
    let [hot, forced, swept, left, found, risky, guarded] =
        std::array::from_fn(|i| STATS[i].swap(0, Ordering::Relaxed));
    let (hot_now, mixed_now) = STATES
        .lock()
        .unwrap_or_else(|e| e.into_inner())
        .as_ref()
        .map_or((0, 0), |s| {
            s.values().fold((0, 0), |(h, m), s| {
                (
                    h + s.hot.iter().filter(|&&h| h > 0).count(),
                    m + (0..s.hot.len()).filter(|&p| s.mixed(p)).count(),
                )
            })
        });
    tracing::info!(
        hot,
        forced,
        swept,
        left,
        found,
        hot_now,
        risky,
        guarded,
        mixed_now,
        "lazy compares in the last 5 s (VICTORY_LAZY_COMPARE_MB): pieces compared as written lately, before a send, in the \
         sweep; left out; found written; written lately now; sends to pending pieces written before (possible loss); \
         compared only for the send guard; pieces the guard holds"
    );
}

impl super::CardPlan {
    /// [`lazy`](self) is told which of its pieces the compare found written.
    pub(super) fn lazy_found(&self, differs: &[u32]) {
        for r in self.ranges.iter().filter(|r| r.lazy && r.compared) {
            found(&r.shadow, &r.span, |p| {
                differs
                    .get((r.at + p) as usize)
                    .is_some_and(|&d| super::torn::flagged(d))
            });
        }
    }
}

#[cfg(test)]
mod lifetime_tests {
    use super::*;

    #[test]
    fn history_churn_reclaims_all_retired_vector_storage() {
        const FIRST: u64 = u64::MAX - 20_000;
        const COUNT: u64 = 128;
        const PIECES: usize = 2784; // 174 MiB / 64 KiB.
        for id in FIRST..FIRST + COUNT {
            with_id(id, PIECES, |_| {});
        }
        let storage = || {
            STATES
                .lock()
                .unwrap_or_else(|e| e.into_inner())
                .as_ref()
                .unwrap()
                .iter()
                .filter(|(id, _)| (FIRST..FIRST + COUNT).contains(id))
                .map(|(_, state)| {
                    state.hot.capacity()
                        + state.pending.capacity()
                        + state.forced.capacity()
                        + state.sent_ever.capacity()
                        + state.found_ever.capacity()
                })
                .sum::<usize>()
        };
        let retained = storage();
        assert!(retained >= COUNT as usize * PIECES * 3);
        for id in FIRST..FIRST + COUNT {
            released(id);
        }
        assert_eq!(storage(), 0);
        eprintln!(
            "synthetic retired-history vectors: {retained} bytes before lifetime cleanup, 0 after; no gameplay claim"
        );
    }

    #[test]
    fn retired_comparison_history_is_freed_without_touching_a_live_buffer() {
        const RETIRED: u64 = u64::MAX - 10;
        const LIVE: u64 = u64::MAX - 11;
        with_id(RETIRED, 16384, |state| {
            state.hot[0] = 7;
            state.pending[0] = true;
        });
        with_id(LIVE, 16384, |state| {
            state.hot[0] = 9;
            state.forced[0] = true;
        });
        released(RETIRED);
        released(RETIRED); // Idempotent lifetime cleanup.
        {
            let states = STATES.lock().unwrap_or_else(|e| e.into_inner());
            let states = states.as_ref().unwrap();
            assert!(!states.contains_key(&RETIRED));
            assert_eq!(states[&LIVE].hot[0], 9);
            assert!(states[&LIVE].forced[0]);
        }
        with_id(RETIRED, 16, |state| {
            assert!(state.hot.iter().all(|&value| value == 0));
            assert!(state.pending.iter().all(|&value| !value));
        });
        released(RETIRED);
        released(LIVE);
    }
}

#[cfg(test)]
mod guard_tests {
    use super::*;

    fn state(pieces: usize) -> State {
        let mut state = State::default();
        state.sized(pieces);
        state
    }

    #[test]
    fn quiet_piece_is_left_pending_and_a_send_forces_it() {
        let mut s = state(4);
        assert_eq!(s.pick(1, true), Some(Pick::Left));
        assert!(s.pending[1]);
        // A send to a pending piece is not hashed again; it is forced.
        assert_eq!(s.sent(1, true), (false, false));
        assert!(s.forced[1]);
        assert_eq!(s.pick(1, true), Some(Pick::Now));
        assert!(!s.pending[1] && !s.forced[1]);
    }

    #[test]
    fn written_piece_stays_hot_for_its_life() {
        let mut s = state(2);
        assert!(s.compared(0, true, 3));
        for _ in 0..3 {
            assert_eq!(s.pick(0, false), Some(Pick::Now));
            s.compared(0, false, 3);
        }
        assert_eq!(s.pick(0, false), Some(Pick::Left));
    }

    #[test]
    fn guard_keeps_mixed_pieces_compared_after_they_cool() {
        let mut s = state(2);
        s.sent(0, true);
        s.compared(0, true, 1);
        s.compared(0, false, 1);
        assert_eq!(s.hot[0], 0);
        // Sent by the CPU and written by shaders: never left pending.
        assert_eq!(s.pick(0, true), Some(Pick::Guarded));
        assert!(s.counts_written(0, true));
        // Without the guard, as upstream: left out.
        assert_eq!(s.pick(0, false), Some(Pick::Left));
        assert!(!s.counts_written(0, false));
    }

    #[test]
    fn guard_does_not_hold_pieces_only_the_cpu_sends() {
        let mut s = state(2);
        s.sent(1, true);
        s.compared(1, false, 64);
        assert_eq!(s.pick(1, true), Some(Pick::Left));
    }

    #[test]
    fn send_to_pending_piece_written_before_is_risky() {
        let mut s = state(2);
        s.compared(0, true, 1);
        s.compared(0, false, 1);
        // Off: the CPU never sent it, so the guard does not hold it yet.
        assert_eq!(s.pick(0, true), Some(Pick::Left));
        assert_eq!(s.sent(0, true), (false, true));
        // From now on the guard holds it.
        assert_eq!(s.pick(0, true), Some(Pick::Now));
        s.compared(0, false, 1);
        assert_eq!(s.pick(0, true), Some(Pick::Guarded));
    }

    #[test]
    fn out_of_range_pieces_are_ignored() {
        let mut s = state(1);
        assert_eq!(s.pick(5, true), None);
        assert_eq!(s.sent(5, true), (true, false));
        assert!(!s.compared(5, true, 4));
    }
}
