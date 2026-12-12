using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Classy.Controls;
using Classy.Glass;
using Classy.Launcher;
using Classy.Ui;
using Line = Classy.Ui.Line;

namespace Classy;

/// <summary>
/// The launcher window as the approved mock-up draws it (classy-mockup App.tsx): the hero on the left, the
/// three setting tabs on the right, a toast for notes. Every control reads and writes the launcher's own
/// profile through Host (Launcher\Logic.cs); the window only shows it.
/// </summary>
public partial class MainWindow : Window, Tools.IScriptHost
{
    readonly Host host;
    Cfg C => host.Cfg;
    string tab;

    /// <summary>Dynamic parts of the shown page, run after every change (they update in place, so open popups and animations survive).</summary>
    readonly List<Action> refresh = new();
    readonly List<Action> heroRefresh = new();

    Grid body = null!;
    ScrollViewer scroller = null!;
    StackPanel page = null!;
    Border thumb = null!;
    Border toast = null!;
    Line toastText = null!;
    Image toastBlur = null!;
    readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromMilliseconds(2600) };
    readonly DispatcherTimer scrollQuiet = new() { Interval = TimeSpan.FromMilliseconds(150) };

    internal MainWindow(Host host, string startTab = "gfx")
    {
        this.host = host;
        tab = startTab is "gfx" or "perf" or "sys" ? startTab : "gfx";
        InitializeComponent();
        Str.Lang = C.Lang;
        BuildAll();
        host.Changed += () => { Sync(); if (tab == "sys") ShowPage(false); };
        host.Note += (text, warn) => Toast(text, warn);
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); HideToast(); };
        scrollQuiet.Tick += (_, _) => { scrollQuiet.Stop(); GlassEngine.For(this).PageChanged(); };
        MouseLeftButtonDown += (_, e) => { if (!e.Handled && !Interactive(e.OriginalSource as DependencyObject)) { try { DragMove(); } catch (InvalidOperationException) { } } };
        Closing += (_, _) => host.Save();
    }

    string L(string en, string pl) => C.Lang == "pl" ? pl : en;

    // ------------------------------------------------------------------ the window

    void BuildAll()
    {
        refresh.Clear();
        heroRefresh.Clear();
        groups.Clear();
        Root.Children.Clear();
        Root.Background = Brushes.Transparent;
        Root.Clip = new RectangleGeometry(new Rect(0, 0, Width, Height), 22, 22);
        // rounded-[22px] border border-white/10 bg-[#09090d]
        Root.Children.Add(new Border { CornerRadius = new CornerRadius(22), Background = U.Hex("#09090D"), BorderThickness = new Thickness(1), BorderBrush = U.White(0.1) });

        body = new Grid { Margin = new Thickness(1) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.Children.Add(Backdrop());
        body.Children.Add(Hero());
        var main = Main();
        Grid.SetColumn(main, 1);
        body.Children.Add(main);
        Root.Children.Add(body);
        Root.Children.Add(Toast());
        ShowPage(false);
        Sync();
    }

    /// <summary>Quiet light behind the glass: two soft glows and a fine 40 px grid, masked towards the top left.</summary>
    static FrameworkElement Backdrop()
    {
        const double W = 1118, H = 678;
        var c = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        Grid.SetColumnSpan(c, 2);
        Ellipse Glow(double left, double top, double size, Color col)
        {
            var b = new RadialGradientBrush { GradientStops = { new GradientStop(col, 0), new GradientStop(Color.FromArgb(0, col.R, col.G, col.B), 1) } };
            var e = new Ellipse { Width = size, Height = size, Fill = b };
            Canvas.SetLeft(e, left); Canvas.SetTop(e, top);
            return e;
        }
        c.Children.Add(Glow(-128, -160, 560, Color.FromArgb(56, 120, 110, 255)));
        c.Children.Add(Glow(W + 96 - 620, H + 192 - 620, 620, Color.FromArgb(36, 56, 189, 248)));
        var line = U.White(0.035);
        var tile = new DrawingGroup();
        tile.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 40, 40))));
        tile.Children.Add(new GeometryDrawing(line, null, new RectangleGeometry(new Rect(0, 0, 40, 1))));
        tile.Children.Add(new GeometryDrawing(line, null, new RectangleGeometry(new Rect(0, 0, 1, 40))));
        var grid = new Rectangle
        {
            Width = W, Height = H, Opacity = 0.35,
            Fill = new DrawingBrush(tile) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 40, 40), ViewportUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, 40, 40), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.None },
        };
        // mask-image: radial-gradient(ellipse at 30% 40%, black, transparent 75%), sized to the farthest corner.
        double cx = W * 0.3, cy = H * 0.4, rx0 = Math.Min(cx, W - cx), ry0 = Math.Min(cy, H - cy), k = ry0 / rx0;
        double fx = Math.Max(cx, W - cx), fy = Math.Max(cy, H - cy);
        double rx = Math.Sqrt(fx * fx + (fy / k) * (fy / k)), ry = rx * k;
        grid.OpacityMask = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute, Center = new Point(cx, cy), GradientOrigin = new Point(cx, cy), RadiusX = rx, RadiusY = ry,
            GradientStops = { new GradientStop(Colors.Black, 0), new GradientStop(Colors.Transparent, 0.75) },
        };
        c.Children.Add(grid);
        return c;
    }

    // ------------------------------------------------------------------ left: the hero

    FrameworkElement Hero()
    {
        var aside = new Border { BorderThickness = new Thickness(0, 0, 1, 0), BorderBrush = U.White(0.06), Padding = new Thickness(40, 28, 40, 36), Background = Brushes.Transparent };
        var dock = new DockPanel { LastChildFill = false };
        aside.Child = dock;

        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        var mark = U.Dot(12, new LinearGradientBrush(Colors.White, Color.FromRgb(0xA3, 0xB3, 0xFF), new Point(0, 0), new Point(1, 1)), Color.FromArgb(204, 165, 180, 252), 12);
        mark.Margin = new Thickness(0, 0, 10, 0);
        brand.Children.Add(mark);
        brand.Children.Add(U.Line("Classy", 13, FontWeights.Medium, U.White(0.7), 19.5));
        DockPanel.SetDock(brand, Dock.Top);
        dock.Children.Add(brand);

        var s = new StackPanel();
        DockPanel.SetDock(s, Dock.Bottom);
        dock.Children.Add(s);
        var h1 = U.Line("Classy", 52, FontWeights.SemiBold, U.Ink, 52, U.Display, -1.3);
        s.Children.Add(h1);
        var p = U.Para(L("Translated shaders, frame pacing and VIctoryTrainer, set up in one place.", "Przetłumaczone shadery, tempo klatek i VIctoryTrainer, ustawione w jednym miejscu."), 13.5, U.White(0.55), 21.94);
        p.MaxWidth = 300; p.HorizontalAlignment = HorizontalAlignment.Left; p.Margin = new Thickness(0, 12, 0, 0);
        s.Children.Add(p);
        s.Children.Add(Ready());

        // The Play buttons are the kit's GlassActionButton with a sweep (its "Pay now" demo): pending while the
        // launch starts, then "Started" in green behind a wave of colour; back to idle when the game ends.
        string starting = L("Starting", "Uruchamianie"), started = L("Started", "Uruchomiono");
        var play = new GlassActionButton(Str.Tr("play"), starting, started, GlassMaterial.Tinted, Brushes.White, Brushes.Black) { Name = "PlayButton", FontSize = 15 };
        var playRow = new Grid { Margin = new Thickness(0, 20, 0, 0) };
        playRow.ColumnDefinitions.Add(new ColumnDefinition());
        playRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        play.Action = () => host.Play(this, false);
        play.Sweep = SweepFrom;
        playRow.Children.Add(play);
        var vise = new GlassCheckbox(C.LaunchWithVise) { Name = "LaunchWithVise", VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(vise, "Launch with VISE");
        var viseLabel = U.Line("Launch with VISE", 11.5, FontWeights.Medium, U.White(.85), 18);
        viseLabel.Margin = new Thickness(7, 0, 0, 0);
        viseLabel.MouseLeftButtonDown += (_, e) => { vise.Toggle(); e.Handled = true; };
        var viseRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), ToolTip = "Use your configured VISE 0.4.0 bundle. Configure its folder in System. Native input is retained." };
        viseRow.Children.Add(vise); viseRow.Children.Add(viseLabel); Grid.SetColumn(viseRow, 1); playRow.Children.Add(viseRow);
        vise.Toggled += on => { C.LaunchWithVise = on; host.Save(); host.Raise(); };
        s.Children.Add(playRow);
        var trainer = new GlassActionButton(L("Play with VIctoryTrainer", "Graj z VIctoryTrainer"), starting, started, GlassMaterial.Clear, Brushes.Transparent, Brushes.White) { Name = "TrainerButton", FontSize = 15 };
        trainer.Margin = new Thickness(0, 12, 0, 0);
        trainer.Action = () => host.Play(this, true);
        trainer.Sweep = SweepFrom;
        s.Children.Add(trainer);
        var viceMenu = new GlassActionButton("Play with ViceMenu", starting, started, GlassMaterial.Clear, Brushes.Transparent, Brushes.White) { Name = "ViceMenuButton", FontSize = 15, Margin = new Thickness(0, 12, 0, 0) };
        viceMenu.Action = () => host.Play(this, false, true); viceMenu.Sweep = SweepFrom;
        s.Children.Add(viceMenu);
        bool wasRunning = false;
        heroRefresh.Add(() =>
        {
            vise.IsEnabled = !host.Running;
            viseLabel.Opacity = host.Running ? .4 : 1;
            trainer.IsEnabled = !C.LaunchWithVise;
            trainer.ToolTip = C.LaunchWithVise ? "Uncheck Launch with VISE to use VIctoryTrainer. Their native resource hooks must not run together." : host.IsLarp ? "Loads VIctoryTrainer from its separate profile. F4 opens the trainer; LarpCity keeps its own settings menu." : null;
            viceMenu.IsEnabled = C.LaunchWithVise;
            viceMenu.ToolTip = C.LaunchWithVise ? "Launch VISE with its ViceMenu plugin. VIctoryTrainer remains disabled for this session." : "Enable Launch with VISE first.";
            // The game has ended: the buttons are handed back (the droplet splits off again).
            if (wasRunning && !host.Running) { play.Reset(); trainer.Reset(); viceMenu.Reset(); }
            wasRunning = host.Running;
        });

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 24, 0, 0) };
        var dotHost = new ContentControl { Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        var found = U.Line("", 13, FontWeights.Normal, U.White(0.85), 19.5);
        var sep = U.Line("·", 13, FontWeights.Normal, U.White(0.25), 19.5);
        sep.Margin = new Thickness(10, 0, 10, 0);
        var browse = U.Link(Str.Tr("pick"), 13, U.Sky300, Brushes.White, () => host.Browse(this));
        row.Children.Add(dotHost); row.Children.Add(found); row.Children.Add(sep); row.Children.Add(browse);
        s.Children.Add(row);
        var last = U.Line("", 11.5, FontWeights.Normal, U.White(0.35), 17.25);
        last.Truncate = true;
        last.Margin = new Thickness(0, 6, 0, 0);
        s.Children.Add(last);
        string shownState = "";
        heroRefresh.Add(() =>
        {
            if (shownState != host.State)
            {
                shownState = host.State;
                dotHost.Content = host.State == "found" ? U.Dot(8, U.Emerald400, Color.FromArgb(204, 52, 211, 153), 10)
                    : host.State == "none" ? U.Dot(8, U.Amber400, Color.FromArgb(204, 251, 191, 36), 10) : U.Dot(8, U.White(0.35));
            }
            found.Text = Str.Tr(host.State == "found" ? "game_found" : host.State == "none" ? "game_none" : "game_search");
            var vis = host.State == "search" ? Visibility.Collapsed : Visibility.Visible;
            sep.Visibility = vis; browse.Visibility = vis;
            string sub = host.Last != null ? Str.Tr("last_val", Math.Round(host.Last.Avg), Math.Round(host.Last.Low), Math.Round(host.Last.Minutes))
                : host.State == "found" ? C.Exe : "";
            last.Text = sub == "" ? " " : sub;
        });
        return aside;
    }

    /// <summary>What Play will use, live.</summary>
    FrameworkElement Ready()
    {
        var card = new Border { Margin = new Thickness(0, 28, 0, 0), CornerRadius = new CornerRadius(22), BorderThickness = new Thickness(1), BorderBrush = U.Edge(0.04, 0.08), Background = U.White(0.04), Padding = new Thickness(16) };
        var st = new StackPanel();
        card.Child = st;
        var head = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(U.Line(L("Ready to play", "Gotowe do gry"), 11, FontWeights.Medium, U.White(0.4), 16.5, null, 1.54, true));
        var preset = U.Line("", 11, FontWeights.Medium, U.White(0.6), 16.5);
        preset.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(preset);
        st.Children.Add(head);
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.RowDefinitions.Add(new RowDefinition());
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
        g.RowDefinitions.Add(new RowDefinition());
        var values = new Line[4];
        string[] keys = [L("Output", "Wyjście"), L("Upscaling", "Skalowanie"), L("Frame gen", "Gen. klatek"), L("Frame cap", "Limit klatek")];
        for (int i = 0; i < 4; i++)
        {
            var cell = new StackPanel();
            cell.Children.Add(U.Line(keys[i], 12.5, FontWeights.Normal, U.White(0.4), 18.75));
            values[i] = U.Line("", 12.5, FontWeights.Medium, U.White(0.9), 18.75);
            values[i].Truncate = true;
            cell.Children.Add(values[i]);
            Grid.SetColumn(cell, i % 2 * 2); Grid.SetRow(cell, i / 2 * 2);
            g.Children.Add(cell);
        }
        st.Children.Add(g);
        heroRefresh.Add(() =>
        {
            if (host.IsLarp)
            {
                var profile = host.Larp;
                preset.Text = "LarpCity · " + LarpPresentation.Label(profile.Preset);
                values[0].Text = LarpPresentation.Label(profile.Read(profile.SettingsFile, "picture", "resolution"));
                string upscaler = profile.Read(profile.SettingsFile, "picture", "upscaler");
                values[1].Text = upscaler == "off" ? "Off" : LarpPresentation.Label(upscaler) + " " + LarpPresentation.Label(profile.Read(profile.SettingsFile, "picture", "upscaler_mode"));
                values[2].Text = LarpPresentation.Label(profile.Read(profile.SettingsFile, "picture", "frame_generation"));
                values[3].Text = profile.Read(profile.OptionsFile, "", "frame_rate", "60") + " FPS";
                return;
            }
            preset.Text = PresetLabel(C.Preset);
            values[0].Text = Res(Logic.OutputSize(C));
            string d = C.Dlss;
            values[1].Text = !host.Rtx || d == "off" ? L("Off", "Wył.") : d == "" ? "DLSS auto"
                : "DLSS " + (d switch { "quality" => "Quality", "balanced" => "Balanced", "performance" => "Performance", "ultraperformance" => "Ultra Perf.", _ => "DLAA" });
            values[2].Text = C.FrameGen == "off" ? L("Off", "Wył.")
                : (C.FrameGen == "dlss-mfg" ? C.MfgMultiplier : C.FgMultiplier) + "× " + (C.FrameGen switch { "fsr" => "FSR 3", "dlss" => "DLSS", "dlss-mfg" => "DLSS MFG", _ => "auto" });
            values[3].Text = C.Fps == 1000 ? Str.Tr("cap_none") : C.Fps + " fps";
        });
        return card;
    }

    static string Res(string x) => x.Replace("x", " × ");

    string PresetLabel(string name) => C.Lang == "pl"
        ? Str.Tr(name == "Performance" ? "preset_perf" : name == "Balanced" ? "preset_bal" : "preset_qual") : name;

    // ------------------------------------------------------------------ right: header and the scrolled page

    FrameworkElement Main()
    {
        var dock = new DockPanel();
        var header = new Grid { Margin = new Thickness(32, 20, 32, 16), Background = Brushes.Transparent };
        DockPanel.SetDock(header, Dock.Top);
        var nav = new GlassTabs([
            new("gfx", Str.Tr("nav_gfx"), "M2,3 H14 V11 H2 Z M5.5,14 H10.5 M8,11 V14"),
            new("perf", Str.Tr("nav_perf"), "M2.5,12.5 A6,6 0 1 1 13.5,12.5 M8,10.5 L11,6.5"),
            new("sys", Str.Tr("nav_sys"), "M4.5,4.5 H11.5 V11.5 H4.5 Z M6.5,2 V4.5 M9.5,2 V4.5 M6.5,11.5 V14 M9.5,11.5 V14 M2,6.5 H4.5 M2,9.5 H4.5 M11.5,6.5 H14 M11.5,9.5 H14"),
        ], tab, GlassSize.Lg) { Name = "Sections", HorizontalAlignment = HorizontalAlignment.Left };
        nav.ValueChanged += v => { tab = v; ShowPage(true); };
        header.Children.Add(nav);
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var lang = new GlassTabs([new("en", "EN"), new("pl", "PL")], C.Lang, GlassSize.Sm) { Name = "Language", VerticalAlignment = VerticalAlignment.Center };
        lang.ValueChanged += v => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { C.Lang = v; Str.Lang = v; BuildAll(); });
        right.Children.Add(lang);
        var min = new GlassButton { Size = GlassSize.Sm, Width = 32, Padding = new Thickness(0), Content = "–", Name = "Minimise", Margin = new Thickness(12, 0, 0, 0), ToolTip = L("Minimise", "Minimalizuj") };
        min.Click += (_, _) => WindowState = WindowState.Minimized;
        var close = new GlassButton { Size = GlassSize.Sm, Width = 32, Padding = new Thickness(0), Content = "✕", Name = "CloseButton", Margin = new Thickness(12, 0, 0, 0), ToolTip = L("Close", "Zamknij") };
        close.Click += (_, _) => Close();
        right.Children.Add(min); right.Children.Add(close);
        header.Children.Add(right);
        dock.Children.Add(header);

        var area = new Grid();
        page = new StackPanel { Margin = new Thickness(32, 8, 32, 40) };
        scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = page };
        // mask-image: linear-gradient(to bottom, transparent, black 14px, black calc(100% - 28px), transparent)
        scroller.SizeChanged += (_, _) =>
        {
            double h = Math.Max(1, scroller.ActualHeight);
            // Absolute: a relative brush would span the scrolled page's bounds, not the visible area.
            scroller.OpacityMask = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(0, h),
                GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Black, 14 / h), new GradientStop(Colors.Black, 1 - 28 / h), new GradientStop(Colors.Transparent, 1) },
            };
            PlaceThumb();
        };
        scroller.ScrollChanged += (_, e) =>
        {
            PlaceThumb();
            if (e.VerticalChange != 0 || e.ExtentHeightChange != 0) { GlassEngine.For(this).Wake(); scrollQuiet.Stop(); scrollQuiet.Start(); }
        };
        area.Children.Add(scroller);
        // The thin scrollbar (scrollbar-color: white/18 on transparent), over the page.
        thumb = new Border { Width = 6, CornerRadius = new CornerRadius(3), Background = U.White(0.18), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 3, 0), Cursor = Cursors.Arrow, Visibility = Visibility.Collapsed };
        Point? grab = null; double grabOffset = 0;
        thumb.MouseLeftButtonDown += (_, e) => { grab = e.GetPosition(area); grabOffset = scroller.VerticalOffset; thumb.CaptureMouse(); e.Handled = true; };
        thumb.MouseMove += (_, e) =>
        {
            if (grab is not { } g0) return;
            double track = scroller.ActualHeight - thumb.Height, range = scroller.ScrollableHeight;
            if (track > 0) scroller.ScrollToVerticalOffset(grabOffset + (e.GetPosition(area).Y - g0.Y) * range / track);
        };
        thumb.MouseLeftButtonUp += (_, _) => { grab = null; thumb.ReleaseMouseCapture(); };
        thumb.MouseEnter += (_, _) => thumb.Background = U.White(0.3);
        thumb.MouseLeave += (_, _) => thumb.Background = U.White(0.18);
        area.Children.Add(thumb);
        // An overlay bar: shown while the pointer is over the page or it scrolls, hidden at rest (as the reference shots have it).
        thumb.Opacity = 0;
        var rest = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        void ShowBar(bool on) => thumb.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(on ? 120 : 300)));
        rest.Tick += (_, _) => { rest.Stop(); if (!area.IsMouseOver && grab is null) ShowBar(false); };
        area.MouseEnter += (_, _) => { rest.Stop(); ShowBar(true); };
        area.MouseLeave += (_, _) => { if (grab is null) ShowBar(false); };
        scroller.ScrollChanged += (_, e) => { if (e.VerticalChange != 0 && !area.IsMouseOver) { ShowBar(true); rest.Stop(); rest.Start(); } };
        dock.Children.Add(area);
        return dock;
    }

    void PlaceThumb()
    {
        double view = scroller.ViewportHeight, extent = scroller.ExtentHeight;
        if (extent <= view + 0.5 || view <= 0) { thumb.Visibility = Visibility.Collapsed; return; }
        thumb.Visibility = Visibility.Visible;
        double h = Math.Max(24, scroller.ActualHeight * view / extent);
        thumb.Height = h;
        thumb.Margin = new Thickness(0, (scroller.ActualHeight - h) * scroller.VerticalOffset / Math.Max(1, scroller.ScrollableHeight), 3, 0);
    }

    /// <summary>Builds the shown tab's page (on a tab change, with the mock-up's rise).</summary>
    void ShowPage(bool rise)
    {
        double keep = scroller.VerticalOffset;
        refresh.Clear();
        groups.Clear();
        page.Children.Clear();
        RuntimeSelector();
        if (host.IsLarp) LarpPage();
        else if (tab == "gfx") Graphics(); else if (tab == "perf") Performance(); else SystemTab();
        Sync();
        if (rise) { scroller.ScrollToVerticalOffset(0); U.Rise(page); }
        else scroller.ScrollToVerticalOffset(keep);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => GlassEngine.For(this).PageChanged());
    }

    void Add(FrameworkElement card)
    {
        if (page.Children.Count > 0) card.Margin = new Thickness(0, 16, 0, 0);
        page.Children.Add(card);
    }

    /// <summary>Updates every live part from the profile.</summary>
    void Sync()
    {
        foreach (var a in refresh.ToArray()) a();
        foreach (var a in heroRefresh) a();
    }

    // ------------------------------------------------------------------ the toast

    FrameworkElement Toast()
    {
        toast = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 25),
            CornerRadius = new CornerRadius(999), BorderThickness = new Thickness(1), BorderBrush = U.White(0.15), IsHitTestVisible = false, Opacity = 0,
            Effect = new DropShadowEffect { BlurRadius = 60, ShadowDepth = 12, Direction = 270, Opacity = 0.5, Color = Colors.Black },
            RenderTransformOrigin = new Point(0.5, 0.5),
        };
        toast.RenderTransform = new TransformGroup { Children = { new ScaleTransform(0.95, 0.95), new TranslateTransform(0, 12) } };
        var layers = new Grid();
        // backdrop-blur-xl: the window behind, blurred (taken when the toast shows), under bg-[#16161d]/80.
        toastBlur = new Image { Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Effect = new BlurEffect { Radius = 36, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality } };
        // A canvas: the picture (the whole window) must not size the toast.
        var blurHost = new Canvas { ClipToBounds = true };
        blurHost.Children.Add(toastBlur);
        layers.Children.Add(blurHost);
        layers.Children.Add(new Border { Background = U.Hex("#16161D", 0.8) });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 8, 16, 8) };
        var icon = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = U.Hex("#00BCFF", 0.2), Margin = new Thickness(0, 0, 10, 0) };
        var i = U.Line("i", 11, FontWeights.Normal, U.Sky300, 16.5);
        i.HorizontalAlignment = HorizontalAlignment.Center; i.VerticalAlignment = VerticalAlignment.Center;
        icon.Child = i;
        row.Children.Add(icon);
        toastText = U.Line("", 13, FontWeights.Normal, U.Ink, 19.5);
        toastText.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(toastText);
        layers.Children.Add(row);
        toast.Child = layers;
        layers.SizeChanged += (_, _) => layers.Clip = new RectangleGeometry(new Rect(0, 0, layers.ActualWidth, layers.ActualHeight), layers.ActualHeight / 2, layers.ActualHeight / 2);
        Panel.SetZIndex(toast, 9000);
        return toast;
    }

    void Toast(string text, bool warn = false)
    {
        toastText.Text = text;
        toastText.Fill = warn ? U.Amber300 : U.Ink;
        toast.UpdateLayout();
        // The picture behind: the window as drawn now (the toast left out), offset so it lines up.
        try
        {
            double was = toast.Opacity;
            toast.BeginAnimation(OpacityProperty, null);
            toast.Opacity = 0;
            var dpi = VisualTreeHelper.GetDpi(Root);
            var rtb = new RenderTargetBitmap((int)(Root.ActualWidth * dpi.DpiScaleX), (int)(Root.ActualHeight * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            rtb.Render(Root);
            toast.Opacity = was;
            var tg0 = (TransformGroup)toast.RenderTransform;
            double ty = ((TranslateTransform)tg0.Children[1]).Y, sc = ((ScaleTransform)tg0.Children[0]).ScaleX;
            // Where the toast's inside sits at rest (no transform): its layout slot.
            var slot = LayoutInformation.GetLayoutSlot(toast);
            double left = slot.X + (slot.Width - toast.ActualWidth) / 2 + 1, top = Root.ActualHeight - 25 - toast.ActualHeight + 1;
            toastBlur.Source = rtb;
            toastBlur.Width = Root.ActualWidth; toastBlur.Height = Root.ActualHeight;
            Canvas.SetLeft(toastBlur, -left); Canvas.SetTop(toastBlur, -top);
        }
        catch (Exception) { toastBlur.Source = null; }
        var ease = new BezierEase(0.22, 1, 0.36, 1);
        var d = TimeSpan.FromMilliseconds(300);
        var tg = (TransformGroup)toast.RenderTransform;
        toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, d) { EasingFunction = ease });
        tg.Children[0].BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, d) { EasingFunction = ease });
        tg.Children[0].BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, d) { EasingFunction = ease });
        tg.Children[1].BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, d) { EasingFunction = ease });
        toastTimer.Stop();
        toastTimer.Interval = TimeSpan.FromMilliseconds(warn ? 5000 : 2600);
        toastTimer.Start();
    }

    void HideToast()
    {
        var ease = new BezierEase(0.22, 1, 0.36, 1);
        var d = TimeSpan.FromMilliseconds(300);
        var tg = (TransformGroup)toast.RenderTransform;
        toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, d) { EasingFunction = ease });
        tg.Children[0].BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, d) { EasingFunction = ease });
        tg.Children[0].BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, d) { EasingFunction = ease });
        tg.Children[1].BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, d) { EasingFunction = ease });
    }

    // ------------------------------------------------------------------ input

    /// <summary>Whether a press there belongs to a control (everything else drags the window).</summary>
    static bool Interactive(DependencyObject? d)
    {
        for (; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is ButtonBase or TextBoxBase or ScrollBar or Thumb or GlassTabs or GlassSelect or GlassSwitch or GlassSlider) return true;
            if (d is FrameworkElement fe && fe.Cursor == Cursors.Hand) return true;
            if (d is Canvas c && c.Tag as string == "glass-overlay") return true;
        }
        return false;
    }

    public async Task Op(string name, string arg)
    {
        switch (name)
        {
            case "tab": tab = arg; foreach (var t in FindAll<GlassTabs>(Root)) if (t.Name == "Sections") t.Value = arg; ShowPage(false); break;
            case "scroll": scroller.UpdateLayout(); scroller.ScrollToVerticalOffset(arg == "end" ? scroller.ScrollableHeight : double.Parse(arg, CultureInfo.InvariantCulture)); break;
            case "open": if (groups.TryGetValue(arg, out var g)) g(true); break;
            case "toast": Toast(arg); break;
            // op:stats=file: appends the frame counters of both glass loops (is anything running at rest?)
            // the live settings as they would be saved (shot mode saves nothing): checks that a control really changed them
            case "cfg": C.Save(arg); break;
            case "stats": { var e = Glass.GlassEngine.For(this); System.IO.File.AppendAllText(arg, $"{DateTime.Now:HH:mm:ss.fff} engine frames {e.Frames} draws {e.Draws} captures {e.Captures}; controls ticks {Glass.ControlGlass.Ticks} renders {Glass.ControlGlass.Renders}{Environment.NewLine}"); break; }
        }
        await Task.Yield();
    }

    /// <summary>The page's turn for a Play button, begun at the press: the page leans in while the game starts, and
    /// its success lands behind a wave of colour that opens from the button (glass-sweep.ts with the demo's
    /// settings, from: 'center', the green colours).</summary>
    Glass.SweepTurn? SweepFrom(GlassActionButton b) => Glass.Sweep.Begin(this, b);

    static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T t) yield return t;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var x in FindAll<T>(VisualTreeHelper.GetChild(root, i))) yield return x;
    }
}
