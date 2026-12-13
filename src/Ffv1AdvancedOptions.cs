namespace FreedomSnapRec;
internal static class Ffv1AdvancedOptions
{
    internal static readonly int[] SliceChoices=[0,4,6,9,12,16,24,32,64];
    internal static int Slices(int value)=>SliceChoices.Contains(value)?value:0;
    // The legacy coder=1 alias is the same custom Range table as coder=2.
    internal static int Coder(int value)=>value is -2 or 0?value:1;
    internal static int Context(int value)=>value==1?1:0;
    internal static string Identity(Settings s)=>$"{Slices(s.Ffv1Slices)}|{Coder(s.Ffv1Coder)}|{Context(s.Ffv1Context)}|{s.Ffv1Crc}|{Ffv1VulkanOptions.Depth(s.Ffv1GpuAsyncDepth)}|{s.Ffv1Hdr}|{s.Ffv1PreserveScRgb}|{HdrFfv1Options.Chroma(s.Ffv1HdrChroma)}";
    internal static void Copy(Settings from,Settings to){to.Ffv1Slices=Slices(from.Ffv1Slices);to.Ffv1Coder=Coder(from.Ffv1Coder);to.Ffv1Context=Context(from.Ffv1Context);to.Ffv1Crc=from.Ffv1Crc;to.Ffv1Hdr=from.Ffv1Hdr;to.Ffv1PreserveScRgb=from.Ffv1PreserveScRgb;to.Ffv1HdrChroma=HdrFfv1Options.Chroma(from.Ffv1HdrChroma);to.Ffv1GpuAsyncDepth=Ffv1VulkanOptions.Depth(from.Ffv1GpuAsyncDepth);}
    internal static List<string> Build(Settings s) =>
        Ffv1VulkanOptions.Uses(s) ? Ffv1VulkanOptions.Build(s) : BuildCpu(s, "bgr0");

    internal static List<string> BuildCpu(Settings s, string pixelFormat)
    {
        int coder = Coder(s.Ffv1Coder);
        if (pixelFormat != "bgr0" && coder == 0) coder = 1;
        var args=new List<string>{"-c:v","ffv1","-level","3","-coder",coder.ToString(),"-slicecrc",s.Ffv1Crc?"1":"0","-pix_fmt",pixelFormat};
        int slices=Slices(s.Ffv1Slices),context=Context(s.Ffv1Context);
        if(slices>0)args.AddRange(["-slices",slices.ToString()]);
        if(context>0)args.AddRange(["-context",context.ToString()]);
        return args;
    }
}
