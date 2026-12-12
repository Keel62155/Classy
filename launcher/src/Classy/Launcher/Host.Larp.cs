// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace Classy.Launcher;

sealed partial class Host
{
    public bool IsLarp => Cfg.Runtime == "larpcity";
    public LarpProfile Larp => new(string.IsNullOrWhiteSpace(Cfg.LarpRoot) ? Path.Combine(AppContext.BaseDirectory, "runtimes", "larpcity") : Cfg.LarpRoot);
    public Process? LarpProcess;
    public string LarpLog = "", LarpStatus = "Not running";
    public string LarpCrash = "No exit code recorded in this session.";
    readonly Queue<string> liveLarpLines = new();
    public string LarpTail { get { lock (liveLarpLines) return string.Join(Environment.NewLine, liveLarpLines); } }

    public async Task<bool> PlayLarp(Window owner, bool withTrainer, bool withViceMenu = false)
    {
        ViseLaunch? vise = null;
        try
        {
            if (Quiet) { Say("LarpCity would start here; no process launched."); return true; }
            if (Running || Process.GetProcessesByName("victory").Length > 0 || Process.GetProcessesByName("larp").Length > 0) { Say("Close the current game before starting another runtime.", true); return false; }
            if (!File.Exists(Path.Combine(Larp.Root, "game-dir.txt")))
            {
                if (!File.Exists(Cfg.Exe)) { Browse(owner); if (!File.Exists(Cfg.Exe)) return false; }
                Directory.CreateDirectory(Larp.Root);
                File.WriteAllText(Path.Combine(Larp.Root, "game-dir.txt"), Path.GetDirectoryName(Cfg.Exe)!, new UTF8Encoding(false));
            }
            var plan = Larp.Plan(Cfg.LarpEnvOverrides);
            plan.Environment["LARP_PRELOAD_THREADS"] = "6";
            LarpTrainer.Configure(plan, Logic.BundledTrainerDir(AppContext.BaseDirectory), withTrainer);
            if (!File.Exists(plan.FileName)) throw new IOException("Import the LarpCity 1.3.0 runtime into this separate installation first.");
            if (RuntimeMemory.Read() is { } memory && (memory.Physical < 1536L * 1024 * 1024 || memory.Commit < 2048L * 1024 * 1024))
                throw new IOException("Insufficient RAM/commit headroom for a safe test. Close unneeded apps first.");
            vise = ViseLaunch.Configure(plan, plan.FileName, Cfg.LaunchWithVise, withViceMenu, withTrainer, Cfg.ViseDir);
            Directory.CreateDirectory(Path.Combine(Larp.Root, "logs"));
            LarpLog = Path.Combine(Larp.Root, "logs", "classy-larp-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
            var writer = new StreamWriter(new FileStream(LarpLog, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
            writer.WriteLine("# Classy launcher; unchanged LarpCity runtime; " + string.Join(" ", plan.ArgumentList));
            writer.WriteLine("# " + string.Join(" ", plan.Environment.Where(p => p.Key.StartsWith("LARP_")).OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value)));
            Process game;
            try { game = Process.Start(plan) ?? throw new IOException("LarpCity did not start."); }
            catch { writer.Dispose(); vise?.Dispose(); throw; }
            LarpProcess = game; Running = true; LarpStatus = "Starting LarpCity"; Raise();
            var restoreWindowState = owner.WindowState;
            bool minimizedForGame = false;
            lock (liveLarpLines) liveLarpLines.Clear();
            async Task Pump(StreamReader input)
            {
                while (await input.ReadLineAsync() is string line)
                {
                    lock (writer) writer.WriteLine(line);
                    lock (liveLarpLines) { liveLarpLines.Enqueue(line); while (liveLarpLines.Count > 160) liveLarpLines.Dequeue(); }
                }
            }
            var stdout = Task.Run(() => Pump(game.StandardOutput)); var stderr = Task.Run(() => Pump(game.StandardError));
            _ = Task.Run(async () =>
            {
                string gpuMemory = "GPU memory: unavailable";
                int polls = 0;
                while (!game.HasExited)
                {
                    await Task.Delay(1000);
                    if (game.HasExited) break;
                    if (RuntimeMemory.Read() is { } current && (current.Physical < 1536L * 1024 * 1024 || current.Commit < 2048L * 1024 * 1024))
                    {
                        lock (writer) writer.WriteLine("# Safety stop: critical physical/commit headroom; only this child runtime is stopped.");
                        try { game.Kill(); } catch (InvalidOperationException) { }
                        break;
                    }
                    game.Refresh();
                    if (polls++ % 5 == 0) gpuMemory = GpuMemory(game.Id);
                    string health = game.MainWindowTitle + $" | commit {game.PrivateMemorySize64 / 1048576} MiB, working set {game.WorkingSet64 / 1048576} MiB | " + gpuMemory;
                    _ = owner.Dispatcher.BeginInvoke(() => { LarpStatus = health; SyncLarp(); });
                }
                await game.WaitForExitAsync(); await Task.WhenAll(stdout, stderr);
                int code = game.ExitCode;
                writer.WriteLine("# exit=" + code); writer.Dispose();
                vise?.Dispose();
                _ = owner.Dispatcher.BeginInvoke(() =>
                {
                    Running = false; LarpStatus = "Exited: " + code; LarpCrash = DescribeExit(code);
                    if (minimizedForGame && owner.WindowState == WindowState.Minimized)
                        owner.WindowState = restoreWindowState;
                    Raise(); Say("LarpCity ended (" + code + "). Logs preserved.", code != 0);
                });
            });
            // Match the existing play-button contract: success after a game window,
            // rather than a source-selection/pipeline-preparation process alone.
            for (int i = 0; i < 1200; i++)
            {
                await Task.Delay(250);
                if (game.HasExited) return false;
                game.Refresh();
                if (game.MainWindowHandle != IntPtr.Zero)
                {
                    // Keep the Liquid Glass/compositor surfaces out of gameplay.
                    // A matched indoor test recovered 27.1 -> 33.3 application
                    // FPS when this window was minimized; no renderer settings
                    // or frame-generation multipliers changed.
                    if (owner.WindowState != WindowState.Minimized)
                    {
                        minimizedForGame = true;
                        owner.WindowState = WindowState.Minimized;
                    }
                    return true;
                }
            }
            Say("LarpCity is still preparing; inspect Live logs.", true);
            return true;
        }
        catch (Exception ex) { vise?.Dispose(); Say(ex.Message, true); return false; }
    }
    // Avoid rebuilding the native settings page on every title/log update.
    public event Action? LarpTick;
    void SyncLarp() => LarpTick?.Invoke();
    static string GpuMemory(int processId)
    {
        try
        {
            using var search = new System.Management.ManagementObjectSearcher("SELECT DedicatedUsage,SharedUsage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory WHERE Name LIKE 'pid_" + processId + "_%'");
            using var found = search.Get();
            ulong dedicated = 0, shared = 0; int count = 0;
            foreach (System.Management.ManagementObject row in found)
            {
                using (row) { dedicated += Convert.ToUInt64(row["DedicatedUsage"]); shared += Convert.ToUInt64(row["SharedUsage"]); count++; }
            }
            return count == 0 ? "GPU memory: unavailable" : $"dedicated GPU memory {dedicated / 1048576} MiB, shared {shared / 1048576} MiB";
        }
        catch { return "GPU memory: unavailable"; }
    }
    static string DescribeExit(int code) => $"Exit {code} (0x{unchecked((uint)code):X8}): " + unchecked((uint)code) switch
    {
        0 => "Normal process exit.",
        0x887A0005 => "D3D12 device removed. Inspect the runtime log and DRED; the code alone does not identify a cause.",
        0x887A0006 => "D3D12 device hung. Preserve the log and current settings.",
        0xC0000005 => "Access violation. Inspect the fault address and last rendering/input calls.",
        0xC0000409 => "Runtime abort or fail-fast. Inspect the last assertion, not just this exit code.",
        0x80000003 => "Breakpoint/assertion. Inspect the offset in data/7952987A/crashes.log.",
        _ => "Inspect the runtime log and data/7952987A/crashes.log. No automatic system changes were made."
    };
}

static class RuntimeMemory
{
    [StructLayout(LayoutKind.Sequential)]
    sealed class Status { public uint Length = 64, Load; public ulong TotalPhysical, Physical, TotalCommit, Commit, TotalVirtual, Virtual, Extended; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] Status status);
    public static (ulong Physical, ulong Commit)? Read() { var s = new Status(); return GlobalMemoryStatusEx(s) ? (s.Physical, s.Commit) : null; }
}
