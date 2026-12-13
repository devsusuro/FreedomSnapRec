namespace FreedomSnapRec;
internal sealed record WebcamOpeningWindow(long Earliest,RecordingPauseBoundary Clock)
{
    internal TimeSpan TimeAt(long stamp)=>Clock.Elapsed+System.Diagnostics.Stopwatch.GetElapsedTime(Clock.Timestamp,stamp);
}
internal interface IWebcamInputControl
{
    bool CanSetWebcamInput{get;}
    string? WebcamFailure=>null;
    void SetWebcamInput(bool enabled);
}

// Camera preparation never gates the screen clock. Underlying camera commands are
// serialized, but no screen-clock callback runs while the command lock is held.
internal sealed class LiveWebcamCompanion:IDisposable
{
    readonly object commands=new();readonly Settings settings;readonly string stem;
    readonly Func<Settings,IWebcamFrames>? factory;readonly Action<string> notify;
    IWebcamRecording? camera;bool enabled,requested,opening,paused,stopped,begun,faulted;string? warning;
    bool overlayComposited;
    RecordingPauseBoundary openingClock;
    WebcamOpeningWindow? firstFrameWindow;
    Func<TimeSpan>? clock;long stateVersion;Task<WebcamRecordingResult>? stopping;
    internal LiveWebcamCompanion(Settings settings,string stem,Func<Settings,IWebcamFrames>? factory,Action<string> notify)
    {
        this.settings=settings.Snapshot();this.settings.Webcam=true;this.stem=stem;this.factory=factory;this.notify=notify;
        requested=enabled=settings.Webcam;if(enabled)Prepare();
    }
    internal string? Failure{get{lock(commands)return faulted?warning:null;}}
    internal bool Ready{get{lock(commands)return camera is not null&&!faulted;}}
    internal bool Enabled{get{lock(commands)return enabled;}}
    internal long Version
    {
        get{lock(commands)return(stateVersion<<32)^(enabled&&!faulted&&camera is WebcamOverlayRecording overlay?overlay.Version:0);}
    }
    void Prepare()
    {
        if(opening||camera is not null||stopped)return;opening=true;
        _=Task.Run(()=>
        {
            IWebcamRecording? created=null;
            try
            {
                created=(settings.WebcamSaveMode=="Separate"
                    ?WebcamRecording.PrepareCompanion(settings,stem,factory,()=>Volatile.Read(ref firstFrameWindow))
                    :WebcamCompanion.Prepare(settings,stem,factory))??throw new IOException(L.T("webcam.noFrames"));
                lock(commands)
                {
                    opening=false;
                    if(stopped){created.Dispose();return;}
                    camera=created;faulted=false;created.Failed+=Failed;
                    if(created is WebcamRecording separate){separate.PadFromZero=clock is not null;separate.SetEnabled(enabled,TimeSpan.Zero);}
                    else if(created is WebcamOverlayRecording overlay)overlay.SetEnabled(enabled);
                    StartIfReady();stateVersion++;
                }
            }
            catch(Exception error)
            {
                lock(commands){opening=false;if(created is not null&&camera!=created)created.Dispose();}
                Failed(error);
            }
        });
    }
    void StartIfReady()
    {
        if(stopped||begun||camera is null||clock is null)return;
        camera.Begin(clock);camera.SetPaused(paused);begun=true;
    }
    internal void Begin(Func<TimeSpan> masterClock)
    {
        try
        {
            lock(commands)
            {
                clock=masterClock;
                openingClock=new(System.Diagnostics.Stopwatch.GetTimestamp(),TimeSpan.Zero);
                UpdateFirstFrameBoundary(openingClock.Timestamp);
                StartIfReady();
            }
        }
        catch(Exception error){Failed(error);}
    }
    internal void SetPaused(bool value,TimeSpan time=default,long? boundary=null)
    {
        try
        {
            lock(commands)
            {
                if(paused!=value)
                {
                    paused=value;
                    long at=boundary??System.Diagnostics.Stopwatch.GetTimestamp();
                    if(!value)openingClock=new(at,time);
                    UpdateFirstFrameBoundary(at);
                }
                if(camera is WebcamRecording separate)separate.SetPaused(value,time,boundary);
                else camera?.SetPaused(value);
            }
        }
        catch(Exception error){Failed(error);}
    }
    internal void SetEnabled(bool value,TimeSpan time,long? boundary=null)
    {
        long at=boundary??System.Diagnostics.Stopwatch.GetTimestamp();
        lock(commands)
        {
            if(stopped)throw new InvalidOperationException(L.T("webcam.toggleUnavailable"));
            if(value&&faulted&&camera is WebcamRecording)throw new IOException(L.T("webcam.separateFailed"));
            if(value&&faulted&&camera is not null){camera.Dispose();camera=null;begun=false;faulted=false;}
            if(enabled!=value){enabled=value;UpdateFirstFrameBoundary(at);}
            requested|=value;stateVersion++;
            if(camera is WebcamRecording separate)separate.SetEnabled(value,time,at);
            else if(camera is WebcamOverlayRecording overlay)overlay.SetEnabled(value);
            if(value)Prepare();
        }
    }
    void UpdateFirstFrameBoundary(long at)=>Volatile.Write(ref firstFrameWindow,
        enabled&&!paused&&clock is not null?new WebcamOpeningWindow(at,openingClock):null);
    void Failed(Exception error)
    {
        bool announce;
        lock(commands){if(stopped)return;announce=!faulted;faulted=true;warning=error.Message;stateVersion++;}
        if(announce)notify(L.T("webcam.screenContinues",error.Message));
    }
    internal bool UseGpuRaster(Action<byte[],Rectangle,long> use)
    {
        WebcamOverlayRecording? overlay;lock(commands)overlay=!stopped&&enabled&&!faulted?camera as WebcamOverlayRecording:null;
        if(overlay is null)return false;
        try{overlay.ThrowIfFailed();}catch(Exception error){Failed(error);return false;}
        return overlay.UseRaster(use);
    }
    internal bool Composite(byte[] pixels)
    {
        WebcamOverlayRecording? overlay;
        lock(commands)overlay=!stopped&&enabled&&!faulted?camera as WebcamOverlayRecording:null;
        if(overlay is null)return false;
        try{return overlay.Composite(pixels);}
        catch(Exception error){Failed(error);return false;}
    }
    internal bool CompositeHdr(byte[] pixels,double whiteNits)
    {
        WebcamOverlayRecording? overlay;
        lock(commands)overlay=!stopped&&enabled&&!faulted?camera as WebcamOverlayRecording:null;
        if(overlay is null)return false;
        try{return overlay.CompositeHdr(pixels,whiteNits);}
        catch(Exception error){Failed(error);return false;}
    }
    internal void MarkOverlayComposited()
    {
        if(!Volatile.Read(ref overlayComposited))Volatile.Write(ref overlayComposited,true);
    }
    internal string? MissingOverlayWarning
    {
        get
        {
            lock(commands)return enabled&&settings.WebcamSaveMode=="Overlay"&&!Volatile.Read(ref overlayComposited)
                ?L.T("webcam.overlayMissing"):null;
        }
    }
    internal WebcamOverlayFrame? FreezeOverlay()
    {
        lock(commands)
            return !stopped&&enabled&&!faulted&&camera is WebcamOverlayRecording overlay?overlay.FreezeRaster():null;
    }
    internal Task<WebcamRecordingResult> StopAsync(RecordingPauseBoundary? boundary=null)
    {
        IWebcamRecording? value;string? stopWarning;TaskCompletionSource<WebcamRecordingResult> completion;
        lock(commands)
        {
            if(stopping is not null)return stopping;
            stopped=true;value=camera;
            stopWarning=warning;
            if(value is null&&stopWarning is null&&requested&&settings.WebcamSaveMode=="Separate")
                stopWarning=L.T("webcam.stoppedBeforeFirstFrame");
            completion=new(TaskCreationOptions.RunContinuationsAsynchronously);stopping=completion.Task;
        }
        _=Finish();return stopping;
        async Task Finish()
        {
            try
            {
                var result=value switch
                {
                    WebcamRecording separate=>await separate.StopAsync(null,null,boundary).ConfigureAwait(false),
                    null=>new WebcamRecordingResult(null,stopWarning),
                    _=>await value.StopAsync().ConfigureAwait(false)
                };
                completion.TrySetResult(result);
            }
            catch(Exception error){completion.TrySetResult(new(null,error.Message));}
        }
    }
    public void Dispose(){lock(commands){stopped=true;camera?.Dispose();}}
}
