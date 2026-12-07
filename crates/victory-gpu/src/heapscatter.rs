//! The fed graphics heap's copies on the host's own queue, as one compute
//! scatter (`VICTORY_HEAP_FEED_SCATTER`: on by default while the heap is bound;
//! `0`: every copy on the copy queue, as LARP).
//!
//! Bound, the title announced some 5,000 writes a frame (28 MB), each a copy
//! of its own on the copy queue, and the host queue went behind them at every
//! submission (`copyq::behind`). The copy engine took them one by one: the
//! host queue stood waiting, its lists piled up to the 256 in the air, and the
//! submitting thread waited 25 to 42 ms a frame for the card while it was
//! 56 % busy (sessions of 2026-12-05). Joining announcements that follow on
//! (`heapfeed::merging`) joined 63 of 5,000: they do not lie in a row.
//!
//! So the copies go ahead of the submission's lists on the host queue itself,
//! in a list of their own: what is 4-byte aligned and small is one entry
//! (card offset, upload offset, length) of a table that one dispatch per
//! upload buffer stores, a thread group an entry; the rest (unaligned bytes,
//! the first fill's chunks) are copy commands in the same list. Nothing waits
//! across queues. The order of the announcements is kept as the copy queue
//! kept it (`copyq::copy_runs`): a copy a later one covers is left out, and
//! the rest go in runs within which nothing overlaps, a barrier between runs.
//!
//! The card buffer is a buffer: it is in the common state between
//! `ExecuteCommandLists` calls (buffers decay to it), so the list moves it to
//! unordered access and back, and to copy destination around the copies.

use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Mutex, OnceLock};

use windows::Win32::Graphics::Direct3D12::*;
use windows::core::Interface;

use crate::host::copyq::CopyUp;

/// Whether the bound heap's copies go as a scatter on the host queue.
pub(crate) fn on() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var_os("VICTORY_HEAP_FEED_SCATTER").is_none_or(|v| v != "0"))
}

/// A copy longer than this is a copy command: a thread group per entry walks
/// its bytes, and a long one would keep 64 threads busy alone.
const ENTRY_MOST: u64 = 64 << 10;

/// Thread groups of one dispatch at most (D3D12's limit per dimension).
const GROUPS_MOST: usize = 65_535;

const SHADER: &str = r#"
#define RS "RootConstants(num32BitConstants=2, b0), SRV(t0), SRV(t1), UAV(u0)"
cbuffer Part : register(b0) { uint first; uint count; };
ByteAddressBuffer table : register(t0);
ByteAddressBuffer source : register(t1);
RWByteAddressBuffer card : register(u0);
[RootSignature(RS)]
[numthreads(64, 1, 1)]
void main(uint3 group : SV_GroupID, uint3 thread : SV_GroupThreadID) {
    if (group.x >= count) return;
    uint4 e = table.Load4((first + group.x) * 16u);
    for (uint i = thread.x * 4u; i < e.z; i += 256u) {
        card.Store(e.x + i, source.Load(e.y + i));
    }
}
"#;

struct Pass {
    root: ID3D12RootSignature,
    pso: ID3D12PipelineState,
}

fn pass(device: &ID3D12Device) -> Option<&'static Pass> {
    static PASS: OnceLock<Option<Pass>> = OnceLock::new();
    PASS.get_or_init(|| {
        let code = match crate::host::compile(SHADER, windows::core::s!("main"), windows::core::s!("cs_5_1")) {
            Ok(code) => code,
            Err(e) => {
                tracing::warn!("heap feed scatter: the shader did not compile ({e}); the copy queue carries the copies");
                return None;
            }
        };
        // SAFETY: the code lives through the calls; the root signature is
        // inside it.
        unsafe {
            let root: ID3D12RootSignature = device.CreateRootSignature(0, &code).ok()?;
            let pso: ID3D12PipelineState = device
                .CreateComputePipelineState(&D3D12_COMPUTE_PIPELINE_STATE_DESC {
                    pRootSignature: std::mem::transmute_copy(&root),
                    CS: D3D12_SHADER_BYTECODE { pShaderBytecode: code.as_ptr().cast(), BytecodeLength: code.len() },
                    ..Default::default()
                })
                .ok()?;
            crate::host::name(&pso, || "heap feed: announced writes scattered to the card".into());
            Some(Pass { root, pso })
        }
    })
    .as_ref()
}

/// A copy of the send, as the plan sees it.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) struct Place {
    /// Which upload buffer the bytes are in (any key that tells them apart).
    pub(crate) source: usize,
    pub(crate) at: u64,
    pub(crate) offset: u64,
    pub(crate) len: u64,
    /// An arena's piece (a buffer the table may name); own buffers are not.
    pub(crate) arena: bool,
}

/// One run of the plan: nothing in it overlaps.
#[derive(Debug, Default, PartialEq, Eq)]
pub(crate) struct Run {
    /// Entries by upload buffer: (index of a copy holding that buffer,
    /// the entries' copies).
    pub(crate) scatter: Vec<(usize, Vec<usize>)>,
    /// Copies that are commands.
    pub(crate) copies: Vec<usize>,
}

/// Whether a copy is an entry of the table: 4-byte aligned in the card
/// buffer and in its arena, and short.
pub(crate) fn entry(p: &Place) -> bool {
    p.arena && p.len > 0 && p.len <= ENTRY_MOST && p.at % 4 == 0 && p.offset % 4 == 0 && p.len % 4 == 0
}

/// The runs of a send, in order (`copyq::copy_runs`: a copy a later one
/// covers left out, a new run where one would overlap the run so far).
pub(crate) fn plan(places: &[Place]) -> Vec<Run> {
    let keys: Vec<(usize, u64, u64)> = places.iter().map(|p| (0usize, p.at, p.len)).collect();
    crate::host::copyq::copy_runs(&keys)
        .into_iter()
        .map(|run| {
            let mut out = Run::default();
            for i in run {
                let p = &places[i];
                if entry(p) {
                    match out.scatter.iter_mut().find(|(k, _)| places[*k].source == p.source) {
                        Some((_, list)) => list.push(i),
                        None => out.scatter.push((i, vec![i])),
                    }
                } else {
                    out.copies.push(i);
                }
            }
            out
        })
        .collect()
}

/// Per frame: entries scattered, dispatches, copy commands, sends.
static COUNTS: [AtomicU64; 4] = [const { AtomicU64::new(0) }; 4];

/// The scatter's part of the feed's frame line.
pub(crate) fn line_part(frames: f64) -> Option<String> {
    let c: [u64; 4] = std::array::from_fn(|i| COUNTS[i].swap(0, Ordering::Relaxed));
    (c[3] > 0).then(|| {
        format!(
            "on the host queue (VICTORY_HEAP_FEED_SCATTER): {:.1} entries in {:.1} dispatches, {:.1} copy commands, {:.1} lists",
            c[0] as f64 / frames,
            c[1] as f64 / frames,
            c[2] as f64 / frames,
            c[3] as f64 / frames
        )
    })
}

/// Lists of ours and the submission after which each may be used again.
type Kept = (u64, ID3D12CommandAllocator, ID3D12GraphicsCommandList);
static LISTS: Mutex<Vec<Kept>> = Mutex::new(Vec::new());

fn list(device: &ID3D12Device) -> Option<(ID3D12CommandAllocator, ID3D12GraphicsCommandList)> {
    let finished = crate::host::submissions().1;
    let free = {
        let mut lists = LISTS.lock().unwrap_or_else(|e| e.into_inner());
        lists.iter().position(|k| k.0 <= finished).map(|i| lists.swap_remove(i))
    };
    // SAFETY: the allocator's lists have finished on the card (the
    // submission they went ahead of has); plain creation otherwise.
    unsafe {
        if let Some((_, allocator, list)) = free {
            allocator.Reset().ok()?;
            list.Reset(&allocator, None).ok()?;
            return Some((allocator, list));
        }
        let allocator: ID3D12CommandAllocator = device.CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT).ok()?;
        let list: ID3D12GraphicsCommandList =
            device.CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, &allocator, None).ok()?;
        crate::host::name(&list, || "heap feed: scatter".into());
        Some((allocator, list))
    }
}

fn uav_barrier(resource: &ID3D12Resource) -> D3D12_RESOURCE_BARRIER {
    D3D12_RESOURCE_BARRIER {
        Type: D3D12_RESOURCE_BARRIER_TYPE_UAV,
        Flags: D3D12_RESOURCE_BARRIER_FLAG_NONE,
        Anonymous: D3D12_RESOURCE_BARRIER_0 {
            UAV: std::mem::ManuallyDrop::new(D3D12_RESOURCE_UAV_BARRIER {
                // SAFETY: a borrowed pointer; the barrier never releases it.
                pResource: unsafe { std::mem::transmute_copy(resource) },
            }),
        },
    }
}

/// The table's upload memory: (buffer, offset, mapped bytes), from the feed.
pub(crate) type TableMemory = (ID3D12Resource, u64, *mut u8);

/// Records the send's copies into a list of ours and puts it on `queue`
/// ahead of submission `number`'s lists. `table`: upload memory of at least
/// 16 bytes an entry, 16-byte aligned. False, with nothing on the queue, if
/// the pass, a list or the recording could not be had: the caller sends the
/// copies on the copy queue instead.
///
/// # Safety
/// The copies' buffers live until submission `number` has finished, and the
/// table memory is mapped and ours.
pub(crate) unsafe fn send(
    device: &ID3D12Device,
    queue: &ID3D12CommandQueue,
    number: u64,
    copies: &[CopyUp],
    places: &[Place],
    table: impl FnOnce(u64) -> Option<TableMemory>,
) -> bool {
    let Some(card) = copies.first().map(|c| c.to.clone()) else { return true };
    let Some(pass) = pass(device) else { return false };
    let runs = plan(places);
    let entries: usize = runs.iter().flat_map(|r| r.scatter.iter()).map(|(_, l)| l.len()).sum();
    let table = if entries > 0 {
        match table(entries as u64 * 16) {
            Some(t) => Some(t),
            None => return false,
        }
    } else {
        None
    };
    let Some((allocator, list)) = list(device) else { return false };
    // SAFETY: the caller's promises; an open list of ours.
    let recorded = unsafe {
        (|| -> windows::core::Result<(u64, u64, u64)> {
            let card_gpu = card.GetGPUVirtualAddress();
            let table_gpu = table.as_ref().map_or(0, |t| t.0.GetGPUVirtualAddress() + t.1);
            let (mut written, mut dispatches, mut commands) = (0usize, 0u64, 0u64);
            list.SetComputeRootSignature(&pass.root);
            list.SetPipelineState(&pass.pso);
            list.ResourceBarrier(&[crate::host::transition(&card, D3D12_RESOURCE_STATE_COMMON, D3D12_RESOURCE_STATE_UNORDERED_ACCESS)]);
            for (k, run) in runs.iter().enumerate() {
                if k > 0 {
                    list.ResourceBarrier(&[uav_barrier(&card)]);
                }
                for (holder, members) in &run.scatter {
                    let Some((_, _, data)) = &table else { break };
                    let first = written;
                    for &i in members {
                        let c = &copies[i];
                        let e: [u32; 4] = [c.at as u32, c.offset as u32, c.len as u32, 0];
                        std::ptr::copy_nonoverlapping(e.as_ptr().cast::<u8>(), data.add(written * 16), 16);
                        written += 1;
                    }
                    let source_gpu = copies[*holder].from.GetGPUVirtualAddress();
                    let mut done = 0usize;
                    while done < members.len() {
                        let count = (members.len() - done).min(GROUPS_MOST);
                        let constants = [(first + done) as u32, count as u32];
                        list.SetComputeRoot32BitConstants(0, 2, constants.as_ptr().cast(), 0);
                        list.SetComputeRootShaderResourceView(1, table_gpu);
                        list.SetComputeRootShaderResourceView(2, source_gpu);
                        list.SetComputeRootUnorderedAccessView(3, card_gpu);
                        list.Dispatch(count as u32, 1, 1);
                        dispatches += 1;
                        done += count;
                    }
                }
                if !run.copies.is_empty() {
                    list.ResourceBarrier(&[crate::host::transition(&card, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COPY_DEST)]);
                    for &i in &run.copies {
                        let c = &copies[i];
                        list.CopyBufferRegion(&c.to, c.at, &c.from, c.offset, c.len);
                        commands += 1;
                    }
                    list.ResourceBarrier(&[crate::host::transition(&card, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_UNORDERED_ACCESS)]);
                }
            }
            list.ResourceBarrier(&[crate::host::transition(&card, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, D3D12_RESOURCE_STATE_COMMON)]);
            list.Close()?;
            Ok((written as u64, dispatches, commands))
        })()
    };
    let Ok((written, dispatches, commands)) = recorded else {
        // Not on the queue: the list goes back as usable at once.
        LISTS.lock().unwrap_or_else(|e| e.into_inner()).push((0, allocator, list));
        return false;
    };
    // SAFETY: a closed list of ours.
    unsafe {
        let Ok(l) = list.cast::<ID3D12CommandList>() else {
            LISTS.lock().unwrap_or_else(|e| e.into_inner()).push((0, allocator, list));
            return false;
        };
        queue.ExecuteCommandLists(&[Some(l)]);
    }
    LISTS.lock().unwrap_or_else(|e| e.into_inner()).push((number, allocator, list));
    for (c, n) in COUNTS.iter().zip([written, dispatches, commands, 1]) {
        c.fetch_add(n, Ordering::Relaxed);
    }
    true
}

#[cfg(test)]
mod tests {
    use super::*;

    fn p(source: usize, at: u64, offset: u64, len: u64) -> Place {
        Place { source, at, offset, len, arena: true }
    }

    #[test]
    fn entries_are_aligned_short_arena_pieces() {
        assert!(entry(&p(1, 0, 0, 4)));
        assert!(entry(&p(1, 4096, 64, ENTRY_MOST)));
        assert!(!entry(&p(1, 2, 0, 4)), "unaligned in the card buffer");
        assert!(!entry(&p(1, 0, 2, 4)), "unaligned in the arena");
        assert!(!entry(&p(1, 0, 0, 6)), "not whole words");
        assert!(!entry(&p(1, 0, 0, ENTRY_MOST + 4)), "long");
        assert!(!entry(&Place { arena: false, ..p(1, 0, 0, 4) }), "an own buffer");
    }

    #[test]
    fn the_plan_keeps_order_and_splits_at_overlaps() {
        // 0: [0,16) from 1; 1: [20,36) from 2; 2: [8,11) from 1, three bytes;
        // 3: [100,104) from 1; 4: [0,8) from 1.
        let places = [p(1, 0, 0, 16), p(2, 20, 0, 16), p(1, 8, 32, 3), p(1, 100, 48, 4), p(1, 0, 64, 8)];
        let runs = plan(&places);
        // 2 shares bytes with 0: a run after it. 3 and 4 share none with 2
        // (4 ends where 2 begins) and go with it; 4 after 0 as it must.
        assert_eq!(runs.len(), 2);
        assert_eq!(runs[0].scatter, vec![(0, vec![0]), (1, vec![1])]);
        assert!(runs[0].copies.is_empty());
        assert_eq!(runs[1].scatter, vec![(3, vec![3, 4])]);
        assert_eq!(runs[1].copies, vec![2], "three bytes are a copy command");
    }

    #[test]
    fn a_copy_a_later_one_covers_is_left_out() {
        let places = [p(1, 0, 0, 16), p(1, 0, 16, 16)];
        let runs = plan(&places);
        assert_eq!(runs.len(), 1);
        assert_eq!(runs[0].scatter, vec![(1, vec![1])]);
    }

    #[test]
    fn an_empty_send_plans_nothing() {
        assert!(plan(&[]).is_empty());
    }
}
