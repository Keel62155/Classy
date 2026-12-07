using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Classy.Gpu;

namespace Classy.Tools;

/// <summary>
/// Shader check: draws every glass the browser mock-up drew (tools\capture, the kit's own uniforms and pictures)
/// through the Direct3D 11 port and compares the pixels with what WebGL drew.
///   Classy.exe --replay capture.json outDir
/// </summary>
public static class Replay
{
    public static int Run(string json, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var gpu = GpuDevice.Shared;
        var prog = gpu.Glass;
        using var doc = JsonDocument.Parse(File.ReadAllText(json));
        var report = new StringBuilder();
        int i = 0, worst = 0;
        using var target = new GlassTarget(gpu, false);
        using var back = new Picture(gpu, true);
        using var front = new Picture(gpu, false);
        using var around = new Picture(gpu, true);
        foreach (var d in doc.RootElement.EnumerateArray())
        {
            int w = d.GetProperty("w").GetInt32(), h = d.GetProperty("h").GetInt32();
            prog.Clear();
            foreach (var u in d.GetProperty("uniforms").EnumerateObject())
                prog.Set(u.Name, u.Value.EnumerateArray().Select(x => (float)x.GetDouble()).ToArray());
            bool hasBack = Load(d, "back", back), hasFront = Load(d, "front", front), hasAround = Load(d, "around", around);
            RawRect? sc = null;
            if (d.TryGetProperty("scissor", out var s) && s.ValueKind == JsonValueKind.Array)
            {
                var a = s.EnumerateArray().Select(x => x.GetInt32()).ToArray();
                sc = new RawRect(a[0], h - a[1] - a[3], a[0] + a[2], h - a[1]);
            }
            target.Ensure(w, h);
            prog.Draw(target.Target, w, h, hasBack ? back : null, hasFront ? front : null, hasAround ? around : null, null, sc);
            var mine = target.Read();
            // WebGL's pixels: RGBA, bottom row first, premultiplied
            var gl = Convert.FromBase64String(d.GetProperty("out").GetString()!);
            var theirs = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int sIdx = ((h - 1 - y) * w + x) * 4, dIdx = (y * w + x) * 4;
                    theirs[dIdx] = gl[sIdx + 2]; theirs[dIdx + 1] = gl[sIdx + 1]; theirs[dIdx + 2] = gl[sIdx]; theirs[dIdx + 3] = gl[sIdx + 3];
                }
            int max = 0, over2 = 0; double sum = 0;
            var diff = new byte[w * h * 4];
            int counted = 0;
            for (int p = 0; p < mine.Length; p += 4)
            {
                int px_ = p / 4 % w, py_ = p / 4 / w;
                // WebGL leaves the shared canvas as it was outside the scissor (the kit copies only the inside)
                if (sc is RawRect r && (px_ < r.Left || px_ >= r.Right || py_ < r.Top || py_ >= r.Bottom)) { theirs[p] = theirs[p + 1] = theirs[p + 2] = theirs[p + 3] = 0; continue; }
                counted++;
                int m = 0;
                for (int c = 0; c < 4; c++) m = Math.Max(m, Math.Abs(mine[p + c] - theirs[p + c]));
                max = Math.Max(max, m); sum += m; if (m > 2) over2++;
                byte v = (byte)Math.Min(255, m * 16);
                diff[p] = diff[p + 1] = diff[p + 2] = v; diff[p + 3] = 255;
            }
            worst = Math.Max(worst, max);
            string text = d.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
            report.AppendLine($"{i,3} {w}x{h} '{text}': max {max}, mean {sum / Math.Max(1, counted):0.000}, >2 levels {100.0 * over2 / Math.Max(1, counted):0.00}%");
            Save(Path.Combine(outDir, $"{i:000}-native.png"), mine, w, h);
            Save(Path.Combine(outDir, $"{i:000}-webgl.png"), theirs, w, h);
            Save(Path.Combine(outDir, $"{i:000}-diff16x.png"), diff, w, h);
            i++;
        }
        report.AppendLine($"worst max difference: {worst} levels in 255");
        File.WriteAllText(Path.Combine(outDir, "report.txt"), report.ToString());
        Console.WriteLine(report.ToString());
        return 0;
    }

    static bool Load(JsonElement d, string name, Picture into)
    {
        if (!d.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("url", out var url)) return false;
        var (px, w, h) = Decode(url.GetString()!);
        if (p.TryGetProperty("part", out var part))
        {
            var (ppx, pw, ph) = Decode(part.GetProperty("url").GetString()!);
            int x = part.GetProperty("x").GetInt32(), yGl = part.GetProperty("y").GetInt32();
            int yTop = h - yGl - ph;
            for (int y = 0; y < ph; y++)
                if (yTop + y >= 0 && yTop + y < h) Buffer.BlockCopy(ppx, y * pw * 4, px, ((yTop + y) * w + x) * 4, Math.Min(pw, w - x) * 4);
        }
        into.Upload(px, w, h, w * 4);
        return true;
    }

    static (byte[] px, int w, int h) Decode(string dataUrl)
    {
        var bytes = Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',') + 1)..]);
        var dec = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var conv = new FormatConvertedBitmap(dec.Frames[0], PixelFormats.Pbgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight;
        var px = new byte[w * h * 4];
        conv.CopyPixels(px, w * 4, 0);
        return (px, w, h);
    }

    public static void Save(string file, byte[] pbgra, int w, int h)
    {
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pbgra, w * 4);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(file);
        enc.Save(f);
    }
}
