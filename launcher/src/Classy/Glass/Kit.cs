namespace Classy.Glass;

// Ported from Liquid Glass UI (bilalgursen/liquid-glass, MIT), engine.ts and glass-layer.tsx. Names and
// numbers are the kit's own; comments in quotes are its own words. Read on every frame: not tuned here.

public struct Spring
{
    public double X, V;
    public Spring(double x) { X = x; V = 0; }
}

public readonly record struct SpringTune(double Omega, double Zeta);

public static class K
{
    public static double Lerp(double a, double b, double t) => a + (b - a) * t;
    public static double Clamp(double v, double a = 0, double b = 1) => Math.Max(a, Math.Min(b, v));
    public static double Smooth(double a, double b, double v)
    {
        var t = Clamp((v - a) / (b - a));
        return t * t * (3 - 2 * t);
    }
    public static double[] MixRgb(double[] a, double[] b, double t) => [Lerp(a[0], b[0], t), Lerp(a[1], b[1], t), Lerp(a[2], b[2], t)];
    public static double Luminance(double[] c) => 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];

    /// <summary>engine.ts stepSpring: "Damped spring. omega = speed (rad/s), zeta = damping ratio (&lt; 1 bounces). Returns true while moving."</summary>
    public static bool Step(ref Spring s, double target, SpringTune t, double dt)
    {
        double omega = t.Omega, zeta = t.Zeta;
        var d = s.X - target;
        if (zeta > 0.9995)
        {
            var b = s.V + omega * d;
            var e = Math.Exp(-omega * dt);
            s.X = target + (d + b * dt) * e;
            s.V = (s.V - omega * b * dt) * e;
        }
        else
        {
            var wd = omega * Math.Sqrt(1 - zeta * zeta);
            var b = (s.V + zeta * omega * d) / wd;
            var e = Math.Exp(-zeta * omega * dt);
            var cos = Math.Cos(wd * dt);
            var sin = Math.Sin(wd * dt);
            var x = (d * cos + b * sin) * e;
            s.X = target + x;
            s.V = e * wd * (b * cos - d * sin) - zeta * omega * x;
        }
        // "Thresholds scale with the target so pixel springs do not idle on an invisible tail."
        var scale = Math.Max(1, Math.Abs(target));
        var settled = Math.Abs(s.X - target) < 5e-4 * scale && Math.Abs(s.V) < 0.005 * scale;
        if (settled) { s.X = target; s.V = 0; }
        return !settled;
    }

    public const double DESIGN_HEIGHT = 120;

    // SPRINGS
    public static readonly SpringTune Press = new(16, 0.6);
    public static readonly SpringTune HoverX = new(17, 0.42);
    public static readonly SpringTune HoverY = new(12, 0.34);
    public static readonly SpringTune DropletOut = new(5, 0.72);
    public static readonly SpringTune DropletIn = new(13, 0.7);
    public static readonly SpringTune Slide = new(14, 0.75);
    public static readonly SpringTune Drag = new(40, 0.999);

    // glass-layer.tsx
    public const double PRESS_SCALE = 1.08;
    public const double HOVER_SCALE = 1.04;
    public const double HOVER_GROW = 0.08;
    public const double MAX_GROW_PX = 6;
    public const double DROPLET_GAP = 0.25;
    public const int GROW = 24;
    public const int GROW_WIDE = 128;

    // MIRROR
    public static class Mirror
    {
        public const double line = 1, band = 0.7, depth = 0.58, fall = 1, soft = 1, gain = 1.8, dim = 0.65, under = 0.08, underFull = 0.24,
            reach = 0.55, reachMin = 24, reachMax = 96, near = 0.25, mid = 0.35, far = 0.4, bounce = 0.6, tint = 1;
    }

    // LIGHT
    public static class Light
    {
        public const bool on = true;
        public const double strength = 0.3, strengthDark = 0.16, press = 1, size = 0.9, sizeMin = 36, sizeMax = 180, rise = 0.24, riseBounce = 0.2, fade = 0.42;
    }

    /// <summary>GLOW / GLOW_SMALL / GLOW_BRIEF: the light of a press on a button.</summary>
    public sealed record Glow(double amount, double stack, double select, double selectReach, double selectSpread, double selectLeave,
        double reach, double spread, double hold, double riseSpeed, double fadeSpeed, double spreadSpeed, double cover, double coverUntil, double coverFadeSpeed, double halo)
    {
        public static readonly Glow Wide = new(3.55, 3, 0.45, 1.6, 1.2, 0.5, 1.65, 3, 0.2, 60, 5.5, 5, 0.9, 0.1, 10, 0.35);
        public static readonly Glow Small = Wide with { reach = 0.7, spread = 0.7, riseSpeed = 24, coverUntil = 0.5 };
        public Glow Brief() => this with { hold = 0.05, riseSpeed = 90, fadeSpeed = 11, spreadSpeed = 10 };
        public static Glow Mix(double small)
        {
            if (small <= 0) return Wide;
            if (small >= 1) return Small;
            Glow a = Wide, b = Small;
            double L(double x, double y) => Lerp(x, y, small);
            return new(L(a.amount, b.amount), L(a.stack, b.stack), L(a.select, b.select), L(a.selectReach, b.selectReach), L(a.selectSpread, b.selectSpread),
                L(a.selectLeave, b.selectLeave), L(a.reach, b.reach), L(a.spread, b.spread), L(a.hold, b.hold), L(a.riseSpeed, b.riseSpeed), L(a.fadeSpeed, b.fadeSpeed),
                L(a.spreadSpeed, b.spreadSpeed), L(a.cover, b.cover), L(a.coverUntil, b.coverUntil), L(a.coverFadeSpeed, b.coverFadeSpeed), L(a.halo, b.halo));
        }
    }

    /// <summary>A CSS colour as 0..1 RGB (alpha ignored, as the kit's resolveColor result is used for surfaces).</summary>
    public static double[] Rgb(byte r, byte g, byte b) => [r / 255.0, g / 255.0, b / 255.0];
}

/// <summary>engine.ts GlassLens: everything the engine needs to draw one glass, in CSS px of its canvas.</summary>
public sealed class Lens
{
    public double Left, Top, Width, Height;   // the canvas box, from the host's top-left
    public double Unit = 1;
    public double Cx, Cy, Hx, Hy;              // the body: centre (canvas px) and half size
    public double Radius = 999;
    public double[]? Corners;
    public double BodyX;
    public (double x, double r, double k)? Droplet;
    public Blob? Blob;
    public double Bevel, Band = double.NaN;
    public double Shadow, ShadowSoftness, ShadowOffset;
    public bool ShadowFlush;
    public double Strength = 1;
    public Tune? Tune;
    public double[] Color = [1, 1, 1];
    public double[]? Border;
    public double BorderAlpha = 1;
    public double? BorderWidth;
    public (double[] color, double alpha, double width)? Outline;
    public double[] Surface = [1, 1, 1];
    public double EdgeClear = 0.2;
    public bool CursorLight = true, PointerLight = true;
    public double? ReflectionHeight;           // reflection: the rim mirrors what surrounds it (clear glass)
    public Refraction? Refraction;
    public double ScreenX, ScreenY;            // the host's centre in the window (DIPs)
    public GlowSpot? Glow;                     // a light the lens brings itself (a popup's)
    public double ScreenDx, ScreenDy;          // the body's centre from the host's centre (a lens that slides)
    /// <summary>Paints the lens's own layers (back, and front over the glass) instead of the page behind it.</summary>
    public ILayerPainter? Layers;
}

/// <summary>A lens that paints its own layers (refraction.paint with a front layer): GlassLens's options.</summary>
public interface ILayerPainter
{
    /// <summary>Premultiplied BGRA, top row first, devW x devH each; front may be null.</summary>
    (byte[] back, byte[]? front) Paint(int devW, int devH, double dpr);
}

public sealed class Refraction
{
    public double Refract, Magnify, Dispersion = 0.12, BlurCenter = 0.35, BlurEdge = 2.2, Frost, Blur, BlurMix = 1;
    public double Radial;
}

public sealed class Tune
{
    public double? Rim, RimWidth, Fresnel, Inner, Reflection, Caustic, Mirror, BendCurve, BendDepth, Saturation, FrostEdge;
}

public sealed class Blob
{
    public double X, Y, Hx, Hy, R, K;
    public (double x, double w)? Neck;
    public (double amount, double reach)? Fade;
    public BlobMaterial? Material;
}

public sealed class BlobMaterial
{
    public double Frost, Blur, BendCurve = 1.6, BendDepth = 1, BorderWidth, BorderAlpha, BorderShade = 1, Saturation = 1;
    public double[]? Color;
}

public sealed class GlowSpot
{
    public double X, Y, R, Amount, Blob = 1;
    public int Halo; // 0 none, 1 body, 2 blob
    public double HaloAmount;
}
