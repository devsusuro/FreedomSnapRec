using System.Diagnostics;
using System.Threading.Channels;
namespace FreedomSnapRec;
internal sealed class WebcamLiveFrame(byte[] pixels,int width,int height,long version,long capturedAt,
    Action<byte[]>? recycle):IDisposable
{
    internal WebcamLiveFrame(byte[] pixels,int width,int height,long version,long capturedAt)
        :this(pixels,width,height,version,capturedAt,null){}
    int owners=1;
    internal byte[] Pixels{get;}=pixels;
    internal int Width{get;}=width;
    internal int Height{get;}=height;
    internal long Version{get;}=version;
    internal long CapturedAt{get;}=capturedAt;
    internal WebcamLiveFrame Retain(){if(recycle is not null)Interlocked.Increment(ref owners);return this;}
    public void Dispose(){if(recycle is not null&&Interlocked.Decrement(ref owners)==0)recycle(Pixels);}
}
internal interface IWebcamSharedFrames
{
    long LastCaptureAt{get;}
    void UseLatestOnly();
    void SetDiscarding(bool discard);
    void SetRecordingInput(bool enabled,long boundary);
    void CompleteInputEnable();
    void SuspendForPause(bool paused,long boundary);
    void CompleteResume();
    void CompleteForStop();
    // The caller owns one reference and releases it once done reading the pixels.
    Task<WebcamLiveFrame?> ReadShared(CancellationToken token);
    Task<WebcamLiveFrame?> ReadRecordingFrame(CancellationToken token);
}
// One camera process supplies a latest-only preview and a bounded recording subscription.
internal sealed class WebcamFrameHub:IAsyncDisposable
{
    readonly IWebcamFrames source;readonly CancellationTokenSource cancel=new();readonly object gate=new();
    readonly Stack<byte[]> reusableBuffers=new(3);
    readonly List<Lease> leases=new();readonly Task reading;WebcamLiveFrame? latest,pending;Exception? error;bool stopped,previewEnabled,hasStartedLease;long sequence,lastCaptureAt;
    readonly long openedAt;
    long firstCaptureAt;
    internal static readonly TimeSpan FirstFrameTimeout=TimeSpan.FromSeconds(10);
    internal string? DeviceId=>(source as WebcamRawFrames)?.DeviceId;
    internal WebcamAutomaticFormat? AutomaticFormat=>(source as IWebcamAutomaticFormat)?.AutomaticFormat;
    internal Exception? Error=>Volatile.Read(ref error);
    internal bool HasReceivedFrame=>Volatile.Read(ref lastCaptureAt)!=0;
    int subscriberCount;
    bool retiring;
    internal bool TryRetireUnused()
    {
        lock(gate)
        {
            if(subscriberCount!=0)return false;
            retiring=true;
            return true;
        }
    }
    internal bool HasSustainedInput
    {
        get
        {
            long first=Volatile.Read(ref firstCaptureAt);
            return first!=0&&Stopwatch.GetElapsedTime(first,Volatile.Read(ref lastCaptureAt))>=TimeSpan.FromSeconds(2);
        }
    }
    internal bool InputStalled
    {
        get
        {
            long capturedAt=Volatile.Read(ref lastCaptureAt);
            return capturedAt==0?Stopwatch.GetElapsedTime(openedAt)>=FirstFrameTimeout:CaptureStalled(capturedAt,CaptureRate(source));
        }
    }
    internal static double CaptureRate(IWebcamFrames frames)=>frames switch
    {
        WebcamRawFrames raw=>raw.InputRate,
        Lease lease=>lease.InputRate,
        _=>frames.Fps
    };
    internal static double CaptureTimeoutSeconds(double fps)=>fps>0?Math.Max(3,3/fps):3;
    internal static bool CaptureStalled(long capturedAt,double fps)=>
        Stopwatch.GetElapsedTime(capturedAt).TotalSeconds>CaptureTimeoutSeconds(fps);
    // Preview pixels are borrowed only for the duration of this synchronous render.
    internal bool UseLatest(Action<WebcamLiveFrame> render)
    {
        WebcamLiveFrame? frame;
        lock(gate)frame=latest?.Retain();
        using(frame){if(frame is null)return false;render(frame);return true;}
    }

    byte[] RentPixels(int length)
    {
        lock(reusableBuffers)return reusableBuffers.TryPop(out var pixels)?pixels:new byte[length];
    }
    void ReturnPixels(byte[] pixels)
    {
        lock(reusableBuffers)if(reusableBuffers.Count<3)reusableBuffers.Push(pixels);
    }
    void SetLatest(WebcamLiveFrame? frame)
    {
        var old=latest;latest=frame?.Retain();old?.Dispose();
    }
    internal void SetPreviewEnabled(bool enabled)
    {
        lock(gate)previewEnabled=enabled;
    }
    internal WebcamFrameHub(Settings settings,Func<Settings,IWebcamFrames>? factory=null):this(settings,factory,CancellationToken.None){}
    internal WebcamFrameHub(Settings settings,Func<Settings,IWebcamFrames>? factory,CancellationToken openingToken)
    {
        source=factory is null?new WebcamRawFrames(settings,openingToken):factory(settings);
        openedAt=Stopwatch.GetTimestamp();
        reading=Task.Run(Read);
    }
    async Task Read()
    {
        try
        {
            int frameBytes=checked(source.Width*source.Height*4);
            Action<byte[]> recycle=ReturnPixels;
            while(!cancel.IsCancellationRequested)
            {
                long captureSequence;
                lock(gate)
                {
                    captureSequence=++sequence;
                    if(hasStartedLease&&!previewEnabled&&!leases.Exists(lease=>lease.WantsPixels))SetLatest(null);
                }
                var pixels=RentPixels(frameBytes);
                try{await source.Read(pixels,cancel.Token).ConfigureAwait(false);}
                catch{ReturnPixels(pixels);throw;}
                long capturedAt=Stopwatch.GetTimestamp();
                if(firstCaptureAt==0)Volatile.Write(ref firstCaptureAt,capturedAt);
                Volatile.Write(ref lastCaptureAt,capturedAt);
                Volatile.Write(ref pending,new WebcamLiveFrame(pixels,source.Width,source.Height,captureSequence,capturedAt,recycle));
                lock(gate)PublishPending();
            }
        }
        catch(Exception e){if(!cancel.IsCancellationRequested){Volatile.Write(ref error,e);lock(gate){SetLatest(null);foreach(var lease in leases)lease.Fail(e);}}}
    }
    void PublishPending()
    {
        using var frame=Interlocked.Exchange(ref pending,null);
        if(frame is null||stopped)return;
        Publish(frame);
    }

    void Publish(WebcamLiveFrame frame)
    {
        // The device may deliver its first frame before the recorder starts reading.
        if(!hasStartedLease||previewEnabled||leases.Exists(lease=>lease.WantsPixels))SetLatest(frame);
        WebcamLiveFrame? heartbeat=null;
        foreach(var lease in leases)
        {
            // A subscriber that just turned on waits for an owned frame.
            if(frame.Version<lease.PublishFrom)continue;
            bool accepts=lease.AcceptsCapture(frame.CapturedAt);
            // OFF and pause need a wake-up, so only one heartbeat may wait.
            if(!accepts&&lease.HasPendingFrame)continue;
            var value=accepts?frame:heartbeat??=new([],0,0,frame.Version,frame.CapturedAt);
            lease.Enqueue(value);
        }
    }

    internal IWebcamFrames Subscribe()
    {
        lock(gate)
        {
            if(stopped||retiring)throw new ObjectDisposedException(nameof(WebcamFrameHub));if(error is {} e)throw new IOException(e.Message,e);
            var lease=new Lease(this,source);
            subscriberCount++;
            return lease;
        }
    }
    internal sealed class Lease:IWebcamFrames,IWebcamSharedFrames
    {
        readonly WebcamFrameHub owner;readonly Channel<WebcamLiveFrame> frames;int disposed;bool started;Exception? failure;
        public int Width{get;}public int Height{get;}public int Fps{get;}
        bool discarding,paused,preserveInputQueue,latestOnly;
        long firstSequence,pauseAt,offAt;
        bool pauseResumePending,inputEnablePending;
        // Keep the earliest frames within the existing queue limit while the
        // recorder is still applying a resume or input-enable transition.
        internal bool ResumePending=>pauseResumePending||inputEnablePending;
        internal bool WantsPixels=>!discarding&&!paused;
        internal bool AcceptsCapture(long capturedAt)=>
            (!discarding||preserveInputQueue&&capturedAt<offAt)&&(!paused||capturedAt<pauseAt);
        internal long PublishFrom{get;private set;}
        internal double InputRate=>CaptureRate(owner.source);
        public long LastCaptureAt
        {
            get
            {
                long capturedAt=Volatile.Read(ref owner.lastCaptureAt);
                return capturedAt==0?owner.openedAt:capturedAt;
            }
        }
        internal bool HasPendingFrame=>frames.Reader.Count>0;
        internal ChannelWriter<WebcamLiveFrame> Writer=>frames.Writer;
        internal Lease(WebcamFrameHub owner,IWebcamFrames source)
        {
            this.owner=owner;Width=source.Width;Height=source.Height;Fps=source.Fps;
            int capacity=Math.Max(1,Math.Min(16,(int)(32L*1024*1024/checked((long)Width*Height*4))));
            frames=Channel.CreateBounded<WebcamLiveFrame>(new BoundedChannelOptions(capacity){SingleReader=false,SingleWriter=false,FullMode=BoundedChannelFullMode.Wait});
        }
        internal void Fail(Exception error){failure=error;frames.Writer.TryComplete(error);ClearFrames();}
        void ClearFrames(){while(frames.Reader.TryRead(out var frame))frame.Dispose();}
        public void UseLatestOnly(){lock(owner.gate)latestOnly=true;}
        internal void Enqueue(WebcamLiveFrame frame)
        {
            if(failure is not null)return;
            // Overlay consumes the newest view, while recording retains its FIFO.
            if(latestOnly&&frame.Pixels.Length>0)ClearFrames();
            frame.Retain();
            if(Writer.TryWrite(frame))return;
            frame.Dispose();
            if(!ResumePending&&!latestOnly)Fail(new IOException(L.T("webcam.queueFull")));
        }
        public void SetDiscarding(bool discard)
        {
            lock(owner.gate)
            {
                if(discarding==discard)return;
                discarding=discard;
                // Advance at the user transition, including any device read in flight.
                firstSequence=PublishFrom=owner.sequence+1;
                ClearFrames();
            }
        }

        public void SetRecordingInput(bool enabled,long boundary)
        {
            lock(owner.gate)
            {
                preserveInputQueue=true;
                if(discarding==!enabled)return;
                discarding=!enabled;
                inputEnablePending=enabled;
                if(enabled)PublishFrom=owner.sequence+1;
                else{offAt=boundary;owner.PublishPending();}
            }
        }
        public void CompleteInputEnable(){lock(owner.gate)inputEnablePending=false;}

        public void SuspendForPause(bool value,long boundary)
        {
            lock(owner.gate)
            {
                if(paused==value)return;
                paused=value;
                pauseResumePending=!value;
                if(!value)PublishFrom=owner.sequence+1;
                else{pauseAt=boundary;owner.PublishPending();}
            }
        }
        public void CompleteResume(){lock(owner.gate)pauseResumePending=false;}

        public void CompleteForStop()
        {
            lock(owner.gate)
            {
                // A read can have finished while waiting for this lock.
                owner.PublishPending();
                owner.leases.Remove(this);
                started=true;
                Writer.TryComplete();
            }
        }

        public async Task Read(byte[] pixels,CancellationToken token)
        {
            WebcamLiveFrame? frame;
            do{frame=await ReadShared(token).ConfigureAwait(false);}while(frame is null);
            using(frame)Buffer.BlockCopy(frame.Pixels,0,pixels,0,pixels.Length);
        }

        public async Task<WebcamLiveFrame?> ReadShared(CancellationToken token)
        {
            var frame=await ReadRecordingFrame(token).ConfigureAwait(false);
            if(frame is {Pixels.Length:>0})return frame;
            frame?.Dispose();
            return null;
        }

        public async Task<WebcamLiveFrame?> ReadRecordingFrame(CancellationToken token)
        {
            lock(owner.gate)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed)!=0||owner.stopped,this);
                if(owner.error is {} error)throw new IOException(error.Message,error);
                if(!started)
                {
                    started=true;owner.hasStartedLease=true;owner.leases.Add(this);
                    if(WantsPixels&&owner.latest is {} initial&&initial.Version>=PublishFrom&&!CaptureStalled(initial.CapturedAt,InputRate))
                        Enqueue(initial);
                }
                if(failure is {} failed)throw new IOException(failed.Message,failed);
            }
            WebcamLiveFrame frame;
            try{frame=await frames.Reader.ReadAsync(token).ConfigureAwait(false);}
            catch(ChannelClosedException e) when(e.InnerException is {} cause)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(cause);
                throw;
            }
            lock(owner.gate)
            {
                if(Volatile.Read(ref disposed)==0&&failure is null&&
                    (frame.Pixels.Length==0||!discarding||preserveInputQueue)&&frame.Version>=firstSequence)return frame;
                frame.Dispose();
                return null;
            }
        }
        public void Dispose()
        {
            if(Interlocked.Exchange(ref disposed,1)!=0)return;
            lock(owner.gate)
            {
                owner.subscriberCount--;
                owner.leases.Remove(this);frames.Writer.TryComplete();ClearFrames();
            }
        }
    }
    public async ValueTask DisposeAsync()
    {
        lock(gate){if(stopped)return;stopped=true;SetLatest(null);PublishPending();foreach(var lease in leases)lease.Fail(new OperationCanceledException());leases.Clear();}
        cancel.Cancel();source.Dispose();try{await reading.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);}catch{}
        if(source is WebcamRawFrames raw)await raw.Released.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);cancel.Dispose();
    }
}
