using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// One noninteractive display owns all numeric-arrow hints. No native ToolTip
// registration is involved, so automatic and forced popups cannot overlap.
internal sealed class DelayedControlHint:IDisposable
{
    readonly System.Windows.Forms.Timer delay=new(){Interval=100},lifetime=new(){Interval=12000},monitor=new(){Interval=30};
    readonly PassiveOverlaySurface surface=new();readonly List<Action> detach=[];
    readonly List<(Control Control,Func<string> Text)> bindings=[];Control? blocked;
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")]static extern bool IsChild(IntPtr parent,IntPtr child);
    internal static bool IsPointerOver(Control control,Point point)
    {
        if(!control.IsHandleCreated)return false;
        var h=WindowFromPoint(point);
        return h==control.Handle||IsChild(control.Handle,h);
    }
    internal Func<Control,Point,bool> HitTest=IsPointerOver;
    Control? owner;Func<string>? text;bool disposed;
    internal Func<Point> Pointer=()=>Cursor.Position;
    internal bool Visible=>surface.Visible;
    internal string CurrentText{get;private set;}="";
    internal Control? OwnerControl=>owner;
    internal int DelayMilliseconds=>delay.Interval;
    internal Bitmap? Image=>surface.Image;
    internal Rectangle Bounds=>surface.Bounds;
    internal DelayedControlHint(){delay.Tick+=(_,_)=>ShowPending();lifetime.Tick+=(_,_)=>{blocked=owner;Hide();};monitor.Tick+=(_,_)=>Scan();}
    internal void Attach(Control control,Func<string> value)
    {
        EventHandler enter=(_,_)=>Enter(control,value),leave=(_,_)=>{if(owner==control&&!Hovering(control,Pointer()))Hide();};
        MouseEventHandler down=(_,_)=>{if(owner==control){blocked=control;Hide();}};
        control.MouseEnter+=enter;control.MouseLeave+=leave;control.MouseDown+=down;control.EnabledChanged+=leave;control.VisibleChanged+=leave;control.Disposed+=leave;
        bindings.Add((control,value));monitor.Start();
        detach.Add(()=>{control.MouseEnter-=enter;control.MouseLeave-=leave;control.MouseDown-=down;control.EnabledChanged-=leave;control.VisibleChanged-=leave;control.Disposed-=leave;});
    }
    bool Hovering(Control control,Point point)=>!control.IsDisposed&&!control.Disposing&&control.Visible&&control.Enabled&&control.RectangleToScreen(control.ClientRectangle).Contains(point)&&HitTest(control,point);
    void Scan()
    {
        if(disposed)return;Point point=Pointer();var next=bindings.FirstOrDefault(b=>Hovering(b.Control,point));
        if(next.Control is null){Hide();blocked=null;return;}
        if(Control.MouseButtons!=MouseButtons.None){blocked=next.Control;Hide();return;}
        if(blocked is not null&&blocked!=next.Control)blocked=null;
        if(owner!=next.Control)Enter(next.Control,next.Text);
        else if(surface.Visible&&CurrentText!=next.Text())Enter(next.Control,next.Text);
    }
    void Enter(Control control,Func<string> value)
    {
        if(blocked==control)return;
        if(owner==control){text=value;if(delay.Enabled||surface.Visible&&CurrentText==value())return;}
        Hide();if(disposed||control.IsDisposed||!control.Enabled||!control.Visible)return;owner=control;text=value;delay.Start();
    }
    void ShowPending()
    {
        delay.Stop();if(disposed||owner is not {IsDisposed:false,Visible:true,Enabled:true} target||!Hovering(target,Pointer())){Hide();return;}
        string value=text?.Invoke()??"";if(value.Length==0){Hide();return;}
        var work=Screen.FromControl(target).WorkingArea;var size=AppToolTip.Measure(value);size=new(Math.Min(size.Width,work.Width),Math.Min(size.Height,work.Height));
        var image=new Bitmap(size.Width,size.Height);using(var g=Graphics.FromImage(image)){g.Clear(SystemColors.Info);g.DrawRectangle(Pens.Gray,0,0,size.Width-1,size.Height-1);TextRenderer.DrawText(g,value,PopupFonts.Font,new Rectangle(7,5,size.Width-14,size.Height-10),SystemColors.InfoText,TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);}
        var bounds=target.RectangleToScreen(target.ClientRectangle);int x=bounds.Right+12;if(x+size.Width>work.Right)x=bounds.Left-size.Width-12;
        surface.Present(image,new Region(new Rectangle(Point.Empty,size)),TooltipPlacement.Fit(new Point(x,bounds.Bottom+8),size,work),100);CurrentText=value;lifetime.Start();
    }
    internal void Hide(){delay.Stop();lifetime.Stop();surface.Hide();owner=null;text=null;CurrentText="";}
    public void Dispose(){if(disposed)return;Hide();disposed=true;foreach(var action in detach)action();detach.Clear();bindings.Clear();monitor.Stop();delay.Dispose();lifetime.Dispose();monitor.Dispose();surface.Dispose();}
}
