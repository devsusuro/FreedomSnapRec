using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace FreedomSnapRec;

// DX11/DX12 HDR raw transport -> canonical opaque FP16 scRGB used by the existing
// HDR compositor/converter. No 8-bit intermediate and no SDR fallback.
internal sealed class GameHdrGameSource:DirectRecordingSession.IGameReadbackSource
{
    readonly GameHdrFrameReader reader;readonly EventWaitHandle? ready,readbackIdle;
    readonly IntPtr window;readonly int pid;readonly Size size;
    readonly string conversionGpu;HlgInputConverter? hlgInput;
    ulong resumeAt;
    internal int InputFormat{get;private set;}
    public long LastCaptureTimestamp{get;private set;}
    public bool HasAsyncReadback=>readbackIdle is not null;
    public bool ReadbackIdle=>readbackIdle?.WaitOne(0)==true;
    internal static bool Available(IntPtr window,int pid)
    {
        try
        {
            using var map=System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting(GameHdrFrameInfo.Channel(window,pid),System.IO.MemoryMappedFiles.MemoryMappedFileRights.Read);
            using var view=map.CreateViewAccessor(0,0,System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read);
            byte[] header=new byte[128];if(view.Capacity<header.Length)return false;view.ReadArray(0,header,0,header.Length);GameHdrFrameInfo.Parse(header,view.Capacity);return true;
        }
        catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException){return false;}
    }
    internal static void Validate(Settings s)
    {
        if(!HdrRecordingOptions.Supported(s)||!HdrRecordingOptions.SupportsContainer(s))
            throw new InvalidOperationException(L.T("capture.game.hdrSupported"));
    }
    internal static Rectangle Prepare(Settings s)
    {
        var bounds=WindowCapture.Prepare(s);
        using var map=System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting(GameHdrFrameInfo.Channel(new IntPtr(s.CaptureWindowHandle),s.CaptureWindowProcessId),System.IO.MemoryMappedFiles.MemoryMappedFileRights.Read);
        using var view=map.CreateViewAccessor(0,0,System.IO.MemoryMappedFiles.MemoryMappedFileAccess.Read);byte[] header=new byte[128];view.ReadArray(0,header,0,128);var info=GameHdrFrameInfo.Parse(header,view.Capacity);
        return new Rectangle(bounds.Location,new Size(checked((int)info.Width),checked((int)info.Height)));
    }
    internal GameHdrGameSource(Settings s)
    {
        window=new IntPtr(s.CaptureWindowHandle);pid=s.CaptureWindowProcessId;size=s.Area.Size;conversionGpu=s.HdrConversionGpu;
        reader=new GameHdrFrameReader(window,pid);
        string channel=GameHdrFrameInfo.Channel(window,pid);
        EventWaitHandle.TryOpenExisting(channel+".ready",out ready);
        EventWaitHandle.TryOpenExisting(channel+".idle",out readbackIdle);
    }
    public int Read(byte[] pixels)=>ReadThrough(pixels,long.MaxValue);
    public int ReadThrough(byte[] pixels,long lastAllowedTimestamp)=>ReadFrame(pixels,lastAllowedTimestamp) is null?0:1;
    internal byte[]? ReadScreenshot(Action<long> reserve)=>ReadFrame(null,long.MaxValue,info=>
    {
        ValidateSize(info);
        // FP16 already uses the normalized layout. PQ and HLG need another FP16 buffer.
        int outputBytesPerPixel=info.DxgiFormat==10?4:12;
        reserve(checked((long)info.Width*info.PayloadRows*info.PixelBytes+(long)info.Width*info.Height*outputBytesPerPixel));
    });
    void ValidateSize(GameHdrFrameInfo info)
    {
        if(info.Width!=size.Width||info.Height!=size.Height)
            throw new D3D12GameSource.SourceEnded(L.T("capture.game.sizeChanged"));
    }
    byte[]? ReadFrame(byte[]? pixels,long lastAllowedTimestamp,Action<GameHdrFrameInfo>? beforeCopy=null)
    {
        if(!WindowCapture.OwnedBy(window,pid))throw new D3D12GameSource.SourceEnded(L.T("capture.game.ended"));
        try
        {
            if(!reader.TryRead(out var info,out var input,reuse:beforeCopy is null,lastAllowedTimestamp:(ulong)lastAllowedTimestamp,
                beforeCopy:beforeCopy,fp16Destination:pixels,destinationSize:size,firstAllowedTimestamp:resumeAt))return null;
            ValidateSize(info);
            int bytes=checked(size.Width*size.Height*8);
            pixels??=info.DxgiFormat==10?input:new byte[bytes];
            if(pixels.Length!=bytes)
                throw new D3D12GameSource.SourceEnded(L.T("capture.game.sizeChanged"));
            InputFormat=checked((int)info.DxgiFormat);
            if(info.DxgiFormat==104)(hlgInput??=new HlgInputConverter(size,conversionGpu)).Convert(info,input,pixels);
            else Normalize(info,input,pixels);
            LastCaptureTimestamp=(long)info.Qpc;
            return pixels;
        }
        catch(InvalidDataException error){System.Diagnostics.Debug.WriteLine(error);throw new D3D12GameSource.SourceEnded(L.T("capture.game.hdrChanged"));}
    }
    internal static void Normalize(GameHdrFrameInfo info,ReadOnlySpan<byte> input,Span<byte> output)
    {
        if(info.DxgiFormat==104){HlgInputConverter.Reference(info,input,output);return;}
        int count=checked((int)((ulong)info.Width*info.Height));
        if(input.Length!=checked(count*info.PixelBytes)||output.Length!=checked(count*8))throw new InvalidDataException("HDR pixel buffer length mismatch.");
        if(info.DxgiFormat==10)
        {
            var words=MemoryMarshal.Cast<byte,ushort>(input);
            var destination=MemoryMarshal.Cast<byte,ushort>(output);
            bool inPlace=words.Overlaps(destination,out int offset);
            if(inPlace&&offset!=0)
            {
                input.CopyTo(output);
                words=destination;
            }
            int i=0;
            if(Vector.IsHardwareAccelerated)
            {
                int width=Vector<ushort>.Count;
                var exponent=new Vector<ushort>(0x7c00);
                var alpha=new Vector<ulong>(0xffff000000000000UL);
                var opaque=new Vector<ulong>(0x3c00000000000000UL);
                for(;i<=words.Length-width;i+=width)
                {
                    var block=new Vector<ushort>(words.Slice(i,width));
                    if(Vector.EqualsAny(block&exponent,exponent)||!Vector.EqualsAll(Vector.AsVectorUInt64(block)&alpha,opaque))
                        throw new InvalidDataException("Invalid opaque scRGB samples.");
                    if(!inPlace)block.CopyTo(destination[i..]);
                }
            }
            for(;i<words.Length;i++)
            {
                ushort bits=words[i];
                if((bits&0x7c00)==0x7c00||((i&3)==3&&bits!=0x3c00))
                    throw new InvalidDataException("Invalid opaque scRGB samples.");
                if(!inPlace)destination[i]=bits;
            }
            return;
        }
        if(info.DxgiFormat!=24||info.DxgiColorSpace!=12)throw new InvalidDataException("Unknown HDR input transfer.");
        var source=MemoryMarshal.Cast<byte,uint>(input);
        var destinationPq=MemoryMarshal.Cast<byte,ulong>(output);
        const int blockSize=1024;
        for(int start=0;start<count;)
        {
            int end=start+Math.Min(blockSize,count-start);
            // Avoid a previous-pixel comparison on noisy parts of a frame.
            bool useRuns=end-start>=18&&(source[start]==source[start+1]||source[start+16]==source[start+17]);
            if(useRuns)
            {
                uint previous=source[start];
                ulong converted=ConvertPqPixel(previous);
                destinationPq[start]=converted;
                for(int i=start+1;i<end;i++)
                {
                    uint pixel=source[i];
                    if(pixel!=previous){converted=ConvertPqPixel(pixel);previous=pixel;}
                    destinationPq[i]=converted;
                }
            }
            else for(int i=start;i<end;i++)destinationPq[i]=ConvertPqPixel(source[i]);
            start=end;
        }
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ulong ConvertPqPixel(uint pixel)
    {
        if((pixel>>30)!=3)throw new InvalidDataException("Non-opaque PQ source.");
        double r=PqLinear[pixel&1023],g=PqLinear[(pixel>>10)&1023],b=PqLinear[(pixel>>20)&1023];
        // Inverse Rec.709 -> Rec.2020 basis. Preserve out-of-gamut scRGB.
        ulong red=PackPqHalf(1.6604910021*r-.5876411388*g-.0728498633*b);
        ulong green=PackPqHalf(-.1245504745*r+1.1328998971*g-.0083494226*b);
        ulong blue=PackPqHalf(-.0181507634*r-.1005788980*g+1.1187296614*b);
        return red|(green<<16)|(blue<<32)|0x3c00000000000000UL;
    }
    // The PQ matrix produces finite values within Half range. Round ties to even.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ulong PackPqHalf(double value)
    {
        const int discardedBits=42;
        const ulong halfExponentBiasDifference=1023-15;
        const ulong minNormalHalfAsDouble=0x3f10000000000000UL;
        ulong bits=BitConverter.DoubleToUInt64Bits(value);
        ulong sign=(bits>>48)&0x8000;
        ulong magnitude=bits&0x7fffffffffffffff;
        if(magnitude<minNormalHalfAsDouble)
            return sign|(ulong)Math.Round(Math.Abs(value)*16777216.0); // Subnormal units are 2^-24.
        ulong roundingBias=(1UL<<(discardedBits-1))-1;
        ulong retainedLowBit=(magnitude>>discardedBits)&1;
        ulong rounded=(magnitude+roundingBias+retainedLowBit)>>discardedBits;
        return sign|(rounded-(halfExponentBiasDifference<<10));
    }
    static readonly double[] PqLinear=Enumerable.Range(0,1024).Select(code=>
    {
        double p=Math.Pow(code/1023.0,32.0/2523);double n=Math.Max(p-3424.0/4096,0),d=2413.0/128-2392.0/128*p;
        return n==0?0:125*Math.Pow(n/d,16384.0/2610);
    }).ToArray();
    public void MoveTo(Point p){}
    public void ResumeCapture(long timestamp,bool discardedRead)=>resumeAt=(ulong)timestamp;
    public void WaitForUpdate(){if(ready is null)Thread.Sleep(1);else ready.WaitOne(5);}
    public void Dispose(){hlgInput?.Dispose();readbackIdle?.Dispose();ready?.Dispose();reader.Dispose();}
}
