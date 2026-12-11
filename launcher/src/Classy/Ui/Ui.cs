using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Classy.Ui;

/// <summary>The mock-up's type, colours and building blocks (App.tsx: Card, Setting, Choice, Group), in WPF.</summary>
public static class U
{
    public static readonly FontFamily Text = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");

    public static SolidColorBrush White(double a) { var b = new SolidColorBrush(Color.FromArgb((byte)Math.Round(a * 255), 255, 255, 255)); b.Freeze(); return b; }
    public static SolidColorBrush Hex(string hex, double a = 1)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        c.A = (byte)Math.Round(a * 255);
        var b = new SolidColorBrush(c); b.Freeze(); return b;
    }

    /// <summary>
    /// A white border over a white background as CSS paints it (background-clip: border-box, so the background
    /// also lies under the border); WPF draws a Border's background inside the border only.
    /// </summary>
    public static SolidColorBrush Edge(double bg, double border) => White(1 - (1 - bg) * (1 - border));

    public static readonly Brush Ink = Hex("#F4F5F8");
    public static readonly Brush Sky300 = Hex("#74D4FF"), Sky400 = Hex("#00BCFF"), Emerald400 = Hex("#00D492"), Amber300 = Hex("#FFD230"), Amber400 = Hex("#FFB900");

    /// <summary>
    /// One line of text laid out as CSS lays it: a line box of `lh` px with the font's own height centred in it
    /// (half-leading), and letter-spacing after every letter. Drawn as a glyph run.
    /// </summary>
    public static Line Line(string text, double size, FontWeight weight, Brush fill, double lh, FontFamily? family = null, double tracking = 0, bool upper = false)
        => new() { Text = upper ? text.ToUpperInvariant() : text, Size = size, Weight = weight, Fill = fill, LineHeight = lh, Family = family ?? Text, Tracking = tracking };

    /// <summary>Wrapped text with a CSS line height (TextBlock, its lines spaced as CSS spaces them).</summary>
    public static TextBlock Para(string text, double size, Brush fill, double lh, FontWeight? weight = null, FontFamily? family = null)
    {
        var t = new TextBlock
        {
            Text = text, FontSize = size, Foreground = fill, FontFamily = family ?? Text, FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap, LineHeight = lh, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        TextOptions.SetTextFormattingMode(t, TextFormattingMode.Ideal);
        return t;
    }

    public static Border Dot(double size, Brush fill, Color? glow = null, double glowBlur = 8)
    {
        var d = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = fill, VerticalAlignment = VerticalAlignment.Center };
        if (glow is { } g) d.Effect = new DropShadowEffect { Color = Color.FromRgb(g.R, g.G, g.B), Opacity = g.A / 255.0, BlurRadius = glowBlur * 1.5, ShadowDepth = 0 };
        return d;
    }

    /// <summary>App.tsx Card: rounded-[26px] border border-white/[0.07] bg-white/[0.035] px-5 py-4; a title row (mb-1) and rows divided by white/[0.06].</summary>
    public static (Border card, StackPanel rows) Card(string? title, UIElement? aside = null)
    {
        var outer = new StackPanel();
        if (title is not null)
        {
            var head = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            var h3 = Line(title, 15, FontWeights.SemiBold, Brushes.White, 22.5, Display, -0.375);
            h3.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(h3);
            if (aside is FrameworkElement a) { a.HorizontalAlignment = HorizontalAlignment.Right; a.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(a); }
            outer.Children.Add(head);
        }
        var rows = new StackPanel();
        outer.Children.Add(rows);
        var card = new Border
        {
            CornerRadius = new CornerRadius(26), BorderThickness = new Thickness(1), BorderBrush = Edge(0.035, 0.07), Background = White(0.035),
            Padding = new Thickness(20, 16, 20, 16), Child = outer,
        };
        return (card, rows);
    }

    /// <summary>Adds a row under the ones before it, with the divide-y hairline between them.</summary>
    public static void Add(StackPanel rows, FrameworkElement row)
    {
        if (rows.Children.Count > 0)
            row = new Border { BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = White(0.06), Child = row };
        rows.Children.Add(row);
    }

    /// <summary>Shows or hides a row added with Add (its hairline with it).</summary>
    public static void Show(FrameworkElement row, bool on)
    {
        var v = on ? Visibility.Visible : Visibility.Collapsed;
        var box = row.Parent is Border b && b.Child == row ? (FrameworkElement)b : row;
        if (box.Visibility != v) box.Visibility = v;
    }

    /// <summary>App.tsx Setting: title (13.5/500, a blue dot when changed) and hint (12.5, lh 1.5) on the left, the control on the right; py-3, gap-6.</summary>
    public sealed class SettingRow : Grid
    {
        public readonly Line Title;
        public readonly TextBlock Hint;
        public readonly Border Changed;
        public readonly Button Help;
        readonly Popup helpPopup;
        public SettingRow(string title, string? hint, bool warn, FrameworkElement control)
        {
            Margin = new Thickness(0, 12, 0, 12);
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) };
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            Title = Line(title, 13.5, FontWeights.Medium, Brushes.White, 20.25);
            top.Children.Add(Title);
            Hint = Para(hint ?? "", 12.5, White(0.8), 18.75);
            Hint.Visibility = Visibility.Collapsed; // Help lives behind the info icon.
            Help = new Button { Content = "i", Width = 20, Height = 20, Margin = new Thickness(8, 0, 0, 0),
                Foreground = White(.7), FontSize = 12, FontWeight = FontWeights.SemiBold,
                FontFamily = Text, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center,
                Template = InfoTemplate };
            AutomationProperties.SetName(Help, "About " + title);
            FrameworkElement HelpBody()
            {
                var panel = new StackPanel { MaxWidth = 330 };
                panel.Children.Add(Para(title, 13.5, White(.95), 20, FontWeights.SemiBold, Display));
                var body = Para("", 12.5, White(.75), 19);
                body.Margin = new Thickness(0, 6, 0, 0);
                body.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = Hint });
                panel.Children.Add(body);
                return panel;
            }
            var tip = new ToolTip { Content = HelpSurface(HelpBody()), Background = Brushes.Transparent,
                BorderThickness = new Thickness(0), Padding = new Thickness(0), HasDropShadow = false,
                Template = HelpToolTipTemplate, Placement = PlacementMode.Bottom, PlacementTarget = Help,
                HorizontalOffset = -6, VerticalOffset = 2 };
            Help.ToolTip = tip;
            ToolTipService.SetInitialShowDelay(Help, 250);
            ToolTipService.SetShowDuration(Help, 30000);
            helpPopup = new Popup { PlacementTarget = Help, Placement = PlacementMode.Bottom, VerticalOffset = 6,
                StaysOpen = false, AllowsTransparency = true,
                Child = HelpSurface(HelpBody()) };
            Help.Click += (_, _) => { tip.IsOpen = false; helpPopup.IsOpen = true; };
            Help.GotKeyboardFocus += (_, _) => { if (!helpPopup.IsOpen) tip.IsOpen = true; };
            Help.LostKeyboardFocus += (_, _) => { tip.IsOpen = false; helpPopup.IsOpen = false; };
            Help.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { tip.IsOpen = false; helpPopup.IsOpen = false; e.Handled = true; } };
            Unloaded += (_, _) => { tip.IsOpen = false; helpPopup.IsOpen = false; };
            top.Children.Add(Help);
            Changed = Dot(6, Sky400, Color.FromArgb(230, 56, 189, 248), 8);
            Changed.Margin = new Thickness(8, 0, 0, 0);
            Changed.Visibility = Visibility.Collapsed;
            Changed.ToolTip = "Changed from the profile default";
            top.Children.Add(Changed);
            left.Children.Add(top);
            SetHint(hint, warn);
            Children.Add(left);
            control.VerticalAlignment = VerticalAlignment.Center;
            SetColumn(control, 1);
            Children.Add(control);
        }
        public void SetHint(string? text, bool warn = false)
        {
            Hint.Text = text ?? "";
            Hint.Foreground = warn ? Hex("#FFD230", 0.9) : White(0.5);
            Help.Foreground = warn ? Hex("#FFD230", .9) : White(.7);
            Help.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetHelpText(Help, Hint.Text);
        }
    }
    // Both hover and click use the same rounded surface; no OS tooltip chrome.
    static Border HelpSurface(FrameworkElement content)
    {
        var surface = new Border { CornerRadius = new CornerRadius(18), Padding = new Thickness(18, 16, 18, 16),
            Margin = new Thickness(6), BorderThickness = new Thickness(1), Child = content,
            Background = new LinearGradientBrush(Color.FromArgb(246, 30, 30, 39), Color.FromArgb(248, 17, 18, 24), 90),
            BorderBrush = new LinearGradientBrush(Color.FromArgb(52, 255, 255, 255), Color.FromArgb(16, 255, 255, 255), 90),
            Effect = new DropShadowEffect { Color = Colors.Black, Opacity = .28, BlurRadius = 14, ShadowDepth = 3 },
            SnapsToDevicePixels = true };
        TextOptions.SetTextRenderingMode(surface, TextRenderingMode.Grayscale);
        return surface;
    }
    static readonly ControlTemplate HelpToolTipTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        "<ControlTemplate TargetType=\"ToolTip\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><ContentPresenter /></ControlTemplate>");
    static readonly ControlTemplate InfoTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        "<ControlTemplate TargetType=\"Button\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Border x:Name=\"Ring\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" CornerRadius=\"10\" BorderThickness=\"1\" BorderBrush=\"#66FFFFFF\" Background=\"#0AFFFFFF\"><ContentPresenter HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\" /></Border><ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"Ring\" Property=\"Background\" Value=\"#24FFFFFF\" /></Trigger><Trigger Property=\"IsKeyboardFocused\" Value=\"True\"><Setter TargetName=\"Ring\" Property=\"BorderBrush\" Value=\"#FF8CBFFF\" /></Trigger></ControlTemplate.Triggers></ControlTemplate>");

    /// <summary>The Select of App.tsx: GlassSelect's w-64 column, its label sr-only, still with the column's gap-2 above the trigger.</summary>
    public static FrameworkElement SelectBox(Controls.GlassSelect s)
    {
        s.Margin = new Thickness(0, 8, 0, 0);
        return s;
    }

    /// <summary>App.tsx Choice: a title (mb-2), md tabs and a hint (mt-2), py-3.</summary>
    public static (StackPanel box, TextBlock hint) Choice(string title, string? hint, Controls.GlassTabs tabs)
    {
        var p = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
        var t = Line(title, 13.5, FontWeights.Medium, Brushes.White, 20.25);
        t.Margin = new Thickness(0, 0, 0, 8);
        p.Children.Add(t);
        tabs.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(tabs);
        var h = Para(hint ?? "", 12.5, White(0.5), 18.75);
        h.Margin = new Thickness(0, 8, 0, 0);
        if (string.IsNullOrEmpty(hint)) h.Visibility = Visibility.Collapsed;
        p.Children.Add(h);
        return (p, h);
    }

    /// <summary>The chevron of the mock-up (m6 9 6 6 6-6, size-4).</summary>
    public static Path Chevron(Brush stroke, double size = 16) => new()
    {
        // Drawn in the icon's 24-unit box, then scaled to size (the box itself is 24 wide before the scale).
        Data = Geometry.Parse("M6,9 L12,15 L18,9"), Stroke = stroke, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round, Width = 24, Height = 24, Stretch = Stretch.None, RenderTransformOrigin = new Point(0.5, 0.5),
        LayoutTransform = new ScaleTransform(size / 24, size / 24), VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A text button (Browse…, Reset): colour, and another under the pointer.</summary>
    public static Button Link(string text, double size, Brush fg, Brush hover, Action click)
    {
        var b = new Button { Cursor = System.Windows.Input.Cursors.Hand, Focusable = false, Template = LinkTemplate };
        var l = Line(text, size, FontWeights.Normal, fg, size * 1.5);
        b.Content = l;
        b.MouseEnter += (_, _) => l.Fill = hover;
        b.MouseLeave += (_, _) => l.Fill = fg;
        b.Click += (_, _) => click();
        return b;
    }
    static readonly ControlTemplate LinkTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        "<ControlTemplate TargetType=\"Button\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Border Background=\"Transparent\"><ContentPresenter /></Border></ControlTemplate>");

    /// <summary>A fade and a small rise (the mock-up's `rise` keyframes, .28s cubic-bezier(.22,1,.36,1)).</summary>
    public static void Rise(FrameworkElement e, double from = 8, double ms = 280)
    {
        var ease = new BezierEase(0.22, 1, 0.36, 1);
        var tt = new TranslateTransform();
        e.RenderTransform = tt;
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
    }
}

/// <summary>CSS cubic-bezier() timing as a WPF easing function.</summary>
public sealed class BezierEase : EasingFunctionBase
{
    readonly double x1, y1, x2, y2;
    public BezierEase(double x1, double y1, double x2, double y2) { this.x1 = x1; this.y1 = y1; this.x2 = x2; this.y2 = y2; EasingMode = EasingMode.EaseIn; }
    protected override Freezable CreateInstanceCore() => new BezierEase(x1, y1, x2, y2);
    protected override double EaseInCore(double t)
    {
        // Solve x(s) = t for s (Newton, then bisection), return y(s).
        double s = t;
        for (int i = 0; i < 8; i++)
        {
            double x = Bez(s, x1, x2) - t, d = Deriv(s, x1, x2);
            if (Math.Abs(x) < 1e-6) break;
            if (Math.Abs(d) < 1e-6) break;
            s -= x / d;
        }
        if (s < 0 || s > 1 || Math.Abs(Bez(s, x1, x2) - t) > 1e-4)
        {
            double lo = 0, hi = 1; s = t;
            for (int i = 0; i < 30; i++) { double x = Bez(s, x1, x2); if (x < t) lo = s; else hi = s; s = (lo + hi) / 2; }
        }
        return Bez(s, y1, y2);
    }
    static double Bez(double s, double a, double b) => 3 * a * s * (1 - s) * (1 - s) + 3 * b * s * s * (1 - s) + s * s * s;
    static double Deriv(double s, double a, double b) => 3 * a * (1 - s) * (1 - s) + 6 * (b - a) * s * (1 - s) + 3 * (1 - b) * s * s;
}

/// <summary>A line of text drawn as CSS draws it (see U.Line).</summary>
public sealed class Line : FrameworkElement
{
    string text = "";
    public string Text { get => text; set { text = value; run = null; InvalidateMeasure(); InvalidateVisual(); } }
    public double Size { get; set; } = 14;
    public FontWeight Weight { get; set; } = FontWeights.Normal;
    public FontFamily Family { get; set; } = U.Text;
    Brush fill = Brushes.White;
    public Brush Fill { get => fill; set { fill = value; InvalidateVisual(); } }
    public double LineHeight { get; set; } = 20;
    public double Tracking { get; set; }
    /// <summary>Cuts the line with an ellipsis to the width it is given (truncate).</summary>
    public bool Truncate { get; set; }

    GlyphRun? run;
    double width, baseline;
    GlyphTypeface? face;

    GlyphTypeface? Face()
    {
        if (face is not null) return face;
        foreach (var name in Family.Source.Split(','))
        {
            var tf = new Typeface(new FontFamily(name.Trim()), FontStyles.Normal, Weight, FontStretches.Normal);
            if (tf.TryGetGlyphTypeface(out var g)) return face = g;
        }
        return null;
    }

    GlyphRun? Build(double max)
    {
        var g = Face();
        if (g is null || text.Length == 0) { width = 0; return null; }
        var glyphs = new List<ushort>();
        var adv = new List<double>();
        double total = 0;
        foreach (char c in text)
        {
            if (!g.CharacterToGlyphMap.TryGetValue(c, out var gi)) gi = 0;
            double a = g.AdvanceWidths[gi] * Size + Tracking;
            glyphs.Add(gi); adv.Add(a); total += a;
        }
        if (Truncate && total > max + 0.01 && max > 0)
        {
            g.CharacterToGlyphMap.TryGetValue('…', out var ell);
            double ea = g.AdvanceWidths[ell] * Size + Tracking;
            while (glyphs.Count > 0 && total + ea > max) { total -= adv[^1]; glyphs.RemoveAt(glyphs.Count - 1); adv.RemoveAt(adv.Count - 1); }
            glyphs.Add(ell); adv.Add(ea); total += ea;
        }
        width = total;
        // CSS: the content area (ascent + descent) is centred in the line box.
        double asc = g.Baseline * Size, h = g.Height * Size;
        baseline = (LineHeight - h) / 2 + asc;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        return new GlyphRun(g, 0, false, Size, (float)dpi, glyphs, new Point(0, baseline), adv, null, null, null, null, null, null);
    }

    protected override Size MeasureOverride(Size available)
    {
        run = Build(available.Width);
        return new Size(Truncate && !double.IsInfinity(available.Width) ? Math.Min(width, available.Width) : width, LineHeight);
    }

    protected override Size ArrangeOverride(Size final)
    {
        // Layout rounding may give up to a pixel less than asked: only a real shortfall cuts the line.
        if (Truncate) run = Build(final.Width + 1);
        return final;
    }

    protected override void OnRender(DrawingContext dc)
    {
        run ??= Build(ActualWidth > 0 ? ActualWidth : double.PositiveInfinity);
        if (run is not null) dc.DrawGlyphRun(fill, run);
    }
}
