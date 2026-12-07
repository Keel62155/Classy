using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Classy.Glass;

namespace Classy.Controls;

public sealed record SelectOption(string Value, string Label);

/// <summary>
/// glass-select.tsx + GlassPopup (glass-popup.tsx, opening 'stretch', matchWidth): a select whose list is
/// one body of liquid glass with its trigger. It swells out of the whole button, holds on by a neck that
/// thins and snaps, and closes by the same motion played backwards. Two glasses draw the one shape: the
/// control's own (under its label, inside its box) and the surface's (in the window's top layer, outside
/// that box), as the kit's two canvases do. Numbers are the kit's (GOOEY, CARD, LINE, GLOW).
/// </summary>
public class GlassSelect : Grid, Tools.ISimTarget
{
    // ------------------------------------------------------------------ the kit's numbers
    const double TINT = 0.6;
    static class CARD { public const double tint = 0.6, darkTint = 0.6, blur = 10.25, frostMix = 0.89, frostEdge = 1.15, saturation = 1.5, bendCurve = 12, bendDepth = 0.7; }
    static class LINE { public const double alpha = 0.08, darkAlpha = 0.79, width = 0.3; }
    static class TUNE
    {
        public const double weight = 6, openSpeed = 11, openDamping = 1, closeSpeed = 26, detachAt = 0.1, snapSpeed = 5.6, neckSoftness = 50, neckPull = 11,
            kick = 6, recoilSpeed = 4, recoilDamping = 1, triggerJolt = 0, panelJolt = 0, triggerSag = 6, itemsAt = 0.85, itemsGap = 0.06, itemsFade = 0.22,
            smallNeckSoftness = 14, smallEdgeFade = 1, smallEdgeReach = 0.5, smallNeck = 0.6, smallNeckWide = 1.2;
    }
    const double TRIGGER_PAD = 16, SEAM_OVERLAP = 1, PAD = 28, PAD_BOTTOM = 56, LIST_OUT = 0.07, NEAR_EDGE = 0.3, SETTLE = 0.16, SIDE_OFFSET = 12;
    static readonly SpringTune ATTACH = new(28, 1), LET_GO = new(16, 1);

    // ------------------------------------------------------------------ parts
    readonly GlassSurface triggerSurface = new();
    readonly TextBlock label = new() { FontSize = 15, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(20, 0, 8, 0) };
    readonly Path chevron = new()
    {
        Data = Geometry.Parse("M4,6 L8,10 L12,6"), StrokeThickness = 2 * 16 / 24.0, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round, Width = 16, Height = 16, Opacity = 0.6, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center,
    };
    readonly Grid content = new() { Visibility = Visibility.Collapsed };
    readonly GlassSurface panelSurface = new();
    readonly Grid shadowHost = new() { IsHitTestVisible = false };
    readonly Border list = new() { Margin = new Thickness(6), CornerRadius = new CornerRadius(18) };
    readonly ScrollViewer scroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 288, Focusable = false };
    readonly StackPanel listPanel = new();
    readonly Border dismiss = new() { Background = Brushes.Transparent, Visibility = Visibility.Collapsed };
    readonly List<Border> items = new();
    TriggerGlass? triggerView;
    PanelGlass? panelView;
    FrameworkElement? root;
    Window? window;

    public event Action<string>? ValueChanged;
    public IReadOnlyList<SelectOption> Options { get; private set; } = [];
    string value = "";
    public string Value { get => value; set => SetValue(value, false); }
    public string Placeholder { get; set; } = "";

    public GlassSelect(IReadOnlyList<SelectOption> options, string value)
    {
        Width = 224;
        Height = 48;
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        Focusable = true;
        FocusVisualStyle = null;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetColumnSpan(triggerSurface, 2);
        Children.Add(triggerSurface);
        Children.Add(label);
        SetColumn(chevron, 1);
        Children.Add(chevron);
        foreach (var e in new UIElement[] { label, chevron }) { e.RenderTransformOrigin = new Point(0.5, 0.5); e.RenderTransform = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } }; }

        content.Children.Add(shadowHost);
        content.Children.Add(panelSurface);
        scroller.Content = listPanel;
        list.Child = scroller;
        list.Clip = null;
        content.Children.Add(list);
        list.SizeChanged += (_, _) => list.Clip = new RectangleGeometry(new Rect(0, 0, list.ActualWidth, list.ActualHeight), 18, 18);
        dismiss.MouseLeftButtonDown += (_, e) => { OnDismiss(e.GetPosition(root)); e.Handled = true; };
        dismiss.MouseRightButtonDown += (_, e) => { Close(); e.Handled = true; };
        dismiss.MouseWheel += (_, e) => { Close(); };

        SetOptions(options, value);
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        SizeChanged += (_, _) => Invalidate();
        IsEnabledChanged += (_, _) => { Opacity = IsEnabled ? 1 : 0.4; Invalidate(); };
    }

    public void SetOptions(IReadOnlyList<SelectOption> options, string selected)
    {
        Options = options;
        listPanel.Children.Clear();
        items.Clear();
        foreach (var o in options)
        {
            var tb = new TextBlock { Text = o.Label, FontSize = 15, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var item = new Border { Height = 40, CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 0, 14, 0), Background = Brushes.Transparent, Child = tb, Tag = o.Value, Opacity = 0, RenderTransform = new TranslateTransform(0, 6) };
            item.MouseEnter += (_, _) => Highlight(item);
            item.MouseLeave += (_, _) => { if (highlighted == item) Highlight(null); };
            item.MouseLeftButtonDown += (_, e) => { pickDown = item; Light(e.GetPosition(root), 1, true); e.Handled = true; };
            item.MouseLeftButtonUp += (_, e) => { if (pickDown == item) Pick(o.Value); pickDown = null; e.Handled = true; };
            items.Add(item);
            listPanel.Children.Add(item);
        }
        SetValue(selected, false);
        Tone();
    }

    Border? highlighted, pickDown;

    void SetValue(string v, bool raise)
    {
        bool changed = v != value;
        value = v;
        var o = Options.FirstOrDefault(x => x.Value == v);
        label.Text = o?.Label ?? Placeholder;
        foreach (var it in items) ((TextBlock)it.Child).FontWeight = (string)it.Tag == v ? FontWeights.SemiBold : FontWeights.Medium;
        if (raise && changed) ValueChanged?.Invoke(v);
    }

    void Highlight(Border? item)
    {
        highlighted = item;
        var hl = new SolidColorBrush(lightTone ? Color.FromArgb(0x14, 0, 0, 0) : Color.FromArgb(0x1F, 255, 255, 255));
        foreach (var it in items) it.Background = it == item ? hl : Brushes.Transparent;
    }

    void Tone()
    {
        var fg = lightTone ? new SolidColorBrush(Color.FromRgb(0x17, 0x17, 0x17)) : Brushes.White;
        label.Foreground = fg;
        chevron.Stroke = fg;
        foreach (var it in items) ((TextBlock)it.Child).Foreground = fg;
        if (highlighted is not null) Highlight(highlighted);
    }

    // ------------------------------------------------------------------ attach to the window
    void Attach()
    {
        window = Window.GetWindow(this);
        root = window?.Content as FrameworkElement;
        if (window is null || root is null) return;
        var layer = Overlay.Of(this);
        if (dismiss.Parent is null) layer.Children.Add(dismiss);
        if (content.Parent is null) layer.Children.Add(content);
        var engine = GlassEngine.For(this);
        triggerView ??= new TriggerGlass(this, triggerSurface) { AlsoHides = [content] };
        panelView ??= new PanelGlass(this, content, panelSurface) { AlsoHides = [this] };
        panelView.Drawn = () =>
        {
            if (panelDrawn) return;
            panelDrawn = true;
            if (triggerView is not null) triggerView.Dirty = true;
        };
        engine.Add(triggerView);
        engine.Add(panelView);
        window.PreviewKeyDown += OnWindowKey;
        window.Deactivated += OnDeactivated;
        window.SizeChanged += OnWindowSize;
    }

    void Detach()
    {
        if (window is null) return;
        var engine = GlassEngine.For(window);
        if (triggerView is not null) engine.Remove(triggerView);
        if (panelView is not null) engine.Remove(panelView);
        window.PreviewKeyDown -= OnWindowKey;
        window.Deactivated -= OnDeactivated;
        window.SizeChanged -= OnWindowSize;
        if (dismiss.Parent is Panel p1) p1.Children.Remove(dismiss);
        if (content.Parent is Panel p2) p2.Children.Remove(content);
        isOpen = false;
        Release();
    }

    void OnDeactivated(object? s, EventArgs e) => Close();
    void OnWindowSize(object? s, SizeChangedEventArgs e) => Close(true);

    void OnWindowKey(object sender, KeyEventArgs e)
    {
        if (isOpen)
        {
            if (e.Key == Key.Escape) { Close(true); e.Handled = true; }
            else if (e.Key is Key.Down or Key.Up)
            {
                int i = highlighted is null ? items.FindIndex(x => (string)x.Tag == value) : items.IndexOf(highlighted);
                i = Math.Clamp(i + (e.Key == Key.Down ? 1 : -1), 0, items.Count - 1);
                Highlight(items[i]);
                items[i].BringIntoView();
                e.Handled = true;
            }
            else if (e.Key is Key.Enter or Key.Space && highlighted is not null)
            {
                byKey = true;
                var c = highlighted.TranslatePoint(new Point(highlighted.ActualWidth / 2, highlighted.ActualHeight / 2), root);
                Light(c, 1, true);
                Pick((string)highlighted.Tag, true);
                e.Handled = true;
            }
        }
        else if (IsKeyboardFocused && e.Key is Key.Enter or Key.Space or Key.Down or Key.Up)
        {
            byKey = true;
            Open();
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ pointer
    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); if (IsEnabled) { hovered = true; Wake(); } }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); pressed = hovered = false; Wake(); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled || isOpen) return;
        byKey = false;
        pressed = true;
        Focus();
        Light(e.GetPosition(root));
        e.Handled = true;
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!pressed) return;
        // The surface opens when the press is let go on the control, not when it lands.
        pressed = false;
        Open();
        e.Handled = true;
    }

    void Tools.ISimTarget.SimHover(bool on) { hovered = on; if (!on) pressed = false; Wake(); }
    void Tools.ISimTarget.SimPress(bool on)
    {
        if (on) { if (isOpen) return; pressed = true; Light(TriggerRect().Center()); }
        else if (pressed) { pressed = false; Open(); }
        Wake();
    }

    /// <summary>A press outside the open surface closes it; on the control itself it lights the control.</summary>
    void OnDismiss(Point p)
    {
        byKey = false;
        if (TriggerRect().Contains(p)) Light(p, 1, false, false);
        Close();
    }

    /// <summary>For scripts: a choice made as a pointer makes it, lit where it lands.</summary>
    public void SimPick(string v)
    {
        var item = items.FirstOrDefault(x => (string)x.Tag == v);
        if (item is null || root is null) return;
        Light(item.TranslatePoint(new Point(item.ActualWidth / 2, item.ActualHeight / 2), root), 1, true);
        Pick(v);
    }
    public void SimHighlight(string v) => Highlight(items.FirstOrDefault(x => (string)x.Tag == v));

    void Pick(string v, bool key = false)
    {
        SetValue(v, true);
        Close(key);
    }

    public void Open()
    {
        if (isOpen || root is null) return;
        isOpen = true;
        content.Width = ActualWidth;
        content.Visibility = Visibility.Visible;
        dismiss.Width = root.ActualWidth;
        dismiss.Height = root.ActualHeight;
        dismiss.Visibility = Visibility.Visible;
        Highlight(null);
        Place();
        if (triggerView is not null) triggerView.Repaint = true;
        if (panelView is not null) { panelView.Dirty = true; panelView.Repaint = true; }
        Wake();
    }

    public void Close(bool key = false)
    {
        if (!isOpen) return;
        if (key) byKey = true;
        isOpen = false;
        dismiss.Visibility = Visibility.Collapsed;
        Wake();
    }

    /// <summary>Below the control (sideOffset 12), or above it when the window has no room below.</summary>
    void Place()
    {
        if (root is null) return;
        content.UpdateLayout();
        content.Measure(new Size(ActualWidth, double.PositiveInfinity));
        double h = content.DesiredSize.Height;
        var a = TriggerRect();
        double top = a.Bottom + SIDE_OFFSET;
        if (top + h > root.ActualHeight - 8 && a.Top - SIDE_OFFSET - h >= 8) top = a.Top - SIDE_OFFSET - h;
        Canvas.SetLeft(content, Math.Round(a.Left));
        Canvas.SetTop(content, Math.Round(top));
        content.UpdateLayout();
    }

    /// <summary>The surface has gone back into its control: it leaves.</summary>
    void Release()
    {
        if (content.Visibility != Visibility.Collapsed) content.Visibility = Visibility.Collapsed;
        panelSurface.Hide();
        panelDrawn = false;
    }

    void Invalidate()
    {
        if (triggerView is not null) triggerView.Dirty = true;
        if (panelView is not null) panelView.Dirty = true;
        Wake();
    }

    void Wake() { if (window is not null) GlassEngine.For(window).Wake(); }

    // ------------------------------------------------------------------ the motion (createMorph, 'stretch')
    Spring open, bridge, recoil;
    Spring swPress, swX, swY, swScale = new(1);
    Spring glow, glowSpread;
    Point glowAt;
    double glowHold, glowLevel, glowSmall;
    bool glowWide, glowList;
    bool hovered, pressed, isOpen, byKey, wasOpen;
    double settle;
    bool wasShut = true, moving, joined, wasJoined, pushed, snapped, panelDrawn;
    readonly List<(double t, double open, double bridge, double rc, double reveal, bool snapped)> rec = new();
    double recT;
    double? rewind;
    int dir = 1;
    double[] surface = [1, 1, 1], tint = [1, 1, 1], cardTint = [1, 1, 1];
    double cover = TINT, cardCover = CARD.tint;
    bool lightTone = true;
    const double panelRadius = 24;
    double reveal, outAmount;

    static double Smallness(double w, double h) => 1 - K.Smooth(2, 2.4, w / Math.Max(h, 1));
    K.Glow GlowTune() => K.Glow.Mix(glowSmall);

    /// <summary>Light at this point (window DIPs), or at the control's centre (see light() in glass-popup.tsx).</summary>
    void Light(Point? at, double gain = 1, bool inList = false, bool? wideArg = null)
    {
        bool wide = wideArg ?? (!inList && !isOpen);
        var r = TriggerRect();
        if (glow.X < 0.08) glowSpread = default;
        double reach = inList ? double.PositiveInfinity : 0.5;
        glowAt = at is null ? default : new Point(K.Clamp(at.Value.X - (r.Left + r.Width / 2), -r.Width * reach, r.Width * reach), K.Clamp(at.Value.Y - (r.Top + r.Height / 2), -r.Height * reach, r.Height * reach));
        glowSmall = Smallness(ActualWidth, ActualHeight);
        var tune = GlowTune();
        glowLevel = Math.Min(Math.Max(glow.X, 0) + gain * (inList ? tune.select : 1), tune.stack);
        glowWide = wide;
        glowList = inList;
        glowHold = tune.hold;
        Wake();
    }

    bool StepGlow(double dt)
    {
        bool opening = glowWide && isOpen;
        var tune = GlowTune();
        bool on = opening ? open.X < tune.coverUntil : pressed || glowHold > 0;
        glowHold = Math.Max(0, glowHold - dt);
        bool a = K.Step(ref glow, on ? glowLevel : 0, new SpringTune(on ? tune.riseSpeed : opening ? tune.coverFadeSpeed : tune.fadeSpeed, 1), dt);
        bool b = K.Step(ref glowSpread, on || glow.X > 0.004 ? 1 : 0, new SpringTune(tune.spreadSpeed, 1), dt);
        return glowHold > 0 || a || (b && glow.X > 0.004);
    }

    double MaxScale() => 1 + 2 * K.MAX_GROW_PX / Math.Max(ActualWidth, 1);

    bool StepSwell(double dt, bool still)
    {
        bool shut = !isOpen && open.X < 0.004;
        if (still)
        {
            swPress = swX = swY = default;
            swScale = new Spring(1);
            glow = glowSpread = default;
            glowHold = 0;
            if (triggerView is not null) triggerView.Grow = 1;
            settle = 0;
            wasShut = shut;
            return false;
        }
        // The popup has just gone back in: the control takes it like a hover, and lets go again.
        if (shut && !wasShut) settle = SETTLE;
        wasShut = shut;
        bool greeting = settle > 0;
        settle = Math.Max(0, settle - dt);
        double hov = (hovered || greeting) && shut ? 1 : 0;
        bool down = pressed && shut;
        double target = down ? Math.Min(K.PRESS_SCALE, MaxScale()) : hov > 0 ? Math.Min(K.HOVER_SCALE, MaxScale()) : 1;
        bool a = K.Step(ref swPress, down ? 1 : 0, K.Press, dt);
        bool b = K.Step(ref swX, hov, K.HoverX, dt);
        bool c = K.Step(ref swY, hov, K.HoverY, dt);
        bool d = K.Step(ref swScale, target, K.Press, dt);
        if (triggerView is not null) triggerView.Grow = swScale.X;
        bool e = StepGlow(dt);
        return a || b || c || d || e || greeting;
    }

    bool StepItems(double goal, double dt, bool still, double? fixedReveal = null)
    {
        if (fixedReveal is not null)
        {
            // Rewinding: the list is wherever it was at that moment of the opening, and fades ahead of the glass.
            reveal = fixedReveal.Value;
            outAmount = Math.Max(0, outAmount - dt / LIST_OUT);
        }
        else if (still) { reveal = goal > 0 ? 99 : 0; outAmount = goal; }
        else if (goal > 0)
        {
            outAmount = 1;
            if (open.X > TUNE.itemsAt) reveal = Math.Min(reveal + dt, 99);
        }
        else
        {
            outAmount = Math.Max(0, outAmount - dt / LIST_OUT);
            if (outAmount == 0) reveal = 0;
        }
        double fade = Math.Max(TUNE.itemsFade, 0.01);
        if (Math.Abs(list.Opacity - outAmount) > 1e-4) list.Opacity = outAmount;
        for (int i = 0; i < items.Count; i++)
        {
            double inn = K.Clamp((reveal - i * TUNE.itemsGap) / fade);
            var it = items[i];
            if (Math.Abs(it.Opacity - inn) > 1e-4) it.Opacity = inn;
            var tt = (TranslateTransform)it.RenderTransform;
            double y = (1 - inn) * 6;
            if (Math.Abs(tt.Y - y) > 1e-3) tt.Y = y;
        }
        bool arriving = (goal > 0 || fixedReveal is not null) && reveal < items.Count * TUNE.itemsGap + TUNE.itemsFade;
        return goal > 0 ? arriving : outAmount > 0;
    }

    bool Advance(double dt, bool still)
    {
        double goal = isOpen ? 1 : 0;
        bool live = PanelRect() is not null;
        if (still)
        {
            open = new Spring(goal);
            bridge = recoil = default;
            StepItems(goal, dt, true);
            rec.Clear();
            rewind = null;
            if (goal == 0) Release();
            return moving = false;
        }
        if (goal > 0 && open.X == 0 && !pushed)
        {
            // Opened without a press (the keyboard): the light starts at the control's centre.
            if (!pressed && glowHold == 0 && glow.X < 0.08) Light(null, 1, false, true);
            rec.Clear();
            recT = 0;
        }
        // Closing is the opening played backwards: the same frames, in reverse.
        if (goal == 0 && rewind is null && rec.Count > 1 && open.X > 0.004)
        {
            // Skip the settled tail, where nothing visible is left to undo.
            double shown = items.Count * TUNE.itemsGap + TUNE.itemsFade;
            int i = rec.Count - 1;
            while (i > 0 && rec[i].open >= 0.995 && rec[i].bridge <= 0.02 && rec[i].reveal >= shown) i--;
            rewind = rec[Math.Min(i + 1, rec.Count - 1)].t;
        }
        if (goal > 0 && rewind is not null)
        {
            // Reopened on the way back: the opening carries on from this very frame.
            double at = rewind.Value;
            rec.RemoveAll(f => f.t > at);
            recT = at;
            rewind = null;
            open.V = bridge.V = recoil.V = 0;
            pushed = open.X > 0.02;
        }
        if (rewind is not null)
        {
            rewind -= dt * (TUNE.closeSpeed / Math.Max(TUNE.openSpeed, 0.1));
            if (rewind <= 0)
            {
                rewind = null;
                rec.Clear();
                open = bridge = recoil = default;
                pushed = snapped = wasJoined = false;
                StepItems(0, dt, true);
                Release();
                Invalidate();
                return moving = false;
            }
            int j = rec.Count - 2;
            while (j > 0 && rec[j].t > rewind) j--;
            var f0 = rec[j];
            var f1 = rec[j + 1];
            double u = K.Clamp((rewind.Value - f0.t) / Math.Max(f1.t - f0.t, 1e-4));
            open.X = K.Lerp(f0.open, f1.open, u);
            bridge.X = K.Lerp(f0.bridge, f1.bridge, u);
            recoil.X = K.Lerp(f0.rc, f1.rc, u);
            open.V = bridge.V = recoil.V = 0;
            snapped = f0.snapped;
            wasJoined = joined;
            StepItems(0, dt, false, K.Lerp(f0.reveal, f1.reveal, u));
            return moving = true;
        }
        double weight = Math.Max(TUNE.weight, 0.1);
        double kick = TUNE.kick / weight;
        bool m1 = K.Step(ref open, goal, goal > 0 ? new SpringTune(TUNE.openSpeed, TUNE.openDamping) : new SpringTune(TUNE.closeSpeed, 0.7), dt);
        bool attached = live && (goal > 0 ? open.X < TUNE.detachAt : true);
        bool m2 = K.Step(ref bridge, attached ? 1 : 0, attached || goal == 0 ? ATTACH : snapped ? LET_GO : new SpringTune(TUNE.snapSpeed, 1), dt);
        // Jolts: the panel pushing out, the neck snapping, the panel bumping back in.
        if (goal > 0 && !pushed && open.X > 0.02) { pushed = true; recoil.V += kick * 0.5; }
        if (goal == 0) pushed = snapped = false;
        if (wasJoined && !joined && goal > 0 && !snapped) { snapped = true; recoil.V += kick; }
        if (!wasJoined && joined && goal == 0) recoil.V += kick * 0.5;
        wasJoined = joined;
        bool m3 = K.Step(ref recoil, 0, new SpringTune(TUNE.recoilSpeed / Math.Sqrt(weight), Math.Min(TUNE.recoilDamping, 0.999)), dt);
        // The jolt dies out slowly: for its last seconds it moves the glass by less than a fiftieth of a pixel. That is rest.
        if (m3 && Math.Abs(recoil.X) < 0.006 && Math.Abs(recoil.V) < 0.02) { recoil = default; m3 = false; }
        bool m4 = StepItems(goal, dt, false);
        // Only once nothing of the panel shows outside the trigger.
        if (goal == 0 && open.X < 0.004 && content.Visibility == Visibility.Visible) Release();
        moving = m1 || m2 || m3 || m4;
        if (goal > 0 && moving && rec.Count < 1500)
        {
            recT += dt;
            rec.Add((recT, open.X, bridge.X, recoil.X, reveal, snapped));
        }
        return moving;
    }

    /// <summary>The one place the springs advance (the trigger's view step); the surface's view reports the same answer.</summary>
    bool StepAll(double dt)
    {
        measured = null;
        bool now = isOpen;
        bool snap = now != wasOpen && byKey;
        wasOpen = now;
        bool morphing = Advance(dt, snap);
        return StepSwell(dt, snap) || morphing;
    }

    // ------------------------------------------------------------------ the shape (measure)
    internal sealed class Lit { public double X, Y, R, Amount, Blob, Spill; }
    internal sealed class Shape
    {
        public Rect A, Seam;
        public Rect? C;
        public double Sc, Bcx, Bcy, Bhx, Bhy, T, Card, Out, SwayY, SwaySx, SwaySy;
        public Blob? Blob;
        public Lit? Lit;
        public bool Parted;
    }
    Shape? measured;

    internal Rect TriggerRect()
    {
        if (root is null || !root.IsAncestorOf(this)) return Rect.Empty;
        var c = TransformToAncestor(root).Transform(new Point(ActualWidth / 2, ActualHeight / 2));
        return new Rect(c.X - ActualWidth / 2, c.Y - ActualHeight / 2, ActualWidth, ActualHeight);
    }

    Rect? PanelRect()
    {
        if (content.Visibility != Visibility.Visible || content.ActualHeight < 2 || content.ActualWidth < 2) return null;
        return new Rect(Canvas.GetLeft(content), Canvas.GetTop(content), content.ActualWidth, content.ActualHeight);
    }

    BlobMaterial SurfaceGlass() => new()
    {
        Frost = cardCover, Blur = CARD.blur, BendCurve = CARD.bendCurve, BendDepth = CARD.bendDepth,
        BorderAlpha = lightTone ? LINE.alpha : LINE.darkAlpha, BorderWidth = LINE.width, Color = cardTint, Saturation = CARD.saturation, BorderShade = lightTone ? 0 : 1,
    };

    internal Shape? Measure()
    {
        if (measured is not null) return measured;
        var a = TriggerRect();
        if (a.IsEmpty || a.Width < 2 || a.Height < 2) return null;
        double sc = Math.Max(0.5, Math.Round(swScale.X, 4));
        glowSmall = Smallness(a.Width, a.Height);
        double sk = K.Lerp(1, Math.Min(K.PRESS_SCALE, MaxScale()), K.Clamp(swPress.X, -0.12, 1.15));
        double grow = a.Height * K.HOVER_GROW;
        var c = PanelRect();
        double b = K.Clamp(bridge.X, 0, 1.1);
        double rc = Math.Round(recoil.X * 128) / 128;
        if (c is { } c0) dir = c0.Top < a.Top ? -1 : 1;
        double hold = c is not null ? b * K.Smooth(0, 0.6, K.Clamp(open.X)) : 0;
        double acx = a.Left + a.Width / 2, acy = a.Top + a.Height / 2;
        var s = new Shape { A = a, C = c, Sc = sc };
        s.Bcx = acx;
        s.Bcy = acy + dir * (TUNE.triggerSag * hold - TUNE.triggerJolt * rc);
        s.Bhx = (a.Width / 2 * sk + grow * swX.X) - 1.5 * hold + 3.2 * rc;
        s.Bhy = (a.Height / 2 * sk + grow * swY.X) + hold - 2 * rc;
        joined = false;
        if (c is { } cr)
        {
            double y = K.Clamp(open.X, -0.04, 1.08);
            double t0 = K.Clamp(y);
            double edge = dir < 0 ? a.Top : a.Bottom;
            double panelNear = dir < 0 ? cr.Bottom : cr.Top;
            double panelFar = dir < 0 ? cr.Top : cr.Bottom;
            double jolt = dir * TUNE.panelJolt * rc * K.Smooth(0, 0.35, t0);
            double near = K.Lerp(edge - dir * 6, panelNear - dir * TUNE.neckPull * b, K.Smooth(0, NEAR_EDGE, t0)) + jolt;
            double far = K.Lerp(edge - dir, panelFar, y) + jolt * 0.5;
            double hx = K.Lerp(a.Width * 0.3, cr.Width / 2, y) * (1 - 0.012 * rc);
            double hy = Math.Max(Math.Abs(far - near) / 2, 0.5);
            s.Out = K.Smooth(0, 48, dir * (far - edge));
            double small = 1 - K.Smooth(2, 2.4, a.Width / a.Height);
            double k = Math.Max(K.Lerp(TUNE.neckSoftness, TUNE.smallNeckSoftness, small) * b * K.Smooth(0, 90, dir * (far - edge)), 0.05);
            // Two facing edges stay bridged while the softness is over twice the gap between them.
            joined = k > 2 * Math.Max(dir * (near - (s.Bcy + dir * s.Bhy)), 0);
            s.Blob = new Blob
            {
                X = K.Lerp(s.Bcx, cr.Left + cr.Width / 2, t0) - s.Bcx,
                Y = (near + far) / 2 - s.Bcy,
                Hx = hx, Hy = hy,
                R = Math.Min(Math.Min(K.Lerp(panelRadius, panelRadius * 1.8, b), hx), hy),
                K = k,
                Neck = (0, Math.Max(a.Width * K.Lerp(0.2, 0.6, K.Clamp(b)), small * a.Height * K.Lerp(TUNE.smallNeck, TUNE.smallNeckWide, K.Clamp(b)))),
                Fade = (K.Clamp(TUNE.smallEdgeFade) * small, TUNE.smallEdgeReach),
                Material = SurfaceGlass(),
            };
        }
        double t = K.Clamp(open.X);
        s.T = t;
        s.Card = c is null ? 0 : (1 - K.Smooth(0, 0.35, K.Clamp(b))) * K.Smooth(0.35, 0.8, t);
        s.SwayY = s.Bcy - acy;
        s.SwaySx = 1 + (3.2 * rc - 1.5 * hold) / (a.Width / 2);
        s.SwaySy = 1 + (hold - 2 * rc) / (a.Height / 2);
        var tune = GlowTune();
        double wide = glowWide && s.Blob is not null && tune.cover > 0 ? K.Smooth(0, 1, t) : 0;
        double spreading = K.Clamp(glowSpread.X);
        double reach = a.Height * sc * (glowList ? tune.selectReach + tune.selectSpread * spreading : tune.reach + tune.spread * spreading);
        if (glow.X > 0.004)
            s.Lit = new Lit
            {
                X = K.Lerp(glowAt.X, s.Blob?.X ?? 0, wide),
                Y = K.Lerp(glowAt.Y - s.SwayY, s.Blob?.Y ?? 0, wide),
                R = K.Lerp(reach, Math.Max(reach, 2 * tune.cover * Math.Sqrt(Math.Pow(s.Blob?.Hx ?? 0, 2) + Math.Pow(s.Blob?.Hy ?? 0, 2))), wide),
                Amount = Math.Max(0, glow.X) * tune.amount * (glowList ? K.Smooth(Math.Min(tune.selectLeave, 0.99), 1, t) : 1),
                Blob = glowWide || glowList ? 1 : 0,
                Spill = tune.halo,
            };
        double dpr = root is null ? 1 : VisualTreeHelper.GetDpi(root).DpiScaleX;
        double Snap(double v) => Math.Round(v * dpr) / dpr;
        s.Seam = new Rect(new Point(Snap(a.Left), Snap(a.Top)), new Point(Snap(a.Right), Snap(a.Bottom)));
        s.Parted = s.Card > 0 && !joined;
        Carry(s);
        return measured = s;
    }

    /// <summary>The content moves with its glass: the control's label takes the sag, the throw and the squash.</summary>
    void Carry(Shape s)
    {
        foreach (var e in new UIElement[] { label, chevron })
        {
            var g = (TransformGroup)e.RenderTransform;
            var sc = (ScaleTransform)g.Children[0];
            var tr = (TranslateTransform)g.Children[1];
            if (Math.Abs(sc.ScaleX - s.SwaySx) > 1e-4) sc.ScaleX = s.SwaySx;
            if (Math.Abs(sc.ScaleY - s.SwaySy) > 1e-4) sc.ScaleY = s.SwaySy;
            if (Math.Abs(tr.Y - s.SwayY) > 1e-3) tr.Y = s.SwayY;
        }
    }

    void ReadColours()
    {
        surface = ButtonGlass.SurfaceOf(this);
        bool light = K.Luminance(surface) > 0.5;
        tint = light ? [1, 1, 1] : [0, 0, 0];
        cover = TINT;
        cardCover = light ? CARD.tint : CARD.darkTint;
        cardTint = light ? [1, 1, 1] : [0, 0, 0];
        if (lightTone != light) { lightTone = light; Tone(); }
        lightTone = light;
        ShadowTone();
    }

    bool? shadowLight;
    void ShadowTone()
    {
        if (shadowLight == lightTone) return;
        shadowLight = lightTone;
        shadowHost.Children.Clear();
        // The card's CSS shadow (data-glass-card-shadow): 0 20px 48px /.105 + 0 3px 10px /.045, or 0 22px 55px /.34 on dark glass.
        // A CSS blur of B px is a Gaussian of sigma B/2; WPF's blur radius is about three sigmas.
        (double y, double blur, double a)[] layers = lightTone ? [(20, 48, 0.105), (3, 10, 0.045)] : [(22, 55, 0.34)];
        foreach (var (y, blur, al) in layers)
            shadowHost.Children.Add(new Border { Background = Brushes.Black, Effect = new DropShadowEffect { Color = Colors.Black, Direction = 270, ShadowDepth = y, BlurRadius = blur * 1.5, Opacity = al, RenderingBias = RenderingBias.Quality } });
    }

    double shadowR = -1;
    Thickness shadowAt;
    void PlaceShadow(Shape s)
    {
        if (s.Blob is not { } bl || s.C is not { } c) { shadowHost.Opacity = 0; return; }
        double bx = s.Bcx + bl.X, by = s.Bcy + bl.Y;
        var at = new Thickness(Math.Round(bx - bl.Hx - c.Left, 1), Math.Round(by - bl.Hy - c.Top, 1), Math.Round(c.Right - bx - bl.Hx, 1), Math.Round(c.Bottom - by - bl.Hy, 1));
        double r = Math.Round(bl.R, 1);
        if (at != shadowAt || r != shadowR)
        {
            shadowAt = at;
            shadowR = r;
            shadowHost.Margin = at;
            double w = Math.Max(0, c.Width - at.Left - at.Right), h = Math.Max(0, c.Height - at.Top - at.Bottom);
            foreach (Border bd in shadowHost.Children) bd.CornerRadius = new CornerRadius(r);
            // Outside the card only, as a box-shadow is drawn.
            shadowHost.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(-200, -200, w + 400, h + 400)), new RectangleGeometry(new Rect(0, 0, w, h), r, r));
        }
        if (Math.Abs(shadowHost.Opacity - s.Out) > 1e-3) shadowHost.Opacity = s.Out;
    }

    // ------------------------------------------------------------------ the two glasses (lensFor)
    Lens LensFor(double L, double T, double W, double H, Shape s, double card)
    {
        double unit = s.A.Height * s.Sc / K.DESIGN_HEIGHT;
        var m = new Lens
        {
            Width = W, Height = H, Unit = unit,
            Cx = s.Bcx - L, Cy = s.Bcy - T, Hx = s.Bhx, Hy = s.Bhy,
            Radius = 999, BodyX = 0, Blob = s.Blob,
            Bevel = K.DESIGN_HEIGHT * 0.42,
            Shadow = 0.12 * K.Lerp(0.55, 1, s.T),
            ShadowSoftness = 34 * K.Lerp(0.6, 1, s.T),
            ShadowOffset = 22 * K.Lerp(0.5, 1, s.T),
            Strength = 1 - card,
            Tune = new Tune { BendCurve = K.Lerp(1.6, CARD.bendCurve, card), BendDepth = K.Lerp(1, CARD.bendDepth, card), Saturation = K.Lerp(1, CARD.saturation, card), FrostEdge = CARD.frostEdge, Fresnel = 1 - card },
            Color = card > 0 ? K.MixRgb(tint, cardTint, card) : tint,
            Border = card > 0 ? (lightTone ? [0, 0, 0] : [1, 1, 1]) : null,
            BorderAlpha = card > 0 ? card * (lightTone ? LINE.alpha : LINE.darkAlpha) : 1,
            BorderWidth = card > 0 ? LINE.width : null,
            Surface = surface,
            EdgeClear = 0.2,
            CursorLight = card < 0.5,
            Refraction = new Refraction { Refract = 44, Magnify = 0, Dispersion = K.Lerp(0.12, 0, card), BlurCenter = 0.35, BlurEdge = 2.2, Frost = K.Lerp(cover, cardCover, card), Blur = CARD.blur * card, BlurMix = CARD.frostMix },
        };
        return m;
    }

    static GlowSpot Spot(Lit l, double dx = 0, double dy = 0, int halo = 0, double haloAmount = 0) =>
        new() { X = l.X - dx, Y = l.Y - dy, R = l.R, Amount = l.Amount, Blob = l.Blob, Halo = halo, HaloAmount = haloAmount };

    internal Lens? TriggerLens(bool refresh)
    {
        if (refresh) ReadColours();
        var s = Measure();
        if (s is null) return null;
        var a = s.A;
        double L = Math.Floor(a.Left - TRIGGER_PAD), T = Math.Floor(a.Top - TRIGGER_PAD);
        double W = Math.Ceiling(a.Width + 2 * TRIGGER_PAD) + 1, H = Math.Ceiling(a.Height * 1.8 + 2 * TRIGGER_PAD) + 1;
        // The control scales under a hover and a press, and this canvas with it: undone here, around the control's centre.
        triggerSurface.SetCounter(1 / s.Sc);
        // While the popup's canvas draws the rest, this one keeps to the trigger's own box, and a hair past it (SEAM_OVERLAP).
        const double o = SEAM_OVERLAP;
        triggerSurface.SetCut(s.C is not null && panelDrawn && !s.Parted ? new Rect(s.Seam.Left - a.Left - o, s.Seam.Top - a.Top - o, s.Seam.Width + 2 * o, s.Seam.Height + 2 * o) : null);
        var m = LensFor(L, T, W, H, s, 0);
        m.ReflectionHeight = a.Height;
        if (s.Parted) m.Blob = null;
        if (s.Lit is { } l) m.Glow = s.Blob is not null && !s.Parted && l.Blob > 0 ? Spot(l, 0, 0, 2, s.Out * l.Spill) : Spot(l);
        m.Left = L - a.Left;
        m.Top = T - a.Top;
        m.ScreenDx = 0;
        m.ScreenDy = s.Bcy - (a.Top + a.Height / 2);
        return m;
    }

    internal Lens? PanelLens(bool refresh)
    {
        if (refresh) ReadColours();
        var s = Measure();
        if (s?.C is not { } c || (s.T < 0.004 && !isOpen)) { panelDrawn = false; return null; }
        var a = s.A;
        double L = Math.Floor(Math.Min(a.Left, c.Left) - PAD), T = Math.Floor(Math.Min(a.Top, c.Top) - PAD);
        double W = Math.Ceiling(Math.Max(a.Right, c.Right) + PAD - L), H = Math.Ceiling(Math.Max(a.Bottom, c.Bottom) + PAD_BOTTOM - T);
        // Everything but the trigger's box, which its own canvas draws beneath the label.
        if (s.Parted) panelSurface.SetCut(null);
        else panelSurface.SetCut(new Rect(L - c.Left, T - c.Top, W, H), new Rect(s.Seam.Left - c.Left, s.Seam.Top - c.Top, s.Seam.Width, s.Seam.Height));
        PlaceShadow(s);
        var m = LensFor(L, T, W, H, s, s.Parted ? 1 : 0);
        if (s.Parted && s.Blob is { } bl)
        {
            // Parted, this canvas draws the card alone, seen from its own centre.
            m.Cx = s.Bcx + bl.X - L;
            m.Cy = s.Bcy + bl.Y - T;
            m.Hx = bl.Hx;
            m.Hy = bl.Hy;
            m.Radius = bl.R;
            m.Blob = null;
            m.Glow = s.Lit is { } l && l.Blob > 0 ? Spot(l, bl.X, bl.Y, 1, s.Out * l.Spill) : null;
            m.ScreenDx = s.Bcx + bl.X - (c.Left + c.Width / 2);
            m.ScreenDy = s.Bcy + bl.Y - (c.Top + c.Height / 2);
        }
        else
        {
            if (s.Lit is { } l) m.Glow = s.Blob is not null && l.Blob > 0 ? Spot(l, 0, 0, 2, s.Out * l.Spill) : Spot(l);
            m.ScreenDx = s.Bcx - (c.Left + c.Width / 2);
            m.ScreenDy = s.Bcy - (c.Top + c.Height / 2);
        }
        // While the two canvases draw one shape, this one takes the control's light of a press.
        if (panelView is not null) panelView.LightOf = !s.Parted ? triggerView : null;
        m.Left = L - c.Left;
        m.Top = T - c.Top;
        return m;
    }

    internal bool Moving => moving;

    sealed class TriggerGlass : GlassView
    {
        readonly GlassSelect s;
        public TriggerGlass(GlassSelect host, GlassSurface surface) : base(host, surface) { s = host; IsButton = false; Choices = false; }
        public override bool Step(double dt) => s.StepAll(dt);
        public override Lens? GetLens(bool refresh) => s.TriggerLens(refresh);
    }

    sealed class PanelGlass : GlassView
    {
        readonly GlassSelect s;
        public PanelGlass(GlassSelect owner, FrameworkElement content, GlassSurface surface) : base(content, surface) { s = owner; IsButton = false; Choices = false; }
        public override bool Step(double dt) => s.Moving;
        public override Lens? GetLens(bool refresh) => s.PanelLens(refresh);
    }
}

static class RectExt
{
    public static Point Center(this Rect r) => new(r.Left + r.Width / 2, r.Top + r.Height / 2);
}
