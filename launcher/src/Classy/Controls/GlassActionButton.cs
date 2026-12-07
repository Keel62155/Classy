using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Classy.Glass;
using Classy.Ui;

namespace Classy.Controls;

/// <summary>
/// glass-action-button.tsx (Liquid Glass UI, MIT): a button for one action with a glass droplet at its end.
/// Classy (user request 2026-12-07): no droplet at rest; pressed, the droplet buds off the end and melts back
/// in, and stays merged while the action runs and after it succeeds:
///   idle     [ Play ]                plain, no droplet
///   pressed  [ Play  ]( )            the droplet buds off (DROPLET_BUD ms) and melts in with a nod
///   pending  [ Starting    ◌ ]       merged; a spinner turns in it
///   success  [ Started     ✓ ]       still merged; a check draws itself in, the glass swells once and turns green
/// The labels change letter by letter, each out of a blur and the dark. With <see cref="Sweep"/> the page leans
/// in while the action runs and the success lands behind a wave of colour that opens from the button
/// (glass-sweep.ts; see Glass\Sweep.cs). The action is asynchronous: success is what it reports (Classy: the
/// game's window is up), not a timer.
/// Size lg only (the Play buttons): h 48, pl 24, merged 42, cap 48.
/// </summary>
public sealed class GlassActionButton : GlassButton
{
    public enum ActionState { Idle, Pending, Success }

    // sizes.lg
    const double PAD = 24, MERGED = 42, CAP = 48, ICON = 18, MERGED_SHIFT = 3;
    /// <summary>How long the droplet is let out before it melts in (ms): long enough to be seen leaving.</summary>
    const int DROPLET_BUD = 220;
    // LETTER, RISE, CHECK, SUCCESS_WAIT (seconds)
    const double LETTER = 0.25, LETTER_GAP = 0.01, RISE = 0.25, CHECK = 0.54, SUCCESS_WAIT = 0.6;
    /// <summary>SWEEP.gather: the least the work is given while the page leans in (ms).</summary>
    public const int GATHER = 1500;
    static readonly IEasingFunction Quick = new BezierEase(0.23, 1, 0.32, 1);      // the quick tempo
    static readonly IEasingFunction Ease = new BezierEase(0.2, 0.8, 0.2, 1);       // `ease`
    static readonly IEasingFunction Draw = new BezierEase(0.65, 0, 0.35, 1);       // glass-draw

    public string IdleLabel = "", PendingLabel = "", SuccessLabel = "";
    public GlassMaterial IdleMaterial;
    public Brush IdleBackground = Brushes.Transparent, IdleForeground = Brushes.White;
    public Brush SuccessBackground = Frozen(0x30, 0xD1, 0x58), SuccessForeground = Frozen(0x0A, 0x0A, 0x0A);
    /// <summary>Runs on press; completes true once the action has really succeeded, false when it failed (it said why itself): back to idle.</summary>
    public Func<Task<bool>>? Action;
    /// <summary>The page's turn, begun at the press (glass-sweep.ts sweepPage); null = the button alone.</summary>
    public Func<GlassActionButton, SweepTurn?>? Sweep;

    public ActionState State { get; private set; }
    bool touched;
    readonly StackPanel letters = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Border spacer = new() { Width = 0 };
    readonly Grid drop = new() { Width = CAP, Height = CAP, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -PAD, 0), IsHitTestVisible = false };
    readonly TranslateTransform dropShift = new();
    readonly ScaleTransform labelBend = new(), dropBend = new();

    static Brush Frozen(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

    public GlassActionButton(string idle, string pending, string success, GlassMaterial material, Brush background, Brush foreground)
    {
        IdleLabel = idle; PendingLabel = pending; SuccessLabel = success;
        IdleMaterial = material; IdleBackground = background; IdleForeground = foreground;
        Size = GlassSize.Lg;
        Material = material; Background = background; Foreground = foreground;
        Padding = new Thickness(PAD, 0, PAD, 0);
        PulseHold = 0.16;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var grid = new Grid { ClipToBounds = false };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        letters.RenderTransform = labelBend; letters.RenderTransformOrigin = new Point(0.5, 0.5);
        grid.Children.Add(letters);
        Grid.SetColumn(spacer, 1);
        grid.Children.Add(spacer);
        drop.RenderTransform = new TransformGroup { Children = { dropBend, dropShift } };
        drop.RenderTransformOrigin = new Point(0.5, 0.5);
        Grid.SetColumnSpan(drop, 2);
        grid.Children.Add(drop);
        Content = grid;
        // The template centres its content: the row is as wide as the padding box, so the droplet sits at the end.
        SizeChanged += (_, _) => grid.Width = Math.Max(0, ActualWidth - Padding.Left - Padding.Right);
        Droplet = GlassDroplet.None;
        Bend += (x, y) => { labelBend.ScaleX = dropBend.ScaleX = x; labelBend.ScaleY = dropBend.ScaleY = y; };
        Show();
        Click += (_, _) => Run();
    }

    string Label => State switch { ActionState.Pending => PendingLabel, ActionState.Success => SuccessLabel, _ => IdleLabel };

    /// <summary>Changes the labels (language): shown at once, without the letters' entrance.</summary>
    public void SetLabels(string idle, string pending, string success)
    {
        IdleLabel = idle; PendingLabel = pending; SuccessLabel = success;
        bool was = touched; touched = false; Spell(); touched = was;
    }

    async void Run()
    {
        if (State != ActionState.Idle || !IsEnabled) return;
        touched = true;
        To(ActionState.Pending);
        // The page starts leaning in at the press; the work is given at least GATHER while it does.
        var turn = Sweep?.Invoke(this);
        bool ok;
        try
        {
            var least = Task.Delay(turn is null ? 0 : GATHER);
            ok = await (Action?.Invoke() ?? Task.FromResult(true));
            await least;
        }
        catch { ok = false; }
        if (State != ActionState.Pending) { turn?.Fail(); return; }
        if (!ok) { turn?.Fail(); To(ActionState.Idle); return; }
        if (turn is not null) turn.Done(Land); else Land();
    }

    /// <summary>The success lands (inside the sweep's change: behind the wave).</summary>
    void Land()
    {
        if (State != ActionState.Pending) return;
        To(ActionState.Success);
    }

    /// <summary>resetKey: back to idle from wherever it is (the droplet splits off again, the label morphs back).</summary>
    public void Reset() { if (State != ActionState.Idle) To(ActionState.Idle); }

    void To(ActionState s)
    {
        State = s;
        if (s == ActionState.Success)
        {
            Material = GlassMaterial.Tinted;
            Background = SuccessBackground; Foreground = SuccessForeground;
            // How long the success swell holds: the label's entrance (the check's, if longer), then the wait.
            double entrance = LETTER + LETTER_GAP * Math.Max(0, SuccessLabel.Length - 1);
            PulseHold = Math.Max(entrance, CHECK) + SUCCESS_WAIT;
            Pulse();
        }
        else if (s == ActionState.Idle)
        {
            Material = IdleMaterial; Background = IdleBackground; Foreground = IdleForeground;
        }
        var ms = TimeSpan.FromMilliseconds(300);
        // The body makes room for the merged droplet (MERGED in place of the plain end's PAD), and gives it back at rest.
        spacer.BeginAnimation(WidthProperty, new DoubleAnimation(s == ActionState.Idle ? 0 : MERGED - PAD, ms) { EasingFunction = Ease });
        dropShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(s == ActionState.Idle ? 0 : -MERGED_SHIFT, ms) { EasingFunction = Ease });
        if (s == ActionState.Idle) { budding?.Stop(); Droplet = GlassDroplet.None; Show(); return; }
        if (Droplet == GlassDroplet.None)
        {
            // Pressed: the droplet buds off the end, then melts in (with its nod); its icon waits until it is in.
            Droplet = GlassDroplet.Apart;
            budding = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(DROPLET_BUD) };
            budding.Tick += (_, _) => { budding!.Stop(); if (State != ActionState.Idle) { Droplet = GlassDroplet.Merged; Icon(); } };
            budding.Start();
            Spell();
            drop.Children.Clear();
            return;
        }
        if (budding?.IsEnabled == true) { Spell(); return; } // the icon comes when the droplet is in
        Droplet = GlassDroplet.Merged;
        Show();
    }

    DispatcherTimer? budding;

    void Show() { Spell(); Icon(); }

    /// <summary>Plain text changes letter by letter: each letter 0.25 s on a strong ease-out, 0.01 s after the one before, out of a blur and the dark.</summary>
    void Spell()
    {
        letters.Children.Clear();
        var target = (Foreground as SolidColorBrush)?.Color ?? Colors.White;
        int i = 0;
        foreach (char c in Label)
        {
            var tb = new TextBlock { Text = c.ToString(), FontSize = FontSize, FontWeight = FontWeight, VerticalAlignment = VerticalAlignment.Center };
            if (!touched) { tb.Foreground = Foreground; letters.Children.Add(tb); i++; continue; }
            var begin = TimeSpan.FromSeconds(LETTER_GAP * i++);
            var dur = TimeSpan.FromSeconds(LETTER);
            var brush = new SolidColorBrush(Colors.Black);
            tb.Foreground = brush;
            tb.Opacity = 0;
            var blur = new BlurEffect { Radius = 10, KernelType = KernelType.Gaussian };
            tb.Effect = blur;
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Colors.Black, target, dur) { BeginTime = begin, EasingFunction = Quick });
            tb.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { BeginTime = begin, EasingFunction = Quick });
            var fade = new DoubleAnimation(10, 0, dur) { BeginTime = begin, EasingFunction = Quick };
            fade.Completed += (_, _) => { tb.Effect = null; tb.Foreground = Foreground; };
            blur.BeginAnimation(BlurEffect.RadiusProperty, fade);
            letters.Children.Add(tb);
        }
    }

    /// <summary>The droplet's icon: the arrow, a spinner turning, or a check drawing itself in. Swaps rise in (glass-in, quick tempo).</summary>
    void Icon()
    {
        drop.Children.Clear();
        var fg = Foreground;
        Path P(string data, double stroke) => new()
        {
            Data = Geometry.Parse(data), Stroke = fg, StrokeThickness = stroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, Width = 24, Height = 24, Stretch = Stretch.None,
        };
        var box = new Grid { Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, LayoutTransform = new ScaleTransform(ICON / 24, ICON / 24) };
        if (State == ActionState.Pending)
        {
            var spin = P("M21 12a9 9 0 1 1-6.22-8.56", 2.5);
            var rot = new RotateTransform(0, 12, 12);
            spin.RenderTransform = rot;
            rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.8)) { RepeatBehavior = RepeatBehavior.Forever });
            box.Children.Add(spin);
        }
        else if (State == ActionState.Success)
        {
            // stroke-dasharray 25 (user units); WPF dashes count in stroke widths
            var check = P("M4.5 12.75l6 6 9-13.5", 2.5);
            check.StrokeDashArray = new DoubleCollection { 10, 10 };
            check.StrokeDashOffset = 10;
            check.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(10, 0, TimeSpan.FromSeconds(0.42)) { BeginTime = TimeSpan.FromSeconds(0.12), EasingFunction = Draw });
            box.Children.Add(check);
        }
        else return; // at rest there is no droplet, and no arrow
        if (touched)
        {
            box.Opacity = 0;
            var tt = new TranslateTransform(0, 4);
            box.RenderTransform = tt;
            var dur = TimeSpan.FromSeconds(RISE);
            box.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = Quick });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(4, 0, dur) { EasingFunction = Quick });
            var blur = new BlurEffect { Radius = 3 };
            box.Effect = blur;
            var b = new DoubleAnimation(3, 0, dur) { EasingFunction = Quick };
            b.Completed += (_, _) => box.Effect = null;
            blur.BeginAnimation(BlurEffect.RadiusProperty, b);
        }
        drop.Children.Add(box);
    }
}
