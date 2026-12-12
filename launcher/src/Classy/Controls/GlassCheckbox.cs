// SPDX-License-Identifier: MIT
// Native adaptation of bilalgursen/liquid-glass controls/Checkbox.tsx, using
// Claude's existing ControlGlass renderer, optics and shared spring scheduler.
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Classy.Glass;

namespace Classy.Controls;

public sealed class GlassCheckbox : Grid
{
    readonly View view;
    readonly double unit;
    Spring fill, press;
    bool selected, held;
    public event Action<bool>? Toggled;
    public GlassCheckbox(bool value, double size = 18)
    {
        unit=size/100; Width=Height=size; selected=value; fill=new Spring(value?1:0);
        Background=Brushes.Transparent; Cursor=Cursors.Hand; Focusable=true; FocusVisualStyle=null;
        view=new View(this); Children.Add(view.Surface);
        Loaded+=(_,_)=>ControlGlass.Add(view); Unloaded+=(_,_)=>ControlGlass.Remove(view);
        IsEnabledChanged+=(_,_)=>{Opacity=IsEnabled?1:.4; if(!IsEnabled) Release();};
        KeyDown+=(_,e)=>{if(IsEnabled&&!e.IsRepeat&&e.Key is Key.Space or Key.Enter){view.KeyLight(true);Toggle();e.Handled=true;}};
        KeyUp+=(_,e)=>{if(e.Key is Key.Space or Key.Enter)view.KeyLight(false);};
        LostKeyboardFocus+=(_,_)=>view.KeyLight(false);
    }
    public bool IsChecked { get=>selected; set {bool old=selected;selected=value;view.Invalidate();if(old!=value&&(UIElementAutomationPeer.FromElement(this) is Peer peer))peer.Changed(old,value);} }
    public void Toggle(){if(!IsEnabled)return;IsChecked=!IsChecked;Toggled?.Invoke(IsChecked);}
    void Release(){held=false;view.Release();view.Invalidate();if(IsMouseCaptured)ReleaseMouseCapture();}
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){base.OnMouseLeftButtonDown(e);if(!IsEnabled)return;Focus();held=true;CaptureMouse();view.PressAt(e.GetPosition(this));view.Invalidate();e.Handled=true;}
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e){base.OnMouseLeftButtonUp(e);bool toggle=held&&IsMouseOver;Release();if(toggle)Toggle();e.Handled=true;}
    protected override void OnLostMouseCapture(MouseEventArgs e){base.OnLostMouseCapture(e);held=false;view.Release();view.Invalidate();}
    protected override AutomationPeer OnCreateAutomationPeer()=>new Peer(this);
    sealed class Peer(GlassCheckbox owner):FrameworkElementAutomationPeer(owner),IToggleProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore()=>AutomationControlType.CheckBox;
        protected override string GetClassNameCore()=>nameof(GlassCheckbox);
        public override object? GetPattern(PatternInterface p)=>p==PatternInterface.Toggle?this:base.GetPattern(p);
        public ToggleState ToggleState=>owner.IsChecked?ToggleState.On:ToggleState.Off;
        public void Toggle(){if(!owner.IsEnabled)throw new ElementNotEnabledException();owner.Toggle();}
        public void Changed(bool old,bool value)=>RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty,old?ToggleState.On:ToggleState.Off,value?ToggleState.On:ToggleState.Off);
    }
    sealed class View:ControlGlassView
    {
        readonly GlassCheckbox c;
        public View(GlassCheckbox owner):base(owner){c=owner;Unit=c.unit;Width=180*Unit;Height=260*Unit;Left=-40*Unit;Top=-40*Unit;}
        public override bool Step(double dt){bool a=ControlPhysics.Step(ref c.fill,c.selected?1:0,18,1,dt);bool b=ControlPhysics.Step(ref c.press,c.held?1:0,ControlPhysics.PressOmega,ControlPhysics.PressZeta,dt);return a||b;}
        public override ControlLens Draw(DrawingContext bg)
        {
            double u=Unit,p=ControlPhysics.Saturate(c.fill.X);var rect=new Rect(40*u,40*u,100*u,100*u);
            bg.DrawRoundedRectangle(ControlTokens.Track,null,rect,30*u,30*u);
            if(p>.001){bg.PushOpacity(p);bg.DrawRoundedRectangle(ControlTokens.Accent,null,rect,30*u,30*u);bg.Pop();}
            if(p>.02){
                Point a=new(63*u,92*u),b=new(82*u,110*u),d=new(119*u,70*u);
                double first=(b-a).Length,second=(d-b).Length,travel=p*(first+second);
                var geometry=new StreamGeometry();using(var g=geometry.Open()){g.BeginFigure(a,false,false);g.LineTo(a+(b-a)*Math.Min(1,travel/first),true,false);if(travel>first)g.LineTo(b+(d-b)*Math.Min(1,(travel-first)/second),true,false);}
                var pen=new Pen(Brushes.White,13*u){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};bg.PushOpacity(p);bg.DrawGeometry(null,pen,geometry);bg.Pop();
            }
            var optics=GlassOptics.Slider.Scale(100*1.2*1.18/120) with {CornerRadius=30*1.2*1.18};
            optics=optics with {RestRefraction=optics.Refraction*.55};
            var lens=ControlPhysics.PressedLens(c.press.X,new Size(120,120),new Size(120*1.18,120*1.18),0,optics);
            lens.X=90;lens.Y=90;lens.Radius=30*(lens.Hy/50);return lens;
        }
    }
}
