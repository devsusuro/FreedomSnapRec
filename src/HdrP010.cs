using System.Buffers.Binary;
namespace FreedomSnapRec;
internal static class HdrP010
{
    // Common conversion emits planar low-bit 10-bit samples. AMF consumes P010:
    // high-bit 16-bit Y followed by interleaved high-bit U/V, without color conversion.
    internal static byte[] Pack(ReadOnlySpan<byte> planar,Size size)
        =>PackCore(planar,size,false);
    internal static byte[] Pack422(ReadOnlySpan<byte> planar,Size size)=>PackCore(planar,size,true);
    static byte[] PackCore(ReadOnlySpan<byte> planar,Size size,bool rows)
    {
        int bytes=HdrColorPipeline.FrameBytes(size,rows?"422":"420");if(planar.Length!=bytes)throw new ArgumentException("Invalid planar HDR frame size.");
        byte[] result=new byte[bytes];int pixels=checked(size.Width*size.Height),samples=rows?pixels/2:pixels/4,uOffset=pixels*2,vOffset=uOffset+samples*2;
        for(int i=0;i<pixels;i++)BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(i*2,2),Read(planar,i*2));
        for(int i=0;i<samples;i++){BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(uOffset+i*4,2),Read(planar,uOffset+i*2));BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(uOffset+i*4+2,2),Read(planar,vOffset+i*2));}
        return result;
    }
    static ushort Read(ReadOnlySpan<byte> data,int offset)
    {
        ushort sample=BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset,2));
        if(sample>1023)throw new ArgumentException("Invalid 10-bit sample.");return (ushort)(sample<<6);
    }
}
