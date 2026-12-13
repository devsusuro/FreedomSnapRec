using System.Buffers.Binary;
using System.Text;

namespace FreedomSnapRec;

internal static partial class HdrMatroskaMetadata
{
    // Preserve packet presentation timestamps and coding order. Unlike raw HEVC
    // remuxing, this also preserves the timing of reordered B-frames.
    internal static void InsertHevcPlus(Stream input,Stream output,int fps,Func<long,byte[]> metadata,Action complete)
    {
        if(fps is <1 or >240)throw new ArgumentOutOfRangeException(nameof(fps));
        var root=SequentialHeader(input)??throw new InvalidDataException("Missing EBML header.");
        if(root.Id!=0x1A45DFA3||root.Size>4096)throw new InvalidDataException("Invalid EBML header.");
        output.Write(Encode(root.Id,SequentialData(input,root.Size)));
        var segment=SequentialHeader(input)??throw new InvalidDataException("Missing Matroska segment.");
        if(segment.Id!=Segment)throw new InvalidDataException("Missing Matroska segment.");
        output.Write([0x18,0x53,0x80,0x67,0xff]);
        long scale=1_000_000;int nalLength=0;long frames=0;
        while(SequentialHeader(input) is {} header)
        {
            byte[] data=SequentialData(input,header.Size);
            if(header.Id==Info)
            {
                var info=Parse(data);var time=info.SingleOrDefault(e=>e.Id==0x2AD7B1);
                if(time is not null)scale=checked((long)Unsigned(time.Data));
                if(scale<=0||scale>1_000_000_000/fps)throw new InvalidDataException("Invalid HEVC timestamp scale.");
                output.Write(Encode(Info,data));
            }
            else if(header.Id==Tracks)
            {
                if(nalLength!=0)throw new InvalidDataException("Duplicate HEVC tracks.");
                var entries=Parse(data);var fields=Parse(entries.Single(e=>e.Id==0xAE).Data);
                if(Unsigned(fields.Single(e=>e.Id==0xD7).Data)!=1||Unsigned(fields.Single(e=>e.Id==0x83).Data)!=1||
                    Encoding.UTF8.GetString(fields.Single(e=>e.Id==0x86).Data)!="V_MPEGH/ISO/HEVC")
                    throw new InvalidDataException("Expected one HEVC video track.");
                var config=fields.Single(e=>e.Id==0x63A2).Data;
                if(config.Length<23||config[0]!=1)throw new InvalidDataException("Invalid HEVC codec configuration.");
                nalLength=(config[21]&3)+1;output.Write(Encode(Tracks,data));
            }
            else if(header.Id==Cluster)
            {
                if(nalLength==0)throw new InvalidDataException("Missing HEVC track before cluster.");
                var entries=Parse(data);long timestamp=checked((long)Unsigned(entries.Single(e=>e.Id==0xE7).Data));
                for(int i=0;i<entries.Count;i++)
                {
                    var entry=entries[i];if(entry.Id is not (SimpleBlock or BlockGroup))continue;
                    var group=entry.Id==BlockGroup?Parse(entry.Data):null;var block=group?.Single(e=>e.Id==Block)??entry;
                    if(block.Data.Length<5||block.Data[0]!=0x81||(block.Data[3]&6)!=0)
                        throw new InvalidDataException("Unsupported HEVC video block.");
                    long time=checked((timestamp+BinaryPrimitives.ReadInt16BigEndian(block.Data.AsSpan(1,2)))*scale);
                    long index=checked((long)decimal.Round((decimal)time*fps/1_000_000_000,0,MidpointRounding.AwayFromZero));
                    if(index<0||Math.Abs((decimal)time-(decimal)index*1_000_000_000/fps)>scale)
                        throw new InvalidDataException("HEVC HDR10+ requires constant-rate frame timestamps.");
                    var updated=block with{Data=InsertHevcMetadata(block.Data,nalLength,metadata(index))};
                    if(group is null)entries[i]=updated;
                    else{group[group.IndexOf(block)]=updated;entries[i]=entry with{Data=Master(group)};}
                    frames++;
                }
                WriteTopLevelElement(output,Cluster,Master(entries));output.Flush();
            }
            // Old SeekHead/Cues refer to byte positions before insertion. The final
            // FFmpeg mux writes new seek tables; no stale offsets are copied.
        }
        if(frames==0)throw new InvalidDataException("No HEVC HDR10+ frames.");
        complete();
    }

    static byte[] InsertHevcMetadata(byte[] block,int lengthWidth,byte[] payload)
    {
        if(payload.Length!=49)throw new InvalidDataException("Invalid HDR10+ metadata.");
        int offset=4,insertAt=-1;
        while(offset<block.Length)
        {
            if(block.Length-offset<lengthWidth)throw new InvalidDataException("Truncated HEVC NAL length.");
            uint length=0;for(int i=0;i<lengthWidth;i++)length=(length<<8)|block[offset+i];
            int start=offset+lengthWidth;
            if(length<2||length>(uint)(block.Length-start))throw new InvalidDataException("Invalid HEVC NAL length.");
            int size=checked((int)length);int type=(block[start]>>1)&63;
            if(type<32&&size>=3&&(block[start+2]&128)!=0)
            {
                if(insertAt>=0)throw new InvalidDataException("Multiple HEVC pictures in one packet.");
                insertAt=offset;
            }
            offset=start+size;
        }
        if(insertAt<0)throw new InvalidDataException("Missing HEVC picture in video packet.");
        var sei=Hdr10PlusMetadata.HevcNal(payload).AsSpan(4);
        if((ulong)sei.Length>=(1UL<<(lengthWidth*8)))throw new InvalidDataException("HEVC SEI exceeds NAL length field.");
        var result=new byte[checked(block.Length+lengthWidth+sei.Length)];
        block.AsSpan(0,insertAt).CopyTo(result);
        Span<byte> prefix=stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(prefix,(uint)sei.Length);
        prefix[(4-lengthWidth)..].CopyTo(result.AsSpan(insertAt));
        sei.CopyTo(result.AsSpan(insertAt+lengthWidth));
        block.AsSpan(insertAt).CopyTo(result.AsSpan(insertAt+lengthWidth+sei.Length));
        return result;
    }

    static (uint Id,ulong Size)? SequentialHeader(Stream input)
    {
        int first=input.ReadByte();if(first<0)return null;
        static (ulong Value,int Width) Read(Stream stream,int first,bool id)
        {
            if(first<=0)throw new InvalidDataException("Invalid EBML integer.");
            int width=1,mask=128;while((first&mask)==0){mask>>=1;width++;}
            if(width>(id?4:8))throw new InvalidDataException("Oversized EBML integer.");
            ulong value=(ulong)(id?first:first&(mask-1));
            for(int i=1;i<width;i++){int b=stream.ReadByte();if(b<0)throw new EndOfStreamException();value=(value<<8)|(uint)b;}
            return(value,width);
        }
        var key=Read(input,first,true);var size=Read(input,input.ReadByte(),false);
        if(size.Value==(1UL<<(size.Width*7))-1&&key.Value!=Segment)
            throw new InvalidDataException("Unknown Matroska child size.");
        return(checked((uint)key.Value),size.Value);
    }
    static byte[] SequentialData(Stream input,ulong size)
    {
        if(size>128*1024*1024)throw new InvalidDataException("Matroska HDR10+ element is too large.");
        byte[] data=new byte[checked((int)size)];input.ReadExactly(data);return data;
    }
}
