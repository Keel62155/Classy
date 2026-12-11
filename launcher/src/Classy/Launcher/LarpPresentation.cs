// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;

namespace Classy.Launcher;

// Display-only formatting. INI keys, enum tokens and preset matching stay exact.
static class LarpPresentation
{
    static readonly HashSet<string> Acronyms = new(StringComparer.OrdinalIgnoreCase)
        { "DLSS", "FSR", "HDR", "SDR", "GPU", "CPU", "RAM", "VRAM", "LOD", "TAA", "MSAA", "SSAO", "SSR", "BVH", "VRS", "EV", "FPS", "NVIDIA", "AMD", "MFG", "UI" };
    public static string Label(string value)
    {
        if (value == "") return "Automatic";
        return value.ToLowerInvariant() switch
        {
            "series-s" => "Series S", "series-x" => "Series X",
            "dlss" => "DLSS", "fsr" => "FSR", "mvfg" => "MVFG", "ditto" or "dittosr" => "DittoSR",
            "mnk" => "Keyboard & mouse", "pad" => "Controller", "keys" => "Keyboard & mouse",
            "auto" => "Automatic", "xbox" => "Xbox", "playstation" => "PlayStation",
            "direct" => "Direct mouse", "stick" => "Emulated stick",
            "en" => "English", "de" => "German", "fr" => "French", "pl" => "Polish", "tr" => "Turkish",
            "zh-cn" => "Chinese (Simplified)", "zh-tw" => "Chinese (Traditional)", "es" => "Spanish",
            "pt-br" => "Portuguese (Brazil)", "ru" => "Russian", "it" => "Italian",
            _ when Regex.IsMatch(value, @"^\d+x\d+$") => value.Replace("x", " × "),
            _ when Regex.IsMatch(value, @"^[2-6]x$") => value.Replace("x", "×"),
            _ => Regex.Replace(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.ToLowerInvariant()), @"\b[A-Za-z]+\b",
                m => Acronyms.Contains(m.Value) ? m.Value.ToUpperInvariant() : m.Value)
        };
    }
    public static string Hint(string full)
    {
        int end = full.IndexOf(". ", StringComparison.Ordinal);
        return end >= 0 ? full[..(end + 1)] : full;
    }
}
