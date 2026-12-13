using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// A display surface is not a Form: showing an animation must not enter WinForms'
// active-form/menu lifecycle. Keep it DWM-backed so capture exclusion is supported.
internal sealed class PassiveOverlaySurface:NativeWindow,IDisposable
{
    [StructLayout(LayoutKind.Sequential)]struct PaintData
    {
        public IntPtr DC;public int Erase;public Rectangle Paint;public int Restore,Update;
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=32)]public byte[] Reserved;
    }
    [StructLayout(LayoutKind.Sequential)]struct NativeRect{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetLayeredWindowAttributes(IntPtr window,uint key,byte alpha,uint flags);
    [DllImport("user32.dll",SetLastError=true)]static extern int SetWindowRgn(IntPtr window,IntPtr region,bool redraw);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")]static extern IntPtr BeginPaint(IntPtr window,out PaintData paint);
    [DllImport("user32.dll")]static extern bool EndPaint(IntPtr window,ref PaintData paint);
    [DllImport("user32.dll")]static extern bool RedrawWindow(IntPtr window,IntPtr rect,IntPtr region,uint flags);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,uint msg,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out NativeRect rect);
    readonly int thread=Environment.CurrentManagedThreadId;Bitmap? image;Region? shape;Rectangle bounds;bool disposed;int lastAlpha=-1;uint? colorKey,lastColorKey;
    internal bool PreserveOrder;
    internal long ZOrderRequests{get;private set;}
    internal bool Visible=>Handle!=IntPtr.Zero&&IsWindowVisible(Handle);
    internal Rectangle Bounds=>bounds;
    internal Size ClientSize=>bounds.Size;
    internal Region? Shape=>shape;
    internal Bitmap? Image=>image;
    internal void EnsureHandle()
    {
        ObjectDisposedException.ThrowIf(disposed,this);if(Handle!=IntPtr.Zero)return;
        // WS_DISABLED also makes WindowFromPoint/menu hit-testing ignore this
        // HWND; HTTRANSPARENT alone only governs dispatched hit-test messages.
        CreateHandle(new CreateParams{Caption="FreedomSnapRec passive overlay",Style=unchecked((int)0x88000000),ExStyle=0x080800A0,X=0,Y=0,Width=32,Height=32});
        // Initialize the DWM redirection surface before applying affinity. A
        // layered HWND with no presentation mode yet can reject affinity.
        if(!SetLayeredWindowAttributes(Handle,0,255,2))throw new Win32Exception(Marshal.GetLastWin32Error());lastAlpha=255;
        if(!Native.SetWindowDisplayAffinity(Handle,0x11)){int error=Marshal.GetLastWin32Error();DestroyHandle();throw new Win32Exception(error);}
    }
    // Both arguments are owned by the surface after a successful presentation.
    internal void Present(Bitmap next,Region nextShape,Rectangle nextBounds,int opacity,Color? transparentColor=null)
        =>PresentWithAlpha(next,nextShape,nextBounds,OpacityToAlpha(opacity),transparentColor);
    internal void PresentWithAlpha(Bitmap next,Region nextShape,Rectangle nextBounds,int alpha,Color? transparentColor=null)
    {
        EnsureHandle();if(Environment.CurrentManagedThreadId!=thread)throw new InvalidOperationException("Overlay updated from another thread.");
        if(nextBounds.Width!=next.Width||nextBounds.Height!=next.Height)throw new ArgumentException("Overlay bitmap size differs from its bounds.");
        // Suppress background clearing/resize paints until the complete bitmap,
        // native-pixel region, position and alpha all describe the same frame.
        bool wasVisible=Visible;uint orderFlags=PreserveOrder&&wasVisible?4u:0u;if(orderFlags==0)ZOrderRequests++;
        bool stable=transparentColor is not null&&bounds==nextBounds&&colorKey is not null;
        if(!stable)SendMessage(Handle,0xB,IntPtr.Zero,IntPtr.Zero); // WM_SETREDRAW(FALSE)
        var oldImage=image;var oldShape=shape;image=next;shape=nextShape;
        try
        {
            if(!stable&&!SetWindowPos(Handle,new IntPtr(-1),nextBounds.X,nextBounds.Y,nextBounds.Width,nextBounds.Height,0x0010|0x0008|0x0200|orderFlags))throw new Win32Exception(Marshal.GetLastWin32Error());
            colorKey=transparentColor is Color key?(uint)(key.R|(key.G<<8)|(key.B<<16)):null;
            if(transparentColor is not null){if(!stable)SetWindowRgn(Handle,IntPtr.Zero,false);}
            else
            {
                using var measure=Graphics.FromImage(next);IntPtr region=nextShape.GetHrgn(measure);
                if(SetWindowRgn(Handle,region,false)==0){DeleteObject(region);throw new Win32Exception(Marshal.GetLastWin32Error());}
            }
            SetAlpha(alpha);bounds=nextBounds;
        }
        finally
        {
            if(!stable)SendMessage(Handle,0xB,(IntPtr)1,IntPtr.Zero);
            if(!ReferenceEquals(oldImage,next))oldImage?.Dispose();oldShape?.Dispose();
        }
        // SWP_NOACTIVATE and no managed Show/Hide activation notifications.
        if(!SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x0010|0x0001|0x0002|0x0040|0x0200|orderFlags))throw new Win32Exception(Marshal.GetLastWin32Error());
        RedrawWindow(Handle,IntPtr.Zero,IntPtr.Zero,0x0001|0x0100|0x0020); // INVALIDATE | UPDATENOW | NOERASE
    }
    internal void CompositeColorKeyedLayer(Rectangle screenshotBounds,byte[] pixels)
    {
        if(!Visible||image is null||lastColorKey is not uint key)return;
        Color transparent=Color.FromArgb((int)(key&255),(int)((key>>8)&255),(int)((key>>16)&255));
        ScreenshotService.CompositeOverlay(image,bounds,screenshotBounds,pixels,transparent,(byte)lastAlpha);
    }
    internal void MoveTo(Point location)
    {
        if(Handle==IntPtr.Zero||bounds.Location==location)return;
        if(!SetWindowPos(Handle,IntPtr.Zero,location.X,location.Y,0,0,0x0001|0x0004|0x0010|0x0200))throw new Win32Exception();bounds.Location=location;
    }
    internal void Raise(){if(Visible)SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x0010|0x0001|0x0002);}
    internal void Hide(){if(Handle!=IntPtr.Zero&&Visible)ShowWindow(Handle,0);}
    internal static int OpacityToAlpha(int opacity)=>Math.Clamp((opacity*255+50)/100,1,255);
    internal void SetOpacity(int opacity)=>SetAlpha(OpacityToAlpha(opacity));
    internal void SetAlpha(int alpha){if(alpha==lastAlpha&&lastColorKey==colorKey)return;if(!SetLayeredWindowAttributes(Handle,colorKey??0,(byte)alpha,colorKey is null?2u:3u))throw new Win32Exception(Marshal.GetLastWin32Error());lastAlpha=alpha;lastColorKey=colorKey;}
    internal void Show(){if(image is null||Handle==IntPtr.Zero)return;if(!SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x0010|0x0001|0x0002|0x0040|0x0200))throw new Win32Exception();RedrawWindow(Handle,IntPtr.Zero,IntPtr.Zero,0x0001|0x0100|0x0020);}
    internal Rectangle NativeBounds{get{if(Handle!=IntPtr.Zero&&GetWindowRect(Handle,out var r))return Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);return Rectangle.Empty;}}
    protected override void WndProc(ref Message message)
    {
        if(message.Msg==0x84){message.Result=(IntPtr)(-1);return;}
        if(message.Msg==0x21){message.Result=(IntPtr)3;return;}
        if(message.Msg==0x14){message.Result=(IntPtr)1;return;} // no black erase between frames
        if(message.Msg==0xF)
        {
            var dc=BeginPaint(Handle,out var paint);try{if(dc!=IntPtr.Zero&&image is not null){using var g=Graphics.FromHdc(dc);g.CompositingMode=CompositingMode.SourceCopy;g.DrawImageUnscaled(image,Point.Empty);}}finally{EndPaint(Handle,ref paint);}message.Result=IntPtr.Zero;return;
        }
        base.WndProc(ref message);
    }
    public void Dispose(){if(disposed)return;disposed=true;Hide();if(Handle!=IntPtr.Zero)DestroyHandle();image?.Dispose();shape?.Dispose();image=null;shape=null;}
}
