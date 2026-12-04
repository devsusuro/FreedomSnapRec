using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// HDR-only reference conversion. Windows scRGB is linear Rec.709, with 1.0 = 80 nits.
// SDR capture and its 8-bit conversion never enter this path.
internal static class HdrColorPipeline
{
    internal static int FrameBytes(Size size,bool fullChroma=false)
        =>FrameBytes(size,fullChroma?"444":"420");
    internal static int FrameBytes(Size size,string chroma)
    {
        if(size.Width<=0||size.Height<=0||(size.Width&1)!=0||(size.Height&1)!=0)throw new ArgumentException("HDR conversion requires positive even dimensions.");
        return checked(size.Width*size.Height*(chroma switch{"444"=>6,"422"=>4,"420"=>3,_=>throw new ArgumentException("Invalid HDR chroma format.")}));
    }
    internal static double PqEncodeNits(double nits)
    {
        if(!double.IsFinite(nits))throw new ArgumentException("Luminance must be finite.");
        if(nits<=0)return 0;
        double p=Math.Pow(Math.Min(nits,10000)/10000,2610.0/16384);
        return Math.Pow((3424.0/4096+2413.0/128*p)/(1+2392.0/128*p),2523.0/32);
    }
    internal static byte[] FromScRgb(ReadOnlySpan<float> rgba,Size size,bool fullChroma=false,bool hlg=false)=>Convert<float>(rgba,size,fullChroma?"444":"420",hlg);
    internal static byte[] FromScRgbHalf(ReadOnlySpan<Half> rgba,Size size,bool fullChroma=false,bool hlg=false)=>Convert<Half>(rgba,size,fullChroma?"444":"420",hlg);
    internal static byte[] FromScRgb(ReadOnlySpan<float> rgba,Size size,string chroma,bool hlg=false)=>Convert<float>(rgba,size,chroma,hlg);
    internal static byte[] FromScRgbHalf(ReadOnlySpan<Half> rgba,Size size,string chroma,bool hlg=false)=>Convert<Half>(rgba,size,chroma,hlg);
    static byte[] Convert<T>(ReadOnlySpan<T> rgba,Size size,string chroma,bool hlg=false)where T:unmanaged,IFloatingPointIeee754<T>
    {
        bool fullChroma=chroma=="444",rows=chroma=="422";
        int bytes=FrameBytes(size,chroma),pixels=checked(size.Width*size.Height);
        if(rgba.Length!=checked(pixels*4))throw new ArgumentException("Expected tightly packed RGBA scRGB samples.");
        byte[] output=new byte[bytes];int uOffset=pixels*2,vOffset=uOffset+(fullChroma?pixels*2:rows?pixels:pixels/2);
        for(int y=0;y<size.Height;y+=2)for(int x=0;x<size.Width;x+=2)
        {
            double cb=0,cr=0;
            for(int dy=0;dy<2;dy++)
            {
                double rowCb=0,rowCr=0;
                for(int dx=0;dx<2;dx++)
                {
                int pixel=(y+dy)*size.Width+x+dx,source=pixel*4;
                double r=double.CreateChecked(rgba[source]),g=double.CreateChecked(rgba[source+1]),b=double.CreateChecked(rgba[source+2]),a=double.CreateChecked(rgba[source+3]);
                if(!double.IsFinite(r)||!double.IsFinite(g)||!double.IsFinite(b)||!double.IsFinite(a)||Math.Abs(a-1)>.000001)throw new ArgumentException("Only finite, opaque scRGB frames are supported; HDR alpha composition is a later stage.");
                // Preserve negative scRGB components until after the gamut transform.
                // They can represent valid wide-gamut colors in the Rec.709 basis.
                var (red,green,blue)=hlg?ToHlg(r,g,b):ToPq(r,g,b);
                double luma=.2627*red+.6780*green+.0593*blue;
                Put(output,pixel*2,64+876*luma,64,940);
                double u=(blue-luma)/(2*(1-.0593)),v=(red-luma)/(2*(1-.2627));
                if(fullChroma)
                {
                    Put(output,uOffset+pixel*2,512+896*u,64,960);
                    Put(output,vOffset+pixel*2,512+896*v,64,960);
                }
                else{cb+=u;cr+=v;rowCb+=u;rowCr+=v;}
                }
                if(rows)
                {
                    int sample=(y+dy)*(size.Width/2)+x/2;
                    Put(output,uOffset+sample*2,512+896*rowCb/2,64,960);
                    Put(output,vOffset+sample*2,512+896*rowCr/2,64,960);
                }
            }
            if(fullChroma||rows)continue;
            int sample420=(y/2)*(size.Width/2)+x/2;
            // Average a 2x2 footprint: centered 4:2:0 chroma, limited-range 10-bit samples.
            Put(output,uOffset+sample420*2,512+896*cb/4,64,960);
            Put(output,vOffset+sample420*2,512+896*cr/4,64,960);
        }
        return output;
    }
    internal static byte[] PreserveScRgb(byte[] rgba,Size source)
    {
        Size size=RecordingPadding.EncodedSize(source);
        var result=new byte[FrameBytes(size,"444")];
        PreserveScRgbInto(rgba,source,result);
        return result;
    }
    internal static void PreserveScRgbInto(byte[] rgba,Size source,byte[] result)
    {
        Size size=RecordingPadding.EncodedSize(source);
        if(rgba.Length!=checked(source.Width*source.Height*8)||result.Length!=FrameBytes(size,"444"))
            throw new ArgumentException("Invalid scRGB input or planar FP16 output size.");
        int planeSamples=checked(size.Width*size.Height);
        var input=MemoryMarshal.Cast<byte,ulong>(rgba.AsSpan());
        var output=MemoryMarshal.Cast<byte,ushort>(result.AsSpan());
        var green=output[..planeSamples];
        var blue=output.Slice(planeSamples,planeSamples);
        var red=output[(2*planeSamples)..];
        int from=0;
        for(int y=0;y<source.Height;y++)
        {
            int to=y*size.Width;
            for(int x=0;x<source.Width;x++,to++)
            {
                ulong pixel=input[from++];
                green[to]=(ushort)(pixel>>16);blue[to]=(ushort)(pixel>>32);red[to]=(ushort)pixel;
            }
            if(size.Width!=source.Width)green[to]=blue[to]=red[to]=0;
        }
        if(size.Height!=source.Height)
        {
            int padding=source.Height*size.Width;
            green[padding..].Clear();blue[padding..].Clear();red[padding..].Clear();
        }
    }

    internal static byte[] RgbPqFromScRgb(byte[] rgba,Size source)
    {
        Size size=RecordingPadding.EncodedSize(source);
        var output=new byte[FrameBytes(size,"444")];
        RgbPqFromScRgbInto(rgba,source,output);return output;
    }
    internal static void RgbPqFromScRgbInto(byte[] rgba,Size source,byte[] output)
    {
        Size size=RecordingPadding.EncodedSize(source);
        if(rgba.Length!=checked(source.Width*source.Height*8)||output.Length!=FrameBytes(size,"444"))
            throw new ArgumentException("Invalid scRGB input or RGB PQ output size.");
        int planeSamples=checked(size.Width*size.Height);
        var rgb=MemoryMarshal.Cast<byte,Half>(rgba.AsSpan());
        var codes=MemoryMarshal.Cast<byte,ushort>(output.AsSpan());
        var green=codes[..planeSamples];
        var blue=codes.Slice(planeSamples,planeSamples);
        var red=codes[(2*planeSamples)..];
        for(int y=0;y<source.Height;y++)
        {
            int input=y*source.Width*4,offset=y*size.Width;
            for(int x=0;x<source.Width;x++,input+=4,offset++)
            {
                var (r,g,b)=ToBt2020((double)rgb[input],(double)rgb[input+1],(double)rgb[input+2]);
                green[offset]=RgbPqCodes.Encode(80*g);blue[offset]=RgbPqCodes.Encode(80*b);red[offset]=RgbPqCodes.Encode(80*r);
            }
            if(size.Width!=source.Width)green[offset]=blue[offset]=red[offset]=0;
        }
        if(size.Height!=source.Height)
        {
            int firstPaddingSample=source.Height*size.Width;
            green[firstPaddingSample..].Clear();blue[firstPaddingSample..].Clear();red[firstPaddingSample..].Clear();
        }
    }

    static class RgbPqCodes
    {
        const int Maximum=1023;
        // Keep the original rounding close to an inverse-PQ boundary, where
        // floating-point error in the inverse can change the quantized code.
        const double BoundaryToleranceNits=1e-6;
        static readonly double[] thresholds=BuildThresholds();
        static readonly ushort[] firstCodes=BuildFirstCodes();
        static double[] BuildThresholds()
        {
            var result=new double[Maximum];
            for(int i=0;i<result.Length;i++)
            {
                double p=Math.Pow((i+.5)/Maximum,32.0/2523);
                result[i]=10000*Math.Pow(Math.Max(0,p-3424.0/4096)/(2413.0/128-2392.0/128*p),16384.0/2610);
            }
            return result;
        }
        static ushort[] BuildFirstCodes()
        {
            var result=new ushort[(BitConverter.SingleToInt32Bits(10000f)>>16)+1];
            for(int i=0;i<result.Length;i++)
            {
                int index=Array.BinarySearch(thresholds,(double)BitConverter.Int32BitsToSingle(i<<16));
                result[i]=(ushort)(index<0?~index:index+1);
            }
            return result;
        }
        internal static ushort Encode(double nits)
        {
            if(!double.IsFinite(nits))throw new ArgumentException("Luminance must be finite.");
            if(nits<=0)return 0;
            if(nits>=10000)return Maximum;
            int code=firstCodes[BitConverter.SingleToInt32Bits((float)nits)>>16];
            while(code<Maximum&&nits>=thresholds[code])code++;
            while(code>0&&nits<thresholds[code-1])code--;
            if((code<Maximum&&thresholds[code]-nits<=BoundaryToleranceNits)||
               (code>0&&nits-thresholds[code-1]<=BoundaryToleranceNits))
                return (ushort)Math.Clamp((int)Math.Round(Maximum*PqEncodeNits(nits),MidpointRounding.AwayFromZero),0,Maximum);
            return (ushort)code;
        }
    }

    static (double Red,double Green,double Blue) ToBt2020(double r,double g,double b)=>
        (.627403895934699*r+.329283038377883*g+.043313065687418*b,
         .069097289358232*r+.919540395075459*g+.011362315566309*b,
         .016391438875150*r+.088013307877226*g+.895595253247624*b);

    static (double Red,double Green,double Blue) ToPq(double r,double g,double b)
    {
        var (red,green,blue)=ToBt2020(r,g,b);
        return (PqEncodeNits(80*red),PqEncodeNits(80*green),PqEncodeNits(80*blue));
    }

    static (double Red,double Green,double Blue) ToHlg(double r,double g,double b)
    {
        var (red,green,blue)=ToBt2020(r,g,b);
        // BT.2100 reference display: 1000 cd/m², zero black, system gamma 1.2.
        // Undo the luminance-dependent OOTF before applying the HLG OETF.
        double luminance=.2627*red+.6780*green+.0593*blue;
        if(luminance<=0)return (0,0,0);
        double scale=.08*Math.Pow(luminance*.08,1/1.2-1);
        return (HlgSignal(red*scale),HlgSignal(green*scale),HlgSignal(blue*scale));
    }

    static double HlgSignal(double value)
    {
        value=Math.Clamp(value,0,1);
        const double a=.17883277,b=.28466892,c=.55991073;
        return value<=1.0/12?Math.Sqrt(3*value):a*Math.Log(12*value-b)+c;
    }

    static void Put(byte[] target,int offset,double value,int minimum,int maximum)=>BinaryPrimitives.WriteUInt16LittleEndian(target.AsSpan(offset,2),(ushort)Math.Clamp((int)Math.Round(value,MidpointRounding.AwayFromZero),minimum,maximum));
}
