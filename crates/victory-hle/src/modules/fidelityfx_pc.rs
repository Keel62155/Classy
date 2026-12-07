//! `amd_fidelityfx_loader_xbox.dll`, redirected to a PC FidelityFX DLL.
//!
//! From Project Neptune VI 1.0.2 (`crates/victory-hle/src/modules/fidelityfx.rs`),
//! GPL-3.0-or-later.
//!
//! The title upscales with AMD's FSR through the FidelityFX API
//! (`ffxCreateContext`, `ffxDispatch`, ...). The console build and the PC
//! build export the same five functions. With `VICTORY_FSR_DLL=<path>` set
//! (`amd_fidelityfx_upscaler_dx12.dll`, or the `loader_dx12` beside it) the
//! title's loader is not mapped: its imports and its `LoadLibrary` get this
//! module, and each call goes to the PC DLL (on an RDNA 4 GPU, AMD's FSR 4),
//! so tools that hook that DLL (OptiScaler) see the title's upscaler like any
//! PC game's. Without the variable nothing here is registered.
//!
//! With DLSS or frame generation on, `super::fidelityfx::Interpose` binds the
//! title's imports through its own functions, which call these as the
//! title's: DLSS still takes the upscalings it can, and frame generation
//! still notes depth and motion vectors.
//!
//! The PC DLL needs real D3D12 objects where the title passes its console
//! ones: the device in the context's backend description, and in a dispatch
//! the command list and the textures, which get the host list the title's
//! list records onto and the host textures behind the title's, in the states
//! the title declares (`victory_gpu::external`). Descriptions are patched in
//! place for the call and restored after it.
#![allow(non_snake_case)]
// Title code calls these through its import table.
#![allow(clippy::not_unsafe_ptr_arg_deref)]

use std::ffi::c_void;
use std::sync::{Mutex, OnceLock};

use victory_gpu::external;
use victory_gpu::streamline::plan::host_state;

use super::fidelityfx::{DISPATCH_UPSCALE, LOADER_DLL, OK, PARAMETER as ERROR_PARAMETER};
use crate::HleModule;

/// The environment variable that turns the redirect on.
const VARIABLE: &str = "VICTORY_FSR_DLL";

/// The title DLLs the redirect answers for (lower case, as the registry
/// reads them).
const DLLS: [&str; 3] = [
    LOADER_DLL,
    "amd_fidelityfx_upscaler_xbox.dll",
    "amd_fidelityfx_framegeneration_xbox.dll",
];

/// The DLL named by the variable, once its Authenticode signature checks
/// out. An unsigned or missing file leaves the redirect off, so the title
/// keeps its own upscaler, as without the variable.
fn path() -> Option<std::path::PathBuf> {
    static PATH: OnceLock<Option<std::path::PathBuf>> = OnceLock::new();
    PATH.get_or_init(|| {
        let raw: std::path::PathBuf = std::env::var_os(VARIABLE).filter(|p| !p.is_empty())?.into();
        // A full path: the loader then searches only its folder and System32.
        let checked = std::path::absolute(&raw)
            .map_err(|e| e.to_string())
            .and_then(|p| victory_gpu::streamline::verify_signature(&p).map(|()| p));
        match checked {
            Ok(p) => Some(p),
            Err(error) => {
                tracing::warn!(path = %raw.display(), %error, "{VARIABLE}: not loaded, the title keeps its own upscaler");
                None
            }
        }
    })
    .clone()
}

/// Whether the redirect is on.
pub fn enabled() -> bool {
    path().is_some()
}

/// Whether the title's `file` is answered by the redirect instead of being
/// mapped from the title's folder.
pub fn replaces(file: &str) -> bool {
    enabled() && DLLS.iter().any(|d| d.eq_ignore_ascii_case(file))
}

// ffxReturnCode_t
const ERROR: u32 = 1;

// Description types (`ffx_api_types.h`, `ffx_api_dx12.h`, `ffx_upscale.h`).
const DESC_OVERRIDE_VERSION: u64 = 0x1;
const CREATE_BACKEND_DX12: u64 = 0x2;
const DISPATCH_GENERATE_REACTIVE_MASK: u64 = 0x1_0002;

type Create = unsafe extern "system" fn(*mut *mut c_void, *mut u8, *const c_void) -> u32;
type Destroy = unsafe extern "system" fn(*mut *mut c_void, *const c_void) -> u32;
type Header = unsafe extern "system" fn(*mut *mut c_void, *mut u8) -> u32;

struct Api {
    create: Create,
    destroy: Destroy,
    configure: Header,
    query: Header,
    dispatch: Header,
}

/// The PC DLL's functions, loaded on first use.
fn api() -> Option<&'static Api> {
    static API: OnceLock<Option<Api>> = OnceLock::new();
    API.get_or_init(|| {
        let path = path()?;
        match load(&path) {
            Ok(api) => {
                println!(
                    "fidelityfx     {} (host, for the title's upscaler)",
                    path.display()
                );
                Some(api)
            }
            Err(error) => {
                tracing::error!(path = %path.display(), %error, "the PC FidelityFX DLL");
                None
            }
        }
    })
    .as_ref()
}

fn load(path: &std::path::Path) -> Result<Api, String> {
    use std::os::windows::ffi::OsStrExt;
    use windows_sys::Win32::System::LibraryLoader::{
        GetProcAddress, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR, LOAD_LIBRARY_SEARCH_SYSTEM32, LoadLibraryExW,
    };
    let wide: Vec<u16> = path.as_os_str().encode_wide().chain([0]).collect();
    // SAFETY: a NUL-terminated full path. Its own folder and System32 only,
    // never the current folder or PATH.
    let module = unsafe {
        LoadLibraryExW(
            wide.as_ptr(),
            std::ptr::null_mut(),
            LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32,
        )
    };
    if module.is_null() {
        return Err(format!(
            "LoadLibrary failed: {}",
            std::io::Error::last_os_error()
        ));
    }
    let export = |name: &'static [u8]| {
        // SAFETY: a loaded module and a NUL-terminated name.
        unsafe { GetProcAddress(module, name.as_ptr()) }
            .map(|f| f as usize)
            .ok_or_else(|| {
                format!(
                    "no export {}",
                    String::from_utf8_lossy(&name[..name.len() - 1])
                )
            })
    };
    // SAFETY: the five exports have these signatures in every FidelityFX
    // API DLL (`ffx_api.h`).
    unsafe {
        Ok(Api {
            create: std::mem::transmute::<usize, Create>(export(b"ffxCreateContext\0")?),
            destroy: std::mem::transmute::<usize, Destroy>(export(b"ffxDestroyContext\0")?),
            configure: std::mem::transmute::<usize, Header>(export(b"ffxConfigure\0")?),
            query: std::mem::transmute::<usize, Header>(export(b"ffxQuery\0")?),
            dispatch: std::mem::transmute::<usize, Header>(export(b"ffxDispatch\0")?),
        })
    }
}

/// Words of title memory changed for one call, put back after it.
#[derive(Default)]
struct Patches(Vec<(*mut usize, usize)>);

impl Patches {
    /// Sets the word at `at` to `new`.
    ///
    /// # Safety
    /// `at` is a writable, aligned word of a description the title passed.
    unsafe fn set(&mut self, at: *mut usize, new: usize) {
        // SAFETY: as the caller says.
        unsafe {
            self.0.push((at, at.read()));
            at.write(new);
        }
    }
}

impl Drop for Patches {
    fn drop(&mut self) {
        for &(at, old) in self.0.iter().rev() {
            // SAFETY: written by `set` on the same call.
            unsafe { at.write(old) };
        }
    }
}

/// Logs the description types a call carries, once per type: what the
/// title sends is not documented for the console build.
fn note(call: &str, head: *const u8) {
    static SEEN: Mutex<Vec<(String, u64)>> = Mutex::new(Vec::new());
    let mut node = head;
    for _ in 0..16 {
        if node.is_null() {
            break;
        }
        // SAFETY: a title description: type, then the next one.
        let (ty, next) = unsafe {
            (
                node.cast::<u64>().read_unaligned(),
                node.add(8).cast::<*const u8>().read_unaligned(),
            )
        };
        let fresh = {
            let mut seen = SEEN.lock().unwrap_or_else(|e| e.into_inner());
            let key = (call.to_owned(), ty);
            let fresh = !seen.contains(&key);
            if fresh {
                seen.push(key);
            }
            fresh
        };
        if fresh {
            // SAFETY: the first 12 words of a description, as a dump to
            // learn its layout from.
            let words: Vec<u64> = (0..12)
                .map(|i| unsafe { node.cast::<u64>().add(i).read_unaligned() })
                .collect();
            tracing::info!(call, ty = format_args!("{ty:#x}"), words = ?words.iter().map(|w| format!("{w:#x}")).collect::<Vec<_>>(), "FidelityFX description");
        }
        node = next;
    }
}

/// Replaces the title's device in the words `from..to` (byte offsets) of
/// description `node`.
fn swap_device(patches: &mut Patches, node: *mut u8, from: usize, to: usize, host: *mut c_void) {
    let mut at = from;
    while at + 8 <= to {
        // SAFETY: inside a description the title passed; read unaligned
        // first, patched only where it holds the title's device.
        unsafe {
            let word = node.add(at).cast::<usize>();
            if external::is_title_device(word.read_unaligned() as *const c_void)
                && word.is_aligned()
            {
                patches.set(word, host as usize);
            }
        }
        at += 8;
    }
}

/// `ffxCreateContext(context, desc, allocation callbacks)`: the backend
/// description names the host device; one is added if the title sends
/// none. The title's allocation callbacks are not passed on (the host DLL
/// allocates itself), nor is a version override: the title names a
/// provider of the console build.
extern "system" fn ffxCreateContext(
    context: *mut *mut c_void,
    desc: *mut u8,
    _alloc: *const c_void,
) -> u32 {
    let Some(api) = api() else { return ERROR };
    let Some(device) = external::host_device() else {
        return ERROR;
    };
    if desc.is_null() {
        return ERROR_PARAMETER;
    }
    note("create", desc);
    let mut patches = Patches::default();
    let mut backend = [CREATE_BACKEND_DX12, 0, device as u64];
    let mut has_backend = false;
    let mut last = desc;
    let mut previous: *mut u8 = std::ptr::null_mut();
    let mut node = desc;
    for _ in 0..32 {
        if node.is_null() {
            break;
        }
        // SAFETY: a title description: type, then the next one.
        let (ty, next) = unsafe {
            (
                node.cast::<u64>().read_unaligned(),
                node.add(8).cast::<*mut u8>().read_unaligned(),
            )
        };
        if ty == CREATE_BACKEND_DX12 {
            has_backend = true;
            swap_device(&mut patches, node, 16, 24, device);
        }
        if ty == DESC_OVERRIDE_VERSION && !previous.is_null() {
            tracing::info!(
                "FidelityFX: the title's version override is not passed to the host DLL"
            );
            // SAFETY: the previous description's next-pointer word.
            unsafe { patches.set(previous.add(8).cast(), next as usize) };
        } else {
            previous = node;
        }
        last = node;
        node = next;
    }
    if !has_backend {
        tracing::info!("FidelityFX: no backend description from the title; adding the host device");
        // SAFETY: the last description's next-pointer word; `backend` lives
        // through the call.
        unsafe { patches.set(last.add(8).cast(), backend.as_mut_ptr() as usize) };
    }
    // SAFETY: the PC DLL's export, with a description the title wrote and
    // we patched.
    let code = unsafe { (api.create)(context, desc, std::ptr::null()) };
    drop(patches);
    tracing::info!(code, "ffxCreateContext on the host DLL");
    code
}

extern "system" fn ffxDestroyContext(context: *mut *mut c_void, _alloc: *const c_void) -> u32 {
    let Some(api) = api() else { return ERROR };
    // SAFETY: the PC DLL's export.
    unsafe { (api.destroy)(context, std::ptr::null()) }
}

/// A description with the title's device somewhere in its first words
/// (queries and configurations): the host's in its place.
fn with_host_device(
    call: &str,
    context: *mut *mut c_void,
    desc: *mut u8,
    f: impl FnOnce(&Api) -> Header,
) -> u32 {
    let Some(api) = api() else { return ERROR };
    note(call, desc);
    let mut patches = Patches::default();
    if let Some(device) = external::host_device() {
        let mut node = desc;
        for _ in 0..16 {
            if node.is_null() {
                break;
            }
            swap_device(&mut patches, node, 16, 96, device);
            // SAFETY: a title description's next-pointer word.
            node = unsafe { node.add(8).cast::<*mut u8>().read_unaligned() };
        }
    }
    // SAFETY: the PC DLL's export.
    unsafe { f(api)(context, desc) }
}

extern "system" fn ffxConfigure(context: *mut *mut c_void, desc: *mut u8) -> u32 {
    with_host_device("configure", context, desc, |api| api.configure)
}

extern "system" fn ffxQuery(context: *mut *mut c_void, desc: *mut u8) -> u32 {
    with_host_device("query", context, desc, |api| api.query)
}

/// Where a dispatch description keeps its command list, and its resources
/// (each `FfxApiResource`: pointer, 32-byte description, state; 48 bytes)
/// with whether the effect writes them.
const RESOURCE_SIZE: usize = 48;
const RESOURCE_STATE: usize = 40;
const COMMAND_LIST: usize = 16;
const UPSCALE: [(usize, bool); 7] = [
    (24, false),
    (24 + RESOURCE_SIZE, false),
    (24 + 2 * RESOURCE_SIZE, false),
    (24 + 3 * RESOURCE_SIZE, false),
    (24 + 4 * RESOURCE_SIZE, false),
    (24 + 5 * RESOURCE_SIZE, false),
    (24 + 6 * RESOURCE_SIZE, true),
];
const REACTIVE_MASK: [(usize, bool); 3] = [
    (24, false),
    (24 + RESOURCE_SIZE, false),
    (24 + 2 * RESOURCE_SIZE, true),
];

/// `ffxDispatch(context, desc)`: the title's command list and textures
/// become the host's for the call.
extern "system" fn ffxDispatch(context: *mut *mut c_void, desc: *mut u8) -> u32 {
    let Some(api) = api() else { return ERROR };
    if desc.is_null() {
        return ERROR_PARAMETER;
    }
    note("dispatch", desc);
    // SAFETY: a description: its type first.
    let ty = unsafe { desc.cast::<u64>().read_unaligned() };
    let resources: &[(usize, bool)] = match ty {
        DISPATCH_UPSCALE => &UPSCALE,
        DISPATCH_GENERATE_REACTIVE_MASK => &REACTIVE_MASK,
        _ => {
            // SAFETY: the PC DLL's export; nothing here names console objects.
            return unsafe { (api.dispatch)(context, desc) };
        }
    };
    // Diagnostics for the grainy picture: what the title gives the upscaler (FidelityFX API
    // `ffxDispatchDescUpscale` layout) for its first 40 dispatches.
    if ty == DISPATCH_UPSCALE {
        static SEEN: std::sync::atomic::AtomicU32 = std::sync::atomic::AtomicU32::new(0);
        if SEEN.fetch_add(1, std::sync::atomic::Ordering::Relaxed) < 40 {
            // SAFETY: fields of the title's upscale dispatch description, read as stored.
            let (f, u) = unsafe {
                (|at: usize| desc.add(at).cast::<f32>().read_unaligned(), |at: usize| desc.add(at).cast::<u32>().read_unaligned())
            };
            tracing::info!(
                jitter = ?(f(0x168), f(0x16c)), mv_scale = ?(f(0x170), f(0x174)), render = ?(u(0x178), u(0x17c)),
                upscale = ?(u(0x180), u(0x184)), sharpen = u(0x188) & 0xff, frame_ms = f(0x190), pre_exposure = f(0x194),
                reset = u(0x198) & 0xff, near_far = ?(f(0x19c), f(0x1a0)), fov = f(0x1a4), flags = u(0x1ac),
                "FSR upscale dispatch"
            );
        }
    }
    // SAFETY: the command list's word of a dispatch description.
    let list = unsafe { desc.add(COMMAND_LIST).cast::<usize>().read_unaligned() };
    let mut code = ERROR;
    let mut patches = Patches::default();
    let recorded = external::record(list as *const c_void, |pass| {
        // SAFETY: the words of a dispatch description the title passed,
        // aligned as the C structures are.
        unsafe {
            patches.set(desc.add(COMMAND_LIST).cast(), pass.command_list() as usize);
            for &(at, write) in resources {
                let slot = desc.add(at).cast::<usize>();
                let title = slot.read_unaligned();
                if title == 0 {
                    continue;
                }
                let declared = desc.add(at + RESOURCE_STATE).cast::<u32>().read_unaligned();
                // The PC backend reads the declared state as this D3D12 one.
                let host = host_state(declared)
                    .and_then(|state| pass.texture(title as *const c_void, state, write));
                match host {
                    Some(host) => patches.set(slot, host as usize),
                    None => {
                        tracing::warn!(
                            slot = at,
                            resource = title,
                            state = declared,
                            "FidelityFX dispatch: not a texture of the title, or a state not mapped for a texture (generic read, indirect)"
                        );
                        code = ERROR_PARAMETER;
                        return;
                    }
                }
            }
            code = (api.dispatch)(context, desc);
        }
    });
    drop(patches);
    if !recorded {
        tracing::warn!("FidelityFX dispatch: the command list is not one of the title's");
        return ERROR_PARAMETER;
    }
    if code != OK {
        tracing::warn!(code, "ffxDispatch on the host DLL");
    }
    code
}

pub(crate) fn module() -> HleModule {
    HleModule {
        name: "fidelityfx",
        dlls: &DLLS,
        exports: vec![
            crate::hle_export!(ffxCreateContext),
            crate::hle_export!(ffxDestroyContext),
            crate::hle_export!(ffxConfigure),
            crate::hle_export!(ffxQuery),
            crate::hle_export!(ffxDispatch),
        ],
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn patches_are_put_back() {
        let mut words = [1usize, 2];
        {
            let mut p = Patches::default();
            // SAFETY: aligned words of a local array.
            unsafe {
                p.set(&mut words[0], 9);
                p.set(&mut words[0], 10);
                p.set(&mut words[1], 7);
            }
            assert_eq!(words, [10, 7]);
        }
        assert_eq!(words, [1, 2]);
    }

    /// The registry matches lower-case names only.
    #[test]
    fn served_names_are_lower_case() {
        assert!(DLLS.iter().all(|d| *d == d.to_ascii_lowercase()));
    }
}
