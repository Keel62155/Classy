using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Classy.Glass;

namespace Classy.Controls;

/// <summary>
/// The kit's Switch (controls/Switch.tsx), size sm (22 px): "a 60-unit-tall track with a 51-unit frosted knob
/// (iOS proportions)". The track fills with the accent as the knob crosses; the knob is the kit's control
/// glass (Glass\ControlGlass.cs): a white pill at rest that turns into a clear lens 1.55x its size while held
/// or travelling. Drag it, flick it, click it, or Space / Enter.
/// </summary>
public sealed class GlassSwitch : Grid, Tools.ISimTarget
{
    // Design units (Switch.tsx)
    const double TW = 137, TH = 60, KW = 81, KH = 51;
    const double MX = 60, MTOP = 50, MBOTTOM = 130;
    const double LensScale = 1.55, Refraction = 26, KnobBounce = 0.3;
    static readonly double Pad = (TH - KH) / 2, Travel = TW - KW - Pad * 2;
    /// <summary>"A flick: let go while the knob still moves at least `speed` px per ms (over the last `window` ms)."</summary>
    const double FlickSpeed = 0.11, FlickWindow = 80;

    readonly double unit;
    readonly View view;
    bool on;
    Spring pos, press;
    bool pressed;
    double? dragPos;
    // the pointer that holds the knob: where it started, whether it moved, and where it has been lately
    bool holding, moved;
    double startX, startPos;
    readonly List<(double x, double t)> trail = new();
    public event Action<bool>? Toggled;

    public GlassSwitch(bool isOn, double height = 22)
    {
        unit = height / TH;
        Width = TW * unit; Height = TH * unit;
        Cursor = Cursors.Hand;
        Focusable = true;
        FocusVisualStyle = null;
        Background = Brushes.Transparent;
        on = isOn;
        pos = new Spring(on ? 1 : 0);
        view = new View(this);
        Children.Add(view.Surface);
        Loaded += (_, _) => ControlGlass.Add(view);
        Unloaded += (_, _) => ControlGlass.Remove(view);
        IsEnabledChanged += (_, _) => { Opacity = IsEnabled ? 1 : 0.4; Cursor = IsEnabled ? Cursors.Hand : Cursors.No; };
        KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Space or Key.Enter) || !IsEnabled) return;
            if (!e.IsRepeat) { view.KeyLight(true); Set(!on, true); }
            e.Handled = true;
        };
        KeyUp += (_, e) => { if (e.Key is Key.Space or Key.Enter) view.KeyLight(false); };
        LostKeyboardFocus += (_, _) => view.KeyLight(false);
    }

    public bool IsOn { get => on; set => Set(value, false); }

    void Set(bool v, bool user)
    {
        bool changed = v != on;
        on = v;
        view.Invalidate();
        if (changed && user) Toggled?.Invoke(on);
    }

    sealed class View : ControlGlassView
    {
        readonly GlassSwitch s;
        public View(GlassSwitch s) : base(s)
        {
            this.s = s;
            Unit = s.unit;
            Width = (TW + MX * 2) * Unit;
            Height = (TH + MTOP + MBOTTOM) * Unit;
            Left = -MX * Unit;
            Top = -MTOP * Unit;
        }

        public override bool Step(double dt)
        {
            double target = s.dragPos ?? (s.on ? 1 : 0);
            // "The knob swells into the clear lens while it crosses the track, then settles."
            bool travelling = s.dragPos is null && Math.Abs(s.pos.X - target) > 0.08;
            bool a = s.dragPos is not null ? ControlPhysics.Step(ref s.pos, target, 40, 1, dt) : ControlPhysics.Step(ref s.pos, target, 15, 1 - KnobBounce, dt);
            bool b = ControlPhysics.Step(ref s.press, s.pressed || travelling ? 1 : 0, ControlPhysics.PressOmega, ControlPhysics.PressZeta, dt);
            return a || b;
        }

        public override ControlLens Draw(DrawingContext bg)
        {
            ControlPhysics.DrawTrack(bg, MX * Unit, (MTOP + TH / 2) * Unit, TW * Unit, TH * Unit, (MX + TW) * Unit,
                ControlTokens.Track, ControlTokens.Accent, ControlPhysics.Saturate(s.pos.X));
            double k = KH * LensScale / 120;
            var o = GlassOptics.Slider.Scale(k) with { Refraction = Refraction, CornerRadius = 999 };
            var lens = ControlPhysics.PressedLens(s.press.X, new Size(KW, KH), new Size(KW * LensScale, KH * LensScale), 1, o);
            lens.X = MX + Pad + KW / 2 + s.pos.X * Travel;
            lens.Y = MTOP + TH / 2;
            lens.FrostCenter = ControlTokens.PillCenter;
            lens.FrostEdge = ControlTokens.PillEdge;
            return lens;
        }
    }

    // Pointer (Switch.tsx onPointerDown / Move / Up): a press toggles on release; a drag puts the knob where it
    // is let go (past the middle = on), and a flick goes the way it was flicked.
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled || holding) return;
        Focus();
        CaptureMouse();
        holding = true; moved = false; pressed = true;
        var p = e.GetPosition(this);
        startX = p.X; startPos = on ? 1 : 0;
        trail.Clear(); trail.Add((p.X, e.Timestamp));
        view.PressAt(p);
        view.Invalidate();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!holding) return;
        double x = e.GetPosition(this).X, t = e.Timestamp;
        trail.Add((x, t));
        while (trail.Count > 2 && t - trail[0].t > FlickWindow) trail.RemoveAt(0);
        double dx = x - startX;
        if (!moved && Math.Abs(dx) < 3) return;
        moved = true;
        dragPos = ControlPhysics.Saturate(startPos + dx / (Travel * unit));
        view.Invalidate();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!holding) return;
        double x = e.GetPosition(this).X, t = e.Timestamp;
        Let(x, t, false);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        // Taken away (another window, a system gesture): nothing is toggled.
        if (holding) Let(0, 0, true);
    }

    void Let(double x, double t, bool cancelled)
    {
        holding = false;
        pressed = false;
        view.Release();
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (cancelled) { dragPos = null; view.Invalidate(); return; }
        var first = trail.Count > 0 ? trail[0] : (x, t);
        double span = t - first.t;
        double speed = span > 0 && span <= FlickWindow * 2 ? (x - first.x) / span : 0;
        bool next = !moved ? !on : Math.Abs(speed) >= FlickSpeed ? speed > 0 : (dragPos ?? 0) > 0.5;
        dragPos = null;
        Set(next, true);
        view.Invalidate();
    }

    bool simDown;
    public void SimHover(bool over) { }
    /// <summary>A scripted press at the knob, toggling on release (as a click does).</summary>
    public void SimPress(bool down)
    {
        if (down) { simDown = pressed = true; view.PressAt(new Point((Pad + KW / 2 + pos.X * Travel) * unit, ActualHeight / 2)); view.Invalidate(); }
        else if (simDown) { simDown = pressed = false; view.Release(); Set(!on, true); }
    }
}
