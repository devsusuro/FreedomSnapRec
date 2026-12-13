using System.Text.Json;
using System.Text.RegularExpressions;

namespace FreedomSnapRec;

internal static class QpRangeOptions
{
    internal sealed record Override(bool Manual=false,int Min=1,int Max=51,bool FixedZero=false);

    static string Key(Settings s)
    {
        if(s.EncodingMode=="Automatic")return "Automatic-"+s.Codec;
        return s.Codec+"-"+(s.DirectEncoder!="CPU"?s.DirectEncoder:s.Codec switch
        {
            "H264"=>s.H264SoftwareEncoder,"HEVC"=>s.H265SoftwareEncoder,"AV1"=>s.Av1SoftwareEncoder,
            _=>"CPU"
        })+(HdrRecordingOptions.Enabled(s)?"-HDR":"");
    }

    static Dictionary<string,Override> Read(Settings s)
    {
        try{return JsonSerializer.Deserialize<Dictionary<string,Override>>(s.QpOverrides)??new();}
        catch(JsonException){return new();}
    }

    internal static Override Get(Settings s)=>Read(s).GetValueOrDefault(Key(s))??new();
    internal static void Set(Settings s,Override value)
    {
        var choices=Read(s);
        if(!value.Manual&&!value.FixedZero)choices.Remove(Key(s));
        else choices[Key(s)]=value;
        s.QpOverrides=JsonSerializer.Serialize(choices);
    }

    internal static bool AllowsFixedZero(Settings s)
    {
        if(s.EncodingMode!="Direct"||s.CaptureTarget is "Audio" or "Webcam"||
            LosslessOptions.UsesVideoLossless(s))return false;
        if(HdrRecordingOptions.Enabled(s))return s.Codec is "HEVC" or "H264";
        return s.Codec switch
        {
            "H264"=>H264SoftwareOptions.UsesX264(s)||s.DirectEncoder=="AMD"||
                s.DirectEncoder=="NVIDIA"&&H264AdvancedOptions.EffectiveDepth(s)==8,
            "HEVC"=>s.DirectEncoder is "CPU" or "AMD" or "NVIDIA",
            _=>false
        };
    }

    internal static bool FixedZero(Settings s)=>s.QpMode=="Fixed"&&AllowsFixedZero(s)&&Get(s).FixedZero;

    internal static bool SelectFixedQp(Settings s,int qp)
    {
        if(s.QpMode!="Fixed"||!AllowsFixedZero(s))return false;
        var choice=Get(s);
        bool zero=qp==0;
        if(choice.FixedZero==zero)return false;
        Set(s,choice with{FixedZero=zero});
        return true;
    }

    internal static void VerifyFixedZero(Settings s,string log)
    {
        bool h264=s.Codec=="H264";
        int[] Values(string field)=>Regex.Matches(log,@"\b"+field+@"\s+[^\r\n]*?=\s*(-?\d+)\s*$",RegexOptions.Multiline)
            .Select(match=>int.Parse(match.Groups[1].Value)).ToArray();
        var initial=Values(h264?"pic_init_qp_minus26":"init_qp_minus26").Distinct().ToArray();
        var deltas=Values("slice_qp_delta");
        int depthOffset=h264?6*Values("bit_depth_luma_minus8").FirstOrDefault():0;
        if(initial.Length!=1||deltas.Length==0||deltas.Any(delta=>26+initial[0]+delta+depthOffset!=0))
            throw new InvalidOperationException(L.T("qp.fixedZeroMismatch"));
    }

    internal static (int Floor,int Ceiling) LegalBounds(Settings s)
    {
        if(HdrRecordingOptions.Enabled(s))return s.Codec switch
        {
            "H264"=>(HdrH264Options.SupportsQpRange(s)?0:1,51),
            "HEVC"=>(s.DirectEncoder=="NVIDIA"||
                H265SoftwareOptions.UsesX265(s)&&(HdrOutputOptions.Hlg(s)||HdrOutputOptions.Plus(s))?0:1,51),
            "AV1"=>(HdrAv1Options.AllowsRangeZero(s)?0:1,s.DirectEncoder=="NVIDIA"?255:63),
            "VP9"=>(1,63),
            _=>(1,51)
        };
        bool zero=s.EncodingMode=="Direct"&&
            (H264SoftwareOptions.UsesX264(s)||H265SoftwareOptions.UsesX265(s)||
            s.DirectEncoder=="NVIDIA"&&(s.Codec=="HEVC"||s.Codec=="H264"&&H264AdvancedOptions.EffectiveDepth(s)==8));
        return s.Codec switch
        {
            "AV1"=>(1,s.DirectEncoder=="NVIDIA"?255:63),
            "VP9"=>(1,63),
            "MPEG4"=>(2,31),
            _=>(zero?0:1,51)
        };
    }

    internal static bool Valid(Settings s,int min,int max)
    {
        var (floor,ceiling)=LegalBounds(s);
        return min>=floor&&max>=Math.Max(1,min)&&max<=ceiling;
    }

    internal static (int Min,int Max) AutomaticBounds(Settings s)
    {
        int qp=QualityOptions.Qp(s.Quality);
        return s.Codec switch
        {
            "AV1" when s.DirectEncoder=="NVIDIA"=>Around(Math.Clamp(51-s.Quality*49/100,2,49),255),
            "AV1" or "VP9"=>ForQuality(s,1,63,63,60),
            "MPEG4"=>ForQuality(s,2,31,31,29),
            _=>(QualityOptions.RangeMin(qp),QualityOptions.RangeMax(qp))
        };
    }

    static (int Min,int Max) Around(int qp,int ceiling)=>(QualityOptions.RangeMin(qp),Math.Min(ceiling,qp+4));

    internal static (int Min,int Max) Bounds(Settings s)
    {
        var value=Get(s);
        return s.QpMode=="Range"&&value.Manual&&Valid(s,value.Min,value.Max)?(value.Min,value.Max):AutomaticBounds(s);
    }

    internal static bool UsesManualBounds(Settings s)
    {
        var value=Get(s);
        return s.QpMode=="Range"&&value.Manual&&Valid(s,value.Min,value.Max);
    }

    internal static bool Selectable(Settings s)
    {
        if(s.EncodingMode!="Direct"||s.CaptureTarget is "Audio" or "Webcam"||
            LosslessOptions.UsesVideoLossless(s))return false;
        if(HdrRecordingOptions.Enabled(s))return s.Codec switch
        {
            "H264"=>HdrH264Options.SupportsQpRange(s),
            "HEVC" or "VP9"=>true,
            "AV1"=>s.DirectEncoder=="CPU"&&Av1SoftwareOptions.Name(s) is "libaom-av1" or "libsvtav1",
            _=>false
        };
        return (s.Codec,s.DirectEncoder) switch
        {
            ("H264","CPU")=>H264SoftwareOptions.UsesX264(s),
            ("HEVC","CPU")=>H265SoftwareOptions.UsesX265(s),
            ("H264" or "HEVC","AMD")=>AmdQpRange.Available(s),
            ("H264" or "HEVC" or "AV1","NVIDIA")=>true,
            ("AV1","CPU")=>Av1SoftwareOptions.Name(s) is "libaom-av1" or "libsvtav1",
            ("VP9" or "MPEG4","CPU")=>true,
            _=>false
        };
    }

    internal static bool Requested(Settings s)=>s.QpMode=="Range"&&Selectable(s);

    // Eight quality points are four QP units on the H.264/HEVC slider.
    // Translate the same quality interval using the target encoder's own scale.
    static (int Min,int Max) ForQuality(Settings s,int minimum,int maximum,int offset,int span)
    {
        int Map(int quality)=>Math.Clamp(offset-quality*span/100,minimum,maximum);
        return (Map(s.Quality+8),Map(s.Quality-8));
    }

    internal static string[] Limits(int min,int max)=>["-qmin",min.ToString(),"-qmax",max.ToString()];

    internal static long TargetBitrate(Settings s)=>
        (long)Math.Clamp((double)s.Area.Width*s.Area.Height*s.Fps*(.03+s.Quality*.002),250000,100000000);

    internal static List<string> NvencOptions(Settings s,int qp)
    {
        long bitrate=TargetBitrate(s);
        var options=new List<string>{"-rc","vbr",
            "-b:v",bitrate.ToString(),"-maxrate",(bitrate*2).ToString(),"-bufsize",(bitrate*4).ToString()};
        var (min,max)=Bounds(s);
        options.AddRange(Limits(min,max));
        if(min==0)options.AddRange(["-cq",Math.Clamp(qp,1,max).ToString()]);
        return options;
    }
}
