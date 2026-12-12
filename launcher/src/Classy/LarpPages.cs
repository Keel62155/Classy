// SPDX-License-Identifier: GPL-3.0-or-later
// Native Classy Liquid Glass UI; no Ignition visual implementation is used.
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Classy.Controls;
using Classy.Glass;
using Classy.Launcher;
using Classy.Ui;

namespace Classy;

public partial class MainWindow
{
    void RuntimeSelector()
    {
        var (card, rows) = U.Card("Runtime");
        var pick = new GlassSelect(KV("Classy", "classy", "LarpCity", "larpcity"), C.Runtime) { Name = "RuntimeSelector" };
        pick.ValueChanged += value =>
        {
            if (host.Running) { pick.Value = C.Runtime; return; }
            C.Runtime = value; host.Save(); ShowPage(false);
        };
        pick.IsEnabled = !host.Running;
        U.Add(rows, new U.SettingRow("Game engine", "Settings and saves stay separate for each engine.", false, U.SelectBox(pick)));
        Add(card);
    }
    void LarpWrite(Action action)
    {
        if (host.Running) { Toast("Close the game before changing its saved launch configuration.", true); return; }
        try { action(); Sync(); Toast("Saved for the next LarpCity launch."); }
        catch (Exception ex) { Toast(ex.Message, true); }
    }
    void LarpPage()
    {
        var profile = host.Larp;
        if (!File.Exists(profile.Package.LarpExe))
        {
            var (missing, rows) = U.Card("LarpCity 1.3.0");
            U.Add(rows, U.Para("The separate runtime has not been staged. Use scripts/stage-dual-runtime.ps1 with your working LarpCity installation. No original files are changed.", 13, U.White(.7), 20));
            Add(missing); return;
        }
        if (tab == "gfx") LarpGraphics(profile);
        else if (tab == "perf") LarpConfiguration(profile);
        else LarpTools(profile);
    }
    void LarpGraphics(LarpProfile profile)
    {
        var (preset, rows) = U.Card("Graphics preset");
        var select = Select("LarpPreset", () => LarpProfile.Presets.Append("custom").Select(p => new SelectOption(p, p == "custom" ? "Custom" : p == "default" ? "Default" : char.ToUpper(p[0]) + p[1..])).ToList(),
            () => profile.Preset, value => { if (value != "custom") LarpWrite(() => profile.ApplyPreset(value)); });
        U.Add(rows, new U.SettingRow("Preset", "Choose a starting point, then customize the settings below.", false, U.SelectBox(select)));
        refresh.Add(() => select.IsEnabled = !host.Running);
        Add(preset);
        var features = Hardware.LarpFeatures(Hardware.Cards().FirstOrDefault(), profile.Package.Bin);
        foreach (var group in LarpSettings.Groups)
        {
            var options = LarpProfile.AllTitleOptions.Where(o => o.Group == group.Key).ToArray();
            if (options.Length == 0) continue;
            var toggle = new GlassButton { Content = "Show", Size = GlassSize.Sm };
            var (card, contents) = U.Card(LarpPresentation.Label(group.Title), toggle);
            bool built = false;
            void Build()
            {
                if (built) return;
                built = true;
                var extra = new StackPanel { Visibility = Visibility.Collapsed };
                bool hasExtra = false;
                foreach (var option in options)
                {
                    var o = option;
                    var control = Select("Larp_" + o.Key,
                        () => new[] { "default" }.Concat(o.Values).Append(profile.Get(o)).Distinct().Select(v => new SelectOption(v, v == "default" ? "Default" + (LarpSettings.DefaultValue.TryGetValue(o.Key, out var native) ? " (" + LarpPresentation.Label(native) + ")" : "") : LarpPresentation.Label(v))).ToList(),
                        () => profile.Get(o), value =>
                        {
                            if (Hardware.LarpCan(features, o.Key, value) == false) { Toast("This backend is unavailable on this GPU or its required runtime libraries are missing.", true); return; }
                            LarpWrite(() => profile.Set(o, value));
                        });
                    var row = new U.SettingRow(LarpPresentation.Label(o.Caption), LarpHelp.For(o), o.Section == "untested", U.SelectBox(control));
                    bool advancedPicture = group.Key == "picture" && o.Key is not ("resolution" or "upscaler" or "upscaler_mode" or "upscaler_sharpening");
                    U.Add(advancedPicture ? extra : contents, row);
                    hasExtra |= advancedPicture;
                    refresh.Add(() => control.IsEnabled = !host.Running);
                }
                if (hasExtra)
                {
                    var more = new GlassButton { Content = "More picture settings", Size = GlassSize.Sm, Margin = new Thickness(0, 12, 0, 0) };
                    more.Click += (_, _) => { bool show = extra.Visibility != Visibility.Visible; extra.Visibility = show ? Visibility.Visible : Visibility.Collapsed; more.Content = show ? "Fewer picture settings" : "More picture settings"; };
                    U.Add(contents, more); U.Add(contents, extra);
                }
            }
            bool open = group.Key is "picture" or "framegen";
            if (open) Build();
            contents.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = open ? "Hide" : "Show";
            toggle.Click += (_, _) => { open = !open; if (open) Build(); contents.Visibility = open ? Visibility.Visible : Visibility.Collapsed; toggle.Content = open ? "Hide" : "Show"; Sync(); };
            Add(card);
        }
    }
    void LarpChoice(StackPanel rows, LarpProfile p, string file, string key, string label, string fallback, params string[] values)
    {
        var select = Select("LarpLaunch_" + key, () => values.Append(p.Read(file, "", key, fallback)).Distinct().Select(v => new SelectOption(v, (v is "0" or "1") && key != "frame_rate" ? (v == "1" ? "On" : "Off") : LarpPresentation.Label(v))).ToList(),
            () => p.Read(file, "", key, fallback), value => LarpWrite(() => p.SetFile(file, "", key, value)));
        var row = new U.SettingRow(label, LarpHelp.Launch(key) + "\n\n" + Path.GetFileName(file) + " · " + key, false, U.SelectBox(select));
        U.Add(rows, row);
        refresh.Add(() => select.IsEnabled = !host.Running);
    }
    void LarpConfiguration(LarpProfile p)
    {
        var (launch, rows) = U.Card("Launch settings");
        LarpChoice(rows, p, p.LauncherFile, "console", "Console", "series-x", "series-s", "series-x");
        LarpChoice(rows, p, p.OptionsFile, "frame_rate", "Frame-rate limit", "60", LarpProfile.FrameRates);
        LarpChoice(rows, p, p.LauncherFile, "intro", "Play intro", "0", "0", "1");
        LarpChoice(rows, p, p.LauncherFile, "dlss_preset", "DLSS model", "default", "default", "J", "K", "L", "M");
        LarpChoice(rows, p, p.LauncherFile, "fsr_auto_exposure", "FSR auto exposure", "default", "default", "off");
        LarpChoice(rows, p, p.LauncherFile, "smooth_shaders", "Smoother shader compilation", "0", "0", "1");
        LarpChoice(rows, p, p.LauncherFile, "no_mods", "Start without mods", "0", "0", "1");
        Add(launch);
        var inputToggle = new GlassButton { Content = "Show", Size = GlassSize.Sm };
        var (input, inputs) = U.Card("Keyboard, mouse & controller", inputToggle);
        inputs.Visibility = Visibility.Collapsed;
        inputToggle.Click += (_, _) => { bool show = inputs.Visibility != Visibility.Visible; inputs.Visibility = show ? Visibility.Visible : Visibility.Collapsed; inputToggle.Content = show ? "Hide" : "Show"; };
        LarpChoice(inputs, p, p.LauncherFile, "controls_mode", "Input mode", "auto", "auto", "mnk", "pad");
        LarpChoice(inputs, p, p.LauncherFile, "prompts", "Button prompts", "auto", "auto", "keys", "xbox", "playstation");
        LarpChoice(inputs, p, p.LauncherFile, "mouse_camera", "Mouse camera", "direct", "direct", "stick");
        LarpChoice(inputs, p, p.LauncherFile, "ds_triggers", "DualSense triggers", "1", "1", "0");
        LarpChoice(inputs, p, p.LauncherFile, "ds_trigger_strength", "Trigger strength", "strong", "strong", "medium", "weak");
        LarpChoice(inputs, p, p.LauncherFile, "ds_haptics", "DualSense haptics", "1", "1", "0");
        LarpChoice(inputs, p, p.LauncherFile, "ds_lightbar", "DualSense lightbar", "", "", "red", "amber", "magenta", "white");
        Add(input);
        var envToggle = new GlassButton { Content = "Edit", Size = GlassSize.Sm };
        var (environment, envRows) = U.Card("Environment overrides", envToggle);
        envRows.Visibility = Visibility.Collapsed;
        envToggle.Click += (_, _) => { bool show = envRows.Visibility != Visibility.Visible; envRows.Visibility = show ? Visibility.Visible : Visibility.Collapsed; envToggle.Content = show ? "Hide" : "Edit"; };
        var overrides = new TextBox { Text = C.LarpEnvOverrides, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Consolas"), Foreground = U.Ink, Background = U.Hex("#000000", .25), Height = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var applyOverrides = new GlassButton { Content = "Apply LARP overrides", Size = GlassSize.Sm, Margin = new Thickness(0, 10, 0, 10) };
        applyOverrides.Click += (_, _) => LarpWrite(() => { LarpProfile.Overrides(overrides.Text); C.LarpEnvOverrides = overrides.Text; host.Save(); });
        U.Add(envRows, U.Para("Only for LarpCity. Explicit overrides win over the imported INI and launch settings. Leave blank to reproduce Ignition. Save/cache paths remain separate. Unsupported variable names are not made functional by this editor.", 12.5, U.White(.6), 19));
        U.Add(envRows, overrides); U.Add(envRows, applyOverrides);
        refresh.Add(() => overrides.IsEnabled = applyOverrides.IsEnabled = !host.Running);
        Add(environment);
        foreach (var file in new[] { p.OptionsFile, p.ControlsFile, p.SettingsFile, p.LauncherFile }) LarpFileEditor(file);
    }
    void LarpFileEditor(string file)
    {
        string name = Path.GetFileName(file) switch { "options.ini" => "Advanced launch configuration", "controls.ini" => "Keyboard bindings", "settings.ini" => "Advanced graphics configuration", _ => "Launcher preferences" };
        var toggle = new GlassButton { Content = "Edit", Size = GlassSize.Sm };
        var (card, rows) = U.Card(name, toggle);
        rows.Visibility = Visibility.Collapsed;
        toggle.Click += (_, _) => { bool show = rows.Visibility != Visibility.Visible; rows.Visibility = show ? Visibility.Visible : Visibility.Collapsed; toggle.Content = show ? "Hide" : "Edit"; };
        var text = new TextBox { Text = File.Exists(file) ? File.ReadAllText(file) : "", AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Consolas"), FontSize = 12, Foreground = U.Ink, Background = U.Hex("#000000", .25), BorderBrush = U.White(.15), Padding = new Thickness(12), Height = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        var apply = new GlassButton { Content = "Apply " + Path.GetFileName(file), Size = GlassSize.Sm, Margin = new Thickness(0, 10, 0, 10) };
        apply.Click += (_, _) => LarpWrite(() =>
        {
            // Explicit whole-file editing is intentional; retain a recovery copy.
            if (File.Exists(file)) File.Copy(file, file + ".classy-before-edit", true);
            var ini = new LarpIni(text.Text); ini.Save(file);
            ShowPage(false);
        });
        U.Add(rows, text); U.Add(rows, apply);
        refresh.Add(() => { text.IsEnabled = apply.IsEnabled = !host.Running; });
        Add(card);
    }
    void LarpTools(LarpProfile p)
    {
        ReleaseAbout();
        ViseSettings();
        var (state, rows) = U.Card("LarpCity runtime and compatibility");
        U.Add(rows, U.Para("LarpCity 1.3.0 runs unchanged. Play with VIctoryTrainer uses its dedicated compatibility loader and resource bridge; interactive gameplay validation is pending. Ordinary Play retains native input. TrueKeys remains specific to the original Classy runtime.", 13, U.White(.7), 20));
        foreach (var feature in Hardware.LarpFeatures(Hardware.Cards().FirstOrDefault(), p.Package.Bin))
            U.Add(rows, U.Para(feature.Name + ": " + feature.Answer, 12.5, feature.Yes ? U.White(.7) : U.Hex("#FFD230"), 19));
        Add(state);
        var (log, logRows) = U.Card("Live logs and performance");
        var status = U.Para(host.LarpStatus, 12, U.White(.8), 19);
        var text = new TextBox { Text = host.LarpTail, IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("Consolas"), FontSize = 11, Foreground = U.Ink, Background = U.Hex("#000000", .25), Height = 250, TextWrapping = TextWrapping.NoWrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        U.Add(logRows, status); U.Add(logRows, text); Add(log);
        // One small UI refresh a second, never one callback per rendering/log line.
        Action tick = () => { status.Text = host.LarpStatus; text.Text = host.LarpTail; };
        host.LarpTick += tick;
        text.Unloaded += (_, _) => host.LarpTick -= tick;
        var (diagnostics, diagnosticRows) = U.Card("Crash diagnostics");
        U.Add(diagnosticRows, U.Para(host.LarpCrash, 13, U.White(.7), 20));
        U.Add(diagnosticRows, U.Para("Full output is kept in the separate runtime's logs folder. Its own data/7952987A/crashes.log records fault offsets. No automatic driver, registry, shader-heap or security changes are performed.", 12.5, U.White(.6), 19));
        Add(diagnostics);
    }
}
