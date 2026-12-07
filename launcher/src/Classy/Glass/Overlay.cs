using System.Windows;
using System.Windows.Controls;

namespace Classy.Glass;

/// <summary>
/// The window's top layer (the browser's top layer, where a popup's surface and a toast live): a canvas
/// over the whole root, laid out in the root's own coordinates.
/// </summary>
public static class Overlay
{
    public static Canvas Of(DependencyObject d)
    {
        var w = Window.GetWindow(d) ?? throw new InvalidOperationException("overlay outside a window");
        if (w.Content is not Panel root) throw new InvalidOperationException("the window's content must be a panel");
        foreach (var c in root.Children)
            if (c is Canvas cv && cv.Tag as string == "glass-overlay") return cv;
        var layer = new Canvas { Tag = "glass-overlay", ClipToBounds = false };
        Panel.SetZIndex(layer, 10000);
        Grid.SetRowSpan(layer, 99);
        Grid.SetColumnSpan(layer, 99);
        root.Children.Add(layer);
        return layer;
    }
}
