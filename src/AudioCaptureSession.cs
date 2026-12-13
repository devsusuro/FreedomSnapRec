using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Diagnostics;

namespace FreedomSnapRec;

internal sealed class AudioCaptureSession : IDisposable
{
    readonly object gate=new();
    readonly Stopwatch clock=new();
    TimeSpan clockAdjustment;
    TimeSpan ClockElapsed=>clock.Elapsed+clockAdjustment;
    long segmentStart;
    TimeSpan segmentElapsed;
    readonly record struct ClosedSegment(long StartedAt,TimeSpan Start,TimeSpan End);
    readonly List<ClosedSegment> closedSegments=new();
    static readonly TimeSpan PacketGrace=TimeSpan.FromMilliseconds(200);
    long pauseStartedAt;
    readonly List<Source> sources=new();
    Settings audioSettings=null!;
    string audioPrefix="";
    LiveAudioEncoder? live;
    long liveOffset;
    bool infoWritten;
    System.Threading.Timer? silenceTimer;
    Task? stopTask;
    bool started, paused, stopping, disposed, waitingForVideo;
    Exception? failure;
    internal event Action<Exception>? Failed;
    readonly List<string> stopWarnings=new();
    internal string StopWarnings{get{lock(gate)return stopWarnings.Count==0?string.Empty:"\n"+string.Join("\n",stopWarnings);}}
    public bool Compressed => audioSettings.AudioCompressionTiming=="During"&&sources.Count>0;
    int LiveSampleRate=>audioSettings.AudioCodec=="Opus"?48000:audioSettings.SampleRate;
    internal AudioChannelLayout OutputLayout { get; private set; }
    bool recordedInput;
    public bool HasRecordedInput{get{lock(gate)return recordedInput;}}
    public bool CanSetInput(bool microphone){lock(gate)return !stopping&&!disposed&&sources.Any(s=>s.Microphone==microphone);}
    public double ElapsedSeconds {get{lock(gate)return ClockElapsed.TotalSeconds;}}
    public IReadOnlyList<string> Paths=>Tracks.Select(track=>track.Path).ToArray();
    internal IReadOnlyList<string> TemporaryPaths=>infoWritten?[..Paths,audioPrefix+RecordingAudioInfo.Extension]:Paths;
    internal IReadOnlyList<RecordingAudioTrack> Tracks
    {
        get
        {
            lock(gate)return live is not null?[new(live.Path,liveOffset,LiveSampleRate,OutputLayout,Encoded:true)]:sources.Where(s=>s.Writer is not null)
                .Select(s=>new RecordingAudioTrack(s.Path,s.StartFrame,s.Format.SampleRate,s.Layout)).ToArray();
        }
    }
    sealed class Source
    {
        public TimestampedWasapiCapture? Capture;
        public RecordingWaveWriter? Writer;
        public required WaveFormat Format;
        public AudioChannelLayout? Layout;
        public required string Path;
        public MMDevice? Device;
        public Exception? DeviceError;
        public int Index,Gain=100,PacketGain;
        public byte[] GainBuffer=Array.Empty<byte>();
        public long Frames,NextPacketFrame,StartFrame;
        public bool Microphone,Enabled=true,CaptureStarted;
        public bool PacketEnabled,InputMayHaveBeenMuted;
        public long? LastInputChangeFrame;
        public readonly LinkedList<(long Frame,bool Enabled,int Gain)> InputChanges=new();
        public void RecordInputChange(long frame)
        {
            LastInputChangeFrame=frame;
            // A pause can round the boundary back by one frame. The newer
            // settings supersede any changes at or after that boundary.
            while(InputChanges.Last is { } last&&last.Value.Frame>=frame)InputChanges.RemoveLast();
            InputChanges.AddLast((frame,Enabled,Gain));
            AdvanceInput(Frames);
        }
        public void AdvanceInput(long frame)
        {
            while(InputChanges.First is { } first&&first.Value.Frame<=frame)
            {
                PacketEnabled=first.Value.Enabled;
                PacketGain=first.Value.Gain;
                InputChanges.RemoveFirst();
            }
        }
        // A queued silence packet may still refer to this buffer. Fill once,
        // then only replace it when a longer immutable block is needed.
        byte[] silence=Array.Empty<byte>();
        public byte[] Silence(int minimumBytes)
        {
            if(silence.Length<minimumBytes)
            {
                silence=new byte[minimumBytes];
                if(Format.BitsPerSample==8)Array.Fill(silence,(byte)128);
            }
            return silence;
        }
        public TaskCompletionSource Stopped=new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    public AudioCaptureSession(Settings settings,string prefix)
    {
        try
        {
            Prepare(settings.OutputDevice,DataFlow.Render,prefix+".system.wav",settings.Mode!="화면만"&&settings.SystemAudio);
            Prepare(settings.InputDevice,DataFlow.Capture,prefix+".mic.wav",settings.Mode!="화면만"&&settings.Microphone);
            InitializeOutputs(settings,prefix);
        }
        catch {Dispose();throw;}
    }
    // Synthetic sources exercise the same clock, padding, queues and encoders without
    // opening or changing the user's audio devices.
    internal AudioCaptureSession(Settings settings,string prefix,IReadOnlyList<WaveFormat> formats,bool honorInputStates=false)
    {
        try
        {
            // Standalone synthetic sessions bypass the normal session preflight.
            _=X265Availability.Inspect(settings);
            foreach(var format in formats)
            {
                string path=prefix+(sources.Count==0?".system.wav":".mic.wav");
                bool microphone=sources.Count==1;
                sources.Add(new Source{Format=format,Path=path,Index=sources.Count,Microphone=microphone,Enabled=!honorInputStates||settings.Mode!="화면만"&&(microphone?settings.Microphone:settings.SystemAudio)});
            }
            InitializeOutputs(settings,prefix);
        }
        catch{Dispose();throw;}
    }
    void InitializeOutputs(Settings settings,string prefix)
    {
        audioSettings=settings.Snapshot();
        audioPrefix=prefix;
        foreach(var source in sources)
        {
            source.Gain=source.Microphone?settings.MicrophoneGain:settings.SystemAudioGain;
            source.Layout=AudioChannelLayout.FromDevice(source.Format);
        }
        recordedInput=sources.Any(s=>s.Enabled);
        var primary=sources.FirstOrDefault(s=>s.Enabled);
        OutputLayout=settings.Channels!=0?AudioChannelLayout.Explicit(settings.Channels):
            primary is null?AudioChannelLayout.Explicit(2):primary.Layout??
                throw new InvalidOperationException(L.T("audio.unknownLayout",primary.Format.Channels));
        if(sources.Count>0&&settings.Mode!="화면만")AudioEncodingOptions.ValidateLayout(settings,OutputLayout);
        if(OutputLayout.NeedsRouting)
            foreach(var source in sources.Where(s=>s.Enabled))RequireSpeakerMask(source);

        if(!Compressed)
        {
            foreach(var source in sources)
                if(source.Enabled)source.Writer=new RecordingWaveWriter(source.Path,source.Format);
            return;
        }
    }
    void EnsureAudioInfo(long offset)
    {
        if(infoWritten)return;
        new RecordingAudioInfo(OutputLayout,offset,LiveSampleRate).Write(audioPrefix+RecordingAudioInfo.Extension);
        infoWritten=true;
    }
    void OpenLive(TimeSpan start)
    {
        AudioEncodingOptions.ValidateLayout(audioSettings,OutputLayout);
        long offset=AudioFrameAt(start,LiveSampleRate);
        bool pcmWave=audioSettings.AudioCodec=="PCM"&&OutputLayout.NeedsRouting;
        var encoder=new LiveAudioEncoder(audioSettings,audioPrefix+(pcmWave?".audio.wav":".audio.mka"),
            sources.Select(s=>s.Format).ToArray(),OutputLayout,offset,LiveSampleRate);
        try{EnsureAudioInfo(offset);}
        catch{encoder.Dispose();throw;}
        foreach(var source in sources)
        {
            long first=AudioFrameAt(start,source.Format.SampleRate);
            source.StartFrame=source.Frames=source.NextPacketFrame=first;
            source.AdvanceInput(first);
        }
        liveOffset=offset;
        live=encoder;
        live.Failed+=SetFailure;
    }
    void Prepare(string id,DataFlow flow,string path,bool enabled)
    {
        try{Add(id,flow,path,enabled);}
        catch(Exception e)when(!enabled&&e is (System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or NotSupportedException or UnauthorizedAccessException)){}
    }
    void Add(string id,DataFlow flow,string path,bool enabled)
    {
        using var enumerator=new MMDeviceEnumerator();
        var device=string.IsNullOrEmpty(id)?enumerator.GetDefaultAudioEndpoint(flow,Role.Multimedia):enumerator.GetDevice(id);
        AudioClient? client=null;
        TimestampedWasapiCapture? capture=null;
        try
        {
            client=device.AudioClient;
            var mixFormat=client.MixFormat;
            capture=new TimestampedWasapiCapture(client,mixFormat,flow==DataFlow.Render);
            var source=new Source{Capture=capture,Device=device,Format=mixFormat,Path=path,Index=sources.Count,Microphone=flow==DataFlow.Capture,Enabled=enabled};
            sources.Add(source);
            capture.DataAvailable+=(buffer,offset,length,timestamp,estimate,receivedAt,silent)=>
                ProcessPacketCore(source,buffer,offset,length,timestamp,estimate,receivedAt,silent);
            capture.RecordingStopped+=(error,cleanupError)=>OnSourceStopped(source,error,cleanupError);
        }
        catch{if(capture is not null)capture.Dispose();else client?.Dispose();device.Dispose();throw;}
    }
    internal void FeedForTest(int index,byte[] buffer,long? timestamp=null)=>
        OnData(sources[index],buffer,buffer.Length,timestamp,false,limitToClock:timestamp.HasValue);
    internal void FeedUntimedCaptureForTest(int index,byte[] buffer)=>
        OnData(sources[index],buffer,buffer.Length,null,false);
    internal void FeedUntimedBatchForTest(int index,byte[][] packets,long receivedAt)
    {
        var source=sources[index];
        int alignment=source.Format.BlockAlign;
        int remaining=packets.Sum(packet=>packet.Length/alignment);
        foreach(var packet in packets)
        {
            long estimate=TimestampedWasapiCapture.EstimatePacketStart(receivedAt,remaining,source.Format.SampleRate);
            ProcessPacketCore(source,packet,0,packet.Length,null,estimate,receivedAt,false);
            remaining-=packet.Length/alignment;
        }
    }
    void OnSourceStopped(Source source,Exception? error,Exception? cleanupError)
    {
        lock(gate)
        {
            if(error is not null&&!disposed)
            {
                source.DeviceError=error;
                if(source.Enabled)SetFailure(error);
                // The mixer still needs this input's silent packets for its timeline.
            }
            if(cleanupError is not null&&error is null&&!disposed)
                stopWarnings.Add(L.T("audio.stopCleanupWarning",L.T(source.Microphone?"ui.159":"ui.160"),cleanupError.HResult,cleanupError.Message));
            source.Stopped.TrySetResult();
        }
    }
    internal void FailSourceForTest(int index,Exception error,bool cleanup=false)=>
        OnSourceStopped(sources[index],cleanup?null:error,cleanup?error:null);

    void SetFailure(Exception error)
    {
        lock(gate){if(failure is not null||disposed)return;failure=error;}
        _=Task.Run(()=>Failed?.Invoke(error));
    }
    internal void ThrowIfFailed(){lock(gate){if(failure is not null)throw new IOException(L.T("ui.162"),failure);}live?.ThrowIfFailed();}
    static long AudioFrameAt(TimeSpan time,int rate,bool roundUp=false)
    {
        long seconds=time.Ticks/TimeSpan.TicksPerSecond;
        long fraction=time.Ticks%TimeSpan.TicksPerSecond;
        return seconds*rate+(fraction*rate+(roundUp?TimeSpan.TicksPerSecond-1:0))/TimeSpan.TicksPerSecond;
    }
    void StartClockSegment(long? boundary=null)
    {
        segmentElapsed=ClockElapsed;
        segmentStart=boundary is long timestamp?TimestampedWasapiCapture.PacketClockAt(timestamp):TimestampedWasapiCapture.PacketClockNow();
        if(boundary is long resume)clockAdjustment+=Stopwatch.GetElapsedTime(resume);
        clock.Start();
    }
    void OnData(Source source,byte[] buffer,int length,long? timestamp,bool silent,bool limitToClock=true)
        =>ProcessPacket(source,buffer,0,length,timestamp,
            TimestampedWasapiCapture.EstimatePacketStart(TimestampedWasapiCapture.PacketClockNow(),length/source.Format.BlockAlign,source.Format.SampleRate),
            silent,limitToClock);

    void ProcessPacket(Source source,byte[] buffer,int bufferOffset,int length,long? timestamp,long estimate,bool silent,bool limitToClock=true)
        =>ProcessPacketCore(source,buffer,bufferOffset,length,timestamp,estimate,
            estimate+length/source.Format.BlockAlign*TimeSpan.TicksPerSecond/source.Format.SampleRate,silent,limitToClock);

    long stopRequestedAt;
    bool inputFinished;
    void ProcessPacketCore(Source source,byte[] buffer,int bufferOffset,int length,long? timestamp,long estimate,long receivedAt,bool silent,bool limitToClock=true)
    {
        lock(gate)
        {
            if(!started||disposed||inputFinished||waitingForVideo||failure is not null||source.DeviceError is not null)return;
            bool safeUntimedTail=stopping&&limitToClock&&timestamp is null&&receivedAt<=stopRequestedAt
                &&source.Enabled&&!source.InputMayHaveBeenMuted;
            if(timestamp is null&&(paused||stopping&&!safeUntimedTail))return;
            if(live is null&&source.Writer is null)return;
            try
            {
                var format=source.Format;
                int packetFrames=length/format.BlockAlign;
                if(packetFrames==0)return;
                if(timestamp.HasValue)
                    foreach(var segment in closedSegments)
                        AppendSegment(segment.StartedAt,segment.Start,segment.End,open:false);
                if(!paused)AppendSegment(segmentStart,segmentElapsed,ClockElapsed,open:!stopping);

                void AppendSegment(long began,TimeSpan segmentTime,TimeSpan untilTime,bool open)
                {
                    long segmentFrame=AudioFrameAt(segmentTime,format.SampleRate);
                    long next=Math.Max(source.NextPacketFrame,segmentFrame);
                    long start=next;
                    long endFrame=AudioFrameAt(untilTime,format.SampleRate);
                    long? packetTime=timestamp;
                    if(packetTime is long tick)
                    {
                        start=segmentFrame+(long)Math.Round((tick-began)*(double)format.SampleRate/TimeSpan.TicksPerSecond);
                        if(!open&&start>=endFrame)return;
                        if(start>endFrame){start=next;packetTime=null;}
                        // Preserve the exact packet position near input changes. Once
                        // both positions clear the boundary, absorb clock jitter again.
                        long jitter=format.SampleRate/500;
                        if(open&&start>=segmentFrame&&Math.Abs(start-next)<=jitter&&
                            (source.LastInputChangeFrame is not long changeAt||Math.Min(start,next)-jitter>=changeAt))
                            start=next;
                    }
                    // Silence can advance the written position during a device
                    // gap. Re-anchor the first untimed packet after that gap
                    // only when this endpoint has no ambiguous mute or pause.
                    bool untimed=limitToClock&&packetTime is null;
                    if((open||safeUntimedTail)&&untimed&&source.Enabled&&!source.InputMayHaveBeenMuted)
                    {
                        long estimatedFrame=segmentFrame+(long)Math.Round((estimate-began)*(double)format.SampleRate/TimeSpan.TicksPerSecond);
                        // Ignore ordinary polling jitter. A batch returning
                        // queued packets is backdated by the whole batch size.
                        if(safeUntimedTail)start=Math.Min(estimatedFrame,endFrame-packetFrames);
                        else if(start<source.Frames||estimatedFrame-start>format.SampleRate/40)
                            start=Math.Max(Math.Max(start,source.Frames),Math.Min(estimatedFrame,endFrame-packetFrames));
                    }
                    long end=limitToClock?Math.Min(start+packetFrames,endFrame):start+packetFrames;
                    source.NextPacketFrame=Math.Max(next,end);
                    // Skip time already written and limit this packet to the
                    // active recording segment currently being processed.
                    long first=Math.Max(start,Math.Max(segmentFrame,source.Frames));
                    if(end<=first)return;
                    PadTo(source,first);
                    // Never guess whether samples belong to a muted or paused interval.
                    bool mutePacket=silent||untimed&&source.InputMayHaveBeenMuted;
                    while(first<end)
                    {
                        source.AdvanceInput(first);
                        long until=source.InputChanges.First is { } change?Math.Min(change.Value.Frame,end):end;
                        int offset=bufferOffset+(int)(first-start)*format.BlockAlign;
                        int bytes=(int)(until-first)*format.BlockAlign;
                        int gain=untimed?source.Gain:source.PacketGain;
                        if(mutePacket||!source.PacketEnabled||gain==0)WriteSilence(source,until-first);
                        else if(gain==100)Write(source,buffer,bytes,offset);
                        else
                        {
                            if(source.GainBuffer.Length<bytes)source.GainBuffer=new byte[bytes];
                            AudioGain.Apply(format,buffer.AsSpan(offset,bytes),source.GainBuffer.AsSpan(0,bytes),gain);
                            Write(source,source.GainBuffer,bytes);
                        }
                        source.Frames=first=until;
                    }
                }
            }
            catch(Exception error){SetFailure(error);}
        }
    }
    void Write(Source source,byte[] buffer,int count,int offset=0)
    {
        if(live is not null)live.Enqueue(source.Index,buffer,count,offset);
        else source.Writer!.Write(buffer,offset,count);
    }
    void WriteSilence(Source source,long frames)
    {
        int blockAlign=source.Format.BlockAlign;
        int chunkBytes=live is null?8192:65536;
        int chunkFrames=Math.Min(Math.Max(1,chunkBytes/blockAlign),(int)Math.Min(frames,int.MaxValue));
        var silence=source.Silence(live is null?chunkFrames*blockAlign:chunkBytes);
        if(live is null)
        {
            source.Writer!.WriteSilence(silence,checked(frames*blockAlign));
            return;
        }
        while(frames>0)
        {
            int count=(int)Math.Min(frames,chunkFrames);
            live.EnqueueSilence(source.Index,silence,count*blockAlign);
            frames-=count;
        }
    }
    void PadTo(Source source,long frames)
    {
        if(source.Frames>=frames||live is null&&source.Writer is null)return;
        WriteSilence(source,frames-source.Frames);
        source.Frames=frames;
        source.AdvanceInput(frames);
    }
    void PadSilence(object? unused)
    {
        lock(gate)
        {
            if(!started||stopping||waitingForVideo||failure is not null)return;
            try
            {
                // A silent loopback may never send a callback. Keep both FFmpeg inputs
                // flowing, leaving 200 ms for late device packets before inserting zeros.
                var through=paused&&Stopwatch.GetElapsedTime(pauseStartedAt)>=PacketGrace
                    ?ClockElapsed:ClockElapsed-PacketGrace;
                if(through>TimeSpan.Zero)
                {
                    foreach(var source in sources)PadTo(source,AudioFrameAt(through,source.Format.SampleRate));
                    while(closedSegments.Count>0&&closedSegments[0].End<=through)closedSegments.RemoveAt(0);
                }
            }
            catch(Exception error){SetFailure(error);}
        }
    }
    public void Start(bool waitForVideo=false)
    {
        lock(gate)
        {
            if(started)return;
            if(recordedInput)
            {
                if(Compressed)OpenLive(TimeSpan.Zero);
                else EnsureAudioInfo(0);
            }
            started=true;waitingForVideo=Compressed&&waitForVideo;
            foreach(var source in sources)
            {
                source.PacketEnabled=source.Enabled;
                source.PacketGain=source.Gain;
            }
            StartClockSegment();
        }
        foreach(var source in sources)
        {
            try{if(source.Enabled)StartSource(source);}
            catch(Exception error)
            {
                var wrapped=SourceStartError(source,error);
                lock(gate)clock.Stop();SetFailure(wrapped);throw wrapped;
            }
        }
        if(sources.Count>0)silenceTimer=new System.Threading.Timer(PadSilence,null,50,50);
    }
    static IOException SourceStartError(Source source,Exception error)=>new(
        L.T("audio.startError",L.T(source.Microphone?"ui.159":"ui.160"),error.HResult,error.Message),error);

    static void StartSource(Source source)
    {
        if(source.DeviceError is {} error)throw SourceStartError(source,error);
        if(source.CaptureStarted)return;
        source.Capture?.StartRecording();
        source.CaptureStarted=true;
    }
    void EnableSource(Source source,long frame,TimeSpan time)
    {
        if(OutputLayout.NeedsRouting)RequireSpeakerMask(source);
        if(Compressed)
        {
            StartSource(source);
            if(live is null)OpenLive(waitingForVideo?TimeSpan.Zero:time);
            return;
        }
        if(source.Writer is not null){StartSource(source);return;}
        var writer=new RecordingWaveWriter(source.Path,source.Format,frame);
        try{EnsureAudioInfo(0);StartSource(source);}
        catch
        {
            try{writer.Dispose();}
            finally{_ = RecordingTemporaryFiles.Cleanup([source.Path]);}
            throw;
        }
        source.Writer=writer;
        // The WAV records the timeline offset in its header, without writing
        // PCM for the interval before this input was first enabled.
        source.StartFrame=source.Frames=source.NextPacketFrame=frame;
    }
    static void RequireSpeakerMask(Source source)
    {
        if(source.Layout is null)throw new InvalidOperationException(L.T("audio.unknownLayout",source.Format.Channels));
    }
    public void SetGain(bool microphone,int percent)
    {
        if(percent is <0 or >300)throw new ArgumentOutOfRangeException(nameof(percent));
        lock(gate)
        {
            if(stopping||disposed)throw new InvalidOperationException(L.T("audio.toggleUnavailable"));
            var source=sources.FirstOrDefault(s=>s.Microphone==microphone)??throw new InvalidOperationException(L.T("audio.toggleUnavailable"));
            if(source.Gain==percent)return;
            if(source.CaptureStarted&&(source.Gain==0||percent==0))source.InputMayHaveBeenMuted=true;
            source.Gain=percent;
            if(started)RecordInputChange(source,AudioFrameAt(ClockElapsed,source.Format.SampleRate,roundUp:!paused));
        }
    }
    public void SetInputEnabled(bool microphone,bool enabled)
    {
        // Reject a pending lookup rather than enabling an input after the user has moved on.
        if(enabled)X265Availability.EnsureAudio(audioSettings);
        lock(gate)
        {
            if(stopping||disposed||!started)throw new InvalidOperationException(L.T("audio.toggleUnavailable"));
            var source=sources.FirstOrDefault(s=>s.Microphone==microphone)??throw new InvalidOperationException(L.T("audio.toggleUnavailable"));
            if(source.Enabled==enabled)return;
            TimeSpan time=ClockElapsed;
            long frame=AudioFrameAt(time,source.Format.SampleRate,roundUp:!paused);
            bool alreadyCapturing=source.CaptureStarted;
            if(enabled)
            {
                AudioEncodingOptions.Validate(audioSettings);
                AudioEncodingOptions.ValidateLayout(audioSettings,OutputLayout);
                EnableSource(source,frame,time);
                if(!alreadyCapturing&&!waitingForVideo)
                    source.NextPacketFrame=Math.Max(source.NextPacketFrame,frame);
            }
            // A newly opened endpoint cannot deliver pre-enable samples. An
            // already open endpoint may still deliver buffered muted samples.
            if(alreadyCapturing||paused)source.InputMayHaveBeenMuted=true;
            source.Enabled=enabled;
            RecordInputChange(source,frame);
            if(enabled)recordedInput=true;
        }
    }
    void RecordInputChange(Source source,long frame)
    {
        if(waitingForVideo)
        {
            source.PacketEnabled=source.Enabled;
            source.PacketGain=source.Gain;
        }
        else source.RecordInputChange(frame);
    }
    internal void BeginVideo()
    {
        lock(gate){if(!waitingForVideo||stopping)return;waitingForVideo=false;clock.Reset();clockAdjustment=TimeSpan.Zero;if(!paused)StartClockSegment();}
    }
    public void SetPaused(bool value)
    {
        lock(gate)SetPausedCore(value,null);
    }
    internal RecordingPauseBoundary SetRecordingPaused(bool value,Stopwatch videoClock)
    {
        // Capture the boundary while packet writes are excluded. The caller
        // can then wait for the camera without moving the audio boundary.
        lock(gate)
        {
            var boundary=RecordingPauseBoundary.Change(videoClock,value);
            SetPausedCore(value,boundary.Timestamp);
            return boundary;
        }
    }
    void SetPausedCore(bool value,long? boundary)
    {
        if(paused==value||stopping)return;
        if(value)
        {
            clock.Stop();
            pauseStartedAt=boundary??Stopwatch.GetTimestamp();
            if(boundary is long timestamp)AlignClockToBoundary(TimestampedWasapiCapture.PacketClockAt(timestamp));
            foreach(var source in sources)
                if(source.CaptureStarted)source.InputMayHaveBeenMuted=true;
            // Retain the old device-clock mapping for packets already gathered
            // before the pause, including packets delivered after a quick resume.
            if(started&&!waitingForVideo&&ClockElapsed>segmentElapsed)
                closedSegments.Add(new(segmentStart,segmentElapsed,ClockElapsed));
        }
        else StartClockSegment(boundary);
        paused=value;
    }
    public Task StopAsync()
    {
        lock(gate)return StopAtPacketClock(TimestampedWasapiCapture.PacketClockNow(),align:false);
    }
    internal Task StopRecording(Stopwatch videoClock,out RecordingPauseBoundary boundary)
    {
        lock(gate)
        {
            boundary=RecordingPauseBoundary.Change(videoClock,true);
            return StopAtPacketClock(TimestampedWasapiCapture.PacketClockAt(boundary.Timestamp),align:true);
        }
    }
    void AlignClockToBoundary(long packetClock)
    {
        if(!started||waitingForVideo)return;
        long activeTicks=Math.Max(0,packetClock-segmentStart);
        clockAdjustment=segmentElapsed+TimeSpan.FromTicks(activeTicks)-clock.Elapsed;
    }
    Task StopAtPacketClock(long packetClock,bool align)
    {
        if(stopTask is not null)return stopTask;
        stopping=true;
        stopRequestedAt=packetClock;
        clock.Stop();
        if(align&&!paused)AlignClockToBoundary(packetClock);
        return stopTask=Task.Run(StopCoreAsync);
    }
    async Task StopCoreAsync()
    {
        if(silenceTimer is not null)await silenceTimer.DisposeAsync().ConfigureAwait(false);
        if(started)
        {
            var active=sources.Where(s=>s.CaptureStarted&&s.Capture is not null).ToArray();
            foreach(var source in active)source.Capture!.StopRecording();
            await Task.WhenAll(active.Select(s=>s.Stopped.Task)).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }
        lock(gate)
        {
            inputFinished=true;
            if(failure is null&&(!waitingForVideo||live is not null))
                foreach(var source in sources)
                {
                    // Stop may win the race with BeginVideo. Do not include initialization time.
                    long last=waitingForVideo?source.StartFrame:AudioFrameAt(ClockElapsed,source.Format.SampleRate);
                    // A resampler can consume a few input samples without emitting
                    // a packet. Give each live pipe at least 5 ms when converting.
                    // PadTo only appends missing silence, preserving the start offset.
                    if(live is not null)
                    {
                        int rate=source.Format.SampleRate;
                        long minimum=rate==audioSettings.SampleRate?1:(rate+199L)/200;
                        last=Math.Max(last,source.StartFrame+minimum);
                    }
                    else if(source.StartFrame>0&&source.Frames==source.StartFrame)
                        last=Math.Max(last,source.StartFrame+1);
                    PadTo(source,last);
                }
            foreach(var source in sources)source.Writer?.Dispose();
        }
        if(live is not null)await live.CompleteAsync().ConfigureAwait(false);
        ThrowIfFailed();
    }
    public void Dispose()
    {
        lock(gate){if(disposed)return;disposed=true;stopping=true;clock.Stop();}
        silenceTimer?.Dispose();live?.Dispose();
        foreach(var source in sources){source.Capture?.Dispose();source.Writer?.Dispose();source.Device?.Dispose();}
    }
}
