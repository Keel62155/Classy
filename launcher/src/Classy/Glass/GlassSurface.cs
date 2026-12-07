using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Classy.Gpu;

namespace Classy.Glass;

/// <summary>
/// Where a glass is shown: the kit's per-glass canvas. It sits inside its host and draws the glass the
/// engine made over the box the lens gives (the host's box plus room for the shadow and the swell), so it
/// paints past the host's edges, as the kit's canvas does.
/// </summary>
public sealed class GlassSurface : FrameworkElement
{
    WriteableBitmap? bitmap;
    bool hidden = true;
    /// <summary>The canvas box, from the host's top-left (DIPs).</summary>
    public Rect Box { get; set; }
    /// <summary>Undoes the host's own swell (a popup's control draws in the page's space): 1 / its scale, about its centre.</summary>
    public double Counter { get; set; } = 1;
    /// <summary>What of the canvas is shown (in the host's unscaled space); null = all of it.</summary>
    public Geometry? Cut { get; set; }

    public GlassSurface()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    internal void Show(GlassTarget target, int w, int h)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        if (bitmap is null || bitmap.PixelWidth != w || bitmap.PixelHeight != h)
            bitmap = new WriteableBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32, null);
        bitmap.Lock();
        target.ReadInto(bitmap.BackBuffer, bitmap.BackBufferStride);
        bitmap.AddDirtyRect(new Int32Rect(0, 0, w, h));
        bitmap.Unlock();
        hidden = false;
        InvalidateVisual();
    }

    public void Refresh() => InvalidateVisual();

    public void SetCounter(double k)
    {
        if (Math.Abs(Counter - k) < 1e-6) return;
        Counter = k;
        InvalidateVisual();
    }

    Rect? cutKeep, cutHole;
    /// <summary>Shows only this box of the canvas (null: all of it), less a hole if one is given.</summary>
    public void SetCut(Rect? keep, Rect? hole = null)
    {
        if (cutKeep == keep && cutHole == hole) return;
        cutKeep = keep;
        cutHole = hole;
        if (keep is null) Cut = null;
        else
        {
            var g = new PathGeometry { FillRule = FillRule.EvenOdd };
            g.AddGeometry(new RectangleGeometry(keep.Value));
            if (hole is not null) g.AddGeometry(new RectangleGeometry(hole.Value));
            g.Freeze();
            Cut = g;
        }
        InvalidateVisual();
    }

    internal void Hide()
    {
        if (hidden) return;
        hidden = true;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (hidden || bitmap is null) return;
        bool counter = Math.Abs(Counter - 1) > 1e-6;
        if (counter) dc.PushTransform(new ScaleTransform(Counter, Counter, ActualWidth / 2, ActualHeight / 2));
        if (Cut is not null) dc.PushClip(Cut);
        dc.DrawImage(bitmap, Box);
        if (Cut is not null) dc.Pop();
        if (counter) dc.Pop();
    }
}
