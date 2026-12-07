using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Classy.Gpu;

namespace Classy.Glass;

// Ported from Liquid Glass UI (bilalgursen/liquid-glass, MIT): controls/glass/runtime.ts, physics.ts, draw.ts,
// tokens.ts. The kit draws its switch knob and slider thumb with this second, smaller glass: each control
// paints two layers (what lies under the glass, and over it) and gives one lens; the shader (its FRAGMENT,
// cross-compiled to shaders\control.ps.cso by tools\convert-shader.ps1 -Name control) bends the layer under it.

/// <summary>physics.ts LensState: every length in design units.</summary>
public sealed class ControlLens
{
    public double X, Y, Hx, Hy, Radius, Bevel, Refract, Mag, Disp, BlurCenter, BlurEdge, Frost, Rim, Caustic, Inner, TopRefl,
        ShadowOpacity, ShadowSoftness, ShadowOffset, StretchX = 1, StretchY = 1, ShiftX;
    public Color? FrostCenter, FrostEdge;
    public bool Visible = true;
}

/// <summary>physics.ts GlassOptics.</summary>
public sealed record GlassOptics(double Refraction, double RestRefraction, double BevelWidth, double CornerRadius, double Magnification,
    double Dispersion, double BlurCenter, double BlurEdge, double FrostBlur, double RimIntensity, double TopReflection, double InnerShading,
    double CausticStrength, double ShadowOpacity, double ShadowSoftness, double ShadowOffset)
{
    /// <summary>"Defaults of the hero slider (params.ts)."</summary>
    public static readonly GlassOptics Slider = new(37, 6, 62, 126, 0, 0.12, 0.35, 2.2, 4, 0.55, 0.3, 0.1, 0.08, 0.12, 34, 22);

    /// <summary>draw.ts scaleOptics: "Scales the slider's spatial optics (designed for a 120-unit lens) to another lens height."</summary>
    public GlassOptics Scale(double k) => this with
    {
        Refraction = Refraction * k, RestRefraction = RestRefraction * k, BevelWidth = BevelWidth * k,
        ShadowSoftness = ShadowSoftness * k, ShadowOffset = ShadowOffset * k,
    };
}

public static class ControlPhysics
{
    /// <summary>"The slider's press spring: pressSpeed 16, pressBounce 0.4."</summary>
    public const double PressOmega = 16, PressZeta = 0.6;

    static double Lerp(double a, double b, double t) => a + (b - a) * t;
    public static double Saturate(double v) => Math.Max(0, Math.Min(1, v));

    /// <summary>physics.ts stepSpring: "Damped spring toward target (omega = speed, zeta = damping ratio; 1 = critical)."</summary>
    public static bool Step(ref Spring s, double target, double omega, double zeta, double dt)
    {
        double d = s.X - target;
        if (zeta > 0.9995)
        {
            double b = s.V + omega * d, e = Math.Exp(-omega * dt);
            s.X = target + (d + b * dt) * e;
            s.V = (s.V - omega * b * dt) * e;
        }
        else
        {
            double wd = omega * Math.Sqrt(1 - zeta * zeta), b = (s.V + zeta * omega * d) / wd, e = Math.Exp(-zeta * omega * dt);
            double cos = Math.Cos(wd * dt), sin = Math.Sin(wd * dt), x = (d * cos + b * sin) * e;
            s.X = target + x;
            s.V = e * wd * (b * cos - d * sin) - zeta * omega * x;
        }
        bool settled = Math.Abs(s.X - target) < 5e-4 * Math.Max(1, Math.Abs(target)) && Math.Abs(s.V) < 0.005;
        if (settled) { s.X = target; s.V = 0; }
        return !settled;
    }

    /// <summary>physics.ts pressedLens: "Morph between a small resting pill and the big pressed lens (engine applyPress)."</summary>
    public static ControlLens PressedLens(double press, Size rest, Size lens, double frostAtRest, GlassOptics o)
    {
        double p = Math.Max(-0.12, Math.Min(1.15, press)), pc = Saturate(press);
        double hx = Lerp(rest.Width / 2, lens.Width / 2, p), hy = Lerp(rest.Height / 2, lens.Height / 2, p);
        double frost = frostAtRest * (1 - pc), clear = 1 - frost;
        return new ControlLens
        {
            Hx = hx, Hy = hy,
            Radius = Math.Min(Lerp(rest.Height / 2, o.CornerRadius, pc), Math.Min(hx, hy) - 1),
            Bevel = Math.Max(Lerp(rest.Height * 0.42, o.BevelWidth, pc), 2),
            Refract = Lerp(o.RestRefraction, o.Refraction, pc) * Lerp(0.06, 1, clear),
            Mag = o.Magnification * pc,
            Disp = o.Dispersion * clear,
            BlurCenter = Lerp(o.BlurCenter, o.FrostBlur, frost),
            BlurEdge = Lerp(o.BlurEdge, o.FrostBlur, frost),
            Frost = frost,
            Rim = o.RimIntensity * Lerp(0.04, 1, clear),
            Caustic = o.CausticStrength * clear,
            Inner = o.InnerShading * clear,
            TopRefl = o.TopReflection * clear,
            ShadowOpacity = o.ShadowOpacity * Lerp(0.55, 1, pc) * clear,
            ShadowSoftness = o.ShadowSoftness * Lerp(0.6, 1, pc),
            ShadowOffset = o.ShadowOffset * Lerp(0.5, 1, pc),
        };
    }

    /// <summary>draw.ts drawTrack: "flat inactive pill plus a flat accent fill ending at fillEnd" (DIPs).</summary>
    public static void DrawTrack(DrawingContext dc, double x, double y, double length, double height, double fillEnd, Brush track, Brush accent, double fillOpacity = 1)
    {
        double r = Math.Max(0, Math.Min(height / 2, Math.Min(length / 2, height / 2)));
        dc.DrawRoundedRectangle(track, null, new Rect(x, y - height / 2, Math.Max(length, 0), height), r, r);
        double end = Math.Max(x + height, fillEnd);
        if (fillEnd <= x || fillOpacity <= 0) return;
        dc.PushOpacity(fillOpacity);
        double w = end - x;
        double rr = Math.Max(0, Math.Min(height / 2, Math.Min(w / 2, height / 2)));
        dc.DrawRoundedRectangle(accent, null, new Rect(x, y - height / 2, w, height), rr, rr);
        dc.Pop();
    }
}

/// <summary>tokens.ts glassTokens.dark (the mock-up's &lt;html data-theme="dark"&gt;).</summary>
public static class ControlTokens
{
    static SolidColorBrush B(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
    public static readonly Color Surface = Color.FromRgb(0x17, 0x18, 0x1c);
    public static readonly Brush Track = B(0x34, 0x35, 0x3b), Accent = B(0x32, 0x91, 0xFF);
    public static readonly Color FrostCenter = Color.FromRgb(0x2a, 0x2c, 0x31), FrostEdge = Color.FromRgb(0x1c, 0x1d, 0x21);
    /// <summary>"The resting knob stays a white pill in both themes."</summary>
    public static readonly Color PillCenter = Colors.White, PillEdge = Color.FromRgb(0xe9, 0xeb, 0xef);
}

/// <summary>
/// One control's glass (runtime.ts View + GlassViewSpec): a canvas of Width x Height DIPs placed at
/// (Left, Top) from the host's top-left, Unit DIPs per design unit. Step advances the control's springs;
/// Draw paints the layer beneath the glass (canvas DIPs) and returns the lens.
/// </summary>
public abstract class ControlGlassView
{
    public FrameworkElement Host { get; }
    public GlassSurface Surface { get; } = new();
    public double Width, Height, Left, Top, Unit;
    public bool CursorLight = true;

    protected ControlGlassView(FrameworkElement host) { Host = host; }

    public abstract bool Step(double dt);
    public abstract ControlLens Draw(DrawingContext bg);

    /// <summary>Something the drawing reads changed: drawn again on the next frame.</summary>
    public void Invalidate() { Dirty = true; ControlGlass.Wake(); }

    /// <summary>A press on the control at this point (host DIPs): lights the glass there if it lands on it (LIGHT).</summary>
    public void PressAt(Point inHost) { beam = inHost; beamDown = true; ControlGlass.Wake(); }
    public void Release() { beamDown = false; light.Press = false; ControlGlass.Wake(); }
    /// <summary>Space / Enter held on the focused control: lights the glass from its centre.</summary>
    public void KeyLight(bool held) { if (held && !light.Key && !light.Press) light.X = light.Y = 0; light.Key = held; ControlGlass.Wake(); }

    // runtime state
    internal bool Dirty = true;
    internal Picture? Back;
    internal GlassTarget? Target;
    internal RenderTargetBitmap? Layer;
    internal byte[]? Pixels;
    internal int DevW, DevH;
    internal double LensX, LensY, LensHx, LensHy, Aim = 9999, LightMix;
    internal double[] LightDir = [0, -1], LightU = [0, 0, 1, 0];
    internal ControlLens? Lens;
    internal Point beam;
    internal bool beamDown;
    internal (Spring Glow, double X, double Y, bool Press, bool Key) light;
}

/// <summary>
/// runtime.ts createRuntime: one shared program draws every control's glass. The loop runs only while a
/// control moves, a view is dirty or a light changes; at rest it stops, and a minimised window draws nothing.
/// </summary>
public static class ControlGlass
{
    const double SHADER_DPR_REF = 2.27; // "device px per design unit of the hero slider on a typical laptop"
    static readonly List<ControlGlassView> views = new();
    static readonly HashSet<Window> hooked = new();
    static readonly Stopwatch clock = Stopwatch.StartNew();
    static bool running;
    static double last;
    // cursor light (shared by every view): where the pointer is in its window, and how far it has faded in
    static Window? pointerWindow;
    static Point pointer;
    static bool pointerActive, pointerMoved;
    static double mix;
    public static long Renders, Ticks;

    public static void Add(ControlGlassView v)
    {
        if (!views.Contains(v)) views.Add(v);
        v.Dirty = true;
        if (Window.GetWindow(v.Host) is { } w && hooked.Add(w)) Hook(w);
        Wake();
    }

    public static void Remove(ControlGlassView v)
    {
        views.Remove(v);
        v.Target?.Dispose(); v.Back?.Dispose();
        v.Target = null; v.Back = null; v.Layer = null; v.Pixels = null; v.DevW = v.DevH = 0;
        v.Surface.Hide();
    }

    static void Hook(Window w)
    {
        w.PreviewMouseMove += (_, e) => { pointerWindow = w; pointer = e.GetPosition((IInputElement)w.Content); pointerActive = true; pointerMoved = true; Wake(); };
        w.MouseLeave += (_, _) => { pointerActive = false; pointerMoved = true; Wake(); };
        w.PreviewMouseLeftButtonUp += (_, _) => { foreach (var v in views) if (v.beamDown || v.light.Press) v.Release(); };
        w.Deactivated += (_, _) => { if (Mouse.LeftButton != MouseButtonState.Pressed) foreach (var v in views) if (v.beamDown || v.light.Press) v.Release(); };
        w.StateChanged += (_, _) => { if (w.WindowState != WindowState.Minimized) { foreach (var v in views) v.Dirty = true; Wake(); } };
        w.DpiChanged += (_, _) => { foreach (var v in views) v.Dirty = true; Wake(); };
    }

    /// <summary>Scripted pointer (Tools.Sim): where it is in the window's content, or gone (null).</summary>
    public static void SimPointer(Window w, Point? p)
    {
        pointerWindow = w;
        pointerActive = p is not null;
        if (p is { } q) pointer = q;
        pointerMoved = true;
        Wake();
    }

    public static void Wake()
    {
        if (running) return;
        running = true;
        last = 0;
        CompositionTarget.Rendering += Tick;
    }

    static void Sleep()
    {
        running = false;
        CompositionTarget.Rendering -= Tick;
    }

    static readonly List<ControlGlassView> drawn = new();

    static void Tick(object? sender, EventArgs e)
    {
        Ticks++;
        double now = clock.Elapsed.TotalSeconds;
        double dt = last > 0 ? Math.Min(now - last, 1 / 30.0) : 1 / 60.0;
        last = now;
        double mixTarget = pointerActive ? 1 : 0, mixBefore = mix;
        mix += (mixTarget - mix) * Math.Min(1, dt * 6);
        if (Math.Abs(mix - mixTarget) < 0.002) mix = mixTarget;
        bool relight = pointerMoved || mix != mixBefore;
        pointerMoved = false;
        bool run = mix != mixTarget;
        drawn.Clear();
        foreach (var v in views.ToArray())
        {
            var w = Window.GetWindow(v.Host);
            // Not on screen (a folded group, another tab) or minimised: nothing is drawn; it is drawn when it comes back.
            bool shown = w is not null && w.WindowState != WindowState.Minimized && v.Host.IsVisible && v.Host.ActualWidth > 0;
            bool moving = v.Step(dt);
            if (moving) run = true;
            if (!shown) { v.Dirty = true; continue; }
            var (litChanged, litMoving) = PointerLight(v, dt);
            if (litMoving) run = true;
            if (moving || v.Dirty)
            {
                v.Dirty = false;
                if (Render(v)) drawn.Add(v);
            }
            else if ((relight && v.CursorLight && AimLight(v)) || litChanged)
            {
                // Only a light changed: shaded again with the layer it has, nothing painted or uploaded.
                if (Present(v)) drawn.Add(v);
            }
        }
        foreach (var v in drawn) v.Target!.QueueRead();
        foreach (var v in drawn) v.Surface.Show(v.Target!, v.DevW, v.DevH);
        Renders += drawn.Count;
        if (!run) Sleep();
    }

    static Point CanvasOrigin(ControlGlassView v)
    {
        var root = Window.GetWindow(v.Host)?.Content as Visual;
        if (root is null || !root.IsAncestorOf(v.Host)) return new Point(v.Left, v.Top);
        return v.Host.TransformToAncestor(root).Transform(new Point(v.Left, v.Top));
    }

    /// <summary>runtime.ts aimLight: the cursor light turns in half-degree steps. False when nothing changed.</summary>
    static bool AimLight(ControlGlassView v)
    {
        double m = v.CursorLight && pointerWindow == Window.GetWindow(v.Host) ? mix : 0;
        double aim = v.Aim;
        if (m > 0 || v.LightMix > 0)
        {
            var o = CanvasOrigin(v);
            double dx = pointer.X - (o.X + v.LensX * v.Unit), dy = pointer.Y - (o.Y + v.LensY * v.Unit);
            if (Math.Sqrt(dx * dx + dy * dy) > 0.5) aim = Math.Round(Math.Atan2(dy, dx) * (360 / Math.PI));
        }
        bool same = m == v.LightMix && (m == 0 || aim == v.Aim);
        if (aim != v.Aim)
        {
            v.Aim = aim;
            v.LightDir = [Math.Cos(aim * Math.PI / 360), Math.Sin(aim * Math.PI / 360)];
        }
        v.LightMix = m;
        return !same;
    }

    /// <summary>runtime.ts pointerLight: a held pointer lights the glass where it landed until it lets go.</summary>
    static (bool changed, bool moving) PointerLight(ControlGlassView v, double dt)
    {
        ref var l = ref v.light;
        var u = v.LightU;
        if (l.Glow.X == 0 && u[3] == 0 && !v.beamDown && !l.Key) return (false, false);
        if (v.LensHx > 0 && v.beamDown && !l.Press && v.Host.IsEnabled)
        {
            double cx = v.Left + v.LensX * v.Unit, cy = v.Top + v.LensY * v.Unit;
            if (Math.Abs(v.beam.X - cx) <= v.LensHx * v.Unit && Math.Abs(v.beam.Y - cy) <= v.LensHy * v.Unit)
            {
                l.Press = true;
                l.X = v.beam.X - cx;
                l.Y = v.beam.Y - cy;
            }
        }
        bool held = l.Press || l.Key;
        double target = K.Light.on && held ? K.Light.press : 0;
        bool moving = held
            ? ControlPhysics.Step(ref l.Glow, target, 2 * Math.PI / Math.Max(K.Light.rise, 0.01), Math.Min(1, Math.Max(0.05, 1 - K.Light.riseBounce)), dt)
            : ControlPhysics.Step(ref l.Glow, target, 2 * Math.PI / Math.Max(K.Light.fade, 0.01), 1, dt);
        double shine = Math.Min(1, Math.Max(0, l.Glow.X));
        double strength = K.Light.strengthDark; // the mock-up is dark
        double span = Math.Min(Math.Max(K.Light.sizeMin, K.Light.sizeMax), Math.Max(K.Light.sizeMin, K.Light.size * 2 * Math.Max(v.LensHx, v.LensHy) * v.Unit));
        double[] next = shine > 0 ? [l.X / v.Unit, l.Y / v.Unit, span / v.Unit, shine * Math.Min(1, Math.Max(0, strength))] : [0, 0, 1, 0];
        bool changed = false;
        for (int i = 0; i < 4; i++) if (next[i] != u[i]) { u[i] = next[i]; changed = true; }
        return (changed, moving);
    }

    /// <summary>runtime.ts render: paints the layer, uploads it (with its mipmaps, for the blur), sets the lens.</summary>
    static bool Render(ControlGlassView v)
    {
        var dpi = VisualTreeHelper.GetDpi(v.Host);
        double dpr = Math.Min(dpi.DpiScaleX, 2);
        int devW = Math.Max(2, (int)Math.Round(v.Width * dpr)), devH = Math.Max(2, (int)Math.Round(v.Height * dpr));
        var dv = new DrawingVisual();
        ControlLens lens;
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(dpr, dpr));
            lens = v.Draw(dc);
            dc.Pop();
        }
        if (v.Layer is null || v.Layer.PixelWidth != devW || v.Layer.PixelHeight != devH)
        {
            v.Layer = new RenderTargetBitmap(devW, devH, 96, 96, PixelFormats.Pbgra32);
            v.Pixels = new byte[devW * devH * 4];
        }
        else v.Layer.Clear();
        v.Layer.Render(dv);
        v.Layer.CopyPixels(v.Pixels!, devW * 4, 0);
        var gpu = GpuDevice.Shared;
        v.Back ??= new Picture(gpu, true);
        v.Back.Upload(v.Pixels!, devW, devH, devW * 4);
        v.DevW = devW; v.DevH = devH;
        v.Lens = lens;
        v.LensX = lens.X; v.LensY = lens.Y;
        v.LensHx = lens.Visible ? lens.Hx * lens.StretchX : 0;
        v.LensHy = lens.Visible ? lens.Hy * lens.StretchY : 0;
        AimLight(v);
        return Present(v);
    }

    static double[] Rgb(Color c) => [c.R / 255.0, c.G / 255.0, c.B / 255.0];

    /// <summary>runtime.ts present: the Lens block, one draw. Nothing blends: the canvas is the glass.</summary>
    static bool Present(ControlGlassView v)
    {
        if (v.Back is null || v.Lens is null) return false;
        var lens = v.Lens;
        var dpi = VisualTreeHelper.GetDpi(v.Host);
        double dpr = Math.Min(dpi.DpiScaleX, 2);
        var prog = GpuDevice.Shared.Control;
        void Set(string name, params double[] x) => prog.Set(name, Array.ConvertAll(x, d => (float)d));
        prog.Clear();
        Set("uSize", v.DevW, v.DevH);
        Set("uUnit", v.Unit * dpr);
        Set("uDevicePx", 1 / (v.Unit * dpr));
        Set("uBlurShift", Math.Log2(Math.Max(v.Unit * dpr / SHADER_DPR_REF, 1e-3)));
        Set("uCenter", lens.X, lens.Y);
        Set("uHalf", Math.Max(lens.Hx, 0.5), Math.Max(lens.Hy, 0.5));
        Set("uRadius", Math.Max(0, Math.Min(lens.Radius, Math.Min(lens.Hx, lens.Hy) - 0.5)));
        Set("uBevel", Math.Max(lens.Bevel, 1));
        Set("uRefract", lens.Refract);
        Set("uMag", lens.Mag);
        Set("uDisp", lens.Disp);
        Set("uBlurC", lens.BlurCenter);
        Set("uBlurE", lens.BlurEdge);
        Set("uFrost", lens.Frost);
        Set("uRim", lens.Rim);
        Set("uCaustic", lens.Caustic);
        Set("uInner", lens.Inner);
        Set("uTopRefl", lens.TopRefl);
        Set("uShOp", lens.ShadowOpacity);
        Set("uShSoft", lens.ShadowSoftness);
        Set("uShOff", lens.ShadowOffset);
        Set("uStretch", lens.StretchX, lens.StretchY);
        Set("uShift", lens.ShiftX, 0);
        Set("uFrostCenter", Rgb(lens.FrostCenter ?? ControlTokens.FrostCenter));
        Set("uFrostEdge", Rgb(lens.FrostEdge ?? ControlTokens.FrostEdge));
        Set("uSurface", Rgb(ControlTokens.Surface));
        Set("uLensOn", lens.Visible ? 1 : 0);
        Set("uFgHide", 0);
        Set("uLightDir", v.LightDir);
        Set("uLightMix", v.LightMix);
        Set("uLight", v.LightU);
        v.Target ??= new GlassTarget(GpuDevice.Shared, false);
        v.Target.Ensure(v.DevW, v.DevH);
        prog.Draw(v.Target.Target, v.DevW, v.DevH, v.Back, null, null, null, null);
        v.Surface.Box = new Rect(v.Left, v.Top, v.Width, v.Height);
        return true;
    }
}
