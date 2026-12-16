using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FreedomSnapRec;
internal sealed record CaptureWindow(IntPtr Handle,string Title,string Process,int ProcessId,Rectangle Bounds);
// E_INVALIDARG from CreateForWindow is distinct from access denial,
// a lost device, a read timeout or failure to create the frame pool.
internal sealed class WindowCaptureRejectedException(int hr,int stage)
    : InvalidOperationException(L.T("capture.windowRejected",hr,stage))
{
    internal static bool IsRejected(int hr,int stage)=>hr==unchecked((int)0x80070057)&&stage==8;
}

internal static class WindowCapture
{
    [DllImport("user32.dll")]internal static extern IntPtr GetForegroundWindow();
    internal static int ProcessId(IntPtr window){GetWindowThreadProcessId(window,out uint id);return (int)id;}
    [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr handle,out Rect rect);
    [DllImport("user32.dll",SetLastError=true)]static extern int MapWindowPoints(IntPtr from,IntPtr to,ref Rect corners,uint count);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern unsafe int GetClassName(IntPtr handle,char* name,int capacity);
    static unsafe bool IsExplorerWindow(IntPtr handle)
    {
        char* name=stackalloc char[32];
        int count=GetClassName(handle,name,32);
        var value=new ReadOnlySpan<char>(name,count);
        return value.SequenceEqual("CabinetWClass")||value.SequenceEqual("ExploreWClass");
    }
    [StructLayout(LayoutKind.Sequential)]struct TitleBarInfo{public int Size;public Rect Bounds;[MarshalAs(UnmanagedType.ByValArray,SizeConst=6)]public uint[] State;}
    [DllImport("user32.dll")]static extern bool GetTitleBarInfo(IntPtr handle,ref TitleBarInfo info);
    internal static bool TryClientBounds(IntPtr handle,out Rectangle bounds)
    {
        bounds=Rectangle.Empty;if(!TryBounds(handle,out _)||!GetClientRect(handle,out var rect))return false;
        // Map the rectangle as two points. The client origin can be its physical right edge.
        if(MapWindowPoints(handle,IntPtr.Zero,ref rect,2)==0&&Marshal.GetLastPInvokeError()!=0)return false;
        bounds=Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom);
        // Explorer extends its client into the caption. Use the reported caption
        // bounds, not a fixed pixel height; ordinary windows keep their client rect.
        if(IsExplorerWindow(handle))
        {
            var title=new TitleBarInfo{Size=Marshal.SizeOf<TitleBarInfo>(),State=new uint[6]};
            if(GetTitleBarInfo(handle,ref title)&&(title.State[0]&0x8000)==0&&title.Bounds.Bottom>title.Bounds.Top&&title.Bounds.Right>bounds.Left&&title.Bounds.Left<bounds.Right&&title.Bounds.Bottom>bounds.Top&&title.Bounds.Bottom<bounds.Bottom)
                bounds=Rectangle.FromLTRB(bounds.Left,title.Bounds.Bottom,bounds.Right,bounds.Bottom);
        }
        return bounds.Width>0&&bounds.Height>0;
    }
    delegate bool EnumCallback(IntPtr handle,IntPtr data);
    [DllImport("user32.dll",SetLastError=true)]static extern bool EnumWindows(EnumCallback callback,IntPtr data);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")]internal static extern bool IsWindow(IntPtr handle);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr SendMessageTimeout(IntPtr handle,uint message,IntPtr wParam,StringBuilder text,uint flags,uint timeout,out IntPtr result);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr handle,out uint processId);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr handle,out Rect rect);
    [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr handle,int attribute,out Rect rect,int size);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]static extern int DwmGetWindowAttributeInt(IntPtr handle,int attribute,out int value,int size);
    [StructLayout(LayoutKind.Sequential)]struct Rect{public int Left,Top,Right,Bottom;}
    internal static bool OwnedBy(IntPtr handle,int processId){GetWindowThreadProcessId(handle,out var pid);return IsWindow(handle)&&pid==processId;}
    internal static bool TryBounds(IntPtr handle,out Rectangle bounds)
    {
        bounds=Rectangle.Empty;
        if(!IsWindow(handle)||!IsWindowVisible(handle)||IsIconic(handle))return false;
        if(DwmGetWindowAttributeInt(handle,14,out int cloaked,4)==0&&cloaked!=0)return false;
        if(DwmGetWindowAttribute(handle,9,out var rect,16)!=0&&!GetWindowRect(handle,out rect))return false;
        if(rect.Right-rect.Left<16||rect.Bottom-rect.Top<16)return false;
        bounds=Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom);return true;
    }
    internal static CaptureWindow? Describe(IntPtr handle)=>Describe(handle,readTitle:true);
    internal static CaptureWindow? Describe(IntPtr handle,bool readTitle)
    {
        if(!TryBounds(handle,out var bounds))return null;
        int pid=ProcessId(handle);if(pid==0||pid==Environment.ProcessId)return null;
        string process="";try{using var p=Process.GetProcessById(pid);process=p.ProcessName;}catch(ArgumentException){return null;}catch(InvalidOperationException){return null;}
        if(!readTitle)return new CaptureWindow(handle,process,process,pid,bounds);
        var text=new StringBuilder(1024);
        // A rendering thread can spend more than 75 ms presenting/waiting. A title timeout
        // must not exclude a valid foreground DX target; use its process name instead.
        SendMessageTimeout(handle,0x000D,new IntPtr(text.Capacity),text,2|0x20,250,out _);
        return new CaptureWindow(handle,text.Length>0?text.ToString().ReplaceLineEndings(" "):process,process,pid,bounds);
    }
    internal static List<CaptureWindow> Enumerate(bool includeOwnProcess=false,bool includeUnresponsive=false)
        =>EnumerateCore(includeOwnProcess,includeUnresponsive,reportFailure:false);
    internal static List<CaptureWindow> EnumerateGameMenu()
        =>EnumerateCore(false,true,reportFailure:true);
    static List<CaptureWindow> EnumerateCore(bool includeOwnProcess,bool includeUnresponsive,bool reportFailure)
    {
        var result=new List<CaptureWindow>();
        bool success=EnumWindows((handle,data)=>
        {
            try
            {
                if(!TryBounds(handle,out var bounds))return true;
                GetWindowThreadProcessId(handle,out var pid);if(!includeOwnProcess&&pid==Environment.ProcessId)return true;
                var text=new StringBuilder(1024);bool titled=SendMessageTimeout(handle,0x000D,new IntPtr(text.Capacity),text,2|0x20,75,out _)!=IntPtr.Zero&&text.Length>0;if(!titled&&!includeUnresponsive)return true;
                string process="";try{using var p=Process.GetProcessById((int)pid);process=p.ProcessName;}catch{}
                result.Add(new CaptureWindow(handle,titled?text.ToString().ReplaceLineEndings(" "):process,process,(int)pid,bounds));
            }catch{}
            return true;
        },IntPtr.Zero);
        if(!success&&reportFailure)throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
        return result;
    }
    internal static bool TryTargetBounds(IntPtr handle,bool clientOnly,out Rectangle bounds)
        =>clientOnly?TryClientBounds(handle,out bounds):TryBounds(handle,out bounds);
    internal static bool TrySelectedBounds(Settings target,out Rectangle bounds)
    {
        var handle=new IntPtr(target.CaptureWindowHandle);
        return TryTargetBounds(handle,target.CaptureWindowClientOnly,out bounds)
            &&bounds.Width>=16&&bounds.Height>=16&&OwnedBy(handle,target.CaptureWindowProcessId);
    }
    internal static Rectangle RecordingBounds(Rectangle bounds)
    {
        bounds.Width-=bounds.Width%2;bounds.Height-=bounds.Height%2;
        return bounds;
    }
    internal static Rectangle Prepare(Settings settings)
    {
        if(settings.CaptureWindowHandle==0)
        {
            var matches=Enumerate().Where(w=>w.Title==settings.CaptureWindowTitle&&w.Process==settings.CaptureWindowProcess).ToArray();
            if(matches.Length!=1)throw new InvalidOperationException(L.T("target.windowUnavailable"));
            settings.CaptureWindowHandle=matches[0].Handle.ToInt64();settings.CaptureWindowProcessId=matches[0].ProcessId;
        }
        var handle=new IntPtr(settings.CaptureWindowHandle);GetWindowThreadProcessId(handle,out var pid);
        if(pid!=settings.CaptureWindowProcessId||!TryTargetBounds(handle,settings.CaptureWindowClientOnly,out var bounds)||bounds.Width<16||bounds.Height<16)throw new InvalidOperationException(L.T("target.windowUnavailable"));
        return RecordingBounds(bounds);
    }
}

internal sealed class WindowHighlight : Form
{
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr handle,int command);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr handle);
    internal Rectangle HighlightedBounds=Rectangle.Empty;
    internal bool IsShowing=>IsHandleCreated&&IsWindowVisible(Handle);
    public WindowHighlight(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;Enabled=false;SetStyle(ControlStyles.Selectable,false);BackColor=Color.DeepSkyBlue;AutoScaleMode=AutoScaleMode.None;}
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x20|0x80;return p;}}
    internal void Prepare(){_ = Handle;Native.SetWindowDisplayAffinity(Handle,0x11);}
    internal void ShowBounds(Rectangle bounds)
    {
        HighlightedBounds=bounds;Bounds=Rectangle.Inflate(bounds,3,3);
        var outline=new Region(new Rectangle(Point.Empty,Size));outline.Exclude(new Rectangle(3,3,bounds.Width,bounds.Height));var previous=Region;Region=outline;previous?.Dispose();
        // Bypass Form.Show's activation bookkeeping while a native menu is active.
        Native.SetWindowDisplayAffinity(Handle,0x11);ShowWindow(Handle,4); // SW_SHOWNOACTIVATE
    }
    internal void Clear(){if(IsHandleCreated)ShowWindow(Handle,0);HighlightedBounds=Rectangle.Empty;}
}
