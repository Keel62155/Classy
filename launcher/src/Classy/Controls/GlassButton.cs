using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Classy.Glass;

namespace Classy.Controls;

public enum GlassMaterial { Clear, Tinted }
public enum GlassSize { Sm, Md, Lg, Xl }
/// <summary>GlassLayer's droplet (GlassActionButton): none, a separate droplet at the end, or melted into the body.</summary>
public enum GlassDroplet { None, Apart, Merged }

/// <summary>
/// glass-button.tsx + GlassLayer: a button whose look is the kit's glass. Sizes and type follow the kit's
/// classes (sm: h-8 px-4 13px, md: h-10 px-5 14px, lg: h-12 px-6 15px, semibold, a pill unless rounded).
/// </summary>
public class GlassButton : Button, Tools.ISimTarget
{
    void Tools.ISimTarget.SimHover(bool on) => View?.Hover(on);
    void Tools.ISimTarget.SimPress(bool on) => View?.Pressed(on);

    public static readonly DependencyProperty MaterialProperty = DependencyProperty.Register(nameof(Material), typeof(GlassMaterial), typeof(GlassButton), new PropertyMetadata(GlassMaterial.Clear, (d, _) => ((GlassButton)d).Changed()));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(GlassSize), typeof(GlassButton), new PropertyMetadata(GlassSize.Md, (d, _) => ((GlassButton)d).Sized()));
    public static readonly DependencyProperty CornerProperty = DependencyProperty.Register(nameof(Corner), typeof(double), typeof(GlassButton), new PropertyMetadata(double.NaN, (d, _) => ((GlassButton)d).Changed()));

    public GlassMaterial Material { get => (GlassMaterial)GetValue(MaterialProperty); set => SetValue(MaterialProperty, value); }
    public GlassSize Size { get => (GlassSize)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    /// <summary>Corner radius in px; NaN = a pill (rounded-full).</summary>
    public double Corner { get => (double)GetValue(CornerProperty); set => SetValue(CornerProperty, value); }
    /// <summary>Clear glass: how much tint covers the backdrop (0-1). The kit's default is 0.6.</summary>
    public double Tint { get; set; } = 0.6;
    /// <summary>The glass is shaded for this height (GlassLayer restHeight); NaN = its own.</summary>
    public double RestHeight { get; set; } = double.NaN;
    /// <summary>Text colour where the glass is light / dark (data-[glass-tone=…]).</summary>
    public Brush? LightToneForeground { get; set; } = new SolidColorBrush(Color.FromRgb(0x17, 0x17, 0x17));
    public Brush? DarkToneForeground { get; set; } = Brushes.White;

    GlassDroplet droplet;
    /// <summary>GlassLayer `droplet`: the end of the button as a gooey droplet (apart) or melted in (merged).</summary>
    public GlassDroplet Droplet
    {
        get => droplet;
        set
        {
            if (droplet == value) return;
            var from = droplet;
            droplet = value;
            if (from != GlassDroplet.None && value != GlassDroplet.None) View?.Nod();
            View?.Invalidate();
        }
    }
    /// <summary>GlassLayer `pulseHold`: how long a pulse stays swollen (s).</summary>
    public double PulseHold { get; set; } = 0.16;
    /// <summary>GlassLayer `pulse`: the glass swells once, as if hovered and pressed for a moment.</summary>
    public void Pulse() => View?.Pulse();
    /// <summary>--glass-bend: how the content stretches with a pulse (x, y; 1 = not at all).</summary>
    public event Action<double, double>? Bend;
    internal void OnBend(double x, double y) => Bend?.Invoke(x, y);

    static readonly ControlTemplate template = (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate TargetType="Button" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:g="clr-namespace:Classy.Glass;assembly=Classy">
          <Grid Background="Transparent">
            <g:GlassSurface x:Name="PART_Glass" />
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" Margin="{TemplateBinding Padding}" RecognizesAccessKey="False" />
          </Grid>
        </ControlTemplate>
        """);

    internal ButtonGlass? View;

    static GlassButton()
    {
        FocusVisualStyleProperty.OverrideMetadata(typeof(GlassButton), new FrameworkPropertyMetadata(null));
    }

    public GlassButton()
    {
        Template = template;
        FontWeight = FontWeights.SemiBold;
        Foreground = Brushes.White;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        Cursor = System.Windows.Input.Cursors.Hand;
        Sized();
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => { if (View is not null) engine?.Remove(View); engine = null; };
        SizeChanged += (_, _) => View?.Invalidate();
        IsVisibleChanged += (_, _) => View?.Invalidate();
        IsEnabledChanged += (_, _) => { Opacity = IsEnabled ? 1 : 0.4; View?.Invalidate(); };
    }

    void Sized()
    {
        (Height, Padding, FontSize) = Size switch
        {
            GlassSize.Sm => (32.0, new Thickness(16, 0, 16, 0), 13.0),
            GlassSize.Lg => (48.0, new Thickness(24, 0, 24, 0), 15.0),
            GlassSize.Xl => (64.0, new Thickness(32, 0, 32, 0), 18.0),
            _ => (40.0, new Thickness(20, 0, 20, 0), 14.0),
        };
    }

    // The engine the view was added to (an unloaded button has no window to look it up by).
    GlassEngine? engine;

    void Changed() => View?.Invalidate();

    void Attach()
    {
        ApplyTemplate();
        if (GetTemplateChild("PART_Glass") is not GlassSurface s) return;
        View ??= new ButtonGlass(this, s);
        engine = GlassEngine.For(this);
        engine.Add(View);
    }

    protected override void OnMouseEnter(System.Windows.Input.MouseEventArgs e) { base.OnMouseEnter(e); View?.Hover(true); }
    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e) { base.OnMouseLeave(e); View?.Hover(false); }
    protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e) { base.OnIsPressedChanged(e); View?.Pressed(IsPressed); }
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == BackgroundProperty || e.Property == BorderBrushProperty) View?.Invalidate();
    }
}

/// <summary>GlassLayer's view for a button (glass-layer.tsx: step and lens, no droplet, no pull's stretch).</summary>
internal sealed class ButtonGlass : GlassView
{
    readonly GlassButton b;
    Spring press, growX, growY, scale = new(1), drop;
    // glass-layer.tsx: the droplet on its way in (closing), a pulse (settle), a nod, the content's bend
    double closing = 1, settle, nod, bend, bendFrom;
    bool nodDue, bent;
    const double PULSE = 0.16, NOD_AT = 0.15, KICK_X = 24, KICK_Y = 20;
    const double BEND_AMOUNT = 0.5, BEND_IN = 30, BEND_OUT = 5, BEND_EVEN = 4, BEND_BACK = 12;
    bool hovered, pressed;
    double w, h;
    double? corner;
    double[] surface = [1, 1, 1];
    double[] colorFrom = [1, 1, 1], colorTo = [1, 1, 1];
    double colorT = 1;
    bool darkGlass, sampled;

    public ButtonGlass(GlassButton host, GlassSurface s) : base(host, s)
    {
        b = host;
        IsButton = true;
    }

    public void Invalidate() { Dirty = true; GlassEngine.For(b).Wake(); }
    public void Hover(bool on) { hovered = on; if (!on) pressed = false; Invalidate(); }
    public void Pressed(bool on) { pressed = on; GlassEngine.For(b).Wake(); }

    double MaxScale() => 1 + 2 * K.MAX_GROW_PX / Math.Max(w, 1);

    bool HasDroplet => b.Droplet != GlassDroplet.None;

    void PlayNod()
    {
        nodDue = false;
        if (hovered) { growX.V += KICK_X; growY.V += KICK_Y; } else nod = PULSE;
    }

    /// <summary>nodRef: a hover's swell alone; a droplet melting in nods once it is in.</summary>
    public void Nod()
    {
        if (!b.IsEnabled) return;
        if (HasDroplet && b.Droplet == GlassDroplet.Merged && drop.X >= NOD_AT) nodDue = true; else PlayNod();
        Invalidate();
    }

    /// <summary>pulseRef: swells as under a hover and a press at once, lit as by a press at its centre.</summary>
    public void Pulse()
    {
        if (!b.IsEnabled) return;
        if (hovered) { growX.V += KICK_X; growY.V += KICK_Y; }
        settle = Math.Max(0, b.PulseHold);
        GlassEngine.For(b).Light(this);
        Invalidate();
    }

    public override bool Step(double dt)
    {
        bool greeting = settle > 0;
        settle = Math.Max(0, settle - dt);
        bool nodding = nod > 0;
        nod = Math.Max(0, nod - dt);
        double hov = hovered || greeting || nodding ? 1 : 0;
        bool down = pressed || greeting;
        double target = down ? Math.Min(K.PRESS_SCALE, MaxScale()) : hov > 0 ? Math.Min(K.HOVER_SCALE, MaxScale()) : 1;
        bool a = K.Step(ref press, down ? 1 : 0, K.Press, dt);
        bool c1 = K.Step(ref growX, hov, K.HoverX, dt);
        bool c2 = K.Step(ref growY, hov, K.HoverY, dt);
        bool d = K.Step(ref scale, target, K.Press, dt);
        bool apart = b.Droplet == GlassDroplet.Apart && Visible && !pressed;
        bool e = HasDroplet && K.Step(ref drop, apart ? 1 : 0, apart ? K.DropletOut : K.DropletIn, dt);
        closing = K.Clamp(closing + (apart ? -1 : 1) * dt * 12);
        if (nodDue && (apart || drop.X < NOD_AT)) PlayNod();
        // The content follows the glass while the pulse lasts, and lets go as it settles.
        bend = K.Clamp(bend + ((greeting ? 1 : 0) - bend) * Math.Min(1, dt * (greeting ? BEND_IN : BEND_OUT)));
        if (!greeting && bend < 0.004) bend = 0;
        bendFrom = K.Clamp(bendFrom + (hov - bendFrom) * Math.Min(1, dt * (hov > bendFrom ? BEND_EVEN : BEND_BACK)));
        double by = bend * BEND_AMOUNT * 2 * K.HOVER_GROW;
        if (bend > 0 || bent)
        {
            b.OnBend(bend > 0 ? 1 + by * (growX.X - bendFrom) * h / Math.Max(w, 1) : 1, bend > 0 ? 1 + by * (growY.X - bendFrom) : 1);
            bent = bend > 0;
        }
        Grow = scale.X;
        bool fading = 1 - colorT > 0.004;
        colorT = fading ? colorT + (1 - colorT) * Math.Min(1, dt * 14) : 1;
        return a || c1 || c2 || d || e || greeting || nodding || nodDue || bend > 0 || fading;
    }

    /// <summary>engine.ts surfaceColorOf: the first ancestor with a painted background (its colour, alpha left out, as resolveColor gives it).</summary>
    internal static double[] SurfaceOf(DependencyObject from)
    {
        for (var a = VisualTreeHelper.GetParent(from); a is not null; a = VisualTreeHelper.GetParent(a))
        {
            Brush? bg = a switch { Panel p => p.Background, Border bd => bd.Background, Control c => c.Background, _ => null };
            if (bg is SolidColorBrush sc && sc.Color.A > 0 && sc.Opacity > 0) return K.Rgb(sc.Color.R, sc.Color.G, sc.Color.B);
        }
        return [0, 0, 0];
    }

    public override Lens? GetLens(bool refresh)
    {
        bool clear = b.Material == GlassMaterial.Clear;
        if (refresh || !sampled)
        {
            w = b.ActualWidth;
            h = b.ActualHeight;
            corner = double.IsNaN(b.Corner) || b.Corner >= Math.Min(w, h) / 2 - 0.5 ? null : b.Corner;
            surface = SurfaceOf(b);
            if (clear)
            {
                double[] tc = K.Luminance(surface) > 0.5 ? [1, 1, 1] : [0, 0, 0];
                darkGlass = K.Luminance(tc) <= 0.5;
                b.Foreground = darkGlass ? b.DarkToneForeground : b.LightToneForeground;
                colorFrom = colorTo = tc;
                colorT = 1;
            }
            else
            {
                var fill = b.Background as SolidColorBrush;
                double alpha = fill is null ? 0 : fill.Color.A / 255.0 * fill.Opacity;
                double[] next = fill is null ? surface : K.MixRgb(surface, K.Rgb(fill.Color.R, fill.Color.G, fill.Color.B), alpha);
                var now = sampled ? K.MixRgb(colorFrom, colorTo, colorT) : next;
                bool changed = sampled && now.Zip(next).Any(p => Math.Abs(p.First - p.Second) > 0.004);
                colorFrom = now; colorTo = next;
                colorT = changed ? 0 : 1;
                if (changed) GlassEngine.For(b).Wake();
            }
            sampled = true;
        }
        if (w < 2 || h < 2) return null;
        double p = K.Clamp(press.X, -0.12, 1.15);
        double s = Math.Max(0.5, scale.X);
        double k = K.Lerp(1, Math.Min(K.PRESS_SCALE, MaxScale()), p) / s;
        double grow = h * K.HOVER_GROW / s;
        double sh = Math.Max(1, double.IsNaN(b.RestHeight) ? h : b.RestHeight);
        double hy = h / 2 * k + grow * growY.X;
        double t = HasDroplet ? K.Clamp(drop.X, 0, 1.06) : 0;
        double pull = h * (1 + K.DROPLET_GAP) * t;
        // Swollen, the droplet's end sits a little off the body's; it joins it as the two become one.
        double dropX = (w / 2 - h / 2) * k + grow * K.Lerp(growX.X - growY.X, growX.X * 0.5, K.Smooth(0, 0.15, t));
        double reach = Math.Max(w / 2 * k + grow * growX.X, t > 0.001 ? dropX + hy : 0);
        int melt = (int)Math.Ceiling(Math.Min(Math.Max(1.2 * h, 2), 6) / 4) + 3;
        double softly = 34 * 1.5;
        double below = (22 * 1.6 + softly) / K.DESIGN_HEIGHT;
        double padX = Math.Max(Math.Max(8, Math.Ceiling(reach - w / 2 + 2)), melt);
        double above = Math.Max(Math.Max(10, Math.Ceiling(hy - h / 2 + 2)), melt);
        double padBottom = Math.Round(sh * Math.Max(0.8, below + 0.08) + 4, MidpointRounding.AwayFromZero);
        double padTop = above;
        double pc = K.Clamp(press.X);
        double unit = sh / K.DESIGN_HEIGHT;
        double bevel = K.Lerp(K.DESIGN_HEIGHT * 0.42, 62, pc);
        double radius = corner is null ? 999 : corner.Value * (hy / (h / 2));
        const double strength = 1;
        var m = new Lens
        {
            Left = -padX, Top = -padTop, Width = w + 2 * padX, Height = h + padTop + padBottom,
            Unit = unit, Cx = padX + w / 2, Cy = padTop + h / 2,
            Hx = (w / 2 - pull / 2) * k + grow * growX.X, Hy = hy,
            BodyX = -pull / 2 * k,
            Radius = radius,
            Bevel = corner is null ? bevel : Math.Min(bevel, radius / unit * 1.2),
            Band = corner is null || HasDroplet ? double.NaN : bevel * 0.35,
            Shadow = 0.12 * K.Lerp(0.55, 1, pc) / strength,
            ShadowSoftness = 34 * K.Lerp(0.6, 1, pc),
            ShadowOffset = 22 * K.Lerp(0.5, 1, pc),
            Strength = strength,
            Color = K.MixRgb(colorFrom, colorTo, colorT),
            Surface = surface,
            EdgeClear = 0.2,
            ReflectionHeight = clear ? sh : null,
            Refraction = clear ? new Refraction { Refract = K.Lerp(44, 37, pc), Magnify = 0, Dispersion = 0.12, BlurCenter = 0.35, BlurEdge = 2.2, Frost = K.Clamp(b.Tint), Blur = 0 } : null,
        };
        if (clear) m.BorderAlpha = 1;
        if (t > 0.001)
        {
            // The gooey bridge opens as the droplet leaves and closes once it has snapped; on its way in it only fills the dip.
            double bridge = h * 0.34 * K.Smooth(0, 0.15, t) * (1 - K.Smooth(0.8, 1, t));
            double dip = Math.Sqrt(hy * hy + pull * k / 2 * (pull * k / 2)) - hy;
            m.Droplet = (dropX, hy, K.Lerp(bridge, Math.Min(bridge, 4 * dip), closing));
        }
        return m;
    }
}
