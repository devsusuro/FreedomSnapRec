using System.Buffers.Binary;
namespace FreedomSnapRec;

internal static partial class HdrMatroskaMetadata
{
    // Some AMF AV1 drivers copy HEVC-scaled mastering values into AV1 MDCV.
    // Correct only identified metadata OBUs in our video-only intermediate MKV.
    // Packet lengths, image OBUs, timestamps, cluster positions and cues stay fixed.
    internal static void NormalizeAmdAv1(string path,Hdr10Metadata metadata)
    {
        metadata.Validate();using var file=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        var root=Read(file);if(root.Id!=0x1A45DFA3)throw new InvalidDataException("Expected EBML.");file.Position=root.End;
        var segment=Read(file);if(segment.Id!=Segment)throw new InvalidDataException("Missing segment.");
        int found=0;bool validated=false;
        while(file.Position<segment.End)
        {
            var h=Read(file);
            if(h.Id==Tracks)
            {
                byte[] tracks=new byte[checked((int)(h.End-h.Data))];file.ReadExactly(tracks);
                var entries=Parse(tracks).Where(e=>e.Id==0xAE).ToArray();
                if(entries.Length!=1)throw new InvalidDataException("Expected a single video track.");
                var fields=Parse(entries[0].Data);
                if(Unsigned(fields.Single(e=>e.Id==0x83).Data)!=1||Unsigned(fields.Single(e=>e.Id==0xD7).Data)!=1||System.Text.Encoding.UTF8.GetString(fields.Single(e=>e.Id==0x86).Data)!="V_AV1")throw new InvalidDataException("Expected AV1 video track 1.");
                validated=true;
            }
            else if(h.Id==Cluster)
            {
                if(!validated||h.End-h.Data>64*1024*1024)throw new InvalidDataException("Unsupported AV1 cluster layout.");
                byte[] original=new byte[checked((int)(h.End-h.Data))];file.ReadExactly(original);var entries=Parse(original);int previous=found;
                for(int i=0;i<entries.Count;i++)
                {
                    if(entries[i].Id==0xA3)found+=NormalizeBlock(entries[i].Data,metadata);
                    else if(entries[i].Id==0xA0)
                    {
                        var group=Parse(entries[i].Data);foreach(var block in group.Where(e=>e.Id==0xA1))found+=NormalizeBlock(block.Data,metadata);
                        entries[i]=entries[i] with{Data=Master(group)};
                    }
                }
                if(found>previous)
                {
                    byte[] replacement=Master(entries);if(replacement.Length!=original.Length)throw new InvalidDataException("AV1 cluster length changed.");
                    file.Position=h.Data;file.Write(replacement);
                }
            }
            file.Position=h.End;
        }
        if(found==0)throw new InvalidDataException("AMD AV1 mastering metadata OBU is missing.");file.Flush(true);
    }
    static int NormalizeBlock(byte[] block,Hdr10Metadata metadata)
    {
        using var input=new MemoryStream(block,false);ulong track=Vint(input,false,out _);int start=checked((int)input.Position);
        if(track!=1||start+3>block.Length||(block[start+2]&6)!=0)throw new InvalidDataException("Unsupported AV1 block track/lacing.");
        int p=start+3,count=0;
        while(p<block.Length)
        {
            int header=block[p++],type=(header>>3)&15;
            if((header&0x81)!=0||(header&2)==0)throw new InvalidDataException("Unsupported AV1 OBU header.");
            if((header&4)!=0){if(p>=block.Length)throw new InvalidDataException("Truncated OBU extension.");p++;}
            int size=ReadLeb(block,ref p),end=checked(p+size);if(end>block.Length)throw new InvalidDataException("OBU exceeds block.");
            if(type==5)
            {
                int metadataType=ReadLeb(block,ref p);
                if(metadataType==2)
                {
                    if(end-p!=25||block[end-1]!=0x80)throw new InvalidDataException("Unexpected AV1 MDCV payload.");
                    double[] chroma=[.708,.292,.170,.797,.131,.046,.3127,.329];
                    bool hevc=true,av1=true;
                    for(int n=0;n<8;n++){int value=BinaryPrimitives.ReadUInt16BigEndian(block.AsSpan(p+n*2));hevc&=Math.Abs(value-chroma[n]*50000)<=1.01;av1&=Math.Abs(value-chroma[n]*65536)<=1.01;}
                    uint max=BinaryPrimitives.ReadUInt32BigEndian(block.AsSpan(p+16)),min=BinaryPrimitives.ReadUInt32BigEndian(block.AsSpan(p+20));
                    hevc&=Math.Abs(max-metadata.MasteringMaxNits*10000.0)<=1&&Math.Abs(min-(double)metadata.MasteringMinNits*10000)<=1;
                    av1&=Math.Abs(max-metadata.MasteringMaxNits*256.0)<=1&&Math.Abs(min-(double)metadata.MasteringMinNits*16384)<=1;
                    if(!hevc&&!av1)throw new InvalidDataException("Unrecognized AMD AV1 mastering values; refusing to overwrite metadata.");
                    for(int n=0;n<8;n++)BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(p+n*2),checked((ushort)Math.Round(chroma[n]*65536)));
                    BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(p+16),checked((uint)Math.Round(metadata.MasteringMaxNits*256.0)));
                    BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(p+20),checked((uint)Math.Round((double)metadata.MasteringMinNits*16384)));count++;
                }
            }
            p=end;
        }
        return count;
    }
    static int ReadLeb(byte[] bytes,ref int p)
    {
        ulong value=0;for(int n=0;n<8;n++){if(p>=bytes.Length)throw new InvalidDataException("Truncated AV1 size.");byte b=bytes[p++];value|=(ulong)(b&127)<<(n*7);if((b&128)==0)return checked((int)value);}throw new InvalidDataException("Invalid AV1 size.");
    }
}
