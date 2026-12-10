//! TrueKeys 0.2.1 host adapter. The original MIT-licensed implementation is
//! built from third_party/truekeys; no installer, game DLL replacement or
//! original executable modification is needed.

use anyhow::{Context, Result, ensure};
use std::path::Path;

#[link(name = "kernel32")]
unsafe extern "system" {
    fn LoadLibraryExW(
        file: *const u16,
        file_handle: *mut std::ffi::c_void,
        flags: u32,
    ) -> *mut std::ffi::c_void;
    fn GetProcAddress(module: *mut std::ffi::c_void, name: *const u8) -> usize;
}

pub(crate) fn start(
    image: &victory_loader::LoadedImage,
    known: bool,
    title_dir: &Path,
) -> Result<()> {
    ensure!(
        known && image.info().timestamp == 0x6af7_83d4 && image.info().size_of_image == 0x0b06_d000,
        "TrueKeys 0.2.1 requires the supported retail build; refusing fixed-address hooks on another image"
    );
    let exe = std::env::current_exe()?;
    let root = exe.parent().context("runtime has no parent directory")?;
    for name in ["truekeys.dll", "truekeys.ini", "input_icons_truekeys.gfx"] {
        ensure!(
            root.join(name).is_file(),
            "Missing TrueKeys runtime file: {name}. Extract the complete Classy release."
        );
    }
    ensure!(
        !title_dir
            .join("amd_fidelityfx_loader_xbox_original.dll")
            .exists(),
        "An external TrueKeys stand-in may already be installed. Use an unmodified game with the integrated Classy release."
    );
    let path: Vec<u16> = root
        .join("truekeys.dll")
        .as_os_str()
        .to_string_lossy()
        .encode_utf16()
        .chain([0])
        .collect();
    let directory: Vec<u16> = root.as_os_str().to_string_lossy().encode_utf16().collect();
    // SAFETY: absolute path, trusted locally built DLL, ABI exports checked
    // before use, game imports bound and no game entry point has run yet.
    unsafe {
        let module = LoadLibraryExW(path.as_ptr(), std::ptr::null_mut(), 0x100 | 0x1000);
        ensure!(
            !module.is_null(),
            "TrueKeys DLL could not be loaded: {}",
            std::io::Error::last_os_error()
        );
        let begin = GetProcAddress(module, c"truekeys_classy_start".as_ptr().cast());
        let controller = GetProcAddress(module, c"truekeys_classy_controller".as_ptr().cast());
        let frame = GetProcAddress(module, c"truekeys_classy_frame".as_ptr().cast());
        ensure!(
            begin != 0 && controller != 0 && frame != 0,
            "TrueKeys DLL lacks the Classy host adapter ABI; do not substitute the installer stand-in DLL"
        );
        let begin: unsafe extern "system" fn(usize, *const u16, usize) -> u32 =
            std::mem::transmute(begin);
        ensure!(
            begin(image.base(), directory.as_ptr(), directory.len()) == 1,
            "TrueKeys initialization failed; inspect truekeys.log"
        );
        victory_hle::modules::gameinput::use_truekeys(
            std::mem::transmute::<usize, unsafe extern "system" fn(u32)>(controller),
            std::mem::transmute::<usize, unsafe extern "system" fn(*const u8)>(frame),
        );
        // Deliberately kept loaded: game hooks and input callbacks reference it.
    }
    println!(
        "input          TrueKeys 0.2.1: native actions and contextual keycaps; legacy Classy mappings/prompts bypassed"
    );
    Ok(())
}
