using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Classy.Gpu;

namespace Classy.Glass;

/// <summary>
/// One glass on screen (engine.ts GlassView). A control owns one, says what it is and how it moves (Step),
/// and what its lens is now (GetLens); the engine draws it.
/// </summary>
public abstract class GlassView
{
    /// <summary>The element the glass belongs to: its box, its scale, what a press lands on.</summary>
    public FrameworkElement Host { get; }
    /// <summary>Where the drawn glass is shown (a child of the host, filling it).</summary>
    public GlassSurface Surface { get; }
    public bool Dirty = true, Repaint, Visible = true;
    /// <summary>"one that swells is a button and takes the flash of a press; one that holds still (a card) is a surface."</summary>
    public bool IsButton;
    public double Grow = 1;
    public FrameworkElement? PressArea;
    /// <summary>A surface whose choices take GLOW's select light (false: it brings its own).</summary>
    public bool Choices = true;

    protected GlassView(FrameworkElement host, GlassSurface surface)
    {
        Host = host;
        Surface = surface;
    }

    /// <summary>Advances the view's own springs; true while it still moves.</summary>
    public abstract bool Step(double dt);
    /// <summary>The lens as it is now; refresh = sizes and colours are read again.</summary>
    public abstract Lens? GetLens(bool refresh);

    // the engine's own state for this view
    internal Lit? Lit;
    internal Flash? Flash;
    internal Picture? Back, Front, Around;
    /// <summary>What is left out of the picture of the surroundings: the host (default) or only the surface (a lens over its own track).</summary>
    public UIElement? AroundHides;
    /// <summary>Also left out of the picture of the page behind (a popup's surface and its control).</summary>
    public UIElement[]? AlsoHides;
    /// <summary>Called after the engine draws this view (a popup's surfaces cut themselves to their sides of the seam).</summary>
    public Action? Drawn;
    /// <summary>Takes this view's light of a press (LIGHT) instead of its own (a popup's surface while joined to its control).</summary>
    public GlassView? LightOf;
    internal GlassTarget? Target;
    internal double BackAt = -1e9, AroundAt = -1e9;
    internal Rect BackRegion, AroundRegion;
    internal double AroundReach, AroundW, AroundH, AroundLeft, AroundTop;
    internal bool AroundDue = true;
    internal float[]? Shown;
    internal int ShownW, ShownH;
    internal int PendingW, PendingH;
}

internal sealed class Lit
{
    public Spring Glow;
    public double X, Y;
    public bool Press;
}

internal sealed class Flash
{
    public Spring Glow, Spread;
    public double X, Y, Hold, Level, Small, Height;
    public bool By, Key, Choice, Halo, Brief;
}

/// <summary>
/// The glass engine for one window (engine.ts createEngine): one Direct3D 11 device and program, a frame
/// loop that runs only while something moves, the pointer's light, a press's flash, and the pictures of
/// the page each glass bends. Glass is drawn on the GPU, then read back into the surface's bitmap in one
/// batch per frame (WPF composes it like any image, and RenderTargetBitmap sees it).
/// </summary>
public sealed class GlassEngine
{
    static readonly Dictionary<Window, GlassEngine> engines = new();
    public static GlassEngine For(DependencyObject d)
    {
        var w = Window.GetWindow(d) ?? throw new InvalidOperationException("glass outside a window");
        if (!engines.TryGetValue(w, out var e)) engines[w] = e = new GlassEngine(w);
        return e;
    }

    /// <summary>The engine of the window <paramref name="d"/> is in, or null once it has left it (a page rebuilt
    /// under a control still sends it a mouse-leave): there is nothing of it left to draw.</summary>
    public static GlassEngine? Of(DependencyObject d) => Window.GetWindow(d) is { } w ? For(w) : null;

    readonly Window window;
    readonly GpuDevice gpu = GpuDevice.Shared;
    readonly List<GlassView> views = new();
    readonly Stopwatch clock = Stopwatch.StartNew();
    bool running;
    double last;
    // pointer (cursor light) and beam (the held pointer's light)
    double px, py, mix;
    bool pointerActive, pointerMoved, relit;
    bool beamDown;
    double bx, by;
    /// <summary>Something on the page changed (layout, scroll, a state): pictures of it are taken again.</summary>
    public int PageVersion;
    bool busy;
    /// <summary>Frames drawn and glass drawn (diagnostics).</summary>
    public long Frames, Draws, Captures;

    const double REPAINT_EVERY = 0.12, AROUND_EVERY = 0.4, AROUND_WAIT = 2.0, AROUND_SCALE = 0.5;

    GlassEngine(Window w)
    {
        window = w;
        w.PreviewMouseMove += (_, e) =>
        {
            var p = e.GetPosition(Root);
            px = p.X; py = p.Y;
            pointerActive = true;
            pointerMoved = true;
            if (beamDown) { bx = px; by = py; }
            Wake();
        };
        w.MouseLeave += (_, _) => { pointerActive = false; pointerMoved = true; Wake(); };
        w.PreviewMouseLeftButtonDown += (_, e) =>
        {
            var p = e.GetPosition(Root);
            bx = p.X; by = p.Y; beamDown = true;
            pointerMoved = true;
            FlashAt(e.OriginalSource as DependencyObject, p);
            Wake();
        };
        w.PreviewMouseLeftButtonUp += (_, _) => Lift();
        w.LostMouseCapture += (_, _) => { if (Mouse.LeftButton != MouseButtonState.Pressed) Lift(); };
        w.Deactivated += (_, _) => { if (Mouse.LeftButton != MouseButtonState.Pressed) Lift(); };
        w.StateChanged += (_, _) => { if (w.WindowState != WindowState.Minimized) InvalidateAll(); };
        w.SizeChanged += (_, _) => InvalidateAll();
    }

    void Lift()
    {
        if (!beamDown) return;
        beamDown = false;
        foreach (var v in views) { if (v.Lit is { } l) l.Press = false; if (v.Flash is { } f) f.By = false; }
        pointerMoved = true;
        Wake();
    }

    FrameworkElement Root => (FrameworkElement)window.Content;

    // Simulated pointer for scripted screenshots (Tools.Script): what the pointer is over, when set.
    DependencyObject? simOver;
    DependencyObject? Over => simOver ?? Mouse.DirectlyOver as DependencyObject;
    public void SimMove(Point p, DependencyObject? over) { px = p.X; py = p.Y; pointerActive = over is not null; pointerMoved = true; simOver = over; if (beamDown) { bx = px; by = py; } Wake(); }
    public void SimDown(Point p, DependencyObject over) { simOver = over; bx = p.X; by = p.Y; beamDown = true; pointerMoved = true; FlashAt(over, p); Wake(); }
    public void SimUp() { Lift(); }
    public Point CentreOf(FrameworkElement e) => e.TransformToAncestor(Root).Transform(new Point(e.ActualWidth / 2, e.ActualHeight / 2));

    public void Add(GlassView v) { if (!views.Contains(v)) views.Add(v); v.Dirty = true; Wake(); }
    public void Remove(GlassView v) { views.Remove(v); v.Target?.Dispose(); v.Back?.Dispose(); v.Front?.Dispose(); v.Around?.Dispose(); v.Target = null; v.Back = v.Front = v.Around = null; v.Surface.Hide(); }
    public void InvalidateAll() { PageVersion++; foreach (var v in views) v.Dirty = true; Wake(); }
    /// <summary>The page behind the glass changed (a scroll, a state): pictures are taken again, sizes are not read again.</summary>
    public void PageChanged() { PageVersion++; foreach (var v in views) v.Repaint = true; Wake(); }

    public void Wake()
    {
        if (running) return;
        running = true;
        last = 0;
        CompositionTarget.Rendering += OnRendering;
    }

    void Sleep()
    {
        running = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    void OnRendering(object? sender, EventArgs e)
    {
        // Minimised: nothing is drawn and the GPU rests (the loop wakes again when the window comes back).
        if (window.WindowState == WindowState.Minimized || !window.IsVisible) { Sleep(); return; }
        Frame();
    }

    readonly List<GlassView> drawn = new();

    void Frame()
    {
        Frames++;
        double now = clock.Elapsed.TotalSeconds;
        double dt = last > 0 ? Math.Min(now - last, 1 / 30.0) : 1 / 60.0;
        last = now;
        double target = pointerActive ? 1 : 0, before = mix;
        mix += (target - mix) * Math.Min(1, dt * 6);
        if (Math.Abs(mix - target) < 0.002) mix = target;
        bool relight = pointerMoved || mix != before;
        pointerMoved = false;
        bool run = mix != target;
        busy = run;
        drawn.Clear();
        foreach (var v in views.ToArray())
        {
            bool moving = v.Step(dt);
            ApplyGrow(v);
            bool lit = StepLight(v, dt);
            bool flashing = StepFlash(v, dt);
            if (moving || lit || flashing) run = busy = true;
            v.Visible = IsShown(v);
            if (!v.Visible) continue;
            bool again = v.Repaint;
            if (moving || lit || flashing || v.Dirty || again || relight)
            {
                bool refresh = v.Dirty;
                v.Dirty = false;
                v.Repaint = false;
                if (Draw(v, refresh, refresh || again, now)) drawn.Add(v);
            }
        }
        // One wait for the GPU per frame: every glass drawn on it is read back together.
        foreach (var v in drawn) v.Target!.QueueRead();
        foreach (var v in drawn) { v.Surface.Show(v.Target!, v.PendingW, v.PendingH); v.Drawn?.Invoke(); }
        Draws += drawn.Count;
        if (relit) run = true;
        relit = false;
        if (!run)
        {
            // Pictures of the surroundings that waited while something moved are taken now that all is still.
            bool more = false;
            foreach (var v in views)
                if (v.AroundDue && v.Visible && v.Around is not null) { v.Repaint = true; more = true; }
            if (!more) Sleep();
        }
    }

    void ApplyGrow(GlassView v)
    {
        var h = v.Host;
        if (h.RenderTransform is not ScaleTransform st || st.IsFrozen)
        {
            h.RenderTransformOrigin = new Point(0.5, 0.5);
            h.RenderTransform = st = new ScaleTransform();
        }
        if (st.ScaleX != v.Grow) { st.ScaleX = v.Grow; st.ScaleY = v.Grow; }
    }

    /// <summary>On screen: shown, and inside every scroll viewport around it.</summary>
    bool IsShown(GlassView v)
    {
        var h = v.Host;
        if (!h.IsVisible || h.ActualWidth < 2 || h.ActualHeight < 2) return false;
        if (!Root.IsAncestorOf(h)) return false;
        var box = h.TransformToAncestor(Root).TransformBounds(new Rect(0, 0, h.ActualWidth, h.ActualHeight));
        for (DependencyObject? a = VisualTreeHelper.GetParent(h); a is not null && a != Root; a = VisualTreeHelper.GetParent(a))
        {
            if (a is ScrollContentPresenter sp)
            {
                var clip = sp.TransformToAncestor(Root).TransformBounds(new Rect(0, 0, sp.ActualWidth, sp.ActualHeight));
                if (!clip.IntersectsWith(box)) return false;
            }
        }
        return box.IntersectsWith(new Rect(0, 0, Root.ActualWidth, Root.ActualHeight));
    }

    // ------------------------------------------------------------------ light of a press (LIGHT)
    bool StepLight(GlassView v, double dt)
    {
        var s = v.Lit;
        if (s is null) return false;
        double target = K.Light.on && s.Press ? K.Light.press : 0;
        return K.Step(ref s.Glow, target, s.Press
            ? new SpringTune(2 * Math.PI / Math.Max(K.Light.rise, 0.01), K.Clamp(1 - K.Light.riseBounce, 0.05, 1))
            : new SpringTune(2 * Math.PI / Math.Max(K.Light.fade, 0.01), 1), dt);
    }

    /// <summary>The held pointer is on this glass: inside its body, and on its host.</summary>
    bool Under(GlassView v, Lens m)
    {
        if (Math.Abs(bx - m.ScreenX - m.BodyX) > m.Hx || Math.Abs(by - m.ScreenY) > m.Hy) return false;
        return Over is DependencyObject d && (d == v.Host || v.Host.IsAncestorOf(d)) && v.Host.IsEnabled;
    }

    /// <summary>"A press belongs to the innermost glass under it: a button on a card lights up, the card does not."</summary>
    bool Innermost(GlassView v)
    {
        foreach (var o in views)
            if (o != v && o.Visible && o.Host != v.Host && v.Host.IsAncestorOf(o.Host) && o.Lit is { } && Over is DependencyObject d && (d == o.Host || o.Host.IsAncestorOf(d)))
                return false;
        return true;
    }

    static double[]? ShineOf(Lit lit, Lens m)
    {
        double shine = K.Light.on && m.PointerLight ? K.Clamp(lit.Glow.X) : 0;
        if (shine <= 0) return null;
        double pageL = K.Luminance(m.Surface);
        double side = Math.Max(m.Hx, m.Hy);
        double span = K.Clamp(K.Light.size * 2 * side, K.Light.sizeMin, Math.Max(K.Light.sizeMin, K.Light.sizeMax));
        return [lit.X, lit.Y, span, shine * K.Clamp(K.Lerp(K.Light.strengthDark, K.Light.strength, K.Smooth(0.25, 0.6, pageL)))];
    }

    // ------------------------------------------------------------------ a press's flash (GLOW)
    void FlashAt(DependencyObject? source, Point p)
    {
        if (source is null) return;
        GlassView? hit = null;
        foreach (var v in views)
        {
            if (!v.IsButton || !v.Host.IsEnabled) continue;
            var area = v.PressArea ?? v.Host;
            if (!(source == area || area.IsAncestorOf(source))) continue;
            if (hit is null || hit.Host.IsAncestorOf(v.Host)) hit = v;
        }
        if (hit is null) return;
        var f = Flash(hit, p);
        f.By = true;
    }

    /// <summary>Light on this glass at this point (window DIPs), or at its centre.</summary>
    internal Flash Flash(GlassView v, Point? at, bool brief = false)
    {
        var f = v.Flash ??= new Flash();
        var host = v.Host;
        var c = host.TransformToAncestor(Root).Transform(new Point(host.ActualWidth / 2, host.ActualHeight / 2));
        if (f.Glow.X < 0.08) f.Spread = default;
        f.X = at is null ? 0 : K.Clamp(at.Value.X - c.X, -host.ActualWidth / 2, host.ActualWidth / 2);
        f.Y = at is null ? 0 : K.Clamp(at.Value.Y - c.Y, -host.ActualHeight / 2, host.ActualHeight / 2);
        f.Choice = false;
        f.Halo = false;
        f.Brief = brief;
        f.Height = host.ActualHeight;
        f.Small = 1 - K.Smooth(2, 2.4, host.ActualWidth / Math.Max(f.Height, 1));
        var tune = Tune(f);
        f.Level = Math.Min(Math.Max(f.Glow.X, 0) + 1, tune.stack);
        f.Hold = tune.hold;
        Wake();
        return f;
    }

    /// <summary>engine.light(view): a glass lit once by itself, as by a press at its centre.</summary>
    public void Light(GlassView v, bool brief = false) => Flash(v, null, brief);

    /// <summary>engine.lit(view): a light (a press's, or one Light gave it) is still on this glass.</summary>
    public bool IsLit(GlassView v) => (v.Lit is { } l && l.Glow.X > 0.001) || (v.Flash is { } f && (f.Glow.X > 0.004 || f.Hold > 0 || f.By));

    static K.Glow Tune(Flash f) => f.Brief ? K.Glow.Mix(f.Small).Brief() : K.Glow.Mix(f.Small);

    bool StepFlash(GlassView v, double dt)
    {
        var f = v.Flash;
        if (f is null) return false;
        bool lit = f.By || f.Key || f.Hold > 0;
        bool holding = f.Hold > 0;
        f.Hold = Math.Max(0, f.Hold - dt);
        var tune = Tune(f);
        bool a = K.Step(ref f.Glow, lit ? f.Level : 0, new SpringTune(lit ? tune.riseSpeed : tune.fadeSpeed, 1), dt);
        bool b = K.Step(ref f.Spread, lit || f.Glow.X > 0.004 ? 1 : 0, new SpringTune(tune.spreadSpeed, 1), dt);
        return holding || a || (b && f.Glow.X > 0.004);
    }

    GlowSpot? FlashOf(GlassView v)
    {
        var f = v.Flash;
        if (f is null || f.Glow.X <= 0.004) return null;
        var tune = Tune(f);
        double k = Math.Max(0.5, v.Grow);
        double far = K.Clamp(f.Spread.X);
        double reach = f.Choice ? tune.selectReach + tune.selectSpread * far : tune.reach + tune.spread * far;
        return new GlowSpot { X = f.X / k, Y = f.Y / k, R = f.Height * reach, Amount = Math.Max(0, f.Glow.X) * tune.amount, Blob = 1, Halo = f.Halo ? 1 : 0, HaloAmount = f.Halo ? tune.halo : 0 };
    }

    // ------------------------------------------------------------------ drawing (engine.ts draw)
    readonly List<(string name, float[] v)> sent = new();
    void Set(string name, params double[] v) => sent.Add((name, Array.ConvertAll(v, x => (float)x)));

    bool Draw(GlassView v, bool refresh, bool repaint, double now)
    {
        var m = v.GetLens(refresh);
        if (m is null || m.Width < 2 || m.Height < 2)
        {
            v.Surface.Hide();
            v.Shown = null;
            return false;
        }
        var dpi = VisualTreeHelper.GetDpi(Root);
        double dpr = Math.Min(dpi.DpiScaleX, 2);
        int devW = Math.Max(2, (int)Math.Round(m.Width * dpr));
        int devH = Math.Max(2, (int)Math.Round(m.Height * dpr));
        double unit = m.Unit;
        var r = m.Refraction;
        bool fresh = true;
        // the canvas box on the page, where the host rests (its scale taken out, as the kit measures it)
        var host = v.Host;
        var centre = host.TransformToAncestor(Root).Transform(new Point(host.ActualWidth / 2, host.ActualHeight / 2));
        var region = new Rect(centre.X - host.ActualWidth / 2 + m.Left, centre.Y - host.ActualHeight / 2 + m.Top, m.Width, m.Height);
        m.ScreenX = centre.X + m.ScreenDx;
        m.ScreenY = centre.Y + m.ScreenDy;
        bool fronted = false;
        if (r is not null && m.Layers is not null)
        {
            bool sized = v.Back is not null && v.Back.Width == devW && v.Back.Height == devH;
            if (!sized || (repaint && now - v.BackAt >= REPAINT_EVERY) || refresh)
            {
                var (bp, fp) = m.Layers.Paint(devW, devH, dpr);
                v.Back ??= new Picture(gpu, true);
                v.Back.Upload(bp, devW, devH, devW * 4);
                if (fp is not null) { v.Front ??= new Picture(gpu, false); v.Front.Upload(fp, devW, devH, devW * 4); }
                v.BackAt = now;
                Captures++;
                fresh = false;
            }
            fronted = v.Front is not null;
        }
        else if (r is not null)
        {
            bool sized = v.Back is not null && v.Back.Width == devW && v.Back.Height == devH;
            bool moved = region != v.BackRegion;
            bool aged = now - v.BackAt >= REPAINT_EVERY;
            if (!sized || moved || (repaint && aged))
            {
                v.Back ??= new Picture(gpu, true);
                var px = Backdrop.Capture(Root, Hides(v, host), region, dpr, m.Surface, out int w, out int h);
                v.Back.Upload(px, w, h, w * 4);
                v.BackAt = now;
                v.BackRegion = region;
                Captures++;
                fresh = false;
            }
        }
        sent.Clear();
        // The surroundings, for the reflection (only clear glass mirrors)
        double clear = r is not null ? K.Clamp((1 - r.Frost) / 0.4) : 0;
        double mirror = m.Strength * Math.Max(0, m.Tune?.Mirror ?? 1) * clear;
        bool reflects = mirror > 1e-3 && m.ReflectionHeight is not null;
        if (reflects)
        {
            double reach = K.Clamp(m.ReflectionHeight!.Value * K.Mirror.reach, K.Mirror.reachMin, Math.Max(K.Mirror.reachMin, K.Mirror.reachMax));
            int aw = Math.Max(2, (int)Math.Ceiling((m.Width + 2 * reach) * AROUND_SCALE));
            int ah = Math.Max(2, (int)Math.Ceiling((m.Height + 2 * reach) * AROUND_SCALE));
            if (refresh || v.AroundW != aw || v.AroundH != ah || v.AroundReach != reach) v.AroundDue = true;
            if (v.AroundDue && v.Around is not null && busy && now - v.AroundAt < AROUND_WAIT) { /* waits for all to be still */ }
            else if (v.AroundDue && v.Around is not null && now - v.AroundAt < AROUND_EVERY) { /* its turn comes */ }
            else if (v.AroundDue)
            {
                v.AroundDue = false;
                var around = new Rect(region.X - reach, region.Y - reach, aw / AROUND_SCALE, ah / AROUND_SCALE);
                v.Around ??= new Picture(gpu, true);
                var px = Backdrop.Capture(Root, v.AroundHides is { } hid ? [hid, .. (v.AlsoHides ?? [])] : Hides(v, host), around, AROUND_SCALE, m.Surface, out int w, out int h);
                v.Around.Upload(px, w, h, w * 4);
                v.AroundAt = now;
                v.AroundW = aw; v.AroundH = ah; v.AroundReach = reach;
                v.AroundLeft = m.Left; v.AroundTop = m.Top;
                Captures++;
                fresh = false;
            }
            Set("uAroundBox", (v.AroundLeft - m.Left - v.AroundReach) / unit, (v.AroundTop - m.Top - v.AroundReach) / unit, v.AroundW / AROUND_SCALE / unit, v.AroundH / AROUND_SCALE / unit);
            Set("uAroundScale", AROUND_SCALE * unit);
            Set("uReach", reach / unit);
        }
        else
        {
            Set("uAroundBox", 0, 0, 1, 1);
            Set("uAroundScale", 1);
            Set("uReach", 0);
        }
        Set("uTextured", r is not null ? 1 : 0);
        Set("uRefract", r?.Refract ?? 0);
        Set("uMag", r?.Magnify ?? 0);
        Set("uDisp", r?.Dispersion ?? 0);
        Set("uBlurCenter", r?.BlurCenter ?? 0);
        Set("uBlurEdge", r?.BlurEdge ?? 0);
        // "Blur level follows screen density (reference: 2.27 device px per design unit)."
        Set("uBlurShift", Math.Log2(Math.Max(unit * dpr / 2.27, 1e-3)));
        Set("uFrost", r?.Frost ?? 0);
        Set("uBackSkip", 0);
        Set("uFrostBlur", Math.Max(0, r?.Blur ?? 0) / unit);
        Set("uFrostMix", K.Clamp(r?.BlurMix ?? 1));
        double radial = Math.Max(0, r?.Radial ?? 0);
        Set("uRadial", radial * Root.ActualWidth / unit, radial * Root.ActualHeight / unit);
        Set("uBezel", 0, 0, 1, 0);
        Set("uBezelShine", 0);
        Set("uCssPx", 1 / unit);
        Set("uSize", devW, devH);
        Set("uUnit", unit * dpr);
        Set("uDevicePx", 1 / (unit * dpr));
        Set("uCenter", m.Cx / unit, m.Cy / unit);
        Set("uHalf", Math.Max(m.Hx / unit, 0.5), Math.Max(m.Hy / unit, 0.5));
        double radius = Math.Max(0, Math.Min(m.Radius, Math.Min(m.Hx - 0.5, m.Hy - 0.5)) / unit);
        Set("uRadius", radius);
        double band = r is not null ? (double.IsNaN(m.Band) ? 0 : m.Band) : 0;
        Set("uBand", band);
        double Field(double corner) => Math.Min(Math.Max(corner, band), Math.Max(0, (Math.Min(m.Hx, m.Hy) - 0.5) / unit));
        Set("uFieldRadius", Field(radius));
        var each = m.Corners is { } cs ? Array.ConvertAll(cs, c => Math.Max(0, Math.Min(c, Math.Min(m.Hx - 0.5, m.Hy - 0.5)) / unit)) : [radius, radius, radius, radius];
        Set("uCorners", each);
        Set("uFieldCorners", Field(each[0]), Field(each[1]), Field(each[2]), Field(each[3]));
        Set("uBodyX", m.BodyX / unit);
        Set("uDrop", (m.Droplet?.x ?? 0) / unit, (m.Droplet?.r ?? 0) / unit, (m.Droplet?.k ?? 0) / unit);
        Set("uDropCount", 0);
        var blob = m.Blob;
        Set("uBlob", (blob?.X ?? 0) / unit, (blob?.Y ?? 0) / unit, (blob?.Hx ?? 0) / unit, (blob?.Hy ?? 0) / unit);
        Set("uBlobShape", (blob?.R ?? 0) / unit, (blob?.K ?? 0) / unit);
        Set("uBlobNeck", (blob?.Neck?.x ?? 0) / unit, (blob?.Neck?.w ?? 0) / unit);
        Set("uBlobFade", blob?.Fade?.amount ?? 0, blob?.Fade?.reach ?? 0.5);
        var mat = blob?.Material;
        Set("uBlobMat", K.Clamp(mat?.Frost ?? 0), Math.Max(0, mat?.Blur ?? 0) / unit, Math.Max(0.05, mat?.BendCurve ?? 1.6), 0.35 * Math.Max(0.05, mat?.BendDepth ?? 1));
        Set("uBlobLine", Math.Max(0, mat?.BorderWidth ?? 0) / unit, K.Clamp(mat?.BorderAlpha ?? 0), mat is not null ? 1 : 0, K.Clamp(mat?.BorderShade ?? 1));
        var look = mat?.Color ?? m.Color;
        Set("uBlobLook", look[0], look[1], look[2], Math.Max(0, mat?.Saturation ?? m.Tune?.Saturation ?? 1));
        Set("uBevel", Math.Max(m.Bevel, 2));
        var k = m.Tune ?? new Tune();
        Set("uRim", 0.55 * m.Strength * (k.Rim ?? 1));
        Set("uCaustic", 0.08 * m.Strength * (k.Caustic ?? 1));
        Set("uInner", 0.1 * m.Strength * (k.Inner ?? 1));
        Set("uTopRefl", 0.3 * m.Strength * (k.Reflection ?? 1));
        Set("uTopBase", 0.02 * m.Strength * (k.Reflection ?? 1));
        Set("uRimWidth", Math.Max(0.05, k.RimWidth ?? 1));
        Set("uFresnel", 0.02 * (k.Fresnel ?? 1));
        double reached = m.ReflectionHeight is { } rh ? K.Clamp(rh * K.Mirror.reach, K.Mirror.reachMin, Math.Max(K.Mirror.reachMin, K.Mirror.reachMax)) : 0;
        double deep = Math.Max(0.01, K.Mirror.depth) * Math.Max(1, Math.Min(Math.Min(m.Hx, m.Hy), reached > 0 ? reached : double.PositiveInfinity)) / unit;
        Set("uMirror", K.Clamp(K.Mirror.line) * mirror, K.Mirror.band * mirror, deep, K.Clamp(K.Mirror.dim));
        Set("uSoft", Math.Max(0, K.Mirror.soft) * reached / unit);
        double shares = Math.Max(K.Mirror.near + K.Mirror.mid + K.Mirror.far, 1e-3);
        Set("uSeen", K.Mirror.near / shares, K.Mirror.mid / shares, K.Mirror.far / shares, Math.Max(0, K.Mirror.gain));
        Set("uBounce", Math.Max(0, K.Mirror.bounce), K.Clamp(K.Mirror.tint) * clear);
        Set("uFall", Math.Max(0.05, K.Mirror.fall));
        Set("uUnder", Math.Max(0, K.Mirror.under), Math.Max(K.Mirror.under + 1e-3, K.Mirror.underFull));
        Set("uBendCurve", Math.Max(0.05, k.BendCurve ?? 1.6));
        Set("uEdgeBand", 0.35 * Math.Max(0.05, k.BendDepth ?? 1));
        Set("uSaturation", Math.Max(0, k.Saturation ?? 1));
        Set("uFrostEdge", Math.Max(0.05, k.FrostEdge ?? 1));
        Set("uShadow", m.Shadow * m.Strength);
        Set("uShadowSoft", m.ShadowSoftness);
        Set("uShadowOffset", m.ShadowOffset);
        Set("uShadowFlush", m.ShadowFlush ? 1 : 0);
        Set("uSurface", m.Surface);
        Set("uColor", m.Color);
        Set("uEdgeClear", m.EdgeClear);
        Set("uBorder", m.Border ?? m.Color);
        double outlined = m.Outline is { } ol && ol.alpha > 0 ? Math.Max(0, ol.width) : 0;
        Set("uBorderWidth", m.Border is not null ? (Math.Max(0, m.BorderWidth ?? 1) + outlined) / unit : 0);
        var oc = m.Outline?.color ?? m.Color;
        Set("uOutline", oc[0], oc[1], oc[2], outlined > 0 ? K.Clamp(m.Outline!.Value.alpha) : 0);
        Set("uOutlineWidth", outlined / unit);
        Set("uBorderAlpha", K.Clamp(m.BorderAlpha));
        // aimOf: the cursor light, in half-degree steps; from straight up while it is off
        double lightMix = m.CursorLight ? mix : 0;
        double dx = px - m.ScreenX, dy = py - m.ScreenY;
        double aim = lightMix > 0 && Math.Sqrt(dx * dx + dy * dy) > 0.5 ? Math.Round(Math.Atan2(dy, dx) * (360 / Math.PI)) * Math.PI / 360 : -Math.PI / 2;
        Set("uLightDir", Math.Cos(aim), Math.Sin(aim));
        Set("uLightMix", lightMix);
        var glow = m.Glow ?? FlashOf(v);
        Set("uGlow", (glow?.X ?? 0) / unit, (glow?.Y ?? 0) / unit, (glow?.R ?? 0) / unit, Math.Max(0, glow?.Amount ?? 0));
        Set("uGlowHalo", glow is { Halo: > 0 } ? (glow.Halo == 2 && blob is not null ? 2 : 1) : 0, K.Clamp(glow?.HaloAmount ?? 0));
        Set("uGlowBlob", K.Clamp(glow?.Blob ?? 1));
        // pointer light (LIGHT)
        if (K.Light.on && m.PointerLight && v.LightOf is null)
        {
            var lit = v.Lit ??= new Lit();
            bool press = lit.Press || (beamDown && Under(v, m) && Innermost(v));
            if (press != lit.Press)
            {
                relit = true;
                if (press) { lit.X = bx - m.ScreenX; lit.Y = by - m.ScreenY; }
            }
            lit.Press = press;
        }
        var light = (v.LightOf ?? v).Lit is { } l2 && m.PointerLight ? ShineOf(l2, m) : null;
        if (light is not null) Set("uLight", light[0] / unit, light[1] / unit, light[2] / unit, light[3]);
        else Set("uLight", 0, 0, 1, 0);
        Set("uNearCount", 0);
        Set("uFrostPass", 0, 1, 0, 0);
        // "The same layers and the same uniforms as the frame on the canvas: nothing to draw."
        var flat = Flatten();
        if (fresh && v.Shown is not null && v.ShownW == devW && v.ShownH == devH && flat.AsSpan().SequenceEqual(v.Shown)) return false;
        v.Shown = flat;
        v.ShownW = devW; v.ShownH = devH;
        var prog = gpu.Glass;
        prog.Clear();
        foreach (var (name, val) in sent) prog.Set(name, val);
        v.Target ??= new GlassTarget(gpu, false);
        v.Target.Ensure(devW, devH);
        prog.Draw(v.Target.Target, devW, devH, r is not null ? v.Back : null, fronted ? v.Front : null, reflects ? v.Around : null, null, null);
        v.PendingW = devW; v.PendingH = devH;
        v.Surface.Box = new Rect(m.Left, m.Top, m.Width, m.Height);
        return true;
    }

    static UIElement[] Hides(GlassView v, UIElement host) => v.AlsoHides is { } more ? [host, .. more] : [host];

    float[] Flatten()
    {
        int n = 0;
        foreach (var s in sent) n += s.v.Length;
        var a = new float[n];
        int i = 0;
        foreach (var s in sent) { s.v.CopyTo(a, i); i += s.v.Length; }
        return a;
    }
}

/// <summary>Pictures of the page behind and around a glass: the window as it is drawn, without the glass's own host.</summary>
public static class Backdrop
{
    public static byte[] Capture(FrameworkElement root, UIElement[] hide, Rect region, double scale, double[] surface, out int w, out int h)
    {
        w = Math.Max(2, (int)Math.Ceiling(region.Width * scale - 1e-6));
        h = Math.Max(2, (int)Math.Ceiling(region.Height * scale - 1e-6));
        var was = Array.ConvertAll(hide, e => e.Opacity);
        foreach (var e in hide) e.Opacity = 0;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            // the surface's colour first, as the kit fills the picture with it before painting the page
            var fill = new SolidColorBrush(Color.FromRgb((byte)Math.Round(surface[0] * 255), (byte)Math.Round(surface[1] * 255), (byte)Math.Round(surface[2] * 255)));
            dc.DrawRectangle(fill, null, new Rect(0, 0, region.Width, region.Height));
            dc.PushTransform(new TranslateTransform(-region.X, -region.Y));
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, root.ActualWidth, root.ActualHeight), ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, root.ActualWidth, root.ActualHeight) },
                null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            dc.Pop();
        }
        var rtb = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(dv);
        for (int i = 0; i < hide.Length; i++) hide[i].Opacity = was[i];
        var px = new byte[w * h * 4];
        rtb.CopyPixels(px, w * 4, 0);
        return px;
    }
}
