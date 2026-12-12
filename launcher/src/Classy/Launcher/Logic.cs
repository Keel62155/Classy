// The launcher's own logic (settings rows, Cfg, Hw, Logic, Str, SelfTest), kept unchanged from the launcher Classy
// replaces (see CREDITS.md), so Classy reads and writes the same launcher.json format and builds the same
// play-foxhound.ps1 command line. The only change: .NET Framework's JavaScriptSerializer is replaced by
// System.Text.Json (Json below), same file format. GPL-3.0-or-later (LICENSE, CREDITS.md). Runtime setting
// descriptions are ported from victory-gpu's Whiplash-derived F1 menu (see CREDITS.md).
#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Classy.Launcher;

/// <summary>JavaScriptSerializer's DeserializeObject/Serialize for launcher.json: a flat object of strings, numbers and booleans.</summary>
static class Json
{
    public static Dictionary<string, object> Read(string text)
    {
        using var doc = JsonDocument.Parse(text);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
        var d = new Dictionary<string, object>();
        foreach (var p in doc.RootElement.EnumerateObject())
            d[p.Name] = p.Value.ValueKind switch
            {
                JsonValueKind.String => p.Value.GetString(),
                JsonValueKind.Number => p.Value.TryGetInt32(out var i) ? i : p.Value.TryGetInt64(out var l) ? l : (object)p.Value.GetDecimal(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                _ => p.Value.GetRawText(),
            };
        return d;
    }
    static readonly JsonSerializerOptions options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static string Write(Dictionary<string, object> d) => JsonSerializer.Serialize(d, options);
}

// ---------------------------------------------------------------- pure logic
class Preset { public string Name, Console, Res, Desc, Fps; public Preset(string n, string c, string r, string d, string f) { Name = n; Console = c; Res = r; Desc = d; Fps = f; } }
class Root { public string Path; public int Depth; public Root(string p, int d) { Path = p; Depth = d; } }
class SysLine { public string Level, Key, Arg; public SysLine(string l, string k, string a) { Level = l; Key = k; Arg = a; } }
class Stats { public double Avg, Low, Minutes; }
class AutoResult { public string Preset, Key; public AutoResult(string p, string k) { Preset = p; Key = k; } }

class RuntimeSetting
{
    public readonly string Group, Key, Label, Help;
    public readonly string[] Options;
    public RuntimeSetting(string group, string key, string label, string help, params string[] options)
    { Group = group; Key = key; Label = label; Help = help; Options = options; }

    // Ported from the settings descriptions in victory-gpu's Whiplash-derived F1 menu. See CREDITS.md.
    public static readonly RuntimeSetting[] Rows = {
        new RuntimeSetting("Graphics", "VICTORY_DLSS_PRESET", "DLSS model preset", "Which DLSS model preset is used. Default lets the installed DLSS version choose.", "Chosen by DLSS", "", "K", "k", "J", "j", "M", "m", "L", "l"),
        new RuntimeSetting("Lighting and effects", "VICTORY_RT_RESOLVE", "Real bounce light (best picture, slower)", "The game's own bounced light: lit walls and floors in shade. Costs about a quarter of the frame rate today.", "Off", "", "On", "1"),
        new RuntimeSetting("Lighting and effects", "VICTORY_AMBIENT", "Ambient light fallback", "An approximate ambient term. The number is its intensity.", "On (0.8)", "0.8", "Brighter (1.0)", "1", "Dimmer (0.5)", "0.5", "Off", ""),
        new RuntimeSetting("Lighting and effects", "VICTORY_AMBIENT_SPECULAR", "Reflection fallback", "Approximate specular reflections.", "On", "1", "Off", ""),
        new RuntimeSetting("Lighting and effects", "VICTORY_AMBIENT_AIR", "Fog brightness clamp", "Clamps how bright volumetric fog gets with the ambient fallback.", "1.5", "1.5", "1", "1", "2", "2", "None", ""),
        new RuntimeSetting("Lighting and effects", "VICTORY_BVH_BUILDER", "Ray tracing: full BVH (experimental)", "Builds the game's full ray-tracing acceleration structure (BVH). A few frames a second for now.", "Off", "", "On", "1"),
        new RuntimeSetting("Lighting and effects", "VICTORY_WATER_LIGHT", "Water lighting quality", "Reduced skips two tiled volume-light passes on 32-lane GPUs. Water surfaces and reflections still render. Full is the default for every preset.", "Full", "", "Reduced", "0"),
        new RuntimeSetting("Lighting and effects", "VICTORY_PROBE_NEUTRAL", "Neutral probe light", "A neutral light for the screen probes where the game's own has none.", "On", "0.3", "Off", ""),
        new RuntimeSetting("Lighting and effects", "VICTORY_LEAVE_OUT", "Heat haze and decal defrag", "Two compute passes that are expensive for now. The profile default skips heat haze only. Decal defrag (CS_DefragHeap_ComputeRelocations) only compacts the decal heap; skipping it was measured at 5.6 to 11.85 ms a frame on other machines, not yet on this build. Applies on the next launch.", "Skip both (fastest)", "02384a60fda6f2d0,731a39171b568298", "Skip heat haze only", "731a39171b568298", "Skip decal defrag only", "02384a60fda6f2d0", "Run both (slowest)", ""),
        new RuntimeSetting("Lighting and effects", "VICTORY_SKIP_SHADOWS", "Skip shadows", "Leaves the sun's and lights' shadow maps out: the scene is not drawn again for them. No shadows.", "Off", "", "On", "1"),
        new RuntimeSetting("Lighting and effects", "VICTORY_SKIP_VEGETATION", "Skip foliage and trees", "Leaves foliage, bush and tree draws out.", "Off", "", "On", "1"),
        new RuntimeSetting("Lighting and effects", "VICTORY_SKIP_DISTANT", "Skip distant detail", "Leaves distant super-LOD, impostor and LOD-light draws out.", "Off", "", "On", "1"),
        new RuntimeSetting("Lighting and effects", "VICTORY_SKIP_REFLECTIONS", "Skip planar reflections", "Leaves mirror draw passes out. Water reflections use a separate path.", "Off", "", "On", "1"),
        new RuntimeSetting("Lighting and effects", "VICTORY_SKIP_PARTICLES", "Skip particles", "Leaves GPU and weather particles out.", "Off", "", "On", "1"),
        new RuntimeSetting("Lighting and effects", "VICTORY_SKIP_DECALS", "Skip decals", "Leaves decal draws out.", "Off", "", "On", "1"),
        new RuntimeSetting("Lighting and effects", "VICTORY_SKIP_VOLUMETRICS", "Skip volumetric light and fog", "Leaves atmospheric fog passes out. Water transmission remains active.", "Off", "", "On", "1"),
        new RuntimeSetting("Level of detail", "VICTORY_LOD_SCALE", "World detail distance", "How far detailed world models are drawn (the game's lodScale; 1.0 is 1,000 m). Lower: fewer draws, more pop-in. Patched only on the known retail executable 1.0.2.1, never on another build.", "Game's own (1,000 m)", "", "60% (620 m)", "0.6", "35% (383 m)", "0.35", "25% (288 m)", "0.25"),
        new RuntimeSetting("Level of detail", "VICTORY_SMALL_CULL", "Small-object culling", "Culls small objects sooner the higher it is (the game's smallCullThreshold, 1.0). Patched only on the known retail executable 1.0.2.1.", "Game's own (1.0)", "", "2.5", "2.5", "3.5", "3.5", "5", "5"),
        new RuntimeSetting("Level of detail", "VICTORY_VEHICLE_LOD_BIAS", "Vehicle LOD bias (engine)", "Lower vehicle models the higher it is (the game's vehicleLodBias, 0). Works without ScriptHook. Patched only on the known retail executable 1.0.2.1.", "Game's own (0)", "", "0.5", "0.5", "1.5", "1.5", "2.5", "2.5"),
        new RuntimeSetting("World density and draw distance", "VICTORY_SCRIPTHOOK", "ScriptHook VI", "Starts a ScriptHook VI you built yourself (VICTORY_SCRIPTHOOK_DIR; story mode only). Not part of Classy. Without it the rows below do nothing; the game runs as usual.", "Off", "", "On", "1"),
        new RuntimeSetting("World density and draw distance", "VICTORY_WORLD_PED_DENSITY", "Pedestrian density", "People on foot the game spawns. Fewer: less CPU work. Needs ScriptHook VI and its density plugin.", "Game default", "", "75%", "0.75", "50%", "0.5", "25%", "0.25", "None", "0"),
        new RuntimeSetting("World density and draw distance", "VICTORY_WORLD_TRAFFIC_DENSITY", "Traffic density", "Moving cars the game spawns. Needs ScriptHook VI and its density plugin.", "Game default", "", "75%", "0.75", "50%", "0.5", "25%", "0.25", "None", "0"),
        new RuntimeSetting("World density and draw distance", "VICTORY_WORLD_PARKED_DENSITY", "Parked car density", "Parked cars the game spawns. Needs ScriptHook VI and its density plugin.", "Game default", "", "75%", "0.75", "50%", "0.5", "25%", "0.25", "None", "0"),
        new RuntimeSetting("World density and draw distance", "VICTORY_WORLD_PED_DISTANCE", "People draw distance", "How far people are drawn (not the player or mission characters). Needs ScriptHook VI and its plugin.", "Game default", "", "300 m", "300", "200 m", "200", "120 m", "120", "60 m", "60"),
        new RuntimeSetting("World density and draw distance", "VICTORY_WORLD_VEHICLE_DISTANCE", "Vehicle draw distance", "How far vehicles are drawn (not the player's or mission vehicles). Needs ScriptHook VI and its plugin.", "Game default", "", "300 m", "300", "200 m", "200", "120 m", "120", "60 m", "60"),
        new RuntimeSetting("World density and draw distance", "VICTORY_WORLD_VEHICLE_LOD", "Vehicle detail", "Lower-detail vehicle models sooner. Needs ScriptHook VI and its density plugin.", "The game's own", "", "75%", "0.75", "50%", "0.5", "25%", "0.25"),
        new RuntimeSetting("Performance", "VICTORY_FPS_LINE", "FPS counter", "The FPS counter in the top-left corner.", "On", "1", "Off", "0"),
        new RuntimeSetting("Performance", "VICTORY_WIDE_CHUNK", "Memory refresh batching", "Groups small buffer refresh checks to reduce CPU scheduling overhead. Applies on the next launch.", "One range", "1", "Eight ranges (experimental)", "8"),
        new RuntimeSetting("Performance", "VICTORY_PANEL", "Show overlay at startup", "F3 toggles the overlay during play when Overlay Mode is Compact or Detailed.", "Off", "0", "On", "1"),
        new RuntimeSetting("Advanced settings", "VICTORY_MOUSE_CAPTURE", "Lock cursor to window", "Confines the mouse cursor to the game window.", "Off", "", "On", "1"),
        new RuntimeSetting("Advanced settings", "VICTORY_MNK", "Mouse and keyboard", "Plays with mouse and keyboard; a controller still works.", "Off", "", "On", "1"),
        new RuntimeSetting("Advanced settings", "VICTORY_IME_ENGLISH", "Force English keyboard layout", "Types with the English layout whatever the Windows input language is.", "Off", "", "On", "1"),
        new RuntimeSetting("Advanced settings", "VICTORY_EARLY_DEPTH", "Early depth test (early-Z)", "Lets the GPU reject hidden pixels before shading them. Faster.", "On", "1", "Off", ""),
        new RuntimeSetting("Advanced settings", "VICTORY_WC_NO_BACK", "Skip large GPU readbacks", "Keeps large buffers on the GPU instead of copying them back to system memory. Faster.", "On", "1", "Off", ""),
        new RuntimeSetting("Advanced settings", "VICTORY_SOFT_VIEWS", "Soft views (no hitch at cuts)", "Avoids a short hitch when a cutscene changes scene.", "On", "copies", "Off", ""),
        new RuntimeSetting("Advanced settings", "VICTORY_TEXTURE_NO_WAIT", "Async texture uploads", "The game carries on while a texture uploads; it may pop in a moment late.", "On", "1", "Off", ""),
        new RuntimeSetting("Advanced settings", "VICTORY_TEXTURE_STAGE_MS", "Texture streaming time", "How long each pass that uploads streamed textures may run. Less: steadier frames, textures a little later. Adaptive follows the frame rate (textures arrive soonest, frames less even). 250 ms: textures arrive late.", "16 ms, 8 a frame", "16", "Adaptive", "auto", "8 ms", "8", "32 ms", "32", "64 ms", "64", "250 ms (legacy)", "250"),
        new RuntimeSetting("Advanced settings", "VICTORY_RELAY", "Command relay", "How draw commands are handed to the GPU. 2 is fastest. Off turns frame generation off: it needs the relay.", "Off", "0", "1", "1", "2", "2"),
        new RuntimeSetting("Advanced settings", "VICTORY_CARD_STEPS", "GPU-side copies", "Moves small memory copies from the CPU to the GPU. 2 is fastest.", "Off", "0", "1", "1", "2", "2"),
        new RuntimeSetting("Advanced settings", "VICTORY_INDIRECT_BATCH", "Draw call batching", "Batches indirect dispatch argument clamps, reducing repeated GPU work.", "Off", "0", "1", "1", "2", "2"),
        new RuntimeSetting("Advanced settings", "VICTORY_CARD_BUFFERS_MIN_KB", "Compare on the card from", "Minimum buffer size eligible for a GPU-resident mirrored copy.", "64 KB", "64", "1024 KB", "1024"),
        new RuntimeSetting("Advanced settings", "VICTORY_THIN", "Thin command lists", "The game's command-list calls only write down their arguments; VIctory's threads translate them. If characters' heads are missing, turn it off, with async submission on: both off turns frame generation off.", "On", "1", "Off", ""),
        new RuntimeSetting("Advanced settings", "VICTORY_JOIN_PARTS", "Join submission parts", "Prepares up to this many parts of the game's submissions together. 1 prepares each on its own.", "8", "8", "1 (Off)", ""),
        new RuntimeSetting("Advanced settings", "VICTORY_ASYNC_SUBMIT", "Async submission", "Submissions are prepared on a thread of VIctory's own. Thin command lists turn it on themselves; with them off, frame generation needs it: turning both off turns frame generation off.", "Off", "", "On", "1"),
        new RuntimeSetting("GPU profile and memory compares", "VICTORY_VENDOR", "GPU maker profile", "Which maker's defaults apply. Auto detects the card the game runs on. NVIDIA turns lazy compares and narrow waits on unless set below; AMD and Intel leave them off.", "Auto (detect)", "auto", "NVIDIA", "nvidia", "AMD", "amd", "Intel", "intel"),
        new RuntimeSetting("GPU profile and memory compares", "VICTORY_VENDOR_PROFILE", "Use the maker's defaults", "Off: no maker defaults are filled in. Settings chosen here or in the environment editor always win over them.", "On", "1", "Off", "0"),
        new RuntimeSetting("GPU profile and memory compares", "VICTORY_LAZY_COMPARE_MB", "Lazy GPU compares (64 MB copies)", "Big GPU copies (the 174 MB constants heap) are compared only where written lately, before a CPU send and in a sweep, instead of every piece every submission. NVIDIA default. Upstream measured a loss on an RX 9060 XT. A piece written for the first time is found up to a sweep late.", "On", "64", "Off", "0"),
        new RuntimeSetting("GPU profile and memory compares", "VICTORY_LAZY_NARROW", "Narrow waits (needs lazy compares)", "Submission steps wait only for the big copies' pieces written lately. NVIDIA default. Does nothing without lazy compares. A piece written for the first time may be read stale by those steps until the sweep finds it.", "On", "1", "Off", "0"),
        new RuntimeSetting("GPU profile and memory compares", "VICTORY_LAZY_GUARD", "Lazy compare send guard", "Pieces both sent by the CPU and written by shaders are always compared, so a CPU send cannot lose their shader writes again. On by default; Off matches upstream exactly.", "On", "1", "Off", "0"),
        new RuntimeSetting("Memory management", "VICTORY_PIPELINE_BLOBS", "Disk pipeline cache (experimental)", "Keeps compiled driver pipelines in separate checksummed files. Preserves the old library and translated shader cache. Off uses the original library. Enable before testing pipeline reclamation.", "Off", "0", "On", "1"),
        new RuntimeSetting("Memory management", "VICTORY_PIPELINE_RECLAIM", "Release unrequested pipelines (experimental)", "Requires disk pipeline cache. Releases prewarmed graphics pipelines that no draw has requested, then reloads them on demand. Compute and scene-initialization pipelines remain resident. May change first-use latency; benchmark before keeping enabled.", "Off", "0", "On", "1"),
        new RuntimeSetting("Memory management", "VICTORY_PLACED_FILLS", "Constants after placed copies", "Fills constant buffers after the placed copies that feed them.", "Off", "", "On", "1"),
        new RuntimeSetting("Memory management", "VICTORY_PORT_CONSTANTS", "Constants heap in place", "Keeps the game's constants heap where it is.", "Off", "", "On", "1"),
        new RuntimeSetting("Memory management", "VICTORY_TEXTURE_DROP_LEVELS", "Texture mip reduction", "Drops the highest-resolution mip levels where supported.", "Off", "0", "One level", "1", "Two levels", "2"),
        new RuntimeSetting("Memory management", "VICTORY_SLOT_EVICT", "Reclaim unused texture slots", "Allows old eligible textures to be evicted when VRAM approaches budget.", "On", "1", "Off", "0"),
        new RuntimeSetting("Memory management", "VICTORY_TEXTURE_ROOM_PERCENT", "Texture budget", "Percent of the reported video memory budget available to texture mirroring.", "70%", "70", "80%", "80", "85%", "85", "90%", "90", "95%", "95"),
        new RuntimeSetting("Memory management", "VICTORY_SAMPLED_EVICT", "Sampled texture eviction (experimental)", "Enable sampled marks separately before trying it. The previous benchmark showed late textures.", "Off", "0", "On", "1"),
    };
}

class Cfg
{
    public string Runtime = "classy", LarpRoot = "", LarpEnvOverrides = "";
    public bool LaunchWithVise;
    public string ViseDir = "";
    public string Exe = "", Preset = "Performance", Console = "", Res = "", FrameGen = "off", Lang = "en", Prompts = "auto", Display = "borderless";
    public string EnvOverrides = "", Output = "", Internal = "", Dlss = "";
    public string GraphicsOverrides = "";
    public string ZroxExe = "";      // kept so an older launcher still finds it; no button uses it now
    public string TrainerDir = "";   // VIctoryTrainer profile: <dir>\shvi\shvi_core.dll and shvi\plugins\trainer.asi
    public string OverlaySize = "75", OverlayMode = "detailed";
    public bool MigratedSettings;
    public int FgMultiplier = 2;
    public int MfgMultiplier = 6;
    public int Fps = 1000, GameFps = 30;
    public bool Preload, NoDlss, FrameGenSet, MfgMenu, SkipIntro;

    public static string Path
    {
        get { return System.IO.Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", "Classy\\settings.json"); }
    }

    /// <summary>The older launcher's profile: copied once to <see cref="Path"/> when Classy has none yet (never changed).</summary>
    public static string LegacyPath
    {
        get { return System.IO.Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", "Ophanim\\launcher.json"); }
    }

    /// <summary>First start: carries the older launcher's settings over by copying its file (the original stays as it is).</summary>
    public static void Migrate(string file, string legacy)
    {
        try
        {
            if (File.Exists(file) || !File.Exists(legacy)) return;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            File.Copy(legacy, file, false);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Reads the old PowerShell launcher's json too; a missing or broken file gives the defaults
    // (a broken one is kept as launcher.json.bad), a bad field its own default only.
    public static Cfg Load(string file)
    {
        var c = new Cfg();
        try
        {
            var d = Json.Read(File.ReadAllText(file, Encoding.UTF8));
            if (d == null) return c;
            Func<string, string, string> S = (k, def) => { try { return d.ContainsKey(k) && d[k] != null ? Convert.ToString(d[k], CultureInfo.InvariantCulture) : def; } catch { return def; } };
            Func<string, int, int> I = (k, def) => { try { return d.ContainsKey(k) && d[k] != null ? Convert.ToInt32(d[k], CultureInfo.InvariantCulture) : def; } catch { return def; } };
            Func<string, bool> B = k => { try { return d.ContainsKey(k) && d[k] != null && Convert.ToBoolean(d[k], CultureInfo.InvariantCulture); } catch { return false; } };
            c.EnvOverrides = S("EnvOverrides", "");
            c.Runtime = S("Runtime", "classy") == "larpcity" ? "larpcity" : "classy";
            c.LarpRoot = S("LarpRoot", "");
            c.LarpEnvOverrides = S("LarpEnvOverrides", "");
            c.LaunchWithVise = B("LaunchWithVise");
            c.ViseDir = S("ViseDir", "");
            c.SkipIntro = B("SkipIntro");
            c.GraphicsOverrides = S("GraphicsOverrides", "");
            c.ZroxExe = S("ZroxExe", "");
            c.TrainerDir = S("TrainerDir", "");
            c.OverlaySize = S("OverlaySize", "75");
            c.OverlayMode = S("OverlayMode", "detailed");
            if (!new[] { "50", "75", "100", "125" }.Contains(c.OverlaySize)) c.OverlaySize = "75";
            if (!new[] { "compact", "detailed", "disabled" }.Contains(c.OverlayMode)) c.OverlayMode = "detailed";
            c.MigratedSettings = B("MigratedSettings");
            c.Output = S("Output", "");
            c.Internal = S("Internal", "");
            c.Dlss = S("Dlss", "");
            if (!Logic.Outputs.Contains(c.Output)) c.Output = "";
            if (!Logic.Scenes.Contains(c.Internal)) c.Internal = "";
            if (!Logic.DlssModes.Contains(c.Dlss)) c.Dlss = "";
            c.FgMultiplier = Math.Min(6, Math.Max(2, I("FgMultiplier", 2)));
            c.MfgMultiplier = Math.Min(6, Math.Max(2, I("MfgMultiplier", 6)));
            c.MfgMenu = B("MfgMenu");
            c.Exe = S("Exe", ""); c.Preset = S("Preset", "Performance"); c.Console = S("Console", ""); c.Res = S("Res", "");
            c.FrameGenSet = d.ContainsKey("FrameGen") && d["FrameGen"] != null;
            c.FrameGen = S("FrameGen", "off"); c.Fps = I("Fps", 1000); c.GameFps = I("GameFps", 30);
            c.Preload = B("Preload"); c.NoDlss = B("NoDlss"); c.Lang = S("Lang", "en") == "pl" ? "pl" : "en";
            if (c.Fps < 1 || c.Fps > 1000) c.Fps = 1000;
            if (c.GameFps != 30 && c.GameFps != 60 && c.GameFps != 0) c.GameFps = 30;
            if (Logic.PresetByName(c.Preset) == null) c.Preset = "Performance";
            if (!Logic.Consoles.Contains(c.Console) || !Logic.ResValid(c.Console, c.Res)) { c.Console = ""; c.Res = ""; }
            if (!new[] { "off", "fsr", "dlss", "auto", "dlss-mfg" }.Contains(c.FrameGen)) c.FrameGen = "off";
            c.Prompts = S("Prompts", "auto"); if (!Logic.PromptModes.Contains(c.Prompts)) c.Prompts = "auto";
            c.Display = S("Display", "borderless"); if (!Logic.DisplayModes.Contains(c.Display)) c.Display = "borderless";
        }
        catch
        {
            // Kept before the next Save writes the defaults over it (a missing file has nothing to keep).
            try { if (File.Exists(file)) File.Copy(file, file + ".bad", true); } catch { }
            return new Cfg();
        }
        return c;
    }

    public bool Save(string file)
    {
        string pending = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
            var d = new Dictionary<string, object> {
                { "Runtime", Runtime }, { "LarpRoot", LarpRoot }, { "LarpEnvOverrides", LarpEnvOverrides },
                { "LaunchWithVise", LaunchWithVise }, { "ViseDir", ViseDir },
                { "Exe", Exe }, { "Preset", Preset }, { "Console", Console }, { "Res", Res }, { "Fps", Fps }, { "FrameGen", FrameGen },
                { "Preload", Preload }, { "GameFps", GameFps }, { "NoDlss", NoDlss }, { "Lang", Lang }, { "Prompts", Prompts }, { "Display", Display }, { "EnvOverrides", EnvOverrides },
                { "Output", Output }, { "Internal", Internal }, { "Dlss", Dlss }, { "FgMultiplier", FgMultiplier }, { "MfgMultiplier", MfgMultiplier },
                { "GraphicsOverrides", GraphicsOverrides }, { "MigratedSettings", MigratedSettings }, { "MfgMenu", MfgMenu },
                { "ZroxExe", ZroxExe }, { "TrainerDir", TrainerDir }, { "SkipIntro", SkipIntro },
                { "OverlaySize", OverlaySize }, { "OverlayMode", OverlayMode } };
            File.WriteAllText(pending, Json.Write(d), new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(pending, file, null); else File.Move(pending, file);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        finally { try { File.Delete(pending); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    public string LaunchSettings()
    {
        var values = Logic.ReadSettings(GraphicsOverrides.Split('\n'));
        values["VICTORY_PANEL_SIZE"] = OverlaySize;
        values["VICTORY_PANEL_MODE"] = OverlayMode;
        return Logic.SettingText(values);
    }

    // The console/output actually used: settings saved before they existed fall back to the preset.
    public string EffConsole { get { return Console != "" ? Console : Logic.PresetByName(Preset).Console; } }
    public string EffRes { get { return Console != "" ? Res : Logic.PresetByName(Preset).Res; } }
}

class Hw
{
    public string Gpu = "unknown", Cpu = "unknown", Driver = "unknown";
    public double VramGB; public int RamGB, FreeGB; public int? Hwsch; public bool? ReBar;
    public bool IsAmd { get { return Regex.IsMatch(Gpu, "Radeon|AMD"); } }

    public static Hw Gather()
    {
        var h = new Hw();
        try
        {
            var all = new List<string[]>();
            using (var s = new ManagementObjectSearcher("SELECT Name,AdapterRAM,DriverVersion FROM Win32_VideoController"))
                foreach (ManagementObject o in s.Get()) all.Add(new[] { Convert.ToString(o["Name"]), Convert.ToString(o["AdapterRAM"]), Convert.ToString(o["DriverVersion"]) });
            var g = all.FirstOrDefault(x => Regex.IsMatch(x[0], "NVIDIA|Radeon|Arc")) ?? all.FirstOrDefault();
            if (g != null)
            {
                h.Gpu = g[0]; h.Driver = g[2];
                double bytes = 0;
                try
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                        foreach (var n in k.GetSubKeyNames())
                            using (var sk = k.OpenSubKey(n))
                            {
                                if (sk == null || !string.Equals(Convert.ToString(sk.GetValue("DriverDesc")), g[0], StringComparison.OrdinalIgnoreCase)) continue;
                                object v = sk.GetValue("HardwareInformation.qwMemorySize");
                                double b = v is byte[] ? BitConverter.ToInt64((byte[])v, 0) : v == null ? 0 : Convert.ToDouble(v);
                                bytes = Math.Max(bytes, b);
                            }
                }
                catch { }
                if (bytes == 0) { double.TryParse(g[1], out bytes); } // AdapterRAM is 32-bit: caps at 4 GB
                h.VramGB = Math.Round(bytes / (1024.0 * 1024 * 1024), 1);
            }
        }
        catch { }
        try { using (var s = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor")) foreach (ManagementObject o in s.Get()) { h.Cpu = Convert.ToString(o["Name"]).Trim(); break; } } catch { }
        try { using (var s = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem")) foreach (ManagementObject o in s.Get()) { h.RamGB = (int)Math.Round(Convert.ToDouble(o["TotalPhysicalMemory"]) / (1024.0 * 1024 * 1024)); break; } } catch { }
        try { object v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", null); if (v != null) h.Hwsch = Convert.ToInt32(v); } catch { }
        try { h.FreeGB = (int)Math.Round(new DriveInfo(Environment.GetEnvironmentVariable("LOCALAPPDATA").Substring(0, 1)).AvailableFreeSpace / (1024.0 * 1024 * 1024)); } catch { }
        // shortcut: only nvidia-smi reports the BAR size; other cards stay unknown.
        if (h.Gpu.Contains("NVIDIA"))
            try
            {
                var p = Process.Start(new ProcessStartInfo("nvidia-smi", "-q -d MEMORY") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
                string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000);
                var m = Regex.Match(o, @"BAR1 Memory Usage\s+Total\s+:\s+(\d+) MiB");
                if (m.Success) h.ReBar = int.Parse(m.Groups[1].Value) > 256;
            }
            catch { }
        return h;
    }
}

static class Logic
{
    // A VIctoryTrainer profile as Install Trainer.cmd lays it out, or null.
    public static bool IsTrainerProfile(string dir)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, "shvi", "shvi_core.dll")) &&
                   File.Exists(Path.Combine(dir, "shvi", "plugins", "trainer.asi"));
        }
        catch (ArgumentException) { return false; }
    }
    // Where the trainer ships with the launcher: <folder of Classy.exe>\VIctoryTrainer.
    public static string BundledTrainerDir(string appDir)
    {
        return string.IsNullOrEmpty(appDir) ? null : Path.Combine(appDir, "VIctoryTrainer");
    }
    // A VICTORY_SCRIPTHOOK_DIR override (a deliberate choice), then the trainer bundled with the launcher,
    // then the last profile used, then the installer's default (%LOCALAPPDATA%\VIctoryTrainer). Never asks.
    public static string FindTrainerProfile(string chosen, string overrides, string bundled, string localAppData)
    {
        foreach (var line in (overrides ?? "").Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None))
        {
            int eq = line.IndexOf('=');
            if (eq > 0 && line.Substring(0, eq).Trim().Equals("VICTORY_SCRIPTHOOK_DIR", StringComparison.OrdinalIgnoreCase))
            {
                var dir = line.Substring(eq + 1).Trim();
                if (IsTrainerProfile(dir)) return dir;
            }
        }
        if (IsTrainerProfile(bundled)) return bundled;
        if (IsTrainerProfile(chosen)) return chosen;
        var fallback = string.IsNullOrEmpty(localAppData) ? null : Path.Combine(localAppData, "VIctoryTrainer");
        return IsTrainerProfile(fallback) ? fallback : null;
    }

    public static readonly Preset[] Presets = {
        new Preset("Performance", "Series S", "", "preset_perf_d", "preset_perf_f"),
        new Preset("Balanced", "Series X", "1080to1440", "preset_bal_d", "preset_bal_f"),
        new Preset("Quality", "Series X", "4k", "preset_qual_d", "preset_qual_f") };
    public static readonly string[] Consoles = { "Series S", "Series X" };
    public static readonly string[] FgModes = { "off", "fsr", "dlss", "auto" };
    public static readonly string[] Outputs = { "", "1280x720", "1664x936", "1920x1080", "2560x1440", "3840x2160" };
    public static readonly string[] Scenes = { "", "1920x1080", "1600x900", "1280x720", "960x540", "640x360" };
    public static readonly string[] DlssModes = { "", "off", "quality", "balanced", "performance", "ultraperformance", "dlaa" };

    public static string OutputSize(Cfg c)
    {
        if (c.Output != "") return c.Output;
        return c.EffConsole == "Series S" ? "1920x1080" : c.EffRes == "4k" ? "3840x2160" : "2560x1440";
    }

    public static string DisplayError(Cfg c)
    {
        string output = OutputSize(c);
        int width = int.Parse(output.Split('x')[0], CultureInfo.InvariantCulture);
        if (c.EffConsole == "Series S" && width > 1920) return "Use a 1080p or smaller output for Series S.";
        if (c.Internal != "" && int.Parse(c.Internal.Split('x')[0], CultureInfo.InvariantCulture) > width)
            return "Choose an internal resolution that fits inside the output resolution.";
        return "";
    }

    public static int MaxFg(string gpu, string type)
    {
        if (type == "dlss-mfg") return Regex.IsMatch(gpu, @"\bRTX\s*40\d\d\b", RegexOptions.IgnoreCase) ? 6 : 0;
        if (type == "fsr") return 2;
        if (Regex.IsMatch(gpu, @"\bRTX\s*50\d\d\b", RegexOptions.IgnoreCase)) return 6;
        if (type == "dlss" && !Regex.IsMatch(gpu, @"\bRTX\s*40\d\d\b", RegexOptions.IgnoreCase)) return 0;
        return 2;
    }

    public static Dictionary<string, string> ReadSettings(IEnumerable<string> lines)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var m = Regex.Match(line, @"^\s*(VICTORY_[A-Z0-9_]+)\s*=(.*)$");
            if (m.Success) values[m.Groups[1].Value] = m.Groups[2].Value.Trim();
        }
        return values;
    }

    public static string SettingText(Dictionary<string, string> values)
    {
        return string.Join("\n", values.OrderBy(x => x.Key).Select(x => x.Key + "=" + x.Value));
    }

    public static void Migrate(Cfg c, Dictionary<string, string> legacy)
    {
        if (c.MigratedSettings) return;
        string value;
        if (legacy.TryGetValue("VICTORY_MENU_CONSOLE", out value) && (value == "series-s" || value == "series-x"))
        {
            c.Console = value == "series-s" ? "Series S" : "Series X";
            c.Res = ResModes(c.Console)[0].Value;
        }
        if (legacy.TryGetValue("VICTORY_MENU_RES", out value) && ResValid(c.EffConsole, value))
        {
            c.Console = c.EffConsole;
            c.Res = value;
        }
        if (legacy.TryGetValue("VICTORY_MENU_DLSS", out value) && DlssModes.Contains(value)) c.Dlss = value;
        if (c.EffConsole == "Series S" && c.Dlss != "off" && legacy.TryGetValue("VICTORY_MENU_S_RES", out value))
        {
            if (value == "1080") c.Internal = "1920x1080";
            if (value == "720") c.Internal = "1280x720";
            if (value == "540") c.Internal = "960x540";
            if (value == "360") c.Internal = "640x360";
        }
        int number;
        if (legacy.TryGetValue("VICTORY_MENU_FPS", out value) && int.TryParse(value, out number) && number >= 1 && number <= 1000) c.Fps = number;
        if (legacy.TryGetValue("VICTORY_MENU_FRAMEGEN", out value) && int.TryParse(value, out number) && number >= 0 && number <= 6)
        {
            c.FrameGenSet = true;
            c.FgMultiplier = Math.Max(2, number);
            c.FrameGen = number == 0 ? "off" : legacy.TryGetValue("VICTORY_MENU_FG_TYPE", out value) && FgModes.Contains(value) ? value : "auto";
        }
        if (legacy.TryGetValue("VICTORY_FULLSCREEN", out value)) c.Display = value == "stretch" ? "stretch" : value == "1" ? "borderless" : "window";
        // Older profiles used these raw switches because the launcher could not express
        // standalone NVIDIA FG. Migrate that exact combination to the three controls.
        var lines = Regex.Split(c.EnvOverrides, "\r\n|\n|\r");
        var overrides = ReadSettings(lines);
        string sr, dlssFg, fsrFg, multiplier;
        if (overrides.TryGetValue("VICTORY_DLSS", out sr) && sr == "0" &&
            overrides.TryGetValue("VICTORY_FRAMEGEN", out dlssFg) && dlssFg == "1" &&
            overrides.TryGetValue("VICTORY_FSR_FRAMEGEN", out fsrFg) && fsrFg == "0" &&
            overrides.TryGetValue("VICTORY_FRAMEGEN_X", out multiplier) && multiplier == "2" &&
            !overrides.ContainsKey("VICTORY_DLSS_MODE"))
        {
            c.Dlss = "off"; c.FrameGen = "dlss"; c.FrameGenSet = true; c.FgMultiplier = 2;
            var migrated = new Regex(@"^\s*VICTORY_(DLSS|FRAMEGEN|FSR_FRAMEGEN|FRAMEGEN_X)\s*=", RegexOptions.IgnoreCase);
            c.EnvOverrides = string.Join(Environment.NewLine, lines.Where(line => !migrated.IsMatch(line)));
        }
        c.MigratedSettings = true;
    }

    public static readonly int[] Caps = { 1000, 30, 60, 90, 120, 144 };
    public static readonly string[] PromptModes = { "auto", "kbm", "pad" };
    public static readonly string[] DisplayModes = { "window", "borderless", "stretch" };

    [DllImport("xinput1_4.dll")] static extern int XInputGetState(int slot, byte[] state);
    // Whether a controller is in any XInput slot now; false when XInput is missing.
    public static bool PadConnected()
    {
        try { var st = new byte[16]; for (int i = 0; i < 4; i++) if (XInputGetState(i, st) == 0) return true; }
        catch { }
        return false;
    }

    public static Preset PresetByName(string n) { return Presets.FirstOrDefault(p => p.Name == n); }

    // Output choices per console as play-foxhound.ps1 supports them: Series S is fixed (720p inside, 1080p out). Label is a string-table key.
    public static List<KeyValuePair<string, string>> ResModes(string con)
    {
        var l = new List<KeyValuePair<string, string>>();
        if (con == "Series S") l.Add(new KeyValuePair<string, string>("res_s", ""));
        else { l.Add(new KeyValuePair<string, string>("res_x1440in", "1080to1440")); l.Add(new KeyValuePair<string, string>("res_x1440", "1440")); l.Add(new KeyValuePair<string, string>("res_x4k", "4k")); }
        return l;
    }
    public static bool ResValid(string con, string res) { return ResModes(con).Any(k => k.Value == res); }

    static string Q(string s) { return "\"" + s + "\""; }

    // The powershell.exe argument line that runs play-foxhound.ps1.
    // The launcher passes the editor as process data, never as PowerShell code.
    public static int InvalidOverrideLine(string text)
    {
        var lines = Regex.Split(text, "\r\n|\n|\r");
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
            var m = Regex.Match(line, @"^(VICTORY_[A-Z0-9_]+)\s*=.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!m.Success || line.IndexOf('\0') >= 0) return i + 1;
            string key = m.Groups[1].Value.ToUpperInvariant();
            if (key.StartsWith("VICTORY_MENU_", StringComparison.Ordinal)
                || new[] { "VICTORY_HOME", "VICTORY_CONFIG", "VICTORY_GAME_DIR", "VICTORY_CACHE_DIR", "VICTORY_DATA_DIR" }.Contains(key))
                return i + 1;
        }
        return 0;
    }

    public static string BuildArgs(Cfg c, string play)
    {
        var a = new List<string> { "-NoProfile", "-ExecutionPolicy", "Bypass", "-NoExit", "-File", Q(play), "-Exe", Q(c.Exe) };
        if (c.EffConsole == "Series S") a.Add("-SeriesS"); else { a.Add("-Res"); a.Add(c.EffRes); }
        a.Add("-Fps"); a.Add(c.Fps.ToString());
        if (c.Output != "" || c.Internal != "") { a.Add("-Output"); a.Add(OutputSize(c)); }
        if (c.Internal != "") { a.Add("-Internal"); a.Add(c.Internal); }
        string dlss = c.NoDlss ? "off" : c.Dlss;
        if (dlss != "") { a.Add("-Dlss"); a.Add(dlss); }
        if (c.FrameGen == "dlss-mfg")
        {
            a.Add("-FrameGen -FgType dlss -FrameGenX");
            a.Add(c.MfgMultiplier.ToString(CultureInfo.InvariantCulture));
            a.Add("-ExperimentalMfg");
            if (c.MfgMenu) a.Add("-MfgMenu");
        }
        else if (c.FrameGen != "off" && c.FrameGen != "")
        {
            if (c.FgMultiplier != 2) { a.Add("-FrameGenX"); a.Add(c.FgMultiplier.ToString(CultureInfo.InvariantCulture)); }
            a.Add("-FrameGen"); a.Add("-FgType"); a.Add(c.FrameGen);
        }
        if (c.GameFps != 30) { a.Add("-GameFps"); a.Add(c.GameFps.ToString()); }
        if (c.Preload) a.Add("-Preload");
        if (c.Prompts != "auto") { a.Add("-Prompts"); a.Add(c.Prompts); }
        if (c.Display != "borderless") { a.Add("-Display"); a.Add(c.Display); }
        if (c.SkipIntro) a.Add("-SkipIntro");
        return string.Join(" ", a);
    }

    // Under 8 GB or an old GPU -> Performance; 16 GB+ on a high-end GPU -> Balanced. Quality is never picked.
    public static AutoResult AutoPreset(double vramGB, string gpu)
    {
        var o = RegexOptions.IgnoreCase;
        bool old = Regex.IsMatch(gpu, @"GTX|RTX 20|RTX 30[0-5]0|RX [456]\d\d\d?\b|Vega|UHD|Iris", o);
        bool high = Regex.IsMatch(gpu, @"RTX (40[789]0|50[789]0)|RX (7[89]\d0|9070)", o);
        if (vramGB < 8 || old) return new AutoResult("Performance", "auto_old");
        if (vramGB >= 16 && high) return new AutoResult("Balanced", "auto_high");
        return new AutoResult("Performance", "auto_def");
    }

    // FSR 3 is the default frame generation on AMD when the saved settings have no choice yet.
    public static string DefaultFg(bool saved, string current, string gpu)
    {
        return !saved && Regex.IsMatch(gpu ?? "", "Radeon|AMD") ? "fsr" : current;
    }

    public static List<SysLine> SysLines(int ramGB, int? hwsch, bool? rebar, string driver, int freeGB)
    {
        var l = new List<SysLine>();
        l.Add(ramGB >= 32 ? new SysLine("OK", "sys_ram_ok", ramGB.ToString()) : new SysLine("WARN", "sys_ram_warn", ramGB.ToString()));
        l.Add(hwsch == 2 ? new SysLine("OK", "sys_hags_on", null) : hwsch == null ? new SysLine("INFO", "sys_hags_def", null) : new SysLine("WARN", "sys_hags_off", null));
        l.Add(rebar == true ? new SysLine("OK", "sys_bar_on", null) : rebar == false ? new SysLine("WARN", "sys_bar_off", null) : new SysLine("INFO", "sys_bar_unk", null));
        l.Add(new SysLine("INFO", "sys_driver", driver));
        l.Add(freeGB >= 20 ? new SysLine("OK", "sys_disk_ok", freeGB.ToString()) : new SysLine("WARN", "sys_disk_warn", freeGB.ToString()));
        return l;
    }

    // The host prints "<n> fps, <n> ms/frame" every 5 s. 1% low = the slowest 1% of those readings (coarse). Null when there are none.
    public static Stats SessionStats(IEnumerable<string> lines)
    {
        var v = new List<double>();
        foreach (var s in lines) { var m = Regex.Match(s, @"(\d+(?:\.\d+)?) fps, [\d.]+ ms/frame"); if (m.Success) v.Add(double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)); }
        if (v.Count == 0) return null;
        v.Sort();
        double low = v[Math.Min(v.Count - 1, (int)Math.Floor(v.Count * 0.01))];
        return new Stats { Avg = Math.Round(v.Average(), 1), Low = Math.Round(low, 1), Minutes = Math.Round(v.Count * 5 / 60.0, 1) };
    }

    // For the report: the profile folder as ~ and the Windows user name out of any other path.
    public static string Scrub(string text, string profile, string user)
    {
        if (!string.IsNullOrEmpty(profile))
            text = Regex.Replace(text, Regex.Escape(profile.TrimEnd('\\')).Replace(@"\\", @"[\\/]+") + @"\b", "~", RegexOptions.IgnoreCase);
        if (!string.IsNullOrEmpty(user))
            text = Regex.Replace(text, @"(Users[\\/]+)" + Regex.Escape(user) + @"\b", "$1<user>", RegexOptions.IgnoreCase);
        return text;
    }

    static readonly string[] Skip = { "Windows", "Program Files", "Program Files (x86)", "ProgramData", "AppData", "$Recycle.Bin", "System Volume Information", "node_modules", ".git", "target" };
    public static bool SkipDir(string p)
    {
        string n = System.IO.Path.GetFileName(p.TrimEnd('\\', '/'));
        return Skip.Any(s => string.Equals(s, n, StringComparison.OrdinalIgnoreCase));
    }
    public static List<Root> SearchRoots(string profile, IEnumerable<string> drives)
    {
        var r = new List<Root>(); var names = new[] { "Desktop", "Downloads", "Documents" };
        foreach (var n in names) r.Add(new Root(System.IO.Path.Combine(profile, n), 4));
        foreach (var n in names) r.Add(new Root(System.IO.Path.Combine(profile, "OneDrive", n), 4));
        r.Add(new Root(profile, 4));
        foreach (var d in drives) foreach (var n in new[] { "XboxGames", "Games" }) r.Add(new Root(System.IO.Path.Combine(d, n), 5));
        foreach (var d in drives) r.Add(new Root(d, 3));
        return r;
    }
    // Breadth-first per root; stops at the first hit or after limitSec.
    public static string FindGame(IEnumerable<Root> roots, double limitSec)
    {
        var sw = Stopwatch.StartNew();
        foreach (var r in roots)
        {
            var q = new Queue<KeyValuePair<string, int>>(); q.Enqueue(new KeyValuePair<string, int>(r.Path, 0));
            while (q.Count > 0)
            {
                if (sw.Elapsed.TotalSeconds > limitSec) return null;
                var it = q.Dequeue();
                string hit = System.IO.Path.Combine(it.Key, "game_scarlett_master.exe");
                if (File.Exists(hit)) return hit;
                if (it.Value >= r.Depth) continue;
                try
                {
                    foreach (var s in Directory.EnumerateDirectories(it.Key))
                    {
                        if (SkipDir(s)) continue;
                        if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0) continue;
                        q.Enqueue(new KeyValuePair<string, int>(s, it.Value + 1));
                    }
                }
                catch { }
            }
        }
        return null;
    }
}

// ---------------------------------------------------------------- strings (pl, en)
static class Str
{
    public static string Lang = "en";
    static readonly Dictionary<string, string[]> T = new Dictionary<string, string[]> {
        { "env_title", new[] { "Zmienne środowiskowe", "Environment overrides" } },
        { "env_hint", new[] { "Wpisz po jednej zmiennej VICTORY_NAZWA=wartość w wierszu. Zmiany obowiązują przy następnym uruchomieniu.", "Enter one VICTORY_NAME=value per line. Overrides apply on the next launch." } },
        { "env_invalid", new[] { "Sprawdź wiersz {0}. Ścieżki aplikacji i ustawienia menu są zarezerwowane.", "Check line {0}. App paths and internal menu settings are reserved." } },
        { "nav_gfx", new[] { "Grafika", "Graphics" } }, { "nav_perf", new[] { "Wydajność", "Performance" } }, { "nav_sys", new[] { "System", "System" } },
        { "preset", new[] { "Preset", "Preset" } }, { "auto_btn", new[] { "Auto: dobierz do mojego PC", "Auto: pick for my PC" } },
        { "preset_perf", new[] { "Szybki", "Fast" } }, { "preset_bal", new[] { "Zrównoważony", "Balanced" } }, { "preset_qual", new[] { "Jakość", "Quality" } },
        { "preset_perf_d", new[] { "Series S: 720p w grze, 1080p na wyjściu. Najszybciej, obraz bardziej miękki.", "Series S: 720p inside, 1080p out. Fastest, softer picture." } },
        { "preset_perf_f", new[] { "ok. 25-26 kl./s, z FSR 3 ok. 48", "about 25-26 fps, with FSR 3 about 48" } },
        { "preset_bal_d", new[] { "Series X: 1080p w grze, 1440p na wyjściu.", "Series X: 1080p inside, 1440p out." } },
        { "preset_bal_f", new[] { "ok. 20 kl./s", "about 20 fps" } },
        { "preset_qual_d", new[] { "Series X: 4K, najostrzej.", "Series X: 4K, sharpest." } },
        { "preset_qual_f", new[] { "ok. 15 kl./s", "about 15 fps" } },
        { "preset_note", new[] { "Liczby kl./s zmierzone na RX 9060 XT.", "Frame rates measured on an RX 9060 XT." } },
        { "auto_old", new[] { "Starsza lub mniejsza karta: Series S to bezpieczny wybór.", "Older or smaller card: Series S is the safe choice." } },
        { "auto_high", new[] { "Dużo pamięci i szybka karta: Series X z 1080p w grze.", "Plenty of memory and a fast card: Series X at 1080p inside." } },
        { "auto_def", new[] { "Dla tej karty domyślnie Szybki; Zrównoważony jest ostrzejszy, ale wolniejszy.", "Fast is the default for this card; Balanced is sharper but slower." } },
        { "console", new[] { "Tryb konsoli", "Console mode" } }, { "output", new[] { "Wyjście", "Output" } },
        { "res_s", new[] { "1080p (stałe)", "1080p (fixed)" } }, { "res_x1440in", new[] { "1440p (1080p w grze)", "1440p (1080p inside)" } },
        { "res_x1440", new[] { "1440p natywne", "1440p native" } }, { "res_x4k", new[] { "4K", "4K" } },
        { "fg", new[] { "Generowanie klatek", "Frame generation" } },
        { "fg_off", new[] { "Wyłączone", "Off" } }, { "fg_fsr", new[] { "FSR 3 (AMD)", "FSR 3 (AMD)" } }, { "fg_fsr_rec", new[] { "FSR 3 (AMD, zalecane)", "FSR 3 (AMD, recommended)" } },
        { "fg_dlss", new[] { "DLSS (NVIDIA)", "DLSS (NVIDIA)" } }, { "fg_auto", new[] { "Auto", "Auto" } },
        { "fg_hint_amd", new[] { "Zalecane na AMD: FSR 3 (ok. 48 kl./s na Series S). Alternatywa: AMD Fluid Motion Frames 2 w sterowniku Adrenalin.", "Recommended on AMD: FSR 3 (about 48 fps on Series S). Alternative: AMD Fluid Motion Frames 2 in the Adrenalin driver." } },
        { "fg_hint", new[] { "Dodaje płynność, nie zmniejsza opóźnienia. Może nie ruszyć na każdej karcie.", "Adds smoothness, not responsiveness. May not start on every card." } },
        { "cap", new[] { "Limit klatek", "Frame cap" } }, { "cap_none", new[] { "Bez limitu", "Unlimited" } },
        { "cap_hint", new[] { "Górna granica klatek na sekundę wyświetlanych przez Classy.", "Upper limit of frames per second that Classy presents." } },
        { "glimit", new[] { "Limit gry", "Game limit" } }, { "gl_30", new[] { "30 (oryginał)", "30 (original)" } }, { "gl_60", new[] { "60", "60" } }, { "gl_0", new[] { "Bez limitu", "No limit" } },
        { "glimit_hint", new[] { "Tempo logiki gry; 30 to oryginalne zachowanie.", "Speed of the game logic; 30 is the original." } },
        { "display", new[] { "Tryb wyświetlania", "Display mode" } }, { "dm_window", new[] { "Okno", "Window" } },
        { "dm_borderless", new[] { "Pełny ekran (bez ramki)", "Fullscreen (borderless)" } }, { "dm_stretch", new[] { "Pełny ekran (rozciągnięty)", "Fullscreen (stretched)" } },
        { "prompts", new[] { "Podpowiedzi przycisków", "Button prompts" } }, { "pr_auto", new[] { "Auto", "Auto" } },
        { "pr_kbm", new[] { "Klawiatura i mysz", "Keyboard & mouse" } }, { "pr_pad", new[] { "Kontroler", "Controller" } },
        { "prompts_hint", new[] { "Jakie klawisze gra pokazuje w podpowiedziach. Auto: urządzenie, którego używasz.", "Which keys the game shows in its prompts. Auto: the device you use." } },
        { "pad_yes", new[] { "Kontroler podłączony.", "Controller connected." } }, { "pad_no", new[] { "Brak kontrolera.", "No controller connected." } },
        { "preload", new[] { "Przygotuj WSZYSTKIE shadery przed startem", "Prepare ALL shaders first" } },
        { "preload_hint", new[] { "Bardzo wolne: ok. 11 godzin na RX 9060 XT. Zwykle niepotrzebne.", "Very slow: about 11 h on an RX 9060 XT. Usually not needed." } },
        { "skipintro", new[] { "Pomiń filmy na starcie", "Skip intro movies" } },
        { "skipintro_hint", new[] { "Loga i film otwierający. Tło menu i przerywniki w grze nadal działają.", "Logos and the opening video. Menu backgrounds and in-game cutscenes still play." } },
        { "fsr_title", new[] { "Pliki AMD FSR", "AMD FSR files" } },
        { "fsr_ok", new[] { "Upscaler AMD: zainstalowany (FSR 4 na kartach RDNA 4).", "AMD upscaler: present (FSR 4 on RDNA 4 cards)." } },
        { "fsr_no", new[] { "Upscaler AMD: niezainstalowany (opcjonalny, ok. 30 MB z GitHuba AMD).", "AMD upscaler: not installed (optional, about 30 MB from AMD's GitHub)." } },
        { "fsr_btn", new[] { "Pobierz pliki AMD FSR", "Get AMD FSR files" } },
        { "dlss_title", new[] { "Pliki NVIDIA DLSS", "NVIDIA DLSS files" } },
        { "dlss_ok", new[] { "NVIDIA Streamline i DLSS: zainstalowane (DLSS i generowanie klatek na kartach RTX).", "NVIDIA Streamline and DLSS: present (DLSS and frame generation on RTX cards)." } },
        { "dlss_no", new[] { "NVIDIA Streamline i DLSS: niezainstalowane (opcjonalne, ok. 70 MB z GitHuba NVIDII).", "NVIDIA Streamline and DLSS: not installed (optional, about 70 MB from NVIDIA's GitHub)." } },
        { "dlss_btn", new[] { "Pobierz pliki NVIDIA DLSS", "Get NVIDIA DLSS files" } },
        { "pc", new[] { "Twój komputer", "Your PC" } }, { "checking", new[] { "Sprawdzam…", "Checking…" } },
        { "k_gpu", new[] { "GPU", "GPU" } }, { "k_vram", new[] { "VRAM", "VRAM" } }, { "k_cpu", new[] { "CPU", "CPU" } }, { "k_ram", new[] { "RAM", "RAM" } },
        { "sys_ram_ok", new[] { "RAM: {0} GB", "RAM: {0} GB" } },
        { "sys_ram_warn", new[] { "RAM: {0} GB. Gra zajmuje ok. 27 GB, poniżej 32 GB spodziewaj się przycięć (zwiększ plik stronicowania).", "RAM: {0} GB; the game commits ~27 GB, so under 32 GB expect stutter (raise the page file)." } },
        { "sys_hags_on", new[] { "Sprzętowe planowanie GPU: włączone", "Hardware GPU scheduling: on" } },
        { "sys_hags_def", new[] { "Sprzętowe planowanie GPU: domyślne Windows (Ustawienia > Ekran > Grafika).", "Hardware GPU scheduling: Windows default (Settings > Display > Graphics)." } },
        { "sys_hags_off", new[] { "Sprzętowe planowanie GPU: wyłączone (Ustawienia > Ekran > Grafika; pomaga w generowaniu klatek).", "Hardware GPU scheduling: off (Settings > Display > Graphics; helps frame generation)." } },
        { "sys_bar_on", new[] { "Resizable BAR: włączony", "Resizable BAR: on" } },
        { "sys_bar_off", new[] { "Resizable BAR: wyłączony (włącz Above 4G Decoding i Resizable BAR w BIOS).", "Resizable BAR: off (enable Above 4G Decoding + Resizable BAR in the BIOS)." } },
        { "sys_bar_unk", new[] { "Resizable BAR: nieznane", "Resizable BAR: unknown" } },
        { "sys_driver", new[] { "Sterownik GPU: {0}", "GPU driver: {0}" } },
        { "sys_disk_ok", new[] { "Wolne miejsce: {0} GB", "Free disk: {0} GB" } },
        { "sys_disk_warn", new[] { "Wolne miejsce: {0} GB. Cache shaderów potrzebuje miejsca (20 GB+).", "Free disk: {0} GB; the shader cache needs room (20 GB+)." } },
        { "last", new[] { "Ostatnia sesja", "Last session" } },
        { "last_none", new[] { "Brak danych. Po zakończeniu gry pojawią się tu średnie kl./s.", "No data yet. Average fps shows here after a game session." } },
        { "last_val", new[] { "Średnio {0} kl./s, 1% low {1} kl./s, {2} min.", "Average {0} fps, 1% low {1} fps, {2} min." } },
        { "report", new[] { "Zgłoś problem", "Report problem" } },
        { "report_d", new[] { "Pakuje logi Classy i wynik sprawdzenia PC do pliku zip na pulpicie. Bez plików gry i bez zapisów.", "Packs Classy's logs and the PC check into a zip on the desktop. No game files, no saves." } },
        { "report_ok", new[] { "Zapisano: {0}", "Report saved: {0}" } }, { "report_fail", new[] { "Nie udało się: {0}", "Report failed: {0}" } },
        { "report_btn", new[] { "Utwórz raport", "Create report" } },
        { "game_found", new[] { "Gra znaleziona", "Game found" } }, { "game_none", new[] { "Nie znaleziono gry", "Game not found" } },
        { "game_search", new[] { "Szukam gry…", "Looking for the game…" } }, { "pick", new[] { "Wybierz…", "Browse…" } },
        { "play", new[] { "Graj", "Play" } },
        { "pick_title", new[] { "Wskaż game_scarlett_master.exe", "Pick game_scarlett_master.exe" } },
    };
    public static string Get(string lang, string key, params object[] a)
    {
        string[] v; string s = T.TryGetValue(key, out v) ? v[lang == "pl" ? 0 : 1] : key;
        return a.Length > 0 && a[0] != null ? string.Format(s, a) : s;
    }
    public static string Tr(string key, params object[] a) { return Get(Lang, key, a); }
    public static string Line(string lang, SysLine l) { return Get(lang, l.Key, l.Arg); }
    public static bool Complete() { return T.Values.All(v => v.Length == 2); }
}

// ---------------------------------------------------------------- self test / dry run
static class SelfTest
{
    static int fail;
    static void Check(string name, object got, object want)
    {
        string g = Convert.ToString(got), w = Convert.ToString(want);
        if (g == w) Console.WriteLine("PASS " + name); else { Console.WriteLine("FAIL " + name + "\n  got:  " + g + "\n  want: " + w); fail++; }
    }
    static Cfg With(Action<Cfg> f) { var c = new Cfg { Exe = @"C:\g\game_scarlett_master.exe" }; f(c); return c; }

    public static int Run()
    {
        const string play = @"C:\r\scripts\play-foxhound.ps1";
        string pre = "-NoProfile -ExecutionPolicy Bypass -NoExit -File \"" + play + "\" -Exe \"C:\\g\\game_scarlett_master.exe\"";
        Func<Cfg, string> A = c => Logic.BuildArgs(c, play);
        // Runtime setting rows: unique keys, label/value pairs, groups shown, numeric LOD values in range.
        var shownGroups = new[] { "Graphics", "Lighting and effects", "Level of detail", "World density and draw distance", "Performance", "GPU profile and memory compares", "Memory management", "Advanced settings" };
        Check("rows unique keys", RuntimeSetting.Rows.Select(r => r.Key).Distinct().Count(), RuntimeSetting.Rows.Length);
        Check("rows option pairs", RuntimeSetting.Rows.All(r => r.Options.Length % 2 == 0 && r.Options.Length >= 4), true);
        Check("rows groups shown", RuntimeSetting.Rows.All(r => shownGroups.Contains(r.Group)), true);
        Func<string, string[]> vals = k => { var o = RuntimeSetting.Rows.Single(r => r.Key == k).Options; return Enumerable.Range(0, o.Length / 2).Select(i => o[i * 2 + 1]).ToArray(); };
        Check("leave out choices", string.Join("|", vals("VICTORY_LEAVE_OUT")), "02384a60fda6f2d0,731a39171b568298|731a39171b568298|02384a60fda6f2d0|");
        Check("lazy off is explicit", vals("VICTORY_LAZY_COMPARE_MB").Contains("0") && vals("VICTORY_LAZY_NARROW").Contains("0"), true);
        // VIctoryTrainer profile lookup: override, bundled next to Classy.exe, last used, %LOCALAPPDATA%\VIctoryTrainer.
        {
            string tdir = Path.Combine(Path.GetTempPath(), "classy-selftest-" + Guid.NewGuid().ToString("N"));
            Func<string, string> mk = d => { Directory.CreateDirectory(Path.Combine(d, "shvi", "plugins")); File.WriteAllText(Path.Combine(d, "shvi", "shvi_core.dll"), ""); File.WriteAllText(Path.Combine(d, "shvi", "plugins", "trainer.asi"), ""); return d; };
            try
            {
                string a = mk(Path.Combine(tdir, "a")), b = mk(Path.Combine(tdir, "b")), def = mk(Path.Combine(tdir, "VIctoryTrainer"));
                string app = Path.Combine(tdir, "app"), bundled = mk(Logic.BundledTrainerDir(app)), nothing = Path.Combine(tdir, "nothing");
                string half = Path.Combine(tdir, "half"); Directory.CreateDirectory(Path.Combine(half, "shvi")); File.WriteAllText(Path.Combine(half, "shvi", "shvi_core.dll"), "");
                Check("trainer bundled path", Logic.BundledTrainerDir(app), Path.Combine(app, "VIctoryTrainer"));
                Check("trainer profile override", Logic.FindTrainerProfile(a, "VICTORY_X=1\r\nVICTORY_SCRIPTHOOK_DIR = " + b + "\r\n", bundled, tdir), b);
                Check("trainer profile bundled", Logic.FindTrainerProfile(a, "VICTORY_SCRIPTHOOK_DIR=" + half, bundled, tdir), bundled);
                Check("trainer profile chosen", Logic.FindTrainerProfile(a, "", Logic.BundledTrainerDir(nothing), tdir), a);
                Check("trainer profile default", Logic.FindTrainerProfile(half, "VICTORY_SCRIPTHOOK_DIR=" + half, null, tdir), def);
                Check("trainer profile none", Logic.FindTrainerProfile("", "", Logic.BundledTrainerDir(nothing), nothing) == null, true);
            }
            finally { try { Directory.Delete(tdir, true); } catch (IOException) { } }
        }
        Check("lazy rows are toggles", new[] { "VICTORY_LAZY_COMPARE_MB", "VICTORY_LAZY_NARROW", "VICTORY_LAZY_GUARD", "VICTORY_VENDOR_PROFILE" }.All(k => { var o = RuntimeSetting.Rows.Single(r => r.Key == k).Options; return o.Length == 4 && o.Contains("On") && o.Contains("Off"); }), true);
        Func<string, double, double, bool> inRange = (k, lo, hi) => vals(k).Where(v => v != "").All(v => { double d; return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= lo && d <= hi; });
        Check("lod scale range", inRange("VICTORY_LOD_SCALE", 0.05, 1.0), true);
        Check("small cull range", inRange("VICTORY_SMALL_CULL", 0.25, 16), true);
        Check("vehicle bias range", inRange("VICTORY_VEHICLE_LOD_BIAS", -2, 4), true);
        Check("vendor values", string.Join("|", vals("VICTORY_VENDOR")), "auto|nvidia|amd|intel");
        Check("env blank and comments", Logic.InvalidOverrideLine("# comment\r\n; comment\n"), 0);
        Check("env spaces and equals are data", Logic.InvalidOverrideLine("VICTORY_TEST=a = b\nVICTORY_EMPTY="), 0);
        Check("env rejects invalid key", Logic.InvalidOverrideLine("# comment\nPATH=ignored"), 2);
        Check("env rejects internal menu fields", Logic.InvalidOverrideLine("victory_menu_play=ignored"), 1);
        Check("env preserves isolated cache path", Logic.InvalidOverrideLine("VICTORY_CACHE_DIR=ignored"), 1);
        Check("performance", A(With(c => { })), pre + " -SeriesS -Fps 1000");
        Check("balanced 60", A(With(c => { c.Preset = "Balanced"; c.Fps = 60; })), pre + " -Res 1080to1440 -Fps 60");
        Check("quality fsr preload", A(With(c => { c.Preset = "Quality"; c.FrameGen = "fsr"; c.Preload = true; })), pre + " -Res 4k -Fps 1000 -FrameGen -FgType fsr -Preload");
        Check("performance dlss 30", A(With(c => { c.FrameGen = "dlss"; c.Fps = 30; })), pre + " -SeriesS -Fps 30 -FrameGen -FgType dlss");
        Check("auto fg", A(With(c => c.FrameGen = "auto")), pre + " -SeriesS -Fps 1000 -FrameGen -FgType auto");
        Check("game 60", A(With(c => c.GameFps = 60)), pre + " -SeriesS -Fps 1000 -GameFps 60");
        Check("game no limit", A(With(c => c.GameFps = 0)), pre + " -SeriesS -Fps 1000 -GameFps 0");
        Check("prompts kbm", A(With(c => c.Prompts = "kbm")), pre + " -SeriesS -Fps 1000 -Prompts kbm");
        Check("display window", A(With(c => c.Display = "window")), pre + " -SeriesS -Fps 1000 -Display window");
        Check("display stretch", A(With(c => c.Display = "stretch")), pre + " -SeriesS -Fps 1000 -Display stretch");
        Check("skip intro enabled flag", A(With(c => c.SkipIntro = true)).EndsWith(" -SkipIntro"), true);
        Check("skip intro disabled flag", A(With(c => c.SkipIntro = false)).Contains("-SkipIntro"), false);
        Check("display borderless default", A(With(c => c.Display = "borderless")), pre + " -SeriesS -Fps 1000");
        Check("prompts pad last", A(With(c => { c.Prompts = "pad"; c.Preload = true; })), pre + " -SeriesS -Fps 1000 -Preload -Prompts pad");
        Logic.PadConnected(); // must not throw, pad or none
        Check("x 1440 native", A(With(c => { c.Console = "Series X"; c.Res = "1440"; })), pre + " -Res 1440 -Fps 1000");
        Check("x 4k explicit", A(With(c => { c.Console = "Series X"; c.Res = "4k"; c.Fps = 60; })), pre + " -Res 4k -Fps 60");
        Check("s ignores res", A(With(c => { c.Preset = "Quality"; c.Console = "Series S"; c.Res = ""; })), pre + " -SeriesS -Fps 1000");
        Check("no dlss", A(With(c => { c.NoDlss = true; c.FrameGen = "fsr"; c.GameFps = 60; c.Preload = true; })), pre + " -SeriesS -Fps 1000 -Dlss off -FrameGen -FgType fsr -GameFps 60 -Preload");
        foreach (var p in Logic.Presets) foreach (var m in Logic.FgModes) foreach (var pl in new[] { true, false }) foreach (var nd in new[] { true, false }) foreach (var con in new[] { "", "Series S", "Series X" })
        {
            var c = With(x => { x.Preset = p.Name; x.FrameGen = m; x.Preload = pl; x.NoDlss = nd; x.Console = con; x.Res = con == "Series X" ? "1440" : ""; });
            string s = A(c);
            bool ok = Regex.IsMatch(s, "^-NoProfile -ExecutionPolicy Bypass -NoExit -File \".+play-foxhound.ps1\" -Exe \".+\" (-SeriesS|-Res \\S+) -Fps \\d+")
                && s.Contains("-Preload") == pl && s.Contains("-Dlss off") == nd && s.Contains("-FgType " + m) == (m != "off");
            Check("combo " + p.Name + "/" + m + "/" + pl + "/" + nd + "/" + con, ok, true);
        }

        // config: old PowerShell-launcher json (with NoDlss, no Lang) and a round trip
        string tmp = Path.Combine(Path.GetTempPath(), "classy-selftest-" + Process.GetCurrentProcess().Id);
        Directory.CreateDirectory(tmp);
        try
        {
            string f1 = Path.Combine(tmp, "a.json"), f2 = Path.Combine(tmp, "b.json");
            string skipFile = Path.Combine(tmp, "skip.json");
            var skipCfg = new Cfg { SkipIntro = true };
            Check("skip intro save", skipCfg.Save(skipFile), true);
            Check("skip intro persisted on", Cfg.Load(skipFile).SkipIntro, true);
            skipCfg.SkipIntro = false; skipCfg.Save(skipFile);
            Check("skip intro persisted off", Cfg.Load(skipFile).SkipIntro, false);
            File.WriteAllText(f1, "{\"Exe\":\"C:\\\\g\\\\game_scarlett_master.exe\",\"Preset\":\"Balanced\",\"Console\":\"Series X\",\"Res\":\"1440\",\"Fps\":60,\"FrameGen\":\"fsr\",\"Preload\":true,\"GameFps\":60,\"NoDlss\":true}", Encoding.UTF8);
            var c = Cfg.Load(f1);
            Check("cfg old exe", c.Exe, @"C:\g\game_scarlett_master.exe"); Check("cfg old preset", c.Preset, "Balanced"); Check("cfg old res", c.Res, "1440");
            Check("cfg old fps", c.Fps, 60); Check("cfg old fg", c.FrameGen, "fsr"); Check("cfg old preload", c.Preload, true); Check("cfg old gamefps", c.GameFps, 60);
            Check("cfg old nodlss", c.NoDlss, true); Check("cfg old lang default en", c.Lang, "en"); Check("cfg old fg saved", c.FrameGenSet, true);
            Check("overlay default size", c.OverlaySize, "75");
            Check("overlay default mode", c.OverlayMode, "detailed");
            Check("previous MFG profiles default to 6x", c.MfgMultiplier, 6);
            Check("previous profiles start with the MFG menu hidden", c.MfgMenu, false);
            c.MfgMultiplier = 4;
            c.MfgMenu = true;
            c.Lang = "pl"; c.Prompts = "kbm";
            c.OverlaySize = "50"; c.OverlayMode = "compact";
            var overlayProfile = Path.Combine(tmp, "overlay.json");
            Check("overlay profile saved", c.Save(overlayProfile), true);
            var reopened = Cfg.Load(overlayProfile);
            Check("MFG multiplier persists", reopened.MfgMultiplier, 4);
            Check("MFG menu preference persists", reopened.MfgMenu, true);
            Check("overlay size persists", reopened.OverlaySize, "50");
            Check("overlay mode persists", reopened.OverlayMode, "compact");
            var settings = Logic.ReadSettings(reopened.LaunchSettings().Split('\n'));
            Check("runtime overlay size", settings["VICTORY_PANEL_SIZE"], "50");
            Check("runtime overlay mode", settings["VICTORY_PANEL_MODE"], "compact");
            c.OverlayMode = "disabled";
            Check("overlay disabled saved", c.Save(overlayProfile), true);
            Check("overlay disabled persists", Cfg.Load(overlayProfile).OverlayMode, "disabled");
            c.EnvOverrides = "# local overrides\r\nVICTORY_TEST=1";
            c.Save(f2);
            var d = Cfg.Load(f2);
            Check("cfg env round trip", d.EnvOverrides, c.EnvOverrides);
            Check("cfg roundtrip args", A(d), A(c)); Check("cfg roundtrip lang", d.Lang, "pl"); Check("cfg roundtrip prompts", d.Prompts, "kbm");
            Check("cfg old display default", Cfg.Load(f1).Display, "borderless");
            Check("cfg old prompts default", c.Prompts == "kbm" && Cfg.Load(f1).Prompts == "auto", true);
            File.WriteAllText(f1, "{\"Exe\":\"\",\"Preset\":\"Nope\",\"Console\":\"Series S\",\"Res\":\"4k\",\"Fps\":1000,\"FrameGen\":\"off\",\"Preload\":false,\"GameFps\":null}", Encoding.UTF8);
            c = Cfg.Load(f1);
            Check("cfg bad preset", c.Preset, "Performance"); Check("cfg bad res cleared", c.Console + "|" + c.Res, "|"); Check("cfg null gamefps", c.GameFps, 30);
            File.WriteAllText(f1, "not json", Encoding.UTF8);
            Check("cfg broken file", Cfg.Load(f1).Preset, "Performance"); Check("cfg missing file", Cfg.Load(Path.Combine(tmp, "none.json")).Fps, 1000);
            Check("cfg missing fg unset", Cfg.Load(Path.Combine(tmp, "none.json")).FrameGenSet, false);
            Check("cfg broken kept", File.Exists(f1 + ".bad"), true);
            File.WriteAllText(f1, "{\"Exe\":\"C:\\\\g\\\\x.exe\",\"Fps\":\"abc\",\"GameFps\":45,\"Preload\":\"maybe\",\"Prompts\":\"kbm\"}", Encoding.UTF8);
            c = Cfg.Load(f1);
            Check("cfg bad fps keeps exe", c.Exe, @"C:\g\x.exe"); Check("cfg bad fps default", c.Fps, 1000); Check("cfg bad gamefps", c.GameFps, 30);
            Check("cfg bad bool default", c.Preload, false); Check("cfg bad field keeps others", c.Prompts, "kbm");
            File.WriteAllText(f1, "{\"Fps\":5000,\"GameFps\":0}", Encoding.UTF8);
            c = Cfg.Load(f1); Check("cfg fps over 1000", c.Fps, 1000); Check("cfg gamefps no limit", c.GameFps, 0);

            // finder: skip rules on a real tree
            string ok = Path.Combine(tmp, @"tree\XboxGames\Game\Content"); string bad = Path.Combine(tmp, @"tree2\Windows\Game");
            Directory.CreateDirectory(ok); Directory.CreateDirectory(bad);
            File.WriteAllText(Path.Combine(bad, "game_scarlett_master.exe"), "");
            Check("find skips Windows", Logic.FindGame(new[] { new Root(Path.Combine(tmp, "tree2"), 4) }, 5), null);
            File.WriteAllText(Path.Combine(ok, "game_scarlett_master.exe"), "");
            Check("find nested", Logic.FindGame(new[] { new Root(Path.Combine(tmp, "tree"), 4) }, 5), Path.Combine(ok, "game_scarlett_master.exe"));
            Check("find depth limit", Logic.FindGame(new[] { new Root(Path.Combine(tmp, "tree"), 1) }, 5), null);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        var roots = Logic.SearchRoots(@"C:\Users\u", new[] { @"C:\", @"D:\" }); var rp = roots.Select(r => r.Path).ToList();
        Check("roots first", rp[0], @"C:\Users\u\Desktop");
        Check("roots profile before drives", rp.IndexOf(@"C:\Users\u") < rp.IndexOf(@"D:\"), true);
        Check("roots xbox before drive root", rp.IndexOf(@"D:\XboxGames") < rp.IndexOf(@"C:\"), true);
        Check("roots last", rp[rp.Count - 1], @"D:\");
        Check("skip windows", Logic.SkipDir(@"C:\Windows"), true); Check("skip pf", Logic.SkipDir(@"D:\Program Files (x86)"), true);
        Check("scrub profile", Logic.Scrub(@"-Exe 'c:\users\Jan\Games\g.exe' C:/Users/Jan/x", @"C:\Users\Jan", "Jan"), @"-Exe '~\Games\g.exe' ~/x");
        Check("scrub not a longer name", Logic.Scrub(@"C:\Users\Janet\a", @"C:\Users\Jan", "Jan"), @"C:\Users\Janet\a");
        Check("scrub other drive", Logic.Scrub(@"D:\Users\Jan\a Jane", @"C:\Users\Jan", "Jan"), @"D:\Users\<user>\a Jane");
        Check("skip case", Logic.SkipDir(@"D:\windows"), true); Check("keep xbox", Logic.SkipDir(@"X:\XboxGames"), false);

        Check("Series S explicit display", A(With(c => { c.Internal = "640x360"; c.Dlss = "off"; })),
            pre + " -SeriesS -Fps 1000 -Output 1920x1080 -Internal 640x360 -Dlss off");
        Check("output fits", Logic.DisplayError(With(c => { c.Output = "1280x720"; c.Internal = "1920x1080"; })) != "", true);
        Check("4060 native FG limit", Logic.MaxFg("NVIDIA GeForce RTX 4060", "dlss"), 2);
        Check("4060 experimental 6x", Logic.MaxFg("NVIDIA GeForce RTX 4060", "dlss-mfg"), 6);
        Check("AMD experimental 6x excluded", Logic.MaxFg("AMD Radeon RX 9060 XT", "dlss-mfg"), 0);
        Check("MFG menu switch follows the experimental backend",
            A(With(c => { c.FrameGen = "dlss-mfg"; c.MfgMenu = true; })),
            pre + " -SeriesS -Fps 1000 -FrameGen -FgType dlss -FrameGenX 6 -ExperimentalMfg -MfgMenu");
        Check("native DLSS ignores the saved MFG menu preference",
            A(With(c => { c.FrameGen = "dlss"; c.MfgMenu = true; })),
            pre + " -SeriesS -Fps 1000 -FrameGen -FgType dlss");
        Check("experimental MFG defaults to 6x", A(With(c => { c.FrameGen = "dlss-mfg"; c.FgMultiplier = 2; })),
            pre + " -SeriesS -Fps 1000 -FrameGen -FgType dlss -FrameGenX 6 -ExperimentalMfg");
        foreach (int multiplier in Enumerable.Range(2, 5))
            Check("experimental MFG launch args " + multiplier, A(With(c => { c.FrameGen = "dlss-mfg"; c.MfgMultiplier = multiplier; })),
                pre + " -SeriesS -Fps 1000 -FrameGen -FgType dlss -FrameGenX " + multiplier + " -ExperimentalMfg");
        Check("RTX 30 native FG refused", Logic.MaxFg("NVIDIA GeForce RTX 3070", "dlss"), 0);
        var migrated = With(c => { });
        Logic.Migrate(migrated, Logic.ReadSettings(new[] { "VICTORY_MENU_DLSS=ultraperformance", "VICTORY_MENU_S_RES=360" }));
        Check("migrate Series S scene", migrated.Internal, "640x360");
        var fgOnly = With(c => c.EnvOverrides = "VICTORY_DLSS=0\nVICTORY_FRAMEGEN=1\nVICTORY_FSR_FRAMEGEN=0\nVICTORY_FRAMEGEN_X=2\nVICTORY_PANEL=1");
        Logic.Migrate(fgOnly, Logic.ReadSettings(new string[0]));
        Check("migrate standalone FG", fgOnly.Dlss + "/" + fgOnly.FrameGen + "/" + fgOnly.FgMultiplier, "off/dlss/2");
        Check("migration preserves unrelated overrides", fgOnly.EnvOverrides, "VICTORY_PANEL=1");
        Check("auto 6GB", Logic.AutoPreset(6, "NVIDIA GeForce RTX 3060").Preset, "Performance");
        Check("auto 16GB 5070Ti", Logic.AutoPreset(16, "NVIDIA GeForce RTX 5070 Ti").Preset, "Balanced");
        Check("auto 12GB 4070S", Logic.AutoPreset(12, "NVIDIA GeForce RTX 4070 SUPER").Preset, "Performance");
        Check("auto 16GB 9060XT", Logic.AutoPreset(16, "AMD Radeon RX 9060 XT").Preset, "Performance");
        Check("fg default amd", Logic.DefaultFg(false, "off", "AMD Radeon RX 9060 XT"), "fsr");
        Check("fg default nvidia", Logic.DefaultFg(false, "off", "NVIDIA GeForce RTX 4070"), "off");
        Check("fg saved kept", Logic.DefaultFg(true, "off", "AMD Radeon RX 9060 XT"), "off");

        var st = Logic.SessionStats(new[] { "x", "10.0 fps, 100.0 ms/frame (a)", "20.0 fps, 50.0 ms/frame (b)", "30.0 fps, 33.3 ms/frame" });
        Check("stats avg", st.Avg, 20); Check("stats low", st.Low, 10); Check("stats minutes", st.Minutes, 0.2);
        Check("stats none", Logic.SessionStats(new[] { "no data" }) == null, true);

        Func<List<SysLine>, string, int> count = (l, lv) => l.Count(x => x.Level == lv);
        Check("sys ok", count(Logic.SysLines(32, 2, true, "1", 100), "WARN"), 0);
        Check("sys bad", count(Logic.SysLines(16, 1, false, "1", 5), "WARN"), 4);
        var hn = Logic.SysLines(32, null, null, "1", 100);
        Check("hags null is info", hn[1].Level + " " + hn[1].Key, "INFO sys_hags_def"); Check("no warn on unknowns", count(hn, "WARN"), 0);
        Check("rebar unknown", hn[2].Key, "sys_bar_unk");
        Check("sys line text", Str.Line("pl", hn[1]).Length > 10, true);
        Check("strings complete", Str.Complete(), true);
        foreach (var p in Logic.Presets) { Check("str " + p.Name, Str.Get("pl", p.Desc) != p.Desc && Str.Get("en", p.Fps) != p.Fps, true); }

        if (fail > 0) { Console.WriteLine(fail + " FAIL"); return 1; }
        Console.WriteLine("ALL PASS"); return 0;
    }
}

// ---------------------------------------------------------------- UI
