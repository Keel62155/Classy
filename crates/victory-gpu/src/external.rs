//! Host work that a host library records into a title's command list in
//! place of a console one (DLSS in place of the title's FidelityFX
//! upscaling, `crate::streamline`): the title textures' host copies in the
//! states the library is told, prepared as a compute shader's inputs would
//! be, and what was written.
//!
//! Ported from DexNom's fork (DexNom/VIctory, `crates/victory-gpu/src/external.rs`,
//! GPL-3.0-or-later); the work runs where the title's list is translated
//! (`crate::list::external`, also with `VICTORY_THIN=1`).
//!
//! The PC's FidelityFX DLL in place of the title's (`VICTORY_FSR_DLL`,
//! `victory_hle::modules::fidelityfx_pc`) records at the call instead
//! ([`record`]) and is given the host device ([`host_device`]). From
//! Project Neptune VI 1.0.2 (`crates/victory-gpu/src/external.rs`),
//! GPL-3.0-or-later.
#![allow(clippy::not_unsafe_ptr_arg_deref)]

use std::ffi::c_void;

use windows::Win32::Graphics::Direct3D12::ID3D12Resource;
use windows::core::Interface;

use crate::host::HostList;
use crate::object::This;

/// A title texture's host copy, moved to the host resource `state` in
/// `list`, and the state it is in: `state` without the bits the host copy
/// cannot take (see `host::legal_state`). What the list records next finds
/// it there and must leave it there. The list holds the texture until it is
/// reset. `None` for a buffer.
pub(crate) fn host_texture(list: &HostList, resource: This, state: u32) -> Option<(ID3D12Resource, u32)> {
    let texture = crate::resource::host_resource(resource)?.clone();
    crate::list::ensure_state(list, resource, state);
    let state = crate::host::legal_state(&texture, state);
    Some((texture, state))
}

/// Prepares a title-authored input with the alias, upload and depth twin
/// rules a compute shader's resource view has in the renderer.
pub(crate) fn prepare_input(list: &HostList, resource: This) -> Option<()> {
    let texture = crate::resource::host_resource(resource)?;
    let aliased = crate::resource::alias_of(resource).is_some_and(|source| crate::texture::alias(list, resource, source.get()));
    if !aliased && crate::texture::title_written(texture) {
        crate::texture::upload_from(list, resource, 0);
    }
    list.twin_use(resource, false, false);
    Some(())
}

/// The library wrote `resource` on the host: its contents are there, not in
/// title memory.
pub(crate) fn output_written(resource: This) {
    crate::texture::host_written(resource);
}

/// Sends what the title submitted (the line of submissions first) and
/// settles it, before a library lets go of resources the GPU may still use.
pub(crate) fn finish_submitted() {
    crate::queue::before_sync();
    crate::host::settle_for_fence();
}

/// The host `ID3D12Device` (no reference taken), if there is a host GPU.
pub fn host_device() -> Option<*mut c_void> {
    crate::host::host().map(|h| h.device.as_raw())
}

/// Whether `object` is the device the title created.
pub fn is_title_device(object: *const c_void) -> bool {
    std::ptr::eq(object, (&raw const crate::device::DEVICE).cast())
}

/// One title list's host list, open for a PC library to record onto.
pub struct Pass<'a> {
    list: &'a HostList,
}

impl Pass<'_> {
    /// The host `ID3D12GraphicsCommandList` (no reference taken).
    pub fn command_list(&self) -> *mut c_void {
        self.list.list.as_raw()
    }

    /// The host texture behind title texture `texture` (no reference taken;
    /// the list holds it until reset), prepared as DLSS's are
    /// (`crate::streamline`) and moved to the host resource `state` on this
    /// list; `write` if the library writes it. `None` if `texture` is not a
    /// live title texture.
    pub fn texture(&mut self, texture: *const c_void, state: u32, write: bool) -> Option<*mut c_void> {
        let title: This = texture.cast();
        if !crate::resource::is_texture(title) {
            return None;
        }
        if !write {
            prepare_input(self.list, title)?;
        }
        let (host, legal) = host_texture(self.list, title, state)?;
        // shortcut: the library is told `state` and barriers from it while
        // the host copy is in `legal`; as Neptune, it runs anyway. Rewrite the
        // description's state if a GPU validation layer complains.
        if legal != state {
            static ONCE: std::sync::Once = std::sync::Once::new();
            ONCE.call_once(|| tracing::warn!(state, legal, "PC FidelityFX: a texture's host copy cannot be in the state the title declares"));
        }
        if write {
            output_written(title);
        }
        Some(host.as_raw())
    }
}

/// Runs `f` now with title list `list`'s host list; afterwards what the
/// title set is set again on it (the library set its own). `false` if
/// `list` is not a list of ours with a host list.
pub fn record(list: *const c_void, f: impl FnOnce(&mut Pass)) -> bool {
    crate::list::with_host(list.cast(), |host, state| {
        f(&mut Pass { list: host });
        state.replay(host);
    })
}
