using System.Diagnostics;
namespace FreedomSnapRec;
internal sealed class WebcamOnlySession:IRecordingSession,IAudioInputControl,IAudioGainControl,IWebcamInputControl,ITextOverlayControl
{
    readonly Settings settings;readonly Func<Settings,IWebcamFrames>? cameraFactory;readonly Func<Settings,string,AudioCaptureSession> audioFactory;
    readonly object gate=new();readonly Stopwatch clock=new();WebcamRecording? camera;AudioCaptureSession? audio;Task? audioStop;Task<WebcamRecordingResult>? cameraStop;Task? finish;Exception? failure;bool disposed,started;
    string? webcamFailure;
    readonly CancellationTokenSource startupCancellation=new();
    public string? WebcamFailure=>Volatile.Read(ref webcamFailure);
    public bool Active{get;private set;}public bool Paused{get;private set;}public bool Finalizing{get;private set;}public int Frames=>camera?.RecordedFrames??0;
    public TimeSpan Elapsed{get{lock(gate)return clock.Elapsed;}}
    public event Action<string>? Message;public event Action<bool,string>? Completed;
    internal WebcamOnlySession(Settings settings,Func<Settings,IWebcamFrames>? cameraFactory=null,Func<Settings,string,AudioCaptureSession>? audioFactory=null)
    {
        this.settings=settings.Snapshot();this.cameraFactory=cameraFactory;this.audioFactory=audioFactory??((s,p)=>new AudioCaptureSession(s,p));
    }
    public void Start()=>StartAsync().GetAwaiter().GetResult();
    internal async Task StartAsync()
    {
        CancellationToken token;
        lock(gate)
        {
            if(started||disposed)throw new InvalidOperationException(L.T("ui.141"));
            started=true;token=startupCancellation.Token;
        }
        ToolPaths.EnsureAvailable(settings);settings.Webcam=true;settings.WebcamSaveMode="Separate";settings.Mode=settings.SystemAudio||settings.Microphone?"화면+소리":"화면만";
        if(!ContainerCodecPolicy.Formats.Contains(settings.Container))
            throw new InvalidOperationException(L.T("format.codecMismatch"));
        AudioEncodingOptions.Validate(settings);
        await X265Availability.PrepareAudio(settings).ConfigureAwait(false);
        try
        {
            var prepared=await WebcamRecording.PrepareAsync(settings,cameraFactory,token).ConfigureAwait(false);
            lock(gate)
            {
                if(disposed){prepared?.Dispose();throw new OperationCanceledException(token);}
                camera=prepared!;camera.Failed+=CameraFailed;
                string stem=Path.Combine(Path.GetDirectoryName(camera.OutputPath)!,Path.GetFileNameWithoutExtension(camera.OutputPath));
                audio=audioFactory(settings,stem+".source");audio.Failed+=Fail;
                audio.Start();clock.Restart();camera.Begin(()=>Elapsed);Active=true;Paused=false;
                if(failure is not null)throw failure;
            }
            Message?.Invoke(L.T("webcam.onlyStarted"));
        }
        catch{lock(gate){clock.Stop();Active=false;}audio?.Dispose();camera?.Dispose();throw;}
    }
    void CameraFailed(Exception error)
    {
        Volatile.Write(ref webcamFailure,error.Message);
        Fail(error);
    }
    void Fail(Exception e){lock(gate){if(disposed||failure is not null)return;failure=e;}Stop();}
    public void TogglePause()
    {
        lock(gate)
        {
            if(!Active)return;
            Paused=!Paused;
            var boundary=audio?.SetRecordingPaused(Paused,clock)??RecordingPauseBoundary.Change(clock,Paused);
            camera?.SetPaused(Paused,boundary.Elapsed,boundary.Timestamp);
        }
    }
    public void Stop()
    {
        lock(gate)
        {
            if(!Active)return;
            Active=false;Finalizing=true;
            audioStop=audio!.StopRecording(clock,out var boundary);
            cameraStop=camera!.StopAsync(audio,audioStop,boundary);
        }
        finish=Task.Run(Finish);
    }
    async Task Finish()
    {
        string? path=null;
        try
        {
            Message?.Invoke(L.T("ui.133"));var result=await cameraStop!;path=result.Path;await audioStop!;
            if(path is null)throw new IOException(result.Error??L.T("webcam.recordFailed"));
            string? error=failure?.Message??result.Error;
            Finalizing=false;Completed?.Invoke(error is null,path+result.CleanupWarning+(audio?.StopWarnings??string.Empty)+(error is null?"":"\n"+L.T("webcam.recordFailed")+" "+error));
        }
        catch(Exception e)
        {
            string preserved=RecordingTemporaryFiles.Preserved("ui.136",
                [..camera?.RecoveryPaths??Array.Empty<string>(),..audio?.TemporaryPaths??Array.Empty<string>()]);
            Finalizing=false;Completed?.Invoke(false,(path is null?"":path+"\n")+L.T("webcam.recordFailed")+" "+e.Message+preserved);
        }
    }
    public bool CanSetTextOverlay=>Active&&!Finalizing&&camera is not null;
    public void SetTextOverlay(bool enabled){if(!CanSetTextOverlay)throw new InvalidOperationException(L.T("text.unavailable"));camera!.SetTextOverlay(enabled);}
    public bool CanSetWebcamInput=>Active&&!Finalizing&&camera is not null;
    public void SetWebcamInput(bool enabled)
    {
        lock(gate)
        {
            if(!CanSetWebcamInput)throw new InvalidOperationException(L.T("webcam.toggleUnavailable"));
            var boundary=new RecordingPauseBoundary(Stopwatch.GetTimestamp(),clock.Elapsed);
            camera!.SetEnabled(enabled,boundary.Elapsed,boundary.Timestamp);
        }
    }
    public bool CanSetAudioInput(bool microphone)=>Active&&!Finalizing&&audio?.CanSetInput(microphone)==true;
    public void SetAudioInput(bool microphone,bool enabled){if(!CanSetAudioInput(microphone))throw new InvalidOperationException(L.T("audio.toggleUnavailable"));audio!.SetInputEnabled(microphone,enabled);}
    public bool CanSetAudioGain(bool microphone)=>CanSetAudioInput(microphone);
    public void SetAudioGain(bool microphone,int percent){if(!CanSetAudioGain(microphone))throw new InvalidOperationException(L.T("audio.toggleUnavailable"));audio!.SetGain(microphone,percent);}
    public void SetFpsDisplayMode(int mode)=>camera?.SetFpsDisplayMode(mode);
    public void MoveArea(Rectangle area)=>throw new InvalidOperationException(L.T("target.windowLocked"));
    public void Dispose()
    {
        lock(gate){if(disposed)return;disposed=true;clock.Stop();}
        startupCancellation.Cancel();startupCancellation.Dispose();
        camera?.Dispose();audio?.Dispose();
    }
}
