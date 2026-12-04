using System.Buffers.Binary;
using System.Buffers;
using System.Text;
namespace FreedomSnapRec;

// Temporary Matroska carries compressed packets to FFmpeg for remuxing.
// H.264 with B-frames uses AVC blocks so their timestamps are treated as PTS.
internal sealed class EncodedVideoPipe
{
    readonly Stream output;
    readonly MatroskaFrameWriter frames;
    readonly ArrayBufferWriter<byte>? avcPacket;
    readonly int width,height,fps,depth;
    bool hasHeader;
    internal EncodedVideoPipe(Stream output,int width,int height,int fps,string codec)
    {
        this.output=output;this.width=width;this.height=height;this.fps=fps;
        frames=new(output);WriteHeader(codec);
    }
    internal EncodedVideoPipe(Stream output,int width,int height,int fps,int depth)
    {
        this.output=output;this.width=width;this.height=height;this.fps=fps;this.depth=depth;
        frames=new(output);avcPacket=new();
    }
    void WriteHeader(string codec,byte[]? avcConfig=null)
    {
        Write(Element(0x1A45DFA3,Join(UInt(0x4286,1),UInt(0x42F7,1),UInt(0x42F2,4),UInt(0x42F3,8),Text(0x4282,"matroska"),UInt(0x4287,4),UInt(0x4285,2))));
        Write(Id(0x18538067));Write(new byte[]{0x01,0xff,0xff,0xff,0xff,0xff,0xff,0xff});
        Write(Element(0x1549A966,Join(UInt(0x2AD7B1,100000),Text(0x4D80,"FreedomSnapRec"),Text(0x5741,"FreedomSnapRec"))));
        var bitmap=new byte[40];BinaryPrimitives.WriteInt32LittleEndian(bitmap,40);BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(4),width);BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(8),height);
        BinaryPrimitives.WriteInt16LittleEndian(bitmap.AsSpan(12),1);BinaryPrimitives.WriteInt16LittleEndian(bitmap.AsSpan(14),24);Encoding.ASCII.GetBytes(codec=="H264"?"H264":codec=="HEVC"?"HEVC":"AV01").CopyTo(bitmap,16);BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(20),0);
        string id=avcConfig is not null?"V_MPEG4/ISO/AVC":codec=="HEVC"?"V_MPEGH/ISO/HEVC":"V_MS/VFW/FOURCC";
        Write(Element(0x1654AE6B,Element(0xAE,Join(UInt(0xD7,1),UInt(0x73C5,1),UInt(0x83,1),UInt(0x9C,0),Text(0x86,id),codec=="HEVC"?[]:Element(0x63A2,avcConfig??bitmap),UInt(0x23E383,(ulong)(1000000000/fps)),Element(0xE0,Join(UInt(0xB0,(ulong)width),UInt(0xBA,(ulong)height)))))));
        hasHeader=true;
    }
    internal void Frame(ReadOnlySpan<byte> packet,TimeSpan timestamp,bool key)
    {
        if(avcPacket is null){frames.Write(packet,timestamp,key);return;}
        avcPacket.Clear();
        ReadOnlySpan<byte> sps=default,pps=default;
        ReadOnlySpan<byte> marker=[0,0,1];
        int start=packet.IndexOf(marker);
        if(start<0)throw new InvalidDataException("NVENC H.264 packet has no start code.");
        packet=packet[(start+marker.Length)..];
        while(!packet.IsEmpty)
        {
            int next=packet.IndexOf(marker);
            var nal=next<0?packet:packet[..next];
            nal=nal.TrimEnd((byte)0);
            if(!nal.IsEmpty)
            {
                switch(nal[0]&31)
                {
                    case 7:sps=nal;break;
                    case 8:pps=nal;break;
                    default:
                        BinaryPrimitives.WriteInt32BigEndian(avcPacket.GetSpan(4),nal.Length);
                        avcPacket.Advance(4);
                        avcPacket.Write(nal);
                        break;
                }
            }
            if(next<0)break;
            packet=packet[(next+marker.Length)..];
        }
        if(!hasHeader)
        {
            if(sps.Length<4||pps.IsEmpty)throw new InvalidDataException("NVENC H.264 parameter sets are missing.");
            var config=new ArrayBufferWriter<byte>();
            config.Write<byte>([1,sps[1],sps[2],sps[3],0xff,0xe1]);
            AppendParameterSet(config,sps);
            config.Write([(byte)1]);
            AppendParameterSet(config,pps);
            if(sps[1] is 100 or 110 or 122 or 144)
                config.Write<byte>([0xfd,(byte)(0xf8|(depth-8)),(byte)(0xf8|(depth-8)),0]);
            WriteHeader("H264",config.WrittenSpan.ToArray());
        }
        if(avcPacket.WrittenCount==0)throw new InvalidDataException("NVENC H.264 picture data is missing.");
        frames.WritePresented(avcPacket.WrittenSpan,timestamp,key);
    }
    static void AppendParameterSet(ArrayBufferWriter<byte> config,ReadOnlySpan<byte> nal)
    {
        BinaryPrimitives.WriteUInt16BigEndian(config.GetSpan(2),checked((ushort)nal.Length));
        config.Advance(2);config.Write(nal);
    }
    void Write(byte[] data)=>output.Write(data);
    static byte[] Id(uint value){var bytes=BitConverter.GetBytes(value);Array.Reverse(bytes);return bytes.SkipWhile(b=>b==0).ToArray();}
    static byte[] Size(ulong value)
    {
        var bytes=new byte[MatroskaFrameWriter.SizeLength(value)];
        MatroskaFrameWriter.WriteSize(bytes,value);
        return bytes;
    }
    static byte[] Element(uint id,byte[] data)=>Join(Id(id),Size((ulong)data.Length),data);
    static byte[] UInt(uint id,ulong value){var bytes=BitConverter.GetBytes(value);Array.Reverse(bytes);var trimmed=bytes.SkipWhile(b=>b==0).ToArray();return Element(id,trimmed.Length==0?new byte[]{0}:trimmed);}
    static byte[] Text(uint id,string text)=>Element(id,Encoding.UTF8.GetBytes(text));
    static byte[] Join(params byte[][] arrays){var result=new byte[arrays.Sum(a=>a.Length)];int offset=0;foreach(var a in arrays){a.CopyTo(result,offset);offset+=a.Length;}return result;}
}
