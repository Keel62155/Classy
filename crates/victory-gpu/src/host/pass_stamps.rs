//! Opt-in GPU intervals with fence-owned query slots. Does not wait for samples.
use super::*;
use std::array;

const SLOTS: usize = 256;

#[derive(Clone, Copy)]
pub(super) enum Pass {
    Title,
    Upload,
    Rehash,
    Compare,
    DirectReadback,
    CopyReadback,
    CopyUpload,
}

const NAMES: [&str; 7] = [
    "title lists and inline work",
    "direct uploads and scatter",
    "rehash",
    "compare",
    "direct buffer readback",
    "copy queue buffer readback",
    "copy queue uploads",
];

struct PairLists {
    _allocator: ID3D12CommandAllocator,
    lists: [ID3D12CommandList; 2],
}

enum Slot {
    Free,
    Reserved,
    Pending { fence: ID3D12Fence, target: u64, hz: u64, pass: Pass },
}

fn is_complete(completed: u64, target: u64) -> bool {
    completed != u64::MAX && completed >= target
}

#[derive(Default, Clone, Copy)]
struct Total {
    count: u64,
    ms: f64,
}

struct State {
    slots: [Slot; SLOTS],
    lists: [Option<PairLists>; SLOTS],
    totals: [Total; NAMES.len()],
    skipped: u64,
    next: usize,
}

struct Ring {
    heap: ID3D12QueryHeap,
    back: ID3D12Resource,
    data: usize,
    state: Mutex<State>,
}

// SAFETY: objects are free-threaded, the mapping is read under the lock only
// after the GPU fence that owns the slot completes.
unsafe impl Send for Ring {}
unsafe impl Sync for Ring {}

static DIRECT: OnceLock<Option<Ring>> = OnceLock::new();
static COPY: OnceLock<Option<Ring>> = OnceLock::new();

pub(super) fn on() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var_os("VICTORY_GPU_PASS_TIMING").is_some_and(|v| v == "1"))
}

impl Ring {
    fn new(host: &Host, copy: bool) -> windows::core::Result<Self> {
        // SAFETY: live device and valid timestamp query heap configuration.
        unsafe {
            let mut heap = None;
            host.device.CreateQueryHeap(&D3D12_QUERY_HEAP_DESC {
                Type: if copy { D3D12_QUERY_HEAP_TYPE_COPY_QUEUE_TIMESTAMP } else { D3D12_QUERY_HEAP_TYPE_TIMESTAMP },
                Count: 2 * SLOTS as u32,
                NodeMask: 0,
            }, &mut heap)?;
            let heap = heap.ok_or_else(windows::core::Error::empty)?;
            let back = host.read_back_buffer(16 * SLOTS as u64).ok_or_else(windows::core::Error::empty)?;
            let mut data = std::ptr::null_mut();
            back.Map(0, None, Some(&mut data))?;
            if data.is_null() {
                return Err(windows::core::Error::empty());
            }
            Ok(Self {
                heap, back, data: data as usize,
                state: Mutex::new(State {
                    slots: array::from_fn(|_| Slot::Free),
                    lists: array::from_fn(|_| None),
                    totals: [Total::default(); NAMES.len()],
                    skipped: 0, next: 0,
                }),
            })
        }
    }

    fn collect(&self, state: &mut State, at: usize) {
        let Slot::Pending { fence, target, hz, pass } = &state.slots[at] else { return };
        // SAFETY: the fence follows the stamp's resolve on its own queue.
        if !is_complete(unsafe { fence.GetCompletedValue() }, *target) {
            return;
        }
        // SAFETY: bounded slot, with the readback completed and no reuse yet.
        let (first, last) = unsafe {
            let data = (self.data as *const u64).add(2 * at);
            (data.read_volatile(), data.add(1).read_volatile())
        };
        if first != 0 && last >= first {
            let total = &mut state.totals[*pass as usize];
            total.count += 1;
            total.ms += (last - first) as f64 * 1000.0 / *hz as f64;
        } else {
            state.skipped += 1;
        }
        state.slots[at] = Slot::Free;
    }
}

pub(super) struct Stamp {
    ring: &'static Ring,
    at: usize,
    hz: u64,
    pass: Pass,
    armed: bool,
}

impl Stamp {
    /// Use the frequency of the queue which actually executes these markers.
    pub(super) fn take(host: &Host, queue: &ID3D12CommandQueue, copy: bool, pass: Pass) -> Option<Self> {
        if !on() {
            return None;
        }
        // SAFETY: live queue. A COPY queue may not support timestamps.
        let hz = unsafe { queue.GetTimestampFrequency() }.ok().filter(|hz| *hz != 0)?;
        let slot = if copy { &COPY } else { &DIRECT };
        let ring = slot.get_or_init(|| Ring::new(host, copy)
            .inspect_err(|error| tracing::warn!(%error, copy, "GPU pass timing unavailable for queue")).ok()
        ).as_ref()?;
        let mut state = ring.state.lock().unwrap_or_else(|e| e.into_inner());
        let at = state.next;
        ring.collect(&mut state, at);
        if !matches!(state.slots[at], Slot::Free) {
            state.skipped += 1;
            return None;
        }
        state.slots[at] = Slot::Reserved;
        state.next = (at + 1) % SLOTS;
        Some(Self { ring, at, hz, pass, armed: false })
    }

    pub(super) fn begin(&self, list: &ID3D12GraphicsCommandList) {
        // SAFETY: an open list and a query reserved to this recording.
        unsafe { list.EndQuery(&self.ring.heap, D3D12_QUERY_TYPE_TIMESTAMP, 2 * self.at as u32) };
    }

    pub(super) fn end(&self, list: &ID3D12GraphicsCommandList) {
        let first = 2 * self.at as u32;
        // SAFETY: an open list and the pair and bytes reserved to it.
        unsafe {
            list.EndQuery(&self.ring.heap, D3D12_QUERY_TYPE_TIMESTAMP, first + 1);
            list.ResolveQueryData(&self.ring.heap, D3D12_QUERY_TYPE_TIMESTAMP, first, 2, &self.ring.back, self.at as u64 * 16);
        }
    }

    pub(super) fn markers(&self, host: &Host) -> windows::core::Result<[ID3D12CommandList; 2]> {
        let mut state = self.ring.state.lock().unwrap_or_else(|e| e.into_inner());
        let entry = &mut state.lists[self.at];
        if let Some(entry) = entry {
            return Ok(entry.lists.clone());
        }
        // SAFETY: new allocator, with one list recording at any time.
        let markers = unsafe {
            let allocator = host.device.CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT)?;
            let a: ID3D12GraphicsCommandList = host.device.CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, &allocator, None)?;
            self.begin(&a);
            a.Close()?;
            let b: ID3D12GraphicsCommandList = host.device.CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, &allocator, None)?;
            self.end(&b);
            b.Close()?;
            PairLists { _allocator: allocator, lists: [a.cast()?, b.cast()?] }
        };
        let lists = markers.lists.clone();
        *entry = Some(markers);
        Ok(lists)
    }

    /// Arm only once the list is guaranteed to be executed ahead of this signal.
    pub(super) fn arm(mut self, fence: &ID3D12Fence, target: u64) {
        let mut state = self.ring.state.lock().unwrap_or_else(|e| e.into_inner());
        state.slots[self.at] = Slot::Pending { fence: fence.clone(), target, hz: self.hz, pass: self.pass };
        self.armed = true;
    }
}

impl Drop for Stamp {
    fn drop(&mut self) {
        if !self.armed {
            self.ring.state.lock().unwrap_or_else(|e| e.into_inner()).slots[self.at] = Slot::Free;
        }
    }
}

pub(super) fn line(frames: f64) {
    if !on() || frames <= 0.0 {
        return;
    }
    let mut totals = [Total::default(); NAMES.len()];
    let mut skipped = 0;
    for ring in [&DIRECT, &COPY].into_iter().filter_map(|cell| cell.get().and_then(Option::as_ref)) {
        let mut state = ring.state.lock().unwrap_or_else(|e| e.into_inner());
        for at in 0..SLOTS {
            ring.collect(&mut state, at);
        }
        skipped += std::mem::take(&mut state.skipped);
        for (total, sum) in totals.iter_mut().zip(&mut state.totals) {
            total.ms += sum.ms;
            total.count += sum.count;
            *sum = Total::default();
        }
    }
    for (name, total) in NAMES.into_iter().zip(totals).filter(|(_, t)| t.count > 0) {
        tracing::info!(pass = name, count = total.count, ms_per_frame = total.ms / frames,
            mean_interval_ms = total.ms / total.count as f64, "GPU pass timing (queue intervals may overlap)");
    }
    if skipped > 0 {
        tracing::info!(skipped, "GPU pass samples skipped without waiting");
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn pending_and_removed_devices_never_authorize_readback() {
        assert!(!is_complete(9, 10));
        assert!(!is_complete(u64::MAX, 10));
        assert!(is_complete(10, 10));
        assert!(is_complete(11, 10));
    }

    #[test]
    #[ignore = "run in isolation on a hardware D3D12 adapter with GPU pass timing enabled"]
    fn hardware_pass_timestamps_resolve_on_direct_and_copy_queues() {
        assert!(on());
        let host = super::super::host().expect("D3D12 device");
        for copy in [false, true] {
            let ty = if copy { D3D12_COMMAND_LIST_TYPE_COPY } else { D3D12_COMMAND_LIST_TYPE_DIRECT };
            let pass = if copy { Pass::CopyReadback } else { Pass::Title };
            // SAFETY: independent test queues and fences; every marker's
            // resolve is followed by a wait before the objects are released.
            unsafe {
                let queue: ID3D12CommandQueue = host.device.CreateCommandQueue(&D3D12_COMMAND_QUEUE_DESC { Type: ty, ..Default::default() }).unwrap();
                let fence: ID3D12Fence = host.device.CreateFence(0, D3D12_FENCE_FLAG_NONE).unwrap();
                let allocator: ID3D12CommandAllocator = host.device.CreateCommandAllocator(ty).unwrap();
                let list: ID3D12GraphicsCommandList = host.device.CreateCommandList(0, ty, &allocator, None).unwrap();
                let stamp = Stamp::take(host, &queue, copy, pass).expect("adapter supports timestamps on this queue");
                let ring = stamp.ring;
                let at = stamp.at;
                let (upload, data) = host.upload_buffer(4096).unwrap();
                let output = host.read_back_buffer(4096).unwrap();
                data.write_bytes(0x5a, 4096);
                let recorded = if copy {
                    stamp.begin(&list);
                    list.CopyBufferRegion(&output, 0, &upload, 0, 4096);
                    stamp.end(&list);
                    list.Close().unwrap();
                    vec![Some(list.cast().unwrap())]
                } else {
                    let [start, end] = stamp.markers(host).unwrap();
                    list.CopyBufferRegion(&output, 0, &upload, 0, 4096);
                    list.Close().unwrap();
                    vec![Some(start), Some(list.cast().unwrap()), Some(end)]
                };
                stamp.arm(&fence, 1);
                queue.ExecuteCommandLists(&recorded);
                queue.Signal(&fence, 1).unwrap();
                fence.SetEventOnCompletion(1, HANDLE::default()).unwrap();
                let mut state = ring.state.lock().unwrap();
                ring.collect(&mut state, at);
                assert_eq!(state.totals[pass as usize].count, 1);
                assert!(matches!(state.slots[at], Slot::Free));
                assert_eq!(host.log_messages(), None);
            }
        }
    }
}
