using System.Globalization;

namespace FreedomSnapRec;

internal static class HdrH264Options
{
    static readonly string[] Colors=["-color_primaries","bt2020","-color_trc","smpte2084","-colorspace","bt2020nc","-color_range","tv","-chroma_sample_location","center"];

    internal static bool Supported(Settings s)=>s.Codec=="H264"&&s.EncodingMode=="Direct"&&
        (H264SoftwareOptions.UsesX264(s)||s.DirectEncoder=="NVIDIA");
    internal static bool Available(Settings s)=>Supported(s)&&(s.Container is "mp4" or "mkv")&&
        HdrRecordingOptions.SupportsCaptureTarget(s);
    internal static bool Enabled(Settings s)=>s.H264Hdr&&Available(s);
    internal static bool SupportsQpRange(Settings s)=>Enabled(s)&&H264SoftwareOptions.UsesX264(s);
    internal static bool Uses444(Settings s)=>Enabled(s)&&HdrChromaOptions.Effective(s)=="444";
    internal static string ProfileName(Settings s)=>HdrChromaOptions.H264Profile(s);
    internal static string ChromaName(Settings s)=>HdrChromaOptions.Effective(s) switch{"444"=>"4:4:4","422"=>"4:2:2",_=>"4:2:0"};

    internal static List<string> Arguments(Settings s,string output)
    {
        var size=RecordingPadding.EncodedSize(s.Area.Size);
        bool gpu=s.DirectEncoder=="NVIDIA";
        bool zero=QpRangeOptions.FixedZero(s),fullChroma=Uses444(s);
        HdrColorPipeline.FrameBytes(size,HdrChromaOptions.Effective(s));
        string inputFormat=HdrChromaOptions.Input(s);
        string outputFormat=gpu&&fullChroma?"yuv444p10msble":inputFormat;
        string profile=zero||fullChroma?(gpu?"high444p":"high444"):HdrChromaOptions.Effective(s)=="422"?"high422":"high10";
        string fps=s.Fps.ToString(CultureInfo.InvariantCulture);
        int qp=zero?0:QualityOptions.Qp(s.Quality);
        var metadata=HdrRecordingOptions.Metadata;
        var args=new List<string>{"-hide_banner","-nostdin","-n","-f","rawvideo","-pixel_format",inputFormat,
            "-video_size",$"{size.Width}x{size.Height}","-framerate",fps};
        args.AddRange(Colors);
        args.AddRange(["-mastering_display",metadata.MasterDisplay,"-content_light",metadata.ContentLight,"-i","pipe:0",
            "-map","0:v:0","-an","-c:v",gpu?"h264_nvenc":"libx264","-pix_fmt",outputFormat,"-profile:v",profile,"-bf",H264BFrames.Value(s).ToString(CultureInfo.InvariantCulture)]);
        if(gpu)
        {
            args.AddRange(["-preset",GpuEncodingSpeed.GetFor(s,"H264","NVIDIA"),"-rc","constqp","-forced-idr","1"]);
            if(zero)
            {
                args.AddRange(["-tune","lossless","-init_qpI","0","-init_qpP","0"]);
                if(H264BFrames.Value(s)>0)args.AddRange(["-init_qpB","0"]);
            }
        }
        else args.AddRange(["-preset",EncodingSpeed.Get(s,nameof(Settings.X264Preset))]);
        if(QpRangeOptions.Requested(s))
        {
            var (min,max)=QpRangeOptions.Bounds(s);
            // CRF 0 selects x264's lossless mode. Keep CRF positive and let qmin allow QP 0.
            args.AddRange(["-crf",Math.Clamp(qp,Math.Max(1,min),max).ToString(CultureInfo.InvariantCulture)]);
            args.AddRange(QpRangeOptions.Limits(min,max));
        }
        else args.AddRange(["-qp",qp.ToString(CultureInfo.InvariantCulture)]);
        args.AddRange(Colors);
        if(s.KeyframeInterval>0)KeyframeOptions.Add(args,s);
        else args.AddRange(["-g",(s.Fps*2).ToString(CultureInfo.InvariantCulture)]);
        args.AddRange(["-fps_mode","cfr","-r",fps,"-enc_time_base:v","1:"+fps,output]);
        return DirectGpuSelection.Apply(args,s);
    }
}
