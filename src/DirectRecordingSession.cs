using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace FreedomSnapRec;
public sealed partial class DirectRecordingSession : IRecordingSession, IAudioInputControl, IAudioGainControl, ICursorCaptureControl, IWebcamInputControl, ITextOverlayControl
{
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_open(int x,int y,int w,int h,int method,int cursor,out IntPtr capture);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_open_window_client(IntPtr window,int x,int y,int w,int h,int cursor,out IntPtr capture);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_open_window(IntPtr window,int x,int y,int w,int h,int cursor,out IntPtr capture);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_read_state(IntPtr capture,[Out]byte[] pixels,int length,out Rectangle embedded);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_recording_read(IntPtr capture,[In,Out]byte[] pixels,int length,int slot,int reset,out Rectangle embedded);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern void rr_set_visible_crop(IntPtr capture,int x,int y,int width,int height);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_capture_resume(IntPtr capture,long timestamp,int discardCached);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern void rr_close(IntPtr capture);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_stage();
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_move(IntPtr capture,int x,int y);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_set_cursor(IntPtr capture,int enabled);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_window_clipped(IntPtr capture);
    internal interface IFrameSource : IDisposable
    {
        bool HasEmbeddedCursor=>false;
        bool WindowClipped=>false;
        int Read(byte[] pixels);
        void MoveTo(Point location);
        void ResumeCapture(long timestamp,bool discardedRead){}
    }
    internal interface IGameReadbackSource : IFrameSource
    {
        bool HasAsyncReadback{get;}
        bool ReadbackIdle{get;}
        long LastCaptureTimestamp{get;}
        int ReadThrough(byte[] pixels,long lastAllowedTimestamp);
        void WaitForUpdate();
    }
    internal interface ICursorFrameSource{void SetCursorCapture(bool enabled);}
    internal interface IDesktopTileSource{int ReadTile(byte[] pixels,out DesktopTilePointer? pointer,bool needPixels);}
    internal sealed class NativeSource : IFrameSource, ICursorFrameSource, IDesktopTileSource
    {
        readonly IntPtr capture;
        readonly int ownerThreadId=Environment.CurrentManagedThreadId;
        readonly object captureGate=new();bool disposed;
        readonly bool desktopDuplication;
        DesktopTilePointer? lastPointer;
        public NativeSource(Settings settings)
        {
            var r=settings.Area;
            desktopDuplication=settings.CaptureApi=="DesktopDuplication"&&settings.CaptureTarget!="Window";
            int cursor=settings.Cursor&&!settings.MouseEffects.Required?1:0;
            int hr;
            if(settings.CaptureTarget=="Window")
            {
                var window=new IntPtr(settings.CaptureWindowHandle);
                hr=settings.CaptureWindowClientOnly
                    ?rr_open_window_client(window,r.X,r.Y,r.Width,r.Height,cursor,out capture)
                    :rr_open_window(window,r.X,r.Y,r.Width,r.Height,cursor,out capture);
            }
            else hr=rr_open(r.X,r.Y,r.Width,r.Height,settings.CaptureApi=="DesktopDuplication"?1:0,cursor,out capture);
            if(hr<0)
            {
                int stage=rr_stage();
                if(settings.CaptureTarget=="Window"&&WindowCaptureRejectedException.IsRejected(hr,stage))
                    throw new WindowCaptureRejectedException(hr,stage);
                throw new InvalidOperationException(L.T("capture.initializeError",settings.CaptureTarget=="Window"?"WindowsGraphicsCapture":settings.CaptureApi,hr,stage));
            }
        }
        [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int rr_poll_window(IntPtr capture);
        internal int PollWindow()
        {
            lock(captureGate)
            {
                ObjectDisposedException.ThrowIf(disposed,this);
                return rr_poll_window(capture);
            }
        }
        public bool WindowClipped {get{lock(captureGate)return !disposed&&rr_window_clipped(capture)!=0;}}
        internal Rectangle EmbeddedCursor{get;private set;}
        byte[]? firstBuffer,secondBuffer;
        bool replaceSecond;
        Rectangle visibleCrop;
        internal void SetVisibleCrop(Rectangle crop){
            if(!desktopDuplication||crop==visibleCrop)return;
            rr_set_visible_crop(capture,crop.X,crop.Y,crop.Width,crop.Height);visibleCrop=crop;
        }
        internal int ReadRecordingBuffer(byte[] pixels){
            if(!desktopDuplication)return Read(pixels);
            lock(captureGate){
                ObjectDisposedException.ThrowIf(disposed,this);
                int slot=ReferenceEquals(firstBuffer,pixels)?0:ReferenceEquals(secondBuffer,pixels)?1:-1;
                bool reset=slot<0;
                if(reset){
                    slot=replaceSecond?1:0;replaceSecond=!replaceSecond;
                    if(slot==0)firstBuffer=pixels;else secondBuffer=pixels;
                }
                int result=rr_recording_read(capture,pixels,pixels.Length,slot,reset?1:0,out var embedded);
                if(result==1)EmbeddedCursor=embedded;
                return result;
            }
        }
        public int Read(byte[] pixels)
        {
            lock(captureGate)
            {
                ObjectDisposedException.ThrowIf(disposed,this);
                firstBuffer=secondBuffer=null;
                int result=rr_read_state(capture,pixels,pixels.Length,out var embedded);
                if(result==1)EmbeddedCursor=embedded;
                return result;
            }
        }
        public int ReadTile(byte[] pixels,out DesktopTilePointer? pointer,bool needPixels)
        {
            pointer=null;
            if(!desktopDuplication)return Read(pixels);
            lock(captureGate)
            {
                ObjectDisposedException.ThrowIf(disposed,this);
                firstBuffer=secondBuffer=null;
                int result=DesktopTilePointer.rr_read_desktop_tile_state(capture,pixels,pixels.Length,out var info,out long shapeTime,needPixels?1:0,out var embedded);
                if(result==1)EmbeddedCursor=embedded;
                if(result is not (1 or 2)||(info.Timestamp==0&&shapeTime==0&&embedded.IsEmpty))return result;
                var previous=lastPointer;
                if(previous is not null&&previous.Info.Timestamp==info.Timestamp&&
                    previous.Info.Visible==info.Visible&&previous.Info.Version==info.Version&&previous.Info.Length==info.Length&&
                    previous.ShapeTimestamp==shapeTime&&previous.EmbeddedBounds==embedded)
                {
                    pointer=previous;return result;
                }
                byte[]? shape=info.Length>0&&previous is not null&&previous.Info.Version==info.Version?previous.Shape:null;
                if(shape is null&&info.Length>0)
                {
                    shape=new byte[info.Length];
                    Marshal.ThrowExceptionForHR(DesktopTilePointer.rr_desktop_tile_pointer_shape(capture,shape,shape.Length));
                }
                pointer=lastPointer=new(info,shape){ShapeTimestamp=shapeTime,EmbeddedBounds=embedded};
                return result;
            }
        }
        public void ResumeCapture(long timestamp,bool discardedRead)
        {
            lock(captureGate){ObjectDisposedException.ThrowIf(disposed,this);Marshal.ThrowExceptionForHR(rr_capture_resume(capture,timestamp,discardedRead?1:0));}
        }
        public void MoveTo(Point location){lock(captureGate){ObjectDisposedException.ThrowIf(disposed,this);int hr=rr_move(capture,location.X,location.Y);if(hr<0)throw new IOException(L.T("capture.moveError",hr));}}
        public void SetCursorCapture(bool enabled){lock(captureGate){ObjectDisposedException.ThrowIf(disposed,this);if(Environment.CurrentManagedThreadId!=ownerThreadId)Marshal.ThrowExceptionForHR(unchecked((int)0x8001010E));int hr=rr_set_cursor(capture,enabled?1:0);if(hr<0)throw new IOException(L.T("cursor.changeFailed",hr));}}
        public void Dispose(){lock(captureGate){if(disposed)return;disposed=true;rr_close(capture);}}
    }
    bool IsHdr=>HdrRecordingOptions.Enabled(settings);
    readonly bool validateHdrMonitor;
    readonly Func<IFrameSource> sourceFactory;
    internal Func<Settings,IFrameSource>? ReopenDisplayForTest{get;set;}
    readonly Func<Settings,string,AudioCaptureSession> audioFactory;
    readonly Func<Settings,IWebcamFrames>? webcamFactory;
    LiveWebcamCompanion? webcam;Task<WebcamRecordingResult>? webcamStop;
    readonly Settings settings;
    Rectangle captureMonitor,requestedArea;
    Size captureSize;
    readonly object gate=new();readonly Stopwatch clock=new();readonly CancellationTokenSource cancellation=new();
    ICursorFrameSource? liveCursorSource;
    bool customCursorEnabled;
    bool textEnabled;int textVersion;long textToggleTimestamp;
    public bool CanSetTextOverlay=>Active&&!Finalizing;
    public void SetTextOverlay(bool enabled){lock(gate){if(!CanSetTextOverlay)throw new InvalidOperationException(L.T("text.unavailable"));if(textEnabled==enabled)return;textEnabled=enabled;textToggleTimestamp=Stopwatch.GetTimestamp();Interlocked.Increment(ref textVersion);}}
    internal Func<MouseEffectFrame> MouseFrame=MouseEffectInput.Read;
    internal Func<Point,double>? HdrWhiteForTest;
    internal Action<byte[]>? HdrComposedFrame;
    internal bool AsyncHdrReadback=true;
    internal bool UsingAsyncHdrReadback{get;private set;}
    internal Action? HdrFrameSubmittedToEncoder{get;set;}
    internal Action<TimeSpan>? HdrConversionCompleted{get;set;}
    sealed class CursorChange(bool enabled)
    {
        internal readonly bool Enabled=enabled;
        internal readonly TaskCompletionSource Done=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Executing,Canceled;
    }
    readonly Queue<CursorChange> cursorChanges=new();
    readonly record struct QueuedFrame(RecordingFrame Image,TimeSpan Time,bool PauseTail=false):IDisposable
    {
        internal byte[] Pixels=>Image.Pixels;
        public void Dispose()=>Image.Dispose();
    }
    Channel<QueuedFrame> frames=null!;RecordingFramePool framePool=null!;
    RecordingFrame? finalPendingFrame;
    readonly TaskCompletionSource captureFinished=new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal int QueueCapacity{get;private set;}
    internal string FinalizationLog{get;private set;}="";
    readonly TaskCompletionSource first=new(TaskCreationOptions.RunContinuationsAsynchronously);
    Process? encoder;Task<string>? errorLog;Task? captureTask,writeTask;AudioCaptureSession? audio;
    static readonly TimeSpan EncoderExitTimeout=TimeSpan.FromSeconds(60);
    long lastEncoderWrite,screenPauseEpoch,screenResumedAt;
    string videoPath="";int count,dropped;bool started,disposed,verifyNvencOutput;
    internal int GameFramesRead { get; private set; }
    internal int QueueDrops=>Volatile.Read(ref dropped);
    string? sourceStopReason;
    TimeSpan? clippingSince;
    bool clippingReported;
    static readonly TimeSpan ClipWarningDelay=TimeSpan.FromMilliseconds(100);
    // An accepted image can remain current through many polls and low-rate slots.
    // Use the recording clock so that paused time cannot complete the debounce.
    void CheckWindowClipping(bool? clipped=null)
    {
        if(clippingReported||(!clippingSince.HasValue&&clipped!=true))return;
        var now=Elapsed;
        if(clippingSince is {} since&&now-since>=ClipWarningDelay)
        {
            clippingReported=true;
            clippingSince=null;
            Message?.Invoke(L.T("capture.windowClipped"));
            return;
        }
        if(clipped==false)clippingSince=null;
        else if(clipped==true)clippingSince??=now;
    }
    D3D12HookConnection? gameConnection;
    RecordingPauseBoundary? gameStopBoundary;
    RecordingPauseBoundary? gamePauseBoundary;
    TaskCompletionSource? gamePauseDrain;
    readonly record struct GameBoundaryOverlay(MouseEffectFrame Mouse,WebcamOverlayFrame? Webcam,
        DrawingSnapshot Drawing,bool Text,bool Cursor,int FpsMode,long ChangedAt,long TextToggledAt,long CursorToggledAt);
    GameBoundaryOverlay? gameStopOverlay,gamePauseOverlay;
    long webcamToggleTimestamp,cursorToggleTimestamp,fpsToggleTimestamp;
    long recordingStartedAt,mousePausedAt;
    readonly List<(long Start,long End)> mousePauses=new();
    const int GameReadbackWaitMs=60;
    // How long to keep polling closely after the last picture change.
    const double ActivePollSeconds=.25;
    volatile bool gameReadbackActive;
    string plusMetadataPath="",plusVideoPath="";
    FileStream? plusMetadataFile,plusVideoFile,plusRecoveryState;
    bool plusRecoveryReady;
    Channel<byte[]>? plusLiveMetadata;
    Task? plusLiveMux;
    public bool Active{get;private set;}public bool Paused{get;private set;}public bool Finalizing{get;private set;}
    public int Frames=>Volatile.Read(ref count);public TimeSpan Elapsed{get{lock(gate)return clock.Elapsed;}}
    bool AutomaticOverlay=>settings.EncodingMode!="Direct";
    public string EncoderName=>HdrOutputOptions.Hlg(settings)?DirectEncoderOptions.Name(settings)+" HLG · "+L.T("hdr.output.experimental"):
        HdrOutputOptions.Plus(settings)?DirectEncoderOptions.Name(settings)+" HDR10+ · "+L.T("hdr.output.experimental"):
        HdrH264Options.Enabled(settings)?DirectEncoderOptions.Name(settings)+" H.264 HDR · "+L.T("hdr.experimental"):IsHdr?(settings.Codec=="FFV1"?DirectEncoderOptions.Name(settings)+" HDR PQ · "+L.T("hdr.experimental"):settings.Codec=="AV1"?(settings.DirectEncoder=="NVIDIA"?"NVIDIA AV1 HDR10 · ":settings.DirectEncoder=="AMD"?"AMD AV1 HDR10 · ":Av1SoftwareOptions.Normalize(settings.Av1SoftwareEncoder)+" HDR10 · ")+L.T("hdr.experimental"):settings.Codec=="VP9"?"libvpx-vp9 HDR PQ · "+L.T("hdr.experimental"):settings.DirectEncoder=="NVIDIA"?"NVIDIA HEVC HDR10 · "+L.T("hdr.experimental"):settings.DirectEncoder=="AMD"?"AMD HEVC HDR10 · "+L.T("hdr.experimental"):"x265 HDR10 · "+L.T("hdr.experimental")):AutomaticOverlay?"Windows Media Foundation":DirectEncoderOptions.Name(settings);
    public event Action<string>? Message;public event Action<bool,string>? Completed;
    internal static IFrameSource CreateFrameSource(Settings settings)=>BuildFrameSource(settings,moving:false,hasPriorCanvas:false);
    static IFrameSource OpenFrameSource(Settings settings,bool moving)=>BuildFrameSource(settings,moving,hasPriorCanvas:true);
    static IFrameSource BuildFrameSource(Settings settings,bool moving,bool hasPriorCanvas)
    {
        if(settings.CaptureTarget=="GameWindow")return HdrRecordingOptions.Enabled(settings)?new GameHdrGameSource(settings):new D3D12GameSource(settings,settings.Area.Size);
        if(HdrRecordingOptions.Enabled(settings))return new HdrScreenSource(settings);
        return settings.CaptureTarget=="Window"?new NativeSource(settings):new DesktopFrameSource(settings,moving,hasPriorCanvas:hasPriorCanvas);
    }
    public DirectRecordingSession(Settings settings):this(settings,()=>CreateFrameSource(settings),allowGpuMemory:true){}
    internal DirectRecordingSession(Settings settings,Func<IFrameSource> sourceFactory,Func<Settings,string,AudioCaptureSession>? audioFactory=null,Func<Settings,IWebcamFrames>? webcamFactory=null,bool validateHdrMonitor=true,bool allowGpuMemory=false){this.allowGpuMemory=allowGpuMemory;this.validateHdrMonitor=validateHdrMonitor;this.webcamFactory=webcamFactory;this.settings=settings;customCursorEnabled=settings.Cursor;textEnabled=settings.TextOverlayEnabled;this.sourceFactory=sourceFactory;this.audioFactory=audioFactory??((s,p)=>new AudioCaptureSession(s,p));}
    OutputName? outputName;
    public void Start()
    {
        using var tools=ToolPaths.Use(settings);
        try{StartCore();}catch{if(captureTask is null){gpuVideo?.Dispose();gpuVideo=null;}if(!Active&&!Finalizing){ReleaseGameConnection();webcam?.Dispose();audio?.Dispose();outputName?.Dispose();outputName=null;}throw;}
    }
    void StartCore()
    {
        if(started)throw new InvalidOperationException(L.T("ui.141"));
        ToolPaths.EnsureAvailable(settings);
        X265Availability.CheckAudioStart(settings);X265Availability.Ensure(settings);
        if(settings.CaptureTarget=="GameWindow")
        {
            D3D12GameSource.Validate(settings);
            gameConnection=D3D12HookConnection.Open(settings);
            settings.Area=IsHdr?GameHdrGameSource.Prepare(settings):D3D12GameSource.Prepare(settings);
        }
        ContainerCodecPolicy.Validate(settings);HdrRecordingOptions.Validate(settings);LosslessOptions.Validate(settings);Vp9Options.Validate(settings);
        if(settings.Mode!="화면만")AudioEncodingOptions.Validate(settings);
        bool window=settings.CaptureTarget=="Window";
        if(window)settings.Area=WindowCapture.Prepare(settings);
        else if(settings.CaptureDisplay.Length>0)settings.Area=(Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==settings.CaptureDisplay)??throw new InvalidOperationException(L.T("ui.142"))).Bounds;
        if(!ResolutionPresets.Valid(settings.Area.Size))throw new InvalidOperationException(L.T("resolution.invalid"));
        AmdHevcSize.Check(settings);
        captureMonitor=(Screen.AllScreens.FirstOrDefault(s=>s.Bounds.Contains(settings.Area))??Screen.PrimaryScreen!).Bounds;captureSize=settings.Area.Size;requestedArea=settings.Area;
        if(IsHdr&&validateHdrMonitor&&settings.CaptureTarget!="GameWindow")HdrScreenSource.CheckArea(settings);
        var queue=EncoderQueuePlan.Resolve(settings,captureSize);

        QueueCapacity=queue.Frames;frames=queue.CreateChannel<QueuedFrame>();framePool=new(checked(captureSize.Width*captureSize.Height*(IsHdr?8:4)),QueueCapacity+4);
        KeyframeOptions.Validate(settings);
        if(settings.Container=="avi"&&settings.Codec is "HEVC" or "AV1" or "VP9")throw new InvalidOperationException(L.T("ui.145"));
        if(settings.Mode!="화면만"&&!settings.SystemAudio&&!settings.Microphone)throw new InvalidOperationException(L.T("ui.125"));
        if(settings.AudioCodec=="MP3"&&settings.SampleRate<32000&&settings.Bitrate>160)throw new InvalidOperationException(L.T("ui.146"));
        // Probe the actual selected encoder. Never silently switch to CPU or another vendor.
        List<string> initialOptions;string ffv1VulkanDevice="0";
        if(IsHdr)
        {
            if(HdrFfv1Options.Enabled(settings)&&Ffv1VulkanOptions.Uses(settings))
                ffv1VulkanDevice=HdrFfv1Options.Check(settings).GetAwaiter().GetResult();
            else if(settings.Codec=="H264"||settings.DirectEncoder=="NVIDIA")HdrEncoderProbe.Check(settings).GetAwaiter().GetResult();
            initialOptions=new();
        }
        else if(AutomaticOverlay){var plan=AutomaticOverlayEncoding.Resolve(settings).GetAwaiter().GetResult();initialOptions=plan.Options;}
        else
        {
            EncoderPreflight.Shared.Resolve(settings).GetAwaiter().GetResult();
            initialOptions=DirectEncoderOptions.Build(settings);
            if(AmdQpRange.Candidate(settings)&&settings.QpMode=="Range"&&AmdQpRange.DisabledReason(settings) is string reason)Message?.Invoke(L.T("qp.amdUnavailable",reason));
        }
        gpuVideo=allowGpuMemory?GpuVideoPolicy.TryCreate(settings,GpuCaptureForTest is not null):null;UsingGpuMemoryPath=gpuVideo is not null;
        outputName=CaptureFileNames.ReserveRecording(settings,"."+settings.Container);var prefix=outputName.Stem;
        videoPath=prefix+".video.source.mkv";
        webcam=new LiveWebcamCompanion(settings,prefix,webcamFactory,text=>Message?.Invoke(text));
        audio=audioFactory(settings,prefix+".source");
        var args=new List<string>{"-hide_banner","-nostdin","-n","-probesize","32768","-analyzeduration","0","-f","matroska","-i","pipe:0","-map","0:v:0","-an"};args.AddRange(initialOptions);args.Add(videoPath);if(IsHdr)args=HdrRecordingOptions.Arguments(settings,videoPath,ffv1VulkanDevice);
        if(UsingGpuMemoryPath)
        {
            bool writeDuringIdle=PublishGpuVfrWhileIdle;
            args=["-hide_banner","-nostdin","-n","-probesize","32768","-analyzeduration",writeDuringIdle?"1":"0",
                "-f","matroska","-i","pipe:0","-map","0:v:0","-an","-c:v","copy"];
            if(writeDuringIdle)args.AddRange(["-cluster_time_limit","0","-flush_packets","1"]);
            if(IsHdr&&settings.Codec=="AV1")args.AddRange(["-metadata_header_padding",HdrMatroskaMetadata.Padding.ToString()]);
            args.Add(videoPath);
        }
        if(!UsingGpuMemoryPath&&!IsHdr)
        {
            int codec=args.LastIndexOf("-c:v"),pixelFormat=args.LastIndexOf("-pix_fmt"),qp=args.LastIndexOf("-qp");
            verifyNvencOutput=codec>=0&&args[codec+1]=="h264_nvenc"&&pixelFormat>=0&&args[pixelFormat+1] is "yuv420p" or "nv12"
                &&qp>=0&&int.TryParse(args[qp+1],out int value)&&value is >=1 and <=14;
        }
        var info=new ProcessStartInfo(RecordingSession.Ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true,RedirectStandardOutput=true};foreach(var arg in args)info.ArgumentList.Add(arg);
        try
        {
            bool livePlus=IsHdr&&HdrOutputOptions.Plus(settings)&&HdrOutputOptions.EffectiveTiming(settings)==HdrOutputOptions.Live;
            if(IsHdr&&HdrOutputOptions.Plus(settings))
            {
                string folder=Path.GetDirectoryName(videoPath)!;
                plusVideoFile=RecordingTemporaryFiles.Create(folder,Hdr10PlusRecovery.WorkPrefix,".mkv");
                plusVideoPath=plusVideoFile.Name;
                plusRecoveryState=new FileStream(prefix+Hdr10PlusRecovery.Suffix,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read);
                Hdr10PlusRecovery.Initialize(plusRecoveryState,plusVideoPath);
                if(!livePlus)
                {
                    plusMetadataFile=RecordingTemporaryFiles.Create(folder,Hdr10PlusRecovery.WorkPrefix,".dat");
                    plusMetadataPath=plusMetadataFile.Name;
                }
            }
            if(livePlus)info.WorkingDirectory=Path.GetDirectoryName(videoPath)!;
            encoder=Process.Start(info)??throw new Exception(L.T("ui.147"));errorLog=encoder.StandardError.ReadToEndAsync();
            if(livePlus)
            {
                plusLiveMetadata=Channel.CreateBounded<byte[]>(2048);
                var insert=settings.Codec=="HEVC"&&H265BFrames.Value(settings)==0
                    ?Hdr10PlusOutput.InsertLive(encoder.StandardOutput.BaseStream,plusVideoPath,settings.Fps,plusLiveMetadata.Reader)
                    :Hdr10PlusOutput.InsertLiveReordered(encoder.StandardOutput.BaseStream,plusVideoPath,settings,plusLiveMetadata.Reader);
                plusLiveMux=PublishHdr10PlusRecovery(insert);
            }
            else _=encoder.StandardOutput.ReadToEndAsync();
            writeTask=UsingGpuMemoryPath?Task.CompletedTask:Task.Run(WriteFrames);captureTask=Task.Factory.StartNew(UsingGpuMemoryPath?CaptureGpuFrames:CaptureFrames,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
            first.Task.WaitAsync(TimeSpan.FromSeconds(6)).GetAwaiter().GetResult();started=true;
            _=Task.Run(FinishWhenStopped);Message?.Invoke(L.T("ui.148")+EncoderName);
        }
        catch
        {
            plusLiveMetadata?.Writer.TryComplete();
            cancellation.Cancel();lock(gate){Active=false;clock.Stop();}frames.Writer.TryComplete();
            if(captureTask is null){captureFinished.TrySetResult();gpuVideo?.Dispose();gpuVideo=null;}
            try{captureTask?.Wait(TimeSpan.FromSeconds(2));}catch{}try{if(encoder is not null&&!encoder.HasExited)encoder.Kill();}catch{}
            if(!started)_=CleanupFailedHdr10PlusStart();
            audio?.Dispose();if(AutomaticOverlay)AutomaticOverlayEncoding.Invalidate(settings);else EncoderPreflight.Shared.Invalidate(settings);throw;
        }
    }
    long RecordingMilliseconds(){lock(gate)return clock.ElapsedMilliseconds;}
    void CaptureFrames()
    {
        Exception? failure=null;RecordingFrame? previous=null,retry=null,rawOwner=null;bool unreadRaw=false;IFrameSource? ownedCapture=null;
        TextOverlayRenderer? textRenderer=null;
        TextOverlayRenderer TextRenderer()=>textRenderer??=new(settings.TextOverlay);
        bool fixedRate=IsHdr||settings.FixedFps||settings.Container=="avi";
        bool preserveVfrChange=!IsHdr&&!fixedRate;
        bool retryPauseTail=false;
        TimeSpan lastQueuedTime=TimeSpan.Zero;
        void Remember(RecordingFrame frame)
        {
            if(ReferenceEquals(previous,frame))return;
            previous?.Dispose();previous=frame.Retain();
        }
        bool TryQueue(RecordingFrame frame,TimeSpan time,bool pauseTail=false)
        {
            var queued=new QueuedFrame(frame.Retain(),time,pauseTail);
            if(!frames.Writer.TryWrite(queued)){queued.Dispose();return false;}
            if(frame.HasWebcamOverlay)webcam?.MarkOverlayComposited();
            lastQueuedTime=time;
            Remember(frame);Interlocked.Increment(ref count);
            return true;
        }
        void SubmitFixed(RecordingFrame frame,TimeSpan time,bool pauseTail=false)
        {
            // A static scene can be reported each time the source redraws it.
            // Keep the first timestamp of that scene while the writer is full.
            if(!pauseTail&&retry is not null&&(ReferenceEquals(frame,retry)||frame.Pixels.AsSpan().SequenceEqual(retry.Pixels)))
            {frame=retry;time=retry.Time;pauseTail=retryPauseTail;}
            Remember(frame);
            if(TryQueue(frame,time,pauseTail))
            {retry?.Dispose();retry=null;retryPauseTail=false;return;}
            Interlocked.Increment(ref dropped);
            if(ReferenceEquals(retry,frame))return;
            retry?.Dispose();frame.Time=time;retry=frame.Retain();retryPauseTail=pauseTail;
        }
        try
        {
            var r=settings.Area;var capture=ownedCapture=sourceFactory();
            var windowMonitor=settings.CaptureTarget=="Window"&&capture is HdrScreenSource hdrSource?hdrSource.WindowMonitor:IntPtr.Zero;
            using var hdrOverlay=IsHdr?new HdrOverlayComposer(HdrWhiteForTest,windowMonitor):null;
            using var drawing=new DrawingFrameRenderer();using var fpsOverlay=new FpsOverlayMeter();int previousFpsMode=-1;long drawingTimestamp=0;int previousTextVersion=-1;
            var displayRecovery=DisplayCaptureRecovery.Applies(settings)?new DisplayCaptureRecovery(r,RecordingMilliseconds):null;
            bool? visibleSdrText=null;
            bool VisibleSdrText()=>!IsHdr&&(visibleSdrText??=TextRenderer().HasVisibleSdrPixels(r.Size));
            var gameSource=capture as IGameReadbackSource;
            lock(gate){liveCursorSource=capture as ICursorFrameSource;gameReadbackActive=gameSource?.HasAsyncReadback==true;}
            bool gameWindow=settings.CaptureTarget=="GameWindow",sdrGame=!IsHdr&&gameWindow;
            bool trackGamePointer=sdrGame&&preserveVfrChange;
            using var cadence=fixedRate&&!gameWindow&&gameSource is null?new ScreenFrameClock(settings.Fps):null;
            using var pollClock=new ScreenFrameClock(settings.Fps);
            double lastChange=double.NegativeInfinity;
            bool trackWindow=settings.CaptureTarget is "Window" or "GameWindow";
            var targetWindow=new IntPtr(settings.CaptureWindowHandle);
            var currentLocation=r.Location;
            var gameDisplay=r;
            var gameMouseDisplay=r;
            var gameContent=new Rectangle(Point.Empty,r.Size);
            using var highlight=new StationaryMouseHighlight();
            bool priorHdrCursor=customCursorEnabled;
            var priorHdrMouseEffects=settings.MouseEffects;
            double hdrWhite=0;
            Point? observedHighlight=null,composedHighlight=null;
            long highlightChangedAt=0;
            (Point Position,IntPtr Handle)? observedCursor=null,composedCursor=null;
            HdrCursorRenderer.Layer? composedCursorRaster=null;
            bool composedCursorEnabled=false;
            long cursorChangedAt=0;
            void ObserveGamePointer(MouseEffectFrame mouse,bool cursor)
            {
                var position=MouseEffectRenderer.HighlightPosition(settings.MouseEffects,mouse,gameMouseDisplay);
                if(position!=observedHighlight){observedHighlight=position;highlightChangedAt=mouse.Timestamp;}
                var input=cursor&&mouse.CursorVisible&&mouse.Cursor!=IntPtr.Zero?
                    ((Point Position,IntPtr Handle)?)(mouse.Position,mouse.Cursor):null;
                if(input!=observedCursor){observedCursor=input;cursorChangedAt=mouse.Timestamp;}
            }
            bool UpdateComposedCursor(MouseEffectFrame mouse,bool cursor,long toggledAt,out long changedAt)
            {
                ObserveGamePointer(mouse,cursor);
                var raster=cursor?HdrCursorRenderer.RasterMapped(gameContent.Size,gameMouseDisplay,mouse,settings.MouseEffects.CursorPercent):null;
                if(raster is not null)
                {
                    var position=Point.Add(raster.Position,new Size(gameContent.Location));
                    raster=HdrCursorRenderer.ClipVisible(raster with{Position=position},
                        Rectangle.Intersect(gameContent,new Rectangle(Point.Empty,r.Size)));
                }
                var prior=composedCursorRaster;
                bool changed=!HdrCursorRenderer.SamePixels(raster,prior);
                changedAt=observedCursor!=composedCursor?cursorChangedAt:mouse.Timestamp;
                if(!cursor&&composedCursorEnabled&&toggledAt>0)changedAt=toggledAt;
                composedCursorEnabled=cursor;
                composedCursor=observedCursor;
                composedCursorRaster=raster;
                return changed;
            }
            Func<MouseEffectFrame> readMouse=ReadRecordingMouse;
            if(trackGamePointer)readMouse=()=>
            {
                var mouse=ReadRecordingMouse();
                ObserveGamePointer(mouse,customCursorEnabled&&settings.MouseEffects.Required);
                return mouse;
            };
            var readPixels=new byte[checked(r.Width*r.Height*(IsHdr?8:4))];
            byte[]? pixels=null;bool ready=false,pending=false,discardedRead=false,readAtStop=false;long cameraVersion=-1,appliedResume=0;double next=0;var wait=Stopwatch.StartNew();
            bool rawHasEmbeddedCursor=false;
            long gameBackgroundTimestamp=0,lastGameComposedTimestamp=0,drainedPause=0;
            bool overlayPending=false;
            TimeSpan BoundaryFrameTime(RecordingPauseBoundary boundary,GameBoundaryOverlay overlay)
            {
                long timestamp=gameBackgroundTimestamp;
                if(preserveVfrChange)
                {
                    timestamp=Math.Max(timestamp,Math.Min(overlay.ChangedAt,boundary.Timestamp));
                    if(overlay.TextToggledAt!=0&&VisibleSdrText())timestamp=Math.Max(timestamp,Math.Min(overlay.TextToggledAt,boundary.Timestamp));
                    if(UpdateComposedCursor(overlay.Mouse,overlay.Cursor&&settings.MouseEffects.Required,overlay.CursorToggledAt,out long cursorAt))
                        timestamp=Math.Max(timestamp,Math.Min(cursorAt,boundary.Timestamp));
                    if(observedHighlight!=composedHighlight)
                    {
                        timestamp=Math.Max(timestamp,Math.Min(highlightChangedAt,boundary.Timestamp));
                        composedHighlight=observedHighlight;
                    }
                    foreach(var click in overlay.Mouse.Clicks)
                        if(click.Timestamp>timestamp&&MouseEffectRenderer.TryClick(settings.MouseEffects.Click(click.Button),
                            click.Timestamp,overlay.Mouse.Timestamp,out float size,out float stroke,out _)&&
                            MouseEffectRenderer.CircleIntersects(click.Position,size,stroke,gameMouseDisplay))
                            timestamp=click.Timestamp;
                }
                var time=boundary.Elapsed-Stopwatch.GetElapsedTime(timestamp,boundary.Timestamp);
                return time<TimeSpan.Zero?TimeSpan.Zero:time;
            }
            void ComposeHdr(RecordingFrame frame,DrawingSnapshot snapshot,int fpsMode,GameBoundaryOverlay? boundaryOverlay=null)
            {
                var candidate=frame.Pixels;
                bool composeText=(boundaryOverlay?.Text??textEnabled)&&settings.TextOverlay.HasVisibleLayers;
                frame.HasWebcamOverlay=hdrOverlay!.Composite(candidate,r.Size,currentLocation,boundaryOverlay.HasValue?null:webcam,settings,
                    boundaryOverlay?.Mouse??highlight.Frame??readMouse(),
                    (boundaryOverlay?.Cursor??customCursorEnabled)&&!rawHasEmbeddedCursor,composeText,composeText?TextRenderer():null,drawing,
                    snapshot,gameWindow?gameDisplay:null,boundaryOverlay?.Webcam,boundaryOverlay.HasValue?null:highlight);
                if(fpsMode==2)fpsOverlay.Render(settings).CompositeHdr(candidate,r.Size,hdrOverlay.ReferenceWhite(currentLocation));
                HdrComposedFrame?.Invoke(candidate);
            }
            void ComposeSdr(RecordingFrame frame,DrawingSnapshot snapshot,int fpsMode,GameBoundaryOverlay? boundaryOverlay=null)
            {
                var candidate=frame.Pixels;
                if(boundaryOverlay is {} frozen)
                {
                    if(frozen.Webcam is {} held)
                    {
                        held.Composite(candidate,r.Width);
                        frame.HasWebcamOverlay=true;
                    }
                }
                else if(webcam is {} companion&&settings.WebcamSaveMode=="Overlay")frame.HasWebcamOverlay=companion.Composite(candidate);
                if(settings.MouseEffects.Required)
                {
                    var mouse=boundaryOverlay?.Mouse??highlight.Frame??readMouse();
                    bool cursor=(boundaryOverlay?.Cursor??customCursorEnabled)&&!rawHasEmbeddedCursor;
                    if(sdrGame)
                    {
                        MouseEffectRenderer.CompositeMapped(candidate,r.Size,gameMouseDisplay,gameContent,settings.MouseEffects,mouse,cursor);
                        if(trackGamePointer&&!boundaryOverlay.HasValue)
                        {
                            if(UpdateComposedCursor(mouse,cursor,cursorToggleTimestamp,out _))overlayPending=true;
                            composedHighlight=observedHighlight;
                        }
                    }
                    else MouseEffectRenderer.Composite(candidate,r.Size,currentLocation,settings.MouseEffects,mouse,cursor);
                }
                else if(trackGamePointer&&!boundaryOverlay.HasValue)
                {
                    if(composedCursorRaster is not null)overlayPending=true;
                    composedCursorRaster=null;composedCursor=observedCursor=null;composedHighlight=null;composedCursorEnabled=false;
                }
                if(boundaryOverlay?.Text??textEnabled)TextRenderer().Composite(candidate,r.Size);
                if(snapshot.Enabled&&snapshot.Items.Length>0)drawing.Composite(candidate,r.Size,snapshot);
                if(fpsMode==2)fpsOverlay.Render(settings).Composite(candidate,r.Size);
            }
            void AcceptGameOrScreenRead()
            {
                if(IsHdr&&!gameWindow)
                {
                    rawOwner?.Dispose();
                    rawOwner=new RecordingFrame(framePool,readPixels);unreadRaw=true;
                    pixels=readPixels;readPixels=framePool.RentPixels();
                }
                else
                {
                    var previousPixels=pixels;pixels=readPixels;readPixels=previousPixels??new byte[pixels.Length];
                }
                rawHasEmbeddedCursor=capture?.HasEmbeddedCursor==true;
                if(capture is D3D12GameSource sdrSource)gameContent=sdrSource.FrameContentBounds;
                if(gameSource is not null)gameBackgroundTimestamp=gameSource.LastCaptureTimestamp;
                pending=true;
            }
            bool DrainGameReadback(IGameReadbackSource source,long cutoff)
            {
                var drain=Stopwatch.StartNew();
                do
                {
                    bool idle=source.ReadbackIdle;
                    if(source.ReadThrough(readPixels,cutoff)>0)AcceptGameOrScreenRead();
                    if(idle)return true;
                    source.WaitForUpdate();
                }while(drain.ElapsedMilliseconds<GameReadbackWaitMs);
                return false;
            }
            void CloseLostDisplay()
            {
                displayRecovery!.Lost();
                lock(gate){liveCursorSource=null;FailPendingCursorChanges();}
                ownedCapture?.Dispose();ownedCapture=null;
            }
            while(!cancellation.IsCancellationRequested)
            {
                audio?.ThrowIfFailed();
                if(encoder!.HasExited)throw new IOException(L.T("ui.149"));
                ApplyCursorChanges(ownedCapture as ICursorFrameSource);
                if(!trackWindow)
                {
                    Point location;lock(gate){location=requestedArea.Location;}
                    if(location!=currentLocation)
                    {
                        currentLocation=location;displayRecovery?.Move(new(location,r.Size));
                        try{ownedCapture?.MoveTo(location);}
                        catch(Exception e) when(ready&&displayRecovery is not null&&DisplayCaptureRecovery.IsOpenError(e))
                        {Debug.WriteLine(e);CloseLostDisplay();}
                        if(IsHdr)pending=true;
                    }
                }
                long readEpoch,resume;bool paused;RecordingPauseBoundary? pauseBoundary;TaskCompletionSource? pauseDrain;
                lock(gate){readEpoch=screenPauseEpoch;resume=screenResumedAt;paused=Paused;pauseBoundary=gamePauseBoundary;pauseDrain=gamePauseDrain;}
                if(paused&&gameSource is { HasAsyncReadback:true }&&pauseBoundary is {} pause&&pause.Timestamp!=drainedPause)
                {
                    if(DrainGameReadback(gameSource,pause.Timestamp))
                    {
                        drainedPause=pause.Timestamp;
                        lock(gate)
                        {
                            if(!cancellation.IsCancellationRequested&&Paused&&screenPauseEpoch==readEpoch&&
                                pixels is not null&&gameBackgroundTimestamp>lastGameComposedTimestamp&&gamePauseOverlay is {} overlay)
                            {
                                using var frame=framePool.Rent();
                                pixels.CopyTo(frame.Pixels,0);
                                if(IsHdr)ComposeHdr(frame,overlay.Drawing,overlay.FpsMode,overlay);
                                else ComposeSdr(frame,overlay.Drawing,overlay.FpsMode,overlay);
                                frame.Time=BoundaryFrameTime(pause,overlay);
                                if(fixedRate)SubmitFixed(frame,frame.Time,pauseTail:IsHdr);
                                else if(previous is null||!frame.Pixels.AsSpan().SequenceEqual(previous.Pixels))
                                {
                                    frame.Time=frame.Time>lastQueuedTime?frame.Time:lastQueuedTime+TimeSpan.FromMilliseconds(1);
                                    retry?.Dispose();retry=TryQueue(frame,frame.Time)?null:frame.Retain();
                                }
                                lastGameComposedTimestamp=gameBackgroundTimestamp;
                            }
                        }
                        pauseDrain?.TrySetResult();
                    }
                }
                if(paused)
                {
                    if(retryPauseTail&&retry is not null&&TryQueue(retry,retry.Time,pauseTail:true))
                    {retry.Dispose();retry=null;retryPauseTail=false;}
                    Thread.Sleep(10);continue;
                }
                var requestedAt=ready&&cadence is not null?clock.Elapsed:TimeSpan.Zero;
                // WGC queues frames. Desktop tile workers may also have a prior read in flight.
                // Poll these sources between output boundaries to avoid recording stale content.
                bool poll=cadence is not null&&(trackWindow||capture is DesktopFrameSource { HasMultipleParts:true }||
                    settings.CaptureApi!="DesktopDuplication"&&capture is NativeSource or DesktopFrameSource or HdrScreenSource);
                if(cadence?.WaitIfEarly(requestedAt,poll)==true)continue;
                if(poll&&ready)requestedAt=clock.Elapsed;
                int hr=0;
                if(ready&&displayRecovery?.Expired==true){sourceStopReason=L.T("capture.displayDisconnected");Stop();break;}
                if(ready&&displayRecovery?.TargetChanged()==true)hr=DisplayCaptureRecovery.AccessLost;
                else
                {
                    if(ownedCapture is null&&displayRecovery?.CanOpen()==true)
                    {
                        var copy=settings.Snapshot();copy.Area=new(currentLocation,r.Size);copy.Cursor=customCursorEnabled;
                        try
                        {
                            capture=ownedCapture=ReopenDisplayForTest?.Invoke(copy)??OpenFrameSource(copy,displayRecovery.HasMoved);
                            lock(gate)liveCursorSource=capture as ICursorFrameSource;
                            appliedResume=0;
                        }
                        catch(Exception e) when(DisplayCaptureRecovery.IsOpenError(e)){Debug.WriteLine(e);}
                    }
                    if(ownedCapture is not null)
                    {
                        try
                        {
                            if(resume!=appliedResume){capture.ResumeCapture(resume,discardedRead);appliedResume=resume;discardedRead=false;}
                            // The recording loop swaps two raw buffers and draws all overlays on a separate copy.
                            // Drain the window pool on its owner thread. Read back pixels only at output time.
                            if(trackWindow&&cadence is not null&&settings.Fps<=30&&clock.Elapsed<cadence.Due&&capture is NativeSource windowSource)
                            {
                                hr=windowSource.PollWindow();
                                // Polling may cross a frame boundary. Do not submit the old image.
                                if(hr==0){if(clippingSince.HasValue)CheckWindowClipping();continue;}
                            }
                            else hr=capture is DesktopFrameSource desktop?desktop.ReadRecordingBuffer(readPixels):capture.Read(readPixels);
                            if(ready&&hr==0&&capture is DesktopFrameSource {WaitingForLostTiles:true})displayRecovery?.Lost();
                        }
                        catch(Exception e) when(displayRecovery is not null&&DisplayCaptureRecovery.IsCaptureLost(e)){hr=DisplayCaptureRecovery.AccessLost;}
                    }
                }
                if(DisplayCaptureRecovery.IsCaptureLost(hr)&&ready&&displayRecovery is not null)
                {
                    CloseLostDisplay();hr=0;
                }
                if(hr<0)throw new IOException(L.T("capture.readError",hr));
                if(hr==1&&!clippingReported&&settings.CaptureTarget=="Window"&&settings.CaptureWindowClientOnly&&!Paused&&readEpoch==screenPauseEpoch)
                    CheckWindowClipping(capture.WindowClipped);
                else if(hr==0&&clippingSince.HasValue)CheckWindowClipping();
                if(trackWindow&&(hr==1||settings.MouseEffects.Required||IsHdr&&customCursorEnabled)&&WindowCapture.TryTargetBounds(targetWindow,gameWindow||settings.CaptureWindowClientOnly,out var bounds))
                {
                    if(IsHdr&&currentLocation!=bounds.Location)pending=true;
                    currentLocation=bounds.Location;
                    if(gameWindow&&gameDisplay!=bounds){gameDisplay=bounds;pending=true;overlayPending=true;}
                }
                if(hr==1)
                {
                    pending=true;
                    if(capture is D3D12GameSource or GameHdrGameSource)GameFramesRead++;
                }
                var drawingState=settings.Drawing.Snapshot;if(drawingTimestamp!=drawingState.Timestamp){drawingTimestamp=drawingState.Timestamp;pending=true;overlayPending=true;}
                int tv=Volatile.Read(ref textVersion);
                if(tv!=previousTextVersion)
                {
                    if(IsHdr||(tv!=0||textEnabled)&&VisibleSdrText()){pending=true;overlayPending=true;}
                    previousTextVersion=tv;
                }
                if(webcam is {} changed&&changed.Version!=cameraVersion){pending=true;overlayPending=true;cameraVersion=changed.Version;}
                lock(gate)
                {
                    // Stop can finish the camera while a screen read is in flight.
                    bool beforePause=gameSource is {HasAsyncReadback:true}&&gamePauseBoundary is {} cutoff&&
                        readEpoch<screenPauseEpoch&&gameSource.LastCaptureTimestamp<=cutoff.Timestamp;
                    if(cancellation.IsCancellationRequested){readAtStop=hr==1&&(!Paused&&readEpoch==screenPauseEpoch||beforePause);break;}
                    bool validRead=!Paused&&readEpoch==screenPauseEpoch;
                    if(!validRead)discardedRead=true;
                    else if(hr==1)displayRecovery?.FrameReceived();
                    if(hr==1&&(validRead||beforePause))AcceptGameOrScreenRead();
                    if(!ready&&validRead&&hr==1){audio?.Start();recordingStartedAt=RecordingPauseBoundary.Change(clock,false).Timestamp;webcam?.Begin(()=>Elapsed);Active=true;Paused=false;ready=true;first.TrySetResult();}
                    if(ready&&validRead)
                    {
                        var receivedAt=clock.Elapsed;
                        double seconds=receivedAt.TotalSeconds;
                        TimeSpan? frameTime=null;
                        if(cadence is not null&&receivedAt>=cadence.Due)
                            frameTime=cadence.Assign(requestedAt<cadence.Due?cadence.Due:requestedAt,receivedAt);
                        var effects=settings.MouseEffects;
                        if(sdrGame)
                        {
                            gameMouseDisplay=gameDisplay;
                            if(effects.Required&&capture is D3D12GameSource { IsDirectDraw:true }&&gameContent.Size==r.Size)
                                gameMouseDisplay=DirectXScreenshot.RasterDisplayBounds(r.Size,gameDisplay,
                                    GameConnectionDiagnostics.ReadDirectDrawRegion(settings.CaptureWindowProcessId,targetWindow,gameDisplay));
                        }
                        bool drawCursor=effects.Required&&customCursorEnabled&&!rawHasEmbeddedCursor;
                        var mouseBounds=sdrGame?gameMouseDisplay:gameWindow?gameDisplay:new Rectangle(currentLocation,r.Size);
                        bool mouseChanged=(!fixedRate||seconds>=next)&&highlight.NeedsFrame(effects,IsHdr?customCursorEnabled&&!rawHasEmbeddedCursor:drawCursor,
                            mouseBounds,seconds,fixedRate?0:1.0/settings.Fps,readMouse,sdrGame?gameContent.Size:r.Size);
                        if(mouseChanged||IsHdr&&(priorHdrCursor!=customCursorEnabled||priorHdrMouseEffects!=effects))
                        {pending=true;if(!trackGamePointer||highlight.EffectChanged)overlayPending=true;}
                        priorHdrCursor=customCursorEnabled;priorHdrMouseEffects=effects;
                        int fpsMode=settings.FpsDisplayMode;
                        if(hdrOverlay is not null&&(highlight.HasVisibleLayer||textEnabled&&settings.TextOverlay.HasVisibleLayers||fpsMode==2||drawingState.Enabled&&drawingState.Items.Length>0||
                            webcam?.Enabled==true&&settings.WebcamSaveMode=="Overlay"))
                        {
                            var white=hdrOverlay.ReferenceWhite(currentLocation);
                            if(white!=hdrWhite){pending=true;hdrWhite=white;}
                        }
                        bool fpsChanged=fpsOverlay.Update(Frames,seconds);
                        if((fpsChanged&&fpsMode==2)||(fpsMode!=previousFpsMode&&(fpsMode==2||previousFpsMode==2))){pending=true;overlayPending=true;}
                        previousFpsMode=fpsMode;
                        // Fixed-rate mode holds the latest frame; VFR records changed frames only.
                        if(fixedRate&&seconds>=next&&(!pending||pixels is null)&&previous is not null)
                        {
                            SubmitFixed(previous,frameTime??clock.Elapsed);
                            next=cadence?.Due.TotalSeconds??Math.Max(next+1.0/settings.Fps,seconds);
                        }
                        else if(seconds>=next&&pixels is not null&&(pending||fixedRate&&previous is not null))
                        {
                            // Experimental. The latest unmodified screen buffer remains owned until replaced.
                            bool share=unreadRaw && rawOwner is not null && !customCursorEnabled &&
                                !settings.MouseEffects.Required && !highlight.HasVisibleLayer && !textEnabled && !drawingState.Enabled &&
                                fpsMode!=2 && webcam?.Enabled!=true && HdrComposedFrame is null;
                            using var buffer=share?rawOwner!.Retain():framePool.Rent();
                            var candidate=buffer.Pixels;
                            if(!share)
                            {
                                pixels.CopyTo(candidate,0);
                                if(IsHdr)ComposeHdr(buffer,drawingState,fpsMode);
                                else ComposeSdr(buffer,drawingState,fpsMode);
                            }
                            bool changedFrame=fixedRate||previous is null||!candidate.AsSpan().SequenceEqual(previous.Pixels);
                            buffer.Time=frameTime??clock.Elapsed;
                            if(sdrGame&&preserveVfrChange&&!overlayPending&&
                                gameBackgroundTimestamp>lastGameComposedTimestamp&&gameBackgroundTimestamp>=screenResumedAt)
                            {
                                var captured=buffer.Time-Stopwatch.GetElapsedTime(gameBackgroundTimestamp);
                                // The final container can store millisecond timestamps. If an overlay
                                // has already advanced past this scene, use the current composition time.
                                if(captured>=lastQueuedTime+TimeSpan.FromMilliseconds(1))buffer.Time=captured;
                            }
                            lastGameComposedTimestamp=gameBackgroundTimestamp;
                            if(preserveVfrChange)
                            {
                                // The final MKV can represent distinct frames only at millisecond intervals.
                                if(previous is not null)
                                {
                                    var earliest=lastQueuedTime+TimeSpan.FromMilliseconds(1);
                                    if(buffer.Time<earliest)buffer.Time=earliest;
                                }
                                // Keep the newest unqueued image and its original capture time.
                                if(retry is not null&&(!changedFrame||!candidate.AsSpan().SequenceEqual(retry.Pixels)))
                                {
                                    retry.Dispose();retry=null;Interlocked.Increment(ref dropped);
                                }
                                if(changedFrame&&retry is null)retry=buffer.Retain();
                            }
                            else if(changedFrame)
                            {
                                SubmitFixed(buffer,buffer.Time);
                            }
                            if(changedFrame)lastChange=seconds;
                            unreadRaw=false;pending=false;overlayPending=false;next=cadence?.Due.TotalSeconds??Math.Max(next+1.0/settings.Fps,seconds);
                        }
                        if(preserveVfrChange&&retry is not null&&TryQueue(retry,retry.Time)){retry.Dispose();retry=null;}
                    }
                }
                if(!ready&&wait.Elapsed.TotalSeconds>5)throw new TimeoutException(L.T("ui.151"));
                if(gameSource is not null)gameSource.WaitForUpdate();
                else if(cadence is null||!ready)
                {
                    // Poll closely only while the picture is changing and the next frame is due.
                    double now=clock.Elapsed.TotalSeconds;
                    if(ready&&now-lastChange<ActivePollSeconds)pollClock.Wait(next>now?Math.Clamp(next-now,.0005,.008):.001);
                    else Thread.Sleep(1);
                }
            }
            RecordingPauseBoundary? stopped;
            long stopResume;
            lock(gate){stopped=gameStopBoundary;stopResume=screenResumedAt;}
            if(ready&&gameSource is { HasAsyncReadback:true }&&stopped is {} end)
            {
                if(stopResume!=appliedResume)gameSource.ResumeCapture(stopResume,discardedRead);
                if(readAtStop&&gameSource.LastCaptureTimestamp<=end.Timestamp)AcceptGameOrScreenRead();
                try{DrainGameReadback(gameSource,end.Timestamp);}
                catch(D3D12GameSource.SourceEnded error){sourceStopReason=error.Message;}
                if(pixels is not null&&gameBackgroundTimestamp>lastGameComposedTimestamp&&gameBackgroundTimestamp<=end.Timestamp&&gameStopOverlay is {} overlay)
                {
                    using var frame=framePool.Rent();
                    pixels.CopyTo(frame.Pixels,0);
                    if(IsHdr)ComposeHdr(frame,overlay.Drawing,overlay.FpsMode,overlay);
                    else ComposeSdr(frame,overlay.Drawing,overlay.FpsMode,overlay);
                    frame.Time=BoundaryFrameTime(end,overlay);
                    // A frame accepted during drain is newer than the queued scene.
                    retry?.Dispose();retry=frame.Retain();
                }
            }
        }
        catch(D3D12GameSource.SourceEnded e) when(first.Task.IsCompletedSuccessfully)
        {
            sourceStopReason=e.Message;
            lock(gate){clock.Stop();Active=false;Finalizing=true;}
        }
        catch(Exception e){failure=e;first.TrySetException(e);}
        finally
        {
            rawOwner?.Dispose();previous?.Dispose();
            // Hand the final change directly to the writer so a full queue cannot block shutdown.
            if(failure is null)
            {
                if(retry?.HasWebcamOverlay==true)webcam?.MarkOverlayComposited();
                Interlocked.Exchange(ref finalPendingFrame,retry);
            }
            else retry?.Dispose();
            lock(gate){gamePauseDrain?.TrySetResult();gameStopOverlay=null;gamePauseOverlay=null;liveCursorSource=null;FailPendingCursorChanges();}
            frames.Writer.TryComplete(failure);
            try
            {
                try{textRenderer?.Dispose();}
                finally{try{ownedCapture?.Dispose();}finally{ReleaseGameConnection();}}
            }
            finally{captureFinished.TrySetResult();}
        }
    }
    void ApplyCursorChanges(ICursorFrameSource? source)
    {
        while(true)
        {
            CursorChange change;
            lock(gate)
            {
                if(cursorChanges.Count==0)return;
                change=cursorChanges.Peek();if(change.Canceled){cursorChanges.Dequeue();continue;}
                if(!Active||Finalizing||source is null){cursorChanges.Dequeue();change.Done.TrySetException(new InvalidOperationException(L.T("cursor.unavailable")));continue;}
                change.Executing=true;
            }
            // WinRT capture properties must be changed on the thread that created the session.
            // A rejected command must not terminate the ongoing recording.
            try
            {
                if(source is DesktopFrameSource desktop){if(!desktop.TrySetCursorCapture(change.Enabled))return;}
                else source.SetCursorCapture(change.Enabled);
                customCursorEnabled=change.Enabled;change.Done.TrySetResult();
            }
            catch(Exception error){change.Done.TrySetException(error);}
            lock(gate){if(cursorChanges.TryPeek(out var head)&&head==change)cursorChanges.Dequeue();}
        }
    }
    void FailPendingCursorChanges()
    {
        lock(gate)while(cursorChanges.TryDequeue(out var change)){change.Canceled=true;change.Done.TrySetException(new InvalidOperationException(L.T("cursor.unavailable")));}
    }
    async Task WriteFrames()
    {
        try
        {
            if(IsHdr){await WriteHdrFrames();return;}
            var pipe=new RawVideoPipe(encoder!.StandardInput.BaseStream,settings.Area.Width,settings.Area.Height,settings.Fps);
            RecordingFrame? last=null;
            TimeSpan lastTime=TimeSpan.Zero;
            void WritePixels(byte[] pixels,TimeSpan time){pipe.Frame(pixels,time);EncoderWriteCompleted();}
            var fixedTimeline=settings.FixedFps||settings.Container=="avi"?new FixedFrameTimeline(settings.Fps,WritePixels):null;
            try
            {
                void WriteFrame(RecordingFrame frame,TimeSpan time)
                {
                    if(fixedTimeline is not null)fixedTimeline.WriteBefore(time,last?.Pixels??frame.Pixels,roundToNearest:!gameReadbackActive);
                    else WritePixels(frame.Pixels,time);
                    if(!ReferenceEquals(last,frame)){last?.Dispose();last=frame.Retain();}
                    lastTime=time;
                }
                await foreach(var frame in frames.Reader.ReadAllAsync()){using(frame)WriteFrame(frame.Image,frame.Time);}
                using(var tail=Interlocked.Exchange(ref finalPendingFrame,null))
                {
                    if(tail is not null)
                    {
                        var earliest=gameReadbackActive&&fixedTimeline is null&&last is not null
                            ?lastTime+TimeSpan.FromMilliseconds(1):lastTime;
                        WriteFrame(tail,tail.Time<earliest?earliest:tail.Time);Interlocked.Increment(ref count);
                    }
                }
                TimeSpan duration;
                lock(gate){clock.Stop();duration=clock.Elapsed;}
                if(last is not null)
                {
                    if(fixedTimeline is not null)fixedTimeline.Finish(duration,last.Pixels);
                    else if(ShouldWriteEndFrame(duration-lastTime))WritePixels(last.Pixels,duration);
                }
            }finally{last?.Dispose();}
        }
        catch{cancellation.Cancel();throw;}
        finally{await captureFinished.Task;Interlocked.Exchange(ref finalPendingFrame,null)?.Dispose();while(frames.Reader.TryRead(out var remaining))remaining.Dispose();framePool.Clear();try{encoder!.StandardInput.Close();}catch{}}
    }
    async Task WriteHdrFrames()
    {
        string chroma=HdrChromaOptions.Effective(settings);bool fullChroma=chroma=="444",packed422=HdrChromaOptions.Packed422(settings);
        bool hlg=HdrOutputOptions.Hlg(settings);
        using var conversion=new HdrColorConverter(settings.Area.Size,"Auto",HdrRecordingOptions.PacksP010(settings),text=>Message?.Invoke(text),settings.HdrConversionGpu,fullChroma,hlg,chroma,packed422);
        using var metadata=plusMetadataPath.Length>0&&HdrOutputOptions.EffectiveTiming(settings)==HdrOutputOptions.Analyze
            ?new BinaryWriter(new FileStream(plusMetadataPath,FileMode.Truncate,FileAccess.Write,FileShare.ReadWrite)):null;
        var analysis=metadata is not null||plusLiveMetadata is not null?new Hdr10PlusMetadata():null;
        Size encodedSize=RecordingPadding.EncodedSize(settings.Area.Size);
        bool fp16=HdrFfv1Options.UsesFp16(settings),rgb=HdrFfv1Options.UsesRgb(settings);
        int convertedBytes=HdrColorPipeline.FrameBytes(encodedSize,fp16||rgb?"444":chroma);
        bool holdGameTail=settings.CaptureTarget=="GameWindow";
        byte[][] converted=holdGameTail&&!fp16&&!rgb&&AsyncHdrReadback
            ?[new byte[convertedBytes],new byte[convertedBytes],new byte[convertedBytes]]
            :[new byte[convertedBytes],new byte[convertedBytes]];
        long next=0;byte[]? last=null;
        RecordingFrame? lastConvertedInput=null;
        QueuedFrame? heldGameFrame=null;
        long heldGameSlot=0;
        byte[]? heldConverted=null;
        long heldConvertedSlot=0;
        byte[]? lastAnalyzed=null,lastPayload=null;
        async Task Write(byte[] data)
        {
            if(analysis is not null&&plusLiveMux?.IsCompleted!=true)
            {
                if(data!=lastAnalyzed){lastPayload=analysis.Analyze(data,encodedSize,HdrRecordingOptions.PacksP010(settings),chroma,packed422);lastAnalyzed=data;}
                if(metadata is not null)Hdr10PlusOutput.WriteMetadata(metadata,lastPayload!);
                else if(!plusLiveMetadata!.Writer.TryWrite(lastPayload!))throw new IOException(L.T("hdr.plus.queue"));
            }
            await encoder!.StandardInput.BaseStream.WriteAsync(data);EncoderWriteCompleted();next++;HdrFrameSubmittedToEncoder?.Invoke();
        }
        async Task WriteConverted(byte[] data,long slot)
        {
            while(next<slot)await Write(last??data);
            await Write(data);last=data;
        }
        // A held frame can be dropped without becoming last, so rotation alone
        // could reuse the buffer that still repeats the last written scene.
        byte[] FreeBuffer()=>converted.First(buffer=>buffer!=last&&buffer!=heldConverted);
        byte[] ConvertFrame(byte[] pixels)
        {
            var output=FreeBuffer();
            if(fp16)HdrColorPipeline.PreserveScRgbInto(pixels,settings.Area.Size,output);
            else if(rgb)HdrColorPipeline.RgbPqFromScRgbInto(pixels,settings.Area.Size,output);
            else conversion.ConvertInto(pixels,output);
            return output;
        }
        Task WriteFrame(RecordingFrame frame,long slot,TimeSpan captured)
        {
            // Retain the input until the next distinct RGB PQ or FP16 frame is converted.
            if(lastConvertedInput is not null&&
                (ReferenceEquals(lastConvertedInput,frame)||rgb&&lastConvertedInput.Pixels.AsSpan().SequenceEqual(frame.Pixels)))
                return WriteConverted(last!,slot);
            var data=ConvertFrame(frame.Pixels);
            if(rgb||fp16)
            {
                lastConvertedInput?.Dispose();
                lastConvertedInput=frame.Retain();
            }
            HdrConversionCompleted?.Invoke(captured);
            return WriteConverted(data,slot);
        }
        try
        {
            UsingAsyncHdrReadback=!fp16&&!rgb&&AsyncHdrReadback&&conversion.PreparePipeline();
            if(UsingAsyncHdrReadback)
            {
                var pending=new Queue<(long Slot,TimeSpan Captured)>(HdrColorConverter.PipelineCapacity);
                RecordingFrame? lastAsyncInput=null;
                long scheduled=-1;bool ended=false;Task<bool>? inputReady=null;
                var progress=Stopwatch.StartNew();Task? gpuReady=null;CancellationTokenSource? gpuWaitCancellation=null;
                Task WaitGpu(){if(gpuReady is null){gpuWaitCancellation=new();gpuReady=conversion.WaitForReadbackAsync(gpuWaitCancellation.Token);}return gpuReady;}
                async Task ClearGpuWait()
                {
                    if(gpuReady is null)return;
                    gpuWaitCancellation!.Cancel();try{await gpuReady;}catch(OperationCanceledException){}
                    finally{gpuWaitCancellation.Dispose();gpuWaitCancellation=null;gpuReady=null;}
                }
                try{
                while(!ended||pending.Count>0)
                {
                    while(!ended&&pending.Count<HdrColorConverter.PipelineCapacity&&frames.Reader.TryRead(out var frame))
                    {
                        using(frame)
                        {
                            long slot=HdrTimeline.Slot(frame.Time,settings.Fps);
                            // A late game frame can replace the last scheduled slot,
                            // which is held until the next distinct slot or shutdown.
                            if(frame.PauseTail)slot=Math.Max(slot,scheduled);
                            else if(slot<=scheduled)continue;
                            if(!holdGameTail&&pending.Count==0&&last is not null&&ReferenceEquals(lastAsyncInput,frame.Image))
                            {
                                await WriteConverted(last,slot);
                                scheduled=slot;
                                continue;
                            }
                            conversion.Submit(frame.Pixels);pending.Enqueue((slot,frame.Time));scheduled=slot;
                            if(!holdGameTail&&!ReferenceEquals(lastAsyncInput,frame.Image))
                            {
                                lastAsyncInput?.Dispose();
                                lastAsyncInput=frame.Image.Retain();
                            }
                            if(pending.Count==1)progress.Restart();
                        }
                    }
                    if(pending.Count>0)
                    {
                        var data=FreeBuffer();
                        if(conversion.TryReadInto(data))
                        {
                            await ClearGpuWait();var completed=pending.Dequeue();
                            HdrConversionCompleted?.Invoke(completed.Captured);
                            if(holdGameTail)
                            {
                                if(heldConverted is not null&&heldConvertedSlot<completed.Slot)
                                    await WriteConverted(heldConverted,heldConvertedSlot);
                                heldConverted=data;heldConvertedSlot=completed.Slot;
                            }
                            else await WriteConverted(data,completed.Slot);
                            progress.Restart();continue;
                        }
                        if(progress.Elapsed>TimeSpan.FromSeconds(10))throw new TimeoutException(L.T("hdr.conversionFailed","GPU readback timed out"));
                        // Keep polling during pause/VFR inactivity and drain the final incomplete batch.
                        if(gpuReady?.IsCompleted==true){await gpuReady;await ClearGpuWait();}
                        if(ended||pending.Count==HdrColorConverter.PipelineCapacity){await WaitGpu();continue;}
                    }
                    if(!ended)
                    {
                        inputReady??=frames.Reader.WaitToReadAsync().AsTask();
                        if(pending.Count>0&&!inputReady.IsCompleted)await Task.WhenAny(inputReady,WaitGpu());
                        else if(pending.Count==0)await inputReady;
                        if(inputReady.IsCompleted){ended=!await inputReady;inputReady=null;}
                    }
                }
                }finally{lastAsyncInput?.Dispose();await ClearGpuWait();}
            }
            else
            {
            await foreach(var frame in frames.Reader.ReadAllAsync())
            {
                using(frame)
                {
                    long slot=HdrTimeline.Slot(frame.Time,settings.Fps);
                    if(frame.PauseTail)slot=Math.Max(slot,heldGameFrame is null?next:heldGameSlot);
                    if(slot<next)continue;
                    if(!holdGameTail){await WriteFrame(frame.Image,slot,frame.Time);continue;}
                    if(heldGameFrame is {} held)
                    {
                        if(heldGameSlot<slot)await WriteFrame(held.Image,heldGameSlot,held.Time);
                        held.Dispose();
                    }
                    heldGameFrame=new(frame.Image.Retain(),frame.Time);
                    heldGameSlot=slot;
                }
            }
            }
            TimeSpan duration;lock(gate){clock.Stop();duration=clock.Elapsed;}
            long end=HdrTimeline.End(duration,settings.Fps);
            // Queued frames and any GPU readbacks have been drained. The last
            // pending scene uses the remaining slots on the same HDR timeline.
            using(var tail=Interlocked.Exchange(ref finalPendingFrame,null))
            {
                if(heldConverted is not null&&next<end)
                {
                    long slot=Math.Clamp(heldConvertedSlot,next,end-1);
                    if(tail is null||slot<Math.Min(HdrTimeline.Slot(tail.Time,settings.Fps),end-1))
                        await WriteConverted(heldConverted,slot);
                }
                if(heldGameFrame is {} held&&next<end)
                {
                    long slot=Math.Clamp(heldGameSlot,next,end-1);
                    if(tail is null||slot<Math.Min(HdrTimeline.Slot(tail.Time,settings.Fps),end-1))
                        await WriteFrame(held.Image,slot,held.Time);
                }
                if(tail is not null&&next<end)
                {
                    long slot=Math.Clamp(HdrTimeline.Slot(tail.Time,settings.Fps),next,end-1);
                    await WriteFrame(tail,slot,tail.Time);
                    Interlocked.Increment(ref count);
                }
            }
            if(last is not null)while(next<end)await Write(last);
        }
        finally{heldGameFrame?.Dispose();lastConvertedInput?.Dispose();plusLiveMetadata?.Writer.TryComplete();}
    }
    public void TogglePause()
    {
        Task? drain;long epoch;
        lock(gate)
        {
            if(!Active)return;
            epoch=screenPauseEpoch;
            drain=Paused&&gameReadbackActive?gamePauseDrain?.Task:null;
        }
        // Give the capture thread a bounded chance to keep the last pre-pause
        // frame. Do not hold the session lock while it drains the producer.
        drain?.Wait(GameReadbackWaitMs);
        lock(gate)
        {
            if(!Active||screenPauseEpoch!=epoch)return;
            Paused=!Paused;
            if(Paused&&gameReadbackActive)gameConnection?.StopFrameRequests();
            var boundary=audio?.SetRecordingPaused(Paused,clock)??RecordingPauseBoundary.Change(clock,Paused);
            screenPauseEpoch++;
            if(!Paused)
            {
                screenResumedAt=boundary.Timestamp;
                if(mousePausedAt!=0)mousePauses.Add((mousePausedAt,boundary.Timestamp));
                mousePausedAt=0;
                long oldest=boundary.Timestamp-3L*Stopwatch.Frequency;
                mousePauses.RemoveAll(pause=>pause.End<=oldest);
                if(gameReadbackActive)gameConnection?.ResumeFrameRequests();
            }
            else
            {
                mousePausedAt=boundary.Timestamp;
                if(gameReadbackActive)
                {
                    gamePauseBoundary=boundary;
                    gamePauseDrain=new(TaskCreationOptions.RunContinuationsAsynchronously);
                }
            }
            if(Paused&&gameReadbackActive)
                gamePauseOverlay=FreezeGameOverlay(boundary.Timestamp);
            else if(!Paused)gamePauseOverlay=null;
            webcam?.SetPaused(Paused,boundary.Elapsed,boundary.Timestamp);
        }
    }
    public string? WebcamFailure=>webcam?.Failure;
    public bool CanSetWebcamInput=>Active&&!Finalizing&&webcam is not null;
    public void SetWebcamInput(bool enabled)
    {
        lock(gate)
        {
            if(!CanSetWebcamInput)throw new InvalidOperationException(L.T("webcam.toggleUnavailable"));
            var boundary=new RecordingPauseBoundary(Stopwatch.GetTimestamp(),clock.Elapsed);
            if(settings.WebcamSaveMode=="Overlay"&&webcam!.Enabled!=enabled)webcamToggleTimestamp=boundary.Timestamp;
            webcam!.SetEnabled(enabled,boundary.Elapsed,boundary.Timestamp);
        }
    }
    public bool CanSetAudioGain(bool microphone)=>CanSetAudioInput(microphone);
    public void SetAudioGain(bool microphone,int percent)
    {
        if(!CanSetAudioGain(microphone))throw new InvalidOperationException(L.T("audio.toggleUnavailable"));
        audio!.SetGain(microphone,percent);
    }
    public bool CanSetAudioInput(bool microphone)=>Active&&!Finalizing&&audio?.CanSetInput(microphone)==true;
    public bool CanSetCursorCapture{get{lock(gate)return !disposed&&!cancellation.IsCancellationRequested&&Active&&!Finalizing&&(UsingGpuMemoryPath||IsHdr||settings.MouseEffects.Required||liveCursorSource is not null);}}
    public void SetCursorCapture(bool enabled)=>SetCursorCaptureAsync(enabled).GetAwaiter().GetResult();
    public async Task SetCursorCaptureAsync(bool enabled)
    {
        if(UsingGpuMemoryPath||IsHdr||settings.MouseEffects.Required){lock(gate){if(!CanSetCursorCapture)throw new InvalidOperationException(L.T("cursor.unavailable"));if(customCursorEnabled!=enabled){customCursorEnabled=enabled;cursorToggleTimestamp=Stopwatch.GetTimestamp();}}return;}
        var change=new CursorChange(enabled);
        lock(gate){if(!CanSetCursorCapture)throw new InvalidOperationException(L.T("cursor.unavailable"));cursorChanges.Enqueue(change);}
        try{await change.Done.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);}
        catch(TimeoutException)
        {
            lock(gate)
            {
                // Cancel commands that have not started, so a timed-out click cannot apply later.
                // If already executing, use its actual result rather than report a false failure.
                if(!change.Executing&&!change.Done.Task.IsCompleted){change.Canceled=true;change.Done.TrySetException(new TimeoutException(L.T("cursor.unavailable")));}
            }
            await change.Done.Task.ConfigureAwait(false);
        }
    }
    public void SetAudioInput(bool microphone,bool enabled)
    {
        if(!CanSetAudioInput(microphone))throw new InvalidOperationException(L.T("audio.toggleUnavailable"));
        audio!.SetInputEnabled(microphone,enabled);
    }
    public void SetFpsDisplayMode(int mode)
    {
        lock(gate)
        {
            int previous=settings.FpsDisplayMode;
            if(previous!=mode&&(previous==2||mode==2))fpsToggleTimestamp=Stopwatch.GetTimestamp();
            settings.FpsDisplayMode=mode;
        }
    }
    public void MoveArea(Rectangle area)
    {
        if(settings.CaptureTarget is "Window" or "GameWindow")throw new InvalidOperationException(L.T("target.windowLocked"));
        lock(gate){if(!Active||Finalizing)throw new InvalidOperationException(L.T("ui.132"));if(area.Size!=captureSize)throw new InvalidOperationException(L.T("ui.121"));requestedArea=area;}
    }
    public void Stop()
    {
        lock(gate)
        {
            if(!Active)return;
            Active=false;Finalizing=true;
            _=StopMediaInputs(cancelVideo:true);
            FailPendingCursorChanges();
        }
    }
    MouseEffectFrame MouseAtBoundary(long timestamp)=>settings.MouseEffects.Required||customCursorEnabled
        ?ReadRecordingMouse() with{Timestamp=timestamp}
        :new MouseEffectFrame(Point.Empty,IntPtr.Zero,false,[],timestamp);
    GameBoundaryOverlay FreezeGameOverlay(long timestamp)
    {
        var drawing=settings.Drawing.Snapshot;
        long changedAt=Math.Max(webcamToggleTimestamp,Math.Max(drawing.Timestamp,fpsToggleTimestamp));
        return new(MouseAtBoundary(timestamp),webcam?.FreezeOverlay(),drawing,textEnabled,customCursorEnabled,
            settings.FpsDisplayMode,changedAt,textToggleTimestamp,cursorToggleTimestamp);
    }
    MouseEffectFrame ReadRecordingMouse()
    {
        var frame=MouseFrame();
        if(frame.Clicks.Length==0)return frame;
        lock(gate)
        {
            bool OutsideRecording(MouseClick click)
            {
                if(click.Timestamp<recordingStartedAt)return true;
                if(mousePausedAt!=0&&click.Timestamp>=mousePausedAt)return true;
                foreach(var pause in mousePauses)
                    if(click.Timestamp>=pause.Start&&click.Timestamp<pause.End)return true;
                return false;
            }
            if(Array.Exists(frame.Clicks,OutsideRecording))
                return frame with{Clicks=Array.FindAll(frame.Clicks,click=>!OutsideRecording(click))};
            return frame;
        }
    }
    Task? StopMediaInputs(bool cancelVideo=false)
    {
        RecordingPauseBoundary boundary;
        Task? audioStop=null;
        if(cancelVideo&&gameReadbackActive)gameConnection?.StopFrameRequests();
        if(audio is null)boundary=RecordingPauseBoundary.Change(clock,true);
        else audioStop=audio.StopRecording(clock,out boundary);
        if(cancelVideo)
        {
            if(gameReadbackActive)
            {
                if(!Paused)
                {
                    gameStopOverlay=FreezeGameOverlay(boundary.Timestamp);
                    gameStopBoundary=boundary;
                }
                else
                {
                    gameStopBoundary=gamePauseBoundary;
                    gameStopOverlay=gamePauseOverlay;
                }
            }
            cancellation.Cancel();
        }
        webcamStop??=webcam?.StopAsync(boundary);
        return audioStop;
    }
    void EncoderWriteCompleted()=>Volatile.Write(ref lastEncoderWrite,Stopwatch.GetTimestamp());
    async Task WaitForVideoDrain(Task drain,TimeSpan timeout)
    {
        long startedAt=Stopwatch.GetTimestamp();
        while(!drain.IsCompleted)
        {
            var remaining=timeout-Stopwatch.GetElapsedTime(Math.Max(startedAt,Volatile.Read(ref lastEncoderWrite)));
            if(remaining<=TimeSpan.Zero)
            {
                KillEncoder();
                throw new TimeoutException(L.T("ui.153"));
            }
            try{await drain.WaitAsync(remaining);}
            catch(TimeoutException)when(!drain.IsCompleted){}
        }
        await drain;
    }
    void KillEncoder()
    {
        try{if(encoder is not null&&!encoder.HasExited)encoder.Kill();}
        catch(Exception error)when(error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {Debug.WriteLine(error);}
    }
    async Task FinishWhenStopped()
    {
        using var tools=ToolPaths.Use(settings);
        string? outputPath=null;
        try
        {
            await Task.WhenAny(captureTask!,Task.Delay(Timeout.InfiniteTimeSpan,cancellation.Token));
            Task? audioStop;
            lock(gate){Active=false;Finalizing=true;audioStop=StopMediaInputs();}
            await WaitForVideoDrain(Task.WhenAll(captureTask!,writeTask!),EncoderExitTimeout);
            if(audioStop is not null)await audioStop;
            Message?.Invoke(L.T("ui.152"));
            try{await encoder!.WaitForExitAsync().WaitAsync(EncoderExitTimeout);}catch(TimeoutException){KillEncoder();throw new TimeoutException(L.T("ui.153"));}
            if(encoder!.ExitCode!=0)throw new IOException(await errorLog!);
            if(verifyNvencOutput)
            {
                Message?.Invoke(L.T("recording.checkVideo"));
                var check=await FinalRecordingMux.Run(["-hide_banner","-nostdin","-v","error","-xerror","-err_detect","explode",
                    "-abort_on","empty_output","-i",videoPath,"-map","0:v:0","-fps_mode","passthrough","-enc_time_base","demux","-f","null","-"]);
                if(FinalRecordingMux.FailedErrorOnly(check.Code,check.Log))throw new IOException(L.T("recording.invalidVideo")+"\n"+check.Log.Trim());
            }
            if(IsHdr&&!HdrOutputOptions.Hlg(settings)&&settings.Codec=="VP9")HdrMatroskaMetadata.Apply(videoPath,HdrRecordingOptions.Metadata);
            if(IsHdr&&!HdrOutputOptions.Hlg(settings)&&settings.Codec=="AV1")HdrAv1Options.UpdateMetadata(videoPath,settings);
            string finishedVideo=videoPath;
            if(plusVideoPath.Length>0)
            {
                Message?.Invoke(L.T("hdr.plus.saving"));
                if(plusLiveMux is not null)await plusLiveMux;
                else
                {
                    if(HdrOutputOptions.EffectiveTiming(settings)==HdrOutputOptions.After)
                        await Hdr10PlusOutput.AnalyzeRecording(videoPath,plusMetadataPath,RecordingPadding.EncodedSize(settings.Area.Size));
                    await PublishHdr10PlusRecovery(Hdr10PlusOutput.InsertRecorded(videoPath,plusMetadataPath,plusVideoPath,settings));
                }
                finishedVideo=plusVideoPath;
            }
            bool includeAudio=audio?.HasRecordedInput==true;
            var tracks=includeAudio?audio!.Tracks:Array.Empty<RecordingAudioTrack>();
            var args=new List<string>{"-hide_banner","-nostdin","-n"};
            if(plusVideoPath.Length>0&&settings.Codec!="HEVC")
                HdrRecordingOptions.AddHdr10PlusMasteringDisplay(args);
            args.AddRange(["-i",finishedVideo]);
            await RecordingAudioTrack.AddRecordingInputs(args,tracks,settings,settings.Container);
            args.AddRange(new[]{"-map","0:v:0"});
            args.AddRange(IsHdr?new List<string>{"-c:v","copy"}:AutomaticOverlay?VideoEncodingOptions.Build(settings):FinalVideoOptions(settings));
            bool preserveVideoEnd=UsesVfrEnd;
            if(preserveVideoEnd)VfrVideoTiming.Apply(args,settings.Container,Elapsed);
            if(IsHdr&&settings.Codec=="HEVC"&&settings.DirectEncoder=="AMD")args.AddRange(["-bsf:v","hevc_metadata=chroma_sample_loc_type=1"]);
            if(settings.Container=="avi")
            {
                args.AddRange(new[]{"-r",settings.Fps.ToString()});
                if(includeAudio)args.AddRange(["-avoid_negative_ts","disabled"]);
                if(settings.Codec=="H264")args.AddRange(new[]{"-bsf:v","h264_mp4toannexb"});
            }
            if(!includeAudio)args.Add("-an");
            else if(tracks.Count==1&&tracks[0].CanCopy(settings.Container))args.AddRange(new[]{"-map","1:a:0","-c:a","copy"});
            else
            {
                RecordingAudioTrack.MapRecordingPcm(args,tracks,1,settings,settings.Container,audio!.OutputLayout);
                args.AddRange(AudioEncodingOptions.Build(settings,audio.OutputLayout));
            }
            if(IsHdr&&(settings.Codec is "VP9" or "AV1")&&settings.Container!="mp4")args.AddRange(["-metadata_header_padding",HdrMatroskaMetadata.Padding.ToString()]);
            using var staged=new StagedRecordingOutput(outputName!);
            Mp4OutputOptions.Add(args,settings);args.Add(staged.Path);
            await FinalRecordingMux.RunForSave(args,log=>FinalizationLog=log);
            await FinalRecordingMux.RequireVideo(staged.Path);
            if(IsHdr&&!HdrOutputOptions.Hlg(settings)&&settings.Codec=="VP9"&&settings.Container!="mp4")HdrMatroskaMetadata.Apply(staged.Path,HdrRecordingOptions.Metadata);
            if(IsHdr&&!HdrOutputOptions.Hlg(settings)&&settings.Codec=="AV1"&&settings.Container!="mp4")HdrMatroskaMetadata.ApplyAv1(staged.Path,HdrRecordingOptions.Metadata);
            outputPath=staged.Commit();
            string cleanupWarning=RecordingTemporaryFiles.Cleanup([videoPath,..audio?.TemporaryPaths??Array.Empty<string>(),..ReleaseHdr10PlusFiles()]);
            var cam=webcamStop is null?null:await webcamStop;
            string? cameraWarning=cam?.Error??webcam?.MissingOverlayWarning;
            if(clippingSince is {} at&&Elapsed-at>=ClipWarningDelay)clippingReported=true;
            Finalizing=false;Completed?.Invoke(true,outputPath+cleanupWarning+(clippingReported?"\n"+L.T("capture.windowClipped"):"")+(audio?.StopWarnings??string.Empty)+(cam?.Path is {} cameraPath?"\n"+L.T("webcam.saved",cameraPath):"")+(cameraWarning is not null?"\n"+L.T("webcam.recordFailed")+" "+cameraWarning:"")+(cam?.CleanupWarning??"")+(dropped>0?L.T("encoder.dropped",dropped):"")+(sourceStopReason is null?"":"\n"+sourceStopReason));
        }
        catch(Exception e)when(outputPath is null)
        {
            lock(gate){clock.Stop();Active=false;Finalizing=true;}cancellation.Cancel();frames.Writer.TryComplete();
            // An audio failure must still let the video writer close stdin and flush
            // its Matroska source. Killing it immediately can leave a zero-byte file.
            try{if(writeTask is not null)await writeTask.WaitAsync(TimeSpan.FromSeconds(3));}catch{}
            try{if(encoder is not null&&!encoder.HasExited)await encoder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));}
            catch{KillEncoder();}
            plusLiveMetadata?.Writer.TryComplete();
            try{if(plusLiveMux is not null)await plusLiveMux.WaitAsync(TimeSpan.FromSeconds(5));}catch{}
            try{if(audio is not null)await audio.StopAsync();}catch{}
            webcamStop??=webcam?.StopAsync();var cam=webcamStop is null?null:await webcamStop;
            Finalizing=false;
            string preserved=RecordingTemporaryFiles.Preserved("ui.156",
                [videoPath,Volatile.Read(ref plusRecoveryReady)?plusVideoPath:null,plusRecoveryState?.Name,
                 ..audio?.TemporaryPaths??Array.Empty<string>()]);
            Completed?.Invoke(false,L.T("ui.155")+e.Message+preserved+
                (cam?.Path is {} p?"\n"+p:"")+(cam?.Error is {} error?"\n"+error:""));
        }
        finally
        {
            if(outputPath is null)
            {
                _=RecordingTemporaryFiles.Cleanup(ReleaseHdr10PlusFiles(keepRecovery:true));
            }
            outputName?.Dispose();outputName=null;
        }
    }
    async Task PublishHdr10PlusRecovery(Task<long> insertion)
    {
        long packets=await insertion.ConfigureAwait(false);
        if(plusRecoveryState is not {} state||plusVideoFile is not {} video)return;
        try
        {
            Hdr10PlusRecovery.Complete(state,video,packets,settings.Codec!="HEVC");
            Volatile.Write(ref plusRecoveryReady,true);
        }
        catch(Exception error)when(error is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            System.Diagnostics.Debug.WriteLine(error);
        }
    }
    string[] ReleaseHdr10PlusFiles(bool keepRecovery=false)
    {
        string Release(ref FileStream? file)
        {
            var owned=Interlocked.Exchange(ref file,null);
            if(owned is null)return "";
            string path=owned.Name;
            owned.Dispose();
            return path;
        }
        string metadata=Release(ref plusMetadataFile);
        string state=Release(ref plusRecoveryState);
        string video=Release(ref plusVideoFile);
        return keepRecovery?[metadata,"",Volatile.Read(ref plusRecoveryReady)?"":video]:[metadata,state,video];
    }
    async Task CleanupFailedHdr10PlusStart()
    {
        if(plusVideoFile is null&&plusMetadataFile is null)return;
        try{await Task.WhenAll(writeTask??Task.CompletedTask,plusLiveMux??Task.CompletedTask);}
        catch(Exception error){System.Diagnostics.Debug.WriteLine(error);}
        _=RecordingTemporaryFiles.Cleanup(ReleaseHdr10PlusFiles(keepRecovery:File.Exists(videoPath)));
    }
    bool UsesVfrEnd=>!IsHdr&&!settings.FixedFps&&VfrVideoTiming.Supports(settings.Container);
    bool PublishGpuVfrWhileIdle=>!IsHdr&&!settings.FixedFps&&settings.Container!="avi"&&settings.Codec=="H264";
    bool ShouldWriteEndFrame(TimeSpan gap)=>VfrVideoTiming.NeedsEndFrame(gap,settings.Fps,settings.Container=="mp4"&&UsesVfrEnd);
    internal static List<string> FinalVideoOptions(Settings settings)=>AmdSdrColorOptions.Apply(["-c:v","copy"],settings);
    void ReleaseGameConnection()=>Interlocked.Exchange(ref gameConnection,null)?.Dispose();
    public void Dispose()
    {
        if(disposed)return;disposed=true;cancellation.Cancel();FailPendingCursorChanges();try{captureTask?.Wait(TimeSpan.FromSeconds(2));}catch{}
        ReleaseGameConnection();if(captureTask is null){gpuVideo?.Dispose();gpuVideo=null;}
        try{if(encoder is not null&&!encoder.HasExited)encoder.Kill();}catch{}try{encoder?.Dispose();audio?.Dispose();webcam?.Dispose();cancellation.Dispose();}finally{outputName?.Dispose();outputName=null;}
    }
}
