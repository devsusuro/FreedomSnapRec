namespace FreedomSnapRec;
internal static class Ffv1VulkanOptions
{
    internal static string NormalizeEncoder(string value)=>value=="Vulkan"?"Vulkan":"CPU";
    internal static bool Uses(Settings s)=>s.Codec=="FFV1"&&s.EncodingMode=="Direct"&&s.DirectEncoder=="Vulkan";
    internal static int Depth(int value)=>value is >=1 and <=16?value:2;
    internal static List<string> BuildHdr(Settings s)
    {
        int level=HdrFfv1Options.Level(s),coder=Ffv1AdvancedOptions.Coder(s.Ffv1Coder);
        var args=new List<string>{"-c:v","ffv1_vulkan","-level",level.ToString(),"-coder",(coder==0?1:coder).ToString(),
            "-slicecrc",s.Ffv1Crc?"1":"0","-pix_fmt","vulkan","-g","1","-async_depth",Depth(s.Ffv1GpuAsyncDepth).ToString()};
        if(level==4)args.AddRange(["-strict","experimental"]);
        AddSliceOptions(s,args);
        return args;
    }
    internal static List<string> Build(Settings s)
    {
        // Global options are accepted by FFmpeg even when this list follows -i.
        // All callers (probe and timestamped recording input) share this exact path.
        var args=new List<string>{"-init_hw_device","vulkan=ffv1vk:"+Ffv1VulkanDevices.Resolve(s),"-filter_hw_device","ffv1vk","-c:v","ffv1_vulkan","-level","3","-coder",Ffv1AdvancedOptions.Coder(s.Ffv1Coder).ToString(),"-slicecrc",s.Ffv1Crc?"1":"0","-vf","format=bgr0,hwupload","-pix_fmt","vulkan","-g","1","-async_depth",Depth(s.Ffv1GpuAsyncDepth).ToString()};
        AddSliceOptions(s,args);
        return args;
    }
    static void AddSliceOptions(Settings s,List<string> args)
    {
        int slices=Ffv1AdvancedOptions.Slices(s.Ffv1Slices),context=Ffv1AdvancedOptions.Context(s.Ffv1Context);
        if(slices>0)args.AddRange(["-slices",slices.ToString()]);
        if(context>0)args.AddRange(["-context",context.ToString()]);
    }
}
