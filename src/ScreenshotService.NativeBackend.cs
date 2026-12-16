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
            internal Session(IntPtr handle)=>this.handle=handle;
            public int Read(ScreenshotRequest request,byte[] pixels,int waitMs,long after)
            {
                int status=rr_read_screenshot_fast(handle,pixels,pixels.Length,waitMs,after);
                if(request.Window!=IntPtr.Zero)CheckScreenshotWindow(request);
                return status;
            }
            public void Dispose(){if(handle!=IntPtr.Zero){rr_close(handle);handle=IntPtr.Zero;}}
        }
        [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int rr_snapshot_window_crop(IntPtr window,int w,int h,int cursor,[Out]byte[] pixels,int length,
            int left,int top,int width,int height);
        [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int rr_snapshot_window_client(IntPtr window,int w,int h,int cursor,[Out]byte[] pixels,int length,
            int pid,int left,int top);
        static int Snapshot(ScreenshotRequest r,byte[] pixels)
        {
            // A mandatory client crop excludes chrome. Optional padding removal
            // is content-dependent, so a full-window request still tests all RGB.
            int w=r.Area.Width,h=r.Area.Height,cursor=r.Cursor?1:0;
            if(r.WindowClientOnly)
            {
                var offset=r.ClientCrop!.Value.Location;
                return rr_snapshot_window_client(r.Window,w,h,cursor,pixels,pixels.Length,r.WindowProcessId,offset.X,offset.Y);
            }
            return r.ClientCrop is {} crop && r.WindowPadding is null
                ?rr_snapshot_window_crop(r.Window,w,h,cursor,pixels,pixels.Length,crop.X,crop.Y,crop.Width,crop.Height)
                :rr_snapshot_window(r.Window,w,h,cursor,pixels,pixels.Length);
        }
        [DllImport("dwmapi.dll")]internal static extern int DwmFlush();
        IntPtr lastWindow;
        int lastProcess;
        Size lastSize;

        // Worker-local and single-use. A successful WGC open supersedes the
        // previous PrintWindow result. Keep no reference to the request or image.
        (IntPtr Window,int Pid,long Tick) printedClient;
        internal bool TakeItemFirstHint(ScreenshotRequest r)
        {
            var last=printedClient;
            printedClient=default;
            return r.WindowClientOnly&&last.Window!=IntPtr.Zero&&last.Window==r.Window&&
                last.Pid==r.WindowProcessId&&Environment.TickCount64-last.Tick<=3000;
        }

        public byte[] Normal(ScreenshotRequest r,byte[]? buffer=null)=>ReadFrameNormal(r,buffer,this);
        public byte[]? WindowSnapshot(ScreenshotRequest r,ref byte[]? buffer)
        {
            if(r.Window==IntPtr.Zero)return null;
            CheckScreenshotWindow(r);
            return r.WindowClientOnly?null:Print(r,ref buffer);
        }

        // Only screenshot callers that have already observed a WGC window-item
        // rejection may request this. A new job always starts with WGC again.
        internal byte[] PrintClient(ScreenshotRequest r,byte[]? buffer)
        {
            if(!r.WindowClientOnly||r.Window==IntPtr.Zero||r.WindowProcessId<=0||
               r.ClientCrop is not {} crop||crop.Size!=r.Area.Size||crop.X<0||crop.Y<0)
                throw new OperationCanceledException(L.T("target.windowUnavailable"));
            CheckScreenshotWindow(r);
            var pixels=Print(r,ref buffer)??throw new ExternalException(L.T("screenshot.printFailed"));
            printedClient=(r.Window,r.WindowProcessId,Environment.TickCount64);
            if(r.Coverage is {} coverage)coverage.UsedPrintWindowFallback=true;
            return pixels;
        }

        byte[]? Print(ScreenshotRequest r,ref byte[]? buffer)
        {
            // A re-shown HWND can print black until DWM composes it. After a
            // resize the first composition may still contain the previous image.
            bool resized=r.Window==lastWindow&&r.WindowProcessId==lastProcess&&r.Area.Size!=lastSize;
            if(DwmFlush()>=0&&resized)DwmFlush();
            CheckScreenshotWindow(r);
            lastWindow=r.Window;lastProcess=r.WindowProcessId;lastSize=r.Area.Size;
            buffer=CaptureBuffer(r,buffer);
            int status=Snapshot(r,buffer);
            CheckScreenshotWindow(r);
            // S_FALSE means the requested RGB region was black before cursor
            // composition. Recheck once, but never reject a genuine black image.
            const int blackFrame=1;
            if(status==blackFrame && DwmFlush()>=0)
            {
                CheckScreenshotWindow(r);
                status=Snapshot(r,buffer);
                CheckScreenshotWindow(r);
            }
            return status is 0 or blackFrame?buffer:null;
        }
        public byte[] ScreenSnapshot(ScreenshotRequest r,byte[]? buffer=null)
        {
            var bytes=CaptureBuffer(r,buffer);int hr=rr_snapshot_screen(r.Area.X,r.Area.Y,r.Area.Width,r.Area.Height,r.Cursor?1:0,bytes,bytes.Length);
            if(hr<0)throw new IOException(L.T("capture.readError",hr));return bytes;
        }
        public ScreenshotCaptureWorker.ISession Open(ScreenshotRequest r)
        {
            return new Session(OpenScreenshot(r,this));
        }
    }
}
