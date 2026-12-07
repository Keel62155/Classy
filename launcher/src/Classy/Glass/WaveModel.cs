// WaveModel: the timeline of the wave that the Play buttons' sweep sends across the window: where its
// front and its edges are at each moment. Ported to C# from the kit's glass-wave-model.ts.
//
// Not ours: Distortion Waves 0.1.0 by Jakub Antalik (libraries.dev/waves),
// github.com/Jakubantalik/Libraries.dev, packages/distortion-waves/src/model.ts.
// Only what the "center" ring uses is ported (its particle paths included); the arithmetic is line for line.
//
// MIT License. Copyright (c) 2026 Jakub Antalik.
// Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
// associated documentation files (the "Software"), to deal in the Software without restriction,
// including without limitation the rights to use, copy, modify, merge, publish, distribute,
// sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions: The above copyright notice and this
// permission notice shall be included in all copies or substantial portions of the Software.
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
// NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
// NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
// DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

namespace Classy.Glass;

public sealed class WavePalette
{
    public double[][] Colors = [];
    public double[] Ahead = [0, 0, 0];
    public double[] Behind = [0, 0, 0];
}

/// <summary>DistortionWaveStyle: the numbers the front and the shader read.</summary>
public sealed class WaveStyle
{
    public bool Ring;
    public double Anticipation = 0.5, Travel = 2.28, LaunchGap = 0, Linger = -0.35, RimFade = 3.03;
    public double Pull = 24, Inhale = 56, GatherGlow = 0.33;
    public double Amplitude = 34, LensWidth = 150, Aberration = 0.78, Swell = 22;
    public double Blur = 18, BlurAhead = 90, BlurBehind = 240;
    public double Lead = 130, Tail = 300, Strength = 0.92;
    public double RimWidth = 14, RimUnevenness = 1, RimStrength = 0.82, RimSoftness = 343, CornerRadius = 62, RimPulse = 0.6;
    public double HairlineWidth = 1.5, HairlineOpacity = 0.9, HairlineWhite = 0.95, HairlineLinger = 0.47, HairlineFade = 3;
    public double Orientation = 0.5;
    public double GatherDots = 1;
    public double ParticleCount = 64, ParticleSize = 1.8, ParticleReach = 150, ParticleFlight = 30, ParticleGap = 24, ParticleLife = 2.19, ParticleSpread = 1;
    public WavePalette Palette = new();

    /// <summary>defaultStyle('center'): the tuned ring.</summary>
    public static WaveStyle Center() => new()
    {
        Ring = true,
        Anticipation = 0.25, Travel = 3.43, RimFade = 2.51, HairlineLinger = 0.96, Strength = 0.6, RimStrength = 0.6,
        Aberration = 0, GatherGlow = 0, GatherDots = 0, ParticleCount = 89, ParticleLife = 3.93, ParticleSpread = 0.64,
        ParticleReach = 90, ParticleFlight = 18, ParticleGap = 11, CornerRadius = 48, Pull = 14.4, Inhale = 33.6,
        Amplitude = 20.4, LensWidth = 90, Swell = 13.2, Blur = 10.8, BlurAhead = 54, BlurBehind = 144,
        Lead = 78, Tail = 180, RimSoftness = 205.8,
    };

    /// <summary>Seconds for the whole of it.</summary>
    public double Duration() => Anticipation + Math.Max(Math.Max(Travel * 0.6, Linger + RimFade), Math.Max(Linger + HairlineLinger + HairlineFade, ParticleLife));
}

public sealed class WaveFront
{
    public double Ox, Oy, Tilt, Spine, Radius, Moved, Squash = 1, Time, Energy, Swell, Width, Height, Gravity, Glow, ClearRadius, HairClearRadius, Rim, Sparkle, Flying, Hold;
    public bool Launched, HasCleared, Ring;
}

public static class WaveModel
{
    public const double COVER_ZONE = 60;
    const double ARC_SQUASH = 1.4, RELEASE = 0.22, GATHERED_GLOW = 0.5, OVERSHOOT = 100, SETTLE_START = 0.2, SETTLE_END = 0.55;

    /// <summary>CSS cubic-bezier(), solved by halving.</summary>
    public static Func<double, double> BezierEase(double x1, double y1, double x2, double y2)
    {
        static double B(double s, double a, double c) { double r = 1 - s; return 3 * r * r * s * a + 3 * r * s * s * c + s * s * s; }
        return x =>
        {
            if (x <= 0) return 0;
            if (x >= 1) return 1;
            double lo = 0, hi = 1;
            for (int i = 0; i < 24; i++) { double s = (lo + hi) / 2; if (B(s, x1, x2) < x) lo = s; else hi = s; }
            return B((lo + hi) / 2, y1, y2);
        };
    }

    static readonly Func<double, double> EASING = BezierEase(0.22, 1, 0.36, 1);
    static readonly Func<double, double> RIM_EASING = BezierEase(0.42, 0, 0.58, 1);

    public static double Smooth(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Where the wave is at <paramref name="progress"/> (0–1 of its duration); source is in the wave's points. No focus: a ring does not lean.</summary>
    public static WaveFront Front(double progress, System.Windows.Rect source, double width, double height, WaveStyle style, WaveFront f)
    {
        double dur = style.Duration();
        double t = Math.Clamp(progress, 0, 1) * dur;
        double sinceLaunch = t - style.Anticipation;
        double gathered = Smooth(0, Math.Max(style.Anticipation, 0.001), t);
        double x = Math.Clamp(sinceLaunch / style.Travel, 0, 1);
        double moved = EASING(x);

        bool ring = style.Ring;
        double fullSquash = ring ? 1 : ARC_SQUASH;
        double midX = source.X + source.Width / 2, midY = source.Y + source.Height / 2;
        double startRadius = Math.Min(source.Width, source.Height) / 2;
        double length = source.Width;
        double startSpine = ring ? 0 : Math.Max(0, length / 2 - startRadius);
        double opening = Smooth(0, 0.45, moved);

        double reach = 0;
        for (int i = 0; i < 4; i++)
        {
            double dx = ((i & 1) != 0 ? width : 0) - midX;
            double dy = ((i & 2) != 0 ? height : 0) - midY;
            reach = Math.Max(reach, Math.Sqrt(dx * fullSquash * (dx * fullSquash) + dy * dy));
        }
        double crossed = reach + (style.Swell + COVER_ZONE) * fullSquash;
        double settling = 1 - Smooth(SETTLE_START, SETTLE_END, x);
        double launchRadius = startRadius + Math.Max(style.LaunchGap, 0);
        double radius = sinceLaunch < 0 ? launchRadius + style.Inhale * (1 - gathered) : launchRadius + (crossed + OVERSHOOT - launchRadius) * moved;
        double gatheredGlow = Math.Min(GATHERED_GLOW * Math.Max(style.GatherGlow, 0), 1);
        double clearStart = startRadius - style.RimSoftness;
        double clearEnd = reach + (style.RimSoftness + style.Swell) * fullSquash;
        f.Ox = midX;
        f.Oy = midY;
        f.Tilt = 0;
        f.Spine = startSpine * (1 - opening);
        f.Radius = radius;
        f.Moved = moved;
        f.Squash = 1 + (fullSquash - 1) * Smooth(0, 0.5, moved);
        f.Time = t;
        f.Energy = Smooth(0, 0.05, x) * settling;
        f.Swell = style.Swell * Smooth(0, 0.3, moved);
        f.Width = width;
        f.Height = height;
        f.Gravity = style.Pull * gathered * (1 - Smooth(0, RELEASE, sinceLaunch));
        f.Glow = sinceLaunch < 0 ? gatheredGlow * gathered : (gatheredGlow + (1 - gatheredGlow) * Smooth(0, 0.07, x)) * settling;
        f.ClearRadius = clearStart + (clearEnd - clearStart) * RIM_EASING((sinceLaunch - style.Linger) / Math.Max(style.RimFade, 0.01));
        f.HairClearRadius = clearStart + (clearEnd - clearStart) * RIM_EASING((sinceLaunch - style.Linger - style.HairlineLinger) / Math.Max(style.HairlineFade, 0.01));
        f.Rim = style.RimStrength * Smooth(0, 0.1, x) * (1 - Smooth(0.9, 1, t / dur));
        f.Sparkle = Smooth(0, Math.Max(style.Anticipation, 0.001) * 0.35, t);
        f.Flying = Math.Max(sinceLaunch, 0);
        f.Launched = sinceLaunch > 0;
        f.HasCleared = radius > crossed;
        f.Ring = ring;
        f.Hold = ring ? startRadius : 0;
        return f;
    }

    // ------------------------------------------------------------------ particles (WaveParticle): the ring's paths only
    public sealed class Particle
    {
        public int Index;
        public double Column, Heading, Pace, Drift, Sway, SwayRate, TwinkleRate, Phase, Life, Size, Brightness, Hop, HopOffset;
    }

    static double PHash(int i, double n, double salt) { double v = Math.Sin(i * 12.9898 + n * 78.233 + salt * 37.719) * 43758.5453; return v - Math.Floor(v); }

    public static List<Particle> MakeParticles(WaveStyle style)
    {
        var o = new List<Particle>();
        for (int k = 0; k < Math.Round(style.ParticleCount); k++)
        {
            int i = k + 1;
            double Scatter(double step) => i * step % 1;
            double small = Scatter(0.5497004779);
            o.Add(new Particle
            {
                Index = i,
                Column = (Scatter(0.7548776662) * 2 - 1) * 0.92,
                Heading = Scatter(0.7548776662) * 2 * Math.PI,
                Pace = 0.35 + 0.72 * Math.Sqrt(Scatter(0.8191725134)),
                Drift = 15 + 50 * Scatter(0.6710436067),
                Sway = 3 + 11 * Scatter(0.4142135624),
                SwayRate = 2.5 + 3.5 * Scatter(0.7320508076),
                TwinkleRate = 8 + 12 * Scatter(0.2360679775),
                Phase = Scatter(0.6180339887) * 2 * Math.PI,
                Life = style.ParticleLife * (0.4 + 0.6 * Scatter(0.6457513111)),
                Size = style.ParticleSize * (0.55 + 0.45 * small * small),
                Brightness = 0.3 + 0.7 * Scatter(0.6055512755),
                Hop = 0.16 + 0.14 * Scatter(0.1231056256),
                HopOffset = Scatter(0.472135955),
            });
        }
        return o;
    }

    /// <summary>particleAt for a ring: the place (points) and opacity of a particle at this point of the wave.</summary>
    public static (double x, double y, double a) ParticleAt(Particle p, WaveFront front, System.Windows.Rect source, WaveStyle style)
    {
        double twinkle = 0.5 + 0.5 * Math.Sin(front.Time * p.TwinkleRate + p.Phase);
        double glint = p.Brightness * (0.7 + 0.3 * twinkle);
        double spread = Math.Clamp(style.ParticleSpread, 0, 1);
        double midX = source.X + source.Width / 2, midY = source.Y + source.Height / 2;
        if (!front.Launched)
        {
            double hops = front.Time / p.Hop + p.HopOffset;
            double count = Math.Floor(hops), along = hops - count;
            double hopping = Smooth(0, 0.25, along) * (1 - Smooth(0.55, 1, along));
            double ending = 1 - Smooth(style.Anticipation * 0.75, style.Anticipation, front.Time);
            double a0 = front.Sparkle * hopping * ending * glint * style.GatherDots;
            double angle = PHash(p.Index, count, 1) * 2 * Math.PI;
            double nearest = Math.Min(source.Width, source.Height) / 2 + style.ParticleGap + style.ParticleFlight;
            double away = nearest + Math.Max(style.ParticleReach - nearest, 0) * PHash(p.Index, count, 2);
            double d0 = away - style.ParticleFlight * along * along;
            return (midX + Math.Cos(angle) * d0, midY + Math.Sin(angle) * d0, a0);
        }
        double burning = 1 - Smooth(p.Life * 0.55, p.Life, front.Flying);
        double a = burning * glint;
        double swaying = p.Sway * Math.Sin(p.SwayRate * front.Flying + p.Phase) * Math.Min(front.Flying / 0.25, 1);
        double edge = Math.Min(source.Width, source.Height) / 2;
        double d = edge + ((front.Radius - edge) * p.Pace + p.Drift * front.Flying) * spread;
        double dx = Math.Cos(p.Heading), dy = Math.Sin(p.Heading);
        return (front.Ox + dx * d - dy * swaying, front.Oy + dy * d + dx * swaying, a);
    }

    public const int LUMPS = 7;
    static double LumpHash(int i, double a, double b) { double v = Math.Sin(i * a + b) * 43758.5453; return v - Math.Floor(v); }

    /// <summary>The lumps on the edges: centre, length and depth of each.</summary>
    public static void RimLumps(double time, double width, double height, double cornerRadius, double pulse, float[] out3x7)
    {
        double ex = Math.Max(width / 2 - cornerRadius, 0), ey = Math.Max(height / 2 - cornerRadius, 0);
        double perimeter = 4 * (ex + ey + 0.5 * Math.PI * cornerRadius);
        for (int i = 0; i < LUMPS; i++)
        {
            double a = LumpHash(i, 12.9898, 1.3), b = LumpHash(i, 78.233, 4.1), c = LumpHash(i, 39.425, 2.7);
            double centre = perimeter * (i + 0.35 * a) / LUMPS + time * (-22 + 44 * b) * (1 + 2 * pulse);
            double len = perimeter / LUMPS * (0.2 + 0.25 * c);
            double breath = (0.25 + 0.3 * pulse) * Math.Sin(time * (1.1 + 1.2 * a) * (1 + pulse) + i * 2.4);
            out3x7[i * 3] = (float)centre;
            out3x7[i * 3 + 1] = (float)len;
            out3x7[i * 3 + 2] = (float)((0.2 + 2.6 * b) * (1 + breath));
        }
    }

    public static float[] Oklab(double[] c)
    {
        static double Lin(double v) { double x = v / 255; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        double r = Lin(c[0]), g = Lin(c[1]), b = Lin(c[2]);
        double l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        double m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        double s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return [(float)(0.2104542553 * l + 0.793617785 * m - 0.0040720468 * s), (float)(1.9779984951 * l - 2.428592205 * m + 0.4505937099 * s), (float)(0.0259040371 * l + 0.7827717662 * m - 0.808675766 * s)];
    }
}
