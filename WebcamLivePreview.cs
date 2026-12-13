using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
namespace FreedomSnapRec;
// All window operations run on the main UI thread. Camera ownership is independent of visibility.
internal sealed class WebcamLivePreview:IDisposable
{
    readonly object gate=new();Task<WebcamFrameHub>? opening;Task ownReleases=Task.CompletedTask;InputIdentity? key;bool disposed;
    readonly record struct ToolIdentity(string Path,long Length,long WriteTicks);
    readonly record struct InputIdentity(ToolIdentity Tool,string Device,string Format,Size Area,int Width,int Height,bool KeepAspect,int Fps);
    string? checkedToolsFolder;long nextToolCheck;ToolIdentity checkedTool;
    string openingDevice="";
    string? lastAutomaticSelection;
    CancellationTokenSource? openingCancellation;
    long suspendRevision;
    bool previewOnlyOpen;
    Func<string,CancellationToken,Task<WebcamDevice[]>>? openingReader;
    readonly Dictionary<string,Task> releases=new(StringComparer.Ordinal);
    readonly Dictionary<string,Task> combinedReleases=new(StringComparer.Ordinal);
    Task? allReleases;
    internal Func<Settings,IWebcamFrames>? SourceFactory;
    internal Func<IntPtr,bool> ExcludeCapture=h=>Native.SetWindowDisplayAffinity(h,0x11);
    internal WebcamPreviewWindow? Window{get;private set;}
    internal Action? HiddenByUser;
    internal Action<Form>? OverlayShown;
    long shownVersion=-1;string renderKey="";
    ToolIdentity CheckTool(Settings settings,bool force)
    {
        long now=Environment.TickCount64;
        if(!force&&settings.ToolsFolder==checkedToolsFolder&&now<nextToolCheck)return checkedTool;
        var file=new FileInfo(ToolPaths.For(settings,"ffmpeg.exe"));
        bool exists=file.Exists;
        checkedTool=new(file.FullName,exists?file.Length:0,exists?file.LastWriteTimeUtc.Ticks:0);
        checkedToolsFolder=settings.ToolsFolder;nextToolCheck=now+1000;
        return checkedTool;
    }
    Task<WebcamFrameHub> Get(Settings settings,bool retry=false,bool previewPoll=false,
        Func<string,CancellationToken,Task<WebcamDevice[]>>? readDevices=null)
    {
        lock(gate)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            if(retry){previewOnlyOpen=false;openingReader=readDevices;}
            var tool=CheckTool(settings,force:!previewPoll||opening is null);
            bool automatic=settings.WebcamFormat.Length==0;
            var requested=new InputIdentity(tool,settings.WebcamDevice,settings.WebcamFormat,automatic?settings.Area.Size:Size.Empty,
                automatic?settings.WebcamSize:0,automatic?settings.WebcamHeightSize:0,automatic&&settings.WebcamKeepAspect,automatic?settings.Fps:0);
            // Recording can start before the UI finishes rechecking an automatic preview.
            if(retry&&requested.Device.Length==0&&opening is {IsCompletedSuccessfully:true} active&&
                active.Result.DeviceId is {} actual&&WebcamCatalog.CachedFirstDevice(tool.Path) is {} first&&first!=actual)
                ReleaseInputLocked();
            if(opening is {} same&&requested==key&&
                !(retry&&(same.IsFaulted||same.IsCanceled||same.IsCompletedSuccessfully&&(same.Result.Error is not null||same.Result.InputStalled))))return same;
            if(automatic&&opening is {} current&&key is {Format.Length:0} opened&&opened.Tool==tool&&opened.Device==requested.Device)
            {
                // Let the first open finish while preview dimensions change. The next poll checks its selected format.
                if(previewPoll&&!current.IsCompleted)return current;
                if(current.IsCompletedSuccessfully&&current.Result.Error is null&&(!retry||!current.Result.InputStalled)&&
                    current.Result.AutomaticFormat?.Matches(settings)==true)
                {
                    key=requested;
                    return current;
                }
            }
            var snapshot=settings.Snapshot();
            ReleaseInputLocked();
            var releasing=PendingReleaseLocked(snapshot.WebcamDevice);
            key=requested;openingDevice=snapshot.WebcamDevice;lastAutomaticSelection=null;
            previewOnlyOpen=previewPoll;
            var cancellation=openingCancellation=new CancellationTokenSource();
            openingReader=readDevices;
            // A recording can join an existing preview while its formats are still loading.
            async Task<WebcamDevice[]> ReadForThisOpen(string path,CancellationToken token)
            {
                while(true)
                {
                    Func<string,CancellationToken,Task<WebcamDevice[]>>? read;
                    lock(gate)
                    {
                        if(!ReferenceEquals(openingCancellation,cancellation))throw new OperationCanceledException();
                        read=openingReader;
                    }
                    // A recording may have adopted the preview while a stale lookup was pending.
                    var devices=read is null?await ReadCurrentList(path,token).ConfigureAwait(false):await read(path,token).ConfigureAwait(false);
                    if(devices is null)continue;
                    lock(gate)
                    {
                        if(!ReferenceEquals(openingCancellation,cancellation))throw new OperationCanceledException();
                    }
                    return devices;
                }
            }
            void Selected(string id)
            {
                lock(gate)
                {
                    if(!ReferenceEquals(openingCancellation,cancellation))throw new OperationCanceledException();
                    lastAutomaticSelection=id;
                }
            }
            return opening=Task.Run(async()=>
            {
                await releasing.WaitAsync(cancellation.Token).ConfigureAwait(false);
                cancellation.Token.ThrowIfCancellationRequested();
                var factory=SourceFactory;
                if(factory is null&&snapshot.WebcamDevice.Length==0)
                    factory=s=>new WebcamRawFrames(s,cancellation.Token,ReadForThisOpen,Selected);
                return new WebcamFrameHub(snapshot,factory,cancellation.Token);
            });
        }
    }
    // Null means the list was invalidated. Only abandon our waiter, never the shared query.
    static async Task<WebcamDevice[]?> ReadCurrentList(string path,CancellationToken token)
    {
        var invalidated=WebcamCatalog.WhenInvalidated;
        using var wait=CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            var read=WebcamCatalog.ReadDevices(path,wait.Token);
            if(await Task.WhenAny(read,invalidated).ConfigureAwait(false)==invalidated)wait.Cancel();
            var devices=await read.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return invalidated.IsCompleted?null:devices;
        }
        catch when(invalidated.IsCompleted&&!token.IsCancellationRequested){return null;}
    }

    internal IWebcamFrames Acquire(Settings settings)=>PrepareRecordingInput(settings,true).GetAwaiter().GetResult().Subscribe();
    internal async Task<WebcamFrameHub> PrepareRecordingInput(Settings settings,bool retry)
    {
        if(!retry||settings.WebcamDevice.Length!=0||SourceFactory is not null)
            return await Get(settings,retry).ConfigureAwait(false);
        long revision;
        lock(gate)revision=suspendRevision;
        string exe=ToolPaths.For(settings,"ffmpeg.exe");
        long listBudgetMs=3000;
        string? failedDevice=null;
        ExceptionDispatchInfo? openFailure=null;
        // The raw input can refresh the device list if no usable format was found.
        // Charge those waits to this attempt as well. Do not time the format or frame wait.
        async Task<WebcamDevice[]> ReadForOpen(string path,CancellationToken token)
        {
            while(true)
            {
                token.ThrowIfCancellationRequested();
                lock(gate)if(revision!=suspendRevision)throw new OperationCanceledException();
                if(listBudgetMs<=0)throw new IOException(L.T("webcam.unavailable"));
                using var wait=CancellationTokenSource.CreateLinkedTokenSource(token);
                wait.CancelAfter(TimeSpan.FromMilliseconds(listBudgetMs));
                long started=Environment.TickCount64;
                try
                {
                    var devices=await ReadCurrentList(path,wait.Token).ConfigureAwait(false);
                    if(devices is null)continue;
                    // The fallback device may itself need a second catalog lookup.
                    if(devices is [var selected,..]&&selected.Id==failedDevice)openFailure!.Throw();
                    return devices;
                }
                catch(OperationCanceledException error) when(!token.IsCancellationRequested)
                {
                    throw new IOException(L.T("webcam.unavailable"),error);
                }
                finally{listBudgetMs-=Environment.TickCount64-started;}
            }
        }
        long? firstMismatch=null;
        while(true)
        {
            // Validate the list before opening an input, including a cold start.
            var changed=WebcamCatalog.WhenInvalidated;
            var first=WebcamCatalog.CachedFirstDevice(exe);
            if(first is null)
            {
                // A preview started just before Record can still be waiting for the
                // same list. Cancel its independent open, not the cached query.
                lock(gate)
                {
                    if(revision!=suspendRevision)throw new OperationCanceledException();
                    if(previewOnlyOpen&&opening is {IsCompleted:false})ReleaseInputLocked();
                }
                var devices=await ReadForOpen(exe,CancellationToken.None).ConfigureAwait(false);
                if(devices.Length==0)
                {
                    openFailure?.Throw();
                    throw new IOException(L.T("webcam.unavailable"));
                }
                continue;
            }
            Task<WebcamFrameHub> request;
            lock(gate)
            {
                if(revision!=suspendRevision)throw new OperationCanceledException();
                if(changed.IsCompleted)continue;
                if(first==failedDevice)openFailure!.Throw();
                request=Get(settings,true,readDevices:ReadForOpen);
            }
            WebcamFrameHub hub;
            try{hub=await request.ConfigureAwait(false);}
            catch(Exception error) when(openFailure is null&&changed.IsCompleted&&request.IsFaulted)
            {
                lock(gate)
                {
                    if(revision!=suspendRevision||!ReferenceEquals(request,opening))throw;
                    // An empty format list can make the same open select a different device.
                    failedDevice=lastAutomaticSelection??first;
                }
                openFailure=ExceptionDispatchInfo.Capture(error);
                continue;
            }
            lock(gate)
            {
                if(revision!=suspendRevision)throw new OperationCanceledException();
                if(ReferenceEquals(request,opening)&&
                    (hub.DeviceId is not {} actual||WebcamCatalog.CachedFirstDevice(exe)==actual))return hub;
            }
            // Bound repeated replacements even when another caller primes the list.
            firstMismatch??=Environment.TickCount64;
            if(Environment.TickCount64-firstMismatch.Value>=3000)throw new IOException(L.T("webcam.unavailable"));
        }
    }
    internal void Update(Settings settings,Rectangle captureArea,bool recording,bool show)=>UpdateClipped(settings,captureArea,captureArea,recording,show);
    internal bool UpdateClipped(Settings settings,Rectangle captureArea,Rectangle visible,bool recording,bool show)
    {
        if(disposed)return false;
        if(!show){HidePreview(recording);return false;}
        // The recording lease may still be draining after Stop returns.
        // During recording only the recorder starts a camera. Preview joins that request.
        Task<WebcamFrameHub>? task;
        lock(gate)task=recording?opening:Get(settings,previewPoll:true);
        if(task is null||!task.IsCompleted){Window?.HidePreview();return false;}
        if(task.IsFaulted){Window?.HidePreview();throw task.Exception!.GetBaseException();}
        var hub=task.GetAwaiter().GetResult();if(hub.Error is {} error){Window?.HidePreview();throw new IOException(error.Message,error);}
        if(hub.InputStalled){Window?.HidePreview();throw new IOException(L.T("webcam.disconnected"));}
        hub.SetPreviewEnabled(true);
        hub.UseLatest(frame=>ShowFrameClipped(frame,settings,captureArea,visible));
        return hub.HasSustainedInput;
    }
    void ShowFrameClipped(WebcamLiveFrame frame,Settings settings,Rectangle captureArea,Rectangle visible)
    {
        bool overlay=settings.CaptureTarget!="Webcam"&&settings.WebcamSaveMode=="Overlay";
        Rectangle target=default,clipped=default;
        if(overlay)
        {
            target=WebcamOverlayRecording.Bounds(settings,new Size(frame.Width,frame.Height));
            var viewport=Rectangle.Intersect(captureArea,visible);viewport.Offset(-captureArea.X,-captureArea.Y);
            clipped=Rectangle.Intersect(viewport,target);
            if(clipped.Width<=0||clipped.Height<=0)
            {
                if(Window is {Overlay:true} existing)existing.HidePreview(clipped:true);
                else{Window?.Dispose();Window=null;}
                return;
            }
        }
        if(Window is null||Window.Overlay!=overlay)
        {
            Window?.Dispose();Window=new WebcamPreviewWindow(overlay);Window.HideRequested+=()=>HiddenByUser?.Invoke();
            _=Window.Handle;if(!ExcludeCapture(Window.Handle)){int errorCode=Marshal.GetLastWin32Error();Window.Dispose();Window=null;throw new System.ComponentModel.Win32Exception(errorCode,L.T("webcam.previewExclusionFailed"));}
            shownVersion=-1;
        }
        string nextRender=WebcamEffects.Store(settings.WebcamCropRegion)+$"|{settings.WebcamBlur}|{settings.WebcamMosaic}|{settings.WebcamBlurRegion}|{settings.WebcamMosaicRegion}";
        if(shownVersion!=frame.Version||renderKey!=nextRender){Window.SetFrame(frame,settings);shownVersion=frame.Version;renderKey=nextRender;}
        if(overlay)
        {
            var nextTarget=new Rectangle(target.X-clipped.X,target.Y-clipped.Y,target.Width,target.Height);
            if(Window.Surface.Target!=nextTarget)
            {
                Window.Surface.Target=nextTarget;
                Window.Surface.Invalidate();
            }
            Window.Bounds=new Rectangle(captureArea.Left+clipped.Left,captureArea.Top+clipped.Top,clipped.Width,clipped.Height);
        }
        if(!Window.Visible)
        {
            Window.Show();
            if(overlay)OverlayShown?.Invoke(Window);
        }
    }
    internal void HideFrame()
    {
        Window?.HidePreview();
        lock(gate)if(opening is {IsCompletedSuccessfully:true} camera)camera.Result.SetPreviewEnabled(false);
    }
    internal void HidePreview(bool recording)
    {
        if(recording)HideFrame();
        else Suspend(wait:false);
    }
    internal void Suspend(bool wait=true)
    {
        Window?.HidePreview();
        Task completion;
        lock(gate){++suspendRevision;ReleaseInputLocked();completion=ownReleases;}
        if(wait)completion.GetAwaiter().GetResult();
    }
    internal void ReleaseUnusedPreview()
    {
        lock(gate)
        {
            if(opening is not {IsCompletedSuccessfully:true} current||!current.Result.TryRetireUnused())return;
            ++suspendRevision;
            ReleaseInputLocked();
        }
    }
    void ReleaseInputLocked()
    {
        var old=opening;opening=null;key=null;shownVersion=-1;previewOnlyOpen=false;
        var cancellation=openingCancellation;openingCancellation=null;openingReader=null;
        if(old is not null)
        {
            var release=Task.Run(async()=>
            {
                using(cancellation)
                {
                    try
                    {
                        cancellation?.Cancel();
                        await (await old.ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);
                    }
                    catch{}
                }
            });
            RememberReleaseLocked(openingDevice,release);
            ownReleases=ownReleases.IsCompleted?release:Task.WhenAll(ownReleases,release);
        }
        openingDevice="";
    }
    internal void RememberRelease(string device,Task release)
    {
        lock(gate)RememberReleaseLocked(device,release);
    }
    void RememberReleaseLocked(string device,Task release)
    {
        if(release.IsCompleted)return;
        foreach(var entry in releases)
            if(entry.Value.IsCompleted)releases.Remove(entry.Key);
        if(releases.TryGetValue(device,out var previous))
        {
            if(ReferenceEquals(previous,release))return;
            release=Task.WhenAll(previous,release);
        }
        releases[device]=release;
        allReleases=null;combinedReleases.Clear();
    }
    internal Task PendingRelease(string device)
    {
        lock(gate)return PendingReleaseLocked(device);
    }
    Task PendingReleaseLocked(string device)
    {
        if(device.Length==0)
        {
            if(allReleases is not null)return allReleases;
            Task? single=null;
            foreach(var task in releases.Values)
            {
                if(task.IsCompleted)continue;
                if(single is not null)
                    return allReleases=Task.WhenAll(releases.Values.Where(item=>!item.IsCompleted));
                single=task;
            }
            return allReleases=single??Task.CompletedTask;
        }
        releases.TryGetValue(device,out var current);
        releases.TryGetValue("",out var unknown);
        if(current is null||current.IsCompleted)return unknown is {IsCompleted:false}?unknown:Task.CompletedTask;
        if(unknown is null||unknown.IsCompleted||ReferenceEquals(current,unknown))return current;
        if(!combinedReleases.TryGetValue(device,out var combined))
            combinedReleases[device]=combined=Task.WhenAll(current,unknown);
        return combined;
    }
    internal WebcamFrameHub? CurrentPreview
    {
        get{lock(gate)return opening is {IsCompletedSuccessfully:true} current?current.Result:null;}
    }
    internal void Retry(){Suspend(wait:false);}
    internal bool RetryFailedInput(bool requirePriorFrame)
    {
        lock(gate)
        {
            if(opening is not {IsCompleted:true} current)return false;
            if(current.IsCompletedSuccessfully)
            {
                var hub=current.Result;
                if(hub.Error is null&&!hub.InputStalled)return false;
                if(requirePriorFrame&&!hub.HasReceivedFrame)return false;
            }
            else if(requirePriorFrame)return false;
            ReleaseInputLocked();
        }
        Window?.HidePreview();
        return true;
    }
    public void Dispose()
    {
        Task release;
        lock(gate)
        {
            if(disposed)return;
            disposed=true;++suspendRevision;
            ReleaseInputLocked();release=ownReleases;
        }
        Window?.HidePreview();
        try{release.GetAwaiter().GetResult();}
        finally{Window?.Dispose();Window=null;}
    }
}
internal sealed class WebcamPreviewWindow:Form
{
    internal bool Overlay{get;}internal readonly WebcamPreviewSurface Surface=new();internal event Action? HideRequested;
    System.Windows.Forms.Timer? hiddenBufferTimer;
    bool clippedHide;
    internal WebcamPreviewWindow(bool overlay)
    {
        Overlay=overlay;Text=L.T("webcam.livePreviewTitle");ShowInTaskbar=false;TopMost=true;ClientSize=new Size(320,240);StartPosition=FormStartPosition.Manual;
        var work=Screen.FromPoint(Cursor.Position).WorkingArea;Location=new Point(work.Right-Width-24,work.Bottom-Height-24);
        FormBorderStyle=overlay?FormBorderStyle.None:FormBorderStyle.SizableToolWindow;if(!overlay)MinimumSize=new Size(160,120);else Opacity=.999;
        Surface.Dock=DockStyle.Fill;Surface.Overlay=overlay;Controls.Add(Surface);
    }
    protected override bool ShowWithoutActivation=>true;
    internal void HidePreview(bool clipped=false)
    {
        if(!clipped)ReleaseHiddenBuffer();
        if(!Visible)return;
        clippedHide=clipped;
        try{Hide();}
        finally{clippedHide=false;}
    }
    protected override void OnVisibleChanged(EventArgs e)
    {
        if(Visible)hiddenBufferTimer?.Stop();
        else if(clippedHide)
        {
            if(hiddenBufferTimer is null)
            {
                hiddenBufferTimer=new(){Interval=1000};
                hiddenBufferTimer.Tick+=(_,_)=>ReleaseHiddenBuffer();
            }
            hiddenBufferTimer.Start();
        }
        else ReleaseHiddenBuffer();
        base.OnVisibleChanged(e);
    }
    void ReleaseHiddenBuffer()
    {
        hiddenBufferTimer?.Stop();
        Surface.ReleaseEffectBuffer();
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){hiddenBufferTimer?.Dispose();hiddenBufferTimer=null;}
        base.Dispose(disposing);
    }
    protected override CreateParams CreateParams{get{var cp=base.CreateParams;cp.ExStyle|=0x08000000|0x80;if(Overlay)cp.ExStyle|=0x20|0x80000;return cp;}}
    protected override void OnFormClosing(FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;HidePreview();HideRequested?.Invoke();return;}base.OnFormClosing(e);}
    internal void SetFrame(WebcamLiveFrame frame,Settings s)=>Surface.SetFrame(frame,s);
}
internal sealed class WebcamPreviewSurface:Control
{
    Bitmap? image;byte[]? effectPixels;internal bool Overlay;internal Rectangle Target;
    internal WebcamPreviewSurface(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Color.Black;}
    internal void ReleaseEffectBuffer()=>effectPixels=null;
    byte[] EffectBuffer(int length)
    {
        if(effectPixels?.Length!=length)effectPixels=new byte[length];
        return effectPixels;
    }
    internal void SetFrame(WebcamLiveFrame frame,Settings s)
    {
        int width=Math.Min(480,frame.Width),height=Math.Max(1,frame.Height*width/frame.Width);var next=new Bitmap(width,height,PixelFormat.Format32bppArgb);
        try
        {
            var effects=WebcamEffectOptions.From(s);
            var sourceSize=new Size(frame.Width,frame.Height);
            var sourceCrop=WebcamEffects.Pixels(s.WebcamCropRegion,sourceSize.Width,sourceSize.Height);
            bool cropped=Overlay&&sourceCrop!=new Rectangle(Point.Empty,sourceSize);
            bool hasEffects=cropped?WebcamEffects.AffectsCrop(effects,sourceSize,sourceCrop):effects.Blur>0||effects.Mosaic>0;
            if(!hasEffects)effectPixels=null;
            if(cropped)
            {
                byte[] source=frame.Pixels;
                if(hasEffects)
                {
                    var pixels=EffectBuffer(checked(sourceCrop.Width*sourceCrop.Height*4));
                    WebcamEffects.CopyCrop(source,pixels,frame.Width,sourceCrop,packed:true);
                    source=pixels;
                    WebcamEffects.ApplyToPackedCrop(source,frame.Width,frame.Height,effects,sourceCrop);
                    sourceSize=sourceCrop.Size;
                    sourceCrop=new Rectangle(Point.Empty,sourceSize);
                }
                using var attributes=new ImageAttributes();
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                using var g=Graphics.FromImage(next);
                g.CompositingMode=CompositingMode.SourceCopy;g.InterpolationMode=InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                WebcamOverlayRecording.DrawOpaque(g,source,sourceSize,new Rectangle(0,0,width,height),sourceCrop,attributes);
            }
            else
            {
                var pin=GCHandle.Alloc(frame.Pixels,GCHandleType.Pinned);
                try
                {
                    using var raw=new Bitmap(frame.Width,frame.Height,checked(frame.Width*4),PixelFormat.Format32bppRgb,pin.AddrOfPinnedObject());
                    using var g=Graphics.FromImage(next);
                    g.CompositingMode=CompositingMode.SourceCopy;g.InterpolationMode=InterpolationMode.HighQualityBilinear;
                    g.DrawImage(raw,new Rectangle(0,0,width,height));
                }
                finally{pin.Free();}
            }
            var data=next.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
            try
            {
                if(cropped||!hasEffects)WebcamEffects.MakeOpaque(data,width,height);
                else
                {
                    var pixels=EffectBuffer(checked(width*height*4));
                    Marshal.Copy(data.Scan0,pixels,0,pixels.Length);
                    WebcamEffects.Apply(pixels,width,height,effects);
                    for(int i=3;i<pixels.Length;i+=4)pixels[i]=255;
                    Marshal.Copy(pixels,0,data.Scan0,pixels.Length);
                }
            }
            finally{next.UnlockBits(data);}
        }
        catch{next.Dispose();throw;}
        var old=image;image=next;old?.Dispose();Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);if(image is null)return;e.Graphics.InterpolationMode=InterpolationMode.HighQualityBilinear;
        Rectangle target=Target;
        if(!Overlay){double ratio=Math.Min((double)Width/image.Width,(double)Height/image.Height);int w=Math.Max(1,(int)(image.Width*ratio)),h=Math.Max(1,(int)(image.Height*ratio));target=new Rectangle((Width-w)/2,(Height-h)/2,w,h);}
        if(Overlay)
        {
            using var attributes=new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            e.Graphics.DrawImage(image,target,0,0,image.Width,image.Height,GraphicsUnit.Pixel,attributes);
        }
        else e.Graphics.DrawImage(image,target,new Rectangle(Point.Empty,image.Size),GraphicsUnit.Pixel);
    }
    protected override void Dispose(bool disposing){if(disposing)image?.Dispose();base.Dispose(disposing);}
}
