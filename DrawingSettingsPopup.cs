using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal sealed class DrawingSettingsPopup:ToolStripDropDown
{
    const int BottomClearance=60;
    [StructLayout(LayoutKind.Sequential)]struct NativeRect{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]struct MonitorInfo{public int Size;public NativeRect Monitor,Work;public uint Flags;}
    [StructLayout(LayoutKind.Sequential)]struct WindowPos{public IntPtr Window,After;public int X,Y,Width,Height;public uint Flags;}
    [DllImport("user32.dll")]static extern IntPtr MonitorFromPoint(Point point,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
    readonly System.Windows.Forms.Timer placementTimer=new(){Interval=200};
    Point placementAnchor;Action? reflow;
    internal static Rectangle WorkingArea(Point anchor)
    {
        var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};return GetMonitorInfo(MonitorFromPoint(anchor,2),ref info)?Rectangle.FromLTRB(info.Work.Left,info.Work.Top,info.Work.Right,info.Work.Bottom):Screen.FromPoint(anchor).WorkingArea;
    }
    internal static Rectangle SafeBounds(Rectangle work)=>new(work.X,work.Y,work.Width,Math.Max(1,work.Height-Math.Min(BottomClearance,Math.Max(0,work.Height-120))));
    internal void ConfigurePlacement(Point anchor,Action update)
    {
        placementAnchor=anchor;reflow=update;
        placementTimer.Tick+=(_,_)=>{if(Visible)reflow?.Invoke();};
    }
    protected override void OnOpened(EventArgs e){base.OnOpened(e);reflow?.Invoke();placementTimer.Start();}
    protected override void OnClosed(ToolStripDropDownClosedEventArgs e){placementTimer.Stop();base.OnClosed(e);}
    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if(message.Msg!=0x46||message.LParam==IntPtr.Zero||reflow is null)return;
        // Enforce the final native placement as well: ToolStrip/Windows can move a
        // popup after Opened or Layout, bypassing a previous managed Location fix.
        var pos=Marshal.PtrToStructure<WindowPos>(message.LParam);var safe=SafeBounds(WorkingArea(placementAnchor));
        int width=Math.Min((pos.Flags&1)!=0?Width:pos.Width,safe.Width),height=Math.Min((pos.Flags&1)!=0?Height:pos.Height,safe.Height);
        int x=Math.Clamp((pos.Flags&2)!=0?Left:pos.X,safe.Left,Math.Max(safe.Left,safe.Right-width)),y=Math.Clamp((pos.Flags&2)!=0?Top:pos.Y,safe.Top,Math.Max(safe.Top,safe.Bottom-height));
        if(width!=((pos.Flags&1)!=0?Width:pos.Width)||height!=((pos.Flags&1)!=0?Height:pos.Height)){pos.Width=width;pos.Height=height;pos.Flags&=~1u;}
        if(x!=((pos.Flags&2)!=0?Left:pos.X)||y!=((pos.Flags&2)!=0?Top:pos.Y)){pos.X=x;pos.Y=y;pos.Flags&=~2u;}
        Marshal.StructureToPtr(pos,message.LParam,false);
    }
    internal Func<Keys,bool>? LocalCommand;
    protected override bool ProcessCmdKey(ref Message message,Keys key){if(LocalCommand?.Invoke(key)==true)return true;if(key==Keys.Escape){Close();return true;}return base.ProcessCmdKey(ref message,key);}
    protected override void Dispose(bool disposing){if(disposing)placementTimer.Dispose();base.Dispose(disposing);}
}
