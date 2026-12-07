using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Classy.Glass;

namespace Classy.Controls;

/// <summary>
/// The kit's RangeSlider (controls/RangeSlider.tsx), size sm: an 8 px track filled with the accent up to the
/// value, in a 25 px tall area. The thumb is the kit's control glass (Glass\ControlGlass.cs): "a flat white
/// pill" at rest (132 x 68 units) that turns into the hero slider's clear lens (245 x 120) while held, leads
/// the pointer a little, and squashes and stretches with its speed. Arrows / PageUp / PageDown step it.
/// </summary>
public sealed class GlassSlider : Grid, Tools.ISimTarget
{
    // The hero slider's design units (params.ts / engine.ts)
    const double TRACK = 32, PRESS_LEAD = 22;
    static readonly Size LENS = new(245, 120), REST = new(132, 68);
    const double MX = 80, MTOP = 80, MBOTTOM = 220;
    const double MotionStretch = 3, MotionSmoothing = 30, RestFrost = 1;

    readonly double unit, min, max, step;
    readonly View view;
    double value;
    Spring shown, press;
    double stretch;
    bool pressed;
    public event Action<double>? ValueChanged;

    public GlassSlider(double value, double min, double max, double step = 1, double trackHeight = 8)
    {
        this.min = min; this.max = max; this.step = step;
        unit = trackHeight / TRACK;
        Height = REST.Height * unit + 8;
        Cursor = Cursors.Hand;
        Background = Brushes.Transparent;
        Focusable = true;
        FocusVisualStyle = null;
        this.value = Math.Clamp(value, min, max);
        shown = new Spring(Fraction);
        view = new View(this);
        Children.Add(view.Surface);
        Loaded += (_, _) => { view.Fit(); ControlGlass.Add(view); };
        Unloaded += (_, _) => ControlGlass.Remove(view);
        SizeChanged += (_, _) => { view.Fit(); view.Invalidate(); };
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1 : 0.4;
        KeyDown += (_, e) =>
        {
            double d = e.Key switch { Key.Left or Key.Down => -step, Key.Right or Key.Up => step, Key.PageDown => -(max - min) / 10, Key.PageUp => (max - min) / 10, _ => 0 };
            if (e.Key == Key.Home) { SetValue(min, true); e.Handled = true; }
            else if (e.Key == Key.End) { SetValue(max, true); e.Handled = true; }
            else if (d != 0) { SetValue(this.value + d, true); e.Handled = true; }
        };
    }

    public double Value { get => value; set => SetValue(value, false); }

    double Fraction => max > min ? ControlPhysics.Saturate((value - min) / (max - min)) : 0;
    /// <summary>The track's length in design units.</summary>
    double Length => Math.Max(ActualWidth / unit, 1);

    void SetValue(double v, bool user)
    {
        v = Math.Clamp(Math.Round(v / step) * step, min, max);
        if (v == value) return;
        value = v;
        view.Invalidate();
        if (user) ValueChanged?.Invoke(value);
    }

    void SetFraction(double f) => SetValue(min + ControlPhysics.Saturate(f) * (max - min), true);

    /// <summary>RangeSlider.tsx glassCenter: the lens, and its centre along the track (design units).</summary>
    (ControlLens lens, double x) GlassCenter()
    {
        var lens = ControlPhysics.PressedLens(press.X, REST, LENS, RestFrost, GlassOptics.Slider);
        double pc = ControlPhysics.Saturate(press.X);
        double inset = lens.Hx * (1 - 0.44 * pc), length = Length;
        return (lens, Math.Min(length - inset, Math.Max(inset, shown.X * length - PRESS_LEAD * pc)));
    }

    sealed class View : ControlGlassView
    {
        readonly GlassSlider s;
        public View(GlassSlider s) : base(s) { this.s = s; Unit = s.unit; Fit(); }

        public void Fit()
        {
            double areaW = s.ActualWidth, areaH = REST.Height * Unit + 8;
            Width = areaW + MX * 2 * Unit;
            Height = (MTOP + MBOTTOM) * Unit;
            Left = -MX * Unit;
            Top = areaH / 2 - MTOP * Unit;
        }

        public override bool Step(double dt)
        {
            bool moving = ControlPhysics.Step(ref s.shown, s.Fraction, Math.Max(MotionSmoothing, 0.01), 1, dt);
            // "Velocity-driven squash & stretch"
            double speed = s.shown.V * s.Length;
            double target = Math.Max(-0.04, Math.Min(0.04, speed * 3e-5 * MotionStretch));
            s.stretch += (target - s.stretch) * Math.Min(1, dt * 18);
            bool pressing = ControlPhysics.Step(ref s.press, s.pressed ? 1 : 0, ControlPhysics.PressOmega, ControlPhysics.PressZeta, dt);
            return moving || pressing || Math.Abs(s.stretch) > 1e-4;
        }

        public override ControlLens Draw(DrawingContext bg)
        {
            ControlPhysics.DrawTrack(bg, MX * Unit, MTOP * Unit, s.ActualWidth, TRACK * Unit, (MX + s.shown.X * s.Length) * Unit,
                ControlTokens.Track, ControlTokens.Accent);
            var (lens, x) = s.GlassCenter();
            lens.X = MX + x;
            lens.Y = MTOP;
            lens.StretchX = 1 + Math.Abs(s.stretch);
            lens.StretchY = 1 - Math.Abs(s.stretch) * 0.45;
            lens.ShiftX = s.stretch * -60;
            // "The resting thumb is a white pill in both themes; it turns to glass only while held."
            lens.FrostCenter = ControlTokens.PillCenter;
            lens.FrostEdge = ControlTokens.PillEdge;
            return lens;
        }
    }

    // Pointer (RangeSlider.tsx): a press on the glass drags it from where it is; a press on the track jumps there first.
    bool holding;
    double startX, startFraction;
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled || holding) return;
        Focus();
        CaptureMouse();
        holding = true;
        pressed = true;
        var p = e.GetPosition(this);
        double x = p.X;
        var (lens, gx) = GlassCenter();
        double start = Fraction;
        if (Math.Abs(x / unit - gx) > lens.Hx + 8)
        {
            start = x / Math.Max(1, ActualWidth);
            SetFraction(start);
        }
        startX = x; startFraction = start;
        view.PressAt(p);
        view.Invalidate();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!holding) return;
        SetFraction(startFraction + (e.GetPosition(this).X - startX) / Math.Max(1, ActualWidth));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!holding) return;
        Let();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); if (holding) Let(); }

    public void SimHover(bool over) { }
    /// <summary>A scripted press held on the thumb (the clear lens), let go on release.</summary>
    public void SimPress(bool down)
    {
        if (down == pressed) return;
        pressed = down;
        if (down) view.PressAt(new Point(GlassCenter().x * unit, ActualHeight / 2)); else view.Release();
        view.Invalidate();
    }

    void Let()
    {
        holding = false;
        pressed = false;
        view.Release();
        if (IsMouseCaptured) ReleaseMouseCapture();
        view.Invalidate();
    }
}
