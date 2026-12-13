using System.Runtime.ExceptionServices;

namespace FreedomSnapRec;

// Captures, cursor commands and destruction stay on the owning thread. The
// compositor may poll a read without waiting for another monitor's driver.
internal sealed class DesktopTileWorker : DirectRecordingSession.IFrameSource, DirectRecordingSession.ICursorFrameSource
{
    readonly object gate=new();
    readonly Thread thread;
    internal readonly Rectangle InitialArea;
    internal readonly bool InitialCursor;
    Action<DirectRecordingSession.IFrameSource>? command;
    (Action<DirectRecordingSession.IFrameSource> Apply,TaskCompletionSource Done)? cursorCommand;
    ExceptionDispatchInfo? openError,commandError,readError;
    byte[]? readBuffer;
    DesktopTilePointer? readPointer;
    internal Rectangle EmbeddedCursor{get;private set;}
    bool readTile,requireTilePixels,supportsPointerTiles;
    bool retainBuffer;
    Rectangle visibleCrop;
    int result;
    bool opened,closing,reading,discardRead;
    Point? pendingMove;
    long pendingResume;
    bool discardCached;
    internal bool Finished=>!thread.IsAlive;
    internal bool OpenFinished{get{lock(gate)return opened;}}
    internal bool ReadInProgress{get{lock(gate)return reading;}}
    internal bool SupportsPointerTiles{get{lock(gate)return supportsPointerTiles;}}

    internal DesktopTileWorker(Settings settings,Func<Settings,DirectRecordingSession.IFrameSource> factory)
    {
        InitialArea=settings.Area;InitialCursor=settings.Cursor;
        thread=new Thread(()=>Run(settings,factory)){IsBackground=true,Name="Desktop output capture"};
        thread.Start();
    }
    void Run(Settings settings,Func<Settings,DirectRecordingSession.IFrameSource> factory)
    {
        DirectRecordingSession.IFrameSource? source=null;
        try{source=factory(settings);}
        catch(Exception e){openError=ExceptionDispatchInfo.Capture(e);}
        lock(gate){supportsPointerTiles=source is DirectRecordingSession.IDesktopTileSource;opened=true;Monitor.PulseAll(gate);}
        if(source is null)return;
        using(source)
        {
            while(true)
            {
                Action<DirectRecordingSession.IFrameSource>? action;
                (Action<DirectRecordingSession.IFrameSource> Apply,TaskCompletionSource Done)? cursor;
                byte[]? buffer;
                Point? move;long resume;bool invalidate,tile,needPixels,retain;
                Rectangle crop;
                lock(gate)
                {
                    while(!closing&&!reading&&command is null&&cursorCommand is null)Monitor.Wait(gate);
                    if(closing)return;
                    action=command;cursor=action is null?cursorCommand:null;buffer=readBuffer;
                    if(action is null&&cursor is null&&discardRead){reading=false;result=0;readError=null;Monitor.PulseAll(gate);continue;}
                    move=pendingMove;resume=pendingResume;invalidate=discardCached;tile=readTile;
                    needPixels=requireTilePixels;retain=retainBuffer;crop=visibleCrop;
                    pendingMove=null;pendingResume=0;discardCached=false;
                }
                ExceptionDispatchInfo? error=null;int hr=0;DesktopTilePointer? pointer=null;
                try
                {
                    if(move.HasValue)source.MoveTo(move.Value);
                    if(resume!=0)source.ResumeCapture(resume,invalidate);
                    if(action is null&&cursor is null&&source is DirectRecordingSession.NativeSource target)target.SetVisibleCrop(crop);
                    if(action is not null)action(source);
                    else if(cursor is {} change)change.Apply(source);
                    else if(tile&&source is DirectRecordingSession.IDesktopTileSource tiled)hr=tiled.ReadTile(buffer!,out pointer,needPixels);
                    else if(retain&&source is DirectRecordingSession.NativeSource direct)hr=direct.ReadRecordingBuffer(buffer!);
                    else hr=source.Read(buffer!);
                }
                catch(Exception e){error=ExceptionDispatchInfo.Capture(e);}
                lock(gate)
                {
                    if(action is not null){commandError=error;command=null;}
                    else if(cursor is {} change)
                    {
                        cursorCommand=null;
                        if(error is null)change.Done.TrySetResult();else change.Done.TrySetException(error.SourceException);
                    }
                    else{
                        readError=error;result=hr;readPointer=pointer;reading=false;
                        if(hr==1&&!discardRead)EmbeddedCursor=source is DirectRecordingSession.NativeSource native?native.EmbeddedCursor:pointer?.EmbeddedBounds??default;
                    }
                    Monitor.PulseAll(gate);
                }
            }
        }
    }
    internal bool IsOpen()=>CheckOpen(false);
    internal void WaitForOpen()=>CheckOpen(true);
    bool CheckOpen(bool wait)
    {
        lock(gate)
        {
            while(wait&&!opened)Monitor.Wait(gate);
            if(!opened)return false;
            openError?.Throw();return true;
        }
    }
    internal bool BeginRead(byte[] pixels,bool tile=false,bool needPixels=false,Rectangle crop=default,bool retain=false)
    {
        lock(gate)
        {
            if(readBuffer is not null)return false;
            ObjectDisposedException.ThrowIf(closing,this);
            readBuffer=pixels;reading=true;discardRead=false;readTile=tile;readPointer=null;
            requireTilePixels=needPixels;visibleCrop=crop;retainBuffer=retain;
            Monitor.PulseAll(gate);
            return true;
        }
    }
    internal int TakeRead(int waitMs,out byte[]? pixels)=>TakeRead(waitMs,out pixels,out _);
    internal int TakeRead(int waitMs,out byte[]? pixels,out DesktopTilePointer? pointer)
    {
        lock(gate)
        {
            pixels=null;pointer=null;
            if(reading&&waitMs>0)Monitor.Wait(gate,waitMs);
            if(waitMs<0)while(reading)Monitor.Wait(gate);
            if(reading||readBuffer is null)return 0;
            pixels=readBuffer;readBuffer=null;
            readError?.Throw();
            if(!discardRead)pointer=readPointer;
            return discardRead&&result>=0?0:result;
        }
    }
    internal void DiscardRead()
    {
        lock(gate){if(readBuffer is not null)discardRead=true;}
    }
    public int Read(byte[] pixels)=>Read(pixels,false);
    internal int Read(byte[] pixels,bool retain)
    {
        BeginRead(pixels,retain:retain);
        int hr=TakeRead(-1,out var original);
        if(hr==1&&!ReferenceEquals(original,pixels))original!.AsSpan().CopyTo(pixels);
        return hr;
    }
    void Control(Action<DirectRecordingSession.IFrameSource> action)
    {
        lock(gate)
        {
            ObjectDisposedException.ThrowIf(closing,this);
            while(reading)Monitor.Wait(gate);
            discardRead=true;command=action;Monitor.PulseAll(gate);
            while(command is not null)Monitor.Wait(gate);
            commandError?.Throw();
        }
    }
    public void MoveTo(Point location)
    {
        lock(gate)
        {
            if(readBuffer is not null){pendingMove=location;discardRead=true;return;}
        }
        Control(source=>source.MoveTo(location));
    }
    public void ResumeCapture(long timestamp,bool discard)
    {
        lock(gate)
        {
            if(readBuffer is not null){pendingResume=timestamp;discardCached=true;discardRead=true;return;}
        }
        Control(source=>source.ResumeCapture(timestamp,discard));
    }
    public void SetCursorCapture(bool enabled)=>Control(source=>
    {
        if(source is DirectRecordingSession.ICursorFrameSource cursor)cursor.SetCursorCapture(enabled);
    });
    internal Task QueueCursor(bool enabled)=>Enqueue(source=>
    {
        if(source is DirectRecordingSession.ICursorFrameSource cursor)cursor.SetCursorCapture(enabled);
    });
    internal Task Prepare(Point? move,bool? cursor,long resume)=>Enqueue(source=>
    {
        if(move.HasValue)source.MoveTo(move.Value);
        if(cursor.HasValue&&source is DirectRecordingSession.ICursorFrameSource control)control.SetCursorCapture(cursor.Value);
        if(resume!=0)source.ResumeCapture(resume,false);
    });
    Task Enqueue(Action<DirectRecordingSession.IFrameSource> action)
    {
        lock(gate)
        {
            ObjectDisposedException.ThrowIf(closing,this);
            if(cursorCommand.HasValue)throw new InvalidOperationException("Cursor change already pending");
            var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            cursorCommand=(action,done);
            if(readBuffer is not null)discardRead=true;
            Monitor.PulseAll(gate);
            if(!reading)Monitor.Wait(gate,1);
            return done.Task;
        }
    }
    public void Dispose()
    {
        if(RequestClose())thread.Join();
    }
    internal bool RequestClose()
    {
        bool idle;
        lock(gate)
        {
            closing=true;idle=opened&&!reading&&command is null&&cursorCommand is null;
            cursorCommand?.Done.TrySetCanceled();Monitor.PulseAll(gate);
        }
        return idle;
    }
}
