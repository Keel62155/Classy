using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Classy.Controls;
using Classy.Gpu;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.Direct3D11.Shader;
using Vortice.DXGI;
using RGB = double[];
using Rect = System.Windows.Rect;
using Point = System.Windows.Point;
using Viewport = Vortice.Mathematics.Viewport;
using Color4 = Vortice.Mathematics.Color4;

namespace Classy.Glass;

/// <summary>
/// glass-sweep.ts sweepPage with the "wave" look, <c>from: 'center'</c> and the demo's four greens
/// (glass-sweep-basic.tsx). A turn has three parts, each the kit's to the number:
///   lean    pressed: the page leans in towards the button for as long as the work runs (glass-gather.ts
///           leanPage, GATHER and SWEEP.hold), the button itself left live in the middle of it;
///   strike  the work is done: the lean goes the rest of the way in (SWEEP.strike, in a share of SWEEP.snap);
///   ring    the success lands and a ring of colour (Jakub Antalik's Distortion Waves, MIT; WaveModel.cs)
///           opens from under the button and crosses the window with its particles, while the lean lets go
///           (SWEEP.letGo). The layers go when the ring has cleared: outside a turn nothing is drawn.
/// A failed work lets the page go at once and nothing turns. Everything is drawn with Direct3D 11 into
/// layers on the window's Overlay (pictures of the window, Backdrop.Capture).
/// </summary>
public static class Sweep
{
    /// <summary>The wave's four colours, from the back of it to its front: deep, vivid, light, pale (the demo's GREEN).</summary>
    internal static readonly string[] GREEN = ["#009646", "#35ba00", "#8ceb5a", "#c4ff78"];
    internal static SweepTurn? Current;
    /// <summary>Turns begun, rings played, frames drawn (diagnostics).</summary>
    public static int Begun, Played, Frames;

    /// <summary>sweepPage, at the press: the page starts leaning in. null = nothing plays (reduced motion, no window, a turn already running).</summary>
    public static SweepTurn? Begin(Window w, GlassActionButton from)
    {
        if (Current is not null || !SystemParameters.ClientAreaAnimation || w.Content is not FrameworkElement root || root.ActualWidth < 2 || !from.IsVisible) return null;
        try { Current = new SweepTurn(w, root, from); Begun++; return Current; }
        catch (Exception e) { Trace.WriteLine("sweep: " + e); Current = null; return null; }
    }

    internal static double Clamp(double v, double a = 0, double b = 1) => Math.Min(Math.Max(v, a), b);
    internal static double Ease(double t) => t * t * (3 - 2 * t);
    /// <summary>A blow: fastest as it starts, slowing as it lands.</summary>
    internal static double LandEase(double t) => 1 - Math.Pow(1 - t, 3);

    internal static double[] SurfaceOf(Window w, FrameworkElement root)
    {
        Brush? b = (root as Panel)?.Background ?? (root as Control)?.Background ?? w.Background;
        var c = b is SolidColorBrush s && s.Color.A > 0 ? s.Color : System.Windows.Media.Colors.Black;
        return [c.R / 255.0, c.G / 255.0, c.B / 255.0];
    }

    /// <summary>A GlassTarget's pixels into a bitmap shown on the window (batched readback).</summary>
    internal static void Present(GlassTarget target, WriteableBitmap bitmap)
    {
        target.QueueRead();
        bitmap.Lock();
        target.ReadInto(bitmap.BackBuffer, bitmap.BackBufferStride);
        bitmap.AddDirtyRect(new Int32Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight));
        bitmap.Unlock();
    }
}

/// <summary>One turn of the page (turnBehindWave): see <see cref="Sweep"/>.</summary>
public sealed class SweepTurn
{
    // SWEEP (glass-sweep.ts): the lean's hold while the work runs, its strike when done, the snap, the let-go.
    const double GATHER_MS = 1500, BEAT = 0, HOLD = 1.35, STRIKE = 1.8, SNAP = 700, LET_GO = 240;
    enum Phase { Waiting, Snap, Turning, Run, Over }

    readonly Window window;
    readonly FrameworkElement root;
    readonly GlassActionButton from;
    readonly Stopwatch clock = Stopwatch.StartNew();
    Phase phase = Phase.Waiting;
    double readyAt, snapFrom, runAt, breakFrom, gather, haze;
    LeanLayer? lean;
    RingLayer? ring;
    Action? land;

    internal SweepTurn(Window w, FrameworkElement root, GlassActionButton from)
    {
        window = w;
        this.root = root;
        this.from = from;
        lean = LeanLayer.Make(w, root, from);
        CompositionTarget.Rendering += Tick;
    }

    /// <summary>The work succeeded: the page is struck, the success lands and the ring crosses.</summary>
    public void Done(Action land)
    {
        if (phase != Phase.Waiting) { land(); return; }
        this.land = land;
        readyAt = clock.Elapsed.TotalMilliseconds;
        snapFrom = gather;
        phase = Phase.Snap;
    }

    /// <summary>The work failed: the page is let go and nothing turns.</summary>
    public void Fail() => Finish();

    void Tick(object? s, EventArgs e)
    {
        if (window.WindowState == WindowState.Minimized || !window.IsVisible) { Finish(); return; }
        try { Step(); }
        catch (Exception x) { Trace.WriteLine("sweep: " + x); Finish(); }
    }

    void Step()
    {
        double now = clock.Elapsed.TotalMilliseconds;
        if (phase is Phase.Waiting or Phase.Snap)
        {
            // The page goes on leaning in to `hold`, faster as it goes (over the beat as well).
            double pull = Sweep.Clamp(now / (GATHER_MS + BEAT));
            gather = HOLD * Sweep.Ease(pull) * pull;
            haze = 0;
            if (phase == Phase.Snap)
            {
                // The blow: the rest of the way in to `strike`, in a share of `snap` (less from where the lean already is).
                double top = Math.Max(STRIKE, snapFrom);
                double length = top > 0 ? SNAP * (1 - snapFrom / top) : 0;
                double blow = length > 0 ? Sweep.Clamp((now - readyAt) / length) : 1;
                gather = snapFrom + (top - snapFrom) * Sweep.LandEase(blow);
                haze = Sweep.Ease(blow);
                if (blow >= 1)
                {
                    lean?.Draw(gather, haze);
                    Turn(now);
                    return;
                }
            }
            lean?.Draw(gather, haze);
        }
        else if (phase == Phase.Turning)
        {
            // The kit's ring runs once the view transition is ready: a frame after the turn, its first frame up.
            runAt = now;
            phase = Phase.Run;
        }
        else if (phase == Phase.Run)
        {
            double since = now - runAt;
            // The wave leaves and the page is let go: what the blow drew in springs back as the front opens.
            double go = Math.Pow(Math.Max(0, 1 - since / LET_GO), 2);
            gather = breakFrom * go;
            haze = Math.Min(1, breakFrom) * go;
            if (!ring!.Frame(since / 1000)) { Finish(); return; }
            // Nothing of the old page is left on the screen: the lean ends.
            if (ring.Cleared) { lean?.End(); lean = null; }
            else lean?.Draw(gather, haze);
        }
    }

    /// <summary>The page turns: the ring's picture is taken, the success lands, and the ring runs.</summary>
    void Turn(double now)
    {
        try { ring = new RingLayer(window, root, from, lean?.Layer); }
        catch (Exception x) { Trace.WriteLine("sweep: " + x); ring = null; }
        Land();
        if (ring is null) { Finish(); return; }
        Sweep.Played++;
        breakFrom = gather;
        phase = Phase.Turning;
    }

    void Land()
    {
        var l = land;
        land = null;
        l?.Invoke();
    }

    void Finish()
    {
        if (phase == Phase.Over) return;
        phase = Phase.Over;
        CompositionTarget.Rendering -= Tick;
        lean?.End(); lean = null;
        ring?.End(); ring = null;
        if (Sweep.Current == this) Sweep.Current = null;
        Land();
    }
}

/// <summary>
/// glass-gather.ts leanPage around the pressed button (sweepFrom + leanAround): a picture of the field around
/// it (the button left out, and left live in the middle: uKeep), drawn in towards its centre and softened.
/// </summary>
sealed class LeanLayer
{
    // GATHER (glass-gather.ts)
    const double REACH = 1.15, TIGHT = 28, PULL = 0.16, FALLOFF = 0.45, HAZE = 16, CREST = 22, TROUGH = 8, WAKE = 14, SPLIT = 2;
    static ShaderPass? pass;
    readonly FrameworkElement root;
    readonly GlassActionButton keep;
    readonly Picture picture;
    readonly GlassTarget target;
    readonly WriteableBitmap bitmap;
    readonly Rect field;
    public readonly Image Layer;

    public static LeanLayer? Make(Window w, FrameworkElement root, GlassActionButton from)
    {
        double W = root.ActualWidth, H = root.ActualHeight;
        var box = from.TransformToAncestor(root).TransformBounds(new Rect(0, 0, from.ActualWidth, from.ActualHeight));
        var point = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
        // sweepFrom: a ring's lean ends short of the top (nothing is marked above it here): span = min(W, H, y / reach).
        double span = Math.Max(120, Math.Min(Math.Min(W, H), point.Y / REACH));
        double reach = span * REACH;
        double left = Math.Max(0, Math.Floor(point.X - reach)), top = Math.Max(0, Math.Floor(point.Y - reach));
        double right = Math.Min(W, Math.Ceiling(point.X + reach)), bottom = Math.Min(H, Math.Ceiling(point.Y + reach));
        if (right - left < 8 || bottom - top < 8) return null;
        return new LeanLayer(w, root, from, new Rect(left, top, right - left, bottom - top), point, span, reach);
    }

    LeanLayer(Window w, FrameworkElement root, GlassActionButton from, Rect field, Point point, double span, double reach)
    {
        this.root = root;
        keep = from;
        this.field = field;
        double dpr = Math.Min(2, VisualTreeHelper.GetDpi(root).DpiScaleX);
        var gpu = GpuDevice.Shared;
        pass ??= new ShaderPass(gpu, "lean.ps.cso", "Lean");
        // The picture of the field, without what was pressed (skip = keep).
        var px = Backdrop.Capture(root, [from], field, dpr, Sweep.SurfaceOf(w, root), out int pw, out int ph);
        picture = new Picture(gpu, true);
        picture.Upload(px, pw, ph, pw * 4, flip: false);
        target = new GlassTarget(gpu, false);
        target.Ensure(pw, ph);
        bitmap = new WriteableBitmap(pw, ph, 96 * dpr, 96 * dpr, PixelFormats.Pbgra32, null);
        Layer = new Image { Source = bitmap, Width = field.Width, Height = field.Height, Stretch = Stretch.Fill, IsHitTestVisible = false };
        double scale = Sweep.Clamp(span / 600, 0.25, 1);
        p.Clear();
        p.F("uRes", 0, (float)field.Width, (float)field.Height);
        p.F("uO", 0, (float)(point.X - field.X), (float)(point.Y - field.Y));
        p.F("uDpr", dpr);
        p.F("uSpan", span);
        p.F("uReach", reach);
        p.F("uScale", scale);
        p.F("uWidth", 0.5 * reach / Math.Sqrt(TIGHT));
        p.F("uLean", 0, (float)PULL, (float)FALLOFF);
        p.F("uWave", 0, (float)HAZE, (float)CREST, (float)TROUGH, (float)WAKE);
        p.F("uSplit", SPLIT);
        p.F("uFront", 0);
        p.F("uRing", 0);
        Canvas.SetLeft(Layer, field.X);
        Canvas.SetTop(Layer, field.Y);
        Draw(0, 0);
        Overlay.Of(root).Children.Add(Layer);
    }

    static ShaderPass p => pass!;
    bool drawn;
    double lastGather, lastHaze;
    Rect lastKept;

    public void Draw(double gather, double haze)
    {
        // What was pressed is followed as it changes size (its droplet merging): the page leans in around it.
        var kept = keep.TransformToAncestor(root).TransformBounds(new Rect(0, 0, keep.ActualWidth, keep.ActualHeight));
        // A lean that holds still (a long start) is not drawn again: the GPU rests while the game loads.
        if (drawn && gather == lastGather && haze == lastHaze && kept == lastKept) return;
        drawn = true; lastGather = gather; lastHaze = haze; lastKept = kept;
        p.F("uKeep", 0, (float)(kept.X + kept.Width / 2 - field.X), (float)(kept.Y + kept.Height / 2 - field.Y), (float)(kept.Width / 2), (float)(kept.Height / 2));
        p.F("uKeepR", Math.Min(kept.Width, kept.Height) / 2);
        p.F("uGather", Sweep.Clamp(gather, 0, 2));
        p.F("uHaze", Sweep.Clamp(haze));
        p.Draw(target.Target, target.Width, target.Height, [picture.View], clear: true);
        Sweep.Present(target, bitmap);
        Sweep.Frames++;
    }

    public void End()
    {
        Overlay.Of(root).Children.Remove(Layer);
        target.Dispose();
        picture.Dispose();
    }
}

/// <summary>
/// The ring (turnBehindWave's run): the window pictured once (the button and the lean left out), drawn by
/// the wave renderer over a layer as large as the window, with its particles.
/// </summary>
sealed class RingLayer
{
    const double PHONE = 393 * 852, MOST = 9_000_000;
    static WaveGpu? wave;
    readonly FrameworkElement root;
    readonly WaveStyle style;
    readonly WaveFront front = new();
    readonly float[] lumps = new float[WaveModel.LUMPS * 3];
    readonly List<WaveModel.Particle> particles;
    readonly float[] dots;
    readonly Rect src;
    readonly double vw, vh, total;
    readonly GlassTarget target;
    readonly WriteableBitmap bitmap;
    readonly Image layer;
    public bool Cleared => front.HasCleared;

    public RingLayer(Window w, FrameworkElement root, GlassActionButton from, UIElement? lean)
    {
        this.root = root;
        double W = root.ActualWidth, H = root.ActualHeight;
        double dpi = VisualTreeHelper.GetDpi(root).DpiScaleX;
        // The wave's own points: a phone's screen, scaled to the window.
        double k = Math.Clamp(Math.Sqrt(W * H / PHONE), 0.6, 2.2);
        vw = W / k;
        vh = H / k;
        style = WaveStyle.Center();
        // AT_ONCE: the wave leaves at once (the page has leaned in and been struck already).
        style.Anticipation = 0; style.Pull = 0; style.Inhale = 0; style.GatherGlow = 0; style.GatherDots = 0;
        style.Palette = PaletteOf(Sweep.GREEN);
        style.CornerRadius = 0;
        // The hairline and the particles grow with the square root of the scale.
        style.HairlineWidth /= Math.Sqrt(k);
        style.ParticleSize /= Math.Sqrt(k);
        total = style.Duration();
        particles = WaveModel.MakeParticles(style);
        dots = new float[Math.Min(particles.Count, WaveGpu.MAX_DOTS) * 4];
        var box = from.TransformToAncestor(root).TransformBounds(new Rect(0, 0, from.ActualWidth, from.ActualHeight));
        src = new Rect(box.X / k, box.Y / k, box.Width / k, box.Height / k);

        // The picture the lens reads: the window as it is now, on the page's own colour, without the button
        // (skip = keep) and without the lean (a layer of its own).
        double bs = Math.Min(Math.Min(2, dpi), Math.Sqrt(MOST / (W * H)));
        UIElement[] hide = lean is null ? [from] : [from, lean];
        var px = Backdrop.Capture(root, hide, new Rect(0, 0, W, H), bs, Sweep.SurfaceOf(w, root), out int pw, out int ph);
        var gpu = GpuDevice.Shared;
        wave ??= new WaveGpu(gpu);
        wave.SetScreen(px, pw, ph, vw, style.Blur);
        target = new GlassTarget(gpu, false);
        target.Ensure(pw, ph);
        bitmap = new WriteableBitmap(pw, ph, 96 * bs, 96 * bs, PixelFormats.Pbgra32, null);
        // What the ring opens from stays in front of it (the kit's kept layer): the layer has a hole there.
        // Clear glass shows the page, so the ring crosses it as it crosses the page (the kit's under = null).
        var hole = Rect.Inflate(box, 4, 4);
        layer = new Image { Source = bitmap, Width = W, Height = H, Stretch = Stretch.Fill, IsHitTestVisible = false };
        if (from.IdleMaterial != GlassMaterial.Clear)
            layer.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, W, H)), new RectangleGeometry(hole, hole.Height / 2, hole.Height / 2));
        Frame(0);
        Canvas.SetLeft(layer, 0);
        Canvas.SetTop(layer, 0);
        Overlay.Of(root).Children.Add(layer);
    }

    static RGB Hex(string hex) { int v = Convert.ToInt32(hex.TrimStart('#'), 16); return [(v >> 16) & 255, (v >> 8) & 255, v & 255]; }
    static RGB Blend(RGB a, RGB b, double t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];

    /// <summary>paletteOf(colors): deep, vivid, light, pale → the wave's seven colours and its two fringes.</summary>
    static WavePalette PaletteOf(string[] colors)
    {
        RGB deep = Hex(colors[0]), vivid = Hex(colors[1]), light = Hex(colors[2]), pale = Hex(colors[3]);
        return new WavePalette { Colors = [vivid, light, deep, pale, vivid, Blend(light, pale, 0.5), Blend(vivid, deep, 0.5)], Ahead = pale, Behind = deep };
    }

    /// <summary>One frame, <paramref name="seconds"/> after the ring left; false once it has run its course.</summary>
    public bool Frame(double seconds)
    {
        double p = seconds / total;
        if (p >= 1) return false;
        WaveModel.Front(p, src, vw, vh, style, front);
        int count = 0;
        foreach (var particle in particles)
        {
            if (count >= dots.Length / 4) break;
            var (x, y, a) = WaveModel.ParticleAt(particle, front, src, style);
            if (a <= 0.002) continue;
            dots[count * 4] = (float)x;
            dots[count * 4 + 1] = (float)y;
            dots[count * 4 + 2] = (float)(Math.Floor(particle.Size * 10) + Math.Min(a, 0.999));
            count++;
        }
        WaveModel.RimLumps(p * total, vw, vh, 0, style.RimPulse, lumps);
        wave!.Render(target, front, style, lumps, vw, vh, dots, count);
        Sweep.Present(target, bitmap);
        Sweep.Frames++;
        return true;
    }

    public void End()
    {
        Overlay.Of(root).Children.Remove(layer);
        target.Dispose();
        wave?.ReleaseScreen();
    }
}

/// <summary>
/// One pixel shader (with the full-screen triangle, or a vertex shader of its own) and its constant buffer,
/// whose members are set by name: their places come from the shader's own reflection. Arrays take a 16-byte
/// slot an element; ints are written as int bits.
/// </summary>
sealed class ShaderPass : IDisposable
{
    readonly GpuDevice gpu;
    readonly ID3D11VertexShader vs;
    readonly ID3D11PixelShader ps;
    readonly ID3D11Buffer cb;
    readonly byte[] data;
    readonly Dictionary<string, int> vars = new();
    static ID3D11SamplerState? sampler;
    static ID3D11RasterizerState? raster;
    static ID3D11BlendState? over;

    public ShaderPass(GpuDevice gpu, string psFile, string block, string vsFile = "fullscreen.vs.cso")
    {
        this.gpu = gpu;
        var d = gpu.Device;
        string dir = Path.Combine(AppContext.BaseDirectory, "shaders");
        var vsCode = File.ReadAllBytes(Path.Combine(dir, vsFile));
        var psCode = File.ReadAllBytes(Path.Combine(dir, psFile));
        vs = d.CreateVertexShader(vsCode);
        ps = d.CreatePixelShader(psCode);
        int size = 16;
        foreach (var code in new[] { psCode, vsCode })
        {
            using var refl = Compiler.Reflect<ID3D11ShaderReflection>(code);
            foreach (var c in refl.ConstantBuffers)
            {
                if (c.Description.Name != block) continue;
                size = Math.Max(size, (int)c.Description.Size);
                foreach (var v in c.Variables)
                    vars[System.Text.RegularExpressions.Regex.Replace(v.Description.Name, @"^_\d+_", "")] = (int)v.Description.StartOffset;
            }
        }
        data = new byte[(size + 15) / 16 * 16];
        cb = d.CreateBuffer(new BufferDescription((uint)data.Length, BindFlags.ConstantBuffer, ResourceUsage.Default));
        sampler ??= d.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));
        raster ??= d.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { DepthClipEnable = false });
        if (over is null)
        {
            var bd = new BlendDescription();
            bd.RenderTarget[0] = new RenderTargetBlendDescription
            {
                BlendEnable = true, SourceBlend = Blend.One, DestinationBlend = Blend.InverseSourceAlpha, BlendOperation = BlendOperation.Add,
                SourceBlendAlpha = Blend.One, DestinationBlendAlpha = Blend.InverseSourceAlpha, BlendOperationAlpha = BlendOperation.Add,
                RenderTargetWriteMask = ColorWriteEnable.All,
            };
            over = d.CreateBlendState(bd);
        }
    }

    public bool Has(string name) => vars.ContainsKey(name);
    public void Clear() => Array.Clear(data);

    public void F(string name, int index, params float[] v)
    {
        if (!vars.TryGetValue(name, out int off)) return; // nothing reads it
        off += index * 16;
        for (int i = 0; i < v.Length && off + i * 4 + 4 <= data.Length; i++) BitConverter.TryWriteBytes(data.AsSpan(off + i * 4, 4), v[i]);
    }
    public void F(string name, double v) => F(name, 0, (float)v);
    public void I(string name, int v)
    {
        if (vars.TryGetValue(name, out int off) && off + 4 <= data.Length) BitConverter.TryWriteBytes(data.AsSpan(off, 4), v);
    }

    /// <summary>Draws into <paramref name="target"/>: the textures go to t0.., each with the linear clamp sampler.</summary>
    public void Draw(ID3D11RenderTargetView target, int w, int h, ID3D11ShaderResourceView[] textures, bool clear = false, bool blend = false, uint vertices = 3)
    {
        var c = gpu.Context;
        c.UpdateSubresource(data, cb);
        for (uint i = 0; i < 8; i++) c.PSSetShaderResource(i, null!);
        c.OMSetRenderTargets(target);
        if (clear) c.ClearRenderTargetView(target, new Color4(0, 0, 0, 0));
        c.RSSetViewport(new Viewport(0, 0, w, h));
        c.RSSetState(raster);
        c.OMSetBlendState(blend ? over : null);
        c.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        c.IASetInputLayout(null);
        c.VSSetShader(vs);
        c.PSSetShader(ps);
        c.VSSetConstantBuffer(0, cb);
        c.PSSetConstantBuffer(0, cb);
        for (int i = 0; i < textures.Length; i++)
        {
            c.PSSetShaderResource((uint)i, textures[i]);
            c.PSSetSampler((uint)i, sampler);
        }
        c.Draw(vertices, 0);
        for (int i = 0; i < textures.Length; i++) c.PSSetShaderResource((uint)i, null!);
        c.OMSetBlendState(null);
    }

    public void Dispose() { vs.Dispose(); ps.Dispose(); cb.Dispose(); }
}

/// <summary>
/// glass-wave-renderer.ts on Direct3D 11: the main program (its MAIN_FRAG, cross-compiled; shaders\wave),
/// the picture's two blurred copies (near and far: a downsample and a separable gaussian, wave\util.hlsl)
/// and the particles (DOT_VERT / DOT_FRAG as quads, wave\dots.hlsl).
/// </summary>
sealed class WaveGpu
{
    const double NEAR = 7;
    public const int MAX_DOTS = 128;
    readonly GpuDevice gpu;
    readonly ShaderPass main, copy, blur, dot;
    Picture? sharp;
    Small? near, far;
    readonly Dictionary<(int, int), Small> scratches = new();
    int sw, sh;
    double sizeW;
    float[]? pal, ahead, behind;
    WavePalette? palKey;

    sealed class Small(ID3D11Texture2D tex, ID3D11RenderTargetView rtv, ID3D11ShaderResourceView srv, int w, int h) : IDisposable
    {
        public readonly ID3D11Texture2D Tex = tex;
        public readonly ID3D11RenderTargetView Rtv = rtv;
        public readonly ID3D11ShaderResourceView Srv = srv;
        public readonly int W = w, H = h;
        public void Dispose() { Srv.Dispose(); Rtv.Dispose(); Tex.Dispose(); }
    }

    public WaveGpu(GpuDevice gpu)
    {
        this.gpu = gpu;
        main = new ShaderPass(gpu, Path.Combine("wave", "main_frag.cso"), "$Globals");
        copy = new ShaderPass(gpu, Path.Combine("wave", "copy.cso"), "Params");
        blur = new ShaderPass(gpu, Path.Combine("wave", "blur.cso"), "Params");
        dot = new ShaderPass(gpu, Path.Combine("wave", "dots_ps.cso"), "Dots", Path.Combine("wave", "dots_vs.cso"));
    }

    // ------------------------------------------------------------------ the picture and its blurred copies
    public void SetScreen(byte[] topDown, int w, int h, double widthPt, double blurPt)
    {
        sharp ??= new Picture(gpu, true);
        // Top row first, as the main program reads it (it turns GL's rows back itself).
        sharp.Upload(topDown, w, h, w * 4, flip: false);
        sw = w; sh = h; sizeW = widthPt;
        near = Blurred(NEAR, near);
        far = Blurred(Math.Max(blurPt, NEAR), far);
    }

    public void ReleaseScreen()
    {
        sharp?.Dispose(); sharp = null;
        near?.Dispose(); near = null;
        far?.Dispose(); far = null;
        foreach (var s in scratches.Values) s.Dispose();
        scratches.Clear();
    }

    Small Make(int w, int h)
    {
        var tex = gpu.Device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
        });
        return new Small(tex, gpu.Device.CreateRenderTargetView(tex), gpu.Device.CreateShaderResourceView(tex), w, h);
    }

    /// <summary>blurred(): downsampled so the kernel stays short, then blurred along x and y. sigmaPt in points.</summary>
    Small Blurred(double sigmaPt, Small? into)
    {
        double sigmaPx = sigmaPt * (sw / sizeW);
        int f = Math.Max(1, (int)Math.Round(sigmaPx / 5));
        int dw = Math.Max(1, (int)Math.Round((double)sw / f)), dh = Math.Max(1, (int)Math.Round((double)sh / f));
        if (into is null || into.W != dw || into.H != dh) { into?.Dispose(); into = Make(dw, dh); }
        if (!scratches.TryGetValue((dw, dh), out var tmp)) scratches[(dw, dh)] = tmp = Make(dw, dh);
        Pass(copy, into, sharp!.View, 0, 0, 0, Math.Log2(f));
        double sigma = Math.Max(sigmaPx / f, 0.01);
        Pass(blur, tmp, into.Srv, 1.0 / dw, 0, sigma, 0);
        Pass(blur, into, tmp.Srv, 0, 1.0 / dh, sigma, 0);
        return into;
    }

    static void Pass(ShaderPass p, Small to, ID3D11ShaderResourceView from, double stepX, double stepY, double sigma, double lod)
    {
        p.F("uOut", 0, to.W, to.H);
        p.F("uStep", 0, (float)stepX, (float)stepY);
        p.F("uSigma", sigma);
        p.F("uLod", lod);
        p.Draw(to.Rtv, to.W, to.H, [from]);
    }

    // ------------------------------------------------------------------ one frame (render())
    public void Render(GlassTarget target, WaveFront front, WaveStyle style, float[] lumps, double widthPt, double heightPt, float[] dots, int dotCount)
    {
        if (sharp is null || near is null || far is null) return;
        var m = main;
        int pw = target.Width, ph = target.Height;
        m.Clear();
        m.F("uSize", 0, (float)widthPt, (float)heightPt);
        m.F("uPx", 0, pw, ph);
        m.I("uLive", 1);
        double energy = front.Energy, gravity = front.Gravity;
        double[] field = [front.Ox, front.Oy, front.Spine, front.Radius, front.Squash, front.Time, energy, front.Swell, front.Width, front.Height,
            gravity, front.Glow, front.ClearRadius, front.Rim, front.Tilt, front.Ring ? 1 : 0, front.Hold, front.Launched ? 1 : 0, front.HairClearRadius];
        for (int i = 0; i < field.Length; i++) m.F("uF", i, (float)field[i]);
        bool acting = energy > 0;
        m.I("uContent", front.HasCleared ? 0 : 1);
        m.I("uRevealed", front.Launched ? 1 : 0);
        m.I("uLens", acting || gravity > 0 ? 1 : 0);
        m.I("uSame", 1);
        m.I("uRound", 1);
        m.F("uFloor", 0);
        m.F("uRelease", 0);
        m.F("uAmplitude", style.Amplitude);
        m.F("uLensWidth", style.LensWidth);
        m.F("uAberration", style.Aberration);
        m.F("uBlur", acting ? Math.Max(style.Blur, NEAR) : 0);
        m.F("uBlurAhead", style.BlurAhead);
        m.F("uBlurBehind", style.BlurBehind);
        m.F("uNear", NEAR);
        int colors = Math.Min(style.Palette.Colors.Length, 9);
        if (palKey != style.Palette)
        {
            palKey = style.Palette;
            pal = new float[27];
            for (int i = 0; i < colors; i++) WaveModel.Oklab(style.Palette.Colors[i]).CopyTo(pal, i * 3);
            ahead = WaveModel.Oklab(style.Palette.Ahead);
            behind = WaveModel.Oklab(style.Palette.Behind);
        }
        for (int i = 0; i < colors; i++) m.F("uPal", i, pal![i * 3], pal[i * 3 + 1], pal[i * 3 + 2]);
        m.I("uPalCount", Math.Max(colors, 1));
        m.F("uAhead", 0, ahead!);
        m.F("uBehind", 0, behind!);
        m.F("uLead", style.Lead);
        m.F("uTail", style.Tail);
        m.F("uStrength", style.Strength);
        m.F("uRimWidth", style.RimWidth);
        m.F("uRimSoftness", style.RimSoftness);
        m.F("uCorner", style.CornerRadius);
        m.F("uUneven", style.RimUnevenness);
        m.F("uPulse", style.RimPulse);
        m.F("uHairW", style.HairlineWidth);
        m.F("uHairO", style.HairlineOpacity);
        m.F("uHairWhite", style.HairlineWhite);
        for (int i = 0; i < WaveModel.LUMPS; i++) m.F("uLumps", i, lumps[i * 3], lumps[i * 3 + 1], lumps[i * 3 + 2]);
        // uC0-2 and uR0-2: sharp, near, far; one picture on both sides of the wave. No blending for the main pass.
        m.Draw(target.Target, pw, ph, [sharp.View, near.Srv, far.Srv, sharp.View, near.Srv, far.Srv], clear: true);

        if (dotCount > 0)
        {
            double scale = pw / widthPt;
            dot.Clear();
            dot.F("uSize", 0, (float)widthPt, (float)heightPt);
            dot.F("uPx", 0, pw, ph);
            dot.F("uScale", scale);
            // Big enough for the largest dot, with a pixel to spare for its edge.
            dot.F("uPoint", Math.Ceiling((style.ParticleSize + 1) * scale) + 2);
            for (int i = 0; i < dotCount; i++) dot.F("uDot", i, dots[i * 4], dots[i * 4 + 1], dots[i * 4 + 2]);
            dot.Draw(target.Target, pw, ph, [], blend: true, vertices: (uint)(dotCount * 6));
        }
    }
}
