using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Classy.Glass;

namespace Classy.Controls;

public sealed record TabOption(string Value, string Label, string? Icon = null);

/// <summary>
/// glass-tabs.tsx + glass-lens.tsx: a segmented control. At rest the choice is a plain pill; a lens of glass
/// slides from the old choice to the new one (or buds under a held press and follows a drag), bending the
/// track's own labels, and lands with a brief light.
/// </summary>
public class GlassTabs : Border, Tools.ISimTarget
{
    // Frozen: every option fades its own copy (a shared brush animated by one control would recolour all of them).
    public static readonly Brush Muted = Frozen(Color.FromRgb(0xA1, 0xA1, 0xA1));   // neutral-400 (Tailwind v4)
    public static readonly Brush Selected = Brushes.White;
    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static readonly Brush HighlightFill = new SolidColorBrush(Color.FromRgb(0x40, 0x40, 0x40)); // neutral-700

    readonly StackPanel row = new() { Orientation = Orientation.Horizontal };
    readonly GlassSurface lensSurface = new();
    internal readonly List<Option> Items = new();
    TabsLens? lens;
    string? value;
    public GlassSize Size { get; }
    public event Action<string>? ValueChanged;

    internal sealed class Option
    {
        public required TabOption Data;
        public required Border Box;
        public required Border Highlight;
        public required TextBlock Text;
        public Path? Icon;
        public double IconSize;
    }

    public GlassTabs(IEnumerable<TabOption> options, string? selected, GlassSize size = GlassSize.Md)
    {
        Size = size;
        Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)); // dark:bg-white/[0.08]
        Padding = new Thickness(4);
        HorizontalAlignment = HorizontalAlignment.Left;
        var (h, px, fs, gap, icon) = size switch
        {
            GlassSize.Sm => (28.0, 12.0, 12.0, 6.0, 14.0),
            GlassSize.Lg => (40.0, 16.0, 14.0, 8.0, 16.0),
            _ => (32.0, 14.0, 13.0, 6.0, 16.0),
        };
        CornerRadius = new CornerRadius((h + 8) / 2);
        var grid = new Grid();
        grid.Children.Add(row);
        Panel.SetZIndex(lensSurface, 30);
        grid.Children.Add(lensSurface);
        Child = grid;
        int i = 0;
        foreach (var o in options)
        {
            var hl = new Border { CornerRadius = new CornerRadius(h / 2), Background = HighlightFill, Opacity = 0, IsHitTestVisible = false };
            var content = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Path? ip = null;
            if (o.Icon is not null)
            {
                ip = new Path { Data = Geometry.Parse(o.Icon), Stroke = Muted, StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = icon, Height = icon, Stretch = Stretch.None, Margin = new Thickness(0, 0, gap, 0), RenderTransform = new ScaleTransform(icon / 16, icon / 16), VerticalAlignment = VerticalAlignment.Center };
                content.Children.Add(ip);
            }
            var tb = new TextBlock { Text = o.Label, FontSize = fs, FontWeight = FontWeights.SemiBold, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(tb);
            var inner = new Grid();
            inner.Children.Add(hl);
            inner.Children.Add(content);
            var box = new Border { Height = h, Padding = new Thickness(px, 0, px, 0), Background = Brushes.Transparent, Child = inner, Cursor = Cursors.Hand, Margin = new Thickness(i == 0 ? 0 : 4, 0, 0, 0) };
            // the highlight fills the option (absolute inset-0)
            hl.Margin = new Thickness(-px, 0, -px, 0);
            var opt = new Option { Data = o, Box = box, Highlight = hl, Text = tb, Icon = ip, IconSize = icon };
            box.MouseEnter += (_, _) => Paint();
            box.MouseLeave += (_, _) => Paint();
            box.MouseLeftButtonUp += (_, e) => { if (lens?.Dragging != true) Select(o.Value); }; // only when the lens did not capture the press
            Items.Add(opt);
            row.Children.Add(box);
            i++;
        }
        value = selected;
        Loaded += (_, _) =>
        {
            lens ??= new TabsLens(this, lensSurface);
            lens.AroundHides = lensSurface;
            engine = GlassEngine.For(this);
            engine.Add(lens);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => lens.Sync(false));
            Paint();
        };
        Unloaded += (_, _) => { if (lens is not null) engine?.Remove(lens); engine = null; };
        SizeChanged += (_, _) => { if (lens is { Active: false }) lens.Sync(false); };
        PreviewMouseLeftButtonDown += (_, e) => lens?.Down(e.GetPosition(this), e.OriginalSource as DependencyObject);
        Paint();
    }

    GlassEngine? engine;

    public string? Value
    {
        get => value;
        set { if (value != this.value) { this.value = value; Paint(); lens?.Sync(true); } }
    }

    public void Select(string v)
    {
        if (v == value) return;
        Value = v;
        ValueChanged?.Invoke(v);
    }

    internal bool Moving, Traveling;

    /// <summary>Colours of every option: the selected one white (neutral-400 while the lens travels), the rest neutral-400, white under the pointer.</summary>
    internal void Paint()
    {
        foreach (var o in Items)
        {
            bool sel = o.Data.Value == value;
            var fg = sel ? (Traveling ? Muted : Selected) : (o.Box.IsMouseOver ? Selected : Muted);
            Fade(o.Text, TextBlock.ForegroundProperty, fg, Moving ? 0 : 200);
            if (o.Icon is not null) Fade(o.Icon, Shape.StrokeProperty, fg, Moving ? 0 : 200);
            o.Highlight.BeginAnimation(OpacityProperty, null);
            o.Highlight.Opacity = sel && !Moving ? 1 : 0;
        }
    }

    static void Fade(DependencyObject d, DependencyProperty p, Brush to, int ms)
    {
        var c = ((SolidColorBrush)to).Color;
        if (d.GetValue(p) is SolidColorBrush cur && !cur.IsFrozen)
        {
            if (ms == 0) { cur.BeginAnimation(SolidColorBrush.ColorProperty, null); cur.Color = c; }
            else cur.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(c, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
        }
        else d.SetValue(p, new SolidColorBrush(c));
    }

    internal Option? SelectedOption => Items.FirstOrDefault(o => o.Data.Value == value);

    void Tools.ISimTarget.SimHover(bool on) { }
    void Tools.ISimTarget.SimPress(bool on) { }
}

/// <summary>glass-lens.tsx's view: the lens that slides between options.</summary>
internal sealed class TabsLens : GlassView, ILayerPainter
{
    const double OPTION_UNITS = 80, OPTICS = OPTION_UNITS * 1.35 / 120, TRAVEL_W = 0.12, TRAVEL_H = 0.35;
    const int HOLD = 100, GRACE = 80;
    readonly GlassTabs t;
    record struct Box(double X, double Y, double W, double H, double? R);
    Box? target;
    public bool Active;
    bool pressed, apart, leaving, wasTraveling, moved;
    double? dragX, dragY;
    double downX, downY;
    GlassTabs.Option? downOn;
    Spring mx, my, mw, mh, mr, press, bud = new(1);
    double[] color = [0.25, 0.25, 0.25], surface = [1, 1, 1], track = [1, 1, 1];
    Color selectedColor = Colors.White;
    DispatcherTimer? holdTimer, graceTimer;
    public bool Dragging => dragX is not null && moved;

    public TabsLens(GlassTabs tabs, GlassSurface s) : base(tabs, s) { t = tabs; }

    GlassEngine? E => GlassEngine.Of(t);

    void Place(Box b)
    {
        mx = new(b.X); my = new(b.Y); mw = new(b.W); mh = new(b.H); mr = new(b.R ?? Math.Min(b.W, b.H) / 2);
    }

    void Stop()
    {
        Active = false;
        press = default;
        apart = leaving = false;
        bud = new(1);
        if (target is { } b) Place(b);
        t.Moving = t.Traveling = false;
        t.Paint();
        Dirty = true;
    }

    void Start()
    {
        if (Active || target is null) return;
        Place(target.Value);
        Active = true;
    }

    Box? Measure()
    {
        var o = t.SelectedOption;
        if (o is null || o.Box.ActualWidth < 2) return null;
        var p = o.Box.TranslatePoint(new Point(0, 0), t);
        double w = o.Box.ActualWidth, h = o.Box.ActualHeight;
        color = [0x40 / 255.0, 0x40 / 255.0, 0x40 / 255.0];
        surface = ButtonGlass.SurfaceOf(t);
        var tc = ((SolidColorBrush)t.Background).Color;
        double ta = tc.A / 255.0;
        track = [K.Lerp(surface[0], tc.R / 255.0, ta), K.Lerp(surface[1], tc.G / 255.0, ta), K.Lerp(surface[2], tc.B / 255.0, ta)];
        return new Box(p.X + w / 2, p.Y + h / 2, w, h, null);
    }

    public void Sync(bool slide)
    {
        var old = target;
        var next = Measure();
        if (next is { } n && old is { } o && Math.Abs(n.X - o.X) < 0.5 && Math.Abs(n.Y - o.Y) < 0.5 && Math.Abs(n.W - o.W) < 0.5 && Math.Abs(n.H - o.H) < 0.5) return;
        if (apart) { apart = leaving = false; graceTimer?.Stop(); }
        if (!slide || next is null || old is null || !Visible)
        {
            target = next;
            if (Active && !pressed) Stop();
            return;
        }
        Start();
        target = next;
        t.Moving = true;
        t.Paint();
        E?.Wake();
    }

    (double x, double y, double w, double h)[] Options() => t.Items.Select(o =>
    {
        var p = o.Box.TranslatePoint(new Point(0, 0), t);
        return (p.X + o.Box.ActualWidth / 2, p.Y + o.Box.ActualHeight / 2, o.Box.ActualWidth, o.Box.ActualHeight);
    }).ToArray();

    int Nearest(double x, double y)
    {
        var all = Options();
        int best = -1; double d = double.MaxValue;
        for (int i = 0; i < all.Length; i++) { double dd = Math.Abs(all[i].x - x) + Math.Abs(all[i].y - y) * 4; if (dd < d) { d = dd; best = i; } }
        return best;
    }

    public void Down(Point at, DependencyObject? src)
    {
        if (target is null || !Visible) return;
        var opt = t.Items.FirstOrDefault(o => src is not null && (o.Box == src || o.Box.IsAncestorOf(src)));
        if (opt is null) return;
        holdTimer?.Stop(); graceTimer?.Stop();
        if (leaving) Stop();
        pressed = true;
        moved = false;
        downOn = opt;
        downX = at.X; downY = at.Y;
        bool other = !Active && opt.Data.Value != t.Value;
        if (other) { holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(HOLD) }; holdTimer.Tick += (_, _) => { holdTimer!.Stop(); Appear(); }; holdTimer.Start(); }
        else Start();
        t.CaptureMouse();
        t.MouseMove += OnMove;
        t.MouseLeftButtonUp += OnUp;
        t.LostMouseCapture += OnLost;
        E?.Wake();
    }

    void Appear()
    {
        if (!pressed || Active || target is null || !Visible) return;
        double x = dragX ?? downX;
        int n = Nearest(x, downY);
        if (n < 0) return;
        var all = Options();
        Place(new Box(K.Clamp(x, all.Min(o => o.x), all.Max(o => o.x)), all[n].y, all[n].w, all[n].h, target.Value.R));
        bud = default;
        press = new(1);
        apart = Active = true;
        dragX = x; dragY = downY;
        t.Moving = true;
        t.Paint();
        E?.Wake();
    }

    void Leave()
    {
        graceTimer?.Stop();
        if (!apart || pressed) return;
        leaving = true;
        E?.Wake();
    }

    void OnMove(object s, MouseEventArgs e)
    {
        double x = e.GetPosition(t).X;
        if (!moved && Math.Abs(x - downX) < 4) return;
        moved = true;
        dragX = x;
        if (holdTimer?.IsEnabled == true) { holdTimer.Stop(); Appear(); }
        E?.Wake();
    }

    void OnLost(object s, MouseEventArgs e) => End(false, null);
    void OnUp(object s, MouseButtonEventArgs e) { e.Handled = true; End(true, e.GetPosition(t)); }

    /// <summary>The option whose box holds <paramref name="p"/> (GlassTabs coordinates).</summary>
    GlassTabs.Option? OptionAt(Point p) => t.Items.FirstOrDefault(o =>
    {
        var tl = o.Box.TranslatePoint(new Point(0, 0), t);
        return new Rect(tl, o.Box.RenderSize).Contains(p);
    });

    void End(bool up, Point? at)
    {
        t.MouseMove -= OnMove;
        t.MouseLeftButtonUp -= OnUp;
        t.LostMouseCapture -= OnLost;
        if (t.IsMouseCaptured) t.ReleaseMouseCapture();
        holdTimer?.Stop();
        if (!pressed) return;
        pressed = false;
        var on = downOn; downOn = null;
        if (moved && dragX is double dx && up)
        {
            int n = Nearest(dx, dragY ?? my.X);
            if (n >= 0 && t.Items[n].Data.Value != t.Value) t.Select(t.Items[n].Data.Value);
            else apart = false;
        }
        // Let go over the option the press began on: that is a click, and it chooses the option (after a hold
        // too: the glass that appeared under the press travels on from there). The mouse was captured by the
        // control, so the option itself never sees this release.
        else if (up && on is not null && at is Point p && OptionAt(p) == on && on.Box.IsEnabled)
            t.Select(on.Data.Value);
        if (apart)
        {
            if (!up) Leave();
            else { graceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(GRACE) }; graceTimer.Tick += (_, _) => Leave(); graceTimer.Start(); }
        }
        dragX = dragY = null;
        E?.Wake();
    }

    public override bool Step(double dt)
    {
        if (!Active || target is null) return false;
        var goal = target.Value;
        if (dragX is double dx)
        {
            var all = Options();
            int n = Nearest(dx, dragY ?? my.X);
            if (n >= 0) goal = new Box(K.Clamp(dx, all.Min(o => o.x), all.Max(o => o.x)), all[n].y, all[n].w, all[n].h, goal.R);
        }
        else if (apart) goal = new Box(mx.X, my.X, mw.X, mh.X, goal.R);
        var spring = dragX is not null ? K.Drag : K.Slide;
        bool a = K.Step(ref mx, goal.X, spring, dt);
        bool b = K.Step(ref my, goal.Y, spring, dt);
        bool c = K.Step(ref mw, goal.W, spring, dt);
        bool d = K.Step(ref mh, goal.H, spring, dt);
        bool f = goal.R is double gr && K.Step(ref mr, gr, spring, dt);
        bool traveling = dragX is null && Math.Sqrt((mx.X - goal.X) * (mx.X - goal.X) + (my.X - goal.Y) * (my.X - goal.Y)) > target.Value.W * 0.06;
        if (wasTraveling && !traveling && !pressed && !apart && !leaving) E?.Light(this, brief: true);
        wasTraveling = traveling;
        bool open = pressed || traveling || apart;
        bool trav = open && !leaving && t.Moving;
        if (trav != t.Traveling) { t.Traveling = trav; t.Paint(); }
        bool e = K.Step(ref press, open ? 1 : 0, K.Press, dt);
        bool g = K.Step(ref bud, leaving ? 0 : 1, K.Press, dt);
        if (leaving && bud.X < 0.02) { Stop(); return false; }
        bool moving = a || b || c || d || e || f || g;
        if (!moving && !pressed && !apart && !E.IsLit(this)) Stop();
        return moving;
    }

    public override Lens? GetLens(bool refresh)
    {
        if (!Active || target is null) return null;
        double s = K.Clamp(bud.X, 0, 1.15);
        if (s < 0.02) return null;
        if (!t.Moving) { t.Moving = true; t.Traveling = true; t.Paint(); }
        double p = K.Clamp(press.X, -0.12, 1.15), pc = K.Clamp(press.X), frost = 1 - pc;
        const double padX = 16;
        double tall = Math.Max(target.Value.H, mh.X);
        double padTop = Math.Round(tall * 0.3 + 6, MidpointRounding.AwayFromZero), padBottom = Math.Round(tall * 1.1 + 8, MidpointRounding.AwayFromZero);
        double unit = mh.X / OPTION_UNITS * s;
        double swell = 1 + TRAVEL_H * p;
        double hx = mw.X / 2 * (1 + TRAVEL_W * p) * s, hy = mh.X / 2 * swell * s;
        double bevel = K.Lerp(OPTION_UNITS * 0.42, 62 * OPTICS, pc);
        double radius = 999;
        return new Lens
        {
            Left = -padX, Top = -padTop, Width = t.ActualWidth + 2 * padX, Height = t.ActualHeight + padTop + padBottom,
            Unit = unit, Cx = padX + mx.X, Cy = padTop + my.X, Hx = hx, Hy = hy, Radius = radius, BodyX = 0,
            Bevel = bevel, Shadow = 0.12 * K.Lerp(0.55, 1, pc), ShadowSoftness = 34 * OPTICS * K.Lerp(0.6, 1, pc), ShadowOffset = 22 * OPTICS * K.Lerp(0.5, 1, pc),
            Strength = pc, Color = color, Surface = surface, EdgeClear = 0,
            Refraction = new Refraction { Refract = K.Lerp(6, 37, pc) * OPTICS * K.Lerp(0.06, 1, pc), Magnify = 0.12 * pc, Dispersion = 0.12 * pc, BlurCenter = K.Lerp(0.35, 4, frost), BlurEdge = K.Lerp(2.2, 4, frost), Frost = frost },
            Layers = this,
            ReflectionHeight = tall,
            ScreenDx = mx.X - t.ActualWidth / 2, ScreenDy = my.X - t.ActualHeight / 2,
        };
    }

    // ---- paintOptions: the track and its labels (back), and the labels in the selected colour (front)
    static double Lum(Color c, double[] under)
    {
        double a = c.A / 255.0;
        double L(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * L(K.Lerp(under[0], c.R / 255.0, a)) + 0.7152 * L(K.Lerp(under[1], c.G / 255.0, a)) + 0.0722 * L(K.Lerp(under[2], c.B / 255.0, a));
    }
    double Reads(Color c) { double a = Lum(c, track), b = 0.2126 * L2(track[0]) + 0.7152 * L2(track[1]) + 0.0722 * L2(track[2]); return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05); }
    static double L2(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    Color Through(Color own) => Reads(selectedColor) >= Reads(own) ? selectedColor : own;

    public (byte[] back, byte[]? front) Paint(int devW, int devH, double dpr)
    {
        double padX = -Surface.Box.X, padTop = -Surface.Box.Y;
        // (The box of this frame's lens is set after the draw; use the lens geometry again.)
        var m = GetLens(false);
        if (m is not null) { padX = -m.Left; padTop = -m.Top; }
        byte[] Draw(bool back)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.PushTransform(new TranslateTransform(padX, padTop));
                if (back) dc.DrawRoundedRectangle(t.Background, null, new Rect(0, 0, t.ActualWidth, t.ActualHeight), t.CornerRadius.TopLeft, t.CornerRadius.TopLeft);
                foreach (var o in t.Items)
                {
                    var own = ((SolidColorBrush)o.Text.Foreground).Color;
                    var col = back ? Through(own) : selectedColor;
                    var brush = new SolidColorBrush(col);
                    var tp = o.Text.TranslatePoint(new Point(0, 0), t);
                    var ft = new FormattedText(o.Text.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                        new Typeface(o.Text.FontFamily, o.Text.FontStyle, o.Text.FontWeight, o.Text.FontStretch), o.Text.FontSize, brush, dpr);
                    dc.DrawText(ft, tp);
                    if (o.Icon is not null)
                    {
                        var ipt = o.Icon.TranslatePoint(new Point(0, 0), t);
                        dc.PushTransform(new TranslateTransform(ipt.X, ipt.Y));
                        dc.PushTransform(new ScaleTransform(o.IconSize / 16, o.IconSize / 16));
                        dc.DrawGeometry(null, new Pen(brush, 1.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, o.Icon.Data);
                        dc.Pop(); dc.Pop();
                    }
                }
                dc.Pop();
            }
            var rtb = new RenderTargetBitmap(devW, devH, 96 * dpr, 96 * dpr, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var px = new byte[devW * devH * 4];
            rtb.CopyPixels(px, devW * 4, 0);
            return px;
        }
        return (Draw(true), Draw(false));
    }
}
