using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;

namespace FreedomSnapRec;

// Strict HDR transport shared by DX11/12 producers and the canonical converter.
// P010 HLG is verified with controlled synthetic inputs; game discovery remains
// limited to the scRGB/PQ formats that the installed hooks actually publish.
internal readonly record struct GameHdrFrameInfo(uint Width,uint Height,uint RowBytes,uint DxgiFormat,
    uint DxgiColorSpace,uint Transfer,uint Primaries,uint Range,ulong PayloadBytes,
    ulong Sequence,ulong Generation,ulong Qpc,ulong QpcFrequency,float LinearUnitNits,uint Flags)
{
    internal const uint Magic=0x32485253,Version=2;
    internal const int HeaderBytes=128;
    internal const ulong MaxPayloadBytes=512UL*1024*1024;
    internal int PixelBytes=>DxgiFormat==104?2:DxgiFormat==10?8:4;
    internal uint PayloadRows=>DxgiFormat==104?checked(Height+Height/2):Height;
    internal static string Channel(IntPtr window,int pid)
    {
        if(window==IntPtr.Zero||pid<=0)throw new ArgumentOutOfRangeException(nameof(pid));
        return FormattableString.Invariant($@"Local\SnapRec.GameHdr2.{pid}.{window.ToInt64():X16}");
    }
    internal static GameHdrFrameInfo Parse(ReadOnlySpan<byte> header,long mappedBytes)
    {
        if(header.Length<HeaderBytes||mappedBytes<HeaderBytes)throw new InvalidDataException("Truncated HDR header.");
        if(U32(header,0)!=Magic||U32(header,4)!=Version||U32(header,8)!=HeaderBytes)
            throw new InvalidDataException("Unknown HDR transport version.");
        if(U32(header,12)!=0)throw new InvalidDataException("HDR source changed or ended.");
        for(int i=96;i<HeaderBytes;i+=4)if(U32(header,i)!=0)throw new InvalidDataException("Unknown HDR header fields.");
        var info=new GameHdrFrameInfo(U32(header,16),U32(header,20),U32(header,24),U32(header,28),
            U32(header,32),U32(header,36),U32(header,40),U32(header,44),
            U64(header,48),U64(header,56),U64(header,64),U64(header,72),U64(header,80),
            BitConverter.Int32BitsToSingle(unchecked((int)U32(header,88))),U32(header,92));
        bool linear=info.DxgiFormat==10&&info.DxgiColorSpace==1&&info.Transfer==1&&info.Primaries==1&&info.LinearUnitNits==80;
        bool pq=info.DxgiFormat==24&&info.DxgiColorSpace==12&&info.Transfer==2&&info.Primaries==2&&info.LinearUnitNits==0;
        bool hlg=info.DxgiFormat==104&&info.Transfer==3&&info.Primaries==2&&info.LinearUnitNits==0&&
            (info.DxgiColorSpace==18&&info.Range==2||info.DxgiColorSpace==19&&info.Range==1)&&
            (info.Width&1)==0&&(info.Height&1)==0;
        if(!(linear||pq||hlg)||(!hlg&&info.Range!=1)||info.Flags!=1)
            throw new InvalidDataException("Unsupported or ambiguous HDR format/color-space pair.");
        if(info.Width<16||info.Height<16||info.Width>16384||info.Height>16384||
            info.RowBytes<(ulong)info.Width*(uint)info.PixelBytes||info.RowBytes%info.PixelBytes!=0||
            info.PayloadBytes!=(ulong)info.RowBytes*info.PayloadRows||info.PayloadBytes>MaxPayloadBytes||
            info.PayloadBytes>(ulong)(mappedBytes-HeaderBytes)||info.Sequence==0||info.Generation==0||info.QpcFrequency==0)
            throw new InvalidDataException("Invalid HDR frame layout or sequence.");
        return info;
    }
    static uint U32(ReadOnlySpan<byte> b,int offset)=>BinaryPrimitives.ReadUInt32LittleEndian(b[offset..]);
    static ulong U64(ReadOnlySpan<byte> b,int offset)=>BinaryPrimitives.ReadUInt64LittleEndian(b[offset..]);
    internal bool SameStream(GameHdrFrameInfo other)=>Width==other.Width&&Height==other.Height&&
        RowBytes==other.RowBytes&&DxgiFormat==other.DxgiFormat&&DxgiColorSpace==other.DxgiColorSpace&&
        Transfer==other.Transfer&&Primaries==other.Primaries&&Range==other.Range&&
        PayloadBytes==other.PayloadBytes&&Generation==other.Generation&&QpcFrequency==other.QpcFrequency&&
        LinearUnitNits==other.LinearUnitNits&&Flags==other.Flags;
}

internal sealed class GameHdrFrameReader:IDisposable
{
    readonly MemoryMappedFile mapping;
    readonly MemoryMappedViewAccessor view;
    readonly Mutex gate;
    GameHdrFrameInfo? stream;
    ulong lastSequence,lastQpc;
    byte[]? reusable;
    internal GameHdrFrameReader(IntPtr window,int pid)
    {
        string name=GameHdrFrameInfo.Channel(window,pid);
        MemoryMappedFile? opened=null;MemoryMappedViewAccessor? accessor=null;Mutex? mutex=null;
        try
        {
            opened=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.Read);
            accessor=opened.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);
            mutex=Mutex.OpenExisting(name+".lock");
            mapping=opened;view=accessor;gate=mutex;
        }
        catch{mutex?.Dispose();accessor?.Dispose();opened?.Dispose();throw;}
    }
    internal bool TryRead(out GameHdrFrameInfo info,out byte[] pixels,bool reuse=false,ulong lastAllowedTimestamp=ulong.MaxValue,
        Action<GameHdrFrameInfo>? beforeCopy=null,byte[]? fp16Destination=null,Size destinationSize=default,ulong firstAllowedTimestamp=0)
    {
        info=default;pixels=[];
        bool entered=false;
        try
        {
            try{entered=gate.WaitOne(8);}catch(AbandonedMutexException){entered=true;throw new InvalidDataException("HDR producer abandoned its frame.");}
            if(!entered)return false;
            byte[] header=new byte[GameHdrFrameInfo.HeaderBytes];
            if(view.Capacity<header.Length)throw new InvalidDataException("Truncated HDR mapping.");
            view.ReadArray(0,header,0,header.Length);
            // An empty channel is not evidence of a captured HDR frame.
            if(BinaryPrimitives.ReadUInt32LittleEndian(header)==0)return false;
            info=GameHdrFrameInfo.Parse(header,view.Capacity);
            if(stream is {} previous&&!previous.SameStream(info))throw new InvalidDataException("HDR stream configuration changed.");
            if(info.Qpc>lastAllowedTimestamp)return false;
            if(info.Sequence<lastSequence||info.Qpc<lastQpc)throw new InvalidDataException("HDR sequence or timestamp moved backwards.");
            if(info.Sequence==lastSequence)return false;
            if(info.Qpc<firstAllowedTimestamp)
            {
                Remember(info);
                return false;
            }
            beforeCopy?.Invoke(info);
            int row=checked((int)info.Width*info.PixelBytes),height=checked((int)info.PayloadRows);
            int bytes=checked(row*height);
            if(info.DxgiFormat==10&&fp16Destination?.Length==bytes&&
                info.Width==destinationSize.Width&&info.Height==destinationSize.Height)
                pixels=fp16Destination;
            else pixels=reuse?(reusable is { } held&&held.Length==bytes?held:reusable=new byte[bytes]):new byte[bytes];
            CopyPixels(info,pixels,row,height);
            Remember(info);
            return true;
        }
        finally{if(entered)gate.ReleaseMutex();}
    }
    void Remember(GameHdrFrameInfo info)
    {
        stream=info;
        lastSequence=info.Sequence;
        lastQpc=info.Qpc;
    }
    unsafe void CopyPixels(GameHdrFrameInfo info,Span<byte> pixels,int rowBytes,int height)
    {
        // Parse has validated the row layout and full payload against this view.
        var handle=view.SafeMemoryMappedViewHandle;
        byte* pointer=null;
        handle.AcquirePointer(ref pointer);
        try
        {
            byte* payload=pointer+view.PointerOffset+GameHdrFrameInfo.HeaderBytes;
            int stride=checked((int)info.RowBytes);
            if(stride==rowBytes)
                new ReadOnlySpan<byte>(payload,pixels.Length).CopyTo(pixels);
            else
                for(int y=0;y<height;y++)
                    new ReadOnlySpan<byte>(payload+(long)y*stride,rowBytes).CopyTo(pixels.Slice(y*rowBytes,rowBytes));
        }
        finally{handle.ReleasePointer();}
    }
    public void Dispose(){reusable=null;gate.Dispose();view.Dispose();mapping.Dispose();}
}
