#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Extract and test installer preservation, backups, hash failure and traversal refusal."""
import argparse, hashlib, json, subprocess, tempfile, zipfile
from pathlib import Path
ap=argparse.ArgumentParser();ap.add_argument("archive",type=Path);a=ap.parse_args()
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest().upper()
with tempfile.TemporaryDirectory(prefix="vt-installer-") as tmp:
 root=Path(tmp);stage=root/"payload";stage.mkdir();profile=root/"profile"
 with zipfile.ZipFile(a.archive) as z:
  assert z.testzip() is None and all("/" not in n and "\\" not in n for n in z.namelist());z.extractall(stage)
 old=profile/"shvi/plugins/trainer.asi";old.parent.mkdir(parents=True);old.write_bytes(b"old trainer")
 sentinels={profile/"shvi/plugins/unrelated.asi":b"other plugin",profile/"shvi/trainer_settings.txt":b"user settings",profile/"saves/slot1":b"save"}
 for p,b in sentinels.items():p.parent.mkdir(parents=True,exist_ok=True);p.write_bytes(b)
 def install(ok):
  r=subprocess.run(["powershell.exe","-NoProfile","-ExecutionPolicy","Bypass","-File",str(stage/"Install-Trainer.ps1"),"-Profile",str(profile)],capture_output=True,text=True)
  assert (r.returncode==0)==ok,r.stdout+r.stderr
 install(True)
 manifest=json.loads((stage/"trainer-install.json").read_text())
 for e in manifest["Files"]:
  if e["Scope"]=="Profile":assert sha(profile/e["Target"])==e["SHA256"]
 for p,b in sentinels.items():assert p.read_bytes()==b
 backups=list((profile/"trainer-backups").rglob("trainer.asi"));assert len(backups)==1 and backups[0].read_bytes()==b"old trainer"
 install(True);assert len(list((profile/"trainer-backups").rglob("trainer.asi")))==1
 payload=stage/"trainer.asi";original=payload.read_bytes();payload.write_bytes(original+b"tampered");install(False);payload.write_bytes(original)
 first=manifest["Files"][0];first["Target"]="../escaped.dll";(stage/"trainer-install.json").write_text(json.dumps(manifest));install(False);assert not (root/"escaped.dll").exists()
 for p,b in sentinels.items():assert p.read_bytes()==b
 print("PASS: flat extraction, payload hashes, replaced-file backup, idempotence, user-data preservation, tamper rejection, traversal rejection")
 # Restore the valid manifest before testing the unchanged Larp runtime route.
 first["Target"]="shvi/shvi_core.dll";(stage/"trainer-install.json").write_text(json.dumps(manifest))
 larp=root/"Larp";(larp/"bin").mkdir(parents=True)
 exe=larp/"bin/larp.exe";exe.write_bytes(b"unchanged runtime sentinel")
 (larp/"options.ini").write_bytes(b"frame_rate=60\npipeline_workers=6\n")
 game=root/"game";game.mkdir();(game/"original").write_bytes(b"do not modify")
 def larp_install(ok):
  r=subprocess.run(["powershell.exe","-NoProfile","-ExecutionPolicy","Bypass","-File",str(stage/"Install-Trainer.ps1"),"-LarpDir",str(larp)],capture_output=True,text=True)
  assert (r.returncode==0)==ok,r.stdout+r.stderr
 larp_install(True)
 assert sha(larp/"bin/mods/shvi_core.dll")==manifest["Files"][0]["SHA256"]
 assert (larp/"VIctoryTrainer/shvi/plugins/trainer.asi").exists()
 assert (larp/"Play LarpCity with Trainer.cmd").exists() and (larp/"Start-VIctoryTrainer.ps1").exists()
 assert not (larp/"bin/mods/trainer.asi").exists()
 assert exe.read_bytes()==b"unchanged runtime sentinel"
 assert (larp/"options.ini").read_bytes()==b"frame_rate=60\npipeline_workers=6\n"
 assert (game/"original").read_bytes()==b"do not modify"
 larp_install(True)
 (larp/"mods").mkdir();(larp/"mods/ViceHook.dll").write_bytes(b"competing loader")
 larp_install(False)
 print("PASS: LarpCity installer, core-only native loader, separate ASIs/profile, standalone launcher, untouched runtime/options/game, duplicate hook rejection")
