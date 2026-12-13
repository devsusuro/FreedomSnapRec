using ScreenRecorderLib;
using System.Diagnostics;

namespace FreedomSnapRec;
public sealed class RecordingSession : IRecordingSession, IAudioInputControl, IAudioGainControl, ICursorCaptureControl, IWebcamInputControl, ITextOverlayControl
{
    DirectRecordingSession? overlaySession;
    Recorder? recorder;
    RecordingSourceBase? cursorSource;
    readonly object dynamicGate=new();
    Rectangle captureMonitor;
    Size captureSize;
    readonly object moveGate=new();
    Rectangle? pendingArea;
    bool applyingMove;
    AudioCaptureSession? audio;
    LiveWebcamCompanion? webcam;Task<WebcamRecordingResult>? webcamStop;TimeSpan webcamStartOffset;
    TimeSpan WebcamElapsed=>TimeSpan.FromTicks(Math.Max(0,elapsed.Elapsed.Ticks-webcamStartOffset.Ticks));
    readonly Func<Settings,IWebcamFrames>? webcamFactory;
    readonly Func<DirectRecordingSession.IFrameSource>? overlaySourceFactory;
    readonly Func<Settings,string,AudioCaptureSession> audioFactory;
    internal string FinalizationLog{get;private set;}="";
    Task? audioStop;
    double audioLeadSeconds;
    bool firstRecordingStatus;int finishing;
    readonly Stopwatch elapsed=new();
    public TimeSpan Elapsed => overlaySession?.Elapsed??elapsed.Elapsed;
    Settings settings;
    string rawPath="";
    bool active;public bool Active { get=>overlaySession?.Active??active; private set=>active=value; }
    bool paused;public bool Paused { get=>overlaySession?.Paused??paused; private set=>paused=value; }
    bool finalizing;public bool Finalizing { get=>overlaySession?.Finalizing??finalizing; private set=>finalizing=value; }
    public int Frames => overlaySession?.Frames??recorder?.CurrentFrameNumber??0;
    public event Action<string>? Message;
    public event Action<bool,string>? Completed;
    public static string Ffmpeg => ToolPaths.Ffmpeg;
    public RecordingSession(Settings settings):this(settings,(s,p)=>new AudioCaptureSession(s,p)){}
    internal RecordingSession(Settings settings,Func<Settings,string,AudioCaptureSession> audioFactory,Func<Settings,IWebcamFrames>? webcamFactory=null,Func<DirectRecordingSession.IFrameSource>? overlaySourceFactory=null){this.overlaySourceFactory=overlaySourceFactory;this.webcamFactory=webcamFactory;this.settings=settings;this.audioFactory=audioFactory;}
    OutputName? outputName;
    public void Start()
    {
        if(Active||Finalizing)return;
        if(settings.Mode!="소리만")
        {
            overlaySession?.Dispose();overlaySession=new DirectRecordingSession(settings,overlaySourceFactory??(()=>DirectRecordingSession.CreateFrameSource(settings)),audioFactory,webcamFactory);
            overlaySession.Message+=text=>Message?.Invoke(text);overlaySession.Completed+=(ok,text)=>{FinalizationLog=overlaySession.FinalizationLog;Completed?.Invoke(ok,text);};
            try{overlaySession.Start();}catch{overlaySession.Dispose();overlaySession=null;throw;}return;
        }
        using var tools=ToolPaths.Use(settings);
        try{StartCore();}catch{if(!Active&&!Finalizing){recorder?.Dispose();recorder=null;webcam?.Dispose();audio?.Dispose();audio=null;outputName?.Dispose();outputName=null;}throw;}
    }
    void StartCore()
    {
        if(Active||Finalizing) return;
        if(LosslessOptions.IsLossless(settings.Codec)&&settings.Mode!="소리만"&&settings.CaptureTarget!="Audio")throw new InvalidOperationException(L.T("lossless.required"));
        ToolPaths.EnsureAvailable(settings);X265Availability.CheckAudioStart(settings);X265Availability.Ensure(settings);AudioEncodingOptions.Validate(settings);
        if(settings.AudioCodec=="MP3" && settings.SampleRate<32000 && settings.Bitrate>160)throw new InvalidOperationException(L.T("ui.124"));
        if(settings.Mode!="화면만"&&!settings.SystemAudio&&!settings.Microphone)throw new InvalidOperationException(L.T("ui.125"));
        bool window=settings.CaptureTarget=="Window"&&settings.Mode!="소리만";
        if(window)settings.Area=WindowCapture.Prepare(settings);
        if(!window&&settings.Mode!="소리만"&&settings.CaptureDisplay.Length>0)
        {
            var chosen=Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==settings.CaptureDisplay)??throw new InvalidOperationException(L.T("ui.126"));
            settings.Area=chosen.Bounds;
        }
        var area=settings.Area;
        var monitor=Screen.AllScreens.FirstOrDefault(x=>x.Bounds.Contains(area));
        if(!window&&settings.Mode!="소리만" && monitor is null)throw new InvalidOperationException(L.T("ui.127"));
        if(settings.Mode!="소리만"&&(area.Width%2!=0||area.Height%2!=0))throw new InvalidOperationException(L.T("ui.128"));
        KeyframeOptions.Validate(settings);
        Directory.CreateDirectory(settings.OutputFolder);
        string extension=settings.Mode=="소리만"?(AudioEncodingOptions.AudioOnlyExtension(settings.AudioCodec)):"."+settings.Container;
        outputName=CaptureFileNames.ReserveRecording(settings,extension);
        rawPath=settings.Mode=="소리만"?"":outputName.Stem+".source.mp4";
        if(settings.Mode!="소리만")webcam=new LiveWebcamCompanion(settings,outputName.Stem,webcamFactory,text=>Message?.Invoke(text));
        audio=audioFactory(settings,outputName.Stem+".source");audio.Failed+=error=>Stop();
        if(settings.Mode=="소리만")
        {
            try{audio!.Start();elapsed.Restart();Active=true;Paused=false;Message?.Invoke("Recording");return;}
            catch{audio?.Dispose();audio=null;throw;}
        }
        RecordingSourceBase source=window?new WindowRecordingSource(new IntPtr(settings.CaptureWindowHandle)){IsCursorCaptureEnabled=settings.Cursor,IsBorderRequired=false,IsVideoCaptureEnabled=true}:new DisplayRecordingSource(monitor!.DeviceName){IsCursorCaptureEnabled=settings.Cursor,RecorderApi=settings.CaptureApi=="WindowsGraphicsCapture"?RecorderApi.WindowsGraphicsCapture:RecorderApi.DesktopDuplication,IsVideoCaptureEnabled=true,IsBorderRequired=false};
        cursorSource=source;captureMonitor=(monitor??Screen.PrimaryScreen!).Bounds;captureSize=area.Size;
        var options=RecorderOptions.Default;
        options.LogOptions.IsLogEnabled=true;
        options.LogOptions.LogFilePath=rawPath+".log";
        options.LogOptions.LogSeverityLevel=LogLevel.Warn;
        options.SourceOptions.RecordingSources.Add(source);
        options.OutputOptions.IsVideoCaptureEnabled=settings.Mode!="소리만";
        // Keep the capture canvas at monitor size; SourceRect determines the fixed
        // encoded dimensions. OutputFrameSize would shrink the canvas before cropping.
        if(window)options.OutputOptions.OutputFrameSize=new ScreenSize(area.Width,area.Height);
        else options.OutputOptions.SourceRect=new ScreenRect(area.X-monitor!.Bounds.X,area.Y-monitor.Bounds.Y,area.Width,area.Height);
        options.VideoEncoderOptions.Framerate=settings.Fps;
        options.VideoEncoderOptions.Quality=QualityOptions.WindowsQuality(settings.Quality);
        options.VideoEncoderOptions.IsFixedFramerate=settings.FixedFps;
        options.VideoEncoderOptions.IsHardwareEncodingEnabled=settings.Hardware;
        options.VideoEncoderOptions.IsMp4FastStartEnabled=false;
        options.VideoEncoderOptions.Encoder=settings.Codec=="HEVC"?new H265VideoEncoder():new H264VideoEncoder();
        // Keep the known working video path; native AAC sink negotiation is no longer involved.
        options.AudioOptions.IsAudioEnabled=false;
        recorder=Recorder.CreateRecorder(options);
        recorder.OnRecordingFailed+=async(s,e)=>
        {
            if(Interlocked.Exchange(ref finishing,1)!=0)return;
            elapsed.Stop();Active=false;Finalizing=true;
            try{if(audio is not null)await (audioStop??=audio.StopAsync());}catch{}
            webcamStop??=webcam?.StopAsync();var camera=webcamStop is null?null:await webcamStop;
            outputName?.Dispose();outputName=null;Finalizing=false;
            string log=File.Exists(rawPath+".log")?L.T("ui.129")+rawPath+".log":"";
            Completed?.Invoke(false,e.Error+log+PreservedSources("ui.156")+
                (camera?.Path is {} p?"\n"+p:"")+(camera?.Error is {} error?"\n"+error:""));
        };
        recorder.OnRecordingComplete+=async(s,e)=>await FinishAsync();
        recorder.OnStatusChanged+=(s,e)=>
        {
            if(e.Status==RecorderStatus.Recording)try{ApplyPendingArea();}catch(Exception ex){Message?.Invoke(L.T("ui.131")+ex.Message);}
            if(e.Status==RecorderStatus.Recording && audio is not null && !firstRecordingStatus)
            {
                firstRecordingStatus=true;
                webcamStartOffset=this.elapsed.Elapsed;try{webcam?.Begin(()=>WebcamElapsed);}catch(Exception error){Message?.Invoke(error.Message);_=Task.Run(Stop);return;}
                // Remove audio collected while the video engine was initializing. A late status
                // after pause/resume is not an initial clock marker and must not discard audio.
                double elapsed=audio.ElapsedSeconds;
                if(audio.Compressed)audio.BeginVideo();
                else if(elapsed<1 && !Paused)audioLeadSeconds=elapsed;
            }
            Message?.Invoke(e.Status.ToString());
        };
        Active=true;Paused=false;
        try { elapsed.Restart();audio?.Start(waitForVideo:true);recorder.Record(rawPath); } catch { elapsed.Stop();Active=false;recorder.Dispose();recorder=null;audio?.Dispose();audio=null;webcam?.Dispose();throw; }
    }
    public bool CanSetTextOverlay=>overlaySession?.CanSetTextOverlay==true;
    public void SetTextOverlay(bool enabled){if(overlaySession is null)throw new InvalidOperationException(L.T("text.unavailable"));overlaySession.SetTextOverlay(enabled);}
    public string? WebcamFailure=>overlaySession?.WebcamFailure??webcam?.Failure;
    public bool CanSetWebcamInput=>overlaySession?.CanSetWebcamInput??Active&&!Finalizing&&webcam is not null;
    public void SetWebcamInput(bool enabled){if(overlaySession is {} overlay){overlay.SetWebcamInput(enabled);return;}if(!CanSetWebcamInput)throw new InvalidOperationException(L.T("webcam.toggleUnavailable"));webcam!.SetEnabled(enabled,WebcamElapsed);}
    public bool CanSetAudioGain(bool microphone)=>overlaySession?.CanSetAudioGain(microphone)??CanSetAudioInput(microphone);
    public void SetAudioGain(bool microphone,int percent)
    {
        if(overlaySession is {} overlay){overlay.SetAudioGain(microphone,percent);return;}
        if(!CanSetAudioGain(microphone))throw new InvalidOperationException(L.T("audio.toggleUnavailable"));
        audio!.SetGain(microphone,percent);
    }
    public bool CanSetAudioInput(bool microphone)=>overlaySession?.CanSetAudioInput(microphone)??Active&&!Finalizing&&audio?.CanSetInput(microphone)==true;
    public bool CanSetCursorCapture=>overlaySession?.CanSetCursorCapture??Active&&!Finalizing&&recorder is not null&&cursorSource is not null&&settings.Mode!="소리만";
    public Task SetCursorCaptureAsync(bool enabled)
    {
        if(overlaySession is {} overlay)return overlay.SetCursorCaptureAsync(enabled);
        SetCursorCapture(enabled);return Task.CompletedTask;
    }
    public void SetCursorCapture(bool enabled)
    {
        if(overlaySession is {} overlay){overlay.SetCursorCapture(enabled);return;}
        lock(dynamicGate)
        {
            if(!CanSetCursorCapture)throw new InvalidOperationException(L.T("cursor.unavailable"));
            bool previous=cursorSource switch{DisplayRecordingSource d=>d.IsCursorCaptureEnabled,WindowRecordingSource w=>w.IsCursorCaptureEnabled,_=>false};
            void Set(bool value){if(cursorSource is DisplayRecordingSource d)d.IsCursorCaptureEnabled=value;else if(cursorSource is WindowRecordingSource w)w.IsCursorCaptureEnabled=value;}
            try
            {
                Set(enabled);
                if(!recorder!.GetDynamicOptionsBuilder().SetUpdatedRecordingSource(cursorSource!).SetDynamicMouseOptions(new DynamicMouseOptions{IsMousePointerEnabled=enabled}).Apply())throw new IOException(L.T("cursor.unavailable"));
            }
            catch{Set(previous);throw;}
        }
    }
    public void SetAudioInput(bool microphone,bool enabled)
    {
        if(overlaySession is {} overlay){overlay.SetAudioInput(microphone,enabled);return;}
        if(!CanSetAudioInput(microphone))throw new InvalidOperationException(L.T("audio.toggleUnavailable"));
        audio!.SetInputEnabled(microphone,enabled);
    }
    public void SetFpsDisplayMode(int mode)=>overlaySession?.SetFpsDisplayMode(mode);
    public void MoveArea(Rectangle area)
    {
        if(overlaySession is {} overlay){overlay.MoveArea(area);return;}
        if(settings.CaptureTarget=="Window")throw new InvalidOperationException(L.T("target.windowLocked"));
        if(!Active||Finalizing)throw new InvalidOperationException(L.T("ui.132"));
        if(settings.Mode=="소리만")return;
        CaptureMovement.Validate(area,captureSize,captureMonitor);
        lock(moveGate){pendingArea=area;}
        ApplyPendingArea();
    }
    void ApplyPendingArea()
    {
        Rectangle area;
        lock(moveGate)
        {
            if(applyingMove||pendingArea is not Rectangle next||recorder?.Status!=RecorderStatus.Recording||captureSize.IsEmpty)return;
            area=next;applyingMove=true;
        }
        bool applied=false;
        try
        {
            var output=new DynamicOutputOptions{SourceRect=new ScreenRect(area.X-captureMonitor.X,area.Y-captureMonitor.Y,captureSize.Width,captureSize.Height)};
            lock(dynamicGate)applied=recorder!.GetDynamicOptionsBuilder().SetDynamicOutputOptions(output).Apply();
            if(applied)lock(moveGate){if(pendingArea==area)pendingArea=null;}
        }
        catch{lock(moveGate){if(pendingArea==area)pendingArea=null;}throw;}
        finally
        {
            bool again;lock(moveGate){applyingMove=false;again=applied&&pendingArea is not null;}
            if(again)_=Task.Run(()=>{try{ApplyPendingArea();}catch(Exception e){Message?.Invoke(L.T("ui.131")+e.Message);}});
        }
    }
    public void TogglePause()
    {
        if(overlaySession is {} overlay){overlay.TogglePause();return;}
        if(!Active)return;
        Paused=!Paused;
        var boundary=audio?.SetRecordingPaused(Paused,elapsed)??RecordingPauseBoundary.Change(elapsed,Paused);
        if(Paused)recorder?.Pause();else recorder?.Resume();
        var cameraTime=TimeSpan.FromTicks(Math.Max(0,(boundary.Elapsed-webcamStartOffset).Ticks));
        webcam?.SetPaused(Paused,cameraTime,boundary.Timestamp);
    }
    public void Stop()
    {
        if(overlaySession is {} overlay){overlay.Stop();return;}
        if(!Active)return;
        Finalizing=true;Active=false;
        RecordingPauseBoundary boundary;
        if(audio is null)boundary=RecordingPauseBoundary.Change(elapsed,true);
        else audioStop=audio.StopRecording(elapsed,out boundary);
        var cameraTime=TimeSpan.FromTicks(Math.Max(0,(boundary.Elapsed-webcamStartOffset).Ticks));
        webcamStop??=webcam?.StopAsync(boundary with{Elapsed=cameraTime});
        if(recorder is not null)recorder.Stop();else _=FinishAsync();
    }
    string PreservedSources(string label)=>RecordingTemporaryFiles.Preserved(label,
        [rawPath,..audio?.TemporaryPaths??Array.Empty<string>()]);

    async Task FinishAsync()
    {
        if(Interlocked.Exchange(ref finishing,1)!=0)return;
        using var tools=ToolPaths.Use(settings);
        elapsed.Stop();Active=false;Finalizing=true;
        if(audio is not null)audioStop??=audio.StopAsync();
        webcamStop??=webcam?.StopAsync();Message?.Invoke(L.T("ui.133"));
        try
        {
            if(audio is not null)await (audioStop??=audio.StopAsync());
            var args=new List<string>{"-hide_banner","-nostdin","-n"};
            int inputIndex=0;bool includeAudio=audio?.HasRecordedInput==true;
            var tracks=includeAudio?audio!.Tracks:Array.Empty<RecordingAudioTrack>();
            bool video=rawPath.Length!=0;
            // Resampling a very short recording can produce a header without any audio packets.
            if(!video)args.AddRange(["-abort_on","empty_output_stream"]);
            double trim=video?audioLeadSeconds:0;
            if(video)
            {
                await WaitForReadableFile(rawPath);
                args.AddRange(new[]{"-i",rawPath});inputIndex++;
            }
            RecordingAudioTrack.AddInputs(args,tracks,trim,video?settings.Container:null);
            if(!video)args.Add("-vn");
            else
            {
                args.AddRange(new[]{"-map","0:v:0"});
                args.AddRange(VideoEncodingOptions.Build(settings));
            }
            if(!includeAudio)args.Add("-an");
            else if(tracks.Count==1&&tracks[0].CanCopy(video?settings.Container:null))
            {
                args.AddRange(new[]{"-map",$"{inputIndex}:a:0","-c:a","copy"});
            }
            else
            {
                RecordingAudioTrack.MapPcm(args,tracks,inputIndex,trimSeconds:trim,output:audio!.OutputLayout,sampleRate:settings.SampleRate);
                args.AddRange(AudioEncodingOptions.Build(settings,audio.OutputLayout));
            }
            Mp4OutputOptions.Add(args,settings);
            if(!video&&settings.AudioCodec=="PCM")args.AddRange(["-rf64","auto"]);
            if(video&&settings.Container=="avi")args.AddRange(new[]{"-fps_mode","cfr","-r",settings.Fps.ToString()});
            using var staged=new StagedRecordingOutput(outputName!);
            args.Add(staged.Path);
            var result=await FinalRecordingMux.Run(args);FinalizationLog=result.Log;
            if(result.Code!=0)throw new Exception(result.Log);
            if(video)await FinalRecordingMux.RequireVideo(staged.Path);
            string outputPath=staged.Commit();
            string cleanupWarning=RecordingTemporaryFiles.Cleanup([rawPath,..audio?.TemporaryPaths??Array.Empty<string>()]);
            var cam=webcamStop is null?null:await webcamStop;
            Finalizing=false;
            Completed?.Invoke(true,outputPath+cleanupWarning+(audio?.StopWarnings??string.Empty)+(cam?.Path is {} p?"\n"+L.T("webcam.saved",p):"")+(cam?.Error is {} error?"\n"+L.T("webcam.recordFailed")+" "+error:"")+(cam?.CleanupWarning??""));
        }
        catch(Exception e)
        {
            webcamStop??=webcam?.StopAsync();var cam=webcamStop is null?null:await webcamStop;
            Finalizing=false;
            Completed?.Invoke(false,L.T("ui.135")+e.Message+PreservedSources("ui.136")+
                (cam?.Path is {} p?"\n"+p:"")+(cam?.Error is {} error?"\n"+error:""));
        }
        finally{Finalizing=false;outputName?.Dispose();outputName=null;}
    }
    static async Task WaitForReadableFile(string path)
    {
        // Completion callbacks can precede release of the native exclusive file handle.
        for(int i=0;i<100;i++)
        {
            try{using var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);return;}
            catch(IOException) when(i<99){await Task.Delay(100);}
        }
    }
    public static async Task<(int Code,string Log)> RunFfmpeg(IEnumerable<string> args,int timeoutSeconds=0)
    {
        var info=new ProcessStartInfo(Ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
        foreach(var a in args)info.ArgumentList.Add(a);
        using var p=Process.Start(info)??throw new Exception(L.T("ui.137"));
        var stderr=p.StandardError.ReadToEndAsync();var stdout=p.StandardOutput.ReadToEndAsync();
        if(timeoutSeconds>0){try{await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(timeoutSeconds));}catch(TimeoutException){p.Kill();await p.WaitForExitAsync();throw new TimeoutException(L.T("ui.138"));}}
        else await p.WaitForExitAsync(); return(p.ExitCode,(await stderr)+(await stdout));
    }
    public void Dispose(){overlaySession?.Dispose();overlaySession=null;try{recorder?.Dispose();recorder=null;audio?.Dispose();audio=null;webcam?.Dispose();}finally{outputName?.Dispose();outputName=null;}}
}
