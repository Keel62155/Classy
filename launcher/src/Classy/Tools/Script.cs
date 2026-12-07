using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Classy.Tools;

/// <summary>
/// Scripted checks for screenshots: "hover:Name;wait:300;shot:a;press:Name;wait:500;shot:b;release;..."
/// Names are x:Name values or button text. Shots are saved next to the --shot file with the given suffix.
/// Pointer input is simulated through the engine's own entry points (no real mouse is moved).
/// </summary>
/// <summary>A window with its own script ops (op:name=arg): open a group, scroll, show a tab.</summary>
public interface IScriptHost { Task Op(string name, string arg); }

public static class Script
{
    public static async Task Run(Window w, string script, string file)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(file))!, stem = Path.GetFileNameWithoutExtension(file);
        foreach (var step in script.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = step.Split(':', 2);
            string op = kv[0], arg = kv.Length > 1 ? kv[1] : "";
            switch (op)
            {
                case "wait": await Task.Delay(int.Parse(arg)); break;
                case "shot": App.Save(w, Path.Combine(dir, $"{stem}-{arg}.png")); break;
                case "click": if (Find(w, arg) is Button b) b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); break;
                case "hover": Sim.Hover(w, Find(w, arg)); break;
                case "press": Sim.Press(w, Find(w, arg)); break;
                case "release": Sim.Release(w); break;
                case "leave": Sim.Hover(w, null); break;
                case "pick": { var nv = arg.Split('=', 2); if (Find(w, nv[0]) is Controls.GlassSelect gs) gs.SimPick(nv[1]); break; }
                case "highlight": { var nv = arg.Split('=', 2); if (Find(w, nv[0]) is Controls.GlassSelect gs) gs.SimHighlight(nv[1]); break; }
                case "select": { var nv = arg.Split('=', 2); if (Find(w, nv[0]) is Controls.GlassTabs gt) gt.Select(nv[1]); break; }
                case "op": { var nv = arg.Split('=', 2); if (w is IScriptHost h) await h.Op(nv[0], nv.Length > 1 ? nv[1] : ""); break; }
                // Real mouse messages posted to the window (the same WPF input path as a physical mouse, capture included;
                // the user's cursor does not move). Targets: an element name / button / label text, "text@dx,dy", or "x,y".
                case "mto": Mouse(w, 0x0200, arg); break;               // WM_MOUSEMOVE
                case "mdown": Mouse(w, 0x0201, arg); break;             // WM_LBUTTONDOWN
                case "mup": Mouse(w, 0x0202, arg); break;               // WM_LBUTTONUP
                case "mdrag":                                           // mdrag:from>to,steps,ms (button held)
                {
                    var parts = arg.Split('>', 2); var rest = parts[1].Split(',');
                    string to = string.Join(",", rest.Take(rest.Length - 2)); int steps = int.Parse(rest[^2]), ms = int.Parse(rest[^1]);
                    Point a = At(w, parts[0]), z = At(w, to);
                    for (int i = 1; i <= steps; i++) { Post(w, 0x0200, a + (z - a) * i / steps); await Task.Delay(ms); }
                    break;
                }
                case "burst": { var bs = arg.Split(',', 4); int n = int.Parse(bs[0]), every = int.Parse(bs[1]), first = bs.Length > 3 ? int.Parse(bs[3]) : 0; for (int i = 0; i < n; i++) { await Task.Delay(every); App.Save(w, Path.Combine(dir, $"{stem}-{bs[2]}{first + i:00}.png")); } break; }
            }
        }
        App.Save(w, file);
    }

    static bool down;
    static Point last;
    static void Mouse(Window w, int msg, string target)
    {
        if (target.Length > 0) last = At(w, target);
        if (msg == 0x0201) down = true; else if (msg == 0x0202) down = false;
        Post(w, msg, last);
    }

    /// <summary>A target's centre in window coordinates (DIPs).</summary>
    static Point At(Window w, string target)
    {
        double dx = 0, dy = 0;
        int at = target.LastIndexOf('@');
        if (at > 0) { var d = target[(at + 1)..].Split(','); dx = double.Parse(d[0]); dy = d.Length > 1 ? double.Parse(d[1]) : 0; target = target[..at]; }
        var xy = target.Split(',');
        if (xy.Length == 2 && double.TryParse(xy[0], out var x) && double.TryParse(xy[1], out var y)) return new Point(x + dx, y + dy);
        DependencyObject scope = w;
        int slash = target.IndexOf('/');
        if (slash > 0) { scope = Find(w, target[..slash]) ?? throw new InvalidOperationException("no scope " + target); target = target[(slash + 1)..]; }
        var e = (slash > 0 ? null : Find(scope, target)) ?? FindText(scope, target) ?? throw new InvalidOperationException("no target " + target);
        var c = e.TranslatePoint(new Point(e.ActualWidth / 2, e.ActualHeight / 2), w);
        return new Point(c.X + dx, c.Y + dy);
    }

    static void Post(Window w, int msg, Point dip)
    {
        last = dip;
        var src = (System.Windows.Interop.HwndSource)PresentationSource.FromVisual(w);
        var px = src.CompositionTarget.TransformToDevice.Transform(dip);
        int lp = ((int)Math.Round(px.Y) << 16) | ((int)Math.Round(px.X) & 0xFFFF);
        int wp = msg == 0x0202 ? 0 : (down || msg == 0x0201 ? 1 : 0); // MK_LBUTTON
        PostMessage(src.Handle, msg, wp, lp);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, nint wp, nint lp);

    /// <summary>The visible TextBlock whose text is <paramref name="text"/> (tab and option labels).</summary>
    public static FrameworkElement? FindText(DependencyObject root, string text)
    {
        if (root is TextBlock tb && tb.Text == text && tb.IsVisible) return tb;
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++) if (FindText(VisualTreeHelper.GetChild(root, i), text) is { } f) return f;
        return null;
    }

    public static FrameworkElement? Find(DependencyObject root, string name)
    {
        if (root is FrameworkElement fe && (fe.Name == name || (fe is ContentControl cc && cc.Content is string s && s == name))) return fe;
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++) if (Find(VisualTreeHelper.GetChild(root, i), name) is { } f) return f;
        if (root is Window win && win.Content is DependencyObject c) return Find(c, name);
        return null;
    }
}
