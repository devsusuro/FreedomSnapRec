namespace FreedomSnapRec;

// Reserve raw image bytes before capture; a single worker compresses/writes in FIFO order.
internal sealed class ScreenshotSaveQueue
{
    internal sealed class Lease : IDisposable
    {
        internal readonly ScreenshotSaveQueue Owner;internal long Bytes;
        internal bool Submitted,Released;
        internal Lease(ScreenshotSaveQueue owner,long bytes){Owner=owner;Bytes=bytes;}
        public void Dispose()=>Owner.Release(this);
    }
    sealed record Job(Lease Lease,ScreenshotRequest Request,byte[] Pixels,DateTime Timestamp,TaskCompletionSource<string> Completion);
    readonly object gate=new();readonly Queue<Job> jobs=new();
    readonly Func<ScreenshotRequest,byte[],DateTime,string> save;
    bool running;long used;int count;
    internal const int MaxImages=64;
    internal ScreenshotSaveQueue(Func<ScreenshotRequest,byte[],DateTime,string>? save=null){this.save=save??((r,p,t)=>ScreenshotService.Save(r,p,t));}
    internal static long SaveBufferBytes(ScreenshotRequest request)
    {
        // The job retains its input while the save worker creates cropped buffers.
        int buffers=1;
        if(request.WindowPadding is not null)buffers++;
        if(request.AutoCropBackground)buffers++;
        return checked((long)request.Area.Width*request.Area.Height*4*buffers);
    }
    internal long UsedBytes{get{lock(gate)return used;}}
    internal int PendingCount{get{lock(gate)return count;}}
    internal Lease? TryReserve(long bytes,int memoryMB)
    {
        long limit=(long)Math.Clamp(memoryMB,16,4096)*1024*1024;
        lock(gate)
        {
            if(bytes<1||bytes>limit||used>limit-bytes||count>=MaxImages)return null;
            used+=bytes;count++;return new Lease(this,bytes);
        }
    }
    internal bool TryGrow(Lease lease,long bytes,int memoryMB)
    {
        long limit=(long)Math.Clamp(memoryMB,16,4096)*1024*1024;
        lock(gate)
        {
            if(lease.Owner!=this||lease.Released||lease.Submitted)return false;
            if(bytes<=lease.Bytes)return true;
            long extra=bytes-lease.Bytes;
            if(used>limit-extra)return false;
            used+=extra;lease.Bytes=bytes;return true;
        }
    }
    void Release(Lease lease,bool completed=false)
    {
        lock(gate){if(lease.Owner!=this||lease.Released||lease.Submitted&&!completed)return;lease.Released=true;used-=lease.Bytes;count--;}
    }
    internal Task<string> Enqueue(Lease lease,ScreenshotRequest request,byte[] pixels,DateTime timestamp)
    {
        long length=checked((long)request.Area.Width*request.Area.Height*4);
        long saveBytes=SaveBufferBytes(request);
        var done=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock(gate)
        {
            if(lease.Owner!=this||lease.Released||lease.Submitted||pixels.LongLength!=length||lease.Bytes<saveBytes)throw new InvalidOperationException("Invalid screenshot queue reservation.");
            jobs.Enqueue(new(lease,request,pixels,timestamp,done));
            used-=lease.Bytes-saveBytes;lease.Bytes=saveBytes;
            lease.Submitted=true;
            if(!running){running=true;_ = Task.Run(Drain);}
        }
        return done.Task;
    }
    void Drain()
    {
        while(true)
        {
            Job job;lock(gate){if(!jobs.TryDequeue(out job!)){running=false;return;}}
            string? path=null;Exception? failure=null;
            try{path=save(job.Request,job.Pixels,job.Timestamp);}catch(Exception e){failure=e;}
            finally{Release(job.Lease,completed:true);}
            if(failure is null)job.Completion.TrySetResult(path!);else job.Completion.TrySetException(failure);
        }
    }
}
