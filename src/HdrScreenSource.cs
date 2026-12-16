using System.Runtime.InteropServices;
namespace FreedomSnapRec;
// FP16 RGBA scRGB, with opaque alpha and no 8-bit intermediate.
internal sealed class HdrScreenSource:DirectRecordingSession.IFrameSource
{
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_open(int x,int y,int w,int h,int method,int cursor,int allowSdr,out IntPtr result);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_open_window(IntPtr window,int w,int h,int clientOnly,int allowSdr,out IntPtr result);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_read_state(IntPtr c,[Out]byte[] pixels,int length,out int embedded);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_capture_resume(IntPtr c,long timestamp,int discardCached);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_move(IntPtr c,int x,int y);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_cursor(IntPtr c,int enabled);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_info(IntPtr c,out int colorspace,out int format);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern void rr_hdr_close(IntPtr c);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_check(int x,int y,int w,int h);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_check_window(IntPtr window);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_stage();
    readonly int thread=Environment.CurrentManagedThreadId;IntPtr handle;
    static string CaptureApi(Settings s)=>s.CaptureTarget=="Window"?"WindowsGraphicsCapture":s.CaptureApi;
    internal static void CheckArea(Settings s)
    {
        var r=s.Area;
        int hr=s.CaptureTarget=="Window"?rr_hdr_check_window(new IntPtr(s.CaptureWindowHandle)):rr_hdr_check(r.X,r.Y,r.Width,r.Height);
        if(hr<0)throw new IOException(L.T("hdr.captureFailed",CaptureApi(s),hr),Marshal.GetExceptionForHR(hr));
    }
    internal HdrScreenSource(Settings s,bool diagnosticAllowSdr=false)
    {
        var r=s.Area;
        int allowSdr=diagnosticAllowSdr?1:0;
        int hr=s.CaptureTarget=="Window"
            ?rr_hdr_open_window(new IntPtr(s.CaptureWindowHandle),r.Width,r.Height,s.CaptureWindowClientOnly?1:0,allowSdr,out handle)
            :rr_hdr_open(r.X,r.Y,r.Width,r.Height,s.CaptureApi=="DesktopDuplication"?1:0,0,allowSdr,out handle);
        if(hr<0)
        {
            int stage=rr_stage();
            string message=s.CaptureTarget=="Window"&&stage==105&&hr==unchecked((int)0x80070057)
                ?L.T("capture.windowRejected",hr,stage)
                :L.T("hdr.captureFailed",CaptureApi(s),hr)+" (stage "+stage+")";
            throw new IOException(message,Marshal.GetExceptionForHR(hr));
        }
    }
    void Owner(){ObjectDisposedException.ThrowIf(handle==IntPtr.Zero,this);if(thread!=Environment.CurrentManagedThreadId)Marshal.ThrowExceptionForHR(unchecked((int)0x8001010E));}
    public bool HasEmbeddedCursor {get;private set;}
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern IntPtr rr_hdr_window_monitor(IntPtr handle);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_window_clipped(IntPtr capture);
    public bool WindowClipped {get{Owner();return rr_hdr_window_clipped(handle)!=0;}}
    internal IntPtr WindowMonitor {get{Owner();return rr_hdr_window_monitor(handle);}}
    public int Read(byte[] pixels)
    {
        Owner();
        int result=rr_hdr_read_state(handle,pixels,pixels.Length,out int embedded);
        if(result==1)HasEmbeddedCursor=embedded!=0;
        return result;
    }
    public void ResumeCapture(long timestamp,bool discardedRead){Owner();Marshal.ThrowExceptionForHR(rr_hdr_capture_resume(handle,timestamp,discardedRead?1:0));}
    public void MoveTo(Point p){Owner();Marshal.ThrowExceptionForHR(rr_hdr_move(handle,p.X,p.Y));}
    internal (int ColorSpace,int Format) Info(){Owner();Marshal.ThrowExceptionForHR(rr_hdr_info(handle,out int space,out int format));return(space,format);}
    public void Dispose(){if(handle==IntPtr.Zero)return;Owner();rr_hdr_close(handle);handle=IntPtr.Zero;}
}
