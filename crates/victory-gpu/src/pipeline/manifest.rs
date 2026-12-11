// SPDX-License-Identifier: GPL-3.0-or-later
// Codec, atomic writer and module identity reused from larpcity/larp
// f2d29fea48a920b608c2e750d25ebfe06e0288c2 pipeline/manifest.rs.
// Copyright LARP/VIctory contributors. Conservative Classy integration:
// opt-in, scoped disk blobs required, executable/environment identity and
// stable sampler generation; never skips first-use or initialization producers.
use std::collections::HashMap;
use std::ffi::OsString;
use std::fs::File;
use std::io::{self, Read, Write};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Mutex, OnceLock};
const MAGIC: &[u8; 8] = b"VICMAN01";
const IDENTITY: usize = 32;
const HEADER: usize = 40;
const RECORD: usize = 32;
const MAX_ENTRIES: usize = 200_000;
const MAX_BYTES: usize = HEADER + MAX_ENTRIES * RECORD;
type Entries = HashMap<[u8; 16], [u8; 16]>;
static SKIPPED: AtomicU64 = AtomicU64::new(0);
static DIRTY: AtomicBool = AtomicBool::new(false);
pub(super) fn dirty() -> bool {
    DIRTY.load(Ordering::Acquire)
}
struct Data {
    entries: Entries,
    dirty: bool,
}
struct Loaded {
    path: PathBuf,
    identity: [u8; 32],
    samplers: u64,
    data: Mutex<Data>,
}

pub(super) fn enabled() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var("VICTORY_WARM_MANIFEST").is_ok_and(|v| v.trim() == "1"))
        && super::blobs::enabled()
}
fn hash_part(hash: &mut blake3::Hasher, bytes: &[u8]) {
    hash.update(&(bytes.len() as u64).to_le_bytes());
    hash.update(bytes);
}
fn executable_hash() -> io::Result<[u8; 32]> {
    let mut file = File::open(std::env::current_exe()?)?;
    let mut hash = blake3::Hasher::new();
    let mut bytes = [0u8; 65536];
    loop {
        let n = file.read(&mut bytes)?;
        if n == 0 {
            break;
        }
        hash.update(&bytes[..n]);
    }
    Ok(*hash.finalize().as_bytes())
}
fn loaded() -> Option<&'static Loaded> {
    if !enabled() {
        return None;
    }
    static LOADED: OnceLock<Option<Loaded>> = OnceLock::new();
    LOADED.get_or_init(|| {
        // Device creation primes samplers and records native adapter/driver/PIX identity.
        crate::host::host()?;
        let dir=super::blobs::entries_dir()?;
        let samplers=super::samplers::manifest_stamp()?;
        let mut hash=blake3::Hasher::new();hash_part(&mut hash,b"classy-warm-manifest-conservative-v1");
        hash_part(&mut hash,&executable_hash().ok()?);
        hash_part(&mut hash,dir.as_os_str().as_encoded_bytes());
        hash_part(&mut hash,&super::samplers::order());
        hash_part(&mut hash,&module("d3d12.dll"));hash_part(&mut hash,&module("D3D12Core.dll"));
        let mut env:Vec<_>=std::env::vars_os().filter(|(k,_)| k.to_str().is_some_and(|v| v.starts_with("VICTORY_")))
            .filter(|(k,_)| !matches!(k.to_str(),Some("VICTORY_WARM_MANIFEST"|"VICTORY_FAST_HEAP_TABLES"|"VICTORY_RESOURCE_REAPER"|"VICTORY_PIPELINE_WORKERS"))).collect();
        env.sort();for (k,v) in env {hash_part(&mut hash,k.as_encoded_bytes());hash_part(&mut hash,v.as_encoded_bytes());}
        let identity=*hash.finalize().as_bytes();let path=dir.join("classy-warm-manifest-v1.bin");
        let mut bytes=Vec::new();
        if let Ok(file)=File::open(&path) {let _=file.take(MAX_BYTES as u64+1).read_to_end(&mut bytes);}
        let entries=decode(&bytes,&identity).unwrap_or_default();
        tracing::info!(entries=entries.len(),"Classy warm manifest: identity checked; first-use and initialization pipelines still compile normally");
        Some(Loaded {path,identity,samplers,data:Mutex::new(Data {entries,dirty:false})})
    }).as_ref()
}
pub(super) fn expected(key: &str) -> Option<String> {
    let loaded = loaded()?;
    if super::samplers::manifest_stamp() != Some(loaded.samplers) {
        return None;
    }
    let key = hex16(key)?;
    let data = loaded.data.lock().unwrap_or_else(|e| e.into_inner());
    data.entries.get(&key).map(to_hex)
}
pub(super) fn can_skip(warming: bool, listed: bool, on_disk: bool) -> bool {
    warming && listed && on_disk
}
pub(super) fn skipped() {
    SKIPPED.fetch_add(1, Ordering::Relaxed);
}
pub(super) fn note(key: &str, name: &str) {
    let Some(loaded) = loaded() else {
        return;
    };
    if super::samplers::manifest_stamp() != Some(loaded.samplers) {
        return;
    }
    let (Some(key), Some(name)) = (hex16(key), hex16(name)) else {
        return;
    };
    let mut data = loaded.data.lock().unwrap_or_else(|e| e.into_inner());
    if data.entries.len() >= MAX_ENTRIES && !data.entries.contains_key(&key) {
        return;
    }
    if data.entries.insert(key, name) != Some(name) {
        data.dirty = true;
        DIRTY.store(true, Ordering::Release);
    }
}
/// Invoked by the existing single bounded blob writer, with no map lock over I/O.
pub(super) fn flush() {
    let Some(loaded) = loaded() else {
        return;
    };
    if super::samplers::manifest_stamp() != Some(loaded.samplers) {
        return;
    }
    let entries = {
        let mut data = loaded.data.lock().unwrap_or_else(|e| e.into_inner());
        if !data.dirty {
            return;
        }
        data.dirty = false;
        DIRTY.store(false, Ordering::Release);
        data.entries.iter().map(|(&k, &v)| (k, v)).collect()
    };
    let bytes = encode(&loaded.identity, entries);
    let result = std::fs::create_dir_all(loaded.path.parent().unwrap())
        .and_then(|()| write_whole(&loaded.path, &bytes));
    if let Err(error) = result {
        loaded.data.lock().unwrap_or_else(|e| e.into_inner()).dirty = true;
        DIRTY.store(true, Ordering::Release);
        tracing::warn!(%error,"warm manifest not saved");
    } else {
        tracing::info!(
            skipped = SKIPPED.load(Ordering::Relaxed),
            "Classy warm manifest saved"
        );
    }
}
/// The file's entries, if it is a manifest of `identity`.
fn decode(bytes: &[u8], identity: &[u8; IDENTITY]) -> Option<Entries> {
    if bytes.len() > MAX_BYTES
        || bytes.len() < HEADER
        || &bytes[..MAGIC.len()] != MAGIC
        || bytes[MAGIC.len()..HEADER] != identity[..]
    {
        return None;
    }
    let mut entries = Entries::new();
    // `chunks_exact` leaves a torn last record out.
    for record in bytes[HEADER..].chunks_exact(RECORD) {
        let (key, name) = record.split_at(16);
        if let (Ok(key), Ok(name)) = (key.try_into(), name.try_into()) {
            entries.insert(key, name);
        }
    }
    Some(entries)
}

/// The file of `entries` (in sorted order, so that one content is one file).
fn encode(identity: &[u8; IDENTITY], mut entries: Vec<([u8; 16], [u8; 16])>) -> Vec<u8> {
    entries.sort_unstable();
    let mut bytes = Vec::with_capacity(HEADER + entries.len() * RECORD);
    bytes.extend_from_slice(MAGIC);
    bytes.extend_from_slice(identity);
    for (key, name) in entries {
        bytes.extend_from_slice(&key);
        bytes.extend_from_slice(&name);
    }
    bytes
}

/// Writes `bytes` to a temporary name beside `path`, renamed over it when
/// whole: the file under `path` is always a whole one.
fn write_whole(path: &Path, bytes: &[u8]) -> io::Result<()> {
    let tmp = path.with_file_name(format!("warm-manifest-v1.{}.tmp", std::process::id()));
    let written = File::create(&tmp)
        .and_then(|mut file| {
            file.write_all(bytes)?;
            file.sync_data()
        })
        .and_then(|()| std::fs::rename(&tmp, path));
    if written.is_err() {
        let _ = std::fs::remove_file(&tmp);
    }
    written
}

/// 32 lower-case hex digits as 16 bytes; `None` for anything else.
fn hex16(text: &str) -> Option<[u8; 16]> {
    let digits = text.as_bytes();
    if digits.len() != 32 {
        return None;
    }
    let nibble = |c: u8| match c {
        b'0'..=b'9' => Some(c - b'0'),
        b'a'..=b'f' => Some(c - b'a' + 10),
        _ => None,
    };
    let mut bytes = [0u8; 16];
    for (byte, pair) in bytes.iter_mut().zip(digits.chunks_exact(2)) {
        *byte = (nibble(pair[0])? << 4) | nibble(pair[1])?;
    }
    Some(bytes)
}

fn to_hex(bytes: &[u8; 16]) -> String {
    use std::fmt::Write;
    bytes.iter().fold(String::with_capacity(32), |mut text, b| {
        let _ = write!(text, "{b:02x}");
        text
    })
}

fn module(name: &str) -> Vec<u8> {
    use std::os::windows::ffi::OsStringExt;
    use windows_sys::Win32::System::LibraryLoader::{GetModuleFileNameW, GetModuleHandleW};
    const ROOM: usize = 32_768;
    let mut out = name.as_bytes().to_vec();
    let wide: Vec<u16> = name.encode_utf16().chain(Some(0)).collect();
    // SAFETY: a terminated name; no reference is taken.
    let handle = unsafe { GetModuleHandleW(wide.as_ptr()) };
    if handle.is_null() {
        out.extend_from_slice(b": not loaded");
        return out;
    }
    let mut path = vec![0u16; ROOM];
    // SAFETY: a module's handle and a buffer of the length given.
    let length = unsafe { GetModuleFileNameW(handle, path.as_mut_ptr(), ROOM as u32) } as usize;
    // The whole buffer: a path cut short.
    let Some(path) = path
        .get(..length)
        .filter(|p| !p.is_empty() && p.len() < ROOM)
    else {
        out.extend_from_slice(b": no path");
        return out;
    };
    let path = PathBuf::from(OsString::from_wide(path));
    out.extend_from_slice(b": ");
    out.extend_from_slice(path.as_os_str().as_encoded_bytes());
    match std::fs::metadata(&path) {
        Ok(meta) => {
            out.extend_from_slice(&meta.len().to_le_bytes());
            let time = meta
                .modified()
                .ok()
                .and_then(|t| t.duration_since(std::time::UNIX_EPOCH).ok());
            out.extend_from_slice(&time.map_or(0, |t| t.as_nanos()).to_le_bytes());
        }
        Err(e) => out.extend_from_slice(format!(" unreadable {:?}", e.kind()).as_bytes()),
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn wrong_identity_and_torn_headers_are_rejected_torn_records_ignored() {
        let identity = [1; 32];
        let entries = vec![([2; 16], [3; 16]), ([4; 16], [5; 16])];
        let encoded = encode(&identity, entries.clone());
        assert_eq!(decode(&encoded, &identity).unwrap().len(), 2);
        assert!(decode(&encoded, &[9; 32]).is_none());
        for end in 0..HEADER {
            assert!(decode(&encoded[..end], &identity).is_none());
        }
        assert_eq!(
            decode(&encoded[..encoded.len() - 1], &identity)
                .unwrap()
                .len(),
            1
        );
        assert!(decode(&vec![0; MAX_BYTES + 1], &identity).is_none());
    }
    #[test]
    fn records_are_deterministic_and_last_duplicate_wins() {
        let a = encode(&[1; 32], vec![([4; 16], [5; 16]), ([2; 16], [3; 16])]);
        let b = encode(&[1; 32], vec![([2; 16], [3; 16]), ([4; 16], [5; 16])]);
        assert_eq!(a, b);
        let mut duplicate = a.clone();
        duplicate.extend_from_slice(&[2; 16]);
        duplicate.extend_from_slice(&[7; 16]);
        assert_eq!(
            decode(&duplicate, &[1; 32]).unwrap().get(&[2; 16]),
            Some(&[7; 16])
        );
        assert!(hex16("../pipeline").is_none());
        assert!(hex16(&"Z".repeat(32)).is_none());
        assert_eq!(hex16(&to_hex(&[0xab; 16])), Some([0xab; 16]));
    }
    #[test]
    fn missing_blobs_first_use_and_required_initializers_never_skip() {
        for warming in [false, true] {
            for listed in [false, true] {
                for blob in [false, true] {
                    assert_eq!(can_skip(warming, listed, blob), warming && listed && blob);
                }
            }
        }
    }
    #[test]
    fn atomic_replacement_keeps_a_complete_identity_checked_manifest() {
        let temp = tempfile::tempdir().unwrap();
        let path = temp.path().join("manifest.bin");
        for value in [2, 3] {
            write_whole(
                &path,
                &encode(&[1; 32], vec![([value; 16], [value + 1; 16])]),
            )
            .unwrap();
            assert_eq!(
                decode(&std::fs::read(&path).unwrap(), &[1; 32])
                    .unwrap()
                    .len(),
                1
            );
        }
    }
}
