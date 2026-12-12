#nullable disable
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Classy.Launcher;

/// <summary>
/// The launcher's state and actions, as the earlier launcher (class App) had them: the profile
/// (launcher.json), the hardware, the game search, Play, the session stats and the report. The window
/// only shows this and calls it; nothing here is drawn.
/// </summary>
sealed partial class Host
{
    public Cfg Cfg;
    public Hw Hw;
    public string PlayScript, Repo, ConfigFile;
    /// <summary>"search", "found" or "none".</summary>
    public string State = "search";
    public Stats Last;
    /// <summary>Screenshots and checks: nothing is started, saved or written.</summary>
    public bool Quiet;
    public string AutoHint = "";
    public event Action Changed;
    /// <summary>A short note for the user (the mock-up's toast); warn = something stopped an action.</summary>
    public event Action<string, bool> Note;

    DispatcherTimer sessionTimer;
    DateTime began;
    bool seen;

    public void Raise() => Changed?.Invoke();
    void Say(string text, bool warn = false) => Note?.Invoke(text, warn);

    /// <summary>FindPlay: play-foxhound.ps1 next to victory.exe, or in a scripts folder above the exe.</summary>
    public static string FindPlay(string from)
    {
        for (var d = new DirectoryInfo(from); d != null; d = d.Parent)
        {
            string flat = Path.Combine(d.FullName, "play-foxhound.ps1");
            if (File.Exists(flat) && File.Exists(Path.Combine(d.FullName, "victory.exe"))) return flat;
            string p = Path.Combine(d.FullName, "scripts", "play-foxhound.ps1");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public static Host Create(string playDir, string configFile)
    {
        string play = playDir != null ? FindPlay(playDir) : FindPlay(AppDomain.CurrentDomain.BaseDirectory);
        string playDirectory = play == null ? null : Path.GetDirectoryName(play);
        string project = playDirectory == null ? null : File.Exists(Path.Combine(playDirectory, "victory.exe")) ? playDirectory : Path.GetDirectoryName(playDirectory);
        var cfg = Cfg.Load(configFile);
        if (play != null)
        {
            string legacyFile = Environment.GetEnvironmentVariable("CLASSY_SETTINGS_FILE");
            if (string.IsNullOrEmpty(legacyFile)) legacyFile = Path.Combine(project, "victory-settings.txt");
            try { Logic.Migrate(cfg, Logic.ReadSettings(File.Exists(legacyFile) ? File.ReadLines(legacyFile) : [])); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return new Host { Cfg = cfg, PlayScript = play, Repo = project, ConfigFile = configFile };
    }

    public void Save() { if (!Quiet) Cfg.Save(ConfigFile); }

    /// <summary>The hardware and the game search in the background, as the launcher starts them.</summary>
    public void Begin(Dispatcher ui)
    {
        if (File.Exists(Cfg.Exe)) State = "found";
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var h = Hw.Gather();
            ui.BeginInvoke(() => { SetHw(h); Raise(); });
        });
        if (State != "found")
        {
            var th = new Thread(() =>
            {
                var drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName).ToList();
                string hit = Logic.FindGame(Logic.SearchRoots(Environment.GetEnvironmentVariable("USERPROFILE"), drives), 10);
                ui.BeginInvoke(() =>
                {
                    if (File.Exists(Cfg.Exe)) State = "found";
                    else if (hit != null) { Cfg.Exe = hit; State = "found"; Save(); }
                    else State = "none";
                    Raise();
                });
            }) { IsBackground = true };
            th.Start();
        }
    }

    public void SetHw(Hw h)
    {
        Hw = h;
        if (!Cfg.FrameGenSet) Cfg.FrameGen = Logic.DefaultFg(false, Cfg.FrameGen, h.Gpu);
    }

    public bool Rtx => Hw == null || Hw.Gpu.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0;

    public void UsePreset(Preset p)
    {
        Cfg.Preset = p.Name; Cfg.Console = p.Console; Cfg.Res = p.Res;
        Cfg.Output = p.Console == "Series S" ? "1920x1080" : p.Res == "4k" ? "3840x2160" : "2560x1440";
        Cfg.Internal = p.Name == "Performance" ? "960x540" : p.Name == "Balanced" ? "1920x1080" : "";
        Cfg.Dlss = p.Name == "Performance" ? "performance" : "quality";
        Cfg.FrameGen = "off"; Cfg.FrameGenSet = true; Cfg.FgMultiplier = 2;
    }

    public void Auto()
    {
        if (Hw == null) SetHw(Hw.Gather());
        var ar = Logic.AutoPreset(Hw.VramGB, Hw.Gpu);
        UsePreset(Logic.PresetByName(ar.Preset));
        AutoHint = Str.Tr(ar.Key);
        Say(Str.Tr(ar.Key));
        Raise();
    }

    public void Browse(System.Windows.Window owner)
    {
        if (Quiet) { Say("A folder picker would open here."); return; }
        var d = new OpenFileDialog { Title = Str.Tr("pick_title"), Filter = "game_scarlett_master.exe|game_scarlett_master.exe|*.exe|*.exe" };
        if (d.ShowDialog(owner) == true)
        {
            Cfg.Exe = d.FileName;
            if (IsLarp)
            {
                Directory.CreateDirectory(Larp.Root);
                File.WriteAllText(Path.Combine(Larp.Root, "game-dir.txt"), Path.GetDirectoryName(d.FileName)!, new UTF8Encoding(false));
            }
            State = "found"; Save(); Raise();
        }
    }

    public void Start(string[] args)
    {
        if (Quiet) { Say("A PowerShell window would open here."); return; }
        try { Process.Start(new ProcessStartInfo("powershell.exe", string.Join(" ", args)) { UseShellExecute = false, WorkingDirectory = Repo }); } catch { }
    }

    public void GetFsr() => Start(["-ExecutionPolicy", "Bypass", "-NoExit", "-File", "\"" + Path.Combine(Path.GetDirectoryName(PlayScript), "get-amd-fsr.ps1") + "\""]);
    public void GetDlss() => Start(["-NoProfile", "-ExecutionPolicy", "Bypass", "-NoExit", "-File", "\"" + Path.Combine(Path.GetDirectoryName(PlayScript), "get-nvidia-sdks.ps1") + "\""]);
    public void GetMfgUnlocker() => Start(["-NoProfile", "-ExecutionPolicy", "Bypass", "-NoExit", "-File", "\"" + Path.Combine(Path.GetDirectoryName(PlayScript), "get-mfg-unlocker.ps1") + "\""]);

    /// <summary>Play: checks, saves the profile, starts play-foxhound.ps1 with the launcher's environment.</summary>
    /// <summary>Starts the game; completes true once the game's window is up, false when the start failed (said why).</summary>
    public async Task<bool> Play(System.Windows.Window owner, bool withTrainer, bool withViceMenu = false)
    {
        if (Cfg.LaunchWithVise && withTrainer) { Say("Uncheck Launch with VISE before using VIctoryTrainer; their resource hooks must run separately.", true); return false; }
        if (withViceMenu && !Cfg.LaunchWithVise) { Say("Enable Launch with VISE first.", true); return false; }
        if (IsLarp) return await PlayLarp(owner, withTrainer, withViceMenu);
        if (Quiet)
        {
            // Scripted checks start nothing: the launch is stood in for (CLASSY_TEST_LAUNCH = fail, or a time in ms).
            Say(withTrainer ? "Play with VIctoryTrainer would start the game here." : "Play would start the game here.");
            string test = Environment.GetEnvironmentVariable("CLASSY_TEST_LAUNCH") ?? "";
            await Task.Delay(int.TryParse(test, out int ms) ? ms : 1200);
            if (test == "fail") { Say("The game did not start (test).", true); return false; }
            return true;
        }
        if (PlayScript == null) { Say("play-foxhound.ps1 was not found: start Classy from its own folder.", true); return false; }
        if (!File.Exists(Cfg.Exe)) { Browse(owner); if (!File.Exists(Cfg.Exe)) return false; }
        if (Hw == null) SetHw(Hw.Gather());
        Cfg.NoDlss = Hw.Gpu.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) < 0;
        string invalid = Logic.DisplayError(Cfg);
        int maximum = Logic.MaxFg(Hw.Gpu, Cfg.FrameGen);
        if (invalid != "" || ((Cfg.FrameGen == "dlss" || Cfg.FrameGen == "dlss-mfg") && maximum == 0))
        {
            string unsupported = Cfg.FrameGen == "dlss-mfg" ? "DLSS (MFG) requires an RTX 40 series GPU." : "DLSS Frame Generation requires an RTX 40 series or newer GPU.";
            Say(invalid != "" ? invalid : unsupported, true);
            return false;
        }
        if (Cfg.FrameGen != "off" && Cfg.FrameGen != "dlss-mfg") Cfg.FgMultiplier = Math.Min(Cfg.FgMultiplier, maximum);
        int bad = Logic.InvalidOverrideLine(Cfg.EnvOverrides);
        if (bad != 0) { Say(Str.Tr("env_invalid", bad), true); return false; }
        if (withTrainer)
        {
            // Bundled next to this exe, as the launcher has it; or in the folder it starts the game from.
            string bundled = Logic.BundledTrainerDir(AppDomain.CurrentDomain.BaseDirectory);
            if (!Logic.IsTrainerProfile(bundled) && Repo != null) bundled = Logic.BundledTrainerDir(Repo);
            string profile = Logic.FindTrainerProfile(Cfg.TrainerDir, Cfg.EnvOverrides, bundled, Environment.GetEnvironmentVariable("LOCALAPPDATA"));
            if (profile == null)
            {
                Say("VIctoryTrainer is missing: it belongs in " + Path.Combine(bundled ?? "", "shvi", "plugins", "trainer.asi") + ", or set VICTORY_SCRIPTHOOK_DIR in the overrides.", true);
                return false;
            }
            Cfg.TrainerDir = profile;
        }
        if (!Cfg.Save(ConfigFile)) { Say("Could not save the launcher profile.", true); return false; }
        var start = new ProcessStartInfo("powershell.exe", Logic.BuildArgs(Cfg, PlayScript)) { UseShellExecute = false, WorkingDirectory = Repo };
        start.EnvironmentVariables["CLASSY_LAUNCH_OVERRIDES"] = Cfg.EnvOverrides;
        start.EnvironmentVariables["CLASSY_LAUNCH_SETTINGS"] = Cfg.LaunchSettings();
        start.EnvironmentVariables["CLASSY_LAUNCHER_ACTIVE"] = "1";
        // The play script turns this into VICTORY_SCRIPTHOOK=1, VICTORY_SCRIPTHOOK_DIR and SHVI_EXPERIMENTAL_VEHICLE=1.
        if (withTrainer) start.EnvironmentVariables["CLASSY_VICTORYTRAINER_DIR"] = Cfg.TrainerDir;
        else start.EnvironmentVariables.Remove("CLASSY_VICTORYTRAINER_DIR");
        start.EnvironmentVariables.Remove("CLASSY_ZROX_EXE");
        Process script;
        ViseLaunch vise = null;
        try {
            vise = ViseLaunch.Configure(start, Path.Combine(Repo, "victory.exe"), Cfg.LaunchWithVise, withViceMenu, withTrainer, Cfg.ViseDir);
            script = Process.Start(start);
        } catch (Exception e) { vise?.Dispose(); Say(e.Message, true); return false; }
        if (script == null) { vise?.Dispose(); return false; }
        if (vise != null) _ = Task.Run(async () => { try { await script.WaitForExitAsync(); } finally { vise.Dispose(); } });
        began = DateTime.Now; seen = false; Last = null;
        if (sessionTimer == null)
        {
            sessionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            sessionTimer.Tick += SessionTick;
        }
        sessionTimer.Start();
        Running = true;
        Raise();
        return await GameUp(script);
    }

    /// <summary>
    /// The launch has succeeded when the game shows its window (a visible top-level window of victory.exe that is
    /// not a console). The play script runs the game in the foreground and ends with it: if it ends before any
    /// window came up (a short grace for one that comes up as it ends), the start failed.
    /// </summary>
    async Task<bool> GameUp(Process script)
    {
        var until = DateTime.Now.AddMinutes(10);
        while (DateTime.Now < until)
        {
            if (GameWindowShown()) { seen = true; return true; }
            if (script.HasExited)
            {
                for (int i = 0; i < 12; i++) { await Task.Delay(250); if (GameWindowShown()) { seen = true; return true; } }
                int code = 0;
                try { code = script.ExitCode; } catch { }
                sessionTimer?.Stop();
                Running = false;
                Raise();
                Say("The game did not start: the play script ended (code " + code + ") before the game's window came up.", true);
                return false;
            }
            await Task.Delay(250);
        }
        Say("The game has not shown its window after 10 minutes.", true);
        return false;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int max);

    static bool GameWindowShown()
    {
        var game = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName("victory")) { game.Add((uint)p.Id); p.Dispose(); }
        if (game.Count == 0) return false;
        bool shown = false;
        var name = new StringBuilder(64);
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (!game.Contains(pid)) return true;
            name.Clear();
            GetClassName(h, name, name.Capacity);
            if (name.ToString() == "ConsoleWindowClass") return true;
            shown = true;
            return false;
        }, IntPtr.Zero);
        return shown;
    }

    /// <summary>The game was started from here and has not ended yet (the window keeps its GPU use low meanwhile).</summary>
    public bool Running;

    void SessionTick(object sender, EventArgs e)
    {
        if (Process.GetProcessesByName("victory").Length > 0) { seen = true; return; }
        if (!seen && (DateTime.Now - began).TotalMinutes < 10) return;
        sessionTimer.Stop();
        Running = false;
        try
        {
            string dir = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"), @"victory\logs");
            var f = new DirectoryInfo(dir).GetFiles("victory-nvidia-*.log").Where(x => x.LastWriteTime >= began).OrderBy(x => x.LastWriteTime).LastOrDefault();
            if (f == null) { Raise(); return; }
            var lines = new List<string>();
            using (var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs)) { string l; while ((l = sr.ReadLine()) != null) lines.Add(l); }
            Last = Logic.SessionStats(lines);
        }
        catch { }
        Raise();
    }

    /// <summary>Report: the runtime's own logs and the system check, scrubbed, in a zip on the desktop.</summary>
    public void Report()
    {
        if (Quiet) { Say("A report zip would be written to the desktop here."); return; }
        if (Quiet) { Say("A report zip would be written to the desktop."); return; }
        try
        {
            string tmp = Path.Combine(Path.GetTempPath(), "classy-report-" + Environment.ProcessId);
            Directory.CreateDirectory(tmp);
            string root = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"), "victory");
            string logs = Path.Combine(root, "logs");
            Func<FileInfo, bool> text = x => x.Extension.Equals(".log", StringComparison.OrdinalIgnoreCase) || x.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase);
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), user = Environment.UserName;
            Action<FileInfo> copy = f =>
            {
                using var fs = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs);
                File.WriteAllText(Path.Combine(tmp, f.Name), Logic.Scrub(sr.ReadToEnd(), profile, user), new UTF8Encoding(false));
            };
            if (Directory.Exists(logs)) foreach (var f in new DirectoryInfo(logs).GetFiles().Where(text).OrderByDescending(x => x.LastWriteTime).Take(5)) copy(f);
            if (Directory.Exists(root)) foreach (var f in new DirectoryInfo(root).GetFiles("*crash*").Where(text)) copy(f);
            var c = new Cfg { Exe = "", Preset = Cfg.Preset, Console = Cfg.Console, Res = Cfg.Res, Fps = Cfg.Fps, FrameGen = Cfg.FrameGen, Preload = Cfg.Preload, GameFps = Cfg.GameFps, NoDlss = Cfg.NoDlss, Lang = Cfg.Lang, Prompts = Cfg.Prompts, Display = Cfg.Display };
            c.Save(Path.Combine(tmp, "launcher.json"));
            if (Hw == null) SetHw(Hw.Gather());
            var sb = new StringBuilder("GPU: " + Hw.Gpu + "\r\nVRAM: " + Hw.VramGB + " GB\r\nCPU: " + Hw.Cpu + "\r\n");
            foreach (var l in Logic.SysLines(Hw.RamGB, Hw.Hwsch, Hw.ReBar, Hw.Driver, Hw.FreeGB)) sb.AppendLine(l.Level.PadRight(5) + Str.Line("en", l));
            File.WriteAllText(Path.Combine(tmp, "system-check.txt"), sb.ToString(), Encoding.UTF8);
            string zip = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "classy-report-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
            ZipFile.CreateFromDirectory(tmp, zip);
            Directory.Delete(tmp, true);
            Say(Str.Tr("report_ok", zip));
        }
        catch (Exception ex) { Say(Str.Tr("report_fail", ex.Message), true); }
        Raise();
    }

    /// <summary>The legacy settings file the runtime rows show as the profile's own values.</summary>
    public Dictionary<string, string> Legacy()
    {
        var legacy = new Dictionary<string, string>();
        if (Repo == null) return legacy;
        string path = Environment.GetEnvironmentVariable("CLASSY_SETTINGS_FILE");
        if (string.IsNullOrEmpty(path)) path = Path.Combine(Repo, "victory-settings.txt");
        try { if (File.Exists(path)) legacy = Logic.ReadSettings(File.ReadLines(path)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return legacy;
    }

    public bool DlssPresent => Repo != null && File.Exists(Path.Combine(Repo, @"nvidia-sdk\Streamline\bin\x64\sl.interposer.dll")) && File.Exists(Path.Combine(Repo, @"nvidia-sdk\Streamline\bin\x64\nvngx_dlss.dll"));
    public bool FsrPresent => Repo != null && File.Exists(Path.Combine(Repo, @"amd-sdk\FidelityFX\bin\amd_fidelityfx_upscaler_dx12.dll"));
}
