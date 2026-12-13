using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// Explicit P010/BT.2020-NCL HLG input only. Reference display: 1000 nits,
// zero black, system gamma 1.2. This does not identify or hook an HLG game.
internal sealed class HlgInputConverter:IDisposable
{
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int rr_hlg_input_open(int width,int height,int selected,uint low,int high,out IntPtr handle);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int rr_hlg_input_convert(IntPtr handle,byte[] input,int length,int fullRange,[Out]byte[] output,int capacity);
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern void rr_hlg_input_close(IntPtr handle);
    readonly Size size;readonly string adapterId;readonly bool cpu;IntPtr gpu;bool attempted,disposed;
    internal string ActualMode=>gpu==IntPtr.Zero?"CPU":"GPU";
    internal HlgInputConverter(Size size,string adapterId="",bool cpu=false){this.size=size;this.adapterId=adapterId;this.cpu=cpu;}
    internal static void Validate(GameHdrFrameInfo info,ReadOnlySpan<byte> input,int outputLength)
    {
        if(info.DxgiFormat!=104||info.Transfer!=3||info.Primaries!=2||info.LinearUnitNits!=0||
            !(info.DxgiColorSpace==18&&info.Range==2||info.DxgiColorSpace==19&&info.Range==1)||
            info.Width<16||info.Height<16||info.Width>16384||info.Height>16384||(info.Width&1)!=0||(info.Height&1)!=0||
            input.Length!=checked((long)info.Width*info.Height*3)||outputLength!=checked((long)info.Width*info.Height*8))
            throw new InvalidDataException("Invalid P010 HLG input layout or color description.");
        foreach(ushort sample in MemoryMarshal.Cast<byte,ushort>(input))
            if((sample&63)!=0)throw new InvalidDataException("P010 samples must be high-bit aligned.");
    }
    internal void Convert(GameHdrFrameInfo info,byte[] input,byte[] output)
    {
        ObjectDisposedException.ThrowIf(disposed,this);Validate(info,input,output.Length);
        if(info.Width!=size.Width||info.Height!=size.Height)throw new InvalidDataException("HLG input size changed.");
        if(!cpu&&!attempted)
        {
            attempted=true;uint low=0;int high=0;
            if(adapterId.Length>0){var a=GpuInventory.Enumerate().Adapters.FirstOrDefault(a=>a.Id==adapterId)??throw new IOException(L.T("hdr.gpuUnavailable",adapterId));low=unchecked((uint)a.Luid);high=(int)(a.Luid>>32);}
            try{Marshal.ThrowExceptionForHR(rr_hlg_input_open(size.Width,size.Height,adapterId.Length>0?1:0,low,high,out gpu));}
            catch(Exception e)when(adapterId.Length==0&&(e is COMException or DllNotFoundException or EntryPointNotFoundException)){Close();}
        }
        if(gpu==IntPtr.Zero){Reference(info,input,output);return;}
        // An explicitly selected GPU never silently falls back on failure.
        Marshal.ThrowExceptionForHR(rr_hlg_input_convert(gpu,input,input.Length,info.Range==1?1:0,output,output.Length));
    }
    internal static void Reference(GameHdrFrameInfo info,ReadOnlySpan<byte> input,Span<byte> output)
    {
        Validate(info,input,output.Length);var samples=MemoryMarshal.Cast<byte,ushort>(input);var result=MemoryMarshal.Cast<byte,Half>(output);
        int width=(int)info.Width,height=(int)info.Height,pixels=checked(width*height);bool full=info.Range==1;
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            int i=y*width+x,uv=pixels+(y/2)*width+(x&~1);
            double l=((samples[i]>>6)-(full?0:64))/(full?1023.0:876),
                u=((samples[uv]>>6)-512)/(full?1023.0:896),v=((samples[uv+1]>>6)-512)/(full?1023.0:896);
            double r=InverseOetf(l+1.4746*v),b=InverseOetf(l+1.8814*u),
                g=InverseOetf(l-(.2627*1.4746/.6780)*v-(.0593*1.8814/.6780)*u);
            double luminance=.2627*r+.6780*g+.0593*b,scale=luminance>0?12.5*Math.Pow(luminance,.2):0;
            r*=scale;g*=scale;b*=scale;
            result[i*4]=(Half)(1.6604910021*r-.5876411388*g-.0728498633*b);
            result[i*4+1]=(Half)(-.1245504745*r+1.1328998971*g-.0083494226*b);
            result[i*4+2]=(Half)(-.0181507634*r-.1005788980*g+1.1187296614*b);
            result[i*4+3]=(Half)1;
        }
    }
    static double InverseOetf(double signal){signal=Math.Clamp(signal,0,1);return signal<=.5?signal*signal/3:(Math.Exp((signal-.55991073)/.17883277)+.28466892)/12;}
    void Close(){if(gpu!=IntPtr.Zero){rr_hlg_input_close(gpu);gpu=IntPtr.Zero;}}
    public void Dispose(){if(disposed)return;Close();disposed=true;}
}
