using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
// All window operations run on the main UI thread. Camera ownership is independent of visibility.
internal sealed class WebcamLivePreview:IDisposable
{
    readonly object gate=new();Task<WebcamFrameHub>? opening;Task released=Task.CompletedTask;string? key;bool disposed;
    internal Func<Settings,IWebcamFrames>? SourceFactory;
    internal Func<IntPtr,bool> ExcludeCapture=h=>Native.SetWindowDisplayAffinity(h,0x11);
    internal WebcamPreviewWindow? Window{get;private set;}
    internal Action? HiddenByUser;
    long shownVersion=-1;string renderKey="";
    static string Identity(Settings s)
    {
        var file=new FileInfo(ToolPaths.For(s,"ffmpeg.exe"));bool automatic=s.WebcamFormat.Length==0;
        return JsonSerializer.Serialize(new{file.FullName,Size=file.Exists?file.Length:0,Stamp=file.Exists?file.LastWriteTimeUtc.Ticks:0,s.WebcamDevice,s.WebcamFormat,Area=automatic?s.Area.Size:Size.Empty,Width=automatic?s.WebcamSize:0,Height=automatic?s.WebcamHeightSize:0,KeepAspect=automatic&&s.WebcamKeepAspect,s.Fps});
    }
    Task<WebcamFrameHub> Get(Settings settings,bool retry=false,bool keepExisting=false)
    {
        var snapshot=settings.Snapshot();string requested=Identity(snapshot);
        lock(gate)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            if(opening is {} same&&(keepExisting||
                requested==key&&!(retry&&(same.IsFaulted||same.IsCompletedSuccessfully&&same.Result.Error is not null))))return same;
            var previous=opening;var releasing=released;key=requested;shownVersion=-1;
            return opening=Task.Run(async()=>
            {
                await releasing.ConfigureAwait(false);
                if(previous is not null)try{await (await previous.ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);}catch{}
                return new WebcamFrameHub(snapshot,SourceFactory);
            });
        }
    }
    internal IWebcamFrames Acquire(Settings settings)=>Get(settings,retry:true).GetAwaiter().GetResult().Subscribe();
    internal void Update(Settings settings,Rectangle captureArea,bool recording,bool show)
    {
        if(disposed)return;
        if(!show){HideFrame();if(!recording)Suspend(wait:false);return;}
        // The recording lease may still be draining after Stop returns.
        var task=Get(settings,keepExisting:recording);if(!task.IsCompleted){Window?.Hide();return;}
        if(task.IsFaulted){Window?.Hide();throw task.Exception!.GetBaseException();}
        var hub=task.GetAwaiter().GetResult();if(hub.Error is {} error){Window?.Hide();throw new IOException(error.Message,error);}
        hub.SetPreviewEnabled(true);
        hub.UseLatest(frame=>ShowFrame(hub,frame,settings,captureArea));
    }
    void ShowFrame(WebcamFrameHub hub,WebcamLiveFrame frame,Settings settings,Rectangle captureArea)
    {
        bool overlay=settings.CaptureTarget!="Webcam"&&settings.WebcamSaveMode=="Overlay";
        if(Window is null||Window.Overlay!=overlay)
        {
            Window?.Dispose();Window=new WebcamPreviewWindow(overlay);Window.HideRequested+=()=>{Window.Hide();HiddenByUser?.Invoke();};
            _=Window.Handle;if(!ExcludeCapture(Window.Handle)){int errorCode=Marshal.GetLastWin32Error();Window.Dispose();Window=null;throw new System.ComponentModel.Win32Exception(errorCode,L.T("webcam.previewExclusionFailed"));}
            shownVersion=-1;
        }
        string nextRender=WebcamEffects.Store(settings.WebcamCropRegion)+$"|{settings.WebcamBlur}|{settings.WebcamMosaic}|{settings.WebcamBlurRegion}|{settings.WebcamMosaicRegion}";
        if(shownVersion!=frame.Version||renderKey!=nextRender){Window.SetFrame(frame,settings);shownVersion=frame.Version;renderKey=nextRender;}
        if(overlay)
        {
            var reference=hub.ReferenceSize;var target=WebcamOverlayRecording.Bounds(settings,reference);var clipped=Rectangle.Intersect(new Rectangle(Point.Empty,settings.Area.Size),target);
            Window.Surface.Target=new Rectangle(target.X-clipped.X,target.Y-clipped.Y,target.Width,target.Height);
            Window.Bounds=new Rectangle(captureArea.Left+clipped.Left,captureArea.Top+clipped.Top,clipped.Width,clipped.Height);Window.Surface.Invalidate();
        }
        if(!Window.Visible)Window.Show();
    }
    internal void HideFrame()
    {
        Window?.Hide();
        lock(gate)if(opening is {IsCompletedSuccessfully:true} camera)camera.Result.SetPreviewEnabled(false);
    }
    internal void Suspend(bool wait=true)
    {
        Window?.Hide();Task release;
        lock(gate)
        {
            var old=opening;opening=null;key=null;shownVersion=-1;var previous=released;
            if(old is not null)released=Task.Run(async()=>{await previous.ConfigureAwait(false);try{await (await old.ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);}catch{}});
            release=released;
        }
        if(wait)release.GetAwaiter().GetResult();
    }
    internal void Retry(){Suspend(wait:false);}
    public void Dispose(){if(disposed)return;Suspend();disposed=true;Window?.Dispose();Window=null;}
}
internal sealed class WebcamPreviewWindow:Form
{
    internal bool Overlay{get;}internal readonly WebcamPreviewSurface Surface=new();internal event Action? HideRequested;
    internal WebcamPreviewWindow(bool overlay)
    {
        Overlay=overlay;Text=L.T("webcam.livePreviewTitle");ShowInTaskbar=false;TopMost=true;ClientSize=new Size(320,240);StartPosition=FormStartPosition.Manual;
        var work=Screen.FromPoint(Cursor.Position).WorkingArea;Location=new Point(work.Right-Width-24,work.Bottom-Height-24);
        FormBorderStyle=overlay?FormBorderStyle.None:FormBorderStyle.SizableToolWindow;if(!overlay)MinimumSize=new Size(160,120);else Opacity=.999;
        Surface.Dock=DockStyle.Fill;Surface.Overlay=overlay;Controls.Add(Surface);
    }
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams{get{var cp=base.CreateParams;cp.ExStyle|=0x08000000|0x80;if(Overlay)cp.ExStyle|=0x20|0x80000;return cp;}}
    protected override void OnFormClosing(FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();HideRequested?.Invoke();return;}base.OnFormClosing(e);}
    internal void SetFrame(WebcamLiveFrame frame,Settings s)=>Surface.SetFrame(frame,s);
}
internal sealed class WebcamPreviewSurface:Control
{
    Bitmap? image;byte[]? cropEffectPixels;internal bool Overlay;internal Rectangle Target;
    internal WebcamPreviewSurface(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Color.Black;}
    internal void SetFrame(WebcamLiveFrame frame,Settings s)
    {
        int width=Math.Min(480,frame.Width),height=Math.Max(1,frame.Height*width/frame.Width);var next=new Bitmap(width,height,PixelFormat.Format32bppArgb);
        try
        {
            var effects=WebcamEffectOptions.From(s);
            var sourceSize=new Size(frame.Width,frame.Height);
            var sourceCrop=WebcamEffects.Pixels(s.WebcamCropRegion,sourceSize.Width,sourceSize.Height);
            bool cropped=Overlay&&sourceCrop!=new Rectangle(Point.Empty,sourceSize);
            if(cropped)
            {
                byte[] source=frame.Pixels;
                if(effects.Blur>0||effects.Mosaic>0)
                {
                    if(cropEffectPixels?.Length!=source.Length)cropEffectPixels=new byte[source.Length];
                    WebcamEffects.CopyCrop(source,cropEffectPixels,frame.Width,sourceCrop);
                    source=cropEffectPixels;
                    WebcamEffects.ApplyWithinCrop(source,frame.Width,frame.Height,effects,sourceCrop);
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
                cropEffectPixels=null;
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
                if(cropped||(effects.Blur<=0&&effects.Mosaic<=0))WebcamEffects.MakeOpaque(data,width,height);
                else
                {
                    var pixels=new byte[checked(width*height*4)];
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
