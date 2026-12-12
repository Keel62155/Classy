#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Export an authored-source checkpoint and a flat, installer-backed runtime ZIP.

Requires a clean public-catalog trainer source export and an already-built stage.
Does not copy profiles, game files, caches or optional personal trainer catalogs.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import zipfile


def digest(data):
    return hashlib.sha256(data).hexdigest()


def notice_text(path):
    data = path.read_bytes()
    try:
        return data.decode("utf-8-sig")
    except UnicodeDecodeError:
        # Official Windows SDK notices also ship as Windows-1252. Preserve
        # their wording/characters rather than dropping undecodable bytes.
        return data.decode("cp1252")


def scan(files):
    secret = re.compile(rb"(?:gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{40,}|-----BEGIN (?:RSA |OPENSSH |EC )?PRIVATE KEY-----)")
    home = str(Path.home()).lower()
    markers = [home, home.replace("\\", "/")]
    for name, data in files:
        if secret.search(data):
            raise ValueError("Credential-shaped content needs review: " + name)
        for marker in markers:
            if marker.encode() in data.lower() or marker.encode("utf-16le") in data.lower():
                raise ValueError("Personal build path needs review: " + name)
        if name.lower().endswith((".exe", ".dll", ".asi")):
            for marker in ["c:" + "\\xu\\", "c:" + "/xu/"]:
                if marker.encode() in data.lower() or marker.encode("utf-16le") in data.lower():
                    raise ValueError("Local build path needs review: " + name)


# Development records stay in the private repository; README.md is supplied by the
# project owner. Nothing here is needed to build, run or license the release.
PRIVATE_DOCUMENTS = {
    "README.md", "HANDOFF.md", "LARPCITY-1.3.0-AUDIT.md", "LARPCITY-BENCHMARK-REPORT.md",
    "LARPCITY-GAMEPLAY-CHECKPOINT.md", "LARPCITY-MATCHED-BENCHMARKS.md", "TRUEKEYS-VERIFICATION.md",
    "TRAINER-LARPCITY-COMPATIBILITY.md", "docs/classy-ignition-matched-20261211.json",
    "trainer/VIctoryTrainer-2.2.0/HANDOFF.md", "trainer/VIctoryTrainer-2.2.0/CLASSY-RELEASE-HANDOFF.md",
}


def git_line_endings(name, data):
    """Match .gitattributes, so the hash manifest also holds for a GitHub checkout."""
    if b"\0" in data[:8000]:
        return data
    data = data.replace(b"\r\n", b"\n")
    return data.replace(b"\n", b"\r\n") if name.lower().endswith((".cmd", ".ps1")) else data


def scrub_document(name, data):
    if Path(name).suffix.lower() not in {".md", ".txt", ".cmd"}:
        return data
    try:
        text = data.decode("utf-8")
    except UnicodeDecodeError:
        return data
    text = re.sub(r"(?i)C:[\\/]Users[\\/][^\\/\s`'\"]+", "USER_HOME", text)
    text = re.sub(r"(?i)/mnt/c/Users/[^/\s`'\"]+", "USER_HOME", text)
    text = re.sub(r"(?i)C:[\\/]xu(?:[\\/][A-Za-z0-9_.-]+)+", "LOCAL_CHECKPOINT", text)
    return text.encode("utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--trainer-source", required=True, type=Path)
    parser.add_argument("--stage", required=True, type=Path)
    parser.add_argument("--source-out", required=True, type=Path)
    parser.add_argument("--zip-out", required=True, type=Path)
    parser.add_argument("--source-only", action="store_true", help="Export corresponding source without generating a runtime archive")
    parser.add_argument("--nvidia-sdk", type=Path, help="Existing official Streamline folder; runtime allowlist only")
    parser.add_argument("--launcher-publish", type=Path, help="Already tested native launcher publish directory")
    parser.add_argument("--larp-archive", type=Path, help="Original LarpCity 1.3.0 archive, never an installed/rebranded executable")
    parser.add_argument("--larp-source", type=Path, help="Clean corresponding source pinned to f2d29fea48a9")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    dest = args.source_out.resolve()
    archive = args.zip_out.resolve()
    if dest.exists() or archive.exists():
        raise ValueError("Choose fresh destinations; existing checkpoints are preserved")
    forbidden = {"scenario_catalog.hpp", "world_poi_catalog.hpp"}
    if any(p.name in forbidden for p in args.trainer_source.rglob("*")):
        raise ValueError("Trainer source must be the public-catalog export")
    if (root / ".git").exists():
        commit = subprocess.check_output(["git", "-C", str(root), "rev-parse", "HEAD"], text=True).strip()
        paths = subprocess.check_output(["git", "-C", str(root), "ls-files", "-z"]).decode().split("\0")
    else:
        # The deliverable is deliberately Git-metadata-free and remains buildable.
        manifest = json.loads((root / "CHECKPOINT-SOURCE.json").read_text(encoding="utf-8"))
        commit = manifest["classy_commit"]
        paths = manifest["files"].keys()
    sources = {}
    for name in paths:
        if not name or name.startswith(("trainer/VIctoryTrainer/", "trainer/VIctoryTrainer-2.2.0/", "corresponding-source/")):
            continue
        path = root / name
        sources[name] = scrub_document(name, path.read_bytes())
    for path in args.trainer_source.rglob("*"):
        if not path.is_file():
            continue
        rel = path.relative_to(args.trainer_source)
        if any(part in {".git", "build", "dist", "target", "out", "__pycache__"} for part in rel.parts):
            continue
        if rel.name in {"SOURCE-MANIFEST.json", "BUILD-SOURCE-HASHES.json"} or path.suffix.lower() in {".zip", ".log", ".pyc", ".exe", ".dll", ".pdb", ".asi", ".obj", ".lib"}:
            continue
        name = "trainer/VIctoryTrainer-2.2.0/" + rel.as_posix()
        sources[name] = scrub_document(name, path.read_bytes())
    if bool(args.larp_archive) != bool(args.larp_source):
        raise ValueError("LarpCity binaries require matching corresponding source")
    if args.larp_source:
        donor = args.larp_source.resolve()
        expected = "f2d29fea48a920b608c2e750d25ebfe06e0288c2"
        if (donor / ".git").exists():
            if subprocess.check_output(["git", "-C", str(donor), "rev-parse", "HEAD"], text=True).strip() != expected:
                raise ValueError("Wrong LarpCity corresponding source revision")
            if subprocess.check_output(["git", "-C", str(donor), "status", "--porcelain"], text=True).strip():
                raise ValueError("LarpCity corresponding source must be clean")
            donor_paths = subprocess.check_output(["git", "-C", str(donor), "ls-files", "-z"]).decode().split("\0")
        else:
            manifest = json.loads((root / "CHECKPOINT-SOURCE.json").read_text(encoding="utf-8"))
            if manifest["donor_commit"] != expected:
                raise ValueError("Wrong LarpCity corresponding source revision")
            prefix = "corresponding-source/LarpCity-1.3.0/"
            donor_paths = [name.removeprefix(prefix) for name in manifest["files"] if name.startswith(prefix)]
            for name in donor_paths:
                if digest((donor / name).read_bytes()) != manifest["files"][prefix + name]:
                    raise ValueError("Pinned LarpCity source changed: " + name)
        for name in donor_paths:
            if name:
                sources["corresponding-source/LarpCity-1.3.0/" + name] = (donor / name).read_bytes()
    sources = {name: git_line_endings(name, data) for name, data in sources.items() if name not in PRIVATE_DOCUMENTS}
    scan(sources.items())
    for name, data in sources.items():
        path = dest / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
    provenance = {"classy_commit": commit,
                  "donor_commit": "f2d29fea48a920b608c2e750d25ebfe06e0288c2",
                  "trainer": "2.2.0; universal compatibility preview; public catalogs",
                  "status": "Compatibility Preview; see RELEASE-NOTES.md for validation and limitations",
                  "files": {name: digest(data) for name, data in sorted(sources.items())}}
    (dest / "CHECKPOINT-SOURCE.json").write_text(json.dumps(provenance, indent=2) + "\n", encoding="utf-8", newline="\n")
    if args.source_only:
        print(json.dumps({"source": str(dest), "files": len(sources), "privacy_scan": "passed"}, indent=2))
        return

    stage = args.stage.resolve()
    runtime = {}
    notices = []
    roots = {"Classy.exe", "victory.exe", "play-foxhound.ps1", "get-amd-fsr.ps1", "get-mfg-unlocker.ps1", "get-nvidia-sdks.ps1", "truekeys.dll", "truekeys.ini", "input_icons_truekeys.gfx"}
    for path in stage.rglob("*"):
        if not path.is_file():
            continue
        rel = path.relative_to(stage).as_posix()
        if re.search(r"(?i)(license|notice|credits)", rel):
            notices.append((rel, notice_text(path)))
        elif rel in roots or rel.startswith("shaders/") or rel in {
            "VIctoryTrainer/shvi/shvi_core.dll", "VIctoryTrainer/shvi/plugins/trainer.asi",
            "VIctoryTrainer/shvi/plugins/victory_density.asi", "VIctoryTrainer/shvi/natives/1794606036.json",
            "VIctoryTrainer/shvi/trainer_vehicle_catalog.txt"}:
            runtime[rel] = path.read_bytes()
    # Runtime-only NVIDIA components retain their separate terms. Never copy
    # tools, private DLLs, logs, caches or an arbitrary SDK tree into source.
    if args.nvidia_sdk:
        dlls = {"sl.common.dll", "sl.interposer.dll", "sl.dlss.dll", "sl.dlss_g.dll",
                "sl.pcl.dll", "sl.reflex.dll", "nvngx_dlss.dll", "nvngx_dlssg.dll"}
        sdk = args.nvidia_sdk.resolve()
        for name in dlls:
            runtime["nvidia-sdk/Streamline/bin/x64/" + name] = (sdk / "bin/x64" / name).read_bytes()
        legal = [root / "licenses/NVIDIA-Streamline-v2.14.16.txt", *(sdk / "bin/x64").glob("*.license.txt")]
        if not any(p.name == "nvngx_dlss.license.txt" for p in legal):
            raise ValueError("NVIDIA runtime license is missing")
        for path in legal:
            rel = path.relative_to(sdk).as_posix() if path.is_relative_to(sdk) else path.name
            notices.append(("nvidia-sdk/Streamline/" + rel, notice_text(path)))
    if args.launcher_publish:
        runtime["Classy.exe"] = (args.launcher_publish / "Classy.exe").read_bytes()
    if args.larp_archive:
        # Installed Ignition rewrites PE branding resources. Only the original
        # published executable is distributable here; never copy user profiles.
        with zipfile.ZipFile(args.larp_archive) as upstream:
            core = upstream.read("bin/larp.exe")
            if digest(core) != "486050ec3b81a4688138f298db549116249ffe67e558eeb55b51638903c4115c":
                raise ValueError("Not the original published LarpCity 1.3.0 runtime")
            allowed = {"bin/larp.exe", "bin/D3D12/D3D12Core.dll",
                       "bin/msvcp140.dll", "bin/vcruntime140.dll", "bin/vcruntime140_1.dll",
                       "bin/dlss/nvngx_dlss.dll", "bin/dlss/nvngx_dlssg.dll", "bin/dlss/nvngx_dlssd.dll",
                       "bin/fsr/amd_fidelityfx_loader_dx12.dll", "bin/fsr/amd_fidelityfx_framegeneration_dx12.dll",
                       "bin/fsr/amd_fidelityfx_upscaler_dx12.dll"}
            for entry in upstream.infolist():
                name = entry.filename.replace("\\", "/")
                if name in allowed or name.startswith("bin/shader-replace/") and name.endswith((".dxil", ".views", ".interface")):
                    runtime["runtimes/larpcity/" + name] = upstream.read(entry)
            missing = allowed - {n.removeprefix("runtimes/larpcity/") for n in runtime}
            if missing:
                raise ValueError("Incomplete upstream runtime: " + ", ".join(sorted(missing)))
        runtime["runtimes/larpcity/options.ini"] = b"frame_rate=60\nstream_budget=default\npipeline_workers=6\npipeline_priority=normal\n"
        runtime["runtimes/larpcity/launcher.ini"] = b"console=series-s\ndlss_preset=K\nintro=1\n"
        # This is data for the reused Ignition parser; it is NEVER executed.
        runtime["runtimes/larpcity/bin/launch.ps1"] = b"# SPDX-License-Identifier: GPL-3.0-or-later\n$opt = @{ pipeline_workers = '6'; pipeline_priority = 'normal' }\n$env:LARP_PRELOAD_THREADS = $opt['pipeline_workers']\n$env:LARP_PIPELINE_HOLD_PRIORITY = $opt['pipeline_priority']\n$env:LARP_TRAINER = '1'\n"
        runtime["classy-dual.json"] = b'{"Runtime":"larpcity","LarpRoot":"","LarpEnvOverrides":""}\n'
        runtime["scripts/start-dual-runtime.ps1"] = (root / "scripts/start-dual-runtime.ps1").read_bytes()
        for path in (root / "licenses").glob("*"):
            if path.is_file():
                notices.append(("licenses/" + path.name, notice_text(path)))
        notices.append(("LarpCity/LICENSE", notice_text(args.larp_source / "LICENSE")))
        notices.append(("Runtime provenance", "Classy 2.0.1 Compatibility Preview; VIctoryTrainer 2.2.0. LarpCity 1.3.0, f2d29fea48a920b608c2e750d25ebfe06e0288c2; GPL-3.0-or-later. Unmodified official executable and complete compiled replacement-shader tree, built from the GPL replacement sources included in corresponding-source/LarpCity-1.3.0. Personal Ignition game-logo branding is not redistributed. Ignition nonvisual settings/helpers: MIT, 67b24eca7c5c661798c8427d475b1f6f19f7a753. NVIDIA, AMD and Microsoft runtime components retain their separate terms; no game content or personal profiles included. Native LarpCity input is used. Classy TrueKeys is original-runtime specific; VIctoryTrainer has an isolated LarpCity startup route with interactive gameplay validation pending."))
        # Original Classy's cross-vendor FG backend and Agility SDK are app-local too.
        for name in ("amd_fidelityfx_loader_dx12.dll", "amd_fidelityfx_framegeneration_dx12.dll", "amd_fidelityfx_upscaler_dx12.dll"):
            runtime["amd-sdk/FidelityFX/bin/" + name] = runtime["runtimes/larpcity/bin/fsr/" + name]
        runtime["D3D12/D3D12Core.dll"] = runtime["runtimes/larpcity/bin/D3D12/D3D12Core.dll"]
        for name in ("msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll"):
            runtime[name] = runtime["runtimes/larpcity/bin/" + name]
        runtime["release-manifest.json"] = json.dumps({"Classy":"2.0.1","VIctoryTrainer":"2.2.0","LarpCity":"1.3.0","Status":"Compatibility Preview","ShaderWarmingWorkers":6,"LarpCityExecutableSHA256":digest(core)},indent=2).encode()
    runtime["scripts/start-classy-isolated.ps1"] = (root / "scripts/start-classy-isolated.ps1").read_bytes()
    runtime["PLAY.cmd"] = b'@echo off\r\npowershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\\start-classy-isolated.ps1"\r\n'
    if args.larp_archive:
        runtime["PLAY.cmd"] = b'@echo off\r\npowershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\\start-dual-runtime.ps1"\r\n'
    runtime["LICENSES.txt"] = ("Classy checkpoint: required licenses and attribution\n" + "\n".join("\n========== " + name + " ==========\n" + text for name, text in notices)).encode("utf-8")
    needed = roots | {"VIctoryTrainer/shvi/plugins/trainer.asi", "VIctoryTrainer/shvi/shvi_core.dll"}
    if not needed.issubset(runtime):
        raise ValueError("Incomplete compiled stage: " + ", ".join(sorted(needed - set(runtime))))
    scan(runtime.items())
    layout = []
    flat = {}
    for rel, data in runtime.items():
        payload = rel.replace("/", "__")
        if payload in flat:
            raise ValueError("Flat-name collision: " + payload)
        flat[payload] = data
        layout.append({"Payload": payload, "Target": rel.replace("/", "\\"), "SHA256": digest(data)})
    flat["install-layout.json"] = json.dumps(layout, indent=2).encode("utf-8")
    installer = (root / "scripts/install-classy.ps1").read_text(encoding="utf-8-sig")
    flat["install-classy.ps1"] = installer.encode("utf-8")
    flat["INSTALL.cmd"] = (root / "INSTALL.cmd").read_bytes()
    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED) as output:
        for name, data in sorted(flat.items()):
            output.writestr(name, data)
    with zipfile.ZipFile(archive) as output:
        assert output.testzip() is None
        assert all("/" not in name and "\\" not in name for name in output.namelist())
    result = {"commit": commit, "source_files": len(sources), "flat_payload_files": len(flat),
              "runtime_sha256": digest(runtime["victory.exe"]),
              "archive_sha256": digest(archive.read_bytes()),
              "privacy_scan": "known local paths and credential patterns absent; allowlisted runtime only",
              "nvidia_dependencies": "official runtime allowlist and separate terms included" if args.nvidia_sdk else "existing official download actions retained; not redistributed"}
    archive.with_suffix(".zip.sha256").write_text(result["archive_sha256"] + "  " + archive.name + "\n", encoding="ascii")
    archive.with_suffix(".verification.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
