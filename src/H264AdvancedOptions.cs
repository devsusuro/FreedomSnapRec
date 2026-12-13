using System.Text.RegularExpressions;
namespace FreedomSnapRec;
internal static class H264AdvancedOptions
{
    internal static string Normalize(string profile)=>profile is "Baseline" or "Main" or "High"?profile:"Auto";
    internal static bool CanRequest10(Settings s)=>CanRequest444(s);
    internal static int EffectiveDepth(Settings s)=>CanRequest10(s)&&s.H264BitDepth==10?10:8;
    internal static string NormalizeChroma(string value)=>value is "422" or "444"?value:"420";
    internal static string Encoder(Settings s)=>s.EncodingMode=="Automatic"?"h264_mf":DirectEncoderOptions.Name(s);
    internal static bool CanRequest444(Settings s)=>s.Codec=="H264"&&s.EncodingMode=="Direct"&&s.CaptureTarget is not ("Audio" or "Webcam")&&Encoder(s) is "libx264" or "h264_nvenc";
    internal static bool CanRequest422(Settings s)=>CanRequest444(s)&&!LosslessOptions.UsesVideoLossless(s);
    internal static string EffectiveChroma(Settings s)=>NormalizeChroma(s.H264Chroma) switch
    {
        "422" when CanRequest422(s)=>"422",
        "444" when CanRequest444(s)=>"444",
        _=>"420"
    };
    internal static bool Explicit(Settings s)=>s.Codec=="H264"&&(LosslessOptions.UsesVideoLossless(s)||H264SoftwareOptions.UsesX264(s)&&QpRangeOptions.FixedZero(s)||Normalize(s.H264Profile)!="Auto"||EffectiveChroma(s)!="420"||H264BFrames.Value(s)>0||EffectiveDepth(s)==10);
    internal static string EffectiveProfile(Settings s)
    {
        if(LosslessOptions.UsesVideoLossless(s)||H264SoftwareOptions.UsesX264(s)&&QpRangeOptions.FixedZero(s)||EffectiveChroma(s)=="444")return "High444";
        if(EffectiveChroma(s)=="422")return "High422";
        return EffectiveDepth(s)==10?"High10":Normalize(s.H264Profile);
    }
    internal static string EncodingProfile(Settings s)=>EffectiveProfile(s)=="Auto"&&H264BFrames.Value(s)>0?"Main":EffectiveProfile(s);
    internal static string ProfileArgument(string encoder,string profile)=>profile=="High444"?encoder=="h264_nvenc"?"high444p":"high444":encoder=="h264_mf"?profile switch{"Baseline"=>"66","Main"=>"77","High"=>"100",_=>throw new ArgumentException(profile)}:profile=="Baseline"&&encoder is "libopenh264" or "h264_amf"?"constrained_baseline":profile.ToLowerInvariant();
    static void Set(List<string> args,string key,string value)
    {
        int index=args.IndexOf(key);if(index<0){args.AddRange([key,value]);return;}args[index+1]=value;
        for(int i=args.Count-2;i>index;i--)if(args[i]==key)args.RemoveRange(i,2);
    }
    internal static List<string> Apply(List<string> args,Settings s)
    {
        if(!Explicit(s))return args;
        int index=args.IndexOf("-c:v");if(index<0||args[index+1]=="copy")return args;
        string chroma=EffectiveChroma(s);
        bool tenBit=EffectiveDepth(s)==10;
        if(args[index+1]=="h264_nvenc"&&(tenBit||chroma=="422"))
            Set(args,"-pix_fmt",chroma switch{"422"=>tenBit?"p210le":"nv16","444"=>"yuv444p10msble",_=>"p010le"});
        else if(tenBit||chroma!="420")Set(args,"-pix_fmt","yuv"+chroma+"p"+(tenBit?"10le":""));
        if(H264BFrames.Value(s)>0)
        {
            Set(args,"-bf",H264BFrames.Value(s).ToString());
            if(args[index+1]=="h264_amf"&&!AmdQpRange.Requested(s))
                Set(args,"-qp_b",(QpRangeOptions.FixedZero(s)?0:QualityOptions.Qp(s.Quality)).ToString());
        }
        Set(args,"-profile:v",ProfileArgument(args[index+1],EncodingProfile(s)));return args;
    }
    internal static int? Field(string log,string name)
    {
        var match=Regex.Match(log,@"\b"+Regex.Escape(name)+@"\s+[^\r\n]*= (\d+)\s*(?:\r?\n|$)");return match.Success?int.Parse(match.Groups[1].Value):null;
    }
    internal static string? ProfileName(string log)=>Field(log,"profile_idc") switch{66=>"Baseline",77=>"Main",88=>"Extended",100=>"High",110=>"High 10",122=>"High 4:2:2",244=>"High 4:4:4 Predictive",_=>null};
    internal static bool Matches(Settings s,string log)
    {
        if(!Explicit(s))return true;
        int expected=EncodingProfile(s) switch{"Baseline"=>66,"Main"=>77,"High422"=>122,"High444"=>244,"High10"=>110,_=>100};
        var values=Regex.Matches(log,@"\bprofile_idc\s+[^\r\n]*= (\d+)\s*(?:\r?\n|$)");
        bool profile=values.Count>0&&values.Cast<Match>().All(m=>int.Parse(m.Groups[1].Value)==expected);
        int depth=EffectiveDepth(s)-8;
        int chroma=EffectiveChroma(s) switch{"422"=>2,"444"=>3,_=>1};
        return profile&&(Field(log,"chroma_format_idc")??1)==chroma&&(Field(log,"bit_depth_luma_minus8")??0)==depth&&(Field(log,"bit_depth_chroma_minus8")??0)==depth;
    }
    internal static async Task CheckAutomaticConversion(Settings s)
    {
        if(!Explicit(s)||s.EncodingMode!="Automatic"||s.KeyframeInterval<=0)return;
        using var tools=ToolPaths.Use(s);var size=RecordingPadding.EncodedSize(s.Area.Size);
        var args=new List<string>{"-hide_banner","-nostdin","-f","lavfi","-i",$"testsrc2=s={size.Width}x{size.Height}:r={s.Fps}","-frames:v","3","-an"};
        args.AddRange(VideoEncodingOptions.Build(s));args.AddRange(["-bsf:v","trace_headers","-f","null","-"]);
        var result=await RecordingSession.RunFfmpeg(args,20).ConfigureAwait(false);
        if(result.Code!=0)throw new InvalidOperationException(L.T("encoder.initializeError","libopenh264")+result.Log);
        Verify(s,result.Log);
    }
    internal static void Verify(Settings s,string log)
    {H264BFrames.Verify(s,log);if(!Matches(s,log))throw new InvalidOperationException(L.T(EffectiveChroma(s)=="444"?"advanced.chromaMismatch":"advanced.profileMismatch",EffectiveProfile(s))+"\n"+log);}
}
