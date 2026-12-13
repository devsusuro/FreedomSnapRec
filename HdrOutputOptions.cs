namespace FreedomSnapRec;

internal static class HdrOutputOptions
{
    internal const string After="After",Analyze="Analyze",Live="Live";
    internal static string Timing(string value)=>value is Analyze or Live?value:After;
    internal static string EffectiveTiming(Settings s)=>Timing(s.Hdr10PlusTiming);
    internal static string Transfer(Settings s)=>Hlg(s)?"arib-std-b67":"smpte2084";
    internal static string FormatName(Settings s)=>Hlg(s)?"HLG":Plus(s)?"HDR10+":"HDR10";

    internal static bool Hlg(Settings s)=>HdrRecordingOptions.Enabled(s)&&SupportsHlg(s)&&Preference(s).Hlg;
    internal static bool Plus(Settings s)=>HdrRecordingOptions.Enabled(s)&&SupportsPlus(s)&&Preference(s) is (false,true);

    internal static bool SupportsHlg(Settings s)=>s.Codec switch
    {
        "HEVC"=>HdrRecordingOptions.Supported(s)&&s.Container is "mp4" or "mkv",
        "H264"=>HdrH264Options.Available(s),
        "AV1"=>HdrAv1Options.Available(s),
        "VP9"=>HdrVp9Options.Available(s),
        "FFV1"=>HdrFfv1Options.Available(s)&&s.Ffv1HdrChroma=="420"&&!HdrFfv1Options.UsesFp16(s)&&
            (s.DirectEncoder=="CPU"||s.Ffv1VulkanDevice.StartsWith("NVIDIA ",StringComparison.OrdinalIgnoreCase)),
        _=>false
    };
    internal static bool SupportsPlus(Settings s)=>SupportsHlg(s)&&(s.Codec switch
    {
        "H264"=>s.Container=="mkv",
        "VP9"=>s.Container is "mkv" or "webm",
        _=>true
    });
    internal static bool CanRecordPlus(Settings s)=>SupportsPlus(s);

    internal static (bool Hlg,bool Plus) Preference(Settings s)=>s.Codec switch
    {
        "H264"=>(s.H264Hlg,s.H264Hdr10Plus),
        "HEVC"=>(s.H265Hlg,s.H265Hdr10Plus),
        "AV1"=>(s.Av1Hlg,s.Av1Hdr10Plus),
        "VP9"=>(s.Vp9Hlg,s.Vp9Hdr10Plus),
        "FFV1"=>(s.Ffv1Hlg,s.Ffv1Hdr10Plus),
        _=>default
    };

    internal static void SetPreference(Settings s,string codec,bool hlg,bool plus)
    {
        switch(codec)
        {
            case "H264": (s.H264Hlg,s.H264Hdr10Plus)=(hlg,plus);break;
            case "HEVC": (s.H265Hlg,s.H265Hdr10Plus)=(hlg,plus);break;
            case "AV1": (s.Av1Hlg,s.Av1Hdr10Plus)=(hlg,plus);break;
            case "VP9": (s.Vp9Hlg,s.Vp9Hdr10Plus)=(hlg,plus);break;
            case "FFV1": (s.Ffv1Hlg,s.Ffv1Hdr10Plus)=(hlg,plus);break;
        }
    }

    internal static void CopyPreference(Settings from,Settings to)
    {
        var (hlg,plus)=Preference(from);
        SetPreference(to,from.Codec,hlg,plus);
    }

    internal static void Validate(Settings s)
    {
        if(Plus(s)&&!CanRecordPlus(s))throw new InvalidOperationException(L.T("hdr.plus.unsupported"));
    }

    internal static void ApplyHlgArguments(List<string> args)
    {
        for(int i=args.Count-2;i>=0;i--)
        {
            if(args[i]=="-color_trc")args[i+1]="arib-std-b67";
            else if(args[i] is "-mastering_display" or "-content_light")args.RemoveRange(i,2);
        }
    }
}
