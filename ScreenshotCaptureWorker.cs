using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Win32;
namespace FreedomSnapRec;

// Retained COM/D3D objects are created, read and destroyed on one dedicated MTA thread.
internal sealed class ScreenshotCaptureWorker : IDisposable
{
    internal interface ISession : IDisposable{int Read(byte[] pixels,int waitMs,long after);}
    internal interface IBackend
    {
        byte[] Normal(ScreenshotRequest request);
        byte[]? WindowSnapshot(ScreenshotRequest request);
        byte[] ScreenSnapshot(ScreenshotRequest request);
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
    static string Key(ScreenshotRequest r)=>$"{r.Window}:{r.WindowProcessId}:{r.Area}:{r.CaptureApi}:{r.Cursor}:{r.WindowClientOnly}";
    void Run()
    {
        ISession? session=null;string? key=null;int version=-1;long last=Stopwatch.GetTimestamp();
        void Clear(){session?.Dispose();session=null;key=null;}
        try
        {
            while(!jobs.IsCompleted)
            {
                if(!jobs.TryTake(out var work,100))
                {if(version!=Volatile.Read(ref generation)||Stopwatch.GetElapsedTime(last).TotalMilliseconds>=idleMs)Clear();continue;}
                var r=work.Request;
                try
                {
                    if(r is null){Clear();work.Done.TrySetResult(Array.Empty<byte>());continue;}
                    // A second DXGI duplication of the recording output is prohibited.
                    // Read current uncompressed desktop pixels instead, preserving cursor/area.
                    if(work.DesktopSnapshot&&r.Window==IntPtr.Zero&&r.CaptureApi=="DesktopDuplication")
                    {Clear();work.Done.TrySetResult(backend.ScreenSnapshot(r));continue;}
                    if(r.ProcessingMode!="Speed"){Clear();work.Done.TrySetResult(backend.Normal(r));continue;}
                    var direct=backend.WindowSnapshot(r);
                    if(direct is not null){Clear();work.Done.TrySetResult(direct);continue;}
                    byte[]? result=null;bool desktop=r.Window==IntPtr.Zero&&r.CaptureApi=="DesktopDuplication";
                    for(int attempt=0;attempt<2&&result is null;attempt++)
                    {
                        int current=Volatile.Read(ref generation);
                        try
                        {
                            string wanted=Key(r);if(key!=wanted||version!=current)Clear();
                            long after=(long)(Stopwatch.GetTimestamp()*(10000000.0/Stopwatch.Frequency));
                            if(session is null){session=backend.Open(r);key=wanted;version=current;}
                            var pixels=new byte[checked(r.Area.Width*r.Area.Height*4)];
                            var watch=Stopwatch.StartNew();
                            while(watch.ElapsedMilliseconds<(desktop?80:150))
                            {
                                int status=session.Read(pixels,desktop?5:0,after);
                                if(status<0)throw new IOException(L.T("capture.readError",status));
                                if(status>0){result=pixels;break;}Thread.Sleep(desktop?1:5);
                            }
                            if(current!=Volatile.Read(ref generation)){Clear();result=null;continue;}
                            if(result is null)
                            {
                                if(desktop)result=backend.ScreenSnapshot(r);
                                else{Clear();result=backend.Normal(r);}
                            }
                            break;
                        }
                        catch{Clear();if(attempt==1)result=backend.Normal(r);}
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
