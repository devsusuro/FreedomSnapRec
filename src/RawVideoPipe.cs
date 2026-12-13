using System.Buffers.Binary;
using System.Text;
namespace FreedomSnapRec;

// Streaming Matroska carries capture timestamps, unlike an un-timestamped rawvideo pipe.
internal sealed class RawVideoPipe
{
    readonly Stream output;
    readonly MatroskaFrameWriter frames;
    internal RawVideoPipe(Stream output,int width,int height,int fps)
    {
        this.output=output;
        frames=new(output);
        Write(Element(0x1A45DFA3,Join(UInt(0x4286,1),UInt(0x42F7,1),UInt(0x42F2,4),UInt(0x42F3,8),Text(0x4282,"matroska"),UInt(0x4287,4),UInt(0x4285,2))));
        Write(Id(0x18538067));Write(new byte[]{0x01,0xff,0xff,0xff,0xff,0xff,0xff,0xff});
        Write(Element(0x1549A966,Join(UInt(0x2AD7B1,100000),Text(0x4D80,"FreedomSnapRec"),Text(0x5741,"FreedomSnapRec"))));
        var bitmap=new byte[40];BinaryPrimitives.WriteInt32LittleEndian(bitmap,40);BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(4),width);BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(8),-height);
        BinaryPrimitives.WriteInt16LittleEndian(bitmap.AsSpan(12),1);BinaryPrimitives.WriteInt16LittleEndian(bitmap.AsSpan(14),32);BinaryPrimitives.WriteUInt32LittleEndian(bitmap.AsSpan(16),0x41524742);BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(20),checked(width*height*4));
        Write(Element(0x1654AE6B,Element(0xAE,Join(UInt(0xD7,1),UInt(0x73C5,1),UInt(0x83,1),UInt(0x9C,0),Text(0x86,"V_MS/VFW/FOURCC"),Element(0x63A2,bitmap),UInt(0x23E383,(ulong)(1000000000/fps)),Element(0xE0,Join(UInt(0xB0,(ulong)width),UInt(0xBA,(ulong)height)))))));
    }
    internal void Frame(byte[] bgra,TimeSpan timestamp)=>frames.Write(bgra,timestamp,key:true);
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
