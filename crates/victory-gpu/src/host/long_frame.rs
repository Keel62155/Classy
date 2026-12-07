//! `VICTORY_LONG_FRAME_MS=<ms>` (off unless given): a frame whose present
//! came that long or more after the one before gets a line of its own, with
//! what that frame's time went to. The frame line's numbers are averages over
//! a second, and a hitch of 100-200 ms among 25 frames of 40 drowns in them.
//!
//! Off, it costs one clock read a present. On, a few dozen atomic loads a
//! present: the counters the frame lines keep anyway, read before and after
//! each frame.

use std::sync::atomic::{AtomicU64, Ordering::Relaxed};
use std::sync::{Mutex, OnceLock};

/// The threshold in ms, if on.
fn threshold() -> Option<f32> {
    static MS: OnceLock<Option<f32>> = OnceLock::new();
    *MS.get_or_init(|| {
        let ms = parse(std::env::var("VICTORY_LONG_FRAME_MS").ok().as_deref());
        if let Some(ms) = ms {
            tracing::info!(ms, "frames this long or longer get a line of their own (VICTORY_LONG_FRAME_MS)");
        }
        ms
    })
}

fn parse(setting: Option<&str>) -> Option<f32> {
    setting?.trim().parse::<f32>().ok().filter(|ms| ms.is_finite() && *ms > 0.0)
}

/// Microseconds in the host's Present call since the start.
static PRESENT_US: AtomicU64 = AtomicU64::new(0);

/// The host's Present call, begun at `began`, has returned.
pub(super) fn presented(began: std::time::Instant) {
    if threshold().is_some() {
        PRESENT_US.fetch_add(began.elapsed().as_micros() as u64, Relaxed);
    }
}

/// The counters read ([`read`]), in this order.
const N: usize = 22;

fn read() -> [u64; N] {
    let s = |i: usize| super::SPLIT[i].load(Relaxed);
    let [at_present, busy] = crate::queue::behind_waits();
    let queue_lock: u64 = crate::descriptor::QUEUE_LOCK[1].iter().map(|n| n.load(Relaxed)).sum();
    [
        super::SUBMISSION_US[0].load(Relaxed), // 0 preparing, µs
        super::SUBMISSION_US[1].load(Relaxed), // 1 waiting for the card, µs
        super::PREPARING[0].load(Relaxed),     // 2 copies, µs
        super::PREPARING[1].load(Relaxed),     // 3 copies, bytes
        super::PREPARING[2].load(Relaxed),     // 4 textures, µs
        super::PREPARING[3].load(Relaxed),     // 5 textures, bytes
        s(0),                                  // 6 asking the write watch, ns
        s(2),                                  // 7 the lists' steps, ns
        s(6),                                  // 8 refreshes, ns
        s(7),                                  // 9 copies and fills, ns
        s(12),                                 // 10 planning steps on the card, ns
        s(13),                                 // 11 waiting for flights, ns
        s(15),                                 // 12 waiting for the heaps' records, ns
        s(4),                                  // 13 copies in the card's memory, ns
        super::FLUSHES[0].load(Relaxed),       // 14 flushes
        super::FLUSHES[1].load(Relaxed),       // 15 refreshes
        super::FLUSHES[2].load(Relaxed),       // 16 of them known to copy nothing
        queue_lock,                            // 17 texture queue lock waited, ns
        crate::pipeline::WAITED_US.load(Relaxed), // 18 pipelines waited for, µs
        PRESENT_US.load(Relaxed),              // 19 in Present, µs
        at_present,                            // 20 the title waited at presents, µs
        busy,                                  // 21 our submitting thread worked, µs
    ]
}

/// What a counter grew by since `was`. The frame lines take some of them
/// back to 0 ([`rebase`] reads them after that); one taken back elsewhere
/// counts from 0.
fn grew(now: u64, was: u64) -> u64 {
    if now >= was { now - was } else { now }
}

/// The counters as the last frame ended.
static LAST: Mutex<Option<[u64; N]>> = Mutex::new(None);

/// A present `interval_ms` after the one before: its line if that is long.
pub(super) fn frame(interval_ms: f32) {
    let Some(limit) = threshold() else {
        return;
    };
    if interval_ms < limit {
        return;
    }
    let Some(was) = *LAST.lock().unwrap_or_else(|e| e.into_inner()) else {
        return;
    };
    let now = read();
    let d: [u64; N] = std::array::from_fn(|i| grew(now[i], was[i]));
    let us = |i: usize| d[i] as f64 / 1e3;
    let ns = |i: usize| d[i] as f64 / 1e6;
    let mb = |i: usize| d[i] as f64 / 1e6;
    let accounted = us(0) + us(1);
    tracing::info!(
        "long frame: {interval_ms:.1} ms; preparing {:.1} ms (copies {:.1} ms {:.1} MB, textures {:.1} ms {:.1} MB; \
         asking the write watch {:.1}, the lists' steps {:.1} with refreshes {:.1} in {} flushes of {} ({} known to copy \
         nothing) and copies and fills {:.1}, planning steps on the card {:.1}, waiting for flights {:.1}, copies in the \
         card's memory {:.1}, waiting for the heaps' records {:.1}); waiting for the card {:.1}; texture queue lock \
         waited {:.1} (all threads); pipelines waited for {:.1} (all threads); in Present {:.1}; the submitting thread \
         worked {:.1} and stood idle {:.1} (waiting for the title's submissions: a big number is the title's or the \
         system's hitch, not ours), the title waited at presents {:.1} (VICTORY_LONG_FRAME_MS)",
        us(0),
        us(2),
        mb(3),
        us(4),
        mb(5),
        ns(6),
        ns(7),
        ns(8),
        d[14],
        d[15],
        d[16],
        ns(9),
        ns(10),
        ns(11),
        ns(13),
        ns(12),
        us(1),
        ns(17),
        us(18),
        us(19),
        us(21),
        (f64::from(interval_ms) - accounted.max(us(21))).max(0.0),
        us(20),
    );
}

/// After the frame lines took their counters back: the next frame counts
/// from here.
pub(super) fn rebase() {
    if threshold().is_some() {
        *LAST.lock().unwrap_or_else(|e| e.into_inner()) = Some(read());
    }
}

#[cfg(test)]
mod tests {
    use super::{grew, parse};

    #[test]
    fn threshold_parses_positive_milliseconds_only() {
        assert_eq!(parse(Some("100")), Some(100.0));
        assert_eq!(parse(Some(" 66.5 ")), Some(66.5));
        assert_eq!(parse(Some("0")), None);
        assert_eq!(parse(Some("-5")), None);
        assert_eq!(parse(Some("abc")), None);
        assert_eq!(parse(Some("inf")), None);
        assert_eq!(parse(None), None);
    }

    #[test]
    fn counters_taken_back_count_from_zero() {
        assert_eq!(grew(150, 100), 50);
        assert_eq!(grew(100, 100), 0);
        // Taken back to 0 by a frame line, then grew to 30.
        assert_eq!(grew(30, 100), 30);
    }
}
