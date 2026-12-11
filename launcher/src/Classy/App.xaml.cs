using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Classy;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var a = e.Args;
        if (a.Length >= 3 && a[0] == "--replay")
        {
            int code = 1;
            try { code = Tools.Replay.Run(a[1], a[2]); }
            catch (Exception ex) { File.WriteAllText(Path.Combine(a[2], "error.txt"), ex.ToString()); }
            Shutdown(code);
            return;
        }
        string? Arg(string name) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
        if (Arg("--larp-selftest") is { } larpTestOut)
        {
            int code;
            using (var sw = new StreamWriter(larpTestOut))
            {
                var previous = Console.Out; Console.SetOut(sw);
                try { code = Launcher.LarpSelfTest.Run(); } catch (Exception ex) { sw.WriteLine(ex); code = 1; } finally { Console.SetOut(previous); }
            }
            Shutdown(code); return;
        }
        // --selftest out.txt: the launcher logic's own checks (the earlier launcher's --selftest), written to a file.
        if (Arg("--selftest") is { } testOut)
        {
            int code;
            using (var sw = new StreamWriter(testOut, false, new System.Text.UTF8Encoding(false)))
            {
                var was = Console.Out;
                Console.SetOut(sw);
                try { code = Launcher.SelfTest.Run(); }
                catch (Exception ex) { sw.WriteLine("CRASH " + ex); code = 1; }
                finally { Console.SetOut(was); }
            }
            Shutdown(code);
            return;
        }
        // --config file: the launcher profile (default %LOCALAPPDATA%\Classy\settings.json).
        // --play-dir dir: where play-foxhound.ps1 is looked for (default: next to this exe and above it).
        string config = Arg("--config") ?? Launcher.Cfg.Path;
        if (Arg("--config") is null) Launcher.Cfg.Migrate(config, Launcher.Cfg.LegacyPath); // first start: a copy of the older launcher's settings
        var host = Launcher.Host.Create(Arg("--play-dir"), config);
        int at = Array.IndexOf(a, "--shot");
        host.Quiet = at >= 0 || Array.IndexOf(a, "--dryrun") >= 0;
        if (Arg("--lang") is "en" or "pl") host.Cfg.Lang = Arg("--lang")!;
        // --dryrun out.txt: what Play would start (the powershell.exe line and its environment), written to a file; nothing starts.
        if (Arg("--dryrun") is { } dryOut)
        {
            var c = host.Cfg;
            if (host.IsLarp)
            {
                var plan = host.Larp.Plan(c.LarpEnvOverrides);
                File.WriteAllText(dryOut, plan.FileName + Environment.NewLine + string.Join("\n", plan.ArgumentList) + Environment.NewLine + string.Join("\n", plan.Environment.Where(p => p.Key.StartsWith("LARP_")).OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value)));
                Shutdown(0); return;
            }
            if (host.PlayScript == null) { File.WriteAllText(dryOut, "play-foxhound.ps1 not found" + Environment.NewLine); Shutdown(2); return; }
            var hw = Launcher.Hw.Gather();
            host.SetHw(hw);
            c.NoDlss = hw.Gpu.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) < 0;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("powershell.exe " + Launcher.Logic.BuildArgs(c, host.PlayScript));
            static string OneLine(string v) => v.Replace("\r", "").Replace("\n", "\\n");
            sb.AppendLine("CLASSY_LAUNCH_OVERRIDES=" + OneLine(c.EnvOverrides));
            sb.AppendLine("CLASSY_LAUNCH_SETTINGS=" + OneLine(c.LaunchSettings()));
            sb.AppendLine("CLASSY_LAUNCHER_ACTIVE=1");
            sb.AppendLine("WorkingDirectory=" + host.Repo);
            File.WriteAllText(dryOut, sb.ToString(), new System.Text.UTF8Encoding(false));
            Shutdown(0);
            return;
        }
        var w = new MainWindow(host, Arg("--tab") ?? "gfx");
        MainWindow = w;
        w.Show();
        host.Begin(w.Dispatcher);
        // --shot file.png [ms] [script]: saves the window as drawn (glass included) after a wait, then exits.
        if (at >= 0 && at + 1 < a.Length)
        {
            string file = a[at + 1];
            int wait = at + 2 < a.Length && int.TryParse(a[at + 2], out var ms) ? ms : 1500;
            string? script = at + 3 < a.Length ? a[at + 3] : null;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(wait) };
            t.Tick += async (_, _) =>
            {
                t.Stop();
                try
                {
                    if (script is not null) await Tools.Script.Run(w, script, file);
                    else Save(w, file);
                }
                catch (Exception ex) { File.WriteAllText(file + ".error.txt", ex.ToString()); }
                Shutdown(0);
            };
            t.Start();
        }
    }

    public static void Save(Window w, string file)
    {
        var root = (FrameworkElement)w.Content;
        var dpi = VisualTreeHelper.GetDpi(root);
        var rtb = new RenderTargetBitmap((int)Math.Round(root.ActualWidth * dpi.DpiScaleX), (int)Math.Round(root.ActualHeight * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        rtb.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        using var f = File.Create(file);
        enc.Save(f);
    }
}
