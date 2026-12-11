// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace Classy.Launcher;

static class LarpTrainer
{
    // Larp's native mods loader loads only the core. The core owns its ASI
    // directory, so trainer.asi is never loaded directly as a native Larp mod.
    public static void Configure(ProcessStartInfo plan, string profile, bool enabled)
    {
        foreach (string key in new[] { "SHVI_RUNNER_START", "SHVI_PROFILE_DIR", "SHVI_EXPERIMENTAL_VEHICLE", "SHVI_LOAD_DLLS", "LARP_LOAD_DLLS", "DARNER_LOAD_DLLS", "VICTORY_LOAD_DLLS", "VISE_XINPUT_NO_BOOTSTRAP" })
            plan.Environment.Remove(key);
        plan.Environment["SHVI_NO_MODS_START"] = "1";
        if (!enabled) return;
        if (!Logic.IsTrainerProfile(profile)) throw new IOException("VIctoryTrainer 2.2.0 is missing from its dedicated profile.");
        string source = Path.Combine(profile, "shvi", "shvi_core.dll");
        if (!System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(source)).Contains("shvi_runner_abi", StringComparison.Ordinal))
            throw new IOException("Install the matching VIctoryTrainer LarpCity-compatible core first; the older hosted-only core cannot start here.");
        if (plan.Environment.TryGetValue("LARP_NO_MODS", out var noMods) && noMods is "1" or "true" or "on")
            throw new IOException("Remove LARP_NO_MODS from the LarpCity overrides to use VIctoryTrainer.");
        string bin = Path.GetDirectoryName(plan.FileName)!, root = Directory.GetParent(bin)!.FullName;
        string mods = Path.Combine(bin, "mods"), target = Path.Combine(mods, "shvi_core.dll");
        string shared = Path.Combine(plan.Environment.TryGetValue("LOCALAPPDATA", out var local) ? local! : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "larp", "mods");
        foreach (string folder in new[] { Path.Combine(root, "mods"), mods, shared })
        {
            if (!Directory.Exists(folder)) continue;
            foreach (string file in Directory.EnumerateFiles(folder))
            {
                string name = Path.GetFileName(file);
                if (name.Equals("ViceHook.dll", StringComparison.OrdinalIgnoreCase) ||
                    (name.Equals("shvi_core.dll", StringComparison.OrdinalIgnoreCase) && !Path.GetFullPath(file).Equals(target, StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("Another ScriptHook loader exists in " + folder + ". Use a separate runtime/profile to prevent duplicate hooks.");
            }
        }
        Directory.CreateDirectory(mods);
        bool same = File.Exists(target) && SHA256.HashData(File.ReadAllBytes(source)).SequenceEqual(SHA256.HashData(File.ReadAllBytes(target)));
        if (!same)
        {
            if (File.Exists(target)) File.Copy(target, target + ".backup-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"));
            File.Copy(source, target, true);
        }
        plan.Environment.Remove("SHVI_NO_MODS_START");
        plan.Environment["SHVI_RUNNER_START"] = "1";
        plan.Environment["SHVI_PROFILE_DIR"] = Path.GetFullPath(Path.Combine(profile, "shvi"));
        plan.Environment["SHVI_EXPERIMENTAL_VEHICLE"] = "1";
        // The trainer contains its own safe VISE-derived resource bridge.
        // Avoid a second interpreter detour and competing VISE menu/input owner.
        plan.Environment["VISE_XINPUT_NO_BOOTSTRAP"] = "1";
    }
}
