using System.Diagnostics;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;

internal readonly record struct ScreenshotWindowPadding(Rectangle Client,Rectangle? Render);
internal sealed record ScreenshotRequest(Rectangle Area,IntPtr Window,string CaptureApi,bool Cursor,string Folder,string Format,int Quality,int Subsampling,int WindowProcessId=0,string Prefix=OutputNames.DefaultScreenshotPrefix,string DateFormat=OutputNames.DefaultDateFormat,int NumberDigits=3,string ProcessingMode="Normal",bool SequenceOnCollisionOnly=false,bool AutoCropBackground=false,int AutoCropColorTolerance=12,int AutoCropMinimumPercent=50,bool WindowClientOnly=false,bool UseJpegli=true,int Dct=0,int Smoothing=0,bool TrimActiveWindowPadding=false,string NumberSeparator=OutputNames.DefaultSeparator,FileNumberSequence? NumberSequence=null)
{
    internal WindowShotCoverage? Coverage{get;init;}
    internal ScreenshotWindowPadding? WindowPadding{get;init;}
    // Client rectangle relative to the outer window. Moving both together is harmless.
    internal Rectangle? ClientCrop{get;init;}
}
internal static partial class ScreenshotService
{
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_open(int x,int y,int w,int h,int method,int cursor,out IntPtr capture);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_open_window(IntPtr window,int x,int y,int w,int h,int cursor,out IntPtr capture);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_open_window_client(IntPtr window,int x,int y,int w,int h,int cursor,out IntPtr capture);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_open_window_client_shot(IntPtr window,int x,int y,int w,int h,int cursor,out IntPtr capture);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_read_screenshot(IntPtr capture,[Out]byte[] pixels,int length);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_snapshot_screen(int x,int y,int w,int h,int cursor,[Out]byte[] pixels,int length);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_snapshot_window(IntPtr window,int w,int h,int cursor,[Out]byte[] pixels,int length);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern void rr_close(IntPtr capture);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_stage();
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode)]static extern int rr_save_image(string path,byte[] pixels,int width,int height,int length,int jpeg,int quality,int sampling);
    internal static ScreenshotRequest Prepare(Settings s,Rectangle rectangle,string folder,bool cursor,string api)
    {
        if(s.CaptureTarget=="Audio")throw new InvalidOperationException(L.T("screenshot.audioOnly"));
        IntPtr window=IntPtr.Zero;Rectangle bounds=rectangle;
        if(s.CaptureTarget=="Window")
        {
            WindowCapture.Prepare(s);window=new IntPtr(s.CaptureWindowHandle);
            if(!WindowCapture.TryTargetBounds(window,s.CaptureWindowClientOnly,out bounds))throw new InvalidOperationException(L.T("target.windowUnavailable"));
        }
        else if(s.CaptureTarget=="Display")bounds=(Screen.AllScreens.FirstOrDefault(x=>x.DeviceName==s.CaptureDisplay)??throw new InvalidOperationException(L.T("ui.079"))).Bounds;
        if(window==IntPtr.Zero&&!Screen.AllScreens.Any(x=>x.Bounds.Contains(bounds)))throw new InvalidOperationException(L.T("ui.127"));
        var request=new ScreenshotRequest(bounds,window,window!=IntPtr.Zero?"WindowsGraphicsCapture":api,cursor,Path.GetFullPath(folder),s.ScreenshotFormat,s.ScreenshotQuality,s.ScreenshotSubsampling,window!=IntPtr.Zero?s.CaptureWindowProcessId:0,s.ScreenshotPrefix,s.ScreenshotDateFormat,s.ScreenshotNumberDigits,s.ScreenshotProcessingMode,s.SequenceOnCollisionOnly,WindowClientOnly:window!=IntPtr.Zero&&s.CaptureWindowClientOnly,UseJpegli:s.ScreenshotJpegli,Dct:s.ScreenshotDct,Smoothing:s.ScreenshotSmoothing,TrimActiveWindowPadding:s.RecordingTargetPolicy is "ActiveWindow" or "ActiveWindowClient",NumberSeparator:s.ScreenshotNumberSeparator,NumberSequence:s.UseIncreasingFileNumber?s.FileNumbers:null);
        if(request.WindowClientOnly)
        {
            if(!WindowCapture.TryBounds(window,out var whole))throw new InvalidOperationException(L.T("target.windowUnavailable"));
            request=request with{ClientCrop=RelativeClient(whole,bounds)};
        }
        return SnapshotWindowPadding(request);
    }
    internal static string Capture(ScreenshotRequest request,Func<ScreenshotRequest,byte[]>? source=null)
    {
        var pixels=source is null?ReadFrame(request):source(request);
        return Save(request,pixels);
    }
    internal static byte[] ReadFrame(ScreenshotRequest r)
    {
        if(r.ProcessingMode!="Speed")return ReadFrameNormal(r);
        using var worker=new ScreenshotCaptureWorker();return worker.ReadAsync(r).GetAwaiter().GetResult();
    }
    internal static byte[] CaptureBuffer(ScreenshotRequest r,byte[]? previous)
    {
        int length=checked(r.Area.Width*r.Area.Height*4);
        if(previous is null||previous.Length!=length)return new byte[length];
        Array.Clear(previous);
        return previous;
    }
    internal static Rectangle RelativeClient(Rectangle whole,Rectangle client)
        =>new(client.X-whole.X,client.Y-whole.Y,client.Width,client.Height);

    internal static void CheckScreenshotWindow(ScreenshotRequest r)
    {
        if(r.Window==IntPtr.Zero)return;
        for(int sample=0;sample<2;sample++)
        {
            if((r.WindowProcessId!=0&&!WindowCapture.OwnedBy(r.Window,r.WindowProcessId))||
               !WindowCapture.TryTargetBounds(r.Window,r.WindowClientOnly,out var current))
                throw new OperationCanceledException(L.T("target.windowUnavailable"));
            if(current.Size!=r.Area.Size)break;
            // The saved rectangle still uses the position from the request.
            // A reusable WGC session may have opened at a different position.
            r.Coverage?.Observe(r.Area,current);
            if(r.ClientCrop is not {} crop)return;
            var whole=current;
            var client=current;
            bool available=r.WindowClientOnly?WindowCapture.TryBounds(r.Window,out whole):WindowCapture.TryClientBounds(r.Window,out client);
            if(!available||client.Size!=crop.Size)break;
            if(RelativeClient(whole,client)==crop)return;
            // Moving windows can straddle two position samples from DWM and USER32.
            // Recheck only an offset mismatch. A changed size always cancels the job.
            if(sample==0)NativeBackend.DwmFlush();
        }
        throw new OperationCanceledException(L.T("screenshot.windowChanged"));
    }
    internal static byte[] ReadFrameNormal(ScreenshotRequest r,byte[]? buffer=null,NativeBackend? backend=null)
    {
        var a=r.Area;
        if(r.Window!=IntPtr.Zero)
        {
            backend??=new NativeBackend();
            var direct=backend.WindowSnapshot(r,ref buffer);
            if(direct!=null)return direct;
            // Keep the same HWND for the WGC fallback. Never substitute the foreground or desktop.
        }
        IntPtr capture;
        try{capture=OpenScreenshot(r,backend);}
        catch(WindowCaptureRejectedException) when(backend!=null){return backend.PrintClient(r,buffer);}
        int hr;
        try
        {
            var pixels=CaptureBuffer(r,buffer);var clock=Stopwatch.StartNew();
            bool desktop=r.Window==IntPtr.Zero&&r.CaptureApi=="DesktopDuplication";
            while(clock.ElapsedMilliseconds<(desktop?1000:5000))
            {
                hr=rr_read_screenshot(capture,pixels,pixels.Length);
                if(r.Window!=IntPtr.Zero)CheckScreenshotWindow(r);
                if(hr>0)return pixels;if(hr<0)throw new IOException(L.T("capture.readError",hr));Thread.Sleep(15);
            }
            // A static desktop may not produce a new DXGI presentation. Copy the
            // current screen after the timeout, without changing video capture.
            if(desktop)
            {
                Array.Clear(pixels);
                hr=rr_snapshot_screen(a.X,a.Y,a.Width,a.Height,r.Cursor?1:0,pixels,pixels.Length);
                if(hr<0)throw new IOException(L.T("capture.readError",hr));return pixels;
            }
            throw new TimeoutException(L.T("screenshot.timeout"));
        }
        finally{if(capture!=IntPtr.Zero)rr_close(capture);}
    }
    static IntPtr OpenScreenshot(ScreenshotRequest r,NativeBackend? backend)
    {
        var a=r.Area;
        IntPtr capture;
        bool itemFirst=backend?.TakeItemFirstHint(r)==true;
        int hr=r.Window==IntPtr.Zero?rr_open(a.X,a.Y,a.Width,a.Height,r.CaptureApi=="DesktopDuplication"?1:0,r.Cursor?1:0,out capture)
            :itemFirst?rr_open_window_client_shot(r.Window,a.X,a.Y,a.Width,a.Height,r.Cursor?1:0,out capture)
            :r.WindowClientOnly?rr_open_window_client(r.Window,a.X,a.Y,a.Width,a.Height,r.Cursor?1:0,out capture)
            :rr_open_window(r.Window,a.X,a.Y,a.Width,a.Height,r.Cursor?1:0,out capture);
        if(hr>=0)return capture;
        int stage=rr_stage();
        // A whole-window job already tried PrintWindow before opening WGC.
        if(r.Window!=IntPtr.Zero&&r.WindowClientOnly&&WindowCaptureRejectedException.IsRejected(hr,stage))
            throw new WindowCaptureRejectedException(hr,stage);
        throw new InvalidOperationException(L.T("capture.initializeError",r.CaptureApi,hr,stage));
    }
    internal static byte[] SnapshotDesktop(Rectangle a,bool cursor=false)
    {
        var pixels=new byte[checked(a.Width*a.Height*4)];int hr=rr_snapshot_screen(a.X,a.Y,a.Width,a.Height,cursor?1:0,pixels,pixels.Length);
        if(hr<0)throw new IOException(L.T("capture.readError",hr));return pixels;
    }
    // Keep the actual window excluded so concurrent video capture cannot see it.
    internal static void CompositeWindow(Form window,Rectangle screenshotBounds,byte[] pixels)
    {
        if(!window.Visible||!window.IsHandleCreated)return;
        var windowBounds=window.RectangleToScreen(window.ClientRectangle);
        var overlap=Rectangle.Intersect(windowBounds,screenshotBounds);
        if(overlap.Width<=0||overlap.Height<=0)return;

        using var image=new Bitmap(windowBounds.Width,windowBounds.Height,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        window.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
        CompositeOverlay(image,windowBounds,screenshotBounds,pixels,window.TransparencyKey);
    }

    internal static void CompositeOverlay(Bitmap image,Rectangle windowBounds,Rectangle screenshotBounds,byte[] pixels,Color transparencyKey,byte opacity=255)
    {
        var overlap=Rectangle.Intersect(windowBounds,screenshotBounds);
        if(overlap.Width<=0||overlap.Height<=0)return;

        overlap.Offset(-windowBounds.X,-windowBounds.Y);
        var data=image.LockBits(overlap,System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        try
        {
            var row=new int[overlap.Width];
            var destination=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,int>(pixels.AsSpan());
            int x=overlap.X+windowBounds.X-screenshotBounds.X;
            int y=overlap.Y+windowBounds.Y-screenshotBounds.Y;
            int transparent=transparencyKey.IsEmpty?-1:transparencyKey.ToArgb()&0x00ffffff;
            for(int line=0;line<overlap.Height;line++)
            {
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0+line*data.Stride,row,0,row.Length);
                var output=destination.Slice((y+line)*screenshotBounds.Width+x,row.Length);
                for(int column=0;column<row.Length;column++)
                {
                    int rgb=row[column]&0x00ffffff;
                    if(rgb==transparent)continue;
                    if(opacity<255)
                    {
                        int background=output[column];
                        for(int shift=0;shift<24;shift+=8)
                        {
                            int channel=(((rgb>>shift)&255)*opacity+((background>>shift)&255)*(255-opacity)+127)/255;
                            rgb=(rgb&~(255<<shift))|(channel<<shift);
                        }
                    }
                    output[column]=rgb|unchecked((int)0xff000000);
                }
            }
        }
        finally{image.UnlockBits(data);}
    }
    internal static byte[] Crop(byte[] pixels,Size size,Rectangle crop)
    {
        if(!new Rectangle(Point.Empty,size).Contains(crop)||crop.Width<=0||crop.Height<=0)throw new ArgumentOutOfRangeException(nameof(crop));
        var output=new byte[checked(crop.Width*crop.Height*4)];for(int y=0;y<crop.Height;y++)Buffer.BlockCopy(pixels,((crop.Y+y)*size.Width+crop.X)*4,output,y*crop.Width*4,crop.Width*4);return output;
    }
    internal static ScreenshotRequest SnapshotWindowPadding(ScreenshotRequest request)
    {
        if(!request.TrimActiveWindowPadding||request.WindowProcessId<=0||!WindowCapture.OwnedBy(request.Window,request.WindowProcessId)||
            !WindowCapture.TryClientBounds(request.Window,out var client)||!request.Area.Contains(client))
            return request;
        var render=GameConnectionDiagnostics.ReadDirectDrawRegion(request.WindowProcessId,request.Window,client);
        bool canTrimRender=render is {} region&&DirectXScreenshot.CanTrimWindowPadding(request.Area,region);
        bool canTrimClient=client.Location==request.Area.Location&&DirectXScreenshot.CanTrimWindowPadding(request.Area,client);
        return canTrimRender||canTrimClient?request with
        {
            WindowPadding=new(client,render),
            ClientCrop=request.WindowClientOnly?request.ClientCrop:RelativeClient(request.Area,client)
        }:request;
    }
    internal static string Save(ScreenshotRequest r,byte[] pixels,DateTime? timestamp=null)
    {
        if(r.Format is not ("PNG" or "JPG")||r.Quality is <1 or >100||r.Subsampling is not (444 or 422 or 420))throw new ArgumentException(L.T("screenshot.invalid"));
        var a=r.Area;int length=checked(a.Width*a.Height*4);if(a.Width<=0||a.Height<=0||pixels.Length!=length)throw new ArgumentException(L.T("screenshot.invalid"));
        if(r.WindowPadding is {} padding)
        {
            var image=DirectXScreenshot.TrimCapturePadding(new(a,pixels,false),padding.Client,padding.Render);
            a=image.Bounds;pixels=image.Pixels;
        }
        if(r.AutoCropBackground)
        {
            var crop=ScreenshotBackgroundCrop.FindBounds(pixels,a.Size,r.AutoCropColorTolerance,r.AutoCropMinimumPercent);
            if(crop!=new Rectangle(Point.Empty,a.Size)){pixels=Crop(pixels,a.Size,crop);a=new Rectangle(a.Location,crop.Size);}
        }
        r.Coverage?.CheckSavedArea(a);
        using var name=OutputNames.Reserve(r.Folder,r.Prefix,r.DateFormat,r.NumberDigits,r.Format=="JPG"?".jpg":".png",timestamp,onlyOnCollision:r.SequenceOnCollisionOnly,separator:r.NumberSeparator,sequence:r.NumberSequence);
        using var staged=new StagedRecordingOutput(name);
        int hr=r.Format=="JPG"?JpegOptions.Save(staged.Path,pixels,a.Size,r):rr_save_image(staged.Path,pixels,a.Width,a.Height,pixels.Length,0,r.Quality,r.Subsampling);
        if(hr<0)throw new IOException(L.T("screenshot.encodeError",hr));
        return staged.Commit();
    }
}
