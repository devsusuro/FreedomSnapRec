using System.Globalization;

namespace FreedomSnapRec;

internal static class HdrFfv1Options
{
    internal static bool SupportsEncoder(Settings s) =>
        s.Codec == "FFV1" && s.EncodingMode == "Direct" && s.DirectEncoder is "CPU" or "Vulkan";

    internal static bool Available(Settings s) =>
        SupportsEncoder(s) && s.Container == "mkv" &&
        HdrRecordingOptions.SupportsCaptureTarget(s);

    internal static bool Enabled(Settings s) => s.Ffv1Hdr && Available(s);
    internal static bool Uses444(Settings s) => Enabled(s) && s.Ffv1HdrChroma == "444";
    internal static bool UsesRgb(Settings s) => Enabled(s) && s.DirectEncoder=="CPU" && s.Ffv1HdrChroma=="RGB";
    internal static string Chroma(string? value) => value is "444" or "RGB" ? value : "420";
    internal static bool SupportsFp16(Settings s) => Enabled(s) && Ffv1VulkanOptions.Uses(s) &&
        s.Ffv1VulkanDevice.StartsWith("NVIDIA ",StringComparison.OrdinalIgnoreCase);

    internal static bool UsesFp16(Settings s) => s.Ffv1PreserveScRgb && SupportsFp16(s);
    internal static string FormatLabel(Settings s) => UsesFp16(s)?"FP16 scRGB":UsesRgb(s)?"RGB PQ / 10-bit":Uses444(s)?"4:4:4 / 10-bit":"4:2:0 / 10-bit";
    internal static string PixelFormat(Settings s) => UsesFp16(s) ? "gbrpf16le" : UsesRgb(s) ? "gbrp10le" : Uses444(s) ? "yuv444p10le" : "yuv420p10le";
    internal static int Level(Settings s) => Ffv1VulkanOptions.Uses(s) && (UsesFp16(s)||!Uses444(s)) ? 4 : 3;

    const string ColorTags = "setparams=range=limited:color_primaries=bt2020:color_trc=smpte2084:colorspace=bt2020nc";
    const string LinearImages = ",linear_images=1,avoid_host_import=1";

    static readonly object Fp16Gate=new();
    static readonly Dictionary<(string Tool,long Stamp,long Length,string Device,string Index,string Options),Task> Fp16Checks=new();

    // Some Vulkan devices require linear images for the upload. Retry on the same device.
    internal static async Task<string> Check(Settings s)
    {
        HdrRecordingOptions.Validate(s);
        using var tools = ToolPaths.Use(s);
        string device=Ffv1VulkanOptions.Uses(s)?await Ffv1VulkanDevices.ResolveAsync(s).ConfigureAwait(false):"0";
        if(UsesFp16(s))
        {
            await CheckFp16(s,device).ConfigureAwait(false);
            return device;
        }
        var result = await Probe(s, device).ConfigureAwait(false);
        if (result.Code == 0) return device;
        if (!Ffv1VulkanOptions.Uses(s)) throw new IOException(result.Log);

        var retry = await Probe(s, device + LinearImages).ConfigureAwait(false);
        if (retry.Code != 0) throw new IOException(result.Log + Environment.NewLine + retry.Log);
        return device + LinearImages;
    }

    static Task CheckFp16(Settings original,string device)
    {
        var (probe,key)=Fp16Probe(original,device);
        lock(Fp16Gate)
        {
            if(Fp16Checks.TryGetValue(key,out var check)&&!check.IsFaulted)return check;
            if(Fp16Checks.Count>=16)
                foreach(var old in Fp16Checks.Where(item=>item.Value.IsCompleted).Select(item=>item.Key).ToArray())
                    Fp16Checks.Remove(old);
            return Fp16Checks[key]=VerifyFp16(probe,device);
        }
    }

    internal static bool Fp16Verified(Settings s)
    {
        if(!UsesFp16(s)||Ffv1VulkanDevices.Resolved(s) is not { } device)return false;
        var (_,key)=Fp16Probe(s,device);
        lock(Fp16Gate)return Fp16Checks.TryGetValue(key,out var task)&&task.IsCompletedSuccessfully;
    }

    static (Settings Probe,(string Tool,long Stamp,long Length,string Device,string Index,string Options) Key) Fp16Probe(Settings original,string device)
    {
        var probe=original.Snapshot();
        probe.Area=new Rectangle(0,0,32,24);
        probe.Fps=10;
        probe.Ffv1Slices=0;
        var tool=new FileInfo(ToolPaths.For(probe,"ffmpeg.exe"));
        return (probe,(tool.FullName,tool.Exists?tool.LastWriteTimeUtc.Ticks:0,tool.Exists?tool.Length:0,
            probe.Ffv1VulkanDevice,device,string.Join("|",EncodeArguments(probe))));
    }

    static Task VerifyFp16(Settings s,string device)=>Task.Run(async()=>
    {
        string directory=Path.Combine(Path.GetTempPath(),"FreedomSnapRec-FFV1-FP16-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string input=Path.Combine(directory,"input.rgb"),video=Path.Combine(directory,"sample.mkv"),decoded=Path.Combine(directory,"decoded.rgb");
        try
        {
            Half[] values=[(Half)(-.5),(Half)0,(Half).01,(Half)1,(Half)4,(Half)22];
            var frame=new byte[32*24*6*2];
            for(int i=0;i<frame.Length/2;i++)
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(i*2),BitConverter.HalfToUInt16Bits(values[i%values.Length]));
            File.WriteAllBytes(input,frame);
            var args=Arguments(s,video,device);
            args[args.IndexOf("pipe:0")]=input;
            var encoded=await RecordingSession.RunFfmpeg(args,15).ConfigureAwait(false);
            if(encoded.Code!=0)throw new IOException(encoded.Log);
            var restored=await RecordingSession.RunFfmpeg(
                ["-v","error","-xerror","-err_detect","crccheck","-i",video,"-pix_fmt","+gbrpf16le","-f","rawvideo",decoded],15).ConfigureAwait(false);
            if(restored.Code!=0)throw new IOException(restored.Log);
            if(!frame.AsSpan().SequenceEqual(File.ReadAllBytes(decoded)))
                throw new IOException(L.T("ffv1.fp16Mismatch"));
        }
        finally
        {
            foreach(string file in new[]{input,video,decoded})File.Delete(file);
            Directory.Delete(directory);
        }
    });

    static Task<(int Code, string Log)> Probe(Settings s, string device)
    {
        Size size = RecordingPadding.EncodedSize(s.Area.Size);
        var args = StartArguments(s, device);
        args.AddRange(["-f", "lavfi", "-i", $"color=size={size.Width}x{size.Height},format={PixelFormat(s)}", "-frames:v", "2"]);
        args.AddRange(EncodeArguments(s));
        args.AddRange(["-f", "null", "-"]);
        return Task.Run(()=>RecordingSession.RunFfmpeg(args, 20));
    }

    internal static List<string> Arguments(Settings s, string output, string device)
    {
        HdrRecordingOptions.Validate(s);
        if (!Enabled(s)) throw new InvalidOperationException(L.T("hdr.unsupported"));
        Size size = RecordingPadding.EncodedSize(s.Area.Size);
        var args = StartArguments(s, device);
        args.AddRange(["-f", "rawvideo", "-pixel_format", PixelFormat(s), "-video_size", $"{size.Width}x{size.Height}",
            "-framerate", s.Fps.ToString(CultureInfo.InvariantCulture), "-i", "pipe:0"]);
        args.AddRange(EncodeArguments(s));
        args.Add(output);
        return args;
    }

    static List<string> StartArguments(Settings s, string device)
    {
        var args = new List<string> { "-hide_banner", "-nostdin", "-n" };
        if (Ffv1VulkanOptions.Uses(s))
            args.AddRange(["-init_hw_device", "vulkan=ffv1vk:" + device, "-filter_hw_device", "ffv1vk"]);
        return args;
    }

    static List<string> EncodeArguments(Settings s)
    {
        bool vulkan = Ffv1VulkanOptions.Uses(s);
        string tags=UsesFp16(s)?"setparams=range=full:color_primaries=bt709:color_trc=linear:colorspace=gbr":UsesRgb(s)?"setparams=range=full:color_primaries=bt2020:color_trc=smpte2084:colorspace=gbr":HdrOutputOptions.Hlg(s)?ColorTags.Replace("smpte2084","arib-std-b67"):ColorTags;
        var args = new List<string> { "-map", "0:v:0", "-an", "-vf",
            vulkan ? tags + ",hwupload" : tags };
        if (!Uses444(s)&&!UsesRgb(s)&&!UsesFp16(s)) args.AddRange(["-chroma_sample_location", "center"]);
        args.AddRange(vulkan ? Ffv1VulkanOptions.BuildHdr(s) : Ffv1AdvancedOptions.BuildCpu(s, PixelFormat(s)));
        return args;
    }
}
