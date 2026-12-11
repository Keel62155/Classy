# Classy 2.0.0 — release handoff

Status: COMPATIBILITY PREVIEW. No new feature work or graphics tuning in this
packaging session. Versions: Classy 2.0.0, VIctoryTrainer 2.2.0, LarpCity 1.3.0.
All original installations, private profiles, saves and caches are preserved.
Nothing has been pushed or published.

## Source and runtime provenance

The personal Classy development branch retains all prior optimizations and the
Liquid Glass/TrueKeys UI work. The original Classy runtime code is reused from
its existing release checkpoint; only staged Windows version resources and
release build-label defaults change. Source and original binary provenance are
recorded in the source manifest. No renderer optimizations were added here.

LarpCity source is f2d29fea48a920b608c2e750d25ebfe06e0288c2, GPL-3.0-or-later.
The distributed executable is the unmodified official binary, SHA256
486050ec3b81a4688138f298db549116249ffe67e558eeb55b51638903c4115c.
The private working copy remains unchanged (b062b686d7d050ba6ac6aa9e18e66ea327a14cc7d04946e887cde2df8e061d14).
Its non-resource sections match the official executable. Ignition's additional
game-logo/version resources are not distributed. All 243 replacement shader
files match the working installation, including wide-heap variants and binding
sidecars; the corresponding HLSL/build sources are supplied.

VIctoryTrainer retains the existing 2.2.0 feature implementation. Its GPL Chiev
mapped-title finder is pinned at ca5e0c60e2a2ee3368190346849e3eda0518d105.
The original hosted entry and LarpCity mods-folder entry share a process-wide
startup claim. Native tables, settings and plugins are in an independent
profile. The pre-interpreter resource bridge, owner checks and fault quarantine
are unchanged. Trainer mode suppresses the competing VISE xinput bootstrap for
that child only. Ordinary Play retains native Larp input; TrueKeys is used with
the original Classy runtime. Native Larp settings use F10; trainer uses F4.

## Verified before final packaging

MSVC release and all 42 CTests passed after the version-only trainer rebuild.
Classy 2.0.0 release publish, 343 Larp configuration/selftests and original
launcher selftests passed. Trainer installer scratch checks passed, including
backup, idempotence, settings preservation, hash/tamper/traversal refusal,
separate Larp profile and unchanged runtime/options/game sentinel files.

An actual guarded LarpCity startup loaded both trainer plugins, bound 6827
native handlers with zero ID mismatches/out-of-image handlers, and installed the
pre-interpreter resource callback. The trainer reached readiness (279 features,
273 available). This was not a completed interactive gameplay test.

## Still unverified

F4 visual opening under LarpCity, actual vehicle/NPC/object spawning, freecam,
world editing and closed-menu FPS overhead remain unverified. The previous live
run stopped at 1492.3 MiB physical headroom (1536 MiB safety floor), private commit
14904.4 MiB and working set 10405.6 MiB. This was a deliberate guard stop, not a
proven trainer crash/leak. Do not repeat memory-starved runs or claim new FPS,
FG-retention or visual correctness results from menus/loading screens.

Current free RAM during packaging is roughly 14 GiB and fluctuates; this has not
provided the margin of the earlier successful controlled runs. Further gameplay
certification is deferred. Keep the compatibility-preview label.

## Packaging and next action

All compiled archives are flat, with one-click installers restoring runtime
subdirectories. Settings, saves and caches are never part of the distribution;
updates preserve them and back up replaced files. Complete source accompanies
the GPL components. Required notices cover GPL, MIT, CC BY, TrueKeys, VISE,
Z-ROX, NVIDIA, AMD, Microsoft runtime libraries and .NET. No debug DLLs, private
dependencies, game assets or the two unconfirmed optional catalogs are bundled.
The user's existing personal trainer/catalogs are untouched.

Use BUILD-RELEASE.cmd for both-runtime builds with an official LarpCity FULL
archive and Streamline SDK directory. Compiler jobs and shader warming are
limited to six. Source exports contain no Git metadata and are buildable without
it. The final verification report records ZIP checks, dependencies, version
metadata, privacy scans and clean-install/update tests. Leave the latest
separate release launcher open with the game closed. The next development task,
only after packaging, is guarded interactive trainer validation with adequate
RAM, followed by matched trainer-off/closed-menu A/B tests.
