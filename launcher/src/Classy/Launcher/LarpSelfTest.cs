// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;

namespace Classy.Launcher;

static class LarpSelfTest
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool yes, string name) { if (!yes) throw new Exception("FAIL " + name); Console.WriteLine("PASS " + name); checks++; }
        string root = Path.Combine(Path.GetTempPath(), "classy-larp-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "data", "7952987A"));
        try
        {
            // VISE fixtures never execute a DLL or game. Exercise both runtime
            // directory layouts and exact per-process plugin/config selection.
            string viseBundle=Path.Combine(root,"vise-bundle");
            Directory.CreateDirectory(Path.Combine(viseBundle,"plugins"));Directory.CreateDirectory(Path.Combine(viseBundle,"profiles"));Directory.CreateDirectory(Path.Combine(viseBundle,"scripts"));
            File.WriteAllText(Path.Combine(viseBundle,"vise-bundle.json"),"{\"version\":\"0.4.0\",\"entry_proxy\":\"xinput1_4.dll\"}");
            foreach(string name in new[]{"xinput1_4.dll","vise_core.dll","plugins/vise-menu.asi","plugins/vise-mnk.asi","plugins/vise-luau.asi","profiles/test.json","scripts/test.luau"})File.WriteAllText(Path.Combine(viseBundle,name),"fixture "+name);
            foreach(string runtime in new[]{"classy","larp"}) {
                string folder=Path.Combine(root,"vise-check-"+runtime);Directory.CreateDirectory(folder);
                string exe=Path.Combine(folder,runtime=="classy"?"victory.exe":"larp.exe");
                var process=new System.Diagnostics.ProcessStartInfo(exe);
                byte[] originalIni=System.Text.Encoding.UTF8.GetBytes("; preserve exactly\r\n[vise]\r\ntick_hz=57\r\n");
                string config=Path.Combine(folder,"vise.ini");File.WriteAllBytes(config,originalIni);
                using(var lease=ViseLaunch.Configure(process,exe,true,false,false,viseBundle)) {
                    var selected=LarpIni.Load(config);string plugins=Path.Combine(folder,selected.Get("vise","plugins_dir")!);
                    Check(process.Environment["VISE_XINPUT_NO_BOOTSTRAP"]=="0",runtime+" VISE bootstrap enabled");
                    Check(!File.Exists(Path.Combine(plugins,"vise-menu.asi"))&&!File.Exists(Path.Combine(plugins,"vise-mnk.asi"))&&File.Exists(Path.Combine(plugins,"vise-luau.asi")),runtime+" regular VISE excludes ViceMenu and competing mouse input");
                    Check(selected.Get("vise","tick_hz")=="57",runtime+" existing VISE configuration preserved");
                }
                Check(File.ReadAllBytes(config).SequenceEqual(originalIni),runtime+" exact VISE configuration restored on exit");
                using(var lease=ViseLaunch.Configure(process,exe,true,true,false,viseBundle)) {
                    var selected=LarpIni.Load(config);
                    Check(File.Exists(Path.Combine(folder,selected.Get("vise","plugins_dir")!,"vise-menu.asi"))&&selected.Get("vise","enable_overlay")=="true",runtime+" ViceMenu loads original plugin and overlay");
                }
                ViseLaunch.Configure(process,exe,false,false,false,"");
                Check(process.Environment["VISE_XINPUT_NO_BOOTSTRAP"]=="1"&&process.Environment["VISE_DISABLE_BOOTSTRAP"]=="1",runtime+" unchecked VISE cannot bootstrap");
                bool conflict=false;try{ViseLaunch.Configure(process,exe,true,false,true,viseBundle);}catch(IOException){conflict=true;}
                Check(conflict,runtime+" VISE and trainer cannot launch together");
                bool disabledMenu=false;try{ViseLaunch.Configure(process,exe,false,true,false,viseBundle);}catch(IOException){disabledMenu=true;}
                Check(disabledMenu,runtime+" ViceMenu requires enabled VISE");
            }
            var viseCfg=new Cfg{LaunchWithVise=true,ViseDir=viseBundle,Output="1664x936"};
            string viseConfig=Path.Combine(root,"vise-preferences.json");viseCfg.Save(viseConfig);var savedVise=Cfg.Load(viseConfig);
            Check(savedVise.LaunchWithVise&&savedVise.ViseDir==viseBundle&&savedVise.Output=="1664x936","VISE preference/directory persist without losing display settings");
            string trainerProfile = Path.Combine(root, "trainer");
            string shvi = Path.Combine(trainerProfile, "shvi");
            Directory.CreateDirectory(Path.Combine(shvi, "plugins"));
            File.WriteAllText(Path.Combine(shvi, "shvi_core.dll"), "test-core-shvi_runner_abi");
            File.WriteAllText(Path.Combine(shvi, "plugins", "trainer.asi"), "test-plugin");
            var launch = new System.Diagnostics.ProcessStartInfo(Path.Combine(root, "bin", "larp.exe"));
            launch.Environment["LOCALAPPDATA"] = Path.Combine(root, "private-appdata");
            LarpTrainer.Configure(launch, trainerProfile, true);
            Check(launch.Environment["SHVI_RUNNER_START"] == "1", "Larp trainer route explicitly armed");
            Check(launch.Environment["SHVI_PROFILE_DIR"] == shvi, "Trainer profile separate from game");
            Check(launch.Environment["VISE_XINPUT_NO_BOOTSTRAP"] == "1", "No competing VISE interpreter hook");
            Check(File.Exists(Path.Combine(root, "bin", "mods", "shvi_core.dll")) && !File.Exists(Path.Combine(root, "bin", "mods", "trainer.asi")), "Only core enters native mods loader");
            LarpTrainer.Configure(launch, trainerProfile, true);
            Check(!Directory.GetFiles(Path.Combine(root, "bin", "mods"), "*.backup-*").Any(), "Repeated unchanged launch does not replace core");
            LarpTrainer.Configure(launch, trainerProfile, false);
            Check(!launch.Environment.ContainsKey("SHVI_RUNNER_START"), "Plain play never arms trainer");
            Check(!launch.Environment.ContainsKey("VISE_XINPUT_NO_BOOTSTRAP"), "Plain play retains VISE bootstrap");
            Directory.CreateDirectory(Path.Combine(root, "mods"));
            File.WriteAllText(Path.Combine(root, "mods", "ViceHook.dll"), "conflict");
            bool duplicateBlocked = false;
            try { LarpTrainer.Configure(launch, trainerProfile, true); } catch (IOException) { duplicateBlocked = true; }
            Check(duplicateBlocked, "Competing ScriptHook fails before launch");
            var ini = new LarpIni("; keep me\r\n[picture]\r\nvalue = old ; inline\r\n[unknown]\r\nvalue = untouched\r\n");
            ini.Set("picture", "value", "new");
            Check(ini.Get("picture", "value") == "new" && ini.Get("unknown", "value") == "untouched", "INI sections do not collide");
            Check(ini.Text.Contains("; keep me\r\n") && ini.Text.Contains("new ; inline"), "Unknown comments and line endings survive");
            ini.Set("", "console", "series-s"); Check(ini.Get("", "console") == "series-s", "Unsectioned setting remains unsectioned");
            var duplicate = new LarpIni("[a]\r\nk=first\r\nk=last\r\n"); duplicate.Set("a", "k", "new");
            Check(duplicate.Get("a", "k") == "new" && !duplicate.Text.Contains("last"), "Duplicate keys cannot undo an edit");
            bool rejected = false; try { ini.Set("a", "key", "one\nother=two"); } catch (ArgumentException) { rejected = true; }
            Check(rejected, "INI newline injection rejected");
            var profile = new LarpProfile(root);
            File.WriteAllText(profile.SettingsFile, "[untested]\ntex_lod_scale_global = 1\n[private]\nunknown = retain\n[picture]\nupscaler = dlss\n");
            var alias = LarpSettings.Options.First(o => o.Key == "texture_distance_all");
            profile.Set(alias, "0.5");
            Check(File.ReadAllText(profile.SettingsFile).Contains("tex_lod_scale_global = 0.5"), "Original option alias is updated in place");
            foreach (string preset in LarpProfile.Presets)
            {
                profile.ApplyPreset(preset);
                Check(profile.Preset == preset, "Exact preset matching: " + preset);
                Check(profile.Get(LarpSettings.Options.First(o => o.Key == "upscaler")) == "dlss", "Preset leaves unrelated upscaler alone: " + preset);
                foreach (var option in LarpSettings.Options.Where(o => LarpSettings.PresetValue(preset, o) is not null))
                    Check(profile.Get(option) == LarpSettings.PresetValue(preset, option), preset + ": " + option.Key);
            }
            profile.ApplyPreset("low"); profile.Set(LarpSettings.Options.First(o => o.Key == "reflection_quality"), "medium");
            Check(profile.Preset == "custom", "Individual quality change becomes Custom");
            Check(LarpIni.Load(profile.SettingsFile).Get("private", "unknown") == "retain", "Unknown user preference survives all presets");
            Check(LarpSettings.Options.Length == 101 && LarpProfile.AllTitleOptions.Length == 103, "Pinned Ignition 101 / runtime 103 catalog coverage");
            foreach (var option in LarpProfile.AllTitleOptions)
                Check(LarpHelp.For(option).Contains("INI: [" + option.Section + "] " + option.Key), "Context help available: " + option.Key);
            var env = LarpProfile.InputEnvironment(new(StringComparer.OrdinalIgnoreCase));
            Check(env.Count == 0, "Default input does not freeze in-game settings with overrides");
            env = LarpProfile.InputEnvironment(new(StringComparer.OrdinalIgnoreCase) { ["controls_mode"] = "mnk", ["ds_haptics"] = "0" });
            Check(env["LARP_CONTROLS"] == "mnk" && env["LARP_DS_HAPTICS"] == "0", "Exact Ignition input mappings");
            string game = Path.Combine(root, "game with spaces"); Directory.CreateDirectory(game);
            File.WriteAllText(Path.Combine(game, "game_scarlett_master.exe"), "fixture, never executed");
            File.WriteAllText(Path.Combine(root, "game-dir.txt"), game);
            File.WriteAllText(profile.OptionsFile, "frame_rate=60\nstream_budget=default\n");
            File.WriteAllText(profile.LauncherFile, "console=series-s\nintro=1\ndlss_preset=K\n");
            var plan = profile.Plan();
            Check(plan.ArgumentList[1] == Path.Combine(game, "game_scarlett_master.exe"), "Arguments preserve paths with spaces without shell parsing");
            Check(plan.ArgumentList.Contains("series-s") && !plan.ArgumentList.Contains("-skipToIIS"), "Imported console and intro preserved");
            Check(plan.Environment["LARP_DLSS_PRESET"] == "K" && plan.Environment["LARP_FRAME_RATE"] == "60", "Reference model and game cadence preserved");
            Check(plan.Environment["LARP_LOG"] == "info", "Normal runtime diagnostics survive inherited shell logging filters");
            Check(LarpPresentation.Label("dlss") == "DLSS" && LarpPresentation.Label("performance") == "Performance", "Premium backend labels are display-only");
            Check(LarpPresentation.Label("NVIDIA REFLEX") == "NVIDIA Reflex" && LarpPresentation.Label("2x") == "2×", "Technical names retain their proper capitalization");
            Check(LarpPresentation.Label("1920x1080") == "1920 × 1080", "Resolution labels retain exact dimensions");
            Check(plan.Environment["LARP_DATA_DIR"] == Path.Combine(root, "data") && plan.Environment["LARP_CACHE_DIR"] == Path.Combine(root, "cache"), "Independent data/cache environment");
            var overridden = profile.Plan("LARP_FRAME_RATE=40\nLARP_DLSS_PRESET=J");
            Check(overridden.Environment["LARP_FRAME_RATE"] == "40" && overridden.Environment["LARP_DLSS_PRESET"] == "J", "Runtime overrides win only when explicitly supplied");
            foreach (var invalid in new[] { "PATH=x", "VICTORY_DLSS=1", "LARP_DATA_DIR=elsewhere", "LARP_CACHE_DIR=elsewhere", "bad" })
            {
                bool refused = false; try { LarpProfile.Overrides(invalid); } catch (ArgumentException) { refused = true; }
                Check(refused, "Invalid/shared path override refused: " + invalid.Split('=')[0]);
            }
            File.WriteAllText(Path.Combine(root, "classy.json"), "{}");
            var cfg = new Cfg { Runtime = "larpcity", LarpRoot = root, Output = "1664x936" };
            Check(cfg.Save(Path.Combine(root, "classy.json")), "Save runtime selection");
            var loaded = Cfg.Load(Path.Combine(root, "classy.json"));
            Check(loaded.Runtime == "larpcity" && loaded.LarpRoot == root && loaded.Output == "1664x936", "Runtime selection preserves Classy graphics");
            Console.WriteLine("ALL PASS: " + checks + " checks; no game, DLL or script was executed."); return 0;
        }
        finally
        {
            // Only this owned test fixture, with resolved temp parent/name checks.
            string resolved = Path.GetFullPath(root);
            if (resolved.StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) && Path.GetFileName(resolved).StartsWith("classy-larp-tests-")) Directory.Delete(resolved, true);
        }
    }
}
