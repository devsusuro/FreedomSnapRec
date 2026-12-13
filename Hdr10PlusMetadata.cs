using System.Buffers.Binary;

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace FreedomSnapRec;

internal sealed class Hdr10PlusMetadata
{
    static readonly int[] Percentiles=[1,5,10,25,50,75,90,95,99];
    static readonly int[] Linear=Enumerable.Range(0,4096).Select(i=>DecodePq(i/4095.0)).ToArray();
    readonly int[] histogram=new int[4096];

    internal byte[] Analyze(ReadOnlySpan<byte> frame,Size size,bool p010=false,string chroma="420",bool p210=false)
    {
        int pixels=checked(size.Width*size.Height);
        if(frame.Length!=HdrColorPipeline.FrameBytes(size,chroma))throw new ArgumentException(nameof(frame));
        int tileSize=Math.Max(2,2*(int)Math.Ceiling(Math.Sqrt(pixels/16384.0)));
        Array.Clear(histogram);
        long sum=0;
        bool packed=p010||p210;int uPlane=pixels*2,vPlane=uPlane+(chroma=="444"?pixels*2:chroma=="422"?pixels:pixels/2);
        int shift=packed?6:0;
        for(int top=0;top<size.Height;top+=tileSize)
        for(int left=0;left<size.Width;left+=tileSize)
        {
            int width=Math.Min(tileSize,size.Width-left),height=Math.Min(tileSize,size.Height-top);
            // Sample all four pixel phases. Vary the 2x2 position between
            // tiles while keeping it stable between frames.
            uint mix=unchecked((uint)(left/tileSize)*0x9e3779b9u+(uint)(top/tileSize)*0x85ebca6bu);
            mix=unchecked((mix^(mix>>16))*0x7feb352du);
            mix=unchecked((mix^(mix>>15))*0x846ca68bu);
            int x0=left+2*(int)((mix&0xffff)%Math.Max(1,width/2));
            int y0=top+2*(int)((mix>>16)%Math.Max(1,height/2));
            for(int dy=0;dy<Math.Min(height,2);dy++)
            for(int dx=0;dx<Math.Min(width,2);dx++)
            {
                int x=x0+dx,y=y0+dy;
                int weight=((width+1-dx)/2)*((height+1-dy)/2);
                int sample=(chroma=="444"?y*size.Width+x:chroma=="422"?y*(size.Width/2)+x/2:(y/2)*(size.Width/2)+x/2)*2;
                int luma=BinaryPrimitives.ReadUInt16LittleEndian(frame[((y*size.Width+x)*2)..])>>shift;
                int cb=BinaryPrimitives.ReadUInt16LittleEndian(frame[(uPlane+(packed?sample*2:sample))..])>>shift;
                int cr=BinaryPrimitives.ReadUInt16LittleEndian(frame[(packed?uPlane+sample*2+2:vPlane+sample)..])>>shift;
                double l=(luma-64)/876.0,u=(cb-512)/896.0,v=(cr-512)/896.0;
                int r=Index(l+1.4746*v),g=Index(l-.164553*u-.571353*v),b=Index(l+1.8814*u);
                int max=Math.Max(r,Math.Max(g,b));histogram[max]+=weight;sum+=(long)Linear[max]*weight;
            }
        }
        var (redMax,greenMax,blueMax)=ChannelMaxima(MemoryMarshal.Cast<byte,ushort>(frame),size,chroma,packed);
        var payload=new BitPayload();
        payload.Write(8,1); // Application version
        payload.Write(2,1); // One processing window
        payload.Write(27,0); // Profile A uses luminance statistics without tone-mapping curves
        payload.Write(1,0);
        payload.Write(17,redMax);payload.Write(17,greenMax);payload.Write(17,blueMax);
        payload.Write(17,(int)((sum+pixels/2)/pixels));
        payload.Write(4,Percentiles.Length);
        int bin=0,cumulative=histogram[0];
        foreach(int percentile in Percentiles)
        {
            long rank=((long)pixels*percentile+99)/100;
            while(cumulative<rank)cumulative+=histogram[++bin];
            payload.Write(7,percentile);payload.Write(17,Linear[bin]);
        }
        payload.Write(10,0); // Fraction of bright pixels is unused
        payload.Write(1,0);payload.Write(1,0);payload.Write(1,0);

        return [0xb5,0x00,0x3c,0x00,0x01,0x04,..payload.Bytes];
    }

    static (int Red,int Green,int Blue) ChannelMaxima(ReadOnlySpan<ushort> frame,Size size,string chroma,bool packed)
    {
        int dx=chroma=="444"?1:2,dy=chroma=="420"?2:1;
        int pixels=size.Width*size.Height,columns=size.Width/dx;
        int vPlane=pixels+columns*(size.Height/dy);
        int shift=packed?6:0;
        const double redV=1.4746*876/896,greenU=.164553*876/896,greenV=.571353*876/896,blueU=1.8814*876/896;
        double red=0,green=0,blue=0;
        var redLanes=Vector256<double>.Zero;
        var greenLanes=Vector256<double>.Zero;
        var blueLanes=Vector256<double>.Zero;
        ref ushort first=ref MemoryMarshal.GetReference(frame);
        var lowWord=Vector256.Create(0xffffu);
        var luminanceOffset=Vector256.Create(64);
        var chromaOffset=Vector256.Create(512);
        var redFactor=Vector256.Create(redV);
        var greenCbFactor=Vector256.Create(greenU);
        var greenCrFactor=Vector256.Create(greenV);
        var blueFactor=Vector256.Create(blueU);
        void Accumulate(Vector128<int> luma,Vector128<int> cb,Vector128<int> cr)
        {
            var l=Avx.ConvertToVector256Double(luma);
            var u=Avx.ConvertToVector256Double(cb);
            var v=Avx.ConvertToVector256Double(cr);
            redLanes=Avx.Max(redLanes,Avx.Add(l,Avx.Multiply(v,redFactor)));
            greenLanes=Avx.Max(greenLanes,Avx.Subtract(Avx.Subtract(l,Avx.Multiply(u,greenCbFactor)),Avx.Multiply(v,greenCrFactor)));
            blueLanes=Avx.Max(blueLanes,Avx.Add(l,Avx.Multiply(u,blueFactor)));
        }
        for(int y=0;y<size.Height;y+=dy)
        {
            int index=y*size.Width,uv=y/dy*columns,x=0;
            if(Avx2.IsSupported)
            {
                // Each iteration handles eight chroma samples. Keep the
                // reads inside their rows and leave leftover samples to scalar.
                for(;x<=size.Width-8*dx;x+=8*dx,index+=8*dx,uv+=8)
                {
                    Vector256<int> luma,cb,cr;
                    if(dx==1)
                        luma=Avx2.ConvertToVector256Int32(Vector128.LoadUnsafe(ref first,(nuint)index));
                    else
                    {
                        var l=Vector256.LoadUnsafe(ref first,(nuint)index);
                        if(dy==2)l=Avx2.Max(l,Vector256.LoadUnsafe(ref first,(nuint)(index+size.Width)));
                        var pairs=l.AsUInt32();
                        luma=Avx2.Max(Avx2.And(pairs,lowWord),Avx2.ShiftRightLogical(pairs,16)).AsInt32();
                    }
                    if(packed)
                    {
                        var pairs=Vector256.LoadUnsafe(ref first,(nuint)(pixels+2*uv)).AsUInt32();
                        cb=Avx2.ShiftRightLogical(Avx2.And(pairs,lowWord),6).AsInt32();
                        cr=Avx2.ShiftRightLogical(pairs,22).AsInt32();
                        luma=Avx2.ShiftRightLogical(luma.AsUInt32(),6).AsInt32();
                    }
                    else
                    {
                        cb=Avx2.ConvertToVector256Int32(Vector128.LoadUnsafe(ref first,(nuint)(pixels+uv)));
                        cr=Avx2.ConvertToVector256Int32(Vector128.LoadUnsafe(ref first,(nuint)(vPlane+uv)));
                    }
                    luma=Avx2.Subtract(luma,luminanceOffset);
                    cb=Avx2.Subtract(cb,chromaOffset);
                    cr=Avx2.Subtract(cr,chromaOffset);
                    Accumulate(luma.GetLower(),cb.GetLower(),cr.GetLower());
                    Accumulate(luma.GetUpper(),cb.GetUpper(),cr.GetUpper());
                }
            }
            for(;x<size.Width;x+=dx,index+=dx,uv++)
            {
                // With shared chroma, all channels increase with luma.
                // The brightest luma in the block gives all three maxima.
                int luma=frame[index];
                if(dx==2)luma=Math.Max(luma,frame[index+1]);
                if(dy==2)luma=Math.Max(luma,Math.Max(frame[index+size.Width],frame[index+size.Width+1]));
                int cb=frame[pixels+(packed?2*uv:uv)]>>shift;
                int cr=frame[packed?pixels+2*uv+1:vPlane+uv]>>shift;
                // Compare in luma-code units and normalize the three maxima once.
                double l=(luma>>shift)-64,u=cb-512,v=cr-512;
                double r=l+v*redV,g=l-u*greenU-v*greenV,b=l+u*blueU;
                if(r>red)red=r;
                if(g>green)green=g;
                if(b>blue)blue=b;
            }
        }
        if(Avx2.IsSupported)
            for(int lane=0;lane<Vector256<double>.Count;lane++)
            {
                red=Math.Max(red,redLanes.GetElement(lane));
                green=Math.Max(green,greenLanes.GetElement(lane));
                blue=Math.Max(blue,blueLanes.GetElement(lane));
            }
        return (Linear[Index(red/876)],Linear[Index(green/876)],Linear[Index(blue/876)]);
    }

    internal static byte[] HevcNal(byte[] t35)
    {
        byte[] rbsp=[4,(byte)t35.Length,..t35,0x80];
        var nal=new List<byte>{0,0,0,1,0x4e,1};
        int zeros=0;
        foreach(byte value in rbsp)
        {
            if(zeros==2&&value<=3){nal.Add(3);zeros=0;}
            nal.Add(value);zeros=value==0?zeros+1:0;
        }
        return nal.ToArray();
    }

    static int Index(double pq)=>Math.Clamp((int)Math.Round(pq*4095),0,4095);

    static int DecodePq(double pq)
    {
        double v=Math.Pow(pq,32.0/2523);
        return (int)Math.Round(100000*Math.Pow(Math.Max(0,v-3424.0/4096)/(2413.0/128-2392.0/128*v),16384.0/2610));
    }

    sealed class BitPayload
    {
        // Fixed size for a version-1, single-window payload with nine percentiles.
        internal readonly byte[] Bytes=new byte[43];
        int offset;
        internal void Write(int width,int value)
        {
            for(int bit=width-1;bit>=0;bit--,offset++)
                Bytes[offset>>3]|=(byte)(((value>>bit)&1)<<(7-(offset&7)));
        }
    }
}
