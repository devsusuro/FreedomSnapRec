using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Win32;
namespace FreedomSnapRec;

// Retained COM/D3D objects are created, read and destroyed on one dedicated MTA thread.
internal sealed class ScreenshotCaptureWorker : IDisposable
{
    internal interface ISession : IDisposable{int Read(ScreenshotRequest request,byte[] pixels,int waitMs,long after);}
    internal interface IBackend
    {
        byte[] Normal(ScreenshotRequest request,byte[]? buffer=null);
        byte[]? WindowSnapshot(ScreenshotRequest request,ref byte[]? buffer);
        byte[] ScreenSnapshot(ScreenshotRequest request,byte[]? buffer=null);
        ISession Open(ScreenshotRequest request);
    }
    sealed record Work(ScreenshotRequest? Request,TaskCompletionSource<byte[]> Done,bool DesktopSnapshot=false);
    readonly object gate=new();readonly BlockingCollection<Work> jobs=new();
    readonly IBackend backend;readonly int idleMs;
    Thread? thread;bool disposed,eventsAttached;int generation;
    internal ScreenshotCaptureWorker(IBackend? backend=null,int idleMs=30000){this.backend=backend??new ScreenshotService.NativeBackend();this.idleMs=idleMs;}
    internal void Invalidate()=>Interlocked.Increment(ref generation);
    void DisplayChanged(object? sender,EventArgs e)=>Invalidate();
    void PowerChanged(object sender,PowerModeChangedEventArgs e)=>Invalidate();
    internal Task<byte[]> ReadAsync(ScreenshotRequest request,bool desktopSnapshot=false)
    {
        lock(gate)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            if(thread is null)
            {
                try{SystemEvents.DisplaySettingsChanged+=DisplayChanged;eventsAttached=true;SystemEvents.PowerModeChanged+=PowerChanged;}catch(Exception e) when(e is InvalidOperationException or System.Runtime.InteropServices.ExternalException or NotSupportedException){}
                thread=new Thread(Run){IsBackground=true,Name="Screenshot capture"};thread.SetApartmentState(ApartmentState.MTA);thread.Start();
            }
            var done=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);jobs.Add(new(request,done,desktopSnapshot));return done.Task;
        }
    }
    // Release retained duplication before recording opens the same monitor.
    // COM resources stay owned by the capture thread; acknowledgement closes the race.
    internal void ReleaseSession()
    {
        Task completion;
        lock(gate)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            if(thread is null)return;
            var done=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            jobs.Add(new(null,done));completion=done.Task;
        }
        completion.GetAwaiter().GetResult();
    }
    readonly record struct SessionKey(IntPtr Window,int Process,Rectangle Area,string Api,bool Cursor,
        bool ClientOnly,Rectangle? Crop,Rectangle? Monitor);

    static SessionKey Key(ScreenshotRequest r)
    {
        Rectangle area=r.Area;
        Rectangle? monitor=null;
        // CreateForWindow follows its HWND. Only the key may ignore the absolute
        // position of a verified client rectangle wholly inside one monitor.
        if(r.Window!=IntPtr.Zero&&r.WindowProcessId>0&&r.WindowClientOnly&&
            r.CaptureApi=="WindowsGraphicsCapture"&&r.ClientCrop is {} crop&&crop.Size==area.Size)
        {
            var bounds=Screen.FromRectangle(area).Bounds;
            if(bounds.Contains(area)){monitor=bounds;area.Location=Point.Empty;}
        }
        return new(r.Window,r.WindowProcessId,area,r.CaptureApi,r.Cursor,r.WindowClientOnly,r.ClientCrop,monitor);
    }
    void Run()
    {
        ISession? session=null;SessionKey? key=null;int version=-1;long last=Stopwatch.GetTimestamp();
        void Clear(){var previous=session;session=null;key=null;previous?.Dispose();}
        try
        {
            while(!jobs.IsCompleted)RunOne();

            // Drop the task and its pixel buffer from the worker stack before the next wait.
            [MethodImpl(MethodImplOptions.NoInlining)]
            void RunOne()
            {
                // Only an open capture session needs expiry and invalidation checks.
                // Adding a job or completing the collection wakes an indefinite wait.
                if(!jobs.TryTake(out var work,session is null?Timeout.Infinite:100))
                {
                    if(version!=Volatile.Read(ref generation)||Stopwatch.GetElapsedTime(last).TotalMilliseconds>=idleMs)Clear();
                    return;
                }
                var r=work.Request;
                try
                {
                    if(r is null){Clear();work.Done.TrySetResult(Array.Empty<byte>());return;}
                    // A second DXGI duplication of the recording output is prohibited.
                    // Read current uncompressed desktop pixels instead, preserving cursor/area.
                    if(work.DesktopSnapshot&&r.Window==IntPtr.Zero&&r.CaptureApi=="DesktopDuplication")
                    {Clear();work.Done.TrySetResult(backend.ScreenSnapshot(r));return;}
                    if(r.ProcessingMode!="Speed"){Clear();work.Done.TrySetResult(backend.Normal(r));return;}
                    // One scratch array per job. Never recycle an image handed to the save queue.
                    byte[]? buffer=null;
                    var direct=backend.WindowSnapshot(r,ref buffer);
                    if(direct is not null){Clear();work.Done.TrySetResult(direct);return;}
                    byte[]? result=null;bool desktop=r.Window==IntPtr.Zero&&r.CaptureApi=="DesktopDuplication";
                    for(int attempt=0;attempt<2;attempt++)
                    {
                        int current=Volatile.Read(ref generation);
                        try
                        {
                            var wanted=Key(r);
                            if(key!=wanted||version!=current)Clear();
                            long after=(long)(Stopwatch.GetTimestamp()*(10000000.0/Stopwatch.Frequency));
                            if(session is null){session=backend.Open(r);key=wanted;version=current;}
                            buffer=ScreenshotService.CaptureBuffer(r,buffer);
                            var watch=Stopwatch.StartNew();
                            while(watch.ElapsedMilliseconds<(desktop?80:150))
                            {
                                int status=session.Read(r,buffer,desktop?5:0,after);
                                if(status<0)throw new IOException(L.T("capture.readError",status));
                                if(status>0){result=buffer;break;}Thread.Sleep(desktop?1:5);
                            }
                            if(current!=Volatile.Read(ref generation)){Clear();result=null;continue;}
                            if(result is null&&desktop)result=backend.ScreenSnapshot(r,buffer);
                        }
                        catch(WindowCaptureRejectedException) when(backend is ScreenshotService.NativeBackend native)
                        {
                            Clear();
                            result=native.PrintClient(r,buffer);
                            break;
                        }
                        catch(Exception e) when(e is IOException or InvalidOperationException)
                        {
                            Clear();
                            if(attempt==0)continue;
                        }
                        if(result is null)
                        {
                            Clear();
                            // Preserve one recovery for a read/open error, but never replay a timeout.
                            try{result=backend.Normal(r,buffer);}
                            catch(Exception e) when(attempt==0 && (e is IOException or InvalidOperationException)){continue;}
                        }
                        break;
                    }
                    if(result is null)throw new IOException(L.T("screenshot.timeout"));
                    work.Done.TrySetResult(result);
                }
                catch(Exception e){Clear();work.Done.TrySetException(e);}
                finally{last=Stopwatch.GetTimestamp();}
            }
        }
        finally{Clear();jobs.Dispose();}
    }
    public void Dispose()
    {
        lock(gate)
        {
            if(disposed)return;disposed=true;
            if(eventsAttached){SystemEvents.DisplaySettingsChanged-=DisplayChanged;SystemEvents.PowerModeChanged-=PowerChanged;}
            if(thread is null){jobs.Dispose();return;}jobs.CompleteAdding();
        }
        thread.Join(1000);
    }
}
