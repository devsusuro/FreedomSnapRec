namespace FreedomSnapRec;
internal static class H265SoftwareOptions
{
    internal static string Normalize(string value)=>value=="Kvazaar"?"Kvazaar":"x265";
    internal static bool UsesX265(Settings s)=>s.Codec=="HEVC"&&s.EncodingMode=="Direct"&&s.DirectEncoder=="CPU"&&Normalize(s.H265SoftwareEncoder)=="x265"&&s.CaptureTarget is not ("Audio" or "Webcam");
    internal static List<string> X265(Settings s)
    {
        int qp=QpRangeOptions.FixedZero(s)?0:QualityOptions.Qp(s.Quality);
        int bframes=H265BFrames.Value(s);
        bool range=QpRangeOptions.Requested(s);
        string parameters="bframes="+bframes;
        if(range)
        {
            var (min,max)=QpRangeOptions.Bounds(s);
            parameters+=$":qpmin={min}:qpmax={max}";
        }
        else if(LosslessOptions.UsesVideoLossless(s))parameters+=":lossless=1";
        return ["-c:v","libx265","-preset",EncodingSpeed.Get(s,nameof(Settings.X265Preset)),
            range?"-crf":"-qp",qp.ToString(),"-x265-params",parameters,"-bf",bframes.ToString()];
    }
    internal static List<string> Conversion(Settings s)=>Normalize(s.H265SoftwareEncoder)=="x265"?X265(s).Concat(new[]{"-pix_fmt","yuv420p"}).ToList():new(){"-c:v","libkvazaar","-kvazaar-params",EncodingSpeed.Kvazaar(s,$"qp={QualityOptions.Qp(s.Quality)}"+(s.KeyframeInterval>0?$",period={KeyframeOptions.Gop(s)},gop=0":""))};
}
