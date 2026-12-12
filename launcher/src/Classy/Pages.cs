using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Classy.Controls;
using Classy.Glass;
using Classy.Launcher;
using Classy.Ui;

namespace Classy;

/// <summary>The three tabs (App.tsx: gfx, perf, sys) with the launcher's own rules (Launcher\Logic.cs: Graphics, PerfTab, SysTab, RuntimeSettings).</summary>
public partial class MainWindow
{
    /// <summary>"1 setting", "3 settings"; Polish: 1 ustawienie, 2-4 ustawienia (not 12-14), else ustawień.</summary>
    string SettingsCount(int n)
    {
        if (C.Lang != "pl") return n + (n == 1 ? " setting" : " settings");
        int ten = n % 10, hundred = n % 100;
        return n + (n == 1 ? " ustawienie" : ten is >= 2 and <= 4 && hundred is < 12 or > 14 ? " ustawienia" : " ustawień");
    }

    /// <summary>Runtime groups on the shown page: open(true) opens one (scripts).</summary>
    readonly Dictionary<string, Action<bool>> groups = new();

    static List<SelectOption> KV(params string[] a)
    {
        var l = new List<SelectOption>();
        for (int i = 0; i < a.Length; i += 2) l.Add(new SelectOption(a[i + 1], a[i]));
        return l;
    }

    static bool Same(IReadOnlyList<SelectOption> a, IReadOnlyList<SelectOption> b) => a.Count == b.Count && a.Zip(b).All(p => p.First == p.Second);

    /// <summary>A select whose options and value follow the profile (set in place; an open popup is left alone).</summary>
    GlassSelect Select(string name, Func<List<SelectOption>> options, Func<string> value, Action<string> change)
    {
        var s = new GlassSelect(options(), value()) { Name = name };
        s.ValueChanged += v => { change(v); Sync(); };
        refresh.Add(() =>
        {
            var o = options(); string v = value();
            if (!Same(o, s.Options)) s.SetOptions(o, v);
            else if (s.Value != v) s.Value = v;
        });
        return s;
    }

    /// <summary>A warning or note line in a card (py-3, 12.5 px; amber-300/90 when it warns).</summary>
    (FrameworkElement row, TextBlock text) Note(bool warn)
    {
        var t = U.Para("", 12.5, warn ? U.Hex("#FFD230", 0.9) : U.White(0.5), 18.75);
        t.Margin = new Thickness(0, 12, 0, 12);
        return (t, t);
    }

    void NoteIf(StackPanel rows, bool warn, Func<string> text)
    {
        var (row, tb) = Note(warn);
        U.Add(rows, row);
        refresh.Add(() => { string s = text(); tb.Text = s; U.Show(row, s != ""); });
    }

    // ------------------------------------------------------------------ Graphics

    void Graphics()
    {
        // Preset
        var auto = new GlassButton { Size = GlassSize.Sm, Content = Str.Tr("auto_btn"), Name = "AutoButton" };
        var (pc, prow) = U.Card(Str.Tr("preset"), auto);
        var presets = new GlassTabs(Logic.Presets.Select(p => new TabOption(p.Name, PresetLabel(p.Name))), C.Preset, GlassSize.Md) { Name = "Preset", HorizontalAlignment = HorizontalAlignment.Left };
        presets.ValueChanged += v => { host.UsePreset(Logic.PresetByName(v)); host.AutoHint = ""; Sync(); };
        auto.Click += (_, _) => host.Auto();
        var pbox = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
        pbox.Children.Add(presets);
        var phint = U.Para("", 12.5, U.White(0.5), 18.75);
        phint.Margin = new Thickness(0, 8, 0, 0);
        pbox.Children.Add(phint);
        U.Add(prow, pbox);
        refresh.Add(() =>
        {
            if (presets.Value != C.Preset) presets.Value = C.Preset;
            phint.Text = host.AutoHint != "" ? host.AutoHint : PresetHint(C.Preset) + " " + L("Frame generation starts off.", "Generowanie klatek startuje wyłączone.");
        });
        Add(pc);

        // Resolution and upscaling
        var (rc, rrows) = U.Card(L("Resolution and upscaling", "Rozdzielczość i skalowanie"));
        string[] displayKeys = ["VICTORY_OUTPUT", "VICTORY_DLSS", "VICTORY_DLSS_MODE", "VICTORY_FRAMEGEN", "VICTORY_FSR_FRAMEGEN", "VICTORY_FRAMEGEN_X", "VICTORY_RENDER_SCALE", "VICTORY_FFX_SCALE", "VICTORY_UPSCALER"];
        var envNow = Logic.ReadSettings(C.EnvOverrides.Split('\n'));
        var active = displayKeys.Where(envNow.ContainsKey).ToArray();
        if (active.Length != 0)
        {
            var (row, tb) = Note(true);
            tb.Text = L("Applied environment overrides: ", "Zastosowane zmienne środowiskowe: ") + string.Join(", ", active.Select(k => k + "=" + envNow[k])) +
                L(". Edit these in Performance to give the display controls priority.", ". Zmień je w zakładce Wydajność, aby te ustawienia miały pierwszeństwo.");
            U.Add(rrows, row);
        }
        U.Add(rrows, new U.SettingRow(L("Console profile", "Profil konsoli"), L("Series S reduces detail and generally renders faster.", "Series S obniża szczegóły i zwykle renderuje szybciej."), false,
            U.SelectBox(Select("Console", () => KV("Series S", "Series S", "Series X", "Series X"), () => C.EffConsole, v =>
            {
                if (C.EffConsole == v) return;
                C.Console = v; C.Res = Logic.ResModes(v)[0].Value; C.Output = "";
            }))));
        U.Add(rrows, new U.SettingRow(L("Output resolution", "Rozdzielczość wyjścia"), L("The size of the final picture.", "Rozmiar końcowego obrazu."), false,
            U.SelectBox(Select("Output", () => Logic.Outputs.Where(x => x != "" && (C.EffConsole != "Series S" || x is not ("2560x1440" or "3840x2160"))).Select(x => new SelectOption(x, Res(x))).ToList(),
                () => Logic.OutputSize(C), v => C.Output = v))));
        U.Add(rrows, new U.SettingRow(L("Internal rendering resolution", "Wewnętrzna rozdzielczość renderowania"),
            L("Lower sizes reduce the scene workload. With DLSS off, Classy can use the game's temporal scaler.", "Mniejsze rozmiary zmniejszają obciążenie sceny. Z wyłączonym DLSS Classy może użyć skalera czasowego gry."), false,
            U.SelectBox(Select("Internal", () => Logic.Scenes.Select(x => new SelectOption(x, x == "" ? L("Automatic", "Automatycznie") : Res(x))).ToList(), () => C.Internal, v => C.Internal = v))));
        var dlss = Select("Dlss", () => KV(L("Automatic", "Automatycznie"), "", L("Off", "Wyłączone"), "off", "Quality", "quality", "Balanced", "balanced", "Performance", "performance", "Ultra Performance", "ultraperformance", "DLAA", "dlaa"),
            () => C.Dlss, v => C.Dlss = v);
        var dlssRow = new U.SettingRow("DLSS Super Resolution", "", false, U.SelectBox(dlss));
        refresh.Add(() =>
        {
            dlss.IsEnabled = host.Rtx;
            dlssRow.SetHint(host.Rtx ? L("NVIDIA reconstruction. The driver checks whether the requested internal size fits its supported range.", "Rekonstrukcja NVIDIA. Sterownik sprawdza, czy żądany rozmiar wewnętrzny mieści się w obsługiwanym zakresie.")
                : L("Requires a GeForce RTX adapter. Temporal scaling remains available.", "Wymaga karty GeForce RTX. Skalowanie czasowe pozostaje dostępne."));
        });
        U.Add(rrows, dlssRow);
        NoteIf(rrows, true, () => Logic.DisplayError(C));
        Add(rc);

        // Frame generation
        var (fc, frows) = U.Card(Str.Tr("fg"));
        int Max() => Logic.MaxFg(host.Hw?.Gpu ?? "", C.FrameGen);
        List<SelectOption> FgOptions()
        {
            var fg = KV(L("Off", "Wyłączone"), "off", "AMD FSR 3", "fsr", "NVIDIA DLSS", "dlss", L("Automatic backend", "Automatyczny backend"), "auto");
            if (host.Hw != null && Logic.MaxFg(host.Hw.Gpu, "dlss") == 0 && C.FrameGen != "dlss") fg.RemoveAll(k => k.Value == "dlss");
            if (C.FrameGen == "dlss-mfg" || (host.Hw != null && Logic.MaxFg(host.Hw.Gpu, "dlss-mfg") == 6)) fg.Add(new SelectOption("dlss-mfg", "DLSS (MFG)"));
            return fg;
        }
        U.Add(frows, new U.SettingRow(L("Backend", "Backend"), L("Independent of Super Resolution. Runtime support also depends on the driver and installed SDK files.", "Niezależne od Super Resolution. Obsługa zależy też od sterownika i zainstalowanych plików SDK."), false,
            U.SelectBox(Select("FrameGen", FgOptions, () => C.FrameGen, v => { C.FrameGen = v; C.FrameGenSet = true; }))));
        // Multiplier (FSR, DLSS, auto)
        var mul = Select("Multiplier", () => Enumerable.Range(2, Math.Max(1, Max() - 1)).Select(x => new SelectOption(x.ToString(CultureInfo.InvariantCulture), x + "×")).ToList(),
            () => Math.Min(C.FgMultiplier, Math.Max(2, Max())).ToString(CultureInfo.InvariantCulture), v => C.FgMultiplier = int.Parse(v, CultureInfo.InvariantCulture));
        var mulRow = new U.SettingRow(L("Multiplier", "Mnożnik"), "", false, U.SelectBox(mul));
        U.Add(frows, mulRow);
        refresh.Add(() =>
        {
            int m = Max();
            U.Show(mulRow, C.FrameGen != "off" && C.FrameGen != "dlss-mfg" && m >= 2);
            mulRow.SetHint(m == 2 ? L("This backend and adapter are limited to 2×.", "Ten backend i karta są ograniczone do 2×.")
                : L("Streamline confirms the driver's supported limit when the game starts.", "Streamline potwierdza limit sterownika przy starcie gry."));
        });
        // DLSS (MFG), experimental
        var mfgMul = new U.SettingRow(L("Multiplier", "Mnożnik"), L("Experimental. Frame generation starts in gameplay. The account picker may show FG off while MFG waits for gameplay inputs.", "Eksperymentalne. Generowanie klatek startuje w rozgrywce. Wybór konta może pokazywać FG wyłączone, dopóki MFG czeka na rozgrywkę."), false,
            U.SelectBox(Select("MfgMultiplier", () => Enumerable.Range(2, 5).Select(x => new SelectOption(x.ToString(CultureInfo.InvariantCulture), x + "×")).ToList(),
                () => C.MfgMultiplier.ToString(CultureInfo.InvariantCulture), v => C.MfgMultiplier = int.Parse(v, CultureInfo.InvariantCulture))));
        var mfgMenu = new U.SettingRow(L("Open MFG menu on launch", "Otwórz menu MFG przy starcie"), L("Opens the MFG Unlocker controls in-game. Backspace opens or closes the menu by default.", "Otwiera ustawienia MFG Unlocker w grze. Backspace domyślnie otwiera i zamyka menu."), false,
            U.SelectBox(Select("MfgMenu", () => KV(L("Off", "Wyłączone"), "off", L("On", "Włączone"), "on"), () => C.MfgMenu ? "on" : "off", v => C.MfgMenu = v == "on")));
        U.Add(frows, mfgMul);
        U.Add(frows, mfgMenu);
        string unlocker = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", @"victory\mfg-unlocker\MFGUnlocker.dll");
        var install = new GlassButton { Size = GlassSize.Md, Content = "Install MFG Unlocker v1.7.2", Name = "MfgInstall" };
        install.Click += (_, _) => host.GetMfgUnlocker();
        var installRow = new U.SettingRow("MFG Unlocker", L("Not installed. Opens its download script.", "Nie zainstalowany. Otwiera skrypt pobierania."), false, install);
        U.Add(frows, installRow);
        refresh.Add(() =>
        {
            bool mfg = C.FrameGen == "dlss-mfg", six = Max() == 6;
            U.Show(mfgMul, mfg && six); U.Show(mfgMenu, mfg && six);
            U.Show(installRow, mfg && six && host.PlayScript != null && !File.Exists(unlocker));
        });
        NoteIf(frows, true, () => C.FrameGen == "dlss-mfg" && Max() != 6 ? L("This experimental option requires an RTX 40 series GPU.", "Ta eksperymentalna opcja wymaga karty RTX serii 40.") : "");
        NoteIf(frows, true, () =>
        {
            if (!host.Rtx || C.Dlss == "off" || host.Repo == null) return "";
            var env = Logic.ReadSettings(C.EnvOverrides.Split('\n'));
            if (!env.TryGetValue("VICTORY_STREAMLINE_DIR", out var nv) || nv == "")
                nv = Environment.GetEnvironmentVariable("VICTORY_STREAMLINE_DIR") ?? Path.Combine(host.Repo, @"nvidia-sdk\Streamline\bin\x64");
            return File.Exists(Path.Combine(nv, "sl.interposer.dll")) ? "" : L("Streamline files are missing. DLSS will be unavailable until the NVIDIA SDK is installed.", "Brakuje plików Streamline. DLSS będzie niedostępne do czasu instalacji NVIDIA SDK.");
        });
        NoteIf(frows, true, () => C.FrameGen == "dlss" && Max() == 0 ? L("DLSS Frame Generation requires RTX 40 series or newer.", "Generowanie klatek DLSS wymaga RTX serii 40 lub nowszej.") : "");
        NoteIf(frows, false, () => C.FrameGen != "off" && (!host.Rtx || C.Dlss == "off") ? L("At custom sizes, standalone frame generation needs the PC FidelityFX upscaler files.", "Przy własnych rozmiarach samodzielne generowanie klatek wymaga plików FidelityFX na PC.") : "");
        NoteIf(frows, true, () => C.FrameGen != "off" && host.Hw != null && host.Hw.VramGB <= 8 ? L("On an 8 GB card, frame generation costs about a quarter of the real frame rate.", "Na karcie 8 GB generowanie klatek kosztuje około ćwierć prawdziwych klatek.") : "");
        Add(fc);

        // Display
        var (dc, drows) = U.Card(L("Display", "Wyświetlanie"));
        var dm = new GlassTabs([new("window", Str.Tr("dm_window")), new("borderless", Str.Tr("dm_borderless")), new("stretch", Str.Tr("dm_stretch"))], C.Display, GlassSize.Md) { Name = "Display" };
        dm.ValueChanged += v => { C.Display = v; Sync(); };
        U.Add(drows, U.Choice(Str.Tr("display"), null, dm).box);
        Add(dc);

        foreach (var g in new[] { "Graphics", "Lighting and effects", "Level of detail", "World density and draw distance" }) Add(Group(g));
    }

    string PresetHint(string name) => name switch
    {
        "Performance" => L("Series S profile, 1080p output, DLSS Performance. The fastest picture.", "Profil Series S, wyjście 1080p, DLSS Performance. Najszybszy obraz."),
        "Balanced" => L("Series X profile, 1080p rendered up to 1440p.", "Profil Series X, 1080p renderowane do 1440p."),
        _ => L("Series X profile at 4K output. Needs a strong card.", "Profil Series X z wyjściem 4K. Wymaga mocnej karty."),
    };

    // ------------------------------------------------------------------ Performance

    void Performance()
    {
        var env = Logic.ReadSettings(C.EnvOverrides.Split('\n'));
        var (oc, orows) = U.Card(L("Performance overlay", "Nakładka wydajności"));
        bool sizeOv = env.TryGetValue("VICTORY_PANEL_SIZE", out var ovSize), modeOv = env.TryGetValue("VICTORY_PANEL_MODE", out var ovMode);
        var size = Select("OverlaySize", () => KV("Extra Small (50%)", "50", "Small (75%)", "75", "Normal (100%)", "100", "Large (125%)", "125"),
            () => sizeOv && ovSize is "50" or "100" or "125" ? ovSize! : sizeOv ? "75" : C.OverlaySize, v => C.OverlaySize = v);
        size.IsEnabled = !sizeOv;
        U.Add(orows, new U.SettingRow(L("Overlay size", "Rozmiar nakładki"), sizeOv ? L("Controlled by Environment overrides.", "Ustawione w zmiennych środowiskowych.") : L("F3 shows or hides the overlay in game.", "F3 pokazuje lub ukrywa nakładkę w grze."), false, U.SelectBox(size)));
        var modes = KV("Compact", "compact", "Detailed", "detailed", L("Disabled", "Wyłączona"), "disabled");
        var mode = Select("OverlayMode", () => modes, () => { var m = modeOv ? ovMode!.ToLowerInvariant() : C.OverlayMode; return modes.Any(x => x.Value == m) ? m : "detailed"; }, v => C.OverlayMode = v);
        mode.IsEnabled = !modeOv;
        U.Add(orows, new U.SettingRow(L("Overlay mode", "Tryb nakładki"), modeOv ? L("Controlled by Environment overrides.", "Ustawione w zmiennych środowiskowych.") : L("Compact shows the frame rate; Detailed adds frame times and memory.", "Kompaktowa pokazuje klatki; Szczegółowa dodaje czasy klatek i pamięć."), false, U.SelectBox(mode)));
        Add(oc);

        var (rc, rrows) = U.Card(L("Frame rate", "Liczba klatek"));
        var cap = new GlassTabs(Logic.Caps.Select(c => new TabOption(c.ToString(CultureInfo.InvariantCulture), c == 1000 ? Str.Tr("cap_none") : c.ToString(CultureInfo.InvariantCulture))), C.Fps.ToString(CultureInfo.InvariantCulture), GlassSize.Md) { Name = "Cap" };
        cap.ValueChanged += v => { C.Fps = int.Parse(v, CultureInfo.InvariantCulture); Sync(); };
        U.Add(rrows, U.Choice(Str.Tr("cap"), Str.Tr("cap_hint"), cap).box);
        var gl = new GlassTabs([new("30", Str.Tr("gl_30")), new("60", Str.Tr("gl_60")), new("0", Str.Tr("gl_0"))], C.GameFps.ToString(CultureInfo.InvariantCulture), GlassSize.Md) { Name = "GameLimit" };
        gl.ValueChanged += v => { C.GameFps = int.Parse(v, CultureInfo.InvariantCulture); Sync(); };
        U.Add(rrows, U.Choice(Str.Tr("glimit"), Str.Tr("glimit_hint"), gl).box);
        Add(rc);

        var (sc, srows) = U.Card(L("Controls and start-up", "Sterowanie i start"));
        var bindings = new GlassButton { Size = GlassSize.Md, Content = L("Edit TrueKeys bindings", "Edytuj TrueKeys"), Name = "TrueKeysBindings" };
        bindings.Click += (_, _) => {
            var file = Path.Combine(host.Repo, "truekeys.ini");
            if (File.Exists(file)) { var open = new System.Diagnostics.ProcessStartInfo("notepad.exe") { UseShellExecute = true }; open.ArgumentList.Add(file); System.Diagnostics.Process.Start(open); }
            else MessageBox.Show(L("Extract the complete Classy 2.0.1 release first.", "Najpierw rozpakuj pełne wydanie Classy 2.0.1."));
        };
        U.Add(srows, new U.SettingRow("TrueKeys 0.2.1", L("Native keyboard/mouse actions and contextual keycaps. Physical controllers automatically retain controller input and prompts. Saved bindings reload while playing.", "Natywna klawiatura i mysz. Kontroler automatycznie zachowuje swoje przyciski i podpowiedzi."), false, bindings));
        var preload = new GlassSwitch(C.Preload) { Name = "Preload" };
        preload.Toggled += on => { C.Preload = on; Sync(); };
        U.Add(srows, new U.SettingRow(Str.Tr("preload"), Str.Tr("preload_hint"), true, preload));
        var skip = new GlassSwitch(C.SkipIntro) { Name = "SkipIntro" };
        skip.Toggled += on => { C.SkipIntro = on; Sync(); };
        U.Add(srows, new U.SettingRow(Str.Tr("skipintro"), Str.Tr("skipintro_hint"), false, skip));
        var fsr = new GlassButton { Size = GlassSize.Md, Content = Str.Tr("fsr_btn"), Name = "FsrButton" };
        fsr.Click += (_, _) => host.GetFsr();
        var fsrRow = new U.SettingRow(Str.Tr("fsr_title"), Str.Tr(host.FsrPresent ? "fsr_ok" : "fsr_no"), false, fsr);
        if (host.FsrPresent) fsrRow.Hint.Foreground = U.Hex("#00D492", 0.9);
        U.Add(srows, fsrRow);
        var dlss = new GlassButton { Size = GlassSize.Md, Content = Str.Tr("dlss_btn"), Name = "DlssButton" };
        dlss.Click += (_, _) => host.GetDlss();
        var dlssRow = new U.SettingRow(Str.Tr("dlss_title"), Str.Tr(host.DlssPresent ? "dlss_ok" : "dlss_no"), false, dlss);
        if (host.DlssPresent) dlssRow.Hint.Foreground = U.Hex("#00D492", 0.9);
        U.Add(srows, dlssRow);
        Add(sc);

        foreach (var g in new[] { "Performance", "GPU profile and memory compares", "Memory management", "Advanced settings" }) Add(Group(g));

        // Environment overrides
        var (ec, erows) = U.Card(Str.Tr("env_title"));
        var box = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
        box.Children.Add(U.Para(Str.Tr("env_hint"), 12.5, U.White(0.5), 18.75));
        var editor = new TextBox
        {
            Text = envDraft ?? C.EnvOverrides, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Consolas"), FontSize = 12.5,
            Foreground = U.White(0.9), Background = Brushes.Transparent, BorderThickness = new Thickness(0), CaretBrush = U.Ink, MaxLength = 16000,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, Name = "EnvEditor",
            SelectionBrush = U.Hex("#00BCFF"), Padding = new Thickness(0),
        };
        TextBlock.SetLineHeight(editor, 20.3);
        TextBlock.SetLineStackingStrategy(editor, LineStackingStrategy.BlockLineHeight);
        System.Windows.Automation.AutomationProperties.SetName(editor, Str.Tr("env_title"));
        // The textarea is inline-block in the mock-up: the line box adds its strut's descent (about 6 px) under it.
        var frame = new Border { Margin = new Thickness(0, 12, 0, 6), Height = 144, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), BorderBrush = Over(0.1), Background = U.Hex("#000000", 0.3), Padding = new Thickness(13.5), Child = editor };
        editor.GotKeyboardFocus += (_, _) => frame.BorderBrush = Over(0.25);
        editor.LostKeyboardFocus += (_, _) => frame.BorderBrush = Over(0.1);
        box.Children.Add(frame);
        var status = U.Para("", 12.5, U.Hex("#FFD230", 0.9), 18.75);
        status.Margin = new Thickness(0, 8, 0, 0);
        status.Visibility = Visibility.Collapsed;
        box.Children.Add(status);
        void Validate()
        {
            int bad = Logic.InvalidOverrideLine(editor.Text);
            status.Foreground = U.Hex("#FFD230", 0.9);
            status.Text = bad == 0 ? "" : Str.Tr("env_invalid", bad);
            status.Visibility = bad == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        editor.TextChanged += (_, _) => { envDraft = editor.Text; Validate(); };
        Validate();
        var apply = new GlassButton { Size = GlassSize.Md, Content = L("Apply environment overrides", "Zastosuj zmienne środowiskowe"), Name = "ApplyEnv", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        apply.Click += (_, _) =>
        {
            if (Logic.InvalidOverrideLine(editor.Text) != 0) { Validate(); return; }
            string previous = C.EnvOverrides;
            C.EnvOverrides = editor.Text;
            bool saved = host.Quiet || C.Save(host.ConfigFile);
            if (saved) envDraft = null; else C.EnvOverrides = previous;
            status.Text = saved ? L("Saved for the next launch.", "Zapisano na następne uruchomienie.") : L("Could not save the launcher profile.", "Nie udało się zapisać profilu.");
            status.Foreground = saved ? U.Hex("#00D492", 0.9) : U.Hex("#FFD230", 0.9);
            status.Visibility = Visibility.Visible;
            if (saved) Toast(L("Overrides saved for the next launch.", "Zmienne zapisane na następne uruchomienie."));
            // Overridden rows show it (their controls step aside for the override).
            if (saved) Dispatcher.BeginInvoke(() => ShowPage(false));
        };
        box.Children.Add(apply);
        U.Add(erows, box);
        Add(ec);
    }

    string? envDraft;

    /// <summary>A white/a border over the editor's black/30 background, as one colour (see U.Edge).</summary>
    static Brush Over(double a)
    {
        double alpha = 1 - 0.7 * (1 - a);
        byte v = (byte)Math.Round(255 * a / alpha);
        var b = new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha * 255), v, v, v)); b.Freeze(); return b;
    }

    // ------------------------------------------------------------------ System

    void SystemTab()
    {
        ReleaseAbout();
        ViseSettings();
        var (pc, prow) = U.Card(Str.Tr("pc"));
        var hw = host.Hw;
        FrameworkElement Kv(string k, string v)
        {
            var g = new Grid { Margin = new Thickness(0, 10, 0, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(U.Line(k, 13.5, FontWeights.Normal, U.White(0.5), 20.25));
            var val = U.Line(v, 13.5, FontWeights.Normal, Brushes.White, 20.25);
            val.Truncate = true; val.HorizontalAlignment = HorizontalAlignment.Right; val.Margin = new Thickness(24, 0, 0, 0);
            Grid.SetColumn(val, 1);
            g.Children.Add(val);
            return g;
        }
        if (hw == null) U.Add(prow, Kv(Str.Tr("checking"), ""));
        else
        {
            U.Add(prow, Kv(Str.Tr("k_gpu"), hw.Gpu));
            U.Add(prow, Kv(Str.Tr("k_vram"), hw.VramGB.ToString(CultureInfo.InvariantCulture) + " GB"));
            U.Add(prow, Kv(Str.Tr("k_cpu"), hw.Cpu));
            U.Add(prow, Kv(Str.Tr("k_ram"), hw.RamGB + " GB"));
        }
        Add(pc);

        var (cc, crow) = U.Card(L("System check", "Sprawdzenie systemu"));
        if (hw == null) U.Add(crow, Kv(Str.Tr("checking"), ""));
        else foreach (var l in Logic.SysLines(hw.RamGB, hw.Hwsch, hw.ReBar, hw.Driver, hw.FreeGB))
        {
            var g = new Grid { Margin = new Thickness(0, 10, 0, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var dot = U.Dot(8, l.Level == "OK" ? U.Emerald400 : l.Level == "WARN" ? U.Amber400 : U.White(0.35));
            dot.HorizontalAlignment = HorizontalAlignment.Left; dot.VerticalAlignment = VerticalAlignment.Top; dot.Margin = new Thickness(0, 6, 0, 0);
            g.Children.Add(dot);
            var t = U.Para(Str.Line(C.Lang, l), 13.5, Brushes.White, 20.25);
            Grid.SetColumn(t, 1);
            g.Children.Add(t);
            U.Add(crow, g);
        }
        Add(cc);

        var (lc, lrow) = U.Card(Str.Tr("last"));
        if (host.Last == null)
        {
            var t = U.Para(Str.Tr("last_none"), 12.5, U.White(0.5), 18.75);
            t.Margin = new Thickness(0, 12, 0, 12);
            U.Add(lrow, t);
        }
        else
        {
            var g = new Grid { Margin = new Thickness(0, 12, 0, 12) };
            for (int i = 0; i < 5; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = i % 2 == 1 ? new GridLength(12) : new GridLength(1, GridUnitType.Star) });
            (double n, string label)[] tiles = [(host.Last.Avg, L("fps average", "kl./s średnio")), (host.Last.Low, L("fps 1% low", "kl./s 1% low")), (host.Last.Minutes, L("minutes", "minut"))];
            for (int i = 0; i < 3; i++)
            {
                var st = new StackPanel();
                st.Children.Add(U.Line(Math.Round(tiles[i].n).ToString(CultureInfo.InvariantCulture), 28, FontWeights.SemiBold, U.Ink, 42, U.Display));
                st.Children.Add(U.Line(tiles[i].label, 12, FontWeights.Normal, U.White(0.5), 18));
                var tile = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), BorderBrush = U.Edge(0.03, 0.06), Background = U.White(0.03), Padding = new Thickness(16), Child = st };
                Grid.SetColumn(tile, i * 2);
                g.Children.Add(tile);
            }
            U.Add(lrow, g);
        }
        Add(lc);

        var (rc, rrow) = U.Card(Str.Tr("report"));
        var rb = new GlassButton { Size = GlassSize.Md, Content = Str.Tr("report_btn"), Name = "ReportButton" };
        rb.Click += (_, _) => host.Report();
        U.Add(rrow, new U.SettingRow(L("Create report", "Utwórz raport"), Str.Tr("report_d"), false, rb));
        Add(rc);
    }

    void ReleaseAbout()
    {
        var (card, rows) = U.Card("About Classy 2.0.1");
        U.Add(rows, U.Para("Compatibility Preview · VIctoryTrainer 2.2.0 · LarpCity 1.3.0. Liquid Glass launcher with separate runtime profiles. LarpCity trainer startup is verified; interactive trainer gameplay and overhead still require validation. Required licenses accompany this installation.", 12.5, U.White(.65), 19));
        Add(card);
    }

    void ViseSettings()
    {
        var choose = new GlassButton { Content = "Choose folder…", Size = GlassSize.Sm, Name = "ViseDirectoryButton" };
        var (card, rows) = U.Card("VISE 0.4.0", choose);
        var path = U.Para(string.IsNullOrWhiteSpace(C.ViseDir) ? "Select your extracted VISE runner bundle." : C.ViseDir, 12, U.White(.7), 18);
        choose.Click += (_, _) =>
        {
            if (host.Running) return;
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Select the VISE 0.4.0 runner bundle", Multiselect = false };
            if (dialog.ShowDialog(this) != true) return;
            try { C.ViseDir = ViseLaunch.ResolveBundle(dialog.FolderName); host.Save(); path.Text = C.ViseDir; Toast("VISE folder saved."); }
            catch (Exception e) { Toast(e.Message, true); }
        };
        U.Add(rows, path);
        U.Add(rows, U.Para("Check Launch with VISE beside Play. Regular Play loads VISE without ViceMenu; Play with ViceMenu loads its menu too. VIctoryTrainer runs separately. Native keyboard, mouse and controller input are retained.", 12, U.White(.5), 18));
        refresh.Add(() => choose.IsEnabled = !host.Running);
        Add(card);
    }

    // ------------------------------------------------------------------ runtime groups

    const string Inherit = "<profile>";

    Dictionary<string, string> Rt() => Logic.ReadSettings((C.GraphicsOverrides ?? "").Split('\n'));
    void RtSet(string key, string? value)
    {
        var v = Rt();
        if (value is null) v.Remove(key); else v[key] = value;
        C.GraphicsOverrides = Logic.SettingText(v);
    }

    /// <summary>App.tsx Group: a card that folds open (its rows built on first open), the changed count, Reset.</summary>
    FrameworkElement Group(string name)
    {
        var list = RuntimeSetting.Rows.Where(r => r.Group == name).ToList();
        bool open = false, built = false;
        var card = new Border { CornerRadius = new CornerRadius(26), BorderThickness = new Thickness(1), BorderBrush = U.Edge(0.035, 0.07), Background = U.White(0.035) };
        var st = new StackPanel();
        card.Child = st;
        var head = new Grid { Margin = new Thickness(20, 16, 20, 16), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(U.Line(name, 15, FontWeights.SemiBold, U.Ink, 22.5, U.Display, -0.375));
        var pillText = U.Line("", 11, FontWeights.Medium, U.Sky300, 16.5);
        var pill = new Border { CornerRadius = new CornerRadius(999), Background = U.Hex("#00BCFF", 0.15), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = pillText };
        left.Children.Add(pill);
        head.Children.Add(left);
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var loads = new List<Action>();
        var reset = U.Link("Reset", 12, U.White(0.55), Brushes.White, () =>
        {
            var v = Rt();
            foreach (var r in list) v.Remove(r.Key);
            C.GraphicsOverrides = Logic.SettingText(v);
            foreach (var a in loads) a();
            Sync();
        });
        reset.Margin = new Thickness(0, 0, 12, 0);
        right.Children.Add(reset);
        right.Children.Add(U.Line(SettingsCount(list.Count), 12, FontWeights.Normal, U.White(0.45), 18));
        // The size-4 icon in a 16 px box that turns about its centre (rotate-180 when open).
        var spin = new RotateTransform();
        var chev = new Border { Width = 16, Height = 16, Margin = new Thickness(12, 0, 0, 0), Child = U.Chevron(U.White(0.45)), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = spin, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(chev);
        head.Children.Add(right);
        st.Children.Add(head);

        var rows = new StackPanel { Margin = new Thickness(20, 0, 20, 12) };
        var fold = new Border { Height = 0, ClipToBounds = true, Child = rows };
        st.Children.Add(fold);

        refresh.Add(() =>
        {
            var v = Rt();
            int n = list.Count(r => v.ContainsKey(r.Key));
            pillText.Text = n + (C.Lang == "pl" ? " zmienione" : " changed");
            pill.Visibility = reset.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        });

        void Toggle(bool to)
        {
            if (to == open) return;
            open = to;
            if (open && !built)
            {
                built = true;
                var legacy = host.Legacy();
                var raw = Logic.ReadSettings((C.EnvOverrides ?? "").Split('\n'));
                foreach (var r in list) U.Add(rows, RuntimeRow(r, legacy, raw, loads));
                if (name == "World density and draw distance")
                {
                    var (nrow, tb) = Note(false);
                    tb.Text = "Story Mode only. Set the ScriptHook profile path in Environment overrides. An external density plugin is required.";
                    U.Add(rows, nrow);
                }
            }
            var ease = new BezierEase(0.22, 1, 0.36, 1);
            var d = TimeSpan.FromMilliseconds(320);
            double from = fold.ActualHeight;
            rows.Measure(new Size(fold.ActualWidth > 0 ? fold.ActualWidth : 612, double.PositiveInfinity));
            double to2 = open ? rows.DesiredSize.Height : 0;
            var a = new DoubleAnimation(from, to2, d) { EasingFunction = ease };
            a.Completed += (_, _) =>
            {
                if (open) { fold.BeginAnimation(HeightProperty, null); fold.Height = double.NaN; }
                GlassEngine.For(this).PageChanged();
            };
            fold.BeginAnimation(HeightProperty, a);
            spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(open ? 180 : 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = new BezierEase(0.4, 0, 0.2, 1) });
            card.BorderBrush = U.Edge(0.035, open || card.IsMouseOver ? 0.12 : 0.07);
            GlassEngine.For(this).Wake();
        }
        head.MouseLeftButtonUp += (_, e) => { if (!IsIn<System.Windows.Controls.Primitives.ButtonBase>(e.OriginalSource as DependencyObject)) Toggle(!open); };
        card.MouseEnter += (_, _) => card.BorderBrush = U.Edge(0.035, 0.12);
        card.MouseLeave += (_, _) => card.BorderBrush = U.Edge(0.035, open ? 0.12 : 0.07);
        groups[name] = Toggle;
        return card;
    }

    static bool IsIn<T>(DependencyObject? d) where T : DependencyObject
    {
        for (; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d)) if (d is T) return true;
        return false;
    }

    /// <summary>
    /// One runtime setting, as RuntimeSettings has it: no value saved = the profile default; a value in the
    /// Environment overrides wins and the control steps aside. On/Off rows are switches (the mock-up), the
    /// texture budget a slider, the rest selects whose first choice is the profile default.
    /// </summary>
    FrameworkElement RuntimeRow(RuntimeSetting s, Dictionary<string, string> legacy, Dictionary<string, string> raw, List<Action> loads)
    {
        bool overridden = raw.TryGetValue(s.Key, out var ov);
        bool hasBase = legacy.TryGetValue(s.Key, out var baseValue);
        string help = s.Help + (overridden ? " Environment override: " + (ov == "" ? "unset" : ov) + "." : "");
        string? Chosen() => Rt().TryGetValue(s.Key, out var v) ? v : null;
        var labels = Enumerable.Range(0, s.Options.Length / 2).Select(i => s.Options[i * 2]).ToArray();
        U.SettingRow row;
        if (s.Key == "VICTORY_TEXTURE_ROOM_PERCENT" && !overridden)
        {
            double Pct() => double.TryParse(Chosen(), NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p
                : double.TryParse(baseValue, NumberStyles.None, CultureInfo.InvariantCulture, out p) ? p : 90;
            var slider = new GlassSlider(Pct(), 50, 97, 1) { Width = 224, Name = "TextureRoom" };
            row = new U.SettingRow(s.Label, "", false, slider);
            void Hint() => row.SetHint(s.Help + " " + (Chosen() is null ? L("Now: profile default.", "Teraz: domyślne profilu.") : L("Now: ", "Teraz: ") + (int)slider.Value + "%."));
            slider.ValueChanged += v => { RtSet(s.Key, ((int)v).ToString(CultureInfo.InvariantCulture)); Hint(); Changed(); Sync(); };
            loads.Add(() => { slider.Value = Pct(); Hint(); Changed(); });
            Hint();
        }
        else if (labels.Length == 2 && labels.Contains("On") && labels.Contains("Off") && !overridden)
        {
            string on = s.Options[Array.IndexOf(s.Options, "On") + 1], off = s.Options[Array.IndexOf(s.Options, "Off") + 1];
            bool IsOn() => (Chosen() ?? (hasBase ? baseValue : s.Options[1])) == on;
            var sw = new GlassSwitch(IsOn());
            row = new U.SettingRow(s.Label, help, false, sw);
            sw.Toggled += v => { RtSet(s.Key, v ? on : off); Changed(); Sync(); };
            loads.Add(() => { sw.IsOn = IsOn(); Changed(); });
        }
        else
        {
            List<SelectOption> Options()
            {
                var o = new List<SelectOption> { new(Inherit, hasBase ? "Profile (" + (baseValue == "" ? "unset" : baseValue) + ")" : L("Profile default", "Domyślne profilu")) };
                o.AddRange(KV(s.Options));
                var c = Chosen();
                if (c != null && !o.Any(x => x.Value == c)) o.Add(new SelectOption(c, c));
                return o;
            }
            var sel = new GlassSelect(Options(), Chosen() ?? Inherit) { IsEnabled = !overridden };
            row = new U.SettingRow(s.Label, help, false, U.SelectBox(sel));
            sel.ValueChanged += v => { RtSet(s.Key, v == Inherit ? null : v); Changed(); Sync(); };
            loads.Add(() => { sel.SetOptions(Options(), Chosen() ?? Inherit); Changed(); });
        }
        void Changed() => row.Changed.Visibility = Chosen() is null ? Visibility.Collapsed : Visibility.Visible;
        Changed();
        return row;
    }
}
