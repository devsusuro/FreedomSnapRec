using System.Buffers.Binary;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class AudioGain
{
    // Scale a copy: WASAPI owns the original packet. Saturation prevents integer wraparound.
    internal static void Apply(WaveFormat format,ReadOnlySpan<byte> input,Span<byte> output,int percent)
    {
        if(percent is <0 or >300)throw new ArgumentOutOfRangeException(nameof(percent));
        if(output.Length<input.Length)throw new ArgumentException(nameof(output));
        if(percent==100){input.CopyTo(output);return;}
        string type=LiveAudioEncoder.RawFormat(format);int width=format.BitsPerSample/8;
        if(input.Length%width!=0)throw new ArgumentException(nameof(input));
        double gain=percent/100.0;
        switch(type)
        {
            case "u8":
                for(int i=0;i<input.Length;i++)output[i]=(byte)Math.Clamp(Math.Round((input[i]-128)*gain)+128,0,255);
                break;
            case "s16le":
                for(int i=0;i<input.Length;i+=2)
                    BinaryPrimitives.WriteInt16LittleEndian(output[i..],(short)Math.Clamp(Math.Round(BinaryPrimitives.ReadInt16LittleEndian(input[i..])*gain),short.MinValue,short.MaxValue));
                break;
            case "s24le":
                for(int i=0;i<input.Length;i+=3)
                {
                    int value=input[i]|input[i+1]<<8|input[i+2]<<16;
                    if((value&0x800000)!=0)value|=unchecked((int)0xff000000);
                    int sample=(int)Math.Clamp(Math.Round(value*gain),-8388608,8388607);
                    output[i]=(byte)sample;output[i+1]=(byte)(sample>>8);output[i+2]=(byte)(sample>>16);
                }
                break;
            case "s32le":
                for(int i=0;i<input.Length;i+=4)
                    BinaryPrimitives.WriteInt32LittleEndian(output[i..],(int)Math.Clamp(Math.Round(BinaryPrimitives.ReadInt32LittleEndian(input[i..])*gain),int.MinValue,int.MaxValue));
                break;
            case "f32le":
                for(int i=0;i<input.Length;i+=4)
                {
                    float sample=BinaryPrimitives.ReadSingleLittleEndian(input[i..]);
                    BinaryPrimitives.WriteSingleLittleEndian(output[i..],float.IsFinite(sample)?(float)Math.Clamp(sample*gain,-1,1):0);
                }
                break;
            case "f64le":
                for(int i=0;i<input.Length;i+=8)
                {
                    double sample=BinaryPrimitives.ReadDoubleLittleEndian(input[i..]);
                    BinaryPrimitives.WriteDoubleLittleEndian(output[i..],double.IsFinite(sample)?Math.Clamp(sample*gain,-1,1):0);
                }
                break;
        }
    }
}
