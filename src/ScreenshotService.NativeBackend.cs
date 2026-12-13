using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal static partial class ScreenshotService
{
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_read_screenshot_fast(IntPtr capture,[Out]byte[] pixels,int length,int waitMs,long after);
    internal sealed class NativeBackend : ScreenshotCaptureWorker.IBackend
    {
        sealed class Session : ScreenshotCaptureWorker.ISession
        {
            IntPtr handle;
            internal Session(IntPtr handle){this.handle=handle;}
            public int Read(byte[] pixels,int waitMs,long after)=>rr_read_screenshot_fast(handle,pixels,pixels.Length,waitMs,after);
            public void Dispose(){if(handle!=IntPtr.Zero){rr_close(handle);handle=IntPtr.Zero;}}
        }
        public byte[] Normal(ScreenshotRequest r)=>ReadFrameNormal(r);
        public byte[]? WindowSnapshot(ScreenshotRequest r)
        {
            if(r.Window==IntPtr.Zero)return null;
            if((r.WindowProcessId!=0&&!WindowCapture.OwnedBy(r.Window,r.WindowProcessId))||!WindowCapture.TryBounds(r.Window,out _))throw new InvalidOperationException(L.T("target.windowUnavailable"));
            if(r.WindowClientOnly)return null;
            var bytes=new byte[checked(r.Area.Width*r.Area.Height*4)];
            return rr_snapshot_window(r.Window,r.Area.Width,r.Area.Height,r.Cursor?1:0,bytes,bytes.Length)==0?bytes:null;
        }
        public byte[] ScreenSnapshot(ScreenshotRequest r)
        {
            var bytes=new byte[checked(r.Area.Width*r.Area.Height*4)];int hr=rr_snapshot_screen(r.Area.X,r.Area.Y,r.Area.Width,r.Area.Height,r.Cursor?1:0,bytes,bytes.Length);
            if(hr<0)throw new IOException(L.T("capture.readError",hr));return bytes;
        }
        public ScreenshotCaptureWorker.ISession Open(ScreenshotRequest r)
        {
            int hr=OpenScreenshot(r,out var handle);
            if(hr<0)throw new InvalidOperationException(L.T("capture.initializeError",r.CaptureApi,hr,rr_stage()));return new Session(handle);
        }
    }
}
