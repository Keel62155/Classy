# LarpCity compatibility development

The runner title finder is reused from Lechefdev/chiev-vi, commit
ca5e0c60e2a2ee3368190346849e3eda0518d105, GPL-3.0-or-later.
Files: src/core/title_finder.cpp and .h. Original ScriptHook VI attribution
and GPL license remain applicable. No game code or binary is imported.

The existing resource bridge, interpreter hook, same-owner validation and
native safety gates are unchanged. SHVI_RUNNER_START=1 explicitly enables
the mods-folder route; SHVI_PROFILE_DIR selects independent writable data.
A process-wide claim prevents two copies from installing hooks.
Runtime executable is not patched. Gameplay compatibility remains unverified.
