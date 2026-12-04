using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal interface IWebcamRecording:IDisposable
{
    event Action<Exception>? Failed;
    void Begin(Func<TimeSpan> clock);
    void SetPaused(bool paused);
    void ThrowIfFailed();
    Task<WebcamRecordingResult> StopAsync();
}
internal interface IWebcamReferenceSize{Size ReferenceSize{get;}}
internal readonly record struct WebcamOverlayFrame(byte[] Pixels,Rectangle Bounds)
{
    internal void Composite(byte[] screen,int canvasWidth)
    {
        int stride=Bounds.Width*4;
        for(int y=0;y<Bounds.Height;y++)
            Buffer.BlockCopy(Pixels,y*stride,screen,((Bounds.Y+y)*canvasWidth+Bounds.X)*4,stride);
    }
    internal void CompositeHdr(byte[] screen,int canvasWidth,double whiteNits)
    {
        Span<Half> table=stackalloc Half[256];
        HdrLayerBlend.OpaqueTable(table,whiteNits);
        HdrLayerBlend.OpaqueRaster(screen,canvasWidth,Pixels,Bounds,table);
    }
}
internal static class WebcamCompanion
{
    internal static IWebcamRecording? Prepare(Settings s,string stem,Func<Settings,IWebcamFrames>? factory)
        =>!s.Webcam||s.Mode=="소리만"?null:s.WebcamSaveMode=="Overlay"?WebcamOverlayRecording.Prepare(s,factory):WebcamRecording.Prepare(s,stem,factory);
}
// Holds only the most recent processed image. It creates no camera recording or output file.
internal sealed class WebcamOverlayRecording:IWebcamRecording
{
    readonly IWebcamFrames source;readonly Settings settings;readonly CancellationTokenSource cancel=new();
    readonly object frameGate=new();
    readonly TaskCompletionSource ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Task capture;readonly Rectangle bounds,visible;readonly Rectangle crop;
    readonly System.Threading.Timer watchdog;
    byte[]? latest,workingRaster;long version,lastFrame=Stopwatch.GetTimestamp(),captureVersion;
    bool hasRaster,paused,enabled=true,sourceStopped;
    readonly Half[] hdrValues=new Half[256];
    double hdrWhite;
    Exception? failure;int disposed;Task<WebcamRecordingResult>? stop;
    internal long Version=>Interlocked.Read(ref version);
    public event Action<Exception>? Failed;
    internal static WebcamOverlayRecording Prepare(Settings s,Func<Settings,IWebcamFrames>? factory=null)
    {
        var overlay=new WebcamOverlayRecording(s,factory);
        try{overlay.ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();overlay.ThrowIfFailed();return overlay;}
        catch{WebcamCatalog.Invalidate();overlay.Dispose();throw;}
    }
    WebcamOverlayRecording(Settings s,Func<Settings,IWebcamFrames>? factory)
    {
        settings=s.Snapshot();source=(factory??(value=>new WebcamRawFrames(value)))(settings);
        try
        {
            (source as IWebcamSharedFrames)?.UseLatestOnly();
            Size reference=source is IWebcamReferenceSize known?known.ReferenceSize:new(source.Width,source.Height);
            bounds=Bounds(settings,reference);visible=Rectangle.Intersect(new Rectangle(Point.Empty,s.Area.Size),bounds);crop=WebcamEffects.Pixels(s.WebcamCropRegion,source.Width,source.Height);
            if(visible.IsEmpty||(long)visible.Width*visible.Height*4>256L*1024*1024)throw new IOException(L.T("webcam.recordFormat"));
            capture=Task.Run(Capture);
            watchdog=new System.Threading.Timer(_=>CheckHealth(),null,500,500);
        }
        catch{source.Dispose();cancel.Dispose();throw;}
    }
    internal static Rectangle Bounds(Settings s,Size reference)
    {
        var size=WebcamFormatSelection.RequiredSize(s.Area.Size,reference,s.WebcamSize,s.WebcamKeepAspect?s.WebcamSize:s.WebcamHeightSize);
        return new Rectangle((int)((s.Area.Width-size.Width)*s.WebcamX),(int)((s.Area.Height-size.Height)*s.WebcamY),size.Width,size.Height);
    }
    async Task Capture()
    {
        try
        {
            var options=WebcamEffectOptions.From(settings);
            bool effects=options.Blur>0||options.Mosaic>0;
            using var scaled=new Bitmap(visible.Width,visible.Height,PixelFormat.Format32bppArgb);
            using var graphics=Graphics.FromImage(scaled);graphics.CompositingMode=CompositingMode.SourceCopy;graphics.InterpolationMode=InterpolationMode.HighQualityBilinear;graphics.PixelOffsetMode=PixelOffsetMode.HighQuality;
            using var attributes=new ImageAttributes();attributes.SetWrapMode(WrapMode.TileFlipXY);
            var input=effects||source is not IWebcamSharedFrames?new byte[checked(source.Width*source.Height*4)]:null;
            var destination=new Rectangle(bounds.X-visible.X,bounds.Y-visible.Y,bounds.Width,bounds.Height);
            while(!cancel.IsCancellationRequested)
            {
                long epoch;
                lock(frameGate)epoch=captureVersion;
                var shared=source as IWebcamSharedFrames;
                using var sharedFrame=shared is null?null:await shared.ReadShared(cancel.Token).ConfigureAwait(false);
                if(shared is not null)
                {
                    if(sharedFrame is null){Interlocked.Exchange(ref lastFrame,Stopwatch.GetTimestamp());continue;}
                }
                else await source.Read(input!,cancel.Token).ConfigureAwait(false);
                Interlocked.Exchange(ref lastFrame,Stopwatch.GetTimestamp());
                lock(frameGate){if(paused||!enabled||epoch!=captureVersion)continue;}
                byte[] framePixels=sharedFrame?.Pixels??input!;
                if(effects)
                {
                    var working=input!;
                    if(sharedFrame is not null)WebcamEffects.CopyCrop(framePixels,working,source.Width,crop);
                    WebcamEffects.ApplyWithinCrop(working,source.Width,source.Height,options,crop);
                    framePixels=working;
                }
                DrawOpaque(graphics,framePixels,new(source.Width,source.Height),destination,crop,attributes);
                var pixels=workingRaster??=new byte[checked(visible.Width*visible.Height*4)];
                var data=scaled.LockBits(new Rectangle(Point.Empty,scaled.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                try{Marshal.Copy(data.Scan0,pixels,0,pixels.Length);}finally{scaled.UnlockBits(data);}
                // Camera pixels are opaque even for devices whose BGRA alpha byte is zero.
                for(int i=3;i<pixels.Length;i+=4)pixels[i]=255;
                lock(frameGate)
                {
                    if(paused||!enabled||epoch!=captureVersion)continue;
                    if(hasRaster&&pixels.AsSpan().SequenceEqual(latest))continue;
                    // Readers hold the gate through the copy or native upload.
                    // Only swap after the back buffer has been completely drawn.
                    (latest,workingRaster)=(pixels,latest);
                    hasRaster=true;Interlocked.Increment(ref version);ready.TrySetResult();
                }
            }
        }
        catch(Exception e){if(!cancel.IsCancellationRequested)Fail(e);}
    }
    internal static void DrawOpaque(Graphics graphics,byte[] pixels,Size size,Rectangle destination,Rectangle crop,ImageAttributes attributes)
    {
        var pin=GCHandle.Alloc(pixels,GCHandleType.Pinned);
        try
        {
            int stride=checked(size.Width*4);
            var start=IntPtr.Add(pin.AddrOfPinnedObject(),checked(crop.Y*stride+crop.X*4));
            using var opaque=new Bitmap(crop.Width,crop.Height,stride,PixelFormat.Format32bppRgb,start);
            graphics.DrawImage(opaque,destination,0,0,crop.Width,crop.Height,GraphicsUnit.Pixel,attributes);
        }
        finally{pin.Free();}
    }

    void Fail(Exception error)
    {
        if(!StopSource(error))return;
        ready.TrySetException(error);
        _=Task.Run(()=>Failed?.Invoke(error));
    }
    void CheckHealth()
    {
        if(Stopwatch.GetElapsedTime(source is IWebcamSharedFrames shared?shared.LastCaptureAt:Interlocked.Read(ref lastFrame)).TotalSeconds>5)
            Fail(new IOException(L.T("webcam.disconnected")));
    }
    bool StopSource(Exception? error=null)
    {
        lock(frameGate)
        {
            if(sourceStopped)return false;
            sourceStopped=true;
            if(error is not null)Volatile.Write(ref failure,error);
            cancel.Cancel();
        }
        try{source.Dispose();}
        catch(Exception cleanupError)when(error is not null){Debug.WriteLine(cleanupError);}
        return true;
    }
    public void ThrowIfFailed()
    {
        if(Volatile.Read(ref failure) is {} error)throw new IOException(error.Message,error);
    }
    internal bool UseRaster(Action<byte[],Rectangle,long> use)
    {
        lock(frameGate)
        {
            if(!hasRaster)return false;
            use(latest!,visible,version);
            return true;
        }
    }
    internal bool Composite(byte[] screen)
    {
        ThrowIfFailed();
        lock(frameGate)
        {
            if(!hasRaster)return false;
            new WebcamOverlayFrame(latest!,visible).Composite(screen,settings.Area.Width);
            return true;
        }
    }
    internal WebcamOverlayFrame? FreezeRaster()
    {
        lock(frameGate)
        {
            // Stop publishing before transferring the front buffer. Any
            // in-flight effect processing can only write the back buffer.
            paused=true;captureVersion++;
            return enabled&&hasRaster&&failure is null?new WebcamOverlayFrame(latest!,visible):null;
        }
    }
    internal bool CompositeHdr(byte[] screen,double whiteNits)
    {
        ThrowIfFailed();
        lock(frameGate)
        {
            if(!hasRaster)return false;
            if(hdrWhite!=whiteNits||hdrWhite==0)
            {
                HdrLayerBlend.OpaqueTable(hdrValues,whiteNits);
                hdrWhite=whiteNits;
            }
            HdrLayerBlend.OpaqueRaster(screen,settings.Area.Width,latest!,visible,hdrValues);
            return true;
        }
    }
    internal void SetEnabled(bool value)
    {
        lock(frameGate)
        {
            if(enabled==value)return;
            enabled=value;captureVersion++;
            (source as IWebcamSharedFrames)?.SetDiscarding(!value||paused);
            if(!value)hasRaster=false;
        }
    }
    public void Begin(Func<TimeSpan> clock)=>ThrowIfFailed();
    public void SetPaused(bool value)
    {
        lock(frameGate)if(paused!=value){paused=value;captureVersion++;(source as IWebcamSharedFrames)?.SetDiscarding(value||!enabled);}
    }
    public Task<WebcamRecordingResult> StopAsync()
    {
        lock(ready)return stop??=Finish();
    }
    async Task<WebcamRecordingResult> Finish()
    {
        await watchdog.DisposeAsync().ConfigureAwait(false);
        StopSource();try{await capture.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);}catch(Exception e){return new(null,failure?.Message??e.Message);}return new(null,failure?.Message);
    }
    public void Dispose()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        watchdog.Dispose();
        StopSource();_=capture.ContinueWith(_=>cancel.Dispose(),TaskScheduler.Default);
    }
}
