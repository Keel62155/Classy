// SPDX-License-Identifier: GPL-3.0-or-later
// INI semantics, option aliases and preset matching adapted from Ignition
// 67b24eca7c5c661798c8427d475b1f6f19f7a753 (MIT; licenses/Ignition-MIT.txt).
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Classy.Launcher;

/// <summary>Line-preserving INI edits. Unknown sections, keys and comments survive.</summary>
sealed class LarpIni
{
    readonly List<string> lines;
    readonly string newline;
    readonly bool bom;
    public LarpIni(string text)
    {
        bom = text.StartsWith('\ufeff');
        newline = text.Contains("\r\n") ? "\r\n" : "\n";
        lines = text.TrimStart('\ufeff').Replace("\r\n", "\n").Split('\n').ToList();
    }
    public static LarpIni Load(string file) => new(File.Exists(file) ? File.ReadAllText(file) : "");
    static bool Section(string line, out string name)
    {
        var match = Regex.Match(line, @"^\s*\[([^\]]+)\]\s*(?:[;#].*)?$");
        name = match.Success ? match.Groups[1].Value.Trim() : "";
        return match.Success;
    }
    static bool Key(string line, out string key, out string value)
    {
        var match = Regex.Match(line, @"^\s*([^;#=\s][^=]*?)\s*=\s*(.*)$");
        key = match.Success ? match.Groups[1].Value.Trim() : "";
        value = match.Success ? Regex.Split(match.Groups[2].Value, "[;#]", RegexOptions.None)[0].Trim() : "";
        return match.Success;
    }
    public string? Get(string section, string key)
    {
        string current = "";
        string? value = null;
        foreach (string line in lines)
            if (Section(line, out var next)) current = next;
            else if (current.Equals(section, StringComparison.OrdinalIgnoreCase) && Key(line, out var name, out var text) && name.Equals(key, StringComparison.OrdinalIgnoreCase)) value = text;
        return value;
    }
    public Dictionary<string, string> Flat()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines) if (Key(line, out var key, out var value)) result[key] = value;
        return result;
    }
    public void Set(string section, string key, string value)
    {
        if (key.IndexOfAny(['\r', '\n', '=']) >= 0 || value.IndexOfAny(['\r', '\n']) >= 0) throw new ArgumentException("An INI value must be one line.");
        string current = "";
        bool foundSection = section == "", updated = false;
        int insert = lines.Count;
        for (int i = 0; i < lines.Count; i++)
        {
            if (Section(lines[i], out var next))
            {
                if (current.Equals(section, StringComparison.OrdinalIgnoreCase)) insert = i;
                current = next;
                if (current.Equals(section, StringComparison.OrdinalIgnoreCase)) { foundSection = true; insert = lines.Count; }
            }
            else if (current.Equals(section, StringComparison.OrdinalIgnoreCase) && Key(lines[i], out var name, out _) && name.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                var old = Regex.Match(lines[i], @"^(\s*[^=]+?\s*=\s*)(.*?)(\s*[;#].*)?$");
                lines[i] = old.Groups[1].Value + value + old.Groups[3].Value;
                updated = true; // Update duplicates too: a later duplicate must not override the edit.
            }
        }
        if (updated) return;
        if (!foundSection) { lines.Add(""); lines.Add("[" + section + "]"); insert = lines.Count; }
        lines.Insert(insert, key + " = " + value);
    }
    public string Text => (bom ? "\ufeff" : "") + string.Join(newline, lines);
    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temporary = file + ".classy-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, Text, new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(temporary, file, null); else File.Move(temporary, file);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

// The exact-runtime shim for Ignition's non-executing launch-script reader.
sealed class Package(string root)
{
    public string Root { get; } = Path.GetFullPath(root);
    public string Bin => Path.Combine(Root, "bin");
    public string OptionsIni => Path.Combine(Root, "options.ini");
    public string LarpExe => Path.Combine(Bin, "larp.exe");
    public static Dictionary<string, string> ReadIni(string file) => LarpIni.Load(file).Flat();
}

sealed class LarpProfile
{
    LarpIni? settings;
    DateTime checkedAt, fileStamp;
    LarpIni Settings()
    {
        if (settings is not null && DateTime.UtcNow - checkedAt < TimeSpan.FromMilliseconds(100)) return settings;
        checkedAt = DateTime.UtcNow;
        var stamp = File.GetLastWriteTimeUtc(SettingsFile);
        if (settings is null || stamp != fileStamp) { settings = LarpIni.Load(SettingsFile); fileStamp = stamp; }
        return settings;
    }
    public string Root { get; }
    public Package Package { get; }
    public string SettingsFile => Path.Combine(Root, "data", "7952987A", "settings.ini");
    public string OptionsFile => Path.Combine(Root, "options.ini");
    public string LauncherFile => Path.Combine(Root, "launcher.ini");
    public string ControlsFile => Path.Combine(Root, "controls.ini");
    public static readonly string[] Presets = ["default", "low", "medium", "high", "ultra"];
    public static readonly string[] FrameRates = ["30", "40", "50", "60", "75", "90", "120", "144", "165", "240", "1000"];
    // Ignition's table omits these two runtime settings: language is elsewhere
    // in Ignition, and its launch frame-rate environment overrides this row.
    // Exact choices from larp-game/settings.rs at the pinned f2d29fea revision.
    public static readonly LarpSettings.Option[] AllTitleOptions = LarpSettings.Options.Concat(new[] {
        new LarpSettings.Option("picture", "language", "picture", "Language", ["en", "de", "fr", "pl", "tr", "zh-CN", "zh-TW", "es", "pt-BR", "ru", "it"]),
        new LarpSettings.Option("picture", "frame_rate", "picture", "Frame-rate cap (title setting)", ["30", "40", "60"])
    }).ToArray();
    public LarpProfile(string root) { Root = Path.GetFullPath(root); Package = new(Root); }
    public string Read(string file, string section, string key, string fallback = "default") => LarpIni.Load(file).Get(section, key) ?? fallback;
    public string Get(LarpSettings.Option option)
    {
        var ini = Settings();
        return ini.Get(option.Section, option.Key) ?? (LarpSettings.OldKeys.TryGetValue(option.Key, out var old) ? ini.Get(option.Section, old) : null) ?? "default";
    }
    static string StoredKey(LarpIni ini, LarpSettings.Option option) => ini.Get(option.Section, option.Key) is null && LarpSettings.OldKeys.TryGetValue(option.Key, out var old) && ini.Get(option.Section, old) is not null ? old : option.Key;
    public void Set(LarpSettings.Option option, string value)
    {
        if (value != "default" && !option.Values.Contains(value)) throw new ArgumentException("Unsupported value for " + option.Key);
        var ini = Settings(); ini.Set(option.Section, StoredKey(ini, option), value); ini.Save(SettingsFile); fileStamp = File.GetLastWriteTimeUtc(SettingsFile);
    }
    public void SetFile(string file, string section, string key, string value)
    { var ini = LarpIni.Load(file); ini.Set(section, key, value); ini.Save(file); }
    public string Preset => Presets.FirstOrDefault(p => LarpSettings.Options.All(o => LarpSettings.PresetValue(p, o) is not string want || Get(o).Equals(want, StringComparison.OrdinalIgnoreCase))) ?? "custom";
    public void ApplyPreset(string preset)
    {
        if (!Presets.Contains(preset)) throw new ArgumentException("Unknown Ignition preset.");
        var ini = LarpIni.Load(SettingsFile);
        foreach (var option in LarpSettings.Options)
            if (LarpSettings.PresetValue(preset, option) is string value) ini.Set(option.Section, StoredKey(ini, option), value);
        ini.Save(SettingsFile);
        settings = ini; fileStamp = File.GetLastWriteTimeUtc(SettingsFile);
    }
    public static Dictionary<string, string> Overrides(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in text.Replace("\r", "").Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith(';')) continue;
            int equal = trimmed.IndexOf('=');
            if (equal < 1) throw new ArgumentException("Use LARP_NAME=value, one per line.");
            string key = trimmed[..equal].Trim();
            if (!Regex.IsMatch(key, "^LARP_[A-Z0-9_]+$") || key is "LARP_DATA_DIR" or "LARP_CACHE_DIR" or "LARP_HOME" or "LARP_CONFIG") throw new ArgumentException("Only runtime LARP_* overrides are allowed; profile/cache paths stay app-managed.");
            result[key] = trimmed[(equal + 1)..].Trim();
        }
        return result;
    }
    public ProcessStartInfo Plan(string overrides = "")
    {
        string dir = File.ReadAllLines(Path.Combine(Root, "game-dir.txt")).FirstOrDefault()?.Trim().TrimStart('\ufeff') ?? "";
        string title = Path.Combine(dir, "game_scarlett_master.exe");
        if (!File.Exists(title)) throw new IOException("The imported game-dir.txt does not point to the game executable.");
        var launcher = Package.ReadIni(LauncherFile);
        var options = Package.ReadIni(OptionsFile);
        string Pick(Dictionary<string, string> d, string key, string fallback) => d.TryGetValue(key, out var value) ? value : fallback;
        string frameRate = Pick(options, "frame_rate", "60");
        string budget = Pick(options, "stream_budget", "default");
        if (!FrameRates.Contains(frameRate)) throw new ArgumentException("frame_rate must match an Ignition frame-rate selection.");
        if (budget != "default" && (!int.TryParse(budget, out int mb) || mb is < 500 or > 9999999)) throw new ArgumentException("Ignition stream budget range is 500–9999999 MB, or default.");
        var psi = new ProcessStartInfo(Package.LarpExe) { WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (string key in psi.Environment.Keys.ToArray()) if (key.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase)) psi.Environment.Remove(key);
        psi.ArgumentList.Add("run"); psi.ArgumentList.Add(title); psi.ArgumentList.Add("--execute");
        if (Pick(launcher, "console", "series-x") == "series-s") { psi.ArgumentList.Add("--console"); psi.ArgumentList.Add("series-s"); }
        if (budget != "default") { psi.ArgumentList.Add("--stream-budget"); psi.ArgumentList.Add(budget); }
        psi.ArgumentList.Add("--");
        bool intro = Pick(launcher, "intro", "0") == "1";
        if (!intro) psi.ArgumentList.Add("-skipToIIS");
        void Put(string k, string v) => psi.Environment[k] = v;
        Put("LARP_CACHE_DIR", Path.Combine(Root, "cache")); Put("LARP_DATA_DIR", Path.Combine(Root, "data"));
        Put("LARP_FRAME_RATE", frameRate); Put("LARP_DLSS_PATH", Path.Combine(Package.Bin, "dlss")); Put("LARP_FSR_PATH", Path.Combine(Package.Bin, "fsr"));
        Put("LARP_SKIP_INTRO", intro ? "0" : "1"); Put("LARP_SKIP_BINK", "0");
        // Do not inherit a development shell's RUST_LOG=warn and silently
        // lose the runtime's normal performance/crash context. User LARP_*
        // overrides still apply last.
        Put("LARP_LOG", "info");
        foreach (var pair in InputEnvironment(launcher)) Put(pair.Key, pair.Value);
        if (Pick(launcher, "no_mods", "0") == "1") Put("LARP_NO_MODS", "1");
        string model = Pick(launcher, "dlss_preset", "default");
        if (Regex.IsMatch(model, "^[JKLMjklm]$")) Put("LARP_DLSS_PRESET", model.ToUpperInvariant());
        if (Pick(launcher, "fsr_auto_exposure", "default") == "off") Put("LARP_FSR_AUTO_EXPOSURE", "0");
        if (File.Exists(ControlsFile)) Put("LARP_CONTROLS_INI", ControlsFile);
        if (Pick(launcher, "smooth_shaders", "0") == "1") Put("LARP_PIPELINE_WAIT_MS", "8");
        if (Pick(launcher, "owned_addons", "") is string owned && owned.Length > 0) Put("LARP_OWNED", owned);
        ForkLaunch.Apply(Package, psi); // Reuse Ignition's interpreter; never execute launch.ps1.
        foreach (var pair in Overrides(overrides)) Put(pair.Key, pair.Value);
        return psi;
    }
    // Ignition ControlsWindow.Environment, MIT, same defaults and mappings.
    public static Dictionary<string, string> InputEnvironment(Dictionary<string, string> ini)
    {
        string M(string key, string fallback) => ini.TryGetValue(key, out string? value) && value.Length > 0 ? value.ToLowerInvariant() : fallback;
        var env = new Dictionary<string, string>();
        string mode = M("controls_mode", "auto"), prompts = M("prompts", "auto");
        if (mode != "auto") env["LARP_CONTROLS"] = mode;
        if (prompts != "auto") env["LARP_PROMPTS"] = prompts;
        if (M("mouse_camera", "direct") == "stick") env["LARP_MOUSE_CAMERA"] = "stick";
        if (M("ds_triggers", "1") == "0") env["LARP_DS_TRIGGERS"] = "0";
        string strength = M("ds_trigger_strength", "strong");
        if (strength is "medium" or "weak") env["LARP_DS_TRIGGER_STRENGTH"] = strength;
        if (M("ds_haptics", "1") == "0") env["LARP_DS_HAPTICS"] = "0";
        if (M("ds_lightbar", "") is string light && light.Length > 0) env["LARP_DS_LIGHTBAR"] = light;
        return env;
    }
}
