using System.Diagnostics;
using System.Threading.Channels;
namespace FreedomSnapRec;
internal interface IWebcamFrames:IDisposable
{
    int Width{get;}int Height{get;}int Fps{get;}
    Task Read(byte[] pixels,CancellationToken token);
}
internal sealed class WebcamRawFrames:IWebcamFrames,IWebcamAutomaticFormat
{
    readonly Process process;readonly Task<string> error;int disposed;
    byte[]? firstFrame;
    internal Task Released{get;private set;}=Task.CompletedTask;
    public WebcamAutomaticFormat? AutomaticFormat{get;private set;}
    internal double InputRate{get;}
    public int Width{get;}public int Height{get;}public int Fps{get;}
    internal string DeviceId{get;}
    public WebcamRawFrames(Settings s):this(s,CancellationToken.None){}
    internal WebcamRawFrames(Settings s,CancellationToken token):this(s,token,null){}
    internal WebcamRawFrames(Settings s,CancellationToken token,Func<string,CancellationToken,Task<WebcamDevice[]>>? readDevices,
        Action<string>? selected=null)
    {
        bool track=readDevices is not null&&s.WebcamDevice.Length==0;
        readDevices??=WebcamCatalog.ReadDevices;
        string exe=ToolPaths.For(s,"ffmpeg.exe");
        Task? version=null;
        // A notification alone is not a replacement. Keep the same pending task
        // and its original timeout when the first device has not changed.
        bool Replaced(Task pending,string id)
        {
            while(version is not null)
            {
                if(!version.IsCompleted&&Task.WhenAny(pending,version).GetAwaiter().GetResult()==pending)
                    return false;
                version=WebcamCatalog.WhenInvalidated;
                var first=readDevices(exe,token).GetAwaiter().GetResult().FirstOrDefault();
                if(first is not null&&first.Id!=id)return true;
                if(pending.IsCompleted&&!version.IsCompleted)return false;
            }
            return false;
        }

        string? abandonedDevice=null;
        int replacements=0;
        bool refreshed=false;
        while(true)
        {
            token.ThrowIfCancellationRequested();
            if(replacements>3)throw new IOException(L.T("webcam.unavailable"));
            version=track?WebcamCatalog.WhenInvalidated:null;
            var devices=readDevices(exe,token).GetAwaiter().GetResult();
            var device=s.WebcamDevice.Length==0?devices.FirstOrDefault():devices.FirstOrDefault(d=>d.Id==s.WebcamDevice);
            using var attempt=track?CancellationTokenSource.CreateLinkedTokenSource(token):null;
            var inputToken=attempt?.Token??token;
            WebcamFormat[] formats=[];
            if(device is not null)
            {
                selected?.Invoke(device.Id);
                // An empty replacement format list can point back to the stalled
                // device. Only a fresh switch may start that camera again.
                if(refreshed&&device.Id==abandonedDevice)throw new IOException(L.T("webcam.unavailable"));
                var query=WebcamCatalog.Formats(exe,device,inputToken);
                try
                {
                    if(Replaced(query,device.Id)){replacements++;refreshed=false;continue;}
                    formats=query.GetAwaiter().GetResult();
                }
                finally
                {
                    if(!query.IsCompleted)attempt?.Cancel();
                }
            }
            bool automatic=s.WebcamFormat.Length==0;
            var format=automatic?WebcamFormatSelection.Resolve(formats,s):formats.FirstOrDefault(f=>f.Id==s.WebcamFormat);
            if(device is null||format is null)
            {
                WebcamCatalog.Invalidate();
                if(!refreshed){refreshed=true;continue;}
                if(device is null)throw new IOException(L.T("webcam.none"));
                throw new IOException(L.T(formats.Length==0?"webcam.recordFormatsUnconfirmed":"webcam.recordFormat"));
            }
            int width=format.Width,height=format.Height;
            if(width%2!=0||height%2!=0||width<=0||height<=0||(long)width*height*4>256L*1024*1024)
                throw new IOException(L.T("webcam.recordFormat"));
            var pending=WebcamCatalog.OpenInput(exe,device,format,static _=>["-an","-pix_fmt","bgra","-f","rawvideo","pipe:1"],
                checked(width*height*4),inputToken,automatic?formats:null,waitForFirstFrame:track,targetFps:s.Fps);
            bool accepted=false;
            try
            {
                if(Replaced(pending,device.Id))
                {
                    abandonedDevice=device.Id;
                    replacements++;
                    refreshed=false;
                    continue;
                }
                var input=pending.GetAwaiter().GetResult();
                token.ThrowIfCancellationRequested();
                DeviceId=device.Id;Width=width;Height=height;
                (process,error,firstFrame)=(input.Process,input.Error,input.FirstFrame);
                if(automatic)AutomaticFormat=new(formats,format){Actual=input.Format!,TargetFps=s.Fps};
                InputRate=input.Format!.Rate;
                Fps=(int)Math.Clamp(Math.Round(InputRate),1,240);
                accepted=true;
                return;
            }
            catch when(!token.IsCancellationRequested&&pending.IsFaulted){WebcamCatalog.Invalidate();throw;}
            finally
            {
                if(!accepted)
                {
                    attempt?.Cancel();
                    // Cancellation can race a successful handoff from OpenInput.
                    try{pending.GetAwaiter().GetResult();}catch when(pending.IsCanceled||pending.IsFaulted){}
                    if(pending.IsCompletedSuccessfully)
                        WebcamCatalog.CloseInput(pending.Result.Process,pending.Result.Error).GetAwaiter().GetResult();
                }
            }
        }
    }

    internal static async Task<string> ReadTail(StreamReader reader)
    {
        char[] buffer=new char[4096];var text=new System.Text.StringBuilder();int n;
        while((n=await reader.ReadAsync(buffer))>0){text.Append(buffer,0,n);if(text.Length>16384)text.Remove(0,text.Length-16384);}return text.ToString();
    }
    public async Task Read(byte[] pixels,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(firstFrame is {} initial){initial.CopyTo(pixels,0);firstFrame=null;return;}
        try{await process.StandardOutput.BaseStream.ReadExactlyAsync(pixels,token).ConfigureAwait(false);}
        catch(EndOfStreamException){WebcamCatalog.Invalidate();throw new IOException(L.T("webcam.disconnected")+" "+(await error.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false)));}
    }
    public void Dispose()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        Released=WebcamCatalog.CloseInput(process,error);
    }
}
internal sealed record WebcamRecordingResult(string? Path,string? Error,string CleanupWarning="");
internal sealed class WebcamRecording:IWebcamRecording
{
    readonly Settings settings;readonly Func<string,long> readSpace;readonly IWebcamFrames source;readonly OutputName output;readonly Process encoder;readonly Task<string> encoderLog;
    readonly Channel<(byte[] Pixels,TimeSpan Time,WebcamLiveFrame? Owner)> queue;readonly int frameCapacity;
    readonly RecordingFramePool workBuffers;
    readonly Action<byte[]> recyclePixels;
    readonly CancellationTokenSource cancel=new();readonly object gate=new();
    readonly TaskCompletionSource ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Task captureTask,writeTask;readonly System.Threading.Timer watchdog;
    WebcamRecoveryTimeline? recoveryTimeline;
    string? recoveryTimelineWarning;
    readonly Queue<TimeSpan> unwrittenOffTimes=new();
    string TimelinePath=>output.Stem+WebcamRecoveryTimeline.Suffix;
    internal string[] RecoveryPaths=>[SourcePath,TimelinePath];
    internal bool PadFromZero;
    readonly Func<WebcamOpeningWindow?>? firstFrameWindow;
    (byte[] Pixels,long At,WebcamOpeningWindow Window,WebcamLiveFrame? Owner)? initialFrame;
    WebcamLiveFrame? latestOwner;
    void SetLatestPixels(byte[]? pixels,WebcamLiveFrame? owner=null)
    {
        var previous=latestOwner;latestOwner=owner?.Retain();latest=pixels;previous?.Dispose();
    }
    void ClearInitial()
    {
        initialFrame?.Owner?.Dispose();initialFrame=null;
    }
    bool wroteCameraImage;
    TextOverlayRenderer? textRenderer;bool textEnabled;
    internal void SetTextOverlay(bool enabled){lock(gate)textEnabled=enabled;}
    readonly FpsOverlayMeter fpsOverlay=new();
    internal void SetFpsDisplayMode(int mode){lock(gate)settings.FpsDisplayMode=mode;}
    WebcamLiveFrame RentFrame()=>new(workBuffers.RentPixels(),source.Width,source.Height,0,0,recyclePixels);
    void DrawOutputOverlays(byte[] pixels,bool showFps)
    {
        var size=new Size(source.Width,source.Height);
        if(textEnabled&&settings.TextOverlay.HasVisibleLayers)(textRenderer??=new(settings.TextOverlay)).Composite(pixels,size);
        if(showFps)fpsOverlay.Render(settings).Composite(pixels,size);
    }
    bool inputEnabled=true,blankOnResume;byte[]? black;
    TimeSpan inputChangedAt,lastQueuedAt;
    long pauseVersion,inputVersion,stopAt;
    sealed class CameraInterval(long started,TimeSpan elapsed)
    {
        internal long Started{get;}=started;
        internal TimeSpan Elapsed{get;}=elapsed;
        internal long? Resumed;
    }
    readonly Queue<CameraInterval> cameraPauses=new(),cameraOffIntervals=new();
    readonly Queue<RecordingPauseBoundary> pendingBlanks=new();
    CameraInterval? currentCameraPause,currentCameraOff;
    long resumeAt;
    TimeSpan resumeTime;
    volatile bool drainAtStop;
    (bool Text,double? Fps)? queuedBlankStyle;
    byte[] Black=>black??=new byte[checked(source.Width*source.Height*4)];
    internal void SetEnabled(bool enabled,TimeSpan time,long? boundary=null)
    {
        long at=boundary??Stopwatch.GetTimestamp();
        var shared=source as IWebcamSharedFrames;
        shared?.SetRecordingInput(enabled,at);
        bool queued=true;
        lock(gate)
        {
            if(inputEnabled==enabled)
            {
                if(enabled)shared?.CompleteInputEnable();
                return;
            }
            inputEnabled=enabled;inputChangedAt=time;inputVersion++;SetLatestPixels(null);ClearInitial();
            if(shared is not null)
            {
                if(!enabled)cameraOffIntervals.Enqueue(currentCameraOff=new(at,time));
                else if(currentCameraOff is {} previous){previous.Resumed=at;currentCameraOff=null;}
            }
            blankOnResume=!enabled&&paused;
            if(!enabled&&accepting&&!stopping)
            {
                TrackRecoveryTime(time,blank:true);
                if(!paused)
                {
                    if(shared is null)queued=QueueBlank(time);
                    else pendingBlanks.Enqueue(new(at,time));
                }
            }
            if(enabled)shared?.CompleteInputEnable();
        }
        if(!queued)Fail(new IOException(L.T("webcam.queueFull")));
    }
    bool QueueBlank(TimeSpan time)
    {
        // A frame already queued at the switch boundary can still be written first.
        time=TimeSpan.FromTicks(Math.Max(time.Ticks,lastQueuedAt.Ticks+TimeSpan.TicksPerMillisecond));
        return QueueFrame(Black,time,blank:true);
    }

    bool QueueFrame(byte[] pixels,TimeSpan time,bool blank,bool draining=false,bool ownsPixels=false,WebcamLiveFrame? owner=null)
    {
        bool webcamOnly=settings.CaptureTarget=="Webcam";
        if(webcamOnly)fpsOverlay.Update(RecordedFrames,time.TotalSeconds);
        (bool Text,double? Fps)? style=blank
            ?(webcamOnly&&textEnabled,webcamOnly&&settings.FpsDisplayMode==2?Math.Round(fpsOverlay.Value,2):null)
            :null;
        // AVI must still present every fixed-rate slot. Give the writer
        // periodic timing markers so its fill work does not build up at stop.
        if(blank&&style==queuedBlankStyle&&(OutputContainer!="avi"||time-lastQueuedAt<TimeSpan.FromMilliseconds(250)))
            return true;
        // All producers hold gate. Check capacity before modifying an owned
        // frame so a retry cannot composite the overlays twice.
        int limit=blank||draining?frameCapacity+1:frameCapacity;
        if(queue.Reader.Count>=limit)return false;
        bool showFps=webcamOnly&&settings.FpsDisplayMode==2;
        bool drawOverlays=webcamOnly&&(textEnabled||showFps);
        using var copy=drawOverlays&&!ownsPixels?RentFrame():null;
        if(copy is not null)pixels.AsSpan().CopyTo(copy.Pixels);
        var outputPixels=copy?.Pixels??pixels;
        if(drawOverlays)DrawOutputOverlays(outputPixels,showFps);
        var held=(copy??owner)?.Retain();
        if(!queue.Writer.TryWrite((outputPixels,time,held))){held?.Dispose();return false;}
        if(!blank)wroteCameraImage=true;
        queuedBlankStyle=style;
        lastQueuedAt=time;
        return true;
    }
    Func<TimeSpan>? timeline;bool accepting,paused,stopping,disposed;byte[]? latest;TimeSpan endTime;Task<WebcamRecordingResult>? finish;
    Exception? failure;long lastFrame=Stopwatch.GetTimestamp();int written;
    public event Action<Exception>? Failed;
    internal string OutputPath=>output.Path;
    internal int RecordedFrames=>Volatile.Read(ref written);
    internal string SourcePath{get;}
    internal int FrameRate=>source.Fps;
    string OutputContainer=>settings.CaptureTarget=="Webcam"?settings.Container:"mp4";
    internal static string Muxer(string container)=>container=="mkv"?"matroska":container;
    internal static string Folder(Settings s)=>s.WebcamSeparateFolder?Path.GetFullPath(s.WebcamOutputFolder,AppContext.BaseDirectory):Path.GetFullPath(s.OutputFolder);
    internal static WebcamRecording? Prepare(Settings settings,string mainStem,Func<Settings,IWebcamFrames>? factory=null,Func<string,long>? readSpace=null)
        =>PrepareCore(settings,mainStem,factory,readSpace,null);
    internal static WebcamRecording? PrepareCompanion(Settings settings,string mainStem,Func<Settings,IWebcamFrames>? factory,Func<WebcamOpeningWindow?> firstFrameWindow)
        =>PrepareCore(settings,mainStem,factory,null,firstFrameWindow);
    static WebcamRecording? PrepareCore(Settings settings,string mainStem,Func<Settings,IWebcamFrames>? factory,Func<string,long>? readSpace,Func<WebcamOpeningWindow?>? firstFrameWindow)
        =>PrepareCoreAsync(settings,mainStem,factory,readSpace,firstFrameWindow,CancellationToken.None).GetAwaiter().GetResult();
    internal static Task<WebcamRecording?> PrepareAsync(Settings settings,Func<Settings,IWebcamFrames>? factory,CancellationToken token)
        =>PrepareCoreAsync(settings,"",factory,null,null,token);
    static async Task<WebcamRecording?> PrepareCoreAsync(Settings settings,string mainStem,Func<Settings,IWebcamFrames>? factory,Func<string,long>? readSpace,Func<WebcamOpeningWindow?>? firstFrameWindow,CancellationToken token)
    {
        if(!settings.Webcam||settings.Mode=="소리만")return null;
        if(settings.WebcamSaveMode!="Separate")throw new InvalidOperationException(L.T("webcam.overlayUnavailable"));
        var recorder=new WebcamRecording(settings,mainStem,factory,readSpace,firstFrameWindow);
        try{await recorder.ready.Task.WaitAsync(WebcamFrameHub.FirstFrameTimeout,token).ConfigureAwait(false);recorder.ThrowIfFailed();return recorder;}
        catch{WebcamCatalog.Invalidate();recorder.Dispose();throw;}
    }
    WebcamRecording(Settings s,string mainStem,Func<Settings,IWebcamFrames>? factory,Func<string,long>? freeSpace,Func<WebcamOpeningWindow?>? firstFrameWindow)
    {
        this.firstFrameWindow=firstFrameWindow;
        settings=s.Snapshot();readSpace=freeSpace??StorageSpace.AvailableBytes;string folder=Folder(s);if(StorageSpace.AtLimit(readSpace(folder),s.StopFreeSpaceMB))throw new IOException(L.T("storage.startBlocked",s.StopFreeSpaceMB));
        source=(factory??(value=>new WebcamRawFrames(value)))(s);
        try
        {
            textEnabled=s.CaptureTarget=="Webcam"&&s.TextOverlayEnabled;
            output=s.CaptureTarget=="Webcam"?CaptureFileNames.ReserveRecording(s,"."+OutputContainer,folder,s.WebcamSuffix):OutputNames.ReserveSibling(folder,OutputNames.WithSuffix(Path.GetFileName(mainStem),CaptureFileNames.Recording(s).Prefix,CaptureFileNames.Recording(s).DateFormat,s.WebcamSuffix,CaptureFileNames.Recording(s).Separator),".mp4");SourcePath=output.Stem+".video.source.mkv";
            frameCapacity=Math.Max(1,Math.Min(16,(int)(32L*1024*1024/checked((long)source.Width*source.Height*4))));
            workBuffers=new(checked(source.Width*source.Height*4),Math.Min(4,frameCapacity+2));
            recyclePixels=workBuffers.Return;
            // Leave room for an OFF frame even when pending camera frames fill the queue.
            queue=Channel.CreateBounded<(byte[],TimeSpan,WebcamLiveFrame?)>(new BoundedChannelOptions(frameCapacity+1){SingleReader=true,SingleWriter=false,FullMode=BoundedChannelFullMode.Wait});
            var encoding=s.Snapshot();encoding.Webcam=false;encoding.Codec=OutputContainer=="webm"?"VP9":"H264";encoding.Vp9Hdr=false;encoding.DirectEncoder="CPU";encoding.EncodingMode="Direct";encoding.Area=new Rectangle(0,0,source.Width,source.Height);encoding.Fps=source.Fps;encoding.FixedFps=false;encoding.Container=OutputContainer;encoding.KeyframeInterval=0;
            var args=new List<string>{"-hide_banner","-loglevel","error","-nostdin","-n","-f","matroska","-i","pipe:0","-map","0:v:0","-an"};args.AddRange(DirectEncoderOptions.Build(encoding));args.AddRange(["-flush_packets","1","-cluster_time_limit","1000",SourcePath]);
            var info=WebcamCatalog.StartInfo(ToolPaths.For(s,"ffmpeg.exe"),args);info.RedirectStandardInput=true;
            encoder=Process.Start(info)??throw new IOException(L.T("webcam.encoderFailed"));encoderLog=WebcamRawFrames.ReadTail(encoder.StandardError);_=encoder.StandardOutput.ReadToEndAsync();
            writeTask=Task.Run(Write);captureTask=Task.Run(Capture);
            watchdog=new System.Threading.Timer(CheckHealth,null,500,500);
        }
        catch{textRenderer?.Dispose();source.Dispose();output?.Dispose();throw;}
    }
    public void Begin(Func<TimeSpan> masterTime)
    {
        ThrowIfFailed();
        lock(gate)
        {
            if(stopping)throw new IOException(L.T("webcam.disconnected"));
            recoveryTimeline=new(TimelinePath);
            if(!inputEnabled)TrackRecoveryTime(TimeSpan.Zero,blank:true);
            timeline=masterTime;accepting=true;paused=false;
            if(source is IWebcamSharedFrames shared)
            {
                shared.SetRecordingInput(inputEnabled,Stopwatch.GetTimestamp());
                shared.CompleteInputEnable();
            }
            bool blank=PadFromZero||!inputEnabled||latest is null;
            if(!QueueFrame(blank?Black:latest!,TimeSpan.Zero,blank,owner:blank?null:latestOwner))throw new IOException(L.T("webcam.queueFull"));
            if(PadFromZero&&inputEnabled&&initialFrame is {} first&&ReferenceEquals(first.Window,firstFrameWindow?.Invoke()))
            {
                var elapsed=first.Window.TimeAt(first.At);
                if(elapsed<TimeSpan.FromMilliseconds(1))elapsed=TimeSpan.FromMilliseconds(1);
                if(!QueueFrame(first.Pixels,elapsed,blank:false,draining:true,owner:first.Owner))throw new IOException(L.T("webcam.queueFull"));
            }
            ClearInitial();
            SetLatestPixels(null);
        }
    }
    public void SetPaused(bool value)=>SetPaused(value,TimeSpan.Zero);
    internal void SetPaused(bool value,TimeSpan time,long? boundary=null)
    {
        long at=boundary??Stopwatch.GetTimestamp();
        var shared=source as IWebcamSharedFrames;
        shared?.SuspendForPause(value,at);
        bool queued=true;
        lock(gate)
        {
            if(paused!=value)
            {
                paused=value;pauseVersion++;
                if(shared is not null)
                {
                    if(value)cameraPauses.Enqueue(currentCameraPause=new(at,time));
                    else if(currentCameraPause is {} prior)
                    {
                        prior.Resumed=resumeAt=at;
                        resumeTime=time;currentCameraPause=null;
                    }
                }
            }
            if(!value&&blankOnResume&&accepting&&!stopping)
            {
                blankOnResume=false;
                if(shared is not null)pendingBlanks.Enqueue(new(at,time));
                else queued=QueueBlank(time);
            }
            if(!value)shared?.CompleteResume();
        }
        if(!queued)Fail(new IOException(L.T("webcam.queueFull")));
    }
    bool MapSharedTimestamp(long capturedAt,ref TimeSpan time)
    {
        if(stopping&&capturedAt>stopAt)return false;
        while(cameraPauses.TryPeek(out var pause))
        {
            if(capturedAt<=pause.Started)
            {
                time=pause.Elapsed-Stopwatch.GetElapsedTime(capturedAt,pause.Started);
                return true;
            }
            if(pause.Resumed is not long resumed||capturedAt<resumed)return false;
            cameraPauses.Dequeue();
        }
        if(stopping)time=endTime-Stopwatch.GetElapsedTime(capturedAt,stopAt);
        else if(resumeAt!=0)time=resumeTime+Stopwatch.GetElapsedTime(resumeAt,capturedAt);
        return true;
    }
    bool CapturedWithInput(long capturedAt)
    {
        while(cameraOffIntervals.TryPeek(out var off))
        {
            if(capturedAt<off.Started)return true;
            if(off.Resumed is not long at||capturedAt<at)return false;
            cameraOffIntervals.Dequeue();
        }
        return true;
    }
    async Task FlushBlanksBefore(long capturedAt)
    {
        while(!cancel.IsCancellationRequested)
        {
            lock(gate)
            {
                while(pendingBlanks.TryPeek(out var blank)&&blank.Timestamp<capturedAt)
                {
                    if(!QueueBlank(blank.Elapsed))break;
                    pendingBlanks.Dequeue();
                }
                if(!pendingBlanks.TryPeek(out var pending)||pending.Timestamp>=capturedAt)return;
            }
            if(!await queue.Writer.WaitToWriteAsync(cancel.Token).ConfigureAwait(false))return;
        }
    }
    async Task Capture()
    {
        try
        {
            var options=WebcamEffectOptions.From(settings);
            var shared=source as IWebcamSharedFrames;
            int frameBytes=checked(source.Width*source.Height*4);
            bool effects=options.Blur>0||options.Mosaic>0;
            byte[]? discard=null;
            while(!cancel.IsCancellationRequested)
            {
                long pauseEpoch,inputEpoch;
                bool captureImage;
                lock(gate)
                {
                    pauseEpoch=pauseVersion;inputEpoch=inputVersion;
                    captureImage=inputEnabled&&(!paused||shared is not null)&&(!stopping||drainAtStop);
                }
                // Discarded input stays private to the read loop. The writer
                // and preview only receive independently owned pixels.
                byte[]? pixels=null;
                long capturedAt;
                using var frame=shared is null?null:await shared.ReadRecordingFrame(cancel.Token).ConfigureAwait(false);
                if(shared is not null)captureImage=frame is {Pixels.Length:>0};
                using var working=captureImage&&(shared is null||effects)?RentFrame():null;
                var pixelOwner=working??(captureImage?frame:null);
                if(shared is not null)
                {
                    capturedAt=frame?.CapturedAt??Stopwatch.GetTimestamp();
                    if(captureImage)
                    {
                        pixels=pixelOwner!.Pixels;
                        if(working is not null)frame!.Pixels.AsSpan().CopyTo(pixels);
                    }
                    if(frame is not null)await FlushBlanksBefore(capturedAt).ConfigureAwait(false);
                }
                else
                {
                    pixels=working?.Pixels??(discard??=new byte[frameBytes]);
                    await source.Read(pixels,cancel.Token).ConfigureAwait(false);
                    capturedAt=Stopwatch.GetTimestamp();
                }
                Interlocked.Exchange(ref lastFrame,capturedAt);
                lock(gate){if(stopping&&!drainAtStop||shared is null&&(paused||pauseEpoch!=pauseVersion||inputEpoch!=inputVersion))continue;}
                var clock=Volatile.Read(ref timeline);
                TimeSpan timestamp=clock?.Invoke()??TimeSpan.Zero;
                if(captureImage)
                {
                    if(pixels is null)continue;
                    // Use the camera-read time within this running segment,
                    // rather than the time when the subscriber caught up.
                    if(clock is not null)timestamp-=Stopwatch.GetElapsedTime(capturedAt);
                }
                if(captureImage&&effects)WebcamEffects.Apply(pixels!,source.Width,source.Height,options);
                while(!cancel.IsCancellationRequested)
                {
                    lock(gate)
                    {
                        var opening=clock is null&&captureImage?firstFrameWindow?.Invoke():null;
                        if(accepting&&opening is not null&&capturedAt>=opening.Earliest)timestamp=opening.TimeAt(capturedAt);
                        if(captureImage&&shared is not null)
                        {
                            if(!CapturedWithInput(capturedAt)||!MapSharedTimestamp(capturedAt,ref timestamp))break;
                        }
                        else if(paused||pauseEpoch!=pauseVersion||inputEpoch!=inputVersion||stopping||inputEnabled&&shared is not null)break;
                        if(captureImage&&inputEnabled&&!accepting&&!stopping)
                        {
                            SetLatestPixels(pixels,pixelOwner);
                            if(opening is not null&&capturedAt>=opening.Earliest&&!ReferenceEquals(initialFrame?.Window,opening))
                            {
                                ClearInitial();
                                initialFrame=(pixels!,capturedAt,opening,pixelOwner?.Retain());
                            }
                        }
                        ready.TrySetResult();
                        bool beforeInputChange=(shared is null||!captureImage)&&timestamp<inputChangedAt;
                        if(!accepting&&!stopping||beforeInputChange||timestamp<=lastQueuedAt)break;
                        bool draining=stopping||pauseEpoch!=pauseVersion||paused||inputEpoch!=inputVersion||!inputEnabled||
                            PadFromZero&&RecordedFrames<2;
                        bool ownsPixels=working is not null;
                        if(QueueFrame(captureImage?pixels!:Black,timestamp,blank:!captureImage,draining,ownsPixels,pixelOwner))break;
                        if(!captureImage)break;
                        if(!draining)throw new IOException(L.T("webcam.queueFull"));
                    }
                    if(!await queue.Writer.WaitToWriteAsync(cancel.Token).ConfigureAwait(false))break;
                }
            }
        }
        catch(ChannelClosedException e)when(drainAtStop&&e.InnerException is null)
        {
            if(!cancel.IsCancellationRequested)await FlushBlanksBefore(long.MaxValue).ConfigureAwait(false);
        }
        catch(Exception e){if(!cancel.IsCancellationRequested)Fail(e);}
        finally{queue.Writer.TryComplete();}
    }
    async Task Write()
    {
        WebcamLiveFrame? lastOwner=null;
        try
        {
            var pipe=new RawVideoPipe(encoder.StandardInput.BaseStream,source.Width,source.Height,source.Fps);byte[]? last=null;TimeSpan lastTime=TimeSpan.Zero;
            void WriteFrame(byte[] pixels,TimeSpan time){pipe.Frame(pixels,time);Interlocked.Increment(ref written);}
            var fixedTimeline=OutputContainer=="avi"?new FixedFrameTimeline(source.Fps,WriteFrame):null;
            await foreach(var frame in queue.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    if(fixedTimeline is not null)fixedTimeline.WriteBefore(frame.Time,last??frame.Pixels);
                    else WriteFrame(frame.Pixels,frame.Time);
                }
                catch{frame.Owner?.Dispose();throw;}
                lastOwner?.Dispose();lastOwner=frame.Owner;
                last=frame.Pixels;lastTime=frame.Time;
            }
            TimeSpan ending;lock(gate)ending=endTime;
            if(last is not null)
            {
                if(fixedTimeline is not null)fixedTimeline.Finish(ending,last);
                else if(VfrVideoTiming.NeedsEndFrame(ending-lastTime,source.Fps,OutputContainer=="mp4"))pipe.Frame(last,ending);
            }
        }
        catch(Exception e){Fail(e);throw;}
        finally
        {
            lastOwner?.Dispose();
            while(queue.Reader.TryRead(out var remaining))remaining.Owner?.Dispose();
            try{encoder.StandardInput.Close();}catch{}
        }
    }
    void Fail(Exception e)
    {
        lock(gate){if(failure is not null||disposed)return;failure=e;accepting=false;SetLatestPixels(null);ClearInitial();}
        ready.TrySetException(e);cancel.Cancel();source.Dispose();queue.Writer.TryComplete();_=Task.Run(()=>Failed?.Invoke(e));
    }
    void CheckHealth(object? ignored)
    {
        if(cancel.IsCancellationRequested)return;
        try
        {
            if(ready.Task.IsCompletedSuccessfully&&
                WebcamFrameHub.CaptureStalled(source is IWebcamSharedFrames shared?shared.LastCaptureAt:Interlocked.Read(ref lastFrame),WebcamFrameHub.CaptureRate(source)))
                throw new IOException(L.T("webcam.disconnected"));
            if(encoder.HasExited)throw new IOException(L.T("webcam.encoderFailed"));
            if(StorageSpace.AtLimit(readSpace(Folder(settings)),settings.StopFreeSpaceMB))throw new IOException(L.T("storage.stopped",settings.StopFreeSpaceMB));
            var clock=Volatile.Read(ref timeline);
            if(clock is not null)
            {
                var elapsed=clock();
                lock(gate)if(accepting&&!paused&&!stopping)TrackRecoveryTime(elapsed);
            }
        }
        catch(Exception e){Fail(e);}
    }
    public void ThrowIfFailed(){lock(gate)if(failure is not null)throw new IOException(L.T("webcam.recordFailed"),failure);}
    public Task<WebcamRecordingResult> StopAsync()=>StopAsync(null,null);
    internal Task<WebcamRecordingResult> StopAsync(AudioCaptureSession? audio,Task? audioStopped,RecordingPauseBoundary? boundary=null)
    {
        var clock=Volatile.Read(ref timeline);var ending=boundary?.Elapsed??clock?.Invoke()??TimeSpan.Zero;
        long cutoff=boundary?.Timestamp??Stopwatch.GetTimestamp();
        lock(gate)
        {
            if(finish is not null)return finish;
            stopping=true;accepting=false;endTime=ending;stopAt=cutoff;
            TrackRecoveryTime(endTime,ending:true);
            if(source is IWebcamSharedFrames shared)
            {
                drainAtStop=true;
                shared.CompleteForStop();
            }
            return finish=Task.Run(()=>Finish(audio,audioStopped));
        }
    }
    void TrackRecoveryTime(TimeSpan time,bool blank=false,bool ending=false)
    {
        if(recoveryTimeline is not {} journal)return;
        if(blank)unwrittenOffTimes.Enqueue(time);
        try
        {
            while(unwrittenOffTimes.TryPeek(out var off))
            {
                journal.Track(off,blank:true);
                unwrittenOffTimes.Dequeue();
            }
            if(!blank)journal.Track(time);
        }
        catch(Exception error)when(error is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {RememberTimelineWarning(error,ending?"webcam.recoveryTimelineWriteFailed":"webcam.recoveryTimelineRecordWarning");}
    }

    void RememberTimelineWarning(Exception error,string key="webcam.recoveryTimelineWriteFailed")=>
        Interlocked.CompareExchange(ref recoveryTimelineWarning,"\n"+L.T(key,error.Message),null);

    void CloseRecoveryTimeline()
    {
        try{Interlocked.Exchange(ref recoveryTimeline,null)?.Dispose();}
        catch(Exception error)when(error is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {RememberTimelineWarning(error);}
    }
    async Task<WebcamRecordingResult> Finish(AudioCaptureSession? audio,Task? audioStopped)
    {
        using var staged=new StagedRecordingOutput(output);
        try
        {
            await watchdog.DisposeAsync();
            CloseRecoveryTimeline();
            if(drainAtStop)await captureTask.WaitAsync(TimeSpan.FromSeconds(30));
            cancel.Cancel();source.Dispose();
            await captureTask.WaitAsync(TimeSpan.FromSeconds(5));
            queue.Writer.TryComplete();await writeTask.WaitAsync(TimeSpan.FromSeconds(30));await encoder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            if(encoder.ExitCode!=0)throw new IOException(await encoderLog);if(written==0)throw new IOException(L.T("webcam.noFrames"));
            if(firstFrameWindow is not null&&!wroteCameraImage&&failure is null)
                return new(null,L.T("webcam.stoppedBeforeFirstFrame"),
                    RecordingTemporaryFiles.Cleanup([SourcePath,TimelinePath])+recoveryTimelineWarning);
            if(audioStopped is not null)await audioStopped.ConfigureAwait(false);
            using var tools=ToolPaths.Use(settings);
            var args=new List<string>{"-hide_banner","-v","error","-nostdin","-n","-i",SourcePath};
            var tracks=audio?.Tracks??Array.Empty<RecordingAudioTrack>();
            bool includeAudio=audio?.HasRecordedInput==true&&tracks.Count>0;
            if(includeAudio)RecordingAudioTrack.AddInputs(args,tracks,videoContainer:OutputContainer);
            args.AddRange(["-map","0:v:0","-c:v","copy"]);
            if(!includeAudio)args.Add("-an");
            else if(tracks.Count==1&&tracks[0].CanCopy(OutputContainer))args.AddRange(["-map","1:a:0","-c:a","copy"]);
            else
            {
                RecordingAudioTrack.MapPcm(args,tracks,first:1,output:audio!.OutputLayout,sampleRate:settings.SampleRate);
                args.AddRange(AudioEncodingOptions.Build(settings,audio.OutputLayout));
            }
            if(OutputContainer=="mp4")
            {
                args.AddRange(["-video_track_timescale","90000"]);
                if(settings.Mp4FastStart)args.AddRange(["-movflags","+faststart"]);
            }
            if(OutputContainer=="avi")
            {
                args.AddRange(["-r",FrameRate.ToString(),"-bsf:v","h264_mp4toannexb"]);
                // Audio encoder priming must not shift the video by an AVI frame.
                if(includeAudio)args.AddRange(["-avoid_negative_ts","disabled"]);
            }
            if(VfrVideoTiming.Supports(OutputContainer))VfrVideoTiming.Apply(args,OutputContainer,endTime);
            args.AddRange(["-f",Muxer(OutputContainer),staged.Path]);
            var result=await FinalRecordingMux.Run(args);if(result.Code!=0)throw new IOException(result.Log);
            await FinalRecordingMux.RequireVideo(staged.Path);
            string path=staged.Commit();
            string cleanupWarning=RecordingTemporaryFiles.Cleanup([SourcePath,TimelinePath,..audio?.TemporaryPaths??Array.Empty<string>()]);
            return new(path,failure?.Message,cleanupWarning+recoveryTimelineWarning);
        }
        catch(Exception e)
        {
            cancel.Cancel();source.Dispose();
            try{if(!encoder.HasExited)encoder.Kill();}catch{}
            // WebcamOnlySession reports the camera and audio sources together.
            string preserved=audio is null?RecordingTemporaryFiles.Preserved("ui.156",RecoveryPaths):"";
            return new(null,(failure?.Message??e.Message)+preserved);
        }
        finally{output.Dispose();}
    }
    public void Dispose()
    {
        lock(gate){if(disposed)return;disposed=true;accepting=false;stopping=true;SetLatestPixels(null);ClearInitial();}
        watchdog.Dispose();cancel.Cancel();source.Dispose();queue.Writer.TryComplete();try{if(!encoder.HasExited)encoder.Kill();}catch{}
        _=Task.Run(async()=>{try{await Task.WhenAll(captureTask,writeTask);}catch{}finally{workBuffers.Clear();CloseRecoveryTimeline();fpsOverlay.Dispose();textRenderer?.Dispose();encoder.Dispose();cancel.Dispose();output.Dispose();if(Volatile.Read(ref timeline) is null){try{File.Delete(SourcePath);}catch{}}}});
    }
}
