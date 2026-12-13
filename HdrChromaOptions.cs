namespace FreedomSnapRec;

internal static class HdrChromaOptions
{
    internal static string Normalize(string? value)=>value is "422" or "444"?value:"420";
    internal static string Stored(Settings s)=>Normalize(s.Codec switch{"H264"=>s.H264HdrChroma,"HEVC"=>s.H265HdrChroma,"AV1"=>s.Av1HdrChroma,"VP9"=>s.Vp9HdrChroma,_=>"420"});
    internal static void Set(Settings s,string value)
    {
        value=Normalize(value);
        switch(s.Codec){case "H264":s.H264HdrChroma=value;break;case "HEVC":s.H265HdrChroma=value;break;case "AV1":s.Av1HdrChroma=value;break;case "VP9":s.Vp9HdrChroma=value;break;}
    }
    internal static string[] Choices(Settings s)
    {
        if(s.Codec=="H264"&&s.DirectEncoder=="NVIDIA"&&QpRangeOptions.FixedZero(s))return ["444"];
        bool all=s.EncodingMode=="Direct"&&(s.Codec switch
        {
            "H264"=>s.DirectEncoder=="NVIDIA"||H264SoftwareOptions.UsesX264(s),
            "HEVC"=>s.DirectEncoder=="NVIDIA"||H265SoftwareOptions.UsesX265(s),
            "AV1"=>s.DirectEncoder=="CPU"&&Av1SoftwareOptions.Name(s) is "libaom-av1" or "librav1e",
            "VP9"=>s.DirectEncoder=="CPU",
            _=>false
        });
        return all?["420","422","444"]:["420"];
    }
    internal static string Effective(Settings s)
    {
        if(s.Codec=="FFV1")return HdrFfv1Options.Uses444(s)?"444":"420";
        var choices=Choices(s);string requested=Stored(s);return choices.Contains(requested)?requested:choices[0];
    }
    internal static bool Packed422(Settings s)=>HdrRecordingOptions.Enabled(s)&&s.DirectEncoder=="NVIDIA"&&Effective(s)=="422";
    internal static string Label(string chroma)=>chroma switch{"422"=>"4:2:2","444"=>"4:4:4",_=>"4:2:0"};
    internal static int Index(string chroma)=>chroma switch{"422"=>1,"444"=>2,_=>0};
    internal static string Av1Profile(Settings s)=>Effective(s) switch{"422"=>"Professional","444"=>"High",_=>"Main"};
    internal static string Planar(Settings s)=>"yuv"+Effective(s)+"p10le";
    internal static string Input(Settings s)=>Packed422(s)?"p210le":HdrRecordingOptions.PacksP010(s)?"p010le":Planar(s);
    internal static int Profile(Settings s)=>Effective(s) switch{"444"=>1,"422"=>2,_=>0};
    internal static string H264Profile(Settings s)=>QpRangeOptions.FixedZero(s)||Effective(s)=="444"?"High 4:4:4 Predictive":Effective(s)=="422"?"High 4:2:2":"High 10";
    internal static void Copy(Settings from,Settings to){to.H264HdrChroma=from.H264HdrChroma;to.H265HdrChroma=from.H265HdrChroma;to.Av1HdrChroma=from.Av1HdrChroma;to.Vp9HdrChroma=from.Vp9HdrChroma;}
}
