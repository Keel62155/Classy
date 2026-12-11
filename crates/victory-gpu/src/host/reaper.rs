// SPDX-License-Identifier: GPL-3.0-or-later
// Adapted from larpcity/larp f2d29fea48a920b608c2e750d25ebfe06e0288c2,
// host.rs reaper_tx/bury. Copyright LARP/VIctory contributors.
//! Opt-in, bounded off-thread COM release after the existing completion/lag gate.
//! Only buffers are offloaded: their size is known without another allocation-info
//! query. Textures and arbitrary completion actions retain synchronous destruction.
use std::sync::{
    OnceLock,
    atomic::{AtomicUsize, Ordering},
    mpsc::{SyncSender, TrySendError},
};
use windows::Win32::Graphics::Direct3D12::{D3D12_RESOURCE_DIMENSION_BUFFER, ID3D12Resource};

const BYTE_BUDGET: usize = 64 << 20;
const QUEUE_BATCHES: usize = 8;
const BATCH_OBJECTS: usize = 64;
static PENDING: AtomicUsize = AtomicUsize::new(0);

pub(super) fn enabled() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| {
        let on = std::env::var("VICTORY_RESOURCE_REAPER").is_ok_and(|v| v.trim() == "1");
        tracing::info!(
            on,
            "resource reaper: completed buffers only, 64 MiB and eight batches maximum"
        );
        on
    })
}

fn reserve(pending: &AtomicUsize, bytes: usize) -> bool {
    pending
        .fetch_update(Ordering::AcqRel, Ordering::Acquire, |used| {
            used.checked_add(bytes).filter(|&next| next <= BYTE_BUDGET)
        })
        .is_ok()
}

/// Failed sends return ownership to the caller; never block a rendering thread.
fn send<T>(
    tx: &SyncSender<(usize, Vec<T>)>,
    pending: &AtomicUsize,
    bytes: usize,
    batch: Vec<T>,
) -> Result<(), Vec<T>> {
    if !reserve(pending, bytes) {
        return Err(batch);
    }
    match tx.try_send((bytes, batch)) {
        Ok(()) => Ok(()),
        Err(TrySendError::Full((bytes, batch)) | TrySendError::Disconnected((bytes, batch))) => {
            pending.fetch_sub(bytes, Ordering::AcqRel);
            Err(batch)
        }
    }
}

fn worker() -> Option<&'static SyncSender<(usize, Vec<ID3D12Resource>)>> {
    static TX: OnceLock<Option<SyncSender<(usize, Vec<ID3D12Resource>)>>> = OnceLock::new();
    TX.get_or_init(|| {
        let (tx, rx) = std::sync::mpsc::sync_channel::<(usize, Vec<ID3D12Resource>)>(QUEUE_BATCHES);
        std::thread::Builder::new()
            .name("classy-resource-reaper".into())
            .spawn(move || {
                unsafe {
                    use windows::Win32::System::Threading::{
                        GetCurrentThread, SetThreadPriority, THREAD_PRIORITY_BELOW_NORMAL,
                    };
                    let _ = SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_BELOW_NORMAL);
                }
                while let Ok((bytes, resources)) = rx.recv() {
                    drop(resources);
                    PENDING.fetch_sub(bytes, Ordering::AcqRel);
                }
            })
            .ok()
            .map(|_| tx)
    })
    .as_ref()
}

/// Must only receive objects already released by Host::bury's original gate.
pub(super) fn completed(resources: Vec<ID3D12Resource>) {
    if !enabled() {
        drop(resources);
        return;
    }
    let Some(tx) = worker() else {
        drop(resources);
        return;
    };
    let mut batch = Vec::new();
    let mut bytes = 0usize;
    for resource in resources {
        let desc = unsafe { resource.GetDesc() };
        // Round buffers up to ordinary placement alignment; unsupported alignment,
        // textures and arithmetic overflow take the original inline release path.
        let size = if desc.Dimension == D3D12_RESOURCE_DIMENSION_BUFFER && desc.Alignment <= 65536 {
            usize::try_from(desc.Width)
                .ok()
                .and_then(|n| n.checked_add(65535))
                .map(|n| n & !65535)
        } else {
            None
        };
        let Some(size) = size.filter(|&n| n > 0 && n <= BYTE_BUDGET) else {
            drop(resource);
            continue;
        };
        if batch.len() == BATCH_OBJECTS || bytes.saturating_add(size) > BYTE_BUDGET {
            drop(send(tx, &PENDING, bytes, std::mem::take(&mut batch)));
            bytes = 0;
        }
        bytes += size;
        batch.push(resource);
    }
    if !batch.is_empty() {
        drop(send(tx, &PENDING, bytes, batch));
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn budget_cannot_overflow_or_exceed_the_cap() {
        let pending = AtomicUsize::new(BYTE_BUDGET - 1);
        assert!(!reserve(&pending, 2));
        assert!(!reserve(&pending, usize::MAX));
        assert!(reserve(&pending, 1));
        assert!(!reserve(&pending, 1));
        assert_eq!(pending.load(Ordering::Relaxed), BYTE_BUDGET);
    }
    #[test]
    fn full_and_disconnected_queues_return_ownership_and_restore_budget() {
        let pending = AtomicUsize::new(0);
        let (tx, rx) = std::sync::mpsc::sync_channel(1);
        assert!(send(&tx, &pending, 1024, vec![1]).is_ok());
        assert_eq!(send(&tx, &pending, 2048, vec![2]), Err(vec![2]));
        assert_eq!(pending.load(Ordering::Relaxed), 1024);
        assert_eq!(rx.recv().unwrap(), (1024, vec![1]));
        pending.fetch_sub(1024, Ordering::Relaxed);
        drop(rx);
        assert_eq!(send(&tx, &pending, 4096, vec![3]), Err(vec![3]));
        assert_eq!(pending.load(Ordering::Relaxed), 0);
    }
}
