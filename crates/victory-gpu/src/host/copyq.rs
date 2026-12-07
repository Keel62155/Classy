//! A copy queue that host submissions go behind: LARP's copy-queue ordering
//! (github.com/gamingwithhomie/larp 84f8870, `crates/larp-gpu/src/host.rs`:
//! `CopyClass`, `CopyUp`, `Spans`, `copy_runs`, `Host::copy_send`,
//! `Host::behind_copies`, `copy_line`; GPL-3.0-or-later), as a module of its
//! own here, where the host has one queue and no allocator leases.
//!
//! What it does for whoever sends copies through it ([`send`]): the copies go
//! to a queue of type COPY in the order given, as runs ([`copy_runs`]): a copy
//! all of whose bytes later ones write is left out, and a copy that writes a
//! byte an earlier copy of its run writes begins the next run, each run a list
//! and an `ExecuteCommandLists` call of its own, so the later bytes land last.
//! Nothing is signalled there yet: the next host submission ([`behind`])
//! signals the copy queue's fence once for everything sent since the last
//! signal, and its queue waits for that value, unless it was told to wait for
//! that much before or the fence has already reached it. So the sends of one
//! submission, of every kind, cost one signal and at most one wait.
//!
//! Nothing sends through it yet in a default run: until something has,
//! [`behind`] is one atomic load and returns, and no queue is made.
//!
//! What the copies read and write (upload memory, destination buffers) is the
//! sender's to keep until the host submission after them has finished; the
//! destinations must be buffers the copy queue may write (in the common state
//! between submissions, as the host's buffers are: promoted and decayed).

use super::*;
use std::sync::atomic::{AtomicBool, AtomicU64};

/// What a copy on the copy queue carries (for the counts only).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
#[repr(usize)]
#[allow(dead_code)]
pub(crate) enum CopyClass {
    /// The fed graphics heap (a heap feed).
    Heap = 0,
    /// A buffer object's bytes.
    Object = 1,
    /// A taken buffer's bytes.
    Taken = 2,
    /// Pieces' bytes.
    Pieces = 3,
}

/// How many [`CopyClass`]es there are.
const CLASSES: usize = 4;

/// A copy the copy queue makes ([`send`]): `len` bytes from `offset` of upload
/// buffer `from` to offset `at` of buffer `to` in the card's memory.
pub(crate) struct CopyUp {
    pub(crate) class: CopyClass,
    pub(crate) to: ID3D12Resource,
    pub(crate) from: ID3D12Resource,
    pub(crate) offset: u64,
    pub(crate) at: u64,
    pub(crate) len: u64,
}

/// Disjoint ranges `[from, to)` of one buffer by their start, those that touch
/// joined.
#[derive(Default)]
struct Spans(std::collections::BTreeMap<u64, u64>);

impl Spans {
    /// Whether one range holds all of `[from, to)`.
    fn covers(&self, from: u64, to: u64) -> bool {
        self.0.range(..=from).next_back().is_some_and(|(_, &end)| end >= to)
    }

    /// Whether a range shares a byte with `[from, to)`.
    fn meets(&self, from: u64, to: u64) -> bool {
        self.0.range(..to).next_back().is_some_and(|(_, &end)| end > from)
    }

    fn add(&mut self, mut from: u64, mut to: u64) {
        if let Some((&a, &b)) = self.0.range(..=from).next_back()
            && b >= from
        {
            from = a;
            to = to.max(b);
        }
        let inside: Vec<u64> = self.0.range(from..=to).map(|(&a, _)| a).collect();
        for a in inside {
            if let Some(b) = self.0.remove(&a) {
                to = to.max(b);
            }
        }
        self.0.insert(from, to);
    }
}

/// The copies `copies` (the buffer each writes, as its interface pointer; the
/// offset there; bytes), in the order they were taken, as the copy queue's
/// runs: indices into `copies`, in order. The same bytes are the same offsets
/// of the same buffer (the destinations are buffers of their own: no two
/// alias). A copy all of whose bytes later copies write is left out (those
/// hold later bytes); a copy that writes a byte an earlier copy of the run
/// writes begins the next run, which the queue runs after it.
pub(crate) fn copy_runs(copies: &[(usize, u64, u64)]) -> Vec<Vec<usize>> {
    let mut later: std::collections::HashMap<usize, Spans> = std::collections::HashMap::new();
    let mut kept = vec![false; copies.len()];
    for (i, &(to, at, len)) in copies.iter().enumerate().rev() {
        if len == 0 {
            continue;
        }
        let later = later.entry(to).or_default();
        if !later.covers(at, at + len) {
            kept[i] = true;
            later.add(at, at + len);
        }
    }
    let mut runs: Vec<Vec<usize>> = Vec::new();
    let mut run: std::collections::HashMap<usize, Spans> = std::collections::HashMap::new();
    for (i, &(to, at, len)) in copies.iter().enumerate().filter(|(i, _)| kept[*i]) {
        if runs.is_empty() || run.get(&to).is_some_and(|s| s.meets(at, at + len)) {
            runs.push(Vec::new());
            run.clear();
        }
        run.entry(to).or_default().add(at, at + len);
        if let Some(last) = runs.last_mut() {
            last.push(i);
        }
    }
    runs
}

/// A list of the copy queue's, its allocator, and the fence value after which
/// both may be used again (the signal that follows its copies).
type CopyList = (u64, ID3D12CommandAllocator, ID3D12GraphicsCommandList);

struct Queue {
    queue: ID3D12CommandQueue,
    fence: ID3D12Fence,
    /// The last value signalled on `fence`.
    sent: u64,
    /// Lists sent: used again once `fence` has reached their value.
    lists: Vec<CopyList>,
    /// Per host queue (its interface pointer): the value it was told to wait
    /// for last.
    waited: Vec<(usize, u64)>,
}

// SAFETY: free-threaded D3D12 objects, used under `QUEUE`.
unsafe impl Send for Queue {}

/// The copy queue: `None` until first used, then `Some(None)` if it could not
/// be made.
static QUEUE: Mutex<Option<Option<Queue>>> = Mutex::new(None);
/// Something was sent through the copy queue since it was made: until then
/// [`behind`] does nothing.
static EVER: AtomicBool = AtomicBool::new(false);
/// Copies were sent that the fence is not yet signalled behind.
static UNSIGNALLED: AtomicBool = AtomicBool::new(false);

/// Since the last frame line: per [`CopyClass`], copies and their bytes; then
/// lists and fence signals.
static COUNTS: [AtomicU64; 2 * CLASSES + 2] = [const { AtomicU64::new(0) }; 2 * CLASSES + 2];
const LIST_COUNT: usize = 2 * CLASSES;
const SIGNAL_COUNT: usize = 2 * CLASSES + 1;
/// Since the last frame line: host submissions put behind copies they were not
/// behind yet, and of them those the copy queue had not reached (a wait put on
/// the queue).
static WAITS: [AtomicU64; 2] = [const { AtomicU64::new(0) }; 2];

fn make_queue(device: &ID3D12Device) -> Option<Queue> {
    // SAFETY: plain object creation.
    let made = unsafe {
        (|| -> windows::core::Result<Queue> {
            Ok(Queue {
                queue: device.CreateCommandQueue(&D3D12_COMMAND_QUEUE_DESC {
                    Type: D3D12_COMMAND_LIST_TYPE_COPY,
                    ..Default::default()
                })?,
                fence: device.CreateFence(0, D3D12_FENCE_FLAG_NONE)?,
                sent: 0,
                lists: Vec::new(),
                waited: Vec::new(),
            })
        })()
    };
    match made {
        Ok(q) => {
            tracing::info!("copy queue (LARP copy-queue ordering): made");
            Some(q)
        }
        Err(e) => {
            tracing::warn!(error = %e, "copy queue (LARP copy-queue ordering): could not be made; senders keep their own path");
            None
        }
    }
}

impl Queue {
    /// `n` lists open for recording: those whose copies the fence has passed,
    /// then new ones. `None` (nothing taken) if one could not be had.
    fn open(&mut self, device: &ID3D12Device, n: usize) -> Option<Vec<(ID3D12CommandAllocator, ID3D12GraphicsCommandList)>> {
        // SAFETY: a plain query.
        let done = unsafe { self.fence.GetCompletedValue() };
        let mut taken = Vec::with_capacity(n);
        let mut i = 0;
        while taken.len() < n && i < self.lists.len() {
            if self.lists[i].0 <= done {
                let (_, allocator, list) = self.lists.swap_remove(i);
                taken.push((allocator, list));
            } else {
                i += 1;
            }
        }
        // SAFETY: plain object creation; the lists taken back have finished.
        let opened = unsafe {
            (|| -> windows::core::Result<()> {
                while taken.len() < n {
                    let allocator: ID3D12CommandAllocator = device.CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_COPY)?;
                    let list: ID3D12GraphicsCommandList =
                        device.CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_COPY, &allocator, None)?;
                    list.Close()?;
                    taken.push((allocator, list));
                }
                for (allocator, list) in &taken {
                    allocator.Reset()?;
                    list.Reset(allocator, None)?;
                }
                Ok(())
            })()
        };
        match opened {
            Ok(()) => Some(taken),
            Err(e) => {
                tracing::warn!(error = %e, "copy queue: no list");
                // Closed again and kept for later: none of them was sent.
                for (allocator, list) in taken {
                    // SAFETY: an open or closed list of ours, not sent.
                    let _ = unsafe { list.Close() };
                    self.lists.push((0, allocator, list));
                }
                None
            }
        }
    }
}

/// Sends `copies` to the copy queue in the order given (see the module), to
/// be gone behind by the next host submission ([`behind`]). False, with
/// nothing sent, if the queue or its lists could not be had: the caller then
/// makes the copies as it would without it. What the copies read and write is
/// the caller's to keep until that host submission has finished.
///
/// # Safety
/// `copies` name live buffers: the sources upload memory whose bytes are
/// written, the destinations buffers of the card the copy queue may write.
pub(crate) unsafe fn send(host: &Host, copies: &[CopyUp]) -> bool {
    if copies.is_empty() {
        return true;
    }
    let places: Vec<(usize, u64, u64)> = copies.iter().map(|c| (c.to.as_raw() as usize, c.at, c.len)).collect();
    let runs = copy_runs(&places);
    let mut guard = QUEUE.lock().unwrap_or_else(|e| e.into_inner());
    let Some(q) = guard.get_or_insert_with(|| make_queue(&host.device)).as_mut() else {
        return false;
    };
    let Some(lists) = q.open(&host.device, runs.len()) else {
        return false;
    };
    // The signal that will follow these copies.
    let after = q.sent + 1;
    for (run, (allocator, list)) in runs.iter().zip(lists) {
        // SAFETY: an open list of ours; live buffers (the caller's promise).
        let sent = unsafe {
            (|| -> windows::core::Result<()> {
                for copy in run.iter().map(|&i| &copies[i]) {
                    list.CopyBufferRegion(&copy.to, copy.at, &copy.from, copy.offset, copy.len);
                }
                list.Close()?;
                q.queue.ExecuteCommandLists(&[Some(list.cast()?)]);
                Ok(())
            })()
        };
        if let Err(e) = sent {
            // Runs before this one may be on the queue: the order cannot be
            // kept by falling back now.
            fail(format_args!("copies could not be sent on the copy queue ({e})"));
        }
        q.lists.push((after, allocator, list));
        for copy in run.iter().map(|&i| &copies[i]) {
            COUNTS[2 * copy.class as usize].fetch_add(1, Ordering::Relaxed);
            COUNTS[2 * copy.class as usize + 1].fetch_add(copy.len, Ordering::Relaxed);
        }
        COUNTS[LIST_COUNT].fetch_add(1, Ordering::Relaxed);
    }
    UNSIGNALLED.store(true, Ordering::Release);
    EVER.store(true, Ordering::Release);
    true
}

/// Host queue `queue` runs nothing sent to it from here on before the copy
/// queue has run everything sent to it so far ([`send`]): the copy queue's
/// fence is signalled behind what it was sent since its last signal, and the
/// queue waits for that value, unless it was told to wait for that much
/// before or the fence has reached it. Called before a host submission's
/// lists go to `queue`; nothing at all until something was sent.
pub(crate) fn behind(queue: &ID3D12CommandQueue) {
    if !EVER.load(Ordering::Acquire) {
        return;
    }
    let mut guard = QUEUE.lock().unwrap_or_else(|e| e.into_inner());
    let Some(Some(q)) = guard.as_mut() else { return };
    if UNSIGNALLED.swap(false, Ordering::AcqRel) {
        let value = q.sent + 1;
        // SAFETY: our queue and its fence.
        if let Err(e) = unsafe { q.queue.Signal(&q.fence, value) } {
            fail(format_args!("the copy queue's fence could not be signalled ({e})"));
        }
        q.sent = value;
        COUNTS[SIGNAL_COUNT].fetch_add(1, Ordering::Relaxed);
    }
    let value = q.sent;
    let key = queue.as_raw() as usize;
    let waited = match q.waited.iter_mut().find(|(k, _)| *k == key) {
        Some((_, w)) => w,
        None => {
            q.waited.push((key, 0));
            &mut q.waited.last_mut().expect("just pushed").1
        }
    };
    if value <= *waited {
        return;
    }
    *waited = value;
    WAITS[0].fetch_add(1, Ordering::Relaxed);
    // SAFETY: a plain query.
    if unsafe { q.fence.GetCompletedValue() } >= value {
        return;
    }
    // SAFETY: a host queue and the copy queue's fence, at a value whose signal
    // is on the copy queue.
    if let Err(e) = unsafe { queue.Wait(&q.fence, value) } {
        fail(format_args!("a host queue could not be told to wait for the copy queue ({e})"));
    }
    WAITS[1].fetch_add(1, Ordering::Relaxed);
}

/// The frame line of the copy queue: copies and megabytes by [`CopyClass`],
/// lists and fence signals, and host submissions put behind it with those it
/// had not reached. Said only once something was sent.
pub(crate) fn line(frames: f64) {
    if !EVER.load(Ordering::Acquire) {
        return;
    }
    let c: [u64; 2 * CLASSES + 2] = std::array::from_fn(|i| COUNTS[i].swap(0, Ordering::Relaxed));
    let waits = WAITS.each_ref().map(|c| c.swap(0, Ordering::Relaxed));
    let n = |v: u64| v as f64 / frames;
    let mb = |v: u64| v as f64 / 1e6 / frames;
    let class = |k: CopyClass| (n(c[2 * k as usize]), mb(c[2 * k as usize + 1]));
    let [h, o, t, p] = [CopyClass::Heap, CopyClass::Object, CopyClass::Taken, CopyClass::Pieces].map(class);
    tracing::info!(
        "the copy queue per frame: copies sent (MB) of the fed graphics heap {:.1} ({:.2}), of buffer objects {:.1} \
         ({:.2}), of taken buffers {:.1} ({:.2}), of pieces {:.1} ({:.2}); {:.1} lists, {:.1} fence signals; host \
         submissions put behind it {:.1}, of them {:.1} it had not reached",
        h.0,
        h.1,
        o.0,
        o.1,
        t.0,
        t.1,
        p.0,
        p.1,
        n(c[LIST_COUNT]),
        n(c[SIGNAL_COUNT]),
        n(waits[0]),
        n(waits[1]),
    );
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn spans_join_cover_and_meet() {
        let mut s = Spans::default();
        s.add(10, 20);
        s.add(20, 30);
        assert_eq!(s.0.len(), 1, "touching ranges are joined");
        assert!(s.covers(10, 30));
        assert!(s.covers(15, 25));
        assert!(!s.covers(5, 15));
        assert!(s.meets(29, 40));
        assert!(!s.meets(30, 40));
        assert!(!s.meets(0, 10));
        s.add(40, 50);
        s.add(0, 45);
        assert_eq!(s.0.len(), 1, "a range over others swallows them");
        assert!(s.covers(0, 50));
    }

    #[test]
    fn copy_runs_leave_out_what_later_copies_write_and_split_at_overlaps() {
        // Buffer 1: [0,16) then [8,24) then [0,32) covers both; buffer 2 apart.
        let copies = [(1, 0, 16), (1, 8, 16), (2, 0, 8), (1, 0, 32), (2, 4, 4)];
        let runs = copy_runs(&copies);
        // 0 and 1 are covered by 3; 2 is not covered by 4 ([0,8) vs [4,8)).
        let all: Vec<usize> = runs.iter().flatten().copied().collect();
        assert_eq!(all, vec![2, 3, 4]);
        // 4 writes bytes 2 wrote: a run of its own after it.
        assert_eq!(runs, vec![vec![2, 3], vec![4]]);
    }

    #[test]
    fn copy_runs_keep_order_and_disjoint_copies_together() {
        let copies = [(1, 0, 4), (1, 4, 4), (2, 0, 4), (1, 2, 4)];
        let runs = copy_runs(&copies);
        assert_eq!(runs, vec![vec![0, 1, 2], vec![3]]);
        assert!(copy_runs(&[]).is_empty());
        assert!(copy_runs(&[(1, 0, 0)]).is_empty(), "an empty copy is no copy");
    }

    #[test]
    fn copies_land_in_order_before_the_queue_behind_them() {
        let host = host().expect("D3D12 device required for the copy queue test");
        // SAFETY: test-owned buffers and queue; every command finishes before
        // the bytes are read and before anything is dropped.
        unsafe {
            let queue: ID3D12CommandQueue = host
                .device
                .CreateCommandQueue(&D3D12_COMMAND_QUEUE_DESC { Type: D3D12_COMMAND_LIST_TYPE_DIRECT, ..Default::default() })
                .unwrap();
            let fence: ID3D12Fence = host.device.CreateFence(0, D3D12_FENCE_FLAG_NONE).unwrap();
            let (a, a_data) = host.upload_buffer_own(256).unwrap();
            let (b, b_data) = host.upload_buffer_own(256).unwrap();
            let (readback, result) = host.shared_buffer_own(256).unwrap();
            let card = host.uav_buffer(256).unwrap();
            std::ptr::write_bytes(a_data, 0xAA, 256);
            std::ptr::write_bytes(b_data, 0xBB, 256);
            let up = |from: &ID3D12Resource, at, len| CopyUp {
                class: CopyClass::Heap,
                to: card.clone(),
                from: from.clone(),
                offset: 0,
                at,
                len,
            };
            // a over all, then b over the middle: b's bytes must win there.
            assert!(send(host, &[up(&a, 0, 256), up(&b, 64, 64)]));
            behind(&queue);
            behind(&queue); // a second time: no second wait (counted once)
            let allocator: ID3D12CommandAllocator = host.device.CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT).unwrap();
            let list: ID3D12GraphicsCommandList =
                host.device.CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, &allocator, None).unwrap();
            list.CopyBufferRegion(&readback, 0, &card, 0, 256);
            list.Close().unwrap();
            queue.ExecuteCommandLists(&[Some(list.cast().unwrap())]);
            queue.Signal(&fence, 1).unwrap();
            fence.SetEventOnCompletion(1, HANDLE::default()).unwrap();
            let bytes = std::slice::from_raw_parts(result, 256);
            assert!(bytes[..64].iter().all(|&v| v == 0xAA));
            assert!(bytes[64..128].iter().all(|&v| v == 0xBB));
            assert!(bytes[128..].iter().all(|&v| v == 0xAA));
            // The lists are taken again once the copy fence has passed them.
            assert!(send(host, &[up(&b, 0, 16)]));
            behind(&queue);
            queue.Signal(&fence, 2).unwrap();
            fence.SetEventOnCompletion(2, HANDLE::default()).unwrap();
            let bytes = std::slice::from_raw_parts(result, 256);
            assert!(bytes[..64].iter().all(|&v| v == 0xAA), "nothing read back since");
        }
    }
}
