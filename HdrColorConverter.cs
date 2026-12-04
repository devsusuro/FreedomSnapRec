using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// One GPU context per recording. Automatic mode can fall back to CPU conversion.
internal sealed class HdrColorConverter:IDisposable
{
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_gpu_open(int w,int h,out IntPtr handle);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_gpu_open_adapter(int w,int h,uint low,int high,out IntPtr handle);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode)]static extern int rr_hdr_gpu_default_adapter(System.Text.StringBuilder name,int count);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_gpu_convert(IntPtr handle,byte[] source,int length,[Out]byte[] dest,int capacity);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern void rr_hdr_gpu_close(IntPtr handle);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode)]static extern int rr_hdr_gpu_adapter(IntPtr handle,System.Text.StringBuilder name,int count);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_gpu_open_444(int w,int h,int selectAdapter,uint low,int high,out IntPtr handle);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_gpu_open_hlg(int w,int h,int selectAdapter,uint low,int high,out IntPtr handle);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_gpu_open_hlg_444(int w,int h,int selectAdapter,uint low,int high,out IntPtr handle);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_gpu_open_p010(int w,int h,int selectAdapter,uint low,int high,int hlg,out IntPtr handle);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_gpu_enable_async(IntPtr handle);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_gpu_submit(IntPtr handle,byte[] source,int length);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_gpu_try_read(IntPtr handle,[Out]byte[] dest,int capacity);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_gpu_vendor(IntPtr handle,out uint vendor);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_gpu_wait_handle(IntPtr handle,out IntPtr ready);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_hdr_gpu_open_422(int w,int h,int selectAdapter,uint low,int high,int hlg,int packed,out IntPtr handle);
    internal const int PipelineCapacity=3;
    readonly Size source,size;readonly bool amd,fullChroma,hlg,packed422;readonly string chroma;readonly string mode;readonly Action<string>? notice;readonly string adapterId;
    IntPtr gpu;bool attempted,disposed,gpuP010;byte[]? padded;
    internal string ActualMode=>gpu!=IntPtr.Zero?"GPU":"CPU";
    internal string AdapterName{get{if(gpu==IntPtr.Zero)return "";var name=new System.Text.StringBuilder(256);Marshal.ThrowExceptionForHR(rr_hdr_gpu_adapter(gpu,name,name.Capacity));return name.ToString();}}
    internal static string Normalize(string? value)=>value is "CPU" or "GPU"?value:"Auto";
    internal static string DefaultAdapterName()
    {
        var name=new System.Text.StringBuilder(256);
        return rr_hdr_gpu_default_adapter(name,name.Capacity)>=0?name.ToString():"";
    }
    internal HdrColorConverter(Size source,string mode,bool amd=false,Action<string>? notice=null,string adapterId="",bool fullChroma=false,bool hlg=false,string chroma="420",bool packed422=false){this.chroma=fullChroma?"444":chroma;this.packed422=packed422;this.fullChroma=this.chroma=="444";this.hlg=hlg;this.source=source;size=RecordingPadding.EncodedSize(source);HdrColorPipeline.FrameBytes(size,this.chroma);this.mode=adapterId.Length>0?"GPU":Normalize(mode);this.amd=amd;this.notice=notice;this.adapterId=adapterId;}
    int OpenHlgGpu(int selectAdapter,uint low,int high)=>fullChroma
        ?rr_hdr_gpu_open_hlg_444(size.Width,size.Height,selectAdapter,low,high,out gpu)
        :rr_hdr_gpu_open_hlg(size.Width,size.Height,selectAdapter,low,high,out gpu);
    void OpenGpu()
    {
        if(adapterId.Length==0)
        {
            if(chroma=="422"){Marshal.ThrowExceptionForHR(rr_hdr_gpu_open_422(size.Width,size.Height,0,0,0,hlg?1:0,packed422?1:0,out gpu));gpuP010=packed422;return;}
            if(amd&&!fullChroma){Marshal.ThrowExceptionForHR(rr_hdr_gpu_open_p010(size.Width,size.Height,0,0,0,hlg?1:0,out gpu));gpuP010=true;return;}
            Marshal.ThrowExceptionForHR(hlg?OpenHlgGpu(0,0,0):
                fullChroma?rr_hdr_gpu_open_444(size.Width,size.Height,0,0,0,out gpu):rr_hdr_gpu_open(size.Width,size.Height,out gpu));
            return;
        }
        var adapter=GpuInventory.Enumerate().Adapters.FirstOrDefault(a=>a.Id==adapterId);
        if(adapter is null)throw new IOException(L.T("hdr.gpuUnavailable",adapterId));
        uint low=unchecked((uint)adapter.Luid);int high=(int)(adapter.Luid>>32);
        if(chroma=="422"){Marshal.ThrowExceptionForHR(rr_hdr_gpu_open_422(size.Width,size.Height,1,low,high,hlg?1:0,packed422?1:0,out gpu));gpuP010=packed422;return;}
        if(amd&&!fullChroma){Marshal.ThrowExceptionForHR(rr_hdr_gpu_open_p010(size.Width,size.Height,1,low,high,hlg?1:0,out gpu));gpuP010=true;return;}
        int result=hlg?OpenHlgGpu(1,low,high):
            fullChroma?rr_hdr_gpu_open_444(size.Width,size.Height,1,low,high,out gpu):rr_hdr_gpu_open_adapter(size.Width,size.Height,low,high,out gpu);
        if(result<0)throw new IOException(L.T("hdr.gpuUnavailable",adapter.Name),Marshal.GetExceptionForHR(result));
    }
    internal byte[] Convert(byte[] pixels)
    {
        var result=new byte[HdrColorPipeline.FrameBytes(size,chroma)];ConvertInto(pixels,result);return result;
    }
    byte[] PrepareGpuInput(byte[] pixels)
    {
        if(size==source)return pixels;
        int sourceStride=source.Width*8,paddedStride=size.Width*8;
        if(padded is null)
        {
            padded=new byte[checked(paddedStride*size.Height)];
            // The wrapped GPU upload copies before returning. Only the source
            // rectangle changes between calls; its border stays opaque black.
            for(int y=0;y<size.Height;y++)
            {
                int start=y<source.Height?sourceStride:0;
                for(int x=start;x<paddedStride;x+=8)padded[y*paddedStride+x+7]=0x3c;
            }
        }
        for(int y=0;y<source.Height;y++)
            Buffer.BlockCopy(pixels,y*sourceStride,padded,y*paddedStride,sourceStride);
        return padded;
    }
    internal void ConvertInto(byte[] pixels,byte[] destination)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(pixels.Length!=checked(source.Width*source.Height*8))throw new ArgumentException("Invalid FP16 screen frame.");
        if(destination.Length!=HdrColorPipeline.FrameBytes(size,chroma))throw new ArgumentException("Invalid HDR output buffer.");
        if(mode=="CPU"){HdrRecordingOptions.Convert(pixels,source,amd,fullChroma,hlg,chroma,packed422).CopyTo(destination,0);return;}
        try
        {
            if(!attempted){attempted=true;OpenGpu();}
            if(gpu==IntPtr.Zero){if(mode=="GPU")throw new IOException(L.T("hdr.conversionFailed","GPU context unavailable"));HdrRecordingOptions.Convert(pixels,source,amd,fullChroma,hlg,chroma,packed422).CopyTo(destination,0);return;}
            byte[] input=PrepareGpuInput(pixels);
            Marshal.ThrowExceptionForHR(rr_hdr_gpu_convert(gpu,input,input.Length,destination,destination.Length));
            if(!gpuP010){if(packed422)HdrP010.Pack422(destination,size).CopyTo(destination,0);else if(amd)HdrP010.Pack(destination,size).CopyTo(destination,0);}
        }
        catch(Exception error)when(error is COMException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or NotImplementedException or NotSupportedException or OutOfMemoryException or ArgumentException)
        {
            Close();if(mode=="GPU")throw new IOException(L.T("hdr.conversionFailed",error.Message),error);
            notice?.Invoke(L.T("hdr.conversionFallback",error.Message));HdrRecordingOptions.Convert(pixels,source,amd,fullChroma,hlg,chroma,packed422).CopyTo(destination,0);
        }
    }
    // Called once before any frame is submitted. Fallback is safe only while no frame is in flight.
    internal bool PreparePipeline()
    {
        ObjectDisposedException.ThrowIf(disposed,this);if(mode=="CPU")return false;
        try
        {
            if(!attempted){attempted=true;OpenGpu();}
            if(gpu==IntPtr.Zero)return false;
            Marshal.ThrowExceptionForHR(rr_hdr_gpu_vendor(gpu,out uint vendor));
            // Continuous readback improved on NVIDIA. AMD measurements did not show a stable gain.
            if(vendor!=0x10de)return false;
            try{Marshal.ThrowExceptionForHR(rr_hdr_gpu_enable_async(gpu));return true;}
            catch(Exception allocation)when(allocation is COMException or OutOfMemoryException)
            {System.Diagnostics.Debug.WriteLine(allocation);return false;}
        }
        catch(Exception error)when(error is COMException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or NotImplementedException or NotSupportedException or OutOfMemoryException or ArgumentException)
        {
            Close();if(mode=="GPU")throw new IOException(L.T("hdr.conversionFailed",error.Message),error);
            notice?.Invoke(L.T("hdr.conversionFallback",error.Message));return false;
        }
    }
    internal void Submit(byte[] pixels)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(pixels.Length!=checked(source.Width*source.Height*8))throw new ArgumentException("Invalid FP16 screen frame.");
        byte[] input=PrepareGpuInput(pixels);
        int result=rr_hdr_gpu_submit(gpu,input,input.Length);Marshal.ThrowExceptionForHR(result);
        if(result!=0)throw new InvalidOperationException("HDR conversion ring is full.");
    }
    internal bool TryReadInto(byte[] destination)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(destination.Length!=HdrColorPipeline.FrameBytes(size,chroma))throw new ArgumentException("Invalid HDR output buffer.");
        int result=rr_hdr_gpu_try_read(gpu,destination,destination.Length);Marshal.ThrowExceptionForHR(result);
        if(result!=0)return false;
        if(!gpuP010){if(packed422)HdrP010.Pack422(destination,size).CopyTo(destination,0);else if(amd)HdrP010.Pack(destination,size).CopyTo(destination,0);}
        return true;
    }
    sealed class BorrowedGpuWaitHandle:WaitHandle
    {internal BorrowedGpuWaitHandle(IntPtr handle){SafeWaitHandle=new Microsoft.Win32.SafeHandles.SafeWaitHandle(handle,false);}}
    internal async Task WaitForReadbackAsync(CancellationToken cancellation)
    {
        ObjectDisposedException.ThrowIf(disposed,this);Marshal.ThrowExceptionForHR(rr_hdr_gpu_wait_handle(gpu,out var ready));
        using var handle=new BorrowedGpuWaitHandle(ready);
        var completed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration=ThreadPool.RegisterWaitForSingleObject(handle,(_,timeout)=>{if(timeout)completed.TrySetException(new TimeoutException(L.T("hdr.conversionFailed","GPU readback timed out")));else completed.TrySetResult();},null,TimeSpan.FromSeconds(10),true);
        try{await completed.Task.WaitAsync(cancellation);}
        finally{registration.Unregister(null);}
    }
    void Close(){if(gpu!=IntPtr.Zero){rr_hdr_gpu_close(gpu);gpu=IntPtr.Zero;}gpuP010=false;}
    public void Dispose(){if(disposed)return;Close();disposed=true;}
}
