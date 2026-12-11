> Historical development evidence from the listed commits. These results do not certify the Classy 2.0.0 trainer compatibility preview.

# Classy 2.0.0 — TrueKeys verification

Base: Classy main ce7b2ef0ef7a676136857c4c5231c013f33772af.
TrueKeys: FiveNine/truekeys v0.2.1, 0ef7fcc46ce3454fa9e2535e34c59faba00e7260.

## Scope
Original MIT TrueKeys controls, contextual glyph resolver and authored icon assets
are compiled with an explicit Classy host adapter. No game DLL is replaced. The
legacy keyboard-to-controller and prompt replacement paths are bypassed.
Controller arbitration and menu hint invalidation preserve physical controller
input. Renderer, shader cache keys and main Cargo.lock are unchanged.

## Verified automatically
- Release runtime, original TrueKeys DLL, native Liquid Glass launcher and
  VIctoryTrainer compile successfully with at most six jobs.
- Launcher --selftest: ALL PASS. Trainer CTest trainer_logic: 1/1 passed.
- Classy input tests: 36 passed, 1 ignored.
- Original/adapted TrueKeys tests: 49 controls and 23 runtime tests passed.
- Supported game boot: DLL adapter starts, all six original glyph hooks install,
  authored GFX loads, and truekeys.ini parses with zero problem lines.
- User confirms keyboard labels are visible.

## Manual issue and correction
The user reported that the startup prompt showed Space but did not respond.
Classy's change-only neutral controller readings can starve the game's pad
writer, from which upstream TrueKeys runs its frame step. Classy now keeps
neutral pad timestamps advancing only while TrueKeys owns input. Read history
remains bounded. A regression test checks progression and the history bound.
This correction requires a fresh game process and manual confirmation.

## Not claimed as verified
The user is performing manual gameplay testing. Walking, aiming, driving,
contextual vehicle entry, full menus, physical-controller switching and
frame-generation combinations still require their confirmation. There is no
matched before/after FPS benchmark or proof of zero performance regression.
Do not publish as gameplay-validated until the startup input issue is retested.

## Packaging
BUILD.cmd builds both workspaces and packages a flat payload ZIP with a
hash-verifying INSTALL.cmd. It restores required shader/trainer directories,
preserves custom TrueKeys bindings and backs up replaced program files.
Source includes MIT/CC0 and other required notices. No user saves/caches or
private GPU SDKs are distributed. Shader warming remains six workers.

## Final packaging checks
Asset policy: 1,754 source files passed. Flat ZIP payload hashes and required
files passed inspection. Extraction and two installs passed, including preservation
of edited TrueKeys bindings and a profile sentinel. Packaged runtime and DLL match
the compiled outputs byte-for-byte. Source export matches the development source
by SHA256. Source and release scans found no checked personal path/credential
markers. This is a best-effort automated scan, not a security certification.
The correction build and launcher self-test passed; manual startup-input
verification remains pending. Existing upstream bundled dependencies contain
large files allowed by the unchanged upstream asset policy.

## Follow-up: Space still unresponsive
User testing rejected the first neutral-reading cadence correction. Logs from
four launches showed initialization but no controls frame-step diagnostics.
The adapter now explicitly calls the original controls tick from both current
and next GameInput reads, supplies the host keyboard snapshot, and disables the
pad-writer tick in this adapter mode. No background input worker calls native
game functions. Native action mappings are not replaced by a second pad mapper.

New checks: Classy input tests 36 passed / 1 ignored; TrueKeys controls 49,
runtime 23 and new host snapshot press/release test 1 passed. The integration
test checks that Space (VK 0x20) reaches both latest-reading and history-walking
callbacks and that neutral-pad history remains bounded. These are automated
checks; fresh in-game verification remains for the user.

## In-game result and final release naming
The user requested Classy 2.0.0.zip; launcher and installer metadata now use 1.0.1.
Space startup acceptance PASSED in an isolated run: menu Mouse1 acceptance was
temporarily disabled, the host held VK_SPACE for one second, TrueKeys logged
DOWN Space / key:Enter / FRONTEND_ACCEPT, and the screen advanced into loading.
Mouse1 defaults were restored automatically. The prior mouse-acceptance test also
advanced into loading. Raw mouse messages reached TrueKeys, with zero read errors;
this does not establish aiming correctness in the world.

The first diagnostic harness incorrectly used old OPHANIM_* override names;
it was corrected to CLASSY_* before the isolated successful Space test. This
harness issue is outside the shipped launcher, which already uses CLASSY_*.
The built-in live-input test API now accepts Space explicitly.

Two world loads hit the physical-memory guard: the final sample had 945 MiB
free physical RAM and approximately 13 GiB commit headroom, with the runtime
using approximately 10.8 GiB private memory. Both tests closed automatically.
No unrelated applications were closed. No further world-load attempts were made.
Walking, aiming, driving, vehicle interaction, physical-controller switching,
DLSS/FG combinations and matched FPS comparison remain UNVERIFIED. This package
must not be described as fully gameplay-validated. Original installs and source
archives remain preserved; no game files, user saves or caches are distributed.
