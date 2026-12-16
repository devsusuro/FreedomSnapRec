using System.Runtime.InteropServices;
namespace FreedomSnapRec;

internal sealed record DirectXImage(Rectangle Bounds,byte[] Pixels,bool ToneMapped,bool UsedWindowCapture=false)
{
    internal bool UsedPrintWindowFallback{get;init;}
    internal Rectangle DisplayBounds{get;init;}=Bounds;
}
internal static class DirectXScreenshot
{
    internal static DirectXImage Read(Settings original,Func<long,bool> reserve,CancellationToken cancellation=default,bool parallelToneMap=false)
    {
        using var timing=GameConnectionTiming.Enter();
        bool attemptedReservation=false;
        int pid=original.CaptureWindowProcessId;
        bool CanUseWindowFallback()=>GameConnectionDiagnostics.DirectDrawReadyWithoutFrames(pid)&&GameConnectionDiagnostics.Snapshot(pid) is null;
        try
        {
            int fallbackBudget=CanUseWindowFallback()?Math.Max(650,GameConnectionTiming.Remaining-1100):650;
            using var directBudget=GameConnectionTiming.ReserveTail(fallbackBudget);
            return ReadDirect(original,bytes=>{attemptedReservation=true;return reserve(bytes);},cancellation,parallelToneMap);
        }
        catch(Exception error) when(!attemptedReservation&&
            (error is TimeoutException||error is InvalidOperationException {InnerException:TimeoutException}))
        {
            if(GameConnectionTiming.Remaining<=0||!CanUseWindowFallback())throw;
            var fallback=ReadGameWindow(original,reserve,cancellation);
            if(fallback is not null)return fallback;
            throw;
        }
    }

    // Borrow a live recording channel without stopping/reconfiguring its owner.
    // Otherwise hold our own connection only until the image has been copied.
    static DirectXImage ReadDirect(Settings original,Func<long,bool> reserve,CancellationToken cancellation,bool parallelToneMap)
    {
        var s=original.Snapshot();s.CaptureTarget="GameWindow";s.CaptureWindowClientOnly=true;s.EncodingMode="Direct";
        var window=new IntPtr(s.CaptureWindowHandle);int pid=s.CaptureWindowProcessId;
        bool hdr=GameHdrGameSource.Available(window,pid);
        if(!hdr&&D3D12GameSource.Available(window,pid))ClearHdr(s);
        else if(hdr){s.Codec="HEVC";s.H265Hdr=true;}
        cancellation.ThrowIfCancellationRequested();
        bool borrowed=hdr||D3D12GameSource.Available(window,pid);
        using var connection=borrowed?null:D3D12HookConnection.Open(s);
        hdr=GameHdrGameSource.Available(window,pid);
        var display=WindowCapture.Prepare(s);
        if(WindowCapture.TryClientBounds(window,out var client))display=client;
        if(hdr)s.Area=GameHdrGameSource.Prepare(s);
        using DirectRecordingSession.IFrameSource source=hdr?new GameHdrGameSource(s):new D3D12GameSource(s);
        void ReserveFrame(long bytes)
        {
            if(!reserve(bytes))throw new IOException(L.T("screenshot.queueFull",s.ScreenshotQueueMemoryMB));
        }
        if(source is GameHdrGameSource hdrSource)
        {
            while(GameConnectionTiming.Remaining>0)
            {
                cancellation.ThrowIfCancellationRequested();
                if(hdrSource.ReadScreenshot(ReserveFrame) is {} scRgb)
                    return new DirectXImage(s.Area,ToSdr(scRgb,parallelToneMap),true){DisplayBounds=display};
                Thread.Sleep(10);
            }
            throw new TimeoutException(L.T("screenshot.timeout"));
        }
        var raw=(D3D12GameSource)source;
        s.Area=new Rectangle(display.Location,raw.FrameSize);
        int count=checked(s.Area.Width*s.Area.Height);
        ReserveFrame((long)count*4);
        var pixels=new byte[checked(count*4)];
        while(GameConnectionTiming.Remaining>0)
        {
            cancellation.ThrowIfCancellationRequested();
            if(raw.ReadScreenshot(pixels,ReserveFrame)>0)
            {
                var image=new DirectXImage(s.Area,pixels,false){DisplayBounds=display};
                if(!D3D12GameSource.ProducerState(window,pid).DirectDraw)return image;
                var render=GameConnectionDiagnostics.ReadDirectDrawRegion(pid,window,display);
                if(!raw.LastReadWasOriginal)
                {
                    var trimmed=TrimCapturePadding(image,display,render,CropBudget(reserve,s.ScreenshotQueueMemoryMB));
                    if(trimmed!=image)return trimmed;
                }
                return image with{DisplayBounds=RasterDisplayBounds(image.Bounds.Size,display,render)};
            }
            Thread.Sleep(10);
        }
        throw new TimeoutException(L.T("screenshot.timeout"));
    }
    internal static Rectangle RasterDisplayBounds(Size raster,Rectangle client,Rectangle? render)
    {
        // A DirectDraw render rectangle can be smaller than its host window.
        // Only use it directly for a raster that has the render area's shape.
        return render is Rectangle visible&&client.Contains(visible)&&
            (raster==visible.Size||(raster!=client.Size&&(long)raster.Width*visible.Height==(long)raster.Height*visible.Width))
            ?visible:client;
    }

    static DirectXImage? ReadGameWindow(Settings original,Func<long,bool> reserve,CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var window=new IntPtr(original.CaptureWindowHandle);
        bool IsSameForeground()=>window!=IntPtr.Zero&&WindowCapture.GetForegroundWindow()==window&&WindowCapture.OwnedBy(window,original.CaptureWindowProcessId);
        if(!IsSameForeground())return null;
        var s=original.Snapshot();s.CaptureTarget="Window";s.CaptureWindowClientOnly=true;s.Cursor=false;
        try{
            if(!WindowCapture.TryClientBounds(window,out var bounds)||!ResolutionPresets.Valid(bounds.Size)||GameConnectionTiming.Remaining<=0)return null;
            s.Area=bounds;
            long bytes=(long)s.Area.Width*s.Area.Height*4;
            void ReserveImage()
            {
                cancellation.ThrowIfCancellationRequested();
                if(!reserve(bytes))throw new IOException(L.T("screenshot.queueFull",s.ScreenshotQueueMemoryMB));
            }
            DirectRecordingSession.NativeSource source;
            try{source=new(s);}
            catch(WindowCaptureRejectedException)
            {
                // Only the existing DirectDraw screenshot fallback can reach this branch.
                if(!IsSameForeground()||GameConnectionTiming.Remaining<=0||
                   !WindowCapture.TryBounds(window,out var whole)||!whole.Contains(bounds))return null;
                ReserveImage();
                var request=new ScreenshotRequest(bounds,window,"WindowsGraphicsCapture",false,"","PNG",90,444,
                    s.CaptureWindowProcessId,WindowClientOnly:true){ClientCrop=ScreenshotService.RelativeClient(whole,bounds)};
                var photo=new ScreenshotService.NativeBackend().PrintClient(request,null);
                cancellation.ThrowIfCancellationRequested();
                if(!IsSameForeground()||GameConnectionTiming.Remaining<=0||
                   !WindowCapture.TryClientBounds(window,out var fresh)||fresh!=bounds)return null;
                var image=new DirectXImage(bounds,photo,false,true){UsedPrintWindowFallback=true};
                return TrimCapturePadding(image,window,s.CaptureWindowProcessId,CropBudget(reserve,s.ScreenshotQueueMemoryMB));
            }
            using var owned=source;
            if(!IsSameForeground()||GameConnectionTiming.Remaining<=0)return null;
            ReserveImage();
            var pixels=new byte[checked((int)bytes)];
            while(GameConnectionTiming.Remaining>0&&IsSameForeground())
            {
                cancellation.ThrowIfCancellationRequested();
                int result=source.Read(pixels);
                if(result<0)return null;
                if(result>0)
                {
                    if(!IsSameForeground()||!WindowCapture.TryClientBounds(window,out var current)||current!=bounds)return null;
                    return TrimCapturePadding(new(s.Area,pixels,false,true),window,s.CaptureWindowProcessId,CropBudget(reserve,s.ScreenshotQueueMemoryMB));
                }
                Thread.Sleep(8);
            }
        }
        catch(InvalidOperationException){return null;}
        return null;
    }
    static Action<long> CropBudget(Func<long,bool> reserve,int memoryMB)=>bytes=>
    {
        if(!reserve(bytes))throw new IOException(L.T("screenshot.queueFull",memoryMB));
    };
    internal static DirectXImage TrimCapturePadding(DirectXImage image,IntPtr window,int pid,Action<long>? beforeCrop=null)
    {
        if(!WindowCapture.TryClientBounds(window,out var client)||!image.Bounds.Contains(client))return image;
        return TrimCapturePadding(image,client,GameConnectionDiagnostics.ReadDirectDrawRegion(pid,window,client),beforeCrop);
    }
    internal static DirectXImage TrimCapturePadding(DirectXImage image,Rectangle client,Rectangle? region,Action<long>? beforeCrop=null)
    {
        var canvas=image.Bounds;
        if(!canvas.Contains(client))return image;
        if(region is Rectangle render)
        {
            var trimmed=TrimWindowPadding(image,render,beforeCrop);
            if(trimmed!=image)return trimmed;
        }
        return client.Location==canvas.Location?TrimWindowPadding(image,client,beforeCrop):image;
    }

    internal static bool CanTrimWindowPadding(Rectangle bounds,Rectangle render)=>
        render!=bounds&&bounds.Contains(render)&&ResolutionPresets.Valid(render.Size);

    internal static DirectXImage TrimWindowPadding(DirectXImage image,Rectangle render,Action<long>? beforeCrop=null)
    {
        var bounds=image.Bounds;
        if(!CanTrimWindowPadding(bounds,render))
            return image;

        var crop=new Rectangle(render.Left-bounds.Left,render.Top-bounds.Top,render.Width,render.Height);
        var colors=MemoryMarshal.Cast<byte,uint>(image.Pixels);
        for(int y=0;y<bounds.Height;y++)
        {
            var row=colors.Slice(y*bounds.Width,bounds.Width);
            if(y<crop.Top||y>=crop.Bottom)
            {
                if(!Black(row))return image;
            }
            else if(!Black(row[..crop.Left])||!Black(row[crop.Right..]))return image;
        }
        var display=image.DisplayBounds;
        int DisplayX(int x)=>display.Left+(int)Math.Round(x*(double)display.Width/bounds.Width);
        int DisplayY(int y)=>display.Top+(int)Math.Round(y*(double)display.Height/bounds.Height);
        var visible=Rectangle.FromLTRB(DisplayX(crop.Left),DisplayY(crop.Top),DisplayX(crop.Right),DisplayY(crop.Bottom));
        beforeCrop?.Invoke(checked(image.Pixels.LongLength+(long)crop.Width*crop.Height*4));
        return image with{Bounds=render,Pixels=ScreenshotService.Crop(image.Pixels,bounds.Size,crop),DisplayBounds=visible};
    }
    static bool Black(ReadOnlySpan<uint> pixels)
    {
        foreach(uint pixel in pixels)
            if((pixel&0x00ffffff)!=0)return false;
        return true;
    }
    static void ClearHdr(Settings s){s.H264Hdr=s.H265Hdr=s.Av1Hdr=s.Vp9Hdr=s.Ffv1Hdr=false;}
    // Existing image formats are SDR. A luminance-preserving Reinhard shoulder
    // maps linear scRGB (1 = 80 nits) into sRGB; this is not HDR source storage.
    internal static byte[] ToSdr(byte[] input,bool allowParallel=false)
    {
        if((input.Length&7)!=0)throw new InvalidDataException("Incomplete FP16 RGBA pixel.");
        var levels=ScRgbLevels.Values;
        var pixels=MemoryMarshal.Cast<byte,ulong>(input);
        var result=new byte[input.Length/2];
        var output=MemoryMarshal.Cast<byte,uint>(result.AsSpan());
        int matches=CountRepeatedPairs(pixels);
        bool reuse=matches>=SampleThreshold;
        // Keep mostly flat images serial. Mixed scenes still benefit from splitting the work.
        if(allowParallel&&pixels.Length>=3_840_000&&Environment.ProcessorCount>=4&&
            (matches<=PairSamples-SampleThreshold||HasMixedSamples(pixels)))
            ConvertParallel(input,result,levels,reuse);
        else
            ConvertRange(pixels,output,levels,reuse);
        return result;
    }
    static void ConvertRange(ReadOnlySpan<ulong> pixels,Span<uint> output,float[] levels,bool reuse)
    {
        if(!reuse)
        {
            for(int i=0;i<pixels.Length;i++)output[i]=ConvertPixel(pixels[i],levels);
            return;
        }
        for(int i=0;i<pixels.Length;)
        {
            ulong value=pixels[i];
            uint color=ConvertPixel(value,levels);
            do{output[i++]=color;}while(i<pixels.Length&&pixels[i]==value);
        }
    }
    // Each range starts at a whole pixel and owns only its matching output slice.
    static void ConvertParallel(byte[] input,byte[] result,float[] levels,bool reuse)
    {
        const int parts=8;
        Parallel.For(0,parts,new ParallelOptions{MaxDegreeOfParallelism=2},part=>
        {
            var pixels=MemoryMarshal.Cast<byte,ulong>(input.AsSpan());
            var output=MemoryMarshal.Cast<byte,uint>(result.AsSpan());
            int start=(int)((long)pixels.Length*part/parts);
            int end=(int)((long)pixels.Length*(part+1)/parts);
            ConvertRange(pixels[start..end],output[start..end],levels,reuse);
        });
    }
    // Sampling chooses the loop only. Reuse requires a full 64-bit match.
    const int PairSamples=64,SampleThreshold=8;
    static int CountRepeatedPairs(ReadOnlySpan<ulong> pixels)
    {
        if(pixels.Length<1024)return 0;
        // Use an odd stride to sample both phases of two-pixel runs.
        int stride=(pixels.Length/PairSamples-1)|1;
        int matches=0;
        for(int i=0;i<stride*PairSamples;i+=stride)
            if(pixels[i]==pixels[i+1])matches++;
        return matches;
    }
    // A near-whole-row stride can sample just the side bars. Recheck apparently
    // flat frames at a different deterministic offset within each group.
    static bool HasMixedSamples(ReadOnlySpan<ulong> pixels)
    {
        int group=pixels.Length/PairSamples;
        if(group<2)return false;
        int changes=0;
        uint state=0x62a9d9ed;
        for(int k=0;k<PairSamples;k++)
        {
            state^=state<<13;state^=state>>17;state^=state<<5;
            int offset=(int)(((ulong)state*(uint)(group-1))>>32);
            int i=k*group+offset;
            if(pixels[i]!=pixels[i+1]&&++changes>=SampleThreshold)return true;
        }
        return false;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    static uint ConvertPixel(ulong value,float[] levels)
    {
        double r=levels[(ushort)value],g=levels[(ushort)(value>>16)],b=levels[(ushort)(value>>32)];
        double y=.2126*r+.7152*g+.0722*b,scale=1/(1+y);
        return 0xff000000u|Encode(b*scale)|((uint)Encode(g*scale)<<8)|((uint)Encode(r*scale)<<16);
    }
    static class ScRgbLevels
    {
        // Preserve the original Math.Max semantics for every Half bit pattern.
        internal static readonly float[] Values=new float[1<<16];
        static ScRgbLevels()
        {
            for(int bits=0;bits<Values.Length;bits++)
                Values[bits]=Math.Max(0,(float)BitConverter.UInt16BitsToHalf((ushort)bits));
        }
    }
    static byte Encode(double x)
    {
        if(!(x>0))return 0;
        if(x>=1)return 255;
        int bin=(int)(x*SrgbByteTable.BinCount);
        byte code=SrgbByteTable.Values[bin];
        if(!SrgbByteTable.HasBoundary[bin])return code;
        double delta=x-SrgbByteTable.Boundaries[code];
        // Preserve the original curve's rounding near a half-byte boundary.
        if(Math.Abs(delta)<1e-13)return EncodeCurve(x);
        return delta>0?(byte)(code+1):code;
    }
    static byte EncodeCurve(double x)
    {
        x=Math.Clamp(x,0,1);
        return (byte)Math.Clamp((int)Math.Round(255*(x<=.0031308?12.92*x:1.055*Math.Pow(x,1/2.4)-.055)),0,255);
    }
    static class SrgbByteTable
    {
        internal const int BinCount=16384;
        internal static readonly double[] Boundaries=new double[255];
        internal static readonly byte[] Values=new byte[BinCount];
        internal static readonly bool[] HasBoundary=new bool[BinCount];
        static SrgbByteTable()
        {
            for(int code=0;code<Boundaries.Length;code++)
            {
                double level=(code+.5)/255;
                Boundaries[code]=level<=.04045?level/12.92:Math.Pow((level+.055)/1.055,2.4);
            }
            for(int bin=0;bin<BinCount;bin++)
            {
                byte code=Values[bin]=EncodeCurve(bin/(double)BinCount);
                HasBoundary[bin]=code<255&&Boundaries[code]<=(bin+1)/(double)BinCount+1e-14;
            }
        }
    }
}
