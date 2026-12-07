//! CPU-only output-merger descriptors, from Whiplash (GPL-3.0-or-later).

use super::{Host, fail};
use windows::Win32::Graphics::Direct3D12::*;

struct OutputHeaps {
    colors: OutputHeap,
    depth: OutputHeap,
}

struct OutputHeap {
    _heap: ID3D12DescriptorHeap,
    start: usize,
    step: usize,
}

impl OutputHeap {
    fn new(device: &ID3D12Device, kind: D3D12_DESCRIPTOR_HEAP_TYPE, slots: u32) -> Self {
        // SAFETY: a CPU-only heap description and a live device.
        unsafe {
            let heap: ID3D12DescriptorHeap = device
                .CreateDescriptorHeap(&D3D12_DESCRIPTOR_HEAP_DESC {
                    Type: kind,
                    NumDescriptors: slots,
                    ..Default::default()
                })
                .unwrap_or_else(|e| fail(format_args!("output descriptor heap: {e}")));
            Self {
                start: heap.GetCPUDescriptorHandleForHeapStart().ptr,
                step: device.GetDescriptorHandleIncrementSize(kind) as usize,
                _heap: heap,
            }
        }
    }

    fn slot(&self, index: u32) -> D3D12_CPU_DESCRIPTOR_HANDLE {
        D3D12_CPU_DESCRIPTOR_HANDLE {
            ptr: self.start + index as usize * self.step,
        }
    }
}

pub(crate) struct OutputViews<'a> {
    device: &'a ID3D12Device,
    heaps: &'a OutputHeaps,
    next_rtv: u32,
    has_dsv: bool,
}

impl OutputViews<'_> {
    /// A host render target view, valid within the recording scope.
    pub(crate) fn rtv(
        &mut self,
        resource: Option<&ID3D12Resource>,
        desc: Option<&D3D12_RENDER_TARGET_VIEW_DESC>,
    ) -> D3D12_CPU_DESCRIPTOR_HANDLE {
        assert!(self.next_rtv < D3D12_SIMULTANEOUS_RENDER_TARGET_COUNT);
        let slot = self.heaps.colors.slot(self.next_rtv);
        self.next_rtv += 1;
        // SAFETY: this thread owns the slot and the resource is live, or the
        // description supplies the type of a null view.
        unsafe {
            self.device
                .CreateRenderTargetView(resource, desc.map(std::ptr::from_ref), slot)
        };
        slot
    }

    /// A host depth view, valid within the recording scope.
    pub(crate) fn dsv(
        &mut self,
        resource: &ID3D12Resource,
        desc: Option<&D3D12_DEPTH_STENCIL_VIEW_DESC>,
    ) -> D3D12_CPU_DESCRIPTOR_HANDLE {
        assert!(!std::mem::replace(&mut self.has_dsv, true));
        let slot = self.heaps.depth.slot(0);
        // SAFETY: this thread owns the slot and the resource is live.
        unsafe {
            self.device
                .CreateDepthStencilView(resource, desc.map(std::ptr::from_ref), slot)
        };
        slot
    }
}

impl Host {
    /// Prepare and record the CPU descriptors for one output-merger call (from Whiplash).
    pub(crate) fn output_views(&self, record: impl FnOnce(&mut OutputViews<'_>)) {
        thread_local! {
            static HEAPS: std::cell::RefCell<Option<OutputHeaps>> = const { std::cell::RefCell::new(None) };
        }
        HEAPS.with(|heaps| {
            let mut heaps = heaps.borrow_mut();
            let heaps = heaps.get_or_insert_with(|| OutputHeaps {
                colors: OutputHeap::new(
                    &self.device,
                    D3D12_DESCRIPTOR_HEAP_TYPE_RTV,
                    D3D12_SIMULTANEOUS_RENDER_TARGET_COUNT,
                ),
                depth: OutputHeap::new(&self.device, D3D12_DESCRIPTOR_HEAP_TYPE_DSV, 1),
            });
            record(&mut OutputViews {
                device: &self.device,
                heaps,
                next_rtv: 0,
                has_dsv: false,
            });
        });
    }
}
