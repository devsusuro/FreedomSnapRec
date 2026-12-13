using System.IO.MemoryMappedFiles;

namespace FreedomSnapRec;

// Experimental SDR transport shared by DirectDraw and D3D8-12 producers (BGRA8).
// The historical D3D12 channel name is retained as an internal IPC identifier.
internal sealed class D3D12GameSource : DirectRecordingSession.IGameReadbackSource
{
    internal sealed class SourceEnded(string message) : IOException(message);
    internal const string CaptureApi = "Direct3D12";
    const int Magic = 0x31435253, HeaderBytes = 32;
    internal const long CaptureTimeFlag=0x1000000000L;
    readonly MemoryMappedFile mapping;
    readonly MemoryMappedViewAccessor frames;
    readonly Mutex gate;
    readonly EventWaitHandle? ready,readbackIdle;
    readonly IntPtr window;
    readonly int processId;
    readonly Size nativeSize;
    GameOriginalFrame? original;
    byte[]? nativePixels;
    readonly long captureTimeOffset;
    long lastFrame,resumedAt,lastCaptureTime;
    bool discardRetainedFrame,originalPending,fullFrameContent;

    internal static string Channel(IntPtr window, int processId) =>
        FormattableString.Invariant($@"Local\SnapRec.D3D12.{processId}.{window.ToInt64():X16}");

    internal static bool Available(CaptureWindow target)
        =>Available(target.Handle,target.ProcessId);

    internal static bool Available(IntPtr window,int processId)
    {
        try
        {
            using var map = MemoryMappedFile.OpenExisting(Channel(window,processId), MemoryMappedFileRights.Read);
            using var header = map.CreateViewAccessor(0, HeaderBytes, MemoryMappedFileAccess.Read);
            if(header.ReadInt32(0)!=Magic||header.ReadInt32(12)!=0)return false;
            if((header.ReadInt64(24)&0x100000000L)!=0)
            {
                if(!EventWaitHandle.TryOpenExisting(Channel(window,processId)+".request",out var owner))return false;
                using(owner)if(!owner.WaitOne(0))return false;
            }
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (ArgumentException) { return false; }
    }

    internal static (bool RequiresRequest,long Sequence,bool DirectDraw) ProducerState(IntPtr window,int pid)
    {
        try{using var map=MemoryMappedFile.OpenExisting(Channel(window,pid),MemoryMappedFileRights.Read);using var header=map.CreateViewAccessor(0,HeaderBytes,MemoryMappedFileAccess.Read);long flags=header.ReadInt64(24);return((flags&0x100000000L)!=0,header.ReadInt64(16),(flags&0x200000000L)!=0);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){return default;}
    }

    internal static void Validate(Settings settings)
    {
        if(HdrRecordingOptions.Enabled(settings)){GameHdrGameSource.Validate(settings);return;}
        if (settings.EncodingMode != "Direct")
            throw new InvalidOperationException(L.T("capture.game.sdrDirect"));
    }

    internal static Rectangle Prepare(Settings settings)
    {
        var bounds = WindowCapture.Prepare(settings);
        using var source = new D3D12GameSource(settings);
        return new Rectangle(bounds.Location, source.Size);
    }

    Size Size { get; }
    internal Size FrameSize=>Size;
    internal bool IsDirectDraw { get; }
    internal Rectangle FrameContentBounds=>fullFrameContent||Size==nativeSize
        ?new Rectangle(Point.Empty,Size):GameOriginalFrame.FitBounds(nativeSize,Size);

    internal D3D12GameSource(Settings settings,Size? outputSize=null)
    {
        window = new IntPtr(settings.CaptureWindowHandle);
        processId = settings.CaptureWindowProcessId;
        string name = Channel(window, processId);
        MemoryMappedFile? map = null;
        MemoryMappedViewAccessor? view = null;
        Mutex? acquiredGate = null;
        try
        {
            if (!WindowCapture.OwnedBy(window, processId))
                throw new IOException();
            map = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
            using var header = map.CreateViewAccessor(0, HeaderBytes, MemoryMappedFileAccess.Read);
            if (header.ReadInt32(0) != Magic || header.ReadInt32(12) != 0)
                throw new IOException();
            long flags=header.ReadInt64(24);
            IsDirectDraw=(flags&0x200000000L)!=0;
            if((flags&1)!=0)throw new InvalidOperationException(L.T("capture.game.hdrInputNeedsHdr"));
            Size = nativeSize = new Size(header.ReadInt32(4), header.ReadInt32(8));
            long payloadBytes = (long)nativeSize.Width * nativeSize.Height * 4;
            if (!ResolutionPresets.Valid(nativeSize) || ((nativeSize.Width | nativeSize.Height) & 1) != 0 || payloadBytes > 512L * 1024 * 1024)
                throw new IOException();
            long end=HeaderBytes+payloadBytes;
            if((flags&CaptureTimeFlag)!=0)captureTimeOffset=end;
            view = map.CreateViewAccessor(0, end+(captureTimeOffset!=0?sizeof(long):0), MemoryMappedFileAccess.Read);
            acquiredGate = Mutex.OpenExisting(name + ".lock");
            EventWaitHandle.TryOpenExisting(name + ".ready",out ready);
            EventWaitHandle.TryOpenExisting(name + ".idle",out readbackIdle);
            gate = acquiredGate;
            mapping = map;
            frames = view;
            if(outputSize is {} fixedSize)
            {
                if(!ResolutionPresets.Valid(fixedSize)||((fixedSize.Width|fixedSize.Height)&1)!=0)throw new IOException();
                Size=fixedSize;
                return; // The first read can attach the original channel without probing its size here.
            }
            original=FindOriginal(out var originalSize);
            if(!originalSize.IsEmpty)Size=originalSize;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException or ArgumentException or InvalidOperationException)
        {
            view?.Dispose();
            map?.Dispose();
            acquiredGate?.Dispose();
            ready?.Dispose();readbackIdle?.Dispose();
            if(error is InvalidOperationException)throw;
            throw new InvalidOperationException(L.T("capture.game.unavailable"), error);
        }
    }

    GameOriginalFrame? FindOriginal(out Size size)
    {
        size=default;
        var timer=System.Diagnostics.Stopwatch.StartNew();
        GameOriginalFrame? candidate=null;
        try
        {
            do
            {
                if(!TrySnapshotOriginalSequence(out var sequence,out var stretchSize))continue;
                // The current composed frame can fill the original raster even when
                // this sequence has no separate original pixels.
                if(GameOriginalFrame.ValidSize(stretchSize))
                {
                    size=stretchSize;
                    return null;
                }
                if(sequence is not long frame)return null;
                candidate??=GameOriginalFrame.Open(window,processId);
                // The original producer is checked without holding the main frame mutex.
                if(candidate is not null&&candidate.Match(frame,out var matchedSize,wait:false)&&
                    TrySnapshotOriginalSequence(out var latest,out _)&&latest==frame)
                {
                    var matched=candidate;
                    candidate=null;
                    size=matchedSize;
                    return matched;
                }
                Thread.SpinWait(64);
            }while(timer.Elapsed.TotalMilliseconds<10);
            return null;
        }
        finally{candidate?.Dispose();}
    }

    Size DrawStretchSize(long flags)=>IsDirectDraw
        ?new((int)((flags>>1)&0x7fff),(int)((flags>>16)&0x7fff)):Size.Empty;

    bool TrySnapshotOriginalSequence(out long? sequence,out Size stretchSize)
    {
        sequence=null;
        stretchSize=default;
        try{if(!gate.WaitOne(1))return false;}
        catch(AbandonedMutexException){ /* The mutex was acquired. */ }
        try
        {
            long flags=frames.ReadInt64(24);
            stretchSize=DrawStretchSize(flags);
            if((flags&0x800000000L)!=0)sequence=frames.ReadInt64(16);
            return true;
        }
        finally{gate.ReleaseMutex();}
    }

    internal bool LastReadWasOriginal { get; private set; }
    public bool HasAsyncReadback=>readbackIdle is not null;
    public bool ReadbackIdle=>readbackIdle?.WaitOne(0)==true;
    public long LastCaptureTimestamp=>lastCaptureTime;
    public int Read(byte[] pixels)=>ReadThrough(pixels,long.MaxValue);
    public int ReadThrough(byte[] pixels,long lastAllowedTimestamp)=>ReadFrame(pixels,lastAllowedTimestamp,null);
    internal int ReadScreenshot(byte[] pixels,Action<long> reserveFallback)=>ReadFrame(pixels,long.MaxValue,reserveFallback);
    int ReadFrame(byte[] pixels,long lastAllowedTimestamp,Action<long>? reserveFallback)
    {
        byte[] fallback;
        bool stretch;
        LastReadWasOriginal=false;
        if (!WindowCapture.OwnedBy(window, processId))
            throw new SourceEnded(L.T("capture.game.ended"));
        if (pixels.Length != Size.Width * Size.Height * 4)
            throw new SourceEnded(L.T("capture.game.sizeChanged"));
        try
        {
            if (!gate.WaitOne(ready is null?0:8))
                return 0;
        }
        catch (AbandonedMutexException)
        {
            gate.ReleaseMutex();
            throw new SourceEnded(L.T("capture.game.ended"));
        }
        try
        {
            if (frames.ReadInt32(12) == 2) throw new SourceEnded(L.T("capture.game.resourcesChanged"));
            if (frames.ReadInt32(12) == 3) throw new SourceEnded(L.T("capture.game.colorChanged"));
            if (frames.ReadInt32(0) != Magic || frames.ReadInt32(12) != 0 || frames.ReadInt32(4) != nativeSize.Width || frames.ReadInt32(8) != nativeSize.Height)
                throw new SourceEnded(L.T("capture.game.sizeChanged"));
            long frame = frames.ReadInt64(16);
            long capturedAt=captureTimeOffset==0?0:frames.ReadInt64(captureTimeOffset);
            // A boundary read must leave a newer frame available to the resumed read.
            if(capturedAt>lastAllowedTimestamp)return 0;
            if(discardRetainedFrame){lastFrame=frame;discardRetainedFrame=false;return 0;}
            if (frame == lastFrame)
            {
                if(!originalPending||!ReadOriginal(frame,pixels,wait:false))return 0;
                originalPending=false;LastReadWasOriginal=fullFrameContent=true;return 1;
            }
            lastFrame = frame;
            originalPending=false;
            if(captureTimeOffset!=0)
            {
                if(capturedAt<resumedAt||capturedAt<lastCaptureTime)return 0;
                lastCaptureTime=capturedAt;
            }
            long flags=frames.ReadInt64(24);
            bool hasOriginal=(flags&0x800000000L)!=0;
            LastReadWasOriginal=hasOriginal&&ReadOriginal(frame,pixels,wait:true);
            if(LastReadWasOriginal){fullFrameContent=true;return 1;}
            originalPending=hasOriginal;
            if(Size==nativeSize){GameFrameMemory.Copy(frames,HeaderBytes,pixels);return 1;}
            // The DirectDraw producer stores the source size of the last full-raster stretch.
            stretch=DrawStretchSize(flags)==Size;
            int bytes=checked(nativeSize.Width*nativeSize.Height*4);
            if(reserveFallback is null)fallback=nativePixels??=GC.AllocateUninitializedArray<byte>(bytes);
            else
            {
                reserveFallback(pixels.LongLength+bytes);
                fallback=GC.AllocateUninitializedArray<byte>(bytes);
            }
            GameFrameMemory.Copy(frames,HeaderBytes,fallback);
        }
        finally { gate.ReleaseMutex(); }
        // Scaling only needs the private copy, so the producer can publish again.
        GameOriginalFrame.Fit(fallback,nativeSize,pixels,Size,stretch);
        fullFrameContent=stretch;
        return 1;
    }

    bool ReadOriginal(long frame,byte[] pixels,bool wait)
    {
        // DirectDraw can start publishing its original channel after recording begins.
        original??=GameOriginalFrame.Open(window,processId);
        return original?.Match(frame,out _,pixels,Size,resumedAt,wait)==true;
    }
    public void MoveTo(Point location) { }
    public void ResumeCapture(long timestamp,bool discardedRead)
    {
        resumedAt=timestamp;
        originalPending=false;
        // A producer already loaded before the update may still publish the old header.
        discardRetainedFrame=captureTimeOffset==0;
    }
    public void WaitForUpdate()
    {
        if(ready is null)Thread.Sleep(1);
        else ready.WaitOne(5);
    }
    public void Dispose()
    {
        original?.Dispose();
        readbackIdle?.Dispose();
        ready?.Dispose();
        gate.Dispose();
        frames.Dispose();
        mapping.Dispose();
    }
}

