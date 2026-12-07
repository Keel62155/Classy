using System.Windows;
using Classy.Controls;
using Classy.Glass;

namespace Classy.Tools;

/// <summary>Simulated pointer for scripted screenshots: drives the same entry points real input does.</summary>
public static class Sim
{
    static FrameworkElement? hovered, pressed;

    public static void Hover(Window w, FrameworkElement? e)
    {
        var engine = GlassEngine.For(w);
        if (hovered is not null && hovered != e) Leave(hovered);
        hovered = e;
        if (e is null) { engine.SimMove(new Point(-100, -100), null); ControlGlass.SimPointer(w, null); return; }
        engine.SimMove(engine.CentreOf(e), e);
        ControlGlass.SimPointer(w, engine.CentreOf(e));
        if (e is ISimTarget t) t.SimHover(true);
    }

    public static void Press(Window w, FrameworkElement? e)
    {
        if (e is null) return;
        Hover(w, e);
        var engine = GlassEngine.For(w);
        engine.SimDown(engine.CentreOf(e), e);
        pressed = e;
        if (e is ISimTarget t) t.SimPress(true);
    }

    public static void Release(Window w)
    {
        GlassEngine.For(w).SimUp();
        if (pressed is ISimTarget t) t.SimPress(false);
        pressed = null;
    }

    static void Leave(FrameworkElement e) { if (e is ISimTarget t) { t.SimPress(false); t.SimHover(false); } }
}

/// <summary>A control that can be hovered and pressed by a script.</summary>
public interface ISimTarget
{
    void SimHover(bool on);
    void SimPress(bool on);
}
