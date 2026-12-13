using System.Buffers.Binary;
namespace FreedomSnapRec;

// Only edits the reserved header of our seekable FFmpeg WebM/MKV outputs.
// Cluster bytes/positions and cue cluster positions never move. SeekHead and
// changed Tracks CRC-32 are rebuilt; lack of reserved space is an error.
internal static partial class HdrMatroskaMetadata
{
    internal const int Padding=4096;
    const uint Segment=0x18538067,Cluster=0x1F43B675,SeekHead=0x114D9B74,Tracks=0x1654AE6B,Void=0xEC,Crc=0xBF;
    sealed record Element(uint Id,byte[] Data){internal byte[] Bytes()=>Encode(Id,Data);}
    readonly record struct Header(uint Id,long Start,long Data,long End);
    internal static void Apply(string path,Hdr10Metadata metadata)=>ApplyCore(path,metadata,"V_VP9");
    internal static void ApplyAv1(string path,Hdr10Metadata metadata)=>ApplyCore(path,metadata,"V_AV1");
    static void ApplyCore(string path,Hdr10Metadata metadata,string expectedCodec)
    {
        metadata.Validate();using var file=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        Header root=Read(file);if(root.Id!=0x1A45DFA3)throw new InvalidDataException("Not an EBML document.");file.Position=root.End;
        var segment=Read(file);if(segment.Id!=Segment)throw new InvalidDataException("Missing Matroska segment.");
        long start=segment.Data,end=0;var entries=new List<(Header Header,Element Value)>();
        while(file.Position<segment.End)
        {
            var h=Read(file);if(h.Id==Cluster){end=h.Start;break;}
            if(h.End-start>16*1024*1024||h.End>file.Length||h.Id==Crc)throw new InvalidDataException("Unsupported HDR metadata header layout.");
            byte[] data=new byte[checked((int)(h.End-h.Data))];file.ReadExactly(data);entries.Add((h,new(h.Id,data)));
        }
        if(end<=start||entries.Count(x=>x.Header.Id==Tracks)!=1||entries.Count(x=>x.Header.Id==SeekHead)!=1)throw new InvalidDataException("HDR output needs one Tracks and SeekHead before its clusters.");
        int length=checked((int)(end-start));byte[] original=new byte[length];file.Position=start;file.ReadExactly(original);
        var rewritten=entries.Where(e=>e.Header.Id!=Void).Select(e=>e.Header.Id==Tracks?e.Value with{Data=RewriteTracks(e.Value.Data,metadata,expectedCodec)}:e.Value).ToList();
        // Use fixed-width seek integers so the second pass cannot change lengths.
        int seekIndex=rewritten.FindIndex(e=>e.Id==SeekHead);rewritten[seekIndex]=rewritten[seekIndex] with{Data=RewriteSeek(rewritten[seekIndex].Data,null)};
        var positions=new Dictionary<uint,ulong>();long offset=0;
        foreach(var e in rewritten){if(!positions.TryAdd(e.Id,(ulong)offset))throw new InvalidDataException("Duplicate HDR header element.");offset+=e.Bytes().Length;}
        rewritten[seekIndex]=rewritten[seekIndex] with{Data=RewriteSeek(rewritten[seekIndex].Data,positions)};
        byte[] result=Join(rewritten.Select(e=>e.Bytes()));int remaining=length-result.Length;if(remaining<2)throw new InvalidDataException("Insufficient reserved HDR metadata space.");result=Join([result,VoidBytes(remaining)]);if(result.Length!=length)throw new InvalidDataException("HDR header length changed.");
        // A failed write retains the original header where the device permits it.
        try{file.Position=start;file.Write(result);file.Flush(true);}catch{try{file.Position=start;file.Write(original);file.Flush(true);}catch{}throw;}
    }
    static byte[] RewriteTracks(byte[] data,Hdr10Metadata metadata,string expectedCodec)
    {
        int videos=0;var entries=Parse(data);
        for(int i=0;i<entries.Count;i++)if(entries[i].Id==0xAE)
        {
            var fields=Parse(entries[i].Data);if(fields.FirstOrDefault(e=>e.Id==0x83) is not {} type||Unsigned(type.Data)!=1)continue;
            if(fields.FirstOrDefault(e=>e.Id==0x86) is not {} codec||System.Text.Encoding.UTF8.GetString(codec.Data)!=expectedCodec)throw new InvalidDataException("HDR metadata codec does not match "+expectedCodec+".");
            int vi=fields.FindIndex(e=>e.Id==0xE0);if(vi<0)throw new InvalidDataException("Missing video track settings.");var video=Parse(fields[vi].Data);int ci=video.FindIndex(e=>e.Id==0x55B0);var colour=ci<0?new List<Element>():Parse(video[ci].Data);
            colour.RemoveAll(e=>e.Id is 0x55D0 or 0x55BC or 0x55BD);
            colour.Add(new(0x55D0,Join(new[]{Float(0x55D1,.708),Float(0x55D2,.292),Float(0x55D3,.170),Float(0x55D4,.797),Float(0x55D5,.131),Float(0x55D6,.046),Float(0x55D7,.3127),Float(0x55D8,.3290),Float(0x55D9,metadata.MasteringMaxNits),Float(0x55DA,(double)metadata.MasteringMinNits)})));
            // Zero means unknown in the template; do not invent measured CLL/FALL.
            if(metadata.MaxContentLightLevel>0)colour.Add(new(0x55BC,Integer((ulong)metadata.MaxContentLightLevel)));
            if(metadata.MaxFrameAverageLightLevel>0)colour.Add(new(0x55BD,Integer((ulong)metadata.MaxFrameAverageLightLevel)));
            var element=new Element(0x55B0,Master(colour));if(ci<0)video.Add(element);else video[ci]=element;
            fields[vi]=fields[vi] with{Data=Master(video)};entries[i]=entries[i] with{Data=Master(fields)};videos++;
        }
        if(videos!=1)throw new InvalidDataException("Expected one HDR video track.");return Master(entries);
    }
    static byte[] RewriteSeek(byte[] data,IReadOnlyDictionary<uint,ulong>? positions)
    {
        var entries=Parse(data);for(int i=0;i<entries.Count;i++)if(entries[i].Id==0x4DBB)
        {
            var fields=Parse(entries[i].Data);var id=fields.Single(e=>e.Id==0x53AB);int p=fields.FindIndex(e=>e.Id==0x53AC);if(p<0)throw new InvalidDataException("Invalid seek entry.");ulong target=Unsigned(fields[p].Data);uint key=checked((uint)Unsigned(id.Data));if(positions is not null&&positions.TryGetValue(key,out ulong value))target=value;
            fields[p]=new(0x53AC,Integer(target,8));entries[i]=entries[i] with{Data=Master(fields)};
        }return Master(entries);
    }
    static readonly uint[] CrcTable=CreateCrcTable();
    static uint[] CreateCrcTable()
    {
        var table=new uint[8*256];
        for(int index=0;index<256;index++)
        {
            uint value=(uint)index;
            for(int bit=0;bit<8;bit++)
                value=(value>>1)^((value&1)!=0?0xedb88320u:0);
            table[index]=value;
        }
        for(int slice=1;slice<8;slice++)
        for(int index=0;index<256;index++)
        {
            uint value=table[(slice-1)*256+index];
            table[slice*256+index]=table[(byte)value]^(value>>8);
        }
        return table;
    }
    static byte[] Master(List<Element> entries)
    {
        const int crcSize=6;
        bool crc=entries.RemoveAll(e=>e.Id==Crc)>0;
        int start=crc?crcSize:0;
        int size=start;
        foreach(var element in entries)
            size=checked(size+IntegerWidth(element.Id)+SizeWidth(element.Data.Length)+element.Data.Length);
        var result=new byte[size];
        int offset=start;
        foreach(var element in entries)
            offset+=WriteElement(result.AsSpan(offset),element.Id,element.Data);
        if(!crc)return result;
        uint value=0xffffffff;
        var remaining=result.AsSpan(crcSize);
        while(remaining.Length>=8)
        {
            uint low=BinaryPrimitives.ReadUInt32LittleEndian(remaining)^value;
            uint high=BinaryPrimitives.ReadUInt32LittleEndian(remaining[4..]);
            value=CrcTable[7*256+(byte)low]^CrcTable[6*256+(byte)(low>>8)]
                ^CrcTable[5*256+(byte)(low>>16)]^CrcTable[4*256+(byte)(low>>24)]
                ^CrcTable[3*256+(byte)high]^CrcTable[2*256+(byte)(high>>8)]
                ^CrcTable[256+(byte)(high>>16)]^CrcTable[(byte)(high>>24)];
            remaining=remaining[8..];
        }
        foreach(byte b in remaining)value=CrcTable[(byte)(value^b)]^(value>>8);
        result[0]=(byte)Crc;
        result[1]=0x84;
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(2,4),~value);
        return result;
    }
    static List<Element> Parse(byte[] bytes)
    {using var input=new MemoryStream(bytes,false);var result=new List<Element>();while(input.Position<input.Length){var h=Read(input);if(h.End>input.Length)throw new InvalidDataException("EBML child exceeds parent.");byte[] data=new byte[checked((int)(h.End-h.Data))];input.ReadExactly(data);result.Add(new(h.Id,data));}return result;}
    static Header Read(Stream input)
    {
        long start=input.Position;ulong id=Vint(input,true,out _),size=Vint(input,false,out int width);long data=input.Position;
        if(size==(1UL<<(width*7))-1){if(id!=Segment)throw new InvalidDataException("Unknown EBML child size.");return new((uint)id,start,data,input.Length);}
        long end=checked(data+(long)size);if(end>input.Length)throw new InvalidDataException("Truncated EBML element.");return new(checked((uint)id),start,data,end);
    }
    static ulong Vint(Stream s,bool id,out int width)
    {
        int first=s.ReadByte();if(first<=0)throw new InvalidDataException("Invalid EBML integer.");width=1;int mask=128;while((first&mask)==0){mask>>=1;width++;}if(width>(id?4:8))throw new InvalidDataException("Oversized EBML integer.");ulong value=(ulong)(id?first:first&(mask-1));for(int i=1;i<width;i++){int next=s.ReadByte();if(next<0)throw new EndOfStreamException();value=(value<<8)|(uint)next;}return value;
    }
    static ulong Unsigned(byte[] bytes){if(bytes.Length is <1 or >8)throw new InvalidDataException("Invalid unsigned EBML value.");ulong value=0;foreach(byte b in bytes)value=(value<<8)|b;return value;}
    static int IntegerWidth(ulong value)=>Math.Max(1,8-System.Numerics.BitOperations.LeadingZeroCount(value)/8);
    static int SizeWidth(int length){int width=1;while(width<8&&(ulong)length>=(1UL<<(7*width))-1)width++;return width;}
    static void WriteInteger(Span<byte> bytes,ulong value)
    {
        for(int i=bytes.Length-1;i>=0;i--){bytes[i]=(byte)value;value>>=8;}
    }
    static byte[] Integer(ulong n,int width=0)
    {
        byte[] bytes=new byte[width==0?IntegerWidth(n):width];
        WriteInteger(bytes,n);
        return bytes;
    }
    static byte[] Float(uint id,double n){byte[] b=new byte[8];BinaryPrimitives.WriteInt64BigEndian(b,BitConverter.DoubleToInt64Bits(n));return Encode(id,b);}
    static int WriteElement(Span<byte> output,uint id,byte[] data)
    {
        int header=WriteElementHeader(output,id,data.Length);
        data.CopyTo(output[header..]);
        return header+data.Length;
    }
    static int WriteElementHeader(Span<byte> header,uint id,int dataLength)
    {
        int idWidth=IntegerWidth(id),sizeWidth=SizeWidth(dataLength);
        WriteInteger(header[..idWidth],id);
        WriteInteger(header.Slice(idWidth,sizeWidth),(1UL<<(7*sizeWidth))|(uint)dataLength);
        return idWidth+sizeWidth;
    }
    static void WriteTopLevelElement(Stream output,uint id,byte[] data)
    {
        Span<byte> header=stackalloc byte[12];
        int width=WriteElementHeader(header,id,data.Length);
        output.Write(header[..width]);
        output.Write(data);
    }
    static byte[] Encode(uint id,byte[] data)
    {
        var result=new byte[checked(IntegerWidth(id)+SizeWidth(data.Length)+data.Length)];
        WriteElement(result,id,data);
        return result;
    }
    static byte[] VoidBytes(int length){for(int width=1;width<=8;width++){int payload=length-1-width;if(payload>=0&&(ulong)payload<(1UL<<(7*width))-1)return Join([new byte[]{0xEC},Integer((1UL<<(7*width))|(ulong)(uint)payload,width),new byte[payload]]);}throw new InvalidDataException("Invalid EBML padding size.");}
    static byte[] Join(IEnumerable<byte[]> arrays){var a=arrays.ToArray();byte[] result=new byte[checked(a.Sum(b=>b.Length))];int offset=0;foreach(var b in a){b.CopyTo(result,offset);offset+=b.Length;}return result;}
}
