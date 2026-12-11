// Reused from zro-zro-zro-zro/Ignition 67b24eca7c5c661798c8427d475b1f6f19f7a753.
// Copyright (c) 2026 zro. MIT license: licenses/Ignition-MIT.txt.
#nullable disable
// What this PC has for the game, and the two Windows settings Ignition sets for it:
// - the graphics cards, and which upscalers and frame generators larp can use on them (by the card and the files in
//   the package, as larp's docs/environment-variables.md says what each needs);
// - which card the game runs on: Windows' per-app graphics preference (Settings > System > Display > Graphics),
//   HKCU\Software\Microsoft\DirectX\UserGpuPreferences, "GpuPreference=0/1/2;" under the exe's path;
// - which sound output the game plays on: Windows' per-app output device (Settings > System > Sound > Volume mixer),
//   set through the audio policy interface Windows' own mixer uses. It has no public documentation: the layout here is
//   the one EarTrumpet and Earmark (MIT, github.com/hoobio/earmark) use, for Windows 10 21H2 and later.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Classy.Launcher
{
    static class Hardware
    {
        // ---------------------------------------------------------------- graphics cards

        public sealed class Card
        {
            public string Name; public long Memory; public bool Nvidia, Amd, Intel, Rtx; public int RtxSeries;
            /// <summary>Built into the processor (Intel's own graphics, AMD's "Radeon Graphics"): Windows' power saving card.</summary>
            public bool Integrated;
            public string Shown => Name + (Memory > 0 ? ", " + Math.Round(Memory / 1073741824.0, Memory < 4L << 30 ? 1 : 0).ToString(System.Globalization.CultureInfo.InvariantCulture) + " GB" : "");
        }

        /// <summary>The PC's graphics cards from the display adapters' registry keys (virtual displays left out), the one
        /// with the most memory first.</summary>
        public static List<Card> Cards()
        {
            var list = new List<Card>();
            try
            {
                using (var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    foreach (string sub in cls?.GetSubKeyNames() ?? new string[0])
                    {
                        if (sub.Length != 4 || !sub.All(char.IsDigit)) continue;
                        try
                        {
                            using (var k = cls.OpenSubKey(sub))
                            {
                                string name = (k?.GetValue("DriverDesc") as string ?? "").Trim();
                                if (name.Length == 0) continue;
                                long mem = 0;
                                object q = k.GetValue("HardwareInformation.qwMemorySize");
                                if (q is long l) mem = l;
                                else if (q is byte[] qb && qb.Length >= 8) mem = BitConverter.ToInt64(qb, 0);
                                if (mem <= 0)
                                {
                                    object d = k.GetValue("HardwareInformation.MemorySize");
                                    if (d is int i) mem = (uint)i;
                                    else if (d is byte[] db && db.Length >= 4) mem = BitConverter.ToUInt32(db, 0);
                                }
                                var c = Describe(name, mem);
                                if (!c.Nvidia && !c.Amd && !c.Intel) continue; // a virtual display, a remote desktop's
                                if (!list.Any(x => x.Name == c.Name && x.Memory == c.Memory)) list.Add(c);
                            }
                        }
                        catch { }
                    }
            }
            catch { }
            return list.OrderByDescending(c => c.Memory).ToList();
        }

        public static Card Describe(string name, long memory)
        {
            var l = LarpSettings.Describe(name, memory);
            string n = name.ToUpperInvariant();
            var c = new Card { Name = name, Memory = memory, Nvidia = l.Nvidia, Amd = l.Amd, Intel = l.Intel, Rtx = l.Rtx, RtxSeries = l.RtxSeries };
            c.Integrated = c.Intel && !n.Contains("ARC")
                           || c.Amd && System.Text.RegularExpressions.Regex.IsMatch(n, @"^AMD RADEON(\(TM\))? GRAPHICS$|VEGA \d+ GRAPHICS|RADEON\(TM\) \d+M");
            return c;
        }

        // ---------------------------------------------------------------- what larp can use here

        public sealed class Feature { public string Name, Answer; public bool Yes; }

        /// <summary>The upscalers and frame generators larp offers, each with whether this PC can use it and why, from
        /// <paramref name="card"/> (the one the game runs on) and the files in <paramref name="bin"/>.</summary>
        public static List<Feature> LarpFeatures(Card card, string bin)
        {
            bool has(string rel) { try { return File.Exists(Path.Combine(bin, rel)); } catch { return false; } }
            bool dlss = has(@"dlss\nvngx_dlss.dll"), dlssg = has(@"dlss\nvngx_dlssg.dll");
            bool fsr = has(@"fsr\amd_fidelityfx_loader_dx12.dll"), ditto = has(@"dittosr\amd_fidelityfx_dx12.dll");
            bool rtx = card != null && card.Rtx, rtx40 = rtx && card.RtxSeries >= 40, rtx50 = rtx && card.RtxSeries >= 50;
            var f = new List<Feature>();
            void add(string name, bool yes, string answer) => f.Add(new Feature { Name = name, Yes = yes, Answer = answer });
            add("DLSS upscaling", rtx && dlss, !rtx ? "needs an NVIDIA RTX card" : !dlss ? "nvngx_dlss.dll isn't in bin\\dlss" : "yes");
            add("FSR upscaling", fsr, fsr ? "yes" : "FSR's files aren't in bin\\fsr");
            add("DittoSR upscaling", ditto, ditto ? "yes" : "DittoSR's files aren't in bin\\dittosr");
            add("DLSS frame generation", rtx40 && dlssg,
                !rtx40 ? "needs an NVIDIA RTX 40 or 50 card" : !dlssg ? "nvngx_dlssg.dll isn't in bin\\dlss"
                : rtx50 ? "yes, 2x to 6x" : "yes, 2x (3x to 6x with larp's MFG unlocker)");
            add("FSR frame generation", fsr, fsr ? "yes" : "FSR's files aren't in bin\\fsr");
            add("MVFG frame generation", true, "yes: larp's own, any card");
            add("DittoSR frame generation", ditto, ditto ? "yes" : "DittoSR's files aren't in bin\\dittosr");
            return f;
        }

        /// <summary>Whether a larp upscaler or frame generator value ("dlss", "fsr", "dittosr", "mvfg", "ditto") can run here;
        /// null for a value it doesn't know.</summary>
        public static bool? LarpCan(List<Feature> features, string key, string value)
        {
            string name;
            if (key == "upscaler") name = value == "dlss" ? "DLSS upscaling" : value == "fsr" ? "FSR upscaling" : value == "dittosr" ? "DittoSR upscaling" : null;
            else if (key == "frame_generator") name = value == "dlss" ? "DLSS frame generation" : value == "fsr" ? "FSR frame generation" : value == "mvfg" ? "MVFG frame generation" : value == "ditto" ? "DittoSR frame generation" : null;
            else return null;
            return name == null ? (bool?)null : features.FirstOrDefault(x => x.Name == name)?.Yes;
        }

    }
}
