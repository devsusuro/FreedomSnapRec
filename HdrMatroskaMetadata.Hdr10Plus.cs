using System.Text;
using System.Buffers.Binary;

namespace FreedomSnapRec;

internal static partial class HdrMatroskaMetadata
{
    const uint Info=0x1549A966, SimpleBlock=0xA3, BlockGroup=0xA0, Block=0xA1;
    const uint BlockAdditions=0x75A1, BlockMore=0xA6, BlockAddId=0xEE, BlockAdditional=0xA5;
    const ulong Hdr10PlusBlockId=4;

    // Input is our single-track FFmpeg intermediate. The final mux creates new seek tables.
    internal static void InsertHdr10Plus(Stream input,Stream output,string codec,int fps,Func<long,byte[]> metadata,Action complete)
    {
        if(fps is <1 or >240)throw new ArgumentOutOfRangeException(nameof(fps));
        string codecId=codec switch
        {
            "AV1"=>"V_AV1",
            "H264"=>"V_MPEG4/ISO/AVC",
            "VP9"=>"V_VP9",
            "FFV1"=>"V_FFV1",
            _=>throw new ArgumentException("Unsupported HDR10+ codec.",nameof(codec))
        };
        bool av1=codec=="AV1";
        var root=SequentialHeader(input)??throw new InvalidDataException("Missing EBML header.");
        if(root.Id!=0x1A45DFA3||root.Size>4096)throw new InvalidDataException("Invalid Matroska header.");
        output.Write(Encode(root.Id,SequentialData(input,root.Size)));
        var segment=SequentialHeader(input)??throw new InvalidDataException("Missing Matroska segment.");
        if(segment.Id!=Segment)throw new InvalidDataException("Missing Matroska segment.");
        output.Write([0x18,0x53,0x80,0x67,0xff]); // unknown segment size

        bool haveTrack=false;
        int frames=0;long scale=1_000_000;
        while(SequentialHeader(input) is {} h)
        {
            byte[] data=SequentialData(input,h.Size);
            if(h.Id is not (Info or Tracks or Cluster))continue;
            if(h.Id==Info)
            {
                var info=Parse(data);var time=info.SingleOrDefault(e=>e.Id==0x2AD7B1);
                if(time is not null)scale=checked((long)Unsigned(time.Data));
                if(scale<=0||scale>1_000_000_000/fps)throw new InvalidDataException("Invalid HDR10+ timestamp scale.");
            }
            if(h.Id==Tracks)
            {
                if(haveTrack)throw new InvalidDataException("Duplicate Matroska tracks.");
                data=ValidatePlusTrack(data,codecId,av1);
                haveTrack=true;
            }
            else if(h.Id==Cluster)
            {
                if(!haveTrack)throw new InvalidDataException("Missing HDR10+ video track.");
                var entries=Parse(data);
                long clusterTime=checked((long)Unsigned(entries.Single(e=>e.Id==0xE7).Data));
                for(int i=0;i<entries.Count;i++)
                {
                    var entry=entries[i];
                    if(entry.Id is not (SimpleBlock or BlockGroup))continue;
                    var group=entry.Id==BlockGroup?Parse(entry.Data):null;
                    var block=group?.Single(e=>e.Id==Block)??entry;
                    if(block.Data.Length<5||block.Data[0]!=0x81||(block.Data[3]&0x06)!=0)
                        throw new InvalidDataException("Unsupported HDR10+ Matroska video block.");
                    long time=checked((clusterTime+BinaryPrimitives.ReadInt16BigEndian(block.Data.AsSpan(1,2)))*scale);
                    long index=checked((long)decimal.Round((decimal)time*fps/1_000_000_000,0,MidpointRounding.AwayFromZero));
                    if(index<0||Math.Abs((decimal)time-(decimal)index*1_000_000_000/fps)>scale)throw new InvalidDataException("HDR10+ requires constant-rate frame timestamps.");
                    byte[] payload=metadata(index);
                    if(av1)
                    {
                        var rewritten=block with{Data=InsertAv1Metadata(block.Data,payload)};
                        if(group is null)entries[i]=rewritten;
                        else
                        {
                            group[group.IndexOf(block)]=rewritten;
                            entries[i]=entry with{Data=Master(group)};
                        }
                    }
                    else
                    {
                        if(group is null)
                        {
                            bool key=(block.Data[3]&0x80)!=0;
                            block.Data[3]&=0x08; // SimpleBlock's key/discardable flags do not exist on Block.
                            group=[block with{Id=Block}];
                            // A zero ReferenceBlock preserves the non-keyframe flag when the actual references are unknown.
                            if(!key)group.Add(new(0xFB,[0]));
                        }
                        AddBlockMetadata(group,payload);
                        entries[i]=new(BlockGroup,Master(group));
                    }
                    frames++;
                }
                data=Master(entries);
            }
            WriteTopLevelElement(output,h.Id,data);
            if(h.Id==Cluster)output.Flush();
        }
        if(frames==0)throw new InvalidDataException("No HDR10+ video frames.");
        complete();
    }

    static byte[] ValidatePlusTrack(byte[] data,string codecId,bool av1)
    {
        var tracks=Parse(data);
        var track=tracks.Single(e=>e.Id==0xAE);
        var fields=Parse(track.Data);
        if(Unsigned(fields.Single(e=>e.Id==0x83).Data)!=1||
           Unsigned(fields.Single(e=>e.Id==0xD7).Data)!=1||
           Encoding.UTF8.GetString(fields.Single(e=>e.Id==0x86).Data)!=codecId)
            throw new InvalidDataException("Unexpected HDR10+ Matroska video track.");
        if(av1)return data;
        var mappings=fields.Where(e=>e.Id==0x41E4).ToArray();
        var maximum=fields.SingleOrDefault(e=>e.Id==0x55EE);
        if(mappings.Any(e=>Parse(e.Data).Any(f=>f.Id==0x41F0&&Unsigned(f.Data)==Hdr10PlusBlockId)))
            throw new InvalidDataException("HDR10+ block addition ID is already in use.");
        if(maximum is null||Unsigned(maximum.Data)<Hdr10PlusBlockId)
        {
            if(maximum is not null)fields.Remove(maximum);
            fields.Add(new(0x55EE,Integer(Hdr10PlusBlockId)));
        }
        fields.Add(new(0x41E4,Join([Encode(0x41F0,Integer(Hdr10PlusBlockId)),Encode(0x41E7,Integer(4))])));
        tracks[tracks.IndexOf(track)]=track with{Data=Master(fields)};
        return Master(tracks);
    }

    static void AddBlockMetadata(List<Element> group,byte[] payload)
    {
        var current=group.SingleOrDefault(e=>e.Id==BlockAdditions);
        var additions=current is null?new List<Element>():Parse(current.Data);
        if(additions.Any(e=>e.Id==BlockMore&&Parse(e.Data).Any(f=>f.Id==BlockAddId&&Unsigned(f.Data)==Hdr10PlusBlockId)))
            throw new InvalidDataException("Duplicate HDR10+ block addition.");
        additions.Add(new(BlockMore,Join([Encode(BlockAddId,Integer(Hdr10PlusBlockId)),Encode(BlockAdditional,payload)])));
        var updated=new Element(BlockAdditions,Master(additions));
        if(current is null)group.Add(updated);
        else group[group.IndexOf(current)]=updated;
    }

    static byte[] InsertAv1Metadata(byte[] block,byte[] payload)
    {
        int offset=4;
        while(offset<block.Length)
        {
            int header=block[offset],kind=(header>>3)&15;
            if(kind is 3 or 6)
            {
                // Low-overhead OBU, ITU-T T.35 metadata type 4, then trailing bits.
                byte[] metadata=[0x2a,checked((byte)(payload.Length+2)),4,..payload,0x80];
                var result=new byte[checked(block.Length+metadata.Length)];
                block.AsSpan(0,offset).CopyTo(result);
                metadata.CopyTo(result,offset);
                block.AsSpan(offset).CopyTo(result.AsSpan(offset+metadata.Length));
                return result;
            }
            if((header&2)==0)throw new InvalidDataException("AV1 OBU is missing its size.");
            int position=offset+1+((header&4)!=0?1:0);
            ulong length=0;
            for(int shift=0;;shift+=7)
            {
                if(position>=block.Length||shift>49)throw new InvalidDataException("Invalid AV1 OBU size.");
                byte value=block[position++];
                length|=(ulong)(value&127)<<shift;
                if(value<128)break;
            }
            if(length>(ulong)(block.Length-position))throw new InvalidDataException("Truncated AV1 OBU.");
            offset=position+(int)length;
        }
        throw new InvalidDataException("Missing AV1 frame OBU.");
    }
}
