namespace FreedomSnapRec;
internal static class LosslessOptions
{
    internal static bool CanUseVideoLossless(Settings s)=>
        s.EncodingMode=="Direct"&&s.CaptureTarget is not ("Audio" or "Webcam")&&!HdrH264Options.Enabled(s)&&
        (s.DirectEncoder=="NVIDIA" ? s.Codec=="H264"&&
            (s.H264Chroma=="444"||s.H264Chroma!="422"&&s.H264BitDepth!=10)||s.Codec=="HEVC"&&!HdrRecordingOptions.Enabled(s)
        : s.DirectEncoder=="CPU"&&(s.Codec switch
        {
            "H264"=>H264SoftwareOptions.UsesX264(s),
            "HEVC"=>H265SoftwareOptions.UsesX265(s)&&!s.H265Hdr,
            "AV1"=>Av1SoftwareOptions.Name(s) is "libaom-av1" or "libsvtav1",
            "VP9"=>HdrRecordingOptions.Enabled(s),
            _=>false
        }));
    internal static bool UsesVideoLossless(Settings s)=>s.VideoLossless&&CanUseVideoLossless(s);
    internal static bool IsLossless(string codec)=>codec is "FFV1" or "UtVideo";
    internal static void Validate(Settings s)
    {
        if(IsLossless(s.Codec)&&s.Mode!="소리만"&&s.CaptureTarget!="Audio"&&(s.EncodingMode!="Direct"||(s.DirectEncoder!="CPU"&&!Ffv1VulkanOptions.Uses(s))||s.Container is not ("mkv" or "avi")))
            throw new InvalidOperationException(L.T("lossless.required"));
    }
    internal static List<string> Build(Settings s)
    {
        Validate(s);
        var args=s.Codec=="FFV1"?Ffv1AdvancedOptions.Build(s):UtVideoOptions.Build(s);
        // RGB samples go directly to a reversible RGB representation. Never
        // pass through the limited-range YUV420 filter used by lossy codecs.
        args.AddRange(new[]{"-color_range","pc","-colorspace","rgb"});
        if(s.Codec=="FFV1"&&!Ffv1VulkanOptions.Uses(s))KeyframeOptions.Add(args,s);
        args.AddRange(s.FixedFps||s.Container=="avi"?new[]{"-fps_mode","cfr","-r",s.Fps.ToString(),"-enc_time_base:v","1:"+s.Fps}:new[]{"-fps_mode","passthrough","-enc_time_base:v","1:10000"});
        return args;
    }
}
