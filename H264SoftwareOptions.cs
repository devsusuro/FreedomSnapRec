namespace FreedomSnapRec;
internal static class H264SoftwareOptions
{
    internal static string Normalize(string value)=>value=="Windows"?"Windows":"x264";
    internal static bool UsesX264(Settings s)=>s.EncodingMode=="Direct"&&s.DirectEncoder=="CPU"&&s.Codec=="H264"&&s.H264SoftwareEncoder=="x264"&&s.CaptureTarget is not ("Audio" or "Webcam");
    internal static List<string> X264(Settings s)
    {
        int qp=QualityOptions.Qp(s.Quality);
        var args=new List<string>{"-c:v","libx264","-preset",EncodingSpeed.Get(s,nameof(Settings.X264Preset)),"-bf","0"};
        if(QpRangeOptions.Requested(s))
        {
            args.AddRange(["-crf",qp.ToString()]);
            var (min,max)=QpRangeOptions.Bounds(s);
            args.AddRange(QpRangeOptions.Limits(min,max));
        }
        else args.AddRange(["-qp",LosslessOptions.UsesVideoLossless(s)||QpRangeOptions.FixedZero(s)?"0":qp.ToString()]);
        return args;
    }
    internal static bool UsesWindows(Settings s)=>s.EncodingMode=="Direct"&&s.DirectEncoder=="CPU"&&s.Codec=="H264"&&s.H264SoftwareEncoder=="Windows"&&s.CaptureTarget is not ("Audio" or "Webcam");
    internal static List<string> Build(Settings s)
    {
        var args=new List<string>{"-c:v","h264_mf","-hw_encoding","0","-rate_control","quality","-quality",QualityOptions.WindowsQuality(s.Quality).ToString(),"-vf","scale=in_range=full:out_range=tv:out_color_matrix=bt709","-colorspace","bt709","-color_primaries","bt709","-color_trc","bt709","-color_range","tv","-pix_fmt","nv12","-bf","0"};
        KeyframeOptions.Add(args,s);
        args.AddRange(s.FixedFps||s.Container=="avi"?new[]{"-fps_mode","cfr","-r",s.Fps.ToString(),"-enc_time_base:v","1:"+s.Fps}:new[]{"-fps_mode","passthrough","-enc_time_base:v","1:10000"});return args;
    }
}
