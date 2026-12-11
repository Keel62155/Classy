// SPDX-License-Identifier: GPL-3.0-or-later
// Reused from larpcity/larp f2d29fea48a920b608c2e750d25ebfe06e0288c2,
// host.rs native pipeline identity and pipeline/blobs.rs scoped directories.
// Copyright LARP/VIctory contributors.
use std::path::{Path, PathBuf};
use windows::Win32::Devices::Display::{
    DISPLAYCONFIG_ADAPTER_NAME, DISPLAYCONFIG_DEVICE_INFO_GET_ADAPTER_NAME,
    DISPLAYCONFIG_DEVICE_INFO_HEADER, DisplayConfigGetDeviceInfo,
};
use windows::Win32::Graphics::Dxgi::*;
use windows::core::Interface;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) struct WindowsIdentity {
    pub(crate) adapter: [u8; 32],
    pub(crate) driver: u64,
    pub(crate) pix: bool,
}
pub(super) fn entries(root: &Path, identity: Option<WindowsIdentity>) -> Option<PathBuf> {
    let identity = identity?;
    let adapter = blake3::Hash::from_bytes(identity.adapter);
    let mode = if identity.pix { "pix" } else { "plain" };
    Some(root.join(format!(
        "blobs-windows-v1-{adapter}-{:016x}-{mode}",
        identity.driver
    )))
}
pub(crate) fn windows_pipeline_identity(
    adapter: &IDXGIAdapter3,
    pix: bool,
) -> Option<WindowsIdentity> {
    // SAFETY: the live adapter fills a descriptor with value fields.
    let desc = unsafe { adapter.GetDesc1() }.ok()?;
    // The LUID addresses this adapter in the current boot. Windows returns a
    // device interface path, which identifies the instance across boots.
    let mut name = DISPLAYCONFIG_ADAPTER_NAME {
        header: DISPLAYCONFIG_DEVICE_INFO_HEADER {
            r#type: DISPLAYCONFIG_DEVICE_INFO_GET_ADAPTER_NAME,
            size: size_of::<DISPLAYCONFIG_ADAPTER_NAME>() as u32,
            adapterId: desc.AdapterLuid,
            id: 0,
        },
        ..Default::default()
    };
    // SAFETY: the header starts a writable packet of its declared size.
    let status = unsafe { DisplayConfigGetDeviceInfo((&raw mut name).cast()) };
    let display_path = (status == 0).then_some(name.adapterDevicePath.as_slice());
    let (identity_name, used_description) = adapter_identity_name(&desc, display_path);
    if used_description {
        tracing::debug!(
            status,
            "host adapter: using DXGI description for native pipeline identity"
        );
    }
    // SAFETY: DXGI accepts this IID to report the selected adapter's driver
    // package version, shared by its D3D9, D3D11 and D3D12 UMDs since WDDM 2.3.
    let driver = unsafe { adapter.CheckInterfaceSupport(&IDXGIDevice::IID) }
        .inspect_err(|error| tracing::debug!(%error, "host adapter: no driver package version"))
        .ok()? as u64;
    adapter_identity(&desc, &identity_name, driver, pix)
}

// A display-less adapter still has a stable DXGI description. Prefix it so
// it cannot collide with a display path; the identity also hashes its PCI IDs.
fn adapter_identity_name(
    desc: &DXGI_ADAPTER_DESC1,
    display_path: Option<&[u16]>,
) -> (Vec<u16>, bool) {
    if let Some(path) = display_path
        && let Some(end) = path
            .iter()
            .position(|&unit| unit == 0)
            .filter(|&end| end != 0)
    {
        return (path[..=end].to_vec(), false);
    }
    let mut name: Vec<u16> = "desc:".encode_utf16().collect();
    name.extend(
        desc.Description
            .iter()
            .copied()
            .take_while(|&unit| unit != 0),
    );
    name.push(0);
    (name, true)
}

fn adapter_identity(
    desc: &DXGI_ADAPTER_DESC1,
    name: &[u16],
    driver: u64,
    pix: bool,
) -> Option<WindowsIdentity> {
    if desc.Flags & (DXGI_ADAPTER_FLAG_SOFTWARE.0 | DXGI_ADAPTER_FLAG_REMOTE.0) as u32 != 0
        || desc.VendorId == 0
        || desc.DeviceId == 0
        || driver == 0
    {
        return None;
    }
    let end = name
        .iter()
        .position(|&unit| unit == 0)
        .filter(|&end| end != 0)?;
    let mut hash = blake3::Hasher::new();
    for id in [desc.VendorId, desc.DeviceId, desc.SubSysId, desc.Revision] {
        hash.update(&id.to_le_bytes());
    }
    for &unit in &name[..end] {
        let unit = u8::try_from(unit).map_or(unit, |ascii| u16::from(ascii.to_ascii_lowercase()));
        hash.update(&unit.to_le_bytes());
    }
    Some(WindowsIdentity {
        adapter: *hash.finalize().as_bytes(),
        driver,
        pix,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn native_identity_is_persistent_across_boot_luid_changes_and_path_case() {
        let mut desc = DXGI_ADAPTER_DESC1 {
            VendorId: 0x10de,
            DeviceId: 0x2882,
            ..Default::default()
        };
        let a = adapter_identity(&desc, &[65, 0], 7, false).unwrap();
        desc.AdapterLuid.LowPart = 42;
        assert_eq!(adapter_identity(&desc, &[97, 0], 7, false), Some(a));
        assert_ne!(adapter_identity(&desc, &[66, 0], 7, false), Some(a));
    }
    #[test]
    fn incomplete_native_identity_never_reuses_legacy_directories() {
        let root = Path::new("cache");
        assert!(entries(root, None).is_none());
        let desc = DXGI_ADAPTER_DESC1 {
            VendorId: 1,
            DeviceId: 2,
            ..Default::default()
        };
        assert!(adapter_identity(&desc, &[65, 0], 0, false).is_none());
        assert!(adapter_identity(&desc, &[0], 1, false).is_none());
        let a = adapter_identity(&desc, &[65, 0], 1, false).unwrap();
        let path = entries(root, Some(a)).unwrap();
        assert_ne!(path, root.join("blobs"));
        assert_ne!(path, root.join("blobs-pix"));
        assert_ne!(
            entries(root, Some(WindowsIdentity { driver: 2, ..a })),
            Some(path.clone())
        );
        assert_ne!(
            entries(root, Some(WindowsIdentity { pix: true, ..a })),
            Some(path)
        );
    }
    #[test]
    fn displayless_adapter_fallback_still_uses_device_ids_and_description() {
        let mut desc = DXGI_ADAPTER_DESC1 {
            VendorId: 1,
            DeviceId: 2,
            ..Default::default()
        };
        desc.Description[0] = 65;
        let (name, fallback) = adapter_identity_name(&desc, None);
        assert!(fallback);
        let a = adapter_identity(&desc, &name, 1, false).unwrap();
        desc.DeviceId = 3;
        assert_ne!(adapter_identity(&desc, &name, 1, false), Some(a));
    }
}
